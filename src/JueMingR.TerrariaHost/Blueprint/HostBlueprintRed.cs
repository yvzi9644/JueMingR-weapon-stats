using System;
using System.Collections.Generic;
using JueMingR.Features.Blueprint;
using JueMingR.Platform.Hotkeys;
using JueMingR.TerrariaHost.F5;

namespace JueMingR.TerrariaHost.Blueprint
{
    internal sealed partial class HostBlueprint
    {
        // The map is the only published demolition authority. Draft and
        // preview are discarded on exit and never offered to the scene writer.
        private readonly RedRegionMap redMap = new RedRegionMap();
        private BlueprintSelection redDelta, redPreview;
        private int redStartX, redStartY;
        private bool redDragging;
        private long redEditScene;
        internal BlueprintRectangle RedDragBounds { get; private set; }
        internal IReadOnlyList<RedRegion> RedRegions => redMap.Regions;
        internal bool RedSceneReady => TaskSessionCurrent && projectionScopeBound && projectionRestoreComplete &&
            projectionHistory.Restored != null && !projectionHistory.Protected && !deletePending && failedSceneRecords.Count == 0;
        internal bool IsRedCurrent(RedRegion region) => RedSceneReady && redMap.Current(region);
        internal bool AutoDemolishEnabled => preference.Snapshot.IsLoaded && preference.Snapshot.Value.AutoDemolish;
        internal bool RemoveConflictsEnabled => preference.Snapshot.IsLoaded && preference.Snapshot.Value.RemoveConflicts;
        internal bool CreatingRed => ProjectionMode == BlueprintProjectionMode.CreatingRed;
        internal bool RemovingRed => ProjectionMode == BlueprintProjectionMode.RemovingRed;
        internal bool CanCreateRed => ControlsEnabled && (CreatingRed || CanPlaceProjection && RedSceneReady && !HasActiveCaptureWork);
        internal bool CanConfirmRed => ControlsEnabled && CreatingRed && !redDragging && RedSceneReady &&
            redEditScene == projectionSceneRevision && redDelta?.HasSelection == true;
        internal bool CanRemoveRed => ControlsEnabled && (RemovingRed || CanPlaceProjection && RedSceneReady && RedRegions.Count != 0 && !HasActiveCaptureWork);
        internal string RedDisabledReason => HasActiveCaptureWork ? "请先保存或退出当前采集" : !RedSceneReady ?
            (!ProjectionPersistenceReady ? "正在恢复图纸" : "图纸存档受保护，请先检查已放置列表") :
            ProjectionEditing ? "请先完成或退出当前编辑" : "当前没有已创建红图";
        internal string RedConfirmReason => !CreatingRed ? "请先进入创建红图" : redDragging ? "请先松开鼠标" :
            !RedSceneReady ? RedDisabledReason : "请在蓝框外增减红区";
        internal IEnumerable<BlueprintSpan> VisibleRed(BlueprintRectangle view) => CreatingRed ?
            redPreview.EnumerateVisible(view.Left, view.Top, view.RightExclusive, view.BottomExclusive) : redMap.Visible(view);

        internal void SetAutoDemolish(bool enabled)
        {
            if (ControlsEnabled && preference.Set(preference.Snapshot.Value.WithAutoDemolish(enabled)) && !enabled)
                CancelAutomaticBuild();
        }
        internal void SetRemoveConflicts(bool enabled)
        {
            if (ControlsEnabled && preference.Set(preference.Snapshot.Value.WithRemoveConflicts(enabled)))
                CancelAutomaticBuild();
        }
        private void RegisterRedActions(HotkeyRegistry registry, Hotkeys.HotkeyStateFeedback feedback)
        {
            registry.Register(new HotkeyAction(BlueprintControls.CreateRedAction, "创建红图", HotkeyContext.Gameplay, () => CanCreateRed, ToggleRed));
            registry.Register(new HotkeyAction(BlueprintControls.ConfirmRedAction, "确认创建", HotkeyContext.Gameplay, () => CanConfirmRed, RequestTrimConfirm));
            registry.Register(new HotkeyAction(BlueprintControls.RedListAction, "已创建红图", HotkeyContext.Gameplay, () => CanOpenPlacedList, OpenRedList));
            Action toggle = () => SetAutoDemolish(!AutoDemolishEnabled);
            if (feedback != null) toggle = feedback.Immediate(BlueprintControls.AutoDemolishAction, "自动拆除", toggle, () => AutoDemolishEnabled ? 1 : 0, () => ControlsEnabled);
            registry.Register(new HotkeyAction(BlueprintControls.AutoDemolishAction, "自动拆除", HotkeyContext.Gameplay, () => ControlsEnabled, toggle));
        }

        private static BlueprintRectangle ProtectionBox(BlueprintProjectionPlacement item) =>
            new BlueprintRectangle(item.OriginX, item.OriginY, item.OriginX + item.Summary.Width, item.OriginY + item.Summary.Height);
        internal bool BlueProtects(int x, int y)
        {
            // During a move the hidden source is still a committed instance.
            foreach (var item in projectionScene)
            {
                var box = ProtectionBox(item);
                if (x >= box.Left && x < box.RightExclusive && y >= box.Top && y < box.BottomExclusive) return true;
            }
            return false;
        }
        private BlueprintSelection CopyRed()
        {
            var value = new BlueprintSelection(); value.ToggleSpans(redMap.Spans);
            return value;
        }
        private void ProtectBlueBox(BlueprintProjectionPlacement item)
        {
            if (redMap.Spans.Count == 0) return;
            var box = ProtectionBox(item);
            if (!redMap.Intersects(box)) return;
            var next = CopyRed(); next.Exclude(box); redMap.Replace(next.Freeze().Spans);
        }
        private void RestoreRed(BlueprintSceneDocument document)
        {
            redMap.Replace(document.RedSpans);
            if (document.RedSpans.Count == 0) return;
            // Resolve overlaps only after all blue references have settled.
            // A failed template keeps demolition gated until repair or removal.
            var next = CopyRed(); long original = next.Revision;
            foreach (var item in projectionScene) next.Exclude(ProtectionBox(item));
            if (original != next.Revision) { redMap.Replace(next.Freeze().Spans); PublishProjectionScene(); }
        }
        internal bool RetireRedRegion(RedRegion region)
        {
            if (!RedSceneReady || !redMap.Remove(region)) return false;
            if (CreatingRed)
            {
                // An old subtraction must never become a new authorization
                // when construction retires its base while a draft is open.
                foreach (var span in region.Spans) { redDelta.Exclude(span); redPreview.Exclude(span); }
                CancelRedStroke();
            }
            if (RemovingRed || OwnTrimCancellation) CancelProjection();
            trimPreviewRevision++; PublishProjectionScene(); AcceptProjectionSceneSnapshot();
            return true;
        }
        internal bool RemoveRedRegion(RedRegion region) => Input.CanStartActions && CanRemoveRed && RetireRedRegion(region);

        internal void OpenRedList(HotkeyChord gesture = null)
        {
            if (!CanOpenPlacedList || !Input.CanStartActions) return;
            Pointer.Cancel(); Toolbar.Cancel(); State.Interrupt();
            Shell?.OpenBlueprintPlacedList(gesture, true);
        }
        internal void ToggleRed()
        {
            if (!Input.CanStartActions || !CanCreateRed || trimCanceledMapping == Input.Mapping) return;
            if (CreatingRed) { CancelProjection(); return; }
            long session = generation, transaction = projectionTransaction;
            void Enter()
            {
                if (session != generation || transaction != projectionTransaction || !CanCreateRed) return;
                CancelAutomaticBuild(); projectionTransaction++; redEditScene = projectionSceneRevision;
                redDelta = new BlueprintSelection(); redPreview = CopyRed();
                ProjectionMode = BlueprintProjectionMode.CreatingRed;
                InterruptProjection(); Pointer.Cancel(); Toolbar.Cancel(); trimPreviewRevision++;
                projectionFeedback = "框选增减红区，确认后生效";
            }
            if (Shell != null) Shell.RequestBlueprintEditLeave(BlueprintControls.CreateRedAction, Enter);
            else Enter();
        }
        internal void ToggleRemoveRed()
        {
            if (!Input.CanStartActions || !CanRemoveRed) return;
            if (RemovingRed) { CancelProjection(); return; }
            CancelAutomaticBuild(); projectionTransaction++;
            ProjectionMode = BlueprintProjectionMode.RemovingRed;
            InterruptProjection(); Pointer.Cancel(); Toolbar.Cancel(); trimPreviewRevision++;
            projectionFeedback = "点击移除一片红图，仅移除图纸标记";
        }
        private void CancelRedStroke()
        {
            if (redDragging) trimPreviewRevision++;
            redDragging = false; RedDragBounds = default(BlueprintRectangle);
        }
        private void AcceptRedPointer(bool pressed, bool released, int x, int y, int width, int height)
        {
            if (RemovingRed)
            {
                if (pressed) RemoveRedRegion(redMap.At(x, y));
                return;
            }
            if (!RedSceneReady || redEditScene != projectionSceneRevision) { CancelProjection(); return; }
            if (pressed)
            {
                redDragging = true; redStartX = x; redStartY = y;
                trimPreviewRevision++; DropUnadmittedTrimConfirmations();
            }
            if (!redDragging) return;
            RedDragBounds = BlueprintRectangle.FromEndpoints(redStartX, redStartY, x, y, width, height);
            if (!released) return;
            var stroke = new BlueprintSelection();
            stroke.ToggleRectangle(redStartX, redStartY, x, y, width, height);
            foreach (var item in projectionScene)
            {
                var box = ProtectionBox(item);
                stroke.Exclude(new BlueprintRectangle(Math.Max(box.Left, RedDragBounds.Left), Math.Max(box.Top, RedDragBounds.Top),
                    Math.Min(box.RightExclusive, RedDragBounds.RightExclusive), Math.Min(box.BottomExclusive, RedDragBounds.BottomExclusive)));
            }
            var allowed = stroke.Freeze().Spans;
            redDelta.ToggleSpans(allowed); redPreview.ToggleSpans(allowed);
            CancelRedStroke();
        }
        private void CommitRed()
        {
            if (!CanConfirmRed) return;
            redMap.Replace(redPreview.Freeze().Spans);
            EndProjectionEdit(false); PublishProjectionScene(); AcceptProjectionSceneSnapshot();
            projectionFeedback = "红图已更新";
        }
    }
}
