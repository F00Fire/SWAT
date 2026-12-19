using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SWAT.Core;

namespace SWAT.Operations
{
    /// <summary>
    /// START.TOGGLE - disable or re-enable startup apps for the current user using the same StartupApproved
    /// records Task Manager uses. Nothing is deleted; the exact previous record is saved for restore.
    /// </summary>
    public sealed class StartupToggleFeature : FeatureBase, IChoiceFeature
    {
        public const string FeatureId = "START.TOGGLE";
        private const string ApprovedRoot = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";

        private readonly StartupReader _reader;
        private readonly Dictionary<string, StartupEntry> _known = new Dictionary<string, StartupEntry>();
        private HashSet<string> _selected = new HashSet<string>();
        private List<string> _applied = new List<string>();

        public StartupToggleFeature(FeatureServices s, StartupReader reader = null, string displayName = null)
            : base(new FeatureMetadata
            {
                Id = FeatureId, Category = FeatureCategory.Startup, Kind = FeatureKind.Change,
                Name = displayName ?? "Enable or disable your startup apps",
                Description = "Choose which of your own startup apps start with Windows. Nothing is deleted.",
                HelpText = "Works on startup apps in your own Run list and Startup folder, using the same switch as Task Manager's Startup apps page. "
                         + "Apps that start for all users, scheduled tasks and services are not changed here. SWAT saves the exact previous setting so you can restore it.",
                Risk = RiskTier.Moderate, Scope = ChangeScope.CurrentUser, Reversibility = Reversibility.Full,
                DetectIsExpensive = true,
                SearchTerms = new[] { "startup", "boot", "disable", "enable", "slow", "login", "apps" }
            }, s)
        {
            _reader = reader ?? new StartupReader(s.Registry, s.Files,
                Environment.GetFolderPath(Environment.SpecialFolder.Startup),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup));
        }

        public override bool SupportsRevert { get { return true; } }

        public void SetSelectedChoices(IEnumerable<string> ids)
        {
            _selected = new HashSet<string>(ids ?? new string[0]);
        }

        public IReadOnlyCollection<string> SelectedChoices { get { return _selected; } }

        private static string Id(string verb, StartupEntry e) { return verb + "|" + e.SourceKind + "|" + e.ApprovalName; }

        public override Task<DetectResult> DetectAsync(CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var r = new DetectResult { SettingsUri = "ms-settings:startupapps", SettingsButtonText = "Open Windows Startup apps" };
                _known.Clear();
                var entries = _reader.Read(ct).Where(e => e.IsCurrentUser && (e.State == "Enabled" || e.State == "Disabled")).ToList();
                foreach (var e in entries)
                {
                    var verb = e.State == "Enabled" ? "DISABLE" : "ENABLE";
                    var id = Id(verb, e);
                    _known[id] = e;
                    r.Choices.Add(new ChoiceItem
                    {
                        Id = id,
                        Label = (verb == "DISABLE" ? "Turn off: " : "Turn on: ") + e.Name,
                        Detail = "Currently " + e.State.ToLowerInvariant() + (string.IsNullOrEmpty(e.Publisher) ? "" : "  |  " + e.Publisher)
                    });
                }
                r.CurrentState = entries.Count == 0 ? "No startup apps of your own found"
                    : entries.Count(x => x.State == "Enabled") + " enabled, " + entries.Count(x => x.State == "Disabled") + " disabled";
                r.ProposedState = "Tick the apps you want to change";
                r.Availability = entries.Count == 0 ? Availability.Unavailable : Availability.Available;
                if (entries.Count == 0) r.Reason = "No startup apps in your Run list or Startup folder could be changed here.";
                else if (_selected.Count > 0 && !_selected.Any(_known.ContainsKey))
                {
                    // Every requested change is already in place (or the app is gone): nothing to do.
                    r.Availability = Availability.AlreadyConfigured;
                    r.Reason = "Already in the requested state. Nothing to change.";
                }
                return r;
            }, ct);
        }

        private static string Key(StartupEntry e) { return ApprovedRoot + (e.SourceKind == "RUN" ? "Run" : "StartupFolder"); }

        private IEnumerable<StartupEntry> Chosen()
        {
            foreach (var id in _selected)
            {
                StartupEntry e;
                if (_known.TryGetValue(id, out e)) yield return e;
            }
        }

        public override IReadOnlyList<RegistryTarget> GetRegistryTargets()
        {
            return Chosen().Select(e => new RegistryTarget(RegHive.CurrentUser, Key(e), e.ApprovalName)).ToList();
        }

        public override Task<PreviewResult> PreviewAsync(CancellationToken ct)
        {
            var p = new PreviewResult { Summary = Chosen().Count() + " startup app(s) will change" };
            foreach (var id in _selected.OrderBy(x => x))
            {
                StartupEntry e;
                if (!_known.TryGetValue(id, out e)) continue;
                p.Lines.Add((id.StartsWith("DISABLE") ? "Turn off at startup: " : "Turn on at startup: ") + e.Name);
            }
            p.Lines.Add("Nothing is uninstalled or deleted. Apps that are already running keep running until you close them.");
            return Task.FromResult(p);
        }

        private static byte[] Record(bool enabled)
        {
            var b = new byte[12];
            b[0] = enabled ? (byte)0x02 : (byte)0x03;
            if (!enabled) BitConverter.GetBytes(DateTime.UtcNow.ToFileTimeUtc()).CopyTo(b, 4);
            return b;
        }

        private static RegistryValueSnapshot Snapshot(RegistryTarget t, bool enabled)
        {
            var s = RegistryValueSnapshot.ForTarget(t);
            s.Exists = true; s.KeyExisted = true; s.Kind = "Binary";
            s.Data = RegistryValueSnapshot.EncodeBinary(Record(enabled));
            return s;
        }

        private bool? ReadEnabled(RegistryTarget t)
        {
            var s = Services.Registry.ReadValue(t);
            if (!s.Exists) return true;
            if (s.Kind != "Binary") return null;
            var b = RegistryValueSnapshot.DecodeBinary(s.Data);
            if (b.Length == 0) return null;
            return b[0] == 0x02 || b[0] == 0x06 ? (bool?)true : b[0] == 0x03 || b[0] == 0x07 ? (bool?)false : null;
        }

        public override Task<ApplyResult> ApplyAsync(IProgress<string> progress, CancellationToken ct)
        {
            _applied = new List<string>();
            int disabled = 0, enabled = 0, unchanged = 0;
            foreach (var id in _selected.OrderBy(x => x).ToList())
            {
                StartupEntry e;
                if (!_known.TryGetValue(id, out e)) continue;
                bool wantEnabled = id.StartsWith("ENABLE");
                var t = new RegistryTarget(RegHive.CurrentUser, Key(e), e.ApprovalName);
                if (ReadEnabled(t) == wantEnabled) { unchanged++; _applied.Add(id); continue; }
                Services.Registry.WriteValue(Snapshot(t, wantEnabled));
                _applied.Add(id);
                if (wantEnabled) enabled++; else disabled++;
            }
            return Task.FromResult(new ApplyResult
            {
                Status = OperationStatus.Success,
                Message = "Turned off " + disabled + " and turned on " + enabled + " startup app(s)" + (unchanged > 0 ? " (" + unchanged + " already in that state)." : ".")
                    + " The change applies the next time you sign in."
            });
        }

        public override Task<VerifyResult> VerifyAsync(CancellationToken ct)
        {
            foreach (var id in _applied)
            {
                StartupEntry e;
                if (!_known.TryGetValue(id, out e)) continue;
                var t = new RegistryTarget(RegHive.CurrentUser, Key(e), e.ApprovalName);
                if (ReadEnabled(t) != id.StartsWith("ENABLE"))
                    return Task.FromResult(VerifyResult.Fail("Windows does not show '" + e.Name + "' in the requested state."));
            }
            return Task.FromResult(VerifyResult.Ok("Read back from Windows: all " + _applied.Count + " item(s) are in the requested state."));
        }

        public override RevertPreview PreviewRevert(OperationRecord original) { return RegistryRevert.Preview(Services.Registry, original); }

        public override Task<RevertResult> RevertAsync(OperationRecord original, bool force, CancellationToken ct)
        {
            return Task.FromResult(RegistryRevert.Restore(Services.Registry, original, force));
        }
    }

    public static class ExplorerPolicy
    {
        /// <summary>NoFolderOptions removes Folder Options for the user or machine; treat it as organisation-managed.</summary>
        public static string FolderOptions(IRegistry reg)
        {
            var user = reg.ReadValue(new RegistryTarget(RegHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Policies\Explorer", "NoFolderOptions"));
            var machine = reg.ReadValue(new RegistryTarget(RegHive.LocalMachine, @"Software\Microsoft\Windows\CurrentVersion\Policies\Explorer", "NoFolderOptions"));
            return user.AsInt() == 1 || machine.AsInt() == 1 ? "Your organisation manages this setting on this PC." : null;
        }
    }

    public static class FeatureCatalogM3
    {
        public static void Register(FeatureRegistry reg, FeatureServices s)
        {
            var temp = reg.Get(CleanTempFeature.FeatureId);
            var recycle = new RecycleBinFeature(s);
            var thumbs = new ThumbnailCacheFeature(s);
            reg.Register(recycle);
            reg.Register(thumbs);
            reg.Register(PrivacyCatalog.WindowsUpdateCleanup(s));
            reg.Register(new CleanupScanFeature(s, temp, recycle, thumbs));

            reg.Register(new AppInventoryFeature(s));
            reg.Register(new WingetUpdatesFeature(s));
            reg.Register(new WingetUpgradeFeature(s));
            reg.Register(new BrokenListingScanFeature(s));
            reg.Register(new BrokenListingRemoveFeature(s, false));
            reg.Register(new BrokenListingRemoveFeature(s, true));

            reg.Register(new FileExplorerStartPageFeature(s));
            reg.Register(new TaskbarAlignmentFeature(s));

            reg.Register(new AdvertisingIdFeature(s));
            reg.Register(PrivacyCatalog.Suggestions(s));
            reg.Register(PrivacyCatalog.Diagnostics(s));
            reg.Register(PrivacyCatalog.WebSearch(s));
            reg.Register(PrivacyCatalog.Activity(s));

            reg.Register(new StartupToggleFeature(s));

            reg.Register(new SfcFeature(s));
            reg.Register(new DismCheckFeature(s));
            reg.Register(new DismRestoreFeature(s));
            reg.Register(new FlushDnsFeature(s));
            reg.Register(new NetworkDiagnosticsFeature(s));

            reg.Register(new DriveHealthFeature(s));
            reg.Register(new RestoreStatusFeature(s));
            reg.Register(new RestorePointCreateFeature(s));

            reg.Register(PrivacyCatalog.DefaultChrome(s));
            reg.Register(PrivacyCatalog.Appearance(s));
        }
    }
}

