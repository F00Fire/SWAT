using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace SWAT.Operations
{
    /// <summary>What a dedicated server tells people who ask. No secrets.</summary>
    public sealed class LanHostStatus
    {
        public string Name { get; set; }
        public bool Busy { get; set; }
        public int Waiting { get; set; }
    }

    /// <summary>A dedicated test server seen on the network.</summary>
    public sealed class LanHostInfo
    {
        public IPAddress Address { get; set; }
        public int Port { get; set; }
        public string Name { get; set; }
        public bool Busy { get; set; }
        public int Waiting { get; set; }
        /// <summary>Random per server run, so the same PC seen through two network adapters is listed once.</summary>
        public string Id { get; set; }
        public string Key { get { return Id ?? (Address + ":" + Port); } }

        public string Detail
        {
            get { return Address + (Busy ? (Waiting > 0 ? "  |  busy, " + Waiting + " waiting" : "  |  busy") : "  |  free"); }
        }
    }

    /// <summary>
    /// Answers two kinds of question on the local network, depending on how this PC is hosting:
    ///  - a PIN host answers "who is waiting with this PIN?" with a proof that it knows the PIN (the PIN is never sent);
    ///  - a dedicated server answers "which test servers are here?" with its name, port and whether it is busy.
    /// Each asker is answered at most about twice a second, and only if it is on the local network.
    /// </summary>
    public sealed class LanDiscoveryResponder : IDisposable
    {
        internal static readonly byte[] FindMagic = Encoding.ASCII.GetBytes("SWATFIND1");
        internal static readonly byte[] HereMagic = Encoding.ASCII.GetBytes("SWATHERE1");
        internal static readonly byte[] ListMagic = Encoding.ASCII.GetBytes("SWATLIST1");
        internal static readonly byte[] ServerMagic = Encoding.ASCII.GetBytes("SWATSRV01");
        internal const int FindLength = 9 + 16;
        internal const int HereLength = 9 + 2 + 32;
        internal const int ServerMinLength = 9 + 2 + 1 + 1 + 1;
        internal const int ServerMaxName = 32;
        internal const int ServerIdLength = 8;
        private const int MaxPinReplies = 200;
        private const int MinReplyGapMs = 400;

        private readonly UdpClient _udp;
        private readonly string _pin;                       // set for a PIN host
        private readonly Func<LanHostStatus> _status;       // set for a dedicated server
        private readonly int _tcpPort;
        private readonly Func<IPAddress, bool> _allow;
        private readonly Dictionary<IPAddress, DateTime> _last = new Dictionary<IPAddress, DateTime>();
        private readonly byte[] _id = LanProtocol.RandomBytes(ServerIdLength);

        private LanDiscoveryResponder(UdpClient udp, string pin, Func<LanHostStatus> status, int tcpPort, Func<IPAddress, bool> allow)
        {
            _udp = udp; _pin = pin; _status = status; _tcpPort = tcpPort; _allow = allow;
            Port = ((IPEndPoint)udp.Client.LocalEndPoint).Port;
        }

        public int Port { get; private set; }

        /// <summary>For a PIN host. Returns null if the port is already used (typing the address still works).</summary>
        public static LanDiscoveryResponder TryStart(int udpPort, string pin, int tcpPort, Func<IPAddress, bool> allow)
        {
            try { return new LanDiscoveryResponder(new UdpClient(new IPEndPoint(IPAddress.Any, udpPort)), pin, null, tcpPort, allow); }
            catch (SocketException) { return null; }
        }

        /// <summary>For a dedicated server. Returns null if the port is already used (the server then can't be listed).</summary>
        public static LanDiscoveryResponder TryStartDedicated(int udpPort, int tcpPort, Func<IPAddress, bool> allow, Func<LanHostStatus> status)
        {
            try { return new LanDiscoveryResponder(new UdpClient(new IPEndPoint(IPAddress.Any, udpPort)), null, status, tcpPort, allow); }
            catch (SocketException) { return null; }
        }

        private bool TooSoon(IPAddress who)
        {
            var now = DateTime.UtcNow;
            DateTime last;
            if (_last.TryGetValue(who, out last) && (now - last).TotalMilliseconds < MinReplyGapMs) return true;
            if (_last.Count > 2000) _last.Clear();
            _last[who] = now;
            return false;
        }

        public async Task RunAsync(CancellationToken ct)
        {
            int pinReplies = 0;
            while (!ct.IsCancellationRequested)
            {
                UdpReceiveResult r;
                try { r = await _udp.ReceiveAsync().ConfigureAwait(false); }
                catch (Exception) { return; } // closed
                var b = r.Buffer;
                if (b.Length != FindLength || !_allow(r.RemoteEndPoint.Address)) continue;
                byte[] reply = null;
                if (_pin != null && b.Take(9).SequenceEqual(FindMagic))
                {
                    if (pinReplies >= MaxPinReplies || TooSoon(r.RemoteEndPoint.Address)) continue;
                    var nonce = b.Skip(9).ToArray();
                    var port = new[] { (byte)(_tcpPort >> 8), (byte)_tcpPort };
                    reply = HereMagic.Concat(port).Concat(LanProtocol.Hmac(_pin, nonce, port, "H")).ToArray();
                    pinReplies++;
                }
                else if (_status != null && b.Take(9).SequenceEqual(ListMagic))
                {
                    if (TooSoon(r.RemoteEndPoint.Address)) continue;
                    var st = _status();
                    var name = Encoding.UTF8.GetBytes(LanProtocol.CleanName(st.Name));
                    reply = ServerMagic.Concat(new[] { (byte)(_tcpPort >> 8), (byte)_tcpPort, (byte)(st.Busy ? 1 : 0), (byte)Math.Min(255, st.Waiting), (byte)name.Length }).Concat(name).Concat(_id).ToArray();
                }
                if (reply == null) continue;
                try { await _udp.SendAsync(reply, reply.Length, r.RemoteEndPoint).ConfigureAwait(false); }
                catch (Exception) { return; }
            }
        }

        public void Dispose() { try { _udp.Close(); } catch { } }
    }

    public sealed class LanRoute
    {
        public IPAddress BindTo { get; set; }
        public IPEndPoint SendTo { get; set; }
    }

    public static class LanDiscovery
    {
        /// <summary>For each local network adapter: ask on the broadcast address and the subnet's own broadcast address.</summary>
        public static List<LanRoute> DefaultRoutes(int port = LanProtocol.DefaultPort)
        {
            var routes = new List<LanRoute>();
            foreach (var a in LanLocal.Find())
            {
                routes.Add(new LanRoute { BindTo = a.Address, SendTo = new IPEndPoint(IPAddress.Broadcast, port) });
                if (a.Mask != null)
                {
                    var ab = a.Address.GetAddressBytes(); var mb = a.Mask.GetAddressBytes();
                    var directed = new IPAddress(ab.Select((x, i) => (byte)(x | ~mb[i])).ToArray());
                    if (!directed.Equals(IPAddress.Broadcast)) routes.Add(new LanRoute { BindTo = a.Address, SendTo = new IPEndPoint(directed, port) });
                }
            }
            return routes;
        }

        /// <summary>
        /// Sends one question on every route (three times, in case a packet is lost) and collects every valid answer.
        /// Stops at the timeout, or <paramref name="graceMs"/> after the first answer (-1 = wait for the whole timeout).
        /// </summary>
        private static async Task<List<T>> AskAsync<T>(IEnumerable<LanRoute> routes, int timeoutMs, int graceMs, Func<byte[], byte[]> makeHello,
            Func<byte[], UdpReceiveResult, T> parse, Func<T, string> keyOf, CancellationToken ct) where T : class
        {
            var routeList = routes.ToList();
            // Answers keep the adapter they came through; when one server answers on several adapters, the earliest
            // route wins (DefaultRoutes lists the adapter that reaches the router first).
            var found = new ConcurrentDictionary<string, Tuple<int, T>>();
            if (routeList.Count == 0) return new List<T>();
            using (var cts = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                var sockets = new List<UdpClient>();
                var tasks = new List<Task>();
                var firstAt = new long[] { 0 };
                try
                {
                    int priority = 0;
                    foreach (var group in routeList.GroupBy(r => r.BindTo.ToString()))
                    {
                        int myPriority = priority++;
                        var udp = new UdpClient(new IPEndPoint(group.First().BindTo, 0)) { EnableBroadcast = true };
                        sockets.Add(udp);
                        var nonce = LanProtocol.RandomBytes(16);
                        var hello = makeHello(nonce);
                        var targets = group.Select(g => g.SendTo).ToList();
                        tasks.Add(Task.Run(async () =>
                        {
                            for (int i = 0; i < 3 && !cts.IsCancellationRequested; i++)
                            {
                                foreach (var t in targets) { try { await udp.SendAsync(hello, hello.Length, t).ConfigureAwait(false); } catch { } }
                                try { await Task.Delay(700, cts.Token).ConfigureAwait(false); } catch (OperationCanceledException) { return; }
                            }
                        }));
                        tasks.Add(Task.Run(async () =>
                        {
                            while (!cts.IsCancellationRequested)
                            {
                                UdpReceiveResult r;
                                try { r = await udp.ReceiveAsync().ConfigureAwait(false); } catch { return; }
                                var item = parse(nonce, r);
                                if (item == null) continue;
                                var entry = Tuple.Create(myPriority, item);
                                found.AddOrUpdate(keyOf(item), entry, (k, old) => old.Item1 <= myPriority ? old : entry);
                                Interlocked.CompareExchange(ref firstAt[0], Environment.TickCount | 1, 0);
                            }
                        }));
                    }

                    var start = Environment.TickCount;
                    while (!ct.IsCancellationRequested)
                    {
                        await Task.Delay(50).ConfigureAwait(false);
                        int elapsed = unchecked(Environment.TickCount - start);
                        if (elapsed >= timeoutMs) break;
                        long first = Interlocked.Read(ref firstAt[0]);
                        if (first != 0 && graceMs >= 0 && unchecked(Environment.TickCount - (int)first) >= graceMs) break;
                    }
                    ct.ThrowIfCancellationRequested();
                    return found.Values.OrderBy(v => v.Item1).Select(v => v.Item2).ToList();
                }
                finally
                {
                    cts.Cancel();
                    foreach (var s in sockets) { try { s.Close(); } catch { } }
                    var observed = Task.WhenAll(tasks).ContinueWith(t => { var _ = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
                }
            }
        }

        /// <summary>Every PC that is waiting with this PIN (normally one). Waits a moment after the first answer for any others.</summary>
        public static async Task<List<IPEndPoint>> FindAllAsync(string pin, IEnumerable<LanRoute> routes, int timeoutMs, int graceMs, Func<IPAddress, bool> allow, CancellationToken ct)
        {
            allow = allow ?? LanProtocol.IsLanAddress;
            var hits = await AskAsync<IPEndPoint>(routes, timeoutMs, graceMs,
                nonce => LanDiscoveryResponder.FindMagic.Concat(nonce).ToArray(),
                (nonce, r) =>
                {
                    var b = r.Buffer;
                    if (b.Length != LanDiscoveryResponder.HereLength || !allow(r.RemoteEndPoint.Address)) return null;
                    if (!b.Take(9).SequenceEqual(LanDiscoveryResponder.HereMagic)) return null;
                    var port = b.Skip(9).Take(2).ToArray();
                    var mac = b.Skip(11).ToArray();
                    if (!LanProtocol.FixedEquals(mac, LanProtocol.Hmac(pin, nonce, port, "H"))) return null;
                    return new IPEndPoint(r.RemoteEndPoint.Address, (port[0] << 8) | port[1]);
                }, e => e.ToString(), ct).ConfigureAwait(false);
            return hits;
        }

        /// <summary>The first PC that is waiting with this PIN, as soon as it answers. Null if nobody answered in time.</summary>
        public static async Task<IPEndPoint> FindAsync(string pin, IEnumerable<LanRoute> routes, int timeoutMs, Func<IPAddress, bool> allow, CancellationToken ct)
        {
            var all = await FindAllAsync(pin, routes, timeoutMs, 0, allow, ct).ConfigureAwait(false);
            return all.FirstOrDefault();
        }

        /// <summary>Every dedicated test server on the local network. No PIN needed. Names are cleaned; malformed answers are ignored.</summary>
        public static async Task<List<LanHostInfo>> BrowseAsync(IEnumerable<LanRoute> routes, int timeoutMs, Func<IPAddress, bool> allow, CancellationToken ct)
        {
            allow = allow ?? LanProtocol.IsLanAddress;
            var hits = await AskAsync<LanHostInfo>(routes, timeoutMs, -1,
                nonce => LanDiscoveryResponder.ListMagic.Concat(nonce).ToArray(),
                (nonce, r) =>
                {
                    var b = r.Buffer;
                    if (b.Length < LanDiscoveryResponder.ServerMinLength || !allow(r.RemoteEndPoint.Address)) return null;
                    if (!b.Take(9).SequenceEqual(LanDiscoveryResponder.ServerMagic)) return null;
                    int nameLen = b[13];
                    if (nameLen > LanDiscoveryResponder.ServerMaxName || b.Length != 14 + nameLen + LanDiscoveryResponder.ServerIdLength) return null;
                    int port = (b[9] << 8) | b[10];
                    if (port < 1024) return null;
                    return new LanHostInfo
                    {
                        Address = r.RemoteEndPoint.Address, Port = port, Busy = b[11] == 1, Waiting = b[12],
                        Name = LanProtocol.CleanName(Encoding.UTF8.GetString(b, 14, nameLen)),
                        Id = BitConverter.ToString(b, 14 + nameLen, LanDiscoveryResponder.ServerIdLength)
                    };
                }, h => h.Key, ct).ConfigureAwait(false);
            return hits.OrderBy(h => h.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(h => h.Address.ToString()).ToList();
        }
    }
}
