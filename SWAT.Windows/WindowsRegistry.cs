using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Win32;
using SWAT.Core;

namespace SWAT.Windows
{
    /// <summary>Real registry access. Reads preserve value type and absence; writes create keys only when needed.</summary>
    public sealed class WindowsRegistry : IRegistry
    {
        private static RegistryKey OpenBase(RegHive hive, RegViewKind view)
        {
            return RegistryKey.OpenBaseKey(
                hive == RegHive.CurrentUser ? RegistryHive.CurrentUser : RegistryHive.LocalMachine,
                view == RegViewKind.Registry64 ? RegistryView.Registry64 : RegistryView.Registry32);
        }

        public RegistryValueSnapshot ReadValue(RegistryTarget target)
        {
            var snap = RegistryValueSnapshot.ForTarget(target);
            using (var baseKey = OpenBase(target.Hive, target.View))
            using (var key = baseKey.OpenSubKey(target.SubKey, false))
            {
                if (key == null) return snap;
                snap.KeyExisted = true;
                FillValue(key, target.Name, snap);
            }
            return snap;
        }

        private static void FillValue(RegistryKey key, string name, RegistryValueSnapshot snap)
        {
            if (!key.GetValueNames().Any(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase)))
                return;

            var kind = key.GetValueKind(name);
            var data = key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            snap.Exists = true;
            snap.Kind = kind.ToString();
            switch (kind)
            {
                case RegistryValueKind.DWord:
                    snap.Data = ((int)data).ToString(System.Globalization.CultureInfo.InvariantCulture);
                    break;
                case RegistryValueKind.QWord:
                    snap.Data = ((long)data).ToString(System.Globalization.CultureInfo.InvariantCulture);
                    break;
                case RegistryValueKind.String:
                case RegistryValueKind.ExpandString:
                    snap.Data = (string)data;
                    break;
                case RegistryValueKind.MultiString:
                    snap.Data = RegistryValueSnapshot.EncodeMulti((string[])data);
                    break;
                case RegistryValueKind.Binary:
                    snap.Data = RegistryValueSnapshot.EncodeBinary((byte[])data);
                    break;
                default:
                    // Types SWAT cannot restore exactly are refused rather than silently altered.
                    throw new NotSupportedException("Registry value type " + kind + " is not supported.");
            }
        }

        public void WriteValue(RegistryValueSnapshot value)
        {
            if (!value.Exists) throw new ArgumentException("Snapshot describes an absent value.");
            var t = value.ToTarget();
            using (var baseKey = OpenBase(t.Hive, t.View))
            using (var key = baseKey.CreateSubKey(t.SubKey, true))
            {
                if (key == null) throw new UnauthorizedAccessException("Could not open " + t);
                switch (value.Kind)
                {
                    case "DWord":
                        key.SetValue(t.Name, int.Parse(value.Data, System.Globalization.CultureInfo.InvariantCulture), RegistryValueKind.DWord);
                        break;
                    case "QWord":
                        key.SetValue(t.Name, long.Parse(value.Data, System.Globalization.CultureInfo.InvariantCulture), RegistryValueKind.QWord);
                        break;
                    case "String":
                        key.SetValue(t.Name, value.Data ?? "", RegistryValueKind.String);
                        break;
                    case "ExpandString":
                        key.SetValue(t.Name, value.Data ?? "", RegistryValueKind.ExpandString);
                        break;
                    case "MultiString":
                        key.SetValue(t.Name, RegistryValueSnapshot.DecodeMulti(value.Data), RegistryValueKind.MultiString);
                        break;
                    case "Binary":
                        key.SetValue(t.Name, RegistryValueSnapshot.DecodeBinary(value.Data), RegistryValueKind.Binary);
                        break;
                    default:
                        throw new NotSupportedException("Registry value type " + value.Kind + " is not supported.");
                }
            }
        }

        public void DeleteValue(RegistryTarget target)
        {
            using (var baseKey = OpenBase(target.Hive, target.View))
            using (var key = baseKey.OpenSubKey(target.SubKey, true))
            {
                if (key == null) return;
                key.DeleteValue(target.Name, false);
            }
        }

        public bool DeleteKeyIfEmpty(RegHive hive, RegViewKind view, string subKey)
        {
            // Guard: never remove shallow/system-level keys, only deep keys SWAT itself may have created.
            if (string.IsNullOrWhiteSpace(subKey) || subKey.Split('\\').Length < 4) return false;
            using (var baseKey = OpenBase(hive, view))
            {
                using (var key = baseKey.OpenSubKey(subKey, false))
                {
                    if (key == null) return false;
                    if (key.ValueCount != 0 || key.SubKeyCount != 0) return false;
                }
                baseKey.DeleteSubKey(subKey, false);
                return true;
            }
        }

        public IReadOnlyList<string> GetSubKeyNames(RegHive hive, RegViewKind view, string subKey)
        {
            using (var baseKey = OpenBase(hive, view))
            using (var key = baseKey.OpenSubKey(subKey, false))
            {
                return key == null ? new List<string>() : key.GetSubKeyNames().ToList();
            }
        }

        public IReadOnlyList<RegistryValueSnapshot> ReadAllValues(RegHive hive, RegViewKind view, string subKey)
        {
            var list = new List<RegistryValueSnapshot>();
            using (var baseKey = OpenBase(hive, view))
            using (var key = baseKey.OpenSubKey(subKey, false))
            {
                if (key == null) return list;
                foreach (var name in key.GetValueNames())
                {
                    var snap = RegistryValueSnapshot.ForTarget(new RegistryTarget(hive, subKey, name, view));
                    snap.KeyExisted = true;
                    try { FillValue(key, name, snap); }
                    catch (NotSupportedException) { snap.Exists = true; snap.Kind = "Unsupported"; snap.Data = ""; }
                    list.Add(snap);
                }
            }
            return list;
        }
    }
}

