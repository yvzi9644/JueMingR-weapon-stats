using System;
using HarmonyLib;
using JueMingR.Features.Blueprint;
using JueMingR.Platform.Companions;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeBlueprintBuildChecks
    {
        private enum LiftChange { None, Unhook, Pending, AddJump, Stop, Released }

        // The only inputs are a real nearby work order and, in two cases,
        // a stop click. No frame supplies a jump, direction or grapple.
        private static void ConstructionLift(object context, object host, object input, object actor,
            Player owner, Player body, Player other, Func<object> dispatch, Func<bool> following, Action stop)
        {
            const int floor = 110, left = 100, target = left + 3;
            var crew = Get(context, "Companions");
            var profile = (CompanionProfile)Get(actor, "Profile");
            var original = profile.Behavior.Clone();
            var nav = Get(Get(actor, "Behavior"), "Navigator");
            var mobility = Get(actor, "Mobility");
            var pending = crew.GetType().Assembly.GetType("JueMingR.TerrariaHost.Companions.CompanionPendingSteps", true);
            var terrain = Main.tile;
            var hits = body.hitTile;
            var hookSlot = body.miscEquips[4];
            var wingSlot = body.armor[3];
            var ride = body.miscEquips[3];
            try
            {
                Terraria.Initializers.WingStatsInitializer.Load();
                foreach (int item in new[] { ItemID.GrapplingHook, ItemID.ThornHook })
                {
                    Run(item, ItemID.IronPickaxe);
                    Run(item, ItemID.CopperPickaxe);
                    Run(item, ItemID.DirtBlock);
                }
                Run(ItemID.GrapplingHook, ItemID.IronPickaxe, height: 23, accessory: 0);
                Run(ItemID.GrapplingHook, ItemID.IronPickaxe, height: 25, accessory: ItemID.CloudinaBottle);
                Run(ItemID.GrapplingHook, ItemID.IronPickaxe, LiftChange.AddJump, 25, 0);
                Run(ItemID.GrapplingHook, ItemID.IronPickaxe, accessory: ItemID.LongRainbowTrailWings);
                Run(ItemID.GrapplingHook, ItemID.IronPickaxe, LiftChange.Unhook);
                Run(ItemID.ThornHook, ItemID.IronPickaxe, LiftChange.Pending);
                Run(ItemID.GrapplingHook, ItemID.IronPickaxe, LiftChange.Stop);
                Run(ItemID.ThornHook, ItemID.IronPickaxe, LiftChange.Released);
            }
            finally
            {
                body.RemoveAllGrapplingHooks();
                body.miscEquips[3] = ride;
                body.miscEquips[4] = hookSlot;
                body.armor[3] = wingSlot;
                body.hitTile = hits;
                Main.tile = terrain;
                Call(crew, "SetBehavior", profile.Id, original);
                Call(host, "ClearProjection");
            }

            void Run(int item, int type, LiftChange change = LiftChange.None,
                int height = 34, int accessory = ItemID.CreativeWings)
            {
                int y = floor - height;
                bool bottle = accessory == ItemID.CloudinaBottle || change == LiftChange.AddJump;
                bool hanging = accessory == 0 || bottle;
                bool direct = accessory == ItemID.LongRainbowTrailWings;
                bool build = type == ItemID.DirtBlock;
                bool cancel = change == LiftChange.Stop || change == LiftChange.Released;
                bool recover = change == LiftChange.Unhook || change == LiftChange.Pending || change == LiftChange.AddJump;
                if (body.mount.Active) body.mount.Dismount(body);
                body.RemoveAllGrapplingHooks();
                Main.tile = (Tile[,])terrain.Clone();
                for (int i = 42; i < 155; i++)
                    for (int j = 45; j < 119; j++)
                    {
                        Main.tile[i, j] = new Tile();
                        if (j >= floor || j == y && (i == left || i == (build ? target + 1 : target)))
                            NativeToolsChecks.Tile(i, j, TileID.Stone);
                    }
                foreach (var slot in body.inventory) slot.TurnToAir();
                body.inventory[build ? 12 : 0].SetDefaults(type);
                body.armor[3] = new Item(accessory);
                body.miscEquips[3] = new Item();
                var source = body.miscEquips[4] = new Item(item);
                int shoot = source.shoot;
                bool old = Main.projHook[shoot];
                bool predicted = false;
                try
                {
                    Main.projHook[shoot] = true;
                    body.hitTile = new HitTile();
                    body.itemTime = body.itemAnimation = body.toolTime = 0;
                    body.controlUseItem = body.channel = false;
                    Call(host, "ClearProjection");
                    Require((bool)Call(crew, "SetBehavior", profile.Id, new CompanionBehavior {
                        Follow = false, AttackEnabled = false, HealthRecoveryEnabled = false, AutoTeleportEnabled = false
                    }), "standby before lift");
                    var start = new Vector2(left * 16 + 8, floor * 16);
                    body.Bottom = owner.Bottom = start;
                    other.Bottom = new Vector2(68 * 16, floor * 16);
                    foreach (var p in new[] { owner, body, other })
                    {
                        p.velocity = Vector2.Zero;
                        p.fallStart = p.fallStart2 = (int)(p.position.Y / 16);
                    }
                    Call(nav, "ResetPosition");
                    Call(mobility, "Reset", Get(actor, "Generation"));
                    NativeQuickItemChecks.Sample(input, Array.Empty<Keys>());
                    for (int i = 0; i < 3; i++)
                    {
                        Step(context, input);
                        body.Update(body.whoAmI);
                        other.Update(other.whoAmI);
                    }
                    if (height == 23 && accessory == 0) CheckLipJump(body, nav, mobility);
                    owner.Bottom = new Vector2(start.X, y * 16);
                    if (build)
                        Place(context, host, input, Asset(host,
                            new CaptureCell { Layers = CaptureLayer.Tile, TileType = TileID.Dirt },
                            new CaptureCell { X = 1, Layers = CaptureLayer.Tile, TileType = TileID.Stone },
                            new CaptureCell { X = 1, Y = floor - y, Layers = CaptureLayer.Tile, TileType = TileID.Stone }), target, y);
                    else
                    {
                        Call(host, "ToggleRed");
                        Call(host, "AcceptRedPointer", true, false, target, y, 200, 160);
                        Call(host, "AcceptRedPointer", false, true, target, floor - 1, 200, 160);
                        Call(host, "CommitRed");
                    }
                    var order = dispatch();
                    var job = Get(actor, "TaskWork");
                    var observed = Get(mobility, "Observed");
                    float range = (float)Get(observed, "HookRange");
                    int life = body.statLife;
                    Require(!(bool)Get(order, "Recalling") && body.Bottom == start && !body.mount.Active &&
                        body.rocketBoots == 0 && (hanging ? body.wingTimeMax == 0 : body.wingTimeMax > 0) &&
                        body.wingTime == body.wingTimeMax &&
                        range > 0 && body.Center.Y - (y * 16 + 8) > range && Main.tile[target, y].active() != build,
                        "same takeoff beyond ground range");
                    int tick = 0, key = -1, shots = 0, peak = 0, total = 0, changedAt = 0;
                    bool secondJump = false, hung = false;
                    bool powered = false, latched = false, released = false, landed = false, used = false, restored = false;
                    while (GetOptional(actor, "TaskWork") != null && tick++ < 1200)
                    {
                        var before = body.Center;
                        float fuel = body.wingTime, vertical = body.velocity.Y;
                        int jumps = (int)Get(Get(mobility, "Observed"), "ExtraJumps");
                        Step(context, input);
                        body.Update(body.whoAmI);
                        powered |= body.wingTime < fuel;
                        // A stale accessory flag can clear on the first
                        // ground jump. Require a second upward impulse in air.
                        secondJump |= shots == 0 && jumps > 0 && before.Y < start.Y - body.height &&
                            body.velocity.Y < 0 && body.velocity.Y < vertical &&
                            (int)Get(Get(mobility, "Observed"), "ExtraJumps") == 0;
                        var probe = Get(nav, "probe");
                        int rays = (int)Get(probe, "HookSteps");
                        peak = Math.Max(peak, rays);
                        total += rays;
                        Require(rays <= 512 && (int)Get(nav, "OverheadSteps") <= 512 && (int)Get(nav, "ExitCells") <= 512 &&
                            Vector2.Distance(before, body.Center) < 24 && !body.dead && !body.mount.Active && body.statLife >= life,
                            "bounded ray, release, clearance and native travel");
                        var hook = (Projectile)GetOptional(mobility, "Hook");
                        bool live = hook?.active == true && hook.owner == body.whoAmI && hook.key == (int)Get(mobility, "HookKey");
                        if (live)
                        {
                            if (key != (int)hook.key)
                            {
                                shots++;
                                key = (int)hook.key;
                                Require((hanging ? before.Y < start.Y - body.height : powered) && hook.type == shoot && Vector2.Distance(before, (Vector2)Get(mobility, "Target")) <= range &&
                                    (!recover || restored), "only an observed in-range hook after a real powered rise");
                            }
                            int index = Main.ProjectileUpdateLoopIndex;
                            try { Main.ProjectileUpdateLoopIndex = hook.whoAmI; hook.Update(hook.whoAmI); }
                            finally { Main.ProjectileUpdateLoopIndex = index; }
                            latched |= hook.active && hook.ai[0] == 2f && hook.Center.Y == y * 16 + 8;
                        }
                        else if (latched) released = true;
                        landed |= released && body.Bottom.Y == y * 16 && body.velocity.Y == 0;
                        var hand = GetOptional(actor, "TaskWorldHand");
                        bool submitted = hand != null && (bool)Get(hand, "Submitted") && (uint)Get(hand, "NativeAt") == Main.GameUpdateCount;
                        used |= submitted;
                        hung |= submitted && live && hook.ai[0] == 2f && hook.Center.ToTileCoordinates() == new Point(target, y);
                        other.Update(other.whoAmI);
                        if (change != LiftChange.None && changedAt == 0 &&
                            (change == LiftChange.Released ? released : body.Bottom.Y < start.Y - body.height))
                        {
                            changedAt = tick;
                            if (cancel)
                            {
                                stop();
                                owner.Bottom = start;
                                break;
                            }
                            if (change == LiftChange.Unhook) body.miscEquips[4] = new Item();
                            else if (change == LiftChange.Pending)
                            {
                                AccessTools.Method(pending, "Predict").Invoke(null, new object[] { new Point(left, y) });
                                predicted = true;
                            }
                        }
                        if (recover && changedAt != 0 && !restored && body.Bottom.Y == start.Y)
                        {
                            if (predicted) AccessTools.Method(pending, "End").Invoke(null, null);
                            predicted = false;
                            if (change == LiftChange.AddJump)
                            {
                                Require(shots == 0 && !used && (bool)Get(Get(probe, "overhead"), "Failed"),
                                    "spent a real jump without an in-range contact");
                                body.armor[3] = new Item(ItemID.CloudinaBottle);
                            }
                            else body.miscEquips[4] = source;
                            restored = true;
                        }
                    }
                    Console.WriteLine($"COMPANION lift hook={item} material={type} accessory={accessory} height={height} extra={secondJump} hung={hung} change={change} at={changedAt} restored={restored} ticks={tick} shots={shots} powered={powered} attached={latched} detached={released} landed={landed} hand={used} rays={total} peak={peak} feet={body.Bottom} state={Get(job, "State")}");
                    Require(GetOptional(actor, "TaskWork") == null && GetOptional(actor, "TaskTravel") == null &&
                        GetOptional(actor, "TaskWorldHand") == null && following() && Main.tile[left, y].active() &&
                        (change == LiftChange.None || changedAt > 0) && (direct ? peak == 0 : peak > 0), "retire the actual order and return control");
                    if (cancel)
                    {
                        Require(!used && Main.tile[target, y].active() && shots == (released ? 1 : 0), "no work after stop");
                        int stable = 0;
                        for (int i = 0; i < 180 && stable < 3; i++)
                        {
                            Step(context, input);
                            body.Update(body.whoAmI);
                            other.Update(other.whoAmI);
                            stable = body.velocity.Y == 0 && (body.Bottom.Y == start.Y || body.Bottom.Y == y * 16)
                                ? stable + 1 : 0;
                            Require(GetOptional(actor, "TaskWorldHand") == null && Main.tile[target, y].active() &&
                                (int)Get(Get(nav, "probe"), "HookSteps") == 0, "cancelled lift does not replan or mine");
                        }
                        Console.WriteLine($"COMPANION stopped lift change={change} stable={stable} feet={body.Bottom} velocity={body.velocity} reservation={GetOptional(nav, "ReservedHook")}");
                        Require(!body.dead && stable == 3 && GetOptional(nav, "ReservedHook") == null,
                            "stop retires reservation and lands on real support");
                        var region = ((RedRegionMap)Get(host, "redMap")).At(target, y);
                        Require(region != null && (bool)Call(host, "RetireRedRegion", region), "retire cancelled fixture");
                    }
                    else
                    {
                        bool changed = build ? Main.tile[target, y].active() && Main.tile[target, y].type == TileID.Dirt &&
                            body.inventory[12].IsAir : !Main.tile[target, y].active();
                        Require(used && changed && (string)Get(job, "State") == "succeeded" && (!recover || restored),
                            "productive hand, actual change and order completion");
                        if (direct) Require(powered && shots == 0, "sufficient flight keeps the direct route");
                        else
                        {
                            Require(shots == 1 && latched && released, "one delivered shot, contact and release");
                            Require(hanging ? hung && !powered && secondJump == bottle && body.Bottom.Y == start.Y :
                                powered && landed, "actual hanging work and return, or a powered landing on the shelf");
                        }
                    }
                }
                finally
                {
                    if (predicted) AccessTools.Method(pending, "End").Invoke(null, null);
                    body.RemoveAllGrapplingHooks();
                    Main.projHook[shoot] = old;
                }
            }
        }
    }
}
