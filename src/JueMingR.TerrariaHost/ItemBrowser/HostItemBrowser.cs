using System;
using JueMingR.Platform.Hotkeys;
using JueMingR.TerrariaHost.Announcements;
using JueMingR.TerrariaHost.ChestLocator;
using JueMingR.TerrariaHost.F5;
using JueMingR.TerrariaHost.Hotkeys;
using JueMingR.TerrariaHost.Input;
using JueMingR.TerrariaHost.World;
using Terraria;

namespace JueMingR.TerrariaHost.ItemBrowser
{
    // Composition only: each capability retains its own state and outlet.
    internal sealed class HostItemBrowser : IDisposable
    {
        internal const string QueryActionId = "item-browser.search", PickActionId = "item-browser.pick";
        internal readonly HostItemKnowledge Knowledge;
        internal readonly HostChestLocator Locator;
        internal readonly HostAnnouncements Announcements;
        internal readonly ReadOnlyTargetGesture Targets;
        private readonly HostInputState input;
        private F5Shell shell;
        private BrowserPresentation page;
        private bool returnToBrowser = true;
        internal F5.F5FailureReport Report { get; set; }
        private bool disposed, targetFailed, locatorFailed, announcementFailed, knowledgeFailed;
        private long generation;
        internal HostItemBrowser(string directory, WorldTileObservation world, HostInputState input)
        {
            this.input = input; Knowledge = new HostItemKnowledge(() => input.Mapping); Locator = new HostChestLocator(world, Knowledge);
            Knowledge.Native.BindPlacementClock(() => input.Mapping);
            Announcements = new HostAnnouncements(directory);
            Targets = new ReadOnlyTargetGesture(input, Knowledge.Native);
            AppDomain.CurrentDomain.ProcessExit += OnExit;
        }
        internal bool CanAnnounce() { return !disposed && !targetFailed && !announcementFailed && Targets.Ready && !Targets.Picking && Announcements.Enabled && shell != null && shell.CanTargetInput; }
        internal bool CanBrowse() => !disposed && !Targets.Busy && shell?.CanBrowseInput == true;
        internal void Query(HotkeyChord gesture)
        {
            if (CanBrowse() && Targets.AcceptBrowse(gesture, false)) shell.OpenBrowserQuery();
        }
        internal void Pick(HotkeyChord gesture)
        {
            if (CanBrowse() && Targets.AcceptBrowse(gesture, true)) shell.CloseForBrowserPick(() => StartPick(false));
        }
        private void StartPick(bool fromPage)
        {
            if (targetFailed || !Targets.Ready) { Announcements.Feedback("只读点选暂不可用"); return; }
            if (Targets.Busy || disposed) return;
            if (fromPage) shell.CloseAndSubmitPosition();
            returnToBrowser = fromPage;
            Targets.BeginPick();
            if (!Targets.Picking && fromPage) RestoreBrowser();
        }
        internal Func<int, bool> CanSearchMap, SearchMap;
        internal void Announce(HotkeyChord gesture) { Targets.RequestAnnouncement(gesture); }
        internal void Attach(F5Shell owner, HostHotkeys hotkeys)
        {
            shell = owner; page = new BrowserPresentation(Knowledge, shell.State, input);
            page.PinRecipe = shell.PinRecipe;
            shell.AttachBrowser(page); shell.TargetGestureBusy = () => Targets.Busy;
            Targets.CanPick = () => !disposed && !targetFailed && shell.CanTargetInput;
            Targets.CanAnnounce = CanAnnounce;
            Targets.CanBrowse = CanBrowse;
            Targets.QueryBinding = () => hotkeys.Bindings.Get(QueryActionId);
            Targets.PickBinding = () => hotkeys.Bindings.Get(PickActionId);
            // Recognition while pending is independent of the dispatch Busy
            // gate: the announcement chord still owns its new native mouse edge.
            Targets.CanAbsorbAnnouncement = () => !disposed && !targetFailed && !announcementFailed && Targets.Ready && Announcements.Enabled && shell.CanTargetInput;
            Targets.PointerOwned = () => shell.TargetPointerOwned;
            Targets.PointOwned = shell.TargetPointOwned;
            Targets.FreezeUiOwner = shell.FreezeTargetUi;
            shell.NativeTargetControlOwnsPointer = Targets.NativeControlOwnsPointer;
            page.CanSearchMap = type => CanSearchMap?.Invoke(type) == true;
            page.SearchMap = type => SearchMap?.Invoke(type) == true;
            Targets.AnnouncementBinding = () => hotkeys.Bindings.Get(AnnouncementControls.SendActionId);
            Targets.Announced = value => { if (!announcementFailed) Announcements.Submit(value); };
            Targets.Feedback = Announcements.Feedback;
            Targets.PickCancelled = () => { if (returnToBrowser) RestoreBrowser(); };
            Targets.Picked = target => { if (target.ItemType > 0) { RestoreBrowser(); page.Picked(target.ItemType); } };
            page.PickRequested = () => StartPick(true);
            page.LocateRequested = Locate; page.ClearLocator = Locator.Clear;
            page.LocateSelectedRequested = type => Locate("#" + type);
            page.LocatorStatus = () => Locator.Status;
            page.LocatorDetails = () => Locator.Details; page.LocatorRevision = () => Locator.Revision;
            Locator.PositiveResult = () => { if (shell.State.Visible && shell.State.Page == 3) shell.CloseAndSubmitPosition(); };
        }
        private void RestoreBrowser()
        { if (!disposed && shell != null && !Main.gameMenu && input.IsFocused) { shell.State.Navigate(3); shell.State.RestoreVisible(); } }
        private void Locate(string query)
        {
            if (!locatorFailed) Locator.Submit(query);
            else Announcements.Feedback("箱子定位暂不可用，重新进入世界后可再试。");
        }

        internal void BeginGeneration(long current)
        {
            if (current == generation) return;
            if (generation != 0) { Targets.Cancel(); Knowledge.NewSession(); }
            generation = current;
            Locator.ResetDisplay();
            targetFailed = locatorFailed = announcementFailed = knowledgeFailed = false;
        }

        internal void SuspendTargets() { targetFailed = true; Targets.Cancel(); }
        internal void Suspend()
        {
            targetFailed = locatorFailed = announcementFailed = knowledgeFailed = true;
            FailClosed();
        }
        internal void ProcessInput() { if (!disposed && !targetFailed) Targets.ProcessInput(); }

        // A bad lookup must not stall a pending gesture or chat knowledge.
        // Retire each request before any new generation can re-enable its pump.
        internal void Update(long tick)
        {
            if (disposed) return;
            if (!announcementFailed)
                try { Announcements.Update(); }
                catch (Exception error)
                {
                    announcementFailed = true;
                    Report?.Report("announcements", "update", error, "poll-suspended");
                }
            if (!targetFailed)
                try { Targets.Update(tick); }
                catch (Exception error)
                {
                    Exception cleanup = null;
                    try { SuspendTargets(); } catch (Exception e) { cleanup = e; }
                    Report?.Report("browser", "target", error, "gesture-cancelled", cleanup: cleanup);
                }
            if (!locatorFailed)
                try { Locator.Update(tick); }
                catch (Exception error)
                {
                    locatorFailed = true;
                    Exception cleanup = null;
                    try { Locator.Clear(); } catch (Exception e) { cleanup = e; }
                    Report?.Report("browser", "locate", error, "locator-suspended", cleanup: cleanup);
                }
            if (!knowledgeFailed && generation > 0 && !Main.gameMenu && !Main.dedServ && Main.netMode != 2 &&
                !WorldGen.isGeneratingOrLoadingWorld && Main.tile != null && Main.LocalPlayer?.active == true)
                try { Knowledge.StepWorld(); }
                catch (Exception error)
                {
                    knowledgeFailed = true;
                    Report?.Report("browser", "knowledge", error, "knowledge-suspended");
                }
        }
        internal void FailClosed() { try { Targets.Cancel(); } finally { Locator.Clear(); } }
        private void OnExit(object sender, EventArgs e) { Dispose(); }
        public void Dispose()
        { if (disposed) return; disposed = true; AppDomain.CurrentDomain.ProcessExit -= OnExit; Targets.Dispose(); page?.Dispose(); Locator.Dispose(); Knowledge.Dispose(); Announcements.Dispose(); }
    }
}
