using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using SWAT.Core;
using SWAT.Operations;

namespace SWAT.App.ViewModels
{
    public sealed class SelectableViewModel : ObservableObject
    {
        private bool _checked;
        private readonly Action _changed;
        public SelectableViewModel(string id, string title, string detail, Action changed) { Id = id; Title = title; Detail = detail; _changed = changed; }
        public string Id { get; private set; }
        public string Title { get; private set; }
        public string Detail { get; private set; }
        public bool IsChecked { get { return _checked; } set { if (Set(ref _checked, value) && _changed != null) _changed(); } }
    }

    public sealed class InfoToolViewModel : ObservableObject
    {
        private bool _busy;
        private string _button;
        public string Title { get; set; }
        public string Description { get; set; }
        public string ButtonText { get { return _button; } set { Set(ref _button, value); } }
        public ICommand Command { get; set; }
        public bool IsBusy { get { return _busy; } set { Set(ref _busy, value); } }
    }

    /// <summary>
    /// Tools: (1) one batch of selected repairs, (2) app updates, (3) read-only information.
    /// Normal uninstalling uses Windows' own Installed apps page.
    /// </summary>
    public sealed class ToolsViewModel : ObservableObject
    {
        private readonly AppServices _app;
        private bool _checkingUpdates;
        private string _updatesStatus;

        public ToolsViewModel(AppServices app)
        {
            _app = app;
            Action changed = () => CommandManager.InvalidateRequerySuggested();
            Func<string, string, SelectableViewModel> repair = (id, detail) => new SelectableViewModel(id, _app.Feature(id).Metadata.Name, detail, changed);
            // Listed in the order they run (RepairTools.RunOrder), except the restore point, which SWAT adds first by itself.
            Repairs = new ObservableCollection<SelectableViewModel>
            {
                repair(DismCheckFeature.FeatureId, "Quick check. Makes no changes. Usually under a minute."),
                repair(DismRestoreFeature.FeatureId, "Fixes damage by downloading clean files. Up to an hour; needs internet."),
                repair(SfcFeature.FeatureId, "Finds and replaces damaged Windows files. 10 to 30 minutes."),
                repair(IconCacheFeature.FeatureId, "Fixes blank or wrong icons. No administrator permission needed."),
                repair(FlushDnsFeature.FeatureId, "Can help when websites won't load after a network change."),
                repair(NetworkResetFeature.FeatureId, "Last resort for connection problems. Needs a restart; Wi-Fi and VPN may need setting up again."),
                repair(RestorePointCreateFeature.FeatureId, "Saves a point you can return to. Added automatically before repairs.")
            };
            Updates = new ObservableCollection<SelectableViewModel>();
            RunRepairsCommand = new RelayCommand(_ => RunRepairs(), _ => Repairs.Any(r => r.IsChecked));
            CheckUpdatesCommand = new AsyncRelayCommand(_ => CheckUpdatesAsync(), _ => !_checkingUpdates);
            UpdateSelectedCommand = new RelayCommand(_ => UpdateSelected(), _ => !_checkingUpdates && Updates.Any(u => u.IsChecked));
            UninstallCommand = new AsyncRelayCommand(_ => UninstallAsync());
            BloatCommand = new AsyncRelayCommand(_ => RemoveBloatAsync());
            TroubleshootCommand = new RelayCommand(_ => ExternalLauncher.Open("ms-settings:troubleshoot", _app.Log));
            DnsSettingsCommand = new RelayCommand(_ => ExternalLauncher.Open(
                _app.Os.GetOsInfo().IsWindows11 ? "ms-settings:network-advancedsettings" : "ms-settings:network-status", _app.Log));
            _reminder = MakeInfo("Monthly check-up reminder", "Opens S.W.A.T. every four weeks so you remember to clean up. It never cleans by itself.", "Turn on", ToggleReminderAsync);

            Info = new ObservableCollection<InfoToolViewModel>
            {
                MakeInfo("PC details", "Windows version, hardware, drives, drive health and System Restore.", "Show", ShowPcDetailsAsync),
                MakeInfo("Everything that starts with Windows", "Includes apps for all users. Turn your own apps on or off in My Preferences.", "Show", () => ShowFeatureAsync(StartupInventoryFeature.FeatureId, "Startup apps")),
                MakeInfo("Installed apps", "Desktop and Microsoft Store apps with versions.", "Show", ShowInstalledAppsAsync),
                MakeInfo("Background services", "Services from other companies (read-only).", "Show", () => ShowFeatureAsync(ServicesInfoFeature.FeatureId, "Background services")),
                MakeInfo("Camera, microphone and location", "Which of these apps are allowed to use.", "Show", () => ShowFeatureAsync(PermissionsInfoFeature.FeatureId, "App permissions")),
                MakeInfo("What the PC is doing now", "Processor, memory and network use, measured once.", "Show", ShowResourcesAsync)
            };
            Info.Add(_reminder);

            Network = new ObservableCollection<InfoToolViewModel>
            {
                new InfoToolViewModel { Title = "Bluetooth devices", Description = "Every device paired with this PC. Remove old ones, or all that aren't connected.", ButtonText = "Open...", Command = new RelayCommand(_ => NetworkDialogs.Bluetooth(_app)) },
                new InfoToolViewModel { Title = "Saved network logins", Description = "Every server Windows has a saved password for. Remove one that keeps saying the password is wrong, or all of them.", ButtonText = "Open...", Command = new RelayCommand(_ => NetworkDialogs.SavedLogins(_app)) },
                new InfoToolViewModel { Title = "Mapped network drives", Description = "See the username each drive uses, change a drive's login after a password change, or remove a drive.", ButtonText = "Open...", Command = new RelayCommand(_ => NetworkDialogs.NetworkDrives(_app)) },
                MakeInfo("Test my connection", "Checks that your router and DNS servers answer.", "Test", () => ShowFeatureAsync(NetworkDiagnosticsFeature.FeatureId, "Network test")),
                MakeInfo("Check a website or port", "Tests whether a site you name answers.", "Check", CheckPortAsync),
                new InfoToolViewModel { Title = "Test LAN speed between two PCs", Description = "Both PCs run S.W.A.T. Pick a test server from a list, or use a 4-number PIN.", ButtonText = "Open...", Command = new RelayCommand(_ => DialogsV14.LanSpeed(_app)) }
            };
            var __ = RefreshReminderAsync();
        }

        public ObservableCollection<SelectableViewModel> Repairs { get; private set; }
        public ObservableCollection<SelectableViewModel> Updates { get; private set; }
        public ObservableCollection<InfoToolViewModel> Info { get; private set; }
        private int _tab;
        public int Tab { get { return _tab; } set { Set(ref _tab, value); } }
        public ObservableCollection<InfoToolViewModel> Network { get; private set; }
        public ICommand RunRepairsCommand { get; private set; }
        public ICommand CheckUpdatesCommand { get; private set; }
        public ICommand UpdateSelectedCommand { get; private set; }
        public ICommand UninstallCommand { get; private set; }
        public ICommand BloatCommand { get; private set; }
        public ICommand TroubleshootCommand { get; private set; }
        public ICommand DnsSettingsCommand { get; private set; }
        private readonly InfoToolViewModel _reminder;

        public string AdminNote
        {
            get { return _app.Os.GetOsInfo().IsElevated ? null : "Windows asks for administrator permission once when you run these."; }
        }

        public bool IsCheckingUpdates { get { return _checkingUpdates; } private set { Set(ref _checkingUpdates, value); CommandManager.InvalidateRequerySuggested(); } }
        public string UpdatesStatus { get { return _updatesStatus; } private set { Set(ref _updatesStatus, value); } }
        public bool HasUpdates { get { return Updates.Count > 0; } }

        private InfoToolViewModel MakeInfo(string title, string desc, string button, Func<Task> run)
        {
            var vm = new InfoToolViewModel { Title = title, Description = desc, ButtonText = button };
            vm.Command = new AsyncRelayCommand(async _ => { vm.IsBusy = true; try { await run(); } finally { vm.IsBusy = false; } });
            return vm;
        }

        // ---- Repairs: one selected batch -------------------------------------------------------------------------
        private void RunRepairs() { Run(Repairs.Where(r => r.IsChecked).Select(r => r.Id).ToList()); }

        private void Run(IList<string> ids)
        {
            var features = RepairTools.RunOrder.Where(ids.Contains).Select(id => _app.Feature(id)).ToList();
            bool altering = features.Any(f => f.Metadata.IsSystemAltering);
            bool includesRestore = features.Any(f => f.Metadata.Id == RestorePointCreateFeature.FeatureId);

            var lines = features.Select(f => f.Metadata.Name).ToList();
            var warn = new List<string>();
            if (features.Any(f => !f.Metadata.CanInterrupt)) warn.Add("Repairs can't be stopped safely once they start.");
            if (features.Any(f => f.Metadata.Reversibility == Reversibility.None)) warn.Add("Repairs and cache clearing can't be undone.");
            if (features.Any(f => f.Metadata.Id == NetworkResetFeature.FeatureId)) warn.Add("Resetting the network disconnects you and needs a restart. Wi-Fi passwords, VPNs and custom network settings may need setting up again.");
            if (AdminNote != null) warn.Add(AdminNote);

            var vm = new ConfirmViewModel
            {
                Title = "Run selected tools",
                Intro = "S.W.A.T. will run:",
                Lines = lines,
                Warning = warn.Count == 0 ? null : string.Join(" ", warn),
                PrimaryText = "Run",
                FocusCancel = features.Any(f => f.Metadata.Risk == RiskTier.Advanced)
            };
            if (altering && !includesRestore)
            {
                vm.CheckText = "Stop if a restore point can't be made first (recommended)";
                vm.CheckValue = true;
            }
            if (!Dialogs.Confirm(vm)) return;

            RunOptions options = null;
            if (altering)
            {
                // A restore point is attempted before repairs. If the user ticked it themselves it simply runs first.
                features.RemoveAll(f => f.Metadata.Id == RestorePointCreateFeature.FeatureId);
                options = new RunOptions
                {
                    RestorePointFeature = _app.Feature(RestorePointCreateFeature.FeatureId),
                    ContinueWithoutRestorePoint = includesRestore ? false : !vm.CheckValue
                };
            }

            var task = new TaskRunViewModel(_app, "Running tools", features, options);
            Dialogs.Task(task);
            foreach (var r in Repairs) r.IsChecked = false;
            // "Fix now" in the result window: run the fix it offered, with the same confirmation.
            if (task.FixRequested != null) Run(task.FixRequested);
        }

        // ---- App updates ---------------------------------------------------------------------------------------
        private async Task CheckUpdatesAsync()
        {
            IsCheckingUpdates = true;
            UpdatesStatus = "Asking Windows Package Manager (uses the internet)...";
            Updates.Clear();
            try
            {
                var f = (WingetUpgradeFeature)_app.Feature(WingetUpgradeFeature.FeatureId);
                f.SetSelectedChoices(new string[0]);
                var d = await Task.Run(() => f.DetectAsync(CancellationToken.None));
                if (d.Availability == Availability.NotInstalled || d.Availability == Availability.Unavailable)
                {
                    var info = await Task.Run(() => _app.Feature(WingetUpdatesFeature.FeatureId).DetectAsync(CancellationToken.None));
                    UpdatesStatus = info.Reason ?? d.Reason;
                }
                else
                {
                    foreach (var c in d.Choices) Updates.Add(new SelectableViewModel(c.Id, c.Label, c.Detail, () => CommandManager.InvalidateRequerySuggested()));
                    UpdatesStatus = Updates.Count == 0 ? "All your apps that Windows Package Manager knows about are up to date." : Updates.Count + " update(s) available. Tick the ones you want.";
                }
            }
            catch (Exception ex)
            {
                _app.Log.Error("Update check failed", ex);
                UpdatesStatus = "Couldn't check for updates. You may be offline.";
            }
            finally { IsCheckingUpdates = false; Raise("HasUpdates"); }
        }

        private void UpdateSelected()
        {
            var picked = Updates.Where(u => u.IsChecked).ToList();
            var vm = new ConfirmViewModel
            {
                Title = "Update selected apps",
                Intro = "These apps will be downloaded and updated:",
                Lines = picked.Select(p => p.Title + "  (" + p.Detail + ")").ToList(),
                Warning = "Updates can't be undone by S.W.A.T. By continuing you accept each publisher's licence terms. Some installers ask for administrator permission themselves.",
                PrimaryText = "Update"
            };
            if (!Dialogs.Confirm(vm)) return;
            var f = (WingetUpgradeFeature)_app.Feature(WingetUpgradeFeature.FeatureId);
            f.SetSelectedChoices(picked.Select(p => p.Id));
            Dialogs.Task(new TaskRunViewModel(_app, "Updating apps", new List<IFeature> { f }, null));
            var _ = CheckUpdatesAsync();
        }

        // ---- Uninstall and preinstalled apps ----------------------------------------------------------------------
        private async Task UninstallAsync()
        {
            var f = (AppUninstallFeature)_app.Feature(AppUninstallFeature.FeatureId);
            f.SetSelectedChoices(new string[0]);
            var d = await Task.Run(() => f.DetectAsync(CancellationToken.None));
            var items = d.Choices.Where(c => !c.Detail.StartsWith("Can't", StringComparison.Ordinal)).Select(c => new SelectableViewModel(c.Id, c.Label, c.Detail, null)).ToList();
            var picked = DialogsV14.Pick(new PickerViewModel("Uninstall apps", "Each app's own uninstaller opens in turn; follow its steps. Apps whose uninstaller is missing are listed in Clean & Fix as broken entries.", "Uninstall selected", items));
            if (picked == null) return;
            var names = items.Where(i => picked.Contains(i.Id)).Select(i => i.Title).ToList();
            if (!Dialogs.Confirm(new ConfirmViewModel { Title = "Uninstall apps", Intro = "These apps will be uninstalled:", Lines = names, Warning = "Uninstalling can't be undone by S.W.A.T. An app's uninstaller may ask for administrator permission or a restart.", PrimaryText = "Uninstall", FocusCancel = true })) return;
            f.SetSelectedChoices(picked);
            Dialogs.Task(new TaskRunViewModel(_app, "Uninstalling apps", new List<IFeature> { f }, null));
        }

        private async Task RemoveBloatAsync()
        {
            var f = (BloatRemoveFeature)_app.Feature(BloatRemoveFeature.FeatureId);
            f.SetSelectedChoices(new string[0]);
            DetectResult d;
            try { d = await Task.Run(() => f.DetectAsync(CancellationToken.None)); }
            catch (Exception ex) { _app.Log.Error("Preinstalled app scan failed", ex); Dialogs.Message("Preinstalled apps", "Windows didn't list its apps. Try again later."); return; }
            if (d.Availability == Availability.Unavailable) { Dialogs.Message("Preinstalled apps", d.Reason); return; }
            if (d.Choices.Count == 0) { Dialogs.Message("Preinstalled apps", "None of the optional preinstalled apps are on this PC."); return; }
            var items = d.Choices.Select(c => new SelectableViewModel(c.Id, c.Label, c.Detail, null)).ToList();
            var picked = DialogsV14.Pick(new PickerViewModel("Remove preinstalled apps", "Only apps that are safe to remove are listed. They're removed for your account and can be reinstalled from the Microsoft Store.", "Remove selected apps", items));
            if (picked == null) return;
            var names = items.Where(i => picked.Contains(i.Id)).Select(i => i.Title).ToList();
            if (!Dialogs.Confirm(new ConfirmViewModel { Title = "Remove preinstalled apps", Intro = "These apps will be removed for your account:", Lines = names, Warning = "To get one back, install it again from the Microsoft Store.", PrimaryText = "Remove apps", FocusCancel = true })) return;
            f.SetSelectedChoices(picked);
            Dialogs.Task(new TaskRunViewModel(_app, "Removing preinstalled apps", new List<IFeature> { f }, null));
        }

        // ---- Information ------------------------------------------------------------------------------------------
        private async Task ShowInstalledAppsAsync()
        {
            var d = await Task.Run(() => _app.Feature(AppInventoryFeature.FeatureId).DetectAsync(CancellationToken.None));
            var details = d.Details.ToList();
            try
            {
                if (_app.FeatureServices.Process.IsAvailable("powershell"))
                {
                    var store = await Appx.ListAsync(_app.FeatureServices.Process, CancellationToken.None);
                    foreach (var a in store.Where(x => x.SignatureKind == "Store").OrderBy(x => x.Name))
                        details.Add(new DetailItem("Microsoft Store apps", a.Name, a.Version));
                }
            }
            catch (Exception ex) { _app.Log.Warn("Store app list unavailable: " + ex.Message); details.Add(new DetailItem("Microsoft Store apps", "Unavailable", "Windows didn't list them")); }
            Dialogs.Info(new InfoViewModel("Installed apps", d.CurrentState, details.Where(x => x.Group != "Not included"), d.SettingsUri, d.SettingsButtonText, _app.Log));
        }

        private async Task ShowResourcesAsync()
        {
            var r = await Task.Run(() => SWAT.Windows.ResourceSampler.Take(CancellationToken.None));
            var items = new List<DetailItem>
            {
                new DetailItem("Processor use", r.CpuPercent.HasValue ? r.CpuPercent + "%" : "Not available"),
                new DetailItem("Memory in use", r.TotalRam > 0 ? SizeFormat.Bytes(r.TotalRam - r.FreeRam) + " of " + SizeFormat.Bytes(r.TotalRam) : "Not available"),
                new DetailItem("Network traffic", SizeFormat.Bytes(r.NetBytesPerSecond) + " per second")
            };
            Dialogs.Info(new InfoViewModel("What the PC is doing now", "Measured over one second. Nothing keeps running afterwards. For live figures, use Task Manager.", items, null, null, _app.Log));
        }

        private async Task CheckPortAsync()
        {
            var vm = new PromptViewModel { Title = "Check a website or port", Intro = "S.W.A.T. makes one connection to the address you type. Nothing else is scanned.", Label = "Website or address (optionally with :port)", Text = "", PrimaryText = "Check" };
            if (!DialogsV14.Prompt(vm)) return;
            string host, err; int port;
            if (!PortChecker.TryParse(vm.Text, out host, out port, out err)) { Dialogs.Message("Check a website or port", err); return; }
            Dialogs.Message("Check a website or port", await PortChecker.CheckAsync(host, port, CancellationToken.None));
        }

        private async Task RefreshReminderAsync()
        {
            try
            {
                var st = await MaintenanceReminder.StatusAsync(_app.FeatureServices.Process, CancellationToken.None);
                _reminder.ButtonText = st != null && st.StartsWith("ON|") ? "Turn off" : "Turn on";
            }
            catch { _reminder.ButtonText = "Turn on"; }
        }

        private async Task ToggleReminderAsync()
        {
            var p = _app.FeatureServices.Process;
            if (_reminder.ButtonText == "Turn off")
            {
                var ok = await MaintenanceReminder.TurnOffAsync(p, CancellationToken.None);
                _app.Log.Info("Monthly reminder turned off: " + ok);
                Dialogs.Message("Monthly check-up reminder", ok ? "Turned off. The scheduled reminder was removed." : "Windows didn't remove the reminder. You can delete \"" + MaintenanceReminder.TaskName + "\" in Task Scheduler.");
            }
            else
            {
                var exe = System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName;
                if (!MaintenanceReminder.IsSafeExePath(exe)) { Dialogs.Message("Monthly check-up reminder", "S.W.A.T. is in a folder whose name it can't use for a reminder. Move SWAT.exe to a simpler folder and try again."); return; }
                if (!Dialogs.YesNo("Monthly check-up reminder", "Add a reminder that opens S.W.A.T. every four weeks on Saturday morning?\n\nIt only opens the app at Clean & Fix; nothing is cleaned until you click. If you move SWAT.exe, turn the reminder on again.")) return;
                var ok = await MaintenanceReminder.TurnOnAsync(p, exe, CancellationToken.None);
                _app.Log.Info("Monthly reminder turned on: " + ok);
                Dialogs.Message("Monthly check-up reminder", ok ? "Turned on. You can turn it off here at any time." : "Windows didn't create the reminder.");
            }
            await RefreshReminderAsync();
        }

        // ---- Information (shared) ---------------------------------------------------------------------------------
        private async Task ShowFeatureAsync(string id, string title)
        {
            var d = await Task.Run(() => _app.Feature(id).DetectAsync(CancellationToken.None));
            Dialogs.Info(new InfoViewModel(title, d.CurrentState ?? d.Reason, d.Details, d.SettingsUri, d.SettingsButtonText, _app.Log));
        }

        private async Task ShowPcDetailsAsync()
        {
            var all = new List<DetailItem>();
            string summary = null;
            foreach (var pair in new[]
            {
                Tuple.Create(SystemInfoFeature.FeatureId, "Windows and hardware"),
                Tuple.Create(DriveUsageFeature.FeatureId, "Drives"),
                Tuple.Create(DriveHealthFeature.FeatureId, "Drive health"),
                Tuple.Create(RestoreStatusFeature.FeatureId, "System Restore")
            })
            {
                DetectResult d;
                try { d = await Task.Run(() => _app.Feature(pair.Item1).DetectAsync(CancellationToken.None)); }
                catch (Exception ex) { _app.Log.Error("PC details: " + pair.Item1, ex); all.Add(new DetailItem(pair.Item2, "Unavailable", "Couldn't be read")); continue; }
                if (summary == null) summary = d.CurrentState;
                if (d.Details.Count == 0) all.Add(new DetailItem(pair.Item2, "Status", d.CurrentState ?? d.Reason ?? "Unavailable"));
                foreach (var x in d.Details) all.Add(new DetailItem(pair.Item2, x.Label, x.Value));
            }
            Dialogs.Info(new InfoViewModel("PC details", summary, all, null, null, _app.Log));
        }
    }

    public sealed class TaskResultViewModel
    {
        public string Name { get; set; }
        public string Status { get; set; }
        public string Message { get; set; }
    }

    /// <summary>Progress window for tools: live output (collapsed by default), honest cancel, one combined result.</summary>
    public sealed class TaskRunViewModel : ObservableObject
    {
        private const int MaxOutput = 60000;
        private readonly AppServices _app;
        private readonly IList<IFeature> _features;
        private readonly RunOptions _options;
        private readonly StringBuilder _output = new StringBuilder();
        private CancellationTokenSource _cts;
        private bool _running, _cancelRequested, _showOutput;
        private string _status, _summary, _currentId;

        public TaskRunViewModel(AppServices app, string title, IList<IFeature> features, RunOptions options)
        {
            _app = app; Title = title; _features = features; _options = options;
            Results = new ObservableCollection<TaskResultViewModel>();
            CancelCommand = new RelayCommand(_ => Cancel(), _ => _running && !_cancelRequested);
            CloseCommand = new RelayCommand(_ => { var h = RequestClose; if (h != null) h(); }, _ => !_running);
            FixCommand = new RelayCommand(_ => { FixRequested = _fix; var h = RequestClose; if (h != null) h(); }, _ => !_running && HasFix);
            ToggleOutputCommand = new RelayCommand(_ => ShowOutput = !ShowOutput);
            RestartExplorerCommand = new RelayCommand(_ => ExplorerRestart.Ask(_app));
        }

        public event Action RequestClose;
        public string Title { get; private set; }
        public ObservableCollection<TaskResultViewModel> Results { get; private set; }
        public ICommand CancelCommand { get; private set; }
        public ICommand CloseCommand { get; private set; }
        public ICommand ToggleOutputCommand { get; private set; }
        public ICommand RestartExplorerCommand { get; private set; }

        public bool IsRunning { get { return _running; } private set { Set(ref _running, value); Raise("IsDone"); Raise("ShowPlainClose"); Raise("ShowMainClose"); CommandManager.InvalidateRequerySuggested(); } }
        public bool IsDone { get { return !_running; } }
        public string Status { get { return _status; } private set { Set(ref _status, value); } }
        public string Summary { get { return _summary; } private set { Set(ref _summary, value); } }
        public string Output { get { return _output.ToString(); } }
        public bool ShowOutput { get { return _showOutput; } set { Set(ref _showOutput, value); } }
        public bool NeedsRestart { get; private set; }

        private string[] _fix = new string[0];
        public ICommand FixCommand { get; private set; }
        /// <summary>Set when the user clicked "Fix now"; the caller runs these after the window closes.</summary>
        public string[] FixRequested { get; private set; }
        public bool HasFix { get { return _fix.Length > 0; } }
        public bool ShowPlainClose { get { return IsDone && HasFix; } }
        public bool ShowMainClose { get { return IsDone && !HasFix; } }
        public string FixText
        {
            get
            {
                return HasFix ? "Fix now runs " + string.Join(", then ", _fix.Select(id => "\"" + _app.Feature(id).Metadata.Name + "\""))
                    + ". It needs internet, can take over an hour and can't be stopped once started." : null;
            }
        }

        /// <summary>Fills the window from a finished run, and offers a fix when a result has one that didn't already succeed.</summary>
        public void Show(BatchResult r)
        {
            foreach (var op in r.Operations)
                Results.Add(new TaskResultViewModel { Name = op.FeatureName, Status = op.Label ?? Friendly(op.StatusValue), Message = op.Message });
            NeedsRestart = r.Operations.Any(o => o.RestartNeeded == "Explorer" && o.StatusValue == OperationStatus.Success);
            var ok = r.Operations.Count(o => o.StatusValue == OperationStatus.Success);
            Summary = r.AdminDeclined ? "Administrator permission wasn't given, so nothing ran."
                : ok == r.Operations.Count ? "Finished." : ok + " of " + r.Operations.Count + " finished successfully.";
            if (r.Error != null) Summary += " " + r.Error;
            var done = r.Operations.Where(o => o.StatusValue == OperationStatus.Success).Select(o => o.FeatureId).ToList();
            _fix = r.Operations.Where(o => o.FixWith != null && o.FixWith.Length > 0 && !done.Contains(o.FixWith[0])).SelectMany(o => o.FixWith).Distinct().ToArray();
            Raise("HasFix"); Raise("FixText"); Raise("ShowPlainClose"); Raise("ShowMainClose");
        }

        public async Task StartAsync()
        {
            IsRunning = true;
            _cts = new CancellationTokenSource();
            Status = "Starting...";
            var progress = new Progress<OperationProgress>(p =>
            {
                _currentId = p.FeatureId;
                if (!_cancelRequested) Status = "(" + (p.Index + 1) + " of " + p.Total + ") " + p.FeatureName;
                if (!string.IsNullOrEmpty(p.Message))
                {
                    if (_output.Length > MaxOutput) _output.Remove(0, _output.Length - MaxOutput / 2);
                    _output.AppendLine(p.Message);
                    Raise("Output");
                }
            });
            try
            {
                if (!_app.Os.GetOsInfo().IsElevated && _features.Any(f => f.Metadata.NeedsAdmin)) Status = "Waiting for administrator permission...";
                var r = await _app.Executor.RunAsync(_features, _options, progress, _cts.Token);
                Show(r);
            }
            catch (Exception ex)
            {
                _app.Log.Error("Tool run failed", ex);
                Summary = OperationEngine.FriendlyError(ex);
            }
            finally
            {
                _cts.Dispose(); _cts = null;
                Status = null;
                IsRunning = false;
                Raise("NeedsRestart");
            }
        }

        private void Cancel()
        {
            _cancelRequested = true;
            if (_cts != null) _cts.Cancel();
            var f = _features.FirstOrDefault(x => x.Metadata.Id == _currentId);
            Status = f != null && !f.Metadata.CanInterrupt
                ? "This repair can't be safely interrupted at this stage. S.W.A.T. will let it finish, then stop."
                : "Stopping after the current step. Anything already done isn't undone.";
            CommandManager.InvalidateRequerySuggested();
        }

        private static string Friendly(OperationStatus s)
        {
            switch (s)
            {
                case OperationStatus.Success: return "Done";
                case OperationStatus.Partial: return "Partly done";
                case OperationStatus.Skipped: return "Skipped";
                case OperationStatus.Cancelled: return "Cancelled";
                case OperationStatus.Interrupted: return "Interrupted";
                default: return "Didn't work";
            }
        }
    }
}
