using System;
using System.Collections.Generic;
using JueMingR.Features.QuickItems;
using JueMingR.TerrariaHost.ChestFavorites;
using JueMingR.TerrariaHost.F5;
using JueMingR.TerrariaHost.Items;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Terraria;
using Terraria.GameContent;

namespace JueMingR.TerrariaHost.QuickItems
{
    // The existing Items page owns scrolling, pointer gestures and clipping.
    // This section owns only its draft and a one-time inventory picker snapshot;
    // keyboard binding and cancellation tails stay with the public hotkey
    // owner. Inventory/mode editing never acquires a native text lease.
    internal sealed class QuickItemPanel
    {
        private enum Command { None, FavoriteOn, FavoriteOff, QuickOn, QuickOff, Add, Edit, Enable, Delete, Cancel, Pick, Mode, Policy, RetryCleanup, ChestOn, ChestOff }
        private sealed class Part
        {
            internal F5Element Element;
            internal Command Command;
            internal string Id, Hint;
            internal int Type;
            internal bool Enabled=true, Selected, Icon, Cross, CurrentOff;
            internal bool Off { get { return Command == Command.QuickOff || Command == Command.FavoriteOff || Command == Command.ChestOff || CurrentOff; } }
        }
        private readonly HostQuickItems host;
        private readonly F5Interaction shell;
        private readonly List<Part> logical=new List<Part>(),visible=new List<Part>();
        private readonly List<int> candidates=new List<int>(),removed=new List<int>();
        private readonly Dictionary<int,Texture2D> icons=new Dictionary<int,Texture2D>();
        private readonly HashSet<int> visibleTypes=new HashSet<int>();
        private string draftId;
        private int target,generation;
        private bool builtChestEnabled;
        private int builtChestSelection;
        private QuickItemMode mode;
        private bool compatible,entryEnabled,dirty=true,builtQuickAvailable,builtFavoriteAvailable,builtFavoriteCapability,builtQuickCapability,builtCleanup;
        private long editSession,builtRevision=-1,builtBindings=-1;
        private float width,row;
        private Func<string,float,F5Size> measure;
        internal bool Editing {get;private set;}
        internal float Height {get;private set;}
        internal bool RevealRequested {get;set;}
        internal float SelectorTop {get;private set;}
#if DEBUG
        internal long PickerReads {get;private set;}
        internal long IconLoads {get;private set;}
#endif
        internal bool NeedsBuild {get{return dirty || builtRevision!=host.Settings.Revision || builtBindings!=host.BindingRevision ||
            builtChestEnabled!=FavoriteSlots.ControlsEnabled || builtChestSelection!=FavoriteSlots.Selection ||
            builtQuickAvailable!=host.ControlsEnabled || builtFavoriteAvailable!=host.FavoriteControlsEnabled ||
            builtFavoriteCapability!=host.FavoriteAvailable || builtQuickCapability!=host.Available || builtCleanup!=host.CanRetryCleanup;}}
        internal QuickItemPanel(HostQuickItems host,F5Interaction shell) {this.host=host;this.shell=shell;}
        internal void BeforeInput(bool active)
        {if(Editing && editSession!=host.Runtime.Generation)Suspend();}
        internal void Process(bool active,KeyboardState sample,bool focused)
        {if(!active || !focused)Suspend();}
        internal void Suspend()
        {Editing=false;logical.Clear();visible.Clear();icons.Clear();visibleTypes.Clear();candidates.Clear();dirty=true;}
        internal void Execute(ItemUiControl control)
        {
            if(control.Generation!=generation || control.Argument<0 || control.Argument>=logical.Count)return;
            Part part=logical[control.Argument];if(!part.Enabled)return;
            var existing=part.Id==null?null:host.Settings.Current.Find(part.Id);dirty=true;
            switch(part.Command)
            {
                case Command.FavoriteOn: if(!host.Settings.KeepFavorited)host.ToggleFavorite();break;
                case Command.FavoriteOff: if(host.Settings.KeepFavorited)host.ToggleFavorite();break;
                case Command.ChestOn: FavoriteSlots.SetEnabled(true);break;
                case Command.ChestOff: FavoriteSlots.SetEnabled(false);break;
                case Command.QuickOn: if(!host.Settings.Enabled)host.ToggleQuick();break;
                case Command.QuickOff: if(host.Settings.Enabled)host.ToggleQuick();break;
                case Command.Add: Open(null);break;
                case Command.Edit: if(existing!=null)Open(existing);break;
                case Command.Delete: if(existing!=null)host.Delete(existing.Id);break;
                case Command.Cancel: Suspend();break;
                case Command.Pick: if(target!=part.Type){target=part.Type;mode=QuickItemRules.DefaultMode(target);}Save();break;
                case Command.Mode: mode=(QuickItemMode)part.Type;Save();break;
                case Command.Policy: compatible=!compatible;Save();break;
                case Command.Enable: entryEnabled=!entryEnabled;Save();break;
                case Command.RetryCleanup: host.RetryCleanup();break;
            }
        }
        private void Save()
        {if(target>0 && host.Save(new QuickItemEntry(draftId??Guid.NewGuid().ToString("N"),target,mode,compatible,entryEnabled)))Suspend();}
        private void Open(QuickItemEntry entry)
        {
            Editing=true;editSession=host.Runtime.Generation;draftId=entry?.Id;target=entry?.Target??0;
            // Normalize only the editor draft. Opening/cancelling must not rewrite
            // a legacy mode-2 entry or replace its stable binding identity.
            mode=entry?.Mode==QuickItemMode.SetStateAndUse?QuickItemMode.Use:entry?.Mode??QuickItemMode.Use;compatible=entry?.Compatible??true;entryEnabled=entry?.Enabled??true;
            RevealRequested=true;candidates.Clear();var seen=new HashSet<int>();Player player=host.Player;
            // Same grid interaction as auto-discard; its inventory domain and
            // persistence owner differ, so never route through a discard list.
            if(player!=null)for(int i=0;i<50;i++)
            {
#if DEBUG
                PickerReads++;
#endif
                Item item=player.inventory[i];if(item==null || item.IsAir)continue;
                int type=item.type==5437?5358:item.type;
                if(item.useStyle==0 && !QuickItemRules.HasState(type))continue;
                for(int step=0;step<4 && type>0;step++)
                {if(seen.Add(type))candidates.Add(type);int next=QuickItemRules.NextState(type);if(next==item.type)break;type=next;}
            }
            dirty=true;
        }
        internal void Build(float start,float width,float row,Func<string,float,F5Size> measure)
        {
            this.width=width;this.row=row;this.measure=measure;logical.Clear();generation++;
            float y=start;bool can=host.ControlsEnabled;
            Row(ref y,"快捷物品",Editing?new[]{"开启","关闭","键"}:new[]{"添加","开启","关闭","键"},
                Editing?new[]{Command.QuickOn,Command.QuickOff,Command.None}:new[]{Command.Add,Command.QuickOn,Command.QuickOff,Command.None},can,HostQuickItems.ToggleAction,
                "按快捷键快速使用物品",!host.Available || !host.Settings.Loaded || host.Settings.Protected?-1:host.Settings.Current.Enabled?(Editing?0:1):(Editing?1:2));
            int firstBody=logical.Count;
            if(Editing)BuildPicker(ref y,can);
            if(host.CanRetryCleanup)Buttons(ref y,new[]{"重试清理旧按键"},new[]{Command.RetryCleanup},true);
            // Legacy's small icon + key field, wrapping from one to three
            // columns. Hidden rows carry no textures or projected hit targets.
            int columns=Math.Min(3,ItemsLayout.Columns(width,160));float card=(width-16-(columns-1)*5)/columns;
            int index=0;float top=y;
            foreach(var entry in host.Settings.Current.Entries)
            {
                float x=8+(index%columns)*(card+5),cy=top+(index/columns)*39;
                var icon=new F5Rect(x,cy,34,34);
                Add(new F5Rect(icon.Right-ItemsLayout.CrossSize,cy,ItemsLayout.CrossSize,ItemsLayout.CrossSize),"",Command.Delete,can,entry.Id,cross:true,hint:"移除此快捷物品");
                Add(icon,"",Command.Edit,can,entry.Id,entry.Target,icon:true,hint:HostQuickItems.SafeName(entry.Target)+" · "+ModeName(entry.Mode)+" · "+(entry.Enabled?"点击更换或设置":"已停用；点击设置"));
                Add(new F5Rect(icon.Right+4,cy,card-38,34),host.BindingText(entry.ActionId),Command.None,can,entry.Id,key:entry.ActionId);
                index++;
            }
            // Height is later reused by AppendFavorite for the whole page.
            // Seal only this block now, using actual child bounds rather than
            // any grid/button trailing gap or the eventual page footer.
            float bodyBottom=logical[0].Element.Rect.Bottom;
            for(int i=firstBody;i<logical.Count;i++)bodyBottom=Math.Max(bodyBottom,logical[i].Element.Rect.Bottom);
            if(bodyBottom>logical[0].Element.Rect.Bottom)logical.Add(new Part{Element=F5RowLayout.GroupDivider(logical[0].Element)});
            logical[0].Element=F5RowLayout.CompleteGroup(logical[0].Element,bodyBottom);
            y=logical[0].Element.Rect.Bottom+F5RowLayout.GroupGap;
            Height=y;builtRevision=host.Settings.Revision;builtBindings=host.BindingRevision;
            builtQuickAvailable=host.ControlsEnabled;builtFavoriteAvailable=host.FavoriteControlsEnabled;
            builtFavoriteCapability=host.FavoriteAvailable;builtQuickCapability=host.Available;builtCleanup=host.CanRetryCleanup;dirty=false;
        }
        internal void AppendFavorite(float start)
        {
            // Page order is independent of the shared settings owner. Keep the
            // same command generation and identity across these two sections.
            float y=start;
            Row(ref y,"保持收藏",new[]{"开启","关闭","键"},new[]{Command.FavoriteOn,Command.FavoriteOff,Command.None},host.FavoriteControlsEnabled,HostQuickItems.FavoriteAction,
                "保持随身物品的收藏标记。",!host.FavoriteAvailable || !host.Settings.Loaded || host.Settings.Protected?-1:host.Settings.Current.KeepFavorited?0:1);
            builtChestEnabled=FavoriteSlots.ControlsEnabled;
            builtChestSelection=FavoriteSlots.Selection;
            Row(ref y,"箱内收藏",new[]{"开启","关闭","键"},new[]{Command.ChestOn,Command.ChestOff,Command.None},builtChestEnabled,FavoriteSlots.ActionId,
                "允许收藏箱子内的格子，防止整理和补货破坏物品布局",builtChestSelection);
            Height=y;
        }
        private void BuildPicker(ref float y,bool can)
        {
            SelectorTop=y;
            Row(ref y,draftId==null?"选择背包物品":"更换/配置快捷物品",new[]{"×"},new[]{Command.Cancel},true,null,null,decorate:false);
            if(target>0)
            {
                if(QuickItemRules.HasState(target))
                {
                    int first=logical.Count;
                    Buttons(ref y,new[]{"普通使用","只设置形态"},new[]{Command.Mode,Command.Mode},can);
                    logical[first].Type=(int)QuickItemMode.Use;logical[first].Selected=mode==QuickItemMode.Use;
                    logical[first].Hint="按快捷键后使用一次物品";
                    logical[first+1].Type=(int)QuickItemMode.SetState;logical[first+1].Selected=mode==QuickItemMode.SetState;
                    logical[first+1].Hint="对于多形态物品，仅切换其形态但不使用";
                }
                int policy=logical.Count;
                Buttons(ref y,new[]{compatible?"同用途替代：开":"仅此物品",entryEnabled?"停用此项":"启用此项"},new[]{Command.Policy,Command.Enable},can);
                // These single toggles describe the current editor preference;
                // their labels/click targets may name the opposite next action.
                logical[policy].Selected=host.Settings.Loaded && !host.Settings.Protected;logical[policy].CurrentOff=!compatible;
                logical[policy+1].Selected=host.Settings.Loaded && !host.Settings.Protected;logical[policy+1].CurrentOff=!entryEnabled;
                logical[policy].Hint="首选物品不可用时，允许用同效果道具代替";
            }
            if(candidates.Count==0){Text(ref y,"背包中没有可选的物品。");return;}
            int columns=ItemsLayout.Columns(width,ItemsLayout.CandidateWidth);
            for(int i=0;i<candidates.Count;i++)
                Add(new F5Rect(8+i%columns*(ItemsLayout.CandidateWidth+ItemsLayout.Gap),y+i/columns*(ItemsLayout.CandidateSize+ItemsLayout.Gap),ItemsLayout.CandidateWidth,ItemsLayout.CandidateSize),
                    "",Command.Pick,can,type:candidates[i],icon:true,selected:target==candidates[i],hint:HostQuickItems.SafeName(candidates[i])+" · 点击选择");
            y+=(float)Math.Ceiling(candidates.Count/(double)columns)*(ItemsLayout.CandidateSize+ItemsLayout.Gap)+6;
        }
        private static string ModeName(QuickItemMode value) {return value==QuickItemMode.SetState?"只设置形态":"普通使用";}
        private void Add(F5Rect r,string text,Command command,bool enabled,string id=null,int type=0,bool icon=false,bool cross=false,bool selected=false,string key=null,string hint=null)
        {logical.Add(new Part{Element=new F5Element(F5ElementKind.Button,r,text,measure(text,.7f),.7f,F5Command.None,key),Command=command,Enabled=enabled,Id=id,Type=type,Icon=icon,Cross=cross,Selected=selected,Hint=hint});}
        private void Row(ref float y,string name,string[] labels,Command[] commands,bool enabled,string key,string help,int selected=-1,bool decorate=true)
        {
            var values=new List<F5Element>();new F5RowLayout(values,measure).Row(ref y,0,width,name,labels,description:help==null?null:new F5RowDescription(key,help));int action=0;
            foreach(var e in values)
            {if(!decorate && e.Kind==F5ElementKind.Panel)continue;
                bool button=e.Kind==F5ElementKind.Button || e.Kind==F5ElementKind.Hotkey;
                logical.Add(new Part{Element=e.Kind==F5ElementKind.Hotkey?new F5Element(e.Kind,e.Rect,null,e.TextSize,e.TextScale,F5Command.None,key):e,Command=button?commands[action]:Command.None,Enabled=enabled,Selected=button && action==selected});if(button)action++;}
        }
        private void Buttons(ref float y,string[] labels,Command[] commands,bool enabled)
        {var values=new List<F5Element>();new F5RowLayout(values,measure).Buttons(ref y,8,width-16,labels);for(int i=0;i<values.Count;i++)logical.Add(new Part{Element=values[i],Command=commands[i],Enabled=enabled});}
        private void Text(ref float y,string value)
        {var lines=new List<F5Element>();new F5RowLayout(lines,measure).TextLines(value,8,ref y,width-16,.65f);foreach(var e in lines)logical.Add(new Part{Element=e});y+=5;}
        internal void Project(F5Rect view,float scroll,List<ItemUiControl> controls,List<F5Element> elements)
        {
            visible.Clear();visibleTypes.Clear();
            for(int i=0;i<logical.Count;i++)
            {
                Part p=logical[i];var e=p.Element;if(e.Rect.Bottom<=scroll || e.Rect.Y>=scroll+view.Height)continue;
                var r=e.Rect.Offset(view.X,view.Y-scroll);var projected=new F5Element(e.Kind,r,e.Text,e.TextSize,e.TextScale,e.Command,e.HotkeyTarget,e.Description,e.HintRect.Offset(view.X,view.Y-scroll));
                visible.Add(new Part{Element=projected,Command=p.Command,Id=p.Id,Type=p.Type,Enabled=p.Enabled,Selected=p.Selected,CurrentOff=p.CurrentOff,Icon=p.Icon,Cross=p.Cross,Hint=p.Hint});
                if(p.Icon && p.Type>0)visibleTypes.Add(p.Type);
                if(p.Command!=Command.None || e.HotkeyTarget!=null)
                    controls.Add(new ItemUiControl{Command=e.HotkeyTarget!=null?ItemUiCommand.QuickHotkey:ItemUiCommand.Quick,Argument=i,Generation=generation,Rect=r,Element=projected,Enabled=p.Enabled});
            }
            removed.Clear();foreach(int type in icons.Keys)if(!visibleTypes.Contains(type))removed.Add(type);foreach(int type in removed)icons.Remove(type);
        }
        internal void PrepareIcons()
        {
            foreach(int type in visibleTypes)
            {Texture2D prior;if(!icons.TryGetValue(type,out prior) || prior==null || prior.IsDisposed || !ReferenceEquals(prior,TextureAssets.Item[type]?.Value))
                {Main.instance.LoadItem(type);icons[type]=TextureAssets.Item[type]?.Value;
#if DEBUG
                    IconLoads++;
#endif
                }}
        }
        internal void Draw(ItemsRenderer renderer,Vector2 pointer,Action<F5Rect> keyboard)
        {
            foreach(var part in visible)
            {
                var e=part.Element;bool hover=e.Rect.Contains(pointer.X,pointer.Y);
                if(part.Cross)continue;
                if(e.Kind==F5ElementKind.Hotkey){keyboard?.Invoke(e.Rect);continue;}
                if(part.Icon)
                {
                    renderer.ItemButton(e.Rect,part.Enabled,hover);Texture2D icon;
                    if(icons.TryGetValue(part.Type,out icon))renderer.PreparedItem(part.Type,icon,ItemsLayout.IconBounds(e.Rect,part.Command==Command.Pick));
                    // Only the current picker target is marked. A saved shortcut owns the hover-only removal cross.
                    if(part.Command==Command.Pick && part.Selected)renderer.ItemUnderline(e.Rect);
                    if(part.Command==Command.Edit && hover)renderer.Cross(new F5Rect(e.Rect.Right-ItemsLayout.CrossSize,e.Rect.Y,ItemsLayout.CrossSize,ItemsLayout.CrossSize),part.Enabled);
                }
                else if(e.Kind==F5ElementKind.Button)
                {
                    if(e.HotkeyTarget!=null && e.TextSize.Width>e.Rect.Width-8)
                    {renderer.Button(new F5Element(e.Kind,e.Rect,"",default(F5Size),e.TextScale,F5Command.None),false,part.Enabled,false,hover);renderer.Text(e.Text,e.Rect,Color.White,e.TextScale);}
                    else renderer.Button(e,part.Selected,part.Enabled,part.Off,hover);
                }
                else if(e.Kind==F5ElementKind.Panel)renderer.Panel(e.Rect);
                else if(e.Kind==F5ElementKind.Divider)renderer.Divider(e.Rect);
                else renderer.Label(e);
            }
        }
        internal string Hint(float x,float y,out F5Rect rect)
        {
            foreach(var p in visible)
            {if(p.Hint!=null && p.Element.Rect.Contains(x,y)){rect=p.Element.Rect;return p.Hint;}
                if(p.Element.Description!=null && p.Element.HintRect.Contains(x,y))
                {rect=p.Element.HintRect;
                    if(p.Element.Description.Id==FavoriteSlots.ActionId)return p.Element.Description.Text;
                    return (p.Element.Description.Id==HostQuickItems.FavoriteAction?host.FavoriteHint:host.QuickHint)??p.Element.Description.Text;}}
            rect=default(F5Rect);return null;
        }
    }
}
