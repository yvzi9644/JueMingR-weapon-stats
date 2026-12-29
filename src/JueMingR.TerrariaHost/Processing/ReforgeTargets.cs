using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using JueMingR.Features.Processing;
using Terraria;
using Terraria.Localization;

namespace JueMingR.TerrariaHost.Processing
{
    // The only shared choice is Legendary (81/84), irrespective of translation.
    // Project either old singleton to both IDs without saving on read. Both
    // the checklist and the actual rolled-prefix comparison use this projection.
    internal sealed class ReforgeTargets
    {
        private readonly HostProcessing host;
        private ProcessingOptions source,resolved;
        private int resourceVersion,resolvedVersion;
        internal int ResourceVersion => Volatile.Read(ref resourceVersion);
        internal ReforgeTargets(HostProcessing host)
        {
            this.host=host;
            LanguageManager.Instance.OnLanguageChanged+=ResourcesChanged;
        }
        // Resource packs may edit LocalizedText in place without changing culture.
        private void ResourcesChanged(LanguageManager manager){Interlocked.Increment(ref resourceVersion);}
        internal void Detach(){LanguageManager.Instance.OnLanguageChanged-=ResourcesChanged;}
        internal ProcessingOptions Current
        {
            get
            {
                var selection=host.Settings[2].Selection;
                int version=ResourceVersion;
                // On reload retry only unresolved legacy names. An already
                // identified target must not follow someone else's renamed ID.
                var value=ReferenceEquals(selection,source)?resolved:selection;
                if(ReferenceEquals(selection,source) && (value.Names.Count==0 || resolvedVersion==version))return value;
                source=selection;resolvedVersion=version;
                if(value.Names.Count==0 && value.Prefixes.Contains(81)==value.Prefixes.Contains(84))return resolved=value;
                var ids=new HashSet<int>(value.Prefixes);
                var unknown=new List<string>();
                foreach(string name in value.Names)
                {
                    bool found=false;
                    for(int id=1;id<Lang.prefix.Length;id++)
                        if(string.Equals(name,Lang.prefix[id]?.Value,StringComparison.OrdinalIgnoreCase))
                        {ids.Add(id);found=true;}
                    if(!found)unknown.Add(name);
                }
                if(ids.Contains(81) || ids.Contains(84)){ids.Add(81);ids.Add(84);}
                return resolved=new ProcessingOptions(selection.Enabled,unknown,ids);
            }
        }
        internal bool Matches(Item item) => Current.Prefixes.Contains(item.prefix);
        internal ProcessingOptions WithEnabled(bool value)
        {
            var current=Current;
            return new ProcessingOptions(value,current.Names,current.Prefixes);
        }
        internal void Toggle(int id)
        {
            var current=Current;
            var ids=current.Prefixes.ToList();
            if(id==81 || id==84)
            {
                if(ids.Remove(81))ids.Remove(84);
                else {ids.Add(81);ids.Add(84);}
            }
            else if(!ids.Remove(id))ids.Add(id);
            host.Settings[2].Select(new ProcessingOptions(current.Enabled,current.Names,ids));
        }
    }
}
