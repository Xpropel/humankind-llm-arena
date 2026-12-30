using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void RosterLocationControls(Action<bool,string> check)
    {
        SiteGapControls(check);
        void Good(bool pass,string label)=>check(pass,"201."+label);
        var old=PatronExample().W;
        var raised=old with{
            Parameters=PE(old.Parameters,n=>n["investment"]="High"),
            Args=PE(old.Args,n=>n["level"]="High"),
            After=PE(old.After,n=>{
                var r=n["Diplomacy"]!["KnownMinorFactions"]![0]!;
                r["InfluenceInvestmentLevel"]=3;r["MyPatronageNet"]=8;r["MyPatronageNetExact"]=8;
                n["Economy"]!["InfluenceNet"]=246;n["Economy"]!["InfluenceNetExact"]=246;
            })};
        Good(PatronViews(raised) is {B.Influence:3,A.Influence:1,A.Stock:1041,B.Stock:1041,B.Rate:246},"higher-commitment");
        Good(PatronViews(old) is {B.Influence:2},"medium-maintained");
        Good(!PatronArguments(raised.Args,raised.Parameters,out _),"not-expired-medium");
        Good(PatronViews(raised with{Args=old.Args})==null,"old-level");
        Good(PatronViews(raised with{Parameters=old.Parameters})==null,"old-command");
        Good(PatronViews(raised with{After=old.After})==null,"wrong-after");
        Good(PatronViews(raised with{After=PE(raised.After,n=>n["Economy"]!["InfluenceNetExact"]=266)})==null,"old-net");
        Good(PatronViews(raised with{After=PE(raised.After,n=>{
            n["Economy"]!["InfluenceNet"]=266;n["Economy"]!["InfluenceNetExact"]=266;
        })})==null,"wrong-commitment");
        foreach(string field in new[]{"HighInfluencePatronageCost","InfluenceInvestmentTurnBegin","MyPatronageNetExact"})
            Good(PatronViews(raised with{After=PE(raised.After,n=>n["Diplomacy"]!["KnownMinorFactions"]![0]![field]=null)})==null,"missing-"+field);
        var a=PJ(new{cursor="Ransack",armyId="172",units="173",x=2,y=2,acceptConditions="None"});
        var p=PJ(new{cursor="Ransack",armyGuid="172",expectedOrigin="10",unitGuids="173",tileIndex="18",
            fromFrame="72",observedRoster="173",acceptConditions="None"});
        var tick=PJ(new{Succeeded=true,IsTimeout=false,ActionId="raid",ActionType="army_cursor_order",OrderType="OrderGoToAndRansack",
            PostOrderResponse="Valid",PostOrderResponseValue=1,OutcomeKind=1,OrderResponse="Valid",PathResultStatus="Success",
            EngineFailureFlags=Array.Empty<string>(),FailureCode=""});
        J View(bool after){
            int frame=after?92:72;
            var meta=new{GameId="board",LoadId="session",BridgeVersion="0.6.20",IsAlive=true,Turn=12,EmpireIndex=1,EmpireGuid=22,
                WorldWidth=8,WorldHeight=4,WorldWrap=true,WorldSeed=(int?)null,NumberOfMajorEmpires=4,SeatObservationSequence=frame,
                SandboxFrame=frame,CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(frame)};
            var army=new{ArmyGuid=172,OwnerEmpireIndex=1,TileIndex=after?18:10,Column=2,Row=after?2:1,State=after?"Ransacking":"Idle",
                OwnCondition=new{IsLockedByBattle=false,OwnRosterVerified=true,HasGoToAction=false},GoToDestinationTileIndex=(int?)null,
                UnitsTotalCount=1,Units=new[]{new{UnitGuid=173}}};
            var tile=new{TileIndex=18,Column=2,Row=2,TerritoryIndex=3,DistrictName="Camp_Test",VisibilityState="LiveVisible",
                VisibleDistrictGuid=200,VisibleArmyGuid=0};
            var op=new{ArmyGuid=172,TileIndex=18,Column=2,Row=2,ArmyEmpireIndex=1,InitialDuration=10,RemainingTurns=10,
                TurnCompleted=(int?)null,TargetType="District",TargetEmpireIndex=2,DistrictDefinitionName="Camp_Test",IsAdministrativeCenter=true};
            return PJ(new {Meta=meta,UnavailableSections=Array.Empty<string>(),Map=new{HexTilesIncluded=true,ExploredHexTiles=new[]{tile},
                ExploredTerritories=new[]{new{TerritoryIndex=3,OwnerEmpireIndex=2}}},
                Military=new{OwnArmies=new[]{army},VisibleForeignArmies=Array.Empty<object>(),
                    ActiveRansacks=after?new object[]{op}:Array.Empty<object>(),CompletedRansacks=Array.Empty<object>()}});
        }
        var w=new ActionWitness(12,1,0,1,92,"army_cursor_order","OrderGoToAndRansack",p,a,View(false),View(true),"",null){Primary=tick};
        Good(CursorChange(w) is {LocatedByOwnRoster:true,Army:"172",Tile:18},"coherent-raid");
        Good(CursorChange(w with{After=PE(w.After,n=>n["Map"]!["ExploredHexTiles"]![0]!["VisibleArmyGuid"]=172)})
            is {LocatedByOwnRoster:false},"visible-marker");
        void Bad(string label,Action<JsonNode> edit,bool before=false)=>Good(CursorChange(before?w with{Before=PE(w.Before,edit)}:
            w with{After=PE(w.After,edit)})==null,"raid-"+label);
        foreach(bool pre in new[]{true,false}){
            foreach(var k in new[]{"VisibleArmyGuid","VisibleDistrictGuid","TerritoryIndex","Column","Row","TileIndex"})
                Bad(k+"-"+pre,n=>n["Map"]!["ExploredHexTiles"]![0]![k]=null,pre);
            Bad("contradiction-"+pre,n=>n["Map"]!["ExploredHexTiles"]![0]!["VisibleArmyGuid"]=183,pre);
            Bad("hidden-"+pre,n=>n["Map"]!["ExploredHexTiles"]![0]!["VisibilityState"]="ExploredFogged",pre);
            Bad("pressure-"+pre,n=>n["Military"]!["OwnArmies"]![0]!["OwnCondition"]!["IsLockedByBattle"]=true,pre);
            Bad("rival-"+pre,n=>n["Military"]!["VisibleForeignArmies"]!.AsArray().Add(new JsonObject{{"TileIndex",18}}),pre);
            Bad("region-"+pre,n=>n["Map"]!["ExploredTerritories"]![0]!["OwnerEmpireIndex"]=3,pre);
        }
        foreach(var k in new[]{"ArmyGuid","TileIndex","ArmyEmpireIndex","InitialDuration","RemainingTurns",
            "TargetType","TargetEmpireIndex","DistrictDefinitionName","IsAdministrativeCenter"})
            Bad(k,n=>n["Military"]!["ActiveRansacks"]![0]!.AsObject().Remove(k));
        Bad("duplicate",n=>{var q=n["Military"]!["ActiveRansacks"]!.AsArray();q.Add(q[0]!.DeepClone());});
        Bad("duration",n=>n["Military"]!["ActiveRansacks"]![0]!["RemainingTurns"]=9);
        Bad("other-order",n=>n["Military"]!["OwnArmies"]![0]!["State"]="Idle");
        Bad("completion",n=>n["Military"]!["ActiveRansacks"]![0]!["TurnCompleted"]=12);
        Good(CursorChange(w with{Primary=PE(tick,n=>n["OutcomeKind"]=2)})==null,"unconfirmed");
    }
}
