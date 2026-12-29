using System;
using System.Reflection;
using HarmonyLib;
using JueMingR.Platform.Information;
using Terraria;
using Terraria.GameContent;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System.Runtime.Serialization;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeInformationFailureChecks
    {
        private const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
        private static object metrics;
        private static int faults;
        private static void FailLuckMeasurement(object __instance, string text)
        { if (ReferenceEquals(metrics, __instance) && text.Contains("幸运")) { faults++; throw new InvalidOperationException("injected information glyph failure"); } }
        private static void FailHudPrepare() { faults++; throw new InvalidOperationException("injected information preparation failure"); }
        private static bool failText, failFrame;
        private static int messages, edges, drawn;
        private static bool TextSink(string text)
        {
            drawn++;
            if (text != "信息窗") return false;
            messages++;
            if (failText) { failText = false; throw new InvalidOperationException("controlled placeholder draw"); }
            return false;
        }
        private static bool FrameSink()
        {
            edges++;
            if (failFrame) { failFrame = false; throw new InvalidOperationException("controlled adjustment edge"); }
            return false;
        }
        private static void DrawFailures(object context, object host)
        {
            var guard = new Harmony("JueMingR.NativeInformation.Draw");
            var hud = Get(host, "Hud"); var adjustment = Get(host,"Adjustment");
            var position = GetOptional(Get(host,"Position"),"Value");
            var font = FontAssets.MouseText; var pixel = TextureAssets.MagicPixel; var batch = Main.spriteBatch;
            var enabled = new bool[6];
            for (int i=0;i<6;i++) enabled[i]=(bool)Call(host,"Enabled",(InformationKind)i);
            void Step() { Call(context,"UpdateRuntime"); Call(context,"UpdateShell"); }
            void Begin()
            {
                Call(adjustment,"Begin",position,false,Get(host,"Session"),Get(host,"NativeEpoch"),true);
                // The CPU fixture has no F5 interface layer. Enter via the
                // same prepare route as F5, outside the recovery observations.
                Call(context,"PrepareDisplays");
                Require((bool)Get(hud,"Visible") && (bool)Get(adjustment,"Active"),"adjustment prepared before controlled draw");
            }
            void Draw() => Call(context,"DrawInformation");
            void Suspended()
            {
                int before=drawn;
                for(int i=0;i<10;i++) { Step(); Draw(); }
                Require(before==drawn && !(bool)Get(adjustment,"Active") && !(bool)Get(hud,"Visible") &&
                    Equals(position,GetOptional(Get(host,"Position"),"Value")),"failed draw retires the draft, preserves intent and does not retry");
            }
            try
            {
                // Only the two terminal draw calls and absent GPU resources are substituted.
                guard.Patch(typeof(Utils).GetMethod("DrawBorderStringFourWay",Flags),new HarmonyMethod(typeof(NativeInformationFailureChecks),nameof(TextSink)));
                // XNA can inline its three-argument convenience overload.
                foreach(var method in typeof(SpriteBatch).GetMethods())
                    if(method.Name=="Draw") guard.Patch(method,new HarmonyMethod(typeof(NativeInformationFailureChecks),nameof(FrameSink)));
                Main.spriteBatch=(SpriteBatch)FormatterServices.GetUninitializedObject(typeof(SpriteBatch)); GC.SuppressFinalize(Main.spriteBatch);
                TextureAssets.MagicPixel=NativeTargetMotionInputChecks.CpuTexture(1,1);
                for(int i=0;i<6;i++) Call(host,"SetEnabled",(InformationKind)i,false);
                Step(); Begin(); messages=edges=drawn=0;
                failText=true; Draw(); Suspended();
                Require(messages==1 && edges==0 && (bool)Get(Get(hud,"empty"),"Failed"),"placeholder fault reached the empty layout");
                Main.gameMenu=true; Call(context,"UpdateRuntime");
                Main.gameMenu=false; Step(); Begin(); Draw();
                Console.WriteLine("HUD re-entry placeholder="+messages+" edges="+edges+" lines="+Get(Get(hud,"empty"),"VisibleLines")+" sameFont="+ReferenceEquals(font.Value,FontAssets.MouseText.Value)+" failed="+Get(host,"hudFailed"));
                Require(messages==2 && edges==4 && ReferenceEquals(font.Value,FontAssets.MouseText.Value) &&
                    (int)Get(Get(hud,"empty"),"VisibleLines")>0,"same-font re-entry draws the placeholder again");
                for(int i=0;i<2;i++)
                {
                    failFrame=true; Draw(); Suspended();
                    Require(!failFrame && edges==5+i,"independent frame fault reached outer Optional");
                    if(i==0) Call(host,"SetEnabled", InformationKind.Luck,true);
                    else FiniteCostChecks.SetCpuFont(11);
                    int before=drawn;
                    Step(); Draw();
                    Require((bool)Get(hud,"Visible") && drawn>before && !(bool)Get(host,"hudFailed"),
                        i==0?"ordinary reopen resumes a suspended display":"ordinary replacement font resumes a suspended display");
                    if(i==0) Begin();
                }
                Console.WriteLine("PASS actual DrawInformation placeholder and adjustment-frame failures, same-font re-entry, reopen and replacement");
            }
            finally
            {
                guard.UnpatchAll(guard.Id); Main.spriteBatch=batch; TextureAssets.MagicPixel=pixel; FontAssets.MouseText=font;
                for(int i=0;i<6;i++) Call(host,"SetEnabled",(InformationKind)i,enabled[i]);
            }
        }
        internal static void Run(object context, object host)
        {
            var hud = Get(host, "Hud"); var shell = Get(context, "Shell");
            Main.gameMenu = false; Main.hideUI = Main.mapFullscreen = false; Main.netMode = 1;
            foreach (InformationKind kind in new[] { InformationKind.Infection, InformationKind.Luck, InformationKind.Angler }) Call(host, "SetEnabled", kind, true);
            Call(context, "UpdateRuntime");
            object[] neighbors = { Get(Get(context, "items"), "Feature"), Get(Get(context, "Labels"), "Feature"), Get(Get(context, "WorldTargets"), "Feature") };
            var before = Array.ConvertAll(neighbors, n => (bool)Get(n, "HasFailed"));
            bool objectsFailed = (bool)Get(Get(context, "WorldObjects"), "failed");
            var preferences = Get(host, "Preferences"); object expected = Get(preferences, "Value");
            var assembly = host.GetType().Assembly;
            var measure = assembly.GetType("JueMingR.TerrariaHost.F5.UiTextMetrics", true).GetMethod("Measure", Flags);
            var prepare = hud.GetType().GetMethod("Prepare", Flags);
            var guard = new Harmony("JueMingR.NativeInformation.FailureGuard"); metrics = Get(hud, "metrics"); faults = 0;
            try
            {
                guard.Patch(measure, new HarmonyMethod(typeof(NativeInformationFailureChecks).GetMethod(nameof(FailLuckMeasurement), Flags)));
                Call(context, "UpdateShell");
                var blocks = (Array)Get(hud, "blocks");
                Require(faults == 1 && (bool)Get(blocks.GetValue(2), "Failed") && (bool)Get(hud, "Visible") &&
                    (int)Get(blocks.GetValue(1), "VisibleLines") > 0 && (int)Get(blocks.GetValue(3), "VisibleLines") > 0,
                    "real UpdateShell isolates one failed glyph block while other summaries stay visible");
                for (int i = 0; i < 50; i++) { Main.LocalPlayer.luck += .01f; Call(context, "UpdateRuntime"); Call(context, "UpdateShell"); }
                Require(faults == 1 && !((bool)Get(Get(context, "Runtime"), "FeatureFailed")) && !(bool)Get(shell, "failed") && expected.Equals(Get(Get(host, "Preferences"), "Value")),
                    "failed block does not retry changing text on the same font or disable existing Runtime/F5/settings");
                guard.Unpatch(measure, HarmonyPatchType.All, guard.Id);
                Call(host,"SetEnabled", InformationKind.Luck, false); Call(context,"UpdateShell");
                Call(host,"SetEnabled", InformationKind.Luck, true); Call(context,"UpdateRuntime"); Call(context,"UpdateShell");
                Require(!(bool)Get(blocks.GetValue(2),"Failed") && (int)Get(blocks.GetValue(2),"VisibleLines") > 0,
                    "explicit reopen rebuilds the failed lines on the same font");
                host.GetType().GetMethod("DisplayFailed", Flags, null, new[] { typeof(InformationKind), typeof(Exception) }, null)
                    .Invoke(host, new object[] { InformationKind.Biome, new InvalidOperationException("controlled biome text failure") });
                Require(!(bool)Get(Get(context,"Runtime"),"FeatureFailed"), "biome display cannot terminate observation");
                faults = 0; guard.Patch(prepare, new HarmonyMethod(typeof(NativeInformationFailureChecks).GetMethod(nameof(FailHudPrepare), Flags)));
                for (int i = 0; i < 20; i++) Call(context, "UpdateShell");
                Require(faults == 1 && !(bool)Get(hud, "Visible") && !(bool)Get(Get(context, "Runtime"), "FeatureFailed") && !(bool)Get(shell, "failed"),
                    "unexpected HUD preparation failure is bounded to information presentation without escaping UpdateShell");
                guard.Unpatch(prepare, HarmonyPatchType.All, guard.Id);
                Main.gameMenu = true; Call(context,"UpdateRuntime");
                Main.gameMenu = false; Call(context,"UpdateRuntime"); Call(context,"UpdateShell");
                Require((bool)Get(hud,"Visible") && (int)Get(blocks.GetValue(2),"VisibleLines") > 0 &&
                    (int)Get(host,"reportedDisplayFailures")==0 && (int)Get(host,"displayFailures")==0,
                    "same-font world re-entry retires display and notice suppression, restoring actual lines");
                DrawFailures(context, host);
                for (int i = 0; i < neighbors.Length; i++) Require((bool)Get(neighbors[i], "HasFailed") == before[i], "existing automation and world label failure states remain unchanged");
                Require((bool)Get(Get(context, "WorldObjects"), "failed") == objectsFailed, "existing world-object presentation failure state remains unchanged");
                Console.WriteLine("PASS: actual glyph failure isolates its block; module preparation failure never escapes to existing Runtime/F5, with bounded retry work.");
            }
            finally { guard.Unpatch(measure, HarmonyPatchType.All, guard.Id); guard.Unpatch(prepare, HarmonyPatchType.All, guard.Id); metrics = null; }
        }
    }
}
