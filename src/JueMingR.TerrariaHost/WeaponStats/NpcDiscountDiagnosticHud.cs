using System;
using System.Collections.Generic;
using System.Globalization;
using JueMingR.TerrariaHost.F5;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.GameInput;
using Terraria.ID;

namespace JueMingR.TerrariaHost.WeaponStats
{
    // Non-intrusive top-center discount diagnosis banner shown ONLY while talking to a Town NPC,
    // browsing an NPC shop, or reforging at the Goblin Tinkerer.
    // Zero cost and completely hidden when not conversing with an NPC.
    internal sealed class NpcDiscountDiagnosticHud
    {
        private const float BannerW = 408f;
        private const float BannerH = 46f;
        private const float BannerHReforge = 64f;
        private const float ScreenMargin = 8f;

        private int reforgeItemType;
        private int reforgeItemPrefix;
        private long reforgeLastCoins;
        private int reforgeCount;
        private long reforgeSpentCopper;

        private static readonly Dictionary<int, string> OptimalPairingHints = new Dictionary<int, string>
        {
            { NPCID.GoblinTinkerer, "地下 + 机械师旁" },
            { NPCID.Mechanic, "雪原 + 哥布林工匠旁" },
            { NPCID.Nurse, "神圣 + 军火商旁" },
            { NPCID.ArmsDealer, "沙漠 + 护士旁" },
            { NPCID.Dryad, "丛林 + 巫医/松露人" },
            { NPCID.Steampunker, "沙漠 + 机器侠旁" },
            { NPCID.Demolitionist, "地下 + 酒馆老板旁" },
            { NPCID.DD2Bartender, "神圣 + 爆破专家旁" },
            { NPCID.WitchDoctor, "丛林 + 树妖旁" },
            { NPCID.Wizard, "神圣 + 高尔夫球手旁" },
            { NPCID.Pirate, "海洋 + 渔夫旁" },
            { NPCID.Angler, "海洋 + 爆破专家/派对女孩/税收官" },
            { NPCID.Merchant, "森林 + 高尔夫球手/护士" },
            { NPCID.Stylist, "海洋 + 染料商/海盗" },
            { NPCID.Painter, "丛林 + 树妖旁" },
            { NPCID.DyeTrader, "沙漠 + 军火商/油漆工" },
            { NPCID.Clothier, "地下 + 税收官旁" },
            { NPCID.PartyGirl, "神圣 + 巫师/动物学家" },
            { NPCID.BestiaryGirl, "森林 + 巫医旁" },
            { NPCID.Golfer, "森林 + 渔夫/油漆工/公主" },
            { NPCID.Cyborg, "雪原 + 蒸汽朋克/海盗/发型师" },
            { NPCID.TaxCollector, "雪原 + 商人旁" },
            { NPCID.Truffle, "发光蘑菇 + 向导旁" },
            { NPCID.SantaClaus, "雪原" },
            { NPCID.Princess, "任意群系（25格内邻居≤3）" },
            { NPCID.Guide, "森林 + 动物学家/公主" }
        };

        private readonly HostWeaponStats host;

        internal NpcDiscountDiagnosticHud(HostWeaponStats host)
        {
            this.host = host;
        }

        internal void DrawUi(SpriteBatch batch)
        {
            if (batch == null || host == null || !host.NpcDiscountHudEnabled ||
                Main.gameMenu || Main.dedServ || Main.hideUI || Main.mapFullscreen ||
                Main.ingameOptionsWindow || Main.inFancyUI || Main.onlyDrawFancyUI)
            {
                return;
            }

            Player player = Main.LocalPlayer;
            if (player == null || !player.active || player.talkNPC < 0 || Main.npc == null || player.talkNPC >= Main.npc.Length)
            {
                ResetReforgeStats();
                return;
            }

            NPC npc = Main.npc[player.talkNPC];
            if (npc == null || !npc.active || npc.type <= 0)
            {
                ResetReforgeStats();
                return;
            }

            Item reforgeItem = Main.InReforgeMenu ? Main.reforgeItem : null;
            bool showReforgeStats = Main.InReforgeMenu && reforgeItem != null && !reforgeItem.IsAir;
            if (showReforgeStats)
            {
                UpdateReforgeStats(player, reforgeItem);
            }
            else
            {
                ResetReforgeStats();
            }

            Texture2D pixel = TextureAssets.MagicPixel != null ? TextureAssets.MagicPixel.Value : null;
            DynamicSpriteFont font = FontAssets.MouseText != null ? FontAssets.MouseText.Value : null;
            Matrix matrix = Main.UIScaleMatrix;
            if (pixel == null || font == null || matrix.M11 <= 0f || matrix.M22 <= 0f) return;

            ShoppingSettings settings = Main.ShopHelper != null
                ? Main.ShopHelper.GetShoppingSettings(player, npc)
                : player.currentShoppingSettings;

            int pct = Math.Max(75, Math.Min(150, (int)Math.Round(settings.PriceAdjustment * 100f)));
            bool isFixedVendor = npc.type == NPCID.TravellingMerchant || npc.type == NPCID.SkeletonMerchant;
            if (isFixedVendor) pct = 100;

            string npcName = !string.IsNullOrWhiteSpace(npc.GivenName) ? npc.GivenName : Lang.GetNPCNameValue(npc.type);
            if (string.IsNullOrWhiteSpace(npcName)) npcName = "NPC";

            string modeLabel = Main.InReforgeMenu ? "重铸价" : (Main.npcShop > 0 ? "商店价" : "好感价");
            Color tierColor;
            if (isFixedVendor) tierColor = UiTheme.Gold;
            else if (pct <= 75) tierColor = UiTheme.BtnOnText;
            else if (pct < 100) tierColor = UiTheme.TopAccent;
            else if (pct == 100) tierColor = UiTheme.Gold;
            else tierColor = UiTheme.BtnOffText;

            string topLeft = npcName + " · 当前" + modeLabel;
            string pctText = pct.ToString(CultureInfo.InvariantCulture) + "%";

            string hintLine;
            Color hintCol;
            if (isFixedVendor)
            {
                hintLine = "固定 100%（不受幸福度与邻居影响）";
                hintCol = UiTheme.TextMuted;
            }
            else if (pct <= 75)
            {
                hintLine = "✓ 已达原版 75% 最低底价，可放心大额重铸/采购！";
                hintCol = UiTheme.BtnOnText;
            }
            else
            {
                int extraPct = pct - 75;
                string pairHint;
                if (OptimalPairingHints.TryGetValue(npc.type, out pairHint))
                {
                    hintLine = "距底价多花 " + extraPct.ToString(CultureInfo.InvariantCulture) + "% · 最优: " + pairHint + "（邻居≤3）";
                }
                else
                {
                    hintLine = "距底价多花 " + extraPct.ToString(CultureInfo.InvariantCulture) + "% · 迁移至喜好群系/邻居旁可降至 75%";
                }
                hintCol = pct > 100 ? UiTheme.BtnOffText : UiTheme.TextNormal;
            }

            Vector2 screen = ScreenSize();
            float uiW = screen.X / matrix.M11;
            float w = Math.Min(uiW - ScreenMargin * 2f, BannerW);
            float h = showReforgeStats ? BannerHReforge : BannerH;
            float x = (uiW - w) * 0.5f;
            float y = 52f;

            var rect = new F5Rect(x, y, w, h);
            UiTheme.DrawGlassPanel(batch, pixel, rect, UiTheme.WinBg, tierColor * 0.85f, topAccent: true, chamfered: true);

            // Top row: NPC name + price mode on left, big percentage badge on right
            Utils.DrawBorderStringFourWay(batch, font, TrimToWidth(font, topLeft, 0.58f, w - 92f), x + 10f, y + 5f, UiTheme.TitleText, Color.Black, Vector2.Zero, 0.58f);
            Vector2 pSz = font.MeasureString(pctText) * 0.64f;
            Utils.DrawBorderStringFourWay(batch, font, pctText, x + w - pSz.X - 10f, y + 4f, tierColor, Color.Black, Vector2.Zero, 0.64f);

            // Mini price gauge (75% best -> 150% worst)
            float barX = x + 10f;
            float barY = y + 22f;
            float barW = w - 20f;
            float barH = 4f;
            batch.Draw(pixel, new Rectangle((int)barX, (int)barY, (int)barW, (int)barH), new Rectangle(0, 0, 1, 1), new Color(20, 26, 40, 220));
            float norm = (pct - 75f) / 75f;
            if (norm < 0f) norm = 0f;
            if (norm > 1f) norm = 1f;
            float fillRatio = 1f - norm;
            int fillW = Math.Max(4, (int)Math.Round(barW * fillRatio));
            batch.Draw(pixel, new Rectangle((int)barX, (int)barY, fillW, (int)barH), new Rectangle(0, 0, 1, 1), tierColor * 0.90f);

            // Bottom diagnosis line
            Utils.DrawBorderStringFourWay(batch, font, TrimToWidth(font, hintLine, 0.50f, w - 20f), x + 10f, y + 28f, hintCol, Color.Black, Vector2.Zero, 0.50f);

            // Optional 3rd line: Goblin Reforge session stats & best prefix hint
            if (showReforgeStats)
            {
                string bestHint = GetBestPrefixHint(reforgeItem);
                string leftStat = "本次重铸 " + reforgeCount.ToString(CultureInfo.InvariantCulture) + "次 · 花费 " + FormatCoins(reforgeSpentCopper);
                float statScale = 0.48f;
                float statY = y + 45f;
                float rightW = 0f;
                if (bestHint.Length > 0)
                {
                    Vector2 bSz = font.MeasureString(bestHint) * statScale;
                    rightW = bSz.X + 8f;
                    Utils.DrawBorderStringFourWay(batch, font, bestHint, x + w - bSz.X - 10f, statY, UiTheme.TopAccent, Color.Black, Vector2.Zero, statScale);
                }
                Utils.DrawBorderStringFourWay(batch, font, TrimToWidth(font, leftStat, statScale, Math.Max(40f, w - 20f - rightW)), x + 10f, statY, UiTheme.Gold, Color.Black, Vector2.Zero, statScale);
            }
        }

        private void ResetReforgeStats()
        {
            reforgeItemType = 0;
            reforgeItemPrefix = 0;
            reforgeLastCoins = 0;
            reforgeCount = 0;
            reforgeSpentCopper = 0;
        }

        private void UpdateReforgeStats(Player player, Item item)
        {
            long curCoins = CountPlayerCoins(player);
            if (reforgeItemType != item.type)
            {
                reforgeItemType = item.type;
                reforgeItemPrefix = item.prefix;
                reforgeLastCoins = curCoins;
                reforgeCount = 0;
                reforgeSpentCopper = 0;
                return;
            }
            if (item.prefix != reforgeItemPrefix)
            {
                reforgeCount++;
                if (reforgeLastCoins > curCoins)
                {
                    reforgeSpentCopper += reforgeLastCoins - curCoins;
                }
                reforgeItemPrefix = item.prefix;
                reforgeLastCoins = curCoins;
            }
            else if (curCoins != reforgeLastCoins)
            {
                reforgeLastCoins = curCoins;
            }
        }

        private static long CountPlayerCoins(Player player)
        {
            if (player == null) return 0;
            long total = 0;
            total += SumCoinsInArray(player.inventory, 58);
            if (player.bank != null) total += SumCoinsInArray(player.bank.item, -1);
            if (player.bank2 != null) total += SumCoinsInArray(player.bank2.item, -1);
            if (player.bank3 != null) total += SumCoinsInArray(player.bank3.item, -1);
            if (player.bank4 != null) total += SumCoinsInArray(player.bank4.item, -1);
            return total;
        }

        private static long SumCoinsInArray(Item[] items, int maxSlots)
        {
            if (items == null) return 0;
            int limit = maxSlots > 0 ? Math.Min(maxSlots, items.Length) : items.Length;
            long sum = 0;
            for (int i = 0; i < limit; i++)
            {
                Item it = items[i];
                if (it == null || it.IsAir || it.stack <= 0) continue;
                switch (it.type)
                {
                    case ItemID.CopperCoin: sum += it.stack; break;
                    case ItemID.SilverCoin: sum += (long)it.stack * 100L; break;
                    case ItemID.GoldCoin: sum += (long)it.stack * 10000L; break;
                    case ItemID.PlatinumCoin: sum += (long)it.stack * 1000000L; break;
                }
            }
            return sum;
        }

        private static string GetBestPrefixHint(Item item)
        {
            if (item == null || item.IsAir) return string.Empty;
            if (item.accessory) return "最佳: 险恶 / 护佑 / 幸运";
            if (item.summon) return "最佳: 无情 / 传奇(鞭)";
            if (item.magic) return "最佳: 神话";
            if (item.ranged) return "最佳: 虚幻";
            if (item.melee) return "最佳: 传奇 / 神级";
            return string.Empty;
        }

        private static string FormatCoins(long copperTotal)
        {
            if (copperTotal <= 0) return "0铜";
            long p = copperTotal / 1000000L;
            long g = (copperTotal / 10000L) % 100L;
            long s = (copperTotal / 100L) % 100L;
            long c = copperTotal % 100L;
            string res = string.Empty;
            if (p > 0) res += p.ToString(CultureInfo.InvariantCulture) + "铂";
            if (g > 0) res += g.ToString(CultureInfo.InvariantCulture) + "金";
            if (s > 0 && p == 0) res += s.ToString(CultureInfo.InvariantCulture) + "银";
            if (c > 0 && p == 0 && g == 0) res += c.ToString(CultureInfo.InvariantCulture) + "铜";
            return res.Length > 0 ? res : "1铜";
        }

        private static string TrimToWidth(DynamicSpriteFont font, string text, float scale, float maxWidth)
        {
            if (string.IsNullOrEmpty(text) || font == null || maxWidth <= 16f) return text ?? string.Empty;
            if (font.MeasureString(text).X * scale <= maxWidth) return text;
            int lo = 1;
            int hi = text.Length;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) >> 1;
                if (font.MeasureString(text.Substring(0, mid) + "..").X * scale <= maxWidth) lo = mid;
                else hi = mid - 1;
            }
            return text.Substring(0, Math.Max(1, lo)) + "..";
        }

        private static Vector2 ScreenSize()
        {
            Vector2 screen = PlayerInput.OriginalScreenSize;
            return screen.X <= 0f || screen.Y <= 0f ? new Vector2(Main.screenWidth, Main.screenHeight) : screen;
        }
    }
}
