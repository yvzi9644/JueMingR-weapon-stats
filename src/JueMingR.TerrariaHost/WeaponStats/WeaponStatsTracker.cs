using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using HarmonyLib;
using Terraria;

namespace JueMingR.TerrariaHost.WeaponStats
{
    // Tracks rolling plugin DPS (via Player.addDPS postfix) and active enemy DoT
    // damage-over-time (via negative NPC.lifeRegen sampling). Fails closed silently
    // if the native hook cannot bind so the stats panel still works cleanly.
    internal sealed class WeaponStatsTracker
    {
        private struct DamageSample
        {
            internal long TimestampMs;
            internal int Damage;
        }

        private const long DpsWindowMs = 3000;
        private const int DotSampleWindowSize = 180; // ~3 seconds at 60Hz

        private static readonly Harmony TrackerHarmony = new Harmony("JueMingR.WeaponStats.DpsTracker");
        private static readonly object SyncRoot = new object();
        private static readonly Queue<DamageSample> DamageWindow = new Queue<DamageSample>(128);
        private static readonly Stopwatch Clock = Stopwatch.StartNew();
        private static long rollingDamageSum;
        private static bool hookInstalled;
        private static bool hookFailed;

        internal static Action<int> OnLocalDamageDealt;

        private readonly float[] dotHistory = new float[DotSampleWindowSize];
        private int dotHistoryIndex;
        private int dotHistoryCount;
        private float dotHistorySum;

        internal int PluginDps { get; private set; }
        internal float DotCurrentDps { get; private set; }
        internal float DotAverageDps { get; private set; }

        internal void EnsureHook()
        {
            if (hookInstalled || hookFailed) return;
            try
            {
                MethodInfo addDps = typeof(Player).GetMethod("addDPS", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, new[] { typeof(int) }, null);
                if (addDps != null)
                {
                    TrackerHarmony.Patch(
                        addDps,
                        postfix: new HarmonyMethod(typeof(WeaponStatsTracker), nameof(OnPlayerAddDps)));
                    hookInstalled = true;
                }
                else
                {
                    hookFailed = true;
                }
            }
            catch
            {
                hookFailed = true;
            }
        }

        internal void Clear()
        {
            lock (SyncRoot)
            {
                DamageWindow.Clear();
                rollingDamageSum = 0;
            }
            Array.Clear(dotHistory, 0, dotHistory.Length);
            dotHistoryIndex = 0;
            dotHistoryCount = 0;
            dotHistorySum = 0f;
            PluginDps = 0;
            DotCurrentDps = 0f;
            DotAverageDps = 0f;
        }

        internal void SampleTick(Player player)
        {
            long now = Clock.ElapsedMilliseconds;
            lock (SyncRoot)
            {
                while (DamageWindow.Count > 0 && now - DamageWindow.Peek().TimestampMs > DpsWindowMs)
                {
                    rollingDamageSum -= DamageWindow.Dequeue().Damage;
                }
                if (rollingDamageSum <= 0 || DamageWindow.Count == 0)
                {
                    PluginDps = 0;
                }
                else
                {
                    long oldest = DamageWindow.Peek().TimestampMs;
                    double spanSeconds = Math.Max(1.0, (now - oldest) / 1000.0);
                    PluginDps = (int)Math.Round(rollingDamageSum / spanSeconds);
                }
            }

            // Sample active hostile NPCs' negative lifeRegen for DoT DPS.
            // In vanilla Terraria, lifeRegen < 0 deals (-lifeRegen / 2f) damage per second.
            float currentDot = 0f;
            if (player != null && Main.npc != null)
            {
                for (int i = 0; i < Main.maxNPCs && i < Main.npc.Length; i++)
                {
                    NPC npc = Main.npc[i];
                    if (npc == null || !npc.active || npc.friendly || npc.dontTakeDamage) continue;
                    if (npc.lifeRegen < 0)
                    {
                        currentDot += -npc.lifeRegen * 0.5f;
                    }
                }
            }

            DotCurrentDps = currentDot;
            if (currentDot <= 0.01f && dotHistoryCount > 0 && dotHistorySum <= 0.01f)
            {
                DotAverageDps = 0f;
                return;
            }

            if (dotHistoryCount == DotSampleWindowSize)
            {
                dotHistorySum -= dotHistory[dotHistoryIndex];
            }
            else
            {
                dotHistoryCount++;
            }

            dotHistory[dotHistoryIndex] = currentDot;
            dotHistorySum += currentDot;
            dotHistoryIndex = (dotHistoryIndex + 1) % DotSampleWindowSize;
            DotAverageDps = dotHistoryCount > 0 ? Math.Max(0f, dotHistorySum / dotHistoryCount) : 0f;
        }

        private static void OnPlayerAddDps(Player __instance, int dmg)
        {
            if (dmg <= 0 || __instance == null || __instance.whoAmI != Main.myPlayer) return;
            long now = Clock.ElapsedMilliseconds;
            lock (SyncRoot)
            {
                DamageWindow.Enqueue(new DamageSample { TimestampMs = now, Damage = dmg });
                rollingDamageSum += dmg;
                while (DamageWindow.Count > 2048)
                {
                    rollingDamageSum -= DamageWindow.Dequeue().Damage;
                }
            }
            Action<int> listener = OnLocalDamageDealt;
            if (listener != null)
            {
                try { listener(dmg); } catch { }
            }
        }
    }
}
