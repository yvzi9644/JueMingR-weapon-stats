using System;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Terraria;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeFaultReportChecks
    {
        private static int notices;
        private static string message;
        private static bool Notice(string __0)
        {
            notices++;
            message = __0;
            return false;
        }

        private static void CheckNotice(object recorder, string expected, Action whileHidden = null)
        {
            bool hide = Main.hideUI, menu = Main.gameMenu;
            var sink = new Harmony("JueMingR.Tests.FaultReport.LocalNotice");
            var method = typeof(Main).GetMethod("NewText", new[] { typeof(string), typeof(byte), typeof(byte), typeof(byte) });
            try
            {
                sink.Patch(method, prefix: new HarmonyMethod(typeof(NativeFaultReportChecks), nameof(Notice)));
                notices = 0;
                Main.gameMenu = true;
                Main.hideUI = false;
                Call(recorder, "ShowNotice");
                Main.gameMenu = false;
                Main.hideUI = true;
                Call(recorder, "ShowNotice");
                Require(notices == 0, "menu and hidden UI must not consume the write result");
                whileHidden?.Invoke();
                Main.hideUI = false;
                Call(recorder, "ShowNotice");
                Call(recorder, "ShowNotice");
                Require(notices == 1 && message == expected, "one accurate local write result, received " + message);
            }
            finally
            {
                Main.hideUI = hide;
                Main.gameMenu = menu;
                sink.Unpatch(method, HarmonyPatchType.All, sink.Id);
            }
        }

        private static ArgumentException Capture(string source)
        {
            try { throw new ArgumentException("private-message", nameof(source), new IOException("private-inner")); }
            catch (ArgumentException error) { return error; }
        }

        private static ArgumentException OtherOrigin()
        {
            try { throw new ArgumentException("private-message", "untrusted-argument"); }
            catch (ArgumentException error) { return error; }
        }

        internal static void Drain(object recorder)
        {
            object gate = Get(recorder, "pending");
            NativeQuickItemChecks.Until(() => { lock (gate) return !(bool)Get(recorder, "draining"); });
        }

        internal static void RequireReport(object context, string owner, string phase, string outcome)
        {
            Drain(Get(Get(context, "Shell"), "FailureReport"));
            string faults = Path.Combine((string)Get(context, "gameDirectory"), "JueMingRData", "diagnostics", "faults");
            Require(Directory.Exists(faults) && Directory.GetFiles(faults, "*.txt").Select(File.ReadAllText).Any(text =>
                text.Contains("owner=" + owner + "\nphase=" + phase + "\noutcome=" + outcome + "\n") && !text.Contains("private-")),
                "business exception reaches the shared report without private data: " + owner + "/" + phase);
        }

        internal static void Run(object context)
        {
            Type type = Get(Get(context, "Shell"), "FailureReport").GetType();
            string root = Path.Combine((string)Get(context, "gameDirectory"), "fault-reports");
            object recorder = Activator.CreateInstance(type, BindingFlags.Instance | BindingFlags.NonPublic,
                null, new object[] { root }, null);
            string reports = Path.Combine(root, "JueMingRData", "diagnostics");
            string faults = Path.Combine(reports, "faults");
            int mode = Main.netMode;
            bool menu = Main.gameMenu, host = Netplay.IsHostAndPlay;
            var cleanup = new IOException("private-cleanup");
            void Report(string phase, Exception error, string outcome, string flags)
            { Call(recorder, "Report", "fixture", phase, error, outcome, flags, cleanup); }
            try
            {
                Report("update", null, "healthy", null);
                Drain(recorder);
                Require(!Directory.Exists(root), "healthy callbacks should never touch the filesystem");
                Main.gameMenu = false;
                Main.netMode = 1;
                Netplay.IsHostAndPlay = true;
                for (int i = 0; i < 100; i++)
                    Report("update", Capture("private"), "paused", "attempt=" + i);
                Drain(recorder);
                string first = File.ReadAllText(Directory.GetFiles(faults).Single());
                CheckNotice(recorder, "决明本次运行的首条错误记录已保存到游戏目录下的 JueMingRData/diagnostics/faults。");
                Require(first.Contains("utc=") && first.Contains("build=") && first.Contains("terraria=") &&
                    first.Contains("topology=host-and-play") && first.Contains("owner=fixture") &&
                    first.Contains("phase=update") && first.Contains("outcome=paused") && first.Contains("context=attempt=0") &&
                    first.Contains("first=System.ArgumentException hr=") && first.Contains("first.inner=System.IO.IOException") &&
                    first.Contains("NativeFaultReportChecks.Capture") && first.Contains("parameter=source") &&
                    first.Contains("cleanup=System.IO.IOException") && !first.Contains("private") && !first.Contains(".cs"),
                    "repeated faults keep first code location, topology and cleanup, without messages or source paths");
                Netplay.IsHostAndPlay = false;
                Report("update", OtherOrigin(), "paused", "bad\ncontext=secret");
                Main.netMode = 0;
                Report("update", Capture("private"), "restored", "enabled=True");
                Drain(recorder);
                string[] evidence = Directory.GetFiles(faults).Select(File.ReadAllText).ToArray();
                Require(evidence.Length == 3 && evidence.Any(x => x.Contains("topology=multiplayer-client") &&
                    x.Contains("OtherOrigin") && !x.Contains("untrusted-argument") && !x.Contains("secret")) &&
                    evidence.Any(x => x.Contains("topology=single-player") && x.Contains("outcome=restored")),
                    "distinct throw sites and outcomes are preserved independently of subsequent game state");

                Call(recorder, "Record", false, "opening", Capture("a"), cleanup, "visible=True", "waiting-for-f5");
                Call(recorder, "Record", false, "drawing", OtherOrigin(), null, "visible=True", "stopped");
                Call(recorder, "Record", true, "naming", Capture("a"), null, "valid=True", null);
                for (int i = 0; i < 90; i++)
                    Report("stage-" + i, OtherOrigin(), "paused", null);
                Drain(recorder);
                string shell = File.ReadAllText(Path.Combine(reports, "f5", "first-f5-shell.txt"));
                string creation = File.ReadAllText(Path.Combine(reports, "f5", "first-companion-creation.txt"));
                Require(shell.Contains("phase=opening") && shell.Contains("outcome=waiting-for-f5") &&
                    creation.Contains("phase=naming") && Directory.GetFiles(faults).Length == 16 &&
                    Directory.GetFiles(faults).Select(File.ReadAllText).Any(x => x.Contains("phase=stage-57\n")) &&
                    !Directory.GetFiles(faults).Select(File.ReadAllText).Any(x => x.Contains("phase=stage-58\n")),
                    "first aliases survive rotation, 64 signatures per burst and 16 history slots");
                // The worker is idle. Advance only the oldest pressure slot
                // in this isolated recorder, leaving the process clock alone.
                var recent = Get(recorder, "recent");
                var entries = ((System.Collections.IEnumerable)recent).Cast<object>().ToArray();
                Require(entries.Length == 64, "bursts cannot grow the signature table");
                Call(recent, "Clear");
                entries[0].GetType().GetField("Item2").SetValue(entries[0], DateTime.MinValue);
                foreach (var entry in entries) Call(recent,"Enqueue",entry);
                Report("after-pressure", OtherOrigin(), "paused", null);
                Drain(recorder);
                Require(Directory.GetFiles(faults).Select(File.ReadAllText).Count(x => x.Contains("phase=after-pressure\n")) == 1 &&
                    (int)Get(recent,"Count") == 64, "expired pressure slot admits a later independent failure once");

                // A file blocks the diagnostic directory. It must survive and
                // the next owner must still be able to report once unblocked.
                string blocked = Path.Combine(root, "blocked");
                Directory.CreateDirectory(blocked);
                string obstacle = Path.Combine(blocked, "JueMingRData");
                File.WriteAllText(obstacle, "unrelated");
                recorder = Activator.CreateInstance(type, BindingFlags.Instance | BindingFlags.NonPublic,
                    null, new object[] { blocked }, null);
                Report("blocked", OtherOrigin(), "paused", null);
                Drain(recorder);
                Require(File.ReadAllText(obstacle) == "unrelated", "failed I/O preserves unrelated files");
                CheckNotice(recorder, "决明本次运行的首条错误记录未能保存。");
                File.Delete(obstacle);
                string recovered = Path.Combine(obstacle, "diagnostics", "faults");
                Directory.CreateDirectory(recovered);
                string orphan = Path.Combine(recovered, "fault-00.txt.tmp");
                File.WriteAllText(orphan, "interrupted");
                Report("next", OtherOrigin(), "paused", null);
                Drain(recorder);
                Require(File.ReadAllText(Directory.GetFiles(recovered, "*.txt").Single()).Contains("phase=next"),
                    "an I/O failure does not disable future reporting");
                recorder = Activator.CreateInstance(type, BindingFlags.Instance | BindingFlags.NonPublic,
                    null, new object[] { blocked }, null);
                Report("restart", OtherOrigin(), "paused", null);
                Drain(recorder);
                Require(File.ReadAllText(orphan) == "interrupted" && Directory.GetFiles(recovered, "*.txt").Length == 2 &&
                    Directory.GetFiles(recovered, "*.txt").Select(File.ReadAllText).Any(x => x.Contains("phase=restart")),
                    "an orphaned candidate is preserved without blocking the first fault after restart");

                string onlyAlias = Path.Combine(root, "alias");
                string diagnostics = Path.Combine(onlyAlias, "JueMingRData", "diagnostics");
                Directory.CreateDirectory(diagnostics);
                File.WriteAllText(Path.Combine(diagnostics, "faults"), "blocked");
                recorder = Activator.CreateInstance(type, BindingFlags.Instance | BindingFlags.NonPublic,
                    null, new object[] { onlyAlias }, null);
                Call(recorder, "Record", false, null, null, cleanup, null, null);
                Drain(recorder);
                Require(File.ReadAllText(Path.Combine(diagnostics, "f5", "first-f5-shell.txt")).Contains("phase=cleanup"),
                    "a local shutdown failure remains diagnosable without a forwarded primary error");
                CheckNotice(recorder, "决明本次运行的首条错误记录已保存到游戏目录下的 JueMingRData/diagnostics/f5。");

                foreach (bool firstSaved in new[] { true, false })
                {
                    var scene = Path.Combine(root, firstSaved ? "first-good" : "first-bad");
                    var directory = Path.Combine(scene, "JueMingRData", "diagnostics", "faults");
                    Directory.CreateDirectory(directory);
                    recorder = Activator.CreateInstance(type, BindingFlags.Instance | BindingFlags.NonPublic,
                        null, new object[] { scene }, null);
                    void Occupy(bool occupied)
                    {
                        for (int i = 0; i < 16; i++)
                        {
                            string path = Path.Combine(directory, "fault-" + i.ToString("D2") + ".txt.tmp");
                            if (occupied) File.WriteAllText(path, "in-use");
                            else File.Delete(path);
                        }
                    }
                    if (!firstSaved) Occupy(true);
                    DateTime started = DateTime.UtcNow;
                    Report("first", OtherOrigin(), "paused", null);
                    Drain(recorder);
                    var admitted = (System.Collections.IDictionary)Get(recorder,"admitted");
                    var signature = admitted.Keys.Cast<object>().Single();
                    var until = (DateTime)admitted[signature];
                    int minutes = firstSaved ? 10 : 1;
                    Require(until >= started.AddMinutes(minutes) && until <= DateTime.UtcNow.AddMinutes(minutes),
                        "actual I/O result sets the cooldown interval");
                    Report("first", OtherOrigin(), "paused", null);
                    Drain(recorder);
                    Require((DateTime)admitted[signature] == until, "duplicate fault cannot extend the suppression interval");
                    Require(Directory.GetFiles(directory, "*.txt").Length == (firstSaved ? 1 : 0), "first actual write outcome");
                    CheckNotice(recorder, firstSaved
                        ? "决明本次运行的首条错误记录已保存到游戏目录下的 JueMingRData/diagnostics/faults。"
                        : "决明本次运行的首条错误记录未能保存。", () =>
                    {
                        Occupy(firstSaved);
                        Report("second", OtherOrigin(), "paused", null);
                        Drain(recorder);
                    });
                    string saved = File.ReadAllText(Directory.GetFiles(directory, "*.txt").Single());
                    Require(saved.Contains(firstSaved ? "phase=first" : "phase=second"), "opposite later result does not replace the first notice");
                    if (firstSaved) Occupy(false);
                    admitted[signature] = DateTime.MinValue;
                    Report("first", OtherOrigin(), "paused", "attempt=2");
                    Drain(recorder);
                    Require(Directory.GetFiles(directory,"*.txt").Select(File.ReadAllText).Count(text =>
                        text.Contains("phase=first\n") && text.Contains("context=attempt=2\n")) == 1,
                        "a new occurrence reaches disk after cooldown without replaying either earlier report");
                }
            }
            finally
            {
                Main.netMode = mode;
                Main.gameMenu = menu;
                Netplay.IsHostAndPlay = host;
                Drain(recorder);
            }
        }
    }
}
