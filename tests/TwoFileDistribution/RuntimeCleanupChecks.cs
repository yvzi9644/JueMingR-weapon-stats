using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using JueMingR.Setup;

// Independent v1 fixtures are metadata only. They are never executed.
internal static class RuntimeCleanupChecks
{
    private static readonly string[] Names = { "0Harmony.dll", "Harmony-2.4.2-LICENSE.txt", "JueMingR.Features.dll",
        "JueMingR.Infrastructure.dll", "JueMingR.Platform.dll", "JueMingR.PredictionWorker.exe", "JueMingR.PredictionWorker.exe.config",
        "JueMingR.TerrariaHost.dll", "THIRD-PARTY-NOTICES.md", "phase-0-s-runtime.manifest" };

    private static SetupPayload Make(string root, SetupPayload source, byte tag)
    {
        byte[] index = Encoding.UTF8.GetBytes("schemaVersion=1\n" + string.Concat(Names.Select(n => n + "|1|" + SetupPayload.Hash(new[] { tag }) + "\n")));
        string id = SetupPayload.Hash(index).ToLowerInvariant();
        byte[] config = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(source.Config).Replace(source.PayloadId, id));
        var builder = AppDomain.CurrentDomain.DefineDynamicAssembly(new AssemblyName("JueMingR"), AssemblyBuilderAccess.Save, root);
        var module = builder.DefineDynamicModule("Fixture", "fixture.dll");
        module.DefineManifestResource("JueMingR.Bundle.index", new MemoryStream(index), ResourceAttributes.Public);
        module.DefineManifestResource("JueMingR.Bundle.config", new MemoryStream(config), ResourceAttributes.Public);
        builder.Save("fixture.dll");
        byte[] dll = File.ReadAllBytes(Path.Combine(root, "fixture.dll"));
        return new SetupPayload { PayloadId = id, Config = config, Dll = dll, Version = "payload-" + id,
            ConfigHash = SetupPayload.Hash(config), DllHash = SetupPayload.Hash(dll) };
    }

    private static string Place(string root, SetupPayload bundle, byte tag, bool pair = true)
    {
        if (pair)
        {
            File.WriteAllBytes(Path.Combine(root,"JueMingR.dll"), bundle.Dll);
            File.WriteAllBytes(Path.Combine(root,"Terraria.exe.config"), bundle.Config);
        }
        string folder = Directory.CreateDirectory(Path.Combine(root, "JueMingR.Runtime", bundle.PayloadId)).FullName;
        foreach (var name in Names) File.WriteAllBytes(Path.Combine(folder, name), new[] { tag });
        return folder;
    }

    internal static void Run(Func<string,string> fresh, Action<bool,string> check, SetupPayload actual)
    {
        var a = Make(fresh("make-a"), actual, 1);
        var b = Make(fresh("make-b"), actual, 2);
        var service = new InstallService(() => actual, null);
        var target = fresh("a-b-c");
        string first = Place(target, a, 1);
        var toB = new InstallService(() => b, null).Execute("install", target);
        string detail = SetupResultPresentation.Details(toB, target);
        check(toB.exitCode == 0 && !Directory.Exists(first) && detail.Contains(a.PayloadId) && detail.Contains("10 个文件，共 10 字节"),
            "same-version-different-id-without-receipt " + (Directory.Exists(first) ? detail : ""));
        string second = Place(target, b, 2, false);
        Place(target, a, 1, false); // Independent self-consistency without a remaining original pair.
        string current = Directory.CreateDirectory(Path.Combine(target, "JueMingR.Runtime", actual.PayloadId.ToUpperInvariant())).FullName;
        string sentinel = Path.Combine(current, Names[0]);
        File.WriteAllText(sentinel, "current");
        File.WriteAllText(Path.Combine(second,"phase-0-s-evidence.log"), "log");
        Directory.CreateDirectory(Path.Combine(second,"unknown"));
        File.WriteAllText(Path.Combine(second,"unknown","data"), "keep");
        File.Delete(Path.Combine(second,Names[1]));
        File.WriteAllText(Path.Combine(second,Names[2]), "edited");
        var toC = service.Execute("install", target);
        check(toC.exitCode == 0 && SetupResultPresentation.Summary(toC).Contains("保留") &&
            toC.completed.Any(s => s.Contains("8 个文件，共 8 字节")) && Directory.GetFiles(second).Length == 2 &&
            File.ReadAllText(Path.Combine(second,Names[2])) == "edited" && File.ReadAllText(Path.Combine(second,"phase-0-s-evidence.log")) == "log" &&
            File.ReadAllText(Path.Combine(second,"unknown","data")) == "keep" && Directory.GetFiles(first).Length == 10 &&
            File.ReadAllText(sentinel) == "current", "update-retains-log-edits-nested-content-orphan-and-current");
        var again = service.Execute("install",target);
        check(again.exitCode == 0 && !again.completed.Any(s => s.Contains("旧组件")) && File.ReadAllText(sentinel) == "current", "same-id-no-recount");

        // Mutate at the receipt boundary, before preflight can decide that
        // there is no batch to delete. An old lock must not hide a lost pair.
        foreach (string scenario in new[] { "fresh", "unexpanded", "same-id", "locked" })
        {
            string root = fresh("pair-" + scenario);
            string dll = Path.Combine(root, "JueMingR.dll"), config = Path.Combine(root, "Terraria.exe.config");
            string dir = null;
            if (scenario == "unexpanded") { File.WriteAllBytes(dll, a.Dll); File.WriteAllBytes(config, a.Config); }
            if (scenario == "same-id") dir = Place(root, actual, 3);
            if (scenario == "locked") dir = Place(root, a, 1);
            using (scenario == "locked" ? File.Open(Path.Combine(dir, Names.Last()), FileMode.Open, FileAccess.Read, FileShare.None) : null)
            {
                var changed = new InstallService(() => actual, step =>
                {
                    if (step != "write-receipt") return;
                    if (scenario == "same-id") File.WriteAllText(config, "replacement");
                    else File.Move(dll, dll + ".moved");
                }).Execute("install", root);
                check(changed.status == "partial" && changed.exitCode == 3 && changed.failedStep == "verify-installed-pair" &&
                    changed.completed.Contains("write-receipt") && changed.dllSha256 == null && changed.configSha256 == null &&
                    (dir == null || Directory.GetFiles(dir).Length == 10), "receipt-race-" + scenario);
            }
        }

        foreach (string step in new[] { "replace-config", "write-receipt", "verify-runtime-binding", "remove-runtime-member" })
        {
            string root = fresh("interrupt-" + step);
            string dir = Place(root, a, 1);
            int deletes = 0;
            var interrupted = new InstallService(() => actual, name =>
            {
                if (name != step) return;
                if (name == "verify-runtime-binding") File.WriteAllText(Path.Combine(root,"Terraria.exe.config"), "replacement");
                else if (name != "remove-runtime-member" || ++deletes == 3) throw new IOException("fixture");
            }).Execute("install",root);
            bool optional = step == "remove-runtime-member";
            check(interrupted.status == (optional ? "success" : "partial") && Directory.GetFiles(dir).Length == (optional ? 8 : 10) &&
                (!optional || (interrupted.retained.Any(s => s.Contains("fixture")) && interrupted.completed.Any(s => s.Contains("2 个文件，共 2 字节")))),
                "precise-cleanup-interruption-" + step);
            check(service.Execute("install", root).exitCode == 0 && Directory.GetFiles(dir).Length == (optional ? 8 : 10), "safe-retry-" + step);
        }

        // The same machine-readable ID also covers a failed first readback.
        string early = fresh("lost-before-first-check");
        var initial = new InstallService(() => actual, step =>
        {
            if (step == "replace-config")
                File.Move(Path.Combine(early, "JueMingR.dll"), Path.Combine(early, "moved.dll"));
        }).Execute("install", early);
        check(initial.status == "partial" && initial.exitCode == 3 && initial.failedStep == "verify-installed-pair" &&
            !initial.completed.Contains("verify-installed-pair") &&
            SetupResultPresentation.Details(initial, early).Contains("失败步骤：首次核验已安装的两个文件 [verify-installed-pair]"),
            "installed-pair-details-identify-first-failure");

        foreach (string name in new[] { "Terraria.exe.config", "JueMingR.dll" })
        {
            string root = fresh("lost-" + name);
            string dir = Place(root, a, 1);
            var changed = new InstallService(() => actual, step =>
            {
                if (step != "verify-runtime-binding") return;
                string path = Path.Combine(root, name);
                File.Move(path, path + ".moved");
                if (name == "JueMingR.dll") Directory.CreateDirectory(path);
            }).Execute("install", root);
            check(changed.status == "partial" && changed.exitCode == 3 && changed.failedStep == "verify-installed-pair" &&
                changed.dllSha256 == null && changed.configSha256 == null && Directory.GetFiles(dir).Length == 10,
                "lost-installed-pair-disallows-stale-success-" + name);
            string details = SetupResultPresentation.Details(changed, root);
            check(changed.completed.Contains("verify-installed-pair") && changed.completed.Contains("write-receipt") &&
                details.Contains("失败步骤：最终复核已安装的两个文件 [verify-installed-pair]") &&
                details.Contains("• 首次核验已安装的两个文件 [verify-installed-pair]") &&
                !details.Contains("• 最终复核") && !details.Contains("SHA-256："),
                "installed-pair-details-distinguish-final-failure-" + name);
        }

        string locked = fresh("locked-expansion");
        string folder = Place(locked, a, 1);
        using (File.Open(Path.Combine(folder, Names.Last()), FileMode.Open, FileAccess.Read, FileShare.None))
            check(service.Execute("install", locked).exitCode == 0 && Directory.GetFiles(folder).Length == 10, "preflight-lock-preserves-batch");

        string mismatch = fresh("mismatch-expansion");
        string keep = Place(mismatch, b, 2);
        File.WriteAllBytes(Path.Combine(mismatch, "Terraria.exe.config"), a.Config);
        check(service.Execute("install", mismatch).exitCode == 0 && Directory.GetFiles(keep).Length == 10, "unpaired-index-cannot-own-folder");

        string race = fresh("rename-race");
        string leased = Place(race, a, 1);
        bool held = false;
        var result = new InstallService(() => actual, name =>
        {
            if (name != "verify-runtime-binding") return;
            try { Directory.Move(leased, leased + ".moved"); }
            catch (IOException) { held = true; }
            catch (UnauthorizedAccessException) { held = true; }
        }).Execute("install",race);
        check(result.exitCode == 0 && held && !Directory.Exists(leased), "prechecked-directory-identity-pinned");

        string late = fresh("late-worker");
        string lateFolder = Place(late, a, 1);
        string helper = Path.Combine(late, "JueMingR.PredictionWorker.exe");
        File.Copy(Assembly.GetExecutingAssembly().Location, helper);
        System.Diagnostics.Process worker = null;
        try
        {
            var busy = new InstallService(() => actual, name =>
            {
                if (name != "verify-runtime-binding") return;
                worker = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(helper, "--wait")
                {
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true
                });
                if (worker.StandardOutput.ReadLine() != "ready") throw new IOException("fixture failed to start");
            }).Execute("install", late);
            check(busy.status == "success" && busy.retained.Any(s => s.Contains("预测进程")) &&
                Directory.GetFiles(lateFolder).Length == 10, "worker-after-install-vetoes-only-cleanup");
        }
        finally
        {
            if (worker != null)
            {
                using (worker)
                {
                    worker.StandardInput.WriteLine("exit");
                    if (!worker.WaitForExit(5000)) throw new IOException("fixture did not exit");
                }
            }
        }

        // Hand off two metadata fixtures to the isolated, standalone Setup CLI.
        Place(fresh("cli-update"), b, 2);
        Place(fresh("cli-link"), a, 1);
    }
}
