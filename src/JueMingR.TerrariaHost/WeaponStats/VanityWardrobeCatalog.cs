using System;
using System.Collections.Generic;
using System.Globalization;
using JueMingR.Features.WeaponStats;
using Terraria;
using Terraria.ID;

namespace JueMingR.TerrariaHost.WeaponStats
{
    internal sealed class VanityCatalogItem
    {
        internal int ItemId;
        internal string Name;
        internal string NameLower;
        internal string PinyinFull;
        internal string PinyinInitials;
        internal bool IsVanity;
        internal int Defense;
        internal bool IsHead;
        internal bool IsBody;
        internal bool IsLegs;
        internal bool IsWing;
        internal bool IsBack;
        internal bool IsFace;
        internal bool IsOtherAcc;
        internal bool IsDye;
    }

    // Lazy-built runtime catalog of all equippable vanity pieces, armor, visible accessories, and dyes
    // scanned from Terraria ContentSamples.ItemsByType with Chinese Pinyin search indexing.
    internal static class VanityWardrobeCatalog
    {
        private static bool built;
        private static readonly Dictionary<int, VanityCatalogItem> ById = new Dictionary<int, VanityCatalogItem>(2048);
        internal static readonly List<VanityCatalogItem> Heads = new List<VanityCatalogItem>(512);
        internal static readonly List<VanityCatalogItem> Bodies = new List<VanityCatalogItem>(384);
        internal static readonly List<VanityCatalogItem> Legs = new List<VanityCatalogItem>(384);
        internal static readonly List<VanityCatalogItem> Wings = new List<VanityCatalogItem>(64);
        internal static readonly List<VanityCatalogItem> Backs = new List<VanityCatalogItem>(96);
        internal static readonly List<VanityCatalogItem> Faces = new List<VanityCatalogItem>(96);
        internal static readonly List<VanityCatalogItem> AllAccessories = new List<VanityCatalogItem>(256);
        internal static readonly List<VanityCatalogItem> Dyes = new List<VanityCatalogItem>(128);

        internal static void EnsureBuilt()
        {
            if (built) return;
            built = true;

            try
            {
                if (ContentSamples.ItemsByType == null) return;
                foreach (KeyValuePair<int, Item> kv in ContentSamples.ItemsByType)
                {
                    Item item = kv.Value;
                    if (item == null || item.type <= 0) continue;

                    bool isHead = item.headSlot >= 0;
                    bool isBody = item.bodySlot >= 0;
                    bool isLegs = item.legSlot >= 0;
                    bool isWing = item.wingSlot > 0;
                    bool isBack = item.backSlot > 0 || item.frontSlot > 0 || item.shieldSlot > 0;
                    bool isFace = item.faceSlot > 0 || item.neckSlot > 0 || item.beardSlot > 0;
                    bool isOtherAcc = item.waistSlot > 0 || item.shoeSlot > 0 || item.balloonSlot > 0 ||
                                      item.handOnSlot > 0 || item.handOffSlot > 0 || isBack || isFace;
                    bool isDye = item.dye > 0 && item.type != ItemID.ColorOnlyDye;

                    if (!isHead && !isBody && !isLegs && !isWing && !isOtherAcc && !isDye) continue;

                    string name = Lang.GetItemNameValue(item.type);
                    if (string.IsNullOrWhiteSpace(name)) continue;

                    string pyFull;
                    string pyInit;
                    ChinesePinyinHelper.BuildPinyinKeys(name, out pyFull, out pyInit);

                    var entry = new VanityCatalogItem
                    {
                        ItemId = item.type,
                        Name = name,
                        NameLower = name.ToLowerInvariant(),
                        PinyinFull = pyFull ?? string.Empty,
                        PinyinInitials = pyInit ?? string.Empty,
                        IsVanity = item.vanity || (item.defense <= 0 && (isHead || isBody || isLegs || isWing || isOtherAcc)),
                        Defense = item.defense,
                        IsHead = isHead,
                        IsBody = isBody,
                        IsLegs = isLegs,
                        IsWing = isWing,
                        IsBack = isBack,
                        IsFace = isFace,
                        IsOtherAcc = isOtherAcc,
                        IsDye = isDye
                    };

                    ById[entry.ItemId] = entry;
                    if (isHead) Heads.Add(entry);
                    if (isBody) Bodies.Add(entry);
                    if (isLegs) Legs.Add(entry);
                    if (isWing) Wings.Add(entry);
                    if (isBack) Backs.Add(entry);
                    if (isFace) Faces.Add(entry);
                    if (isOtherAcc || isWing) AllAccessories.Add(entry);
                    if (isDye) Dyes.Add(entry);
                }

                Heads.Sort(CompareEntry);
                Bodies.Sort(CompareEntry);
                Legs.Sort(CompareEntry);
                Wings.Sort(CompareEntry);
                Backs.Sort(CompareEntry);
                Faces.Sort(CompareEntry);
                AllAccessories.Sort(CompareEntry);
                Dyes.Sort(CompareEntry);
            }
            catch
            {
                // Leave partial/empty catalog safe if Terraria content tables are not ready.
            }
        }

        internal static VanityCatalogItem FindById(int itemId)
        {
            if (itemId <= 0) return null;
            EnsureBuilt();
            VanityCatalogItem entry;
            return ById.TryGetValue(itemId, out entry) ? entry : null;
        }

        internal static List<VanityCatalogItem> ListForSlot(VanitySlotKind slot)
        {
            EnsureBuilt();
            switch (slot)
            {
                case VanitySlotKind.Head: return Heads;
                case VanitySlotKind.Body: return Bodies;
                case VanitySlotKind.Legs: return Legs;
                case VanitySlotKind.Wings: return Wings;
                case VanitySlotKind.Back: return Backs;
                case VanitySlotKind.Face: return Faces;
                default: return AllAccessories;
            }
        }

        internal static bool MatchesQuery(VanityCatalogItem entry, string lowerQuery, string pinyinQuery)
        {
            if (entry == null) return false;
            if (string.IsNullOrEmpty(lowerQuery)) return true;

            if (lowerQuery[0] == '#')
            {
                int idQuery;
                if (int.TryParse(lowerQuery.Substring(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out idQuery))
                {
                    return entry.ItemId == idQuery;
                }
            }
            else
            {
                int directId;
                if (int.TryParse(lowerQuery, NumberStyles.Integer, CultureInfo.InvariantCulture, out directId) && entry.ItemId == directId)
                {
                    return true;
                }
            }

            if (entry.NameLower.IndexOf(lowerQuery, StringComparison.Ordinal) >= 0) return true;
            if (!string.IsNullOrEmpty(pinyinQuery))
            {
                if (entry.PinyinFull.IndexOf(pinyinQuery, StringComparison.Ordinal) >= 0) return true;
                if (entry.PinyinInitials.IndexOf(pinyinQuery, StringComparison.Ordinal) >= 0) return true;
            }
            return false;
        }

        private static int CompareEntry(VanityCatalogItem a, VanityCatalogItem b)
        {
            if (a.IsVanity != b.IsVanity) return a.IsVanity ? -1 : 1;
            return a.ItemId.CompareTo(b.ItemId);
        }
    }
}
