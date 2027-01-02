using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using JueMingR.Features.Blueprint;
using JueMingR.Features.Text;
using JueMingR.Infrastructure.Blueprint;
using JueMingR.Infrastructure.Storage;
using JueMingR.Platform.Blueprint;
using JueMingR.Platform.Hotkeys;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.GameInput;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeBlueprintExchangeLifecycleChecks
    {
        private const BindingFlags F = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        private static bool importCandidatesVisible;
        internal static void Run(object context)
        { RunCore(context, null, null); }
        internal static void Visual(object context, ProbeGraphics graphics, string output)
        { RunCore(context, graphics, output); }
        private static void RunCore(object context, ProbeGraphics graphics, string output)
        {
            object host = Get(context, "Blueprint"), input = Get(context, "Input"), shell = Get(context, "Shell"), ui = Get(shell, "BlueprintUi");
            object state = Get(shell, "State"); bool focused = true, priorSelected = FocusHelper.IsSelectedApplication;
            Vector2 pointer = Vector2.Zero;
            int wheel = 0, absoluteWheel = 0;
            int oldWidth = Main.screenWidth, oldHeight = Main.screenHeight; float oldScale = Main.UIScale;
            bool scaleChanged = false;
            var oldLibrary = (LibraryState)Get(host, "Library"); object oldDialog = Get(host, "exchangeDialog"), oldWindow = Get(input, "gameWindow"), oldForeground = Get(input, "foregroundWindow");
            Call(shell, "CloseAndSubmitPosition"); Call(host, "CancelCaptureOrDraft"); Call(host, "ClearProjection");
            NativeQuickItemChecks.Until(() => { Call(host, "Poll"); return !oldLibrary.Snapshot.Busy && !(bool)Get(host, "discardPending"); });
            ((BlueprintCaptureState)Get(host, "State")).Exit();
            // The formal scope output root is stable; each invocation must
            // retain its own mutable library so old evidence cannot seed it.
            string area = Path.Combine(Terraria.Program.SavePath, (graphics == null ? "exchange-lifecycle-" : "exchange-lifecycle-visual-") + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(area); string source = Path.Combine(area, "source.jmbp");
            WriteSource(Path.Combine(area, "seed"), source, 1);
            var files = new HeldSource();
            var library = new LibraryState(new FileBlueprintLibrary(Path.Combine(area, "templates"))); library.ConfigureExchange(files.Io, new AtomicFileDocument(Path.Combine(area, "counter.json"), 65536, true));
            var dialog = new Dialog(source); host.GetType().GetField("<Library>k__BackingField", F).SetValue(host, library); Set(host, "exchangeDialog", dialog);
            Set(input, "gameWindow", (Func<IntPtr>)(() => new IntPtr(3))); Set(input, "foregroundWindow", (Func<IntPtr>)(() => focused ? new IntPtr(3) : new IntPtr(4)));
            try
            {
                // Render uses the probe's real backbuffer-sized canvas. A
                // taller logical screen would put layout targets outside the
                // actual Draw clip even though they still exist in parts.
                Main.screenWidth = graphics == null ? 960 : graphics.GraphicsDevice.PresentationParameters.BackBufferWidth;
                Main.screenHeight = graphics == null ? 760 : graphics.GraphicsDevice.PresentationParameters.BackBufferHeight;
                // The native scale setter updates graphics state. CPU owns no
                // device and retains its existing scale; only Visual changes
                // it, and a failed setup must not retry that setter in finally.
                if (graphics != null) { Main.UIScale = 1; scaleChanged = true; }
                PlayerInput.CacheOriginalScreenDimensions();
                Action mapKeyboard = null;
                Action prepareNameControls = null;
                Keys[] pointerKeys = Array.Empty<Keys>();
                Action<Keys[], int> frame = (keys, mask) =>
                {
                    FocusHelper.IsSelectedApplication = focused;
                    Call(input, "BeginUpdate");
                    if (!(bool)Get(input, "IsFocused")) Call(shell, "CancelForFocusLoss");
                    Call(shell, "BeforeInput");
                    absoluteWheel += wheel;
                    PlayerInput.MouseInfo = new MouseState((int)pointer.X, (int)pointer.Y, absoluteWheel, (mask & 1) != 0 ? ButtonState.Pressed : ButtonState.Released,
                        (mask & 4) != 0 ? ButtonState.Pressed : ButtonState.Released, (mask & 2) != 0 ? ButtonState.Pressed : ButtonState.Released,
                        (mask & 8) != 0 ? ButtonState.Pressed : ButtonState.Released, (mask & 16) != 0 ? ButtonState.Pressed : ButtonState.Released);
                    PlayerInput.ScrollWheelDelta = PlayerInput.ScrollWheelDeltaForUI = wheel;
                    PlayerInput.Triggers.Reset();
                    if (mapKeyboard == null) PlayerInput.Triggers.Current.Up = true;
                    // The real MouseInput postfix freezes the physical sample
                    // before general mapping can consume its game actions.
                    // Library gestures read that owner, not MouseInfo directly.
                    var mouseKeys = new List<string>();
                    for (int button = 0; button < 5; button++) if ((mask & (1 << button)) != 0) mouseKeys.Add("Mouse" + (button + 1));
                    Call(input, "AfterNativeMouse", mouseKeys);
                    Require((bool)Get(input, "RawMouseLeft") == ((mask & 1) != 0) && (bool)Get(input, "RawMouseRight") == ((mask & 2) != 0),
                        "real native mouse stage publishes the exact physical left/right sample before mapping");
                    mapKeyboard?.Invoke();
                    Call(input, "AfterMapping"); Main.keyState = new KeyboardState(keys); Call(input, "AfterKeyboardRefresh");
                    Call(shell, "ProcessInput"); Call(context, "UpdateRuntime");
                    prepareNameControls?.Invoke();
                    // CPU has no graphics device. It executes the actual entire
                    // unavailable cleanup path, but cannot certify active GPU
                    // preparation/drawing. Visual executes those same consumers
                    // on every frame, without replacing Ready or render methods.
                    bool unavailable = !(bool)Get(shell, "CanPresentNow") || (bool)Get(input, "ExternalModalBusy") ||
                        (bool)Get(ui, "TemporarilySuspended") && !(bool)Get(input, "CanUseInput");
                    if (graphics != null || unavailable)
                    {
                        Call(context, "UpdateShell"); Call(shell, "BeginPointerLayer");
                        if (graphics != null) graphics.Render(() => Call(shell, "DrawLayer"), Main.UIScaleMatrix);
                        else Call(shell, "DrawLayer");
                        Call(shell, "EndPointerLayer");
                    }
                    Require(!(bool)Get(shell, "Failed"), "complete Host/Shell consumer frame stays healthy");
                };
                Action step = () => frame(Array.Empty<Keys>(), 0);
                Action neutral = () => { step(); step(); };
                Action<string, Guid?> clickVisible = (command, asset) =>
                {
                    Action pointerStep = () => frame(pointerKeys, 0);
                    // All three real controls use the same actual scroll and
                    // clipping prerequisites. Reacquire parts after each wheel
                    // frame; offscreen parts are layout, not clickable proof.
                    bool reached = false;
                    for (int scrollFrame = 0; scrollFrame < 80; scrollFrame++)
                    {
                        // Scrolling exposes real preview work. Let that current
                        // page finish before freezing a new press geometry;
                        // this waits before the only click, never retries it.
                        NativeQuickItemChecks.Until(() => { pointerStep(); return (bool)Get(ui, "ready") && !(bool)Get(ui, "dirty") && !library.Snapshot.Busy; });
                        object part = ((IEnumerable)Get(ui, "parts")).Cast<object>().First(p => Get(p, "Command").ToString() == command && (bool)Get(p, "Enabled") &&
                            (!asset.HasValue || (Guid)Get(p, "AssetId") == asset.Value));
                        object rect = Get(Get(part, "Element"), "Rect"), view = Get(ui, "view"), clip = Get(ui, "hitClip");
                        float left = (float)Get(view, "X") + (float)Get(rect, "X"), top = (float)Get(view, "Y") + (float)Get(rect, "Y") -
                            ((bool)Get(part, "Fixed") ? 0 : (float)Get(state, "Scroll"));
                        float width = (float)Get(rect, "Width"), height = (float)Get(rect, "Height");
                        float clipLeft = (float)Get(clip, "X"), clipTop = (float)Get(clip, "Y"), clipWidth = (float)Get(clip, "Width"), clipHeight = (float)Get(clip, "Height");
                        float x = left + (command == "Card" ? 5 : width / 2), y = top + height / 2;
                        bool fits = height + 4 <= clipHeight ? top >= clipTop + 2 && top + height <= clipTop + clipHeight - 2 : y >= clipTop + 2 && y < clipTop + clipHeight - 2;
                        if (fits && x >= clipLeft && x < clipLeft + clipWidth)
                        { pointer = new Vector2(x, y); reached = true; break; }
                        pointer = new Vector2(clipLeft + clipWidth / 2, clipTop + clipHeight / 2);
                        float beforeScroll = (float)Get(state, "Scroll");
                        wheel = y < clipTop + clipHeight / 2 ? 120 : -120; pointerStep(); wheel = 0;
                        Require((float)Get(state, "Scroll") != beforeScroll, "actual shell wheel must advance toward the clipped " + command + " control");
                    }
                    Require(reached, "the " + command + " control becomes reachable through actual shell scrolling");
                    pointerStep(); object hovered = GetOptional(ui, "hovered");
                    Require((bool)Get(input, "CanStartActions") && hovered != null && Get(hovered, "Command").ToString() == command && (bool)Get(hovered, "Enabled") &&
                        (!asset.HasValue || (Guid)Get(hovered, "AssetId") == asset.Value),
                        "the actual drawn " + command + " control is enabled and hit by the current physical pointer before press");
                    frame(pointerKeys, 1); pointerStep(); pointer = Vector2.Zero;
                };
                Action open = () =>
                {
                    focused = true; neutral(); Call(ui, "OpenLibrary");
                    NativeQuickItemChecks.Until(() => { Call(host, "Poll"); return !library.Snapshot.Busy; });
                    Call(host, "BeginImport"); Require(dialog.Request != null, "real Host admits this exact import and acquires its native modal");
                };
                Action complete = () => NativeQuickItemChecks.Until(() => { step(); return !(bool)Get(host, "ExchangeBusy"); });
                open(); long presentation = (long)Get(ui, "ExchangePresentationGeneration"); focused = false; step();
                long read = (long)Get(ui, "readGeneration"); step(); step();
                Require(!(bool)Get(state, "Visible") && (long)Get(ui, "ExchangePresentationGeneration") == presentation && (long)Get(ui, "readGeneration") == read,
                    "actual lost focus survives AfterUpdate/pointer/draw cleanup without retiring intent or repeating read requests");
                dialog.Select(); complete();
                Require(library.TryList(901, 0), "completed import frees ordinary slot"); var page = NativeBlueprintLibraryWait.AcceptedList(library, "exchange import result").Page;
                Require(page.TotalCount == 1, "real import published one healthy asset: " + GetOptional(host, "projectionFeedback")); Guid imported = page.Entries.Single().AssetId;
                focused = true; frame(new[] { Keys.A }, 0);
                Require(!(bool)Get(state, "Visible") && !(bool)Get(input, "CanStartActions"), "successful import waits for actual held-key release after refocus");
                for (int button = 0; button < 5; button++)
                { frame(Array.Empty<Keys>(), 1 << button); Require(!(bool)Get(state, "Visible") && (bool)Get(input, "ExternalModalBusy"), "Mouse" + (button + 1) + " tail cannot reveal or admit new actions"); }
                step(); Require(!(bool)Get(state, "Visible") && !(bool)Get(input, "CanStartActions") && !PlayerInput.Triggers.Current.Up,
                    "real neutral sample itself remains consumed and does not reopen");
                step(); AssertSelected(state, ui, host, imported, "success before neutral reveals exact asset at next legal sample");
                neutral(); AssertSelected(state, ui, host, imported, "completed return remains stable across later complete frames");
                if (graphics != null)
                {
                    NativeQuickItemChecks.Until(() =>
                    {
                        step(); var current = library.Snapshot.Page;
                        return (bool)Get(ui, "ready") && !(bool)Get(ui, "dirty") && !(bool)Get(ui, "wantList") && !library.Snapshot.Busy && current != null &&
                            current.Generation == (long)Get(ui, "listGeneration") && current.Entries.Any(entry => entry.AssetId == imported) &&
                            ((IEnumerable)Get(ui, "parts")).Cast<object>().Any(part => (bool)Get(part, "Card") && (Guid)Get(part, "AssetId") == imported);
                    });
                    AssertSelected(state, ui, host, imported, "the rendered current-generation library page contains the exact returned asset");
                    graphics.Image(Path.Combine(output, "exchange-return-success.png"), () => Call(shell, "DrawLayer"), Main.UIScaleMatrix, Main.screenWidth, Main.screenHeight);
                }
                NativeQuickItemChecks.Until(() => { Call(host, "Poll"); return !library.Snapshot.Busy; });
                Require(library.TryRename(imported, page.Entries.Single().MetadataIdentity, "保留的本地名称"), "fixture reliably renames the already imported local asset");
                NativeQuickItemChecks.Until(() => { Call(host, "Poll"); return !library.Snapshot.Busy; });

                // Hold the real external OpenSource call, not a success mock:
                // the modal returns and its neutral tail finishes before IO.
                files.Hold(); open(); step();
                Require((bool)Get(input, "IsFocused") && !(bool)Get(state, "Visible"), "focused modal takes actual controls down without an OS focus-loss sample");
                dialog.Select(); step(); NativeQuickItemChecks.Until(() => files.Entered.IsSet);
                neutral(); Require((bool)Get(input, "CanStartActions") && (bool)Get(host, "ExchangeBusy") && !(bool)Get(state, "Visible"), "neutral can finish while real source IO remains held");
                frame(new[] { Keys.W }, 0);
                files.Release();
                NativeQuickItemChecks.Until(() =>
                {
                    frame(new[] { Keys.W }, 0);
                    Require(Main.keyState.IsKeyDown(Keys.W) &&
                        !((JueMingR.Platform.Hotkeys.HotkeyInput)Get(input, "Hotkeys")).IsSuppressed((int)Keys.W),
                        "an unrenamed import receipt cannot acquire a later movement key");
                    return !(bool)Get(host, "ExchangeBusy");
                });
                frame(new[] { Keys.W }, 0); AssertSelected(state, ui, host, imported, "healthy duplicate after neutral returns to the original exact asset");
                step();
                NativeQuickItemChecks.Until(() => { Call(host, "Poll"); return !library.Snapshot.Busy; });
                Require(library.TryList(902, 0), "duplicate leaves the ordinary list available");
                var duplicate = NativeBlueprintLibraryWait.AcceptedList(library, "healthy duplicate local name").Page;
                Require(duplicate.TotalCount == 1 && duplicate.Entries.Single().Name == "保留的本地名称", "healthy duplicate preserves local name and does not add an asset");
                foreach (bool failure in new[] { false, true })
                {
                    open(); step(); dialog.End(failure); complete(); neutral();
                    Require(!(bool)Get(state, "Visible"), "cancelled/failed import never opens library through later Shell consumers");
                }
                // With no intervening shell frame, success can already be
                // queued on a still-visible page. Its actual F5 close wins.
                open(); dialog.Select();
                NativeQuickItemChecks.Until(() => { Call(host, "Poll"); return !(bool)Get(host, "ExchangeBusy"); });
                NativeQuickItemChecks.Sample(input, Array.Empty<Keys>()); NativeQuickItemChecks.Sample(input, Array.Empty<Keys>());
                frame(new[] { Keys.F5 }, 0); step();
                Require(!(bool)Get(state, "Visible") && !(bool)Get(ui, "Submenu"), "same-frame actual F5 close retires a queued successful result");
                var otherWindow = new BlueprintProjectionWindow(new BlueprintProjectionIdentity(Guid.NewGuid(), Guid.NewGuid(), "fixture-other", 1, 2), 1,
                    new CaptureSummary { Width = 1, Height = 1, ContentCount = 1 }, new BlueprintProjectionBounds(0, 0, 1, 1), new[] { new CaptureCell { Layers = CaptureLayer.Tile, TileType = 2 } }, Array.Empty<CaptureObject>());
                var other = NativeBlueprintProjectionVisualChecks.Save(library, otherWindow);
                // The next-page counterexample must have a real second page,
                // otherwise the worker correctly clamps it back to zero.
                for (int tile = 3; tile <= 7; tile++)
                    NativeBlueprintProjectionVisualChecks.Save(library, new BlueprintProjectionWindow(new BlueprintProjectionIdentity(Guid.NewGuid(), Guid.NewGuid(), "fixture-" + tile, 1, tile), 1,
                        new CaptureSummary { Width = 1, Height = 1, ContentCount = 1 }, new BlueprintProjectionBounds(0, 0, 1, 1), new[] { new CaptureCell { Layers = CaptureLayer.Tile, TileType = (ushort)tile } }, Array.Empty<CaptureObject>()));
                foreach (string intent in new[] { "F5", "Back", "Card", "Name", "Page", "PlacedList", "Session" })
                {
                    files.Hold(); open(); step(); dialog.Select(); step(); NativeQuickItemChecks.Until(() => files.Entered.IsSet);
                    // Exactly one trustworthy neutral sample must suffice.
                    // A second empty frame would conceal later Shell cleanup
                    // overwriting State.Update's already sampled F5 release.
                    step(); Require(!(bool)Get(input, "ExternalModalBusy") && !(bool)Get(input, "CanStartActions") && !(bool)Get(state, "Visible") && (bool)Get(host, "ExchangeBusy"),
                        "one real neutral frame stays consumed and hidden while source IO is held");
                    frame(new[] { Keys.F5 }, 0);
                    Require((bool)Get(input, "CanStartActions") && (bool)Get(state, "Visible") && (bool)Get(host, "ExchangeBusy"),
                        "the immediate first legal F5 opens controls after that single neutral frame, before IO completes");
                    step();
                    // Select a real visible page for the other-card gesture.
                    // This is read preparation; it does not perform navigation.
                    if (intent == "Card" || intent == "Name") Call(ui, "RequestList", 0, (Guid?)other.AssetId);
                    if (graphics != null) NativeQuickItemChecks.Until(() => { step(); return !(bool)Get(ui, "dirty") && (bool)Get(ui, "ready") && !library.Snapshot.Busy; });
                    if (intent == "Page")
                    {
                        PageIntentFacts("before-preparation", library, ui);
                        var preparedPage = library.Snapshot.Page;
                        if (preparedPage == null || preparedPage.PageIndex != 0 || preparedPage.TotalCount < 7 || preparedPage.Generation != (long)Get(ui, "listGeneration") || (bool)Get(ui, "wantList"))
                        {
                            // CPU does not perform active GPU preparation. Its
                            // direct Next command still needs the same real
                            // page-zero read as a visible Next button; do not
                            // derive that premise from an old Snapshot page.
                            Call(ui, "RequestList", 0, (Guid?)null); Call(ui, "RequestWork");
                            NativeQuickItemChecks.Until(() =>
                            {
                                Call(host, "Poll"); Call(ui, "PollReceipts");
                                var currentPage = library.Snapshot.Page;
                                return !library.Snapshot.Busy && !(bool)Get(ui, "wantList") && currentPage != null && currentPage.Generation == (long)Get(ui, "listGeneration");
                            });
                        }
                        preparedPage = library.Snapshot.Page;
                        PageIntentFacts("before-next", library, ui);
                        Require(preparedPage != null && preparedPage.PageIndex == 0 && preparedPage.TotalCount >= 7 && preparedPage.Generation == (long)Get(ui, "listGeneration") && !(bool)Get(ui, "wantList"), "later-page oracle starts from a current real page zero with a second page");
                    }
                    long frozen = (long)Get(ui, "ExchangePresentationGeneration");
                    Guid sentinel = Guid.NewGuid(); ((BlueprintCaptureFlow)Get(host, "Flow")).SelectedAssetId = sentinel;
                    if (intent == "F5") frame(new[] { Keys.F5 }, 0);
                    else if (intent == "Back" || intent == "Card" || intent == "Name" || intent == "Page")
                    {
                        string command = intent == "Page" ? "Next" : intent;
                        var partType = host.GetType().Assembly.GetType("JueMingR.TerrariaHost.F5.BlueprintLibraryPart", true);
                        // Name editing is intentionally disabled during a live
                        // exchange. CPU exercises its owner-command retirement;
                        // do not invent an enabled native hit for that case.
                        if (graphics == null || intent == "Name")
                        {
                            object part = Activator.CreateInstance(partType, true); Set(part, "AssetId", other.AssetId);
                            Set(part, "Command", Enum.Parse(partType.GetField("Command", F).FieldType, command)); Call(ui, "Execute", part);
                        }
                        else
                            clickVisible(command, intent == "Card" ? (Guid?)other.AssetId : null);
                        if (intent == "Page")
                        {
                            PageIntentFacts("after-next", library, ui);
                            Require((int)Get(ui, "requestedPage") == 1, "actual Next requests page one before the held import completes");
                        }
                    }
                    else if (intent == "PlacedList") Call(host, "OpenPlacedList");
                    else if (intent == "Session")
                    {
                        Main.gameMenu = true; step(); Main.gameMenu = false; step();
                        NativeQuickItemChecks.Until(() => { Call(context, "UpdateRuntime"); return (bool)Get(host, "HasSession"); });
                    }
                    Require((long)Get(ui, "ExchangePresentationGeneration") > frozen, "later " + intent + " retires the frozen display intent");
                    files.Release(); complete(); step();
                    if (intent == "Page") PageIntentFacts("after-import-completion", library, ui);
                    if (intent == "Card" || intent == "Name") Require((Guid)Get(ui, "selected") == other.AssetId, "late imported receipt cannot steal later " + intent);
                    else if (intent == "Page") Require((int)Get(ui, "requestedPage") == 1, "late imported receipt cannot override later page");
                    else Require(!(bool)Get(ui, "Submenu"), "late receipt cannot recreate retired library after " + intent);
                    Require(((BlueprintCaptureFlow)Get(host, "Flow")).SelectedAssetId != imported, "late success cannot overwrite newer world selection after " + intent);
                }
                if (graphics == null)
                {
                    // Direct owner handoff with real files/input/Shell updates.
                    // The established CPU font/layout seam supplies legal page
                    // geometry only; no device, fake Ready or native click is
                    // claimed for these materials handoff cases.
                    var originalFont = Terraria.GameContent.FontAssets.MouseText;
                    try
                    {
                        FiniteCostChecks.SetCpuFont(10);
                        foreach (int handoff in Enumerable.Range(0, 4))
                        {
                            bool ordinary = handoff >= 2, queued = (handoff & 1) != 0;
                            string stem = (ordinary ? "world-materials-" : "materials-") + (queued ? "queued" : "late");
                            string incoming = Path.Combine(area, stem + ".jmbp");
                            // Two adjacent ordinary ore cells are distinct from
                            // the earlier one-cell assets, without incomplete
                            // furniture/object fixtures masquerading as imports.
                            WriteSource(Path.Combine(area, stem + "-seed"), incoming, (ushort)(ordinary ? queued ? 7 : 6 : queued ? 9 : 8), ordinary ? 2 : 1);
                            Call(shell, "CloseAndSubmitPosition"); neutral();
                            Require(library.TryList(9300, 0), "materials fixture loads a real full parent page");
                            var parent = NativeBlueprintLibraryWait.AcceptedList(library, "materials parent page").Page;
                            Require(parent.Entries.Count == 6, "materials parent has six real entries for meaningful scroll");
                            LibraryEntry a = parent.Entries.First();
                            Call(ui, "OpenLibrary"); Call(ui, "ShowSaved", a.AssetId); Call(ui, "RequestWork");
                            NativeQuickItemChecks.Until(() =>
                            {
                                Call(host, "Poll"); Call(ui, "PollReceipts");
                                return !library.Snapshot.Busy && library.Snapshot.Page?.Generation == (long)Get(ui, "listGeneration");
                            });
                            object layout = Get(state, "Layout"), painter = Get(shell, "renderer");
                            Call(layout, "SetBlueprintLibraryVisible", true); Call(painter, "RefreshResources");
                            Call(painter, "Prepare", state, (float)Main.screenWidth, (float)Main.screenHeight, Main.UIScaleMatrix.M11);
                            var layoutType = host.GetType().Assembly.GetType("JueMingR.TerrariaHost.F5.BlueprintLibraryLayout", true);
                            float parentHeight = (float)layoutType.GetMethod("Height", F).Invoke(null, new object[] { library.Snapshot.Page.Entries.Count });
                            Call(layout, "SetBlueprintContentHeight", parentHeight);
                            Call(state, "ScrollTo", (float)Get(layout, "MaxScroll") / 2);
                            Require((float)Get(state, "Scroll") > 0, "public CPU layout produces a legal nonzero parent scroll");

                            Set(host, "exchangeDialog", new Dialog(incoming));
                            var materialsDialog = (Dialog)Get(host, "exchangeDialog");
                            files.Hold(); Call(host, "BeginImport");
                            Require(materialsDialog.Request != null, "new distinct B import is accepted before the materials handoff");
                            Guid request = materialsDialog.Request.RequestId;
                            step(); materialsDialog.Select(); step(); NativeQuickItemChecks.Until(() => files.Entered.IsSet);
                            step(); Require(!(bool)Get(input, "CanStartActions") && !(bool)Get(state, "Visible"), "single trustworthy neutral sample does not issue a materials action");
                            frame(new[] { Keys.F5 }, 0); step();
                            Require((bool)Get(input, "CanStartActions") && (bool)Get(state, "Visible") && (bool)Get(host, "ExchangeBusy"), "F5 reopens the same parent while B IO remains held");
                            // Freeze the real post-F5 baseline, rather than
                            // assuming import-time setup survived the Shell.
                            int parentPage = (int)Get(ui, "requestedPage"), parentTab = (int)Get(state, "Page");
                            float parentScroll = (float)Get(state, "Scroll"); Guid? parentSelection = (Guid?)GetOptional(ui, "selected");
                            Require(parentPage == library.Snapshot.Page.PageIndex && parentSelection == a.AssetId && parentScroll > 0 && parentScroll <= (float)Get(layout, "MaxScroll"),
                                "materials handoff starts on the actual valid post-F5 page, nonzero scroll and A selection");
                            long beforeMaterials = (long)Get(ui, "ExchangePresentationGeneration");
                            BlueprintExchangeReceipt completed = null;
                            Action awaitResult = () =>
                            {
                                // Observe the real immutable result without
                                // taking it away from its normal Host consumer.
                                NativeQuickItemChecks.Until(() =>
                                {
                                    if (library.ExchangePhase != BlueprintExchangePhase.Completed) return false;
                                    completed = GetOptional(Get(library, "worker"), "exchangeReceipt") as BlueprintExchangeReceipt; return completed != null;
                                });
                                Require(completed.RequestId == request && completed.Kind == BlueprintExchangeKind.Import && completed.Status == BlueprintExchangeStatus.Completed &&
                                    completed.AssetId != a.AssetId && completed.AssetId != imported && File.Exists(new NativeBlueprintPackageFixture(Path.Combine(area, "templates"), completed.AssetId).FileName),
                                    "distinct B really commits a new asset; materials navigation does not cancel or disguise a duplicate");
                                Require((Guid)Get(host, "exchangeRequest") == request, "materials retirement leaves the exact file request with its normal Host owner");
                                Call(host, "Poll");
                                Require(!(bool)Get(host, "ExchangeBusy") && (Guid)Get(host, "exchangeRequest") == Guid.Empty && (string)GetOptional(host, "projectionFeedback") == "蓝图已导入",
                                    "normal Host result consumption retires its request and retains reliable B success feedback");
                            };
                            if (queued)
                            {
                                files.Release(); awaitResult();
                                Require((Guid)Get(ui, "pendingExchangeAsset") == completed.AssetId, "B positioning is genuinely queued before the newer materials request");
                            }
                            // No intervening Card, Name or page operation may
                            // accidentally retire B before the material request.
                            if (ordinary) Call(host, "OpenMaterials");
                            else Call(shell, "OpenBlueprintTemplateMaterials", a, Call(ui, "MaterialsAnchor", a.AssetId));
                            object materials = Get(shell, "BlueprintMaterialsUi");
                            Require((bool)Get(materials, "Visible") && Get(materials, "Source").ToString() == (ordinary ? "F5" : "Library") &&
                                (Guid)Get(materials, "AssetId") == (ordinary ? Guid.Empty : a.AssetId) && (!ordinary || (long)Get(materials, "Selected") == 0) &&
                                (long)Get(ui, "ExchangePresentationGeneration") > beforeMaterials && (Guid)Get(ui, "pendingExchangeAsset") == Guid.Empty,
                                "accepted template or ordinary Host materials retires old positioning while keeping its original scope");
                            if (!queued) { files.Release(); awaitResult(); }
                            Action parentUnchanged = () => Require((bool)Get(state, "Visible") && (bool)Get(ui, "Submenu") && (int)Get(state, "Page") == parentTab &&
                                (int)Get(ui, "requestedPage") == parentPage && (float)Get(state, "Scroll") == parentScroll && (Guid?)GetOptional(ui, "selected") == parentSelection,
                                "normal UI processing and materials close preserve the exact parent page, scroll and selection");
                            step(); step(); Call(materials, "ReadSnapshot");
                            Require((bool)Get(materials, "Visible") && (Guid)Get(materials, "AssetId") == (ordinary ? Guid.Empty : a.AssetId) &&
                                Get(materials, "Source").ToString() == (ordinary ? "F5" : "Library"), "B success cannot replace the accepted material source");
                            parentUnchanged(); frame(new[] { Keys.F5 }, 0); step();
                            Require(!(bool)Get(materials, "Visible"), "normal Shell F5 close consumes the modal transition before parent resume");
                            parentUnchanged();
                        }
                    }
                    finally { Terraria.GameContent.FontAssets.MouseText = originalFont; Call(Get(shell, "renderer"), "RefreshResources"); }
                    Console.WriteLine("PASS template and ordinary Host materials CPU handoff: distinct B Completed before/after materials acceptance; Host success retained, queued positioning retired, valid post-F5 page/nonzero scroll/A selection preserved through normal processing and Shell modal close/resume. GPU/physical Materials click NOT_EXECUTED.");
                }
                NativeBlueprintExchangeFollowupChecks.Batch(context, library, source, area, step, neutral, files.Hold, files.Release, () => files.Entered.IsSet);
                HelperNameInput(context, host, ui, state, library, area, frame, step, value => focused = value,
                    mapping => mapKeyboard = mapping, graphics == null ? prepare => prepareNameControls = prepare : (Action<Action>)null,
                    (command, keys) =>
                    {
                        pointerKeys = keys;
                        try { clickVisible(command, null); }
                        finally { pointerKeys = Array.Empty<Keys>(); }
                    });
                Console.WriteLine("PASS exchange Host lifecycle (" + (graphics == null ? "CPU unavailable Shell consumers and direct view commands; active GPU path separate" : "complete Shell update/pointer/real Draw and enabled view clicks; Name owner command only") + "): observed focus loss, focused modal, both real-IO/neutral orders, success/healthy duplicate/local name, all Mouse1-5 tails, cancel/failure, actual F5 and newer Back/Card/Name/Page/PlacedList/session intent.");
            }
            finally
            {
                files.Release(); Call(ui, "Suspend"); FocusHelper.IsSelectedApplication = true;
                if (Get(input, "ExternalModalState").ToString() == "ModalOwned") Call(input, "ReturnExternalModal", (Guid)Get(input, "externalModalRequest"));
                NativeQuickItemChecks.Sample(input, Array.Empty<Keys>()); NativeQuickItemChecks.Sample(input, Array.Empty<Keys>());
                Call(shell, "CloseAndSubmitPosition");
                Set(host, "exchangeDialog", oldDialog); host.GetType().GetField("<Library>k__BackingField", F).SetValue(host, oldLibrary); Set(input, "gameWindow", oldWindow); Set(input, "foregroundWindow", oldForeground); library.Dispose(); files.Dispose();
                FocusHelper.IsSelectedApplication = priorSelected; Main.screenWidth = oldWidth; Main.screenHeight = oldHeight;
                if (scaleChanged) Main.UIScale = oldScale;
                PlayerInput.CacheOriginalScreenDimensions();
                // The naming fixture leaves its Host session on purpose. Reopen
                // with the original library restored and let real scene recovery
                // finish before the next case uses its placed-list admission.
                if (!(bool)Get(host, "HasSession"))
                {
                    Call(host, "OnSessionStarted");
                    NativeQuickItemChecks.Until(() => { Call(host, "Poll"); return (bool)Get(host, "ProjectionPersistenceReady"); });
                }
            }
        }
        private static void HelperNameInput(object context, object host, object ui, object state, LibraryState library, string area,
            Action<Keys[], int> frame, Action step, Action<bool> focus, Action<Action> mapping, Action<Action> prepareCpu,
            Action<string, Keys[]> clickVisible)
        {
            typeof(NativeLegacyPlacementIdentityChecks).GetMethod("PrepareTrackMetadata", F).Invoke(null, null);
            NativeBlueprintWorldMatchChecks.InitializeMetadata();
            var text = Get(ui, "TextInput");
            var nativeIme = text.GetType().GetNestedType("NativeIme", BindingFlags.NonPublic);
            var patch = new HarmonyLib.Harmony("JueMingR.Tests.Blueprint.ImportNameKeyboardTail");
            patch.Patch(nativeIme.GetMethod("Toggle", F), new HarmonyLib.HarmonyMethod(typeof(NativeBlueprintLibraryUiChecks).GetMethod("ImeToggle", F)));
            patch.Patch(nativeIme.GetProperty("Composition", F).GetGetMethod(true), new HarmonyLib.HarmonyMethod(typeof(NativeBlueprintLibraryUiChecks).GetMethod("ImeEmpty", F)));
            patch.Patch(nativeIme.GetProperty("Candidates", F).GetGetMethod(true), new HarmonyLib.HarmonyMethod(typeof(NativeBlueprintExchangeLifecycleChecks).GetMethod(nameof(ImportCandidateWindow), F)));
            object shell = Get(context, "Shell"), input = Get(context, "Input"), combat = Get(context, "Combat"), settings = Get(combat, "Settings");
            var hotkeys = (HotkeyInput)Get(input, "Hotkeys");
            var bindings = (HotkeyBindings)Get(Get(shell, "hotkeys"), "Bindings");
            const string facing = "combat.facing";
            var originalBinding = bindings.Get(facing);
            var chroma = Main.ChromaPainter;
            var originalFont = Terraria.GameContent.FontAssets.MouseText;
            var keysByAction = PlayerInput.CurrentProfile.InputModes[InputMode.Keyboard].KeyStatus;
            string[] mappedActions = { "MouseLeft", "Jump", "Inventory" };
            var originalMappings = mappedActions.Select(action => keysByAction[action].ToArray()).ToArray();
            var keyboard = typeof(PlayerInput).GetMethod("KeyboardInput", F);
            bool nativeUse = false, nativeJump = false, nativeInventory = false, nativeUp = false;
            Action<HotkeyChord> bind = chord =>
            {
                NativeQuickItemChecks.Until(() => { bindings.Poll(); return bindings.Loaded && !bindings.Busy; });
                if (Equals(bindings.Get(facing), chord)) return;
                Require(bindings.TrySet(facing, chord, null, out long _, out string reason), "common binding accepts the legal combat chord: " + reason);
                NativeQuickItemChecks.Until(() => { bindings.Poll(); return !bindings.Busy; });
                Require(Equals(bindings.Get(facing), chord), "combat chord is active after the reliable binding write");
            };
            var walking = new[] { Keys.W };
            Action<Keys> textPress = key =>
            {
                Main.keyCount = 1; Main.keyInt[0] = (int)key; Main.keyString[0] = "";
                frame(new[] { Keys.W, key }, 0);
            };
            try
            {
                Require(HotkeyChord.TryParse("Enter", out var enterChord, out _), "Enter is a legal common combat binding");
                bind(enterChord);
                Main.ChromaPainter = new Terraria.GameContent.ChromaHotkeyPainter();
                foreach (string action in mappedActions)
                {
                    keysByAction[action].Add("Enter");
                    keysByAction[action].Add("Escape");
                }
                mapping(() =>
                {
                    // Vanilla maps the previous cached keys while the prefix's
                    // WritingText still holds and refreshes raw keys later.
                    PlayerInput.MouseKeys.Clear();
                    keyboard.Invoke(null, null);
                    nativeUse = PlayerInput.Triggers.Current.MouseLeft; nativeJump = PlayerInput.Triggers.Current.Jump;
                    nativeInventory = PlayerInput.Triggers.Current.Inventory; nativeUp = PlayerInput.Triggers.Current.Up;
                    PlayerInput.WritingText = false;
                });
                NativeQuickItemChecks.Until(() => { Call(combat, "Poll"); return (bool)Call(combat, "CanConfigure", 5); });
                var exits = new[] { "confirm", "escape", "mouse-confirm", "mouse-cancel", "f5", "session" };
                foreach (string exit in exits)
                {
                    step(); step(); Call(ui, "OpenLibrary");
                    string source = Path.Combine(area, "long-name-" + exit + ".json");
                    int width = 28 + Array.IndexOf(exits, exit);
                    File.WriteAllText(source, "{\"name\":\"" + new string('长', 49) + "\",\"width\":" + width + ",\"height\":2,\"tiles\":[{\"x\":0,\"y\":0,\"tileType\":1,\"frameX\":0,\"frameY\":0}]}");
                    var dialog = new Dialog(source); Set(host, "exchangeDialog", dialog);
                    NativeQuickItemChecks.Until(() => { Call(host, "Poll"); return !library.Snapshot.Busy; });
                    Call(host, "BeginImport");
                    Require(dialog.Request != null, "Host admits Helper naming for " + exit + " through the original file dialog: " + GetOptional(host, "ExchangeDisabledReason"));
                    Guid request = dialog.Request.RequestId;
                    step(); dialog.Select();
                    NativeQuickItemChecks.Until(() => { step(); return (Guid)Get(ui, "importNameRequest") == request && (bool)Get(state, "Visible"); });
                    long generation = (long)Get(ui, "ExchangePresentationGeneration");
                    string localName = exit == "mouse-confirm" ? "本地有效名称2" : "本地有效名称";
                    var editor = (TextEditBuffer)Get(ui, "Editor"); editor.Insert(localName);
                    frame(walking, 0);
                    Require((bool)Get(text, "Owned") && library.ExchangePhase == BlueprintExchangePhase.AwaitingName, "prepared import owns existing text lease while the sealed stage waits");
                    long acceptedBeforeEnter = 0;
                    if (exit == "confirm")
                    {
                        importCandidatesVisible = true; textPress(Keys.Enter);
                        importCandidatesVisible = false; textPress(Keys.Enter);
                        Require((bool)Get(text, "Owned") && ReferenceEquals(editor, Get(ui, "Editor")) &&
                            (Guid)Get(ui, "importNameRequest") == request && library.ExchangePhase == BlueprintExchangePhase.AwaitingName,
                            "IME candidate confirmation and that same held Enter leave the exact naming continuation awaiting input");
                        frame(walking, 0);
                        focus(false); step();
                        Require(!(bool)Get(text, "Owned") && ReferenceEquals(editor, Get(ui, "Editor")) && editor.Text == localName, "temporary focus loss releases IME and keeps this exact local draft");
                        focus(true); step(); step(); frame(walking, 0);
                        acceptedBeforeEnter = (long)Get(settings, "AcceptedCommandId");
                        textPress(Keys.Enter);
                        Require(!(bool)Get(text, "Owned") && (Guid)Get(ui, "importNameRequest") == Guid.Empty,
                            "the real queued Enter reaches the sealed naming command and releases the text lease");
                        long afterText = (long)Get(settings, "AcceptedCommandId");
                        var held = new[] { Keys.W, Keys.Enter };
                        frame(held, 0); frame(held, 0);
                        // A refreshed empty cache without a native mapping is
                        // possible on an inactive Update. It cannot end the hold.
                        Call(input, "BeginUpdate"); Main.keyState = default(KeyboardState); Call(input, "AfterKeyboardRefresh");
                        Require(!hotkeys.Reliable && hotkeys.IsDown((int)Keys.Enter), "skipped native mapping is not release proof");
                        frame(held, 0); frame(held, 0);
                        Console.WriteLine("HELPER ENTER outside F5 combat accepted " + acceptedBeforeEnter + " -> " + afterText +
                            ", held native use=" + nativeUse + " jump=" + nativeJump + " inventory=" + nativeInventory + " up=" + nativeUp);
                        Require(afterText == acceptedBeforeEnter && !nativeUse && !nativeJump && !nativeInventory && nativeUp && hotkeys.IsDown((int)Keys.Enter),
                            "one actual Enter press confirms only the name, never toggles combat or maps held vanilla actions, and keeps W");
                        Require((long)Get(ui, "ExchangePresentationGeneration") == generation, "name confirmation retains final selection rights for the exact request");
                    }
                    else if (exit == "escape")
                    {
                        textPress(Keys.Escape);
                        Require(!(bool)Get(text, "Owned") && !hotkeys.IsNew((int)Keys.Escape) && (Guid)Get(ui, "importNameRequest") == Guid.Empty,
                            "actual Escape cancels exactly the named request and consumes its frozen edge");
                        var held = new[] { Keys.W, Keys.Escape };
                        frame(held, 0); frame(held, 0);
                        Require(!nativeUse && !nativeJump && !nativeInventory && nativeUp,
                            "the same held Escape cannot reach native mappings and W still maps");
                        frame(new[] { Keys.W, Keys.Escape, Keys.F5 }, 0);
                        Require(!(bool)Get(state, "Visible") && !Main.keyState.IsKeyDown(Keys.Escape), "F5 closes the page without retiring the held Escape");
                        frame(walking, 0); frame(held, 0); frame(held, 0);
                        Require(nativeUse && nativeJump && nativeInventory && nativeUp, "a fresh Escape maps again after real release");
                    }
                    else if (exit == "mouse-confirm" || exit == "mouse-cancel")
                    {
                        if (prepareCpu != null)
                        {
                            object painter = Get(shell, "renderer");
                            if (exit == "mouse-confirm")
                            {
                                FiniteCostChecks.SetCpuFont(10);
                                // CPU has font metrics and the real button layout;
                                // only the missing textures are bypassed. Shell
                                // still enforces real generation and pointer gates.
                                foreach (object renderer in new[] { painter, Get(ui, "renderer"), Get(ui, "materialRenderer") })
                                {
                                    var refresh = renderer.GetType().GetMethod(ReferenceEquals(renderer, painter) ? "RefreshResources" : "Refresh", F);
                                    patch.Patch(refresh, postfix: new HarmonyLib.HarmonyMethod(typeof(NativeBlueprintExchangeLifecycleChecks).GetMethod(nameof(ImportCpuResource), F)));
                                }
                            }
                            prepareCpu(() =>
                            {
                                var dimensions = PlayerInput.OriginalScreenSize; var matrix = Main.UIScaleMatrix;
                                Call(painter, "Prepare", state, dimensions.X, dimensions.Y, matrix.M11);
                                Call(ui, "Prepare", true, matrix, dimensions);
                            });
                        }
                        bool confirms = exit == "mouse-confirm";
                        var held = new[] { Keys.W, confirms ? Keys.Enter : Keys.Escape };
                        clickVisible(confirms ? "ConfirmImportName" : "CancelImportName", held);
                        prepareCpu?.Invoke(null);
                        Require(!(bool)Get(text, "Owned") && (Guid)Get(ui, "importNameRequest") == Guid.Empty,
                            "the enabled naming button completes its actual pointer press and release");
                        frame(held, 0); frame(held, 0);
                        Require(nativeUse && nativeJump && nativeInventory && nativeUp, "a mouse exit keeps independently held keyboard mappings");
                    }
                    else if (exit == "f5") frame(new[] { Keys.W, Keys.F5 }, 0);
                    else { Call(host, "OnSessionEnded"); Call(ui, "Suspend"); }
                    for (int i = 0; i < 2; i++) frame(walking, 0);
                    Require(!(bool)Get(text, "Owned") && !(bool)Get(text, "keyboardTail") && Main.keyState.IsKeyDown(Keys.W) && !PlayerInput.WritingText,
                        "the import name's " + exit + " preserves continuing W immediately without an unrelated release gate");
                    NativeQuickItemChecks.Until(() => { frame(walking, 0); return !(bool)Get(host, "ExchangeBusy"); });
                    if (exit == "confirm" || exit == "mouse-confirm")
                    {
                        frame(walking, 0);
                        var selected = ((BlueprintCaptureFlow)Get(host, "Flow")).SelectedAssetId;
                        NativeQuickItemChecks.Until(() => { Call(host, "Poll"); return !library.Snapshot.Busy; });
                        Require(selected.HasValue && library.TryList(721, 0, selected.Value) && NativeBlueprintLibraryWait.AcceptedList(library, "newly named exact row").Page.Entries.Any(e => e.AssetId == selected.Value && e.Name == localName),
                            "normal Host receipt positions the same newly named asset through the unchanged library generation");
                        if (exit == "confirm")
                        {
                            frame(new[] { Keys.W, Keys.F5 }, 0); frame(walking, 0);
                            var held = new[] { Keys.W, Keys.Enter };
                            frame(held, 0); frame(held, 0);
                            Require((long)Get(settings, "AcceptedCommandId") > acceptedBeforeEnter && nativeUse && nativeJump && nativeInventory && nativeUp,
                                "a fresh Enter after trusted release reaches both the legal common binding and native keyboard mappings");
                        }
                    }
                    else Require(!Directory.EnumerateDirectories(NativeBlueprintPackageFixture.Staging(Path.Combine(area, "templates"))).Any(), "Host " + exit + " retires its unpublished private stage");
                    if (exit == "f5")
                    {
                        frame(new[] { Keys.W, Keys.F5 }, 0);
                        Require((bool)Get(state, "Visible"), "fresh F5 reopens while W has never been released");
                    }
                }
            }
            finally
            {
                mapping(null);
                prepareCpu?.Invoke(null);
                importCandidatesVisible = false;
                Main.ChromaPainter = chroma;
                Terraria.GameContent.FontAssets.MouseText = originalFont;
                for (int i = 0; i < mappedActions.Length; i++)
                { keysByAction[mappedActions[i]].Clear(); keysByAction[mappedActions[i]].AddRange(originalMappings[i]); }
                bind(originalBinding);
                patch.UnpatchAll(patch.Id);
            }
            Console.WriteLine("PASS Helper naming Host/input: exact sealed request and IME candidate priority; actual Enter/Escape/confirm and cancel clicks/F5/session; combat command and vanilla held mappings, trusted release vs skipped mapping, continuing W.");
        }
        private static bool ImportCandidateWindow(ref bool __result) { __result = importCandidatesVisible; return false; }
        private static void ImportCpuResource(ref bool __result) { __result = true; }
        private static void AssertSelected(object state, object ui, object host, Guid asset, string reason)
        { Require((bool)Get(state, "Visible") && ((BlueprintCaptureFlow)Get(host, "Flow")).SelectedAssetId == asset && (Guid?)GetOptional(ui, "selected") == asset, reason); }
        private static void WriteSource(string seedRoot, string source, ushort tile, int cellCount = 1)
        {
            using (var seed = new LibraryState(new FileBlueprintLibrary(seedRoot)))
            {
                var identity = new BlueprintProjectionIdentity(Guid.NewGuid(), Guid.NewGuid(), "fixture-" + tile, 1, 1);
                var window = new BlueprintProjectionWindow(identity, 1, new CaptureSummary { Width = cellCount, Height = 1, ContentCount = cellCount }, new BlueprintProjectionBounds(0, 0, cellCount, 1),
                    Enumerable.Range(0, cellCount).Select(x => new CaptureCell { X = x, Layers = CaptureLayer.Tile, TileType = tile }).ToArray(), Array.Empty<CaptureObject>());
                var entry = NativeBlueprintProjectionVisualChecks.Save(seed, window);
                var package = new NativeBlueprintPackageFixture(seedRoot, entry.AssetId);
                byte[] root = package.Root, index = package.Index;
                using (var memory = new MemoryStream()) using (var writer = new BinaryWriter(memory, Encoding.UTF8, true))
                {
                    writer.Write(new byte[] { 0x4A, 0x4D, 0x52, 0x4A, 0x4D, 0x42, 0x50, 0 }); writer.Write(1); byte[] name = Encoding.UTF8.GetBytes(entry.Name);
                    writer.Write((uint)name.Length); writer.Write(name); writer.Write((uint)root.Length); writer.Write(root); writer.Write((long)index.Length); writer.Write(index);
                    byte[] bytes = package.Blocks().Single(); writer.Write((uint)bytes.Length); writer.Write(bytes); writer.Flush();
                    using (var hash = SHA256.Create()) writer.Write(hash.ComputeHash(memory.ToArray())); writer.Flush(); File.WriteAllBytes(source, memory.ToArray());
                }
            }
        }
        private sealed class HeldSource : IDisposable
        {
            internal readonly ManualResetEventSlim Entered = new ManualResetEventSlim();
            private readonly ManualResetEventSlim allowed = new ManualResetEventSlim(true);
            private volatile bool held;
            internal readonly IBlueprintExchangeIo Io;
            internal HeldSource()
            {
                Func<string, FileMode, FileAccess, FileShare, Stream> open = (path, mode, access, share) =>
                { if (held) { Entered.Set(); allowed.Wait(); } return new FileStream(path, mode, access, share, 65536, FileOptions.SequentialScan); };
                Io = (IBlueprintExchangeIo)Activator.CreateInstance(typeof(FileBlueprintExchange), F, null, new object[] { open }, null);
            }
            internal void Hold() { Entered.Reset(); allowed.Reset(); held = true; }
            internal void Release() { held = false; allowed.Set(); }
            public void Dispose() { Release(); Entered.Dispose(); allowed.Dispose(); }
        }
        private static void PageIntentFacts(string phase, LibraryState library, object ui)
        {
            var page = library.Snapshot.Page;
            Console.WriteLine("EXCHANGE PAGE " + phase + " page=" + (page == null ? "null" : page.PageIndex.ToString()) +
                " generation=" + (page == null ? "null" : page.Generation.ToString()) + " total=" + (page == null ? "null" : page.TotalCount.ToString()) +
                " listGeneration=" + Get(ui, "listGeneration") + " requested=" + Get(ui, "requestedPage") + " wantList=" + Get(ui, "wantList") +
                " pendingExchangeAsset=" + Get(ui, "pendingExchangeAsset") + " presentation=" + Get(ui, "ExchangePresentationGeneration"));
        }
        private sealed class Dialog : IBlueprintFileDialog
        {
            private readonly string source; private BlueprintFileDialogResult result; internal BlueprintFileDialogRequest Request;
            internal Dialog(string source) { this.source = source; }
            public bool TryShow(BlueprintFileDialogRequest request) { if (Request != null) return false; Request = request; return true; }
            internal void Select()
            {
                var ticket = (IBlueprintExchangeTicket)typeof(WindowsBlueprintFileTicket).GetMethod("Source", F).Invoke(null, new object[] { Request.RequestId, source });
                result = new BlueprintFileDialogResult(Request, BlueprintFileDialogOutcome.Selected, ticket, 0, null);
            }
            public bool TryTake(out BlueprintFileDialogResult value) { value = result; if (value == null) return false; result = null; Request = null; return true; }
            internal void End(bool failure) { result = new BlueprintFileDialogResult(Request, failure ? BlueprintFileDialogOutcome.Failed : BlueprintFileDialogOutcome.Cancelled, null, 0, failure ? "fixture" : null); }
            public void RequestClose(Guid id) { if (Request != null && Request.RequestId == id) result = new BlueprintFileDialogResult(Request, BlueprintFileDialogOutcome.Cancelled, null, 0, null); }
            public void BeginStop() { }
        }
    }
}
