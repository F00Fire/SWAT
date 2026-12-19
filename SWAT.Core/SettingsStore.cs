using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;

namespace SWAT.Core
{
    /// <summary>
    /// The user's saved preference choices plus a little window state. Cleanup and tool selections are never saved.
    /// </summary>
    [DataContract]
    public sealed class UserSettings
    {
        public UserSettings() { Init(); }

        [OnDeserializing]
        private void OnDeserializing(StreamingContext c) { Init(); }

        private void Init()
        {
            SchemaVersion = 3;
            LastPage = "Preferences";
            Preferences = new List<PreferenceValue>();
            Checks = new List<PreferenceValue>();
            RememberedCleanup = new List<string>();
            Profiles = new List<NamedProfile>();
            ActiveProfile = "My PC";
        }

        [DataMember(Order = 1)] public int SchemaVersion { get; set; }
        [DataMember(Order = 2)] public string LastPage { get; set; }
        [DataMember(Order = 4)] public double WindowWidth { get; set; }
        [DataMember(Order = 5)] public double WindowHeight { get; set; }
        [DataMember(Order = 6)] public List<PreferenceValue> Preferences { get; set; }
        /// <summary>Results of checks the user made on this PC (e.g. classic menu worked on build X). Never exported.</summary>
        [DataMember(Order = 7)] public List<PreferenceValue> Checks { get; set; }
        /// <summary>Cleanup categories the user deliberately ticked. Recycle Bin is never remembered.</summary>
        [DataMember(Order = 8)] public List<string> RememberedCleanup { get; set; }
        /// <summary>Named preference sets (My PC, Gaming...). The active one is mirrored in Preferences.</summary>
        [DataMember(Order = 9)] public List<NamedProfile> Profiles { get; set; }
        [DataMember(Order = 10)] public string ActiveProfile { get; set; }
    }

    public sealed class SettingsStore
    {
        private readonly AppPaths _paths;
        private readonly ILogger _log;

        public SettingsStore(AppPaths paths, ILogger log)
        {
            _paths = paths;
            _log = log ?? NullLogger.Instance;
        }

        public UserSettings Load()
        {
            try
            {
                if (File.Exists(_paths.SettingsFile))
                {
                    var s = JsonFile.Deserialize<UserSettings>(File.ReadAllText(_paths.SettingsFile));
                    if (s != null)
                    {
                        if (s.Preferences == null) s.Preferences = new List<PreferenceValue>();
                        if (s.Checks == null) s.Checks = new List<PreferenceValue>();
                        if (s.RememberedCleanup == null) s.RememberedCleanup = new List<string>();
                        if (s.Profiles == null) s.Profiles = new List<NamedProfile>();
                        if (string.IsNullOrWhiteSpace(s.ActiveProfile)) s.ActiveProfile = "My PC";
                        // Migrate settings from earlier releases (schema 1 and 2, renamed ids).
                        SettingsMigration.Apply(s.Preferences);
                        foreach (var p in s.Profiles) SettingsMigration.Apply(p.Preferences);
                        s.Profiles.RemoveAll(p => p == null || !NamedProfile.IsValidName(p.Name));
                        foreach (var p in s.Profiles) p.Preferences.RemoveAll(v => v == null || !v.IsWellFormed());
                        s.SchemaVersion = 3;
                        s.Preferences.RemoveAll(p => p == null || !p.IsWellFormed());
                        return s;
                    }
                }
            }
            catch (Exception ex)
            {
                _log.Warn("Settings could not be read; using defaults. " + ex.Message);
            }
            return new UserSettings();
        }

        public void Save(UserSettings settings)
        {
            try
            {
                AppPaths.EnsureSecureDirectory(_paths.Root, _log);
                JsonFile.WriteAtomic(_paths.SettingsFile, JsonFile.Serialize(settings));
            }
            catch (Exception ex)
            {
                _log.Warn("Settings could not be saved. " + ex.Message);
            }
        }
    }
}
