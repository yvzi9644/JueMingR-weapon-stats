using System;
using JueMingR.Features.Combat;
using JueMingR.Platform.Combat;
using Terraria;
using Terraria.GameContent.Items;
using Terraria.GameInput;
using Terraria.ID;

namespace JueMingR.TerrariaHost.Combat
{
    // The local player's held gesture owns this state. A pending native
    // selection owns a finite use lease, released on confirmation before
    // vanilla or Auto Click receives the next ItemCheck. No attack input is
    // owned here.
    internal sealed class WhipAutoSwitch : IDisposable
    {
        private const int HotbarSize = 10;
        private const int MaxTagSlots = 4;
        private const int RefreshFrames = 60;
        private const int RetryFrames = 120;

        private struct Whip
        {
            internal Item Item;
            internal int Slot, Type, Prefix;
            internal Whip(Item item, int slot) { Item = item; Slot = slot; Type = item.type; Prefix = item.prefix; }
            internal bool Matches(Player player)
            {
                return Item != null && ReferenceEquals(Item, player.inventory[Slot]) &&
                    Item.type == Type && Item.prefix == Prefix && !Item.IsAir;
            }
        }

        private struct Mark
        {
            internal int Type, Duration;
            internal uint Applied;
        }

        private struct TargetReceipt
        {
            internal NpcIdentity Target;
            internal Mark Mark;
        }

        private struct Retry
        {
            internal int Type, Failures;
            internal uint FailedAt;
        }

        private readonly HostCombat host;
        private readonly WhipCombatHooks hooks;
        private readonly Mark[] marks = new Mark[MaxTagSlots];
        private readonly TargetReceipt[] receipts = new TargetReceipt[MaxTagSlots];
        private int receiptCount;
        private readonly Retry[] retries = new Retry[MaxTagSlots - 1];
        private readonly Whip[] candidates = new Whip[MaxTagSlots - 1];
        private NpcIdentity lastHit, ledgerTarget, sideTarget;
        private Whip main, side;
        private long session, intent, selectionToken;
        private int pending = -1;
        private int candidateCount, rosterMainType, rosterMainSlot;
        private bool swinging, returning, sideOffered, sideStarted, sideApplied, mainShot;
        private uint sideOfferedTick;
        private Projectile sidePrimary;
        private int sideKey;
        private bool hasLedger;
        internal bool Selecting { get; private set; }
        internal bool HasReturn { get { return side.Item != null; } }
        internal Exception Error { get; private set; }
        internal bool Ready { get { return hooks != null && Error == null; } }
#if DEBUG
        internal int Decisions { get; private set; }
        internal int HotbarReads { get; private set; }
        internal int TagQueries { get; private set; }
        internal int HitReceipts { get; private set; }
#endif

        internal WhipAutoSwitch(HostCombat host)
        {
            this.host = host;
            if (!host.Tools.Available || !host.Tools.Items.Available) return;
            try { hooks = new WhipCombatHooks(this); }
            catch (Exception error) { Error = error; }
        }

        private bool Enabled { get { return host.IsEnabled(CombatOptions.WhipAutoSwitchFeature); } }

        private static WhipTagEffect Effect(int type)
        {
            var effects = ItemID.Sets.UniqueTagEffects;
            return type > 0 && type < effects.Length ? effects[type] as WhipTagEffect : null;
        }

        private static bool IsWhip(int projectile)
        {
            var whips = ProjectileID.Sets.IsAWhip;
            return projectile > 0 && projectile < whips.Length && whips[projectile];
        }

        private static bool IsWhip(Item item)
        {
            return item != null && !item.IsAir && IsWhip(item.shoot) && Effect(item.type) != null;
        }

        private bool CanUse(Player player)
        {
            return host.Left && host.Tools.Input.CanRetainIntent && !Main.playerInventory &&
                !PlayerInput.Triggers.Current.SmartSelect && !Blueprint.BlueprintHooks.Blocks(player) &&
                host.Admitted(player) && !CombatUse.NativeHoldBlocked(player);
        }

        private bool OtherOwner(Player player)
        {
            var tools = host.Tools;
            var items = tools.Items;
            return tools.Use.Active || host.Handoff.Waiting || tools.Afk?.ControlsUse == true ||
                items.World.Busy || items.World.HasManualOperation || items.ReturningSelection ||
                (host.Use.Active || items.Ownership.HasUse) && !host.Use.CanLendWhipSelection(player);
        }

        private static bool CanChange(Player player)
        {
            var selection = player.selectedItemState;
            return selection.CanChangeSelectedItemImmediately && !selection.HasBufferedChange && !selection.HasActiveOverride;
        }

        private bool SlotFree(Player player, int slot)
        {
            return !host.Tools.Items.Ownership.IsProtected(slot) && !player.inventoryChestStack[slot] &&
                !host.Tools.Items.World.ManualMaterials.Contains(player.inventory[slot]);
        }

        private bool SameGesture(Player player)
        {
            return session == host.Runtime.Generation && intent == host.Tools.SelectionIntent && main.Matches(player);
        }

        internal void Poll()
        {
            if (!Enabled)
            {
                if (hasLedger || lastHit.Session != 0 || candidateCount != 0) ClearHistory();
                if (!swinging && !HasReturn) return;
                Stop();
            }
            if ((swinging || HasReturn) && (Main.gamePaused || !Main.CanUpdateGameplay || Main.playerInventory ||
                Main.drawingPlayerChat || !host.Tools.Input.CanRetainIntent)) Stop();
            if (HasReturn && returning) RestoreIfLegal(host.Player);
        }

        internal void Sample()
        {
            if (!host.Left) lastHit = default(NpcIdentity);
            if (!swinging && !HasReturn) return;
            var player = host.Player;
            if (!Enabled || player == null || !CanUse(player) || (pending < 0 && OtherOwner(player))) Stop();
            if (returning) RestoreIfLegal(player);
        }

        internal void BeforeItemRead(Player player)
        {
            if (!swinging && !HasReturn) return;
            if (!ReferenceEquals(player, host.Player)) return;
            try
            {
                if (!SameGesture(player)) { Abandon(); return; }
                if (pending >= 0) return;
                if (!Enabled || !CanUse(player) || OtherOwner(player))
                {
                    Stop();
                    if (returning) RestoreIfLegal(player);
                    return;
                }

                // A native reuse reservation may still be set at Player.Update's
                // earlier selection point. ItemCheck has now cleared it. Queue
                // ordinary Select: vanilla skips starting the old item while
                // buffered and confirms the new one at the next selection phase.
                if (!CanChange(player)) return;
                if (HasReturn)
                {
                    if (!returning && player.selectedItem == side.Slot && side.Matches(player))
                    {
                        uint now = Main.GameUpdateCount;
                        // Confirmation runs before Sync. The first following
                        // ItemCheck still belongs to the new whip's real use.
                        if (!sideStarted && (!sideOffered || sideOfferedTick == now))
                        {
                            sideOffered = true;
                            sideOfferedTick = now;
                            return;
                        }
                        FinishSide(now);
                    }
                    returning = true;
                    RestoreIfLegal(player);
                    return;
                }

                swinging = false;
                if (player.selectedItem == main.Slot) Examine(player);
                ClearReceipts();
            }
            catch (Exception error) { Fail(error); }
        }

        internal void Started(Player player, Item item)
        {
            if (!Enabled || !ReferenceEquals(player, host.Player)) return;
            try
            {
                int slot = player.selectedItem;
                if (returning || pending >= 0 || slot < 0 || slot >= HotbarSize || player.maxTagEffects <= 1 ||
                    !ReferenceEquals(player.inventory[slot], item) || !IsWhip(item) || !CanUse(player) || OtherOwner(player)) return;
                if (HasReturn)
                {
                    if (slot == side.Slot && side.Matches(player)) sideStarted = true;
                    return;
                }
                session = host.Runtime.Generation;
                intent = host.Tools.SelectionIntent;
                main = new Whip(item, slot);
                // Seed the observed types on the first real main swing. A
                // later Snake Band whip can refresh one of these before this
                // swing ends. Further choices use a fresh end-of-swing scan.
                if (candidateCount == 0 || rosterMainType != item.type || rosterMainSlot != slot)
                    ScanCandidates(player, null, Math.Min(player.maxTagEffects, MaxTagSlots) - 1);
                swinging = candidateCount > 0;
            }
            catch (Exception error) { Fail(error); }
        }

        internal bool BeginShot(Player player, Item item, bool withAudioVisualFeedback)
        {
            bool prior = mainShot;
            mainShot = withAudioVisualFeedback && sideStarted && !returning && Enabled &&
                ReferenceEquals(player, host.Player) && ReferenceEquals(item, side.Item);
            return prior;
        }

        internal void EndShot(bool prior) { mainShot = prior; }

        internal void Created(Player player, Projectile shot)
        {
            if (!mainShot || sidePrimary != null || shot.owner != player.whoAmI ||
                shot.type != side.Item.shoot || shot.tagEffectType != side.Type) return;
            sidePrimary = shot;
            sideKey = (int)shot.key;
        }

        private bool IsLocalWhip(Projectile shot)
        {
            return shot != null && shot.OwnedBySomeone && shot.owner == Main.myPlayer && IsWhip(shot.type);
        }

        internal void AppliedTag(Projectile shot, NPC npc)
        {
            if (!Enabled || !swinging && !sideStarted || !IsLocalWhip(shot)) return;
            try
            {
                var player = host.Player;
                if (player == null || !CanUse(player) || !SameGesture(player) || OtherOwner(player) ||
                    player.maxTagEffects <= 1 || !CombatSelection.Receives(npc, true)) return;
                int type = shot.tagEffectType;
                var effect = Effect(type);
                // This outlet follows the native application, but that method
                // can reject an immune target while an older mark still exists.
                // The public eligibility test is therefore part of the receipt.
                if (effect == null || !Participates(type) || !effect.CanApplyTagToNPC(npc.type) ||
                    !player.TagEffectStack.IsNPCTagged(type, npc.whoAmI)) return;
                uint now = Main.GameUpdateCount;
                var identity = CombatSelection.Identity(npc, session);
                if (sideStarted && type == side.Type && identity.Equals(sideTarget) &&
                    ReferenceEquals(shot, sidePrimary) && (int)shot.key == sideKey) sideApplied = true;
                NpcIdentity aim;
                if (host.Attack != null && host.Attack.TryWhipReceiver(out aim) && !aim.Equals(identity)) return;
                var mark = new Mark { Type = type, Applied = now, Duration = (int)(effect.TagDuration * player.tagEffectDuration) };
                if (hasLedger && identity.Equals(ledgerTarget)) Remember(mark);
                else RecordReceipt(identity, mark);
#if DEBUG
                HitReceipts++;
#endif
            }
            catch (Exception error) { Fail(error); }
        }

        internal void AcceptedHit(int damage, Projectile shot, NPC npc)
        {
            if (!Enabled || damage <= 0 || !swinging && !sideStarted || !IsLocalWhip(shot)) return;
            try
            {
                var player = host.Player;
                if (player != null && CanUse(player) && SameGesture(player) && !OtherOwner(player) &&
                    player.maxTagEffects > 1 && (npc.type == NPCID.TargetDummy || !npc.friendly && !npc.immortal))
                    lastHit = CombatSelection.Identity(npc, session);
            }
            catch (Exception error) { Fail(error); }
        }

        private void Examine(Player player)
        {
            int limit = Math.Min(MaxTagSlots, player.maxTagEffects) - 1;
            if (limit < 1) return;
            NpcIdentity identity = default(NpcIdentity);
            if (host.Attack?.TryWhipReceiver(out identity) != true) identity = lastHit;
            if (!CombatSelection.Valid(identity, session)) return;
            NPC npc = Main.npc[identity.Slot];
            if (!CombatSelection.Receives(npc, true)) return;
            BindLedger(identity);
            var mainEffect = Effect(main.Type);
            if (mainEffect == null || !mainEffect.CanApplyTagToNPC(npc.type)) return;

            // Hotbar order fills the live native allowance. The Snake Band
            // never reserves a slot; its actual whips enter the same ledger.
#if DEBUG
            Decisions++;
#endif
            ScanCandidates(player, npc, limit);
            if (candidateCount == 0) return;
            uint now = Main.GameUpdateCount;
            int minimum = Remaining(player, npc, main.Type, mainEffect, now);
            int next = -1;
            for (int i = 0; i < candidateCount; i++)
            {
                int type = candidates[i].Type;
                if (Cooling(type, now)) continue;
                int remaining = Remaining(player, npc, type, Effect(type), now);
                // The main whip is intentionally first on ties. A natural
                // next main swing can refresh an equally urgent mark.
                if (remaining >= minimum) continue;
                minimum = remaining;
                next = i;
            }

            if (next >= 0 && minimum <= RefreshFrames)
            {
                // Publish the side identity before entering native Select.
                // A failure after vanilla wrote its buffer still has a return.
                side = candidates[next];
                sideTarget = identity;
                if (!Queue(player, side.Slot)) side = default(Whip);
            }
        }

        private bool Participates(int type)
        {
            if (type == main.Type || type == side.Type) return true;
            for (int i = 0; i < candidateCount; i++)
                if (candidates[i].Type == type) return true;
            return false;
        }

        private void ScanCandidates(Player player, NPC npc, int limit)
        {
            rosterMainType = main.Type;
            rosterMainSlot = main.Slot;
            int count = 0;
            for (int slot = 0; slot < HotbarSize && count < limit; slot++)
            {
                if (slot == main.Slot) continue;
#if DEBUG
                HotbarReads++;
#endif
                Item item = player.inventory[slot];
                if (!IsWhip(item) || item.type == main.Type || !SlotFree(player, slot) ||
                    (npc != null && !Effect(item.type).CanApplyTagToNPC(npc.type))) continue;
                int match = 0;
                while (match < count && candidates[match].Type != item.type) match++;
                if (match == count) candidates[count++] = new Whip(item, slot);
            }
            if (count < candidateCount) Array.Clear(candidates, count, candidateCount - count);
            candidateCount = count;
        }

        private int Remaining(Player player, NPC npc, int type, WhipTagEffect effect, uint now)
        {
#if DEBUG
            TagQueries++;
#endif
            if (!player.TagEffectStack.IsNPCTagged(type, npc.whoAmI)) return 0;
            int remaining = 0;
            foreach (var mark in marks)
                if (mark.Type == type)
                {
                    uint elapsed = unchecked(now - mark.Applied);
                    if (mark.Duration > 0 && elapsed < (uint)mark.Duration) remaining = mark.Duration - (int)elapsed;
                    break;
                }

            // The public API exposes presence, never time remaining. Unknown
            // or expired ledger entries are urgent even if the game says yes.
            int buff = effect.PlayerBuffId;
            if (buff == 0 || remaining == 0) return remaining;
            int index = player.FindBuffIndex(buff);
            return index < 0 ? 0 : Math.Min(remaining, player.buffTime[index]);
        }

        private void BindLedger(NpcIdentity target)
        {
            if (hasLedger && target.Equals(ledgerTarget)) return;
            Array.Clear(marks, 0, marks.Length);
            Array.Clear(retries, 0, retries.Length);
            ledgerTarget = target;
            hasLedger = true;
            // Commit only the receiver selected at this legal boundary.
            // Collateral hits never retire the previous target's marks or
            // the target-specific retry count of an outstanding spare swing.
            for (int i = receiptCount - 1; i >= 0; i--)
                if (receipts[i].Target.Equals(target)) Remember(receipts[i].Mark);
        }

        private void Remember(Mark mark)
        {
            int index = 0;
            while (index < marks.Length - 1 && marks[index].Type != mark.Type && marks[index].Type != 0) index++;
            for (int i = index; i > 0; i--) marks[i] = marks[i - 1];
            marks[0] = mark;
        }

        private void RecordReceipt(NpcIdentity target, Mark mark)
        {
            // Between decisions keep only the latest off-target contact per
            // participating type. This carries real first-swing/Snake Band
            // applications into a new lock without keeping NPC histories.
            int index = 0;
            while (index < receiptCount && receipts[index].Mark.Type != mark.Type) index++;
            if (index == receiptCount && receiptCount < receipts.Length) receiptCount++;
            for (int i = Math.Min(index, receipts.Length - 1); i > 0; i--) receipts[i] = receipts[i - 1];
            receipts[0] = new TargetReceipt { Target = target, Mark = mark };
        }

        private void ClearReceipts()
        {
            if (receiptCount == 0) return;
            Array.Clear(receipts, 0, receiptCount);
            receiptCount = 0;
        }

        private bool Cooling(int type, uint now)
        {
            for (int i = 0; i < retries.Length; i++)
                if (retries[i].Type == type)
                {
                    if (retries[i].Failures < 2) return false;
                    if (unchecked(now - retries[i].FailedAt) < RetryFrames) return true;
                    retries[i] = default(Retry);
                    return false;
                }
            return false;
        }

        private void FinishSide(uint now)
        {
            if (!hasLedger || !sideTarget.Equals(ledgerTarget)) return;
            int vacancy = -1;
            int oldest = 0;
            for (int i = 0; i < retries.Length; i++)
            {
                if (retries[i].Type == side.Type)
                {
                    retries[i] = sideApplied ? default(Retry) :
                        new Retry { Type = side.Type, Failures = retries[i].Failures + 1, FailedAt = now };
                    return;
                }
                if (retries[i].Type == 0) vacancy = i;
                if (unchecked(now - retries[i].FailedAt) > unchecked(now - retries[oldest].FailedAt)) oldest = i;
            }
            if (!sideApplied) retries[vacancy < 0 ? oldest : vacancy] = new Retry { Type = side.Type, Failures = 1, FailedAt = now };
        }

        private bool Queue(Player player, int slot)
        {
            if (!CanChange(player) || OtherOwner(player) || !SlotFree(player, slot)) return false;
            // Only the physical kind-0 cadence can hand over. It relinquishes
            // its exact old selection and reacquires through its normal Sync.
            // Everybody else keeps their existing use lease.
            if (host.Use.Active) host.Use.Stop();
            var ownership = host.Tools.Items.Ownership;
            long token = ownership.NewUseToken();
            if (!ownership.TryBeginUse(session, slot, token)) return false;
            pending = slot;
            selectionToken = token;
            Select(player, slot);
            return true;
        }

        private void Select(Player player, int slot)
        {
            Selecting = true;
            try { player.selectedItemState.Select(slot); }
            finally { Selecting = false; }
        }

        internal void BeforeSelection(Player player)
        {
            // A world editor can take input after Combat.Sample. Recheck
            // before vanilla consumes our outward buffer, including native
            // Smart Select's already-copied control for this player update.
            if (pending < 0 || !HasReturn || pending != side.Slot || !ReferenceEquals(player, host.Player)) return;
            try
            {
                if (Enabled && !player.controlTorch && CanUse(player)) return;
                Stop();
                RestoreIfLegal(player);
            }
            catch (Exception error) { Fail(error); }
        }

        internal void SelectionApplied(Player player)
        {
            if (pending < 0 || !ReferenceEquals(player, host.Player)) return;
            try
            {
                if (player.selectedItemState.HasBufferedChange) return;
                int destination = pending;
                EndSelection();
                if (destination == main.Slot) Abandon();
                else if (player.selectedItem != side.Slot) Abandon();
            }
            catch (Exception error) { Fail(error); }
        }

        private void RestoreIfLegal(Player player)
        {
            if (player == null || !host.Runtime.IsSessionActive || !SameGesture(player)) { Abandon(); return; }
            try
            {
                if (pending >= 0)
                {
                    // A stop before confirmation may cancel only its exact
                    // outgoing buffer. Selecting the still-held main slot is
                    // native cancellation; no active animation changes hands.
                    var selection = player.selectedItemState;
                    if (pending == side.Slot && player.selectedItem == main.Slot && !selection.HasActiveOverride &&
                        selection.HasBufferedChange && selection.LastNonOverridenSelection == pending &&
                        host.Tools.Items.Ownership.OwnsUse(session, selectionToken))
                    {
                        Select(player, main.Slot);
                        Abandon();
                    }
                    return;
                }
                if (player.selectedItemState.HasActiveOverride || player.selectedItemState.HasBufferedChange) return;
                if (player.selectedItem != side.Slot || !side.Matches(player)) { Abandon(); return; }
                if (!PlayerInput.Triggers.Current.SmartSelect) Queue(player, main.Slot);
            }
            catch (Exception error) { Fail(error); }
        }

        private void Stop()
        {
            swinging = sideStarted = mainShot = false;
            sidePrimary = null;
            lastHit = default(NpcIdentity);
            ClearReceipts();
            if (HasReturn) returning = true;
        }

        internal void ManualSelection()
        {
            lastHit = default(NpcIdentity);
            ClearReceipts();
            if (swinging || HasReturn) Abandon();
        }

        internal void NativeFailure(Player player, Exception error)
        {
            if ((swinging || HasReturn) && ReferenceEquals(player, host.Player)) Fail(error);
        }

        private void Fail(Exception error)
        {
            if (Error == null) Error = error;
            Stop();
            ClearHistory();
            // Native methods can throw before writing the buffer. Release
            // only our old token; do not discard a buffer vanilla did write.
            var player = host.Player;
            if (pending >= 0 && (player == null || !player.selectedItemState.HasBufferedChange)) EndSelection();
        }

        private void EndSelection()
        {
            if (selectionToken != 0) host.Tools.Items.Ownership.EndUse(session, selectionToken);
            pending = -1;
            selectionToken = 0;
        }

        private void Abandon()
        {
            EndSelection();
            swinging = returning = sideOffered = sideStarted = sideApplied = mainShot = false;
            main = side = default(Whip);
            sidePrimary = null;
            sideTarget = default(NpcIdentity);
        }

        private void ClearHistory()
        {
            Array.Clear(marks, 0, marks.Length);
            Array.Clear(retries, 0, retries.Length);
            Array.Clear(candidates, 0, candidates.Length);
            ClearReceipts();
            ledgerTarget = lastHit = default(NpcIdentity);
            candidateCount = 0;
            hasLedger = false;
        }

        internal void Reset() { Abandon(); ClearHistory(); }
        public void Dispose() { hooks?.Dispose(); }
    }
}
