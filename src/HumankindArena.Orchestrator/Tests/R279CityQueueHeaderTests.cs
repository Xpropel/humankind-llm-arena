using System;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

// DTO-only. Both calls exercise the same public formatters. No game/server, no request or award.
public static class R279CityQueueHeaderTests
{
    private const string Notice = " (UI snapshot. Queue entry and project scope unverified.)";

    public static int Run(bool patched)
    {
        int count=0;
        void Check(bool ok,string name)
        {
            if(!ok)throw new InvalidOperationException("R279.city-header."+name);
            count++;
        }

        var city=new SettlementCompleteState{Status="City",SettlementGuid=301,Name="Twin",
            IsAbleToProduce=true,CurrentProductionInvested=32.125m,CurrentProductionStock=null,
            ObservedConstructionQueueLength=null,ConstructionQueue=[]};
        var view=new EmpireCompleteHumanView{
            Meta=new(){BridgeVersion="0.6.20",GameId="game",LoadId="test",IsAlive=true,Turn=60,
                EmpireIndex=0,EmpireGuid=101,NumberOfMajorEmpires=4,SandboxFrame=80,
                SeatObservationSequence=31,CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(5)},
            Economy=new(){FixedPointScale=1000},Settlements=[city]};
        string Stocks()=>ConstructionQueueTiming.ProductionStocks(city,view);
        string Index()=>EnginePanelInspector.SettlementIndex(view);
        const string Legacy="Reserve=`Unknown`, QueueHeadInvested=`32.125`";
        Check(Notice.Length<=57 && Stocks()==Legacy+(patched?Notice:""),"snapshot");
        string index=Index();
        Check(index.Contains(Legacy+(patched?Notice:""),StringComparison.Ordinal) &&
            index.Contains("Queue unavailable",StringComparison.Ordinal),"index-not-queue-proof");
        Check(ConstructionQueueTiming.ProductionStocks(city)==Legacy,"no-context");
        Check(!ConstructionQueueTiming.Empty(city,view) && QueueIdentity.For(view,301)==null &&
            EditableQueueToolHandler.FormatLiveCityQueueTimeline(city,view).EndsWith("unavailable",StringComparison.Ordinal),
            "cannot-select-or-confirm");
        Check(city.CurrentProductionInvested==32.125m && city.ObservedConstructionQueueLength==null &&
            city.ConstructionQueue.Count==0 && city.CurrentProductionStock==null,"presentation-only");
        city.CurrentProductionInvested=0m;
        Check(Stocks()=="Reserve=`Unknown`, QueueHeadInvested=`0`"+(patched?Notice:""),"observed-zero");
        city.CurrentProductionInvested=null;
        Check(Stocks()=="Reserve=`Unknown`, QueueHeadInvested=`Unknown`","missing");
        city.ObservedConstructionQueueLength=0;
        Check(Stocks().EndsWith("`none (queue empty)`",StringComparison.Ordinal) &&
            ConstructionQueueTiming.Empty(city,view),"observed-empty");
        city.ObservedConstructionQueueLength=null;
        city.CurrentProductionInvested=32.125m;
        view.Meta.BridgeVersion="0.6.19";
        Check(Stocks()==Legacy,"old-record");
        view.Meta.BridgeVersion="0.6.20";
        view.Meta.IsAlive=false;
        Check(Stocks()==Legacy,"inactive");
        view.Meta.IsAlive=true;
        view.Meta.EmpireGuid=0;Check(Stocks()==Legacy,"no-empire");view.Meta.EmpireGuid=101;
        view.Meta.SeatObservationSequence=null;Check(Stocks()==Legacy,"no-clock");view.Meta.SeatObservationSequence=31;
        view.UnavailableSections.Add("Domain4.Settlements");Check(Stocks()==Legacy,"incomplete");view.UnavailableSections.Clear();
        city.CurrentProductionStock=3f;
        Check(Stocks()=="Reserve=`3`, QueueHeadInvested=`32.125`","reserve-not-a-snapshot");
        city.CurrentProductionStock=null;
        view.Settlements=[new(){SettlementGuid=301,Status="City",Name=city.Name}];
        Check(Stocks()==Legacy,"detached");
        view.Settlements.Add(city);
        Check(Stocks()==Legacy,"duplicate");
        view.Settlements=[city];
        city.Status="Camp";
        Check(Stocks()==Legacy,"camp");
        city.Status="City";
        city.ObservedConstructionQueueLength=1;
        city.ConstructionQueue.Add(new(){ConstructionId=408,QueueIndex=0,DefinitionName="Ordinary",
            Category="ExtensionDistrict",TargetTileIndex=4,InvestedProductionExact=32.125m});
        Check(Stocks()==Legacy && QueueIdentity.For(view,301)!=null,"real-row");
        city.ConstructionQueue[0].Category="EmpireWideConstructionParticipation";
        Check(Stocks().Contains("shared project link unverified",StringComparison.Ordinal) &&
            !Stocks().Contains(Notice,StringComparison.Ordinal),"shared-original-guard");
        return count;
    }
}
