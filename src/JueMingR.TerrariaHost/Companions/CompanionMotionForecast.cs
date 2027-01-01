using System;
using Microsoft.Xna.Framework;
using Terraria;

namespace JueMingR.TerrariaHost.Companions
{
    // 逐帧预演：给定身体与装备参数、一帧按键和当前运动状态，推算这一帧结束时的状态。
    //
    // 顺序与原版 Player.Update 一致（1.4.6.2 反编译源码逐行核对）：
    //   HorizontalMovement → JumpMovement → 重力与下落钳制 → 已观察的黏滞接触 → SlopeDownMovement
    //   → StepDown/StepUp → DryCollision(TileCollision) → SlopingCollision → 反向顶碰时按重力方向校正速度。
    // 碰撞全部调用原版 Collision 静态函数，所以只覆盖原版"单次扫掠"那一档；
    // 速度超过 val 时原版会分片扫掠，Step 返回 false，调用方必须放弃这条推演而不是当成走不通。
    //
    // 第 0 步用真实队友身体逐帧验证过：站着不动、平地走、按住跳 1/5/10/15/20 帧、穿平台、
    // 走出边缘下落、斜坡九个场景，单帧与连续推演偏差均 <= 0.0001 像素。
    // 未验证：液体、坐骑、冲刺、翅膀/火箭靴、钩爪、绳/轨道、门、半砖与其它斜坡朝向、传送带、
    // 其它玩家或 NPC 推挤、增益变化、客机未加载区块。
    internal struct CompanionMotionInput
    {
        internal bool Left, Right, Jump, Down, Up;

        // 写全五个键：少给一个就等于那个键没按，而"没按"和"按了"在起跳按下沿上是两回事。
        internal CompanionMotionInput(bool left, bool right, bool jump, bool down, bool up)
        {
            Left = left; Right = right; Jump = jump; Down = down; Up = up;
        }
    }

    // 模型自己拥有的运动状态：连续推演时由调用方一路往后带。
    internal struct CompanionMotionState
    {
        internal Vector2 Position, Velocity;
        internal bool StairFall, ReleaseJump;
        internal int Jump, FallStart;
    }

    // 身体与装备参数：预演期间视为不变。重力与下落上限不在这里——它们每帧都要按位置重算。
    internal struct CompanionMotionBody
    {
        internal int Width, Height, Grapple, Carpet, JumpHeight, DashDelay;
        internal bool Sliding, OnTrack, IsRidingTracks, WaterWalk;
        internal bool StickyMount, Web;
        internal Vector4 StickyBounds;

        // One contact sample per choice, never a world scan per simulated
        // tick. Zero velocity suppresses StickyTiles' optional dust/RNG.
        // Model this known tile only while the forecast overlaps it. Never
        // assume the local player's stochastic web break for a companion.
        internal void ObserveSticky(Player body)
        {
            if (Shimmering || IsRidingTracks || Main.netMode == 1 &&
                !CompanionNativeContact.Footprint(Width, Height, body.position, Vector2.Zero)) return;
            var position = body.position - new Vector2(0, GravDir * .01f);
            var cell = Collision.StickyTiles(position, Vector2.Zero, Width, Height);
            if (cell.X < 0 || cell.Y < 0) return;
            var tile = Main.tile[(int)cell.X, (int)cell.Y];
            Web = tile.type == Terraria.ID.TileID.Cobweb;
            int margin = Web ? 0 : 1;
            StickyBounds = new Vector4(cell.X * 16 - margin, cell.Y * 16 + (!Web && tile.halfBrick() ? 8 : 0),
                cell.X * 16 + 16 + margin, cell.Y * 16 + 16.01f);
            StickyMount = body.mount.Active && (body.mount.Type == Terraria.ID.MountID.Bat ||
                body.mount.Type == Terraria.ID.MountID.Pixie);
        }

        internal bool InStickyContact(Vector2 position) => StickyBounds.W > 0 &&
            position.X + Width > StickyBounds.X && position.X < StickyBounds.Z &&
            position.Y + Height - GravDir * .01f > StickyBounds.Y && position.Y - GravDir * .01f < StickyBounds.W;
        internal float GravDir, JumpSpeed, MaxRun, RunAcc, RunSlow, AccRun, StepSpeed, GfxOffY;
        // 上一帧的液体与状态标志：原版每帧开头就是按这些选重力基准的。
        internal bool Wet, HoneyWet, Merman, Trident, LavaWet, ShimmerWet, Shimmering, VortexDebuff, DownDash, PortalPhysics;

        // The phase-zero comparison samples the active vanilla Update. Navigation runs
        // before that update, when the static fields can belong to another player.
        internal static CompanionMotionBody Capture(Player body) => Read(body, Player.jumpSpeed, Player.jumpHeight);

        internal static CompanionMotionBody ForNavigator(Player body, CompanionMobilitySnapshot observed) =>
            Read(body, observed.JumpSpeed, observed.JumpHeight);

        private static CompanionMotionBody Read(Player body, float jumpSpeed, int jumpHeight) => new CompanionMotionBody
        {
            Width = body.width,
            Height = body.height,
            Grapple = body.grappling[0],
            Carpet = body.carpetFrame,
            JumpHeight = jumpHeight,
            DashDelay = body.dashDelay,
            Sliding = body.sliding,
            OnTrack = body.onTrack,
            IsRidingTracks = body.IsRidingTracks,
            WaterWalk = body.waterWalk || body.waterWalk2,
            GravDir = body.gravDir,
            JumpSpeed = jumpSpeed,
            MaxRun = body.maxRunSpeed,
            RunAcc = body.runAcceleration,
            RunSlow = body.runSlowdown,
            AccRun = body.accRunSpeed,
            StepSpeed = body.stepSpeed,
            GfxOffY = body.gfxOffY,
            Wet = body.wet,
            HoneyWet = body.honeyWet,
            Merman = body.merman,
            Trident = body.trident,
            LavaWet = body.lavaWet,
            ShimmerWet = body.shimmerWet,
            Shimmering = body.shimmering,
            VortexDebuff = body.vortexDebuff,
            DownDash = body.isPerformingJump_DownDash,
            PortalPhysics = body.PortalPhysicsEnabled,
        };
    }

    internal static class CompanionMotionForecast
    {
        // Vanilla scales gravity from the body's top in world pixels. A
        // later launch may start in a different band than the current feet.
        internal static float Altitude(float topY)
        {
            float worldSize = (float)Main.maxTilesX / 4200f;
            worldSize *= worldSize;
            float altitude = (float)((double)(topY / 16f - (60f + 10f * worldSize)) / (Main.worldSurface / (Main.remixWorld ? 1.0 : 6.0)));
            if (Main.remixWorld) { if ((double)altitude < 0.1) altitude = 0.1f; }
            else if ((double)altitude < 0.25) altitude = 0.25f;
            if (altitude > 1f) altitude = 1f;
            return altitude;
        }

        // A failed step can require substepping or a missing network section.
        // grounded 用产品接缝 CompanionNativeContact.Move 的同一套落地判定（请求的下落被地形挡住，
        // 或斜坡碰撞把身体沿坡面抬起且剩余速度很小），不由调用方自己猜。
        internal static bool Step(in CompanionMotionBody body, in CompanionMotionInput input, ref CompanionMotionState state,
            out bool substepped, out bool grounded) =>
            TryStep(body, input, ref state, out substepped, out grounded, out _);

        internal static bool TryStep(in CompanionMotionBody body, in CompanionMotionInput input, ref CompanionMotionState state,
            out bool substepped, out bool grounded, out Point? missing)
        {
            missing = null;
            var pos = state.Position;
            var vel = state.Velocity;
            int gravDir = body.GravDir >= 0f ? 1 : -1;
            substepped = false;
            grounded = false;

            // 帧初重算重力与下落上限：先按上一帧液体状态选基准，再按帧初位置的海拔缩放
            // （Player.cs 24543-24616 与 24846-24868）。沿用上一帧的值会在海拔变化的那一帧算错，
            // 实测会让连续推演差出 3 像素。液体分支里改 jumpHeight/jumpSpeed 的部分这里没有重算。
            float gravity = Player.defaultGravity;
            float maxFall = body.PortalPhysics ? 35f : 10f;
            if (!body.Shimmering && body.Wet && body.DownDash)
            {
                gravity *= 0.85f;
                maxFall *= 0.85f;
            }
            else if (body.ShimmerWet || body.Shimmering)
            {
                if (body.Shimmering) { gravity *= 0.9f; maxFall *= 0.9f; }
                else gravity = 0.15f;
            }
            else if (body.Wet)
            {
                if (body.HoneyWet) { gravity = 0.1f; maxFall = 3f; }
                else if (body.Merman) { gravity = 0.3f; maxFall = 7f; }
                else if (body.Trident && !body.LavaWet) { gravity = input.Up ? 0.1f : 0.25f; maxFall = input.Up ? 2f : 6f; }
                else { gravity = 0.2f; maxFall = 5f; }
            }
            if (body.VortexDebuff) gravity = 0f;
            maxFall += 0.01f;
            float altitude = Altitude(pos.Y);
            gravity *= altitude;
            // Player.Update resets the top-left tile row before movement.
            // Passing out of low gravity resumes accumulation from the last
            // reset, without clearing the entire flight or restarting at replan.
            if (vel.Y == 0f || state.Jump > 0 || (double)altitude < .8)
                state.FallStart = (int)(pos.Y / 16f);

            // HorizontalMovement：朴素情形（无坐骑、无风、无矿车、无冲刺）。
            if (input.Left && vel.X > -body.MaxRun)
            {
                if (vel.X > body.RunSlow) vel.X -= body.RunSlow;
                vel.X -= body.RunAcc;
            }
            else if (input.Left && vel.X > -body.AccRun && body.DashDelay >= 0)
            {
                if (vel.Y == 0f)
                {
                    if (vel.X > body.RunSlow) vel.X -= body.RunSlow;
                    vel.X -= body.RunAcc * 0.2f;
                }
            }
            else if (input.Right && vel.X < body.MaxRun)
            {
                if (vel.X < -body.RunSlow) vel.X += body.RunSlow;
                vel.X += body.RunAcc;
            }
            else if (input.Right && vel.X < body.AccRun && body.DashDelay >= 0)
            {
                if (vel.Y == 0f)
                {
                    if (vel.X < -body.RunSlow) vel.X += body.RunSlow;
                    vel.X += body.RunAcc * 0.2f;
                }
            }
            else if (vel.Y == 0f)
            {
                if (vel.X > body.RunSlow) vel.X -= body.RunSlow;
                else if (vel.X < -body.RunSlow) vel.X += body.RunSlow;
                else vel.X = 0f;
            }
            else
            {
                if (vel.X > body.RunSlow * 0.5f) vel.X -= body.RunSlow * 0.5f;
                else if (vel.X < -body.RunSlow * 0.5f) vel.X += body.RunSlow * 0.5f;
                else vel.X = 0f;
            }

            // JumpMovement：按住期间每帧把上升速度钉回起跳速度并消耗 jump 计数；起跳要求上一帧没按跳。
            if (input.Jump)
            {
                if (state.Jump > 0)
                {
                    if (vel.Y == 0f) state.Jump = 0;
                    else { vel.Y = -body.JumpSpeed * gravDir; state.Jump--; }
                }
                else if ((body.Sliding || vel.Y == 0f) && state.ReleaseJump)
                {
                    if (vel.Y == 0f || body.Sliding)
                    {
                        vel.Y = -body.JumpSpeed * gravDir;
                        state.Jump = body.JumpHeight;
                    }
                }
                state.ReleaseJump = false;
            }
            else
            {
                state.Jump = 0;
                state.ReleaseJump = true;
            }

            // 重力与下落钳制。
            vel.Y += gravity * gravDir;
            if (vel.Y * gravDir > maxFall) vel.Y = maxFall * gravDir;

            // Player.StickyMovement runs after gravity and before DryCollision.
            // Cobweb cancels the held jump, honey only slows the body.
            if (body.InStickyContact(pos))
            {
                state.FallStart = (int)(pos.Y / 16f);
                if (body.Web) state.Jump = 0;
                if (body.StickyMount)
                {
                    vel *= .5f;
                    if (vel.LengthSquared() < .0025f * .0025f) vel = vel.SafeNormalize(Vector2.Zero) * .0025f;
                }
                else
                {
                    vel.X = MathHelper.Clamp(vel.X, -1, 1) * (Math.Abs(vel.X) > .75f ? .85f : .6f);
                    float vertical = MathHelper.Clamp(vel.Y * gravDir, -5, 1);
                    vel.Y = vertical * gravDir * (vertical < 0 ? .96f : .3f);
                }
            }

            // Check the actual sweep, including StepUp / StepDown neighbors,
            // before touching vanilla collision. Allocated tiles can lack an ACK.
            if (Main.netMode == 1)
            {
                missing = CompanionNativeContact.FirstUnknownFootprint(body.Width, body.Height, pos, vel);
                if (missing.HasValue) return false;
            }

            // 原版 Collision 的这些静态函数会改临时状态，推算前后保存还原。
            using (CompanionCollisionScope.Save())
            {
                // SlopeDownMovement。
                Vector4 down = Collision.WalkDownSlope(pos, vel, body.Width, body.Height, gravity * gravDir);
                pos = new Vector2(down.X, down.Y);
                vel = new Vector2(down.Z, down.W);

                // Update 里的 StepDown / StepUp（在 DryCollision 之前）。
                float stepSpeed = body.StepSpeed, gfxOffY = body.GfxOffY;
                if (vel.Y == gravity && !body.IsRidingTracks)
                    Collision.StepDown(ref pos, ref vel, body.Width, body.Height, ref stepSpeed, ref gfxOffY, gravDir, body.WaterWalk);
                if (gravDir == -1)
                {
                    if ((body.Carpet != -1 || vel.Y <= gravity) && !input.Up)
                        Collision.StepUp(ref pos, ref vel, body.Width, body.Height, ref stepSpeed, ref gfxOffY, gravDir, input.Up);
                }
                else if ((body.Carpet != -1 || vel.Y >= gravity) && !input.Down && !body.IsRidingTracks && body.Grapple == -1)
                {
                    Collision.StepUp(ref pos, ref vel, body.Width, body.Height, ref stepSpeed, ref gfxOffY, gravDir, input.Up);
                }

                // DryCollision：朴素情形走单次扫掠；超过 val 时原版分片，这里不覆盖。
                float val = 16f;
                val = Math.Min(val, body.Width - 0.5f);
                val = Math.Min(val, body.Height - 0.5f);
                if (vel.Length() > val)
                {
                    substepped = true;
                    state.Position = pos;
                    state.Velocity = vel;
                    return false;
                }
                float requested = vel.Y;
                Vector2 actual = TileCollision(pos, vel, body.Width, body.Height, input.Down || gravDir < 0, gravDir < 0, gravDir, body.OnTrack);
                // Down releases the platform. The dry body can catch a water
                // surface only after that release, using the same contact as observation.
                if (body.WaterWalk && !body.Wet && gravDir > 0 && actual.Y > 0)
                    actual = CompanionNativeContact.WaterStep(pos, actual, body.Width, body.Height, input.Down, out _);
                if (Collision.up && gravDir == 1) state.Jump = 0;
                // 落地判定（与 CompanionNativeContact.Move 同一套）：请求的下落被地形挡住。
                bool clipped = requested * gravDir > 0f && actual.Y * gravDir < requested * gravDir;
                vel = actual;
                Vector2 advanced = pos + actual;
                pos = advanced;

                // SlopingCollision。
                if (input.Down || body.Grapple >= 0 || gravDir == -1) state.StairFall = true;
                Vector4 slope = Collision.SlopeCollision(pos, vel, body.Width, body.Height, gravity, state.StairFall);
                if (Collision.stairFall) state.StairFall = true;
                else if (!input.Down && gravDir > 0) state.StairFall = false;
                pos = new Vector2(slope.X, slope.Y);
                vel = new Vector2(slope.Z, slope.W);
                if (gravDir < 0 && vel.Y == .0101f) vel.Y = 0f;

                // 斜坡上被抬起来、且剩余速度很小，同样算落地。
                bool slopeGround = requested * gravDir >= 0f && (pos.Y - advanced.Y) * gravDir < -0.001f &&
                    slope.W * gravDir <= 0.0101f;
                grounded = clipped || slopeGround;

                // Opposite-side collision ends the jump, not the fall.
                if (gravDir == 1 ? Collision.up : Collision.down)
                {
                    vel.Y = 0.01f * gravDir;
                    if (!body.Merman) state.Jump = 0;
                }
            }

            state.Position = pos;
            state.Velocity = vel;
            return true;
        }

        // 与 Player.TileCollision 相同的参数形状（含轨道时的身高修正与 hoik 判定）。
        private static Vector2 TileCollision(Vector2 pos, Vector2 vel, int width, int height, bool fallThrough,
            bool ignorePlats, int gravDir, bool onTrack)
        {
            int num = height;
            if (onTrack) num -= 10;
            bool small = width <= 16 || num <= 16;
            return Collision.TileCollision(pos, vel, width, num, fallThrough, ignorePlats, gravDir,
                ignoreDoors: false, ignoreAetheriumPlatforms: false, !small);
        }
    }
}
