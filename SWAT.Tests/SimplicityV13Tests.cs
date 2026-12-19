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
    public class SimplicityV13Tests
    {
        private const string Uninstall = BrokenListingScanner.UninstallKey;

        // ---------------------------------------------------------------- helpers

        private static void Str(InMemoryRegistry reg, RegHive hive, RegViewKind view, string key, string name, string data)
        {
            var s = RegistryValueSnapshot.ForTarget(new RegistryTarget(hive, Uninstall + "\\" + key, name, view));
            s.Kind = "String"; s.Data = data; reg.SeedValue(s);
        }

        private static void Entry(InMemoryRegistry reg, string key, string name, string uninstall = null, string location = null, string icon = null,
            RegHive hive = RegHive.CurrentUser, string publisher = "Contoso")
        {
            Str(reg, hive, RegViewKind.Registry64, key, "DisplayName", name);
            if (publisher != null) Str(reg, hive, RegViewKind.Registry64, key, "Publisher", publisher);
            if (uninstall != null) Str(reg, hive, RegViewKind.Registry64, key, "UninstallString", uninstall);
            if (location != null) Str(reg, hive, RegViewKind.Registry64, key, "InstallLocation", location);
            if (icon != null) Str(reg, hive, RegViewKind.Registry64, key, "DisplayIcon", icon);
        }

        /// <summary>Files under C:\present\ exist; everything else is missing. Drive C:\ exists, Z:\ does not.</summary>
        private static BrokenListingScanner Scanner(InMemoryRegistry reg)
        {
            return new BrokenListingScanner(reg,
                f => f.StartsWith(@"C:\present\", StringComparison.OrdinalIgnoreCase),
                d => d.Equals(@"C:\", StringComparison.OrdinalIgnoreCase) || d.StartsWith(@"C:\present", StringComparison.OrdinalIgnoreCase));
        }

        // ---------------------------------------------------------------- APP.BROKEN_SCAN (9a, 9b)

        [Fact]
        public void Two_independent_pieces_of_evidence_are_needed_for_likely_broken()
        {
            var reg = new InMemoryRegistry();
            Entry(reg, "Gone", "Gone App", @"""C:\gone\uninst.exe""", @"C:\gone");
            Entry(reg, "OnlyUninstaller", "Only uninstaller missing", @"C:\gone\u.exe", @"C:\present\app");
            Entry(reg, "OnlyLocation", "Only folder missing", @"C:\present\u.exe", @"C:\gone2");
            Entry(reg, "NoUninstallString", "No uninstall string", null, @"C:\gone3");
            Entry(reg, "Healthy", "Healthy App", @"C:\present\u.exe", @"C:\present\app");

            var list = Scanner(reg).Scan(CancellationToken.None);
            Assert.Equal(ListingVerdict.LikelyBroken, list.Single(c => c.Name == "Gone App").Verdict);
            Assert.Equal(ListingVerdict.NeedsReview, list.Single(c => c.Name == "Only uninstaller missing").Verdict);
            Assert.Equal(ListingVerdict.NeedsReview, list.Single(c => c.Name == "Only folder missing").Verdict);
            Assert.Equal(ListingVerdict.NeedsReview, list.Single(c => c.Name == "No uninstall string").Verdict);
            Assert.DoesNotContain(list, c => c.Name == "Healthy App");
        }

        [Fact]
        public void Msi_windows_components_and_protected_entries_are_never_likely_broken()
        {
            var reg = new InMemoryRegistry();
            Entry(reg, "{11111111-2222-3333-4444-555555555555}", "Some MSI App", @"MsiExec.exe /X{11111111-2222-3333-4444-555555555555}", @"C:\gone", @"C:\gone\a.exe");
            Entry(reg, "Flagged", "Flagged MSI", @"C:\gone\u.exe", @"C:\gone");
            reg.SeedDword(new RegistryTarget(RegHive.CurrentUser, Uninstall + @"\Flagged", "WindowsInstaller"), 1);
            Entry(reg, "Drv", "Contoso Audio Driver", @"C:\gone\u.exe", @"C:\gone");
            Entry(reg, "Sec", "Fabrikam Antivirus", @"C:\gone\u.exe", @"C:\gone");
            Entry(reg, "Sys", "Hidden", @"C:\gone\u.exe", @"C:\gone");
            reg.SeedDword(new RegistryTarget(RegHive.CurrentUser, Uninstall + @"\Sys", "SystemComponent"), 1);

            var list = Scanner(reg).Scan(CancellationToken.None);
            Assert.DoesNotContain(list, c => c.Verdict == ListingVerdict.LikelyBroken);
            Assert.Equal(ListingVerdict.NotSafe, list.Single(c => c.Name == "Some MSI App").Verdict);
            Assert.Equal(ListingVerdict.NotSafe, list.Single(c => c.Name == "Flagged MSI").Verdict);
            Assert.Equal(ListingVerdict.NotSafe, list.Single(c => c.Name == "Contoso Audio Driver").Verdict);
            Assert.Equal(ListingVerdict.NotSafe, list.Single(c => c.Name == "Fabrikam Antivirus").Verdict);
            Assert.DoesNotContain(list, c => c.Name == "Hidden");
        }

        [Fact]
        public void Disconnected_drive_and_unexpanded_paths_are_not_evidence()
        {
            var reg = new InMemoryRegistry();
            Entry(reg, "Usb", "On USB drive", @"Z:\apps\u.exe", @"Z:\apps");
            Entry(reg, "Env", "Unexpanded", @"%NOSUCHVAR%\u.exe", @"%NOSUCHVAR%\app");
            var list = Scanner(reg).Scan(CancellationToken.None);
            Assert.DoesNotContain(list, c => c.Verdict == ListingVerdict.LikelyBroken);
        }

        [Fact]
        public void Entries_with_subkeys_need_review_because_they_cannot_be_backed_up_exactly()
        {
            var reg = new InMemoryRegistry();
            Entry(reg, "Nested", "Nested App", @"C:\gone\u.exe", @"C:\gone");
            reg.SeedKey(new RegistryTarget(RegHive.CurrentUser, Uninstall + @"\Nested\Extra", "x"));
            var list = Scanner(reg).Scan(CancellationToken.None);
            Assert.Equal(ListingVerdict.NeedsReview, list.Single().Verdict);
        }

        // ---------------------------------------------------------------- APP.BROKEN_REMOVE

        private static BrokenListingRemoveFeature Remover(TestHarness h, bool machine)
        {
            return new BrokenListingRemoveFeature(h.Services, machine, () => Scanner(h.Registry));
        }

        [Fact]
        public async Task Removal_happens_only_for_selected_entries_is_verified_and_undo_restores_exactly()
        {
            using (var h = new TestHarness())
            {
                Entry(h.Registry, "GoneA", "Gone A", @"C:\gone\a.exe", @"C:\gone\a", @"C:\gone\a.exe,0");
                Entry(h.Registry, "GoneB", "Gone B", @"C:\gone\b.exe", @"C:\gone\b");
                var beforeA = h.Registry.ReadAllValues(RegHive.CurrentUser, RegViewKind.Registry64, Uninstall + @"\GoneA").ToList();

                // Detection alone never removes anything.
                await Remover(h, false).DetectAsync(CancellationToken.None);
                Assert.True(h.Registry.KeyExists(new RegistryTarget(RegHive.CurrentUser, Uninstall + @"\GoneA", "x")));

                var f = Remover(h, false);
                f.SetSelectedChoices(new[] { BrokenListingScanner.ChoiceIdFor(RegHive.CurrentUser, RegViewKind.Registry64, "GoneA") });
                var batch = await h.NewEngine().RunAsync(new List<IFeature> { f }, null, CancellationToken.None);
                var op = batch.Operations.Single();
                Assert.Equal(OperationStatus.Success, op.StatusValue);
                Assert.True(op.VerificationPassed);
                Assert.Equal(beforeA.Count, op.Before.Count);
                Assert.False(h.Registry.KeyExists(new RegistryTarget(RegHive.CurrentUser, Uninstall + @"\GoneA", "x")));
                Assert.True(h.Registry.KeyExists(new RegistryTarget(RegHive.CurrentUser, Uninstall + @"\GoneB", "x")), "unselected entry must stay");

                var reg = new FeatureRegistry(); reg.Register(f);
                var hist = new HistoryService(h.Store, reg, h.Os, NullLogger.Instance, h.Registry);
                var rb = await hist.RollbackAsync(hist.List().First(e => e.Operation.OperationId == op.OperationId), false, CancellationToken.None);
                Assert.Equal(OperationStatus.Success, rb.Status);
                var afterUndo = h.Registry.ReadAllValues(RegHive.CurrentUser, RegViewKind.Registry64, Uninstall + @"\GoneA");
                Assert.Equal(beforeA.Select(v => v.Name + "=" + v.Data).OrderBy(x => x), afterUndo.Select(v => v.Name + "=" + v.Data).OrderBy(x => x));
            }
        }

        [Fact]
        public async Task Removal_refuses_entries_that_are_not_confirmed_broken_or_in_the_other_scope()
        {
            using (var h = new TestHarness())
            {
                Entry(h.Registry, "Review", "Only one sign", @"C:\gone\a.exe", @"C:\present\a");
                Entry(h.Registry, "Machine", "Machine gone", @"C:\gone\m.exe", @"C:\gone\m", hive: RegHive.LocalMachine);
                var f = Remover(h, false);
                f.SetSelectedChoices(new[]
                {
                    BrokenListingScanner.ChoiceIdFor(RegHive.CurrentUser, RegViewKind.Registry64, "Review"),
                    BrokenListingScanner.ChoiceIdFor(RegHive.LocalMachine, RegViewKind.Registry64, "Machine"),
                    "U64|..\\..\\Run"
                });
                var batch = await h.NewEngine().RunAsync(new List<IFeature> { f }, null, CancellationToken.None);
                Assert.Equal(OperationStatus.Skipped, batch.Operations.Single().StatusValue);
                Assert.True(h.Registry.KeyExists(new RegistryTarget(RegHive.CurrentUser, Uninstall + @"\Review", "x")));
                Assert.True(h.Registry.KeyExists(new RegistryTarget(RegHive.LocalMachine, Uninstall + @"\Machine", "x")));
            }
        }

        [Fact]
        public void All_users_listing_removal_needs_admin_and_user_removal_does_not()
        {
            using (var h = new TestHarness())
            {
                Assert.True(Remover(h, true).Metadata.NeedsAdmin);
                Assert.False(Remover(h, false).Metadata.NeedsAdmin);
                Assert.Equal(RiskTier.Advanced, Remover(h, false).Metadata.Risk);
            }
        }

        // ---------------------------------------------------------------- EXP.CLASSIC_CONTEXT (9c)

        [Fact]
        public async Task Classic_menu_on_then_undo_restores_absence_including_parent_key()
        {
            using (var h = new TestHarness())
            {
                var pref = new ClassicMenuPreference(h.Services, b => null);
                var st = await pref.DetectAsync(CancellationToken.None);
                Assert.Equal("off", st.CurrentKey);
                Assert.True(pref.NeedsVisualCheck);

                var batch = await h.NewEngine().RunAsync(new List<IFeature> { pref.CreateChange("on") }, null, CancellationToken.None);
                var op = batch.Operations.Single();
                Assert.Equal(OperationStatus.Success, op.StatusValue);
                Assert.Equal("Explorer", op.RestartNeeded);
                Assert.True(ClassicMenuFeature.State(h.Registry) == true);

                var hist = new HistoryService(h.Store, new FeatureRegistry(), h.Os, NullLogger.Instance, h.Registry);
                var rb = await hist.RollbackAsync(hist.List().First(), false, CancellationToken.None);
                Assert.Equal(OperationStatus.Success, rb.Status);
                Assert.False(h.Registry.KeyExists(ClassicMenuFeature.Inproc));
                Assert.False(h.Registry.KeyExists(ClassicMenuFeature.Parent));
            }
        }

        [Fact]
        public async Task Classic_menu_off_removes_override_and_a_custom_value_is_left_alone()
        {
            using (var h = new TestHarness())
            {
                var on = RegistryValueSnapshot.ForTarget(ClassicMenuFeature.Inproc); on.Kind = "String"; on.Data = ""; h.Registry.SeedValue(on);
                h.Registry.SeedKey(ClassicMenuFeature.Parent);
                var pref = new ClassicMenuPreference(h.Services, b => true);
                Assert.Equal("on", (await pref.DetectAsync(CancellationToken.None)).CurrentKey);
                await h.NewEngine().RunAsync(new List<IFeature> { pref.CreateChange("off") }, null, CancellationToken.None);
                Assert.True(ClassicMenuFeature.State(h.Registry) == false);
                Assert.False(h.Registry.KeyExists(ClassicMenuFeature.Inproc));

                var custom = RegistryValueSnapshot.ForTarget(ClassicMenuFeature.Inproc); custom.Kind = "String"; custom.Data = @"C:\some\shell.dll"; h.Registry.SeedValue(custom);
                var st = await pref.DetectAsync(CancellationToken.None);
                Assert.Equal(Availability.Unavailable, st.Availability);
                var b = await h.NewEngine().RunAsync(new List<IFeature> { new ClassicMenuFeature(h.Services, true) }, null, CancellationToken.None);
                Assert.Equal(OperationStatus.Skipped, b.Operations.Single().StatusValue);
                Assert.Equal(@"C:\some\shell.dll", h.Registry.ReadValue(ClassicMenuFeature.Inproc).Data);
            }
        }

        [Fact]
        public async Task Classic_menu_is_unavailable_on_a_build_where_the_user_saw_it_fail_and_on_windows_10()
        {
            using (var h = new TestHarness())
            {
                var failed = new ClassicMenuPreference(h.Services, b => false);
                Assert.Equal(Availability.UnsupportedBuild, (await failed.DetectAsync(CancellationToken.None)).Availability);
                Assert.False(PreferencePlanner.NeedsChange(failed, await failed.DetectAsync(CancellationToken.None), "on"));

                h.Os.Info.Build = 19045;
                Assert.Equal(Availability.UnsupportedBuild, (await new ClassicMenuPreference(h.Services, b => null).DetectAsync(CancellationToken.None)).Availability);
            }
        }

        // ---------------------------------------------------------------- Preferences engine

        private const string Adv = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";

        [Fact]
        public async Task Preferences_apply_in_both_directions_and_absent_values_map_to_windows_default()
        {
            using (var h = new TestHarness())
            {
                var prefs = PreferenceCatalog.CreateStatic(h.Services);
                var ext = prefs.Single(p => p.Id == "EXP.EXTENSIONS");
                var st = await ext.DetectAsync(CancellationToken.None);
                Assert.Equal("off", st.CurrentKey); // absent = Windows hides extensions
                Assert.False(PreferencePlanner.NeedsChange(ext, st, "off"));
                Assert.True(PreferencePlanner.NeedsChange(ext, st, "on"));

                await h.NewEngine().RunAsync(new List<IFeature> { ext.CreateChange("on") }, null, CancellationToken.None);
                Assert.Equal(0, h.Registry.ReadValue(new RegistryTarget(RegHive.CurrentUser, Adv, "HideFileExt")).AsInt());
                await h.NewEngine().RunAsync(new List<IFeature> { ext.CreateChange("off") }, null, CancellationToken.None);
                Assert.Equal(1, h.Registry.ReadValue(new RegistryTarget(RegHive.CurrentUser, Adv, "HideFileExt")).AsInt());

                var launch = prefs.Single(p => p.Id == "EXP.HOME");
                await h.NewEngine().RunAsync(new List<IFeature> { launch.CreateChange("thispc") }, null, CancellationToken.None);
                Assert.Equal("thispc", (await launch.DetectAsync(CancellationToken.None)).CurrentKey);
            }
        }

        [Fact]
        public async Task Unknown_registry_values_are_shown_as_custom_and_policy_locks_the_preference()
        {
            using (var h = new TestHarness())
            {
                h.Registry.SeedDword(new RegistryTarget(RegHive.CurrentUser, Adv, "LaunchTo"), 3);
                var prefs = PreferenceCatalog.CreateStatic(h.Services);
                var st = await prefs.Single(p => p.Id == "EXP.HOME").DetectAsync(CancellationToken.None);
                Assert.Null(st.CurrentKey);
                Assert.Equal("Custom setting", st.CurrentLabel);

                h.Registry.SeedDword(new RegistryTarget(RegHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Policies\Explorer", "NoFolderOptions"), 1);
                var locked = await prefs.Single(p => p.Id == "EXP.EXTENSIONS").DetectAsync(CancellationToken.None);
                Assert.Equal(Availability.ManagedByPolicy, locked.Availability);
                Assert.False(PreferencePlanner.NeedsChange(prefs.Single(p => p.Id == "EXP.EXTENSIONS"), locked, "on"));
            }
        }

        [Fact]
        public async Task Suggestions_preference_reports_mixed_and_can_restore_windows_default()
        {
            using (var h = new TestHarness())
            {
                var a = new RegistryTarget(RegHive.CurrentUser, PrivacyCatalog.ContentDeliveryKey, "SubscribedContent-338389Enabled");
                var b = new RegistryTarget(RegHive.CurrentUser, PrivacyCatalog.ContentDeliveryKey, "SystemPaneSuggestionsEnabled");
                h.Registry.SeedDword(a, 0); h.Registry.SeedDword(b, 1);
                var pref = new SuggestionsPreference(h.Services);
                var st = await pref.DetectAsync(CancellationToken.None);
                Assert.Null(st.CurrentKey);
                Assert.Equal("Partly reduced", st.CurrentLabel);
                await h.NewEngine().RunAsync(new List<IFeature> { pref.CreateChange("default") }, null, CancellationToken.None);
                Assert.Equal("default", (await pref.DetectAsync(CancellationToken.None)).CurrentKey);
                await h.NewEngine().RunAsync(new List<IFeature> { pref.CreateChange("reduce") }, null, CancellationToken.None);
                Assert.Equal("reduce", (await pref.DetectAsync(CancellationToken.None)).CurrentKey);
            }
        }

        [Fact]
        public async Task Startup_preference_turns_one_app_off_and_reports_already_set_when_state_changed_meanwhile()
        {
            using (var h = new TestHarness())
            {
                var v = RegistryValueSnapshot.ForTarget(new RegistryTarget(RegHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Run", "Alpha"));
                v.Kind = "String"; v.Data = @"C:\a\alpha.exe"; h.Registry.SeedValue(v);
                var reader = new StartupReader(h.Registry, h.Files, null, null);
                var pref = PreferenceCatalog.CreateStartup(h.Services, reader, CancellationToken.None).Single();
                Assert.Equal("START.APP/RUN/Alpha", pref.Id);
                Assert.Equal("on", (await pref.DetectAsync(CancellationToken.None)).CurrentKey);

                var b1 = await h.NewEngine().RunAsync(new List<IFeature> { pref.CreateChange("off") }, null, CancellationToken.None);
                Assert.Equal(OperationStatus.Success, b1.Operations.Single().StatusValue);
                var b2 = await h.NewEngine().RunAsync(new List<IFeature> { pref.CreateChange("off") }, null, CancellationToken.None);
                Assert.Equal(OperationStatus.Skipped, b2.Operations.Single().StatusValue);
            }
        }

        [Fact]
        public async Task Chrome_is_manual_only_and_never_counts_as_a_change()
        {
            using (var h = new TestHarness())
            {
                var app = RegistryValueSnapshot.ForTarget(new RegistryTarget(RegHive.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\chrome.exe", ""));
                app.Kind = "String"; app.Data = @"C:\c\chrome.exe"; h.Registry.SeedValue(app);
                var pref = new ChromeDefaultPreference(h.Services);
                var st = await pref.DetectAsync(CancellationToken.None);
                Assert.False(PreferencePlanner.NeedsChange(pref, st, "chrome"));
                Assert.True(PreferencePlanner.NeedsManualHelp(pref, st, "chrome"));
                Assert.False(PreferencePlanner.NeedsManualHelp(pref, st, "leave"));
                Assert.Null(pref.CreateChange("chrome"));
            }
        }

        [Fact]
        public void Saved_preferences_persist_separately_from_windows_and_recycle_bin_is_never_remembered()
        {
            using (var h = new TestHarness())
            {
                var store = new PreferenceStore(new SettingsStore(h.Paths, NullLogger.Instance));
                store.Set("EXP.EXTENSIONS", "on");
                store.SetCheck("classic-menu/26300.1", "works");
                store.SetRememberedCleanup(new[] { "CLEAN.TEMP", "CLEAN.RECYCLE" });

                var reopened = new PreferenceStore(new SettingsStore(h.Paths, NullLogger.Instance));
                Assert.Equal("on", reopened.Get("EXP.EXTENSIONS"));
                Assert.Equal("works", reopened.GetCheck("classic-menu/26300.1"));
                Assert.Equal(new[] { "CLEAN.TEMP" }, reopened.RememberedCleanup());
                Assert.DoesNotContain(reopened.All(), p => p.Id.StartsWith("classic-menu", StringComparison.Ordinal));
            }
        }

        [Fact]
        public void Corrupted_saved_preferences_are_dropped_not_trusted()
        {
            using (var h = new TestHarness())
            {
                Directory.CreateDirectory(h.Paths.Root);
                File.WriteAllText(h.Paths.SettingsFile, "{\"SchemaVersion\":2,\"Preferences\":[{\"Id\":\"EXP.EXTENSIONS\",\"Value\":\"on\"},{\"Id\":\"X.Y\",\"Value\":\"rm -rf\"}]}");
                var s = new SettingsStore(h.Paths, NullLogger.Instance).Load();
                Assert.Single(s.Preferences);
            }
        }

        // ---------------------------------------------------------------- Admin helper choices

        [Fact]
        public void Choice_lists_for_the_admin_helper_round_trip_and_reject_bad_input()
        {
            var sets = new[] { new ChoiceSet { FeatureId = "APP.BROKEN_REMOVE_MACHINE", Ids = new List<string> { "M64|Gone App", "M32|{guid}" } } };
            var decoded = ElevationRules.DecodeChoices(ElevationRules.EncodeChoices(sets));
            Assert.Equal("M64|Gone App", decoded.Single().Ids[0]);

            Assert.Null(ElevationRules.DecodeChoices("not base64!"));
            Assert.Null(ElevationRules.DecodeChoices(ElevationRules.EncodeChoices(new[] { new ChoiceSet { FeatureId = "bad id; calc", Ids = new List<string>() } })));
            Assert.Null(ElevationRules.DecodeChoices(ElevationRules.EncodeChoices(new[] { new ChoiceSet { FeatureId = "A.B", Ids = new List<string> { "x\u0000y" } } })));
            Assert.Null(ElevationRules.DecodeChoices(new string('A', ElevationRules.MaxChoicesArg + 4)));
        }

        [Fact]
        public void Worker_entry_refuses_malformed_choices_before_doing_anything()
        {
            using (var h = new TestHarness())
            {
                var code = ElevatedWorker.Run(new[] { "--worker", "SWAT-" + new string('a', 32), "APP.BROKEN_REMOVE_MACHINE", "--choices", "@@@" },
                    new FeatureRegistry(), h.Os, h.Registry, NullLogger.Instance);
                Assert.Equal(66, code);
            }
        }

        // ---------------------------------------------------------------- APP.UPGRADE

        [Fact]
        public async Task Upgrade_updates_only_selected_safe_ids_one_call_each_and_never_all()
        {
            using (var h = new TestHarness())
            {
                var calls = new List<string>();
                var proc = new ScriptedProcess(calls);
                h.Services.Process = proc;
                var f = new WingetUpgradeFeature(h.Services);
                f.SetSelectedChoices(new[] { "Git.Git", "Bad Id; calc", "--all" });
                Assert.Equal(new[] { "Git.Git" }, f.SelectedChoices.ToArray());

                var batch = await h.NewEngine().RunAsync(new List<IFeature> { f }, null, CancellationToken.None);
                Assert.Equal(OperationStatus.Success, batch.Operations.Single().StatusValue);
                Assert.Contains(calls, c => c == "upgrade --id Git.Git --exact --disable-interactivity --accept-package-agreements");
                Assert.DoesNotContain(calls, c => c.Contains("--all"));
                Assert.Equal(1, calls.Count(c => c.Contains("--id")));
            }
        }

        private sealed class ScriptedProcess : IProcessRunner
        {
            private readonly List<string> _calls;
            private bool _upgraded;
            public ScriptedProcess(List<string> calls) { _calls = calls; }
            public bool IsAvailable(string tool) { return true; }
            public Task<int> RunAsync(string tool, string args, ToolEncoding e, Action<string> onLine, CancellationToken ct, bool kill)
            {
                _calls.Add(args);
                if (args.StartsWith("upgrade --id", StringComparison.Ordinal)) { _upgraded = true; return Task.FromResult(0); }
                onLine("Name                 Id                 Version  Available Source");
                onLine("------------------------------------------------------------------");
                if (!_upgraded) onLine("Git                  Git.Git            2.40.0   2.45.1    winget");
                onLine("Other                Other.App          1.0      1.1       winget");
                return Task.FromResult(0);
            }
        }
    }
}
