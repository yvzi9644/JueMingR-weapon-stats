using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.Utilities;

namespace JueMingR.TerrariaHost.F5
{
    // This is the character-list preview dummy, never a world projectile. The
    // official preview animation settings change only this privately owned body.
    internal sealed class CompanionPetPreview
    {
        private Projectile dummy;
        private int type;
        private readonly UnifiedRandom random=new UnifiedRandom(41917);
#if DEBUG
        internal int Rebuilds { get; private set; }
        internal int Draws { get; private set; }
#endif
        internal Projectile Dummy { get { return dummy; } }
        internal static bool Visible(Player player)
        {return player!=null&&!player.hideMisc[0]&&!player.miscEquips[0].IsAir&&player.miscEquips[0].shoot>0;}
        internal void Clear() {dummy=null;type=0;}
        internal void Draw(Player display,Vector2 feet,float scale,Matrix transform)
        {
            if(!Visible(display)) {Clear();return;}
            int next=display.miscEquips[0].shoot;
            Vector2 previousPosition=display.position;
            var pass=new CompanionPreviewPass(random,transform);
            System.Exception primary=null;
            try
            {
                if(dummy==null||type!=next)
                {
                    dummy=new Projectile();dummy.SetDefaults(next);dummy.isAPreviewDummy=true;dummy.owner=255;
                    type=next;
#if DEBUG
                    Rebuilds++;
#endif
                }
                // Match UICharacter's relative player/pet feet and its ordinary
                // not-selected pose. Scaling the whole native drawing keeps the
                // animation offsets, special layers and multi-part pets together.
                dummy.position=Main.screenPosition+new Vector2(20-display.width/2f,-dummy.height);
                dummy.velocity=new Vector2(.1f,0);dummy.direction=1;
                ProjectileID.Sets.CharacterPreviewAnimations[type].ApplyTo(dummy,false);
                display.position=Main.screenPosition-new Vector2(display.width/2f,display.height);
                Matrix petMatrix=Matrix.CreateScale(scale)*Matrix.CreateTranslation(feet.X,feet.Y,0)*transform;
                pass.Begin(petMatrix);
                using(CompanionPetPreviewHooks.Enter(dummy,display,scale))
                    Main.instance.DrawProjDirect(dummy,display);
#if DEBUG
                Draws++;
#endif
            }
            catch(System.Exception error) { primary=error;throw; }
            finally { display.position=previousPosition;pass.Restore(primary); }
        }
    }
}
