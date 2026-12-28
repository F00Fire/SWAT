using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using SWAT.Core;

namespace SWAT.Operations
{
    /// <summary>
    /// EXP.CLASSIC_CONTEXT - the per-user COM override Windows 11 honours to show the full right-click menu
    /// (HKCU\Software\Classes\CLSID\{86ca1aa0-...}\InprocServer32, default value set to an empty string).
    /// Registry success alone is not treated as feature success: the user confirms the visible menu once per Windows build.
    /// </summary>
    public sealed class ClassicMenuFeature : FeatureBase
    {
        public const string FeatureId = "EXP.CLASSIC_CONTEXT";
        public const string ClsidKey = @"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}";
        public static readonly RegistryTarget Inproc = new RegistryTarget(RegHive.CurrentUser, ClsidKey + @"\InprocServer32", "");
        public static readonly RegistryTarget Parent = new RegistryTarget(RegHive.CurrentUser, ClsidKey, "");

        private readonly bool _on;

        public ClassicMenuFeature(FeatureServices s, bool on)
            : base(new FeatureMetadata
            {
                Id = FeatureId, Category = FeatureCategory.ExplorerUi, Kind = FeatureKind.Change,
                Name = "Use classic right-click menu", Risk = RiskTier.Moderate, Scope = ChangeScope.CurrentUser,
                Reversibility = Reversibility.Full, Restart = RestartType.Explorer, MinBuild = WindowsBuild.Windows11
            }, s)
        {
            _on = on;
        }

        /// <summary>true = classic menu override present, false = Windows default, null = a different value SWAT won't touch.</summary>
        public static bool? State(IRegistry reg)
        {
            var v = reg.ReadValue(Inproc);
            if (!v.KeyExisted) return false;
            if (!v.Exists) return false;
            if (v.Kind == "String" && string.IsNullOrEmpty(v.Data)) return true;
            return null;
        }

        public override bool SupportsRevert { get { return true; } }

        // Order matters for undo: the inner key is restored/removed before its parent.
        public override IReadOnlyList<RegistryTarget> GetRegistryTargets() { return new[] { Inproc, Parent }; }

        public override Task<DetectResult> DetectAsync(CancellationToken ct)
        {
            var gate = GateOs();
            if (gate != null) return Task.FromResult(gate);
            var st = State(Services.Registry);
            var r = new DetectResult { CurrentState = st == true ? "Classic" : st == false ? "Windows 11 menu" : "Custom" };
            if (st == null) { r.Availability = Availability.Unavailable; r.Reason = "Another program has changed this setting, so SWAT leaves it alone."; }
            else if (st == _on) { r.Availability = Availability.AlreadyConfigured; r.Reason = "Already set. Nothing to change."; }
            else r.Availability = Availability.Available;
            return Task.FromResult(r);
        }

        public override Task<ApplyResult> ApplyAsync(IProgress<string> progress, CancellationToken ct)
        {
            if (_on)
            {
                var v = RegistryValueSnapshot.ForTarget(Inproc);
                v.Exists = true; v.KeyExisted = true; v.Kind = "String"; v.Data = "";
                Services.Registry.WriteValue(v);
            }
            else
            {
                Services.Registry.DeleteValue(Inproc);
                Services.Registry.DeleteKeyIfEmpty(RegHive.CurrentUser, RegViewKind.Registry64, Inproc.SubKey);
                Services.Registry.DeleteKeyIfEmpty(RegHive.CurrentUser, RegViewKind.Registry64, ClsidKey);
            }
            return Task.FromResult(new ApplyResult
            {
                Status = OperationStatus.Success,
                Message = (_on ? "Classic right-click menu turned on." : "Windows 11 right-click menu restored.") + " Restart File Explorer to see it."
            });
        }

        public override Task<VerifyResult> VerifyAsync(CancellationToken ct)
        {
            return Task.FromResult(State(Services.Registry) == _on
                ? VerifyResult.Ok("Read back from Windows. The menu itself changes after File Explorer restarts.")
                : VerifyResult.Fail("Windows did not keep the setting."));
        }

        public override RevertPreview PreviewRevert(OperationRecord original) { return RegistryRevert.Preview(Services.Registry, original); }

        public override Task<RevertResult> RevertAsync(OperationRecord original, bool force, CancellationToken ct)
        {
            return Task.FromResult(RegistryRevert.Restore(Services.Registry, original, force));
        }
    }

    public sealed class ClassicMenuPreference : IPreference
    {
        private readonly FeatureServices _s;
        private readonly Func<string, bool?> _verdict;

        /// <param name="verdict">The user's own check on this Windows build: true = worked, false = didn't, null = not checked yet.</param>
        public ClassicMenuPreference(FeatureServices s, Func<string, bool?> verdict)
        {
            _s = s;
            _verdict = verdict ?? (b => null);
            Options = new[] { new PreferenceOption("on", "On"), new PreferenceOption("off", "Off") };
        }

        public string Id { get { return ClassicMenuFeature.FeatureId; } }
        public string Group { get { return PreferenceGroups.Appearance; } }
        public string Title { get { return "Use the classic right-click menu"; } }
        public string Description { get { return "Show the full menu straight away, without clicking \"Show more options\"."; } }
        public string MoreInfo
        {
            get
            {
                return "Uses the per-user setting that Windows 11 reads at File Explorer start-up. Microsoft can stop honouring it in an update, "
                     + "so the first time you turn it on SWAT asks you to check the menu. If it didn't work, SWAT undoes it and marks it as not available on this Windows version.";
            }
        }
        public IReadOnlyList<PreferenceOption> Options { get; private set; }
        public bool IsToggle { get { return true; } }
        public bool IsManual { get { return false; } }
        public string ManualUri { get { return null; } }
        public string ManualButtonText { get { return null; } }
        public string SideEffect { get { return "File Explorer needs to restart before the menu changes."; } }
        public RestartType Restart { get { return RestartType.Explorer; } }

        public static string BuildKey(OsInfo os) { return os.BuildString; }

        /// <summary>True when the user has not yet confirmed the visible menu on this build.</summary>
        public bool NeedsVisualCheck { get { return _verdict(BuildKey(_s.Os.GetOsInfo())) == null; } }

        public Task<PreferenceState> DetectAsync(CancellationToken ct)
        {
            var st = new PreferenceState();
            var os = _s.Os.GetOsInfo();
            if (os.Build < WindowsBuild.Windows11)
            {
                st.Availability = Availability.UnsupportedBuild;
                st.Reason = "Not available on this Windows version.";
                return Task.FromResult(st);
            }
            var state = ClassicMenuFeature.State(_s.Registry);
            if (_verdict(BuildKey(os)) == false && state != true)
            {
                st.Availability = Availability.UnsupportedBuild;
                st.Reason = "Not available on this Windows version. When you tried it, Windows kept the new menu.";
                return Task.FromResult(st);
            }
            if (state == null)
            {
                st.Availability = Availability.Unavailable;
                st.Reason = "Another program has changed this setting, so SWAT leaves it alone.";
                return Task.FromResult(st);
            }
            st.Availability = Availability.Available;
            st.CurrentKey = state == true ? "on" : "off";
            st.CurrentLabel = state == true ? "On" : "Off";
            return Task.FromResult(st);
        }

        public IFeature CreateChange(string optionKey) { return new ClassicMenuFeature(_s, optionKey == "on"); }
    }

    /// <summary>APP.UPGRADE - updates only the apps the user ticks, one WinGet call per app. Never "upgrade --all".</summary>
    public sealed class WingetUpgradeFeature : FeatureBase, IChoiceFeature
    {
        public const string FeatureId = "APP.UPGRADE";
        private static readonly Regex SafeId = new Regex(@"^[A-Za-z0-9][A-Za-z0-9\.\-_]{0,127}$", RegexOptions.Compiled);

        private HashSet<string> _selected = new HashSet<string>();
        private readonly Dictionary<string, WingetUpgrade> _available = new Dictionary<string, WingetUpgrade>(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> _attempted = new List<string>();

        public WingetUpgradeFeature(FeatureServices s)
            : base(new FeatureMetadata
            {
                Id = FeatureId, Category = FeatureCategory.Applications, Kind = FeatureKind.Change,
                Name = "Update selected apps",
                Description = "Install newer versions of the apps you choose, using Windows Package Manager.",
                HelpText = "Downloads from the internet. Each app's installer may ask for administrator permission itself. Updates can't be undone by SWAT.",
                Risk = RiskTier.Moderate, Scope = ChangeScope.Machine, Reversibility = Reversibility.None,
                UsesNetwork = true, SkipRestorePoint = true, DetectIsExpensive = true
            }, s)
        { }

        public IReadOnlyCollection<string> SelectedChoices { get { return _selected; } }

        public void SetSelectedChoices(IEnumerable<string> ids)
        {
            _selected = new HashSet<string>((ids ?? new string[0]).Where(i => i != null && SafeId.IsMatch(i)), StringComparer.OrdinalIgnoreCase);
        }

        public static bool IsSafeId(string id) { return id != null && SafeId.IsMatch(id); }

        private async Task<List<WingetUpgrade>> ListAsync(CancellationToken ct)
        {
            var lines = new List<string>();
            await Services.Process.RunAsync("winget", "upgrade --disable-interactivity", ToolEncoding.Utf8,
                l => { lock (lines) lines.Add(l); }, ct, true).ConfigureAwait(false);
            lock (lines) return WingetParser.ParseUpgrades(lines.ToList());
        }

        public override async Task<DetectResult> DetectAsync(CancellationToken ct)
        {
            if (Services.Process == null || !Services.Process.IsAvailable("winget"))
                return new DetectResult { Availability = Availability.NotInstalled, Reason = "Windows Package Manager (App Installer) isn't installed." };
            var list = await ListAsync(ct).ConfigureAwait(false);
            _available.Clear();
            var r = new DetectResult { Availability = Availability.Available };
            foreach (var u in list.Where(x => x.IdKnown && IsSafeId(x.Id)))
            {
                _available[u.Id] = u;
                r.Choices.Add(new ChoiceItem { Id = u.Id, Label = u.Name, Detail = u.Version + "  ->  " + u.Available });
            }
            if (_selected.Count > 0 && !_selected.Any(_available.ContainsKey))
            {
                r.Availability = Availability.AlreadyConfigured;
                r.Reason = "The selected apps are already up to date.";
            }
            r.CurrentState = r.Choices.Count + " update(s) available";
            return r;
        }

        public override async Task<ApplyResult> ApplyAsync(IProgress<string> progress, CancellationToken ct)
        {
            _attempted.Clear();
            var res = new ApplyResult();
            int ok = 0;
            foreach (var id in _selected.Where(_available.ContainsKey).OrderBy(x => x))
            {
                if (ct.IsCancellationRequested) { res.Skipped.Add(new SkippedItem(_available[id].Name, "Cancelled before it started")); continue; }
                _attempted.Add(id);
                if (progress != null) progress.Report("Updating " + _available[id].Name + "...");
                var exit = await Services.Process.RunAsync("winget",
                    "upgrade --id " + id + " --exact --disable-interactivity --accept-package-agreements",
                    ToolEncoding.Utf8, l => { if (progress != null) progress.Report(l); }, CancellationToken.None, false).ConfigureAwait(false);
                if (exit == 0) ok++;
                else res.Skipped.Add(new SkippedItem(_available[id].Name, "WinGet reported a problem (code " + exit + ")."));
            }
            res.Status = res.Skipped.Count == 0 ? OperationStatus.Success : ok > 0 ? OperationStatus.Partial : OperationStatus.Failed;
            res.Message = "Updated " + ok + " app(s)." + (res.Skipped.Count > 0 ? " " + res.Skipped.Count + " didn't update: " + string.Join("; ", res.Skipped.Select(s => s.Target + " - " + s.Reason)) : "");
            return res;
        }

        public override async Task<VerifyResult> VerifyAsync(CancellationToken ct)
        {
            var still = (await ListAsync(ct).ConfigureAwait(false)).Where(u => _attempted.Contains(u.Id, StringComparer.OrdinalIgnoreCase)).ToList();
            return still.Count == 0
                ? VerifyResult.Ok("Re-checked with WinGet: the updated apps are now current.")
                : VerifyResult.Fail(still.Count + " app(s) still show an update. Some installers only finish after a restart.");
        }
    }
}
