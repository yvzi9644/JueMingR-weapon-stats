using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Threading;
using HarmonyLib;
using JueMingR.Platform.Companions;
using Terraria;
using Terraria.ID;
using Terraria.IO;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeCompanionSharedRosterChecks
    {
        private static Guid heldProfile;
        private static ManualResetEventSlim saveEntered, allowSave;

        internal static void Run(object context)
        {
            NativeCombatAimChecks.Initialize();
            new Harmony("JueMingR.Tests.QuickItemOutlets").Unpatch(AccessTools.Method(typeof(Player), "Spawn"),
                HarmonyPatchType.Prefix, "JueMingR.Tests.QuickItemOutlets");
            Main.spawnTileX = 60; Main.spawnTileY = 58;
            Main.leftWorld = Main.topWorld = 0; Main.rightWorld = Main.maxTilesX * 16; Main.bottomWorld = Main.maxTilesY * 16;
            for (int x = 2; x < 118; x++) { Main.tile[x, 60].active(true); Main.tile[x, 60].type = TileID.Stone; }
            NativeCompanionCoreLifecycleChecks.PrepareHuman();
            var host = Get(context, "Companions");
            var profiles = Get(host, "profiles");
            var humanA = Main.ActivePlayerFileData;
            var humanB = new PlayerFileData(Path.Combine(Terraria.Program.SavePath, "other-local-character.plr"), true)
            { Player = new Player { whoAmI = Main.myPlayer, active = true, name = "另一真人" } };
            void Update() { NativeQuickItemChecks.BeginWorldStep(); Call(context, "UpdateRuntime"); }
            void Saved(Guid profileId) => NativeQuickItemChecks.Until(() => { Update(); return (bool)Call(profiles, "IsSaved", profileId); });
            CompanionProfile[] Roster() => ((IEnumerable)Get(host, "Profiles")).Cast<CompanionProfile>().ToArray();

            NativeQuickItemChecks.Until(() => { Call(context, "UpdateRuntime"); return (bool)Get(profiles, "Ready"); });
            Require((bool)Call(host, "Create", "共享交割"), "first eligible human can create a shared companion");
            var id = (Guid)Get(host, "LastCreatedId");
            Saved(id);
            var profile = Roster().Single(value => value.Id == id);
            Require((bool)Call(host, "Join", id), "first human joins the saved profile");
            var body = (Player)Call(host, "GetBody", id);
            body.inventory[12].SetDefaults(ItemID.Wood); body.inventory[12].stack = 27;
            long session = (long)Get(host, "CreationSessionToken"), activation = (long)Call(host, "ActivationGeneration", id);
            var gesture = host.GetType().Assembly.GetType("JueMingR.TerrariaHost.Companions.CompanionItemGesture", true);
            Require((bool)Call(host, "ItemGesture", id, false, CompanionInventoryArea.Inventory, 12, Enum.Parse(gesture, "Left")) &&
                (bool)Get(host, "HasItemGesture") && body.inventory[12].stack == 27, "the current human holds a reversible item draft");

            var barrier = new Harmony("JueMingR.Tests.SharedRosterSaveBoundary");
            var archive = Get(Get(profiles, "manager"), "archive");
            using (saveEntered = new ManualResetEventSlim())
            using (allowSave = new ManualResetEventSlim())
            {
                heldProfile = id;
                barrier.Patch(AccessTools.Method(archive.GetType(), "SaveExisting"), prefix: new HarmonyMethod(
                    AccessTools.Method(typeof(NativeCompanionSharedRosterChecks), nameof(BeforeSave))));
                try
                {
                    humanB.SetAsActive();
                    Require(Roster().Length == 0 && !(bool)Get(host, "HasItemGesture"),
                        "a genuine file replacement revokes the old command/draft before the next update");
                    Update();
                    Require(saveEntered.Wait(5000) && !body.active, "the original body detached and its exact save is in flight");
                    var shared = Roster().Single();
                    Require(shared.OwnerId == profile.OwnerId && shared.Id == id && !ReferenceEquals(humanA.Player, humanB.Player) &&
                        (long)Get(host, "CreationSessionToken") != session &&
                        !(bool)Call(host, "WeaponSelectionCurrent", id, session, activation, profile.DataEpoch, body) &&
                        !(bool)Call(host, "Join", id) && !(bool)Call(host, "DeleteCompanion", profile.OwnerId, id, session),
                        "the second eligible human sees the same physical profile, without old permission or a second live body");
                    allowSave.Set();
                    NativeQuickItemChecks.Until(() => { Update(); return !((IDictionary)Get(host, "actors")).Contains(id); });
                    Require((bool)Call(host, "Join", id), "the second human can join after the original save is confirmed");
                    var received = (Player)Call(host, "GetBody", id);
                    Require(!ReferenceEquals(received, body) && received.inventory[12].type == ItemID.Wood && received.inventory[12].stack == 27,
                        "one latest native inventory survives the change of human and the abandoned transfer draft");
                    Require((bool)Call(host, "Recall", id), "second human can recall the shared companion");
                    NativeQuickItemChecks.Until(() => { Update(); return !((IDictionary)Get(host, "actors")).Contains(id); });

                    var serverFile = new PlayerFileData(Path.Combine(Terraria.Program.SavePath, "server-role.plr"), false) { Player = humanB.Player };
                    serverFile.MarkAsServerSide(); serverFile.SetAsActive(); Update();
                    Require(Roster().Length == 0 && !(bool)Call(host, "Join", id) && !(bool)Get(host, "CanCreate"),
                        "a server-controlled role gains no management from the shared roster");
                    humanA.SetAsActive(); Update();
                    var restored = Roster().Single();
                    Require(restored.Id == id && restored.OwnerId == profile.OwnerId && ((Player)Call(host, "GetBody", id)).inventory[12].stack == 27,
                        "returning to a legal human reads the same updated roster entry");
                }
                finally
                {
                    allowSave.Set();
                    barrier.UnpatchAll(barrier.Id);
                    heldProfile = Guid.Empty;
                    humanA.SetAsActive(); Update();
                }
            }
            Console.WriteLine("PASS shared roster: original file and cloud-role handoff, pending save and old draft, unchanged profile ID and native items, server-role refusal.");
        }

        private static void BeforeSave(CompanionProfile profile)
        {
            if (profile.Id != heldProfile) return;
            saveEntered.Set();
            if (!allowSave.Wait(5000)) throw new TimeoutException("Isolated roster save barrier was not released.");
        }
    }
}
