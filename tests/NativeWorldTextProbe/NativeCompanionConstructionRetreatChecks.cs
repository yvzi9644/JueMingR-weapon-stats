using Microsoft.Xna.Framework;
using System;
using Terraria;
using static NativeWorldTextProbe.NativeInformationChecks;

namespace NativeWorldTextProbe
{
    internal static partial class NativeBlueprintBuildChecks
    {
        // Test only the admission decision. Keep the live job's cursor,
        // survey and travel untouched for the native adjacent stroke.
        private static void ConstructionRetreat(object crew,object actor,Player body,object state,object active,int dir)
        {
            var current=Get(state,"Order");
            var order=Activator.CreateInstance(current.GetType(),true);
            Set(order,"Site",Get(current,"Site"));
            var work=Activator.CreateInstance(active.GetType(),true);
            foreach (string field in new[]{"Point","Operation","Selected","Removal"})
                Set(work,field,Get(active,field));
            var area=Call(crew,"ConstructionApproach",actor,state,work);
            Set(work,"Arrival",area);
            var tile=(Point)Get(work,"Point");
            var moves=(int)Get(state,"Moves");
            var feet=body.Bottom;
            var velocity=body.velocity;
            bool Repeat() => (bool)Call(order,"ReturnedFromFace",actor,work,moves);
            try
            {
                body.velocity=new Vector2(-dir*3,0);
                Call(order,"RejectAscent",actor,work);
                Require(!Repeat(),"an empty survey cannot establish a failed retreat");
                Set(area,"ReturnedStands",1);
                Call(order,"RejectAscent",actor,work);
                Set(work,"Point",new Point(tile.X+dir,tile.Y));
                Require(Repeat(),"a farther hand on the same course recognises the same retreat");
                body.velocity.X=-body.velocity.X;
                Require(!Repeat(),"motion toward the receiver remains a new approach");
                body.velocity.X=-body.velocity.X;
                body.Bottom+=new Vector2(dir*16,0);
                Require(!Repeat(),"another landing keeps its own survey");
                body.Bottom=feet;
                Set(work,"Point",new Point(tile.X,tile.Y+1));
                Require(!Repeat(),"a lower course can open a path");
                Set(work,"Point",new Point(tile.X-dir,tile.Y));
                Require(!Repeat(),"a nearer receiver can become actionable");
                Set(work,"Point",tile);
                Require(Repeat() && !(bool)Call(order,"ReturnedFromFace",actor,work,moves+1),
                    "actual work reopens even the same course");
                Set(work,"RemovalProgress",1);
                Require(!Repeat(),"an existing stroke keeps the hand");
                Console.WriteLine("RETREAT side={0} tile={1} checks=8",dir,tile);
            }
            finally
            {
                body.Bottom=feet;
                body.velocity=velocity;
            }
        }
    }
}
