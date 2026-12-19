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
    /// <summary>Read-only checks of the v1.4 adapters against the real PC. Nothing is changed.</summary>
    public class V14WindowsTests
    {
        private readonly ITestOutputHelper _out;
        public V14WindowsTests(ITestOutputHelper o) { _out = o; }

        private static FeatureServices Real()
        {
            return new FeatureServices { Registry = new WindowsRegistry(), Os = new OsInfoProvider(false), Process = new ProcessRunner(), Files = new FileInspector(), Shell = new NullShellNotifier() };
        }

        [Fact]
        public async Task Store_apps_list_from_windows()
        {
            var list = await Appx.ListAsync(new ProcessRunner(), CancellationToken.None);
            _out.WriteLine(list.Count + " packages; removable by SWAT: " + string.Join(", ", list.Where(BloatCatalog.IsRemovable).Select(a => a.Name)));
            Assert.NotEmpty(list);
            Assert.Contains(list, a => a.Name == "Microsoft.WindowsStore" || a.SignatureKind == "System");
            Assert.DoesNotContain(list.Where(BloatCatalog.IsRemovable), a => BloatCatalog.IsProtected(a.Name));
        }

        [Fact]
        public async Task Startup_tasks_list_from_windows()
        {
            var tasks = await ScheduledTasks.ListAsync(new ProcessRunner(), CancellationToken.None);
            _out.WriteLine(string.Join(" | ", tasks.Select(x => x.Path + "=" + x.State)));
            Assert.All(tasks, x => Assert.False(x.Path.StartsWith(@"\Microsoft\")));
        }

        [Fact]
        public void Power_plans_read_from_windows()
        {
            var plans = PowerPlans.Read(new ProcessRunner());
            _out.WriteLine(string.Join(" | ", plans.Select(x => x.Name + (x.Active ? "*" : ""))));
            Assert.NotEmpty(plans);
            Assert.Single(plans, x => x.Active);
        }

        [Fact]
        public async Task Services_and_permissions_read_from_windows()
        {
            var s = await new ServicesInfoFeature(Real()).DetectAsync(CancellationToken.None);
            var p = await new PermissionsInfoFeature(Real()).DetectAsync(CancellationToken.None);
            _out.WriteLine(s.CurrentState + " / " + string.Join("; ", p.Details.Select(d => d.Group + " " + d.Label + "=" + d.Value)));
            Assert.Equal(Availability.Available, s.Availability);
            Assert.Equal(9, p.Details.Count);
        }

        [Fact]
        public void Browsers_and_resources_read_from_windows()
        {
            var b = BrowserLocator.Find(System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData));
            var r = ResourceSampler.Take(CancellationToken.None);
            _out.WriteLine(string.Join(", ", b.Select(x => x.Name + " (" + x.CacheRoots.Count + " folders)")) + " | CPU " + r.CpuPercent + "% RAM " + r.TotalRam);
            Assert.True(r.TotalRam > 0);
            Assert.All(b, x => Assert.All(x.CacheRoots, c => Assert.Contains("ache", c)));
        }

        [Fact]
        public async Task Reminder_status_reads_without_changing_anything()
        {
            var st = await MaintenanceReminder.StatusAsync(new ProcessRunner(), CancellationToken.None);
            _out.WriteLine("Reminder: " + st);
            Assert.True(st == "OFF" || st.StartsWith("ON|"));
        }
    }
}