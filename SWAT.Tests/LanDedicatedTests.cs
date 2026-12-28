using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using SWAT.Operations;
using Xunit;

namespace SWAT.Tests
{
    public class LanDedicatedTests
    {
        private static readonly Func<IPAddress, bool> Any = a => true;

        private sealed class Capture : IProgress<string>
        {
            public readonly List<string> Lines = new List<string>();
            public void Report(string v) { lock (Lines) Lines.Add(v); }
            public bool Has(string text) { lock (Lines) return Lines.Any(l => l.Contains(text)); }
        }

        private sealed class StatusCapture : IProgress<LanDedicatedStatus>
        {
            public readonly List<LanDedicatedStatus> All = new List<LanDedicatedStatus>();
            public void Report(LanDedicatedStatus s) { lock (All) All.Add(s); }
            public int Finished { get { lock (All) return All.Count(x => x.Finished != null); } }
            public int MaxWaiting { get { lock (All) return All.Count == 0 ? 0 : All.Max(x => x.Waiting); } }
        }

        private sealed class Running : IDisposable
        {
            public LanDedicatedServer Server;
            public Task Run;
            public int Port;
            public CancellationTokenSource Cts = new CancellationTokenSource();
            public StatusCapture Status = new StatusCapture();
            public void Dispose() { Cts.Cancel(); try { Run.Wait(5000); } catch { } }
        }

        private static async Task<Running> Start(int maxQueue = 20, int maxPerAddress = 10, int discovery = -1, Func<IPAddress, bool> allow = null, string name = "Test host")
        {
            var r = new Running { Server = new LanDedicatedServer(allow ?? Any, maxQueue, maxPerAddress, discovery, () => name) };
            r.Run = r.Server.RunAsync(0, r.Status, r.Cts.Token);
            r.Port = await r.Server.Ready;
            return r;
        }

        private static Task<LanSpeedResult> Test(int port, int ms, IProgress<string> say = null)
        {
            return LanSpeedClient.RunAsync(IPAddress.Loopback, port, "", ms, Any, say, CancellationToken.None);
        }

        [Fact]
        public async Task A_dedicated_server_needs_no_code_and_keeps_running_after_a_test()
        {
            using (var h = await Start())
            {
                var one = await Test(h.Port, 300);
                var two = await Test(h.Port, 300);
                Assert.True(one.ToServerBytes > 0 && one.FromServerBytes > 0);
                Assert.True(two.ToServerBytes > 0 && two.FromServerBytes > 0);
                await Task.Delay(300);
                Assert.Equal(2, h.Status.Finished);
                var done = h.Status.All.First(s => s.Finished != null).Finished;
                Assert.Equal(one.ToServerBytes, done.ToServerBytes);
                Assert.Equal(one.FromServerBytes, done.FromServerBytes);
            }
        }

        [Fact]
        public async Task A_client_that_arrives_while_busy_waits_and_then_tests_by_itself_in_order()
        {
            using (var h = await Start())
            {
                var order = new List<string>();
                var sayB = new Capture();
                var sayC = new Capture();
                var a = Test(h.Port, 900).ContinueWith(t => { lock (order) order.Add("A"); return t.Result; });
                await Task.Delay(300);
                var b = Test(h.Port, 300, sayB).ContinueWith(t => { lock (order) order.Add("B"); return t.Result; });
                await Task.Delay(300);
                var c = Test(h.Port, 300, sayC).ContinueWith(t => { lock (order) order.Add("C"); return t.Result; });

                var all = await Task.WhenAll(a, b, c);
                Assert.All(all, r => Assert.True(r.ToServerBytes > 0 && r.FromServerBytes > 0));
                Assert.Equal(new[] { "A", "B", "C" }, order.ToArray());
                Assert.True(sayB.Has("You're next"), "B should be told it is next");
                Assert.True(sayC.Has("2 tests ahead"), "C should see two tests ahead of it");
                Assert.True(h.Status.MaxWaiting >= 2);
            }
        }

        [Fact]
        public async Task A_client_that_gives_up_while_waiting_leaves_the_line_and_does_not_block_others()
        {
            using (var h = await Start())
            {
                var a = Test(h.Port, 1500);
                await Task.Delay(300);
                using (var gone = new TcpClient())
                {
                    await gone.ConnectAsync(IPAddress.Loopback, h.Port);
                    var s = gone.GetStream();
                    await s.WriteAsync(LanProtocol.MagicBytes, 0, 8);
                    var ns = new byte[16]; await LanProtocol.ReadExactAsync(s, ns, 16, CancellationToken.None);
                    var nc = LanProtocol.RandomBytes(16);
                    var send = nc.Concat(LanProtocol.Hmac("", ns, nc, "C")).ToArray();
                    await s.WriteAsync(send, 0, send.Length);
                    var ok = new byte[33]; await LanProtocol.ReadExactAsync(s, ok, 33, CancellationToken.None);
                    var wait = new byte[5]; await LanProtocol.ReadExactAsync(s, wait, 5, CancellationToken.None);
                    Assert.Equal((byte)'W', wait[0]);
                    Assert.Equal(1, LanProtocol.ReadIntBE(wait, 1));
                }
                var c = Test(h.Port, 300);
                await Task.WhenAll(a, c);
                await Task.Delay(300);
                Assert.Equal(0, h.Server.CurrentStatus().Waiting);
                Assert.False(h.Server.CurrentStatus().Busy);
                Assert.Equal(2, h.Status.Finished);
            }
        }

        [Fact]
        public async Task A_full_line_and_the_per_PC_limit_turn_people_away_politely()
        {
            using (var h = await Start(maxQueue: 2, maxPerAddress: 10))
            {
                var tasks = new List<Task<LanSpeedResult>> { Test(h.Port, 1200) };
                await Task.Delay(250); tasks.Add(Test(h.Port, 300));
                await Task.Delay(250); tasks.Add(Test(h.Port, 300));
                await Task.Delay(250);
                var ex = await Assert.ThrowsAsync<LanSpeedException>(() => Test(h.Port, 300));
                Assert.Contains("full", ex.Message);
                await Task.WhenAll(tasks);
            }
            using (var h = await Start(maxQueue: 5, maxPerAddress: 1))
            {
                var first = Test(h.Port, 1000);
                await Task.Delay(300);
                var ex = await Assert.ThrowsAsync<LanSpeedException>(() => Test(h.Port, 300));
                Assert.Contains("full", ex.Message);
                await first;
            }
        }

        [Fact]
        public async Task Outside_the_local_network_and_the_wrong_kind_of_host_are_refused()
        {
            using (var h = await Start(allow: a => false))
                await Assert.ThrowsAsync<LanSpeedException>(() => Test(h.Port, 300));

            using (var h = await Start())
            {
                var ex = await Assert.ThrowsAsync<LanSpeedException>(() => LanSpeedClient.RunAsync(IPAddress.Loopback, h.Port, "4821", 300, Any, null, CancellationToken.None));
                Assert.Contains("code", ex.Message);
                Assert.True((await Test(h.Port, 300)).ToServerBytes > 0, "a refused PC doesn't block the server");
            }

            var pin = new LanSpeedServer(Any, 3, -1);
            var run = pin.RunAsync("4821", 0, TimeSpan.FromSeconds(10), null, CancellationToken.None);
            var port = await pin.Ready;
            await Assert.ThrowsAsync<LanSpeedException>(() => Test(port, 300)); // open client against a PIN host
            Assert.True((await LanSpeedClient.RunAsync(IPAddress.Loopback, port, "4821", 300, Any, null, CancellationToken.None)).ToServerBytes > 0);
            Assert.Equal(LanOutcome.Completed, (await run).Outcome);
        }

        [Fact]
        public async Task Stopping_the_server_ends_waiting_clients_cleanly()
        {
            var h = await Start();
            var a = Test(h.Port, 3000);
            await Task.Delay(300);
            var b = Test(h.Port, 300);
            await Task.Delay(300);
            h.Cts.Cancel();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            await h.Run;
            Assert.True(sw.ElapsedMilliseconds < 5000);
            await Assert.ThrowsAsync<LanSpeedException>(() => b);
            try { await a; } catch (LanSpeedException) { }
            await Assert.ThrowsAsync<LanSpeedException>(() => Test(h.Port, 300));
        }

        // ---------------------------------------------------------------- Listing the servers

        private static LanRoute To(int udpPort) { return new LanRoute { BindTo = IPAddress.Loopback, SendTo = new IPEndPoint(IPAddress.Loopback, udpPort) }; }

        [Fact]
        public async Task Dedicated_servers_are_listed_with_name_state_and_queue_and_no_pin_is_needed()
        {
            using (var h = await Start(discovery: 0, name: "Studio PC"))
            {
                Assert.True(h.Server.DiscoveryPort > 0);
                var free = await LanDiscovery.BrowseAsync(new[] { To(h.Server.DiscoveryPort) }, 1500, Any, CancellationToken.None);
                var host = Assert.Single(free);
                Assert.Equal("Studio PC", host.Name);
                Assert.Equal(h.Port, host.Port);
                Assert.False(host.Busy);
                Assert.Contains("free", host.Detail);

                var running = Test(h.Port, 1500);
                await Task.Delay(300);
                var waiting = Test(h.Port, 300);
                await Task.Delay(300);
                var busy = (await LanDiscovery.BrowseAsync(new[] { To(h.Server.DiscoveryPort) }, 1500, Any, CancellationToken.None)).Single();
                Assert.True(busy.Busy);
                Assert.Equal(1, busy.Waiting);
                Assert.Contains("busy, 1 waiting", busy.Detail);
                await Task.WhenAll(running, waiting);
            }
        }

        [Fact]
        public async Task Several_servers_are_all_listed_so_the_person_can_choose()
        {
            using (var a = await Start(discovery: 0, name: "Alpha"))
            using (var b = await Start(discovery: 0, name: "Bravo"))
            {
                var list = await LanDiscovery.BrowseAsync(new[] { To(a.Server.DiscoveryPort), To(b.Server.DiscoveryPort) }, 1500, Any, CancellationToken.None);
                Assert.Equal(new[] { "Alpha", "Bravo" }, list.Select(x => x.Name).ToArray());
                Assert.NotEqual(list[0].Port, list[1].Port);
                var picked = list.Single(x => x.Name == "Bravo");
                Assert.True((await Test(picked.Port, 300)).ToServerBytes > 0);
            }
        }

        [Fact]
        public async Task One_server_seen_through_two_network_adapters_is_listed_once_using_the_first_adapter()
        {
            using (var h = await Start(discovery: 0, name: "Studio PC"))
            {
                // Two "adapters" (127.0.0.1 and 127.0.0.2) reach the same server, which answers from two different addresses.
                var routes = new[]
                {
                    new LanRoute { BindTo = IPAddress.Loopback, SendTo = new IPEndPoint(IPAddress.Loopback, h.Server.DiscoveryPort) },
                    new LanRoute { BindTo = IPAddress.Parse("127.0.0.2"), SendTo = new IPEndPoint(IPAddress.Parse("127.0.0.2"), h.Server.DiscoveryPort) }
                };
                var list = await LanDiscovery.BrowseAsync(routes, 1500, Any, CancellationToken.None);
                var only = Assert.Single(list);
                Assert.Equal("127.0.0.1", only.Address.ToString());
                Assert.False(string.IsNullOrEmpty(only.Id));
            }
            using (var a = await Start(discovery: 0, name: "Same name"))
            using (var b = await Start(discovery: 0, name: "Same name"))
            {
                // Two different servers that happen to share a name are both listed.
                var list = await LanDiscovery.BrowseAsync(new[] { To(a.Server.DiscoveryPort), To(b.Server.DiscoveryPort) }, 1500, Any, CancellationToken.None);
                Assert.Equal(2, list.Count);
                Assert.NotEqual(list[0].Id, list[1].Id);
            }
        }

        [Fact]
        public async Task A_dedicated_server_does_not_answer_pin_questions_and_a_pin_host_is_not_listed()
        {
            using (var d = await Start(discovery: 0))
                Assert.Null(await LanDiscovery.FindAsync("4821", new[] { To(d.Server.DiscoveryPort) }, 1200, Any, CancellationToken.None));

            var pin = new LanSpeedServer(Any, 3, 0);
            var run = pin.RunAsync("4821", 0, TimeSpan.FromSeconds(6), null, CancellationToken.None);
            await pin.Ready;
            Assert.Empty(await LanDiscovery.BrowseAsync(new[] { To(pin.DiscoveryPort) }, 1200, Any, CancellationToken.None));
            await run;
        }

        [Fact]
        public async Task Malformed_or_outside_answers_are_ignored_when_listing()
        {
            var udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
            var port = ((IPEndPoint)udp.Client.LocalEndPoint).Port;
            var magic = System.Text.Encoding.ASCII.GetBytes("SWATSRV01");
            var fake = Task.Run(async () =>
            {
                try
                {
                    while (true)
                    {
                        var r = await udp.ReceiveAsync();
                        var wrongLength = magic.Concat(new byte[] { 0xB8, 0x01, 0, 0, 20 }).Concat(new byte[] { 65, 66 }).ToArray();     // says 20 name bytes, has 2
                        var lowPort = magic.Concat(new byte[] { 0, 80, 0, 0, 1, 65 }).ToArray();                                       // port 80 isn't acceptable
                        var tooLong = magic.Concat(new byte[] { 0xB8, 0x01, 0, 0, 40 }).Concat(Enumerable.Repeat((byte)65, 40)).ToArray(); // name over 32
                        foreach (var bad in new[] { wrongLength, lowPort, tooLong, new byte[] { 1, 2, 3 } }) await udp.SendAsync(bad, bad.Length, r.RemoteEndPoint);
                    }
                }
                catch { }
            });
            Assert.Empty(await LanDiscovery.BrowseAsync(new[] { To(port) }, 1200, Any, CancellationToken.None));
            Assert.Empty(await LanDiscovery.BrowseAsync(new[] { To(port) }, 1200, a => false, CancellationToken.None));
            udp.Close(); await fake;
        }

        [Fact]
        public async Task Two_PIN_hosts_with_the_same_pin_are_both_found_so_the_person_can_choose()
        {
            var s1 = new LanSpeedServer(Any, 3, 0); var s2 = new LanSpeedServer(Any, 3, 0);
            var r1 = s1.RunAsync("4821", 0, TimeSpan.FromSeconds(8), null, CancellationToken.None);
            var r2 = s2.RunAsync("4821", 0, TimeSpan.FromSeconds(8), null, CancellationToken.None);
            var p1 = await s1.Ready; var p2 = await s2.Ready;
            var found = await LanDiscovery.FindAllAsync("4821", new[] { To(s1.DiscoveryPort), To(s2.DiscoveryPort) }, 3000, 800, Any, CancellationToken.None);
            Assert.Equal(new[] { Math.Min(p1, p2), Math.Max(p1, p2) }, found.Select(f => f.Port).OrderBy(x => x).ToArray());
            var one = await LanDiscovery.FindAllAsync("4821", new[] { To(s1.DiscoveryPort) }, 3000, 300, Any, CancellationToken.None);
            Assert.Single(one);
            await Task.WhenAll(r1.ContinueWith(_ => 0), r2.ContinueWith(_ => 0));
        }

        [Fact]
        public void Server_names_are_cleaned_before_they_are_shown_or_sent()
        {
            Assert.Equal("Studio-PC_2", LanProtocol.CleanName("Studio-PC_2"));
            Assert.Equal("Test server", LanProtocol.CleanName("<>"));
            Assert.Equal("Test server", LanProtocol.CleanName(null));
            Assert.Equal(32, LanProtocol.CleanName(new string('a', 100)).Length);
            Assert.DoesNotContain("<", LanProtocol.CleanName("a<b>c"));
        }
    }
}
