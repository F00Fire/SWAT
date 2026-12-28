using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using SWAT.Core;
using SWAT.Windows;

namespace SWAT.Operations
{
    // ============================================================ Bluetooth

    [DataContract]
    public sealed class BluetoothDeviceInfo
    {
        [DataMember] public string Id { get; set; }
        [DataMember] public string Name { get; set; }
        /// <summary>"Classic" or "LE".</summary>
        [DataMember] public string Kind { get; set; }
        /// <summary>"Yes", "No" or "Unknown". Only "No" can be removed.</summary>
        [DataMember] public string Connected { get; set; }

        public bool CanRemove { get { return Connected == "No" && BluetoothDevices.IdRule.IsMatch(Id ?? ""); } }
        public string DisplayName { get { return string.IsNullOrWhiteSpace(Name) ? "Unnamed device" : Name.Trim(); } }
    }

    /// <summary>
    /// Paired Bluetooth devices, read and removed through Windows' own device API (the same one Settings uses).
    /// Removing (unpairing) needs no administrator rights. Device IDs are validated before they go into a script.
    /// </summary>
    public static class BluetoothDevices
    {
        /// <summary>Windows' paired-device IDs: Bluetooth#Bluetooth{this PC}-{device} and BluetoothLE#BluetoothLE{this PC}-{device}.</summary>
        public static readonly Regex IdRule = new Regex(@"^Bluetooth(LE)?#Bluetooth(LE)?([0-9A-Fa-f]{2}:){5}[0-9A-Fa-f]{2}-([0-9A-Fa-f]{2}:){5}[0-9A-Fa-f]{2}$", RegexOptions.Compiled);

        private const string Prelude = @"$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Runtime.WindowsRuntime
$m = [System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object { $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1' } | Select-Object -First 1
function Await($op, [Type]$t) { $k = $m.MakeGenericMethod($t).Invoke($null, @($op)); if (-not $k.Wait(20000)) { throw 'Windows took too long to answer.' }; $k.Result }
$null = [Windows.Devices.Enumeration.DeviceInformation, Windows.Devices.Enumeration, ContentType = WindowsRuntime]
$null = [Windows.Devices.Bluetooth.BluetoothDevice, Windows.Devices.Bluetooth, ContentType = WindowsRuntime]
$null = [Windows.Devices.Bluetooth.BluetoothLEDevice, Windows.Devices.Bluetooth, ContentType = WindowsRuntime]
$props = [System.Collections.Generic.List[string]]@('System.Devices.Aep.IsPaired')
# PowerShell can't read a device's property bag, so ask the Bluetooth device itself whether it's connected.
function Conn($id) {
  # Windows sometimes doesn't answer the first time, so ask twice before giving up.
  foreach ($attempt in 1, 2) {
    try {
      if ($id -like 'BluetoothLE#*') { $type = [Windows.Devices.Bluetooth.BluetoothLEDevice] } else { $type = [Windows.Devices.Bluetooth.BluetoothDevice] }
      $x = Await ($type::FromIdAsync($id)) $type
      if ($null -ne $x) {
        $s = $x.ConnectionStatus.ToString(); $x.Dispose()
        if ($s -eq 'Disconnected') { return 'No' }
        if ($s -eq 'Connected') { return 'Yes' }
      }
    } catch { }
    Start-Sleep -Milliseconds 700
  }
  'Unknown'
}
";

        // Paired devices only: asking for unpaired ones makes Windows search for nearby devices, which is slow.
        private const string ListScript = Prelude + @"$r = @()
foreach ($k in @(@('Classic', [Windows.Devices.Bluetooth.BluetoothDevice]::GetDeviceSelectorFromPairingState($true)), @('LE', [Windows.Devices.Bluetooth.BluetoothLEDevice]::GetDeviceSelectorFromPairingState($true)))) {
  foreach ($d in (Await ([Windows.Devices.Enumeration.DeviceInformation]::FindAllAsync($k[1], $props)) ([Windows.Devices.Enumeration.DeviceInformationCollection]))) {
    if (-not $d.Pairing.IsPaired) { continue }
    $r += [pscustomobject]@{ Id = $d.Id; Name = $d.Name; Kind = $k[0]; Connected = (Conn $d.Id) }
  }
}
ConvertTo-Json -InputObject $r -Compress";

        public static Task<List<BluetoothDeviceInfo>> ListAsync(IProcessRunner p, CancellationToken ct)
        {
            return PowerShellJson.RunAsync<BluetoothDeviceInfo>(p, ListScript, ct);
        }

        /// <summary>Unpairs each device unless it is connected at that moment. One "OK|id|status" or "ERR|id|reason" line per device.</summary>
        public static string RemoveScript(IEnumerable<string> ids)
        {
            var valid = (ids ?? new string[0]).Where(i => IdRule.IsMatch(i ?? "")).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (valid.Count == 0) throw new ArgumentException("No valid device IDs.");
            return Prelude + "foreach ($id in @(" + string.Join(",", valid.Select(i => "'" + i + "'")) + @")) {
  try {
    $d = Await ([Windows.Devices.Enumeration.DeviceInformation]::CreateFromIdAsync($id, $props, [Windows.Devices.Enumeration.DeviceInformationKind]::AssociationEndpoint)) ([Windows.Devices.Enumeration.DeviceInformation])
    if (-not $d.Pairing.IsPaired) { 'OK|' + $id + '|AlreadyUnpaired'; continue }
    $c = Conn $id
    if ($c -ne 'No') { 'ERR|' + $id + '|' + $(if ($c -eq 'Yes') { 'Connected' } else { 'StateUnknown' }); continue }
    $u = Await ($d.Pairing.UnpairAsync()) ([Windows.Devices.Enumeration.DeviceUnpairingResult])
    $s = $u.Status.ToString()
    if ($s -eq 'Unpaired' -or $s -eq 'AlreadyUnpaired') { 'OK|' + $id + '|' + $s } else { 'ERR|' + $id + '|' + $s }
  } catch { 'ERR|' + $id + '|' + $_.Exception.Message }
}";
        }

        public static string Reason(string code)
        {
            switch (code)
            {
                case "Connected": return "It's connected right now. Turn it off or disconnect it, then try again.";
                case "StateUnknown": return "Windows couldn't tell whether it's connected, so it was left alone.";
                case "AccessDenied": return "Windows didn't allow it to be removed.";
                case "OperationAlreadyInProgress": return "Windows was busy with this device. Try again in a moment.";
                case "Failed": return "Windows couldn't remove it.";
                default: return string.IsNullOrEmpty(code) ? "Windows couldn't remove it." : "Windows couldn't remove it (" + code + ").";
            }
        }
    }

    /// <summary>NET.BT_REMOVE - removes (unpairs) the ticked Bluetooth devices. Connected devices are never removed. Can't be undone; pair again to reuse.</summary>
    public sealed class BluetoothRemoveFeature : FeatureBase, IChoiceFeature
    {
        public const string FeatureId = "NET.BT_REMOVE";
        private HashSet<string> _selected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private List<BluetoothDeviceInfo> _confirmed = new List<BluetoothDeviceInfo>();
        private readonly List<BluetoothDeviceInfo> _removed = new List<BluetoothDeviceInfo>();

        public BluetoothRemoveFeature(FeatureServices s)
            : base(new FeatureMetadata
            {
                Id = FeatureId, Category = FeatureCategory.Repairs, Kind = FeatureKind.Change, Name = "Remove Bluetooth devices",
                Description = "Removes old paired Bluetooth devices so they can no longer connect to this PC.",
                Risk = RiskTier.Moderate, Scope = ChangeScope.CurrentUser, Reversibility = Reversibility.None, SkipRestorePoint = true,
                SearchTerms = new[] { "bluetooth", "pair", "unpair", "device", "headphones", "mouse", "keyboard" }
            }, s)
        { }

        public IReadOnlyCollection<string> SelectedChoices { get { return _selected; } }
        public void SetSelectedChoices(IEnumerable<string> ids)
        {
            _selected = new HashSet<string>((ids ?? new string[0]).Where(i => BluetoothDevices.IdRule.IsMatch(i ?? "")), StringComparer.OrdinalIgnoreCase);
        }

        public override async Task<DetectResult> DetectAsync(CancellationToken ct)
        {
            var gate = GateOs();
            if (gate != null) return gate;
            if (Services.Process == null || !Services.Process.IsAvailable("powershell"))
                return new DetectResult { Availability = Availability.Unavailable, Reason = "Windows PowerShell, which S.W.A.T. uses to read Bluetooth devices, wasn't found." };
            var all = await BluetoothDevices.ListAsync(Services.Process, ct).ConfigureAwait(false);
            var r = new DetectResult { Availability = Availability.Available, ItemCount = all.Count };
            foreach (var d in all.OrderBy(x => x.CanRemove ? 0 : 1).ThenBy(x => x.DisplayName, StringComparer.CurrentCultureIgnoreCase))
                r.Choices.Add(new ChoiceItem { Id = d.Id, Label = d.DisplayName, Detail = d.Kind + "|" + d.Connected });
            // Re-check at the moment of removal: only devices still paired and not connected.
            _confirmed = all.Where(d => _selected.Contains(d.Id) && d.CanRemove).ToList();
            if (_selected.Count > 0 && _confirmed.Count == 0) { r.Availability = Availability.AlreadyConfigured; r.Reason = "Those devices are already removed, or are connected now."; }
            r.CurrentState = all.Count == 0 ? "No paired Bluetooth devices" : all.Count + " paired device(s)";
            return r;
        }

        public override async Task<ApplyResult> ApplyAsync(IProgress<string> progress, CancellationToken ct)
        {
            _removed.Clear();
            var res = new ApplyResult();
            if (_confirmed.Count == 0) return new ApplyResult { Status = OperationStatus.Skipped, Message = "Nothing to remove." };
            var lines = await PowerShellJson.RunLinesAsync(Services.Process, BluetoothDevices.RemoveScript(_confirmed.Select(d => d.Id)), null, ct).ConfigureAwait(false);
            foreach (var d in _confirmed)
            {
                var line = lines.FirstOrDefault(l => l.StartsWith("OK|" + d.Id + "|", StringComparison.OrdinalIgnoreCase) || l.StartsWith("ERR|" + d.Id + "|", StringComparison.OrdinalIgnoreCase));
                if (line != null && line.StartsWith("OK|")) { _removed.Add(d); if (progress != null) progress.Report("Removed " + d.DisplayName); }
                else res.Skipped.Add(new SkippedItem(d.DisplayName, BluetoothDevices.Reason(line == null ? null : line.Substring(line.IndexOf('|', 4) + 1))));
            }
            res.Status = _removed.Count == _confirmed.Count ? OperationStatus.Success : _removed.Count > 0 ? OperationStatus.Partial : OperationStatus.Failed;
            res.Message = _removed.Count == 0 ? "No devices were removed." + (res.Skipped.Count > 0 ? " " + res.Skipped[0].Target + ": " + res.Skipped[0].Reason : "")
                : "Removed " + string.Join(", ", _removed.Select(d => d.DisplayName)) + ". To use one again, pair it again in Settings > Bluetooth & devices."
                  + (res.Skipped.Count > 0 ? " Not removed: " + string.Join("; ", res.Skipped.Select(s => s.Target + " (" + s.Reason + ")")) : "");
            res.TechnicalDetails = string.Join(Environment.NewLine, lines.Take(40));
            return res;
        }

        public override async Task<VerifyResult> VerifyAsync(CancellationToken ct)
        {
            if (_removed.Count == 0) return VerifyResult.Ok("Nothing was removed.");
            var now = await BluetoothDevices.ListAsync(Services.Process, ct).ConfigureAwait(false);
            var still = _removed.Where(d => now.Any(n => string.Equals(n.Id, d.Id, StringComparison.OrdinalIgnoreCase))).ToList();
            return still.Count == 0 ? VerifyResult.Ok("Checked: the removed devices are no longer paired.")
                : VerifyResult.Fail("Windows still lists " + string.Join(", ", still.Select(d => d.DisplayName)) + " as paired.");
        }
    }

    // ============================================================ Mapped network drives

    public sealed class NetworkDriveRow
    {
        public string Letter { get; set; }
        public string RemotePath { get; set; }
        public string Server { get; set; }
        public bool Connected { get; set; }
        /// <summary>The username Windows uses for this drive: the one it was mapped with, else the saved login for its server.</summary>
        public string UserName { get; set; }
        public bool HasSavedLogin { get; set; }
        public string SavedLoginUser { get; set; }
    }

    public sealed class NetworkDriveResult
    {
        public bool Ok { get; set; }
        public string Message { get; set; }
    }

    /// <summary>Open connections to one server. Nothing is forced: a connection with files open stays.</summary>
    public static class ServerConnections
    {
        private const int ERROR_OPEN_FILES = 2401, ERROR_DEVICE_IN_USE = 2404;
        public static bool FilesOpen(int code) { return code == ERROR_OPEN_FILES || code == ERROR_DEVICE_IN_USE; }

        public static bool IsOn(string remotePath, string server)
        {
            return remotePath != null && (remotePath.StartsWith(@"\\" + server + @"\", StringComparison.OrdinalIgnoreCase)
                || string.Equals(remotePath, @"\\" + server, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>The remote path of a ListConnections entry ("Z:|\\server\share" or "\\server\share").</summary>
        public static string RemoteOf(string connection) { return connection.Substring(connection.IndexOf('|') + 1); }

        /// <summary>
        /// Closes every connection to the server, keeping drive mappings. Returns how many closed (not counting
        /// <paramref name="except"/>); ones that stayed because files are open are added to <paramref name="busy"/>.
        /// </summary>
        public static int Close(INetworkDriveApi api, string server, string except, List<string> busy)
        {
            int n = 0;
            foreach (var c in api.ListConnections())
            {
                var remote = RemoteOf(c);
                if (!IsOn(remote, server)) continue;
                int bar = c.IndexOf('|');
                var name = bar > 0 ? c.Substring(0, bar) : remote;
                int rc = api.Disconnect(name, false);
                if (FilesOpen(rc)) busy.Add(name);
                else if (rc == 0 && !string.Equals(name, except, StringComparison.OrdinalIgnoreCase)) n++;
            }
            api.Disconnect(@"\\" + server + @"\IPC$", false); // hidden connection Windows often keeps open with the old login
            return n;
        }
    }

    // ============================================================ Saved network logins

    public sealed class SavedLoginRow
    {
        /// <summary>The name Windows saved it under, for example "MEDIASRV" or "TERMSRV/office-pc".</summary>
        public string Target { get; set; }
        public string Server { get; set; }
        public bool RemoteDesktop { get; set; }
        public string UserName { get; set; }
        public DateTime? Saved { get; set; }
        public List<string> Drives { get; set; }
        public bool Connected { get; set; }
    }

    /// <summary>
    /// Every server Windows has a saved username and password for (Credential Manager, "Windows credentials"), and removing
    /// the chosen ones. Passwords are never read.
    /// </summary>
    public sealed class NetworkLogins
    {
        private const string RdpPrefix = "TERMSRV/";
        private readonly INetworkDriveApi _api;
        private readonly ILogger _log;

        public NetworkLogins(INetworkDriveApi api, ILogger log) { _api = api; _log = log ?? NullLogger.Instance; }

        public List<SavedLoginRow> List()
        {
            var drives = _api.ListDrives();
            var open = _api.ListConnections().Select(ServerConnections.RemoteOf).ToList();
            return _api.ListSavedLogins().Where(l => !string.IsNullOrEmpty(l.Target)).Select(l =>
            {
                bool rdp = l.Target.StartsWith(RdpPrefix, StringComparison.OrdinalIgnoreCase);
                var server = rdp ? l.Target.Substring(RdpPrefix.Length) : l.Target;
                return new SavedLoginRow
                {
                    Target = l.Target, Server = server, RemoteDesktop = rdp, UserName = l.UserName ?? "", Saved = l.Saved,
                    Drives = rdp ? new List<string>() : drives.Where(d => ServerConnections.IsOn(d.RemotePath, server)).Select(d => d.Letter).OrderBy(x => x).ToList(),
                    Connected = !rdp && (open.Any(r => ServerConnections.IsOn(r, server)) || drives.Any(d => d.Connected && ServerConnections.IsOn(d.RemotePath, server)))
                };
            }).OrderBy(r => r.Server, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        /// <summary>Removes only the named logins. Open connections to those servers are closed first so the old login stops being used.</summary>
        public NetworkDriveResult Remove(IEnumerable<string> targets)
        {
            var wanted = new HashSet<string>(targets ?? new string[0], StringComparer.OrdinalIgnoreCase);
            var rows = List().Where(r => wanted.Contains(r.Target)).ToList();
            if (rows.Count == 0) return new NetworkDriveResult { Message = "Those logins were already removed." };

            var busy = new List<string>();
            foreach (var r in rows)
            {
                if (!r.RemoteDesktop) ServerConnections.Close(_api, r.Server, null, busy);
                int rc = _api.DeleteLogin(r.Target);
                _log.Info("Saved network login for " + r.Target + " (user '" + r.UserName + "'): " + (rc == 0 ? "removed." : "could not be removed, code " + rc + "."));
            }

            var left = new HashSet<string>(_api.ListSavedLogins().Select(l => l.Target), StringComparer.OrdinalIgnoreCase);
            var failed = rows.Where(r => left.Contains(r.Target)).Select(r => r.Server).ToList();
            var gone = rows.Where(r => !left.Contains(r.Target)).Select(r => r.Server).ToList();
            var message = gone.Count == 0 ? "No logins were removed."
                : "Removed the saved login for " + string.Join(", ", gone) + ". Windows asks for the username and password next time.";
            if (failed.Count > 0) message += " Windows didn't remove: " + string.Join(", ", failed) + ".";
            if (busy.Count > 0) message += " Still connected because files are open: " + string.Join(", ", busy.Distinct()) + ". Close them, then sign out and back in.";
            return new NetworkDriveResult { Ok = failed.Count == 0, Message = message };
        }
    }

    /// <summary>
    /// Mapped network drives for the current user: list them with their saved username, change a drive's login
    /// (clearing the old connection that makes Windows just say "there is a problem"), or remove a drive.
    /// Passwords are only ever written to Windows; they're never read back, shown, logged or stored by S.W.A.T.
    /// </summary>
    public sealed class NetworkDrives
    {
        public static readonly Regex LetterRule = new Regex(@"^[A-Za-z]:$", RegexOptions.Compiled);
        public static readonly Regex PathRule = new Regex(@"^\\\\[^\\/:*?""<>|\s][^\\/:*?""<>|]{0,253}(\\[^\\/:*?""<>|]{1,255})+\\?$", RegexOptions.Compiled);

        private readonly INetworkDriveApi _api;
        private readonly ILogger _log;

        public NetworkDrives(INetworkDriveApi api, ILogger log) { _api = api; _log = log ?? NullLogger.Instance; }

        public static string ServerOf(string remotePath)
        {
            if (string.IsNullOrEmpty(remotePath) || !remotePath.StartsWith(@"\\")) return null;
            var rest = remotePath.Substring(2);
            int cut = rest.IndexOf('\\');
            return cut <= 0 ? null : rest.Substring(0, cut);
        }

        public List<NetworkDriveRow> List()
        {
            var logins = SafeLogins();
            return _api.ListDrives().Where(d => LetterRule.IsMatch(d.Letter ?? "") && PathRule.IsMatch(d.RemotePath ?? "")).Select(d =>
            {
                var server = ServerOf(d.RemotePath);
                var login = logins.FirstOrDefault(l => string.Equals(l.Target, server, StringComparison.OrdinalIgnoreCase));
                return new NetworkDriveRow
                {
                    Letter = d.Letter.ToUpperInvariant(), RemotePath = d.RemotePath, Server = server, Connected = d.Connected,
                    // The saved login is what Windows signs in with; the Windows account itself counts as "your Windows sign-in".
                    UserName = login != null ? login.UserName
                        : d.UserName != null && !d.UserName.StartsWith(@"MicrosoftAccount\", StringComparison.OrdinalIgnoreCase) ? d.UserName : "",
                    HasSavedLogin = login != null, SavedLoginUser = login == null ? null : login.UserName
                };
            }).ToList();
        }

        private List<SavedLogin> SafeLogins()
        {
            try { return _api.ListSavedLogins(); }
            catch (Exception ex) { _log.Warn("Saved logins couldn't be read: " + ex.Message); return new List<SavedLogin>(); }
        }

        /// <summary>
        /// Closes every connection to the drive's server (the usual cause of "there is a problem" and of "multiple connections
        /// to a server ... are not allowed"), reconnects the drive with the new login, and saves that login for next sign-in.
        /// If reconnecting fails the drive mapping is put back as it was and the old saved login is left alone.
        /// </summary>
        public NetworkDriveResult ChangeLogin(string letter, string userName, string password)
        {
            var row = Find(letter);
            if (row == null) return Fail("That drive isn't mapped any more. Close this window and open it again.");
            userName = (userName ?? "").Trim();
            if (userName.Length == 0) return Fail("Type the username for " + row.Server + ".");
            if (userName.Length > 256 || userName.Any(char.IsControl)) return Fail("That username isn't valid.");
            if (password == null || password.Length > 256) return Fail("That password isn't valid.");

            var before = _api.ReadRemembered(row.Letter);
            if (ServerConnections.FilesOpen(_api.Disconnect(row.Letter, true)))
                return Fail("Files are open on " + row.Letter + ". Save and close them, then try again. Nothing was changed.");
            var busy = new List<string>();
            int closed = ServerConnections.Close(_api, row.Server, row.Letter, busy);

            int rc = _api.Connect(row.Letter, row.RemotePath, userName, password, true);
            if (rc != 0)
            {
                // Put the mapping back as it was so the drive isn't lost; leave the old saved login untouched.
                try { if (before != null && _api.ReadRemembered(row.Letter) == null) _api.WriteRemembered(before); }
                catch (Exception ex) { _log.Warn("Couldn't put back the mapping for " + row.Letter + ": " + ex.Message); }
                _log.Info("Network drive " + row.Letter + " (" + row.RemotePath + "): new login for user '" + userName + "' was refused, code " + rc + ".");
                return Fail(Explain(rc, row.Server) + " Nothing else was changed.");
            }

            int saved = _api.SaveLogin(row.Server, userName, password);
            _log.Info("Network drive " + row.Letter + " (" + row.RemotePath + ") reconnected as '" + userName + "'. Closed " + closed + " other connection(s) to " + row.Server + ". Login saved: " + (saved == 0) + ".");
            return new NetworkDriveResult
            {
                Ok = true,
                Message = row.Letter + " is connected again as " + userName + "." + (saved == 0
                    ? " Windows will use this login for " + row.Server + " from now on."
                    : " Windows couldn't save the login (" + NetworkDriveApi.Describe(saved) + "), so it may ask for the password again after a restart.")
                    + (closed > 0 ? " Other drives on " + row.Server + " were disconnected so the new login could be used; open them to reconnect." : "")
                    + (busy.Count > 0 ? " " + string.Join(", ", busy) + " stayed connected because files are open there." : "")
            };
        }

        /// <summary>Disconnects the drive, stops Windows reconnecting it, and (when asked) deletes the saved login for its server if no other drive uses it.</summary>
        public NetworkDriveResult Remove(string letter, bool deleteLogin)
        {
            var row = Find(letter);
            if (row == null) return Fail("That drive isn't mapped any more.");
            int rc = _api.Disconnect(row.Letter, true);
            if (ServerConnections.FilesOpen(rc)) return Fail("Files are open on " + row.Letter + ". Save and close them, then try again. Nothing was changed.");
            try { if (_api.ReadRemembered(row.Letter) != null) _api.DeleteRemembered(row.Letter); }
            catch (Exception ex) { _log.Warn("Couldn't clear the remembered mapping for " + row.Letter + ": " + ex.Message); }
            var after = Find(row.Letter);
            if (after != null)
            {
                _log.Info("Network drive " + row.Letter + " (" + row.RemotePath + ") could not be removed, code " + rc + ".");
                return Fail("Windows didn't remove " + row.Letter + " (" + NetworkDriveApi.Describe(rc) + "). Close any files open on it and try again.");
            }
            string loginNote = "";
            if (deleteLogin && row.HasSavedLogin)
            {
                bool shared = List().Any(d => string.Equals(d.Server, row.Server, StringComparison.OrdinalIgnoreCase));
                if (shared) loginNote = " The saved login for " + row.Server + " was kept because another drive uses it.";
                else loginNote = _api.DeleteLogin(row.Server) == 0 ? " The saved login for " + row.Server + " was deleted." : " Windows couldn't delete the saved login for " + row.Server + ".";
            }
            _log.Info("Network drive removed: " + row.Letter + " was " + row.RemotePath + (string.IsNullOrEmpty(row.UserName) ? "" : " (user '" + row.UserName + "')") + "." + loginNote);
            return new NetworkDriveResult { Ok = true, Message = row.Letter + " (" + row.RemotePath + ") was removed." + loginNote + " To use it again, map it in File Explorer: This PC > Map network drive." };
        }

        private NetworkDriveRow Find(string letter)
        {
            if (!LetterRule.IsMatch(letter ?? "")) return null;
            return List().FirstOrDefault(d => string.Equals(d.Letter, letter, StringComparison.OrdinalIgnoreCase));
        }

        public static string Explain(int code, string server)
        {
            switch (code)
            {
                case 86: case 1326: return "The username or password is wrong for " + server + ".";
                case 1219: return "Windows still has another connection to " + server + " with a different login. Close any files or folders open on " + server + ", or sign out and back in, then try again.";
                case 53: case 67: case 1222: return "Couldn't reach " + server + ". Check that it's turned on and on the same network.";
                case 1909: return "The account is locked on " + server + ".";
                case 1330: return "The password has expired on " + server + ".";
                case 5: return "Access to that share was denied for this username.";
                default: return "Windows couldn't connect (" + NetworkDriveApi.Describe(code) + ").";
            }
        }

        private static NetworkDriveResult Fail(string m) { return new NetworkDriveResult { Ok = false, Message = m }; }
    }
}
