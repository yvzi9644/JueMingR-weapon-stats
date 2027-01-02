using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Collections;
using JueMingR.Features.Blueprint;
using JueMingR.Infrastructure.Blueprint;
using JueMingR.Platform.Blueprint;
using JueMingR.Platform.Hotkeys;
using Microsoft.Xna.Framework.Input;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    // Host handoffs use the isolated library and the production input owner.
    // No simulated selection is evidence of a physical Windows gesture.
    internal static class NativeBlueprintExchangeFollowupChecks
    {
        internal static void Run(object context)
        {
            object shell = Get(context, "Shell"), input = Get(context, "Input"), host = Get(context, "Blueprint"), keys = Get(shell, "hotkeys");
            var registry = (HotkeyRegistry)Get(keys, "Registry"); var bindings = (HotkeyBindings)Get(keys, "Bindings");
            NativeQuickItemChecks.Until(() => { Call(context, "UpdateRuntime"); bindings.Poll(); return bindings.Loaded && (bool)Get(host, "CanOpenPlacedList"); });
            const string placed = "blueprint.placed-list", library = "blueprint.library";
            Require(registry.Find(placed) != null && registry.Find(placed).CanConfigure && bindings.Get(placed) == null, "placed list registers with common owner and defaults unbound");
            HotkeyChord chord; string reason; long command;
            Require(HotkeyChord.TryParse("L", out chord, out reason), "isolated binding parses");
            HotkeyChord originalLibrary = bindings.Get(library);
            Action<string, HotkeyChord> save = (id, value) =>
            {
                NativeQuickItemChecks.Until(() => { bindings.Poll(); return !bindings.Busy; });
                Require(bindings.TrySet(id, value, null, out command, out reason), "common reliable binding accepts " + id + ": " + reason);
                NativeQuickItemChecks.Until(() => { bindings.Poll(); return !bindings.Busy; });
                Require(Equals(bindings.Get(id), value), "binding activates after successful reliable save");
            };
            try
            {
                save(library, chord);
                Require(!bindings.TrySet(placed, chord, null, out command, out reason) && bindings.Get(placed) == null, "existing common conflict leaves placed list unbound");
                save(library, null); save(placed, chord);
                string path = (string)Get(Get(Get(bindings, "worker"), "storage"), "path");
                Require(HotkeyDocument.Decode(File.ReadAllBytes(path)).Entries.Any(row => row.Key == placed && row.Value == "L"), "actual isolated common hotkeys.json persists placed-list action");
                Call(shell, "CloseAndSubmitPosition");
                NativeQuickItemChecks.Sample(input, Array.Empty<Keys>()); NativeQuickItemChecks.Sample(input, Array.Empty<Keys>());
                var sampled = (HotkeyInput)Get(input, "Hotkeys");
                NativeQuickItemChecks.Sample(input, new[] { Keys.W, Keys.L, Keys.X });
                bindings.Dispatch(sampled, HotkeyContext.SinglePlayer, true);
                Require((bool)Get(Get(shell, "BlueprintPlacedUi"), "Visible"), "shared binding dispatch reaches real Host/Shell placed-list opener");
                Require(sampled.IsSuppressed((int)Keys.L) && !sampled.IsSuppressed((int)Keys.W) && !sampled.IsNew((int)Keys.X),
                    "placed-list opener consumes competing frozen edges but retains only its own registered primary");
                Call(shell, "CloseAndSubmitPosition"); NativeQuickItemChecks.Sample(input, new[] { Keys.W, Keys.L });
                bindings.Dispatch(sampled, HotkeyContext.SinglePlayer, true);
                Require(!(bool)Get(Get(shell, "State"), "Visible"), "held common action cannot reopen after explicit close");
                Console.WriteLine("PASS placed-list hotkey: default unbound, common conflict, real document persistence, common dispatch -> real Host/Shell and held suppression.");
            }
            finally
            {
                Call(shell, "CloseAndSubmitPosition"); save(placed, null); save(library, originalLibrary);
                NativeQuickItemChecks.Sample(input, Array.Empty<Keys>()); NativeQuickItemChecks.Sample(input, Array.Empty<Keys>());
            }
            NativeBlueprintExchangeLifecycleChecks.Run(context);
            NativeBlueprintPlacedListChecks.Run(context);
        }

        internal static void Batch(object context, LibraryState library, string source, string area, Action step,
            Action neutral, Action hold, Action release, Func<bool> entered)
        {
            typeof(NativeLegacyPlacementIdentityChecks).GetMethod("PrepareTrackMetadata", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, null);
            // This batch now precedes HelperNameInput. Its JSON selection is
            // the first consumer of the native tile/object import profile.
            NativeBlueprintWorldMatchChecks.InitializeMetadata();
            object host = Get(context, "Blueprint"), shell = Get(context, "Shell"), ui = Get(shell, "BlueprintUi");
            object old = Get(host, "exchangeDialog");
            string invalid = Path.Combine(area, "破损.jmbp"), helper = Path.Combine(area, "批量.json");
            File.WriteAllBytes(invalid, new byte[] { 1, 2, 3 });
            File.WriteAllText(helper, "{\"name\":\"" + new string('长', 49) + "\",\"width\":51,\"height\":2,\"tiles\":[{\"x\":0,\"y\":0,\"tileType\":1,\"frameX\":0,\"frameY\":0}]}");
            Action<BatchDialog> begin = dialog =>
            {
                Call(shell, "CloseAndSubmitPosition"); neutral(); Call(ui, "OpenLibrary");
                NativeQuickItemChecks.Until(() => { Call(host, "Poll"); return !library.Snapshot.Busy; });
                Set(host, "exchangeDialog", dialog); Call(host, "BeginImport");
                Require(dialog.Request != null, "batch obtains the real Host request and modal");
                step(); dialog.Select(); step();
            };
            Action complete = () => NativeQuickItemChecks.Until(() => { step(); return !(bool)Get(host, "ExchangeBusy"); });
            try
            {
                var mixed = new BatchDialog(source, invalid, helper, helper);
                begin(mixed); complete(); neutral();
                object batch = Get(host, "Batch");
                var errors = (IList)Get(batch, "Failures");
                Console.WriteLine("EXCHANGE BATCH " + Get(batch, "Summary") + " released=" + mixed.Paths.Count(path => path == null) +
                    " retainedBytes=" + new FileInfo(invalid).Length + " detail=" + String.Join(" | ", errors.Cast<object>()));
                Require((int)Get(batch, "Imported") == 1 && (int)Get(batch, "Duplicates") == 2 && errors.Count == 1 &&
                    errors[0].ToString().Contains("破损.jmbp") && !errors[0].ToString().Contains(area) &&
                    mixed.Paths.All(path => path == null) && File.ReadAllBytes(invalid).Length == 3,
                    "mixed legacy, damaged and long-title helper selection commits once, skips failures and preserves the source");
                Require((Guid)Get(batch, "LastAsset") == ((BlueprintCaptureFlow)Get(host, "Flow")).SelectedAssetId &&
                    (Guid)Get(ui, "pendingExchangeAsset") == Guid.Empty, "one final batch reveal after the neutral tail");
                hold();
                var slow = new BatchDialog(source, invalid, helper);
                begin(slow);
                NativeQuickItemChecks.Until(() => { step(); return entered(); });
                neutral();
                Require((bool)Get(host, "CanCancelBatch") && !(bool)Get(Get(context, "Input"), "ExternalModalBusy") &&
                    slow.Paths[0] == null && slow.Paths[1] != null, "slow source owns only the first ticket after the real neutral return");
                Call(host, "CancelBatch"); release(); complete(); neutral();
                Require(((string)Get(Get(host, "Batch"), "Summary")).Contains("未处理 3") && slow.Paths[1] != null && slow.Paths[2] != null &&
                    GetOptional(host, "batch") == null, "cancelling the held read neither opens the rest nor claims committed results");
                Call(host, "DismissBatch");
            }
            finally { release(); Set(host, "exchangeDialog", old); }
        }

        private sealed class BatchDialog : IBlueprintFileDialog
        {
            internal readonly string[] Paths;
            internal BlueprintFileDialogRequest Request;
            private BlueprintFileDialogResult result;
            internal BatchDialog(params string[] paths) { Paths = paths; }
            public bool TryShow(BlueprintFileDialogRequest request) { Request = request; return true; }
            internal void Select()
            {
                const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
                var type = typeof(WindowsBlueprintFileDialog).GetNestedType("Selection", BindingFlags.NonPublic);
                var items = (IBlueprintImportSelection)Activator.CreateInstance(type, flags, null, new object[] { Request.RequestId, Paths }, null);
                result = new BlueprintFileDialogResult(Request, BlueprintFileDialogOutcome.Selected, null, 0, null, batch: items);
            }
            public bool TryTake(out BlueprintFileDialogResult value) { value = result; result = null; return value != null; }
            public void RequestClose(Guid requestId) { }
            public void BeginStop() { }
        }
    }
}
