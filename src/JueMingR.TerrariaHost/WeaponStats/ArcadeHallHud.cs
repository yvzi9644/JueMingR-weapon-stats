using System;
using System.Collections.Generic;
using System.IO;
using JueMingR.Features.WeaponStats;
using JueMingR.TerrariaHost.F5;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using ReLogic.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.GameInput;

namespace JueMingR.TerrariaHost.WeaponStats
{
    // Idle Arcade Hall modal featuring "Zenith Sword 2048" & "Mine Sweeper",
    // built-in AFK player HP safety alert, opacity toggle, collapsible mini bar,
    // and persistent local high-score records.
    internal sealed class ArcadeHallHud
    {
        private enum ArcadeTab : byte
        {
            Zenith2048 = 0,
            MineSweeper = 1,
            Snake = 2,
            Records = 3
        }

        private enum HitKind : byte
        {
            Close,
            ToggleCollapse,
            ToggleAlpha,
            Tab2048,
            TabMine,
            TabSnake,
            TabRecords,
            Z2048Undo,
            Z2048Reset,
            Z2048Move,
            MineDiff,
            MineReset,
            SnakeDir,
            SnakePause,
            SnakeReset
        }

        private struct HitTarget
        {
            internal F5Rect Rect;
            internal HitKind Kind;
            internal int Arg;
        }

        private const float PanelW = 560f;
        private const float PanelH = 540f;
        private const float MiniW = 320f;
        private const float HeaderH = 30f;
        private const float ScreenMargin = 8f;
        private const float SwipeThreshold = 26f;

        private const int ItemFlagIcon = 337;          // RedBanner
        private const int ItemDynamiteIcon = 167;      // Dynamite
        private const int ItemChlorophyteIcon = 947;   // ChlorophyteOre
        private const int ItemGelIcon = 23;            // Gel
        private const int ItemGoldCoinIcon = 73;       // GoldCoin

        private readonly string scoresPath;
        private readonly Zenith2048Game game2048 = new Zenith2048Game();
        private readonly MineSweeperGame gameMine = new MineSweeperGame();
        private readonly SlimeSnakeGame gameSnake = new SlimeSnakeGame();
        private readonly ArcadeScoreRecord scores;
        private readonly List<HitTarget> hits = new List<HitTarget>(32);

        private ArcadeTab activeTab = ArcadeTab.Zenith2048;
        private bool visible;
        private bool collapsed;
        private bool translucent;
        private bool prevLeftDown;
        private bool prevRightDown;
        private bool prevEscDown;
        private bool prevUpDown;
        private bool prevDownDown;
        private bool prevLeftKeyDown;
        private bool prevRightKeyDown;
        private bool leftTail;
        private bool draggingWindow;
        private bool swipeActive;
        private Vector2 swipeStart;
        private Vector2 dragOffset;
        private float winX = -1f;
        private float winY = -1f;
        private float lastMouseUiX;
        private float lastMouseUiY;
        private float pulseClock;
        private string bannerText = string.Empty;
        private float bannerTimer;
        private string afkAlertText = string.Empty;
        private uint lastAfkPollTick;

        private F5Rect panelBounds;
        private F5Rect headerBounds;
        private F5Rect z2048BoardRect;
        private F5Rect mineBoardRect;
        private float mineCellSize = 24f;
        private bool mineRecordedThisFinish;

        internal bool Visible { get { return visible; } }
        internal bool OwnsPointer { get; private set; }
        internal bool ConsumeLeft { get; private set; }
        internal bool ConsumeRight { get; private set; }
        internal bool ConsumeWheel { get; private set; }

        internal ArcadeHallHud(HostWeaponStats host)
        {
            scoresPath = Path.Combine(host.GameDirectory, "JueMingRData", "config", "arcade-scores.json");
            scores = ArcadeScoreStorage.Load(scoresPath);
            if (scores.Saved2048Board != null)
            {
                game2048.RestoreState(
                    scores.Saved2048Board,
                    scores.Saved2048Score,
                    scores.Saved2048BestTier,
                    scores.Saved2048Moves,
                    scores.Saved2048Won);
            }
        }

        internal void Open()
        {
            visible = true;
            collapsed = false;
            prevLeftDown = true;
            prevRightDown = true;
            prevEscDown = true;
            prevUpDown = true;
            prevDownDown = true;
            prevLeftKeyDown = true;
            prevRightKeyDown = true;
            leftTail = false;
            draggingWindow = false;
            swipeActive = false;
        }

        internal void Close()
        {
            visible = false;
            draggingWindow = false;
            swipeActive = false;
            leftTail = false;
            OwnsPointer = false;
            ConsumeLeft = false;
            ConsumeRight = false;
            ConsumeWheel = false;
        }

        internal void Clear()
        {
            Close();
        }

        private void EnsureBounds()
        {
            float curW = collapsed ? MiniW : PanelW;
            float curH = collapsed ? HeaderH : PanelH;
            float sw = Math.Max(curW + ScreenMargin * 2f, Main.screenWidth);
            float sh = Math.Max(curH + ScreenMargin * 2f, Main.screenHeight);
            if (winX < 0f || winY < 0f)
            {
                winX = Math.Max(ScreenMargin, (sw - PanelW) * 0.5f);
                winY = Math.Max(ScreenMargin, (sh - PanelH) * 0.5f);
            }
            winX = MathHelper.Clamp(winX, ScreenMargin, sw - curW - ScreenMargin);
            winY = MathHelper.Clamp(winY, ScreenMargin, sh - curH - ScreenMargin);
            panelBounds = new F5Rect(winX, winY, curW, curH);
            headerBounds = new F5Rect(winX, winY, curW - (collapsed ? 58f : 104f), HeaderH);
        }

        internal void UpdateInteraction(bool allowInput)
        {
            OwnsPointer = false;
            ConsumeLeft = false;
            ConsumeRight = false;
            ConsumeWheel = false;

            if (!visible)
            {
                draggingWindow = false;
                swipeActive = false;
                leftTail = false;
                return;
            }

            float dt = 1f / 60f;
            pulseClock += dt;
            if (bannerTimer > 0f)
            {
                bannerTimer -= dt;
                if (bannerTimer < 0f) bannerTimer = 0f;
            }

            if (!collapsed)
            {
                game2048.TickAnimations(dt);
                if (activeTab == ArcadeTab.MineSweeper)
                {
                    gameMine.Tick(dt);
                }
                else if (activeTab == ArcadeTab.Snake)
                {
                    if (gameSnake.Tick(dt) && gameSnake.Score > scores.BestSnakeScore)
                    {
                        scores.BestSnakeScore = gameSnake.Score;
                        ArcadeScoreStorage.Save(scoresPath, scores);
                    }
                }
            }

            if (!allowInput)
            {
                draggingWindow = false;
                swipeActive = false;
                leftTail = false;
                return;
            }

            EnsureBounds();

            MouseState ms = Mouse.GetState();
            KeyboardState ks = Keyboard.GetState();
            float uiScale = Main.UIScale > 0.01f ? Main.UIScale : 1f;
            float mx = ms.X / uiScale;
            float my = ms.Y / uiScale;
            lastMouseUiX = mx;
            lastMouseUiY = my;

            bool leftDown = ms.LeftButton == ButtonState.Pressed;
            bool rightDown = ms.RightButton == ButtonState.Pressed;
            bool escDown = ks.IsKeyDown(Keys.Escape);

            bool leftPressed = leftDown && !prevLeftDown;
            bool rightPressed = rightDown && !prevRightDown;
            bool escPressed = escDown && !prevEscDown;
            prevLeftDown = leftDown;
            prevRightDown = rightDown;
            prevEscDown = escDown;

            if (!collapsed && escPressed)
            {
                Close();
                ConsumeLeft = true;
                ConsumeRight = true;
                return;
            }

            // Arrow keys drive 2048 when open and expanded (does not touch WASD movement).
            bool upDown = ks.IsKeyDown(Keys.Up);
            bool downDown = ks.IsKeyDown(Keys.Down);
            bool lkDown = ks.IsKeyDown(Keys.Left);
            bool rkDown = ks.IsKeyDown(Keys.Right);
            bool upPressed = upDown && !prevUpDown;
            bool downPressed = downDown && !prevDownDown;
            bool lkPressed = lkDown && !prevLeftKeyDown;
            bool rkPressed = rkDown && !prevRightKeyDown;
            prevUpDown = upDown;
            prevDownDown = downDown;
            prevLeftKeyDown = lkDown;
            prevRightKeyDown = rkDown;

            if (!collapsed && activeTab == ArcadeTab.Zenith2048)
            {
                if (upPressed) TryMove2048(0);
                else if (downPressed) TryMove2048(1);
                else if (lkPressed) TryMove2048(2);
                else if (rkPressed) TryMove2048(3);
            }
            else if (!collapsed && activeTab == ArcadeTab.Snake)
            {
                if (upPressed) gameSnake.SetDirection(0);
                else if (downPressed) gameSnake.SetDirection(1);
                else if (lkPressed) gameSnake.SetDirection(2);
                else if (rkPressed) gameSnake.SetDirection(3);
            }

            bool inside = panelBounds.Contains(mx, my);
            if (inside || draggingWindow || swipeActive || leftTail)
            {
                OwnsPointer = true;
                if (inside && PlayerInput.ScrollWheelDeltaForUI != 0)
                {
                    ConsumeWheel = true;
                }
            }

            if (!leftDown)
            {
                draggingWindow = false;
                swipeActive = false;
                if (leftTail)
                {
                    leftTail = false;
                    ConsumeLeft = true;
                }
            }

            if (draggingWindow)
            {
                winX = mx - dragOffset.X;
                winY = my - dragOffset.Y;
                EnsureBounds();
                ConsumeLeft = true;
                return;
            }

            if (swipeActive && !collapsed && activeTab == ArcadeTab.Zenith2048)
            {
                float dx = mx - swipeStart.X;
                float dy = my - swipeStart.Y;
                if (Math.Abs(dx) >= SwipeThreshold || Math.Abs(dy) >= SwipeThreshold)
                {
                    swipeActive = false;
                    if (Math.Abs(dx) >= Math.Abs(dy)) TryMove2048(dx > 0f ? 3 : 2);
                    else TryMove2048(dy > 0f ? 1 : 0);
                }
                ConsumeLeft = true;
                return;
            }

            if (rightPressed && inside)
            {
                ConsumeRight = true;
                if (!collapsed && activeTab == ArcadeTab.MineSweeper && mineBoardRect.Contains(mx, my))
                {
                    int cx = (int)((mx - mineBoardRect.X) / mineCellSize);
                    int cy = (int)((my - mineBoardRect.Y) / mineCellSize);
                    gameMine.ToggleFlag(cx, cy);
                }
                return;
            }

            if (leftPressed && inside)
            {
                ConsumeLeft = true;
                leftTail = true;

                // Check header buttons first, then drag region.
                for (int i = hits.Count - 1; i >= 0; i--)
                {
                    if (hits[i].Rect.Contains(mx, my))
                    {
                        HandleClick(hits[i]);
                        return;
                    }
                }

                if (headerBounds.Contains(mx, my))
                {
                    draggingWindow = true;
                    dragOffset = new Vector2(mx - winX, my - winY);
                    return;
                }

                if (!collapsed && activeTab == ArcadeTab.Zenith2048 && z2048BoardRect.Contains(mx, my))
                {
                    swipeActive = true;
                    swipeStart = new Vector2(mx, my);
                    return;
                }

                if (!collapsed && activeTab == ArcadeTab.MineSweeper && mineBoardRect.Contains(mx, my))
                {
                    int cx = (int)((mx - mineBoardRect.X) / mineCellSize);
                    int cy = (int)((my - mineBoardRect.Y) / mineCellSize);
                    if (cx >= 0 && cy >= 0 && cx < gameMine.Cols && cy < gameMine.Rows)
                    {
                        if (gameMine.Revealed[cx, cy]) gameMine.ChordReveal(cx, cy);
                        else gameMine.Reveal(cx, cy);
                        CheckMineFinish();
                    }
                }
            }
        }

        private void HandleClick(HitTarget hit)
        {
            switch (hit.Kind)
            {
                case HitKind.Close:
                    Close();
                    break;
                case HitKind.ToggleCollapse:
                    collapsed = !collapsed;
                    draggingWindow = false;
                    swipeActive = false;
                    EnsureBounds();
                    break;
                case HitKind.ToggleAlpha:
                    translucent = !translucent;
                    break;
                case HitKind.Tab2048:
                    activeTab = ArcadeTab.Zenith2048;
                    break;
                case HitKind.TabMine:
                    activeTab = ArcadeTab.MineSweeper;
                    break;
                case HitKind.TabSnake:
                    activeTab = ArcadeTab.Snake;
                    break;
                case HitKind.TabRecords:
                    activeTab = ArcadeTab.Records;
                    break;
                case HitKind.Z2048Undo:
                    if (game2048.Undo()) Save2048Snapshot();
                    break;
                case HitKind.Z2048Reset:
                    game2048.Reset();
                    bannerText = string.Empty;
                    bannerTimer = 0f;
                    Save2048Snapshot();
                    break;
                case HitKind.Z2048Move:
                    TryMove2048(hit.Arg);
                    break;
                case HitKind.MineDiff:
                    gameMine.Reset((MineDifficulty)hit.Arg);
                    mineRecordedThisFinish = false;
                    break;
                case HitKind.MineReset:
                    gameMine.Reset(gameMine.Difficulty);
                    mineRecordedThisFinish = false;
                    break;
                case HitKind.SnakeDir:
                    gameSnake.SetDirection(hit.Arg);
                    break;
                case HitKind.SnakePause:
                    gameSnake.TogglePause();
                    break;
                case HitKind.SnakeReset:
                    gameSnake.Reset();
                    break;
            }
        }

        private void Save2048Snapshot()
        {
            int[] b16;
            int sc, bt, mv;
            bool won;
            game2048.ExportState(out b16, out sc, out bt, out mv, out won);
            scores.Saved2048Board = b16;
            scores.Saved2048Score = sc;
            scores.Saved2048BestTier = bt;
            scores.Saved2048Moves = mv;
            scores.Saved2048Won = won;
            ArcadeScoreStorage.Save(scoresPath, scores);
        }

        private void TryMove2048(int dir)
        {
            if (!game2048.Move(dir)) return;

            if (game2048.Score > scores.Best2048Score)
            {
                scores.Best2048Score = game2048.Score;
            }
            if (game2048.BestTierInRun > scores.Best2048Tier)
            {
                scores.Best2048Tier = game2048.BestTierInRun;
            }
            if (game2048.JustWon)
            {
                game2048.JustWon = false;
                scores.ZenithCraftCount++;
                bannerText = "★ 恭喜合出「天顶剑」！可继续无尽冲分 ★";
                bannerTimer = 5f;
            }
            Save2048Snapshot();
        }

        private void CheckMineFinish()
        {
            if (!gameMine.Finished || mineRecordedThisFinish) return;
            mineRecordedThisFinish = true;
            if (gameMine.Victory)
            {
                int sec = Math.Max(1, (int)Math.Ceiling(gameMine.ElapsedSeconds));
                bool newBest = scores.TryRecordMineWin(gameMine.Difficulty, sec);
                ArcadeScoreStorage.Save(scoresPath, scores);
                bannerText = newBest ? "★ 新纪录！用时 " + sec + " 秒通关 ★" : "通关成功！用时 " + sec + " 秒";
                bannerTimer = 4f;
            }
        }

        internal void DrawUi(SpriteBatch sb)
        {
            if (!visible || sb == null) return;
            EnsureBounds();
            hits.Clear();

            Texture2D px = TextureAssets.MagicPixel.Value;
            DynamicSpriteFont font = FontAssets.MouseText.Value;
            if (px == null || font == null) return;

            // AFK HP safety check
            Player p = Main.LocalPlayer;
            float hpRatio = 1f;
            if (p != null && p.active && p.statLifeMax2 > 0)
            {
                hpRatio = MathHelper.Clamp((float)p.statLife / p.statLifeMax2, 0f, 1f);
            }
            bool hpDanger = hpRatio < 0.70f;
            float pulse = hpDanger ? (0.5f + 0.5f * (float)Math.Sin(pulseClock * 8f)) : 0f;

            byte bgAlpha = (byte)(translucent ? 184 : 242);
            Color bg = new Color((byte)11, (byte)20, (byte)26, bgAlpha);
            Color border = hpDanger
                ? Color.Lerp(new Color(220, 72, 72, 240), new Color(255, 160, 120, 255), pulse)
                : new Color(64, 214, 178, 220);

            FillRect(sb, px, panelBounds, bg);
            DrawBorder(sb, px, panelBounds, border, hpDanger ? 2f : 1f);
            FillRect(sb, px, new F5Rect(winX, winY, panelBounds.Width, HeaderH), new Color((byte)15, (byte)32, (byte)38, (byte)(translucent ? 205 : 250)));

            // Title & compact HP safety bar
            string title = collapsed ? "街机厅" : "挂机摸鱼街机厅";
            DrawText(sb, font, title, winX + 10f, winY + 6f, new Color(110, 244, 206), 0.74f);

            float hpBarX = collapsed ? winX + 66f : winX + 150f;
            float hpBarW = collapsed ? 92f : 126f;
            var hpRect = new F5Rect(hpBarX, winY + 9f, hpBarW, 12f);
            FillRect(sb, px, hpRect, new Color(36, 18, 22, 230));
            Color hpColor = hpRatio > 0.7f ? new Color(76, 222, 138) : (hpRatio > 0.35f ? new Color(245, 190, 68) : new Color(245, 76, 76));
            FillRect(sb, px, new F5Rect(hpRect.X + 1f, hpRect.Y + 1f, Math.Max(0f, (hpRect.Width - 2f) * hpRatio), hpRect.Height - 2f), hpColor);
            DrawBorder(sb, px, hpRect, hpDanger ? new Color(255, 110, 110) : new Color(56, 116, 110), 1f);
            if (hpDanger)
            {
                DrawText(sb, font, "⚠掉血", hpRect.Right + 6f, winY + 6f, new Color(255, 138, 126), 0.62f);
            }
            else if (!string.IsNullOrEmpty(afkAlertText))
            {
                DrawText(sb, font, "★", hpRect.Right + 6f, winY + 6f, new Color(255, 224, 118), 0.62f);
            }
            else if (!collapsed && p != null && p.active)
            {
                DrawText(sb, font, p.statLife + "/" + p.statLifeMax2, hpRect.Right + 6f, winY + 7f, new Color(165, 225, 210), 0.56f);
            }

            PollAfkEventAlert(p);

            // Header action buttons
            var closeRect = new F5Rect(panelBounds.Right - 28f, winY + 4f, 22f, 22f);
            var collapseRect = new F5Rect(closeRect.X - 26f, winY + 4f, 22f, 22f);
            DrawButton(sb, px, font, closeRect, "X", false, HitKind.Close, 0, danger: true);
            DrawButton(sb, px, font, collapseRect, collapsed ? "□" : "—", false, HitKind.ToggleCollapse, 0);
            if (!collapsed)
            {
                var alphaRect = new F5Rect(collapseRect.X - 46f, winY + 4f, 42f, 22f);
                DrawButton(sb, px, font, alphaRect, translucent ? "72%" : "95%", translucent, HitKind.ToggleAlpha, 0);
            }

            if (collapsed) return;

            FillRect(sb, px, new F5Rect(winX, winY + HeaderH, PanelW, 1f), border * 0.6f);

            // Tabs
            float ty = winY + HeaderH + 8f;
            float tabW = (PanelW - 32f) / 4f;
            DrawButton(sb, px, font, new F5Rect(winX + 10f, ty, tabW, 26f), "天顶剑 2048", activeTab == ArcadeTab.Zenith2048, HitKind.Tab2048, 0);
            DrawButton(sb, px, font, new F5Rect(winX + 14f + tabW, ty, tabW, 26f), "矿洞扫雷", activeTab == ArcadeTab.MineSweeper, HitKind.TabMine, 0);
            DrawButton(sb, px, font, new F5Rect(winX + 18f + tabW * 2f, ty, tabW, 26f), "史莱姆蛇", activeTab == ArcadeTab.Snake, HitKind.TabSnake, 0);
            DrawButton(sb, px, font, new F5Rect(winX + 22f + tabW * 3f, ty, tabW, 26f), "图鉴与战绩", activeTab == ArcadeTab.Records, HitKind.TabRecords, 0);

            float bodyY = ty + 34f;
            string topNotice = (bannerTimer > 0f && !string.IsNullOrEmpty(bannerText)) ? bannerText : afkAlertText;
            if (!string.IsNullOrEmpty(topNotice))
            {
                var bRect = new F5Rect(winX + 10f, bodyY, PanelW - 20f, 24f);
                FillRect(sb, px, bRect, new Color(72, 58, 16, 235));
                DrawBorder(sb, px, bRect, new Color(255, 214, 102, 240), 1f);
                Vector2 bSz = font.MeasureString(topNotice) * 0.6f;
                DrawText(sb, font, topNotice, bRect.X + (bRect.Width - bSz.X) * 0.5f, bRect.Y + 4f, new Color(255, 238, 170), 0.6f);
                bodyY += 28f;
            }

            if (activeTab == ArcadeTab.Zenith2048) Draw2048Tab(sb, px, font, bodyY);
            else if (activeTab == ArcadeTab.MineSweeper) DrawMineTab(sb, px, font, bodyY);
            else if (activeTab == ArcadeTab.Snake) DrawSnakeTab(sb, px, font, bodyY);
            else DrawRecordsTab(sb, px, font, bodyY);
        }

        private void PollAfkEventAlert(Player player)
        {
            uint now = Main.GameUpdateCount;
            if (now - lastAfkPollTick < 30u) return;
            lastAfkPollTick = now;

            var parts = new List<string>(3);
            if (Main.bloodMoon) parts.Add("⚠ 血月");
            if (Main.eclipse) parts.Add("⚠ 日食");
            if (Main.pumpkinMoon) parts.Add("⚠ 南瓜月");
            else if (Main.snowMoon) parts.Add("⚠ 霜月");
            else if (Main.invasionType > 0) parts.Add("⚠ 入侵事件");

            if (Main.npc != null)
            {
                bool foundMerchant = false;
                string rareName = null;
                for (int i = 0; i < Main.maxNPCs; i++)
                {
                    NPC n = Main.npc[i];
                    if (n == null || !n.active) continue;
                    if (!foundMerchant && n.type == 368)
                    {
                        foundMerchant = true;
                        parts.Add("★ 旅商在场");
                    }
                    else if (rareName == null && !n.friendly && n.rarity >= 2 && player != null && player.active)
                    {
                        float distTiles = Vector2.Distance(n.Center, player.Center) / 16f;
                        if (distTiles <= 120f)
                        {
                            rareName = n.GivenOrTypeName + "(" + (int)distTiles + "格)";
                        }
                    }
                }
                if (!string.IsNullOrEmpty(rareName)) parts.Add("★ 稀有怪: " + rareName);
            }

            afkAlertText = parts.Count > 0 ? string.Join(" · ", parts.ToArray()) : string.Empty;
        }

        private void DrawSnakeTab(SpriteBatch sb, Texture2D px, DynamicSpriteFont font, float y)
        {
            DrawStatChip(sb, px, font, new F5Rect(winX + 10f, y, 108f, 34f), "分数", gameSnake.Score.ToString());
            DrawStatChip(sb, px, font, new F5Rect(winX + 124f, y, 108f, 34f), "历史最高", scores.BestSnakeScore.ToString());
            DrawStatChip(sb, px, font, new F5Rect(winX + 238f, y, 108f, 34f), "长度", gameSnake.Body.Count.ToString());

            DrawButton(sb, px, font, new F5Rect(winX + 382f, y + 4f, 80f, 26f), gameSnake.Paused ? "继续" : "暂停", gameSnake.Paused, HitKind.SnakePause, 0);
            DrawButton(sb, px, font, new F5Rect(winX + 468f, y + 4f, 82f, 26f), "重开", false, HitKind.SnakeReset, 0);

            y += 42f;
            float availW = PanelW - 28f;
            float availH = winY + PanelH - y - 46f;
            float cell = (float)Math.Floor(Math.Min(availW / SlimeSnakeGame.Cols, availH / SlimeSnakeGame.Rows));
            if (cell < 16f) cell = 16f;
            float bw = cell * SlimeSnakeGame.Cols;
            float bh = cell * SlimeSnakeGame.Rows;
            float bx = winX + (PanelW - bw) * 0.5f;

            var boardRect = new F5Rect(bx, y, bw, bh);
            FillRect(sb, px, boardRect, new Color(12, 22, 28, 238));
            DrawBorder(sb, px, boardRect, new Color(46, 108, 106, 220), 1f);

            // Subtle checkerboard grid
            for (int ry = 0; ry < SlimeSnakeGame.Rows; ry++)
            {
                for (int rx = 0; rx < SlimeSnakeGame.Cols; rx++)
                {
                    if (((rx + ry) & 1) == 0)
                    {
                        FillRect(sb, px, new F5Rect(bx + rx * cell, y + ry * cell, cell, cell), new Color(18, 32, 38, 160));
                    }
                }
            }

            // Food icon
            int fx = gameSnake.FoodCell % SlimeSnakeGame.Cols;
            int fy = gameSnake.FoodCell / SlimeSnakeGame.Cols;
            DrawItemIcon(sb, gameSnake.FoodIsGolden ? ItemGoldCoinIcon : ItemGelIcon, new F5Rect(bx + fx * cell + 2f, y + fy * cell + 2f, cell - 4f, cell - 4f));

            // Snake body
            IList<int> body = gameSnake.Body;
            for (int i = body.Count - 1; i >= 0; i--)
            {
                int sx = body[i] % SlimeSnakeGame.Cols;
                int sy = body[i] / SlimeSnakeGame.Cols;
                var seg = new F5Rect(bx + sx * cell + 2f, y + sy * cell + 2f, cell - 4f, cell - 4f);
                float t = body.Count > 1 ? (float)i / (body.Count - 1) : 0f;
                Color segColor = i == 0 ? new Color(108, 248, 210) : Color.Lerp(new Color(44, 186, 172), new Color(48, 118, 188), t);
                FillRect(sb, px, seg, segColor);
                DrawBorder(sb, px, seg, new Color(210, 255, 245, 160), 1f);
            }

            if (gameSnake.GameOver)
            {
                FillRect(sb, px, boardRect, new Color(10, 14, 18, 200));
                string overText = "史莱姆撞墙啦 · 得分 " + gameSnake.Score;
                Vector2 oSz = font.MeasureString(overText) * 0.8f;
                DrawText(sb, font, overText, boardRect.X + (bw - oSz.X) * 0.5f, boardRect.Y + bh * 0.38f, new Color(255, 198, 130), 0.8f);
                DrawButton(sb, px, font, new F5Rect(boardRect.X + bw * 0.5f - 54f, boardRect.Y + bh * 0.54f, 108f, 30f), "再来一局", true, HitKind.SnakeReset, 0);
            }

            float footY = y + bh + 8f;
            DrawText(sb, font, "方向键 ↑↓←→ 控制移动 · 金币双倍得分", winX + 14f, footY + 6f, new Color(138, 182, 182), 0.58f);
            float dbx = winX + PanelW - 146f;
            DrawButton(sb, px, font, new F5Rect(dbx, footY, 30f, 26f), "←", false, HitKind.SnakeDir, 2);
            DrawButton(sb, px, font, new F5Rect(dbx + 34f, footY, 30f, 26f), "↑", false, HitKind.SnakeDir, 0);
            DrawButton(sb, px, font, new F5Rect(dbx + 68f, footY, 30f, 26f), "↓", false, HitKind.SnakeDir, 1);
            DrawButton(sb, px, font, new F5Rect(dbx + 102f, footY, 30f, 26f), "→", false, HitKind.SnakeDir, 3);
        }

        private void Draw2048Tab(SpriteBatch sb, Texture2D px, DynamicSpriteFont font, float y)
        {
            // Top score bar
            DrawStatChip(sb, px, font, new F5Rect(winX + 10f, y, 106f, 34f), "分数", game2048.Score.ToString());
            DrawStatChip(sb, px, font, new F5Rect(winX + 122f, y, 106f, 34f), "最高分", scores.Best2048Score.ToString());
            ZenithTierInfo bestInfo = Zenith2048Catalog.GetByTier(Math.Max(1, game2048.BestTierInRun));
            DrawStatChip(sb, px, font, new F5Rect(winX + 234f, y, 146f, 34f), "当前最高阶", bestInfo.Name + " (" + bestInfo.Value + ")");

            DrawButton(sb, px, font, new F5Rect(winX + 390f, y + 4f, 76f, 26f), "撤销", game2048.CanUndo, HitKind.Z2048Undo, 0);
            DrawButton(sb, px, font, new F5Rect(winX + 472f, y + 4f, 78f, 26f), "重开", false, HitKind.Z2048Reset, 0);

            y += 42f;
            float boardSize = Math.Min(384f, winY + PanelH - y - 46f);
            float boardX = winX + (PanelW - boardSize) * 0.5f;
            z2048BoardRect = new F5Rect(boardX, y, boardSize, boardSize);
            FillRect(sb, px, z2048BoardRect, new Color(16, 26, 32, 235));
            DrawBorder(sb, px, z2048BoardRect, new Color(46, 104, 102, 220), 1f);

            float gap = 6f;
            float cell = (boardSize - gap * 5f) / 4f;
            for (int cy = 0; cy < 4; cy++)
            {
                for (int cx = 0; cx < 4; cx++)
                {
                    int tier = game2048.Board[cx, cy];
                    float pop = game2048.PopTimer[cx, cy];
                    float expand = pop * 4f;
                    var cr = new F5Rect(
                        boardX + gap + cx * (cell + gap) - expand * 0.5f,
                        y + gap + cy * (cell + gap) - expand * 0.5f,
                        cell + expand,
                        cell + expand);

                    if (tier <= 0)
                    {
                        FillRect(sb, px, cr, new Color(24, 38, 46, 200));
                        continue;
                    }

                    ZenithTierInfo info = Zenith2048Catalog.GetByTier(tier);
                    Color tileBg = GetTierColor(tier);
                    Color tileBorder = tier >= 11 ? new Color(255, 224, 110, 255) : Color.Lerp(tileBg, Color.White, 0.35f);
                    FillRect(sb, px, cr, tileBg);
                    DrawBorder(sb, px, cr, tileBorder, tier >= 8 ? 2f : 1f);

                    DrawItemIcon(sb, info.ItemId, new F5Rect(cr.X + 8f, cr.Y + 6f, cr.Width - 16f, cr.Height - 28f));

                    string valText = info.Value.ToString();
                    Vector2 vSz = font.MeasureString(valText) * 0.62f;
                    DrawText(sb, font, valText, cr.X + (cr.Width - vSz.X) * 0.5f, cr.Bottom - 20f, Color.White, 0.62f);
                }
            }

            if (game2048.GameOver)
            {
                FillRect(sb, px, z2048BoardRect, new Color(10, 14, 18, 205));
                string overText = "棋盘已满 · 游戏结束";
                Vector2 oSz = font.MeasureString(overText) * 0.85f;
                DrawText(sb, font, overText, z2048BoardRect.X + (boardSize - oSz.X) * 0.5f, z2048BoardRect.Y + boardSize * 0.4f, new Color(255, 198, 130), 0.85f);
                DrawButton(sb, px, font, new F5Rect(z2048BoardRect.X + boardSize * 0.5f - 54f, z2048BoardRect.Y + boardSize * 0.54f, 108f, 30f), "再来一局", true, HitKind.Z2048Reset, 0);
            }

            // Bottom directional buttons & hint
            float fy = y + boardSize + 8f;
            DrawText(sb, font, "操作：方向键 ↑↓←→ 或在棋盘内左键滑动", winX + 14f, fy + 6f, new Color(138, 182, 182), 0.58f);
            float bx = winX + PanelW - 146f;
            DrawButton(sb, px, font, new F5Rect(bx, fy, 30f, 26f), "←", false, HitKind.Z2048Move, 2);
            DrawButton(sb, px, font, new F5Rect(bx + 34f, fy, 30f, 26f), "↑", false, HitKind.Z2048Move, 0);
            DrawButton(sb, px, font, new F5Rect(bx + 68f, fy, 30f, 26f), "↓", false, HitKind.Z2048Move, 1);
            DrawButton(sb, px, font, new F5Rect(bx + 102f, fy, 30f, 26f), "→", false, HitKind.Z2048Move, 3);
        }

        private void DrawMineTab(SpriteBatch sb, Texture2D px, DynamicSpriteFont font, float y)
        {
            // Difficulty & controls row
            DrawButton(sb, px, font, new F5Rect(winX + 10f, y, 88f, 24f), "表层 9×9", gameMine.Difficulty == MineDifficulty.Easy, HitKind.MineDiff, 0);
            DrawButton(sb, px, font, new F5Rect(winX + 102f, y, 96f, 24f), "深窟 14×12", gameMine.Difficulty == MineDifficulty.Medium, HitKind.MineDiff, 1);
            DrawButton(sb, px, font, new F5Rect(winX + 202f, y, 96f, 24f), "地狱 18×14", gameMine.Difficulty == MineDifficulty.Hard, HitKind.MineDiff, 2);
            DrawButton(sb, px, font, new F5Rect(winX + PanelW - 76f, y, 66f, 24f), "重开", false, HitKind.MineReset, 0);

            y += 30f;
            int minesLeft = Math.Max(0, gameMine.MineCount - gameMine.FlagCount);
            int sec = (int)gameMine.ElapsedSeconds;
            int best = scores.GetMineBest(gameMine.Difficulty);
            string bestStr = best > 0 ? best + "s" : "--";
            string status = gameMine.Finished ? (gameMine.Victory ? "★ 通关!" : "✕ 踩雷") : "进行中";
            string info = "炸药 " + minesLeft + "  |  用时 " + sec + "s  |  最佳 " + bestStr + "  |  " + status;
            DrawText(sb, font, info, winX + 14f, y, gameMine.Finished && gameMine.Victory ? new Color(130, 255, 190) : new Color(180, 224, 218), 0.64f);

            y += 22f;
            float availW = PanelW - 24f;
            float availH = winY + PanelH - y - 34f;
            mineCellSize = (float)Math.Floor(Math.Min(availW / gameMine.Cols, availH / gameMine.Rows));
            if (mineCellSize > 38f) mineCellSize = 38f;
            if (mineCellSize < 16f) mineCellSize = 16f;

            float bw = mineCellSize * gameMine.Cols;
            float bh = mineCellSize * gameMine.Rows;
            float bx = winX + (PanelW - bw) * 0.5f;
            mineBoardRect = new F5Rect(bx, y, bw, bh);

            FillRect(sb, px, new F5Rect(bx - 2f, y - 2f, bw + 4f, bh + 4f), new Color(10, 18, 22, 235));
            DrawBorder(sb, px, new F5Rect(bx - 2f, y - 2f, bw + 4f, bh + 4f), new Color(46, 104, 102, 220), 1f);

            for (int cy = 0; cy < gameMine.Rows; cy++)
            {
                for (int cx = 0; cx < gameMine.Cols; cx++)
                {
                    var cr = new F5Rect(bx + cx * mineCellSize + 1f, y + cy * mineCellSize + 1f, mineCellSize - 2f, mineCellSize - 2f);
                    bool rev = gameMine.Revealed[cx, cy];
                    bool flg = gameMine.Flagged[cx, cy];
                    bool mine = gameMine.HasMine[cx, cy];

                    if (!rev)
                    {
                        bool hov = cr.Contains(lastMouseUiX, lastMouseUiY) && !gameMine.Finished;
                        FillRect(sb, px, cr, hov ? new Color(42, 72, 82, 240) : new Color(28, 52, 60, 235));
                        DrawBorder(sb, px, cr, new Color(64, 118, 122, 160), 1f);
                        if (flg)
                        {
                            DrawItemIcon(sb, gameMine.Victory && mine ? ItemChlorophyteIcon : ItemFlagIcon, new F5Rect(cr.X + 2f, cr.Y + 2f, cr.Width - 4f, cr.Height - 4f));
                        }
                    }
                    else
                    {
                        bool exploded = cx == gameMine.ExplodedX && cy == gameMine.ExplodedY;
                        FillRect(sb, px, cr, exploded ? new Color(172, 42, 42, 245) : new Color(15, 24, 30, 230));
                        if (mine)
                        {
                            DrawItemIcon(sb, ItemDynamiteIcon, new F5Rect(cr.X + 1f, cr.Y + 1f, cr.Width - 2f, cr.Height - 2f));
                        }
                        else
                        {
                            byte adj = gameMine.Adjacent[cx, cy];
                            if (adj > 0)
                            {
                                string num = adj.ToString();
                                float sc = mineCellSize >= 28f ? 0.72f : 0.6f;
                                Vector2 nSz = font.MeasureString(num) * sc;
                                DrawText(sb, font, num, cr.X + (cr.Width - nSz.X) * 0.5f, cr.Y + (cr.Height - nSz.Y) * 0.5f + 1f, GetMineNumberColor(adj), sc);
                            }
                        }
                    }
                }
            }

            DrawText(sb, font, "左键翻开 / 点数字自动快挖 · 右键插红旗 · 首击绝对安全", winX + 14f, winY + PanelH - 22f, new Color(138, 182, 182), 0.58f);
        }

        private void DrawRecordsTab(SpriteBatch sb, Texture2D px, DynamicSpriteFont font, float y)
        {
            DrawText(sb, font, "《天顶剑 2048》全 11 阶进化图鉴", winX + 14f, y, new Color(150, 224, 210), 0.7f);
            y += 24f;

            float colW = (PanelW - 36f) / 3f;
            for (int i = 0; i < Zenith2048Catalog.Tiers.Length; i++)
            {
                ZenithTierInfo info = Zenith2048Catalog.Tiers[i];
                bool unlocked = scores.Best2048Tier >= info.Tier;
                int col = i % 3;
                int row = i / 3;
                var card = new F5Rect(winX + 12f + col * (colW + 6f), y + row * 56f, colW, 50f);
                FillRect(sb, px, card, unlocked ? new Color(20, 44, 48, 225) : new Color(14, 22, 26, 200));
                DrawBorder(sb, px, card, unlocked ? new Color(74, 210, 178, 190) : new Color(40, 62, 68, 150), 1f);

                DrawItemIcon(sb, info.ItemId, new F5Rect(card.X + 6f, card.Y + 7f, 36f, 36f), unlocked ? Color.White : new Color(60, 70, 75, 160));
                DrawText(sb, font, info.Name, card.X + 46f, card.Y + 8f, unlocked ? Color.White : new Color(120, 140, 148), 0.64f);
                DrawText(sb, font, unlocked ? ("阶 " + info.Value + " · 已解锁") : ("阶 " + info.Value + " · 未合成"), card.X + 46f, card.Y + 28f, unlocked ? new Color(120, 232, 195) : new Color(96, 114, 120), 0.56f);
            }

            y += 240f;
            FillRect(sb, px, new F5Rect(winX + 12f, y, PanelW - 24f, 1f), new Color(38, 78, 82, 180));
            y += 14f;
            DrawText(sb, font, "历史战绩纪录（保存在 JueMingRData/config/arcade-scores.json）", winX + 14f, y, new Color(150, 224, 210), 0.66f);
            y += 26f;

            string line1 = "2048 历史最高分：" + scores.Best2048Score + "    |    合出天顶剑：" + scores.ZenithCraftCount + " 次    |    贪吃蛇最高：" + scores.BestSnakeScore;
            string line2 = "扫雷累计通关：" + scores.MineWinCount + " 局";
            string line3 = "最快纪录 · 表层：" + FormatSec(scores.MineBestEasySec) + "  |  深窟：" + FormatSec(scores.MineBestMediumSec) + "  |  地狱：" + FormatSec(scores.MineBestHardSec);
            DrawText(sb, font, line1, winX + 18f, y, Color.White, 0.66f);
            DrawText(sb, font, line2, winX + 18f, y + 26f, new Color(210, 238, 228), 0.66f);
            DrawText(sb, font, line3, winX + 18f, y + 52f, new Color(165, 226, 206), 0.66f);
        }

        private static string FormatSec(int sec)
        {
            return sec > 0 ? sec + " 秒" : "未通关";
        }

        private static void DrawStatChip(SpriteBatch sb, Texture2D px, DynamicSpriteFont font, F5Rect r, string label, string value)
        {
            FillRect(sb, px, r, new Color(16, 30, 36, 225));
            DrawBorder(sb, px, r, new Color(46, 94, 96, 190), 1f);
            DrawText(sb, font, label, r.X + 6f, r.Y + 3f, new Color(138, 190, 185), 0.54f);
            DrawText(sb, font, value, r.X + 6f, r.Y + 15f, Color.White, 0.66f);
        }

        private static void DrawItemIcon(SpriteBatch sb, int itemId, F5Rect area)
        {
            DrawItemIcon(sb, itemId, area, Color.White);
        }

        private static void DrawItemIcon(SpriteBatch sb, int itemId, F5Rect area, Color tint)
        {
            try
            {
                if (itemId <= 0 || TextureAssets.Item == null || itemId >= TextureAssets.Item.Length) return;
                Main.instance.LoadItem(itemId);
                var asset = TextureAssets.Item[itemId];
                if (asset == null || !asset.IsLoaded || asset.Value == null) return;
                Texture2D tex = asset.Value;
                if (tex.Width <= 0 || tex.Height <= 0) return;

                float scale = Math.Min(area.Width / tex.Width, area.Height / tex.Height);
                int w = Math.Max(1, (int)(tex.Width * scale));
                int h = Math.Max(1, (int)(tex.Height * scale));
                int x = (int)(area.X + (area.Width - w) * 0.5f);
                int y = (int)(area.Y + (area.Height - h) * 0.5f);
                sb.Draw(tex, new Rectangle(x, y, w, h), tint);
            }
            catch
            {
            }
        }

        private static Color GetTierColor(int tier)
        {
            switch (tier)
            {
                case 1: return new Color(84, 58, 46, 235);
                case 2: return new Color(118, 64, 108, 235);
                case 3: return new Color(128, 92, 34, 235);
                case 4: return new Color(42, 86, 138, 235);
                case 5: return new Color(48, 108, 66, 235);
                case 6: return new Color(142, 76, 30, 235);
                case 7: return new Color(36, 118, 132, 235);
                case 8: return new Color(32, 132, 78, 235);
                case 9: return new Color(144, 52, 112, 235);
                case 10: return new Color(112, 58, 148, 235);
                default: return new Color(148, 108, 24, 245);
            }
        }

        private static Color GetMineNumberColor(byte n)
        {
            switch (n)
            {
                case 1: return new Color(102, 198, 255);
                case 2: return new Color(106, 232, 138);
                case 3: return new Color(255, 118, 118);
                case 4: return new Color(172, 132, 255);
                case 5: return new Color(255, 174, 88);
                case 6: return new Color(96, 242, 224);
                case 7: return new Color(240, 240, 240);
                default: return new Color(190, 198, 208);
            }
        }

        private void DrawButton(SpriteBatch sb, Texture2D px, DynamicSpriteFont font, F5Rect rect, string text, bool active, HitKind kind, int arg, bool danger = false)
        {
            bool hover = rect.Contains(lastMouseUiX, lastMouseUiY);
            Color fill;
            Color border;
            Color fg;
            if (danger)
            {
                fill = hover ? new Color(124, 42, 48, 240) : new Color(64, 24, 28, 220);
                border = hover ? new Color(255, 128, 134, 235) : new Color(180, 74, 82, 190);
                fg = new Color(255, 220, 220);
            }
            else if (active)
            {
                fill = hover ? new Color(34, 118, 98, 245) : new Color(22, 92, 78, 238);
                border = new Color(102, 248, 210, 240);
                fg = Color.White;
            }
            else
            {
                fill = hover ? new Color(26, 52, 60, 235) : new Color(16, 32, 38, 220);
                border = hover ? new Color(84, 212, 184, 210) : new Color(46, 92, 96, 185);
                fg = new Color(208, 232, 228);
            }

            FillRect(sb, px, rect, fill);
            DrawBorder(sb, px, rect, border, 1f);
            Vector2 sz = font.MeasureString(text) * 0.62f;
            DrawText(sb, font, text, rect.X + (rect.Width - sz.X) * 0.5f, rect.Y + (rect.Height - sz.Y) * 0.5f + 1f, fg, 0.62f);

            hits.Add(new HitTarget { Rect = rect, Kind = kind, Arg = arg });
        }

        private static void FillRect(SpriteBatch sb, Texture2D px, F5Rect r, Color color)
        {
            sb.Draw(px, new Rectangle((int)r.X, (int)r.Y, (int)Math.Max(1f, r.Width), (int)Math.Max(1f, r.Height)), color);
        }

        private static void DrawBorder(SpriteBatch sb, Texture2D px, F5Rect r, Color color, float t)
        {
            FillRect(sb, px, new F5Rect(r.X, r.Y, r.Width, t), color);
            FillRect(sb, px, new F5Rect(r.X, r.Bottom - t, r.Width, t), color);
            FillRect(sb, px, new F5Rect(r.X, r.Y, t, r.Height), color);
            FillRect(sb, px, new F5Rect(r.Right - t, r.Y, t, r.Height), color);
        }

        private static void DrawText(SpriteBatch sb, DynamicSpriteFont font, string text, float x, float y, Color color, float scale)
        {
            if (string.IsNullOrEmpty(text)) return;
            sb.DrawString(font, text, new Vector2((int)x, (int)y), color, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
        }
    }
}
