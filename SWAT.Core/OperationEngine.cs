using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security;
using System.Threading;
using System.Threading.Tasks;

namespace SWAT.Core
{
    public sealed class OperationProgress
    {
        public int Index { get; set; }
        public int Total { get; set; }
        public string FeatureId { get; set; }
        public string FeatureName { get; set; }
        public string Step { get; set; }
        public string Message { get; set; }
    }

    /// <summary>
    /// Runs a batch: Detect -> capture before-state -> Apply -> capture after-state -> Verify -> journal.
    /// One mutating batch at a time. The journal is written before and after every step so an abrupt exit
    /// leaves a readable record (Running operations become Interrupted on the next start).
    /// </summary>
    public sealed class OperationEngine
    {
        private readonly IJournal _store;
        private readonly IOsInfoProvider _os;
        private readonly IRegistry _registry;
        private readonly ILogger _log;
        private readonly SemaphoreSlim _gate = new SemaphoreSlim(1, 1);

        public OperationEngine(IJournal store, IOsInfoProvider os, IRegistry registry, ILogger log)
        {
            _store = store;
            _os = os;
            _registry = registry;
            _log = log ?? NullLogger.Instance;
        }

        public bool IsBusy { get { return _gate.CurrentCount == 0; } }

        /// <summary>Checks for ordering/conflict problems before anything runs. Returns human-readable problems.</summary>
        public static List<string> ValidateSelection(IList<IFeature> selection)
        {
            var problems = new List<string>();
            var ids = new HashSet<string>(selection.Select(f => f.Metadata.Id));
            foreach (var f in selection)
            {
                foreach (var c in f.Metadata.Conflicts)
                    if (ids.Contains(c))
                        problems.Add(f.Metadata.Name + " conflicts with another selected action (" + c + ").");
                foreach (var d in f.Metadata.Dependencies)
                    if (!ids.Contains(d))
                        problems.Add(f.Metadata.Name + " requires " + d + " to be selected as well.");
            }
            return problems;
        }

        public Task<BatchManifest> RunAsync(IList<IFeature> features, IProgress<OperationProgress> progress, CancellationToken ct)
        {
            return RunAsync(features, progress, ct, null);
        }

        public async Task<BatchManifest> RunAsync(IList<IFeature> features, IProgress<OperationProgress> progress,
            CancellationToken ct, RunOptions options)
        {
            if (!await _gate.WaitAsync(0).ConfigureAwait(false))
                throw new InvalidOperationException("Another batch is already running.");
            try
            {
                var os = _os.GetOsInfo();

                // Restore point first, once, when the batch alters the system. Never when already part of the batch.
                bool restoreStage = false;
                if (options != null && options.RestorePointFeature != null
                    && features.Any(f => f.Metadata.IsSystemAltering)
                    && !features.Any(f => f.Metadata.Id == options.RestorePointFeature.Metadata.Id))
                {
                    features = new List<IFeature>(features);
                    features.Insert(0, options.RestorePointFeature);
                    restoreStage = true;
                }

                var batch = new BatchManifest
                {
                    BatchId = HistoryStore.NewBatchId(),
                    Kind = "Apply",
                    StartedUtc = BatchManifest.Stamp(DateTime.UtcNow),
                    AppVersion = AppInfo.Version,
                    OsBuild = os.BuildString,
                    Elevated = os.IsElevated
                };
                _store.Save(batch);
                _log.Info("Batch " + batch.BatchId + " started with " + features.Count + " operation(s).");

                for (int i = 0; i < features.Count; i++)
                {
                    var f = features[i];
                    var rec = NewRecord(f);
                    batch.Operations.Add(rec);

                    if (ct.IsCancellationRequested)
                    {
                        rec.StatusValue = OperationStatus.Cancelled;
                        rec.Message = "Cancelled before it started. Nothing was changed.";
                        continue;
                    }

                    rec.StatusValue = OperationStatus.Running;
                    _store.Save(batch);
                    await RunOne(f, rec, i, features.Count, progress, ct, os).ConfigureAwait(false);
                    _store.Save(batch);
                    _log.Info(f.Metadata.Id + " -> " + rec.Status + ": " + rec.Message);

                    if (restoreStage && i == 0 && rec.StatusValue != OperationStatus.Success && !options.ContinueWithoutRestorePoint)
                    {
                        // Spec: stop before anything else changes unless the user chose to continue without one.
                        for (int k = 1; k < features.Count; k++)
                        {
                            var skipped = NewRecord(features[k]);
                            skipped.StatusValue = OperationStatus.Skipped;
                            skipped.Message = "Not run. A restore point could not be created (" + rec.Message
                                + ") Nothing was changed. To go ahead without one, run it again and untick \"Stop if a restore point can't be made first\".";
                            batch.Operations.Add(skipped);
                        }
                        break;
                    }
                }

                batch.Completed = true;
                batch.CompletedUtc = BatchManifest.Stamp(DateTime.UtcNow);
                _store.Save(batch);
                _store.Prune();
                return batch;
            }
            finally
            {
                _gate.Release();
            }
        }

        private static OperationRecord NewRecord(IFeature f)
        {
            return new OperationRecord
            {
                OperationId = Guid.NewGuid().ToString("N"),
                FeatureId = f.Metadata.Id,
                FeatureName = f.Metadata.Name,
                StartedUtc = BatchManifest.Stamp(DateTime.UtcNow),
                Reversibility = f.Metadata.Reversibility.ToString(),
                StatusValue = OperationStatus.Pending,
                RestartNeeded = "None"
            };
        }

        private async Task RunOne(IFeature f, OperationRecord rec, int index, int total,
            IProgress<OperationProgress> progress, CancellationToken ct, OsInfo os)
        {
            var started = DateTime.UtcNow;
            Action<string, string> report = (step, msg) =>
            {
                if (progress != null)
                    progress.Report(new OperationProgress
                    {
                        Index = index, Total = total, FeatureId = f.Metadata.Id,
                        FeatureName = f.Metadata.Name, Step = step, Message = msg
                    });
            };

            try
            {
                if (f.Metadata.NeedsAdmin && !os.IsElevated)
                {
                    rec.StatusValue = OperationStatus.Skipped;
                    rec.Message = "Needs administrator rights. Nothing was changed.";
                    return;
                }

                report("Checking", "Checking current state");
                var detect = await f.DetectAsync(ct).ConfigureAwait(false);
                rec.BeforeState = detect.CurrentState;
                if (detect.Availability != Availability.Available)
                {
                    rec.StatusValue = OperationStatus.Skipped;
                    rec.Message = detect.Reason ?? ("Skipped (" + detect.Availability + "). Nothing was changed.");
                    return;
                }

                foreach (var t in f.GetRegistryTargets())
                    rec.Before.Add(_registry.ReadValue(t));

                report("Applying", "Applying change");
                var apply = await Task.Run(() => f.ApplyAsync(
                    new Progress<string>(m => report("Applying", m)), ct)).ConfigureAwait(false);

                foreach (var t in f.GetRegistryTargets())
                    rec.After.Add(_registry.ReadValue(t));

                rec.Message = apply.Message;
                rec.Label = apply.Label;
                rec.FixWith = apply.FixWith;
                rec.TechnicalDetails = apply.TechnicalDetails;
                rec.StatusValue = apply.Status;
                if (apply.BytesAffected.HasValue)
                {
                    rec.BytesAffected = apply.BytesAffected.Value;
                    rec.BytesMeasured = true;
                }
                foreach (var s in apply.Skipped)
                    rec.Skipped.Add(new SkippedItem(s.Target, s.Reason));

                if (apply.Status == OperationStatus.Success || apply.Status == OperationStatus.Partial)
                {
                    report("Verifying", "Verifying result");
                    var verify = await f.VerifyAsync(ct).ConfigureAwait(false);
                    rec.VerificationRan = true;
                    rec.VerificationPassed = verify.Passed;
                    rec.VerificationMessage = verify.Message;
                    if (!verify.Passed)
                    {
                        rec.StatusValue = OperationStatus.Failed;
                        rec.Message = "The change was attempted but could not be confirmed. " + verify.Message;
                        rec.Label = null;
                        rec.FixWith = null;
                    }
                    else if (apply.Status == OperationStatus.Success && f.Metadata.Restart != RestartType.None)
                    {
                        rec.RestartNeeded = f.Metadata.Restart.ToString();
                    }

                    var after = await f.DetectAsync(ct).ConfigureAwait(false);
                    rec.AfterState = after.CurrentState;
                }
            }
            catch (OperationCanceledException)
            {
                rec.StatusValue = OperationStatus.Cancelled;
                rec.Message = "Cancelled. Items already processed were not restored.";
            }
            catch (Exception ex)
            {
                rec.StatusValue = OperationStatus.Failed;
                rec.Message = FriendlyError(ex);
                rec.TechnicalDetails = ex.GetType().FullName + ": " + ex.Message;
                _log.Error(f.Metadata.Id + " failed", ex);
            }
            finally
            {
                rec.DurationMs = (long)(DateTime.UtcNow - started).TotalMilliseconds;
            }
        }

        public static string FriendlyError(Exception ex)
        {
            if (ex is UnauthorizedAccessException || ex is SecurityException)
                return "Windows denied access. This setting may be managed by policy or need administrator rights.";
            if (ex is IOException)
                return "A file or folder was in use or unavailable.";
            return "Something went wrong while running this action. Nothing further was changed. Details are in the log.";
        }
    }
}

