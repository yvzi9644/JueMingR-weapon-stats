using System;
using System.Collections;
using System.Linq;
using HarmonyLib;
using JueMingR.Features.Combat;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.GameInput;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeCombatHotbarChecks
    {
        internal static void Run(object context)
        {
            var p = Main.LocalPlayer;
            int x = Main.spawnTileX, y = Main.spawnTileY;
            var difficulty = p.difficulty;
            var cosmetic = new Harmony("JueMingR.Tests.HotbarRipple");
            cosmetic.Patch(typeof(Projectile).GetMethod("AI"),
                transpiler: new HarmonyMethod(AccessTools.Method(typeof(NativeCombatBeamChecks), "RippleOutlet")));
            try
            {
                // Reporting enables selection tracking but has no authority to steer a weapon.
                NativeCombatCadenceChecks.Save(Get(context, "Combat"), new CombatOptions(1 << 6));
                Main.spawnTileX = 44;
                Main.spawnTileY = 43;
                p.difficulty = 0;
                Check(context, ItemID.Phantasm, ProjectileID.Phantasm);
                Check(context, ItemID.LastPrism, ProjectileID.LastPrism);
            }
            finally
            {
                cosmetic.UnpatchAll(cosmetic.Id);
                p.difficulty = difficulty;
                Main.spawnTileX = x;
                Main.spawnTileY = y;
            }
        }

        private static void Check(object context, int weapon, int projectile)
        {
            var host = Get(context, "CombatObservation");
            var shots = (IDictionary)Get(Get(Get(Get(context, "Combat"), "Attack"), "Control"), "shots");
            var p = NativeToolExecutionChecks.Reset(context, Get(context, "Tools"), Get(context, "Input"), weapon, 0, 0);
            p.inventory[1].SetDefaults(ItemID.Minishark);
            p.inventory[54].SetDefaults(ItemID.MusketBall);
            p.inventory[55].SetDefaults(ItemID.WoodenArrow);
            p.inventory[54].stack = p.inventory[55].stack = 999;
            p.statMana = p.statManaMax = p.statManaMax2 = 200;
            p.position = new Vector2(700, 688 - p.height);
            Main.screenPosition = new Vector2(320, 370);
            Main.GameViewMatrix.Zoom = Vector2.One;
            var mouse = new Vector2(556, 465);
            NativeCombatObservationChecks.Save(host, new ObservationOptions(false, false, false, false, false, 25, false, true));

            // Cadence.Step receives mapped keys. Vanilla maps the preceding keyboard
            // sample alongside the current mouse, so D1 leads the click by one sample.
            void Step(bool left, params Keys[] keys) => NativeCombatCadenceChecks.Step(context, left, false, 0, keys, mouse);
            Step(false, Keys.D2);
            Require(p.selectedItem == 1, "second hotbar weapon before death");
            NativeBlueprintBuildChecks.LifecycleNativeDeath(p, () => Step(false));
            Require(!p.dead && p.statLife > 0 && p.selectedItem == 1, "native revive retains the previous hotbar slot");
            var target = Main.npc[2];
            target.SetDefaults(NPCID.Zombie);
            target.active = true;
            target.whoAmI = 2;
            target.Center = new Vector2(854, 663);
            target.velocity = target.netOffset = Vector2.Zero;
            target.life = target.lifeMax = 100000;
            target.knockBackResist = 0;
            for (int i = 0; i < 11; i++) Step(false);
            Step(true, Keys.D1);
            var held = p.inventory[0];
            var parent = Main.projectile.FirstOrDefault(q => q.active && q.owner == p.whoAmI && q.type == projectile);
            Require(parent != null && p.selectedItem == 0 && held.type == weapon, "hotbar and attack start a native controller");
            int key = (int)parent.key;
            Require(shots.Contains(key), "hotbar selection and attack register the new native controller");
            var source = Get(shots[key], "Source");
            for (int i = 1; i < 5; i++)
            {
                Step(true, Keys.D1);
                Require(PlayerInput.Triggers.Current.Hotbar1 && ReferenceEquals(p.HeldItem, held),
                    "held digit keeps selecting the equipped weapon");
            }
            for (int i = 5; i < 80; i++) Step(true);
            float dot = Vector2.Dot(parent.velocity.SafeNormalize(Vector2.Zero), (target.Center - p.MountedCenter).SafeNormalize(Vector2.Zero));
            Console.WriteLine("HOTBAR weapon=" + weapon + " key=" + key + " targetDot=" + dot + " registered=" + shots.Contains(key));
            Require(parent.active && (int)parent.key == key && dot > .95f, "the original held projectile stays aimed away from the mouse");
            Require(shots.Contains(key) && ReferenceEquals(source, Get(shots[key], "Source")),
                "repeated selection does not rebuild the same live source");
            Step(false, Keys.D2);
            for (int i = 0; i < 60 && (p.selectedItem != 1 || parent.active); i++) Step(false);
            Require(p.selectedItem == 1 && !shots.Contains(key), "release and a real weapon change retire the controller");
        }
    }
}
