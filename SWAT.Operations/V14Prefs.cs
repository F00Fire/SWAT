using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using SWAT.Core;

namespace SWAT.Operations
{
    // ============================================================ EXP.THEME

    public sealed class ThemePreference : IPreference
    {
        public const string PrefId = "EXP.THEME";
        public const string Key = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
        private static readonly SwitchDef[] Switches = { new SwitchDef("AppsUseLightTheme", "Apps"), new SwitchDef("SystemUsesLightTheme", "Windows") };
        private readonly FeatureServices _s;

        public ThemePreference(FeatureServices s)
        {
            _s = s;
            Options = new[] { new PreferenceOption("light", "Light"), new PreferenceOption("dark", "Dark") };
        }

        public string Id { get { return PrefId; } }
        public string Group { get { return PreferenceGroups.Appearance; } }
        public string Title { get { return "Colour mode"; } }
        public string Description { get { return "Light or dark for Windows and apps."; } }
        public string MoreInfo { get { return "The same setting as Settings > Personalisation > Colours > Choose your mode. Accent colours and themes are left as they are."; } }
        public IReadOnlyList<PreferenceOption> Options { get; private set; }
        public bool IsToggle { get { return false; } }
        public bool IsManual { get { return false; } }
        public string ManualUri { get { return null; } }
        public string ManualButtonText { get { return null; } }
        public string SideEffect { get { return null; } }
        public RestartType Restart { get { return RestartType.None; } }

        public Task<PreferenceState> DetectAsync(CancellationToken ct)
        {
            var vals = Switches.Select(d => _s.Registry.ReadValue(new RegistryTarget(RegHive.CurrentUser, Key, d.Name))).Where(v => v.Exists && v.Kind == "DWord").Select(v => v.AsInt()).ToList();
            var st = new PreferenceState();
            if (vals.Count == 0) { st.Availability = Availability.Unavailable; st.Reason = "Windows doesn't report a colour mode here."; return Task.FromResult(st); }
            st.Availability = Availability.Available;
            if (vals.All(v => v != 0)) { st.CurrentKey = "light"; st.CurrentLabel = "Light"; }
            else if (vals.All(v => v == 0)) { st.CurrentKey = "dark"; st.CurrentLabel = "Dark"; }
            else st.CurrentLabel = "Custom (mixed)";
            return Task.FromResult(st);
        }

        public IFeature CreateChange(string optionKey)
        {
            bool light = optionKey == "light";
            return new DwordSetFeature(new FeatureMetadata
            {
                Id = PrefId, Category = FeatureCategory.ExplorerUi, Name = Title, Kind = FeatureKind.Change, Risk = RiskTier.Moderate,
                Scope = ChangeScope.CurrentUser, Reversibility = Reversibility.Full
            }, _s, Key, Switches, light ? 1 : 0, null, light ? "light" : "dark");
        }
    }

    // ============================================================ PERF.POWER

    public sealed class PowerPlan
    {
        public string Guid { get; set; }
        public string Name { get; set; }
        public bool Active { get; set; }
        public string Key { get { return Guid.Replace("-", "").ToLowerInvariant(); } }
    }

    public static class PowerPlans
    {
        private static readonly Regex Line = new Regex(@"([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})\s+\((.*?)\)\s*(\*)?\s*$", RegexOptions.Compiled);

        public static List<PowerPlan> Parse(IEnumerable<string> lines)
        {
            var list = new List<PowerPlan>();
            foreach (var l in lines)
            {
                var m = Line.Match(l ?? "");
                if (m.Success) list.Add(new PowerPlan { Guid = m.Groups[1].Value.ToLowerInvariant(), Name = m.Groups[2].Value.Trim(), Active = m.Groups[3].Success });
            }
            return list;
        }

        public static List<PowerPlan> Read(IProcessRunner p)
        {
            var lines = new List<string>();
            p.RunAsync("powercfg", "/list", ToolEncoding.Oem, l => { lock (lines) lines.Add(l); }, CancellationToken.None, true).GetAwaiter().GetResult();
            lock (lines) return Parse(lines);
        }
    }

    /// <summary>PERF.POWER - switches the active Windows power plan. Undo puts the previous plan back.</summary>
    public sealed class PowerPlanFeature : FeatureBase
    {
        public const string FeatureId = "PERF.POWER";
        private readonly string _guid;
        private string _previous;

        public PowerPlanFeature(FeatureServices s, string guid)
            : base(new FeatureMetadata
            {
                Id = FeatureId, Category = FeatureCategory.Startup, Kind = FeatureKind.Change, Name = "Power plan",
                Risk = RiskTier.Moderate, Scope = ChangeScope.Machine, Reversibility = Reversibility.Full, SkipRestorePoint = true
            }, s)
        {
            _guid = guid;
        }

        public override bool SupportsRevert { get { return true; } }

        private PowerPlan Active() { return PowerPlans.Read(Services.Process).FirstOrDefault(p => p.Active); }

        public override Task<DetectResult> DetectAsync(CancellationToken ct)
        {
            var active = Active();
            var r = new DetectResult { CurrentState = active == null ? "Unknown" : active.Name };
            if (active == null) { r.Availability = Availability.Unavailable; r.Reason = "Windows didn't report the power plan."; }
            else if (active.Guid == _guid) { r.Availability = Availability.AlreadyConfigured; r.Reason = "Already set. Nothing to change."; }
            else r.Availability = Availability.Available;
            return Task.FromResult(r);
        }

        public override async Task<ApplyResult> ApplyAsync(IProgress<string> progress, CancellationToken ct)
        {
            var a = Active();
            _previous = a == null ? null : a.Guid;
            var exit = await Services.Process.RunAsync("powercfg", "/setactive " + _guid, ToolEncoding.Oem, null, ct, true).ConfigureAwait(false);
            return new ApplyResult
            {
                Status = exit == 0 ? OperationStatus.Success : OperationStatus.Failed,
                Message = exit == 0 ? "Power plan changed." : "Windows didn't change the power plan (it may be managed by your organisation).",
                TechnicalDetails = "previous=" + _previous + ";applied=" + _guid
            };
        }

        public override Task<VerifyResult> VerifyAsync(CancellationToken ct)
        {
            var a = Active();
            return Task.FromResult(a != null && a.Guid == _guid ? VerifyResult.Ok("Windows reports the new plan is active.") : VerifyResult.Fail("Windows still reports a different plan."));
        }

        private static string Part(string details, string name)
        {
            var m = Regex.Match(details ?? "", name + @"=([0-9a-f\-]{36})");
            return m.Success ? m.Groups[1].Value : null;
        }

        public override RevertPreview PreviewRevert(OperationRecord original)
        {
            var p = new RevertPreview();
            var prev = Part(original.TechnicalDetails, "previous");
            var applied = Part(original.TechnicalDetails, "applied");
            if (original.IsReverted || prev == null) { p.CanRevert = false; p.Reason = original.IsReverted ? "Already undone." : "The previous plan wasn't recorded."; return p; }
            p.CanRevert = true;
            var now = Active();
            p.WillRestore.Add("Power plan -> " + prev);
            if (now != null && now.Guid != applied) p.Conflicts.Add(new RevertConflict("Power plan", applied, now.Guid));
            return p;
        }

        public override async Task<RevertResult> RevertAsync(OperationRecord original, bool force, CancellationToken ct)
        {
            var pv = PreviewRevert(original);
            if (!pv.CanRevert) return new RevertResult { Status = OperationStatus.Skipped, Message = pv.Reason };
            if (pv.Conflicts.Count > 0 && !force) return new RevertResult { Status = OperationStatus.Skipped, Message = "The power plan was changed since. Confirm again to undo anyway." };
            var prev = Part(original.TechnicalDetails, "previous");
            await Services.Process.RunAsync("powercfg", "/setactive " + prev, ToolEncoding.Oem, null, ct, true).ConfigureAwait(false);
            var a = Active();
            bool ok = a != null && a.Guid == prev;
            return new RevertResult { Status = ok ? OperationStatus.Success : OperationStatus.Failed, Message = ok ? "Previous power plan restored." : "Windows didn't restore the previous plan." };
        }
    }

    public sealed class PowerPlanPreference : IPreference
    {
        private readonly FeatureServices _s;
        private readonly List<PowerPlan> _plans;

        private PowerPlanPreference(FeatureServices s, List<PowerPlan> plans)
        {
            _s = s; _plans = plans;
            Options = plans.Select(p => new PreferenceOption(p.Key, p.Name)).ToList();
        }

        /// <summary>Null when the PC offers only one plan (many modern laptops) or powercfg isn't available.</summary>
        public static PowerPlanPreference TryCreate(FeatureServices s)
        {
            try
            {
                if (s.Process == null || !s.Process.IsAvailable("powercfg")) return null;
                var plans = PowerPlans.Read(s.Process);
                return plans.Count >= 2 ? new PowerPlanPreference(s, plans) : null;
            }
            catch { return null; }
        }

        public string Id { get { return PowerPlanFeature.FeatureId; } }
        public string Group { get { return PreferenceGroups.Power; } }
        public string Title { get { return "Power plan"; } }
        public string Description { get { return "Balance battery life and performance."; } }
        public string MoreInfo { get { return "Lists the power plans Windows offers on this PC. Higher-performance plans use more power. Undo puts your previous plan back."; } }
        public IReadOnlyList<PreferenceOption> Options { get; private set; }
        public bool IsToggle { get { return false; } }
        public bool IsManual { get { return false; } }
        public string ManualUri { get { return null; } }
        public string ManualButtonText { get { return null; } }
        public string SideEffect { get { return null; } }
        public RestartType Restart { get { return RestartType.None; } }

        public Task<PreferenceState> DetectAsync(CancellationToken ct)
        {
            var a = PowerPlans.Read(_s.Process).FirstOrDefault(p => p.Active);
            return Task.FromResult(a == null
                ? new PreferenceState { Availability = Availability.Unavailable, Reason = "Windows didn't report the power plan." }
                : new PreferenceState { Availability = Availability.Available, CurrentKey = a.Key, CurrentLabel = a.Name });
        }

        public IFeature CreateChange(string optionKey)
        {
            var plan = _plans.First(p => p.Key == optionKey);
            return new PowerPlanFeature(_s, plan.Guid);
        }
    }

    // ============================================================ START.TASKS

    [DataContract]
    public sealed class TaskInfo
    {
        [DataMember] public string Path { get; set; }
        [DataMember] public string State { get; set; }
        [DataMember] public string Author { get; set; }
        [DataMember] public string Action { get; set; }
    }

    public static class ScheduledTasks
    {
        public static readonly Regex PathRule = new Regex(@"^\\[^'""`$;|&<>\[\]*?\r\n]{1,250}$", RegexOptions.Compiled);

        private const string ListScript =
            "$r = @(Get-ScheduledTask | Where-Object { $_.TaskPath -notlike '\\Microsoft\\*' -and @($_.Triggers | Where-Object { $_.CimClass.CimClassName -in 'MSFT_TaskLogonTrigger','MSFT_TaskBootTrigger' }).Count -gt 0 } | ForEach-Object { [pscustomobject]@{ Path=$_.TaskPath + $_.TaskName; State=$_.State.ToString(); Author=$_.Author; Action=((@($_.Actions) | ForEach-Object { $_.Execute }) -join '; ') } }); ConvertTo-Json -InputObject $r -Compress";

        public static Task<List<TaskInfo>> ListAsync(IProcessRunner p, CancellationToken ct) { return PowerShellJson.RunAsync<TaskInfo>(p, ListScript, ct); }

        public static bool IsEligible(TaskInfo t)
        {
            return t != null && t.Path != null && PathRule.IsMatch(t.Path) && !t.Path.StartsWith(@"\Microsoft\", StringComparison.OrdinalIgnoreCase);
        }

        public static string ToggleScript(string path, bool enable)
        {
            if (!PathRule.IsMatch(path ?? "")) throw new ArgumentException("Invalid task path.");
            int cut = path.LastIndexOf('\\');
            var folder = path.Substring(0, cut + 1);
            var name = path.Substring(cut + 1);
            return "try { $t = Get-ScheduledTask -TaskPath '" + folder + "' -TaskName '" + name + "' -ErrorAction Stop; "
                 + (enable ? "Enable-ScheduledTask" : "Disable-ScheduledTask") + " -InputObject $t -ErrorAction Stop | Out-Null; "
                 + "'OK|' + (Get-ScheduledTask -TaskPath '" + folder + "' -TaskName '" + name + "').State } catch { 'ERR|' + $_.Exception.Message }";
        }
    }

    /// <summary>START.TASKS - turns third-party startup/logon scheduled tasks on or off (never Windows' own). Needs administrator.</summary>
    public sealed class ScheduledTaskToggleFeature : FeatureBase, IChoiceFeature
    {
        public const string FeatureId = "START.TASKS";
        private HashSet<string> _selected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private List<Tuple<string, bool>> _confirmed = new List<Tuple<string, bool>>();

        public ScheduledTaskToggleFeature(FeatureServices s, string displayName = null)
            : base(new FeatureMetadata
            {
                Id = FeatureId, Category = FeatureCategory.Startup, Kind = FeatureKind.Change, Name = displayName ?? "Startup tasks",
                Risk = RiskTier.Moderate, Scope = ChangeScope.Machine, NeedsAdmin = true, Reversibility = Reversibility.Partial, SkipRestorePoint = true
            }, s)
        { }

        public IReadOnlyCollection<string> SelectedChoices { get { return _selected; } }
        public void SetSelectedChoices(IEnumerable<string> ids)
        {
            _selected = new HashSet<string>((ids ?? new string[0]).Where(i => i != null && (i.StartsWith("ENABLE|") || i.StartsWith("DISABLE|")) && ScheduledTasks.PathRule.IsMatch(i.Substring(i.IndexOf('|') + 1))), StringComparer.OrdinalIgnoreCase);
        }

        private static bool IsOn(string state) { return state == "Ready" || state == "Running" || state == "Queued"; }

        public override async Task<DetectResult> DetectAsync(CancellationToken ct)
        {
            var tasks = (await ScheduledTasks.ListAsync(Services.Process, ct).ConfigureAwait(false)).Where(ScheduledTasks.IsEligible).ToList();
            _confirmed = new List<Tuple<string, bool>>();
            foreach (var id in _selected)
            {
                bool enable = id.StartsWith("ENABLE|");
                var path = id.Substring(id.IndexOf('|') + 1);
                var t = tasks.FirstOrDefault(x => string.Equals(x.Path, path, StringComparison.OrdinalIgnoreCase));
                if (t != null && IsOn(t.State) != enable && (t.State == "Disabled" || IsOn(t.State))) _confirmed.Add(Tuple.Create(t.Path, enable));
            }
            var r = new DetectResult { Availability = _confirmed.Count > 0 ? Availability.Available : Availability.AlreadyConfigured };
            if (_confirmed.Count == 0) r.Reason = "Already in the requested state. Nothing to change.";
            r.CurrentState = _confirmed.Count + " task(s) to change";
            return r;
        }

        public override async Task<ApplyResult> ApplyAsync(IProgress<string> progress, CancellationToken ct)
        {
            var res = new ApplyResult();
            int ok = 0;
            foreach (var c in _confirmed)
            {
                var lines = await PowerShellJson.RunLinesAsync(Services.Process, ScheduledTasks.ToggleScript(c.Item1, c.Item2), null, ct).ConfigureAwait(false);
                var line = lines.FirstOrDefault(l => l.StartsWith("OK|") || l.StartsWith("ERR|")) ?? "ERR|No result";
                if (line.StartsWith("OK|")) ok++; else res.Skipped.Add(new SkippedItem(c.Item1, line.Substring(4)));
            }
            res.Status = res.Skipped.Count == 0 ? OperationStatus.Success : ok > 0 ? OperationStatus.Partial : OperationStatus.Failed;
            res.Message = "Changed " + ok + " startup task(s)." + (res.Skipped.Count > 0 ? " " + res.Skipped.Count + " couldn't be changed." : "") + " Turn the switch back to undo.";
            return res;
        }

        public override async Task<VerifyResult> VerifyAsync(CancellationToken ct)
        {
            var tasks = await ScheduledTasks.ListAsync(Services.Process, ct).ConfigureAwait(false);
            var wrong = _confirmed.Count(c => { var t = tasks.FirstOrDefault(x => string.Equals(x.Path, c.Item1, StringComparison.OrdinalIgnoreCase)); return t == null || IsOn(t.State) != c.Item2; });
            return wrong == 0 ? VerifyResult.Ok("Windows reports the tasks in the requested state.") : VerifyResult.Fail(wrong + " task(s) aren't in the requested state.");
        }
    }

    public sealed class TaskStartupPreference : IPreference
    {
        private readonly FeatureServices _s;
        private readonly TaskInfo _task;

        public TaskStartupPreference(FeatureServices s, TaskInfo task)
        {
            _s = s; _task = task;
            Options = new[] { new PreferenceOption("on", "On"), new PreferenceOption("off", "Off") };
        }

        public string Id { get { return "START.TASK/" + _task.Path; } }
        public string Group { get { return PreferenceGroups.Startup; } }
        public string Title { get { return _task.Path.Substring(_task.Path.LastIndexOf('\\') + 1) + " (scheduled task)"; } }
        public string Description { get { return string.IsNullOrEmpty(_task.Author) ? "Runs when Windows starts or you sign in" : _task.Author; } }
        public string MoreInfo { get { return "A scheduled task that runs at start-up or sign-in. Turning it off doesn't delete it. Changing it needs administrator permission. Runs: " + Redact.Text(_task.Action ?? "unknown"); } }
        public IReadOnlyList<PreferenceOption> Options { get; private set; }
        public bool IsToggle { get { return true; } }
        public bool IsManual { get { return false; } }
        public string ManualUri { get { return null; } }
        public string ManualButtonText { get { return null; } }
        public string SideEffect { get { return "Windows asks for administrator permission to change startup tasks."; } }
        public RestartType Restart { get { return RestartType.None; } }

        public Task<PreferenceState> DetectAsync(CancellationToken ct)
        {
            var on = _task.State == "Ready" || _task.State == "Running" || _task.State == "Queued";
            var known = on || _task.State == "Disabled";
            return Task.FromResult(known
                ? new PreferenceState { Availability = Availability.Available, CurrentKey = on ? "on" : "off", CurrentLabel = on ? "On" : "Off" }
                : new PreferenceState { Availability = Availability.Unavailable, Reason = "Windows reports this task as " + _task.State + "." });
        }

        public IFeature CreateChange(string optionKey)
        {
            var f = new ScheduledTaskToggleFeature(_s, "Startup task: " + Title);
            f.SetSelectedChoices(new[] { (optionKey == "on" ? "ENABLE|" : "DISABLE|") + _task.Path });
            return f;
        }
    }

    // ============================================================ Presets and the extra catalogue entries

    public static class PreferenceCatalogV14
    {
        private const string Adv = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";

        public static IEnumerable<IPreference> Create(FeatureServices s, Func<string, bool?> groupingVerdict = null)
        {
            var build = s.Os.GetOsInfo().Build;
            var searchOptions = new List<DwordOption> { new DwordOption("hidden", "Hidden", 0), new DwordOption("icon", "Search icon", 1), new DwordOption("box", "Search box", 2) };
            if (build >= 26100) searchOptions.Add(new DwordOption("iconlabel", "Search icon and label", 3));
            var win11 = build >= WindowsBuild.Windows11;
            const string IfUnchanged = " If nothing changes, restart File Explorer or sign out.";
            yield return new DwordPreference("EXP.TASKBAR_SEARCH", PreferenceGroups.Appearance, FeatureCategory.ExplorerUi,
                "Search on the taskbar", "How search appears next to the Start button.",
                win11 ? "The same setting as Settings > Personalisation > Taskbar > Search." : "The same setting as right-clicking the taskbar > Search." + IfUnchanged,
                s, new RegistryTarget(RegHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Search", "SearchboxTaskbarMode"),
                searchOptions.ToArray(), null, false);
            yield return new DwordPreference("EXP.TASKVIEW", PreferenceGroups.Appearance, FeatureCategory.ExplorerUi,
                "Show the Task view button", "The button for switching between windows and desktops.",
                win11 ? "The same setting as Settings > Personalisation > Taskbar > Task view." : "The same setting as right-clicking the taskbar > Show Task View button." + IfUnchanged,
                s, new RegistryTarget(RegHive.CurrentUser, Adv, "ShowTaskViewButton"),
                new[] { new DwordOption("on", "On", 1), new DwordOption("off", "Off", 0) }, "on", true);
            yield return new ThemePreference(s);
            yield return new GroupingPreference(s, groupingVerdict);
            yield return new DwordPreference("PRIV.RECENT_ITEMS", PreferenceGroups.Privacy, FeatureCategory.Privacy,
                "Show recently opened files", "In Start, Jump Lists and File Explorer.",
                "The same setting as Settings > Personalisation > Start > Show recommended files.... Your files aren't deleted.",
                s, new RegistryTarget(RegHive.CurrentUser, Adv, "Start_TrackDocs"),
                new[] { new DwordOption("on", "On", 1), new DwordOption("off", "Off", 0) }, "on", true);
            yield return new DwordPreference("PRIV.START_RECS", PreferenceGroups.Privacy, FeatureCategory.Privacy,
                "Show tips, shortcuts and new apps in Start", "Recommendations in the Start menu.",
                "The same setting as Settings > Personalisation > Start > Show recommendations for tips, shortcuts, new apps and more.",
                s, new RegistryTarget(RegHive.CurrentUser, Adv, "Start_IrisRecommendations"),
                new[] { new DwordOption("on", "On", 1), new DwordOption("off", "Off", 0) }, "on", true, null, null, RestartType.None, 22621);
            var power = PowerPlanPreference.TryCreate(s);
            if (power != null) yield return power;
        }

        public static List<IPreference> CreateTasks(FeatureServices s, CancellationToken ct)
        {
            if (s.Process == null || !s.Process.IsAvailable("powershell")) return new List<IPreference>();
            return ScheduledTasks.ListAsync(s.Process, ct).GetAwaiter().GetResult().Where(ScheduledTasks.IsEligible)
                .OrderBy(t => t.Path, StringComparer.OrdinalIgnoreCase).Select(t => (IPreference)new TaskStartupPreference(s, t)).ToList();
        }

        public const string HighPerformance = "8c5e7fdae8bf4a969a85a6e23a8c635c";

        /// <summary>Built-in starting points for a new profile. They only stage choices; nothing is applied until Apply My Preferences.</summary>
        public static readonly Dictionary<string, PreferenceValue[]> Presets = new Dictionary<string, PreferenceValue[]>
        {
            { "Privacy", new[] { V("PRIV.AD_ID", "off"), V("PRIV.SUGGESTIONS", "reduce"), V("PRIV.RECENT_ITEMS", "off"), V("PRIV.START_RECS", "off") } },
            { "Gaming", new[] { V("PERF.POWER", HighPerformance), V("PRIV.SUGGESTIONS", "reduce"), V("EXP.TASKVIEW", "off") } },
            { "Workstation", new[] { V("EXP.EXTENSIONS", "on"), V("EXP.HIDDENFILES", "on"), V("EXP.HOME", "thispc"), V("EXP.CLASSIC_CONTEXT", "on"), V("EXP.TASKBAR_SEARCH", "icon") } }
        };

        private static PreferenceValue V(string id, string v) { return new PreferenceValue(id, v); }
    }
}
