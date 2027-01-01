using System;
using System.Collections.Generic;
using System.Linq;
using JueMingR.Features.Blueprint;
using Microsoft.Xna.Framework.Input;
using Terraria;
using static NativeWorldTextProbe.NativeInformationChecks;
using static NativeWorldTextProbe.NativeBlueprintTrimAccumulationChecks;

namespace NativeWorldTextProbe
{
    // Real Host scene, sparse selection, native tiles and LibraryWorker. World
    // presentation here is an explicit certificate fixture, not a GPU result.
    internal static class NativeBlueprintRedChecks
    {
        private sealed class SparseRows : IReadOnlyList<BlueprintSpan>
        {
            internal int Reads;
            public int Count => 60000;
            public BlueprintSpan this[int index]
            {
                get
                {
                    int x = index % 30 * 100; Reads++;
                    return new BlueprintSpan(index / 30, x, x + 1);
                }
            }
            public IEnumerator<BlueprintSpan> GetEnumerator()
            {
                for (int i = 0; i < Count; i++) yield return this[i];
            }
            System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
        }
        internal static void Run(object context)
        {
            var rows = new SparseRows(); var index = new RedRegionMap(); index.Replace(rows); rows.Reads = 0;
            var visible = index.Visible(new BlueprintRectangle(500, 500, 550, 510)).ToArray();
            Require(visible.Length == 10 && visible.All(s => s.Left == 500) && rows.Reads < 500 &&
                index.At(500, 509) == index.At(500, 0), "visible rows seek into 60,000 spans without walking the entire scene");
            WithScene(context, scene =>
            {
                var host = scene.Host; var map = (RedRegionMap)Get(host, "redMap");
                void Start(string command)
                {
                    NativeQuickItemChecks.Sample(scene.Input, Array.Empty<Keys>());
                    Call(host, command); scene.Pointer(false, 0, 0);
                    Require((bool)Get(host, "ProjectionEditing"), "real editor entered: " + command);
                }
                void Confirm()
                {
                    NativeBlueprintInputRecoveryChecks.PresentWorld(host);
                    NativeQuickItemChecks.Sample(scene.Input, Array.Empty<Keys>());
                    Call(host, "ConfirmTrimProjection"); Call(host, "ProcessInput");
                }
                for (int x = 98; x <= 127; x++) { Main.tile[x, 40].active(true); Main.tile[x, 40].type = 1; }
                long before = scene.History.Restored.Revision;
                Start("ToggleRed");
                scene.Seal(6, 1);
                Require(!(bool)Get(host, "CanConfirmRed"), "an unselected hole inside the full blue box is protected");
                scene.Pointer(true, -2, 0); scene.Pointer(false, 25, 0);
                Require((bool)Get(host, "CanConfirmRed") && map.Regions.Count == 0, "a draft cannot authorize work");
                scene.Pointer(true, 25, 0); scene.Pointer(false, -2, 0);
                Require(!(bool)Get(host, "CanConfirmRed"), "the reverse stroke cancels the original inclusive rectangle exactly");
                scene.Pointer(true, -2, 0); scene.Pointer(false, 25, 0);
                scene.Pointer(true, 27, 0); Main.playerInventory = true; Call(host, "ProcessInput"); Main.playerInventory = false;
                scene.Pointer(false, 27, 0);
                Require((bool)Get(host, "CanConfirmRed") && !(bool)Get(host, "WorldEditorDragging"), "interruption cancels only the unfinished stroke");
                Confirm();
                Require(!(bool)Get(host, "CreatingRed") && map.Regions.Count == 2 && map.At(98, 40).Area == 2 &&
                    map.At(111, 40).Area == 15 && map.At(110, 40) == null && map.At(127, 40) == null, "committed blue box splits the edited range");
                var unchanged = map.At(98, 40); var changed = map.At(111, 40);
                Start("ToggleRed"); scene.Seal(25, 0); scene.Seal(26, 0);
                Require((bool)Get(host, "CanConfirmRed"), "equal-area replacement remains confirmable");
                Confirm();
                Require(!map.Current(changed) && map.Current(unchanged) && map.At(125, 40) == null && map.At(126, 40) != null &&
                    !(bool)Call(host, "RemoveRedRegion", changed), "stale row cannot remove an edited region");
                Start("ToggleRed"); scene.Seal(26, 0); Call(host, "ToggleRed");
                Require(map.At(126, 40) != null && !(bool)Get(host, "ProjectionEditing"), "exit discards a subtraction");
                Start("ToggleRed"); scene.Seal(26, 0);
                Require((bool)Call(host, "RetireRedRegion", map.At(126, 40)) && !(bool)Get(host, "CanConfirmRed"),
                    "completion cannot turn a draft subtraction into a new command");
                Call(host, "CancelProjection");
                var second = NativeBlueprintWorldMatchChecks.Place(host, scene.Input, scene.Entry, 113, 40, scene.Step);
                Require(map.Current(unchanged) && map.At(111, 40).Area == 2 && map.At(119, 40) == null &&
                    map.At(124, 40).Area == 1, "blue commit subtracts its entire rectangle including template holes");
                var first = scene.Target;
                Start("TrimProjection"); scene.Pointer(true, -1, 0); scene.Pointer(false, 13, 0); scene.Ready();
                long revision = (long)Get(host, "SceneRevision");
                Require(map.At(99, 40) != null && map.At(111, 40) != null && ((BlueprintProjectionMask)Get(first, "Mask")).RemovedLayerCount == 0,
                    "cross-color preview stays non-destructive while both templates are verified");
                var worker = Get(scene.Library, "worker");
                long copies = (long)Get(worker, "projectionTrimMaskCopies");
                Require((long)Get(worker, "projectionTrimWorkingBytes") >= 320, "working set includes both verified overlays");
                Confirm(); scene.WaitFrozen();
                Require((long)Get(worker, "projectionTrimMaskCopies") == copies + 2, "one final mask composition per affected blue placement");
                Require(map.Current(unchanged) && ((BlueprintProjectionMask)Get(second, "Mask")).RemovedLayerCount == 0,
                    "all frozen parts still await the same input arbitration");
                NativeQuickItemChecks.Sample(scene.Input, Array.Empty<Keys>()); Call(host, "ProcessInput");
                Require((long)Get(host, "SceneRevision") == revision + 1 && map.At(99, 40) == null && map.At(111, 40) == null &&
                    map.At(98, 40).Area == 1 && map.At(124, 40).Area == 1 &&
                    ((BlueprintProjectionMask)Get(first, "Mask")).RemovedLayerCount == 11 &&
                    ((BlueprintProjectionMask)Get(second, "Mask")).RemovedLayerCount == 8 && Main.tile[99, 40].active(),
                    "one marker-only publish edits both placements and red spans with per-instance object expansion");
                Start("RemoveProjection"); Call(host, "RemoveAllProjections");
                Require(Scene(host).Length == 0 && map.Regions.Count == 2 && map.At(119, 40) == null, "remove-all is blue only and never revives an overlap");
                NativeQuickItemChecks.Until(() => { scene.Step(); return scene.History.Saved; });
                Require(scene.History.Confirmed.Records.Count == 0 && scene.History.Confirmed.RedSpans.Count == 2 &&
                    scene.History.Confirmed.Revision > before, "red-only scene survives the real background writer");
                Start("TrimProjection"); scene.Seal(24, 0);
                Require((bool)Get(host, "CanInvokeConfirmTrim") && GetOptional(host, "trimFlight") == null, "red-only trim needs no template verification");
                Confirm(); Require(map.Regions.Count == 1 && Main.tile[124, 40].active(), "red-only trim removes no tile");
                Start("ToggleRed"); scene.Seal(-2, 0);
                Require((bool)Get(host, "CanConfirmRed"), "removing the last red cell is a valid change");
                Confirm(); Require(map.Regions.Count == 0, "last red cell can be removed");
                Start("ToggleRed"); scene.Seal(40, 0); Confirm();
                Require(map.At(140, 40) != null, "air is accepted as a marker before normal world verification");
                NativeQuickItemChecks.Until(() => { scene.Step(); return map.Regions.Count == 0 && scene.History.Saved; });
                Require(scene.History.Confirmed.RedSpans.Count == 0, "empty-region retirement saves the final empty scene");
                Start("ToggleRed"); scene.Pointer(true, -5, 0); scene.Pointer(false, -3, 2); scene.Seal(-4, 1); Confirm();
                Start("ToggleRemoveRed");
                Require(!(bool)Get(host, "CanInvokeTrim") && !(bool)Get(host, "CanCreateRed"), "removal owns its world gesture");
                scene.Seal(-4, 1);
                Require(map.At(95, 40)?.Area == 8 && (bool)Get(host, "RemovingRed"), "a hole does not select the surrounding region");
                scene.Seal(-5, 0);
                Require(map.Regions.Count == 0 && !(bool)Get(host, "ProjectionEditing"), "one real hit releases the entire connected region");
                Console.WriteLine("PASS red edits: XOR, protected holes, interruption, equal-area and zero, stale region, two-template mixed trim, red-only save and retirement.");
            });
        }
    }
}
