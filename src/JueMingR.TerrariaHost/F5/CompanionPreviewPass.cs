using System;
using HarmonyLib;
using Terraria.DataStructures;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Terraria;
using Terraria.Utilities;

namespace JueMingR.TerrariaHost.F5
{
    // Never continue another local draw after a failed hand-back. The outer
    // Items pass still attempts its own independent restoration.
    internal sealed class PreviewRestoreFailure : Exception
    {
        internal readonly Exception Cleanup;
        internal PreviewRestoreFailure(Exception primary,Exception cleanup) : base("preview-pass",primary??cleanup)
        { Cleanup=cleanup; }
    }

    // A stack value per native draw. Restore the declared LinearClamp text
    // continuation, not a stale sampler left by a deferred parent batch.
    internal struct CompanionPreviewPass
    {
        private readonly SpriteBatch batch;
        private readonly Rectangle clip;
        private readonly Matrix continuation;
        private readonly UnifiedRandom random;
        private readonly Entity entity;
        private readonly int shader,mount;
        private readonly SpriteDrawBuffer buffer;
        private static class BodyQueue
        {
            internal static readonly AccessTools.FieldRef<SpriteDrawBuffer,int> Count=
                AccessTools.FieldRefAccess<SpriteDrawBuffer,int>("vertexCount");
        }
        internal readonly RasterizerState Rasterizer;
        private bool began;

        internal CompanionPreviewPass(UnifiedRandom stream,Matrix transform,bool body=false)
        {
            batch=Main.spriteBatch; clip=batch.GraphicsDevice.ScissorRectangle;
            continuation=transform; random=Main.rand; entity=Main.CurrentDrawnEntity;
            shader=Main.CurrentDrawnEntityShader; mount=Mount.currentShader;
            began=false; buffer=body?Main.spriteBuffer:null;
            if(body && (buffer==null || BodyQueue.Count(buffer)!=0))
                throw new InvalidOperationException("preview-buffer-busy");
            try { batch.End(); Rasterizer=batch.GraphicsDevice.RasterizerState; }
            catch(Exception error) { throw new PreviewRestoreFailure(null,error); }
            Main.rand=stream;
        }

        internal void Begin(Matrix transform)
        {
            batch.Begin(SpriteSortMode.Immediate,BlendState.AlphaBlend,SamplerState.PointClamp,
                DepthStencilState.None,Rasterizer,null,transform);
            began=true;
        }

        internal void Restore(Exception primary)
        {
            Main.rand=random; Main.CurrentDrawnEntity=entity;
            Main.CurrentDrawnEntityShader=shader; Mount.currentShader=mount;
            Exception cleanup=null;
            try
            {
                if(began)batch.End();
                if(primary!=null)
                {
                    if(buffer!=null)
                    {
                        // 1.4.6.2 queues every layer before DrawRange clears
                        // vertexCount. A thrown shader may strand the queue.
                        // Reset only our interrupted UI pass, never flush it.
                        if(!ReferenceEquals(buffer,Main.spriteBuffer))
                            throw new InvalidOperationException("preview-buffer-replaced");
                        buffer.Unbind();
                        BodyQueue.Count(buffer)=0;
                    }
                    Main.pixelShader.CurrentTechnique.Passes[0].Apply();
                }
            }
            catch(Exception error) { cleanup=error; }
            try { batch.GraphicsDevice.ScissorRectangle=clip; }
            catch(Exception error) { if(cleanup==null)cleanup=error; }
            try { batch.Begin(SpriteSortMode.Deferred,BlendState.AlphaBlend,SamplerState.LinearClamp,
                DepthStencilState.None,Rasterizer,null,continuation); }
            catch(Exception error) { if(cleanup==null)cleanup=error; }
            if(cleanup!=null)throw new PreviewRestoreFailure(primary,cleanup);
        }
    }
}
