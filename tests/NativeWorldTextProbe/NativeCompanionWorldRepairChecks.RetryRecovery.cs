using System;
using System.Collections.Generic;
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
            internal void CheckRetryAcrossPools()
            {
                var poolA = new Rectangle(175, surface, 16, 6);
                var poolB = new Rectangle(234, surface, 16, 6);
                Pool(poolA);
                for (int x = 170; x <= 253; x++) NativeToolsChecks.Tile(x, surface - 4, TileID.Platforms);
                var anchor = PlaceStart(212, 195);
                body.Bottom = new Vector2(195 * 16 + 8, (surface - 4) * 16);
                Call(Get(actor, "Behavior"), "PositionChanged", body);
                Index();
                var task = Start("两处原版水池未见浮漂时复核早先钓位", anchor, new Dictionary<string, object>
                { ["liquid"] = "water", ["purpose"] = "fish", ["relative_to"] = "here", ["radius"] = 74 });
                var use = AccessTools.Method(host.GetType(), "PrepareFishingUse");
                var confirmation = AccessTools.Method(host.GetType(), "FishingCastUnconfirmed");
                var hook = new Harmony("JueMingR.Tests.OrderedFishingRetry");
                var line = Get(actor, "FishingLine");
                int frame = 0, initialA = -1, initialB = -1, earlyA = -1, retryB = -1, backA = -1, wetAt = -1, countA = 0, countB = 0;
                bool publishedB = false;
                Projectile wet = null;
                uint issued = uint.MaxValue;
                afterNativeFishingUse = candidate =>
                {
                    if (!ReferenceEquals(candidate, actor) || Get(line, "Issued").ToString() != "Cast" ||
                        issued == (uint)Get(line, "IssuedAt") || !(GetOptional(actor, "Fishing") is object activity) ||
                        !(GetOptional(activity, "RequiredSiteWater") is Point pool)) return;
                    issued = (uint)Get(line, "IssuedAt");
                    bool sourceA = poolA.Contains(pool), sourceB = poolB.Contains(pool);
                    if (!sourceA && !sourceB) return;
                    var job = GetOptional(actor, "TaskWork");
                    var current = job == null ? null : GetOptional(job, "Current");
                    var siteWork = current == null ? null : GetOptional(current, "State");
                    var retry = siteWork == null ? null : GetOptional(siteWork, "RetryingUnconfirmed");
                    if (sourceB)
                    {
                        ++countB;
                        if (initialB < 0) initialB = frame;
                        if (retryB < 0 && retry != null && poolB.Contains((Point)Get(retry, "Item1"))) retryB = frame;
                    }
                    if (sourceA)
                    {
                        ++countA;
                        if (initialA < 0) initialA = frame;
                        if (initialB >= 0 && retry != null && poolA.Contains((Point)Get(retry, "Item1")))
                        {
                            if (earlyA < 0) earlyA = frame;
                            if (retryB >= 0)
                            {
                                if (backA < 0)
                                {
                                    backA = frame;
                                    Console.WriteLine($"SCOPE196 RETRY-A actual={body.Bottom} foot={Get(activity, "FeetGoal")} selected={Get(retry, "Item2")}");
                                }
                                return;
                            }
                        }
                    }
                    body.controlUseItem = false;
                };
                // Pool B becomes visible in the same physical world only
                // after the first real no-birth at A, and can then rank closer.
                afterUnconfirmedReceipt = candidate =>
                {
                    if (!ReferenceEquals(candidate, actor) || publishedB || initialA < 0) return;
                    Pool(poolB);
                    Call(memory, "Mark", poolB, true);
                    publishedB = true;
                };
                hook.Patch(use, postfix: new HarmonyMethod(typeof(NativeCompanionWorldRepairChecks), nameof(NativeFishingUseAfter)));
                hook.Patch(confirmation, postfix: new HarmonyMethod(typeof(NativeCompanionWorldRepairChecks), nameof(ObserveUnconfirmedReceipt)));
                try
                {
                    for (; frame < 32000 && Read(host, id, task.TaskId).IsActive; frame++)
                    {
                        tick();
                        var current = NativeCompanionFishingLineChecks.WetBobber(body);
                        if (current != null && (bool)Get(line, "Confirmed"))
                        { wetAt = frame; wet = current; break; }
                    }
                    Console.WriteLine($"SCOPE196 RETRY-ORDER A={initialA}/{countA} B={initialB}/{countB} first-A-retry={earlyA} B-retry={retryB} A-retry={backA} " +
                        $"body={body.Bottom} wet={wet?.Center.ToTileCoordinates()}@{wetAt} state={Read(host, id, task.TaskId).State}");
                    Require(initialA >= 0 && initialB > initialA && earlyA > initialB && retryB > earlyA && backA > retryB && wetAt > backA &&
                        wet.owner == body.whoAmI && poolA.Contains(wet.Center.ToTileCoordinates()),
                        "when both native opportunities miss a birth, a retained earlier pool can receive one real delayed attempt");
                    RetireMeasuredLine(task, wet);
                }
                finally
                {
                    afterNativeFishingUse = afterUnconfirmedReceipt = null;
                    hook.Unpatch(use, HarmonyPatchType.Postfix, hook.Id);
                    hook.Unpatch(confirmation, HarmonyPatchType.Postfix, hook.Id);
                }
            }
        }
    }
}
