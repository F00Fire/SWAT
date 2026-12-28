using System.Linq;
using SWAT.Operations;
using Xunit;

namespace SWAT.Tests
{
    public class LanGradeTests
    {
        private const long Gig = 1000000000L;

        // mbps to / from the server over 5 s, delay in ms, adapter speeds on each PC.
        private static LanSpeedResult Result(double to, double from, double delay, long clientBps = Gig, long serverBps = Gig, bool clientWifi = false, bool serverWifi = false)
        {
            return new LanSpeedResult
            {
                ToServerBytes = (long)(to * 1e6 / 8 * 5), ToServerMs = 5000,
                FromServerBytes = (long)(from * 1e6 / 8 * 5), FromServerMs = 5000,
                LatencyAvgMs = delay, LatencyMinMs = delay / 2, RemoteAddress = "192.168.1.20",
                ClientLinkBps = clientBps, ServerLinkBps = serverBps, ClientWireless = clientWifi, ServerWireless = serverWifi
            };
        }

        [Fact]
        public void Gigabit_cable_at_full_speed_is_good()
        {
            var g = LanGrade.Rate(Result(940, 938, 0.4), false, false);
            Assert.Equal(LanGradeLevel.Good, g.Overall);
            Assert.Equal("Good", g.Title);
            Assert.Empty(g.Reasons);
            Assert.Equal(1000, g.ExpectedMbps);
        }

        [Fact]
        public void Half_speed_on_a_cable_is_fair_and_says_how_much()
        {
            var g = LanGrade.Rate(Result(500, 930, 0.5), false, false);
            Assert.Equal(LanGradeLevel.Fair, g.Overall);
            Assert.Equal(LanGradeLevel.Fair, g.ToServer);
            Assert.Equal(LanGradeLevel.Good, g.FromServer);
            Assert.Contains(g.Reasons, r => r.StartsWith("Speed to the other PC was 500 Mbit/s, about 50%"));
            Assert.Contains("other traffic", g.Summary);
        }

        [Fact]
        public void Very_slow_on_a_cable_is_poor_with_a_cable_tip()
        {
            var g = LanGrade.Rate(Result(200, 210, 0.5), false, false);
            Assert.Equal(LanGradeLevel.Poor, g.Overall);
            Assert.Contains(g.Reasons, r => r.Contains("network cables"));
        }

        [Fact]
        public void A_cable_that_dropped_to_100_Mbit_is_poor_even_when_the_test_fills_it()
        {
            var g = LanGrade.Rate(Result(94, 94, 0.5, serverBps: 100000000L), false, false);
            Assert.Equal(LanGradeLevel.Good, g.ToServer);
            Assert.Equal(LanGradeLevel.Poor, g.Overall);
            Assert.Contains(g.Reasons, r => r.StartsWith("The other PC's network cable connection is running at only 100 Mbit/s"));
            Assert.Equal(100, g.ExpectedMbps);
        }

        [Fact]
        public void Wifi_is_judged_against_about_half_its_reported_rate()
        {
            Assert.Equal(LanGradeLevel.Good, LanGrade.Rate(Result(450, 420, 4, clientBps: 866000000L, clientWifi: true), false, false).Overall);
            Assert.Equal(LanGradeLevel.Fair, LanGrade.Rate(Result(250, 260, 4, clientBps: 866000000L, clientWifi: true), false, false).Overall);
            var poor = LanGrade.Rate(Result(90, 100, 4, clientBps: 866000000L, clientWifi: true), false, false);
            Assert.Equal(LanGradeLevel.Poor, poor.Overall);
            Assert.Contains(poor.Reasons, r => r.Contains("Wi-Fi speed depends on the signal"));
            Assert.Contains("this PC, Wi-Fi", poor.LinkText);
        }

        [Theory]
        [InlineData(1.5, false, LanGradeLevel.Good)]
        [InlineData(5, false, LanGradeLevel.Fair)]
        [InlineData(15, false, LanGradeLevel.Poor)]
        [InlineData(8, true, LanGradeLevel.Good)]
        [InlineData(25, true, LanGradeLevel.Fair)]
        [InlineData(60, true, LanGradeLevel.Poor)]
        public void Delay_is_graded_more_gently_on_wifi(double delay, bool wifi, LanGradeLevel expected)
        {
            var g = LanGrade.Rate(Result(wifi ? 450 : 940, wifi ? 450 : 940, delay, serverBps: wifi ? 866000000L : Gig, serverWifi: wifi), false, false);
            Assert.Equal(expected, g.Delay);
            Assert.Equal(expected, g.Overall);
        }

        [Fact]
        public void Unknown_adapter_speeds_grade_only_the_delay_and_say_so()
        {
            var g = LanGrade.Rate(Result(300, 300, 1, clientBps: 0, serverBps: -1), false, false);
            Assert.Equal(LanGradeLevel.None, g.ToServer);
            Assert.Equal(LanGradeLevel.None, g.FromServer);
            Assert.Equal(LanGradeLevel.Good, g.Overall);
            Assert.Contains("only the delay was graded", g.LinkText);
        }

        [Fact]
        public void Same_pc_is_not_graded()
        {
            var g = LanGrade.Rate(Result(6000, 5000, 0.1), false, true);
            Assert.Equal(LanGradeLevel.None, g.Overall);
            Assert.Equal("Not graded", g.Title);
            Assert.Contains("never left it", g.Summary);
        }

        [Fact]
        public void Both_pcs_get_the_same_grade_with_the_wording_flipped()
        {
            var r = Result(500, 930, 0.5, serverBps: 2500000000L);
            var tester = LanGrade.Rate(r, false, false);
            var server = LanGrade.Rate(r, true, false);
            Assert.Equal(tester.Overall, server.Overall);
            Assert.Contains(tester.Reasons, x => x.StartsWith("Speed to the other PC was 500"));
            Assert.Contains(server.Reasons, x => x.StartsWith("Speed from the other PC was 500"));
            Assert.Contains("this PC", tester.LinkText);
            Assert.Contains("the other PC", server.LinkText);
        }

        [Theory]
        [InlineData(1000000000L, true, 1000000000L)]
        [InlineData(-1L, false, 0L)]
        [InlineData(2147483647L, false, 0L)]
        [InlineData(5000000000000L, false, 0L)]
        public void Adapter_speed_round_trips_and_nonsense_becomes_unknown(long bps, bool wifi, long expected)
        {
            var b = LanProtocol.LinkBytes(bps, wifi);
            Assert.Equal(9, b.Length);
            long got; bool gotWifi;
            LanProtocol.ReadLink(b, 0, out got, out gotWifi);
            Assert.Equal(expected, got);
            Assert.Equal(wifi, gotWifi);
        }
    }
}
