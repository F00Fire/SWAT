using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;
using SWAT.Core;

namespace SWAT.Operations
{
    public enum ToolOutcome { Clean, Repaired, Unresolved, Failed, Unclassified }

    /// <summary>
    /// Runs one fixed built-in Windows tool (sfc, dism, ipconfig) and reports its real output.
    /// Never invents progress. Result text is matched in English; other languages fall back to the exit code.
    /// </summary>
    public abstract class ToolFeature : FeatureBase
    {
        private readonly string _tool;
        private readonly string _args;
        private readonly ToolEncoding _encoding;
        private readonly List<string> _lines = new List<string>();
        private int _exit;
        private ToolOutcome _outcome = ToolOutcome.Unclassified;

        protected ToolFeature(FeatureMetadata meta, FeatureServices s, string tool, string args, ToolEncoding enc)
            : base(meta, s)
        {
            _tool = tool;
            _args = args;
            _encoding = enc;
        }

        protected abstract ToolOutcome Classify(int exitCode, IList<string> lines);
        protected abstract string CommandLine { get; }
        protected virtual string DurationNote { get { return null; } }
        protected virtual string Warning { get { return null; } }
        protected virtual string Explain(ToolOutcome o, int exit) { return null; }

        public override Task<DetectResult> DetectAsync(CancellationToken ct)
        {
            var gate = GateOs();
            if (gate != null) return Task.FromResult(gate);
            if (Services.Process == null || !Services.Process.IsAvailable(_tool))
            {
                return Task.FromResult(new DetectResult
                {
                    Availability = Availability.Unavailable,
                    Reason = "The Windows tool '" + _tool + "' was not found on this PC.",
                    CurrentState = "Not available"
                });
            }
            return Task.FromResult(new DetectResult
            {
                Availability = Availability.Available,
                CurrentState = "Not run yet in this session",
                ProposedState = "Run " + CommandLine
            });
        }

        public override Task<PreviewResult> PreviewAsync(CancellationToken ct)
        {
            var p = new PreviewResult { Summary = "Runs: " + CommandLine };
            if (DurationNote != null) p.Lines.Add(DurationNote);
            if (Warning != null) p.Lines.Add(Warning);
            p.Lines.Add("Needs administrator rights. Windows will ask for your permission once.");
            if (!Metadata.CanInterrupt) p.Lines.Add("This cannot be safely stopped once it starts.");
            return Task.FromResult(p);
        }

        public override async Task<ApplyResult> ApplyAsync(IProgress<string> progress, CancellationToken ct)
        {
            _lines.Clear();
            Action<string> onLine = l =>
            {
                lock (_lines) { _lines.Add(l); }
                if (progress != null) progress.Report(l);
            };

            // Repairs are never killed on cancel: interrupting servicing can leave it half done.
            _exit = await Services.Process.RunAsync(_tool, _args, _encoding, onLine, ct, killOnCancel: Metadata.CanInterrupt)
                .ConfigureAwait(false);

            List<string> copy;
            lock (_lines) { copy = _lines.ToList(); }
            _outcome = Classify(_exit, copy);

            var res = new ApplyResult
            {
                TechnicalDetails = "Exit code " + _exit + ". Last lines: " + string.Join(" | ", copy.Skip(Math.Max(0, copy.Count - 6)))
            };
            var text = Explain(_outcome, _exit);
            switch (_outcome)
            {
                case ToolOutcome.Clean:
                case ToolOutcome.Repaired:
                    res.Status = OperationStatus.Success;
                    res.Message = text;
                    break;
                case ToolOutcome.Unresolved:
                    res.Status = OperationStatus.Partial;
                    res.Message = text;
                    break;
                case ToolOutcome.Failed:
                    res.Status = OperationStatus.Failed;
                    res.Message = text;
                    break;
                default:
                    res.Status = _exit == 0 ? OperationStatus.Success : OperationStatus.Failed;
                    res.Message = "The tool finished with exit code " + _exit
                        + ". SWAT could not recognise the result text (it may be in another language). Read the output in the log.";
                    break;
            }
            return res;
        }

        public override Task<VerifyResult> VerifyAsync(CancellationToken ct)
        {
            // Verification here means the tool itself reported a recognised, non-error result.
            return Task.FromResult(_outcome == ToolOutcome.Failed
                ? VerifyResult.Fail("The tool reported an error (exit code " + _exit + ").")
                : VerifyResult.Ok("The tool finished (exit code " + _exit + ") and its own result was recorded."));
        }

        protected static bool Has(IEnumerable<string> lines, string phrase)
        {
            return lines.Any(l => l.IndexOf(phrase, StringComparison.OrdinalIgnoreCase) >= 0);
        }
    }

    public sealed class SfcFeature : ToolFeature
    {
        public const string FeatureId = "REPAIR.SFC";

        public SfcFeature(FeatureServices s)
            : base(new FeatureMetadata
            {
                Id = FeatureId, Category = FeatureCategory.Repairs, Kind = FeatureKind.Change,
                Name = "System File Checker (SFC)",
                Description = "Scan protected Windows files and repair damaged ones from the local cache.",
                HelpText = "Runs the built-in 'sfc /scannow'. It can take 10 to 30 minutes. It cannot be stopped safely once started. "
                         + "Repairs cannot be individually undone. Never runs automatically.",
                Risk = RiskTier.Advanced, Scope = ChangeScope.Machine, NeedsAdmin = true,
                Reversibility = Reversibility.None, CanInterrupt = false, DetectIsExpensive = false,
                SearchTerms = new[] { "sfc", "system file", "repair", "corrupt", "scannow" }
            }, s, "sfc", "/scannow", ToolEncoding.Utf16)
        { }

        protected override string CommandLine { get { return "sfc /scannow"; } }
        protected override string DurationNote { get { return "Can take 10 to 30 minutes. Keep the PC on and plugged in."; } }
        protected override string Warning { get { return "Windows may replace damaged system files. These repairs cannot be undone individually."; } }

        protected override ToolOutcome Classify(int exit, IList<string> lines)
        {
            if (Has(lines, "did not find any integrity violations")) return ToolOutcome.Clean;
            if (Has(lines, "successfully repaired")) return ToolOutcome.Repaired;
            if (Has(lines, "unable to fix")) return ToolOutcome.Unresolved;
            if (Has(lines, "could not perform the requested operation") || Has(lines, "pending system repair")) return ToolOutcome.Failed;
            return ToolOutcome.Unclassified;
        }

        protected override string Explain(ToolOutcome o, int exit)
        {
            switch (o)
            {
                case ToolOutcome.Clean: return "SFC finished and found no integrity violations.";
                case ToolOutcome.Repaired: return "SFC found damaged files and repaired them. A restart is recommended.";
                case ToolOutcome.Unresolved: return "SFC found damaged files it could not repair. Run 'Repair Windows image' (DISM), then run SFC again. Details: C:\\Windows\\Logs\\CBS\\CBS.log.";
                default: return "SFC could not run (a repair may already be pending, or it needs a restart first).";
            }
        }
    }

    public sealed class DismCheckFeature : ToolFeature
    {
        public const string FeatureId = "REPAIR.DISM_CHECK";

        public DismCheckFeature(FeatureServices s)
            : base(new FeatureMetadata
            {
                Id = FeatureId, Category = FeatureCategory.Repairs, Kind = FeatureKind.Change,
                Name = "Check Windows image health (DISM)",
                Description = "Ask Windows whether the component store has been flagged as damaged. Makes no repairs.",
                HelpText = "Runs 'DISM /Online /Cleanup-Image /CheckHealth'. This is a quick, diagnostic check.",
                Risk = RiskTier.Safe, Scope = ChangeScope.Machine, NeedsAdmin = true,
                Reversibility = Reversibility.Full, CanInterrupt = true, SkipRestorePoint = true,
                SearchTerms = new[] { "dism", "component store", "health", "windows image", "corrupt" }
            }, s, "dism", "/Online /Cleanup-Image /CheckHealth", ToolEncoding.Oem)
        { }

        protected override string CommandLine { get { return "DISM /Online /Cleanup-Image /CheckHealth"; } }
        protected override string DurationNote { get { return "Usually under a minute."; } }

        protected override ToolOutcome Classify(int exit, IList<string> lines)
        {
            if (Has(lines, "No component store corruption detected")) return ToolOutcome.Clean;
            if (Has(lines, "is repairable") || Has(lines, "is not repairable")) return ToolOutcome.Unresolved;
            if (exit != 0 || Has(lines, "Error:")) return ToolOutcome.Failed;
            return ToolOutcome.Unclassified;
        }

        protected override string Explain(ToolOutcome o, int exit)
        {
            switch (o)
            {
                case ToolOutcome.Clean: return "DISM found no component store corruption.";
                case ToolOutcome.Unresolved: return "DISM reports the component store is damaged. Use 'Repair Windows image' next.";
                default: return "DISM could not complete the check (exit code " + exit + ").";
            }
        }
    }

    public sealed class DismRestoreFeature : ToolFeature
    {
        public const string FeatureId = "REPAIR.DISM_RESTORE";

        public DismRestoreFeature(FeatureServices s)
            : base(new FeatureMetadata
            {
                Id = FeatureId, Category = FeatureCategory.Repairs, Kind = FeatureKind.Change,
                Name = "Repair Windows image (DISM RestoreHealth)",
                Description = "Repair the Windows component store. May download replacement files through Windows Update.",
                HelpText = "Runs 'DISM /Online /Cleanup-Image /RestoreHealth'. Can take a long time and use the network. "
                         + "It cannot be stopped safely once started. Repairs are not individually reversible.",
                Risk = RiskTier.Advanced, Scope = ChangeScope.Machine, NeedsAdmin = true,
                Reversibility = Reversibility.None, CanInterrupt = false,
                SearchTerms = new[] { "dism", "restorehealth", "repair", "windows image", "component store" }
            }, s, "dism", "/Online /Cleanup-Image /RestoreHealth", ToolEncoding.Oem)
        { }

        protected override string CommandLine { get { return "DISM /Online /Cleanup-Image /RestoreHealth"; } }
        protected override string DurationNote { get { return "Can take 15 to 60 minutes and may download files from Windows Update."; } }
        protected override string Warning { get { return "Needs a working internet connection if local sources are insufficient. Repairs cannot be undone individually."; } }

        protected override ToolOutcome Classify(int exit, IList<string> lines)
        {
            if (Has(lines, "restore operation completed successfully")) return ToolOutcome.Repaired;
            if (exit != 0 || Has(lines, "Error:")) return ToolOutcome.Failed;
            return ToolOutcome.Unclassified;
        }

        protected override string Explain(ToolOutcome o, int exit)
        {
            return o == ToolOutcome.Repaired
                ? "DISM reports the restore operation completed successfully."
                : "DISM could not repair the image (exit code " + exit + "). It may need a network connection or a Windows Update source.";
        }
    }

    public sealed class FlushDnsFeature : ToolFeature
    {
        public const string FeatureId = "NET.FLUSHDNS";

        public FlushDnsFeature(FeatureServices s)
            : base(new FeatureMetadata
            {
                Id = FeatureId, Category = FeatureCategory.Repairs, Kind = FeatureKind.Change,
                Name = "Flush DNS cache",
                Description = "Clear Windows' saved website address lookups. Useful after DNS or hosts-file changes.",
                HelpText = "Runs 'ipconfig /flushdns'. Windows re-looks up addresses as needed, so the first visit to a site may be a fraction slower. "
                         + "This is not an internet speed boost. The cache rebuilds by itself and cannot be restored.",
                Risk = RiskTier.Moderate, Scope = ChangeScope.Machine, NeedsAdmin = true,
                Reversibility = Reversibility.None, SkipRestorePoint = true,
                SearchTerms = new[] { "dns", "flush", "network", "ipconfig", "cache" }
            }, s, "ipconfig", "/flushdns", ToolEncoding.Oem)
        { }

        protected override string CommandLine { get { return "ipconfig /flushdns"; } }

        protected override ToolOutcome Classify(int exit, IList<string> lines)
        {
            return exit == 0 ? ToolOutcome.Clean : ToolOutcome.Failed;
        }

        protected override string Explain(ToolOutcome o, int exit)
        {
            return o == ToolOutcome.Clean ? "Windows reported the DNS resolver cache was flushed." : "Windows could not flush the DNS cache (exit code " + exit + ").";
        }
    }

    /// <summary>NET.DIAGNOSTICS - read-only network summary and user-triggered local reachability tests.</summary>
    public sealed class NetworkDiagnosticsFeature : FeatureBase
    {
        public const string FeatureId = "NET.DIAGNOSTICS";

        public NetworkDiagnosticsFeature(FeatureServices s)
            : base(new FeatureMetadata
            {
                Id = FeatureId, Category = FeatureCategory.Repairs, Kind = FeatureKind.Inspect,
                Name = "Network diagnostics",
                Description = "Show your connections and test whether your router and DNS servers answer.",
                HelpText = "Read-only. Lists adapters, addresses and DNS servers (no hardware addresses or Wi-Fi names) and sends a few small test pings "
                         + "to your own gateway and DNS servers when you click Run test. Nothing is changed.",
                Risk = RiskTier.Safe, MinBuild = 0, SupportedEditions = EditionClass.All,
                Reversibility = Reversibility.Full, UsesNetwork = true, DetectIsExpensive = true,
                SearchTerms = new[] { "network", "wifi", "ethernet", "ping", "dns", "gateway", "internet", "connection" }
            }, s)
        { }

        public override Task<DetectResult> DetectAsync(CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var r = new DetectResult { Availability = Availability.Available, SettingsUri = "ms-settings:network-status", SettingsButtonText = "Open Windows network settings" };
                var targets = new List<Tuple<string, IPAddress>>();
                int up = 0;
                foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
                {
                    ct.ThrowIfCancellationRequested();
                    if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback || nic.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                    if (nic.OperationalStatus == OperationalStatus.Up) up++;
                    var props = nic.GetIPProperties();
                    var v4 = props.UnicastAddresses.Where(a => a.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork).Select(a => a.Address.ToString()).ToList();
                    var gw = props.GatewayAddresses.Where(g => g.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)).Select(g => g.Address).ToList();
                    var dns = props.DnsAddresses.Where(d => d.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork).ToList();
                    r.Details.Add(new DetailItem(nic.Name, "Status", nic.OperationalStatus + " (" + nic.NetworkInterfaceType + ")"));
                    if (v4.Count > 0) r.Details.Add(new DetailItem(nic.Name, "IPv4 address", string.Join(", ", v4)));
                    if (gw.Count > 0) r.Details.Add(new DetailItem(nic.Name, "Gateway", string.Join(", ", gw)));
                    if (dns.Count > 0) r.Details.Add(new DetailItem(nic.Name, "DNS servers", string.Join(", ", dns)));
                    if (nic.OperationalStatus == OperationalStatus.Up)
                    {
                        foreach (var g in gw) targets.Add(Tuple.Create("Gateway " + g, g));
                        foreach (var d in dns.Take(2)) targets.Add(Tuple.Create("DNS server " + d, d));
                    }
                }

                r.CurrentState = up == 0 ? "No active network connection found" : up + " active connection(s)";
                foreach (var t in targets.GroupBy(x => x.Item2.ToString()).Select(g => g.First()).Take(6))
                {
                    ct.ThrowIfCancellationRequested();
                    r.Details.Add(new DetailItem("Reachability tests", t.Item1, PingOnce(t.Item2)));
                }
                if (targets.Count == 0) r.Details.Add(new DetailItem("Reachability tests", "Nothing to test", "No gateway or DNS server found on an active connection"));
                return r;
            }, ct);
        }

        private static string PingOnce(IPAddress ip)
        {
            try
            {
                using (var p = new Ping())
                {
                    var reply = p.Send(ip, 1500);
                    return reply.Status == IPStatus.Success
                        ? "Replied in " + reply.RoundtripTime.ToString(CultureInfo.CurrentCulture) + " ms"
                        : "No reply (" + reply.Status + "). Some devices ignore pings.";
                }
            }
            catch (Exception ex)
            {
                return "Test could not run (" + ex.GetType().Name + ")";
            }
        }
    }
}

