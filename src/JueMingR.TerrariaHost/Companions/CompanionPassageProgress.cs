using System;
using JueMingR.Features.Companions;
using Microsoft.Xna.Framework;

namespace JueMingR.TerrariaHost.Companions
{
    // Compare an actual step to its own destination. Changing the final goal
    // or selecting the same entrance again does not erase an earlier excursion.
    internal sealed class CompanionPassageProgress
    {
        private struct Span
        {
            private bool seen;
            private float left, right;

            internal bool Advance(float before, float after, float goal, float tolerance, bool delivered)
            {
                if (!seen) { left = right = before; seen = true; }
                bool fresh = after <= left - .5f || after >= right + .5f;
                if (fresh || !delivered)
                {
                    left = Math.Min(left, after);
                    right = Math.Max(right, after);
                }
                float prior = Math.Max(0, Math.Abs(before - goal) - tolerance);
                return delivered && fresh && Math.Max(0, Math.Abs(after - goal) - tolerance) < prior;
            }
        }

        private struct Opening { internal int Column; internal Span Lift; }
        private readonly Opening[] openings = new Opening[8];
        private int count;
        private Span lower, approach, crossing, descent;
        private bool landed, received, lowerExit, upperExit, stopped;

        internal void Reset()
        {
            lower = approach = crossing = descent = default;
            count = 0;
            landed = received = lowerExit = upperExit = stopped = false;
        }

        internal bool Observe(AscentPhase phase, in AscentBody before, float floor, float entry, float dock,
            bool direct, Vector2 feet, Vector2 speed, bool contact, bool mounted, bool exitConfirmed, bool delivered)
        {
            bool low = Math.Abs(feet.Y - floor) <= 2;
            bool high = Math.Abs(feet.Y - before.GoalY) <= 2;
            bool standing = contact && Math.Abs(speed.Y) <= .1f;
            bool near = Math.Abs(feet.X - before.GoalX) <= before.Radius;
            if (phase == AscentPhase.Unboard)
            {
                if (!before.Mounted || mounted || !exitConfirmed || !standing || !(low || high) ||
                    (low ? lowerExit : upperExit)) return false;
                if (low) lowerExit = true;
                else upperExit = true;
                return delivered;
            }

            bool moved = false;
            switch (phase)
            {
                case AscentPhase.Land:
                    moved = lower.Advance(before.Y, feet.Y, floor, 0, delivered);
                    if (low && standing && !landed && !before.Contact)
                    {
                        landed = true;
                        return delivered;
                    }
                    break;
                case AscentPhase.Approach:
                    moved = approach.Advance(before.X, feet.X, direct ? dock : entry, direct ? 0 : 2, delivered);
                    break;
                case AscentPhase.Lift:
                    int column = (int)Math.Floor(entry / 16f), i = 0;
                    while (i < count && openings[i].Column != column) i++;
                    // A full history must never recycle a failed jump into credit.
                    if (i < openings.Length)
                    {
                        if (i == count) openings[count++] = new Opening { Column = column };
                        moved = openings[i].Lift.Advance(before.Y, feet.Y, before.GoalY, 0, delivered);
                    }
                    break;
                case AscentPhase.Receive:
                case AscentPhase.Brake:
                    moved = crossing.Advance(before.X, feet.X, before.GoalX, before.Radius, delivered);
                    if (near) moved |= descent.Advance(before.Y, feet.Y, before.GoalY, 0, delivered);
                    break;
            }
            if (high && standing && !received && !before.Contact && phase != AscentPhase.Land)
            {
                received = true;
                return delivered;
            }
            if (near && high && standing && !stopped && Math.Abs(speed.X) < .01f && Math.Abs(before.Vx) >= .01f)
            {
                stopped = true;
                return delivered;
            }
            return moved;
        }
    }
}
