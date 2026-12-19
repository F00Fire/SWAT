using System;

namespace SWAT.Core
{
    public enum RiskTier { Safe, Moderate, Advanced }

    public enum ChangeScope { CurrentUser, Machine }

    /// <summary>How well SWAT can undo an operation. Never claim more than this.</summary>
    public enum Reversibility { Full, Partial, None, Manual }

    public enum RestartType { None, Explorer, SignOut, Windows }

    /// <summary>Inspect = read-only information. Change = modifies a setting. Cleanup = deletes files.</summary>
    public enum FeatureKind { Inspect, Change, Cleanup }

    public enum FeatureCategory
    {
        Cleanup,
        Applications,
        ExplorerUi,
        Privacy,
        Startup,
        Repairs,
        Maintenance,
        Defaults
    }

    /// <summary>Whether a feature can be used right now. Separate from the result of the last run.</summary>
    public enum Availability
    {
        Unknown,
        Scanning,
        Available,
        AlreadyConfigured,
        UnsupportedBuild,
        UnsupportedEdition,
        NotInstalled,
        ManagedByPolicy,
        RequiresAdmin,
        NotApplicable,
        Unavailable
    }

    /// <summary>Execution result of an operation.</summary>
    public enum OperationStatus
    {
        Pending,
        Running,
        Success,
        Partial,
        Skipped,
        Failed,
        Cancelled,
        RestartRequired,
        /// <summary>Found in a journal as "Running" after the app exited unexpectedly.</summary>
        Interrupted
    }

    public enum SupportLevel { Supported, Untested, Unsupported }

    [Flags]
    public enum EditionClass
    {
        None = 0,
        Home = 1,
        Pro = 2,
        Other = 4,
        HomeAndPro = Home | Pro,
        All = Home | Pro | Other
    }

    public enum CpuArchitecture { Unknown, X86, X64, Arm64 }

    public enum RegHive { CurrentUser, LocalMachine }

    public enum RegViewKind { Registry64, Registry32 }
}
