using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using SWAT.Core;
using SWAT.App.ViewModels;

namespace SWAT.App
{
    public partial class App : Application
    {
        private AppServices _services;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            DispatcherUnhandledException += OnDispatcherException;
            AppDomain.CurrentDomain.UnhandledException += OnDomainException;
            TaskScheduler.UnobservedTaskException += (s, a) =>
            {
                if (_services != null) _services.Log.Error("Unobserved task exception", a.Exception);
                a.SetObserved();
            };

            bool isWorker = SWAT.Operations.ElevatedWorker.IsWorkerInvocation(e.Args);
            if (!isWorker) ApplyTheme();

            try
            {
                _services = AppServices.Create();
            }
            catch (Exception ex)
            {
                MessageBox.Show("S.W.A.T. could not start: " + ex.Message, "S.W.A.T.", MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown(1);
                return;
            }

            // Short-lived elevated helper: no window, runs only allow-listed administrator actions, then exits.
            if (SWAT.Operations.ElevatedWorker.IsWorkerInvocation(e.Args))
            {
                int code = SWAT.Operations.ElevatedWorker.Run(e.Args, _services.Features, _services.Os, _services.Registry, _services.Log);
                Shutdown(code);
                return;
            }

            _services.Log.Info("S.W.A.T. " + AppInfo.Version + " started. OS build " + _services.Os.GetOsInfo().BuildString
                + ", elevated=" + _services.Os.GetOsInfo().IsElevated);

            // Housekeeping only. Reads/rewrites SWAT's own journal; never touches Windows settings.
            try { _services.Store.RecoverInterrupted(); } catch (Exception ex) { _services.Log.Error("Journal recovery failed", ex); }

            var vm = new MainViewModel(_services);
            var window = new MainWindow { DataContext = vm };
            window.RestoreFromSettings(_services.Settings.Load());
            MainWindow = window;
            Dialogs.Owner = window;
            window.Show();

            // Read-only: compare saved preferences with what Windows has now. Nothing is changed.
            var ignore = vm.StartAsync();
            if (Array.IndexOf(e.Args, SWAT.Operations.MaintenanceReminder.Argument) >= 0) vm.ShowCheckUp();
        }

        private void ApplyTheme()
        {
            string file;
            if (SystemParameters.HighContrast) file = "Theme.HighContrast.xaml";
            else file = IsLightTheme() ? "Theme.Light.xaml" : "Theme.Dark.xaml";
            Resources.MergedDictionaries.Insert(0, new ResourceDictionary
            {
                Source = new Uri("Resources/" + file, UriKind.Relative)
            });
        }

        private static bool IsLightTheme()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    var v = k == null ? null : k.GetValue("AppsUseLightTheme");
                    return !(v is int) || (int)v != 0;
                }
            }
            catch { return true; }
        }

        private void OnDispatcherException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            if (_services != null) _services.Log.Error("Unhandled UI exception", e.Exception);
            MessageBox.Show(
                "Something unexpected went wrong. Nothing further was changed by this error.\n\n"
                + "Details were saved to the SWAT log (About > Open logs folder).",
                "S.W.A.T.", MessageBoxButton.OK, MessageBoxImage.Warning);
            e.Handled = true;
        }

        private void OnDomainException(object sender, UnhandledExceptionEventArgs e)
        {
            var ex = e.ExceptionObject as Exception;
            if (_services != null) _services.Log.Error("Fatal exception", ex);
        }
    }
}

