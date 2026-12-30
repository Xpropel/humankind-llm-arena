using System.Reflection;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

// Uses the existing in-memory, two-city R277 fixture only. No controller,
// current time, data files or orders. The controls compile on the old host too.
public static class R280SharedClockTests
{
    private const string Marker="no finite project ETA";
    private const string Token="Demo_Participation";
    private static MethodInfo Method(Type type,string name)=>
        type.GetMethod(name,BindingFlags.Static|BindingFlags.NonPublic) ?? throw new MissingMethodException(name);

    private static EmpireCompleteHumanView Sample()
    {
        var v=(EmpireCompleteHumanView)Method(typeof(R277SharedTailTests),"Sample").Invoke(null,null)!;
        var p=Project(v);
        // Project UI has an explicit sentinel. An unavailable independent
        // project rate leaves the aggregate city-rate fallback positive.
        p.RawProductionTimer=int.MaxValue;
        p.NumberOfRemainingProductionTurns=p.RemainingTurns=null;
        p.ProductionGainPerTurnExact=null;p.ProductionGainPerTurn=null;
        return v;
    }
    private static EmpireWideConstructionDto Project(EmpireCompleteHumanView v)=>v.WondersAndProjects.EmpireWideConstructions[0];
    private static ConstructionQueueTiming Head(EmpireCompleteHumanView v,int n=1)=>
        ConstructionQueueTiming.For(v.Settlements[n].ConstructionQueue[0],v.Settlements[n],v);
    private static string Opening(EmpireCompleteHumanView v,int n)=>
        (string)Method(typeof(R277SharedTailTests),"Opening").Invoke(null,[v,v.Settlements[n]])!;
    private static string Catalog(EmpireCompleteHumanView v,int mode)
    {
        var p=Project(v);
        object?[] args=[v,Token,p.CostExact,p.InvestedExact,387.4m];
        if(mode!=2)args=[..args,mode==0];
        return (string)Method(typeof(EnginePanelInspector),mode==2?"FormatSharedCatalogEtaInline":"FormatSharedCatalogEtaTag")
            .Invoke(null,args)!;
    }

    public static int Run(bool patched=true)
    {
        int n=0;
        void Check(bool ok,string label)
        {
            if(!ok)throw new InvalidOperationException("R280SharedClock/"+label);
            n++;
        }
        var v=Sample();var own=v.Settlements[1];var p=Project(v);
        var head=Head(v);
        string oracle=PlayerProjectCostPanel.Read(v,p.DefinitionName,null)??"";
        Check(oracle.Contains("ProductionTimer=no finite ETA") && oracle.Contains("Invested=42.6"),"project source");
        Check(head.Rate==206.8m && head.ActiveCities==1 && !head.ProjectTimer &&
            head.Progress=="42.6/2800" && head.UiTurns==14 && !head.Blocked,"separate amounts and clocks");
        Check(patched?head.Turns==null && head.Duration=="?" && head.PooledTag().Contains(Marker) &&
            head.Observation==" | city UI 14t":head.Turns==14 && head.PooledTag()==" own-rate","single active member");
        string Open()=>Opening(v,1);
        string Receipt()=>EditableQueueToolHandler.FormatLiveCityQueueTimeline(own,v);
        string Panel()=>EnginePanelInspector.RenderCitiesPanelForPolicy(v,"2097","queue");
        string Map()=>LiveMapDatabase.ExecuteMapCity(v,"2097",null);
        string Preview()=>LiveMapDatabase.ExecuteMapCity(v,"2097",Token,true);
        Check(Open().Contains("City UI invested/cost 0/? Ind.") &&
            Open().Contains("Empire-wide progress. Count once per project."),"opening separates amounts");
        foreach(var body in new[]{Open(),Receipt(),Panel(),Map(),Preview()})
            Check(body.Contains(Marker)==patched && body.Contains("42.6/2800") &&
                !body.Contains("2147483647") && !body.Contains("DemoPrivate"),"same sentinel on city surfaces");
        Check(Receipt().Contains("shared project total 42.6/2800 Ind") &&
            Receipt().Contains("local participation UI 0/? Ind") &&
            Receipt().Contains(patched?"Cumul ~`?`t":"Cumul ~`14`t"),"receipt preserves local UI");
        Check(Preview().Contains("city UI 14t")==patched && Preview().Split(Marker,StringSplitOptions.None).Length==(patched?2:1),
            "single marker in queued preview");
        for(int i=0;i<3;i++)
            Check(patched?Catalog(v,i)==Marker:Catalog(v,i).Contains("~`8`t"),"catalog vs one city");
        var tail=ConstructionQueueTiming.For(v.Settlements[0].ConstructionQueue[1],v.Settlements[0],v);
        Check(tail.Turns==8 && tail.IsQueuedBehindHead && !tail.PooledTag().Contains(Marker),
            "tail remains a hypothetical city estimate");
        Check(p.RawProductionTimer==int.MaxValue && p.RemainingTurns==null && p.ProductionGainPerTurnExact==null &&
            own.ConstructionQueue[0].Presentation.ProductionInvestedExact==0m,"no view mutation");
        // Same pooled progress on two cities. The parent must still be counted once.
        var dual=Sample();var both=Project(dual);
        both.InvestedExact=2454.5m;both.Invested=both.InvestedResource=2454.5f;
        dual.Settlements[0].ConstructionQueue.Reverse();
        foreach(var c in dual.Settlements)
        {
            for(int j=0;j<c.ConstructionQueue.Count;j++)c.ConstructionQueue[j].QueueIndex=j;
            var q=c.ConstructionQueue[0];q.InvestedProductionExact=c.CurrentProductionInvested=2454.5m;
            q.InvestedProduction=2454.5f;q.Presentation.RemainingProductionTurns=1;q.TurnsRemainingEstimate=1;
            q.Presentation.MoneyAllowed=false;q.Presentation.MoneyAffordable=false;
        }
        for(int i=0;i<2;i++)
        {
            var t=Head(dual,i);var town=dual.Settlements[i];var q=town.ConstructionQueue[0];
            Check(t.Rate==594.2m && t.ActiveCities==2 && t.Progress=="2454.5/2800" &&
                (patched?t.Turns==null:t.Turns==1),"two active cities");
            Check(!BuyoutLedger.HasMoneyPrice(q,dual) && q.Presentation.ProductionInvestedExact==0m &&
                Opening(dual,i).Contains("City UI invested/cost 0/? Ind."),"no money quote manufactured");
        }
        string catalog=Opening(dual,1);
        Check(catalog.Contains("#### Selectable Build Catalog for ") && !catalog.Contains("Selectable Build Summary"),
            "short row keeps the same catalog layout");
        string live=EditableQueueToolHandler.FormatLiveCityQueueTimeline(dual.Settlements[0],dual);
        Check(live.Contains(patched?"Cumul ~`?`t":"Cumul ~`2`t") && !live.Contains("4909/2800") &&
            !live.Contains("Buyout=`"),"no cumulative false promise or duplicated cost");
        var button=Sample();var priced=button.Settlements[1].ConstructionQueue[0];
        priced.BuyoutMoneyExact=85;priced.BuyoutMoneyCost=85;
        Check(!BuyoutLedger.HasMoneyPrice(priced,button),"numeric amount on a forbidden channel");
        priced.Presentation.MoneyAllowed=true;priced.Presentation.MoneyAffordable=false;
        Check(BuyoutLedger.HasMoneyPrice(priced,button) && BuyoutLedger.MoneyAmount(priced)==85 &&
            priced.Presentation.MoneyAffordable==false && Head(button).PooledTag().Contains(Marker)==patched,
            "existing quote is independent from approval and project time");
        var changeUi=Sample();var displayed=changeUi.Settlements[1].ConstructionQueue[0];
        displayed.Presentation.RemainingProductionTurns=5;displayed.TurnsRemainingEstimate=5;
        Check(Head(changeUi).UiTurns==5 && (patched?Head(changeUi).Turns==null:Head(changeUi).Turns==14),
            "a local quote cannot supply the project timer");
        var normal=Sample();Project(normal).RawProductionTimer=null;
        Check(Head(normal).Turns==14 && Catalog(normal,0).Contains("~`8`t"),"missing clock is distinct");
        foreach(int timer in new[]{0,4})
        {
            var finite=Sample();var a=Project(finite);
            a.RawProductionTimer=a.RemainingTurns=a.NumberOfRemainingProductionTurns=timer;
            Check(Head(finite).ProjectTimer && Head(finite).Turns==timer &&
                !Head(finite).PooledTag().Contains(Marker) && !Catalog(finite,0).Contains(Marker),"finite including zero");
        }
        var frozen=Sample();Project(frozen).Status="Freezed";Project(frozen).IsFrozen=true;
        Check(Head(frozen).Turns==null && Head(frozen).Blocked && Catalog(frozen,0).Contains("FROZEN"),"frozen is separate");
        var stalled=Sample();Project(stalled).ProductionGainPerTurnExact=0m;Project(stalled).ProductionGainPerTurn=0;
        Check(Head(stalled).Rate==0 && Head(stalled).Turns==null && !Head(stalled).PooledTag().Contains(Marker),
            "no positive fallback to remove");
        var older=Sample();older.Meta.BridgeVersion="0.6.19";
        Check(Head(older).Turns==14 && Catalog(older,0).Contains("~`8`t"),"archived formatting");
        void NoClaim(Action<EmpireCompleteHumanView> mutate)
        {
            var x=Sample();mutate(x);
            Check(!Head(x).PooledTag().Contains(Marker),"insufficient identity");
        }
        NoClaim(x=>x.Meta.EmpireGuid=0);
        NoClaim(x=>x.Meta.LoadId="");
        NoClaim(x=>x.Meta.SeatObservationSequence=null);
        NoClaim(x=>x.Meta.CapturedAtUtc=default);
        NoClaim(x=>x.UnavailableSections.Add("D"));
        NoClaim(x=>Project(x).ParticipantsObserved=false);
        NoClaim(x=>Project(x).VisibleSiteOnly=true);
        NoClaim(x=>Project(x).EmpireIndex=1);
        NoClaim(x=>Project(x).Status="Finished");
        NoClaim(x=>Project(x).NumberOfRemainingProductionTurns=3);
        NoClaim(x=>x.Settlements[1].CurrentProductionInvested=0m);
        NoClaim(x=>x.Settlements[1].ConstructionQueue[0].InvestedProductionExact=0m);
        NoClaim(x=>x.WondersAndProjects.EmpireWideConstructions.Add(Project(x)));
        string old=Receipt();
        v.WondersAndProjects.EmpireWideConstructions.Add(new(){EmpireIndex=1,TileIndex=p.TileIndex,Status="InConstruction",
            DefinitionName="DemoPrivate",ParticipationDefinitionName=Token,RawProductionTimer=6});
        Check(Receipt()==old,"same-name foreign work has no effect");
        return n;
    }
}
