using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

// Compile in the isolated Orchestrator test assembly. No bridge, network, environment or files.
// Run(false) reproduces the pre-change behavior. Run(true) expects the R273 hint.
public static class R273TerritorySightTests
{
    private const string City = "{\"cityId\":\"Terr#5\"}";
    private const string Spot = "{\"x\":5,\"y\":2}";
    private static EmpireCompleteHumanView Read(int frame, long seq, bool center, bool district, bool army)
    {
        var v = new EmpireCompleteHumanView
        {
            Meta = new()
            {
                BridgeVersion="0.6.20", GameId="synthetic", LoadId="fixture", EmpireIndex=0, EmpireGuid=76,
                Turn=35, SandboxFrame=frame, SeatObservationSequence=seq, CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(seq),
                WorldWidth=10, WorldHeight=8, NumberOfMajorEmpires=4, IsAlive=true, FameLeaderboardEnabled=true,
                KnownFameStandings=[new(){EmpireIndex=0,IsSelf=true,IsAlive=true},new(){EmpireIndex=2,IsAlive=true,EmpireName="Other"}]
            },
            Diplomacy = new(){GrievanceViewerEmpireIndex=0},
            Map = new()
            {
                HexTilesIncluded=true, TotalWorldTiles=80, ExploredTileCount=2, VisibleTileCount=(center?1:0)+(district?1:0),
                ExploredTerritories=[new()
                {
                    TerritoryIndex=5,Name="Coast",Claimed=true,OwnerEmpireIndex=2,IsOwnedByCity=true,
                    SettlementGuid=center?9001UL:0UL,SettlementCenterTileIndex=center?24:-1,
                    SettlementName=center?"Aster":"",SettlementStatus=center?"City":""
                }],
                ExploredHexTiles=[
                    new(){TileIndex=24,Column=4,Row=2,TerritoryIndex=5,BorderDistance=-1,
                        VisibilityState=center?"LiveVisible":"ExploredFogged",DistrictName=center?"Extension_Base_CityCenter":"",
                        VisibleDistrictGuid=center?980UL:null,TerrainType="TerrainType_Prairie",MovementType="Ground",NodeFlags="Stoppable"},
                    new(){TileIndex=25,Column=5,Row=2,TerritoryIndex=5,BorderDistance=-1,
                        VisibilityState=district?"LiveVisible":"ExploredFogged",DistrictName=district?"Extension_Base_Military":"",
                        VisibleDistrictGuid=district?981UL:null,TerrainType="TerrainType_Prairie",MovementType="Ground",NodeFlags="Stoppable"}]
            }
        };
        if(army)
        {
            v.Military.VisibleForeignArmies.Add(new(){ArmyGuid=7123,OwnerEmpireIndex=2,TileIndex=25,Column=5,Row=2,TerritoryIndex=5});
            v.Map.ExploredHexTiles[1].VisibleArmyGuid=7123;
            v.Map.ExploredTerritories[0].VisibleArmyGuids.Add(7123);
        }
        ViewerArmyProjection.Refresh(v,0);
        return v;
    }

    private static ToolProcessOutcome Route(EmpireCompleteHumanView v,string name,string json,int seat=0,int turn=35)
    {
        var call=new LlmToolCall {Name=name,Id="offline",ArgumentsJson=json};
        if(!TurnToolCatalog.TryParseArguments(name,json,out var args))throw new InvalidOperationException("parse");
        return new InspectionAndMetaToolHandler().ExecuteAsync(new(turn,seat,new(),null!,null!,null!),
            call,TurnToolCatalog.AllSpecs[name],args,v,default).GetAwaiter().GetResult();
    }

    private static string Page(EmpireCompleteHumanView v,string name="map_city",string json=City)
    {
        PlayerViewBoundary.Check(v,0,"synthetic",35);
        var r=Route(v,name,json);
        if(!r.Succeeded || r.AuditedActions.Count!=0 || !ReferenceEquals(v,r.UpdatedView))
            throw new InvalidOperationException("map read contract");
        return EmpireTurnToolSession.FramePlayerPanel(new(){Name=name,Id="offline",ArgumentsJson=json},v,r.Feedback);
    }

    private static bool Rejected(EmpireCompleteHumanView v)
    {
        try {PlayerViewBoundary.Check(v,0,"synthetic",35);return false;}
        catch (InvalidDataException) {return true;}
    }

    public static int Run(bool patched=true)
    {
        int count=0;
        void Check(bool yes,string code)
        {
            if(!yes)throw new InvalidOperationException("R273/"+code);
            count++;
        }
        static bool NoCity(string text)=>!text.Contains("9001") && !text.Contains("Aster") && !text.Contains("targetCityId");
        var first=Read(50,41,true,true,true);
        string live=Page(first), liveHex=Page(first,"map_hex",Spot);
        Check(live.Contains("cityId=9001") && live.Contains("Main Plaza") && live.Contains("(4,2)"),"public-center");
        Check(live.Contains("targetCityId=\"9001\"") && live.Contains("targetX=<x>, targetY=<y>"),"selectors");
        Check(live.Contains("T35 E0 F50 SeatObsSeq=41")==patched,"seat-clock");
        Check(live.Contains("main borough only")==patched && live.Contains("If an army and district overlap")==patched,"ambiguity");
        Check(!live.Contains("7123") && !live.Contains("981"),"no-new-identifiers");
        Check(liveHex.Contains("targetDistrictId=981") && liveHex.Contains("ForeignArmy:7123"),"hex-selector-source");
        string choices=LiveMapDatabase.VisiblePreviewChoices(first,25);
        Check(choices.Contains("targetArmyId=\"7123\"") && choices.Contains("targetDistrictId=\"981\""),"explicit-target-choice");
        var two=InspectionAndMetaToolHandler.BuildBattlePreviewRequest(new(){{"targetCityId","9001"},{"targetDistrictId","981"}},first,7);
        Check(two.Request==null && two.ErrorCode=="AmbiguousTarget","no-automatic-choice");

        var same=Read(50,42,false,true,false);
        same.Military.OwnArmies.Add(new(){ArmyGuid=7001,OwnerEmpireIndex=0,TileIndex=25,Column=5,Row=2,TerritoryIndex=5});
        ViewerArmyProjection.Refresh(same,0);
        Check(same.Map.ExploredHexTiles[1].VisibleArmyGuid==0 && same.Military.OwnArmies.Single().TileIndex==25,"flagless-own");
        string partialPage=Page(same);
        Check(NoCity(partialPage) && partialPage.Contains("Empire #2"),"known-border");
        Check(partialPage.Contains("T35 E0 F50 SeatObsSeq=42")==patched && !partialPage.Contains("SeatObsSeq=41"),"same-frame-different-read");
        Check(partialPage.Contains("unoccupied district")!=patched && partialPage.Contains("does not prove the tile is empty")==patched,"no-vacancy");
        Check(LiveMapDatabase.VisiblePreviewChoices(same,25)=="","no-synthetic-flag");

        var fog=Read(51,43,false,false,true);
        Check(fog.Military.VisibleForeignArmies.Count==0 && fog.Map.ExploredHexTiles[1].VisibleArmyGuid==0,"old-contact-filtered");
        string later=Page(fog),fogHex=Page(fog,"map_hex",Spot);
        Check(NoCity(later) && later.Contains("Districts under fog are unknown") && !later.Contains("battle_preview"),"fog");
        Check(NoCity(fogHex) && !fogHex.Contains("7123") && !fogHex.Contains("targetDistrictId="),"fog-hex");
        var moved=new ArmyCompleteState {ArmyGuid=7001,OwnerEmpireIndex=0,TileIndex=26,Column=6,Row=2,TerritoryIndex=6};
        var orderCheck=InspectionAndMetaToolHandler.TryPreflightBattlePreview(fog,moved,
            new(){ArmyGuid=7001,TargetTileIndex=25});
        Check(orderCheck.IsBlocked && orderCheck.ErrorCode=="BattlePreviewNotVisible","no-tile-preflight-under-fog");
        var oldFlagCheck=InspectionAndMetaToolHandler.TryPreflightBattlePreview(fog,moved,
            new(){ArmyGuid=7001,TargetArmyGuid=7123});
        Check(oldFlagCheck.IsBlocked && oldFlagCheck.ErrorCode=="BattlePreviewNotVisible","no-marker-preflight-under-fog");
        var history=new List<LlmChatMessage>{new(){Role="tool",Name="map_city",ToolCallId="offline",Content=live}};
        EmpireTurnToolSession.SupersedeTacticalPanels(history,fog);
        Check(history.Single().Content==live && !live.Contains("F51"),"never-restamp-history");
        Check(later.Contains("T35 E0 F51 SeatObsSeq=43")==patched && !later.Contains("F50"),"fresh-separate-clock");
        var hidden=Route(fog,"map_city","{\"cityId\":\"9001\"}");
        Check(!hidden.Succeeded && hidden.ErrorCode=="InvalidCityOrTerritory" && NoCity(hidden.Feedback),"stale-id");
        fog.Map.ExploredHexTiles[1].VisibilityState="Detected";
        Check(NoCity(Page(fog)) && !Page(fog).Contains("battle_preview"),"detected");
        var stale=Read(51,44,false,false,false);
        stale.Map.ExploredHexTiles[1].VisibleArmyGuid=7123;
        Check(Rejected(stale),"invalid-flag");
        stale=Read(51,44,false,false,false);
        stale.Map.ExploredTerritories[0].SettlementGuid=9001;
        stale.Map.ExploredTerritories[0].SettlementCenterTileIndex=24;
        stale.Map.ExploredTerritories[0].SettlementName="Aster";
        Check(Rejected(stale),"invalid-center");

        var linked=Read(52,45,true,true,false);
        linked.Map.ExploredHexTiles[1].TerritoryIndex=6;
        linked.Map.ExploredTerritories.Add(new(){TerritoryIndex=6,Name="Annex",OwnerEmpireIndex=2,Claimed=true,
            IsOwnedByCity=true,SettlementGuid=9001,SettlementCenterTileIndex=24,SettlementName="Aster",SettlementStatus="City"});
        string attached=Page(linked,"map_city","{\"cityId\":\"Terr#6\"}");
        Check(attached.Contains("cityId=9001") && !attached.Contains("(4,2)"),"territory-only");
        Check(attached.Contains("no Main Plaza in current sight")!=patched,"outside-footprint");
        var missing=Read(52,46,true,true,false);
        missing.Meta.SeatObservationSequence=null;
        string unbound=Page(missing);
        Check(!unbound.Contains("SeatObsSeq=") && unbound.Contains("Incomplete map observation")==patched &&
            unbound.Contains("battle_preview")!=patched,"incomplete-clock");
        missing=Read(52,47,true,true,false);
        missing.UnavailableSections.Add("Military");
        Check(Route(missing,"map_city",City).Feedback.Contains("Incomplete map observation")==patched,"incomplete-section");
        Check(Route(first,"map_city",City,seat:1).ErrorCode=="MapUnavailable","wrong-seat");
        Check(Route(first,"map_city",City,turn:36).ErrorCode=="MapUnavailable","wrong-turn");
        var unknown=Read(53,48,false,true,false);
        unknown.Map.ExploredTerritories[0].OwnerEmpireIndex=null;
        string unknownPage=Page(unknown);
        Check(unknownPage.Contains("Unknown (claimed)") && !unknownPage.Contains("battle_preview") &&
            !unknownPage.Contains("Empire #2"),"unidentified-owner");
        var incomplete=Read(54,49,true,true,true);
        incomplete.Meta.LoadId="";
        Check(Route(incomplete,"map_city",City).Feedback.Contains("Incomplete map observation")==patched,"no-load");
        var old=Read(53,48,true,true,true);
        old.Meta.BridgeVersion="0.6.19";
        string legacy=Page(old);
        Check(legacy.Contains("Use the returned visible DefenderGuid") && !legacy.Contains("SeatObsSeq="),"legacy");
        Check(first.Map.ExploredHexTiles[1].VisibleArmyGuid==7123 && first.Meta.SeatObservationSequence==41,"no-mutation");
        return count;
    }
}
