using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using HarmonyLib;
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
    // Build Lab — Dummy / Boss DPS recording & side-by-side comparison modal.
    // Supports wait-for-first-hit armed state, manual/10s/15s/30s timed capture,
    // collapsible mini capsule for unobstructed combat testing, lazy Harmony postfix
    // on NPC.StrikeNPC for exact hit/crit counts, and zero-dependency TSV persistence.
    internal sealed class BuildLabHud
    {
        private enum RecordState : byte
        {
            Idle = 0,
            Armed = 1,
            Recording = 2
        }

        private enum HitKind : byte
        {
            Close,
            ToggleCollapse,
            StartStop,
            DurationPreset,
            SetBaseline,
            DeleteSnapshot,
            ClearAll
        }

        private struct HitTarget
        {
            internal F5Rect Rect;
            internal HitKind Kind;
            internal int Arg;
        }

        private sealed class BuildSnapshot
        {
            internal int Id;
            internal string Label = string.Empty;
            internal string Timestamp = string.Empty;
            internal float DurationSec;
            internal long TotalDamage;
            internal int AvgDps;
            internal int Peak1sDps;
            internal float CritRatePercent;
            internal int HitCount;
            internal float DotSharePercent;
            internal int WeaponItemId;
            internal string WeaponName = string.Empty;
            internal string WeaponPrefix = string.Empty;
            internal int[] ArmorItemIds = new int[3];
            internal int[] AccessoryItemIds = new int[7];
            internal string[] AccessoryNames = new string[7];
            internal int BuffCount;
        }

        private const float PanelW = 780f;
        private const float PanelH = 492f;
        private const float MiniW = 316f;
        private const float MiniH = 40f;
        private const float HeaderH = 30f;
        private const float ScreenMargin = 8f;
        private const int MaxSnapshots = 4;
        private const int MaxBuckets = 30;
        private static readonly int[] DurationOptions = { 0, 10, 15, 30 };

        private static readonly Harmony LabHarmony = new Harmony("JueMingR.WeaponStats.BuildLab");
        private static readonly object RecSync = new object();
        private static bool strikeHookInstalled;
        private static bool strikeHookFailed;
        private static volatile bool recordingHookActive;
        private static int hookHitCount;
        private static int hookCritCount;

        private readonly HostWeaponStats host;
        private readonly string storagePath;
        private readonly List<BuildSnapshot> snapshots = new List<BuildSnapshot>(MaxSnapshots);
        private readonly List<HitTarget> hits = new List<HitTarget>(64);
        private readonly Stopwatch recWatch = new Stopwatch();
        private readonly int[] dpsBuckets = new int[MaxBuckets];
        private int bucketCount;
        private int bucketSecond;
        private long bucketDamageSum;

        private bool visible;
        private bool collapsed;
        private bool loaded;
        private RecordState recState = RecordState.Idle;
        private int durationPresetIndex = 2; // 15s default
        private int baselineIndex;
        private int nextSnapshotId = 1;
        private long totalDirectDamage;
        private double totalDotDamage;
        private int peak1sDps;
        private int lastHitCount;
        private int lastCritCount;
        private int recWeaponId;
        private string recWeaponName = string.Empty;
        private string recWeaponPrefix = string.Empty;
        private int[] recArmorIds = new int[3];
        private int[] recAccIds = new int[7];
        private string[] recAccNames = new string[7];
        private int recBuffCount;

        private bool prevLeftDown;
        private bool prevRightDown;
        private bool prevEscDown;
        private bool leftTail;
        private bool draggingWindow;
        private Vector2 dragOffset;
        private float winX = -1f;
        private float winY = -1f;
        private float lastMouseUiX;
        private float lastMouseUiY;
        private string hoveredTooltip = string.Empty;
        private string statusToast = "点击[开始录制]并攻击假人/Boss，自动记录 DPS 与配装";
        private uint statusToastUntil;

        private F5Rect panelBounds;
        private F5Rect headerBounds;

        internal bool Visible { get { return visible; } }
        internal bool Collapsed { get { return collapsed; } }
        internal bool OwnsPointer { get; private set; }
        internal bool ConsumeLeft { get; private set; }
        internal bool ConsumeRight { get; private set; }
        internal bool ConsumeWheel { get; private set; }
        internal bool IsRecording { get { return recState == RecordState.Armed || recState == RecordState.Recording; } }

        internal BuildLabHud(HostWeaponStats host)
        {
            this.host = host;
            storagePath = Path.Combine(host.GameDirectory, "JueMingRData", "config", "build-lab-snapshots.tsv");
        }

        internal void Open()
        {
            EnsureLoaded();
            visible = true;
            collapsed = false;
            prevLeftDown = true;
            prevRightDown = true;
            prevEscDown = true;
            leftTail = false;
            draggingWindow = false;
            ClampWindow();
        }

        internal void Close()
        {
            visible = false;
            draggingWindow = false;
            leftTail = false;
            OwnsPointer = false;
            ConsumeLeft = false;
            ConsumeRight = false;
            ConsumeWheel = false;
            panelBounds = default(F5Rect);
            headerBounds = default(F5Rect);
            hits.Clear();
            hoveredTooltip = string.Empty;
            if (IsRecording)
            {
                StopRecording(false);
            }
        }

        internal void Clear()
        {
            if (IsRecording)
            {
                StopRecording(false);
            }
            Close();
            snapshots.Clear();
            loaded = false;
            baselineIndex = 0;
        }

        private void EnsureStrikeHook()
        {
            if (strikeHookInstalled || strikeHookFailed) return;
            try
            {
                MethodInfo strike = typeof(NPC).GetMethod(
                    "StrikeNPC",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                    null,
                    new[] { typeof(int), typeof(float), typeof(int), typeof(bool), typeof(bool), typeof(int) },
                    null);
                if (strike != null)
                {
                    LabHarmony.Patch(
                        strike,
                        postfix: new HarmonyMethod(typeof(BuildLabHud), nameof(OnNpcStrikePostfix)));
                    strikeHookInstalled = true;
                }
                else
                {
                    strikeHookFailed = true;
                }
            }
            catch
            {
                strikeHookFailed = true;
            }
        }

        private static void OnNpcStrikePostfix(NPC __instance, bool crit, int owner, int __result)
        {
            if (!recordingHookActive) return;
            if (__result <= 0 || __instance == null || __instance.friendly) return;
            if (Main.netMode != 0 && owner != Main.myPlayer) return;
            lock (RecSync)
            {
                hookHitCount++;
                if (crit) hookCritCount++;
            }
        }

        private void OnLocalDamage(int dmg)
        {
            if (dmg <= 0) return;
            if (recState == RecordState.Armed)
            {
                recState = RecordState.Recording;
                recWatch.Reset();
                recWatch.Start();
                bucketSecond = 0;
                bucketCount = 0;
                bucketDamageSum = 0;
            }
            if (recState != RecordState.Recording) return;
            lock (RecSync)
            {
                totalDirectDamage += dmg;
                bucketDamageSum += dmg;
            }
        }

        private void StartRecording(Player player)
        {
            EnsureLoaded();
            EnsureStrikeHook();

            CapturePlayerLoadout(player);

            lock (RecSync)
            {
                totalDirectDamage = 0;
                totalDotDamage = 0.0;
                bucketDamageSum = 0;
                hookHitCount = 0;
                hookCritCount = 0;
            }
            lastHitCount = 0;
            lastCritCount = 0;
            peak1sDps = 0;
            bucketCount = 0;
            bucketSecond = 0;
            Array.Clear(dpsBuckets, 0, dpsBuckets.Length);
            recWatch.Reset();

            WeaponStatsTracker.OnLocalDamageDealt -= OnLocalDamage;
            WeaponStatsTracker.OnLocalDamageDealt += OnLocalDamage;
            recordingHookActive = true;
            recState = RecordState.Armed;
            collapsed = true;
            SetToast("等待首次命中以启动计时…");
        }

        private void StopRecording(bool saveSnapshot)
        {
            recordingHookActive = false;
            WeaponStatsTracker.OnLocalDamageDealt -= OnLocalDamage;
            recWatch.Stop();

            long directDmg;
            int hitsCount;
            int critsCount;
            lock (RecSync)
            {
                directDmg = totalDirectDamage;
                hitsCount = hookHitCount;
                critsCount = hookCritCount;
                if (bucketDamageSum > 0)
                {
                    if (bucketDamageSum > peak1sDps) peak1sDps = (int)bucketDamageSum;
                    PushBucket((int)bucketDamageSum);
                    bucketDamageSum = 0;
                }
            }

            double elapsed = recWatch.Elapsed.TotalSeconds;
            bool wasRecording = recState == RecordState.Recording;
            recState = RecordState.Idle;
            collapsed = false;

            if (!saveSnapshot || !wasRecording || elapsed < 0.25 || (directDmg <= 0 && totalDotDamage <= 1.0))
            {
                if (saveSnapshot)
                {
                    SetToast("未检测到有效伤害，已取消保存");
                }
                return;
            }

            long dotDmg = (long)Math.Round(totalDotDamage);
            long totalDmg = Math.Max(directDmg, directDmg + dotDmg);
            int avgDps = (int)Math.Round(totalDmg / Math.Max(0.5, elapsed));
            float critPct = hitsCount > 0 ? (critsCount * 100f / hitsCount) : 0f;
            float dotShare = totalDmg > 0 ? (dotDmg * 100f / totalDmg) : 0f;
            string shortWep = string.IsNullOrEmpty(recWeaponName) ? "未知武器" : recWeaponName;
            if (shortWep.Length > 8) shortWep = shortWep.Substring(0, 8);

            BuildSnapshot snap = new BuildSnapshot
            {
                Id = nextSnapshotId++,
                Label = "#" + (nextSnapshotId - 1).ToString(CultureInfo.InvariantCulture) + " " + shortWep,
                Timestamp = DateTime.Now.ToString("MM-dd HH:mm", CultureInfo.InvariantCulture),
                DurationSec = (float)Math.Round(elapsed, 1),
                TotalDamage = totalDmg,
                AvgDps = avgDps,
                Peak1sDps = Math.Max(peak1sDps, avgDps),
                CritRatePercent = (float)Math.Round(critPct, 1),
                HitCount = hitsCount,
                DotSharePercent = (float)Math.Round(dotShare, 1),
                WeaponItemId = recWeaponId,
                WeaponName = recWeaponName,
                WeaponPrefix = recWeaponPrefix,
                ArmorItemIds = (int[])recArmorIds.Clone(),
                AccessoryItemIds = (int[])recAccIds.Clone(),
                AccessoryNames = (string[])recAccNames.Clone(),
                BuffCount = recBuffCount
            };

            if (snapshots.Count >= MaxSnapshots)
            {
                snapshots.RemoveAt(0);
                if (baselineIndex > 0) baselineIndex--;
            }
            snapshots.Add(snap);
            if (snapshots.Count == 1) baselineIndex = 0;
            SaveSnapshots();
            SetToast("已保存快照：" + snap.Label + "（均值 " + FormatDps(snap.AvgDps) + " DPS）");
        }

        private void CapturePlayerLoadout(Player player)
        {
            recWeaponId = 0;
            recWeaponName = "空手";
            recWeaponPrefix = string.Empty;
            Array.Clear(recArmorIds, 0, recArmorIds.Length);
            Array.Clear(recAccIds, 0, recAccIds.Length);
            for (int i = 0; i < recAccNames.Length; i++) recAccNames[i] = string.Empty;
            recBuffCount = 0;

            if (player == null) return;
            Item held = player.HeldItem;
            if (held != null && !held.IsAir && held.type > 0)
            {
                recWeaponId = held.type;
                recWeaponName = CraftTreeSharedData.GetItemName(held.type);
                recWeaponPrefix = GetPrefixName(held.prefix);
            }
            if (player.armor != null)
            {
                for (int i = 0; i < 3 && i < player.armor.Length; i++)
                {
                    if (player.armor[i] != null && !player.armor[i].IsAir)
                    {
                        recArmorIds[i] = player.armor[i].type;
                    }
                }
                for (int i = 0; i < 7 && (3 + i) < player.armor.Length; i++)
                {
                    Item acc = player.armor[3 + i];
                    if (acc != null && !acc.IsAir && acc.type > 0)
                    {
                        recAccIds[i] = acc.type;
                        string pf = GetPrefixName(acc.prefix);
                        string nm = CraftTreeSharedData.GetItemName(acc.type);
                        recAccNames[i] = string.IsNullOrEmpty(pf) ? nm : (pf + " " + nm);
                    }
                }
            }
            if (player.buffType != null)
            {
                for (int i = 0; i < player.buffType.Length; i++)
                {
                    if (player.buffType[i] > 0 && player.buffTime != null && i < player.buffTime.Length && player.buffTime[i] > 0)
                    {
                        recBuffCount++;
                    }
                }
            }
        }

        internal void UpdateTick(Player player, WeaponStatsTracker tracker)
        {
            if (recState != RecordState.Recording) return;

            if (tracker != null && tracker.DotCurrentDps > 0f)
            {
                totalDotDamage += tracker.DotCurrentDps / 60.0;
            }

            lock (RecSync)
            {
                lastHitCount = hookHitCount;
                lastCritCount = hookCritCount;
            }

            double elapsed = recWatch.Elapsed.TotalSeconds;
            int sec = (int)Math.Floor(elapsed);
            if (sec > bucketSecond)
            {
                long dmg;
                lock (RecSync)
                {
                    dmg = bucketDamageSum;
                    bucketDamageSum = 0;
                }
                int intDmg = dmg > int.MaxValue ? int.MaxValue : (int)dmg;
                if (intDmg > peak1sDps) peak1sDps = intDmg;
                PushBucket(intDmg);
                bucketSecond = sec;
            }

            int preset = DurationOptions[Math.Max(0, Math.Min(DurationOptions.Length - 1, durationPresetIndex))];
            if (preset > 0 && elapsed >= preset)
            {
                StopRecording(true);
            }
        }

        private void PushBucket(int value)
        {
            if (bucketCount < MaxBuckets)
            {
                dpsBuckets[bucketCount++] = value;
            }
            else
            {
                for (int i = 1; i < MaxBuckets; i++) dpsBuckets[i - 1] = dpsBuckets[i];
                dpsBuckets[MaxBuckets - 1] = value;
            }
        }

        internal void UpdateInteraction(bool allowInput)
        {
            ConsumeLeft = false;
            ConsumeRight = false;
            ConsumeWheel = false;
            OwnsPointer = false;
            hoveredTooltip = string.Empty;

            if (!visible)
            {
                draggingWindow = false;
                return;
            }

            MouseState mouse = Mouse.GetState();
            KeyboardState kb = Keyboard.GetState();
            float uiScale = Math.Max(0.5f, Main.UIScale);
            float mx = mouse.X / uiScale;
            float my = mouse.Y / uiScale;
            lastMouseUiX = mx;
            lastMouseUiY = my;

            bool leftDown = mouse.LeftButton == ButtonState.Pressed;
            bool rightDown = mouse.RightButton == ButtonState.Pressed;
            bool midDown = mouse.MiddleButton == ButtonState.Pressed;
            bool escDown = kb.IsKeyDown(Keys.Escape);

            bool leftPressed = leftDown && !prevLeftDown;
            bool rightPressed = rightDown && !prevRightDown;
            bool escPressed = escDown && !prevEscDown;
            prevLeftDown = leftDown;
            prevRightDown = rightDown;
            prevEscDown = escDown;

            if (!allowInput)
            {
                draggingWindow = false;
                leftTail = false;
                return;
            }

            if (escPressed && !collapsed)
            {
                Close();
                ConsumeLeft = true;
                return;
            }

            ClampWindow();
            F5Rect bounds = GetBounds();
            bool inside = bounds.Contains(mx, my);

            if (draggingWindow)
            {
                if (leftDown || midDown)
                {
                    winX = mx - dragOffset.X;
                    winY = my - dragOffset.Y;
                    ClampWindow();
                    OwnsPointer = true;
                    ConsumeLeft = true;
                    return;
                }
                draggingWindow = false;
            }

            if (leftTail)
            {
                if (!leftDown) leftTail = false;
                OwnsPointer = true;
                ConsumeLeft = true;
                return;
            }

            if (inside)
            {
                OwnsPointer = true;
                if (Main.LocalPlayer != null) Main.LocalPlayer.mouseInterface = true;
                int delta = PlayerInput.ScrollWheelDeltaForUI;
                if (delta != 0) ConsumeWheel = true;
            }

            if (inside && midDown)
            {
                draggingWindow = true;
                dragOffset = new Vector2(mx - winX, my - winY);
                ConsumeLeft = true;
                return;
            }

            if (rightPressed && inside)
            {
                ConsumeRight = true;
                return;
            }

            if (leftPressed && inside)
            {
                ConsumeLeft = true;
                leftTail = true;
                for (int i = hits.Count - 1; i >= 0; i--)
                {
                    if (hits[i].Rect.Contains(mx, my))
                    {
                        HandleHit(hits[i]);
                        return;
                    }
                }
                if (headerBounds.Contains(mx, my))
                {
                    draggingWindow = true;
                    dragOffset = new Vector2(mx - winX, my - winY);
                }
            }
        }

        private void HandleHit(HitTarget h)
        {
            switch (h.Kind)
            {
                case HitKind.Close:
                    Close();
                    break;
                case HitKind.ToggleCollapse:
                    collapsed = !collapsed;
                    ClampWindow();
                    break;
                case HitKind.StartStop:
                    if (IsRecording) StopRecording(true);
                    else StartRecording(Main.LocalPlayer);
                    break;
                case HitKind.DurationPreset:
                    if (!IsRecording && h.Arg >= 0 && h.Arg < DurationOptions.Length)
                    {
                        durationPresetIndex = h.Arg;
                    }
                    break;
                case HitKind.SetBaseline:
                    if (h.Arg >= 0 && h.Arg < snapshots.Count)
                    {
                        baselineIndex = h.Arg;
                        SetToast("已设基准：" + snapshots[h.Arg].Label);
                    }
                    break;
                case HitKind.DeleteSnapshot:
                    if (h.Arg >= 0 && h.Arg < snapshots.Count)
                    {
                        snapshots.RemoveAt(h.Arg);
                        if (baselineIndex >= snapshots.Count) baselineIndex = Math.Max(0, snapshots.Count - 1);
                        SaveSnapshots();
                    }
                    break;
                case HitKind.ClearAll:
                    snapshots.Clear();
                    baselineIndex = 0;
                    SaveSnapshots();
                    SetToast("已清空全部对比快照");
                    break;
            }
        }

        internal void DrawUi(SpriteBatch batch)
        {
            if (!visible || batch == null) return;
            Texture2D pixel = TextureAssets.MagicPixel != null ? TextureAssets.MagicPixel.Value : null;
            DynamicSpriteFont font = FontAssets.MouseText != null ? FontAssets.MouseText.Value : null;
            if (pixel == null || font == null) return;

            hits.Clear();
            hoveredTooltip = string.Empty;
            ClampWindow();
            panelBounds = GetBounds();

            if (collapsed)
            {
                DrawMiniCapsule(batch, pixel, font);
                return;
            }

            UiTheme.DrawGlassPanel(batch, pixel, panelBounds, UiTheme.WinBg, UiTheme.WinBorder, true, true);
            headerBounds = new F5Rect(panelBounds.X, panelBounds.Y, panelBounds.Width, HeaderH);

            DrawText(batch, font, "配装对比实验室 · Build Lab", panelBounds.X + 12f, panelBounds.Y + 6f, UiTheme.TitleText, 0.80f);

            F5Rect minBtn = new F5Rect(panelBounds.X + panelBounds.Width - 60f, panelBounds.Y + 5f, 24f, 20f);
            F5Rect closeBtn = new F5Rect(panelBounds.X + panelBounds.Width - 32f, panelBounds.Y + 5f, 24f, 20f);
            DrawButton(batch, pixel, font, minBtn, "_", false, HitKind.ToggleCollapse, 0);
            DrawButton(batch, pixel, font, closeBtn, "X", false, HitKind.Close, 0);

            batch.Draw(pixel, new Rectangle((int)panelBounds.X + 10, (int)(panelBounds.Y + HeaderH), (int)panelBounds.Width - 20, 1), UiTheme.Divider);

            float y = panelBounds.Y + HeaderH + 10f;
            float x = panelBounds.X + 12f;
            float innerW = panelBounds.Width - 24f;

            F5Rect bar = new F5Rect(x, y, innerW, 56f);
            UiTheme.DrawGlassPanel(batch, pixel, bar, UiTheme.RowBg, UiTheme.PaneBorder, false, false);

            string recLabel = recState == RecordState.Idle ? "开始录制" : (recState == RecordState.Armed ? "等待命中(停)" : "停止并保存");
            F5Rect recBtn = new F5Rect(bar.X + 10f, bar.Y + 12f, 108f, 32f);
            DrawButton(batch, pixel, font, recBtn, recLabel, IsRecording, HitKind.StartStop, 0);

            float px = recBtn.X + recBtn.Width + 12f;
            for (int i = 0; i < DurationOptions.Length; i++)
            {
                string dLabel = DurationOptions[i] == 0 ? "手动" : (DurationOptions[i].ToString(CultureInfo.InvariantCulture) + "秒");
                F5Rect dBtn = new F5Rect(px, bar.Y + 14f, 52f, 28f);
                DrawButton(batch, pixel, font, dBtn, dLabel, durationPresetIndex == i, HitKind.DurationPreset, i);
                px += 58f;
            }

            if (snapshots.Count > 0)
            {
                F5Rect clrBtn = new F5Rect(bar.X + bar.Width - 78f, bar.Y + 14f, 68f, 28f);
                DrawButton(batch, pixel, font, clrBtn, "清空快照", false, HitKind.ClearAll, 0);
            }

            string liveText;
            if (recState == RecordState.Armed)
            {
                liveText = "已就绪：攻击目标开始计时";
            }
            else if (recState == RecordState.Recording)
            {
                double sec = Math.Max(0.1, recWatch.Elapsed.TotalSeconds);
                long curDmg = totalDirectDamage + (long)Math.Round(totalDotDamage);
                int curDps = (int)Math.Round(curDmg / sec);
                liveText = sec.ToString("0.0", CultureInfo.InvariantCulture) + "s · " + FormatDps(curDps) + " DPS · " + lastHitCount.ToString(CultureInfo.InvariantCulture) + "击";
            }
            else
            {
                liveText = "最多并排对比 " + MaxSnapshots.ToString(CultureInfo.InvariantCulture) + " 套（自动保存）";
            }
            DrawText(batch, font, liveText, px + 8f, bar.Y + 20f, IsRecording ? UiTheme.Gold : UiTheme.TextMuted, 0.68f);

            y += 66f;

            float gap = 10f;
            float cardW = (innerW - gap * (MaxSnapshots - 1)) / MaxSnapshots;
            float cardH = 310f;
            BuildSnapshot baseline = (baselineIndex >= 0 && baselineIndex < snapshots.Count) ? snapshots[baselineIndex] : null;

            for (int i = 0; i < MaxSnapshots; i++)
            {
                F5Rect card = new F5Rect(x + i * (cardW + gap), y, cardW, cardH);
                if (i < snapshots.Count)
                {
                    DrawSnapshotCard(batch, pixel, font, card, snapshots[i], i, baseline);
                }
                else
                {
                    UiTheme.DrawGlassPanel(batch, pixel, card, UiTheme.PaneBg * 0.65f, UiTheme.PaneBorder * 0.55f, false, false);
                    string empty = "空槽位 #" + (i + 1).ToString(CultureInfo.InvariantCulture);
                    Vector2 sz = font.MeasureString(empty) * 0.70f;
                    DrawText(batch, font, empty, card.X + (card.Width - sz.X) * 0.5f, card.Y + card.Height * 0.46f, UiTheme.TextMuted, 0.70f);
                }
            }

            y += cardH + 10f;

            F5Rect footer = new F5Rect(x, y, innerW, 56f);
            UiTheme.DrawGlassPanel(batch, pixel, footer, UiTheme.RowBg, UiTheme.PaneBorder * 0.75f, false, false);
            DrawBucketSparkline(batch, pixel, font, new F5Rect(footer.X + 10f, footer.Y + 8f, 260f, 40f));

            string msg = Main.GameUpdateCount < statusToastUntil ? statusToast : "提示：点[开始录制]会自动收起为顶部胶囊；悬停装备图标查看详情。";
            DrawText(batch, font, msg, footer.X + 284f, footer.Y + 20f, UiTheme.TextMuted, 0.66f);

            if (!string.IsNullOrEmpty(hoveredTooltip))
            {
                Vector2 tSz = font.MeasureString(hoveredTooltip) * 0.68f;
                float tw = tSz.X + 16f;
                float th = tSz.Y + 12f;
                float tx = Math.Min(lastMouseUiX + 14f, Main.screenWidth / Math.Max(0.5f, Main.UIScale) - tw - 8f);
                float ty = Math.Min(lastMouseUiY + 14f, Main.screenHeight / Math.Max(0.5f, Main.UIScale) - th - 8f);
                UiTheme.DrawGlassPanel(batch, pixel, new F5Rect(tx, ty, tw, th), UiTheme.TooltipBg, UiTheme.TooltipBorder, false, true);
                DrawText(batch, font, hoveredTooltip, tx + 8f, ty + 6f, UiTheme.TextNormal, 0.68f);
            }
        }

        private void DrawMiniCapsule(SpriteBatch batch, Texture2D pixel, DynamicSpriteFont font)
        {
            headerBounds = panelBounds;
            Color bd = IsRecording ? UiTheme.Gold : UiTheme.WinBorder;
            UiTheme.DrawGlassPanel(batch, pixel, panelBounds, UiTheme.WinBg, bd, false, true);

            string txt;
            if (recState == RecordState.Armed)
            {
                txt = "实验室 · 等待首次命中…";
            }
            else if (recState == RecordState.Recording)
            {
                double sec = Math.Max(0.1, recWatch.Elapsed.TotalSeconds);
                long curDmg = totalDirectDamage + (long)Math.Round(totalDotDamage);
                int curDps = (int)Math.Round(curDmg / sec);
                txt = sec.ToString("0.0", CultureInfo.InvariantCulture) + "s · " + FormatDps(curDps) + " DPS";
            }
            else
            {
                txt = "Build Lab · 已折叠";
            }
            DrawText(batch, font, txt, panelBounds.X + 10f, panelBounds.Y + 11f, IsRecording ? UiTheme.Gold : UiTheme.TopAccent, 0.70f);

            F5Rect stopBtn = new F5Rect(panelBounds.X + panelBounds.Width - 96f, panelBounds.Y + 8f, 44f, 24f);
            F5Rect expBtn = new F5Rect(panelBounds.X + panelBounds.Width - 46f, panelBounds.Y + 8f, 38f, 24f);
            DrawButton(batch, pixel, font, stopBtn, IsRecording ? "停止" : "录制", IsRecording, HitKind.StartStop, 0);
            DrawButton(batch, pixel, font, expBtn, "展开", false, HitKind.ToggleCollapse, 0);
        }

        private void DrawSnapshotCard(SpriteBatch batch, Texture2D pixel, DynamicSpriteFont font, F5Rect card, BuildSnapshot snap, int index, BuildSnapshot baseline)
        {
            bool isBase = index == baselineIndex;
            Color bd = isBase ? UiTheme.TopAccent : UiTheme.PaneBorder;
            UiTheme.DrawGlassPanel(batch, pixel, card, UiTheme.RowBg, bd, false, isBase);

            float cx = card.X + 10f;
            float cw = card.Width - 20f;
            float cy = card.Y + 8f;

            DrawText(batch, font, snap.Label, cx, cy, isBase ? UiTheme.TopAccent : UiTheme.TextNormal, 0.72f);
            F5Rect delBtn = new F5Rect(card.X + card.Width - 26f, cy - 2f, 20f, 18f);
            DrawButton(batch, pixel, font, delBtn, "×", false, HitKind.DeleteSnapshot, index);
            cy += 18f;
            DrawText(batch, font, snap.Timestamp + " · " + snap.DurationSec.ToString("0.0", CultureInfo.InvariantCulture) + "s", cx, cy, UiTheme.TextMuted, 0.58f);
            cy += 18f;

            DrawText(batch, font, FormatDps(snap.AvgDps), cx, cy, UiTheme.Gold, 1.02f);
            DrawText(batch, font, "均值 DPS", cx + 76f, cy + 7f, UiTheme.TextMuted, 0.58f);
            cy += 28f;

            if (isBase)
            {
                DrawText(batch, font, "[基准方案]", cx, cy, UiTheme.TopAccent, 0.64f);
            }
            else if (baseline != null && baseline.AvgDps > 0)
            {
                float diffPct = (snap.AvgDps - baseline.AvgDps) * 100f / baseline.AvgDps;
                string sign = diffPct >= 0f ? "+" : "";
                Color dc = diffPct >= 0f ? new Color(110, 235, 130) : new Color(255, 110, 110);
                float critDiff = snap.CritRatePercent - baseline.CritRatePercent;
                string cSign = critDiff >= 0f ? "+" : "";
                DrawText(batch, font, sign + diffPct.ToString("0.1", CultureInfo.InvariantCulture) + "% DPS (" + cSign + critDiff.ToString("0.1", CultureInfo.InvariantCulture) + "%暴)", cx, cy, dc, 0.62f);
            }
            cy += 22f;

            batch.Draw(pixel, new Rectangle((int)cx, (int)cy, (int)cw, 1), UiTheme.Divider);
            cy += 8f;

            DrawStatLine(batch, font, cx, cw, ref cy, "峰值 1s DPS", FormatDps(snap.Peak1sDps), UiTheme.TextNormal);
            DrawStatLine(batch, font, cx, cw, ref cy, "总伤害", FormatDps((int)Math.Min(int.MaxValue, snap.TotalDamage)), UiTheme.TextNormal);
            DrawStatLine(batch, font, cx, cw, ref cy, "暴击率", snap.CritRatePercent.ToString("0.1", CultureInfo.InvariantCulture) + "%", UiTheme.TextNormal);
            DrawStatLine(batch, font, cx, cw, ref cy, "命中次数", snap.HitCount.ToString(CultureInfo.InvariantCulture), UiTheme.TextMuted);
            DrawStatLine(batch, font, cx, cw, ref cy, "DoT 占比", snap.DotSharePercent.ToString("0.1", CultureInfo.InvariantCulture) + "%", UiTheme.TextMuted);
            DrawStatLine(batch, font, cx, cw, ref cy, "增益 Buff", snap.BuffCount.ToString(CultureInfo.InvariantCulture) + " 个", UiTheme.TextMuted);
            cy += 4f;

            float ix = cx;
            string wepTip = (string.IsNullOrEmpty(snap.WeaponPrefix) ? string.Empty : (snap.WeaponPrefix + " ")) + snap.WeaponName;
            DrawItemSlot(batch, pixel, new F5Rect(ix, cy, 24f, 24f), snap.WeaponItemId, wepTip);
            ix += 28f;
            for (int a = 0; a < 3; a++)
            {
                int aid = snap.ArmorItemIds != null && a < snap.ArmorItemIds.Length ? snap.ArmorItemIds[a] : 0;
                DrawItemSlot(batch, pixel, new F5Rect(ix, cy, 22f, 22f), aid, aid > 0 ? CraftTreeSharedData.GetItemName(aid) : string.Empty);
                ix += 25f;
            }
            cy += 28f;

            float ax = cx;
            for (int a = 0; a < 7; a++)
            {
                int accId = snap.AccessoryItemIds != null && a < snap.AccessoryItemIds.Length ? snap.AccessoryItemIds[a] : 0;
                if (accId <= 0) continue;
                string tip = snap.AccessoryNames != null && a < snap.AccessoryNames.Length ? snap.AccessoryNames[a] : CraftTreeSharedData.GetItemName(accId);
                DrawItemSlot(batch, pixel, new F5Rect(ax, cy, 20f, 20f), accId, tip);
                ax += 22f;
                if (ax > cx + cw - 20f) break;
            }

            F5Rect baseBtn = new F5Rect(cx, card.Y + card.Height - 30f, cw, 22f);
            DrawButton(batch, pixel, font, baseBtn, isBase ? "当前基准" : "设为基准", isBase, HitKind.SetBaseline, index);
        }

        private void DrawStatLine(SpriteBatch batch, DynamicSpriteFont font, float x, float w, ref float y, string label, string value, Color valColor)
        {
            DrawText(batch, font, label, x, y, UiTheme.TextMuted, 0.62f);
            Vector2 sz = font.MeasureString(value) * 0.64f;
            DrawText(batch, font, value, x + w - sz.X, y, valColor, 0.64f);
            y += 17f;
        }

        private void DrawItemSlot(SpriteBatch batch, Texture2D pixel, F5Rect rect, int itemId, string tooltip)
        {
            UiTheme.DrawGlassPanel(batch, pixel, rect, UiTheme.FieldBg, UiTheme.FieldBorder, false, false);
            if (itemId <= 0) return;
            try
            {
                Main.instance.LoadItem(itemId);
                if (TextureAssets.Item != null && itemId < TextureAssets.Item.Length && TextureAssets.Item[itemId] != null)
                {
                    Texture2D tex = TextureAssets.Item[itemId].Value;
                    if (tex != null && tex.Width > 0 && tex.Height > 0)
                    {
                        Rectangle src = Main.itemAnimations[itemId] != null
                            ? Main.itemAnimations[itemId].GetFrame(tex)
                            : tex.Bounds;
                        float maxDim = Math.Max(src.Width, src.Height);
                        float scale = Math.Min(1f, (rect.Width - 4f) / Math.Max(1f, maxDim));
                        float dw = src.Width * scale;
                        float dh = src.Height * scale;
                        Rectangle dst = new Rectangle(
                            (int)(rect.X + (rect.Width - dw) * 0.5f),
                            (int)(rect.Y + (rect.Height - dh) * 0.5f),
                            Math.Max(1, (int)dw),
                            Math.Max(1, (int)dh));
                        batch.Draw(tex, dst, src, Color.White);
                    }
                }
            }
            catch { }
            if (rect.Contains(lastMouseUiX, lastMouseUiY) && !string.IsNullOrEmpty(tooltip))
            {
                hoveredTooltip = tooltip;
            }
        }

        private void DrawBucketSparkline(SpriteBatch batch, Texture2D pixel, DynamicSpriteFont font, F5Rect area)
        {
            batch.Draw(pixel, new Rectangle((int)area.X, (int)area.Y, (int)area.Width, (int)area.Height), UiTheme.FieldBg);
            if (bucketCount <= 0)
            {
                DrawText(batch, font, "实时 1s DPS 曲线（录制后显示）", area.X + 8f, area.Y + 12f, UiTheme.TextMuted, 0.58f);
                return;
            }
            int maxVal = 1;
            for (int i = 0; i < bucketCount; i++)
            {
                if (dpsBuckets[i] > maxVal) maxVal = dpsBuckets[i];
            }
            float barW = Math.Max(3f, (area.Width - 4f) / MaxBuckets);
            for (int i = 0; i < bucketCount; i++)
            {
                float h = (dpsBuckets[i] / (float)maxVal) * (area.Height - 4f);
                int bx = (int)(area.X + 2f + i * barW);
                int bh = Math.Max(1, (int)h);
                int by = (int)(area.Y + area.Height - 2f - bh);
                batch.Draw(pixel, new Rectangle(bx, by, Math.Max(2, (int)barW - 1), bh), UiTheme.TopAccent * 0.85f);
            }
        }

        private void DrawButton(SpriteBatch batch, Texture2D pixel, DynamicSpriteFont font, F5Rect rect, string text, bool active, HitKind kind, int arg)
        {
            hits.Add(new HitTarget { Rect = rect, Kind = kind, Arg = arg });
            bool hover = rect.Contains(lastMouseUiX, lastMouseUiY);
            Color bg = active ? UiTheme.BtnOnBg : (hover ? UiTheme.BtnHoverBg : UiTheme.BtnIdleBg);
            Color bd = active ? UiTheme.BtnOnBorder : (hover ? UiTheme.BtnHoverBorder : UiTheme.BtnIdleBorder);
            Color tc = active ? UiTheme.BtnOnText : UiTheme.TextNormal;
            UiTheme.DrawGlassPanel(batch, pixel, rect, bg, bd, false, active);
            Vector2 sz = font.MeasureString(text) * 0.66f;
            DrawText(batch, font, text, rect.X + (rect.Width - sz.X) * 0.5f, rect.Y + (rect.Height - sz.Y) * 0.5f + 1f, tc, 0.66f);
        }

        private static void DrawText(SpriteBatch batch, DynamicSpriteFont font, string text, float x, float y, Color color, float scale)
        {
            Utils.DrawBorderStringFourWay(batch, font, text ?? string.Empty, x, y, color, Color.Black, Vector2.Zero, scale);
        }

        private F5Rect GetBounds()
        {
            float w = collapsed ? MiniW : PanelW;
            float h = collapsed ? MiniH : PanelH;
            return new F5Rect(winX, winY, w, h);
        }

        private void ClampWindow()
        {
            float uiScale = Math.Max(0.5f, Main.UIScale);
            float sw = Main.screenWidth / uiScale;
            float sh = Main.screenHeight / uiScale;
            float w = collapsed ? MiniW : PanelW;
            float h = collapsed ? MiniH : PanelH;
            if (winX < 0f || winY < 0f)
            {
                winX = (sw - w) * 0.5f;
                winY = collapsed ? 58f : (sh - h) * 0.5f;
            }
            if (winX > sw - w - ScreenMargin) winX = sw - w - ScreenMargin;
            if (winY > sh - h - ScreenMargin) winY = sh - h - ScreenMargin;
            if (winX < ScreenMargin) winX = ScreenMargin;
            if (winY < ScreenMargin) winY = ScreenMargin;
        }

        private void SetToast(string text)
        {
            statusToast = text;
            statusToastUntil = Main.GameUpdateCount + 240u;
        }

        private static string GetPrefixName(int prefixId)
        {
            if (prefixId <= 0 || Lang.prefix == null || prefixId >= Lang.prefix.Length) return string.Empty;
            try
            {
                return Lang.prefix[prefixId].Value ?? string.Empty;
            }
            catch
            {
                return string.Empty;
            }
        }

        private static string FormatDps(int value)
        {
            if (value >= 1000000) return (value / 1000000f).ToString("0.00", CultureInfo.InvariantCulture) + "M";
            if (value >= 10000) return (value / 1000f).ToString("0.0", CultureInfo.InvariantCulture) + "k";
            return value.ToString("N0", CultureInfo.InvariantCulture);
        }

        private void EnsureLoaded()
        {
            if (loaded) return;
            loaded = true;
            snapshots.Clear();
            try
            {
                if (!File.Exists(storagePath)) return;
                string[] lines = File.ReadAllLines(storagePath, Encoding.UTF8);
                for (int i = 0; i < lines.Length && snapshots.Count < MaxSnapshots; i++)
                {
                    BuildSnapshot s = ParseLine(lines[i]);
                    if (s != null)
                    {
                        snapshots.Add(s);
                        if (s.Id >= nextSnapshotId) nextSnapshotId = s.Id + 1;
                    }
                }
            }
            catch { }
        }

        private void SaveSnapshots()
        {
            try
            {
                string dir = Path.GetDirectoryName(storagePath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                StringBuilder sb = new StringBuilder();
                for (int i = 0; i < snapshots.Count; i++)
                {
                    BuildSnapshot s = snapshots[i];
                    sb.Append(s.Id).Append('\t')
                      .Append(SanitizeField(s.Label)).Append('\t')
                      .Append(SanitizeField(s.Timestamp)).Append('\t')
                      .Append(s.DurationSec.ToString(CultureInfo.InvariantCulture)).Append('\t')
                      .Append(s.TotalDamage.ToString(CultureInfo.InvariantCulture)).Append('\t')
                      .Append(s.AvgDps.ToString(CultureInfo.InvariantCulture)).Append('\t')
                      .Append(s.Peak1sDps.ToString(CultureInfo.InvariantCulture)).Append('\t')
                      .Append(s.CritRatePercent.ToString(CultureInfo.InvariantCulture)).Append('\t')
                      .Append(s.HitCount.ToString(CultureInfo.InvariantCulture)).Append('\t')
                      .Append(s.DotSharePercent.ToString(CultureInfo.InvariantCulture)).Append('\t')
                      .Append(s.WeaponItemId.ToString(CultureInfo.InvariantCulture)).Append('\t')
                      .Append(SanitizeField(s.WeaponName)).Append('\t')
                      .Append(SanitizeField(s.WeaponPrefix)).Append('\t')
                      .Append(JoinInts(s.ArmorItemIds)).Append('\t')
                      .Append(JoinInts(s.AccessoryItemIds)).Append('\t')
                      .Append(s.BuffCount.ToString(CultureInfo.InvariantCulture))
                      .Append('\n');
                }
                File.WriteAllText(storagePath, sb.ToString(), Encoding.UTF8);
            }
            catch { }
        }

        private static BuildSnapshot ParseLine(string line)
        {
            if (string.IsNullOrEmpty(line)) return null;
            string[] p = line.Split('\t');
            if (p.Length < 16) return null;
            int id, avgDps, peakDps, hitsCount, wepId, buffCount;
            long totalDmg;
            float dur, crit, dot;
            if (!int.TryParse(p[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out id)) return null;
            float.TryParse(p[3], NumberStyles.Float, CultureInfo.InvariantCulture, out dur);
            long.TryParse(p[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out totalDmg);
            int.TryParse(p[5], NumberStyles.Integer, CultureInfo.InvariantCulture, out avgDps);
            int.TryParse(p[6], NumberStyles.Integer, CultureInfo.InvariantCulture, out peakDps);
            float.TryParse(p[7], NumberStyles.Float, CultureInfo.InvariantCulture, out crit);
            int.TryParse(p[8], NumberStyles.Integer, CultureInfo.InvariantCulture, out hitsCount);
            float.TryParse(p[9], NumberStyles.Float, CultureInfo.InvariantCulture, out dot);
            int.TryParse(p[10], NumberStyles.Integer, CultureInfo.InvariantCulture, out wepId);
            int.TryParse(p[15], NumberStyles.Integer, CultureInfo.InvariantCulture, out buffCount);

            int[] arm = SplitInts(p[13], 3);
            int[] acc = SplitInts(p[14], 7);
            string[] accNames = new string[7];
            for (int i = 0; i < 7; i++) accNames[i] = acc[i] > 0 ? CraftTreeSharedData.GetItemName(acc[i]) : string.Empty;

            return new BuildSnapshot
            {
                Id = id,
                Label = p[1],
                Timestamp = p[2],
                DurationSec = dur,
                TotalDamage = totalDmg,
                AvgDps = avgDps,
                Peak1sDps = peakDps,
                CritRatePercent = crit,
                HitCount = hitsCount,
                DotSharePercent = dot,
                WeaponItemId = wepId,
                WeaponName = p[11],
                WeaponPrefix = p[12],
                ArmorItemIds = arm,
                AccessoryItemIds = acc,
                AccessoryNames = accNames,
                BuffCount = buffCount
            };
        }

        private static string SanitizeField(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            return s.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
        }

        private static string JoinInts(int[] arr)
        {
            if (arr == null || arr.Length == 0) return string.Empty;
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < arr.Length; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(arr[i].ToString(CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        private static int[] SplitInts(string s, int expected)
        {
            int[] result = new int[expected];
            if (string.IsNullOrEmpty(s)) return result;
            string[] parts = s.Split(',');
            for (int i = 0; i < parts.Length && i < expected; i++)
            {
                int val;
                if (int.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out val))
                {
                    result[i] = val;
                }
            }
            return result;
        }
    }
}
