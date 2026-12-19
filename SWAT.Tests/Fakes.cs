using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SWAT.Core;

namespace SWAT.Tests
{
    /// <summary>In-memory registry that behaves like the real one for existence, type and key tracking.</summary>
    public sealed class InMemoryRegistry : IRegistry
    {
        private readonly Dictionary<string, RegistryValueSnapshot> _values = new Dictionary<string, RegistryValueSnapshot>();
        private readonly HashSet<string> _keys = new HashSet<string>();
        // Windows keeps the original case of key names but compares them case-insensitively.
        private readonly Dictionary<string, string> _keyCase = new Dictionary<string, string>();
        private void AddKey(RegHive h, RegViewKind v, string sub)
        {
            var k = K(h, v, sub);
            _keys.Add(k);
            if (!_keyCase.ContainsKey(k)) _keyCase[k] = h + "|" + v + "|" + sub;
        }

        public bool ThrowOnWrite { get; set; }
        public int WriteCount { get; private set; }

        private static string K(RegHive h, RegViewKind v, string sub) { return h + "|" + v + "|" + sub.ToLowerInvariant(); }
        private static string V(RegistryTarget t) { return K(t.Hive, t.View, t.SubKey) + "|" + t.Name.ToLowerInvariant(); }

        public void SeedDword(RegistryTarget t, int value)
        {
            AddKey(t.Hive, t.View, t.SubKey);
            _values[V(t)] = RegistryValueSnapshot.DWord(t, value);
        }

        public void SeedKey(RegistryTarget t) { AddKey(t.Hive, t.View, t.SubKey); }

        public void SeedValue(RegistryValueSnapshot s)
        {
            var t = s.ToTarget();
            AddKey(t.Hive, t.View, t.SubKey);
            s.KeyExisted = true;
            s.Exists = true;
            _values[V(t)] = s;
        }

        public bool KeyExists(RegistryTarget t) { return _keys.Contains(K(t.Hive, t.View, t.SubKey)); }

        public RegistryValueSnapshot ReadValue(RegistryTarget t)
        {
            var snap = RegistryValueSnapshot.ForTarget(t);
            snap.KeyExisted = _keys.Contains(K(t.Hive, t.View, t.SubKey));
            RegistryValueSnapshot stored;
            if (_values.TryGetValue(V(t), out stored))
            {
                snap.Exists = true;
                snap.Kind = stored.Kind;
                snap.Data = stored.Data;
            }
            return snap;
        }

        public void WriteValue(RegistryValueSnapshot value)
        {
            if (ThrowOnWrite) throw new UnauthorizedAccessException("denied");
            WriteCount++;
            var t = value.ToTarget();
            AddKey(t.Hive, t.View, t.SubKey);
            _values[V(t)] = new RegistryValueSnapshot
            {
                Hive = value.Hive, View = value.View, SubKey = value.SubKey, Name = value.Name,
                KeyExisted = true, Exists = true, Kind = value.Kind, Data = value.Data
            };
        }

        public void DeleteValue(RegistryTarget t)
        {
            if (ThrowOnWrite) throw new UnauthorizedAccessException("denied");
            _values.Remove(V(t));
        }

        public bool DeleteKeyIfEmpty(RegHive hive, RegViewKind view, string subKey)
        {
            var prefix = K(hive, view, subKey) + "|";
            if (_values.Keys.Any(k => k.StartsWith(prefix, StringComparison.Ordinal))) return false;
            if (_keys.Any(k => k.StartsWith(K(hive, view, subKey) + @"\", StringComparison.Ordinal))) return false;
            _keyCase.Remove(K(hive, view, subKey));
            return _keys.Remove(K(hive, view, subKey));
        }

        public IReadOnlyList<string> GetSubKeyNames(RegHive hive, RegViewKind view, string subKey)
        {
            var prefix = K(hive, view, subKey) + @"\";
            return _keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal))
                .Select(k => _keyCase[k].Substring(prefix.Length).Split('\\')[0]).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        public IReadOnlyList<RegistryValueSnapshot> ReadAllValues(RegHive hive, RegViewKind view, string subKey)
        {
            var prefix = K(hive, view, subKey) + "|";
            return _values.Where(kv => kv.Key.StartsWith(prefix, StringComparison.Ordinal))
                .Select(kv => kv.Value).ToList();
        }
    }

    public sealed class FakeOs : IOsInfoProvider
    {
        public OsInfo Info = new OsInfo
        {
            ProductName = "Windows 11 Pro",
            EditionId = "Professional",
            DisplayVersion = "25H2",
            Build = 26200,
            Ubr = 1,
            Architecture = CpuArchitecture.X64,
            IsElevated = false
        };
        public OsInfo GetOsInfo() { return Info; }
    }

    public sealed class FakeFiles : IFileInspector
    {
        public Dictionary<string, FileFacts> Facts = new Dictionary<string, FileFacts>(StringComparer.OrdinalIgnoreCase);
        public FileFacts Inspect(string path)
        {
            FileFacts f;
            return path != null && Facts.TryGetValue(path, out f) ? f : new FileFacts();
        }
    }

    public sealed class TestHarness : IDisposable
    {
        public readonly string Root = Path.Combine(Path.GetTempPath(), "swat-tests-" + Guid.NewGuid().ToString("N"));
        public readonly InMemoryRegistry Registry = new InMemoryRegistry();
        public readonly FakeOs Os = new FakeOs();
        public readonly NullShellNotifier Shell = new NullShellNotifier();
        public readonly FakeFiles Files = new FakeFiles();
        public readonly AppPaths Paths;
        public readonly HistoryStore Store;
        public readonly FeatureServices Services;

        public TestHarness()
        {
            Directory.CreateDirectory(Root);
            Paths = new AppPaths(Path.Combine(Root, "appdata"));
            Store = new HistoryStore(Paths, NullLogger.Instance);
            Services = new FeatureServices
            {
                Registry = Registry, Os = Os, Shell = Shell, Files = Files, Log = NullLogger.Instance
            };
        }

        public OperationEngine NewEngine() { return new OperationEngine(Store, Os, Registry, NullLogger.Instance); }

        public void Dispose()
        {
            try { ForceDelete(Root); } catch { }
        }

        public static void ForceDelete(string dir)
        {
            if (!Directory.Exists(dir)) return;
            // Remove junctions/symlinks first (link only, never their targets).
            foreach (var d in new DirectoryInfo(dir).EnumerateDirectories("*", SearchOption.AllDirectories).ToList())
            {
                try { if ((d.Attributes & FileAttributes.ReparsePoint) != 0) Directory.Delete(d.FullName, false); } catch { }
            }
            foreach (var f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
            {
                try { File.SetAttributes(f, FileAttributes.Normal); } catch { }
            }
            Directory.Delete(dir, true);
        }
    }
}


