using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace SWAT.Core
{
    public enum ToolEncoding { Oem, Utf8, Utf16 }

    /// <summary>
    /// Runs one of a fixed list of built-in Windows tools by name (never an arbitrary path or command line).
    /// Allowed names: sfc, dism, ipconfig, winget.
    /// </summary>
    public interface IProcessRunner
    {
        bool IsAvailable(string tool);

        /// <summary>
        /// Starts the tool and streams each output line. Returns the exit code.
        /// When killOnCancel is false the tool is left to finish even if ct is cancelled.
        /// </summary>
        Task<int> RunAsync(string tool, string arguments, ToolEncoding encoding, Action<string> onLine,
            CancellationToken ct, bool killOnCancel);
    }

    public sealed class RestorePointInfo
    {
        public int Sequence { get; set; }
        public DateTime CreatedLocal { get; set; }
        public string Description { get; set; }
    }

    public interface IRestorePointService
    {
        /// <summary>Lists restore points. Throws UnauthorizedAccessException when Windows requires administrator.</summary>
        IReadOnlyList<RestorePointInfo> List();

        /// <summary>Asks Windows to create a restore point. Returns the Windows result code (0 = accepted).</summary>
        uint Create(string description);

        /// <summary>True/false when the "turn off System Restore" policy is readable, null when unknown.</summary>
        bool? DisabledByPolicy();
    }

    public sealed class RecycleBinInfo
    {
        public long Items { get; set; }
        public long Bytes { get; set; }
    }

    public interface IRecycleBin
    {
        RecycleBinInfo Query();
        /// <summary>Empties every drive's Recycle Bin for the current user. Returns a Windows result code (0 = OK).</summary>
        int Empty();
    }

    public sealed class DiskHealthInfo
    {
        public string Name { get; set; }
        public string MediaType { get; set; }
        public string Health { get; set; }
        public string Operational { get; set; }
    }

    public interface IDiskHealthProvider
    {
        /// <summary>Throws NotSupportedException when Windows does not expose storage health on this PC.</summary>
        IReadOnlyList<DiskHealthInfo> Read();
    }

    public interface IExplorerController
    {
        /// <summary>Stops the current user's Explorer shell. Windows starts it again automatically.</summary>
        void RestartShell();
    }

    // ----- Optional capability interfaces ------------------------------------------------------------------------

    public sealed class ChoiceItem
    {
        public string Id { get; set; }
        public string Label { get; set; }
        public string Detail { get; set; }
    }

    /// <summary>A feature that acts on items the user picks from a list shown in its card.</summary>
    public interface IChoiceFeature : IFeature
    {
        void SetSelectedChoices(IEnumerable<string> ids);
        IReadOnlyCollection<string> SelectedChoices { get; }
    }

    /// <summary>The items picked for one choice feature, passed to the administrator helper.</summary>
    [DataContract]
    public sealed class ChoiceSet
    {
        [DataMember(Order = 1)] public string FeatureId { get; set; }
        [DataMember(Order = 2)] public List<string> Ids { get; set; }
    }

    // ----- Journal -----------------------------------------------------------------------------------------------

    public interface IJournal
    {
        void Save(BatchManifest batch);
        void Prune();
    }

    public sealed class RunOptions
    {
        /// <summary>When set and the batch alters the system, this feature runs first.</summary>
        public IFeature RestorePointFeature { get; set; }
        /// <summary>When false (default) a failed restore point stops the batch before anything else changes.</summary>
        public bool ContinueWithoutRestorePoint { get; set; }
        /// <summary>Picked items for choice features that run in the administrator helper.</summary>
        public List<ChoiceSet> Choices { get; } = new List<ChoiceSet>();
        /// <summary>One data block for an IPayloadFeature in the administrator helper (validated by that feature).</summary>
        public string PayloadFeatureId { get; set; }
        public string Payload { get; set; }
    }

    // ----- Elevation protocol (parent <-> short-lived elevated worker) -------------------------------------------

    [DataContract]
    public sealed class PipeMessage
    {
        public const string Progress = "progress";
        public const string Batch = "batch";
        public const string Done = "done";
        public const string Cancel = "cancel";
        public const string Error = "error";

        [DataMember(Order = 1)] public string Type { get; set; }
        [DataMember(Order = 2)] public string FeatureId { get; set; }
        [DataMember(Order = 3)] public string FeatureName { get; set; }
        [DataMember(Order = 4)] public string Step { get; set; }
        [DataMember(Order = 5)] public string Message { get; set; }
        [DataMember(Order = 6)] public int Index { get; set; }
        [DataMember(Order = 7)] public int Total { get; set; }
        /// <summary>BatchManifest JSON for Batch messages.</summary>
        [DataMember(Order = 8)] public string Json { get; set; }
    }

    /// <summary>"Export My Preferences" file. Only preference ids and chosen options: no paths, secrets or logs.</summary>
    [DataContract]
    public sealed class ConfigProfile
    {
        public const int CurrentSchema = 2;
        public const int MaxPreferences = 500;

        public ConfigProfile() { Init(); }

        [OnDeserializing]
        private void OnDeserializing(StreamingContext c) { Init(); }

        private void Init()
        {
            SchemaVersion = CurrentSchema;
            Application = "S.W.A.T.";
            Preferences = new List<PreferenceValue>();
        }

        [DataMember(Order = 1)] public int SchemaVersion { get; set; }
        [DataMember(Order = 2)] public string Application { get; set; }
        [DataMember(Order = 3)] public string AppVersion { get; set; }
        [DataMember(Order = 4)] public string CreatedUtc { get; set; }
        [DataMember(Order = 6)] public List<PreferenceValue> Preferences { get; set; }

        /// <summary>Returns null if the file can be used, otherwise a plain-English reason.</summary>
        public string Validate()
        {
            if (!string.Equals(Application, "S.W.A.T.", StringComparison.Ordinal)) return "This file is not a S.W.A.T. preferences file.";
            if (SchemaVersion > CurrentSchema) return "This file was made by a newer version of S.W.A.T.";
            if (SchemaVersion < 2) return "This file is from an older S.W.A.T. test version and has no preferences in it.";
            if (Preferences == null || Preferences.Count == 0) return "This file has no preferences in it.";
            if (Preferences.Count > MaxPreferences) return "This file has too many entries to be a S.W.A.T. preferences file.";
            if (Preferences.Any(p => p == null || !p.IsWellFormed())) return "This file contains an entry S.W.A.T. does not recognise.";
            return null;
        }
    }
}