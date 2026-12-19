using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SWAT.Core;
using SWAT.Operations;
using SWAT.Windows;
using Xunit;

namespace SWAT.Tests
{
    /// <summary>
    /// Exercises the real Windows adapters. Writes only under a unique scratch key
    /// HKCU\Software\SWAT.Tests\&lt;guid&gt; and removes it afterwards. Never touches a Windows setting.
    /// </summary>
    public class WindowsIntegrationTests : IDisposable
    {
        private readonly string _root = @"Software\SWAT.Tests\" + Guid.NewGuid().ToString("N");
        private readonly WindowsRegistry _reg = new WindowsRegistry();

        public void Dispose()
        {
            try { Registry.CurrentUser.DeleteSubKeyTree(_root, false); } catch { }
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\SWAT.Tests", true))
                    if (k != null && k.SubKeyCount == 0 && k.ValueCount == 0)
                        Registry.CurrentUser.DeleteSubKey(@"Software\SWAT.Tests", false);
            }
            catch { }
        }

        private RegistryTarget T(string name) { return new RegistryTarget(RegHive.CurrentUser, _root + @"\A\B", name); }

        [Fact]
        public void Missing_key_and_value_read_as_absent_without_throwing()
        {
            var s = _reg.ReadValue(T("Nope"));
            Assert.False(s.Exists);
            Assert.False(s.KeyExisted);
        }

        [Fact]
        public void Every_supported_type_round_trips_exactly()
        {
            var cases = new[]
            {
                new { Name = "d", Kind = "DWord", Data = "-5" },
                new { Name = "q", Kind = "QWord", Data = "9007199254740993" },
                new { Name = "s", Kind = "String", Data = "héllo 文件" },
                new { Name = "e", Kind = "ExpandString", Data = @"%SystemRoot%\x" },
                new { Name = "b", Kind = "Binary", Data = RegistryValueSnapshot.EncodeBinary(new byte[] { 0, 1, 2, 255 }) },
                new { Name = "m", Kind = "MultiString", Data = RegistryValueSnapshot.EncodeMulti(new[] { "one", "two" }) }
            };

            foreach (var c in cases)
            {
                var snap = RegistryValueSnapshot.ForTarget(T(c.Name));
                snap.Exists = true; snap.Kind = c.Kind; snap.Data = c.Data;
                _reg.WriteValue(snap);
                var back = _reg.ReadValue(T(c.Name));
                Assert.True(back.Exists);
                Assert.Equal(c.Kind, back.Kind);
                Assert.Equal(c.Data, back.Data);
            }
        }

        [Fact]
        public void ExpandString_is_stored_unexpanded()
        {
            var snap = RegistryValueSnapshot.ForTarget(T("e"));
            snap.Exists = true; snap.Kind = "ExpandString"; snap.Data = @"%TEMP%\keep";
            _reg.WriteValue(snap);
            Assert.Equal(@"%TEMP%\keep", _reg.ReadValue(T("e")).Data);
        }

        [Fact]
        public void Delete_value_then_empty_key_only_when_empty()
        {
            var snap = RegistryValueSnapshot.DWord(T("x"), 1);
            _reg.WriteValue(snap);
            var other = RegistryValueSnapshot.DWord(T("y"), 2);
            _reg.WriteValue(other);

            _reg.DeleteValue(T("x"));
            Assert.False(_reg.DeleteKeyIfEmpty(RegHive.CurrentUser, RegViewKind.Registry64, _root + @"\A\B"), "key still has a value");
            _reg.DeleteValue(T("y"));
            Assert.True(_reg.DeleteKeyIfEmpty(RegHive.CurrentUser, RegViewKind.Registry64, _root + @"\A\B"));
            Assert.False(_reg.ReadValue(T("y")).KeyExisted);
        }

        [Fact]
        public void Shallow_keys_are_never_deleted()
        {
            Assert.False(_reg.DeleteKeyIfEmpty(RegHive.CurrentUser, RegViewKind.Registry64, "Software"));
            Assert.False(_reg.DeleteKeyIfEmpty(RegHive.CurrentUser, RegViewKind.Registry64, @"Software\Microsoft"));
        }

        [Fact]
        public async Task Full_cycle_on_real_registry_with_scratch_key_detect_apply_verify_restore()
        {
            // A toggle pointed at the scratch key instead of the real Explorer setting.
            using (var h = new TestHarness())
            {
                var services = new FeatureServices
                {
                    Registry = _reg, Os = new FakeOs(), Shell = new NullShellNotifier(), Files = new FakeFiles()
                };
                var feature = new ScratchToggle(services, T("Flag"));

                var store = new HistoryStore(h.Paths, NullLogger.Instance);
                var engine = new OperationEngine(store, services.Os, _reg, NullLogger.Instance);
                var batch = await engine.RunAsync(new System.Collections.Generic.List<IFeature> { feature }, null, CancellationToken.None);

                Assert.Equal(OperationStatus.Success, batch.Operations[0].StatusValue);
                Assert.Equal(1, _reg.ReadValue(T("Flag")).AsInt());
                Assert.False(batch.Operations[0].Before[0].Exists);

                var registry = new FeatureRegistry(); registry.Register(feature);
                var history = new HistoryService(store, registry, services.Os, NullLogger.Instance);
                var entry = history.List().First(e => e.Operation.FeatureId == feature.Metadata.Id);
                var rb = await history.RollbackAsync(entry, false, CancellationToken.None);

                Assert.Equal(OperationStatus.Success, rb.Status);
                Assert.False(_reg.ReadValue(T("Flag")).Exists);
                Assert.False(_reg.ReadValue(T("Flag")).KeyExisted, "key created by SWAT must be removed again");
            }
        }

        [Fact]
        public void Os_info_reads_real_values_and_never_throws()
        {
            var os = new OsInfoProvider(includeGpu: false).GetOsInfo();
            Assert.True(os.Build > 0);
            Assert.False(string.IsNullOrEmpty(os.ProductName));
            Assert.Equal(CpuArchitecture.X64, os.Architecture == CpuArchitecture.Arm64 ? CpuArchitecture.X64 : os.Architecture);
            Assert.True(os.TotalRamBytes > 0);
            Assert.True(os.Uptime > TimeSpan.Zero);
        }

        [Fact]
        public async Task Startup_inventory_on_real_machine_is_read_only_and_completes()
        {
            var services = new FeatureServices
            {
                Registry = _reg, Os = new OsInfoProvider(false), Shell = new NullShellNotifier(), Files = new FileInspector()
            };
            var before = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
            var namesBefore = before == null ? new string[0] : before.GetValueNames();
            if (before != null) before.Dispose();

            var d = await new StartupInventoryFeature(services).DetectAsync(CancellationToken.None);
            Assert.Equal(Availability.Available, d.Availability);

            using (var after = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))
            {
                var namesAfter = after == null ? new string[0] : after.GetValueNames();
                Assert.Equal(namesBefore, namesAfter);
            }
        }

        [Fact]
        public async Task Explorer_features_detect_real_state_without_changing_it()
        {
            var services = new FeatureServices
            {
                Registry = _reg, Os = new OsInfoProvider(false), Shell = new NullShellNotifier(), Files = new FileInspector()
            };
            const string key = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
            Func<string, int?> read = n => _reg.ReadValue(new RegistryTarget(RegHive.CurrentUser, key, n)).AsInt();
            var h0 = read("Hidden"); var e0 = read("HideFileExt");

            var a = await new ShowHiddenFilesFeature(services).DetectAsync(CancellationToken.None);
            var b = await new ShowFileExtensionsFeature(services).DetectAsync(CancellationToken.None);

            Assert.NotEqual(Availability.Unknown, a.Availability);
            Assert.NotEqual(Availability.Unknown, b.Availability);
            Assert.Equal(h0, read("Hidden"));
            Assert.Equal(e0, read("HideFileExt"));
        }

        /// <summary>Test-only feature that targets the scratch key but uses the production toggle logic.</summary>
        private sealed class ScratchToggle : DwordToggleFeature
        {
            public ScratchToggle(FeatureServices s, RegistryTarget target)
                : base(new FeatureMetadata
                {
                    Id = "TEST.SCRATCH", Name = "Scratch", Kind = FeatureKind.Change, Risk = RiskTier.Moderate,
                    Category = FeatureCategory.ExplorerUi, MinBuild = 0, SupportedEditions = EditionClass.All,
                    Reversibility = Reversibility.Full
                }, s, target, 1)
            { }

            protected override string Describe(int? value) { return value == null ? "Not set" : value.ToString(); }
        }
    }
}
