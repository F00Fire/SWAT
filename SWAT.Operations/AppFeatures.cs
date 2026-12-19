using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using SWAT.Core;

namespace SWAT.Operations
{
    public sealed class InstalledApp
    {
        public string Name { get; set; }
        public string Version { get; set; }
        public string Publisher { get; set; }
        public string Source { get; set; }
    }

    /// <summary>Reads installed desktop apps from the Uninstall registry keys. Never uses Win32_Product.</summary>
    public static class InstalledAppReader
    {
        private const string Uninstall = @"Software\Microsoft\Windows\CurrentVersion\Uninstall";

        public static List<InstalledApp> Read(IRegistry reg, CancellationToken ct)
        {
            var apps = new List<InstalledApp>();
            Add(apps, reg, RegHive.LocalMachine, RegViewKind.Registry64, "Machine (64-bit)", ct);
            Add(apps, reg, RegHive.LocalMachine, RegViewKind.Registry32, "Machine (32-bit)", ct);
            Add(apps, reg, RegHive.CurrentUser, RegViewKind.Registry64, "Current user", ct);

            // The same app can be registered in several places. Keep one row per name/version/publisher.
            return apps.GroupBy(a => (a.Name + "|" + a.Version + "|" + a.Publisher).ToLowerInvariant())
                .Select(g => g.First()).OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        private static void Add(List<InstalledApp> apps, IRegistry reg, RegHive hive, RegViewKind view, string source, CancellationToken ct)
        {
            IReadOnlyList<string> keys;
            try { keys = reg.GetSubKeyNames(hive, view, Uninstall); }
            catch (Exception ex) when (ex is UnauthorizedAccessException || ex is System.Security.SecurityException) { return; }

            foreach (var k in keys)
            {
                ct.ThrowIfCancellationRequested();
                Dictionary<string, RegistryValueSnapshot> vals;
                try { vals = reg.ReadAllValues(hive, view, Uninstall + "\\" + k).ToDictionary(v => v.Name, StringComparer.OrdinalIgnoreCase); }
                catch (Exception ex) when (ex is UnauthorizedAccessException || ex is System.Security.SecurityException) { continue; }

                string name = Str(vals, "DisplayName");
                if (string.IsNullOrWhiteSpace(name)) continue;                 // not a listed app
                if (Dword(vals, "SystemComponent") == 1) continue;             // hidden from Windows' own list
                if (!string.IsNullOrEmpty(Str(vals, "ParentKeyName"))) continue; // an update of another app

                apps.Add(new InstalledApp { Name = name.Trim(), Version = Str(vals, "DisplayVersion"), Publisher = Str(vals, "Publisher"), Source = source });
            }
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

    /// <summary>APP.INVENTORY - read-only list of installed desktop apps.</summary>
    public sealed class AppInventoryFeature : FeatureBase
    {
        public const string FeatureId = "APP.INVENTORY";

        public AppInventoryFeature(FeatureServices s)
            : base(new FeatureMetadata
            {
                Id = FeatureId, Category = FeatureCategory.Applications, Kind = FeatureKind.Inspect,
                Name = "Installed apps",
                Description = "List installed desktop apps with version and publisher.",
                HelpText = "Read-only. Reads the standard Uninstall registry lists for all users and your account. Microsoft Store apps are not included in this version. "
                         + "Entries without a display name, hidden system components and updates of other apps are left out.",
                Risk = RiskTier.Safe, MinBuild = 0, SupportedEditions = EditionClass.All, Reversibility = Reversibility.Full,
                DetectIsExpensive = true,
                SearchTerms = new[] { "apps", "programs", "installed", "software", "uninstall", "version" }
            }, s)
        { }

        public override Task<DetectResult> DetectAsync(CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var apps = InstalledAppReader.Read(Services.Registry, ct);
                var r = new DetectResult { Availability = Availability.Available, ItemCount = apps.Count, SettingsUri = "ms-settings:appsfeatures", SettingsButtonText = "Open Windows Installed apps" };
                r.CurrentState = apps.Count + " installed desktop app(s)";
                foreach (var a in apps)
                    r.Details.Add(new DetailItem(a.Source, a.Name,
                        (string.IsNullOrEmpty(a.Version) ? "Version unknown" : a.Version) + "  |  " + (string.IsNullOrEmpty(a.Publisher) ? "Publisher unknown" : a.Publisher)));
                r.Details.Add(new DetailItem("Not included", "Microsoft Store apps. To remove apps, use Windows Settings (button above)."));
                return r;
            }, ct);
        }
    }

    public sealed class WingetUpgrade
    {
        public string Name { get; set; }
        public string Id { get; set; }
        public string Version { get; set; }
        public string Available { get; set; }
        public string Source { get; set; }
        public bool IdKnown { get { return !string.IsNullOrWhiteSpace(Id) && !Id.Contains("\u2026") && Id.IndexOf("...", StringComparison.Ordinal) < 0; } }
    }

    public static class WingetParser
    {
        /// <summary>
        /// Parses the table printed by 'winget upgrade'. Column positions come from the header line, so
        /// translated headers work. Returns an empty list when there is no table (nothing to upgrade).
        /// </summary>
        public static List<WingetUpgrade> ParseUpgrades(IList<string> lines)
        {
            var result = new List<WingetUpgrade>();
            int sep = -1;
            for (int i = 1; i < lines.Count; i++)
                if (Regex.IsMatch(lines[i], @"^-{8,}\s*$")) { sep = i; break; }
            if (sep < 1) return result;

            var header = lines[sep - 1];
            var starts = Regex.Matches(header, @"\S+").Cast<Match>().Select(m => m.Index).ToList();
            if (starts.Count < 4) return result;

            for (int i = sep + 1; i < lines.Count; i++)
            {
                var line = lines[i];
                if (string.IsNullOrWhiteSpace(line)) continue;
                if (Regex.IsMatch(line, @"^\d+\s")) break; // footer such as "3 upgrades available."
                if (line.Length < starts[1]) continue;

                Func<int, string> col = idx =>
                {
                    int s = starts[idx];
                    int e = idx + 1 < starts.Count ? starts[idx + 1] : line.Length;
                    if (s >= line.Length) return "";
                    return line.Substring(s, Math.Min(e, line.Length) - s).Trim();
                };
                result.Add(new WingetUpgrade
                {
                    Name = col(0), Id = col(1), Version = col(2), Available = col(3),
                    Source = starts.Count > 4 ? col(4) : ""
                });
            }
            return result;
        }
    }

    /// <summary>APP.UPDATES - read-only list of app updates that WinGet knows about.</summary>
    public sealed class WingetUpdatesFeature : FeatureBase
    {
        public const string FeatureId = "APP.UPDATES";

        public WingetUpdatesFeature(FeatureServices s)
            : base(new FeatureMetadata
            {
                Id = FeatureId, Category = FeatureCategory.Applications, Kind = FeatureKind.Inspect,
                Name = "Available app updates (WinGet)",
                Description = "Ask WinGet which installed apps have newer versions. Nothing is installed.",
                HelpText = "Read-only. Uses Windows Package Manager (App Installer), which contacts its package sources over the internet. "
                         + "Only run when you want to check. SWAT does not update anything for you in this version.",
                Risk = RiskTier.Safe, MinBuild = 0, SupportedEditions = EditionClass.All, Reversibility = Reversibility.Full,
                UsesNetwork = true, DetectIsExpensive = true,
                SearchTerms = new[] { "winget", "update", "upgrade", "outdated", "package", "version" }
            }, s)
        { }

        public override async Task<DetectResult> DetectAsync(CancellationToken ct)
        {
            if (Services.Process == null || !Services.Process.IsAvailable("winget"))
            {
                return new DetectResult
                {
                    Availability = Availability.NotInstalled,
                    Reason = "WinGet (App Installer) was not found. Install or update App Installer from the Microsoft Store.",
                    CurrentState = "WinGet not found",
                    SettingsUri = "ms-settings:appsfeatures", SettingsButtonText = "Open Windows Installed apps"
                };
            }

            var lines = new List<string>();
            int exit;
            try
            {
                exit = await Services.Process.RunAsync("winget", "upgrade --disable-interactivity", ToolEncoding.Utf8,
                    l => { lock (lines) lines.Add(l); }, ct, killOnCancel: true).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                return new DetectResult { Availability = Availability.Unavailable, Reason = "WinGet could not be started (" + ex.GetType().Name + ").", CurrentState = "WinGet unavailable" };
            }

            List<string> copy;
            lock (lines) { copy = lines.ToList(); }
            var r = new DetectResult { Availability = Availability.Available };

            if (copy.Any(l => l.IndexOf("agreement", StringComparison.OrdinalIgnoreCase) >= 0 && exit != 0))
            {
                r.Availability = Availability.Unavailable;
                r.Reason = "WinGet needs you to accept its source terms first. Open a terminal and run 'winget upgrade' once, then try again.";
                r.CurrentState = "WinGet needs your agreement to its source terms";
                return r;
            }

            var upgrades = WingetParser.ParseUpgrades(copy);
            r.ItemCount = upgrades.Count;
            if (upgrades.Count == 0)
            {
                r.CurrentState = exit == 0 ? "No updates reported by WinGet" : "WinGet returned no table (exit code " + exit + "). It may be offline.";
                if (exit != 0) r.Details.Add(new DetailItem("Output", string.Join(" | ", copy.Where(l => l.Trim().Length > 2).Take(4))));
                return r;
            }

            r.CurrentState = upgrades.Count + " update(s) available";
            foreach (var u in upgrades)
                r.Details.Add(new DetailItem(u.Source, u.Name, u.Version + "  ->  " + u.Available + (u.IdKnown ? "  |  " + u.Id : "  |  package id unknown")));
            r.Details.Add(new DetailItem("Note", "Updating from SWAT is not available in this version. Use WinGet or the app's own updater."));
            return r;
        }
    }
}

