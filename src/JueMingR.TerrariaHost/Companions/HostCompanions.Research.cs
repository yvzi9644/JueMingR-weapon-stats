using System;
using Terraria;
using Terraria.GameContent.Creative;
using Terraria.GameContent.NetModules;
using Terraria.ID;
using Terraria.Net;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class HostCompanions
    {
        // A binding to the native view, never an item in the human's return
        // array. Leaving this page returns the same preview to the cursor.
        private Item[] researchSlots;
        internal bool ResearchSlotOccupied => researchSlots != null;
        internal void ClearResearchSlot() => researchSlots = null;
        internal void ValidateResearchView()
        {
            if (researchSlots != null && (!ResearchMenuOpen() || !researchSlots[0].IsAir || !HasItemGesture))
                ClearResearchSlot();
        }
        private static bool ResearchMenuOpen() => Main.IsJourneyMode && Main.playerInventory &&
            Main.CreativeMenu.IsShowingResearchMenu() && !Main.CreativeMenu.Blocked;

        internal bool ResearchView(Item[] slots, bool clicked, out Item display)
        {
            display = null;
            ValidateResearchView();
            if (ReforgeSlotOccupied || !ResearchMenuOpen() || !slots[0].IsAir || !TryHeldItem(out var actor, out var item))
                return false;
            if (clicked)
            {
                ClaimNativeSlot(false);
                if (ResearchSlotOccupied) ClearResearchSlot();
                else if (actor.Body.difficulty == 3 && !Main.ServerSideCharacter) researchSlots = slots;
                else Feedback = "这名队友当前不能研究物品。";
            }
            if (ReferenceEquals(slots, researchSlots)) display = item;
            return true;
        }

        internal string ResearchDescription()
        {
            ValidateResearchView();
            if (!ResearchSlotOccupied || !TryHeldItem(out var actor, out var item)) return null;
            return actor.Body.creativeTracker.ItemSacrifices.TryGetSacrificeNumbers(item.type, out int have, out int needed)
                ? actor.Profile.Name + "  " + have + "/" + needed : actor.Profile.Name + "  无法研究";
        }

        internal static int ResearchAmount(int held, int have, int needed, bool completeOnly)
        {
            int remaining = needed - have;
            return remaining <= 0 || held <= 0 || completeOnly && held < remaining ? 0 : Math.Min(held, remaining);
        }

        internal CreativeUI.ItemSacrificeResult ConfirmResearch(out int consumed)
        {
            consumed = 0;
            ValidateResearchView();
            if (!ResearchSlotOccupied) return CreativeUI.ItemSacrificeResult.CannotSacrifice;
            return ResearchHeldItem(out consumed);
        }

        private CreativeUI.ItemSacrificeResult ResearchHeldItem(out int consumed)
        {
            consumed = 0;
            if (!TryHeldItem(out var actor, out var item) || !ResearchEligible(actor, item, false, out int count, out bool complete))
                return CreativeUI.ItemSacrificeResult.CannotSacrifice;
            // The source has been prepared and revalidated before this callback.
            // A rejected enqueue discards the intent without writing the debit.
            int type = item.type;
            bool shareUnknown = false;
            if (!ConsumeHeldItem(actor, item, count, () => PublishResearch(actor, type, count, out shareUnknown)))
                return CreativeUI.ItemSacrificeResult.CannotSacrifice;
            consumed = count;
            if (shareUnknown) NotifyItemUnconfirmed(actor, research: true);
            else if (string.IsNullOrEmpty(Feedback))
                Feedback = actor.Profile.Name + "已研究 " + count + " 件物品。" + (Main.netMode == 1 ? "同队共享结果以服务器为准。" : "");
            return complete ? CreativeUI.ItemSacrificeResult.SacrificedAndDone : CreativeUI.ItemSacrificeResult.SacrificedButNotDone;
        }

        private static bool ResearchEligible(Actor actor, Item item, bool completeOnly, out int count, out bool complete)
        {
            count = 0;
            complete = false;
            if (actor == null || item == null || item.IsAir || !Main.IsJourneyMode ||
                actor.Body.difficulty != 3 || Main.ServerSideCharacter ||
                !actor.Body.creativeTracker.ItemSacrifices.TryGetSacrificeNumbers(item.type, out int have, out int needed))
                return false;
            count = ResearchAmount(item.stack, have, needed, completeOnly);
            complete = count == needed - have;
            return count > 0;
        }

        private void ResearchCompanionTrash(Actor actor, Item newTrashCopy, Item previousTrash)
        {
            // Vanilla attempts the incoming copy only if it finishes research,
            // then the overwritten stack. Neither consumes the new trash slot.
            if (!Main.IsJourneyMode) return;
            bool changed = false, shareUnknown = false, rejected = false;
            void TryTrash(Item item, bool completeOnly)
            {
                if (!ResearchEligible(actor, item, completeOnly, out int count, out bool complete)) return;
                if (!PublishResearch(actor, item.type, count, out bool uncertain))
                { rejected = true; return; }
                shareUnknown |= uncertain;
                changed = true;
                Terraria.Audio.SoundEngine.PlaySound(complete ? 64 : 63);
            }
            TryTrash(newTrashCopy, true);
            TryTrash(previousTrash, false);
            if (rejected) Feedback = (changed ? "另一次研究请求未发出。" : "研究请求未发出。") + Feedback;
            if (shareUnknown) NotifyItemUnconfirmed(actor, research: true);
            if (!changed) return;
            pendingItemCaptures.Add(actor.Profile.Id);
            CaptureActorState(actor);
            pendingItemCaptures.Remove(actor.Profile.Id);
        }

        private const string ResearchShareUnknown = "已记入个人研究，同队共享未确认。";

        private static bool PublishResearch(Actor actor, int type, int count, out bool shareUnknown)
        {
            shareUnknown = false;
            if (Main.netMode == 1)
            {
                var connection = actor.Connection;
                if (connection == null || connection.Finished || actor.Closing) return false;
                var packet = NetCreativeUnlocksPlayerReportModule.SerializeSacrificeRequest(actor.Body.whoAmI, type, count);
                try
                {
                    packet.ShrinkToFit();
                    var frame = new byte[packet.Length];
                    Buffer.BlockCopy(packet.Buffer.Data, 0, frame, 0, frame.Length);
                    // A full local queue or explicit refusal proves no send.
                    // The relay may throw after forwarding. Commit the non-SSC
                    // sender's own progress and debit once, never replay the report.
                    try { if (!connection.TrySend(frame)) return false; }
                    catch (CompanionConnection.SendQueueFullException) when (!connection.IsRelay) { return false; }
                    catch (Exception) when (connection.IsRelay) { shareUnknown = true; }
                }
                finally { packet.Recycle(); }
            }
            // Vanilla excludes the sending connection from the broadcast.
            // Register the non-SSC sender once, without touching the human tracker.
            actor.Body.creativeTracker.ItemSacrifices.RegisterItemSacrifice(type, count);
            actor.Dirty = true;
            return true;
        }

        private static bool ConsumeCompanionResearch(Actor actor, byte[] packet)
        {
            if (packet.Length != 8 || packet[0] != MessageID.NetModules ||
                BitConverter.ToUInt16(packet, 1) != NetManager.Instance.GetId<NetCreativeUnlocksPlayerReportModule>()) return false;
            int source = packet[3], type = BitConverter.ToUInt16(packet, 4), amount = BitConverter.ToUInt16(packet, 6);
            var p = actor.Body;
            if (p == null || !actor.Ready || actor.Closing || Main.ServerSideCharacter || !Main.IsJourneyMode ||
                p.difficulty != 3 || source == p.whoAmI || source >= Main.maxPlayers || p.team <= 0 ||
                Main.player[source]?.team != p.team || type <= 0 || type >= ItemID.Count || amount == 0) return true;
            var tracker = p.creativeTracker.ItemSacrifices;
            if (tracker.TryGetSacrificeNumbers(type, out int have, out int needed) && have < needed)
            {
                tracker.RegisterItemSacrifice(type, amount, Main.player[source].name);
                actor.Dirty = true;
            }
            return true;
        }
    }
}
