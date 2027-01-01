using System;
using System.Collections.Generic;
using System.IO;
using JueMingR.Platform.Companions;
using JueMingR.TerrariaHost.World;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Chat;
using Terraria.GameContent;
using Terraria.GameContent.NetModules;
using Terraria.Localization;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class HostCompanions
    {
        private Guid fishingPageOwner, fishingPageId;
        private int fishingActors;
        internal bool WantsFishingBackground => fishingActors != 0;

        internal readonly struct FishingAnchor
        {
            internal readonly Vector2 Feet;
            internal readonly Vector2 BodyCenter;
            internal readonly float Gravity;
            internal readonly bool? GroundedAtSend;
            internal readonly Point? Seat;
            internal readonly ushort SeatType;
            internal readonly short SeatFrameX, SeatFrameY;
            internal readonly string SelectedMarkerId;
            internal readonly long MarkerSession;
            internal readonly Guid TalkItemWitness;
            internal readonly string WorkReference;
            internal readonly Point? WorkPoint;
            internal readonly Point? CompanionPoint;
            internal readonly int WorkOreType;
            internal readonly IReadOnlyList<(int Tile, string Destination, string Reference, int Radius, bool Footprint)> CountedCollections;
            internal bool Valid => Gravity != 0;

            internal FishingAnchor(Player player, Point? seat, Tile tile)
            {
                Feet = CompanionNativeContact.Feet(player);
                BodyCenter = player.Center;
                Gravity = player.gravDir;
                GroundedAtSend = null;
                Seat = seat;
                SeatType = tile?.type ?? 0;
                SeatFrameX = tile?.frameX ?? 0;
                SeatFrameY = tile?.frameY ?? 0;
                SelectedMarkerId = null;
                MarkerSession = 0;
                TalkItemWitness = Guid.Empty;
                WorkReference = null; WorkPoint = null; WorkOreType = -1; CompanionPoint = null; CountedCollections = null;
            }
            internal FishingAnchor(Vector2 feet, float gravity)
            { Feet = BodyCenter = feet; Gravity = gravity; GroundedAtSend = null; Seat = null; SeatType = 0; SeatFrameX = SeatFrameY = 0; SelectedMarkerId = null; MarkerSession = 0; TalkItemWitness = Guid.Empty;
                WorkReference = null; WorkPoint = null; WorkOreType = -1; CompanionPoint = null; CountedCollections = null; }
            internal FishingAnchor(FishingAnchor spatial, string markerId, long markerSession, Guid talkItemWitness = default(Guid))
            {
                Feet = spatial.Feet; BodyCenter = spatial.BodyCenter; Gravity = spatial.Gravity; Seat = spatial.Seat; SeatType = spatial.SeatType;
                GroundedAtSend = spatial.GroundedAtSend;
                SeatFrameX = spatial.SeatFrameX; SeatFrameY = spatial.SeatFrameY;
                SelectedMarkerId = markerId; MarkerSession = markerSession;
                TalkItemWitness = talkItemWitness;
                WorkReference = spatial.WorkReference; WorkPoint = spatial.WorkPoint; WorkOreType = spatial.WorkOreType;
                CompanionPoint = spatial.CompanionPoint;
                CountedCollections = spatial.CountedCollections;
            }
            internal FishingAnchor(FishingAnchor spatial,string workReference,Point workPoint,int oreType=-1)
                : this(spatial,spatial.SelectedMarkerId,spatial.MarkerSession,spatial.TalkItemWitness)
            { WorkReference=workReference; WorkPoint=workPoint; WorkOreType=oreType; }
            internal FishingAnchor(FishingAnchor spatial, Point companionPoint)
                : this(spatial, spatial.SelectedMarkerId, spatial.MarkerSession, spatial.TalkItemWitness)
            { CompanionPoint = companionPoint; }
            internal FishingAnchor(FishingAnchor spatial, bool? groundedAtSend)
                : this(spatial, spatial.SelectedMarkerId, spatial.MarkerSession, spatial.TalkItemWitness)
            { GroundedAtSend = groundedAtSend; }
            internal FishingAnchor(FishingAnchor spatial,
                IReadOnlyList<(int Tile, string Destination, string Reference, int Radius, bool Footprint)> countedCollections)
                : this(spatial, spatial.SelectedMarkerId, spatial.MarkerSession, spatial.TalkItemWitness)
            { CountedCollections = countedCollections; }
        }

        internal sealed class FishingActivity
        {
            internal const int DeferredChecksPerTurn = 16;
            internal readonly Vector2 RequestedFeet;
            internal Vector2 FeetGoal;
            internal readonly float Gravity;
            internal Point? Seat;
            internal ushort SeatType;
            internal short SeatFrameX, SeatFrameY;
            internal bool Hold, SeatPending, Seated, Reported, AnnouncedSeat, AnnouncedBlocked, AnnouncedWater;
            internal string StandNotice;
            internal bool WaitingForStand;
            internal uint? NextStandCheck;
            internal int GearNotice, Candidate, Approach;
            internal int ActiveCandidate = -1;
            internal string ChatTaskId;
            internal Guid? OwnerTaskId;
            internal Action ChatNeedsBait, ChatEnded, ChatCastConfirmed;
            internal DukeFishing Duke;
            internal bool ChatBaitAnnounced;
            internal uint NextSeat, NextTerrain, NextPondCheck, NextFreshSearch, BlockedAt, RetryOriginalAt;
            internal Vector2 BlockedFeet;
            internal Point? AwaitingTile;
            internal Point? SurveyDependency;
            internal CompanionFishingWater Water;
            internal bool Scanned;
            internal CompanionFishingWater.Pond Measuring, Pond, RecheckingPond;
            internal readonly List<CompanionFishingWater.Pond> Measured = new List<CompanionFishingWater.Pond>();
            internal readonly Dictionary<Rectangle, CompanionFishingWater.PondLink> PondLinks =
                new Dictionary<Rectangle, CompanionFishingWater.PondLink>();
            internal readonly HashSet<(Rectangle Row, int Side)> FailedArcs = new HashSet<(Rectangle, int)>();
            internal CompanionFishingWater.PondLink Linking, RecheckLink;
            internal Queue<(int Index, Point? Missing, CompanionFishingWater.Pond Measuring, CompanionFishingWater.Pond Pond,
                CompanionFishingWater.PondLink Link, CompanionFishingCast Cast)> DeferredSurfaces;
            internal HashSet<Point> RequestedSections;
            internal FishingCastCapability? FailedArcCapability;
            internal Vector2 FailedArcOrigin;
            internal CompanionFishingCast Cast;
            internal FishingArcRejections ArcRejections;
            internal uint RetryUnconfirmedAt;
            internal bool TransientCastFailure;
            internal bool CastConfirmed;
            internal bool CompareSiteCast, RankedAdmissionRequired, RankedAdmissionReceived;
            internal bool RankedGearReady;
            internal bool SiteWaterExhausted, SiteBiomeMismatch;
            internal bool WaterTerrainPending, NativePondPending;
            internal CompanionFishingWater.Pond RecheckingRequiredPond;
            internal int RequiredSiteLiquid = -1;
            internal string RequiredSiteBiome;
            internal Point? RequiredSiteWater;
            internal SiteSpec? RequiredSiteScope;
            internal CompanionFishingWater.Pond RequiredPond;
            internal bool RequiredPondMeasuring;
            internal Rectangle? CastSearchBounds;
            internal HashSet<(Rectangle Bounds, int Revision)> CastSearchDependencies;

            internal void RememberCastReads()
            {
                if (Cast.ReadBounds is Rectangle bounds)
                    (CastSearchDependencies ?? (CastSearchDependencies = new HashSet<(Rectangle, int)>())).Add((bounds, Cast.TerrainRevision));
                if (Cast.ComparedRejections is IEnumerable<(Rectangle Bounds, int Revision)> rejected)
                    (CastSearchDependencies ?? (CastSearchDependencies = new HashSet<(Rectangle, int)>())).UnionWith(rejected);
            }
            internal readonly FishingThreats Threats = new FishingThreats();
            internal bool Defending;
            internal bool CheckedChum;
            internal uint LastDefenseThreat;
            internal string Status;
            internal readonly Func<int, int, Tile> ReadWaterTile;
            internal Action<Point> RequestTerrain;
            internal FishingActivity(Player at) : this(new FishingAnchor(at, null, null)) { }

            internal FishingActivity(FishingAnchor at)
            {
                RequestedFeet = FeetGoal = at.Feet;
                Gravity = at.Gravity;
                Seat = at.Seat;
                SeatType = at.SeatType;
                SeatFrameX = at.SeatFrameX;
                SeatFrameY = at.SeatFrameY;
                ReadWaterTile = ReadTile;
            }

            private Tile ReadTile(int x, int y)
            {
                var tile = ReadFishingTile(x, y);
                if (tile == null) AwaitingTile = new Point(x, y);
                return tile;
            }

            internal void ResetWater(Vector2? center = null)
            {
                Water = center.HasValue ? new CompanionFishingWater(center.Value) : null;
                Scanned = false;
                ResetCandidates();
                RecheckingPond = RecheckingRequiredPond = null;
                NativePondPending = false;
                Measured.Clear();
                PondLinks.Clear();
                RecheckLink = null;
                CastConfirmed = false;
                SiteWaterExhausted = false;
                WaterTerrainPending = false;
                CastSearchBounds = null;
                NextFreshSearch = NextTerrain = NextPondCheck = 0;
                AwaitingTile = null;
                SurveyDependency = null;
            }

            internal void ResetCandidates()
            {
                Candidate = 0;
                CastSearchDependencies?.Clear();
                TransientCastFailure = false;
                RetryUnconfirmedAt = 0;
                FailedArcs.Clear();
                DeferredSurfaces?.Clear();
                RequestedSections?.Clear();
                FinishSurface();
            }

            internal void FinishSurface()
            {
                ActiveCandidate = -1;
                Measuring = Pond = null;
                Linking = null;
                Cast = null;
            }

            // Keep the original measurement, link and trajectory cursors for
            // this surface. A different surface may be viable on known tiles.
            internal void DeferSurface()
            {
                if (AwaitingTile is Point cell) RequestTerrain(cell);
                if (DeferredSurfaces == null)
                    DeferredSurfaces = new Queue<(int, Point?, CompanionFishingWater.Pond, CompanionFishingWater.Pond,
                        CompanionFishingWater.PondLink, CompanionFishingCast)>();
                DeferredSurfaces.Enqueue((ActiveCandidate, AwaitingTile, Measuring, Pond, Linking, Cast));
                AwaitingTile = null;
                FinishSurface();
            }

            internal void SelectSurface(ref int deferredChecks, ref int budget)
            {
                if (ActiveCandidate >= 0) return;
                while (deferredChecks > 0 && budget > 0)
                {
                    deferredChecks--;
                    budget--;
                    var saved = DeferredSurfaces.Dequeue();
                    bool ready = saved.Missing is Point missing ? ReadFishingTile(missing.X, missing.Y) != null :
                        saved.Cast?.CanResume(ReadFishingTile) == true;
                    if (!ready) { DeferredSurfaces.Enqueue(saved); continue; }
                    ActiveCandidate = saved.Index;
                    Measuring = saved.Measuring;
                    Pond = saved.Pond;
                    Linking = saved.Link;
                    Cast = saved.Cast;
                    return;
                }
                if (Candidate < Water.PublishedCount) ActiveCandidate = Candidate++;
            }
        }

        internal bool CanStartFishing(Guid ownerId, Guid id) => CompanionHooks.FishingUnavailable == null &&
            TryFishingActor(ownerId, id, out var actor) && !Constructing(actor) && owner.active && !owner.dead;
        internal bool IsFishing(Guid ownerId, Guid id) => TryFishingActor(ownerId, id, out var actor) &&
            (FishingActive(actor) || actor.ContinuousSiteFishing != null);
        private bool TryFishingActor(Guid ownerId, Guid id, out Actor actor) =>
            actors.TryGetValue(id, out actor) && actor.Profile.OwnerId == ownerId && SupplyActorReady(actor);

        internal void SetFishingPage(Guid ownerId, Guid id)
        { fishingPageOwner = ownerId; fishingPageId = id; }

        internal bool SetFishing(Guid ownerId, Guid id, bool enabled)
        {
            if (enabled && CompanionHooks.FishingUnavailable != null)
                return Result(false, "当前原版钓鱼接口不可用。" + CompanionHooks.FishingUnavailable.Message);
            if (!TryFishingActor(ownerId, id, out var actor) || enabled && (!owner.active || owner.dead))
                return Result(false, "当前不能切换钓鱼模式。");
            if (Constructing(actor)) return Result(false, ConstructionBusy);
            InvalidateChatAction(id, "已采用手动钓鱼设置，撤回待执行的模型指令。");
            bool wasFishing = FishingActive(actor) || actor.ContinuousSiteFishing != null;
            RetireTaskForActor(actor, "玩家已手动修改钓鱼活动。", preserveCompleted: true);
            if (!enabled && wasFishing && !FishingActive(actor)) return RestoreFishingFollow(actor);
            if (enabled == FishingActive(actor)) return true;
            if (!enabled) return EndFishingActivity(actor, follow: true);
            BeginFishingActivity(actor, CaptureFishingAnchor(owner));
            return Result(true, "");
        }

        // Capture as a value at the originating input. At execution, normal
        // fishing revalidates this seat in the same world without resampling
        // the owner's later location.
        private static FishingAnchor CaptureFishingAnchor(Player at)
        {
            if (at.sitting.isSitting)
            {
                Point seat = SeatCell(at);
                if (ReadFishingTile(seat.X, seat.Y) is Tile tile && at.sitting.TryGetSittingBlock(at, out _))
                    return new FishingAnchor(at, seat, tile);
            }
            return new FishingAnchor(at, null, null);
        }

        private FishingActivity BeginFishingActivity(Actor actor, FishingAnchor anchor)
        {
            var activity = new FishingActivity(anchor);
            actor.Fishing = activity;
            actor.AutoTeleport?.ResetObservation();
            fishingActors++;
            actor.Behavior.Navigator.IntentChanged(actor.Mobility);
            return activity;
        }

        private static bool FishingActive(Actor actor) => actor.Fishing != null;
        private static int FishingLiquid(Actor actor) => actor.Fishing?.Pond?.Liquid ?? -1;
        private bool FishingPagePauses(Actor actor) => fishingPageOwner == actor.Profile.OwnerId && fishingPageId == actor.Profile.Id;
        private static bool FishingFollowsOwner(Actor actor) => !Constructing(actor) && !actor.FishingLine.Ending && !AwaitingFixedDestination(actor) &&
            actor.Fishing == null && actor.ContinuousSiteFishing == null &&
            (actor.TaskTravel?.FollowOwner ?? (actor.TaskWork?.Independent != true && actor.Preferences.Follow));

        internal int EffectiveFollow(CompanionProfile profile) => actors.TryGetValue(profile.Id,out var actor) &&
            actor.Ready && !actor.Closing ? (FishingFollowsOwner(actor) ? 1 : 0) : profile.SettingValue(CompanionSetting.Follow);

        internal bool SetManualFollow(Guid ownerId,Guid id,bool follow) => ApplyFollowSetting(ownerId,id,follow,true);

        private bool ApplyFollowSetting(Guid ownerId,Guid id,bool follow,bool manual)
        {
            var profile = SettingProfile(ownerId,id);
            if (profile == null || IsFishing(ownerId,id) || Constructing(id)) return false;
            if (actors.TryGetValue(id,out var actor))
            {
                RetireTaskForActor(actor, manual ? "已交回玩家手动跟随控制。" : "已按玩家当前消息修改跟随设置。",
                    preserveCompleted: manual);
                if (manual) InvalidateChatAction(id,"已采用玩家手动跟随控制。");
            }
            var preferences = profile.Behavior;
            if (preferences.Follow == follow) return true;
            preferences.Follow = follow;
            return ApplyBehavior(id,preferences,manual:false);
        }

        private bool EndFishingActivity(Actor actor, bool follow = false, bool retire = false, bool movingFishingTask = false)
        {
            if (!movingFishingTask) actor.ContinuousSiteFishing = null;
            if (actor.Fishing == null && !retire) return true;
            var previous = actor.Fishing;
            if (previous != null) { actor.Fishing = null; fishingActors--; }
            if (previous?.Duke != null) dukeFishingActors--;
            if (previous?.Seated == true) StandFromFishingSeat(actor);
            StopFishingLine(actor, retire);
            actor.Behavior.Navigator.IntentChanged(actor.Mobility);
            if (!movingFishingTask) previous?.ChatEnded?.Invoke();
            return !follow || RestoreFishingFollow(actor);
        }

        private bool RestoreFishingFollow(Actor actor)
        {
            if (actor.Preferences.Follow) return true;
            var preferences = actor.Profile.Behavior;
            preferences.Follow = true;
            return ApplyBehavior(actor.Profile.Id, preferences, manual: false);
        }

        private void FishingArrivedByWormhole(Actor actor, bool automatic)
        {
            var activity = actor.Fishing;
            if (!automatic && actor.Preferences.TeleportStopsFishing && actor.ContinuousSiteFishing is TaskExecution ongoing)
            {
                StopTask(actor.Profile.OwnerId, actor.Profile.Id, ongoing.Job.Id);
                RestoreFishingFollow(actor);
                return;
            }
            if (activity == null) return;
            if (automatic)
            {
                // The command was issued during Follow. A fishing activity
                // present now owns a newer player-selected pose. Recover
                // the displaced body and its line without replacing that
                // activity or applying the manual recall preference.
                if (activity.Seated) StandFromFishingSeat(actor);
                StopFishingLine(actor);
                actor.FishingLine.RestoreGear = true;
                activity.Hold = activity.SeatPending = activity.Seated = false;
                activity.FeetGoal = activity.RequestedFeet;
                activity.Approach = 0;
                activity.NextSeat = activity.BlockedAt = activity.RetryOriginalAt = 0;
                activity.ResetWater();
                return;
            }
            bool stop = actor.Preferences.TeleportStopsFishing;
            var task = CurrentTaskFish(actor);
            EndFishingActivity(actor, follow: stop, movingFishingTask: !stop);
            if (!stop)
            {
                var replacement = new FishingActivity(actor.Body)
                {
                    ChatTaskId = activity.ChatTaskId, ChatNeedsBait = activity.ChatNeedsBait,
                    ChatEnded = activity.ChatEnded, ChatBaitAnnounced = activity.ChatBaitAnnounced,
                    ChatCastConfirmed = activity.ChatCastConfirmed, OwnerTaskId = activity.OwnerTaskId,
                    RequiredSiteLiquid = activity.RequiredSiteLiquid, RequiredSiteBiome = activity.RequiredSiteBiome,
                    RequiredSiteWater = activity.RequiredSiteWater,
                    RequiredSiteScope = activity.RequiredSiteScope,
                    RequiredPond = activity.RequiredPond,
                    RankedAdmissionRequired = activity.RankedAdmissionRequired,
                    RankedAdmissionReceived = activity.RankedAdmissionReceived,
                    ArcRejections = activity.ArcRejections,
                    RequiredPondMeasuring = activity.RequiredPondMeasuring
                };
                actor.Fishing = replacement;
                if (task?.Duke == null && ReferenceEquals(task?.Activity, activity)) task.Activity = replacement;
                fishingActors++;
            }
        }

        private static Point SeatCell(Player body) => (body.Bottom - new Vector2(0, 2)).ToTileCoordinates();

        private static bool SameFishingSeat(Player body, Point seat) => body.sitting.isSitting && SeatCell(body) == seat;

        private static void StandFromFishingSeat(Actor actor)
        {
            if (!actor.Body.sitting.isSitting) return;
            using (CompanionHooks.Enter(actor, actor.Body.Center)) actor.Body.sitting.SitUp(actor.Body);
        }

        // The frozen request, not a fallback approach or the owner's later
        // position, determines whether this bank exists. Task-selected banks
        // have their own footing search and rejection protocol.
        private bool WaitForFishingStand(Actor actor, FishingActivity activity)
        {
            if (activity.OwnerTaskId.HasValue) return false;
            var body = actor.Body;
            uint now = Main.GameUpdateCount;
            string notice = null;
            bool unknown = !CompanionZones.Current.Ready;
            bool restricted = !unknown && CompanionZoneMotion.AtFeet(body, activity.RequestedFeet);
            if (restricted)
                notice = "无法前往禁区中的钓位";
            else if (!unknown && !activity.Seat.HasValue && body.gravDir == activity.Gravity)
            {
                // A stationary rider may ignore a platform which a standing
                // angler can use. Probe geometry with Down released. A failed
                // sweep (missing terrain or an obstructed pose) cannot prove air.
                if (activity.NextStandCheck is uint next && unchecked((int)(now - next)) < 0)
                    return activity.WaitingForStand;
                // Collision at the live body remains per tick. The remote bank
                // only needs a bounded retry, like the native seat check below.
                activity.NextStandCheck = now + 15;
                var top = CompanionNativeContact.TopLeft(body, activity.RequestedFeet);
                if (CompanionNativeContact.TryMove(body, top, new Vector2(0, 2 * activity.Gravity),
                    CompanionNativeContact.PlatformContact.Geometry(true), false, out var contact))
                {
                    if (!contact.Ground) notice = "无法前往空中的钓位";
                }
                else if (!contact.Known)
                {
                    unknown = true;
                    if (contact.MissingCell is Point missing) RegisterFishingTerrain(actor, missing, activity);
                }
            }
            if (restricted || !CompanionZones.Current.Ready || activity.Seat.HasValue) activity.NextStandCheck = null;
            bool wait = unknown || notice != null;
            if (activity.WaitingForStand != wait)
            {
                activity.WaitingForStand = wait;
                activity.FeetGoal = activity.RequestedFeet;
                activity.Approach = 0;
                activity.BlockedAt = activity.RetryOriginalAt = 0;
                actor.Behavior.Navigator.IntentChanged(actor.Mobility);
            }
            if (!wait) { activity.StandNotice = null; return false; }
            activity.Hold = false;
            activity.Status = notice ?? "等待钓位地形";
            if (notice != null && activity.StandNotice != notice && SayFishing(actor, notice)) activity.StandNotice = notice;
            return true;
        }

        private void PrepareFishingLocation(Actor actor)
        {
            var activity = actor.Fishing;
            if (activity == null) return;
            var body = actor.Body;
            var feet = CompanionNativeContact.Feet(body);
            activity.SeatPending = false;
            if (WaitForFishingStand(actor, activity)) return;
            bool hold = false;
            if (activity.Seat is Point seat)
            {
                var tile = ReadFishingTile(seat.X, seat.Y);
                if (tile == null)
                {
                    activity.AwaitingTile = seat;
                    RegisterFishingTerrain(actor, seat, activity);
                    activity.Status = "等待钓位地形";
                }
                // A reachable chair never enters the navigator's no-route
                // fallback. Retire only its interaction, retaining the same
                // bank and the ordinary standing/entry checks. Unknown rules
                // cannot establish that the chair must be abandoned.
                else if (!tile.active() || tile.type != activity.SeatType || tile.frameX != activity.SeatFrameX || tile.frameY != activity.SeatFrameY ||
                    CompanionZones.Current.Ready && !SameFishingSeat(body, seat) && !ObjectPermitted(seat.X, seat.Y, ZoneKind.Interact) ||
                    !PlayerSittingHelper.GetSittingTargetInfo(body, seat.X, seat.Y, out _, out Vector2 sitting, out _, out _))
                    DropFishingSeat(actor);
                else
                {
                    activity.FeetGoal = new Vector2(sitting.X, activity.RequestedFeet.Y);
                    activity.Seated = SameFishingSeat(body, seat);
                    if (activity.Seated)
                    {
                        hold = true;
                        activity.AnnouncedSeat = false;
                    }
                    else if (CompanionZones.Current.Ready &&
                        !CompanionZoneMotion.Enters(body, body.position, sitting - new Vector2(body.width * .5f, body.height)) &&
                        body.gravDir > 0 && body.IsWithinSnappngRangeToTile(seat.X, seat.Y, PlayerSittingHelper.ChairSittingMaxDistance) &&
                        body.CanSnapToPosition(sitting - body.Bottom))
                    {
                        hold = true;
                        activity.SeatPending = true;
                        activity.Status = "等待坐下";
                    }
                }
            }

            if (!activity.Seat.HasValue)
            {
                bool horizontal = Math.Abs(feet.X - activity.FeetGoal.X) <= 14f;
                bool elevation = Math.Abs(feet.Y - activity.FeetGoal.Y) <= 16f;
                hold = horizontal && elevation && !CompanionZoneMotion.AtFeet(body, activity.FeetGoal) &&
                    Math.Abs(body.velocity.X) <= 1.5f &&
                    Math.Abs(body.velocity.Y) <= 1.0f && body.gravDir == activity.Gravity &&
                    !body.pulley && body.grappling[0] < 0 && actor.Behavior.Navigator.Supported;
                // Leave a descending rider to land on a reachable bank or
                // platform. At its edge the broom can instead settle just
                // beside the floor. Never add this tolerance to a fallback
                // approach or infer support from an obstructed stand probe.
                if (!hold && body.mount.Active && !activity.OwnerTaskId.HasValue && !body.noItems &&
                    !HandlessShape(body) && !body.cursed && body.gravDir == activity.Gravity &&
                    feet.Y >= activity.RequestedFeet.Y && CompanionMobilityGeometry.StableHoverNear(body, activity.RequestedFeet))
                {
                    var top = CompanionNativeContact.TopLeft(body, activity.RequestedFeet);
                    hold = CompanionNativeContact.TryMove(body, top, new Vector2(0, 2),
                        CompanionNativeContact.PlatformContact.Geometry(true), false, out var stand) && stand.Ground;
                }
            }

            if (hold != activity.Hold)
            {
                activity.Hold = hold;
            }
            if (!hold) activity.Status = "正在前往钓位";
            else if (!activity.SeatPending)
            {
                activity.AnnouncedBlocked = false;
                activity.RetryOriginalAt = 0;
                if (activity.Water == null) activity.ResetWater(feet);
            }
        }

        private void DropFishingSeat(Actor actor)
        {
            var activity = actor.Fishing;
            if (activity.Seated) StandFromFishingSeat(actor);
            activity.Seat = null;
            activity.Seated = activity.SeatPending = false;
            activity.FeetGoal = activity.RequestedFeet;
            if (activity.Water != null)
            {
                // This pose no longer owns a usable cast, even when no new
                // pond is found. Retire the old line within the same activity.
                StopFishingLine(actor);
                activity.ResetWater(activity.Water.Center);
            }
            actor.Behavior.Navigator.IntentChanged(actor.Mobility);
        }

        private void ObserveFishingApproach(Actor actor, CompanionMobilityFrame frame)
        {
            var activity = actor.Fishing;
            if (activity == null || activity.Hold || activity.WaitingForStand || frame.TemporaryGoal) return;
            var navigator = actor.Behavior.Navigator;
            Vector2 feet = CompanionNativeContact.Feet(actor.Body);
            uint now = Main.GameUpdateCount;
            if (activity.RetryOriginalAt != 0 && (unchecked((int)(now - activity.RetryOriginalAt)) >= 0 ||
                Vector2.DistanceSquared(feet, activity.BlockedFeet) > 12 * 12))
            {
                // The short alternatives are approaches to the frozen
                // request. Clearing the obstruction or helping the body
                // must give the original point another normal route search.
                activity.Approach = 0;
                activity.FeetGoal = activity.RequestedFeet;
                activity.RetryOriginalAt = activity.BlockedAt = 0;
                actor.Behavior.Navigator.IntentChanged(actor.Mobility);
                return;
            }
            if (navigator.QueryStatus != NavigationQueryStatus.NoRouteInKnownGraph || navigator.ActionCommitted)
            {
                activity.BlockedAt = 0;
                return;
            }
            if (activity.BlockedAt == 0 || Vector2.DistanceSquared(feet, activity.BlockedFeet) > 12 * 12)
            {
                activity.BlockedAt = now;
                activity.BlockedFeet = feet;
                return;
            }
            if (now - activity.BlockedAt < 90) return;
            // A seated body and a platform section may have different legal
            // contact heights. Try local approaches only after a known dead end.
            if (activity.Seat.HasValue && Vector2.DistanceSquared(feet, activity.RequestedFeet) <= 48 * 48)
            {
                DropFishingSeat(actor);
                activity.BlockedAt = 0;
                return;
            }
            if (!activity.Seat.HasValue && activity.Approach < 4)
            {
                int variant = activity.Approach++;
                activity.FeetGoal = activity.RequestedFeet + (variant < 2 ? new Vector2(variant == 0 ? -20 : 20, 0) :
                    new Vector2(0, (variant == 2 ? 20 : 40) * activity.Gravity));
                activity.BlockedAt = 0;
                actor.Behavior.Navigator.IntentChanged(actor.Mobility);
                return;
            }
            activity.Status = "等待协助前往钓位";
            if (!activity.Seat.HasValue && activity.RetryOriginalAt == 0) activity.RetryOriginalAt = now + 180;
            if (!activity.AnnouncedBlocked && SayFishing(actor, "我过不去，帮我一下")) activity.AnnouncedBlocked = true;
        }

        private void AfterFishingBody(Actor actor)
        {
            var activity = actor.Fishing;
            if (activity == null || !activity.SeatPending || !(activity.Seat is Point seat) || actor.Body.dead) return;
            uint now = Main.GameUpdateCount;
            if (unchecked((int)(now - activity.NextSeat)) < 0) return;
            var body = actor.Body;
            if (body.controlLeft || body.controlRight || body.controlDown || body.controlUp || body.controlJump || body.controlUseItem ||
                body.pulley || body.CCed || body.noItems || !FreeHand(body)) return;
            activity.NextSeat = now + 15;
            bool ownerOccupies = SameFishingSeat(owner, seat);
            if (ownerOccupies || Main.sittingManager == null || Main.sittingManager.GetNextPlayerStackIndexInCoords(seat) >= 2)
            {
                activity.Status = "等座位空出";
                if (!activity.AnnouncedSeat && SayFishing(actor, "椅子让一下，我要坐")) activity.AnnouncedSeat = true;
                return;
            }
            if (ReadFishingTile(seat.X, seat.Y) is Tile tile && tile.active() && tile.type == activity.SeatType &&
                tile.frameX == activity.SeatFrameX && tile.frameY == activity.SeatFrameY &&
                ObjectPermitted(seat.X, seat.Y, ZoneKind.Interact) &&
                PlayerSittingHelper.GetSittingTargetInfo(body, seat.X, seat.Y, out _, out Vector2 sitting, out _, out _) &&
                (!CompanionZoneMotion.Enabled || !CompanionZoneMotion.Swept(body, body.position, sitting - new Vector2(body.width * .5f, body.height))) &&
                body.IsWithinSnappngRangeToTile(seat.X, seat.Y, PlayerSittingHelper.ChairSittingMaxDistance))
            {
                // The original chair interaction uses this same method and
                // range. Run after UpdateSitting so the native stack records
                // this body only once in the current gameplay step.
                using (CompanionHooks.Enter(actor, seat.ToWorldCoordinates())) body.sitting.SitDown(body, seat.X, seat.Y);
                activity.Seated = SameFishingSeat(body, seat);
            }
        }

        private static Tile ReadFishingTile(int x, int y)
        {
            if (Main.tile == null || x < 1 || y < 1 || x >= Main.maxTilesX - 1 || y >= Main.maxTilesY - 1 ||
                Main.netMode == 1 && (Main.sectionManager == null || !Main.sectionManager.TileLoaded(x, y))) return null;
            return Main.tile[x, y];
        }

        private void AdvanceFishingSearch(Actor actor)
        {
            var activity = actor.Fishing;
            if (!activity.Hold || activity.SeatPending || activity.Water == null) return;
            if (activity.RankedAdmissionRequired && RankedFishingGearPending(actor, activity)) return;
            if (activity.RequestTerrain == null)
                activity.RequestTerrain = point =>
                {
                    RegisterFishingTerrain(actor, point, activity);
                    if (activity.RequestedSections == null) activity.RequestedSections = new HashSet<Point>();
                    activity.RequestedSections.Add(new Point(Netplay.GetSectionX(point.X) * Main.sectionWidth,
                        Netplay.GetSectionY(point.Y) * Main.sectionHeight));
                    if (!activity.SurveyDependency.HasValue || FishingTerrainExhausted(actor, activity.SurveyDependency.Value, activity))
                        activity.SurveyDependency = point;
                };
            activity.SurveyDependency = null;
            activity.WaterTerrainPending = false;
            if (activity.RequiredSiteBiome != null)
            {
                if (!ReadActorEnvironment(actor, exactOrigin: true))
                {
                    if (MissingEnvironmentSection(actor.Body.Center.ToTileCoordinates()) is Point missing)
                    {
                        RegisterFishingTerrain(actor, missing, activity);
                        activity.SurveyDependency = missing;
                    }
                    activity.WaterTerrainPending = true;
                    activity.Status = "正在等待当前钓位的原版群系资料。";
                    return;
                }
                if (!OriginalSiteBiome(actor.Body, activity.RequiredSiteBiome))
                {
                    if (!activity.SiteBiomeMismatch) { StopFishingLine(actor); activity.ResetWater(activity.Water.Center); }
                    activity.SiteBiomeMismatch = true;
                    activity.Status = "原版群系已变化，正在等待符合条件的钓位。";
                    return;
                }
            }
            activity.SiteBiomeMismatch = false;
            var water = activity.Water;
            uint now = Main.GameUpdateCount;
            var line = actor.FishingLine;
            if (FishingCastInFlight(actor, activity) && activity.Cast?.Found == true)
            {
                // An issued cast has its own native trajectory. The old
                // prediction/read stamps can demand new pond evidence, but
                // cannot order a hand switch without a material failure.
                if (!line.PullReceived && !line.Cutting && !RecheckNativeFishingPond(actor, activity, now))
                {
                    StopFishingLine(actor);
                    activity.ResetWater(water.Center);
                    activity.Status = "正在重新寻找可钓水域";
                }
                return;
            }
            if (activity.RequiredPond != null && activity.RequiredSiteWater is Point required &&
                !PondObservationCurrent(activity.RequiredPond))
            {
                StopFishingLine(actor);
                activity.RequiredPond = NewPondObservation(required);
                activity.RequiredPondMeasuring = true;
                activity.ResetWater(water.Center);
                water = activity.Water;
            }
            else if (activity.Pond != null && !PondObservationCurrent(activity.Pond))
            {
                StopFishingLine(actor);
                activity.ResetWater(water.Center);
                water = activity.Water;
            }
            if (activity.NextFreshSearch != 0)
            {
                if (unchecked((int)(now - activity.NextFreshSearch)) < 0) return;
                activity.ResetWater(water.Center);
                water = activity.Water;
            }
            if (activity.RetryUnconfirmedAt != 0)
            {
                if (unchecked((int)(now - activity.RetryUnconfirmedAt)) < 0) return;
                activity.ResetCandidates();
            }
            if (activity.AwaitingTile is Point pending)
            {
                if (ReadFishingTile(pending.X, pending.Y) == null)
                {
                    RegisterFishingTerrain(actor, pending, activity);
                    activity.Status = "等待水域地形";
                    return;
                }
                activity.AwaitingTile = null;
            }

            int budget = CompanionFishingWater.ScanBudget;
            if (activity.RequiredPondMeasuring)
            {
                if (activity.RequiredPond.ValidateMinimum(ref budget, activity.ReadWaterTile) != CompanionFishingWater.Result.Ready) return;
                activity.RequiredPondMeasuring = false;
            }
            RecheckUnissuedFishingComparison(actor, activity);
            if (activity.Cast?.Found == true)
            {
                var definitiveRow = activity.RequiredSiteScope?.ClipWetRow(activity.Pond.SurfaceBounds) ?? activity.Pond.SurfaceBounds;
                if (activity.PondLinks.TryGetValue(definitiveRow, out var activeLink) &&
                    !PondLinkCurrent(activeLink, activity.RequiredPond, activity.Pond) ||
                    !RecheckFishingWater(activity, now, ref budget))
                {
                    // Finish the original native line normally before any
                    // other pond earns a new cast within the original circle.
                    StopFishingLine(actor);
                    activity.ResetWater(water.Center);
                    activity.Status = "正在重新寻找可钓水域";
                }
                return;
            }
            FishingActivityBait(actor, out int baitPower, out _);
            if (baitPower <= 0) return;
            if (!TryFishingRod(actor, activity.RequiredSiteLiquid, out var activeRod)) return;
            var body = actor.Body;
            var origin = body.RotatedRelativePoint(body.MountedCenter);
            var capability = new FishingCastCapability(body, activeRod);
            if (activity.FailedArcCapability?.Equals(capability) != true ||
                Vector2.DistanceSquared(activity.FailedArcOrigin, origin) > 9)
            {
                if (activity.FailedArcCapability.HasValue) activity.ResetCandidates();
                activity.FailedArcCapability = capability;
                activity.FailedArcOrigin = origin;
            }
            activity.Status = "正在寻找可钓水域";
            // A different candidate's trajectory can take several turns. Keep
            // existing section claims alive without redoing deferred probes.
            if (activity.RequestedSections != null)
            {
                activity.RequestedSections.RemoveWhere(cell => WorldTileKnowledge.CellKnown(cell.X, cell.Y));
                foreach (var section in activity.RequestedSections)
                {
                    RegisterFishingTerrain(actor, section, activity);
                    if (!activity.SurveyDependency.HasValue || FishingTerrainExhausted(actor, activity.SurveyDependency.Value, activity))
                        activity.SurveyDependency = section;
                }
            }
            int deferredChecks = Math.Min(FishingActivity.DeferredChecksPerTurn, activity.DeferredSurfaces?.Count ?? 0);
            // Already published surfaces can resume before a newly received
            // section adds and sorts its remaining survey entries.
            if (!activity.Scanned && deferredChecks > 0) activity.SelectSurface(ref deferredChecks, ref budget);
            if (!activity.Scanned && activity.ActiveCandidate < 0)
            {
                if (!TryFishingRod(actor, -1, out _)) return;
                if (water.AdvanceAroundGaps(ref budget, ReadFishingTile, activity.RequestTerrain) != CompanionFishingWater.Result.Ready) return;
                activity.Scanned = true;
            }
            while (budget > 0)
            {
                activity.SelectSurface(ref deferredChecks, ref budget);
                if (activity.ActiveCandidate < 0) break;
                var entry = water.Entries[activity.ActiveCandidate];
                if (activity.RequiredSiteScope?.Includes(entry.Cell) == false)
                {
                    activity.FinishSurface();
                    budget--;
                    continue;
                }
                if (activity.Pond == null)
                {
                    if (activity.RequiredPond?.Contains(entry.Cell.X, entry.Cell.Y) == true)
                        activity.Pond = activity.RequiredPond;
                    if (activity.Pond == null)
                        foreach (var known in activity.Measured)
                            if (known.Contains(entry.Cell.X, entry.Cell.Y) && PondObservationCurrent(known)) { activity.Pond = known; break; }
                    if (activity.Pond == null)
                    {
                        var measuring = activity.Measuring = ContinuePondObservation(activity.Measuring, entry.Cell);
                        var measured = measuring.ValidateMinimum(ref budget, activity.ReadWaterTile, activity.Duke == null ? 75 : 1001);
                        if (measured == CompanionFishingWater.Result.Pending) return;
                        if (measured == CompanionFishingWater.Result.Unknown) { activity.DeferSurface(); continue; }
                        activity.Measured.Add(measuring);
                        activity.Pond = measuring;
                        activity.Measuring = null;
                    }
                }
                else if (!PondObservationCurrent(activity.Pond))
                {
                    activity.Measuring = activity.Pond = null;
                    activity.Linking = null;
                    activity.Cast = null;
                    continue;
                }
                var target = activity.RequiredSiteScope?.ClipWetRow(activity.Pond.SurfaceBounds) ?? activity.Pond.SurfaceBounds;
                bool connected = !activity.RequiredSiteWater.HasValue || activity.Pond == activity.RequiredPond;
                if (!connected && activity.RequiredPond?.Eligible == true && activity.Pond.Eligible)
                {
                    if (activity.PondLinks.TryGetValue(target, out var priorLink) &&
                        PondLinkCurrent(priorLink, activity.RequiredPond, activity.Pond))
                        connected = priorLink.Connected;
                    else
                    {
                        var linking = activity.Linking = CurrentPondLink(activity.Linking, activity.RequiredPond, activity.Pond);
                        var linked = linking.Advance(ref budget, ReadFishingTile);
                        if (linked == CompanionFishingWater.Result.Pending) return;
                        if (linked == CompanionFishingWater.Result.Unknown)
                        {
                            activity.AwaitingTile = linking.Missing;
                            activity.DeferSurface();
                            continue;
                        }
                        connected = linking.Connected;
                        activity.PondLinks[target] = linking;
                        activity.Linking = null;
                    }
                }
                int side = entry.Surface.X < origin.X ? -1 : 1;
                var sector = (target, side);
                if (connected &&
                    activity.Pond.Eligible && (activity.RequiredSiteLiquid < 0 || activity.Pond.Liquid == activity.RequiredSiteLiquid) &&
                    (activity.Duke == null || activity.Pond.Count > 1000 && activity.Pond.Liquid == 0 &&
                    DukeCoastalColumn(entry.Cell.X)) && TryFishingRod(actor, activity.Pond.Liquid, out var rod))
                {
                    if (activity.Cast == null || !activity.Cast.Matches(actor.Body, rod) ||
                        activity.Cast.Ranked && !activity.RankedAdmissionReceived &&
                        !activity.Cast.ComparisonTerrainCurrent(SharedWorldMemory))
                    {
                        // Uniform angles cover the whole eligible row on
                        // this side. Aim at the reference-facing exposed
                        // column first when it is actually within reach.
                        activity.CompareSiteCast |= activity.RankedAdmissionRequired && !activity.RankedAdmissionReceived;
                        var aimEntry = entry;
                        if (activity.CompareSiteCast && activity.RequiredSiteScope is SiteSpec scope &&
                            target.Width > 0 && !activity.FailedArcs.Contains(sector))
                        {
                            var facing = new Point(ClosestSiteColumn(target, scope.Center.X), target.Y);
                            if (CompanionFishingWater.TryReadSurfaceEntry(facing, water.Center, ReadFishingTile, out var nearer, out var missing) &&
                                (nearer.Surface.X < origin.X ? -1 : 1) == side)
                                aimEntry = nearer;
                            if (missing is Point cell) activity.RequestTerrain(cell);
                        }
                        activity.Cast = new CompanionFishingCast(actor.Body, rod, aimEntry, target,
                            sweepAngles: !activity.FailedArcs.Contains(sector),
                            reference: activity.CompareSiteCast ? activity.RequiredSiteScope?.Center : null,
                            rejections: activity.ArcRejections)
                        { TerrainRevision = SharedWorldMemory?.SiteTerrainStamp ?? 0 };
                    }
                    var castResult = activity.Cast.AdvanceAvailable(ReadFishingTile, activity.RequestTerrain,
                        terrain: SharedWorldMemory);
                    if (castResult != CompanionFishingWater.Result.Ready)
                    {
                        if (castResult == CompanionFishingWater.Result.Unknown) activity.DeferSurface();
                        return;
                    }
                    // FinishSurface clears the angle cursor. The site's
                    // parent still needs every result that excluded a cast.
                    activity.RememberCastReads();
                    var castBounds = activity.Cast.ReadBounds;
                    if (castBounds is Rectangle castArea)
                        activity.CastSearchBounds = activity.CastSearchBounds is Rectangle prior ? Rectangle.Union(prior, castArea) : castArea;
                    if (activity.Cast.Found)
                    {
                        if (activity.Seated && activity.SeatType != 89 && activity.SeatType != 102 && actor.Body.direction != activity.Cast.Facing)
                        {
                            DropFishingSeat(actor);
                            SayFishing(actor, "这张椅子的朝向不好抛竿，我在旁边站着钓。");
                            return;
                        }
                        activity.NextTerrain = now + 90;
                        activity.NextPondCheck = now + 120;
                        activity.Status = "正在钓鱼";
                        return;
                    }
                    // A trajectory slice has its own cap. Do not start a
                    // second candidate's trajectory on the same granted turn.
                    activity.FailedArcs.Add(sector);
                    activity.FinishSurface();
                    return;
                }
                activity.FinishSurface();
                budget--;
            }
            if (activity.ActiveCandidate >= 0 || activity.Candidate < water.PublishedCount) return;
            if (water.HasGaps || activity.DeferredSurfaces?.Count > 0)
            {
                activity.Scanned = !water.HasGaps;
                activity.WaterTerrainPending = true;
                activity.Status = "等待原版水面地形";
                return;
            }
            if (activity.TransientCastFailure)
            {
                // No complete proof rules out this bank when a predicted
                // cast failed to produce a solid native result. Give other
                // arcs their normal turns first, then retry the free hand.
                activity.RetryUnconfirmedAt = now + 120;
                activity.Status = "原版浮漂尚未确认，稍后重试。";
                return;
            }
            activity.SiteWaterExhausted = activity.RequiredSiteWater.HasValue;
            activity.Status = "附近没有可钓水域";
            if (!activity.SiteWaterExhausted) activity.NextFreshSearch = now + 300;
            if (!activity.AnnouncedWater && SayFishing(actor, "附近20格没有可达的能钓鱼的水域")) activity.AnnouncedWater = true;
        }

        private CompanionFishingWater.PondLink CurrentPondLink(CompanionFishingWater.PondLink proof,
            CompanionFishingWater.Pond source, CompanionFishingWater.Pond target)
        {
            // A later slice may extend these bounds, but it cannot certify
            // cells read before a relevant edit using the new terrain stamp.
            return PondLinkCurrent(proof, source, target) ? proof : new CompanionFishingWater.PondLink(source, target)
                { TerrainRevision = SharedWorldMemory?.SiteTerrainStamp ?? 0 };
        }

        private bool PondLinkCurrent(CompanionFishingWater.PondLink proof, CompanionFishingWater.Pond source, CompanionFishingWater.Pond target)
        {
            if (proof == null || proof.Source != source || proof.Target != target ||
                !PondObservationCurrent(source) || !PondObservationCurrent(target) ||
                SharedWorldMemory?.SiteTerrainChanged(proof.ProofBounds, proof.TerrainRevision) == true) return false;
            proof.TerrainRevision = SharedWorldMemory?.SiteTerrainStamp ?? 0;
            return true;
        }

        private bool CurrentFishingPondEvidence(FishingActivity activity)
        {
            if (!PondObservationCurrent(activity.Pond)) return false;
            if (!activity.RequiredSiteWater.HasValue) return true;
            if (activity.RequiredPondMeasuring || !PondObservationCurrent(activity.RequiredPond)) return false;
            if (activity.Pond == activity.RequiredPond) return true;
            var row = activity.RequiredSiteScope?.ClipWetRow(activity.Pond.SurfaceBounds) ?? activity.Pond.SurfaceBounds;
            return activity.PondLinks.TryGetValue(row, out var link) && link.Connected &&
                PondLinkCurrent(link, activity.RequiredPond, activity.Pond);
        }

        private bool FishingLinePondReady(FishingActivity activity) =>
            !activity.NativePondPending && CurrentFishingPondEvidence(activity);

        private bool RecheckNativeFishingPond(Actor actor, FishingActivity activity, uint now)
        {
            bool stale = !CurrentFishingPondEvidence(activity);
            if (!stale && !activity.NativePondPending && unchecked((int)(now - activity.NextPondCheck)) < 0) return true;
            activity.NativePondPending = true;
            if (activity.AwaitingTile is Point pending)
            {
                if (ReadFishingTile(pending.X, pending.Y) == null)
                {
                    RegisterFishingTerrain(actor, pending, activity);
                    return true;
                }
                activity.AwaitingTile = null;
            }

            int budget = CompanionFishingWater.ScanBudget;
            int minimum = activity.Duke == null ? 75 : 1001;
            var original = activity.Pond;
            var required = activity.RequiredPond;
            var checkedRequired = required;
            // The wet row is the cast's original target; do not run a
            // radius search here or accept a different/new liquid type.
            if (required != null && !PondObservationCurrent(required))
            {
                checkedRequired = activity.RecheckingRequiredPond = ContinuePondObservation(activity.RecheckingRequiredPond, required.Start);
                var tile = activity.ReadWaterTile(required.Start.X, required.Start.Y);
                if (tile == null) return true;
                if (!CompanionFishingWater.MeasureTile(tile) || tile.liquidType() != required.Liquid) return false;
                if (checkedRequired.ValidateMinimum(ref budget, activity.ReadWaterTile) != CompanionFishingWater.Result.Ready) return true;
                if (!checkedRequired.Eligible) return false;
            }
            var measuring = activity.RecheckingPond = ContinuePondObservation(activity.RecheckingPond, activity.Cast.WetCell);
            if (measuring.ValidateMinimum(ref budget, activity.ReadWaterTile, minimum) != CompanionFishingWater.Result.Ready) return true;
            if (measuring.Count < minimum || measuring.Liquid != original.Liquid) return false;

            CompanionFishingWater.PondLink checkedLink = null;
            if (required != null && original != required)
            {
                checkedLink = activity.RecheckLink = CurrentPondLink(activity.RecheckLink, checkedRequired, measuring);
                var proof = checkedLink.Advance(ref budget, activity.ReadWaterTile);
                if (proof == CompanionFishingWater.Result.Unknown) activity.AwaitingTile = checkedLink.Missing;
                if (proof != CompanionFishingWater.Result.Ready) return true;
                if (!checkedLink.Connected) return false;
            }
            activity.Pond = measuring;
            if (required == original) activity.RequiredPond = measuring;
            else if (required != null)
            {
                activity.RequiredPond = checkedRequired;
                var row = activity.RequiredSiteScope?.ClipWetRow(measuring.SurfaceBounds) ?? measuring.SurfaceBounds;
                activity.PondLinks[row] = checkedLink;
            }
            activity.NativePondPending = false;
            activity.RecheckingPond = activity.RecheckingRequiredPond = null;
            activity.RecheckLink = null;
            activity.NextPondCheck = now + 120;
            return true;
        }

        private bool RecheckFishingWater(FishingActivity activity, uint now, ref int budget)
        {
            if (unchecked((int)(now - activity.NextTerrain)) >= 0)
            {
                activity.NextTerrain = now + 90;
                if (!activity.Cast.TerrainCurrent(activity.ReadWaterTile))
                {
                    if (activity.AwaitingTile.HasValue) activity.NextTerrain = now;
                    else return false;
                    return true;
                }
            }
            if (unchecked((int)(now - activity.NextPondCheck)) < 0) return true;
            if (activity.RequiredSiteWater is Point site)
            {
                var tile = activity.ReadWaterTile(site.X, site.Y);
                if (tile == null) return true;
                if (!CompanionFishingWater.MeasureTile(tile) || tile.liquidType() != activity.RequiredSiteLiquid) return false;
            }
            var measuring = ContinuePondObservation(activity.RecheckingPond, activity.Cast.WetCell);
            if (activity.RecheckingPond != measuring) activity.RecheckLink = null;
            activity.RecheckingPond = measuring;
            int minimum = activity.Duke == null ? 75 : 1001;
            if (activity.RecheckLink == null &&
                measuring.ValidateMinimum(ref budget, activity.ReadWaterTile,minimum) != CompanionFishingWater.Result.Ready) return true;
            bool valid = measuring.Count >= minimum && (activity.Duke == null || measuring.Liquid == 0);
            if (valid && activity.RequiredPond != null)
            {
                var link = activity.RecheckLink = CurrentPondLink(activity.RecheckLink, activity.RequiredPond, measuring);
                var proof = link.Advance(ref budget, ReadFishingTile);
                if (proof == CompanionFishingWater.Result.Unknown) activity.AwaitingTile = link.Missing;
                if (proof != CompanionFishingWater.Result.Ready) return true;
                valid = link.Connected;
            }
            activity.RecheckingPond = null;
            activity.RecheckLink = null;
            activity.NextPondCheck = now + 120;
            return valid;
        }

        private void RecheckUnissuedFishingComparison(Actor actor, FishingActivity activity)
        {
            if (activity.Cast?.Ranked != true || activity.RankedAdmissionReceived ||
                FishingCastInFlight(actor, activity) || activity.Cast.ComparisonTerrainCurrent(SharedWorldMemory)) return;
            // A parent recheck must not be allowed to submit the same Found
            // cast: its earlier cursor already skipped an expired angle.
            activity.ResetCandidates();
            activity.CastSearchBounds = null;
            activity.CompareSiteCast = true;
        }

        private bool TryFishingAim(Actor actor, Item rod, out Vector2 aim)
        {
            var activity = actor.Fishing;
            aim = default;
            if (activity != null) RefreshSiteCastAdmission(actor, activity);
            var cast = activity?.Cast;
            if (activity == null || !activity.Hold || activity.SeatPending || activity.AwaitingTile.HasValue || activity.WaterTerrainPending ||
                activity.RankedAdmissionRequired && RankedFishingGearPending(actor, activity) ||
                activity.RecheckingPond != null || activity.CompareSiteCast || cast?.Found != true || !CurrentFishingPondEvidence(activity)) return false;
            if (!cast.Matches(actor.Body, rod) || cast.ReusedRejection && !cast.MatchesLaunchPose(actor.Body))
            {
                activity.Cast = null;
                activity.CompareSiteCast |= activity.RankedAdmissionRequired && !activity.RankedAdmissionReceived;
                activity.CastConfirmed = false;
                return false;
            }
            if (cast.Ranked && !activity.RankedAdmissionReceived && !cast.TerrainCurrent(activity.ReadWaterTile))
            {
                if (!activity.AwaitingTile.HasValue)
                {
                    activity.Cast = null;
                    activity.CompareSiteCast = true;
                }
                return false;
            }
            aim = cast.Aim;
            activity.CastConfirmed = false;
            return true;
        }

        private void FishingCastUnconfirmed(Actor actor, CompanionFishingLine line)
        {
            var activity = actor.Fishing;
            if (activity == null || activity.CastConfirmed || !ReferenceEquals(activity, line.CastActivity)) return;
            if (activity.Cast is CompanionFishingCast cast && ReferenceEquals(cast, line.IssuedCast))
            {
                if (!line.SawNativeBirth && activity.RequiredSiteWater.HasValue)
                {
                    // The original receipt window expired with no owned
                    // projectile. This says nothing about the other angles.
                    activity.FinishSurface();
                    activity.RetryUnconfirmedAt = Main.GameUpdateCount + 120;
                    activity.Status = "未观察到原版浮漂，正在核对下一处机会。";
                    return;
                }
                if (cast.Ranked && !activity.RankedAdmissionReceived)
                {
                    activity.CompareSiteCast = true;
                    if (line.RankedWetMismatch && line.CastExactPose && line.FlightBounds is Rectangle traced &&
                        cast.WinningReadBounds is Rectangle predicted &&
                        SharedWorldMemory?.SiteTerrainChanged(traced, line.CastTerrainRevision) != true &&
                        SharedWorldMemory?.SiteTerrainChanged(predicted, line.CastTerrainRevision) != true)
                    {
                        cast.Reject(traced, line.CastTerrainRevision);
                        activity.RememberCastReads();
                        return;
                    }
                }
                if (activity.RequiredSiteWater.HasValue) activity.TransientCastFailure = true;
                cast.Reject();
            }
        }

        private bool FishingEnteredLiquid(Actor actor, Projectile bobber)
        {
            var activity = actor.Fishing;
            if (activity != null) RefreshSiteCastAdmission(actor, activity);
            if (activity?.Pond == null || activity.Cast?.Found != true || !bobber.wet || bobber.shimmerWet ||
                activity.CompareSiteCast || !CurrentFishingPondEvidence(activity)) return false;
            var cell = bobber.Center.ToTileCoordinates();
            int row = activity.Pond.Row;
            if (Math.Abs(cell.Y - row) > 1 || !activity.Pond.Contains(cell.X, row)) return false;
            if (activity.RequiredSiteScope?.Includes(new Point(cell.X, row)) == false) return false;
            // Ranking describes the first native wet column. A different
            // column does not settle that comparison; the ordinary outlet
            // retires the unconfirmed float and tries another bounded angle.
            var tile = ReadFishingTile(cell.X, row);
            if (!CompanionFishingWater.MeasureTile(tile)) return false;
            int wetType = bobber.lavaWet ? 1 : bobber.honeyWet ? 2 : 0;
            if (activity.RequiredSiteLiquid >= 0 &&
                (wetType != activity.RequiredSiteLiquid || tile.liquidType() != activity.RequiredSiteLiquid)) return false;
            if (wetType != activity.Pond.Liquid || !CompanionFishingWater.WithinCircle(activity.Water.Center,
                new Vector2(bobber.Center.X, (row + 1) * 16 - tile.liquid / 16))) return false;
            if (activity.Cast.Ranked && !activity.RankedAdmissionReceived && cell.X != activity.Cast.WetCell.X)
            {
                actor.FishingLine.RankedWetMismatch = true;
                return false;
            }
            activity.CastConfirmed = true;
            activity.RankedAdmissionReceived |= activity.Cast.Ranked;
            var notified = activity.ChatCastConfirmed;
            activity.ChatCastConfirmed = null;
            notified?.Invoke();
            activity.AnnouncedWater = false;
            if (!activity.Reported && SayFishing(actor, FishingLocationText(actor.Body, wetType))) activity.Reported = true;
            return true;
        }

        private void FishingNeedsGear(Actor actor, bool rod, bool bait)
        {
            var activity = actor.Fishing;
            if (activity == null || !activity.Hold || activity.SeatPending) return;
            int notice = rod ? 1 : bait ? 2 : 0;
            if (!bait) activity.ChatBaitAnnounced = false;
            if (notice == 0) { activity.GearNotice = 0; return; }
            activity.Status = rod ? "缺少鱼竿" : "缺少可用鱼饵";
            if (notice == 2 && activity.ChatNeedsBait != null)
            {
                if (!activity.ChatBaitAnnounced) activity.ChatNeedsBait();
                activity.ChatBaitAnnounced = true;
                activity.GearNotice = notice;
                return;
            }
            if (activity.GearNotice != notice && SayFishing(actor, rod ? "我需要一根鱼竿。" : "我需要可用的鱼饵。")) activity.GearNotice = notice;
        }

        private static string FishingLocationText(Player body, int liquid)
        {
            var zones = new List<string>(4);
            if (body.ZoneSnow) zones.Add("雪地");
            if (body.ZoneJungle) zones.Add("丛林");
            if (body.ZoneDesert) zones.Add("沙漠");
            if (body.ZoneHallow) zones.Add("神圣之地");
            if (body.ZoneCorrupt) zones.Add("腐化之地");
            if (body.ZoneCrimson) zones.Add("猩红之地");
            if (body.ZoneGlowshroom) zones.Add("发光蘑菇地");
            if (body.ZoneBeach) zones.Add("海洋");
            if (body.ZoneDungeon) zones.Add("地牢");
            if (zones.Count == 0 && body.ZoneOverworldHeight) zones.Add("森林");
            string depth = body.ZoneUnderworldHeight ? "地狱" : body.ZoneRockLayerHeight ? "洞穴" :
                body.ZoneDirtLayerHeight ? "地下" : body.ZoneSkyHeight ? "太空" : "地表";
            if (zones.Count == 0 || zones.Count > 1 || zones[0] != "森林") zones.Add(depth);
            return "这里是" + String.Join("、", zones) + "，正在" + (liquid == 1 ? "熔岩" : liquid == 2 ? "蜂蜜" : "水") + "中钓鱼。";
        }

        private static bool SayFishing(Actor actor, string message)
        {
            if (Main.netMode == 0)
            {
                ChatHelper.DisplayMessage(NetworkText.FromLiteral(message), Color.White, (byte)actor.Body.whoAmI);
                return true;
            }
            if (Main.netMode != 1 || actor.Connection == null || actor.Connection.Finished) return false;
            // Text modules bypass SendData. The actor's own transport gets an
            // ordinary Say request and the native server labels the sender.
            var packet = NetTextModule.SerializeClientMessage(new ChatMessage(message));
            try
            {
                packet.ShrinkToFit();
                var frame = new byte[packet.Length];
                Buffer.BlockCopy(packet.Buffer.Data, 0, frame, 0, frame.Length);
                return actor.Connection.TrySend(frame);
            }
            catch (IOException) { return false; }
            finally { packet.Recycle(); }
        }
    }
}
