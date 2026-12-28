using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace SWAT.Operations
{
    /// <summary>A snapshot for the screen of the PC acting as a dedicated server.</summary>
    public sealed class LanDedicatedStatus
    {
        public bool Busy { get; set; }
        public string Active { get; set; }
        public int Waiting { get; set; }
        public int Completed { get; set; }
        /// <summary>Set only in the update that follows a finished test.</summary>
        public LanSpeedResult Finished { get; set; }
        public string Message { get; set; }
    }

    /// <summary>
    /// A PC that anyone on the local network can test against, with no code. It runs one test at a time. Other PCs wait
    /// in a line, in the order they arrived, and their test starts by itself when it is their turn. A PC that gives up
    /// or disappears leaves the line. It runs only while it is started and stops when told to.
    /// </summary>
    public sealed class LanDedicatedServer
    {
        private sealed class Ticket
        {
            public IPAddress Remote;
            public readonly TaskCompletionSource<bool> Go = new TaskCompletionSource<bool>();
        }

        private readonly Func<IPAddress, bool> _allow;
        private readonly int _maxQueue, _maxConnections, _maxPerAddress, _discoveryPort;
        private readonly Func<string> _name;
        private readonly TaskCompletionSource<int> _ready = new TaskCompletionSource<int>();
        private readonly object _lock = new object();
        private readonly List<Ticket> _queue = new List<Ticket>();
        private Ticket _active;
        private int _completed, _connections;

        public LanDedicatedServer(Func<IPAddress, bool> allow = null, int maxQueue = 20, int maxPerAddress = 2, int discoveryPort = LanProtocol.DefaultPort, Func<string> name = null)
        {
            _allow = allow ?? LanProtocol.IsLanAddress;
            _maxQueue = maxQueue;
            _maxPerAddress = maxPerAddress;
            _maxConnections = maxQueue + 10;
            _discoveryPort = discoveryPort;
            _name = name ?? (() => Environment.MachineName);
        }

        public Task<int> Ready { get { return _ready.Task; } }

        /// <summary>The UDP port that lets other PCs list this server, or -1 if it couldn't be opened (the usual port was busy).</summary>
        public int DiscoveryPort { get; private set; } = -1;

        public LanHostStatus CurrentStatus()
        {
            lock (_lock) { return new LanHostStatus { Name = _name(), Busy = _active != null, Waiting = _queue.Count }; }
        }

        private LanDedicatedStatus Snapshot(LanSpeedResult finished = null)
        {
            lock (_lock)
            {
                return new LanDedicatedStatus
                {
                    Busy = _active != null, Active = _active == null ? null : _active.Remote.ToString(),
                    Waiting = _queue.Count, Completed = _completed, Finished = finished
                };
            }
        }

        /// <summary>Tests ahead of this ticket, counting the one running. 0 means it is this ticket's turn.</summary>
        private int Ahead(Ticket t)
        {
            lock (_lock) { return t == _active ? 0 : _queue.IndexOf(t) + (_active != null ? 1 : 0); }
        }

        private Ticket Enqueue(IPAddress remote)
        {
            lock (_lock)
            {
                if (_queue.Count >= _maxQueue) return null;
                int same = _queue.Count(q => q.Remote.Equals(remote)) + (_active != null && _active.Remote.Equals(remote) ? 1 : 0);
                if (same >= _maxPerAddress) return null;
                var t = new Ticket { Remote = remote };
                _queue.Add(t);
                Grant();
                return t;
            }
        }

        private void Grant() // call with the lock held
        {
            if (_active == null && _queue.Count > 0)
            {
                _active = _queue[0];
                _queue.RemoveAt(0);
                _active.Go.TrySetResult(true);
            }
        }

        private void Release(Ticket t, bool completed)
        {
            lock (_lock)
            {
                if (_active == t) { _active = null; if (completed) _completed++; }
                else _queue.Remove(t);
                Grant();
            }
        }

        private static void KeepAlive(TcpClient c)
        {
            try
            {
                c.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
                var v = new byte[12];
                BitConverter.GetBytes(1).CopyTo(v, 0);
                BitConverter.GetBytes(5000).CopyTo(v, 4);
                BitConverter.GetBytes(2000).CopyTo(v, 8);
                c.Client.IOControl(IOControlCode.KeepAliveValues, v, null);
            }
            catch { }
        }

        /// <summary>Serves until cancelled. Returns once the listener has closed and the open connections have been dropped.</summary>
        public async Task RunAsync(int port, IProgress<LanDedicatedStatus> status, CancellationToken ct)
        {
            Action<LanSpeedResult> report = f => { if (status != null) status.Report(Snapshot(f)); };
            TcpListener listener;
            try
            {
                try { listener = new TcpListener(IPAddress.Any, port); listener.Start(16); }
                catch (SocketException) when (port != 0) { listener = new TcpListener(IPAddress.Any, 0); listener.Start(16); }
            }
            catch (Exception ex)
            {
                _ready.TrySetException(ex);
                if (status != null) status.Report(new LanDedicatedStatus { Message = "Windows wouldn't let S.W.A.T. act as a server (" + ex.Message + ")." });
                return;
            }

            int tcpPort = ((IPEndPoint)listener.LocalEndpoint).Port;
            var responder = _discoveryPort >= 0 ? LanDiscoveryResponder.TryStartDedicated(_discoveryPort, tcpPort, _allow, CurrentStatus) : null;
            if (responder != null) DiscoveryPort = responder.Port;
            _ready.TrySetResult(tcpPort);
            report(null);

            var handlers = new List<Task>();
            using (responder)
            using (var respCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
            using (ct.Register(() => { try { listener.Stop(); } catch { } }))
            {
                if (responder != null) { var respTask = responder.RunAsync(respCts.Token); }
                try
                {
                    while (!ct.IsCancellationRequested)
                    {
                        TcpClient c;
                        try { c = await listener.AcceptTcpClientAsync().ConfigureAwait(false); }
                        catch (Exception) { break; }
                        var h = HandleAsync(c, report, ct);
                        lock (handlers) { handlers.RemoveAll(x => x.IsCompleted); handlers.Add(h); }
                    }
                }
                finally
                {
                    respCts.Cancel();
                    try { listener.Stop(); } catch { }
                }
            }
            Task[] open; lock (handlers) open = handlers.ToArray();
            await Task.WhenAny(Task.WhenAll(open), Task.Delay(3000)).ConfigureAwait(false);
        }

        private async Task HandleAsync(TcpClient c, Action<LanSpeedResult> report, CancellationToken ct)
        {
            Ticket ticket = null;
            bool completed = false;
            if (Interlocked.Increment(ref _connections) > _maxConnections) { Interlocked.Decrement(ref _connections); LanProtocol.SafeClose(c); return; }
            try
            {
                using (c)
                {
                    c.NoDelay = true;
                    KeepAlive(c);
                    var remote = ((IPEndPoint)c.Client.RemoteEndPoint).Address;
                    if (!_allow(remote)) return;
                    // Open handshake: an empty key, so no code is needed. The client still checks it is talking to S.W.A.T.
                    if (await LanSpeedServer.HandshakeAsync(c, "", ct).ConfigureAwait(false) != LanSpeedServer.Handshake.Ok) return;

                    var s = c.GetStream();
                    ticket = Enqueue(remote);
                    if (ticket == null)
                    {
                        var full = LanProtocol.FullFrame();
                        await s.WriteAsync(full, 0, full.Length, ct).ConfigureAwait(false);
                        return;
                    }
                    report(null);

                    // Wait in line. Every second the server confirms the client is still there and tells it where it stands.
                    int last = -1;
                    var since = System.Diagnostics.Stopwatch.StartNew();
                    using (ct.Register(() => LanProtocol.SafeClose(c)))
                    {
                        while (true)
                        {
                            int ahead = Ahead(ticket);
                            if (ahead != last || since.ElapsedMilliseconds >= 1000)
                            {
                                var f = LanProtocol.WaitFrame(ahead);
                                await s.WriteAsync(f, 0, f.Length, ct).ConfigureAwait(false);
                                if (ahead != last) { last = ahead; report(null); }
                                since.Restart();
                            }
                            if (ahead == 0) break;
                            await Task.WhenAny(ticket.Go.Task, Task.Delay(1000, ct)).ConfigureAwait(false);
                            ct.ThrowIfCancellationRequested();
                        }
                    }

                    report(null);
                    var result = await LanSpeedServer.SessionAsync(c, ct).ConfigureAwait(false);
                    result.RemoteAddress = remote.ToString();
                    completed = true;
                    Release(ticket, true);
                    ticket = null;
                    report(result);
                }
            }
            catch (Exception) { /* the PC left the line or the test was interrupted: nothing to clean up but its place */ }
            finally
            {
                if (ticket != null) { Release(ticket, completed); report(null); }
                Interlocked.Decrement(ref _connections);
            }
        }
    }
}
