using Microsoft.Xna.Framework;

namespace JueMingR.TerrariaHost.Companions
{
    internal struct CompanionMobilityFrame
    {
        internal long ActionId;
        internal int Move, Vertical, Dash;
        internal bool Jump, Drop, EmergencyHand, TemporaryGoal, ClimbWall;
        internal CompanionMovementActivation Activation;
        internal float WorldX, WorldY;
        internal Point? PylonSource;
        internal CompanionPortalPair Portal;
        internal Vector2? PadOffset;
        internal int ItemSlot, Sequence, MountTypePlusOne, DoorPass;
        internal CompanionDoorFamily DoorFamily;
        internal string Status;
    }

    internal enum CompanionMovementActivation
    {
        None, Hook, ReleaseHook, QuickMount, Dismount, QuickCart, Door, Pylon, Rod, Portal, Gravity, Teleporter, PlaceStep
    }
}
