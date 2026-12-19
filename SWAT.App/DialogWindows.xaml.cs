using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using SWAT.App.ViewModels;

namespace SWAT.App
{
    public partial class ConfirmWindow : Window
    {
        public ConfirmWindow()
        {
            InitializeComponent();
            Loaded += (s, e) =>
            {
                var vm = DataContext as ConfirmViewModel;
                // Destructive or high-risk: Enter does not confirm and focus starts on Cancel.
                if (vm != null && vm.FocusCancel) CancelButton.Focus();
                else { PrimaryButton.IsDefault = true; PrimaryButton.Focus(); }
            };
        }

        private void Primary_Click(object sender, RoutedEventArgs e) { DialogResult = true; }
    }

    public partial class InfoWindow : Window
    {
        public InfoWindow() { InitializeComponent(); }
    }

    public partial class HistoryWindow : Window
    {
        public HistoryWindow() { InitializeComponent(); }
    }

    public partial class TaskWindow : Window
    {
        public TaskWindow()
        {
            InitializeComponent();
            Closing += OnClosing;
        }

        private void OnClosing(object sender, CancelEventArgs e)
        {
            var vm = DataContext as TaskRunViewModel;
            if (vm != null && vm.IsRunning)
            {
                e.Cancel = true;
                if (vm.CancelCommand.CanExecute(null)) vm.CancelCommand.Execute(null);
            }
        }

        private void Output_TextChanged(object sender, TextChangedEventArgs e)
        {
            var tb = sender as TextBox;
            if (tb != null) tb.ScrollToEnd();
        }
    }
}
