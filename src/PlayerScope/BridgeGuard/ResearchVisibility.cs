#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    public static class ResearchVisibility
    {
        // Exact native item duration has its own Int32 field. Retain the old
        // single-precision copy only if it represents the same number.
        public static float? DurationMirror(int? turns)
        {
            if (!turns.HasValue || turns.Value<0 || turns.Value==int.MaxValue)return null;
            float rounded=turns.Value;
            return (double)rounded==(double)turns.Value ? (float?)rounded : null;
        }

        public const string Department="Simulation.TechnologyQueue";
        public const string Ai="Interop.AI.Entities.TechnologyQueue";

        // The native tooltip shows the collaboration icon and substitutes anonymous
        // names. Never use the desktop's IsKnownByLocalEmpire for a different seat.
        private static bool ValidViewer(TurnMetaAndVictoryState meta,int seat) =>
            meta!=null && meta.EmpireIndex==seat && seat>=0 && seat<meta.NumberOfMajorEmpires &&
            meta.NumberOfMajorEmpires<=32 && meta.KnownFameStandings!=null &&
            meta.KnownFameStandings.Count(x=>x!=null && x.IsSelf && x.EmpireIndex==seat)==1;

        public static ResearchContributorsDto Project(TurnMetaAndVictoryState meta,int sourceSeat,string name,
            int mask,out int? publicMask)
        {
            publicMask=null;
            if(!ValidViewer(meta,sourceSeat) || string.IsNullOrEmpty(name))return null;
            bool unidentified=false;
            var known=new List<int>();
            uint bits=unchecked((uint)mask);
            for(int id=0;bits!=0;id++,bits>>=1)
            {
                if((bits&1)==0)continue;
                if(id==sourceSeat || id>=meta.NumberOfMajorEmpires)return null;
                if(DiplomaticViewerRules.KnowsMajor(meta,id))known.Add(id);
                else unidentified=true;
            }
            if(!unidentified){publicMask=mask;return null;}
            return new ResearchContributorsDto{ViewerEmpireIndex=sourceSeat,TechnologyDefinitionName=name,
                KnownEmpireIndices=known,HasUnidentifiedContributor=true};
        }

        public static bool Safe(TurnMetaAndVictoryState meta,string name,int? raw,ResearchContributorsDto anonymous)
        {
            if(anonymous==null && !raw.HasValue)return true;
            if(meta==null || !ValidViewer(meta,meta.EmpireIndex) || string.IsNullOrEmpty(name))return false;
            if(raw.HasValue)
            {
                if(anonymous!=null)return false;
                Project(meta,meta.EmpireIndex,name,raw.Value,out var recognized);
                return recognized==raw;
            }
            if(anonymous.ViewerEmpireIndex!=meta.EmpireIndex || anonymous.TechnologyDefinitionName!=name ||
                anonymous.HasUnidentifiedContributor!=true || anonymous.KnownEmpireIndices==null)return false;
            int previous=-1;
            foreach(int id in anonymous.KnownEmpireIndices)
            {
                if(id<=previous || id==meta.EmpireIndex || !DiplomaticViewerRules.KnowsMajor(meta,id))return false;
                previous=id;
            }
            return Enumerable.Range(0,meta.NumberOfMajorEmpires).Any(id=>!DiplomaticViewerRules.KnowsMajor(meta,id));
        }

        // Publish a complete queue at once. An incomplete L1 sample must leave all
        // destination rows untouched so the independent AI copy can still be used.
        public static bool TryPublish(EmpireCompleteHumanView view,TechnologyCompleteState sample,
            IDictionary<string,bool> membership)
        {
            var t=view?.Technology;
            if(t?.AllTechnologies==null || view.Meta==null || sample?.Queue==null ||
                sample.QueueViewerEmpireIndex!=view.Meta.EmpireIndex || t.QueueSource!=null ||
                (sample.QueueSource!=Department && sample.QueueSource!=Ai) ||
                sample.ResearchStockSource!=sample.QueueSource+".CurrentResourceStock")return false;
            bool department=sample.QueueSource==Department;
            if(department != (membership!=null) || department != (sample.QueueConstraints!=null))return false;
            var nodes=t.AllTechnologies.Where(n=>n!=null && !string.IsNullOrEmpty(n.DefinitionName))
                .GroupBy(n=>n.DefinitionName,StringComparer.Ordinal).Where(g=>g.Count()==1)
                .ToDictionary(g=>g.Key,g=>g.First(),StringComparer.Ordinal);
            var found=new HashSet<string>(StringComparer.Ordinal);
            for (int i=0;i<sample.Queue.Count;i++)
            {
                var row=sample.Queue[i];
                if(row==null || row.QueueIndex!=i || string.IsNullOrEmpty(row.DefinitionName) ||
                    !found.Add(row.DefinitionName) || !nodes.ContainsKey(row.DefinitionName) ||
                    row.ExactTurnsRemaining<0 || row.ExactTurnsRemaining==int.MaxValue ||
                    (!department && row.ExactTurnsRemaining.HasValue))return false;
                if(department && (!membership.TryGetValue(row.DefinitionName,out var present) || !present))return false;
            }
            if(department && (membership.Any(pair=>!nodes.ContainsKey(pair.Key) || pair.Value!=found.Contains(pair.Key)) ||
                sample.QueueConstraints.Any(link=>link==null || link.Child==link.Parent ||
                    !found.Contains(link.Parent) || !found.Contains(link.Child))))return false;

            foreach(var pair in nodes)
                pair.Value.IsInQueue=department && membership.TryGetValue(pair.Key,out var queued)?queued:(bool?)null;
            foreach(var row in sample.Queue)
            {
                var n=nodes[row.DefinitionName];
                n.EraIndex=row.EraIndex;
                n.Cost=row.Cost;
                n.CostExact=row.CostExact;
                n.InvestedScience=row.InvestedScience;
                n.InvestedScienceExact=row.InvestedScienceExact;
                n.ExactTurnsRemaining=row.ExactTurnsRemaining;
                n.TurnsRemainingEstimate=DurationMirror(row.ExactTurnsRemaining);
            }
            t.QueueObserved=true;
            t.Queue=sample.Queue;
            t.QueueSource=sample.QueueSource;
            t.QueueViewerEmpireIndex=sample.QueueViewerEmpireIndex;
            t.QueueConstraints=sample.QueueConstraints;
            t.ResearchStockSource=sample.ResearchStockSource;
            t.CurrentResearchStock=sample.CurrentResearchStock;
            t.ResearchStockExact=sample.ResearchStockExact;
            t.ResearchNet=sample.ResearchNet;
            t.ResearchNetExact=sample.ResearchNetExact;
            return true;
        }

        // The department checks the entire list of alternatives once. A completed
        // branch satisfies the prerequisite even when another branch is unfinished.
        public static void RecordPrerequisite(TechnologyNodeDto node,bool satisfied)
        {
            node.PrerequisiteSatisfied=satisfied;
            node.UnsatisfiedPrerequisites.Clear();
            if (!satisfied) node.UnsatisfiedPrerequisites.AddRange(node.Prerequisites);
        }

        private static TechnologyNodeDto HeadNode(TechnologyCompleteState t,CurrentTechnologyInfoDto header,int seat)
        {
            if (seat<0 || t?.QueueObserved!=true || t.QueueViewerEmpireIndex!=seat ||
                (t.QueueSource!=Department && t.QueueSource!=Ai) || t.Queue==null || t.Queue.Count==0 ||
                t.Queue[0]?.QueueIndex!=0 || t.AllTechnologies==null || header==null ||
                string.IsNullOrEmpty(header.TechnologyDefinitionName) ||
                t.Queue[0].DefinitionName!=header.TechnologyDefinitionName ||
                t.Queue[0].EraIndex!=header.TechnologyEraIndex ||
                t.Queue.Count(x=>x?.DefinitionName==header.TechnologyDefinitionName)!=1)return null;
            var head=t.Queue[0];
            if (head.CostExact.HasValue && header.ResearchCostExact.HasValue && head.CostExact!=header.ResearchCostExact)return null;
            var nodes=t.AllTechnologies.Where(n=>n?.DefinitionName==head.DefinitionName).Take(2).ToArray();
            if(nodes.Length!=1 || nodes[0].EraIndex!=head.EraIndex || string.IsNullOrEmpty(nodes[0].State) ||
                nodes[0].State!=header.TechnologyState || (t.QueueSource==Department && nodes[0].IsInQueue!=true))return null;
            var gauge=nodes[0].Gauge;
            if(gauge!=null && (gauge.IndexInQueue!=0 ||
                header.ResearchInvestedInPercentExact!=gauge.ResearchInvestedInPercentExact ||
                header.ResearchGainInPercentExact!=gauge.ResearchGainInPercentExact))return null;
            return nodes[0];
        }

        private static bool PublicParents(TechnologyCompleteState t, TechnologyNodeDto n) =>
            n?.PrerequisiteSatisfied!=null && n.Prerequisites!=null && n.Prerequisites.All(p=>
                !string.IsNullOrEmpty(p) && p!=n.DefinitionName && t.AllTechnologies.Count(row=>row?.DefinitionName==p)==1);

        public static void PublishHead(EmpireCompleteHumanView view,int seat,CurrentTechnologyInfoDto header)
        {
            if (view?.Meta?.EmpireInfo==null || view.Meta.EmpireIndex!=seat)return;
            var t=view.Technology;
            view.Meta.EmpireInfo.CurrentTechnologyInfo=null;
            var node=HeadNode(t,header,seat);
            if(node==null)return;
            header.IndexInQueue=t.Queue[0].QueueIndex;
            header.PrerequisiteTechnologyNames=PublicParents(t,node) ? new List<string>(node.Prerequisites) : null;
            view.Meta.EmpireInfo.CurrentTechnologyInfo=header;
        }

        public static bool GaugeMatches(EmpireCompleteHumanView view,TechnologyNodeDto n,TechnologyGaugeDto g)
        {
            var t=view?.Technology;
            var m=view?.Meta;
            if(m==null || !m.IsAlive || m.EmpireIndex<0 || m.EmpireIndex>=m.NumberOfMajorEmpires ||
                g==null || g.ViewerEmpireIndex!=m.EmpireIndex || g.SandboxFrame!=m.SandboxFrame || g.Turn!=m.Turn ||
                t?.QueueObserved!=true || t.QueueViewerEmpireIndex!=m.EmpireIndex || t.QueueSource!=Department ||
                t.Queue==null || t.QueueConstraints==null || !t.ResearchNetExact.HasValue ||
                n==null || !n.IsInQueue.HasValue || n.State=="Completed" || string.IsNullOrEmpty(n.State) ||
                string.IsNullOrEmpty(n.DefinitionName) || g.TechnologyDefinitionName!=n.DefinitionName ||
                t.AllTechnologies==null || !t.AllTechnologies.Contains(n) ||
                t.AllTechnologies.Count(x=>x?.DefinitionName==n.DefinitionName)!=1 ||
                !(n.InvestedScienceExact>=0) || !(n.CostExact>=0) ||
                !(g.ResearchInvestedInPercentExact>=0) || !g.ResearchGainInPercentExact.HasValue)return false;
            if(!n.IsInQueue.Value)
                return !g.IndexInQueue.HasValue && g.ResearchInvestedInPercentExact>0 && n.InvestedScienceExact>0 &&
                    !t.Queue.Any(x=>x?.DefinitionName==n.DefinitionName);
            if(!(g.IndexInQueue is int i) || i<0 || i>=t.Queue.Count ||
                t.Queue.Count(x=>x?.DefinitionName==n.DefinitionName)!=1)return false;
            var row=t.Queue[i];
            return row!=null && row.QueueIndex==i && row.DefinitionName==n.DefinitionName && row.EraIndex==n.EraIndex &&
                row.CostExact==n.CostExact && row.InvestedScienceExact==n.InvestedScienceExact;
        }

        public static bool CompletionMatches(EmpireCompleteHumanView view,bool complete)
        {
            var t=view?.Technology;
            var meta=view?.Meta;
            if(meta==null || meta.EmpireIndex<0 || meta.EmpireIndex>=meta.NumberOfMajorEmpires ||
                t?.QueueObserved!=true || t.QueueViewerEmpireIndex!=meta.EmpireIndex ||
                (t.QueueSource!=Department && t.QueueSource!=Ai) ||
                t.ResearchStockSource!=t.QueueSource+".CurrentResourceStock" ||
                t.Queue==null || t.AllTechnologies==null || t.AllTechnologies.Count==0 ||
                t.AllTechnologies.Any(n=>n==null || string.IsNullOrEmpty(n.DefinitionName) ||
                    string.IsNullOrEmpty(n.State)) ||
                t.AllTechnologies.Select(n=>n.DefinitionName).Distinct(StringComparer.Ordinal).Count()!=t.AllTechnologies.Count)
                return false;
            if(t.QueueSource==Department)
            {
                if(t.QueueConstraints==null || t.AllTechnologies.Any(n=>!n.IsInQueue.HasValue))return false;
            }
            else
            {
                if(t.QueueConstraints!=null || t.AllTechnologies.Any(n=>n.IsInQueue!=null))return false;
            }
            bool unfinished=t.AllTechnologies.Any(n=>n.State!="Completed");
            if(unfinished==complete || t.AvailableCount.HasValue &&
                t.AvailableCount!=t.AllTechnologies.Count(n=>n.State=="Available"))return false;
            if(!complete)return true;
            return t.Queue.Count==0 && (t.QueueSource==Ai ||
                (t.QueueConstraints.Count==0 && t.AllTechnologies.All(n=>n.IsInQueue==false)));
        }

        public static bool Scoped(EmpireCompleteHumanView view)
        {
            var t=view?.Technology;
            var m=view?.Meta;
            var current=m?.EmpireInfo?.CurrentTechnologyInfo;
            if(t?.AllTechnologies==null || m==null || t.Queue==null)return false;
            if(t.AllTechnologiesResearched is bool complete && !CompletionMatches(view,complete))return false;
            bool modern20=Version.TryParse(m.BridgeVersion,out var release) && release>=new Version(0,6,20);
            if (modern20 && t.AllTechnologies.Any(n=>n==null || n.DefinitionEffects!=null || n.PublicEffects==null))return false;
            if(current!=null && !Safe(m,current.TechnologyDefinitionName,current.OtherEmpireContributingFlag,
                current.AnonymousResearchContributors))return false;
            foreach(var n in t.AllTechnologies)
                if(n==null || !Safe(m,n.DefinitionName,n.OtherEmpireContributingFlag,n.AnonymousResearchContributors) ||
                    n.Gauge!=null && !GaugeMatches(view,n,n.Gauge))return false;
            if(current!=null && (modern20 || current.PrerequisiteTechnologyNames?.Count>0))
            {
                var bound=HeadNode(t,current,m.EmpireIndex);
                if(bound==null)return false;
                if(current.PrerequisiteTechnologyNames!=null &&
                    (!PublicParents(t,bound) || !bound.Prerequisites.SequenceEqual(current.PrerequisiteTechnologyNames)))return false;
            }
            if(t.QueueSource==null)return !t.QueueViewerEmpireIndex.HasValue && t.QueueObserved!=true &&
                (t.QueueObserved==null || (t.Queue.Count==0 && t.QueueConstraints==null &&
                 t.ResearchStockSource==null && t.CurrentResearchStock==null && t.ResearchStockExact==null &&
                 t.AllTechnologies.All(n=>n.IsInQueue==null)));
            if(t.QueueObserved!=true || (current!=null && (current.IndexInQueue!=0 || t.Queue.Count==0 ||
                t.Queue[0]?.DefinitionName!=current.TechnologyDefinitionName)))return false;
            if(t.QueueViewerEmpireIndex!=m.EmpireIndex || (t.QueueSource!=Department && t.QueueSource!=Ai) ||
                t.ResearchStockSource!=t.QueueSource+".CurrentResourceStock")return false;
            if((t.QueueSource==Ai && (t.QueueConstraints!=null || t.AllTechnologies.Any(n=>n.IsInQueue!=null))) ||
                (t.QueueSource==Department && t.QueueConstraints==null))return false;
            var found=new HashSet<string>(StringComparer.Ordinal);
            for(int i=0;i<t.Queue.Count;i++)
            {
                var row=t.Queue[i];
                if(row==null || row.QueueIndex!=i || string.IsNullOrEmpty(row.DefinitionName) ||
                    !found.Add(row.DefinitionName) || row.ExactTurnsRemaining<0 || row.ExactTurnsRemaining==int.MaxValue ||
                    (t.QueueSource==Ai && row.ExactTurnsRemaining.HasValue))return false;
                var nodes=t.AllTechnologies.Where(x=>x.DefinitionName==row.DefinitionName).Take(2).ToArray();
                if(nodes.Length!=1)return false;
                var node=nodes[0];
                if(node.EraIndex!=row.EraIndex || node.CostExact!=row.CostExact || node.Cost!=row.Cost ||
                    node.InvestedScienceExact!=row.InvestedScienceExact || node.InvestedScience!=row.InvestedScience ||
                    node.ExactTurnsRemaining!=row.ExactTurnsRemaining ||
                    (t.QueueSource==Department && node.IsInQueue!=true))return false;
            }
            if(t.QueueConstraints!=null && t.QueueConstraints.Any(link=>link==null || link.Child==link.Parent ||
                !found.Contains(link.Child) || !found.Contains(link.Parent)))return false;
            return t.QueueSource!=Department || !t.AllTechnologies.Any(n=>n.IsInQueue==true && !found.Contains(n.DefinitionName));
        }
    }
}
