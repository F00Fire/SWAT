using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SWAT.Core;
using SWAT.Operations;
using SWAT.Windows;
using Xunit;

namespace SWAT.Tests
{
    /// <summary>Scriptable fake for tools: decides output and exit code per call.</summary>
    public sealed class RuleProcess : IProcessRunner
    {
        public readonly List<string> Calls = new List<string>();
        public Func<string, string, Tuple<int, string[]>> Handler = (t, a) => Tuple.Create(0, new string[0]);
        public bool Available = true;
        public bool IsAvailable(string tool) { return Available; }
        public Task<int> RunAsync(string tool, string args, ToolEncoding e, Action<string> onLine, CancellationToken ct, bool kill)
        {
            Calls.Add(tool + " " + args);
            var r = Handler(tool, args);
            foreach (var l in r.Item2) if (onLine != null) onLine(l);
            return Task.FromResult(r.Item1);
        }

        public static string Script(string args)
        {
            var b64 = args.Substring(ToolArgs.PsPrefix.Length);
            return Encoding.Unicode.GetString(Convert.FromBase64String(b64));
        }
    }

    public sealed class FakeRecycler : IRecycler
    {
        public readonly List<string> Moved = new List<string>();
        public bool SendToRecycleBin(string path, out string error)
        {
            error = null;
            if (!File.Exists(path)) { error = "gone"; return false; }
            File.Delete(path);
            Moved.Add(path);
            return true;
        }
    }

    public class V14Tests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "swat-v14-" + Guid.NewGuid().ToString("N"));
        public V14Tests() { Directory.CreateDirectory(_dir); }
        public void Dispose() { TestHarness.ForceDelete(_dir); }

        private string MakeFile(string rel, int size, byte fill = 1)
        {
            var p = Path.Combine(_dir, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(p));
            File.WriteAllBytes(p, Enumerable.Repeat(fill, size).ToArray());
            return p;
        }

        // ---------------------------------------------------------------- CLEAN.BROWSER (T18)

        [Fact]
        public async Task Browser_cache_cleans_only_cache_folders_and_skips_when_browser_open()
        {
            var cache = MakeFile(@"Google\Chrome\User Data\Default\Cache\Cache_Data\f_000001", 1000);
            var cookies = MakeFile(@"Google\Chrome\User Data\Default\Network\Cookies", 10);
            var logins = MakeFile(@"Google\Chrome\User Data\Default\Login Data", 10);
            var browsers = BrowserLocator.Find(_dir);
            var chrome = browsers.Single(b => b.Key == "CHROME");
            Assert.All(chrome.CacheRoots, r => Assert.Contains("Cache", r));

            using (var h = new TestHarness())
            {
                bool open = true;
                var f = new BrowserCacheFeature(h.Services, chrome, _dir, () => open);
                Assert.Equal(Availability.Unavailable, (await f.DetectAsync(CancellationToken.None)).Availability);
                var skipped = await h.NewEngine().RunAsync(new List<IFeature> { f }, null, CancellationToken.None);
                Assert.Equal(OperationStatus.Skipped, skipped.Operations.Single().StatusValue);
                Assert.True(File.Exists(cache));

                open = false;
                var b = await h.NewEngine().RunAsync(new List<IFeature> { f }, null, CancellationToken.None);
                Assert.Equal(OperationStatus.Success, b.Operations.Single().StatusValue);
                Assert.False(File.Exists(cache));
                Assert.True(File.Exists(cookies), "cookies must never be touched");
                Assert.True(File.Exists(logins), "saved passwords must never be touched");
                Assert.Equal(1000, b.Operations.Single().BytesAffected);
            }
        }

        // ---------------------------------------------------------------- CLEAN.LARGE / CLEAN.DUPLICATES

        [Fact]
        public void File_review_finds_large_and_exact_duplicates_only_and_skips_hidden_files()
        {
            var a = MakeFile(@"Docs\a.bin", 3000, 7);
            var b = MakeFile(@"Docs\sub\b.bin", 3000, 7);
            var c = MakeFile(@"Docs\c.bin", 3000, 8);   // same size, different content
            var big = MakeFile(@"Docs\big.iso", 9000);
            var hidden = MakeFile(@"Docs\hidden.bin", 3000, 7);
            File.SetAttributes(hidden, FileAttributes.Hidden);

            var scanner = new FileReviewScanner(new[] { Path.Combine(_dir, "Docs") }, largeBytes: 8000, minDuplicateBytes: 1000);
            var r = scanner.Scan(null, CancellationToken.None);
            Assert.Equal(big, r.Large.Single().Path);
            var g = r.Duplicates.Single();
            Assert.Equal(new[] { a, b }.OrderBy(x => x, StringComparer.OrdinalIgnoreCase), g.Paths);
            Assert.DoesNotContain(c, g.Paths);
            Assert.DoesNotContain(hidden, g.Paths);
            Assert.False(scanner.IsInsideRoots(Path.Combine(_dir, "outside.bin")));
        }

        [Fact]
        public async Task Duplicate_removal_always_keeps_one_copy_and_refuses_files_outside_reviewed_folders()
        {
            var a = MakeFile(@"Docs\a.bin", 2000, 3);
            var b = MakeFile(@"Docs\b.bin", 2000, 3);
            var outside = MakeFile(@"Other\x.bin", 10);
            var scanner = new FileReviewScanner(new[] { Path.Combine(_dir, "Docs") }, 1L << 40, 1000);
            var result = scanner.Scan(null, CancellationToken.None);
            using (var h = new TestHarness())
            {
                var rec = new FakeRecycler();
                h.Services.Recycler = rec;
                var f = new RecycleFilesFeature(h.Services, RecycleFilesFeature.DuplicatesId, scanner, () => result.Duplicates);
                f.SetSelectedChoices(new[] { a, b, outside });
                var batch = await h.NewEngine().RunAsync(new List<IFeature> { f }, null, CancellationToken.None);
                Assert.Single(rec.Moved);
                Assert.True(File.Exists(a) || File.Exists(b), "one copy must remain");
                Assert.True(File.Exists(outside));
                Assert.Equal(Reversibility.Manual.ToString(), batch.Operations.Single().Reversibility);
            }
        }

        // ---------------------------------------------------------------- APP.UNINSTALL

        [Fact]
        public void Uninstall_commands_are_parsed_and_scripts_or_missing_uninstallers_refused()
        {
            string exe, args, err;
            Assert.True(UninstallCommand.TryParse("MsiExec.exe /I{11111111-2222-3333-4444-555555555555}", f => true, out exe, out args, out err));
            Assert.EndsWith("msiexec.exe", exe, StringComparison.OrdinalIgnoreCase);
            Assert.Equal("/x {11111111-2222-3333-4444-555555555555}", args);

            Assert.True(UninstallCommand.TryParse("\"C:\\Apps\\Tool\\unins000.exe\" /SILENT", f => true, out exe, out args, out err));
            Assert.Equal(@"C:\Apps\Tool\unins000.exe", exe);
            Assert.Equal("/SILENT", args);

            Assert.False(UninstallCommand.TryParse("rundll32.exe C:\\x.dll,Uninstall", f => true, out exe, out args, out err));
            Assert.False(UninstallCommand.TryParse("cmd.exe /c del *", f => true, out exe, out args, out err));
            Assert.False(UninstallCommand.TryParse(@"C:\gone\u.exe", f => false, out exe, out args, out err));
            Assert.Contains("Clean & Fix", err);
            Assert.False(UninstallCommand.TryParse("MsiExec.exe /X", f => true, out exe, out args, out err));
        }

        [Fact]
        public async Task Uninstall_reports_success_only_when_the_listing_actually_disappears()
        {
            using (var h = new TestHarness())
            {
                const string root = @"Software\Microsoft\Windows\CurrentVersion\Uninstall";
                Action<string, string> add = (k, n) =>
                {
                    var s = RegistryValueSnapshot.ForTarget(new RegistryTarget(RegHive.CurrentUser, root + "\\" + k, "DisplayName")); s.Kind = "String"; s.Data = n; h.Registry.SeedValue(s);
                    var u = RegistryValueSnapshot.ForTarget(new RegistryTarget(RegHive.CurrentUser, root + "\\" + k, "UninstallString")); u.Kind = "String"; u.Data = @"C:\Apps\" + k + @"\u.exe"; h.Registry.SeedValue(u);
                };
                add("Works", "Works App");
                add("Stays", "Stubborn App");
                var started = new List<string>();
                var f = new AppUninstallFeature(h.Services, (exe, a, ct) =>
                {
                    started.Add(exe);
                    if (exe.Contains("Works"))
                    {
                        foreach (var v in h.Registry.ReadAllValues(RegHive.CurrentUser, RegViewKind.Registry64, root + @"\Works").ToList()) h.Registry.DeleteValue(v.ToTarget());
                        h.Registry.DeleteKeyIfEmpty(RegHive.CurrentUser, RegViewKind.Registry64, root + @"\Works");
                    }
                    return 0;
                }, p => true, TimeSpan.Zero);
                f.SetSelectedChoices(new[] { BrokenListingScanner.ChoiceIdFor(RegHive.CurrentUser, RegViewKind.Registry64, "Works"), BrokenListingScanner.ChoiceIdFor(RegHive.CurrentUser, RegViewKind.Registry64, "Stays") });
                var op = (await h.NewEngine().RunAsync(new List<IFeature> { f }, null, CancellationToken.None)).Operations.Single();
                Assert.Equal(OperationStatus.Partial, op.StatusValue);
                Assert.Equal(2, started.Count);
                Assert.Contains("Stubborn App", op.Message);
            }
        }

        // ---------------------------------------------------------------- APP.BLOAT_* (T19)

        private const string AppxJson = "[{\"Name\":\"Microsoft.BingNews\",\"FullName\":\"Microsoft.BingNews_4.55.1.0_x64__8wekyb3d8bbwe\",\"Publisher\":\"CN=Microsoft\",\"Version\":\"4.55.1.0\",\"NonRemovable\":false,\"SignatureKind\":\"Store\"},"
            + "{\"Name\":\"Microsoft.WindowsStore\",\"FullName\":\"Microsoft.WindowsStore_22401.1.0.0_x64__8wekyb3d8bbwe\",\"Publisher\":\"CN=Microsoft\",\"Version\":\"1\",\"NonRemovable\":false,\"SignatureKind\":\"Store\"},"
            + "{\"Name\":\"Microsoft.SecHealthUI\",\"FullName\":\"Microsoft.SecHealthUI_1000.0.0.0_x64__8wekyb3d8bbwe\",\"Publisher\":\"CN=Microsoft\",\"Version\":\"1\",\"NonRemovable\":true,\"SignatureKind\":\"System\"},"
            + "{\"Name\":\"Contoso.Game\",\"FullName\":\"Contoso.Game_1.0.0.0_x64__abcdefghijklm\",\"Publisher\":\"CN=Contoso\",\"Version\":\"1\",\"NonRemovable\":false,\"SignatureKind\":\"Store\"}]";

        [Fact]
        public async Task Bloat_scan_offers_only_allow_listed_unprotected_packages_and_removal_is_verified()
        {
            using (var h = new TestHarness())
            {
                bool removed = false;
                var p = new RuleProcess();
                p.Handler = (tool, args) =>
                {
                    var s = RuleProcess.Script(args);
                    if (s.Contains("Remove-AppxPackage")) { Assert.Contains("'Microsoft.BingNews_4.55.1.0_x64__8wekyb3d8bbwe'", s); removed = true; return Tuple.Create(0, new[] { "OK|Microsoft.BingNews_4.55.1.0_x64__8wekyb3d8bbwe" }); }
                    return Tuple.Create(0, new[] { "#< CLIXML", removed ? AppxJson.Replace("Microsoft.BingNews_4.55.1.0_x64__8wekyb3d8bbwe", "Microsoft.Other_1.0.0.0_x64__8wekyb3d8bbwe").Replace("\"Microsoft.BingNews\"", "\"Microsoft.Other\"") : AppxJson });
                };
                h.Services.Process = p;
                var f = new BloatRemoveFeature(h.Services);
                var d = await f.DetectAsync(CancellationToken.None);
                Assert.Equal(new[] { "Microsoft.BingNews_4.55.1.0_x64__8wekyb3d8bbwe" }, d.Choices.Select(c => c.Id).ToArray());

                f.SetSelectedChoices(new[] { "Microsoft.BingNews_4.55.1.0_x64__8wekyb3d8bbwe", "Microsoft.WindowsStore_22401.1.0.0_x64__8wekyb3d8bbwe", "x'; Remove-Item C:\\ -Recurse; '" });
                Assert.Equal(2, f.SelectedChoices.Count);
                var op = (await h.NewEngine().RunAsync(new List<IFeature> { f }, null, CancellationToken.None)).Operations.Single();
                Assert.Equal(OperationStatus.Success, op.StatusValue);
                Assert.True(op.VerificationPassed);
                Assert.DoesNotContain(p.Calls, c => RuleProcess.Script(c.Substring("powershell ".Length)).Contains("WindowsStore_"));
            }
        }

        [Fact]
        public void Protected_packages_are_never_removable()
        {
            foreach (var n in new[] { "Microsoft.WindowsStore", "Microsoft.MicrosoftEdge.Stable", "Microsoft.WebView2Runtime", "Microsoft.UI.Xaml.2.8", "Microsoft.VCLibs.140.00", "Microsoft.SecHealthUI", "Windows.Shell", "MicrosoftWindows.Client.CBS" })
                Assert.True(BloatCatalog.IsProtected(n), n);
            Assert.All(BloatCatalog.Entries.Keys, k => Assert.False(BloatCatalog.IsProtected(k), k));
        }

        // ---------------------------------------------------------------- PERF.POWER

        [Fact]
        public async Task Power_plan_parses_localised_output_switches_verifies_and_undoes()
        {
            var active = "381b4222-f694-41f0-9685-ff5bb260df2e";
            var p = new RuleProcess();
            p.Handler = (tool, args) =>
            {
                if (args.StartsWith("/setactive ")) { active = args.Substring(11); return Tuple.Create(0, new string[0]); }
                return Tuple.Create(0, new[]
                {
                    "Energieschemas",
                    "GUID des Energieschemas: 381b4222-f694-41f0-9685-ff5bb260df2e  (Ausbalanciert)" + (active.StartsWith("381b") ? " *" : ""),
                    "GUID des Energieschemas: 8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c  (Höchstleistung)" + (active.StartsWith("8c5e") ? " *" : "")
                });
            };
            using (var h = new TestHarness())
            {
                h.Services.Process = p;
                var pref = PowerPlanPreference.TryCreate(h.Services);
                Assert.NotNull(pref);
                Assert.Equal("381b4222f69441f09685ff5bb260df2e", (await pref.DetectAsync(CancellationToken.None)).CurrentKey);
                var f = pref.CreateChange(PreferenceCatalogV14.HighPerformance);
                var op = (await h.NewEngine().RunAsync(new List<IFeature> { f }, null, CancellationToken.None)).Operations.Single();
                Assert.Equal(OperationStatus.Success, op.StatusValue);
                Assert.StartsWith("8c5e", active);

                var reg = new FeatureRegistry(); reg.Register(new PowerPlanFeature(h.Services, "00000000-0000-0000-0000-000000000000"));
                var hist = new HistoryService(h.Store, reg, h.Os, NullLogger.Instance, h.Registry);
                var rb = await hist.RollbackAsync(hist.List().First(e => e.Operation.OperationId == op.OperationId), false, CancellationToken.None);
                Assert.Equal(OperationStatus.Success, rb.Status);
                Assert.StartsWith("381b", active);
            }
        }

        // ---------------------------------------------------------------- START.TASKS

        [Fact]
        public void Task_paths_with_script_characters_or_microsoft_tasks_are_refused()
        {
            Assert.Matches(ScheduledTasks.PathRule, @"\Contoso\Updater");
            Assert.DoesNotMatch(ScheduledTasks.PathRule, @"\x'; Remove-Item C:\");
            Assert.DoesNotMatch(ScheduledTasks.PathRule, @"\Contoso\*");
            Assert.False(ScheduledTasks.IsEligible(new TaskInfo { Path = @"\Microsoft\Windows\Defrag\ScheduledDefrag", State = "Ready" }));
            Assert.Throws<ArgumentException>(() => ScheduledTasks.ToggleScript("bad'path", true));
            var s = ScheduledTasks.ToggleScript(@"\Contoso\Updater Task", false);
            Assert.Contains("-TaskPath '\\Contoso\\' -TaskName 'Updater Task'", s);
            Assert.Contains("Disable-ScheduledTask", s);
        }

        [Fact]
        public async Task Task_toggle_needs_admin_changes_only_offered_tasks_and_verifies()
        {
            var state = "Ready";
            var p = new RuleProcess();
            p.Handler = (tool, args) =>
            {
                var s = RuleProcess.Script(args);
                if (s.Contains("Disable-ScheduledTask")) { state = "Disabled"; return Tuple.Create(0, new[] { "OK|Disabled" }); }
                return Tuple.Create(0, new[] { "[{\"Path\":\"\\\\Contoso\\\\Updater\",\"State\":\"" + state + "\",\"Author\":\"Contoso\",\"Action\":\"C:\\\\c\\\\u.exe\"}]" });
            };
            using (var h = new TestHarness())
            {
                h.Services.Process = p;
                var prefs = PreferenceCatalogV14.CreateTasks(h.Services, CancellationToken.None);
                var pref = prefs.Single();
                Assert.Equal("on", (await pref.DetectAsync(CancellationToken.None)).CurrentKey);
                var f = pref.CreateChange("off");
                Assert.True(f.Metadata.NeedsAdmin);

                h.Os.Info.IsElevated = false;
                Assert.Equal(OperationStatus.Skipped, (await h.NewEngine().RunAsync(new List<IFeature> { f }, null, CancellationToken.None)).Operations.Single().StatusValue);
                h.Os.Info.IsElevated = true;
                var op = (await h.NewEngine().RunAsync(new List<IFeature> { f }, null, CancellationToken.None)).Operations.Single();
                Assert.Equal(OperationStatus.Success, op.StatusValue);
                Assert.True(op.VerificationPassed);
                Assert.Equal("Disabled", state);
            }
        }

        // ---------------------------------------------------------------- Admin helper payload + all-users undo

        [Fact]
        public void Payload_round_trips_and_rejects_bad_input()
        {
            string id, data;
            Assert.True(ElevationRules.TryDecodePayload(ElevationRules.EncodePayload("APP.BROKEN_RESTORE_MACHINE", "[1]"), out id, out data));
            Assert.Equal("[1]", data);
            Assert.False(ElevationRules.TryDecodePayload(ElevationRules.EncodePayload("bad id;", "x"), out id, out data));
            Assert.False(ElevationRules.TryDecodePayload("%%%", out id, out data));
            Assert.False(ElevationRules.TryDecodePayload(new string('A', ElevationRules.MaxPayloadArg + 4), out id, out data));
        }

        [Fact]
        public async Task Listing_restore_accepts_only_uninstall_entries_and_never_overwrites()
        {
            using (var h = new TestHarness())
            {
                h.Os.Info.IsElevated = true;
                var key = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Gone";
                var v = RegistryValueSnapshot.ForTarget(new RegistryTarget(RegHive.LocalMachine, key, "DisplayName")); v.Exists = true; v.KeyExisted = true; v.Kind = "String"; v.Data = "Gone App";

                var f = new BrokenListingRestoreFeature(h.Services);
                f.SetPayload(JsonFile.SerializeCompact(new List<RegistryValueSnapshot> { v }));
                var op = (await h.NewEngine().RunAsync(new List<IFeature> { f }, null, CancellationToken.None)).Operations.Single();
                Assert.Equal(OperationStatus.Success, op.StatusValue);
                Assert.Equal("Gone App", h.Registry.ReadValue(v.ToTarget()).Data);

                var again = new BrokenListingRestoreFeature(h.Services);
                v.Data = "Changed"; again.SetPayload(JsonFile.SerializeCompact(new List<RegistryValueSnapshot> { v }));
                Assert.Equal(OperationStatus.Skipped, (await h.NewEngine().RunAsync(new List<IFeature> { again }, null, CancellationToken.None)).Operations.Single().StatusValue);
                Assert.Equal("Gone App", h.Registry.ReadValue(v.ToTarget()).Data);

                var evil = RegistryValueSnapshot.ForTarget(new RegistryTarget(RegHive.LocalMachine, @"Software\Microsoft\Windows\CurrentVersion\Run", "x")); evil.Exists = true; evil.Kind = "String"; evil.Data = "calc.exe";
                var bad = new BrokenListingRestoreFeature(h.Services);
                bad.SetPayload(JsonFile.SerializeCompact(new List<RegistryValueSnapshot> { evil }));
                Assert.Equal(Availability.Unavailable, (await bad.DetectAsync(CancellationToken.None)).Availability);
                Assert.False(h.Registry.ReadValue(evil.ToTarget()).Exists);
            }
        }

        // ---------------------------------------------------------------- Profiles, presets, migration (T17)

        [Fact]
        public void Profiles_switch_stage_and_delete_without_touching_windows()
        {
            using (var h = new TestHarness())
            {
                var store = new PreferenceStore(new SettingsStore(h.Paths, NullLogger.Instance));
                store.Set("EXP.EXTENSIONS", "on");
                Assert.True(store.CreateProfile("Gaming", PreferenceCatalogV14.Presets["Gaming"]));
                Assert.Equal("Gaming", store.ActiveProfile);
                Assert.Null(store.Get("EXP.EXTENSIONS"));
                Assert.Equal("reduce", store.Get("PRIV.SUGGESTIONS"));
                Assert.False(store.CreateProfile("gaming", new PreferenceValue[0]), "names are unique");
                Assert.False(store.CreateProfile("<bad>", new PreferenceValue[0]));

                store.SwitchProfile("My PC");
                Assert.Equal("on", new PreferenceStore(new SettingsStore(h.Paths, NullLogger.Instance)).Get("EXP.EXTENSIONS"));
                Assert.True(store.DeleteActiveProfile());
                Assert.Equal("Gaming", store.ActiveProfile);
                Assert.Equal(0, h.Registry.WriteCount);
            }
        }

        [Fact]
        public void Old_settings_are_migrated_including_renamed_ids()
        {
            using (var h = new TestHarness())
            {
                Directory.CreateDirectory(h.Paths.Root);
                File.WriteAllText(h.Paths.SettingsFile, "{\"SchemaVersion\":2,\"Preferences\":[{\"Id\":\"PRIV.ADS_ID\",\"Value\":\"off\"}]}");
                var s = new SettingsStore(h.Paths, NullLogger.Instance).Load();
                Assert.Equal(3, s.SchemaVersion);
                Assert.Equal("PRIV.AD_ID", s.Preferences.Single().Id);
                Assert.Equal("My PC", s.ActiveProfile);
                File.WriteAllText(h.Paths.SettingsFile, "{\"SchemaVersion\":1,\"LastPage\":\"Dashboard\",\"OnlyShowAvailable\":false}");
                Assert.Empty(new SettingsStore(h.Paths, NullLogger.Instance).Load().Preferences);
            }
        }

        [Fact]
        public void Preset_ids_all_exist_in_the_preference_catalogue()
        {
            using (var h = new TestHarness())
            {
                h.Services.Process = new RuleProcess { Available = false };
                var ids = new HashSet<string>(PreferenceCatalog.CreateStatic(h.Services).Select(p => p.Id)) { "PERF.POWER" };
                foreach (var v in PreferenceCatalogV14.Presets.Values.SelectMany(x => x)) Assert.Contains(v.Id, ids);
            }
        }

        // ---------------------------------------------------------------- EXP.THEME, new Start/taskbar options

        [Fact]
        public async Task Colour_mode_switches_both_values_and_reports_mixed()
        {
            using (var h = new TestHarness())
            {
                var a = new RegistryTarget(RegHive.CurrentUser, ThemePreference.Key, "AppsUseLightTheme");
                var b = new RegistryTarget(RegHive.CurrentUser, ThemePreference.Key, "SystemUsesLightTheme");
                h.Registry.SeedDword(a, 1); h.Registry.SeedDword(b, 0);
                var pref = new ThemePreference(h.Services);
                Assert.Null((await pref.DetectAsync(CancellationToken.None)).CurrentKey);
                await h.NewEngine().RunAsync(new List<IFeature> { pref.CreateChange("dark") }, null, CancellationToken.None);
                Assert.Equal("dark", (await pref.DetectAsync(CancellationToken.None)).CurrentKey);
                Assert.Equal(0, h.Registry.ReadValue(a).AsInt());
            }
        }

        [Fact]
        public async Task Taskbar_search_shows_windows_default_when_unset_and_applies_a_choice()
        {
            using (var h = new TestHarness())
            {
                h.Services.Process = new RuleProcess { Available = false };
                var pref = PreferenceCatalog.CreateStatic(h.Services).Single(p => p.Id == "EXP.TASKBAR_SEARCH");
                var st = await pref.DetectAsync(CancellationToken.None);
                Assert.Null(st.CurrentKey);
                Assert.Equal("Windows default", st.CurrentLabel);
                Assert.True(PreferencePlanner.NeedsChange(pref, st, "icon"));
                await h.NewEngine().RunAsync(new List<IFeature> { pref.CreateChange("icon") }, null, CancellationToken.None);
                Assert.Equal("icon", (await pref.DetectAsync(CancellationToken.None)).CurrentKey);
            }
        }

        // ---------------------------------------------------------------- NET.PORTCHECK, logging privacy (T24)

        [Fact]
        public void Port_check_input_is_validated()
        {
            string host, err; int port;
            Assert.True(PortChecker.TryParse("example.com", out host, out port, out err)); Assert.Equal(443, port);
            Assert.True(PortChecker.TryParse("http://example.com/path", out host, out port, out err)); Assert.Equal(80, port);
            Assert.True(PortChecker.TryParse("10.0.0.1:3389", out host, out port, out err)); Assert.Equal(3389, port);
            Assert.False(PortChecker.TryParse("example.com:99999", out host, out port, out err));
            Assert.False(PortChecker.TryParse("bad host; rm", out host, out port, out err));
        }

        [Fact]
        public void Logs_replace_the_users_profile_folder()
        {
            var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            Assert.Equal(@"%USERPROFILE%\Documents\x.txt", Redact.Text(profile + @"\Documents\x.txt"));
            var logDir = Path.Combine(_dir, "logs");
            var log = new FileLogger(logDir);
            log.Info("Deleted " + profile + @"\AppData\Local\Temp\a.tmp");
            var text = File.ReadAllText(Directory.GetFiles(logDir).Single());
            Assert.DoesNotContain(profile, text, StringComparison.OrdinalIgnoreCase);
        }

        // ---------------------------------------------------------------- Real tool adapter rules

        [Fact]
        public async Task Real_runner_accepts_only_encoded_scripts_for_powershell_and_runs_one()
        {
            var r = new ProcessRunner();
            await Assert.ThrowsAsync<ArgumentException>(() => r.RunAsync("powershell", "-Command Remove-Item C:\\", ToolEncoding.Utf8, null, CancellationToken.None, true));
            Assert.True(r.IsAvailable("powershell"));
            var lines = new List<string>();
            var exit = await r.RunAsync("powershell", ToolArgs.PowerShell("ConvertTo-Json -InputObject @(1,2) -Compress"), ToolEncoding.Utf8, l => { lock (lines) lines.Add(l); }, CancellationToken.None, true);
            Assert.Equal(0, exit);
            Assert.Contains("[1,2]", lines);
        }

        [Fact]
        public void Reminder_refuses_unsafe_paths()
        {
            Assert.False(MaintenanceReminder.IsSafeExePath(@"C:\it's\SWAT.exe"));
            Assert.False(MaintenanceReminder.IsSafeExePath("SWAT.exe"));
            Assert.False(MaintenanceReminder.IsSafeExePath(@"C:\nope\SWAT.exe"));
        }
    }
}
