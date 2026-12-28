using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SWAT.Core;

namespace SWAT.Operations
{
    /// <summary>SYS.RESTORE_CREATE - asks Windows for a restore point and only reports success if one appears.</summary>
    public sealed class RestorePointCreateFeature : FeatureBase
    {
        public const string FeatureId = "SYS.RESTORE_CREATE";
        private int _beforeMax;
        private int _newSequence = -1;

        public RestorePointCreateFeature(FeatureServices s)
            : base(new FeatureMetadata
            {
                Id = FeatureId, Category = FeatureCategory.Maintenance, Kind = FeatureKind.Change,
                Name = "Create a restore point",
                Description = "Ask Windows to save a System Restore point you can return to if something goes wrong.",
                HelpText = "Needs System Restore turned on for your system drive and administrator rights. Windows normally allows one automatic "
                         + "restore point every 24 hours and may skip the request. SWAT checks that a new restore point really exists before saying it worked. "
                         + "A restore point protects system files and settings, not documents, and is not a per-setting undo.",
                Risk = RiskTier.Moderate, Scope = ChangeScope.Machine, NeedsAdmin = true,
                Reversibility = Reversibility.Manual, SkipRestorePoint = true,
                SearchTerms = new[] { "restore point", "system restore", "backup", "recovery", "snapshot" }
            }, s)
        { }

        public override Task<DetectResult> DetectAsync(CancellationToken ct)
        {
            var gate = GateOs();
            if (gate != null) return Task.FromResult(gate);
            var r = new DetectResult { SettingsUri = "ms-settings:recovery", SettingsButtonText = "Open Windows recovery settings" };
            if (Services.RestorePoints == null)
            {
                r.Availability = Availability.Unavailable;
                r.Reason = "System Restore is not available.";
                return Task.FromResult(r);
            }
            if (Services.RestorePoints.DisabledByPolicy() == true)
            {
                r.Availability = Availability.ManagedByPolicy;
                r.Reason = "System Restore is turned off by policy on this PC.";
                return Task.FromResult(r);
            }
            r.Availability = Availability.Available;
            r.CurrentState = "Not created this session";
            r.ProposedState = "Create a restore point";
            return Task.FromResult(r);
        }

        public override Task<PreviewResult> PreviewAsync(CancellationToken ct)
        {
            var p = new PreviewResult { Summary = "Create a System Restore point" };
            p.Lines.Add("Needs administrator rights. Windows will ask for your permission.");
            p.Lines.Add("Windows may skip it if System Restore is off or a restore point was made in the last 24 hours. SWAT will tell you if that happens.");
            return Task.FromResult(p);
        }

        public override Task<ApplyResult> ApplyAsync(IProgress<string> progress, CancellationToken ct)
        {
            var svc = Services.RestorePoints;
            _beforeMax = svc.List().Select(x => x.Sequence).DefaultIfEmpty(0).Max();
            if (progress != null) progress.Report("Asking Windows to create a restore point...");
            var code = svc.Create("S.W.A.T. restore point " + DateTime.Now.ToString("yyyy-MM-dd HH:mm"));

            var created = svc.List().Where(x => x.Sequence > _beforeMax).OrderByDescending(x => x.Sequence).FirstOrDefault();
            if (code != 0)
                return Task.FromResult(new ApplyResult
                {
                    Status = OperationStatus.Failed,
                    Message = "Windows refused to create a restore point (code " + code + "). System Restore may be turned off."
                });
            if (created == null)
            {
                // Windows makes at most one a day. If there's one from the last 24 hours, that one covers this run.
                var recent = svc.List().Where(x => x.CreatedLocal > DateTime.Now.AddHours(-24)).OrderByDescending(x => x.Sequence).FirstOrDefault();
                if (recent != null)
                {
                    _newSequence = recent.Sequence;
                    return Task.FromResult(new ApplyResult
                    {
                        Status = OperationStatus.Success,
                        Label = "Already have one",
                        Message = "Windows allows one restore point a day and already made one at " + recent.CreatedLocal.ToString("g") + ", so no new one was needed. You can return to that one."
                    });
                }
                return Task.FromResult(new ApplyResult
                {
                    Status = OperationStatus.Failed,
                    Message = "Windows accepted the request but no new restore point exists. System Restore is probably off, or Windows limits it to one every 24 hours."
                });
            }

            _newSequence = created.Sequence;
            return Task.FromResult(new ApplyResult { Status = OperationStatus.Success, Message = "Restore point created (number " + created.Sequence + ")." });
        }

        public override Task<VerifyResult> VerifyAsync(CancellationToken ct)
        {
            var exists = _newSequence >= 0 && Services.RestorePoints.List().Any(x => x.Sequence == _newSequence);
            return Task.FromResult(exists
                ? VerifyResult.Ok("Windows lists restore point " + _newSequence + ".")
                : VerifyResult.Fail("The restore point is not in Windows' list."));
        }
    }

    /// <summary>SYS.RESTORE_STATUS - read-only System Restore information.</summary>
    public sealed class RestoreStatusFeature : FeatureBase
    {
        public const string FeatureId = "SYS.RESTORE_STATUS";

        public RestoreStatusFeature(FeatureServices s)
            : base(new FeatureMetadata
            {
                Id = FeatureId, Category = FeatureCategory.Maintenance, Kind = FeatureKind.Inspect,
                Name = "System Restore status",
                Description = "Show whether System Restore is allowed and what restore points exist.",
                HelpText = "Read-only. Windows only lists restore points to administrators, so a standard session can see policy status but not the list. "
                         + "SWAT never turns System Restore on for you.",
                Risk = RiskTier.Safe, MinBuild = 0, SupportedEditions = EditionClass.All, Reversibility = Reversibility.Full,
                SearchTerms = new[] { "restore", "system restore", "recovery", "protection" }
            }, s)
        { }

        public override Task<DetectResult> DetectAsync(CancellationToken ct)
        {
            var r = new DetectResult { Availability = Availability.Available, SettingsUri = "ms-settings:recovery", SettingsButtonText = "Open Windows recovery settings" };
            var svc = Services.RestorePoints;
            var policy = svc == null ? null : svc.DisabledByPolicy();
            r.Details.Add(new DetailItem("Turned off by policy", policy == null ? "Unknown" : policy.Value ? "Yes" : "No"));
            try
            {
                var list = svc.List();
                r.Details.Add(new DetailItem("Restore points found", list.Count.ToString()));
                var latest = list.OrderByDescending(x => x.Sequence).FirstOrDefault();
                if (latest != null) r.Details.Add(new DetailItem("Most recent", latest.CreatedLocal.ToString("g") + " - " + latest.Description));
                r.CurrentState = list.Count == 0
                    ? "No restore points found (System Restore may be off)"
                    : list.Count + " restore point(s); protection appears to be on";
            }
            catch (UnauthorizedAccessException)
            {
                r.CurrentState = "Restore points can only be listed by an administrator";
                r.Details.Add(new DetailItem("Restore points found", "Not readable without administrator rights"));
            }
            catch (Exception ex)
            {
                r.CurrentState = "Windows did not report restore point information";
                r.Details.Add(new DetailItem("Detail", ex.GetType().Name));
            }
            return Task.FromResult(r);
        }
    }

    /// <summary>SYS.HEALTH - storage health as reported by Windows. Never guesses.</summary>
    public sealed class DriveHealthFeature : FeatureBase
    {
        public const string FeatureId = "SYS.HEALTH";

        public DriveHealthFeature(FeatureServices s)
            : base(new FeatureMetadata
            {
                Id = FeatureId, Category = FeatureCategory.Maintenance, Kind = FeatureKind.Inspect,
                Name = "Drive health",
                Description = "Health and operational status of your physical drives as reported by Windows.",
                HelpText = "Read-only. Uses Windows Storage Management. Some drives, USB bridges and virtual disks do not report health; they show 'Unknown'. "
                         + "SWAT never infers health from free space.",
                Risk = RiskTier.Safe, MinBuild = 0, SupportedEditions = EditionClass.All, Reversibility = Reversibility.Full,
                DetectIsExpensive = true,
                SearchTerms = new[] { "disk", "drive", "health", "smart", "ssd", "hdd", "failing" }
            }, s)
        { }

        public override Task<DetectResult> DetectAsync(CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var r = new DetectResult { Availability = Availability.Available };
                try
                {
                    var disks = Services.Disks.Read();
                    foreach (var d in disks)
                        r.Details.Add(new DetailItem(d.Name, d.MediaType + "  |  Health: " + d.Health + "  |  Status: " + d.Operational));
                    r.ItemCount = disks.Count;
                    var bad = disks.Count(d => d.Health == "Warning" || d.Health == "Unhealthy");
                    r.CurrentState = bad > 0 ? bad + " drive(s) report a problem. Back up important files." : disks.Count + " drive(s) reported by Windows";
                }
                catch (NotSupportedException ex)
                {
                    r.Availability = Availability.Unavailable;
                    r.Reason = "Not supported: " + ex.Message;
                    r.CurrentState = "Not supported";
                }
                return r;
            }, ct);
        }
    }
}
