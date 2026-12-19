using System;
using System.Windows;
using SWAT.App.ViewModels;
using SWAT.Core;

namespace SWAT.App
{
    public partial class MainWindow : Window
    {
        public MainWindow()
        {
            InitializeComponent();
            Closing += (s, e) => SaveWindowSize();
        }

        public void RestoreFromSettings(UserSettings s)
        {
            // Fit the default size to small or highly scaled screens (for example 1280x720 at 150%).
            Width = Math.Min(Width, SystemParameters.WorkArea.Width);
            Height = Math.Min(Height, SystemParameters.WorkArea.Height);
            if (s.WindowWidth >= MinWidth && s.WindowHeight >= MinHeight
                && s.WindowWidth <= SystemParameters.WorkArea.Width && s.WindowHeight <= SystemParameters.WorkArea.Height)
            {
                Width = s.WindowWidth;
                Height = s.WindowHeight;
            }
        }

        private void SaveWindowSize()
        {
            var vm = DataContext as MainViewModel;
            if (vm == null || WindowState != WindowState.Normal) return;
            var s = vm.App.Settings.Load();
            s.WindowWidth = ActualWidth;
            s.WindowHeight = ActualHeight;
            vm.App.Settings.Save(s);
        }
    }
}
