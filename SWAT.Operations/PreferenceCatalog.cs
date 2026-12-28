using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SWAT.Core;

namespace SWAT.Operations
{
    public static class PreferenceGroups
    {
        public const string Appearance = "Windows appearance";
        public const string Explorer = "File Explorer";
        public const string Privacy = "Privacy";
        public const string Startup = "Startup apps";
        public const string Browser = "Browser";
        public const string Power = "Power";

        public static readonly string[] Order = { Appearance, Explorer, Privacy, Startup, Power, Browser };
    }

    /// <summary>A Windows Settings page offered under a preference group for things SWAT does not change itself.</summary>
    public sealed class SettingsLink
    {
        public SettingsLink(string group, string text, string uri, int minBuild = 0) { Group = group; Text = text; Uri = uri; MinBuild = minBuild; }
        /// <summary>The link is hidden on Windows builds older than this.</summary>
        public int MinBuild { get; private set; }
        public string Group { get; private set; }
        public string Text { get; private set; }
        public string Uri { get; private set; }
    }

    public sealed class DwordOption
    {
        public DwordOption(string key, string label, int value) { Key = key; Label = label; Value = value; }
        public string Key { get; private set; }
        public string Label { get; private set; }
        public int Value { get; private set; }
    }

    /// <summary>A DWORD toggle with an explicit target value, used by the preference engine for either direction.</summary>
    public sealed class ConfiguredDwordFeature : DwordToggleFeature
    {
        private readonly Func<int?, string> _describe;
        private readonly Func<FeatureServices, string> _policy;

        public ConfiguredDwordFeature(FeatureMetadata meta, FeatureServices s, RegistryTarget target, int desired,
            Func<int?, string> describe, Func<FeatureServices, string> policy)
            : base(meta, s, target, desired)
        {
            _describe = describe;
            _policy = policy;
        }

        protected override string Describe(int? value) { return _describe(value); }
        protected override string PolicyReason() { return _policy == null ? null : _policy(Services); }
    }

    /// <summary>A preference stored as one current-user DWORD. Options map to exact values.</summary>
    public sealed class DwordPreference : IPreference
    {
        private readonly FeatureServices _s;
        private readonly RegistryTarget _target;
        private readonly DwordOption[] _options;
        private readonly string _absentKey;
        private readonly Func<FeatureServices, string> _policy;
        private readonly int _minBuild;
        private readonly FeatureCategory _category;

        public DwordPreference(string id, string group, FeatureCategory category, string title, string description, string moreInfo,
            FeatureServices s, RegistryTarget target, DwordOption[] options, string absentKey, bool isToggle,
            Func<FeatureServices, string> policy = null, string sideEffect = null, RestartType restart = RestartType.None, int minBuild = WindowsBuild.Windows10)
        {
            Id = id; Group = group; Title = title; Description = description; MoreInfo = moreInfo;
            _category = category; _s = s; _target = target; _options = options; _absentKey = absentKey;
            _policy = policy; _minBuild = minBuild;
            IsToggle = isToggle; SideEffect = sideEffect; Restart = restart;
            Options = options.Select(o => new PreferenceOption(o.Key, o.Label)).ToList();
        }

        public string Id { get; private set; }
        public string Group { get; private set; }
        public string Title { get; private set; }
        public string Description { get; private set; }
        public string MoreInfo { get; private set; }
        public IReadOnlyList<PreferenceOption> Options { get; private set; }
        public bool IsToggle { get; private set; }
        public bool IsManual { get { return false; } }
        public string ManualUri { get { return null; } }
        public string ManualButtonText { get { return null; } }
        public string SideEffect { get; private set; }
        public RestartType Restart { get; private set; }

        private string Label(int? v)
        {
            if (v == null) return PreferencePlanner.LabelFor(this, _absentKey) ?? "Windows default";
            var o = _options.FirstOrDefault(x => x.Value == v.Value);
            return o != null ? o.Label : "Custom setting";
        }

        public Task<PreferenceState> DetectAsync(CancellationToken ct)
        {
            var st = new PreferenceState();
            var os = _s.Os.GetOsInfo();
            if (os.Build < _minBuild)
            {
                st.Availability = Availability.UnsupportedBuild;
                st.Reason = "Not available on this version of Windows.";
                return Task.FromResult(st);
            }
            try
            {
                var snap = _s.Registry.ReadValue(_target);
                if (snap.Exists && snap.Kind != "DWord")
                {
                    st.Availability = Availability.Unavailable;
                    st.Reason = "Windows stores this setting in a way SWAT doesn't recognise, so it is left alone.";
                    return Task.FromResult(st);
                }
                var v = snap.AsInt();
                var match = v == null ? _absentKey : _options.Where(o => o.Value == v.Value).Select(o => o.Key).FirstOrDefault();
                st.CurrentKey = match;
                st.CurrentLabel = Label(v);
                var policy = _policy == null ? null : _policy(_s);
                if (policy != null) { st.Availability = Availability.ManagedByPolicy; st.Reason = policy; }
                else st.Availability = Availability.Available;
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException || ex is System.Security.SecurityException)
            {
                st.Availability = Availability.Unavailable;
                st.Reason = "Windows didn't let SWAT read this setting.";
            }
            return Task.FromResult(st);
        }

        public IFeature CreateChange(string optionKey)
        {
            var o = _options.First(x => x.Key == optionKey);
            var meta = new FeatureMetadata
            {
                Id = Id, Category = _category, Name = Title, Kind = FeatureKind.Change, Risk = RiskTier.Moderate,
                Scope = ChangeScope.CurrentUser, Reversibility = Reversibility.Full, Restart = Restart, MinBuild = _minBuild
            };
            return new ConfiguredDwordFeature(meta, _s, _target, o.Value, Label, _policy);
        }
    }

    /// <summary>"Reduce Windows suggestions": several ContentDeliveryManager switches, changing only those present on this PC.</summary>
    public sealed class SuggestionsPreference : IPreference
    {
        private readonly FeatureServices _s;
        public const string PrefId = "PRIV.SUGGESTIONS";

        public SuggestionsPreference(FeatureServices s)
        {
            _s = s;
            Options = new[] { new PreferenceOption("reduce", "Reduced"), new PreferenceOption("default", "Windows default") };
        }

        public string Id { get { return PrefId; } }
        public string Group { get { return PreferenceGroups.Privacy; } }
        public string Title { get { return "Reduce Windows suggestions and tips"; } }
        public string Description { get { return "Fewer suggested apps, tips and promotions in Start, Settings and the lock screen."; } }
        public string MoreInfo
        {
            get
            {
                return "Turns off the suggestion switches Windows keeps for your account. Only switches that already exist on this PC are changed, "
                     + "so SWAT never adds settings Windows doesn't use. Windows updates can add new kinds of suggestions.";
            }
        }
        public IReadOnlyList<PreferenceOption> Options { get; private set; }
        public bool IsToggle { get { return true; } }
        public bool IsManual { get { return false; } }
        public string ManualUri { get { return null; } }
        public string ManualButtonText { get { return null; } }
        public string SideEffect { get { return null; } }
        public RestartType Restart { get { return RestartType.None; } }

        public Task<PreferenceState> DetectAsync(CancellationToken ct)
        {
            var st = new PreferenceState();
            try
            {
                var values = PrivacyCatalog.SuggestionSwitches
                    .Select(d => _s.Registry.ReadValue(new RegistryTarget(RegHive.CurrentUser, PrivacyCatalog.ContentDeliveryKey, d.Name)))
                    .Where(v => v.Exists && v.Kind == "DWord").Select(v => v.AsInt()).ToList();
                if (values.Count == 0)
                {
                    st.Availability = Availability.Unavailable;
                    st.Reason = "This version of Windows doesn't have these switches.";
                    return Task.FromResult(st);
                }
                st.Availability = Availability.Available;
                if (values.All(v => v == 0)) { st.CurrentKey = "reduce"; st.CurrentLabel = "Reduced"; }
                else if (values.All(v => v != 0)) { st.CurrentKey = "default"; st.CurrentLabel = "Windows default"; }
                else { st.CurrentKey = null; st.CurrentLabel = "Partly reduced"; }
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException || ex is System.Security.SecurityException)
            {
                st.Availability = Availability.Unavailable;
                st.Reason = "Windows didn't let SWAT read these settings.";
            }
            return Task.FromResult(st);
        }

        public IFeature CreateChange(string optionKey)
        {
            bool reduce = optionKey == "reduce";
            return new DwordSetFeature(new FeatureMetadata
            {
                Id = PrefId, Category = FeatureCategory.Privacy, Name = Title, Kind = FeatureKind.Change, Risk = RiskTier.Moderate,
                Scope = ChangeScope.CurrentUser, Reversibility = Reversibility.Full
            }, _s, PrivacyCatalog.ContentDeliveryKey, PrivacyCatalog.SuggestionSwitches, reduce ? 0 : 1, null, reduce ? "off" : "on");
        }
    }

    /// <summary>One of the user's own startup apps, as an on/off preference.</summary>
    public sealed class StartupAppPreference : IPreference
    {
        private readonly FeatureServices _s;
        private readonly StartupReader _reader;
        private readonly StartupEntry _entry;

        public StartupAppPreference(FeatureServices s, StartupReader reader, StartupEntry entry)
        {
            _s = s; _reader = reader; _entry = entry;
            Options = new[] { new PreferenceOption("on", "On"), new PreferenceOption("off", "Off") };
        }

        public static string IdFor(StartupEntry e) { return "START.APP/" + e.SourceKind + "/" + e.ApprovalName; }

        public string Id { get { return IdFor(_entry); } }
        public string Group { get { return PreferenceGroups.Startup; } }
        public string Title { get { return FriendlyName(_entry.Name); } }
        public static string FriendlyName(string name)
        {
            if (name.Length > 13 && name.StartsWith("electron.app.", StringComparison.OrdinalIgnoreCase)) name = name.Substring(13);
            if (System.Text.RegularExpressions.Regex.IsMatch(name, "^MicrosoftEdgeAutoLaunch_[0-9A-Fa-f]+$")) return "Microsoft Edge (background start)";
            return name;
        }
        public string Description
        {
            get { return string.IsNullOrEmpty(_entry.Publisher) ? "Starts when you sign in" : _entry.Publisher; }
        }
        public string MoreInfo
        {
            get
            {
                return "Turning this off stops it starting automatically, the same as Task Manager's Startup apps page. The app is not uninstalled "
                     + "and you can still open it yourself. Location: " + (_entry.SourceKind == "RUN" ? "your startup list" : "your Startup folder") + ".";
            }
        }
        public IReadOnlyList<PreferenceOption> Options { get; private set; }
        public bool IsToggle { get { return true; } }
        public bool IsManual { get { return false; } }
        public string ManualUri { get { return null; } }
        public string ManualButtonText { get { return null; } }
        public string SideEffect { get { return "Startup changes take effect the next time you sign in."; } }
        public RestartType Restart { get { return RestartType.None; } }

        public Task<PreferenceState> DetectAsync(CancellationToken ct)
        {
            var on = _entry.State == "Enabled";
            return Task.FromResult(new PreferenceState
            {
                Availability = Availability.Available,
                CurrentKey = on ? "on" : "off",
                CurrentLabel = on ? "On" : "Off"
            });
        }

        public IFeature CreateChange(string optionKey)
        {
            var f = new StartupToggleFeature(_s, _reader, "Startup: " + _entry.Name);
            f.SetSelectedChoices(new[] { (optionKey == "on" ? "ENABLE|" : "DISABLE|") + _entry.SourceKind + "|" + _entry.ApprovalName });
            return f;
        }
    }

    /// <summary>"Use Chrome as my default browser": Windows requires the user to confirm, so SWAT only guides.</summary>
    public sealed class ChromeDefaultPreference : IPreference
    {
        public const string PrefId = "DEFAULT.CHROME";
        private readonly FeatureServices _s;

        public ChromeDefaultPreference(FeatureServices s)
        {
            _s = s;
            Options = new[] { new PreferenceOption("chrome", "Google Chrome"), new PreferenceOption("leave", "Leave as it is") };
        }

        public string Id { get { return PrefId; } }
        public string Group { get { return PreferenceGroups.Browser; } }
        public string Title { get { return "Use Google Chrome as my default browser"; } }
        public string Description { get { return "Windows asks you to confirm this yourself. SWAT opens the right page."; } }
        public string MoreInfo
        {
            get
            {
                return "Windows protects your default apps, so no program can change them silently. SWAT checks what Windows reports and, "
                     + "if Chrome isn't your default yet, opens Default apps so you can choose it.";
            }
        }
        public IReadOnlyList<PreferenceOption> Options { get; private set; }
        public bool IsToggle { get { return true; } }
        public bool IsManual { get { return true; } }
        public string ManualUri { get { return "ms-settings:defaultapps?registeredAppUser=Google%20Chrome"; } }
        public string ManualButtonText { get { return "Open Windows Default apps"; } }
        public string SideEffect { get { return null; } }
        public RestartType Restart { get { return RestartType.None; } }

        public Task<PreferenceState> DetectAsync(CancellationToken ct)
        {
            var st = new PreferenceState();
            var a = _s.Registry.ReadValue(new RegistryTarget(RegHive.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\chrome.exe", ""));
            var b = _s.Registry.ReadValue(new RegistryTarget(RegHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\App Paths\chrome.exe", ""));
            if (!a.Exists && !b.Exists)
            {
                st.Availability = Availability.NotInstalled;
                st.Reason = "Google Chrome isn't installed on this PC.";
                return Task.FromResult(st);
            }
            var prog = _s.Registry.ReadValue(new RegistryTarget(RegHive.CurrentUser,
                @"Software\Microsoft\Windows\Shell\Associations\UrlAssociations\https\UserChoice", "ProgId"));
            bool isChrome = prog.Exists && prog.Data != null && prog.Data.StartsWith("ChromeHTML", StringComparison.OrdinalIgnoreCase);
            st.Availability = Availability.Available;
            st.CurrentKey = isChrome ? "chrome" : "leave";
            st.CurrentLabel = isChrome ? "Google Chrome" : (prog.Exists ? BrowserName(prog.Data) : "Not reported by Windows");
            return Task.FromResult(st);
        }

        public IFeature CreateChange(string optionKey) { return null; }

        public static string BrowserName(string progId)
        {
            if (progId == null) return "Unknown";
            if (progId.StartsWith("ChromeHTML", StringComparison.OrdinalIgnoreCase)) return "Google Chrome";
            if (progId.StartsWith("MSEdgeHTM", StringComparison.OrdinalIgnoreCase)) return "Microsoft Edge";
            if (progId.StartsWith("FirefoxURL", StringComparison.OrdinalIgnoreCase)) return "Mozilla Firefox";
            if (progId.StartsWith("BraveHTML", StringComparison.OrdinalIgnoreCase)) return "Brave";
            if (progId.StartsWith("Opera", StringComparison.OrdinalIgnoreCase)) return "Opera";
            return "Another browser";
        }
    }

    public static class PreferenceCatalog
    {
        private const string Advanced = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";

        /// <summary>The fixed list of preferences. Startup apps are added separately because they differ per PC.</summary>
        public static List<IPreference> CreateStatic(FeatureServices s, Func<string, bool?> classicMenuVerdict = null, Func<string, bool?> groupingVerdict = null)
        {
            // Windows 10 calls File Explorer's start page "Quick access"; Windows 11 calls it "Home". Same setting.
            var explorerHome = s.Os.GetOsInfo().IsWindows11 ? "Home" : "Quick access";
            Func<FeatureServices, string> folderPolicy = svc => ExplorerPolicy.FolderOptions(svc.Registry);
            Func<FeatureServices, string> adsPolicy = svc =>
                svc.Registry.ReadValue(new RegistryTarget(RegHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\AdvertisingInfo", "DisabledByGroupPolicy")).AsInt() == 1
                    ? "Your organisation manages this setting on this PC." : null;

            return new IPreference[]
            {
                new DwordPreference("EXP.START_TASKBAR", PreferenceGroups.Appearance, FeatureCategory.ExplorerUi,
                    "Taskbar icons", "Where the Start button and app icons sit on the taskbar.",
                    "Changes the Windows 11 taskbar alignment for your account. The taskbar usually moves straight away; if it doesn't, SWAT can restart File Explorer for you when you ask.",
                    s, new RegistryTarget(RegHive.CurrentUser, Advanced, "TaskbarAl"),
                    new[] { new DwordOption("center", "Centred", 1), new DwordOption("left", "Left", 0) }, "center", false,
                    null, "The taskbar may need File Explorer to restart before it moves.", RestartType.Explorer, WindowsBuild.Windows11),

                new ClassicMenuPreference(s, classicMenuVerdict),

                new DwordPreference("EXP.EXTENSIONS", PreferenceGroups.Explorer, FeatureCategory.ExplorerUi,
                    "Show file extensions", "Show endings like .pdf and .exe on file names.",
                    "Changes File Explorer's 'Hide extensions for known file types' option for your account.",
                    s, new RegistryTarget(RegHive.CurrentUser, Advanced, "HideFileExt"),
                    new[] { new DwordOption("on", "On", 0), new DwordOption("off", "Off", 1) }, "off", true,
                    folderPolicy, "Open File Explorer windows may need refreshing (F5)."),

                new DwordPreference("EXP.HIDDENFILES", PreferenceGroups.Explorer, FeatureCategory.ExplorerUi,
                    "Show hidden files and folders", "Show items that are marked as hidden.",
                    "Changes File Explorer's 'Hidden files and folders' option for your account. Protected Windows system files stay hidden.",
                    s, new RegistryTarget(RegHive.CurrentUser, Advanced, "Hidden"),
                    new[] { new DwordOption("on", "On", 1), new DwordOption("off", "Off", 2) }, "off", true,
                    folderPolicy, "Open File Explorer windows may need refreshing (F5)."),

                new DwordPreference("EXP.HOME", PreferenceGroups.Explorer, FeatureCategory.ExplorerUi,
                    "File Explorer opens to", "The first page you see when you open File Explorer.",
                    "Changes File Explorer's 'Open File Explorer to' option for your account.",
                    s, new RegistryTarget(RegHive.CurrentUser, Advanced, "LaunchTo"),
                    new[] { new DwordOption("home", explorerHome, 2), new DwordOption("thispc", "This PC", 1) }, "home", false,
                    folderPolicy),

                new DwordPreference("PRIV.AD_ID", PreferenceGroups.Privacy, FeatureCategory.Privacy,
                    "Let apps show me personalised ads", "Allows apps to use your advertising ID.",
                    "This is the advertising ID switch in Windows privacy settings. Turning it off doesn't remove ads; they just aren't personalised using this ID.",
                    s, new RegistryTarget(RegHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled"),
                    new[] { new DwordOption("on", "On", 1), new DwordOption("off", "Off", 0) }, "on", true,
                    adsPolicy),

                new SuggestionsPreference(s),
                new ChromeDefaultPreference(s)
            }.Concat(PreferenceCatalogV14.Create(s, groupingVerdict)).ToList();
        }

        public static List<IPreference> CreateStartup(FeatureServices s, StartupReader reader, CancellationToken ct)
        {
            return reader.Read(ct)
                .Where(e => e.IsCurrentUser && (e.State == "Enabled" || e.State == "Disabled"))
                .GroupBy(StartupAppPreference.IdFor).Select(g => g.First())
                .OrderBy(e => StartupAppPreference.FriendlyName(e.Name), StringComparer.CurrentCultureIgnoreCase)
                .Select(e => (IPreference)new StartupAppPreference(s, reader, e)).ToList();
        }

        public static StartupReader DefaultStartupReader(FeatureServices s)
        {
            return new StartupReader(s.Registry, s.Files,
                Environment.GetFolderPath(Environment.SpecialFolder.Startup),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup));
        }

        public static readonly SettingsLink[] Links =
        {
            new SettingsLink(PreferenceGroups.Appearance, "Theme and colours", "ms-settings:personalization-colors"),
            new SettingsLink(PreferenceGroups.Privacy, "Optional diagnostic data", "ms-settings:privacy-feedback"),
            new SettingsLink(PreferenceGroups.Privacy, "Web results in search", "ms-settings:search-permissions"),
            new SettingsLink(PreferenceGroups.Privacy, "Camera, microphone and location", "ms-settings:privacy"),
            new SettingsLink(PreferenceGroups.Privacy, "Recall and AI features", "ms-settings:privacy", WindowsBuild.Windows11),
            new SettingsLink(PreferenceGroups.Privacy, "Activity history", "ms-settings:privacy-activityhistory"),
            new SettingsLink(PreferenceGroups.Startup, "All startup apps in Windows", "ms-settings:startupapps")
        };
    }

    // ------------------------------------------------------------------------------------------------------------

    public sealed class BatchResult
    {
        public List<OperationRecord> Operations { get; } = new List<OperationRecord>();
        public List<string> BatchIds { get; } = new List<string>();
        public bool AdminDeclined { get; set; }
        public string Error { get; set; }
    }

    /// <summary>
    /// Runs a set of features: administrator ones through the short-lived elevated helper (one UAC prompt),
    /// the rest in this process. Everything is journaled; actions that never ran are journaled as Skipped.
    /// </summary>
    public sealed class BatchExecutor
    {
        private readonly OperationEngine _engine;
        private readonly HistoryStore _store;
        private readonly IOsInfoProvider _os;
        private readonly ILogger _log;
        private readonly Func<ElevatedRunner> _elevated;

        public BatchExecutor(OperationEngine engine, HistoryStore store, IOsInfoProvider os, ILogger log, Func<ElevatedRunner> elevated = null)
        {
            _engine = engine; _store = store; _os = os; _log = log ?? NullLogger.Instance;
            _elevated = elevated ?? (() => new ElevatedRunner(_store, _log));
        }

        public async Task<BatchResult> RunAsync(IList<IFeature> features, RunOptions options, IProgress<OperationProgress> progress, CancellationToken ct)
        {
            var result = new BatchResult();
            bool elevated = _os.GetOsInfo().IsElevated;
            var admin = features.Where(f => f.Metadata.NeedsAdmin && !elevated).ToList();
            var local = features.Where(f => !(f.Metadata.NeedsAdmin && !elevated)).ToList();

            if (admin.Count > 0)
            {
                var adminOptions = options ?? new RunOptions();
                if (options == null) { adminOptions.PayloadFeatureId = null; adminOptions.Payload = null; }
                foreach (var cf in admin.OfType<IChoiceFeature>())
                    adminOptions.Choices.Add(new ChoiceSet { FeatureId = cf.Metadata.Id, Ids = cf.SelectedChoices.ToList() });
                var er = await _elevated().RunAsync(admin, adminOptions.RestorePointFeature == null && adminOptions.Choices.Count == 0 ? options : adminOptions, progress, ct).ConfigureAwait(false);
                if (er.Declined)
                {
                    result.AdminDeclined = true;
                    result.Operations.AddRange(RecordSkipped(admin, "Administrator permission wasn't given, so this didn't run. Nothing was changed."));
                }
                else
                {
                    result.Operations.AddRange(er.Operations);
                    if (!er.Completed)
                    {
                        result.Error = er.Error ?? "The administrator helper ended unexpectedly.";
                        _store.RecoverInterrupted();
                        if (er.Operations.Count == 0)
                            result.Operations.AddRange(RecordSkipped(admin, result.Error + " Nothing was changed."));
                    }
                }
            }

            if (local.Count > 0)
            {
                if (ct.IsCancellationRequested)
                    result.Operations.AddRange(RecordSkipped(local, "Cancelled before it started. Nothing was changed."));
                else
                {
                    var batch = await _engine.RunAsync(local, progress, ct, elevated ? options : null).ConfigureAwait(false);
                    result.BatchIds.Add(batch.BatchId);
                    result.Operations.AddRange(batch.Operations);
                }
            }
            return result;
        }

        private IEnumerable<OperationRecord> RecordSkipped(IList<IFeature> features, string message)
        {
            var os = _os.GetOsInfo();
            var batch = new BatchManifest
            {
                BatchId = HistoryStore.NewBatchId(), Kind = "Apply", StartedUtc = BatchManifest.Stamp(DateTime.UtcNow),
                CompletedUtc = BatchManifest.Stamp(DateTime.UtcNow), AppVersion = AppInfo.Version, OsBuild = os.BuildString,
                Elevated = os.IsElevated, Completed = true
            };
            foreach (var f in features)
                batch.Operations.Add(new OperationRecord
                {
                    OperationId = Guid.NewGuid().ToString("N"), FeatureId = f.Metadata.Id, FeatureName = f.Metadata.Name,
                    StartedUtc = BatchManifest.Stamp(DateTime.UtcNow), StatusValue = OperationStatus.Skipped, Message = message,
                    Reversibility = f.Metadata.Reversibility.ToString(), RestartNeeded = "None"
                });
            try { _store.Save(batch); } catch (Exception ex) { _log.Error("Could not record skipped actions", ex); }
            return batch.Operations;
        }
    }
}
