using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using JueMingR.Platform.Companions;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeCompanionWorldRepairChecks
    {
        private static Action<object> beforeNativeFishingUse, afterNativeFishingUse;
        private static void NativeFishingUseBefore(object __0) => beforeNativeFishingUse?.Invoke(__0);
        private static void NativeFishingUseAfter(object __0) => afterNativeFishingUse?.Invoke(__0);

        private sealed partial class RankedFishingProbe
        {
            private readonly object host, actor, memory;
            private readonly Player human, body;
            private readonly CompanionTaskIdentity id;
            private readonly int surface, baseline;
            private readonly Action tick, Index;
            private readonly Action<Rectangle> Pool;
            private readonly Func<int, int, object> PlaceStart;
            private readonly Func<string, object, Dictionary<string, object>, CompanionTaskSnapshot> Start;
            private readonly Action<CompanionTaskSnapshot, Projectile> RetireMeasuredLine;

            internal RankedFishingProbe(object host, Player human, Player body, object actor,
                CompanionTaskIdentity id, object memory, int surface, int baseline, Action tick, Action<Rectangle> pool,
                Func<int, int, object> placeStart, Action index,
                Func<string, object, Dictionary<string, object>, CompanionTaskSnapshot> start,
                Action<CompanionTaskSnapshot, Projectile> retireMeasuredLine)
            {
                this.host = host;
                this.human = human;
                this.body = body;
                this.actor = actor;
                this.id = id;
                this.memory = memory;
                this.surface = surface;
                this.baseline = baseline;
                this.tick = tick;
                Pool = pool;
                PlaceStart = placeStart;
                Index = index;
                Start = start;
                RetireMeasuredLine = retireMeasuredLine;
            }

            internal void CheckFishingBankAngles()
            {
                Pool(new Rectangle(210, surface, 27, 6));
                for (int x = 205; x <= 242; x++) NativeToolsChecks.Tile(x, surface - 4, TileID.Platforms);
                var anchor = PlaceStart(225, 208);
                body.Bottom = new Vector2(208 * 16 + 8, (surface - 4) * 16);
                Call(Get(actor, "Behavior"), "PositionChanged", body);
                Index();
                var task = Start("同一水池两处实际钓位与抛角接续", anchor, new Dictionary<string, object>
                { ["liquid"] = "water", ["purpose"] = "fish", ["relative_to"] = "here", ["radius"] = 40 });
                var hook = new Harmony("JueMingR.Tests.FishingAngleReceipt");
                var outlet = AccessTools.Method(host.GetType(), "TryFishingAim");
                object admitOneActivity = null;
                allowNativeSiteAim = candidate => !ReferenceEquals(candidate, actor) || admitOneActivity != null &&
                    ReferenceEquals(admitOneActivity, GetOptional(actor, "Fishing"));
                hook.Patch(outlet, prefix: new HarmonyMethod(typeof(NativeCompanionWorldRepairChecks), nameof(NativeSiteAimGate)));
                try
                {
                    var initial = AwaitForecast(null, 4300, fullyCompared: true);
                    var work = Get(Get(Get(actor, "TaskWork"), "Current"), "State");
                    var firstCast = Get(initial, "Cast");
                    var firstAim = (Vector2)Get(firstCast, "Aim");
                    var initialOrigin = (Vector2)Get(firstCast, "origin");
                    var firstFeet = (Vector2)Get(firstCast, "feet");
                    var line = Get(actor, "FishingLine");
                    var cached = GetOptional(GetOptional(work, "ArcRejections") ?? work, "Angles") as IDictionary;
                    UnconfirmedWithoutBirth();
                    Require((cached?.Count ?? 0) == 0, "a temporary missing confirmation has no reusable negative proof");

                    // Restore the fixture's identical initial native
                    // pose for the deterministic known-mismatch input.
                    RebuildAt(firstFeet);
                    var proofActivity = AwaitForecast(initial, 3300, fullyCompared: true);
                    var proofCast = Get(proofActivity, "Cast");
                    Require((Vector2)Get(proofCast, "Aim") == firstAim && (Vector2)Get(proofCast, "origin") == initialOrigin,
                        "a new activity may retry the temporarily unconfirmed angle at the same actual launch pose");
                    var losingOnly = RecordWrongNativeWet(proofActivity, proofCast);

                    int firstColumn = firstFeet.ToTileCoordinates().X;
                    int opposite = firstColumn < 225 ? 238 : 208;
                    var oppositeFeet = new Vector2(opposite * 16 + 8, (surface - 4) * 16);
                    Console.WriteLine($"DEEP196 ANGLES opposite bank from={firstFeet} supported-target={oppositeFeet}");
                    MoveBank(oppositeFeet);
                    var across = AwaitForecast(proofActivity, 2200);
                    var acrossFeet = body.Bottom;
                    Require(Math.Abs(acrossFeet.X - firstFeet.X) >= 8 * 16, "the companion visits the other bank with its real body and task travel");
                    MoveBank(firstFeet);
                    var returned = AwaitForecast(across, 2400);
                    Vector2 nativeReturn = body.Bottom;
                    Require(Vector2.Distance(nativeReturn, firstFeet) <= 20, "normal task navigation returns to the original supported bank");
                    NativeToolsChecks.Tile(68, 78, TileID.Stone);
                    Call(memory, "Mark", new Rectangle(68, 78, 1, 1), true);

                    // Physical arrivals can have different subpixels.
                    // Verify cache identity at the exact same observed
                    // supported feet; leave replacement flight vanilla.
                    RebuildAt(firstFeet);
                    var replay = AwaitForecast(returned, 1400);
                    var replacement = Get(replay, "Cast");
                    var replacementAim = (Vector2)Get(replacement, "Aim");
                    Console.WriteLine($"DEEP196 ANGLES deterministic=missing-birth+wrong-wet A={firstFeet} origin={initialOrigin} B={acrossFeet} " +
                        $"nativeReturn={nativeReturn} replayOrigin={Get(replacement, "origin")} first={firstAim} next={replacementAim} proof={cached?.Count ?? 0}");
                    Require((Vector2)Get(replacement, "origin") == initialOrigin && replacementAim != firstAim && cached?.Count == 1 &&
                        GetOptional(replacement, "ReusedRejection") is bool reused && reused,
                        "different activities at identical physical launch conditions reuse the proved negative, despite an unrelated edit");
                    admitOneActivity = replay;
                    EditOnlyRejectedFlight(line, replay, replacement, losingOnly);
                    admitOneActivity = null;
                    allowNativeSiteAim = null;
                    Projectile wet = null;
                    object issued = null;
                    for (int i = 0; i < 2600 && Read(host, id, task.TaskId).IsActive && wet == null; i++)
                    {
                        tick();
                        var possible = NativeCompanionFishingLineChecks.WetBobber(body);
                        if (!(GetOptional(line, "Confirmed") is bool confirmed) || !confirmed || possible == null) continue;
                        wet = possible;
                        issued = GetOptional(line, "IssuedCast");
                    }
                    Console.WriteLine($"DEEP196 ANGLES native replacement wet={wet?.Center.ToTileCoordinates()} issued={GetOptional(issued ?? line, "Aim")} " +
                        $"owner={wet?.owner} sameTask={Read(host, id, task.TaskId).TaskId == task.TaskId}");
                    Require(wet != null && wet.owner == body.whoAmI && wet.Center.ToTileCoordinates().X >= 211 &&
                        wet.Center.ToTileCoordinates().X <= 235 && issued != null &&
                        wet.Center.ToTileCoordinates().X == ((Point)Get(issued, "WetCell")).X,
                        "a new real ItemCheck cast wets an owned native projectile at its compared column on the same commission");
                    RetireMeasuredLine(task, wet);

                    void UnconfirmedWithoutBirth()
                    {
                        var current = Get(actor, "Fishing");
                        var arc = Get(current, "Cast");
                        var method = AccessTools.Method(host.GetType(), "FishingCastUnconfirmed");
                        Set(line, "CastActivity", current);
                        bool exact = method.GetParameters().Length == 2;
                        if (exact)
                        {
                            Set(line, "IssuedCast", arc);
                        }
                        method.Invoke(host, exact ? new[] { actor, line } : new[] { actor });
                        if (exact) AccessTools.Method(host.GetType(), "ClearFishingCastReceipt").Invoke(null, new[] { line });
                        else Set(line, "CastActivity", null);
                    }

                    Point RecordWrongNativeWet(object activity, object cast)
                    {
                        var expected = (Point)Get(cast, "WetCell");
                        var flightOnly = new Point(expected.X, expected.Y - 35);
                        bool movedIntoWater = false;
                        int displaced = expected.X < 235 ? expected.X + 1 : expected.X - 1;
                        Projectile spawned = null;
                        bool nativeWet = false;
                        var beforeProjectiles = NativeCompanionFishingLineChecks.BeforeProjectileUpdates;
                        // Move a genuinely born and already owned float just
                        // before its original Update. Original collision sets
                        // its wet bit, then the host accepts or rejects it.
                        NativeCompanionFishingLineChecks.BeforeProjectileUpdates = () =>
                        {
                            beforeProjectiles?.Invoke();
                            if (movedIntoWater || !(NativeCompanionFishingLineChecks.OwnedBobber(body) is Projectile candidate) ||
                                !ReferenceEquals(GetOptional(line, "CastActivity"), activity)) return;
                            if (spawned == null)
                            {
                                spawned = candidate;
                                admitOneActivity = null;
                                candidate.Center = flightOnly.ToWorldCoordinates();
                            }
                            else
                            {
                                movedIntoWater = true;
                                candidate.Center = new Vector2(displaced * 16 + 8, expected.Y * 16 + 9);
                            }
                            candidate.velocity = Vector2.Zero;
                        };
                        admitOneActivity = activity;
                        try
                        {
                            for (int i = 0; i < 400 && Read(host, id, task.TaskId).IsActive; i++)
                            {
                                tick();
                                if (spawned == null) continue;
                                nativeWet |= spawned.wet && spawned.Center.ToTileCoordinates().X == displaced;
                                if (!spawned.active && GetOptional(line, "CastActivity") == null) break;
                            }
                        }
                        finally
                        {
                            admitOneActivity = null;
                            NativeCompanionFishingLineChecks.BeforeProjectileUpdates = beforeProjectiles;
                        }
                        Console.WriteLine($"DEEP196 ANGLES receipt deterministic-position expected={expected.X} actual={displaced} " +
                            $"nativeWet={nativeWet} owner={spawned?.owner} retired={spawned?.active == false} proof={cached?.Count ?? 0}");
                        Require(spawned != null && spawned.owner == body.whoAmI && nativeWet && !spawned.active &&
                            GetOptional(line, "CastActivity") == null, "the wrong-column native float is observed and retired through the actual line owner");
                        return flightOnly;
                    }

                    object AwaitForecast(object previous, int limit, bool fullyCompared = false)
                    {
                        for (int i = 0; i < limit && Read(host, id, task.TaskId).IsActive; i++)
                        {
                            tick();
                            var current = GetOptional(actor, "Fishing");
                            if (current != null && !ReferenceEquals(previous, current) &&
                                (!fullyCompared || !(bool)Get(current, "CompareSiteCast")) &&
                                GetOptional(current, "Cast") is object arc && (bool)Get(arc, "Found")) return current;
                        }
                        throw new InvalidOperationException("a real stance did not prepare a next forecast: " +
                            body.Bottom + " " + Read(host, id, task.TaskId).Detail);
                    }

                    void RebuildAt(Vector2 feet)
                    {
                        body.Bottom = feet;
                        body.velocity = Vector2.Zero;
                        Call(Get(actor, "Behavior"), "PositionChanged", body);
                        MoveBank(feet, arrived: true);
                    }

                    void MoveBank(Vector2 feet, bool arrived = false)
                    {
                        var column = feet.ToTileCoordinates();
                        var arrival = Activator.CreateInstance(AccessTools.Inner(host.GetType(), "ArrivalSearch"), true);
                        Set(arrival, "X", column.X);
                        Set(arrival, "Y", surface);
                        Set(arrival, "HorizontalRadius", 20);
                        Set(arrival, "VerticalRadius", 12);
                        Set(arrival, "ResourceBounds", new Rectangle(211, surface, 25, 1));
                        Set(arrival, "SiteWater", new Point(224, surface));
                        Call(host, "MoveSiteFishingBank", actor, work, 0, arrival);
                        var travel = Activator.CreateInstance(AccessTools.Inner(host.GetType(), "TaskTravel"), true);
                        Set(travel, "Feet", feet);
                        Set(travel, "Arrived", arrived);
                        Call(host, "SetTaskTravel", actor, travel);
                    }
                }
                finally
                {
                    allowNativeSiteAim = null;
                    hook.Unpatch(outlet, HarmonyPatchType.Prefix, hook.Id);
                }
            }

            internal void CheckFishingRodRank()
            {
                Pool(new Rectangle(210, surface, 27, 6));
                Pool(new Rectangle(256, surface, 14, 7));
                // From the east, water A is closer to the reference but
                // its cast from the eastern approach must clear a tall bank.
                for (int x = 236; x <= 237; x++)
                    for (int y = 117; y < baseline; y++) NativeToolsChecks.Tile(x, y, TileID.Stone);
                var scope = new Dictionary<string, object>
                { ["liquid"] = "water", ["purpose"] = "fish", ["relative_to"] = "here", ["radius"] = 40 };
                var oldItem = human.inventory[24];
                var oldMouse = Main.mouseItem;
                var anchor = PlaceStart(245, 246);
                Index();
                Main.mouseItem = new Item();
                try
                {
                    var before = Start("先验证原竿最近合法水面", anchor, scope);
                    var oldWet = FirstWet(before, 6400, out int oldFrames);
                    int oldX = oldWet?.Center.ToTileCoordinates().X ?? -1;
                    Console.WriteLine($"DEEP196 ROD original wood wet={oldX} frames={oldFrames} feet={body.Bottom} detail={Read(host, id, before.TaskId).Detail}");
                    Require(oldX >= 257 && oldX <= 268, "the original wood rod actually reaches B first");
                    var oldLine = Get(actor, "FishingLine");
                    var oldActivity = Get(oldLine, "CastActivity");
                    var oldRod = Get(oldLine, "Rod");
                    var floatKey = oldWet.key;
                    Trade(ItemID.SittingDucksFishingRod);
                    for (int i = 0; i < 28; i++) tick();
                    bool sameOldLine = (bool)Get(oldLine, "Confirmed") && ReferenceEquals(Get(oldLine, "CastActivity"), oldActivity) &&
                        ReferenceEquals(Get(oldLine, "Rod"), oldRod) && NativeCompanionFishingLineChecks.WetBobber(body)?.key.Equals(floatKey) == true;
                    Console.WriteLine($"DEEP196 ROD live handoff retained-projectile-activity-and-rod={sameOldLine} ticks=28");
                    Require(sameOldLine,
                        "a genuine stronger rod handoff does not reassign the native live old float");
                    RetireMeasuredLine(before, oldWet);

                    anchor = PlaceStart(245, 246);
                    var next = Start("留原任务重新比较已交接的实物渔具", anchor, scope);
                    var outlet = AccessTools.Method(host.GetType(), "TryFishingAim");
                    var nativeUse = AccessTools.Method(host.GetType(), "PrepareFishingUse");
                    var hook = new Harmony("JueMingR.Tests.RankedSiteRodTrade");
                    int pendingB = -1, handoffAt = -1;
                    bool atNativeRelease = false, staleRodBlocked = false;
                    object originalPond = null;
                    object unchangedWork = null;
                    object originalCast = null;
                    object originalCandidate = null;
                    uint dirtAt = 0;
                    allowNativeSiteAim = onActor =>
                    {
                        if (!ReferenceEquals(onActor, actor) || handoffAt >= 0 ||
                            !(GetOptional(actor, "Fishing") is object activity) ||
                            !(GetOptional(activity, "Cast") is object arc) || !(bool)Get(arc, "Found") ||
                            (bool)Get(activity, "CompareSiteCast")) return true;
                        var wet = (Point)Get(arc, "WetCell");
                        if (wet.X < 257 || wet.X > 268) return true;
                        object work = Get(Get(Get(actor, "TaskWork"), "Current"), "State");
                        if (pendingB < 0)
                        {
                            pendingB = wet.X;
                            originalPond = Get(work, "Pond");
                            unchangedWork = work;
                            originalCast = arc;
                            originalCandidate = Get(work, "Chosen");
                            Trade(ItemID.DirtBlock);
                            dirtAt = Main.GameUpdateCount;
                            return false;
                        }
                        if (Main.GameUpdateCount == dirtAt) return false;
                        Require(ReferenceEquals(work, unchangedWork) && ReferenceEquals(Get(work, "Pond"), originalPond) &&
                            ReferenceEquals(arc, originalCast), "an unrelated actual backpack transfer keeps the executable trajectory through a real update");
                        // Both handoffs reach the real inventory outlet
                        // before the host can publish a new native cast.
                        Trade(ItemID.SittingDucksFishingRod);
                        handoffAt = (int)Main.GameUpdateCount;
                        // Exercise a source that has not invalidated the
                        // selection cache yet, using the genuinely handed
                        // over item and an already authorized B trajectory.
                        Set(oldLine, "NextRodScan", Main.GameUpdateCount + 24u);
                        Console.WriteLine($"DEEP196 ROD trade before native use x={wet.X} frame={handoffAt} feet={body.Bottom}");
                        return true;
                    };
                    beforeNativeFishingUse = candidate =>
                    {
                        if (!ReferenceEquals(candidate, actor) || handoffAt < 0 || staleRodBlocked ||
                            Get(oldLine, "Staged").ToString() != "Cast" || !ReferenceEquals(GetOptional(oldLine, "Rod"), body.inventory[0]) ||
                            body.inventory[0].type != ItemID.WoodFishingPole) return;
                        atNativeRelease = true;
                    };
                    afterNativeFishingUse = candidate =>
                    {
                        if (!ReferenceEquals(candidate, actor) || !atNativeRelease) return;
                        atNativeRelease = false;
                        staleRodBlocked = Get(oldLine, "Issued").ToString() != "Cast" &&
                            GetOptional(oldLine, "Rod") is Item selected && selected.type == ItemID.SittingDucksFishingRod;
                        Require(staleRodBlocked, "the actual native use boundary rejects the still-cached wood selection after the real handoff");
                        Console.WriteLine("DEEP196 ROD native use rejected stale wood cache and found the actual new rod");
                    };
                    hook.Patch(outlet, prefix: new HarmonyMethod(typeof(NativeCompanionWorldRepairChecks), nameof(NativeSiteAimGate)));
                    hook.Patch(nativeUse, prefix: new HarmonyMethod(typeof(NativeCompanionWorldRepairChecks), nameof(NativeFishingUseBefore)),
                        postfix: new HarmonyMethod(typeof(NativeCompanionWorldRepairChecks), nameof(NativeFishingUseAfter)));
                    try
                    {
                        var newWet = FirstWet(next, 8000, out int newFrames);
                        int newX = newWet?.Center.ToTileCoordinates().X ?? -1;
                        var after = Read(host, id, next.TaskId);
                        Console.WriteLine($"DEEP196 ROD old={oldX} pretrade={pendingB} new={newX} frames={newFrames} " +
                            $"sameTask={after.TaskId == next.TaskId} samePondMeasurement={ReferenceEquals(originalPond, GetOptional(originalCandidate ?? actor, "MeasuredFishingPond"))} detail={after.Detail}");
                        Require(handoffAt >= 0 && staleRodBlocked && unchangedWork != null && after.TaskId == next.TaskId && newX >= 211 && newX <= 235 &&
                            ReferenceEquals(originalPond, GetOptional(originalCandidate, "MeasuredFishingPond")) &&
                            ((Item)Get(oldLine, "Rod")).type == ItemID.SittingDucksFishingRod,
                            "changing between supported rods reopens the former A candidate before the first own native wet float");
                        RetireMeasuredLine(next, newWet);
                    }
                    finally
                    {
                        allowNativeSiteAim = null;
                        beforeNativeFishingUse = afterNativeFishingUse = null;
                        hook.Unpatch(outlet, HarmonyPatchType.Prefix, hook.Id);
                        hook.Unpatch(nativeUse, HarmonyPatchType.All, hook.Id);
                    }
                }
                finally { human.inventory[24] = oldItem; Main.mouseItem = oldMouse; }

                void Trade(int type)
                {
                    human.inventory[24] = new Item(type);
                    Require((bool)Call(host, "Transfer", id.ProfileId, true, CompanionInventoryArea.Inventory, 24, true) &&
                        human.inventory[24].IsAir && body.inventory.Any(item => item.type == type && !item.IsAir),
                        "the owner actually hands a native item to the same companion backpack: " + type);
                }

                Projectile FirstWet(CompanionTaskSnapshot task, int limit, out int frames)
                {
                    for (frames = 0; frames < limit && Read(host, id, task.TaskId).IsActive; frames++)
                    {
                        tick();
                            if ((bool)Get(Get(actor, "FishingLine"), "Confirmed") &&
                                NativeCompanionFishingLineChecks.WetBobber(body) is Projectile real) return real;
                        if (frames > 0 && frames % 1200 == 0)
                        {
                            var work = GetOptional(Get(Get(actor, "TaskWork"), "Current"), "State");
                            var chosen = work == null ? null : GetOptional(work, "Chosen");
                            Console.WriteLine($"DEEP196 ROD progress f={frames} feet={body.Bottom} point={GetOptional(chosen ?? actor, "Point")} " +
                                $"detail={Read(host, id, task.TaskId).Detail}");
                        }
                    }
                    return null;
                }
            }
        }
    }
}
