using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SWAT.Core;

namespace SWAT.Operations
{
    public sealed class SwitchDef
    {
        public SwitchDef(string name, string label) { Name = name; Label = label; }
        public string Name { get; private set; }
        public string Label { get; private set; }
    }

    /// <summary>
    /// Several current-user DWORD switches in one key that should all be set to one value.
    /// Only switches that already exist on this PC are touched, so SWAT never invents a setting this Windows build does not use.
    /// </summary>
    public sealed class DwordSetFeature : FeatureBase
    {
        private readonly string _key;
        private readonly IReadOnlyList<SwitchDef> _defs;
        private readonly int _desired;
        private readonly Func<FeatureServices, string> _policy;
        private readonly string _word;
        private List<RegistryTarget> _present = new List<RegistryTarget>();

        public DwordSetFeature(FeatureMetadata meta, FeatureServices s, string key, IReadOnlyList<SwitchDef> defs, int desired,
            Func<FeatureServices, string> policy = null, string desiredWord = "off")
            : base(meta, s)
        {
            _key = key;
            _defs = defs;
            _desired = desired;
            _policy = policy;
            _word = desiredWord;
        }

        public IReadOnlyList<SwitchDef> Switches { get { return _defs; } }
        public string Key { get { return _key; } }

        public override bool SupportsRevert { get { return true; } }
        public override IReadOnlyList<RegistryTarget> GetRegistryTargets() { return _present; }

        public override Task<DetectResult> DetectAsync(CancellationToken ct)
        {
            var gate = GateOs();
            if (gate != null) return Task.FromResult(gate);
            var r = new DetectResult { SettingsUri = Metadata.Id == "PRIV.SUGGESTIONS" ? "ms-settings:privacy-general" : null };
            var present = new List<RegistryTarget>();
            int alreadySet = 0;
            try
            {
                var policy = _policy == null ? null : _policy(Services);
                foreach (var d in _defs)
                {
                    var t = new RegistryTarget(RegHive.CurrentUser, _key, d.Name);
                    var snap = Services.Registry.ReadValue(t);
                    if (!snap.Exists || snap.Kind != "DWord")
                    {
                        r.Details.Add(new DetailItem("Not present on this PC", d.Label, "Windows does not use this switch here, so SWAT leaves it alone"));
                        continue;
                    }
                    present.Add(t);
                    var on = snap.AsInt() != _desired;
                    if (!on) alreadySet++;
                    r.Details.Add(new DetailItem("Switches SWAT can change", d.Label, snap.AsInt() == _desired ? "Already " + _word : "Will change"));
                }
                _present = present;

                if (policy != null) { r.Availability = Availability.ManagedByPolicy; r.Reason = policy; }
                else if (present.Count == 0)
                {
                    r.Availability = Availability.Unavailable;
                    r.Reason = "None of these switches exist on this version of Windows. Use the Windows Settings page instead.";
                }
                else if (alreadySet == present.Count)
                {
                    r.Availability = Availability.AlreadyConfigured;
                    r.Reason = "All available switches are already " + _word + ".";
                }
                else r.Availability = Availability.Available;

                r.CurrentState = present.Count == 0 ? "No supported switches found" : (present.Count - alreadySet) + " of " + present.Count + " switches will change";
                r.ProposedState = "All " + _word;
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException || ex is System.Security.SecurityException)
            {
                r.Availability = Availability.Unavailable;
                r.Reason = "Windows did not allow SWAT to read these settings.";
            }
            return Task.FromResult(r);
        }

        public override async Task<PreviewResult> PreviewAsync(CancellationToken ct)
        {
            var d = await DetectAsync(ct).ConfigureAwait(false);
            var p = new PreviewResult { Summary = d.CurrentState + "  ->  all " + _word };
            foreach (var t in _present) p.Lines.Add("Changes: " + t);
            p.Lines.Add("Each switch's exact previous value is saved so you can restore it from History & Restore.");
            return p;
        }

        public override Task<ApplyResult> ApplyAsync(IProgress<string> progress, CancellationToken ct)
        {
            int changed = 0;
            foreach (var t in _present)
            {
                if (Services.Registry.ReadValue(t).AsInt() == _desired) continue;
                Services.Registry.WriteValue(RegistryValueSnapshot.DWord(t, _desired));
                changed++;
            }
            Services.Shell.NotifySettingsChanged();
            return Task.FromResult(new ApplyResult { Status = OperationStatus.Success, Message = "Set " + changed + " switch(es) to " + _word + "." });
        }

        public override Task<VerifyResult> VerifyAsync(CancellationToken ct)
        {
            var wrong = _present.Where(t => Services.Registry.ReadValue(t).AsInt() != _desired).ToList();
            return Task.FromResult(wrong.Count == 0
                ? VerifyResult.Ok("Read back from Windows: all " + _present.Count + " switch(es) are " + _word + ".")
                : VerifyResult.Fail(wrong.Count + " switch(es) did not keep the new value (" + wrong[0] + ")."));
        }

        public override RevertPreview PreviewRevert(OperationRecord original) { return RegistryRevert.Preview(Services.Registry, original); }

        public override Task<RevertResult> RevertAsync(OperationRecord original, bool force, CancellationToken ct)
        {
            var r = RegistryRevert.Restore(Services.Registry, original, force);
            if (r.Status == OperationStatus.Success) Services.Shell.NotifySettingsChanged();
            return Task.FromResult(r);
        }
    }

    public sealed class AdvertisingIdFeature : DwordToggleFeature
    {
        public const string FeatureId = "PRIV.AD_ID";

        public AdvertisingIdFeature(FeatureServices s)
            : base(new FeatureMetadata
            {
                Id = FeatureId, Category = FeatureCategory.Privacy, Kind = FeatureKind.Change,
                Name = "Advertising ID",
                Description = "Stop apps using your advertising ID to show personalised ads.",
                HelpText = "Turns off 'Let apps show me personalized ads by using my advertising ID' for your account. Does not remove ads or stop other tracking. "
                         + "SWAT saves the exact previous value for restore.",
                Risk = RiskTier.Moderate, Scope = ChangeScope.CurrentUser, Reversibility = Reversibility.Full,
                SearchTerms = new[] { "advertising", "ads", "personalised", "personalized", "tracking", "privacy" }
            }, s, new RegistryTarget(RegHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled"), 0)
        { }

        protected override string Describe(int? value) { return value == 0 ? "Off" : value == null ? "On (Windows default)" : "On"; }

        protected override string PolicyReason()
        {
            var p = Services.Registry.ReadValue(new RegistryTarget(RegHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\AdvertisingInfo", "DisabledByGroupPolicy"));
            return p.AsInt() == 1 ? "The advertising ID is controlled by policy on this PC." : null;
        }
    }

    public sealed class FileExplorerStartPageFeature : DwordToggleFeature
    {
        public const string FeatureId = "EXP.HOME";

        public FileExplorerStartPageFeature(FeatureServices s)
            : base(new FeatureMetadata
            {
                Id = FeatureId, Category = FeatureCategory.ExplorerUi, Kind = FeatureKind.Change,
                Name = "Open File Explorer to This PC",
                Description = "Make File Explorer open on This PC instead of Home.",
                HelpText = "Sets the 'Open File Explorer to' option for your account to This PC. SWAT restores the exact previous value on request.",
                Risk = RiskTier.Moderate, Scope = ChangeScope.CurrentUser, Reversibility = Reversibility.Full,
                SearchTerms = new[] { "explorer", "this pc", "home", "open to", "start page", "quick access" }
            }, s, new RegistryTarget(RegHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "LaunchTo"), 1)
        { }

        protected override string Describe(int? value)
        {
            if (value == null) return "Windows default";
            return value == 1 ? "This PC" : "Another location (value " + value + ")";
        }
    }

    public sealed class TaskbarAlignmentFeature : DwordToggleFeature
    {
        public const string FeatureId = "EXP.START_TASKBAR";

        public TaskbarAlignmentFeature(FeatureServices s)
            : base(new FeatureMetadata
            {
                Id = FeatureId, Category = FeatureCategory.ExplorerUi, Kind = FeatureKind.Change,
                Name = "Align taskbar icons to the left",
                Description = "Move the Start button and taskbar icons to the left edge, like earlier Windows versions.",
                HelpText = "Sets the Windows 11 taskbar alignment for your account. If the taskbar does not change straight away, restart Explorer or sign out. "
                         + "Other Start and taskbar options are changed in Windows Settings (use the button).",
                Risk = RiskTier.Moderate, Scope = ChangeScope.CurrentUser, Reversibility = Reversibility.Full,
                MinBuild = WindowsBuild.Windows11, Restart = RestartType.Explorer,
                SearchTerms = new[] { "taskbar", "start button", "left", "center", "centre", "alignment" }
            }, s, new RegistryTarget(RegHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarAl"), 0)
        { }

        protected override string Describe(int? value)
        {
            if (value == null) return "Centered (Windows default)";
            return value == 0 ? "Left" : "Centered";
        }

        protected override string PolicyReason() { return null; }
    }

    public static class PrivacyCatalog
    {
        public const string ContentDeliveryKey = @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";

        public static readonly SwitchDef[] SuggestionSwitches =
        {
            new SwitchDef("SubscribedContent-338389Enabled", "Tips and suggestions while using Windows"),
            new SwitchDef("SubscribedContent-338393Enabled", "Suggested content in Settings"),
            new SwitchDef("SubscribedContent-353694Enabled", "Suggested content in Settings (more)"),
            new SwitchDef("SubscribedContent-353696Enabled", "Suggested content in Settings (other)"),
            new SwitchDef("SubscribedContent-338388Enabled", "Suggestions in Start"),
            new SwitchDef("SystemPaneSuggestionsEnabled", "App suggestions in Start"),
            new SwitchDef("SoftLandingEnabled", "Tips after changes"),
            new SwitchDef("RotatingLockScreenOverlayEnabled", "Tips on the lock screen")
        };

        public static IFeature Suggestions(FeatureServices s)
        {
            return new DwordSetFeature(new FeatureMetadata
            {
                Id = "PRIV.SUGGESTIONS", Category = FeatureCategory.Privacy, Kind = FeatureKind.Change,
                Name = "Tips, suggestions and promotions",
                Description = "Turn off suggested apps, tips and promoted content in Start, Settings and the lock screen.",
                HelpText = "Turns off the content-delivery switches that Windows keeps in your account. Only switches that exist on this PC are changed, "
                         + "and each is saved and verified on its own. Windows can add new switches in updates.",
                Risk = RiskTier.Moderate, Scope = ChangeScope.CurrentUser, Reversibility = Reversibility.Full,
                SearchTerms = new[] { "suggestions", "tips", "promoted", "ads", "start menu", "lock screen", "spotlight", "content delivery" }
            }, s, ContentDeliveryKey, SuggestionSwitches, 0);
        }

        public static IFeature Diagnostics(FeatureServices s)
        {
            return new ShortcutFeature(new FeatureMetadata
            {
                Id = "PRIV.DIAGNOSTICS", Category = FeatureCategory.Privacy, Name = "Diagnostic data",
                Description = "See how Windows diagnostic data is set and open the Windows page to change optional data.",
                HelpText = "Windows always sends required diagnostic data and SWAT cannot turn that off. The optional setting is changed in Windows Settings. "
                         + "SWAT shows whether an organisation policy controls it. This is not a promise of zero telemetry."
            }, s, "ms-settings:privacy-feedback", "Open Diagnostics & feedback settings", (r, svc) =>
            {
                var p = svc.Registry.ReadValue(new RegistryTarget(RegHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry"));
                if (p.Exists)
                {
                    r.CurrentState = "Controlled by policy (AllowTelemetry = " + p.Data + ")";
                    r.Details.Add(new DetailItem("Policy", "An administrator or organisation policy sets the diagnostic data level."));
                }
                else
                {
                    r.CurrentState = "Not set by policy. You control the optional setting in Windows Settings.";
                }
                r.Details.Add(new DetailItem("Required data", "Always sent by Windows; cannot be disabled."));
            });
        }

        public static IFeature WebSearch(FeatureServices s)
        {
            return new ShortcutFeature(new FeatureMetadata
            {
                Id = "PRIV.START_WEB", Category = FeatureCategory.Privacy, Name = "Web results in Start and Search",
                Description = "Open the Windows search settings. SWAT makes no change here.",
                HelpText = "There is no verified, supported setting for turning off web results that works on every Windows build, so SWAT does not change a registry guess. "
                         + "Use Windows Settings for the options your build offers."
            }, s, "ms-settings:search-permissions", "Open Search permissions", (r, svc) =>
            {
                r.CurrentState = "Manage in Windows Settings (no change made by SWAT)";
            });
        }

        public static IFeature Activity(FeatureServices s)
        {
            return new ShortcutFeature(new FeatureMetadata
            {
                Id = "PRIV.ACTIVITY", Category = FeatureCategory.Privacy, Name = "Activity history",
                Description = "Open the Windows activity history and privacy settings. SWAT never erases your history for you.",
                HelpText = "Use the Windows privacy page to review or clear activity history yourself."
            }, s, "ms-settings:privacy-activityhistory", "Open Activity history settings", (r, svc) =>
            {
                r.CurrentState = "Manage in Windows Settings";
            });
        }

        public static IFeature WindowsUpdateCleanup(FeatureServices s)
        {
            return new ShortcutFeature(new FeatureMetadata
            {
                Id = "CLEAN.WINUPDATE", Category = FeatureCategory.Cleanup, Name = "Windows Update leftovers",
                Description = "Clean up Windows Update files using Windows' own Storage settings.",
                HelpText = "SWAT does not delete the SoftwareDistribution folder. Windows Storage settings (Temporary files) can remove update leftovers safely. "
                         + "SWAT cannot measure how much they will free, so it shows no number."
            }, s, "ms-settings:storagesense", "Open Windows Storage settings", (r, svc) =>
            {
                r.CurrentState = "Use Windows Storage settings > Temporary files";
            });
        }

        public static IFeature DefaultChrome(FeatureServices s)
        {
            return new ShortcutFeature(new FeatureMetadata
            {
                Id = "DEFAULT.CHROME", Category = FeatureCategory.Defaults, Name = "Set Chrome as default browser",
                Description = "Open the Windows Default apps page for Google Chrome. You confirm the change in Windows.",
                HelpText = "Windows protects default-app choices, so SWAT cannot and will not change them silently. SWAT can only show the right page. "
                         + "SWAT does not claim success: the card shows what Windows reports the next time you scan."
            }, s, "ms-settings:defaultapps?registeredAppUser=Google%20Chrome", "Open Default apps for Chrome", (r, svc) =>
            {
                var chrome = svc.Registry.ReadValue(new RegistryTarget(RegHive.LocalMachine,
                    @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\chrome.exe", ""));
                var chromeUser = svc.Registry.ReadValue(new RegistryTarget(RegHive.CurrentUser,
                    @"Software\Microsoft\Windows\CurrentVersion\App Paths\chrome.exe", ""));
                bool installed = chrome.Exists || chromeUser.Exists;
                var prog = svc.Registry.ReadValue(new RegistryTarget(RegHive.CurrentUser,
                    @"Software\Microsoft\Windows\Shell\Associations\UrlAssociations\https\UserChoice", "ProgId"));
                var current = prog.Exists ? FriendlyBrowser(prog.Data) : "Not reported by Windows";
                r.Details.Add(new DetailItem("Chrome installed", installed ? "Yes" : "No"));
                r.Details.Add(new DetailItem("Current default for web links", current));
                if (!installed)
                {
                    r.Availability = Availability.NotInstalled;
                    r.Reason = "Google Chrome is not installed for this PC or account.";
                    r.SettingsUri = null;
                    r.CurrentState = "Chrome not installed";
                }
                else
                {
                    r.CurrentState = prog.Exists && prog.Data == "ChromeHTML" ? "Chrome is already your default browser" : "Your default browser is " + current;
                    r.Details.Add(new DetailItem("What happens next", "Windows opens Default apps. You choose Chrome there. SWAT cannot confirm it for you."));
                }
            });
        }

        private static string FriendlyBrowser(string progId)
        {
            if (progId == null) return "Unknown";
            if (progId.StartsWith("ChromeHTML", StringComparison.OrdinalIgnoreCase)) return "Google Chrome";
            if (progId.StartsWith("MSEdgeHTM", StringComparison.OrdinalIgnoreCase)) return "Microsoft Edge";
            if (progId.StartsWith("FirefoxURL", StringComparison.OrdinalIgnoreCase)) return "Mozilla Firefox";
            if (progId.StartsWith("BraveHTML", StringComparison.OrdinalIgnoreCase)) return "Brave";
            if (progId.StartsWith("OperaStable", StringComparison.OrdinalIgnoreCase)) return "Opera";
            return "Other browser (" + progId + ")";
        }

        public static IFeature Appearance(FeatureServices s)
        {
            return new ShortcutFeature(new FeatureMetadata
            {
                Id = "DEFAULT.APPEARANCE", Category = FeatureCategory.Defaults, Name = "Theme and personalisation",
                Description = "Show your current light/dark mode and open Windows personalisation settings.",
                HelpText = "SWAT only opens the supported Windows pages. It does not change appearance itself."
            }, s, "ms-settings:personalization-colors", "Open Colors settings", (r, svc) =>
            {
                var apps = svc.Registry.ReadValue(new RegistryTarget(RegHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme"));
                var win = svc.Registry.ReadValue(new RegistryTarget(RegHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "SystemUsesLightTheme"));
                Func<RegistryValueSnapshot, string> mode = v => v.Exists ? (v.AsInt() == 0 ? "Dark" : "Light") : "Not reported";
                r.Details.Add(new DetailItem("Apps", mode(apps)));
                r.Details.Add(new DetailItem("Windows (taskbar, Start)", mode(win)));
                r.CurrentState = "Apps: " + mode(apps) + ", Windows: " + mode(win);
            });
        }
    }
}

