using System;
using System.Collections.Generic;
using System.Globalization;
using JueMingR.Features.WeaponStats;
using JueMingR.Platform.Settings;
using JueMingR.TerrariaHost.F5;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using ReLogic.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.GameInput;
using Terraria.ID;

namespace JueMingR.TerrariaHost.WeaponStats
{
    // Multiplayer Party Status Tactical Sidebar:
    //   - Live teammate HP/Mana bars, team color lamp, Boss aggro badge, Potion Sickness tag,
    //     direction & tile distance, and critical Boss-fight respawn countdown bar.
    //   - One-click vanilla-legal Wormhole Potion teleportation (same team + alive + HasUnityPotion).
    //   - Zero overhead in singleplayer unless SinglePlayer Preview mode is toggled on from F5.
    //   - Supports middle-click / Alt+left-click drag, corner/wheel scale (70%-150%), and Alt+right-click reset.
    internal sealed class PartyStatusHud
    {
        private const float BasePanelW = 248f;
        private const float HeaderH = 24f;
        private const float CardH = 42f;
        private const float CardGap = 4f;
        private const float PadX = 7f;
        private const float PadY = 6f;
        private const float ScreenMargin = 8f;
        private const int MaxVisibleCards = 8;

        private readonly HostWeaponStats host;
        private readonly PartyStatusViewModel model = new PartyStatusViewModel();
        private readonly HashSet<int> bossAggroTargets = new HashSet<int>();
        private readonly bool[] wasDead = new bool[256];
        private readonly uint[] deathStartTick = new uint[256];
        private readonly int[] deathEstimatedTicks = new int[256];

        private struct TeleportHit
        {
            internal F5Rect Rect;
            internal int PlayerIndex;
            internal bool IsPreview;
        }

        private readonly List<TeleportHit> teleportHits = new List<TeleportHit>(8);

        private F5Rect panelBounds;
        private F5Rect teamFilterRect;
        private F5Rect bossOnlyRect;
        private F5Rect collapseBtnRect;
        private F5Rect resizeCornerRect;

        private bool collapsed;
        private bool previewInSinglePlayer;
        private bool prevLeftDown;
        private bool prevRightDown;
        private bool leftTail;
        private bool dragging;
        private bool resizing;
        private Vector2 dragOffset;
        private float lastMouseUiX;
        private float lastMouseUiY;
        private uint lastSampleTick;
        private uint lastWormholeTick;
        private string toastText;
        private uint toastUntilTick;

        internal bool PreviewInSinglePlayer
        {
            get { return previewInSinglePlayer; }
        }

        internal bool Visible { get { return panelBounds.Width > 0f; } }
        internal bool OwnsPointer { get; private set; }
        internal bool ConsumeLeft { get; private set; }
        internal bool ConsumeRight { get; private set; }
        internal bool ConsumeWheel { get; private set; }

        internal PartyStatusHud(HostWeaponStats host)
        {
            this.host = host;
        }

        internal void ToggleSinglePlayerPreview()
        {
            previewInSinglePlayer = !previewInSinglePlayer;
            if (previewInSinglePlayer && host != null && !host.PartyStatusEnabled)
            {
                host.SetPartyStatusEnabled(true);
            }
            if (!previewInSinglePlayer && Main.netMode == 0)
            {
                ClearVisualBounds();
            }
            ShowToast(previewInSinglePlayer ? "已开启小队状态栏单人预览（中键/Alt+左键拖动）" : "已关闭单人预览", 150u);
        }

        internal void Clear()
        {
            model.Members.Clear();
            model.TotalCount = 0;
            model.AliveCount = 0;
            model.AnyBossActive = false;
            model.IsMultiplayer = false;
            model.IsPreviewMode = false;
            bossAggroTargets.Clear();
            Array.Clear(wasDead, 0, wasDead.Length);
            Array.Clear(deathStartTick, 0, deathStartTick.Length);
            Array.Clear(deathEstimatedTicks, 0, deathEstimatedTicks.Length);
            previewInSinglePlayer = false;
            toastText = null;
            toastUntilTick = 0;
            ClearVisualBounds();
        }

        private void ClearVisualBounds()
        {
            panelBounds = default(F5Rect);
            teamFilterRect = default(F5Rect);
            bossOnlyRect = default(F5Rect);
            collapseBtnRect = default(F5Rect);
            resizeCornerRect = default(F5Rect);
            teleportHits.Clear();
            dragging = false;
            resizing = false;
            leftTail = false;
            prevLeftDown = false;
            prevRightDown = false;
            OwnsPointer = false;
            ConsumeLeft = false;
            ConsumeRight = false;
            ConsumeWheel = false;
        }

        internal void SampleTick(Player local)
        {
            if (host == null || !host.PartyStatusEnabled || local == null || !local.active)
            {
                if (Visible) ClearVisualBounds();
                return;
            }

            bool isMp = Main.netMode != 0;
            if (!isMp && !previewInSinglePlayer)
            {
                if (Visible) ClearVisualBounds();
                return;
            }

            uint now = Main.GameUpdateCount;
            if (now - lastSampleTick < 4u && model.Members.Count > 0)
            {
                return;
            }
            lastSampleTick = now;

            model.Members.Clear();
            model.IsMultiplayer = isMp;
            model.IsPreviewMode = !isMp && previewInSinglePlayer;
            model.LocalTeam = local.team;
            model.LocalHasWormholePotion = SafeHasUnityPotion(local);

            // Detect active bosses and which player indices currently hold Boss aggro
            bossAggroTargets.Clear();
            bool anyBoss = false;
            if (Main.npc != null)
            {
                int npcLen = Math.Min(Main.npc.Length, 200);
                for (int i = 0; i < npcLen; i++)
                {
                    NPC n = Main.npc[i];
                    if (n == null || !n.active) continue;
                    if (n.boss || n.type == NPCID.EaterofWorldsHead)
                    {
                        anyBoss = true;
                        if (n.target >= 0 && n.target < 255)
                        {
                            bossAggroTargets.Add(n.target);
                        }
                    }
                }
            }
            model.AnyBossActive = anyBoss;

            if (!isMp)
            {
                BuildSinglePlayerPreview(local, now);
                return;
            }

            bool teamOnly = host.PartyStatusTeamOnly && local.team > 0;
            int aliveCount = 0;
            int totalCount = 0;

            if (Main.player != null)
            {
                int limit = Math.Min(Main.player.Length, 255);
                for (int i = 0; i < limit; i++)
                {
                    if (i == Main.myPlayer) continue;
                    Player other = Main.player[i];
                    if (other == null || !other.active || string.IsNullOrWhiteSpace(other.name))
                    {
                        wasDead[i] = false;
                        deathStartTick[i] = 0;
                        continue;
                    }

                    if (teamOnly && other.team != local.team)
                    {
                        continue;
                    }

                    totalCount++;
                    if (!other.dead) aliveCount++;

                    float respawnRem = 0f;
                    float respawnTot = 0f;
                    bool respawnEst = false;
                    if (other.dead)
                    {
                        if (!wasDead[i])
                        {
                            wasDead[i] = true;
                            deathStartTick[i] = now;
                            deathEstimatedTicks[i] = PartyStatusPlanner.EstimateRespawnTicks(anyBoss, Main.expertMode, Main.getGoodWorld);
                        }
                        if (other.respawnTimer > 0)
                        {
                            respawnRem = other.respawnTimer / 60f;
                            respawnTot = Math.Max(respawnRem, deathEstimatedTicks[i] / 60f);
                            respawnEst = false;
                        }
                        else
                        {
                            int estTot = Math.Max(60, deathEstimatedTicks[i]);
                            int elapsed = (int)(now - deathStartTick[i]);
                            int remTicks = Math.Max(0, estTot - elapsed);
                            respawnRem = remTicks / 60f;
                            respawnTot = estTot / 60f;
                            respawnEst = true;
                        }
                    }
                    else
                    {
                        wasDead[i] = false;
                        deathStartTick[i] = 0;
                    }

                    float dx = other.Center.X - local.Center.X;
                    float dy = other.Center.Y - local.Center.Y;
                    float distTiles = (float)Math.Sqrt(dx * dx + dy * dy) / 16f;
                    bool offScreen = Math.Abs(dx) > Main.screenWidth * 0.52f || Math.Abs(dy) > Main.screenHeight * 0.52f;

                    bool canWormhole = model.LocalHasWormholePotion &&
                                       !local.dead && !local.CCed && !local.hostile &&
                                       !other.dead && !other.hostile &&
                                       local.team > 0 && local.team == other.team;

                    model.Members.Add(new PartyMemberSnapshot
                    {
                        PlayerIndex = i,
                        Name = other.name,
                        Team = other.team,
                        Life = Math.Max(0, other.statLife),
                        LifeMax = Math.Max(1, other.statLifeMax2),
                        Mana = Math.Max(0, other.statMana),
                        ManaMax = Math.Max(0, other.statManaMax2),
                        Dead = other.dead,
                        RespawnSecondsRemaining = respawnRem,
                        RespawnSecondsTotal = respawnTot,
                        IsRespawnEstimated = respawnEst,
                        HasBossAggro = !other.dead && bossAggroTargets.Contains(i),
                        HasPotionSickness = !other.dead && HasBuffType(other, BuffID.PotionSickness),
                        DistanceTiles = distTiles,
                        DirectionArrow = PartyStatusPlanner.FormatDirectionArrow(dx, dy),
                        IsOffScreen = offScreen,
                        CanWormhole = canWormhole,
                        IsPreviewSample = false
                    });
                }
            }

            PartyStatusPlanner.SortMembers(model.Members);
            model.AliveCount = aliveCount;
            model.TotalCount = totalCount;
        }

        private void BuildSinglePlayerPreview(Player local, uint now)
        {
            float cycleSec = 15f - ((now / 60f) % 15f);
            model.Members.Add(new PartyMemberSnapshot
            {
                PlayerIndex = Main.myPlayer,
                Name = string.IsNullOrWhiteSpace(local.name) ? "自己" : (local.name + " (本人)"),
                Team = local.team,
                Life = Math.Max(0, local.statLife),
                LifeMax = Math.Max(1, local.statLifeMax2),
                Mana = Math.Max(0, local.statMana),
                ManaMax = Math.Max(0, local.statManaMax2),
                Dead = local.dead,
                RespawnSecondsRemaining = local.dead ? Math.Max(0f, local.respawnTimer / 60f) : 0f,
                RespawnSecondsTotal = 15f,
                IsRespawnEstimated = false,
                HasBossAggro = bossAggroTargets.Contains(Main.myPlayer),
                HasPotionSickness = HasBuffType(local, BuffID.PotionSickness),
                DistanceTiles = 0f,
                DirectionArrow = "·",
                IsOffScreen = false,
                CanWormhole = false,
                IsPreviewSample = true
            });

            model.Members.Add(new PartyMemberSnapshot
            {
                PlayerIndex = 250,
                Name = "示例队友·战士",
                Team = 1,
                Life = 215,
                LifeMax = 500,
                Mana = 40,
                ManaMax = 200,
                Dead = false,
                HasBossAggro = true,
                HasPotionSickness = true,
                DistanceTiles = 138f,
                DirectionArrow = "↗",
                IsOffScreen = true,
                CanWormhole = true,
                IsPreviewSample = true
            });

            model.Members.Add(new PartyMemberSnapshot
            {
                PlayerIndex = 251,
                Name = "示例队友·法师",
                Team = 3,
                Life = 0,
                LifeMax = 400,
                Mana = 0,
                ManaMax = 200,
                Dead = true,
                RespawnSecondsRemaining = cycleSec,
                RespawnSecondsTotal = 15f,
                IsRespawnEstimated = true,
                HasBossAggro = false,
                HasPotionSickness = false,
                DistanceTiles = 420f,
                DirectionArrow = "←",
                IsOffScreen = true,
                CanWormhole = false,
                IsPreviewSample = true
            });

            model.AliveCount = local.dead ? 1 : 2;
            model.TotalCount = 3;
        }

        internal void UpdateInteraction(bool canInteract)
        {
            if (!canInteract || panelBounds.Width <= 0f)
            {
                if (dragging && host != null)
                {
                    host.SavePartyStatusPosition(new WindowPosition((int)Math.Round(panelBounds.X), (int)Math.Round(panelBounds.Y)));
                }
                if (resizing && host != null)
                {
                    host.SavePartyStatusScale(host.ActivePartyStatusScalePercent);
                }
                dragging = false;
                resizing = false;
                leftTail = false;
                prevLeftDown = false;
                prevRightDown = false;
                OwnsPointer = false;
                ConsumeLeft = false;
                ConsumeRight = false;
                ConsumeWheel = false;
                return;
            }

            Matrix matrix = Main.UIScaleMatrix;
            if (matrix.M11 <= 0f || matrix.M22 <= 0f) return;

            MouseState mouse = PlayerInput.MouseInfo;
            float mx = mouse.X / matrix.M11;
            float my = mouse.Y / matrix.M22;
            lastMouseUiX = mx;
            lastMouseUiY = my;

            Vector2 screen = ScreenSize();
            float uiW = screen.X / matrix.M11;
            float uiH = screen.Y / matrix.M22;

            bool leftDown = mouse.LeftButton == ButtonState.Pressed;
            bool leftPressed = leftDown && !prevLeftDown;
            prevLeftDown = leftDown;

            bool rightDown = mouse.RightButton == ButtonState.Pressed;
            bool rightPressed = rightDown && !prevRightDown;
            prevRightDown = rightDown;

            bool middleDown = mouse.MiddleButton == ButtonState.Pressed;
            KeyboardState rawKeys = Keyboard.GetState();
            bool altDown = Main.keyState.IsKeyDown(Keys.LeftAlt) || Main.keyState.IsKeyDown(Keys.RightAlt) ||
                           rawKeys.IsKeyDown(Keys.LeftAlt) || rawKeys.IsKeyDown(Keys.RightAlt);
            bool dragTrigger = middleDown || (altDown && leftDown);

            bool inside = panelBounds.Contains(mx, my);
            bool wheelConsumed = false;
            bool rightConsumed = false;

            if (resizing)
            {
                if (!leftDown)
                {
                    resizing = false;
                    if (host != null)
                    {
                        host.SavePartyStatusScale(host.ActivePartyStatusScalePercent);
                    }
                }
                else if (host != null)
                {
                    float availW = Math.Max(140f, uiW - panelBounds.X - ScreenMargin);
                    float maxW = Math.Min(BasePanelW * (WeaponStatsPreferences.MaxPartyStatusScalePercent / 100f), availW);
                    float minW = Math.Min(BasePanelW * (WeaponStatsPreferences.MinPartyStatusScalePercent / 100f), maxW);
                    float targetW = Math.Max(minW, Math.Min(maxW, mx - panelBounds.X));
                    int nextScale = WeaponStatsPreferences.ClampPartyStatusScalePercent((int)Math.Round(targetW / BasePanelW * 100f));
                    host.SetDraftPartyStatusScale(nextScale);
                }
            }
            else if (dragging)
            {
                if (!dragTrigger)
                {
                    dragging = false;
                    if (host != null)
                    {
                        host.SavePartyStatusPosition(new WindowPosition((int)Math.Round(panelBounds.X), (int)Math.Round(panelBounds.Y)));
                    }
                }
                else if (host != null)
                {
                    float nx = Math.Max(ScreenMargin, Math.Min(uiW - panelBounds.Width - ScreenMargin, mx - dragOffset.X));
                    float ny = Math.Max(ScreenMargin, Math.Min(uiH - panelBounds.Height - ScreenMargin, my - dragOffset.Y));
                    host.SetDraftPartyStatusPosition(new WindowPosition((int)Math.Round(nx), (int)Math.Round(ny)));
                }
            }
            else if (inside)
            {
                if (dragTrigger)
                {
                    dragging = true;
                    dragOffset = new Vector2(mx - panelBounds.X, my - panelBounds.Y);
                }
                else if (leftPressed)
                {
                    leftTail = true;
                    if (collapseBtnRect.Width > 0f && collapseBtnRect.Contains(mx, my))
                    {
                        collapsed = !collapsed;
                    }
                    else if (teamFilterRect.Width > 0f && teamFilterRect.Contains(mx, my) && host != null)
                    {
                        host.TogglePartyStatusTeamOnly();
                    }
                    else if (bossOnlyRect.Width > 0f && bossOnlyRect.Contains(mx, my) && host != null)
                    {
                        host.TogglePartyStatusBossOnly();
                    }
                    else if (resizeCornerRect.Width > 0f && resizeCornerRect.Contains(mx, my))
                    {
                        resizing = true;
                    }
                    else
                    {
                        for (int i = 0; i < teleportHits.Count; i++)
                        {
                            if (teleportHits[i].Rect.Contains(mx, my))
                            {
                                HandleWormholeClick(teleportHits[i]);
                                break;
                            }
                        }
                    }
                }
                else if (rightPressed && altDown && host != null)
                {
                    rightConsumed = true;
                    host.ResetPartyStatusPosition();
                    host.SavePartyStatusScale(WeaponStatsPreferences.DefaultPartyStatusScalePercent);
                    ShowToast("已复位小队状态栏位置与缩放", 120u);
                }

                int wheel = PlayerInput.ScrollWheelDeltaForUI;
                if (wheel != 0 && host != null)
                {
                    wheelConsumed = true;
                    int step = wheel > 0 ? 5 : -5;
                    int nextScale = WeaponStatsPreferences.ClampPartyStatusScalePercent(host.ActivePartyStatusScalePercent + step);
                    host.SavePartyStatusScale(nextScale);
                }
            }

            if (!leftDown) leftTail = false;
            ConsumeLeft = leftTail || (dragging && leftDown) || resizing || (inside && leftDown);
            ConsumeRight = rightConsumed || (inside && rightDown && altDown);
            ConsumeWheel = wheelConsumed || (inside && PlayerInput.ScrollWheelDeltaForUI != 0);
            OwnsPointer = inside || leftTail || dragging || resizing;
        }

        private void HandleWormholeClick(TeleportHit hit)
        {
            if (hit.IsPreview)
            {
                ShowToast("单人预览模式（联机同队且持有虫洞药水时点击即可传送）", 150u);
                return;
            }
            if (Main.netMode == 0) return;

            uint now = Main.GameUpdateCount;
            if (now - lastWormholeTick < 60u) return;

            Player local = Main.LocalPlayer;
            if (local == null || !local.active || local.dead || local.CCed || local.hostile)
            {
                ShowToast("当前状态无法使用虫洞药水", 120u);
                return;
            }
            if (Main.player == null || hit.PlayerIndex < 0 || hit.PlayerIndex >= Main.player.Length) return;
            Player target = Main.player[hit.PlayerIndex];
            if (target == null || !target.active || target.dead || target.hostile)
            {
                ShowToast("目标队友已离开或处于阵亡状态", 120u);
                return;
            }
            if (local.team <= 0 || local.team != target.team)
            {
                ShowToast("需与目标加入同一队伍才能虫洞传送", 120u);
                return;
            }
            if (!SafeHasUnityPotion(local))
            {
                ShowToast("背包/虚空袋中没有虫洞药水", 120u);
                return;
            }

            try
            {
                lastWormholeTick = now;
                local.TakeUnityPotion();
                local.UnityTeleport(target.position);
                ShowToast("已通过虫洞药水传送到 " + target.name, 120u);
            }
            catch
            {
                ShowToast("虫洞传送未能执行", 120u);
            }
        }

        internal void DrawUi(SpriteBatch batch)
        {
            if (batch == null || host == null || !host.PartyStatusEnabled ||
                Main.gameMenu || Main.dedServ || Main.hideUI || Main.mapFullscreen)
            {
                panelBounds = default(F5Rect);
                teleportHits.Clear();
                return;
            }

            bool isMp = Main.netMode != 0;
            if (!isMp && !previewInSinglePlayer)
            {
                panelBounds = default(F5Rect);
                teleportHits.Clear();
                return;
            }

            // In Boss-only mode (real MP), auto-hide cleanly when no Boss is active
            if (isMp && host.PartyStatusBossOnly && !model.AnyBossActive)
            {
                panelBounds = default(F5Rect);
                teleportHits.Clear();
                return;
            }

            // In real MP with 0 other teammates online, hide gracefully unless previewing
            if (isMp && model.Members.Count == 0 && !host.PartyStatusTeamOnly)
            {
                panelBounds = default(F5Rect);
                teleportHits.Clear();
                return;
            }

            Texture2D pixel = TextureAssets.MagicPixel != null ? TextureAssets.MagicPixel.Value : null;
            DynamicSpriteFont font = FontAssets.MouseText != null ? FontAssets.MouseText.Value : null;
            Matrix matrix = Main.UIScaleMatrix;
            if (pixel == null || font == null || matrix.M11 <= 0f || matrix.M22 <= 0f)
            {
                panelBounds = default(F5Rect);
                return;
            }

            Vector2 screen = ScreenSize();
            float uiW = screen.X / matrix.M11;
            float uiH = screen.Y / matrix.M22;
            int scalePct = host.ActivePartyStatusScalePercent;
            float scale = scalePct / 100f;

            int visibleCards = collapsed ? 0 : Math.Min(model.Members.Count, MaxVisibleCards);
            bool hasOverflow = !collapsed && model.Members.Count > MaxVisibleCards;
            bool showEmptyHint = !collapsed && model.Members.Count == 0;
            bool showToast = !string.IsNullOrEmpty(toastText) && Main.GameUpdateCount < toastUntilTick;

            float panelW = Math.Min(uiW - ScreenMargin * 2f, BasePanelW * scale);
            float padX = PadX * scale;
            float padY = PadY * scale;
            float headerH = HeaderH * scale;
            float cardH = CardH * scale;
            float cardGap = CardGap * scale;

            float bodyH = 0f;
            if (!collapsed)
            {
                if (showEmptyHint)
                {
                    bodyH = 22f * scale;
                }
                else
                {
                    bodyH = visibleCards * cardH + Math.Max(0, visibleCards - 1) * cardGap;
                    if (hasOverflow) bodyH += 16f * scale;
                }
            }
            float toastH = showToast ? 18f * scale : 0f;
            float panelH = padY * 2f + headerH + (bodyH > 0f ? (4f * scale + bodyH) : 0f) + (toastH > 0f ? (4f * scale + toastH) : 0f);

            WindowPosition saved = host.CurrentPartyStatusPosition;
            float px = saved != null ? saved.X : 18f;
            float py = saved != null ? saved.Y : Math.Min(uiH - panelH - 120f, 270f);
            px = Math.Max(ScreenMargin, Math.Min(uiW - panelW - ScreenMargin, px));
            py = Math.Max(ScreenMargin, Math.Min(uiH - panelH - ScreenMargin, py));
            panelBounds = new F5Rect(px, py, panelW, panelH);

            bool hovered = panelBounds.Contains(lastMouseUiX, lastMouseUiY) || dragging || resizing;
            Color outerBorder = (dragging || resizing) ? UiTheme.Gold : (model.AnyBossActive ? UiTheme.BtnOffBorder : (hovered ? UiTheme.TopAccent : UiTheme.WinBorder));
            UiTheme.DrawGlassPanel(batch, pixel, panelBounds, UiTheme.WinBg, outerBorder, topAccent: true, chamfered: true);

            teleportHits.Clear();

            // Header bar
            float curX = px + padX;
            float curY = py + padY;
            float btnH = 17f * scale;
            float btnY = curY + (headerH - btnH) * 0.5f;

            // Right-aligned header controls: [-/+], [常驻/Boss], [全员/同队]
            float collapseW = 18f * scale;
            collapseBtnRect = new F5Rect(px + panelW - padX - collapseW, btnY, collapseW, btnH);
            DrawMiniPill(batch, pixel, font, collapseBtnRect, collapsed ? "+" : "-", 0.52f * scale, false, collapseBtnRect.Contains(lastMouseUiX, lastMouseUiY));

            float bossW = 34f * scale;
            bossOnlyRect = new F5Rect(collapseBtnRect.X - bossW - 3f * scale, btnY, bossW, btnH);
            DrawMiniPill(batch, pixel, font, bossOnlyRect, host.PartyStatusBossOnly ? "Boss" : "常驻", 0.48f * scale, host.PartyStatusBossOnly, bossOnlyRect.Contains(lastMouseUiX, lastMouseUiY));

            float teamW = 34f * scale;
            teamFilterRect = new F5Rect(bossOnlyRect.X - teamW - 3f * scale, btnY, teamW, btnH);
            DrawMiniPill(batch, pixel, font, teamFilterRect, host.PartyStatusTeamOnly ? "同队" : "全员", 0.48f * scale, host.PartyStatusTeamOnly, teamFilterRect.Contains(lastMouseUiX, lastMouseUiY));

            // Title text (includes urgent respawn summary when collapsed!)
            string title;
            if (collapsed)
            {
                float soonestRespawn = FindSoonestRespawnSeconds();
                if (soonestRespawn >= 0f)
                {
                    title = "小队 " + model.AliveCount + "/" + model.TotalCount + " · ☠" + soonestRespawn.ToString("0.0", CultureInfo.InvariantCulture) + "s";
                }
                else
                {
                    title = (model.IsPreviewMode ? "小队[预览] " : "小队 ") + model.AliveCount + "/" + model.TotalCount;
                }
            }
            else
            {
                title = model.IsPreviewMode
                    ? ("小队预览 (" + model.AliveCount + "/" + model.TotalCount + ")")
                    : ("小队状态 (" + model.AliveCount + "/" + model.TotalCount + ")");
            }

            float maxTitleW = Math.Max(36f, teamFilterRect.X - curX - 4f * scale);
            float titleScale = 0.58f * scale;
            Color titleColor = model.AnyBossActive ? UiTheme.Gold : UiTheme.TitleText;
            Utils.DrawBorderStringFourWay(batch, font, TrimToWidth(font, title, titleScale, maxTitleW), curX, curY + 3f * scale, titleColor, Color.Black, Vector2.Zero, titleScale);

            curY += headerH + 4f * scale;

            if (!collapsed)
            {
                float innerW = panelW - padX * 2f;
                if (showEmptyHint)
                {
                    string emptyTxt = host.PartyStatusTeamOnly && model.LocalTeam > 0
                        ? "当前同队无其他在线队友"
                        : "当前无其他在线玩家";
                    Utils.DrawBorderStringFourWay(batch, font, emptyTxt, curX + 2f * scale, curY + 2f * scale, UiTheme.TextMuted, Color.Black, Vector2.Zero, 0.52f * scale);
                    curY += 22f * scale;
                }
                else
                {
                    float pulse = 0.65f + 0.35f * (float)Math.Sin(Main.GameUpdateCount * 0.16);
                    for (int i = 0; i < visibleCards; i++)
                    {
                        DrawMemberCard(batch, pixel, font, model.Members[i], new F5Rect(curX, curY, innerW, cardH), scale, pulse);
                        curY += cardH + (i + 1 < visibleCards ? cardGap : 0f);
                    }
                    if (hasOverflow)
                    {
                        int extra = model.Members.Count - MaxVisibleCards;
                        Utils.DrawBorderStringFourWay(
                            batch,
                            font,
                            "… 另有 " + extra.ToString(CultureInfo.InvariantCulture) + " 位在线玩家",
                            curX + 4f * scale,
                            curY + 3f * scale,
                            UiTheme.TextMuted,
                            Color.Black,
                            Vector2.Zero,
                            0.48f * scale);
                        curY += 16f * scale;
                    }
                }
            }

            if (showToast)
            {
                float ty = py + panelH - padY - toastH + 2f * scale;
                Utils.DrawBorderStringFourWay(batch, font, TrimToWidth(font, toastText, 0.48f * scale, panelW - padX * 2f), curX, ty, UiTheme.Gold, Color.Black, Vector2.Zero, 0.48f * scale);
            }

            // Bottom-right diagonal resize grip
            float gripSize = Math.Max(10f, 12f * scale);
            resizeCornerRect = new F5Rect(px + panelW - gripSize, py + panelH - gripSize, gripSize, gripSize);
            bool gripHot = resizing || resizeCornerRect.Contains(lastMouseUiX, lastMouseUiY);
            Color gripCol = gripHot ? UiTheme.Gold : (hovered ? UiTheme.TopAccent * 0.85f : UiTheme.TextMuted * 0.50f);
            float gx = px + panelW - 3f;
            float gy = py + panelH - 3f;
            DrawLine(batch, pixel, new Vector2(gx - 7f, gy), new Vector2(gx, gy - 7f), gripCol, 1.5f);
            DrawLine(batch, pixel, new Vector2(gx - 3.5f, gy), new Vector2(gx, gy - 3.5f), gripCol, 1.5f);

            // Subtle interactive hint pill when hovered / dragging / resizing
            if (hovered)
            {
                string hint = resizing
                    ? ("正在缩放: " + scalePct.ToString(CultureInfo.InvariantCulture) + "%")
                    : (dragging
                        ? ("正在移动: (" + ((int)Math.Round(px)).ToString(CultureInfo.InvariantCulture) + ", " + ((int)Math.Round(py)).ToString(CultureInfo.InvariantCulture) + ")")
                        : ("中键 / Alt+左键拖动 · 拖右下角/滚轮缩放(" + scalePct.ToString(CultureInfo.InvariantCulture) + "%) · Alt+右键复位"));
                float hScale = 0.48f;
                Vector2 hSz = font.MeasureString(hint) * hScale;
                float hw = hSz.X + 12f;
                float hh = 17f;
                float hx = Math.Max(ScreenMargin, Math.Min(uiW - hw - ScreenMargin, px));
                float hy = py + panelH + 4f;
                if (hy + hh > uiH - ScreenMargin) hy = py - hh - 4f;
                UiTheme.DrawGlassPanel(batch, pixel, new F5Rect(hx, hy, hw, hh), UiTheme.TooltipBg, UiTheme.TooltipBorder, false, true);
                Utils.DrawBorderStringFourWay(batch, font, hint, hx + 6f, hy + 2f, (dragging || resizing) ? UiTheme.Gold : UiTheme.TextMuted, Color.Black, Vector2.Zero, hScale);
            }
        }

        private void DrawMemberCard(SpriteBatch batch, Texture2D pixel, DynamicSpriteFont font, PartyMemberSnapshot m, F5Rect rect, float scale, float pulse)
        {
            Color cardBg = m.Dead
                ? UiTheme.Premul(42, 16, 22, 195)
                : (m.HasBossAggro ? UiTheme.Premul(46, 30, 18, 195) : UiTheme.RowBg);
            Color cardBorder = m.HasBossAggro
                ? new Color(255, 148, 72) * (0.75f + 0.25f * pulse)
                : (m.Dead ? UiTheme.BtnOffBorder : UiTheme.RowBorder);
            UiTheme.DrawGlassPanel(batch, pixel, rect, cardBg, cardBorder, false, false);

            // Left 3px team color lamp bar
            Color teamCol = ResolveTeamColor(m.Team);
            int lampW = Math.Max(2, (int)Math.Round(3f * scale));
            batch.Draw(pixel, new Rectangle((int)Math.Round(rect.X), (int)Math.Round(rect.Y + 1f), lampW, Math.Max(1, (int)Math.Round(rect.Height - 2f))), new Rectangle(0, 0, 1, 1), teamCol);

            float innerX = rect.X + lampW + 5f * scale;
            float rightEdge = rect.Right - 5f * scale;
            float row1Y = rect.Y + 3f * scale;

            // Rightmost: optional [传送] Wormhole button
            if (m.CanWormhole)
            {
                float tpW = 34f * scale;
                float tpH = 16f * scale;
                var tpRect = new F5Rect(rightEdge - tpW, row1Y, tpW, tpH);
                bool tpHot = tpRect.Contains(lastMouseUiX, lastMouseUiY);
                UiTheme.DrawGlassPanel(
                    batch,
                    pixel,
                    tpRect,
                    tpHot ? UiTheme.BtnOnBg : UiTheme.BtnIdleBg,
                    tpHot ? UiTheme.BtnOnBorder : UiTheme.TopAccent,
                    false,
                    true);
                float tpScale = 0.46f * scale;
                Vector2 tpSz = font.MeasureString("传送") * tpScale;
                Utils.DrawBorderStringFourWay(
                    batch,
                    font,
                    "传送",
                    tpRect.X + (tpRect.Width - tpSz.X) * 0.5f,
                    tpRect.Y + (tpRect.Height - tpSz.Y) * 0.5f + 1f * scale,
                    tpHot ? UiTheme.BtnOnText : UiTheme.TopAccent,
                    Color.Black,
                    Vector2.Zero,
                    tpScale);
                teleportHits.Add(new TeleportHit { Rect = tpRect, PlayerIndex = m.PlayerIndex, IsPreview = m.IsPreviewSample });
                rightEdge = tpRect.X - 4f * scale;
            }

            // Direction & distance label
            if (m.DistanceTiles >= 1f)
            {
                string distTxt = m.DirectionArrow + ((int)Math.Round(m.DistanceTiles)).ToString(CultureInfo.InvariantCulture) + "格";
                float dScale = 0.46f * scale;
                Vector2 dSz = font.MeasureString(distTxt) * dScale;
                Color dCol = m.IsOffScreen ? UiTheme.TextNormal : UiTheme.TextMuted;
                Utils.DrawBorderStringFourWay(batch, font, distTxt, rightEdge - dSz.X, row1Y + 1f * scale, dCol, Color.Black, Vector2.Zero, dScale);
                rightEdge -= dSz.X + 4f * scale;
            }

            // Status tags: [仇恨] / [药CD]
            float tagX = innerX;
            float nameScale = 0.54f * scale;
            string tagSuffix = string.Empty;
            if (m.HasBossAggro) tagSuffix += " [仇恨]";
            if (m.HasPotionSickness) tagSuffix += " [药CD]";

            float suffixW = tagSuffix.Length > 0 ? font.MeasureString(tagSuffix).X * (0.46f * scale) : 0f;
            float availNameW = Math.Max(28f, rightEdge - tagX - suffixW - 2f * scale);
            string displayName = TrimToWidth(font, m.Name ?? "玩家", nameScale, availNameW);
            Color nameCol = m.Dead ? UiTheme.TextMuted : UiTheme.TextNormal;
            Utils.DrawBorderStringFourWay(batch, font, displayName, tagX, row1Y, nameCol, Color.Black, Vector2.Zero, nameScale);

            float afterNameX = tagX + font.MeasureString(displayName).X * nameScale + 2f * scale;
            if (m.HasBossAggro)
            {
                string aggroTxt = "[仇恨]";
                Utils.DrawBorderStringFourWay(batch, font, aggroTxt, afterNameX, row1Y + 1f * scale, new Color(255, 166, 86), Color.Black, Vector2.Zero, 0.46f * scale);
                afterNameX += font.MeasureString(aggroTxt).X * (0.46f * scale) + 2f * scale;
            }
            if (m.HasPotionSickness)
            {
                Utils.DrawBorderStringFourWay(batch, font, "[药CD]", afterNameX, row1Y + 1f * scale, UiTheme.Gold * 0.85f, Color.Black, Vector2.Zero, 0.46f * scale);
            }

            // Row 2: HP Bar + thin Mana Bar (or Respawn Countdown Bar when dead)
            float barX = innerX;
            float barY = rect.Y + 21f * scale;
            float barW = rect.Right - 5f * scale - barX;
            float barH = 13f * scale;
            int bx = (int)Math.Round(barX);
            int by = (int)Math.Round(barY);
            int bw = Math.Max(16, (int)Math.Round(barW));
            int bh = Math.Max(8, (int)Math.Round(barH));

            batch.Draw(pixel, new Rectangle(bx, by, bw, bh), new Rectangle(0, 0, 1, 1), UiTheme.Premul(10, 14, 22, 220));

            if (m.Dead)
            {
                int fillW = (int)Math.Round(bw * m.RespawnProgress);
                Color respFill = UiTheme.Premul(185, 58, 72, 210) * (0.78f + 0.22f * pulse);
                if (fillW > 0)
                {
                    batch.Draw(pixel, new Rectangle(bx, by, fillW, bh), new Rectangle(0, 0, 1, 1), respFill);
                }
                string respTxt = "☠ " + PartyStatusPlanner.FormatRespawnText(m.RespawnSecondsRemaining, m.IsRespawnEstimated);
                float rScale = 0.48f * scale;
                Vector2 rSz = font.MeasureString(respTxt) * rScale;
                Utils.DrawBorderStringFourWay(batch, font, respTxt, bx + (bw - rSz.X) * 0.5f, by + (bh - rSz.Y) * 0.5f + 1f * scale, UiTheme.Gold, Color.Black, Vector2.Zero, rScale);
            }
            else
            {
                float hpRatio = m.HealthRatio;
                int fillW = (int)Math.Round(bw * hpRatio);
                Color hpCol;
                if (hpRatio > 0.60f)
                {
                    hpCol = UiTheme.Premul(52, 198, 128, 225);
                }
                else if (hpRatio > 0.30f)
                {
                    hpCol = UiTheme.Premul(232, 174, 58, 230);
                }
                else
                {
                    hpCol = UiTheme.Premul(232, 68, 78, 235) * (0.70f + 0.30f * pulse);
                }
                if (fillW > 0)
                {
                    batch.Draw(pixel, new Rectangle(bx, by, fillW, bh), new Rectangle(0, 0, 1, 1), hpCol);
                }

                string hpTxt = m.Life.ToString(CultureInfo.InvariantCulture) + " / " + m.LifeMax.ToString(CultureInfo.InvariantCulture);
                float hScale = 0.46f * scale;
                Vector2 hSz = font.MeasureString(hpTxt) * hScale;
                Utils.DrawBorderStringFourWay(batch, font, hpTxt, bx + (bw - hSz.X) * 0.5f, by + (bh - hSz.Y) * 0.5f + 1f * scale, Color.White, Color.Black, Vector2.Zero, hScale);

                // Thin 2px Sapphire Mana bar underneath HP bar
                if (m.ManaMax > 0)
                {
                    int my = by + bh + 2;
                    int mh = Math.Max(2, (int)Math.Round(2f * scale));
                    batch.Draw(pixel, new Rectangle(bx, my, bw, mh), new Rectangle(0, 0, 1, 1), UiTheme.Premul(14, 22, 40, 200));
                    int mpW = (int)Math.Round(bw * m.ManaRatio);
                    if (mpW > 0)
                    {
                        batch.Draw(pixel, new Rectangle(bx, my, mpW, mh), new Rectangle(0, 0, 1, 1), new Color(84, 178, 255));
                    }
                }
            }
        }

        private float FindSoonestRespawnSeconds()
        {
            float best = -1f;
            for (int i = 0; i < model.Members.Count; i++)
            {
                PartyMemberSnapshot m = model.Members[i];
                if (!m.Dead) continue;
                if (best < 0f || m.RespawnSecondsRemaining < best)
                {
                    best = m.RespawnSecondsRemaining;
                }
            }
            return best;
        }

        private static void DrawMiniPill(SpriteBatch batch, Texture2D pixel, DynamicSpriteFont font, F5Rect rect, string text, float textScale, bool active, bool hot)
        {
            Color bg = active ? UiTheme.BtnOnBg : (hot ? UiTheme.BtnHoverBg : UiTheme.BtnIdleBg);
            Color bd = active ? UiTheme.BtnOnBorder : (hot ? UiTheme.BtnHoverBorder : UiTheme.BtnIdleBorder);
            Color fg = active ? UiTheme.BtnOnText : (hot ? UiTheme.TitleText : UiTheme.TextNormal);
            UiTheme.DrawGlassPanel(batch, pixel, rect, bg, bd, false, true);
            Vector2 sz = font.MeasureString(text) * textScale;
            Utils.DrawBorderStringFourWay(batch, font, text, rect.X + (rect.Width - sz.X) * 0.5f, rect.Y + (rect.Height - sz.Y) * 0.5f + 1f, fg, Color.Black, Vector2.Zero, textScale);
        }

        private static Color ResolveTeamColor(int team)
        {
            if (Main.teamColor != null && team >= 0 && team < Main.teamColor.Length)
            {
                Color c = Main.teamColor[team];
                if (team == 0) return UiTheme.TopAccent;
                return c;
            }
            return UiTheme.TopAccent;
        }

        private static bool SafeHasUnityPotion(Player player)
        {
            if (player == null) return false;
            try
            {
                return player.HasUnityPotion();
            }
            catch
            {
                return false;
            }
        }

        private static bool HasBuffType(Player player, int buffId)
        {
            if (player == null || player.buffType == null) return false;
            int len = player.buffType.Length;
            for (int i = 0; i < len; i++)
            {
                if (player.buffType[i] == buffId) return true;
            }
            return false;
        }

        private void ShowToast(string text, uint ticks)
        {
            toastText = text;
            toastUntilTick = Main.GameUpdateCount + ticks;
        }

        private static void DrawLine(SpriteBatch batch, Texture2D pixel, Vector2 a, Vector2 b, Color color, float thickness)
        {
            Vector2 d = b - a;
            float len = d.Length();
            if (len < 0.5f) return;
            float rot = (float)Math.Atan2(d.Y, d.X);
            batch.Draw(pixel, a, new Rectangle(0, 0, 1, 1), color, rot, new Vector2(0f, 0.5f), new Vector2(len, thickness), SpriteEffects.None, 0f);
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
