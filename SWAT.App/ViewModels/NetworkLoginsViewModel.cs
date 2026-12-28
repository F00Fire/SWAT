using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using SWAT.Operations;
using SWAT.Windows;

namespace SWAT.App.ViewModels
{
    public sealed class SavedLoginItemViewModel : ObservableObject
    {
        private bool _checked;
        private readonly Action _changed;
        public SavedLoginItemViewModel(SavedLoginRow row, Action changed) { Row = row; _changed = changed; }
        public SavedLoginRow Row { get; private set; }
        public string Title { get { return Row.Server + (Row.RemoteDesktop ? "   (Remote Desktop)" : ""); } }
        public string Detail
        {
            get
            {
                var parts = new List<string> { "Username: " + (Row.UserName.Length == 0 ? "(none)" : Row.UserName) };
                if (Row.Saved.HasValue) parts.Add("saved " + Row.Saved.Value.ToString("d MMM yyyy"));
                if (Row.Drives.Count > 0) parts.Add("used by drive " + string.Join(", ", Row.Drives));
                if (Row.Connected) parts.Add("connected now");
                return string.Join("  ·  ", parts);
            }
        }
        public bool IsChecked { get { return _checked; } set { if (Set(ref _checked, value) && _changed != null) _changed(); } }
    }

    /// <summary>Every saved network login; remove the ticked ones or all of them.</summary>
    public sealed class NetworkLoginsViewModel : ObservableObject
    {
        private readonly AppServices _app;
        private readonly NetworkLogins _logins;
        private bool _busy;
        private string _status;

        public NetworkLoginsViewModel(AppServices app, INetworkDriveApi api = null)
        {
            _app = app;
            _logins = new NetworkLogins(api ?? new NetworkDriveApi(), app.Log);
            Rows = new ObservableCollection<SavedLoginItemViewModel>();
            RefreshCommand = new AsyncRelayCommand(_ => LoadAsync(), _ => !_busy);
            RemoveSelectedCommand = new AsyncRelayCommand(_ => RemoveAsync(Rows.Where(r => r.IsChecked).ToList()), _ => !_busy && Rows.Any(r => r.IsChecked));
            RemoveAllCommand = new AsyncRelayCommand(_ => RemoveAsync(Rows.ToList()), _ => !_busy && Rows.Count > 0);
        }

        public ObservableCollection<SavedLoginItemViewModel> Rows { get; private set; }
        public ICommand RefreshCommand { get; private set; }
        public ICommand RemoveSelectedCommand { get; private set; }
        public ICommand RemoveAllCommand { get; private set; }
        public bool IsBusy { get { return _busy; } private set { Set(ref _busy, value); CommandManager.InvalidateRequerySuggested(); } }
        public string Status { get { return _status; } private set { Set(ref _status, value); } }
        public int SelectedCount { get { return Rows.Count(r => r.IsChecked); } }

        public async Task LoadAsync()
        {
            IsBusy = true;
            try
            {
                var list = await Task.Run(() => _logins.List());
                Rows.Clear();
                foreach (var r in list) Rows.Add(new SavedLoginItemViewModel(r, () => { Raise("SelectedCount"); CommandManager.InvalidateRequerySuggested(); }));
                Status = Rows.Count == 0 ? "Windows has no saved network logins for your account." : Rows.Count + " saved login(s).";
            }
            catch (Exception ex)
            {
                _app.Log.Error("Saved login list failed", ex);
                Status = "Windows didn't list the saved logins.";
            }
            finally { IsBusy = false; Raise("SelectedCount"); }
        }

        private async Task RemoveAsync(List<SavedLoginItemViewModel> picked)
        {
            if (picked.Count == 0) return;
            var vm = new ConfirmViewModel
            {
                Title = "Remove saved logins",
                Intro = picked.Count == 1 ? "This saved login will be removed:" : "These " + picked.Count + " saved logins will be removed:",
                Lines = picked.Select(p => p.Title + "   " + p.Row.UserName + (p.Row.Drives.Count > 0 ? "   (drive " + string.Join(", ", p.Row.Drives) + " will ask for it again)" : "")).ToList(),
                Warning = "This can't be undone. Next time you open " + (picked.Count == 1 ? "it" : "one of these") + ", Windows asks for the username and password again. Open connections to "
                    + (picked.Count == 1 ? "it" : "them") + " are closed, so save any files you have open there first. Mapped drives stay.",
                PrimaryText = picked.Count == 1 ? "Remove login" : "Remove " + picked.Count + " logins",
                FocusCancel = true
            };
            if (!Dialogs.Confirm(vm)) return;
            IsBusy = true;
            NetworkDriveResult res;
            var targets = picked.Select(p => p.Row.Target).ToList();
            try { res = await Task.Run(() => _logins.Remove(targets)); }
            catch (Exception ex) { _app.Log.Error("Removing saved logins failed", ex); res = new NetworkDriveResult { Message = "Something went wrong. Click Refresh to see what's left." }; }
            finally { IsBusy = false; }
            await LoadAsync();
            Status = res.Message;
        }
    }
}
