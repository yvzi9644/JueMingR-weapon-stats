using System;
using HarmonyLib;
using Terraria;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeBlueprintBuildChecks
    {
        // Exercise the actual pause command with a live local order.
        // A pause does not create a fresh return/ledge time allowance.
        private static int PauseConstructionTravel(object crew,object actor,object order,object clock,Action tick)
        {
            var nav=Get(Get(actor,"Behavior"),"Navigator");
            var job=Get(actor,"TaskWork");
            var trip=Get(actor,"TaskTravel");
            var state=Get(Get(job,"Current"),"State");
            object Journey() => Get(order,"Journey");
            void Pause(bool value)
            {
                Call(crew,"PauseTask",Get(job,"Identity"),Get(job,"Id"),value);
                Require((bool)Get(job,"Paused")==value && ReferenceEquals(Get(actor,"TaskWork"),job) &&
                    ReferenceEquals(trip,value ? Get(job,"PausedTravel") : Get(actor,"TaskTravel")),
                    "the same live construction order owns the suspended and resumed trip");
            }

            long PreviousAdvance() => (long)Get(nav,"progressSequence")-(long)Get(nav,"workStart");
            long previous=PreviousAdvance();
            uint start=(uint)Get(clock,"Started"), last=(uint)Get(Journey(),"advanced");
            Require(previous>0 && ReferenceEquals(Get(Journey(),"current"),trip) &&
                GetOptional(state,"Work")==null,"pause an advancing trip outside a tool use");

            Call(crew,"PauseTask",Get(job,"Identity"),Guid.NewGuid(),true);
            Require(!(bool)Get(job,"Paused") && ReferenceEquals(trip,Get(actor,"TaskTravel")),
                "a stale command cannot suspend this order");
            Pause(true);
            uint pausedAt=Main.GameUpdateCount;
            for (int k=0;k<3;k++) tick();
            uint delay=Main.GameUpdateCount-pausedAt;
            Require(ReferenceEquals(Get(nav,"workTravel"),Get(actor,"TaskTravel")) &&
                !ReferenceEquals(trip,Get(nav,"workTravel")) && GetOptional(actor,"TaskWorldHand")==null,
                "the pause position reached navigation without starting a hand");
            Pause(false);
            Require((uint)Get(clock,"Started")==unchecked(start+delay) &&
                (uint)Get(Journey(),"advanced")==unchecked(last+delay),
                "the pause excludes only suspended time from both clocks");

            // First genuine post-resume progress must count even before
            // the relative counter has climbed back to its previous value.
            for (int k=0;k<60;k++)
            {
                tick();
                Require(ReferenceEquals(Get(actor,"TaskTravel"),trip),"resume the original request");
                if (PreviousAdvance()==0)
                {
                    Require((uint)Get(Journey(),"advanced")==unchecked(last+delay),
                        "receiving the trip without progress does not renew a trip");
                    continue;
                }
                Require(PreviousAdvance()<=previous,"observe the first lower or equal relative serial");
                var observe=AccessTools.Method(Journey().GetType(),"Observe");
                // Return travel has no hand target. Match TravelFailed's default support argument.
                object[] args={actor,(uint)Get(clock,"Started"),600u,null,false};
                object copy=Journey();
                observe.Invoke(copy,args);
                Require((uint)Get(copy,"advanced")==Main.GameUpdateCount,
                    "the first actual advance after a pause renews this same journey");
                // No world update between commands. Navigation did not
                // receive another position. It must not pay twice, even
                // after several such commands near the timeout.
                uint due=unchecked(Main.GameUpdateCount-600u);
                Set(copy,"advanced",due);
                for (int i=0;i<2;i++)
                {
                    Pause(true);
                    Pause(false);
                    observe.Invoke(copy,args);
                    Require((uint)Get(copy,"advanced")==due,"a repeated receipt cannot buy more time");
                }
                tick();
                Require((uint)Get(Journey(),"advanced")>=Main.GameUpdateCount-1,
                    "the live planner accepts the first resumed advance");
                Console.WriteLine($"COMPANION paused {clock.GetType().Name} previous={previous} delay={delay} first={k}");
                return (int)(Main.GameUpdateCount-pausedAt);
            }
            throw new InvalidOperationException("construction must continue moving after a real pause");
        }
    }
}
