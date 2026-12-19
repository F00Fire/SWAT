using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SWAT.Core;

namespace SWAT.Operations
{
    public sealed class StartupEntry
    {
        public string Name { get; set; }
        public string Command { get; set; }
        public string Source { get; set; }
        public string Scope { get; set; }
        /// <summary>Enabled, Disabled or Unknown.</summary>
        public string State { get; set; }
        public string Publisher { get; set; }
        public string Signer { get; set; }
        public bool FileFound { get; set; }
        /// <summary>RUN or FOLDER.</summary>
        public string SourceKind { get; set; }
        /// <summary>Name Windows uses in StartupApproved (value name or file name).</summary>
        public string ApprovalName { get; set; }
        public bool IsCurrentUser { get; set; }
    }

    /// <summary>Reads startup entries without ever running them.</summary>
    public sealed class StartupReader
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ApprovedRoot = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";

        private readonly IRegistry _reg;
        private readonly IFileInspector _files;
        private readonly string _userFolder;
        private readonly string _commonFolder;

        public StartupReader(IRegistry reg, IFileInspector files, string userStartupFolder, string commonStartupFolder)
        {
            _reg = reg;
            _files = files;
            _userFolder = userStartupFolder;
            _commonFolder = commonStartupFolder;
        }

        public List<StartupEntry> Read(CancellationToken ct)
        {
            var list = new List<StartupEntry>();
            ReadRun(list, RegHive.CurrentUser, RegViewKind.Registry64, "Run", "Registry: current user", "Current user", ct);
            ReadRun(list, RegHive.LocalMachine, RegViewKind.Registry64, "Run", "Registry: all users", "All users", ct);
            ReadRun(list, RegHive.LocalMachine, RegViewKind.Registry32, "Run32", "Registry: all users (32-bit apps)", "All users", ct);
            ReadFolder(list, _userFolder, "Startup folder: current user", "Current user", RegHive.CurrentUser, ct);
            ReadFolder(list, _commonFolder, "Startup folder: all users", "All users", RegHive.LocalMachine, ct);
            return list;
        }

        private void ReadRun(List<StartupEntry> list, RegHive hive, RegViewKind view, string approvedName,
            string source, string scope, CancellationToken ct)
        {
            IReadOnlyList<RegistryValueSnapshot> values;
            try { values = _reg.ReadAllValues(hive, view, RunKey); }
            catch (Exception ex) when (ex is UnauthorizedAccessException || ex is System.Security.SecurityException)
            {
                list.Add(new StartupEntry { Name = "(could not read)", Source = source, Scope = scope, State = "Unknown", Command = "Windows denied access to this list" });
                return;
            }

            foreach (var v in values)
            {
                ct.ThrowIfCancellationRequested();
                var cmd = v.Kind == "String" || v.Kind == "ExpandString" ? v.Data : "";
                var exe = ExtractExecutable(cmd);
                var facts = string.IsNullOrEmpty(exe) ? new FileFacts() : _files.Inspect(exe);
                list.Add(new StartupEntry
                {
                    Name = v.Name,
                    Command = cmd,
                    Source = source,
                    Scope = scope,
                    State = ApprovedState("Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\StartupApproved\\" + approvedName, v.Name),
                    Publisher = facts.Publisher,
                    Signer = facts.SignerSubject,
                    FileFound = facts.Exists,
                    SourceKind = "RUN",
                    ApprovalName = v.Name,
                    IsCurrentUser = hive == RegHive.CurrentUser
                });
            }
        }

        private void ReadFolder(List<StartupEntry> list, string folder, string source, string scope, RegHive hive, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return;
            IEnumerable<string> files;
            try { files = Directory.EnumerateFiles(folder).ToList(); }
            catch (Exception ex) when (ex is UnauthorizedAccessException || ex is IOException)
            {
                list.Add(new StartupEntry { Name = "(could not read)", Source = source, Scope = scope, State = "Unknown", Command = folder });
                return;
            }

            foreach (var f in files)
            {
                ct.ThrowIfCancellationRequested();
                var fileName = Path.GetFileName(f);
                if (string.Equals(fileName, "desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                list.Add(new StartupEntry
                {
                    Name = Path.GetFileNameWithoutExtension(f),
                    Command = f,
                    Source = source,
                    Scope = scope,
                    State = ApprovedState("Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\StartupApproved\\StartupFolder", fileName),
                    FileFound = true,
                    SourceKind = "FOLDER",
                    ApprovalName = fileName,
                    IsCurrentUser = hive == RegHive.CurrentUser
                });
            }
        }

        /// <summary>
        /// Windows records the Task Manager toggle in StartupApproved: first byte 0x02/0x06 = enabled,
        /// 0x03/0x07 = disabled. No entry means enabled. Anything else is reported as Unknown.
        /// The current user's record wins over the machine-wide one.
        /// </summary>
        private string ApprovedState(string approvedKey, string name)
        {
            foreach (var hive in new[] { RegHive.CurrentUser, RegHive.LocalMachine })
            {
                RegistryValueSnapshot s;
                try { s = _reg.ReadValue(new RegistryTarget(hive, approvedKey, name)); }
                catch { return "Unknown"; }
                if (!s.Exists) continue;
                if (s.Kind != "Binary") return "Unknown";
                byte[] data;
                try { data = RegistryValueSnapshot.DecodeBinary(s.Data); } catch { return "Unknown"; }
                if (data.Length == 0) return "Unknown";
                switch (data[0])
                {
                    case 0x02:
                    case 0x06: return "Enabled";
                    case 0x03:
                    case 0x07: return "Disabled";
                    default: return "Unknown";
                }
            }
            return "Enabled";
        }

        /// <summary>Best-effort executable path from a Run command. Never executes anything.</summary>
        public static string ExtractExecutable(string command)
        {
            if (string.IsNullOrWhiteSpace(command)) return null;
            var c = Environment.ExpandEnvironmentVariables(command.Trim());
            string candidate;
            if (c.StartsWith("\"", StringComparison.Ordinal))
            {
                int end = c.IndexOf('"', 1);
                candidate = end > 1 ? c.Substring(1, end - 1) : c.Substring(1);
            }
            else
            {
                int exe = c.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
                candidate = exe >= 0 ? c.Substring(0, exe + 4) : c.Split(' ')[0];
            }
            return candidate.IndexOfAny(Path.GetInvalidPathChars()) >= 0 ? null : candidate;
        }
    }

    /// <summary>START.INVENTORY - read-only list of startup apps. No impact figures are invented.</summary>
    public sealed class StartupInventoryFeature : FeatureBase
    {
        public const string FeatureId = "START.INVENTORY";
        private readonly StartupReader _reader;

        public StartupInventoryFeature(FeatureServices s, StartupReader reader = null)
            : base(new FeatureMetadata
            {
                Id = FeatureId,
                Category = FeatureCategory.Startup,
                Name = "Startup apps",
                Description = "List the apps that start with Windows, where they come from and whether they are enabled.",
                HelpText = "Read-only. Reads the Run registry lists and Startup folders. Nothing is run or changed. "
                         + "Signer shows the embedded certificate name; SWAT does not validate trust. "
                         + "Startup impact is not shown because Windows does not expose reliable per-item measurements here.",
                Kind = FeatureKind.Inspect,
                Risk = RiskTier.Safe,
                MinBuild = 0,
                SupportedEditions = EditionClass.All,
                Reversibility = Reversibility.Full,
                DetectIsExpensive = true,
                SearchTerms = new[] { "startup", "boot", "run", "autostart", "apps", "login", "slow" }
            }, s)
        {
            _reader = reader ?? new StartupReader(s.Registry, s.Files,
                Environment.GetFolderPath(Environment.SpecialFolder.Startup),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup));
        }

        public override Task<DetectResult> DetectAsync(CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var entries = _reader.Read(ct);
                var r = new DetectResult { Availability = Availability.Available, ItemCount = entries.Count };
                int enabled = entries.Count(e => e.State == "Enabled");
                int disabled = entries.Count(e => e.State == "Disabled");
                r.CurrentState = entries.Count + " startup item(s): " + enabled + " enabled, " + disabled + " disabled"
                    + (entries.Count - enabled - disabled > 0 ? ", " + (entries.Count - enabled - disabled) + " unknown" : "");
                r.SettingsUri = "ms-settings:startupapps";

                foreach (var e in entries.OrderBy(x => x.Source).ThenBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase))
                {
                    var who = !string.IsNullOrEmpty(e.Publisher) ? e.Publisher
                            : !string.IsNullOrEmpty(e.Signer) ? e.Signer + " (signer)"
                            : "Publisher unknown";
                    var note = e.FileFound ? "" : "  |  file not found";
                    r.Details.Add(new DetailItem(e.Source, e.Name, e.State + "  |  " + who + note + "  |  " + e.Command));
                }
                if (entries.Count == 0) r.Details.Add(new DetailItem("Startup apps", "None found in the supported locations"));
                r.Details.Add(new DetailItem("Not covered yet", "Scheduled tasks and services (planned for a later version). Startup impact: not available."));
                return r;
            }, ct);
        }
    }

    public static class FeatureCatalog
    {
        public static FeatureRegistry CreateDefault(FeatureServices s)
        {
            var reg = new FeatureRegistry();
            reg.Register(new CleanTempFeature(s));
            reg.Register(new ShowFileExtensionsFeature(s));
            reg.Register(new ShowHiddenFilesFeature(s));
            reg.Register(new StartupInventoryFeature(s));
            reg.Register(new SystemInfoFeature(s));
            reg.Register(new DriveUsageFeature(s));
            FeatureCatalogM3.Register(reg, s);
            FeatureCatalogV14.Register(reg, s);
            return reg;
        }
    }
}


