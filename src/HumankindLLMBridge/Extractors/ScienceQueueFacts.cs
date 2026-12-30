using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Amplitude;
using Amplitude.Mercury.Data.Simulation;
using HarmonyLib;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using AIEmpire = Amplitude.Mercury.Interop.AI.Entities.MajorEmpire;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;

namespace HumankindLLMBridge
{
    internal static partial class CompleteHumanStateExtractor
    {
        // A published F can describe live F+1. The entity stamp belongs to
        // the simulation clock. An unreadable live clock never licenses F+1.
        private static bool ValidScienceClock(int published,int? live) =>
            published>=0 && (!live.HasValue || live==published || (long)published+1==live);

        private static bool ValidQueueStamp(int updated,int published,int? live) =>
            ValidScienceClock(published,live) && updated>=0 && updated<=(live??published);

        private static class ResearchFields
        {
            private static readonly Type Item=ScienceAccess.Data?.FieldType.GetElementType();
            private static readonly Type Queue=ScienceAccess.Queue?.FieldType;
            internal static readonly FieldInfo Owner=SimDeptScienceFactsType==null?null:
                AccessTools.Field(SimDeptScienceFactsType,"majorEmpire");
            internal static readonly FieldInfo Reference=Queue==null?null:AccessTools.Field(Queue,"MajorEmpire");
            internal static readonly PropertyInfo Entity=Reference?.FieldType.GetProperty("Entity");
            internal static readonly FieldInfo Frame=Queue==null?null:AccessTools.Field(Queue,
                "<Amplitude.Mercury.Simulation.ISimulationEntityWithFrame.Frame>k__BackingField");
            internal static readonly FieldInfo Stock=Queue?.GetField("CurrentResourceStock");
            internal static readonly FieldInfo Rate=SimMajorEmpireFactsType==null?null:
                AccessTools.Field(SimMajorEmpireFactsType,"ResearchNet");
            internal static readonly PropertyInfo RateValue=Rate?.FieldType.GetProperty("Value");
            internal static readonly FieldInfo Cost=Item?.GetField("Cost");
            internal static readonly FieldInfo Invested=Item?.GetField("InvestedResource");
            internal static readonly FieldInfo Era=Item?.GetField("EraIndex");
            internal static readonly MethodInfo Duration=Item==null || SimDeptScienceFactsType==null?null:
                AccessTools.Method(SimDeptScienceFactsType,"GetNumberOfRemainingResearchTurn",new[]{Item});
        }

        // Interop.TechnologyInfo.Synchronize calls this department for its ETA.
        // It consumes CurrentResourceStock on every row. These are per-item readings,
        // never cumulative finish dates for items behind the queue head.
        private static void ReadDepartmentQueue(EmpireCompleteHumanView view,int seat,object owner,object science,
            Array techs,Dictionary<string,int> names,TechnologyNodeDto[] unique)
        {
            var game=AISnapshots.Game;
            int? live=SnapshotSyncHook.ReadLiveSandboxFrameInternal();
            var q=ScienceAccess.Queue?.GetValue(science);
            if(q==null || !(ResearchFields.Frame?.GetValue(q) is int frame) ||
                !(ScienceAccess.Indices?.GetValue(q) is List<int> indices) ||
                !(ScienceAccess.Links?.GetValue(q) is IList links) ||
                !ValidQueueStamp(frame,view.Meta.SandboxFrame,live) || ScienceAccess.Parent==null || ScienceAccess.Child==null)return;
            bool Bound()=>view.Meta.EmpireIndex==seat && ReferenceEquals(game,AISnapshots.Game) &&
                game?.Turn==view.Meta.Turn && game.SandboxFrame==view.Meta.SandboxFrame &&
                live==SnapshotSyncHook.ReadLiveSandboxFrameInternal() &&
                ReferenceEquals(owner,SandboxAccess.TryGetSimMajorEmpire(seat)) &&
                ReferenceEquals(owner,ResearchFields.Owner?.GetValue(science)) &&
                ReferenceEquals(owner,ResearchFields.Entity?.GetValue(ResearchFields.Reference?.GetValue(q),null)) &&
                ReferenceEquals(science,FiSimMajorDeptScience.GetValue(owner)) &&
                ReferenceEquals(techs,ScienceAccess.Data.GetValue(ScienceAccess.Technologies.GetValue(science))) &&
                ReferenceEquals(q,ScienceAccess.Queue.GetValue(science)) &&
                ReferenceEquals(indices,ScienceAccess.Indices.GetValue(q)) &&
                ReferenceEquals(links,ScienceAccess.Links.GetValue(q)) && frame.Equals(ResearchFields.Frame.GetValue(q));
            object Rate()=>ResearchFields.RateValue?.GetValue(ResearchFields.Rate?.GetValue(owner),null);
            if(!Bound() || !(ResearchFields.Stock?.GetValue(q) is FixedPoint stock) || !(Rate() is FixedPoint rate))return;
            var order=indices.ToArray();
            var dependencies=links.Cast<object>().ToArray();
            var membership=new Dictionary<string,bool>(StringComparer.Ordinal);
            var sample=new TechnologyCompleteState{QueueSource=ResearchVisibility.Department,QueueViewerEmpireIndex=seat,
                ResearchStockSource=ResearchVisibility.Department+".CurrentResourceStock",
                ResearchStockExact=NativeValue.ExactPrice(stock),CurrentResearchStock=NativeValue.Price(stock),
                ResearchNetExact=NativeValue.Exact(rate),ResearchNet=NativeValue.Number(rate),
                QueueConstraints=new List<ResearchQueueLink>()};
            var bound=new Dictionary<int,string>();
            var items=new List<object>();
            foreach(int i in order)
            {
                if(i<0 || i>=techs.Length || bound.ContainsKey(i))return;
                var item=techs.GetValue(i);
                if(!(ScienceAccess.Definition.GetValue(item) is TechnologyDefinition definition) ||
                    !(ResearchFields.Cost?.GetValue(item) is FixedPoint cost) ||
                    !(ResearchFields.Invested?.GetValue(item) is FixedPoint invested) ||
                    !(ResearchFields.Era?.GetValue(item) is int era))return;
                string name=definition.Name.ToString();
                if(!names.TryGetValue(name,out int index) || index!=i ||
                    !true.Equals(ScienceAccess.Enqueued.GetValue(item)))return;
                var node=unique.FirstOrDefault(n=>n.DefinitionName==name);
                if(node==null || node.State!=ScienceAccess.State.GetValue(item)?.ToString())return;
                // Duration is optional. A failed estimate must not replace an
                // observed department queue with the older AI projection.
                int? remaining=null;
                try
                {
                    if(ResearchFields.Duration?.Invoke(science,new[]{item}) is int timer)remaining=PublicTimer(timer);
                }
                catch(TargetInvocationException) { CaptureDiagnostics.Unavailable(); }
                bound.Add(i,name);
                items.Add(item);
                sample.Queue.Add(new QueuedTechnologyDto{
                    QueueIndex=sample.Queue.Count,DefinitionName=name,LocalizedName=node.LocalizedName,EraIndex=era,
                    Cost=NativeValue.Price(cost),CostExact=NativeValue.ExactPrice(cost),
                    InvestedScience=NativeValue.Price(invested),InvestedScienceExact=NativeValue.ExactPrice(invested),
                    ExactTurnsRemaining=remaining,TurnsRemainingEstimate=ResearchVisibility.DurationMirror(remaining)});
            }
            foreach(var link in dependencies)
            {
                if(!(ScienceAccess.Parent.GetValue(link) is int p) || !(ScienceAccess.Child.GetValue(link) is int c) ||
                    !bound.TryGetValue(p,out var parent) || !bound.TryGetValue(c,out var child) || parent==child)return;
                sample.QueueConstraints.Add(new ResearchQueueLink{Parent=parent,Child=child});
            }
            foreach(var n in unique)
            {
                if(string.IsNullOrEmpty(n.DefinitionName) || !names.TryGetValue(n.DefinitionName,out int i) || i<0)continue;
                var item=techs.GetValue(i);
                if(n.State!=ScienceAccess.State.GetValue(item)?.ToString())continue;
                if(!(ScienceAccess.Enqueued.GetValue(item) is bool queued) || queued!=bound.ContainsKey(i))return;
                membership.Add(n.DefinitionName,queued);
            }
            if(!order.SequenceEqual(indices) || !dependencies.SequenceEqual(links.Cast<object>()) ||
                !items.SequenceEqual(order.Select(i=>techs.GetValue(i))) ||
                !stock.Equals(ResearchFields.Stock.GetValue(q)) || !rate.Equals(Rate()) || !Bound())return;
            if(ResearchVisibility.TryPublish(view,sample,membership))
            {
                ReadTechnologyCompletion(view,science,techs,unique,Bound);
                ReadTechnologyGauges(view,owner,science,techs,names,unique,Bound);
            }
        }

        // AI.CopyTechnologies is a second snapshot, with float stock and no native
        // timer. Keep this whole group separate even if just one L1 item was missing.
        // The AI snapshot may refer to a previous queue. Use the existing own-seat
        // selection only as a veto. Never publish unlisted definitions or join
        // the two arrays by their unrelated catalog indexes.
        private static bool MatchesOwnSelection(EmpireCompleteHumanView view,TechnologyCompleteState sample,int? live)
        {
            int seat=view.Meta.EmpireIndex;
            var owner=SandboxAccess.TryGetSimMajorEmpire(seat);
            var office=owner==null?null:FiSimMajorDeptScience?.GetValue(owner);
            var queue=office==null?null:ScienceAccess.Queue?.GetValue(office);
            if(queue==null)return true;
            if(!(ResearchFields.Frame?.GetValue(queue) is int stamp) || !ValidQueueStamp(stamp,view.Meta.SandboxFrame,live) ||
                !(ScienceAccess.Indices?.GetValue(queue) is List<int> ids) ||
                !(ScienceAccess.Data?.GetValue(ScienceAccess.Technologies?.GetValue(office)) is Array catalog))return false;
            var order=ids.ToArray();
            bool Bound()=>ReferenceEquals(owner,SandboxAccess.TryGetSimMajorEmpire(seat)) &&
                ReferenceEquals(owner,ResearchFields.Owner?.GetValue(office)) &&
                ReferenceEquals(owner,ResearchFields.Entity?.GetValue(ResearchFields.Reference?.GetValue(queue),null)) &&
                ReferenceEquals(office,FiSimMajorDeptScience.GetValue(owner)) &&
                ReferenceEquals(queue,ScienceAccess.Queue.GetValue(office)) &&
                ReferenceEquals(catalog,ScienceAccess.Data.GetValue(ScienceAccess.Technologies.GetValue(office))) &&
                ReferenceEquals(ids,ScienceAccess.Indices.GetValue(queue)) && order.SequenceEqual(ids) &&
                stamp.Equals(ResearchFields.Frame.GetValue(queue));
            if(order.Length!=sample.Queue.Count || !Bound())return false;
            if(ResearchFields.Stock?.GetValue(queue) is FixedPoint stock && NativeValue.Price(stock)!=sample.CurrentResearchStock)return false;
            if(ResearchFields.RateValue?.GetValue(ResearchFields.Rate?.GetValue(owner),null) is FixedPoint rate &&
                NativeValue.Exact(rate)!=sample.ResearchNetExact)return false;
            for(int n=0;n<order.Length;n++)
            {
                int i=order[n];
                if(i<0 || i>=catalog.Length)return false;
                var item=catalog.GetValue(i);
                var row=sample.Queue[n];
                var node=view.Technology.AllTechnologies.SingleOrDefault(t=>t?.DefinitionName==row.DefinitionName);
                if(node==null || node.State!=ScienceAccess.State?.GetValue(item)?.ToString() ||
                    !(ScienceAccess.Definition?.GetValue(item) is TechnologyDefinition d) ||
                    d.Name.ToString()!=row.DefinitionName || !true.Equals(ScienceAccess.Enqueued?.GetValue(item)) ||
                    !row.EraIndex.Equals(ResearchFields.Era?.GetValue(item)) ||
                    !(ResearchFields.Cost?.GetValue(item) is FixedPoint cost) || NativeValue.ExactPrice(cost)!=row.CostExact ||
                    !(ResearchFields.Invested?.GetValue(item) is FixedPoint invested) ||
                    NativeValue.ExactPrice(invested)!=row.InvestedScienceExact)return false;
            }
            return Bound();
        }

        private static void ReadAiResearchQueue(EmpireCompleteHumanView view,AIEmpire me)
        {
            try
            {
                var game=AISnapshots.Game;
                int? live=SnapshotSyncHook.ReadLiveSandboxFrameInternal();
                if(!ValidScienceClock(view.Meta.SandboxFrame,live))return;
                var q=me.TechnologyQueue;
                var rows=q?.Technologies;
                if(rows==null)return;
                var owner=AccessTools.Field(q.GetType(),"Empire");
                var guid=AccessTools.Field(q.GetType(),"empireGuid");
                var actorGuid=AccessTools.Field(me.GetType(),"Guid");
                var count=AccessTools.Field(q.GetType(),"technologyIndicesCount");
                var ids=AccessTools.Field(q.GetType(),"technologyIndices");
                var tree=me.Technologies;
                if(tree==null || !(ids?.GetValue(q) is int[] indices) || indices.Length<rows.Length)return;
                var order=indices.Take(rows.Length).ToArray();
                bool Bound()=>me.EmpireIndex==view.Meta.EmpireIndex && ReferenceEquals(game,AISnapshots.Game) &&
                    game?.Turn==view.Meta.Turn && game.SandboxFrame==view.Meta.SandboxFrame &&
                    live==SnapshotSyncHook.ReadLiveSandboxFrameInternal() &&
                    ReferenceEquals(q,me.TechnologyQueue) && ReferenceEquals(rows,q.Technologies) &&
                    ReferenceEquals(owner?.GetValue(q),me) && guid?.GetValue(q) is ulong id &&
                    id.Equals(actorGuid?.GetValue(me)) && rows.Length.Equals(count?.GetValue(q)) &&
                    ReferenceEquals(me.Technologies,tree) && ReferenceEquals(ids.GetValue(q),indices) &&
                    order.SequenceEqual(indices.Take(rows.Length));
                if(!Bound())return;
                var stock=q.CurrentResourceStock;
                var rate=me.ResearchNet;
                var sample=new TechnologyCompleteState{QueueSource=ResearchVisibility.Ai,QueueViewerEmpireIndex=me.EmpireIndex,
                    CurrentResearchStock=NativeValue.Reading(stock),ResearchStockSource=ResearchVisibility.Ai+".CurrentResourceStock",
                    ResearchNet=NativeValue.Number(rate),ResearchNetExact=NativeValue.Exact(rate)};
                var copy=rows.ToArray();
                foreach(var row in copy)
                {
                    int index=order[sample.Queue.Count];
                    if(row.TechnologyDefinition==null || index<0 || index>=tree.Length ||
                        !ReferenceEquals(row.TechnologyDefinition,tree[index].TechnologyDefinition) ||
                        row.TechnologyState!=tree[index].TechnologyState)return;
                    var name=row.TechnologyDefinition.Name;
                    var listed=view.Technology.AllTechnologies.SingleOrDefault(n=>n?.DefinitionName==name.ToString());
                    if(listed==null || listed.State!=row.TechnologyState.ToString() || listed.State=="Completed" ||
                        listed.EraIndex!=row.EraIndex || listed.CostExact!=NativeValue.ExactPrice(row.Cost) ||
                        listed.InvestedScienceExact!=NativeValue.ExactPrice(row.InvestedResource) ||
                        listed.ExactTurnsRemaining.HasValue || listed.IsInQueue==false)return;
                    sample.Queue.Add(new QueuedTechnologyDto{
                        QueueIndex=sample.Queue.Count,DefinitionName=name.ToString(),
                        LocalizedName=LocalizationResolver.Localize(name),EraIndex=row.EraIndex,
                        Cost=NativeValue.Price(row.Cost),CostExact=NativeValue.ExactPrice(row.Cost),
                        InvestedScience=NativeValue.Price(row.InvestedResource),InvestedScienceExact=NativeValue.ExactPrice(row.InvestedResource)});
                }
                if(!MatchesOwnSelection(view,sample,live) || !copy.SequenceEqual(rows) || !rate.Equals(me.ResearchNet) || !stock.Equals(q.CurrentResourceStock) || !Bound())return;
                ResearchVisibility.TryPublish(view,sample,null);
            }
            catch(Exception error)
            {
                view.DiagnosticsWarnings.Add("Technology.AiQueueRead."+error.GetType().Name);
            }
            finally
            {
                if(view.Technology.QueueSource==null)view.DiagnosticsWarnings.Add("Technology.QueueUnavailable");
            }
        }
    }
}
