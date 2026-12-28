using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using SWAT.Core;
using SWAT.Operations;

namespace SWAT.App.ViewModels
{
    public sealed class HostRowViewModel
    {
        public HostRowViewModel(LanHostInfo info, bool requiresPin) { Info = info; RequiresPin = requiresPin; }
        public LanHostInfo Info { get; private set; }
        public bool RequiresPin { get; private set; }
        public string Title { get { return RequiresPin ? "PC waiting with this PIN" : Info.Name; } }
        public string Detail { get { return RequiresPin ? Info.Address + ":" + Info.Port : Info.Detail; } }
    }

    public sealed class LanResultRow
    {
        public string Label { get; set; }
        public string Value { get; set; }
        public LanGradeLevel Level { get; set; }
        /// <summary>0-100 of the slower adapter's speed; negative hides the bar.</summary>
        public double Percent { get; set; }
        public bool HasBar { get { return Percent >= 0; } }
        public string LevelText { get { return LanGrade.TitleFor(Level); } }
    }

    /// <summary>The result popup: a green / amber / red grade, the numbers, and what to try.</summary>
    public sealed class LanResultViewModel
    {
        public LanResultViewModel(LanSpeedResult r, bool iAmServer, bool samePc)
        {
            Grade = LanGrade.Rate(r, iAmServer, samePc);
            double toOther = iAmServer ? r.FromServerMbps : r.ToServerMbps;
            double fromOther = iAmServer ? r.ToServerMbps : r.FromServerMbps;
            var toLevel = iAmServer ? Grade.FromServer : Grade.ToServer;
            var fromLevel = iAmServer ? Grade.ToServer : Grade.FromServer;
            Func<double, double> pct = m => Grade.ExpectedMbps <= 0 || samePc ? -1 : Math.Min(100, 100 * m / Grade.ExpectedMbps);
            Func<double, string> fmt = m => m.ToString("N0") + " Mbit/s  (" + (m / 8).ToString("N0") + " MB/s)";
            Rows = new List<LanResultRow>
            {
                new LanResultRow { Label = "Speed to the other PC", Value = fmt(toOther), Level = samePc ? LanGradeLevel.None : toLevel, Percent = pct(toOther) },
                new LanResultRow { Label = "Speed from the other PC", Value = fmt(fromOther), Level = samePc ? LanGradeLevel.None : fromLevel, Percent = pct(fromOther) },
                new LanResultRow { Label = "Delay", Value = r.LatencyAvgMs.ToString("0.0") + " ms on average (best " + r.LatencyMinMs.ToString("0.0") + " ms)", Level = samePc ? LanGradeLevel.None : Grade.Delay, Percent = -1 },
            };
            OneLine = Grade.Title + ".  To the other PC " + toOther.ToString("N0") + " Mbit/s, from it " + fromOther.ToString("N0") + " Mbit/s, delay " + r.LatencyAvgMs.ToString("0.0") + " ms.";
        }

        public LanGrade Grade { get; private set; }
        public LanGradeLevel Level { get { return Grade.Overall; } }
        public string Title { get { return Grade.Title; } }
        public string Summary { get { return Grade.Summary; } }
        public List<string> Reasons { get { return Grade.Reasons; } }
        public string LinkText { get { return Grade.LinkText; } }
        public List<LanResultRow> Rows { get; private set; }
        /// <summary>Shown in the main window after the popup is closed.</summary>
        public string OneLine { get; private set; }
        public string Glyph
        {
            get { return Level == LanGradeLevel.Good ? "\uE73E" : Level == LanGradeLevel.Fair ? "\uE7BA" : Level == LanGradeLevel.Poor ? "\uE711" : "\uE946"; }
        }
    }

    /// <summary>
    /// Test LAN speed between two PCs running S.W.A.T. Either one PC waits with a 4-number PIN and the other types it, or a
    /// PC is ticked as a dedicated server (no PIN, others queue) and the testing PC picks it from a list.
    /// </summary>
    public sealed class LanSpeedViewModel : ObservableObject, IDisposable
    {
        private const int TestMs = 5000;
        private readonly AppServices _app;
        private CancellationTokenSource _cts, _srvCts, _browseCts = new CancellationTokenSource();
        private Task _srvTask;
        private bool _busy, _waiting, _serverOn, _starting, _browsing;
        private string _status, _pin, _fallback, _input = "", _adapter, _srvStatus, _srvNote, _hostsText;
        private HostRowViewModel _selected;
        private LanResultViewModel _last;

        /// <summary>Raised when a test finishes; the window shows the result popup.</summary>
        public event Action<LanResultViewModel> ResultReady;

        public LanSpeedViewModel(AppServices app)
        {
            _app = app;

            Hosts = new ObservableCollection<HostRowViewModel>();
            RecentTests = new ObservableCollection<string>();
            WaitCommand = new AsyncRelayCommand(_ => WaitAsync(), _ => CanHostPin);
            RunCommand = new AsyncRelayCommand(_ => RunAsync(), _ => CanTest && (Input.Trim().Length >= 4 || SelectedHost != null));
            StopCommand = new RelayCommand(_ => { if (_cts != null) _cts.Cancel(); }, _ => _busy);
            RefreshCommand = new AsyncRelayCommand(_ => RefreshHostsAsync(), _ => CanTest && !_browsing);
            ShowResultCommand = new RelayCommand(_ => { var h = ResultReady; if (h != null && _last != null) h(_last); }, _ => _last != null);
            CopyCommand = new RelayCommand(_ => { try { Clipboard.SetText(_fallback ?? ""); Status = "Copied."; } catch { } }, _ => _fallback != null);
        }

        public LanResultViewModel LastResult { get { return _last; } private set { Set(ref _last, value); CommandManager.InvalidateRequerySuggested(); } }
        public ObservableCollection<HostRowViewModel> Hosts { get; private set; }
        public ObservableCollection<string> RecentTests { get; private set; }
        public ICommand WaitCommand { get; private set; }
        public ICommand RunCommand { get; private set; }
        public ICommand StopCommand { get; private set; }
        public ICommand RefreshCommand { get; private set; }
        public ICommand CopyCommand { get; private set; }
        public ICommand ShowResultCommand { get; private set; }

        // ---- What can be used right now ---------------------------------------------------------------------------
        public bool CanHostPin { get { return !_busy && !_serverOn && !_starting; } }
        public bool CanTest { get { return !_busy && !_serverOn && !_starting; } }
        public bool CanTickServer { get { return !_busy && !_starting; } }
        public bool IsBusy { get { return _busy; } private set { Set(ref _busy, value); Changed(); } }
        public bool IsWaiting { get { return _waiting; } private set { Set(ref _waiting, value); } }
        public bool IsBrowsing { get { return _browsing; } private set { Set(ref _browsing, value); Changed(); } }
        public bool ShowPinHost { get { return !_serverOn && !_starting; } }
        public bool ShowTester { get { return !_serverOn && !_starting; } }

        private void Changed()
        {
            Raise("CanHostPin"); Raise("CanTest"); Raise("CanTickServer"); Raise("ShowPinHost"); Raise("ShowTester");
            CommandManager.InvalidateRequerySuggested();
        }

        public string Status { get { return _status; } private set { Set(ref _status, value); } }
        public string Pin { get { return _pin; } private set { Set(ref _pin, value); Raise("HasPin"); } }
        public bool HasPin { get { return !string.IsNullOrEmpty(_pin); } }
        public string Fallback { get { return _fallback; } private set { Set(ref _fallback, value); } }
        public string Adapter { get { return _adapter; } private set { Set(ref _adapter, value); } }
        public string Input { get { return _input; } set { if (Set(ref _input, value ?? "")) CommandManager.InvalidateRequerySuggested(); } }
        public string ServerStatus { get { return _srvStatus; } private set { Set(ref _srvStatus, value); } }
        public string ServerNote { get { return _srvNote; } private set { Set(ref _srvNote, value); } }
        public string HostsText { get { return _hostsText; } private set { Set(ref _hostsText, value); } }

        public HostRowViewModel SelectedHost
        {
            get { return _selected; }
            set { if (Set(ref _selected, value)) CommandManager.InvalidateRequerySuggested(); }
        }

        private void Begin() { _cts = new CancellationTokenSource(); LastResult = null; IsBusy = true; }
        private void End() { if (_cts != null) { _cts.Dispose(); _cts = null; } IsWaiting = false; IsBusy = false; }

        // ---- Tick box: make this PC a dedicated server -----------------------------------------------------------
        public bool IsServerMode
        {
            get { return _serverOn || _starting; }
            set
            {
                if (value == IsServerMode) return;
                if (value) { var _ = StartServerAsync(); } else { var __ = StopServerAsync(); }
            }
        }

        private async Task StartServerAsync()
        {
            _starting = true; Raise("IsServerMode"); Changed();
            LastResult = null; Pin = null; Fallback = null;
            try
            {
                var locals = LanLocal.Find();
                if (locals.Count == 0) { Status = "This PC isn't connected to a local network, so it can't be a test server."; return; }

                var server = new LanDedicatedServer();
                _srvCts = new CancellationTokenSource();
                _srvTask = server.RunAsync(LanProtocol.DefaultPort, new Progress<LanDedicatedStatus>(OnServerStatus), _srvCts.Token);
                try { await server.Ready; }
                catch (Exception) { await _srvTask; _srvCts.Dispose(); _srvCts = null; return; }

                _serverOn = true;
                RecentTests.Clear();
                ServerStatus = "Ready. Waiting for tests.";
                ServerNote = "Other PCs on this network will see \"" + LanProtocol.CleanName(Environment.MachineName) + "\" (" + locals[0].Address + ") in their list and can test against it. "
                    + "While it is busy they wait in line and their test starts by itself. Untick to stop. " + LanLocal.Describe(locals[0]) + ".";
                if (server.DiscoveryPort < 0)
                    ServerNote += " Other PCs can't see it in their list right now, because another program is using S.W.A.T.'s discovery port.";
                Status = null;
                _app.Log.Info("LAN speed test: this PC is now a dedicated server.");
            }
            catch (Exception ex)
            {
                _app.Log.Error("LAN dedicated server failed to start", ex);
                Status = "Something went wrong. Nothing was changed.";
            }
            finally { _starting = false; Raise("IsServerMode"); Changed(); }
        }

        private async Task StopServerAsync()
        {
            var cts = _srvCts; var task = _srvTask;
            _srvCts = null; _srvTask = null;
            _serverOn = false; _starting = false;
            Raise("IsServerMode"); Changed();
            try { if (cts != null) cts.Cancel(); if (task != null) await task; } catch { }
            if (cts != null) cts.Dispose();
            ServerStatus = null; ServerNote = null;
            _app.Log.Info("LAN speed test: dedicated server stopped.");
            Status = "This PC is no longer a test server.";
            var _ = RefreshHostsAsync();
        }

        private void OnServerStatus(LanDedicatedStatus s)
        {
            if (s.Message != null) { Status = s.Message; return; }
            if (!_serverOn && !_starting) return;
            ServerStatus = (s.Busy
                ? "Testing with " + s.Active + (s.Waiting > 0 ? ". " + s.Waiting + " waiting in line." : ".")
                : "Ready. Waiting for tests.") + "  Tests finished: " + s.Completed;
            if (s.Finished != null)
            {
                var r = s.Finished;
                RecentTests.Insert(0, DateTime.Now.ToString("t") + "   " + LanGrade.Rate(r, true, IsThisPc(r.RemoteAddress)).Title + "   " + r.RemoteAddress + (IsThisPc(r.RemoteAddress) ? " (this PC)" : "") + ":  to this PC " + r.ToServerMbps.ToString("N0") + " Mbit/s,  from this PC "
                    + r.FromServerMbps.ToString("N0") + " Mbit/s,  delay " + r.LatencyAvgMs.ToString("0.0") + " ms");
                while (RecentTests.Count > 8) RecentTests.RemoveAt(RecentTests.Count - 1);
            }
        }

        // ---- This PC waits with a PIN ----------------------------------------------------------------------------
        private async Task WaitAsync()
        {
            Begin();
            Pin = null; Fallback = null; Adapter = null;
            try
            {
                var locals = LanLocal.Find();
                if (locals.Count == 0) { Status = "This PC isn't connected to a local network."; return; }
                var pin = LanProtocol.NewPin();
                var server = new LanSpeedServer();
                var progress = new Progress<string>(m => Status = m);
                var run = server.RunAsync(pin, LanProtocol.DefaultPort, TimeSpan.FromMinutes(3), progress, _cts.Token);
                int port;
                try { port = await server.Ready; }
                catch (Exception) { var failed = await run; Status = failed.Message; return; }

                Pin = pin;
                Fallback = LanProtocol.MakeCode(locals[0].Address, port, pin);
                Adapter = LanLocal.Describe(locals[0]);
                IsWaiting = true;
                Status = "Waiting for the other PC (up to 3 minutes)...";
                _app.Log.Info("LAN speed test: waiting for a connection.");

                var result = await run;
                Pin = null; Fallback = null; IsWaiting = false;
                switch (result.Outcome)
                {
                    case LanOutcome.Completed:
                        Show(result.Result, true);
                        Status = "Done.";
                        _app.Log.Info("LAN speed test: finished as the waiting PC.");
                        break;
                    case LanOutcome.TooManyWrongCodes: Status = result.Message; break;
                    case LanOutcome.TimedOut: Status = "Nobody connected, so S.W.A.T. stopped waiting. Click Wait again to try once more."; break;
                    case LanOutcome.Stopped: Status = "Stopped."; break;
                    default: Status = result.Message ?? "The test didn't finish."; break;
                }
            }
            catch (Exception ex)
            {
                _app.Log.Error("LAN speed test (waiting) failed", ex);
                Status = "Something went wrong. Nothing was changed.";
            }
            finally { End(); }
        }

        // ---- Finding servers -------------------------------------------------------------------------------------
        public async Task RefreshHostsAsync()
        {
            if (_busy || _serverOn || _starting || _browsing) return;
            IsBrowsing = true;
            HostsText = "Looking for test servers...";
            try
            {
                var found = await LanDiscovery.BrowseAsync(LanDiscovery.DefaultRoutes(), 2500, null, _browseCts.Token);
                var keep = SelectedHost == null || SelectedHost.RequiresPin ? null : SelectedHost.Info.Key;
                Hosts.Clear();
                foreach (var h in found) Hosts.Add(new HostRowViewModel(h, false));
                SelectedHost = Hosts.FirstOrDefault(h => h.Info.Key == keep) ?? (Hosts.Count == 1 ? Hosts[0] : null);
                HostsText = Hosts.Count == 0 ? "No test servers found on this network. You can type a PIN from a waiting PC instead."
                    : Hosts.Count == 1 ? "1 test server found." : Hosts.Count + " test servers found. Pick one.";
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                _app.Log.Warn("LAN server search failed: " + ex.Message);
                HostsText = "Couldn't search the network.";
            }
            finally { IsBrowsing = false; }
        }

        // ---- This PC runs the test -------------------------------------------------------------------------------
        private async Task RunAsync()
        {
            IPAddress ip = null; int port = LanProtocol.DefaultPort; string pin = "", err;
            bool typed = Input.Trim().Length > 0;
            HostRowViewModel host = SelectedHost;
            if (typed)
            {
                if (!LanProtocol.TryParseCode(Input, out ip, out port, out pin, out err)) { Status = err; return; }
                if (host != null && host.RequiresPin && ip == null) { ip = host.Info.Address; port = host.Info.Port; }
            }
            else if (host != null && !host.RequiresPin) { ip = host.Info.Address; port = host.Info.Port; pin = ""; }
            else { Status = "Pick a test server from the list, or type a PIN."; return; }

            Begin();
            Pin = null; Fallback = null; Adapter = null;
            try
            {
                var progress = new Progress<string>(m => Status = m);
                if (ip == null)
                {
                    Status = "Looking for the PC waiting with that PIN...";
                    var found = await LanDiscovery.FindAllAsync(pin, LanDiscovery.DefaultRoutes(), LanProtocol.DiscoveryTimeoutMs, 700, null, _cts.Token);
                    if (found.Count == 0)
                    {
                        Status = "Couldn't find a PC waiting with that PIN. Check the PIN, that both PCs are on the same network, and that Windows Firewall allowed S.W.A.T. on the other PC. "
                               + "You can also type the other PC's address and PIN, like 192.168.1.20-" + pin + ".";
                        return;
                    }
                    if (found.Count > 1)
                    {
                        Hosts.Clear();
                        foreach (var f in found) Hosts.Add(new HostRowViewModel(new LanHostInfo { Address = f.Address, Port = f.Port, Name = f.Address.ToString() }, true));
                        SelectedHost = null;
                        HostsText = found.Count + " PCs are waiting with that PIN.";
                        Status = "More than one PC is waiting with that PIN. Choose one in the list, then click Run again.";
                        return;
                    }
                    ip = found[0].Address; port = found[0].Port;
                }

                var result = await LanSpeedClient.RunAsync(ip, port, pin, TestMs, null, progress, _cts.Token);
                Show(result, false);
                Status = "Done.";
                _app.Log.Info("LAN speed test: finished.");
            }
            catch (LanSpeedException ex) { Status = ex.Message; }
            catch (OperationCanceledException) { Status = "Stopped."; }
            catch (Exception ex)
            {
                _app.Log.Error("LAN speed test failed", ex);
                Status = "Something went wrong. Nothing was changed.";
            }
            finally { End(); }
            var _ = RefreshHostsAsync();
        }

        private void Show(LanSpeedResult r, bool iAmWaiting)
        {
            // Same numbers and grade on both PCs; only the wording flips.
            LastResult = new LanResultViewModel(r, iAmWaiting, IsThisPc(r.RemoteAddress));
            var h = ResultReady;
            if (h != null) h(LastResult);
        }

        private static bool IsThisPc(string address)
        {
            IPAddress a;
            if (!IPAddress.TryParse(address ?? "", out a)) return false;
            if (IPAddress.IsLoopback(a)) return true;
            try { return LanLocal.Find().Any(x => x.Address.Equals(a)); } catch { return false; }
        }

        public void Dispose()
        {
            _browseCts.Cancel();
            if (_cts != null) _cts.Cancel();
            if (_srvCts != null) _srvCts.Cancel();
        }
    }
}
