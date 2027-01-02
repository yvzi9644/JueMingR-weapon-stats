using System;
using System.Collections.Generic;
using JueMingR.Features.Combat;
using Microsoft.Xna.Framework;

namespace JueMingR.TerrariaHost.F5
{
    internal interface ICombatObservationControls
    {
        ObservationOptions Options {get;}
        bool CanConfigure {get;}
        string Unavailable(int field);
        void Set(int field,bool value);
        void Radius(int value);
    }
    internal sealed class CombatObservationControls
    {
        internal static readonly string[] Names={"碰撞箱显示","敌怪路径预测"};
        internal static readonly string[] Actions={"combat.collision-display","combat.npc-path"};
        internal const string ExplosionAction="combat.explosion-range", ExplosionName="爆炸范围显示";
        internal const string AimLockAction="combat.aim-lock";
        private readonly ICombatObservationControls host;
        internal ObservationOptions Options {get{return host.Options;}}
        internal bool ExplosionExpanded {get;private set;}
        internal void CloseExplosion() { ExplosionExpanded=false; }
        internal void ToggleExplosionLayer(int index)
        {
            if(!ExplosionExpanded || !host.CanConfigure)return;
            int field=index==0?ObservationOptions.ExplosionTerrainField:ObservationOptions.ExplosionDamageField;
            host.Set(field,!Options.IsEnabled(field));
        }
        internal CombatObservationControls(ICombatObservationControls host){this.host=host;}
        internal static void AddRows(List<F5Element> elements,Func<string,float,F5Size> measure,ObservationOptions options,ref float y)
        {
            var aimRows=new F5RowLayout(elements,measure);
            aimRows.Row(ref y,0,522,"辅助瞄准",new[]{"开启","关闭","键"},label=>label=="开启"?F5Command.ObservationAimOn:label=="关闭"?F5Command.ObservationAimOff:F5Command.None);
            var aimKey=elements[elements.Count-1];elements[elements.Count-1]=new F5Element(aimKey.Kind,aimKey.Rect,aimKey.Text,aimKey.TextSize,aimKey.TextScale,aimKey.Command,"combat.aim");
            if(options.Aim)
            {
            int panel=elements.Count;float top=y;
            elements.Add(new F5Element(F5ElementKind.Panel,default(F5Rect),null,default(F5Size),0,F5Command.None));
            y+=8;float row=30,titleScale=.70f,buttonScale=.65f;
            string[] labels={options.ClearLine?"清线优先":"最近优先",options.MouseCenter?"鼠标中心":"玩家中心","追踪人偶","打小动物","目标标记","瞄准锁定"};
            var commands=new[]{F5Command.ObservationPolicy,F5Command.ObservationCenter,F5Command.ObservationDummy,F5Command.ObservationCritters,F5Command.ObservationMarker,F5Command.ObservationAimLock};
            var title=measure("辅助瞄准设置",titleScale);var sizes=new F5Size[labels.Length];
            // Keep the keyboard column fixed. Share spare space after measuring
            // all labels, so a wider glyph never borrows a neighbour's hit area.
            var key=aimKey.Rect;
            const float gap=4.5f;
            float occupied=0;
            row=Math.Max(row,title.Height+8);
            for(int i=0;i<labels.Length;i++)
            {
                sizes[i]=measure(labels[i],buttonScale);
                occupied+=sizes[i].Width+gap;
                row=Math.Max(row,sizes[i].Height+12);
            }
            float available=key.X-12-title.Width;
            bool wrap=available-occupied<8*labels.Length;
            float titleY=y+(row-title.Height)*.5f;
            elements.Add(new F5Element(F5ElementKind.Text,new F5Rect(12,titleY,title.Width,title.Height),"辅助瞄准设置",title,titleScale,F5Command.None));
            if(wrap){y+=row+gap;available=key.X-12;}
            float padding=Math.Max(8,(available-occupied)/labels.Length);
            float x=key.X-occupied-labels.Length*padding+gap;
            if(x<12)x=12;
            for(int i=0;i<labels.Length;i++)
            {
                float width=sizes[i].Width+padding;
                if(x+width>key.X+.01f){y+=row+gap;x=12;}
                if(i==labels.Length-1)x=key.X-width;
                elements.Add(new F5Element(F5ElementKind.Button,new F5Rect(x,y,width,row),labels[i],sizes[i],buttonScale,commands[i]));
                x+=width+gap;
            }
            // Use the actual half-open body edge. With fractional glyphs,
            // (key.X - width) + width can differ from key.X by one float step
            // and leave even an integer pointer position outside both hits.
            var slot=new F5Rect(elements[elements.Count-1].Rect.Right,y,key.Width,row);
            elements.Add(new F5Element(F5ElementKind.Hotkey,slot,null,default(F5Size),0,F5Command.None,AimLockAction));
            y+=row+8;
            var label=measure("鼠标半径：50格",.70f);float fieldHeight=Math.Max(30,label.Height+10);
            elements.Add(new F5Element(F5ElementKind.Field,new F5Rect(12,y,slot.Right-12,fieldHeight),null,label,.70f,F5Command.ObservationRadius));y+=fieldHeight+8;
            elements[panel]=new F5Element(F5ElementKind.Panel,new F5Rect(0,top,522,y-top),null,default(F5Size),0,F5Command.None);y+=6;
            }
            AddDisplayRow(elements,measure,ref y,0);
            AddDisplayRow(elements,measure,ref y,1);
            // This row has a configuration command and a non-contiguous field.
            // Never derive its setting from the old collision/path pair offsets.
            aimRows.Row(ref y,0,522,ExplosionName,new[]{"配置","开启","关闭","键"},
                label=>label=="配置"?F5Command.ObservationExplosionConfigure:label=="开启"?F5Command.ObservationExplosionOn:
                    label=="关闭"?F5Command.ObservationExplosionOff:F5Command.None,
                new F5RowDescription(ExplosionAction,"显示爆炸物的伤害范围和破坏范围。",F5NameStyle.Standard));
            var explosionKey=elements[elements.Count-1];
            elements[elements.Count-1]=new F5Element(explosionKey.Kind,explosionKey.Rect,explosionKey.Text,explosionKey.TextSize,
                explosionKey.TextScale,explosionKey.Command,ExplosionAction);
        }
        private static void AddDisplayRow(List<F5Element> elements,Func<string,float,F5Size> measure,ref float y,int field)
        {
            // Stable command/field identity is independent of its page position.
            new F5RowLayout(elements,measure).Row(ref y,0,522,Names[field],new[]{"开启","关闭","键"},label=>label=="开启"?(F5Command)((int)F5Command.ObservationCollisionOn+field*2):label=="关闭"?(F5Command)((int)F5Command.ObservationCollisionOn+field*2+1):F5Command.None,
                new F5RowDescription(Actions[field],field==0?"↓":"显示敌怪接下来的移动路线",F5NameStyle.Standard));
            var key=elements[elements.Count-1];elements[elements.Count-1]=new F5Element(key.Kind,key.Rect,key.Text,key.TextSize,key.TextScale,key.Command,Actions[field]);
        }
        private static bool Explosion(F5Command c) => c==F5Command.ObservationExplosionConfigure || c==F5Command.ObservationExplosionOn || c==F5Command.ObservationExplosionOff;
        internal static bool Owns(F5Command c){return c>=F5Command.ObservationPolicy && c<=F5Command.ObservationAimLock || Explosion(c);}
        private static bool Detail(F5Command c){return c>=F5Command.ObservationPolicy && c<=F5Command.ObservationRadius || c==F5Command.ObservationMarker || c==F5Command.ObservationAimLock;}
        internal bool Available(F5Command c){return Owns(c) && host.CanConfigure && (!Detail(c) || host.Options.Aim);}
        internal Color? Selected(F5Command c)
        {
            var o=host.Options;if(c==F5Command.ObservationDummy)return o.Dummy?Color.LightGreen:Color.IndianRed;
            if(c==F5Command.ObservationCritters)return o.Critters?Color.LightGreen:Color.IndianRed;
            if(c==F5Command.ObservationAimOn)return o.Aim?Color.LightGreen:(Color?)null;
            if(c==F5Command.ObservationAimOff)return !o.Aim?Color.IndianRed:(Color?)null;
            if(c==F5Command.ObservationMarker)return o.Marker?Color.LightGreen:Color.IndianRed;
            if(c==F5Command.ObservationAimLock)return o.AimLock?Color.LightGreen:Color.IndianRed;
            if(c==F5Command.ObservationExplosionOn && o.ExplosionRange)
                return host.Unavailable(ObservationOptions.ExplosionRangeField)==null?Color.LightGreen:Color.Goldenrod;
            if(c==F5Command.ObservationExplosionOff && !o.ExplosionRange)return Color.IndianRed;
            bool selected=c==F5Command.ObservationPolicy || c==F5Command.ObservationCenter || (c==F5Command.ObservationCollisionOn?o.Collision:c==F5Command.ObservationCollisionOff?!o.Collision:c==F5Command.ObservationPathOn?o.Path:c==F5Command.ObservationPathOff?!o.Path:false);
            if(c==F5Command.ObservationCollisionOn && host.Unavailable(0)!=null || c==F5Command.ObservationPathOn && host.Unavailable(1)!=null)return selected?(Color?)Color.Goldenrod:null;
            return selected?(Color?)(c==F5Command.ObservationCollisionOff || c==F5Command.ObservationPathOff?Color.IndianRed:Color.LightGreen):null;
        }
        internal void Execute(F5Command c)
        {
            if(!Available(c))return;
            if(c==F5Command.ObservationExplosionConfigure){ExplosionExpanded=!ExplosionExpanded;return;}
            if(Explosion(c)){host.Set(ObservationOptions.ExplosionRangeField,c==F5Command.ObservationExplosionOn);return;}
            if(c==F5Command.ObservationAimOn || c==F5Command.ObservationAimOff){host.Set(6,c==F5Command.ObservationAimOn);return;}
            if(c==F5Command.ObservationPolicy)host.Set(2,!host.Options.ClearLine);
            else if(c==F5Command.ObservationCenter)host.Set(3,!host.Options.MouseCenter);
            else if(c==F5Command.ObservationDummy)host.Set(4,!host.Options.Dummy);
            else if(c==F5Command.ObservationCritters)host.Set(8,!host.Options.Critters);
            else if(c==F5Command.ObservationMarker)host.Set(5,!host.Options.Marker);
            else if(c==F5Command.ObservationAimLock)host.Set(7,!host.Options.AimLock);
            else if(c>=F5Command.ObservationCollisionOn)host.Set(((int)c-(int)F5Command.ObservationCollisionOn)/2,((int)c-(int)F5Command.ObservationCollisionOn)%2==0);
        }
        internal string Hint(F5Command c)
        {
            if(!Owns(c))return null;
            if(Explosion(c))return host.Unavailable(ObservationOptions.ExplosionRangeField);
            if(c==F5Command.ObservationAimOn || c==F5Command.ObservationAimOff)return host.Unavailable(6);
            if(c==F5Command.ObservationCritters)return "允许瞄准小动物，仍遵守小动物友谊指南的保护";
            if(c==F5Command.ObservationAimLock)return host.Unavailable(7)??"有自瞄对象时，按下快捷键锁定瞄准目标";
            // These surfaces intentionally have no hint, including while saving;
            // return before the generic status fallback so an old box is hidden.
            if(c==F5Command.ObservationDummy || c==F5Command.ObservationMarker || c==F5Command.ObservationRadius)return null;
            if(c>=F5Command.ObservationCollisionOn){var reason=host.Unavailable(((int)c-(int)F5Command.ObservationCollisionOn)/2);if(reason!=null)return reason;}
            if(c==F5Command.ObservationPolicy)return host.Options.ClearLine?"考虑攻击可达性，适合复杂地形":"优先瞄准最近的敌怪，打不到时可改瞄同一条虫的其他部位";
            if(c==F5Command.ObservationCenter)return host.Options.MouseCenter?"瞄准距离光标最近的敌怪，下面滑条改半径":"瞄准距离玩家最近的敌怪";
            return host.CanConfigure?null:"设置正在保存或当前暂不可用。";
        }
    }
}
