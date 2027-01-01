using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using JueMingR.Features.WeaponStats;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.GameContent.UI.BigProgressBar;
using Terraria.ID;

namespace JueMingR.TerrariaHost.WeaponStats
{
    // Integrates active Boss tactical info directly onto Terraria's native bottom Boss Health Bar:
    //   1) Left-top pill right above the Boss icon: Aggro target + Phase + Enrage + Distance
    //   2) Right-top pill above the bar: Next phase HP delta / multi-part status
    //   3) Directly on the vanilla HP track: Bright phase-transition threshold tick markers
    //   4) Despawn danger alert strip with direction arrow when approaching despawn range
    // Zero duplicate top Boss bar; zero pointer capture during combat.
    internal sealed class BossTacticalHud
    {
        private const float TileSize = 16f;
        private const int MaxTrackedBosses = 3;

        private static Color StripBg { get { return F5.UiTheme.WinBg; } }
        private static Color StripBorder { get { return F5.UiTheme.WinBorder; } }
        private static readonly Color NextTickColor = new Color(255, 228, 86);
        private static readonly Color FutureTickColor = new Color(240, 246, 255, 220);
        private static readonly Color PassedTickColor = new Color(138, 150, 178, 125);
        private static readonly Color AggroSelfColor = new Color(255, 146, 112);
        private static readonly Color AggroAllyColor = new Color(110, 228, 255);
        private static readonly Color DangerColor = new Color(255, 86, 86);
        private static readonly Color CautionColor = new Color(255, 202, 88);
        private static readonly Color EnrageColor = new Color(255, 108, 198);
        private static readonly Color PhaseP1Color = new Color(172, 220, 255);
        private static readonly Color PhaseP2Color = new Color(255, 224, 112);
        private static readonly Color PhaseP3Color = new Color(255, 156, 102);
        private static readonly Color MutedColor = new Color(204, 216, 238);

        private static bool bigBarReflectInit;
        private static FieldInfo bigBarInfoField;
        private static FieldInfo bigBarCurrentField;

        private readonly HostWeaponStats host;
        private readonly List<BossTacticalEntry> activeBosses = new List<BossTacticalEntry>(4);
        private readonly bool[] encounterWasDead = new bool[256];
        private uint lastSampleTick;

        // Post-fight recap tracking (non-interactive 10s card after a >=5s Boss encounter)
        private bool encounterActive;
        private uint encounterStartTick;
        private string encounterBossName = string.Empty;
        private int encounterPrimaryNpcIndex = -1;
        private int encounterBossMaxHp;
        private int encounterLastBossLife;
        private int encounterPrevLocalLife;
        private int encounterHitsTaken;
        private int encounterMaxSingleHit;
        private int encounterLocalDeaths;
        private int encounterAllyDeaths;

        private uint recapUntilTick;
        private string recapTitle = string.Empty;
        private string recapLine1 = string.Empty;
        private string recapLine2 = string.Empty;
        private bool recapVictory;

        internal bool Visible { get; private set; }
        internal bool OwnsPointer { get { return false; } }
        internal bool ConsumeLeft { get { return false; } }

        internal BossTacticalHud(HostWeaponStats host)
        {
            this.host = host;
        }

        internal void Clear()
        {
            Visible = false;
            activeBosses.Clear();
            lastSampleTick = 0;
            encounterActive = false;
            encounterBossName = string.Empty;
            encounterPrimaryNpcIndex = -1;
            encounterBossMaxHp = 0;
            encounterLastBossLife = 0;
            encounterPrevLocalLife = 0;
            encounterHitsTaken = 0;
            encounterMaxSingleHit = 0;
            encounterLocalDeaths = 0;
            encounterAllyDeaths = 0;
            Array.Clear(encounterWasDead, 0, encounterWasDead.Length);
            recapUntilTick = 0;
            recapTitle = string.Empty;
            recapLine1 = string.Empty;
            recapLine2 = string.Empty;
            recapVictory = false;
        }

        internal void UpdateInteraction(bool canInteract)
        {
            // Anchored directly to the vanilla Boss Health Bar; never blocks combat mouse input.
        }

        // Exact pixel rectangle of Terraria 1.4.6.2's vanilla bottom Boss HP track
        // (verified from BigProgressBarHelper.DrawFancyBar IL: size 456x22 centered at (0.5*W, H-50)).
        internal static Rectangle GetVanillaBossBarTrackRect()
        {
            return Utils.CenteredRectangle(
                Main.ScreenSize.ToVector2() * new Vector2(0.5f, 1f) + new Vector2(0f, -50f),
                new Vector2(456f, 22f));
        }

        internal void SampleTick(Player localPlayer)
        {
            if (host == null || !host.BossTacticalHudEnabled || localPlayer == null || !localPlayer.active || Main.npc == null)
            {
                activeBosses.Clear();
                return;
            }

            uint now = Main.GameUpdateCount;
            if (activeBosses.Count > 0 && (now - lastSampleTick) < 3u)
            {
                return;
            }
            lastSampleTick = now;
            activeBosses.Clear();

            bool isExpertOrMaster = Main.expertMode || Main.masterMode;
            int maxNpcs = Math.Min(Main.maxNPCs, Main.npc.Length);

            int eowTotalLife = 0;
            int eowTotalMax = 0;
            int eowNearestIdx = -1;
            float eowNearestDist = float.MaxValue;
            int creeperCount = 0;
            int skeletronHands = 0;
            int primeLimbs = 0;
            int moonLordAliveEyes = 0;
            int moonLordEyesLife = 0;
            int moonLordEyesMax = 0;
            bool golemHeadDetached = false;

            for (int i = 0; i < maxNpcs; i++)
            {
                NPC n = Main.npc[i];
                if (n == null || !n.active) continue;
                int t = n.type;
                if (t == NPCID.EaterofWorldsHead || t == NPCID.EaterofWorldsBody || t == NPCID.EaterofWorldsTail)
                {
                    eowTotalLife += Math.Max(0, n.life);
                    eowTotalMax += Math.Max(1, n.lifeMax);
                    float d = Vector2.Distance(n.Center, localPlayer.Center);
                    if (d < eowNearestDist)
                    {
                        eowNearestDist = d;
                        eowNearestIdx = i;
                    }
                }
                else if (t == NPCID.Creeper) creeperCount++;
                else if (t == NPCID.SkeletronHand) skeletronHands++;
                else if (t == NPCID.PrimeCannon || t == NPCID.PrimeSaw || t == NPCID.PrimeVice || t == NPCID.PrimeLaser) primeLimbs++;
                else if (t == NPCID.MoonLordHead || t == NPCID.MoonLordHand)
                {
                    moonLordEyesMax += Math.Max(1, n.lifeMax);
                    if (n.ai != null && n.ai.Length > 0 && n.ai[0] != -2f)
                    {
                        moonLordAliveEyes++;
                        moonLordEyesLife += Math.Max(0, n.life);
                    }
                }
                else if (t == NPCID.GolemHeadFree) golemHeadDetached = true;
            }

            if (eowNearestIdx >= 0 && eowTotalMax > 0)
            {
                NPC eow = Main.npc[eowNearestIdx];
                activeBosses.Add(BuildEntry(eow, BossTacticalCatalog.NpcEaterHead, eowTotalLife, eowTotalMax, localPlayer, isExpertOrMaster, null, string.Empty));
            }

            for (int i = 0; i < maxNpcs; i++)
            {
                NPC n = Main.npc[i];
                if (n == null || !n.active || n.lifeMax <= 0) continue;
                int t = n.type;
                if (t == NPCID.EaterofWorldsHead || t == NPCID.EaterofWorldsBody || t == NPCID.EaterofWorldsTail) continue;
                if (t == NPCID.MoonLordHead || t == NPCID.MoonLordHand || t == NPCID.MoonLordFreeEye) continue;
                if (t == NPCID.GolemHead || t == NPCID.GolemHeadFree || t == NPCID.GolemFistLeft || t == NPCID.GolemFistRight) continue;
                if (t == NPCID.TheDestroyerBody || t == NPCID.TheDestroyerTail) continue;
                if (t == NPCID.WallofFleshEye) continue;

                if (!n.boss && !IsKnownMajorBoss(t)) continue;

                int life = n.life;
                int lifeMax = n.lifeMax;
                string phaseOverride = null;
                string extraPart = string.Empty;

                if (t == NPCID.BrainofCthulhu)
                {
                    if (creeperCount > 0)
                    {
                        phaseOverride = "P1 飞眼护盾";
                        extraPart = "飞眼余" + creeperCount.ToString(CultureInfo.InvariantCulture) + "只";
                    }
                    else
                    {
                        phaseOverride = "P2 本体暴露";
                        extraPart = "本体暴露";
                    }
                }
                else if (t == NPCID.SkeletronHead)
                {
                    phaseOverride = skeletronHands > 0 ? "P1 双手防御" : "P2 破防";
                    extraPart = "双手" + skeletronHands.ToString(CultureInfo.InvariantCulture) + "/2";
                }
                else if (t == NPCID.SkeletronPrime)
                {
                    phaseOverride = primeLimbs > 0 ? "P1 机械臂" : "P2 本体";
                    extraPart = "机械臂" + primeLimbs.ToString(CultureInfo.InvariantCulture) + "/4";
                }
                else if (t == NPCID.Golem)
                {
                    phaseOverride = golemHeadDetached ? "P2 头部脱离" : "P1 附体";
                    extraPart = golemHeadDetached ? "躯体可击伤" : "需先破头";
                }
                else if (t == NPCID.MoonLordCore)
                {
                    life = Math.Max(0, n.life) + moonLordEyesLife;
                    lifeMax = Math.Max(1, n.lifeMax) + moonLordEyesMax;
                    bool heartOpen = !n.dontTakeDamage || moonLordAliveEyes == 0;
                    phaseOverride = heartOpen ? "P2 心脏开启" : "P1 三眼封心";
                    extraPart = heartOpen ? "心脏暴露!" : ("三眼余" + moonLordAliveEyes.ToString(CultureInfo.InvariantCulture) + "/3");
                }

                activeBosses.Add(BuildEntry(n, t, life, lifeMax, localPlayer, isExpertOrMaster, phaseOverride, extraPart));
                if (activeBosses.Count >= MaxTrackedBosses) break;
            }

            UpdateEncounterTracking(localPlayer, now);
        }

        private void UpdateEncounterTracking(Player localPlayer, uint now)
        {
            if (activeBosses.Count > 0)
            {
                BossTacticalEntry primary = activeBosses[ResolvePrimaryBossIndex()];
                if (!encounterActive)
                {
                    encounterActive = true;
                    encounterStartTick = now;
                    encounterBossName = string.IsNullOrEmpty(primary.DisplayName) ? "Boss" : primary.DisplayName;
                    encounterPrimaryNpcIndex = primary.NpcIndex;
                    encounterBossMaxHp = Math.Max(1, primary.LifeMax);
                    encounterLastBossLife = Math.Max(0, primary.Life);
                    encounterPrevLocalLife = localPlayer.statLife;
                    encounterHitsTaken = 0;
                    encounterMaxSingleHit = 0;
                    encounterLocalDeaths = 0;
                    encounterAllyDeaths = 0;
                    Array.Clear(encounterWasDead, 0, encounterWasDead.Length);
                    if (Main.player != null)
                    {
                        int pLen = Math.Min(255, Main.player.Length);
                        for (int p = 0; p < pLen; p++)
                        {
                            Player pl = Main.player[p];
                            if (pl != null && pl.active && pl.dead) encounterWasDead[p] = true;
                        }
                    }
                    return;
                }

                if (primary.LifeMax > encounterBossMaxHp) encounterBossMaxHp = primary.LifeMax;
                encounterLastBossLife = Math.Max(0, primary.Life);
                encounterPrimaryNpcIndex = primary.NpcIndex;
                if (!string.IsNullOrEmpty(primary.DisplayName)) encounterBossName = primary.DisplayName;

                if (!localPlayer.dead)
                {
                    if (localPlayer.statLife < encounterPrevLocalLife)
                    {
                        int dmg = encounterPrevLocalLife - localPlayer.statLife;
                        if (dmg > 0)
                        {
                            encounterHitsTaken++;
                            if (dmg > encounterMaxSingleHit) encounterMaxSingleHit = dmg;
                        }
                    }
                    encounterPrevLocalLife = localPlayer.statLife;
                }
                else
                {
                    encounterPrevLocalLife = 0;
                }

                if (Main.player != null)
                {
                    int pLen = Math.Min(255, Main.player.Length);
                    for (int p = 0; p < pLen; p++)
                    {
                        Player pl = Main.player[p];
                        if (pl == null || !pl.active)
                        {
                            encounterWasDead[p] = false;
                            continue;
                        }
                        if (!encounterWasDead[p] && pl.dead)
                        {
                            if (p == Main.myPlayer) encounterLocalDeaths++;
                            else encounterAllyDeaths++;
                        }
                        encounterWasDead[p] = pl.dead;
                    }
                }
            }
            else if (encounterActive)
            {
                encounterActive = false;
                uint elapsedTicks = now >= encounterStartTick ? (now - encounterStartTick) : 0u;
                if (elapsedTicks >= 300u && encounterBossMaxHp > 0)
                {
                    bool npcDead = encounterPrimaryNpcIndex >= 0 && Main.npc != null && encounterPrimaryNpcIndex < Main.npc.Length &&
                                   Main.npc[encounterPrimaryNpcIndex] != null && Main.npc[encounterPrimaryNpcIndex].life <= 0;
                    bool victory = !localPlayer.dead && (encounterLastBossLife <= (int)(encounterBossMaxHp * 0.08f) || npcDead);
                    double durationSec = elapsedTicks / 60.0;
                    int damageDealt = Math.Max(0, encounterBossMaxHp - (victory ? 0 : encounterLastBossLife));
                    int teamDps = (int)Math.Round(damageDealt / Math.Max(1.0, durationSec));
                    int totalDeaths = encounterLocalDeaths + encounterAllyDeaths;

                    recapVictory = victory;
                    recapTitle = "Boss 战报 · " + encounterBossName + (victory ? "（已击杀）" : "（脱战/团灭）");
                    recapLine1 = "耗时 " + FormatDuration(durationSec) + " · 队伍均伤 " + teamDps.ToString(CultureInfo.InvariantCulture) + " DPS";
                    recapLine2 = "本人受击 " + encounterHitsTaken.ToString(CultureInfo.InvariantCulture) +
                                 "次 (最高 -" + encounterMaxSingleHit.ToString(CultureInfo.InvariantCulture) +
                                 ") · 阵亡 " + totalDeaths.ToString(CultureInfo.InvariantCulture) + "次";
                    recapUntilTick = now + 600u;
                }
            }
        }

        private static string FormatDuration(double seconds)
        {
            int total = Math.Max(0, (int)Math.Round(seconds));
            int m = total / 60;
            int s = total % 60;
            return m > 0
                ? (m.ToString(CultureInfo.InvariantCulture) + "分" + s.ToString("00", CultureInfo.InvariantCulture) + "秒")
                : (s.ToString(CultureInfo.InvariantCulture) + "秒");
        }

        internal void DrawUi(SpriteBatch batch)
        {
            if (batch == null || host == null || !host.BossTacticalHudEnabled ||
                Main.gameMenu || Main.dedServ || Main.hideUI || Main.mapFullscreen ||
                Main.ingameOptionsWindow || Main.inFancyUI || Main.onlyDrawFancyUI)
            {
                Visible = false;
                return;
            }

            if (activeBosses.Count == 0)
            {
                uint now = Main.GameUpdateCount;
                if (now < recapUntilTick && !string.IsNullOrEmpty(recapTitle))
                {
                    DynamicSpriteFont recapFont = FontAssets.MouseText != null ? FontAssets.MouseText.Value : null;
                    Texture2D recapPixel = TextureAssets.MagicPixel != null ? TextureAssets.MagicPixel.Value : null;
                    if (recapFont != null && recapPixel != null)
                    {
                        Visible = true;
                        DrawRecapCard(batch, recapPixel, recapFont, now);
                        return;
                    }
                }
                Visible = false;
                return;
            }

            DynamicSpriteFont font = FontAssets.MouseText != null ? FontAssets.MouseText.Value : null;
            Texture2D pixel = TextureAssets.MagicPixel != null ? TextureAssets.MagicPixel.Value : null;
            if (font == null || pixel == null)
            {
                Visible = false;
                return;
            }

            Visible = true;

            Rectangle barRect = GetVanillaBossBarTrackRect();
            int primaryIdx = ResolvePrimaryBossIndex();
            BossTacticalEntry primary = activeBosses[primaryIdx];

            // 1. Draw phase-transition threshold ticks directly onto the vanilla bottom Boss HP track
            DrawPhaseTicksOnVanillaBar(batch, pixel, barRect, primary);

            // 2. Left-top integrated badge right above the vanilla Boss Bar icon & left border
            float topRowY = barRect.Y - 29f;
            float leftEdgeX = barRect.X - 28f;
            DrawPrimaryLeftTag(batch, pixel, font, primary, leftEdgeX, topRowY);

            // 3. Right-top next-phase / part status badge aligned to the vanilla Boss Bar right edge
            DrawPrimaryRightTag(batch, pixel, font, primary, barRect.Right + 6f, topRowY);

            // 4. Despawn danger / target-lost warning strip right above the primary tags (only when triggered)
            float extraTopY = topRowY - 22f;
            if (primary.DespawnSeverity >= BossDespawnSeverity.Caution || !primary.AggroIsValid)
            {
                DrawDespawnAlertStrip(batch, pixel, font, primary, barRect, extraTopY);
                extraTopY -= 21f;
            }

            // 5. Secondary active bosses (e.g. second Twin) as compact 1-line chips cleanly stacked above
            for (int i = 0; i < activeBosses.Count; i++)
            {
                if (i == primaryIdx) continue;
                DrawSecondaryBossChip(batch, pixel, font, activeBosses[i], leftEdgeX, extraTopY);
                extraTopY -= 21f;
            }
        }

        private int ResolvePrimaryBossIndex()
        {
            if (activeBosses.Count <= 1) return 0;
            int vanillaNpcIdx = ReadVanillaBossBarNpcIndex();
            if (vanillaNpcIdx >= 0)
            {
                for (int i = 0; i < activeBosses.Count; i++)
                {
                    if (activeBosses[i].NpcIndex == vanillaNpcIdx) return i;
                }
            }
            return 0;
        }

        private static void DrawPhaseTicksOnVanillaBar(SpriteBatch batch, Texture2D pixel, Rectangle barRect, BossTacticalEntry entry)
        {
            if (entry.Phases == null || entry.Phases.Count == 0) return;
            for (int i = 0; i < entry.Phases.Count; i++)
            {
                BossPhaseThreshold th = entry.Phases[i];
                if (th.HpFraction <= 0.01f || th.HpFraction >= 0.99f) continue;

                int tx = (int)Math.Round(barRect.X + barRect.Width * th.HpFraction);
                bool isNext = entry.NextPhaseThreshold == th;
                bool passed = entry.HpFraction <= th.HpFraction + 0.0005f;
                Color tickCol = isNext ? NextTickColor : (passed ? PassedTickColor : FutureTickColor);
                int tickW = isNext ? 2 : 1;

                // Subtle 1px black outline for contrast against bright red fill
                batch.Draw(pixel, new Rectangle(tx - 1, barRect.Y - 3, tickW + 2, barRect.Height + 6), new Rectangle(0, 0, 1, 1), Color.Black * (isNext ? 0.80f : 0.45f));
                batch.Draw(pixel, new Rectangle(tx, barRect.Y - 3, tickW, barRect.Height + 6), new Rectangle(0, 0, 1, 1), tickCol);

                if (isNext)
                {
                    // Bright gold top & bottom cap on the next upcoming phase tick
                    batch.Draw(pixel, new Rectangle(tx - 3, barRect.Y - 5, 8, 2), new Rectangle(0, 0, 1, 1), NextTickColor);
                    batch.Draw(pixel, new Rectangle(tx - 3, barRect.Bottom + 3, 8, 2), new Rectangle(0, 0, 1, 1), NextTickColor);
                }
            }
        }

        private static void DrawPrimaryLeftTag(
            SpriteBatch batch,
            Texture2D pixel,
            DynamicSpriteFont font,
            BossTacticalEntry entry,
            float x,
            float y)
        {
            const float sc = 0.64f;
            const float padX = 7f;
            const float pillH = 20f;

            string aggroText = FormatAggroBadge(entry);
            Color aggroCol = !entry.AggroIsValid
                ? DangerColor
                : (entry.AggroIsLocalPlayer ? AggroSelfColor : AggroAllyColor);

            string phaseText = entry.CurrentPhaseLabel ?? string.Empty;
            bool hasPhase = !string.IsNullOrEmpty(phaseText);
            Color phaseCol = phaseText.StartsWith("P3", StringComparison.Ordinal) || phaseText.Contains("狂")
                ? PhaseP3Color
                : (phaseText.StartsWith("P2", StringComparison.Ordinal) ? PhaseP2Color : PhaseP1Color);

            string distText = FormatDistanceBadge(entry);
            Color distCol = ResolveDespawnColor(entry.DespawnSeverity);

            string enrageText = entry.EnrageWarning;
            bool hasEnrage = !string.IsNullOrEmpty(enrageText);

            string sep = " · ";
            float wAggro = font.MeasureString(aggroText).X * sc;
            float wSep = font.MeasureString(sep).X * sc;
            float wPhase = hasPhase ? font.MeasureString(phaseText).X * sc : 0f;
            float wDist = font.MeasureString(distText).X * sc;
            float wEnrage = hasEnrage ? font.MeasureString(enrageText).X * sc : 0f;

            float contentW = wAggro + (hasPhase ? (wSep + wPhase) : 0f) + wSep + wDist + (hasEnrage ? (wSep + wEnrage) : 0f);
            int boxW = (int)Math.Ceiling(contentW + padX * 2f);
            int boxH = (int)pillH;

            Color borderCol = entry.DespawnSeverity >= BossDespawnSeverity.Danger
                ? DangerColor * (0.60f + 0.40f * (float)Math.Sin(Main.GlobalTimeWrappedHourly * 10.0))
                : (entry.DespawnSeverity == BossDespawnSeverity.Caution ? CautionColor : StripBorder);

            DrawFramedPill(batch, pixel, (int)x, (int)y, boxW, boxH, StripBg, borderCol);

            float cx = x + padX;
            float cy = y + 2f;
            DrawText(batch, font, aggroText, cx, cy, aggroCol, sc);
            cx += wAggro;
            if (hasPhase)
            {
                DrawText(batch, font, sep, cx, cy, MutedColor * 0.7f, sc);
                cx += wSep;
                DrawText(batch, font, phaseText, cx, cy, phaseCol, sc);
                cx += wPhase;
            }
            DrawText(batch, font, sep, cx, cy, MutedColor * 0.7f, sc);
            cx += wSep;
            DrawText(batch, font, distText, cx, cy, distCol, sc);
            if (hasEnrage)
            {
                cx += wDist;
                DrawText(batch, font, sep, cx, cy, MutedColor * 0.7f, sc);
                cx += wSep;
                float pulse = 0.72f + 0.28f * (float)Math.Sin(Main.GlobalTimeWrappedHourly * 10.0);
                DrawText(batch, font, enrageText, cx, cy, EnrageColor * pulse, sc);
            }
        }

        private static void DrawPrimaryRightTag(
            SpriteBatch batch,
            Texture2D pixel,
            DynamicSpriteFont font,
            BossTacticalEntry entry,
            float rightX,
            float y)
        {
            string txt = string.Empty;
            Color col = NextTickColor;
            if (entry.NextPhaseThreshold != null)
            {
                txt = "下阶段 " + entry.NextPhaseThreshold.ShortLabel + " · 余" +
                    entry.HpToNextPhase.ToString("N0", CultureInfo.InvariantCulture) + "血";
                col = entry.HpFractionToNextPhase <= 0.12f ? NextTickColor : PhaseP1Color;
            }
            else if (!string.IsNullOrEmpty(entry.ExtraPartStatus))
            {
                txt = entry.ExtraPartStatus;
                col = PhaseP2Color;
            }
            if (string.IsNullOrEmpty(txt)) return;

            const float sc = 0.62f;
            const float padX = 7f;
            const int boxH = 20;
            float w = font.MeasureString(txt).X * sc;
            int boxW = (int)Math.Ceiling(w + padX * 2f);
            int bx = (int)(rightX - boxW);
            DrawFramedPill(batch, pixel, bx, (int)y, boxW, boxH, StripBg, StripBorder);
            DrawText(batch, font, txt, bx + padX, y + 2f, col, sc);
        }

        private static void DrawDespawnAlertStrip(
            SpriteBatch batch,
            Texture2D pixel,
            DynamicSpriteFont font,
            BossTacticalEntry entry,
            Rectangle barRect,
            float y)
        {
            string arrow = FormatDirectionArrow(entry.DirectionX, entry.DirectionY);
            string msg;
            Color col;
            if (entry.DespawnSeverity == BossDespawnSeverity.Despawning)
            {
                string secTxt = entry.TimeLeftTicks > 0 && entry.TimeLeftTicks < 750
                    ? (" · 剩" + (entry.TimeLeftTicks / 60f).ToString("0.0", CultureInfo.InvariantCulture) + "s")
                    : string.Empty;
                msg = arrow + " 正在脱战! 距离 " +
                    ((int)Math.Round(entry.DistanceTiles)).ToString(CultureInfo.InvariantCulture) + "/" +
                    ((int)Math.Round(entry.DespawnRangeTiles)).ToString(CultureInfo.InvariantCulture) + "格" + secTxt + " · 速拉近!";
                float pulse = 0.70f + 0.30f * (float)Math.Sin(Main.GlobalTimeWrappedHourly * 12.0);
                col = DangerColor * pulse;
            }
            else if (entry.DespawnSeverity == BossDespawnSeverity.Danger)
            {
                msg = arrow + " 脱战高危! 距离 " +
                    ((int)Math.Round(entry.DistanceTiles)).ToString(CultureInfo.InvariantCulture) + "/" +
                    ((int)Math.Round(entry.DespawnRangeTiles)).ToString(CultureInfo.InvariantCulture) + "格 (" +
                    ((int)Math.Round(entry.DespawnRiskRatio * 100f)).ToString(CultureInfo.InvariantCulture) + "%) · 立即靠拢";
                col = DangerColor;
            }
            else if (entry.DespawnSeverity == BossDespawnSeverity.Caution)
            {
                msg = arrow + " 距离偏远 " +
                    ((int)Math.Round(entry.DistanceTiles)).ToString(CultureInfo.InvariantCulture) + "/" +
                    ((int)Math.Round(entry.DespawnRangeTiles)).ToString(CultureInfo.InvariantCulture) + "格 · 注意防脱战";
                col = CautionColor;
            }
            else
            {
                msg = arrow + " 仇恨目标丢失/阵亡 · Boss 可能切换目标或脱战";
                col = CautionColor;
            }

            const float sc = 0.62f;
            float w = font.MeasureString(msg).X * sc;
            int boxW = (int)Math.Ceiling(w + 16f);
            int bx = (int)(barRect.Center.X - boxW * 0.5f);
            DrawFramedPill(batch, pixel, bx, (int)y, boxW, 19, new Color(36, 14, 22, 232), col * 0.90f);
            DrawText(batch, font, msg, bx + 8f, y + 2f, col, sc);
        }

        private static void DrawSecondaryBossChip(
            SpriteBatch batch,
            Texture2D pixel,
            DynamicSpriteFont font,
            BossTacticalEntry entry,
            float x,
            float y)
        {
            string name = entry.DisplayName;
            if (name.Length > 8) name = name.Substring(0, 8) + "..";
            string hpPct = (entry.HpFraction * 100f).ToString("0.0", CultureInfo.InvariantCulture) + "%";
            string phasePart = string.IsNullOrEmpty(entry.CurrentPhaseLabel) ? string.Empty : (" · " + entry.CurrentPhaseLabel);
            string txt = name + " " + hpPct + " · " + FormatAggroBadge(entry) + phasePart + " · " + FormatDistanceBadge(entry);
            const float sc = 0.58f;
            float w = font.MeasureString(txt).X * sc;
            int boxW = (int)Math.Ceiling(w + 14f);
            Color border = entry.DespawnSeverity >= BossDespawnSeverity.Danger ? DangerColor : StripBorder;
            DrawFramedPill(batch, pixel, (int)x, (int)y, boxW, 18, StripBg, border * 0.85f);
            DrawText(batch, font, txt, x + 7f, y + 2f, entry.DespawnSeverity >= BossDespawnSeverity.Danger ? DangerColor : MutedColor, sc);
        }

        private static void DrawFramedPill(SpriteBatch batch, Texture2D pixel, int x, int y, int w, int h, Color bg, Color border)
        {
            batch.Draw(pixel, new Rectangle(x, y, w, h), new Rectangle(0, 0, 1, 1), bg);
            batch.Draw(pixel, new Rectangle(x, y, w, 1), new Rectangle(0, 0, 1, 1), border);
            batch.Draw(pixel, new Rectangle(x, y + h - 1, w, 1), new Rectangle(0, 0, 1, 1), border);
            batch.Draw(pixel, new Rectangle(x, y, 1, h), new Rectangle(0, 0, 1, 1), border);
            batch.Draw(pixel, new Rectangle(x + w - 1, y, 1, h), new Rectangle(0, 0, 1, 1), border);
        }

        private static int ReadVanillaBossBarNpcIndex()
        {
            if (Main.BigBossProgressBar == null) return -1;
            if (!bigBarReflectInit)
            {
                bigBarReflectInit = true;
                try
                {
                    BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
                    Type t = typeof(BigProgressBarSystem);
                    bigBarInfoField = t.GetField("_info", flags);
                    bigBarCurrentField = t.GetField("_currentBar", flags);
                }
                catch
                {
                }
            }

            try
            {
                if (bigBarCurrentField != null && bigBarCurrentField.GetValue(Main.BigBossProgressBar) == null)
                {
                    return -1;
                }
                if (bigBarInfoField != null)
                {
                    object boxed = bigBarInfoField.GetValue(Main.BigBossProgressBar);
                    if (boxed is BigProgressBarInfo)
                    {
                        return ((BigProgressBarInfo)boxed).npcIndexToAimAt;
                    }
                }
            }
            catch
            {
            }
            return -1;
        }

        private static BossTacticalEntry BuildEntry(
            NPC npc,
            int profileType,
            int life,
            int lifeMax,
            Player localPlayer,
            bool isExpertOrMaster,
            string phaseOverride,
            string extraPartStatus)
        {
            BossTacticalProfile profile = BossTacticalCatalog.GetProfile(profileType, isExpertOrMaster);
            string displayName = !string.IsNullOrEmpty(profile.DefaultName)
                ? profile.DefaultName
                : (string.IsNullOrEmpty(npc.FullName) ? (npc.TypeName ?? "Boss") : npc.FullName);

            var entry = new BossTacticalEntry
            {
                NpcIndex = npc.whoAmI,
                NpcType = profileType,
                DisplayName = displayName,
                ExtraPartStatus = extraPartStatus ?? string.Empty
            };

            int tgt = npc.target;
            Player targetPlayer = (tgt >= 0 && Main.player != null && tgt < Main.player.Length) ? Main.player[tgt] : null;
            if (targetPlayer != null && targetPlayer.active && !targetPlayer.dead && !targetPlayer.ghost)
            {
                entry.AggroPlayerIndex = tgt;
                entry.AggroIsValid = true;
                entry.AggroIsLocalPlayer = tgt == Main.myPlayer;
                entry.AggroPlayerName = entry.AggroIsLocalPlayer
                    ? "你"
                    : (string.IsNullOrEmpty(targetPlayer.name) ? ("P" + tgt.ToString(CultureInfo.InvariantCulture)) : targetPlayer.name);
            }
            else if (targetPlayer != null && targetPlayer.active && (targetPlayer.dead || targetPlayer.ghost))
            {
                entry.AggroPlayerIndex = tgt;
                entry.AggroIsValid = false;
                entry.AggroTargetDead = true;
                entry.AggroPlayerName = "目标阵亡";
            }
            else
            {
                entry.AggroPlayerIndex = -1;
                entry.AggroIsValid = false;
                entry.AggroPlayerName = "无目标";
            }

            float nearestDistPx = Vector2.Distance(npc.Center, localPlayer.Center);
            if (Main.player != null)
            {
                int pLen = Math.Min(255, Main.player.Length);
                for (int p = 0; p < pLen; p++)
                {
                    Player pl = Main.player[p];
                    if (pl == null || !pl.active || pl.dead || pl.ghost) continue;
                    float d = Vector2.Distance(npc.Center, pl.Center);
                    if (d < nearestDistPx) nearestDistPx = d;
                }
            }

            Vector2 toBoss = npc.Center - localPlayer.Center;
            float len = toBoss.Length();
            if (len > 1f)
            {
                entry.DirectionX = toBoss.X / len;
                entry.DirectionY = toBoss.Y / len;
            }

            Player biomeRef = (entry.AggroIsValid && targetPlayer != null) ? targetPlayer : localPlayer;
            entry.EnrageWarning = DetectEnrageWarning(profileType, biomeRef);

            BossTacticalCatalog.EvaluatePhaseAndDespawn(
                entry,
                profile,
                life,
                lifeMax,
                nearestDistPx / TileSize,
                npc.despawnEncouraged,
                npc.timeLeft,
                phaseOverride);

            return entry;
        }

        private static string DetectEnrageWarning(int npcType, Player refPlayer)
        {
            if (npcType == BossTacticalCatalog.NpcEmpressOfLight && Main.dayTime) return "☀白昼狂暴";
            if ((npcType == BossTacticalCatalog.NpcSkeletronHead || npcType == BossTacticalCatalog.NpcSkeletronPrime) && Main.dayTime) return "☀黎明狂暴";
            if ((npcType == BossTacticalCatalog.NpcEyeOfCthulhu || npcType == BossTacticalCatalog.NpcRetinazer ||
                 npcType == BossTacticalCatalog.NpcSpazmatism || npcType == BossTacticalCatalog.NpcTheDestroyer) && Main.dayTime) return "☀天亮撤离";
            if (refPlayer != null)
            {
                if (npcType == BossTacticalCatalog.NpcPlantera && (!refPlayer.ZoneJungle || refPlayer.ZoneOverworldHeight)) return "⚠出丛林狂暴";
                if (npcType == BossTacticalCatalog.NpcQueenBee && !refPlayer.ZoneJungle) return "⚠出丛林狂暴";
                if (npcType == BossTacticalCatalog.NpcDukeFishron && !refPlayer.ZoneBeach) return "⚠出海狂暴";
            }
            return string.Empty;
        }

        private static bool IsKnownMajorBoss(int type)
        {
            return type == NPCID.KingSlime || type == NPCID.EyeofCthulhu || type == NPCID.BrainofCthulhu ||
                   type == NPCID.QueenBee || type == NPCID.SkeletronHead || type == NPCID.Deerclops ||
                   type == NPCID.WallofFlesh || type == NPCID.QueenSlimeBoss || type == NPCID.Retinazer ||
                   type == NPCID.Spazmatism || type == NPCID.TheDestroyer || type == NPCID.SkeletronPrime ||
                   type == NPCID.Plantera || type == NPCID.Golem || type == NPCID.DukeFishron ||
                   type == NPCID.HallowBoss || type == NPCID.CultistBoss || type == NPCID.MoonLordCore ||
                   type == NPCID.DD2Betsy || type == NPCID.MourningWood || type == NPCID.Pumpking ||
                   type == NPCID.Everscream || type == NPCID.SantaNK1 || type == NPCID.IceQueen ||
                   type == NPCID.MartianSaucerCore || type == NPCID.PirateShip;
        }

        private static string FormatAggroBadge(BossTacticalEntry entry)
        {
            if (!entry.AggroIsValid) return entry.AggroTargetDead ? "⚠目标阵亡" : "⚠无仇恨";
            string n = entry.AggroPlayerName;
            if (n.Length > 7) n = n.Substring(0, 7) + "..";
            return "仇恨:" + n;
        }

        private static string FormatDistanceBadge(BossTacticalEntry entry)
        {
            int d = (int)Math.Round(entry.DistanceTiles);
            if (entry.DespawnSeverity >= BossDespawnSeverity.Danger)
            {
                return "⚠" + d.ToString(CultureInfo.InvariantCulture) + "/" +
                    ((int)Math.Round(entry.DespawnRangeTiles)).ToString(CultureInfo.InvariantCulture) + "格";
            }
            return d.ToString(CultureInfo.InvariantCulture) + "格";
        }

        private static string FormatDirectionArrow(float dx, float dy)
        {
            if (Math.Abs(dx) < 0.01f && Math.Abs(dy) < 0.01f) return "•";
            double angle = Math.Atan2(dy, dx) * (180.0 / Math.PI);
            if (angle >= -22.5 && angle < 22.5) return "→";
            if (angle >= 22.5 && angle < 67.5) return "↘";
            if (angle >= 67.5 && angle < 112.5) return "↓";
            if (angle >= 112.5 && angle < 157.5) return "↙";
            if (angle >= -67.5 && angle < -22.5) return "↗";
            if (angle >= -112.5 && angle < -67.5) return "↑";
            if (angle >= -157.5 && angle < -112.5) return "↖";
            return "←";
        }

        private void DrawRecapCard(SpriteBatch batch, Texture2D pixel, DynamicSpriteFont font, uint now)
        {
            const float cardW = 380f;
            const float cardH = 56f;
            float x = (Main.screenWidth - cardW) * 0.5f;
            float y = Math.Max(12f, Main.screenHeight - cardH - 58f);
            Color accent = recapVictory ? F5.UiTheme.BtnOnText : CautionColor;
            var rect = new F5.F5Rect(x, y, cardW, cardH);
            F5.UiTheme.DrawGlassPanel(batch, pixel, rect, StripBg, accent * 0.90f, topAccent: true, chamfered: true);

            // Remaining display timer bar
            float remRatio = (float)(recapUntilTick - now) / 600f;
            if (remRatio < 0f) remRatio = 0f;
            if (remRatio > 1f) remRatio = 1f;
            int barW = Math.Max(2, (int)Math.Round((cardW - 4f) * remRatio));
            batch.Draw(pixel, new Rectangle((int)x + 2, (int)(y + cardH - 3f), barW, 2), new Rectangle(0, 0, 1, 1), accent * 0.85f);

            DrawText(batch, font, recapTitle, x + 10f, y + 5f, accent, 0.56f);
            DrawText(batch, font, recapLine1, x + 10f, y + 22f, Color.White, 0.50f);
            DrawText(batch, font, recapLine2, x + 10f, y + 37f, MutedColor, 0.48f);
        }

        private static Color ResolveDespawnColor(BossDespawnSeverity severity)
        {
            if (severity >= BossDespawnSeverity.Danger) return DangerColor;
            if (severity == BossDespawnSeverity.Caution) return CautionColor;
            return MutedColor;
        }

        private static void DrawText(SpriteBatch batch, DynamicSpriteFont font, string text, float x, float y, Color color, float scale)
        {
            if (string.IsNullOrEmpty(text)) return;
            Utils.DrawBorderStringFourWay(batch, font, text, x, y, color, Color.Black, Vector2.Zero, scale);
        }
    }
}
