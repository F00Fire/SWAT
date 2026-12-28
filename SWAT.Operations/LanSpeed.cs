using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace SWAT.Operations
{
    /// <summary>A problem during a LAN speed test, worded for the person using the app.</summary>
    public sealed class LanSpeedException : Exception
    {
        public LanSpeedException(string message) : base(message) { }
    }

    public sealed class LanSpeedResult
    {
        public double LatencyAvgMs { get; set; }
        public double LatencyMinMs { get; set; }
        /// <summary>Data sent by the PC that ran the test, measured by the PC that waited.</summary>
        public long ToServerBytes { get; set; }
        public long ToServerMs { get; set; }
        /// <summary>Data sent by the waiting PC, measured by the PC that ran the test.</summary>
        public long FromServerBytes { get; set; }
        public long FromServerMs { get; set; }
        public string RemoteAddress { get; set; }
        /// <summary>Network adapter speed reported by Windows on each PC (0 = unknown), and whether it is Wi-Fi.</summary>
        public long ClientLinkBps { get; set; }
        public bool ClientWireless { get; set; }
        public long ServerLinkBps { get; set; }
        public bool ServerWireless { get; set; }

        public static double Mbps(long bytes, long ms) { return ms <= 0 ? 0 : bytes * 8.0 / (ms / 1000.0) / 1e6; }
        public double ToServerMbps { get { return Mbps(ToServerBytes, ToServerMs); } }
        public double FromServerMbps { get { return Mbps(FromServerBytes, FromServerMs); } }
    }

    public enum LanOutcome { Completed, TimedOut, Stopped, TooManyWrongCodes, Failed }

    public sealed class LanServerRun
    {
        public LanOutcome Outcome { get; set; }
        public LanSpeedResult Result { get; set; }
        public string Message { get; set; }
    }

    /// <summary>
    /// The wire format. It carries only random test data: no files, no commands. Both sides prove they know the pairing
    /// code (HMAC challenge, the code itself is never sent), and the test data is not encrypted.
    /// </summary>
    public static class LanProtocol
    {
        public const int DefaultPort = 47615;
        public const int ChunkSize = 64 * 1024;
        public const int MaxChunk = 1 << 20;
        public const int MinTestMs = 100;
        public const int MaxTestMs = 15000;
        public const int PingCount = 10;

        private static readonly byte[] Magic = Encoding.ASCII.GetBytes("SWATLAN1");
        private static readonly Regex CodeRule = new Regex(@"^(?:(?<ip>\d{1,3}(?:\.\d{1,3}){3})(?::(?<port>\d{1,5}))?[\s\-]+)?(?<pin>\d{4})$", RegexOptions.Compiled);

        public static byte[] MagicBytes { get { return (byte[])Magic.Clone(); } }

        /// <summary>Four random digits, unbiased. Easy to say out loud; it pairs two PCs, it is not a secret.</summary>
        public static string NewPin()
        {
            var b = new byte[4];
            using (var r = RandomNumberGenerator.Create())
            {
                uint v;
                do { r.GetBytes(b); v = BitConverter.ToUInt32(b, 0); } while (v >= 4294960000u);
                return (v % 10000u).ToString("D4");
            }
        }

        public static byte[] RandomBytes(int n)
        {
            var b = new byte[n];
            using (var r = RandomNumberGenerator.Create()) r.GetBytes(b);
            return b;
        }

        /// <summary>Private (10.x, 172.16-31.x, 192.168.x) and link-local addresses only. The test never goes onto the internet.</summary>
        public static bool IsLanAddress(IPAddress a)
        {
            if (a == null) return false;
            if (a.AddressFamily == AddressFamily.InterNetworkV6 && a.IsIPv4MappedToIPv6) a = a.MapToIPv4();
            if (a.AddressFamily != AddressFamily.InterNetwork) return false;
            var b = a.GetAddressBytes();
            return b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254);
        }

        public static string MakeCode(IPAddress ip, int port, string pin)
        {
            return port == DefaultPort ? ip + "-" + pin : ip + ":" + port + "-" + pin;
        }

        public const int DiscoveryTimeoutMs = 4000;

        public static bool TryParseCode(string text, out IPAddress ip, out int port, out string pin, out string error)
        {
            ip = null; port = DefaultPort; pin = null; error = null;
            var m = CodeRule.Match((text ?? "").Trim());
            if (!m.Success || (m.Groups["ip"].Success && !IPAddress.TryParse(m.Groups["ip"].Value, out ip)))
            {
                error = "Type the 4 numbers shown on the other PC, for example 4821.";
                ip = null;
                return false;
            }
            if (!m.Groups["ip"].Success) ip = null; // PIN only: the other PC is found automatically
            if (m.Groups["port"].Success)
            {
                int p;
                if (!int.TryParse(m.Groups["port"].Value, out p) || p < 1024 || p > 65535) { error = "The port in the code isn't valid."; return false; }
                port = p;
            }
            pin = m.Groups["pin"].Value;
            return true;
        }

        public static byte[] Hmac(string pin, byte[] a, byte[] b, string label)
        {
            using (var h = new HMACSHA256(Encoding.UTF8.GetBytes(pin)))
            {
                var data = a.Concat(b).Concat(Encoding.ASCII.GetBytes(label)).ToArray();
                return h.ComputeHash(data);
            }
        }

        public static bool FixedEquals(byte[] x, byte[] y)
        {
            if (x == null || y == null || x.Length != y.Length) return false;
            int d = 0;
            for (int i = 0; i < x.Length; i++) d |= x[i] ^ y[i];
            return d == 0;
        }

        public static async Task ReadExactAsync(Stream s, byte[] buf, int count, CancellationToken ct)
        {
            int o = 0;
            while (o < count)
            {
                int n = await s.ReadAsync(buf, o, count - o, ct).ConfigureAwait(false);
                if (n == 0) throw new EndOfStreamException();
                o += n;
            }
        }

        public static byte[] IntBE(int v) { return new[] { (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v }; }
        public static int ReadIntBE(byte[] b, int o) { return (b[o] << 24) | (b[o + 1] << 16) | (b[o + 2] << 8) | b[o + 3]; }
        public static byte[] LongBE(long v) { return Enumerable.Range(0, 8).Select(i => (byte)(v >> (56 - 8 * i))).ToArray(); }
        public static long ReadLongBE(byte[] b, int o) { long v = 0; for (int i = 0; i < 8; i++) v = (v << 8) | b[o + i]; return v; }

        public static void SafeClose(TcpClient c) { try { c.Close(); } catch { } }

        /// <summary>The longest a PC will wait in a dedicated server's line before giving up.</summary>
        public const int MaxQueueWaitMs = 10 * 60 * 1000;

        /// <summary>Server to client after the handshake: "W" and how many tests are ahead (0 = your turn now).</summary>
        public static byte[] WaitFrame(int ahead) { return new[] { (byte)'W' }.Concat(IntBE(ahead)).ToArray(); }

        /// <summary>Server to client: "X" = the server can't take another PC right now.</summary>
        public static byte[] FullFrame() { return new byte[] { (byte)'X', 0, 0, 0, 0 }; }

        /// <summary>Adapter speed (bits/s, 0 = unknown) and a Wi-Fi flag: 9 bytes, sent each way with "L".</summary>
        public static byte[] LinkBytes(long bps, bool wireless)
        {
            return LongBE(CleanLinkBps(bps)).Concat(new[] { wireless ? (byte)1 : (byte)0 }).ToArray();
        }

        public static void ReadLink(byte[] b, int o, out long bps, out bool wireless)
        {
            bps = CleanLinkBps(ReadLongBE(b, o));
            wireless = b[o + 8] == 1;
        }

        /// <summary>Windows reports -1 or int.MaxValue when it doesn't know; anything over 1 Tbit/s is nonsense.</summary>
        public static long CleanLinkBps(long bps)
        {
            return bps <= 0 || bps == int.MaxValue || bps > 1000000000000L ? 0 : bps;
        }

        /// <summary>Turns a computer name into something safe to show and send.</summary>
        public static string CleanName(string name)
        {
            var s = new string((name ?? "").Where(ch => char.IsLetterOrDigit(ch) && ch < 128 || ch == ' ' || ch == '-' || ch == '_').ToArray()).Trim();
            if (s.Length > 32) s = s.Substring(0, 32);
            return s.Length == 0 ? "Test server" : s;
        }
    }

    /// <summary>
    /// The PC that waits. It listens only while this runs: a few minutes at most, for one test, on your local network.
    /// Three wrong codes end it. Connections from outside the local network are ignored.
    /// </summary>
    public sealed class LanSpeedServer
    {
        private readonly Func<IPAddress, bool> _allow;
        private readonly int _maxWrong;
        private readonly TaskCompletionSource<int> _ready = new TaskCompletionSource<int>();

        private readonly int _discoveryPort;

        /// <param name="discoveryPort">UDP port that answers "who is waiting with this PIN?". -1 turns finding-by-PIN off; 0 picks any (tests).</param>
        public LanSpeedServer(Func<IPAddress, bool> allow = null, int maxWrongCodes = 3, int discoveryPort = LanProtocol.DefaultPort)
        {
            _allow = allow ?? LanProtocol.IsLanAddress;
            _maxWrong = maxWrongCodes;
            _discoveryPort = discoveryPort;
        }

        /// <summary>The UDP port answering discovery, or -1 when finding by PIN isn't available (the usual port was busy).</summary>
        public int DiscoveryPort { get; private set; } = -1;

        /// <summary>The port it is listening on, once started.</summary>
        public Task<int> Ready { get { return _ready.Task; } }

        public async Task<LanServerRun> RunAsync(string pin, int port, TimeSpan waitFor, IProgress<string> status, CancellationToken ct)
        {
            Action<string> say = m => { if (status != null) status.Report(m); };
            TcpListener listener = null;
            try
            {
                try { listener = new TcpListener(IPAddress.Any, port); listener.Start(4); }
                catch (SocketException) when (port != 0)
                {
                    listener = new TcpListener(IPAddress.Any, 0); // the usual port is busy; pick another
                    listener.Start(4);
                }
                }
            catch (Exception ex)
            {
                _ready.TrySetException(ex);
                return new LanServerRun { Outcome = LanOutcome.Failed, Message = "Windows wouldn't let S.W.A.T. wait for a connection (" + ex.Message + ")." };
            }

            int tcpPort = ((IPEndPoint)listener.LocalEndpoint).Port;
            LanDiscoveryResponder responder = _discoveryPort >= 0 ? LanDiscoveryResponder.TryStart(_discoveryPort, pin, tcpPort, _allow) : null;
            if (responder != null) DiscoveryPort = responder.Port;
            _ready.TrySetResult(tcpPort);
            var deadline = DateTime.UtcNow + waitFor;
            int wrong = 0;
            using (responder)
            using (var respCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
            if (responder != null) { var respTask = responder.RunAsync(respCts.Token); }
            using (ct.Register(() => { try { listener.Stop(); } catch { } }))
            {
                try
                {
                    while (true)
                    {
                        var remaining = deadline - DateTime.UtcNow;
                        if (remaining <= TimeSpan.Zero) return new LanServerRun { Outcome = LanOutcome.TimedOut, Message = "Nobody connected in time." };
                        var accept = listener.AcceptTcpClientAsync();
                        var observeAccept = accept.ContinueWith(t => { var _ = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
                        var done = await Task.WhenAny(accept, Task.Delay(remaining)).ConfigureAwait(false);
                        if (ct.IsCancellationRequested) return new LanServerRun { Outcome = LanOutcome.Stopped, Message = "Stopped." };
                        if (done != accept) return new LanServerRun { Outcome = LanOutcome.TimedOut, Message = "Nobody connected in time." };

                        TcpClient client;
                        try { client = await accept.ConfigureAwait(false); }
                        catch (Exception) { return new LanServerRun { Outcome = ct.IsCancellationRequested ? LanOutcome.Stopped : LanOutcome.Failed, Message = "Stopped." }; }

                        using (client)
                        {
                            client.NoDelay = true;
                            var remote = ((IPEndPoint)client.Client.RemoteEndPoint).Address;
                            if (!_allow(remote)) { say("Ignored a connection from outside your local network."); continue; }

                            var hs = await HandshakeAsync(client, pin, ct).ConfigureAwait(false);
                            if (hs == Handshake.Ignored) continue;
                            if (hs == Handshake.WrongCode)
                            {
                                wrong++;
                                say("Someone tried a wrong code.");
                                if (wrong >= _maxWrong) return new LanServerRun { Outcome = LanOutcome.TooManyWrongCodes, Message = "Stopped after " + wrong + " wrong codes. Start again for a new code." };
                                continue;
                            }

                            say("Connected. Testing...");
                            try
                            {
                                var go = LanProtocol.WaitFrame(0);
                                await client.GetStream().WriteAsync(go, 0, go.Length, ct).ConfigureAwait(false);
                                var result = await SessionAsync(client, ct).ConfigureAwait(false);
                                result.RemoteAddress = remote.ToString();
                                return new LanServerRun { Outcome = LanOutcome.Completed, Result = result };
                            }
                            catch (Exception ex) when (!(ex is OperationCanceledException))
                            {
                                if (ct.IsCancellationRequested) return new LanServerRun { Outcome = LanOutcome.Stopped, Message = "Stopped." };
                                return new LanServerRun { Outcome = LanOutcome.Failed, Message = "The test was interrupted." };
                            }
                        }
                    }
                }
                finally { respCts.Cancel(); try { listener.Stop(); } catch { } }
            }
            }
        }

        internal enum Handshake { Ok, WrongCode, Ignored }

        internal static async Task<Handshake> HandshakeAsync(TcpClient c, string pin, CancellationToken ct)
        {
            using (var cts = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                cts.CancelAfter(5000);
                using (cts.Token.Register(() => LanProtocol.SafeClose(c)))
                {
                    try
                    {
                        var s = c.GetStream();
                        var magic = new byte[8];
                        await LanProtocol.ReadExactAsync(s, magic, 8, cts.Token).ConfigureAwait(false);
                        if (!LanProtocol.FixedEquals(magic, LanProtocol.MagicBytes)) return Handshake.Ignored;
                        var ns = LanProtocol.RandomBytes(16);
                        await s.WriteAsync(ns, 0, 16, cts.Token).ConfigureAwait(false);
                        var resp = new byte[48];
                        await LanProtocol.ReadExactAsync(s, resp, 48, cts.Token).ConfigureAwait(false);
                        var nc = resp.Take(16).ToArray();
                        var mac = resp.Skip(16).ToArray();
                        if (!LanProtocol.FixedEquals(mac, LanProtocol.Hmac(pin, ns, nc, "C")))
                        {
                            await s.WriteAsync(new byte[] { 0 }, 0, 1, cts.Token).ConfigureAwait(false);
                            return Handshake.WrongCode;
                        }
                        var reply = new byte[] { 1 }.Concat(LanProtocol.Hmac(pin, nc, ns, "S")).ToArray();
                        await s.WriteAsync(reply, 0, reply.Length, cts.Token).ConfigureAwait(false);
                        return Handshake.Ok;
                    }
                    catch (Exception) { return Handshake.Ignored; }
                }
            }
        }

        internal static async Task<LanSpeedResult> SessionAsync(TcpClient c, CancellationToken ct)
        {
            var s = c.GetStream();
            var result = new LanSpeedResult();
            var data = LanProtocol.RandomBytes(LanProtocol.ChunkSize);
            var buf = new byte[LanProtocol.MaxChunk];
            var small = new byte[24];
            bool reported = false;
            using (var all = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                all.CancelAfter(3 * LanProtocol.MaxTestMs + 30000);
                using (all.Token.Register(() => LanProtocol.SafeClose(c)))
                {
                    while (true)
                    {
                        using (var idle = CancellationTokenSource.CreateLinkedTokenSource(all.Token))
                        using (idle.Token.Register(() => LanProtocol.SafeClose(c)))
                        {
                            idle.CancelAfter(20000);
                            await LanProtocol.ReadExactAsync(s, small, 1, idle.Token).ConfigureAwait(false);
                        }
                        char op = (char)small[0];
                        if (op == 'Q') break;
                        if (op == 'L')
                        {
                            await LanProtocol.ReadExactAsync(s, small, 9, all.Token).ConfigureAwait(false);
                            long bps; bool wifi;
                            LanProtocol.ReadLink(small, 0, out bps, out wifi);
                            result.ClientLinkBps = bps; result.ClientWireless = wifi;
                            var mine = LanLocal.LinkFor(c);
                            result.ServerLinkBps = mine.SpeedBps; result.ServerWireless = mine.IsWireless;
                            var reply = LanProtocol.LinkBytes(mine.SpeedBps, mine.IsWireless);
                            await s.WriteAsync(reply, 0, reply.Length, all.Token).ConfigureAwait(false);
                        }
                        else if (op == 'P')
                        {
                            await LanProtocol.ReadExactAsync(s, small, 8, all.Token).ConfigureAwait(false);
                            await s.WriteAsync(small, 0, 8, all.Token).ConfigureAwait(false);
                        }
                        else if (op == 'U')
                        {
                            await LanProtocol.ReadExactAsync(s, small, 4, all.Token).ConfigureAwait(false);
                            int ms = LanProtocol.ReadIntBE(small, 0);
                            if (ms < LanProtocol.MinTestMs || ms > LanProtocol.MaxTestMs) throw new InvalidDataException("bad duration");
                            long total = 0; var sw = new Stopwatch(); bool started = false;
                            using (var lim = CancellationTokenSource.CreateLinkedTokenSource(all.Token))
                            using (lim.Token.Register(() => LanProtocol.SafeClose(c)))
                            {
                                lim.CancelAfter(ms + 5000);
                                while (true)
                                {
                                    await LanProtocol.ReadExactAsync(s, small, 4, lim.Token).ConfigureAwait(false);
                                    int len = LanProtocol.ReadIntBE(small, 0);
                                    if (len == 0) break;
                                    if (len < 0 || len > LanProtocol.MaxChunk) throw new InvalidDataException("bad chunk");
                                    if (!started) { sw.Start(); started = true; }
                                    await LanProtocol.ReadExactAsync(s, buf, len, lim.Token).ConfigureAwait(false);
                                    total += len;
                                }
                            }
                            sw.Stop();
                            result.ToServerBytes = total; result.ToServerMs = sw.ElapsedMilliseconds;
                            var reply = LanProtocol.LongBE(total).Concat(LanProtocol.LongBE(sw.ElapsedMilliseconds)).ToArray();
                            await s.WriteAsync(reply, 0, reply.Length, all.Token).ConfigureAwait(false);
                        }
                        else if (op == 'D')
                        {
                            await LanProtocol.ReadExactAsync(s, small, 4, all.Token).ConfigureAwait(false);
                            int ms = LanProtocol.ReadIntBE(small, 0);
                            if (ms < LanProtocol.MinTestMs || ms > LanProtocol.MaxTestMs) throw new InvalidDataException("bad duration");
                            var header = LanProtocol.IntBE(data.Length);
                            var sw = Stopwatch.StartNew();
                            while (sw.ElapsedMilliseconds < ms)
                            {
                                await s.WriteAsync(header, 0, 4, all.Token).ConfigureAwait(false);
                                await s.WriteAsync(data, 0, data.Length, all.Token).ConfigureAwait(false);
                            }
                            await s.WriteAsync(new byte[4], 0, 4, all.Token).ConfigureAwait(false);
                            await s.FlushAsync(all.Token).ConfigureAwait(false);
                        }
                        else if (op == 'R')
                        {
                            await LanProtocol.ReadExactAsync(s, small, 24, all.Token).ConfigureAwait(false);
                            result.FromServerBytes = LanProtocol.ReadLongBE(small, 0);
                            result.FromServerMs = LanProtocol.ReadLongBE(small, 8);
                            result.LatencyAvgMs = LanProtocol.ReadIntBE(small, 16) / 1000.0;
                            result.LatencyMinMs = LanProtocol.ReadIntBE(small, 20) / 1000.0;
                            if (result.FromServerBytes < 0 || result.FromServerMs < 0 || result.FromServerMs > 5 * LanProtocol.MaxTestMs) throw new InvalidDataException("bad report");
                            await s.WriteAsync(new byte[] { 1 }, 0, 1, all.Token).ConfigureAwait(false);
                            reported = true;
                        }
                        else throw new InvalidDataException("unknown command");
                    }
                }
            }
            if (!reported) throw new InvalidDataException("no report");
            return result;
        }
    }

    /// <summary>The PC that runs the test: delay, then speed to the other PC, then speed from it.</summary>
    public static class LanSpeedClient
    {
        public static async Task<LanSpeedResult> RunAsync(IPAddress ip, int port, string pin, int testMs, Func<IPAddress, bool> allow,
            IProgress<string> status, CancellationToken ct)
        {
            allow = allow ?? LanProtocol.IsLanAddress;
            Action<string> say = m => { if (status != null) status.Report(m); };
            if (!allow(ip)) throw new LanSpeedException("That address isn't on your local network. S.W.A.T. only tests between PCs on the same network.");
            if (testMs < LanProtocol.MinTestMs || testMs > LanProtocol.MaxTestMs) throw new ArgumentOutOfRangeException("testMs");

            using (var c = new TcpClient { NoDelay = true })
            using (var all = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                all.CancelAfter(2 * testMs + 40000 + LanProtocol.MaxQueueWaitMs);
                using (all.Token.Register(() => LanProtocol.SafeClose(c)))
                {
                    try
                    {
                        say("Connecting to " + ip + "...");
                        var connect = c.ConnectAsync(ip, port);
                        var first = await Task.WhenAny(connect, Task.Delay(5000, all.Token)).ConfigureAwait(false);
                        if (first != connect)
                        {
                            LanProtocol.SafeClose(c);
                            var observeConnect = connect.ContinueWith(t => { var _ = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
                            ct.ThrowIfCancellationRequested();
                            throw new LanSpeedException("Couldn't reach " + ip + ". Check that both PCs are on the same network, that the other PC is waiting for a test, and that Windows Firewall allowed S.W.A.T. there.");
                        }
                        try { await connect.ConfigureAwait(false); }
                        catch (SocketException) { throw new LanSpeedException("Couldn't connect to " + ip + ". Make sure the other PC is waiting for a test and Windows Firewall allowed S.W.A.T. there."); }

                        var s = c.GetStream();
                        var magic = LanProtocol.MagicBytes;
                        await s.WriteAsync(magic, 0, magic.Length, all.Token).ConfigureAwait(false);
                        var ns = new byte[16];
                        await LanProtocol.ReadExactAsync(s, ns, 16, all.Token).ConfigureAwait(false);
                        var nc = LanProtocol.RandomBytes(16);
                        var send = nc.Concat(LanProtocol.Hmac(pin, ns, nc, "C")).ToArray();
                        await s.WriteAsync(send, 0, send.Length, all.Token).ConfigureAwait(false);
                        var ok = new byte[1];
                        await LanProtocol.ReadExactAsync(s, ok, 1, all.Token).ConfigureAwait(false);
                        if (ok[0] != 1) throw new LanSpeedException("The other PC didn't accept the code. Check it and try again (it can only be tried three times).");
                        var smac = new byte[32];
                        await LanProtocol.ReadExactAsync(s, smac, 32, all.Token).ConfigureAwait(false);
                        if (!LanProtocol.FixedEquals(smac, LanProtocol.Hmac(pin, nc, ns, "S")))
                            throw new LanSpeedException("The PC at that address isn't running S.W.A.T. with this code.");

                        // A dedicated server may have a line: wait for our turn, then the test runs by itself.
                        var frame = new byte[5];
                        int lastAhead = -1;
                        while (true)
                        {
                            await LanProtocol.ReadExactAsync(s, frame, 5, all.Token).ConfigureAwait(false);
                            if (frame[0] == (byte)'X') throw new LanSpeedException("That test server is full right now. Try again in a minute.");
                            if (frame[0] != (byte)'W') throw new LanSpeedException("The other PC sent something S.W.A.T. didn't expect.");
                            int ahead = LanProtocol.ReadIntBE(frame, 1);
                            if (ahead == 0) break;
                            if (ahead != lastAhead)
                            {
                                say(ahead == 1 ? "The server is busy with one test. You're next..." : "Waiting for the server: " + ahead + " tests ahead of yours...");
                                lastAhead = ahead;
                            }
                        }

                        var result = new LanSpeedResult { RemoteAddress = ip.ToString() };
                        var small = new byte[24];

                        say("Checking the delay...");
                        var times = new List<double>();
                        for (int i = 0; i <= LanProtocol.PingCount; i++)
                        {
                            var sw = Stopwatch.StartNew();
                            await s.WriteAsync(new byte[] { (byte)'P', 0, 0, 0, 0, 0, 0, 0, (byte)i }, 0, 9, all.Token).ConfigureAwait(false);
                            await LanProtocol.ReadExactAsync(s, small, 8, all.Token).ConfigureAwait(false);
                            sw.Stop();
                            if (i > 0) times.Add(sw.Elapsed.TotalMilliseconds); // the first round trip is warm-up
                        }
                        result.LatencyAvgMs = times.Average();
                        result.LatencyMinMs = times.Min();

                        // Each PC tells the other what speed its network adapter reports, so both can grade the result the same way.
                        var mine = LanLocal.LinkFor(c);
                        result.ClientLinkBps = mine.SpeedBps; result.ClientWireless = mine.IsWireless;
                        var link = new[] { (byte)'L' }.Concat(LanProtocol.LinkBytes(mine.SpeedBps, mine.IsWireless)).ToArray();
                        await s.WriteAsync(link, 0, link.Length, all.Token).ConfigureAwait(false);
                        await LanProtocol.ReadExactAsync(s, small, 9, all.Token).ConfigureAwait(false);
                        long theirBps; bool theirWifi;
                        LanProtocol.ReadLink(small, 0, out theirBps, out theirWifi);
                        result.ServerLinkBps = theirBps; result.ServerWireless = theirWifi;

                        say("Testing speed to the other PC...");
                        var data = LanProtocol.RandomBytes(LanProtocol.ChunkSize);
                        var header = LanProtocol.IntBE(data.Length);
                        await s.WriteAsync(new[] { (byte)'U' }.Concat(LanProtocol.IntBE(testMs)).ToArray(), 0, 5, all.Token).ConfigureAwait(false);
                        var t0 = Stopwatch.StartNew();
                        while (t0.ElapsedMilliseconds < testMs)
                        {
                            await s.WriteAsync(header, 0, 4, all.Token).ConfigureAwait(false);
                            await s.WriteAsync(data, 0, data.Length, all.Token).ConfigureAwait(false);
                        }
                        await s.WriteAsync(new byte[4], 0, 4, all.Token).ConfigureAwait(false);
                        await s.FlushAsync(all.Token).ConfigureAwait(false);
                        await LanProtocol.ReadExactAsync(s, small, 16, all.Token).ConfigureAwait(false);
                        result.ToServerBytes = LanProtocol.ReadLongBE(small, 0);
                        result.ToServerMs = LanProtocol.ReadLongBE(small, 8);

                        say("Testing speed from the other PC...");
                        await s.WriteAsync(new[] { (byte)'D' }.Concat(LanProtocol.IntBE(testMs)).ToArray(), 0, 5, all.Token).ConfigureAwait(false);
                        var buf = new byte[LanProtocol.MaxChunk];
                        long total = 0; var sw2 = new Stopwatch(); bool started = false;
                        while (true)
                        {
                            await LanProtocol.ReadExactAsync(s, small, 4, all.Token).ConfigureAwait(false);
                            int len = LanProtocol.ReadIntBE(small, 0);
                            if (len == 0) break;
                            if (len < 0 || len > LanProtocol.MaxChunk) throw new LanSpeedException("The other PC sent data S.W.A.T. didn't expect.");
                            if (!started) { sw2.Start(); started = true; }
                            await LanProtocol.ReadExactAsync(s, buf, len, all.Token).ConfigureAwait(false);
                            total += len;
                        }
                        sw2.Stop();
                        result.FromServerBytes = total;
                        result.FromServerMs = sw2.ElapsedMilliseconds;

                        var report = new byte[] { (byte)'R' }.Concat(LanProtocol.LongBE(result.FromServerBytes)).Concat(LanProtocol.LongBE(result.FromServerMs))
                            .Concat(LanProtocol.IntBE((int)(result.LatencyAvgMs * 1000))).Concat(LanProtocol.IntBE((int)(result.LatencyMinMs * 1000))).ToArray();
                        await s.WriteAsync(report, 0, report.Length, all.Token).ConfigureAwait(false);
                        await LanProtocol.ReadExactAsync(s, ok, 1, all.Token).ConfigureAwait(false);
                        await s.WriteAsync(new[] { (byte)'Q' }, 0, 1, all.Token).ConfigureAwait(false);
                        return result;
                    }
                    catch (LanSpeedException) { throw; }
                    catch (OperationCanceledException)
                    {
                        if (!ct.IsCancellationRequested) throw new LanSpeedException("The test took too long and was stopped.");
                        throw;
                    }
                    catch (Exception ex) when (ex is IOException || ex is ObjectDisposedException || ex is SocketException)
                    {
                        ct.ThrowIfCancellationRequested();
                        throw new LanSpeedException("The connection was interrupted before the test finished.");
                    }
                }
            }
        }
    }

    public sealed class LanLocalAddress
    {
        public IPAddress Address { get; set; }
        public string AdapterName { get; set; }
        public long SpeedBps { get; set; }
        public bool HasGateway { get; set; }
        public IPAddress Mask { get; set; }
        public bool IsWireless { get; set; }
    }

    public static class LanLocal
    {
        /// <summary>This PC's addresses on your local network, the one that reaches the router first. IPv4 only.</summary>
        public static List<LanLocalAddress> Find()
        {
            var list = new List<LanLocalAddress>();
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback || nic.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                var props = nic.GetIPProperties();
                bool gw = props.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any));
                foreach (var u in props.UnicastAddresses.Where(u => u.Address.AddressFamily == AddressFamily.InterNetwork && LanProtocol.IsLanAddress(u.Address)))
                    list.Add(new LanLocalAddress
                    {
                        Address = u.Address, AdapterName = nic.Name, SpeedBps = nic.Speed, HasGateway = gw, Mask = u.IPv4Mask,
                        IsWireless = nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211
                    });
            }
            return list.OrderByDescending(a => a.HasGateway).ToList();
        }

        /// <summary>The adapter this connection runs over. Speed 0 when Windows doesn't say (or on loopback).</summary>
        public static LanLocalAddress LinkFor(TcpClient c)
        {
            try
            {
                var ep = c.Client.LocalEndPoint as IPEndPoint;
                var a = ep == null ? null : ep.Address.IsIPv4MappedToIPv6 ? ep.Address.MapToIPv4() : ep.Address;
                var hit = a == null ? null : Find().FirstOrDefault(x => x.Address.Equals(a));
                if (hit != null) return new LanLocalAddress { Address = hit.Address, AdapterName = hit.AdapterName, SpeedBps = LanProtocol.CleanLinkBps(hit.SpeedBps), IsWireless = hit.IsWireless };
            }
            catch { }
            return new LanLocalAddress();
        }

        public static IPAddress OutboundAddressTo(IPAddress remote)
        {
            try
            {
                using (var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
                {
                    s.Connect(new IPEndPoint(remote, 9)); // no data is sent; this only asks Windows which adapter it would use
                    return ((IPEndPoint)s.LocalEndPoint).Address;
                }
            }
            catch { return null; }
        }

        public static string SpeedText(long bps)
        {
            if (bps <= 0 || bps == int.MaxValue) return "unknown";
            if (bps >= 1000000000) return (bps / 1e9).ToString("0.#") + " Gbit/s";
            return (bps / 1e6).ToString("0.#") + " Mbit/s";
        }

        public static string Describe(LanLocalAddress a)
        {
            return a == null ? null : a.AdapterName + " reports " + SpeedText(a.SpeedBps);
        }
    }
}
