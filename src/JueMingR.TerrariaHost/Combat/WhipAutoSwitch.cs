using System;
using System.Collections.Generic;
using JueMingR.Features.Combat;
using JueMingR.Features.WeaponStats;
using JueMingR.Platform.Combat;
using Terraria;
using Terraria.GameContent.Items;
using Terraria.GameInput;
using Terraria.ID;

namespace JueMingR.TerrariaHost.Combat
{
    internal struct WhipSwitchProfile
    {
        internal bool UseCustomList;
        internal int RefreshFrames;
        internal int RetryCooldownFrames;
        internal bool SingleSlotSpeedBuff;
        internal bool SkipSpeedWhipWhileBuffActive;
        internal bool ReturnToFirst;
        internal string CycleSpec;
    }
    // The local player's held gesture owns this state. A pending native
    // selection owns a finite use lease, released on confirmation before
    // vanilla or Auto Click receives the next ItemCheck. No attack input is
    // owned here.
    internal sealed class WhipAutoSwitch : IDisposable
    {
        private const int HotbarSize = 10;
        private const int MaxTagSlots = 4;
        private const int MaxLedgerTargets = 8;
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

        private sealed class TargetLedger
        {
            internal NpcIdentity Target;
            internal readonly Mark[] Marks = new Mark[MaxTagSlots];
            internal readonly Retry[] Retries = new Retry[MaxTagSlots - 1];

            internal void Clear()
            {
                Target = default(NpcIdentity);
                Array.Clear(Marks, 0, Marks.Length);
                Array.Clear(Retries, 0, Retries.Length);
            }
        }

        private readonly HostCombat host;
        private readonly WhipCombatHooks hooks;
        private readonly TargetLedger[] ledgers = new TargetLedger[MaxLedgerTargets];
        private int ledgerCount;
        private readonly TargetReceipt[] receipts = new TargetReceipt[MaxTagSlots];
        private int receiptCount;
        private readonly Whip[] candidates = new Whip[MaxTagSlots - 1];
        private NpcIdentity lastHit, sideTarget;
        private Whip main, side;
        private long session, intent, selectionToken;
        private int pending = -1;
        private readonly List<WhipCycleStep> rotateSteps = new List<WhipCycleStep>(WhipCycleCodec.MaxSteps);
        private int rotateIndex = -1, rotateSwingsDone, gestureReturnSlot = -1;
        private int candidateCount, rosterMainType, rosterMainSlot;
        private bool rosterUseCustom, rosterSingleSlot;
        private string rosterCustomSpec = string.Empty;
        private bool swinging, returning, spinePending, sideOffered, sideStarted, sideApplied, mainShot;
        private uint sideOfferedTick;
        private Projectile sidePrimary;
        private int sideKey;
        private bool hasLedger;
        internal Func<WhipSwitchProfile> ProfileProvider;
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
            for (int i = 0; i < MaxLedgerTargets; i++) ledgers[i] = new TargetLedger();
            if (!host.Tools.Available || !host.Tools.Items.Available) return;
            try { hooks = new WhipCombatHooks(this); }
            catch (Exception error) { Error = error; }
        }

        private WhipSwitchProfile ActiveProfile()
        {
            if (ProfileProvider == null)
            {
                return new WhipSwitchProfile
                {
                    RefreshFrames = RefreshFrames,
                    RetryCooldownFrames = RetryFrames
                };
            }
            WhipSwitchProfile p = ProfileProvider();
            p.RefreshFrames = WeaponStatsPreferences.ClampWhipRefreshFrames(p.RefreshFrames);
            p.RetryCooldownFrames = WeaponStatsPreferences.ClampWhipRetryCooldownFrames(p.RetryCooldownFrames);
            return p;
        }

        private bool Enabled { get { return host.IsEnabled(CombatOptions.WhipAutoSwitchFeature); } }

        private static bool SingleSlotSpeedMode(Player player, WhipSwitchProfile profile)
        {
            return player != null && player.maxTagEffects <= 1 && profile.SingleSlotSpeedBuff;
        }

        private static int SideLimit(Player player, WhipSwitchProfile profile)
        {
            if (player == null) return 0;
            if (player.maxTagEffects > 1) return Math.Min(MaxTagSlots, player.maxTagEffects) - 1;
            return profile.SingleSlotSpeedBuff ? MaxTagSlots - 1 : 0;
        }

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
                if (hasLedger || ledgerCount != 0 || lastHit.Session != 0 || candidateCount != 0) ClearHistory();
                if (!swinging && !HasReturn && !spinePending) return;
                Stop();
            }
            if ((swinging || HasReturn || spinePending) && (Main.gamePaused || !Main.CanUpdateGameplay || Main.playerInventory ||
                Main.drawingPlayerChat || !host.Tools.Input.CanRetainIntent)) Stop();
            if (HasReturn && returning) RestoreIfLegal(host.Player);
        }

        internal void Sample()
        {
            if (!host.Left)
            {
                lastHit = default(NpcIdentity);
                if (!swinging && !HasReturn && !spinePending && gestureReturnSlot >= 0)
                {
                    Stop();
                    if (returning) RestoreIfLegal(host.Player);
                    return;
                }
            }
            if (!swinging && !HasReturn && !spinePending) return;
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

        private void RebuildRotateSteps(Player player, string spec)
        {
            rotateSteps.Clear();
            if (player == null || player.inventory == null || string.IsNullOrWhiteSpace(spec)) return;
            List<WhipCycleStep> parsed = WhipCycleCodec.Parse(spec);
            for (int i = 0; i < parsed.Count; i++)
            {
                WhipCycleStep step = parsed[i];
                if (step.IsTagRefresh || step.Slot < 0 || step.Slot >= HotbarSize) continue;
                if (!IsWhip(player.inventory[step.Slot])) continue;
                rotateSteps.Add(step);
            }
        }

        private bool HasRotationSpine()
        {
            if (rotateSteps.Count < 2) return false;
            int first = rotateSteps[0].Slot;
            for (int i = 1; i < rotateSteps.Count; i++)
            {
                if (rotateSteps[i].Slot != first) return true;
            }
            return false;
        }

        private void ResetSpine()
        {
            rotateIndex = -1;
            rotateSwingsDone = 0;
            gestureReturnSlot = -1;
            spinePending = false;
            rotateSteps.Clear();
        }

        internal void Started(Player player, Item item)
        {
            if (!Enabled || !ReferenceEquals(player, host.Player)) return;
            try
            {
                WhipSwitchProfile profile = ActiveProfile();
                int slot = player.selectedItem;
                RebuildRotateSteps(player, profile.CycleSpec);
                bool hasSpine = HasRotationSpine();
                int sideLimit = SideLimit(player, profile);
                if (returning || pending >= 0 || slot < 0 || slot >= HotbarSize || (sideLimit < 1 && !hasSpine) ||
                    !ReferenceEquals(player.inventory[slot], item) || !IsWhip(item) || !CanUse(player) || OtherOwner(player)) return;
                if (HasReturn)
                {
                    if (slot == side.Slot && side.Matches(player)) sideStarted = true;
                    return;
                }
                session = host.Runtime.Generation;
                intent = host.Tools.SelectionIntent;
                main = new Whip(item, slot);
                if (rotateSteps.Count > 0)
                {
                    if (gestureReturnSlot < 0) gestureReturnSlot = rotateSteps[0].Slot;
                    if (hasSpine && (rotateIndex < 0 || rotateIndex >= rotateSteps.Count || rotateSteps[rotateIndex].Slot != slot))
                    {
                        rotateIndex = 0;
                        rotateSwingsDone = 0;
                        for (int i = 0; i < rotateSteps.Count; i++)
                        {
                            if (rotateSteps[i].Slot == slot) { rotateIndex = i; break; }
                        }
                    }
                }
                else if (gestureReturnSlot < 0)
                {
                    gestureReturnSlot = slot;
                }
                // Seed the observed types on the first real main swing. A
                // later Snake Band whip can refresh one of these before this
                // swing ends. Further choices use a fresh end-of-swing scan.
                bool singleSlot = SingleSlotSpeedMode(player, profile);
                string customSpec = profile.CycleSpec ?? string.Empty;
                if (sideLimit >= 1 && (candidateCount == 0 || rosterMainType != item.type || rosterMainSlot != slot ||
                    rosterUseCustom != profile.UseCustomList || rosterSingleSlot != singleSlot ||
                    !string.Equals(rosterCustomSpec, customSpec, StringComparison.Ordinal)))
                    ScanCandidates(player, null, sideLimit, profile);
                swinging = candidateCount > 0 || hasSpine;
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
                WhipSwitchProfile profile = ActiveProfile();
                if (player == null || !CanUse(player) || !SameGesture(player) || OtherOwner(player) ||
                    SideLimit(player, profile) < 1 || !CombatSelection.Receives(npc, true)) return;
                int type = shot.tagEffectType;
                var effect = Effect(type);
                // This outlet follows the native application, but that method
                // can reject an immune target while an older mark still exists.
                // The public eligibility test is therefore part of the receipt.
                if (effect == null || !Participates(type) || !effect.CanApplyTagToNPC(npc.type)) return;
                bool singleSlotSpeed = SingleSlotSpeedMode(player, profile);
                bool speedBuffOnly = singleSlotSpeed || (profile.SkipSpeedWhipWhileBuffActive && effect.PlayerBuffId > 0);
                if (!speedBuffOnly && !player.TagEffectStack.IsNPCTagged(type, npc.whoAmI)) return;
                if (speedBuffOnly && (effect.PlayerBuffId <= 0 || player.FindBuffIndex(effect.PlayerBuffId) < 0)) return;
                uint now = Main.GameUpdateCount;
                var identity = CombatSelection.Identity(npc, session);
                if (sideStarted && type == side.Type &&
                    (speedBuffOnly || (identity.Equals(sideTarget) && ReferenceEquals(shot, sidePrimary) && (int)shot.key == sideKey)))
                    sideApplied = true;
                var mark = new Mark { Type = type, Applied = now, Duration = (int)(effect.TagDuration * player.tagEffectDuration) };
                NpcIdentity aim;
                bool aimMismatch = host.Attack != null && host.Attack.TryWhipReceiver(out aim) && !aim.Equals(identity);
                TargetLedger existing = FindLedger(identity);
                if (existing != null)
                {
                    Remember(existing.Marks, mark);
                    if (aimMismatch) return;
                }
                else
                {
                    if (aimMismatch) return;
                    RecordReceipt(identity, mark);
                }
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
                WhipSwitchProfile profile = ActiveProfile();
                if (player != null && CanUse(player) && SameGesture(player) && !OtherOwner(player) &&
                    SideLimit(player, profile) >= 1 && (npc.type == NPCID.TargetDummy || !npc.friendly && !npc.immortal))
                    lastHit = CombatSelection.Identity(npc, session);
            }
            catch (Exception error) { Fail(error); }
        }

        private void Examine(Player player)
        {
            WhipSwitchProfile profile = ActiveProfile();
            RebuildRotateSteps(player, profile.CycleSpec);
            bool hasSpine = HasRotationSpine();
            int limit = SideLimit(player, profile);

            // Priority 1: Urgent tag/speed-buff refresh interrupt ([补标])
            if (limit >= 1)
            {
                NpcIdentity identity = default(NpcIdentity);
                if (host.Attack?.TryWhipReceiver(out identity) != true) identity = lastHit;
                if (CombatSelection.Valid(identity, session))
                {
                    NPC npc = Main.npc[identity.Slot];
                    var mainEffect = Effect(main.Type);
                    if (CombatSelection.Receives(npc, true) && mainEffect != null && mainEffect.CanApplyTagToNPC(npc.type))
                    {
                        BindLedger(identity);
#if DEBUG
                        Decisions++;
#endif
                        ScanCandidates(player, npc, limit, profile);
                        if (candidateCount > 0)
                        {
                            uint now = Main.GameUpdateCount;
                            int refreshThreshold = profile.RefreshFrames;
                            bool singleSlotSpeed = SingleSlotSpeedMode(player, profile);
                            bool skipActiveSpeedBuff = profile.SkipSpeedWhipWhileBuffActive;
                            int minimum = singleSlotSpeed ? refreshThreshold + 1 : Remaining(player, npc, main.Type, mainEffect, now);
                            int next = -1;
                            for (int i = 0; i < candidateCount; i++)
                            {
                                int type = candidates[i].Type;
                                if (Cooling(type, now, profile.RetryCooldownFrames)) continue;
                                var eff = Effect(type);
                                int speedBuffId = eff != null ? eff.PlayerBuffId : 0;
                                int remaining;
                                if (singleSlotSpeed)
                                {
                                    int bIdx = speedBuffId > 0 ? player.FindBuffIndex(speedBuffId) : -1;
                                    remaining = bIdx < 0 ? 0 : player.buffTime[bIdx];
                                }
                                else if (skipActiveSpeedBuff && speedBuffId > 0)
                                {
                                    int bIdx = player.FindBuffIndex(speedBuffId);
                                    // Speed whip still has active player speed buff above the refresh window:
                                    // skip re-whipping even if target switched (e.g., Skeletron Prime arms) or NPC tag was evicted.
                                    if (bIdx >= 0 && player.buffTime[bIdx] > refreshThreshold) continue;
                                    remaining = bIdx < 0 ? 0 : player.buffTime[bIdx];
                                }
                                else
                                {
                                    remaining = Remaining(player, npc, type, eff, now);
                                }
                                // The main whip is intentionally first on ties. A natural
                                // next main swing can refresh an equally urgent mark.
                                if (remaining >= minimum) continue;
                                minimum = remaining;
                                next = i;
                            }

                            if (next >= 0 && minimum <= refreshThreshold)
                            {
                                // Publish the side identity before entering native Select.
                                // A failure after vanilla wrote its buffer still has a return.
                                side = candidates[next];
                                sideTarget = identity;
                                if (Queue(player, side.Slot)) return;
                                side = default(Whip);
                            }
                        }
                    }
                }
            }

            // Priority 2: Rotation spine advance ([轮切])
            if (!hasSpine) return;
            if (rotateIndex < 0 || rotateIndex >= rotateSteps.Count)
            {
                rotateIndex = 0;
                rotateSwingsDone = 0;
            }
            if (rotateSteps[rotateIndex].Slot == player.selectedItem)
            {
                rotateSwingsDone++;
                if (rotateSwingsDone >= rotateSteps[rotateIndex].Hits)
                {
                    rotateSwingsDone = 0;
                    rotateIndex = (rotateIndex + 1) % rotateSteps.Count;
                }
            }
            else
            {
                for (int i = 0; i < rotateSteps.Count; i++)
                {
                    if (rotateSteps[i].Slot == player.selectedItem)
                    {
                        rotateIndex = i;
                        rotateSwingsDone = 1;
                        if (rotateSwingsDone >= rotateSteps[i].Hits)
                        {
                            rotateSwingsDone = 0;
                            rotateIndex = (rotateIndex + 1) % rotateSteps.Count;
                        }
                        break;
                    }
                }
            }

            int nextSpineSlot = rotateSteps[rotateIndex].Slot;
            if (nextSpineSlot != player.selectedItem && SlotFree(player, nextSpineSlot))
            {
                spinePending = true;
                if (!Queue(player, nextSpineSlot))
                {
                    spinePending = false;
                }
            }
        }

        private bool Participates(int type)
        {
            if (type == main.Type || type == side.Type) return true;
            for (int i = 0; i < candidateCount; i++)
                if (candidates[i].Type == type) return true;
            return false;
        }

        private void ScanCandidates(Player player, NPC npc, int limit, WhipSwitchProfile profile)
        {
            rosterMainType = main.Type;
            rosterMainSlot = main.Slot;
            bool singleSlotSpeed = SingleSlotSpeedMode(player, profile);
            rosterUseCustom = profile.UseCustomList;
            rosterSingleSlot = singleSlotSpeed;
            rosterCustomSpec = profile.CycleSpec ?? string.Empty;

            int rotateSlotMask = 0;
            List<WhipCycleStep> allSteps = WhipCycleCodec.Parse(rosterCustomSpec);
            for (int i = 0; i < allSteps.Count; i++)
            {
                if (!allSteps[i].IsTagRefresh)
                {
                    rotateSlotMask |= (1 << allSteps[i].Slot);
                }
            }

            int count = 0;
            for (int i = 0; i < allSteps.Count && count < limit; i++)
            {
                if (!allSteps[i].IsTagRefresh) continue;
                int slot = allSteps[i].Slot;
                if (slot < 0 || slot >= HotbarSize || slot == main.Slot) continue;
                TryAddCandidate(player, npc, slot, singleSlotSpeed, ref count);
            }

            if (!profile.UseCustomList || allSteps.Count == 0)
            {
                for (int slot = 0; slot < HotbarSize && count < limit; slot++)
                {
                    if (slot == main.Slot || (rotateSlotMask & (1 << slot)) != 0) continue;
                    TryAddCandidate(player, npc, slot, singleSlotSpeed, ref count);
                }
            }
            if (count < candidateCount) Array.Clear(candidates, count, candidateCount - count);
            candidateCount = count;
        }

        private void TryAddCandidate(Player player, NPC npc, int slot, bool requireSpeedBuff, ref int count)
        {
#if DEBUG
            HotbarReads++;
#endif
            Item item = player.inventory[slot];
            if (!IsWhip(item) || item.type == main.Type || !SlotFree(player, slot)) return;
            var effect = Effect(item.type);
            if (effect == null) return;
            if (requireSpeedBuff && effect.PlayerBuffId <= 0) return;
            if (npc != null && !effect.CanApplyTagToNPC(npc.type)) return;
            int match = 0;
            while (match < count && candidates[match].Type != item.type) match++;
            if (match == count) candidates[count++] = new Whip(item, slot);
        }

        private int Remaining(Player player, NPC npc, int type, WhipTagEffect effect, uint now)
        {
#if DEBUG
            TagQueries++;
#endif
            if (!player.TagEffectStack.IsNPCTagged(type, npc.whoAmI)) return 0;
            int remaining = 0;
            if (hasLedger && ledgerCount > 0)
            {
                Mark[] activeMarks = ledgers[0].Marks;
                for (int i = 0; i < activeMarks.Length; i++)
                {
                    Mark mark = activeMarks[i];
                    if (mark.Type == type)
                    {
                        uint elapsed = unchecked(now - mark.Applied);
                        if (mark.Duration > 0 && elapsed < (uint)mark.Duration) remaining = mark.Duration - (int)elapsed;
                        break;
                    }
                }
            }

            // The public API exposes presence, never time remaining. Unknown
            // or expired ledger entries are urgent even if the game says yes.
            int buff = effect.PlayerBuffId;
            if (buff == 0 || remaining == 0) return remaining;
            int index = player.FindBuffIndex(buff);
            return index < 0 ? 0 : Math.Min(remaining, player.buffTime[index]);
        }

        private TargetLedger FindLedger(NpcIdentity target)
        {
            for (int i = 0; i < ledgerCount; i++)
            {
                if (ledgers[i].Target.Equals(target)) return ledgers[i];
            }
            return null;
        }

        private void PromoteLedger(int index)
        {
            if (index <= 0 || index >= ledgerCount) return;
            TargetLedger chosen = ledgers[index];
            for (int i = index; i > 0; i--) ledgers[i] = ledgers[i - 1];
            ledgers[0] = chosen;
        }

        private void CommitReceiptsFor(TargetLedger ledger, NpcIdentity target)
        {
            // Commit only the receiver selected at this legal boundary.
            // Collateral hits never retire the previous target's marks or
            // the target-specific retry count of an outstanding spare swing.
            for (int i = receiptCount - 1; i >= 0; i--)
                if (receipts[i].Target.Equals(target)) Remember(ledger.Marks, receipts[i].Mark);
        }

        private void BindLedger(NpcIdentity target)
        {
            if (hasLedger && ledgerCount > 0 && ledgers[0].Target.Equals(target)) return;
            for (int i = 0; i < ledgerCount; i++)
            {
                if (ledgers[i].Target.Equals(target))
                {
                    PromoteLedger(i);
                    hasLedger = true;
                    CommitReceiptsFor(ledgers[0], target);
                    return;
                }
            }

            int slot;
            if (ledgerCount < MaxLedgerTargets)
            {
                slot = ledgerCount++;
            }
            else
            {
                slot = MaxLedgerTargets - 1;
                for (int i = MaxLedgerTargets - 1; i >= 0; i--)
                {
                    if (!CombatSelection.Valid(ledgers[i].Target, session))
                    {
                        slot = i;
                        break;
                    }
                }
            }

            PromoteLedger(slot);
            ledgers[0].Clear();
            ledgers[0].Target = target;
            hasLedger = true;
            CommitReceiptsFor(ledgers[0], target);
        }

        private static void Remember(Mark[] targetMarks, Mark mark)
        {
            int index = 0;
            while (index < targetMarks.Length - 1 && targetMarks[index].Type != mark.Type && targetMarks[index].Type != 0) index++;
            for (int i = index; i > 0; i--) targetMarks[i] = targetMarks[i - 1];
            targetMarks[0] = mark;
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

        private bool Cooling(int type, uint now, int cooldownFrames)
        {
            if (cooldownFrames <= 0 || !hasLedger || ledgerCount <= 0) return false;
            Retry[] activeRetries = ledgers[0].Retries;
            for (int i = 0; i < activeRetries.Length; i++)
                if (activeRetries[i].Type == type)
                {
                    if (activeRetries[i].Failures < 2) return false;
                    if (unchecked(now - activeRetries[i].FailedAt) < (uint)cooldownFrames) return true;
                    activeRetries[i] = default(Retry);
                    return false;
                }
            return false;
        }

        private void FinishSide(uint now)
        {
            if (!hasLedger) return;
            TargetLedger entry = FindLedger(sideTarget);
            if (entry == null) return;
            Retry[] targetRetries = entry.Retries;
            int vacancy = -1;
            int oldest = 0;
            for (int i = 0; i < targetRetries.Length; i++)
            {
                if (targetRetries[i].Type == side.Type)
                {
                    targetRetries[i] = sideApplied ? default(Retry) :
                        new Retry { Type = side.Type, Failures = targetRetries[i].Failures + 1, FailedAt = now };
                    return;
                }
                if (targetRetries[i].Type == 0) vacancy = i;
                if (unchecked(now - targetRetries[i].FailedAt) > unchecked(now - targetRetries[oldest].FailedAt)) oldest = i;
            }
            if (!sideApplied) targetRetries[vacancy < 0 ? oldest : vacancy] = new Retry { Type = side.Type, Failures = 1, FailedAt = now };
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

        private void CancelPendingSpine(Player player)
        {
            if (!spinePending || pending < 0 || player == null) return;
            var selection = player.selectedItemState;
            if (player.selectedItem == main.Slot && !selection.HasActiveOverride &&
                selection.HasBufferedChange && selection.LastNonOverridenSelection == pending &&
                host.Tools.Items.Ownership.OwnsUse(session, selectionToken))
            {
                Select(player, main.Slot);
                EndSelection();
            }
        }

        internal void BeforeSelection(Player player)
        {
            // A world editor can take input after Combat.Sample. Recheck
            // before vanilla consumes our outward buffer, including native
            // Smart Select's already-copied control for this player update.
            if (pending < 0 || !ReferenceEquals(player, host.Player)) return;
            if (spinePending)
            {
                try
                {
                    if (Enabled && !player.controlTorch && CanUse(player)) return;
                    CancelPendingSpine(player);
                    ResetSpine();
                    Abandon();
                }
                catch (Exception error) { Fail(error); }
                return;
            }
            if (!HasReturn || pending != side.Slot) return;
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
                if (spinePending)
                {
                    spinePending = false;
                    if (player.selectedItem == destination && destination >= 0 && destination < HotbarSize && IsWhip(player.inventory[destination]))
                    {
                        main = new Whip(player.inventory[destination], destination);
                        // SelectionApplied runs before Player.ItemCheck while itemAnimation == 0
                        // (CanChange == true). Keep swinging == false so BeforeItemRead skips
                        // this tick and lets vanilla ItemCheck start the actual swing, which
                        // then invokes Started() to set swinging = true.
                    }
                    else
                    {
                        ResetSpine();
                        Abandon();
                    }
                    return;
                }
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
            CancelPendingSpine(host.Player);
            swinging = sideStarted = mainShot = false;
            sidePrimary = null;
            lastHit = default(NpcIdentity);
            ClearReceipts();
            if (pending < 0 && !HasReturn)
            {
                WhipSwitchProfile profile = ActiveProfile();
                var player = host.Player;
                if (profile.ReturnToFirst && gestureReturnSlot >= 0 && gestureReturnSlot < HotbarSize &&
                    player != null && player.selectedItem >= 0 && player.selectedItem < HotbarSize &&
                    player.selectedItem != gestureReturnSlot &&
                    IsWhip(player.inventory[gestureReturnSlot]) &&
                    IsWhip(player.inventory[player.selectedItem]) &&
                    SlotFree(player, gestureReturnSlot) &&
                    SameGesture(player))
                {
                    side = new Whip(player.inventory[player.selectedItem], player.selectedItem);
                    main = new Whip(player.inventory[gestureReturnSlot], gestureReturnSlot);
                }
            }
            ResetSpine();
            if (HasReturn) returning = true;
        }

        internal void ManualSelection()
        {
            lastHit = default(NpcIdentity);
            ClearReceipts();
            ResetSpine();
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
            swinging = returning = spinePending = sideOffered = sideStarted = sideApplied = mainShot = false;
            main = side = default(Whip);
            sidePrimary = null;
            sideTarget = default(NpcIdentity);
        }

        private void ClearHistory()
        {
            for (int i = 0; i < MaxLedgerTargets; i++) ledgers[i].Clear();
            ledgerCount = 0;
            Array.Clear(candidates, 0, candidates.Length);
            ClearReceipts();
            ResetSpine();
            lastHit = default(NpcIdentity);
            candidateCount = 0;
            hasLedger = false;
        }

        internal void Reset() { Abandon(); ClearHistory(); }
        public void Dispose() { hooks?.Dispose(); }
    }
}
