using System;
using System.Globalization;
using System.Text;

namespace JueMingR.Features.WeaponStats
{
    public enum VfxTrailPreset
    {
        None = 0,
        Stardust = 1,
        Sakura = 2,
        Shadowflame = 3,
        Prismatic = 4,
        Solar = 5,
        Frost = 6
    }

    public enum VfxAtmospherePreset
    {
        None = 0,
        Meteor = 1,
        SakuraSnow = 2,
        Firefly = 3,
        Shimmer = 4
    }

    // Pure C# 7.3 settings model for the Character Particle Trail & Celestial Atmosphere Workshop.
    // Stored in its own JueMingRData\config\vfx-atmosphere.cfg file so core WeaponStats preferences stay untouched.
    public sealed class VfxAtmosphereSettings
    {
        public const int MinTrailDensity = 30;
        public const int MaxTrailDensity = 200;
        public const int MinTrailLength = 50;
        public const int MaxTrailLength = 180;
        public const int MinSkyIntensity = 30;
        public const int MaxSkyIntensity = 180;
        public const int MinWindBias = -200;
        public const int MaxWindBias = 200;
        public const int ComboCount = 5;

        public bool Enabled;
        public VfxTrailPreset TrailPreset = VfxTrailPreset.Stardust;
        public VfxAtmospherePreset AtmospherePreset = VfxAtmospherePreset.Meteor;
        public bool DashAfterimageEnabled = true;
        public bool SurfaceOnlySky = true;
        public bool DaytimeSoftSky = true;
        public bool CombatAutoDim = true;
        public int TrailDensityPercent = 100;
        public int TrailLengthPercent = 100;
        public int SkyIntensityPercent = 100;
        public int WindBiasPercent = 60;

        public void Clamp()
        {
            if ((int)TrailPreset < 0 || (int)TrailPreset > 6) TrailPreset = VfxTrailPreset.Stardust;
            if ((int)AtmospherePreset < 0 || (int)AtmospherePreset > 4) AtmospherePreset = VfxAtmospherePreset.Meteor;
            TrailDensityPercent = ClampInt(TrailDensityPercent, MinTrailDensity, MaxTrailDensity);
            TrailLengthPercent = ClampInt(TrailLengthPercent, MinTrailLength, MaxTrailLength);
            SkyIntensityPercent = ClampInt(SkyIntensityPercent, MinSkyIntensity, MaxSkyIntensity);
            WindBiasPercent = ClampInt(WindBiasPercent, MinWindBias, MaxWindBias);
        }

        public VfxAtmosphereSettings Clone()
        {
            return new VfxAtmosphereSettings
            {
                Enabled = Enabled,
                TrailPreset = TrailPreset,
                AtmospherePreset = AtmospherePreset,
                DashAfterimageEnabled = DashAfterimageEnabled,
                SurfaceOnlySky = SurfaceOnlySky,
                DaytimeSoftSky = DaytimeSoftSky,
                CombatAutoDim = CombatAutoDim,
                TrailDensityPercent = TrailDensityPercent,
                TrailLengthPercent = TrailLengthPercent,
                SkyIntensityPercent = SkyIntensityPercent,
                WindBiasPercent = WindBiasPercent
            };
        }

        public void ApplyCombo(int comboIndex)
        {
            Enabled = true;
            DashAfterimageEnabled = true;
            switch (comboIndex)
            {
                case 0: // 星海旅人
                    TrailPreset = VfxTrailPreset.Stardust;
                    AtmospherePreset = VfxAtmospherePreset.Meteor;
                    WindBiasPercent = 60;
                    break;
                case 1: // 春樱剑客
                    TrailPreset = VfxTrailPreset.Sakura;
                    AtmospherePreset = VfxAtmospherePreset.SakuraSnow;
                    WindBiasPercent = 120;
                    break;
                case 2: // 光之女皇
                    TrailPreset = VfxTrailPreset.Prismatic;
                    AtmospherePreset = VfxAtmospherePreset.Shimmer;
                    WindBiasPercent = 40;
                    break;
                case 3: // 微光行者
                    TrailPreset = VfxTrailPreset.Shadowflame;
                    AtmospherePreset = VfxAtmospherePreset.Shimmer;
                    WindBiasPercent = 30;
                    break;
                case 4: // 萤火仲夏
                    TrailPreset = VfxTrailPreset.Solar;
                    AtmospherePreset = VfxAtmospherePreset.Firefly;
                    WindBiasPercent = -40;
                    break;
            }
            Clamp();
        }

        public static string GetComboName(int comboIndex)
        {
            switch (comboIndex)
            {
                case 0: return "星海旅人";
                case 1: return "春樱剑客";
                case 2: return "光之女皇";
                case 3: return "微光行者";
                case 4: return "萤火仲夏";
                default: return string.Empty;
            }
        }

        public static string GetTrailName(VfxTrailPreset preset)
        {
            switch (preset)
            {
                case VfxTrailPreset.Stardust: return "星尘流光";
                case VfxTrailPreset.Sakura: return "樱花花瓣";
                case VfxTrailPreset.Shadowflame: return "暗影焰火";
                case VfxTrailPreset.Prismatic: return "霓虹棱镜";
                case VfxTrailPreset.Solar: return "日耀烈焰";
                case VfxTrailPreset.Frost: return "霜月冰晶";
                default: return "关闭拖尾";
            }
        }

        public static string GetAtmosphereName(VfxAtmospherePreset preset)
        {
            switch (preset)
            {
                case VfxAtmospherePreset.Meteor: return "流星雨";
                case VfxAtmospherePreset.SakuraSnow: return "樱花飘雪";
                case VfxAtmospherePreset.Firefly: return "夏夜萤火虫";
                case VfxAtmospherePreset.Shimmer: return "星界微光";
                default: return "无天象";
            }
        }

        private static int ClampInt(int v, int min, int max)
        {
            return v < min ? min : (v > max ? max : v);
        }
    }

    // Zero-dependency key=value UTF-8 persistence codec for VfxAtmosphereSettings.
    public static class VfxAtmosphereCodec
    {
        private const string Header = "JMR_VFX_ATMOSPHERE_V1";

        public static string Encode(VfxAtmosphereSettings settings)
        {
            VfxAtmosphereSettings s = settings ?? new VfxAtmosphereSettings();
            s.Clamp();
            var ci = CultureInfo.InvariantCulture;
            var sb = new StringBuilder(256);
            sb.AppendLine(Header);
            sb.Append("enabled=").AppendLine(s.Enabled ? "1" : "0");
            sb.Append("trail=").AppendLine(((int)s.TrailPreset).ToString(ci));
            sb.Append("sky=").AppendLine(((int)s.AtmospherePreset).ToString(ci));
            sb.Append("afterimage=").AppendLine(s.DashAfterimageEnabled ? "1" : "0");
            sb.Append("surfaceOnly=").AppendLine(s.SurfaceOnlySky ? "1" : "0");
            sb.Append("daySoft=").AppendLine(s.DaytimeSoftSky ? "1" : "0");
            sb.Append("combatDim=").AppendLine(s.CombatAutoDim ? "1" : "0");
            sb.Append("trailDensity=").AppendLine(s.TrailDensityPercent.ToString(ci));
            sb.Append("trailLength=").AppendLine(s.TrailLengthPercent.ToString(ci));
            sb.Append("skyIntensity=").AppendLine(s.SkyIntensityPercent.ToString(ci));
            sb.Append("wind=").AppendLine(s.WindBiasPercent.ToString(ci));
            return sb.ToString();
        }

        public static VfxAtmosphereSettings Decode(string text)
        {
            VfxAtmosphereSettings s = new VfxAtmosphereSettings();
            if (string.IsNullOrEmpty(text)) return s;

            try
            {
                string[] lines = text.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
                if (lines.Length == 0 || !string.Equals(lines[0].Trim(), Header, StringComparison.Ordinal))
                {
                    return s;
                }

                for (int i = 1; i < lines.Length; i++)
                {
                    string line = lines[i];
                    if (string.IsNullOrEmpty(line)) continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = line.Substring(0, eq).Trim();
                    string v = line.Substring(eq + 1).Trim();
                    switch (k)
                    {
                        case "enabled": s.Enabled = v == "1"; break;
                        case "trail": s.TrailPreset = (VfxTrailPreset)ParseInt(v, (int)s.TrailPreset); break;
                        case "sky": s.AtmospherePreset = (VfxAtmospherePreset)ParseInt(v, (int)s.AtmospherePreset); break;
                        case "afterimage": s.DashAfterimageEnabled = v == "1"; break;
                        case "surfaceOnly": s.SurfaceOnlySky = v == "1"; break;
                        case "daySoft": s.DaytimeSoftSky = v == "1"; break;
                        case "combatDim": s.CombatAutoDim = v == "1"; break;
                        case "trailDensity": s.TrailDensityPercent = ParseInt(v, s.TrailDensityPercent); break;
                        case "trailLength": s.TrailLengthPercent = ParseInt(v, s.TrailLengthPercent); break;
                        case "skyIntensity": s.SkyIntensityPercent = ParseInt(v, s.SkyIntensityPercent); break;
                        case "wind": s.WindBiasPercent = ParseInt(v, s.WindBiasPercent); break;
                    }
                }
                s.Clamp();
                return s;
            }
            catch
            {
                return new VfxAtmosphereSettings();
            }
        }

        private static int ParseInt(string raw, int fallback)
        {
            int val;
            return int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out val) ? val : fallback;
        }
    }
}
