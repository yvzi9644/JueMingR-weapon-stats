using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Terraria;
using Terraria.Audio;
using Terraria.DataStructures;

namespace JueMingR.TerrariaHost.Instruments
{
    // Observe actual local sound outlets. Only a started background note
    // can disregard stale hover at the native instrument sound check.
    internal static class InstrumentHooks
    {
        private static HostInstrumentGuide guide;
        private static Tools.HostTools tools;
        internal static HostInstrumentPlayer Playback;
        internal static bool Available => guide != null && guide.Strikes.Failure == null;

        internal static void Install(HostInstrumentGuide owner, Tools.HostTools host)
        {
            StartupHooks.Install(() =>
            {
                var target = AccessTools.Method(typeof(Player), "ItemCheck_PlayInstruments", new[] { typeof(Item) });
                if (target == null) throw new MissingMethodException("ItemCheck_PlayInstruments");
                new Harmony("JueMingR.InstrumentStrikes").Patch(target,
                    transpiler: new HarmonyMethod(typeof(InstrumentHooks), nameof(ObserveOutlets)));
            }, owner.Strikes.Fail, () => { guide = owner; tools = host; });
        }

        // Two direct sound calls cover harp/bell and axe. The three remaining
        // calls select chords or percussion. Observing the local caller avoids
        // counting packet 58 reception, UI previews and SparkleGuitar shots.
        private static IEnumerable<CodeInstruction> ObserveOutlets(IEnumerable<CodeInstruction> instructions)
        {
            int sounds = 0, chords = 0, drums = 0, hoverChecks = 0;
            var observer = AccessTools.Method(typeof(InstrumentHooks), nameof(Played));
            var mouse = AccessTools.Field(typeof(Player), nameof(Player.mouseInterface));
            var blocks = AccessTools.Method(typeof(InstrumentHooks), nameof(HoverBlocksSound));
            foreach (var instruction in instructions)
            {
                // Vanilla tests hover again after starting the item, before
                // axe, chords and drums. Keep the player on the stack and
                // pass the native item without changing the player's flag.
                if (instruction.LoadsField(mouse))
                {
                    ++hoverChecks;
                    instruction.opcode = OpCodes.Ldarg_1;
                    instruction.operand = null;
                    yield return instruction;
                    yield return new CodeInstruction(OpCodes.Call, blocks);
                    continue;
                }
                yield return instruction;
                if (!(instruction.operand is MethodInfo method) || !instruction.Calls(method)) continue;
                if (method.DeclaringType == typeof(SoundEngine) && method.Name == "PlaySound") ++sounds;
                else if (method.DeclaringType == typeof(Player) && method.Name == "PlayGuitarChord") ++chords;
                else if (method.DeclaringType == typeof(Player) && method.Name == "PlayDrums") ++drums;
                else continue;
                yield return new CodeInstruction(OpCodes.Ldarg_0);
                yield return new CodeInstruction(OpCodes.Ldarg_1);
                yield return new CodeInstruction(OpCodes.Call, observer);
            }
            if (sounds != 2 || chords != 2 || drums != 1 || hoverChecks != 1)
                throw new InvalidOperationException("Instrument sound outlets changed.");
        }

        private static bool HoverBlocksSound(Player player, Item item) =>
            player.mouseInterface && Playback?.Active?.AllowsBackgroundSound(player, item) != true;

        private static bool Listening => Available && guide.GuideEnabled;

        private static void Played(Player player, Item item)
        {
            try
            {
                bool show = Listening;
                var use = Playback?.Active;
                if ((show || use != null) && ReferenceEquals(tools.Player, player) && ReferenceEquals(player.HeldItem, item) &&
                    InstrumentFrame.TryRead(player, out var frame))
                {
                    if (show) guide.Strikes.Record(frame);
                    use?.Played(frame);
                }
            }
            catch (Exception error) { guide?.Strikes.Fail(error); }
        }

        internal static void Born(Player player, Projectile projectile, IEntitySource source)
        {
            try
            {
                bool show = Listening;
                var use = Playback?.Active;
                if ((show || use != null) && ReferenceEquals(tools.Player, player) && source is EntitySource_ItemUse_WithAmmo shot &&
                    ReferenceEquals(shot.Entity, player) && ReferenceEquals(shot.Item, player.HeldItem) &&
                    shot.Item.type == 494 && InstrumentFrame.TryRead(player, out var frame))
                {
                    if (show) guide.Strikes.Born(frame, projectile);
                    use?.Born(frame, projectile);
                }
            }
            catch (Exception error) { guide?.Strikes.Fail(error); }
        }

        internal static void AfterAI(Projectile projectile, Exception error)
        {
            try
            {
                if (Listening) guide.Strikes.AfterAI(projectile, tools.Player, error);
                Playback?.PendingNote?.AfterAI(projectile, tools.Player, error);
            }
            catch (Exception failure) { guide?.Strikes.Fail(failure); }
        }
    }
}
