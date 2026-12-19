using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.Serialization;
using System.Text;

namespace SWAT.Core
{
    /// <summary>Identifies one registry value. Used to capture exact before/after state.</summary>
    public sealed class RegistryTarget
    {
        public RegistryTarget() { }
        public RegistryTarget(RegHive hive, string subKey, string name, RegViewKind view = RegViewKind.Registry64)
        { Hive = hive; SubKey = subKey; Name = name; View = view; }

        public RegHive Hive { get; set; }
        public RegViewKind View { get; set; } = RegViewKind.Registry64;
        public string SubKey { get; set; }
        public string Name { get; set; }

        public override string ToString()
        {
            return (Hive == RegHive.CurrentUser ? "HKCU" : "HKLM") + "\\" + SubKey + " [" + Name + "]";
        }
    }

    /// <summary>
    /// Exact state of one registry value, including the case where the value (or its key) did not exist.
    /// Data is stored as text so it survives JSON round-trips: DWORD/QWORD as decimal, strings as-is,
    /// binary and multi-string as base64.
    /// </summary>
    [DataContract]
    public sealed class RegistryValueSnapshot
    {
        [DataMember(Order = 1)] public string Hive { get; set; }
        [DataMember(Order = 2)] public string View { get; set; }
        [DataMember(Order = 3)] public string SubKey { get; set; }
        [DataMember(Order = 4)] public string Name { get; set; }
        [DataMember(Order = 5)] public bool KeyExisted { get; set; }
        [DataMember(Order = 6)] public bool Exists { get; set; }
        /// <summary>RegistryValueKind name: DWord, QWord, String, ExpandString, MultiString, Binary.</summary>
        [DataMember(Order = 7)] public string Kind { get; set; }
        [DataMember(Order = 8)] public string Data { get; set; }

        public RegistryTarget ToTarget()
        {
            return new RegistryTarget(
                (RegHive)Enum.Parse(typeof(RegHive), Hive),
                SubKey, Name,
                (RegViewKind)Enum.Parse(typeof(RegViewKind), View));
        }

        public static RegistryValueSnapshot ForTarget(RegistryTarget t)
        {
            return new RegistryValueSnapshot
            {
                Hive = t.Hive.ToString(),
                View = t.View.ToString(),
                SubKey = t.SubKey,
                Name = t.Name
            };
        }

        public static RegistryValueSnapshot DWord(RegistryTarget t, int value)
        {
            var s = ForTarget(t);
            s.KeyExisted = true;
            s.Exists = true;
            s.Kind = "DWord";
            s.Data = value.ToString(CultureInfo.InvariantCulture);
            return s;
        }

        public int? AsInt()
        {
            if (!Exists || Kind != "DWord") return null;
            int v;
            return int.TryParse(Data, NumberStyles.Integer, CultureInfo.InvariantCulture, out v) ? (int?)v : null;
        }

        /// <summary>Same existence, type and data. Key-existence is not part of value equality.</summary>
        public bool SameValueAs(RegistryValueSnapshot other)
        {
            if (other == null) return false;
            if (Exists != other.Exists) return false;
            if (!Exists) return true;
            return string.Equals(Kind, other.Kind, StringComparison.Ordinal)
                && string.Equals(Data, other.Data, StringComparison.Ordinal);
        }

        public string Describe()
        {
            if (!Exists) return "(not set)";
            return Kind + " " + (Data ?? "");
        }

        public static string EncodeBinary(byte[] data) { return Convert.ToBase64String(data ?? new byte[0]); }
        public static byte[] DecodeBinary(string data) { return Convert.FromBase64String(data ?? ""); }

        public static string EncodeMulti(string[] lines)
        {
            return Convert.ToBase64String(Encoding.UTF8.GetBytes(string.Join("\0", lines ?? new string[0])));
        }

        public static string[] DecodeMulti(string data)
        {
            var text = Encoding.UTF8.GetString(Convert.FromBase64String(data ?? ""));
            return text.Length == 0 ? new string[0] : text.Split('\0');
        }
    }

    /// <summary>Abstraction over the Windows registry so handlers can be tested with a fake.</summary>
    public interface IRegistry
    {
        /// <summary>Reads a value. Never throws for missing keys/values; returns Exists=false instead.</summary>
        RegistryValueSnapshot ReadValue(RegistryTarget target);

        /// <summary>Writes the value described by the snapshot (creates the key when needed).</summary>
        void WriteValue(RegistryValueSnapshot value);

        void DeleteValue(RegistryTarget target);

        /// <summary>Deletes the key only when it has no values and no sub-keys.</summary>
        bool DeleteKeyIfEmpty(RegHive hive, RegViewKind view, string subKey);

        /// <summary>All values directly under a key (empty list if the key does not exist).</summary>
        IReadOnlyList<RegistryValueSnapshot> ReadAllValues(RegHive hive, RegViewKind view, string subKey);

        /// <summary>Names of the sub-keys directly under a key (empty list if the key does not exist).</summary>
        IReadOnlyList<string> GetSubKeyNames(RegHive hive, RegViewKind view, string subKey);
    }
}

