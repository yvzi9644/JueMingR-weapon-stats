using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using HarmonyLib;
using JueMingR.Platform.Settings;
using Terraria;
using Terraria.DataStructures;
using Terraria.GameContent.Drawing;

namespace JueMingR.TerrariaHost.Map
{
    // DrawSingleTile and all animated vision paths enter the same override
    // AFTER the native dust/RNG and sight effects. Extend the local coating
    // test there; never change Tile, Lighting, or global fullbright queries.
    internal sealed class SpelunkerLighting : IDisposable
    {
        private readonly Harmony hooks=new Harmony("JueMingR.Spelunker");
        internal bool Ready {get;private set;}
        internal static bool Enabled;
        internal void Install()
        {
            try
            {
                var patch=new HarmonyMethod(typeof(SpelunkerLighting),nameof(Lighting));
                hooks.Patch(AccessTools.Method(typeof(TileDrawing),"DrawTiles_GetLightOverride"),transpiler:patch);
                hooks.Patch(AccessTools.Method(typeof(TileDrawing),"DrawSingleTile_SlicedBlock"),transpiler:patch);
                Ready=true;
            }
            catch(Exception){Dispose();}
        }
        internal Exception CleanupError { get; private set; }
        public void Dispose()
        {
            Enabled=Ready=false;
            // The map archive owners still have their exit work to do.
            MethodBase[] methods;
            try { methods = hooks.GetPatchedMethods().ToArray(); }
            catch (Exception error) { CleanupError = CleanupError ?? error; return; }
            foreach (var method in methods)
                try { hooks.Unpatch(method, HarmonyPatchType.All, hooks.Id); }
                catch (Exception error) { CleanupError = CleanupError ?? error; }
        }
        private static bool Bright(bool coated,Player perspective,ushort type,short frameX,short frameY)
        {
            return coated || Enabled && perspective.findTreasure && Main.IsTileSpelunkable(type,frameX,frameY);
        }
        // The center alone is insufficient: both four- and nine-sample blends
        // need the native glow-paint slices. Use the adjusted DRAW frame, not
        // the raw tile frame, exactly as the native vision branch did.
        private static bool Slices(bool coated,Player perspective,TileDrawInfo data)
        {
            return coated || Enabled && Bright(false,perspective,data.typeCache,data.tileFrameX,data.tileFrameY);
        }
        private static IEnumerable<CodeInstruction> Lighting(IEnumerable<CodeInstruction> instructions,MethodBase __originalMethod)
        {
            bool sliced=__originalMethod.Name=="DrawSingleTile_SlicedBlock";
            var coating=AccessTools.Method(typeof(Tile),"fullbrightBlock",Type.EmptyTypes);
            var perspective=AccessTools.Field(typeof(TileDrawing),"_perspectivePlayer");
            int count=0;
            foreach(var op in instructions)
            {
                yield return op;
                if(!op.Calls(coating))continue;
                count++;
                yield return new CodeInstruction(OpCodes.Ldarg_0);
                yield return new CodeInstruction(OpCodes.Ldfld,perspective);
                yield return new CodeInstruction(OpCodes.Ldarg_S,(byte)4);
                if(!sliced)
                {
                    yield return new CodeInstruction(OpCodes.Ldarg_S,(byte)5);
                    yield return new CodeInstruction(OpCodes.Ldarg_S,(byte)6);
                }
                yield return new CodeInstruction(OpCodes.Call,AccessTools.Method(typeof(SpelunkerLighting),sliced?nameof(Slices):nameof(Bright)));
            }
            if(count!=(sliced?2:1))throw new InvalidOperationException("spelunker-light-abi");
        }
    }

    internal sealed class SpelunkerCodec : IPreferenceCodec<bool>
    {
        public bool Decode(byte[] bytes)
        {
            var value=PreferenceJson.Required(PreferenceJson.Read(bytes,"JueMingR.Spelunker","format","version","enabled"),"enabled","boolean");
            if(value.HasElements || value.Value!="true" && value.Value!="false")throw PreferenceJson.Invalid();
            return value.Value=="true";
        }
        public byte[] Encode(bool value)
        {return Encoding.UTF8.GetBytes("{\"format\":\"JueMingR.Spelunker\",\"version\":1,\"enabled\":"+(value?"true":"false")+"}");}
    }
}
