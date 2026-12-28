using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SWAT.Core;
using SWAT.Operations;
using SWAT.Windows;
using Xunit;
using Xunit.Abstractions;

namespace SWAT.Tests
{
    public class GroupingTests
    {
        private const string Bags = FolderGrouping.BagsKey;
        private const string Downloads = "{885A186E-A440-4ADA-812B-DB871B942259}";
        private const string Generic = "{5C4F28B5-F869-4E84-8E60-F11DB97C5CC7}";

        private static RegistryTarget Gv(string bag, string guid) { return new RegistryTarget(RegHive.CurrentUser, Bags + "\\" + bag + "\\Shell\\" + guid, "GroupView"); }
        private static RegistryTarget Other(string bag, string guid, string name) { return new RegistryTarget(RegHive.CurrentUser, Bags + "\\" + bag + "\\Shell\\" + guid, name); }

        private static void Seed(TestHarness h)
        {
            h.Registry.SeedDword(Gv("5", Downloads), 1);           // groups
            h.Registry.SeedDword(Other("5", Downloads, "Sort"), 7); // must never change
            h.Registry.SeedDword(Gv("6", Generic), 0);              // already not grouped
            h.Registry.SeedDword(Gv("7", Downloads), 1);            // groups
            h.Registry.SeedDword(Gv("not-a-number", Downloads), 1); // ignored: not a folder view
        }

        [Fact]
        public async Task Stop_grouping_changes_only_grouped_folders_and_templates_and_undo_is_exact()
        {
            using (var h = new TestHarness())
            {
                Seed(h);
                var pref = new GroupingPreference(h.Services, b => null);
                var st = await pref.DetectAsync(CancellationToken.None);
                Assert.Equal("off", st.CurrentKey);
                Assert.Contains("2 folders", st.CurrentLabel);
                Assert.True(pref.NeedsVisualCheck);

                var op = (await h.NewEngine().RunAsync(new List<IFeature> { pref.CreateChange("on") }, null, CancellationToken.None)).Operations.Single();
                Assert.Equal(OperationStatus.Success, op.StatusValue);
                Assert.True(op.VerificationPassed);
                Assert.Equal("Explorer", op.RestartNeeded);
                Assert.Equal(0, h.Registry.ReadValue(Gv("5", Downloads)).AsInt());
                Assert.Equal(0, h.Registry.ReadValue(Gv("7", Downloads)).AsInt());
                Assert.Equal(7, h.Registry.ReadValue(Other("5", Downloads, "Sort")).AsInt());
                Assert.Equal(1, h.Registry.ReadValue(Gv("not-a-number", Downloads)).AsInt());
                foreach (var g in FolderGrouping.Templates) Assert.Equal(0, h.Registry.ReadValue(FolderGrouping.TemplateTarget(g)).AsInt());
                Assert.Equal("on", (await pref.DetectAsync(CancellationToken.None)).CurrentKey);

                var reg = new FeatureRegistry();
                var hist = new HistoryService(h.Store, reg, h.Os, NullLogger.Instance, h.Registry);
                var rb = await hist.RollbackAsync(hist.List().First(e => e.Operation.OperationId == op.OperationId), false, CancellationToken.None);
                Assert.Equal(OperationStatus.Success, rb.Status);
                Assert.Equal(1, h.Registry.ReadValue(Gv("5", Downloads)).AsInt());
                Assert.Equal(1, h.Registry.ReadValue(Gv("7", Downloads)).AsInt());
                foreach (var g in FolderGrouping.Templates)
                {
                    var t = FolderGrouping.TemplateTarget(g);
                    Assert.False(h.Registry.ReadValue(t).Exists);
                    Assert.False(h.Registry.ReadValue(t).KeyExisted, "template keys SWAT created must be removed again");
                }
            }
        }

        [Fact]
        public async Task Applying_twice_is_idempotent_and_default_removes_only_the_template_values()
        {
            using (var h = new TestHarness())
            {
                Seed(h);
                var pref = new GroupingPreference(h.Services, b => null);
                await h.NewEngine().RunAsync(new List<IFeature> { pref.CreateChange("on") }, null, CancellationToken.None);
                var again = (await h.NewEngine().RunAsync(new List<IFeature> { pref.CreateChange("on") }, null, CancellationToken.None)).Operations.Single();
                Assert.Equal(OperationStatus.Skipped, again.StatusValue);

                var off = (await h.NewEngine().RunAsync(new List<IFeature> { pref.CreateChange("off") }, null, CancellationToken.None)).Operations.Single();
                Assert.Equal(OperationStatus.Success, off.StatusValue);
                Assert.False(h.Registry.ReadValue(FolderGrouping.TemplateTarget(Generic)).Exists);
                Assert.Equal(0, h.Registry.ReadValue(Gv("5", Downloads)).AsInt()); // folder views are only restored by Undo
                Assert.Equal("off", (await pref.DetectAsync(CancellationToken.None)).CurrentKey);
            }
        }

        [Fact]
        public async Task Partly_set_is_reported_and_a_failed_screen_check_makes_it_unavailable()
        {
            using (var h = new TestHarness())
            {
                h.Registry.SeedDword(FolderGrouping.TemplateTarget(Generic), 0);
                var pref = new GroupingPreference(h.Services, b => null);
                var st = await pref.DetectAsync(CancellationToken.None);
                Assert.Null(st.CurrentKey);
                Assert.Contains("Partly", st.CurrentLabel);

                var failed = new GroupingPreference(h.Services, b => false);
                Assert.Equal(Availability.UnsupportedBuild, (await failed.DetectAsync(CancellationToken.None)).Availability);

                h.Os.Info.Build = 19045; // Windows 10 22H2
                Assert.Equal(Availability.Available, (await new GroupingPreference(h.Services, b => null).DetectAsync(CancellationToken.None)).Availability);
                h.Os.Info.Build = 19044;
                Assert.Equal(Availability.UnsupportedBuild, (await new GroupingPreference(h.Services, b => null).DetectAsync(CancellationToken.None)).Availability);
            }
        }

        [Fact]
        public async Task Detect_and_state_checks_never_write()
        {
            using (var h = new TestHarness())
            {
                Seed(h);
                var pref = new GroupingPreference(h.Services, b => null);
                await pref.DetectAsync(CancellationToken.None);
                await new FolderGroupingFeature(h.Services, true).DetectAsync(CancellationToken.None);
                Assert.Equal(0, h.Registry.WriteCount);
            }
        }

        [Fact]
        public void Grouping_is_in_the_catalogue_once_under_Windows_appearance()
        {
            using (var h = new TestHarness())
            {
                h.Services.Process = new RuleProcess { Available = false };
                var all = PreferenceCatalog.CreateStatic(h.Services);
                var g = all.Where(p => p.Id == "EXP.GROUPING").ToList();
                Assert.Single(g);
                Assert.Equal(PreferenceGroups.Appearance, g[0].Group);
            }
        }
    }

    /// <summary>Reads the real PC's folder views. Read-only.</summary>
    public class GroupingWindowsTests
    {
        private readonly ITestOutputHelper _out;
        public GroupingWindowsTests(ITestOutputHelper o) { _out = o; }

        [Fact]
        public async Task Real_folder_views_are_read_without_changes()
        {
            var reg = new WindowsRegistry();
            bool truncated;
            var grouped = FolderGrouping.GroupedFolders(reg, CancellationToken.None, out truncated);
            _out.WriteLine("folders that group: " + grouped.Count + (truncated ? " (capped)" : ""));
            Assert.All(grouped, t => Assert.Equal("GroupView", t.Name));
            Assert.All(grouped, t => Assert.StartsWith(FolderGrouping.BagsKey, t.SubKey));
            var s = new FeatureServices { Registry = reg, Os = new OsInfoProvider(false), Shell = new NullShellNotifier() };
            var st = await new GroupingPreference(s, b => null).DetectAsync(CancellationToken.None);
            _out.WriteLine("state: " + st.Availability + " / " + (st.CurrentLabel ?? st.Reason));
            Assert.Equal(Availability.Available, st.Availability);
        }
    }
}
