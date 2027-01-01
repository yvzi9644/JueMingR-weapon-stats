using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using HarmonyLib;
using JueMingR.Features.Blueprint;
using JueMingR.Infrastructure.Blueprint;
using JueMingR.Infrastructure.Storage;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.GameContent;
using Terraria.GameInput;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    // Only the device textures, final SpriteBatch calls and native interface
    // callbacks use CPU stand-ins. No window, pass or commit receipt is injected.
    internal static class NativeBlueprintFollowChecks
    {
        private const BindingFlags F = BindingFlags.Instance|BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.Public;
        private static int crosses, sprites;
        private static Texture2D tile;
        private static List<Rectangle> trackDraws;
        private static bool Draw(object[] __args)
        {
            if (__args[0] == tile && tile != null)
            {
                sprites++;
                if (trackDraws != null && __args[2] is Rectangle source) trackDraws.Add(source);
            }
            if (__args[1] is Rectangle rect && rect.Width == 13 && rect.Height == 2) crosses++;
            return false;
        }
        private static bool Texture(ref Texture2D __result) { __result = tile; return false; }

        private static LibraryEntry Dense(LibraryState library,byte wires)
        {
            var token=new CaptureToken(Guid.NewGuid(),1,1,1); var handle=new ContentHandle(token.OperationId);
            void Complete(bool accepted,LibraryCommandKind kind,int bound=0)
            {
                Require(accepted,"dense fixture command accepted: "+kind);
                long command=library.AcceptedCommandId, processed=0, progressAt=0;
                var clock=System.Diagnostics.Stopwatch.StartNew();
                LibraryReceipt receipt;
                while(true)
                {
                    library.Pump();
                    long current=library.Snapshot.ProcessedItems;
                    if(bound>0)
                    {
                        Require(current>=processed && current<=bound,"dense fixture block work: "+kind);
                        if(current>processed){processed=current;progressAt=clock.ElapsedMilliseconds;}
                    }
                    if(library.TryTakeReceipt(out receipt))break;
                    if(clock.ElapsedMilliseconds-progressAt>8000 || clock.ElapsedMilliseconds>60000)
                        throw new TimeoutException($"dense {kind} progress={processed}/{bound}");
                    System.Threading.Thread.Sleep(2);
                }
                Require(receipt.CommandId==command && receipt.Kind==kind &&
                    receipt.Status==(kind==LibraryCommandKind.Create?LibraryStatus.Saved:LibraryStatus.Completed),
                    "dense fixture "+kind+": "+receipt.Error);
                if(bound>0)Console.WriteLine($"Follow {kind} processed={processed}/{bound} ms={clock.ElapsedMilliseconds}");
            }
            Complete(library.TryBeginStage(token),LibraryCommandKind.BeginStage);
            for(int y=0;y<256;y+=8)
            {
                var cells=new CaptureCell[2048];
                for(int i=0;i<cells.Length;i++) cells[i]=new CaptureCell { X=i%256,Y=y+i/256,
                    Layers=CaptureLayer.Tile|CaptureLayer.Wire|CaptureLayer.Actuator,TileType=1,Wires=wires,Actuator=true };
                Complete(library.TryAppendChunk(handle,new CaptureChunk(cells,cells.Length)),LibraryCommandKind.AppendChunk);
            }
            // 32 blocks. Seal merges and validates twice, then validates the final
            // draft. Create measures, copies and validates before and after promotion.
            Complete(library.TrySealDraft(handle,new CaptureSummary {Width=256,Height=256,ContentCount=65536}),LibraryCommandKind.SealDraft,32*5);
            Complete(library.TryCreate(handle,"密集"+wires,token),LibraryCommandKind.Create,32*4);
            Require(library.TryList(7700,0,token.OperationId),"dense list accepted");
            return NativeBlueprintLibraryWait.AcceptedList(library,"dense "+wires).Page.Entries.Single(e=>e.AssetId==token.OperationId);
        }

        internal static void Run(object context)
        {
            var host = Get(context,"Blueprint"); var input = Get(context,"Input"); var layer = Get(host,"World");
            var pointer = Get(host,"Pointer"); var field = pointer.GetType().GetField("current",F);
            var original = field.GetValue(null); var position = Main.screenPosition;
            var zoom = Main.GameViewMatrix; var scale = PlayerInput.RawMouseScale;
            var pixel = TextureAssets.MagicPixel; var batch = Main.spriteBatch;
            int sw=Main.screenWidth, sh=Main.screenHeight; float gravity=Main.LocalPlayer.gravDir;
            var oldLibrary = Get(host,"Library"); var oldHistory = Get(host,"projectionHistory");
            var world = Main.ActiveWorldFileData;
            var patch = new Harmony("JueMingR.Tests.FollowWorld");
            string root=Path.Combine(Terraria.Program.SavePath,"follow");
            var library = new LibraryState(new FileBlueprintLibrary(Path.Combine(root,"templates")));
            BlueprintSceneHistory Owner() => new BlueprintSceneHistory(scope=>new AtomicFileDocument(Path.Combine(root,scope,"scene.bin"),Int32.MaxValue,true));
            var history=Owner();
            void Set(string key,object value) => host.GetType().GetField(key,F).SetValue(host,value);
            void Menu() { Main.gameMenu=true; Call(context,"UpdateRuntime"); }
            void Step() { NativeQuickItemChecks.Sample(input,Array.Empty<Keys>()); NativeQuickItemChecks.BeginWorldStep(); Call(context,"UpdateRuntime"); Call(host,"Poll"); }
            void Enter() { Main.gameMenu=false; NativeQuickItemChecks.Until(()=>{Step();return (bool)Get(host,"ProjectionPersistenceReady");}); }
            string Mode() => Get(host,"ProjectionMode").ToString();
            object[] Scene() => ((IEnumerable)Get(host,"ProjectionScene")).Cast<object>().ToArray();
            void Hook(string name,params object[] args) => pointer.GetType().GetMethod(name,F).Invoke(null,args);
            int mouse=0;
            void Frame(bool left,bool draw=true,bool covered=false)
            {
                Main.LocalPlayer.mouseInterface=Main.mouseText=false;
                PlayerInput.MouseInfo=new MouseState(mouse,328,0,left?ButtonState.Pressed:ButtonState.Released,
                    ButtonState.Released,ButtonState.Released,ButtonState.Released,ButtonState.Released);
                Main.mouseLeft=left;Main.mouseRight=false;
                Call(input,"BeginUpdate"); FocusHelper.IsSelectedApplication=true;
                var buttons=new List<string>(); if(left)buttons.Add("Mouse1");
                Call(input,"AfterNativeMouse",buttons); PlayerInput.Triggers.Reset(); PlayerInput.Triggers.Current.MouseLeft=left;
                Call(input,"AfterMapping");Main.keyState=new KeyboardState();Call(input,"AfterKeyboardRefresh");
                Call(host,"ProcessInput");
                if(!draw)return;
                Call(Get(layer,"geometry"),"BeginTick"); Call(layer,"Draw");
                Hook("Begin");Main.mouseText=covered;Hook("Boundary");Hook("Resources",true);Hook("End",true);Main.mouseText=false;
            }
            Menu();
            var isolated=NativeBlueprintWorldMatchChecks.EmptyWorld(host,1200,512);
            try
            {
                Set("<Library>k__BackingField",library); Set("projectionHistory",history);
                Main.ActiveWorldFileData=new Terraria.IO.WorldFileData(Path.Combine(root,"s.wld"),false){UniqueId=Guid.NewGuid()};
                Enter(); Call(Get(context,"Shell"),"CloseAndSubmitPosition");
                NativeBlueprintWorldMatchChecks.InitializeMetadata();
                foreach(var method in typeof(SpriteBatch).GetMethods().Where(m=>m.Name=="Draw"))
                    patch.Patch(method,prefix:new HarmonyMethod(typeof(NativeBlueprintFollowChecks),nameof(Draw)));
                Main.spriteBatch=(SpriteBatch)FormatterServices.GetUninitializedObject(typeof(SpriteBatch));GC.SuppressFinalize(Main.spriteBatch);
                TextureAssets.MagicPixel=NativeTargetMotionInputChecks.CpuTexture(1,1);
                var loaded=NativeTargetMotionInputChecks.CpuTexture(4096,4096);
                Main.screenWidth=960; Main.screenHeight=640; Main.LocalPlayer.gravDir=1;
                Main.GameViewMatrix=new Terraria.Graphics.SpriteViewMatrix(null);
                Main.GameViewMatrix.SetViewportOverride(new Viewport(0,0,960,640)); PlayerInput.RawMouseScale=Vector2.One;
                Main.screenPosition=new Vector2(500*16,20*16);field.SetValue(null,pointer);
                foreach(int width in new[]{89,641})
                {
                    var entry=NativeBlueprintPlacementChecks.Seed(library,width,1,"空心"+width);
                    NativeQuickItemChecks.Sample(input,Array.Empty<Keys>());
                    Require((bool)Call(host,"Place",entry),"open sparse library entry");
                    NativeQuickItemChecks.Until(()=>{Call(host,"Poll");return Mode()=="Following";});
                    var candidate=Get(host,"ProjectionCandidate");var renderer=Get(candidate,"Renderer");
                    if(width==89)patch.Patch(renderer.GetType().GetMethod("Resolve",F),prefix:new HarmonyMethod(typeof(NativeBlueprintFollowChecks),nameof(Texture)));
                    mouse=(width==89?48:30)*16+8;crosses=sprites=0;tile=null;
                    Frame(false);Frame(false);
                    Frame(true);Frame(true);
                    Require(Mode()=="Following" && crosses>0,"a cross cannot certify unread source windows");
                    NativeQuickItemChecks.Until(()=>{Call(host,"Poll");Frame(true);return GetOptional(candidate,"Window")!=null && !(bool)Get(candidate,"WindowPending");});
                    Frame(false);Frame(false);
                    if(width==89)
                    {
                        Frame(true);Frame(true);
                        Require(Mode()=="Following" && sprites==0,"visible tile with missing texture cannot be confirmed");
                        tile=loaded.Value;Frame(true);Frame(true);
                        Require(Mode()=="Following" && sprites>0,"valid texture cannot replay a missed press");
                    }
                    else
                    {
                        int Cores() => ((IDictionary)Get(candidate,"Windows")).Count;
                        Require((int)Get(renderer,"CommandCount")==0 && Cores()==1,
                            "one empty center core without a read of either remote endpoint");
                        mouse=8;
                        Frame(true);Frame(true);
                        Require(Mode()=="Following" && Cores()==1 && (bool)Get(candidate,"WindowPending"),
                            "the old, complete center core cannot certify a new cross-core pose");
                        NativeQuickItemChecks.Until(()=>{Call(host,"Poll");Frame(true);return Cores()>1;});
                        Frame(true);
                        Require(Mode()=="Following","arrival of the adjacent core does not replay a held press");
                        mouse=30*16+8;
                    }
                    Frame(false);Frame(false);Frame(true,true,true);Frame(true);Frame(false);Frame(false);
                    Frame(true,false);Frame(true);Frame(false);Frame(false);
                    Require(Mode()=="Following","neither occlusion nor a missed draw admits a held press");
                    long builds=(long)Get(renderer,"BuildCount");
                    Frame(true);Frame(false,false);
                    Require(Mode()=="Committing" && builds==(long)Get(renderer,"BuildCount"),"only the fresh press starts one commit without reloading stable windows");
                    NativeQuickItemChecks.Until(()=>{Call(host,"Poll");return Mode()=="Fixed";});
                    int ox=500+mouse/16-(width-1)/2;
                    var item=Scene().Single();
                    Require((int)Get(item,"OriginX")==ox && (int)Get(item,"OriginY")==40 && (long)Get(item,"CommitOrder")>0,"one committed center pose");
                    Console.WriteLine("Follow width="+width+" origin="+ox+",40 crosses="+crosses+" sprites="+sprites+" windows="+Get(Get(candidate,"Windows"),"Count"));
                    if(width==89){Call(host,"ClearProjection");continue;}
                    NativeQuickItemChecks.Until(()=>{Step();return history.Saved;});
                    Menu();Require(history.Stop(3000),"first scene owner settled");
                    history=Owner();Set("projectionHistory",history);Enter();
                    var restored=Scene().Single();
                    Require((int)Get(restored,"OriginX")==ox && (long)Get(restored,"CommitOrder")== (long)Get(item,"CommitOrder") &&
                        ((BlueprintProjectionIdentity)Get(restored,"Identity")).AssetId==entry.AssetId,"cold scene owner sees the single committed asset");
                    foreach(int edge in new[]{0,640})
                    {
                        NativeQuickItemChecks.Until(()=>{Call(host,"UpdateProjectionWindow",new JueMingR.Platform.WorldTargets.WorldTargetView(ox+edge,40,1,1,0));Call(host,"Poll");
                            return ((IDictionary)Get(restored,"Windows")).Values.Cast<BlueprintProjectionWindow>().Any(w=>w.Cells.Any(c=>c.X==edge && (edge==0?c.TileType==1:c.Wires==1)));});
                    }
                    Console.WriteLine("PASS Follow 641 cold owner + both remote source endpoints");
                }
                Call(host,"ClearProjection");
                typeof(NativeLegacyPlacementIdentityChecks).GetMethod("PrepareTrackMetadata",F).Invoke(null,null);
                // Run through a genuine Following -> Committing -> Fixed cycle.
                // Only the texture and final graphics calls are stand-ins. A
                // lit center stone must not excuse a missing rail at the edge.
                var tiny=NativeTargetMotionInputChecks.CpuTexture(16,16);
                mouse=30*16+8;
                foreach (int mode in new[]{0,1,2})
                {
                    var cells=new CaptureCell[9];
                    var expected=new List<Rectangle>();
                    for(int i=0;i<cells.Length;i++)
                    {
                        bool stone=mode==1 && i<8;
                        short frame=(short)(stone?0:i==0?2:i==8?3:mode==2 && i==2?21:mode==2 && i==3?30:1);
                        short back=(short)(mode==2 && i==4?5:-1);
                        cells[i]=new CaptureCell{X=30+i,Y=40,Layers=CaptureLayer.Tile,TileType=(ushort)(stone?1:314),
                            FrameX=frame,FrameY=stone?(short)0:back};
                        if(back>=0)expected.Add(Minecart.GetSourceRect(back));
                        expected.Add(stone?new Rectangle(0,0,16,16):Minecart.GetSourceRect(frame,Main.tileFrame[314]));
                        if(back==5)expected.Add(Minecart.GetSourceRect(37));
                        if(frame==2 || frame==3)expected.Add(Minecart.GetSourceRect(39));
                    }
                    var entry=NativeBlueprintPlacementChecks.Seed(library,9,1,"铁轨"+mode,cells);
                    NativeQuickItemChecks.Sample(input,Array.Empty<Keys>());
                    Require((bool)Call(host,"Place",entry),"open saved tracks");
                    NativeQuickItemChecks.Until(()=>{Call(host,"Poll");return Mode()=="Following";});
                    var candidate=Get(host,"ProjectionCandidate");var renderer=Get(candidate,"Renderer");
                    tile=tiny.Value;
                    NativeQuickItemChecks.Until(()=>{Call(host,"Poll");Frame(false);return GetOptional(candidate,"Window")!=null && !(bool)Get(candidate,"WindowPending");});
                    Frame(false);sprites=0;Frame(true);Frame(true);
                    Require(Mode()=="Following" && !(bool)Get(renderer,"PreviewComplete") && (mode!=1 || sprites==16),
                        "even an otherwise visible mixed preview cannot confirm an unseen track");
                    Require(((string)Get(renderer,"PreviewIssue")).Contains("贴图"), "missing atlas has a specific explanation");
                    tile=loaded.Value;Frame(true);Frame(true);
                    Require(Mode()=="Following","restoring the track atlas does not replay a held click");
                    Frame(false);Frame(false);
                    long builds=(long)Get(renderer,"BuildCount");
                    trackDraws=new List<Rectangle>();Frame(true);
                    Require((bool)Get(renderer,"PreviewComplete") && expected.SequenceEqual(trackDraws) &&
                        (long)Get(host,"ProjectionCommandBytes")==expected.Count*80L,
                        "complete native back/front/decoration order and exact admitted command count");
                    trackDraws=null;Frame(false,false);
                    Require(Mode()=="Committing" && (long)Get(renderer,"BuildCount")==builds,"fresh click without rebuilding tracks");
                    NativeQuickItemChecks.Until(()=>{Call(host,"Poll");return Mode()=="Fixed";});
                    Require(ReferenceEquals(Scene().Single(),candidate) && (int)Get(candidate,"OriginX")==526 &&
                        (int)Get(candidate,"OriginY")==40,"the same centered track projection committed once");
                    Console.WriteLine($"PASS Follow tracks mode={mode} commands={expected.Count} missing/held refused, fixed=526,40");
                    Call(host,"ClearProjection");
                }
                NativeCompanionZoneInputChecks.Run(context);
                Call(host,"ClearProjection");
                Main.screenPosition=new Vector2(500*16,190*16);
                mouse=30*16+8; tile=loaded.Value;
                foreach(byte wires in new byte[]{15,7})
                {
                    var entry=Dense(library,wires);
                    NativeQuickItemChecks.Sample(input,Array.Empty<Keys>());
                    Require((bool)Call(host,"Place",entry),"open dense projection");
                    NativeQuickItemChecks.Until(()=>{Call(host,"Poll");return Mode()=="Following";});
                    var candidate=Get(host,"ProjectionCandidate");var renderer=Get(candidate,"Renderer");
                    var windows=(IDictionary)Get(candidate,"Windows");
                    Frame(false);Frame(false);Frame(true);Frame(true);
                    int requests=0;
                    while((bool)Get(candidate,"WindowPending"))
                    {
                        Require(++requests<=8,"dense stationary preview must converge");
                        NativeQuickItemChecks.Until(()=>{Call(host,"Poll");return !(bool)Get(candidate,"WindowPending");});
                        Require((long)Get(host,"ProjectionCommandBytes")<=64L*1024*1024 &&
                            (long)Get(host,"ProjectionWindowBytes")<=32L*1024*1024,"both retained budgets after each receipt");
                        if(wires==15 && requests==4)
                            Require((int)Get(candidate,"CoreSize")==64 && windows.Count==0 &&
                                (int)Get(renderer,"CommandCount")==0 && (long)Get(candidate,"WindowGeneration")>4,
                                "fourth 128 core retires its whole generation before re-reading");
                        sprites=crosses=0;Frame(true);
                    }
                    // 13 commands per four-wire stone, 11 per three-wire stone.
                    // All four new center cores must be submitted in one pass.
                    int size=wires==15?64:128, expected=4*size*size*(wires==15?13:11);
                    long builds=(long)Get(renderer,"BuildCount"), segments=(long)Get(renderer,"SegmentBuildCount");
                    Require(Mode()=="Following" && Scene().Length==0 && requests==(wires==15?8:4) &&
                        windows.Count==4 && windows.Keys.Cast<BlueprintProjectionBounds>().All(c=>c.Width==size && c.Height==size) &&
                        windows.Values.Cast<BlueprintProjectionWindow>().All(w=>w.WindowGeneration>(wires==15?4:0)) &&
                        (bool)Get(renderer,"PreviewComplete") && crosses>0 && sprites==expected &&
                        (long)Get(host,"ProjectionCommandBytes")==expected*80L && builds==(wires==15?7:4),
                        "full dense preview in budget without replaying the held press, wires="+wires);
                    Frame(false);Frame(false);Frame(true);Frame(false,false);
                    Require(Mode()=="Committing" && (long)Get(renderer,"BuildCount")==builds &&
                        (long)Get(renderer,"SegmentBuildCount")==segments && !(bool)Get(candidate,"WindowPending"),
                        "fresh click commits without another window or segment build");
                    NativeQuickItemChecks.Until(()=>{Call(host,"Poll");return Mode()=="Fixed";});
                    var fixedItem=Scene().Single();
                    Require(ReferenceEquals(candidate,fixedItem) && (int)Get(fixedItem,"OriginX")==403 &&
                        (int)Get(fixedItem,"OriginY")==83 && (long)Get(fixedItem,"CommitOrder")>0,"one dense fixed pose");
                    Console.WriteLine($"PASS Follow wires={wires} size={size} requests={requests} builds={builds} segments={segments} commands={expected} bytes={expected*80L} Fixed");
                    Call(host,"ClearProjection");
                }
            }
            finally
            {
                patch.UnpatchAll(patch.Id);tile=null;trackDraws=null;Main.spriteBatch=batch;TextureAssets.MagicPixel=pixel;
                field.SetValue(null,original);Main.screenPosition=position;Main.GameViewMatrix=zoom;PlayerInput.RawMouseScale=scale;
                Main.screenWidth=sw;Main.screenHeight=sh;Main.LocalPlayer.gravDir=gravity;Menu();
                Set("projectionHistory",oldHistory);Set("<Library>k__BackingField",oldLibrary);Main.ActiveWorldFileData=world;
                history.Stop(3000);library.Stop(3000);isolated.Dispose();Enter();
            }
        }
    }
}
