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
        private static void CheckRankedAutomaticGear(object host, object actor, Player body, CompanionTaskIdentity id,
            Action tick, object anchor, Func<string, object, Dictionary<string, object>, CompanionTaskSnapshot> start,
            Action<CompanionTaskSnapshot, Projectile> retire)
        {
            const int source = 9, nativeBobber = 987;
            var accessory = new Item(ItemID.FishingBobberGlowingStar);
            body.inventory[source] = accessory;
            var line = Get(actor, "FishingLine");
            var gear = Get(line, "Gear");
            var loans = (IList)Get(gear, "Loans");
            Require(body.armor.All(item => !ReferenceEquals(item, accessory)) && body.overrideFishingBobber != nativeBobber,
                "the original glow bobber starts in the companion backpack with its effect inactive");
            var scope = new Dictionary<string, object>
            {
                ["liquid"] = "water", ["purpose"] = "fish", ["relative_to"] = "here", ["radius"] = 40
            };
            var task = start("在同一范围比较最近并自动装备钓具", anchor, scope);
            Require(task.IsActive, "the original scoped farm task was accepted");
            bool wore = false, sawEffect = false;
            int borrowed = 0, returned = 0, frames;
            Projectile wet = null;
            for (frames = 0; frames < 1700 && Read(host, id, task.TaskId).IsActive; frames++)
            {
                Step();
                if ((bool)Get(line, "Confirmed") && NativeCompanionFishingLineChecks.WetBobber(body) is Projectile real)
                {
                    wet = real;
                    break;
                }
            }
            var activity = GetOptional(actor, "Fishing");
            Console.WriteLine($"EFFECTS196 GEAR before-stop frames={frames} borrows={borrowed} returns={returned} " +
                $"nativeEffect={sawEffect} nativeType={wet?.type} actualOwner={wet?.owner} activity={activity != null} " +
                $"task={Read(host, id, task.TaskId).Detail}");
            Require(borrowed == 1 && returned == 0 && sawEffect && wet?.type == nativeBobber && wet.owner == body.whoAmI &&
                ReferenceEquals(GetOptional(line, "CastActivity"), activity) && activity != null &&
                (Guid)Get(activity, "OwnerTaskId") == task.TaskId && loans.Count == 1,
                "the same ranked task borrows once, keeps the real accessory effect and reaches its first native wet bobber");
            retire(task, wet);
            SampleGear();
            for (int frame = 0; frame < 60 && (loans.Count != 0 || body.overrideFishingBobber == nativeBobber); frame++) Step();
            Console.WriteLine($"EFFECTS196 GEAR after-stop borrows={borrowed} returns={returned} slotOwner={ReferenceEquals(body.inventory[source], accessory)} " +
                $"nativeEffect={body.overrideFishingBobber} loans={loans.Count}");
            Require(borrowed == 1 && returned == 1 && ReferenceEquals(body.inventory[source], accessory) && loans.Count == 0 &&
                body.overrideFishingBobber != nativeBobber, "stopping returns the exact original backpack instance and the native effect expires");

            borrowed = returned = 0;
            Require((bool)Call(host, "SetFishing", id.OwnerId, id.ProfileId, true), "the normal fishing command starts at the same actual shore");
            Projectile ordinary = null;
            for (int frame = 0; frame < 700 && ordinary == null; frame++)
            {
                Step();
                if ((bool)Get(line, "Confirmed")) ordinary = NativeCompanionFishingLineChecks.WetBobber(body);
            }
            Require(ordinary?.type == nativeBobber && ordinary.owner == body.whoAmI && borrowed == 1 && returned == 0,
                "ordinary fishing continues to borrow once and produces the actual equipped bobber");
            Require((bool)Call(host, "SetFishing", id.OwnerId, id.ProfileId, false), "the normal fishing stop was accepted");
            for (int frame = 0; frame < 160 && (ordinary.active || loans.Count != 0 || body.overrideFishingBobber == nativeBobber); frame++) Step();
            Console.WriteLine($"EFFECTS196 GEAR ordinary nativeType={ordinary.type} borrows={borrowed} returns={returned} retired={!ordinary.active}");
            Require(!ordinary.active && borrowed == 1 && returned == 1 && ReferenceEquals(body.inventory[source], accessory) && loans.Count == 0,
                "ordinary stop keeps the native line and equipment return on their original owner");

            // Deliberately request the existing bank handoff and let native
            // movement actually carry this body between supported shores.
            for (int column = 205; column <= 242; column++) NativeToolsChecks.Tile(column, 126, TileID.Platforms);
            Call(Get(host, "SharedWorldMemory"), "Mark", new Rectangle(205, 126, 38, 1), true);
            var leftFeet = new Vector2(208 * 16 + 8, 126 * 16);
            var rightFeet = new Vector2(238 * 16 + 8, 126 * 16);
            body.Bottom = leftFeet;
            body.velocity = Vector2.Zero;
            Call(Get(actor, "Behavior"), "PositionChanged", body);
            borrowed = returned = 0;
            var moving = start("保留同一钓鱼委托的原版换岸", anchor, scope);
            for (int frame = 0; frame < 300 && !wore && Read(host, id, moving.TaskId).IsActive; frame++) Step();
            var executing = Get(Get(actor, "TaskWork"), "Current");
            var site = Get(executing, "State");
            Require(wore && NativeCompanionFishingLineChecks.OwnedBobber(body) == null,
                "the initial shore owns a real loan and no submitted float yet");
            var arrival = Activator.CreateInstance(AccessTools.Inner(host.GetType(), "ArrivalSearch"), true);
            Set(arrival, "X", 238); Set(arrival, "Y", 130);
            Set(arrival, "HorizontalRadius", 20); Set(arrival, "VerticalRadius", 12);
            Set(arrival, "ResourceBounds", new Rectangle(211, 130, 25, 1));
            Set(arrival, "SiteWater", new Point(224, 130));
            Call(host, "MoveSiteFishingBank", actor, site, 0, arrival);
            var travel = Activator.CreateInstance(AccessTools.Inner(host.GetType(), "TaskTravel"), true);
            Set(travel, "Feet", rightFeet);
            Call(host, "SetTaskTravel", actor, travel);
            for (int frame = 0; frame < 950 && body.Bottom.X < rightFeet.X - 24 && Read(host, id, moving.TaskId).IsActive; frame++) Step();
            var taskDuringMove = Read(host, id, moving.TaskId);
            Console.WriteLine($"EFFECTS196 GEAR bank move from={leftFeet} actual={body.Bottom} requested={rightFeet} " +
                $"borrows={borrowed} returns={returned} sameTask={taskDuringMove.TaskId == moving.TaskId}");
            Require(body.Bottom.X >= rightFeet.X - 24 && taskDuringMove.IsActive && returned == 1,
                "an actual opposite-bank transition returns the old loan and retains the original task");
            Call(host, "StopTask", id.OwnerId, id.ProfileId, moving.TaskId);
            for (int frame = 0; frame < 60 && loans.Count != 0; frame++) Step();
            Require(loans.Count == 0 && ReferenceEquals(body.inventory[source], accessory), "cancelling the continuation settles any later loan");

            void Step() { tick(); SampleGear(); }
            void SampleGear()
            {
                bool equipped = body.armor.Any(item => ReferenceEquals(item, accessory));
                if (equipped && !wore) borrowed++;
                if (!equipped && wore) returned++;
                wore = equipped;
                sawEffect |= equipped && body.overrideFishingBobber == nativeBobber;
            }
        }
    }
}
