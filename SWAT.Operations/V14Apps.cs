using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using SWAT.Core;

namespace SWAT.Operations
{
    /// <summary>Runs a SWAT-authored PowerShell script and reads the single JSON array line it prints.</summary>
    public static class PowerShellJson
    {
        public static async Task<List<T>> RunAsync<T>(IProcessRunner p, string script, CancellationToken ct, List<string> otherLines = null)
        {
            var lines = new List<string>();
            var exit = await p.RunAsync("powershell", ToolArgs.PowerShell(script), ToolEncoding.Utf8, l => { lock (lines) lines.Add(l); }, ct, true).ConfigureAwait(false);
            List<string> copy;
            lock (lines) copy = lines.ToList();
            if (otherLines != null) otherLines.AddRange(copy.Where(l => !l.StartsWith("[", StringComparison.Ordinal)));
            var json = copy.FirstOrDefault(l => l.StartsWith("[", StringComparison.Ordinal));
            if (json == null) throw new InvalidOperationException("Windows PowerShell returned no data (exit code " + exit + ").");
            return JsonFile.Deserialize<List<T>>(json) ?? new List<T>();
        }

        public static async Task<List<string>> RunLinesAsync(IProcessRunner p, string script, Action<string> onLine, CancellationToken ct)
        {
            var lines = new List<string>();
            await p.RunAsync("powershell", ToolArgs.PowerShell(script), ToolEncoding.Utf8, l => { lock (lines) lines.Add(l); if (onLine != null) onLine(l); }, ct, false).ConfigureAwait(false);
            lock (lines) return lines.ToList();
        }
    }

    // ============================================================ Store apps (Appx)

    [DataContract]
    public sealed class AppxInfo
    {
        [DataMember] public string Name { get; set; }
        [DataMember] public string FullName { get; set; }
        [DataMember] public string Publisher { get; set; }
        [DataMember] public string Version { get; set; }
        [DataMember] public bool NonRemovable { get; set; }
        [DataMember] public string SignatureKind { get; set; }
    }

    public static class Appx
    {
        public static readonly Regex FullNameRule = new Regex(@"^[A-Za-z0-9][A-Za-z0-9.\-]{0,99}_[0-9.]{1,40}_[a-z0-9]{1,10}_[A-Za-z0-9.\-]{0,60}_[a-z0-9]{13}$", RegexOptions.Compiled);

        private const string ListScript =
            "$r = @(Get-AppxPackage | Where-Object { -not $_.IsFramework -and -not $_.IsResourcePackage } | ForEach-Object { [pscustomobject]@{ Name=$_.Name; FullName=$_.PackageFullName; Publisher=$_.Publisher; Version=$_.Version.ToString(); NonRemovable=[bool]$_.NonRemovable; SignatureKind=$_.SignatureKind.ToString() } }); ConvertTo-Json -InputObject $r -Compress";

        public static Task<List<AppxInfo>> ListAsync(IProcessRunner p, CancellationToken ct) { return PowerShellJson.RunAsync<AppxInfo>(p, ListScript, ct); }

        /// <summary>Removes the given packages for the current user only. Each full name is validated before it goes into the script.</summary>
        public static Task<List<string>> RemoveAsync(IProcessRunner p, IEnumerable<string> fullNames, Action<string> onLine, CancellationToken ct)
        {
            var names = fullNames.Where(n => FullNameRule.IsMatch(n)).ToList();
            if (names.Count == 0) return Task.FromResult(new List<string>());
            var list = string.Join(",", names.Select(n => "'" + n + "'"));
            var script = "foreach ($n in @(" + list + ")) { try { Remove-AppxPackage -Package $n -ErrorAction Stop; 'OK|' + $n } catch { 'ERR|' + $n + '|' + $_.Exception.Message } }";
            return PowerShellJson.RunLinesAsync(p, script, onLine, ct);
        }
    }

    /// <summary>Conservative allow-list of preinstalled apps that are safe to remove for one user and can be reinstalled from the Store.</summary>
    public static class BloatCatalog
    {
        public static readonly Dictionary<string, string[]> Entries = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            { "Microsoft.BingNews", new[] { "News", "Headlines from Microsoft Start." } },
            { "Microsoft.BingWeather", new[] { "Weather", "Forecasts app." } },
            { "Microsoft.BingSearch", new[] { "Bing Search", "Bing search app." } },
            { "Microsoft.GetHelp", new[] { "Get Help", "Microsoft support chat app." } },
            { "Microsoft.Getstarted", new[] { "Tips", "Windows tips app." } },
            { "Microsoft.MicrosoftSolitaireCollection", new[] { "Solitaire & Casual Games", "Card games with ads." } },
            { "Microsoft.WindowsFeedbackHub", new[] { "Feedback Hub", "Send feedback to Microsoft." } },
            { "Microsoft.ZuneVideo", new[] { "Films & TV", "Older video player." } },
            { "Microsoft.MicrosoftOfficeHub", new[] { "Microsoft 365 (Office) hub", "Launcher for Office web apps." } },
            { "Microsoft.People", new[] { "People", "Contacts app." } },
            { "Microsoft.WindowsMaps", new[] { "Maps", "Offline maps app." } },
            { "Microsoft.Todos", new[] { "Microsoft To Do", "Task list app." } },
            { "Microsoft.PowerAutomateDesktop", new[] { "Power Automate", "Automation app." } },
            { "Clipchamp.Clipchamp", new[] { "Clipchamp", "Video editor." } },
            { "Microsoft.549981C3F5F10", new[] { "Cortana", "Retired voice assistant." } },
            { "Microsoft.MixedReality.Portal", new[] { "Mixed Reality Portal", "VR headset setup." } },
            { "Microsoft.SkypeApp", new[] { "Skype", "Calling app." } },
            { "Microsoft.Windows.DevHome", new[] { "Dev Home", "Developer dashboard." } },
            { "Microsoft.Copilot", new[] { "Copilot app", "The Copilot app. Windows settings for AI features are separate." } },
            { "Microsoft.OutlookForWindows", new[] { "Outlook (new)", "Mail app. Keep it if you use it." } }
        };

        private static readonly string[] ProtectedPrefixes =
        {
            "Microsoft.WindowsStore", "Microsoft.StorePurchaseApp", "Microsoft.DesktopAppInstaller", "Microsoft.MicrosoftEdge", "Microsoft.WebView",
            "Microsoft.Windows.ShellExperienceHost", "Microsoft.Windows.StartMenuExperienceHost", "Microsoft.UI.Xaml", "Microsoft.VCLibs", "Microsoft.NET",
            "Microsoft.SecHealthUI", "Microsoft.WindowsAppRuntime", "Microsoft.Services.Store", "Windows.", "MicrosoftWindows.", "Microsoft.Windows.Search"
        };

        public static bool IsProtected(string name)
        {
            return string.IsNullOrEmpty(name) || ProtectedPrefixes.Any(p => name.StartsWith(p, StringComparison.OrdinalIgnoreCase));
        }

        public static bool IsRemovable(AppxInfo a)
        {
            return a != null && Entries.ContainsKey(a.Name) && !IsProtected(a.Name) && !a.NonRemovable && Appx.FullNameRule.IsMatch(a.FullName ?? "");
        }
    }

    /// <summary>APP.BLOAT_SCAN (read-only list) and APP.BLOAT_REMOVE (current user only, ticked packages only).</summary>
    public sealed class BloatRemoveFeature : FeatureBase, IChoiceFeature
    {
        public const string ScanId = "APP.BLOAT_SCAN";
        public const string FeatureId = "APP.BLOAT_REMOVE";
        private HashSet<string> _selected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private List<AppxInfo> _confirmed = new List<AppxInfo>();
        private readonly List<string> _removed = new List<string>();

        public BloatRemoveFeature(FeatureServices s)
            : base(new FeatureMetadata
            {
                Id = FeatureId, Category = FeatureCategory.Applications, Kind = FeatureKind.Change, Name = "Remove preinstalled apps",
                Risk = RiskTier.Advanced, Scope = ChangeScope.CurrentUser, Reversibility = Reversibility.Manual, DetectIsExpensive = true
            }, s)
        { }

        public IReadOnlyCollection<string> SelectedChoices { get { return _selected; } }
        public void SetSelectedChoices(IEnumerable<string> ids)
        {
            _selected = new HashSet<string>((ids ?? new string[0]).Where(i => i != null && Appx.FullNameRule.IsMatch(i)), StringComparer.OrdinalIgnoreCase);
        }

        public override async Task<DetectResult> DetectAsync(CancellationToken ct)
        {
            var r = new DetectResult();
            if (Services.Process == null || !Services.Process.IsAvailable("powershell"))
            {
                r.Availability = Availability.Unavailable; r.Reason = "Windows PowerShell isn't available on this PC.";
                return r;
            }
            var all = await Appx.ListAsync(Services.Process, ct).ConfigureAwait(false);
            var removable = all.Where(BloatCatalog.IsRemovable).OrderBy(a => BloatCatalog.Entries[a.Name][0]).ToList();
            foreach (var a in removable)
                r.Choices.Add(new ChoiceItem { Id = a.FullName, Label = BloatCatalog.Entries[a.Name][0], Detail = BloatCatalog.Entries[a.Name][1] });
            _confirmed = removable.Where(a => _selected.Contains(a.FullName)).ToList();
            r.Availability = _selected.Count > 0 && _confirmed.Count == 0 ? Availability.AlreadyConfigured : Availability.Available;
            r.Reason = r.Availability == Availability.AlreadyConfigured ? "Those apps are already gone." : null;
            r.CurrentState = removable.Count + " optional preinstalled app(s) found";
            return r;
        }

        public override async Task<ApplyResult> ApplyAsync(IProgress<string> progress, CancellationToken ct)
        {
            _removed.Clear();
            var res = new ApplyResult();
            var lines = await Appx.RemoveAsync(Services.Process, _confirmed.Select(a => a.FullName), l => { if (progress != null) progress.Report(l); }, ct).ConfigureAwait(false);
            foreach (var a in _confirmed)
            {
                var line = lines.FirstOrDefault(l => l.EndsWith("|" + a.FullName, StringComparison.OrdinalIgnoreCase) || l.Contains("|" + a.FullName + "|"));
                if (line != null && line.StartsWith("OK|", StringComparison.Ordinal)) _removed.Add(a.FullName);
                else res.Skipped.Add(new SkippedItem(BloatCatalog.Entries[a.Name][0], line == null ? "No result from Windows" : line.Split('|').Last()));
            }
            res.Status = res.Skipped.Count == 0 ? OperationStatus.Success : _removed.Count > 0 ? OperationStatus.Partial : OperationStatus.Failed;
            res.Message = "Removed " + _removed.Count + " app(s) for your account. You can reinstall any of them from the Microsoft Store."
                + (res.Skipped.Count > 0 ? " " + res.Skipped.Count + " couldn't be removed." : "");
            return res;
        }

        public override async Task<VerifyResult> VerifyAsync(CancellationToken ct)
        {
            var now = await Appx.ListAsync(Services.Process, ct).ConfigureAwait(false);
            var still = _removed.Count(n => now.Any(a => string.Equals(a.FullName, n, StringComparison.OrdinalIgnoreCase)));
            return still == 0 ? VerifyResult.Ok("Re-checked with Windows: the removed apps are gone.") : VerifyResult.Fail(still + " app(s) are still installed.");
        }
    }

    // ============================================================ APP.UNINSTALL

    public sealed class UninstallEntry
    {
        public string ChoiceId { get; set; }
        public RegHive Hive { get; set; }
        public RegViewKind View { get; set; }
        public string KeyName { get; set; }
        public string Name { get; set; }
        public string Publisher { get; set; }
        public string Version { get; set; }
        public string UninstallString { get; set; }
    }

    public static class UninstallCommand
    {
        private static readonly Regex ProductCode = new Regex(@"\{[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}\}", RegexOptions.Compiled);

        /// <summary>Turns a registered uninstall command into an executable and its arguments, or explains why SWAT won't run it.</summary>
        public static bool TryParse(string command, Func<string, bool> fileExists, out string exe, out string args, out string error)
        {
            exe = args = error = null;
            if (string.IsNullOrWhiteSpace(command)) { error = "It has no uninstaller registered."; return false; }
            var c = Environment.ExpandEnvironmentVariables(command.Trim());
            if (c.IndexOf("msiexec", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                var m = ProductCode.Match(c);
                if (!m.Success) { error = "Its Windows Installer command isn't recognised."; return false; }
                exe = Path.Combine(Environment.SystemDirectory, "msiexec.exe");
                args = "/x " + m.Value;
                return true;
            }
            var path = StartupReader.ExtractExecutable(c);
            if (path == null || !Path.IsPathRooted(path) || !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            { error = "Its uninstaller isn't a program SWAT can start safely. Use Windows Installed apps instead."; return false; }
            var name = Path.GetFileName(path).ToLowerInvariant();
            if (name == "rundll32.exe" || name == "cmd.exe" || name == "powershell.exe" || name == "wscript.exe" || name == "cscript.exe" || name == "mshta.exe")
            { error = "It uses a script or system tool to uninstall, which SWAT doesn't run. Use Windows Installed apps instead."; return false; }
            if (!fileExists(path)) { error = "Its uninstaller is missing. If the app is gone, remove the broken listing in Clean & Fix."; return false; }
            exe = path;
            int idx = c.IndexOf(Path.GetFileName(path), StringComparison.OrdinalIgnoreCase);
            var rest = idx >= 0 ? c.Substring(idx + Path.GetFileName(path).Length) : "";
            args = rest.TrimStart('"').Trim();
            return true;
        }
    }

    /// <summary>
    /// APP.UNINSTALL - starts each selected app's own registered uninstaller (Windows' normal route), one at a time,
    /// then checks that the app really disappeared. SWAT does not elevate it; the uninstaller asks Windows itself.
    /// </summary>
    public sealed class AppUninstallFeature : FeatureBase, IChoiceFeature
    {
        public const string FeatureId = "APP.UNINSTALL";
        private readonly Func<string, string, CancellationToken, int?> _run;
        private readonly Func<string, bool> _fileExists;
        private readonly TimeSpan _settle;
        private HashSet<string> _selected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private List<UninstallEntry> _confirmed = new List<UninstallEntry>();
        private readonly List<UninstallEntry> _gone = new List<UninstallEntry>();

        public AppUninstallFeature(FeatureServices s, Func<string, string, CancellationToken, int?> run = null, Func<string, bool> fileExists = null, TimeSpan? settle = null)
            : base(new FeatureMetadata
            {
                Id = FeatureId, Category = FeatureCategory.Applications, Kind = FeatureKind.Change, Name = "Uninstall apps",
                Risk = RiskTier.Advanced, Scope = ChangeScope.Machine, Reversibility = Reversibility.None, SkipRestorePoint = true, DetectIsExpensive = true
            }, s)
        {
            _run = run ?? RunUninstaller;
            _fileExists = fileExists ?? File.Exists;
            _settle = settle ?? TimeSpan.FromSeconds(90);
        }

        private static int? RunUninstaller(string exe, string args, CancellationToken ct)
        {
            using (var p = Process.Start(new ProcessStartInfo(exe, args ?? "") { UseShellExecute = true }))
            {
                if (p == null) return null;
                p.WaitForExit();
                return p.ExitCode;
            }
        }

        public IReadOnlyCollection<string> SelectedChoices { get { return _selected; } }
        public void SetSelectedChoices(IEnumerable<string> ids)
        {
            _selected = new HashSet<string>((ids ?? new string[0]).Where(i => i != null && i.Length <= 300 && !i.Any(char.IsControl)), StringComparer.OrdinalIgnoreCase);
        }

        public static List<UninstallEntry> ReadEntries(IRegistry reg, CancellationToken ct)
        {
            var list = new List<UninstallEntry>();
            foreach (var hv in new[] { Tuple.Create(RegHive.LocalMachine, RegViewKind.Registry64), Tuple.Create(RegHive.LocalMachine, RegViewKind.Registry32), Tuple.Create(RegHive.CurrentUser, RegViewKind.Registry64) })
            {
                IReadOnlyList<string> keys;
                try { keys = reg.GetSubKeyNames(hv.Item1, hv.Item2, BrokenListingScanner.UninstallKey); } catch { continue; }
                foreach (var k in keys)
                {
                    ct.ThrowIfCancellationRequested();
                    Dictionary<string, RegistryValueSnapshot> v;
                    try { v = reg.ReadAllValues(hv.Item1, hv.Item2, BrokenListingScanner.UninstallKey + "\\" + k).ToDictionary(x => x.Name, StringComparer.OrdinalIgnoreCase); } catch { continue; }
                    Func<string, string> str = n => { RegistryValueSnapshot s; return v.TryGetValue(n, out s) && (s.Kind == "String" || s.Kind == "ExpandString") ? s.Data : null; };
                    Func<string, int?> dw = n => { RegistryValueSnapshot s; return v.TryGetValue(n, out s) ? s.AsInt() : null; };
                    var name = str("DisplayName");
                    if (string.IsNullOrWhiteSpace(name) || dw("SystemComponent") == 1 || dw("NoRemove") == 1 || !string.IsNullOrEmpty(str("ParentKeyName"))) continue;
                    list.Add(new UninstallEntry
                    {
                        ChoiceId = BrokenListingScanner.ChoiceIdFor(hv.Item1, hv.Item2, k), Hive = hv.Item1, View = hv.Item2, KeyName = k,
                        Name = name.Trim(), Publisher = str("Publisher"), Version = str("DisplayVersion"), UninstallString = str("UninstallString")
                    });
                }
            }
            return list.GroupBy(e => (e.Name + "|" + e.Version).ToLowerInvariant()).Select(g => g.First())
                .OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        private bool StillListed(UninstallEntry e)
        {
            try { return Services.Registry.GetSubKeyNames(e.Hive, e.View, BrokenListingScanner.UninstallKey).Any(k => string.Equals(k, e.KeyName, StringComparison.OrdinalIgnoreCase)); }
            catch { return true; }
        }

        public override Task<DetectResult> DetectAsync(CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var entries = ReadEntries(Services.Registry, ct);
                var r = new DetectResult { Availability = Availability.Available };
                foreach (var e in entries)
                {
                    string exe, args, err;
                    var ok = UninstallCommand.TryParse(e.UninstallString, _fileExists, out exe, out args, out err);
                    r.Choices.Add(new ChoiceItem
                    {
                        Id = e.ChoiceId, Label = e.Name,
                        Detail = ok ? string.Join("  |  ", new[] { e.Publisher, e.Version }.Where(x => !string.IsNullOrEmpty(x))) : "Can't uninstall from SWAT: " + err
                    });
                }
                _confirmed = entries.Where(e => _selected.Contains(e.ChoiceId)).ToList();
                if (_selected.Count > 0 && _confirmed.Count == 0) { r.Availability = Availability.AlreadyConfigured; r.Reason = "Those apps are no longer installed."; }
                r.CurrentState = entries.Count + " app(s) installed";
                return r;
            }, ct);
        }

        public override Task<ApplyResult> ApplyAsync(IProgress<string> progress, CancellationToken ct)
        {
            return Task.Run(() =>
            {
                _gone.Clear();
                var res = new ApplyResult();
                foreach (var e in _confirmed)
                {
                    if (ct.IsCancellationRequested) { res.Skipped.Add(new SkippedItem(e.Name, "Cancelled before it started")); continue; }
                    string exe, args, err;
                    if (!UninstallCommand.TryParse(e.UninstallString, _fileExists, out exe, out args, out err)) { res.Skipped.Add(new SkippedItem(e.Name, err)); continue; }
                    if (progress != null) progress.Report("Opening the uninstaller for " + e.Name + ". Follow its steps.");
                    try { _run(exe, args, ct); }
                    catch (System.ComponentModel.Win32Exception) { res.Skipped.Add(new SkippedItem(e.Name, "The uninstaller didn't start or permission was declined.")); continue; }
                    // Many uninstallers hand over to a copy of themselves and exit early, so wait for the listing to disappear.
                    var until = DateTime.UtcNow + _settle;
                    while (StillListed(e) && DateTime.UtcNow < until && !ct.IsCancellationRequested) Thread.Sleep(1000);
                    if (StillListed(e)) res.Skipped.Add(new SkippedItem(e.Name, "Still installed. The uninstaller may have been cancelled or need a restart."));
                    else _gone.Add(e);
                }
                res.Status = _gone.Count == _confirmed.Count && res.Skipped.Count == 0 ? OperationStatus.Success : _gone.Count > 0 ? OperationStatus.Partial : OperationStatus.Failed;
                res.Message = "Uninstalled " + _gone.Count + " of " + _confirmed.Count + " app(s)."
                    + (res.Skipped.Count > 0 ? " " + string.Join("; ", res.Skipped.Select(x => x.Target + ": " + x.Reason)) : "");
                return res;
            }, ct);
        }

        public override Task<VerifyResult> VerifyAsync(CancellationToken ct)
        {
            var back = _gone.Where(StillListed).ToList();
            return Task.FromResult(back.Count == 0 ? VerifyResult.Ok("Re-checked: the uninstalled apps are no longer listed.") : VerifyResult.Fail(back.Count + " app(s) are listed again."));
        }
    }
}
