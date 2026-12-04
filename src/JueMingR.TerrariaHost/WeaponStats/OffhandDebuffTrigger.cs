using System;
using System.Collections.Generic;
using JueMingR.Features.WeaponStats;
using Terraria;
using Terraria.GameInput;

namespace JueMingR.TerrariaHost.WeaponStats
{
    // Safe one-key and continuous hold-to-attack auto-refresh offhand cast state machine.
    // Guarantees the offhand slot actually becomes player.selectedItem and starts its
    // itemAnimation before restoring the main weapon, even on very fast-useTime or
    // channeled weapons.
    internal sealed class OffhandDebuffTrigger
    {
        private enum Phase
        {
            Idle = 0,
            WaitingCurrentSwing = 1,
            FiringOffhand = 2,
            WaitingOffhandFinish = 3
        }

        private const int MaxPhaseTicks = 75;
        private const int SameBuffAutoCooldownTicks = 120; // 2.0s per-buff guard while projectile flies
        private const int BetweenBuffsGapTicks = 18;       // 0.3s gap before chaining next missing buff
        private const int ManualCooldownTicks = 15;        // 0.25s manual debounce

        private readonly Dictionary<int, int> perBuffCooldown = new Dictionary<int, int>(8);
        private readonly List<int> cooldownKeys = new List<int>(8);

        private Phase phase;
        private int phaseTicks;
        private int returnSlot = -1;
        private int offhandSlot = -1;
        private int activeBuffId;
        private int targetNpcIndex = -1;
        private bool castNotified;
        private int globalGapTicks;
        private bool manualQueued;
        private bool triggerWasManual;

        internal Action<int, int> OnLocalBuffCast;

        internal bool IsBusy
        {
            get { return phase != Phase.Idle; }
        }

        internal string StatusText
        {
            get
            {
                if (phase == Phase.WaitingCurrentSwing) return "等待收招...";
                if (phase == Phase.FiringOffhand || phase == Phase.WaitingOffhandFinish)
                {
                    return activeBuffId > 0
                        ? "补挂" + BossDebuffCatalog.GetTargetBuffDisplayName(activeBuffId) + "..."
                        : "补挂中...";
                }
                return string.Empty;
            }
        }

        internal void RequestManualTrigger()
        {
            if (globalGapTicks <= 0)
            {
                manualQueued = true;
            }
        }

        internal void Reset()
        {
            phase = Phase.Idle;
            phaseTicks = 0;
            returnSlot = -1;
            offhandSlot = -1;
            activeBuffId = 0;
            targetNpcIndex = -1;
            castNotified = false;
            manualQueued = false;
            triggerWasManual = false;
        }

        internal void Update(
            WeaponStatsPreferences prefs,
            BossDebuffViewModel vm,
            bool canInteract)
        {
            if (globalGapTicks > 0) globalGapTicks--;
            TickPerBuffCooldowns();

            Player player = Main.myPlayer >= 0 && Main.player != null && Main.myPlayer < Main.player.Length
                ? Main.player[Main.myPlayer]
                : null;

            if (prefs == null || player == null || !player.active || player.dead || !canInteract ||
                Main.gameMenu || Main.dedServ || Main.gamePaused || Main.playerInventory ||
                Main.mapFullscreen || player.mouseInterface || player.CCed)
            {
                if (phase != Phase.Idle)
                {
                    TryRestoreReturnSlot(player, true);
                }
                manualQueued = false;
                return;
            }

            if (phase == Phase.Idle)
            {
                OffhandRefreshCandidate chosen = null;
                bool isManual = false;

                if (manualQueued)
                {
                    manualQueued = false;
                    isManual = true;
                    chosen = PickCandidate(player, prefs, vm, true);
                }
                else if (prefs.BossDebuffEnabled &&
                    prefs.OffhandAutoRefresh &&
                    globalGapTicks <= 0 &&
                    Main.mouseLeft)
                {
                    chosen = PickCandidate(player, prefs, vm, false);
                }

                if (chosen == null || chosen.HotbarSlot < 0 || chosen.HotbarSlot >= 10) return;

                int currentSlot = player.selectedItem;
                if (currentSlot < 0 || currentSlot >= 10) return;
                if (currentSlot == chosen.HotbarSlot)
                {
                    // Already holding the debuff weapon (e.g. ranged main weapon with Ichor bullets)
                    if (isManual)
                    {
                        player.controlUseItem = true;
                        globalGapTicks = ManualCooldownTicks;
                        NotifyCastOnce(vm != null && vm.HasTarget ? vm.TargetNpcIndex : -1, chosen.BuffId);
                    }
                    else
                    {
                        perBuffCooldown[chosen.BuffId] = SameBuffAutoCooldownTicks;
                    }
                    return;
                }

                returnSlot = currentSlot;
                offhandSlot = chosen.HotbarSlot;
                activeBuffId = chosen.BuffId;
                targetNpcIndex = vm != null && vm.HasTarget ? vm.TargetNpcIndex : -1;
                castNotified = false;
                triggerWasManual = isManual;
                phaseTicks = 0;

                if (!isManual && activeBuffId > 0)
                {
                    perBuffCooldown[activeBuffId] = SameBuffAutoCooldownTicks;
                }
                globalGapTicks = isManual ? ManualCooldownTicks : BetweenBuffsGapTicks;

                if (player.itemAnimation <= 1 && !player.selectedItemState.HasBufferedChange)
                {
                    BeginOffhandCast(player);
                }
                else
                {
                    phase = Phase.WaitingCurrentSwing;
                }
                return;
            }

            phaseTicks++;
            if (phaseTicks > MaxPhaseTicks)
            {
                TryRestoreReturnSlot(player, true);
                return;
            }

            if (phase == Phase.WaitingCurrentSwing)
            {
                // Allow channeled weapons to release cleanly so the offhand switch can occur
                if (player.channel)
                {
                    player.channel = false;
                }

                if (player.itemAnimation <= 1 && !player.selectedItemState.HasBufferedChange)
                {
                    BeginOffhandCast(player);
                }
                return;
            }

            if (phase == Phase.FiringOffhand)
            {
                // Keep buffered selection aimed at offhandSlot until Terraria actually switches selectedItem
                if (player.selectedItem != offhandSlot)
                {
                    if (!player.selectedItemState.HasBufferedChange && !player.selectedItemState.HasActiveOverride)
                    {
                        player.selectedItemState.Select(offhandSlot);
                    }
                    if (player.channel)
                    {
                        player.channel = false;
                    }
                    player.controlUseItem = true;
                    if (triggerWasManual)
                    {
                        PlayerInput.Triggers.Current.MouseLeft = true;
                        Main.mouseLeft = true;
                    }
                    return;
                }

                // Now player.selectedItem == offhandSlot!
                // Wait until the offhand weapon actually starts an animation (itemAnimation > 0).
                if (player.itemAnimation > 1)
                {
                    NotifyCastOnce(targetNpcIndex, activeBuffId);
                    phase = Phase.WaitingOffhandFinish;
                    phaseTicks = 0;
                }
                else if (player.itemAnimation == 1)
                {
                    // Ultra-fast 1-tick offhand cast already on its final tick: restore main slot now
                    NotifyCastOnce(targetNpcIndex, activeBuffId);
                    TryRestoreReturnSlot(player, false);
                }
                else
                {
                    player.controlUseItem = true;
                    PlayerInput.Triggers.Current.MouseLeft = true;
                    Main.mouseLeft = true;
                }
                return;
            }

            if (phase == Phase.WaitingOffhandFinish)
            {
                if (player.itemAnimation <= 1)
                {
                    TryRestoreReturnSlot(player, false);
                }
            }
        }

        private OffhandRefreshCandidate PickCandidate(
            Player player,
            WeaponStatsPreferences prefs,
            BossDebuffViewModel vm,
            bool manual)
        {
            List<OffhandRefreshCandidate> list = vm != null && vm.Candidates.Count > 0
                ? vm.Candidates
                : BossDebuffTracker.CollectCandidates(player, prefs.OffhandDebuffSlot, prefs.OffhandDebuffMask);

            // Pass 1: highest-priority candidate that needs refresh and is off per-buff cooldown
            for (int i = 0; i < list.Count; i++)
            {
                OffhandRefreshCandidate c = list[i];
                if (!IsWeaponReady(player, c.HotbarSlot)) continue;
                if (!manual)
                {
                    if (!c.NeedsRefresh || c.IsImmune) continue;
                    if (GetBuffCooldown(c.BuffId) > 0) continue;
                    if (c.HotbarSlot == player.selectedItem) continue;
                    return c;
                }
                if (c.NeedsRefresh && !c.IsImmune)
                {
                    return c;
                }
            }

            // Pass 2 (manual hotkey only): fire the first available configured offhand weapon even if no Boss is present
            if (manual)
            {
                for (int i = 0; i < list.Count; i++)
                {
                    if (IsWeaponReady(player, list[i].HotbarSlot))
                    {
                        return list[i];
                    }
                }
            }

            return null;
        }

        private static bool IsWeaponReady(Player player, int slot)
        {
            if (slot < 0 || slot >= 10 || player == null || player.inventory == null) return false;
            Item item = player.inventory[slot];
            if (item == null || item.IsAir || item.type <= 0) return false;
            if (item.mana > 0 && player.statMana < (int)(item.mana * player.manaCost)) return false;
            return true;
        }

        private int GetBuffCooldown(int buffId)
        {
            int cd;
            return perBuffCooldown.TryGetValue(buffId, out cd) ? cd : 0;
        }

        private void TickPerBuffCooldowns()
        {
            if (perBuffCooldown.Count == 0) return;
            cooldownKeys.Clear();
            foreach (KeyValuePair<int, int> kv in perBuffCooldown)
            {
                cooldownKeys.Add(kv.Key);
            }
            for (int i = 0; i < cooldownKeys.Count; i++)
            {
                int k = cooldownKeys[i];
                int next = perBuffCooldown[k] - 1;
                if (next <= 0) perBuffCooldown.Remove(k);
                else perBuffCooldown[k] = next;
            }
        }

        private void BeginOffhandCast(Player player)
        {
            if (player.selectedItemState.HasActiveOverride)
            {
                Reset();
                return;
            }

            player.selectedItemState.Select(offhandSlot);
            player.controlUseItem = true;
            if (triggerWasManual)
            {
                PlayerInput.Triggers.Current.MouseLeft = true;
                Main.mouseLeft = true;
            }
            phase = Phase.FiringOffhand;
            phaseTicks = 0;
        }

        private void TryRestoreReturnSlot(Player player, bool force)
        {
            if (player != null && player.active &&
                returnSlot >= 0 && returnSlot < 10 &&
                player.selectedItem != returnSlot &&
                !player.selectedItemState.HasActiveOverride)
            {
                if (force || player.itemAnimation <= 1)
                {
                    player.selectedItemState.Select(returnSlot);
                }
            }
            Reset();
        }

        private void NotifyCastOnce(int npcIndex, int buffId)
        {
            if (castNotified || buffId <= 0) return;
            castNotified = true;
            Action<int, int> cb = OnLocalBuffCast;
            if (cb != null)
            {
                cb(npcIndex, buffId);
            }
        }
    }
}
