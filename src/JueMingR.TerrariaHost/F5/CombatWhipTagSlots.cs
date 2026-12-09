using Terraria;
using Terraria.ID;

namespace JueMingR.TerrariaHost.F5
{
    internal sealed class CombatWhipTagSlots : ICombatWhipTags
    {
        private static Player LocalPlayer => Main.gameMenu?null:Main.LocalPlayer;
        int ICombatWhipTags.TextIndex => TextIndex(LocalPlayer);
        string ICombatWhipTags.Hint(){return Hint(LocalPlayer);}

        private string silverName,mobiusName,wickedName;
        private string hint="默认 1";

        internal static int TextIndex(Player player)
        {
            if(player?.active!=true)return 0;
            int slots=player.maxTagEffects;
            return slots>=1 && slots<CombatControls.WhipSlotsLabels.Length?slots:0;
        }

        internal string Hint(Player player)
        {
            if(TextIndex(player)==0)return null;
            Item silver=null,mobius=null,wicked=null;
            // Mirror the functional equip pass for names, including shared loadout
            // items and extra slots. The game flags choose the rows. Each row uses
            // its first effective source when multiple accessories grant that flag.
            if(player.accSilverBracer || player.accMobiusStrip || player.accWickedArmlet)
                for(int slot=3;slot<10;slot++)
                {
                    if(!player.IsItemSlotUnlockedAndUsable(slot))continue;
                    Item item=player.GetEffectiveArmor(slot);
                    if(item.IsAir || item.expertOnly && !Main.expertMode)continue;
                    switch(item.type)
                    {
                        case ItemID.TwilightGrasp:
                            if(silver==null)silver=item;
                            if(wicked==null)wicked=item;
                            break;
                        case ItemID.SilverBracer:
                        case ItemID.SilverShield:
                            if(silver==null)silver=item;
                            break;
                        case ItemID.MobiusStrip:
                        case ItemID.OuroborosRing:
                            if(mobius==null)mobius=item;
                            break;
                        case ItemID.WickedArmlet:
                        case ItemID.ArmletOfRuin:
                        case ItemID.WickedClaws:
                            if(wicked==null)wicked=item;
                            break;
                    }
                }
            string nextSilver=player.accSilverBracer?silver?.Name:null;
            string nextMobius=player.accMobiusStrip?mobius?.Name:null;
            string nextWicked=player.accWickedArmlet?wicked?.Name:null;
            if(nextSilver==silverName && nextMobius==mobiusName && nextWicked==wickedName)return hint;

            silverName=nextSilver;
            mobiusName=nextMobius;
            wickedName=nextWicked;
            hint="默认 1";
            if(silverName!=null)hint+="\n银护腕类 +1（来源："+silverName+"）";
            if(mobiusName!=null)hint+="\n莫比乌斯带类 +1（来源："+mobiusName+"）";
            if(wickedName!=null)hint+="\n邪恶臂环类 +1（来源："+wickedName+"）";
            return hint;
        }
    }
}
