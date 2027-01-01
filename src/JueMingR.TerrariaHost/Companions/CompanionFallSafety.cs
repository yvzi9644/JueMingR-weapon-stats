using System;
using JueMingR.Features.Movement;
using JueMingR.TerrariaHost.Movement;
using Microsoft.Xna.Framework;
using Terraria;

namespace JueMingR.TerrariaHost.Companions
{
    // 离开地面与空中自救的致命判定。本能层与路线搜索共用这一份，避免两套规则。
    internal static class CompanionFallSafety
    {
        // 落点扫掠视野。默认 48 tick 在低重力下连十格落差都扫不到，会被误判成"落点未知"，
        // 所以这里统一加长；扫到落点即停，正常情况开销不变。
        internal const int SweepHorizon = 240;

        internal static SmartFallContact Sweep(Player body, Vector2 position, Vector2 velocity, bool down)
        {
            long reads = 0;
            return SmartFallGeometry.Contact(position, velocity, body.width, body.height, body.gravity,
                body.maxFallSpeed, body.gravDir, down, ref reads, null, SweepHorizon);
        }

        // Fall injury is allowed when this body will survive. Player smart
        // fall and the separate hook-release contract still avoid all injury.
        // Player.Update 1.4.6.2 settles before the next movement, calling Hurt
        // directly. Never credit future potions, consumable shields or dodges.
        private static int Loss(Player body, int rows)
        {
            if (body.mount.CanFly(body) || body.mount.Type == 1 || body.isPerformingJump_DownDash) return 0;
            int damage;
            if (body.stoned) damage = (rows - 2) * 20;
            else
            {
                if (SmartFallCapabilities.FallImmune(body)) return 0;
                damage = (rows - 25 - body.extraFall - (body.mount.Active ? body.mount.ExtraFall : 0)) * 10;
                if (body.mount.Active) damage = (int)(damage * body.mount.FallDamage);
            }
            if (damage <= 0) return 0;
            return Math.Max(1, (int)((double)(1f - body.endurance) * Main.CalculateDamagePlayersTake(damage, body.statDefense)));
        }

        internal static int LandingLoss(Player body, Vector2 landing, int start)
        {
            if (body.slowFall) return 0;
            int loss = Loss(body, ((int)(landing.Y / 16f) - start) * (body.gravDir < 0 ? -1 : 1));
            if (loss == 0) return 0;
            // The original landing includes both foot edges, even when only
            // part of the body reaches a cloud or a soft platform.
            int row = (int)((landing.Y + (body.gravDir < 0 ? -1 : body.height + 1)) / 16f);
            int right = (int)((landing.X + body.width) / 16f);
            for (int x = (int)(landing.X / 16f); x <= right; x++)
            {
                if (!CompanionNativeContact.Loaded(x, row)) continue;
                Tile tile = Main.tile[x, row];
                if (tile.active() && (Terraria.ID.TileID.Sets.Clouds[tile.type] || tile.type == 666 ||
                    tile.type == Terraria.ID.TileID.Platforms && tile.frameY / 18 == 49)) return 0;
            }
            return loss;
        }

        // The airborne rescue uses the current native fallStart. In low
        // gravity Player.Update is still resetting it every tick. The dry
        // candidate forecast separately tracks the last actual reset row.
        internal static bool NeedsRescue(Player body, CompanionMobilitySnapshot state, out bool fatal)
        {
            fatal = false;
            if (state.HookRange <= 0f && !CanRise(state) || body.slowFall || body.rocketDelay > 0 || body.tongued) return false;
            float size = Main.maxTilesX / 4200f;
            if ((float)((body.position.Y / 16f - (60f + 10f * (size * size))) /
                (Main.worldSurface / (Main.remixWorld ? 1.0 : 6.0))) < .8) return false;
            var contact = Sweep(body, body.position, body.velocity, false);
            int loss = contact.Found ? LandingLoss(body, new Vector2(contact.X, contact.Y), body.fallStart) : body.statLife;
            fatal = loss >= body.statLife;
            // A hook may still prevent survivable injury. The outlet must
            // find a real anchor within its own flight and contact window.
            return fatal || loss > 0 && state.HookRange > 0f;
        }

        // Route search only needs a bounded estimate for ordinary floors.
        // Actual surfaces, resets, life and equipment are checked at departure.
        internal const int UnboundedDrop = 48;
        internal static int MaxSafeDropRows(Player body)
        {
            int low = 0, high = UnboundedDrop;
            while (low < high)
            {
                int middle = (low + high + 1) / 2;
                if (Loss(body, middle) < body.statLife) low = middle;
                else high = middle - 1;
            }
            return low;
        }

        // 1.4.6.2 HurtTiles includes a shared side edge and half a
        // pixel above and below. GetHurtTile can also consume a solid
        // contact from UpdateTouchingTiles one tile ahead vertically.
        // Use the native damage predicate (including fireWalk and world
        // rules), without running collision or allocating a touch list.
        internal static bool TouchHazard(Player body, Vector2 position)
        {
            Rectangle clear = default;
            int cells = 0;
            return HazardousSweep(body, position, position, false, ref clear, ref cells);
        }

        // A dry motion forecast covers almost the same tiles on successive
        // steps. Reuse only the previous wholly safe box, within this one
        // synchronous forecast. Never reuse a fractional liquid, sand or
        // non-solid thorn clearance as a promise for the next position.
        internal static bool HazardousSweep(Player body, Vector2 from, Vector2 to, bool dry,
            ref Rectangle clear, ref int cells)
        {
            var low = Vector2.Min(from, to);
            var high = Vector2.Max(from, to) + body.Size;
            int left = (int)Math.Ceiling(low.X / 16f) - 1, right = (int)Math.Floor(high.X / 16f);
            int top = (int)Math.Ceiling((low.Y - .5f) / 16f) - 1;
            int bottom = (int)Math.Floor((high.Y + .5f) / 16f);
            int first = top - (to.Y <= from.Y ? 1 : 0), last = bottom + (to.Y >= from.Y ? 1 : 0);
            bool reusable = true;
            for (int x = left; x <= right; x++)
                for (int y = first; y <= last; y++)
                {
                    if (clear.Contains(x, y)) continue;
                    if (cells >= 1024) return true;
                    cells++;
                    if (!CompanionMobilityGeometry.Known(x, y)) return true;
                    var tile = Main.tile[x, y];
                    if (tile.liquid != 0) reusable = false;
                    if (dry && tile.liquid != 0 && x * 16 < high.X && (x + 1) * 16 > low.X &&
                        y * 16 < high.Y && (y + 1) * 16 > low.Y) return true;
                    if (!tile.nactive() || !Collision.CanTileHurt(tile.type, x, y, body)) continue;
                    reusable = false;
                    if (Terraria.ID.TileID.Sets.Suffocate[tile.type])
                    {
                        if (low.X + 2 <= (x + 1) * 16 && high.X - 2 >= x * 16 &&
                            low.Y + 2 <= (y + 1) * 16 + .5f && high.Y - 2 >= y * 16 - .5f) return true;
                    }
                    else if (y >= top && y <= bottom || Main.tileSolid[tile.type] || Main.tileSolidTop[tile.type]) return true;
                }
            clear = reusable ? new Rectangle(left, first, right - left + 1, last - first + 1) : default;
            return false;
        }

        // Only examine cells touched by a dry forecast. Most steps have no
        // liquid, so avoid a second full collision query in the ordinary case.
        // An ordinary water entry hands control to native wet movement. Lava
        // and shimmer require separate handling even on an immune fall.
        internal static bool DangerousLiquid(Player body, Vector2 position)
        {
            int left = (int)(position.X / 16f), right = (int)((position.X + body.width - .001f) / 16f);
            int top = (int)(position.Y / 16f), bottom = (int)((position.Y + body.height - .001f) / 16f);
            if (left < 0 || top < 0 || right >= Main.maxTilesX || bottom >= Main.maxTilesY) return true;
            for (int x = left; x <= right; x++)
                for (int y = top; y <= bottom; y++)
                {
                    Tile tile = Main.tile[x, y];
                    if (tile == null || tile.liquid == 0) continue;
                    if (tile.shimmer()) return true;
                    // A finite lava timer is not immunity. Dry forecasts
                    // cannot bound the time to leave a submerged landing.
                    if (tile.lava() && !body.lavaImmune &&
                        CompanionMobilityGeometry.TouchesLava(position, body.width, body.height)) return true;
                }
            return false;
        }

        // A ground selector cannot promise an unplanned hook or a spare jump.
        // Actual lift can take over a winged walk-off even beyond the trail.
        internal static bool CanContinueFlight(Player body, CompanionMobilitySnapshot state) =>
            !body.stoned && SmartFallCapabilities.FallImmune(body) && CanFly(state);

        // A protected long shaft can exceed the displayed trail. Continue
        // only an unfinished descent with a neutral input and no second
        // buffer. The normal air handoff will reselect from the real body.
        internal static bool CanFinishDescent(Player body, in CompanionMotionBody parameters, CompanionMotionState pose)
        {
            if (pose.Velocity.Y * body.gravDir <= 0f || !SmartFallCapabilities.FallImmune(body) || body.stoned)
                return false;
            for (int tick = CompanionStepSelector.MaxHorizon; tick < SweepHorizon; tick++)
            {
                var from = pose.Position;
#if DEBUG
                ContinuationSteps++;
#endif
                if (!CompanionMotionForecast.Step(parameters, default, ref pose, out _, out bool grounded) ||
                    DangerousLiquid(body, pose.Position) || CompanionZoneMotion.Enters(body, from, pose.Position)) return false;
                if (grounded) return true;
            }
            return false;
        }

#if DEBUG
        internal static long ContinuationSteps { get; private set; }
#endif

        internal static bool CanFly(CompanionMobilitySnapshot state) =>
            state.UnlimitedWings || state.Wings > 0 && state.WingTime > 0f || state.RocketAvailable ||
            state.MountFly || state.MountHover;

        internal static bool CanRise(CompanionMobilitySnapshot state) => CanFly(state) || state.ExtraJumps > 0;

        internal static bool HasFlightGear(CompanionMobilitySnapshot state) =>
            state.Wings > 0 || state.RocketBoots > 0 || state.MountFly || state.MountHover || state.UnlimitedWings;

        // 有飞行道具但飞行时间已耗尽：原版要站在地上并松开跳才回满，
        // 这时继续原地连跳会让它永远恢复不了。
        internal static bool FlightSpent(CompanionMobilitySnapshot state) =>
            HasFlightGear(state) && !CanFly(state) && state.ExtraJumps <= 0;
    }
}
