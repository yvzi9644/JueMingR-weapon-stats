using System;
using System.Collections.Generic;
using JueMingR.Features.Blueprint;
using JueMingR.Platform.Hotkeys;

namespace JueMingR.TerrariaHost.Blueprint
{
    internal sealed partial class HostBlueprint
    {
        private enum TrimConfirmationSource { PublicBinding, CertifiedMouse1, F5Control, ToolbarControl }
        // One world-space union, with an independent source-space suffix for
        // each intersected blue instance. Ownership transfers to the worker only
        // on admission. Neither its prefix nor frozen masks are edited in place.
        private sealed class TrimPart
        {
            internal BlueprintProjectionPlacement Target;
            internal BlueprintProjectionView View;
            internal readonly BlueprintTrimGeometry Selected = new BlueprintTrimGeometry();
            internal BlueprintTrimGeometry Pending = new BlueprintTrimGeometry();
            internal BlueprintProjectionTrimPlan Plan, Frozen;
        }
        private readonly Dictionary<BlueprintProjectionPlacement, TrimPart> trimParts = new Dictionary<BlueprintProjectionPlacement, TrimPart>();
        private TrimPart trimActive;
        private bool trimRedHit;
        private BlueprintTrimGeometry trimManualGeometry, trimObjectGeometry;
        private BlueprintProjectionCommitRequest trimFlight;
        private bool trimFrozen;
        private long trimSealedVersion, trimVerifiedVersion, trimConfirmedVersion;
        private bool trimFinalizing;
        private long trimCanceledMapping = -1;
        private long trimReadyMapping = -1, trimReadyRevision, trimReadyScene, trimReadyTransaction;
        private TrimConfirmationSource trimReadySource;
        private long trimConfirmMapping = -1, trimConfirmRevision, trimConfirmScene, trimConfirmTransaction;
        private HotkeyChord trimConfirmChord;
        internal BlueprintTrimGeometry TrimManualGeometry { get { return trimManualGeometry; } }
        internal BlueprintTrimGeometry TrimObjectGeometry { get { return trimObjectGeometry; } }
        private bool HasUnverifiedTrimSelection { get { return trimFlight != null || trimVerifiedVersion != trimSealedVersion; } }

        private bool TrimHasContent
        {
            get
            {
                if (trimRedHit) return true;
                foreach (var part in trimParts.Values) if (part.Plan?.HasContent == true) return true;
                return false;
            }
        }
        private bool TrimBatchCurrent()
        {
            if (!HasSession || projectionTransaction != editorTransaction || projectionSceneRevision != editorSceneRevision ||
                trimRedHit && !RedSceneReady) return false;
            foreach (var part in trimParts.Values)
            {
                var item = part.Target;
                if (!item.Opened || !ReferenceEquals(item.View, part.View) || Library?.RetainsProjection(item.Identity) != true) return false;
            }
            return true;
        }

        private void BeginTrimSession()
        {
            trimManualGeometry = new BlueprintTrimGeometry(); trimObjectGeometry = new BlueprintTrimGeometry(true);
            editorSceneRevision = projectionSceneRevision; editorTransaction = projectionTransaction;
            trimSealedVersion = trimVerifiedVersion = 0;
            trimPlan = null; trimFlight = null; trimFrozen = trimFinalizing = false;
        }
        private void ClearTrimSession()
        {
            if (trimManualGeometry != null) Library?.CancelProjectionCommit(generation, editorTransaction);
            trimManualGeometry?.Clear(); trimObjectGeometry?.Clear(); trimParts.Clear(); trimActive = null; trimRedHit = false;
            trimManualGeometry = trimObjectGeometry = null;
            trimFlight = null; trimFrozen = trimFinalizing = false;
            trimSealedVersion = trimVerifiedVersion = trimConfirmedVersion = 0;
            DropUnadmittedTrimConfirmations();
        }
        private void DropUnadmittedTrimConfirmations(bool retainCurrentReady = false)
        {
            trimConfirmMapping = -1; trimConfirmChord = null;
            if (!retainCurrentReady || trimReadyMapping != Input.Mapping) trimReadyMapping = -1;
        }
        private void SealTrimRectangle()
        {
            // Only manual all-layer geometry participates in the difference.
            // Prior furniture Tile extensions must not swallow later wall/wire.
            var bounds = trimDisplayBounds;
            trimDisplayBounds = default(BlueprintProjectionBounds); trimPreviewRevision++;
            bool changed = false;
            foreach (var item in projectionScene)
            {
                int x = Math.Max(bounds.Left, item.OriginX), y = Math.Max(bounds.Top, item.OriginY);
                int right = Math.Min(bounds.Right, item.OriginX + item.Summary.Width);
                int bottom = Math.Min(bounds.Bottom, item.OriginY + item.Summary.Height);
                if (x >= right || y >= bottom) continue;
                trimManualGeometry.AddRectangle(new BlueprintProjectionBounds(x, y, right - x, bottom - y));
                // Overlapping blue frames can own different layers at the same
                // coordinate. The shared display union must not suppress either.
                if (!trimParts.TryGetValue(item, out var part))
                    trimParts.Add(item, part = new TrimPart { Target = item, View = item.View });
                foreach (var span in part.Selected.AddRectangle(new BlueprintProjectionBounds(x, y, right - x, bottom - y)))
                {
                    part.Pending.AddRectangle(item.View.SourceBounds(new BlueprintProjectionBounds(
                        span.Left - item.OriginX, span.Y - item.OriginY, span.RightExclusive - span.Left, 1)));
                    changed = true;
                }
            }
            if (RedSceneReady && RedRegions.Count != 0)
            {
                foreach (var span in redMap.Visible(new BlueprintRectangle(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom)))
                {
                    if (trimManualGeometry.AddRectangle(new BlueprintProjectionBounds(span.Left, span.Y, span.RightExclusive - span.Left, 1)).Count > 0)
                        changed = trimRedHit = true;
                }
            }
            if (changed) trimSealedVersion++;
            TryDispatchTrim(); UpdateTrimFeedback();
        }
        private void UpdateTrimFeedback()
        {
            if (trimFinalizing) projectionFeedback = "正在应用修剪…";
            else if (HasUnverifiedTrimSelection) projectionFeedback = "正在核对修剪范围…";
            else if (!TrimDragging && OwnTrimCancellation)
                projectionFeedback = TrimHasContent ? "金色范围仅移除图纸标记，点“确定修剪”生效。" : "选区内没有可修剪内容";
        }

        private void TryDispatchTrim()
        {
            if (trimFlight != null || trimFrozen || !trimFinalizing && trimVerifiedVersion == trimSealedVersion) return;
            foreach (var part in trimParts.Values)
            {
                if (trimFinalizing ? part.Plan?.HasContent != true || part.Frozen != null : !part.Pending.HasContent) continue;
                long verified = part.Plan?.VerifiedVersion ?? 0;
                var request = new BlueprintProjectionCommitRequest(generation, projectionTransaction, editorSceneRevision, part.Target.Snapshot(),
                    Array.Empty<JueMingR.Features.Blueprint.BlueprintProjectionPlacement>(), BlueprintProjectionEditKind.Trim, previewRevision: trimPreviewRevision,
                    trimGeometry: trimFinalizing ? null : part.Pending,
                    trimPhase: trimFinalizing ? BlueprintProjectionTrimPhase.Freeze : BlueprintProjectionTrimPhase.Accumulate,
                    expectedTrimVersion: verified, throughTrimVersion: trimFinalizing ? verified : trimSealedVersion,
                    confirmedTrimRemovedCount: trimFinalizing ? part.Plan.RemovedLayerCount : 0);
                if (!AdmitProjection(request)) return;
                trimActive = part; trimFlight = request;
                if (!trimFinalizing) part.Pending = new BlueprintTrimGeometry();
                return;
            }
            if (trimFinalizing) trimFrozen = true;
            else trimVerifiedVersion = trimSealedVersion;
        }
        private bool TakeProjectionEditorReceipt(BlueprintProjectionCommitReceipt receipt)
        {
            if (receipt.Request.Kind != BlueprintProjectionEditKind.Trim) return false;
            if (!OwnTrimCancellation || !ReferenceEquals(receipt.Request, trimFlight)) return true;
            var request = trimFlight; var plan = receipt.TrimPlan; var part = trimActive;
            if (!TrimBatchCurrent() || !receipt.Succeeded || plan == null || !ReferenceEquals(plan.OriginalMask, part.Target.Mask) ||
                request.ExpectedTrimVersion != (part.Plan?.VerifiedVersion ?? 0) || plan.VerifiedVersion != request.ThroughTrimVersion ||
                plan.RemovedLayerCount < (part.Plan?.RemovedLayerCount ?? 0))
            { CancelProjection(); projectionFeedback = "未能确认修剪范围，已保留原图纸。"; return true; }
            trimFlight = null; trimActive = null;
            if (request.TrimPhase == BlueprintProjectionTrimPhase.Freeze)
            {
                if (!trimFinalizing || !plan.Frozen || plan.RemovedLayerCount != part.Plan.RemovedLayerCount)
                { CancelProjection(); projectionFeedback = "修剪状态已变化，已保留原图纸。"; return true; }
                // Poll may collect the whole batch but the next trusted input
                // still arbitrates cancellation before permanent publication.
                part.Frozen = plan;
                TryDispatchTrim();
            }
            else
            {
                if (plan.Frozen || trimFinalizing) { CancelProjection(); return true; }
                part.Plan = trimPlan = plan;
                var item = part.Target;
                foreach (var source in plan.ObjectBounds)
                {
                    var rect = item.View.DisplayBounds(source);
                    trimObjectGeometry.AddRectangle(new BlueprintProjectionBounds(rect.Left + item.OriginX, rect.Top + item.OriginY, rect.Width, rect.Height));
                }
                trimVerifiedVersion = request.ThroughTrimVersion;
                foreach (var other in trimParts.Values)
                    if (other.Pending.HasContent) { trimVerifiedVersion = Math.Min(trimVerifiedVersion, trimSealedVersion - 1); break; }
                if (trimVerifiedVersion != trimSealedVersion && request.ThroughTrimVersion == trimSealedVersion)
                    TryDispatchTrim();
            }
            trimPreviewRevision++; UpdateTrimFeedback();
            return true;
        }
        private bool CanConfirmGeometry => CreatingRed ? CanConfirmRed : CanInvokeConfirmTrim;
        internal void RequestTrimConfirm(HotkeyChord chord)
        {
            if (!Input.CanStartActions || !CanConfirmGeometry || chord == null || trimCanceledMapping == Input.Mapping) return;
            if (chord.MainKey != 256) { QueueTrimConfirmation(TrimConfirmationSource.PublicBinding); return; }
            // Mouse1 alone retains the original same-map native Draw proof.
            trimConfirmMapping = Input.Mapping; trimConfirmChord = chord;
            trimConfirmRevision = trimPreviewRevision; trimConfirmScene = projectionSceneRevision; trimConfirmTransaction = projectionTransaction;
        }
        internal bool CanRetainTrimConfirmation(long mapping)
        {
            if (mapping != trimConfirmMapping || trimConfirmChord == null || trimConfirmChord.MainKey != 256 ||
                (Input.Mapping != mapping && Input.Mapping != mapping + 1) || trimConfirmRevision != trimPreviewRevision ||
                trimConfirmScene != projectionSceneRevision || trimConfirmTransaction != projectionTransaction || !CanConfirmGeometry || !CanRetainWorldInput) return false;
            return CanRetainEdit || Shell?.CanRetainBlueprintTrimConfirmation == true;
        }
        internal bool ConsumeTrimConfirm(long mapping, bool certified)
        {
            if (trimConfirmMapping < 0 || mapping < trimConfirmMapping) return false;
            bool exact = mapping == trimConfirmMapping;
            bool current = exact && certified && CanRetainTrimConfirmation(mapping);
            trimConfirmMapping = -1; trimConfirmChord = null;
            if (current) QueueTrimConfirmation(TrimConfirmationSource.CertifiedMouse1);
            // Rejected confirmation never falls through as a new drag.
            return exact;
        }
        // These are reached only after their actual controls validate release,
        // layout/preview identity and physical ownership; no public matcher or
        // broad world-editor force gate is applied to a real UI command.
        internal void ConfirmTrimProjection() { QueueTrimConfirmation(TrimConfirmationSource.F5Control); }
        internal void ConfirmTrimToolbar() { QueueTrimConfirmation(TrimConfirmationSource.ToolbarControl); }
        private void QueueTrimConfirmation(TrimConfirmationSource source)
        {
            if (!Input.CanStartActions || !CanConfirmGeometry || trimCanceledMapping == Input.Mapping) return;
            trimReadyMapping = Input.Mapping; trimReadyRevision = trimPreviewRevision; trimReadyScene = projectionSceneRevision;
            trimReadyTransaction = projectionTransaction; trimReadySource = source;
        }
        private void ArbitrateCurrentTrim()
        {
            if (!OwnTrimCancellation && !CreatingRed) { DropUnadmittedTrimConfirmations(); return; }
            if (!CreatingRed && !TrimBatchCurrent()) { CancelProjection(); return; }
            if (trimReadyMapping >= 0)
            {
                bool current = trimReadyMapping == Input.Mapping && trimCanceledMapping != Input.Mapping &&
                    World.Presented(Input.Mapping - 1) &&
                    trimReadyRevision == trimPreviewRevision && trimReadyScene == projectionSceneRevision && trimReadyTransaction == projectionTransaction &&
                    Input.CanStartActions && CanRetainWorldInput && CanConfirmGeometry;
                // Public/certified bindings retain their original narrow gate;
                // UI releases have already proved their actual owning control.
                if (current && (trimReadySource == TrimConfirmationSource.F5Control || trimReadySource == TrimConfirmationSource.ToolbarControl ||
                    CanRetainEdit || Shell?.CanRetainBlueprintTrimConfirmation == true))
                {
                    if (CreatingRed) { CommitRed(); return; }
                    trimFinalizing = true; trimConfirmedVersion = trimVerifiedVersion;
                    trimPreviewRevision++; DropUnadmittedTrimConfirmations(); UpdateTrimFeedback(); TryDispatchTrim();
                }
                trimReadyMapping = -1;
            }
            // Accepting a command and publishing its immutable result have
            // distinct gates. Finalizing disables new confirmation, while the
            // accepted command may wait through ordinary UI/focus suspension.
            if (!trimFrozen || !trimFinalizing || !Input.CanStartActions || !CanRetainWorldInput ||
                !(CanRetainEdit || Shell?.CanRetainBlueprintTrimConfirmation == true) || trimCanceledMapping == Input.Mapping) return;
            if (TrimDragging || HasUnverifiedTrimSelection || trimConfirmedVersion != trimSealedVersion || !TrimBatchCurrent())
            { CancelProjection(); return; }
            CommitTrimPreview();
        }
        private void CommitTrimPreview()
        {
            // All plans are immutable and verified before either color changes.
            foreach (var part in trimParts.Values)
                if (part.Plan?.HasContent == true && (part.Frozen == null || !ReferenceEquals(part.Target.Mask, part.Frozen.OriginalMask)))
                { CancelProjection(); return; }
            CancelAutomaticBuild();
            if (trimRedHit)
            {
                var next = CopyRed();
                foreach (var span in trimManualGeometry.EnumerateSpans()) next.Exclude(span);
                redMap.Replace(next.Freeze().Spans);
            }
            foreach (var part in trimParts.Values)
            {
                if (part.Frozen == null) continue;
                var target = part.Target;
                ReleaseProjectionMatch(target);
                target.Mask = part.Frozen.Mask; target.Qualification = null; target.QualificationRequestedMask = null; target.QualificationRequestedRevision = -1;
                RebuildProjectionMask(target);
                if (target.Mask.RemovedLayerCount >= target.TotalLayerCount) RetireProjection(target, false);
            }
            projectionSceneRevision++; PublishProjectionScene();
            ClearProjectionEditor(); projectionEditKind = BlueprintProjectionEditKind.None;
            ProjectionMode = projectionScene.Count == 0 ? BlueprintProjectionMode.None : BlueprintProjectionMode.Fixed;
            InterruptProjection(); Pointer.Cancel(); Toolbar.Cancel();
            projectionFeedback = "图纸已修剪"; AcceptProjectionSceneSnapshot();
        }
    }
}
