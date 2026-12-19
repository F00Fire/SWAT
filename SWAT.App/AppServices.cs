using System;
using System.Diagnostics;
using System.IO;
using SWAT.Core;
using SWAT.Operations;
using SWAT.Windows;

namespace SWAT.App
{
    /// <summary>Composition root: everything the UI needs, created once at startup.</summary>
    public sealed class AppServices
    {
        public AppPaths Paths;
        public FileLogger Log;
        public WindowsRegistry Registry;
        public OsInfoProvider Os;
        public FeatureServices FeatureServices;
        public FeatureRegistry Features;
        public HistoryStore Store;
        public HistoryService History;
        public OperationEngine Engine;
        public BatchExecutor Executor;
        public SettingsStore Settings;
        public PreferenceStore Preferences;

        public static AppServices Create()
        {
            var s = new AppServices();
            s.Paths = AppPaths.Default();
            try { AppPaths.EnsureSecureDirectory(s.Paths.Root, null); } catch { /* logger reports if it matters */ }
            s.Log = new FileLogger(s.Paths.Logs);
            s.Registry = new WindowsRegistry();
            s.Os = new OsInfoProvider();
            s.FeatureServices = new FeatureServices
            {
                Registry = s.Registry,
                Os = s.Os,
                Shell = new ShellNotifier(),
                Files = new FileInspector(),
                Process = new ProcessRunner(),
                RestorePoints = new RestorePointService(),
                RecycleBin = new RecycleBinService(),
                Disks = new DiskHealthProvider(),
                Explorer = new ExplorerController(),
                Recycler = new Recycler(),
                Log = s.Log
            };
            s.Features = FeatureCatalog.CreateDefault(s.FeatureServices);
            s.Store = new HistoryStore(s.Paths, s.Log);
            s.History = new HistoryService(s.Store, s.Features, s.Os, s.Log, s.Registry);
            s.Engine = new OperationEngine(s.Store, s.Os, s.Registry, s.Log);
            s.Executor = new BatchExecutor(s.Engine, s.Store, s.Os, s.Log);
            s.Settings = new SettingsStore(s.Paths, s.Log);
            s.Preferences = new PreferenceStore(s.Settings);
            return s;
        }

        public IFeature Feature(string id) { return Features.Get(id); }
    }

    /// <summary>Opens a small allow-list of destinations. Called only from explicit user clicks.</summary>
    public static class ExternalLauncher
    {
        public static bool Open(string uri, ILogger log)
        {
            if (string.IsNullOrWhiteSpace(uri)) return false;
            var allowed = uri.StartsWith(AppInfo.WebsiteUrl, StringComparison.Ordinal)
                       || uri.StartsWith("ms-settings:", StringComparison.Ordinal);
            if (!allowed)
            {
                if (log != null) log.Warn("Blocked attempt to open a non-approved address.");
                return false;
            }
            try
            {
                Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
                return true;
            }
            catch (Exception ex)
            {
                if (log != null) log.Error("Could not open " + uri, ex);
                return false;
            }
        }

        public static void OpenFolder(string path, ILogger log)
        {
            try
            {
                Directory.CreateDirectory(path);
                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + path + "\"") { UseShellExecute = false });
            }
            catch (Exception ex)
            {
                if (log != null) log.Error("Could not open folder", ex);
            }
        }
    }
}
