using System;
using Microsoft.Xna.Framework;
using Terraria;

namespace JueMingR.TerrariaHost.Companions
{
    // 短期现选层：每一步从真实位置出发，试几个候选动作，用 CompanionMotionForecast 推演，
    // 用同一套打分挑一个，然后按的就是预演的那串键。
    //
    // Compare predicted landings locally. Arrival bonuses and penalties never enter
    // the navigator's history of actual progress. Do not turn a refused
    // descent into a jump in place just to outrank the idle penalty.
    internal sealed class CompanionStepSelector
    {
        private const int MinHorizon = 36;
        internal const int MaxHorizon = 120;
        private const float VerticalWeight = 1.5f;
        // 沿路线走时，离路线越偏越差：偏出去的代价要盖过"抄近路"省下的那点路程。
        private const float LateralWeight = 1.5f;
        private const float AirbornePenalty = 40f;
        private const float NoProgressPenalty = 8f;
        private const float ProgressEpsilon = 2f;
        // 原地不动的候选（顶着墙、卡在缝里）重罚：站着就是愣住。
        private const float StuckMovement = 2f;
        private const float StuckPenalty = 100f;
        // 推演里到达目标的候选直接算最好的结果：到达判定与调用方同一份。
        private const float ArrivedBonus = 50f;
        // "先停稳再起跳"：水平速度小于这个值就算停稳；最多等这么多帧，免得站着不动。
        private const float SettleSpeed = 0.5f;
        private const int MaxSettleFrames = 12;

        internal enum Kind { Stand, Walk, JumpFull, JumpShort, JumpSettled, Drop, JumpTurn }
        internal static int InputBit(Kind kind, int direction) =>
            kind == Kind.Stand ? 0 : 1 << ((int)kind * 3 + direction + 1);

        // 选中的程序：从决定那一刻的状态出发，按 Kind/Direction/JumpHold/ReleasePrefix 逐帧出键。
        internal struct Program
        {
            internal Kind Kind;
            internal int Direction, JumpHold, ReleasePrefix, Length;
            // JumpSettled 专用：前多少帧先松手停稳，之后才原地起跳。
            internal int Settle;
            // Walk 专用：前多少帧按住方向，之后松手让身体滑到停稳。
            internal int Hold;
            internal Vector2 Goal;
            // 这条程序自己的推演轨迹：每个候选一份缓冲，跑偏检查和路径线都读这一份。
            internal Vector2[] Predicted;
            internal bool Landed, CheckedDrop, RunUp, RetreatProbe;
        }

        private readonly Vector2[] ownTrail = new Vector2[MaxHorizon + 1];
        private readonly Vector2[] awayTrail = new Vector2[MaxHorizon + 1];
        private readonly Vector2[] trialTrail = new Vector2[MaxHorizon + 1];
        // A fatal held stride can still have a safe release before the lip.
        // Keep the initial supported prefix only, reused by both directions.
        private readonly CompanionMotionState[] stride = new CompanionMotionState[MaxHorizon + 1];
        // 走候选松手滑行那一段的轨迹：与主推演分开存，选中滑行结果时再写回 trialTrail。
        private readonly Vector2[] coastTrail = new Vector2[MaxHorizon + 1];
        internal Point? Missing { get; private set; }
        private int horizon = MinHorizon;
        private int walkWindow = MinHorizon;
        private bool walkMeetsZone, blockedUnroutedLift;
        private int failedInputs;

#if DEBUG
        private static int stepsThisTick, scoresThisTick, worstStepsPerTick;
        internal static int StepsThisTick => stepsThisTick;
        internal static int ScoresThisTick => scoresThisTick;
        internal static int WorstStepsPerTick => worstStepsPerTick;
        internal static void BeginTick() { stepsThisTick = scoresThisTick = 0; }
        internal static int EndTick() { if (stepsThisTick > worstStepsPerTick) worstStepsPerTick = stepsThisTick; return stepsThisTick; }
        // 断言里按场景重置，避免把别的场景的峰值算进来。
        internal static void ResetWorst() { worstStepsPerTick = 0; }
#endif

        // 按程序第 frame 帧的按键。跳的按下沿：前 ReleasePrefix 帧必须不按跳，原版才肯起跳。
        // 走：前 Hold 帧按住方向，之后松手——真实身体带着速度是停不住的，要停在评分最好的那一格必须提前松手。
        internal static CompanionMotionInput InputAt(in Program program, int frame) =>
            program.Kind == Kind.Walk && frame >= program.Hold
                ? Released
                : InputFor(program.Kind, program.Direction, program.JumpHold, program.ReleasePrefix, program.Settle, frame);

        private static readonly CompanionMotionInput Released = new CompanionMotionInput(false, false, false, false, false);

        // 松手后地面摩擦每帧把水平速度减 RunSlow，减到 RunSlow 以内直接归零；
        // 所以"现在就松手会滑多远"可以按当前速度直接算出来，不必再推演一遍。
        internal static float RestDrift(float velocityX, float runSlow)
        {
            float speed = Math.Abs(velocityX);
            if (runSlow <= 0f || speed <= runSlow) return 0f;
            float steps = (float)Math.Floor(speed / runSlow);
            return Math.Sign(velocityX) * (steps * speed - runSlow * steps * (steps + 1f) / 2f);
        }

        // 一次满跳从起跳到落回同一高度要多少帧：按住跳的帧数（期间上升速度钉在起跳速度上）
        // + 松手后减速到最高点的帧数 + 从最高点落回来的帧数。
        private static float JumpAirtime(in CompanionMotionBody body, float gravity)
        {
            float speed = body.JumpSpeed;
            int hold = Math.Max(1, body.JumpHeight);
            float rise = hold * speed + speed * speed / (2f * gravity);
            return hold + speed / gravity + (float)Math.Sqrt(2f * rise / gravity);
        }

        // 落点评分之外的三项罚分：还悬在空中、一步没进展、原地不动。
        private static float Adjust(float cost, in CompanionMotionState end, in CompanionMotionState start, bool grounded, bool arrived, float startCost)
        {
            if (arrived) return cost - ArrivedBonus;
            if (!grounded) cost += AirbornePenalty;
            if (cost >= startCost - ProgressEpsilon) cost += NoProgressPenalty;
            if (Vector2.Distance(end.Position, start.Position) < StuckMovement) cost += StuckPenalty;
            return cost;
        }

        private static CompanionMotionInput InputFor(Kind kind, int direction, int jumpHold, int release, int settle, int frame)
        {
            bool left = direction < 0, right = direction > 0;
            switch (kind)
            {
                case Kind.Stand:
                    return new CompanionMotionInput(false, false, false, false, false);
                case Kind.Walk:
                    return new CompanionMotionInput(left, right, false, false, false);
                case Kind.Drop:
                    // Only until clear of the source platform. Consider and
                    // Decide both hand off after the same one-tile descent.
                    return new CompanionMotionInput(left, right, false, true, false);
                case Kind.JumpSettled:
                case Kind.JumpTurn:
                    // 先松手等地面摩擦把水平速度停掉，再原地起跳：带着速度起跳会漂走，
                    // 踩不上头顶那块窄平台。前 settle 帧不按任何键，之后只按跳。
                    if (frame < settle) return new CompanionMotionInput(false, false, false, false, false);
                    int jumpFrame = frame - settle;
                    bool turn = kind == Kind.JumpTurn && jumpFrame >= release + jumpHold;
                    return new CompanionMotionInput(turn && left, turn && right,
                        jumpFrame >= release && jumpFrame < release + jumpHold, false, false);
                default:
                    bool jump = frame >= release && frame < release + jumpHold;
                    return new CompanionMotionInput(left, right, jump, false, false);
            }
        }

        // 选一个程序。feet 是身体脚点，goal 是最终要去的脚点（主人的位置）。
        // path 是路线层给的方向（没有路线时为 null，按直线距离打分）。
        // desired 与调用方同一份到达判定：推演里"到了就停"，否则长窗口会把走过头的走法判成更差。
        // allowRetreat：路线已经在给方向时不要"认准退开"——路线自己会放弃，退开只会把身体带离它。
        internal bool Choose(Player body, CompanionMobilitySnapshot mobility, Vector2 feet, Vector2 goal,
            CompanionRoutePath path, bool supported, NavigationAcceptance desired, bool allowRetreat, bool blockedLift,
            out Program program, int failed = 0)
        {
            failedInputs = failed;
            Missing = null;
            walkMeetsZone = false;
            blockedUnroutedLift = supported && blockedLift && path == null;
            var parameters = CompanionMotionBody.ForNavigator(body, mobility);
            var start = new CompanionMotionState
            {
                Position = body.position,
                Velocity = body.velocity,
                StairFall = body.stairFall,
                ReleaseJump = body.releaseJump,
                Jump = body.jump,
                FallStart = supported ? (int)(body.position.Y / 16f) : body.fallStart,
            };
            // 起跳要求上一帧没按跳：原版 releaseJump 就是上一帧的判定结果。
            int release = start.ReleaseJump ? 0 : 1;
            // 刚落地的那一帧：身体已经贴在地上，原版却还没把下落速度清零。预演照抄这个速度，
            // 头几帧会把身体当成"还在空中"，走和跳的备选全被"离开支撑又落地"截成几帧，
            // 选出来的等于站着不动。站在地上就按落地后的状态推演；起跳也顺延一帧（原版这一帧确实不能起跳）。
            if (supported && Math.Abs(body.velocity.Y) > 0.01f) { start.Velocity.Y = 0f; release = 1; }
            // 窗口必须够一次满跳落地，否则跳永远"还悬在空中"而被罚。
            // 原版按住跳的前 jumpHeight 帧把上升速度钉回起跳速度，之后才由重力减速；
            // 滞空 = 按住帧数 + 减速到最高点的帧数 + 从最高点落回地面的帧数。
            // 原来的估法漏了按住的那一段：重力 0.4 时窗口只有 42 帧，而满跳落地要 51 帧，
            // 于是每个跳都被截在半空，落地那一下永远算不出来。
            float gravity = Math.Max(0.02f, Math.Abs(body.gravity));
            horizon = (int)Math.Ceiling(JumpAirtime(parameters, gravity)) + 16;
            if (horizon < MinHorizon) horizon = MinHorizon;
            if (horizon > MaxHorizon) horizon = MaxHorizon;
            // 走不需要等落地：它的窗口按正常重力下的满跳落地帧数封顶，
            // 免得低重力区一次"认准退开"就是三四百像素。
            walkWindow = Math.Min(horizon, (int)Math.Ceiling(JumpAirtime(parameters, Player.defaultGravity)) + 16);
            int direction = Math.Abs(goal.X - feet.X) > 2f ? Math.Sign(goal.X - feet.X) : 0;
            float startCost = Score(path, goal, feet);
            Program best = default;
            float bestCost = float.MaxValue;
            bool any = false;
            Program away = default;
            float awayCost = float.MaxValue;
            bool awayAny = false;
            bool blockedDrop = false;
            bool checkedDrop = false;

            if (!supported)
            {
                // 空中：跳到一半被重新决定时，"继续按住跳"和"松开跳"都必须进备选。
                // 只给走的备选，等于每次改主意（主人挪动、推演跑偏）都把起跳的按住阶段掐断——
                // 身体永远跳不到该到的高度，还会为了追主人左右乱拐。还能按多少帧由身体自己的 jump 计数说了算。
                for (int steer = -1; steer <= 1; steer++)
                {
                    Consider(Kind.Walk, steer, 0, release, true, body, mobility, parameters, start, feet, goal, path, desired, startCost, ref best, ref bestCost, ref any, ownTrail);
                    if (start.Jump > 0)
                        Consider(Kind.JumpFull, steer, start.Jump, 0, true, body, mobility, parameters, start, feet, goal, path, desired, startCost, ref best, ref bestCost, ref any, ownTrail);
                }
                // After knockback, coasting can miss the near edge of a bank
                // while holding the return key clears its far edge. Try one
                // finite steering pulse, only when resuming an airborne cast
                // approach. Threat control and committed jumps still own input.
                if (desired.Kind == NavigationGoalKind.FishingStand && direction != 0)
                    Consider(Kind.Walk, direction, 0, release, true, body, mobility, parameters, start, feet, goal,
                        path, desired, startCost, ref best, ref bestCost, ref any, ownTrail, coastToBank: true);
            }
            else
            {
                // 走：朝目标与反方向各一条；目标在正上/正下方时两个方向都试，避免原地不动。
                int toward = direction != 0 ? direction : 1;
                Consider(Kind.Walk, toward, 0, release, false, body, mobility, parameters, start, feet, goal, path, desired, startCost, ref best, ref bestCost, ref any, ownTrail);
                Consider(Kind.Walk, -toward, 0, release, false, body, mobility, parameters, start, feet, goal, path, desired, startCost, ref away, ref awayCost, ref awayAny, awayTrail);
                if (awayAny && awayCost < bestCost && (path != null || direction == 0 || !any && !Missing.HasValue || awayCost < startCost))
                {
                    best = away;
                    bestCost = awayCost;
                    any = true;
                }

                // 跳与穿平台只在需要时推演（省下大量预测）：走没进展、目标在上方，或目标在下方。
                float rise = (feet.Y - goal.Y) * body.gravDir;
                // A legal walking prefix can still use up the only viable
                // takeoff. Compare jumps now, before braking at the boundary.
                bool needExpensive = failed != 0 || walkMeetsZone || !any || bestCost >= startCost - ProgressEpsilon || rise > 16f || rise < -16f;
                // A rejected lift leaves the horizontal walk available. Do not
                // replace useful steps with a jump into the same overhead slab.
                if (needExpensive && !(blockedLift && any && bestCost < startCost))
                {
                    float inlet = feet.X;
                    bool routedDescent = path != null && path.ApproachingDrop(feet, out inlet);
                    bool canDrop = CompanionTerrain.TryDropThrough(body, out _) &&
                        (!routedDescent || Math.Abs(inlet - feet.X) <= 12f);
                    if (canDrop)
                    {
                        checkedDrop = true;
                        // A vertical fall may miss the bank under a wall.
                        // Compare the full landing with and without steering.
                        Consider(Kind.Drop, 0, 0, release, false, body, mobility, parameters, start, feet, goal, path, desired, startCost, ref best, ref bestCost, ref any, ownTrail);
                        if (rise < -desired.Vertical && direction != 0)
                            Consider(Kind.Drop, direction, 0, release, false, body, mobility, parameters, start, feet, goal, path, desired, startCost, ref best, ref bestCost, ref any, ownTrail);
                        blockedDrop = rise < -desired.Vertical && Math.Abs(feet.X - goal.X) <= desired.Horizontal &&
                            best.Kind != Kind.Drop && bestCost >= startCost;
                    }
                    // The press sets the counter. Only subsequent held updates
                    // decrement it, so a full jump needs the extra press frame.
                    // If only the trailing foot overlaps a solid neighbor,
                    // take the short walk into the proven inlet first.
                    if (routedDescent && !canDrop && any && best.Kind == Kind.Walk &&
                        best.Direction * (inlet - feet.X) > 0 && Math.Abs(inlet - feet.X) < 16f)
                    {
                        program = best;
                        return true;
                    }
                    int fullHold = start.Jump > 0 ? 0 : parameters.JumpHeight + 1;
                    // 跳按规则枚举：左、右、原地三个方向 × 满跳/短跳。
                    // 不手写"该往哪边跳"——目标在正上方时原地起跳自然就在里面。
                    for (int jumpDirection = -1; jumpDirection <= 1; jumpDirection++)
                    {
                        Consider(Kind.JumpFull, jumpDirection, fullHold, release, false, body, mobility, parameters, start, feet, goal, path, desired, startCost, ref best, ref bestCost, ref any, ownTrail);
                        Consider(Kind.JumpShort, jumpDirection, 1, release, false, body, mobility, parameters, start, feet, goal, path, desired, startCost, ref best, ref bestCost, ref any, ownTrail);
                    }
                    // 带着水平速度时"原地跳"并不原地：先松手停稳再跳，才踩得上头顶那块窄平台。
                    // 已经停稳时它与"原地满跳"是同一串键，不重复推演。
                    if (Math.Abs(body.velocity.X) > SettleSpeed)
                        Consider(Kind.JumpSettled, 0, fullHold, release, false, body, mobility, parameters, start, feet, goal, path, desired, startCost, ref best, ref bestCost, ref any, ownTrail);
                    // After a failed real step try turning only once the
                    // rising body has cleared the lip. Use the exact same
                    // late directional input in forecast and delivery.
                    if (failed != 0 && !blockedLift && !blockedDrop && fullHold > 0 &&
                        (!any || bestCost >= startCost - ProgressEpsilon))
                        for (int turn = -1; turn <= 1; turn += 2)
                            Consider(Kind.JumpTurn, turn, fullHold, release, false, body, mobility, parameters,
                                start, feet, goal, path, desired, startCost, ref best, ref bestCost, ref any, ownTrail);
                }
            }

            best.CheckedDrop = checkedDrop;
            bool stalled = supported && any && bestCost >= startCost + StuckPenalty && !allowRetreat && !blockedLift;
            if (!any || blockedDrop && bestCost >= startCost || stalled)
            {
                // No safe forecast (fall risk, missing section or native substep).
                // 这时站着比送死好；路线层会另外给方向。
                program = new Program
                {
                    Kind = Kind.Stand,
                    Direction = 0,
                    JumpHold = 0,
                    ReleasePrefix = release,
                    // A local hazard can clear or a potion can change the
                    // threshold without a route change or a moving target.
                    Length = blockedDrop || stalled ? 6 : horizon,
                    Goal = goal,
                    Predicted = null,
                    Landed = false,
                };
                return false;
            }

            // A failed real approach may probe a short distance for another
            // takeoff. Never repeat an entire forecast window backwards.
            if (supported && allowRetreat && awayAny && !Missing.HasValue && bestCost >= startCost - ProgressEpsilon &&
                // A run-up for an ascent cannot spend the present shelf.
                // A real descent remains available via ordinary scoring.
                ((feet.Y - goal.Y) * body.gravDir <= desired.Vertical || away.Landed &&
                    (away.Predicted[away.Length].Y - start.Position.Y) * body.gravDir <= 16f))
            {
                best = away;
                best.RetreatProbe = true;
                for (int i = 1; i < best.Length; i++)
                    if (Math.Abs(best.Predicted[i].X - start.Position.X) >= 32f)
                    {
                        best.Length = i;
                        break;
                    }
            }
            program = best;
            return true;
        }

        private void Consider(Kind kind, int direction, int jumpHold, int release, bool airborne,
            Player body, CompanionMobilitySnapshot mobility, in CompanionMotionBody parameters, in CompanionMotionState start,
            Vector2 feet, Vector2 goal, CompanionRoutePath path, NavigationAcceptance desired, float startCost,
            ref Program best, ref float bestCost, ref bool any, Vector2[] trail, bool coastToBank = false)
        {
            if (!airborne && kind != Kind.Walk && (failedInputs & InputBit(kind, direction)) != 0) return;
            var state = start;
            int frames = 0;
            // An air handoff may land on its very first step. Qualify that
            // touchdown too, before scoring any post-landing movement.
            bool leftSupport = airborne, rejected = false, grounded = true, arrived = false, coastOnly = false;
            trialTrail[0] = state.Position;
            CompanionMotionState previous = start;
            // 动作做到"站着的、评分最好的那一刻"为止：再多按只会走过头。
            // 目标在上方时，走是走不上去的，最好的位置就是它的正下方——在那里停下，下一步才谈得上起跳。
            // 一步都没改善时不截断：那种动作本来就是用来脱困的（退开），截成零长度就等于站着不动。
            int closestFrame = 0;
            float closestCost = startCost;
            CompanionMotionState closestState = start;
            // 走：真实身体带着速度是停不住的，所以每一帧都按"现在就松手会停在哪"再打一次分，
            // 挑停得最好的那一帧；按住到那一帧后松手滑行，滑稳的位置才是这个候选的结果。
            int restFrame = -1, strideFrames = 0;
            float restCost = startCost;
            CompanionMotionState restState = start;
            // JumpSettled：先松手等摩擦把水平速度停掉，停稳了才起跳。
            int settleFrames = 0;
            bool settled = kind != Kind.JumpSettled && kind != Kind.JumpTurn;
            int hold = MaxHorizon;
            int window = kind == Kind.Walk ? walkWindow : horizon;
            // Extend only an unfinished airborne segment up to the existing
            // trail limit. A 44-tile protected drop exceeds a normal jump window.
            while (frames < window || leftSupport && !grounded && frames < MaxHorizon)
            {
                if (!settled && (Math.Abs(state.Velocity.X) <= SettleSpeed || settleFrames >= MaxSettleFrames)) settled = true;
                if (!settled) settleFrames++;
                // Air drag is half ground drag. This estimate only chooses
                // the release edge. Forecast and replay the actual coast all
                // the way to contact, including collision and fall checks.
                if (coastToBank && frames < hold && state.Velocity.X * direction > 0f &&
                    (feet.X + (state.Position.X - start.Position.X) +
                        RestDrift(state.Velocity.X, parameters.RunSlow * .5f) - goal.X) * direction >= 0f)
                    hold = frames;
                var input = frames >= hold ? Released :
                    InputFor(kind, direction, jumpHold, release, settled ? settleFrames : int.MaxValue, frames);
                if (input.Down && (state.Position.Y - start.Position.Y) * parameters.GravDir > 16f)
                    input = new CompanionMotionInput(direction < 0, direction > 0, false, false, false);
                previous = state;
                if (!CompanionMotionForecast.TryStep(parameters, input, ref state, out _, out grounded, out var missing))
                {
                    if (missing.HasValue)
                    {
                        if (!Missing.HasValue) Missing = missing;
                        // Preserve known walking room, never an incomplete
                        // airborne landing. Delivery checks braking every tick.
                        if (!leftSupport && !airborne && kind == Kind.Walk && frames > 0)
                        {
                            state = previous;
                            grounded = true;
                            break;
                        }
                    }
                    rejected = true;
                    break;
                }
#if DEBUG
                stepsThisTick++;
#endif
                if (CompanionZoneMotion.Enters(body, previous.Position, state.Position) ||
                    CompanionFallSafety.DangerousLiquid(body, state.Position))
                {
                    if (kind == Kind.Walk && !airborne) walkMeetsZone = true;
                    // The last dry step can carry enough speed to coast
                    // into lava or a zone, including on a retreat probe.
                    // Admit only a forecast that actually brakes in time.
                    if (kind != Kind.Walk || airborne || restFrame < 0) return;
                    coastOnly = true;
                    break;
                }
                frames++;
                trialTrail[frames] = state.Position;
                if (!grounded) leftSupport = true;
                if (grounded)
                {
                    Vector2 hereFeet = feet + (state.Position - start.Position);
                    float here = Score(path, goal, hereFeet);
                    if (here < closestCost) { closestCost = here; closestFrame = frames; closestState = state; }
                    if (kind == Kind.Walk && !leftSupport)
                    {
                        stride[strideFrames = frames] = state;
                        var drift = new Vector2(RestDrift(state.Velocity.X, parameters.RunSlow), 0f);
                        float rest = CompanionZoneMotion.Enters(body, state.Position, state.Position + drift) ?
                            float.MaxValue : Score(path, goal, hereFeet + drift);
                        if (rest < restCost) { restCost = rest; restFrame = frames; restState = state; }
                    }
                }
                // 推演里到了就停：调用方到了会停，走过头不该被算成更差。
                // 必须落地才算到：空中路过目标不算，否则跳会为了"路过"拿到到达奖励。
                if (grounded && desired.ObservesArrival(feet + (state.Position - start.Position), goal, state.Velocity, true))
                {
                    arrived = true;
                    break;
                }
                // 离开支撑又落地：这个动作到此为止，按落点评分，落地后朝哪走由下一次决定。
                // 不这样算的话，"走下去再落地"会被一路算到窗口末尾（走出去几百像素），
                // 永远选不上——绕路场景就卡在平台边缘这一步。
                if (leftSupport && grounded) break;
            }
            if (rejected) return;
            int loss = 0;
            if (leftSupport && !coastOnly)
            {
                // Judge the landing reached by this exact hold/release and
                // horizontal velocity, including jump, Down and air handoff.
                // A failed held walk can still have a safe earlier release.
                loss = grounded ? CompanionFallSafety.LandingLoss(body, state.Position, state.FallStart) :
                    CompanionFallSafety.CanContinueFlight(body, mobility) ||
                    CompanionFallSafety.CanFinishDescent(body, parameters, state) ? 0 : body.statLife;
                if (loss >= body.statLife)
                {
                    if (kind != Kind.Walk || restFrame < 0) return;
                    coastOnly = true;
                }
            }
            if (coastOnly && restFrame > 0)
            {
                // Do not select a release whose stopping distance already
                // extends beyond the last supported stride. The estimate
                // only shortlists the input; forecast the full coast below.
                float last = stride[strideFrames].Position.X;
                while (restFrame > 0)
                {
                    restState = stride[restFrame];
                    float stop = restState.Position.X + RestDrift(restState.Velocity.X, parameters.RunSlow);
                    if ((stop - last) * direction <= 0) break;
                    restFrame--;
                }
                if (restFrame == 0) restState = start;
            }
            if (!arrived && closestFrame > 0 && closestFrame < frames)
            {
                frames = closestFrame;
                state = closestState;
                grounded = true;
                loss = 0;
            }

            Vector2 endFeet = feet + (state.Position - start.Position);
            // Reaching the follow band at running speed is not a safe
            // stopping point. If release there would overshoot the owner
            // and lose support, replay the earlier release through rest.
            // Leave intentional walk-offs and airborne landings alone.
            bool brakeArrival = false;
            if (arrived && !leftSupport && kind == Kind.Walk && desired.Kind == NavigationGoalKind.Follow)
            {
                float drift = RestDrift(state.Velocity.X, parameters.RunSlow);
                brakeArrival = (endFeet.X + drift - goal.X) * drift > 0f &&
                    !CompanionNativeContact.Supported(body, state.Position + new Vector2(drift, 0f));
            }
            float cost = coastOnly || brakeArrival ? float.MaxValue : Adjust(Score(path, goal, endFeet), state, start, grounded, arrived, startCost)
                + InjuryPenalty(loss, airborne, startCost);
            hold = Math.Min(hold, frames);
            // 走：按住到"松手后停得最好"的那一帧，再松手滑到停稳。滑行途中滑出边缘按同样的防摔判定处理。
            if (kind == Kind.Walk && restFrame >= 0 && (!arrived || brakeArrival))
            {
                Array.Copy(trialTrail, coastTrail, restFrame + 1);
                var coast = restState;
                int coastFrames = restFrame;
                bool coastLeft = false, coastGrounded = true, coastRejected = false;
                while (coastFrames < (brakeArrival ? MaxHorizon : horizon) || coastLeft && !coastGrounded && coastFrames < MaxHorizon)
                {
                    if (coastGrounded && Math.Abs(coast.Velocity.X) <= parameters.RunSlow) break;
                    if (!CompanionMotionForecast.Step(parameters, Released, ref coast, out _, out bool coastStep)) { coastRejected = true; break; }
#if DEBUG
                    stepsThisTick++;
#endif
                    if (CompanionZoneMotion.Enters(body, coastTrail[coastFrames], coast.Position) ||
                        CompanionFallSafety.DangerousLiquid(body, coast.Position)) { coastRejected = true; break; }
                    coastFrames++;
                    coastTrail[coastFrames] = coast.Position;
                    if (!coastStep) coastLeft = true;
                    coastGrounded = coastStep;
                    if (coastLeft && coastStep) break;
                }
                int coastLoss = !coastLeft ? 0 : !coastGrounded ? body.statLife :
                    CompanionFallSafety.LandingLoss(body, coast.Position, coast.FallStart);
                if (!coastRejected && (!brakeArrival || !coastLeft && Math.Abs(coast.Velocity.X) <= parameters.RunSlow) &&
                    (!coastOnly || coastGrounded) &&
                    (coastLoss < body.statLife || !coastGrounded && (CompanionFallSafety.CanContinueFlight(body, mobility) ||
                        CompanionFallSafety.CanFinishDescent(body, parameters, coast))))
                {
                    Vector2 stop = feet + (coast.Position - start.Position);
                    bool received = coastGrounded && desired.ObservesArrival(stop, goal, coast.Velocity, true);
                    float coastCost = Adjust(Score(path, goal, stop), coast, start, coastGrounded, received, startCost)
                        + InjuryPenalty(coastLoss, airborne, startCost);
                    if (coastCost < cost)
                    {
                        cost = coastCost;
                        frames = coastFrames;
                        state = coast;
                        grounded = coastGrounded;
                        hold = restFrame;
                        Array.Copy(coastTrail, trialTrail, frames + 1);
                    }
                }
            }
            if (!airborne && kind == Kind.Walk && (failedInputs & InputBit(kind, direction)) != 0 &&
                !arrived && cost >= startCost - ProgressEpsilon) return;
            if (blockedUnroutedLift)
            {
                // A blocked lift has already tried the airborne opening.
                // Don't let the generic stuck penalty turn a rejected exit
                // into a blind jump off the ledge. Filter before ranking,
                // including the walk used by the separate retreat probe.
                var delta = state.Position - start.Position;
                if (kind != Kind.Walk && (!grounded || DistanceCost(feet + delta, goal) >= startCost)) return;
                if (kind == Kind.Walk && direction * (goal.X - feet.X) <= 0f &&
                    (!grounded || delta.Y * body.gravDir > 16f)) return;
            }
            if (!airborne && jumpHold > 0 && !blockedUnroutedLift)
            {
                // A long jump onto the roof above a routed descent can
                // project past the doorway below it. Prefer the advancing
                // ground approach while the inlet is on this same floor.
                if (!arrived && grounded && path != null && best.Kind == Kind.Walk && best.Landed &&
                    bestCost < startCost - ProgressEpsilon && (start.Position.Y - state.Position.Y) * body.gravDir > 16f &&
                    path.ApproachingDrop(feet, out _)) return;
                // A higher goal beyond a ceiling cannot be reached by
                // repeating the same hop. Compare real forecast landings,
                // before the generic stall penalty makes waiting costlier.
                if (!arrived && grounded && path == null && desired.Kind == NavigationGoalKind.Follow &&
                    (feet.Y - goal.Y) * body.gravDir > desired.Vertical &&
                    Math.Abs(state.Position.Y - start.Position.Y) < 2f &&
                    DistanceCost(feet + (state.Position - start.Position), goal) >= startCost - ProgressEpsilon)
                    return;
                // A same-level hop that lands with its final toe on a
                // cliff still carries speed. Count it only if it has room
                // to coast on that support or a real flight handoff.
                if (grounded && (goal.Y - feet.Y) * body.gravDir >= -desired.Vertical &&
                    Math.Abs(state.Position.Y - start.Position.Y) < 2f &&
                    !CompanionFallSafety.CanContinueFlight(body, mobility))
                {
                    float drift = RestDrift(state.Velocity.X, parameters.RunSlow);
                    var coast = state.Position + new Vector2(drift, 0);
                    if (drift != 0 && !CompanionNativeContact.Supported(body, coast)) return;
                    // A jump that only runs along a continuous floor
                    // cannot replace a rejected gap takeoff. Keep real wall
                    // clears, hole crossings and detours in the comparison.
                    if (path == null && !walkMeetsZone &&
                        ContinuousFloor(body, state.Position.X - start.Position.X)) return;
                }
                // Hopping away from a wall must not beat waiting just because
                // standing still incurs StuckPenalty. Compare actual landing
                // distance before that penalty. Routed detours still advance.
                if (!arrived && (goal.Y - feet.Y) * body.gravDir >= -desired.Vertical &&
                    (Score(path, goal, feet + (state.Position - start.Position)) >= startCost ||
                     Math.Abs(state.Position.Y - start.Position.Y) < 2 && Math.Abs(state.Position.X - start.Position.X) < 8)) return;
                // A jump that merely spends more time in the air to drift
                // further along the same lower floor delays the descent.
                if (grounded && best.Landed && (best.Kind == Kind.Walk || best.Kind == Kind.Drop) &&
                    bestCost < startCost - ProgressEpsilon && (goal.Y - feet.Y) * body.gravDir > desired.Vertical &&
                    (best.Predicted[best.Length].Y - start.Position.Y) * body.gravDir > 16f &&
                    Math.Abs(best.Predicted[best.Length].Y - state.Position.Y) < 2f) return;
            }
            // A native Down and walking off an overlapping platform may
            // converge to the same landing. Choose the earlier drop while
            // the entire footprint is free; no jump or extra run-up needed.
            bool earlierDrop = kind == Kind.Drop && grounded && loss == 0 && best.Kind == Kind.Walk && best.Landed &&
                (goal.Y - feet.Y) * body.gravDir > desired.Vertical &&
                Math.Abs(state.Position.Y - best.Predicted[best.Length].Y) < 2f &&
                cost < startCost && cost <= bestCost + 24f;
            if (!earlierDrop && cost >= bestCost) return;
            // 台边的可用脚点允许亚格偏移。平地走和跳能到同一落脚处时，
            // 不为进展容差内的取整差起跳。换层、跨障或已有空中动作不受影响。
            if (!airborne && !arrived && jumpHold > 0 && grounded && best.Kind == Kind.Walk && best.Landed &&
                bestCost < startCost - ProgressEpsilon && bestCost - cost <= ProgressEpsilon &&
                Math.Abs(state.Position.Y - start.Position.Y) <= ProgressEpsilon &&
                Vector2.DistanceSquared(state.Position, best.Predicted[best.Length]) <= ProgressEpsilon * ProgressEpsilon) return;

            bestCost = cost;
            any = true;
            Array.Copy(trialTrail, trail, frames + 1);
            best = new Program
            {
                Kind = kind,
                Direction = direction,
                JumpHold = jumpHold,
                ReleasePrefix = release,
                Settle = settleFrames,
                Hold = hold,
                // The resting point proves a safe fallback at the lip. On
                // the release frame, the acquired speed may now make an
                // upward running jump viable that failed from a standstill.
                RunUp = coastOnly && hold > 0 && hold < frames &&
                    (feet.Y - goal.Y) * body.gravDir > desired.Vertical,
                Length = frames,
                Goal = goal,
                Predicted = trail,
                Landed = grounded,
            };
        }

        private static bool ContinuousFloor(Player body, float dx)
        {
            if (Math.Abs(dx) > 6 * 16f) return false;
            var from = body.position;
            var contact = CompanionNativeContact.PlatformContact.Native(body, false, false);
            for (float at = 0; at < Math.Abs(dx); at += 16f)
            {
                var velocity = new Vector2(Math.Sign(dx) * Math.Min(16f, Math.Abs(dx) - at), body.gravDir);
                if (!CompanionNativeContact.TryMove(body, from, velocity, contact, false, out var step) ||
                    step.Wall || !step.Ground) return false;
                from = step.Position;
            }
            return true;
        }

        // In flight prefer an uninjured touchdown over a closer harmful one.
        // On the ground an idle step upstairs must not defeat a viable descent.
        private static float InjuryPenalty(int loss, bool airborne, float startCost) =>
            loss <= 0 ? 0 : (airborne ? startCost : 0) + StuckPenalty + Math.Min(loss, 100);

        private static float DistanceCost(Vector2 feet, Vector2 goal) =>
            Math.Abs(goal.X - feet.X) + VerticalWeight * Math.Abs(goal.Y - feet.Y);

        // Navigator detaches stale or distant paths before selection. Keep the
        // same scale for all hypothetical landings within one comparison.
        private static float Score(CompanionRoutePath path, Vector2 goal, Vector2 feet)
        {
#if DEBUG
            scoresThisTick++;
#endif
            return path == null ? DistanceCost(feet, goal) : path.Remaining(feet, out float off) + off * LateralWeight;
        }
    }
}
