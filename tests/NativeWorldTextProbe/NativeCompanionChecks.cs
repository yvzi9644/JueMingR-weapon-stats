using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using HarmonyLib;
using JueMingR.Platform.Companions;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeCompanionChecks
    {
        private static Player basicAttackBody;
        private static bool BasicOnly(Player player) => !ReferenceEquals(player, basicAttackBody);

        internal static void RunObservationCombat(object context)
        {
            NativeCombatAimChecks.Initialize();
            Main.spawnTileX = 60; Main.spawnTileY = 58;
            Main.leftWorld = Main.topWorld = 0; Main.rightWorld = Main.maxTilesX * 16; Main.bottomWorld = Main.maxTilesY * 16;
            for (int x = 2; x < 118; x++) { Main.tile[x, 60].active(true); Main.tile[x, 60].type = TileID.Stone; }
            new Harmony("JueMingR.Tests.QuickItemOutlets").Unpatch(AccessTools.Method(typeof(Player), "Spawn"), HarmonyPatchType.Prefix, "JueMingR.Tests.QuickItemOutlets");
            var host = Get(context, "Companions");
            var profiles = Get(host, "profiles");
            NativeQuickItemChecks.Until(() => { Call(context, "UpdateRuntime"); Call(host, "Update", 0UL); return (bool)Get(profiles, "Ready"); });
            Require((bool)Call(host, "Create", "战斗观察甲"), "create first native observation consumer: " + Get(host, "Feedback"));
            Require((bool)Call(host, "Create", "战斗观察乙"), "create second native observation consumer: " + Get(host, "Feedback"));
            NativeQuickItemChecks.Until(() =>
            {
                Call(host, "Update", 0UL);
                var known = ((IEnumerable)Get(host, "Profiles")).Cast<CompanionProfile>().ToArray();
                return known.Length == 2 && known.All(p => (bool)Call(profiles, "IsSaved", p.Id));
            });
            var list = ((IEnumerable)Get(host, "Profiles")).Cast<CompanionProfile>().ToArray();
            Require((bool)Call(host, "Join", list[0].Id), "join first native observation consumer");
            var isolation = new Harmony("JueMingR.Tests.CompanionObservationCombatOutlets");
            // These are the established headless NativeBody cosmetic
            // outlets. The real human and both AI Player.Update loops run.
            foreach (string name in new[] { "HandleSpecialEvent", "HandleMining", "HandleRunning" })
                isolation.Patch(AccessTools.Method(typeof(Terraria.GameContent.Achievements.AchievementsHelper), name),
                    prefix: new HarmonyMethod(typeof(NativeCompanionChecks), nameof(SkipCosmetic)));
            try
            {
                var body = (Player)Call(host, "GetBody", list[0].Id);
                NativeCompanionFlailAimChecks.Run(host, body);
                NativeCombatReachability(host, body);
                NativeBasicCombat(host, body, isolation);
                NativeCombatAttachedShotChecks.CompanionOrdinary(context, host, body, list[1].Id);
                NativeCompanionCoreNetworkChecks.RunObservationCombat(host, body, list[1].Id);
            }
            finally
            {
                isolation.UnpatchAll(isolation.Id);
                Call(host, "OnSessionEnded");
            }
        }

        private static void NativeCombatReachability(object host, Player body)
        {
            NativeCompanionCoreLifecycleChecks.PrepareHuman();
            var actor = Call(host, "Owned", body);
            var profile = (CompanionProfile)Get(actor, "Profile");
            var behavior = profile.Behavior.Clone();
            behavior.Follow = false;
            behavior.MainWeapons = new[] { new CompanionWeaponPreference(ItemID.Flamethrower, 0, 0) };
            var items = (Item[])body.inventory.Clone();
            var oldNpcs = Main.npc;
            var oldShots = Main.projectile;
            var oldSelection = body.selectedItemState;
            var oldPosition = body.position;
            var oldVelocity = body.velocity;
            var oldOwner = Main.LocalPlayer.position;
            var oldOwnerVelocity = Main.LocalPlayer.velocity;
            var oldOwnerLeft = Main.LocalPlayer.controlLeft;
            int oldOwnerLife = Main.LocalPlayer.statLife;
            bool oldOwnerCreative = Main.LocalPlayer.creativeGodMode;
            try
            {
                Main.npc = oldNpcs.Select((n, slot) => new NPC { whoAmI = slot }).ToArray();
                Main.projectile = oldShots.Select((p, slot) => new Projectile { whoAmI = slot }).ToArray();
                body.position = Main.LocalPlayer.position = new Vector2(740, 960 - body.height);
                body.velocity = Vector2.Zero;
                Main.LocalPlayer.statLife = Main.LocalPlayer.statLifeMax2;
                Main.LocalPlayer.creativeGodMode = true;
                body.inventory[0] = new Item(ItemID.Flamethrower);
                body.inventory[1] = new Item(ItemID.VenusMagnum);
                body.inventory[54] = new Item(ItemID.Gel) { stack = 100 };
                body.inventory[55] = new Item(ItemID.MusketBall) { stack = 100 };
                body.selectedItemState.Select(0);
                Require((bool)Call(host, "SetBehavior", profile.Id, behavior), "commit main flame through the actual profile store");
                var target = PutCombatTarget(0, NPCID.Zombie, body.position + new Vector2(850, 0));
                target.damage = target.defense = 0;
                target.life = target.lifeMax = 10000;
                int generation = target.generation;
                var flames = new HashSet<int>();
                var bullets = new HashSet<int>();
                void Tick()
                {
                    NativeQuickItemChecks.BeginWorldStep();
                    Main.LocalPlayer.Update(Main.myPlayer);
                    Call(host, "Update", (ulong)Main.GameUpdateCount);
                    body.Update(body.whoAmI);
                    foreach (var shot in Main.projectile)
                    {
                        if (!shot.active || shot.owner != body.whoAmI) continue;
                        if (shot.type == 85) flames.Add((int)shot.key);
                        else if (shot.friendly && shot.damage > 0) bullets.Add((int)shot.key);
                    }
                    NativeCompanionNavigationChecks.UpdateOwnedShots(body);
                    Require(!(bool)Get(actor, "Faulted"), "native flame fallback body faulted: " + Get(actor, "Status"));
                }
                for (int i = 0; i < 115 && target.life == 10000; i++) Tick();
                Console.WriteLine($"COMBAT far source: flame={flames.Count} bullet={bullets.Count} gel={body.inventory[54].stack} musket={body.inventory[55].stack} life={target.life}");
                Require(flames.Count == 0 && body.inventory[54].stack == 100 && bullets.Count > 0 && target.life < 10000,
                    "known unreachable main flame must preserve gel while a native owned backup round hits the same target");
                var combat = Get(actor, "Combat");
                bool Contact(Item item) => ((IEnumerable)Get(combat, "Uses")).Cast<object>().Any(use => use != null &&
                    ReferenceEquals(Get(Get(use, "Choice"), "Weapon"), item) && ReferenceEquals(Get(Get(use, "Choice"), "Target"), target) &&
                    Get(use, "Outcome").ToString() == "Contact");
                Require(Contact(body.inventory[1]), "the actual backup projectile key owns the same-NPC native damage receipt");

                // Isolate the new attacking opportunity from rounds that are
                // still in flight or the last native use's committed burst.
                // The target object and its main preference stay.
                target.active = false;
                for (int i = 0; i < 60 && (body.UsingOrReusingItem || body.itemTime > 0); i++) Tick();
                foreach (var shot in Main.projectile) shot.active = false;
                target.active = true;
                Array.Clear(target.immune, 0, target.immune.Length);
                target.Center = body.Center + new Vector2(102, 0);
                int before = target.life;
                int previousBullets = bullets.Count;
                Require(((CompanionProfile)Get(actor, "Profile")).Behavior.MainWeapons.Single().Type == ItemID.Flamethrower,
                    "ordinary use preserves the configured physical main weapon preference");
                for (int i = 0; i < 85 && target.life == before; i++) Tick();
                Console.WriteLine($"COMBAT near source: flame={flames.Count} bullet={bullets.Count - previousBullets} life={target.life} body={body.Center} target={target.Center} selected={body.selectedItem} choice={Get(Get(combat, "Choice"), "Slot")} status={Get(actor, "Status")}");
                Require(flames.Count > 0 && bullets.Count == previousBullets && target.life < before && Contact(body.inventory[0]) && target.generation == generation &&
                    ((CompanionProfile)Get(actor, "Profile")).Behavior.MainWeapons[0].Type == ItemID.Flamethrower,
                    "the same preferred native flame returns and hits when the same target opens");
                Console.WriteLine($"PASS native limited flame recovery: far bullet count={bullets.Count}; same NPC generation={generation}, close flame count={flames.Count}, damage={before - target.life}.");

                foreach (var shot in Main.projectile) shot.active = false;
                body.inventory[0] = new Item(ItemID.CopperBroadsword);
                behavior.MainWeapons = new[] { new CompanionWeaponPreference(body.inventory[0].type, 0, 0) };
                behavior.AttackEnabled = false;
                Require((bool)Call(host, "SetBehavior", profile.Id, behavior), "commit the pure swing test preference before native observation");
                body.selectedItemState.Select(0);
                body.itemTime = body.itemAnimation = body.reuseDelay = body.attackCD = 0;
                body.channel = false; body.releaseUseItem = true;
                target.active = false;
                // The actual idle Animate for this body supplies the same
                // frame that native ItemCheck will use for its melee box.
                Tick();
                behavior.AttackEnabled = true;
                Require((bool)Call(host, "SetBehavior", profile.Id, behavior), "enable auto attack for the same physical sword");
                target.active = true;
                target.width = target.height = 8;
                target.Center = body.Center + new Vector2(38, -21);
                Array.Clear(target.immune, 0, target.immune.Length);
                previousBullets = bullets.Count; before = target.life;
                var shape = Get(Get(actor, "Behavior"), "Swing");
                var shapeBuild = GetOptional(shape, "ActorShapeBuilds");
                var shapeSamples = GetOptional(shape, "ActorShapeSamples");
                bool swung = false;
                for (int i = 0; i < 35 && target.life == before; i++)
                { Tick(); swung |= body.selectedItem == 0 && body.itemAnimation > 0; }
                Console.WriteLine($"COMBAT swing miss: start={swung} backup={bullets.Count - previousBullets} damage={before - target.life} target={target.Center} body={body.Center}");
                Require(!swung && bullets.Count > previousBullets && target.life < before,
                    "within the old radius, the actor's own native swing misses above its forward box and a backup hits instead");
                foreach (var shot in Main.projectile) shot.active = false;
                body.attackCD = 0;
                Array.Clear(target.immune, 0, target.immune.Length);
                target.Center = body.Center + new Vector2(22, -6);
                before = target.life; previousBullets = bullets.Count;
                swung = false;
                for (int i = 0; i < 55 && target.life == before; i++)
                { Tick(); swung |= body.selectedItem == 0 && body.itemAnimation > 0; }
                Require(swung && bullets.Count == previousBullets && target.life < before && Contact(body.inventory[0]) && target.generation == generation,
                    "same NPC moved inside the actor's actual swing shape and took native melee damage");
                Console.WriteLine($"PASS pure swing native re-entry: no start on first shape, same NPC generation={generation} then lost {before - target.life} to its melee use.");
                if (shapeBuild is int initialBuilds && shapeSamples is int initialSamples)
                {
                    int builds = (int)Get(shape, "ActorShapeBuilds") - initialBuilds;
                    int samples = (int)Get(shape, "ActorShapeSamples") - initialSamples;
                    Require(builds > 0 && samples <= builds * 3, "ordinary sword testing reuses the three exact native rectangle stages per acquired body pose");
                    Console.WriteLine($"PASS ordinary sword shape workload: builds={builds}, native rectangle samples={samples}.");
                }

                NativeControlledCombatRecovery(host, body, profile.Id, behavior, target, Tick);
            }
            finally
            {
                Main.npc = oldNpcs; Main.projectile = oldShots;
                Array.Copy(items, body.inventory, items.Length);
                body.position = oldPosition; body.velocity = oldVelocity; Main.LocalPlayer.position = oldOwner;
                Main.LocalPlayer.velocity = oldOwnerVelocity; Main.LocalPlayer.controlLeft = oldOwnerLeft;
                Main.LocalPlayer.statLife = oldOwnerLife; Main.LocalPlayer.creativeGodMode = oldOwnerCreative;
                body.selectedItemState = oldSelection; body.itemAnimation = body.itemTime = 0; body.channel = false; body.releaseUseItem = true;
                Call(host, "SetBehavior", profile.Id, profile.Behavior);
                Call(Get(actor, "Combat"), "Reset");
            }
        }

        private static void NativeControlledCombatRecovery(object host, Player body, Guid id, CompanionBehavior behavior,
            NPC target, Action tick)
        {
            const int controllerType = 615;
            var weapon = new Item(ItemID.VortexBeater);
            Require(weapon.shoot == controllerType && weapon.channel, "locked original Vortex Beater starts its controlled parent");
            target.active = false;
            for (int i = 0; i < 65 && (body.UsingOrReusingItem || body.itemTime > 0); i++) tick();
            body.inventory[0] = weapon;
            body.inventory[1] = new Item();
            body.inventory[55].stack = 100;
            body.selectedItemState.Select(0);
            behavior = behavior.Clone();
            behavior.Follow = true;
            behavior.MainWeapons = new[] { new CompanionWeaponPreference(weapon.type, weapon.prefix, 0) };
            Main.LocalPlayer.position = body.position;
            Require((bool)Call(host, "SetBehavior", id, behavior), "commit controlled weapon and follow");
            target.active = true; target.width = 24; target.height = 38;
            target.Center = body.Center + new Vector2(162, 0);
            Array.Clear(target.immune, 0, target.immune.Length);
            int before = target.life;
            Projectile parent = null;
            for (int i = 0; i < 70 && (parent == null || target.life == before); i++)
            {
                tick();
                parent = Main.projectile.FirstOrDefault(p => p.active && p.owner == body.whoAmI && p.type == controllerType);
            }
            Require(parent != null && body.channel && target.life < before, "controlled parent starts and its actual child hits in clear space");
            int key = (int)parent.key;
            int wall = (int)(body.Center.X + 70) / 16;
            var column = new Tile[10];
            for (int i = 0; i < column.Length; i++)
            {
                column[i] = Main.tile[wall, 50 + i];
                var tile = new Tile { type = TileID.Stone }; tile.active(true);
                Main.tile[wall, 50 + i] = tile;
            }
            float start = body.position.X;
            // Put the owner on the incoming side. Native player input then
            // leads farther left while the wall stays fully closed.
            Main.LocalPlayer.position -= new Vector2(110, 0);
            Main.LocalPlayer.controlLeft = true;
            var actor = Call(host, "Owned", body);
            var combat = Get(actor, "Combat");
            try
            {
                bool ParentActive() => parent.active && (int)parent.key == key;
                for (int i = 0; i < 100 && (body.channel || ParentActive() || body.position.X > start - 38); i++) tick();
                var outcomes = ((IEnumerable)Get(combat, "Uses")).Cast<object>().Where(use => use != null &&
                    ReferenceEquals(Get(Get(use, "Choice"), "Weapon"), weapon)).Select(use => Get(use, "Outcome").ToString()).ToArray();
                Console.WriteLine($"COMBAT controller wall: key={key} channel={body.channel} active={ParentActive()} followDelta={body.position.X - start} outcomes={String.Join(",", outcomes)}");
                Require(!body.channel && !ParentActive() && body.position.X <= start - 38,
                    "the actual controlled parent retires normally when obstructed and ordinary follow regains movement");
            }
            finally
            {
                Main.LocalPlayer.controlLeft = false;
                for (int i = 0; i < column.Length; i++) Main.tile[wall, 50 + i] = column[i];
            }
            Main.LocalPlayer.position = body.position;
            Main.LocalPlayer.velocity = Vector2.Zero;
            target.Center = body.Center + new Vector2(148, 0);
            Array.Clear(target.immune, 0, target.immune.Length);
            before = target.life;
            bool reopened = false;
            for (int i = 0; i < 85 && target.life == before; i++)
            {
                tick();
                reopened |= Main.projectile.Any(p => p.active && p.owner == body.whoAmI && p.type == controllerType && (int)p.key != key);
            }
            Require(reopened && target.life < before, "the same preferred controlled weapon reopens with another native parent and real damage");
            Console.WriteLine($"PASS automatic controlled weapon: native parent {key} released at its actual wall, follow moved and a fresh parent restored damage.");
        }

        private static void NativeBasicCombat(object host, Player body, Harmony isolation)
        {
            var actor = Call(host, "Owned", body);
            var profile = (CompanionProfile)Get(actor, "Profile");
            var held = body.inventory[0]; var ammo = body.inventory[54];
            var originalPosition = body.position; var originalVelocity = body.velocity;
            var originalHuman = Main.LocalPlayer.position;
            var originalWeaponState = body.selectedItemState;
            var originalNpcs = Main.npc;
            var originalShots = Main.projectile;
            int wall = 66;
            var cells = new Tile[12];
            for (int y = 48; y < 60; y++) cells[y - 48] = Main.tile[wall, y];
            var solve = host.GetType().Assembly.GetType("JueMingR.TerrariaHost.Combat.HostAttackAim")
                .GetMethod("ActorSolution", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
            var behavior = profile.Behavior;
            behavior.Follow = false;
            try
            {
                // Deliberately withhold only optional future trajectory.
                // The actual Player.Update, ItemCheck and projectile birth
                // must still spend ammo only for a native basic opening.
                basicAttackBody = body;
                isolation.Patch(solve, prefix: new HarmonyMethod(typeof(NativeCompanionChecks), nameof(BasicOnly)));
                Set(actor, "Profile", profile.Revise(profile.NativeData, behavior));
                Main.npc = originalNpcs.Select((npc, i) => new NPC { whoAmI = i }).ToArray();
                Main.projectile = originalShots.Select((shot, i) => new Projectile { whoAmI = i }).ToArray();
                for (int y = 48; y < 60; y++)
                {
                    var stone = new Tile { type = TileID.Stone };
                    stone.active(true); Main.tile[wall, y] = stone;
                }
                body.position = new Vector2(1000, 960 - body.height);
                Main.LocalPlayer.position = body.position;
                body.velocity = Vector2.Zero;
                body.inventory[0] = new Item(ItemID.WoodenBow);
                body.inventory[54] = new Item(ItemID.WoodenArrow) { stack = 12 };
                body.selectedItemState.Select(0);
                var bunny = PutCombatTarget(0, NPCID.Bunny, body.position + new Vector2(-48, 0));
                var blocked = PutCombatTarget(1, NPCID.Zombie, body.position + new Vector2(112, 0));
                void Tick(int ticks)
                {
                    for (int step = 0; step < ticks; step++)
                    {
                        NativeQuickItemChecks.BeginWorldStep();
                        Call(host, "Update", (ulong)step);
                        body.Update(body.whoAmI);
                        Require(!(bool)Get(actor, "Faulted"), "real native attack body keeps updating: " + Get(actor, "Status"));
                    }
                }
                Tick(16);
                Require(body.inventory[54].stack == 12 && !Main.projectile.Any(p => p.active && p.owner == body.whoAmI),
                    "ordinary critter and an enemy behind a known wall cannot start or spend a real shot");
                var open = PutCombatTarget(2, NPCID.Zombie, body.position + new Vector2(-135, 0));
                open.damage = 0; open.chaseable = false;
                Tick(18);
                Require(ReferenceEquals(Get(actor, "Target"), open) && body.inventory[54].stack < 12 &&
                    Main.projectile.Any(p => p.active && p.owner == body.whoAmI && p.type == ProjectileID.WoodenArrowFriendly && p.velocity.X < 0),
                    "real native bow switches to the open zero-contact-damage phase and fires without optional trajectory");
                Require(bunny.active && blocked.active, "native alternatives remain live while the selector skips them");
                Console.WriteLine("PASS native companion target policy and basic actual bow: wall and critter retain ammo; open zero-contact-damage enemy receives a real shot selection without optional trajectory.");
            }
            finally
            {
                basicAttackBody = null;
                isolation.Unpatch(solve, HarmonyPatchType.Prefix, isolation.Id);
                Main.npc = originalNpcs; Main.projectile = originalShots;
                for (int y = 48; y < 60; y++) Main.tile[wall, y] = cells[y - 48];
                body.position = originalPosition; body.velocity = originalVelocity; Main.LocalPlayer.position = originalHuman;
                body.inventory[0] = held; body.inventory[54] = ammo; body.selectedItemState = originalWeaponState;
                body.itemAnimation = body.itemTime = 0; body.channel = false; body.releaseUseItem = true;
                Set(actor, "Profile", profile);
                Call(Get(actor, "Combat"), "Reset");
            }
        }

        private static NPC PutCombatTarget(int slot, int type, Vector2 position)
        {
            var target = Main.npc[slot];
            target.SetDefaults(type);
            target.whoAmI = slot; target.position = position; target.active = true;
            return target;
        }

        internal static void Run(object context)
        {
            // Normal native world entry registers the creative power IDs.
            // The headless fixture bypasses that entry; initialize its real
            // registry before writing the complete native character stream.
            Terraria.GameContent.Creative.CreativePowerManager.Initialize();
            var host=Get(context,"Companions");Require(host!=null,"normal full composition owns companion feature");
            Require((bool)Get(host,"Enabled"),"native companion hooks installed: "+Get(host,"Feedback"));
            var profiles=Get(host,"profiles");
            NativeQuickItemChecks.Until(()=>{Call(context,"UpdateRuntime");Call(host,"Update",0UL);return (bool)Get(profiles,"Ready");});
            Require((bool)Call(host,"Create","同行甲"),"create first real native profile");
            Require((bool)Call(host,"Create","同行乙"),"create second real native profile");
            NativeQuickItemChecks.Until(()=>{Call(host,"Update",0UL);return ((IEnumerable)Get(host,"Profiles")).Cast<CompanionProfile>().Count()==2 && ((IEnumerable)Get(host,"Profiles")).Cast<CompanionProfile>().All(p=>(bool)Call(profiles,"IsSaved",p.Id));});
            var list=((IEnumerable)Get(host,"Profiles")).Cast<CompanionProfile>().ToArray();
            var first=(Player)Call(host,"GetBody",list[0].Id);var second=(Player)Call(host,"GetBody",list[1].Id);
            if(first==null || second==null){Console.WriteLine("COMPANION LOAD ERROR "+Get(host,"Feedback"));Call(profiles,"LoadBody",list[0]);throw new InvalidDataException("Native companion load returned no body");}
            Require(first.inventory[0].type==3507 && second.inventory[0].type==3507,"first native starter exists independently");
            Require(!ReferenceEquals(first.inventory[0],second.inventory[0]),"profiles own distinct native item objects");
            first.inventory[12].SetDefaults(ItemID.Wood);first.inventory[12].stack=200;
            long generation;var reserve=profiles.GetType().GetMethod("TryReserve",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic);
            object[] args={list[0],0L};Require((bool)reserve.Invoke(profiles,args),"activate unique character");generation=(long)args[1];
            args=new object[]{list[0],0L};Require(!(bool)reserve.Invoke(profiles,args),"same character cannot duplicate live resources");
            first.inventory[12].stack-=50;Call(profiles,"CaptureAndSave",list[0].Id,first,generation);
            NativeQuickItemChecks.Until(()=>{Call(profiles,"Pump");return (bool)Call(profiles,"IsSaved",list[0].Id);});
            Call(profiles,"Release",list[0],generation);
            var revised=((IEnumerable)Get(host,"Profiles")).Cast<CompanionProfile>().First(p=>p.Id==list[0].Id);
            var restored=(Player)Call(profiles,"LoadBody",revised);Require(restored.inventory[12].stack==150,"native complete archive retains actual 200 to 150 consumption");
            Require(restored.inventory[0].type==3507 && restored.bank.item.Length==40,"full native character load preserves starter and bank shape");
            var shell=Get(context,"Shell");var renderer=Get(shell,"renderer");Call(renderer,"RefreshResources");Call(renderer,"Prepare",Get(shell,"State"),960f,760f,1f);
            NativeCompanionUiChecks.Run(shell);
            NativeCompanionUiChecks.ProfileHotkeys(context,list[0].Id,list[1].Id);
            var tiles=new Tile[160,120];for(int x=0;x<160;x++)for(int y=0;y<120;y++)tiles[x,y]=x<Main.maxTilesX?Main.tile[x,y]:new Tile();Main.maxTilesX=160;Main.tile=tiles;Main.Map=new Terraria.Map.WorldMap(160,120);
            NativeCompanionBehaviorChecks.Run(host);
            NativeCompanionLifecycleChecks.FailedLoad(host,list[0].Id);
            var independentFailures=new List<Exception>();
            NativeBody(context,host,list[1].Id,list[0].Id,independentFailures);
            NativeCompanionTransportChecks.Run();
            NativeCompanionCoreNetworkChecks.CheckIdle(host);
            NativeCompanionPersistenceChecks.RunWriter(host,list[0].Id,Environment.GetCommandLineArgs()[2],Program.OutputDirectory);
            if(independentFailures.Count!=0)throw independentFailures[0];
            Console.WriteLine("PASS companions: production composition/serialization/full native archive/activation isolation/actual resource continuity/UI layout/transport framing. No game, Steam or FPS acceptance.");
        }
        private static void NativeBody(object context,object host,Guid id,Guid other,List<Exception> independentFailures)
        {
            NativeCombatAimChecks.Initialize();
            for(int i=0;i<Main.item.Length;i++)Main.item[i].whoAmI=i;
            Main.spawnTileX=60;Main.spawnTileY=58;Main.leftWorld=Main.topWorld=0;Main.rightWorld=Main.maxTilesX*16;Main.bottomWorld=Main.maxTilesY*16;
            for(int x=2;x<118;x++){Main.tile[x,60].active(true);Main.tile[x,60].type=TileID.Stone;}
            var isolation=new Harmony("JueMingR.Tests.CompanionBodyOutlets");
            new Harmony("JueMingR.Tests.QuickItemOutlets").Unpatch(AccessTools.Method(typeof(Player),"Spawn"),HarmonyPatchType.Prefix,"JueMingR.Tests.QuickItemOutlets");
            foreach(string name in new[]{"HandleSpecialEvent","HandleMining","HandleRunning"})isolation.Patch(AccessTools.Method(typeof(Terraria.GameContent.Achievements.AchievementsHelper),name),prefix:new HarmonyMethod(typeof(NativeCompanionChecks),nameof(SkipCosmetic)));
            try
            {
                Require((bool)Call(host,"Join",id),"actual native Spawn joins saved character: "+Get(host,"Feedback"));
                var p=(Player)Call(host,"GetBody",id);Require(p.active && p.whoAmI!=Main.myPlayer,"independent active native body");
                NativeCompanionTileContextChecks.Run(host,p);
                try{NativeCompanionCoreLifecycleChecks.Run(host,p,other);}
                catch(Exception failure){Console.Error.WriteLine("FAIL companion core lifecycle (independent checks continue): "+failure);independentFailures.Add(failure);}
                try{NativeCompanionCoreNetworkChecks.Run(host,p,other);}
                catch(Exception failure){Console.Error.WriteLine("FAIL companion core network (independent checks continue): "+failure);independentFailures.Add(failure);}
                p=(Player)Call(host,"GetBody",id);
                try{NativeCompanionBehaviorChecks.RunJumpReachability(host);}
                catch(Exception failure){Console.Error.WriteLine("FAIL companion jump (other restored native checks continue): "+failure);independentFailures.Add(failure);}
                var human=Main.LocalPlayer;human.position=new Vector2(1300,900);var start=p.position;int realSlot=Main.myPlayer;var mouse=Main.mouseItem;int x=Main.mouseX,y=Main.mouseY;
                for(int frame=0;frame<35;frame++)
                {NativeQuickItemChecks.BeginWorldStep();Call(host,"Update",(ulong)frame);p.Update(p.whoAmI);}
                Require(p.position.X>start.X && Main.myPlayer==realSlot && ReferenceEquals(mouse,Main.mouseItem) && Main.mouseX==x && Main.mouseY==y,"native companion follows without borrowing human identity/mouse beyond consumers: "+Call(host,"Status",id));
                Main.editSign=true;Main.editChest=true;NativeQuickItemChecks.BeginWorldStep();p.Update(p.whoAmI);Require(Main.editSign && Main.editChest,"companion native body cannot close human sign/chest editing");Main.editSign=Main.editChest=false;
                var before=p.position;p.Update(p.whoAmI);Require(p.position==before,"same-step duplicate native update cannot advance body twice");
                p.inventory[0].SetDefaults(39);p.inventory[54].SetDefaults(40);p.inventory[54].stack=20;p.selectedItemState.Select(0);
                var target=Main.npc[0];target.SetDefaults(NPCID.Zombie);target.whoAmI=0;target.position=p.position+new Vector2(180,0);target.active=true;target.life=target.lifeMax=1000;
                for(int frame=0;frame<65;frame++){NativeQuickItemChecks.BeginWorldStep();Call(host,"Update",(ulong)frame);p.Update(p.whoAmI);}
                Require(p.inventory[54].stack<20 && Main.projectile.Any(q=>q.active && q.owner==p.whoAmI && q.type==1),"real native bow consumes its own ammo and creates its own projectile");
                try{NativeCompanionPredictionChecks.Run(host,p,other);}
                catch(Exception failure){Console.Error.WriteLine("FAIL companion network prediction (restored independent lifecycle/resource checks continue): "+failure);independentFailures.Add(failure);}
                target.active=false;p.immune=false;p.immuneTime=0;Array.Clear(p.hurtCooldowns,0,p.hurtCooldowns.Length);
                var enemy=Main.projectile[999];enemy.SetDefaults(1);enemy.active=true;enemy.friendly=false;enemy.hostile=true;enemy.damage=20;enemy.owner=255;enemy.position=p.position;enemy.velocity=Vector2.Zero;
                int life=p.statLife;enemy.Damage();Require(p.statLife<life && p.immuneTime>0,"real native enemy projectile Damage_EVP harms companion with native immunity");enemy.active=false;
                var actor=Call(host,"Owned",p);
                p.dead=true;p.deadTime=100;p.respawnTimer=300;p.pvpDeath=true;
                Call(host,"AfterBody",actor);Require(p.dead && p.respawnTimer==300,"native prohibited respawn skip retains timer");
                p.pvpDeath=false;Require(p.AllowsRespawnTimerSkip(),"fixture reaches native legal skip conditions");
                Call(host,"AfterBody",actor);Require(p.dead && p.respawnTimer==1,"legal skip requests native one-step timer");
                Call(p,"UpdateDead");Call(host,"AfterBody",actor);
                Require(!p.dead && p.statLife>0,"next real native UpdateDead reaches zero and revives instead of resetting one forever");
                try{NativeCompanionContinuousChecks.Run(host,p,id);}
                catch(Exception failure){Console.Error.WriteLine("FAIL companion continuous weapon (restored resource/lifecycle checks continue): "+failure);independentFailures.Add(failure);}
                NativeCompanionUiChecks.Equipment(Get(context,"Shell"),id);
                NativeCompanionLifecycleChecks.FailedSaveExit(host,p,id,other);
                Require(human.active && Main.myPlayer==realSlot,"recall closes only companion");
            }
            finally{foreach(var m in isolation.GetPatchedMethods().ToArray())isolation.Unpatch(m,HarmonyPatchType.All,isolation.Id);}
        }
        private static bool SkipCosmetic(){return false;}
    }
}
