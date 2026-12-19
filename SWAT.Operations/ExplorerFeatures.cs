using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SWAT.Core;

namespace SWAT.Operations
{
    /// <summary>
    /// A current-user DWORD setting with a single desired value. Captures exact before/after state
    /// (including "value was not set") so History can restore it precisely.
    /// </summary>
    public abstract class DwordToggleFeature : FeatureBase
    {
        private readonly RegistryTarget _target;
        private readonly int _desired;

        protected DwordToggleFeature(FeatureMetadata meta, FeatureServices services, RegistryTarget target, int desired)
            : base(meta, services)
        {
            _target = target;
            _desired = desired;
        }

        protected abstract string Describe(int? value);

        public override IReadOnlyList<RegistryTarget> GetRegistryTargets() { return new[] { _target }; }

        public override bool SupportsRevert { get { return true; } }

        /// <summary>Returns a reason when an organisation policy controls this setting, otherwise null.</summary>
        protected virtual string PolicyReason() { return FolderOptionsPolicy(); }

        /// <summary>NoFolderOptions removes Folder Options for the user/machine. Treated as organisation-managed.</summary>
        protected string FolderOptionsPolicy() { return ExplorerPolicy.FolderOptions(Services.Registry); }

        public override Task<DetectResult> DetectAsync(CancellationToken ct)
        {
            var gate = GateOs();
            if (gate != null) return Task.FromResult(gate);

            var r = new DetectResult { ProposedState = Describe(_desired), SettingsUri = "ms-settings:" };
            try
            {
                var snap = Services.Registry.ReadValue(_target);
                if (snap.Exists && snap.Kind != "DWord")
                {
                    r.Availability = Availability.Unavailable;
                    r.Reason = "The setting has an unexpected format, so SWAT will not change it.";
                    r.CurrentState = "Unrecognised";
                    return Task.FromResult(r);
                }

                var current = snap.AsInt();
                r.CurrentState = Describe(current);
                r.Details.Add(new DetailItem("Registry value", _target.ToString()));

                var policy = PolicyReason();
                if (policy != null)
                {
                    r.Availability = Availability.ManagedByPolicy;
                    r.Reason = policy;
                }
                else if (current == _desired)
                {
                    r.Availability = Availability.AlreadyConfigured;
                    r.Reason = "Already set. Nothing to change.";
                }
                else
                {
                    r.Availability = Availability.Available;
                }
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException || ex is System.Security.SecurityException)
            {
                r.Availability = Availability.Unavailable;
                r.Reason = "Windows did not allow SWAT to read this setting.";
            }
            return Task.FromResult(r);
        }

        public override async Task<PreviewResult> PreviewAsync(CancellationToken ct)
        {
            var d = await DetectAsync(ct).ConfigureAwait(false);
            var p = new PreviewResult { Summary = d.CurrentState + "  ->  " + d.ProposedState };
            p.Lines.Add("Changes: " + _target);
            p.Lines.Add("Before: " + d.CurrentState);
            p.Lines.Add("After: " + d.ProposedState);
            p.Lines.Add("You can restore the exact previous value from History & Restore.");
            return p;
        }

        public override Task<ApplyResult> ApplyAsync(IProgress<string> progress, CancellationToken ct)
        {
            var current = Services.Registry.ReadValue(_target);
            if (current.AsInt() == _desired)
            {
                return Task.FromResult(new ApplyResult
                {
                    Status = OperationStatus.Skipped,
                    Message = "Already set. Nothing was changed."
                });
            }

            Services.Registry.WriteValue(RegistryValueSnapshot.DWord(_target, _desired));
            Services.Shell.NotifySettingsChanged();
            return Task.FromResult(new ApplyResult
            {
                Status = OperationStatus.Success,
                Message = "Setting saved: " + Describe(_desired) + ". Open File Explorer windows may need refreshing (F5) to show it."
            });
        }

        public override Task<VerifyResult> VerifyAsync(CancellationToken ct)
        {
            var now = Services.Registry.ReadValue(_target).AsInt();
            return Task.FromResult(now == _desired
                ? VerifyResult.Ok("Read back from Windows: " + Describe(now) + ".")
                : VerifyResult.Fail("Windows reports " + Describe(now) + " instead of " + Describe(_desired) + "."));
        }

        public override RevertPreview PreviewRevert(OperationRecord original)
        {
            return RegistryRevert.Preview(Services.Registry, original);
        }

        public override Task<RevertResult> RevertAsync(OperationRecord original, bool force, CancellationToken ct)
        {
            var result = RegistryRevert.Restore(Services.Registry, original, force);
            if (result.Status == OperationStatus.Success) Services.Shell.NotifySettingsChanged();
            return Task.FromResult(result);
        }
    }

    public sealed class ShowFileExtensionsFeature : DwordToggleFeature
    {
        public const string FeatureId = "EXP.EXTENSIONS";
        private const string Key = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";

        public ShowFileExtensionsFeature(FeatureServices s)
            : base(new FeatureMetadata
            {
                Id = FeatureId,
                Category = FeatureCategory.ExplorerUi,
                Name = "Show file name extensions",
                Description = "Show endings like .pdf and .exe on file names in File Explorer.",
                HelpText = "Changes the current user's File Explorer setting 'Hide extensions for known file types'. "
                         + "SWAT saves the exact previous value so it can be restored from History & Restore.",
                Kind = FeatureKind.Change,
                Risk = RiskTier.Moderate,
                Scope = ChangeScope.CurrentUser,
                Restart = RestartType.None,
                Reversibility = Reversibility.Full,
                SearchTerms = new[] { "extension", "file type", "explorer", "hide", "suffix" }
            }, s, new RegistryTarget(RegHive.CurrentUser, Key, "HideFileExt"), 0)
        { }

        protected override string Describe(int? value)
        {
            if (value == null) return "Hidden (Windows default)";
            return value == 0 ? "Shown" : "Hidden";
        }
    }

    public sealed class ShowHiddenFilesFeature : DwordToggleFeature
    {
        public const string FeatureId = "EXP.HIDDENFILES";
        private const string Key = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";

        public ShowHiddenFilesFeature(FeatureServices s)
            : base(new FeatureMetadata
            {
                Id = FeatureId,
                Category = FeatureCategory.ExplorerUi,
                Name = "Show hidden files and folders",
                Description = "Show files and folders marked as hidden in File Explorer.",
                HelpText = "Changes the current user's 'Hidden files and folders' setting. Protected operating system "
                         + "files stay hidden; that is a separate Windows option SWAT does not change.",
                Kind = FeatureKind.Change,
                Risk = RiskTier.Moderate,
                Scope = ChangeScope.CurrentUser,
                Restart = RestartType.None,
                Reversibility = Reversibility.Full,
                SearchTerms = new[] { "hidden", "explorer", "folders", "invisible" }
            }, s, new RegistryTarget(RegHive.CurrentUser, Key, "Hidden"), 1)
        { }

        protected override string Describe(int? value)
        {
            if (value == null) return "Hidden (Windows default)";
            if (value == 1) return "Shown";
            if (value == 2) return "Hidden";
            return "Unrecognised value (" + value + ")";
        }
    }
}

