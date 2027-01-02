using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using JueMingR.Features.WorldObjectText;
using JueMingR.Platform.WorldObjectText;
using JueMingR.TerrariaHost.WorldObjectText;
using Microsoft.Xna.Framework;
using Terraria.UI.Chat;

namespace NativeWorldTextProbe
{
    internal static class NativeChecks
    {
        internal static int Run(string content, string output, string scope)
        {
            if (scope == "CompanionGoalSemantics" || scope == "CompanionFishingTravel")
            {
                Terraria.Program.SavePath = Path.Combine(Path.GetFullPath(output), "isolated-user");
                Directory.CreateDirectory(Terraria.Program.SavePath);
                NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                Action<object> run = scope == "CompanionGoalSemantics" ? (Action<object>)NativeCompanionGoalSemanticsChecks.Run :
                    NativeCompanionFieldChatChecks.CheckFishingTravel;
                NativeQuickItemChecks.Run(run, processing: true, shortFeedback: true,
                    candidateAssembly: Environment.GetEnvironmentVariable("JUEMINGR_GOALS_HOST"));
                return 0;
            }
            if (scope == "CompanionOrdinaryColdCpu")
            {
                NativeCompanionOrdinaryColdChecks.Run(content, output);
                NativeScopeDispatch.Enter("companions-ordinary-cold");
                return 0;
            }
            if (scope == "CompanionOrdinaryColdSeed" || scope == "CompanionOrdinaryColdVerify")
            {
                Terraria.Program.SavePath = Path.Combine(Path.GetFullPath(output), "isolated-user");
                Directory.CreateDirectory(Terraria.Program.SavePath);
                NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeCompanionOrdinaryColdChecks.RunChild(scope == "CompanionOrdinaryColdSeed");
                return 0;
            }
            if (scope == "CompanionSpecialCold")
            {
                Terraria.Program.SavePath = Path.Combine(Path.GetFullPath(output), "isolated-user");
                Directory.CreateDirectory(Terraria.Program.SavePath);
                NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                string package = Environment.GetEnvironmentVariable("JUEMINGR_SPECIAL_PACKAGE_ID") ?? "continuous-processing-s-" + new string('5', 40);
                string phase = Environment.GetEnvironmentVariable("JUEMINGR_SPECIAL_PHASE");
                string candidate = Environment.GetEnvironmentVariable("JUEMINGR_SPECIAL_PACKAGE_HOST");
                if (candidate == null || !package.StartsWith("continuous-processing-s-", StringComparison.Ordinal))
                    throw new InvalidOperationException("Historical Special evidence requires an explicit historical Host and package identity.");
                if (phase != "seed" && phase != "verify") throw new InvalidOperationException("Run historical Special seed and verify in separate processes using the same isolated output.");
                NativeCompanionChatUiChecks.WithSpecialTransportSentinel(() => NativeQuickItemChecks.Run(
                    context => NativeCompanionChatUiChecks.RunSpecialCold(context, phase == "seed"), processing: true, shortFeedback: true,
                    candidateAssembly: candidate, candidatePackageId: package));
                NativeScopeDispatch.Enter("companions-special-cold");
                return 0;
            }
            if (scope == "CompanionFullDataCold")
            {
                Terraria.Program.SavePath = Path.Combine(Path.GetFullPath(output), "isolated-user");
                Directory.CreateDirectory(Terraria.Program.SavePath);
                NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                string package = Environment.GetEnvironmentVariable("JUEMINGR_FULL_PACKAGE_ID");
                string candidate = Environment.GetEnvironmentVariable("JUEMINGR_FULL_PACKAGE_HOST");
                if (package == null || !package.StartsWith("continuous-processing-", StringComparison.Ordinal) ||
                    package.StartsWith("continuous-processing-s-", StringComparison.Ordinal) || candidate == null)
                    throw new InvalidOperationException("Verified Full package identity required.");
                NativeCompanionChatUiChecks.WithSpecialTransportSentinel(() => NativeQuickItemChecks.Run(
                    NativeCompanionChatUiChecks.ReadFullColdSeed, processing: true, shortFeedback: true,
                    candidateAssembly: candidate, candidatePackageId: package));
                return 0;
            }
            if (scope == "CompanionEnvironmentCpu")
            {
                string candidate = Environment.GetEnvironmentVariable("JUEMINGR_COMPANION_ENVIRONMENT_CANDIDATE");
                if (candidate != null && Environment.GetEnvironmentVariable("JUEMINGR_WORKLOAD_SCOPE_CONTEXT") != null)
                    throw new InvalidOperationException("An isolated environment comparison cannot qualify the formal scope.");
                Terraria.Program.SavePath = Path.Combine(Path.GetFullPath(output), "isolated-user");
                Directory.CreateDirectory(Terraria.Program.SavePath);
                NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(NativeCompanionEnvironmentChecks.Run, processing: true, shortFeedback: true, candidateAssembly: candidate);
                NativeScopeDispatch.Enter("companions-environment");
                return 0;
            }
            if (scope == "CompanionCraftQuitCpu")
            {
                int result = NativeCompanionCraftQuitChecks.Run(output);
                if (result == 0) NativeScopeDispatch.Enter("companions-craft-quit");
                return result;
            }
            if (scope == "CompanionChatClearCpu" || scope == "CompanionSharedRosterCpu" || scope == "CombatFoxsparksCpu" || scope == "CombatWhipSwitchCpu" ||
                scope == "CompanionCountedMiningCpu" || scope == "CompanionManualModelCpu" ||
                scope == "CompanionCraftDeathCpu" || scope == "CompanionSwitchCpu" || scope == "BlueprintAuthorityCpu")
            {
                Terraria.Program.SavePath = Path.Combine(Path.GetFullPath(output), "isolated-user");
                Directory.CreateDirectory(Terraria.Program.SavePath);
                NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                string leaf;
                Action<object> check;
                switch (scope)
                {
                    case "CompanionChatClearCpu": leaf = "companions-chat-clear"; check = NativeCompanionChatClearChecks.Run; break;
                    case "CompanionSharedRosterCpu": leaf = "companions-shared-roster"; check = NativeCompanionSharedRosterChecks.Run; break;
                    case "CombatWhipSwitchCpu":
                        leaf = "combat-whip-switch";
                        check = context => { NativeCombatAimChecks.Initialize(); NativeCombatWhipSwitchChecks.Run(context); };
                        break;
                    case "CombatFoxsparksCpu":
                        leaf = "combat-foxsparks";
                        check = context => { NativeCombatAimChecks.Initialize(); NativeCombatFoxsparksChecks.Run(context); };
                        break;
                    case "CompanionCraftDeathCpu": leaf = "companions-craft-death"; check = context => RunCompanionWorldReceipt(context, craft: true); break;
                    case "CompanionCountedMiningCpu": leaf = "companions-counted-mining"; check = NativeCompanionCountedMiningChecks.Run; break;
                    case "CompanionManualModelCpu": leaf = "companions-manual-model"; check = NativeCompanionManualModelChecks.Run; break;
                    case "CompanionSwitchCpu": leaf = "companions-switch"; check = context => RunCompanionWorldReceipt(context, craft: false); break;
                    default:
                        leaf = "blueprint-authority";
                        check = context => { NativeFishingChecks.InitializeNativeEnvironment(); NativeCompanionWorldReceiptChecks.RunBlueprintAuthority(context); };
                        break;
                }
                NativeQuickItemChecks.Run(check, processing: true, shortFeedback: true);
                NativeScopeDispatch.Enter(leaf);
                return 0;
            }
            if (scope == "CompanionChatUiCpu")
            {
                Terraria.Program.SavePath = Path.Combine(Path.GetFullPath(output), "isolated-user");
                Directory.CreateDirectory(Terraria.Program.SavePath);
                NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                string historical = IsolatedCompanionAiUiCandidate();
                if (historical == null) throw new InvalidOperationException("The historical chat UI check requires an explicit historical Host.");
                NativeQuickItemChecks.Run(NativeCompanionChatUiChecks.Run, processing: true, shortFeedback: true, candidateAssembly: historical);
                NativeScopeDispatch.Enter("companions-chat-ui");
                return 0;
            }
            if (scope == "CompanionLocalFishingCpu" || scope == "CompanionFishingEchoCpu")
            {
                Terraria.Program.SavePath = Path.Combine(Path.GetFullPath(output), "isolated-user");
                Directory.CreateDirectory(Terraria.Program.SavePath);
                NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                bool echoes = scope == "CompanionFishingEchoCpu";
                Action<object> check = echoes ? (Action<object>)NativeCompanionFishingLineChecks.RunEchoes : NativeCompanionFishingLineChecks.RunOrdinary;
                NativeQuickItemChecks.Run(check, processing: true, shortFeedback: true);
                NativeScopeDispatch.Enter(echoes ? "companions-fishing-echo" : "companions-local-fishing");
                return 0;
            }
            if (scope == "CompanionFishingUiCpu" || scope == "CompanionFishingWorldCpu" || scope == "CompanionFishingLineCpu" ||
                scope == "CompanionFishingLineRelease" || scope == "CompanionSiteDiagnostic")
            {
                Terraria.Program.SavePath = Path.Combine(Path.GetFullPath(output), "isolated-user");
                Directory.CreateDirectory(Terraria.Program.SavePath);
                NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                if (scope == "CompanionFishingUiCpu")
                {
                    NativeQuickItemChecks.Run(NativeCompanionFishingUiChecks.Run, processing: true, shortFeedback: true);
                    NativeScopeDispatch.Enter("companions-fishing-ui");
                }
                else if (scope == "CompanionFishingWorldCpu")
                {
                    string comparison = Environment.GetEnvironmentVariable("JUEMINGR_COMPANION_SITE_COMPARISON");
                    if (comparison != null && Environment.GetEnvironmentVariable("JUEMINGR_WORKLOAD_SCOPE_CONTEXT") != null)
                        throw new InvalidOperationException("An isolated fishing comparison cannot qualify the formal scope.");
                    NativeQuickItemChecks.Run(context => NativeCompanionFishingWorldChecks.Run(context.GetType().Assembly),
                        processing: true, shortFeedback: true, candidateAssembly: comparison);
                    NativeScopeDispatch.Enter("companions-fishing-world");
                }
                else
                {
                    bool release = scope == "CompanionFishingLineRelease";
                    bool siteOnly = scope == "CompanionSiteDiagnostic";
                    string comparison = Environment.GetEnvironmentVariable("JUEMINGR_COMPANION_SITE_COMPARISON");
                    if ((release || siteOnly || comparison != null) && Environment.GetEnvironmentVariable("JUEMINGR_WORKLOAD_SCOPE_CONTEXT") != null)
                        throw new InvalidOperationException("An explicit companion fishing specialist cannot qualify the formal scope.");
                    string candidate = release ? Path.Combine(Program.Repository,
                        "artifacts/build/Release/work/bin/JueMingR.TerrariaHost/x86/Release/net472/JueMingR.TerrariaHost.dll") :
                        comparison;
                    NativeQuickItemChecks.Run(context => NativeCompanionFishingLineChecks.Run(context, siteOnly),
                        processing: true, shortFeedback: true, candidateAssembly: candidate);
                    if (!release && !siteOnly) NativeScopeDispatch.Enter("companions-fishing-line");
                }
                return 0;
            }
            if(scope=="CompanionFontVisual")
            {
                Directory.CreateDirectory(output);Terraria.Program.SavePath=Path.Combine(Path.GetFullPath(output),"isolated-user");Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context=>{using(var graphics=new ProbeGraphics(content))NativeCompanionFontChecks.Run(context,graphics,output);NativeScopeDispatch.Enter("companions-font");},processing:true,shortFeedback:true,candidateAssembly:Environment.GetEnvironmentVariable("JUEMINGR_FONT_BASELINE_HOST"));return 0;
            }
            if (scope == "CompanionChatHistoricalVisual")
            {
                Terraria.Program.SavePath = Path.Combine(Path.GetFullPath(output), "isolated-user");
                Directory.CreateDirectory(Terraria.Program.SavePath);
                NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                string historical = IsolatedCompanionAiUiCandidate();
                if (historical == null) throw new InvalidOperationException("The historical chat visual check requires an explicit historical Host.");
                NativeQuickItemChecks.Run(context =>
                {
                    using (var graphics = new ProbeGraphics(content)) NativeCompanionChatUiChecks.Draw(context, graphics, output);
                }, processing: true, shortFeedback: true, candidateAssembly: historical);
                return 0;
            }
            if(scope=="CompanionConfigVisual")
            {
                Directory.CreateDirectory(output);Terraria.Program.SavePath=Path.Combine(Path.GetFullPath(output),"isolated-user");Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                string comparison=Environment.GetEnvironmentVariable("JUEMINGR_COMPANION_WORMHOLE_COMPARISON");
                if(comparison!=null && Environment.GetEnvironmentVariable("JUEMINGR_WORKLOAD_SCOPE_CONTEXT")!=null)
                    throw new InvalidOperationException("Explicit configuration comparisons have no formal scope qualification.");
                NativeQuickItemChecks.Run(context =>
                {
                    using (var graphics = new ProbeGraphics(content))
                    {
                        NativeCompanionConfigurationChecks.Run(context, graphics, output);
                    }
                    NativeScopeDispatch.Enter("companions-config");
                }, processing: true, shortFeedback: true, candidateAssembly: comparison); return 0;
            }
            if(scope=="CompanionExitVisual")
            {
                int result=NativeCompanionExitChecks.Run(content,output);
                if(result==0)NativeScopeDispatch.Enter("companions-exit");
                return result;
            }
            if(scope=="CompanionCreationInputVisual")
            {
                Directory.CreateDirectory(output);Terraria.Program.SavePath=Path.Combine(Path.GetFullPath(output),"isolated-user");Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context=>{using(var graphics=new ProbeGraphics(content))NativeCompanionNativeCreationChecks.LiveInput(context,graphics,output);NativeScopeDispatch.Enter("companions-creation-input");},processing:true,shortFeedback:true);return 0;
            }
            if(scope=="CompanionResourceBarsVisual")
            {
                Directory.CreateDirectory(output);Terraria.Program.SavePath=Path.Combine(Path.GetFullPath(output),"isolated-user");Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context=>{using(var graphics=new ProbeGraphics(content))NativeCompanionResourceBarChecks.Run(context,graphics,output);NativeScopeDispatch.Enter("companions-resource-bars");},processing:true,shortFeedback:true);return 0;
            }
            if(scope=="CompanionShowcaseVisual")
            {
                Directory.CreateDirectory(output);Terraria.Program.SavePath=Path.Combine(Path.GetFullPath(output),"isolated-user");Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context=>{using(var graphics=new ProbeGraphics(content))NativeCompanionPetPreviewChecks.Showcase(context,graphics,output);NativeScopeDispatch.Enter("companions-showcase");},processing:true,shortFeedback:true);return 0;
            }
            if(scope=="CompanionNetworkCpu")
            {
                Directory.CreateDirectory(output);Terraria.Program.SavePath=Path.Combine(Path.GetFullPath(output),"isolated-user");Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context=>{NativeCompanionTeamChecks.Run(context);NativeScopeDispatch.Enter("companions-network");},processing:true,shortFeedback:true);return 0;
            }
            if(scope=="CompanionWormholeCpu")
            {
                Directory.CreateDirectory(output);Terraria.Program.SavePath=Path.Combine(Path.GetFullPath(output),"isolated-user");Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                string comparison=Environment.GetEnvironmentVariable("JUEMINGR_COMPANION_WORMHOLE_COMPARISON");
                if(comparison!=null && Environment.GetEnvironmentVariable("JUEMINGR_WORKLOAD_SCOPE_CONTEXT")!=null)
                    throw new InvalidOperationException("Explicit wormhole comparisons have no formal scope qualification.");
                NativeQuickItemChecks.Run(context=>{NativeCompanionWormholeChecks.Run(context);NativeScopeDispatch.Enter("companions-wormhole");},
                    processing:true,shortFeedback:true,candidateAssembly:comparison);return 0;
            }
            if(scope=="CompanionPasswordCpu" || scope=="CompanionSuppliesCpu" || scope=="CompanionObservationCombatCpu")
            {
                string comparison=scope=="CompanionObservationCombatCpu" ? Environment.GetEnvironmentVariable("JUEMINGR_COMBAT_GEOMETRY_CANDIDATE") :
                    scope=="CompanionSuppliesCpu" ? Environment.GetEnvironmentVariable("JUEMINGR_COMPANION_SITE_COMPARISON") : null;
                if(comparison!=null && Environment.GetEnvironmentVariable("JUEMINGR_WORKLOAD_SCOPE_CONTEXT")!=null)
                    throw new InvalidOperationException("Explicit companion comparisons have no formal scope qualification.");
                Directory.CreateDirectory(output);
                Terraria.Program.SavePath=Path.Combine(Path.GetFullPath(output),"isolated-user-"+Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context=>{
                    if(scope=="CompanionPasswordCpu"){NativeCompanionPasswordChecks.Run(context);NativeScopeDispatch.Enter("companions-password");}
                    else if(scope=="CompanionSuppliesCpu"){NativeCompanionSupplyChecks.Run(context);NativeScopeDispatch.Enter("companions-supplies");}
                    else {NativeCompanionChecks.RunObservationCombat(context);NativeScopeDispatch.Enter("companions-observation-combat");}
                },processing:true,shortFeedback:true,candidateAssembly:comparison);return 0;
            }
            if(scope=="CompanionSessionCpu")
            {
                Directory.CreateDirectory(output);Terraria.Program.SavePath=Path.Combine(Path.GetFullPath(output),"isolated-user");Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context=>{NativeCompanionSessionChecks.Run(context);NativeScopeDispatch.Enter("companions-session");},processing:true,shortFeedback:true);return 0;
            }
            if (scope == "CompanionPathLineVisual")
            {
                Directory.CreateDirectory(output);
                Terraria.Program.SavePath = Path.Combine(Path.GetFullPath(output), "isolated-user");
                Directory.CreateDirectory(Terraria.Program.SavePath);
                NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context =>
                {
                    NativeCombatAimChecks.Initialize();
                    NativeCombatLiveContextChecks.InitializeMount();
                    using (var graphics = new ProbeGraphics(content))
                        NativeCompanionVerticalFollowChecks.Run(context, visual: (host, profiles, human) =>
                            NativeCompanionVerticalFollowChecks.PathLine(context, host, profiles, human, graphics, output));
                    NativeScopeDispatch.Enter("companions-path-line");
                }, processing: true, shortFeedback: true);
                return 0;
            }
            if(scope=="CompanionInstinctCpu")
            {
                Directory.CreateDirectory(output);Terraria.Program.SavePath=Path.Combine(Path.GetFullPath(output),"isolated-user");Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context=>{NativeCombatAimChecks.Initialize();NativeCombatLiveContextChecks.InitializeMount();NativeCompanionInstinctChecks.Run(context);NativeScopeDispatch.Enter("companions-instinct");},processing:true,shortFeedback:true);return 0;
            }
            if(scope=="CompanionPredictCpu")
            {
                Directory.CreateDirectory(output);Terraria.Program.SavePath=Path.Combine(Path.GetFullPath(output),"isolated-user");Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context=>{NativeCombatAimChecks.Initialize();NativeCombatLiveContextChecks.InitializeMount();NativeCompanionMotionForecastChecks.Run(context);NativeScopeDispatch.Enter("companions-predict");},processing:true,shortFeedback:true);return 0;
            }
            if(scope=="CompanionNavigationCpu" || scope=="CompanionNavigationDiagnostic" ||
                scope=="CompanionNavigationSafetyCpu" || scope=="CompanionNavigationAbilitiesCpu")
            {
                Directory.CreateDirectory(output);Terraria.Program.SavePath=Path.Combine(Path.GetFullPath(output),"isolated-user");Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                string comparison = Environment.GetEnvironmentVariable("JUEMINGR_COMPANION_NAV_COMPARISON");
                if (scope != "CompanionNavigationDiagnostic" && comparison != null ||
                    scope != "CompanionNavigationCpu" &&
                    Environment.GetEnvironmentVariable("JUEMINGR_WORKLOAD_SCOPE_CONTEXT") != null)
                    throw new InvalidOperationException("Explicit navigation comparisons have no formal scope qualification.");
                NativeQuickItemChecks.Run(context=>{
                    NativeCombatAimChecks.Initialize();
                    NativeCombatLiveContextChecks.InitializeMount();
                    if (scope == "CompanionNavigationAbilitiesCpu")
                    {
                        NativeCompanionVerticalFollowChecks.Run(context, "abilities");
                        return;
                    }
                    if (scope == "CompanionNavigationSafetyCpu")
                    {
                        NativeCompanionVerticalFollowChecks.Run(context, "nav-safety");
                        return;
                    }
                    // A full historical comparison executes the same groups
                    // without entering the current product's workload leaf.
                    bool diagnostic = scope == "CompanionNavigationDiagnostic";
                    if (diagnostic && Environment.GetEnvironmentVariable("JUEMINGR_COMPANION_NAV_FOCUS") != "all")
                    {
                        var host = NativeInformationChecks.Get(context, "Companions");
                        bool historical = host.GetType().Assembly.GetType("JueMingR.TerrariaHost.Companions.CompanionNavigator") == null;
                        string focus = Environment.GetEnvironmentVariable("JUEMINGR_COMPANION_NAV_FOCUS");
                        if (!historical && focus == "instinct")
                            NativeCompanionInstinctChecks.Run(context);
                        else if (!historical && (focus == "integration" || focus == "planned" || focus == "tail" || focus == "dynamic" ||
                            focus == "doors" || focus == "hooks" || focus == "wired"))
                            NativeCompanionNavigationChecks.Run(context, focus);
                        else
                            // Keep the actual selection list in one place. An
                            // unknown name must not run the default room instead.
                            NativeCompanionVerticalFollowChecks.Run(context,
                                historical || string.IsNullOrEmpty(focus) ? "moving-room" : focus, historical);
                        return;
                    }
                    // Integration owns a fresh actor and world. A failed
                    // vertical case must neither hide it nor sign a PASS.
                    Exception verticalFailure = null;
                    try { NativeCompanionVerticalFollowChecks.Run(context); }
                    catch (Exception failure) when (NativeCompanionVerticalFollowChecks.CaseFailure(failure))
                    {
                        Console.WriteLine("NAV VERTICAL FAILED: " + failure);
                        verticalFailure = failure;
                    }
                    try { NativeCompanionNavigationChecks.Run(context); }
                    catch (Exception failure) when (verticalFailure != null)
                    { throw new AggregateException(verticalFailure, failure); }
                    if (verticalFailure != null)
                        System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(verticalFailure).Throw();
                    if (!diagnostic) NativeScopeDispatch.Enter("companions-navigation");},processing:true,shortFeedback:true,
                    candidateAssembly:comparison);return 0;
            }
            if(scope=="CompanionItemsCpu")
            {
                Directory.CreateDirectory(output);Terraria.Program.SavePath=Path.Combine(Path.GetFullPath(output),"isolated-user");Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context=>{NativeCompanionItemGestureChecks.Run(context);NativeScopeDispatch.Enter("companions-items");},processing:true,shortFeedback:true);return 0;
            }
            if(scope=="CompanionCreationCpu")
            {
                Directory.CreateDirectory(output);Terraria.Program.SavePath=Path.Combine(Path.GetFullPath(output),"isolated-user");Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context=>{NativeCompanionCreationChecks.Run(context,output);NativeScopeDispatch.Enter("companions-creation");},processing:true,shortFeedback:true);return 0;
            }
            if(scope=="CompanionVisual")
            {
                Directory.CreateDirectory(output);Terraria.Program.SavePath=Path.Combine(Path.GetFullPath(output),"isolated-user");Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context=>{NativeCompanionCreationChecks.VoicePreview(NativeInformationChecks.Get(context,"Companions"));NativeCompanionCreationChecks.StoredMaxima(NativeInformationChecks.Get(context,"Companions"),output);using(var graphics=new ProbeGraphics(content)){NativeCompanionUiChecks.FullInput(context,graphics,output);NativeCompanionSessionChecks.Journey(context,graphics);}NativeScopeDispatch.Enter("companions-ui");},processing:true,shortFeedback:true);return 0;
            }
            if(scope=="CompanionCpu")
            {
                Directory.CreateDirectory(output);Terraria.Program.SavePath=Path.Combine(Path.GetFullPath(output),"isolated-user");Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context=>{NativeCompanionChecks.Run(context);NativeScopeDispatch.Enter("companions-cpu");},processing:true,shortFeedback:true);return 0;
            }
            if(scope=="AfkOuterBackground")
            {int result=NativeAfkOuterBackgroundChecks.Run(content,output);if(result==0)NativeScopeDispatch.Enter("afk-outer-background");return result;}
            if(scope=="FishingBackgroundRecoveryCpu")
            {
                Directory.CreateDirectory(output);Terraria.Program.SavePath=Path.Combine(Path.GetFullPath(output),"isolated-user");Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context=>{NativeFishingChecks.BackgroundRecovery(context);NativeScopeDispatch.Enter("fishing-background-recovery");},processing:true,shortFeedback:true,candidateAssembly:Environment.GetEnvironmentVariable("JUEMINGR_COMBAT_GEOMETRY_CANDIDATE"));return 0;
            }
            if(scope=="InventoryStackingCpu")
            {
                Directory.CreateDirectory(output);Terraria.Program.SavePath=Path.Combine(Path.GetFullPath(output),"isolated-user");Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context=>{NativeInventoryStackingChecks.Run(context);NativeScopeDispatch.Enter("inventory-stacking");},processing:true,shortFeedback:true,candidateAssembly:Environment.GetEnvironmentVariable("JUEMINGR_COMBAT_GEOMETRY_CANDIDATE"));return 0;
            }
            if(scope=="CoinConsumersCpu")
            {
                Directory.CreateDirectory(output);Terraria.Program.SavePath=Path.Combine(Path.GetFullPath(output),"isolated-user");Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context=>{NativeCoinChecks.RunConsumers(context);NativeScopeDispatch.Enter("coin-consumers");},coins:true,candidateAssembly:Environment.GetEnvironmentVariable("JUEMINGR_COMBAT_GEOMETRY_CANDIDATE"));return 0;
            }
            if(scope=="CoinContinuationCpu")
            {
                Directory.CreateDirectory(output);Terraria.Program.SavePath=Path.Combine(Path.GetFullPath(output),"isolated-user");Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context=>{
                    var host=NativeInformationChecks.Get(context,"CoinDeposit");
                    var settings=(JueMingR.Features.CoinDeposit.CoinSettings)NativeInformationChecks.Get(host,"Settings");
                    NativeQuickItemChecks.Until(()=>{NativeInformationChecks.Call(host,"Poll");return settings.Loaded;});settings.Set(true);
                    NativeQuickItemChecks.Until(()=>{NativeInformationChecks.Call(host,"Poll");return !settings.Busy;});
                    NativeCoinContinuationChecks.Run(context,host);NativeScopeDispatch.Enter("coin-continuation");
                },coins:true,shortFeedback:true,candidateAssembly:Environment.GetEnvironmentVariable("JUEMINGR_COMBAT_GEOMETRY_CANDIDATE"));return 0;
            }
            if(scope=="AfkModeBackgroundCpu" || scope=="AfkModeCpu" || scope=="AfkModeBorrowCpu" || scope=="AfkModeCompletionCpu" || scope=="AfkModeVisual")
            {
                Directory.CreateDirectory(output);Terraria.Program.SavePath=Path.Combine(Path.GetFullPath(output),"isolated-user");Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context=>{
                    if(scope=="AfkModeCpu" || scope=="AfkModeCompletionCpu") NativeInstrumentPitchChecks.Run(context);
                    if(scope=="AfkModeVisual")
                    {
                        using(var graphics=new ProbeGraphics(content))
                        {
                            NativeAfkUiChecks.Run(context,graphics,output);
                            NativeInstrumentGuideVisualChecks.Run(context,graphics,output);
                            NativeInstrumentPanelChecks.Visual(context,graphics,output);
                        }
                    }
                    else NativeAfkModeChecks.Run(context,scope=="AfkModeBackgroundCpu"?"background":scope=="AfkModeBorrowCpu"?"borrow":scope=="AfkModeCompletionCpu"?"completion":"all");
                    if(scope=="AfkModeCpu" || scope=="AfkModeCompletionCpu")
                    {
                        NativeInstrumentLibraryChecks.Run(context);
                        NativeInstrumentUseChecks.Run(context);
                    }
                    NativeScopeDispatch.Enter(scope=="AfkModeBackgroundCpu"?"afk-background":scope=="AfkModeVisual"?"afk-ui":scope=="AfkModeBorrowCpu"?"afk-borrow":scope=="AfkModeCompletionCpu"?"afk-completion":"afk-mode");
                },processing:true,shortFeedback:true,candidateAssembly:Environment.GetEnvironmentVariable("JUEMINGR_COMBAT_GEOMETRY_CANDIDATE"));return 0;
            }
            if(scope=="BlueprintImportedMaterialsCpu" || scope=="BlueprintImportedMaterialsVisual")
            {
                Directory.CreateDirectory(output);Terraria.Program.SavePath=Path.Combine(Path.GetFullPath(output),"isolated-user");Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context=>{
                    if(scope=="BlueprintImportedMaterialsVisual")using(var graphics=new ProbeGraphics(content))NativeBlueprintImportedMaterialsChecks.Run(context,graphics,output);
                    else NativeBlueprintImportedMaterialsChecks.Run(context);
                    NativeScopeDispatch.Enter(scope=="BlueprintImportedMaterialsVisual"?"blueprint-imported-materials-visual":"blueprint-imported-materials-cpu");
                },processing:true,shortFeedback:true,candidateAssembly:Environment.GetEnvironmentVariable("JUEMINGR_COMBAT_GEOMETRY_CANDIDATE"));return 0;
            }
            if (scope == "ViewZoomControlDraw") return NativeViewOriginalChecks.Run(content, output, zoomControl: true);
            if (scope == "ViewZoomControlCpu" || scope == "ViewZoomControlVisual")
            {
                Directory.CreateDirectory(output); Terraria.Program.SavePath = Path.Combine(Path.GetFullPath(output), "isolated-user");
                Directory.CreateDirectory(Terraria.Program.SavePath); NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context => {
                    NativeScopeDispatch.Enter(scope == "ViewZoomControlCpu" ? "view-zoom-control-cpu" : "view-zoom-control-visual");
                    if (scope == "ViewZoomControlCpu") NativeViewZoomControlChecks.Cpu(context);
                    else using (var graphics = new ProbeGraphics(content)) NativeViewZoomControlChecks.Visual(context, graphics, output);
                }, processing: true, shortFeedback: true, candidateAssembly: Environment.GetEnvironmentVariable("JUEMINGR_COMBAT_GEOMETRY_CANDIDATE"));
                return 0;
            }
            if(scope=="RuntimeFailureCpu" || scope=="RuntimeFailureActiveCpu" || scope=="JourneyCloseCpu")
            {
                Directory.CreateDirectory(output);Terraria.Program.SavePath=Path.Combine(Path.GetTempPath(),"JMR-reviewed-runtime-"+Guid.NewGuid().ToString("N").Substring(0,10));Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                string candidate=Environment.GetEnvironmentVariable("JUEMINGR_COMBAT_GEOMETRY_CANDIDATE");
                if(scope=="RuntimeFailureCpu")NativeQuickItemChecks.Run(processing:true,shortFeedback:true,candidateAssembly:candidate,initializeRuntime:context=>{NativeScopeDispatch.Enter("runtime-failure-initial");NativeRuntimeFailureChecks.RunInitial(context);});
                else NativeQuickItemChecks.Run(context=>{NativeScopeDispatch.Enter(scope=="RuntimeFailureActiveCpu"?"runtime-failure-active":"journey-close");if(scope=="RuntimeFailureActiveCpu")NativeRuntimeFailureChecks.RunActive(context);else NativeJourneyCloseAdmissionChecks.Run(context);},processing:true,shortFeedback:true,candidateAssembly:candidate);
                return 0;
            }
            if(scope=="RuntimeFailureToolsCpu" || scope=="RuntimeFailureQuickCpu" || scope=="RuntimeFailureLoansCpu" || scope=="RuntimeFailureWorldCpu")
            {
                Directory.CreateDirectory(output);Terraria.Program.SavePath=Path.Combine(Path.GetTempPath(),"JMR-reviewed-returns-"+Guid.NewGuid().ToString("N").Substring(0,10));Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                string candidate=Environment.GetEnvironmentVariable("JUEMINGR_COMBAT_GEOMETRY_CANDIDATE");
                Action<object> check=scope=="RuntimeFailureToolsCpu"?(Action<object>)NativeRuntimeFailureReturnChecks.ToolsSelection:scope=="RuntimeFailureQuickCpu"?(Action<object>)NativeRuntimeFailureReturnChecks.QuickSelection:scope=="RuntimeFailureLoansCpu"?(Action<object>)NativeRuntimeFailureReturnChecks.SameIdentityLoans:NativeRuntimeFailureReturnChecks.ChangedWorldLoan;
                // Each common-fault scene has its own process and composition;
                // entering one cannot pre-sign another terminal responsibility.
                string leaf=scope=="RuntimeFailureToolsCpu"?"runtime-failure-tools":scope=="RuntimeFailureQuickCpu"?"runtime-failure-quick":scope=="RuntimeFailureLoansCpu"?"runtime-failure-loans":"runtime-failure-world";
                NativeQuickItemChecks.Run(context=>{NativeScopeDispatch.Enter(leaf);check(context);},processing:true,shortFeedback:true,candidateAssembly:candidate);return 0;
            }
            if(scope=="RuntimeFailureBuildCpu" || scope=="RuntimeFailureBuildManualCpu" || scope=="RuntimeFailureBuildWorldCpu" || scope=="RuntimeFailureBuildReceiptCpu" || scope=="RuntimeFailureBuildSelectionCpu" || scope=="RuntimeFailureBuildScrollCpu" || scope=="RuntimeFailureBuildUsingSelectionCpu" || scope=="RuntimeFailureBuildUsingScrollCpu")
            {
                Directory.CreateDirectory(output);Terraria.Program.SavePath=Path.Combine(Path.GetTempPath(),"JMR-reviewed-build-return-"+Guid.NewGuid().ToString("N").Substring(0,10));Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                string leaf=scope=="RuntimeFailureBuildUsingSelectionCpu"?"runtime-failure-build-using-selection":scope=="RuntimeFailureBuildUsingScrollCpu"?"runtime-failure-build-using-scroll":scope=="RuntimeFailureBuildSelectionCpu"?"runtime-failure-build-selection":scope=="RuntimeFailureBuildScrollCpu"?"runtime-failure-build-scroll":scope=="RuntimeFailureBuildReceiptCpu"?"runtime-failure-build-receipt":scope=="RuntimeFailureBuildManualCpu"?"runtime-failure-build-manual":scope=="RuntimeFailureBuildWorldCpu"?"runtime-failure-build-world":"runtime-failure-build";
                NativeQuickItemChecks.Run(context=>{NativeScopeDispatch.Enter(leaf);if(scope=="RuntimeFailureBuildReceiptCpu")NativeBlueprintBuildChecks.RunCommonFailureBuildReceipt(context);else NativeBlueprintBuildChecks.RunCommonFailureBuild(context,replaceWorld:scope=="RuntimeFailureBuildWorldCpu",manualTakeover:scope=="RuntimeFailureBuildManualCpu",selectionTakeover:scope=="RuntimeFailureBuildUsingSelectionCpu"?3:scope=="RuntimeFailureBuildUsingScrollCpu"?4:scope=="RuntimeFailureBuildSelectionCpu"?1:scope=="RuntimeFailureBuildScrollCpu"?2:0);},processing:true,shortFeedback:true,candidateAssembly:Environment.GetEnvironmentVariable("JUEMINGR_COMBAT_GEOMETRY_CANDIDATE"));return 0;
            }
            if (scope == "TargetGestureOriginal") return NativeViewOriginalChecks.Run(content, output, targets: true);
            if (scope == "TargetGestureDiagnostic" || scope == "TargetGestureDiagnosticCandidate")
            {
                // Main's native static data requires Program.SavePath even
                // without constructing a Game; keep it in this owned output.
                Terraria.Program.SavePath = Path.Combine(Path.GetFullPath(output), "isolated-user");
                Directory.CreateDirectory(Terraria.Program.SavePath);
                if (scope == "TargetGestureDiagnosticCandidate") NativeTargetDiagnosticChecks.Run(output, allowCandidate: true);
                else NativeTargetDiagnosticChecks.Run(output, allowCandidate: false);
                return 0;
            }
            if(scope=="WorldGenPreviewVisual")
            {
                Directory.CreateDirectory(output); Terraria.Program.SavePath=Path.Combine(Path.GetFullPath(output),"isolated-user"); Directory.CreateDirectory(Terraria.Program.SavePath); NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context => NativeWorldGenPreviewVisualChecks.Run(context, content, output), processing:true, shortFeedback:true); return 0;
            }
            if(scope=="WorldGenPreviewCpu")
            {
                Directory.CreateDirectory(output); Terraria.Program.SavePath=Path.Combine(Path.GetFullPath(output),"isolated-user"); Directory.CreateDirectory(Terraria.Program.SavePath); NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context => NativeWorldGenPreviewChecks.Run(context, output), processing:true, shortFeedback:true); return 0;
            }
            if(scope=="BlueprintNearQueueCpu")
            {
                Directory.CreateDirectory(output);Terraria.Program.SavePath=Path.Combine(Path.GetFullPath(output),"isolated-user");Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context=>{NativeBlueprintBuildChecks.RunNearQueue(context);NativeScopeDispatch.Enter("blueprint-near-queue");},processing:true,shortFeedback:true,candidateAssembly:Environment.GetEnvironmentVariable("JUEMINGR_COMBAT_GEOMETRY_CANDIDATE"));return 0;
            }
            if(scope=="BlueprintSubstitutionVisual")
            {
                Directory.CreateDirectory(output);Terraria.Program.SavePath=Path.Combine(Path.GetFullPath(output),"isolated-user");Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context=>{using(var graphics=new ProbeGraphics(content)){NativeBlueprintSubstitutionUiChecks.Visual(context,graphics,output);}},processing:true,shortFeedback:true);return 0;
            }
            if(scope=="BlueprintSubstitutionLifecycleCpu")
            {
                Directory.CreateDirectory(output);Terraria.Program.SavePath=Path.Combine(Path.GetFullPath(output),"isolated-user");Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context=>{NativeBlueprintWorldMatchChecks.InitializeMetadata();NativeBlueprintSubstitutionLifecycleChecks.Run(context);},processing:true,shortFeedback:true);return 0;
            }
            if(scope=="BlueprintSubstitutionCpu")
            {
                Directory.CreateDirectory(output);Terraria.Program.SavePath=Path.Combine(Path.GetFullPath(output),"isolated-user");Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context=>
                {
                    NativeBlueprintWorldMatchChecks.InitializeMetadata();
                    Exception first=null;
                    try { NativeBlueprintSubstitutionUiChecks.Run(context); }
                    catch(Exception error) { Console.Error.WriteLine("SUBSTITUTION UI: "+error);first=error; }
                    try { NativeBlueprintSubstitutionLifecycleChecks.Run(context); }
                    catch(Exception error) { Console.Error.WriteLine("SUBSTITUTION LIFECYCLE: "+error);if(first==null)first=error; }
                    try { NativeBlueprintBuildChecks.RunConstruction(context,false,"Substitution"); }
                    catch(Exception error) { Console.Error.WriteLine("SUBSTITUTION BUILD: "+error);if(first==null)first=error; }
                    if(first!=null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(first).Throw();
                },processing:true,shortFeedback:true);return 0;
            }
            if(scope=="BlueprintMirrorTrimVisual")
            {
                Directory.CreateDirectory(output);Terraria.Program.SavePath=Path.Combine(Path.GetFullPath(output),"isolated-user");Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context=>{using(var graphics=new ProbeGraphics(content)){NativeBlueprintMirrorTrimVisualChecks.Run(context,graphics,output);NativeBlueprintChecks.Visual(context,graphics,output);}},processing:true,shortFeedback:true);return 0;
            }
            if(scope=="BlueprintChristmasTreeCpu")
            {
                Directory.CreateDirectory(output); Terraria.Program.SavePath=Path.Combine(Path.GetFullPath(output),"isolated-user");
                Directory.CreateDirectory(Terraria.Program.SavePath); NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context =>
                {
                    NativeBlueprintMirrorProfileChecks.ChristmasTreeRoundTrip(context);
                    NativeBlueprintBuildChecks.RunConstruction(context, family:"ChristmasTree");
                    NativeScopeDispatch.Enter("blueprint-christmas-tree");
                }, processing:true, shortFeedback:true, candidateAssembly:Environment.GetEnvironmentVariable("JUEMINGR_COMBAT_GEOMETRY_CANDIDATE"));
                return 0;
            }
            if(scope=="BlueprintMirrorTrimCpu")
            {
                string comparison = Environment.GetEnvironmentVariable("JUEMINGR_BLUEPRINT_PROJECTION_COMPARISON");
                if (comparison != null && Environment.GetEnvironmentVariable("JUEMINGR_WORKLOAD_SCOPE_CONTEXT") != null)
                    throw new InvalidOperationException("The formal projection scope requires its prepared Host.");
                Directory.CreateDirectory(output);Terraria.Program.SavePath=Path.Combine(Path.GetFullPath(output),"isolated-user");Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context=>
                {
                    NativeBlueprintWorldMatchChecks.InitializeMetadata();
                    NativeBlueprintMirrorProfileChecks.Run(context);
                    NativeBlueprintMirrorTrimUiChecks.Run(context);
                    NativeBlueprintMirrorTrimChecks.Run(context);
                    NativeBlueprintTrimAccumulationChecks.Run(context);
                    NativeBlueprintTrimInputChecks.Run(context);
                    NativeBlueprintMemberBatchChecks.Run(context);
                    NativeBlueprintMirrorWaitChecks.Run(context);
                    NativeBlueprintMirrorConsumerChecks.Run(context);
                },processing:true,shortFeedback:true,candidateAssembly:comparison);return 0;
            }
            if(scope=="BlueprintHoikCpu" || scope=="BlueprintHoikSubstitutionCpu")
            {
                Directory.CreateDirectory(output);Terraria.Program.SavePath=Path.Combine(Path.GetFullPath(output),"isolated-user");Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context=>{NativeBlueprintBuildChecks.RunConstruction(context,family:scope=="BlueprintHoikCpu"?"Hoik":"HoikSubstitution");NativeScopeDispatch.Enter(scope=="BlueprintHoikCpu"?"blueprint-hoik":"blueprint-hoik-substitution");},processing:true,shortFeedback:true,candidateAssembly:Environment.GetEnvironmentVariable("JUEMINGR_COMBAT_GEOMETRY_CANDIDATE"));return 0;
            }
            if(scope=="BlueprintStructureCpu" || scope=="BlueprintPayloadCpu" || scope=="BlueprintSupplyContinuationCpu" || scope=="BlueprintSupplyPresentationCpu" || scope=="BlueprintSmartPlatformCpu" || scope=="BlueprintActuatorNetworkCpu" || scope=="BlueprintSupplySmartWiringCpu" || scope=="BlueprintConstructionCpu" || scope=="BlueprintPreparationCpu" || scope=="BlueprintAppearanceCpu" || scope=="BlueprintWiringCpu" || scope=="BlueprintSpecialCpu")
            {
                Directory.CreateDirectory(output);Terraria.Program.SavePath=Path.Combine(Path.GetFullPath(output),"isolated-user");Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                string family=scope=="BlueprintStructureCpu"?"Structure":scope=="BlueprintPayloadCpu"?"Payload":scope=="BlueprintSupplyContinuationCpu"?"SupplyRepair":scope=="BlueprintSupplyPresentationCpu"?"SupplyPresentation":scope=="BlueprintSmartPlatformCpu"?"SmartPlatform":scope=="BlueprintActuatorNetworkCpu"?"ActuatorNetwork":scope=="BlueprintSupplySmartWiringCpu"?"SupplySmartWiring":scope=="BlueprintAppearanceCpu"?"Appearance":scope=="BlueprintWiringCpu"?"Wiring":scope=="BlueprintSpecialCpu"?"Special":null;
                NativeQuickItemChecks.Run(context=>{if(scope=="BlueprintPayloadCpu")NativeBlueprintHelperImportChecks.Run(context);NativeBlueprintBuildChecks.RunConstruction(context,scope=="BlueprintPreparationCpu",family);if(scope=="BlueprintStructureCpu")NativeScopeDispatch.Enter("blueprint-structure");if(scope=="BlueprintPayloadCpu")NativeScopeDispatch.Enter("blueprint-payload");if(scope=="BlueprintSupplyContinuationCpu")NativeScopeDispatch.Enter("blueprint-supply-continuation");},processing:true,shortFeedback:true);return 0;
            }
            if (scope == "BlueprintMaterialsAutomationVisual")
            {
                Directory.CreateDirectory(output); Terraria.Program.SavePath = Path.Combine(Path.GetFullPath(output), "isolated-user"); Directory.CreateDirectory(Terraria.Program.SavePath); NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context => { using (var graphics = new ProbeGraphics(content)) { NativeToolExecutionChecks.Initialize(context, graphics); NativeToolsIntegrationChecks.Visual(context, graphics, true); } }, processing: true, shortFeedback: true); return 0;
            }
            if (scope == "ItemsConsumerVisual")
            {
                Directory.CreateDirectory(output); Terraria.Program.SavePath = Path.Combine(Path.GetFullPath(output), "isolated-user"); Directory.CreateDirectory(Terraria.Program.SavePath); NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context => { using (var graphics = new ProbeGraphics(content)) NativePageCompositionChecks.ItemsVisual(context, graphics, output); }, processing: true, shortFeedback: true); return 0;
            }
            if (scope == "BlueprintOriginal") return NativeViewOriginalChecks.Run(content, output, blueprint: true);
            if (scope == "BlueprintQualificationCpu")
            {
                Directory.CreateDirectory(output); Terraria.Program.SavePath = Path.Combine(Path.GetFullPath(output), "isolated-user"); Directory.CreateDirectory(Terraria.Program.SavePath); NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context=>{NativeBlueprintQualificationChecks.Run(context);NativeScopeDispatch.Enter("blueprint-qualification");}, processing:true,shortFeedback:true);return 0;
            }
            if (scope == "BlueprintColdHandoffDiagnostic")
            {
                Directory.CreateDirectory(output); Terraria.Program.SavePath=Path.Combine(Path.GetFullPath(output),"isolated-user"); Directory.CreateDirectory(Terraria.Program.SavePath); NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context=>NativeBlueprintBuildChecks.Run(context,coldHandoffOnly:true),processing:true,shortFeedback:true,candidateAssembly:Environment.GetEnvironmentVariable("JUEMINGR_COMBAT_GEOMETRY_CANDIDATE")); return 0;
            }
            if (scope == "BlueprintSupplyBaselineDiagnostic")
            {
                Directory.CreateDirectory(output);Terraria.Program.SavePath=Path.Combine(Path.GetFullPath(output),"isolated-user");Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                // Fresh ordinary scenes only: a historical Host cannot execute
                // the new conversion ABI, nor inherit a failed receipt from it.
                NativeQuickItemChecks.Run(context=>NativeBlueprintBuildChecks.RunConstruction(context,family:"SupplyBaseline"),processing:true,shortFeedback:true,candidateAssembly:Environment.GetEnvironmentVariable("JUEMINGR_COMBAT_GEOMETRY_CANDIDATE"));return 0;
            }
            if (scope == "BlueprintBuildCadenceCpu")
            {
                Directory.CreateDirectory(output); Terraria.Program.SavePath = Path.Combine(Path.GetFullPath(output), "isolated-user"); Directory.CreateDirectory(Terraria.Program.SavePath); NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context=>NativeBlueprintBuildChecks.Run(context,true,true), processing:true,shortFeedback:true);return 0;
            }
            if (scope == "BlueprintBuildThroughputCpu")
            {
                Directory.CreateDirectory(output); Terraria.Program.SavePath = Path.Combine(Path.GetFullPath(output), "isolated-user"); Directory.CreateDirectory(Terraria.Program.SavePath); NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context=>NativeBlueprintBuildChecks.Run(context,true), processing:true,shortFeedback:true);return 0;
            }
            if (scope == "BlueprintPersistenceCpu")
            {
                Directory.CreateDirectory(output); Terraria.Program.SavePath = Path.Combine(Path.GetFullPath(output), "isolated-user"); Directory.CreateDirectory(Terraria.Program.SavePath); NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context =>
                {
                    NativeBlueprintPersistenceChecks.Run(context);
                    NativeScopeDispatch.Enter("blueprint-persistence");
                }, processing:true,shortFeedback:true,candidateAssembly:Environment.GetEnvironmentVariable("JUEMINGR_COMBAT_GEOMETRY_CANDIDATE"));return 0;
            }
            if (scope == "BlueprintBuildCpu")
            {
                Directory.CreateDirectory(output); Terraria.Program.SavePath = Path.Combine(Path.GetFullPath(output), "isolated-user"); Directory.CreateDirectory(Terraria.Program.SavePath); NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context=>NativeBlueprintBuildChecks.Run(context), processing: true, shortFeedback: true); return 0;
            }
            if (scope == "BlueprintBuildContextCpu")
            {
                // Cumulative native-state diagnosis, without the unrelated
                // dense projection matrix. This is edit feedback only.
                Directory.CreateDirectory(output); Terraria.Program.SavePath = Path.Combine(Path.GetFullPath(output), "isolated-user"); Directory.CreateDirectory(Terraria.Program.SavePath); NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context =>
                {
                    NativeBlueprintWorldMatchChecks.InitializeMetadata();
                    Exception first = null;
                    Action<string, Action<object>> check = (name, body) =>
                    {
                        bool before = Terraria.WorldGen.destroyObject;
                        try { body(context); }
                        catch (Exception error) { Console.Error.WriteLine("BLUEPRINT CONTEXT " + name + ": " + error); if (first == null) first = error; }
                        finally { Console.WriteLine("BLUEPRINT CONTEXT " + name + " destroyObject=" + before + "->" + Terraria.WorldGen.destroyObject); }
                    };
                    using (NativeBlueprintWorldChangeChecks.ObserveFrameFaults()) check("world changes", NativeBlueprintWorldChangeChecks.Run);
                    check("match semantics", NativeBlueprintWorldMatchSemanticChecks.Run);
                    check("actual native construction", c=>NativeBlueprintBuildChecks.Run(c));
                    if (first != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(first).Throw();
                }, processing: true, shortFeedback: true); return 0;
            }
            if (scope == "BlueprintWorldMatchCpu")
            {
                // Narrow edit feedback for this existing real Host owner.
                // The formal BlueprintCpu plan still executes every sibling.
                Directory.CreateDirectory(output); Terraria.Program.SavePath = Path.Combine(Path.GetFullPath(output), "isolated-user"); Directory.CreateDirectory(Terraria.Program.SavePath); NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context => NativeBlueprintWorldMatchChecks.Run(context), processing: true, shortFeedback: true); return 0;
            }
            if (scope == "BlueprintInput")
            {
                Directory.CreateDirectory(output); Terraria.Program.SavePath = Path.Combine(Path.GetFullPath(output), "isolated-user"); Directory.CreateDirectory(Terraria.Program.SavePath); NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context => { NativeBlueprintInputRecoveryChecks.Cpu(context); NativeBlueprintSubstitutionUiChecks.Run(context); using (var graphics = new ProbeGraphics(content)) { NativeBlueprintInputContinuityChecks.Run(context, graphics); NativeBlueprintMaterialsUiChecks.Input(context, graphics); NativeBlueprintMirrorTrimVisualChecks.Run(context,graphics,output); NativeBlueprintSubstitutionUiChecks.Visual(context,graphics,output); } }, processing: true, shortFeedback: true, candidateAssembly: Environment.GetEnvironmentVariable("JUEMINGR_INPUT_BOUNDARY_CANDIDATE")); return 0;
            }
            if (scope == "BlueprintMaterialsInput" || scope == "BlueprintMaterialsVisual")
            {
                // Feedback for the common material view uses the same actual
                // composition/resources. It does not replace the complete
                // BlueprintInput/Visual consumers or create named evidence.
                Directory.CreateDirectory(output); Terraria.Program.SavePath = Path.Combine(Path.GetFullPath(output), "isolated-user"); Directory.CreateDirectory(Terraria.Program.SavePath); NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context =>
                {
                    using (var graphics = new ProbeGraphics(content))
                        if (scope == "BlueprintMaterialsVisual") NativeBlueprintMaterialsUiChecks.Visual(context, graphics, output);
                        else NativeBlueprintMaterialsUiChecks.Input(context, graphics);
                }, processing: true, shortFeedback: true); return 0;
            }
            if (scope == "BlueprintExchangeVisual")
            {
                Directory.CreateDirectory(output); Terraria.Program.SavePath = Path.Combine(Path.GetFullPath(output), "isolated-user"); Directory.CreateDirectory(Terraria.Program.SavePath); NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context =>
                {
                    using (var graphics = new ProbeGraphics(content))
                    {
                        NativeBlueprintExchangeLifecycleChecks.Visual(context, graphics, output);
                        NativeBlueprintPlacedListChecks.Visual(context, graphics, output);
                    }
                }, processing: true, shortFeedback: true); return 0;
            }
            if (scope == "BlueprintVisual")
            {
                Directory.CreateDirectory(output); Terraria.Program.SavePath = Path.Combine(Path.GetFullPath(output), "isolated-user"); Directory.CreateDirectory(Terraria.Program.SavePath); NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context =>
                {
                    Exception first = null;
                    Action<string, Action> check = (name, body) =>
                    {
                        try { body(); }
                        catch (Exception error) { Console.Error.WriteLine("BLUEPRINT VISUAL " + name + ": " + error); if (first == null) first = error; }
                    };
                    check("capture content", () => NativeBlueprintCaptureContentChecks.Run(context));
                    using (var graphics = new ProbeGraphics(content))
                    {
                        check("capture", () => NativeBlueprintChecks.Visual(context, graphics, output));
                        check("library", () => NativeBlueprintLibraryVisualChecks.Run(context, graphics, output));
                        check("projection", () => NativeBlueprintProjectionVisualChecks.Run(context, graphics, output));
                        check("mirror/trim",()=>NativeBlueprintMirrorTrimVisualChecks.Run(context,graphics,output));
                        check("substitution configuration",()=>NativeBlueprintSubstitutionUiChecks.Visual(context,graphics,output));
                        check("input recovery", () => NativeBlueprintInputRecoveryChecks.Visual(context, graphics));
                        check("world match", () => NativeBlueprintWorldMatchChecks.Run(context, graphics, output));
                        check("materials", () => NativeBlueprintMaterialsUiChecks.Visual(context, graphics, output));
                    }
                    if (first != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(first).Throw();
                }, processing: true, shortFeedback: true); return 0;
            }
            if (scope == "BlueprintExchangeFollowupCpu")
            {
                Directory.CreateDirectory(output); Terraria.Program.SavePath = Path.Combine(Path.GetFullPath(output), "isolated-user"); Directory.CreateDirectory(Terraria.Program.SavePath); NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(NativeBlueprintExchangeFollowupChecks.Run, processing: true, shortFeedback: true); return 0;
            }
            if (scope == "BlueprintExchangeCpu")
            {
                Directory.CreateDirectory(output); Terraria.Program.SavePath = Path.Combine(Path.GetFullPath(output), "isolated-user"); Directory.CreateDirectory(Terraria.Program.SavePath); NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context =>
                {
                    Exception first = null;
                    Action<string, Action> check = (name, body) => { try { body(); } catch (Exception error) { Console.Error.WriteLine("EXCHANGE CASE " + name + ": " + error); if (first == null) first = error; } };
                    check("external modal", () => NativeBlueprintExternalModalChecks.Cpu(context));
                    check("exchange Host lifecycle", () => NativeBlueprintExchangeLifecycleChecks.Run(context));
                    check("helper JSON standard asset chain", () => NativeBlueprintHelperImportChecks.Run(context));
                    check("placed list", () => NativeBlueprintPlacedListChecks.Run(context));
                    check("seed substrate catalog", () => NativeBlueprintWorldMatchChecks.SubstrateSeedCatalog(context));
                    check("pinned materials and scene", () => NativeBlueprintWorldMatchChecks.PlacedMaterialTargets(context));
                    check("owned preparation", () => NativeBlueprintBuildChecks.RunConstruction(context, false, "ExternalModal"));
                    if (first != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(first).Throw();
                }, processing: true, shortFeedback: true); return 0;
            }
            if (scope == "BlueprintCpu")
            {
                Directory.CreateDirectory(output); Terraria.Program.SavePath = Path.Combine(Path.GetFullPath(output), "isolated-user"); Directory.CreateDirectory(Terraria.Program.SavePath); NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context =>
                {
                    // Each responsibility owns its cleanup. Preserve the first
                    // original failure while still obtaining the independent
                    // consumer results in this same native composition.
                    Exception first = null;
                    Action<string, Action<object>> check = (name, body) =>
                    {
                        try { body(context); }
                        catch (Exception error) { Console.Error.WriteLine("BLUEPRINT CPU " + name + ": " + error); if (first == null) first = error; }
                    };
                    check("world match", c => NativeBlueprintWorldMatchChecks.Run(c));
                    check("exact construction qualification", NativeBlueprintQualificationChecks.Run);
                    check("world changes", NativeBlueprintWorldChangeChecks.Run);
                    check("match semantics", NativeBlueprintWorldMatchSemanticChecks.Run);
                    check("capture UI", NativeBlueprintChecks.Run);
                    check("library UI", NativeBlueprintLibraryUiChecks.Run);
                    check("capture content", NativeBlueprintCaptureContentChecks.Run);
                    check("projection recovery", NativeBlueprintProjectionChecks.Run);
                    check("placement", NativeBlueprintPlacementChecks.Run);
                    check("budgets", NativeBlueprintBudgetChecks.Run);
                    check("input recovery", NativeBlueprintInputRecoveryChecks.Cpu);
                    check("external modal input", NativeBlueprintExternalModalChecks.Cpu);
                    check("placed list", NativeBlueprintPlacedListChecks.Run);
                    check("actual native construction", c=>NativeBlueprintBuildChecks.Run(c));
                    check("materials UI", NativeBlueprintMaterialsUiChecks.Run);
                    check("fixed scene persistence", NativeBlueprintPersistenceChecks.Run);
                    check("mirror profile capture and canonical", NativeBlueprintMirrorProfileChecks.Run);
                    check("mirror/trim real input rows", NativeBlueprintMirrorTrimUiChecks.Run);
                    check("substitution F5/preferences",NativeBlueprintSubstitutionUiChecks.Run);
                    check("mirror/trim Host transactions", NativeBlueprintMirrorTrimChecks.Run);
                    check("trim cumulative overlay and ownership", NativeBlueprintTrimAccumulationChecks.Run);
                    check("trim cancellation arbitration", NativeBlueprintTrimInputChecks.Run);
                    check("projection complete member batches", NativeBlueprintMemberBatchChecks.Run);
                    check("mirror stable unknown and native recovery", NativeBlueprintMirrorWaitChecks.Run);
                    check("mirror effective materials/native consumers", NativeBlueprintMirrorConsumerChecks.Run);
                    if (first != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(first).Throw();
                }, processing: true, shortFeedback: true); return 0;
            }
            if (scope == "MovementOriginal") return NativeViewOriginalChecks.Run(content, output, movement: true);
            if (scope == "MovementSmartFallCpu")
            {
                Directory.CreateDirectory(output); Terraria.Program.SavePath = Path.Combine(Path.GetFullPath(output), "isolated-user"); Directory.CreateDirectory(Terraria.Program.SavePath); NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context =>
                {
                    using (NativeSmartFallRiskActionsChecks.UseNativeHookFacts())
                    {
                    // Independent responsibility bodies restore their own
                    // native fixture state. Collect the narrow results in this
                    // one composition; any failure keeps the leaf failed.
                    Exception first = null;
                    try { NativeSmartFallBorrowChecks.Run(context); }
                    catch (Exception error) { Console.Error.WriteLine("SMART-FALL BORROW: " + error); first = error; }
                    try { NativeSmartFallRiskActionsChecks.Run(context); }
                    catch (Exception error) { Console.Error.WriteLine("SMART-FALL ACTIONS: " + error); if (first == null) first = error; }
                    try { NativeSmartFallScopeChecks.Run(context); }
                    catch (Exception error) { Console.Error.WriteLine("SMART-FALL SCOPE: " + error); if (first == null) first = error; }
                    try { NativeMovementGrappleRangeChecks.Run(context); }
                    catch (Exception error) { Console.Error.WriteLine("GRAPPLE RANGE: " + error); if (first == null) first = error; }
                    if (first != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(first).Throw();
                    }
                    NativeCombatHandoffChecks.RunCobweb(context);
                }, processing: true, shortFeedback: true, candidateAssembly: Environment.GetEnvironmentVariable("JUEMINGR_INPUT_BOUNDARY_CANDIDATE")); return 0;
            }
            if (scope == "MovementJumpCpu" || scope == "MovementDashCpu" || scope == "MovementTeleportCpu")
            {
                Directory.CreateDirectory(output); Terraria.Program.SavePath = Path.Combine(Path.GetFullPath(output), "isolated-user"); Directory.CreateDirectory(Terraria.Program.SavePath); NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context => { if (scope == "MovementJumpCpu") NativeMovementJumpChecks.Run(context); else if (scope == "MovementDashCpu") NativeMovementDashChecks.Run(context); else NativeTeleportMovementChecks.Run(context); }, processing: true, shortFeedback: true,candidateAssembly:scope=="MovementJumpCpu"?Environment.GetEnvironmentVariable("JUEMINGR_MOVEMENT_JUMP_CANDIDATE"):null); return 0;
            }
            if(scope=="ViewZoomSpeed")return NativeViewOriginalChecks.Run(content,output,zoomSpeed:true);
            if(scope=="ViewZoomSpeedCpu")
            {
                AppDomain.MonitoringIsEnabled=true;
                // Pure target arithmetic needs the actual compiled Host only.
                // Do not start unrelated preference/feature workers inside an
                // AppDomain allocation assertion or require an XNA device.
                var assembly=System.Reflection.Assembly.LoadFrom(Path.Combine(Program.Repository,"artifacts/build/Debug/work/bin/JueMingR.TerrariaHost/x86/Debug/net472/JueMingR.TerrariaHost.dll"));
                using(var stream=File.OpenRead(assembly.Location))using(var sha=SHA256.Create())
                    Console.WriteLine("VIEW declared ViewZoomSpeedCpu dispatch Host="+assembly.Location+" MVID="+assembly.ManifestModule.ModuleVersionId+" SHA256="+BitConverter.ToString(sha.ComputeHash(stream)).Replace("-",""));
                NativeViewZoomSpeedChecks.Model(assembly);return 0;
            }
            if(scope=="ViewCacheRange") { Environment.SetEnvironmentVariable("JUEMINGR_VIEW_CACHE_PROBE","1");return NativeViewOriginalChecks.Run(content,output); }
            if(scope=="ViewRangeConsumerCpu")
            {
                Directory.CreateDirectory(output);Terraria.Program.SavePath=Path.Combine(Path.GetFullPath(output),"isolated-user");Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(NativeViewRangeConsumerChecks.Run,processing:true,shortFeedback:true,candidateAssembly:Environment.GetEnvironmentVariable("JUEMINGR_COMBAT_GEOMETRY_CANDIDATE"));return 0;
            }
            if (scope == "ViewWaterRepair") return NativeViewOriginalChecks.Run(content, output,true);
            if (scope == "ViewOriginal") return NativeViewOriginalChecks.Run(content, output);
            if (scope == "ViewNetwork") return NativeViewNetworkChecks.Run(content, output);
            if (scope == "ViewCombatCpu")
            {
                Directory.CreateDirectory(output); Terraria.Program.SavePath = Path.Combine(Path.GetFullPath(output), "isolated-user"); Directory.CreateDirectory(Terraria.Program.SavePath); NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(NativeViewCombatChecks.Run, processing: true, shortFeedback: true, candidateAssembly: Environment.GetEnvironmentVariable("JUEMINGR_COMBAT_GEOMETRY_CANDIDATE")); return 0;
            }
            if (scope == "JourneySinglePlayerExit") return NativeJourneyChecks.RunSinglePlayerExit(content, output);
            if (scope == "Journey") return NativeJourneyChecks.Run(content, output);
            if (scope == "JourneyReopen") return NativeJourneyChecks.Run(content, output, true);
            if (scope == "JourneyCpu") return NativeJourneyChecks.RunCpu(content, output);
            if (scope == "JourneyPredictionCpu") return NativeJourneyPredictionChecks.Run(content, output);
            if(scope=="InputBoundary")return NativeOuterInputBoundaryChecks.Check(output);
            if(scope=="NpcSelectedContinuation")
            {
                Directory.CreateDirectory(output);Terraria.Program.SavePath=Path.Combine(Path.GetTempPath(),"JueMingR-selected-continuation-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context=>{NativeCombatAimChecks.Initialize();NativeScopeDispatch.Enter("npc-selected-continuation");NativeCombatPredictionChecks.RunContinuation(context);},processing:true,shortFeedback:true,candidateAssembly:Environment.GetEnvironmentVariable("JUEMINGR_COMBAT_GEOMETRY_CANDIDATE"));return 0;
            }
            if(scope=="DirectionalControl")
            {
                Directory.CreateDirectory(output);Terraria.Program.SavePath=Path.Combine(Path.GetTempPath(),"JueMingR-directional-control-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context=>{NativeCombatAimChecks.Initialize();NativeScopeDispatch.Enter("directional-control");NativeCombatDirectionalControlChecks.Run(context);},processing:true,shortFeedback:true,candidateAssembly:Environment.GetEnvironmentVariable("JUEMINGR_COMBAT_GEOMETRY_CANDIDATE"));return 0;
            }
            if(scope=="HomingEffect")
            {
                Directory.CreateDirectory(output);Terraria.Program.SavePath=Path.Combine(Path.GetTempPath(),"JueMingR-HomingEffect-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context=>{NativeCombatAimChecks.Initialize();NativeCombatHomingEffectChecks.Run(context);},processing:true,shortFeedback:true,candidateAssembly:Environment.GetEnvironmentVariable("JUEMINGR_COMBAT_GEOMETRY_CANDIDATE"));return 0;
            }
            if(scope=="TerrainLine")
            {
                Directory.CreateDirectory(output);Terraria.Program.SavePath=Path.Combine(Path.GetTempPath(),"JueMingR-terrain-line-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context=>{NativeCombatAimChecks.Initialize();NativeScopeDispatch.Enter("terrain-line");NativeCombatTerrainLineChecks.Run(context);},processing:true,shortFeedback:true,candidateAssembly:Environment.GetEnvironmentVariable("JUEMINGR_COMBAT_GEOMETRY_CANDIDATE"));return 0;
            }
            if(scope=="YoyoFamily")
            {
                Directory.CreateDirectory(output);Terraria.Program.SavePath=Path.Combine(Path.GetTempPath(),"JueMingR-yoyo-family-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context=>{NativeCombatAimChecks.Initialize();NativeCombatYoyoFamilyChecks.Run(context);},processing:true,shortFeedback:true,candidateAssembly:Environment.GetEnvironmentVariable("JUEMINGR_COMBAT_GEOMETRY_CANDIDATE"));return 0;
            }
            if(scope=="ClingerWall")
            {
                Directory.CreateDirectory(output);Terraria.Program.SavePath=Path.Combine(Path.GetTempPath(),"JueMingR-clinger-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context=>{NativeCombatAimChecks.Initialize();NativeCombatClingerWallChecks.Run(context);},processing:true,shortFeedback:true,candidateAssembly:Environment.GetEnvironmentVariable("JUEMINGR_COMBAT_GEOMETRY_CANDIDATE"));return 0;
            }
            if(scope=="PlacedPulse")
            {
                Directory.CreateDirectory(output);Terraria.Program.SavePath=Path.Combine(Path.GetTempPath(),"JueMingR-placed-pulse-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context=>{NativeCombatAimChecks.Initialize();NativeCombatPlacedPulseChecks.Run(context);},processing:true,shortFeedback:true,candidateAssembly:Environment.GetEnvironmentVariable("JUEMINGR_COMBAT_GEOMETRY_CANDIDATE"));return 0;
            }
            if(scope=="MagnetSphere")
            {
                Directory.CreateDirectory(output);Terraria.Program.SavePath=Path.Combine(Path.GetTempPath(),"JueMingR-MagnetSphere-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context=>{NativeCombatAimChecks.Initialize();NativeCombatMagnetSphereChecks.Run(context);},processing:true,shortFeedback:true,candidateAssembly:Environment.GetEnvironmentVariable("JUEMINGR_COMBAT_GEOMETRY_CANDIDATE"));return 0;
            }
            if(scope=="NpcEventRetirement")
            {
                Directory.CreateDirectory(output);Terraria.Program.SavePath=Path.Combine(Path.GetTempPath(),"JueMingR-events-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context=>{using(var graphics=new ProbeGraphics(content))NativeCombatEventRetirementChecks.Run(context,graphics);},processing:true,shortFeedback:true,candidateAssembly:Environment.GetEnvironmentVariable("JUEMINGR_COMBAT_GEOMETRY_CANDIDATE"));return 0;
            }
            if(scope=="NpcEventRetirementCpu")
            {
                Directory.CreateDirectory(output);Terraria.Program.SavePath=Path.Combine(Path.GetTempPath(),"JueMingR-events-cpu-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(NativeCombatEventRetirementChecks.Cpu,processing:true,shortFeedback:true,candidateAssembly:Environment.GetEnvironmentVariable("JUEMINGR_COMBAT_GEOMETRY_CANDIDATE"));return 0;
            }
            if(scope=="NpcPredictionVisual" || scope=="NpcHeadForecast" || scope=="NpcFlyingCritter" || scope=="NpcSparseTrend" || scope=="NpcFlightVisual" || scope=="NpcWaterStrider")
            {
                Terraria.Program.SavePath=Path.Combine(Path.GetFullPath(output),"isolated-user");
                Directory.CreateDirectory(Terraria.Program.SavePath);
                NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context=>
                {
                    if(scope=="NpcHeadForecast")NativeCombatHeadForecastChecks.Run(context.GetType().Assembly,output);
                    else if(scope=="NpcFlyingCritter")NativeFlyingCritterChecks.Run(context,output);
                    else if(scope=="NpcWaterStrider")NativeWaterStriderChecks.Run(context,output);
                    else if(scope=="NpcSparseTrend")NativeCombatSparseTrendChecks.Run(context,output);
                    else using(var graphics=new ProbeGraphics(content))
                    {
                        if(scope=="NpcFlightVisual")NativeFlightVisualChecks.Run(context,graphics,output);
                        else NativeCombatPredictionVisualChecks.Run(context,graphics,output);
                    }
                },processing:true,shortFeedback:true);
                return 0;
            }
            if(scope=="NpcTargetMarker")
            {
                Directory.CreateDirectory(output);
                Terraria.Program.SavePath=Path.Combine(Path.GetTempPath(),"JueMingR-marker-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context=>{NativeCombatTargetMarkerChecks.Run(context);if(Environment.GetEnvironmentVariable("JUEMINGR_MARKER_GRAPHICS")=="1")using(var graphics=new ProbeGraphics(content))NativeCombatTargetMarkerChecks.Graphics(context,graphics,output);},processing:true,shortFeedback:true,candidateAssembly:Environment.GetEnvironmentVariable("JUEMINGR_COMBAT_GEOMETRY_CANDIDATE"));return 0;
            }
            if(scope=="NpcSync"){Environment.SetEnvironmentVariable("JUEMINGR_SHARED_GEOMETRY_PHASE","sync");scope="NpcSharedGeometry";}
            if(scope=="NpcLocalFailure"){Environment.SetEnvironmentVariable("JUEMINGR_SHARED_GEOMETRY_PHASE","failure");scope="NpcSharedGeometry";}
            if(scope=="NpcDisplayIsolation"){Environment.SetEnvironmentVariable("JUEMINGR_SHARED_GEOMETRY_PHASE","display-isolation");scope="NpcSharedGeometry";}
            if(scope=="NpcCloseoutTerrain"){Environment.SetEnvironmentVariable("JUEMINGR_SHARED_GEOMETRY_PHASE","closeout-terrain");scope="NpcSharedGeometry";}
            if(scope=="NpcStrategy"){Environment.SetEnvironmentVariable("JUEMINGR_SHARED_GEOMETRY_PHASE","strategy");scope="NpcSharedGeometry";}
            if(scope=="NpcFiniteFlight"){Environment.SetEnvironmentVariable("JUEMINGR_SHARED_GEOMETRY_PHASE","finite-flight");scope="NpcSharedGeometry";}
            if(scope=="NpcSamplePresentation"){Environment.SetEnvironmentVariable("JUEMINGR_SHARED_GEOMETRY_PHASE","sample-presentation");scope="NpcSharedGeometry";}
            if(scope=="NpcFoundationRules"){Environment.SetEnvironmentVariable("JUEMINGR_SHARED_GEOMETRY_PHASE","foundation");scope="NpcSharedGeometry";}
            if(scope=="NpcPlayerPolicy"){Environment.SetEnvironmentVariable("JUEMINGR_SHARED_GEOMETRY_PHASE","player-policy");scope="NpcSharedGeometry";}
            if(scope=="NpcSharedGeometry")
            {
                string selectedPhase=Environment.GetEnvironmentVariable("JUEMINGR_SHARED_GEOMETRY_PHASE");
                if(!String.IsNullOrEmpty(selectedPhase) && Array.IndexOf(new[]{"strategy","finite-flight","sample-presentation","foundation","hand-constraint","regions","phase-review","player-policy","retarget-phases","player-geometry","dispatch","tracking","attachment","relations","parent","conveyor","player-conveyor","sync","failure","display-isolation","closeout-terrain"},selectedPhase)<0)throw new ArgumentException("Unknown shared geometry phase: "+selectedPhase);
                Directory.CreateDirectory(output);
                Terraria.Program.SavePath=Path.Combine(Path.GetTempPath(),"JueMingR-shared-geometry-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context=>{string phase=Environment.GetEnvironmentVariable("JUEMINGR_SHARED_GEOMETRY_PHASE");if(phase=="strategy")NativeCombatStrategyChecks.Run(context);else if(phase=="finite-flight")NativeFiniteFlightChecks.Run(context);else if(phase=="sample-presentation")NativeSamplePresentationChecks.Run(context);else if(phase=="foundation")NativeCombatFoundationChecks.Run(context);else if(phase=="hand-constraint")NativeCombatHandConstraintChecks.Run(context);else if(phase=="regions")NativeCombatMovementRegionChecks.Run(context);else if(phase=="phase-review")NativeCombatPhaseReviewChecks.Run(context);else if(phase=="player-policy"){NativeCombatPlayerPolicyChecks.Run(context);NativeCombatPlayerBorderChecks.Run(context);}else if(phase=="retarget-phases")NativeCombatRetargetPhaseChecks.Run(context);else if(phase=="player-geometry")NativeCombatPlayerGeometryChecks.Run(context);else if(phase=="dispatch")NativeCombatCollisionDispatchChecks.Run(context);else if(phase=="tracking")NativeCombatTrackingChecks.Run(context);else if(phase=="attachment")NativeCombatAttachmentChecks.Run(context);else if(phase=="relations")NativeCombatPositionRelationChecks.Run(context);else if(phase=="parent")NativeCombatParentMotionChecks.Run(context);else if(phase=="conveyor")NativeCombatConveyorChecks.Run(context);else if(phase=="player-conveyor")NativeCombatConveyorChecks.Player(context);else if(phase=="sync")NativeCombatSyncChecks.Run(context);else if(phase=="failure")NativeCombatLocalFailureChecks.Run(context);else if(phase=="display-isolation")NativeDisplayResponsibilityChecks.Run(context);else if(phase=="closeout-terrain")NativeCombatCloseoutTerrainChecks.Run(context);else NativeCombatSharedGeometryChecks.Run(context);},processing:true,shortFeedback:true,candidateAssembly:Environment.GetEnvironmentVariable("JUEMINGR_COMBAT_GEOMETRY_CANDIDATE"));return 0;
            }
            if(scope=="NpcStrategyContinuous"){Environment.SetEnvironmentVariable("JUEMINGR_FOUNDATION_STRATEGY_ONLY","1");scope="NpcFoundationContinuous";}
            if(scope=="NpcFoundationContinuous")
            {
                Environment.SetEnvironmentVariable("JUEMINGR_NPC_LIVE_CONTEXT","rolling-candidate");
                Environment.SetEnvironmentVariable("JUEMINGR_ROLLING_CPU_ONLY","1");
                Environment.SetEnvironmentVariable("JUEMINGR_FOUNDATION_CONTINUOUS","1");scope="NpcProduction";
            }
            if(scope=="NpcBasicMotion")
            {
                Environment.SetEnvironmentVariable("JUEMINGR_NPC_LIVE_CONTEXT","rolling-candidate");
                Environment.SetEnvironmentVariable("JUEMINGR_ROLLING_CPU_ONLY","1");
                Environment.SetEnvironmentVariable("JUEMINGR_BASIC_MOTION","1");scope="NpcProduction";
            }
            if(scope=="NpcInvasionLightning"){Environment.SetEnvironmentVariable("JUEMINGR_NPC_LIVE_CONTEXT","rolling-candidate");Environment.SetEnvironmentVariable("JUEMINGR_INVASION_LIGHTNING","1");Environment.SetEnvironmentVariable("JUEMINGR_ROLLING_CPU_ONLY","1");scope="NpcProduction";}
            if(scope=="NpcDiveFlight"){Environment.SetEnvironmentVariable("JUEMINGR_NPC_LIVE_CONTEXT","rolling-candidate");Environment.SetEnvironmentVariable("JUEMINGR_DIVE_FLIGHT","1");Environment.SetEnvironmentVariable("JUEMINGR_ROLLING_CPU_ONLY","1");scope="NpcProduction";}
            if(scope=="NpcAttachedWeapon"){Environment.SetEnvironmentVariable("JUEMINGR_NPC_LIVE_CONTEXT","rolling-candidate");Environment.SetEnvironmentVariable("JUEMINGR_ATTACHED_WEAPON","1");Environment.SetEnvironmentVariable("JUEMINGR_ROLLING_CPU_ONLY","1");scope="NpcProduction";}
            if(scope=="NpcDarkMage"){Environment.SetEnvironmentVariable("JUEMINGR_NPC_LIVE_CONTEXT","rolling-candidate");Environment.SetEnvironmentVariable("JUEMINGR_DARK_MAGE","1");scope="NpcProduction";}
            if(scope=="NpcBloodNautilus"){Environment.SetEnvironmentVariable("JUEMINGR_NPC_LIVE_CONTEXT","rolling-candidate");Environment.SetEnvironmentVariable("JUEMINGR_BLOOD_NAUTILUS","1");scope="NpcProduction";}
            if(scope=="NpcGolem"){Environment.SetEnvironmentVariable("JUEMINGR_NPC_LIVE_CONTEXT","rolling-candidate");Environment.SetEnvironmentVariable("JUEMINGR_GOLEM","1");Environment.SetEnvironmentVariable("JUEMINGR_ROLLING_CPU_ONLY","1");scope="NpcProduction";}
            if(scope=="NpcQueenBee"){Environment.SetEnvironmentVariable("JUEMINGR_NPC_LIVE_CONTEXT","rolling-candidate");Environment.SetEnvironmentVariable("JUEMINGR_QUEEN_BEE","1");Environment.SetEnvironmentVariable("JUEMINGR_ROLLING_CPU_ONLY","1");scope="NpcProduction";}
            if(scope=="NpcBrainSwarm"){Environment.SetEnvironmentVariable("JUEMINGR_NPC_LIVE_CONTEXT","rolling-candidate");Environment.SetEnvironmentVariable("JUEMINGR_BRAIN_SWARM","1");Environment.SetEnvironmentVariable("JUEMINGR_ROLLING_CPU_ONLY","1");scope="NpcProduction";}
            if(scope=="NpcWallBoss"){Environment.SetEnvironmentVariable("JUEMINGR_NPC_LIVE_CONTEXT","rolling-candidate");Environment.SetEnvironmentVariable("JUEMINGR_WALL_BOSS","1");Environment.SetEnvironmentVariable("JUEMINGR_ROLLING_CPU_ONLY","1");scope="NpcProduction";}
            if(scope=="NpcTreeBoss"){Environment.SetEnvironmentVariable("JUEMINGR_NPC_LIVE_CONTEXT","rolling-candidate");Environment.SetEnvironmentVariable("JUEMINGR_TREE_BOSS","1");scope="NpcProduction";}
            if(scope=="NpcCelestialTower"){Environment.SetEnvironmentVariable("JUEMINGR_NPC_LIVE_CONTEXT","rolling-candidate");Environment.SetEnvironmentVariable("JUEMINGR_CELESTIAL_TOWER","1");Environment.SetEnvironmentVariable("JUEMINGR_ROLLING_CPU_ONLY","1");scope="NpcProduction";}
            if(scope=="NpcPumpking"){Environment.SetEnvironmentVariable("JUEMINGR_NPC_LIVE_CONTEXT","rolling-candidate");Environment.SetEnvironmentVariable("JUEMINGR_PUMPKING","1");Environment.SetEnvironmentVariable("JUEMINGR_ROLLING_CPU_ONLY","1");scope="NpcProduction";}
            if(scope=="NpcIceQueen"){Environment.SetEnvironmentVariable("JUEMINGR_NPC_LIVE_CONTEXT","rolling-candidate");Environment.SetEnvironmentVariable("JUEMINGR_ICE_QUEEN","1");Environment.SetEnvironmentVariable("JUEMINGR_ROLLING_CPU_ONLY","1");scope="NpcProduction";}
            if(scope=="NpcCultistBoss"){Environment.SetEnvironmentVariable("JUEMINGR_NPC_LIVE_CONTEXT","rolling-candidate");Environment.SetEnvironmentVariable("JUEMINGR_CULTIST_BOSS","1");Environment.SetEnvironmentVariable("JUEMINGR_ROLLING_CPU_ONLY","1");scope="NpcProduction";}
            if(scope=="NpcCultistRitual"){Environment.SetEnvironmentVariable("JUEMINGR_NPC_LIVE_CONTEXT","rolling-candidate");Environment.SetEnvironmentVariable("JUEMINGR_CULTIST_RITUAL","1");Environment.SetEnvironmentVariable("JUEMINGR_ROLLING_CPU_ONLY","1");scope="NpcProduction";}
            if(scope=="NpcEmpress"){Environment.SetEnvironmentVariable("JUEMINGR_NPC_LIVE_CONTEXT","rolling-candidate");Environment.SetEnvironmentVariable("JUEMINGR_EMPRESS","1");Environment.SetEnvironmentVariable("JUEMINGR_ROLLING_CPU_ONLY","1");scope="NpcProduction";}
            if(scope=="NpcDeerclops"){Environment.SetEnvironmentVariable("JUEMINGR_NPC_LIVE_CONTEXT","rolling-candidate");Environment.SetEnvironmentVariable("JUEMINGR_DEERCLOPS","1");Environment.SetEnvironmentVariable("JUEMINGR_ROLLING_CPU_ONLY","1");scope="NpcProduction";}
            if(scope=="NpcWindyBalloon"){Environment.SetEnvironmentVariable("JUEMINGR_NPC_LIVE_CONTEXT","rolling-candidate");Environment.SetEnvironmentVariable("JUEMINGR_WINDY_BALLOON","1");Environment.SetEnvironmentVariable("JUEMINGR_ROLLING_CPU_ONLY","1");scope="NpcProduction";}
            if(scope=="NpcBird"){Environment.SetEnvironmentVariable("JUEMINGR_NPC_LIVE_CONTEXT","rolling-candidate");Environment.SetEnvironmentVariable("JUEMINGR_BIRD","1");Environment.SetEnvironmentVariable("JUEMINGR_ROLLING_CPU_ONLY","1");scope="NpcProduction";}
            if(scope=="NpcCaster"){Environment.SetEnvironmentVariable("JUEMINGR_NPC_LIVE_CONTEXT","rolling-candidate");Environment.SetEnvironmentVariable("JUEMINGR_CASTER","1");Environment.SetEnvironmentVariable("JUEMINGR_ROLLING_CPU_ONLY","1");scope="NpcProduction";}
            if(scope=="NpcMartianTurret"){Environment.SetEnvironmentVariable("JUEMINGR_NPC_LIVE_CONTEXT","rolling-candidate");Environment.SetEnvironmentVariable("JUEMINGR_MARTIAN_TURRET","1");Environment.SetEnvironmentVariable("JUEMINGR_ROLLING_CPU_ONLY","1");scope="NpcProduction";}
            if(scope=="NpcSegmentedWorm"){Environment.SetEnvironmentVariable("JUEMINGR_NPC_LIVE_CONTEXT","rolling-candidate");Environment.SetEnvironmentVariable("JUEMINGR_SEGMENTED_WORM","1");Environment.SetEnvironmentVariable("JUEMINGR_ROLLING_CPU_ONLY","1");scope="NpcProduction";}
            if(scope=="NpcSolarWorm"){Environment.SetEnvironmentVariable("JUEMINGR_NPC_LIVE_CONTEXT","rolling-candidate");Environment.SetEnvironmentVariable("JUEMINGR_SOLAR_WORM","1");Environment.SetEnvironmentVariable("JUEMINGR_ROLLING_CPU_ONLY","1");scope="NpcProduction";}
            if(scope=="NpcSolitaryWorm"){Environment.SetEnvironmentVariable("JUEMINGR_NPC_LIVE_CONTEXT","rolling-candidate");Environment.SetEnvironmentVariable("JUEMINGR_SOLITARY_WORM","1");Environment.SetEnvironmentVariable("JUEMINGR_ROLLING_CPU_ONLY","1");scope="NpcProduction";}
            if(scope=="NpcQueenSlime"){Environment.SetEnvironmentVariable("JUEMINGR_NPC_LIVE_CONTEXT","rolling-candidate");Environment.SetEnvironmentVariable("JUEMINGR_QUEEN_SLIME","1");Environment.SetEnvironmentVariable("JUEMINGR_ROLLING_CPU_ONLY","1");scope="NpcProduction";}
            if(scope=="NpcMoonLeech"){Environment.SetEnvironmentVariable("JUEMINGR_NPC_LIVE_CONTEXT","rolling-candidate");Environment.SetEnvironmentVariable("JUEMINGR_MOON_LEECH","1");Environment.SetEnvironmentVariable("JUEMINGR_ROLLING_CPU_ONLY",Environment.GetEnvironmentVariable("JUEMINGR_MOON_LEECH_CLEAR_ONLY")=="1"?"0":"1");scope="NpcProduction";}
            if(scope=="NpcMoonLord"){Environment.SetEnvironmentVariable("JUEMINGR_NPC_LIVE_CONTEXT","rolling-candidate");Environment.SetEnvironmentVariable("JUEMINGR_MOON_LORD","1");Environment.SetEnvironmentVariable("JUEMINGR_ROLLING_CPU_ONLY","1");scope="NpcProduction";}
            if(scope=="NpcFishron"){Environment.SetEnvironmentVariable("JUEMINGR_NPC_LIVE_CONTEXT","rolling-candidate");Environment.SetEnvironmentVariable("JUEMINGR_FISHRON","1");Environment.SetEnvironmentVariable("JUEMINGR_ROLLING_CPU_ONLY","1");scope="NpcProduction";}
            if(scope=="NpcInvasionFlightCpu"){Environment.SetEnvironmentVariable("JUEMINGR_INVASION_FLIGHT_CPU_ONLY","1");scope="NpcInvasionFlight";}
            if(scope=="NpcInvasionFlightLoss"){Environment.SetEnvironmentVariable("JUEMINGR_INVASION_FLIGHT_LOSS_ONLY","1");scope="NpcInvasionFlight";}
            if(scope=="NpcPhasedFlight" || scope=="NpcAmbientFlight" || scope=="NpcRelatedMotion" || scope=="NpcTerrainFlight" || scope=="NpcUmbrella" || scope=="NpcBigMimic" || scope=="NpcAquaticActions" || scope=="NpcPlantera" || scope=="NpcInvasionFlight" || scope=="NpcInvasionGround" || scope=="NpcEyeBoss" || scope=="NpcSnowman" || scope=="NpcSantaTank" || scope=="NpcKingSlime" || scope=="NpcSkeletonBoss" || scope=="NpcBetsy" || scope=="NpcTownCritter")
            {
                Environment.SetEnvironmentVariable("JUEMINGR_NPC_LIVE_CONTEXT","rolling-candidate");
                // Crystal death naturally births AI132, which consumes real
                // screen filters. Its fixture loads the native effect assets.
                Environment.SetEnvironmentVariable("JUEMINGR_ROLLING_CPU_ONLY",scope=="NpcBetsy" || scope=="NpcInvasionFlight" && Environment.GetEnvironmentVariable("JUEMINGR_INVASION_FLIGHT_CPU_ONLY")!="1"?"0":"1");
                Environment.SetEnvironmentVariable(scope=="NpcPhasedFlight"?"JUEMINGR_PHASED_FLIGHT":scope=="NpcAmbientFlight"?"JUEMINGR_AMBIENT_FLIGHT":scope=="NpcRelatedMotion"?"JUEMINGR_RELATED_FLIGHT":scope=="NpcTerrainFlight"?"JUEMINGR_TERRAIN_FLIGHT":scope=="NpcBigMimic"?"JUEMINGR_BIG_MIMIC":scope=="NpcAquaticActions"?"JUEMINGR_AQUATIC_ACTIONS":scope=="NpcPlantera"?"JUEMINGR_PLANTERA_FLIGHT":scope=="NpcInvasionFlight"?"JUEMINGR_INVASION_FLIGHT":scope=="NpcInvasionGround"?"JUEMINGR_INVASION_GROUND":scope=="NpcEyeBoss"?"JUEMINGR_EYE_BOSS":scope=="NpcSnowman"?"JUEMINGR_SNOWMAN":scope=="NpcSantaTank"?"JUEMINGR_SANTA_TANK":scope=="NpcKingSlime"?"JUEMINGR_KING_SLIME":scope=="NpcSkeletonBoss"?"JUEMINGR_SKELETON_BOSS":scope=="NpcBetsy"?"JUEMINGR_BETSY":scope=="NpcTownCritter"?"JUEMINGR_TOWN_CRITTER":"JUEMINGR_UMBRELLA","1");scope="NpcProduction";
            }
            if(scope=="NpcRollingBaseline"){Environment.SetEnvironmentVariable("JUEMINGR_NPC_LIVE_CONTEXT","rolling-baseline");scope="NpcProduction";}
            if(scope=="NpcRollingCandidate"){Environment.SetEnvironmentVariable("JUEMINGR_NPC_LIVE_CONTEXT","rolling-candidate");scope="NpcProduction";}
            if(scope=="NpcRollingCpu")
            {
                // The ordinary regression exercises the default owner and its
                // lifecycle. It is deliberately not a graphics/cost receipt.
                Environment.SetEnvironmentVariable("JUEMINGR_NPC_LIVE_CONTEXT","rolling-candidate");
                Environment.SetEnvironmentVariable("JUEMINGR_ROLLING_CPU_ONLY","1");
                Environment.SetEnvironmentVariable("JUEMINGR_ROLLING_BOUNDARIES","1");
                Environment.SetEnvironmentVariable("JUEMINGR_ROLLING_QUALITY",null);
                Environment.SetEnvironmentVariable("JUEMINGR_ROLLING_PHASES",null);
                Environment.SetEnvironmentVariable("JUEMINGR_ROLLING_SELECTION_NEGATIVE",null);
                Environment.SetEnvironmentVariable("JUEMINGR_ROLLING_EXPECT_SELECTION_REJECTION",null);
                scope="NpcProduction";
            }
            if(scope=="NpcRollingSelectionNegative")
            {
                Environment.SetEnvironmentVariable("JUEMINGR_NPC_LIVE_CONTEXT","rolling-candidate");
                Environment.SetEnvironmentVariable("JUEMINGR_ROLLING_CPU_ONLY","1");
                Environment.SetEnvironmentVariable("JUEMINGR_ROLLING_BOUNDARIES",null);
                Environment.SetEnvironmentVariable("JUEMINGR_ROLLING_QUALITY",null);
                Environment.SetEnvironmentVariable("JUEMINGR_ROLLING_PROFILE",null);
                Environment.SetEnvironmentVariable("JUEMINGR_ROLLING_PHASES","stable,gun-B");
                Environment.SetEnvironmentVariable("JUEMINGR_ROLLING_SELECTION_NEGATIVE","gun-B");
                Environment.SetEnvironmentVariable("JUEMINGR_ROLLING_EXPECT_SELECTION_REJECTION","1");
                scope="NpcProduction";
            }
            if(scope=="NpcPostDelivery"){Environment.SetEnvironmentVariable("JUEMINGR_NPC_LIVE_CONTEXT","post-delivery-suite");scope="NpcProduction";}
            if(scope=="NpcGuardianQuery"){Environment.SetEnvironmentVariable("JUEMINGR_NPC_LIVE_CONTEXT","environment");Environment.SetEnvironmentVariable("JUEMINGR_NPC_ENV_AXIS","guardian-query");scope="NpcProduction";}
            if(scope=="NpcModeledImpact"){Environment.SetEnvironmentVariable("JUEMINGR_NPC_LIVE_CONTEXT","impact-suite");scope="NpcProduction";}
            if(scope=="NpcNameDraw"){Environment.SetEnvironmentVariable("JUEMINGR_NPC_LIVE_CONTEXT","name-draw");scope="NpcProduction";}
            if(scope=="NpcDiagnosticsOff")
            {
                Terraria.Program.SavePath=Path.Combine(Path.GetTempPath(),"JueMingR-native-worker-oracle-"+Guid.NewGuid().ToString("N"));
                NativeScopeDispatch.RunNpcDiagnosticsOff(()=>NativeCombatWorkerChecks.Run(output,productionOnly:true,content:content));return 0;
            }
            if(scope=="NpcSessionCapacity"){Environment.SetEnvironmentVariable("JUEMINGR_NPC_SESSION_CAPACITY","1");scope="NpcProduction";}
            if(scope=="NpcFailureRecovery"){Environment.SetEnvironmentVariable("JUEMINGR_NPC_RECOVERY_CHECK","1");scope="NpcProduction";}
            if(scope=="NpcMaterialCache"){NativeCombatMaterialCacheChecks.Run(output);return 0;}
            if(scope=="NpcMaterialPrepare"){NativeCombatMaterialCacheChecks.Prepare(output);return 0;}
            if(scope=="NpcInstructionInventory"){NativeCombatMaterialCacheChecks.Inventory();return 0;}
            if(scope=="NpcWorkerParentExit")
            {NativeCombatWorkerBoundaryChecks.ParentProbe(output);return 0;}
            if(scope=="NpcTileManifest" || scope=="NpcTileManifestGenerate")
            {NativeCombatTileManifestChecks.Run(output,scope=="NpcTileManifestGenerate");return 0;}
            if(scope=="NpcReviewedStool" || scope=="NpcReviewedParticle")
            {
                Terraria.Program.SavePath=Path.Combine(Path.GetTempPath(),"JueMingR-native-reviewed-"+Guid.NewGuid().ToString("N"));
                NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeCombatWorkerChecks.Run(output,content:content,reviewedNative:scope=="NpcReviewedStool"?"stool":"particle");return 0;
            }
            if(scope=="NpcWorkerIntegration" || scope=="NpcLegalCoverage" || scope=="NpcWorkerCatalogue" || scope=="NpcWorkerLinked" || scope=="NpcWorkerLifetime" || scope=="NpcWorkerAssets" || scope=="NpcWorkerRandom" || scope=="NpcWorkerPlayer" || scope=="NpcWorkerEntity" || scope=="NpcWorkerBirth" || scope=="NpcWorkerContext" || scope=="NpcWorkerImmunity" || scope=="NpcWorkerLifecycle" || scope=="NpcWorkerFields" || scope=="NpcWorkerTransport" || scope=="NpcProduction" || scope=="NpcWorkerPreparation" || scope=="NpcMenuPreparation" || scope=="NpcSnapshot" || scope=="NpcLongCoverage")
            {
                Terraria.Program.SavePath=Path.Combine(Path.GetTempPath(),"JueMingR-native-worker-oracle-"+Guid.NewGuid().ToString("N"));
                NativeCombatWorkerChecks.Run(output,scope=="NpcWorkerCatalogue",scope=="NpcWorkerLinked",scope=="NpcWorkerLifetime",scope=="NpcWorkerAssets",scope=="NpcWorkerRandom",scope=="NpcWorkerPlayer",scope=="NpcWorkerEntity",scope=="NpcWorkerBirth",scope=="NpcWorkerContext",scope=="NpcWorkerImmunity",scope=="NpcWorkerLifecycle",scope=="NpcWorkerFields",scope=="NpcWorkerTransport",scope=="NpcProduction",content,scope=="NpcWorkerPreparation",scope=="NpcMenuPreparation",scope=="NpcSnapshot",scope=="NpcLongCoverage",scope=="NpcLegalCoverage");return 0;
            }
            if(scope=="NpcCoverageBaseline" || scope=="NpcLongPrediction")
            {
                Terraria.Program.SavePath=Path.Combine(Path.GetTempPath(),"JueMingR-native-npc-coverage-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context=>NativeCombatNpcCoverageChecks.Baseline(context,output,scope=="NpcLongPrediction"),processing:true,shortFeedback:true);return 0;
            }
            if(scope=="CombatCosts")
            {
                Terraria.Program.SavePath=Path.Combine(Path.GetTempPath(),"JueMingR-native-combat-costs-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context=>NativeCombatCostChecks.Run(context,output),processing:true,shortFeedback:true,candidateAssembly:Environment.GetEnvironmentVariable("JUEMINGR_COMBAT_COST_CANDIDATE"));return 0;
            }
            if(scope=="CombatAttackCosts")
            {
                Directory.CreateDirectory(output);Terraria.Program.SavePath=Path.Combine(Path.GetTempPath(),"JueMingR-native-attack-costs-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context=>{NativeCombatAimChecks.Initialize();NativeCombatAttackCostChecks.Run(context);},processing:true,shortFeedback:true,candidateAssembly:Environment.GetEnvironmentVariable("JUEMINGR_COMBAT_GEOMETRY_CANDIDATE"));return 0;
            }
            if(scope=="CombatTerrainCpu")
            {
                Directory.CreateDirectory(output);Terraria.Program.SavePath=Path.Combine(Path.GetTempPath(),"JueMingR-native-terrain-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                // The standalone terrain body reaches native UpdateWeather;
                // share the same Main fixture preparation as ObservationCpu.
                NativeQuickItemChecks.Run(context=>{NativeCombatAimChecks.Initialize();NativeCombatTerrainChecks.Run(context);},processing:true,shortFeedback:true,candidateAssembly:Environment.GetEnvironmentVariable("JUEMINGR_COMBAT_GEOMETRY_CANDIDATE"));return 0;
            }
            if(scope=="CombatGuidedNavigationCpu")
            {
                Directory.CreateDirectory(output);Terraria.Program.SavePath=Path.Combine(Path.GetTempPath(),"JMR-guided-"+Guid.NewGuid().ToString("N").Substring(0,10));Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context => { NativeScopeDispatch.Enter("combat-guided-navigation"); NativeCombatAimChecks.Initialize(); NativeCombatGuidedNavigationChecks.Run(context); }, processing:true, shortFeedback:true, candidateAssembly:Environment.GetEnvironmentVariable("JUEMINGR_COMBAT_GEOMETRY_CANDIDATE"));
                return 0;
            }
            if(scope=="CombatTerrainKnowledgeCpu" || scope=="CombatShotFacingCpu" || scope=="CombatShotBirthOrderCpu" || scope=="CombatNailDetachCpu")
            {
                Directory.CreateDirectory(output);Terraria.Program.SavePath=Path.Combine(Path.GetTempPath(),"JMR-reviewed-combat-"+Guid.NewGuid().ToString("N").Substring(0,10));Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                Action<object> check=scope=="CombatTerrainKnowledgeCpu"?(Action<object>)NativeCombatTerrainKnowledgeChecks.Run:scope=="CombatShotFacingCpu"?(Action<object>)NativeCombatShotBirthChecks.RunFacing:scope=="CombatShotBirthOrderCpu"?(Action<object>)NativeCombatShotBirthChecks.RunBirthOrder:NativeCombatNailDetachChecks.Run;
                string leaf=scope=="CombatTerrainKnowledgeCpu"?"combat-terrain-knowledge":scope=="CombatShotFacingCpu"?"combat-shot-facing":scope=="CombatShotBirthOrderCpu"?"combat-shot-birth-order":"combat-nail-detach";
                NativeQuickItemChecks.Run(context=>{NativeScopeDispatch.Enter(leaf);check(context);},processing:true,shortFeedback:true,candidateAssembly:Environment.GetEnvironmentVariable("JUEMINGR_COMBAT_GEOMETRY_CANDIDATE"));return 0;
            }
            if(scope=="CombatObservationCpu")
            {
                Terraria.Program.SavePath=Path.Combine(Path.GetTempPath(),"JueMingR-native-combat-observation-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context=>{NativeCombatAimChecks.Initialize();NativeCombatObservationSuite.Run(context);NativeScopeDispatch.Enter("observation-complete");},processing:true,shortFeedback:true,candidateAssembly:Environment.GetEnvironmentVariable("JUEMINGR_COMBAT_GEOMETRY_CANDIDATE"));return 0;
            }
            if(scope=="CombatObservationBoundaryCpu" || scope=="CombatObservationOwnershipDiagnostic")
            {
                Terraria.Program.SavePath=Path.Combine(Path.GetFullPath(output),"isolated-user");Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context=>{if(scope=="CombatObservationBoundaryCpu"){NativeObservationBoundaryChecks.Run(context);NativeScopeDispatch.Enter("observation-boundary");}else{NativeCombatAimChecks.Initialize();NativeCombatObservationChecks.Run(context);}},processing:true,shortFeedback:true,candidateAssembly:Environment.GetEnvironmentVariable("JUEMINGR_COMBAT_GEOMETRY_CANDIDATE"));return 0;
            }
            if(scope=="CombatEventsCpu")
            {
                // Use the original geometry fixture initialization for a Release
                // candidate, without the broad scope's Debug-only cache counters.
                Terraria.Program.SavePath=Path.Combine(Path.GetTempPath(),"JueMingR-native-combat-geometry-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context=>
                {
                    // The broad scope's terrain/body checks normally initialize
                    // these native tables before the event oracle reaches them.
                    Terraria.Main.tileSolid[Terraria.ID.TileID.Stone]=true;Terraria.Lighting.Mode=Terraria.Graphics.Light.LightMode.Color;
                    NativeCombatEventChecks.Run(context);
                },processing:true,shortFeedback:true,candidateAssembly:Environment.GetEnvironmentVariable("JUEMINGR_COMBAT_GEOMETRY_CANDIDATE"));return 0;
            }
            if(scope=="CombatSkyActionCpu")
            {
                Directory.CreateDirectory(output); Terraria.Program.SavePath=Path.Combine(Path.GetFullPath(output),"isolated-user");Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context=>{NativeCombatAimChecks.Initialize();NativeCombatSkyNextPoseChecks.Run(context);if(Environment.GetEnvironmentVariable("JUEMINGR_SKY_CANDIDATE")!=null)NativeCombatLunarChecks.Run(context);NativeCombatSkyActionChecks.Run(context);if(Environment.GetEnvironmentVariable("JUEMINGR_SKY_CANDIDATE")==null){NativeCombatSkySemanticsChecks.Run(context);NativeCombatLunarChecks.Run(context);NativeCombatSkyChecks.Run(context);NativeCombatReflectionSeamsChecks.Run(context);}},processing:true,shortFeedback:true,candidateAssembly:Environment.GetEnvironmentVariable("JUEMINGR_SKY_CANDIDATE"));return 0;
            }
            if(scope=="CombatInputGeometryCpu")
            {
                Directory.CreateDirectory(output); Terraria.Program.SavePath=Path.Combine(Path.GetFullPath(output),"isolated-user");Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context=>{NativeCombatAimChecks.Initialize();NativeCombatInputGeometryChecks.Run(context);},processing:true,shortFeedback:true);return 0;
            }
            if(scope=="CombatExperimentsCpu")
            {
                Directory.CreateDirectory(output);Terraria.Program.SavePath=Path.Combine(Path.GetFullPath(output),"isolated-user");Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeScopeDispatch.EnterSelected("combat-experiments");
                NativeQuickItemChecks.Run(NativeCombatExperimentChecks.Run,processing:true,shortFeedback:true);return 0;
            }
            if(scope=="SocialEquipmentCpu")
            {
                Directory.CreateDirectory(output);Terraria.Program.SavePath=Path.Combine(Path.GetFullPath(output),"isolated-user");Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeScopeDispatch.EnterSelected("social-equipment");
                NativeQuickItemChecks.Run(NativeSocialEquipmentChecks.Run,processing:true,shortFeedback:true);return 0;
            }
            if(scope=="CombatIntegrationCpu")
            {
                Directory.CreateDirectory(output);Terraria.Program.SavePath=Path.Combine(Path.GetTempPath(),"JueMingR-native-integration-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                if(Environment.GetEnvironmentVariable("JMR_COMBAT_INTEGRATION_ONLY")=="prism-prejit")NativeCombatBirthJitChecks.PrepareBeforeHost();
                NativeQuickItemChecks.Run(context=>{NativeCombatAimChecks.Initialize();NativeCombatIntegrationChecks.Run(context);},processing:true,shortFeedback:true,candidateAssembly:Environment.GetEnvironmentVariable("JUEMINGR_COMBAT_GEOMETRY_CANDIDATE"));return 0;
            }
            if(scope=="CombatNavigationCpu")
            {
                Directory.CreateDirectory(output);Terraria.Program.SavePath=Path.Combine(Path.GetTempPath(),"JueMingR-native-navigation-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context=>{NativeCombatAimChecks.Initialize();NativeCombatYoyoNavigationChecks.RunIsolated(context);},processing:true,shortFeedback:true,candidateAssembly:Environment.GetEnvironmentVariable("JUEMINGR_COMBAT_GEOMETRY_CANDIDATE"));return 0;
            }
            if(scope=="CombatCostNavigationCpu")
            {
                Directory.CreateDirectory(output);Terraria.Program.SavePath=Path.Combine(Path.GetTempPath(),"JueMingR-native-cost-navigation-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(NativeCombatCostNavigationChecks.Run,processing:true,shortFeedback:true,candidateAssembly:Environment.GetEnvironmentVariable("JUEMINGR_COMBAT_GEOMETRY_CANDIDATE"));return 0;
            }
            if(scope=="CombatPathContinuity")
            {
                Directory.CreateDirectory(output);Terraria.Program.SavePath=Path.Combine(Path.GetTempPath(),"JueMingR-native-path-continuity-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context=>{if(Environment.GetEnvironmentVariable("JMR_PATH_PREMISES_CPU")=="1"){NativeCombatPathDisplayChecks.RunPlayerPremisesCpu(context);return;}using(var graphics=new ProbeGraphics(content)){if(Environment.GetEnvironmentVariable("JMR_PATH_DISPLAY_CHECK")=="1")NativeCombatPathDisplayChecks.Run(context,graphics,output);else NativeCombatPathContinuityChecks.Run(context,graphics,output);}},processing:true,shortFeedback:true,candidateAssembly:Environment.GetEnvironmentVariable("JUEMINGR_COMBAT_GEOMETRY_CANDIDATE"));return 0;
            }
            if(scope=="CombatAimUi" || scope=="CombatAimUiReload" || scope=="CombatHints")
            {
                Directory.CreateDirectory(output);Terraria.Program.SavePath=Path.Combine(Path.GetFullPath(output),"isolated-user");Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context=>{if(scope=="CombatAimUiReload")NativeCombatAimUiChecks.Reload(context);else using(var graphics=new ProbeGraphics(content)){if(scope=="CombatHints")NativeCombatAimUiChecks.RunHints(context,graphics,output);else{NativeCombatAimChecks.Initialize();NativeCombatAimUiChecks.Run(context,graphics,output);}}},processing:true,shortFeedback:true);return 0;
            }
            if(scope=="CombatImpactVisual")
            {
                Directory.CreateDirectory(output);Terraria.Program.SavePath=Path.Combine(Path.GetTempPath(),"JueMingR-native-impact-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context=>{using(var graphics=new ProbeGraphics(content)){NativeCombatAimChecks.Initialize();NativeCombatImpactVisualChecks.Run(context,graphics,output);}},processing:true,shortFeedback:true,candidateAssembly:Environment.GetEnvironmentVariable("JUEMINGR_COMBAT_GEOMETRY_CANDIDATE"));return 0;
            }
            if(scope=="CombatHudVisual")
            {
                Directory.CreateDirectory(output);Terraria.Program.SavePath=Path.Combine(Path.GetTempPath(),"JueMingR-native-combat-hud-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context=>{using(var graphics=new ProbeGraphics(content))NativeCombatVisualChecks.RunHud(context,graphics,output);},processing:true,shortFeedback:true,candidateAssembly:Environment.GetEnvironmentVariable("JUEMINGR_COMBAT_GEOMETRY_CANDIDATE"));return 0;
            }
            if(scope=="CombatVisual")
            {
                Terraria.Program.SavePath=Path.Combine(Path.GetTempPath(),"JueMingR-native-combat-visual-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context=>{using(var graphics=new ProbeGraphics(content)){NativeCombatVisualChecks.Run(context,graphics,output);NativeCombatPathContinuityChecks.Run(context,graphics,Path.Combine(output,"path-continuity"),true);NativeCombatPathDisplayChecks.Run(context,graphics,Path.Combine(output,"path-display"),true);}},processing:true,shortFeedback:true,candidateAssembly:Environment.GetEnvironmentVariable("JUEMINGR_COMBAT_GEOMETRY_CANDIDATE"));return 0;
            }
            if(scope=="CombatYoyoCausal"){Directory.CreateDirectory(output);Environment.SetEnvironmentVariable("JUEMINGR_YOYO_EVIDENCE",output);Terraria.Program.SavePath=Path.Combine(Path.GetTempPath(),"JueMingR-yoyo-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);Environment.SetEnvironmentVariable("JUEMINGR_YOYO_CAUSAL","1");NativeQuickItemChecks.Run(NativeCombatCadenceChecks.Run,processing:true,shortFeedback:true,candidateAssembly:Environment.GetEnvironmentVariable("JUEMINGR_COMBAT_GEOMETRY_CANDIDATE"));return 0;}
            if(scope=="CombatEffectsNailCpu" || scope=="CombatEffectsPiranhaCpu" || scope=="CombatEffectsPhoenixCpu" || scope=="CombatEffectsSpecialArrowCpu" || scope=="CombatEffectsAttachedShotCpu" || scope=="CombatEffectsPhantasmEchoCpu" || scope=="CombatEffectsBetsyFlameCpu" || scope=="CombatEffectsArcSwingCpu" || scope=="CombatEffectsHomingEffectCpu" || scope=="CombatEffectsJoustingLanceCpu" || scope=="CombatEffectsWhipStarCpu" || scope=="CombatEffectsThornCpu")
            {
                Directory.CreateDirectory(output);Terraria.Program.SavePath=Path.Combine(Path.GetTempPath(),"JMR-effect-family-"+Guid.NewGuid().ToString("N").Substring(0,10));Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                string family=scope=="CombatEffectsNailCpu"?"nail":scope=="CombatEffectsPiranhaCpu"?"piranha":scope=="CombatEffectsPhoenixCpu"?"phoenix":scope=="CombatEffectsSpecialArrowCpu"?"special-arrow":scope=="CombatEffectsAttachedShotCpu"?"attached-shot":scope=="CombatEffectsPhantasmEchoCpu"?"phantasm-echo":scope=="CombatEffectsBetsyFlameCpu"?"betsy-flame":scope=="CombatEffectsArcSwingCpu"?"arc-swing":scope=="CombatEffectsHomingEffectCpu"?"homing-effect":scope=="CombatEffectsJoustingLanceCpu"?"jousting-lance":scope=="CombatEffectsWhipStarCpu"?"whip-star":"thorn";
                NativeQuickItemChecks.Run(context=>
                {
                    NativeCombatAimChecks.Initialize();
                    NativeScopeDispatch.RunExclusiveEffectFamily(family,()=>NativeCombatEffectChecks.Run(context));
                },processing:true,shortFeedback:true,candidateAssembly:Environment.GetEnvironmentVariable("JUEMINGR_COMBAT_GEOMETRY_CANDIDATE"));return 0;
            }
            if(scope=="CombatAimCpu" || scope=="CombatControlCpu" || scope=="CombatMechanicsCpu" || scope=="CombatEffectsCpu")
            {
                Directory.CreateDirectory(output);
                Terraria.Program.SavePath=Path.Combine(Path.GetTempPath(),"JueMingR-native-aim-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(scope=="CombatAimCpu"?(Action<object>)NativeCombatAimChecks.Run:context=>{NativeCombatAimChecks.Initialize();if(scope=="CombatControlCpu")NativeCombatControlChecks.Run(context);else if(scope=="CombatEffectsCpu")NativeCombatEffectChecks.Run(context);else NativeCombatMeleeChecks.Run(context);},processing:true,shortFeedback:true,candidateAssembly:Environment.GetEnvironmentVariable("JUEMINGR_COMBAT_GEOMETRY_CANDIDATE"));return 0;
            }
            if(scope=="CombatNativeInputCpu" || scope=="CombatCpu" || scope=="CombatRelease" || scope=="CombatFacingCpu" || scope=="CombatHitsCpu" || scope=="CombatReportCpu" || scope=="CombatUiCpu")
            {
                Directory.CreateDirectory(output);
                Terraria.Program.SavePath=Path.Combine(Path.GetTempPath(),"JueMingR-native-combat-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(scope=="CombatNativeInputCpu"?(Action<object>)NativeCombatCadenceChecks.RunBlocked:scope=="CombatRelease"?(Action<object>)CombatRelease:scope=="CombatUiCpu"?(Action<object>)NativeCombatUiChecks.Run:scope=="CombatReportCpu"?(Action<object>)NativeCombatReportChecks.Run:scope=="CombatHitsCpu"?(Action<object>)NativeCombatHitChecks.Run:scope=="CombatFacingCpu"?(Action<object>)NativeCombatFacingChecks.Run:NativeCombatChecks.Run,processing:true,shortFeedback:true,candidateAssembly:scope=="CombatRelease"?Path.Combine(Program.Repository,"artifacts/build/Release/work/bin/JueMingR.TerrariaHost/x86/Release/net472/JueMingR.TerrariaHost.dll"):Environment.GetEnvironmentVariable("JUEMINGR_COMBAT_GEOMETRY_CANDIDATE"));return 0;
            }
            if(scope=="PageCompositionCpu" || scope=="ActorToolbarConsumers")
            {
                Terraria.Program.SavePath=Path.Combine(Path.GetTempPath(),"JueMingR-native-pages-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(scope=="ActorToolbarConsumers"?(Action<object>)NativeActorGestureChecks.ToolbarConsumers:NativePageCompositionChecks.Run,processing:true,shortFeedback:true);return 0;
            }
            if(scope=="BackgroundCpu" || scope=="F5AutomationCpu")
            {
                Terraria.Program.SavePath=Path.Combine(Path.GetTempPath(),"JueMingR-native-background-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(scope=="BackgroundCpu"?(Action<object>)NativeBackgroundAutomationChecks.Run:NativeBackgroundAutomationChecks.RunF5,processing:true,shortFeedback:true,candidateAssembly:scope=="F5AutomationCpu"?Environment.GetEnvironmentVariable("JUEMINGR_INPUT_BOUNDARY_CANDIDATE"):null);return 0;
            }
            if(scope=="FishingAnglerContinuousCpu" || scope=="FishingAnglerContinuousVisual")
            {
                Terraria.Program.SavePath=Path.Combine(Path.GetTempPath(),"JueMingR-native-angler-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                Directory.CreateDirectory(output);
                NativeQuickItemChecks.Run(context=>
                {
                    NativeFishingUiChecks.Drain(NativeInformationChecks.Get(context,"Fishing"));
                    NativeFishingChecks.InitializeNativeEnvironment();
                    NativeFishingUiChecks.Run(context);
                    NativePlayerRenameChecks.Run(context);
                    NativeFishingAnglerContinuousChecks.Run(context);
                    if(scope=="FishingAnglerContinuousVisual")using(var graphics=new ProbeGraphics(content))
                    {graphics.SetMouseFont(graphics.Font);NativeFishingVisualChecks.Run(context,graphics,output);}
                },processing:true,shortFeedback:true);return 0;
            }
            if(scope=="FishingCpu" || scope=="FishingVisual" || scope=="FishingRelease")
            {
                Terraria.Program.SavePath=Path.Combine(Path.GetTempPath(),"JueMingR-native-fishing-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                Directory.CreateDirectory(output);
                NativeQuickItemChecks.Run(context=>
                {
                    if(scope=="FishingVisual")using(var graphics=new ProbeGraphics(content)){NativeFishingChecks.Run(context,graphics);graphics.SetMouseFont(graphics.Font);NativeFishingVisualChecks.Run(context,graphics,output);}
                    else NativeFishingChecks.Run(context);
                },processing:true,shortFeedback:true,candidateAssembly:scope=="FishingRelease"?Path.Combine(Program.Repository,"artifacts/build/Release/work/bin/JueMingR.TerrariaHost/x86/Release/net472/JueMingR.TerrariaHost.dll"):scope=="FishingCpu"?Environment.GetEnvironmentVariable("JUEMINGR_INPUT_BOUNDARY_CANDIDATE"):null);return 0;
            }
            if(scope=="ToolsExecution" || scope=="ToolsExecutionRelease" || scope=="ToolsExecutionOld" || scope=="ToolsExecutionCpu")
            {
                Terraria.Program.SavePath=Path.Combine(Path.GetTempPath(),"JueMingR-native-tools-execution-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                Directory.CreateDirectory(output);
                string candidate=scope=="ToolsExecutionRelease"?Path.Combine(Program.Repository,"artifacts/build/Release/work/bin/JueMingR.TerrariaHost/x86/Release/net472/JueMingR.TerrariaHost.dll"):
                    scope=="ToolsExecutionOld"?Path.Combine(Program.Repository,"outputs/g09/d4cc715/round2/JueMingR-Continuous-Processing-d4cc715a1a126d0904cbd62d84e76d27588d1d5d/payload/JueMingR.Validation/JueMingR.TerrariaHost.dll"):scope=="ToolsExecutionCpu"?Environment.GetEnvironmentVariable("JUEMINGR_INPUT_BOUNDARY_CANDIDATE"):null;
                NativeQuickItemChecks.Run(context=>{if(scope=="ToolsExecutionCpu")NativeToolExecutionChecks.Run(context,null);else using(var graphics=new ProbeGraphics(content))NativeToolExecutionChecks.Run(context,graphics,scope=="ToolsExecutionRelease");},processing:true,shortFeedback:true,candidateAssembly:candidate);return 0;
            }
            if(scope=="ToolsBindings" || scope=="ToolsBindingsReload")
            {
                string pathRecord=Path.Combine(output,"bindings-data-path.txt");
                if(scope=="ToolsBindingsReload")
                {
                    string bindingRoot=Path.GetFullPath(File.ReadAllText(pathRecord));
                    Require(bindingRoot.StartsWith(Path.GetTempPath(),StringComparison.OrdinalIgnoreCase) && Path.GetFileName(bindingRoot).StartsWith("JueMingR-native-tools-bindings-",StringComparison.Ordinal),"reload uses only the prior isolated binding fixture");
                    Terraria.Program.SavePath=bindingRoot;NativeQuickItemChecks.Run(NativeToolsUiChecks.DispatchBindings,processing:true,shortFeedback:true);Console.WriteLine("PASS G09 both persisted bindings dispatched after process/Host reload from the same isolated directory.");return 0;
                }
                Terraria.Program.SavePath=Path.Combine(Path.GetTempPath(),"JueMingR-native-tools-bindings-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);Directory.CreateDirectory(output);File.WriteAllText(pathRecord,Terraria.Program.SavePath);
                NativeQuickItemChecks.Run(context=>{using(var graphics=new ProbeGraphics(content)){Terraria.Localization.LanguageManager.Instance.SetLanguage("zh-Hans");Terraria.Main.InitializeItemAnimations();NativeToolsUiChecks.FullBindings(context,graphics,output);}},processing:true,shortFeedback:true);
                return 0;
            }
            if(scope=="ToolsBorrow")
            {
                Terraria.Program.SavePath=Path.Combine(Path.GetTempPath(),"JueMingR-native-tools-borrow-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context=>{using(var graphics=new ProbeGraphics(content)){graphics.LoadItemTextures(new[]{0,1991,2289});NativeFishingBorrowChecks.Misses(context);}},processing:true,shortFeedback:true);return 0;
            }
            if(scope=="ToolsTiming" || scope=="ToolsTimingOld")
            {
                Terraria.Program.SavePath=Path.Combine(Path.GetTempPath(),"JueMingR-native-tools-timing-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                string old=scope=="ToolsTimingOld"?Path.Combine(Program.Repository,"outputs/g09/387d4b9/round2/JueMingR-Continuous-Processing-387d4b9ecdc15121e7c43acda3dda5600bce5a5c/payload/JueMingR.Validation/JueMingR.TerrariaHost.dll"):null;
                NativeQuickItemChecks.Run(context=>{using(var graphics=new ProbeGraphics(content)){NativeCaptureTimingChecks.Run(context,graphics);if(old==null)NativeFishingBorrowChecks.Misses(context);}},processing:true,shortFeedback:true,candidateAssembly:old);return 0;
            }
            if(scope=="ToolsCadence" || scope=="ToolsWorkload")
            {
                Terraria.Program.SavePath=Path.Combine(Path.GetTempPath(),"JueMingR-native-tools-cadence-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(scope=="ToolsCadence"?(Action<object>)NativeToolCadenceChecks.Run:NativeToolsWorkloadChecks.Run,processing:true,shortFeedback:true);return 0;
            }
            if(scope=="ToolsCpu" || scope=="ToolsVisual")
            {
                Terraria.Program.SavePath=Path.Combine(Path.GetTempPath(),"JueMingR-native-tools-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context=>{NativeToolsChecks.Run(context);if(scope=="ToolsVisual")using(var graphics=new ProbeGraphics(content)){graphics.LoadItemTextures(new[]{1294});NativeCaptureChecks.Run(context,graphics);NativeToolsVisualChecks.Run(context,graphics,output);NativeToolsIntegrationChecks.Fault(context);}else NativeToolsIntegrationChecks.Fault(context);},processing:true,shortFeedback:true);return 0;
            }
            if(scope=="ShortFeedbackCpu" || scope=="ShortFeedbackVisual")
            {
                Terraria.Program.SavePath=Path.Combine(Path.GetTempPath(),"JueMingR-native-short-feedback-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(scope=="ShortFeedbackVisual"?(Action<object>)(context=>{using(var graphics=new ProbeGraphics(content))NativeShortFeedbackVisualChecks.Run(context,graphics,output);}):NativeShortFeedbackChecks.Run,processing:true,shortFeedback:true);return 0;
            }
            if(scope=="ProcessingCpu" || scope=="ProcessingVisual")
            {
                Terraria.Program.SavePath=Path.Combine(Path.GetTempPath(),"JueMingR-native-processing-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(scope=="ProcessingVisual"?(Action<object>)(context=>{using(var graphics=new ProbeGraphics(content))NativeProcessingVisualChecks.Run(context,graphics,output);}):null,processing:true);return 0;
            }
            if(scope=="RecoveryCpu" || scope=="RecoveryVisual")
            {
                Terraria.Program.SavePath=Path.Combine(Path.GetTempPath(),"JueMingR-native-recovery-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(scope=="RecoveryVisual"?(Action<object>)(context=>{using(var graphics=new ProbeGraphics(content))NativeRecoveryVisualChecks.Run(context,graphics,output);}):null,recovery:true);return 0;
            }
            if (scope == "AboutCpu" || scope == "AboutVisual")
            {
                Terraria.Program.SavePath = Path.Combine(Path.GetTempPath(), "JueMingR-native-about-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context => {
                    NativeAboutChecks.Run(context);
                    if (scope == "AboutVisual") using (var graphics = new ProbeGraphics(content)) NativeAboutVisualChecks.Run(context, graphics, output);
                }, true, true); return 0;
            }
            if (scope == "CoinDepositCpu" || scope == "CoinDepositVisual")
            {
                Terraria.Program.SavePath = Path.Combine(Path.GetTempPath(), "JueMingR-native-coins-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(context => NativeCoinChecks.Run(context, scope == "CoinDepositVisual" ? (Action<object>)(current =>
                { using (var graphics = new ProbeGraphics(content)) NativeCoinUiChecks.Run(current, graphics, output); }) : null), true,candidateAssembly:scope=="CoinDepositCpu"?Environment.GetEnvironmentVariable("JUEMINGR_COMBAT_GEOMETRY_CANDIDATE"):null); return 0;
            }
            if (scope == "QuickItemsCpu" || scope == "QuickItemsVisual")
            {
                Terraria.Program.SavePath = Path.Combine(Path.GetTempPath(), "JueMingR-native-quick-items-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeQuickItemChecks.Run(scope=="QuickItemsVisual"?(Action<object>)(context=>{using(var graphics=new ProbeGraphics(content))NativeQuickUiChecks.Run(context,graphics,output);}):null,candidateAssembly:scope=="QuickItemsCpu"?Environment.GetEnvironmentVariable("JUEMINGR_INPUT_BOUNDARY_CANDIDATE"):null);return 0;
            }
            if (scope == "TargetMotionPredicate")
            {
                Terraria.Program.SavePath = Path.Combine(Path.GetTempPath(), "JueMingR-native-target-motion-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(Terraria.Program.SavePath); NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeBrowserChecks.Run(true); return 0;
            }
            if (scope == "AnnouncementNaturalNames" || scope == "AnnouncementOutcomes" || scope=="AnnouncementQueryConsumers" || scope=="PalmNames" || scope=="ActorGestureConsumers" || scope=="ActorResourceProofConsumers" || scope=="ActorBeforeProofConsumers" || scope=="PalmGeometryConsumers")
            {
                Terraria.Program.SavePath=Path.Combine(Path.GetTempPath(),"JueMingR-native-natural-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
                NativeBrowserChecks.Run(targetScope:scope);return 0;
            }
            if (scope == "BrowserCpu" || scope == "BrowserVisual")
            {
                Terraria.Program.SavePath = Path.Combine(Path.GetTempPath(), "JueMingR-native-browser-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(Terraria.Program.SavePath);NativeTestAudio.Install(typeof(Terraria.Main).Assembly); NativeBrowserChecks.Run(candidateAssembly:scope=="BrowserCpu"?Environment.GetEnvironmentVariable("JUEMINGR_INPUT_BOUNDARY_CANDIDATE"):null);
                if (scope == "BrowserVisual") using (var graphics = new ProbeGraphics(content)) NativeBrowserVisualChecks.Run(graphics, output);
                return 0;
            }
            if (scope == "ExplorationRelease") scope = "ExplorationCpu";
            if (scope != "Full" && scope != "SelectionCpuCosts" && scope != "SelectionCpuChecks" && scope != "WorkloadCpu" && scope != "InformationCpu" && scope != "GuidanceCpu" && scope != "GuidanceVisual" && scope != "DeathCpu" && scope != "DeathVisual" && scope != "ExplorationCpu" && scope != "MapVisual" && scope != "MapAlignment" && scope != "FootprintsCpu" && scope != "FootprintsVisual" && scope != "FootprintsPopupVisual") throw new ArgumentException("Unknown probe scope");
            if (IntPtr.Size != 4 || typeof(object).Assembly.GetName().Name != "mscorlib") throw new InvalidOperationException("Native workload requires .NET Framework x86.");
            // Death pages include two full content hashes below this directory.
            // Leave room for their real filenames on the .NET Framework host.
            string isolated = Path.Combine(Path.GetTempPath(), (scope == "DeathCpu" || scope == "ExplorationCpu" ? "" : "JueMingR-native-text-") + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(isolated);
            // Main's beforefieldinit constructor reads Program.SavePath. This is
            // set before a separate no-inline method touches any Main field.
            Terraria.Program.SavePath = isolated;
            NativeTestAudio.Install(typeof(Terraria.Main).Assembly);
            return Check(content, output, scope);
        }
        private static void RunCompanionWorldReceipt(object context, bool craft)
        {
            NativeFishingChecks.InitializeNativeEnvironment();
            new HarmonyLib.Harmony("JueMingR.Tests.QuickItemOutlets").Unpatch(
                HarmonyLib.AccessTools.Method(typeof(Terraria.Player), "Spawn"),
                HarmonyLib.HarmonyPatchType.Prefix, "JueMingR.Tests.QuickItemOutlets");
            Terraria.Main.spawnTileX = 60; Terraria.Main.spawnTileY = 58;
            Terraria.Main.leftWorld = Terraria.Main.topWorld = 0;
            Terraria.Main.rightWorld = Terraria.Main.maxTilesX * 16;
            Terraria.Main.bottomWorld = Terraria.Main.maxTilesY * 16;
            for (int x = 2; x < 118; x++)
            {
                Terraria.Main.tile[x, 60].active(true);
                Terraria.Main.tile[x, 60].type = Terraria.ID.TileID.Stone;
            }
            NativeCompanionCoreLifecycleChecks.PrepareHuman();
            var host = NativeInformationChecks.Get(context, "Companions");
            var profiles = NativeInformationChecks.Get(host, "profiles");
            NativeQuickItemChecks.Until(() =>
            {
                NativeInformationChecks.Call(context, "UpdateRuntime");
                return (bool)NativeInformationChecks.Get(profiles, "Ready");
            });
            Require((bool)NativeInformationChecks.Call(host, "Create", "联机回执检查"), "native receipt fixture creates a classic profile");
            var id = (Guid)NativeInformationChecks.Get(host, "LastCreatedId");
            NativeQuickItemChecks.Until(() =>
            {
                NativeInformationChecks.Call(host, "Update", 0UL);
                return (bool)NativeInformationChecks.Call(profiles, "IsSaved", id);
            });
            Require((bool)NativeInformationChecks.Call(host, "Join", id), "native receipt fixture joins the committed body");
            var body = (Terraria.Player)NativeInformationChecks.Call(host, "GetBody", id);
            if (craft) NativeCompanionCraftWireChecks.RunCraftDeath(host, Terraria.Main.LocalPlayer, body);
            else NativeCompanionWorldReceiptChecks.RunSwitch(host, Terraria.Main.LocalPlayer, body);
        }

        private static string IsolatedCompanionAiUiCandidate()
        {
            string candidate = Environment.GetEnvironmentVariable("JUEMINGR_COMPANION_AI_UI_CANDIDATE");
            if (candidate != null && Environment.GetEnvironmentVariable("JUEMINGR_WORKLOAD_SCOPE_CONTEXT") != null)
                throw new InvalidOperationException("An isolated UI comparison cannot qualify the formal scope.");
            return candidate;
        }

        private static void CombatRelease(object context)
        {NativeCombatChecks.Run(context);NativeCombatFacingChecks.Run(context);NativeCombatHitChecks.Run(context);NativeCombatReportChecks.Run(context);NativeCombatUiChecks.Run(context);NativeCombatObservationChecks.Release(context);NativeCombatBodyChecks.Run(context);}
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int Check(string content, string output, string scope)
        {
            Program.RequireOriginalGame(typeof(ChatManager).Assembly);
            ChatManager.Register<Terraria.GameContent.UI.Chat.ColorTagHandler>("c", "color");
            ChatManager.Register<Terraria.GameContent.UI.Chat.ItemTagHandler>("i", "item");
            Terraria.Localization.LanguageManager.Instance.SetLanguage("en-US"); Terraria.Lang.InitializeLegacyLocalization();
            Require(Terraria.Lang.chestType[10].Value == "Ivy Chest" && Terraria.Lang.dresserType[0].Value == "Dresser", "actual native language tables loaded");
            var parsed = ChatManager.ParseMessage("[c/ff0000:literal]", Color.White);
            Require(parsed.Count == 1 && parsed[0].Text == "literal" && parsed[0].Color == Color.Red, "actual native color parser");
            Console.WriteLine("PASS: real ChatManager assembly, MVID, hash and parser; no fixture Terraria assembly.");
            if (scope == "ExplorationCpu") { NativeExplorationChecks.Run(); NativeMapMarkerChecks.Run(output); NativeMapSearchChecks.Run(); return 0; }
            if (scope == "FootprintsCpu") { NativeFootprintTimingChecks.Run(); NativeFootprintChecks.Run(output); return 0; }
            if (scope == "DeathCpu")
            {
                Terraria.Main.dedServ = true;
                try { RuntimeHelpers.RunClassConstructor(typeof(Terraria.Graphics.Capture.CaptureManager).TypeHandle); }
                finally { Terraria.Main.dedServ = false; }
                NativeDeathSourceChecks.Run(); return 0;
            }
            NativeTextAnchorChecks.Metrics();
            NativeLayerReadinessChecks.Run();
            if (content == "--metrics") return 0;
            if (scope == "SelectionCpuCosts") { FiniteCostChecks.RunSelection(output); return 0; }
            if (scope == "SelectionCpuChecks" || scope == "WorkloadCpu" || scope == "InformationCpu" || scope == "GuidanceCpu")
            {
                if (scope == "SelectionCpuChecks") FiniteCostChecks.RunSelection(output);
                else
                {
                    // Explicit CPU fixture setup; no timed sampling is a hidden prerequisite.
                    Terraria.Main.gameMenu = Terraria.Main.dedServ = Terraria.Main.hideUI = Terraria.Main.mapFullscreen = Terraria.Main.inFancyUI = Terraria.Main.onlyDrawFancyUI = Terraria.Main.ingameOptionsWindow = false;
                    Terraria.Main.netMode = Terraria.Main.myPlayer = 0; Terraria.Main.screenWidth = 960; Terraria.Main.screenHeight = 640;
                    Terraria.Main.GameViewMatrix = new Terraria.Graphics.SpriteViewMatrix(null);
                    Terraria.Main.GameViewMatrix.SetViewportOverride(new Microsoft.Xna.Framework.Graphics.Viewport(0, 0, 960, 640));
                    FiniteCostChecks.SetCpuFont(10);
                    Terraria.Main.player[0] = new Terraria.Player { active = true, accOreFinder = true, position = new Vector2(450, 450), gravDir = 1 };
                }
                // The native capture controller supports headless construction.
                // Initialize its real inactive interface without a GPU camera;
                // restore ordinary client flags before exercising the shell.
                Terraria.Main.dedServ = true;
                try { RuntimeHelpers.RunClassConstructor(typeof(Terraria.Graphics.Capture.CaptureManager).TypeHandle); }
                finally { Terraria.Main.dedServ = false; }
                if (scope == "InformationCpu") { NativeInformationChecks.RunCpu(); return 0; }
                if (scope == "GuidanceCpu") { NativeGuidanceChecks.RunCpu(); return 0; }
                NativeWorldChecks.RunSelectionCpu();
                NativeCompositionChecks.RunSelectionCpu();
                return 0;
            }
            using (var graphics = new ProbeGraphics(content, scope == "GuidanceVisual"))
            {
                if (scope == "FootprintsPopupVisual") { NativeFootprintVisualChecks.Run(graphics, output, true); return 0; }
                if (scope == "FootprintsVisual") { NativeFootprintVisualChecks.Run(graphics, output); NativeQuickItemChecks.Run(context => NativeFootprintPathCoexistenceChecks.Run(context, graphics, output), processing: true, shortFeedback: true); return 0; }
                if (scope == "MapVisual") { NativeMapVisualChecks.Run(graphics, output); return 0; }
                if (scope == "MapAlignment") { NativeMapVisualChecks.Run(graphics, output, true); return 0; }
                if (scope == "DeathVisual") { NativeDeathVisualChecks.Run(graphics, output); return 0; }
                if (scope == "GuidanceVisual") { NativeGuidanceVisualChecks.Run(graphics, output); return 0; }
                var style = WorldObjectSettings.Default.Style(WorldObjectKind.Sign).WithMode(WorldObjectMode.Characters).WithLimits(3, 3);
                foreach (string blank in new[] { new string('\n', 11), "  " })
                {
                    var empty = new NativeWorldTextLayout(graphics.Font, blank, style.WithLimits(3, 1), 460);
                    while (!empty.Ready) empty.Step(512);
                    Require(!empty.HasInk, "truncating an all-blank display must not manufacture an ellipsis label");
                }
                var slash = new NativeWorldTextLayout(graphics.Font, "[c/ff0000:A\\B]", style.WithMode(WorldObjectMode.All), 460);
                while (!slash.Ready) slash.Step(512);
                Require(!slash.Truncated && slash.VisibleUnits == 3 && slash.Snippets.Count == 3 && slash.Snippets[1].Snippet.Text == "\\", "a valid colored backslash remains literal and cannot disable labels");
                var layout = new NativeWorldTextLayout(graphics.Font, "[c/ff0000:Á]😀BZ", style, 460);
                while (!layout.Ready) layout.Step(512);
                Require(layout.Truncated && layout.VisibleUnits == 3 && layout.Lines == 1, "native layout truncates complete visible units");
                var lines = new NativeWorldTextLayout(graphics.Font, "a\r\n\r\nb\r\nc", style.WithMode(WorldObjectMode.Lines).WithLimits(3, 80), 460);
                while (!lines.Ready) lines.Step(512);
                Require(lines.Lines == 3 && lines.Truncated, "blank lines count toward final line cap");
                var wrapped = new NativeWorldTextLayout(graphics.Font, new string('W', 1000000), style.WithMode(WorldObjectMode.All), 120);
                while (!wrapped.Ready) wrapped.Step(512);
                Require(wrapped.Lines == 10 && wrapped.Truncated && wrapped.SourceWork < 4096, "long cold input stops at the final wrapped-line guard");
                var icon = new NativeWorldTextLayout(graphics.Font, "A[i/s20:8]B", style.WithLimits(3, 2), 460);
                while (!icon.Ready) icon.Step(512);
                int icons = 0; foreach (var snippet in icon.Snippets) if (snippet.Snippet.DeleteWhole) icons++;
                Require(icon.Truncated && icon.VisibleUnits == 2 && icons == 1, "real item tag counts as one indivisible visible unit");
                float inventoryScale = Terraria.Main.inventoryScale;
                graphics.Preview(output, layout, lines, wrapped, slash, icon);
                Require(Terraria.Main.inventoryScale == inventoryScale, "native item drawing restores inventory scale");
                NativeWorldChecks.Run(graphics, output);
                FiniteCostChecks.Run(graphics, output);
                NativeCompositionChecks.Run(graphics, output);
                Console.WriteLine("PASS: real-font bounded wrapping, Unicode, native colors and production positioned-snippet drawing.");
            }
            return 0;
        }
        private static void Require(bool value, string message) { if (!value) throw new JueMingR.Testing.BusinessAssertionException(message); }
    }
}
