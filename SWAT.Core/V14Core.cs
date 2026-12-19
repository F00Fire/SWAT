using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using System.Text;
using System.Text.RegularExpressions;

namespace SWAT.Core
{
    /// <summary>Builds arguments for the fixed tools SWAT runs. Scripts are compile-time constants with validated inserts only.</summary>
    public static class ToolArgs
    {
        public const string PsPrefix = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand ";
        public static readonly Regex PsArgsRule = new Regex(@"^-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand [A-Za-z0-9+/=]{4,30000}$", RegexOptions.Compiled);

        public static string PowerShell(string script)
        {
            var full = "$ProgressPreference='SilentlyContinue'; [Console]::OutputEncoding=[Text.Encoding]::UTF8; " + script;
            return PsPrefix + Convert.ToBase64String(Encoding.Unicode.GetBytes(full));
        }

        /// <summary>Text safe to place inside a single-quoted PowerShell string (no quotes, backticks, $, wildcards or line breaks).</summary>
        public static bool IsSafePsLiteral(string s)
        {
            return !string.IsNullOrEmpty(s) && s.Length <= 300 && s.IndexOfAny(new[] { '\'', '"', '`', '$', '\r', '\n', '[', ']', '*', '?', ';', '|', '&', '<', '>' }) < 0;
        }
    }

    /// <summary>A feature that receives one validated data block from the parent process (used by the administrator helper).</summary>
    public interface IPayloadFeature : IFeature
    {
        void SetPayload(string data);
    }

    /// <summary>Moves files to the Recycle Bin so the user can restore them.</summary>
    public interface IRecycler
    {
        bool SendToRecycleBin(string path, out string error);
    }

    [DataContract]
    public sealed class NamedProfile
    {
        public NamedProfile() { Preferences = new List<PreferenceValue>(); }
        [OnDeserializing] private void OnDeserializing(StreamingContext c) { Preferences = new List<PreferenceValue>(); }
        [DataMember(Order = 1)] public string Name { get; set; }
        [DataMember(Order = 2)] public List<PreferenceValue> Preferences { get; set; }

        private static readonly Regex NameRule = new Regex(@"^[\p{L}\p{N} _\-']{1,40}$", RegexOptions.Compiled);
        public static bool IsValidName(string n) { return n != null && NameRule.IsMatch(n.Trim()) && n.Trim().Length > 0; }
    }

    /// <summary>Removes the user's home folder from text before it is logged or exported.</summary>
    public static class Redact
    {
        private static readonly string Profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        public static string Text(string s)
        {
            if (string.IsNullOrEmpty(s) || string.IsNullOrEmpty(Profile)) return s;
            var idx = s.IndexOf(Profile, StringComparison.OrdinalIgnoreCase);
            if (idx < 0) return s;
            var sb = new StringBuilder();
            int pos = 0;
            while (idx >= 0)
            {
                sb.Append(s, pos, idx - pos).Append("%USERPROFILE%");
                pos = idx + Profile.Length;
                idx = s.IndexOf(Profile, pos, StringComparison.OrdinalIgnoreCase);
            }
            sb.Append(s, pos, s.Length - pos);
            return sb.ToString();
        }
    }

    public static class SettingsMigration
    {
        /// <summary>Ids renamed between releases. Applied when settings or preference files are read.</summary>
        public static readonly Dictionary<string, string> Renamed = new Dictionary<string, string>
        {
            { "PRIV.ADS_ID", "PRIV.AD_ID" }
        };

        public static void Apply(List<PreferenceValue> values)
        {
            if (values == null) return;
            foreach (var v in values)
            {
                string to;
                if (v != null && v.Id != null && Renamed.TryGetValue(v.Id, out to)) v.Id = to;
            }
            var dedup = values.Where(v => v != null).GroupBy(v => v.Id).Select(g => g.Last()).ToList();
            values.Clear();
            values.AddRange(dedup);
        }
    }
}
