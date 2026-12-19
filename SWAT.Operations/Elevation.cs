using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Runtime.Serialization;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using SWAT.Core;

namespace SWAT.Operations
{
    /// <summary>Reports on the calling thread immediately (Progress&lt;T&gt; posts asynchronously).</summary>
    public sealed class SyncProgress<T> : IProgress<T>
    {
        private readonly Action<T> _a;
        public SyncProgress(Action<T> a) { _a = a; }
        public void Report(T value) { _a(value); }
    }

    /// <summary>Sends each journal save to the parent process, which stores it in its own history.</summary>
    internal sealed class PipeJournal : IJournal
    {
        private readonly Action<PipeMessage> _send;
        public PipeJournal(Action<PipeMessage> send) { _send = send; }

        public void Save(BatchManifest batch)
        {
            _send(new PipeMessage { Type = PipeMessage.Batch, Json = JsonFile.SerializeCompact(batch) });
        }

        public void Prune() { }
    }

    public static class ElevationRules
    {
        public static readonly Regex PipeName = new Regex(@"^SWAT-[0-9a-f]{32}$", RegexOptions.Compiled);
        public static readonly Regex FeatureId = new Regex(@"^[A-Z0-9_]+\.[A-Z0-9_]+$", RegexOptions.Compiled);
        public const string RestorePointId = "SYS.RESTORE_CREATE";
        public const string WorkerFlag = "--worker";
        public const string RestoreFlag = "--restore-point";
        public const string ContinueFlag = "--continue-without-restore-point";
        public const string ChoicesFlag = "--choices";
        public const string PayloadFlag = "--payload";
        public const int MaxPayloadArg = 20000;

        [DataContract]
        private sealed class PayloadBox
        {
            [DataMember(Order = 1)] public string FeatureId { get; set; }
            [DataMember(Order = 2)] public string Data { get; set; }
        }

        public static string EncodePayload(string featureId, string data)
        {
            return Convert.ToBase64String(Encoding.UTF8.GetBytes(JsonFile.SerializeCompact(new PayloadBox { FeatureId = featureId, Data = data })));
        }

        /// <summary>Returns false for anything oversized, malformed or addressed to an invalid feature id.</summary>
        public static bool TryDecodePayload(string arg, out string featureId, out string data)
        {
            featureId = data = null;
            try
            {
                if (string.IsNullOrEmpty(arg) || arg.Length > MaxPayloadArg) return false;
                var box = JsonFile.Deserialize<PayloadBox>(Encoding.UTF8.GetString(Convert.FromBase64String(arg)));
                if (box == null || box.FeatureId == null || !FeatureId.IsMatch(box.FeatureId)) return false;
                featureId = box.FeatureId; data = box.Data;
                return true;
            }
            catch { return false; }
        }
        public const int MaxChoicesArg = 24000;

        public static string EncodeChoices(IEnumerable<ChoiceSet> sets)
        {
            return Convert.ToBase64String(Encoding.UTF8.GetBytes(JsonFile.SerializeCompact(sets.ToList())));
        }

        /// <summary>Returns null when the argument is malformed, oversized or contains unexpected text.</summary>
        public static List<ChoiceSet> DecodeChoices(string arg)
        {
            try
            {
                if (string.IsNullOrEmpty(arg) || arg.Length > MaxChoicesArg) return null;
                var list = JsonFile.Deserialize<List<ChoiceSet>>(Encoding.UTF8.GetString(Convert.FromBase64String(arg)));
                if (list == null) return null;
                foreach (var s in list)
                {
                    if (s == null || s.FeatureId == null || !FeatureId.IsMatch(s.FeatureId) || s.Ids == null || s.Ids.Count > 500) return null;
                    if (s.Ids.Any(i => i == null || i.Length > 300 || i.Any(char.IsControl))) return null;
                }
                return list;
            }
            catch { return null; }
        }
    }

    /// <summary>
    /// Runs inside the short-lived elevated process. It accepts only a validated pipe name, a list of
    /// registered feature ids that need administrator rights, and two fixed flags. It never accepts a command.
    /// </summary>
    public static class ElevatedWorker
    {
        public static bool IsWorkerInvocation(string[] args)
        {
            return args != null && args.Length >= 3 && args[0] == ElevationRules.WorkerFlag;
        }

        /// <summary>Entry from Main. Returns the process exit code.</summary>
        public static int Run(string[] args, FeatureRegistry features, IOsInfoProvider os, IRegistry registry, ILogger log)
        {
            if (!IsWorkerInvocation(args) || !ElevationRules.PipeName.IsMatch(args[1])) return 64;
            var ids = args[2].Split(',').Where(s => s.Length > 0).ToList();
            bool restore = args.Contains(ElevationRules.RestoreFlag);
            bool cont = args.Contains(ElevationRules.ContinueFlag);
            List<ChoiceSet> choices = null;
            int ci = Array.IndexOf(args, ElevationRules.ChoicesFlag);
            if (ci >= 0)
            {
                choices = ci + 1 < args.Length ? ElevationRules.DecodeChoices(args[ci + 1]) : null;
                if (choices == null) { log.Error("Worker refused malformed choices."); return 66; }
            }
            string payloadId = null, payload = null;
            int pi = Array.IndexOf(args, ElevationRules.PayloadFlag);
            if (pi >= 0 && (pi + 1 >= args.Length || !ElevationRules.TryDecodePayload(args[pi + 1], out payloadId, out payload)))
            { log.Error("Worker refused a malformed payload."); return 67; }

            using (var pipe = new NamedPipeClientStream(".", args[1], PipeDirection.InOut, PipeOptions.Asynchronous))
            {
                try { pipe.Connect(15000); }
                catch (TimeoutException) { log.Error("Worker could not reach the parent process."); return 65; }
                return RunCore(pipe, ids, restore, cont, features, os, registry, log, choices, payloadId, payload);
            }
        }

        /// <summary>Testable core: talks to the parent over any duplex stream.</summary>
        public static int RunCore(Stream stream, IList<string> ids, bool restorePoint, bool continueWithout,
            FeatureRegistry features, IOsInfoProvider os, IRegistry registry, ILogger log, IList<ChoiceSet> choices = null,
            string payloadId = null, string payload = null)
        {
            var writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true };
            var reader = new StreamReader(stream, Encoding.UTF8);
            var sendLock = new object();
            Action<PipeMessage> send = m => { lock (sendLock) { writer.WriteLine(JsonFile.SerializeCompact(m)); } };

            try
            {
                if (!os.GetOsInfo().IsElevated)
                {
                    send(new PipeMessage { Type = PipeMessage.Error, Message = "The helper is not running with administrator rights." });
                    return 2;
                }

                var selected = new List<IFeature>();
                foreach (var id in ids)
                {
                    var f = ElevationRules.FeatureId.IsMatch(id) ? features.Get(id) : null;
                    // Least privilege: the elevated process only runs features that declare they need it.
                    if (f == null || !f.Metadata.NeedsAdmin)
                    {
                        send(new PipeMessage { Type = PipeMessage.Error, Message = "Refused: " + id + " is not an administrator action." });
                        return 3;
                    }
                    selected.Add(f);
                }

                // Picked items are only hints: each choice feature re-checks them itself before changing anything.
                foreach (var set in choices ?? new List<ChoiceSet>())
                {
                    var cf = selected.FirstOrDefault(f => f.Metadata.Id == set.FeatureId) as IChoiceFeature;
                    if (cf != null) cf.SetSelectedChoices(set.Ids);
                }
                if (payloadId != null)
                {
                    var pf = selected.FirstOrDefault(f => f.Metadata.Id == payloadId) as IPayloadFeature;
                    if (pf == null)
                    {
                        send(new PipeMessage { Type = PipeMessage.Error, Message = "Refused: the data isn't for an action in this batch." });
                        return 3;
                    }
                    pf.SetPayload(payload);
                }

                var cts = new CancellationTokenSource();
                var listener = Task.Run(() =>
                {
                    try
                    {
                        string line;
                        while ((line = reader.ReadLine()) != null)
                        {
                            var m = JsonFile.Deserialize<PipeMessage>(line);
                            if (m != null && m.Type == PipeMessage.Cancel) cts.Cancel();
                        }
                    }
                    catch { /* pipe closed */ }
                });

                var engine = new OperationEngine(new PipeJournal(send), os, registry, log);
                var options = restorePoint
                    ? new RunOptions { RestorePointFeature = features.Get(ElevationRules.RestorePointId), ContinueWithoutRestorePoint = continueWithout }
                    : null;
                engine.RunAsync(selected, new SyncProgress<OperationProgress>(p => send(new PipeMessage
                {
                    Type = PipeMessage.Progress, FeatureId = p.FeatureId, FeatureName = p.FeatureName,
                    Step = p.Step, Message = p.Message, Index = p.Index, Total = p.Total
                })), cts.Token, options).GetAwaiter().GetResult();

                send(new PipeMessage { Type = PipeMessage.Done });
                return 0;
            }
            catch (Exception ex)
            {
                log.Error("Elevated worker failed", ex);
                try { send(new PipeMessage { Type = PipeMessage.Error, Message = OperationEngine.FriendlyError(ex) }); } catch { }
                return 1;
            }
        }
    }

    public sealed class ElevatedRunResult
    {
        /// <summary>The user declined (or Windows blocked) the administrator prompt. Nothing ran.</summary>
        public bool Declined { get; set; }
        public bool Completed { get; set; }
        public string Error { get; set; }
        public List<OperationRecord> Operations { get; } = new List<OperationRecord>();
    }

    /// <summary>
    /// Starts the elevated worker for one approved batch (one UAC prompt) and relays progress.
    /// Journals sent by the worker are stored in this (non-elevated) process's history.
    /// </summary>
    public sealed class ElevatedRunner
    {
        private readonly IJournal _journal;
        private readonly ILogger _log;
        private readonly Func<string> _exePath;

        public ElevatedRunner(IJournal journal, ILogger log, Func<string> exePath = null)
        {
            _journal = journal;
            _log = log ?? NullLogger.Instance;
            _exePath = exePath ?? (() => Process.GetCurrentProcess().MainModule.FileName);
        }

        public async Task<ElevatedRunResult> RunAsync(IList<IFeature> features, RunOptions options,
            IProgress<OperationProgress> progress, CancellationToken ct)
        {
            var result = new ElevatedRunResult();
            var ids = features.Select(f => f.Metadata.Id).ToList();
            if (ids.Any(i => !ElevationRules.FeatureId.IsMatch(i))) throw new ArgumentException("Invalid feature id.");

            var pipeName = "SWAT-" + Guid.NewGuid().ToString("N");
            var security = new PipeSecurity();
            security.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User, PipeAccessRights.ReadWrite, AccessControlType.Allow));
            security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
                PipeAccessRights.ReadWrite, AccessControlType.Allow));

            using (var server = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous, 0, 0, security))
            {
                var args = new StringBuilder();
                args.Append(ElevationRules.WorkerFlag).Append(' ').Append(pipeName).Append(' ').Append(string.Join(",", ids));
                if (options != null && options.RestorePointFeature != null) args.Append(' ').Append(ElevationRules.RestoreFlag);
                if (options != null && options.ContinueWithoutRestorePoint) args.Append(' ').Append(ElevationRules.ContinueFlag);
                if (options != null && options.Choices.Count > 0)
                {
                    var encoded = ElevationRules.EncodeChoices(options.Choices);
                    if (encoded.Length > ElevationRules.MaxChoicesArg) throw new InvalidOperationException("Too many items selected at once.");
                    args.Append(' ').Append(ElevationRules.ChoicesFlag).Append(' ').Append(encoded);
                }
                if (options != null && options.Payload != null && options.PayloadFeatureId != null)
                {
                    var p = ElevationRules.EncodePayload(options.PayloadFeatureId, options.Payload);
                    if (p.Length > ElevationRules.MaxPayloadArg) throw new InvalidOperationException("Too much data to pass to the administrator helper.");
                    args.Append(' ').Append(ElevationRules.PayloadFlag).Append(' ').Append(p);
                }

                try
                {
                    Process.Start(new ProcessStartInfo(_exePath(), args.ToString())
                    {
                        UseShellExecute = true,
                        Verb = "runas",
                        WindowStyle = ProcessWindowStyle.Hidden
                    });
                }
                catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
                {
                    result.Declined = true;
                    _log.Info("Administrator prompt was declined.");
                    return result;
                }

                var connect = server.WaitForConnectionAsync(ct);
                var finished = await Task.WhenAny(connect, Task.Delay(TimeSpan.FromSeconds(120), ct)).ConfigureAwait(false);
                if (finished != connect || !server.IsConnected)
                {
                    result.Error = "The administrator helper did not start. Nothing was changed.";
                    return result;
                }

                var reader = new StreamReader(server, Encoding.UTF8);
                var writer = new StreamWriter(server, new UTF8Encoding(false)) { AutoFlush = true };
                bool cancelSent = false;
                BatchManifest last = null;

                while (true)
                {
                    var readTask = reader.ReadLineAsync();
                    while (!readTask.IsCompleted)
                    {
                        await Task.WhenAny(readTask, Task.Delay(200)).ConfigureAwait(false);
                        if (ct.IsCancellationRequested && !cancelSent)
                        {
                            cancelSent = true;
                            try { writer.WriteLine(JsonFile.SerializeCompact(new PipeMessage { Type = PipeMessage.Cancel })); } catch { }
                        }
                    }

                    string line;
                    try { line = readTask.Result; } catch { line = null; }
                    if (line == null) break; // worker ended

                    PipeMessage m;
                    try { m = JsonFile.Deserialize<PipeMessage>(line); }
                    catch { continue; }
                    if (m == null) continue;

                    switch (m.Type)
                    {
                        case PipeMessage.Progress:
                            if (progress != null)
                                progress.Report(new OperationProgress
                                {
                                    FeatureId = m.FeatureId, FeatureName = m.FeatureName, Step = m.Step,
                                    Message = m.Message, Index = m.Index, Total = m.Total
                                });
                            break;
                        case PipeMessage.Batch:
                            try
                            {
                                last = JsonFile.Deserialize<BatchManifest>(m.Json);
                                _journal.Save(last);
                            }
                            catch (Exception ex) { _log.Error("Could not store the helper's journal", ex); }
                            break;
                        case PipeMessage.Error:
                            result.Error = m.Message;
                            break;
                        case PipeMessage.Done:
                            result.Completed = true;
                            break;
                    }
                }

                if (last != null) result.Operations.AddRange(last.Operations);
                if (!result.Completed && result.Error == null)
                    result.Error = "The administrator helper ended unexpectedly. Check History for what finished.";
                return result;
            }
        }
    }
}

