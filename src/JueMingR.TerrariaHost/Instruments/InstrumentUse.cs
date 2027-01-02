using System;
using JueMingR.Features.Instruments;
using JueMingR.TerrariaHost.Combat;
using Microsoft.Xna.Framework;
using Terraria;

namespace JueMingR.TerrariaHost.Instruments
{
    // One use token covers one existing native ItemCheck. Native animation,
    // release flags, combat effects and inventory never belong to this scope.
    internal sealed class InstrumentUse
    {
        private readonly HostInstrumentPlayer owner;
        private readonly InstrumentPitch requested;
        private readonly long session, token;
        private CombatInputScope input;
        private CombatCursorScope cursor;
        private bool admitted, ended;
        internal readonly InstrumentFrame Frame;
        internal bool Started { get; private set; }
        internal bool Confirmed { get; private set; }
        internal bool Cancelled { get; private set; }
        internal InstrumentStrikes Note { get; private set; }

        internal InstrumentUse(HostInstrumentPlayer owner, InstrumentFrame frame, InstrumentPitch requested, long session, long token)
        {
            this.owner = owner;
            Frame = frame;
            this.requested = requested;
            this.session = session;
            this.token = token;
        }

        internal bool Owns(Player player, Item item)
        {
            return ReferenceEquals(Frame.Owner, player) && ReferenceEquals(Frame.Item, item) &&
                item.type == Frame.ItemType && player.selectedItem == Frame.Slot &&
                owner.Tools.Runtime.Generation == session && ReferenceEquals(owner.Tools.Player, player) &&
                (ended || owner.Tools.Items.Ownership.OwnsUse(session, token));
        }

        // Only this admitted ItemCheck may play through stale Draw hover.
        // An axe animation tail or a pending projectile has no such right.
        internal bool AllowsBackgroundSound(Player player, Item item) =>
            admitted && Started && !ended && !Cancelled && !owner.Tools.Input.IsFocused &&
            Owns(player, item) && ReferenceEquals(player.HeldItem, item);

        internal bool Swinging(Player player)
        {
            // At animation 1 vanilla auto-reuse ends the current axe before
            // any new start. A subsequent manual swing is a different owner.
            return Owns(player, player.HeldItem) && player.itemAnimation > 1;
        }

        // The selected slot stays protected from moves, sales and aliases.
        // Permit only one native TryStartUse, before the actual start, with
        // this exact held source and no independent claim on its slot.
        internal bool AdmitNativeUse(Items.HostItems items, Player player, Item item)
        {
            if (admitted || ended || Cancelled || Started || !ReferenceEquals(items, owner.Tools.Items) ||
                !Owns(player, item) || !ReferenceEquals(player.HeldItem, item) ||
                !items.Ownership.OnlyUseProtects(session, token, Frame.Slot) ||
                (items.ConstructionPendingProtected?.Invoke(item) ?? false)) return false;
            admitted = true;
            return true;
        }

        internal void Apply(Vector2 point)
        {
            cursor = CombatCursorScope.BeginTileTarget(point, false);
            if (cursor == null) throw new InvalidOperationException("instrument-cursor");
            input = new CombatInputScope(Frame.Owner, true, false, true);
            input.Apply();
        }

        internal void OnStarted()
        {
            Started = true;
            owner.Started(this);
        }

        internal void Played(InstrumentFrame actual)
        {
            if (!Started || !Owns(actual.Owner, actual.Item) || actual.ItemType != Frame.ItemType) return;
            Confirmed = Frame.ItemType == 494 ? Math.Abs(actual.Pitch.Value - requested.Value) < .0001f
                : actual.Pitch.Index == requested.Index;
        }

        internal void Born(InstrumentFrame actual, Projectile note)
        {
            if (!Started || !Owns(actual.Owner, actual.Item)) return;
            Note = new InstrumentStrikes();
            Note.Born(actual, note);
        }

        internal void AfterAI(Projectile note, Player player, Exception error)
        {
            if (!Note.AfterAI(note, player, error)) return;
            if (Note.TryRead(Frame, out var actual)) Played(actual);
            owner.Confirm(this);
        }

        internal bool AllowMining(Player player)
        {
            try
            {
                if (InstrumentAxeSafety.CanTarget(player, Frame.Item, Player.tileTargetX, Player.tileTargetY)) return true;
            }
            catch (Exception) { }
            owner.Suspend("吉他斧可能破坏物块或墙壁");
            return false;
        }

        internal bool AllowCut(Player player, Rectangle rectangle, bool[] ignore, bool extra)
        {
            try
            {
                if (InstrumentAxeSafety.CanCut(player, Frame.Item, rectangle, ignore, extra)) return true;
            }
            catch (Exception) { }
            owner.Suspend("吉他斧可能破坏周围物块");
            return false;
        }

        internal void Cancel() { Cancelled = true; }

        internal void End(bool success)
        {
            if (ended) return;
            ended = true;
            try { cursor?.End(); }
            finally
            {
                try
                {
                    input?.End(success);
                    if (input != null) Tools.ToolHooks.ReleaseInstrumentInput(Frame.Owner, session);
                }
                finally
                {
                    owner.Tools.Items.Ownership.EndUse(session, token);
                    owner.End(this, success);
                }
            }
        }
    }
}
