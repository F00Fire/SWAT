using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace SWAT.Windows
{
    public sealed class MappedDriveInfo
    {
        /// <summary>"Z:".</summary>
        public string Letter { get; set; }
        /// <summary>"\\server\share".</summary>
        public string RemotePath { get; set; }
        public bool Connected { get; set; }
        /// <summary>Windows reconnects it at sign-in (stored under HKCU\Network).</summary>
        public bool Remembered { get; set; }
        /// <summary>The username the drive was mapped with, if one was given. May be empty.</summary>
        public string UserName { get; set; }
    }

    /// <summary>A saved Windows login for a server (Credential Manager, "Windows credentials"). The password is never read.</summary>
    public sealed class SavedLogin
    {
        public string Target { get; set; }
        public string UserName { get; set; }
        /// <summary>When Windows last saved it (local time).</summary>
        public DateTime? Saved { get; set; }
    }

    /// <summary>A remembered drive's raw settings, so a mapping can be put back exactly if reconnecting fails.</summary>
    public sealed class RememberedDrive
    {
        public string Letter { get; set; }
        public List<Tuple<string, RegistryValueKind, object>> Values { get; set; }
    }

    /// <summary>Mapped network drives and saved Windows logins for the current user. Everything here is per user; no administrator rights.</summary>
    public interface INetworkDriveApi
    {
        List<MappedDriveInfo> ListDrives();
        List<SavedLogin> ListSavedLogins();
        /// <summary>Remote names of every current connection (drive letters and connections without a letter).</summary>
        List<string> ListConnections();
        /// <summary>Closes a connection ("Z:" or "\\server\share"). forget = also stop reconnecting it at sign-in. Returns a Windows error code (0 = OK).
        /// Never forces: if files are open on it, it stays connected and an error code is returned.</summary>
        int Disconnect(string name, bool forget);
        int Connect(string letter, string remotePath, string userName, string password, bool remember);
        int SaveLogin(string target, string userName, string password);
        int DeleteLogin(string target);
        RememberedDrive ReadRemembered(string letter);
        void WriteRemembered(RememberedDrive drive);
        void DeleteRemembered(string letter);
    }

    public sealed class NetworkDriveApi : INetworkDriveApi
    {
        private const int RESOURCE_CONNECTED = 1, RESOURCE_REMEMBERED = 3, RESOURCETYPE_DISK = 1, RESOURCETYPE_ANY = 0;
        private const int CONNECT_UPDATE_PROFILE = 1;
        private const int ERROR_NO_MORE_ITEMS = 259, ERROR_MORE_DATA = 234, ERROR_NOT_FOUND = 1168;
        private const int CRED_TYPE_DOMAIN_PASSWORD = 2, CRED_PERSIST_ENTERPRISE = 3;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private class NETRESOURCE
        {
            public int dwScope, dwType, dwDisplayType, dwUsage;
            public string lpLocalName, lpRemoteName, lpComment, lpProvider;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct CREDENTIAL
        {
            public int Flags, Type;
            public IntPtr TargetName, Comment;
            public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
            public int CredentialBlobSize;
            public IntPtr CredentialBlob;
            public int Persist, AttributeCount;
            public IntPtr Attributes, TargetAlias, UserName;
        }

        [DllImport("mpr.dll", CharSet = CharSet.Unicode)] private static extern int WNetOpenEnum(int scope, int type, int usage, IntPtr resource, out IntPtr handle);
        [DllImport("mpr.dll", CharSet = CharSet.Unicode)] private static extern int WNetEnumResource(IntPtr handle, ref int count, IntPtr buffer, ref int bufferSize);
        [DllImport("mpr.dll")] private static extern int WNetCloseEnum(IntPtr handle);
        [DllImport("mpr.dll", CharSet = CharSet.Unicode)] private static extern int WNetGetConnection(string localName, System.Text.StringBuilder remoteName, ref int length);
        [DllImport("mpr.dll", CharSet = CharSet.Unicode)] private static extern int WNetCancelConnection2(string name, int flags, bool force);
        [DllImport("mpr.dll", CharSet = CharSet.Unicode)] private static extern int WNetAddConnection2(NETRESOURCE resource, string password, string userName, int flags);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool CredEnumerate(string filter, int flags, out int count, out IntPtr credentials);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool CredWrite(ref CREDENTIAL credential, int flags);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool CredDelete(string target, int type, int flags);
        [DllImport("advapi32.dll")] private static extern void CredFree(IntPtr buffer);

        private static List<NETRESOURCE> Enumerate(int scope, int type)
        {
            var list = new List<NETRESOURCE>();
            IntPtr h;
            if (WNetOpenEnum(scope, type, 0, IntPtr.Zero, out h) != 0) return list;
            int size = 16384;
            var buf = Marshal.AllocHGlobal(size);
            try
            {
                while (true)
                {
                    int count = -1, bs = size;
                    int rc = WNetEnumResource(h, ref count, buf, ref bs);
                    if (rc == ERROR_MORE_DATA) { Marshal.FreeHGlobal(buf); size = bs; buf = Marshal.AllocHGlobal(size); continue; }
                    if (rc != 0) break; // ERROR_NO_MORE_ITEMS or a failure: stop with what we have
                    int step = Marshal.SizeOf(typeof(NETRESOURCE));
                    for (int i = 0; i < count; i++)
                        list.Add((NETRESOURCE)Marshal.PtrToStructure(new IntPtr(buf.ToInt64() + i * step), typeof(NETRESOURCE)));
                }
            }
            finally { Marshal.FreeHGlobal(buf); WNetCloseEnum(h); }
            return list;
        }

        public List<MappedDriveInfo> ListDrives()
        {
            var map = new Dictionary<string, MappedDriveInfo>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in Enumerate(RESOURCE_REMEMBERED, RESOURCETYPE_DISK).Concat(Enumerate(RESOURCE_CONNECTED, RESOURCETYPE_DISK)))
            {
                if (string.IsNullOrEmpty(r.lpLocalName) || string.IsNullOrEmpty(r.lpRemoteName)) continue;
                var letter = r.lpLocalName.TrimEnd('\\').ToUpperInvariant();
                if (!map.ContainsKey(letter)) map[letter] = new MappedDriveInfo { Letter = letter, RemotePath = r.lpRemoteName };
            }
            foreach (var d in map.Values)
            {
                var sb = new System.Text.StringBuilder(1024); int len = sb.Capacity;
                d.Connected = WNetGetConnection(d.Letter, sb, ref len) == 0;
                var rem = ReadRemembered(d.Letter);
                d.Remembered = rem != null;
                // Only a username the drive was mapped with. (WNetGetUser reports the Windows account even when a saved login is used.)
                var v = rem == null ? null : rem.Values.FirstOrDefault(x => string.Equals(x.Item1, "UserName", StringComparison.OrdinalIgnoreCase));
                d.UserName = (v == null ? null : v.Item3 as string) ?? "";
            }
            return map.Values.OrderBy(d => d.Letter).ToList();
        }

        public List<string> ListConnections()
        {
            return Enumerate(RESOURCE_CONNECTED, RESOURCETYPE_ANY).Where(r => !string.IsNullOrEmpty(r.lpRemoteName))
                .Select(r => string.IsNullOrEmpty(r.lpLocalName) ? r.lpRemoteName : r.lpLocalName.TrimEnd('\\') + "|" + r.lpRemoteName).ToList();
        }

        public List<SavedLogin> ListSavedLogins()
        {
            var list = new List<SavedLogin>();
            int count; IntPtr p;
            if (!CredEnumerate(null, 0, out count, out p)) return list;
            try
            {
                for (int i = 0; i < count; i++)
                {
                    var c = (CREDENTIAL)Marshal.PtrToStructure(Marshal.ReadIntPtr(p, i * IntPtr.Size), typeof(CREDENTIAL));
                    if (c.Type != CRED_TYPE_DOMAIN_PASSWORD) continue;
                    // Only the target and username are read. The password blob of a Windows login isn't readable by apps anyway.
                    long ft = ((long)c.LastWritten.dwHighDateTime << 32) | (uint)c.LastWritten.dwLowDateTime;
                    list.Add(new SavedLogin
                    {
                        Target = Marshal.PtrToStringUni(c.TargetName), UserName = c.UserName == IntPtr.Zero ? "" : Marshal.PtrToStringUni(c.UserName),
                        Saved = ft > 0 ? DateTime.FromFileTimeUtc(ft).ToLocalTime() : (DateTime?)null
                    });
                }
            }
            finally { CredFree(p); }
            return list;
        }

        public int Disconnect(string name, bool forget)
        {
            return WNetCancelConnection2(name, forget ? CONNECT_UPDATE_PROFILE : 0, false);
        }

        public int Connect(string letter, string remotePath, string userName, string password, bool remember)
        {
            var r = new NETRESOURCE { dwType = RESOURCETYPE_DISK, lpLocalName = letter, lpRemoteName = remotePath };
            return WNetAddConnection2(r, password, string.IsNullOrEmpty(userName) ? null : userName, remember ? CONNECT_UPDATE_PROFILE : 0);
        }

        public int SaveLogin(string target, string userName, string password)
        {
            var bytes = System.Text.Encoding.Unicode.GetBytes(password ?? "");
            var blob = Marshal.AllocHGlobal(Math.Max(1, bytes.Length));
            var t = Marshal.StringToHGlobalUni(target);
            var u = Marshal.StringToHGlobalUni(userName ?? "");
            try
            {
                Marshal.Copy(bytes, 0, blob, bytes.Length);
                var c = new CREDENTIAL { Type = CRED_TYPE_DOMAIN_PASSWORD, TargetName = t, UserName = u, CredentialBlob = blob, CredentialBlobSize = bytes.Length, Persist = CRED_PERSIST_ENTERPRISE };
                return CredWrite(ref c, 0) ? 0 : Marshal.GetLastWin32Error();
            }
            finally
            {
                // Wipe the copies of the password this method made.
                Marshal.Copy(new byte[bytes.Length], 0, blob, bytes.Length);
                Array.Clear(bytes, 0, bytes.Length);
                Marshal.FreeHGlobal(blob); Marshal.FreeHGlobal(t); Marshal.FreeHGlobal(u);
            }
        }

        public int DeleteLogin(string target)
        {
            if (CredDelete(target, CRED_TYPE_DOMAIN_PASSWORD, 0)) return 0;
            int e = Marshal.GetLastWin32Error();
            return e == ERROR_NOT_FOUND ? 0 : e;
        }

        private static string KeyFor(string letter) { return @"Network\" + letter.TrimEnd(':').ToUpperInvariant(); }

        public RememberedDrive ReadRemembered(string letter)
        {
            using (var k = Registry.CurrentUser.OpenSubKey(KeyFor(letter)))
            {
                if (k == null) return null;
                return new RememberedDrive
                {
                    Letter = letter,
                    Values = k.GetValueNames().Select(n => Tuple.Create(n, k.GetValueKind(n), k.GetValue(n, null, RegistryValueOptions.DoNotExpandEnvironmentNames))).ToList()
                };
            }
        }

        public void WriteRemembered(RememberedDrive drive)
        {
            using (var k = Registry.CurrentUser.CreateSubKey(KeyFor(drive.Letter)))
                foreach (var v in drive.Values) k.SetValue(v.Item1, v.Item3, v.Item2);
        }

        public void DeleteRemembered(string letter)
        {
            Registry.CurrentUser.DeleteSubKeyTree(KeyFor(letter), false);
        }

        public static string Describe(int code)
        {
            return new Win32Exception(code).Message;
        }
    }
}
