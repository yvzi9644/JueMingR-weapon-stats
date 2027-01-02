using System;
using System.Collections.Generic;

namespace JueMingR.TerrariaHost.F5
{
    internal struct F5Rect
    {
        internal readonly float X, Y, Width, Height;
        internal float Right { get { return X + Width; } }
        internal float Bottom { get { return Y + Height; } }
        internal F5Rect(float x, float y, float width, float height)
        { X = x; Y = y; Width = width; Height = height; }
        internal bool Contains(float x, float y)
        { return x >= X && y >= Y && x < Right && y < Bottom; }
        internal F5Rect Offset(float x, float y)
        { return new F5Rect(X + x, Y + y, Width, Height); }
    }

    internal enum F5ElementKind { Panel, Text, Button, Field, Hotkey, Divider, Image, AboutCard, AboutHeading, AboutMuted }
    internal enum F5Command { None, EnableBiome, DisableBiome, ConfigureBiome,
        ConfigureInfection, EnableInfection, DisableInfection, ConfigureLuck, EnableLuck, DisableLuck,
        ConfigureAngler, EnableAngler, DisableAngler, AdjustInformation,
        ConfigureFullFish, EnableFullFish, DisableFullFish, ConfigureFilteredFish, EnableFilteredFish, DisableFilteredFish,
        ConfigureEnemy, EnableEnemy, DisableEnemy, ConfigureCritter, EnableCritter, DisableCritter,
        ConfigureNpc, NpcName, NpcType, DisableNpc,
        ConfigureLifeCrystal, EnableLifeCrystal, DisableLifeCrystal, ConfigureLifeFruit, EnableLifeFruit, DisableLifeFruit,
        ConfigureManaCrystal, EnableManaCrystal, DisableManaCrystal, ConfigureDigtoise, EnableDigtoise, DisableDigtoise,
        ConfigureChilletEgg, EnableChilletEgg, DisableChilletEgg,
        ConfigureChest, ChestAlways, ChestOpened, ChestOff,
        ConfigureSign, SignAll, SignLines, SignCharacters, SignOff, SignLess, SignMore,
        ConfigureTombstone, TombstoneAll, TombstoneLines, TombstoneCharacters, TombstoneOff, TombstoneLess, TombstoneMore,
        EnableRare, DisableRare, EnableMerchant, DisableMerchant, EnableEquipment, DisableEquipment,
        EnableTreasure, DisableTreasure, SummonMerchant, ConfigureTreasure,
        ConfigureRare, ConfigureMerchant, DeathDetails, DeathConfigure, DeathEnable, DeathDisable,
        SpelunkerEnable, SpelunkerDisable, MarkerManage, MarkerEnable, MarkerDisable,
        LandmarkEnable, LandmarkDisable, LandmarkReading, SearchEnable, SearchDisable, ExplorationDetails, ExplorationValue,
        FootprintConfigure, FootprintEnable, FootprintDisable, AnnouncementEnable, AnnouncementDisable,
        AboutCopyGroup, AboutRevealHidden, EnableJourney, DisableJourney,
        CombatAutoClickOn, CombatAutoClickOff, CombatFlailOn, CombatFlailOff, CombatSwitchOn, CombatSwitchOff,
        CombatRevolverOn, CombatRevolverOff, CombatStringOn, CombatStringOff, CombatFacingOn, CombatFacingOff,
        CombatReportOn, CombatReportOff, CombatGoblinOn, CombatGoblinOff, CombatWhipAutoSwitchOn, CombatWhipAutoSwitchOff, CombatInterval, CombatWhipTagSlots,
        ObservationPolicy,ObservationCenter,ObservationDummy,ObservationCritters,ObservationRadius,
        ObservationCollisionOn,ObservationCollisionOff,ObservationPathOn,ObservationPathOff,ObservationMarker,ObservationAimOn,ObservationAimOff,ObservationAimLock,
        ObservationExplosionConfigure, ObservationExplosionOn, ObservationExplosionOff,
        EnableViewUnlock, DisableViewUnlock, ViewZoomMinus, ViewZoomTrack, ViewZoomPlus, ViewZoomValue,
        MovementJumpOn, MovementJumpOff, MovementDashOn, MovementDashOff, MovementTeleportOn, MovementTeleportOff, MovementDashMode,
        MovementFallOn, MovementFallOff, MovementFallConfigure,
        MovementGrappleOn, MovementGrappleOff, MovementGrappleConfigure,
        BlueprintCapture, BlueprintSave, BlueprintToolbarOn, BlueprintToolbarOff, BlueprintLibrary, BlueprintMove, BlueprintRemove,
        BlueprintMirror, BlueprintTrim, BlueprintConfirmTrim, BlueprintAutoBuildOn, BlueprintAutoBuildOff, BlueprintMaterials,
        BlueprintSubstitutionConfigure, BlueprintSubstitutionOn, BlueprintSubstitutionOff, BlueprintConfigureBuild, BlueprintCreateRed, BlueprintConfirmRed,
        BlueprintAutoDemolishOn, BlueprintAutoDemolishOff, BlueprintRedList, BlueprintPlacedList,
        // CombatExperimentControls maps its rows onto these ordered pairs.
        ExperimentLockOn, ExperimentLockOff, ExperimentRateOn, ExperimentRateOff, ExperimentWallOn, ExperimentWallOff,
        SocialEquipmentOn, SocialEquipmentOff, ArmorUnlockOn, ArmorUnlockOff, LoadoutUnlockOn, LoadoutUnlockOff,
        WeaponStatsOn, WeaponStatsOff, WhipSwitchConfigure, WhipSwitchOn, WhipSwitchOff, BossDebuffConfigure, BossDebuffOn, BossDebuffOff, HoverDpsPreviewOn, HoverDpsPreviewOff, BossRefDamageOn, BossRefDamageOff, SpawnZoneOn, SpawnZoneOff, PlayerMicroBarsOn, PlayerMicroBarsOff, FarmStatsOn, FarmStatsOff, BossTacticalOn, BossTacticalOff, HoikOverlayOn, HoikOverlayOff, HoikOverlayOpacity, CraftTreeOpenExplorer, CraftTreeOn, CraftTreeOff, ChestSearchOn, ChestSearchOff, PartyStatusPreview, PartyStatusOn, PartyStatusOff, RareDropRadarOn, RareDropRadarOff, TravelingMerchantOn, TravelingMerchantOff, MapWorldHintsOn, MapWorldHintsOff, NpcDiscountHudOn, NpcDiscountHudOff, WorldTimingCapsuleOn, WorldTimingCapsuleOff, WorldTimingCapsuleLock, TravelingMerchantLock, PartyStatusLock, PixelArtOpen, VanityWardrobeOpen, VfxAtmosphereOpen, VfxAtmosphereOn, VfxAtmosphereOff, MusicPlayerOpen, MusicPlayerLock, MusicPlayerOn, MusicPlayerOff, BaseTimelapseOpen, BaseTimelapseSnap, ArcadeHallOpen, BuildLabOpen, BestiaryTrackerOpen }

    internal sealed class F5Element
    {
        internal readonly F5ElementKind Kind;
        internal readonly F5Rect Rect;
        internal readonly string Text;
        internal readonly F5Size TextSize;
        internal readonly float TextScale;
        internal readonly F5Command Command;
        internal readonly string HotkeyTarget;
        internal readonly F5RowDescription Description;
        internal readonly F5Rect HintRect;
        internal F5Element(F5ElementKind kind, F5Rect rect, string text,
            F5Size size, float scale, F5Command command, string hotkeyTarget = null,
            F5RowDescription description = null, F5Rect hintRect = default(F5Rect))
        { Kind = kind; Rect = rect; Text = text; TextSize = size; TextScale = scale; Command = command; HotkeyTarget = hotkeyTarget;
            Description = description; HintRect = hintRect; }
    }

    // All rectangles are window-local or page-local. Origin and scrolling never
    // enter this cache. The renderer and input controller consume this same data.
    internal sealed class F5Layout
    {
        internal static readonly string[] Pages =
        { "物品", "杂项", "地图", "查询", "笔记", "关于", "蓝图", "钓鱼", "战斗", "信息", "增益", "移动" };
        internal const string DisplayTitle = "决明R";
        private readonly Dictionary<string, F5Size> textSizes = new Dictionary<string, F5Size>(StringComparer.Ordinal);
        private readonly List<F5Element> elements = new List<F5Element>(160);
        private readonly F5Size[] navSizes = new F5Size[12];
        private Func<string, F5Size> measure;
        private object fontIdentity;
        private float screenWidth, screenHeight, uiScale;
        private int page = -1;
        internal readonly About.AboutPage About = new About.AboutPage();
        private int builtAboutRevision;
        private bool hiddenVisible, builtHiddenVisible, footerHiddenVisible;
        internal void SetHiddenFeaturesVisible(bool value) { hiddenVisible = value; }
        private Features.Combat.ObservationOptions observation=new Features.Combat.ObservationOptions();
        private int observationRevision,builtObservationRevision;
        private Features.Movement.ContinuousDashMode movementMode, builtMovementMode;
        internal bool MovementAttached = false;
        internal bool BlueprintAttached;
        private bool blueprintActive, builtBlueprintActive, builtBlueprintAttached, blueprintLibraryVisible, builtBlueprintLibraryVisible;
        internal void SetBlueprintMode(bool value) { blueprintActive = value; }
        private int blueprintOperation, builtBlueprintOperation;
        internal void SetBlueprintOperation(int value) { blueprintOperation = value; }
        private long blueprintPreviewRevision, builtBlueprintPreviewRevision;
        internal void SetBlueprintPreviewRevision(long value) { blueprintPreviewRevision = value; }
        internal void SetBlueprintLibraryVisible(bool value) { blueprintLibraryVisible = value; }
        internal void SetBlueprintContentHeight(float height) { if (page == 6) ContentHeight = Math.Max(0, height); }
        internal void SetMovementMode(Features.Movement.ContinuousDashMode value) { movementMode = value; }
        internal bool SetObservationOptions(Features.Combat.ObservationOptions value)
        {
            // These four toggles change only the underline. Signal stale
            // presses independently of label/geometry cache invalidation.
            bool colorsChanged=observation.Dummy!=value.Dummy || observation.Critters!=value.Critters || observation.Marker!=value.Marker || observation.AimLock!=value.AimLock;
            if(observation.ClearLine!=value.ClearLine || observation.MouseCenter!=value.MouseCenter || observation.Aim!=value.Aim)observationRevision++;
            observation=value;
            return colorsChanged;
        }
        private Features.WorldObjectText.WorldObjectSettings objectSettings = Features.WorldObjectText.WorldObjectSettings.Default;
        private long informationRevision, builtInformationRevision;
        private string deathCount = "正在读取…", worldDays = "正在读取…";
        private long deathRevision, builtDeathRevision;
        // Replacing the switch by a disabled reading button also retires the
        // old press. A release after completion must not toggle the new row.
        internal bool LandmarkReading { get; set; }
        private bool builtLandmarkReading;
        private float announcementWidth=120, builtAnnouncementWidth;
        internal void SetAnnouncementWidth(float width){announcementWidth=width;}
        internal void SetDeathInformation(string count, string days)
        { if (deathCount != count || worldDays != days) { deathCount = count; worldDays = days; deathRevision++; } }
        internal void SetWorldObjectSettings(Features.WorldObjectText.WorldObjectSettings value)
        {
            bool changed = false;
            for (int i = 1; i < 3; i++)
            {
                var before = objectSettings.Style((Platform.WorldObjectText.WorldObjectKind)i); var after = value.Style((Platform.WorldObjectText.WorldObjectKind)i);
                changed |= before.Mode != after.Mode || after.Mode == Platform.WorldObjectText.WorldObjectMode.Lines && before.Lines != after.Lines ||
                    after.Mode == Platform.WorldObjectText.WorldObjectMode.Characters && before.Characters != after.Characters;
            }
            objectSettings = value; if (changed) informationRevision++;
        }
        internal int Generation { get; private set; }
        internal int MeasurementCount { get; private set; }
        internal int FontMetricsGeneration { get; private set; }
        internal F5Rect Window { get; private set; }
        internal F5Rect Viewport { get; private set; }
        internal F5Rect ContentPanel { get; private set; }
        internal F5Rect Title { get { return new F5Rect(4, 4, 572, 30); } }
        internal F5Rect ThemePill { get { return new F5Rect(Window.Width - 152, 8, 138, 22); } }
        internal F5Rect TitleDivider { get { return new F5Rect(14, Title.Bottom + 4, 552, 1); } }
        internal F5Size TitleSize { get; private set; }
        internal float ContentHeight { get; private set; }
        internal IList<F5Element> Elements { get { return elements; } }
        internal float MaxScroll { get { return Math.Max(0, ContentHeight - Viewport.Height); } }
        internal void SetNotesContentHeight(float height) { if (page == 4) ContentHeight = Math.Max(0, height); }
        internal void SetItemsContentHeight(float height) { if (page == 0) ContentHeight = Math.Max(0, height); }
        private float itemsFooterStart = -1;
        internal void SetItemsFooterStart(float start)
        {
            if (page != 0) return;
            if (itemsFooterStart != start)
            {
                elements.Clear();
                float y = start;
                WeaponStats.WeaponStatsControls.AddItemsRows(elements, TextSize, ref y);
                ContentHeight = Math.Max(0, y - 6);
                itemsFooterStart = start;
                Generation++;
            }
        }
        private float miscFooterStart=-1;
        internal void SetMiscFooterStart(float start)
        {
            if(page!=1)return;
            if(miscFooterStart!=start || footerHiddenVisible!=hiddenVisible)
            {
                elements.Clear();float y=start;
                GuidanceControls.AddRows(elements,TextSize,ref y,1,hiddenVisible);
                JourneyControls.AddRows(elements,TextSize,ref y,hiddenVisible);
                WeaponStats.WeaponStatsControls.AddMiscRows(elements,TextSize,ref y);
                ContentHeight=Math.Max(0,y-6);miscFooterStart=start;footerHiddenVisible=hiddenVisible;builtHiddenVisible=hiddenVisible;Generation++;
            }
        }
        internal void SetRecoveryContentHeight(float height) { if (page==10 || page==1) ContentHeight=Math.Max(0,height); }
        internal bool FishingAttached {get;set;}
        internal void SetFishingContentHeight(float height){if(page==7)ContentHeight=Math.Max(0,height);}

        internal static F5Size WindowSize(float width, float height, float scale)
        {
            if (scale <= 0 || float.IsNaN(scale) || float.IsInfinity(scale) ||
                width / scale < 604 || height / scale < 220)
                throw new InvalidOperationException("F5 viewport is smaller than its readable window.");
            return new F5Size(580, Math.Min(740, height / scale - 24));
        }

        // Qualification changes affect both pages that own hidden names. A
        // stable qualification remains a cache hit even while the pointer moves.
        internal bool Matches(float width, float height, float scale, int currentPage)
        { return Generation > 0 && width == screenWidth && height == screenHeight && scale == uiScale && page == currentPage && (currentPage != 6 || builtBlueprintActive == blueprintActive && builtBlueprintOperation == blueprintOperation && builtBlueprintPreviewRevision == blueprintPreviewRevision && builtBlueprintAttached == BlueprintAttached && builtBlueprintLibraryVisible == blueprintLibraryVisible) && (currentPage != 11 || builtMovementMode == movementMode) && (currentPage != 1 && currentPage != 8 || builtHiddenVisible == hiddenVisible) && (currentPage != 8 || builtObservationRevision == observationRevision) && (currentPage != 9 || builtInformationRevision == informationRevision) && (currentPage != 2 || builtLandmarkReading == LandmarkReading && builtDeathRevision == deathRevision && builtAnnouncementWidth == announcementWidth) && (currentPage != 5 || builtAboutRevision == About.Revision); }

        internal void Ensure(float width, float height, float scale, int currentPage,
            object font, Func<string, F5Size> measureText)
        {
            if (font == null || measureText == null || currentPage < 0 || currentPage >= Pages.Length)
                throw new ArgumentException("F5 layout inputs are unavailable.");
            bool metricsChanged = false;
            // A replaced font is remeasured; equal metrics preserve the existing hit geometry.
            if (!ReferenceEquals(fontIdentity, font))
            {
                measure = measureText;
                var keys = new List<string>(textSizes.Keys);
                foreach (string key in keys)
                {
                    F5Size old = textSizes[key];
                    F5Size value = MeasureChecked(key);
                    textSizes[key] = value;
                    metricsChanged |= old.Width != value.Width || old.Height != value.Height ||
                        old.OffsetX != value.OffsetX || old.OffsetY != value.OffsetY;
                }
                fontIdentity = font;
                if (currentPage == 2 || currentPage == 5) metricsChanged = true;
                if (currentPage == 9)
                    for (int i = 1; i < 3; i++)
                    { var mode = objectSettings.Style((Platform.WorldObjectText.WorldObjectKind)i).Mode;
                        if (mode == Platform.WorldObjectText.WorldObjectMode.Lines || mode == Platform.WorldObjectText.WorldObjectMode.Characters) metricsChanged = true; }
                if (metricsChanged || Generation == 0) FontMetricsGeneration++;
            }
            if (Matches(width, height, scale, currentPage) && !metricsChanged) return;
            decorationScale = scale;
            F5Size size = WindowSize(width, height, scale);
            Window = new F5Rect(0, 0, size.Width, size.Height);
            ContentPanel = new F5Rect(12, 131, 556, size.Height - 143);
            Viewport = new F5Rect(20, 139, 522, size.Height - 159);
            TitleSize = TextSize(DisplayTitle, 0.75f);
            if (TitleSize.Height > Title.Height - 2) throw new InvalidOperationException("F5 title font exceeds the approved title bar.");
            for (int i = 0; i < Pages.Length; i++)
            {
                navSizes[i] = TextSize(Pages[i], 0.75f);
                if (navSizes[i].Width + 23 > Navigation(i).Width - 8 || navSizes[i].Height > 28)
                    throw new InvalidOperationException("F5 navigation font exceeds readable bounds.");
                NavigationUnderline(i); // Validate text clearance before drawing.
            }
            elements.Clear();
            miscFooterStart=-1;
            itemsFooterStart = -1;
            float y = 0;
            if (currentPage == 9) BuildInformation(ref y);
            else if (currentPage == 5) About.Build(elements, DynamicTextSize, Viewport.Height, ref y);
            else if (currentPage == 6 && BlueprintAttached && !blueprintLibraryVisible)
            {
                BlueprintControls.AddRows(elements, TextSize, ref y, blueprintActive, blueprintOperation);
                WeaponStats.WeaponStatsControls.AddBlueprintRows(elements, TextSize, ref y);
            }
            else if (currentPage == 7 && !FishingAttached) BuildFishing(ref y);
            else if (currentPage == 8)
            {
                CombatObservationControls.AddRows(elements,TextSize,observation,ref y);
                CombatExperimentControls.AddRows(elements,TextSize,ref y,hiddenVisible);
                WeaponStats.WeaponStatsControls.AddCombatRows(elements,TextSize,ref y);CombatControls.AddRows(elements,TextSize,ref y,0,7);GuidanceControls.AddRows(elements,TextSize,ref y,8);CombatControls.AddRows(elements,TextSize,ref y,7,CombatControls.Names.Length-7);
            }
            else if (currentPage == 1 || currentPage == 2) GuidanceControls.AddRows(elements, TextSize, ref y, currentPage, hiddenVisible);
            if (currentPage == 1) JourneyControls.AddRows(elements, TextSize, ref y, hiddenVisible);
            if (currentPage == 1) WeaponStats.WeaponStatsControls.AddMiscRows(elements, TextSize, ref y);
            if (currentPage == 2) DeathControls.AddRows(elements, DynamicTextSize, ref y, deathCount, worldDays);
            if (currentPage == 2) ViewControls.AddRows(elements, TextSize, ref y);
            if (currentPage == 2) MapControls.AddRows(elements, TextSize, ref y, LandmarkReading);
            if (currentPage == 2) FootprintControls.AddRows(elements, TextSize, ref y);
            if (currentPage == 2) AnnouncementControls.AddRows(elements, TextSize, ref y, announcementWidth);
            if (currentPage == 2) WeaponStats.WeaponStatsControls.AddMapRows(elements, TextSize, ref y);
            if (currentPage == 11 && MovementAttached) MovementControls.AddRows(elements, TextSize, ref y, movementMode);
            builtMovementMode = movementMode;
            // Capture XOR edits do not affect these rows. The editor source and
            // preview revision retire held confirmation targets before release.
            builtBlueprintActive = blueprintActive;
            builtBlueprintOperation = blueprintOperation;
            builtBlueprintPreviewRevision = blueprintPreviewRevision;
            builtBlueprintAttached = BlueprintAttached;
            builtBlueprintLibraryVisible = blueprintLibraryVisible;
            ContentHeight = Math.Max(0, y - 6);
            screenWidth = width; screenHeight = height; uiScale = scale; page = currentPage;
            builtInformationRevision = informationRevision;
            builtDeathRevision = deathRevision; builtAnnouncementWidth = announcementWidth;
            builtLandmarkReading = LandmarkReading;
            builtAboutRevision = About.Revision;
            builtHiddenVisible = hiddenVisible;
            builtObservationRevision=observationRevision;
            Generation++;
        }

        internal F5Rect Navigation(int index)
        { return new F5Rect(12 + index % 6 * (560f / 6), 46 + index / 6 * 40, 560f / 6 - 4, 32); }
        internal F5Size NavigationSize(int index) { return navSizes[index]; }
        internal F5Rect NavigationIcon(int index)
        {
            F5Rect nav = Navigation(index);
            return new F5Rect(nav.X + (nav.Width - navSizes[index].Width - 23) / 2, nav.Y + (nav.Height - 18) / 2, 18, 18);
        }
        internal F5Rect NavigationLabel(int index)
        {
            F5Rect icon = NavigationIcon(index), nav = Navigation(index);
            return new F5Rect(icon.Right + 5, LabelTop(nav, navSizes[index].Height, decorationScale),
                navSizes[index].Width, navSizes[index].Height);
        }
        internal F5Rect NavigationUnderline(int index)
        { return NavigationUnderline(index, Microsoft.Xna.Framework.Matrix.CreateScale(decorationScale), 0, 0); }
        internal F5Rect NavigationUnderline(int index, Microsoft.Xna.Framework.Matrix matrix, float x, float y)
        {
            F5Rect nav = Navigation(index).Offset(x, y), label = NavigationLabel(index).Offset(x, y);
            return ShortUnderline(nav, NavigationIcon(index).Width + 5 + label.Width, label.Bottom, matrix);
        }
        private float decorationScale = 1;
        // The user slider starts at 0.50. Reserve the two device rows plus one
        // device row of ceil slack, the glyph gap and the inner bottom margin.
        // This only moves a label when centering cannot leave that space.
        private static float LabelTop(F5Rect surface, float height, float scale)
        {
            float y = Math.Min(surface.Y + (surface.Height - height) / 2,
                surface.Bottom - height - (2.5f + 3 / scale));
            // Action-only compact buttons can use the ordinary top inset. A
            // selected control still validates its real remaining line space.
            return Math.Max(surface.Y + 1, y);
        }
        // The caller owns the entire hit box. Scale the solitary X with a
        // compact skin, using raw unscaled glyph bounds and this pass's outline.
        internal static F5Element CloseButton(F5Rect rect, F5Size glyph, bool scaledOutline = false)
        {
            float side = Math.Min(rect.Width, rect.Height);
            float scale = .7f * Math.Min(1, side / 32);
            float room = side - 8 - (scaledOutline ? 0 : 4);
            scale = Math.Min(scale, room / Math.Max(1, Math.Max(glyph.Width, glyph.Height) + (scaledOutline ? 2 : 0)));
            float edge = scaledOutline ? scale : 2;
            var size = new F5Size(glyph.Width * scale + 2 * edge, glyph.Height * scale + 2 * edge,
                glyph.OffsetX * scale - edge, glyph.OffsetY * scale - edge);
            return new F5Element(F5ElementKind.Button, rect, "X", size, scale, F5Command.None);
        }
        internal static F5Rect ButtonSurface(F5Element element)
        {
            // The lock skin and its underline span both adjacent hit regions.
            // Its label remains centered in the text region alone, so the
            // keyboard stays on the same column as the public row above.
            float inset = Math.Min(1, Math.Max(0, (element.Rect.Height - element.TextSize.Height - 12) / 2));
            float width = element.Rect.Width + (element.Command == F5Command.ObservationAimLock ? F5RowLayout.HotkeySlotWidth : 0);
            return new F5Rect(element.Rect.X, element.Rect.Y + inset, width, element.Rect.Height - 2 * inset);
        }
        internal static F5Rect ButtonLabel(F5Element element, float scale = 1)
        {
            F5Rect surface = ButtonSurface(element);
            return new F5Rect(surface.X + (element.Rect.Width - element.TextSize.Width) / 2,
                LabelTop(surface, element.TextSize.Height, scale), element.TextSize.Width, element.TextSize.Height);
        }
        internal static F5Rect ButtonUnderline(F5Element element)
        { return ButtonUnderline(element, Microsoft.Xna.Framework.Matrix.Identity); }
        internal static F5Rect ButtonUnderline(F5Element element, Microsoft.Xna.Framework.Matrix matrix, float x = 0, float y = 0)
        {
            var surface = ButtonSurface(element).Offset(x, y);
            float contentWidth = element.Command == F5Command.ObservationAimLock ? surface.Width : element.TextSize.Width;
            return ShortUnderline(surface, contentWidth, ButtonLabel(element, matrix.M22).Bottom + y, matrix);
        }
        internal static F5Rect ItemUnderline(F5Rect rect, Microsoft.Xna.Framework.Matrix matrix)
        {
            // ItemButton insets the borrowed skin by two units. Use the same
            // bottom edge even for compact cards so icon animation cannot move it.
            var surface = new F5Rect(rect.X, rect.Y, rect.Width, rect.Height - 2);
            return ShortUnderline(surface, rect.Width, rect.Y, matrix);
        }
        internal static F5Rect LabelUnderline(F5Rect label, Microsoft.Xna.Framework.Matrix matrix)
        {
            // A fish name follows its icon. Its outlined text, not the entire
            // card, owns the selection line and the half-unit gap above it.
            double left = Math.Ceiling(label.X * (double)matrix.M11 + matrix.M41);
            double right = Math.Floor(label.Right * (double)matrix.M11 + matrix.M41);
            double top = Math.Ceiling((label.Bottom + .5) * matrix.M22 + matrix.M42);
            return new F5Rect((float)((left - matrix.M41) / matrix.M11), (float)((top - matrix.M42) / matrix.M22),
                (float)(Math.Max(0, right - left) / matrix.M11), 2 / matrix.M22);
        }
        private static F5Rect ShortUnderline(F5Rect surface, float contentWidth, float textBottom, Microsoft.Xna.Framework.Matrix matrix)
        {
            // Ten-unit side clearance stays away from the visible rounded
            // corners of the existing ten-unit slices, not merely the hitbox.
            float width = Math.Min(contentWidth + 4, Math.Max(0, surface.Width - 20));
            // Main.UIScaleMatrix is axis-aligned scale/translation. Snap in the
            // actual batch's device domain, then divide back into that batch;
            // neither Windows DPI nor the logical size defines line thickness.
            double sx = matrix.M11, sy = matrix.M22, tx = matrix.M41, ty = matrix.M42;
            double left = Math.Ceiling((surface.X + 10) * sx + tx);
            double right = Math.Floor((surface.Right - 10) * sx + tx);
            double top = Math.Floor((surface.Bottom - 2) * sy + ty) - 2;
            if (top < Math.Ceiling((textBottom + 0.5) * sy + ty))
                throw new InvalidOperationException("F5 text leaves no safe space for its state underline.");
            double pixels = Math.Max(0, Math.Min(right - left, Math.Round(width * sx)));
            double start = Math.Max(left, Math.Min(right - pixels,
                Math.Round((surface.X + surface.Width / 2) * sx + tx - pixels / 2)));
            return new F5Rect((float)((start - tx) / sx), (float)((top - ty) / sy),
                (float)(pixels / sx), (float)(2 / sy));
        }
        internal static bool IsSelected(F5Element element, bool biomeEnabled, bool biomeFailed)
        { return !biomeFailed && (biomeEnabled ? element.Command == F5Command.EnableBiome : element.Command == F5Command.DisableBiome); }
        internal F5Rect ScrollTrack { get { return new F5Rect(550, 139, 10, Viewport.Height); } }
        internal F5Rect ScrollTrackVisual { get { return new F5Rect(553, 139, 4, Viewport.Height); } }
        internal F5Rect ScrollThumbVisual(float scroll)
        { F5Rect thumb = ScrollThumb(scroll); return new F5Rect(552, thumb.Y, 6, thumb.Height); }
        internal F5Rect ScrollThumb(float scroll)
        {
            float height = MaxScroll <= 0 ? Viewport.Height : Math.Max(24, Viewport.Height * Viewport.Height / ContentHeight);
            float y = MaxScroll <= 0 ? 0 : Math.Max(0, Math.Min(MaxScroll, scroll)) / MaxScroll * (Viewport.Height - height);
            return new F5Rect(550, 139 + y, 10, height);
        }

        private void BuildInformation(ref float y)
        {
            EntityLabelControls.AddRows(elements, TextSize, ref y);
            string[] names = { "敌怪显名", "动物显名", "NPC显名", "宝箱显名", "牌子显示", "墓碑显示",
                "显示生命水晶", "显示魔力水晶", "显示碎岩龟", "显示生命果", "显示龙蛋", "调整信息窗位置",
                "群系显示", "世界感染", "幸运值", "完整鱼获", "过滤鱼获", "渔夫任务" };
            for (int i = 3; i < names.Length; i++)
            {
                if (i <= 5) { WorldObjectControls.AddRow(elements, TextSize, DynamicTextSize, ref y, objectSettings.Style((Platform.WorldObjectText.WorldObjectKind)(i - 3))); continue; }
                if (i >= 6 && i <= 10)
                {
                    var kind = i == 6 ? Platform.WorldTargets.WorldTargetKind.LifeCrystal : i == 7 ? Platform.WorldTargets.WorldTargetKind.ManaCrystal :
                        i == 8 ? Platform.WorldTargets.WorldTargetKind.SleepingDigtoise : i == 9 ? Platform.WorldTargets.WorldTargetKind.LifeFruit : Platform.WorldTargets.WorldTargetKind.ChilletEgg;
                    WorldTargetControls.AddRow(elements, TextSize, ref y, kind); continue;
                }
                if (names[i] == "调整信息窗位置")
                {
                    elements.Add(new F5Element(F5ElementKind.Divider, new F5Rect(12, y + 3, 498, 1),
                        null, default(F5Size), 0, F5Command.None));
                    y += 12;
                }
                if (i >= 11)
                {
                    Platform.Information.InformationKind? kind = i == 11 ? (Platform.Information.InformationKind?)null :
                        i == 12 ? Platform.Information.InformationKind.Biome : i == 13 ? Platform.Information.InformationKind.Infection :
                        i == 14 ? Platform.Information.InformationKind.Luck : i==15?Platform.Information.InformationKind.FullFish:
                        i==16?Platform.Information.InformationKind.FilteredFish:Platform.Information.InformationKind.Angler;
                    Information.InformationControls.AddRow(elements, TextSize, ref y, kind); continue;
                }
            }
            elements.Add(new F5Element(F5ElementKind.Divider, new F5Rect(12, y + 3, 498, 1),
                null, default(F5Size), 0, F5Command.None));
            y += 12;
            WeaponStats.WeaponStatsControls.AddInformationRows(elements, TextSize, ref y);
        }

        private void BuildFishing(ref float y)
        {
            string[] names = { "自动钓鱼", "自动换装", "自动配装", "自动存放鱼", "切杆跳过", "快捷改名" };
            foreach (string name in names)
                Row(ref y, 0, 522, name, name == "快捷改名" ? new[] { null, "快捷改名" } :
                    name == "自动存放鱼" ? new[] { "所有", "任务鱼", "关闭", "键" } : new[] { "开启", "关闭", "键" }, false);
            float top = y, left = y + 8, right = y + 8;
            int leftPanel = elements.Count;
            Panel(new F5Rect(0, top, 364, 0));
            Row(ref left, 8, 348, "过滤名单", new string[0], false);
            Buttons(ref left, 8, 348, new[] { "精确匹配", "关键词" }, false);
            Buttons(ref left, 8, 348, new[] { "添加当前", "+", "清空", "保存预设", "预设列表" }, false);
            int rightPanel = elements.Count;
            Panel(new F5Rect(380, top, 142, 0));
            Row(ref right, 388, 126, "过滤模式", new string[0], false);
            Buttons(ref right, 388, 126, new[] { "关闭过滤" }, false);
            right += 12;
            Row(ref right, 388, 126, "特殊过滤", new string[0], false);
            foreach (string name in new[] { "匣子", "怪物", "任务鱼" })
                Row(ref right, 388, 126, name, new string[0], false);
            float blockHeight = Math.Max(left, right) - top + 8;
            elements[leftPanel] = new F5Element(F5ElementKind.Panel, new F5Rect(0, top, 364, blockHeight), null, default(F5Size), 0, F5Command.None);
            elements[rightPanel] = new F5Element(F5ElementKind.Panel, new F5Rect(380, top, 142, blockHeight), null, default(F5Size), 0, F5Command.None);
            y = top + blockHeight + 6;
        }

        private void Row(ref float y, float x, float width, string label, string[] actions, bool biome)
        { new F5RowLayout(elements, TextSize).Row(ref y, x, width, label, actions, biome ? (Func<string, F5Command>)BiomeCommand : null); }
        private void Buttons(ref float y, float x, float width, string[] labels, bool biome)
        { new F5RowLayout(elements, TextSize).Buttons(ref y, x, width, labels, biome ? (Func<string, F5Command>)BiomeCommand : null); }
        private static F5Command BiomeCommand(string label)
        { return label == "配置" ? F5Command.ConfigureBiome : label == "\u5f00\u542f" ? F5Command.EnableBiome : label == "关闭" ? F5Command.DisableBiome : F5Command.None; }
        private void Panel(F5Rect rect)
        { elements.Add(new F5Element(F5ElementKind.Panel, rect, null, default(F5Size), 0, F5Command.None)); }
        private void TextLines(string text, float x, ref float y, float width, float scale)
        { new F5RowLayout(elements, TextSize).TextLines(text, x, ref y, width, scale); }

        internal F5Size TextSize(string text, float scale)
        {
            F5Size size;
            if (!textSizes.TryGetValue(text, out size))
            {
                if (textSizes.Count >= 1024) throw new InvalidOperationException("F5 fixed-text cache exceeded its bound.");
                size = MeasureChecked(text);
                textSizes.Add(text, size);
            }
            // Terraria's four-way border is +/- 2 logical units at every font scale.
            return new F5Size(size.Width * scale + 4, size.Height * scale + 4,
                size.OffsetX * scale - 2, size.OffsetY * scale - 2);
        }

        // Dynamic pages own their rebuilt layout. Their names and wrapping
        // prefixes must never populate the bounded lifetime fixed-label cache.
        internal F5Size DynamicTextSize(string text, float scale)
        { var size = MeasureChecked(text); return new F5Size(size.Width * scale + 4, size.Height * scale + 4, size.OffsetX * scale - 2, size.OffsetY * scale - 2); }

        private F5Size MeasureChecked(string text)
        {
            F5Size size = measure(text);
            MeasurementCount++;
            if (size.Width < 0 || size.Height <= 0 || float.IsNaN(size.Width) || float.IsInfinity(size.Width) ||
                float.IsNaN(size.Height) || float.IsInfinity(size.Height) || float.IsNaN(size.OffsetX) ||
                float.IsInfinity(size.OffsetX) || float.IsNaN(size.OffsetY) || float.IsInfinity(size.OffsetY))
                throw new InvalidOperationException("F5 font returned invalid metrics.");
            return size;
        }
    }
}
