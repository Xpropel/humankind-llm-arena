using System.Globalization;
using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

internal static class R275WonderCardTests
{
    internal const string Item="Extension_ArtificialWonder_Era4_TestCard";
    internal const string Prefix="[Wonder card ";
    internal static void Check(bool value,string reason)
    {
        if(!value)throw new InvalidOperationException("Wonder card: "+reason);
    }

    internal static EmpireCompleteHumanView Fixture()
    {
        var v=new EmpireCompleteHumanView
        {
            Meta=new(){GameId="example-game",LoadId="example-load",BridgeVersion="0.6.20",Turn=26,
                EmpireIndex=1,EmpireGuid=18,NumberOfMajorEmpires=4,IsAlive=true,SandboxFrame=77,
                SeatObservationSequence=15,CapturedAtUtc=DateTimeOffset.UnixEpoch,WorldWidth=16,WorldHeight=10},
            Map=new(){TotalWorldTiles=160,HexTilesIncluded=true,ExploredTileCount=6,VisibleTileCount=6}
        };
        for(int i=1;i<=5;i++)
        {
            ulong id=200UL+(ulong)i;
            v.Settlements.Add(new(){SettlementGuid=id,Name="Example",Status="City",TileIndex=i,Column=i,Row=0,
                IsAbleToProduce=true,MainTerritoryIndex=i,AttachedTerritoryIndices=[i]});
            v.Map.ExploredTerritories.Add(new(){TerritoryIndex=i,OwnerEmpireIndex=1,SettlementGuid=id,Claimed=true,
                SettlementStatus="City",IsOwnedByCity=true,SettlementCenterTileIndex=i});
            v.Map.ExploredHexTiles.Add(new(){TileIndex=i,Column=i,Row=0,TerritoryIndex=i,VisibilityState="LiveVisible",
                TerrainType="TerrainType_Prairie",MovementType="Ground",NodeFlags="Stoppable"});
        }
        v.Map.ExploredHexTiles.Add(new(){TileIndex=17,Column=1,Row=1,TerritoryIndex=1,VisibilityState="LiveVisible",
            TerrainType="TerrainType_Prairie",MovementType="Ground",NodeFlags="Stoppable"});
        v.WondersAndProjects.ArtificialWonders.Add(new(){DefinitionName=Item,Status="Unclaimed",ClaimCheckKnown=true,
            CanClaimNow=false,ClaimFailureFlags="LockedByEra",SpecialEffectsText="Public example"});
        return v;
    }

    internal static ToolProcessOutcome Read(EmpireCompleteHumanView v,string id,int? page=null,
        bool compact=false,int seat=1,int turn=26,bool xy=false)
    {
        var values=new Dictionary<string,object>{{"cityId",id},{"previewItem",Item}};
        if(page.HasValue)values.Add("page",page.Value);
        if(compact)values.Add("compact",true);
        if(xy){values.Add("x",1);values.Add("y",1);}
        var json=JsonSerializer.Serialize(values);
        var call=new LlmToolCall{Name="map_city",Id="read",ArgumentsJson=json};
        if(!TurnToolCatalog.TryParseArguments(call.Name,json,out var args))throw new InvalidOperationException("read arguments");
        var result=new InspectionAndMetaToolHandler().ExecuteAsync(new(turn,seat,new(),null!,null!,null!),
            call,TurnToolCatalog.AllSpecs[call.Name],args,v,default).GetAwaiter().GetResult();
        Check(result.AuditedActions.Count==0 && ReferenceEquals(v,result.UpdatedView),"read-only contract");
        return result;
    }

    internal static void Run()
    {
        var v=Fixture();
        string? common=null;
        foreach(var city in v.Settlements)
        {
            string id=city.SettlementGuid.ToString(CultureInfo.InvariantCulture);
            var first=Read(v,id);
            string text=first.Feedback;
            Check(first.Succeeded && first.TargetKey==id && text.StartsWith(Prefix+"T26 E1 F77 O15 cityId="+id+"] "),
                "wrong clock or city");
            Check(text.Contains("Footprint coordinates describe the city.") && text.Contains("No wonder site verified.") &&
                text.Contains("view_panel(tab=\"wonders\")") && text.Contains("## 3-Tier Spatial Footprint") &&
                text.Contains("Claim flags · LockedByEra") && text.Contains("Public example") &&
                text.EndsWith("A city placement list requires your own claim.") &&
                !text.Contains("TotalValidHexes") && !text.Contains("example-load") && !text.Contains("example-game"),"scope");
            int at=text.IndexOf("### "+Item+" · Unclaimed",StringComparison.Ordinal);
            Check(at>0,"card heading");
            common??=text[at..];
            Check(text[at..]==common && Read(v,id,1).Feedback==text,"card or first page drift");
            var withoutClock=Fixture();
            withoutClock.Meta.SeatObservationSequence=null;
            Check(text[(text.IndexOf('\n')+1)..]==Read(withoutClock,id).Feedback,"first-page payload changed");
            foreach(int page in new[]{2,19,int.MaxValue})
            {
                var bad=Read(v,id,page);
                Check(!bad.Succeeded && bad.ErrorCode=="InvalidPage" && !bad.Feedback.Contains(Item) &&
                    !bad.Feedback.Contains("Footprint") && !bad.Feedback.Contains("Public example"),"replayed first page");
            }
        }
        var compact=Read(v,"201",1,true);
        Check(compact.Succeeded && compact.Feedback.StartsWith(Prefix) && !compact.Feedback.Contains("Footprint") &&
            compact.Feedback.Contains("Compact Placement Preview") && !Read(v,"201",2,true).Succeeded,"compact branch");
        Check(Read(v,"201",seat:2).ErrorCode=="MapUnavailable" && Read(v,"201",turn:27).ErrorCode=="MapUnavailable",
            "wrong player or turn");
        Check(!Read(v,"90001").Succeeded && !Read(v,"Terr#1").Feedback.Contains(Prefix),"missing city or alias");
        void Withhold(Action<EmpireCompleteHumanView,ArtificialWonderDto> alter)
        {
            var sample=Fixture();
            alter(sample,sample.WondersAndProjects.ArtificialWonders.Single());
            Check(!Read(sample,"201").Feedback.Contains(Prefix),"unbound advice");
        }
        Withhold((s,_)=>s.Meta.IsAlive=false);
        Withhold((s,_)=>s.Meta.LoadId="");
        Withhold((s,_)=>s.Meta.BridgeVersion="0.6.19");
        Withhold((s,_)=>s.UnavailableSections.Add("Domain8.Map"));
        Withhold((s,_)=>s.Settlements.Add(s.Settlements[0]));
        Withhold((s,c)=>s.WondersAndProjects.ArtificialWonders.Add(c));
        Withhold((_,c)=>c.ClaimCheckKnown=null);
        Withhold((_,c)=>c.IsClaimedByViewer=true);
        Withhold((_,c)=>c.ClaimedByEmpireIndex=2);
        Withhold((_,c)=>c.PlacementSettlementGuid=201);
        Withhold((_,c)=>c.Status="Unknown");
        Withhold((s,_)=>s.WondersAndProjects.EmpireWideConstructions.Add(new(){DefinitionName=Item,EmpireIndex=1,IsAllocated=true}));

        var card=v.WondersAndProjects.ArtificialWonders.Single();
        card.Status="Claimed";card.IsClaimedByViewer=true;card.ClaimerEmpireIndex=1;card.ClaimedByEmpireIndex=1;
        card.CanPlaceNow=true;card.PlacementCheckKnown=true;card.ClaimFailureFlags="None";
        var held=Read(v,"201");
        Check(held.Succeeded && !held.Feedback.Contains(Prefix) &&
            held.Feedback.EndsWith("No current placement list was verified for this city.") &&
            Read(v,"201",2).ErrorCode=="InvalidPage","claimed card without live sites");
        var owner=v.Settlements[0];
        var build=new AvailableConstructionDto{DefinitionName=Item,Category="ArtificialWonder",IsAvailable=true,
            IsPositionable=true,IsEmpireWideConstruction=true,IsArtificialWonder=true,ProviderEmpireIndex=-1,
            ValidPlacementTiles=[new(){TileIndex=1,Column=1,Row=0,TerritoryIndex=1},
                new(){TileIndex=17,Column=1,Row=1,TerritoryIndex=1}],ValidPlacementTilesTotalCount=2,
            ValidPlacementTilesTruncated=false,ValidPlacementTileOrder="EngineEvaluation"};
        owner.AvailableConstructions.Add(build);
        var live=new CityPlacement(201,PlacementIdentity.For(v.Meta,owner),build,null,null);
        string second=LiveMapDatabase.ExecuteMapCity(v,"201",Item,true,false,live,2,1);
        Check(second.Contains("Placement page 2/2") && second.Contains("(1,1)") &&
            !second.Contains(Prefix) && !second.Contains("No current placement list"),"real page two was suppressed");
    }
}
