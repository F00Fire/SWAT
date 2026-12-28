using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SWAT.Core;
using SWAT.Operations;
using Xunit;

namespace SWAT.Tests
{
    public class SupportAndStartupTests
    {
        private static OsInfo Os(int build, string edition = "Professional", CpuArchitecture arch = CpuArchitecture.X64)
        {
            return new OsInfo { Build = build, EditionId = edition, Architecture = arch };
        }

        [Theory]
        [InlineData(26200, "Core", SupportLevel.Supported)]
        [InlineData(26300, "Professional", SupportLevel.Supported)]
        [InlineData(26100, "Professional", SupportLevel.Untested)]
        [InlineData(28000, "Professional", SupportLevel.Untested)]
        [InlineData(26200, "Enterprise", SupportLevel.Untested)]
        [InlineData(19045, "Professional", SupportLevel.Supported)]
        [InlineData(19045, "Core", SupportLevel.Supported)]
        [InlineData(19044, "Professional", SupportLevel.Unsupported)]
        public void Overall_support_level_depends_on_build_and_edition(int build, string edition, SupportLevel expected)
        {
            Assert.Equal(expected, SupportEvaluator.AssessOs(Os(build, edition)).Level);
        }

        [Fact]
        public void Arm64_is_untested_not_supported()
        {
            Assert.Equal(SupportLevel.Untested, SupportEvaluator.AssessOs(Os(26200, "Professional", CpuArchitecture.Arm64)).Level);
        }

        [Fact]
        public void Feature_gate_blocks_wrong_build_and_edition()
        {
            var m = new FeatureMetadata { MinBuild = 22000, SupportedEditions = EditionClass.HomeAndPro };
            Assert.Equal(Availability.UnsupportedBuild, SupportEvaluator.CheckFeature(m, Os(19045)).Availability);
            Assert.Equal(Availability.UnsupportedEdition, SupportEvaluator.CheckFeature(m, Os(26200, "Enterprise")).Availability);
            Assert.Null(SupportEvaluator.CheckFeature(m, Os(26200, "Core")));
            m.MaxBuild = 26000;
            Assert.Equal(Availability.UnsupportedBuild, SupportEvaluator.CheckFeature(m, Os(26200)).Availability);
        }

        [Fact]
        public void Edition_classification()
        {
            Assert.Equal(EditionClass.Home, Os(1, "CoreSingleLanguage").Edition);
            Assert.Equal(EditionClass.Pro, Os(1, "ProfessionalWorkstation").Edition);
            Assert.Equal(EditionClass.Other, Os(1, "Enterprise").Edition);
        }

        [Theory]
        [InlineData("\"C:\\Program Files\\App\\app.exe\" --minimized", "C:\\Program Files\\App\\app.exe")]
        [InlineData("C:\\Program Files\\App\\app.exe /background", "C:\\Program Files\\App\\app.exe")]
        [InlineData("C:\\tools\\run.exe", "C:\\tools\\run.exe")]
        public void Executable_is_extracted_without_running_anything(string command, string expected)
        {
            Assert.Equal(expected, StartupReader.ExtractExecutable(command));
        }

        [Fact]
        public void Executable_extraction_handles_empty_input()
        {
            Assert.Null(StartupReader.ExtractExecutable(""));
            Assert.Null(StartupReader.ExtractExecutable(null));
        }

        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

        private static RegistryValueSnapshot Str(RegHive h, string key, string name, string data)
        {
            var s = RegistryValueSnapshot.ForTarget(new RegistryTarget(h, key, name));
            s.Kind = "String"; s.Data = data; return s;
        }

        private static RegistryValueSnapshot Bin(RegHive h, string key, string name, byte first)
        {
            var s = RegistryValueSnapshot.ForTarget(new RegistryTarget(h, key, name));
            s.Kind = "Binary"; s.Data = RegistryValueSnapshot.EncodeBinary(new byte[] { first, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 });
            return s;
        }

        [Fact]
        public void Startup_reader_reports_enabled_disabled_unknown_and_signer_without_executing()
        {
            var reg = new InMemoryRegistry();
            reg.SeedValue(Str(RegHive.CurrentUser, RunKey, "EnabledApp", "\"C:\\a\\enabled.exe\""));
            reg.SeedValue(Str(RegHive.CurrentUser, RunKey, "DisabledApp", "C:\\a\\disabled.exe"));
            reg.SeedValue(Str(RegHive.CurrentUser, RunKey, "WeirdApp", "C:\\a\\weird.exe"));
            reg.SeedValue(Bin(RegHive.CurrentUser, Approved, "DisabledApp", 0x03));
            reg.SeedValue(Bin(RegHive.CurrentUser, Approved, "WeirdApp", 0x55));
            reg.SeedValue(Str(RegHive.LocalMachine, RunKey, "MachineApp", "C:\\m\\machine.exe"));

            var files = new FakeFiles();
            files.Facts["C:\\a\\enabled.exe"] = new FileFacts { Exists = true, Publisher = "Contoso", SignerSubject = "Contoso Ltd" };

            var reader = new StartupReader(reg, files, null, null);
            var list = reader.Read(CancellationToken.None);

            Assert.Equal("Enabled", list.First(e => e.Name == "EnabledApp").State);
            Assert.Equal("Contoso", list.First(e => e.Name == "EnabledApp").Publisher);
            Assert.Equal("Disabled", list.First(e => e.Name == "DisabledApp").State);
            Assert.Equal("Unknown", list.First(e => e.Name == "WeirdApp").State);
            Assert.Equal("All users", list.First(e => e.Name == "MachineApp").Scope);
            Assert.False(list.First(e => e.Name == "DisabledApp").FileFound);
        }

        [Fact]
        public void Startup_folder_items_are_listed_and_desktop_ini_ignored()
        {
            var dir = Path.Combine(Path.GetTempPath(), "swat-startup-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                File.WriteAllText(Path.Combine(dir, "desktop.ini"), "x");
                File.WriteAllText(Path.Combine(dir, "My App.lnk"), "x");
                var reader = new StartupReader(new InMemoryRegistry(), new FakeFiles(), dir, null);
                var list = reader.Read(CancellationToken.None);
                Assert.Single(list);
                Assert.Equal("My App", list[0].Name);
            }
            finally { TestHarness.ForceDelete(dir); }
        }

        [Fact]
        public async Task Startup_feature_never_claims_impact_and_is_read_only()
        {
            using (var h = new TestHarness())
            {
                var f = new StartupInventoryFeature(h.Services, new StartupReader(h.Registry, h.Files, null, null));
                var d = await f.DetectAsync(CancellationToken.None);
                Assert.Equal(Availability.Available, d.Availability);
                Assert.Equal(FeatureKind.Inspect, f.Metadata.Kind);
                Assert.Contains(d.Details, x => x.Value.Contains("Startup impact: not available"));
                Assert.Equal(0, h.Registry.WriteCount);
            }
        }

        [Fact]
        public async Task Drive_usage_does_not_scan_network_drives_or_invent_health()
        {
            using (var h = new TestHarness())
            {
                var drives = new[]
                {
                    new DriveFacts { Name = "C:\\", DriveType = "Fixed", FileSystem = "NTFS", IsReady = true, Scanned = true, TotalBytes = 1000, FreeBytes = 400 },
                    new DriveFacts { Name = "Z:\\", DriveType = "Network", Scanned = false }
                };
                var f = new DriveUsageFeature(h.Services, () => drives);
                var d = await f.DetectAsync(CancellationToken.None);
                Assert.Equal(2, d.ItemCount);
                Assert.Contains(d.Details, x => x.Label == "Z:\\" && x.Value.Contains("not scanned"));
                Assert.DoesNotContain(d.Details, x => x.Value.IndexOf("health", StringComparison.OrdinalIgnoreCase) >= 0);
            }
        }

        [Fact]
        public async Task System_info_reports_missing_hardware_as_not_available()
        {
            using (var h = new TestHarness())
            {
                var d = await new SystemInfoFeature(h.Services).DetectAsync(CancellationToken.None);
                Assert.Contains(d.Details, x => x.Label == "Processor" && x.Value == "Not available");
                Assert.Contains(d.Details, x => x.Label == "Graphics" && x.Value == "Not available");
                Assert.Contains(d.Details, x => x.Label == "Running as administrator" && x.Value == "No");
            }
        }

        [Fact]
        public void Version_is_date_formatted_and_matches_website()
        {
            Assert.Matches(@"^\d{4}\.\d{2}\.\d{2}\.\d+$", AppInfo.Version);
            // What people see: the public version, then the build number in brackets.
            Assert.Matches(@"^v\d+\.\d+ \(\d{4}\.\d{2}\.\d{2}\.\d+\)$", AppInfo.DisplayVersion);
            Assert.EndsWith("(" + AppInfo.Version + ")", AppInfo.DisplayVersion);
            Assert.NotNull(AppInfo.BuildDate);
            Assert.Equal("https://andrewcheyne.com/downloads/", AppInfo.WebsiteUrl);
        }

        [Fact]
        public void No_feature_is_selected_by_default()
        {
            using (var h = new TestHarness())
            {
                var reg = FeatureCatalog.CreateDefault(h.Services);
                Assert.All(reg.All, f => Assert.False(f.Metadata.DefaultSelected));
                Assert.Equal(reg.All.Count, reg.All.Select(f => f.Metadata.Id).Distinct().Count());
            }
        }
    }
}
