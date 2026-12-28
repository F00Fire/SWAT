using System;
using System.Collections.Generic;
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
    /// <summary>Fake drive layer: records every call, never touches Windows.</summary>
    public sealed class FakeDriveApi : INetworkDriveApi
    {
        public readonly List<MappedDriveInfo> Drives = new List<MappedDriveInfo>();
        public readonly List<SavedLogin> Logins = new List<SavedLogin>();
        public readonly List<string> Connections = new List<string>();
        public readonly Dictionary<string, RememberedDrive> Remembered = new Dictionary<string, RememberedDrive>(StringComparer.OrdinalIgnoreCase);
        public readonly List<string> Calls = new List<string>();
        public int ConnectResult;
        public int SaveResult;
        public string LastPassword;
        /// <summary>Connections with files open: disconnecting them fails.</summary>
        public readonly HashSet<string> Busy = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public MappedDriveInfo Add(string letter, string path, bool connected = true, string user = "")
        {
            var d = new MappedDriveInfo { Letter = letter, RemotePath = path, Connected = connected, Remembered = true, UserName = user };
            Drives.Add(d);
            Remembered[letter] = new RememberedDrive { Letter = letter, Values = new List<Tuple<string, RegistryValueKind, object>> { Tuple.Create("RemotePath", RegistryValueKind.String, (object)path) } };
            if (connected) Connections.Add(letter + "|" + path);
            return d;
        }

        public List<MappedDriveInfo> ListDrives() { return Drives.ToList(); }
        public List<SavedLogin> ListSavedLogins() { return Logins.ToList(); }
        public List<string> ListConnections() { return Connections.ToList(); }

        public int Disconnect(string name, bool forget)
        {
            Calls.Add("Disconnect " + name + (forget ? " forget" : ""));
            if (Busy.Contains(name)) return 2401;
            Connections.RemoveAll(c => c.StartsWith(name + "|", StringComparison.OrdinalIgnoreCase) || string.Equals(c, name, StringComparison.OrdinalIgnoreCase));
            var d = Drives.FirstOrDefault(x => string.Equals(x.Letter, name, StringComparison.OrdinalIgnoreCase));
            if (d != null) { d.Connected = false; if (forget) { Drives.Remove(d); Remembered.Remove(name); } }
            return 0;
        }

        public int Connect(string letter, string remotePath, string userName, string password, bool remember)
        {
            Calls.Add("Connect " + letter + " " + remotePath + " " + userName);
            LastPassword = password;
            if (ConnectResult != 0) return ConnectResult;
            Drives.Add(new MappedDriveInfo { Letter = letter, RemotePath = remotePath, Connected = true, Remembered = remember, UserName = userName });
            if (remember) Remembered[letter] = new RememberedDrive { Letter = letter, Values = new List<Tuple<string, RegistryValueKind, object>>() };
            return 0;
        }

        public int SaveLogin(string target, string userName, string password)
        {
            Calls.Add("SaveLogin " + target + " " + userName);
            if (SaveResult != 0) return SaveResult;
            Logins.RemoveAll(l => l.Target == target);
            Logins.Add(new SavedLogin { Target = target, UserName = userName });
            return 0;
        }

        public int DeleteLogin(string target) { Calls.Add("DeleteLogin " + target); Logins.RemoveAll(l => string.Equals(l.Target, target, StringComparison.OrdinalIgnoreCase)); return 0; }

        public RememberedDrive ReadRemembered(string letter) { RememberedDrive r; return Remembered.TryGetValue(letter, out r) ? r : null; }

        public void WriteRemembered(RememberedDrive drive)
        {
            Calls.Add("WriteRemembered " + drive.Letter);
            Remembered[drive.Letter] = drive;
            var path = drive.Values.First(v => v.Item1 == "RemotePath").Item3 as string;
            Drives.Add(new MappedDriveInfo { Letter = drive.Letter, RemotePath = path, Connected = false, Remembered = true });
        }

        public void DeleteRemembered(string letter) { Calls.Add("DeleteRemembered " + letter); Remembered.Remove(letter); Drives.RemoveAll(d => d.Letter == letter); }
    }

    public sealed class ListLogger : ILogger
    {
        public readonly List<string> Lines = new List<string>();
        public void Info(string m) { Lines.Add(m); }
        public void Warn(string m) { Lines.Add(m); }
        public void Error(string m, Exception ex = null) { Lines.Add(m + (ex == null ? "" : " " + ex)); }
    }

    public class NetworkToolsTests
    {
        private const string Secret = "S3cret-Pa55!";

        // ---------------------------------------------------------------- Network drives

        [Fact]
        public void Lists_drives_with_the_saved_username_for_their_server()
        {
            var api = new FakeDriveApi();
            api.Add("Z:", @"\\nas\media");
            api.Add("Y:", @"\\files\team", true, "OFFICE\\anna");
            api.Logins.Add(new SavedLogin { Target = "nas", UserName = "bob" });
            var rows = new NetworkDrives(api, null).List();
            var z = rows.Single(r => r.Letter == "Z:");
            Assert.Equal("nas", z.Server);
            Assert.Equal("bob", z.UserName);
            Assert.True(z.HasSavedLogin);
            var y = rows.Single(r => r.Letter == "Y:");
            Assert.Equal("OFFICE\\anna", y.UserName);
            Assert.False(y.HasSavedLogin);
        }

        [Fact]
        public void Change_login_closes_old_connections_reconnects_and_saves_the_new_login()
        {
            var api = new FakeDriveApi();
            api.Add("Z:", @"\\nas\media");
            api.Add("X:", @"\\nas\backup");
            api.Connections.Add(@"\\nas\IPC$");
            api.Add("Y:", @"\\other\share");
            api.Logins.Add(new SavedLogin { Target = "nas", UserName = "bob" });
            var log = new ListLogger();

            var res = new NetworkDrives(api, log).ChangeLogin("Z:", "bob", Secret);

            Assert.True(res.Ok, res.Message);
            Assert.Contains("Disconnect X:", api.Calls);                 // other drive on the same server: closed, still remembered
            Assert.Contains(@"Disconnect \\nas\IPC$", api.Calls);
            Assert.DoesNotContain("Disconnect Y:", api.Calls);           // other servers left alone
            Assert.True(api.Remembered.ContainsKey("X:"));
            var connect = api.Calls.IndexOf(@"Connect Z: \\nas\media bob");
            Assert.True(connect > api.Calls.IndexOf("Disconnect Z: forget"));
            Assert.True(api.Calls.IndexOf("SaveLogin nas bob") > connect);
            Assert.Equal(Secret, api.LastPassword);
            Assert.Contains("Other drives on nas were disconnected", res.Message);
            Assert.DoesNotContain(log.Lines, l => l.Contains(Secret));    // the password is never logged
            Assert.DoesNotContain(Secret, res.Message);
        }

        [Fact]
        public void Wrong_password_puts_the_mapping_back_and_keeps_the_old_login()
        {
            var api = new FakeDriveApi { ConnectResult = 86 };
            api.Add("Z:", @"\\nas\media");
            api.Logins.Add(new SavedLogin { Target = "nas", UserName = "bob" });

            var res = new NetworkDrives(api, null).ChangeLogin("Z:", "bob", "wrong");

            Assert.False(res.Ok);
            Assert.Contains("username or password is wrong", res.Message);
            Assert.Contains("WriteRemembered Z:", api.Calls);
            Assert.True(api.Remembered.ContainsKey("Z:"));
            Assert.DoesNotContain(api.Calls, c => c.StartsWith("SaveLogin") || c.StartsWith("DeleteLogin"));
            Assert.Equal("bob", api.Logins.Single().UserName);
        }

        [Theory]
        [InlineData(1219, "another connection")]
        [InlineData(53, "Couldn't reach")]
        [InlineData(1326, "username or password is wrong")]
        public void Connection_errors_are_explained_in_plain_words(int code, string expected)
        {
            Assert.Contains(expected, NetworkDrives.Explain(code, "nas"));
        }

        [Fact]
        public void Change_login_needs_a_username_and_a_drive_that_still_exists()
        {
            var api = new FakeDriveApi();
            api.Add("Z:", @"\\nas\media");
            var d = new NetworkDrives(api, null);
            Assert.False(d.ChangeLogin("Z:", "  ", Secret).Ok);
            Assert.False(d.ChangeLogin("Q:", "bob", Secret).Ok);
            Assert.False(d.ChangeLogin("Z:\\..", "bob", Secret).Ok);
            Assert.Empty(api.Calls);
        }

        [Fact]
        public void Remove_forgets_the_drive_and_deletes_its_login_only_when_no_other_drive_uses_it()
        {
            var api = new FakeDriveApi();
            api.Add("Z:", @"\\nas\media");
            api.Add("X:", @"\\nas\backup");
            api.Logins.Add(new SavedLogin { Target = "nas", UserName = "bob" });
            var d = new NetworkDrives(api, null);

            var first = d.Remove("Z:", true);
            Assert.True(first.Ok, first.Message);
            Assert.Contains("kept because another drive uses it", first.Message);
            Assert.Contains(@"\\nas\media", first.Message);   // the path is shown so the drive can be mapped again
            Assert.Single(api.Logins);

            var second = d.Remove("X:", true);
            Assert.True(second.Ok);
            Assert.Contains("was deleted", second.Message);
            Assert.Empty(api.Logins);
            Assert.Empty(api.Drives);
        }

        [Fact]
        public void Remove_can_keep_the_saved_login()
        {
            var api = new FakeDriveApi();
            api.Add("Z:", @"\\nas\media");
            api.Logins.Add(new SavedLogin { Target = "nas", UserName = "bob" });
            Assert.True(new NetworkDrives(api, null).Remove("Z:", false).Ok);
            Assert.Single(api.Logins);
        }

        [Theory]
        [InlineData(@"\\nas\media", "nas")]
        [InlineData(@"\\192.168.1.5\share\sub", "192.168.1.5")]
        [InlineData(@"C:\folder", null)]
        [InlineData(@"\\nas", null)]
        public void Server_name_comes_from_the_path(string path, string server)
        {
            Assert.Equal(server, NetworkDrives.ServerOf(path));
        }

        [Fact]
        public void Odd_entries_from_windows_are_not_listed()
        {
            var api = new FakeDriveApi();
            api.Drives.Add(new MappedDriveInfo { Letter = "ZZ", RemotePath = @"\\nas\media" });
            api.Drives.Add(new MappedDriveInfo { Letter = "W:", RemotePath = @"\\nas\a|b" });
            api.Drives.Add(new MappedDriveInfo { Letter = "V:", RemotePath = "http://nas/share" });
            Assert.Empty(new NetworkDrives(api, null).List());
        }

        // ---------------------------------------------------------------- Saved network logins

        private static FakeDriveApi ServersWithLogins()
        {
            var api = new FakeDriveApi();
            api.Add("Y:", @"\\MEDIASRV\Media", true, "MicrosoftAccount\\someone");
            api.Add("Z:", @"\\NAS-01\Private");
            api.Connections.Add(@"\\MEDIASRV\IPC$");
            api.Logins.Add(new SavedLogin { Target = "MEDIASRV", UserName = "media", Saved = new DateTime(2026, 1, 2) });
            api.Logins.Add(new SavedLogin { Target = "NAS-01", UserName = "bob" });
            api.Logins.Add(new SavedLogin { Target = "TERMSRV/office-pc", UserName = "anna" });
            return api;
        }

        [Fact]
        public void Every_saved_login_is_listed_with_the_drives_that_use_it()
        {
            var rows = new NetworkLogins(ServersWithLogins(), null).List();
            Assert.Equal(new[] { "MEDIASRV", "NAS-01", "office-pc" }, rows.Select(r => r.Server).ToArray());
            Assert.Equal(new[] { "Y:" }, rows[0].Drives);
            Assert.True(rows[0].Connected);
            Assert.True(rows[2].RemoteDesktop);
            Assert.False(rows[2].Connected);
        }

        [Fact]
        public void Removing_one_login_leaves_the_others_and_their_connections_alone()
        {
            var api = ServersWithLogins();
            var res = new NetworkLogins(api, null).Remove(new[] { "MEDIASRV" });
            Assert.True(res.Ok, res.Message);
            Assert.Equal(new[] { "NAS-01", "TERMSRV/office-pc" }, api.Logins.Select(l => l.Target).ToArray());
            Assert.Contains("Disconnect Y:", api.Calls);
            Assert.Contains(@"Disconnect \\MEDIASRV\IPC$", api.Calls);
            Assert.DoesNotContain(api.Calls, c => c.Contains("Z:") || c.Contains("NAS-01"));
            Assert.True(api.Remembered.ContainsKey("Y:"), "the mapped drive stays");
        }

        [Fact]
        public void Remove_all_takes_every_listed_login()
        {
            var api = ServersWithLogins();
            var logins = new NetworkLogins(api, null);
            Assert.True(logins.Remove(logins.List().Select(r => r.Target)).Ok);
            Assert.Empty(api.Logins);
        }

        [Fact]
        public void Open_files_are_not_forced_closed_and_are_reported()
        {
            var api = ServersWithLogins();
            api.Busy.Add("Y:");
            var res = new NetworkLogins(api, null).Remove(new[] { "MEDIASRV" });
            Assert.Contains("files are open: Y:", res.Message);
            Assert.DoesNotContain(api.Logins, l => l.Target == "MEDIASRV");

            var drive = new NetworkDrives(api, null);
            api.Calls.Clear();
            Assert.False(drive.ChangeLogin("Y:", "media", Secret).Ok);
            Assert.False(drive.Remove("Y:", true).Ok);
            Assert.DoesNotContain(api.Calls, c => c.StartsWith("Connect ") || c.StartsWith("DeleteLogin") || c.StartsWith("SaveLogin"));
        }

        [Fact]
        public void A_drive_signed_in_with_a_saved_login_shows_that_username_not_the_windows_account()
        {
            var y = new NetworkDrives(ServersWithLogins(), null).List().Single(r => r.Letter == "Y:");
            Assert.Equal("media", y.UserName);
        }

        // ---------------------------------------------------------------- Bluetooth

        private const string Headphones = "Bluetooth#Bluetooth00:11:22:33:44:55-66:77:88:99:aa:bb";
        private const string Mouse = "BluetoothLE#BluetoothLE00:11:22:33:44:55-d1:22:33:44:55:66";
        private const string Keyboard = "BluetoothLE#BluetoothLE00:11:22:33:44:55-aa:bb:cc:dd:ee:ff";

        [Theory]
        [InlineData(Headphones, true)]
        [InlineData(Mouse, true)]
        [InlineData("Bluetooth#Bluetooth00:11:22:33:44:55-66:77:88:99:aa:bb'; Remove-Item C:\\ -Recurse; '", false)]
        [InlineData("USB#VID_1234", false)]
        [InlineData("", false)]
        public void Only_real_bluetooth_ids_are_accepted(string id, bool ok)
        {
            Assert.Equal(ok, BluetoothDevices.IdRule.IsMatch(id));
        }

        [Fact]
        public void Remove_script_contains_only_valid_ids()
        {
            var s = BluetoothDevices.RemoveScript(new[] { Headphones, "bad'id", Headphones });
            Assert.Contains("'" + Headphones + "'", s);
            Assert.DoesNotContain("bad'id", s);
            Assert.Single(System.Text.RegularExpressions.Regex.Matches(s, System.Text.RegularExpressions.Regex.Escape(Headphones)).Cast<object>());
            Assert.Throws<ArgumentException>(() => BluetoothDevices.RemoveScript(new[] { "nope" }));
        }

        private static string ListJson()
        {
            return "[{\"Id\":\"" + Headphones + "\",\"Name\":\"Old headphones\",\"Kind\":\"Classic\",\"Connected\":\"No\"},"
                 + "{\"Id\":\"" + Mouse + "\",\"Name\":\"Old mouse\",\"Kind\":\"LE\",\"Connected\":\"No\"},"
                 + "{\"Id\":\"" + Keyboard + "\",\"Name\":\"Keyboard\",\"Kind\":\"LE\",\"Connected\":\"Yes\"}]";
        }

        private static BluetoothRemoveFeature Feature(RuleProcess p)
        {
            return new BluetoothRemoveFeature(new FeatureServices { Os = new FakeOs(), Process = p, Log = NullLogger.Instance });
        }

        [Fact]
        public async Task Connected_devices_are_listed_but_never_removed()
        {
            var calls = new List<string>();
            var p = new RuleProcess
            {
                Handler = (t, a) =>
                {
                    var script = RuleProcess.Script(a);
                    calls.Add(script);
                    if (script.Contains("UnpairAsync")) return Tuple.Create(0, new[] { "OK|" + Headphones + "|Unpaired", "OK|" + Mouse + "|Unpaired" });
                    return Tuple.Create(0, new[] { ListJson() });
                }
            };
            var f = Feature(p);
            f.SetSelectedChoices(new[] { Headphones, Mouse, Keyboard });
            var d = (await f.DetectAsync(CancellationToken.None));
            Assert.Equal(3, d.Choices.Count);
            Assert.Equal("LE|Yes", d.Choices.Single(c => c.Id == Keyboard).Detail);

            var res = (await f.ApplyAsync(null, CancellationToken.None));
            var unpair = calls.Single(c => c.Contains("UnpairAsync"));
            Assert.Contains(Headphones, unpair);
            Assert.Contains(Mouse, unpair);
            Assert.DoesNotContain(Keyboard, unpair);
            Assert.Equal(OperationStatus.Success, res.Status);
            Assert.Contains("pair it again", res.Message);
        }

        [Fact]
        public async Task A_device_that_connects_before_removal_is_reported_not_removed()
        {
            var p = new RuleProcess
            {
                Handler = (t, a) => RuleProcess.Script(a).Contains("UnpairAsync")
                    ? Tuple.Create(0, new[] { "ERR|" + Headphones + "|Connected" })
                    : Tuple.Create(0, new[] { ListJson() })
            };
            var f = Feature(p);
            f.SetSelectedChoices(new[] { Headphones });
            await f.DetectAsync(CancellationToken.None);
            var res = (await f.ApplyAsync(null, CancellationToken.None));
            Assert.Equal(OperationStatus.Failed, res.Status);
            Assert.Contains("connected right now", res.Skipped.Single().Reason);
        }

        [Fact]
        public async Task Verify_fails_when_windows_still_lists_a_removed_device()
        {
            var p = new RuleProcess
            {
                Handler = (t, a) => RuleProcess.Script(a).Contains("UnpairAsync")
                    ? Tuple.Create(0, new[] { "OK|" + Headphones + "|Unpaired" })
                    : Tuple.Create(0, new[] { ListJson() })
            };
            var f = Feature(p);
            f.SetSelectedChoices(new[] { Headphones });
            await f.DetectAsync(CancellationToken.None);
            await f.ApplyAsync(null, CancellationToken.None);
            var v = (await f.VerifyAsync(CancellationToken.None));
            Assert.False(v.Passed);
            Assert.Contains("Old headphones", v.Message);
        }

        [Fact]
        public void Bluetooth_removal_is_marked_irreversible_and_needs_no_admin()
        {
            var m = Feature(new RuleProcess()).Metadata;
            Assert.Equal(Reversibility.None, m.Reversibility);
            Assert.False(m.NeedsAdmin);
            Assert.False(m.DefaultSelected);
        }
    }

    /// <summary>Read-only checks against this PC's real Bluetooth and drive lists. Excluded from CI (needs a Windows 11 desktop).</summary>
    public class NetworkToolsWindowsTests
    {
        [Fact]
        public async Task Real_bluetooth_list_reads_without_changing_anything()
        {
            var list = await BluetoothDevices.ListAsync(new ProcessRunner(), CancellationToken.None);
            // "Unknown" for every device would mean nothing can ever be removed, so a real answer is required.
            Assert.All(list, d => Assert.Contains(d.Connected, new[] { "Yes", "No", "Unknown" }));
            Assert.True(list.Count == 0 || list.Any(d => d.Connected != "Unknown"), "no device reported a connection state");
            Assert.All(list, d => Assert.Matches(BluetoothDevices.IdRule, d.Id));
        }

        [Fact]
        public void Real_drive_and_login_lists_read_without_changing_anything()
        {
            var api = new NetworkDriveApi();
            var drives = api.ListDrives();
            var logins = api.ListSavedLogins();
            Assert.NotNull(drives);
            Assert.NotNull(logins);
            Assert.All(new NetworkDrives(api, null).List(), r => Assert.Matches(NetworkDrives.LetterRule, r.Letter));
        }
    }
}
