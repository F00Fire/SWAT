using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using SWAT.Core;

namespace SWAT.App.ViewModels
{
    public sealed class NavItem
    {
        public string Key { get; set; }
        public string Title { get; set; }
        public string Glyph { get; set; }
        public object Page { get; set; }
    }

    /// <summary>Four places, each with one job: My Preferences, Clean &amp; Fix, Tools, About.</summary>
    public sealed class MainViewModel : ObservableObject
    {
        private NavItem _selected;
        private object _page;

        public MainViewModel(AppServices app)
        {
            App = app;
            Preferences = new PreferencesViewModel(app);
            CleanFix = new CleanFixViewModel(app);
            Tools = new ToolsViewModel(app);
            About = new AboutViewModel(app);
            Nav = new ObservableCollection<NavItem>
            {
                new NavItem { Key = "Preferences", Title = "My Preferences", Glyph = "\uE771", Page = Preferences },
                new NavItem { Key = "CleanFix", Title = "Clean & Fix", Glyph = "\uE74D", Page = CleanFix },
                new NavItem { Key = "Tools", Title = "Tools", Glyph = "\uE90F", Page = Tools },
                new NavItem { Key = "About", Title = "About", Glyph = "\uE946", Page = About }
            };

            AsyncRelayCommand.ErrorHandler = ex =>
            {
                App.Log.Error("Unhandled command error", ex);
                Dialogs.Message("S.W.A.T.", "Something went wrong. Nothing further was changed. Details are in the log (About > Open logs folder).");
            };

            SelectedNav = Nav[0];
        }

        public AppServices App { get; private set; }
        public PreferencesViewModel Preferences { get; private set; }
        public CleanFixViewModel CleanFix { get; private set; }
        public ToolsViewModel Tools { get; private set; }
        public AboutViewModel About { get; private set; }
        public ObservableCollection<NavItem> Nav { get; private set; }

        public object CurrentPage { get { return _page; } private set { Set(ref _page, value); } }

        public NavItem SelectedNav
        {
            get { return _selected; }
            set
            {
                if (value == null || !Set(ref _selected, value)) return;
                CurrentPage = value.Page;
                // Clean & Fix scans by itself, read-only, each time it is opened.
                if (value.Page == CleanFix) { var _ = CleanFix.OnShownAsync(); }
            }
        }

        public string SupportBanner
        {
            get
            {
                var a = SupportEvaluator.AssessOs(App.Os.GetOsInfo());
                return a.Level == SupportLevel.Supported ? null : a.Headline;
            }
        }

        public string VersionText { get { return AppInfo.DisplayVersion; } }

        public Task StartAsync() { return Preferences.LoadAsync(); }

        /// <summary>Opened by the optional monthly reminder: go straight to Clean &amp; Fix (its scan is read-only).</summary>
        public void ShowCheckUp() { SelectedNav = Nav[1]; }
    }

    public sealed class AboutViewModel : ObservableObject
    {
        private readonly AppServices _app;
        private string _notice;

        public AboutViewModel(AppServices app)
        {
            _app = app;
            CheckForUpdatesCommand = new RelayCommand(_ => ExternalLauncher.Open(AppInfo.WebsiteUrl, _app.Log));
            HistoryCommand = new RelayCommand(_ => Dialogs.History(_app));
            OpenLogsCommand = new RelayCommand(_ => ExternalLauncher.OpenFolder(_app.Paths.Logs, _app.Log));
            ClearLogsCommand = new RelayCommand(_ =>
            {
                if (!Dialogs.YesNo("Clear S.W.A.T. logs", "Delete S.W.A.T.'s log files? History and undo information are kept.")) return;
                Notice = "Removed " + _app.Log.ClearAll() + " log file(s).";
            });
        }

        public ICommand CheckForUpdatesCommand { get; private set; }
        public ICommand HistoryCommand { get; private set; }
        public ICommand OpenLogsCommand { get; private set; }
        public ICommand ClearLogsCommand { get; private set; }
        public string Notice { get { return _notice; } set { Set(ref _notice, value); } }

        public string Version { get { return AppInfo.DisplayVersion; } }
        public string BuildDate { get { var d = AppInfo.BuildDate; return d.HasValue ? d.Value.ToString("D") : "Unknown"; } }
        public string Website { get { return AppInfo.WebsiteUrl; } }

        public string ThisPc
        {
            get
            {
                var os = _app.Os.GetOsInfo();
                return (os.ProductName ?? "Windows") + " " + (os.DisplayVersion ?? "") + " (build " + os.BuildString + "), "
                    + os.Architecture + ". " + (os.IsElevated ? "Running as administrator." : "Running without administrator rights; S.W.A.T. asks only when needed.");
            }
        }

        public string Compatibility
        {
            get
            {
                var a = SupportEvaluator.AssessOs(_app.Os.GetOsInfo());
                return a.Headline + (a.Notes.Count > 0 ? " " + string.Join(" ", a.Notes) : "");
            }
        }

        public string Privacy
        {
            get
            {
                return "No telemetry, ads, account or background service. S.W.A.T. only goes online when you check for app updates, "
                     + "run a repair that downloads files, or click Check for Updates (which opens the website in your browser).";
            }
        }

        public string Help
        {
            get
            {
                return "My Preferences: choose switches, then click Apply My Preferences. Your choices are saved; next time just click Apply. Undo changes appears after applying.\n\n"
                     + "Clean & Fix: a read-only check runs when you open it. Tick what to delete and click Clean Selected. Broken Installed Apps entries are removed only when you tick them; the program itself isn't touched.\n\n"
                     + "Tools has four tabs. Fix Windows: tick repairs and click Run selected (Windows asks for permission once). Apps: update or uninstall apps and remove preinstalled apps. Network: manage Bluetooth devices, saved network logins and mapped drives, and test your network. Information: look up PC details.\n\n"
                     + "Undo: About > Advanced > History and undo lists everything S.W.A.T. changed. Deleted files, repairs and uninstalls can't be undone.";
            }
        }

        public string Limitations
        {
            get
            {
                return "Deleted files, an emptied Recycle Bin, repairs, uninstalls, app updates, and removed Bluetooth devices, saved logins or network drives can't be undone. Settings changes and removed app listings can. "
                     + "Some settings can only be changed in Windows itself (default browser, diagnostic data, search, activity history); S.W.A.T. opens the right page.";
            }
        }
    }
}
