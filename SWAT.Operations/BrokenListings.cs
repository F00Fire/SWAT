using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SWAT.Core;

namespace SWAT.Operations
{
    public enum ListingVerdict { LikelyBroken, NeedsReview, NotSafe }

    public sealed class ListingCandidate
    {
        public string ChoiceId { get; set; }
        public RegHive Hive { get; set; }
        public RegViewKind View { get; set; }
        public string KeyName { get; set; }
        public string SubKey { get { return BrokenListingScanner.UninstallKey + "\\" + KeyName; } }
        public string Name { get; set; }
        public string Publisher { get; set; }
        public ListingVerdict Verdict { get; set; }
        public List<string> Reasons { get; } = new List<string>();
        public bool IsMachine { get { return Hive == RegHive.LocalMachine; } }
    }

    /// <summary>
    /// APP.BROKEN_SCAN logic. Reads Uninstall registrations only and looks for several independent pieces of evidence
    /// that a listing is stale. One missing path is never enough. Never runs an uninstaller, never uses Win32_Product.
    /// </summary>
    public sealed class BrokenListingScanner
    {
        public const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall";

        private static readonly string[] ProtectedWords =
        {
            "windows", "driver", "microsoft edge", "webview2", "visual c++", ".net", "defender", "antivirus", "anti-virus",
            "security", "endpoint", "intune", "configuration manager", "firmware", "chipset", "bios", "management engine", "update for"
        };

        private readonly IRegistry _reg;
        private readonly Func<string, bool> _fileExists;
        private readonly Func<string, bool> _dirExists;

        public BrokenListingScanner(IRegistry reg, Func<string, bool> fileExists = null, Func<string, bool> dirExists = null)
        {
            _reg = reg;
            _fileExists = fileExists ?? File.Exists;
            _dirExists = dirExists ?? Directory.Exists;
        }

        public static string ChoiceIdFor(RegHive hive, RegViewKind view, string keyName)
        {
            return (hive == RegHive.CurrentUser ? "U" : "M") + (view == RegViewKind.Registry64 ? "64" : "32") + "|" + keyName;
        }

        public List<ListingCandidate> Scan(CancellationToken ct)
        {
            var list = new List<ListingCandidate>();
            ScanHive(list, RegHive.LocalMachine, RegViewKind.Registry64, ct);
            ScanHive(list, RegHive.LocalMachine, RegViewKind.Registry32, ct);
            ScanHive(list, RegHive.CurrentUser, RegViewKind.Registry64, ct);
            return list;
        }

        private void ScanHive(List<ListingCandidate> list, RegHive hive, RegViewKind view, CancellationToken ct)
        {
            IReadOnlyList<string> keys;
            try { keys = _reg.GetSubKeyNames(hive, view, UninstallKey); }
            catch (Exception ex) when (ex is UnauthorizedAccessException || ex is System.Security.SecurityException) { return; }

            foreach (var k in keys)
            {
                ct.ThrowIfCancellationRequested();
                var c = Inspect(hive, view, k);
                if (c != null) list.Add(c);
            }
        }

        private ListingCandidate Inspect(RegHive hive, RegViewKind view, string keyName)
        {
            if (string.IsNullOrEmpty(keyName) || keyName.IndexOf('\\') >= 0) return null;
            var sub = UninstallKey + "\\" + keyName;
            Dictionary<string, RegistryValueSnapshot> v;
            try { v = _reg.ReadAllValues(hive, view, sub).ToDictionary(x => x.Name, StringComparer.OrdinalIgnoreCase); }
            catch (Exception ex) when (ex is UnauthorizedAccessException || ex is System.Security.SecurityException) { return null; }

            var name = Str(v, "DisplayName");
            if (string.IsNullOrWhiteSpace(name)) return null;                   // not shown in Installed apps
            if (Dword(v, "SystemComponent") == 1) return null;                  // hidden Windows component
            if (!string.IsNullOrEmpty(Str(v, "ParentKeyName"))) return null;    // an update of another product
            var release = Str(v, "ReleaseType") ?? "";
            if (release.IndexOf("update", StringComparison.OrdinalIgnoreCase) >= 0 || release.IndexOf("hotfix", StringComparison.OrdinalIgnoreCase) >= 0) return null;

            var c = new ListingCandidate
            {
                ChoiceId = ChoiceIdFor(hive, view, keyName), Hive = hive, View = view, KeyName = keyName,
                Name = name.Trim(), Publisher = Str(v, "Publisher")
            };

            // ---- Evidence ---------------------------------------------------------------------------------------
            bool uninstallerMissing = false;
            int evidence = 0;
            var uninstall = Str(v, "UninstallString");
            bool msi = Dword(v, "WindowsInstaller") == 1
                || (uninstall != null && uninstall.IndexOf("msiexec", StringComparison.OrdinalIgnoreCase) >= 0);

            var unExe = Executable(uninstall);
            if (unExe != null)
            {
                var state = PathState(unExe, false);
                if (state == "missing") { uninstallerMissing = true; evidence++; c.Reasons.Add("Its uninstaller is missing."); }
                else if (state == "offline") c.Reasons.Add("Its uninstaller is on a drive that isn't connected.");
            }

            var loc = Str(v, "InstallLocation");
            if (!string.IsNullOrWhiteSpace(loc))
            {
                var state = PathState(Environment.ExpandEnvironmentVariables(loc.Trim().Trim('"')), true);
                if (state == "missing") { evidence++; c.Reasons.Add("Its install folder is missing."); }
                else if (state == "offline") c.Reasons.Add("Its install folder is on a drive that isn't connected.");
            }

            var icon = Str(v, "DisplayIcon");
            if (!string.IsNullOrWhiteSpace(icon))
            {
                var iconPath = Environment.ExpandEnvironmentVariables(icon.Split(',')[0].Trim().Trim('"'));
                if (PathState(iconPath, false) == "missing") { evidence++; c.Reasons.Add("Its icon file is missing."); }
            }

            if (evidence == 0) return null; // nothing suspicious

            // ---- Protection: never offered for removal ---------------------------------------------------------
            var text = (name + " " + (c.Publisher ?? "")).ToLowerInvariant();
            if (msi)
            {
                c.Verdict = ListingVerdict.NotSafe;
                c.Reasons.Add("It is managed by Windows Installer. Use Windows' own repair or uninstall instead.");
            }
            else if (Dword(v, "NoRemove") == 1 || ProtectedWords.Any(text.Contains))
            {
                c.Verdict = ListingVerdict.NotSafe;
                c.Reasons.Add("It looks like a Windows, driver, security or management component.");
            }
            else if (v.Values.Any(x => x.Kind == "Unsupported") || SafeSubKeys(hive, view, sub).Count > 0)
            {
                c.Verdict = ListingVerdict.NeedsReview;
                c.Reasons.Add("Its registration has extra parts SWAT can't back up exactly.");
            }
            else if (uninstallerMissing && evidence >= 2)
            {
                c.Verdict = ListingVerdict.LikelyBroken;
            }
            else
            {
                c.Verdict = ListingVerdict.NeedsReview;
                c.Reasons.Add("There isn't enough evidence to be sure it's broken.");
            }
            return c;
        }

        private IReadOnlyList<string> SafeSubKeys(RegHive hive, RegViewKind view, string sub)
        {
            try { return _reg.GetSubKeyNames(hive, view, sub); } catch { return new[] { "?" }; }
        }

        /// <summary>"missing", "present", "offline" (drive not available) or "unknown" (not a usable absolute path).</summary>
        private string PathState(string path, bool isDir)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(path) || path.StartsWith(@"\\", StringComparison.Ordinal) || !Path.IsPathRooted(path)) return "unknown";
                if (path.IndexOf('%') >= 0) return "unknown";
                var root = Path.GetPathRoot(path);
                if (string.IsNullOrEmpty(root) || !_dirExists(root)) return "offline";
                return (isDir ? _dirExists(path) : _fileExists(path)) ? "present" : "missing";
            }
            catch { return "unknown"; }
        }

        private static string Executable(string command)
        {
            if (string.IsNullOrWhiteSpace(command)) return null;
            var exe = StartupReader.ExtractExecutable(command);
            if (exe == null) return null;
            var file = Path.GetFileName(exe).ToLowerInvariant();
            if (file == "msiexec.exe" || file == "msiexec" || file == "rundll32.exe") return null;
            return exe;
        }

        private static string Str(Dictionary<string, RegistryValueSnapshot> v, string n)
        {
            RegistryValueSnapshot s;
            return v.TryGetValue(n, out s) && (s.Kind == "String" || s.Kind == "ExpandString") ? s.Data : null;
        }

        private static int? Dword(Dictionary<string, RegistryValueSnapshot> v, string n)
        {
            RegistryValueSnapshot s;
            return v.TryGetValue(n, out s) ? s.AsInt() : null;
        }
    }

    /// <summary>APP.BROKEN_SCAN - read-only. Choices are the likely-broken listings; details explain the rest.</summary>
    public sealed class BrokenListingScanFeature : FeatureBase
    {
        public const string FeatureId = "APP.BROKEN_SCAN";
        private readonly Func<BrokenListingScanner> _scanner;

        public BrokenListingScanFeature(FeatureServices s, Func<BrokenListingScanner> scanner = null)
            : base(new FeatureMetadata
            {
                Id = FeatureId, Category = FeatureCategory.Applications, Kind = FeatureKind.Inspect,
                Name = "Find broken Installed Apps entries",
                Description = "Look for apps listed in Windows Settings that no longer seem to be installed.",
                HelpText = "Read-only. Each entry needs at least two independent signs (for example a missing uninstaller and a missing install folder) "
                         + "before it counts as likely broken.",
                Risk = RiskTier.Safe, MinBuild = 0, SupportedEditions = EditionClass.All, Reversibility = Reversibility.Full,
                DetectIsExpensive = true
            }, s)
        {
            _scanner = scanner ?? (() => new BrokenListingScanner(s.Registry));
        }

        public List<ListingCandidate> LastScan { get; private set; } = new List<ListingCandidate>();

        public override Task<DetectResult> DetectAsync(CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var all = _scanner().Scan(ct);
                LastScan = all;
                var r = new DetectResult { Availability = Availability.Available };
                foreach (var c in all.Where(x => x.Verdict == ListingVerdict.LikelyBroken))
                    r.Choices.Add(new ChoiceItem { Id = c.ChoiceId, Label = c.Name, Detail = string.Join(" ", c.Reasons) });
                foreach (var c in all.Where(x => x.Verdict != ListingVerdict.LikelyBroken))
                    r.Details.Add(new DetailItem(c.Verdict == ListingVerdict.NeedsReview ? "Needs review" : "Not safe to remove", c.Name, string.Join(" ", c.Reasons)));
                r.ItemCount = r.Choices.Count;
                r.CurrentState = r.Choices.Count == 0 ? "No broken entries found" : r.Choices.Count + " likely broken entr" + (r.Choices.Count == 1 ? "y" : "ies");
                return r;
            }, ct);
        }
    }

    /// <summary>
    /// APP.BROKEN_REMOVE - removes only the selected stale listing (its Uninstall registry entry). Never touches
    /// program files, app data, MSI registrations, packages or services. Each value is saved exactly for Undo.
    /// The elevated helper re-scans and acts only on entries it independently confirms as likely broken.
    /// </summary>
    public sealed class BrokenListingRemoveFeature : FeatureBase, IChoiceFeature
    {
        public const string UserId = "APP.BROKEN_REMOVE";
        public const string MachineId = "APP.BROKEN_REMOVE_MACHINE";

        private readonly bool _machine;
        private readonly Func<BrokenListingScanner> _scanner;
        private HashSet<string> _selected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private List<ListingCandidate> _confirmed = new List<ListingCandidate>();
        private List<RegistryTarget> _targets = new List<RegistryTarget>();

        public BrokenListingRemoveFeature(FeatureServices s, bool machine, Func<BrokenListingScanner> scanner = null)
            : base(new FeatureMetadata
            {
                Id = machine ? MachineId : UserId, Category = FeatureCategory.Applications, Kind = FeatureKind.Change,
                Name = machine ? "Remove broken Installed Apps entries (all users)" : "Remove broken Installed Apps entries",
                Description = "Removes the listing only. It does not uninstall software.",
                HelpText = "Deletes only the selected Uninstall registration so the entry disappears from Installed apps. Files, folders, app data, "
                         + "Windows Installer records and packages are not touched. SWAT saves the exact entry so you can undo it.",
                Risk = RiskTier.Advanced, Scope = machine ? ChangeScope.Machine : ChangeScope.CurrentUser,
                NeedsAdmin = machine, Reversibility = Reversibility.Full, SkipRestorePoint = true
            }, s)
        {
            _machine = machine;
            _scanner = scanner ?? (() => new BrokenListingScanner(s.Registry));
        }

        public override bool SupportsRevert { get { return true; } }
        public IReadOnlyCollection<string> SelectedChoices { get { return _selected; } }

        public void SetSelectedChoices(IEnumerable<string> ids)
        {
            _selected = new HashSet<string>((ids ?? new string[0]).Where(i => i != null && i.Length <= 300 && !i.Any(char.IsControl)), StringComparer.OrdinalIgnoreCase);
        }

        public override Task<DetectResult> DetectAsync(CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var wantHive = _machine ? RegHive.LocalMachine : RegHive.CurrentUser;
                _confirmed = _scanner().Scan(ct)
                    .Where(c => c.Hive == wantHive && c.Verdict == ListingVerdict.LikelyBroken && _selected.Contains(c.ChoiceId)).ToList();
                _targets = new List<RegistryTarget>();
                foreach (var c in _confirmed)
                    foreach (var v in Services.Registry.ReadAllValues(c.Hive, c.View, c.SubKey))
                        _targets.Add(new RegistryTarget(c.Hive, c.SubKey, v.Name, c.View));

                var r = new DetectResult();
                if (_confirmed.Count == 0)
                {
                    r.Availability = Availability.AlreadyConfigured;
                    r.Reason = "None of the selected entries are still confirmed as broken, so nothing was removed.";
                }
                else r.Availability = Availability.Available;
                r.CurrentState = _confirmed.Count + " listing(s) to remove";
                return r;
            }, ct);
        }

        public override IReadOnlyList<RegistryTarget> GetRegistryTargets() { return _targets; }

        public override Task<ApplyResult> ApplyAsync(IProgress<string> progress, CancellationToken ct)
        {
            var res = new ApplyResult();
            int removed = 0;
            foreach (var c in _confirmed)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    foreach (var t in _targets.Where(t => t.Hive == c.Hive && t.View == c.View && t.SubKey == c.SubKey))
                        Services.Registry.DeleteValue(t);
                    if (Services.Registry.DeleteKeyIfEmpty(c.Hive, c.View, c.SubKey)) removed++;
                    else res.Skipped.Add(new SkippedItem(c.Name, "The entry changed while SWAT was working, so it was left alone."));
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException || ex is System.Security.SecurityException)
                {
                    res.Skipped.Add(new SkippedItem(c.Name, "Windows denied access."));
                }
            }
            res.Status = res.Skipped.Count == 0 ? OperationStatus.Success : removed > 0 ? OperationStatus.Partial : OperationStatus.Failed;
            res.Message = "Removed " + removed + " broken listing(s). No programs or files were changed."
                + (res.Skipped.Count > 0 ? " " + res.Skipped.Count + " couldn't be removed." : "")
                + (removed > 0 ? " If Windows Settings is open, close and reopen it to refresh the list." : "");
            return Task.FromResult(res);
        }

        public override Task<VerifyResult> VerifyAsync(CancellationToken ct)
        {
            var still = _confirmed.Where(c => Services.Registry.GetSubKeyNames(c.Hive, c.View, BrokenListingScanner.UninstallKey)
                .Any(k => string.Equals(k, c.KeyName, StringComparison.OrdinalIgnoreCase))).ToList();
            return Task.FromResult(still.Count == 0
                ? VerifyResult.Ok("Re-checked: the removed listings are gone from Installed apps.")
                : VerifyResult.Fail(still.Count + " listing(s) are still registered."));
        }

        public override RevertPreview PreviewRevert(OperationRecord original) { return RegistryRevert.Preview(Services.Registry, original); }

        public override Task<RevertResult> RevertAsync(OperationRecord original, bool force, CancellationToken ct)
        {
            return Task.FromResult(RegistryRevert.Restore(Services.Registry, original, force));
        }
    }
}
