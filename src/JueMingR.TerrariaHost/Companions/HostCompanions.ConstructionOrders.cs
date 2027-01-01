using System;
using System.Collections.Generic;
using JueMingR.Platform.Companions;
using JueMingR.TerrariaHost.Blueprint;
using Terraria;
using Site = JueMingR.TerrariaHost.Blueprint.HostBlueprint.CompanionSite;

namespace JueMingR.TerrariaHost.Companions
{
    internal sealed partial class HostCompanions
    {
        internal const string ConstructionBusy = "正在施工，请先在行动页停止施工。";
        private static ConstructionOrder OrderOf(Actor actor) => (actor?.TaskWork?.Current?.State as BlueprintWork)?.Order;
        private static bool Constructing(Actor actor) => OrderOf(actor) != null;
        internal bool Constructing(Guid id) => actors.TryGetValue(id, out var actor) && Constructing(actor);

        // One nearby-site preference per profile in this owner's world. A
        // respawn or rejoin may reuse it, never the old activation or hand.
        // A retired region or projection view must not stay alive for this.
        private readonly Dictionary<Guid,(long Epoch, Guid Job, WeakReference<object> Target, int X, int Y, string Result)> lastConstruction =
            new Dictionary<Guid,(long,Guid,WeakReference<object>,int,int,string)>();

        internal string ConstructionResult(CompanionProfile profile) =>
            profile!=null && lastConstruction.TryGetValue(profile.Id,out var last) && last.Epoch==profile.DataEpoch
                ? last.Result : null;

        private Guid PreviousConstruction(CompanionTaskIdentity identity, Site site)
        {
            if (lastConstruction.TryGetValue(identity.ProfileId,out var last) && last.Epoch == identity.DataEpoch &&
                last.X == site.X && last.Y == site.Y && last.Target.TryGetTarget(out var target) &&
                ReferenceEquals(target,(object)site.Red ?? site.View)) return last.Job;
            return Guid.Empty;
        }

        // This is a snapshot for one release, never a reservation. The
        // displayed progress may change without invalidating the button.
        internal readonly struct ConstructionChoice
        {
            internal readonly Site Site;
            internal readonly CompanionTaskIdentity Identity;
            internal readonly Guid Job, Previous;
            internal readonly int Index, Count, Others;
            internal readonly string Block;
            internal ConstructionChoice(Site site, CompanionTaskIdentity identity, Guid job, int index, int count, int others, string block,
                Guid previous = default)
            {
                Site = site; Identity = identity; Job = job; Index = index; Count = count; Others = others; Block = block;
                Previous = previous;
            }
            internal bool Same(ConstructionChoice other) => Site.Same(other.Site) && SameTaskIdentity(Identity,other.Identity) &&
                Job == other.Job && Previous == other.Previous && Index == other.Index && Count == other.Count &&
                Others == other.Others && Block == other.Block;
        }

        internal ConstructionChoice ReadConstruction(CompanionProfile profile, HostBlueprint.NearbySites nearby, Site selected, bool cycle)
        {
            var identity = profile == null ? default : new CompanionTaskIdentity(profile.OwnerId,profile.Id,session,
                ActivationGeneration(profile.Id),profile.DataEpoch);
            if (profile != null && actors.TryGetValue(profile.Id,out var actor) && OrderOf(actor) is ConstructionOrder order)
                return new ConstructionChoice(order.Site,actor.TaskWork.Identity,actor.TaskWork.Id,0,1,0,null);
            nearby.Refresh(TaskBlueprint());
            var sites = nearby.Sites;
            if (sites.Count == 0) return default;
            int index = 0;
            for (int i = 0; i < sites.Count; i++)
            {
                if (sites[i].Same(selected)) { index = cycle ? (i+1)%sites.Count : i; break; }
                if (PreviousConstruction(identity,sites[i]) != Guid.Empty) index = i;
            }
            Site site = sites[index];
            int others = CrewCount(site);
            return new ConstructionChoice(site,identity,Guid.Empty,index,sites.Count,others,ConstructionBlock(site,identity,others,out _),
                PreviousConstruction(identity,site));
        }

        private int CrewCount(Site site)
        {
            int count = 0;
            foreach (var actor in actors.Values) if (OrderOf(actor) is ConstructionOrder order && order.Site.Same(site)) count++;
            return count;
        }

        private string ConstructionBlock(Site site, CompanionTaskIdentity identity, int others, out Actor actor)
        {
            actor = null;
            if (site.Blue != null && others != 0) return "已有AI队友正在搭建";
            if (identity.ProfileId == Guid.Empty || !TaskActor(identity,out actor) || actor.Body.ghost)
                return "请先让队友加入并保持存活。";
            if (owner == null || !owner.active || owner.dead || owner.ghost || !ReferenceEquals(owner,Main.LocalPlayer))
                return "请在玩家存活时发令。";
            if (Main.netMode != 0 && (Main.netMode != 1 || actor.Connection?.Finished != false)) return "队友连接不可用。";
            if (!CompanionZones.Current.Ready || CompanionZones.Current.ForbidBuild) return "请先关闭当前世界的禁止AI拆建。";
            if (FishingActive(actor) || actor.ContinuousSiteFishing != null || actor.FishingLine.Ending) return "请先停止钓鱼并等收竿结束。";
            if (actor.TaskWork != null || actor.TaskWorldHand != null || HasWaitingWormhole(actor) ||
                ManualHandBusy(actor) || actor.Supplies.HeldOnce != null) return "请等队友结束当前操作。";
            if (site.Blue != null && !site.Source.TaskProjectionVersionCompatible(site.Blue)) return "无法核对这份蓝图的原版形态。";
            return null;
        }

        internal string ChangeConstruction(ConstructionChoice choice)
        {
            Site site = choice.Site;
            if (choice.Job != Guid.Empty)
            {
                if (TaskActor(choice.Identity,out var worker) && worker.TaskWork?.Id == choice.Job &&
                    OrderOf(worker) is ConstructionOrder order && order.Site.Same(site))
                {
                    EndTask(worker,worker.TaskWork,"cancelled","已停止施工。");
                    return null;
                }
                return "该次施工已经结束。";
            }
            if (site.Source == null || !ReferenceEquals(site.Source,TaskBlueprint()) || !site.Current || site.Completed ||
                owner == null || !site.Near(owner.Hitbox) || choice.Previous != PreviousConstruction(choice.Identity,site))
                return "附近的施工场景已变化。";
            string blocked = ConstructionBlock(site,choice.Identity,CrewCount(site),out var actor);
            if (blocked != null) return blocked;
            var work = new BlueprintWork
            {
                Owner = site.Source, Projection = site.Blue, View = site.View, X = site.X, Y = site.Y,
                PageY = site.Blue == null ? 0 : (site.View.Height-1)/64*64,
                Order = new ConstructionOrder { Site = site, Recalling = !site.Near(actor.Body.Hitbox,96) }
            };
            // Local jobs share the actor, travel and hand. They are absent
            // from the chat ledger, capability schema and serialized orders.
            var job = new TaskJob
            {
                Identity = choice.Identity, Independent = true, ForbidWormhole = true, NextTick = Main.GameUpdateCount,
                State = "running", Steps = new List<CompanionTaskStep>(), Title = site.Caption
            };
            job.Current = new TaskExecution(null)
            {
                Job = job, Actor = actor, Operation = "local_construction", State = work, Arguments = NoTaskArguments
            };
            ClearTaskControl(actor);
            actor.TaskCeaseFire = null;
            actor.TaskWork = job;
            // Even an explicit continuation is a fresh order. Re-read the
            // current world and supplies instead of replaying pending strokes.
            lastConstruction[choice.Identity.ProfileId] = (choice.Identity.DataEpoch,job.Id,
                new WeakReference<object>((object)site.Red ?? site.View),site.X,site.Y,ConstructionResult(actor.Profile));
            actor.TaskControlId = job.Id;
            actor.AutoTeleport?.ResetObservation();
            actor.Behavior.Navigator.IntentChanged(actor.Mobility);
            if (work.Order.Recalling)
            {
                // Acquire the blue place before submitting a recall. A timeout
                // can be followed by a late ACK on the same connection.
                bool sent = TryRecall(actor.Profile.Id,automatic:false,requiresPotion:false,chatResult:(state,detail,_) =>
                {
                    if (actor.TaskWork != job || state == "running") return;
                    if (state == "succeeded") work.Order.Recalling = false;
                    else EndTask(actor,job,"failed",detail);
                });
                if (!sent && actor.TaskWork == job) EndTask(actor,job,"failed","召回失败，未开始施工。");
            }
            return null;
        }

        private void FinishConstruction(TaskExecution step, string state, string detail)
        {
            var job = step.Job;
            var actor = step.Actor;
            if (actor.TaskWork != job || job.Current != step) return;
            // Snapshot the outcome before releasing the hand and travel.
            // A later follow teleport or a retired projection must not erase
            // this local message. No job, replay or world objects are retained.
            if (lastConstruction.TryGetValue(job.Identity.ProfileId,out var last) && last.Job==job.Id &&
                step.State is BlueprintWork work)
            {
                var order=work.Order;
                detail += ScaffoldResult(order.Scaffold,ref state,actor.Body);
                var site=order.Site;
                string stage=state=="succeeded" ? "" : order.Recalling ? " · 召回" :
                    order.Exit?.Returning==true ? " · 撤离" :
                    actor.TaskTravel!=null && work.Work?.Hand==null ? " · 赶路" : " · 施工";
                string progress="";
                if (site.Current && state!="succeeded" && !work.HasUnconfirmedWork &&
                    (site.Red!=null || state!="partial"))
                {
                    var known=site.Progress();
                    if (known.Done>=0 && known.Total>0)
                        progress=(site.Red!=null ? " · 已清空 " : " · 已搭建 ")+known.Done+" / "+known.Total;
                }
                last.Result=(site.Red!=null ? "上次拆除" : "上次搭建")+stage+progress+"　"+detail;
                if (state=="succeeded") last.Job=Guid.Empty;
                lastConstruction[job.Identity.ProfileId]=last;
            }
            job.State = state;
            job.Current = null;
            actor.TaskWork = null;
            CancelBlueprintWork(step);
            ClearTaskControl(actor);
            if (!TaskActor(job.Identity,out var current) || current != actor) return;
            RestoreFishingFollow(actor);
            actor.Behavior.Navigator.IntentChanged(actor.Mobility);
            Main.NewText(actor.Body.name + " · " + detail);
        }
    }
}
