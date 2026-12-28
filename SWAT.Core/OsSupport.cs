using System;
using System.Collections.Generic;

namespace SWAT.Core
{
    /// <summary>The oldest build SWAT supports on each Windows generation.</summary>
    public static class WindowsBuild
    {
        /// <summary>Windows 10 version 22H2, the final Windows 10 release.</summary>
        public const int Windows10 = 19045;
        public const int Windows11 = 22000;
    }

    public sealed class OsInfo
    {
        public string ProductName { get; set; }
        public string EditionId { get; set; }
        public string DisplayVersion { get; set; }
        public int Build { get; set; }
        public int Ubr { get; set; }
        public CpuArchitecture Architecture { get; set; }
        public bool IsElevated { get; set; }
        public string Cpu { get; set; }
        public long TotalRamBytes { get; set; }
        public List<string> Gpus { get; } = new List<string>();
        public TimeSpan Uptime { get; set; }

        public bool IsWindows11 { get { return Build >= WindowsBuild.Windows11; } }

        public EditionClass Edition
        {
            get
            {
                var e = EditionId ?? "";
                if (e.StartsWith("Core", StringComparison.OrdinalIgnoreCase)) return EditionClass.Home;
                if (e.StartsWith("Professional", StringComparison.OrdinalIgnoreCase)) return EditionClass.Pro;
                return EditionClass.Other;
            }
        }

        public string BuildString { get { return Build + "." + Ubr; } }
    }

    public interface IOsInfoProvider
    {
        OsInfo GetOsInfo();
    }

    /// <summary>Asks Explorer/Windows to re-read settings. Best effort; never restarts anything.</summary>
    public interface IShellNotifier
    {
        void NotifySettingsChanged();
    }

    public sealed class NullShellNotifier : IShellNotifier
    {
        public int Calls;
        public void NotifySettingsChanged() { Calls++; }
    }

    /// <summary>Reads file version and signature metadata. Must never execute the file.</summary>
    public interface IFileInspector
    {
        FileFacts Inspect(string path);
    }

    public sealed class FileFacts
    {
        public bool Exists { get; set; }
        public string Publisher { get; set; }
        /// <summary>Subject of the embedded Authenticode certificate, if any. Trust is NOT validated.</summary>
        public string SignerSubject { get; set; }
    }

    public sealed class SupportAssessment
    {
        public SupportLevel Level { get; set; }
        public string Headline { get; set; }
        public List<string> Notes { get; } = new List<string>();
    }

    public static class SupportEvaluator
    {
        /// <summary>Lowest build of the supported servicing line (Windows 11 25H2 = 26200).</summary>
        public const int SupportedMinBuild = 26200;
        /// <summary>Exclusive upper bound of the tested line. Newer builds are reported as untested.</summary>
        public const int SupportedMaxBuildExclusive = 28000;

        public static SupportAssessment AssessOs(OsInfo os)
        {
            var a = new SupportAssessment();
            if (os.Build < WindowsBuild.Windows10)
            {
                a.Level = SupportLevel.Unsupported;
                a.Headline = "This version of Windows is not supported. S.W.A.T. needs Windows 10 version 22H2 or Windows 11.";
                return a;
            }

            a.Level = SupportLevel.Supported;
            a.Headline = "Supported: Windows 11 build " + os.BuildString;

            if (!os.IsWindows11)
            {
                a.Level = SupportLevel.Untested;
                a.Headline = "Windows 10 support is new and not fully tested yet (build " + os.BuildString + ").";
                a.Notes.Add("Settings that only exist in Windows 11 are hidden.");
            }
            else if (os.Build < SupportedMinBuild)
            {
                a.Level = SupportLevel.Untested;
                a.Headline = "S.W.A.T. hasn't been tested on this Windows 11 version yet (build " + os.BuildString + ").";
                a.Notes.Add("Features may work, but this build is not part of the supported test matrix.");
            }
            else if (os.Build >= SupportedMaxBuildExclusive)
            {
                a.Level = SupportLevel.Untested;
                a.Headline = "S.W.A.T. hasn't been tested on this newer Windows version yet (build " + os.BuildString + ").";
                a.Notes.Add("Every feature still checks the build before it is offered.");
            }

            if (os.Edition == EditionClass.Other)
            {
                if (a.Level == SupportLevel.Supported) a.Level = SupportLevel.Untested;
                a.Notes.Add("Edition '" + (os.EditionId ?? "unknown") + "' is outside Home/Pro. Some features may be unavailable or managed by policy.");
            }

            if (os.Architecture == CpuArchitecture.Arm64)
            {
                if (a.Level == SupportLevel.Supported) a.Level = SupportLevel.Untested;
                a.Notes.Add("ARM64 is detected but untested; native operations may be marked unsupported.");
            }
            else if (os.Architecture != CpuArchitecture.X64)
            {
                a.Level = SupportLevel.Unsupported;
                a.Notes.Add("Only x64 is supported in this release.");
            }

            return a;
        }

        /// <summary>Per-feature build/edition gate. Returns null when the feature may be offered.</summary>
        public static DetectResult CheckFeature(FeatureMetadata m, OsInfo os)
        {
            if (os.Build < m.MinBuild || (m.MaxBuild > 0 && os.Build > m.MaxBuild))
            {
                return new DetectResult
                {
                    Availability = Availability.UnsupportedBuild,
                    Reason = "Not available on Windows build " + os.Build + "."
                };
            }
            if ((m.SupportedEditions & os.Edition) == 0)
            {
                return new DetectResult
                {
                    Availability = Availability.UnsupportedEdition,
                    Reason = "Not available on this edition of Windows (" + (os.EditionId ?? "unknown") + ")."
                };
            }
            return null;
        }
    }
}
