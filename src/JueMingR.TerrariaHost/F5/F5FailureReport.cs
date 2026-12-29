using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Text;
using System.Threading;
using Terraria;
using FaultKey = System.ValueTuple<string, string, System.Type, string, System.Type, System.Reflection.MethodBase, int>;

namespace JueMingR.TerrariaHost.F5
{
    // One instance per host. Call on the game thread only when an exception
    // actually occurred. Labels and context are code-owned tags, flags and
    // counters, never user content, paths, exception messages or credentials.
    internal sealed class F5FailureReport
    {
        private const int SignatureLimit = 64;
        private readonly FaultReportFiles files;
        private readonly Dictionary<FaultKey, DateTime> admitted = new Dictionary<FaultKey, DateTime>();
        private readonly Queue<(FaultKey key, DateTime expires)> recent = new Queue<(FaultKey, DateTime)>();
        private readonly Queue<(FaultKey key, string alias, string text)> pending =
            new Queue<(FaultKey, string, string)>();
        private bool draining, shellRecorded, creationRecorded;
        private string notice;
        private bool noticeAttempted;

        internal F5FailureReport(string gameDirectory)
        { files = new FaultReportFiles(gameDirectory); }

        // Called from Main.Update even if the feature runtime has stopped.
        // Wait for an actual write result and a visible UI. A broken local
        // chat sink must not create another fault or a per-tick retry loop.
        internal void ShowNotice()
        {
            if (noticeAttempted) return;
            string message = Volatile.Read(ref notice);
            if (message == null) return;
            try
            {
                if (Main.gameMenu || Main.hideUI || Main.dedServ) return;
                noticeAttempted = true;
                Main.NewText(message, 255, 180, 90);
            }
            catch (Exception) { noticeAttempted = true; }
        }

        internal void Record(bool creation, string phase, Exception primary, Exception cleanup,
            string state, string outcome = null)
        {
            // A shared runtime shutdown can ask the shell to retire without
            // forwarding its own exception. Do not lose a local return fault.
            if (primary == null && cleanup != null)
            {
                primary = cleanup;
                cleanup = null;
                phase = "cleanup";
                outcome = "cleanup-failed";
            }
            Report(creation ? "companion-creation" : "f5-shell", phase, primary,
                outcome ?? (creation ? "creation-ended" : "stopped"), state, cleanup);
        }

        internal void Report(string owner, string phase, Exception error, string outcome,
            string context = null, Exception cleanup = null)
        {
            if (error == null) return;
            try
            {
                MethodBase origin = null;
                try { origin = error.TargetSite; }
                catch (Exception) { /* A missing target must not suppress the failure itself. */ }
                var key = new FaultKey(Tag(owner), Tag(phase), error.GetType(), Tag(outcome), cleanup?.GetType(),
                    origin, error.HResult);
                DateTime now = DateTime.UtcNow;
                lock (pending)
                {
                    // Reserve before capturing the stack. Changes to volatile
                    // counters or to exception instances do not create work.
                    if (pending.Count >= SignatureLimit) return;
                    if (admitted.TryGetValue(key, out DateTime after))
                    {
                        if (now < after) return;
                    }
                    else
                    {
                        // Bound bursts without permanently silencing later
                        // failures in long sessions. Only evict on pressure.
                        if (recent.Count >= SignatureLimit)
                        {
                            if (now < recent.Peek().expires) return;
                            admitted.Remove(recent.Dequeue().key);
                        }
                        recent.Enqueue((key, now.AddMinutes(1)));
                    }
                    admitted[key] = DateTime.MaxValue;
                }

                string text = Describe(key, now, error, context, cleanup);
                lock (pending)
                {
                    string alias = null;
                    if (owner == "f5-shell" && !shellRecorded) alias = "first-f5-shell.txt";
                    if (owner == "companion-creation" && !creationRecorded) alias = "first-companion-creation.txt";
                    // No I/O under the queue lock. Even a stalled disk can
                    // retain at most one bounded text per admitted signature.
                    if (!draining && !ThreadPool.QueueUserWorkItem(Drain))
                    {
                        admitted[key] = now.AddMinutes(1);
                        return;
                    }
                    draining = true;
                    pending.Enqueue((key, alias, text));
                    if (alias != null)
                    {
                        if (owner == "f5-shell") shellRecorded = true;
                        else creationRecorded = true;
                    }
                }
            }
            catch (Exception) { /* Reporting must never displace the original fault or its cleanup. */ }
        }

        private void Drain(object unused)
        {
            // This worker sees immutable strings and type identities only.
            // Never wait for it on a game callback, including shutdown.
            while (true)
            {
                (FaultKey key, string alias, string text) item;
                lock (pending)
                {
                    if (pending.Count == 0) { draining = false; return; }
                    item = pending.Dequeue();
                }
                bool aliasSaved = item.alias != null && files.TryWrite(item.alias, item.text);
                bool saved = files.TryWrite(null, item.text);
                Interlocked.CompareExchange(ref notice,
                    saved ? "决明本次运行的首条错误记录已保存到游戏目录下的 JueMingRData/diagnostics/faults。" :
                    aliasSaved ? "决明本次运行的首条错误记录已保存到游戏目录下的 JueMingRData/diagnostics/f5。" :
                    "决明本次运行的首条错误记录未能保存。", null);
                // A recorded slot can rotate away in a long session. Permit
                // later real occurrences after cooldown, sooner if I/O failed.
                // No timer, polling or retry of the failed game action.
                lock (pending)
                    if (admitted.ContainsKey(item.key))
                        admitted[item.key] = DateTime.UtcNow.AddMinutes(saved ? 10 : 1);
            }
        }

        private static string Describe(FaultKey key, DateTime now, Exception error, string context, Exception cleanup)
        {
            var text = new StringBuilder();
            var assembly = typeof(F5FailureReport).Assembly;
            string build = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                ?? assembly.GetName().Version.ToString();
            int mode = Main.netMode;
            // Host & Play's local client and a remote client can both be 1.
            string topology = Main.gameMenu ? "menu" : mode == 0 ? "single-player" :
                mode == 1 ? (Netplay.IsHostAndPlay ? "host-and-play" : "multiplayer-client") :
                mode == 2 ? "server" : "unknown";
            text.Append($"utc={now:O}\nbuild={build}\nterraria={Main.versionNumber}\n")
                .Append($"topology={topology}\nnetMode={mode}\nowner={key.Item1}\nphase={key.Item2}\noutcome={key.Item4}\n");
            if (context != null) text.Append("context=").Append(Tag(context, 512)).Append('\n');
            AppendException(text, "first", error);
            if (cleanup != null) AppendException(text, "cleanup", cleanup);
            return text.ToString();
        }

        private static string Tag(string value, int limit = 96)
        {
            if (string.IsNullOrEmpty(value) || value.Length > limit) return "unknown";
            foreach (char c in value)
                if (!(c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z' || c >= '0' && c <= '9' ||
                      "._-;=,<>+`|".IndexOf(c) >= 0)) return "unknown";
            return value;
        }

        // Project metadata only. Exception.ToString(), StackTrace strings,
        // source filenames and Exception.Data can all include private content.
        private static void AppendException(StringBuilder text, string label, Exception error)
        {
            for (int depth = 0; depth < 2 && error != null; depth++, error = error.InnerException)
            {
                text.Append(label).Append(depth == 0 ? "=" : ".inner=")
                    .Append(Tag(error.GetType().FullName, 200)).Append(" hr=").Append(error.HResult.ToString("X8")).Append('\n');
                try
                {
                    var trace = new StackTrace(error, false);
                    for (int i = 0; i < Math.Min(16, trace.FrameCount); i++)
                    {
                        StackFrame frame = trace.GetFrame(i);
                        MethodBase method = frame.GetMethod();
                        if (method == null) continue;
                        text.Append("  at ").Append(Tag(method.DeclaringType?.Name)).Append('.')
                            .Append(Tag(method.Name)).Append(" IL=").Append(frame.GetILOffset()).Append('\n');
                        // A ParamName may be arbitrary user input. Emit only
                        // an actual parameter from the throwing method.
                        if (i == 0 && error is ArgumentException argument)
                            foreach (var parameter in method.GetParameters())
                                if (parameter.Name == argument.ParamName)
                                    text.Append("  parameter=").Append(Tag(parameter.Name)).Append('\n');
                    }
                }
                catch (Exception) { text.Append("  stack unavailable\n"); }
            }
        }
    }
}
