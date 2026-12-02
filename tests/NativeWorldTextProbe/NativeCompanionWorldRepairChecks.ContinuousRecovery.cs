using System;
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
        private sealed partial class RankedFishingProbe
        {
            internal void CheckContinuousBankHandoff()
            {
                Pool(new Rectangle(210, surface, 27, 6));
                for (int x = 205; x <= 242; x++) NativeToolsChecks.Tile(x, surface - 4, TileID.Platforms);
                var anchor = PlaceStart(225, 208);
                body.inventory[1] = new Item(ItemID.Worm) { stack = 40 };
                body.Bottom = new Vector2(208 * 16 + 8, (surface - 4) * 16);
                Call(Get(actor, "Behavior"), "PositionChanged", body);
                Index();
                var criteria = new Dictionary<string, object>
                { ["liquid"] = "water", ["purpose"] = "fish", ["relative_to"] = "here", ["radius"] = 40 };
                var observed = (CompanionTaskOutcome)Call(host, "TryGetTaskObservation", id, "query_sites", criteria, anchor);
                Require(observed.Value != null, "discover one selected native pool");
                var task = (CompanionTaskSnapshot)Call(host, "SubmitTask", id, "在指定水池持续钓鱼",
                    new[] { new CompanionTaskStep("fish_at", new Dictionary<string, object>
                        { ["destination"] = "site", ["reference"] = observed.Value }) }, anchor, Guid.NewGuid());
                var line = Get(actor, "FishingLine");
                object continuing = null;
                Vector2 firstFeet = default;
                Projectile original = null, second = null;
                int arrived = -1, shortage = -1, found = -1, attempts = 0;
                uint selected = uint.MaxValue;
                bool leasedLineStayed = true;
                int FishInBag() => body.inventory.Where(item => item.type == ItemID.Bass).Sum(item => item.stack);
                for (int f = 0; f < 2000; f++)
                {
                    tick();
                    continuing = GetOptional(actor, "ContinuousSiteFishing");
                    original = NativeCompanionFishingLineChecks.WetBobber(body);
                    if (continuing != null && original != null && (bool)Get(line, "Confirmed")) { arrived = f; break; }
                }
                Require(arrived >= 0 && Read(host, id, task.TaskId).State == "succeeded",
                    "the exact first wet cast moves into actual detached continuous task control");
                firstFeet = body.Bottom;
                var originalKey = original.key;
                var originalActivity = Get(actor, "Fishing");
                var scope = AccessTools.Method(host.GetType(), "PrepareFishingUse");
                var lost = AccessTools.Method(host.GetType(), "FishingCastUnconfirmed");
                var hook = new Harmony("JueMingR.Tests.ContinuousBankHandoff");
                int frame = 0;
                afterNativeFishingUse = candidate =>
                {
                    if (!ReferenceEquals(candidate, actor) || Get(line, "Issued").ToString() != "Cast" ||
                        selected == (uint)Get(line, "IssuedAt")) return;
                    selected = (uint)Get(line, "IssuedAt");
                    if (body.Bottom.ToTileCoordinates().X >= 225) return;
                    ++attempts;
                    body.controlUseItem = false;
                };
                afterUnconfirmedReceipt = candidate =>
                {
                    if (ReferenceEquals(candidate, actor) && shortage < 0 &&
                        GetOptional(actor, "Fishing") is object activity && (uint)Get(activity, "RetryUnconfirmedAt") != 0)
                        shortage = frame;
                };
                hook.Patch(scope, postfix: new HarmonyMethod(typeof(NativeCompanionWorldRepairChecks), nameof(NativeFishingUseAfter)));
                hook.Patch(lost, postfix: new HarmonyMethod(typeof(NativeCompanionWorldRepairChecks), nameof(ObserveUnconfirmedReceipt)));
                try
                {
                    for (; frame < 12; frame++)
                    {
                        tick();
                        leasedLineStayed &= ReferenceEquals(original, NativeCompanionFishingLineChecks.WetBobber(body)) &&
                            ReferenceEquals(originalActivity, GetOptional(actor, "Fishing"));
                    }
                    NativeCompanionFishingLineChecks.DefineBite(original, ItemID.Bass);
                    for (; frame < 4200; frame++)
                    {
                        tick();
                        var wet = NativeCompanionFishingLineChecks.WetBobber(body);
                        if (wet != null && wet.key != originalKey && (bool)Get(line, "Confirmed") &&
                            body.Bottom.ToTileCoordinates().X >= 225)
                        { second = wet; found = frame; break; }
                    }
                    Console.WriteLine($"SCOPE196 CONTINUOUS first={firstFeet}@{arrived} leaseKept={leasedLineStayed} " +
                        $"catch={FishInBag()} native={Get(Get(continuing, "State"), "Caught")} next={body.Bottom}/{second?.Center.ToTileCoordinates()}@{found} noBirth={attempts}@{shortage}");
                    var work = Get(continuing, "State");
                    Require(leasedLineStayed && shortage >= 0 && found > shortage && second?.owner == body.whoAmI &&
                        second.Center.ToTileCoordinates().X >= 211 && second.Center.ToTileCoordinates().X <= 235 &&
                        ReferenceEquals(continuing, GetOptional(actor, "ContinuousSiteFishing")) &&
                        FishInBag() >= 1 && (int)Get(work, "Caught") >= 1,
                        "continuous native pump retains caught fish and original lease, then changes legal stance within the selected pool");
                    RetireMeasuredLine(task, second);
                }
                finally
                {
                    afterNativeFishingUse = afterUnconfirmedReceipt = null;
                    hook.Unpatch(scope, HarmonyPatchType.Postfix, hook.Id);
                    hook.Unpatch(lost, HarmonyPatchType.Postfix, hook.Id);
                }
            }

        }
    }
}
