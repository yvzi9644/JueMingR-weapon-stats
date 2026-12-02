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
        private static Action<object> afterUnconfirmedReceipt;
        private static void ObserveUnconfirmedReceipt(object __0) => afterUnconfirmedReceipt?.Invoke(__0);

        private sealed partial class RankedFishingProbe
        {
            private void EditOnlyRejectedFlight(object line, object activity, object cast, Point cell)
            {
                var work = Get(Get(Get(actor, "TaskWork"), "Current"), "State");
                var rejections = (IDictionary)Get(Get(work, "ArcRejections"), "Angles");
                var proof = Get(rejections.Values.Cast<object>().Single(), "Item1");
                var tested = (Rectangle)Get(cast, "ReadBounds");
                var pond = Get(activity, "Pond");
                Require(((Rectangle)proof).Contains(cell) && !tested.Contains(cell) &&
                    !((Rectangle)Get(pond, "ProofBounds")).Contains(cell) && !Main.tile[cell.X, cell.Y].active(),
                    "the injected losing flight really observed an empty cell outside the winning comparison and pond");
                NativeToolsChecks.Tile(cell.X, cell.Y, TileID.Stone);
                Call(memory, "Mark", new Rectangle(cell.X, cell.Y, 1, 1), true);
                Func<int, int, Tile> read = (x, y) => Main.tile[x, y];
                Require((bool)Call(cast, "TerrainCurrent", read) && (bool)Call(host, "CurrentFishingPondEvidence", activity),
                    "the losing-path edit preserves both the selected trajectory and native water evidence");
                var attempted = new object[] { actor, body.inventory[(int)Get(line, "RodSlot")], Vector2.Zero };
                bool admitted = (bool)Call(host, "TryFishingAim", attempted);
                bool reusedOld = ReferenceEquals(cast, GetOptional(activity, "Cast"));
                Console.WriteLine($"EFFECT196 FAILED-ARC source={cell} forecast={tested} allowedOld={admitted} retained={reusedOld}");
                Require(!admitted && !reusedOld, "the first cast cannot use an old Found after editing its skipped native angle");
            }

            internal void CheckUnconfirmedBankYield()
            {
                Pool(new Rectangle(210, surface, 27, 6));
                for (int x = 205; x <= 242; x++) NativeToolsChecks.Tile(x, surface - 4, TileID.Platforms);
                var anchor = PlaceStart(225, 208);
                body.Bottom = new Vector2(208 * 16 + 8, (surface - 4) * 16);
                Call(Get(actor, "Behavior"), "PositionChanged", body);
                Index();
                var criteria = new Dictionary<string, object>
                { ["liquid"] = "water", ["purpose"] = "fish", ["relative_to"] = "here", ["radius"] = 40 };
                var observed = (CompanionTaskOutcome)Call(host, "TryGetTaskObservation", id, "query_sites", criteria, anchor);
                Require(observed.Value != null, "discover the exact native pool before the fixed fishing commission");
                var scoped = new Dictionary<string, object> { ["destination"] = "site", ["reference"] = observed.Value };
                var task = (CompanionTaskSnapshot)Call(host, "SubmitTask", id, "在指定原版水池核对没有浮漂的岸",
                    new[] { new CompanionTaskStep("fish_at", scoped) }, anchor, Guid.NewGuid());
                Require(task.IsActive, "the fixed pool accepts normal original fishing");
                var hook = new Harmony("JueMingR.Tests.FishingUnconfirmedNativeHand");
                var nativeUse = AccessTools.Method(host.GetType(), "PrepareFishingUse");
                var unconfirmed = AccessTools.Method(host.GetType(), "FishingCastUnconfirmed");
                var line = Get(actor, "FishingLine");
                int attempts = 0, firstColumn = -1, handedOff = -1, confirmed = -1, exhausted = -1, frame = 0;
                bool permanentFalseProof = false, retainedUnknown = false;
                bool TestBank(int column) => firstColumn < 0 || (firstColumn < 225 ? column < 225 : column >= 225);
                Point? wetCell = null;
                Vector2 firstFeet = default, nextFeet = default, wetFeet = default;
                uint lastIssued = uint.MaxValue;
                afterNativeFishingUse = candidate =>
                {
                    if (!ReferenceEquals(candidate, actor) || Get(line, "Issued").ToString() != "Cast" ||
                        lastIssued == (uint)Get(line, "IssuedAt")) return;
                    lastIssued = (uint)Get(line, "IssuedAt");
                    int column = body.Bottom.ToTileCoordinates().X;
                    if (firstColumn < 0) { firstColumn = column; firstFeet = body.Bottom; }
                    if (!TestBank(column)) return;
                    ++attempts;
                    // Receipt is staged but the fixture suppresses only this
                    // first stance's original use control before ItemCheck.
                    // No projectile is born here; the next stand stays vanilla.
                    body.controlUseItem = false;
                };
                afterUnconfirmedReceipt = candidate =>
                {
                    if (ReferenceEquals(candidate, actor) && exhausted < 0 &&
                        GetOptional(actor, "Fishing") is object activity && (uint)Get(activity, "RetryUnconfirmedAt") != 0)
                        exhausted = frame;
                };
                hook.Patch(nativeUse, postfix: new HarmonyMethod(typeof(NativeCompanionWorldRepairChecks), nameof(NativeFishingUseAfter)));
                hook.Patch(unconfirmed, postfix: new HarmonyMethod(typeof(NativeCompanionWorldRepairChecks), nameof(ObserveUnconfirmedReceipt)));
                try
                {
                    for (; frame < 14000 && Read(host, id, task.TaskId).IsActive; frame++)
                    {
                        tick();
                        if (GetOptional(actor, "TaskWork") is object job && GetOptional(job, "Current") is object execution &&
                            GetOptional(execution, "State") is object work)
                        {
                            permanentFalseProof |= ((IDictionary)Get(work, "RejectedCasts")).Keys.Cast<object>()
                                .Any(key => ((Point)Get(key, "Item2")).X == firstColumn);
                            retainedUnknown |= GetOptional(work, "UnconfirmedCasts") is IDictionary stillUnknown && stillUnknown.Count > 0;
                        }
                        var bobber = NativeCompanionFishingLineChecks.OwnedBobber(body);
                        bool previousBank = TestBank(body.Bottom.ToTileCoordinates().X);
                        if (attempts > 0 && previousBank && handedOff < 0)
                            Require(bobber == null, "no native bobber is born at the suppressed bank");
                        if (attempts > 0 && handedOff < 0 && !previousBank && Math.Abs(body.velocity.Y) <= .05f)
                        { handedOff = frame; nextFeet = body.Bottom; }
                        if (bobber == null || !(bool)Get(line, "Confirmed")) continue;
                        confirmed = frame;
                        wetCell = bobber.Center.ToTileCoordinates();
                        wetFeet = body.Bottom;
                        break;
                    }
                }
                finally
                {
                    afterUnconfirmedReceipt = afterNativeFishingUse = null;
                    hook.Unpatch(nativeUse, HarmonyPatchType.Postfix, hook.Id);
                    hook.Unpatch(unconfirmed, HarmonyPatchType.Postfix, hook.Id);
                }
                var result = Read(host, id, task.TaskId);
                Console.WriteLine($"EFFECT196 BIRTH attempts={attempts} first={firstFeet} exhaust={exhausted} other={nextFeet}@{handedOff} " +
                    $"wet={wetCell}@{confirmed} by={wetFeet} retainedUnknown={retainedUnknown} falseIllegality={permanentFalseProof} state={result.State} detail={result.Detail}");
                Require(attempts > 0 && exhausted >= 0 && handedOff > exhausted && retainedUnknown && !permanentFalseProof &&
                    (wetCell is Point cell && cell.X >= 210 && cell.X <= 236 ||
                        result.State == "blocked" && result.Detail.Contains("浮漂仍未确认")),
                    "first-shore native silence yields an actual other stand or leaves its exact nearest comparison unresolved");
            }
        }
    }
}
