using static Source;

internal sealed partial class Trial
{
    // Append-only check positions. Object identity distinguishes two observations
    // which happen to have equal turn, seat, frame and status counters.
    readonly Dictionary<Observation,(int Start,int End)> queueSampleRanges=new(ReferenceEqualityComparer.Instance);
    readonly Dictionary<Outcome,(int Start,int End)> queueOrderRanges=new(ReferenceEqualityComparer.Instance);

    sealed record QueueScopeSide(int Frame,long Observation,bool FirstComparedAtFrame,int Revision,
        int SharedDifferences,int ResearchPrefixDifferences,int UnknownLocalPrices,int CostsHandledSeparately,
        int InOrderMismatches);
    sealed record QueueScopeOrder(int Index,int Turn,int Seat,int Round,int Sequence,int Ordinal,int InputFrame,int Frame,
        bool OriginalValidated,bool OriginalSpecific,bool OriginalAligned,bool OriginalNoExclusions,
        int OriginalIssues,string Reason,QueueScopeSide? Before=null,QueueScopeSide? After=null);

    object QueueScopeTrace()
    {
        // No order, view, request or message is opened here. These are existing in-memory audit facts.
        var byDigest=projectViewCells.ToLookup(x=>x.View.ViewSha256,StringComparer.OrdinalIgnoreCase);
        var byClock=projectViewCells.Select(x=>x.View).Distinct().ToLookup(k=>(k.Turn,k.Seat,k.Observation));
        var byOrigin=discrepancies.ToLookup(x=>x.PlayerViewSha256,StringComparer.OrdinalIgnoreCase);
        static bool Hash(string? h)=>h is {Length:64} && h.All(char.IsAsciiHexDigit) && h.Any(c=>c!='0');
        static bool Level(ProjectAmount a,bool cost)
        {
            if(!a.Compared||a.Status!="ProjectTotalMatches"||!MemoryName(a.Parent)||a.Simulation==""||
               a.Simulation!=a.PlayerProject||a.Simulation!=a.Shown||DecimalOf(a.Simulation) is not >0)return false;
            return cost? a.Sources is {Projection:"MaxSentinel",City:"MaxSentinel",Presentation:"Null"} &&
                a.Projection=="" && a.Ui=="" && a.Local=="" && AmountScope(a)=="ProjectOnlyNoLocalReading":
                a.Sources is {Projection:"Zero",City:"Zero",Presentation:"Zero"} &&
                a.Projection=="0" && a.Local=="0" && a.Ui=="0" && AmountScope(a)=="DistinctLevelsVerified";
        }
        static bool Prefix(Discrepancy d)
        {
            var x=d.SameScienceQueue;
            return d.Field=="Tech.Count" && d.Result=="SimulationAgreesWithPlayer" &&
                d.QueueReading?.Basis=="ProjectedPrefix" && x is {State:"QueueAndCatalogMatch"} && Hash(x.Sequence) &&
                x.NativeLength==x.MatchedRows && x.MatchedRows==x.PlayerLength &&
                x.ProjectionLength==x.SharedPrefix && x.SharedPrefix>=0 && x.SharedPrefix<x.NativeLength &&
                d.Projection==Number(x.ProjectionLength) && d.Shown==Number(x.PlayerLength) && d.Shown==d.Simulation;
        }
        QueueScopeSide? Side(Outcome order,Observation? note,string? view,string? native,int f,HashSet<int> assigned)
        {
            if(note is not {Clock:"AsOf",SimulationAligned:true,SimulationDifferences:0,Missing:0,Excluded:2} ||
               note.Turn!=order.Turn || note.Seat!=order.Seat || note.Frame!=f || !Hash(view)||!Hash(native) ||
               !observationProof.TryGetValue(view!,out var original) || !ReferenceEquals(original,note) ||
               !queueSampleRanges.TryGetValue(note,out var span) || span.Start<0 || span.End>checks.Count || span.End<=span.Start ||
               !directByView.TryGetValue(view!,out var proof) || proof.Viewer!=note.Seat || proof.Turn!=note.Turn ||
               proof.Frame!=f || proof.Actual.I("Seat")!=note.Seat || !PublishedAt(proof.Actual.I("Frame"),f) ||
               !proof.NativeSha256.Same(native!) || proof.Scale<=0 || proof.Snapshot.S("Game")!=game || proof.Snapshot.S("Load")!=load)
                return null;
            // One shared queue head only. Future fields or a second contribution stay unclassified.
            var group=byDigest[view!].Take(3).ToArray();
            if(group.Length!=2 || group.Where(x=>x.Field=="Cost").ToArray() is not [var cost] ||
               group.Where(x=>x.Field=="Invested").ToArray() is not [var paid] ||
               cost.View!=paid.View || cost.City!=paid.City || !PositiveId(paid.City) || cost.Slot!=0 || paid.Slot!=0 ||
               paid.Head is not {} h || !PositiveId(h.ConstructionId) || h.QueueUpdated<0 || h.QueueUpdated>paid.View.SimulationFrame ||
               h.LocalParticipation!="0" || h.CurrentProductionInvested!=paid.Reading.Simulation ||
               h.NativeProjectTotal!=paid.Reading.Simulation || !Level(cost.Reading,true) || !Level(paid.Reading,false) ||
               cost.Reading.Parent!=paid.Reading.Parent)return null;
            var key=paid.View;
            if(key.Turn!=note.Turn || key.Seat!=note.Seat || key.Frame!=f || key.Observation<=0 ||
               !Hash(key.CaptureClockSha256) || !key.SimulationSha256.Same(native!) ||
               key.SimulationFrame!=proof.Actual.I("Frame") || key.Revision<0 || key.Revision!=proof.Snapshot.I("Revision") ||
               byClock[(note.Turn,note.Seat,key.Observation)].Take(2).Count()!=1)return null;

            string suffix=key.FirstComparedAtFrame?"":"Repeat";
            string queue="NativeQueue"+suffix,field="Site"+paid.City+"Q0.",unit=paid.City+".0.";
            var diff=byOrigin[view!].Take(3).ToArray();
            if(diff.Length!=note.ProjectionDifferences || diff.Length is <1 or >2 ||
               diff.Any(d=>d.Turn!=note.Turn || d.Seat!=note.Seat || d.Frame!=f || d.Stage!=queue ||
                    d.Clock!=note.Clock || d.Revision!=key.Revision) ||
               diff.Where(d=>d.Field==field+"Invested").ToArray() is not [var share] ||
               share.Result!="ProjectTotalMatches" || share.Projection!="0" || share.Shown!=h.NativeProjectTotal ||
               share.Simulation!=h.NativeProjectTotal || share.QueueReading is not {Basis:"DistinctLevelsVerified"} q ||
               q.Cost!=cost.Reading.Sources || q.Invested!=paid.Reading.Sources ||
               diff.Length==2 && !diff.Any(Prefix))return null;
            var rows=checks.GetRange(span.Start,span.End-span.Start);
            if(SampleQuality(note.Turn,note.Seat,f,note.Clock,rows)!=note)return null;
            bool Row(string type,string k,string status,string a,string b)=>rows.Where(r=>r.Turn==note.Turn&&
                r.Seat==note.Seat&&r.Frame==f&&r.Round==0&&r.Stage==type&&r.Key==k).Take(2).ToArray() is [var row] &&
                row.Status==status&&row.Expected==a&&row.Seen==b;
            if(!Row(queue,field+"Cost","NoSource","",cost.Reading.Simulation) ||
               !Row("SimulationConstruction"+suffix,unit+"Pool","ProjectCostSeparate","shared","shared") ||
               !Row("SimulationProject"+suffix,unit+"Cost","Match","agree","agree") ||
               !Row("SimulationProject"+suffix,unit+"Invested","Match","agree","agree") ||
               !Row("SimulationProject"+suffix,"Readback","Match","available","available") ||
               !Row(queue,field+"Id","Match",h.ConstructionId,h.ConstructionId) ||
               diff.Any(d=>!Row(queue,d.Field,"Mismatch",d.Projection,d.Shown)))return null;

            var current=queueOrderRanges[order];
            int included=0;
            for(int i=span.Start;i<span.End;i++){
                var c=checks[i];
                if(c.Status!="Mismatch")continue;
                if(c.Stage!=queue || !diff.Any(d=>d.Field==c.Key))return null;
                if(i<current.Start || i>=current.End)continue;
                if(!assigned.Add(i))return null;
                included++;
            }
            return new(f,key.Observation,key.FirstComparedAtFrame,key.Revision,1,diff.Length-1,1,1,included);
        }
        QueueScopeOrder Order((Outcome Order,TargetAssessment Evidence) target,int i)
        {
            var o=target.Order;var e=target.Evidence;
            var x=new QueueScopeOrder(i,o.Turn,o.Seat,o.Round,o.Sequence,o.Ordinal,o.InputFrame,o.Frame,
                ConfirmedTarget(target),Specific(o),AlignedReceipt(o),ZeroExclusions(o.Before,o.After),o.Issues,"Unassigned");
            if(!x.OriginalValidated||!x.OriginalSpecific)return x with {Reason="MissingTargetOrFeedback"};
            if(x.OriginalAligned&&x.OriginalNoExclusions)return x with {Reason="OriginalStrict"};
            if(!Timed(o.Before,o.After)||!queueOrderRanges.TryGetValue(o,out var span)||
                span.Start<0||span.End<=span.Start||span.End>checks.Count)return x;
            var assigned=new HashSet<int>();
            var a=Side(o,o.Before,e.Pre,e.NativeBefore,o.InputFrame,assigned);
            var b=Side(o,o.After,e.Post,e.NativeAfter,o.Frame,assigned);
            if(a==null||b==null||a.Observation>=b.Observation || assigned.Count!=o.Issues ||
               !assigned.SetEquals(Enumerable.Range(span.Start,span.End-span.Start).Where(k=>checks[k].Status=="Mismatch")))return x;
            return x with{Before=a,After=b,Reason=a.ResearchPrefixDifferences+b.ResearchPrefixDifferences==0?
                "SharedReadings":"SharedAndSciencePrefix"};
        }
        var rows=directTargets.Select(Order).ToArray();
        return new{DiagnosticOnly=true,ScoreChange=0,
            Scope="Both exact views contain one project head with distinct local and total amounts. Local price is unavailable. No cause, delivery or eligibility credit.",
            Counts=rows.GroupBy(x=>x.Reason).ToDictionary(g=>g.Key,g=>g.Count()),Rows=rows};
    }
}
