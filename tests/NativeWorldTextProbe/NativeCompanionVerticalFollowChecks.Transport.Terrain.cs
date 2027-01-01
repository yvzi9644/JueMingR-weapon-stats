using System;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeCompanionVerticalFollowChecks
    {
        // Falling through water builds real downward speed before the
        // first grip. The next column snaps the head just two pixels above
        // its next link. A stationary switch cannot cover this transition.
        private static bool MovingTransfer(object host, object profiles, Player human, bool restricted)
        {
            const int floor = 76, first = 84, bottom = 104;
            float start = RoomX(60) + 6;
            try
            {
                if (restricted) PublishZone(host, 61, first + 1, 61, first + 1, "Interact");
                using (var run = new Scenario(host, profiles, human, "shift-" + restricted, start, floor, () =>
                {
                    Fill(55, 65, floor, TileID.Stone);
                    Fill(45, 100, bottom, TileID.Stone);
                    for (int row = floor - 6; row < bottom; row++)
                    {
                        for (int x = 48; x <= 90; x++) Main.tile[x, row].liquid = byte.MaxValue;
                        if (row >= first) Fill(60, 61, row, TileID.Rope);
                    }
                }))
                {
                    var body = run.Body;
                    for (int x = 58; x <= 62; x++) Main.tile[x, floor].active(false);
                    human.Bottom = new Vector2(start, bottom * 16);
                    int Head() => (int)(body.position.Y - 8) / 16;
                    for (int tick = 0; tick < 180 && Head() < first; tick++) run.StepOwner(Vector2.Zero);
                    int from = Head();
                    float speed = body.velocity.Y;
                    bool approach = body.wet && !body.pulley && from == first && speed > 2 &&
                        Math.Abs(body.Center.X - start) < 1;
                    human.Bottom = new Vector2(RoomX(74), bottom * 16);
                    run.StepOwner(Vector2.Zero);
                    int col = (int)body.Center.X / 16;
                    Console.WriteLine($"NAV transport moving transfer restricted={restricted} from={from} speed={speed} approach={approach} col={col} head={Head()} down={body.controlDown} right={body.controlRight} jump={body.controlJump} attached={body.pulley} feet={body.Bottom}");
                    return approach && !body.controlJump && body.pulley && body.controlDown &&
                        (restricted ? col == 60 : col == 61 && body.controlRight && Head() >= first + 1);
                }
            }
            finally { PublishZone(host, 0, 0, 0, 0, "None"); }
        }

        private static bool DescendRope(object host, object profiles, Player human, bool restricted)
        {
            const int floor = 95, limit = 84;
            try
            {
                using (var run = new Scenario(host, profiles, human, "rope-down-" + restricted, RoomX(60), floor, () =>
                {
                    Fill(44, 101, floor, TileID.Stone);
                    Fill(54, 80, 70, TileID.Platforms);
                    for (int row = 66; row < floor; row++) Fill(60, 60, row, TileID.Rope);
                }))
                {
                    var body = run.Body;
                    int Head() => (int)(body.position.Y - 8) / 16;
                    human.Bottom = new Vector2(RoomX(60), 70 * 16);
                    for (int i = 0; i < 190 && !(body.pulley && Head() <= 76); i++)
                        run.StepOwner(Vector2.Zero);
                    if (!body.pulley || Head() > 76) return false;
                    // Mark only after a real ascent. Leave enough column
                    // to build speed before braking for the protected link.
                    if (restricted) PublishZone(host, 60, limit, 60, limit, "Interact");
                    human.Bottom = new Vector2(RoomX(60), floor * 16);
                    int down = 0, deepest = Head();
                    float peak = 0;
                    for (int t = 0; t < 140; t++)
                    {
                        run.StepOwner(Vector2.Zero);
                        if (!body.pulley) break;
                        if (body.controlDown) down++;
                        deepest = Math.Max(deepest, Head());
                        peak = Math.Max(body.velocity.Y, peak);
                    }
                    Console.WriteLine($"NAV transport rope descent restricted={restricted} down={down} peak={peak} deepest={deepest} attached={body.pulley} v={body.velocity}");
                    return down > 4 && peak > 1 && (restricted ? deepest < limit &&
                        (!body.pulley || Math.Abs(body.velocity.Y) < .1f) : deepest >= limit + 3);
                }
            }
            finally { PublishZone(host, 0, 0, 0, 0, "None"); }
        }

        // No flippers and no rope command. The ordinary submerged Up key
        // itself calls FindPulley. Off-centre starts distinguish a safe
        // vertical input from the side displacement of the actual snap.
        private static bool AutomaticPulley(object host, object profiles, Player human, string mask, bool transfer)
        {
            const int floor = 95, row = floor - 4;
            float start = RoomX(60) + (transfer ? 6 : -2.5f);
            bool restricted = mask == "Move" || mask == "Interact";
            try
            {
                int x = transfer ? 61 : 60;
                if (mask == "Move") PublishZone(host, x + 1, row + 2, x + 1, row + 2, mask);
                else if (mask == "Interact") PublishZone(host, x, row, x, row, mask);
                using (var run = new Scenario(host, profiles, human, "wet-" + mask + (transfer ? "-side" : ""), start, floor, () =>
                {
                    Fill(44, 101, floor, TileID.Stone);
                    for (int y = floor - 18; y < floor; y++)
                        for (int col = 44; col <= 100; col++) Main.tile[col, y].liquid = byte.MaxValue;
                    Fill(54, 80, floor - 12, TileID.Platforms);
                    if (mask != "NoRope") Fill(60, x, row, TileID.Rope);
                }))
                {
                    var body = run.Body;
                    Require(body.wet && !body.pulley && !body.accFlipper && Math.Abs(body.Center.X - start) < .1f,
                        "ordinary swimming inputs start at the known head cell without a native grip");
                    human.Bottom = new Vector2(start, (floor - 12) * 16);
                    bool up = false;
                    for (int i = 0; i < 115 && !body.pulley; i++)
                    {
                        run.StepOwner(Vector2.Zero);
                        up |= body.controlUp;
                    }
                    bool attached = body.pulley;
                    float before = body.Center.X;
                    if (transfer)
                    {
                        human.Bottom = new Vector2(RoomX(74), (floor - 12) * 16);
                        run.StepOwner(Vector2.Zero);
                    }
                    float shift = body.Center.X - before;
                    Console.WriteLine($"NAV transport wet mask={mask} side={transfer} up={up} attached={attached} jump={body.controlJump} shift={shift} feet={body.Bottom}");
                    if (transfer) return attached && !body.pulley && body.controlJump && (restricted ? shift < 2 : shift > 6);
                    if (mask == "NoRope") return up && !attached;
                    return restricted ? !attached && Math.Abs(body.Center.X - start) < 1 : attached && up;
                }
            }
            finally { PublishZone(host, 0, 0, 0, 0, "None"); }
        }

        private static bool FollowMountBank(object host, object profiles, Player human, bool skates)
        {
            const int floor = 95;
            int upper = floor - (skates ? 21 : 8);
            int bank = skates ? 81 : 64;
            int type = skates ? MountID.RollerSkates : MountID.Slime;
            using (var run = new Scenario(host, profiles, human, "bank-" + type, RoomX(60), floor, () =>
            {
                Fill(34, 119, floor, TileID.Stone);
                for (int y = upper; y < floor; y++) Fill(bank, 119, y, TileID.Stone);
            }, skates ? Starboard : 0))
            {
                var body = run.Body;
                var source = body.miscEquips[3] = new Item(skates ? ItemID.RollerSkatesBlueMountItem : ItemID.SlimySaddle);
                for (int i = 0; i < 10; i++) run.StepOwner(Vector2.Zero);
                if (skates)
                {
                    // Let flat pursuit select and actually equip the skates
                    // before the owner reaches the high platform.
                    human.Bottom = new Vector2(RoomX(bank - 1), floor * 16);
                    for (int t = 0; t < 30 && !body.mount.Active; t++) run.StepOwner(Vector2.Zero);
                }
                bool equippedBefore = body.mount.Active && body.mount.Type == type;
                human.Bottom = new Vector2(RoomX(bank + 8), upper * 16);
                bool jump = false, landed = false, wing = false, lost = false;
                int mounted = 0;
                for (int tick = 0; tick < 360; tick++)
                {
                    bool riding = body.mount.Active && body.mount.Type == type;
                    float before = body.wingTime;
                    run.StepOwner(Vector2.Zero);
                    if (body.mount.Active && body.mount.Type == type)
                    {
                        mounted++;
                        jump |= body.controlJump && body.velocity.Y < -1;
                        wing |= riding && body.controlJump && body.wingsLogic > 0 && body.wingTime < before && body.velocity.Y < 0;
                    }
                    else if (skates && body.Bottom.Y > upper * 16 + 1) lost = true;
                    if (!body.mount.Active && body.Center.X > RoomX(bank + 2) && OnFloor(body, upper))
                    { landed = true; break; }
                }
                Console.WriteLine($"NAV transport bank={type} before={equippedBefore} mounted={mounted} jump={jump} wing={wing} lost={lost} landed={landed} feet={body.Bottom}");
                return mounted > 0 && jump && landed && ReferenceEquals(source, body.miscEquips[3]) &&
                    (skates ? equippedBefore && wing && !lost : !wing);
            }
        }

        private static bool FollowSwimmer(object host, object profiles, Player human, int accessory)
        {
            const int floor = 95, surface = 76;
            using (var run = new Scenario(host, profiles, human, "swim-" + accessory, RoomX(60), floor, () =>
            {
                Fill(44, 102, floor, TileID.Stone);
                for (int y = surface; y < floor; y++)
                {
                    Fill(68, 102, y, TileID.Stone);
                    for (int x = 44; x < 68; x++) Main.tile[x, y].liquid = byte.MaxValue;
                }
            }, accessory))
            {
                human.Bottom = new Vector2(RoomX(76), surface * 16);
                var body = run.Body;
                bool mermaid = false, dry = false, pressed = false;
                int strokes = 0;
                for (int tick = 0; tick < 300; tick++)
                {
                    run.StepOwner(Vector2.Zero);
                    mermaid |= body.merman && body.accFlipper && body.wet;
                    bool swimming = body.wet && body.accFlipper && body.controlJump;
                    if (swimming && !pressed) strokes++;
                    pressed = swimming;
                    if (!body.wet && !body.merman && body.Center.X > RoomX(69) && OnFloor(body, surface))
                    { dry = true; break; }
                }
                Console.WriteLine($"NAV transport swim accessory={accessory} form={mermaid} strokes={strokes} dry={dry} feet={body.Bottom}");
                if (accessory == 0) return !dry && !mermaid && strokes == 0 && body.Bottom.Y > (floor - 8) * 16;
                return dry && (accessory == ItemID.NeptunesShell ? mermaid && strokes > 0 : !mermaid && strokes > 1);
            }
        }

        private static bool FollowRope(object host, object profiles, Player human, bool shortWings = false, bool tall = false)
        {
            const int floor = 95;
            int upper = tall ? 65 : 80;
            string profile = (shortWings ? "rope-wing" : "rope-run") + (tall ? "-tall" : "");
            using (var run = new Scenario(host, profiles, human, profile, RoomX(60), floor, () =>
            {
                Fill(44, 102, floor, TileID.Stone);
                Fill(64, 110, upper, TileID.Stone);
                for (int y = upper - 4; y < floor; y++) Fill(62, 62, y, TileID.Rope);
            }, accessory: shortWings ? ItemID.CreativeWings : 0))
            {
                human.Bottom = new Vector2(RoomX(73), upper * 16);
                var body = run.Body;
                if (shortWings) Require(body.wingTimeMax == 25 && body.wingTime > 0, "the rope trial starts with actual short-wing power");
                int frames = 0;
                bool landed = false, powered = false;
                // Doubling the climb adds another rope section and its
                // airborne exit. Keep the original 15-tile deadline intact.
                for (int tick = 0; tick < (tall ? 360 : 240); tick++)
                {
                    run.StepOwner(Vector2.Zero);
                    if (body.pulley) frames++;
                    powered |= body.velocity.Y < 0 && body.wingTime < body.wingTimeMax;
                    if (!body.pulley && OnFloor(body, upper) && body.Center.X > RoomX(65)) { landed = true; break; }
                }
                Console.WriteLine($"NAV transport rope frames={frames} landed={landed} feet={body.Bottom} shortWings={shortWings} rise={floor - upper}");
                // At 15 tiles the native wings can land without a pulley.
                // The original unequipped climb and both tall climbs need it.
                return landed && (frames > 4 || shortWings && !tall && powered);
            }
        }

        private static bool FollowTunnel(object host, object profiles, Player human)
        {
            const int floor = 95;
            using (var run = new Scenario(host, profiles, human, "tunnel-run", RoomX(60), floor, () =>
            {
                Fill(44, 105, floor, TileID.Stone);
                for (int y = floor - 12; y < floor - 1; y++) Fill(63, 75, y, TileID.Stone);
            }))
            {
                var body = run.Body;
                body.miscEquips[3] = new Item(ItemID.RatMountItem);
                for (int i = 0; i < 10; i++) run.StepOwner(Vector2.Zero);
                human.Bottom = new Vector2(RoomX(86), floor * 16);
                int rat = 0;
                bool normal = false;
                for (int tick = 0; tick < 240; tick++)
                {
                    run.StepOwner(Vector2.Zero);
                    if (body.Center.X > RoomX(63) && body.Center.X < RoomX(75))
                    {
                        Require(body.mount.Type == MountID.Rat && body.height == 14 && body.width == 14 && body.noItems,
                            "only a native rat can fit the narrow tunnel and the hand remains unavailable");
                        rat++;
                    }
                    if (body.Center.X > RoomX(77) && !body.mount.Active && body.height == 42)
                    { normal = true; break; }
                }
                Console.WriteLine($"NAV transport tunnel rat={rat} normal={normal} feet={body.Bottom} mount={body.mount.Type}");
                return rat > 5 && normal;
            }
        }

        private static bool FollowRail(object host, object profiles, Player human, bool swap, bool elevated = false, bool turn = false)
        {
            const int floor = 95;
            bool dedicated = Main.dedServ;
            try { Main.dedServ = true; Minecart.Initialize(); }
            finally { Main.dedServ = dedicated; }
            using (var run = new Scenario(host, profiles, human, "rail-" + (turn ? "return" : elevated ? "high" : swap.ToString()), RoomX(60), floor, () =>
            {
                Fill(44, elevated ? 79 : 110, floor, TileID.Stone);
                if (elevated)
                {
                    Fill(80, 89, floor + 7, TileID.Stone);
                    Fill(90, 110, floor, TileID.Stone);
                }
                for (int x = 62; x <= 84; x++) Minecart.PlaceTrack(Main.tile[x, floor - 2], 0);
                for (int x = 62; x <= 84; x++) Minecart.FrameTrack(x, floor - 2, pound: false, mute: true);
            }, swap || elevated ? 0 : Starboard))
            {
                var body = run.Body;
                var state = Get(run.Actor, "Mobility");
                human.Bottom = new Vector2(RoomX(elevated ? 97 : 94), floor * 16);
                bool cast = false, exit = false;
                bool overGap = false, stopped = false, reverse = false, resumed = false;
                int ride = 0;
                for (int tick = 0; tick < (elevated ? 540 : 270); tick++)
                {
                    if (GetOptional(state, "Hook") is Projectile hook && hook.active && hook.type == ProjectileID.TrackHook)
                    {
                        if (!cast && swap) body.miscEquips[2] = new Item(ItemID.DiggingMoleMinecart);
                        cast = true;
                        int previous = Main.ProjectileUpdateLoopIndex;
                        try { Main.ProjectileUpdateLoopIndex = hook.whoAmI; hook.Update(hook.whoAmI); }
                        finally { Main.ProjectileUpdateLoopIndex = previous; }
                    }
                    run.StepOwner(Vector2.Zero);
                    Require(body.mount.Type != MountID.DiggingMoleMinecart, "slot change cannot authorize automatic digging");
                    if (body.mount.Cart && body.onTrack && body.velocity.X > 0) ride++;
                    if (elevated)
                    {
                        overGap |= body.mount.Cart && body.onTrack && body.Center.X > RoomX(81);
                        stopped |= overGap && body.mount.Cart && Math.Abs(body.velocity.X) <= .4f;
                        reverse |= stopped && body.mount.Cart && body.velocity.X < -.1f;
                        if (turn && reverse) human.Bottom = new Vector2(RoomX(48), floor * 16);
                        resumed |= reverse && body.mount.Cart && body.Center.X < RoomX(75);
                        if (overGap && !body.mount.Active)
                        {
                            if (!reverse || body.Left.X >= 80 * 16 || body.Bottom.Y > floor * 16 + 1) break;
                            if (OnFloor(body, floor)) { exit = true; break; }
                        }
                        continue;
                    }
                    if (!body.mount.Cart && body.Center.X > RoomX(85) && OnFloor(body, floor)) { exit = true; break; }
                }
                Console.WriteLine($"NAV transport rail high={elevated} turn={turn} gap={overGap} stopped={stopped} reverse={reverse} resumed={resumed} swap={swap} cast={cast} ride={ride} exit={exit} feet={body.Bottom} v={body.velocity} action={Get(state, "Action")}/{Get(state, "Result")}");
                if (elevated) return cast && overGap && stopped && reverse && exit && (!turn || resumed);
                return cast && (swap ? ride == 0 : ride > 5 && exit);
            }
        }
    }
}
