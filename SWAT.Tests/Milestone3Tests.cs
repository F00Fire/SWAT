using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SWAT.Core;
using SWAT.Operations;
using Xunit;

namespace SWAT.Tests
{
    public sealed class FakeProcess : IProcessRunner
    {
        public bool Available = true;
        public int ExitCode;
        public string[] Lines = new string[0];
        public string LastTool, LastArgs;
        public bool? LastKillOnCancel;
        public bool IsAvailable(string tool) { return Available; }
        public Task<int> RunAsync(string tool, string arguments, ToolEncoding enc, Action<string> onLine, CancellationToken ct, bool killOnCancel)
        {
            LastTool = tool; LastArgs = arguments; LastKillOnCancel = killOnCancel;
            foreach (var l in Lines) onLine(l);
            return Task.FromResult(ExitCode);
        }
    }

    public sealed class FakeRestorePoints : IRestorePointService
    {
        public List<RestorePointInfo> Points = new List<RestorePointInfo>();
        public uint CreateResult;
        public bool ActuallyCreate = true;
        public bool NeedsAdmin;
        public bool? Policy = false;
        public int Created;
        public IReadOnlyList<RestorePointInfo> List()
        {
            if (NeedsAdmin) throw new UnauthorizedAccessException();
            return Points.ToList();
        }
        public uint Create(string d)
        {
            Created++;
            if (CreateResult == 0 && ActuallyCreate)
                Points.Add(new RestorePointInfo { Sequence = (Points.Count == 0 ? 0 : Points.Max(p => p.Sequence)) + 1, Description = d, CreatedLocal = DateTime.Now });
            return CreateResult;
        }
        public bool? DisabledByPolicy() { return Policy; }
    }

    public sealed class FakeRecycleBin : IRecycleBin
    {
        public long Items = 5, Bytes = 5000;
        public int EmptyResult;
        public RecycleBinInfo Query() { return new RecycleBinInfo { Items = Items, Bytes = Bytes }; }
        public int Empty() { if (EmptyResult == 0) { Items = 0; Bytes = 0; } return EmptyResult; }
    }

    public class Milestone3Tests
    {
        private static FeatureServices Svc(TestHarness h)
        {
            h.Services.Process = new FakeProcess();
            h.Services.RestorePoints = new FakeRestorePoints();
            h.Services.RecycleBin = new FakeRecycleBin();
            return h.Services;
        }

        // ---------------------------------------------------------------- Elevation protocol

        private static List<PipeMessage> RunWorker(FeatureRegistry reg, TestHarness h, IList<string> ids, bool restore, bool cont, out int exit)
        {
            var name = "SWAT-" + Guid.NewGuid().ToString("N");
            var messages = new List<PipeMessage>();
            using (var server = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous))
            {
                int code = -1;
                var worker = Task.Run(() =>
                {
                    using (var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous))
                    {
                        client.Connect(5000);
                        code = ElevatedWorker.RunCore(client, ids, restore, cont, reg, h.Os, h.Registry, NullLogger.Instance);
                    }
                });
                server.WaitForConnection();
                var reader = new StreamReader(server, Encoding.UTF8);
                string line;
                while ((line = reader.ReadLine()) != null) messages.Add(JsonFile.Deserialize<PipeMessage>(line));
                worker.Wait(10000);
                exit = code;
            }
            return messages;
        }

        [Fact]
        public void Worker_runs_admin_feature_and_streams_progress_journal_and_done()
        {
            using (var h = new TestHarness())
            {
                h.Os.Info.IsElevated = true;
                var reg = new FeatureRegistry();
                var f = new StubFeature("TEST.ADMIN", needsAdmin: true);
                reg.Register(f);

                int exit;
                var msgs = RunWorker(reg, h, new[] { "TEST.ADMIN" }, false, false, out exit);

                Assert.Equal(0, exit);
                Assert.Equal(1, f.ApplyCalls);
                Assert.Contains(msgs, m => m.Type == PipeMessage.Progress && m.FeatureId == "TEST.ADMIN");
                Assert.Contains(msgs, m => m.Type == PipeMessage.Done);
                var last = msgs.Last(m => m.Type == PipeMessage.Batch);
                var batch = JsonFile.Deserialize<BatchManifest>(last.Json);
                Assert.Equal(OperationStatus.Success, batch.Operations[0].StatusValue);
                Assert.True(batch.Elevated);
            }
        }

        [Fact]
        public void Worker_refuses_when_not_elevated_and_runs_nothing()
        {
            using (var h = new TestHarness())
            {
                h.Os.Info.IsElevated = false;
                var reg = new FeatureRegistry();
                var f = new StubFeature("TEST.ADMIN", needsAdmin: true);
                reg.Register(f);
                int exit;
                var msgs = RunWorker(reg, h, new[] { "TEST.ADMIN" }, false, false, out exit);
                Assert.Equal(2, exit);
                Assert.Equal(0, f.ApplyCalls);
                Assert.Contains(msgs, m => m.Type == PipeMessage.Error);
            }
        }

        [Fact]
        public void Worker_refuses_features_that_do_not_need_administrator_rights()
        {
            using (var h = new TestHarness())
            {
                h.Os.Info.IsElevated = true;
                var reg = new FeatureRegistry();
                var normal = new StubFeature("TEST.NORMAL");
                reg.Register(normal);
                int exit;
                RunWorker(reg, h, new[] { "TEST.NORMAL" }, false, false, out exit);
                Assert.Equal(3, exit);
                Assert.Equal(0, normal.ApplyCalls);
            }
        }

        [Fact]
        public void Worker_refuses_unknown_and_malformed_ids()
        {
            using (var h = new TestHarness())
            {
                h.Os.Info.IsElevated = true;
                var reg = new FeatureRegistry();
                int exit;
                RunWorker(reg, h, new[] { "NOPE.NOPE" }, false, false, out exit);
                Assert.Equal(3, exit);
                RunWorker(reg, h, new[] { "calc.exe & whoami" }, false, false, out exit);
                Assert.Equal(3, exit);
            }
        }

        [Fact]
        public void Elevation_rules_validate_pipe_names_ids_and_worker_arguments()
        {
            Assert.Matches(ElevationRules.PipeName, "SWAT-" + new string('a', 32));
            Assert.DoesNotMatch(ElevationRules.PipeName, @"SWAT-..\evil");
            Assert.DoesNotMatch(ElevationRules.PipeName, "SWAT-" + new string('a', 31));
            Assert.Matches(ElevationRules.FeatureId, "REPAIR.DISM_CHECK");
            Assert.DoesNotMatch(ElevationRules.FeatureId, "repair; calc");
            Assert.True(ElevatedWorker.IsWorkerInvocation(new[] { "--worker", "x", "A.B" }));
            Assert.False(ElevatedWorker.IsWorkerInvocation(new[] { "--worker" }));
            Assert.False(ElevatedWorker.IsWorkerInvocation(new string[0]));
        }

        [Fact]
        public void Worker_entry_rejects_bad_pipe_name_without_connecting()
        {
            using (var h = new TestHarness())
            {
                var code = ElevatedWorker.Run(new[] { "--worker", "not-a-pipe", "A.B" }, new FeatureRegistry(), h.Os, h.Registry, NullLogger.Instance);
                Assert.Equal(64, code);
            }
        }

        // ---------------------------------------------------------------- Restore point stage

        [Fact]
        public async Task Failed_restore_point_stops_the_batch_before_anything_changes()
        {
            using (var h = new TestHarness())
            {
                h.Os.Info.IsElevated = true;
                var rp = new FailingRestore();
                var repair = new SystemAlteringStub("TEST.REPAIR");
                var batch = await h.NewEngine().RunAsync(new List<IFeature> { repair }, null, CancellationToken.None,
                    new RunOptions { RestorePointFeature = rp });
                Assert.Equal(OperationStatus.Failed, batch.Operations[0].StatusValue);
                Assert.Equal(OperationStatus.Skipped, batch.Operations[1].StatusValue);
                Assert.Equal(0, repair.ApplyCalls);
            }
        }

        [Fact]
        public async Task User_can_choose_to_continue_without_a_restore_point()
        {
            using (var h = new TestHarness())
            {
                h.Os.Info.IsElevated = true;
                var repair = new SystemAlteringStub("TEST.REPAIR");
                var batch = await h.NewEngine().RunAsync(new List<IFeature> { repair }, null, CancellationToken.None,
                    new RunOptions { RestorePointFeature = new FailingRestore(), ContinueWithoutRestorePoint = true });
                Assert.Equal(OperationStatus.Failed, batch.Operations[0].StatusValue);
                Assert.Equal(OperationStatus.Success, batch.Operations[1].StatusValue);
                Assert.Equal(1, repair.ApplyCalls);
            }
        }

        [Fact]
        public async Task Restore_point_runs_first_and_only_for_system_altering_batches()
        {
            using (var h = new TestHarness())
            {
                h.Os.Info.IsElevated = true;
                var rp = new StubFeature("SYS.RESTORE_CREATE", true);
                var alter = new SystemAlteringStub("TEST.REPAIR");
                var b1 = await h.NewEngine().RunAsync(new List<IFeature> { alter }, null, CancellationToken.None, new RunOptions { RestorePointFeature = rp });
                Assert.Equal("SYS.RESTORE_CREATE", b1.Operations[0].FeatureId);
                Assert.Equal(2, b1.Operations.Count);

                var harmless = new StubFeature("TEST.HARMLESS");
                var rp2 = new StubFeature("SYS.RESTORE_CREATE", true);
                var b2 = await h.NewEngine().RunAsync(new List<IFeature> { harmless }, null, CancellationToken.None, new RunOptions { RestorePointFeature = rp2 });
                Assert.Single(b2.Operations);
                Assert.Equal(0, rp2.ApplyCalls);
            }
        }

        private sealed class FailingRestore : IFeature
        {
            public FeatureMetadata Metadata { get; } = new FeatureMetadata { Id = "SYS.RESTORE_CREATE", Name = "Restore point", Kind = FeatureKind.Change, NeedsAdmin = true, MinBuild = 0, SupportedEditions = EditionClass.All, Category = FeatureCategory.Maintenance };
            public Task<DetectResult> DetectAsync(CancellationToken ct) { return Task.FromResult(new DetectResult { Availability = Availability.Available }); }
            public Task<PreviewResult> PreviewAsync(CancellationToken ct) { return Task.FromResult(new PreviewResult()); }
            public IReadOnlyList<RegistryTarget> GetRegistryTargets() { return new RegistryTarget[0]; }
            public Task<ApplyResult> ApplyAsync(IProgress<string> p, CancellationToken ct) { return Task.FromResult(new ApplyResult { Status = OperationStatus.Failed, Message = "throttled." }); }
            public Task<VerifyResult> VerifyAsync(CancellationToken ct) { return Task.FromResult(VerifyResult.Ok("")); }
            public bool SupportsRevert { get { return false; } }
            public RevertPreview PreviewRevert(OperationRecord o) { return new RevertPreview(); }
            public Task<RevertResult> RevertAsync(OperationRecord o, bool f, CancellationToken ct) { return Task.FromResult(new RevertResult()); }
        }

        private sealed class SystemAlteringStub : IFeature
        {
            public SystemAlteringStub(string id)
            {
                Metadata = new FeatureMetadata { Id = id, Name = id, Kind = FeatureKind.Change, NeedsAdmin = true, Risk = RiskTier.Advanced, MinBuild = 0, SupportedEditions = EditionClass.All, Category = FeatureCategory.Repairs };
            }
            public FeatureMetadata Metadata { get; private set; }
            public int ApplyCalls;
            public Task<DetectResult> DetectAsync(CancellationToken ct) { return Task.FromResult(new DetectResult { Availability = Availability.Available }); }
            public Task<PreviewResult> PreviewAsync(CancellationToken ct) { return Task.FromResult(new PreviewResult()); }
            public IReadOnlyList<RegistryTarget> GetRegistryTargets() { return new RegistryTarget[0]; }
            public Task<ApplyResult> ApplyAsync(IProgress<string> p, CancellationToken ct) { ApplyCalls++; return Task.FromResult(new ApplyResult { Status = OperationStatus.Success, Message = "ok" }); }
            public Task<VerifyResult> VerifyAsync(CancellationToken ct) { return Task.FromResult(VerifyResult.Ok("ok")); }
            public bool SupportsRevert { get { return false; } }
            public RevertPreview PreviewRevert(OperationRecord o) { return new RevertPreview(); }
            public Task<RevertResult> RevertAsync(OperationRecord o, bool f, CancellationToken ct) { return Task.FromResult(new RevertResult()); }
        }

        [Fact]
        public async Task Restore_point_feature_reports_success_only_when_a_new_point_exists()
        {
            using (var h = new TestHarness())
            {
                var s = Svc(h);
                var rp = (FakeRestorePoints)s.RestorePoints;
                h.Os.Info.IsElevated = true;

                var ok = await h.NewEngine().RunAsync(new List<IFeature> { new RestorePointCreateFeature(s) }, null, CancellationToken.None);
                Assert.Equal(OperationStatus.Success, ok.Operations[0].StatusValue);
                Assert.True(ok.Operations[0].VerificationPassed);

                rp.ActuallyCreate = false; // Windows says OK but makes nothing, and the last one is old
                foreach (var point in rp.Points) point.CreatedLocal = DateTime.Now.AddDays(-2);
                var skipped = await h.NewEngine().RunAsync(new List<IFeature> { new RestorePointCreateFeature(s) }, null, CancellationToken.None);
                Assert.Equal(OperationStatus.Failed, skipped.Operations[0].StatusValue);
                Assert.Contains("24 hours", skipped.Operations[0].Message);

                rp.CreateResult = 5;
                var refused = await h.NewEngine().RunAsync(new List<IFeature> { new RestorePointCreateFeature(s) }, null, CancellationToken.None);
                Assert.Equal(OperationStatus.Failed, refused.Operations[0].StatusValue);
            }
        }

        [Fact]
        public async Task Restore_point_policy_and_admin_gate()
        {
            using (var h = new TestHarness())
            {
                var s = Svc(h);
                ((FakeRestorePoints)s.RestorePoints).Policy = true;
                var d = await new RestorePointCreateFeature(s).DetectAsync(CancellationToken.None);
                Assert.Equal(Availability.ManagedByPolicy, d.Availability);

                ((FakeRestorePoints)s.RestorePoints).Policy = false;
                h.Os.Info.IsElevated = false;
                var b = await h.NewEngine().RunAsync(new List<IFeature> { new RestorePointCreateFeature(s) }, null, CancellationToken.None);
                Assert.Equal(OperationStatus.Skipped, b.Operations[0].StatusValue);
                Assert.Equal(0, ((FakeRestorePoints)s.RestorePoints).Created);
            }
        }

        [Fact]
        public async Task Restore_status_without_admin_says_it_cannot_list_instead_of_guessing()
        {
            using (var h = new TestHarness())
            {
                var s = Svc(h);
                ((FakeRestorePoints)s.RestorePoints).NeedsAdmin = true;
                var d = await new RestoreStatusFeature(s).DetectAsync(CancellationToken.None);
                Assert.Contains("administrator", d.CurrentState);
                Assert.DoesNotContain(d.Details, x => x.Label == "Restore points found" && x.Value == "0");
            }
        }

        // ---------------------------------------------------------------- Repairs

        private static async Task<ApplyResult> Apply(IFeature f)
        {
            var r = await f.ApplyAsync(null, CancellationToken.None);
            return r;
        }

        [Theory]
        [InlineData("Windows Resource Protection did not find any integrity violations.", 0, OperationStatus.Success)]
        [InlineData("Windows Resource Protection found corrupt files and successfully repaired them.", 0, OperationStatus.Success)]
        [InlineData("Windows Resource Protection found corrupt files but was unable to fix some of them.", 1, OperationStatus.Partial)]
        [InlineData("Windows Resource Protection could not perform the requested operation.", 1, OperationStatus.Failed)]
        [InlineData("Ein anderer Text", 0, OperationStatus.Success)]
        [InlineData("Ein anderer Text", 1, OperationStatus.Failed)]
        public async Task Sfc_result_is_classified_from_real_output(string text, int exit, OperationStatus expected)
        {
            using (var h = new TestHarness())
            {
                var s = Svc(h);
                var p = (FakeProcess)s.Process; p.Lines = new[] { "Beginning system scan.", text }; p.ExitCode = exit;
                var res = await Apply(new SfcFeature(s));
                Assert.Equal(expected, res.Status);
                Assert.Equal("sfc", p.LastTool);
                Assert.Equal("/scannow", p.LastArgs);
            }
        }

        [Fact]
        public async Task Sfc_and_dism_restore_are_never_killed_when_cancelled()
        {
            using (var h = new TestHarness())
            {
                var s = Svc(h);
                var p = (FakeProcess)s.Process;
                await Apply(new SfcFeature(s));
                Assert.Equal(false, p.LastKillOnCancel);
                await Apply(new DismRestoreFeature(s));
                Assert.Equal(false, p.LastKillOnCancel);
                Assert.False(new SfcFeature(s).Metadata.CanInterrupt);
                Assert.False(new DismRestoreFeature(s).Metadata.CanInterrupt);
            }
        }

        [Fact]
        public async Task Dism_check_classifies_health_and_uses_exact_arguments()
        {
            using (var h = new TestHarness())
            {
                var s = Svc(h);
                var p = (FakeProcess)s.Process;
                p.Lines = new[] { "No component store corruption detected.", "The operation completed successfully." };
                var ok = await Apply(new DismCheckFeature(s));
                Assert.Equal(OperationStatus.Success, ok.Status);
                Assert.Equal("/Online /Cleanup-Image /CheckHealth", p.LastArgs);

                p.Lines = new[] { "The component store is repairable.", "The operation completed successfully." };
                var bad = await Apply(new DismCheckFeature(s));
                Assert.Equal(OperationStatus.Success, bad.Status); // the check worked; what it found is in the label
                Assert.Equal("Problem found", bad.Label);
                Assert.Equal(new[] { "REPAIR.DISM_RESTORE", "REPAIR.SFC" }, bad.FixWith);
            }
        }

        [Fact]
        public async Task Dism_restore_success_and_failure()
        {
            using (var h = new TestHarness())
            {
                var s = Svc(h);
                var p = (FakeProcess)s.Process;
                p.Lines = new[] { "The restore operation completed successfully." };
                Assert.Equal(OperationStatus.Success, (await Apply(new DismRestoreFeature(s))).Status);
                p.Lines = new[] { "Error: 0x800f081f" }; p.ExitCode = unchecked((int)0x800f081f);
                Assert.Equal(OperationStatus.Failed, (await Apply(new DismRestoreFeature(s))).Status);
            }
        }

        [Fact]
        public async Task Missing_tool_makes_repair_unavailable()
        {
            using (var h = new TestHarness())
            {
                var s = Svc(h);
                ((FakeProcess)s.Process).Available = false;
                var d = await new SfcFeature(s).DetectAsync(CancellationToken.None);
                Assert.Equal(Availability.Unavailable, d.Availability);
            }
        }

        [Fact]
        public void Admin_features_are_flagged_and_harmless_ones_skip_the_restore_point()
        {
            using (var h = new TestHarness())
            {
                var s = Svc(h);
                Assert.True(new SfcFeature(s).Metadata.IsSystemAltering);
                Assert.True(new DismRestoreFeature(s).Metadata.IsSystemAltering);
                Assert.False(new DismCheckFeature(s).Metadata.IsSystemAltering);
                Assert.False(new FlushDnsFeature(s).Metadata.IsSystemAltering);
                Assert.All(new IFeature[] { new SfcFeature(s), new DismCheckFeature(s), new DismRestoreFeature(s), new FlushDnsFeature(s), new RestorePointCreateFeature(s) },
                    f => Assert.True(f.Metadata.NeedsAdmin));
            }
        }

        // ---------------------------------------------------------------- Cleanup

        [Fact]
        public async Task Recycle_bin_apply_is_measured_and_verified_and_flagged_destructive()
        {
            using (var h = new TestHarness())
            {
                var s = Svc(h);
                var f = new RecycleBinFeature(s);
                var prev = await f.PreviewAsync(CancellationToken.None);
                Assert.True(prev.IsDestructive);
                var b = await h.NewEngine().RunAsync(new List<IFeature> { f }, null, CancellationToken.None);
                Assert.Equal(OperationStatus.Success, b.Operations[0].StatusValue);
                Assert.Equal(5000, b.Operations[0].BytesAffected);
                Assert.Equal(Reversibility.None.ToString(), b.Operations[0].Reversibility);

                var again = await new RecycleBinFeature(s).DetectAsync(CancellationToken.None);
                Assert.Equal(Availability.AlreadyConfigured, again.Availability);
            }
        }

        [Fact]
        public async Task Recycle_bin_failure_is_reported()
        {
            using (var h = new TestHarness())
            {
                var s = Svc(h);
                ((FakeRecycleBin)s.RecycleBin).EmptyResult = unchecked((int)0x80004005);
                var b = await h.NewEngine().RunAsync(new List<IFeature> { new RecycleBinFeature(s) }, null, CancellationToken.None);
                Assert.Equal(OperationStatus.Failed, b.Operations[0].StatusValue);
            }
        }

        [Fact]
        public async Task Thumbnail_cache_deletes_only_thumbcache_files_and_reports_locked_ones()
        {
            var dir = Path.Combine(Path.GetTempPath(), "swat-thumb-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                File.WriteAllBytes(Path.Combine(dir, "thumbcache_96.db"), new byte[100]);
                var locked = Path.Combine(dir, "thumbcache_256.db");
                File.WriteAllBytes(locked, new byte[50]);
                var other = Path.Combine(dir, "iconcache_32.db");
                File.WriteAllBytes(other, new byte[10]);
                var doc = Path.Combine(dir, "mydoc.txt");
                File.WriteAllText(doc, "keep");

                using (var h = new TestHarness())
                using (new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    var f = new ThumbnailCacheFeature(h.Services, dir);
                    var b = await h.NewEngine().RunAsync(new List<IFeature> { f }, null, CancellationToken.None);
                    Assert.Equal(OperationStatus.Partial, b.Operations[0].StatusValue);
                    Assert.Single(b.Operations[0].Skipped);
                    Assert.False(File.Exists(Path.Combine(dir, "thumbcache_96.db")));
                    Assert.True(File.Exists(other), "icon cache must be left alone");
                    Assert.True(File.Exists(doc));
                }
            }
            finally { TestHarness.ForceDelete(dir); }
        }

        [Fact]
        public async Task Cleanup_scan_lists_unmeasurable_categories_as_unavailable()
        {
            using (var h = new TestHarness())
            {
                var s = Svc(h);
                var scan = new CleanupScanFeature(s, new RecycleBinFeature(s));
                var d = await scan.DetectAsync(CancellationToken.None);
                Assert.Contains(d.Details, x => x.Label == "Windows Update leftovers" && x.Value.StartsWith("Unavailable"));
                Assert.Contains("could be freed", d.CurrentState);
            }
        }

        // ---------------------------------------------------------------- Apps

        [Fact]
        public void App_inventory_filters_and_dedupes()
        {
            var reg = new InMemoryRegistry();
            const string root = @"Software\Microsoft\Windows\CurrentVersion\Uninstall";
            Action<RegHive, RegViewKind, string, string, string> add = (hive, view, key, name, ver) =>
            {
                var t = new RegistryTarget(hive, root + "\\" + key, "DisplayName", view);
                var s = RegistryValueSnapshot.ForTarget(t); s.Kind = "String"; s.Data = name; reg.SeedValue(s);
                var v = RegistryValueSnapshot.ForTarget(new RegistryTarget(hive, root + "\\" + key, "DisplayVersion", view));
                v.Kind = "String"; v.Data = ver; reg.SeedValue(v);
            };
            add(RegHive.LocalMachine, RegViewKind.Registry64, "A", "Contoso Editor", "1.0");
            add(RegHive.LocalMachine, RegViewKind.Registry32, "A", "Contoso Editor", "1.0");  // duplicate
            add(RegHive.CurrentUser, RegViewKind.Registry64, "B", "Fabrikam Tool", "2.0");
            add(RegHive.LocalMachine, RegViewKind.Registry64, "C", "Hidden Component", "1");
            reg.SeedDword(new RegistryTarget(RegHive.LocalMachine, root + @"\C", "SystemComponent"), 1);
            add(RegHive.LocalMachine, RegViewKind.Registry64, "D", "Security Update KB123", "1");
            var p = RegistryValueSnapshot.ForTarget(new RegistryTarget(RegHive.LocalMachine, root + @"\D", "ParentKeyName"));
            p.Kind = "String"; p.Data = "OperatingSystem"; reg.SeedValue(p);

            var apps = InstalledAppReader.Read(reg, CancellationToken.None);
            Assert.Equal(new[] { "Contoso Editor", "Fabrikam Tool" }, apps.Select(a => a.Name).ToArray());
        }

        [Fact]
        public void Winget_table_is_parsed_by_header_columns_and_unknown_ids_are_marked()
        {
            var lines = new List<string>
            {
                "Name                 Id                 Version  Available Source",
                "------------------------------------------------------------------",
                "Git                  Git.Git            2.40.0   2.45.1    winget",
                "Some long applicati… Vendor.Long.Id.Tr… 1.0      1.1       winget",
                "2 upgrades available."
            };
            var list = WingetParser.ParseUpgrades(lines);
            Assert.Equal(2, list.Count);
            Assert.Equal("Git.Git", list[0].Id);
            Assert.Equal("2.45.1", list[0].Available);
            Assert.True(list[0].IdKnown);
            Assert.False(list[1].IdKnown);
            Assert.Empty(WingetParser.ParseUpgrades(new List<string> { "No installed package found matching input criteria." }));
        }

        [Fact]
        public async Task Winget_missing_is_explained_and_network_check_is_not_part_of_general_scans()
        {
            using (var h = new TestHarness())
            {
                var s = Svc(h);
                ((FakeProcess)s.Process).Available = false;
                var f = new WingetUpdatesFeature(s);
                var d = await f.DetectAsync(CancellationToken.None);
                Assert.Equal(Availability.NotInstalled, d.Availability);
                Assert.True(f.Metadata.UsesNetwork);
                Assert.True(new NetworkDiagnosticsFeature(s).Metadata.UsesNetwork);
            }
        }

        [Fact]
        public async Task Winget_agreement_prompt_gets_a_plain_explanation()
        {
            using (var h = new TestHarness())
            {
                var s = Svc(h);
                var p = (FakeProcess)s.Process; p.ExitCode = 1; p.Lines = new[] { "Source agreements were not accepted." };
                var d = await new WingetUpdatesFeature(s).DetectAsync(CancellationToken.None);
                Assert.Equal(Availability.Unavailable, d.Availability);
                Assert.Contains("terms", d.Reason);
            }
        }

        // ---------------------------------------------------------------- Privacy and Explorer

        private const string Cdm = @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";

        [Fact]
        public async Task Suggestions_changes_only_switches_that_exist_and_restores_exactly()
        {
            using (var h = new TestHarness())
            {
                var s = Svc(h);
                var present = new RegistryTarget(RegHive.CurrentUser, Cdm, "SubscribedContent-338389Enabled");
                var absent = new RegistryTarget(RegHive.CurrentUser, Cdm, "SoftLandingEnabled");
                h.Registry.SeedDword(present, 1);

                var f = PrivacyCatalog.Suggestions(s);
                var b = await h.NewEngine().RunAsync(new List<IFeature> { f }, null, CancellationToken.None);
                Assert.Equal(OperationStatus.Success, b.Operations[0].StatusValue);
                Assert.Equal(0, h.Registry.ReadValue(present).AsInt());
                Assert.False(h.Registry.ReadValue(absent).Exists, "must not invent a switch Windows does not use");

                var reg = new FeatureRegistry(); reg.Register(f);
                var hist = new HistoryService(h.Store, reg, h.Os, NullLogger.Instance);
                var rb = await hist.RollbackAsync(hist.List().First(), false, CancellationToken.None);
                Assert.Equal(OperationStatus.Success, rb.Status);
                Assert.Equal(1, h.Registry.ReadValue(present).AsInt());
            }
        }

        [Fact]
        public async Task Suggestions_with_no_supported_switch_is_unavailable_not_a_fake_toggle()
        {
            using (var h = new TestHarness())
            {
                var d = await PrivacyCatalog.Suggestions(Svc(h)).DetectAsync(CancellationToken.None);
                Assert.Equal(Availability.Unavailable, d.Availability);
            }
        }

        [Fact]
        public async Task Advertising_id_toggle_respects_policy_and_restores_value()
        {
            using (var h = new TestHarness())
            {
                var s = Svc(h);
                var t = new RegistryTarget(RegHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled");
                h.Registry.SeedDword(t, 1);
                var f = new AdvertisingIdFeature(s);
                var b = await h.NewEngine().RunAsync(new List<IFeature> { f }, null, CancellationToken.None);
                Assert.Equal(OperationStatus.Success, b.Operations[0].StatusValue);
                Assert.Equal(0, h.Registry.ReadValue(t).AsInt());

                h.Registry.SeedDword(t, 1);
                h.Registry.SeedDword(new RegistryTarget(RegHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\AdvertisingInfo", "DisabledByGroupPolicy"), 1);
                var d = await f.DetectAsync(CancellationToken.None);
                Assert.Equal(Availability.ManagedByPolicy, d.Availability);
            }
        }

        [Fact]
        public async Task Taskbar_and_explorer_home_toggles_work_and_flag_restart()
        {
            using (var h = new TestHarness())
            {
                var s = Svc(h);
                const string adv = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
                var tb = new TaskbarAlignmentFeature(s);
                Assert.Equal(RestartType.Explorer, tb.Metadata.Restart);
                var b = await h.NewEngine().RunAsync(new List<IFeature> { tb, new FileExplorerStartPageFeature(s) }, null, CancellationToken.None);
                Assert.All(b.Operations, o => Assert.Contains(o.StatusValue, new[] { OperationStatus.Success }));
                Assert.Equal(0, h.Registry.ReadValue(new RegistryTarget(RegHive.CurrentUser, adv, "TaskbarAl")).AsInt());
                Assert.Equal(1, h.Registry.ReadValue(new RegistryTarget(RegHive.CurrentUser, adv, "LaunchTo")).AsInt());
                Assert.Equal("Explorer", b.Operations[0].RestartNeeded);
            }
        }

        [Fact]
        public async Task Chrome_shortcut_reports_installed_and_current_default_but_never_claims_success()
        {
            using (var h = new TestHarness())
            {
                var s = Svc(h);
                var f = PrivacyCatalog.DefaultChrome(s);
                var none = await f.DetectAsync(CancellationToken.None);
                Assert.Equal(Availability.NotInstalled, none.Availability);

                var app = RegistryValueSnapshot.ForTarget(new RegistryTarget(RegHive.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\chrome.exe", ""));
                app.Kind = "String"; app.Data = @"C:\x\chrome.exe"; h.Registry.SeedValue(app);
                var choice = RegistryValueSnapshot.ForTarget(new RegistryTarget(RegHive.CurrentUser, @"Software\Microsoft\Windows\Shell\Associations\UrlAssociations\https\UserChoice", "ProgId"));
                choice.Kind = "String"; choice.Data = "MSEdgeHTM"; h.Registry.SeedValue(choice);

                var d = await f.DetectAsync(CancellationToken.None);
                Assert.Equal(Availability.Available, d.Availability);
                Assert.Contains("Microsoft Edge", d.CurrentState);
                Assert.StartsWith("ms-settings:defaultapps", d.SettingsUri);
                Assert.Equal(FeatureKind.Inspect, f.Metadata.Kind);

                choice.Data = "ChromeHTML"; h.Registry.SeedValue(choice);
                Assert.Contains("already your default", (await f.DetectAsync(CancellationToken.None)).CurrentState);
            }
        }

        [Fact]
        public async Task Diagnostics_shortcut_shows_policy_without_promising_zero_telemetry()
        {
            using (var h = new TestHarness())
            {
                var s = Svc(h);
                h.Registry.SeedDword(new RegistryTarget(RegHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry"), 1);
                var d = await PrivacyCatalog.Diagnostics(s).DetectAsync(CancellationToken.None);
                Assert.Contains("policy", d.CurrentState);
                Assert.Contains(d.Details, x => x.Value.Contains("cannot be disabled"));
            }
        }

        // ---------------------------------------------------------------- Startup toggle

        private const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

        private static void SeedRun(TestHarness h, string name, byte? approvedFirstByte)
        {
            var v = RegistryValueSnapshot.ForTarget(new RegistryTarget(RegHive.CurrentUser, Run, name));
            v.Kind = "String"; v.Data = "C:\\a\\" + name + ".exe"; h.Registry.SeedValue(v);
            if (approvedFirstByte.HasValue)
            {
                var a = RegistryValueSnapshot.ForTarget(new RegistryTarget(RegHive.CurrentUser, Approved, name));
                a.Kind = "Binary"; a.Data = RegistryValueSnapshot.EncodeBinary(new byte[] { approvedFirstByte.Value, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 });
                h.Registry.SeedValue(a);
            }
        }

        private static StartupToggleFeature Toggle(TestHarness h)
        {
            return new StartupToggleFeature(h.Services, new StartupReader(h.Registry, h.Files, null, null));
        }

        [Fact]
        public async Task Startup_toggle_disables_and_enables_with_exact_restore_and_never_deletes_the_entry()
        {
            using (var h = new TestHarness())
            {
                SeedRun(h, "Alpha", null);        // enabled, no approval record yet
                SeedRun(h, "Beta", 0x03);         // disabled
                var f = Toggle(h);
                var d = await f.DetectAsync(CancellationToken.None);
                Assert.Equal(2, d.Choices.Count);
                var disableAlpha = d.Choices.First(c => c.Id.StartsWith("DISABLE|RUN|Alpha")).Id;
                var enableBeta = d.Choices.First(c => c.Id.StartsWith("ENABLE|RUN|Beta")).Id;

                f.SetSelectedChoices(new[] { disableAlpha, enableBeta });
                var batch = await h.NewEngine().RunAsync(new List<IFeature> { f }, null, CancellationToken.None);
                Assert.Equal(OperationStatus.Success, batch.Operations[0].StatusValue);
                Assert.True(batch.Operations[0].VerificationPassed);

                var alpha = RegistryValueSnapshot.DecodeBinary(h.Registry.ReadValue(new RegistryTarget(RegHive.CurrentUser, Approved, "Alpha")).Data);
                var beta = RegistryValueSnapshot.DecodeBinary(h.Registry.ReadValue(new RegistryTarget(RegHive.CurrentUser, Approved, "Beta")).Data);
                Assert.Equal(0x03, alpha[0]);
                Assert.Equal(0x02, beta[0]);
                Assert.True(h.Registry.ReadValue(new RegistryTarget(RegHive.CurrentUser, Run, "Alpha")).Exists, "Run entry must never be deleted");

                var reg = new FeatureRegistry(); reg.Register(f);
                var hist = new HistoryService(h.Store, reg, h.Os, NullLogger.Instance);
                var rb = await hist.RollbackAsync(hist.List().First(), false, CancellationToken.None);
                Assert.Equal(OperationStatus.Success, rb.Status);
                Assert.False(h.Registry.ReadValue(new RegistryTarget(RegHive.CurrentUser, Approved, "Alpha")).Exists, "originally absent");
                Assert.Equal(0x03, RegistryValueSnapshot.DecodeBinary(h.Registry.ReadValue(new RegistryTarget(RegHive.CurrentUser, Approved, "Beta")).Data)[0]);
            }
        }

        [Fact]
        public async Task Startup_toggle_ignores_ids_it_did_not_offer_and_skips_machine_wide_items()
        {
            using (var h = new TestHarness())
            {
                SeedRun(h, "Alpha", null);
                var machine = RegistryValueSnapshot.ForTarget(new RegistryTarget(RegHive.LocalMachine, Run, "MachineApp"));
                machine.Kind = "String"; machine.Data = "C:\\m.exe"; h.Registry.SeedValue(machine);

                var f = Toggle(h);
                var d = await f.DetectAsync(CancellationToken.None);
                Assert.DoesNotContain(d.Choices, c => c.Id.Contains("MachineApp"));

                f.SetSelectedChoices(new[] { "DISABLE|RUN|MachineApp", "DISABLE|RUN|NotOffered", "x; calc" });
                Assert.Empty(f.GetRegistryTargets());
                var batch = await h.NewEngine().RunAsync(new List<IFeature> { f }, null, CancellationToken.None);
                Assert.False(h.Registry.ReadValue(new RegistryTarget(RegHive.CurrentUser, Approved, "MachineApp")).Exists);
            }
        }

        // ---------------------------------------------------------------- Profiles

        [Fact]
        public void Preferences_file_round_trips_and_rejects_wrong_app_newer_schema_old_schema_and_bad_entries()
        {
            var p = new ConfigProfile { AppVersion = "x" };
            p.Preferences.Add(new PreferenceValue("EXP.EXTENSIONS", "on"));
            p.Preferences.Add(new PreferenceValue("START.APP/RUN/My App", "off"));
            Assert.Null(p.Validate());
            var round = JsonFile.Deserialize<ConfigProfile>(JsonFile.Serialize(p));
            Assert.Null(round.Validate());
            Assert.Equal("on", round.Preferences.Single(x => x.Id == "EXP.EXTENSIONS").Value);

            Assert.NotNull(new ConfigProfile { Application = "Other" }.Validate());
            var newer = new ConfigProfile { SchemaVersion = 99 }; newer.Preferences.Add(new PreferenceValue("A.B", "on"));
            Assert.NotNull(newer.Validate());
            Assert.NotNull(JsonFile.Deserialize<ConfigProfile>("{\"Application\":\"S.W.A.T.\",\"SchemaVersion\":1}").Validate());
            var bad = new ConfigProfile(); bad.Preferences.Add(new PreferenceValue("EXP.EXTENSIONS", "on; del *"));
            Assert.NotNull(bad.Validate());
            Assert.NotNull(new ConfigProfile().Validate()); // empty
        }
        [Fact]
        public void Catalog_registers_every_v1_feature_once_and_nothing_is_preselected()
        {
            using (var h = new TestHarness())
            {
                var s = Svc(h);
                var reg = FeatureCatalog.CreateDefault(s);
                var ids = reg.All.Select(f => f.Metadata.Id).ToList();
                foreach (var expected in new[] { "CLEAN.TEMP", "CLEAN.RECYCLE", "CLEAN.THUMBNAILS", "CLEAN.WINUPDATE", "CLEAN.SCAN", "APP.INVENTORY", "APP.UPDATES",
                    "EXP.EXTENSIONS", "EXP.HIDDENFILES", "EXP.HOME", "EXP.START_TASKBAR", "PRIV.AD_ID", "PRIV.DIAGNOSTICS", "PRIV.SUGGESTIONS", "PRIV.START_WEB", "PRIV.ACTIVITY",
                    "START.INVENTORY", "START.TOGGLE", "REPAIR.SFC", "REPAIR.DISM_CHECK", "REPAIR.DISM_RESTORE", "NET.DIAGNOSTICS", "NET.FLUSHDNS",
                    "SYS.INFO", "SYS.DRIVES", "SYS.HEALTH", "SYS.RESTORE_STATUS", "SYS.RESTORE_CREATE", "DEFAULT.CHROME", "DEFAULT.APPEARANCE" })
                    Assert.Contains(expected, ids);
                Assert.Equal(ids.Count, ids.Distinct().Count());
                Assert.All(reg.All, f => Assert.False(f.Metadata.DefaultSelected));
                Assert.All(reg.All.Where(f => f.Metadata.Kind == FeatureKind.Inspect), f => Assert.False(f.Metadata.IsSystemAltering));
            }
        }
    }
}



