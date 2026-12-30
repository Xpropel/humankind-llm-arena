using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunHolySitePlayerTests(Action<string,Action> Run)
    {
        const string name="Extension_HolySite_Polytheism";
        static AvailableConstructionDto Card(int turns)=>new() {
            DefinitionName=name,Category="HolySite",IsHolySite=true,IsAvailable=true,IsPositionable=true,
            IsWondrous=false,IsArtificialWonder=false,IsSharedParticipation=false,IsEmpireWideConstruction=true,
            ProviderEmpireIndex=-1,ProductionCostExact=100,NumberOfProductionTurns=turns,ExactTurnsToBuild=turns,
            ValidPlacementTiles=[new(){TileIndex=77,TerritoryIndex=3,Column=1,Row=1}]};
        static EmpireCompleteHumanView Sample()
        {
            var v=ExplicitQueueView(79);
            v.Meta.BridgeVersion=ArenaRelease.Current;v.Meta.GameId="scope";v.Meta.LoadId="load";
            v.Meta.Turn=20;v.Meta.SeatObservationSequence=55;v.Meta.WorldWidth=76;v.Meta.WorldHeight=40;
            v.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch;v.Meta.IsAlive=true;
            v.Settlements[0].Status="City";
            v.Settlements[0].AvailableConstructions=[Card(1)];
            v.Settlements.Add(new(){SettlementGuid=1204,Status="City",AvailableConstructions=[Card(4)]});
            return v;
        }
        static ToolProcessOutcome Select(EmpireCompleteHumanView v,string target="project_cost:"+name,
            string tab="wonders",string? page=null,int seat=0,int turn=20)=>
            LiveEmpirePreviewPanel.ReadAsync(v,seat,turn,tab,target,page,(_,_,_)=>
                throw new InvalidOperationException("Holy site sent to an unrelated tooltip."),default).GetAwaiter().GetResult();

        Run("Holy site catalog reads one city price and duration per city before participation",()=>
        {
            var v=Sample();
            var all=Select(v);
            Assert(all.Succeeded && all.AuditedActions.Count==0 && all.Feedback.Contains("E0 T20 F79") &&
                all.Feedback.Contains("cityId=791 | CityCardCost=100 Industry | Available=true | CityCardTurns=1") &&
                all.Feedback.Contains("cityId=1204 | CityCardCost=100 Industry | Available=true | CityCardTurns=4") &&
                all.Feedback.Contains("map_city(") && !all.Feedback.Contains("Invested=") &&
                !all.Feedback.Contains("OwnProjectCost=") && !all.Feedback.Contains("ProductionTimer="),"Lost separate card prices.");
            var single=Select(v,"project_cost:"+name+":1204");
            Assert(single.Succeeded && !single.Feedback.Contains("cityId=791") && single.Feedback.Contains("CityCardTurns=4"),"City bleed.");
            Assert(!Select(v,page:"90").Succeeded && !Select(v,seat:2).Succeeded && !Select(v,turn:21).Succeeded,"Stale selection.");
            var card=v.Settlements[0].AvailableConstructions[0];
            card.ProductionCostExact=null;card.ProductionCost=100;card.ExactTurnsToBuild=2;
            string Read()=>Select(v,"project_cost:"+name+":791").Feedback;
            Assert(Read().Contains("CityCardCost=unknown") && Read().Contains("CityCardTurns=unknown"),"Legacy or conflicting time.");
            card.ProductionCostExact=0;card.NumberOfProductionTurns=card.ExactTurnsToBuild=0;
            Assert(Read().Contains("CityCardCost=0 Industry") && Read().Contains("CityCardTurns=0"),"Native zeros.");
            card.NumberOfProductionTurns=card.ExactTurnsToBuild=int.MaxValue;
            Assert(Read().Contains("CityCardTurns=unknown") && !Read().Contains("2147483647"),"Timer sentinel.");
            card.NumberOfProductionTurns=card.ExactTurnsToBuild=4;card.IsAvailable=false;
            Assert(Read().Contains("Available=false") && Read().Contains("CityCardTurns=unknown"),"Unavailable card timing.");
        });
        Run("Holy site quote rejects mismatched projects and never substitutes a foreign city",()=>
        {
            foreach(var change in new Action<AvailableConstructionDto>[]{
                a=>a.ProviderEmpireIndex=2,a=>a.IsWondrous=true,a=>a.IsArtificialWonder=true,
                a=>a.Category="NationalProject",a=>a.IsHolySite=null,a=>a.IsPositionable=null,
                a=>a.ProductionCostExact=-1,a=>a.IsEmpireWideConstruction=false,a=>a.IsSharedParticipation=true})
            {
                var v=Sample();
                change(v.Settlements[0].AvailableConstructions[0]);
                Assert(!Select(v).Succeeded,"Mixed category.");
            }
            foreach(var change in new Action<EmpireCompleteHumanView>[]{
                v=>v.Meta.SeatObservationSequence=0,v=>v.Meta.IsAlive=false,v=>v.Meta.CapturedAtUtc=default,
                v=>v.Meta.BridgeVersion="0.6.19",v=>v.Settlements.Add(v.Settlements[0]),
                v=>v.Settlements[0].AvailableConstructions.Add(Card(2)),
                v=>v.Settlements[0].ConstructionQueue.Add(new(){DefinitionName=name}),
                v=>v.WondersAndProjects.EmpireWideConstructions.Add(new(){DefinitionName=name,EmpireIndex=0,IsAllocated=false})})
            {
                var v=Sample();change(v);
                Assert(!Select(v).Succeeded,"Stale or ambiguous quote.");
            }
            var foreign=Sample();
            foreign.WondersAndProjects.EmpireWideConstructions.Add(new(){DefinitionName=name,EmpireIndex=2,IsAllocated=true,CostExact=899});
            Assert(!Select(foreign,"project_cost:"+name+":899").Succeeded && !Select(foreign).Feedback.Contains("899"),"Another seat's price.");
            foreign.Settlements[0].Status="Outpost";
            Assert(!Select(foreign,"project_cost:"+name+":791").Succeeded,"Wrong settlement type.");
        });
        Run("Holy site district refusal supplies only the own observed candidate and exact selector",()=>
        {
            const string xy="791:district_xy:"+name+":1,1";
            var v=Sample();
            var r=Select(v,xy,"cities");
            Assert(!r.Succeeded && r.ErrorCode=="EmpirePreviewOutOfScope" && r.AuditedActions.Count==0 &&
                r.Feedback.Contains("map_city(cityId=\"791\",previewItem=\""+name+"\",x=1,y=1)") &&
                r.Feedback.Contains("candidate") && r.Feedback.Contains("unconfirmed"),"No safe redirect.");
            foreach(string key in new[]{"791:district_fail:"+name+":77","791:district_xy:"+name+":1,2",
                "1204:district_xy:"+name+":1,1","791:district_xy:Hidden:1,1","954:district_xy:"+name+":1,1"})
                Assert(!Select(v,key,"cities").Feedback.Contains("map_city("),"Ambiguous hint.");
            foreach(var change in new Action<EmpireCompleteHumanView>[]{
                x=>x.Map.ExploredTerritories[0].OwnerEmpireIndex=1,
                x=>x.Map.ExploredTerritories[0].SettlementGuid=1204,
                x=>x.Settlements[0].ConstructionQueue[0].TargetTileIndex=77,
                x=>x.Settlements[0].AvailableConstructions[0].ValidPlacementTiles.Clear(),
                x=>x.Settlements[0].AvailableConstructions[0].ValidPlacementTiles.Add(new(){TileIndex=77,Column=1,Row=1,TerritoryIndex=3}),
                x=>x.Settlements[0].AvailableConstructions[0].ValidPlacementTiles[0].TerritoryIndex=4,
                x=>x.Settlements[0].AvailableConstructions[0].ProviderEmpireIndex=2,
                x=>x.Settlements[0].AvailableConstructions[0].IsAvailable=false,
                x=>x.Settlements[0].AvailableConstructions[0].IsHolySite=false})
            {
                var row=Sample();change(row);
                Assert(!Select(row,xy,"cities").Feedback.Contains("map_city("),"Unobserved or foreign location.");
            }
        });
        Run("Holy site placement retains kind and target across a second engine read",()=>
        {
            var v=Sample();
            var hex=v.Settlements[0].AvailableConstructions[0].ValidPlacementTiles.Single();
            var reply=new WonderPlacementPreviewDto{EmpireIndex=0,SettlementGuid=791,DefinitionName=name,
                Turn=20,LoadId=v.Meta.LoadId,RequestStatus="Completed",Succeeded=true,ResultFrame=82,
                ValidTileCount=1,ValidTileIndices=[77],ValidTiles=[hex],PerSettlement=[new(){SettlementGuid=791,ValidTileCount=1,ValidTileIndices=[77]}]};
            var read=InspectionAndMetaToolHandler.ReadNationalPlacement(v,0,20,"791",name,1,1,
                (_,q,_)=>Task.FromResult<WonderPlacementPreviewDto?>(reply),default).GetAwaiter().GetResult();
            string? Render()=>read?.WonderSite?.Format(v,read.Placement,1,1);
            Assert(Render()?.StartsWith("Holy site placement (1,1) | cityId=791 | E0 T20 | Input F79 | Engine F82")==true,
                "No validated holy site.");
            hex.BreakdownRequestStatus="Timeout";Assert(Render()==null,"Overwrote an explicit engine status.");
            hex.BreakdownRequestStatus=null;v.Settlements[0].AvailableConstructions[0].IsHolySite=null;
            Assert(Render()==null,"Stale identity.");
        });
    }
}
