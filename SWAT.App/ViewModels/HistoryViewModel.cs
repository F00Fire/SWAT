using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using Microsoft.Win32;
using SWAT.Core;

namespace SWAT.App.ViewModels
{
    public sealed class HistoryRowViewModel
    {
        public HistoryRowViewModel(HistoryEntry entry) { Entry = entry; }
        public HistoryEntry Entry { get; private set; }
        public string When { get { var d = Entry.Operation.Started; return d.HasValue ? d.Value.ToLocalTime().ToString("g") : "Unknown time"; } }
        public string Name { get { return Entry.Operation.FeatureName; } }
        public string Status
        {
            get
            {
                var shown = Entry.Operation.Label ?? Entry.Operation.Status;
                var s = Entry.Batch.Kind == "Rollback" ? "Undo: " + shown : shown;
                return Entry.Operation.IsReverted ? s + " (undone)" : s;
            }
        }
        public string Message { get { return Entry.Operation.Message; } }
        public string Recovery
        {
            get
            {
                if (Entry.Batch.Kind == "Rollback") return null;
                switch (Entry.Operation.Reversibility)
                {
                    case "Full": return Entry.Operation.Before.Count == 0 ? null : Entry.Operation.IsReverted ? "Already undone" : "Can be undone";
                    case "Manual": return "Manual recovery only";
                    default: return "Can't be undone";
                }
            }
        }
    }

    /// <summary>Advanced: full history with Undo, export and logs. Reached only from About.</summary>
    public sealed class HistoryViewModel : ObservableObject
    {
        private readonly AppServices _app;
        private HistoryRowViewModel _selected;
        private string _notice;

        public HistoryViewModel(AppServices app)
        {
            _app = app;
            Rows = new ObservableCollection<HistoryRowViewModel>();
            UndoCommand = new AsyncRelayCommand(_ => UndoAsync(), _ => Selected != null);
            ExportCommand = new RelayCommand(_ => Export(), _ => Rows.Count > 0);
        }

        public ObservableCollection<HistoryRowViewModel> Rows { get; private set; }
        public ICommand UndoCommand { get; private set; }
        public ICommand ExportCommand { get; private set; }
        public HistoryRowViewModel Selected { get { return _selected; } set { if (Set(ref _selected, value)) CommandManager.InvalidateRequerySuggested(); } }
        public string Notice { get { return _notice; } set { Set(ref _notice, value); } }
        public bool IsEmpty { get { return Rows.Count == 0; } }

        public void Refresh()
        {
            Rows.Clear();
            foreach (var e in _app.History.List()) Rows.Add(new HistoryRowViewModel(e));
            Raise("IsEmpty");
            if (_app.History.UnreadableCount > 0) Notice = _app.History.UnreadableCount + " history file(s) couldn't be read and were skipped.";
        }

        private async Task UndoAsync()
        {
            var row = Selected;
            var preview = _app.History.PreviewRollback(row.Entry);
            if (!preview.CanRevert) { Notice = preview.Reason; return; }
            bool force = false;
            if (preview.Conflicts.Count > 0)
            {
                if (!Dialogs.YesNo("Undo", "Something else changed this setting after S.W.A.T. did. Undo anyway and overwrite the newer value?")) return;
                force = true;
            }
            else if (!Dialogs.YesNo("Undo", "Put back exactly what Windows had before \"" + row.Name + "\"?")) return;

            try
            {
                var r = await _app.History.RollbackAsync(row.Entry, force, CancellationToken.None);
                Notice = r.Message;
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException || ex is System.Security.SecurityException)
            {
                Notice = "Windows denied access. Undoing an all-users change needs S.W.A.T. to be run as administrator.";
            }
            Refresh();
        }

        private void Export()
        {
            var dlg = new SaveFileDialog { Title = "Export history", FileName = "swat-history-" + DateTime.Now.ToString("yyyy-MM-dd") + ".txt", Filter = "Text file (*.txt)|*.txt" };
            if (dlg.ShowDialog() != true) return;
            try
            {
                var sb = new StringBuilder();
                sb.AppendLine("S.W.A.T. " + AppInfo.DisplayVersion + " history");
                foreach (var r in Rows)
                {
                    sb.AppendLine(r.When + " | " + r.Name + " | " + r.Status);
                    if (!string.IsNullOrEmpty(r.Message)) sb.AppendLine("    " + r.Message);
                }
                File.WriteAllText(dlg.FileName, sb.ToString());
                Notice = "History exported.";
            }
            catch (Exception ex) { _app.Log.Error("History export failed", ex); Notice = "That file couldn't be saved: " + ex.Message; }
        }
    }
}
