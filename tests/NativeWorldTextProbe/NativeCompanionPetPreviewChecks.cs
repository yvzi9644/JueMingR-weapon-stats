using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Collections;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria.DataStructures;
using Terraria;
using Terraria.ID;
using Terraria.Utilities;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static class NativeCompanionPetPreviewChecks
    {
        [ThreadStatic] private static Projectile failingDummy;
        [ThreadStatic] private static Texture2D failingRead;
        [ThreadStatic] private static int readAttempts;
        private static void FailRead(Texture2D texture)
        {
            if(!ReferenceEquals(texture,failingRead))return;
            readAttempts++;
            throw new InvalidOperationException("fixture-readback");
        }
        [ThreadStatic] private static Player failingBody;
        [ThreadStatic] private static int bodyFailures,healthyDraws;
        private static void FailBody(Player drawPlayer)
        {
            if(!ReferenceEquals(drawPlayer,failingBody)){healthyDraws++;return;}
            bodyFailures++;
            throw new InvalidOperationException("fixture-body");
        }
        private const string Failure="private pet preview draw failure sentinel";
        private static void FailAfterPrepare(Projectile proj)
        {if(ReferenceEquals(proj,failingDummy))throw new InvalidOperationException(Failure);}
        private static void DrawPet(object preview,Matrix matrix)
        {Call(Get(preview,"Pet"),"Draw",Get(preview,"Display"),Get(preview,"showcaseFeet"),Get(preview,"showcaseScale"),matrix);}
        private static void AssertUnion(object window,object preview,bool own,ProbeGraphics graphics,Matrix matrix)
        {
            // Draw the actual complete body + pet on a transparent full canvas,
            // without the window's frame clip: clipped pixels cannot pass fit.
            var pixels=graphics.Pixels(()=>{DrawPet(preview,matrix);Call(preview,"DrawBodyAt",Get(window,"portraits"),Get(preview,"showcaseFeet"),Get(preview,"showcaseScale"),matrix);},matrix,Main.screenWidth,Main.screenHeight);
            int minX=Main.screenWidth,minY=Main.screenHeight,maxX=0,maxY=0,count=0;
            for(int y=0;y<Main.screenHeight;y++)for(int x=0;x<Main.screenWidth;x++)if(pixels[y*Main.screenWidth+x].A>20){count++;minX=Math.Min(minX,x);maxX=Math.Max(maxX,x);minY=Math.Min(minY,y);maxY=Math.Max(maxY,y);}
            var frame=Get(window,own?"ownerShowcase":"companionShowcase");float scale=matrix.M11;
            float left=(float)Get(frame,"X")*scale,top=(float)Get(frame,"Y")*scale,right=(float)Get(frame,"Right")*scale,bottom=(float)Get(frame,"Bottom")*scale;
            float dx=(minX+maxX)/2f-(left+right)/2,dy=(minY+maxY)/2f-(top+bottom)/2;
            Console.WriteLine("SHOWCASE-UNION owner="+own+" pet="+(GetOptional(Get(preview,"Pet"),"Dummy")!=null)+" pixels="+count+" center-delta="+dx+","+dy+" bounds="+minX+","+minY+".."+maxX+","+maxY+" scale="+Get(preview,"showcaseScale"));
            Require(count>60&&Math.Abs(dx)<=3&&Math.Abs(dy)<=3&&minX>=left+6*scale-1&&maxX<=right-6*scale+1&&minY>=top+6*scale-1&&maxY<=bottom-6*scale+1,"unclipped actual body/pet pixel union is centered in the fixed frame with visible inner margin");
        }
        private static void ExceptionBoundary(object window,object preview,bool own,ProbeGraphics graphics,Matrix matrix)
        {
            var pet=Get(preview,"Pet");var display=(Player)Get(preview,"Display");
            var position=display.position;var random=Main.rand;var entity=Main.CurrentDrawnEntity;
            int shader=Main.CurrentDrawnEntityShader,mount=Mount.currentShader;var light=Lighting.GetColor(20,20);
            Require(light!=Color.White,"exception probe uses real non-menu lighting so leaked white-light scope is detectable");
            var guard=new Harmony("JueMingR.Tests.CompanionPetPreviewFailure");
            var other=Get(window,own?"companionPreview":"ownerPreview");
            int otherDraws=(int)Get(Get(other,"Pet"),"Draws");
            try
            {
                failingDummy=(Projectile)Get(pet,"Dummy");
                guard.Patch(AccessTools.Method(typeof(Main),"PrepareDrawnProjectileDrawing"),postfix:new HarmonyMethod(typeof(NativeCompanionPetPreviewChecks),nameof(FailAfterPrepare)));
                Set(preview,"showcaseRevision",-1);
                graphics.Render(()=>Call(window,"Draw"),matrix);
                Require((bool)Get(preview,"petUnavailable") && GetOptional(pet,"Dummy")==null &&
                    ReferenceEquals(Get(preview,"Display"),display) && ReferenceEquals(Main.rand,random)&&display.position==position&&
                    ReferenceEquals(Main.CurrentDrawnEntity,entity)&&Main.CurrentDrawnEntityShader==shader&&
                    Mount.currentShader==mount&&Lighting.GetColor(20,20)==light,
                    "real native pet exception retires only its dummy and restores RNG/display/entity/shader/mount/lighting");
                int builds=(int)Get(pet,"Rebuilds"),measures=(int)Get(preview,"ShowcaseMeasurements");
                for(int n=0;n<8;n++)graphics.Render(()=>Call(window,"Draw"),matrix);
                Require((int)Get(pet,"Rebuilds")==builds && (int)Get(preview,"ShowcaseMeasurements")==measures &&
                    (int)Get(Get(other,"Pet"),"Draws")>otherDraws && (bool)Get(window,"Visible"),
                    "held bad pet never retries, other actor still renders");
            }
            finally {failingDummy=null;guard.UnpatchAll(guard.Id);}
            // Render's successful End above, then a fresh native Draw, prove the
            // interrupted private SpriteBatch was replaced with its caller pass.
            var hooks=preview.GetType().Assembly.GetType("JueMingR.TerrariaHost.F5.CompanionPetPreviewHooks",true);
            Require(hooks.GetField("measuring",BindingFlags.Static|BindingFlags.NonPublic).GetValue(null)==null,"failed native measurement returns its exact body/pet capture scope");
            var source=(Player)Get(preview,"source");
            source.hideMisc[0]=true;
            try {graphics.Render(()=>Call(window,"Draw"),matrix);}
            finally {source.hideMisc[0]=false;}
            graphics.Render(()=>Call(window,"Draw"),matrix);
            Require(!(bool)Get(preview,"petUnavailable") && GetOptional(pet,"Dummy")!=null,
                "real hide/show edge after the fault re-admits the pet");
            Console.WriteLine("PASS exact native pet draw exception isolated, caller SpriteBatch/matrix and every borrowed draw scope restored.");
        }
        private static void BoundsAndAppearance(object window,ProbeGraphics graphics,Player owner,Matrix matrix)
        {
            var preview=Get(window,"ownerPreview");
            var layout=Get(preview,"headLayout");
            var method=AccessTools.Method(layout.GetType(),"AddBounds");
            var sentinel=new Vector4(float.MaxValue,float.MaxValue,float.MinValue,float.MinValue);
            Func<Texture2D,Rectangle?,Vector4> bounds=(texture,source)=>{
                var layer=new DrawData(texture,Vector2.Zero,source,Color.White,0,Vector2.Zero,Vector2.One,SpriteEffects.None,0);
                object[] args={sentinel,layer,preview,0,"fixture"};
                method.Invoke(null,args);return (Vector4)args[0];
            };
            using(var texture=new Texture2D(Main.spriteBatch.GraphicsDevice,40,56))
            {
                var pixels=new Color[40*56];pixels[40*5+4]=Color.White;texture.SetData(pixels);
                foreach(var frame in new[]{new Rectangle(0,0,40,0),new Rectangle(3,7,0,49),new Rectangle(0,5,40,0),
                    new Rectangle(-1,0,40,56),new Rectangle(0,0,-1,1),new Rectangle(int.MaxValue,0,4,1),new Rectangle(0,0,40,57)})
                    Require(bounds(texture,frame)==sentinel,"zero/invalid native area contributes no pixels");
                Require(bounds(texture,null)==new Vector4(4,5,5,6),"absent source reads full texture and uses true alpha");
                texture.Dispose();
                Require(bounds(texture,null)==sentinel,"disposed texture is never read or used from cache");
            }
            var guard=new Harmony("JueMingR.Tests.CompanionAlpha");
            using(var texture=new Texture2D(Main.spriteBatch.GraphicsDevice,40,56))
            try
            {
                failingRead=texture;readAttempts=0;
                guard.Patch(AccessTools.Method(layout.GetType(),"ReadOpaque"),prefix:new HarmonyMethod(typeof(NativeCompanionPetPreviewChecks),nameof(FailRead)));
                for(int n=0;n<8;n++)
                    Require(bounds(texture,null)==new Vector4(0,0,40,56),"failed alpha read leaves safe geometry");
                Require(readAttempts==1,"failed texture is not re-read every frame");
            }
            finally {failingRead=null;guard.UnpatchAll(guard.Id);}
            var original=owner.armor[3];var shared=owner.Loadouts[1].Armor[3];var dye=owner.Loadouts[1].Dye[3];
            var priorDye=owner.dye[3];bool hidden=owner.hideVisibleAccessory[3];
            var shell=Get(window,"CreationShell");var generation=Get(Get(window,"renderer"),"Generation");
            Action prepare=()=>Call(preview,"Prepare",owner,shell,"owner",generation);
            try
            {
                owner.hideVisibleAccessory[3]=false;
                owner.dye[3]=new Item();owner.armor[3]=new Item();
                owner.Loadouts[1].Armor[3]=new Item();owner.Loadouts[1].Armor[3].SetDefaults(ItemID.ObsidianSkull);
                owner.Loadouts[1].Dye[3]=new Item();owner.Loadouts[1].Dye[3].SetDefaults(ItemID.RedDye);
                prepare();int builds=(int)Get(preview,"Rebuilds");
                owner.Loadouts[1].Armor[3].favorited=true;prepare();
                Require((int)Get(preview,"Rebuilds")==builds+1 && ((Player)Get(preview,"Display")).GetEffectiveArmor(3).type==ItemID.ObsidianSkull,
                    "a different loadout enables the effective shared accessory without local slot changes");
                owner.Loadouts[1].Dye[3].favorited=true;prepare();
                Require((int)Get(preview,"Rebuilds")==builds+2 && ((Player)Get(preview,"Display")).GetEffectiveDye(3).type==ItemID.RedDye,
                    "shared dye alone invalidates the visual copy");
                owner.Loadouts[1].Armor[3].favorited=owner.Loadouts[1].Dye[3].favorited=false;
                prepare();for(int n=0;n<64;n++)prepare();
                Require((int)Get(preview,"Rebuilds")==builds+3 && ((Player)Get(preview,"Display")).GetEffectiveArmor(3).IsAir,
                    "unsharing recovers once, stable frames do not rebuild");
                foreach(int id in new[]{ItemID.ObsidianSkull,ItemID.LavaSkull,ItemID.MoltenSkullRose,ItemID.ObsidianSkullRose})
                {
                    owner.armor[3].SetDefaults(id);
                    int face=owner.armor[3].faceSlot;
                    graphics.LoadTexture("AccFace","Images/Acc_Face_"+face,face);
                    prepare();
                    var display=(Player)Get(preview,"Display");
                    display.GetHairSettings(out _,out _,out bool hide,out _,out _);
                    Require(hide && display.faceHead==face,"native skull accessory hides hair "+id);
                    graphics.Render(()=>Call(preview,"DrawShowcase",Get(window,"portraits"),Get(window,"ownerShowcase"),matrix,generation),matrix);
                    var actual=((IEnumerable)Get(Get(window,"portraits"),"_drawData")).Cast<DrawData>().ToArray();
                    Require(actual.Any(layer=>layer.sourceRect?.Width==40 && layer.sourceRect?.Height==0 && layer.color.A!=0) &&
                        actual.Any(layer=>layer.sourceRect?.Height>0 && layer.color.A!=0),"real skull emits mixed empty and visible native layers "+id);
                    Require(ReferenceEquals(GetOptional(preview,"Display"),display) && !(bool)Get(shell,"Failed"),
                        "native hidden hair survives real player rendering for skull "+id);
                }
                owner.hideVisibleAccessory[3]=true;prepare();
                ((Player)Get(preview,"Display")).GetHairSettings(out _,out _,out bool hiddenHair,out _,out _);
                Require(!hiddenHair,"hidden accessory cannot keep a previous skull's suppression");
            }
            finally
            {
                owner.armor[3]=original;owner.dye[3]=priorDye;owner.hideVisibleAccessory[3]=hidden;
                owner.Loadouts[1].Armor[3]=shared;owner.Loadouts[1].Dye[3]=dye;prepare();
            }
            Console.WriteLine("PASS zero-area, alpha, shared appearance, four native skull accessories and hidden control.");
        }
        internal static void Run(object window,ProbeGraphics graphics,Player owner,Player ai,string output,Matrix? projection=null)
        {
            Matrix matrix=projection??Main.UIScaleMatrix;
            graphics.LoadItemTextures(new int[]{ItemID.Carrot,ItemID.ZephyrFish});
            graphics.LoadTexture("Projectile","Images/Projectile_111",111);graphics.LoadTexture("Projectile","Images/Projectile_380",380);
            var ownerItem=owner.miscEquips[0];var aiItem=ai.miscEquips[0];bool ownerHidden=owner.hideMisc[0],aiHidden=ai.hideMisc[0];
            var players=Main.player.ToArray();var projectiles=Main.projectile.ToArray();var mouse=Main.mouseItem;var random=Main.rand;
            var ownerPosition=owner.position;var aiPosition=ai.position;int afk=owner.afkCounter,timer=owner.miscCounter;
            int dust=Main.dust.Count(d=>d!=null&&d.active),gore=Main.gore.Count(g=>g!=null&&g.active);
            var entity=Main.CurrentDrawnEntity;int shader=Main.CurrentDrawnEntityShader,mount=Mount.currentShader;
            var screen=new Vector2(Main.screenWidth,Main.screenHeight);int layouts=(int)Get(window,"LayoutBuilds");
            try
            {
                owner.miscEquips[0]=new Item();owner.miscEquips[0].SetDefaults(ItemID.Carrot);
                ai.miscEquips[0]=new Item();ai.miscEquips[0].SetDefaults(ItemID.ZephyrFish);owner.hideMisc[0]=ai.hideMisc[0]=false;
                Main.rand=new UnifiedRandom(9519);var expected=new UnifiedRandom(9519);
                Call(window,"Prepare",matrix,screen);
                graphics.Image(Path.Combine(output,"companion-native-equipped-pets.png"),()=>Call(window,"Draw"),matrix,Main.screenWidth,Main.screenHeight);
                foreach(bool own in new[]{true,false})
                {
                    var preview=Get(window,own?"ownerPreview":"companionPreview");var display=(Player)Get(preview,"Display");var pet=Get(preview,"Pet");var dummy=(Projectile)Get(pet,"Dummy");
                    Require(dummy.owner==255&&dummy.isAPreviewDummy&&dummy.type==(own?111:380)&&!Main.projectile.Contains(dummy)&&!ReferenceEquals(display,own?owner:ai),"equipped pet owns an original detached preview dummy and detached visual owner");
                    var frame=Get(window,own?"ownerShowcase":"companionShowcase");var resources=Get(window,own?"ownerHero":"companionHero");
                    Require((float)Get(resources,"Right")+7<=(float)Get(frame,"X"),"pet showcase has a real gap from resource text/icons/bars");
                    var pixels=graphics.Pixels(()=>DrawPet(preview,matrix),matrix,Main.screenWidth,Main.screenHeight);
                    int minX=Main.screenWidth,minY=Main.screenHeight,maxX=0,maxY=0,count=0;
                    for(int y=0;y<Main.screenHeight;y++)for(int x=0;x<Main.screenWidth;x++)if(pixels[y*Main.screenWidth+x].A>20){count++;minX=Math.Min(minX,x);maxX=Math.Max(maxX,x);minY=Math.Min(minY,y);maxY=Math.Max(maxY,y);}
                    float scale=matrix.M11;
                    Require(count>25&&minX>=(float)Get(frame,"X")*scale-1&&maxX<=(float)Get(frame,"Right")*scale+1&&minY>=(float)Get(frame,"Y")*scale-1&&maxY<=(float)Get(frame,"Bottom")*scale+1,"actual native pet pixels fit the dedicated dark showcase without covering resources/name/tabs");
                    Console.WriteLine("PET-PIXELS owner="+own+" type="+dummy.type+" pixels="+count+" bounds="+minX+","+minY+".."+maxX+","+maxY);
                    AssertUnion(window,preview,own,graphics,matrix);if(own){ExceptionBoundary(window,preview,own,graphics,matrix);AssertUnion(window,preview,own,graphics,matrix);}
                    int rebuilds=(int)Get(pet,"Rebuilds"),measurements=(int)Get(preview,"ShowcaseMeasurements");for(int i=0;i<4;i++)graphics.Render(()=>Call(window,"Draw"),matrix);
                    Require((int)Get(pet,"Rebuilds")==rebuilds&&(int)Get(preview,"ShowcaseMeasurements")==measurements,"stable pet presentation reuses the native dummy and performs no layer measurement/readback");
                }
                Require((int)Get(window,"LayoutBuilds")==layouts,"equipping/hiding a preview pet does not rebuild static controls or retire valid input");
                Require(Main.rand.Next()==expected.Next()&&Main.player.SequenceEqual(players)&&Main.projectile.SequenceEqual(projectiles)&&ReferenceEquals(Main.mouseItem,mouse),"native pet drawing preserves world RNG/player/projectile arrays and mouse item");
                Require(owner.position==ownerPosition&&ai.position==aiPosition&&owner.afkCounter==afk&&owner.miscCounter==timer&&Main.dust.Count(d=>d!=null&&d.active)==dust&&Main.gore.Count(g=>g!=null&&g.active)==gore,"pet previews do not advance real bodies, timers or world particles");
                Require(ReferenceEquals(Main.CurrentDrawnEntity,entity)&&Main.CurrentDrawnEntityShader==shader&&Mount.currentShader==mount,"native pet scope restores shared draw entity/shader and mount state");
                var ownerPreview=Get(window,"ownerPreview");var aiPreview=Get(window,"companionPreview");var aiDummy=Get(Get(aiPreview,"Pet"),"Dummy");
                var equippedOwner=owner.miscEquips[0];owner.hideMisc[0]=true;Call(window,"Prepare",matrix,screen);
                graphics.Image(Path.Combine(output,"companion-native-equipped-pet-hidden.png"),()=>Call(window,"Draw"),matrix,Main.screenWidth,Main.screenHeight);
                var hidden=graphics.Pixels(()=>DrawPet(ownerPreview,matrix),matrix,Main.screenWidth,Main.screenHeight);
                Require(GetOptional(Get(ownerPreview,"Pet"),"Dummy")==null&&hidden.All(c=>c.A==0)&&ReferenceEquals(Get(Get(aiPreview,"Pet"),"Dummy"),aiDummy),"native hideMisc clears this owner's dummy and actual pet pixels while the other dummy stays unchanged");
                AssertUnion(window,ownerPreview,true,graphics,matrix);
                owner.hideMisc[0]=false;Call(window,"Prepare",matrix,screen);
                graphics.Image(Path.Combine(output,"companion-native-equipped-pet-restored.png"),()=>Call(window,"Draw"),matrix,Main.screenWidth,Main.screenHeight);
                var restored=graphics.Pixels(()=>DrawPet(ownerPreview,matrix),matrix,Main.screenWidth,Main.screenHeight);
                Require(restored.Count(c=>c.A>20)>25&&((Projectile)Get(Get(ownerPreview,"Pet"),"Dummy")).type==111&&ReferenceEquals(owner.miscEquips[0],equippedOwner)&&ReferenceEquals(Get(Get(aiPreview,"Pet"),"Dummy"),aiDummy),"unhiding restores the same equipped pet source without replacing or rebuilding the other character's dummy");
                Require((int)Get(window,"LayoutBuilds")==layouts,"hide/show changes only local display and preserves static controls");
            }
            finally
            {
                owner.miscEquips[0]=ownerItem;ai.miscEquips[0]=aiItem;owner.hideMisc[0]=ownerHidden;ai.hideMisc[0]=aiHidden;Main.rand=random;
                Call(window,"Prepare",matrix,screen);graphics.Render(()=>Call(window,"Draw"),matrix);
            }
            Console.WriteLine("PASS original equipped bunny/flying-fish preview dummies, native animations/draw, dark frame bounds, visibility, static work and real-owner/world isolation; no pet Spawn/AI/Update.");
        }
        internal static void Showcase(object context,ProbeGraphics graphics,string output)
        {
            // Same finite native startup/graphics/window consumers as the full
            // visual leaf; this focused entry has no creator/Journey/input run.
            NativeCombatAimChecks.Initialize();
            Main.spawnTileX=60;Main.spawnTileY=58;Main.leftWorld=Main.topWorld=0;Main.rightWorld=Main.maxTilesX*16;Main.bottomWorld=Main.maxTilesY*16;
            for(int x=2;x<118;x++){Main.tile[x,60].active(true);Main.tile[x,60].type=TileID.Stone;}
            new Harmony("JueMingR.Tests.QuickItemOutlets").Unpatch(AccessTools.Method(typeof(Player),"Spawn"),HarmonyPatchType.Prefix,"JueMingR.Tests.QuickItemOutlets");
            NativeCompanionCoreLifecycleChecks.PrepareHuman();graphics.LoadCompanionAssets();
            var shell=Get(context,"Shell");var host=Get(context,"Companions");var window=Get(shell,"CompanionUi");var archive=Get(host,"profiles");
            NativeQuickItemChecks.Until(()=>{Call(context,"UpdateRuntime");return (bool)Get(archive,"Ready");});
            Require((bool)Call(host,"Create","居中队友"),"focused showcase uses a real saved AI archive");
            NativeQuickItemChecks.Until(()=>{Call(host,"Update",(ulong)Main.GameUpdateCount);return ((IEnumerable)Get(host,"Profiles")).Cast<object>().Any();});
            var id=(Guid)Get(((IEnumerable)Get(host,"Profiles")).Cast<object>().Last(),"Id");
            NativeQuickItemChecks.Until(()=>{Call(host,"Update",(ulong)Main.GameUpdateCount);return (bool)Call(archive,"IsSaved",id);});
            var owner=Main.LocalPlayer;var ai=(Player)Call(host,"GetBody",id);
            graphics.LoadItemTextures(owner.inventory.Concat(ai.inventory).Where(i=>i!=null&&!i.IsAir).Select(i=>i.type).Distinct());
            var renderer=Get(shell,"renderer");string name=owner.name,style=Main.ResourceSetsManager.ActiveSetKeyName;
            int[] stats={owner.statLife,owner.statLifeMax,owner.statLifeMax2,owner.statMana,owner.statManaMax,owner.statManaMax2};
            try
            {
                owner.name="验证主人";owner.statLife=463;owner.statLifeMax=500;owner.statLifeMax2=600;owner.statMana=371;owner.statManaMax=200;owner.statManaMax2=400;
                Main.screenWidth=1280;Main.screenHeight=800;Terraria.GameInput.PlayerInput.CacheOriginalScreenDimensions();Main.UIScale=1;
                Call(renderer,"RefreshResources");Call(renderer,"Prepare",Get(shell,"State"),1280f,800f,1f);
                Call(Main.ResourceSetsManager,"SetActive","HorizontalBarsWithFullText");Call(window,"Toggle",Get(Get(Get(shell,"State"),"Layout"),"Viewport"));Set(window,"selected",id);Set(window,"page",0);
                Call(window,"Prepare",Matrix.Identity,new Vector2(1280,800));
                graphics.Image(Path.Combine(output,"companion-showcase-empty.png"),()=>Call(window,"Draw"),Matrix.Identity,1280,800);
                AssertUnion(window,Get(window,"ownerPreview"),true,graphics,Matrix.Identity);AssertUnion(window,Get(window,"companionPreview"),false,graphics,Matrix.Identity);
                BoundsAndAppearance(window,graphics,owner,Matrix.Identity);
                var previous=ai.armor[3];bool hidden=ai.hideVisibleAccessory[3];
                var right=Get(window,"companionPreview");
                try
                {
                    ai.armor[3]=new Item();ai.armor[3].SetDefaults(ItemID.ObsidianSkull);
                    ai.hideVisibleAccessory[3]=false;
                    int prior=(int)Get(right,"ShowcaseMeasurements");
                    graphics.LoadItemTextures(new[]{(int)ItemID.ObsidianSkull});
                    graphics.Render(()=>Call(shell,"DrawLayer"),Matrix.Identity);
                    Require(!(bool)Get(shell,"Failed") && (bool)Get(window,"Visible") &&
                        (int)Get(right,"ShowcaseMeasurements")==prior+1 &&
                        ((Player)Get(right,"Display")).faceHead==ai.armor[3].faceSlot &&
                        GetOptional(Get(window,"ownerPreview"),"Display")!=null,
                        "actual F5 draw measures a selected AI skull on the right while retaining both bodies");
                    var guard=new Harmony("JueMingR.Tests.CompanionBody");
                    var old=(Player)Get(right,"Display");
                    try
                    {
                        failingBody=old;bodyFailures=healthyDraws=0;
                        guard.Patch(AccessTools.Method(Get(window,"portraits").GetType(),"DrawPlayer"),
                            prefix:new HarmonyMethod(typeof(NativeCompanionPetPreviewChecks),nameof(FailBody)));
                        for(int n=0;n<8;n++)graphics.Render(()=>Call(shell,"DrawLayer"),Matrix.Identity);
                        Require(bodyFailures==1 && healthyDraws>=8 && GetOptional(right,"Display")==null &&
                            !(bool)Get(shell,"Failed") && (bool)Get(window,"Visible"),
                            "a single failed right body retires its copy while the left and manager keep drawing");
                    }
                    finally {failingBody=null;guard.UnpatchAll(guard.Id);}
                    ai.hideVisibleAccessory[3]=true;
                    graphics.Render(()=>Call(shell,"DrawLayer"),Matrix.Identity);
                    Require(GetOptional(right,"Display")!=null && !ReferenceEquals(old,Get(right,"Display")),
                        "changed appearance restores a fresh AI body after real native drawing failed");
                }
                finally { ai.armor[3]=previous;ai.hideVisibleAccessory[3]=hidden; }
                Run(window,graphics,owner,ai,output);
                Main.screenWidth=840;Main.screenHeight=640;Terraria.GameInput.PlayerInput.CacheOriginalScreenDimensions();var matrix=Matrix.CreateScale(1.5f);
                Call(window,"Prepare",matrix,new Vector2(840,640));
                foreach(bool own in new[]{true,false}) {var frame=Get(window,own?"ownerShowcase":"companionShowcase");var view=Get(window,own?"ownerView":"companionView");Require((float)Get(frame,"Right")<=(float)Get(view,"Right")-11.9f,"focused narrow showcase keeps its right inner margin");}
                graphics.Image(Path.Combine(output,"companion-showcase-narrow-empty.png"),()=>Call(window,"Draw"),matrix,840,640);
                AssertUnion(window,Get(window,"ownerPreview"),true,graphics,matrix);AssertUnion(window,Get(window,"companionPreview"),false,graphics,matrix);
                string narrow=Path.Combine(output,"narrow");Directory.CreateDirectory(narrow);Run(window,graphics,owner,ai,narrow,matrix);
                var preview=Get(window,"ownerPreview");var pet=Get(preview,"Pet");int draws=(int)Get(pet,"Draws"),measures=(int)Get(preview,"ShowcaseMeasurements");
                Call(window,"Close");for(int i=0;i<4;i++){Call(window,"Prepare",matrix,new Vector2(840,640));graphics.Render(()=>Call(window,"Draw"),matrix);}
                Require(GetOptional(pet,"Dummy")==null&&GetOptional(preview,"showcaseAssets")==null&&(int)Get(pet,"Draws")==draws&&(int)Get(preview,"ShowcaseMeasurements")==measures,"closed showcase clears owned dummies/asset lease and performs zero drawing or layer measurement");
            }
            finally {Call(window,"Close");owner.name=name;owner.statLife=stats[0];owner.statLifeMax=stats[1];owner.statLifeMax2=stats[2];owner.statMana=stats[3];owner.statManaMax=stats[4];owner.statManaMax2=stats[5];Call(Main.ResourceSetsManager,"SetActive",style);}
            Console.WriteLine("PASS fixed showcase actual unclipped unions: no pet/Bunny/Zephyr, default+narrow centering/fit, stable/closed zero measurement and exception isolation; no creation/Journey/multiplayer rerun.");
        }
    }
}
