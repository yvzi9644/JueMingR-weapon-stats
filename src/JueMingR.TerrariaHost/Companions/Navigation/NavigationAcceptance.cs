using System;
using Microsoft.Xna.Framework;

namespace JueMingR.TerrariaHost.Companions
{
    internal enum CompanionTravelMethod { Automatic, RequirePylon, PreferPylon, ForbidPylon, Walk }

    internal enum NavigationGoalKind { Standby, Follow, FixedStand, FishingStand, Tactical, Escape, Waypoint }

    internal readonly struct NavigationAcceptance
    {
        internal readonly NavigationGoalKind Kind;
        internal readonly float Horizontal, Vertical;

        internal NavigationAcceptance(NavigationGoalKind kind, float horizontal, float vertical = 10f)
        {
            Kind = kind;
            Horizontal = horizontal;
            Vertical = vertical;
        }

        internal bool RequiresStableSupport => Kind == NavigationGoalKind.FixedStand || Kind == NavigationGoalKind.FishingStand;

        internal bool Near(Vector2 feet, Vector2 target) =>
            Math.Abs(feet.X - target.X) <= Horizontal && Math.Abs(feet.Y - target.Y) <= Vertical;

        internal bool ObservesArrival(Vector2 feet, Vector2 target, Vector2 velocity, bool supported) =>
            Near(feet, target) && (!RequiresStableSupport ||
                supported && Math.Abs(velocity.X) <= 1.25f && Math.Abs(velocity.Y) <= 1.25f);
    }
}
