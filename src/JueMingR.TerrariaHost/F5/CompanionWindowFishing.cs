using System;
using JueMingR.Platform.Companions;
using JueMingR.TerrariaHost.Fishing;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace JueMingR.TerrariaHost.F5
{
    internal sealed partial class CompanionWindow
    {
        private FishingPresentation fishingPane;
        private bool shownFishing, shownFishingReady;
        private bool fishingPage => pane == Pane.Fishing;
        private float fishingFilterTop;
        private bool FishingPageVisible => Visible && ready && page == 1 && fishingPage && !PasswordPromptVisible;

        private void BuildFishingRows(CompanionProfile profile, float row)
        {
            var behavior = profile.Behavior;
            ConfigurationPair(profile, behavior, CompanionSetting.FishingMode, CompanionSetting.FishingEquipment);
            ConfigurationPair(profile, behavior, CompanionSetting.FishingStorage, CompanionSetting.FishingLoadout);
            ConfigurationPair(profile, behavior, CompanionSetting.FishingTeleport, CompanionSetting.FishingCut);
            ConfigurationPair(profile, behavior, CompanionSetting.FishingChum, null);
            if (host.SaveFailed(profile.Id))
                ConfigurationAction("retry-fishing-save", "保存失败 · 重试保存", () => Command(() => host.RetrySave(profile.Id)), row);
            fishingFilterTop = contentY + bodyOffset - configurationViewport.Y;
        }

        private void PrepareFishingPane(Matrix transform, Vector2 physical, bool resources)
        {
            var profile = FishingPageVisible ? CurrentProfile() : null;
            if (profile == null)
            { RetireFishingPane(); return; }
            // A matching popup release calls Opened before creating its text
            // buffer. Give up the name lease there, never on a mere hover.
            if (fishingPane == null) fishingPane = new FishingPresentation(host, measure) { Opened = rename.CancelEdit };
            host.SetFishingPage(profile.OwnerId, profile.Id);
            fishingPane.PointAt(profile, host.CreationSessionToken, generation, panel, configurationViewport, bodyOffset - fishingFilterTop);
            if (resources) fishingPane.Prepare(true, transform, physical);
            else fishingPane.PrepareLayout(transform, physical);
            int maximum = Math.Max(0, (int)Math.Ceiling(fishingFilterTop + fishingPane.FilterHeight - configurationViewport.Height));
            bodyMaximum = maximum;
            if (bodyOffset <= maximum) return;
            bodyOffset = maximum; Invalidate();
            PrepareWindow(transform, physical, resources);
            fishingPane.PointAt(profile, host.CreationSessionToken, generation, panel, configurationViewport, bodyOffset - fishingFilterTop);
            if (resources) fishingPane.Prepare(true, transform, physical);
            else fishingPane.PrepareLayout(transform, physical);
        }

        private bool ProcessFishingPane(KeyboardState keys, Vector2 point, bool focused, int wheel, bool left, bool right)
        {
            if (fishingPane == null) return false;
            bool popup = fishingPane.Visible, editingFishing = fishingPane.Editor != null;
            fishingPane.ProcessPopup(true, keys, point, ready, focused, wheel);
            // Fishing claims its pointer before the parent can blur the name.
            // Allow a popup handoff, but never arm a list mutation (e.g. Clear)
            // on a dismissal press or a new editor during a pending rename.
            bool press = left && !previousLeft;
            bool dismiss = press && rename.Editor != null && !fishingPane.SecondaryEntryAt(point);
            fishingPane.ProcessInput(true, keys, point, ready, focused, dragging || dismiss || rename.AwaitingReceipt, wheel);
            if (press && fishingPane.ConsumeLeft)
            {
                if (dismiss) rename.CancelEdit();
                else rename.ResetClick();
            }
            bool escape = (popup || editingFishing) && input.Hotkeys.IsNew((int)Keys.Escape);
            if (escape) input.ConsumeCancellation((int)Keys.Escape);
            if (!escape && !fishingPane.OwnsPopupGesture) return false;

            // Closing an editor cannot replay the press/release against the
            // configuration buttons or the Terraria world underneath it.
            OwnsPointer = fishingPane.OwnsPointer || fishingPane.BlockPointer;
            ConsumeWheel = fishingPane.ConsumeWheel || popup && fishingPane.BlocksPageWheel;
            leftTail |= fishingPane.ConsumeLeft;
            rightTail |= fishingPane.ConsumeRight;
            armedKey = null; previousLeft = left; previousRight = right;
            ReleaseTails(left, right, focused);
            PrepareHint();
            return true;
        }

        private void RetireFishingPane()
        {
            if (fishingPane == null) return;
            leftTail |= fishingPane.ConsumeLeft; rightTail |= fishingPane.ConsumeRight;
            fishingPane.Dispose(); fishingPane = null;
            host.SetFishingPage(Guid.Empty, Guid.Empty);
        }
    }
}
