using System;
using System.Diagnostics;
using System.Management;
using System.Security.Principal;
using Microsoft.Win32;
using SWAT.Core;

namespace SWAT.Windows
{
    /// <summary>Reads Windows edition/build, hardware summary and elevation state. Read-only.</summary>
    public sealed class OsInfoProvider : IOsInfoProvider
    {
        private readonly bool _includeGpu;
        private readonly object _lock = new object();
        private OsInfo _cached;

        public OsInfoProvider(bool includeGpu = true) { _includeGpu = includeGpu; }

        public OsInfo GetOsInfo()
        {
            lock (_lock)
            {
                if (_cached == null) _cached = Read();
                else
                {
                    // Uptime changes; everything else is stable for the life of the process.
                    _cached.Uptime = TimeSpan.FromMilliseconds(NativeMethods.GetTickCount64());
                }
                return _cached;
            }
        }

        private OsInfo Read()
        {
            var info = new OsInfo();
            using (var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
            using (var cv = hklm.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion", false))
            {
                if (cv != null)
                {
                    info.ProductName = Convert.ToString(cv.GetValue("ProductName"));
                    info.EditionId = Convert.ToString(cv.GetValue("EditionID"));
                    info.DisplayVersion = Convert.ToString(cv.GetValue("DisplayVersion") ?? cv.GetValue("ReleaseId"));
                    int build;
                    int.TryParse(Convert.ToString(cv.GetValue("CurrentBuildNumber")), out build);
                    info.Build = build;
                    var ubr = cv.GetValue("UBR");
                    info.Ubr = ubr is int ? (int)ubr : 0;
                }
                else
                {
                    // Should not happen on Windows; fall back so the app still starts and reports honestly.
                    info.Build = Environment.OSVersion.Version.Build;
                    info.ProductName = "Windows";
                }

                using (var cpu = hklm.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0", false))
                {
                    if (cpu != null) info.Cpu = (Convert.ToString(cpu.GetValue("ProcessorNameString")) ?? "").Trim();
                }
            }

            // The registry still says "Windows 10" on Windows 11. Correct it using the build number.
            if (info.Build >= 22000 && info.ProductName != null)
                info.ProductName = info.ProductName.Replace("Windows 10", "Windows 11");

            info.Architecture = DetectArchitecture();
            info.IsElevated = IsElevated();

            var mem = new NativeMethods.MEMORYSTATUSEX();
            mem.dwLength = (uint)System.Runtime.InteropServices.Marshal.SizeOf(typeof(NativeMethods.MEMORYSTATUSEX));
            if (NativeMethods.GlobalMemoryStatusEx(ref mem)) info.TotalRamBytes = (long)mem.ullTotalPhys;

            info.Uptime = TimeSpan.FromMilliseconds(NativeMethods.GetTickCount64());

            if (_includeGpu) ReadGpus(info);
            return info;
        }

        private static void ReadGpus(OsInfo info)
        {
            try
            {
                using (var s = new ManagementObjectSearcher("SELECT Name FROM Win32_VideoController"))
                using (var results = s.Get())
                {
                    foreach (ManagementBaseObject o in results)
                    {
                        var n = Convert.ToString(o["Name"]);
                        if (!string.IsNullOrWhiteSpace(n)) info.Gpus.Add(n.Trim());
                        o.Dispose();
                    }
                }
            }
            catch
            {
                // GPU is optional information. Missing data is shown as unavailable.
            }
        }

        public static bool IsElevated()
        {
            using (var id = WindowsIdentity.GetCurrent())
                return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }

        private static CpuArchitecture DetectArchitecture()
        {
            try
            {
                ushort process, native;
                if (NativeMethods.IsWow64Process2(Process.GetCurrentProcess().Handle, out process, out native))
                {
                    switch (native)
                    {
                        case 0x8664: return CpuArchitecture.X64;
                        case 0xAA64: return CpuArchitecture.Arm64;
                        case 0x014C: return CpuArchitecture.X86;
                    }
                }
            }
            catch (EntryPointNotFoundException) { }
            return Environment.Is64BitOperatingSystem ? CpuArchitecture.X64 : CpuArchitecture.X86;
        }
    }
}
