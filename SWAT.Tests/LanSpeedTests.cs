using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using SWAT.Operations;
using Xunit;
using Xunit.Abstractions;

namespace SWAT.Tests
{
    public class LanSpeedTests
    {
        private static readonly Func<IPAddress, bool> Any = a => true;
        private const int Ms = 300;

        private static LanSpeedServer NewServer(Func<IPAddress, bool> allow = null, int maxWrong = 3, int discovery = -1)
        {
            return new LanSpeedServer(allow ?? Any, maxWrong, discovery);
        }

        // ---------------------------------------------------------------- PIN and code

        [Fact]
        public void Pin_is_four_digits_and_varies()
        {
            var pins = Enumerable.Range(0, 200).Select(_ => LanProtocol.NewPin()).ToList();
            Assert.All(pins, p => Assert.Matches(@"^\d{4}$", p));
            Assert.True(pins.Distinct().Count() > 100, "PINs should look random");
        }

        [Theory]
        [InlineData("4821", null, 47615, "4821")]
        [InlineData(" 4821 ", null, 47615, "4821")]
        [InlineData("192.168.1.20-4821", "192.168.1.20", 47615, "4821")]
        [InlineData("192.168.1.20 4821", "192.168.1.20", 47615, "4821")]
        [InlineData("10.0.0.5:50000-0042", "10.0.0.5", 50000, "0042")]
        public void Codes_parse_with_or_without_an_address(string text, string ip, int port, string pin)
        {
            IPAddress a; int p; string pn, err;
            Assert.True(LanProtocol.TryParseCode(text, out a, out p, out pn, out err), err);
            Assert.Equal(ip, a == null ? null : a.ToString());
            Assert.Equal(port, p);
            Assert.Equal(pin, pn);
        }

        [Theory]
        [InlineData("")]
        [InlineData("123")]
        [InlineData("12345")]
        [InlineData("abcd")]
        [InlineData("192.168.1.20-123456")]
        [InlineData("192.168.1.20:80-4821")]
        [InlineData("999.1.1.1-4821")]
        [InlineData("host.example.com-4821")]
        public void Bad_codes_are_rejected_with_a_plain_message(string text)
        {
            IPAddress a; int p; string pn, err;
            Assert.False(LanProtocol.TryParseCode(text, out a, out p, out pn, out err));
            Assert.False(string.IsNullOrEmpty(err));
        }

        [Fact]
        public void Only_local_network_addresses_are_allowed()
        {
            foreach (var ok in new[] { "10.1.2.3", "172.16.0.1", "172.31.255.1", "192.168.0.9", "169.254.4.4", "::ffff:192.168.1.5" })
                Assert.True(LanProtocol.IsLanAddress(IPAddress.Parse(ok)), ok);
            foreach (var no in new[] { "8.8.8.8", "172.32.0.1", "172.15.0.1", "100.64.0.1", "127.0.0.1", "0.0.0.0", "2001:4860:4860::8888" })
                Assert.False(LanProtocol.IsLanAddress(IPAddress.Parse(no)), no);
            Assert.False(LanProtocol.IsLanAddress(null));
        }

        // ---------------------------------------------------------------- Full test over real sockets

        [Fact]
        public async Task A_full_test_gives_both_PCs_the_same_numbers()
        {
            var pin = LanProtocol.NewPin();
            var server = NewServer();
            var run = server.RunAsync(pin, 0, TimeSpan.FromSeconds(20), null, CancellationToken.None);
            var port = await server.Ready;

            var client = await LanSpeedClient.RunAsync(IPAddress.Loopback, port, pin, Ms, Any, null, CancellationToken.None);
            var served = await run;

            Assert.Equal(LanOutcome.Completed, served.Outcome);
            Assert.True(client.ToServerBytes > 0 && client.FromServerBytes > 0);
            Assert.True(client.ToServerMbps > 1 && client.FromServerMbps > 1, "loopback is fast; zero would mean nothing was measured");
            Assert.True(client.LatencyMinMs >= 0 && client.LatencyAvgMs >= client.LatencyMinMs);
            Assert.Equal(client.ToServerBytes, served.Result.ToServerBytes);
            Assert.Equal(client.FromServerBytes, served.Result.FromServerBytes);
            Assert.Equal(client.FromServerMs, served.Result.FromServerMs);
            Assert.InRange(client.ToServerMs, Ms - 100, Ms + 2000);
        }

        [Fact]
        public async Task The_server_stops_listening_after_one_test()
        {
            var pin = LanProtocol.NewPin();
            var server = NewServer();
            var run = server.RunAsync(pin, 0, TimeSpan.FromSeconds(20), null, CancellationToken.None);
            var port = await server.Ready;
            await LanSpeedClient.RunAsync(IPAddress.Loopback, port, pin, Ms, Any, null, CancellationToken.None);
            await run;
            await Assert.ThrowsAsync<LanSpeedException>(() => LanSpeedClient.RunAsync(IPAddress.Loopback, port, pin, Ms, Any, null, CancellationToken.None));
        }

        // ---------------------------------------------------------------- PIN checking

        [Fact]
        public async Task A_wrong_pin_is_refused_but_the_right_one_still_works_afterwards()
        {
            var server = NewServer();
            var run = server.RunAsync("4821", 0, TimeSpan.FromSeconds(20), null, CancellationToken.None);
            var port = await server.Ready;

            var ex = await Assert.ThrowsAsync<LanSpeedException>(() => LanSpeedClient.RunAsync(IPAddress.Loopback, port, "0000", Ms, Any, null, CancellationToken.None));
            Assert.Contains("code", ex.Message);

            var ok = await LanSpeedClient.RunAsync(IPAddress.Loopback, port, "4821", Ms, Any, null, CancellationToken.None);
            Assert.True(ok.ToServerBytes > 0);
            Assert.Equal(LanOutcome.Completed, (await run).Outcome);
        }

        [Fact]
        public async Task Three_wrong_pins_end_the_wait_and_close_the_door()
        {
            var server = NewServer();
            var run = server.RunAsync("4821", 0, TimeSpan.FromSeconds(20), null, CancellationToken.None);
            var port = await server.Ready;
            for (int i = 0; i < 3; i++)
                await Assert.ThrowsAsync<LanSpeedException>(() => LanSpeedClient.RunAsync(IPAddress.Loopback, port, "999" + i, Ms, Any, null, CancellationToken.None));
            var served = await run;
            Assert.Equal(LanOutcome.TooManyWrongCodes, served.Outcome);
            await Assert.ThrowsAsync<LanSpeedException>(() => LanSpeedClient.RunAsync(IPAddress.Loopback, port, "4821", Ms, Any, null, CancellationToken.None));
        }

        // ---------------------------------------------------------------- Safety

        [Fact]
        public async Task Connections_from_outside_the_local_network_are_ignored_and_not_counted_as_wrong_codes()
        {
            var server = NewServer(allow: a => false);
            var run = server.RunAsync("4821", 0, TimeSpan.FromMilliseconds(2500), null, CancellationToken.None);
            var port = await server.Ready;
            await Assert.ThrowsAsync<LanSpeedException>(() => LanSpeedClient.RunAsync(IPAddress.Loopback, port, "4821", Ms, Any, null, CancellationToken.None));
            Assert.Equal(LanOutcome.TimedOut, (await run).Outcome);
        }

        [Fact]
        public async Task The_client_refuses_to_test_against_an_internet_address()
        {
            var ex = await Assert.ThrowsAsync<LanSpeedException>(() => LanSpeedClient.RunAsync(IPAddress.Parse("8.8.8.8"), 47615, "4821", Ms, null, null, CancellationToken.None));
            Assert.Contains("local network", ex.Message);
        }

        [Fact]
        public async Task Garbage_connections_are_ignored_and_a_real_test_still_works()
        {
            var pin = "4821";
            var server = NewServer();
            var run = server.RunAsync(pin, 0, TimeSpan.FromSeconds(20), null, CancellationToken.None);
            var port = await server.Ready;
            using (var junk = new TcpClient())
            {
                await junk.ConnectAsync(IPAddress.Loopback, port);
                var bytes = System.Text.Encoding.ASCII.GetBytes("GET / HTTP/1.1\r\n\r\n");
                await junk.GetStream().WriteAsync(bytes, 0, bytes.Length);
            }
            var r = await LanSpeedClient.RunAsync(IPAddress.Loopback, port, pin, Ms, Any, null, CancellationToken.None);
            Assert.True(r.FromServerBytes > 0);
            Assert.Equal(LanOutcome.Completed, (await run).Outcome);
        }

        [Fact]
        public async Task A_peer_that_knows_the_pin_but_sends_an_absurd_duration_is_dropped()
        {
            var pin = "4821";
            var server = NewServer();
            var run = server.RunAsync(pin, 0, TimeSpan.FromSeconds(20), null, CancellationToken.None);
            var port = await server.Ready;
            using (var c = new TcpClient())
            {
                await c.ConnectAsync(IPAddress.Loopback, port);
                var s = c.GetStream();
                var magic = LanProtocol.MagicBytes;
                await s.WriteAsync(magic, 0, 8);
                var ns = new byte[16]; await LanProtocol.ReadExactAsync(s, ns, 16, CancellationToken.None);
                var nc = LanProtocol.RandomBytes(16);
                var send = nc.Concat(LanProtocol.Hmac(pin, ns, nc, "C")).ToArray();
                await s.WriteAsync(send, 0, send.Length);
                var ok = new byte[33]; await LanProtocol.ReadExactAsync(s, ok, 33, CancellationToken.None);
                Assert.Equal(1, ok[0]);
                var turn = new byte[5]; await LanProtocol.ReadExactAsync(s, turn, 5, CancellationToken.None);
                Assert.Equal((byte)'W', turn[0]);
                var bad = new byte[] { (byte)'U' }.Concat(LanProtocol.IntBE(int.MaxValue)).ToArray();
                await s.WriteAsync(bad, 0, bad.Length);
            }
            var served = await run;
            Assert.Equal(LanOutcome.Failed, served.Outcome);
        }

        [Fact]
        public async Task An_oversized_chunk_header_is_dropped()
        {
            var pin = "4821";
            var server = NewServer();
            var run = server.RunAsync(pin, 0, TimeSpan.FromSeconds(20), null, CancellationToken.None);
            var port = await server.Ready;
            using (var c = new TcpClient())
            {
                await c.ConnectAsync(IPAddress.Loopback, port);
                var s = c.GetStream();
                await s.WriteAsync(LanProtocol.MagicBytes, 0, 8);
                var ns = new byte[16]; await LanProtocol.ReadExactAsync(s, ns, 16, CancellationToken.None);
                var nc = LanProtocol.RandomBytes(16);
                var send = nc.Concat(LanProtocol.Hmac(pin, ns, nc, "C")).ToArray();
                await s.WriteAsync(send, 0, send.Length);
                var ok = new byte[33]; await LanProtocol.ReadExactAsync(s, ok, 33, CancellationToken.None);
                var turn = new byte[5]; await LanProtocol.ReadExactAsync(s, turn, 5, CancellationToken.None);
                var frame = new byte[] { (byte)'U' }.Concat(LanProtocol.IntBE(500)).Concat(LanProtocol.IntBE(LanProtocol.MaxChunk + 1)).ToArray();
                await s.WriteAsync(frame, 0, frame.Length);
            }
            Assert.Equal(LanOutcome.Failed, (await run).Outcome);
        }

        [Fact]
        public async Task The_client_detects_a_server_that_does_not_know_the_pin()
        {
            // An impostor that accepts any client response but cannot produce the server proof.
            var l = new TcpListener(IPAddress.Loopback, 0); l.Start();
            var port = ((IPEndPoint)l.LocalEndpoint).Port;
            var fake = Task.Run(async () =>
            {
                using (var c = await l.AcceptTcpClientAsync())
                {
                    var s = c.GetStream();
                    var m = new byte[8]; await LanProtocol.ReadExactAsync(s, m, 8, CancellationToken.None);
                    await s.WriteAsync(LanProtocol.RandomBytes(16), 0, 16);
                    var r = new byte[48]; await LanProtocol.ReadExactAsync(s, r, 48, CancellationToken.None);
                    await s.WriteAsync(new byte[] { 1 }.Concat(LanProtocol.RandomBytes(32)).ToArray(), 0, 33);
                    await Task.Delay(500);
                }
            });
            try
            {
                var ex = await Assert.ThrowsAsync<LanSpeedException>(() => LanSpeedClient.RunAsync(IPAddress.Loopback, port, "4821", Ms, Any, null, CancellationToken.None));
                Assert.Contains("isn't running", ex.Message);
            }
            finally { l.Stop(); await fake; }
        }

        // ---------------------------------------------------------------- Waiting, stopping, finding by PIN

        [Fact]
        public async Task Waiting_times_out_and_can_be_stopped()
        {
            var s1 = NewServer();
            var timed = await s1.RunAsync("4821", 0, TimeSpan.FromMilliseconds(300), null, CancellationToken.None);
            Assert.Equal(LanOutcome.TimedOut, timed.Outcome);

            var s2 = NewServer();
            var cts = new CancellationTokenSource();
            var run = s2.RunAsync("4821", 0, TimeSpan.FromSeconds(30), null, cts.Token);
            await s2.Ready;
            cts.CancelAfter(200);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            Assert.Equal(LanOutcome.Stopped, (await run).Outcome);
            Assert.True(sw.ElapsedMilliseconds < 3000);
        }

        [Fact]
        public async Task The_second_PC_finds_the_waiting_one_from_the_pin_alone()
        {
            var server = NewServer(discovery: 0);
            var run = server.RunAsync("4821", 0, TimeSpan.FromSeconds(20), null, CancellationToken.None);
            var port = await server.Ready;
            Assert.True(server.DiscoveryPort > 0);
            var routes = new[] { new LanRoute { BindTo = IPAddress.Loopback, SendTo = new IPEndPoint(IPAddress.Loopback, server.DiscoveryPort) } };

            var found = await LanDiscovery.FindAsync("4821", routes, 3000, Any, CancellationToken.None);
            Assert.NotNull(found);
            Assert.Equal(port, found.Port);

            var result = await LanSpeedClient.RunAsync(found.Address, found.Port, "4821", Ms, Any, null, CancellationToken.None);
            Assert.True(result.ToServerBytes > 0);
            Assert.Equal(LanOutcome.Completed, (await run).Outcome);
        }

        [Fact]
        public async Task A_PC_waiting_with_a_different_pin_is_not_found()
        {
            var server = NewServer(discovery: 0);
            var run = server.RunAsync("1111", 0, TimeSpan.FromSeconds(5), null, CancellationToken.None);
            await server.Ready;
            var routes = new[] { new LanRoute { BindTo = IPAddress.Loopback, SendTo = new IPEndPoint(IPAddress.Loopback, server.DiscoveryPort) } };
            Assert.Null(await LanDiscovery.FindAsync("2222", routes, 1500, Any, CancellationToken.None));
            await run;
        }

        [Fact]
        public async Task Discovery_ignores_askers_outside_the_local_network()
        {
            var server = NewServer(allow: a => false, discovery: 0);
            var run = server.RunAsync("4821", 0, TimeSpan.FromMilliseconds(2000), null, CancellationToken.None);
            await server.Ready;
            var routes = new[] { new LanRoute { BindTo = IPAddress.Loopback, SendTo = new IPEndPoint(IPAddress.Loopback, server.DiscoveryPort) } };
            Assert.Null(await LanDiscovery.FindAsync("4821", routes, 1200, Any, CancellationToken.None));
            await run;
        }

        [Fact]
        public async Task Discovery_rejects_replies_that_do_not_prove_the_pin()
        {
            // A fake responder that answers every hello with a made-up proof.
            var udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
            var port = ((IPEndPoint)udp.Client.LocalEndPoint).Port;
            var fake = Task.Run(async () =>
            {
                try
                {
                    while (true)
                    {
                        var r = await udp.ReceiveAsync();
                        var reply = System.Text.Encoding.ASCII.GetBytes("SWATHERE1").Concat(new byte[] { 0xB8, 0x01 }).Concat(LanProtocol.RandomBytes(32)).ToArray();
                        await udp.SendAsync(reply, reply.Length, r.RemoteEndPoint);
                    }
                }
                catch { }
            });
            var routes = new[] { new LanRoute { BindTo = IPAddress.Loopback, SendTo = new IPEndPoint(IPAddress.Loopback, port) } };
            Assert.Null(await LanDiscovery.FindAsync("4821", routes, 1500, Any, CancellationToken.None));
            udp.Close(); await fake;
        }
    }

    /// <summary>Reads this PC's network adapters only.</summary>
    public class LanSpeedWindowsTests
    {
        private readonly ITestOutputHelper _out;
        public LanSpeedWindowsTests(ITestOutputHelper o) { _out = o; }

        [Fact]
        public void Local_addresses_are_only_local_network_addresses()
        {
            var list = LanLocal.Find();
            _out.WriteLine(string.Join(" | ", list.Select(a => a.Address + " " + LanLocal.Describe(a) + (a.HasGateway ? " (router)" : ""))));
            Assert.All(list, a => Assert.True(LanProtocol.IsLanAddress(a.Address)));
            var routes = LanDiscovery.DefaultRoutes();
            _out.WriteLine("discovery routes: " + routes.Count);
            Assert.All(routes, r => Assert.True(LanProtocol.IsLanAddress(r.BindTo)));
        }
    }
}
