using System;
using System.IO;
using System.Text;
using JueMingR.Features.WeaponStats;
using JueMingR.TerrariaHost.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.GameContent;
using Terraria.ID;

namespace JueMingR.TerrariaHost.WeaponStats
{
    // Pure client-side pixel-art VFX renderer for Character Particle Trails & Celestial Atmosphere.
    // Blends naturally into Terraria 1.4.6.2 via:
    //   - Pre-allocated fixed struct pools (zero per-frame heap allocations)
    //   - Subtle native Dust synergy (noGravity=true, noLight=true, noLightEmittance=true)
    //   - 2-pixel chunky snapping matching Terraria's 16x16 pixel grid
    //   - Tile & wall occlusion (open sky + glass/stained-glass windows only)
    //   - Smooth surface, daytime, and Boss-combat auto-softening
    // Zero cost when disabled; never mutates weather, lighting, spawns, or saves.
    internal sealed class VfxAtmosphereRenderer
    {
        private struct RibbonNode
        {
            internal float WorldX;
            internal float WorldY;
            internal float Age;
            internal bool Dashing;
        }

        private struct TrailParticle
        {
            internal bool Active;
            internal float X;
            internal float Y;
            internal float Vx;
            internal float Vy;
            internal float Life;
            internal float MaxLife;
            internal float Size;
            internal float Seed;
            internal float Rot;
            internal float RotSpeed;
            internal VfxTrailPreset Kind;
        }

        private struct DashEcho
        {
            internal bool Active;
            internal float X;
            internal float Y;
            internal int Dir;
            internal float Life;
            internal float MaxLife;
            internal Color Tint;
        }

        private struct AmbientMote
        {
            internal bool Active;
            internal float X;
            internal float Y;
            internal float Vx;
            internal float Vy;
            internal float Phase;
            internal float Seed;
            internal float Size;
        }

        private struct SkyMeteor
        {
            internal bool Active;
            internal float X;
            internal float Y;
            internal float Vx;
            internal float Vy;
            internal float Life;
            internal float MaxLife;
            internal float Length;
            internal float Hue;
        }

        private const int MaxRibbon = 56;
        private const int MaxTrailParticles = 240;
        private const int MaxDashEchoes = 16;
        private const int MaxAmbientMotes = 280;
        private const int MaxMeteors = 20;
        private static readonly Rectangle UnitRect = new Rectangle(0, 0, 1, 1);

        private readonly HostWeaponStats host;
        private readonly string configPath;
        private readonly Random rng = new Random();

        private readonly RibbonNode[] ribbon = new RibbonNode[MaxRibbon];
        private readonly TrailParticle[] trailPool = new TrailParticle[MaxTrailParticles];
        private readonly DashEcho[] echoPool = new DashEcho[MaxDashEchoes];
        private readonly AmbientMote[] motePool = new AmbientMote[MaxAmbientMotes];
        private readonly SkyMeteor[] meteorPool = new SkyMeteor[MaxMeteors];

        private VfxAtmosphereSettings settings = new VfxAtmosphereSettings();
        private VfxAtmospherePreset lastSeededSky = VfxAtmospherePreset.None;
        private int ribbonHead;
        private int ribbonCount;
        private float elapsedTime;
        private float emitAccum;
        private float echoAccum;
        private float meteorAccum;
        private float skyBlend = 1f;
        private bool bossActiveCached;
        private uint lastBossCheckTick;
        private bool lastValidPos;
        private Vector2 lastPlayerCenter;

        internal VfxAtmosphereSettings Settings { get { return settings; } }

        internal VfxAtmosphereRenderer(HostWeaponStats host)
        {
            this.host = host;
            if (host != null && !string.IsNullOrEmpty(host.GameDirectory))
            {
                configPath = Path.Combine(host.GameDirectory, "JueMingRData", "config", "vfx-atmosphere.cfg");
                LoadSettings();
            }
        }

        internal void LoadSettings()
        {
            if (string.IsNullOrEmpty(configPath)) return;
            try
            {
                if (!File.Exists(configPath)) return;
                string raw = File.ReadAllText(configPath, Encoding.UTF8);
                settings = VfxAtmosphereCodec.Decode(raw);
            }
            catch
            {
                settings = new VfxAtmosphereSettings();
            }
        }

        internal void SaveSettings()
        {
            if (string.IsNullOrEmpty(configPath)) return;
            try
            {
                settings.Clamp();
                string dir = Path.GetDirectoryName(configPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(configPath, VfxAtmosphereCodec.Encode(settings), new UTF8Encoding(false));
            }
            catch
            {
            }
        }

        internal void SetEnabled(bool enabled)
        {
            settings.Enabled = enabled;
            if (!enabled)
            {
                ClearPools();
            }
            SaveSettings();
        }

        internal void NotifySettingsChanged(bool resetSky)
        {
            settings.Clamp();
            if (settings.TrailPreset == VfxTrailPreset.None)
            {
                ribbonCount = 0;
                ribbonHead = 0;
                Array.Clear(trailPool, 0, trailPool.Length);
                Array.Clear(echoPool, 0, echoPool.Length);
            }
            if (resetSky || settings.AtmospherePreset == VfxAtmospherePreset.None)
            {
                Array.Clear(motePool, 0, motePool.Length);
                Array.Clear(meteorPool, 0, meteorPool.Length);
                lastSeededSky = VfxAtmospherePreset.None;
            }
            SaveSettings();
        }

        internal void Clear()
        {
            ClearPools();
            lastValidPos = false;
            bossActiveCached = false;
            lastBossCheckTick = 0u;
            skyBlend = 1f;
        }

        private void ClearPools()
        {
            ribbonHead = 0;
            ribbonCount = 0;
            Array.Clear(ribbon, 0, ribbon.Length);
            Array.Clear(trailPool, 0, trailPool.Length);
            Array.Clear(echoPool, 0, echoPool.Length);
            Array.Clear(motePool, 0, motePool.Length);
            Array.Clear(meteorPool, 0, meteorPool.Length);
            lastSeededSky = VfxAtmospherePreset.None;
            emitAccum = 0f;
            echoAccum = 0f;
            meteorAccum = 0f;
        }

        internal void UpdateTick(Player player)
        {
            if (host == null || !settings.Enabled)
            {
                return;
            }
            if (settings.TrailPreset == VfxTrailPreset.None && settings.AtmospherePreset == VfxAtmospherePreset.None)
            {
                return;
            }
            if (player == null || !player.active || player.dead)
            {
                lastValidPos = false;
                return;
            }

            const float dt = 1f / 60f;
            elapsedTime += dt;

            // Teleport guard: clear ribbon on sudden jumps (> 240px)
            Vector2 center = player.Center;
            if (lastValidPos && Vector2.DistanceSquared(center, lastPlayerCenter) > 240f * 240f)
            {
                ribbonCount = 0;
                ribbonHead = 0;
            }
            lastPlayerCenter = center;
            lastValidPos = true;

            float speed = player.velocity.Length();
            bool isDashing = player.dashDelay < 0 || speed > 10.5f;
            float windPxPerSec = settings.WindBiasPercent * 0.28f;

            // 1. Update Trail Ribbon, Custom Pool, Dash Echoes & Native Dust Synergy
            if (settings.TrailPreset != VfxTrailPreset.None)
            {
                UpdateTrail(player, center, speed, isDashing, windPxPerSec, dt);
            }

            // 2. Update Environmental Blend Factor (Surface / Day-Night / Boss Combat)
            uint now = Main.GameUpdateCount;
            if (settings.CombatAutoDim && (now - lastBossCheckTick >= 15u))
            {
                lastBossCheckTick = now;
                bossActiveCached = CheckAnyBossActive();
            }
            else if (!settings.CombatAutoDim)
            {
                bossActiveCached = false;
            }

            float targetSky = 1f;
            if (settings.SurfaceOnlySky && Main.worldSurface > 0.0)
            {
                float tileY = center.Y / 16f;
                float depthDiff = tileY - (float)Main.worldSurface;
                if (depthDiff > 0f)
                {
                    float surfFade = 1f - Math.Min(1f, depthDiff / 45f);
                    targetSky *= surfFade;
                }
            }
            if (settings.DaytimeSoftSky && Main.dayTime && settings.AtmospherePreset == VfxAtmospherePreset.Meteor)
            {
                // Keep subtle shimmer in daytime; bloom to 100% at night/dusk/dawn
                targetSky *= 0.22f;
            }
            if (settings.CombatAutoDim && bossActiveCached)
            {
                targetSky *= 0.36f;
            }
            skyBlend += (targetSky - skyBlend) * 0.04f;

            // 3. Update Celestial Atmosphere Pools
            if (settings.AtmospherePreset != VfxAtmospherePreset.None && skyBlend > 0.015f)
            {
                float grav = player.gravDir == -1f ? -1f : 1f;
                UpdateAtmosphere(grav, windPxPerSec, dt);
            }
        }

        private void UpdateTrail(Player player, Vector2 center, float speed, bool isDashing, float windPxPerSec, float dt)
        {
            float lenScale = settings.TrailLengthPercent / 100f;
            float densScale = settings.TrailDensityPercent / 100f;

            // Push ribbon node when moving or periodically when hovering
            float maxAge = (isDashing ? 0.42f : 0.34f) * lenScale;
            for (int i = 0; i < ribbonCount; i++)
            {
                int idx = (ribbonHead - 1 - i + MaxRibbon) % MaxRibbon;
                ribbon[idx].Age += dt;
            }
            while (ribbonCount > 0)
            {
                int oldest = (ribbonHead - ribbonCount + MaxRibbon) % MaxRibbon;
                if (ribbon[oldest].Age > maxAge) ribbonCount--;
                else break;
            }

            if (speed > 0.9f || isDashing)
            {
                ribbon[ribbonHead] = new RibbonNode
                {
                    WorldX = center.X - player.direction * 4f,
                    WorldY = center.Y + 4f,
                    Age = 0f,
                    Dashing = isDashing
                };
                ribbonHead = (ribbonHead + 1) % MaxRibbon;
                if (ribbonCount < MaxRibbon) ribbonCount++;
            }

            // Dash afterimage echoes
            if (settings.DashAfterimageEnabled && isDashing)
            {
                echoAccum += dt;
                if (echoAccum >= 0.045f)
                {
                    echoAccum = 0f;
                    SpawnEcho(center.X, center.Y, player.direction);
                }
            }
            for (int i = 0; i < MaxDashEchoes; i++)
            {
                if (!echoPool[i].Active) continue;
                echoPool[i].Life += dt;
                if (echoPool[i].Life >= echoPool[i].MaxLife) echoPool[i].Active = false;
            }

            // Emit custom pixel-art particles
            float baseRate = isDashing ? 72f : (speed > 1.8f ? 32f : 7f);
            emitAccum += dt * baseRate * densScale;
            int burstCap = 6;
            while (emitAccum >= 1f && burstCap > 0)
            {
                emitAccum -= 1f;
                burstCap--;
                SpawnTrailParticle(center.X, center.Y, player.velocity.X * 6f, player.velocity.Y * 6f, windPxPerSec, isDashing);
            }
            if (emitAccum > 4f) emitAccum = 4f;

            // Update custom particle pool
            for (int i = 0; i < MaxTrailParticles; i++)
            {
                if (!trailPool[i].Active) continue;
                trailPool[i].Life += dt;
                if (trailPool[i].Life >= trailPool[i].MaxLife)
                {
                    trailPool[i].Active = false;
                    continue;
                }
                trailPool[i].X += trailPool[i].Vx * dt;
                trailPool[i].Y += trailPool[i].Vy * dt;
                trailPool[i].Vx *= 0.96f;
                trailPool[i].Rot += trailPool[i].RotSpeed * dt;
                if (trailPool[i].Kind == VfxTrailPreset.Sakura)
                {
                    trailPool[i].X += (float)Math.Sin(elapsedTime * 2.4 + trailPool[i].Seed * 6.2) * 18f * dt;
                }
            }

            // Subtle native Terraria Dust synergy (noLight=true so zero cave-light cheating)
            if (speed > 2.2f || isDashing)
            {
                uint tick = Main.GameUpdateCount;
                int interval = isDashing ? 2 : 5;
                if (tick % (uint)interval == 0u)
                {
                    EmitNativeDust(center, player.velocity, isDashing);
                }
            }
        }

        private void EmitNativeDust(Vector2 center, Vector2 vel, bool dashing)
        {
            if (Main.dust == null || Main.dedServ) return;
            try
            {
                int dustId = DustID.IceTorch;
                Color tint = Color.White;
                switch (settings.TrailPreset)
                {
                    case VfxTrailPreset.Stardust:
                        dustId = rng.Next(2) == 0 ? DustID.IceTorch : DustID.JesterSparkleBlue;
                        break;
                    case VfxTrailPreset.Sakura:
                        dustId = rng.Next(2) == 0 ? DustID.PinkTorch : DustID.PlanteraPetal;
                        break;
                    case VfxTrailPreset.Shadowflame:
                        dustId = rng.Next(2) == 0 ? DustID.Shadowflame : DustID.PurpleTorch;
                        break;
                    case VfxTrailPreset.Prismatic:
                        dustId = DustID.RainbowMk2;
                        tint = Main.hslToRgb((elapsedTime * 0.35f) % 1f, 0.95f, 0.68f);
                        break;
                    case VfxTrailPreset.Solar:
                        dustId = rng.Next(2) == 0 ? DustID.SolarFlare : DustID.GoldFlame;
                        break;
                    case VfxTrailPreset.Frost:
                        dustId = rng.Next(2) == 0 ? DustID.SnowflakeIce : DustID.FrostHydra;
                        break;
                }

                Vector2 spawnPos = center + new Vector2((float)(rng.NextDouble() * 18.0 - 9.0), (float)(rng.NextDouble() * 24.0 - 12.0));
                Vector2 dustVel = new Vector2(-vel.X * 0.16f + (float)(rng.NextDouble() * 1.2 - 0.6), -vel.Y * 0.12f + (float)(rng.NextDouble() * 1.0 - 0.5));
                Dust d = Dust.NewDustPerfect(spawnPos, dustId, dustVel, 90, tint, dashing ? 1.15f : 0.82f);
                if (d != null)
                {
                    d.noGravity = true;
                    d.noLight = true;
                    d.noLightEmittance = true;
                }
            }
            catch
            {
            }
        }

        private void SpawnTrailParticle(float x, float y, float vx, float vy, float windPxPerSec, bool burst)
        {
            int slot = -1;
            for (int i = 0; i < MaxTrailParticles; i++)
            {
                if (!trailPool[i].Active)
                {
                    slot = i;
                    break;
                }
            }
            if (slot < 0) return;

            VfxTrailPreset kind = settings.TrailPreset;
            float lenScale = settings.TrailLengthPercent / 100f;
            float baseLife = kind == VfxTrailPreset.Sakura ? 1.35f : (kind == VfxTrailPreset.Shadowflame ? 0.72f : 0.88f);
            float spread = burst ? 65f : 32f;
            float pvX = (float)(rng.NextDouble() - 0.5) * spread * 2f - vx * 0.25f + windPxPerSec * 0.4f;
            float pvY = (float)(rng.NextDouble() - 0.5) * spread * 1.6f - vy * 0.18f;
            if (kind == VfxTrailPreset.Shadowflame) pvY -= 26f + (float)rng.NextDouble() * 28f;
            else if (kind == VfxTrailPreset.Solar) pvY -= 16f + (float)rng.NextDouble() * 24f;
            else if (kind == VfxTrailPreset.Sakura) pvY += 14f + (float)rng.NextDouble() * 16f;
            else if (kind == VfxTrailPreset.Frost) pvY += 10f + (float)rng.NextDouble() * 14f;

            trailPool[slot] = new TrailParticle
            {
                Active = true,
                Kind = kind,
                X = x + (float)(rng.NextDouble() * 14.0 - 7.0),
                Y = y + (float)(rng.NextDouble() * 22.0 - 11.0),
                Vx = pvX,
                Vy = pvY,
                Life = 0f,
                MaxLife = baseLife * lenScale * (0.65f + (float)rng.NextDouble() * 0.55f),
                Size = (burst ? 4f : 2.5f) + (float)rng.NextDouble() * 2.5f,
                Seed = (float)rng.NextDouble(),
                Rot = (float)(rng.NextDouble() * Math.PI * 2.0),
                RotSpeed = (float)(rng.NextDouble() - 0.5) * 5f
            };
        }

        private void SpawnEcho(float x, float y, int dir)
        {
            for (int i = 0; i < MaxDashEchoes; i++)
            {
                if (echoPool[i].Active) continue;
                echoPool[i] = new DashEcho
                {
                    Active = true,
                    X = x,
                    Y = y,
                    Dir = dir,
                    Life = 0f,
                    MaxLife = 0.28f,
                    Tint = GetTrailColor(settings.TrailPreset, 0.15f, (float)rng.NextDouble())
                };
                return;
            }
        }

        private void UpdateAtmosphere(float grav, float windPxPerSec, float dt)
        {
            VfxAtmospherePreset sky = settings.AtmospherePreset;
            if (sky != lastSeededSky)
            {
                Array.Clear(motePool, 0, motePool.Length);
                Array.Clear(meteorPool, 0, meteorPool.Length);
                lastSeededSky = sky;
            }

            float visMinX;
            float visMaxX;
            float visMinY;
            float visMaxY;
            float zoomFactor;
            GetVisibleWorldBounds(grav, out visMinX, out visMaxX, out visMinY, out visMaxY, out zoomFactor);

            float safeZoom = Math.Max(0.30f, zoomFactor);
            float padX = 80f / safeZoom;
            float padY = 60f / safeZoom;
            float sx0 = visMinX - padX;
            float sy0 = visMinY - padY;
            float sw = Math.Max(400f, (visMaxX - visMinX) + padX * 2f);
            float sh = Math.Max(300f, (visMaxY - visMinY) + padY * 2f);
            float screenArea = Math.Max(1f, (float)Main.screenWidth * Main.screenHeight);
            float areaScale = Math.Max(1f, Math.Min(3.2f, ((visMaxX - visMinX) * (visMaxY - visMinY)) / screenArea));

            float skyInt = settings.SkyIntensityPercent / 100f;

            if (sky == VfxAtmospherePreset.Meteor)
            {
                float rateScale = Math.Min(2.4f, (float)Math.Sqrt(areaScale));
                float speedScale = Math.Min(1.6f, 1f / (float)Math.Sqrt(safeZoom));
                float lengthScale = Math.Min(2.2f, 1f / safeZoom);
                meteorAccum += dt * (0.95f * skyInt * rateScale);
                if (meteorAccum >= 0.85f)
                {
                    meteorAccum = 0f;
                    SpawnMeteor(visMinX, visMinY, visMaxX - visMinX, (visMaxY - visMinY) * 0.38f, speedScale, lengthScale);
                }
                for (int i = 0; i < MaxMeteors; i++)
                {
                    if (!meteorPool[i].Active) continue;
                    meteorPool[i].Life += dt;
                    if (meteorPool[i].Life >= meteorPool[i].MaxLife)
                    {
                        meteorPool[i].Active = false;
                        continue;
                    }
                    meteorPool[i].X += meteorPool[i].Vx * dt;
                    meteorPool[i].Y += meteorPool[i].Vy * dt;

                    float margin = meteorPool[i].Length;
                    if (meteorPool[i].X < sx0 - margin || meteorPool[i].X > sx0 + sw + margin ||
                        meteorPool[i].Y < sy0 - margin || meteorPool[i].Y > sy0 + sh + margin)
                    {
                        meteorPool[i].Active = false;
                    }
                }
            }
            else if (sky == VfxAtmospherePreset.SakuraSnow || sky == VfxAtmospherePreset.Firefly || sky == VfxAtmospherePreset.Shimmer)
            {
                int baseCount = sky == VfxAtmospherePreset.SakuraSnow ? 62 : (sky == VfxAtmospherePreset.Firefly ? 36 : 54);
                int targetCount = Math.Min(MaxAmbientMotes, Math.Max(8, (int)Math.Round(baseCount * skyInt * areaScale)));

                for (int i = 0; i < MaxAmbientMotes; i++)
                {
                    if (i >= targetCount)
                    {
                        motePool[i].Active = false;
                        continue;
                    }
                    if (!motePool[i].Active)
                    {
                        motePool[i] = CreateAmbientMote(sky, sx0, sy0, sw, sh);
                        continue;
                    }

                    if (sky == VfxAtmospherePreset.SakuraSnow)
                    {
                        motePool[i].X += (windPxPerSec + (float)Math.Sin(elapsedTime * 1.9 + motePool[i].Phase) * 20f) * dt;
                        motePool[i].Y += motePool[i].Vy * dt;
                    }
                    else if (sky == VfxAtmospherePreset.Firefly)
                    {
                        motePool[i].X += (motePool[i].Vx + windPxPerSec * 0.16f + (float)Math.Sin(elapsedTime * 1.2 + motePool[i].Phase) * 14f) * dt;
                        motePool[i].Y += (motePool[i].Vy + (float)Math.Cos(elapsedTime * 1.5 + motePool[i].Phase) * 10f) * dt;
                    }
                    else
                    {
                        motePool[i].X += (windPxPerSec * 0.25f + (float)Math.Sin(elapsedTime * 1.5 + motePool[i].Phase) * 14f) * dt;
                        motePool[i].Y += motePool[i].Vy * dt;
                    }

                    // Toroidal modulo wrapping preserves uniform 2D distribution even during fast flight or teleportation
                    float wrappedY = WrapPeriodic(motePool[i].Y, sy0, sh);
                    if (wrappedY != motePool[i].Y)
                    {
                        motePool[i].Y = wrappedY;
                        // Slight horizontal jitter prevents vertical repeating tracks while standing still
                        motePool[i].X += ((float)rng.NextDouble() - 0.5f) * sw * 0.25f;
                    }
                    motePool[i].X = WrapPeriodic(motePool[i].X, sx0, sw);
                }
            }
        }

        private static float WrapPeriodic(float value, float origin, float span)
        {
            if (span <= 0f) return origin;
            float rel = value - origin;
            if (rel >= 0f && rel < span) return value;
            rel = ((rel % span) + span) % span;
            return origin + rel;
        }

        private AmbientMote CreateAmbientMote(VfxAtmospherePreset sky, float sx0, float sy0, float sw, float sh)
        {
            float x = sx0 + (float)rng.NextDouble() * sw;
            float y = sy0 + (float)rng.NextDouble() * sh;
            float vx = 0f;
            float vy;
            float size;
            if (sky == VfxAtmospherePreset.SakuraSnow)
            {
                vy = 26f + (float)rng.NextDouble() * 28f;
                size = 2f + (float)rng.NextDouble() * 2.5f;
            }
            else if (sky == VfxAtmospherePreset.Firefly)
            {
                vx = ((float)rng.NextDouble() - 0.5f) * 18f;
                vy = ((float)rng.NextDouble() - 0.5f) * 12f;
                size = 2f;
            }
            else
            {
                vy = -18f - (float)rng.NextDouble() * 30f;
                size = 2f + (float)rng.NextDouble() * 2f;
            }
            return new AmbientMote
            {
                Active = true,
                X = x,
                Y = y,
                Vx = vx,
                Vy = vy,
                Phase = (float)(rng.NextDouble() * Math.PI * 2.0),
                Seed = (float)rng.NextDouble(),
                Size = size
            };
        }

        private void SpawnMeteor(float sx0, float sy0, float sw, float skyHeight, float speedScale, float lengthScale)
        {
            for (int i = 0; i < MaxMeteors; i++)
            {
                if (meteorPool[i].Active) continue;
                float speed = (340f + (float)rng.NextDouble() * 220f) * speedScale;
                float angle = (float)(Math.PI * 0.72 + (rng.NextDouble() - 0.5) * 0.14);
                meteorPool[i] = new SkyMeteor
                {
                    Active = true,
                    X = sx0 + (float)rng.NextDouble() * Math.Max(200f, sw),
                    Y = sy0 + (float)rng.NextDouble() * Math.Max(100f, skyHeight),
                    Vx = (float)Math.Cos(angle) * speed,
                    Vy = (float)Math.Sin(angle) * speed,
                    Life = 0f,
                    MaxLife = 0.72f + (float)rng.NextDouble() * 0.50f,
                    Length = (64f + (float)rng.NextDouble() * 52f) * lengthScale,
                    Hue = (float)(0.50 + rng.NextDouble() * 0.25)
                };
                return;
            }
        }

        internal void DrawWorld()
        {
            if (host == null || !settings.Enabled) return;
            if (settings.TrailPreset == VfxTrailPreset.None && settings.AtmospherePreset == VfxAtmospherePreset.None) return;
            if (!WorldPresentation.CanDraw || Main.spriteBatch == null) return;

            Texture2D pixel = TextureAssets.MagicPixel != null ? TextureAssets.MagicPixel.Value : null;
            Player player = Main.LocalPlayer;
            if (pixel == null || player == null || !player.active) return;

            SpriteBatch batch = Main.spriteBatch;
            float grav = player.gravDir == -1f ? -1f : 1f;

            // 1. Tile-occluded Celestial Atmosphere (Meteors / Petals / Fireflies / Shimmer)
            if (settings.AtmospherePreset != VfxAtmospherePreset.None && skyBlend > 0.015f)
            {
                DrawAtmosphere(batch, pixel, grav);
            }

            // 2. Character Particle Trail & Dash Echoes (2px pixel-snapped to match Terraria's art)
            if (settings.TrailPreset != VfxTrailPreset.None)
            {
                DrawDashEchoes(batch, pixel, grav);
                DrawRibbon(batch, pixel, grav);
                DrawTrailParticles(batch, pixel, grav);
            }
        }

        private void DrawAtmosphere(SpriteBatch batch, Texture2D pixel, float grav)
        {
            float intensity = (settings.SkyIntensityPercent / 100f) * skyBlend;
            VfxAtmospherePreset sky = settings.AtmospherePreset;
            float zoomFactor = GetCurrentZoomFactor();
            float pxScale = zoomFactor < 1f ? Math.Min(1.75f, 1f / Math.Max(0.35f, zoomFactor)) : 1f;
            float unit2 = Math.Max(2f, (float)Math.Round((2f * pxScale) * 0.5f) * 2f);
            float unit4 = unit2 * 2f;
            float unit6 = unit2 * 3f;

            if (sky == VfxAtmospherePreset.Meteor)
            {
                DrawMeteors(batch, pixel, grav, intensity, pxScale);
            }
            else if (sky == VfxAtmospherePreset.SakuraSnow)
            {
                for (int i = 0; i < MaxAmbientMotes; i++)
                {
                    if (!motePool[i].Active) continue;
                    AmbientMote m = motePool[i];
                    int tx = (int)Math.Floor(m.X / 16f);
                    int ty = (int)Math.Floor(m.Y / 16f);
                    if (settings.SurfaceOnlySky ? !IsOpenSkyTile(tx, ty) : IsSolidTile(tx, ty)) continue;

                    Vector2 sp = Snap2(WorldToScreen(m.X, m.Y, grav));
                    Color col = m.Seed < 0.35f ? new Color(255, 224, 236) : (m.Seed < 0.72f ? new Color(255, 162, 194) : new Color(244, 126, 170));
                    float a = Math.Min(0.88f, (0.58f + m.Seed * 0.25f) * intensity);
                    bool horiz = Math.Sin(elapsedTime * 2.1 + m.Phase) >= 0.0;
                    DrawRect(batch, pixel, sp.X, sp.Y, horiz ? unit4 : unit2, horiz ? unit2 : unit4, col * a);
                }
            }
            else if (sky == VfxAtmospherePreset.Firefly)
            {
                for (int i = 0; i < MaxAmbientMotes; i++)
                {
                    if (!motePool[i].Active) continue;
                    AmbientMote m = motePool[i];
                    if (IsSolidTile((int)Math.Floor(m.X / 16f), (int)Math.Floor(m.Y / 16f))) continue;

                    float pulse = 0.25f + 0.75f * (0.5f + 0.5f * (float)Math.Sin(elapsedTime * 3.0 + m.Phase));
                    float a = Math.Min(0.95f, pulse * intensity);
                    if (a < 0.05f) continue;

                    Vector2 sp = Snap2(WorldToScreen(m.X, m.Y, grav));
                    // Soft stepped pixel halo + bright warm core scaled cleanly for zoomed-out views
                    float outer = unit2 * 5f;
                    DrawRect(batch, pixel, sp.X - unit4, sp.Y - unit4, outer, outer, new Color(148, 240, 108) * (a * 0.14f));
                    DrawRect(batch, pixel, sp.X - unit2, sp.Y - unit2, unit6, unit6, new Color(216, 255, 124) * (a * 0.34f));
                    DrawRect(batch, pixel, sp.X, sp.Y, unit2, unit2, new Color(252, 255, 200) * a);
                }
            }
            else if (sky == VfxAtmospherePreset.Shimmer)
            {
                for (int i = 0; i < MaxAmbientMotes; i++)
                {
                    if (!motePool[i].Active) continue;
                    AmbientMote m = motePool[i];
                    if (IsSolidTile((int)Math.Floor(m.X / 16f), (int)Math.Floor(m.Y / 16f))) continue;

                    float pulse = 0.35f + 0.65f * (0.5f + 0.5f * (float)Math.Sin(elapsedTime * 2.6 + m.Phase));
                    float a = Math.Min(0.90f, pulse * intensity * 0.85f);
                    float hue = (0.72f + (float)Math.Sin(elapsedTime * 0.8 + m.Phase) * 0.18f + 1f) % 1f;
                    Color col = Main.hslToRgb(hue, 0.90f, 0.74f);
                    Vector2 sp = Snap2(WorldToScreen(m.X, m.Y, grav));
                    DrawRect(batch, pixel, sp.X - unit2, sp.Y - unit2, unit6, unit6, col * (a * 0.25f));
                    DrawRect(batch, pixel, sp.X, sp.Y, unit2, unit2, Color.Lerp(col, Color.White, 0.4f) * a);
                }
            }
        }

        private void DrawMeteors(SpriteBatch batch, Texture2D pixel, float grav, float intensity, float pxScale)
        {
            for (int i = 0; i < MaxMeteors; i++)
            {
                if (!meteorPool[i].Active) continue;
                SkyMeteor m = meteorPool[i];
                float lifeFade = 1f - (m.Life / m.MaxLife);
                float a = Math.Min(0.92f, lifeFade * intensity);
                if (a <= 0.02f) continue;

                float spd = (float)Math.Sqrt(m.Vx * m.Vx + m.Vy * m.Vy);
                if (spd < 1f) continue;
                float dx = m.Vx / spd;
                float dy = m.Vy / spd;
                Color headCol = Main.hslToRgb(m.Hue, 0.90f, 0.85f);

                const int steps = 12;
                for (int s = 0; s < steps; s++)
                {
                    float dist = (m.Length * s) / steps;
                    float wx = m.X - dx * dist;
                    float wy = m.Y - dy * dist;
                    if (!IsOpenSkyTile((int)Math.Floor(wx / 16f), (int)Math.Floor(wy / 16f))) continue;

                    Vector2 sp = Snap2(WorldToScreen(wx, wy, grav));
                    float segAlpha = a * (1f - (float)s / steps);
                    float sz = (s == 0 ? 4f : (s < 4 ? 3f : 2f)) * pxScale;
                    Color segCol = s == 0 ? Color.White : headCol;
                    DrawRect(batch, pixel, sp.X - sz * 0.5f, sp.Y - sz * 0.5f, sz, sz, segCol * segAlpha);
                }
            }
        }

        private void DrawDashEchoes(SpriteBatch batch, Texture2D pixel, float grav)
        {
            for (int i = 0; i < MaxDashEchoes; i++)
            {
                if (!echoPool[i].Active) continue;
                DashEcho e = echoPool[i];
                float fade = 1f - (e.Life / e.MaxLife);
                Vector2 sp = Snap2(WorldToScreen(e.X, e.Y, grav));
                float alpha = fade * 0.36f;

                // Subtle pixel-art silhouette streak matching a 20x42 player frame
                DrawRect(batch, pixel, sp.X - 6f, sp.Y - 18f, 12f, 36f, e.Tint * (alpha * 0.45f));
                DrawRect(batch, pixel, sp.X - 10f * e.Dir, sp.Y - 10f, 14f, 4f, e.Tint * alpha);
                DrawRect(batch, pixel, sp.X - 12f * e.Dir, sp.Y, 16f, 4f, e.Tint * (alpha * 0.85f));
                DrawRect(batch, pixel, sp.X - 8f * e.Dir, sp.Y + 10f, 12f, 4f, e.Tint * (alpha * 0.70f));
            }
        }

        private void DrawRibbon(SpriteBatch batch, Texture2D pixel, float grav)
        {
            if (ribbonCount < 2) return;
            float maxAge = 0.42f * (settings.TrailLengthPercent / 100f);
            float baseMul = settings.TrailPreset == VfxTrailPreset.Sakura ? 0.32f : 0.54f;

            for (int i = 1; i < ribbonCount; i++)
            {
                int idxA = (ribbonHead - i - 1 + MaxRibbon) % MaxRibbon;
                int idxB = (ribbonHead - i + MaxRibbon) % MaxRibbon;
                RibbonNode a = ribbon[idxA];
                RibbonNode b = ribbon[idxB];
                float ratio = 1f - Math.Max(0f, Math.Min(1f, b.Age / maxAge));
                if (ratio <= 0.04f) continue;

                Vector2 pa = Snap2(WorldToScreen(a.WorldX, a.WorldY, grav));
                Vector2 pb = Snap2(WorldToScreen(b.WorldX, b.WorldY, grav));
                Color col = GetTrailColor(settings.TrailPreset, 1f - ratio, i / (float)Math.Max(1, ribbonCount));
                float thick = Math.Max(2f, (float)Math.Round((b.Dashing ? 8f : 5f) * ratio));
                DrawLine(batch, pixel, pa, pb, col * (ratio * baseMul), thick);
            }
        }

        private void DrawTrailParticles(SpriteBatch batch, Texture2D pixel, float grav)
        {
            for (int i = 0; i < MaxTrailParticles; i++)
            {
                if (!trailPool[i].Active) continue;
                TrailParticle p = trailPool[i];
                float r = p.Life / p.MaxLife;
                float a = Math.Max(0f, 1f - r);
                Vector2 sp = Snap2(WorldToScreen(p.X, p.Y, grav));
                Color col = GetTrailColor(p.Kind, r, p.Seed);

                if (p.Kind == VfxTrailPreset.Stardust || p.Kind == VfxTrailPreset.Prismatic)
                {
                    if (p.Seed < 0.38f)
                    {
                        float arm = Math.Max(2f, (float)Math.Round(p.Size * a * 1.3f));
                        DrawRect(batch, pixel, sp.X - arm, sp.Y, arm * 2f + 2f, 2f, col * a);
                        DrawRect(batch, pixel, sp.X, sp.Y - arm, 2f, arm * 2f + 2f, col * a);
                        DrawRect(batch, pixel, sp.X, sp.Y, 2f, 2f, Color.White * a);
                    }
                    else
                    {
                        float sz = p.Size * a >= 3f ? 4f : 2f;
                        DrawRect(batch, pixel, sp.X, sp.Y, sz, sz, col * (a * 0.9f));
                    }
                }
                else if (p.Kind == VfxTrailPreset.Sakura)
                {
                    bool horiz = Math.Cos(p.Rot) >= 0.0;
                    DrawRect(batch, pixel, sp.X, sp.Y, horiz ? 4f : 2f, horiz ? 2f : 4f, col * (a * 0.92f));
                    DrawRect(batch, pixel, sp.X, sp.Y, 2f, 2f, new Color(255, 240, 246) * (a * 0.65f));
                }
                else if (p.Kind == VfxTrailPreset.Frost)
                {
                    DrawRect(batch, pixel, sp.X - 2f, sp.Y, 6f, 2f, col * (a * 0.85f));
                    DrawRect(batch, pixel, sp.X, sp.Y - 2f, 2f, 6f, col * (a * 0.85f));
                }
                else
                {
                    // Shadowflame / Solar glowing stepped embers
                    float sz = a > 0.55f ? 4f : 2f;
                    DrawRect(batch, pixel, sp.X - 1f, sp.Y - 1f, sz + 2f, sz + 2f, col * (a * 0.35f));
                    DrawRect(batch, pixel, sp.X, sp.Y, sz, sz, col * (a * 0.95f));
                }
            }
        }

        private Color GetTrailColor(VfxTrailPreset kind, float ageRatio, float seed)
        {
            switch (kind)
            {
                case VfxTrailPreset.Stardust:
                    return seed < 0.35f ? new Color(224, 250, 255) : (seed < 0.72f ? new Color(86, 204, 242) : new Color(59, 130, 246));
                case VfxTrailPreset.Sakura:
                    return seed < 0.30f ? new Color(255, 240, 246) : (seed < 0.70f ? new Color(255, 143, 171) : new Color(251, 111, 146));
                case VfxTrailPreset.Shadowflame:
                    return seed < 0.28f ? new Color(253, 226, 255) : (seed < 0.68f ? new Color(192, 38, 211) : new Color(109, 40, 217));
                case VfxTrailPreset.Prismatic:
                    return Main.hslToRgb(((elapsedTime * 0.5f + seed * 0.4f - ageRatio * 0.25f) % 1f + 1f) % 1f, 0.95f, 0.68f);
                case VfxTrailPreset.Solar:
                    return seed < 0.25f ? new Color(255, 243, 191) : (seed < 0.68f ? new Color(255, 146, 43) : new Color(240, 62, 62));
                case VfxTrailPreset.Frost:
                    return seed < 0.35f ? new Color(240, 251, 255) : (seed < 0.75f ? new Color(116, 192, 252) : new Color(165, 216, 255));
                default:
                    return Color.White;
            }
        }

        private static bool IsOpenSkyTile(int tx, int ty)
        {
            if (Main.tile == null || tx < 0 || tx >= Main.maxTilesX || ty < 0 || ty >= Main.maxTilesY)
            {
                return false;
            }
            Tile t = Main.tile[tx, ty];
            if (t == null) return true;
            if (t.active() && t.type < Main.tileSolid.Length && Main.tileSolid[t.type])
            {
                return false;
            }
            ushort wall = t.wall;
            // Allow open sky (wall 0) and glass / stained-glass windows (21, 88..93)
            return wall == 0 || wall == 21 || (wall >= 88 && wall <= 93);
        }

        private static bool IsSolidTile(int tx, int ty)
        {
            if (Main.tile == null || tx < 0 || tx >= Main.maxTilesX || ty < 0 || ty >= Main.maxTilesY)
            {
                return false;
            }
            Tile t = Main.tile[tx, ty];
            return t != null && t.active() && t.type < Main.tileSolid.Length && Main.tileSolid[t.type];
        }

        private static bool CheckAnyBossActive()
        {
            if (Main.npc == null) return false;
            int limit = Math.Min(Main.maxNPCs, Main.npc.Length);
            for (int i = 0; i < limit; i++)
            {
                NPC n = Main.npc[i];
                if (n != null && n.active && n.boss) return true;
            }
            return false;
        }

        private static float GetCurrentZoomFactor()
        {
            if (Main.GameViewMatrix == null) return 1f;
            float zx = Main.GameViewMatrix.ZoomMatrix.M11;
            float zy = Main.GameViewMatrix.ZoomMatrix.M22;
            if (zx <= 0.05f || zy <= 0.05f) return 1f;
            return Math.Min(zx, zy);
        }

        private static void GetVisibleWorldBounds(float grav, out float minX, out float maxX, out float minY, out float maxY, out float zoomFactor)
        {
            float w = Math.Max(320f, Main.screenWidth);
            float h = Math.Max(200f, Main.screenHeight);
            if (Main.GameViewMatrix != null && Main.GameViewMatrix.ZoomMatrix.M11 > 0.05f && Main.GameViewMatrix.ZoomMatrix.M22 > 0.05f)
            {
                Matrix zoom = Main.GameViewMatrix.ZoomMatrix;
                zoomFactor = Math.Min(zoom.M11, zoom.M22);
                Matrix inv = Matrix.Invert(zoom);
                Vector2 tl = Vector2.Transform(Vector2.Zero, inv);
                Vector2 br = Vector2.Transform(new Vector2(w, h), inv);
                float wx1 = Main.screenPosition.X + tl.X;
                float wx2 = Main.screenPosition.X + br.X;
                float wy1 = grav == -1f ? (Main.screenPosition.Y + h - tl.Y) : (Main.screenPosition.Y + tl.Y);
                float wy2 = grav == -1f ? (Main.screenPosition.Y + h - br.Y) : (Main.screenPosition.Y + br.Y);
                minX = Math.Min(wx1, wx2);
                maxX = Math.Max(wx1, wx2);
                minY = Math.Min(wy1, wy2);
                maxY = Math.Max(wy1, wy2);
                return;
            }
            zoomFactor = 1f;
            minX = Main.screenPosition.X;
            maxX = Main.screenPosition.X + w;
            minY = Main.screenPosition.Y;
            maxY = Main.screenPosition.Y + h;
        }

        private static Vector2 WorldToScreen(float wx, float wy, float gravity)
        {
            float sx = wx - Main.screenPosition.X;
            float sy = gravity == -1f ? Main.screenHeight - (wy - Main.screenPosition.Y) : (wy - Main.screenPosition.Y);
            return new Vector2(sx, sy);
        }

        private static Vector2 Snap2(Vector2 v)
        {
            return new Vector2((float)Math.Floor(v.X * 0.5f) * 2f, (float)Math.Floor(v.Y * 0.5f) * 2f);
        }

        private static void DrawRect(SpriteBatch batch, Texture2D pixel, float x, float y, float w, float h, Color color)
        {
            if (w <= 0f || h <= 0f) return;
            batch.Draw(pixel, new Vector2(x, y), UnitRect, color, 0f, Vector2.Zero, new Vector2(w, h), SpriteEffects.None, 0f);
        }

        private static void DrawLine(SpriteBatch batch, Texture2D pixel, Vector2 a, Vector2 b, Color color, float thickness)
        {
            Vector2 d = b - a;
            float len = d.Length();
            if (len < 0.5f) return;
            float angle = (float)Math.Atan2(d.Y, d.X);
            batch.Draw(pixel, a, UnitRect, color, angle, new Vector2(0f, 0.5f), new Vector2(len, thickness), SpriteEffects.None, 0f);
        }
    }
}
