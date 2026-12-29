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
        internal readonly HostItemKnowledge Knowledge;
        internal readonly HostChestLocator Locator;
        internal readonly HostAnnouncements Announcements;
        internal readonly ReadOnlyTargetGesture Targets;
        private readonly HostInputState input;
        private F5Shell shell;
        private BrowserPresentation page;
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
        internal Func<int, bool> CanSearchMap, SearchMap;
        internal void Announce(HotkeyChord gesture) { Targets.RequestAnnouncement(gesture); }
        internal void Attach(F5Shell owner, HostHotkeys hotkeys)
        {
            shell = owner; page = new BrowserPresentation(Knowledge, shell.State, input);
            page.PinRecipe = shell.PinRecipe;
            shell.AttachBrowser(page); shell.TargetGestureBusy = () => Targets.Busy;
            Targets.CanPick = () => !disposed && !targetFailed && shell.CanTargetInput;
            Targets.CanAnnounce = CanAnnounce;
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
            Targets.PickCancelled = RestoreBrowser;
            Targets.Picked = target => { RestoreBrowser(); if (target.ItemType > 0) page.Picked(target.ItemType); else Announcements.Feedback(target.UiSlot ? "这里是空槽，未改变查询" : "无法确定对应物品，未改变查询"); };
            page.PickRequested = () => { if (targetFailed || !Targets.Ready) { Announcements.Feedback("只读点选暂不可用"); return; } shell.CloseAndSubmitPosition(); Targets.BeginPick(); if (!Targets.Picking) RestoreBrowser(); };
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
            if (!knowledgeFailed)
                try { Knowledge.StepChat(); }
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
