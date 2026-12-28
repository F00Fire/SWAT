using System;
using System.Windows;
using SWAT.App.ViewModels;

namespace SWAT.App
{
    /// <summary>Tools > Network and connection tools: Bluetooth devices and mapped network drives.</summary>
    public static class NetworkDialogs
    {
        public static void Bluetooth(AppServices app)
        {
            var vm = new BluetoothViewModel(app);
            ShowOwning(new BluetoothWindow { Owner = Dialogs.Owner, DataContext = vm }, () => vm.LoadAsync());
        }

        public static void NetworkDrives(AppServices app)
        {
            var vm = new NetworkDrivesViewModel(app);
            ShowOwning(new NetworkDrivesWindow { Owner = Dialogs.Owner, DataContext = vm }, () => vm.LoadAsync());
        }

        public static void SavedLogins(AppServices app)
        {
            var vm = new NetworkLoginsViewModel(app);
            ShowOwning(new NetworkLoginsWindow { Owner = Dialogs.Owner, DataContext = vm }, () => vm.LoadAsync());
        }

        public static bool Login(LoginViewModel vm)
        {
            var w = new LoginWindow { Owner = Dialogs.Owner, DataContext = vm };
            return w.ShowDialog() == true;
        }

        /// <summary>While this window is open, confirmations and progress windows open on top of it.</summary>
        private static void ShowOwning(Window w, Func<System.Threading.Tasks.Task> load)
        {
            var previous = Dialogs.Owner;
            w.Loaded += async (s, e) => { Dialogs.Owner = w; await load(); };
            w.Closed += (s, e) => Dialogs.Owner = previous;
            w.ShowDialog();
        }
    }

    public partial class BluetoothWindow : Window
    {
        public BluetoothWindow() { InitializeComponent(); }
    }

    public partial class NetworkDrivesWindow : Window
    {
        public NetworkDrivesWindow() { InitializeComponent(); }
    }

    public partial class NetworkLoginsWindow : Window
    {
        public NetworkLoginsWindow() { InitializeComponent(); }
    }

    public partial class LoginWindow : Window
    {
        public LoginWindow()
        {
            InitializeComponent();
            Loaded += (s, e) =>
            {
                if (string.IsNullOrEmpty(UserBox.Text)) UserBox.Focus(); else PassBox.Focus();
            };
        }

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            var vm = (LoginViewModel)DataContext;
            if (string.IsNullOrWhiteSpace(UserBox.Text)) { Show("Type the username."); UserBox.Focus(); return; }
            if (PassBox.Password.Length == 0) { Show("Type the new password."); PassBox.Focus(); return; }
            vm.UserName = UserBox.Text.Trim();
            vm.Password = PassBox.Password;
            PassBox.Clear();
            DialogResult = true;
        }

        private void Show(string text) { Error.Text = text; Error.Visibility = Visibility.Visible; }
    }
}
