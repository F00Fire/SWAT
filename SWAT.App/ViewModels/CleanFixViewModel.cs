using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using SWAT.Core;
using SWAT.Operations;

namespace SWAT.App.ViewModels
{
    public sealed class CleanupItemViewModel : ObservableObject
    {
        private bool _checked;
        private readonly Action _changed;

        public CleanupItemViewModel(IFeature feature, string title, string description, Action changed)
        {
            Feature = feature; Title = title; Description = description; _changed = changed;
        }

        public IFeature Feature { get; private set; }
        public string Title { get; private set; }
        public string Description { get; private set; }
        public long Bytes { get; set; }
        public string SizeText { get; set; }
        public bool IsAvailable { get; set; }

        public bool IsChecked
        {
            get { return _checked; }
            set { if (Set(ref _checked, value && IsAvailable)) _changed(); }
        }

        public void SetChecked(bool v) { _checked = v && IsAvailable; Raise("IsChecked"); }
        public bool IsEmpty { get { return !IsAvailable && SizeText == "Nothing to clean"; } }
        public void Refresh() { Raise("SizeText"); Raise("IsAvailable"); Raise("IsChecked"); Raise("IsEmpty"); }
    }

    public sealed class ListingRowViewModel : ObservableObject
    {
        private bool _checked;
        private readonly Action _changed;

        public ListingRowViewModel(ListingCandidate c, Action changed) { Candidate = c; _changed = changed; }
        public ListingCandidate Candidate { get; private set; }
        public string Name { get { return Candidate.Name; } }
        public string Detail
        {
            get
            {
                return (string.IsNullOrEmpty(Candidate.Publisher) ? "" : Candidate.Publisher.TrimEnd('.', ' ') + ". ") + string.Join(" ", Candidate.Reasons)
                    + (Candidate.IsMachine ? " (all users; administrator permission needed)" : "");
            }
        }
        public bool IsChecked { get { return _checked; } set { if (Set(ref _checked, value)) _changed(); } }
    }

    /// <summary>
    /// Clean & Fix: a read-only scan starts when the page opens. One "Clean Selected" for files, and a separate,
    /// manually selected "Remove selected listings" for broken Installed Apps entries.
    /// </summary>
    public sealed class CleanFixViewModel : ObservableObject
    {
        private readonly AppServices _app;
        private CancellationTokenSource _scanCts;
        private bool _scanning, _busy, _scannedOnce;
        private string _summary, _result, _listingResult, _reviewText;
        private List<HelpItemViewModel> _listingUndo = new List<HelpItemViewModel>();

        public CleanFixViewModel(AppServices app)
        {
            _app = app;
            Items = new ObservableCollection<CleanupItemViewModel>
            {
                new CleanupItemViewModel(app.Feature(CleanTempFeature.FeatureId), "Temporary files", "Old files apps left in your temp folder. Recent and in-use files are kept.", OnSelectionChanged),
                new CleanupItemViewModel(app.Feature(ThumbnailCacheFeature.FeatureId), "Picture previews (thumbnail cache)", "File Explorer rebuilds these when needed. Some may be in use.", OnSelectionChanged),
                new CleanupItemViewModel(app.Feature(RecycleBinFeature.FeatureId), "Recycle Bin", "Everything in the Recycle Bin is deleted for good.", OnSelectionChanged)
            };
            // One row per installed browser (cache only; passwords, cookies, history and bookmarks are never touched).
            foreach (var b in app.Features.All.OfType<BrowserCacheFeature>())
                Items.Insert(Items.Count - 1, new CleanupItemViewModel(b, b.Browser.Name + " cache", "Cached web pages and images. Passwords, cookies, history and open tabs are kept. Close the browser first.", OnSelectionChanged));
            FindFilesCommand = new RelayCommand(_ => DialogsV14.FileReview(_app), _ => !_busy);
            Listings = new ObservableCollection<ListingRowViewModel>();
            RefreshCommand = new AsyncRelayCommand(_ => ScanAsync(), _ => !_scanning && !_busy);
            CancelScanCommand = new RelayCommand(_ => { if (_scanCts != null) _scanCts.Cancel(); }, _ => _scanning);
            CleanCommand = new AsyncRelayCommand(_ => CleanAsync(), _ => !_scanning && !_busy && Items.Any(i => i.IsChecked));
            RemoveListingsCommand = new AsyncRelayCommand(_ => RemoveListingsAsync(), _ => !_scanning && !_busy && Listings.Any(l => l.IsChecked));
            OpenStorageCommand = new RelayCommand(_ => ExternalLauncher.Open("ms-settings:storagesense", _app.Log));
        }

        public ObservableCollection<CleanupItemViewModel> Items { get; private set; }
        public ObservableCollection<ListingRowViewModel> Listings { get; private set; }
        public ICommand RefreshCommand { get; private set; }
        public ICommand CancelScanCommand { get; private set; }
        public ICommand CleanCommand { get; private set; }
        public ICommand RemoveListingsCommand { get; private set; }
        public ICommand OpenStorageCommand { get; private set; }
        public ICommand FindFilesCommand { get; private set; }
        public ObservableCollection<HelpItemViewModel> ListingUndo { get; } = new ObservableCollection<HelpItemViewModel>();

        public bool IsScanning { get { return _scanning; } private set { Set(ref _scanning, value); Raise("IsIdle"); CommandManager.InvalidateRequerySuggested(); } }
        public bool IsBusy { get { return _busy; } private set { Set(ref _busy, value); Raise("IsIdle"); CommandManager.InvalidateRequerySuggested(); } }
        public bool IsIdle { get { return !_scanning && !_busy; } }
        public string Summary { get { return _summary; } private set { Set(ref _summary, value); } }
        public string Result { get { return _result; } private set { Set(ref _result, value); } }
        public string ListingResult { get { return _listingResult; } private set { Set(ref _listingResult, value); } }
        public string ReviewText { get { return _reviewText; } private set { Set(ref _reviewText, value); } }
        public bool HasListings { get { return Listings.Count > 0; } }
        public bool NoListings { get { return _scannedOnce && !_scanning && Listings.Count == 0; } }

        /// <summary>Called when the page is shown. Runs the combined read-only scan once per visit.</summary>
        public Task OnShownAsync() { return _scanning || _busy ? Task.CompletedTask : ScanAsync(); }

        private void OnSelectionChanged()
        {
            _app.Preferences.SetRememberedCleanup(Items.Where(i => i.IsChecked).Select(i => i.Feature.Metadata.Id));
            UpdateSummary();
            CommandManager.InvalidateRequerySuggested();
        }

        public string NothingText
        {
            get
            {
                var names = Items.Where(i => i.IsEmpty).Select(i => i.Title).ToList();
                return names.Count == 0 ? null : "Nothing to clean in: " + string.Join(", ", names) + ".";
            }
        }
        public string CleanButtonText { get { var b = Items.Where(i => i.IsChecked).Sum(i => i.Bytes); return b > 0 ? "Clean Selected (" + SizeFormat.Bytes(b) + ")" : "Clean Selected"; } }

        private void UpdateSummary()
        {
            Raise("NothingText"); Raise("CleanButtonText");
            if (!_scannedOnce) { Summary = "Checking what can be cleaned..."; return; }
            var total = Items.Where(i => i.IsAvailable).Sum(i => i.Bytes);
            var selected = Items.Where(i => i.IsChecked).Sum(i => i.Bytes);
            Summary = total == 0 ? "Nothing to clean right now."
                : SizeFormat.Bytes(total) + " can be cleaned" + (selected > 0 ? " (" + SizeFormat.Bytes(selected) + " selected)" : "");
        }

        private async Task ScanAsync()
        {
            IsScanning = true;
            _scanCts = new CancellationTokenSource();
            var ct = _scanCts.Token;
            Summary = "Checking what can be cleaned...";
            try
            {
                var remembered = new HashSet<string>(_app.Preferences.RememberedCleanup());
                foreach (var item in Items)
                {
                    var d = await Task.Run(() => item.Feature.DetectAsync(ct), ct);
                    item.IsAvailable = d.Availability == Availability.Available;
                    item.Bytes = item.IsAvailable ? d.EstimatedBytes ?? 0 : 0;
                    item.SizeText = item.IsAvailable
                        ? (d.EstimatedBytes.HasValue ? SizeFormat.Bytes(d.EstimatedBytes.Value) : "Size unknown")
                        : (d.Availability == Availability.AlreadyConfigured ? "Nothing to clean" : d.Reason ?? "Unavailable");
                    // Remembered only if the user ticked it before; Recycle Bin is never pre-ticked.
                    item.SetChecked(item.IsAvailable && remembered.Contains(item.Feature.Metadata.Id) && item.Feature.Metadata.Id != RecycleBinFeature.FeatureId);
                    item.Refresh();
                }

                var scanFeature = (BrokenListingScanFeature)_app.Feature(BrokenListingScanFeature.FeatureId);
                await Task.Run(() => scanFeature.DetectAsync(ct), ct);
                Listings.Clear();
                foreach (var c in scanFeature.LastScan.Where(x => x.Verdict == ListingVerdict.LikelyBroken))
                    Listings.Add(new ListingRowViewModel(c, () => CommandManager.InvalidateRequerySuggested()));
                var review = scanFeature.LastScan.Count(x => x.Verdict == ListingVerdict.NeedsReview);
                ReviewText = review == 0 ? null : review + " other entr" + (review == 1 ? "y looks" : "ies look") + " odd, but SWAT can't be sure " + (review == 1 ? "it's" : "they're") + " broken, so " + (review == 1 ? "it isn't" : "they aren't") + " offered.";
                _scannedOnce = true;
            }
            catch (OperationCanceledException) { Summary = "Scan cancelled. Nothing was changed."; _scannedOnce = true; return; }
            catch (Exception ex) { _app.Log.Error("Clean & Fix scan failed", ex); }
            finally
            {
                IsScanning = false;
                _scanCts.Dispose(); _scanCts = null;
                Raise("HasListings"); Raise("NoListings");
            }
            UpdateSummary();
        }

        private async Task CleanAsync()
        {
            var selected = Items.Where(i => i.IsChecked).ToList();
            var vm = new ConfirmViewModel
            {
                Title = "Clean selected",
                Intro = "These will be permanently deleted:",
                Lines = selected.Select(i => i.Title + " - about " + i.SizeText).ToList(),
                Warning = "This can't be undone.",
                PrimaryText = "Delete",
                FocusCancel = true
            };
            if (!Dialogs.Confirm(vm)) return;

            IsBusy = true;
            Result = null;
            try
            {
                var r = await _app.Executor.RunAsync(selected.Select(i => i.Feature).ToList(), null, null, CancellationToken.None);
                long freed = r.Operations.Where(o => o.BytesMeasured).Sum(o => o.BytesAffected);
                var problems = r.Operations.Where(o => o.StatusValue != OperationStatus.Success).Select(o => o.FeatureName + ": " + o.Message).ToList();
                Result = "Freed " + SizeFormat.Bytes(freed) + "." + (problems.Count > 0 ? " " + string.Join(" ", problems) : "");
            }
            finally { IsBusy = false; }
            await ScanAsync();
        }

        private async Task RemoveListingsAsync()
        {
            var picked = Listings.Where(l => l.IsChecked).ToList();
            var vm = new ConfirmViewModel
            {
                Title = "Remove broken listings",
                Intro = "These entries will disappear from Windows Settings > Apps > Installed apps:",
                Lines = picked.Select(l => l.Name + (string.IsNullOrEmpty(l.Candidate.Publisher) ? "" : " (" + l.Candidate.Publisher + ")")).ToList(),
                Warning = "This removes the listing only. It does not uninstall software or delete any files. You can undo it.",
                PrimaryText = "Remove listings",
                FocusCancel = true
            };
            if (picked.Any(p => p.Candidate.IsMachine)) vm.Lines.Add("Windows will ask for administrator permission for entries that apply to all users.");
            if (!Dialogs.Confirm(vm)) return;

            IsBusy = true;
            ListingResult = null;
            ListingUndo.Clear();
            try
            {
                var features = new List<IFeature>();
                var user = picked.Where(p => !p.Candidate.IsMachine).Select(p => p.Candidate.ChoiceId).ToList();
                var machine = picked.Where(p => p.Candidate.IsMachine).Select(p => p.Candidate.ChoiceId).ToList();
                if (user.Count > 0) { var f = new BrokenListingRemoveFeature(_app.FeatureServices, false); f.SetSelectedChoices(user); features.Add(f); }
                if (machine.Count > 0) { var f = (BrokenListingRemoveFeature)_app.Feature(BrokenListingRemoveFeature.MachineId); f.SetSelectedChoices(machine); features.Add(f); }

                var r = await _app.Executor.RunAsync(features, null, null, CancellationToken.None);
                ListingResult = string.Join(" ", r.Operations.Select(o => o.Message));
                var ids = new HashSet<string>(r.Operations.Where(o => o.StatusValue == OperationStatus.Success || o.StatusValue == OperationStatus.Partial).Select(o => o.OperationId));
                var entries = _app.History.List().Where(e => ids.Contains(e.Operation.OperationId) && e.Operation.Before.Count > 0).ToList();
                if (entries.Count > 0)
                    ListingUndo.Add(new HelpItemViewModel
                    {
                        Title = "Undo",
                        ButtonText = "Put the listings back",
                        ButtonCommand = new AsyncRelayCommand(async _ => await UndoListingsAsync(entries))
                    });
            }
            finally { IsBusy = false; }
            await ScanAsync();
        }

        private async Task UndoListingsAsync(List<HistoryEntry> entries)
        {
            int ok = 0, failed = 0;
            foreach (var e in entries)
            {
                // All-users listings need administrator rights to put back, so they go through the helper (one prompt).
                if (e.Operation.FeatureId == BrokenListingRemoveFeature.MachineId && !_app.Os.GetOsInfo().IsElevated)
                {
                    var f = _app.Feature(BrokenListingRestoreFeature.FeatureId);
                    var opts = new RunOptions { PayloadFeatureId = BrokenListingRestoreFeature.FeatureId, Payload = JsonFile.SerializeCompact(e.Operation.Before) };
                    var r = await _app.Executor.RunAsync(new List<IFeature> { f }, opts, null, CancellationToken.None);
                    if (r.Operations.Any(o => o.StatusValue == OperationStatus.Success))
                    {
                        ok++;
                        e.Operation.RevertedUtc = BatchManifest.Stamp(DateTime.UtcNow);
                        _app.Store.Save(e.Batch);
                    }
                    else failed++;
                    continue;
                }
                try
                {
                    var r = await _app.History.RollbackAsync(e, false, CancellationToken.None);
                    if (r.Status == OperationStatus.Success) ok++; else failed++;
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException || ex is System.Security.SecurityException) { failed++; }
            }
            ListingUndo.Clear();
            ListingResult = ok > 0 && failed == 0 ? "The listings are back in Installed apps." : ok + " put back, " + failed + " couldn't be put back (permission may have been declined).";
            await ScanAsync();
        }
    }
}
