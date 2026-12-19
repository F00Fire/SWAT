using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SWAT.Core
{
    /// <summary>One row in the History page.</summary>
    public sealed class HistoryEntry
    {
        public BatchManifest Batch { get; set; }
        public OperationRecord Operation { get; set; }
    }

    /// <summary>Lists history and performs exact rollback through the feature handlers (HISTORY.LOG / HISTORY.ROLLBACK).</summary>
    public sealed class HistoryService
    {
        private readonly HistoryStore _store;
        private readonly FeatureRegistry _features;
        private readonly IOsInfoProvider _os;
        private readonly ILogger _log;
        private readonly IRegistry _registry;

        public HistoryService(HistoryStore store, FeatureRegistry features, IOsInfoProvider os, ILogger log, IRegistry registry = null)
        {
            _store = store;
            _features = features;
            _os = os;
            _log = log ?? NullLogger.Instance;
            _registry = registry;
        }

        /// <summary>
        /// Settings changes are undone from their saved registry snapshots. When no registered handler exists
        /// for an id (for example a preference built at run time) the exact registry restore is used directly.
        /// </summary>
        private bool CanUseRegistryFallback(OperationRecord op)
        {
            return _registry != null && op.Reversibility == Reversibility.Full.ToString() && op.Before.Count > 0;
        }

        public int UnreadableCount { get { return _store.UnreadableCount; } }

        public List<HistoryEntry> List()
        {
            var rows = new List<HistoryEntry>();
            foreach (var b in _store.LoadAll())
                foreach (var op in b.Operations)
                    rows.Add(new HistoryEntry { Batch = b, Operation = op });
            return rows;
        }

        public RevertPreview PreviewRollback(HistoryEntry entry)
        {
            var feature = _features.Get(entry.Operation.FeatureId);
            if (entry.Batch.Kind != "Rollback" && (feature == null || !feature.SupportsRevert) && CanUseRegistryFallback(entry.Operation))
                return RegistryRevert.Preview(_registry, entry.Operation);
            if (feature == null || !feature.SupportsRevert)
            {
                return new RevertPreview
                {
                    CanRevert = false,
                    Reason = "SWAT cannot undo this kind of operation (" + entry.Operation.Reversibility + ")."
                };
            }
            if (entry.Batch.Kind == "Rollback")
                return new RevertPreview { CanRevert = false, Reason = "This entry is itself a restore." };
            return feature.PreviewRevert(entry.Operation);
        }

        /// <summary>
        /// Restores the exact earlier value(s). When something else changed a value since SWAT applied,
        /// pass force=true only after the user re-confirmed.
        /// </summary>
        public async Task<RevertResult> RollbackAsync(HistoryEntry entry, bool force, CancellationToken ct)
        {
            var preview = PreviewRollback(entry);
            if (!preview.CanRevert)
                return new RevertResult { Status = OperationStatus.Skipped, Message = preview.Reason };

            var feature = _features.Get(entry.Operation.FeatureId);
            var started = DateTime.UtcNow;
            RevertResult result;
            if ((feature == null || !feature.SupportsRevert) && CanUseRegistryFallback(entry.Operation))
                result = RegistryRevert.Restore(_registry, entry.Operation, force);
            else
                result = await feature.RevertAsync(entry.Operation, force, ct).ConfigureAwait(false);
            _log.Info("Rollback of " + entry.Operation.FeatureId + " -> " + result.Status + ": " + result.Message);

            if (result.Status == OperationStatus.Skipped) return result;

            var os = _os.GetOsInfo();
            var rollbackBatch = new BatchManifest
            {
                BatchId = HistoryStore.NewBatchId(),
                Kind = "Rollback",
                StartedUtc = BatchManifest.Stamp(started),
                CompletedUtc = BatchManifest.Stamp(DateTime.UtcNow),
                AppVersion = AppInfo.Version,
                OsBuild = os.BuildString,
                Elevated = os.IsElevated,
                Completed = true
            };
            var rec = new OperationRecord
            {
                OperationId = Guid.NewGuid().ToString("N"),
                FeatureId = entry.Operation.FeatureId,
                FeatureName = entry.Operation.FeatureName + " (restore)",
                StartedUtc = BatchManifest.Stamp(started),
                StatusValue = result.Status,
                Message = result.Message,
                Reversibility = Reversibility.None.ToString(),
                RestartNeeded = "None",
                VerificationRan = true,
                VerificationPassed = result.Status == OperationStatus.Success,
                VerificationMessage = result.Message,
                DurationMs = (long)(DateTime.UtcNow - started).TotalMilliseconds
            };
            rec.Before.AddRange(result.BeforeRevert);
            rec.After.AddRange(result.AfterRevert);
            rollbackBatch.Operations.Add(rec);
            _store.Save(rollbackBatch);

            if (result.Status == OperationStatus.Success)
            {
                entry.Operation.RevertedUtc = BatchManifest.Stamp(DateTime.UtcNow);
                entry.Operation.RevertBatchId = rollbackBatch.BatchId;
                _store.Save(entry.Batch);
            }
            return result;
        }
    }
}
