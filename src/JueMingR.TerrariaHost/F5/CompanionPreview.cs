using System;
using System.Reflection;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.Graphics.Renderers;
using Terraria.Utilities;

namespace JueMingR.TerrariaHost.F5
{
    // A display copy is never installed in Main.player and never Update()s.
    // Cosmetic fields and required equipment display are prepared only on that
    // copy, using a bounded native appearance path without world simulation.
    internal sealed class CompanionPreview
    {
        private Player source, display;
        private int appearance,resourceGeneration;
        private object assets;
        private bool unavailable,petUnavailable,fingerprintFailed;
        private readonly List<int> pendingLayers=new List<int>();

        // A late asset is observable from the native draw already in progress.
        // No speculative frame builds or GPU reads while it is unavailable.
        internal void WaitForLayer(int index) {pendingLayers.Add(index);}
        internal void CheckResolvedLayers(List<Terraria.DataStructures.DrawData> layers)
        {
            if(pendingLayers.Count==0)return;
            foreach(int index in pendingLayers)
                if(index<layers.Count && layers[index].texture!=null && !layers[index].texture.IsDisposed)
                { showcaseRevision=-1;break; }
        }
        private F5Shell shell;
        private string side;
        private static readonly FieldInfo[] visualFields = Fields();
        private readonly CompanionHeadLayout headLayout=new CompanionHeadLayout();
        private readonly CompanionPetPreview petPreview=new CompanionPetPreview();
        private readonly UnifiedRandom random = new UnifiedRandom(7139);
        private int showcaseRevision=-1,showcaseGeneration=-1;
        private object showcaseAssets;
        private Vector2 showcaseSize,showcaseCenter,showcaseFeet;
        private const float ShowcaseTargetScale = 2.4f;
        private float showcaseScale=ShowcaseTargetScale;
#if DEBUG
        internal int ShowcaseMeasurements {get;private set;}
#endif
        internal int Rebuilds { get; private set; }
        internal Player Display { get { return display; } }
        internal CompanionPetPreview Pet { get { return petPreview; } }
        private static FieldInfo[] Fields()
        {
            var result=new List<FieldInfo>();
            foreach(string name in "head body legs handon handoff back front shoe waist shield neck face faceHead faceFlower faceMask balloon balloonFront beard coat wings tail backpack wearsRobe drawFloatingTube hasFloatingTube hasAngelHalo hasUnicornHorn hasRainbowCursor drawnWingsLogic skinDyePacked cHead cBody cLegs cHandOn cHandOff cBack cFront cShoe cWaist cShield cNeck cFace cBalloon cWings cCarpet cFloatingTube cAngelHalo cLeinShampoo cBackpack cTail cFaceHead cFaceFlower cFaceMask cBalloonFront cBeard cCoat cHair cMinion cMount cMinecart cFlameWaker cShield cUnicornHorn cMerman cWolf cFaceFlower merfolk merman wolfAcc hideMerman hideWolf yoraiz0rEye yoraiz0rDarkness".Split(' '))
            {
                var f=typeof(Player).GetField(name,BindingFlags.Public|BindingFlags.Instance);
                if(f!=null && !f.IsInitOnly && f.FieldType.IsValueType) result.Add(f);
            }
            return result.ToArray();
        }
        internal void Clear()
        {
            source=null; display=null; appearance=0;pendingLayers.Clear(); assets=showcaseAssets=null;
            unavailable=petUnavailable=fingerprintFailed=false;
            headLayout.Clear(); petPreview.Clear(); showcaseRevision=showcaseGeneration=-1;
        }
        internal void Prepare(Player player,F5Shell owner,string previewSide,int generation)
        {
            if(player==null) { Clear(); return; }
            shell=owner; side=previewSide; headLayout.Preview=this;
            bool same=ReferenceEquals(source,player) && ReferenceEquals(assets,Main.Assets) && generation==resourceGeneration;
            if(same && fingerprintFailed)return;
            if(!same) { Clear();source=player;assets=Main.Assets;resourceGeneration=generation; }
            int key;
            try { key=Fingerprint(player); }
            catch(Exception error) { fingerprintFailed=true; Disable("appearance",error); return; }
            if(same && appearance==key)
            {
                if(unavailable)return;
                if(display!=null)
                {
                    display.statLife=player.statLife; display.statLifeMax=player.statLifeMax; display.statLifeMax2=player.statLifeMax2;
                    display.statMana=player.statMana; display.statManaMax=player.statManaMax; display.statManaMax2=player.statManaMax2;
                    return;
                }
            }
            appearance=key; unavailable=petUnavailable=false;
            var prior=Main.rand;
            try { Main.rand=random; BuildDisplay(player); }
            catch(Exception error) { Disable("copy",error); }
            finally { Main.rand=prior; }
        }

        private string ReportOwner => side=="owner"?"preview-owner":side=="roster"?"preview-roster":"preview-companion";
        private string Context()
        {
            // No names, inventory contents, identifiers or file paths.
            return $"side={side};head={display?.head};face={display?.face};faceHead={display?.faceHead};hair={display?.hair};pet={petPreview.Dummy?.type}";
        }
        internal void ReportRead(Exception error,string phase,int index,int w,int h,Rectangle frame)
        {
            shell?.FailureReport?.Report(ReportOwner,phase,error,"geometry",
                Context()+$";layer={index};texture={w}x{h};frame={frame.X},{frame.Y},{frame.Width},{frame.Height}");
        }
        private void Disable(string phase,Exception error,bool pet=false)
        {
            shell?.FailureReport?.Report(ReportOwner,phase,error,pet?"pet-hidden":"preview-hidden",Context());
            shell?.NotifyLocalFailure(pet?"宠物预览暂时无法显示。":"人物预览暂时无法显示。");
            petPreview.Clear();
            if(pet) { petUnavailable=true; return; }
            // A partly prepared or failed native copy may hold mutated draw
            // fields. Never lend it again, even to a different appearance.
            display=null; unavailable=true; headLayout.Clear();
        }

        private void BuildDisplay(Player player)
        {
            if(display==null) display=new Player();
            display.CopyVisuals(player); display.CurrentLoadoutIndex=player.CurrentLoadoutIndex;
            foreach(var f in visualFields) f.SetValue(display,f.GetValue(player));
            display.difficulty=player.difficulty;
            display.hairDye=player.hairDye;
            display.direction=1; display.gravDir=1; display.velocity=Vector2.Zero;
            display.position=Vector2.Zero; display.gfxOffY=0; display.fullRotation=0;
            display.bodyRotation=display.legRotation=display.headRotation=0;
            display.bodyFrame=display.legFrame=display.headFrame=new Rectangle(0,0,40,56);
            display.bodyPosition=display.legPosition=display.headPosition=Vector2.Zero;
            // CopyVisuals keeps SelectedItemState.player pointing at its source.
            // Rebind it before any frame/selection consumer can reset owner AFK.
            display.selectedItemState=new Player.SelectedItemState(display); display.inventory[0]=new Item(); display.heldProj=-1;
            display.itemAnimation=display.itemTime=0; display.dead=false; display.ghost=false;
            display.lastVisualizedSelectedItem=new Item();
            display.sitting=default(Terraria.GameContent.PlayerSittingHelper); display.sleeping=default(Terraria.GameContent.PlayerSleepingHelper);
            // Native PlayerFrame's CCed exit follows SetMatch, visible accessories
            // and cape preparation, but precedes every dust/animation branch.
            // Freeze only this disposable copy while preparing that bounded half;
            // never run equipment effects, timers or any real player's frame.
            display.ResetVisibleAccessories(); display.UpdateDyes();
            display.frozen=true; display.isDisplayDollOrInanimate=true;
            try { display.PlayerFrame(); }
            finally { display.frozen=false; display.isDisplayDollOrInanimate=false; }
            // Leinfors shampoo's draw layer calls Dust.NewDust directly. Suppress
            // that particle-only flag on this copy; hair, colors and dyes remain.
            display.leinforsHair=false;
            // Vanilla already has a portrait illumination branch that preserves
            // actual skin/clothes/hair colors. Copy only cosmetic derived fields
            // above: debuff, honey, regen and other particle-producing simulation
            // flags must never be imported into BoringSetup's draw effects.
            display.socialIgnoreLight=true; display.isDisplayDollOrInanimate=false;
            display.isFullbright=false; display.opacityForAnimation=1;
            display.immuneAlpha=0; display.shimmerTransparency=0;
            Rebuilds++;
        }
        private static int Fingerprint(Player p)
        {
            unchecked
            {
                int h=p.hair*397+p.skinVariant;
                h=h*31+p.hairColor.GetHashCode(); h=h*31+p.eyeColor.GetHashCode(); h=h*31+p.skinColor.GetHashCode();
                h=h*31+p.shirtColor.GetHashCode(); h=h*31+p.underShirtColor.GetHashCode(); h=h*31+p.pantsColor.GetHashCode(); h=h*31+p.shoeColor.GetHashCode(); h=h*31+p.hairDye;
                // BitsByte's inherited ValueType hash does not reliably expose
                // its single byte on this runtime. Visibility is an actual input.
                h=h*31+p.head; h=h*31+p.body; h=h*31+p.legs; h=h*31+(byte)p.hideMisc;
                // Match the slots used by native PlayerFrame and UpdateDyes,
                // including sharing eligibility and priority across loadouts.
                h=h*31+p.CurrentLoadoutIndex; h=h*31+(p.extraAccessory?1:0); h=h*31+p.difficulty;
                for(int i=0;i<p.armor.Length;i++)h=Slot(h,p.GetEffectiveArmor(i));
                for(int i=0;i<p.dye.Length;i++)h=Slot(h,p.GetEffectiveDye(i));
                foreach(var item in p.miscEquips)h=Slot(h,item);
                foreach(var item in p.miscDyes)h=Slot(h,item);
                foreach(bool hidden in p.hideVisibleAccessory) h=h*31+(hidden?1:0);
                return h;
            }
        }
        private static int Slot(int h,Item item)
        {
            unchecked
            {
                if(item==null || item.IsAir)return h*31;
                h=h*31+item.type; h=h*31+item.prefix; return h*31+item.dye;
            }
        }
        internal void DrawHead(LegacyPlayerRenderer renderer,F5Rect rect,Matrix transform,int skin)
        {
            if(display==null)return;
            var pass=new CompanionPreviewPass(random,transform); Exception primary=null;
            string phase="head-measure";
            try
            {
                headLayout.Prepare(display,Rebuilds,skin,new Vector2(rect.Width,rect.Height));
                var device=Main.spriteBatch.GraphicsDevice;
                device.ScissorRectangle=F5ControlRenderer.ContentClip(rect,transform,device.ScissorRectangle);
                phase="head-draw";
                pass.Begin(transform);
                renderer.DrawPlayerHead(Main.Camera,display,headLayout.Anchor(rect),1,headLayout.Scale);
            }
            catch(Exception error) { primary=error; }
            finally { pass.Restore(primary); }
            if(primary!=null)Disable(phase,primary);
        }

        private void DrawPet(Vector2 feet,float scale,Matrix transform,bool measure)
        {
            if(petUnavailable)return;
            try { petPreview.Draw(display,feet,scale,transform); }
            catch(Exception error) when(!(error is PreviewRestoreFailure))
            {
                Disable(measure?"pet-measure":"pet-draw",error,true);
                if(!measure)showcaseRevision=-1;
            }
        }

        internal void DrawShowcase(LegacyPlayerRenderer renderer,F5Rect frame,Matrix transform,int generation)
        {
            if(display==null)return;
            var size=new Vector2(frame.Width,frame.Height);
            if(showcaseRevision!=Rebuilds||showcaseGeneration!=generation||showcaseSize!=size||!ReferenceEquals(showcaseAssets,Main.Assets))
            {
                // Measure the original public renderers' actual transformed
                // opaque layers once for this appearance/asset/frame identity.
                // The exact private-copy scope omits GPU submission only here.

                pendingLayers.Clear();
                using(var measurement=new CompanionPetPreviewHooks.Measurement(display){Preview=this})
                {
                    try { DrawBodyAt(renderer,Vector2.Zero,ShowcaseTargetScale,Matrix.Identity); }
                    catch(Exception error) when(!(error is PreviewRestoreFailure))
                    { Disable("body-measure",error);return; }
                    var body=measurement.Bounds;
                    measurement.Layer=0;
                    DrawPet(Vector2.Zero,ShowcaseTargetScale,Matrix.Identity,true);
                    var b=petUnavailable?body:measurement.Bounds;
                    if(b.X==Single.MaxValue)b=new Vector4(-16,-44,16,0);
                    float fit=Math.Min(1,Math.Min(Math.Max(1,frame.Width-16)/Math.Max(1,b.Z-b.X),Math.Max(1,frame.Height-16)/Math.Max(1,b.W-b.Y)));
                    showcaseScale=ShowcaseTargetScale*fit;showcaseCenter=new Vector2((b.X+b.Z)/2,(b.Y+b.W)/2)*fit;
                }
                showcaseRevision=Rebuilds;showcaseGeneration=generation;showcaseSize=size;showcaseAssets=Main.Assets;
#if DEBUG
                ShowcaseMeasurements++;
#endif
            }
            // The frame is fixed by layout. Move and, only when needed, fit the
            // whole native body/pet union inside it; never center clipped pixels.
            showcaseFeet=new Vector2(frame.X+frame.Width/2,frame.Y+frame.Height/2)-showcaseCenter;
            // Native player layers floor their unscaled positions. Fractional
            // feet then amplify that floor error by the showcase zoom, while
            // pets retain fractional coordinates. Snap the shared anchor once.
            showcaseFeet=new Vector2((float)Math.Round(showcaseFeet.X),(float)Math.Round(showcaseFeet.Y));
            DrawPet(showcaseFeet,showcaseScale,transform,false);
            try { DrawBodyAt(renderer,showcaseFeet,showcaseScale,transform); }
            catch(Exception error) when(!(error is PreviewRestoreFailure)) { Disable("body-draw",error); }
        }
        internal void DrawBodyAt(LegacyPlayerRenderer renderer,Vector2 feet,float scale,Matrix transform)
        {
            if(display==null) return;
            Vector2 position=feet-new Vector2(display.width/2f,display.height)+Main.screenPosition;
            // Some native glow layers sample Main.rand even without particles.
            // A private random stream keeps preview drawing out of world RNG.
            bool measuring=CompanionPetPreviewHooks.IsMeasuring;
            var pass=new CompanionPreviewPass(random,transform,!measuring); Exception primary=null;
            var previous=CompanionPetPreviewHooks.Rendering;
            try
            {
                // DrawPlayer renders its SpriteDrawBuffer immediately. Flush the
                // panel first and set that buffer's vertex transform to this UI
                // pass, rather than inheriting the world's camera matrix.
                if(!measuring)
                {
                    CompanionPetPreviewHooks.Rendering=this;
                    Main.spriteBuffer.ApplyDefaultSpriteEffect(pass.Rasterizer,transform);
                }
                renderer.DrawPlayer(Main.Camera,display,position,0,Vector2.Zero,0,scale);
            }
            catch(Exception error) { primary=error; throw; }
            finally { CompanionPetPreviewHooks.Rendering=previous;pass.Restore(primary); }
        }
    }
}
