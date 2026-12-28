using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization.Json;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;

namespace SWAT.Core
{
    public static class AppInfo
    {
        public const string ProductName = "S.W.A.T.";
        public const string ProductLongName = "Simple Windows Administration Toolkit";
        public const string WebsiteUrl = "https://andrewcheyne.com/downloads/";

        /// <summary>What people see, for example "v1.0 (2026.12.28.5)": ReleaseName and the build version from Directory.Build.props.</summary>
        public static string DisplayVersion
        {
            get
            {
                var a = typeof(AppInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>();
                return "v" + (a == null ? Version : a.InformationalVersion);
            }
        }

        /// <summary>Build version in YYYY.MM.DD.N format (set once in Directory.Build.props). Used in logs, history and release tags.</summary>
        public static string Version
        {
            get
            {
                var v = typeof(AppInfo).Assembly.GetName().Version;
                return v.Major + "." + v.Minor.ToString("00") + "." + v.Build.ToString("00") + "." + v.Revision;
            }
        }

        /// <summary>Build date taken from the version number; null if the version is not date-formatted.</summary>
        public static DateTime? BuildDate
        {
            get
            {
                var v = typeof(AppInfo).Assembly.GetName().Version;
                try { return new DateTime(v.Major, v.Minor, v.Build); }
                catch (ArgumentOutOfRangeException) { return null; }
            }
        }
    }

    /// <summary>Locations under %LOCALAPPDATA%\SWAT. Nothing is ever written next to the portable EXE.</summary>
    public sealed class AppPaths
    {
        public AppPaths(string root)
        {
            Root = root;
        }

        public static AppPaths Default()
        {
            return new AppPaths(Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SWAT"));
        }

        public string Root { get; private set; }
        public string Logs { get { return Path.Combine(Root, "logs"); } }
        public string Backups { get { return Path.Combine(Root, "backups"); } }
        public string Exports { get { return Path.Combine(Root, "exports"); } }
        public string SettingsFile { get { return Path.Combine(Root, "settings.json"); } }

        /// <summary>Creates a directory that only the current user, SYSTEM and Administrators can modify.</summary>
        public static void EnsureSecureDirectory(string path, ILogger log)
        {
            Directory.CreateDirectory(path);
            try
            {
                var info = new DirectoryInfo(path);
                var sec = info.GetAccessControl();
                sec.SetAccessRuleProtection(true, false);
                foreach (FileSystemAccessRule r in sec.GetAccessRules(true, false, typeof(SecurityIdentifier)))
                    sec.RemoveAccessRule(r);
                var inherit = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
                sec.AddAccessRule(new FileSystemAccessRule(WindowsIdentity.GetCurrent().User,
                    FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
                sec.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
                    FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
                sec.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
                    FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
                info.SetAccessControl(sec);
            }
            catch (Exception ex)
            {
                // Not fatal: the folder is still inside the user's profile. Record that hardening failed.
                if (log != null) log.Warn("Could not restrict permissions on " + path + ": " + ex.Message);
            }
        }
    }

    public interface ILogger
    {
        void Info(string message);
        void Warn(string message);
        void Error(string message, Exception ex = null);
    }

    public sealed class NullLogger : ILogger
    {
        public static readonly NullLogger Instance = new NullLogger();
        public void Info(string message) { }
        public void Warn(string message) { }
        public void Error(string message, Exception ex = null) { }
    }

    /// <summary>
    /// Plain-text rolling daily log. Records operation metadata and limited diagnostics only.
    /// Bounded: files older than RetentionDays are removed and each day is capped at MaxBytesPerFile.
    /// </summary>
    public sealed class FileLogger : ILogger
    {
        public const int RetentionDays = 30;
        public const long MaxBytesPerFile = 2L * 1024 * 1024;

        private readonly string _dir;
        private readonly object _lock = new object();
        private bool _failedOnce;

        public FileLogger(string logDirectory)
        {
            _dir = logDirectory;
            try
            {
                AppPaths.EnsureSecureDirectory(_dir, null);
                Prune();
            }
            catch { _failedOnce = true; }
        }

        public string Directory { get { return _dir; } }

        public void Info(string message) { Write("INFO ", message); }
        public void Warn(string message) { Write("WARN ", message); }

        public void Error(string message, Exception ex = null)
        {
            Write("ERROR", ex == null ? message : message + " | " + ex.GetType().Name + ": " + ex.Message);
        }

        private void Write(string level, string message)
        {
            try
            {
                lock (_lock)
                {
                    var path = Path.Combine(_dir, "swat-" + DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".log");
                    var fi = new FileInfo(path);
                    if (fi.Exists && fi.Length > MaxBytesPerFile) return;
                    var line = DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture)
                        + " " + level + " " + Redact.Text(message ?? "").Replace("\r", " ").Replace("\n", " ") + Environment.NewLine;
                    File.AppendAllText(path, line, Encoding.UTF8);
                }
            }
            catch
            {
                // Logging must never crash the app. Only remember that it failed.
                _failedOnce = true;
            }
        }

        public bool HadWriteFailure { get { return _failedOnce; } }

        public void Prune()
        {
            if (!System.IO.Directory.Exists(_dir)) return;
            var cutoff = DateTime.Now.AddDays(-RetentionDays);
            foreach (var f in System.IO.Directory.GetFiles(_dir, "swat-*.log"))
            {
                try { if (File.GetLastWriteTime(f) < cutoff) File.Delete(f); } catch { }
            }
        }

        /// <summary>Deletes SWAT's own log files only.</summary>
        public int ClearAll()
        {
            int n = 0;
            lock (_lock)
            {
                if (!System.IO.Directory.Exists(_dir)) return 0;
                foreach (var f in System.IO.Directory.GetFiles(_dir, "swat-*.log"))
                {
                    try { File.Delete(f); n++; } catch { }
                }
            }
            return n;
        }
    }

    public static class JsonFile
    {
        /// <summary>Single-line JSON (no indentation) for line-delimited messaging.</summary>
        public static string SerializeCompact<T>(T value)
        {
            var ser = new DataContractJsonSerializer(typeof(T));
            using (var ms = new MemoryStream())
            {
                using (var w = JsonReaderWriterFactory.CreateJsonWriter(ms, Encoding.UTF8, false, false))
                    ser.WriteObject(w, value);
                return Encoding.UTF8.GetString(ms.ToArray());
            }
        }

        public static string Serialize<T>(T value)
        {
            var ser = new DataContractJsonSerializer(typeof(T));
            using (var ms = new MemoryStream())
            {
                using (var w = JsonReaderWriterFactory.CreateJsonWriter(ms, Encoding.UTF8, false, true))
                    ser.WriteObject(w, value);
                return Encoding.UTF8.GetString(ms.ToArray());
            }
        }

        public static T Deserialize<T>(string json)
        {
            var ser = new DataContractJsonSerializer(typeof(T));
            using (var ms = new MemoryStream(Encoding.UTF8.GetBytes(json)))
                return (T)ser.ReadObject(ms);
        }

        /// <summary>Writes via a temp file so a crash cannot leave a half-written file.</summary>
        public static void WriteAtomic(string path, string text)
        {
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, text, new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(tmp, path, null);
            else File.Move(tmp, path);
        }
    }

    public static class SizeFormat
    {
        /// <summary>Locale-aware size, e.g. "1.5 GB" with the current culture's decimal separator.</summary>
        public static string Bytes(long bytes)
        {
            string[] units = { "B", "KB", "MB", "GB", "TB" };
            double v = bytes;
            int i = 0;
            while (v >= 1024 && i < units.Length - 1) { v /= 1024; i++; }
            return i == 0
                ? bytes.ToString("N0", CultureInfo.CurrentCulture) + " B"
                : v.ToString("N1", CultureInfo.CurrentCulture) + " " + units[i];
        }
    }

    public sealed class FeatureRegistry
    {
        private readonly List<IFeature> _features = new List<IFeature>();

        public void Register(IFeature feature)
        {
            if (feature == null) throw new ArgumentNullException("feature");
            if (_features.Any(f => string.Equals(f.Metadata.Id, feature.Metadata.Id, StringComparison.Ordinal)))
                throw new InvalidOperationException("Duplicate feature id " + feature.Metadata.Id);
            _features.Add(feature);
        }

        public IReadOnlyList<IFeature> All { get { return _features; } }

        public IFeature Get(string id)
        {
            return _features.FirstOrDefault(f => string.Equals(f.Metadata.Id, id, StringComparison.Ordinal));
        }
    }
}

