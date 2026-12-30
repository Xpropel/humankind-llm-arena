using System.Text.Json;
using System.Text.RegularExpressions;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // This companion table links existing checks. It never adds checks or
    // converts a local-vs-project discrepancy into an agreement.
    sealed record InvestmentInput(int Turn,int Seat,int Frame,string Digest,string Field,int Call,
        bool ProjectPair,bool LocalPair,int? QueueStamp,string Result,string? CityUi=null,string? CitySimulation=null);
    readonly List<InvestmentInput> investmentInputs=[];

    static bool InvestmentField(Discrepancy d)=>d.Stage is "NativeQueue" or "NativeQueueRepeat" &&
        Regex.IsMatch(d.Field,@"\ASite[1-9][0-9]*Q(?:0|[1-9][0-9]*)\.Invested\z",
            RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1));

    // Called after CompareWire has verified a unique first interactive request
    // and evaluated its city lines and project panel. No message is read again.
    void NoteInvestmentInput(J view,J call,int turn,int seat,int frame,string digest)
    {
        var m=view.P("Meta");
        if(!signOpeningHashes.TryGetValue((turn,seat),out var opening) || !opening.Same(digest) ||
            !openings.TryGetValue((turn,seat),out int selected) || selected!=frame ||
            call.I("Turn")!=turn || call.I("EmpireIndex")!=seat || call.I("Round")!=1 ||
            call.I("SubPhaseIndex")!=1 || call.S("PhaseKind")!="Interactive" || call.I("CallSequence")<=0 ||
            call.S("RequestSha256") is not {Length:64} sha || !sha.All(char.IsAsciiHexDigit) ||
            m.I("Turn")!=turn || m.I("EmpireIndex")!=seat || m.I("SandboxFrame")!=frame || !m.B("IsAlive") ||
            !HasRows(view,"UnavailableSections") || view.List("UnavailableSections").Any() ||
            !directByView.TryGetValue(digest,out var witness) || witness.Viewer!=seat || witness.Turn!=turn ||
            witness.Frame!=frame || witness.Actual.I("Seat")!=seat || !PublishedAt(witness.Actual.I("Frame"),frame) ||
            witness.Width!=m.I("WorldWidth") || witness.Height!=m.I("WorldHeight") ||
            witness.Scale<=0 || view.At("Economy.FixedPointScale").D()!=witness.Scale ||
            witness.Snapshot.S("Game")!=m.S("GameId") || witness.Snapshot.S("Load")!=m.S("LoadId") ||
            ProjectVersion(witness.Snapshot)!=1 || !projectionByView.TryGetValue(digest,out var agent) ||
            agent.I("Seat")!=seat || !agent.P("Simulation").Equals(witness.Actual))return;

        var scan=checks.Where(c=>c.Turn==turn && c.Seat==seat && c.Frame==frame && c.Round==1).ToLookup(c=>(c.Stage,c.Key));
        bool MatchOne(string stage,string key)=>scan[(stage,key)].Take(2).ToArray() is
            [{Status:"Match",Expected:var x,Seen:var y}] && x!="" && x==y;
        var entries=projectObservations.Where(p=>p.Turn==turn && p.Seat==seat && p.Frame==frame &&
            p.Clock=="AsOf" && p.Digest.Same(digest)).ToLookup(p=>(p.City,p.Slot,p.Field));
        foreach(var d in discrepancies.Where(d=>d.Stage=="NativeQueue" && d.Turn==turn && d.Seat==seat && d.Frame==frame &&
            d.PlayerViewSha256.Same(digest) && InvestmentField(d) && d.Clock=="AsOf" && d.Result=="ProjectTotalMatches" &&
            d.QueueReading?.Basis=="DistinctLevelsVerified" && d.Revision==witness.Snapshot.I("Revision")))
        {
            int cut=d.Field.IndexOf('Q');
            string id=d.Field[4..cut];
            if(!int.TryParse(d.Field[(cut+1)..d.Field.IndexOf('.')],out int n))continue;
            string key=id+"."+n+".";
            if(entries[(id,n,"Invested")].Take(2).ToArray() is not [var amount] ||
                entries[(id,n,"Cost")].Take(2).ToArray() is not [var cost] ||
                amount.Definition!=cost.Definition || amount.Value.Parent!=cost.Value.Parent ||
                AmountScope(amount.Value)!="DistinctLevelsVerified" || cost.Value.Status!="ProjectTotalMatches" ||
                amount.Value.Projection!=d.Projection || amount.Value.Shown!=d.Shown || amount.Value.Simulation!=d.Simulation)continue;

            var parents=view.P("WondersAndProjects").List("EmpireWideConstructions").Where(p=>p.I("EmpireIndex")==seat &&
                p.S("Status") is "InConstruction" or "Freezed" && (p.S("ParticipationDefinitionName")==amount.Definition ||
                p.S("DefinitionName")==amount.Definition || p.S("DefinitionName")==amount.Value.Parent)).Take(2).ToArray();
            if(parents is not [var parent] || parent.P("VisibleSiteOnly").ValueKind!=JsonValueKind.False ||
                parent.S("ParticipationDefinitionName")!=amount.Definition || parent.S("DefinitionName")!=amount.Value.Parent)continue;
            var town=view.List("Settlements").Where(c=>c.P("SettlementGuid").Value()==id).Take(2).ToArray();
            var projected=agent.List("OwnSites").Where(c=>c.P("Id").Value()==id).Take(2).ToArray();
            var native=witness.Actual.List("Settlements").Where(c=>c.P("Id").Value()==id).Take(2).ToArray();
            if(town is not [var city] || projected is not [var ai] || native is not [var sim] ||
                city.S("Status")!="City" || sim.S("Status")!="City" || ai.S("Status")!="City")continue;
            var queue=sim.P("Construction");
            var rows=city.List("ConstructionQueue").ToArray();
            var items=queue.List("Items").ToArray();
            var source=ai.List("Constructions").ToArray();
            if(n>=rows.Length || rows.Length!=items.Length || source.Length!=rows.Length ||
                queue.I("Count")!=rows.Length || city.I("ObservedConstructionQueueLength")!=rows.Length ||
                !BoundQueueItems(source,rows,false).All(x=>x) ||
                !UniquePositive(items.Select(x=>x.P("Id").Value()).ToArray()) ||
                !items.Select(x=>x.P("Id").Value()).SequenceEqual(rows.Select(x=>x.P("ConstructionId").Value())) ||
                !ExactQueueSite(items[n],rows[n],witness.Width,witness.Height) ||
                rows.Count(x=>x.S("DefinitionName")==amount.Definition)!=1 ||
                n==0 && city.P("CurrentProductionInvested").D()!=rows[n].P("InvestedProductionExact").D())continue;
            var presentation=rows[n].P("Presentation");
            int stamp=queue.I("Updated");
            bool stamped=stamp>=0 && stamp<int.MaxValue && stamp<=witness.Actual.I("Frame") &&
                presentation.I("ConstructionQueueFrame")==stamp;
            bool project=MatchOne("ProjectToModel",key+"Invested") && MatchOne("ProjectToModel",key+"Cost") &&
                MatchOne("QueueToPrompt","Build"+id+".Count") && MatchOne("QueueToPrompt","Build"+id+".Accounting") &&
                new[]{"Index","Definition","ProductionCostExact","InvestedProductionExact",
                    rows[n].I("TargetTileIndex")<0?"NoCoordinates":"Target"}.All(field=>MatchOne("QueueToPrompt","Build"+key+field));
            bool local=project && stamped && MatchOne("ProjectScopeToPrompt","Build"+key+"LocalAndEmpire") &&
                presentation.P("ProductionInvestedExact").D() is decimal paid && paid>=0 && Number(paid)==amount.Value.Ui;
            string outcome=!project?"ProjectOrQueueLineUnverified":!stamped?"UnboundCityUiClock":
                !local?"NoVerifiedCityUiLine":"BothLevelsInOpening";
            investmentInputs.Add(new(turn,seat,frame,digest,d.Field,call.I("CallSequence"),project,local,
                stamped?stamp:null,outcome,stamped?amount.Value.Ui:null,amount.Value.Local));
        }
    }

    object ProjectInputLevels()
    {
        var byView=investmentInputs.ToLookup(p=>(p.Turn,p.Seat,p.Frame,p.Digest,p.Field));
        var rows=discrepancies.Where(InvestmentField).Select(d=>{
            var matches=byView[(d.Turn,d.Seat,d.Frame,d.PlayerViewSha256,d.Field)].Take(2).ToArray();
            bool repeat=d.Stage=="NativeQueueRepeat";
            bool paired=d.Clock=="AsOf" && d.Result=="ProjectTotalMatches" && d.QueueReading?.Basis=="DistinctLevelsVerified";
            bool opening=signOpeningHashes.TryGetValue((d.Turn,d.Seat),out var sha) && sha.Same(d.PlayerViewSha256) &&
                openings.TryGetValue((d.Turn,d.Seat),out int frame) && frame==d.Frame;
            var receipt=!repeat && opening && paired && matches.Length==1?matches[0]:null;
            string state=d.Clock!="AsOf" || d.Result=="NoAsOfSimulation"?"NoAsOfSimulation":
                !paired?"NoVerifiedSeparateLevels":repeat?"RepeatComparisonOnly":
                !opening?"NotOpeningView":receipt?.Result??"NoUniqueOpeningProof";
            return new{d.Turn,d.Seat,d.Frame,d.Stage,d.Field,d.PlayerViewSha256,d.Clock,d.Revision,
                Original="Mismatch",d.Result,Basis=d.QueueReading?.Basis,Repeat=d.QueueReading?.Repeat,
                LocalProjection=paired?d.Projection:null,DisplayedProject=paired?d.Shown:null,
                NativeProject=paired?d.Simulation:null,Opening=state,Call=receipt?.Call,
                BothProjectAmounts=receipt?.ProjectPair==true,CityUiOnSameLine=receipt?.LocalPair==true,
                QueueStamp=receipt?.QueueStamp,ViewCityUi=receipt?.CityUi,LocalSimulation=receipt?.CitySimulation};
        }).ToArray();
        return new{DiagnosticOnly=true,
            Scope="Site queue investments only. Local participation and cumulative project totals are different amounts. Opening proof requires the same signed view. Original mismatches and scores are unchanged.",
            Total=rows.Length,Counts=rows.GroupBy(x=>x.Opening).ToDictionary(g=>g.Key,g=>g.Count()),
            BothLevels=rows.Count(x=>x.CityUiOnSameLine),Rows=rows};
    }
}
