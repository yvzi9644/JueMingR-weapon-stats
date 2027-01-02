using System;
using Terraria;

namespace JueMingR.TerrariaHost.Instruments
{
    // A single pending note suffices for the local held harp: its first AI
    // normally follows the shot in this world step. Never search the pool,
    // adopt a remote note or infer an attack target from its velocity.
    internal sealed class InstrumentStrikes
    {
        private InstrumentFrame pending, last;
        private Projectile note;
        private int identity;
        private uint born, struck;
        internal Exception Failure { get; private set; }

        internal void Clear()
        {
            pending = last = default(InstrumentFrame);
            note = null;
        }

        internal void Fail(Exception error)
        {
            Clear();
            Failure = error;
        }

        internal void Record(InstrumentFrame frame)
        {
            last = frame;
            struck = Main.GameUpdateCount;
        }

        internal void Born(InstrumentFrame frame, Projectile projectile)
        {
            pending = frame;
            note = projectile;
            identity = (int)projectile.key;
            born = Main.GameUpdateCount;
        }

        // Consume at the first AI exit, including an exceptional exit.
        // The factory initially received ai[0] = 0. Shoot writes the actual
        // pitch only after that factory returns. AI style 21 sets -1 exactly
        // where it calls the native sound outlet and never plays it again.
        internal bool AfterAI(Projectile projectile, Player player, Exception error)
        {
            if (!ReferenceEquals(note, projectile)) return false;
            var sample = pending;
            pending = default(InstrumentFrame);
            note = null;
            if (error != null || (int)projectile.key != identity || projectile.soundDelay != -1 ||
                unchecked(Main.GameUpdateCount - born) > 1 || !ReferenceEquals(player, sample.Owner) ||
                player.selectedItem != sample.Slot || !ReferenceEquals(player.HeldItem, sample.Item) ||
                player.HeldItem.type != 494 || projectile.owner != player.whoAmI ||
                !(Math.Abs(projectile.ai[0] - sample.Pitch.Value) < .00001f)) return true;
            Record(sample);
            return true;
        }

        internal bool TryRead(InstrumentFrame frame, out InstrumentFrame strike)
        {
            if (last.Item == null || last.ItemType != frame.ItemType || last.Slot != frame.Slot ||
                !ReferenceEquals(last.Owner, frame.Owner) || !ReferenceEquals(last.Item, frame.Item) ||
                unchecked(Main.GameUpdateCount - struck) >= 12)
            {
                last = default(InstrumentFrame);
                strike = default(InstrumentFrame);
                return false;
            }
            strike = last;
            return true;
        }
    }
}
