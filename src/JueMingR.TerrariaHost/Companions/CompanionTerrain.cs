using System;
using Microsoft.Xna.Framework;
using Terraria;

namespace JueMingR.TerrariaHost.Companions
{
    // 地形模型：落脚、净空、迈步三个判断全部由原版碰撞推导，这里不写第二套几何。
    internal static class CompanionTerrain
    {
        // 迈步：朝 direction 走一小步。steps:true 让原版 StepUp/StepDown 生效，
        // 所以一格台阶不会报 Wall（能走），两格以上才报 Wall（要跳）。
        internal static bool TryStride(Player body, int direction, out CompanionNativeContact.Step step) =>
            TryStride(body, direction, Math.Max(7f, Math.Abs(body.velocity.X) + 2f), out step);

        internal static bool TryStride(Player body, int direction, float stride, out CompanionNativeContact.Step step)
        {
            var contact = CompanionNativeContact.PlatformContact.Native(body, false, body.stairFall);
            var move = new Vector2(direction * stride, Math.Max(.05f, body.gravity) * body.gravDir);
            return CompanionNativeContact.TryMove(body, body.position, move, contact, true, out step);
        }

        // 穿平台：按着"下"走一步，确认真的离开支撑并下降；实心地面上按"下"不会通过。
        internal static bool TryDropThrough(Player body, out CompanionNativeContact.Step step)
        {
            var contact = CompanionNativeContact.PlatformContact.Native(body, true, body.stairFall);
            float down = Math.Max(1f, body.gravity) * body.gravDir;
            return CompanionNativeContact.TryMove(body, body.position, new Vector2(0f, down), contact, false, out step) &&
                !step.Ground && (step.Position.Y - body.position.Y) * body.gravDir > 0f;
        }

        // 头顶净空：向上抬 rise 像素会不会顶到东西。
        internal static bool HasHeadRoom(Player body, float rise)
        {
            var contact = CompanionNativeContact.PlatformContact.Geometry(true);
            return CompanionNativeContact.TryMoveShape(body, body.width, body.height, body.position,
                new Vector2(0f, -rise * body.gravDir), contact, false, out var step) &&
                Math.Abs(step.Position.Y - body.position.Y) >= rise - .5f;
        }
    }
}
