using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using SWAT.Core;

namespace SWAT.App
{
    /// <summary>
    /// One short confirmation. Used only where the spec requires consent: deletion, listing removal, repairs,
    /// app updates and loading a preferences file.
    /// </summary>
    public sealed class ConfirmViewModel
    {
        public string Title { get; set; }
        public string Intro { get; set; }
        public List<string> Lines { get; set; } = new List<string>();
        public string Warning { get; set; }
        /// <summary>Optional single checkbox (for example "Create a restore point first").</summary>
        public string CheckText { get; set; }
        public bool CheckValue { get; set; }
        public string PrimaryText { get; set; } = "OK";
        /// <summary>Destructive or high-risk: keyboard focus starts on Cancel.</summary>
        public bool FocusCancel { get; set; }

        public bool HasCheck { get { return !string.IsNullOrEmpty(CheckText); } }
        public bool HasWarning { get { return !string.IsNullOrEmpty(Warning); } }
    }

    /// <summary>Read-only information window (PC details, network test, app list, startup list).</summary>
    public sealed class InfoViewModel
    {
        public InfoViewModel(string title, string summary, IEnumerable<DetailItem> details, string settingsUri, string settingsText, ILogger log)
        {
            Title = title;
            Summary = summary;
            var list = details.ToList();
            var view = new ListCollectionView(list);
            if (list.Any(d => !string.IsNullOrEmpty(d.Group))) view.GroupDescriptions.Add(new PropertyGroupDescription("Group"));
            Details = view;
            SettingsUri = settingsUri;
            SettingsText = settingsText ?? "Open Windows Settings";
            OpenSettingsCommand = new RelayCommand(_ => ExternalLauncher.Open(SettingsUri, log));
        }

        public string Title { get; private set; }
        public string Summary { get; private set; }
        public ListCollectionView Details { get; private set; }
        public string SettingsUri { get; private set; }
        public string SettingsText { get; private set; }
        public bool HasSettings { get { return !string.IsNullOrEmpty(SettingsUri); } }
        public ICommand OpenSettingsCommand { get; private set; }
    }

    public static class Dialogs
    {
        public static Window Owner { get; set; }

        public static bool Confirm(ConfirmViewModel vm)
        {
            var w = new ConfirmWindow { Owner = Owner, DataContext = vm };
            return w.ShowDialog() == true;
        }

        public static void Info(InfoViewModel vm)
        {
            new InfoWindow { Owner = Owner, DataContext = vm }.ShowDialog();
        }

        public static void Task(ViewModels.TaskRunViewModel vm)
        {
            var w = new TaskWindow { Owner = Owner, DataContext = vm };
            vm.RequestClose += () => w.Close();
            w.Loaded += async (s, e) => await vm.StartAsync();
            w.ShowDialog();
        }

        public static void History(AppServices app)
        {
            var vm = new ViewModels.HistoryViewModel(app);
            vm.Refresh();
            new HistoryWindow { Owner = Owner, DataContext = vm }.ShowDialog();
        }

        public static void Message(string title, string text)
        {
            MessageBox.Show(Owner, text, title, MessageBoxButton.OK, MessageBoxImage.Information);
        }

        public static bool YesNo(string title, string text)
        {
            return MessageBox.Show(Owner, text, title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
        }
    }
}
