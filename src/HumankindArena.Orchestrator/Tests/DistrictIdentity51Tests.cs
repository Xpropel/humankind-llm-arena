using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunDistrictIdentity51Tests(Action<string,Action> run)
    {
        const ulong own=101,quarter=201,foreign=999,other=998;
        const string definition="Extension_Base_Industry";
        const string props=EmpirePreviewChecks.DistrictPropertiesKind;
        const string walls=EmpirePreviewChecks.FortificationBreakdownKind;
        static EmpireCompleteHumanView Frame(int frame)
        {
            var view=Batch2BaseView(1);
            var m=view.Meta;m.GameId="district";m.LoadId="A";m.BridgeVersion=ArenaRelease.Current;
            m.EmpireIndex=1;m.WorldWidth=20;m.WorldHeight=10;m.WorldSeed=null;m.Turn=51;m.SandboxFrame=frame;m.IsAlive=true;
            view.Settlements=[new(){SettlementGuid=own,Status="City",MainTerritoryIndex=3,
                AttachedTerritoryIndices=[4],OwnDistrictsTotalCount=5,Districts=[
                    new(){DistrictGuid=quarter,DefinitionName=definition,DistrictType="Extension",TileIndex=44,Column=4,Row=2}]}];
            view.Map.HexTilesIncluded=true;
            view.Map.ExploredTerritories=[new(){TerritoryIndex=4,SettlementGuid=own,OwnerEmpireIndex=1},
                new(){TerritoryIndex=8,SettlementGuid=foreign,OwnerEmpireIndex=2}];
            view.Map.ExploredHexTiles=[
                new(){TileIndex=44,Column=4,Row=2,TerritoryIndex=4,VisibilityState="ExploredFogged"},
                new(){TileIndex=80,Column=0,Row=4,TerritoryIndex=8,VisibilityState="LiveVisible",
                    VisibleDistrictGuid=other,DistrictName="CityCenter"}];
            return view;
        }
        static NativeEmpireQueryRequest Request(string kind,ulong city=own,ulong target=quarter)=>new(){
            Kind=kind,Viewer=1,Turn=51,GameId="district",LoadId="A",SettlementGuid=city,DistrictGuid=target};
        static NativeEmpireQueryResponse Result(NativeEmpireQueryRequest q)=>new(){
            Selection=q,SandboxFrame=102,Succeeded=true,RequestStatus="Completed",
            FortificationBreakdown=q.Kind==walls?new(){SettlementGuid=q.SettlementGuid!.Value,
                DistrictGuid=q.DistrictGuid!.Value,SettlementFortificationExact=0,DistrictFortificationHealthRatioExact=1}:null,
            DistrictProperties=q.Kind==props?new(){SettlementGuid=q.SettlementGuid!.Value,DistrictGuid=q.DistrictGuid!.Value,
                DistrictDefinitionName=definition,TileIndex=44,Column=4,Row=2,StealthDetectionExact=0}:null};
        run("District51: an independent district count never authorizes a guessed ID or reads foreign modifiers",()=>
        {
            foreach(string kind in new[]{props,walls})
            {
                var v=Frame(101);
                bool Can(ulong id,ulong owner=own)=>EmpirePreviewChecks.CanQuery(v,Request(kind,owner,id));
                Assert(Can(quarter) && !Can(0) && !Can(other) && !Can(other,foreign) && !Can(8008),
                    "The own roster was replaced by a count, map visibility or another settlement.");
                v.Settlements[0].OwnDistrictsTotalCount=0;Assert(Can(quarter),"Count removed an observed district.");
                v.Settlements[0].OwnDistrictsTotalCount=null;Assert(Can(quarter),"Unknown count vetoed membership.");
                v.Settlements[0].Districts.Clear();v.Settlements[0].OwnDistrictsTotalCount=50;
                Assert(!Can(quarter),"An empty list authorized a private lookup.");
                v=Frame(101);v.Settlements.Add(new(){SettlementGuid=200,Districts=[new(){DistrictGuid=quarter}]});
                Assert(!Can(quarter),"District ID appeared in two owner rosters.");
                v=Frame(101);v.Settlements.Add(new(){SettlementGuid=own});Assert(!Can(quarter),"Duplicate settlement.");
                v=Frame(101);v.Settlements[0].Districts.Add(new(){DistrictGuid=882,TileIndex=44});
                Assert(!Can(quarter),"Two districts share the selected tile.");
                v=Frame(101);v.Meta.EmpireIndex=2;Assert(!Can(quarter),"Cross-seat request.");
            }
        });
        run("District51: occupied own territory survives fog but stale, duplicate or foreign bindings fail closed",()=>
        {
            foreach(string kind in new[]{props,walls})
            {
                var v=Frame(101);var q=Request(kind);
                bool Can()=>EmpirePreviewChecks.CanQuery(v,q);
                v.Map.ExploredHexTiles[0].VisibilityState="Detected";
                Assert(Can(),"Confirmed own member obscured by detection.");
                v.Map.ExploredHexTiles[0].VisibilityState="LiveVisible";
                v.Map.ExploredHexTiles[0].VisibleDistrictGuid=quarter;
                Assert(Can(),"A matching visible district was dropped.");
                v.Map.ExploredHexTiles[0].VisibleDistrictGuid=other;Assert(!Can(),"Conflicting visible identity.");
                v=Frame(101);v.Map.ExploredHexTiles[1].VisibleDistrictGuid=quarter;Assert(!Can(),"District on another tile.");
                v=Frame(101);v.Map.ExploredTerritories[0].OwnerEmpireIndex=2;Assert(!Can(),"Foreign territory.");
                v=Frame(101);v.Map.ExploredTerritories[0].SettlementGuid=555;Assert(!Can(),"Foreign city on land.");
                v=Frame(101);v.Settlements[0].AttachedTerritoryIndices.Clear();Assert(!Can(),"Detached territory.");
                v=Frame(101);v.Map.ExploredHexTiles[0].VisibilityState="GodOmniscient";Assert(!Can(),"Unknown vision.");
                v=Frame(101);v.Map.HexTilesIncluded=false;Assert(!Can(),"Incomplete map.");
                v=Frame(101);v.Map.ExploredHexTiles[0].Column++;Assert(!Can(),"Mismatched column.");
                v=Frame(101);v.UnavailableSections.Add("Domain4.Settlements");Assert(!Can(),"Incomplete settlement.");
            }
        });
        run("District51: revalidate the same district, site and current owner before exposing either response",()=>
        {
            foreach(string kind in new[]{props,walls})
            {
                var a=Frame(101);var b=Frame(102);var q=Request(kind);var reply=Result(q);
                bool Safe()=>EmpirePreviewChecks.SafeResponse(a,b,q,reply);
                Assert(Safe(),"A confirmed own read was discarded.");
                reply.RequestStatus="OutOfScope";Assert(!Safe(),"Non-completed payload accepted.");
                reply=Result(q);
                b.Settlements[0].Districts.Clear();Assert(!Safe(),"Returned membership ended.");
                b=Frame(102);b.Settlements[0].Districts[0].DefinitionName="Other";
                Assert(!Safe(),"A rebuilt district changed definitions.");
                b=Frame(102);b.Settlements[0].Districts[0].TileIndex=45;b.Settlements[0].Districts[0].Column=5;
                b.Map.ExploredHexTiles[0].TileIndex=45;b.Map.ExploredHexTiles[0].Column=5;
                Assert(EmpirePreviewChecks.CanQuery(b,q) && !Safe(),"Both frames are individually valid but the tile moved.");
                b=Frame(102);b.Meta.LoadId="B";Assert(!Safe(),"Cross-load reply.");
                b=Frame(102);b.Meta.BridgeVersion="0.6.17";Assert(!Safe(),"Cross-version reply.");
                b=Frame(102);q=Request(kind,own,other);reply=Result(q);Assert(!Safe(),"Foreign member got a second read.");
                b=Frame(102);q=Request(kind,foreign,other);reply=Result(q);Assert(!Safe(),"Visible foreign details.");
            }
            var x=Frame(101);var y=Frame(102);var req=Request(props);var data=Result(req);
            bool Valid()=>EmpirePreviewChecks.SafeResponse(x,y,req,data);
            data.DistrictProperties.TileIndex=80;Assert(!Valid(),"Foreign tile in own payload.");
            data=Result(req);data.DistrictProperties.Column++;Assert(!Valid(),"Mismatched payload coordinates.");
            data=Result(req);data.DistrictProperties.DistrictDefinitionName="Other";Assert(!Valid(),"Wrong definition.");
        });
        run("District51: invalid city selectors stop before dispatch and return no membership oracle",()=>
        {
            var v=Frame(101);int calls=0;
            Task<NativeEmpireQueryResponse?> Query(NativeEmpireQueryRequest req,EmpireCompleteHumanView _,CancellationToken ct)
            {calls++;return Task.FromResult<NativeEmpireQueryResponse?>(Result(req));}
            ToolProcessOutcome Read(string sel)=>LiveEmpirePreviewPanel.ReadAsync(v,1,51,"cities",sel,null,Query,
                CancellationToken.None).GetAwaiter().GetResult();
            foreach(string kind in new[]{"district_props","fortification"})
            {
                var a=Read("101:"+kind+":998");var b=Read("101:"+kind+":8008");var c=Read("999:"+kind+":998");
                Assert(calls==0 && !a.Succeeded && a.Feedback==b.Feedback && b.Feedback==c.Feedback &&
                    a.ErrorCode=="EmpirePreviewOutOfScope" && !a.Feedback.Contains("998"),
                    "A denied district was dispatched or returned distinguishable name/ownership evidence.");
            }
            Assert(Read("101:district_props:201").Succeeded && Read("101:fortification:201").Succeeded &&
                calls==2,"A confirmed own target could no longer use a native preview.");
        });
    }
}
