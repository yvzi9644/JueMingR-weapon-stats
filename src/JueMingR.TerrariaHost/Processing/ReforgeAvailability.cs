using System.Linq;
using JueMingR.Features.Processing;
using Terraria;
using Terraria.GameContent.Items;

namespace JueMingR.TerrariaHost.Processing
{
    // One current slot on the game thread. A replacement invalidates both the
    // grid and its press, even if a new item has the same type and prefix.
    internal sealed class ReforgeAvailability
    {
        private Item source;
        private readonly bool companion,standard;
        private readonly Item basis;
        private readonly ItemVariant variant;
        private readonly bool[] rollable=new bool[Lang.prefix.Length];
        private ProcessingOptions selection;
        internal bool HasTarget { get; private set; }

        internal ReforgeAvailability(Item item,bool companion)
        {
            source=item;this.companion=companion;variant=item.Variant;
            // ResetPrefix on a prefixed item refreshes via SetDefaults(type)
            // followed by Prefix(0). Construct those defaults independently:
            // even Prefix(0) can initialize Main.rand. With no prefix vanilla
            // keeps the exact existing stats, including a non-default variant.
            var defaults=new Item(item.type);
            standard=item.prefix!=0 || SameBase(item,defaults);
            basis=standard?defaults:item.Clone();
            var candidates=basis.GetRollablePrefixes();
            if(candidates==null)return;
            foreach(int id in candidates)
                rollable[id]=basis.TryGetPrefixStatMultipliersForItem(id,out _,out _,out _,out _,out _,out _,out _,out _,out _,out _);
        }

        private static bool SameBase(Item a,Item b) => a.Variant==b.Variant && a.accessory==b.accessory && a.vanity==b.vanity &&
            a.damage==b.damage && a.useAnimation==b.useAnimation && a.mana==b.mana && a.knockBack==b.knockBack;

        internal bool IsFor(Item item,bool fromCompanion) => ReferenceEquals(source,item) && companion==fromCompanion &&
            item.type==basis.type && item.Variant==variant && (item.prefix==0 ? SameBase(item,basis) :
                standard && basis.Variant==ItemVariants.SelectVariant(item.type));

        // Only the successful companion transaction may replace the draft
        // reference and retain the same grid. IsFor still checks its basis.
        internal void Committed(Item previous,Item next)
        {
            if(companion && ReferenceEquals(source,previous))source=next;
        }

        // Both Legendary IDs share one button. Actual hits still require the
        // specific ID reachable here. Targets.Current expands old singletons.
        internal bool Shows(int id) => rollable[id] || id==81 && rollable[84];
        internal bool Matches(int id) => rollable[id] && selection.Prefixes.Contains(id);
        internal void Select(ProcessingOptions current)
        {
            if(ReferenceEquals(selection,current))return;
            selection=current;HasTarget=false;
            for(int i=0;i<current.Prefixes.Count;i++)
                if(rollable[current.Prefixes[i]]){HasTarget=true;break;}
        }
    }
}
