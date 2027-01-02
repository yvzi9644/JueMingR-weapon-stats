using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using JueMingR.Features.ItemBrowser;
using JueMingR.Platform.ItemCatalog;

namespace JueMingR.ArchitectureTests
{
    internal static class BrowserCoreChecks
    {
        internal static void Check(List<string> failures)
        {
            Type catalog = Assembly.Load("JueMingR.Features").GetType("JueMingR.Features.ItemBrowser.BrowserCatalog");
            if (catalog == null) { failures.Add("G04: complete catalog search is not implemented"); return; }
            try
            {
                Type entry = Assembly.Load("JueMingR.Platform").GetType("JueMingR.Platform.ItemCatalog.CatalogItem");
                Array values = Array.CreateInstance(entry, 4);
                values.SetValue(Activator.CreateInstance(entry, 1, "铜短剑", "CopperShortsword", 1), 0);
                values.SetValue(Activator.CreateInstance(entry, 2, "木材", "Wood", 16), 1);
                values.SetValue(Activator.CreateInstance(entry, 3, "木剑", "WoodenSword", 1), 2);
                values.SetValue(Activator.CreateInstance(entry, 4, "工具", "Tool", 2), 3);
                object subject = Activator.CreateInstance(catalog, new object[] { values });
                Action<string, int, bool, int[]> search = (query, category, names, expected) =>
                {
                    var actual = (int[])catalog.GetMethod("Search").Invoke(subject, new object[] { query, category, names });
                    if (!actual.SequenceEqual(expected)) failures.Add("G04 search: " + query + " => " + string.Join(",", actual));
                };
                search("", 0, false, new[] { 1, 2, 3, 4 });
                search("木", 0, false, new[] { 2, 3 });
                search("wood", 1, false, new[] { 3 });
                search("#2", 0, false, new[] { 2 });
                search("0002", 0, false, new[] { 2 });
                search("#0", 0, false, new int[0]);
                search("999999999999", 0, false, new int[0]);
                search("#bad", 0, false, new int[0]);
                search("2", 1, false, new int[0]);
                search("", 16, false, new[] { 2 });
                search("CopperShortsword", 0, false, new[] { 1 });
                if ((int)catalog.GetMethod("ClassifyQuery").Invoke(null, new object[] { "#bad" }) != -1)
                    failures.Add("G04 invalid numeric query must be distinct from no matches");
                CheckPinyin(failures);
            }
            catch (Exception e) { failures.Add("G04 catalog: " + (e.InnerException ?? e)); }
        }

        private static void CheckPinyin(List<string> failures)
        {
            var builder = new BrowserCatalog.Builder();
            builder.Add(new CatalogItem(4956, "天顶剑", "Zenith", 1));
            builder.Add(new CatalogItem(3507, "铜短剑", "CopperShortsword", 1));
            builder.Add(new CatalogItem(3417, "沙漠幽魂旗", "DesertDjinnBanner", 32));
            BrowserCatalog original = builder.Build();
            int[] ids = { 3417, 3507, 4956 };
            if (!original.SearchTop(" TDj ", 0, false).SequenceEqual(ids) ||
                !original.SearchTop("tdj", 1, false).SequenceEqual(new[] { 3507, 4956 }) ||
                !original.SearchTop("tdj", 0, true).SequenceEqual(original.Search("", 0, true)) ||
                !original.Search("tdj", 0, false).SequenceEqual(new[] { 3417 }) ||
                original.Search("tongduanjian", 0, false).Length != 0)
                failures.Add("Top search combines all routes in catalog order without broadening locator matches");
            foreach (string word in new[] { "TiAnDingJian", "dingjian", "天顶", "Zenith", "4956", "#4956" })
                if (!original.SearchTop(word, 0, false).SequenceEqual(new[] { 4956 }))
                    failures.Add("Top search lost the unique match for " + word);
            if (original.SearchTop("#tdj", 0, false).Length != 0 || original.SearchTop("4956", 32, true).Length != 0)
                failures.Add("Pinyin must not bypass numeric and category filters");

            // A failed capture and a successful same-type rename must leave
            // the previous snapshot intact and never leak stale keys forward.
            builder.Add(new CatalogItem(4956, "泰拉刃", "Zenith", 1));
            builder.Clear();
            builder.Add(new CatalogItem(4956, "生命水晶", "SMSJ", 16));
            builder.Add(new CatalogItem(2, "音乐盒", "Box", 32));
            builder.Add(new CatalogItem(3, "快乐手榴弹", "Grenade", 1));
            builder.Add(new CatalogItem(4, "天龘顶剑", "Unlisted", 1));
            BrowserCatalog renamed = builder.Build();
            if (!renamed.SearchTop("smsj", 0, false).SequenceEqual(new[] { 4956 }) ||
                !renamed.SearchTop("YH", 0, false).SequenceEqual(new[] { 2 }) ||
                !renamed.SearchTop("shengmingshuijing", 0, false).SequenceEqual(new[] { 4956 }) ||
                !renamed.SearchTop("yinyuehe", 0, false).SequenceEqual(new[] { 2 }) ||
                !renamed.SearchTop("kuaileshouliudan", 0, false).SequenceEqual(new[] { 3 }) ||
                !renamed.SearchTop("龘", 0, false).SequenceEqual(new[] { 4 }) ||
                renamed.SearchTop("tlr", 0, false).Length != 0 || renamed.SearchTop("tdj", 0, false).Length != 0 ||
                !original.SearchTop("tdj", 0, false).SequenceEqual(ids))
                failures.Add("Pronunciation keys must follow the captured name and the published catalog lifetime");
        }
    }
}
