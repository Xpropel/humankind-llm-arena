using HumankindArena.CliHost;
using HumankindArena.Contracts;
using Sim = HumankindArena.Orchestrator.Tools.SimulationOrderToolHandler;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunRouteMarkerTests281(Action<string,Action> run)
    {
        const string roster="F20 | Own roster places army 7734 at (2,1)";
        const string uncertain="Occupancy is unconfirmed.";
        static EmpireCompleteHumanView Page(bool earlier=false)
        {
            var v=new EmpireCompleteHumanView();
            var m=v.Meta;
            m.EmpireIndex=1;m.EmpireGuid=12;m.IsAlive=true;m.NumberOfMajorEmpires=4;
            m.GameId="g";m.LoadId="l";m.Turn=7;m.BridgeVersion="0.6.20";m.WorldWidth=4;m.WorldHeight=3;
            m.SandboxFrame=earlier?17:20;m.SeatObservationSequence=earlier?3:4;
            m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(m.SandboxFrame);
            static ArmyCompleteState Army(ulong id,int tile,decimal ratio)=>new(){
                ArmyGuid=id,OwnerEmpireIndex=1,TileIndex=tile,Column=tile%4,Row=tile/4,TerritoryIndex=7,
                State="Idle",IsRetreating=false,IsLocked=false,IsAutoExplore=false,MovementSpeed=4,
                OwnCondition=new(){OwnRosterVerified=true,IsLockedByBattle=false,HasGoToAction=false,CanFurtherGoToAction=false},
                UnitsTotalCount=1,Units=[new(){UnitGuid=id+1,MovementRatio=(float)ratio,MovementRatioExact=ratio}]};
            var actor=Army(44,earlier?4:5,earlier?1m:.25m);
            v.Military.OwnArmies=[actor,Army(7734,6,0)];v.Military.OwnArmyCount=v.Military.OwnArmiesTotalCount=2;
            v.Map.HexTilesIncluded=true;v.Map.TotalWorldTiles=12;v.Map.ExploredTileCount=v.Map.VisibleTileCount=3;
            v.Map.ExploredTerritories=[new(){TerritoryIndex=7,OwnerEmpireIndex=1}];
            for(int i=4;i<=6;i++)v.Map.ExploredHexTiles.Add(new(){TileIndex=i,Column=i%4,Row=1,TerritoryIndex=7,
                NodeFlags="Stoppable",TerrainType="TerrainType_Grassland",VisibilityState="LiveVisible",
                VisibleArmyGuid=i==actor.TileIndex?44UL:0UL});
            v.Map.ExploredHexTiles[1].Neighbors.Add(new(){Direction="E",TileIndex=6,Column=2,Row=1});
            return v;
        }
        static GameActionCommandDto Move()=>new(){ActionId="a",ActionType="move_army",
            Parameters=new(){["armyGuid"]="44",["tileIndex"]="6",["maxTurns"]="2"}};
        static RoutePreviewResponseDto Reply()=>new(){ViewerEmpireIndex=1,Turn=7,LoadId="l",ArmyGuid=44,
            TargetTileIndex=6,OriginTileIndex=5,UnexploredBoundaryTileIndex=-1,TerrainOnly=true,
            Steps=[],StepTileIndices=[],Message="unpublished-contact"};
        static string Read(EmpireCompleteHumanView v,RoutePreviewResponseDto reply) =>
            LiveMapDatabase.FormatRoutePreview(v,v.Military.OwnArmies[0],2,1,reply);
        static bool Cautious(string s)=>s.Contains(roster) && s.Contains(uncertain) &&
            !s.Contains("occupied by own") && !s.Contains("army_transfer") && !s.Contains("unpublished-contact");

        run("R281 adjacent own position without a map marker agrees across route and map readings",()=>{
            var v=Page();var h=v.Map.ExploredHexTiles[2];
            var actor=v.Military.OwnArmies[0];var other=v.Military.OwnArmies[1];
            HumankindArena.PlayerScope.ViewerArmyProjection.Refresh(v,1);
            string Hex()=>LiveMapDatabase.ExecuteMapHex(v,2,1,null,null);
            Assert(Cautious(Hex()) && !Hex().Contains("OwnArmy:7734"),"R281 map gate");
            var r=Reply();var hiddenPath=Read(v,r);
            Assert(Cautious(hiddenPath) && hiddenPath.Contains("No order sent.") &&
                hiddenPath.Contains("The path result remains unknown."),"R281 withheld");
            r.TerrainOnly=false;r.RequestStatus="Completed";r.PathResultStatus=r.AStarResultStatus="Fail";
            r.EffectiveOptions=new(){MaxTurns=2,AcceptFriendlyAtDestination=true};
            Assert(Cautious(Read(v,r)) && Read(v,r).Contains("The failure cause is unconfirmed."),"R281 fail");
            r.Succeeded=true;r.PathResultStatus=r.AStarResultStatus="Success";r.TurnsRequired=r.TotalSteps=1;
            r.Steps=[new(){TileIndex=6,Column=2,Row=1,StepIndex=0,TurnIndex=1,IsExplored=true,TransitionFlags="None"}];
            r.StepTileIndices=[6];
            var q=new RoutePreviewRequestDto{ExpectedOriginTileIndex=5,ExpectedTurn=7,LoadId="l",
                TargetTileIndex=6,ArmyGuid=44,Options=new(){MaxTurns=2,AcceptFriendlyAtDestination=true}};
            const string args="""{"armyId":"44","x":2,"y":1,"maxTurns":2,"acceptFriendlyAtDestination":true}""";
            string success=Read(v,r);
            var path=RouteReading.Capture(v,q,r,args);
            var proof=ToolDeliveryProof.Capture(success,1,7,v,v,"map_route",args,path);
            Assert(Cautious(success) && success.Contains("affects pathfinding only") && success.Contains("Player path status Success.") &&
                path is {State:"Confirmed",Steps:[{Tile:6}]} && proof!=null && proof.Route==path &&
                proof.HasFullBody(success) && !proof.HasFullBody(success.Replace(uncertain,"The tile is vacant.")),
                "R281 changed the route result or failed to bind its rendered body");
            other.IsRetreating=true;
            Assert(Read(v,r)==success,"R281 the warning must not identify a cause");
            other.IsRetreating=false;
            Assert(actor.TileIndex==5 && other.TileIndex==6 && h.VisibleArmyGuid==0 && r.Succeeded,"R281 changed DTO");
            r.EffectiveOptions.AcceptFriendlyAtDestination=false;
            Assert(!Read(v,r).Contains(roster),"R281 unexpected destination hint");
            r.EffectiveOptions.AcceptFriendlyAtDestination=true;
            h.VisibleArmyGuid=7734;
            Assert(Hex().Contains("OwnArmy:7734") && Read(v,r).Contains("allowed pathfinding onto own armyId=7734") &&
                !Read(v,r).Contains(uncertain),"R281 verified marker");
            h.VisibleArmyGuid=0;r.LoadId="other";
            Assert(!Read(v,r).Contains("7734"),"R281 wrong load");
            r.LoadId="l";r.ViewerEmpireIndex=2;
            Assert(!Read(v,r).Contains("7734"),"R281 wrong viewer");
        });

        run("R281 path denial and stopped-short readback preserve distinct decisions",()=>{
            var v=Page();var cmd=Move();var h=v.Map.ExploredHexTiles[2];
            var denied=new GameActionResultDto{ActionId="a",ActionType="move_army",OrderResponse="PlayerPathUnavailable",
                OutcomeKind=OrderOutcomeKind.Failed,Succeeded=false,IsTimeout=false};
            string Detail()=>Sim.PathFailureDetail(cmd,denied,v);
            Assert(Cautious(Detail()) && Detail().Contains("No automatic retry."),"R281 unavailable path");
            denied.PathResultStatus="Fail";
            Assert(Cautious(Detail()) && Detail().Contains("before an order was posted") &&
                !denied.Succeeded && denied.PostOrderResponse==null,"R281 fail denial");
            denied.ActionId="b";
            Assert(!Detail().Contains("7734"),"R281 wrong action");denied.ActionId="a";
            h.DistrictName="Extension_Base_CityCenter";
            var ticket=new GameActionResultDto{ActionId="a",ActionType="move_army",OrderType="OrderGoTo",Succeeded=true,
                OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,OutcomeKind=OrderOutcomeKind.Applied};
            var firstStop=Sim.VerifySimulationStateDiffOutcome(1,cmd,ticket,Page(true),v);
            Assert(firstStop.Outcome==OrderOutcomeKind.Applied && firstStop.Feedback.Contains("stopped short") &&
                firstStop.Feedback.Contains(h.DistrictName) && Cautious(firstStop.Feedback),"R281 secondary observation");
            foreach(var state in new[]{"ExploredFogged","Detected"}){
                h.VisibilityState=state;
                var stopped=Sim.VerifySimulationStateDiffOutcome(1,cmd,ticket,Page(true),v);
                Assert(stopped.Outcome==OrderOutcomeKind.Applied && !stopped.Feedback.Contains("7734") &&
                    !stopped.Feedback.Contains(h.DistrictName) && !Read(v,Reply()).Contains("7734") &&
                    !Detail().Contains("7734"),"R281 outside live sight");
            }
        });

        run("R281 marker caution requires the original map_hex evidence",()=>{
            static bool Silent(Action<EmpireCompleteHumanView> change){
                var v=Page();change(v);
                return LiveMapDatabase.OwnRouteMarkerGap(v,6)==null && !Read(v,Reply()).Contains(uncertain);
            }
            Assert(Silent(v=>v.Meta.SeatObservationSequence=null) && Silent(v=>v.Meta.CapturedAtUtc=default) &&
                Silent(v=>v.Meta.BridgeVersion="0.6.19") && Silent(v=>v.UnavailableSections.Add("Military")),"R281 clock");
            Assert(Silent(v=>v.Military.OwnArmies[1].Units.Clear()) && Silent(v=>v.Military.OwnArmies[1].Column=3) &&
                Silent(v=>v.Military.OwnArmies[1].OwnerEmpireIndex=2) &&
                Silent(v=>v.Military.OwnArmies.Add(v.Military.OwnArmies[1])),"R281 roster");
            Assert(Silent(v=>v.Map.ExploredHexTiles.Add(v.Map.ExploredHexTiles[2])) &&
                Silent(v=>v.Map.ExploredHexTiles[2].VisibleArmyGuid=9999) &&
                Silent(v=>v.Map.ExploredHexTiles[2].Column=3),"R281 tile");
            Assert(Silent(v=>v.Military.VisibleForeignArmies.Add(new(){ArmyGuid=99331,TileIndex=6,Column=2,Row=1,
                OwnerEmpireIndex=2,IsInvisible=true})),"R281 conflicting roster");
            var adjacent=Page();
            adjacent.Map.ExploredHexTiles.Add(new(){TileIndex=1,Row=0,Column=1,VisibilityState="ExploredFogged"});
            adjacent.Map.ExploredHexTiles[1].Neighbors.Add(new(){TileIndex=1,Row=0,Column=1});
            adjacent.Military.VisibleForeignArmies.Add(new(){ArmyGuid=99331,OwnerEmpireIndex=2,TileIndex=1,Row=0,Column=1});
            var shown=Read(adjacent,Reply());
            Assert(Cautious(shown) && !shown.Contains("99331"),"R281 fogged neighbour");
        });
    }
}
