using System;
using JueMingR.TerrariaHost.Fishing;
using Microsoft.Xna.Framework;
using Terraria;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class HostCompanions
    {
        internal static bool CanReadFishingPower(Player human, Player ai)
        {
            if (ai == null || !ai.active || ai.dead) return false;
            if (ai.accFishFinder || human?.accFishFinder == true) return true;
            // RefreshInfoAccsFromTeamPlayers runs only for Main.myPlayer.
            // The actor's ordinary remote Update may omit a third player
            // standing by the actor. Share the entitlement, never the value.
            if (Main.netMode != 1 || ai.team == 0) return false;
            for (int i = 0; i < Main.maxPlayers; i++)
            {
                var teammate = Main.player[i];
                if (teammate != null && teammate.active && !teammate.dead && teammate.team == ai.team &&
                    teammate.accFishFinder && Vector2.DistanceSquared(teammate.Center, ai.Center) < 800f * 800f) return true;
            }
            return false;
        }

        internal int FishingPower(Guid id)
        {
            if (!actors.TryGetValue(id, out var actor) || !FishingActive(actor) || !actor.Environment.Known ||
                !actor.Ready || actor.Closing || actor.Body.dead) return -1;
            var line = actor.FishingLine;
            if (!line.Confirmed || line.Ending || line.Cutting || line.PullReceived ||
                !ReferenceEquals(line.CastActivity, actor.Fishing) || actor.Body.HeldItem.fishingPole <= 0) return -1;
            foreach (var tracked in line.Bobbers)
            {
                if (!tracked.Qualified || !FishingObservation.Live(tracked.Body, actor.Body) || !tracked.Body.InLiquid) continue;
                if (!CanReadFishingPower(owner, actor.Body)) return -1;
                if (line.Catalog == null) line.Catalog = new FishingCatalog();
                return line.Catalog.DisplayPower(actor.Body, tracked.Body.Projectile);
            }
            return -1;
        }
    }
}
