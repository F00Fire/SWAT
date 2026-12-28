using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SWAT.Core;
using SWAT.Operations;
using Xunit;

namespace SWAT.Tests
{
    /// <summary>Windows 10 22H2 support: what is offered there and what stays Windows 11 only.</summary>
    public class Windows10Tests
    {
        /// <summary>Things Windows 10 doesn't have. Anything added here is hidden from Windows 10 users.</summary>
        private static readonly string[] Windows11Only = { "EXP.CLASSIC_CONTEXT", "EXP.START_TASKBAR", "PRIV.START_RECS" };

        private const string Advanced = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";

        private static TestHarness Windows(int build)
        {
            var h = new TestHarness();
            h.Os.Info.Build = build;
            return h;
        }

        [Fact]
        public void No_tool_is_blocked_on_windows_10_except_windows_11_items()
        {
            using (var h = Windows(19045))
            {
                var os = h.Os.GetOsInfo();
                var all = FeatureCatalog.CreateDefault(h.Services).All;
                var blocked = all.Where(f => SupportEvaluator.CheckFeature(f.Metadata, os) != null).Select(f => f.Metadata.Id).ToList();
                Assert.All(blocked, id => Assert.Contains(id, Windows11Only));
                Assert.Contains(all, f => f.Metadata.Id == "NET.BT_REMOVE");
            }
        }

        [Fact]
        public async Task Only_the_windows_11_settings_are_hidden_on_windows_10()
        {
            using (var h = Windows(19045))
            {
                var hidden = new List<string>();
                foreach (var p in PreferenceCatalog.CreateStatic(h.Services))
                    if ((await p.DetectAsync(CancellationToken.None)).Availability == Availability.UnsupportedBuild) hidden.Add(p.Id);
                Assert.Equal(Windows11Only.OrderBy(x => x), hidden.OrderBy(x => x));
            }
        }

        [Fact]
        public async Task Settings_apply_on_windows_10()
        {
            using (var h = Windows(19045))
            {
                var hideExt = new RegistryTarget(RegHive.CurrentUser, Advanced, "HideFileExt");
                h.Registry.SeedDword(hideExt, 1);
                h.Registry.SeedDword(new RegistryTarget(RegHive.CurrentUser, ThemePreference.Key, "AppsUseLightTheme"), 1);
                var prefs = PreferenceCatalog.CreateStatic(h.Services);

                var show = prefs.Single(p => p.Id == "EXP.EXTENSIONS").CreateChange("on");
                Assert.Equal(Availability.Available, (await show.DetectAsync(CancellationToken.None)).Availability);
                await show.ApplyAsync(null, CancellationToken.None);
                Assert.Equal(0, h.Registry.ReadValue(hideExt).AsInt());

                var dark = prefs.Single(p => p.Id == "EXP.THEME").CreateChange("dark");
                Assert.Equal(Availability.Available, (await dark.DetectAsync(CancellationToken.None)).Availability);
            }
        }

        [Theory]
        [InlineData(19045, "Quick access")]
        [InlineData(26200, "Home")]
        public void File_explorer_start_page_is_named_for_the_windows_version(int build, string name)
        {
            using (var h = Windows(build))
            {
                var pref = PreferenceCatalog.CreateStatic(h.Services).Single(p => p.Id == "EXP.HOME");
                Assert.Equal(name, pref.Options.Single(o => o.Key == "home").Label);
            }
        }

        [Theory]
        [InlineData(19045, false)]
        [InlineData(26200, true)]
        public void The_recall_settings_link_is_only_offered_on_windows_11(int build, bool offered)
        {
            var link = PreferenceCatalog.Links.Single(l => l.Text == "Recall and AI features");
            Assert.Equal(offered, build >= link.MinBuild);
        }
    }
}
