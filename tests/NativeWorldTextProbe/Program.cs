using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace NativeWorldTextProbe
{
    internal static class Program
    {
        private static string references;
        private static Assembly game;
        internal static string Repository { get; private set; }
        internal static string OutputDirectory { get; private set; }
        internal static string ProductionConfiguration { get; private set; } = "Debug";
        internal static bool TestSoundRequested { get; private set; }
        internal static Terraria.RemoteClient CreateRemoteClient(int id, int state, Terraria.Net.Sockets.ISocket socket)
        {
            var client = new Terraria.RemoteClient { Id = id, State = state };
            client.Activate(socket);
            return client;
        }

        internal static void RequireOriginalGame(Assembly assembly, bool historical = false)
        {
            // Current probes pin the approved compiler baseline independently
            // of the caller's root. Historical precise worker tests still use
            // their separately locked original input.
            var mvid = historical ? new Guid("2c29f6c3-4bd9-4add-9c58-da159804e083") : new Guid("3d2a3ada-2fcf-4148-8465-7f069019472b");
            string expected = historical ? "960A03BFF6050CF7BE16DFC1A7B19E10FC2C4F8F835A6A3B135A50DD9E6BA2F3" :
                "B328576BADF48C4247D2C841DBCE2C69F768D5E85491D21F72FC36C2D2D3BB01";
            using (var file = File.OpenRead(assembly.Location))
            using (var sha = System.Security.Cryptography.SHA256.Create())
                if (assembly.ManifestModule.ModuleVersionId != mvid || BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "") != expected)
                    throw new InvalidDataException("Unexpected original Terraria input for this scope.");
        }
        private static int Main(string[] args)
        {
            try
            {
                // Opt-in belongs to this explicit invocation, never inherited
                // owner/global environment. Use only at the owner's request.
                if(args.Length>0 && args[args.Length-1]=="--allow-test-sound")
                {TestSoundRequested=true;Array.Resize(ref args,args.Length-1);}
                if (args.Length < 3 || args.Length > 4) throw new ArgumentException("repository Content output [Full|SelectionCpuCosts|SelectionCpuChecks|WorkloadCpu|InformationCpu|GuidanceCpu|GuidanceVisual|DeathCpu|DeathVisual|ExplorationCpu|ExplorationRelease|MapVisual] required");
                Repository = Path.GetFullPath(args[0]);
                OutputDirectory = Path.GetFullPath(args[2]);
                NativeScopeDispatch.Begin(Repository,args.Length==4?args[3]:"Full");
                // A formal whole-strategy request owns its scope. Inherited
                // debug-only variables cannot silently reduce the obligation.
                // Explicit subscopes retain the original fresh-process boundary.
                if(args.Length==4 && args[3]=="NpcStrategy")return NativeStrategyScopes.RunAll(args);
                if(args.Length==4 && (args[3]=="NpcFoundationContinuous" || args[3]=="NpcStrategyContinuous"))
                {
                    // A whole default-chain obligation is not the implicit
                    // debug subset left in its caller's environment. This is
                    // only the controlled child process, never the user's
                    // machine environment or an explicit strategy scope.
                    foreach(System.Collections.DictionaryEntry entry in Environment.GetEnvironmentVariables())
                    {string key=(string)entry.Key;if(key=="JUEMINGR_FOUNDATION_SINGLE" || key.StartsWith("JUEMINGR_FOUNDATION_",StringComparison.Ordinal) && key.EndsWith("ONLY",StringComparison.Ordinal))Environment.SetEnvironmentVariable(key,null);}
                    Environment.SetEnvironmentVariable("JUEMINGR_BASIC_MOTION",null);
                    Environment.SetEnvironmentVariable("JUEMINGR_AIM_LIGHT_SEMANTICS_ONLY",null);
                    Environment.SetEnvironmentVariable("JUEMINGR_AIM_LIGHT_PAIR",null);
                    Console.WriteLine("FOUNDATION requested="+args[3]+" inherited-only-and-prior-shortcuts=cleared");
                }
                if(args.Length==4 && args[3].StartsWith("NpcStrategy:",StringComparison.Ordinal))
                {string part=args[3].Substring("NpcStrategy:".Length);NativeStrategyScopes.Require(part);Environment.SetEnvironmentVariable("JUEMINGR_STRATEGY_ONLY",part);args[3]="NpcStrategy";}
                Repository = Path.GetFullPath(args[0]);
                if (args.Length == 4 && args[3] == "ExplorationRelease") ProductionConfiguration = "Release";
                references = Path.Combine(Repository, "external", "TerrariaRefs");
                AppDomain.CurrentDomain.AssemblyResolve += Resolve;
                if(args.Length==4 && args[3]=="CompanionRead")return NativeCompanionPersistenceChecks.ReadChild(args[2]);
                if (args.Length == 4 && args[3] == "JourneyRead") return NativeJourneyChecks.ReadChild(args[2]);
                if (args.Length == 4 && args[3] == "JourneyPredictionRead") return NativeJourneyPredictionChecks.ReadChild(args[2]);
                if (args.Length == 4 && args[3] == "JourneyKillWriter") return NativeJourneyChecks.KillWriter(args[1], args[2]);
                // A dedicated persistence check runs the same owned writer /
                // no-R reader chain independently of later UI diagnostics.
                // Complete Journey still executes every obligation, including it.
                if (args.Length == 4 && args[3] == "JourneyKillCheck") return NativeJourneyChecks.RunKillCheck(args[1], args[2]);
                if(args.Length==4 && args[3]=="InputBoundary")PreloadInputCandidate();
                if (args.Length == 4 && args[3] == "CompanionSpecialCold" &&
                    Environment.GetEnvironmentVariable("JUEMINGR_SPECIAL_PACKAGE_HOST") is string specialHost)
                    VerifyCandidateAssemblies(specialHost, "SPECIAL");
                if (args.Length == 4 && args[3] == "CompanionFullDataCold" &&
                    Environment.GetEnvironmentVariable("JUEMINGR_FULL_PACKAGE_HOST") is string fullHost)
                    VerifyCandidateAssemblies(fullHost, "FULL");
                if(args.Length==4 && args[3]=="AimLightDiagnostics"){NativeAimLightChecks.Run(args[2]);return 0;}
                if(args.Length==4 && args[3]=="PrismConsumerEvidence"){NativeCombatPrismDiagnosticChecks.ReadEvidence(args[1],args[2]);return 0;}
                if(args.Length==4 && args[3]=="NpcPresentationOriginal")return NativeCombatPrivateImageChecks.PresentationOriginal(args[2]);
                if(args.Length==4 && args[3]=="NpcPrivateValues")return NativeCombatPrivateImageChecks.Run(args[1],args[2]);
                if(args.Length==4 && args[3]=="NpcPrivateSafety")return NativeCombatPrivateImageChecks.Run(args[1],args[2],true);
                int result=Run(args[1], args[2], args.Length == 4 ? args[3] : "Full");
                if(result==0)NativeScopeDispatch.Complete();
                return result;
            }
            catch (Exception e)
            {
                Console.Error.WriteLine(e);
                return JueMingR.Testing.BusinessAssertionProtocol.IsAssertion(e)
                    ? JueMingR.Testing.BusinessAssertionProtocol.Fail() : JueMingR.Testing.BusinessAssertionProtocol.Fault(e);
            }
        }
        private static Assembly Resolve(object sender, ResolveEventArgs args)
        {
            var name = new AssemblyName(args.Name).Name;
            if(name=="Terraria" && game!=null)return game;
            string path = Path.Combine(references, name == "Terraria" ? "Terraria.exe" : name + ".dll");
            if (name == "0Harmony") path = Path.Combine(Repository, "external", "Harmony", "0Harmony.dll");
            if (File.Exists(path)) { var value = Assembly.LoadFrom(path); if (name == "Terraria") game = value; return value; }
            if (game != null)
                foreach (string resource in game.GetManifestResourceNames())
                    if (resource.EndsWith("." + name + ".dll", StringComparison.Ordinal))
                        using (var stream = game.GetManifestResourceStream(resource)) using (var bytes = new MemoryStream())
                        { stream.CopyTo(bytes); return Assembly.Load(bytes.ToArray()); }
            return null;
        }
        private static void PreloadInputCandidate()
        {
            // Before NativeChecks JIT: a candidate Host alone does not prevent
            // adjacent old Features/Platform from binding this shared probe.
            string host=Environment.GetEnvironmentVariable("JUEMINGR_INPUT_BOUNDARY_CANDIDATE");
            if(String.IsNullOrEmpty(host))host=Path.Combine(Repository,"artifacts/build/Debug/work/bin/JueMingR.TerrariaHost/x86/Debug/net472/JueMingR.TerrariaHost.dll");
            VerifyCandidateAssemblies(host, "INPUT");
        }

        private static void VerifyCandidateAssemblies(string host, string scope)
        {
            string directory=Path.GetDirectoryName(Path.GetFullPath(host));
            foreach(string name in new[]{"JueMingR.Platform","JueMingR.Features","JueMingR.Infrastructure","JueMingR.TerrariaHost"})
            {
                string path=Path.Combine(directory,name+".dll");
                if(!File.Exists(path))throw new FileNotFoundException("Incomplete " + scope + " candidate",path);
                // Probe's compile references bind in Default. Authenticate its
                // ordinary adjacent copies against the candidate before Host
                // LoadFrom, so Host reuses that same default type identity.
                Assembly loaded=name=="JueMingR.TerrariaHost"?Assembly.LoadFrom(path):Assembly.Load(AssemblyName.GetAssemblyName(path));
                Assembly disk=Assembly.ReflectionOnlyLoadFrom(path);
                if(loaded.ManifestModule.ModuleVersionId!=disk.ManifestModule.ModuleVersionId || InputAssemblyHash(loaded.Location)!=InputAssemblyHash(path) ||
                    name=="JueMingR.TerrariaHost" && !String.Equals(loaded.Location,path,StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException(scope + " candidate identity mismatch: "+name+" at "+loaded.Location);
                Console.WriteLine(scope + "-CANDIDATE "+name+" "+loaded.ManifestModule.ModuleVersionId+" "+loaded.Location);
            }
        }
        private static string InputAssemblyHash(string path)
        {
            using(var stream=File.OpenRead(path))using(var sha=System.Security.Cryptography.SHA256.Create())return BitConverter.ToString(sha.ComputeHash(stream));
        }
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int Run(string content, string output, string scope) { return NativeChecks.Run(content, output, scope); }
        internal static void UsePrivateGame(Assembly value){if(game!=null)throw new InvalidOperationException("Original game already loaded.");game=value;}
    }
}
