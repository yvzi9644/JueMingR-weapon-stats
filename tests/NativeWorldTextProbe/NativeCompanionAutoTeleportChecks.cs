using System;
using System.Diagnostics;
using JueMingR.Platform.Companions;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeCompanionAutoTeleportChecks
    {
        private const int Slot = 44, Floor = 60, Wall = 56;

        internal static CompanionBehavior Preferences(bool enabled = true, bool blocked = true, bool distance = false) =>
            new CompanionBehavior
            {
                Follow = true, AttackEnabled = false, HealthRecoveryEnabled = false,
                AutoTeleportEnabled = enabled, AutoTeleportBlockedEnabled = blocked, AutoTeleportBlockedSeconds = 1,
                AutoTeleportDistanceEnabled = distance, AutoTeleportDistanceTiles = 5
            };

        internal static void Run(object host, Guid first, Guid second, Player human, Player body, Player other)
        {
            var actor = Call(host, "Owned", body);
            var otherActor = Call(host, "Owned", other);
            var saved = ((CompanionProfile)Get(actor, "Profile")).Behavior;
            var savedOther = ((CompanionProfile)Get(otherActor, "Profile")).Behavior;
            var originalTiles = Main.tile;
            var previousPause = Main.gamePaused;
            var originalHumanSlot = human.inventory[Slot];
            var originalBodySlot = body.inventory[Slot];
            var originalOtherSlot = other.inventory[Slot];
            try
            {
                Main.gamePaused = false;
                // The preceding native-entry failure owns the full cooldown.
                // Advance the real simulation clock rather than clearing it.
                for (int i = 0; i < 901; i++) NativeQuickItemChecks.BeginWorldStep();
                LocalPassages(host);
                Main.tile = (Tile[,])originalTiles.Clone();
                for (int x = 42; x < 118; x++) Tile(x, Floor, true);
                for (int x = 48; x < Wall; x++) Tile(x, Floor - 4, true);
                for (int y = Floor - 3; y < Floor; y++) Tile(48, y, true);
                WallTiles(true);
                human.Center = new Vector2(68 * 16, Floor * 16 - human.height / 2);
                Place(body, actor, Wall * 16 - 11);
                Place(other, otherActor, 51 * 16);
                body.inventory[Slot] = new Item();
                other.inventory[Slot] = new Item();
                human.inventory[Slot] = Bottle(2);

                int admissions = Counter(host, "AutoTeleportAdmissions");
                int visits = Counter(host, "WormholePaymentInventoryVisits");
                SetBehavior(host, first, Preferences(enabled: false));
                for (int i = 0; i < 75; i++) Step(host, human, body, i);
                Require(GetOptional(actor, "AutoTeleport") == null && Counter(host, "AutoTeleportAdmissions") == admissions &&
                    Counter(host, "WormholePaymentInventoryVisits") == visits && human.inventory[Slot].stack == 2,
                    "closed automatic setting has no observer, admission or payment visit");

                SetBehavior(host, first, Preferences(blocked: false));
                for (int i = 0; i < 135; i++) Step(host, human, body, i);
                Require(GetOptional(actor, "AutoTeleport") == null && human.inventory[Slot].stack == 2,
                    "both conditions can be unticked without attempting the original action");

                human.inventory[Slot] = new Item();
                // Keep the actual follower against the wall, but deny all landing alternatives.
                for (int x = 63; x < 76; x++) Tile(x, Floor - 3, true);
                object[] query = { first, null };
                Require(!(bool)Call(host, "QueryManualRecall", query) && (string)query[1] == "玩家身边没有安全的传送位置。",
                    "the short-retry scene has a genuinely unsafe landing, not a missing potion");
                SetBehavior(host, first, Preferences());
                var nav = Get(Get(actor, "Behavior"), "Navigator");
                long observedCpu = 0;
                uint scheduled = (uint)Get(actor, "AutoTeleportDelayedAt");
                int firstTry = -1, secondTry = -1;
                for (int i = 0; i < 185 && secondTry < 0; i++)
                {
                    long now = Stopwatch.GetTimestamp();
                    Step(host, human, body, i);
                    observedCpu += Stopwatch.GetTimestamp() - now;
                    uint latest = (uint)Get(actor, "AutoTeleportDelayedAt");
                    if (latest == scheduled) continue;
                    scheduled = latest;
                    if (firstTry < 0) firstTry = i;
                    else secondTry = i;
                }
                int rejectedAdmissions = Counter(host, "AutoTeleportAdmissions") - admissions;
                int inventoryVisits = Counter(host, "WormholePaymentInventoryVisits") - visits;
                Require((bool)Get(Get(actor, "AutoTeleport"), "HasCandidate") && body.Right.X <= Wall * 16 + 1 &&
                    !(bool)Get(actor, "Faulted") && firstTry >= 59 && secondTry - firstTry == 60 && inventoryVisits == 0 &&
                    (GetOptional(host, "AutoTeleportAdmissions") == null || rejectedAdmissions == 2),
                    $"unsafe landing retries after 60 ticks with zero payment visits: first={firstTry} second={secondTry} tries={rejectedAdmissions} slots={inventoryVisits} body={body.Bottom}");
                Console.WriteLine($"AUTO TELEPORT blocked landing ticks={secondTry + 1} admissions={rejectedAdmissions} paymentVisits={inventoryVisits} " +
                    $"samples={Counter(Get(actor, "AutoTeleport"), "Samples")} passageComparisons={Counter(Get(actor, "AutoTeleport"), "PassageComparisons")} query={Get(nav, "QueryStatus")} revision={Get(nav, "revision")} bodyAndHostMs={1000d * observedCpu / Stopwatch.Frequency:F2}");

                WallTiles(false);
                for (int x = 63; x < 76; x++) Tile(x, Floor - 3, false);
                // Actual restored floor travel must retire the candidate before the retry.
                human.Bottom = new Vector2(77 * 16, Floor * 16);
                var start = body.Bottom;
                var lastSubmission = (uint)Get(actor, "LastRecallSubmission");
                for (int i = 0; i < 75; i++) Step(host, human, body, i);
                Require(body.Bottom.X > start.X + 52 && (uint)Get(actor, "LastRecallSubmission") == lastSubmission &&
                    !(bool)Get(Get(actor, "AutoTeleport"), "HasCandidate"),
                    $"restored floor travel retires the candidate without another submission: body={body.Bottom} start={start}");

                SetBehavior(host, first, Preferences(enabled: false));
                WallTiles(true);
                Place(body, actor, Wall * 16 - 11);
                Place(other, otherActor, Wall * 16 - 11);
                SetBehavior(host, first, Preferences(distance: true));
                SetBehavior(host, second, Preferences(distance: true));
                var ownerPotion = human.inventory[Slot] = Bottle(1);
                bool OwnerPotionUntouched() => ReferenceEquals(human.inventory[Slot], ownerPotion) && ownerPotion.stack == 1;
                for (int i = 0; i < 58; i++) Step(host, human, body, i, other);
                Require(body.Right.X <= Wall * 16 + 1 && other.Right.X <= Wall * 16 + 1,
                    "neither blocked follower can teleport before the configured 60 updates");
                Main.gamePaused = true;
                var paused = Main.GameUpdateCount;
                for (int i = 0; i < 80; i++) Call(host, "Update", (ulong)Main.GameUpdateCount);
                Require(Main.GameUpdateCount == paused && body.Right.X <= Wall * 16 + 1 && other.Right.X <= Wall * 16 + 1,
                    "outer updates on a genuinely unadvanced paused clock cannot submit a recall");
                Main.gamePaused = false;
                Step(host, human, body, 58, other);
                NativeQuickItemChecks.BeginWorldStep();
                body.Update(body.whoAmI);
                other.Update(other.whoAmI);
                object firstClock = Get(actor, "AutoTeleport"), secondClock = Get(otherActor, "AutoTeleport");
                bool BlockedForOneSecond(object clock) => (long)Get(clock, "blockedUpdates") == 60 &&
                    Counter(clock, "distantUpdates") == 60 && Counter(clock, "waitingUpdates") == 0;
                Require(!ReferenceEquals(firstClock, secondClock) && BlockedForOneSecond(firstClock) && BlockedForOneSecond(secondClock),
                    "low ceiling bumps cannot pause either follower's independent blocked clock");
                Require((bool)Get(Get(actor, "AutoTeleport"), "HasCandidate") &&
                    (bool)Get(Get(otherActor, "AutoTeleport"), "HasCandidate") && body.Bottom != human.Bottom && other.Bottom != human.Bottom,
                    "both bodies hand off a candidate when the shorter blocked branch of OR reaches 60 updates");
                Call(host, "Update", (ulong)Main.GameUpdateCount);
                Require(body.teleportStyle == 3 && body.Bottom == human.Bottom && other.teleportStyle == 3 && other.Bottom == human.Bottom &&
                    OwnerPotionUntouched() && Counter(host, "WormholePaymentInventoryVisits") == visits,
                    "both blocked followers can land before the distance edge without competing for the owner's only potion");
                human.position.X += 48f;
                Require(!(bool)Call(host, "TryManualRecall", first) && OwnerPotionUntouched() &&
                    (uint)Get(actor, "AutoTeleportDelay") >= 600 && body.Bottom != human.Bottom,
                    "manual activation in the same update cannot submit again after automatic arrival");
                NativeQuickItemChecks.BeginWorldStep();
                Require((bool)Call(host, "TryManualRecall", first) && OwnerPotionUntouched() && body.Bottom == human.Bottom,
                    "a fresh explicit manual activation remains allowed during the automatic cooldown");

                SetBehavior(host, first, Preferences(enabled: false));
                SetBehavior(host, second, Preferences(blocked: false, distance: true));
                for (int i = 0; i < 601; i++) NativeQuickItemChecks.BeginWorldStep();
                human.inventory[Slot] = new Item();
                Place(other, otherActor, 51 * 16);
                var otherProfile = (CompanionProfile)Get(otherActor, "Profile");
                lastSubmission = (uint)Get(otherActor, "LastRecallSubmission");
                Require((bool)Call(host, "SetFishing", otherProfile.OwnerId, second, true), "actual fishing activity starts while Follow remains persisted");
                for (int i = 0; i < 130; i++) Step(host, human, other, i);
                Require((uint)Get(otherActor, "LastRecallSubmission") == lastSubmission && (bool)Call(host, "IsFishing", otherProfile.OwnerId, second),
                    "a distance-only timer cannot run or teleport a body actively fishing");
                Require((bool)Call(host, "SetFishing", otherProfile.OwnerId, second, false), "actual fishing activity exits back to follow");
                Place(other, otherActor, 51 * 16);
                for (int i = 0; i < 119; i++) Step(host, human, other, i);
                Require((uint)Get(otherActor, "LastRecallSubmission") == lastSubmission && other.Bottom != human.Bottom,
                    "distance-only requires a fresh full two seconds after fishing");
                Step(host, human, other, 119);
                Require((uint)Get(otherActor, "LastRecallSubmission") == Main.GameUpdateCount && other.Bottom == human.Bottom &&
                    human.inventory[Slot].IsAir && other.inventory[Slot].IsAir,
                    "distance-only performs the original arrival at 120 completed updates with both backpacks empty of potions");

                for (int i = 0; i < 601; i++) NativeQuickItemChecks.BeginWorldStep();
                SetBehavior(host, first, Preferences(blocked: false, distance: true));
                Place(body, actor, Wall * 16 - 11);
                var bodyPotion = body.inventory[Slot] = Bottle(2);
                for (int i = 0; i < 119; i++) Step(host, human, body, i);
                NativeQuickItemChecks.BeginWorldStep();
                body.Update(body.whoAmI);
                Require((bool)Get(Get(actor, "AutoTeleport"), "HasCandidate") && (bool)Call(host, "TryManualRecall", first) && body.Bottom == human.Bottom,
                    "a manual entry can take over a due candidate before outer Host submission");
                Vector2 manualArrival = body.Bottom;
                human.position.X += 48f;
                Call(host, "Update", (ulong)Main.GameUpdateCount);
                Require(ReferenceEquals(body.inventory[Slot], bodyPotion) && bodyPotion.stack == 2 &&
                    Counter(host, "WormholePaymentInventoryVisits") == visits && body.Bottom == manualArrival && !(bool)Get(actor, "LastRecallWasAutomatic"),
                    "an earlier manual submission prevents a second automatic teleport in the same update");
                // Only the first follower has received motion observations;
                // the second joins immediately before the blocked trial.
                Require((bool)Call(host, "Create", "虫洞验证丙"), "prepare a newly activated follower");
                var cold = (Guid)Get(host, "LastCreatedId");
                var profiles = Get(host, "profiles");
                NativeQuickItemChecks.Until(() => { Call(profiles, "Pump"); return (bool)Call(profiles, "IsSaved", cold); });
                Require((bool)Call(host, "Join", cold), "admit the new body without pre-driving it");
                try
                {
                    SetBehavior(host, second, Preferences(enabled: false));
                    var newBody = (Player)Call(host, "GetBody", cold);
                    TwoSecondReturn(host, first, cold, human, body, newBody, actor, Call(host, "Owned", newBody));
                }
                finally { Call(host, "Recall", cold); }
                Console.WriteLine("PASS automatic original movement and Host: total off, no conditions, unsafe landing retry, restored travel, pause, OR, two actors, both same-update orders, and distance-only follow after fishing.");
            }
            finally
            {
                SetBehavior(host, first, saved);
                SetBehavior(host, second, savedOther);
                human.inventory[Slot] = originalHumanSlot;
                body.inventory[Slot] = originalBodySlot;
                other.inventory[Slot] = originalOtherSlot;
                Main.tile = originalTiles;
                Main.gamePaused = previousPause;
                NativeQuickItemChecks.BeginWorldStep();
            }
        }

        // A one-second deadline can expire during the retreat itself. At
        // two seconds the same bodies can already have walked back into the
        // very same wall. Distance is off so it cannot hide a clock reset.
        private static void TwoSecondReturn(object host, Guid first, Guid second, Player human,
            Player body, Player other, object actor, object otherActor)
        {
            SetBehavior(host, first, Preferences(enabled: false));
            SetBehavior(host, second, Preferences(enabled: false));
            for (int i = 0; i < 901; ++i) NativeQuickItemChecks.BeginWorldStep();
            WallTiles(true);
            human.Center = new Vector2(68 * 16, Floor * 16 - human.height / 2);
            Place(body, actor, Wall * 16 - 11);
            Place(other, otherActor, Wall * 16 - 11);
            foreach (var id in new[] { first, second })
            {
                var settings = Preferences();
                settings.AutoTeleportBlockedSeconds = 2;
                SetBehavior(host, id, settings);
            }
            int admissions = Counter(host, "AutoTeleportAdmissions");
            int visits = Counter(host, "WormholePaymentInventoryVisits");
            float low = body.Right.X, lowOther = other.Right.X;
            bool returned = false, otherReturned = false;
            for (int tick = 0; tick < 119; ++tick)
            {
                Step(host, human, body, tick, other);
                low = Math.Min(low, body.Right.X);
                lowOther = Math.Min(lowOther, other.Right.X);
                returned |= low < Wall * 16 - 8 && body.controlRight && body.Right.X >= Wall * 16 - 1;
                otherReturned |= lowOther < Wall * 16 - 8 && other.controlRight && other.Right.X >= Wall * 16 - 1;
                Require(body.Right.X <= Wall * 16 + 1 && other.Right.X <= Wall * 16 + 1 &&
                    Counter(host, "AutoTeleportAdmissions") == admissions, "no blocked-only recall before the configured 120th update");
            }
            NativeQuickItemChecks.BeginWorldStep();
            body.Update(body.whoAmI);
            other.Update(other.whoAmI);
            object one = Get(actor, "AutoTeleport"), two = Get(otherActor, "AutoTeleport");
            bool Ready(object clock) => (long)Get(clock, "blockedUpdates") == 120 &&
                Counter(clock, "distantUpdates") == 0 && Counter(clock, "waitingUpdates") == 0 &&
                (bool)Get(clock, "HasCandidate");
            Console.WriteLine($"AUTO TELEPORT return wall clocks={Get(one, "blockedUpdates")}/{Get(two, "blockedUpdates")} " +
                $"retreat={Wall * 16 - low}/{Wall * 16 - lowOther} returned={returned}/{otherReturned}");
            Require(returned && otherReturned && !ReferenceEquals(one, two) && Ready(one) && Ready(two),
                "returning to the same wall is not progress for either independent blocked-only timer");
            Call(host, "Update", (ulong)Main.GameUpdateCount);
            Require(body.Bottom == human.Bottom && other.Bottom == human.Bottom && body.teleportStyle == 3 && other.teleportStyle == 3 &&
                Counter(host, "WormholePaymentInventoryVisits") == visits, "both original actors arrive without a potion visit at two seconds");
        }

        private static void LocalPassages(object host)
        {
            var stateType = host.GetType().Assembly.GetType("JueMingR.TerrariaHost.Companions.CompanionAutoTeleport", true);
            var trapped = Activator.CreateInstance(stateType, true);
            var returning = Activator.CreateInstance(stateType, true);
            var looping = Activator.CreateInstance(stateType, true);
            foreach (var state in new[] { trapped, returning, looping }) Call(state, "Configure", Preferences());
            Vector2 previous = new Vector2(800, 700), previousReturn = previous;
            for (uint tick = 1; tick <= 120; tick++)
            {
                // Same small piece of real space revisited, with every
                // observation nominally delivered a replacement local leg.
                var current = new Vector2(tick % 2 == 0 ? 800 : 816, 700);
                var direction = Vector2.Normalize(current - previous);
                Call(trapped, "CaptureMovement", previous, direction, false);
                Call(trapped, "Observe", tick, new Vector2(1040 + tick, 690), current, current, false, false, false);
                float phase = tick % 12;
                var retraced = new Vector2(800 + Math.Min(phase, 12 - phase) * 16, 700);
                var returnDirection = Vector2.Normalize(retraced - previousReturn);
                Call(returning, "CaptureMovement", previousReturn, returnDirection, false);
                Call(returning, "Observe", tick, retraced + returnDirection * 50, retraced, retraced, false, false, false);
                previous = current;
                previousReturn = retraced;
            }
            Require((bool)Get(trapped, "HasCandidate") && !(bool)Get(returning, "HasCandidate"),
                "reissuing two nearby legs with a receding owner doesn't reset a wall cycle, while following a real reversing target can reuse it");

            previous = Orbit(0);
            for (uint tick = 1; tick <= 240; tick++)
            {
                var current = Orbit(tick);
                var leadingOwner = Orbit(tick + 4);
                Call(looping, "CaptureMovement", previous, Vector2.Normalize(current - previous), false);
                Call(looping, "Observe", tick, leadingOwner, current, current, false, false, false);
                Require(!(bool)Get(looping, "HasCandidate"), "following the same moving owner around a genuinely traversed loop stays useful outside the settle band");
                previous = current;
            }
            Require((int)Get(looping, "count") < 20, "the moving loop actually reuses recent physical marks instead of continually evicting them");

            var waiting = Activator.CreateInstance(stateType, true);
            Call(waiting, "Configure", Preferences());
            for (uint tick = 1; tick <= 240; tick++)
            {
                // Switching from one outstanding handoff to another cannot
                // keep an actually stalled body exempt from blocked return.
                Call(waiting, "Observe", tick, previous + new Vector2(120f, 0), previous, previous, false, false, true);
                if (tick <= 60) Require(!(bool)Get(waiting, "HasCandidate"), "a real pending handoff gets a bounded wait");
            }
            Require((bool)Get(waiting, "HasCandidate"), "an unresolved handoff cannot block automatic return indefinitely");

            Vector2 Orbit(uint tick)
            {
                double angle = (tick % 16) * Math.PI / 8;
                return new Vector2(900 + (float)Math.Cos(angle) * 32, 750 + (float)Math.Sin(angle) * 32);
            }
        }

        private static void SetBehavior(object host, Guid id, CompanionBehavior preferences) =>
            Require((bool)Call(host, "SetBehavior", id, preferences), "set real teleport preferences on current saved actor");

        private static Item Bottle(int count) => new Item(ItemID.WormholePotion) { stack = count };
        private static int Counter(object owner, string name) => (int)(GetOptional(owner, name) ?? 0);

        private static void Step(object host, Player human, Player body, int i, Player other = null)
        {
            NativeQuickItemChecks.BeginWorldStep();
            human.velocity.X = i % 80 < 40 ? .75f : -.75f;
            human.position.X += human.velocity.X;
            body.Update(body.whoAmI);
            if (other != null) other.Update(other.whoAmI);
            Call(host, "Update", (ulong)Main.GameUpdateCount);
        }

        private static void Place(Player body, object actor, float x)
        {
            body.Bottom = new Vector2(x, Floor * 16);
            body.velocity = Vector2.Zero;
            body.ResetFallDamage();
            Call(Get(actor, "Behavior"), "PositionChanged", body);
        }

        private static void WallTiles(bool solid)
        {
            for (int y = Floor - 3; y < Floor; y++) Tile(Wall, y, solid);
        }

        private static void Tile(int x, int y, bool solid)
        {
            var tile = new Tile { type = TileID.Stone };
            tile.active(solid);
            Main.tile[x, y] = tile;
        }
    }
}
