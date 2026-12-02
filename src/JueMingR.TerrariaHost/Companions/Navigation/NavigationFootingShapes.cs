using Microsoft.Xna.Framework;
using Terraria;

namespace JueMingR.TerrariaHost.Companions
{
    // Preflight can keep a possible native stance as a destination. The
    // route and its live mount/dismount receipt still own shape changes.
    internal struct NavigationFootingShapes
    {
        private readonly Player body;
        private readonly CompanionMobilitySnapshot mobility;
        private int next;

        internal NavigationFootingShapes(Player body, CompanionMobilitySnapshot mobility)
        { this.body = body; this.mobility = mobility; next = -2; }

        internal bool TryNext(out Vector2 shape)
        {
            if (next == -2)
            {
                next++;
                shape = body.Size;
                return true;
            }
            if (next == -1)
            {
                next++;
                if (body.mount.Active && !mobility.Controlled && body.Size != body.DefaultSize)
                {
                    shape = body.DefaultSize;
                    return true;
                }
            }
            if (!mobility.Controlled && !body.noItems && !body.cursed && body.gravDir > 0 && mobility.MountChoices != null)
                while (next < mobility.MountChoices.Length)
                {
                    var mount = mobility.MountChoices[next++];
                    if (!mount.Compact || body.mount.Active && body.mount.Type == mount.Type || !mount.SourceCurrent(body)) continue;
                    shape = new Vector2(mount.Width, mount.Height);
                    return true;
                }
            shape = default;
            return false;
        }
    }
}
