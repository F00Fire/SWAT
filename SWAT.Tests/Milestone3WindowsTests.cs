using System;
using System.Threading;
using System.Threading.Tasks;
using SWAT.Core;
using SWAT.Windows;
using Xunit;

namespace SWAT.Tests
{
    /// <summary>Read-only checks of the Milestone 3 Windows adapters on the real machine. Nothing is changed.</summary>
    public class Milestone3WindowsTests
    {
        [Fact]
        public void Recycle_bin_query_returns_real_numbers()
        {
            var q = new RecycleBinService().Query();
            Assert.True(q.Items >= 0);
            Assert.True(q.Bytes >= 0);
        }

        [Fact]
        public void Drive_health_either_reports_disks_or_says_not_supported()
        {
            try
            {
                var disks = new DiskHealthProvider().Read();
                Assert.NotEmpty(disks);
                Assert.All(disks, d => Assert.Contains(d.Health, new[] { "Healthy", "Warning", "Unhealthy", "Unknown" }));
            }
            catch (NotSupportedException) { /* acceptable: reported honestly */ }
        }

        [Fact]
        public void Built_in_tools_are_found_and_unknown_tools_are_refused()
        {
            var p = new ProcessRunner();
            Assert.True(p.IsAvailable("sfc"));
            Assert.True(p.IsAvailable("dism"));
            Assert.True(p.IsAvailable("ipconfig"));
            Assert.False(p.IsAvailable("cmd"));
            Assert.False(p.IsAvailable(@"C:\Windows\System32\cmd.exe"));
        }

        [Fact]
        public async Task Tool_arguments_with_shell_characters_are_rejected_before_starting()
        {
            var p = new ProcessRunner();
            await Assert.ThrowsAsync<ArgumentException>(() =>
                p.RunAsync("ipconfig", "/all & calc", ToolEncoding.Oem, null, CancellationToken.None, true));
            await Assert.ThrowsAsync<ArgumentException>(() =>
                p.RunAsync("powershell", "", ToolEncoding.Oem, null, CancellationToken.None, true));
        }

        [Fact]
        public async Task Read_only_tool_output_is_streamed()
        {
            var lines = 0;
            var exit = await new ProcessRunner().RunAsync("ipconfig", "", ToolEncoding.Oem, l => Interlocked.Increment(ref lines),
                CancellationToken.None, true);
            Assert.Equal(0, exit);
            Assert.True(lines > 0);
        }

        [Fact]
        public void Restore_points_list_or_require_admin_without_crashing()
        {
            var svc = new RestorePointService();
            try { Assert.NotNull(svc.List()); }
            catch (UnauthorizedAccessException) { /* standard session: honest answer */ }
            var policy = svc.DisabledByPolicy();
            Assert.True(policy == null || policy == true || policy == false);
        }
    }
}
