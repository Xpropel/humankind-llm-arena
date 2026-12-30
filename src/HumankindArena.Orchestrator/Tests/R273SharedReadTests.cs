using System;
using System.Globalization;
using System.Linq;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

// Isolated test assembly only. No service, live bridge, replay or stored player view.
// Run(false) pins the released formatting. Run(true) checks the R273 candidate.
public static class R273SharedReadTests
{
    private const string Parent="Extension_ArtificialWonder_Era3_Example";
    private const string Part="Extension_ArtificialWonderParticipation_Era3_Example";
    private const string Kind="EmpireWideConstructionParticipation";
    private const string Local="Local UI invested/cost";
    private const string Stalled="0 Cities Actively Funding";
    private const string Join="How to Contribute Industry from";
    private const decimal Cost=1400m; // deliberately synthetic
    private static EmpireWideConstructionDto Project(EmpireCompleteHumanView v)=>v.WondersAndProjects.EmpireWideConstructions[0];
    private static ArtificialWonderDto Card(EmpireCompleteHumanView v)=>v.WondersAndProjects.ArtificialWonders[0];
    private static QueuedConstructionDto Row(EmpireCompleteHumanView v)=>v.Settlements[0].ConstructionQueue[0];
    private static EmpireCompleteHumanView Fixture(int count=1,int frame=189,int stamp=171,decimal total=395.2m)
    {
        var v=new EmpireCompleteHumanView
        {
            Meta=new()
            {
                Turn=frame<375?49:50,SandboxFrame=frame,SeatObservationSequence=frame+3L,
                BridgeVersion="0.6.20",GameId="fixture",LoadId="test",EmpireGuid=55,EmpireIndex=0,
                IsAlive=true,NumberOfMajorEmpires=4,WorldWidth=76,WorldHeight=42,
                CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(frame)
            },
            Map=new(){HexTilesIncluded=true,TotalWorldTiles=3192},
            Economy=new(){FixedPointScale=1000}
        };
        var p=new EmpireWideConstructionDto
        {
            DefinitionName=Parent,LocalizedName="Example",ParticipationDefinitionName=Part,
            IsAllocated=true,VisibleSiteOnly=false,IsArtificialWonder=true,IsFrozen=false,
            Status="InConstruction",EmpireIndex=0,TileIndex=2732,Cost=(float)Cost,CostExact=Cost,
            Invested=(float)total,InvestedResource=(float)total,InvestedExact=total,
            FailureFlags="None",RemainingTurns=3,ProductionGainPerTurn=100,ProductionGainPerTurnExact=100m,
            ParticipantsObserved=true
        };
        v.WondersAndProjects.EmpireWideConstructions.Add(p);
        v.WondersAndProjects.ArtificialWonders.Add(new()
        {
            DefinitionName=Parent,LocalizedName="Example",ParticipationDefinitionName=Part,
            Status="InConstruction",IsInConstruction=true,IsClaimedByViewer=true,IsBuilt=false,
            ClaimerEmpireIndex=0,ClaimedByEmpireIndex=0,CurrentEmpireIndex=0,EwcFailureFlags="None",
            BuiltTileIndex=2732,Column=72,Row=35,PlacementSettlementGuid=746,PlacementSettlementName="Same",
            EngineProductionCostExact=Cost,EngineProductionCost=(float)Cost,IsFrozen=false
        });
        ulong[] ids=[746,1025,2097,2701,2702];
        for(int i=0;i<count;i++)
        {
            ulong id=ids[i];
            p.ParticipatingSettlementGuids.Add(id);
            var city=new SettlementCompleteState
            {
                SettlementGuid=id,Name="Same",Status="City",CityFlags="None",IsAbleToProduce=true,
                MainTerritoryIndex=i+1,TileIndex=i+1,Column=i+1,Row=0,
                ObservedConstructionQueueLength=1,CurrentProductionInvested=total,CurrentProductionStock=15,
                Yields=new(){Industry=100}
            };
            city.ConstructionQueue.Add(new()
            {
                QueueIndex=0,ConstructionId=10000UL+id,DefinitionName=Part,LocalizedName="Participate",
                Category=Kind,TargetColumn=-1,TargetRow=-1,TargetTileIndex=-1,FailureFlags="None",
                ProductionCost=(float)Cost,ProductionCostExact=Cost,InvestedProduction=(float)total,InvestedProductionExact=total,
                Presentation=new(){ConstructionQueueFrame=stamp,ProductionInvestedExact=0m,ProductionCostExact=null,FailureFlags="None"}
            });
            v.Settlements.Add(city);
            v.Map.ExploredTerritories.Add(new(){TerritoryIndex=i+1,Claimed=true,IsOwnedByCity=true,OwnerEmpireIndex=0,
                SettlementGuid=id,SettlementCenterTileIndex=i+1,SettlementName="Same",SettlementStatus="City"});
            v.Map.ExploredHexTiles.Add(new(){Column=i+1,Row=0,TileIndex=i+1,TerritoryIndex=i+1,
                VisibilityState="LiveVisible",TerrainType="TerrainType_Prairie",MovementType="Ground"});
        }
        v.Map.ExploredHexTiles.Add(new(){Column=72,Row=35,TileIndex=2732,TerritoryIndex=1,
            VisibilityState="LiveVisible",TerrainType="TerrainType_Prairie",MovementType="Ground"});
        v.Map.ExploredTileCount=v.Map.VisibleTileCount=count+1;
        return v;
    }

    private static string Panel(EmpireCompleteHumanView v)=>EnginePanelInspector.InspectPanel(v,"wonders",null);
    private static string Map(EmpireCompleteHumanView v,string id="746")=>LiveMapDatabase.ExecuteMapCity(v,id,Parent,true);

    // Reproduce the actual tool selection and zero-network read. Separately call the
    // optional bridge lookup guards with throwing delegates to prove early return.
    private static string Route(EmpireCompleteHumanView v,string id)
    {
        int turn=v.Meta.Turn;
        var national=InspectionAndMetaToolHandler.ReadNationalPlacement(v,0,turn,id,Parent,null,null,
            (_,_,_)=>throw new InvalidOperationException("unexpected national read"),default).GetAwaiter().GetResult();
        var district=InspectionAndMetaToolHandler.TryHydrateLivePlacementPreviewAsync(v,0,turn,id,Parent,null,null,
            (_,_,_)=>throw new InvalidOperationException("unexpected district read"),
            _=>throw new InvalidOperationException("unexpected refresh"),default).GetAwaiter().GetResult();
        if(national!=null || district.Failure!=null || district.Placement!=null || !ReferenceEquals(v,district.View))
            throw new InvalidOperationException("placement guards");
        string json="{\"cityId\":\""+id+"\",\"previewItem\":\""+Parent+"\",\"compact\":true}";
        var call=new LlmToolCall{Name="map_city",Id="read",ArgumentsJson=json};
        if(!TurnToolCatalog.TryParseArguments("map_city",json,out var args))throw new InvalidOperationException("parse");
        var output=new InspectionAndMetaToolHandler().ExecuteAsync(new(turn,0,new(),null!,null!,null!),
            call,TurnToolCatalog.AllSpecs["map_city"],args,v,default).GetAwaiter().GetResult();
        if(!output.Succeeded || output.AuditedActions.Count!=0 || !ReferenceEquals(v,output.UpdatedView))
            throw new InvalidOperationException("read contract");
        return EmpireTurnToolSession.FramePlayerPanel(call,v,output.Feedback);
    }

    public static int Run(bool patched=true)
    {
        int n=0;
        void Check(bool ok,string code)
        {
            if(!ok)throw new InvalidOperationException("R273SharedRead/"+code);
            ++n;
        }
        static int Times(string text,string part)=>text.Split(part,StringSplitOptions.None).Length-1;
        foreach(var (frame,stamp,count,total) in new[]{
            (189,171,1,395.2m),(375,355,1,790.4m),(487,485,3,790.4m),(537,528,3,790.4m),(599,597,3,790.4m)})
        {
            var v=Fixture(count,frame,stamp,total);
            string panel=Panel(v), numerator=total.ToString("G29",CultureInfo.InvariantCulture);
            string progress=ConstructionDuration.ProjectProgress(Project(v));
            Check(panel.Contains(progress) && !panel.Contains(Stalled),"project progress "+frame);
            Check(Times(panel,Local)==(patched?1:0),"one aggregate "+frame);
            Check(panel.Contains("Cumulative city contributions unknown.")==patched,"contribution disclaimer "+frame);
            foreach(var c in v.Settlements)
            {
                string id=c.SettlementGuid.ToString(CultureInfo.InvariantCulture);
                string local="cityId="+id+" slot=0 0/? q="+stamp;
                string receipt=EditableQueueToolHandler.FormatLiveCityQueueTimeline(c,v);
                Check(receipt.Contains("shared project total "+numerator+"/1400 Ind") &&
                    receipt.Contains("local participation UI 0/? Ind"),"unchanged receipt "+frame+"/"+id);
                string page=Route(v,id);
                Check(page.Contains("Shared Progress") && page.Contains(progress) && !page.Contains(Join),"compact parent "+id);
                Check(page.Contains(local)==patched && panel.Contains(local)==patched,"same city stamp "+frame+"/"+id);
                Check(!patched || page.Contains("F"+frame+" O"+(frame+3)) && Times(page,"slot=0 0/?")==1,"frame and seat sequence");
                Check(LiveMapDatabase.ExecuteMapCity(v,id,Parent,false).Contains("City UI invested/cost 0/? Ind."),"full existing queue");
                Check(c.CurrentProductionInvested==total && c.CurrentProductionStock==15 && c.ConstructionQueue.Count==1 &&
                    c.ConstructionQueue[0].Presentation.ProductionInvestedExact==0m,"pure read");
            }
        }

        // Unknown is not empty. This path is reachable even if the city menu has no parent entry.
        var unknown=Fixture();
        Project(unknown).ParticipantsObserved=null;
        Project(unknown).ParticipatingSettlementGuids.Clear();
        string old=Route(unknown,"746");
        Check(old.Contains(Join)==!patched && old.Contains("746:queue")==patched,"unread participant list");
        Check(!old.Contains(Local) && !Panel(unknown).Contains(Local),"cannot assert absent member");
        Project(unknown).ParticipantsObserved=true;
        Check(Map(unknown).Contains(Join)==!patched && !Map(unknown).Contains(Local),"observed empty conflicts with queued row");

        var nonmember=Fixture(2);
        Project(nonmember).ParticipatingSettlementGuids.Remove(1025);
        var other=nonmember.Settlements[1];
        other.ConstructionQueue.Clear();other.ObservedConstructionQueueLength=0;
        other.CurrentProductionInvested=null;
        Check(Map(nonmember,"1025").Contains("1025:catalog")==patched,"unlisted city, no menu");
        other.AvailableConstructions.Add(new()
        {
            DefinitionName=Part,Category=Kind,IsSharedParticipation=true,IsPositionable=false,
            IsAvailable=true,ProviderEmpireIndex=-1,FailureFlags="None",FullFailureFlags="None"
        });
        string menu=Map(nonmember,"1025");
        Check(menu.Contains("Check participation in map_city")==patched && !menu.Contains(Local),"inspect qualified menu");
        other.AvailableConstructions[0].IsAvailable=false;
        Check(Map(nonmember,"1025").Contains("1025:catalog")==patched,"unavailable menu");

        // A failure/freeze is not a count. The old panel used either flag alone.
        var failure=Fixture();
        Project(failure).FailureFlags="Condition";
        Check(Panel(failure).Contains(Stalled)==!patched,"explicit flag, positive project rate");
        var frozen=Fixture();
        Project(frozen).Status="Freezed";
        Project(frozen).IsFrozen=Card(frozen).IsFrozen=true;
        Project(frozen).ProductionGainPerTurnExact=null;
        Project(frozen).ProductionGainPerTurn=null;
        Project(frozen).RemainingTurns=-2;
        Check(Panel(frozen).Contains(Stalled)==!patched && Panel(frozen).Contains("FROZEN"),"frozen no inferred count");
        Check(!EditableQueueToolHandler.FormatLiveCityQueueTimeline(frozen.Settlements[0],frozen).Contains("ACTIVE SHARED"),"frozen receipt");
        var idle=Fixture();
        idle.Settlements[0].ConstructionQueue.Clear();
        idle.Settlements[0].ObservedConstructionQueueLength=0;
        idle.Settlements[0].CurrentProductionInvested=null;
        Project(idle).ParticipatingSettlementGuids.Clear();
        Project(idle).ProductionGainPerTurnExact=0;
        Project(idle).ProductionGainPerTurn=0;
        Project(idle).RemainingTurns=null;
        Project(idle).FailureFlags="Condition";
        Check(Panel(idle).Contains(Stalled),"explicitly observed zero");
        Project(idle).ParticipantsObserved=null;
        Check(Panel(idle).Contains(Stalled)==!patched,"zero rate without roster");

        var legacy=Fixture();
        legacy.Meta.BridgeVersion="0.6.19";
        Project(legacy).ParticipantsObserved=null;
        Project(legacy).ParticipatingSettlementGuids.Clear();
        Check(!Panel(legacy).Contains(Local) && Map(legacy).Contains(Join),"legacy formatting untouched");

        var positive=Fixture();
        Row(positive).Presentation.ProductionInvestedExact=0.125m;
        Row(positive).Presentation.ProductionCostExact=7m;
        Row(positive).Presentation.ConstructionQueueFrame=190;
        Check(Map(positive).Contains("slot=0 0.125/7 q=190")==patched,"f plus one queue clock");
        Row(positive).Presentation.ProductionInvestedExact=0m;
        Row(positive).Presentation.ProductionCostExact=0m;
        Check(Map(positive).Contains("slot=0 0/0 q=190")==patched,"both explicitly zero");
        var mixed=Fixture(3);
        mixed.Settlements[1].ConstructionQueue[0].Presentation.ProductionInvestedExact=1.5m;
        mixed.Settlements[2].ConstructionQueue[0].Presentation.ConstructionQueueFrame=180;
        string mixedPanel=Panel(mixed);
        Check(mixedPanel.Contains("cityId=1025 slot=0 1.5/? q=171")==patched &&
            mixedPanel.Contains("cityId=2097 slot=0 0/? q=180")==patched,"different queue stamps stay separate");
        Check(!Map(mixed).Contains("1.5/?"),"no sibling UI in selected compact page");
        mixed.Settlements[2].ConstructionQueue[0].Presentation=null!;
        Check(!Panel(mixed).Contains(Local) && Map(mixed).Contains(Local)==patched,"partial aggregate withheld");
        var large=Fixture(5);
        Check(!Panel(large).Contains(Local) && Map(large).Contains(Local)==patched,"roster bound");
        var four=Panel(Fixture(4));
        Check(four.Contains(Local)==patched,"four members");
        if(patched)
        {
            int start=four.IndexOf(" | T49 E0 F189",StringComparison.Ordinal);
            const string ending=". Cumulative city contributions unknown.";
            int end=four.IndexOf(ending,StringComparison.Ordinal);
            Check(start>=0 && end>start && end+ending.Length-start<=320,"bounded addition");
        }

        var duplicated=Fixture();
        duplicated.WondersAndProjects.EmpireWideConstructions.Add(Project(duplicated));
        string pageTwo=LiveMapDatabase.ExecuteMapCity(duplicated,"746",Parent,true,false,null,2);
        Check(pageTwo.StartsWith("ERROR [InvalidPage]",StringComparison.Ordinal),"page guard precedes duplicate-parent note");
        Check(Map(duplicated).Contains("Shared project identity unconfirmed.")==patched,"duplicate parent at page one");

        // Suppression tests exercise the real formatters; absence is never treated as numeric zero.
        void Unknown(string code,Action<EmpireCompleteHumanView> edit)
        {
            var v=Fixture();
            edit(v);
            Check(!Panel(v).Contains(Local) && !Map(v).Contains(Local),code);
        }
        Unknown("no queue presentation",v=>Row(v).Presentation=null!);
        Unknown("no local investment",v=>Row(v).Presentation.ProductionInvestedExact=null);
        Unknown("negative local",v=>Row(v).Presentation.ProductionInvestedExact=-1);
        Unknown("fractional raw",v=>Row(v).Presentation.ProductionInvestedExact=0.0001m);
        Unknown("oversized cost",v=>Row(v).Presentation.ProductionCostExact=2147483.647m);
        Unknown("no stamp",v=>Row(v).Presentation.ConstructionQueueFrame=null);
        Unknown("future stamp",v=>Row(v).Presentation.ConstructionQueueFrame=191);
        Unknown("negative stamp",v=>Row(v).Presentation.ConstructionQueueFrame=-1);
        Unknown("no scale",v=>v.Economy.FixedPointScale=null);
        Unknown("wrong scale",v=>v.Economy.FixedPointScale=1);
        Unknown("unavailable section",v=>v.UnavailableSections.Add("Domain4.Settlements"));
        Unknown("empty load",v=>v.Meta.LoadId="");
        Unknown("missing sequence",v=>v.Meta.SeatObservationSequence=null);
        Unknown("zero empire",v=>v.Meta.EmpireGuid=0);
        Unknown("no capture",v=>v.Meta.CapturedAtUtc=default);
        Unknown("foreign project",v=>Project(v).EmpireIndex=1);
        Unknown("foreign site marker",v=>Project(v).VisibleSiteOnly=true);
        Unknown("foreign card",v=>Card(v).CurrentEmpireIndex=2);
        Unknown("wrong tile",v=>Card(v).BuiltTileIndex=2731);
        Unknown("wrong position",v=>Card(v).Row++);
        Unknown("opposite freeze",v=>Card(v).IsFrozen=true);
        Unknown("inconsistent parent UI",v=>Project(v).InvestedResource=0);
        Unknown("reused parent",v=>v.WondersAndProjects.EmpireWideConstructions.Add(Project(v)));
        Unknown("reused card",v=>v.WondersAndProjects.ArtificialWonders.Add(Card(v)));
        Unknown("missing allocation",v=>Project(v).IsAllocated=false);
        Unknown("duplicate participant",v=>Project(v).ParticipatingSettlementGuids.Add(746));
        Unknown("unlisted participant",v=>Project(v).ParticipatingSettlementGuids.Add(445));
        Unknown("missing row id",v=>Row(v).ConstructionId=0);
        Unknown("moved slot",v=>Row(v).QueueIndex=1);
        Unknown("changed category",v=>Row(v).Category="ExtensionDistrict");
        Unknown("map row",v=>Row(v).TargetTileIndex=2732);
        Unknown("wrong queue length",v=>v.Settlements[0].ObservedConstructionQueueLength=2);
        Unknown("conflicting parent",v=>Row(v).InvestedProductionExact=0);
        Unknown("conflicting cost",v=>Row(v).ProductionCostExact=0);
        Unknown("conflicting head",v=>v.Settlements[0].CurrentProductionInvested=0);
        Unknown("multiple queue links",v=>{
            v.Settlements[0].ConstructionQueue.Add(new(){QueueIndex=1,ConstructionId=981,Category=Kind,
                DefinitionName=Part,TargetTileIndex=-1,TargetColumn=-1,TargetRow=-1});
            v.Settlements[0].ObservedConstructionQueueLength=2;
        });
        return n;
    }
}
