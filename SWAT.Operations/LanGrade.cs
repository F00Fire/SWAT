using System;
using System.Collections.Generic;
using System.Linq;

namespace SWAT.Operations
{
    public enum LanGradeLevel { None = 0, Good = 1, Fair = 2, Poor = 3 }

    /// <summary>
    /// Turns a LAN speed result into green / amber / red. The yardstick is the slower of the two network adapters, as
    /// Windows reports them on each PC. Both PCs get the same grade because both know both adapter speeds.
    /// </summary>
    public sealed class LanGrade
    {
        // Wired: a healthy single TCP stream gets 90%+ of the link; under 70% means something else is using it.
        public const double WiredGood = 0.70, WiredFair = 0.40;
        // Wi-Fi reports its best possible rate; real speed is usually around half of it.
        public const double WifiGood = 0.45, WifiFair = 0.20;
        // Average reply time, in milliseconds.
        public const double WiredDelayGood = 2, WiredDelayFair = 10, WifiDelayGood = 10, WifiDelayFair = 40;
        /// <summary>A wired adapter below this has usually dropped down from 1 Gbit/s (bad cable, plug or port).</summary>
        public const long FullWiredBps = 1000000000L;

        public LanGradeLevel Overall { get; private set; }
        public LanGradeLevel ToServer { get; private set; }
        public LanGradeLevel FromServer { get; private set; }
        public LanGradeLevel Delay { get; private set; }
        /// <summary>"Good", "Fair", "Poor" or "Not graded".</summary>
        public string Title { get; private set; }
        public string Summary { get; private set; }
        /// <summary>Why it isn't green, and what to try. Empty when it is.</summary>
        public List<string> Reasons { get; private set; }
        /// <summary>The slower adapter speed in Mbit/s; 0 when neither PC knew.</summary>
        public double ExpectedMbps { get; private set; }
        public bool Wireless { get; private set; }
        /// <summary>Which adapters were compared, worded for this PC.</summary>
        public string LinkText { get; private set; }

        public static string TitleFor(LanGradeLevel l)
        {
            return l == LanGradeLevel.Good ? "Good" : l == LanGradeLevel.Fair ? "Fair" : l == LanGradeLevel.Poor ? "Poor" : "Not graded";
        }

        private static LanGradeLevel Worst(params LanGradeLevel[] l) { return l.Length == 0 ? LanGradeLevel.None : l.Max(); }

        /// <param name="iAmServer">True on the PC that waited or is the server; only changes "this PC" / "the other PC".</param>
        /// <param name="samePc">Both ends were this PC, so nothing crossed the network and there's nothing to grade.</param>
        public static LanGrade Rate(LanSpeedResult r, bool iAmServer, bool samePc)
        {
            if (r == null) throw new ArgumentNullException("r");
            var g = new LanGrade { Reasons = new List<string>() };
            if (samePc)
            {
                g.Title = TitleFor(LanGradeLevel.None);
                g.Summary = "Both ends were this same PC, so the data never left it. This shows how fast S.W.A.T. can run here, not your network. Run it from another PC to test the network.";
                return g;
            }

            string clientName = iAmServer ? "the other PC" : "this PC", serverName = iAmServer ? "this PC" : "the other PC";
            var links = new[]
            {
                new { Who = clientName, Bps = LanProtocol.CleanLinkBps(r.ClientLinkBps), Wifi = r.ClientWireless },
                new { Who = serverName, Bps = LanProtocol.CleanLinkBps(r.ServerLinkBps), Wifi = r.ServerWireless },
            };
            var known = links.Where(l => l.Bps > 0).ToList();
            g.Wireless = links.Any(l => l.Wifi);
            bool strict = known.Count == 2 && !g.Wireless; // both known and both wired
            var slowest = known.OrderBy(l => l.Bps).FirstOrDefault();
            g.ExpectedMbps = slowest == null ? 0 : slowest.Bps / 1e6;

            // Speed in each direction against the slower adapter.
            double good = g.Wireless ? WifiGood : WiredGood, fair = g.Wireless ? WifiFair : WiredFair;
            Func<double, LanGradeLevel> speed = m =>
                g.ExpectedMbps <= 0 ? LanGradeLevel.None
                : m >= g.ExpectedMbps * good ? LanGradeLevel.Good
                : m >= g.ExpectedMbps * fair ? LanGradeLevel.Fair : LanGradeLevel.Poor;
            g.ToServer = speed(r.ToServerMbps);
            g.FromServer = speed(r.FromServerMbps);

            double dGood = strict ? WiredDelayGood : WifiDelayGood, dFair = strict ? WiredDelayFair : WifiDelayFair;
            g.Delay = r.LatencyAvgMs <= dGood ? LanGradeLevel.Good : r.LatencyAvgMs <= dFair ? LanGradeLevel.Fair : LanGradeLevel.Poor;

            // A wired adapter running below 1 Gbit/s has usually dropped its speed.
            var dropped = known.Where(l => !l.Wifi && l.Bps < FullWiredBps).ToList();
            var linkLevel = dropped.Count > 0 ? LanGradeLevel.Poor : LanGradeLevel.None;

            g.Overall = Worst(new[] { g.ToServer, g.FromServer, g.Delay, linkLevel }.Where(l => l != LanGradeLevel.None).ToArray());
            g.Title = TitleFor(g.Overall);

            // What was compared.
            if (slowest == null) g.LinkText = "Windows didn't report either network adapter's speed, so only the delay was graded.";
            else
            {
                g.LinkText = "Compared with " + LanLocal.SpeedText(slowest.Bps) + ", the " + (known.Count == 2 && known[0].Bps == known[1].Bps ? "speed both network adapters report" : "slower network adapter (" + slowest.Who + (slowest.Wifi ? ", Wi-Fi" : "") + ")") + ".";
                if (known.Count == 1) g.LinkText += " " + Cap(links.First(l => l.Bps <= 0).Who) + " didn't report its adapter speed.";
                if (g.Wireless) g.LinkText += " Wi-Fi reports its best possible rate; real speed is usually about half of it.";
            }

            // Why it isn't green.
            foreach (var d in dropped)
                g.Reasons.Add(Cap(d.Who) + "'s network cable connection is running at only " + LanLocal.SpeedText(d.Bps) + ". Most PCs and routers connect at 1 Gbit/s, so this usually means a damaged cable, a loose plug, or an old switch or router port. If your equipment only supports " + LanLocal.SpeedText(d.Bps) + ", this is expected.");
            string toLabel = iAmServer ? "Speed from the other PC" : "Speed to the other PC", fromLabel = iAmServer ? "Speed to the other PC" : "Speed from the other PC";
            if (g.ToServer >= LanGradeLevel.Fair) g.Reasons.Add(toLabel + " was " + r.ToServerMbps.ToString("N0") + " Mbit/s, about " + Pct(r.ToServerMbps, g.ExpectedMbps) + " of what the adapters allow.");
            if (g.FromServer >= LanGradeLevel.Fair) g.Reasons.Add(fromLabel + " was " + r.FromServerMbps.ToString("N0") + " Mbit/s, about " + Pct(r.FromServerMbps, g.ExpectedMbps) + " of what the adapters allow.");
            if (g.Delay >= LanGradeLevel.Fair) g.Reasons.Add("Replies took " + r.LatencyAvgMs.ToString("0.0") + " ms on average. On a " + (strict ? "wired" : "Wi-Fi") + " home network they usually take under " + dGood.ToString("0") + " ms.");
            bool slowSpeed = g.ToServer == LanGradeLevel.Poor || g.FromServer == LanGradeLevel.Poor;
            if (slowSpeed && g.Wireless) g.Reasons.Add("Wi-Fi speed depends on the signal. Moving closer to the router, or using a cable, usually helps.");
            else if (slowSpeed) g.Reasons.Add("Check the network cables and try another port on the router or switch.");

            switch (g.Overall)
            {
                case LanGradeLevel.Good: g.Summary = "This connection is running about as fast as it should."; break;
                case LanGradeLevel.Fair: g.Summary = "It works, but it's slower than it could be. This is often other traffic on the network, such as downloads, streaming, backups or updates. Try again in a few minutes."; break;
                case LanGradeLevel.Poor: g.Summary = "This connection is much slower than it should be."; break;
                default: g.Summary = "S.W.A.T. couldn't grade this result."; break;
            }
            return g;
        }

        private static string Pct(double m, double expected) { return expected <= 0 ? "?" : Math.Round(100 * m / expected).ToString("0") + "%"; }
        private static string Cap(string s) { return char.ToUpperInvariant(s[0]) + s.Substring(1); }
    }
}
