using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SWAT.Core
{
    /// <summary>Reads/writes operation journals under %LOCALAPPDATA%\SWAT\backups\&lt;BatchId&gt;\manifest.json.</summary>
    public sealed class HistoryStore : IJournal
    {
        public const int MaxBatches = 200;

        private readonly AppPaths _paths;
        private readonly ILogger _log;
        private readonly object _lock = new object();

        public HistoryStore(AppPaths paths, ILogger log)
        {
            _paths = paths;
            _log = log ?? NullLogger.Instance;
        }

        public int UnreadableCount { get; private set; }

        public static string NewBatchId()
        {
            return DateTime.UtcNow.ToString("yyyyMMdd-HHmmssfff") + "-" + Guid.NewGuid().ToString("N").Substring(0, 4);
        }

        public void Save(BatchManifest batch)
        {
            lock (_lock)
            {
                AppPaths.EnsureSecureDirectory(_paths.Backups, _log);
                var dir = Path.Combine(_paths.Backups, batch.BatchId);
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                JsonFile.WriteAtomic(Path.Combine(dir, "manifest.json"), JsonFile.Serialize(batch));
            }
        }

        /// <summary>All readable batches, newest first. Unreadable or newer-schema files are counted, not loaded.</summary>
        public List<BatchManifest> LoadAll()
        {
            var list = new List<BatchManifest>();
            int bad = 0;
            lock (_lock)
            {
                if (Directory.Exists(_paths.Backups))
                {
                    foreach (var dir in Directory.GetDirectories(_paths.Backups))
                    {
                        var file = Path.Combine(dir, "manifest.json");
                        if (!File.Exists(file)) continue;
                        try
                        {
                            var m = JsonFile.Deserialize<BatchManifest>(File.ReadAllText(file));
                            if (m == null || m.SchemaVersion > BatchManifest.CurrentSchema)
                            {
                                bad++;
                                _log.Warn("Skipping manifest with unsupported schema: " + Path.GetFileName(dir));
                                continue;
                            }
                            if (string.IsNullOrEmpty(m.BatchId)) m.BatchId = Path.GetFileName(dir);
                            list.Add(m);
                        }
                        catch (Exception ex)
                        {
                            bad++;
                            _log.Error("Unreadable manifest " + Path.GetFileName(dir), ex);
                        }
                    }
                }
            }
            UnreadableCount = bad;
            return list.OrderByDescending(b => b.StartedUtc ?? "").ToList();
        }

        /// <summary>
        /// Operations still marked Running belong to a process that ended unexpectedly. Mark them Interrupted
        /// so history never claims success for work that may be half done.
        /// </summary>
        public int RecoverInterrupted()
        {
            int fixedCount = 0;
            foreach (var b in LoadAll())
            {
                bool changed = false;
                foreach (var op in b.Operations)
                {
                    if (op.StatusValue == OperationStatus.Running || op.StatusValue == OperationStatus.Pending)
                    {
                        op.StatusValue = OperationStatus.Interrupted;
                        op.Message = "SWAT closed before this operation finished. Check the current state and rescan.";
                        changed = true;
                        fixedCount++;
                    }
                }
                if (changed)
                {
                    b.Completed = true;
                    b.CompletedUtc = BatchManifest.Stamp(DateTime.UtcNow);
                    Save(b);
                }
            }
            if (fixedCount > 0) _log.Warn("Marked " + fixedCount + " unfinished operation(s) as Interrupted.");
            return fixedCount;
        }

        /// <summary>Keeps the newest MaxBatches journals. Older ones are removed.</summary>
        public void Prune()
        {
            var all = LoadAll();
            foreach (var old in all.Skip(MaxBatches))
            {
                try { Directory.Delete(Path.Combine(_paths.Backups, old.BatchId), true); }
                catch (Exception ex) { _log.Warn("Could not prune " + old.BatchId + ": " + ex.Message); }
            }
        }
    }
}

