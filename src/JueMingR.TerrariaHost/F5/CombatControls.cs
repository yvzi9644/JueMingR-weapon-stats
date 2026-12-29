using System;
using System.Collections.Generic;
using JueMingR.Features.Combat;
using Microsoft.Xna.Framework;

namespace JueMingR.TerrariaHost.F5
{
    internal interface ICombatControls
    {
        bool CanConfigure(int feature);
        bool IsEnabled(int feature);
        void Set(int feature,bool enabled);
        int SwitchInterval {get;}
        void Interval(int value);
        string Unavailable(int feature);
    }
    internal interface ICombatWhipTags
    {
        int TextIndex {get;}
        string Hint();
    }

    internal sealed class CombatControls
    {
        internal const float WhipSlotsTextScale=.65f;
        internal static readonly string[] WhipSlotsLabels=
        {
            "当前鞭子buff位：—",
            "当前鞭子buff位：1",
            "当前鞭子buff位：2",
            "当前鞭子buff位：3",
            "当前鞭子buff位：4"
        };
        internal static readonly string[] Names={"自动连点","链球连击","光剑快切","完美左轮","省力魔法绳","自动转向","自动汇报","哥布林必死","自动切鞭"};
        internal static readonly string[] Actions={"combat.auto-click","combat.flail","combat.quick-switch","combat.revolver","combat.magic-string","combat.facing","combat.report","combat.goblin","combat.whip-auto-switch"};
        private static readonly string[] Help={
            "补全原版不支持连点的物品",
            "长按右键触发连击",
            "按住右键快切快捷栏的光剑",
            "按住左键最大程度发挥左轮威力",
            "装备魔法绳后长按左键实现连点效果",
            "固定方向的武器可以随时转头了",
            "boss战结束后自动汇报",
            "rnm 还钱！！",
            "统一自动切鞭：可在配置中为每把鞭子独立设置「轮切」(自定义挥砍次数循环) 或「补标」(按1.4.6.2真实标记/攻速Buff倒计时自动插队补1鞭)，支持自定义提前补标时间、未标中CD、1槽续攻速与停攻回首鞭。"};
        private static readonly string[] ToggleActions={"开启","关闭","键"};
        private static readonly string[] FieldActions={null,"开启","关闭","键"};
        private static readonly string[] WhipActions={null,"配置","开启","关闭","键"};
        private static readonly F5RowDescription[] descriptions=Descriptions();
        private readonly ICombatControls host;
        private readonly ICombatWhipTags whipSlots;
        internal CombatControls(ICombatControls host,ICombatWhipTags whipSlots)
        {this.host=host;this.whipSlots=whipSlots;}
        private static F5RowDescription[] Descriptions()
        {var result=new F5RowDescription[Names.Length];for(int i=0;i<result.Length;i++)result[i]=new F5RowDescription(Actions[i],Help[i]);return result;}
        // Display positions only. Feature ids, F5 commands, persisted settings
        // and hotkey actions keep their own indices, so 自动切鞭 can sit
        // directly under 链球连击 without moving any stored bit or command.
        private static readonly int[] Order={0,1,CombatOptions.WhipAutoSwitchFeature,2,3,4,5,6,7};
        internal static void AddRows(List<F5Element> elements,Func<string,float,F5Size> measure,ref float y,int first,int count)
        {
            var rows=new F5RowLayout(elements,measure);
            for(int i=first;i<first+count;i++)
            {
                int feature=Order[i];
                var field=F5Command.None;
                float fieldWidth=174;
                if(feature==2)field=F5Command.CombatInterval;
                if(feature==CombatOptions.WhipAutoSwitchFeature)
                {
                    field=F5Command.CombatWhipTagSlots;
                    // Reserve one width for every live value and the unavailable state.
                    fieldWidth=0;
                    foreach(string label in WhipSlotsLabels)
                        fieldWidth=Math.Max(fieldWidth,measure(label,WhipSlotsTextScale).Width);
                    fieldWidth+=8;
                }
                rows.Row(ref y,0,522,Names[feature],feature==CombatOptions.WhipAutoSwitchFeature?WhipActions:(field==F5Command.None?ToggleActions:FieldActions),
                    label=>Command(feature,field,label),descriptions[feature],fieldWidth);
                var key=elements[elements.Count-1];elements[elements.Count-1]=new F5Element(key.Kind,key.Rect,key.Text,key.TextSize,key.TextScale,F5Command.None,Actions[feature]);
            }
        }
        private static F5Command Command(int feature,F5Command field,string label)
        {
            var on=(F5Command)((int)F5Command.CombatAutoClickOn+feature*2);
            switch(label)
            {
                case null: return field;
                case "配置": return F5Command.WhipSwitchConfigure;
                case "开启": return on;
                case "关闭": return on+1;
                default: return F5Command.None;
            }
        }
        internal static bool Owns(F5Command command){return command>=F5Command.CombatAutoClickOn && command<=F5Command.CombatWhipAutoSwitchOff;}
        private static int Feature(F5Command command){return ((int)command-(int)F5Command.CombatAutoClickOn)/2;}
        private static bool On(F5Command command){return ((int)command-(int)F5Command.CombatAutoClickOn)%2==0;}
        internal bool Available(F5Command command){return Owns(command) && host.CanConfigure(Feature(command));}
        internal Color? Selected(F5Command command)
        {return Owns(command) && host.IsEnabled(Feature(command))==On(command)?(Color?)(On(command)?Color.LightGreen:Color.IndianRed):null;}
        internal void Execute(F5Command command){if(Available(command))host.Set(Feature(command),On(command));}
        private bool WhipSlotsAvailable => host.CanConfigure(CombatOptions.WhipAutoSwitchFeature);
        internal int WhipSlotsTextIndex => WhipSlotsAvailable?whipSlots.TextIndex:0;

        internal string Hint(F5Command command)
        {
            if(command==F5Command.CombatInterval)return "额外间隔：0—30 tick。0 不增加等待，仍遵守武器自身释放和使用时机。";
            if(command==F5Command.CombatWhipTagSlots)return WhipSlotsAvailable?whipSlots.Hint():null;
            return Owns(command)?host.Unavailable(Feature(command)):null;
        }
    }
}
