using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using Microsoft.Win32;
using SWAT.Core;
using SWAT.Operations;

namespace SWAT.App.ViewModels
{
    public sealed class PreferenceRowViewModel : ObservableObject
    {
        private readonly Action<PreferenceRowViewModel> _changed;
        private readonly ILogger _log;
        private string _desired;
        private bool _showMore;

        public PreferenceRowViewModel(IPreference pref, PreferenceState state, string saved, Action<PreferenceRowViewModel> changed, ILogger log)
        {
            Pref = pref;
            State = state ?? new PreferenceState { Availability = Availability.Unavailable, Reason = "Couldn't be checked." };
            _changed = changed;
            _log = log;
            IsSaved = PreferencePlanner.IsValidOption(pref, saved);
            _desired = IsSaved ? saved : State.CurrentKey;
            ToggleMoreCommand = new RelayCommand(_ => ShowMore = !ShowMore);
            OpenManualCommand = new RelayCommand(_ => ExternalLauncher.Open(Pref.ManualUri, _log));
        }

        public IPreference Pref { get; private set; }
        public PreferenceState State { get; private set; }
        public bool IsSaved { get; private set; }
        public string Desired { get { return _desired; } }

        public string Title { get { return Pref.Title; } }
        public string Tag { get { return Pref is SWAT.Operations.TaskStartupPreference ? "Scheduled task" : null; } }
        public string Description { get { return Pref.Description; } }
        public string MoreInfo { get { return Pref.MoreInfo; } }
        public bool IsToggle { get { return Pref.IsToggle; } }
        public bool IsChoice { get { return !Pref.IsToggle; } }
        public IReadOnlyList<PreferenceOption> Options { get { return Pref.Options; } }
        public bool IsUsable { get { return PreferencePlanner.IsUsable(State); } }

        public bool IsOn
        {
            get { return _desired == Pref.Options[0].Key; }
            set { SetDesired(value ? Pref.Options[0].Key : Pref.Options[1].Key); }
        }

        public PreferenceOption SelectedOption
        {
            get { return Pref.Options.FirstOrDefault(o => o.Key == _desired); }
            set { if (value != null) SetDesired(value.Key); }
        }

        private void SetDesired(string key)
        {
            if (key == _desired) return;
            _desired = key;
            IsSaved = true;
            Raise("IsOn"); Raise("SelectedOption"); Raise("Note"); Raise("NeedsChange"); Raise("ShowManualButton");
            _changed(this);
        }

        public bool NeedsChange { get { return PreferencePlanner.NeedsChange(Pref, State, _desired); } }
        public bool NeedsManualHelp { get { return PreferencePlanner.NeedsManualHelp(Pref, State, _desired); } }
        public bool ShowManualButton { get { return NeedsManualHelp; } }

        /// <summary>One short line, only when it helps: why it can't be used, or that Windows differs right now.</summary>
        public string Note
        {
            get
            {
                if (!IsUsable) return State.Reason;
                if (NeedsChange) return "Windows has " + State.CurrentLabel + " now. This changes when you apply.";
                if (NeedsManualHelp) return "Your default browser is " + State.CurrentLabel + ". Windows needs you to choose Chrome.";
                return null;
            }
        }

        public bool ShowMore { get { return _showMore; } set { Set(ref _showMore, value); } }
        public ICommand ToggleMoreCommand { get; private set; }
        public ICommand OpenManualCommand { get; private set; }
        public string ManualButtonText { get { return Pref.ManualButtonText; } }
    }

    public sealed class LinkViewModel
    {
        public LinkViewModel(string text, string uri, ILogger log)
        {
            Text = text;
            OpenCommand = new RelayCommand(_ => ExternalLauncher.Open(uri, log));
        }
        public string Text { get; private set; }
        public ICommand OpenCommand { get; private set; }
    }

    public sealed class PreferenceGroupViewModel
    {
        public string Name { get; set; }
        public ObservableCollection<PreferenceRowViewModel> Rows { get; } = new ObservableCollection<PreferenceRowViewModel>();
        public List<LinkViewModel> Links { get; } = new List<LinkViewModel>();
        public string EmptyText { get; set; }
        public bool ShowEmpty { get { return Rows.Count == 0 && !string.IsNullOrEmpty(EmptyText); } }
        public bool HasLinks { get { return Links.Count > 0; } }
    }

    public sealed class HelpItemViewModel
    {
        public string Title { get; set; }
        public string Message { get; set; }
        public string ButtonText { get; set; }
        public ICommand ButtonCommand { get; set; }
        public string SecondButtonText { get; set; }
        public ICommand SecondButtonCommand { get; set; }
        public bool HasButton { get { return ButtonCommand != null; } }
        public bool HasSecondButton { get { return SecondButtonCommand != null; } }
    }

    /// <summary>The short result shown after applying (or after cleaning): counts, what needs help, Done/Details/Undo.</summary>
    public sealed class OutcomeViewModel : ObservableObject
    {
        public string Headline { get; set; }
        public List<string> Lines { get; } = new List<string>();
        public ObservableCollection<HelpItemViewModel> Help { get; } = new ObservableCollection<HelpItemViewModel>();
        public bool ShowRestartExplorer { get; set; }
        public ICommand RestartExplorerCommand { get; set; }
        public ICommand DoneCommand { get; set; }
        public ICommand DetailsCommand { get; set; }
        public ICommand UndoCommand { get; set; }
        public bool CanUndo { get; set; }
        public bool HasHelp { get { return Help.Count > 0; } }
        public List<HistoryEntry> UndoEntries { get; } = new List<HistoryEntry>();
        public Dictionary<string, List<string>> PrefIdByOperation { get; } = new Dictionary<string, List<string>>();
    }

    public static class ExplorerRestart
    {
        public static void Ask(AppServices app)
        {
            if (!Dialogs.YesNo("Restart File Explorer",
                "File Explorer and the taskbar close for a moment and Windows starts them again. Open Explorer windows will close.\n\nRestart now?")) return;
            try { app.FeatureServices.Explorer.RestartShell(); app.Log.Info("Explorer restarted at the user's request."); }
            catch (Exception ex) { app.Log.Error("Explorer restart failed", ex); Dialogs.Message("Restart File Explorer", "File Explorer couldn't be restarted. Sign out and back in instead."); }
        }
    }

    /// <summary>My Preferences: choose how Windows should be, then Apply My Preferences. The default screen.</summary>
    public sealed class PreferencesViewModel : ObservableObject
    {
        private readonly AppServices _app;
        private readonly List<PreferenceRowViewModel> _rows = new List<PreferenceRowViewModel>();
        private bool _loading;
        private bool _busy;
        private OutcomeViewModel _outcome;
        private string _notice;
        private readonly AsyncRelayCommand _apply;

        public PreferencesViewModel(AppServices app)
        {
            _app = app;
            Groups = new ObservableCollection<PreferenceGroupViewModel>();
            _apply = new AsyncRelayCommand(_ => ApplyAsync(), _ => ChangeCount > 0 && !_busy && !_loading);
            ApplyCommand = _apply;
            ExportCommand = new RelayCommand(_ => Export(), _ => !_busy);
            ImportCommand = new AsyncRelayCommand(_ => ImportAsync(), _ => !_busy && !_loading);
            NewProfileCommand = new AsyncRelayCommand(_ => NewProfileAsync(), _ => !_busy && !_loading);
            DeleteProfileCommand = new AsyncRelayCommand(_ => DeleteProfileAsync(), _ => !_busy && !_loading && Profiles.Count > 1);
            RefreshProfiles();
        }

        // ---- Named profiles (PREF.MULTI / PERF.PROFILES): choosing one only stages choices --------------------------
        public ObservableCollection<string> Profiles { get; } = new ObservableCollection<string>();
        public ICommand NewProfileCommand { get; private set; }
        public ICommand DeleteProfileCommand { get; private set; }
        private bool _switching;

        private void RefreshProfiles()
        {
            _switching = true;
            Profiles.Clear();
            foreach (var n in _app.Preferences.ProfileNames()) Profiles.Add(n);
            Raise("SelectedProfile");
            _switching = false;
        }

        public string SelectedProfile
        {
            get { return _app.Preferences.ActiveProfile; }
            set
            {
                if (_switching || value == null || value == _app.Preferences.ActiveProfile) return;
                _app.Preferences.SwitchProfile(value);
                Outcome = null;
                var _ = LoadAsync();
                Notice = "Switched to \"" + value + "\". Click Apply My Preferences to make Windows match it.";
            }
        }

        private async Task NewProfileAsync()
        {
            var starts = new List<string> { "A copy of \"" + _app.Preferences.ActiveProfile + "\"" };
            starts.AddRange(PreferenceCatalogV14.Presets.Keys.Select(k => k + " preset"));
            var vm = new PromptViewModel { Title = "New profile", Label = "Name", Text = "", Options = starts, SelectedOption = starts[0], OptionsLabel = "Start from", PrimaryText = "Create" };
            if (!DialogsV14.Prompt(vm)) return;
            var name = (vm.Text ?? "").Trim();
            IEnumerable<PreferenceValue> values = _app.Preferences.All();
            var preset = PreferenceCatalogV14.Presets.Keys.FirstOrDefault(k => vm.SelectedOption == k + " preset");
            if (preset != null)
            {
                // Presets only use settings this PC offers; the rest are skipped.
                values = PreferenceCatalogV14.Presets[preset].Where(v => _rows.Any(r => r.Pref.Id == v.Id && PreferencePlanner.IsValidOption(r.Pref, v.Value) && r.IsUsable)).ToList();
            }
            if (!_app.Preferences.CreateProfile(name, values)) { Dialogs.Message("New profile", "Use a short name (letters, numbers, spaces) that isn't already taken."); return; }
            RefreshProfiles();
            Outcome = null;
            await LoadAsync();
            Notice = "Created \"" + name + "\". Review the switches, then click Apply My Preferences.";
        }

        private async Task DeleteProfileAsync()
        {
            var name = _app.Preferences.ActiveProfile;
            if (!Dialogs.YesNo("Delete profile", "Delete the profile \"" + name + "\"? Windows isn't changed.")) return;
            if (!_app.Preferences.DeleteActiveProfile()) return;
            RefreshProfiles();
            await LoadAsync();
            Notice = "Deleted \"" + name + "\". Now using \"" + _app.Preferences.ActiveProfile + "\".";
        }

        public ObservableCollection<PreferenceGroupViewModel> Groups { get; private set; }
        public ICommand ApplyCommand { get; private set; }
        public ICommand ExportCommand { get; private set; }
        public ICommand ImportCommand { get; private set; }

        public bool IsLoading { get { return _loading; } private set { if (Set(ref _loading, value)) RaiseSummary(); } }
        public bool IsBusy { get { return _busy; } private set { if (Set(ref _busy, value)) RaiseSummary(); } }
        public OutcomeViewModel Outcome { get { return _outcome; } private set { if (Set(ref _outcome, value)) { Raise("ShowOutcome"); Raise("ShowEditor"); } } }
        public bool ShowOutcome { get { return _outcome != null; } }
        public bool ShowEditor { get { return _outcome == null; } }
        public string Notice { get { return _notice; } set { Set(ref _notice, value); } }

        public int ChangeCount { get { return _rows.Count(r => r.NeedsChange); } }

        public string Headline
        {
            get
            {
                if (_loading) return "Checking your Windows settings...";
                if (_busy) return "Applying your preferences...";
                var n = ChangeCount;
                if (n > 0) return n == 1 ? "1 setting needs applying" : n + " settings need applying";
                if (!_rows.Any(r => r.IsSaved)) return "Choose how you'd like Windows to work, then click Apply My Preferences.";
                var manual = _rows.Count(r => r.NeedsManualHelp);
                if (manual > 0) return "Almost there: " + manual + " item needs you to finish it in Windows.";
                return "You're all set. Windows matches your preferences.";
            }
        }

        private void RaiseSummary()
        {
            Raise("Headline"); Raise("ChangeCount");
            CommandManager.InvalidateRequerySuggested();
        }

        private bool? ClassicVerdict(string build)
        {
            var v = _app.Preferences.GetCheck("classic-menu/" + build);
            return v == "works" ? true : v == "fails" ? (bool?)false : null;
        }

        private bool? GroupingVerdict(string build)
        {
            var v = _app.Preferences.GetCheck("grouping/" + build);
            return v == "works" ? true : v == "fails" ? (bool?)false : null;
        }

        public async Task LoadAsync()
        {
            IsLoading = true;
            try
            {
                var loaded = await Task.Run(() =>
                {
                    var prefs = PreferenceCatalog.CreateStatic(_app.FeatureServices, ClassicVerdict, GroupingVerdict);
                    try { prefs.AddRange(PreferenceCatalog.CreateStartup(_app.FeatureServices, PreferenceCatalog.DefaultStartupReader(_app.FeatureServices), CancellationToken.None)); }
                    catch (Exception ex) { _app.Log.Error("Startup apps could not be read", ex); }
                    try { prefs.AddRange(PreferenceCatalogV14.CreateTasks(_app.FeatureServices, CancellationToken.None)); }
                    catch (Exception ex) { _app.Log.Error("Startup tasks could not be read", ex); }
                    return prefs.Select(p =>
                    {
                        PreferenceState st;
                        try { st = p.DetectAsync(CancellationToken.None).GetAwaiter().GetResult(); }
                        catch (Exception ex) { _app.Log.Error("Could not check " + p.Id, ex); st = new PreferenceState { Availability = Availability.Unavailable, Reason = "SWAT couldn't check this setting." }; }
                        return Tuple.Create(p, st);
                    }).ToList();
                });

                _rows.Clear();
                Groups.Clear();
                var build = _app.Os.GetOsInfo().Build;
                foreach (var name in PreferenceGroups.Order)
                {
                    var g = new PreferenceGroupViewModel { Name = name };
                    if (name == PreferenceGroups.Startup) g.EmptyText = "No startup apps of your own were found.";
                    foreach (var t in loaded.Where(x => x.Item1.Group == name))
                    {
                        // Hide preferences this Windows version can't use at all; keep ones that are only blocked for a reason worth explaining.
                        // Windows 10 already has the classic right-click menu, so that row is never shown there.
                        if (t.Item2.Availability == Availability.UnsupportedBuild
                            && !(t.Item1.Id == ClassicMenuFeature.FeatureId && build >= WindowsBuild.Windows11)) continue;
                        var row = new PreferenceRowViewModel(t.Item1, t.Item2, _app.Preferences.Get(t.Item1.Id), OnRowChanged, _app.Log);
                        _rows.Add(row);
                        g.Rows.Add(row);
                    }
                    foreach (var l in PreferenceCatalog.Links.Where(x => x.Group == name && build >= x.MinBuild)) g.Links.Add(new LinkViewModel(l.Text, l.Uri, _app.Log));
                    if (g.Rows.Count > 0 || g.HasLinks || g.ShowEmpty) Groups.Add(g);
                }
            }
            finally { IsLoading = false; }
        }

        private void OnRowChanged(PreferenceRowViewModel row)
        {
            _app.Preferences.Set(row.Pref.Id, row.Desired);
            Notice = null;
            RaiseSummary();
        }

        // ---- Apply ------------------------------------------------------------------------------------------------
        private async Task ApplyAsync()
        {
            var changes = _rows.Where(r => r.NeedsChange).ToList();
            if (changes.Count == 0) return;
            int alreadyCorrect = _rows.Count(r => r.IsSaved && r.IsUsable && !r.NeedsChange && !r.NeedsManualHelp);
            var manual = _rows.Where(r => r.NeedsManualHelp).ToList();
            var classicChange = changes.FirstOrDefault(r => r.Pref is ClassicMenuPreference && r.Desired == "on" && ((ClassicMenuPreference)r.Pref).NeedsVisualCheck);

            var groupingChange = changes.FirstOrDefault(r => r.Pref is GroupingPreference && r.Desired == "on" && ((GroupingPreference)r.Pref).NeedsVisualCheck);

            IsBusy = true;
            Notice = null;
            BatchResult result;
            // One feature per change, except administrator choice features of the same kind, which share one prompt.
            var features = new List<IFeature>();
            var rowsFor = new List<List<PreferenceRowViewModel>>();
            foreach (var r in changes)
            {
                var f = r.Pref.CreateChange(r.Desired);
                var cf = f as IChoiceFeature;
                if (cf != null && f.Metadata.NeedsAdmin)
                {
                    int idx = features.FindIndex(x => x.Metadata.Id == f.Metadata.Id);
                    if (idx >= 0)
                    {
                        var first = (IChoiceFeature)features[idx];
                        first.SetSelectedChoices(first.SelectedChoices.Concat(cf.SelectedChoices).ToList());
                        rowsFor[idx].Add(r);
                        continue;
                    }
                }
                features.Add(f);
                rowsFor.Add(new List<PreferenceRowViewModel> { r });
            }
            try { result = await _app.Executor.RunAsync(features, null, null, CancellationToken.None); }
            finally { IsBusy = false; }

            var outcome = new OutcomeViewModel();
            int applied = 0;
            var used = new HashSet<OperationRecord>();
            for (int i = 0; i < features.Count; i++)
            {
                var f = features[i];
                var op = result.Operations.FirstOrDefault(o => !used.Contains(o) && o.FeatureId == f.Metadata.Id && o.FeatureName == f.Metadata.Name)
                      ?? result.Operations.FirstOrDefault(o => !used.Contains(o) && o.FeatureId == f.Metadata.Id);
                if (op == null) { foreach (var row in rowsFor[i]) outcome.Help.Add(new HelpItemViewModel { Title = row.Title, Message = "SWAT has no result for this change." }); continue; }
                used.Add(op);
                outcome.PrefIdByOperation[op.OperationId] = rowsFor[i].Select(x => x.Pref.Id).ToList();
                var st = op.StatusValue;
                if (st == OperationStatus.Success || st == OperationStatus.RestartRequired)
                {
                    applied += rowsFor[i].Count;
                    if (op.RestartNeeded == "Explorer") outcome.ShowRestartExplorer = true;
                }
                else if (st == OperationStatus.Skipped && (op.Message ?? "").StartsWith("Already", StringComparison.Ordinal)) alreadyCorrect += rowsFor[i].Count;
                else foreach (var row in rowsFor[i]) outcome.Help.Add(new HelpItemViewModel { Title = row.Title, Message = op.Message });
            }
            foreach (var m in manual)
                outcome.Help.Add(new HelpItemViewModel { Title = m.Title, Message = "Windows needs you to choose this yourself.", ButtonText = m.ManualButtonText, ButtonCommand = m.OpenManualCommand });

            if (classicChange != null && result.Operations.Any(o => o.FeatureId == ClassicMenuFeature.FeatureId && o.StatusValue == OperationStatus.Success))
            {
                var build = ClassicMenuPreference.BuildKey(_app.Os.GetOsInfo());
                outcome.Help.Add(new HelpItemViewModel
                {
                    Title = "Check the classic right-click menu",
                    Message = "Restart File Explorer, then right-click a file. Do you see the full menu without \"Show more options\"?",
                    ButtonText = "Yes, it works",
                    ButtonCommand = new RelayCommand(_ => { _app.Preferences.SetCheck("classic-menu/" + build, "works"); RemoveHelp(outcome, "Check the classic right-click menu"); }),
                    SecondButtonText = "No, undo it",
                    SecondButtonCommand = new AsyncRelayCommand(async _ => await ClassicDidNotWorkAsync(outcome, build))
                });
            }

            if (groupingChange != null && result.Operations.Any(o => o.FeatureId == FolderGroupingFeature.FeatureId && o.StatusValue == OperationStatus.Success))
            {
                var gbuild = GroupingPreference.BuildKey(_app.Os.GetOsInfo());
                outcome.Help.Add(new HelpItemViewModel
                {
                    Title = "Check that files are no longer grouped",
                    Message = "Restart File Explorer, then open Downloads or Documents. Are the group headings (Today, Earlier this week...) gone?",
                    ButtonText = "Yes, they're gone",
                    ButtonCommand = new RelayCommand(_ => { _app.Preferences.SetCheck("grouping/" + gbuild, "works"); RemoveHelp(outcome, "Check that files are no longer grouped"); }),
                    SecondButtonText = "No, undo it",
                    SecondButtonCommand = new AsyncRelayCommand(async _ => await GroupingDidNotWorkAsync(outcome, gbuild))
                });
            }

            outcome.Lines.Add(applied == 1 ? "1 setting applied" : applied + " settings applied");
            if (alreadyCorrect > 0) outcome.Lines.Add(alreadyCorrect + " already correct");
            if (outcome.Help.Count > 0) outcome.Lines.Add(outcome.Help.Count == 1 ? "1 needs your help" : outcome.Help.Count + " need your help");
            outcome.Headline = outcome.Help.Count == 0 ? "Done. Your preferences are applied." : applied > 0 ? "Mostly done" : "Nothing could be applied";

            var batchIds = new HashSet<string>(result.BatchIds);
            outcome.UndoEntries.AddRange(_app.History.List().Where(e => batchIds.Contains(e.Batch.BatchId)
                && e.Operation.StatusValue == OperationStatus.Success && e.Operation.Before.Count > 0));
            outcome.CanUndo = outcome.UndoEntries.Count > 0;
            outcome.RestartExplorerCommand = new RelayCommand(_ => ExplorerRestart.Ask(_app));
            outcome.DoneCommand = new RelayCommand(_ => Outcome = null);
            outcome.DetailsCommand = new RelayCommand(_ => Dialogs.History(_app));
            outcome.UndoCommand = new AsyncRelayCommand(_ => UndoAsync(outcome), _ => outcome.CanUndo);

            await LoadAsync();
            Outcome = outcome;
        }

        private static void RemoveHelp(OutcomeViewModel o, string title)
        {
            var item = o.Help.FirstOrDefault(h => h.Title == title);
            if (item != null) o.Help.Remove(item);
        }

        private async Task GroupingDidNotWorkAsync(OutcomeViewModel outcome, string build)
        {
            _app.Preferences.SetCheck("grouping/" + build, "fails");
            var entry = outcome.UndoEntries.FirstOrDefault(e => e.Operation.FeatureId == FolderGroupingFeature.FeatureId);
            if (entry != null)
            {
                await _app.History.RollbackAsync(entry, true, CancellationToken.None);
                outcome.UndoEntries.Remove(entry);
            }
            _app.Preferences.Remove(new[] { FolderGroupingFeature.FeatureId });
            RemoveHelp(outcome, "Check that files are no longer grouped");
            Notice = "Undone. Never grouping files is marked as not available on this Windows version. Restart File Explorer to finish.";
            await LoadAsync();
        }

        private async Task ClassicDidNotWorkAsync(OutcomeViewModel outcome, string build)
        {
            _app.Preferences.SetCheck("classic-menu/" + build, "fails");
            var entry = outcome.UndoEntries.FirstOrDefault(e => e.Operation.FeatureId == ClassicMenuFeature.FeatureId);
            if (entry != null)
            {
                await _app.History.RollbackAsync(entry, true, CancellationToken.None);
                outcome.UndoEntries.Remove(entry);
            }
            _app.Preferences.Remove(new[] { ClassicMenuFeature.FeatureId });
            RemoveHelp(outcome, "Check the classic right-click menu");
            Notice = "Undone. The classic right-click menu is marked as not available on this Windows version. Restart File Explorer to finish.";
            await LoadAsync();
        }

        private async Task UndoAsync(OutcomeViewModel outcome)
        {
            if (!Dialogs.YesNo("Undo changes", "Put back exactly what Windows had before these changes?")) return;
            var undone = new List<string>();
            var conflicted = new List<HistoryEntry>();
            int failed = 0;
            foreach (var e in outcome.UndoEntries.ToList())
            {
                var r = await _app.History.RollbackAsync(e, false, CancellationToken.None);
                if (r.Status == OperationStatus.Success) undone.Add(e.Operation.OperationId);
                else if (_app.History.PreviewRollback(e).Conflicts.Count > 0) conflicted.Add(e);
                else failed++;
            }
            if (conflicted.Count > 0 && Dialogs.YesNo("Undo changes",
                conflicted.Count + " setting(s) were changed again by something else since SWAT applied them. Undo them anyway?"))
            {
                foreach (var e in conflicted)
                {
                    var r = await _app.History.RollbackAsync(e, true, CancellationToken.None);
                    if (r.Status == OperationStatus.Success) undone.Add(e.Operation.OperationId); else failed++;
                }
            }

            // Undone choices are forgotten, so SWAT doesn't offer to re-apply them.
            _app.Preferences.Remove(undone.Where(outcome.PrefIdByOperation.ContainsKey).SelectMany(id => outcome.PrefIdByOperation[id]));
            Outcome = null;
            await LoadAsync();
            Notice = "Undid " + undone.Count + " change(s)." + (failed > 0 ? " " + failed + " couldn't be undone; see Details in About > History." : "")
                + (outcome.ShowRestartExplorer ? " Restart File Explorer if the taskbar or menu hasn't changed back." : "");
        }

        // ---- Export / import -------------------------------------------------------------------------------------
        private void Export()
        {
            var saved = _app.Preferences.All();
            if (saved.Count == 0) { Dialogs.Message("Export my preferences", "You haven't chosen any preferences yet."); return; }
            var dlg = new SaveFileDialog { Title = "Export my preferences", FileName = "swat-preferences.json", Filter = "S.W.A.T. preferences (*.json)|*.json" };
            if (dlg.ShowDialog() != true) return;
            try
            {
                var p = new ConfigProfile { AppVersion = AppInfo.Version, CreatedUtc = BatchManifest.Stamp(DateTime.UtcNow) };
                p.Preferences.AddRange(saved);
                File.WriteAllText(dlg.FileName, JsonFile.Serialize(p));
                Notice = "Exported " + saved.Count + " preference(s). The file holds only your choices, nothing else about this PC.";
            }
            catch (Exception ex)
            {
                _app.Log.Error("Preferences export failed", ex);
                Notice = "That file couldn't be saved: " + ex.Message;
            }
        }

        private async Task ImportAsync()
        {
            var dlg = new OpenFileDialog { Title = "Import my preferences", Filter = "S.W.A.T. preferences (*.json)|*.json" };
            if (dlg.ShowDialog() != true) return;
            ConfigProfile profile = null;
            string problem;
            try
            {
                if (new FileInfo(dlg.FileName).Length > 256 * 1024) problem = "That file is too large to be a S.W.A.T. preferences file.";
                else
                {
                    profile = JsonFile.Deserialize<ConfigProfile>(File.ReadAllText(dlg.FileName));
                    problem = profile == null ? "That file couldn't be read." : profile.Validate();
                }
            }
            catch (Exception ex) { _app.Log.Warn("Import failed: " + ex.Message); problem = "That isn't a S.W.A.T. preferences file."; }
            if (problem != null) { Dialogs.Message("Import my preferences", problem); return; }

            var usable = new List<PreferenceValue>();
            var lines = new List<string>();
            int skipped = 0;
            foreach (var v in profile.Preferences.GroupBy(x => x.Id).Select(g => g.Last()))
            {
                var row = _rows.FirstOrDefault(r => r.Pref.Id == v.Id);
                if (row == null || !PreferencePlanner.IsValidOption(row.Pref, v.Value) || !row.IsUsable) { skipped++; continue; }
                usable.Add(v);
                lines.Add(row.Title + ": " + PreferencePlanner.LabelFor(row.Pref, v.Value));
            }
            if (usable.Count == 0) { Dialogs.Message("Import my preferences", "None of the preferences in that file apply to this PC."); return; }

            var vm = new ConfirmViewModel
            {
                Title = "Import my preferences",
                Intro = "These choices will replace yours on this PC. Nothing changes in Windows until you click Apply My Preferences.",
                Lines = lines,
                Warning = skipped > 0 ? skipped + " item(s) don't apply to this PC and will be skipped." : null,
                PrimaryText = "Load preferences"
            };
            if (!Dialogs.Confirm(vm)) return;
            foreach (var v in usable) _app.Preferences.Set(v.Id, v.Value);
            await LoadAsync();
            Notice = "Loaded " + usable.Count + " preference(s). Review them, then click Apply My Preferences.";
        }
    }
}
