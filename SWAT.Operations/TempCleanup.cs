using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SWAT.Core;

namespace SWAT.Operations
{
    public sealed class TempCandidate
    {
        public string Path { get; set; }
        public long Length { get; set; }
    }

    public sealed class TempScanResult
    {
        public List<TempCandidate> Files { get; } = new List<TempCandidate>();
        public List<string> Directories { get; } = new List<string>();
        /// <summary>Items deliberately left alone (too new, system files, links) or unreadable.</summary>
        public List<SkippedItem> Excluded { get; } = new List<SkippedItem>();
        public long TotalBytes { get { return Files.Sum(f => f.Length); } }
        public bool Cancelled { get; set; }
    }

    public sealed class TempDeleteResult
    {
        public List<string> DeletedFiles { get; } = new List<string>();
        public long BytesDeleted { get; set; }
        public int DirectoriesRemoved { get; set; }
        /// <summary>Files SWAT tried to delete but could not (locked, access denied).</summary>
        public List<SkippedItem> Failed { get; } = new List<SkippedItem>();
        public bool Cancelled { get; set; }
    }

    /// <summary>
    /// Deletes files only inside one approved root. Individually deletes files, never follows links
    /// (junctions/symlinks), never deletes the root, and skips recent, in-use and system files.
    /// </summary>
    public sealed class TempCleanupScanner
    {
        public static readonly TimeSpan DefaultMinAge = TimeSpan.FromHours(24);

        private readonly string _root;
        private readonly string _allowedParent;
        private readonly TimeSpan _minAge;
        private readonly Func<DateTime> _nowUtc;

        public TempCleanupScanner(string root, string allowedParent, TimeSpan minAge, Func<DateTime> nowUtc = null)
        {
            _root = root;
            _allowedParent = allowedParent;
            _minAge = minAge;
            _nowUtc = nowUtc ?? (() => DateTime.UtcNow);
        }

        /// <summary>Returns null when the root is safe to clean, otherwise a plain-English reason.</summary>
        public string Validate()
        {
            try
            {
                if (string.IsNullOrWhiteSpace(_root) || string.IsNullOrWhiteSpace(_allowedParent))
                    return "The temporary folder location could not be determined.";
                if (!Path.IsPathRooted(_root)) return "The temporary folder path is not an absolute path.";

                var full = TrimSep(Path.GetFullPath(_root));
                var parent = TrimSep(Path.GetFullPath(_allowedParent));

                if (full.StartsWith(@"\\", StringComparison.Ordinal))
                    return "The temporary folder is on a network location. SWAT does not clean network locations.";
                if (string.Equals(TrimSep(Path.GetPathRoot(full) ?? ""), full, StringComparison.OrdinalIgnoreCase))
                    return "The temporary folder is a drive root. SWAT will not clean it.";
                if (!full.StartsWith(parent + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    return "The temporary folder is outside your user profile, so SWAT will not clean it.";
                if (!Directory.Exists(full)) return "The temporary folder does not exist.";
                if ((File.GetAttributes(full) & FileAttributes.ReparsePoint) != 0)
                    return "The temporary folder is a link to another location. SWAT will not follow it.";
                return null;
            }
            catch (Exception ex)
            {
                return "The temporary folder could not be checked (" + ex.Message + ").";
            }
        }

        private static string TrimSep(string p)
        {
            return p.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }

        public TempScanResult Scan(CancellationToken ct)
        {
            var result = new TempScanResult();
            var reason = Validate();
            if (reason != null)
            {
                result.Excluded.Add(new SkippedItem(_root, reason));
                return result;
            }

            var cutoff = _nowUtc() - _minAge;
            var stack = new Stack<string>();
            stack.Push(TrimSep(Path.GetFullPath(_root)));

            while (stack.Count > 0)
            {
                if (ct.IsCancellationRequested) { result.Cancelled = true; break; }
                var dir = stack.Pop();
                IEnumerable<FileSystemInfo> entries;
                try { entries = new DirectoryInfo(dir).EnumerateFileSystemInfos().ToList(); }
                catch (Exception ex)
                {
                    result.Excluded.Add(new SkippedItem(dir, "Could not read folder: " + Short(ex)));
                    continue;
                }

                foreach (var e in entries)
                {
                    if (ct.IsCancellationRequested) { result.Cancelled = true; break; }
                    try
                    {
                        if ((e.Attributes & FileAttributes.ReparsePoint) != 0)
                        {
                            result.Excluded.Add(new SkippedItem(e.FullName, "Link to another location (not followed)"));
                            continue;
                        }
                        if ((e.Attributes & FileAttributes.Directory) != 0)
                        {
                            stack.Push(e.FullName);
                            if (e.LastWriteTimeUtc < cutoff) result.Directories.Add(e.FullName);
                            continue;
                        }
                        if ((e.Attributes & FileAttributes.System) != 0)
                        {
                            result.Excluded.Add(new SkippedItem(e.FullName, "System file"));
                            continue;
                        }
                        var newest = e.LastWriteTimeUtc > e.CreationTimeUtc ? e.LastWriteTimeUtc : e.CreationTimeUtc;
                        if (newest >= cutoff)
                        {
                            result.Excluded.Add(new SkippedItem(e.FullName, "Changed within the last " + (int)_minAge.TotalHours + " hours"));
                            continue;
                        }
                        result.Files.Add(new TempCandidate { Path = e.FullName, Length = ((FileInfo)e).Length });
                    }
                    catch (Exception ex)
                    {
                        result.Excluded.Add(new SkippedItem(e.FullName, "Could not inspect: " + Short(ex)));
                    }
                }
            }
            return result;
        }

        public TempDeleteResult Delete(TempScanResult scan, IProgress<string> progress, CancellationToken ct)
        {
            var result = new TempDeleteResult();
            if (Validate() != null) return result;

            int done = 0;
            foreach (var c in scan.Files)
            {
                if (ct.IsCancellationRequested) { result.Cancelled = true; break; }
                try
                {
                    var fi = new FileInfo(c.Path);
                    if (!fi.Exists) continue; // already gone
                    if ((fi.Attributes & FileAttributes.ReparsePoint) != 0)
                    {
                        result.Failed.Add(new SkippedItem(c.Path, "Became a link; left alone"));
                        continue;
                    }
                    if ((fi.Attributes & FileAttributes.ReadOnly) != 0)
                        fi.Attributes &= ~FileAttributes.ReadOnly;
                    fi.Delete();
                    result.DeletedFiles.Add(c.Path);
                    result.BytesDeleted += c.Length;
                }
                catch (UnauthorizedAccessException)
                {
                    result.Failed.Add(new SkippedItem(c.Path, "Access denied"));
                }
                catch (IOException)
                {
                    result.Failed.Add(new SkippedItem(c.Path, "In use or locked by another program"));
                }
                catch (Exception ex)
                {
                    result.Failed.Add(new SkippedItem(c.Path, Short(ex)));
                }
                done++;
                if (progress != null && done % 200 == 0)
                    progress.Report("Processed " + done + " of " + scan.Files.Count + " files");
            }

            // Remove old folders that are now empty, deepest first. Never the root; never non-empty folders.
            if (!result.Cancelled)
            {
                foreach (var d in scan.Directories.OrderByDescending(x => x.Length))
                {
                    if (ct.IsCancellationRequested) { result.Cancelled = true; break; }
                    try
                    {
                        var di = new DirectoryInfo(d);
                        if (!di.Exists) continue;
                        if ((di.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                        if (di.EnumerateFileSystemInfos().Any()) continue;
                        di.Delete(false);
                        result.DirectoriesRemoved++;
                    }
                    catch { /* leave it; it is only an empty folder */ }
                }
            }
            return result;
        }

        private static string Short(Exception ex)
        {
            if (ex is UnauthorizedAccessException) return "Access denied";
            if (ex is PathTooLongException) return "Path too long";
            if (ex is IOException) return "In use or unavailable";
            return ex.GetType().Name;
        }
    }

    /// <summary>CLEAN.TEMP - removes old files from the current user's temporary folder. Irreversible.</summary>
    public sealed class CleanTempFeature : FeatureBase
    {
        public const string FeatureId = "CLEAN.TEMP";
        private const int MaxRecordedSkips = 200;

        private readonly TempCleanupScanner _scanner;
        private TempScanResult _lastScan;
        private TempDeleteResult _lastDelete;

        public CleanTempFeature(FeatureServices s, TempCleanupScanner scanner = null)
            : base(new FeatureMetadata
            {
                Id = FeatureId,
                Category = FeatureCategory.Cleanup,
                Name = "User temporary files",
                Description = "Delete old temporary files from your user temp folder. Recent and in-use files are skipped.",
                HelpText = "Only files in your own temp folder that haven't changed in 24 hours are removed, one by one. "
                         + "The folder itself, links to other locations and system files are never touched. Deleted files cannot be restored.",
                Kind = FeatureKind.Cleanup,
                Risk = RiskTier.Safe,
                Scope = ChangeScope.CurrentUser,
                Reversibility = Reversibility.None,
                DetectIsExpensive = true,
                SearchTerms = new[] { "temp", "temporary", "cleanup", "clean", "junk", "free space", "disk" }
            }, s)
        {
            _scanner = scanner ?? new TempCleanupScanner(
                Path.GetTempPath(),
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                TempCleanupScanner.DefaultMinAge);
        }

        public override Task<DetectResult> DetectAsync(CancellationToken ct)
        {
            var gate = GateOs();
            if (gate != null) return Task.FromResult(gate);

            var reason = _scanner.Validate();
            if (reason != null)
            {
                return Task.FromResult(new DetectResult
                {
                    Availability = Availability.Unavailable,
                    Reason = reason,
                    CurrentState = "Not scanned"
                });
            }

            return Task.Run(() =>
            {
                var scan = _scanner.Scan(ct);
                ct.ThrowIfCancellationRequested();
                _lastScan = scan;

                var r = new DetectResult
                {
                    ItemCount = scan.Files.Count,
                    EstimatedBytes = scan.TotalBytes,
                    SettingsUri = "ms-settings:storagesense"
                };
                r.CurrentState = scan.Files.Count == 0
                    ? "Nothing eligible to clean"
                    : scan.Files.Count.ToString("N0") + " files, about " + SizeFormat.Bytes(scan.TotalBytes) + " (estimated)";
                r.ProposedState = "Delete those files";
                if (scan.Files.Count == 0)
                {
                    r.Availability = Availability.AlreadyConfigured;
                    r.Reason = "Nothing eligible to clean right now.";
                }
                else r.Availability = Availability.Available;

                r.Details.Add(new DetailItem("Eligible files", scan.Files.Count.ToString("N0")));
                r.Details.Add(new DetailItem("Estimated size", SizeFormat.Bytes(scan.TotalBytes)));
                r.Details.Add(new DetailItem("Left alone", scan.Excluded.Count.ToString("N0") + " items (recent, in use, system files, links, or unreadable)"));
                foreach (var g in scan.Excluded.GroupBy(e => e.Reason).OrderByDescending(g => g.Count()).Take(5))
                    r.Details.Add(new DetailItem("Left alone", g.Key + ": " + g.Count().ToString("N0")));
                return r;
            }, ct);
        }

        public override async Task<PreviewResult> PreviewAsync(CancellationToken ct)
        {
            var d = await DetectAsync(ct).ConfigureAwait(false);
            var p = new PreviewResult { IsDestructive = true };
            var scan = _lastScan;
            if (scan == null || d.Availability != Availability.Available)
            {
                p.Summary = d.Reason ?? "Nothing to clean.";
                return p;
            }
            p.Summary = scan.Files.Count.ToString("N0") + " files, about " + SizeFormat.Bytes(scan.TotalBytes);
            p.ConfirmationText = "This permanently deletes " + scan.Files.Count.ToString("N0") + " old temporary files ("
                + SizeFormat.Bytes(scan.TotalBytes) + ") from your temp folder. Deleted files cannot be restored.";
            p.Lines.Add("Folder: " + Path.GetTempPath());
            p.Lines.Add("Left alone: " + scan.Excluded.Count.ToString("N0") + " items");
            p.Lines.Add("Examples of files to be deleted:");
            foreach (var f in scan.Files.Take(8)) p.Lines.Add("   " + f.Path);
            if (scan.Files.Count > 8) p.Lines.Add("   ... and " + (scan.Files.Count - 8).ToString("N0") + " more");
            return p;
        }

        public override Task<ApplyResult> ApplyAsync(IProgress<string> progress, CancellationToken ct)
        {
            // Always rescan so deletion uses the current state, not a stale preview.
            var scan = _scanner.Scan(ct);
            var del = _scanner.Delete(scan, progress, ct);
            _lastDelete = del;

            var res = new ApplyResult { BytesAffected = del.BytesDeleted };
            foreach (var f in del.Failed.Take(MaxRecordedSkips)) res.Skipped.Add(f);
            if (del.Failed.Count > MaxRecordedSkips)
                res.Skipped.Add(new SkippedItem("(more)", (del.Failed.Count - MaxRecordedSkips) + " additional files were also skipped"));

            var msg = "Deleted " + del.DeletedFiles.Count.ToString("N0") + " files (" + SizeFormat.Bytes(del.BytesDeleted) + ")";
            if (del.DirectoriesRemoved > 0) msg += " and " + del.DirectoriesRemoved + " empty folders";
            msg += ". Left alone: " + scan.Excluded.Count.ToString("N0") + " items.";
            if (del.Failed.Count > 0) msg += " Could not delete " + del.Failed.Count.ToString("N0") + " files (in use or access denied).";

            if (del.Cancelled || scan.Cancelled)
            {
                res.Status = OperationStatus.Cancelled;
                msg = "Cancelled. " + msg + " Files already deleted cannot be restored.";
            }
            else if (del.Failed.Count > 0 && del.DeletedFiles.Count == 0)
            {
                res.Status = OperationStatus.Failed;
                msg = "Nothing was deleted: every eligible file was in use or access was denied. " + msg + " Close other programs and try again.";
            }
            else res.Status = del.Failed.Count > 0 ? OperationStatus.Partial : OperationStatus.Success;

            res.Message = msg;
            return Task.FromResult(res);
        }

        public override Task<VerifyResult> VerifyAsync(CancellationToken ct)
        {
            var del = _lastDelete;
            if (del == null) return Task.FromResult(VerifyResult.Fail("No delete result was recorded."));
            var stillThere = del.DeletedFiles.Count(File.Exists);
            return Task.FromResult(stillThere == 0
                ? VerifyResult.Ok("Re-checked: all " + del.DeletedFiles.Count.ToString("N0") + " deleted files are gone, recovering " + SizeFormat.Bytes(del.BytesDeleted) + ".")
                : VerifyResult.Fail(stillThere + " files reported as deleted are still present."));
        }
    }
}
