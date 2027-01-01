using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace JueMingR.TerrariaHost.F5
{
    internal enum BlueprintContentMode { None, Library, PlacedList }
    internal sealed class BlueprintControls
    {
        internal const string CaptureAction = "blueprint.capture", SaveAction = "blueprint.save", ToolbarAction = "blueprint.toolbar", LibraryAction = "blueprint.library";
        internal const string MoveAction = "blueprint.move", RemoveAction = "blueprint.remove";
        internal const string MirrorAction = "blueprint.mirror", TrimAction = "blueprint.trim", ConfirmTrimAction = "blueprint.trim.confirm";
        internal const string AutoBuildAction = "blueprint.autobuild", MaterialsAction = "blueprint.materials";
        internal const string PlacedListAction = "blueprint.placed-list";
        internal const string CreateRedAction = "blueprint.red.create", ConfirmRedAction = "blueprint.red.confirm";
        internal const string RedListAction = "blueprint.red.list", AutoDemolishAction = "blueprint.red.auto";
        internal const string CreateRedHint = "框选拆除区域，再次框选可反选。已放置蓝图的完整外框会自动避开。";
        internal const string RedExitHint = "丢弃这次红区修改，保留原红图。";
        internal const string RedConfirmHint = "确认红区修改。已开启自动拆除时，靠近红区就会开始拆除。";
        internal const string SubstitutionAction = "blueprint.substitution";
        internal const string SubstitutionHint = "符合标准的内容允许使用同类型物品自动放置";
        internal static readonly string[] ReplacementCategoryNames =
        { "工作台", "桌子", "椅子", "门", "床", "种植盆", "铁砧", "秘银砧", "箱子", "火把", "平台", "墙" };
        internal const string StartHint = "点击开始键执行选区，反选取消选区。";
        internal const string ExitHint = "退出选区，并清空已有选区";
        internal const string SaveHint = "点击保存键保存世界上已有的蓝图选区。";
        internal const string MoveHint = "先选择需要移动的世界蓝图，再确认新位置。";
        internal const string RemoveHint = "选择并移除一份世界蓝图，保留蓝图库中的模板。";
        internal const string MirrorHint = "选择一份未建造的世界蓝图，在原框内水平镜像。";
        internal const string TrimHint = "直接框选红蓝图，可多次追加，仅移除图纸标记。";
        internal const string ConfirmTrimHint = "永久移除金色预览中的图纸标记，保留真实建筑。";
        internal const string AutoBuildHint = "使用随身材料，在原版可放置的距离内自动建造已固定的蓝图。";
        internal const string MaterialsHint = "核对已放置蓝图还需的材料、随身持有量和缺少数量。";
        private readonly Blueprint.HostBlueprint owner;
        internal BlueprintControls(Blueprint.HostBlueprint owner) { this.owner = owner; }
        internal bool Active { get { return owner.State.Active; } }
        internal int OperationMode { get { return owner.CreatingRed ? owner.CanConfirmRed ? 8 : 7 : owner.OwnMirrorCancellation ? 4 : owner.OwnTrimCancellation ? owner.CanInvokeConfirmTrim ? 6 : 5 : owner.OwnMoveCancellation ? 1 : owner.OwnRemoveCancellation ? 2 : owner.OwnPlaceCancellation ? 3 : 0; } }
        internal long PreviewRevision { get { return owner.TrimPreviewRevision; } }
        internal bool LibraryVisible { get { return owner.Shell?.BlueprintUi?.Visible == true; } }
        internal static void AddRows(List<F5Element> elements, Func<string, float, F5Size> measure, ref float y, bool active, int operation = 0)
        {
            var rows = new F5RowLayout(elements, measure);
            rows.Row(ref y, 0, 522, "手持凝胶显示快捷栏", new[] { "开启", "关闭", "键" },
                text => text == "键" ? F5Command.None : text == "开启" ? F5Command.BlueprintToolbarOn : F5Command.BlueprintToolbarOff);
            Key(elements, ToolbarAction);
            // The last row gap belongs to F5Layout. A confirmation row or
            // wrapping can make either column determine the scroll extent.
            float start = y + 6, left = start, right = start;
            void Heading(string name, float x, float width, ref float top)
            {
                var size = measure(name, .75f);
                float height = Math.Max(24, size.Height + 4), edge = x + size.Width + 16;
                elements.Add(new F5Element(F5ElementKind.Text, new F5Rect(x + 6, top + (height - size.Height) / 2, size.Width, size.Height),
                    name, size, .75f, F5Command.None));
                if (edge < x + width - 2) elements.Add(new F5Element(F5ElementKind.Divider,
                    new F5Rect(edge, top + height / 2, x + width - 2 - edge, 1), null, default(F5Size), 0, F5Command.None));
                top += height + 4;
            }
            Heading("采集", 0, 206, ref left);
            rows.Row(ref left, 0, 206, "蓝图库", new[] { "打开", "键" }, text => text == "键" ? F5Command.None : F5Command.BlueprintLibrary);
            Key(elements, LibraryAction);
            rows.Row(ref left, 0, 206, active ? "退出采集" : "采集蓝图", new[] { active ? "退出" : "开始", "键" },
                text => text == "键" ? F5Command.None : F5Command.BlueprintCapture,
                new F5RowDescription(CaptureAction, active ? ExitHint : StartHint));
            Key(elements, CaptureAction);
            rows.Row(ref left, 0, 206, "保存采集", new[] { "保存", "键" }, text => text == "键" ? F5Command.None : F5Command.BlueprintSave,
                new F5RowDescription(SaveAction, SaveHint));
            Key(elements, SaveAction);
            left += 8;
            Heading("管理放置", 0, 206, ref left);
            rows.Row(ref left, 0, 206, "已放置列表", new[] { "打开", "键" }, text => text == "键" ? F5Command.None : F5Command.BlueprintPlacedList);
            Key(elements, PlacedListAction);
            rows.Row(ref left, 0, 206, operation == 1 ? "取消移动" : "移动蓝图", new[] { operation == 1 ? "取消" : "移动", "键" }, text => text == "键" ? F5Command.None : F5Command.BlueprintMove,
                new F5RowDescription(MoveAction, MoveHint));
            Key(elements, MoveAction);
            rows.Row(ref left, 0, 206, operation == 2 ? "取消移除" : "移除蓝图", new[] { operation == 2 ? "取消" : "移除", "键" }, text => text == "键" ? F5Command.None : F5Command.BlueprintRemove,
                new F5RowDescription(RemoveAction, RemoveHint));
            Key(elements, RemoveAction);
            rows.Row(ref left, 0, 206, operation == 4 ? "取消镜像" : "水平镜像", new[] { operation == 4 ? "取消" : "镜像", "键" }, text => text == "键" ? F5Command.None : F5Command.BlueprintMirror,
                new F5RowDescription(MirrorAction, MirrorHint));
            Key(elements, MirrorAction);
            bool trimming = operation == 5 || operation == 6;
            rows.Row(ref left, 0, 206, trimming ? "取消修剪" : "局部修剪", new[] { trimming ? "取消" : "修剪", "键" }, text => text == "键" ? F5Command.None : F5Command.BlueprintTrim,
                new F5RowDescription(TrimAction, TrimHint));
            Key(elements, TrimAction);
            if (trimming)
            {
                rows.Row(ref left, 0, 206, "确定修剪", new[] { "确定", "键" }, text => text == "键" ? F5Command.None : F5Command.BlueprintConfirmTrim,
                    new F5RowDescription(ConfirmTrimAction, ConfirmTrimHint));
                Key(elements, ConfirmTrimAction);
            }
            Heading("建造", 230, 292, ref right);
            rows.Row(ref right, 230, 292, "自动建造", new[] { "配置", "开启", "关闭", "键" },
                text => text == "键" ? F5Command.None : text == "配置" ? F5Command.BlueprintConfigureBuild : text == "开启" ? F5Command.BlueprintAutoBuildOn : F5Command.BlueprintAutoBuildOff,
                new F5RowDescription(AutoBuildAction, AutoBuildHint));
            Key(elements, AutoBuildAction);
            rows.Row(ref right, 230, 292, "同类替换", new[] { "配置", "开启", "关闭", "键" },
                text => text == "键" ? F5Command.None : text == "配置" ? F5Command.BlueprintSubstitutionConfigure :
                    text == "开启" ? F5Command.BlueprintSubstitutionOn : F5Command.BlueprintSubstitutionOff,
                new F5RowDescription(SubstitutionAction, SubstitutionHint));
            Key(elements, SubstitutionAction);
            rows.Row(ref right, 230, 292, "施工材料", new[] { "打开", "键" }, text => text == "键" ? F5Command.None : F5Command.BlueprintMaterials,
                new F5RowDescription(MaterialsAction, MaterialsHint));
            Key(elements, MaterialsAction);
            right += 8;
            Heading("红图", 230, 292, ref right);
            bool creating = operation == 7 || operation == 8;
            rows.Row(ref right, 230, 292, creating ? "退出创建" : "创建红图", new[] { creating ? "退出" : "开始", "键" },
                text => text == "键" ? F5Command.None : F5Command.BlueprintCreateRed, new F5RowDescription(CreateRedAction, creating ? RedExitHint : CreateRedHint));
            Key(elements, CreateRedAction);
            rows.Row(ref right, 230, 292, "确认创建", new[] { "确认", "键" }, text => text == "键" ? F5Command.None : F5Command.BlueprintConfirmRed,
                new F5RowDescription(ConfirmRedAction, RedConfirmHint));
            Key(elements, ConfirmRedAction);
            rows.Row(ref right, 230, 292, "自动拆除", new[] { "开启", "关闭", "键" },
                text => text == "键" ? F5Command.None : text == "开启" ? F5Command.BlueprintAutoDemolishOn : F5Command.BlueprintAutoDemolishOff,
                new F5RowDescription(AutoDemolishAction, "靠近红区时自动选用工具拆除，重进世界后仍按此设置施工。"));
            Key(elements, AutoDemolishAction);
            rows.Row(ref right, 230, 292, "已创建红图", new[] { "打开", "键" }, text => text == "键" ? F5Command.None : F5Command.BlueprintRedList);
            Key(elements, RedListAction);
            y = Math.Max(left, right);
            elements.Add(new F5Element(F5ElementKind.Divider, new F5Rect(218, start, 1, y - start - 6), null, default(F5Size), 0, F5Command.None));
        }
        private static void Key(List<F5Element> elements, string id)
        {
            var key = elements[elements.Count - 1];
            elements[elements.Count - 1] = new F5Element(key.Kind, key.Rect, key.Text, key.TextSize, key.TextScale, F5Command.None, id);
        }
        internal static bool Owns(F5Command command) { return command >= F5Command.BlueprintCapture && command <= F5Command.BlueprintPlacedList; }
        internal static string ReplacementHint(int index)
        { return index == 1 ? "王朝桌除外" : index == 10 ? "云/微光平台除外" : index == 11 ? "仅安全墙" : null; }
        // UI display is phase independent; Host action entries own admission.
        internal bool Available(F5Command command) { return command==F5Command.BlueprintMaterials && owner.Shell?.BlueprintMaterialsUi?.SameWorld(BlueprintMaterialsSource.F5)==true || Owns(command) && owner.ControlsEnabled && (command != F5Command.BlueprintSave || owner.CanSave) &&
            (command != F5Command.BlueprintCreateRed || owner.CanCreateRed) &&
            (command != F5Command.BlueprintConfirmRed || owner.CanConfirmRed) &&
            (command != F5Command.BlueprintRedList || owner.CanOpenPlacedList) &&
            (command != F5Command.BlueprintLibrary || owner.CanOpenLibrary) &&
            (command != F5Command.BlueprintMove || owner.CanInvokeMove) && (command != F5Command.BlueprintRemove || owner.CanInvokeRemove) &&
            (command != F5Command.BlueprintMirror || owner.CanInvokeMirror) && (command != F5Command.BlueprintTrim || owner.CanInvokeTrim) &&
            (command != F5Command.BlueprintConfirmTrim || owner.CanInvokeConfirmTrim) &&
            (command != F5Command.BlueprintMaterials || owner.CanOpenMaterials) &&
            (command != F5Command.BlueprintPlacedList || owner.CanOpenPlacedList) &&
            (command != F5Command.BlueprintCapture || owner.State.Active || !owner.ProjectionEditing); }
        internal string Hint(F5Command command)
        {
            if (command == F5Command.BlueprintRedList) return owner.PlacedListDisabledReason;
            if (command == F5Command.BlueprintCreateRed) return owner.CanCreateRed ? null : owner.RedDisabledReason;
            if (command == F5Command.BlueprintConfirmRed) return owner.CanConfirmRed ? null : owner.RedConfirmReason;
            if (command == F5Command.BlueprintSave) return owner.CanSave ? null : owner.SaveDisabledReason;
            if (command == F5Command.BlueprintLibrary) return owner.ManualLibraryDisabledReason;
            if (command == F5Command.BlueprintMaterials) return owner.MaterialsDisabledReason;
            if (command == F5Command.BlueprintPlacedList) return owner.PlacedListDisabledReason;
            if (command == F5Command.BlueprintMove) return owner.CanInvokeMove ? owner.OwnMoveCancellation ? "取消移动，保留原蓝图" : "点击需要移动的蓝图" : owner.MoveDisabledReason;
            if (command == F5Command.BlueprintRemove) return owner.CanInvokeRemove ? owner.OwnRemoveCancellation ? "退出移除选择" : "点击需要移除的蓝图" : owner.RemoveDisabledReason;
            if (command == F5Command.BlueprintMirror) return owner.CanInvokeMirror ? owner.OwnMirrorCancellation ? "取消镜像，保留原蓝图" : "点击需要镜像的蓝图" : owner.MirrorDisabledReason;
            if (command == F5Command.BlueprintTrim) return owner.CanInvokeTrim ? owner.OwnTrimCancellation ? "取消修剪，保留图纸内容" : TrimHint : owner.TrimDisabledReason;
            if (command == F5Command.BlueprintConfirmTrim) return owner.CanInvokeConfirmTrim ? null : owner.ConfirmTrimDisabledReason;
            if (command == F5Command.BlueprintCapture && owner.ProjectionEditing) return "请先完成或退出当前编辑";
            return null;
        }
        internal Color? Selected(F5Command command)
        {
            return command == F5Command.BlueprintAutoDemolishOn && owner.AutoDemolishEnabled || command == F5Command.BlueprintToolbarOn && owner.ToolbarEnabled || command == F5Command.BlueprintAutoBuildOn && owner.AutoBuildEnabled ||
                command == F5Command.BlueprintSubstitutionOn && owner.SameTypeReplacementEnabled ? (Color?)Color.LightGreen :
                command == F5Command.BlueprintAutoDemolishOff && !owner.AutoDemolishEnabled || command == F5Command.BlueprintToolbarOff && !owner.ToolbarEnabled || command == F5Command.BlueprintAutoBuildOff && !owner.AutoBuildEnabled ||
                command == F5Command.BlueprintSubstitutionOff && !owner.SameTypeReplacementEnabled ? (Color?)Color.IndianRed : null;
        }
        internal void Execute(F5Command command)
        {
            if (!Owns(command) || !Available(command)) return;
            if (command == F5Command.BlueprintConfigureBuild) owner.Shell?.OpenBlueprintConfiguration(true);
            else if (command == F5Command.BlueprintCreateRed) owner.ToggleRed();
            else if (command == F5Command.BlueprintConfirmRed) owner.ConfirmTrimProjection();
            else if (command == F5Command.BlueprintRedList) owner.OpenRedList();
            else if (command == F5Command.BlueprintAutoDemolishOn || command == F5Command.BlueprintAutoDemolishOff) owner.SetAutoDemolish(command == F5Command.BlueprintAutoDemolishOn);
            else if (command == F5Command.BlueprintSubstitutionConfigure) owner.Shell?.OpenBlueprintReplacementConfiguration();
            else if (command == F5Command.BlueprintSubstitutionOn || command == F5Command.BlueprintSubstitutionOff) owner.SetSameTypeReplacement(command == F5Command.BlueprintSubstitutionOn);
            else if (command == F5Command.BlueprintCapture) owner.Toggle();
            else if (command == F5Command.BlueprintSave) owner.Save();
            else if (command == F5Command.BlueprintLibrary) owner.OpenLibrary();
            else if (command == F5Command.BlueprintMove) owner.MoveProjection();
            else if (command == F5Command.BlueprintRemove) owner.RemoveProjection();
            else if (command == F5Command.BlueprintMirror) owner.MirrorProjection();
            else if (command == F5Command.BlueprintTrim) owner.TrimProjection();
            else if (command == F5Command.BlueprintConfirmTrim) owner.ConfirmTrimProjection();
            else if (command == F5Command.BlueprintAutoBuildOn || command == F5Command.BlueprintAutoBuildOff) owner.SetAutoBuild(command == F5Command.BlueprintAutoBuildOn);
            else if (command == F5Command.BlueprintMaterials) owner.OpenMaterials();
            else if (command == F5Command.BlueprintPlacedList) owner.OpenPlacedList();
            else if (command == F5Command.BlueprintToolbarOn || command == F5Command.BlueprintToolbarOff) owner.SetToolbar(command == F5Command.BlueprintToolbarOn);
        }
    }
}
