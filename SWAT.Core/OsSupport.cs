using System;
using System.Collections.Generic;

namespace SWAT.Core
{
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

        public bool IsWindows11 { get { return Build >= 22000; } }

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
            if (!os.IsWindows11)
            {
                a.Level = SupportLevel.Unsupported;
                a.Headline = "This version of Windows is not supported. S.W.A.T. is built for Windows 11.";
                return a;
            }

            a.Level = SupportLevel.Supported;
            a.Headline = "Supported: Windows 11 build " + os.BuildString;

            if (os.Build < SupportedMinBuild)
            {
                a.Level = SupportLevel.Untested;
                a.Headline = "Untested Windows build " + os.BuildString + ". Supported builds are 25H2 (26200) and later in the 26xxx line.";
                a.Notes.Add("Features may work, but this build is not part of the supported test matrix.");
            }
            else if (os.Build >= SupportedMaxBuildExclusive)
            {
                a.Level = SupportLevel.Untested;
                a.Headline = "Newer than tested: Windows build " + os.BuildString + ".";
                a.Notes.Add("This build is newer than the tested range; every feature still checks the build before it is offered.");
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
