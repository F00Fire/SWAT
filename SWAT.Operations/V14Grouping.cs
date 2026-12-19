using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SWAT.Core;

namespace SWAT.Operations
{
    /// <summary>
    /// How Explorer remembers "Group by" for folders. Windows has no single global switch: each folder keeps its own
    /// saved view (Shell Bags), and Explorer can create a new one whenever you change a view. SWAT therefore does two
    /// things: it switches grouping off in the folders that have it, and sets a "no grouping" default for the main folder types.
    /// </summary>
    public static class FolderGrouping
    {
        public const string BagsKey = @"Software\Classes\Local Settings\Software\Microsoft\Windows\Shell\Bags";
        public const int MaxFolders = 3000;

        /// <summary>Generic, Documents, Pictures, Music, Videos and Downloads folder types.</summary>
        public static readonly string[] Templates =
        {
            "{5C4F28B5-F869-4E84-8E60-F11DB97C5CC7}", "{7D49D726-3C21-4F05-99AA-FDC2C9474656}", "{B3690E58-E961-423B-B687-386EBFD83239}",
            "{94D6DDCC-4A68-4175-A374-BD584A510B78}", "{5FA96407-7E77-483C-AC93-691D05850DE8}", "{885A186E-A440-4ADA-812B-DB871B942259}"
        };

        public static RegistryTarget TemplateTarget(string guid)
        {
            return new RegistryTarget(RegHive.CurrentUser, BagsKey + @"\AllFolders\Shell\" + guid, "GroupView");
        }

        public static List<RegistryTarget> TemplateTargets() { return Templates.Select(TemplateTarget).ToList(); }

        /// <summary>Per-folder saved views that currently group. Read-only. Bounded so a huge history can't make this slow.</summary>
        public static List<RegistryTarget> GroupedFolders(IRegistry reg, CancellationToken ct, out bool truncated)
        {
            truncated = false;
            var list = new List<RegistryTarget>();
            IReadOnlyList<string> bags;
            try { bags = reg.GetSubKeyNames(RegHive.CurrentUser, RegViewKind.Registry64, BagsKey); }
            catch (Exception ex) when (ex is UnauthorizedAccessException || ex is System.Security.SecurityException) { return list; }
            foreach (var bag in bags)
            {
                ct.ThrowIfCancellationRequested();
                if (bag.Length == 0 || !bag.All(char.IsDigit)) continue;
                IReadOnlyList<string> kinds;
                try { kinds = reg.GetSubKeyNames(RegHive.CurrentUser, RegViewKind.Registry64, BagsKey + "\\" + bag + "\\Shell"); }
                catch { continue; }
                foreach (var kind in kinds)
                {
                    var t = new RegistryTarget(RegHive.CurrentUser, BagsKey + "\\" + bag + "\\Shell\\" + kind, "GroupView");
                    RegistryValueSnapshot v;
                    try { v = reg.ReadValue(t); } catch { continue; }
                    if (v.Exists && v.Kind == "DWord" && v.AsInt() != 0)
                    {
                        if (list.Count >= MaxFolders) { truncated = true; return list; }
                        list.Add(t);
                    }
                }
            }
            return list;
        }
    }

    /// <summary>EXP.GROUPING - best-effort "never group files". The other direction removes only the default SWAT added.</summary>
    public sealed class FolderGroupingFeature : FeatureBase
    {
        public const string FeatureId = "EXP.GROUPING";
        private readonly bool _stop;
        private List<RegistryTarget> _targets = new List<RegistryTarget>();
        private bool _truncated;

        public FolderGroupingFeature(FeatureServices s, bool stopGrouping)
            : base(new FeatureMetadata
            {
                Id = FeatureId, Category = FeatureCategory.ExplorerUi, Kind = FeatureKind.Change, Name = "Never group files in folders",
                Risk = RiskTier.Moderate, Scope = ChangeScope.CurrentUser, Reversibility = Reversibility.Full, Restart = RestartType.Explorer, MinBuild = 22000
            }, s)
        {
            _stop = stopGrouping;
        }

        public override bool SupportsRevert { get { return true; } }
        public override IReadOnlyList<RegistryTarget> GetRegistryTargets() { return _targets; }

        public override Task<DetectResult> DetectAsync(CancellationToken ct)
        {
            var gate = GateOs();
            if (gate != null) return Task.FromResult(gate);
            var r = new DetectResult();
            try
            {
                if (_stop)
                {
                    var grouped = FolderGrouping.GroupedFolders(Services.Registry, ct, out _truncated);
                    var templates = FolderGrouping.TemplateTargets().Where(t => Services.Registry.ReadValue(t).AsInt() != 0 || !Services.Registry.ReadValue(t).Exists).ToList();
                    _targets = templates.Concat(grouped).ToList();
                    r.CurrentState = grouped.Count + " folder(s) group files now";
                }
                else
                {
                    _targets = FolderGrouping.TemplateTargets().Where(t => { var v = Services.Registry.ReadValue(t); return v.Exists && v.AsInt() == 0; }).ToList();
                    r.CurrentState = _targets.Count + " default(s) set by SWAT or Windows";
                }
                r.Availability = _targets.Count == 0 ? Availability.AlreadyConfigured : Availability.Available;
                if (_targets.Count == 0) r.Reason = "Already set. Nothing to change.";
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException || ex is System.Security.SecurityException)
            {
                r.Availability = Availability.Unavailable;
                r.Reason = "Windows didn't let SWAT read the folder views.";
            }
            return Task.FromResult(r);
        }

        public override Task<ApplyResult> ApplyAsync(IProgress<string> progress, CancellationToken ct)
        {
            int n = 0;
            foreach (var t in _targets)
            {
                ct.ThrowIfCancellationRequested();
                if (_stop)
                {
                    if (Services.Registry.ReadValue(t).AsInt() == 0) continue;
                    Services.Registry.WriteValue(RegistryValueSnapshot.DWord(t, 0));
                }
                else
                {
                    Services.Registry.DeleteValue(t);
                    Services.Registry.DeleteKeyIfEmpty(t.Hive, t.View, t.SubKey);
                }
                n++;
            }
            Services.Shell.NotifySettingsChanged();
            return Task.FromResult(new ApplyResult
            {
                Status = OperationStatus.Success,
                Message = _stop
                    ? "Grouping turned off for " + n + " saved folder view(s) and set as the default for new ones." + (_truncated ? " More folders than SWAT handles at once still group; apply again to continue." : "")
                      + " Restart File Explorer, then open a folder to check."
                    : "Removed the no-grouping default. Folders you already changed keep their view; use Undo changes to put them back exactly."
            });
        }

        public override Task<VerifyResult> VerifyAsync(CancellationToken ct)
        {
            var bad = _targets.Count(t => _stop ? Services.Registry.ReadValue(t).AsInt() != 0 : Services.Registry.ReadValue(t).Exists);
            return Task.FromResult(bad == 0
                ? VerifyResult.Ok("Read back from Windows. Whether Explorer shows grouping is checked on screen after it restarts.")
                : VerifyResult.Fail(bad + " saved view(s) didn't keep the change."));
        }

        public override RevertPreview PreviewRevert(OperationRecord original) { return RegistryRevert.Preview(Services.Registry, original); }

        public override Task<RevertResult> RevertAsync(OperationRecord original, bool force, CancellationToken ct)
        {
            var r = RegistryRevert.Restore(Services.Registry, original, force);
            if (r.Status == OperationStatus.Success) Services.Shell.NotifySettingsChanged();
            return Task.FromResult(r);
        }
    }

    public sealed class GroupingPreference : IPreference
    {
        private readonly FeatureServices _s;
        private readonly Func<string, bool?> _verdict;

        public GroupingPreference(FeatureServices s, Func<string, bool?> verdict)
        {
            _s = s;
            _verdict = verdict ?? (b => null);
            Options = new[] { new PreferenceOption("on", "On"), new PreferenceOption("off", "Off") };
        }

        public string Id { get { return FolderGroupingFeature.FeatureId; } }
        public string Group { get { return PreferenceGroups.Appearance; } }
        public string Title { get { return "Never group files in folders"; } }
        public string Description { get { return "No \"Today\", \"Earlier this week\" or other group headings in file lists."; } }
        public string MoreInfo
        {
            get
            {
                return "Windows remembers grouping separately for every folder, so there is no single setting. SWAT turns grouping off in the folders that have it "
                     + "and sets \"no grouping\" as the default for new Documents, Pictures, Music, Videos, Downloads and other folders. "
                     + "It's best effort: if you choose Group by in a folder later, that folder will group again, and SWAT will offer to apply again. "
                     + "Close extra File Explorer windows before applying. After applying, restart File Explorer and open a folder to check.";
            }
        }
        public IReadOnlyList<PreferenceOption> Options { get; private set; }
        public bool IsToggle { get { return true; } }
        public bool IsManual { get { return false; } }
        public string ManualUri { get { return null; } }
        public string ManualButtonText { get { return null; } }
        public string SideEffect { get { return "File Explorer needs to restart before folders stop grouping."; } }
        public RestartType Restart { get { return RestartType.Explorer; } }

        public static string BuildKey(OsInfo os) { return os.BuildString; }
        public bool NeedsVisualCheck { get { return _verdict(BuildKey(_s.Os.GetOsInfo())) == null; } }

        public Task<PreferenceState> DetectAsync(CancellationToken ct)
        {
            var st = new PreferenceState();
            var os = _s.Os.GetOsInfo();
            if (os.Build < 22000) { st.Availability = Availability.UnsupportedBuild; st.Reason = "Not available on this Windows version."; return Task.FromResult(st); }
            try
            {
                bool truncated;
                var grouped = FolderGrouping.GroupedFolders(_s.Registry, ct, out truncated);
                int defaults = FolderGrouping.TemplateTargets().Count(t => { var v = _s.Registry.ReadValue(t); return v.Exists && v.AsInt() == 0; });
                st.Availability = Availability.Available;
                if (defaults == FolderGrouping.Templates.Length && grouped.Count == 0) { st.CurrentKey = "on"; st.CurrentLabel = "On"; }
                else if (defaults == 0) { st.CurrentKey = "off"; st.CurrentLabel = grouped.Count > 0 ? "Off (" + grouped.Count + " folders group files)" : "Off"; }
                else { st.CurrentKey = null; st.CurrentLabel = grouped.Count > 0 ? "Partly on (" + grouped.Count + " folders still group)" : "Partly on"; }
                if (_verdict(BuildKey(os)) == false && st.CurrentKey != "on")
                {
                    st.Availability = Availability.UnsupportedBuild;
                    st.Reason = "Not available on this Windows version. When you tried it, Explorer kept grouping files.";
                }
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException || ex is System.Security.SecurityException)
            {
                st.Availability = Availability.Unavailable;
                st.Reason = "Windows didn't let SWAT read the folder views.";
            }
            return Task.FromResult(st);
        }

        public IFeature CreateChange(string optionKey) { return new FolderGroupingFeature(_s, optionKey == "on"); }
    }
}
