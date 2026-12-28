using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Management;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using SWAT.Core;

namespace SWAT.Operations
{
    /// <summary>REPAIR.ICON - asks Windows to refresh its icon cache (ie4uinit -show). No administrator rights needed.</summary>
    public sealed class IconCacheFeature : ToolFeature
    {
        public const string FeatureId = "REPAIR.ICON";
        public IconCacheFeature(FeatureServices s)
            : base(new FeatureMetadata
            {
                Id = FeatureId, Category = FeatureCategory.Repairs, Kind = FeatureKind.Change, Name = "Rebuild icons",
                Risk = RiskTier.Moderate, Scope = ChangeScope.CurrentUser, Reversibility = Reversibility.None, Restart = RestartType.Explorer, SkipRestorePoint = true
            }, s, "ie4uinit", "-show", ToolEncoding.Oem)
        { }
        protected override string CommandLine { get { return "ie4uinit -show"; } }
        protected override ToolOutcome Classify(int exit, IList<string> lines) { return exit == 0 ? ToolOutcome.Repaired : ToolOutcome.Failed; }
        protected override string Explain(ToolOutcome o, int exit)
        {
            return o == ToolOutcome.Repaired ? "Windows refreshed its icon cache. If icons still look wrong, restart File Explorer." : "Windows couldn't refresh the icon cache (code " + exit + ").";
        }
    }

    /// <summary>NET.RESET - Windows' own network reset commands (Winsock and TCP/IP). Needs a restart. Not reversible.</summary>
    public sealed class NetworkResetFeature : FeatureBase
    {
        public const string FeatureId = "NET.RESET";
        public NetworkResetFeature(FeatureServices s)
            : base(new FeatureMetadata
            {
                Id = FeatureId, Category = FeatureCategory.Repairs, Kind = FeatureKind.Change, Name = "Reset network settings",
                Risk = RiskTier.Advanced, Scope = ChangeScope.Machine, NeedsAdmin = true, Reversibility = Reversibility.None, Restart = RestartType.Windows, CanInterrupt = false
            }, s)
        { }

        public override Task<DetectResult> DetectAsync(CancellationToken ct)
        {
            var gate = GateOs();
            if (gate != null) return Task.FromResult(gate);
            return Task.FromResult(Services.Process != null && Services.Process.IsAvailable("netsh")
                ? new DetectResult { Availability = Availability.Available, CurrentState = "Ready" }
                : new DetectResult { Availability = Availability.Unavailable, Reason = "The Windows network tool wasn't found." });
        }

        public override async Task<ApplyResult> ApplyAsync(IProgress<string> progress, CancellationToken ct)
        {
            Action<string> line = l => { if (progress != null) progress.Report(l); };
            var a = await Services.Process.RunAsync("netsh", "winsock reset", ToolEncoding.Oem, line, CancellationToken.None, false).ConfigureAwait(false);
            var b = await Services.Process.RunAsync("netsh", "int ip reset", ToolEncoding.Oem, line, CancellationToken.None, false).ConfigureAwait(false);
            bool ok = a == 0 && b == 0;
            return new ApplyResult
            {
                Status = ok ? OperationStatus.Success : (a == 0 || b == 0) ? OperationStatus.Partial : OperationStatus.Failed,
                Message = ok ? "Network settings were reset. Restart Windows to finish. Wi-Fi and VPN settings may need setting up again." : "Windows couldn't reset everything (codes " + a + ", " + b + ").",
                TechnicalDetails = "winsock=" + a + " ip=" + b
            };
        }

        public override Task<VerifyResult> VerifyAsync(CancellationToken ct)
        {
            return Task.FromResult(VerifyResult.Ok("Windows accepted the reset. It takes effect after a restart."));
        }
    }

    /// <summary>START.SERVICES - read-only list of services from other companies.</summary>
    public sealed class ServicesInfoFeature : FeatureBase
    {
        public const string FeatureId = "START.SERVICES";
        public ServicesInfoFeature(FeatureServices s)
            : base(new FeatureMetadata
            {
                Id = FeatureId, Category = FeatureCategory.Startup, Kind = FeatureKind.Inspect, Name = "Background services",
                Risk = RiskTier.Safe, MinBuild = 0, SupportedEditions = EditionClass.All, Reversibility = Reversibility.Full, DetectIsExpensive = true
            }, s)
        { }

        public override Task<DetectResult> DetectAsync(CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var r = new DetectResult { Availability = Availability.Available, SettingsUri = null };
                var win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
                int n = 0;
                try
                {
                    using (var q = new ManagementObjectSearcher("SELECT DisplayName, State, StartMode, PathName FROM Win32_Service"))
                    using (var res = q.Get())
                        foreach (ManagementBaseObject o in res)
                        {
                            ct.ThrowIfCancellationRequested();
                            var path = Convert.ToString(o["PathName"]) ?? "";
                            var exe = StartupReader.ExtractExecutable(path.Trim()) ?? path;
                            if (exe.StartsWith(win, StringComparison.OrdinalIgnoreCase) || exe.Length == 0) { o.Dispose(); continue; }
                            var facts = Services.Files == null ? new FileFacts() : Services.Files.Inspect(exe);
                            if ((facts.Publisher ?? "").IndexOf("Microsoft", StringComparison.OrdinalIgnoreCase) >= 0) { o.Dispose(); continue; }
                            var state = Convert.ToString(o["State"]);
                            r.Details.Add(new DetailItem(state == "Running" ? "Running" : "Not running", Convert.ToString(o["DisplayName"]),
                                (string.IsNullOrEmpty(facts.Publisher) ? "Publisher unknown" : facts.Publisher) + "  |  Starts: " + Convert.ToString(o["StartMode"])));
                            n++;
                            o.Dispose();
                        }
                }
                catch (ManagementException) { r.Availability = Availability.Unavailable; r.Reason = "Windows didn't list its services."; }
                r.CurrentState = n + " service(s) from other companies. Read-only: change services in Windows' Services app if you need to.";
                return r;
            }, ct);
        }
    }

    /// <summary>PRIV.PERMISSIONS - read-only overview of camera, microphone and location access.</summary>
    public sealed class PermissionsInfoFeature : FeatureBase
    {
        public const string FeatureId = "PRIV.PERMISSIONS";
        private const string Store = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\";

        public PermissionsInfoFeature(FeatureServices s)
            : base(new FeatureMetadata
            {
                Id = FeatureId, Category = FeatureCategory.Privacy, Kind = FeatureKind.Inspect, Name = "App permissions",
                Risk = RiskTier.Safe, MinBuild = 0, SupportedEditions = EditionClass.All, Reversibility = Reversibility.Full
            }, s)
        { }

        public override Task<DetectResult> DetectAsync(CancellationToken ct)
        {
            var r = new DetectResult { Availability = Availability.Available, SettingsUri = "ms-settings:privacy", SettingsButtonText = "Open Privacy & security" };
            foreach (var cap in new[] { Tuple.Create("webcam", "Camera"), Tuple.Create("microphone", "Microphone"), Tuple.Create("location", "Location") })
            {
                var device = Services.Registry.ReadValue(new RegistryTarget(RegHive.LocalMachine, Store + cap.Item1, "Value"));
                var user = Services.Registry.ReadValue(new RegistryTarget(RegHive.CurrentUser, Store + cap.Item1, "Value"));
                Func<RegistryValueSnapshot, string> say = v => !v.Exists ? "Not reported" : v.Data == "Allow" ? "Allowed" : v.Data == "Deny" ? "Off" : v.Data;
                r.Details.Add(new DetailItem(cap.Item2, "Access on this device", say(device)));
                r.Details.Add(new DetailItem(cap.Item2, "Apps can use it (your account)", say(user)));
                int apps = 0;
                try { apps = Services.Registry.GetSubKeyNames(RegHive.CurrentUser, RegViewKind.Registry64, Store + cap.Item1).Count(k => k != "NonPackaged"); } catch { }
                r.Details.Add(new DetailItem(cap.Item2, "Store apps that have asked", apps.ToString()));
            }
            r.CurrentState = "Change these in Windows Settings > Privacy & security.";
            return Task.FromResult(r);
        }
    }

    /// <summary>NET.PORTCHECK - one TCP connection to a host and port the user typed. No scanning.</summary>
    public static class PortChecker
    {
        private static readonly Regex Host = new Regex(@"^(?=.{1,253}$)[A-Za-z0-9]([A-Za-z0-9\-]{0,62}[A-Za-z0-9])?(\.[A-Za-z0-9]([A-Za-z0-9\-]{0,62}[A-Za-z0-9])?)*$", RegexOptions.Compiled);

        public static bool TryParse(string input, out string host, out int port, out string error)
        {
            host = null; port = 443; error = null;
            var t = (input ?? "").Trim();
            if (t.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) { t = t.Substring(7); port = 80; }
            else if (t.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) t = t.Substring(8);
            t = t.Split('/')[0];
            var colon = t.LastIndexOf(':');
            if (colon > 0 && t.IndexOf(':') == colon)
            {
                int p;
                if (!int.TryParse(t.Substring(colon + 1), out p) || p < 1 || p > 65535) { error = "The port must be a number from 1 to 65535."; return false; }
                port = p; t = t.Substring(0, colon);
            }
            IPAddress ip;
            if (!IPAddress.TryParse(t, out ip) && !Host.IsMatch(t)) { error = "Type a website name or address, for example example.com or example.com:443."; return false; }
            host = t;
            return true;
        }

        public static async Task<string> CheckAsync(string host, int port, CancellationToken ct)
        {
            IPAddress[] addrs;
            try { addrs = await Dns.GetHostAddressesAsync(host).ConfigureAwait(false); }
            catch (SocketException) { return "Couldn't find " + host + ". Check the spelling, or your DNS settings."; }
            if (addrs.Length == 0) return "Couldn't find " + host + ".";
            using (var c = new TcpClient(addrs[0].AddressFamily))
            {
                var start = DateTime.UtcNow;
                var connect = c.ConnectAsync(addrs[0], port);
                var done = await Task.WhenAny(connect, Task.Delay(5000, ct)).ConfigureAwait(false);
                if (done != connect) return host + " (" + addrs[0] + ") didn't answer on port " + port + " within 5 seconds.";
                try { await connect.ConfigureAwait(false); }
                catch (SocketException ex) { return host + " (" + addrs[0] + ") refused port " + port + " (" + ex.SocketErrorCode + ")."; }
                return host + " (" + addrs[0] + ") answered on port " + port + " in " + (int)(DateTime.UtcNow - start).TotalMilliseconds + " ms.";
            }
        }
    }

    /// <summary>SYS.SCHEDULE - opt-in monthly reminder (a scheduled task for this user that just opens SWAT). Never cleans anything.</summary>
    public static class MaintenanceReminder
    {
        public const string TaskName = "SWAT maintenance reminder";
        public const string Argument = "--reminder";

        public static bool IsSafeExePath(string path)
        {
            return !string.IsNullOrEmpty(path) && Path.IsPathRooted(path) && path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                && ToolArgs.IsSafePsLiteral(path) && File.Exists(path);
        }

        public static async Task<string> StatusAsync(IProcessRunner p, CancellationToken ct)
        {
            var lines = await PowerShellJson.RunLinesAsync(p, "$t = Get-ScheduledTask -TaskName '" + TaskName + "' -ErrorAction SilentlyContinue; if ($t) { 'ON|' + (@($t.Actions)[0].Execute) } else { 'OFF' }", null, ct).ConfigureAwait(false);
            return lines.FirstOrDefault(l => l.StartsWith("ON|") || l == "OFF");
        }

        public static async Task<bool> TurnOnAsync(IProcessRunner p, string exePath, CancellationToken ct)
        {
            if (!IsSafeExePath(exePath)) return false;
            var script = "$a = New-ScheduledTaskAction -Execute '" + exePath + "' -Argument '" + Argument + "'; "
                + "$t = New-ScheduledTaskTrigger -Weekly -WeeksInterval 4 -DaysOfWeek Saturday -At 10am; "
                + "$s = New-ScheduledTaskSettingsSet -StartWhenAvailable -DontStopIfGoingOnBatteries; "
                + "Register-ScheduledTask -TaskName '" + TaskName + "' -Action $a -Trigger $t -Settings $s -Description 'Opens S.W.A.T. every four weeks. It does not clean or change anything by itself.' -Force | Out-Null; 'DONE'";
            var lines = await PowerShellJson.RunLinesAsync(p, script, null, ct).ConfigureAwait(false);
            return lines.Contains("DONE") && (await StatusAsync(p, ct).ConfigureAwait(false) ?? "").StartsWith("ON|");
        }

        public static async Task<bool> TurnOffAsync(IProcessRunner p, CancellationToken ct)
        {
            await PowerShellJson.RunLinesAsync(p, "Unregister-ScheduledTask -TaskName '" + TaskName + "' -Confirm:$false -ErrorAction SilentlyContinue; 'DONE'", null, ct).ConfigureAwait(false);
            return await StatusAsync(p, ct).ConfigureAwait(false) == "OFF";
        }
    }

    /// <summary>
    /// APP.BROKEN_RESTORE_MACHINE - puts back an all-users Installed Apps listing SWAT removed, from its saved values.
    /// Runs in the administrator helper. Accepts only Uninstall entries, and only when the entry doesn't exist now.
    /// </summary>
    public sealed class BrokenListingRestoreFeature : FeatureBase, IPayloadFeature
    {
        public const string FeatureId = "APP.BROKEN_RESTORE_MACHINE";
        private static readonly Regex SubKeyRule = new Regex(@"^Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\[^\\]{1,200}$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly HashSet<string> Kinds = new HashSet<string> { "String", "ExpandString", "DWord", "QWord", "MultiString", "Binary" };
        private List<RegistryValueSnapshot> _values = new List<RegistryValueSnapshot>();
        private string _problem = "Nothing to restore.";

        public BrokenListingRestoreFeature(FeatureServices s)
            : base(new FeatureMetadata
            {
                Id = FeatureId, Category = FeatureCategory.Applications, Kind = FeatureKind.Change, Name = "Put back Installed Apps listing (all users)",
                Risk = RiskTier.Moderate, Scope = ChangeScope.Machine, NeedsAdmin = true, Reversibility = Reversibility.Full, SkipRestorePoint = true
            }, s)
        { }

        public void SetPayload(string data)
        {
            _values = new List<RegistryValueSnapshot>();
            try
            {
                var list = JsonFile.Deserialize<List<RegistryValueSnapshot>>(data ?? "") ?? new List<RegistryValueSnapshot>();
                if (list.Count == 0 || list.Count > 300) { _problem = "The saved listing is empty or too large."; return; }
                foreach (var v in list)
                {
                    if (v == null || v.Hive != "LocalMachine" || !SubKeyRule.IsMatch(v.SubKey ?? "") || !v.Exists || !Kinds.Contains(v.Kind ?? "") || (v.Name ?? "").Length > 300)
                    { _problem = "The saved listing contains something SWAT won't restore."; return; }
                }
                if (list.Select(v => v.SubKey.ToLowerInvariant() + "|" + v.View).Distinct().Count() > 20) { _problem = "Too many listings at once."; return; }
                _values = list;
                _problem = null;
            }
            catch { _problem = "The saved listing couldn't be read."; }
        }

        private IEnumerable<IGrouping<string, RegistryValueSnapshot>> Keys() { return _values.GroupBy(v => v.View + "|" + v.SubKey.ToLowerInvariant()); }

        public override Task<DetectResult> DetectAsync(CancellationToken ct)
        {
            if (_problem != null) return Task.FromResult(new DetectResult { Availability = Availability.Unavailable, Reason = _problem });
            foreach (var k in Keys())
            {
                var t = k.First().ToTarget();
                var name = t.SubKey.Substring(t.SubKey.LastIndexOf('\\') + 1);
                if (Services.Registry.GetSubKeyNames(RegHive.LocalMachine, t.View, BrokenListingScanner.UninstallKey).Any(x => string.Equals(x, name, StringComparison.OrdinalIgnoreCase)))
                    return Task.FromResult(new DetectResult { Availability = Availability.AlreadyConfigured, Reason = "That listing already exists, so nothing was overwritten." });
            }
            return Task.FromResult(new DetectResult { Availability = Availability.Available });
        }

        public override IReadOnlyList<RegistryTarget> GetRegistryTargets() { return _values.Select(v => v.ToTarget()).ToList(); }

        public override Task<ApplyResult> ApplyAsync(IProgress<string> progress, CancellationToken ct)
        {
            foreach (var v in _values) Services.Registry.WriteValue(v);
            return Task.FromResult(new ApplyResult { Status = OperationStatus.Success, Message = "The listing is back in Installed apps." });
        }

        public override Task<VerifyResult> VerifyAsync(CancellationToken ct)
        {
            var bad = _values.Count(v => !Services.Registry.ReadValue(v.ToTarget()).SameValueAs(v));
            return Task.FromResult(bad == 0 ? VerifyResult.Ok("Re-checked: every saved value is back.") : VerifyResult.Fail(bad + " value(s) didn't come back."));
        }
    }

    public static class FeatureCatalogV14
    {
        public static void Register(FeatureRegistry reg, FeatureServices s)
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            foreach (var b in BrowserLocator.Find(local)) reg.Register(new BrowserCacheFeature(s, b, local));
            reg.Register(new AppUninstallFeature(s));
            reg.Register(new BloatRemoveFeature(s));
            reg.Register(new PowerPlanFeature(s, "00000000-0000-0000-0000-000000000000"));
            reg.Register(new ScheduledTaskToggleFeature(s));
            reg.Register(new IconCacheFeature(s));
            reg.Register(new NetworkResetFeature(s));
            reg.Register(new BluetoothRemoveFeature(s));
            reg.Register(new ServicesInfoFeature(s));
            reg.Register(new PermissionsInfoFeature(s));
            reg.Register(new BrokenListingRestoreFeature(s));
        }
    }
}
