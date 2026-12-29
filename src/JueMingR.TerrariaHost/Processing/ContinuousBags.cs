using System;
using JueMingR.TerrariaHost.Items;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.GameInput;
using Terraria.ID;

namespace JueMingR.TerrariaHost.Processing
{
    // One synchronous native container scope per Update. Holding a gesture is
    // only a candidate exclusion, never a lease over the downstream sale range.
    internal sealed class ContinuousBags
    {
        private readonly HostProcessing host;
        private Item bag,key;
        private Item[] keyArray;
        private int slot=-1,keySlot=-1,keyAccount;
        private long nextToken;
        private readonly ulong[] lease=new ulong[5];
        private readonly ItemRetryGuard interrupted=new ItemRetryGuard();
        private bool executing,stopped,claimed;
        private readonly Action release;
        private Item[] claimedInventory;
        private ulong claimedSlots;
        internal Exception Failure {get;private set;}
        internal bool Executing {get{return executing;}}
        internal ContinuousBags(HostProcessing host){this.host=host;release=ReleasePress;host.Items.World.Track(interrupted);}
        private bool PhysicalHold {get{return (host.Input.KeyboardSample.IsKeyDown(Keys.LeftShift) || host.Input.KeyboardSample.IsKeyDown(Keys.RightShift)) &&
            PlayerInput.MouseInfo.RightButton==ButtonState.Pressed && PlayerInput.MouseInfo.LeftButton==ButtonState.Released;}}
        internal bool Holding {get{return host.Value(0) && host.Retain(host.Player) && Main.playerInventory && AllowedContext() && PhysicalHold && Main.mouseItem!=null && Main.mouseItem.IsAir;}}
        private bool AllowedContext()
        {
            // Only an already valid merchant shop relaxes the NPC boundary.
            // Other service/chat screens never inherit that narrow exception.
            if(Main.InReforgeMenu || Main.InGuideCraftMenu)return false;
            if(Main.npcShop>0){Chest shop;NPC npc;return host.Items.World.TryShop(out shop,out npc);}
            return host.Player.talkNPC<0 && string.IsNullOrEmpty(Main.npcChatText);
        }
        private bool Claimed(Item[] array,int index)
        {return claimed && index>=0 && index<50 && ReferenceEquals(array,claimedInventory) &&
            (Eligible(array[index]) || (claimedSlots&(1UL<<index))!=0);}
        // Inventory observation also asks about ordinary left clicks. Keep the
        // wider right-button veto out of its manual-source classification.
        internal bool Controls(Item[] array,int index)
        {return executing && index==slot && ReferenceEquals(array,claimedInventory) || Claimed(array,index) && PhysicalHold;}
        internal bool Owns(Item[] array,int index)
        {return executing && (ReferenceEquals(array,host.Player?.inventory) && index==slot && ReferenceEquals(array[index],bag) || ReferenceEquals(array,keyArray) && index==keySlot && ReferenceEquals(array[index],key));}
        internal bool ProtectIntent(Item item){return Holding && (ReferenceEquals(item,bag) || ReferenceEquals(item,key));}
        internal bool SuppressNative(Item[] array,int index){return !executing && Claimed(array,index);}
        internal void StartSession(bool fresh){ReleaseIntent();if(fresh){stopped=false;Failure=null;interrupted.Clear();}}
        internal void EndSession(){ReleaseIntent();}
        internal void ReleaseIntent(){if(!executing){bag=key=null;keyArray=null;slot=keySlot=-1;}}
        // The native hook can still receive this press after the runtime has
        // lost its Player. Only the original inventory follows the right button
        // until its trusted release, independent of Shift and feature state.
        private void ReleasePress()
        {
            // The common input owner can authenticate this edge while the
            // feature is disabled or still rearming. The stack veto survives.
            if (host.Input.ProcessingRightRelease != release) return;
            host.Input.ProcessingRightRelease=null;claimed=false;claimedSlots=0;claimedInventory=null;stopped=false;
        }
        private static bool Eligible(Item item){return item!=null && item.stack>0 && item.type>0 && item.type<ItemID.Sets.OpenableBag.Length && ItemID.Sets.OpenableBag[item.type];}
        private bool Protected(Player p,Item[] array,int account,int index)
        {var item=array[index];return host.Items.Ownership.IsProtected(account,index) || host.Items.World.ManualMaterials.Contains(item) || account==0 && (index==host.Items.World.ManualSlot || p.inventoryChestStack[index]) || host.Items.World.AdditionalProtection!=null && host.Items.World.AdditionalProtection(item);}
        internal void Update()
        {
            if(!Holding || stopped){ReleaseIntent();return;}
            // A held physical gesture does not prove the world advanced. Keep
            // its ownership but never repeat consumption in an empty update.
            if(!host.Admit(host.Player) || !host.Input.CanRunAutomaticActions)return;
            var p=host.Player;
            if(p.itemAnimation>0 || p.itemTime>0 || p.chest!=-1 || p.sign>=0 || Main.mouseItem==null || !Main.mouseItem.IsAir || host.Items.World.HasManualOperation)return;
            // Hover chooses a type; native inventory order chooses its first
            // usable stack. No Item clone or retained old request grants rights.
            int preferred=Main.HoverItem==null?0:Main.HoverItem.type;
            int found=-1;
            for(int pass=0;pass<2 && found<0;pass++)for(int i=0;i<50;i++)
                if(Eligible(p.inventory[i]) && !interrupted.Contains(p.inventory[i]) && !host.Items.World.Interrupted.Contains(p.inventory[i]) && (pass!=0 || p.inventory[i].type==preferred) && !Protected(p,p.inventory,0,i)){found=i;break;}
            if(found<0){ReleaseIntent();return;}
            slot=found;bag=p.inventory[slot];key=null;keyArray=null;keySlot=-1;
            if(!ReferenceEquals(claimedInventory,p.inventory))claimedSlots=0;
            host.Input.ProcessingRightRelease=release;
            claimedInventory=p.inventory;claimed=true;claimedSlots|=1UL<<slot;
            int type=bag.type,before=bag.stack;
            if(type==3085 || type==4879)
            {
                int keyType=type==3085?327:329;
                for(int account=0;account<=4;account+=4)
                {
                    if(account==4 && !p.useVoidBag())break;
                    Item[] array=account==0?p.inventory:p.bank4.item;
                    if(account==4 && type==3085)
                    {
                        // .8 ConsumeItem uses FindItem(type, bank4), whose
                        // stack predicate reads the same main-inventory index.
                        // Bind that exact original choice; do not fix or bypass
                        // its qualification by inventing a different key search.
                        int i=p.FindItem(keyType,array);
                        if(i>=0 && array[i].stack>0){key=array[i];keyArray=array;keySlot=i;keyAccount=account;}
                        break;
                    }
                    for(int i=0;i<(account==0?58:40);i++)if(array[i].type==keyType && array[i].stack>0)
                    {key=array[i];keyArray=array;keySlot=i;keyAccount=account;break;}
                    if(key!=null)break;
                }
                // Preserve native first-key choice. A blocked first key does
                // not silently replace the admitted source with another key.
                if(key==null || keyAccount==4 && !(host.BankGuardsReady?.Invoke()??false) || Protected(p,keyArray,keyAccount,keySlot))return;
            }
            Array.Clear(lease,0,5);lease[0]=1UL<<slot;if(key!=null)lease[keyAccount]|=1UL<<keySlot;
            long session=host.Runtime.Generation,token=++nextToken;
            if(!host.Items.Ownership.TryBeginProcessing(session,lease,token))return;
            int keyBefore=key?.stack??0;
            try
            {
                executing=true;
                if(!ReferenceEquals(p.inventory[slot],bag) || bag.type!=type || bag.stack!=before || key!=null && (!ReferenceEquals(keyArray[keySlot],key) || key.stack!=keyBefore) ||
                    type==3085 && keyAccount==4 && p.FindItem(327,keyArray)!=keySlot)return;
                ProcessingHooks.Open(p.inventory,0,slot,p);
                bool consumed=before==1?bag.IsAir:bag.type==type && bag.stack==before-1;
                bool unchanged=bag.type==type && bag.stack==before;
                bool keyOK=type!=3085 || (keyBefore==1?key.IsAir:key.stack==keyBefore-1);
                if(!consumed || !keyOK)
                {
                    if(unchanged && (key==null || key.stack==keyBefore))return;
                    Interrupt();
                }
            }
            catch(Exception error)
            {
                Failure=error;Interrupt();
                bool debited=before==1?bag.IsAir:bag.type==type && bag.stack==before-1;
                host.BusinessReport?.Report("processing","bag",error,debited?"debited-grant-unknown":"grant-unconfirmed");
            }
            finally
            {
                executing=false;host.Items.Ownership.EndProcessing(session,lease,token);
                if(stopped)ReleaseIntent();
            }
        }
        private void Interrupt()
        {
            // Grants can precede the container debit. End this hold and skip
            // this stack on future holds even if it moved to another slot.
            stopped=true;interrupted.Hold(bag);
            host.Report("开袋中断，请核对袋子和钥匙。松开右键后可继续开其他堆。");
        }
    }
}
