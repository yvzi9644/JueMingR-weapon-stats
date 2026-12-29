using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace JueMingR.Features.Processing
{
    // IDs survive language changes. Names only retain legacy entries which
    // have not yet matched a localized catalog, never an editable second list.
    public sealed class ProcessingOptions
    {
        public bool Enabled {get;}
        public IReadOnlyList<string> Names {get;}
        public IReadOnlyList<int> Prefixes {get;}
        // Persist the nine UI groups, not native modes: obsidian and shell
        // piles share mode 6 but must have independent consumption permission.
        public const int DefaultMaterials=0xff, AllMaterials=0x1ff;
        public int Materials {get;}
        public ProcessingOptions(bool enabled=false,IEnumerable<string> names=null,IEnumerable<int> prefixes=null,int materials=DefaultMaterials)
        {
            if((materials & ~AllMaterials)!=0)throw new ArgumentOutOfRangeException(nameof(materials));
            Materials=materials;
            var values=(names??Enumerable.Empty<string>()).ToArray();
            if(values.Length>256 || values.Any(s=>string.IsNullOrWhiteSpace(s) || s.Length>128 || s!=s.Trim() || s.Any(char.IsControl)) || values.Distinct(StringComparer.Ordinal).Count()!=values.Length)
                throw new ArgumentException("Invalid complete prefix names.");
            var ids=(prefixes??Enumerable.Empty<int>()).ToArray();
            if(ids.Any(id=>id<1 || id>97) || ids.Distinct().Count()!=ids.Length)throw new ArgumentException("Invalid prefix IDs.");
            Prefixes=Array.AsReadOnly(ids);
            Enabled=enabled;Names=new ReadOnlyCollection<string>(values);
        }
        public bool AllowsExtraction(int type)
        {
            int group;
            switch(type)
            {
                case 424:group=0;break;
                case 1103:group=1;break;
                case 3347:group=2;break;
                case 2337:case 2338:case 2339:group=3;break;
                case 4354:case 4377:case 4378:case 4389:case 5127:case 5128:group=4;break;
                case 5395:group=5;break;
                case 1124:group=6;break;
                case 4090:group=7;break;
                case 173:group=8;break;
                default:return false;
            }
            return (Materials & (1<<group))!=0;
        }
    }
}
