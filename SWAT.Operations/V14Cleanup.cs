using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using SWAT.Core;

namespace SWAT.Operations
{
    // ============================================================ CLEAN.BROWSER

    public sealed class BrowserInfo
    {
        public string Key { get; set; }
        public string Name { get; set; }
        public string ProcessName { get; set; }
        public List<string> CacheRoots { get; } = new List<string>();
    }

    /// <summary>Finds cache folders only (never cookies, passwords, history, bookmarks or sessions).</summary>
    public static class BrowserLocator
    {
        public static List<BrowserInfo> Find(string localAppData)
        {
            var list = new List<BrowserInfo>();
            AddChromium(list, "EDGE", "Microsoft Edge", "msedge", Path.Combine(localAppData, @"Microsoft\Edge\User Data"));
            AddChromium(list, "CHROME", "Google Chrome", "chrome", Path.Combine(localAppData, @"Google\Chrome\User Data"));
            AddChromium(list, "BRAVE", "Brave", "brave", Path.Combine(localAppData, @"BraveSoftware\Brave-Browser\User Data"));
            var ff = Path.Combine(localAppData, @"Mozilla\Firefox\Profiles");
            if (Directory.Exists(ff))
            {
                var b = new BrowserInfo { Key = "FIREFOX", Name = "Mozilla Firefox", ProcessName = "firefox" };
                foreach (var p in SafeDirs(ff)) { var c = Path.Combine(p, "cache2"); if (Directory.Exists(c)) b.CacheRoots.Add(c); }
                if (b.CacheRoots.Count > 0) list.Add(b);
            }
            return list;
        }

        private static void AddChromium(List<BrowserInfo> list, string key, string name, string proc, string userData)
        {
            if (!Directory.Exists(userData)) return;
            var b = new BrowserInfo { Key = key, Name = name, ProcessName = proc };
            foreach (var p in SafeDirs(userData).Where(d => { var n = Path.GetFileName(d); return n == "Default" || n.StartsWith("Profile ", StringComparison.Ordinal); }))
                foreach (var sub in new[] { @"Cache\Cache_Data", "Code Cache", "GPUCache" })
                {
                    var c = Path.Combine(p, sub);
                    if (Directory.Exists(c)) b.CacheRoots.Add(c);
                }
            if (b.CacheRoots.Count > 0) list.Add(b);
        }

        private static IEnumerable<string> SafeDirs(string root)
        {
            try
            {
                return new DirectoryInfo(root).GetDirectories()
                    .Where(d => (d.Attributes & FileAttributes.ReparsePoint) == 0).Select(d => d.FullName).ToList();
            }
            catch { return new string[0]; }
        }
    }

    /// <summary>CLEAN.BROWSER_xxx - clears one browser's cache folders. Skipped while the browser is open; SWAT never closes it.</summary>
    public sealed class BrowserCacheFeature : FeatureBase
    {
        private readonly List<TempCleanupScanner> _scanners;
        private readonly Func<bool> _isRunning;
        private readonly List<string> _deleted = new List<string>();

        public BrowserCacheFeature(FeatureServices s, BrowserInfo browser, string allowedParent, Func<bool> isRunning = null)
            : base(new FeatureMetadata
            {
                Id = "CLEAN.BROWSER_" + browser.Key, Category = FeatureCategory.Cleanup, Kind = FeatureKind.Cleanup,
                Name = browser.Name + " cache", Risk = RiskTier.Moderate, Scope = ChangeScope.CurrentUser,
                Reversibility = Reversibility.None, DetectIsExpensive = true,
                Description = "Cached web pages and images. Passwords, cookies, history, bookmarks and open tabs are kept."
            }, s)
        {
            Browser = browser;
            _scanners = browser.CacheRoots.Select(r => new TempCleanupScanner(r, allowedParent, TimeSpan.Zero)).ToList();
            _isRunning = isRunning ?? (() =>
            {
                var procs = Process.GetProcessesByName(browser.ProcessName);
                foreach (var p in procs) p.Dispose();
                return procs.Length > 0;
            });
        }

        public BrowserInfo Browser { get; private set; }

        public override Task<DetectResult> DetectAsync(CancellationToken ct)
        {
            var gate = GateOs();
            if (gate != null) return Task.FromResult(gate);
            if (_isRunning())
                return Task.FromResult(new DetectResult
                {
                    Availability = Availability.Unavailable,
                    Reason = "Close " + Browser.Name + " to clean it. SWAT never closes your browser.",
                    CurrentState = "Browser is open"
                });
            return Task.Run(() =>
            {
                long bytes = 0; int files = 0;
                foreach (var sc in _scanners)
                {
                    if (sc.Validate() != null) continue;
                    var r = sc.Scan(ct);
                    bytes += r.TotalBytes; files += r.Files.Count;
                }
                return new DetectResult
                {
                    Availability = files > 0 ? Availability.Available : Availability.AlreadyConfigured,
                    EstimatedBytes = bytes, ItemCount = files,
                    CurrentState = files + " cached file(s)",
                    Reason = files > 0 ? null : "Nothing to clean."
                };
            }, ct);
        }

        public override Task<ApplyResult> ApplyAsync(IProgress<string> progress, CancellationToken ct)
        {
            _deleted.Clear();
            var res = new ApplyResult();
            if (_isRunning())
            {
                res.Status = OperationStatus.Skipped;
                res.Message = Browser.Name + " is open, so its cache was left alone.";
                return Task.FromResult(res);
            }
            long bytes = 0; int failed = 0;
            foreach (var sc in _scanners)
            {
                if (sc.Validate() != null) continue;
                var del = sc.Delete(sc.Scan(ct), progress, ct);
                bytes += del.BytesDeleted;
                _deleted.AddRange(del.DeletedFiles);
                failed += del.Failed.Count;
                foreach (var f in del.Failed.Take(50)) res.Skipped.Add(f);
            }
            res.BytesAffected = bytes;
            res.Status = failed == 0 ? OperationStatus.Success : _deleted.Count > 0 ? OperationStatus.Partial : OperationStatus.Failed;
            res.Message = "Cleared " + SizeFormat.Bytes(bytes) + " from the " + Browser.Name + " cache." + (failed > 0 ? " " + failed + " file(s) were in use." : "");
            return Task.FromResult(res);
        }

        public override Task<VerifyResult> VerifyAsync(CancellationToken ct)
        {
            var still = _deleted.Count(File.Exists);
            return Task.FromResult(still == 0 ? VerifyResult.Ok("Re-checked: removed cache files are gone.") : VerifyResult.Fail(still + " file(s) are still there."));
        }
    }

    // ============================================================ CLEAN.LARGE / CLEAN.DUPLICATES

    public sealed class ReviewFile
    {
        public string Path { get; set; }
        public long Length { get; set; }
        public DateTime LastWriteUtc { get; set; }
    }

    public sealed class DuplicateGroup
    {
        public string Hash { get; set; }
        public long Length { get; set; }
        public List<string> Paths { get; } = new List<string>();
    }

    public sealed class FileReviewResult
    {
        public List<ReviewFile> Large { get; } = new List<ReviewFile>();
        public List<DuplicateGroup> Duplicates { get; } = new List<DuplicateGroup>();
        public int FilesLookedAt { get; set; }
        public int Skipped { get; set; }
        public bool Cancelled { get; set; }
    }

    /// <summary>
    /// Read-only review of the user's own folders. Never follows links, skips hidden/system files and cloud
    /// placeholders (so nothing is downloaded), and only calls files duplicates after a full SHA-256 match.
    /// </summary>
    public sealed class FileReviewScanner
    {
        public const long DefaultLargeBytes = 250L * 1024 * 1024;
        public const long DefaultMinDuplicateBytes = 1L * 1024 * 1024;
        public const int MaxLarge = 100;
        private const FileAttributes RecallOnOpen = (FileAttributes)0x00040000;
        private const FileAttributes RecallOnDataAccess = (FileAttributes)0x00400000;

        private readonly List<string> _roots;
        private readonly long _large, _minDup;

        public FileReviewScanner(IEnumerable<string> roots, long largeBytes = DefaultLargeBytes, long minDuplicateBytes = DefaultMinDuplicateBytes)
        {
            _roots = roots.Where(r => !string.IsNullOrWhiteSpace(r) && Directory.Exists(r))
                .Select(r => System.IO.Path.GetFullPath(r).TrimEnd('\\')).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            _large = largeBytes; _minDup = minDuplicateBytes;
        }

        public IReadOnlyList<string> Roots { get { return _roots; } }

        public static IEnumerable<string> DefaultRoots()
        {
            var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return new[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                System.IO.Path.Combine(profile, "Downloads"),
                Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
                Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),
                Environment.GetFolderPath(Environment.SpecialFolder.MyMusic)
            };
        }

        private static bool Skip(FileAttributes a)
        {
            return (a & (FileAttributes.ReparsePoint | FileAttributes.Hidden | FileAttributes.System | FileAttributes.Offline | RecallOnOpen | RecallOnDataAccess)) != 0;
        }

        public bool IsInsideRoots(string path)
        {
            try
            {
                var full = System.IO.Path.GetFullPath(path);
                return _roots.Any(r => full.StartsWith(r + "\\", StringComparison.OrdinalIgnoreCase));
            }
            catch { return false; }
        }

        public FileReviewResult Scan(IProgress<string> progress, CancellationToken ct)
        {
            var result = new FileReviewResult();
            var bySize = new Dictionary<long, List<FileInfo>>();
            var large = new List<ReviewFile>();
            foreach (var root in _roots)
            {
                var stack = new Stack<DirectoryInfo>();
                stack.Push(new DirectoryInfo(root));
                while (stack.Count > 0)
                {
                    if (ct.IsCancellationRequested) { result.Cancelled = true; return result; }
                    var dir = stack.Pop();
                    FileSystemInfo[] entries;
                    try { entries = dir.GetFileSystemInfos(); } catch { result.Skipped++; continue; }
                    foreach (var e in entries)
                    {
                        try
                        {
                            if (Skip(e.Attributes)) { result.Skipped++; continue; }
                            var d = e as DirectoryInfo;
                            if (d != null) { stack.Push(d); continue; }
                            var f = (FileInfo)e;
                            result.FilesLookedAt++;
                            if (f.Length >= _large) large.Add(new ReviewFile { Path = f.FullName, Length = f.Length, LastWriteUtc = f.LastWriteTimeUtc });
                            if (f.Length >= _minDup)
                            {
                                List<FileInfo> l;
                                if (!bySize.TryGetValue(f.Length, out l)) bySize[f.Length] = l = new List<FileInfo>();
                                l.Add(f);
                            }
                        }
                        catch { result.Skipped++; }
                    }
                    if (progress != null && result.FilesLookedAt % 2000 == 0) progress.Report("Looked at " + result.FilesLookedAt.ToString("N0") + " files");
                }
            }
            result.Large.AddRange(large.OrderByDescending(x => x.Length).Take(MaxLarge));

            foreach (var group in bySize.Where(g => g.Value.Count > 1).OrderByDescending(g => g.Key))
            {
                var byHash = new Dictionary<string, List<string>>();
                foreach (var f in group.Value)
                {
                    if (ct.IsCancellationRequested) { result.Cancelled = true; return result; }
                    var h = Hash(f.FullName, ct);
                    if (h == null) { result.Skipped++; continue; }
                    List<string> l;
                    if (!byHash.TryGetValue(h, out l)) byHash[h] = l = new List<string>();
                    l.Add(f.FullName);
                }
                foreach (var kv in byHash.Where(k => k.Value.Count > 1))
                {
                    var g = new DuplicateGroup { Hash = kv.Key, Length = group.Key };
                    g.Paths.AddRange(kv.Value.OrderBy(p => p, StringComparer.OrdinalIgnoreCase));
                    result.Duplicates.Add(g);
                }
            }
            return result;
        }

        private static string Hash(string path, CancellationToken ct)
        {
            try
            {
                using (var sha = SHA256.Create())
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.SequentialScan))
                {
                    var buf = new byte[1 << 16];
                    int n;
                    while ((n = fs.Read(buf, 0, buf.Length)) > 0)
                    {
                        ct.ThrowIfCancellationRequested();
                        sha.TransformBlock(buf, 0, n, null, 0);
                    }
                    sha.TransformFinalBlock(buf, 0, 0);
                    return BitConverter.ToString(sha.Hash).Replace("-", "");
                }
            }
            catch (OperationCanceledException) { throw; }
            catch { return null; }
        }
    }

    /// <summary>
    /// CLEAN.LARGE / CLEAN.DUPLICATES - moves files the user ticked to the Recycle Bin (restorable from there).
    /// For duplicates it refuses any selection that would leave a group with no copy.
    /// </summary>
    public sealed class RecycleFilesFeature : FeatureBase, IChoiceFeature
    {
        public const string LargeId = "CLEAN.LARGE";
        public const string DuplicatesId = "CLEAN.DUPLICATES";

        private readonly FileReviewScanner _scanner;
        private readonly Func<IEnumerable<DuplicateGroup>> _groups;
        private HashSet<string> _selected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private List<string> _confirmed = new List<string>();
        private readonly List<string> _moved = new List<string>();
        private readonly List<SkippedItem> _refused = new List<SkippedItem>();

        public RecycleFilesFeature(FeatureServices s, string id, FileReviewScanner scanner, Func<IEnumerable<DuplicateGroup>> groups = null)
            : base(new FeatureMetadata
            {
                Id = id, Category = FeatureCategory.Cleanup, Kind = FeatureKind.Cleanup,
                Name = id == DuplicatesId ? "Duplicate files" : "Large files",
                Risk = RiskTier.Advanced, Scope = ChangeScope.CurrentUser, Reversibility = Reversibility.Manual
            }, s)
        {
            _scanner = scanner;
            _groups = groups;
        }

        public IReadOnlyCollection<string> SelectedChoices { get { return _selected; } }
        public void SetSelectedChoices(IEnumerable<string> ids)
        {
            _selected = new HashSet<string>((ids ?? new string[0]).Where(i => !string.IsNullOrWhiteSpace(i) && !i.Any(char.IsControl)), StringComparer.OrdinalIgnoreCase);
        }

        public override Task<DetectResult> DetectAsync(CancellationToken ct)
        {
            _refused.Clear();
            var ok = new List<string>();
            foreach (var p in _selected)
            {
                string why = null;
                try
                {
                    if (!_scanner.IsInsideRoots(p)) why = "Not in a folder SWAT reviewed";
                    else if (!File.Exists(p)) why = "No longer exists";
                    else if ((File.GetAttributes(p) & FileAttributes.ReparsePoint) != 0) why = "Is a link";
                }
                catch { why = "Couldn't be checked"; }
                if (why == null) ok.Add(p); else _refused.Add(new SkippedItem(p, why));
            }
            if (_groups != null)
            {
                foreach (var g in _groups())
                {
                    var existing = g.Paths.Where(File.Exists).ToList();
                    if (existing.Count > 0 && existing.All(x => ok.Contains(x, StringComparer.OrdinalIgnoreCase)))
                    {
                        // Keep the first copy no matter what was ticked.
                        ok.RemoveAll(x => string.Equals(x, existing[0], StringComparison.OrdinalIgnoreCase));
                        _refused.Add(new SkippedItem(existing[0], "Kept: it was the last copy"));
                    }
                }
            }
            _confirmed = ok;
            var r = new DetectResult();
            if (Services.Recycler == null) { r.Availability = Availability.Unavailable; r.Reason = "The Recycle Bin isn't available."; }
            else if (ok.Count == 0) { r.Availability = Availability.AlreadyConfigured; r.Reason = "Nothing selected can be moved."; }
            else r.Availability = Availability.Available;
            r.CurrentState = ok.Count + " file(s) to move to the Recycle Bin";
            return Task.FromResult(r);
        }

        public override Task<ApplyResult> ApplyAsync(IProgress<string> progress, CancellationToken ct)
        {
            _moved.Clear();
            var res = new ApplyResult();
            foreach (var x in _refused) res.Skipped.Add(x);
            long bytes = 0;
            foreach (var p in _confirmed)
            {
                if (ct.IsCancellationRequested) { res.Skipped.Add(new SkippedItem(p, "Cancelled")); continue; }
                long len = 0;
                try { len = new FileInfo(p).Length; } catch { }
                string err;
                if (Services.Recycler.SendToRecycleBin(p, out err)) { _moved.Add(p); bytes += len; }
                else res.Skipped.Add(new SkippedItem(p, err));
            }
            res.BytesAffected = bytes;
            res.Status = _moved.Count == 0 ? OperationStatus.Failed : res.Skipped.Count > 0 ? OperationStatus.Partial : OperationStatus.Success;
            res.Message = "Moved " + _moved.Count + " file(s), " + SizeFormat.Bytes(bytes) + ", to the Recycle Bin. You can restore them from there."
                + (res.Skipped.Count > 0 ? " " + res.Skipped.Count + " left alone." : "");
            return Task.FromResult(res);
        }

        public override Task<VerifyResult> VerifyAsync(CancellationToken ct)
        {
            var still = _moved.Count(File.Exists);
            return Task.FromResult(still == 0 ? VerifyResult.Ok("Re-checked: the moved files are no longer in their folders.") : VerifyResult.Fail(still + " file(s) are still in place."));
        }
    }
}
