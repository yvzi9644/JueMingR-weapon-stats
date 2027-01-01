using System;
using System.Collections.Generic;
using JueMingR.Features.Blueprint;
using JueMingR.Platform.Hotkeys;
using JueMingR.TerrariaHost.F5;

namespace JueMingR.TerrariaHost.Blueprint
{
    internal sealed partial class HostBlueprint
    {
        private IBlueprintHorizontalMirrorProfile mirrorProfile;
        private bool mirrorProfileUnavailable;
        private BlueprintProjectionPlacement editorTarget;
        private BlueprintProjectionMask editorMask;
        private IBlueprintHorizontalMirrorProfile editorProfile;
        private long editorSceneRevision, editorTransaction;
        private int editorOriginX, editorOriginY;
        private bool editorMirrored, editorPickPending;
        private BlueprintProjectionPlacement[] editorPickOrder;
        private int editorPickIndex, editorPickX, editorPickY;
        private float editorPickSubX, editorPickSubY;
        private int trimStartX, trimStartY, trimEndX, trimEndY;
        private BlueprintProjectionBounds trimDisplayBounds;
        private BlueprintProjectionTrimPlan trimPlan;
        private long trimPreviewRevision;
        internal bool OwnMirrorCancellation { get { return ProjectionEditing && projectionEditKind == BlueprintProjectionEditKind.Mirror; } }
        internal bool OwnTrimCancellation { get { return ProjectionEditing && projectionEditKind == BlueprintProjectionEditKind.Trim; } }
        internal bool CanInvokeMirror { get { return ControlsEnabled && (OwnMirrorCancellation || CanMoveProjection); } }
        internal bool CanInvokeTrim { get { return ControlsEnabled && (OwnTrimCancellation || CanRemoveProjection || !ProjectionEditing && CanRemoveRed); } }
        internal bool CanInvokeConfirmTrim { get { return ControlsEnabled && OwnTrimCancellation && !trimFinalizing && !TrimDragging &&
            !HasUnverifiedTrimSelection && trimSealedVersion > 0 && TrimHasContent && TrimBatchCurrent(); } }
        internal string MirrorDisabledReason { get { return CanInvokeMirror ? null : ProjectionActionHint; } }
        internal string TrimDisabledReason { get { return CanInvokeTrim ? null : !ProjectionEditing && RedRegions.Count != 0 && !RedSceneReady ? RedDisabledReason : ProjectionActionHint; } }
        internal string ConfirmTrimDisabledReason { get { return CanInvokeConfirmTrim ? null : !ControlsEnabled ? "请先进入可用世界" :
            !OwnTrimCancellation ? "请先进入局部修剪" : trimFinalizing ? "正在应用修剪…" : TrimDragging ? "请先完成当前拖选" :
            HasUnverifiedTrimSelection ? "正在核对修剪范围…" : trimSealedVersion == 0 ? "先拖出修剪范围并松开鼠标" :
            !TrimHasContent ? "选区内没有可修剪内容" : "请先选择可靠的修剪范围"; } }
        internal long TrimPreviewRevision { get { return trimPreviewRevision; } }
        internal BlueprintProjectionPlacement ProjectionEditTarget { get { return editorTarget ?? hoveredProjection; } }
        internal bool WorldEditorDragging { get { return State.Dragging || redDragging || OwnTrimCancellation && ProjectionMode == BlueprintProjectionMode.TrimDragging; } }
        internal bool TrimPointerVisible { get { return OwnTrimCancellation; } }
        internal BlueprintProjectionBounds TrimDisplayBounds { get { return trimDisplayBounds; } }
        internal BlueprintProjectionTrimPlan TrimPlan { get { return trimPlan; } }
        internal bool TrimDragging { get { return OwnTrimCancellation && ProjectionMode == BlueprintProjectionMode.TrimDragging; } }

        internal void MirrorProjection() { RequestProjectionEditor(BlueprintProjectionEditKind.Mirror); }
        internal void TrimProjection() { RequestProjectionEditor(BlueprintProjectionEditKind.Trim); }
        private void RequestProjectionEditor(BlueprintProjectionEditKind kind)
        {
            if (kind == BlueprintProjectionEditKind.Trim && trimCanceledMapping == Input.Mapping) return;
            if (!Input.CanStartActions || !(kind == BlueprintProjectionEditKind.Mirror ? CanInvokeMirror : CanInvokeTrim)) return;
            if (kind == projectionEditKind && ProjectionEditing) { CancelProjection(); return; }
            long session = generation, transaction = projectionTransaction, scene = projectionSceneRevision;
            Action accepted = () =>
            {
                if (!HasSession || generation != session || projectionTransaction != transaction || projectionSceneRevision != scene || !CanPlaceProjection || projectionScene.Count == 0 && !(kind == BlueprintProjectionEditKind.Trim && CanRemoveRed)) return;
                if (State.Active) State.Exit(); CancelAutomaticBuild();
                projectionTransaction++; projectionEditKind = kind;
                ProjectionMode = kind == BlueprintProjectionEditKind.Mirror ? BlueprintProjectionMode.SelectingMirror : BlueprintProjectionMode.TrimReady;
                if (OwnTrimCancellation) BeginTrimSession();
                projectionFeedback = kind == BlueprintProjectionEditKind.Mirror ? "点击需要镜像的蓝图" : "直接框选红蓝图，仅移除图纸标记";
                InterruptProjection(); Pointer.Cancel(); Toolbar.Cancel();
            };
            if (Shell != null) Shell.RequestBlueprintEditLeave(kind == BlueprintProjectionEditKind.Mirror ? BlueprintControls.MirrorAction : BlueprintControls.TrimAction, accepted);
            else accepted();
        }
        internal bool AcceptsWorldEditMousePrimary(HotkeyChord chord)
        {
            if (chord == null || !ProjectionEditing || !CanRetainEdit) return true;
            if (chord.MainKey == 257) return false;
            return chord.MainKey != 256 || CanInvokeConfirmTrim || CanConfirmRed;
        }
        private void ClearProjectionEditor()
        {
            CancelRedStroke(); redPreview = redDelta = null;
            ClearTrimSession();
            if (ReferenceEquals(projectionMatchPriority, editorTarget)) projectionMatchPriority = null;
            editorTarget = null; editorMask = null; editorProfile = null; editorPickOrder = null; editorPickPending = false; editorPickIndex = 0;
            trimPlan = null; trimDisplayBounds = default(BlueprintProjectionBounds); trimPreviewRevision++;
            trimConfirmMapping = -1; trimConfirmChord = null;
        }
        private bool EditorTargetCurrent()
        {
            return editorTarget != null && HasSession && projectionScene.Contains(editorTarget) && editorTarget.Opened &&
                editorTransaction == projectionTransaction && editorSceneRevision == projectionSceneRevision &&
                ReferenceEquals(editorMask, editorTarget.Mask) && ReferenceEquals(editorProfile, editorTarget.MirrorProfile) &&
                Library?.RetainsProjection(editorTarget.Identity) == true && editorOriginX == editorTarget.OriginX && editorOriginY == editorTarget.OriginY && editorMirrored == editorTarget.MirroredHorizontally;
        }
        private void LockEditorTarget(BlueprintProjectionPlacement target)
        {
            editorTarget = target; editorMask = target.Mask; editorProfile = target.MirrorProfile; editorOriginX = target.OriginX; editorOriginY = target.OriginY; editorMirrored = target.MirroredHorizontally;
            editorSceneRevision = projectionSceneRevision; editorTransaction = projectionTransaction;
        }
        private bool AcceptProjectionEditorPointer(bool left, int x, int y, float subX, float subY, bool pressed, bool released)
        {
            if (!OwnMirrorCancellation && !OwnTrimCancellation) return false;
            if (editorPickPending || ProjectionMode == BlueprintProjectionMode.Committing || ProjectionMode == BlueprintProjectionMode.MirrorPending) return true;
            if (ProjectionMode == BlueprintProjectionMode.SelectingMirror)
            {
                hoveredProjection = HitProjection(x, y, subX, subY);
                if (!pressed) return true;
                editorPickPending = true; editorPickX = x; editorPickY = y; editorPickSubX = subX; editorPickSubY = subY;
                editorPickOrder = projectionScene.ToArray(); editorPickIndex = editorPickOrder.Length - 1;
                editorSceneRevision = projectionSceneRevision; editorTransaction = projectionTransaction;
                if (OwnMirrorCancellation) ProjectionMode = BlueprintProjectionMode.MirrorPending;
                PumpProjectionEditor(); return true;
            }
            if (!OwnTrimCancellation || !TrimBatchCurrent() || trimFinalizing) return true;
            if (ProjectionMode == BlueprintProjectionMode.TrimDragging)
            {
                trimEndX = x; trimEndY = y; UpdateTrimRectangle();
                if (released)
                {
                    ProjectionMode = BlueprintProjectionMode.TrimPreview; SealTrimRectangle();
                }
                return true;
            }
            if (pressed && (ProjectionMode == BlueprintProjectionMode.TrimReady || ProjectionMode == BlueprintProjectionMode.TrimPreview))
            {
                trimPreviewRevision++; DropUnadmittedTrimConfirmations();
                trimStartX = trimEndX = x; trimStartY = trimEndY = y;
                ProjectionMode = BlueprintProjectionMode.TrimDragging; UpdateTrimRectangle();
            }
            return true;
        }
        private void UpdateTrimRectangle()
        { trimDisplayBounds = BlueprintProjectionView.InclusiveRectangle(trimStartX, trimStartY, trimEndX, trimEndY, Terraria.Main.maxTilesX, Terraria.Main.maxTilesY); }
        private void PumpProjectionEditor()
        {
            if (ProjectionMode == BlueprintProjectionMode.SelectingMove && editorTarget != null)
            {
                var target = editorTarget;
                if (!EditorTargetCurrent())
                { CancelProjection(); projectionFeedback = "这份蓝图已变化，本次移动已取消。"; return; }
                if (CheckProjectionMove(target))
                { ClearProjectionEditor(); BeginProjectionMove(target, moveClickX, moveClickY); }
                else if (ReadProjectionMoveEligibility(target) != BlueprintProjectionMoveEligibility.Checking) ClearProjectionEditor();
                return;
            }
            if (CreatingRed && (!RedSceneReady || redEditScene != projectionSceneRevision))
            { CancelProjection(); projectionFeedback = "图纸已变化，请重新框选红区。"; return; }
            if (OwnTrimCancellation)
            {
                if (TrimBatchCurrent()) TryDispatchTrim();
                else { CancelProjection(); projectionFeedback = "图纸已变化，本次修剪已取消。"; }
                return;
            }
            if (!OwnMirrorCancellation) return;
            if ((editorPickPending || editorTarget != null) && (editorTransaction != projectionTransaction || editorSceneRevision != projectionSceneRevision))
            { CancelProjection(); projectionFeedback = "场景已变化，本次蓝图编辑已取消。"; return; }
            if (editorTarget != null && !EditorTargetCurrent()) { CancelProjection(); projectionFeedback = "这份蓝图已变化，本次编辑已取消。"; return; }
            if (editorPickPending)
            {
                while (editorPickIndex >= 0)
                {
                    var item = editorPickOrder[editorPickIndex]; int sx = item.View.SourceX(editorPickX - item.OriginX), sy = editorPickY - item.OriginY;
                    if (sx < 0 || sy < 0 || sx >= item.Summary.Width || sy >= item.Summary.Height) { editorPickIndex--; continue; }
                    BlueprintProjectionWindow loaded = null; foreach (var pair in item.Windows) if (pair.Key.Contains(sx, sy)) { loaded = pair.Value; break; }
                    if (loaded == null) { SetProjectionPoint(item, sx, sy); projectionFeedback = "正在核对这份蓝图…"; return; }
                    bool hit = false; int low = 0, high = loaded.Cells.Count - 1;
                    while (low <= high)
                    {
                        int mid = low + (high - low) / 2; var cell = loaded.Cells[mid]; int comparison = cell.Y == sy ? cell.X.CompareTo(sx) : cell.Y.CompareTo(sy);
                        if (comparison < 0) low = mid + 1; else if (comparison > 0) high = mid - 1;
                        else { hit = HitCell(item.Mask.Apply(cell), item.MirroredHorizontally ? 1f - editorPickSubX : editorPickSubX, editorPickSubY); break; }
                    }
                    if (!hit) { editorPickIndex--; continue; }
                    if (OwnMirrorCancellation && !EnsureMirrorProfile()) { ReportMirrorProfileState(); return; }
                    LockEditorTarget(item); editorPickPending = false; editorPickOrder = null; hoveredProjection = item;
                    break;
                }
                if (editorPickPending) { editorPickPending = false; editorPickOrder = null; ProjectionMode = BlueprintProjectionMode.SelectingMirror; return; }
            }
            if (editorTarget == null || ProjectionMode == BlueprintProjectionMode.Committing) return;
            if (!EnsureMirrorProfile()) { ReportMirrorProfileState(); return; }
            // A missing section can resume the same click on a world event.
            // Stable unsupported semantics end the current edit immediately.
            var eligibility = ProjectionMoveEligibility(editorTarget);
            if (eligibility != BlueprintProjectionMoveEligibility.Movable)
            {
                if (eligibility == BlueprintProjectionMoveEligibility.Matched)
                { CancelProjection(); projectionFeedback = "这份蓝图已有已完成部分，不能镜像"; }
                else if (eligibility == BlueprintProjectionMoveEligibility.Unsupported || eligibility == BlueprintProjectionMoveEligibility.Failed)
                { string reason = ProjectionProofFailure(editorTarget, eligibility); CancelProjection(); projectionFeedback = reason; }
                else { projectionMatchPriority = editorTarget; projectionFeedback = "正在核对这份蓝图…"; }
                return;
            }
            var candidate = editorTarget.Copy(); candidate.MirrorProfile = mirrorProfile; candidate.MirroredHorizontally = !candidate.MirroredHorizontally;
            candidate.Qualification = null; candidate.QualificationRequestedMask = null; candidate.QualificationRequestedRevision = -1; candidate.Match = null;
            var opponents = new List<JueMingR.Features.Blueprint.BlueprintProjectionPlacement>();
            foreach (var old in projectionScene) if (!ReferenceEquals(old, editorTarget) && Intersects(candidate, old))
            { if (!old.Opened) return; opponents.Add(old.Snapshot()); }
            if (!AdmitProjection(new BlueprintProjectionCommitRequest(generation, projectionTransaction, projectionSceneRevision, candidate.Snapshot(), opponents, BlueprintProjectionEditKind.Mirror))) return;
            candidateProjection = candidate; restoreProjection = editorTarget; commitSceneRevision = projectionSceneRevision; ProjectionMode = BlueprintProjectionMode.Committing;
        }
        private bool EnsureMirrorProfile()
        {
            if (mirrorProfile?.Ready != true && !mirrorProfileUnavailable && HasSession)
            {
                // Terraria completes TileObjectData, ContentSamples and
                // Minecart initialization before a world session can start.
                // Unavailable ABI in an active session is a terminal result.
                mirrorProfile = BlueprintHorizontalMirrorResolver.Create();
                mirrorProfileUnavailable = mirrorProfile?.Ready != true;
            }
            if (mirrorProfile?.Ready != true) return false;
            foreach (var item in projectionScene) if (item.MirrorProfile == null) item.MirrorProfile = mirrorProfile;
            return true;
        }
        private void ReportMirrorProfileState()
        {
            if (mirrorProfileUnavailable)
            { CancelProjection(); projectionFeedback = "当前原版资料无法确认镜像，原蓝图仍保留。"; }
            else projectionFeedback = "正在准备原版镜像资料…";
        }
        private static CaptureCell EffectiveProjectionCell(BlueprintProjectionPlacement owner, BlueprintProjectionWindow window, int index)
        {
            if (window.View == null) return owner.Mask.Apply(window.Cells[index]);
            if (!window.CellsInSourceOrder && window.View.MirroredHorizontally && window.Objects.Count == 1 && window.SourceWindow != null)
            {
                var source = window.SourceWindow.Cells[index]; var obj = window.Objects[0];
                int column = window.View.DisplayX(source.X) - obj.X, row = source.Y - obj.Y;
                if (column >= 0 && row >= 0 && column < obj.Width && row < obj.Height) index = checked(row * obj.Width + column);
            }
            return window.Cells[index];
        }
        private static IReadOnlyList<CaptureCell> ProjectionSourceCells(BlueprintProjectionWindow window)
        { return window.SourceWindow?.Cells ?? window.Cells; }
        private static CaptureCell EffectiveProjectionCell(BlueprintProjectionPlacement owner, BlueprintProjectionWindow window, CaptureCell cell)
        { return window.View == null ? owner.Mask.Apply(cell) : cell; }
        private static BlueprintProjectionBounds ProjectionSourceWorldBounds(BlueprintProjectionView view, int originX, int originY, BlueprintProjectionBounds world)
        {
            var source = view.SourceBounds(new BlueprintProjectionBounds(world.Left - originX, world.Top - originY, world.Width, world.Height));
            return new BlueprintProjectionBounds(checked(source.Left + originX), checked(source.Top + originY), source.Width, source.Height);
        }
        private void InterruptProjectionEditorGesture(bool retainTrimConfirmation = false)
        {
            if (!retainTrimConfirmation) DropUnadmittedTrimConfirmations(retainCurrentReady: true);
            if (ProjectionMode == BlueprintProjectionMode.TrimDragging)
            { ProjectionMode = trimSealedVersion == 0 ? BlueprintProjectionMode.TrimReady : BlueprintProjectionMode.TrimPreview; trimDisplayBounds = default(BlueprintProjectionBounds); trimPreviewRevision++; UpdateTrimFeedback(); }
        }
    }
}
