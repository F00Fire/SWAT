using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SWAT.Core;

namespace SWAT.Windows
{
    /// <summary>Runs a fixed list of built-in tools with validated arguments. No shell, no arbitrary paths.</summary>
    public sealed class ProcessRunner : IProcessRunner
    {
        private static readonly Regex SafeArgs = new Regex(@"^[A-Za-z0-9 /:\-\._=]*$", RegexOptions.Compiled);

        private static string PathFor(string tool)
        {
            var sys = Environment.SystemDirectory;
            switch ((tool ?? "").ToLowerInvariant())
            {
                case "sfc": return Path.Combine(sys, "sfc.exe");
                case "dism": return Path.Combine(sys, "dism.exe");
                case "ipconfig": return Path.Combine(sys, "ipconfig.exe");
                case "netsh": return Path.Combine(sys, "netsh.exe");
                case "powercfg": return Path.Combine(sys, "powercfg.exe");
                case "ie4uinit": return Path.Combine(sys, "ie4uinit.exe");
                case "powershell": return Path.Combine(sys, @"WindowsPowerShell\v1.0\powershell.exe");
                case "winget":
                    return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        @"Microsoft\WindowsApps\winget.exe");
                default: throw new ArgumentException("Tool is not on the allow-list: " + tool);
            }
        }

        public bool IsAvailable(string tool)
        {
            try { return File.Exists(PathFor(tool)); }
            catch (ArgumentException) { return false; }
        }

        public Task<int> RunAsync(string tool, string arguments, ToolEncoding encoding, Action<string> onLine,
            CancellationToken ct, bool killOnCancel)
        {
            var path = PathFor(tool);
            bool ps = string.Equals(tool, "powershell", StringComparison.OrdinalIgnoreCase);
            // PowerShell only ever receives an encoded script built by SWAT code; every other tool gets plain, checked arguments.
            if (ps ? !ToolArgs.PsArgsRule.IsMatch(arguments ?? "") : !SafeArgs.IsMatch(arguments ?? ""))
                throw new ArgumentException("Unexpected characters in tool arguments.");
            if (!File.Exists(path)) throw new FileNotFoundException("Tool not found", path);

            var psi = new ProcessStartInfo(path, arguments ?? "")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = encoding == ToolEncoding.Utf16 ? Encoding.Unicode
                    : encoding == ToolEncoding.Utf8 ? new UTF8Encoding(false)
                    : Encoding.GetEncoding(System.Globalization.CultureInfo.CurrentCulture.TextInfo.OEMCodePage),
                StandardErrorEncoding = Encoding.UTF8
            };

            var tcs = new TaskCompletionSource<int>();
            var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
            Action<string> emit = line =>
            {
                if (line == null) return;
                var clean = line.Replace("\0", "").TrimEnd();
                if (clean.Length > 0 && onLine != null) onLine(clean);
            };
            p.OutputDataReceived += (s, e) => emit(e.Data);
            p.ErrorDataReceived += (s, e) => emit(e.Data);
            p.Exited += (s, e) =>
            {
                try { p.WaitForExit(); } catch { }
                tcs.TrySetResult(p.ExitCode);
            };

            p.Start();
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();

            if (killOnCancel)
            {
                ct.Register(() =>
                {
                    try { if (!p.HasExited) p.Kill(); } catch { }
                    tcs.TrySetCanceled();
                });
            }
            return tcs.Task;
        }
    }

    public sealed class RestorePointService : IRestorePointService
    {
        private const string Scope = @"\\.\root\default";

        public IReadOnlyList<RestorePointInfo> List()
        {
            var list = new List<RestorePointInfo>();
            try
            {
                using (var s = new ManagementObjectSearcher(new ManagementScope(Scope),
                    new ObjectQuery("SELECT SequenceNumber, Description, CreationTime FROM SystemRestore")))
                using (var results = s.Get())
                {
                    foreach (ManagementBaseObject o in results)
                    {
                        DateTime created = DateTime.MinValue;
                        try { created = ManagementDateTimeConverter.ToDateTime(Convert.ToString(o["CreationTime"])); } catch { }
                        list.Add(new RestorePointInfo
                        {
                            Sequence = Convert.ToInt32(o["SequenceNumber"]),
                            Description = Convert.ToString(o["Description"]),
                            CreatedLocal = created
                        });
                        o.Dispose();
                    }
                }
            }
            catch (ManagementException ex) when (ex.ErrorCode == ManagementStatus.AccessDenied)
            {
                throw new UnauthorizedAccessException("Windows needs administrator rights to list restore points.");
            }
            return list;
        }

        public uint Create(string description)
        {
            using (var mc = new ManagementClass(Scope + ":SystemRestore"))
            {
                var p = mc.GetMethodParameters("CreateRestorePoint");
                p["Description"] = description;
                p["RestorePointType"] = 12;   // MODIFY_SETTINGS
                p["EventType"] = 100;          // BEGIN_SYSTEM_CHANGE
                var r = mc.InvokeMethod("CreateRestorePoint", p, null);
                return Convert.ToUInt32(r["ReturnValue"]);
            }
        }

        public bool? DisabledByPolicy()
        {
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Policies\Microsoft\Windows NT\SystemRestore"))
                {
                    if (k == null) return false;
                    var v = k.GetValue("DisableSR");
                    return v is int && (int)v == 1;
                }
            }
            catch { return null; }
        }
    }

    public sealed class RecycleBinService : IRecycleBin
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct SHQUERYRBINFO
        {
            public int cbSize;
            public long i64Size;
            public long i64NumItems;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SHQueryRecycleBin(string rootPath, ref SHQUERYRBINFO info);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SHEmptyRecycleBin(IntPtr hwnd, string rootPath, uint flags);

        private const uint SHERB_NOCONFIRMATION = 0x1, SHERB_NOPROGRESSUI = 0x2, SHERB_NOSOUND = 0x4;

        public RecycleBinInfo Query()
        {
            var info = new SHQUERYRBINFO { cbSize = Marshal.SizeOf(typeof(SHQUERYRBINFO)) };
            int hr = SHQueryRecycleBin(null, ref info);
            if (hr != 0) throw new InvalidOperationException("Windows could not read the Recycle Bin (0x" + hr.ToString("X8") + ").");
            return new RecycleBinInfo { Items = info.i64NumItems, Bytes = info.i64Size };
        }

        public int Empty()
        {
            return SHEmptyRecycleBin(IntPtr.Zero, null, SHERB_NOCONFIRMATION | SHERB_NOPROGRESSUI | SHERB_NOSOUND);
        }
    }

    public sealed class DiskHealthProvider : IDiskHealthProvider
    {
        public IReadOnlyList<DiskHealthInfo> Read()
        {
            var list = new List<DiskHealthInfo>();
            try
            {
                using (var s = new ManagementObjectSearcher(new ManagementScope(@"\\.\root\Microsoft\Windows\Storage"),
                    new ObjectQuery("SELECT FriendlyName, MediaType, HealthStatus, OperationalStatus FROM MSFT_PhysicalDisk")))
                using (var results = s.Get())
                {
                    foreach (ManagementBaseObject o in results)
                    {
                        list.Add(new DiskHealthInfo
                        {
                            Name = Convert.ToString(o["FriendlyName"]),
                            MediaType = Media(o["MediaType"]),
                            Health = Health(o["HealthStatus"]),
                            Operational = Operational(o["OperationalStatus"])
                        });
                        o.Dispose();
                    }
                }
            }
            catch (ManagementException ex)
            {
                throw new NotSupportedException("Windows did not provide storage health on this PC (" + ex.ErrorCode + ").");
            }
            if (list.Count == 0) throw new NotSupportedException("Windows did not report any physical disks.");
            return list;
        }

        private static string Media(object v)
        {
            switch (v == null ? -1 : Convert.ToInt32(v))
            {
                case 3: return "HDD";
                case 4: return "SSD";
                case 5: return "SCM";
                case 0: return "Unspecified";
                default: return "Unknown";
            }
        }

        private static string Health(object v)
        {
            switch (v == null ? -1 : Convert.ToInt32(v))
            {
                case 0: return "Healthy";
                case 1: return "Warning";
                case 2: return "Unhealthy";
                default: return "Unknown";
            }
        }

        private static string Operational(object v)
        {
            var arr = v as Array;
            if (arr == null || arr.Length == 0) return "Unknown";
            var parts = new List<string>();
            foreach (var x in arr)
            {
                switch (Convert.ToInt32(x))
                {
                    case 2: parts.Add("OK"); break;
                    case 3: parts.Add("Degraded"); break;
                    case 4: parts.Add("Stressed"); break;
                    case 5: parts.Add("Predictive failure"); break;
                    case 6: parts.Add("Error"); break;
                    default: parts.Add("Status code " + Convert.ToInt32(x)); break;
                }
            }
            return string.Join(", ", parts);
        }
    }

    public sealed class ExplorerController : IExplorerController
    {
        public void RestartShell()
        {
            int session = Process.GetCurrentProcess().SessionId;
            foreach (var p in Process.GetProcessesByName("explorer"))
            {
                try { if (p.SessionId == session) p.Kill(); }
                catch { /* already gone or access denied */ }
                finally { p.Dispose(); }
            }
        }
    }
}

namespace SWAT.Windows
{
    /// <summary>Sends files to the Recycle Bin. Windows warns before deleting anything too large to recycle.</summary>
    public sealed class Recycler : SWAT.Core.IRecycler
    {
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private struct SHFILEOPSTRUCT
        {
            public IntPtr hwnd;
            public uint wFunc;
            public string pFrom;
            public string pTo;
            public ushort fFlags;
            [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)] public bool fAnyOperationsAborted;
            public IntPtr hNameMappings;
            public string lpszProgressTitle;
        }

        [System.Runtime.InteropServices.DllImport("shell32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern int SHFileOperation(ref SHFILEOPSTRUCT op);

        private const uint FO_DELETE = 3;
        private const ushort FOF_SILENT = 0x4, FOF_NOCONFIRMATION = 0x10, FOF_ALLOWUNDO = 0x40, FOF_NOERRORUI = 0x400, FOF_WANTNUKEWARNING = 0x4000;

        public bool SendToRecycleBin(string path, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) { error = "The file no longer exists."; return false; }
            var op = new SHFILEOPSTRUCT
            {
                wFunc = FO_DELETE,
                pFrom = path + "\0\0",
                fFlags = (ushort)(FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI | FOF_WANTNUKEWARNING)
            };
            int rc = SHFileOperation(ref op);
            if (rc != 0) { error = "Windows couldn't move it (code " + rc + ")."; return false; }
            if (op.fAnyOperationsAborted) { error = "Cancelled."; return false; }
            if (File.Exists(path)) { error = "It is still there (it may be in use)."; return false; }
            return true;
        }
    }

    public sealed class ResourceSnapshot
    {
        public double? CpuPercent { get; set; }
        public long TotalRam { get; set; }
        public long FreeRam { get; set; }
        public long NetBytesPerSecond { get; set; }
    }

    /// <summary>One-off measurement over about a second. Nothing keeps running afterwards.</summary>
    public static class ResourceSampler
    {
        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

        private static long NetBytes()
        {
            long b = 0;
            foreach (var n in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
            {
                if (n.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up || n.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Loopback) continue;
                try { var s = n.GetIPStatistics(); b += s.BytesReceived + s.BytesSent; } catch { }
            }
            return b;
        }

        public static ResourceSnapshot Take(System.Threading.CancellationToken ct)
        {
            var r = new ResourceSnapshot();
            long i1, k1, u1, i2, k2, u2;
            bool ok = GetSystemTimes(out i1, out k1, out u1);
            long n1 = NetBytes();
            System.Threading.Tasks.Task.Delay(1000, ct).Wait(ct);
            if (ok && GetSystemTimes(out i2, out k2, out u2))
            {
                long total = (k2 - k1) + (u2 - u1), idle = i2 - i1;
                if (total > 0) r.CpuPercent = Math.Round(100.0 * (total - idle) / total, 0);
            }
            r.NetBytesPerSecond = Math.Max(0, NetBytes() - n1);
            var mem = new NativeMethods.MEMORYSTATUSEX();
            mem.dwLength = (uint)System.Runtime.InteropServices.Marshal.SizeOf(typeof(NativeMethods.MEMORYSTATUSEX));
            if (NativeMethods.GlobalMemoryStatusEx(ref mem)) { r.TotalRam = (long)mem.ullTotalPhys; r.FreeRam = (long)mem.ullAvailPhys; }
            return r;
        }
    }
}