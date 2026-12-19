using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace SWAT.Core
{
    /// <summary>One saved choice: which preference and which option the user wants.</summary>
    [DataContract]
    public sealed class PreferenceValue
    {
        public PreferenceValue() { }
        public PreferenceValue(string id, string value) { Id = id; Value = value; }
        [DataMember(Order = 1)] public string Id { get; set; }
        [DataMember(Order = 2)] public string Value { get; set; }

        private static readonly Regex ValueRule = new Regex(@"^[a-z0-9_\-]{1,32}$", RegexOptions.Compiled);

        /// <summary>Ids may contain an app name, so allow any printable text up to a sane length.</summary>
        public bool IsWellFormed()
        {
            return !string.IsNullOrWhiteSpace(Id) && Id.Length <= 200 && !Id.Any(char.IsControl)
                && Value != null && ValueRule.IsMatch(Value);
        }
    }

    public sealed class PreferenceOption
    {
        public PreferenceOption(string key, string label) { Key = key; Label = label; }
        public string Key { get; private set; }
        public string Label { get; private set; }
        public override string ToString() { return Label; }
    }

    /// <summary>What Windows has right now for one preference. Read-only; detection never changes anything.</summary>
    public sealed class PreferenceState
    {
        public Availability Availability { get; set; } = Availability.Unknown;
        /// <summary>Option key matching Windows' current value, or null when it matches none (mixed/custom/unknown).</summary>
        public string CurrentKey { get; set; }
        /// <summary>Plain-English description of the current value.</summary>
        public string CurrentLabel { get; set; }
        /// <summary>Short, plain explanation when the preference cannot be used.</summary>
        public string Reason { get; set; }
    }

    /// <summary>
    /// A Windows setting expressed as a simple choice. The UI only needs these members; the operation that
    /// actually changes Windows is a normal engine feature (backup, verify, journal, undo).
    /// </summary>
    public interface IPreference
    {
        string Id { get; }
        string Group { get; }
        string Title { get; }
        string Description { get; }
        string MoreInfo { get; }
        /// <summary>For toggles the first option is "on" and the second "off".</summary>
        IReadOnlyList<PreferenceOption> Options { get; }
        bool IsToggle { get; }
        /// <summary>SWAT cannot make this change itself; the user finishes it in Windows (ManualUri).</summary>
        bool IsManual { get; }
        string ManualUri { get; }
        string ManualButtonText { get; }
        /// <summary>Unavoidable side effect, shown in the short review (e.g. "Takes effect next time you sign in").</summary>
        string SideEffect { get; }
        RestartType Restart { get; }

        Task<PreferenceState> DetectAsync(CancellationToken ct);

        /// <summary>The operation that makes Windows match the option. Null for manual preferences.</summary>
        IFeature CreateChange(string optionKey);
    }

    public static class PreferencePlanner
    {
        public static bool IsUsable(PreferenceState s)
        {
            return s != null && s.Availability == Availability.Available;
        }

        public static bool IsValidOption(IPreference p, string key)
        {
            return key != null && p.Options.Any(o => o.Key == key);
        }

        /// <summary>True when applying would really change Windows.</summary>
        public static bool NeedsChange(IPreference p, PreferenceState s, string desired)
        {
            return !p.IsManual && IsUsable(s) && IsValidOption(p, desired) && s.CurrentKey != desired;
        }

        /// <summary>True when the user wants something only they can finish in Windows (e.g. default browser).</summary>
        public static bool NeedsManualHelp(IPreference p, PreferenceState s, string desired)
        {
            return p.IsManual && IsUsable(s) && desired == p.Options[0].Key && s.CurrentKey != desired;
        }

        public static string LabelFor(IPreference p, string key)
        {
            var o = p.Options.FirstOrDefault(x => x.Key == key);
            return o == null ? null : o.Label;
        }
    }

    /// <summary>The user's saved choices, kept in settings.json separately from what Windows currently has.</summary>
    public sealed class PreferenceStore
    {
        private readonly SettingsStore _settings;
        private readonly object _lock = new object();
        private UserSettings _cache;

        public PreferenceStore(SettingsStore settings) { _settings = settings; }

        private UserSettings Settings { get { return _cache ?? (_cache = _settings.Load()); } }

        public string Get(string id)
        {
            lock (_lock)
            {
                var v = Settings.Preferences.FirstOrDefault(p => p.Id == id);
                return v == null ? null : v.Value;
            }
        }

        public IReadOnlyList<PreferenceValue> All()
        {
            lock (_lock) { return Settings.Preferences.Select(p => new PreferenceValue(p.Id, p.Value)).ToList(); }
        }

        public void Set(string id, string value)
        {
            lock (_lock)
            {
                Settings.Preferences.RemoveAll(p => p.Id == id);
                if (value != null) Settings.Preferences.Add(new PreferenceValue(id, value));
                _settings.Save(Settings);
            }
        }

        public void Remove(IEnumerable<string> ids)
        {
            lock (_lock)
            {
                var set = new HashSet<string>(ids);
                Settings.Preferences.RemoveAll(p => set.Contains(p.Id));
                _settings.Save(Settings);
            }
        }

        public string GetCheck(string key)
        {
            lock (_lock)
            {
                var v = Settings.Checks.FirstOrDefault(p => p.Id == key);
                return v == null ? null : v.Value;
            }
        }

        public void SetCheck(string key, string value)
        {
            lock (_lock)
            {
                Settings.Checks.RemoveAll(p => p.Id == key);
                if (value != null) Settings.Checks.Add(new PreferenceValue(key, value));
                _settings.Save(Settings);
            }
        }

        public IReadOnlyList<string> RememberedCleanup()
        {
            lock (_lock) { return Settings.RememberedCleanup.ToList(); }
        }

        public void SetRememberedCleanup(IEnumerable<string> ids)
        {
            lock (_lock)
            {
                Settings.RememberedCleanup.Clear();
                Settings.RememberedCleanup.AddRange(ids.Where(i => i != "CLEAN.RECYCLE").Distinct());
                _settings.Save(Settings);
            }
        }

        // ---- Named profiles (PREF.MULTI). Switching only stages values; Apply My Preferences stays the only apply action.
        public string ActiveProfile { get { lock (_lock) return Settings.ActiveProfile; } }

        public IReadOnlyList<string> ProfileNames()
        {
            lock (_lock)
            {
                var names = Settings.Profiles.Select(p => p.Name).ToList();
                if (!names.Contains(Settings.ActiveProfile)) names.Insert(0, Settings.ActiveProfile);
                return names;
            }
        }

        private void StoreActiveLocked()
        {
            var cur = Settings.Profiles.FirstOrDefault(p => p.Name == Settings.ActiveProfile);
            if (cur == null) { cur = new NamedProfile { Name = Settings.ActiveProfile }; Settings.Profiles.Add(cur); }
            cur.Preferences = Settings.Preferences.Select(v => new PreferenceValue(v.Id, v.Value)).ToList();
        }

        public void SwitchProfile(string name)
        {
            lock (_lock)
            {
                if (name == Settings.ActiveProfile) return;
                var target = Settings.Profiles.FirstOrDefault(p => p.Name == name);
                if (target == null) return;
                StoreActiveLocked();
                Settings.ActiveProfile = name;
                Settings.Preferences = target.Preferences.Select(v => new PreferenceValue(v.Id, v.Value)).ToList();
                _settings.Save(Settings);
            }
        }

        public bool CreateProfile(string name, IEnumerable<PreferenceValue> values)
        {
            lock (_lock)
            {
                name = (name ?? "").Trim();
                if (!NamedProfile.IsValidName(name) || Settings.Profiles.Any(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))
                    || string.Equals(name, Settings.ActiveProfile, StringComparison.OrdinalIgnoreCase)) return false;
                StoreActiveLocked();
                var list = values.Where(v => v.IsWellFormed()).GroupBy(v => v.Id).Select(g => new PreferenceValue(g.Key, g.Last().Value)).ToList();
                Settings.Profiles.Add(new NamedProfile { Name = name, Preferences = list });
                Settings.ActiveProfile = name;
                Settings.Preferences = list.Select(v => new PreferenceValue(v.Id, v.Value)).ToList();
                _settings.Save(Settings);
                return true;
            }
        }

        public bool DeleteActiveProfile()
        {
            lock (_lock)
            {
                StoreActiveLocked();
                if (Settings.Profiles.Count < 2) return false;
                Settings.Profiles.RemoveAll(p => p.Name == Settings.ActiveProfile);
                var next = Settings.Profiles[0];
                Settings.ActiveProfile = next.Name;
                Settings.Preferences = next.Preferences.Select(v => new PreferenceValue(v.Id, v.Value)).ToList();
                _settings.Save(Settings);
                return true;
            }
        }

        public void ReplaceAll(IEnumerable<PreferenceValue> values)
        {
            lock (_lock)
            {
                Settings.Preferences.Clear();
                Settings.Preferences.AddRange(values.Where(v => v.IsWellFormed()).GroupBy(v => v.Id).Select(g => g.Last()));
                _settings.Save(Settings);
            }
        }
    }
}
