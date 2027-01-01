using System;
using JueMingR.Platform.Companions;
using JueMingR.TerrariaHost.Blueprint;
using JueMingR.TerrariaHost.Companions;

namespace JueMingR.TerrariaHost.F5
{
    internal sealed partial class CompanionWindow
    {
        private readonly HostBlueprint.NearbySites nearbySites = new HostBlueprint.NearbySites();
        private HostCompanions.ConstructionChoice construction;
        private int constructionProgress = -1;
        private (long Done,long Total) shownProgress;
        private long constructionVersion;
        private string constructionResult;

        private void ClearConstructionView()
        {
            construction = default;
            constructionResult = null;
            constructionProgress = -1;
            nearbySites.Clear();
        }

        private bool ConstructionViewChanged()
        {
            var profile=CurrentProfile();
            return constructionResult!=host.ConstructionResult(profile) ||
                !construction.Same(host.ReadConstruction(profile, nearbySites, construction.Site, false));
        }

        private void RefreshConstructionProgress()
        {
            if (page != ActionPage || constructionProgress < 0 || !construction.Site.Current) return;
            var progress = construction.Site.Progress();
            if (progress == shownProgress) return;
            shownProgress = progress;
            UpdateLabel(constructionProgress, progress.Done < 0 ? "正在核对进度" :
                (construction.Site.Blue != null ? "已搭建 " : "已拆除 ") + progress.Done + " / " + progress.Total);
        }

        private void BuildConstructionRow(CompanionProfile profile, float row)
        {
            SettingsHeading("附近施工");
            var choice = host.ReadConstruction(profile, nearbySites, construction.Site, false);
            if (!construction.Same(choice)) constructionVersion++;
            construction = choice;
            constructionResult = host.ConstructionResult(profile);
            constructionProgress = -1;
            var site = choice.Site;
            if (site.Source == null)
            {
                ConfigurationText("三格内没有可施工场景",row);
                if (constructionResult!=null) ConfigurationText(constructionResult,row);
                return;
            }
            bool working = choice.Job != Guid.Empty;
            bool blue = site.Blue != null;
            bool resume = choice.Previous != Guid.Empty;
            string action = working ? "停止" : resume ? (blue ? "继续搭建" : "继续拆除") : (blue ? "开始搭建" : "开始拆除");
            float width = ConfigurationWidth(action);
            float switchWidth = choice.Count > 1 ? ConfigurationWidth("切换") + 6 : 0;
            string number = choice.Count > 1 ? (choice.Index + 1) + "/" + choice.Count + "  " : "";
            float available = configurationViewport.Width - width - switchWidth - 14;
            bool wrap = available < measure(number + "蓝图…",.7f).Width;
            var title = new F5Rect(configurationViewport.X + 4, contentY, wrap ? configurationViewport.Width - 8 : available, row);
            if (ConfigurationVisible(title))
            {
                string full = number + site.Caption;
                labels.Add(new F5Element(F5ElementKind.Text,title,ShortCaption(full,title.Width),default,.7f,F5Command.None,
                    description:new F5RowDescription("construction",full),hintRect:title));
            }
            if (wrap) contentY += row + 4;
            var rect = new F5Rect(configurationViewport.Right - width, contentY, width, row);
            if (ConfigurationVisible(rect))
            {
                var start = ConfigurationButton(working ? "construction-stop" : "construction-start",action,rect,() =>
                {
                    ShowNotice(host.ChangeConstruction(choice));
                    Invalidate();
                });
                start.ActionVersion = constructionVersion;
                start.Enabled = choice.Block == null;
                start.Hint = choice.Block;
                if (switchWidth > 0)
                {
                    var swap = new F5Rect(rect.X - switchWidth, contentY, switchWidth - 6, row);
                    ConfigurationButton("construction-next","切换",swap,() =>
                    {
                        if (!ConstructionViewChanged())
                        {
                            construction = host.ReadConstruction(CurrentProfile(),nearbySites,site,true);
                            constructionVersion++;
                            Invalidate();
                        }
                    }).ActionVersion = constructionVersion;
                }
            }
            contentY += row + 4;
            if (working || resume)
            {
                var progress = new F5Rect(configurationViewport.X + 4,contentY,configurationViewport.Width - 8,row);
                if (ConfigurationVisible(progress))
                {
                    constructionProgress = labels.Count;
                    shownProgress = (-2,0);
                    Text("正在核对进度",progress,.65f);
                    RefreshConstructionProgress();
                }
                contentY += row + 4;
            }
            if (working) return;
            if (blue) ConfigurationText(choice.Others > 0 ? "已有AI队友正在搭建" : "按自动建造的配置施工",row);
            else if (choice.Others != 0)
                ConfigurationText("有" + (choice.Others == 1 ? "一" : choice.Others.ToString()) + "名AI队友正在拆除",row);
            if (constructionResult!=null) ConfigurationText(constructionResult,row);
        }
    }
}
