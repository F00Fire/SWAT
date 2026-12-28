using System;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;

namespace SWAT.App
{
    public abstract class ObservableObject : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;

        protected bool Set<T>(ref T field, T value, [CallerMemberName] string name = null)
        {
            if (Equals(field, value)) return false;
            field = value;
            Raise(name);
            return true;
        }

        protected void Raise([CallerMemberName] string name = null)
        {
            var h = PropertyChanged;
            if (h != null) h(this, new PropertyChangedEventArgs(name));
        }
    }

    public sealed class RelayCommand : ICommand
    {
        private readonly Action<object> _execute;
        private readonly Func<object, bool> _can;

        public RelayCommand(Action<object> execute, Func<object, bool> can = null)
        {
            _execute = execute;
            _can = can;
        }

        public event EventHandler CanExecuteChanged
        {
            add { CommandManager.RequerySuggested += value; }
            remove { CommandManager.RequerySuggested -= value; }
        }

        public bool CanExecute(object p) { return _can == null || _can(p); }
        public void Execute(object p) { _execute(p); }
    }

    /// <summary>Runs an async action; blocks re-entry while running and reports exceptions instead of crashing.</summary>
    public sealed class AsyncRelayCommand : ICommand
    {
        public static Action<Exception> ErrorHandler;

        private readonly Func<object, Task> _execute;
        private readonly Func<object, bool> _can;
        private bool _running;

        public AsyncRelayCommand(Func<object, Task> execute, Func<object, bool> can = null)
        {
            _execute = execute;
            _can = can;
        }

        public event EventHandler CanExecuteChanged
        {
            add { CommandManager.RequerySuggested += value; }
            remove { CommandManager.RequerySuggested -= value; }
        }

        public bool CanExecute(object p) { return !_running && (_can == null || _can(p)); }

        public async void Execute(object p)
        {
            if (_running) return;
            _running = true;
            CommandManager.InvalidateRequerySuggested();
            try { await _execute(p); }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                var h = ErrorHandler;
                if (h != null) h(ex);
            }
            finally
            {
                _running = false;
                CommandManager.InvalidateRequerySuggested();
            }
        }
    }

    public sealed class InverseBoolToVisibilityConverter : IValueConverter
    {
        public object Convert(object v, Type t, object p, CultureInfo c)
        {
            return (v is bool && (bool)v) ? Visibility.Collapsed : Visibility.Visible;
        }
        public object ConvertBack(object v, Type t, object p, CultureInfo c) { throw new NotSupportedException(); }
    }

    public sealed class StringToVisibilityConverter : IValueConverter
    {
        public object Convert(object v, Type t, object p, CultureInfo c)
        {
            return string.IsNullOrWhiteSpace(v as string) ? Visibility.Collapsed : Visibility.Visible;
        }
        public object ConvertBack(object v, Type t, object p, CultureInfo c) { throw new NotSupportedException(); }
    }

    /// <summary>LAN speed grade to its theme brush: GradeGood/Fair/Poor/None, or the "Tint" variant when the parameter is "Tint".</summary>
    public sealed class GradeBrushConverter : IValueConverter
    {
        public object Convert(object v, Type t, object p, CultureInfo c)
        {
            var level = v is SWAT.Operations.LanGradeLevel ? (SWAT.Operations.LanGradeLevel)v : SWAT.Operations.LanGradeLevel.None;
            var key = "Grade" + (level == SWAT.Operations.LanGradeLevel.None ? "None" : level.ToString()) + (p as string == "Tint" ? "Tint" : "");
            return Application.Current == null ? null : Application.Current.TryFindResource(key);
        }
        public object ConvertBack(object v, Type t, object p, CultureInfo c) { throw new NotSupportedException(); }
    }

    public sealed class CountToVisibilityConverter : IValueConverter
    {
        public object Convert(object v, Type t, object p, CultureInfo c)
        {
            return (v is int && (int)v > 0) ? Visibility.Visible : Visibility.Collapsed;
        }
        public object ConvertBack(object v, Type t, object p, CultureInfo c) { throw new NotSupportedException(); }
    }

    public sealed class ZeroCountToVisibilityConverter : IValueConverter
    {
        public object Convert(object v, Type t, object p, CultureInfo c)
        {
            return (v is int && (int)v == 0) ? Visibility.Visible : Visibility.Collapsed;
        }
        public object ConvertBack(object v, Type t, object p, CultureInfo c) { throw new NotSupportedException(); }
    }
}
