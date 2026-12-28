using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SWAT.Core;
using SWAT.Operations;
using Xunit;

namespace SWAT.Tests
{
    /// <summary>What the Fix Windows results say, and what "Fix now" offers.</summary>
    public class RepairFixTests
    {
        private static FeatureServices Services(TestHarness h, params string[] toolOutput)
        {
            h.Services.Process = new RuleProcess { Handler = (t, a) => Tuple.Create(0, toolOutput) };
            return h.Services;
        }

        [Fact]
        public void The_windows_image_is_repaired_before_the_system_files()
        {
            var order = RepairTools.RunOrder.ToList();
            Assert.True(order.IndexOf(DismCheckFeature.FeatureId) < order.IndexOf(DismRestoreFeature.FeatureId));
            Assert.True(order.IndexOf(DismRestoreFeature.FeatureId) < order.IndexOf(SfcFeature.FeatureId));
            Assert.Equal(new[] { DismRestoreFeature.FeatureId, SfcFeature.FeatureId }, RepairTools.FullRepair);
        }

        [Fact]
        public async Task System_files_that_could_not_be_repaired_offer_the_full_repair()
        {
            using (var h = new TestHarness())
            {
                var s = Services(h, "Windows Resource Protection found corrupt files but was unable to fix some of them.");
                var r = await new SfcFeature(s).ApplyAsync(null, CancellationToken.None);
                Assert.Equal(OperationStatus.Partial, r.Status);
                Assert.Equal(RepairTools.FullRepair, r.FixWith);
            }
        }

        [Theory]
        [InlineData("The component store cannot be repaired.")]
        [InlineData("The component store is not repairable.")]
        public async Task Damage_windows_cannot_repair_offers_no_button_and_says_what_to_do(string line)
        {
            using (var h = new TestHarness())
            {
                var r = await new DismCheckFeature(Services(h, line)).ApplyAsync(null, CancellationToken.None);
                Assert.Equal("Problem found", r.Label);
                Assert.Null(r.FixWith);
                Assert.Contains("in-place upgrade", r.Message);
            }
        }

        [Fact]
        public async Task A_pending_repair_is_reported_as_needing_a_restart()
        {
            using (var h = new TestHarness())
            {
                var s = Services(h, "There is a system repair pending which requires reboot to complete.");
                var r = await new SfcFeature(s).ApplyAsync(null, CancellationToken.None);
                Assert.Equal(OperationStatus.Failed, r.Status);
                Assert.Contains("Restart the PC", r.Message);
            }
        }

        [Fact]
        public async Task A_restore_point_already_made_today_lets_repairs_carry_on()
        {
            using (var h = new TestHarness())
            {
                var rp = new FakeRestorePoints { ActuallyCreate = false };
                rp.Points.Add(new RestorePointInfo { Sequence = 7, CreatedLocal = DateTime.Now.AddHours(-3), Description = "earlier" });
                h.Services.RestorePoints = rp;
                h.Os.Info.IsElevated = true;
                var b = await h.NewEngine().RunAsync(new System.Collections.Generic.List<IFeature> { new RestorePointCreateFeature(h.Services) }, null, CancellationToken.None);
                var op = b.Operations.Single();
                Assert.Equal(OperationStatus.Success, op.StatusValue);
                Assert.Equal("Already have one", op.Label);
                Assert.Contains("no new one was needed", op.Message);
            }
        }

        [Fact]
        public void The_label_and_fix_survive_the_trip_back_from_the_administrator_helper()
        {
            var sent = new OperationRecord { FeatureId = DismCheckFeature.FeatureId, Label = "Problem found", FixWith = RepairTools.FullRepair };
            var got = JsonFile.Deserialize<OperationRecord>(JsonFile.SerializeCompact(sent));
            Assert.Equal("Problem found", got.Label);
            Assert.Equal(RepairTools.FullRepair, got.FixWith);
        }
    }
}
