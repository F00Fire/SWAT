using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SWAT.Core
{
    /// <summary>Shared services handed to handlers. Everything here is an abstraction so handlers can be tested.</summary>
    public sealed class FeatureServices
    {
        public IRegistry Registry { get; set; }
        public IOsInfoProvider Os { get; set; }
        public IShellNotifier Shell { get; set; }
        public IFileInspector Files { get; set; }
        public IProcessRunner Process { get; set; }
        public IRestorePointService RestorePoints { get; set; }
        public IRecycleBin RecycleBin { get; set; }
        public IDiskHealthProvider Disks { get; set; }
        public IExplorerController Explorer { get; set; }
        public IRecycler Recycler { get; set; }
        public ILogger Log { get; set; } = NullLogger.Instance;
    }

    public abstract class FeatureBase : IFeature
    {
        protected FeatureBase(FeatureMetadata metadata, FeatureServices services)
        {
            Metadata = metadata;
            Services = services;
        }

        public FeatureMetadata Metadata { get; private set; }
        protected FeatureServices Services { get; private set; }

        public abstract Task<DetectResult> DetectAsync(CancellationToken ct);

        public virtual Task<PreviewResult> PreviewAsync(CancellationToken ct)
        {
            return Task.FromResult(new PreviewResult { Summary = "Read-only. Nothing will be changed." });
        }

        public virtual IReadOnlyList<RegistryTarget> GetRegistryTargets() { return new RegistryTarget[0]; }

        public virtual Task<ApplyResult> ApplyAsync(IProgress<string> progress, CancellationToken ct)
        {
            return Task.FromResult(new ApplyResult
            {
                Status = OperationStatus.Skipped,
                Message = "This feature is read-only."
            });
        }

        public virtual Task<VerifyResult> VerifyAsync(CancellationToken ct)
        {
            return Task.FromResult(VerifyResult.Ok("Nothing to verify."));
        }

        public virtual bool SupportsRevert { get { return false; } }

        public virtual RevertPreview PreviewRevert(OperationRecord original)
        {
            return new RevertPreview { CanRevert = false, Reason = "SWAT cannot undo this operation." };
        }

        public virtual Task<RevertResult> RevertAsync(OperationRecord original, bool force, CancellationToken ct)
        {
            return Task.FromResult(new RevertResult
            {
                Status = OperationStatus.Skipped,
                Message = "SWAT cannot undo this operation."
            });
        }

        /// <summary>Applies the build/edition gate; returns a ready result when the feature is not offered.</summary>
        protected DetectResult GateOs()
        {
            var os = Services.Os.GetOsInfo();
            return SupportEvaluator.CheckFeature(Metadata, os);
        }
    }

    /// <summary>Exact registry rollback using captured before/after snapshots. Handles absent values and types.</summary>
    public static class RegistryRevert
    {
        public static RevertPreview Preview(IRegistry registry, OperationRecord original)
        {
            var p = new RevertPreview();
            if (original.IsReverted)
            {
                p.CanRevert = false;
                p.Reason = "This change was already restored.";
                return p;
            }
            var st = original.StatusValue;
            if (st != OperationStatus.Success && st != OperationStatus.RestartRequired && st != OperationStatus.Partial)
            {
                p.CanRevert = false;
                p.Reason = "Nothing was changed by this operation, so there is nothing to restore.";
                return p;
            }
            if (original.Before.Count == 0)
            {
                p.CanRevert = false;
                p.Reason = "No saved settings are available for this operation.";
                return p;
            }

            p.CanRevert = true;
            for (int i = 0; i < original.Before.Count; i++)
            {
                var before = original.Before[i];
                var afterSaved = i < original.After.Count ? original.After[i] : null;
                var now = registry.ReadValue(before.ToTarget());
                p.WillRestore.Add(Label(before) + ": " + now.Describe() + "  ->  " + before.Describe());
                if (afterSaved != null && !now.SameValueAs(afterSaved))
                {
                    p.Conflicts.Add(new RevertConflict(Label(before), afterSaved.Describe(), now.Describe()));
                }
            }
            return p;
        }

        public static RevertResult Restore(IRegistry registry, OperationRecord original, bool force)
        {
            var preview = Preview(registry, original);
            var result = new RevertResult();
            if (!preview.CanRevert)
            {
                result.Status = OperationStatus.Skipped;
                result.Message = preview.Reason;
                return result;
            }
            if (preview.Conflicts.Count > 0 && !force)
            {
                result.Status = OperationStatus.Skipped;
                result.Message = "A setting was changed by something else after SWAT changed it. Confirm again to restore anyway.";
                return result;
            }

            bool allOk = true;
            foreach (var before in original.Before)
            {
                var target = before.ToTarget();
                result.BeforeRevert.Add(registry.ReadValue(target));
                if (before.Exists)
                {
                    registry.WriteValue(before);
                }
                else
                {
                    registry.DeleteValue(target);
                    if (!before.KeyExisted)
                        registry.DeleteKeyIfEmpty(target.Hive, target.View, target.SubKey);
                }

                var check = registry.ReadValue(target);
                result.AfterRevert.Add(check);
                if (!check.SameValueAs(before)) allOk = false;
            }

            result.Status = allOk ? OperationStatus.Success : OperationStatus.Failed;
            result.Message = allOk
                ? "Restored the previous setting and verified it."
                : "Windows did not accept the restored value. Check the log for details.";
            return result;
        }

        private static string Label(RegistryValueSnapshot s)
        {
            return (s.Hive == "CurrentUser" ? "HKCU" : "HKLM") + "\\" + s.SubKey + " [" + s.Name + "]";
        }
    }
}

