using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SWAT.Core;
using SWAT.Operations;
using Xunit;

namespace SWAT.Tests
{
    public class EngineAndRollbackTests
    {
        private static readonly RegistryTarget HideExt = new RegistryTarget(RegHive.CurrentUser,
            @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "HideFileExt");
        private static readonly RegistryTarget Hidden = new RegistryTarget(RegHive.CurrentUser,
            @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "Hidden");

        private static async Task<HistoryEntry> RunOne(TestHarness h, IFeature f)
        {
            var batch = await h.NewEngine().RunAsync(new List<IFeature> { f }, null, CancellationToken.None);
            var reg = new FeatureRegistry();
            reg.Register(f);
            var svc = new HistoryService(h.Store, reg, h.Os, NullLogger.Instance);
            return svc.List().First(e => e.Batch.BatchId == batch.BatchId);
        }

        [Fact]
        public async Task Apply_sets_value_and_verifies_independently()
        {
            using (var h = new TestHarness())
            {
                h.Registry.SeedDword(HideExt, 1);
                var f = new ShowFileExtensionsFeature(h.Services);
                var entry = await RunOne(h, f);

                Assert.Equal(OperationStatus.Success, entry.Operation.StatusValue);
                Assert.True(entry.Operation.VerificationRan);
                Assert.True(entry.Operation.VerificationPassed);
                Assert.Equal(0, h.Registry.ReadValue(HideExt).AsInt());
                Assert.Equal(1, h.Shell.Calls);
            }
        }

        [Fact]
        public async Task Applying_when_already_configured_is_skipped_and_writes_nothing()
        {
            using (var h = new TestHarness())
            {
                h.Registry.SeedDword(HideExt, 0);
                var entry = await RunOne(h, new ShowFileExtensionsFeature(h.Services));

                Assert.Equal(OperationStatus.Skipped, entry.Operation.StatusValue);
                Assert.Equal(0, h.Registry.WriteCount);
                Assert.Empty(entry.Operation.Before);
            }
        }

        [Fact]
        public async Task Rollback_restores_absent_value_and_removes_key_SWAT_created()
        {
            using (var h = new TestHarness())
            {
                // Neither the key nor the value exist: the exact original state is "absent".
                var f = new ShowHiddenFilesFeature(h.Services);
                var entry = await RunOne(h, f);
                Assert.Equal(OperationStatus.Success, entry.Operation.StatusValue);
                Assert.False(entry.Operation.Before[0].Exists);
                Assert.False(entry.Operation.Before[0].KeyExisted);
                Assert.Equal(1, h.Registry.ReadValue(Hidden).AsInt());

                var reg = new FeatureRegistry(); reg.Register(f);
                var svc = new HistoryService(h.Store, reg, h.Os, NullLogger.Instance);
                var result = await svc.RollbackAsync(entry, false, CancellationToken.None);

                Assert.Equal(OperationStatus.Success, result.Status);
                Assert.False(h.Registry.ReadValue(Hidden).Exists);
                Assert.False(h.Registry.KeyExists(Hidden));
            }
        }

        [Fact]
        public async Task Rollback_restores_previous_value_and_records_a_history_entry()
        {
            using (var h = new TestHarness())
            {
                h.Registry.SeedDword(Hidden, 2);
                var f = new ShowHiddenFilesFeature(h.Services);
                var entry = await RunOne(h, f);

                var reg = new FeatureRegistry(); reg.Register(f);
                var svc = new HistoryService(h.Store, reg, h.Os, NullLogger.Instance);
                var result = await svc.RollbackAsync(entry, false, CancellationToken.None);

                Assert.Equal(OperationStatus.Success, result.Status);
                Assert.Equal(2, h.Registry.ReadValue(Hidden).AsInt());

                var rows = svc.List();
                Assert.Contains(rows, r => r.Batch.Kind == "Rollback" && r.Operation.StatusValue == OperationStatus.Success);
                Assert.True(rows.First(r => r.Operation.OperationId == entry.Operation.OperationId).Operation.IsReverted);
            }
        }

        [Fact]
        public async Task Rollback_after_external_change_requires_confirmation()
        {
            using (var h = new TestHarness())
            {
                h.Registry.SeedDword(Hidden, 2);
                var f = new ShowHiddenFilesFeature(h.Services);
                var entry = await RunOne(h, f);

                // Another program changes the value after SWAT applied.
                h.Registry.SeedDword(Hidden, 99);

                var reg = new FeatureRegistry(); reg.Register(f);
                var svc = new HistoryService(h.Store, reg, h.Os, NullLogger.Instance);

                var preview = svc.PreviewRollback(entry);
                Assert.True(preview.CanRevert);
                Assert.Single(preview.Conflicts);

                var blocked = await svc.RollbackAsync(entry, false, CancellationToken.None);
                Assert.Equal(OperationStatus.Skipped, blocked.Status);
                Assert.Equal(99, h.Registry.ReadValue(Hidden).AsInt());

                var forced = await svc.RollbackAsync(entry, true, CancellationToken.None);
                Assert.Equal(OperationStatus.Success, forced.Status);
                Assert.Equal(2, h.Registry.ReadValue(Hidden).AsInt());
            }
        }

        [Fact]
        public async Task Access_failure_is_reported_and_remaining_operations_still_run()
        {
            using (var h = new TestHarness())
            {
                h.Registry.SeedDword(HideExt, 1);
                h.Registry.SeedDword(Hidden, 2);
                var failing = new ShowFileExtensionsFeature(h.Services);
                var ok = new StubFeature("TEST.OK");

                h.Registry.ThrowOnWrite = true;
                var batch = await h.NewEngine().RunAsync(new List<IFeature> { failing, ok }, null, CancellationToken.None);

                Assert.Equal(OperationStatus.Failed, batch.Operations[0].StatusValue);
                Assert.Contains("denied access", batch.Operations[0].Message, StringComparison.OrdinalIgnoreCase);
                Assert.Equal(OperationStatus.Success, batch.Operations[1].StatusValue);
                Assert.Equal(1, h.Registry.ReadValue(HideExt).AsInt()); // unchanged
            }
        }

        [Fact]
        public async Task Feature_needing_admin_is_skipped_when_not_elevated()
        {
            using (var h = new TestHarness())
            {
                var f = new StubFeature("TEST.ADMIN", needsAdmin: true);
                var batch = await h.NewEngine().RunAsync(new List<IFeature> { f }, null, CancellationToken.None);
                Assert.Equal(OperationStatus.Skipped, batch.Operations[0].StatusValue);
                Assert.Equal(0, f.ApplyCalls);
            }
        }

        [Fact]
        public async Task Unsupported_build_is_not_applied()
        {
            using (var h = new TestHarness())
            {
                h.Os.Info.Build = 19044; // older than Windows 10 22H2
                h.Registry.SeedDword(HideExt, 1);
                var entry = await RunOne(h, new ShowFileExtensionsFeature(h.Services));
                Assert.Equal(OperationStatus.Skipped, entry.Operation.StatusValue);
                Assert.Equal(1, h.Registry.ReadValue(HideExt).AsInt());
            }
        }

        [Fact]
        public async Task Policy_managed_setting_is_left_alone()
        {
            using (var h = new TestHarness())
            {
                h.Registry.SeedDword(HideExt, 1);
                h.Registry.SeedDword(new RegistryTarget(RegHive.LocalMachine,
                    @"Software\Microsoft\Windows\CurrentVersion\Policies\Explorer", "NoFolderOptions"), 1);
                var f = new ShowFileExtensionsFeature(h.Services);
                var d = await f.DetectAsync(CancellationToken.None);
                Assert.Equal(Availability.ManagedByPolicy, d.Availability);
                var entry = await RunOne(h, f);
                Assert.Equal(OperationStatus.Skipped, entry.Operation.StatusValue);
                Assert.Equal(1, h.Registry.ReadValue(HideExt).AsInt());
            }
        }

        [Fact]
        public async Task Cancelled_batch_marks_unstarted_operations_cancelled()
        {
            using (var h = new TestHarness())
            {
                var cts = new CancellationTokenSource();
                cts.Cancel();
                var f = new StubFeature("TEST.A");
                var batch = await h.NewEngine().RunAsync(new List<IFeature> { f }, null, cts.Token);
                Assert.Equal(OperationStatus.Cancelled, batch.Operations[0].StatusValue);
                Assert.Equal(0, f.ApplyCalls);
            }
        }

        [Fact]
        public async Task Verification_failure_is_never_reported_as_success()
        {
            using (var h = new TestHarness())
            {
                var f = new StubFeature("TEST.BADVERIFY") { VerifyPasses = false };
                var batch = await h.NewEngine().RunAsync(new List<IFeature> { f }, null, CancellationToken.None);
                Assert.Equal(OperationStatus.Failed, batch.Operations[0].StatusValue);
            }
        }

        [Fact]
        public async Task Only_one_batch_may_run_at_a_time()
        {
            using (var h = new TestHarness())
            {
                var gate = new ManualResetEventSlim(false);
                var slow = new StubFeature("TEST.SLOW") { Block = gate };
                var engine = h.NewEngine();
                var first = engine.RunAsync(new List<IFeature> { slow }, null, CancellationToken.None);
                await Task.Delay(200);
                Assert.True(engine.IsBusy);
                await Assert.ThrowsAsync<InvalidOperationException>(() =>
                    engine.RunAsync(new List<IFeature> { new StubFeature("TEST.B") }, null, CancellationToken.None));
                gate.Set();
                await first;
                Assert.False(engine.IsBusy);
            }
        }

        [Fact]
        public async Task Unfinished_journal_is_recovered_as_Interrupted_not_success()
        {
            using (var h = new TestHarness())
            {
                var batch = new BatchManifest { BatchId = HistoryStore.NewBatchId(), Kind = "Apply", StartedUtc = BatchManifest.Stamp(DateTime.UtcNow) };
                batch.Operations.Add(new OperationRecord { OperationId = "1", FeatureId = "X", FeatureName = "X", StatusValue = OperationStatus.Running });
                h.Store.Save(batch);

                Assert.Equal(1, h.Store.RecoverInterrupted());
                var loaded = h.Store.LoadAll().First();
                Assert.Equal(OperationStatus.Interrupted, loaded.Operations[0].StatusValue);
                await Task.CompletedTask;
            }
        }

        [Fact]
        public void Conflicting_and_missing_dependency_selections_are_reported()
        {
            var a = new StubFeature("A") { Conflicts = new[] { "B" } };
            var b = new StubFeature("B");
            var c = new StubFeature("C") { Dependencies = new[] { "Z" } };
            var problems = OperationEngine.ValidateSelection(new List<IFeature> { a, b, c });
            Assert.Equal(2, problems.Count);
        }

        [Fact]
        public void Manifest_round_trips_with_absent_values_and_types()
        {
            var t = new RegistryTarget(RegHive.CurrentUser, @"Software\X\Y\Z", "V");
            var op = new OperationRecord { OperationId = "1", FeatureId = "F", StatusValue = OperationStatus.Success };
            var absent = RegistryValueSnapshot.ForTarget(t);          // Exists=false, KeyExisted=false
            var bin = RegistryValueSnapshot.ForTarget(t);
            bin.Exists = true; bin.KeyExisted = true; bin.Kind = "Binary";
            bin.Data = RegistryValueSnapshot.EncodeBinary(new byte[] { 2, 0, 0, 0, 255 });
            op.Before.Add(absent);
            op.Before.Add(bin);

            var batch = new BatchManifest { BatchId = "b" };
            batch.Operations.Add(op);
            var json = JsonFile.Serialize(batch);
            var back = JsonFile.Deserialize<BatchManifest>(json);

            Assert.False(back.Operations[0].Before[0].Exists);
            Assert.False(back.Operations[0].Before[0].KeyExisted);
            Assert.Equal("Binary", back.Operations[0].Before[1].Kind);
            Assert.Equal(new byte[] { 2, 0, 0, 0, 255 }, RegistryValueSnapshot.DecodeBinary(back.Operations[0].Before[1].Data));
            Assert.NotNull(back.Operations[0].After); // lists are initialised on deserialisation
        }

        [Fact]
        public void Corrupt_and_newer_schema_manifests_are_counted_not_loaded()
        {
            using (var h = new TestHarness())
            {
                var ok = new BatchManifest { BatchId = HistoryStore.NewBatchId(), StartedUtc = BatchManifest.Stamp(DateTime.UtcNow) };
                h.Store.Save(ok);
                var badDir = Path.Combine(h.Paths.Backups, "corrupt");
                Directory.CreateDirectory(badDir);
                File.WriteAllText(Path.Combine(badDir, "manifest.json"), "{ not json");
                var newer = new BatchManifest { BatchId = "newer", SchemaVersion = 99 };
                h.Store.Save(newer);

                var all = h.Store.LoadAll();
                Assert.Single(all);
                Assert.Equal(2, h.Store.UnreadableCount);
            }
        }
    }

    /// <summary>Minimal feature used to test engine behaviour independent of Windows.</summary>
    public sealed class StubFeature : IFeature
    {
        public StubFeature(string id, bool needsAdmin = false)
        {
            Metadata = new FeatureMetadata
            {
                Id = id, Name = id, Kind = FeatureKind.Change, NeedsAdmin = needsAdmin,
                Category = FeatureCategory.Maintenance, MinBuild = 0, SupportedEditions = EditionClass.All
            };
        }

        public FeatureMetadata Metadata { get; private set; }
        public int ApplyCalls;
        public bool VerifyPasses = true;
        public ManualResetEventSlim Block;
        public string[] Conflicts { set { Metadata.Conflicts = value; } }
        public string[] Dependencies { set { Metadata.Dependencies = value; } }

        public Task<DetectResult> DetectAsync(CancellationToken ct)
        {
            return Task.FromResult(new DetectResult { Availability = Availability.Available, CurrentState = "before" });
        }
        public Task<PreviewResult> PreviewAsync(CancellationToken ct) { return Task.FromResult(new PreviewResult()); }
        public IReadOnlyList<RegistryTarget> GetRegistryTargets() { return new RegistryTarget[0]; }
        public Task<ApplyResult> ApplyAsync(IProgress<string> progress, CancellationToken ct)
        {
            ApplyCalls++;
            if (Block != null) Block.Wait();
            return Task.FromResult(new ApplyResult { Status = OperationStatus.Success, Message = "ok" });
        }
        public Task<VerifyResult> VerifyAsync(CancellationToken ct)
        {
            return Task.FromResult(VerifyPasses ? VerifyResult.Ok("ok") : VerifyResult.Fail("bad"));
        }
        public bool SupportsRevert { get { return false; } }
        public RevertPreview PreviewRevert(OperationRecord original) { return new RevertPreview(); }
        public Task<RevertResult> RevertAsync(OperationRecord original, bool force, CancellationToken ct)
        {
            return Task.FromResult(new RevertResult { Status = OperationStatus.Skipped });
        }
    }
}
