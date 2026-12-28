using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using SWAT.Core;
using SWAT.Operations;
using SWAT.Windows;

namespace SWAT.App.ViewModels
{
    // ============================================================ Bluetooth devices

    public sealed class BluetoothRowViewModel : ObservableObject
    {
        private bool _checked;
        private readonly Action _changed;
        public BluetoothRowViewModel(ChoiceItem c, Action changed)
        {
            _changed = changed;
            Id = c.Id; Name = c.Label;
            var parts = (c.Detail ?? "").Split('|');
            var kind = parts.Length > 0 && parts[0] == "LE" ? "Bluetooth LE" : "Bluetooth";
            var conn = parts.Length > 1 ? parts[1] : "Unknown";
            CanRemove = conn == "No";
            Detail = kind + "  ·  " + (conn == "No" ? "Not connected" : conn == "Yes" ? "Connected now. Turn it off or disconnect it to remove it." : "Connection state unknown, so it can't be removed here.");
        }
        public string Id { get; private set; }
        public string Name { get; private set; }
        public string Detail { get; private set; }
        public bool CanRemove { get; private set; }
        public bool IsChecked { get { return _checked; } set { if (Set(ref _checked, value && CanRemove) && _changed != null) _changed(); } }
    }

    /// <summary>Every paired Bluetooth device; remove the ticked ones, or all that aren't connected. Connected devices are never removed.</summary>
    public sealed class BluetoothViewModel : ObservableObject
    {
        private readonly AppServices _app;
        private bool _busy;
        private string _status;

        public BluetoothViewModel(AppServices app)
        {
            _app = app;
            Rows = new ObservableCollection<BluetoothRowViewModel>();
            RefreshCommand = new AsyncRelayCommand(_ => LoadAsync(), _ => !_busy);
            RemoveSelectedCommand = new AsyncRelayCommand(_ => RemoveAsync(Rows.Where(r => r.IsChecked).ToList()), _ => !_busy && Rows.Any(r => r.IsChecked));
            RemoveAllCommand = new AsyncRelayCommand(_ => RemoveAsync(Rows.Where(r => r.CanRemove).ToList()), _ => !_busy && Rows.Any(r => r.CanRemove));
        }

        public ObservableCollection<BluetoothRowViewModel> Rows { get; private set; }
        public ICommand RefreshCommand { get; private set; }
        public ICommand RemoveSelectedCommand { get; private set; }
        public ICommand RemoveAllCommand { get; private set; }
        public bool IsBusy { get { return _busy; } private set { Set(ref _busy, value); CommandManager.InvalidateRequerySuggested(); } }
        public string Status { get { return _status; } private set { Set(ref _status, value); } }
        public int SelectedCount { get { return Rows.Count(r => r.IsChecked); } }

        private BluetoothRemoveFeature Feature { get { return (BluetoothRemoveFeature)_app.Feature(BluetoothRemoveFeature.FeatureId); } }

        public async Task LoadAsync()
        {
            IsBusy = true;
            Status = "Reading paired devices...";
            Rows.Clear();
            try
            {
                var f = Feature;
                f.SetSelectedChoices(new string[0]);
                var d = await Task.Run(() => f.DetectAsync(CancellationToken.None));
                if (d.Availability == Availability.Unavailable || d.Availability == Availability.UnsupportedBuild) { Status = d.Reason ?? "Bluetooth devices can't be read on this PC."; return; }
                foreach (var c in d.Choices) Rows.Add(new BluetoothRowViewModel(c, () => { Raise("SelectedCount"); CommandManager.InvalidateRequerySuggested(); }));
                int free = Rows.Count(r => r.CanRemove);
                Status = Rows.Count == 0 ? "No Bluetooth devices are paired with this PC."
                    : Rows.Count + " paired device(s). " + (free == 0 ? "All of them are connected, so none can be removed right now." : free + " can be removed.");
            }
            catch (Exception ex)
            {
                _app.Log.Error("Bluetooth device list failed", ex);
                Status = "Windows didn't list the Bluetooth devices. Check Bluetooth is turned on, then click Refresh.";
            }
            finally { IsBusy = false; Raise("SelectedCount"); }
        }

        private async Task RemoveAsync(List<BluetoothRowViewModel> picked)
        {
            if (picked.Count == 0) return;
            var vm = new ConfirmViewModel
            {
                Title = "Remove Bluetooth devices",
                Intro = picked.Count == 1 ? "This device will be removed from this PC:" : "These " + picked.Count + " devices will be removed from this PC:",
                Lines = picked.Select(p => p.Name).ToList(),
                Warning = "This can't be undone. A removed device can no longer connect to this PC. To use it again, put it in pairing mode and pair it again in Settings > Bluetooth & devices.",
                PrimaryText = picked.Count == 1 ? "Remove device" : "Remove " + picked.Count + " devices",
                FocusCancel = true
            };
            if (!Dialogs.Confirm(vm)) return;
            var f = Feature;
            f.SetSelectedChoices(picked.Select(p => p.Id));
            _app.Log.Info("Bluetooth: removing " + string.Join(", ", picked.Select(p => p.Name)));
            Dialogs.Task(new TaskRunViewModel(_app, "Removing Bluetooth devices", new List<IFeature> { f }, null));
            await LoadAsync();
        }
    }

    // ============================================================ Mapped network drives

    public sealed class DriveRowViewModel
    {
        public DriveRowViewModel(NetworkDriveRow r) { Row = r; }
        public NetworkDriveRow Row { get; private set; }
        public string Title { get { return Row.Letter + "   " + Row.RemotePath; } }
        public string StatusText { get { return Row.Connected ? "Connected" : "Not connected"; } }
        public string UserText
        {
            get
            {
                if (!string.IsNullOrEmpty(Row.UserName)) return "Username: " + Row.UserName + (Row.HasSavedLogin ? "  (login saved in Windows)" : "");
                return Row.HasSavedLogin ? "Login saved in Windows" : "Uses your Windows sign-in";
            }
        }
        public bool IsConnected { get { return Row.Connected; } }
    }

    public sealed class LoginViewModel
    {
        public string Title { get; set; }
        public string Intro { get; set; }
        public string UserName { get; set; }
        /// <summary>Filled from the PasswordBox when the button is clicked; cleared by the caller straight after use.</summary>
        public string Password { get; set; }
    }

    /// <summary>Mapped network drives with their saved username; change a drive's login, or remove a drive.</summary>
    public sealed class NetworkDrivesViewModel : ObservableObject
    {
        private readonly AppServices _app;
        private readonly NetworkDrives _drives;
        private bool _busy;
        private string _status;

        public NetworkDrivesViewModel(AppServices app, INetworkDriveApi api = null)
        {
            _app = app;
            _drives = new NetworkDrives(api ?? new NetworkDriveApi(), app.Log);
            Rows = new ObservableCollection<DriveRowViewModel>();
            RefreshCommand = new AsyncRelayCommand(_ => LoadAsync(), _ => !_busy);
            ChangeLoginCommand = new AsyncRelayCommand(o => ChangeLoginAsync(o as DriveRowViewModel), _ => !_busy);
            RemoveCommand = new AsyncRelayCommand(o => RemoveAsync(o as DriveRowViewModel), _ => !_busy);
        }

        public ObservableCollection<DriveRowViewModel> Rows { get; private set; }
        public ICommand RefreshCommand { get; private set; }
        public ICommand ChangeLoginCommand { get; private set; }
        public ICommand RemoveCommand { get; private set; }
        public bool IsBusy { get { return _busy; } private set { Set(ref _busy, value); CommandManager.InvalidateRequerySuggested(); } }
        public string Status { get { return _status; } private set { Set(ref _status, value); } }

        public async Task LoadAsync()
        {
            IsBusy = true;
            try
            {
                var list = await Task.Run(() => _drives.List());
                Rows.Clear();
                foreach (var r in list) Rows.Add(new DriveRowViewModel(r));
                Status = Rows.Count == 0 ? "No network drives are mapped for your account." : null;
            }
            catch (Exception ex)
            {
                _app.Log.Error("Network drive list failed", ex);
                Status = "Windows didn't list the network drives.";
            }
            finally { IsBusy = false; }
        }

        private async Task ChangeLoginAsync(DriveRowViewModel row)
        {
            if (row == null) return;
            var vm = new LoginViewModel
            {
                Title = "Change the login for " + row.Row.Letter,
                Intro = row.Row.RemotePath + "\n\nUse this when the password was changed and Windows just says there's a problem. S.W.A.T. closes Windows' old connection to "
                    + row.Row.Server + ", reconnects with the login you type, and saves it for next time. The old saved login is replaced, which can't be undone. "
                    + "Windows doesn't let any app show a saved password.",
                UserName = row.Row.UserName
            };
            if (!NetworkDialogs.Login(vm)) return;
            IsBusy = true;
            Status = "Connecting to " + row.Row.Server + "...";
            NetworkDriveResult res;
            var user = vm.UserName; var pass = vm.Password;
            vm.Password = null;
            try { res = await Task.Run(() => _drives.ChangeLogin(row.Row.Letter, user, pass)); }
            catch (Exception ex) { _app.Log.Error("Change network drive login failed", ex); res = new NetworkDriveResult { Message = "Something went wrong. Check the drive in File Explorer." }; }
            finally { pass = null; IsBusy = false; }
            Status = res.Message;
            Dialogs.Message(vm.Title, res.Message);
            await LoadAsync();
            Status = res.Message;
        }

        private async Task RemoveAsync(DriveRowViewModel row)
        {
            if (row == null) return;
            var r = row.Row;
            var vm = new ConfirmViewModel
            {
                Title = "Remove network drive " + r.Letter,
                Intro = "This drive will be disconnected and Windows will stop reconnecting it:",
                Lines = new List<string> { r.Letter + "   " + r.RemotePath + (string.IsNullOrEmpty(r.UserName) ? "" : "   (username " + r.UserName + ")") },
                Warning = "This can't be undone by S.W.A.T. Files on the server aren't touched. To use the drive again, map it in File Explorer (This PC > Map network drive) with the path above.",
                PrimaryText = "Remove drive",
                FocusCancel = true
            };
            if (r.HasSavedLogin) { vm.CheckText = "Also delete the saved login for " + r.Server + " (kept if another drive uses it)"; vm.CheckValue = true; }
            if (!Dialogs.Confirm(vm)) return;
            IsBusy = true;
            NetworkDriveResult res;
            try { res = await Task.Run(() => _drives.Remove(r.Letter, r.HasSavedLogin && vm.CheckValue)); }
            catch (Exception ex) { _app.Log.Error("Remove network drive failed", ex); res = new NetworkDriveResult { Message = "Something went wrong. Check the drive in File Explorer." }; }
            finally { IsBusy = false; }
            await LoadAsync();
            Status = res.Message;
        }
    }
}
