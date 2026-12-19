using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SWAT.Core;

namespace SWAT.Operations
{
    /// <summary>CLEAN.RECYCLE - empties the Recycle Bin through the Windows shell.</summary>
    public sealed class RecycleBinFeature : FeatureBase
    {
        public const string FeatureId = "CLEAN.RECYCLE";
        private RecycleBinInfo _before;

        public RecycleBinFeature(FeatureServices s)
            : base(new FeatureMetadata
            {
                Id = FeatureId, Category = FeatureCategory.Cleanup, Kind = FeatureKind.Cleanup,
                Name = "Recycle Bin",
                Description = "Permanently delete everything in your Recycle Bin.",
                HelpText = "Uses the Windows shell to empty the Recycle Bin on all drives for your account. Items cannot be restored afterwards. "
                         + "Look through the Recycle Bin first if you are not sure.",
                Risk = RiskTier.Safe, Scope = ChangeScope.CurrentUser, Reversibility = Reversibility.None,
                SearchTerms = new[] { "recycle", "trash", "bin", "deleted", "empty" }
            }, s)
        { }

        public override Task<DetectResult> DetectAsync(CancellationToken ct)
        {
            var gate = GateOs();
            if (gate != null) return Task.FromResult(gate);
            var r = new DetectResult();
            try
            {
                var q = Services.RecycleBin.Query();
                r.ItemCount = (int)Math.Min(int.MaxValue, q.Items);
                r.EstimatedBytes = q.Bytes;
                if (q.Items == 0)
                {
                    r.Availability = Availability.AlreadyConfigured;
                    r.CurrentState = "Empty";
                    r.Reason = "The Recycle Bin is already empty.";
                }
                else
                {
                    r.Availability = Availability.Available;
                    r.CurrentState = q.Items.ToString("N0") + " item(s), " + SizeFormat.Bytes(q.Bytes);
                    r.ProposedState = "Delete them permanently";
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is System.Runtime.InteropServices.COMException)
            {
                r.Availability = Availability.Unavailable;
                r.Reason = ex.Message;
            }
            return Task.FromResult(r);
        }

        public override async Task<PreviewResult> PreviewAsync(CancellationToken ct)
        {
            var d = await DetectAsync(ct).ConfigureAwait(false);
            var p = new PreviewResult { IsDestructive = true, Summary = d.CurrentState };
            if (d.Availability == Availability.Available)
            {
                p.ConfirmationText = "This permanently deletes everything in the Recycle Bin (" + d.CurrentState + "). It cannot be undone.";
                p.Lines.Add("Applies to the Recycle Bin on every drive for your account.");
            }
            return p;
        }

        public override Task<ApplyResult> ApplyAsync(IProgress<string> progress, CancellationToken ct)
        {
            _before = Services.RecycleBin.Query();
            var code = Services.RecycleBin.Empty();
            var after = Services.RecycleBin.Query();
            var res = new ApplyResult { BytesAffected = Math.Max(0, _before.Bytes - after.Bytes) };
            if (code != 0 && after.Items == _before.Items)
            {
                res.Status = OperationStatus.Failed;
                res.Message = "Windows could not empty the Recycle Bin (code 0x" + code.ToString("X8") + ").";
            }
            else if (after.Items > 0)
            {
                res.Status = OperationStatus.Partial;
                res.Message = "Removed " + (_before.Items - after.Items).ToString("N0") + " item(s). " + after.Items.ToString("N0") + " item(s) remain.";
            }
            else
            {
                res.Status = OperationStatus.Success;
                res.Message = "Emptied the Recycle Bin (" + _before.Items.ToString("N0") + " item(s), " + SizeFormat.Bytes(_before.Bytes) + ").";
            }
            return Task.FromResult(res);
        }

        public override Task<VerifyResult> VerifyAsync(CancellationToken ct)
        {
            var q = Services.RecycleBin.Query();
            return Task.FromResult(q.Items == 0 ? VerifyResult.Ok("Windows reports the Recycle Bin is empty.")
                : VerifyResult.Ok(q.Items.ToString("N0") + " item(s) remain (Windows kept them or they were added again)."));
        }
    }

    /// <summary>CLEAN.THUMBNAILS - removes Explorer thumbnail cache files (thumbcache_*.db) only.</summary>
    public sealed class ThumbnailCacheFeature : FeatureBase
    {
        public const string FeatureId = "CLEAN.THUMBNAILS";
        private readonly string _dir;
        private readonly List<string> _deleted = new List<string>();

        public ThumbnailCacheFeature(FeatureServices s, string directory = null)
            : base(new FeatureMetadata
            {
                Id = FeatureId, Category = FeatureCategory.Cleanup, Kind = FeatureKind.Cleanup,
                Name = "Thumbnail cache",
                Description = "Delete File Explorer's saved picture previews. Windows rebuilds them when needed.",
                HelpText = "Removes only Explorer's thumbcache files from your profile. Windows keeps these files open while Explorer runs, so many may be skipped; "
                         + "SWAT never restarts Explorer for you. Other Explorer databases (such as the icon cache) are not touched.",
                Risk = RiskTier.Moderate, Scope = ChangeScope.CurrentUser, Reversibility = Reversibility.None,
                SearchTerms = new[] { "thumbnail", "thumbs", "preview", "cache", "explorer" }
            }, s)
        {
            _dir = directory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\Windows\Explorer");
        }

        private List<FileInfo> Files()
        {
            if (!Directory.Exists(_dir)) return new List<FileInfo>();
            return new DirectoryInfo(_dir).EnumerateFiles("thumbcache_*.db")
                .Where(f => (f.Attributes & FileAttributes.ReparsePoint) == 0).ToList();
        }

        public override Task<DetectResult> DetectAsync(CancellationToken ct)
        {
            var gate = GateOs();
            if (gate != null) return Task.FromResult(gate);
            var r = new DetectResult();
            try
            {
                var files = Files();
                var bytes = files.Sum(f => f.Length);
                r.ItemCount = files.Count;
                r.EstimatedBytes = bytes;
                if (files.Count == 0)
                {
                    r.Availability = Availability.AlreadyConfigured;
                    r.CurrentState = "No thumbnail cache files";
                    r.Reason = "There is no thumbnail cache to clean.";
                }
                else
                {
                    r.Availability = Availability.Available;
                    r.CurrentState = files.Count + " cache file(s), about " + SizeFormat.Bytes(bytes) + " (estimated)";
                    r.ProposedState = "Delete the files Windows is not using";
                }
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException || ex is IOException)
            {
                r.Availability = Availability.Unavailable;
                r.Reason = "Windows did not allow SWAT to read the thumbnail cache folder.";
            }
            return Task.FromResult(r);
        }

        public override async Task<PreviewResult> PreviewAsync(CancellationToken ct)
        {
            var d = await DetectAsync(ct).ConfigureAwait(false);
            var p = new PreviewResult { IsDestructive = true, Summary = d.CurrentState };
            if (d.Availability == Availability.Available)
            {
                p.ConfirmationText = "This deletes Explorer's thumbnail cache files that are not in use. Previews rebuild automatically, but this cannot be undone.";
                p.Lines.Add("Files that Windows currently has open will be skipped and reported.");
            }
            return p;
        }

        public override Task<ApplyResult> ApplyAsync(IProgress<string> progress, CancellationToken ct)
        {
            _deleted.Clear();
            var res = new ApplyResult();
            long bytes = 0;
            foreach (var f in Files())
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    var len = f.Length;
                    f.Delete();
                    _deleted.Add(f.FullName);
                    bytes += len;
                }
                catch (IOException) { res.Skipped.Add(new SkippedItem(f.FullName, "In use by Windows")); }
                catch (UnauthorizedAccessException) { res.Skipped.Add(new SkippedItem(f.FullName, "Access denied")); }
            }
            res.BytesAffected = bytes;
            res.Status = res.Skipped.Count == 0 ? OperationStatus.Success : OperationStatus.Partial;
            res.Message = "Deleted " + _deleted.Count + " thumbnail cache file(s) (" + SizeFormat.Bytes(bytes) + ")."
                + (res.Skipped.Count > 0 ? " " + res.Skipped.Count + " file(s) are in use by Windows and were left alone. Signing out releases them." : "");
            return Task.FromResult(res);
        }

        public override Task<VerifyResult> VerifyAsync(CancellationToken ct)
        {
            var left = _deleted.Count(File.Exists);
            return Task.FromResult(left == 0 ? VerifyResult.Ok("Re-checked: the deleted files are gone.")
                : VerifyResult.Fail(left + " file(s) reported as deleted still exist."));
        }
    }

    /// <summary>
    /// Read-only feature whose job is to point the user at the right Windows Settings page
    /// (used wherever SWAT has no verified, supported way to change the setting itself).
    /// </summary>
    public sealed class ShortcutFeature : FeatureBase
    {
        private readonly string _uri;
        private readonly string _button;
        private readonly Action<DetectResult, FeatureServices> _fill;

        public ShortcutFeature(FeatureMetadata meta, FeatureServices s, string settingsUri, string buttonText,
            Action<DetectResult, FeatureServices> fill)
            : base(meta, s)
        {
            meta.Kind = FeatureKind.Inspect;
            meta.Risk = RiskTier.Safe;
            meta.MinBuild = Math.Max(meta.MinBuild, 0);
            meta.SupportedEditions = EditionClass.All;
            meta.Reversibility = Reversibility.Full;
            _uri = settingsUri;
            _button = buttonText;
            _fill = fill;
        }

        public override Task<DetectResult> DetectAsync(CancellationToken ct)
        {
            var r = new DetectResult { Availability = Availability.Available, SettingsUri = _uri, SettingsButtonText = _button };
            try { if (_fill != null) _fill(r, Services); }
            catch (Exception ex) when (ex is UnauthorizedAccessException || ex is System.Security.SecurityException)
            {
                r.Details.Add(new DetailItem("Detail", "Windows did not allow SWAT to read this setting."));
            }
            return Task.FromResult(r);
        }
    }

    /// <summary>CLEAN.SCAN - read-only summary of what the cleanup features could free.</summary>
    public sealed class CleanupScanFeature : FeatureBase
    {
        public const string FeatureId = "CLEAN.SCAN";
        private readonly IFeature[] _parts;

        public CleanupScanFeature(FeatureServices s, params IFeature[] parts)
            : base(new FeatureMetadata
            {
                Id = FeatureId, Category = FeatureCategory.Cleanup, Kind = FeatureKind.Inspect,
                Name = "Cleanup space preview",
                Description = "See how much each cleanup could free before you choose anything. Nothing is deleted.",
                HelpText = "Read-only. Sizes are estimates measured by SWAT. Categories SWAT cannot measure are listed as unavailable instead of guessed.",
                Risk = RiskTier.Safe, MinBuild = 0, SupportedEditions = EditionClass.All, Reversibility = Reversibility.Full,
                DetectIsExpensive = true,
                SearchTerms = new[] { "space", "free", "cleanup", "preview", "how much", "storage" }
            }, s)
        {
            _parts = parts;
        }

        public override async Task<DetectResult> DetectAsync(CancellationToken ct)
        {
            var r = new DetectResult { Availability = Availability.Available };
            long total = 0;
            foreach (var p in _parts)
            {
                ct.ThrowIfCancellationRequested();
                var d = await p.DetectAsync(ct).ConfigureAwait(false);
                string value;
                if (d.Availability == Availability.Available || d.Availability == Availability.AlreadyConfigured)
                {
                    value = d.CurrentState;
                    if (d.EstimatedBytes.HasValue) total += d.EstimatedBytes.Value;
                }
                else value = "Unavailable: " + (d.Reason ?? d.Availability.ToString());
                r.Details.Add(new DetailItem(p.Metadata.Name, value));
            }
            r.Details.Add(new DetailItem("Windows Update leftovers", "Unavailable: SWAT cannot measure this accurately. Use Windows Storage settings."));
            r.Details.Add(new DetailItem("Browser caches", "Not included in this version"));
            r.EstimatedBytes = total;
            r.CurrentState = "About " + SizeFormat.Bytes(total) + " could be freed (estimated, measured categories only)";
            r.SettingsUri = "ms-settings:storagesense";
            r.SettingsButtonText = "Open Windows Storage settings";
            return r;
        }
    }
}
