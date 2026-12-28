using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.Serialization;

namespace SWAT.Core
{
    /// <summary>One executed (or attempted) operation as stored in the journal. Versioned via the batch.</summary>
    [DataContract]
    public sealed class OperationRecord
    {
        public OperationRecord() { Init(); }

        [OnDeserializing]
        private void OnDeserializing(StreamingContext c) { Init(); }

        private void Init()
        {
            Before = new List<RegistryValueSnapshot>();
            After = new List<RegistryValueSnapshot>();
            Skipped = new List<SkippedItem>();
        }

        [DataMember(Order = 1)] public string OperationId { get; set; }
        [DataMember(Order = 2)] public string FeatureId { get; set; }
        [DataMember(Order = 3)] public string FeatureName { get; set; }
        /// <summary>OperationStatus name.</summary>
        [DataMember(Order = 4)] public string Status { get; set; }
        [DataMember(Order = 5)] public string StartedUtc { get; set; }
        [DataMember(Order = 6)] public long DurationMs { get; set; }
        [DataMember(Order = 7)] public string Message { get; set; }
        [DataMember(Order = 8)] public string TechnicalDetails { get; set; }
        /// <summary>Reversibility name. "None"/"Manual" mean SWAT cannot undo this.</summary>
        [DataMember(Order = 9)] public string Reversibility { get; set; }
        [DataMember(Order = 10)] public long BytesAffected { get; set; }
        [DataMember(Order = 11)] public bool BytesMeasured { get; set; }
        [DataMember(Order = 12)] public List<RegistryValueSnapshot> Before { get; set; }
        [DataMember(Order = 13)] public List<RegistryValueSnapshot> After { get; set; }
        [DataMember(Order = 14)] public string BeforeState { get; set; }
        [DataMember(Order = 15)] public string AfterState { get; set; }
        [DataMember(Order = 16)] public bool VerificationRan { get; set; }
        [DataMember(Order = 17)] public bool VerificationPassed { get; set; }
        [DataMember(Order = 18)] public string VerificationMessage { get; set; }
        [DataMember(Order = 19)] public List<SkippedItem> Skipped { get; set; }
        /// <summary>RestartType name, or "None".</summary>
        [DataMember(Order = 20)] public string RestartNeeded { get; set; }
        [DataMember(Order = 21)] public string RevertedUtc { get; set; }
        [DataMember(Order = 22)] public string RevertBatchId { get; set; }
        [DataMember(Order = 23)] public string Label { get; set; }
        [DataMember(Order = 24)] public string[] FixWith { get; set; }

        [IgnoreDataMember]
        public OperationStatus StatusValue
        {
            get
            {
                OperationStatus s;
                return Enum.TryParse(Status, out s) ? s : OperationStatus.Failed;
            }
            set { Status = value.ToString(); }
        }

        [IgnoreDataMember]
        public bool IsReverted { get { return !string.IsNullOrEmpty(RevertedUtc); } }

        [IgnoreDataMember]
        public DateTime? Started
        {
            get
            {
                DateTime d;
                return DateTime.TryParse(StartedUtc, CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind, out d) ? (DateTime?)d : null;
            }
        }
    }

    /// <summary>A timestamped group of operations: the unit stored under backups\&lt;BatchId&gt;\manifest.json.</summary>
    [DataContract]
    public sealed class BatchManifest
    {
        public const int CurrentSchema = 1;

        public BatchManifest() { Init(); }

        [OnDeserializing]
        private void OnDeserializing(StreamingContext c) { Init(); }

        private void Init() { Operations = new List<OperationRecord>(); }

        [DataMember(Order = 1)] public int SchemaVersion { get; set; } = CurrentSchema;
        [DataMember(Order = 2)] public string BatchId { get; set; }
        /// <summary>"Apply" or "Rollback".</summary>
        [DataMember(Order = 3)] public string Kind { get; set; }
        [DataMember(Order = 4)] public string StartedUtc { get; set; }
        [DataMember(Order = 5)] public string CompletedUtc { get; set; }
        [DataMember(Order = 6)] public string AppVersion { get; set; }
        [DataMember(Order = 7)] public string OsBuild { get; set; }
        [DataMember(Order = 8)] public bool Elevated { get; set; }
        [DataMember(Order = 9)] public List<OperationRecord> Operations { get; set; }
        [DataMember(Order = 10)] public bool Completed { get; set; }

        public static string Stamp(DateTime utc) { return utc.ToString("o", CultureInfo.InvariantCulture); }
    }
}

