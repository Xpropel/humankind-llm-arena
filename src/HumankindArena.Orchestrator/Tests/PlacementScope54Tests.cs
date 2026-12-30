using System.Text.Json;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;
public static partial class ArchitectureUnitTests
{
    private static void RunPlacementScope54Tests(Action<string,Action> run)
    {
        int calls=0;
        LivePlayerAudit.PlacementEvidence Probe(string test="",bool explicitSite=true,int delta=0)
        {
            var v=ExplicitQueueView(35);
            v.Meta.BridgeVersion=ArenaRelease.Current;
            if(test=="reload")v.Meta.LoadId="other-load";
            if(test=="observer")v.Meta.WorldSeed=12;
            v.Map.ExploredHexTiles.Add(new(){TileIndex=78,Column=2,Row=1,TerritoryIndex=3,VisibilityState="LiveVisible"});
            var city=v.Settlements.Single();
            var choice=new LivePlayerAudit.PlacementChoice(0,791,"Quarter",
                explicitSite?1:null,explicitSite?1:null,test=="overbuild");
            calls=0;
            Task<DistrictPlacementPreviewResponseDto?> Read(int seat,DistrictPlacementPreviewRequestDto q,CancellationToken ct)
            {
                calls++;
                bool detail=q.BreakdownColumn.HasValue;
                Assert(seat==0 && q.Scope.Same(PlacementIdentity.For(v.Meta,city)) &&
                    q.SettlementGuid==791 && q.DistrictDefinitionName=="Quarter" &&
                    (!detail || q.BreakdownColumn==1 && q.BreakdownRow==1),"Scope or position drift.");
                var selected=new DistrictPlacementOptionDto{TileIndex=77,Column=1,Row=1,TerritoryIndex=3};
                var other=new DistrictPlacementOptionDto{TileIndex=78,Column=2,Row=1,TerritoryIndex=3,
                    BuildTimeExact=delta,Synergies=[new(){TileIndex=77,Direction="West",SynergyState="None"}]};
                if(detail)
                {
                    selected.BreakdownRequestStatus="Completed";
                    selected.BreakdownFailureFlags=test=="denied"?"InvalidPosition":"None";
                    if(test!="denied")
                    {
                        selected.HasExactEngineBreakdown=true;
                        selected.BreakdownDistrictGain=new(){Industry=test=="changed"?1:0};
                    }
                    if(test=="mutate-request")q.DistrictDefinitionName="Other";
                    if(test=="queue")city.ConstructionQueue[0].ConstructionId++;
                    if(test=="moved")selected.TileIndex=78;
                    if(test=="sibling-tooltip")other.BreakdownRequestStatus="Timeout";
                }
                return Task.FromResult<DistrictPlacementPreviewResponseDto?>(new(){
                    ViewerEmpireIndex=detail && test=="seat"?1:0,Scope=q.Scope,SettlementGuid=q.SettlementGuid,
                    DistrictDefinitionName=q.DistrictDefinitionName,RequestStatus=test=="missing-status"?null:"Completed",
                    Succeeded=true,BreakdownColumn=q.BreakdownColumn,BreakdownRow=q.BreakdownRow,
                    ResultFrame=detail?(test=="regress"?36:38):37,ValidTiles=[selected,other]});
            }
            return LivePlayerAudit.ObservePlacementAsync(v,choice,Read,default).GetAwaiter().GetResult();
        }
        run("Field54: one selected cell and the final candidate union stay separate",()=>
        {
            var one=Probe();
            Assert(calls==1 && one is {Status:"Completed",EvaluatedSites:2,Selected:{Origin:"ExplicitCoordinates",
                DiscoveryFrame:null,DiscoverySha256:null,TooltipConfirmed:true,TooltipFailureFlags:"None"}} &&
                one.Fields is {} union && union.Contains("DistrictPlacementOptionDto.BuildTimeExact") &&
                union.Contains("PlacementSynergyDto.Direction") &&
                !one.Selected.Fields.Contains("DistrictPlacementOptionDto.BuildTimeExact") &&
                !one.Selected.Fields.Contains("PlacementSynergyDto.Direction") &&
                one.Selected.Fields.Contains("FimsDto.Industry") && one.Selected.Fields.All(union.Contains),
                "A sibling supplied a selected field or a genuine zero was lost.");
            var a=one.Selected!;var other=Probe(delta:17);var changed=Probe("changed");var reload=Probe("reload");
            Assert(a.TargetSha256.Length==64 && a.ResultSha256.Length==64 &&
                a.ResultSha256==other.Selected!.ResultSha256 && changed.Selected!.ResultSha256!=a.ResultSha256 &&
                changed.SelectionSha256==one.SelectionSha256 && reload.Selected!.TargetSha256==a.TargetSha256 &&
                reload.SelectionSha256!=one.SelectionSha256 && reload.Selected.ResultSha256!=a.ResultSha256,
                "The same target was confused with a request, another candidate or a different load.");
            string json=JsonSerializer.Serialize(one);
            Assert(!json.Contains("Quarter") && !json.Contains("queue-check") && !json.Contains("sample") &&
                !json.Contains("West"),"Operator proof copied private data.");
        });

        run("Field54: automatic discovery is labelled and a declined tooltip does not certify a gain",()=>
        {
            var auto=Probe(explicitSite:false);
            Assert(calls==2 && auto is {ResultFrame:38,Selected:{Origin:"OperatorCandidate",DiscoveryFrame:37,
                DiscoverySha256.Length:64,TooltipConfirmed:true}} &&
                auto.Selected.DiscoverySha256!=auto.SelectionSha256,"The discovery became a human or model choice.");
            var denied=Probe("denied");
            Assert(calls==1 && denied is {TooltipStatus:"Completed",Selected:{TooltipConfirmed:false,
                    TooltipFailureFlags:"InvalidPosition"}} && !denied.Selected.Fields.Contains("FimsDto.Industry"),
                "A completed refusal became a successful tooltip.");
        });
        run("Field54: changed seats, queues and selections cannot emit a supplemental witness",()=>
        {
            foreach(string bad in new[]{"seat","mutate-request","queue","regress","moved","missing-status","sibling-tooltip"})
            {
                var result=Probe(bad,false);
                Assert(calls<=2 && result.Selected==null && result.Fields==null,"Invalid selection certified "+bad);
            }
            Assert(Probe("observer").Selected==null && calls==0 && Probe("overbuild").Selected==null && calls==0,
                "An observer or an absent overbuild made a request.");
        });
    }
}
