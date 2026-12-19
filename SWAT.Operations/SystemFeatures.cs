using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SWAT.Core;

namespace SWAT.Operations
{
    /// <summary>SYS.INFO - read-only Windows and hardware summary.</summary>
    public sealed class SystemInfoFeature : FeatureBase
    {
        public const string FeatureId = "SYS.INFO";

        public SystemInfoFeature(FeatureServices s)
            : base(new FeatureMetadata
            {
                Id = FeatureId,
                Category = FeatureCategory.Maintenance,
                Name = "Windows and hardware summary",
                Description = "Windows edition and build, processor, memory, graphics, uptime and whether SWAT is running as administrator.",
                HelpText = "Read-only. Items Windows does not report are shown as unavailable.",
                Kind = FeatureKind.Inspect,
                Risk = RiskTier.Safe,
                MinBuild = 0,
                SupportedEditions = EditionClass.All,
                Reversibility = Reversibility.Full,
                SearchTerms = new[] { "windows", "version", "build", "cpu", "ram", "memory", "gpu", "uptime", "system", "about pc" }
            }, s)
        { }

        public override Task<DetectResult> DetectAsync(CancellationToken ct)
        {
            var os = Services.Os.GetOsInfo();
            var support = SupportEvaluator.AssessOs(os);
            var r = new DetectResult { Availability = Availability.Available };

            r.Details.Add(new DetailItem("Windows", Or(os.ProductName)));
            r.Details.Add(new DetailItem("Edition", Or(os.EditionId)));
            r.Details.Add(new DetailItem("Version", Or(os.DisplayVersion)));
            r.Details.Add(new DetailItem("Build", os.Build > 0 ? os.BuildString : "Not available"));
            r.Details.Add(new DetailItem("Architecture", os.Architecture == CpuArchitecture.Unknown ? "Not available" : os.Architecture.ToString()));
            r.Details.Add(new DetailItem("Processor", Or(os.Cpu)));
            r.Details.Add(new DetailItem("Installed memory", os.TotalRamBytes > 0 ? SizeFormat.Bytes(os.TotalRamBytes) : "Not available"));
            r.Details.Add(new DetailItem("Graphics", os.Gpus.Count > 0 ? string.Join("; ", os.Gpus) : "Not available"));
            r.Details.Add(new DetailItem("Time since boot", FormatUptime(os.Uptime)));
            r.Details.Add(new DetailItem("Running as administrator", os.IsElevated ? "Yes" : "No"));
            r.Details.Add(new DetailItem("SWAT support status", support.Level + ". " + support.Headline));
            foreach (var n in support.Notes) r.Details.Add(new DetailItem("Note", n));

            r.CurrentState = Or(os.ProductName) + " " + Or(os.DisplayVersion) + " (build " + os.BuildString + ")";
            return Task.FromResult(r);
        }

        internal static string Or(string s) { return string.IsNullOrWhiteSpace(s) ? "Not available" : s; }

        internal static string FormatUptime(TimeSpan t)
        {
            if (t.TotalMinutes < 1) return "Less than a minute";
            return string.Format(CultureInfo.CurrentCulture, "{0} days, {1} hours, {2} minutes", t.Days, t.Hours, t.Minutes);
        }
    }

    /// <summary>One drive's facts, kept separate from DriveInfo so formatting is testable.</summary>
    public sealed class DriveFacts
    {
        public string Name { get; set; }
        public string Label { get; set; }
        public string DriveType { get; set; }
        public string FileSystem { get; set; }
        public bool IsReady { get; set; }
        public long TotalBytes { get; set; }
        public long FreeBytes { get; set; }
        public bool Scanned { get; set; }
    }

    /// <summary>SYS.DRIVES - read-only drive usage. No health is inferred from free space.</summary>
    public sealed class DriveUsageFeature : FeatureBase
    {
        public const string FeatureId = "SYS.DRIVES";
        private readonly Func<IEnumerable<DriveFacts>> _drives;

        public DriveUsageFeature(FeatureServices s, Func<IEnumerable<DriveFacts>> drives = null)
            : base(new FeatureMetadata
            {
                Id = FeatureId,
                Category = FeatureCategory.Maintenance,
                Name = "Drive usage",
                Description = "Total and free space, file system and type for each drive.",
                HelpText = "Read-only. Network drives are listed but not scanned. SWAT does not judge drive health from free space.",
                Kind = FeatureKind.Inspect,
                Risk = RiskTier.Safe,
                MinBuild = 0,
                SupportedEditions = EditionClass.All,
                Reversibility = Reversibility.Full,
                SearchTerms = new[] { "disk", "drive", "storage", "space", "free", "volume", "ssd", "hdd" }
            }, s)
        {
            _drives = drives ?? ReadDrives;
        }

        private static IEnumerable<DriveFacts> ReadDrives()
        {
            foreach (var d in DriveInfo.GetDrives())
            {
                var f = new DriveFacts { Name = d.Name, DriveType = d.DriveType.ToString() };
                // Never touch network shares: they can block for a long time.
                if (d.DriveType == DriveType.Network || d.DriveType == DriveType.Unknown)
                {
                    yield return f;
                    continue;
                }
                f.Scanned = true;
                try
                {
                    f.IsReady = d.IsReady;
                    if (f.IsReady)
                    {
                        f.Label = d.VolumeLabel;
                        f.FileSystem = d.DriveFormat;
                        f.TotalBytes = d.TotalSize;
                        f.FreeBytes = d.AvailableFreeSpace;
                    }
                }
                catch (IOException) { f.IsReady = false; }
                catch (UnauthorizedAccessException) { f.IsReady = false; }
                yield return f;
            }
        }

        public override Task<DetectResult> DetectAsync(CancellationToken ct)
        {
            var r = new DetectResult { Availability = Availability.Available };
            int count = 0;
            long total = 0, free = 0;
            foreach (var d in _drives())
            {
                ct.ThrowIfCancellationRequested();
                count++;
                r.Details.Add(new DetailItem(Title(d), Describe(d)));
                if (d.Scanned && d.IsReady && d.DriveType == "Fixed")
                {
                    total += d.TotalBytes;
                    free += d.FreeBytes;
                }
            }
            r.ItemCount = count;
            r.CurrentState = count + " drive(s). Fixed drives: " + SizeFormat.Bytes(free) + " free of " + SizeFormat.Bytes(total);
            return Task.FromResult(r);
        }

        internal static string Title(DriveFacts d)
        {
            return string.IsNullOrWhiteSpace(d.Label) ? d.Name : d.Name + " (" + d.Label + ")";
        }

        internal static string Describe(DriveFacts d)
        {
            if (!d.Scanned) return d.DriveType + " drive (not scanned)";
            if (!d.IsReady) return d.DriveType + " drive, not ready";
            return SizeFormat.Bytes(d.FreeBytes) + " free of " + SizeFormat.Bytes(d.TotalBytes)
                + "  |  " + d.FileSystem + "  |  " + d.DriveType;
        }
    }
}
