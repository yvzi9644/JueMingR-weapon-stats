using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using JueMingR.Platform.Companions;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeCompanionFlailAimChecks
    {
        private static Player observed;
        private static int spinSolves, flightSolves;

        private static void ObserveAim(Player player, Projectile controlled)
        {
            if (!ReferenceEquals(player, observed) || controlled == null || controlled.aiStyle != 15) return;
            if (controlled.ai[0] == 0) spinSolves++;
            else flightSolves++;
        }

        internal static void Run(object host, Player body)
        {
            NativeCompanionCoreLifecycleChecks.PrepareHuman();
            var actor = Call(host, "Owned", body);
            var profile = (CompanionProfile)Get(actor, "Profile");
            var prior = profile.Behavior.Clone();
            var inventory = (Item[])body.inventory.Clone();
            var oldNpcs = Main.npc;
            var oldProjectiles = Main.projectile;
            var human = Main.LocalPlayer;
            var humanPosition = human.position;
            var bodyPosition = body.position;
            var bodyVelocity = body.velocity;
            var selected = body.selectedItem;
            var aim = host.GetType().Assembly.GetType("JueMingR.TerrariaHost.Combat.HostAttackAim", true);
            var audit = new Harmony("JueMingR.Tests.CompanionFlailAim");
            audit.Patch(AccessTools.Method(aim, "ActorPoint"), prefix:
                new HarmonyMethod(typeof(NativeCompanionFlailAimChecks), nameof(ObserveAim)));
            try
            {
                observed = body;
                spinSolves = flightSolves = 0;
                Main.npc = oldNpcs.Select((_, slot) => new NPC { whoAmI = slot }).ToArray();
                Main.projectile = oldProjectiles.Select((_, slot) => new Projectile { whoAmI = slot }).ToArray();
                human.position = new Vector2(44 * 16, 960 - human.height);
                body.position = new Vector2(56 * 16, 960 - body.height);
                body.velocity = Vector2.Zero;
                for (int i = 0; i < CompanionBehavior.MainInventorySlots; i++) body.inventory[i] = new Item();
                var flail = body.inventory[5] = new Item(ItemID.FlaironFlail);
                body.selectedItemState.Select(5);
                body.selectedItemState.Update();
                var behavior = new CompanionBehavior
                {
                    Follow = false, AttackEnabled = true,
                    MainWeapons = new[] { new CompanionWeaponPreference(flail.type, 0, 5) }
                };
                Require((bool)Call(host, "SetBehavior", profile.Id, behavior), "set native Flairon attack");
                var receiver = Main.npc[7];
                NativeCompanionNavigationChecks.InitializeTarget(receiver, 7, body.Center + new Vector2(105, 0));
                receiver.damage = receiver.defense = 0;
                var second = Main.npc[8];
                var launches = new HashSet<int>();
                int flightTicks = 0;
                for (int frame = 0; frame < 220 && (launches.Count < 2 || second.life == second.lifeMax); frame++)
                {
                    NativeQuickItemChecks.BeginWorldStep();
                    human.Update(human.whoAmI);
                    Call(host, "Update", (ulong)Main.GameUpdateCount);
                    body.Update(body.whoAmI);
                    foreach (var projectile in Main.projectile)
                    {
                        if (!projectile.active || projectile.owner != body.whoAmI || projectile.type != flail.shoot ||
                            projectile.ai[0] == 0) continue;
                        flightTicks++;
                        launches.Add((int)projectile.key);
                    }
                    if (receiver.active) receiver.UpdateNPC(receiver.whoAmI);
                    if (second.active) second.UpdateNPC(second.whoAmI);
                    NativeCompanionNavigationChecks.UpdateOwnedShots(body);
                    // After the first throw has actually finished, expose a
                    // different receiver outside the spin ellipse. Standing
                    // near the first enemy can legitimately keep spinning.
                    if (receiver.active && launches.Count == 1 && receiver.life < receiver.lifeMax &&
                        !Main.projectile.Any(p => p.active && p.owner == body.whoAmI && p.type == flail.shoot))
                    {
                        receiver.active = false;
                        NativeCompanionNavigationChecks.InitializeTarget(second, 8, body.Center - new Vector2(125, 0));
                        second.damage = second.defense = 0;
                    }
                }
                Console.WriteLine($"COMPANION FLAIR aim spin={spinSolves} flight={flightSolves}/{flightTicks} " +
                    $"release={launches.Count} nativeDamage={receiver.lifeMax - receiver.life}/{second.lifeMax - second.life}");
                Require(!(bool)Get(actor, "Faulted") && spinSolves > 0 && flightTicks > 5 && launches.Count >= 2 &&
                    receiver.life < receiver.lifeMax && second.life < second.lifeMax,
                    "native Flairon spins, finishes the first throw, and releases and hits a different receiver");
                Require(flightSolves == 0, "already released native flail tails spend no optional cursor solve");
            }
            finally
            {
                observed = null;
                foreach (var projectile in Main.projectile)
                    if (projectile.active && projectile.owner == body.whoAmI) projectile.Kill();
                Main.npc = oldNpcs;
                Main.projectile = oldProjectiles;
                Array.Copy(inventory, body.inventory, inventory.Length);
                body.selectedItemState.Select(selected);
                body.selectedItemState.Update();
                body.position = bodyPosition;
                body.velocity = bodyVelocity;
                human.position = humanPosition;
                Call(host, "SetBehavior", profile.Id, prior);
                audit.UnpatchAll(audit.Id);
            }
        }
    }
}
