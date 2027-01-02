using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using JueMingR.Platform.ItemCatalog;

namespace JueMingR.Features.ItemBrowser
{
    public sealed class BrowserCatalog
    {
        private readonly CatalogItem[] byType, byName;
        private readonly Dictionary<int, CatalogItem> items;
        private readonly ItemNamePinyin pinyin;
        public int Count { get { return byType.Length; } }
        public IReadOnlyList<CatalogItem> ByType { get; }
        // The host captures a limited number of names per mapping. Prepare
        // their keys within that same batch, before publishing the full catalog.
        public sealed class Builder
        {
            private readonly List<CatalogItem> pending = new List<CatalogItem>();
            private ItemNamePinyin keys = new ItemNamePinyin();

            public void Add(CatalogItem item)
            {
                keys.Add(item);
                pending.Add(item);
            }

            public BrowserCatalog Build()
            {
                var catalog = new BrowserCatalog(pending, keys);
                Clear();
                return catalog;
            }

            public void Clear()
            {
                pending.Clear();
                // Build transfers the index. Clearing its dictionary in place
                // would also erase the last published catalog's search keys.
                keys = new ItemNamePinyin();
            }
        }

        public BrowserCatalog(CatalogItem[] values) : this(values, null) { }
        private BrowserCatalog(IEnumerable<CatalogItem> values, ItemNamePinyin prepared)
        {
            if (values == null) throw new ArgumentNullException(nameof(values));
            byType = values.OrderBy(v => v.Type).ToArray();
            ByType = Array.AsReadOnly(byType);
            items = byType.ToDictionary(v => v.Type);
            byName = byType.OrderBy(v => v.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(v => v.Type).ToArray();
            pinyin = prepared ?? new ItemNamePinyin();
            if (prepared == null) foreach (CatalogItem item in byType) pinyin.Add(item);
        }
        public CatalogItem Find(int type) { CatalogItem value; return items.TryGetValue(type, out value) ? value : null; }
        // -1 = malformed numeric request; 0 = name/all request; positive = exact ID.
        public static int ClassifyQuery(string query)
        {
            string value = (query ?? "").Trim();
            bool hash = value.StartsWith("#", StringComparison.Ordinal);
            if (hash) value = value.Substring(1);
            bool digits = value.Length != 0;
            for (int i = 0; i < value.Length; i++) digits &= value[i] >= '0' && value[i] <= '9';
            if (!hash && !digits) return 0;
            int id;
            return digits && int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out id) && id > 0 ? id : -1;
        }
        public int[] Search(string query, int category, bool sortByName)
        {
            return SearchCore(query, category, sortByName, false);
        }

        // Only the top browser input opts in. Locator candidates and its
        // pre-scan match limit must both keep the original search semantics.
        public int[] SearchTop(string query, int category, bool sortByName)
        {
            return SearchCore(query, category, sortByName, true);
        }

        private int[] SearchCore(string query, int category, bool sortByName, bool includePinyin)
        {
            string text = (query ?? "").Trim(); int id = ClassifyQuery(text);
            if (id < 0) return new int[0];
            if (id > 0)
            {
                CatalogItem item = Find(id);
                return item != null && (category == 0 || (item.Categories & category) != 0) ? new[] { id } : new int[0];
            }
            var result = new List<int>();
            foreach (CatalogItem item in sortByName ? byName : byType)
                if ((category == 0 || (item.Categories & category) != 0) && (text.Length == 0 ||
                    item.Name.IndexOf(text, StringComparison.CurrentCultureIgnoreCase) >= 0 ||
                    item.InternalName.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    includePinyin && pinyin.Matches(item.Type, text))) result.Add(item.Type);
            return result.ToArray();
        }
    }
}
