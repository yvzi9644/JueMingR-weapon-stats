using System;
using JueMingR.Features.Exploration;

namespace JueMingR.ArchitectureTests
{
    internal static class MapSelectionChecks
    {
        private static void Require(bool ok, string message)
        { if (!ok) throw new InvalidOperationException("地图追踪 " + message); }

        private static MapSearchTarget At(int x) => new MapSearchTarget("石块", 1, new[] { new MapSearchCell(x, 10) });

        internal static void Run()
        {
            CheckOutline();
            var state = new MapSearchSelection();
            var a = At(40);
            var b = At(90);
            var c = At(150);
            var d = At(250);
            state.Publish(new[] { a, b, c });
            Require(state.Selected == a && state.Select(b) && state.Track() && state.Selected == null &&
                state.Matches.Count == 0 && state.Tracking[0].Target == b, "选择后只保留一处");
            state.Publish(new[] { a, c });
            state.Track();
            state.Publish(new[] { c });
            state.Track();
            var first = state.Tracking[0];
            var second = state.Tracking[1];
            state.Publish(new[] { At(90) });
            Require(state.Track() && state.Tracking.Count == 3, "重复身份先于容量判定");
            state.Publish(new[] { d, c, a });
            Require(!state.Track() && state.Selected == d && state.Tracking[0] == first && state.Matches.Count == 3,
                "满额仍可查找且保留原列表");
            Func<MapSearchTarget, bool> noNpc = _ => throw new Exception("静态目标不可访问 NPC");
            state.Refresh(75.49f, 10.5f, true, false, noNpc);
            Require(state.Tracking.Count == 3 && first.Distance == 15, "显示取整不提前结束");
            state.Refresh(75.5f, 10.5f, false, false, noNpc);
            Require(state.Tracking.Count == 3, "死亡期间不结算");
            state.Refresh(75.5f, 10.5f, true, false, noNpc);
            state.Stop(first);
            Require(state.Tracking.Count == 2 && state.Tracking[0] == second, "15 格结束且旧操作不能误停下一项");
            state.Stop(second);
            Require(state.Tracking.Count == 1 && state.Matches.Count == 2 && state.Selected == d, "停止撤回重合候选");
            state.Refresh(0, 0, true, true, noNpc);
            Require(state.Tracking.Count == 1, "走远不复活");
            state.Reset();

            var vein = new MapSearchCell[42];
            for (int i = 0; i <= 40; ++i) vein[i] = new MapSearchCell(40, i);
            vein[41] = new MapSearchCell(41, 40);
            state.Publish(new[] { new MapSearchTarget("矿脉", 2, vein) });
            state.Track();
            state.Refresh(56.5f, 40.5f, true, false, noNpc);
            Require(state.Tracking.Count == 0, "最近实际成员到达");
            var token = new object();
            var npc = new MapSearchTarget("护士", token, 2, 5);
            npc.UpdateNpc(true, 41, 40, 40, 40);
            state.Publish(new[] { npc });
            state.Track();
            int samples = 0;
            state.Refresh(0, 0, true, false, t => { samples++; t.UpdateNpc(false, 0, 0, 0, 0); return true; });
            Require(samples == 1 && state.Tracking.Count == 1 && state.Tracking[0].Distance == -1, "同实例暂时不可见");
            state.Refresh(0, 0, true, false, t => !t.IsInstance(token));
            Require(state.Tracking.Count == 0, "实例失效即移除");
            state.Publish(new[] { d });
            state.Track();
            state.Reset();
            Require(state.Tracking.Count == 0 && state.Selected == null, "离开会话清空");
        }

        private static void CheckOutline()
        {
            var cells = new MapSearchCell[8];
            int i = 0;
            for (int y = 2; y >= 0; y--)
                for (int x = 0; x < 3; x++)
                    if (x != 1 || y != 1) cells[i++] = new MapSearchCell(x, y);
            var ring = new MapSearchTarget("矿脉", 211, cells);
            for (i = 0; i < cells.Length; i++)
            {
                int x = cells[i].X, y = cells[i].Y;
                var expected = MapSearchEdges.None;
                if (x == 0 || x == 2 && y == 1) expected |= MapSearchEdges.Left;
                if (x == 2 || x == 0 && y == 1) expected |= MapSearchEdges.Right;
                if (y == 0 || y == 2 && x == 1) expected |= MapSearchEdges.Top;
                if (y == 2 || y == 0 && x == 1) expected |= MapSearchEdges.Bottom;
                Require(ring.ExposedEdges(i) == expected, "外轮廓与孔洞保留，内部共边消除");
            }
            Require(At(40).ExposedEdges(0) == MapSearchEdges.All, "单格四边完整");
        }
    }
}
