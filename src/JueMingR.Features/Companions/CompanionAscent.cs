using System;

namespace JueMingR.Features.Companions
{
    // Grid, speed and distance use world pixels except for integer tile bounds.
    // An observation has no behavior or equipment identity and carries no writable world.
    public struct AscentBody
    {
        public float X, Y, Vx, Vy, GoalX, GoalY, GroundY, Radius;
        public int Width, Height, RestHeight;
        public bool AirStart, Ground, Contact, Dismount, Mounted, Release, Jumping, CanFly, Hover;
        public float JumpRise, Lift, Speed, Acceleration, Brake, Fuel, LiftDuration, HoverAccel;
    }

    public enum AscentPhase
    {
        Other,
        Pending,
        Land,
        Unboard,
        Approach,
        Lift,
        Receive,
        Brake,
        Rest,
        Retire,
        FreeLift
    }

    public struct AscentStep
    {
        public AscentPhase Phase;
        public int Axis, Vertical;
        public bool Jump, Exit;
    }

    public sealed class CompanionAscent
    {
        // These masks are reused for a bounded column profile of one local rise.
        // Unknown, danger and solids are not interchangeable. Column rows grow down.
        const int Width = 96;
        readonly uint[] wall = new uint[Width], support = new uint[Width], unknown = new uint[Width];
        bool full, changed, surveyed;
        public int Left { get; private set; }
        public int Right { get; private set; }
        public int Top { get; private set; }
        public int Bottom { get; private set; }
        public bool Active { get; private set; }
        public bool Locked { get; private set; }
        public int Revision { get; private set; }
        public float Entry { get; private set; }
        public float Floor { get; private set; }
        public float Dock { get; private set; }
        public bool Direct { get; private set; }
        public int MissingX { get; private set; } = -1;
        public int MissingY { get; private set; }
        public AscentPhase Current { get; private set; }

        AscentBody b;
        float origin;
        bool selected, departed, received, airStart;
        static int Col(float x) => (int)Math.Floor(x / 16);
        static float Abs(float x) => Math.Abs(x);
        public float DockY { get; private set; }
        public bool Paused { get; private set; }

        // The controller owns the physical handoff. Clearing a failed geometry
        // proof here grants no permission to drop, change action or resume input.
        public void Reset()
        {
            Paused = Locked = Active = selected = departed = received = surveyed = false;
            Current = AscentPhase.Other;
            MissingX = MissingY = barrierX = -1;
        }

        public void Pause()
        {
            if (Active)
                Paused = true;
        }

        // Every admission is a bounded dry ascent between two known flat elevations.
        // Unsupported media never become a second action while a route is outstanding.
        public bool Begin(AscentBody now)
        {
            full = false;
            if (Active && (b.GoalY != now.GoalY || Col(now.GoalX) <= Left || Col(now.GoalX) >= Right))
            {
                Reset();
                return false;
            }

            b = now;
            if (!Active)
            {
                if (b.Width <= 0 || b.Height <= 0 || b.RestHeight <= 0 || b.Height > 96 || b.RestHeight > 96)
                    return false;
                if (!b.Ground && !(b.Hover && b.GroundY >= b.Y))
                    return false;
                // Confirmed sustained rest in air can start a receiving
                // leg. No support is invented below it. Only the true upper
                // shelf may receive it; there is no walk or drop fallback.
                airStart = b.AirStart && b.Hover && !b.Ground && b.Y <= b.GoalY && b.GoalY - b.Y <= b.Height;
                float h = airStart ? 0 : b.GroundY - b.GoalY;
                if (!airStart && (h < 16 || h > 16 * 20 || b.GroundY % 16 != 0) || b.GoalY % 16 != 0 || Abs(b.X - b.GoalX) > 16 * 48)
                    return false;
                // One ordinary jump and small changes in floor height already
                // have a live step forecast. Do not cache a second route for
                // them or assume a slope is the nearest flat launch surface.
                if (!airStart && (h <= b.JumpRise || b.Ground && Abs(b.Y - b.GroundY) > .1f))
                    return false;
                int margin = Math.Min(Width / 2, Math.Max(3, (int)(2 * h / 16)));
                int lo = Col(Math.Min(b.GoalX, b.X)), hi = Col(Math.Max(b.GoalX, b.X));
                int free = Width - (hi - lo + 1);
                int extra = Math.Min(margin, free - 4);
                Left = lo - (b.GoalX < b.X ? extra : 4);
                Right = hi + (b.GoalX < b.X ? 4 : extra);
                Bottom = Col(airStart ? b.GoalY : b.GroundY);
                Top = Col(b.GoalY) - 8;
                Floor = b.GroundY;
                origin = b.X;
                Entry = b.X;
                Dock = b.GoalX;
                selected = departed = received = Direct = false;
                Active = true;
                barrierX = -1;
                Revision++;
            }

            // A temporary emergency leaves the chosen receiver intact. An
            // existing passage needs a fresh sweep, not another full search
            // that could strand the rider until the next capture slot.
            full = !surveyed || Paused && !selected;
            changed = false;
            DockY = b.GoalY;
            // Reuse the received profile after an obstacle change. Only
            // refresh the old barrier, live runway and current braking sweep.
            // A full scan on each retirement would bypass route cooldown.
            int here = Col(b.X), next = Col(b.X + b.Vx + Drift(b.Vx, b.Brake));
            sweepLeft = Math.Min(here, next) - 1;
            sweepRight = Math.Max(here, next) + 1;
            sweepColumn = Paused || !received && (departed || Abs(b.X - Entry) < b.Width || b.Hover || Direct && Range());
            return true;
        }

        // Bulk scans share one full capture across the team. During transit
        // refresh swept cells, current floor, receiving support and the contact
        // that rejected a shorter corridor. No world-sized copy per ability.
        public bool Full => full;
        public bool Selected => selected;

        public AscentStep AwaitTurn()
        {
            // Leave Current intact: a pending recheck still needs its original
            // air-to-ground handoff once capture resumes.
            return new AscentStep
            {
                Phase = AscentPhase.Pending
            };
        }

        int barrierX = -1, barrierY, sweepLeft, sweepRight;
        bool testingShorter, sweepColumn;
        public uint Required(int x)
        {
            if (full)
                return uint.MaxValue;
            uint bits = 0;
            int goal = Col(b.GoalY) - Top;
            if (x == MissingX)
                bits |= 1u << (MissingY - Top);
            if (x == barrierX)
                bits |= 1u << (barrierY - Top);
            if (Abs(x - Col(b.GoalX)) <= 1)
                bits |= 1u << goal;
            if (Paused && selected)
            {
                // Refresh the whole receiving strip, including the support
                // and clearance above the rim, without copying other decks.
                float first = Math.Min(b.X, Math.Min(Dock, b.GoalX));
                float last = Math.Max(b.X, Math.Max(Dock, b.GoalX));
                if (x >= Col(first - b.Width * .5f) && x <= Col(last + b.Width * .5f))
                {
                    int rows = (b.Height + 15) / 16 + 2;
                    bits |= ((1u << (rows + 1)) - 1) << (goal - rows);
                }
            }
            if (Direct && !received)
            {
                // Do not enter a newly closed crossing while still climbing.
                int lo = Col(Math.Min(b.X, b.GoalX) - b.Width * .5f);
                int hi = Col(Math.Max(b.X, b.GoalX) + b.Width * .5f);
                int height = (b.Height + 15) / 16;
                if (x >= lo && x <= hi)
                    bits |= ((1u << height) - 1) << (goal - height);
            }

            // A landing or takeoff revalidates the entire local vertical sweep.
            if (x >= sweepLeft && x <= sweepRight)
            {
                if (sweepColumn)
                    bits = uint.MaxValue;
                else
                {
                    int first = Math.Max(0, Col(b.Y - b.Height - Abs(b.Vy)) - Top);
                    int last = Col(b.Y + Abs(b.Vy)) - Top;
                    if (first <= last && first <= Bottom - Top)
                        bits |= ((1u << (Math.Min(last, Bottom - Top) - first + 1)) - 1) << first;
                }
            }

            return bits;
        }

        public void Column(int x, uint mask, uint hard, uint holds, uint missing)
        {
            int k = x - Left;
            if (selected && (((wall[k] ^ hard) | (support[k] ^ holds) | (unknown[k] ^ missing)) & mask) != 0)
                changed = true;
            wall[k] = (wall[k] & ~mask) | (hard & mask);
            support[k] = (support[k] & ~mask) | (holds & mask);
            unknown[k] = (unknown[k] & ~mask) | (missing & mask);
        }

        bool Strip(float x, float to, float y, float y2)
        {
            int first = Col(Math.Min(x, to) - b.Width * .5f);
            int last = Col(Math.Max(x, to) + b.Width * .5f - .001f);
            int row = Col(y), end = Col(y2 - .001f);
            if (first < Left || last > Right || row < Top || end > Bottom)
                return false;
            uint mask = ((1u << (end - row + 1)) - 1) << (row - Top);
            for (int i = first; i <= last; i++)
            {
                uint bits = unknown[i - Left] & mask;
                if (bits != 0)
                {
                    MissingX = i;
                    MissingY = Top;
                    while ((bits & 1) == 0)
                    {
                        bits >>= 1;
                        MissingY++;
                    }

                    return false;
                }

                uint stop = wall[i - Left] & mask;
                if (stop != 0)
                {
                    if (testingShorter)
                    {
                        barrierX = i;
                        barrierY = Top;
                        while ((stop & 1) == 0)
                        {
                            stop >>= 1;
                            barrierY++;
                        }
                    }

                    return false;
                }
            }

            return true;
        }

        bool Shelf(float x, float to, float y)
        {
            int row = Col(y);
            if (row < Top || row > Bottom)
                return false;
            uint bit = 1u << (row - Top);
            for (int i = Col(Math.Min(x, to)); i <= Col(Math.Max(x, to)); i++)
            {
                if (i < Left || i > Right)
                    return false;
                if ((unknown[i - Left] & bit) != 0)
                {
                    MissingX = i;
                    MissingY = row;
                    return false;
                }

                if ((support[i - Left] & bit) == 0)
                    return false;
            }

            return true;
        }

        bool Linked(float x)
        {
            // A fit is not a launch. A finite jump chain needs actual intermediate supports.
            float current = Floor;
            for (int row = Bottom - 1; row >= Col(b.GoalY); --row)
            {
                if (!Shelf(x, x, row * 16))
                    continue;
                if (current - row * 16 > b.JumpRise)
                    return false;
                current = row * 16;
            }

            return current == b.GoalY;
        }

        bool Corridor(float x, int height)
        {
            return Strip(origin, x, Floor - height, Floor) && Shelf(origin, x, Floor) &&
                Strip(x, x, b.GoalY - height, Floor) &&
                Strip(x, b.GoalX, b.GoalY - height, b.GoalY) && Shelf(x, b.GoalX, b.GoalY);
        }

        bool Select()
        {
            // Find the nearest edge of continuous receiving support. Crossing a gap
            // requires a swept upper corridor, unblocked lift and a reachable approach.
            int toward = Math.Sign(b.GoalX - origin);
            float rim = b.GoalX;
            if (toward != 0)
            {
                for (int col = Col(b.GoalX) - toward; col >= Left && col <= Right; col -= toward)
                {
                    float at = col * 16 + 8;
                    if (!Shelf(at, at, b.GoalY))
                        break;
                    rim = at;
                    if ((origin - rim) * toward >= 0)
                        break;
                }
            }

            if (airStart)
            {
                // A continuous floor below the rider requires no gap crossing.
                // Keep the ordinary stand, braking or doorway approach intact.
                if (Shelf(origin, b.GoalX, b.GoalY)) return false;
                if (!Shelf(rim, b.GoalX, b.GoalY) || !Strip(b.X, b.GoalX, b.Y - b.Height, b.GoalY))
                    return false;
                Direct = selected = departed = Locked = true;
                Entry = b.X;
                Dock = rim;
                return true;
            }

            bool powered = b.Hover || b.CanFly && b.Lift >= Floor - b.GoalY;
            int shape = b.Hover ? b.Height : b.RestHeight;
            testingShorter = true;
            barrierX = -1;
            if (powered && toward != 0 && (rim - origin) * toward > 0 &&
                Strip(origin, b.GoalX, b.GoalY - shape - 32, b.GoalY) &&
                Strip(origin, origin, b.GoalY - shape, Floor) &&
                Strip(origin, rim - toward * (8 + b.Width * .5f), b.GoalY, Floor) &&
                (b.Hover || Shelf(origin, rim, Floor)))
            {
                testingShorter = false;
                Direct = true;
                Entry = origin;
                Dock = rim;
                selected = true;
                return true;
            }

            testingShorter = false;
            // Enumerate body-width openings, not a jump at every walking position.
            float cost = float.PositiveInfinity;
            for (int col = Left + 1; col <= Right; col++)
            {
                float x = 16 * col;
                if (!Corridor(x, b.RestHeight))
                    continue;
                if (!Linked(x) && !(b.CanFly && b.Lift >= Floor - b.GoalY))
                    continue;
                float length = Abs(origin - x) + Abs(x - b.GoalX);
                if (length >= cost)
                    continue;
                cost = length;
                Entry = Dock = x;
            }

            if (float.IsPositiveInfinity(cost))
                return false;
            Direct = false;
            selected = true;
            return true;
        }

        // Compare the first supported launch against actual current speed and fuel.
        // A direction change during the run must earn acceleration again.
        bool Range()
        {
            if (b.Hover)
                return true;
            if (!b.CanFly || b.Lift < Floor - b.GoalY)
                return false;
            float distance = 0, v = b.Vx * Math.Sign(Dock - b.X);
            for (int i = 0; i < b.LiftDuration && i < 96; i++)
            {
                v = Math.Min(b.Speed, v + b.Acceleration);
                distance += v;
            }

            return distance >= Abs(Dock - b.X);
        }

        static float Drift(float v, float decel)
        {
            float a = Math.Max(.025f, decel);
            int n = (int)(Abs(v) / a);
            return n * v - Math.Sign(v) * a * n * (n + 1) * .5f;
        }

        // The horizontal target is selected by this owner. Use the current body's
        // slowing distance even before reaching the transfer or dismount point.
        int Steer(float x, float radius)
        {
            float d = x - b.X;
            float tolerance = Math.Max(.5f, Math.Min(radius * .35f, b.Width * .25f));
            float drift = Drift(b.Vx, b.Brake);
            if (Abs(d - drift) <= tolerance)
                return 0;
            if (Abs(d) <= tolerance && Abs(b.Vx) <= b.Brake)
                return 0;
            return Math.Sign(d - drift);
        }

        // The surveyed diagonal ends beside the receiving shelf. A solid
        // rim blocks the rising head. Brake outside it until the feet clear,
        // then let Receive steer over the deck. Platforms allow ascent.
        int LiftAxis()
        {
            if (!Direct) return Steer(Entry, 1);
            int side = Math.Sign(Dock - Entry);
            if (side != 0 && (wall[Col(Dock) - Left] & 1u << (Col(b.GoalY) - Top)) != 0)
                return Steer(Dock - side * (8 + b.Width * .5f + 2), 1);
            return Steer(b.GoalX, b.Radius);
        }

        int Vertical(float target)
        {
            float d = target - b.Y;
            float coast = Drift(b.Vy, b.HoverAccel);
            if (Abs(d - coast) < 1f)
                return 0;
            return Math.Sign(d - coast);
        }

        AscentStep Emit(AscentPhase p, int move = 0, bool jump = false, int vertical = 0, bool exit = false)
        {
            Current = p;
            return new AscentStep
            {
                Phase = p,
                Axis = move,
                Jump = jump,
                Vertical = vertical,
                Exit = exit
            };
        }

        public AscentStep Decide()
        {
            if (!Active)
                return Emit(AscentPhase.Other);
            MissingX = MissingY = -1;
            surveyed = true;
            if (Paused)
            {
                Paused = false;
                if (selected && (changed || !Strip(b.X, b.X, b.Y - b.Height, b.Y) ||
                    (departed && !received && !b.Hover && !b.Jumping && b.Y > b.GoalY &&
                    (!b.CanFly || b.Fuel <= 0 || b.Lift < b.Y - b.GoalY))))
                {
                    Reset();
                    return Emit(AscentPhase.Retire);
                }
            }

            if (changed)
            {
                if (airStart)
                {
                    Reset();
                    return Emit(AscentPhase.Retire);
                }

                // Retire the segment, not authority over an already launched body.
                // Same floor remains a possible refuge only after a fresh sweep.
                selected = false;
                return Emit(AscentPhase.Retire);
            }

            if (!selected && Current == AscentPhase.Retire)
            {
                if (!b.Ground && !b.Hover)
                {
                    // Never invent another launch during a ballistic return.
                    return Emit(AscentPhase.Retire);
                }

                if (!Strip(b.X, b.X, b.Y - b.Height, Floor) || !Shelf(b.X, b.X, Floor))
                {
                    if (MissingX >= 0)
                    {
                        return Emit(AscentPhase.Pending);
                    }

                    Reset();
                    return Emit(AscentPhase.Retire);
                }

                origin = b.X;
                Entry = b.X;
                Dock = b.GoalX;
                Direct = departed = received = false;
                Revision++;
            }

            // A fully clear ascent into a continuous platform needs no
            // approach or change of shape. Expose its proof to the controller
            // so it can use the regular flight and collision receipt.
            if (!selected && b.Ground && b.CanFly && b.Lift >= Floor - b.GoalY &&
                Shelf(origin, b.GoalX, b.GoalY) && Strip(origin, b.GoalX, b.GoalY - b.Height, Floor))
            {
                Reset();
                return Emit(AscentPhase.FreeLift);
            }
            if (!selected && !Select())
            {
                if (MissingX >= 0)
                {
                    return Emit(AscentPhase.Pending);
                }

                Reset();
                return Emit(AscentPhase.Other);
            }

            // A stale plan loses authority now; don't run a second launch this update.
            bool valid = airStart
                ? (b.Hover || received) && Strip(Entry, b.GoalX, Math.Min(b.Y, b.GoalY - b.Width) - b.Height, b.GoalY)
                    && Shelf(Dock, b.GoalX, b.GoalY)
                : Direct
                    ? Strip(Entry, b.GoalX, b.GoalY - b.Height - 32, b.GoalY) && Shelf(Dock, b.GoalX, b.GoalY)
                        && Strip(Entry, Entry, b.GoalY - b.Height, Floor)
                    : Corridor(Entry, b.RestHeight);
            if (!valid)
            {
                if (MissingX >= 0)
                {
                    return Emit(AscentPhase.Pending);
                }

                Reset();
                return Emit(AscentPhase.Retire);
            }

            if (!Direct && b.Mounted)
            {
                // A narrower passage can require a change of shape at the first
                // real floor. Re-check the new body before deciding to depart.
                if (!b.Contact)
                    return Emit(AscentPhase.Land, Steer(origin, 1), false, Vertical(Floor));
                return Emit(AscentPhase.Unboard, 0, false, 0, b.Dismount);
            }

            if (!departed)
            {
                if (Direct)
                {
                    if (!Range())
                    {
                        int side = Math.Sign(Dock - b.X);
                        float ahead = b.X + Drift(b.Vx, b.Brake) + side * b.Width * .5f;
                        if (!b.CanFly || !b.Ground || side == 0 || !Shelf(b.X, ahead, Floor) || !Strip(b.X, ahead, Floor - b.Height, Floor))
                        {
                            Reset();
                            return Emit(AscentPhase.Retire);
                        }

                        return Emit(AscentPhase.Approach, side);
                    }

                    Entry = b.X;
                }
                else if (Abs(Entry - b.X) > 2 || Abs(b.Vx) > b.Brake)
                    return Emit(AscentPhase.Approach, Steer(Entry, 1));
                if (!b.Hover && (!b.Ground || !b.Contact || !b.Release))
                    return Emit(AscentPhase.Approach);
                // A request does not prove departure. Only Observe below can mark it.
                return Emit(AscentPhase.Lift, Direct && !b.Hover ? LiftAxis() : 0, !b.Hover, b.Hover ? -1 : 0);
            }

            if (!received)
            {
                if (b.Y > b.GoalY + .1f)
                {
                    if (b.Hover)
                        return Emit(AscentPhase.Lift, 0, false, Vertical(b.GoalY - b.Width));
                    // A clipped descent can report Ground one update
                    // before vertical speed reaches zero. Pressing on
                    // that update spends the edge on boots instead of
                    // jumping from the intermediate platform.
                    bool rise = b.Ground ? b.Contact && b.Release : b.Jumping || b.CanFly && b.Fuel > 0 && b.Y - b.GoalY > Math.Max(4f, -4 * b.Vy);
                    return Emit(AscentPhase.Lift, LiftAxis(), rise);
                }

                int move = Steer(b.GoalX, b.Radius);
                if (b.Hover)
                {
                    bool over = (b.X - Dock) * Math.Sign(b.GoalX - Entry) >= 0 && Shelf(b.X, b.GoalX, b.GoalY);
                    float y = over ? b.GoalY : b.GoalY - b.Width * .5f;
                    return Emit(AscentPhase.Receive, move, false, Vertical(y));
                }

                return Emit(AscentPhase.Receive, move);
            }

            int brake = Steer(b.GoalX, b.Radius);
            if (b.Mounted && b.Contact && Abs(b.Vx) <= b.Brake)
                return Emit(AscentPhase.Unboard, brake, false, 0, b.Dismount);
            if (!b.Mounted && b.Ground && Abs(b.Vx) < .01f && Abs(b.Vy) < .01f && Abs(b.X - b.GoalX) <= b.Radius)
            {
                Reset();
                return Emit(AscentPhase.Rest);
            }

            return Emit(AscentPhase.Brake, brake);
        }

        // A proposal never proves departure. A real landing can complete the
        // crossing even when an action was withheld. The controller accounts
        // for delivered work separately, against the same physical observation.
        public void Observe(float x, float y, float vy, bool contact, bool delivered)
        {
            if (!Active || !selected)
                return;
            if (Current == AscentPhase.Lift && y < Floor - .1f && (delivered || !contact))
                departed = true;
            if (departed && contact && Abs(y - b.GoalY) <= 2 && Shelf(x, x, b.GoalY))
                received = true;
            Locked = (departed || Current == AscentPhase.Land) && !(contact && Abs(vy) <= .1f);
        }
    }
}
