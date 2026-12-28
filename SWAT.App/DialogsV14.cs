using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using SWAT.App.ViewModels;
using SWAT.Core;
using SWAT.Operations;

namespace SWAT.App
{
    /// <summary>Short text entry, optionally with a choice (new profile, website check).</summary>
    public sealed class PromptViewModel
    {
        public string Title { get; set; }
        public string Intro { get; set; }
        public string Label { get; set; }
        public string Text { get; set; }
        public string OptionsLabel { get; set; }
        public List<string> Options { get; set; }
        public string SelectedOption { get; set; }
        public string PrimaryText { get; set; } = "OK";
        public bool HasOptions { get { return Options != null && Options.Count > 0; } }
        public bool HasIntro { get { return !string.IsNullOrEmpty(Intro); } }
    }

    /// <summary>A searchable tick list with one action (uninstall apps, remove preinstalled apps).</summary>
    public sealed class PickerViewModel : ObservableObject
    {
        private string _filter = "";

        public PickerViewModel(string title, string intro, string actionText, IEnumerable<SelectableViewModel> items)
        {
            Title = title; Intro = intro; ActionText = actionText;
            Items = new ObservableCollection<SelectableViewModel>(items);
            foreach (var i in Items) i.PropertyChanged += (s, e) => { if (e.PropertyName == "IsChecked") { Raise("SelectedCount"); CommandManager.InvalidateRequerySuggested(); } };
            View = CollectionViewSource.GetDefaultView(Items);
            View.Filter = o =>
            {
                var i = (SelectableViewModel)o;
                return _filter.Length == 0 || (i.Title ?? "").IndexOf(_filter, StringComparison.CurrentCultureIgnoreCase) >= 0
                    || (i.Detail ?? "").IndexOf(_filter, StringComparison.CurrentCultureIgnoreCase) >= 0;
            };
        }

        public string Title { get; private set; }
        public string Intro { get; private set; }
        public string ActionText { get; private set; }
        public ObservableCollection<SelectableViewModel> Items { get; private set; }
        public ICollectionView View { get; private set; }
        public int SelectedCount { get { return Items.Count(i => i.IsChecked); } }
        public string Filter { get { return _filter; } set { _filter = value ?? ""; View.Refresh(); Raise(); } }
        public List<string> SelectedIds { get { return Items.Where(i => i.IsChecked).Select(i => i.Id).ToList(); } }
    }

    public sealed class DuplicateGroupViewModel
    {
        public string Header { get; set; }
        public List<SelectableViewModel> Files { get; } = new List<SelectableViewModel>();
    }

    /// <summary>CLEAN.LARGE / CLEAN.DUPLICATES review: scans the user's own folders on request, nothing is pre-ticked.</summary>
    public sealed class FileReviewViewModel : ObservableObject
    {
        private readonly AppServices _app;
        private readonly FileReviewScanner _scanner;
        private FileReviewResult _result;
        private CancellationTokenSource _cts;
        private bool _scanning, _busy;
        private string _status, _result2;

        public FileReviewViewModel(AppServices app)
        {
            _app = app;
            _scanner = new FileReviewScanner(FileReviewScanner.DefaultRoots());
            Large = new ObservableCollection<SelectableViewModel>();
            Groups = new ObservableCollection<DuplicateGroupViewModel>();
            MoveCommand = new AsyncRelayCommand(_ => MoveAsync(), _ => !_scanning && !_busy && Selected().Any());
            StopCommand = new RelayCommand(_ => { if (_cts != null) _cts.Cancel(); }, _ => _scanning);
        }

        public ObservableCollection<SelectableViewModel> Large { get; private set; }
        public ObservableCollection<DuplicateGroupViewModel> Groups { get; private set; }
        public ICommand MoveCommand { get; private set; }
        public ICommand StopCommand { get; private set; }
        public bool IsScanning { get { return _scanning; } private set { Set(ref _scanning, value); CommandManager.InvalidateRequerySuggested(); } }
        public string Status { get { return _status; } private set { Set(ref _status, value); } }
        public string Result { get { return _result2; } private set { Set(ref _result2, value); } }
        public string Folders { get { return "Looking in: " + string.Join(", ", _scanner.Roots.Select(r => System.IO.Path.GetFileName(r))) + ". Hidden, system and online-only files are skipped."; } }

        private IEnumerable<SelectableViewModel> Selected() { return Large.Where(x => x.IsChecked).Concat(Groups.SelectMany(g => g.Files).Where(x => x.IsChecked)); }

        public async Task StartAsync()
        {
            IsScanning = true;
            _cts = new CancellationTokenSource();
            Status = "Looking for large and duplicate files (read-only)...";
            Large.Clear(); Groups.Clear();
            try
            {
                var progress = new Progress<string>(m => Status = m + "...");
                _result = await Task.Run(() => _scanner.Scan(progress, _cts.Token));
                foreach (var f in _result.Large)
                    Large.Add(new SelectableViewModel(f.Path, System.IO.Path.GetFileName(f.Path), SizeFormat.Bytes(f.Length) + "  |  " + Redact.Text(System.IO.Path.GetDirectoryName(f.Path)), Changed));
                foreach (var g in _result.Duplicates.OrderByDescending(x => x.Length * (x.Paths.Count - 1)).Take(200))
                {
                    var gv = new DuplicateGroupViewModel { Header = g.Paths.Count + " identical copies of " + System.IO.Path.GetFileName(g.Paths[0]) + " (" + SizeFormat.Bytes(g.Length) + " each)" };
                    foreach (var p in g.Paths) gv.Files.Add(new SelectableViewModel(p, Redact.Text(p), null, () => KeepOne(gv)));
                    Groups.Add(gv);
                }
                long dupSpace = _result.Duplicates.Sum(x => x.Length * (x.Paths.Count - 1));
                Status = (_result.Cancelled ? "Stopped early. " : "") + Large.Count + " large file(s); " + _result.Duplicates.Count + " set(s) of duplicates (" + SizeFormat.Bytes(dupSpace) + " in extra copies). Nothing is ticked.";
            }
            catch (Exception ex) { _app.Log.Error("File review failed", ex); Status = "The review couldn't finish."; }
            finally { IsScanning = false; _cts.Dispose(); _cts = null; }
        }

        private void Changed() { CommandManager.InvalidateRequerySuggested(); }

        private void KeepOne(DuplicateGroupViewModel g)
        {
            if (g.Files.All(f => f.IsChecked))
            {
                g.Files[0].IsChecked = false;
                Result = "At least one copy is always kept.";
            }
            Changed();
        }

        private async Task MoveAsync()
        {
            var large = Large.Where(x => x.IsChecked).Select(x => x.Id).ToList();
            var dups = Groups.SelectMany(g => g.Files).Where(x => x.IsChecked).Select(x => x.Id).ToList();
            var all = large.Concat(dups).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var vm = new ConfirmViewModel
            {
                Title = "Move to Recycle Bin",
                Intro = all.Count + " file(s) will be moved to the Recycle Bin:",
                Lines = all.Take(12).Select(p => Redact.Text(p)).Concat(all.Count > 12 ? new[] { "... and " + (all.Count - 12) + " more" } : new string[0]).ToList(),
                Warning = "You can restore them from the Recycle Bin until it is emptied.",
                PrimaryText = "Move to Recycle Bin",
                FocusCancel = true
            };
            if (!Dialogs.Confirm(vm)) return;
            _busy = true;
            try
            {
                var features = new List<IFeature>();
                if (large.Count > 0) { var f = new RecycleFilesFeature(_app.FeatureServices, RecycleFilesFeature.LargeId, _scanner); f.SetSelectedChoices(large.Except(dups, StringComparer.OrdinalIgnoreCase)); features.Add(f); }
                if (dups.Count > 0) { var f = new RecycleFilesFeature(_app.FeatureServices, RecycleFilesFeature.DuplicatesId, _scanner, () => _result.Duplicates); f.SetSelectedChoices(dups); features.Add(f); }
                var r = await _app.Executor.RunAsync(features, null, null, CancellationToken.None);
                Result = string.Join(" ", r.Operations.Select(o => o.Message));
                foreach (var x in Large.Where(i => i.IsChecked && !System.IO.File.Exists(i.Id)).ToList()) Large.Remove(x);
                foreach (var g in Groups.ToList())
                {
                    g.Files.RemoveAll(i => i.IsChecked && !System.IO.File.Exists(i.Id));
                    if (g.Files.Count < 2) Groups.Remove(g);
                }
                var keep = Groups.ToList(); Groups.Clear(); foreach (var g in keep) Groups.Add(g);
            }
            finally { _busy = false; Changed(); }
        }
    }

    public static class DialogsV14
    {
        public static bool Prompt(PromptViewModel vm)
        {
            var w = new PromptWindow { Owner = Dialogs.Owner, DataContext = vm };
            return w.ShowDialog() == true;
        }

        public static List<string> Pick(PickerViewModel vm)
        {
            var w = new PickerWindow { Owner = Dialogs.Owner, DataContext = vm };
            return w.ShowDialog() == true ? vm.SelectedIds : null;
        }

        public static void LanSpeed(AppServices app)
        {
            var vm = new LanSpeedViewModel(app);
            var w = new LanSpeedWindow { Owner = Dialogs.Owner, DataContext = vm };
            w.Closed += (s, e) => vm.Dispose();
            w.Loaded += async (s, e) => await vm.RefreshHostsAsync(); // read-only: asks the local network which test servers exist
            // After the test has fully finished (busy state cleared), show the result in its own window.
            vm.ResultReady += r => w.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!w.IsLoaded) return;
                new LanResultWindow { Owner = w, DataContext = r }.ShowDialog();
            }), System.Windows.Threading.DispatcherPriority.Background);
            w.ShowDialog();
        }

        public static void FileReview(AppServices app)
        {
            var vm = new FileReviewViewModel(app);
            var w = new FileReviewWindow { Owner = Dialogs.Owner, DataContext = vm };
            w.Loaded += async (s, e) => await vm.StartAsync();
            w.ShowDialog();
        }
    }

    public partial class PromptWindow : Window
    {
        public PromptWindow() { InitializeComponent(); Loaded += (s, e) => InputBox.Focus(); }
        private void Primary_Click(object sender, RoutedEventArgs e) { DialogResult = true; }
    }

    public partial class PickerWindow : Window
    {
        public PickerWindow() { InitializeComponent(); Loaded += (s, e) => FilterBox.Focus(); }
        private void Primary_Click(object sender, RoutedEventArgs e)
        {
            var vm = DataContext as PickerViewModel;
            if (vm != null && vm.SelectedCount > 0) DialogResult = true;
        }
    }

    public partial class FileReviewWindow : Window
    {
        public FileReviewWindow() { InitializeComponent(); }
    }

    public partial class LanSpeedWindow : Window
    {
        public LanSpeedWindow() { InitializeComponent(); }
    }

    public partial class LanResultWindow : Window
    {
        public LanResultWindow() { InitializeComponent(); }
    }
}
