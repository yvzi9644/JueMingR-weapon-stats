using JueMingR.Features.Blueprint;
using JueMingR.Platform.Companions;
using JueMingR.TerrariaHost.Blueprint;
using Microsoft.Xna.Framework;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class HostCompanions
    {
        // A route is not a slope. Share the owner's finite native cycle and
        // revalidate the actual neighbours at the hand, after any travel.
        // One observed hammer change advances work, never certifies a match.
        private bool PlanTrackShape(TaskExecution step, BlueprintWork state, Point point,
            TileFact tile, CaptureCell cell, out CompanionTaskOutcome result)
        {
            result = null;
            if (tile.FrameX == cell.FrameX && tile.FrameY == cell.FrameY) return false;
            state.Order.Layer = HostBlueprint.TaskTileBody;
            if (!state.Owner.TryCompanionTrackHammer(state.Order.Site.Blue,cell,out var target))
            {
                result = TaskOutcome("blocked","当前铁轨连接无法锤成图纸要求的形状。");
                return true;
            }
            result = PrepareBlueprintWork(step,state,point,tile,"hammer",
                item => item.hammer > 0 && item.pick == 0 && item.shoot <= 0,
                objectReady:() => state.Owner.CompanionTrackReady(target,step.Actor.Body),
                objectPlaced:() => state.Owner.CompanionTrackChanged(target));
            return true;
        }
    }
}
