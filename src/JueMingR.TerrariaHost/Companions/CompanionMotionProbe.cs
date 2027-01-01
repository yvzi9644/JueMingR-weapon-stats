using Microsoft.Xna.Framework;

namespace JueMingR.TerrariaHost.Companions
{
    // Vanilla probes are confined to the game thread. A probe has the next
    // segment and the available edges, never a plan, planner job or program.
    // Endpoint, activation source and sequence are verified on delivery.
    internal partial struct CompanionMotionProbe
    {
        internal MotionLeg leg;
        internal Point? awaitingCell;

        // A failed query spends the same observation budget as a successful
        // one. Carry only measurements and scoped refusals across attempts.
        internal void Charge(in CompanionMotionProbe source)
        {
            AgilityCells = source.AgilityCells;
            TransportCells = source.TransportCells;
            ExitCells = source.ExitCells;
            HookSteps = source.HookSteps;
            OverheadSteps = source.OverheadSteps;
#if DEBUG
            LiftCells = source.LiftCells;
            TransitCells = source.TransitCells;
            RunUpChecks = source.RunUpChecks;
#endif
        }

        internal void RememberSurvey(in CompanionMotionProbe source)
        {
            failedWingAt = source.failedWingAt;
            failedDirect = source.failedDirect;
            failedWingStart = source.failedWingStart;
            failedWingGoal = source.failedWingGoal;
            previousExitProbe = source.previousExitProbe;
            previousExitWings = source.previousExitWings;
            previousExitReserve = source.previousExitReserve;
            exitProbedAt = source.exitProbedAt;
            failedRidge = source.failedRidge;
            blockedDoor = source.blockedDoor;
            nextDoorProbe = source.nextDoorProbe;
            doorProbedAt = source.doorProbedAt;
            liftProbe = source.liftProbe;
            mountExitProbed = source.mountExitProbed;
            cooling = source.cooling;
            lastFailure = source.lastFailure;
            transportBackoff = source.transportBackoff;
        }

        // Agility
        internal Traverse traverse;
        private Vector2 traverseGoal;
        private Point landing;
        private float traverseBest, landingX;
        private int traverseDirection;
        private uint lastGain, lastFailure, dashChecked;
        internal int dashBrake;
        private bool cooling;
        internal bool wetFooting;
        internal Point? shaftLiquid;
        internal Vector2 blockedLaunch, blockedShaftGoal;
        internal int AgilityCells { get; set; }

        // AirExit
        internal AirExit airExit;
        internal Point previousExitProbe;
        private int previousExitWings;
        private float previousExitReserve;
        private uint exitProbedAt;
        internal int ExitCells { get; set; }
        private MountExit mountExit;
        private uint? mountExitProbed;

        // Climb
        internal int climbShot, climbRelease;
        private float hookOrigin, hookLaunchX;
        private uint hookFired;

        // Door
        private Point doorway;
        internal int passage;
        private bool routePassage;

        // DoorBypass
        internal DoorBypass doorBypass;
        internal Point? blockedDoor;
        private int nextDoorProbe;
        private uint doorProbedAt;

        // Flight
        internal long FlightId { get; set; }
        internal bool FlightBlocked { get; set; }
        internal bool FlightDelivered { get; set; }
        internal bool lifting;
        private float ceilingY;
        internal (Vector2 Feet, int Side, int Wings)? blockedLift;
        internal float? shaftTop;
        internal int recheckWings;
        internal uint recheckAt;
        internal int wingDirection, pressedFrames;
        private Vector2 pressedFrom;
        internal WallFlight wallFlight;
#if DEBUG
        internal int LiftCells { get; set; }
        internal int TransitCells, RunUpChecks;
#endif

        // Hatch
        private Point hatch;
        internal int hatchDirection;
        private uint hatchStart;

        // Hoik
        internal int wedgeDirection;
        private Vector2 wedgeEntrance, wedgeExit;
        private float wedgeProgress, wedgeEnd;
        private uint wedgeAt;

        // ObstacleFlight
        internal Ridge ridge;
        internal uint? failedRidge;

        // Overhead
        internal Overhead overhead;
        internal int overheadShot, HookSteps;
        internal int OverheadSteps { get; set; }

        // Transport
        internal uint? transportBackoff;
        internal int transportSequence;
        internal int TransportCells { get; set; }
        internal uint? liftProbe;
        internal Vector2? liftDeck;
        private Vector2 liftGoal;
        private uint liftStarted;
        private uint? liftLanded;
        internal int liftMount;
        private int liftWings;
        private Vector2 liftStart;
        internal uint? failedWingAt;
        private Vector2 failedWingStart, failedWingGoal;
        private Vector2? takeoff;
        internal bool failedDirect;
        private bool wingDeparted;
        private int stalledRide;
        private Vector2 lastRideFeet;
        private bool landingRide;
        internal uint? refusedRide;
        private uint landingStarted;
        private Vector2 landingGoal;

        // Transport.Rail
        private float? railExitX;
        private int sampledRail, retreatRail;

        // Transport.Rope
        private uint? ropeDeparture, ropeStarted;
        private float ropeBest;

        // Release
        internal Point? releaseMissing;
        private Vector2[] releasePath, releasePreview;
        private int previewLength, previewDirection, previewHold;
        internal int releaseHold;
        private bool previewDown;
        internal int releaseLength, releaseFrame, releaseDirection;
        internal bool releaseDown;
    }

    internal struct MotionLeg
    {
        internal bool supported, committed, walkedOff, attempted, equipmentTravel, walkDoors, leavingZone;
        internal bool drop, routed, transition, hanging;
        internal NavigationAcceptance acceptance;
        internal Vector2 endpoint, requestGoal, lastGoal, supportPoint;
        internal float turn, launch, supportWidth, lastGoalY, lastSupportedFeetY;
        internal float? floor, nextDeck, dashBoundary;
        internal Vector2? deck;
        internal Point? missingContact, routeMissing, anchor;
        internal uint? movementDeliveredAt, retryHookAt, FixedOwnerProjectionAt;
        internal int NoProgressFrames, ownerAirFrames, routeJobId, nextSequence;
        internal uint lastRouteRequest, retryDelay;
        internal long nextAction;

        internal bool Platform(out Vector2 top)
        {
            top = deck.GetValueOrDefault();
            return deck.HasValue;
        }

        internal bool Floor(out float x)
        {
            x = floor.GetValueOrDefault();
            return floor.HasValue;
        }
    }

    // A suggestion cannot overwrite a pending request, decide emergency
    // ownership, call a service or supply a task receipt.
    internal struct MotionSuggestion
    {
        internal int Move, Vertical, Dash, ItemSlot, Sequence, MountTypePlusOne, DoorPass;
        internal long ActionId;
        internal bool Jump, Drop, ClimbWall;
        internal CompanionMovementActivation Activation;
        internal CompanionDoorFamily DoorFamily;
        internal Rectangle? Opening;
        internal Rectangle? Exit;
        internal Vector2? Launch;
        internal float WorldX, WorldY;
    }
}
