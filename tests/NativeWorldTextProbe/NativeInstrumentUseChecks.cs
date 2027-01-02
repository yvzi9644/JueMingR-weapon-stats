using System;
using System.Linq;
using System.Text;
using HarmonyLib;
using JueMingR.Features.Combat;
using JueMingR.Features.Instruments;
using Microsoft.Xna.Framework;
using Terraria;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    // Isolated, muted native consumers only. Synthetic single attacks,
    // explicit holds and repeated pulses, with no recorded material.
    internal static class NativeInstrumentUseChecks
    {
        private static int starts;
        private static object attemptedUse;
        private static InstrumentSong Score(string text) =>
            InstrumentSong.Parse(Encoding.UTF8.GetBytes("曲名=测试\n" + text));

        internal static void Run(object context)
        {
            var fixture = Score("速度=120\n拍号=1/4\n类型=旋律\n1' |\n类型=和弦\nC |\n" +
                "类型=指法\n乐器=吉他斧\n7 |\n类型=指法\n乐器=鼓槌\n5 |");
            var player = Get(Get(context, "InstrumentLibrary"), "Player");
            var audit = new Harmony("JueMingR.Tests.InstrumentUse");
            var tools = Get(context, "Tools");
            var input = Get(context, "Input");
            try
            {
                foreach (string name in new[] { "HandleSpecialEvent", "HandleMining", "HandleRunning" })
                    audit.Patch(AccessTools.Method(typeof(Terraria.GameContent.Achievements.AchievementsHelper), name),
                        prefix: new HarmonyMethod(typeof(NativeInstrumentUseChecks), nameof(SkipAchievement)));
                audit.Patch(AccessTools.Method(typeof(Player), "ItemCheck_StartActualUse"),
                    postfix: new HarmonyMethod(typeof(NativeInstrumentUseChecks), nameof(Started)));
                audit.Patch(AccessTools.Method(typeof(Player), "ItemCheck_TryStartUse"),
                    postfix: new HarmonyMethod(typeof(NativeInstrumentUseChecks), nameof(VerifyUse)));
                performer = player;
                Call(Get(context, "Afk"), "SetModeEnabled", false);
                Call(Get(context, "Guide"), "SetEnabled", false);
                Call(Get(context, "Shell"), "CloseAndSubmitPosition");
                foreach (int type in new[] { 508, 507, 4057, 4372, 4715, 494, 4673 })
                {
                    var p = NativeToolExecutionChecks.Reset(context, tools, input, type, 0, 0);
                    p.statMana = p.statManaMax = p.statManaMax2 = 200;
                    p.releaseUseItem = true; p.delayUseItem = p.mouseInterface = false;
                    Main.blockMouse = Main.playerInventory = false;
                    Step(context);
                    if (type == 4673) NativeToolsChecks.Tile((int)p.Center.X / 16, (int)p.Center.Y / 16, 486);
                    starts = 0;
                    Require((bool)Call(player, "Start", "fixture", "测试", fixture), "start isolated performance " + type);
                    Main.mouseLeftRelease = false;
                    Step(context);
                    Require(starts == 0 && (double)Get(player, "Progress") == 0, "unreleased start gesture cannot attack");
                    Main.mouseLeftRelease = true;
                    for (int i = 0; i < 4 && starts == 0; i++) Step(context);
                    Require(starts == 1 && (double)Get(player, "Progress") > 0 &&
                        Main.mouseX == NativeCombatCadenceChecks.ManualMouseX && Main.mouseY == NativeCombatCadenceChecks.ManualMouseY &&
                        !Main.mouseLeft && !(bool)Get(Get(Get(tools, "Items"), "Ownership"), "HasUse"),
                        "one confirmed physical instrument use and complete cursor return " + type + " " + GetOptional(player, "Reason") +
                        " starts=" + starts + " anim=" + p.itemAnimation + " time=" + p.itemTime + " delay=" + p.reuseDelay);
                    if (type == 4715 || type == 494)
                        Require(p.statMana < 200 && Main.projectile.Any(q => q.active && q.owner == p.whoAmI &&
                            (type == 4715 ? q.type == 856 : q.type >= 76 && q.type <= 78)), "native weapon cost and real projectile " + type);
                    Call(player, "Pause");
                    double at = (double)Get(player, "Progress");
                    for (int i = 0; i < 16; i++) Step(context);
                    Require((double)Get(player, "Progress") == at && starts == 1, "paused native animation settles without re-triggering");
                    Call(player, "BeginSeek"); Call(player, "Seek", .7d); Call(player, "EndSeek", false);
                    Require((double)Get(player, "Progress") == at && !(bool)Get(player, "Playing"), "drag cancellation keeps paused position");
                    Call(player, "Resume");
                    for (int i = 0; i < 40 && (bool)Get(player, "Visible"); i++) Step(context);
                    Require(!(bool)Get(player, "Visible") && starts == 1, "natural finish hides bar and never repeats consumed boundary");
                }
                Continuous(context, tools, input, player);
                Handoff(context, tools, input, player);
                ShortLoop(context, tools, input, player);
                Background(context, tools, input, player, fixture);
                var local = NativeToolExecutionChecks.Reset(context, tools, input, 494, 0, 0);
                local.statMana = 0; local.manaFlower = true;
                local.inventory[12].SetDefaults(110);
                int potions = local.inventory[12].stack;
                Require((bool)Call(player, "Start", "fixture", "测试", fixture) && !(bool)Get(player, "CanPlay") &&
                    !(bool)Get(player, "Playing") && local.inventory[12].stack == potions && local.statMana == 0,
                    "eligibility never consumes a mana-flower potion");
                local.manaFlower = false;
                local.HeldItem.SetDefaults(4673);
                Call(player, "Poll");
                Require(!(bool)Get(player, "CanPlay") && (string)Get(player, "Reason") == "请站在鼓组上",
                    "drum eligibility follows the player centre");
                local.HeldItem.SetDefaults(508);
                Call(player, "Poll"); Call(player, "Resume"); Call(player, "BeginSeek"); Call(player, "Seek", .5d); Call(player, "EndSeek", true);
                local.HeldItem.SetDefaults(507); Call(player, "Poll");
                Require((bool)Get(player, "Playing") && (double)Get(player, "Progress") == .5d, "direct handoff preserves source time");
                Call(player, "Pause");
                local.HeldItem.SetDefaults(4673); Call(player, "Poll");
                Require(!(bool)Get(player, "Playing") && !(bool)Get(player, "CanPlay") &&
                    (string)Get(player, "Reason") == "请站在鼓组上", "manual pause explains the missing drum set");
                local.HeldItem.SetDefaults(494); Call(player, "Poll");
                Require(!(bool)Get(player, "Playing") && !(bool)Get(player, "CanPlay") &&
                    (string)Get(player, "Reason") == "魔力不足", "manual pause follows the current hand's mana requirement");
                local.statMana = 200; Call(player, "Poll");
                Require(!(bool)Get(player, "Playing") && (bool)Get(player, "CanPlay") &&
                    (string)Get(player, "Reason") == "已暂停" && (double)Get(player, "Progress") == .5d,
                    "restoring eligibility never resumes a manual pause");
                Call(player, "Resume");
                local.HeldItem.TurnToAir(); Call(player, "Poll");
                Require(!(bool)Get(player, "Playing") && !(bool)Get(player, "CanPlay"), "empty hand pauses the same song");
                const string unknown = "未能确认发声，演奏已暂停";
                Call(player, "Suspend", unknown);
                local.HeldItem.SetDefaults(4673); Call(player, "Poll");
                local.HeldItem.TurnToAir(); Call(player, "Poll");
                Require(!(bool)Get(player, "Playing") && (string)Get(player, "Reason") == unknown,
                    "eligibility changes cannot mask a failed confirmation");
                Call(player, "Stop");
                // A competing real mapped press now belongs to AFK. The
                // performance cannot count it or spend a second use token.
                var afk = Get(context, "Afk");
                local = NativeToolExecutionChecks.Reset(context, tools, input, 508, 0, 0);
                local.releaseUseItem = true;
                local.delayUseItem = local.mouseInterface = false;
                Step(context);
                Drill(player, fixture, local);
                Require((bool)Call(afk, "SetModeEnabled", true), "enable AFK competition fixture");
                try
                {
                    starts = 0;
                    NativeCombatCadenceChecks.Step(context, true, false, 0);
                    Require((bool)Get(afk, "Running") && starts == 1 && (bool)Call(player, "Start", "fixture", "测试", fixture) &&
                        !(bool)Get(player, "CanPlay") && !(bool)Get(player, "Playing"), "AFK keeps its existing use and playback waits");
                    Step(context);
                    Require((double)Get(player, "Progress") == 0 && starts == 1, "competing use cannot confirm a note");
                }
                finally { Call(afk, "SetModeEnabled", false); Call(player, "Stop"); }
                WithAim(context, player, fixture);
                NativeInstrumentAxeChecks.Run(context, fixture);
                NativeToolExecutionChecks.Reset(context, tools, input, 508, 0, 0);
                NativeInstrumentBarChecks.Run(context, fixture);
                ClientPulse(context, tools, input, player, fixture, audit);
            }
            finally
            {
                Call(player, "Stop");
                attemptedUse = null;
                performer = null;
                foreach (var method in audit.GetPatchedMethods().ToArray()) audit.Unpatch(method, HarmonyPatchType.All, audit.Id);
            }
            Console.WriteLine("PASS TXT instrument use: repeated ItemCheck/AI, loop, release, local effects, seek, handoff and safe refusal.");
        }

        private static void Continuous(object context, object tools, object input, object player)
        {
            // 15 updates per grid. A rest distinguishes following the score
            // from simply starting another use as soon as the hand is ready.
            var song = Score("速度=240\n拍号=7/4\n类型=旋律\n1' 1' 1' 0 1' 1' 1' |\n" +
                "类型=和弦\nC C C 0 C C C |");
            int[] due = { 0, 15, 30, 60, 75, 90 };
            foreach (int type in new[] { 508, 4057, 494 })
            {
                var version = song.Find(type);
                Require(version.DurationUs == 1750000 && version.Events.Select(e => e.SourceUs)
                    .SequenceEqual(due.Select(step => step * 1000000L / 60)), "preserve spaced attacks and rest " + type);
                VerifyCadence(context, tools, input, player, song, type, due, 105);
            }

            // A 2.5-second hold and a half-second rest never authorize
            // a second press, even on the non-weapon instruments.
            var held = Score("速度=120\n拍号=6/8\n类型=旋律\n1' - - - - 0 |");
            foreach (int type in new[] { 508, 507, 494 })
            {
                var version = held.Find(type);
                Require(version.DurationUs == 3000000 && version.Events.Count == 1 && version.Events[0].Grid == 0,
                    "one onset for the entire held grid sequence " + type);
                VerifyCadence(context, tools, input, player, held, type, new[] { 0 }, 180);
            }
        }

        private static void Handoff(object context, object tools, object input, object player)
        {
            var song = Score("速度=240\n类型=旋律\n1' 1' 0 0 |\n类型=指法\n乐器=铃铛\n7 2 - 0 |\n" +
                "类型=和弦\nC Cm 0 0 |");
            var p = NativeToolExecutionChecks.Reset(context, tools, input, 508, 0, 0);
            p.inventory[1].SetDefaults(507);
            p.delayUseItem = p.mouseInterface = Main.blockMouse = Main.playerInventory = false;
            Main.mouseLeftRelease = true;
            Step(context);
            starts = 0;
            Require((bool)Call(player, "Start", "switch", "测试", song), "start a score with alternative parts");
            for (int i = 0; i < 15; i++) Step(context);
            Require(starts == 1 && (double)Get(player, "Progress") == .25, "one harp strike before the shared boundary");
            p.selectedItemState.Select(1); p.selectedItemState.Update();
            Call(player, "Poll");
            attemptedUse = null;
            Step(context);
            Require(starts == 2 && attemptedUse != null && (bool)Get(attemptedUse, "Confirmed") &&
                (int)Get(Get(attemptedUse, "Frame"), "ItemType") == 507, "the bell alone plays the due boundary");
            for (int i = 0; i < 44; i++) Step(context);
            Require(starts == 2 && !(bool)Get(player, "Visible"), "no re-strike during the new part's hold or rest");
            p.HeldItem.SetDefaults(4057);
            Require((bool)Call(player, "Start", "switch", "测试", song) && !(bool)Get(player, "CanPlay") &&
                (string)Get(player, "Reason") == "这件乐器无法演奏本曲", "an unplayable part is distinct from an absent one");
            p.HeldItem.SetDefaults(4673); Call(player, "Poll");
            Require(!(bool)Get(player, "CanPlay") && (string)Get(player, "Reason") == "本曲未提供这件乐器的乐谱",
                "an absent drum part cannot borrow another part");
            Call(player, "Stop");
        }

        private static void ShortLoop(object context, object tools, object input, object player)
        {
            // One four-update lap is shorter than the harp's own animation.
            // Do not synthesize a release, reset cooldowns, or skip laps.
            var song = Score("速度=900\n拍号=1/4\n类型=旋律\n1' |");
            var p = NativeToolExecutionChecks.Reset(context, tools, input, 508, 0, 0);
            p.delayUseItem = p.mouseInterface = Main.blockMouse = Main.playerInventory = false;
            Main.mouseLeftRelease = true;
            Step(context);
            starts = 0;
            Require((bool)Call(player, "Start", "loop", "测试", song) && !(bool)Get(player, "Looping"),
                "new playback starts with repeat off");
            Call(player, "ToggleLoop");
            for (int i = 0; i < 20 && starts < 2; i++)
            {
                bool ready = p.itemAnimation == 0 && p.itemTime == 0 && p.releaseUseItem;
                attemptedUse = null;
                Step(context);
                Require(!p.controlUseItem && !Main.mouseLeft && !(bool)Get(Get(Get(tools, "Items"), "Ownership"), "HasUse") &&
                    Main.mouseX == NativeCombatCadenceChecks.ManualMouseX && Main.mouseY == NativeCombatCadenceChecks.ManualMouseY,
                    "loop returns the original cursor, input and use token " + i);
                if (i == 0 || starts == 2)
                    Require(ready && (i == 0 || i >= 13) && attemptedUse != null && (bool)Get(attemptedUse, "Confirmed") &&
                        (double)Get(player, "Progress") == .25, "one confirmed strike per lap after natural release " + i);
                else
                    Require(starts == 1 && attemptedUse == null && (double)Get(player, "Progress") == (i < 3 ? (i + 1) * .25 : 0),
                        "hold the next lap at its first due note " + i);
            }
            Require(starts == 2 && (bool)Get(player, "Playing"), "a blocked loop resumes exactly once");
            Call(player, "ToggleLoop");
            for (int i = 0; i < 16; i++) Step(context);
            Require(starts == 2 && !(bool)Get(player, "Visible"), "turning repeat off finishes the current lap");
        }

        private static void Background(object context, object tools, object input, object player, InstrumentSong fixture)
        {
            // The guitar's sound outlet is after vanilla's mouseInterface
            // early return. A harp sounds before that gate and misses the bug.
            var p = NativeToolExecutionChecks.Reset(context, tools, input, 4057, 0, 0);
            p.delayUseItem = p.mouseInterface = Main.blockMouse = Main.playerInventory = false;
            Main.mouseLeftRelease = true;
            Step(context);
            starts = 0;
            Require((bool)Call(player, "Start", "loop", "测试", fixture), "prepare a 30-step loop");
            Call(player, "ToggleLoop");
            NativeAfkModeChecks.Unfocused(input, () =>
            {
                FocusHelper.UpdateFocus(out bool pause);
                Require(pause, "focus loss cannot release a pending start gesture");
            });
            Step(context);
            Require(starts == 0, "the first focused neutral sample only rearms input");
            Step(context);
            Require(starts == 1, "the first strike belongs to a focused world step");
            NativeAfkModeChecks.Unfocused(input, () =>
            {
                // Draw stops refreshing mouseInterface. Never clear it or reset
                // the native hand between the foreground and subsequent laps.
                p.mouseInterface = true;
                Main.gamePaused = true;
                FocusHelper.UpdateFocus(out bool pause);
                Require(!pause && Main.gamePaused, "remove only the focus reason, even after an earlier focus pause");
                Main.gamePaused = false;
                for (int i = 1; i < 90; i++)
                {
                    FocusHelper.UpdateFocus(out pause);
                    Require(!pause && !FocusHelper.IsSelectedApplication && !Main.SettingPlayWhenUnfocused,
                        "keep native focus and setting during playback " + i);
                    attemptedUse = null;
                    Step(context);
                    Require(p.mouseInterface, "background guitar returns the stale Draw hover " + i);
                    Require(!(bool)Get(input, "IsFocused") && !(bool)Get(input, "CanStartActions") &&
                        (double)Get(player, "Progress") == (i + 1) % 30 / 30d && starts == 1 + i / 30 &&
                        (i % 30 == 0 ? attemptedUse != null && (bool)Get(attemptedUse, "Confirmed") : attemptedUse == null) &&
                        !p.controlUseItem && !Main.mouseLeft && !(bool)Get(Get(Get(tools, "Items"), "Ownership"), "HasUse"),
                        "background guitar step " + i + " starts=" + starts + " " + GetOptional(player, "Reason"));
                }
            });
            // A note is due. Neither the held refocus sample nor its neutral
            // release owns it. Only the next real step can resume the clock.
            NativeCombatCadenceChecks.Step(context, true, false, 0);
            Step(context);
            Require(starts == 3 && (double)Get(player, "Progress") == 0, "refocus waits for trusted neutral");
            Step(context);
            Require(starts == 4 && (double)Get(player, "Progress") == 1 / 30d, "resume one step without catch-up");
            NativeAfkModeChecks.Unfocused(input, () =>
            {
                Call(player, "Pause");
                FocusHelper.UpdateFocus(out bool pause);
                Require(pause, "manual pause restores native focus pause");
                Call(player, "Stop");
                FocusHelper.UpdateFocus(out pause);
                Require(pause, "stopped playback leaves no background demand");
            });
        }

        private static void VerifyCadence(object context, object tools, object input, object player,
            InstrumentSong song, int type, int[] due, int durationSteps)
        {
            var ownership = Get(Get(tools, "Items"), "Ownership");
            var p = NativeToolExecutionChecks.Reset(context, tools, input, type, 0, 0);
            p.statMana = p.statManaMax = p.statManaMax2 = 200;
            p.delayUseItem = p.mouseInterface = Main.blockMouse = Main.playerInventory = false;
            Main.mouseLeftRelease = true;
            Step(context);
            starts = 0;
            Require((bool)Call(player, "Start", "pulses", "测试", song), "start one continuous performance " + type);
            // Only the first setup step supplies a released mouse. From
            // here the same player must recover naturally between uses.
            for (int step = 0; step < durationSteps; step++)
            {
                bool hit = Array.IndexOf(due, step) >= 0;
                string at = type + " step " + step;
                if (hit) Require(p.itemAnimation == 0 && p.itemTime == 0 && p.releaseUseItem,
                    "ready before the next strike " + at);
                attemptedUse = null;
                Step(context);
                Require(starts == due.Count(t => t <= step) && (attemptedUse != null) == hit,
                    "exact native starts " + at + " " + GetOptional(player, "Reason"));
                // The specific TryStartUse receipt is confirmed only at
                // the local sound outlet, or on the harp note's first AI.
                if (hit) Require((bool)Get(attemptedUse, "Confirmed") && p.itemAnimation > 0 &&
                    (type == 4057 || p.itemTime > 0) && !p.releaseUseItem, "confirmed native attack " + at);
                else Require(p.releaseUseItem, "natural release " + at);
                Require(!p.controlUseItem && !Main.mouseLeft && !(bool)Get(ownership, "HasUse") &&
                    Main.mouseX == NativeCombatCadenceChecks.ManualMouseX && Main.mouseY == NativeCombatCadenceChecks.ManualMouseY,
                    "restore cursor, input and ownership " + at);
                if (step + 1 < durationSteps) Require((bool)Get(player, "Playing") &&
                    Math.Abs((double)Get(player, "Progress") - (step + 1d) / durationSteps) < 1e-8, "continuous clock " + at);
            }
            Require(!(bool)Get(player, "Visible") && starts == due.Length, "finish once after the last rest " + type);
        }

        private static void WithAim(object context, object player, InstrumentSong fixture)
        {
            var observation = Get(context, "CombatObservation");
            var combat = Get(context, "Combat");
            var p = NativeToolExecutionChecks.Reset(context, Get(context, "Tools"), Get(context, "Input"), 494, 0, 0);
            var target = Main.npc[2];
            target.SetDefaults(3);
            target.whoAmI = 2;
            target.active = true;
            target.Center = p.Center + new Vector2(160, -100);
            target.velocity = target.netOffset = Vector2.Zero;
            target.aiStyle = -1;
            target.noGravity = true;
            target.life = target.lifeMax = 100000;
            target.knockBackResist = 0;
            var mouse = p.Center + new Vector2(-180, 0);
            try
            {
                NativeCombatCadenceChecks.Save(combat, new CombatOptions(1));
                NativeCombatObservationChecks.Save(observation, new ObservationOptions(false, false, false, false, false, 25, false, true));
                p.statMana = p.statManaMax = p.statManaMax2 = 200;
                p.releaseUseItem = Main.mouseLeftRelease = true;
                p.delayUseItem = p.mouseInterface = false;
                for (int i = 0; i < 12; i++) NativeCombatSelectionPreviewChecks.Step(context, mouse, false);
                starts = 0;
                Require((bool)Get(Get(observation, "Selection"), "HasTarget") &&
                    (bool)Call(player, "Start", "fixture", "测试", fixture), "active aim has a competing target");
                for (int i = 0; i < 4; i++) NativeCombatSelectionPreviewChecks.Step(context, mouse, false);
                Require(starts == 1 && (double)Get(player, "Progress") > 0 && !Main.mouseLeft && !p.controlUseItem,
                    "active aim cannot redirect the confirmed magic note or repeat the use");
            }
            finally
            {
                Call(player, "Stop");
                target.active = false;
                NativeCombatObservationChecks.Save(observation, new ObservationOptions());
                NativeCombatCadenceChecks.Save(combat, new CombatOptions());
            }
        }

        private static string pulse;
        private static void Drill(object player, InstrumentSong fixture, Player local)
        {
            int old = local.mount.Type;
            bool prior = local.mount.Active;
            try
            {
                Require((bool)Call(player, "Start", "fixture", "测试", fixture) && (bool)Get(player, "Playing"),
                    "ordinary hand ready before mounting");
                // Reproduce the pre-ItemCheck state after ResetEffects and
                // before HandleMount can turn a mouse pulse into a drill.
                Set(local.mount, "_active", true);
                Set(local.mount, "_type", Terraria.ID.MountID.Drill);
                Require(!local.noItems && !(bool)Call(player, "WantsSync", local) &&
                    Call(player, "Begin", local, true) == null && !(bool)Get(player, "Playing") &&
                    !(bool)Get(player, "CanPlay") && !local.controlUseItem && !Main.mouseLeft,
                    "mounting a drill during playback stops before the native pulse");
                Require((bool)Call(player, "Start", "fixture", "测试", fixture) && !(bool)Get(player, "Playing") &&
                    !(bool)Get(player, "CanPlay"), "cannot start a performance on the drill");
            }
            finally
            {
                Set(local.mount, "_type", old);
                Set(local.mount, "_active", prior);
                Call(player, "Stop");
            }
        }
        private static void Record(int __0)
        {
            if (Main.netMode != 1 || (__0 != 13 && __0 != 58)) return;
            var bytes = NetMessage.buffer[256].writeBuffer;
            Require(bytes[2] == __0 && bytes[3] == Main.myPlayer, "serialized local input or instrument");
            pulse += __0 == 58 ? "N" : (bytes[4] & 32) != 0 ? "+" : "-";
        }

        private static void ClientPulse(object context, object tools, object input, object player, InstrumentSong fixture, Harmony audit)
        {
            // NativeQuickItemChecks blocks the final socket only. Observe the
            // original serializers, including the client's updated input copy.
            int mode = Main.netMode;
            var connection = Netplay.Connection;
            var sections = Main.sectionManager;
            var client = Main.clientPlayer;
            var buffer = NetMessage.buffer[256];
            var tail = AccessTools.Method(typeof(Main), "TrySyncingMyPlayer");
            var send = AccessTools.Method(typeof(NetMessage), "SendData");
            audit.Patch(send, postfix: new HarmonyMethod(typeof(NativeInstrumentUseChecks), nameof(Record)));
            try
            {
                Netplay.Connection = new RemoteServer { PendingTermination = true, State = 10 };
                NetMessage.buffer[256] = new MessageBuffer();
                Main.clientPlayer = new Player();
                Main.sectionManager = new WorldSections(1, 1);
                Main.sectionManager.SetAllSectionsLoaded();
                Main.netMode = 1;
                Call(context, "UpdateRuntime");
                var p = NativeToolExecutionChecks.Reset(context, tools, input, 508, 0, 0);
                p.releaseUseItem = Main.mouseLeftRelease = true;
                p.delayUseItem = p.mouseInterface = false;
                Step(context);
                tail.Invoke(null, null);
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    pulse = "";
                    int facing = p.direction;
                    Require((bool)Call(player, "Start", "fixture", "测试", fixture), "client starts confirmed note");
                    for (int i = 0; i < 16; i++)
                    {
                        Step(context);
                        tail.Invoke(null, null);
                    }
                    Require(pulse.Contains("+N-") && pulse.Count(c => c == 'N') == 1 && pulse.EndsWith("-") &&
                        !p.controlUseItem && !Main.clientPlayer.controlUseItem && (attempt == 0 || facing == p.direction),
                        "serialized press, note and release: " + pulse + " " + GetOptional(player, "Reason"));
                }
                // The last foreground strike has consumed 16 of 30 steps.
                // A second serialized pulse must come from a background lap.
                Call(player, "ToggleLoop");
                NativeAfkModeChecks.Unfocused(input, () =>
                {
                    pulse = "";
                    p.mouseInterface = true;
                    int before = starts;
                    for (int i = 16; i < 32; i++)
                    {
                        FocusHelper.UpdateFocus(out _);
                        Step(context);
                        tail.Invoke(null, null);
                    }
                    Require(!(bool)Get(input, "IsFocused") && starts == before + 1 && pulse.Contains("+N-") &&
                        pulse.Count(c => c == 'N') == 1 && !p.controlUseItem && !Main.clientPlayer.controlUseItem,
                        "background client sync follows the local strike: " + pulse);
                });
            }
            finally
            {
                audit.Unpatch(send, HarmonyPatchType.All, audit.Id);
                Call(player, "Stop");
                Main.netMode = mode;
                Netplay.Connection = connection;
                Main.sectionManager = sections;
                Main.clientPlayer = client;
                NetMessage.buffer[256] = buffer;
                Call(context, "UpdateRuntime");
            }
        }

        private static object performer;
        private static void VerifyUse(Player __instance, Item __0, bool __result)
        {
            attemptedUse = GetOptional(performer, "Active");
            if (attemptedUse == null) return;
            var guard = performer.GetType().Assembly.GetType("JueMingR.TerrariaHost.Items.ItemPendingGuards", true);
            var start = AccessTools.Method(guard, "StartUse");
            var drop = AccessTools.Method(guard, "Drop");
            Require(__result && !(bool)drop.Invoke(null, new object[] { __instance, __instance.selectedItem }) &&
                !(bool)start.Invoke(null, new object[] { new Player(), __0, true }) &&
                !(bool)start.Invoke(null, new object[] { __instance, __0, true }),
                "the one native use keeps its slot protected from movement, aliases and a second use");
        }
        private static bool SkipAchievement() { return false; }
        private static void Started(Player __instance) { if (ReferenceEquals(__instance, Main.LocalPlayer)) ++starts; }
        private static void Step(object context) { NativeCombatCadenceChecks.Step(context, false, false, 0); }
    }
}
