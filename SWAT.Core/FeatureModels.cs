using System;
using System.Collections.Generic;
using System.Runtime.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace SWAT.Core
{
    /// <summary>Typed, static description of a feature. Contains no executable commands.</summary>
    public sealed class FeatureMetadata
    {
        public string Id { get; set; }
        public FeatureCategory Category { get; set; }
        public string Name { get; set; }
        public string Description { get; set; }
        public string HelpText { get; set; }
        public string VersionIntroduced { get; set; } = "1.0";
        public FeatureKind Kind { get; set; }
        public RiskTier Risk { get; set; }
        public ChangeScope Scope { get; set; } = ChangeScope.CurrentUser;
        public EditionClass SupportedEditions { get; set; } = EditionClass.HomeAndPro;
        /// <summary>Set to <see cref="WindowsBuild.Windows11"/> for anything Windows 10 doesn't have.</summary>
        public int MinBuild { get; set; } = WindowsBuild.Windows10;
        /// <summary>0 means no upper limit.</summary>
        public int MaxBuild { get; set; }
        public bool NeedsAdmin { get; set; }
        public RestartType Restart { get; set; } = RestartType.None;
        public Reversibility Reversibility { get; set; } = Reversibility.None;
        /// <summary>Always false for anything that modifies or deletes. Kept so the rule is explicit.</summary>
        public bool DefaultSelected { get; set; }
        /// <summary>True when Detect can take noticeable time/IO. Such features are only scanned on request.</summary>
        public bool DetectIsExpensive { get; set; }
        public string[] Prerequisites { get; set; } = new string[0];
        public string[] Dependencies { get; set; } = new string[0];
        public string[] Conflicts { get; set; } = new string[0];
        public string[] SearchTerms { get; set; } = new string[0];

        public bool IsSelectableKind { get { return Kind != FeatureKind.Inspect; } }

        /// <summary>False for tools that must not be stopped part-way (SFC, DISM repair).</summary>
        public bool CanInterrupt { get; set; } = true;
        /// <summary>True when running the check contacts the network. Such features never run in a general scan.</summary>
        public bool UsesNetwork { get; set; }
        /// <summary>Changes beyond the current user. Triggers the restore-point step for batches that need administrator rights.</summary>
        public bool IsSystemAltering { get { return Kind != FeatureKind.Inspect && !SkipRestorePoint && (Risk == RiskTier.Advanced || NeedsAdmin || Scope == ChangeScope.Machine); } }
        /// <summary>True for administrator actions that change nothing durable (read-only checks, cache flushes).</summary>
        public bool SkipRestorePoint { get; set; }
    }

    public sealed class DetailItem
    {
        public DetailItem() { }
        public DetailItem(string label, string value) { Label = label; Value = value; }
        public DetailItem(string group, string label, string value) { Group = group; Label = label; Value = value; }
        public string Group { get; set; }
        public string Label { get; set; }
        public string Value { get; set; }
    }

    /// <summary>Output of Detect. Detect never changes Windows state.</summary>
    public sealed class DetectResult
    {
        public Availability Availability { get; set; } = Availability.Unknown;
        public string CurrentState { get; set; }
        public string ProposedState { get; set; }
        /// <summary>Plain-English reason when not Available.</summary>
        public string Reason { get; set; }
        public List<DetailItem> Details { get; } = new List<DetailItem>();
        public long? EstimatedBytes { get; set; }
        public int? ItemCount { get; set; }
        /// <summary>Optional Windows Settings URI (ms-settings:) that lets the user do this manually.</summary>
        public string SettingsUri { get; set; }
        public string SettingsButtonText { get; set; }
        /// <summary>Items the user can tick (for features that implement IChoiceFeature).</summary>
        public List<ChoiceItem> Choices { get; } = new List<ChoiceItem>();
        public DateTime ScannedUtc { get; set; } = DateTime.UtcNow;
    }

    public sealed class PreviewResult
    {
        public string Summary { get; set; }
        public List<string> Lines { get; } = new List<string>();
        /// <summary>True when this operation deletes something. Requires explicit confirmation.</summary>
        public bool IsDestructive { get; set; }
        public string ConfirmationText { get; set; }
    }

    [DataContract]
    public sealed class SkippedItem
    {
        public SkippedItem() { }
        public SkippedItem(string target, string reason) { Target = target; Reason = reason; }
        [DataMember(Order = 1)] public string Target { get; set; }
        [DataMember(Order = 2)] public string Reason { get; set; }
    }

    public sealed class ApplyResult
    {
        public OperationStatus Status { get; set; } = OperationStatus.Success;
        public string Message { get; set; }
        public string TechnicalDetails { get; set; }
        public long? BytesAffected { get; set; }
        /// <summary>Optional words shown in the result list instead of "Done" / "Partly done", for example "Problem found".</summary>
        public string Label { get; set; }
        /// <summary>Feature ids that fix what was found, main remedy first. The result window offers "Fix now" for them.</summary>
        public string[] FixWith { get; set; }
        public List<SkippedItem> Skipped { get; } = new List<SkippedItem>();
    }

    public sealed class VerifyResult
    {
        public bool Passed { get; set; }
        public string Message { get; set; }
        public static VerifyResult Ok(string m) { return new VerifyResult { Passed = true, Message = m }; }
        public static VerifyResult Fail(string m) { return new VerifyResult { Passed = false, Message = m }; }
    }

    public sealed class RevertConflict
    {
        public RevertConflict() { }
        public RevertConflict(string target, string expected, string actual)
        { Target = target; Expected = expected; Actual = actual; }
        public string Target { get; set; }
        public string Expected { get; set; }
        public string Actual { get; set; }
    }

    public sealed class RevertPreview
    {
        public bool CanRevert { get; set; }
        public string Reason { get; set; }
        public List<string> WillRestore { get; } = new List<string>();
        /// <summary>Values changed by something else after SWAT applied. Reverting needs re-confirmation.</summary>
        public List<RevertConflict> Conflicts { get; } = new List<RevertConflict>();
    }

    public sealed class RevertResult
    {
        public OperationStatus Status { get; set; }
        public string Message { get; set; }
        public List<RegistryValueSnapshot> BeforeRevert { get; } = new List<RegistryValueSnapshot>();
        public List<RegistryValueSnapshot> AfterRevert { get; } = new List<RegistryValueSnapshot>();
    }

    /// <summary>
    /// Strongly typed, allow-listed handler for one feature.
    /// Detect and Preview never modify Windows. Apply modifies. Verify independently re-reads the result.
    /// </summary>
    public interface IFeature
    {
        FeatureMetadata Metadata { get; }

        Task<DetectResult> DetectAsync(CancellationToken ct);
        Task<PreviewResult> PreviewAsync(CancellationToken ct);

        /// <summary>Registry values whose exact before/after state the engine must capture around Apply.</summary>
        IReadOnlyList<RegistryTarget> GetRegistryTargets();

        Task<ApplyResult> ApplyAsync(IProgress<string> progress, CancellationToken ct);
        Task<VerifyResult> VerifyAsync(CancellationToken ct);

        bool SupportsRevert { get; }
        RevertPreview PreviewRevert(OperationRecord original);
        Task<RevertResult> RevertAsync(OperationRecord original, bool force, CancellationToken ct);
    }
}



