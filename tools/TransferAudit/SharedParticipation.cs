using System.Text.Json;
using System.Text.RegularExpressions;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    readonly List<object> participations=[];
    static bool SharedIntent(J arg,J command)=>arg.S("op")=="shared" && arg.S("item")!="" &&
        arg.S("item")==command.S("constructibleName") && arg.P("cityId").Value()==command.S("settlementGuid") &&
        PositiveId(command.S("settlementGuid")) && UniqueKeys(arg) && UniqueKeys(command) &&
        arg.EnumerateObject().Count()==3 && command.EnumerateObject().Count()==2;
    static bool SharedChange(J current,J next,string city,string definition,int seat)
    {
        bool Owned(J x)=>x.S("ParticipationDefinitionName")==definition && x.I("EmpireIndex")==seat &&
            x.P("VisibleSiteOnly").ValueKind==JsonValueKind.False && x.B("IsAllocated") &&
            x.S("Status")=="InConstruction" && x.S("DefinitionName")!="" && x.I("TileIndex")>=0 &&
            x.B("ParticipantsObserved") && x.P("ParticipatingSettlementGuids").ValueKind==JsonValueKind.Array;
        string[] Members(J j)=>j.List("ParticipatingSettlementGuids").Select(x=>
            x.ValueKind==JsonValueKind.Number?x.Value():"").Order().ToArray();
        if(!Owned(current)||!Owned(next) || !PositiveId(city) || definition=="" || seat<0 ||
            current.S("ProjectReference").Length!=64 || !current.S("ProjectReference").All(char.IsAsciiHexDigit) ||
            current.S("ProjectReference")!=next.S("ProjectReference") ||
            current.S("DefinitionName")!=next.S("DefinitionName") || current.I("TileIndex")!=next.I("TileIndex"))return false;
        var prior=Members(current);var result=Members(next);
        return prior.All(PositiveId) && prior.Distinct().Count()==prior.Length && !prior.Contains(city) &&
            prior.Append(city).Order().SequenceEqual(result);
    }
    static bool FitsShared(J head,J project)=>head.S("Category")=="EmpireWideConstructionParticipation" &&
        head.S("DefinitionName")==project.S("ParticipationDefinitionName") && head.I("QueueIndex")==0 &&
        head.P("ConstructionId").D()>0 && new[]{"TargetColumn","TargetRow","TargetTileIndex"}.All(k=>head.P(k).D()==-1) &&
        project.P("CostExact").D()>0 && head.P("ProductionCostExact").D()==project.P("CostExact").D() &&
        project.P("InvestedExact").D()>=0 && head.P("InvestedProductionExact").D()==project.P("InvestedExact").D();

    void CheckParticipation(ActionWitness w,J[] initial,J[] final)
    {
        string id=w.Parameters.S("settlementGuid"),item=w.Parameters.S("constructibleName");
        void Fact(string key,bool ok)=>CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,"Shared."+key,"yes",ok?"yes":"no");
        void Reply(string key,bool ok)=>CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,"Shared."+key,"yes",ok?"yes":"no",w.Delivery);
        J Unique(IEnumerable<J> rows){
            var seen=rows.Take(2).ToArray();return seen.Length==1?seen[0]:default;
        }
        J City(J root)=>Unique(root.List("Settlements").Where(x=>x.P("SettlementGuid").Value()==id));
        J Project(J root)=>Unique(root.P("WondersAndProjects").List("EmpireWideConstructions")
            .Where(x=>x.S("ParticipationDefinitionName")==item && x.I("EmpireIndex")==w.Seat));
        var c0=City(w.Before);var c1=City(w.After);
        var offer=Unique(c0.List("AvailableConstructions").Where(x=>x.S("DefinitionName")==item));
        var a=Project(w.Before);var b=Project(w.After);
        bool owners=SharedChange(a,b,id,item,w.Seat);
        Fact("PriorOffer",c0.S("Status")=="City" && c1.S("Status")=="City" &&
            c0.I("ObservedConstructionQueueLength")==initial.Length && c1.I("ObservedConstructionQueueLength")==final.Length &&
            offer.B("IsAvailable") && offer.B("IsSharedParticipation") &&
            offer.P("IsPositionable").ValueKind==JsonValueKind.False && offer.P("IsEmpireWideConstruction").ValueKind==JsonValueKind.False);
        Fact("Participation",owners);
        var head=final.FirstOrDefault();
        Fact("SharedHead",FitsShared(head,b));
        bool shifted=initial.Length>0;
        if(shifted)Fact("PriorHeadPaused",final.Length>1 &&
            initial[0].P("ConstructionId").Value()==final[1].P("ConstructionId").Value() &&
            initial[0].P("InvestedProductionExact").D()>=0 &&
            initial[0].P("InvestedProductionExact").D()==final[1].P("InvestedProductionExact").D());
        string Row(int n){
            var lines=w.Body.Split('\n').Where(x=>x.TrimStart().StartsWith("- `["+n+"]` ",StringComparison.Ordinal)).ToArray();
            return lines.Length==1?lines[0]:"";
        }
        string text=Row(0);
        var rate=c1.At("LiveMeasures.ExactYields.Industry").D();
        var reserve=c1.P("CurrentProductionStock").D();
        var income=b.P("ProductionGainPerTurnExact").D();
        var ui=head.P("Presentation");
        var quote=ui.P("ProductionGainExact").D();
        bool observed=rate.HasValue && quote.HasValue && reserve.HasValue;
        var cost=b.P("CostExact").D();var invested=b.P("InvestedExact").D();
        decimal? candidate=observed && cost>invested ? Math.Min((cost-invested)!.Value,(rate+reserve)!.Value):null;
        Reply("ActiveRate",rate!=null && DecimalOf(Match(text,@"ACTIVE SHARED — funding ([+\-\d.]+) Ind/t"))==rate);
        Reply("UiGain",quote!=null && DecimalOf(Match(text,@"displayed gain ([+\-\d.]+) Ind"))==quote);
        if(shifted)Reply("Pause",w.Body.Contains("Shared Participation Paused Prior Head") &&
            w.Body.Contains("from `[0]` to `[1]`") && Row(1).Contains("Queued behind shared `[0]` — 0 Ind/t"));
        participations.Add(new{w.T,w.Seat,w.Round,w.Frame,City=id,Item=Safe(item),OwnersVerified=owners,
            ParticipantsBefore=a.List("ParticipatingSettlementGuids").Count(),
            ParticipantsAfter=b.List("ParticipatingSettlementGuids").Count(),PriorHeadPaused=shifted,
            IndustryPerTurn=rate,Reserve=reserve,ProjectGainPerTurn=income,UiDisplayedGain=quote,
            PresentationQueueFrame=ui.P("ConstructionQueueFrame").D(),ProjectCost=cost,ProjectInvested=invested,
            CappedStockAndRate=candidate,ArithmeticAgrees=candidate.HasValue && candidate==quote,
            DisplayedTurns=ui.P("RemainingProductionTurns").D(),ProjectTurns=b.P("NumberOfRemainingProductionTurns").D(),
            PauseDisplay=shifted && initial[0].S("Category")=="EmpireWideConstructionParticipation"
                ? ReadSharedPause(w,a,b) : null});
    }
}
