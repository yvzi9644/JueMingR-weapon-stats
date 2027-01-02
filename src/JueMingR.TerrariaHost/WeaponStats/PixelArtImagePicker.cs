using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using JueMingR.Features.WeaponStats;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ReLogic.Content;
using Terraria;
using Terraria.GameContent;
using Terraria.ID;
using Terraria.Map;

namespace JueMingR.TerrariaHost.WeaponStats
{
    // Non-blocking native Windows FileOpenDialog for picking local PNG/JPG/GIF images.
    // Zero WinForms/System.Drawing dependency; runs COM modal on a dedicated STA thread.
    internal sealed class PixelArtImagePicker
    {
        private const int CancelledHr = unchecked((int)0x800704C7);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct ComFilter
        {
            [MarshalAs(UnmanagedType.LPWStr)] internal string Name;
            [MarshalAs(UnmanagedType.LPWStr)] internal string Pattern;
        }

        [ComImport, Guid("42f85136-db7e-439c-85f1-e4075d135fc8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IFileDialog
        {
            [PreserveSig] int Show(IntPtr owner);
            void SetFileTypes(uint count, [In, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] ComFilter[] filters);
            void SetFileTypeIndex(uint index);
            void GetFileTypeIndex(out uint index);
            void Advise(IntPtr events, out uint cookie);
            void Unadvise(uint cookie);
            void SetOptions(uint options);
            void GetOptions(out uint options);
            void SetDefaultFolder(IShellItem item);
            void SetFolder(IShellItem item);
            void GetFolder(out IShellItem item);
            void GetCurrentSelection(out IShellItem item);
            void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string name);
            void GetFileName(out IntPtr name);
            void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
            void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string label);
            void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string label);
            void GetResult(out IShellItem item);
            void AddPlace(IShellItem item, uint location);
            void SetDefaultExtension([MarshalAs(UnmanagedType.LPWStr)] string extension);
            void Close(int result);
            void SetClientGuid(ref Guid guid);
            void ClearClientData();
            void SetFilter(IntPtr filter);
        }

        [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellItem
        {
            void BindToHandler(IntPtr context, ref Guid handler, ref Guid iid, out IntPtr value);
            void GetParent(out IShellItem parent);
            void GetDisplayName(uint kind, out IntPtr name);
            void GetAttributes(uint mask, out uint attributes);
            void Compare(IShellItem other, uint hint, out int order);
        }

        [DllImport("ole32.dll")]
        private static extern int CoInitializeEx(IntPtr reserved, uint coInit);

        [DllImport("ole32.dll")]
        private static extern void CoUninitialize();

        private readonly object gate = new object();
        private bool busy;
        private bool hasResult;
        private string selectedPath;
        private string errorMessage;

        internal bool IsBusy { get { lock (gate) return busy; } }

        internal bool TryShow(IntPtr ownerWindow)
        {
            lock (gate)
            {
                if (busy) return false;
                busy = true;
                hasResult = false;
                selectedPath = null;
                errorMessage = null;
            }

            try
            {
                var thread = new Thread(() => RunDialog(ownerWindow))
                {
                    IsBackground = true,
                    Name = "JueMingR.PixelArtImagePicker"
                };
                thread.SetApartmentState(ApartmentState.STA);
                thread.Start();
                return true;
            }
            catch (Exception ex)
            {
                lock (gate)
                {
                    busy = false;
                    hasResult = true;
                    selectedPath = null;
                    errorMessage = "无法打开文件选择窗口：" + ex.Message;
                }
                return false;
            }
        }

        internal bool TryTakeResult(out string path, out string error)
        {
            lock (gate)
            {
                if (!hasResult)
                {
                    path = null;
                    error = null;
                    return false;
                }
                path = selectedPath;
                error = errorMessage;
                hasResult = false;
                selectedPath = null;
                errorMessage = null;
                return true;
            }
        }

        private void RunDialog(IntPtr ownerWindow)
        {
            IFileDialog dialog = null;
            IShellItem item = null;
            bool initialized = false;
            string outPath = null;
            string outErr = null;
            try
            {
                int hr = CoInitializeEx(IntPtr.Zero, 0x2u | 0x4u);
                if (hr < 0) Marshal.ThrowExceptionForHR(hr);
                initialized = true;

                Guid clsid = new Guid("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7"); // FileOpenDialog
                dialog = (IFileDialog)Activator.CreateInstance(Type.GetTypeFromCLSID(clsid, true));

                uint options;
                dialog.GetOptions(out options);
                // FOS_FORCEFILESYSTEM | FOS_PATHMUSTEXIST | FOS_FILEMUSTEXIST | FOS_NOCHANGEDIR | FOS_DONTADDTORECENT
                options |= 0x40u | 0x800u | 0x1000u | 0x8u | 0x02000000u;
                options &= ~(0x200u | 0x20u);
                dialog.SetOptions(options);

                ComFilter[] filters =
                {
                    new ComFilter { Name = "图片文件 (*.png;*.jpg;*.jpeg;*.gif)", Pattern = "*.png;*.jpg;*.jpeg;*.gif" },
                    new ComFilter { Name = "所有文件 (*.*)", Pattern = "*.*" }
                };
                dialog.SetFileTypes((uint)filters.Length, filters);
                dialog.SetFileTypeIndex(1);
                dialog.SetTitle("选择要转换为像素画蓝图的图片");

                int show = dialog.Show(ownerWindow);
                if (show == 0)
                {
                    dialog.GetResult(out item);
                    if (item != null)
                    {
                        IntPtr ptr = IntPtr.Zero;
                        try
                        {
                            item.GetDisplayName(0x80058000u, out ptr);
                            outPath = Marshal.PtrToStringUni(ptr);
                        }
                        finally
                        {
                            if (ptr != IntPtr.Zero) Marshal.FreeCoTaskMem(ptr);
                        }
                    }
                    if (string.IsNullOrWhiteSpace(outPath) || !File.Exists(outPath))
                    {
                        outPath = null;
                        outErr = "未选择有效的本地图片文件";
                    }
                }
                else if (show != CancelledHr && show < 0)
                {
                    outErr = "文件选择对话框打开失败";
                }
            }
            catch (Exception ex)
            {
                outPath = null;
                outErr = "打开图片对话框异常：" + ex.Message;
            }
            finally
            {
                if (item != null && Marshal.IsComObject(item)) Marshal.FinalReleaseComObject(item);
                if (dialog != null && Marshal.IsComObject(dialog)) Marshal.FinalReleaseComObject(dialog);
                if (initialized) CoUninitialize();
                lock (gate)
                {
                    busy = false;
                    selectedPath = outPath;
                    errorMessage = outErr;
                    hasResult = true;
                }
            }
        }
    }

    // Runtime palette builder sampling verified Terraria 1.4.6.2 solid tiles, walls,
    // and WorldGen.paintColor across either real textures or MapHelper color lookups.
    internal static class PixelArtTerrariaPalette
    {
        private struct CarrierSpec
        {
            internal readonly ushort Id;
            internal readonly string Name;
            internal readonly bool EasyCommon;
            internal readonly bool Curated;
            internal readonly PixelArtProgressionEra Era;

            internal CarrierSpec(
                ushort id,
                string name,
                bool easyCommon,
                PixelArtProgressionEra era = PixelArtProgressionEra.PreBoss,
                bool curated = true)
            {
                Id = id;
                Name = name;
                EasyCommon = easyCommon;
                Era = era;
                Curated = curated;
            }
        }

        private struct CachedTextureSample
        {
            internal Color Color;
            internal float OpaqueRatio;
        }

        private static readonly CarrierSpec[] TileSpecs =
        {
            new CarrierSpec(TileID.SnowBlock, "雪块", true, PixelArtProgressionEra.PreBoss),
            new CarrierSpec(TileID.Cloud, "云块", true, PixelArtProgressionEra.PreBoss),
            new CarrierSpec(TileID.MarbleBlock, "大理石块", true, PixelArtProgressionEra.PreBoss),
            new CarrierSpec(TileID.GraniteBlock, "花岗岩块", true, PixelArtProgressionEra.PreBoss),
            new CarrierSpec(TileID.Stone, "石块", true, PixelArtProgressionEra.PreBoss),
            new CarrierSpec(TileID.GrayBrick, "灰砖", true, PixelArtProgressionEra.PreBoss),
            new CarrierSpec(TileID.WoodBlock, "木材", true, PixelArtProgressionEra.PreBoss),
            new CarrierSpec(TileID.BorealWood, "针叶木", true, PixelArtProgressionEra.PreBoss),
            new CarrierSpec(TileID.PalmWood, "棕榈木", true, PixelArtProgressionEra.PreBoss),
            new CarrierSpec(TileID.Ebonwood, "乌木", true, PixelArtProgressionEra.PreHardmode),
            new CarrierSpec(TileID.Shadewood, "暗影木", true, PixelArtProgressionEra.PreHardmode),
            new CarrierSpec(TileID.Pearlwood, "珍珠木", true, PixelArtProgressionEra.EarlyHardmode),
            new CarrierSpec(TileID.DynastyWood, "王朝木", true, PixelArtProgressionEra.PreBoss),
            new CarrierSpec(TileID.Obsidian, "黑曜石", true, PixelArtProgressionEra.PreBoss),
            new CarrierSpec(TileID.SmoothSandstone, "光面沙岩", true, PixelArtProgressionEra.PreBoss),
            new CarrierSpec(TileID.Asphalt, "沥青块", true, PixelArtProgressionEra.PostMech),
            new CarrierSpec(TileID.PumpkinBlock, "南瓜", false, PixelArtProgressionEra.PreHardmode),
            new CarrierSpec(TileID.SlimeBlock, "史莱姆块", false, PixelArtProgressionEra.PreHardmode),
            new CarrierSpec(TileID.HoneyBlock, "蜂蜜块", false, PixelArtProgressionEra.PreHardmode),
            new CarrierSpec(TileID.MushroomBlock, "发光蘑菇", false, PixelArtProgressionEra.PreBoss),
            new CarrierSpec(TileID.Sunplate, "日盘块", false, PixelArtProgressionEra.PreBoss),
            new CarrierSpec(TileID.GoldBrick, "金砖", false, PixelArtProgressionEra.PreBoss),
            new CarrierSpec(TileID.PlatinumBrick, "铂金砖", false, PixelArtProgressionEra.PreBoss),
            new CarrierSpec(TileID.CopperBrick, "铜砖", false, PixelArtProgressionEra.PreBoss),
            new CarrierSpec(TileID.DiamondGemspark, "钻石晶莹宝石块", false, PixelArtProgressionEra.PreBoss),
            new CarrierSpec(TileID.RubyGemspark, "红玉晶莹宝石块", false, PixelArtProgressionEra.PreBoss),
            new CarrierSpec(TileID.SapphireGemspark, "蓝玉晶莹宝石块", false, PixelArtProgressionEra.PreBoss),
            new CarrierSpec(TileID.EmeraldGemspark, "翡翠晶莹宝石块", false, PixelArtProgressionEra.PreBoss),
            new CarrierSpec(TileID.TopazGemspark, "黄玉晶莹宝石块", false, PixelArtProgressionEra.PreBoss),
            new CarrierSpec(TileID.AmethystGemspark, "紫晶晶莹宝石块", false, PixelArtProgressionEra.PreBoss),
            new CarrierSpec(TileID.AmberGemspark, "琥珀晶莹宝石块", false, PixelArtProgressionEra.PreBoss),
            new CarrierSpec(TileID.TeamBlockRed, "红团队块", false, PixelArtProgressionEra.PreBoss),
            new CarrierSpec(TileID.TeamBlockGreen, "绿团队块", false, PixelArtProgressionEra.PreBoss),
            new CarrierSpec(TileID.TeamBlockBlue, "蓝团队块", false, PixelArtProgressionEra.PreBoss),
            new CarrierSpec(TileID.TeamBlockYellow, "黄团队块", false, PixelArtProgressionEra.PreBoss),
            new CarrierSpec(TileID.TeamBlockPink, "粉团队块", false, PixelArtProgressionEra.PreBoss),
            new CarrierSpec(TileID.TeamBlockWhite, "白团队块", false, PixelArtProgressionEra.PreBoss),
            new CarrierSpec(TileID.SillyBalloonPink, "粉彩球块", false, PixelArtProgressionEra.PreBoss),
            new CarrierSpec(TileID.SillyBalloonPurple, "紫彩球块", false, PixelArtProgressionEra.PreBoss),
            new CarrierSpec(TileID.SillyBalloonGreen, "绿彩球块", false, PixelArtProgressionEra.PreBoss)
        };

        private static readonly CarrierSpec[] WallSpecs =
        {
            new CarrierSpec(WallID.WhiteDynasty, "白王朝墙", true, PixelArtProgressionEra.PreBoss),
            new CarrierSpec(WallID.BlueDynasty, "蓝王朝墙", true, PixelArtProgressionEra.PreBoss),
            new CarrierSpec(WallID.Cloud, "云墙", true, PixelArtProgressionEra.PreBoss),
            new CarrierSpec(WallID.MarbleBlock, "大理石墙", true, PixelArtProgressionEra.PreBoss),
            new CarrierSpec(WallID.GraniteBlock, "花岗岩墙", true, PixelArtProgressionEra.PreBoss),
            new CarrierSpec(WallID.Stone, "石墙", true, PixelArtProgressionEra.PreBoss),
            new CarrierSpec(WallID.GrayBrick, "灰砖墙", true, PixelArtProgressionEra.PreBoss),
            new CarrierSpec(WallID.Wood, "木墙", true, PixelArtProgressionEra.PreBoss),
            new CarrierSpec(WallID.BorealWood, "针叶木墙", true, PixelArtProgressionEra.PreBoss),
            new CarrierSpec(WallID.PalmWood, "棕榈木墙", true, PixelArtProgressionEra.PreBoss),
            new CarrierSpec(WallID.Ebonwood, "乌木墙", true, PixelArtProgressionEra.PreHardmode),
            new CarrierSpec(WallID.Shadewood, "暗影木墙", true, PixelArtProgressionEra.PreHardmode),
            new CarrierSpec(WallID.Pearlwood, "珍珠木墙", true, PixelArtProgressionEra.EarlyHardmode),
            new CarrierSpec(WallID.SmoothSandstone, "光面沙岩墙", true, PixelArtProgressionEra.PreBoss),
            new CarrierSpec(WallID.Sail, "船帆墙", true, PixelArtProgressionEra.EarlyHardmode),
            new CarrierSpec(WallID.Mushroom, "蘑菇墙", false, PixelArtProgressionEra.PreBoss),
            new CarrierSpec(WallID.Pumpkin, "南瓜墙", false, PixelArtProgressionEra.PreHardmode),
            new CarrierSpec(WallID.Slime, "史莱姆墙", false, PixelArtProgressionEra.PreHardmode),
            new CarrierSpec(WallID.GoldBrick, "金砖墙", false, PixelArtProgressionEra.PreBoss),
            new CarrierSpec(WallID.PlatinumBrick, "铂金砖墙", false, PixelArtProgressionEra.PreBoss),
            new CarrierSpec(WallID.CopperBrick, "铜砖墙", false, PixelArtProgressionEra.PreBoss),
            new CarrierSpec(WallID.DiscWall, "飞盘墙", false, PixelArtProgressionEra.PreBoss),
            new CarrierSpec(WallID.RedStucco, "红泥灰墙", false, PixelArtProgressionEra.PreBoss),
            new CarrierSpec(WallID.YellowStucco, "黄泥灰墙", false, PixelArtProgressionEra.PreBoss),
            new CarrierSpec(WallID.GreenStucco, "绿泥灰墙", false, PixelArtProgressionEra.PreBoss),
            new CarrierSpec(WallID.DiamondGemspark, "钻石晶莹墙", false, PixelArtProgressionEra.PreBoss),
            new CarrierSpec(WallID.DiamondGemsparkOff, "暗钻石晶莹墙", false, PixelArtProgressionEra.PreBoss),
            new CarrierSpec(WallID.RubyGemspark, "红玉晶莹墙", false, PixelArtProgressionEra.PreBoss),
            new CarrierSpec(WallID.SapphireGemspark, "蓝玉晶莹墙", false, PixelArtProgressionEra.PreBoss),
            new CarrierSpec(WallID.EmeraldGemspark, "翡翠晶莹墙", false, PixelArtProgressionEra.PreBoss),
            new CarrierSpec(WallID.TopazGemspark, "黄玉晶莹墙", false, PixelArtProgressionEra.PreBoss),
            new CarrierSpec(WallID.AmethystGemspark, "紫晶晶莹墙", false, PixelArtProgressionEra.PreBoss),
            new CarrierSpec(WallID.AmberGemspark, "琥珀晶莹墙", false, PixelArtProgressionEra.PreBoss),
            new CarrierSpec(WallID.SillyBalloonPinkWall, "粉彩球墙", false, PixelArtProgressionEra.PreBoss),
            new CarrierSpec(WallID.SillyBalloonPurpleWall, "紫彩球墙", false, PixelArtProgressionEra.PreBoss),
            new CarrierSpec(WallID.SillyBalloonGreenWall, "绿彩球墙", false, PixelArtProgressionEra.PreBoss)
        };

        private static readonly string[] PaintNames =
        {
            "无漆",
            "红漆", "橙漆", "黄漆", "橙绿漆", "绿漆", "青漆", "青绿漆", "天蓝漆", "蓝漆", "紫漆", "蓝紫漆", "粉漆",
            "深红漆", "深橙漆", "深黄漆", "深橙绿漆", "深绿漆", "深青漆", "深青绿漆", "深天蓝漆", "深蓝漆", "深紫漆", "深蓝紫漆", "深粉漆",
            "黑漆", "白漆", "灰漆", "棕漆", "暗影漆", "反色漆"
        };

        private static readonly Dictionary<int, CachedTextureSample> TileTexColorCache = new Dictionary<int, CachedTextureSample>(256);
        private static readonly Dictionary<int, CachedTextureSample> WallTexColorCache = new Dictionary<int, CachedTextureSample>(256);
        private static readonly HashSet<int> FailedTileTexIds = new HashSet<int>();
        private static readonly HashSet<int> FailedWallTexIds = new HashSet<int>();
        private static readonly Dictionary<int, PixelArtPreparedPalette> PreparedPaletteCache = new Dictionary<int, PixelArtPreparedPalette>(8);
        private static readonly List<int> PreparedPaletteOrder = new List<int>(8);
        private static Color[] texSampleScratch = new Color[256];
        private const int MaxPreparedPaletteCache = 6;
        private static CarrierSpec[] dynamicTileSpecs;
        private static CarrierSpec[] dynamicWallSpecs;
        private static FieldInfo colorLookupField;
        private static bool colorLookupChecked;

        private static readonly HashSet<int> ExcludedTileIds = new HashSet<int>
        {
            TileID.Spikes,
            TileID.WoodenSpikes,
            TileID.Explosives,
            TileID.LandMine,
            TileID.Hellstone,
            TileID.Meteorite,
            TileID.BreakableIce,
            TileID.Cobweb,
            TileID.CrispyHoneyBlock,
            TileID.ConveyorBeltLeft,
            TileID.ConveyorBeltRight,
            TileID.ActiveStoneBlock,
            TileID.InactiveStoneBlock,
            TileID.Grate,
            TileID.GrateClosed,
            TileID.MagicalIceBlock,
            TileID.Bubble,
            TileID.EchoBlock,
            TileID.Traps
        };

        private static readonly Dictionary<int, PixelArtProgressionEra> TileEraOverrides = new Dictionary<int, PixelArtProgressionEra>
        {
            { TileID.LunarBrick, PixelArtProgressionEra.All },
            { TileID.LunarBlockSolar, PixelArtProgressionEra.All },
            { TileID.LunarBlockVortex, PixelArtProgressionEra.All },
            { TileID.LunarBlockNebula, PixelArtProgressionEra.All },
            { TileID.LunarBlockStardust, PixelArtProgressionEra.All },
            { TileID.Asphalt, PixelArtProgressionEra.PostMech },
            { TileID.Cog, PixelArtProgressionEra.PostMech },
            { TileID.ChlorophyteBrick, PixelArtProgressionEra.PostMech },
            { TileID.ShroomitePlating, PixelArtProgressionEra.PostPlantera },
            { TileID.SpookyWood, PixelArtProgressionEra.PostPlantera },
            { TileID.LihzahrdBrick, PixelArtProgressionEra.All },
            { TileID.MartianConduitPlating, PixelArtProgressionEra.All },
            { TileID.Pearlwood, PixelArtProgressionEra.EarlyHardmode },
            { TileID.Pearlstone, PixelArtProgressionEra.EarlyHardmode },
            { TileID.PearlstoneBrick, PixelArtProgressionEra.EarlyHardmode },
            { TileID.CrystalBlock, PixelArtProgressionEra.EarlyHardmode },
            { TileID.CobaltBrick, PixelArtProgressionEra.EarlyHardmode },
            { TileID.PalladiumColumn, PixelArtProgressionEra.EarlyHardmode },
            { TileID.MythrilBrick, PixelArtProgressionEra.EarlyHardmode },
            { TileID.BubblegumBlock, PixelArtProgressionEra.EarlyHardmode },
            { TileID.AdamantiteBeam, PixelArtProgressionEra.EarlyHardmode },
            { TileID.Titanstone, PixelArtProgressionEra.EarlyHardmode },
            { TileID.FleshBlock, PixelArtProgressionEra.EarlyHardmode },
            { TileID.LesionBlock, PixelArtProgressionEra.EarlyHardmode },
            { TileID.Confetti, PixelArtProgressionEra.EarlyHardmode },
            { TileID.ConfettiBlack, PixelArtProgressionEra.EarlyHardmode },
            { TileID.RainbowBrick, PixelArtProgressionEra.EarlyHardmode },
            { TileID.FrozenSlimeBlock, PixelArtProgressionEra.EarlyHardmode },
            { TileID.PinkSlimeBlock, PixelArtProgressionEra.EarlyHardmode },
            { TileID.BlueDungeonBrick, PixelArtProgressionEra.PreHardmode },
            { TileID.GreenDungeonBrick, PixelArtProgressionEra.PreHardmode },
            { TileID.PinkDungeonBrick, PixelArtProgressionEra.PreHardmode },
            { TileID.ObsidianBrick, PixelArtProgressionEra.PreHardmode },
            { TileID.HellstoneBrick, PixelArtProgressionEra.PreHardmode },
            { TileID.MeteoriteBrick, PixelArtProgressionEra.PreHardmode },
            { TileID.Ebonwood, PixelArtProgressionEra.PreHardmode },
            { TileID.Shadewood, PixelArtProgressionEra.PreHardmode },
            { TileID.EbonstoneBrick, PixelArtProgressionEra.PreHardmode },
            { TileID.CrimtaneBrick, PixelArtProgressionEra.PreHardmode },
            { TileID.DemoniteBrick, PixelArtProgressionEra.PreHardmode },
            { TileID.Hive, PixelArtProgressionEra.PreHardmode },
            { TileID.SlimeBlock, PixelArtProgressionEra.PreHardmode },
            { TileID.BoneBlock, PixelArtProgressionEra.PreHardmode },
            { TileID.PumpkinBlock, PixelArtProgressionEra.PreHardmode },
            { TileID.HoneyBlock, PixelArtProgressionEra.PreHardmode }
        };

        private static readonly Dictionary<int, PixelArtProgressionEra> WallEraOverrides = new Dictionary<int, PixelArtProgressionEra>
        {
            { WallID.LunarBrickWall, PixelArtProgressionEra.All },
            { WallID.LunarRustBrickWall, PixelArtProgressionEra.All },
            { WallID.SpookyWood, PixelArtProgressionEra.PostPlantera },
            { WallID.ShroomitePlating, PixelArtProgressionEra.PostPlantera },
            { WallID.LihzahrdBrick, PixelArtProgressionEra.All },
            { WallID.MartianConduit, PixelArtProgressionEra.All },
            { WallID.ChlorophyteBrick, PixelArtProgressionEra.PostMech },
            { WallID.CogWall, PixelArtProgressionEra.PostMech },
            { WallID.Sail, PixelArtProgressionEra.EarlyHardmode },
            { WallID.Pearlwood, PixelArtProgressionEra.EarlyHardmode },
            { WallID.PearlstoneBrick, PixelArtProgressionEra.EarlyHardmode },
            { WallID.CobaltBrick, PixelArtProgressionEra.EarlyHardmode },
            { WallID.MythrilBrick, PixelArtProgressionEra.EarlyHardmode },
            { WallID.AdamantiteBeam, PixelArtProgressionEra.EarlyHardmode },
            { WallID.TitanstoneBlock, PixelArtProgressionEra.EarlyHardmode },
            { WallID.Flesh, PixelArtProgressionEra.EarlyHardmode },
            { WallID.Confetti, PixelArtProgressionEra.EarlyHardmode },
            { WallID.ConfettiBlack, PixelArtProgressionEra.EarlyHardmode },
            { WallID.RainbowBrick, PixelArtProgressionEra.EarlyHardmode },
            { WallID.BlueDungeon, PixelArtProgressionEra.PreHardmode },
            { WallID.GreenDungeon, PixelArtProgressionEra.PreHardmode },
            { WallID.PinkDungeon, PixelArtProgressionEra.PreHardmode },
            { WallID.BlueDungeonSlab, PixelArtProgressionEra.PreHardmode },
            { WallID.BlueDungeonTile, PixelArtProgressionEra.PreHardmode },
            { WallID.GreenDungeonSlab, PixelArtProgressionEra.PreHardmode },
            { WallID.GreenDungeonTile, PixelArtProgressionEra.PreHardmode },
            { WallID.PinkDungeonSlab, PixelArtProgressionEra.PreHardmode },
            { WallID.PinkDungeonTile, PixelArtProgressionEra.PreHardmode },
            { WallID.ObsidianBrick, PixelArtProgressionEra.PreHardmode },
            { WallID.HellstoneBrick, PixelArtProgressionEra.PreHardmode },
            { WallID.MeteoriteBrick, PixelArtProgressionEra.PreHardmode },
            { WallID.Ebonwood, PixelArtProgressionEra.PreHardmode },
            { WallID.Shadewood, PixelArtProgressionEra.PreHardmode },
            { WallID.EbonstoneBrick, PixelArtProgressionEra.PreHardmode },
            { WallID.CrimtaneBrick, PixelArtProgressionEra.PreHardmode },
            { WallID.DemoniteBrick, PixelArtProgressionEra.PreHardmode },
            { WallID.Hive, PixelArtProgressionEra.PreHardmode },
            { WallID.Slime, PixelArtProgressionEra.PreHardmode },
            { WallID.Bone, PixelArtProgressionEra.PreHardmode },
            { WallID.Pumpkin, PixelArtProgressionEra.PreHardmode }
        };

        private static readonly string[] AllEraKeywords =
        {
            "Lunar", "Solar", "Vortex", "Nebula", "Stardust", "StarRoyale",
            "CosmicEmber", "Heavenforge", "DarkCelestial", "Mercury", "Astra", "Cryocore",
            "Lihzahrd", "Martian"
        };

        private static readonly string[] PostPlanteraKeywords =
        {
            "Shroomite", "Spooky", "Ectoplasm"
        };

        private static readonly string[] PostMechKeywords =
        {
            "Chlorophyte", "Cog", "Asphalt"
        };

        private static readonly string[] EarlyHardmodeKeywords =
        {
            "Pearl", "Hallow", "Crystal", "Cobalt", "Palladium", "Mythril", "Orichalcum",
            "Bubblegum", "Adamantite", "Titanium", "Titanstone", "Confetti", "Rainbow",
            "LivingFire", "Waterfall", "Lavafall", "Honeyfall", "Snowfall", "Sandfall",
            "Flesh", "Lesion", "Sail", "Echo", "FrozenSlime", "PinkSlime", "Cursed",
            "Ichor", "Starry", "Starlit"
        };

        private static readonly string[] PreHardmodeKeywords =
        {
            "Dungeon", "Hellstone", "Meteor", "Obsidian", "Demonite", "Crimtane",
            "Ebon", "Shade", "Hive", "Honey", "Slime", "Bone", "Pumpkin", "Fossil", "Spider"
        };

        private static readonly string[] SafePreBossKeywords =
        {
            "Wood", "Stone", "Brick", "Stucco", "Clay", "Dirt", "Mud", "Snow", "Ice", "Sand",
            "Marble", "Granite", "Cloud", "Gemspark", "Dynasty", "Wallpaper", "Team", "Balloon",
            "Copper", "Tin", "Iron", "Lead", "Silver", "Tungsten", "Gold", "Platinum", "Hay",
            "Bamboo", "Mushroom", "Sunplate", "Disc", "Reed", "Leaf", "Coral", "Reef", "Ash"
        };

        private static Dictionary<int, PixelArtProgressionEra> itemStationEraCache;

        private static Dictionary<int, PixelArtProgressionEra> GetItemStationEraMap()
        {
            if (itemStationEraCache != null) return itemStationEraCache;
            var map = new Dictionary<int, PixelArtProgressionEra>(512);
            try
            {
                if (Main.recipe != null)
                {
                    int limit = Math.Min(Recipe.numRecipes, Main.recipe.Length);
                    for (int i = 0; i < limit; i++)
                    {
                        Recipe r = Main.recipe[i];
                        if (r == null || r.createItem == null || r.createItem.type <= 0) continue;
                        PixelArtProgressionEra stEra = GetCraftingStationEra(r.requiredTile);
                        int itemType = r.createItem.type;
                        PixelArtProgressionEra existing;
                        if (!map.TryGetValue(itemType, out existing) || stEra < existing)
                        {
                            map[itemType] = stEra;
                        }
                    }
                }
            }
            catch
            {
                // Keep empty map if recipes are not yet initialized.
            }
            itemStationEraCache = map;
            return map;
        }

        private static PixelArtProgressionEra GetCraftingStationEra(int tileId)
        {
            if (tileId == TileID.LunarCraftingStation) return PixelArtProgressionEra.All;
            if (tileId == TileID.Autohammer || tileId == TileID.LihzahrdFurnace)
            {
                return PixelArtProgressionEra.PostPlantera;
            }
            if (tileId == TileID.SteampunkBoiler)
            {
                return PixelArtProgressionEra.PostMech;
            }
            if (tileId == TileID.MythrilAnvil || tileId == TileID.AdamantiteForge || tileId == TileID.CrystalBall ||
                tileId == TileID.MeatGrinder || tileId == TileID.FleshCloningVat || tileId == TileID.LesionStation)
            {
                return PixelArtProgressionEra.EarlyHardmode;
            }
            if (tileId == TileID.Hellforge || tileId == TileID.Solidifier || tileId == TileID.BoneWelder ||
                tileId == TileID.HoneyDispenser)
            {
                return PixelArtProgressionEra.PreHardmode;
            }
            return PixelArtProgressionEra.PreBoss;
        }

        private static bool ContainsAnyKeyword(string text, string[] keywords)
        {
            if (string.IsNullOrEmpty(text)) return false;
            for (int i = 0; i < keywords.Length; i++)
            {
                if (text.IndexOf(keywords[i], StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            return false;
        }

        private static PixelArtProgressionEra ClassifyDynamicEra(int id, bool isWall, Item item, int itemType)
        {
            PixelArtProgressionEra overrideEra;
            Dictionary<int, PixelArtProgressionEra> overrides = isWall ? WallEraOverrides : TileEraOverrides;
            if (overrides.TryGetValue(id, out overrideEra))
            {
                return overrideEra;
            }

            string internalName = null;
            try
            {
                if (isWall)
                {
                    if (WallID.Search != null) WallID.Search.TryGetName(id, out internalName);
                }
                else
                {
                    if (TileID.Search != null) TileID.Search.TryGetName(id, out internalName);
                }
            }
            catch
            {
                internalName = null;
            }

            bool matchedRule = false;
            PixelArtProgressionEra era = PixelArtProgressionEra.PreBoss;

            if (ContainsAnyKeyword(internalName, AllEraKeywords))
            {
                era = MaxEra(era, PixelArtProgressionEra.All);
                matchedRule = true;
            }
            else if (ContainsAnyKeyword(internalName, PostPlanteraKeywords))
            {
                era = MaxEra(era, PixelArtProgressionEra.PostPlantera);
                matchedRule = true;
            }
            else if (ContainsAnyKeyword(internalName, PostMechKeywords))
            {
                era = MaxEra(era, PixelArtProgressionEra.PostMech);
                matchedRule = true;
            }
            else if (ContainsAnyKeyword(internalName, EarlyHardmodeKeywords))
            {
                era = MaxEra(era, PixelArtProgressionEra.EarlyHardmode);
                matchedRule = true;
            }
            else if (ContainsAnyKeyword(internalName, PreHardmodeKeywords))
            {
                era = MaxEra(era, PixelArtProgressionEra.PreHardmode);
                matchedRule = true;
            }

            if (item != null)
            {
                if (item.rare >= 9) { era = MaxEra(era, PixelArtProgressionEra.All); matchedRule = true; }
                else if (item.rare >= 8) { era = MaxEra(era, PixelArtProgressionEra.PostPlantera); matchedRule = true; }
                else if (item.rare >= 7) { era = MaxEra(era, PixelArtProgressionEra.PostMech); matchedRule = true; }
                else if (item.rare >= 4) { era = MaxEra(era, PixelArtProgressionEra.EarlyHardmode); matchedRule = true; }
                else if (item.rare >= 2) { era = MaxEra(era, PixelArtProgressionEra.PreHardmode); matchedRule = true; }
            }

            PixelArtProgressionEra stEra;
            if (GetItemStationEraMap().TryGetValue(itemType, out stEra) && stEra > PixelArtProgressionEra.PreBoss)
            {
                era = MaxEra(era, stEra);
                matchedRule = true;
            }

            if (!matchedRule && era == PixelArtProgressionEra.PreBoss)
            {
                bool safeEarly = (item == null || item.rare <= 1) && ContainsAnyKeyword(internalName, SafePreBossKeywords);
                if (!safeEarly)
                {
                    era = PixelArtProgressionEra.PreHardmode;
                }
            }

            return era;
        }

        private static PixelArtProgressionEra MaxEra(PixelArtProgressionEra a, PixelArtProgressionEra b)
        {
            return a >= b ? a : b;
        }

        private static PixelArtProgressionEra GetPaintEra(int paintId)
        {
            // Shadow Paint (29) and Negative Paint (30) require Hardmode Painter stock.
            if (paintId == 29 || paintId == 30) return PixelArtProgressionEra.EarlyHardmode;
            return PixelArtProgressionEra.PreBoss;
        }

        internal static PixelArtProgressionEra DetectCurrentWorldEra()
        {
            if (NPC.downedMoonlord) return PixelArtProgressionEra.All;
            if (NPC.downedPlantBoss || NPC.downedGolemBoss) return PixelArtProgressionEra.PostPlantera;
            if (NPC.downedMechBossAny) return PixelArtProgressionEra.PostMech;
            if (Main.hardMode) return PixelArtProgressionEra.EarlyHardmode;
            if (NPC.downedBoss1 || NPC.downedBoss2 || NPC.downedBoss3 || NPC.downedSlimeKing) return PixelArtProgressionEra.PreHardmode;
            return PixelArtProgressionEra.PreBoss;
        }

        private static CarrierSpec[] GetTileSpecs(PixelArtPaletteMode paletteMode)
        {
            if (paletteMode == PixelArtPaletteMode.MaxFidelity || paletteMode == PixelArtPaletteMode.NaturalNoPaint)
            {
                if (dynamicTileSpecs == null)
                {
                    dynamicTileSpecs = BuildDynamicTileSpecs();
                }
                return dynamicTileSpecs;
            }
            return TileSpecs;
        }

        private static CarrierSpec[] GetWallSpecs(PixelArtPaletteMode paletteMode)
        {
            if (paletteMode == PixelArtPaletteMode.MaxFidelity || paletteMode == PixelArtPaletteMode.NaturalNoPaint)
            {
                if (dynamicWallSpecs == null)
                {
                    dynamicWallSpecs = BuildDynamicWallSpecs();
                }
                return dynamicWallSpecs;
            }
            return WallSpecs;
        }

        private static CarrierSpec[] BuildDynamicTileSpecs()
        {
            var list = new List<CarrierSpec>(TileSpecs.Length + 200);
            var seen = new HashSet<int>();
            for (int i = 0; i < TileSpecs.Length; i++)
            {
                list.Add(TileSpecs[i]);
                seen.Add(TileSpecs[i].Id);
            }

            try
            {
                if (ContentSamples.ItemsByType != null)
                {
                    foreach (KeyValuePair<int, Item> kv in ContentSamples.ItemsByType)
                    {
                        Item item = kv.Value;
                        if (item == null || item.placeStyle != 0) continue;
                        int t = item.createTile;
                        if (t < 0 || t >= TileID.Count || seen.Contains(t)) continue;
                        if (ExcludedTileIds.Contains(t)) continue;
                        if (Main.tileSolid == null || t >= Main.tileSolid.Length || !Main.tileSolid[t]) continue;
                        if (Main.tileSolidTop != null && t < Main.tileSolidTop.Length && Main.tileSolidTop[t]) continue;
                        if (Main.tileFrameImportant != null && t < Main.tileFrameImportant.Length && Main.tileFrameImportant[t]) continue;
                        if (Main.tileBlockLight == null || t >= Main.tileBlockLight.Length || !Main.tileBlockLight[t]) continue;
                        if (Main.tileNoAttach != null && t < Main.tileNoAttach.Length && Main.tileNoAttach[t]) continue;
                        if (TileID.Sets.Falling != null && t < TileID.Sets.Falling.Length && TileID.Sets.Falling[t]) continue;
                        if (TileID.Sets.NotReallySolid != null && t < TileID.Sets.NotReallySolid.Length && TileID.Sets.NotReallySolid[t]) continue;
                        if (TileID.Sets.CrackedBricks != null && t < TileID.Sets.CrackedBricks.Length && TileID.Sets.CrackedBricks[t]) continue;
                        if (TileID.Sets.Boulders != null && t < TileID.Sets.Boulders.Length && TileID.Sets.Boulders[t]) continue;
                        if (TileID.Sets.BreakableWhenPlacing != null && t < TileID.Sets.BreakableWhenPlacing.Length && TileID.Sets.BreakableWhenPlacing[t]) continue;
                        if (TileID.Sets.Platforms != null && t < TileID.Sets.Platforms.Length && TileID.Sets.Platforms[t]) continue;
                        if (TileID.Sets.SpreadsCorruption != null && t < TileID.Sets.SpreadsCorruption.Length && TileID.Sets.SpreadsCorruption[t]) continue;
                        if (TileID.Sets.SpreadsCrimson != null && t < TileID.Sets.SpreadsCrimson.Length && TileID.Sets.SpreadsCrimson[t]) continue;
                        if (TileID.Sets.SpreadsHallow != null && t < TileID.Sets.SpreadsHallow.Length && TileID.Sets.SpreadsHallow[t]) continue;

                        string name = Lang.GetItemNameValue(kv.Key);
                        if (string.IsNullOrWhiteSpace(name)) name = "物块#" + t;
                        PixelArtProgressionEra era = ClassifyDynamicEra(t, false, item, kv.Key);
                        seen.Add(t);
                        list.Add(new CarrierSpec((ushort)t, name, false, era, false));
                    }
                }
            }
            catch
            {
                // Fall back to curated specs if Terraria content tables are unavailable.
            }

            return list.ToArray();
        }

        private static CarrierSpec[] BuildDynamicWallSpecs()
        {
            var list = new List<CarrierSpec>(WallSpecs.Length + 200);
            var seen = new HashSet<int>();
            for (int i = 0; i < WallSpecs.Length; i++)
            {
                list.Add(WallSpecs[i]);
                seen.Add(WallSpecs[i].Id);
            }

            try
            {
                if (ContentSamples.ItemsByType != null)
                {
                    foreach (KeyValuePair<int, Item> kv in ContentSamples.ItemsByType)
                    {
                        Item item = kv.Value;
                        if (item == null) continue;
                        int w = item.createWall;
                        if (w <= 0 || w >= WallID.Count || seen.Contains(w)) continue;
                        if (WallID.Sets.Transparent != null && w < WallID.Sets.Transparent.Length && WallID.Sets.Transparent[w]) continue;
                        if (WallID.Sets.Fences != null && w < WallID.Sets.Fences.Length && WallID.Sets.Fences[w]) continue;
                        if (WallID.Sets.AllowsWind != null && w < WallID.Sets.AllowsWind.Length && WallID.Sets.AllowsWind[w]) continue;
                        if (WallID.Sets.Glass != null && w < WallID.Sets.Glass.Length && WallID.Sets.Glass[w]) continue;
                        if (WallID.Sets.SpreadsCorruption != null && w < WallID.Sets.SpreadsCorruption.Length && WallID.Sets.SpreadsCorruption[w]) continue;
                        if (WallID.Sets.SpreadsCrimson != null && w < WallID.Sets.SpreadsCrimson.Length && WallID.Sets.SpreadsCrimson[w]) continue;
                        if (WallID.Sets.SpreadsHallow != null && w < WallID.Sets.SpreadsHallow.Length && WallID.Sets.SpreadsHallow[w]) continue;

                        string name = Lang.GetItemNameValue(kv.Key);
                        if (string.IsNullOrWhiteSpace(name)) name = "墙#" + w;
                        PixelArtProgressionEra era = ClassifyDynamicEra(w, true, item, kv.Key);
                        seen.Add(w);
                        list.Add(new CarrierSpec((ushort)w, name, false, era, false));
                    }
                }
            }
            catch
            {
                // Fall back to curated specs if Terraria content tables are unavailable.
            }

            return list.ToArray();
        }

        internal static PixelArtPreparedPalette GetOrBuildPrepared(
            PixelArtCarrierMode carrierMode,
            PixelArtPaletteMode paletteMode,
            PixelArtColorBasis colorBasis,
            PixelArtProgressionEra progressionEra)
        {
            int key = ((int)progressionEra << 12) | ((int)carrierMode << 8) | ((int)paletteMode << 4) | (int)colorBasis;
            PixelArtPreparedPalette cached;
            if (PreparedPaletteCache.TryGetValue(key, out cached))
            {
                PreparedPaletteOrder.Remove(key);
                PreparedPaletteOrder.Add(key);
                return cached;
            }

            List<PixelArtPaletteEntry> entries = Build(carrierMode, paletteMode, colorBasis, progressionEra);
            var prepared = new PixelArtPreparedPalette(entries);
            if (PreparedPaletteOrder.Count >= MaxPreparedPaletteCache)
            {
                int oldest = PreparedPaletteOrder[0];
                PreparedPaletteOrder.RemoveAt(0);
                PreparedPaletteCache.Remove(oldest);
            }
            PreparedPaletteCache[key] = prepared;
            PreparedPaletteOrder.Add(key);
            return prepared;
        }

        internal static void ClearPreparedPaletteCache()
        {
            PreparedPaletteCache.Clear();
            PreparedPaletteOrder.Clear();
            itemStationEraCache = null;
        }

        internal static List<PixelArtPaletteEntry> Build(
            PixelArtCarrierMode carrierMode,
            PixelArtPaletteMode paletteMode,
            PixelArtColorBasis colorBasis,
            PixelArtProgressionEra progressionEra)
        {
            int maxPaint = paletteMode == PixelArtPaletteMode.NaturalNoPaint ? 0 : 30;
            bool includeTiles = carrierMode == PixelArtCarrierMode.Tiles || carrierMode == PixelArtCarrierMode.Mixed;
            bool includeWalls = carrierMode == PixelArtCarrierMode.Walls || carrierMode == PixelArtCarrierMode.Mixed;
            bool darkenWallsForMixed = carrierMode == PixelArtCarrierMode.Mixed && colorBasis == PixelArtColorBasis.RealTexture;

            CarrierSpec[] tileSpecs = includeTiles ? GetTileSpecs(paletteMode) : null;
            CarrierSpec[] wallSpecs = includeWalls ? GetWallSpecs(paletteMode) : null;

            int estimated = ((tileSpecs != null ? tileSpecs.Length : 0) + (wallSpecs != null ? wallSpecs.Length : 0)) * (maxPaint + 1);
            var entries = new List<PixelArtPaletteEntry>(Math.Min(estimated, 16384));
            var seenRgb = new HashSet<int>();

            if (includeTiles && tileSpecs != null)
            {
                AppendCarrierSpecs(entries, seenRgb, tileSpecs, false, TileID.SnowBlock, paletteMode, colorBasis, progressionEra, maxPaint, false);
            }
            if (includeWalls && wallSpecs != null)
            {
                AppendCarrierSpecs(entries, seenRgb, wallSpecs, true, WallID.WhiteDynasty, paletteMode, colorBasis, progressionEra, maxPaint, darkenWallsForMixed);
            }

            return entries;
        }

        private static void AppendCarrierSpecs(
            List<PixelArtPaletteEntry> entries,
            HashSet<int> seenRgb,
            CarrierSpec[] specs,
            bool isWall,
            int singleId,
            PixelArtPaletteMode paletteMode,
            PixelArtColorBasis colorBasis,
            PixelArtProgressionEra progressionEra,
            int maxPaint,
            bool darkenWallForMixed)
        {
            for (int i = 0; i < specs.Length; i++)
            {
                CarrierSpec spec = specs[i];
                if (spec.Era > progressionEra) continue;
                if (paletteMode == PixelArtPaletteMode.EasyCommon && !spec.EasyCommon) continue;
                if (paletteMode == PixelArtPaletteMode.SingleBlockPaint && spec.Id != singleId) continue;

                bool realTextureOk;
                float opaqueRatio;
                Color baseColor = SampleCarrierColor(spec.Id, isWall, colorBasis, out realTextureOk, out opaqueRatio);

                if (colorBasis == PixelArtColorBasis.RealTexture && !spec.Curated)
                {
                    if (!realTextureOk || opaqueRatio < 0.90f) continue;
                }

                if (darkenWallForMixed)
                {
                    // Match Terraria's in-world background wall darkening when mixing tiles and walls.
                    baseColor = new Color(
                        (int)Math.Round(baseColor.R * 0.82f),
                        (int)Math.Round(baseColor.G * 0.82f),
                        (int)Math.Round(baseColor.B * 0.82f));
                }

                for (int p = 0; p <= maxPaint; p++)
                {
                    if (GetPaintEra(p) > progressionEra) continue;
                    Color pc = p > 0 ? WorldGen.paintColor(p) : Color.White;
                    byte r;
                    byte g;
                    byte b;
                    PixelArtBlueprintEngine.ApplyTerrariaPaintRgb(baseColor.R, baseColor.G, baseColor.B, (byte)p, pc.R, pc.G, pc.B, out r, out g, out b);

                    int rgbKey = (r << 16) | (g << 8) | b;
                    if (!seenRgb.Add(rgbKey)) continue;

                    float labL;
                    float labA;
                    float labB;
                    PixelArtBlueprintEngine.RgbToLab(r, g, b, out labL, out labA, out labB);
                    float labC = (float)Math.Sqrt(labA * labA + labB * labB);

                    entries.Add(new PixelArtPaletteEntry
                    {
                        Id = spec.Id,
                        PaintId = (byte)p,
                        IsWall = isWall,
                        R = r,
                        G = g,
                        B = b,
                        LabL = labL,
                        LabA = labA,
                        LabB = labB,
                        LabC = labC,
                        BlockName = spec.Name,
                        PaintName = p < PaintNames.Length ? PaintNames[p] : ("油漆#" + p)
                    });
                }
            }
        }

        private static Color SampleCarrierColor(ushort id, bool isWall, PixelArtColorBasis basis, out bool realTextureOk, out float opaqueRatio)
        {
            realTextureOk = false;
            opaqueRatio = 1f;

            if (basis == PixelArtColorBasis.MapColor)
            {
                Color mapCol;
                if (TryGetMapColor(id, isWall, out mapCol)) return mapCol;
                return Color.Gray;
            }

            Dictionary<int, CachedTextureSample> cache = isWall ? WallTexColorCache : TileTexColorCache;
            HashSet<int> failedSet = isWall ? FailedWallTexIds : FailedTileTexIds;
            CachedTextureSample cached;
            if (cache.TryGetValue(id, out cached))
            {
                realTextureOk = true;
                opaqueRatio = cached.OpaqueRatio;
                return cached.Color;
            }
            if (failedSet.Contains(id))
            {
                Color knownFallback;
                if (TryGetMapColor(id, isWall, out knownFallback)) return knownFallback;
                return Color.Gray;
            }

            Color sampled = Color.Gray;
            float ratio = 0f;
            bool ok = false;
            try
            {
                if (Main.instance != null)
                {
                    if (isWall)
                    {
                        Asset<Texture2D> asset = (TextureAssets.Wall != null && id < TextureAssets.Wall.Length) ? TextureAssets.Wall[id] : null;
                        if (asset != null && !asset.IsLoaded && Main.Assets != null && !string.IsNullOrEmpty(asset.Name))
                        {
                            asset = Main.Assets.Request<Texture2D>(asset.Name, AssetRequestMode.ImmediateLoad);
                        }
                        if (asset == null || !asset.IsLoaded || asset.Value == null)
                        {
                            Main.instance.LoadWall(id);
                            asset = (TextureAssets.Wall != null && id < TextureAssets.Wall.Length) ? TextureAssets.Wall[id] : null;
                        }
                        if (asset != null && asset.IsLoaded && asset.Value != null)
                        {
                            Texture2D tex = asset.Value;
                            // Sample seamless center interior of wall frame (1,1) when sheet is standard size.
                            if (tex.Width >= 60 && tex.Height >= 60)
                            {
                                ok = TryAverageTextureCenter(tex, 44, 44, 16, 16, out sampled, out ratio);
                            }
                            else
                            {
                                ok = TryAverageTextureCenter(tex, 8, 8, 16, 16, out sampled, out ratio);
                            }
                        }
                    }
                    else
                    {
                        Asset<Texture2D> asset = (TextureAssets.Tile != null && id < TextureAssets.Tile.Length) ? TextureAssets.Tile[id] : null;
                        if (asset != null && !asset.IsLoaded && Main.Assets != null && !string.IsNullOrEmpty(asset.Name))
                        {
                            asset = Main.Assets.Request<Texture2D>(asset.Name, AssetRequestMode.ImmediateLoad);
                        }
                        if (asset == null || !asset.IsLoaded || asset.Value == null)
                        {
                            Main.instance.LoadTiles(id);
                            asset = (TextureAssets.Tile != null && id < TextureAssets.Tile.Length) ? TextureAssets.Tile[id] : null;
                        }
                        if (asset != null && asset.IsLoaded && asset.Value != null)
                        {
                            ok = TryAverageTextureCenter(asset.Value, 18, 18, 16, 16, out sampled, out ratio);
                        }
                    }
                }
            }
            catch
            {
                ok = false;
            }

            if (ok)
            {
                realTextureOk = true;
                opaqueRatio = ratio;
                // Only cache verified texture reads; never poison cache with MapColor fallbacks.
                cache[id] = new CachedTextureSample { Color = sampled, OpaqueRatio = ratio };
                return sampled;
            }

            if (Main.instance != null && Main.Assets != null)
            {
                failedSet.Add(id);
            }

            Color mapFallback;
            if (TryGetMapColor(id, isWall, out mapFallback))
            {
                sampled = mapFallback;
            }
            return sampled;
        }

        private static bool TryAverageTextureCenter(Texture2D tex, int sx, int sy, int sw, int sh, out Color avg, out float opaqueRatio)
        {
            avg = Color.Gray;
            opaqueRatio = 0f;
            if (tex == null || tex.IsDisposed || tex.Width <= 0 || tex.Height <= 0 || tex.Format != SurfaceFormat.Color)
            {
                return false;
            }

            int x0 = Math.Max(0, Math.Min(tex.Width - 1, sx));
            int y0 = Math.Max(0, Math.Min(tex.Height - 1, sy));
            int w = Math.Max(1, Math.Min(sw, tex.Width - x0));
            int h = Math.Max(1, Math.Min(sh, tex.Height - y0));

            int pixelCount = w * h;
            Color[] pixels = pixelCount <= texSampleScratch.Length ? texSampleScratch : new Color[pixelCount];
            tex.GetData(0, new Rectangle(x0, y0, w, h), pixels, 0, pixelCount);

            long sumR = 0;
            long sumG = 0;
            long sumB = 0;
            long count = 0;
            long opaqueCount = 0;
            for (int i = 0; i < pixelCount; i++)
            {
                Color c = pixels[i];
                if (c.A >= 220) opaqueCount++;
                if (c.A < 180) continue;
                sumR += c.R;
                sumG += c.G;
                sumB += c.B;
                count++;
            }

            if (count == 0)
            {
                if (sx != 0 || sy != 0)
                {
                    return TryAverageTextureCenter(tex, 0, 0, Math.Min(16, tex.Width), Math.Min(16, tex.Height), out avg, out opaqueRatio);
                }
                return false;
            }

            avg = new Color((int)(sumR / count), (int)(sumG / count), (int)(sumB / count));
            opaqueRatio = (float)opaqueCount / pixelCount;
            return true;
        }

        private static bool TryGetMapColor(ushort id, bool isWall, out Color color)
        {
            color = Color.Gray;
            try
            {
                if (!colorLookupChecked)
                {
                    colorLookupChecked = true;
                    colorLookupField = typeof(MapHelper).GetField("colorLookup", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                }
                var lookupTable = colorLookupField != null ? (colorLookupField.GetValue(null) as Color[]) : null;
                if (lookupTable == null || lookupTable.Length == 0) return false;

                ushort mapIdx = 0;
                if (isWall)
                {
                    if (MapHelper.wallLookup != null && id < MapHelper.wallLookup.Length)
                    {
                        mapIdx = MapHelper.wallLookup[id];
                    }
                }
                else
                {
                    if (MapHelper.tileLookup != null && id < MapHelper.tileLookup.Length)
                    {
                        mapIdx = MapHelper.tileLookup[id];
                    }
                }
                if (mapIdx > 0 && mapIdx < lookupTable.Length)
                {
                    color = lookupTable[mapIdx];
                    return true;
                }
            }
            catch
            {
                return false;
            }
            return false;
        }
    }
}
