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

        internal enum Kind { Stand, Walk, JumpFull, JumpShort, JumpSettled, Drop, JumpTurn, JumpApproach }
        internal static int InputBit(Kind kind, int direction) =>
            kind == Kind.Stand ? 0 : 1 << ((int)kind * 3 + direction + 1);

        // 选中的程序：从决定那一刻的状态出发，按 Kind/Direction/JumpHold/ReleasePrefix 逐帧出键。
        internal struct Program
        {
            internal Kind Kind;
            internal int Direction, JumpHold, ReleasePrefix, Length;
            // JumpSettled 专用：前多少帧先松手停稳，之后才原地起跳。
            internal int Settle;
            // Walk releases at Hold. A running handoff can then brake
            // against the original direction before coasting to contact.
            internal int Hold, BrakeEnd;
            internal Vector2 Goal;
            // 这条程序自己的推演轨迹：每个候选一份缓冲，跑偏检查和路径线都读这一份。
            internal Vector2[] Predicted;
            internal bool Landed, CheckedDrop, RunUp, RetreatProbe, SlowContact;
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
        private int landingReads, landingSteps;
        private bool unknownLanding, awaitingRoute;
        // One budget per choice, shared by all forecast landings.
        // Exhaustion leaves the ordinary score unchanged and cannot
        // override the movement boundary's independent unknown veto.
        internal const int LandingReadLimit = 160;
        internal int LandingReads => landingReads;
        internal int LandingSteps => landingSteps;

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
            (program.Kind == Kind.Walk || program.BrakeEnd != 0) && frame >= program.Hold
                ? AfterHold(program.Direction, frame, program.BrakeEnd)
                : InputFor(program.Kind, program.Direction, program.JumpHold, program.ReleasePrefix, program.Settle, frame);

        private static CompanionMotionInput AfterHold(int direction, int frame, int brakeEnd) =>
            frame < brakeEnd ? new CompanionMotionInput(direction > 0, direction < 0, false, false, false) : Released;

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
                case Kind.JumpApproach:
                    // Back out from under the lip, then reverse and jump.
                    // Replay the same launch frame that proved the landing.
                    return frame < release ? new CompanionMotionInput(right, left, false, false, false) :
                        new CompanionMotionInput(left, right, frame < release + jumpHold, false, false);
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
            out Program program, int failed = 0, bool awaitingReply = false, Rectangle reach = default, Rectangle solid = default)
        {
            failedInputs = failed;
            awaitingRoute = awaitingReply && supported && path == null;
            landingReads = landingSteps = 0;
            Missing = null;
            walkMeetsZone = false;
            blockedUnroutedLift = supported && blockedLift && path == null;
            var parameters = CompanionMotionBody.ForNavigator(body, mobility);
            parameters.ObserveSticky(body);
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
            // The route may expire during the release tail of a walk. Test
            // the remaining coast before steering back across a usable site.
            // Arrival still requires observed support and the native speed.
            if (supported && desired.RequiresStableSupport && desired.Near(feet, goal) &&
                !desired.ObservesArrival(feet, goal, start.Velocity, true) &&
                CoastToRest(body, parameters, start, feet, goal, desired, out program)) return true;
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
                    // A lower shelf may already line up with the next
                    // stroke. Score that window on the ordinary neutral
                    // jump, even though it returns to the same support.
                    bool workAbove = !reach.IsEmpty && !blockedLift && !blockedDrop &&
                        fullHold > 0 && !parameters.Web && rise > desired.Vertical;
                    bool aligned = workAbove && start.Position.X + body.width > reach.Left && start.Position.X < reach.Right &&
                        (parameters.GravDir > 0 ? start.Position.Y >= reach.Bottom : start.Position.Y + body.height <= reach.Top);
                    // 跳按规则枚举：左、右、原地三个方向 × 满跳/短跳。
                    // 不手写"该往哪边跳"——目标在正上方时原地起跳自然就在里面。
                    for (int jumpDirection = -1; jumpDirection <= 1; jumpDirection++)
                    {
                        Consider(Kind.JumpFull, jumpDirection, fullHold, release, false, body, mobility, parameters,
                            start, feet, goal, path, desired, startCost, ref best, ref bestCost, ref any, ownTrail,
                            reach: aligned && jumpDirection == 0 ? reach : default, solid: solid);
                        Consider(Kind.JumpShort, jumpDirection, 1, release, false, body, mobility, parameters, start, feet, goal, path, desired, startCost, ref best, ref bestCost, ref any, ownTrail);
                    }
                    // 带着水平速度时"原地跳"并不原地：先松手停稳再跳，才踩得上头顶那块窄平台。
                    // 已经停稳时它与"原地满跳"是同一串键，不重复推演。
                    if (Math.Abs(body.velocity.X) > SettleSpeed)
                        Consider(Kind.JumpSettled, 0, fullHold, release, false, body, mobility, parameters, start, feet, goal, path, desired, startCost, ref best, ref bestCost, ref any, ownTrail);
                    // A tiny overhang at the projected takeoff can stop
                    // a jump. Use the same supported run-up for this
                    // edge, not the final floor several jumps above it.
                    // It replaces, never adds to, the two direct trials.
                    if (!blockedLift && !blockedDrop && fullHold > 0 && !parameters.Web &&
                        path != null && (!any || bestCost >= startCost - ProgressEpsilon) &&
                        path.TryJumpEntry(feet, body.gravDir, body.width, out int edge))
                    {
                        int turn = Math.Sign(path.Points[edge + 1].X - path.Points[edge].X);
                        Consider(Kind.JumpApproach, turn, fullHold, MaxHorizon, false, body, mobility, parameters,
                            start, feet, goal, path, desired, startCost, ref best, ref bestCost, ref any, ownTrail,
                            approachEdge: edge);
                    }
                    else if (!blockedLift && !blockedDrop && fullHold > 0 && !parameters.Web &&
                        rise > 16f && rise <= CompanionRouteGrid.JumpRise(mobility) + 16f &&
                        Math.Abs(goal.X - feet.X) <= body.width && (!any || bestCost >= startCost - ProgressEpsilon))
                        for (int turn = -1; turn <= 1; turn += 2)
                            Consider(Kind.JumpApproach, turn, fullHold, MaxHorizon, false, body, mobility, parameters,
                                start, feet, goal, path, desired, startCost, ref best, ref bestCost, ref any, ownTrail);
                    // The far stand can be beyond a pit. When ordinary
                    // landings don't advance, try releasing at the first
                    // reachable hand window instead of running past it.
                    if (workAbove && direction != 0 && (!any || bestCost >= startCost - ProgressEpsilon) &&
                        (direction > 0 ? start.Position.X + body.width <= reach.Left : start.Position.X >= reach.Right))
                        Consider(Kind.JumpFull, direction, fullHold, release, false, body, mobility, parameters,
                            start, feet, goal, path, desired, startCost, ref best, ref bestCost, ref any, ownTrail, reach: reach, solid: solid);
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
            bool retreat = supported && allowRetreat && awayAny && !Missing.HasValue &&
                bestCost >= startCost - ProgressEpsilon;
            if (retreat)
            {
                for (int i = 1; i < away.Length; i++)
                    if (Math.Abs(away.Predicted[i].X - start.Position.X) >= 32f)
                    {
                        away.Length = i;
                        break;
                    }
                // A retreat for an ascent must free the takeoff or gain
                // height. Judge the capped stride we actually replay.
                retreat = (feet.Y - goal.Y) * body.gravDir <= desired.Vertical ||
                    OpensRise(body, start.Position, away.Predicted[away.Length]);
            }
            bool stalled = supported && any && bestCost >= startCost + StuckPenalty && !retreat && !blockedLift;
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
                    CheckedDrop = blockedDrop && !Missing.HasValue,
                    Goal = goal,
                    Predicted = null,
                    Landed = false,
                };
                return false;
            }

            // A failed real approach may probe a short distance for another
            // takeoff. Never repeat an entire forecast window backwards.
            if (retreat)
            {
                best = away;
                best.RetreatProbe = true;
            }
            program = best;
            return true;
        }

        private static bool OpensRise(Player body, Vector2 from, Vector2 to)
        {
            if (!CompanionNativeContact.Supported(body, to)) return false;
            float rise = (from.Y - to.Y) * body.gravDir;
            if (rise > ProgressEpsilon) return true;
            if (rise < -ProgressEpsilon) return false;
            var step = new Vector2(0, -16 * body.gravDir);
            var contact = CompanionNativeContact.PlatformContact.Geometry(false);
            for (int i = 0; i < 8; i++)
            {
                if (!CompanionNativeContact.TryMove(body, from, step, contact, false, out var former) ||
                    !CompanionNativeContact.TryMove(body, to, step, contact, false, out var next)) return false;
                if ((former.Position.Y - next.Position.Y) * body.gravDir > ProgressEpsilon) return true;
                if (next.Velocity.Y != step.Y) return false;
                from = former.Position;
                to = next.Position;
            }
            return false;
        }

        private bool CoastToRest(Player body, in CompanionMotionBody parameters, CompanionMotionState state,
            Vector2 feet, Vector2 goal, NavigationAcceptance desired, out Program program)
        {
            program = default;
            ownTrail[0] = state.Position;
            for (int frame = 1; frame <= MaxSettleFrames; frame++)
            {
                if (!CompanionMotionForecast.Step(parameters, Released, ref state, out _, out bool grounded)) return false;
#if DEBUG
                stepsThisTick++;
#endif
                if (!grounded || CompanionZoneMotion.Enters(body, ownTrail[frame-1], state.Position) ||
                    CompanionFallSafety.DangerousLiquid(body, state.Position)) return false;
                ownTrail[frame] = state.Position;
                if (Math.Abs(state.Velocity.X) > parameters.RunSlow) continue;
                var stop = feet + (state.Position - ownTrail[0]);
                // Reserve the drift at the first speed the receiver will
                // accept. It can release control before the last coast tick.
                if (!desired.ObservesArrival(stop, goal, state.Velocity, grounded) ||
                    Math.Abs(stop.X - goal.X) + Math.Abs(RestDrift(1.25f, parameters.RunSlow)) > desired.Horizontal)
                    return false;
                program = new Program { Kind = Kind.Walk, Goal = goal, Predicted = ownTrail, Length = frame, Landed = true };
                return true;
            }
            return false;
        }

        // Use the same fractional footprint to score the hand window
        // and to recheck the remaining committed jump at the live hand.
        internal static bool CrossesPlacement(Player body, Rectangle block, Vector2[] trail, int start, int end)
        {
            for (int i = start; i <= end; i++)
            {
                var p = trail[i];
                if (p.X < block.Right && p.X + body.width > block.Left &&
                    p.Y < block.Bottom && p.Y + body.height > block.Top) return true;
            }
            return false;
        }

        private void Consider(Kind kind, int direction, int jumpHold, int release, bool airborne,
            Player body, CompanionMobilitySnapshot mobility, in CompanionMotionBody parameters, in CompanionMotionState start,
            Vector2 feet, Vector2 goal, CompanionRoutePath path, NavigationAcceptance desired, float startCost,
            ref Program best, ref float bestCost, ref bool any, Vector2[] trail, bool coastToBank = false, int approachEdge = -1,
            Rectangle reach = default, Rectangle solid = default)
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
            int hold = MaxHorizon, brakeEnd = 0;
            bool seekHand = !reach.IsEmpty;
            int window = kind == Kind.Walk ? walkWindow : horizon;
            // Extend only an unfinished airborne segment up to the existing
            // trail limit. A 44-tile protected drop exceeds a normal jump window.
            while (frames < window || leftSupport && !grounded && frames < MaxHorizon)
            {
                if (kind == Kind.JumpApproach && release == MaxHorizon)
                {
                    // The outward stride must keep support. Reserve room
                    // for the body's width and the target tile's half-width.
                    if (!grounded || frames >= MaxHorizon / 3) return;
                    float x = feet.X + state.Position.X - start.Position.X;
                    if (approachEdge >= 0 ? (path.Points[approachEdge].X - x) * direction >= body.width * .5f :
                        (goal.X - x) * direction >= body.width + 8f) release = frames;
                }
                if (!settled && (Math.Abs(state.Velocity.X) <= SettleSpeed || settleFrames >= MaxSettleFrames)) settled = true;
                if (!settled) settleFrames++;
                // Air drag is half ground drag. This estimate only chooses
                // the release edge. Forecast and replay the actual coast all
                // the way to contact, including collision and fall checks.
                if (coastToBank && frames < hold && state.Velocity.X * direction > 0f &&
                    (feet.X + (state.Position.X - start.Position.X) +
                        RestDrift(state.Velocity.X, parameters.RunSlow * .5f) - goal.X) * direction >= 0f)
                    hold = frames;
                // Neutral air drag alone can carry the worker past the
                // shelf. Stop braking before the opposite key reverses it.
                if (frames >= hold && seekHand && direction != 0)
                {
                    if (state.Velocity.X * direction > parameters.RunSlow + parameters.RunAcc)
                        brakeEnd = frames + 1;
                    else if (frames == hold) brakeEnd = hold;
                }
                var input = frames >= hold ? AfterHold(direction, frames, brakeEnd) :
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
                // The receiver is uphill. Passing its lower fringe after
                // falling below takeoff cannot justify leaving this shelf.
                if (seekHand && !grounded && hold == MaxHorizon && frames >= release + jumpHold &&
                    (start.Position.Y - state.Position.Y) * parameters.GravDir > ProgressEpsilon &&
                    state.Position.X < reach.Right && state.Position.X + body.width > reach.Left &&
                    state.Position.Y < reach.Bottom && state.Position.Y + body.height > reach.Top)
                    hold = frames;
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
            // On a descending slope every pixel toward a high target
            // can cost more in height than it gains horizontally. If the
            // full walk runs off the lip, also price a stop on this same
            // ramp. Reuse the supported stride and the single coast trial:
            // no guessed footing, extra movement or credit on the route.
            bool brakeSlope = false;
            if (!airborne && kind == Kind.Walk && path == null && restFrame < 0 && leftSupport && strideFrames > 0 &&
                !arrived && direction * (goal.X - feet.X) > body.width)
            {
                var run = stride[strideFrames].Position - start.Position;
                float down = run.Y * body.gravDir;
                if (run.X * direction >= StuckMovement && down <= 16f && Math.Abs(down - run.X * direction) <= .1f)
                {
                    brakeSlope = true;
                    restFrame = strideFrames;
                }
            }
            if ((coastOnly || brakeSlope) && restFrame > 0)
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
            if (kind == Kind.JumpApproach)
            {
                var receiver = approachEdge >= 0 ? path.Points[approachEdge + 1] : goal;
                if (!grounded || !leftSupport || Math.Abs(endFeet.Y - receiver.Y) > desired.Vertical ||
                    Math.Abs(endFeet.X - receiver.X) > body.width) return;
            }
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
            float landingCost = coastOnly || brakeArrival ? float.MaxValue : Score(path, goal, endFeet);
            // A neutral Down through a stack is not a detour by
            // itself. Don't trade the current foothold for a strictly
            // worse one and then jump straight back. Keep routed
            // descents, real approaches and lower receivers. A complete
            // route can need the lower deck to clear the overhead lip
            // at the launch of a sideways jump. The actual landing and
            // return checks still apply; a partial frontier cannot vouch
            // for the rest of that ascent.
            if (!airborne && kind == Kind.Drop && grounded && !arrived && Math.Abs(endFeet.X - feet.X) < ProgressEpsilon &&
                (goal.Y - feet.Y) * body.gravDir <= desired.Vertical &&
                landingCost >= startCost && (path == null || !path.ApproachingDrop(feet, out _) &&
                    (path.Partial || !path.TryJumpEntry(feet, body.gravDir, body.width, out _)))) return;
            bool handoff = seekHand && hold < frames && grounded && loss == 0;
            if (seekHand && direction != 0)
            {
                // An early stroke may still need another layer or swing.
                // Don't trade the approach for a worse landing that puts
                // this entire face above the worker's next jump. This is
                // a height bound, not a promise of a second native stroke.
                if (!handoff) return;
                float gap = parameters.GravDir > 0 ? state.Position.Y - reach.Bottom :
                    reach.Top - state.Position.Y - body.height;
                if (landingCost >= startCost && gap >= CompanionRouteGrid.JumpRise(mobility)) return;
            }
            // Keep the ordinary landing score for both a running
            // release and a neutral jump. Neither earns a hand bonus
            // if its remaining arc would hit the new solid.
            if (handoff && !solid.IsEmpty && CrossesPlacement(body, solid, trialTrail, hold, frames))
                handoff = false;
            if (!airborne && jumpHold > 0 && grounded && !arrived && !blockedUnroutedLift)
            {
                // A ground jump must buy a landing, a different level or a
                // real advance along the requested leg. A stationary penalty
                // must never make a bump (or a jump away and walk back) win.
                // Route distance preserves detours. Airborne steering and
                // explicit in-flight receivers have their own handoff.
                var delta = state.Position - start.Position;
                bool alternateLaunch = !parameters.Web && path != null && (feet.Y - goal.Y) * body.gravDir > desired.Vertical &&
                    (Math.Abs(delta.X) >= body.width && path.BacksUpForRise(feet, delta.X, body.gravDir, body.width) ||
                        walkMeetsZone && Math.Abs(delta.X) >= CompanionTravelGeometry.RouteProgressEpsilon);
                // A descent can advance toward the far side of a gap
                // despite the height penalty. Retain that candidate for
                // comparison. With no route, falling away or straight
                // down still cannot buy an uphill takeoff on its own.
                if (path == null && delta.Y * body.gravDir > ProgressEpsilon &&
                    (feet.Y - goal.Y) * body.gravDir > desired.Vertical && landingCost >= startCost &&
                    Math.Abs(goal.X - feet.X) - Math.Abs(goal.X - endFeet.X) < ProgressEpsilon) return;
                if (Math.Abs(delta.Y) < ProgressEpsilon && !alternateLaunch && !handoff &&
                    (landingCost >= startCost - ProgressEpsilon || Math.Abs(delta.X) < CompanionTravelGeometry.RouteProgressEpsilon))
                    return;
            }
            float cost = coastOnly || brakeArrival ? float.MaxValue : Adjust(landingCost, state, start, grounded, arrived, startCost)
                + InjuryPenalty(loss, airborne, startCost);
            if (handoff)
            {
                // Price the opportunity, not a fictitious arrival. Retain
                // the entire safe landing for a refused or delayed hand.
                cost = Math.Min(cost, Score(path, goal, feet + (trialTrail[hold] - start.Position)));
            }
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
                // The best supported pose can be the last toe before a
                // fall. If both trials end their held input there, cutting
                // off the walk before descent cannot erase its rejected
                // release into lava or a restricted area. Keep independent
                // full crossings and braking at other positions eligible.
                if (coastRejected && leftSupport && restFrame == frames && frames <= strideFrames) return;
                int coastLoss = !coastLeft ? 0 : !coastGrounded ? body.statLife :
                    CompanionFallSafety.LandingLoss(body, coast.Position, coast.FallStart);
                if (!coastRejected && (!(brakeArrival || brakeSlope) || !coastLeft && Math.Abs(coast.Velocity.X) <= parameters.RunSlow) &&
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
                if (!arrived && (goal.Y - feet.Y) * body.gravDir >= -desired.Vertical && landingCost >= startCost) return;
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
            bool needShelf = grounded && leftSupport && jumpHold > 0 &&
                (feet.Y + state.Position.Y - start.Position.Y - goal.Y) * body.gravDir > desired.Vertical &&
                !CompanionFallSafety.CanContinueFlight(body, mobility);
            if (grounded && UnsafeRunout(body, parameters, state, needShelf)) return;
            if (grounded && !arrived && awaitingRoute &&
                DisconnectedLanding(body, feet, goal, state.Position, desired.Vertical)) return;
            if (grounded && !arrived && EntersClosedPocket(body, goal, state, parameters, frames)) return;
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
                BrakeEnd = brakeEnd,
                // The resting point proves a safe fallback at the lip. On
                // the release frame, the acquired speed may now make an
                // upward running jump viable that failed from a standstill.
                RunUp = coastOnly && hold > 0 && hold < frames &&
                    (feet.Y - goal.Y) * body.gravDir > desired.Vertical,
                Length = frames,
                Goal = goal,
                Predicted = trail,
                Landed = grounded,
                SlowContact = parameters.StickyBounds.W > 0,
            };
        }

        // Contact may be only the trailing foot on a lip. In particular a
        // release frame cannot also jump. Keep the ordinary landing score,
        // but check that releasing there won't skid into nearby liquid.
        // Use the air-drag distance to include a second step off the edge.
        private bool UnsafeRunout(Player body, in CompanionMotionBody shape, CompanionMotionState pose, bool needShelf)
        {
            if (shape.RunSlow <= 0f || Math.Abs(pose.Velocity.X) <= shape.RunSlow) return false;
            float tail = RestDrift(pose.Velocity.X, shape.RunSlow * .5f);
            int length = Math.Min(8 * 16, (int)Math.Ceiling(Math.Abs(tail)));
            var corner = pose.Position + new Vector2(tail < 0f ? -length : 0, shape.GravDir < 0 ? -32 : 0);
            int width = length + body.width, height = body.height + 32;
            if (!CompanionMobilityGeometry.KnownBox(corner, corner + new Vector2(width, height))) return false;
            bool liquid = !body.lavaImmune && CompanionMobilityGeometry.TouchesLava(corner, width, height) ||
                CompanionMobilityGeometry.TouchesShimmer(corner, width, height);
            // A toe can touch the approach ramp a few frames before the
            // opposing slope reaches the head. Screen the same braking strip
            // first. Only a native coast into the actual throat rejects it.
            int side = Math.Sign(tail);
            bool ramp = false;
            if (body.gravDir > 0 && side != 0)
            {
                float edge = pose.Position.X + (side < 0 ? .01f : body.width - .01f);
                int first = (int)Math.Floor(edge / 16f);
                int last = (int)Math.Floor((edge + side * length) / 16f);
                int row = (int)Math.Floor(pose.Position.Y / 16f);
                // A landing on the approach ramp can raise the head
                // through another row during the coast. Look up only
                // across the same bounded strip, never infer a pinch
                // until the native forecast actually touches both faces.
                int foot = (int)Math.Floor((pose.Position.Y + body.height - .01f) / 16f);
                int top = Barrier(first, foot, false) && Main.tile[first,foot].slope() == (side < 0 ? 1 : 2)
                    ? (int)Math.Floor((pose.Position.Y - length) / 16f) : row;
                for (int x = first; !ramp && (x - last) * side <= 0; x += side)
                    for (int y = row; !ramp && y >= top && landingReads < LandingReadLimit; --y)
                        ramp = Barrier(x, y, false) && Main.tile[x,y].slope() == (side < 0 ? 3 : 4);
            }
            if (!liquid && !needShelf && !ramp) return false;
            bool ground = true;
            do
            {
                if (landingSteps >= MaxHorizon) return true;
                landingSteps++;
#if DEBUG
                stepsThisTick++;
#endif
                if (!CompanionMotionForecast.Step(shape, Released, ref pose, out _, out ground) ||
                    CompanionFallSafety.DangerousLiquid(body, pose.Position)) return true;
                // A jump relying on this shelf for a subsequent rise must
                // survive the first release. A deliberate drop or an actual
                // wing handoff does not require that extra supported frame.
                if (needShelf && !ground) return true;
                if (ramp && Pinched(body, pose.Position, side)) return true;
                if (!liquid && !ramp) return false;
                needShelf = false;
            }
            while (!ground || Math.Abs(pose.Velocity.X) > shape.RunSlow);
            return false;
        }

        private bool Pinched(Player body, Vector2 position, int direction)
        {
            int face = (int)Math.Floor((position.X + (direction < 0 ? .01f : body.width - .01f)) / 16f);
            int head = (int)Math.Floor(position.Y / 16f);
            int foot = (int)Math.Floor((position.Y + body.height - .01f) / 16f);
            return Barrier(face, foot, false) && Main.tile[face,foot].slope() == (direction < 0 ? 1 : 2) &&
                Barrier(face, head, false) && Main.tile[face,head].slope() == (direction < 0 ? 3 : 4);
        }

        // A request from this support is still in flight. A lower floor
        // can score closer to the goal yet leave us on the wrong side of a
        // full wall. Compare the actual landing, not the requested key.
        // Crossing above that wall or descending on its far side remains
        // available. Missing data and budget exhaustion prove no barrier.
        private bool DisconnectedLanding(Player body, Vector2 feet, Vector2 goal, Vector2 position, float tolerance)
        {
            var end = feet + (position - body.position);
            int gravity = body.gravDir < 0 ? -1 : 1;
            if ((end.Y - feet.Y) * gravity <= 16f) return false;
            unknownLanding = false;
            int floor = (int)Math.Floor((end.Y + gravity) / 16f);
            int x = (int)Math.Floor(end.X / 16f);
            int top = (int)Math.Floor((feet.Y + gravity) / 16f);
            int height = (floor - top) * gravity - 1;
            if (height * 16 < body.height) return false;
            int target = (int)Math.Floor(goal.X / 16f);
            if ((goal.Y - end.Y) * gravity > tolerance)
            {
                // An intermediate landing can lead to the next descent
                // on either side. A solid tile under one foot is not enough:
                // both walls must meet one continuous solid floor.
                return Barrier(x, floor, true) &&
                    SealedSide(x, -1, floor, gravity, height, target, true) &&
                    SealedSide(x, 1, floor, gravity, height, target, true);
            }
            int side = Math.Sign(target - x);
            return side != 0 && Math.Abs(goal.Y - end.Y) <= tolerance &&
                SealedSide(x, side, floor, gravity, height, target, false);
        }

        private bool SealedSide(int x, int side, int floor, int gravity, int height, int target, bool basin)
        {
            for (x += side; landingReads < LandingReadLimit; x += side)
            {
                if (basin ? !Barrier(x, floor, true) : x == target) return false;
                int span = 0;
                while (span < height && Barrier(x, floor - gravity * (span + 1), true)) span++;
                if (unknownLanding) return false;
                if (span == height) return true;
            }
            return false;
        }

        // The first supported contact is not necessarily a place to turn.
        // A native slope can feed the body through a gap narrower than a
        // standing pose even when the same body cannot climb back out.
        // A short walk can end entirely beyond the entrance. Read its
        // existing sweep, then the landing and projected braking drift.
        // The same width bound limits both the search for a closing wall
        // and how far behind the landing its entrance can be.
        private bool EntersClosedPocket(Player body, Vector2 goal, in CompanionMotionState pose,
            in CompanionMotionBody parameters, int frames)
        {
            if (landingReads >= LandingReadLimit) return false;
            unknownLanding = false;
            float half = body.width * .5f;
            float centre = pose.Position.X + half;
            // An opposing pair can pinch the leading edge before the body
            // reaches the chamber. A retreat can enter this throat too.
            // Do not infer safe footing from its subpixel zero velocity.
            int inward = Math.Sign(centre - body.Center.X);
            if (inward != 0 && body.gravDir > 0 && pose.Velocity.X * inward >= 0 &&
                (pose.Position.Y + body.height) % 16f > .01f && Pinched(body, pose.Position, inward)) return true;
            int side = Math.Sign(goal.X - centre);
            if (side == 0 || (centre - body.Center.X) * side <= 0 || pose.Velocity.X * side < 0) return false;
            const int columns = 6;
            int near = (int)Math.Floor(centre / 16);
            float drift = Math.Max(0, side * RestDrift(pose.Velocity.X, parameters.RunSlow));
            int far = (int)Math.Floor((centre + side * (half + drift)) / 16);
            int first = (int)Math.Floor((body.Center.X - side * half) / 16);
            int back = frames == 0 ? 0 : Math.Min(columns, (near - first) * side);
            int frame = 0;
            for (int i = -back; i <= Math.Min(3, Math.Abs(far - near)) && landingReads < LandingReadLimit; i++)
            {
                int x = near + side * i;
                while (frame < frames && (trialTrail[frame].X + half - (x * 16 + 8)) * side < 0) frame++;
                float yAtFace = frame == frames ? pose.Position.Y : trialTrail[frame].Y;
                int row = (int)Math.Floor((yAtFace + body.height * .5f) / 16);
                if ((goal.X - (x * 16 + 8)) * side <= body.width) break;
                // The widest ordinary gap we can rule out is the
                // current body's height minus one pixel. An obstructed or
                // unloaded column never counts as an enclosed throat.
                int span = (body.height - 1) / 16;
                int top = row - 1, bottom = row + 1;
                while (row - top <= span && !Barrier(x, top, false)) top--;
                if (row - top > span) continue;
                while (bottom - top <= span + 1 && !Barrier(x, bottom, false)) bottom++;
                if (bottom - top > span + 1 || !KnownSpace(x, row)) continue;

                int edge = x + side;
                if (!Barrier(edge, top, true)) top--;
                if (!Barrier(edge, bottom, true)) bottom++;
                for (int c = 0; c < columns; c++, edge += side)
                {
                    if ((goal.X - (edge * 16 + 8)) * side <= 0 ||
                        !Barrier(edge, top, true) || !Barrier(edge, bottom, true)) break;
                    int y = top + 1;
                    while (y < bottom && Barrier(edge, y, true)) y++;
                    if (y == bottom)
                    {
                        // A wall beside a narrow ledge is not a chamber.
                        // At least one full stance must fit inside it.
                        if (16 * c >= body.width && (bottom - top - 1) * 16 >= body.height)
                            return !unknownLanding && TrapsAdvance(parameters, pose, side, x);
                        break;
                    }
                    if (!KnownSpace(edge, row)) break;
                }
            }
            return false;
        }

        // A narrow mouth need not be one-way. Verify that a real inward
        // stride can carry the full hitbox through it, then try to return
        // from the inside. No negative conclusion on a missing section,
        // an unsupported forecast or an exhausted per-choice horizon.
        private bool TrapsAdvance(in CompanionMotionBody body, CompanionMotionState pose, int side, int column)
        {
            float edge = (column + (side > 0 ? 1 : 0)) * 16;
            float start = edge - side * 16;
            // When this candidate already brought its trailing edge fully
            // inside, start the return at that real forecast pose. Pushing
            // it farther into an end wall would test a different landing.
            float rear = pose.Position.X + (side > 0 ? 0 : body.Width);
            bool returning = (rear - edge) * side >= 0;
            while (landingSteps < MaxHorizon)
            {
                float x = pose.Position.X;
                float y = pose.Position.Y;
                bool atRest = Math.Abs(pose.Velocity.X) < .001f;
                int steer = returning ? -side : side;
                var input = new CompanionMotionInput(steer < 0, steer > 0, false, false, false);
                landingSteps++;
#if DEBUG
                stepsThisTick++;
#endif
                if (!CompanionMotionForecast.TryStep(body, input, ref pose, out _, out bool grounded, out _)) return false;
                float near = pose.Position.X + (side > 0 ? 0 : body.Width);
                if (returning && (near - start) * side <= -body.Width) return false;
                if (grounded && Math.Abs(pose.Position.X - x) < .001f &&
                    Math.Abs(pose.Position.Y - y) < .001f && Math.Abs(pose.Velocity.X) < .001f)
                {
                    // Hitting the far wall while braking says nothing about
                    // the reverse input. Try it from rest before refusing.
                    if (returning && !atRest) continue;
                    return returning;
                }
                if (!returning && (near - edge) * side >= 0) returning = true;
            }
            return false;
        }

        private bool KnownSpace(int x, int y)
        {
            if (landingReads >= LandingReadLimit) return false;
            landingReads++;
            var cell = CompanionRouteGrid.Classify(x, y);
            if (cell == CompanionRouteGrid.Unknown) unknownLanding = true;
            return cell == CompanionRouteGrid.Air;
        }

        private bool Barrier(int x, int y, bool full)
        {
            if (landingReads >= LandingReadLimit) return false;
            landingReads++;
            var cell = CompanionRouteGrid.Classify(x, y);
            if (cell == CompanionRouteGrid.Unknown) unknownLanding = true;
            if (cell != CompanionRouteGrid.Solid) return false;
            var tile = Main.tile[x, y];
            return tile.type != Terraria.ID.TileID.ClosedDoor && tile.type != Terraria.ID.TileID.TallGateClosed &&
                tile.type != Terraria.ID.TileID.TrapdoorClosed && (!full || !tile.halfBrick() && tile.slope() == 0);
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
