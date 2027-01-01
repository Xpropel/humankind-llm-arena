using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunMapRouteObservationTests(Action<string, Action> Run)
    {
        RouteScope11Tests(Run);
        RunRouteUnits11Tests(Run);
        RunRouteMarkerTests281(Run);
        RunWakeReadOnly283(Run);
        RunJoinReading310Tests(Run);
        Run("SR37 map_route identifies the current own destination without reissuing a move",()=>{
            var v=TacticalView(1);var m=v.Meta;m.EmpireIndex=1;m.IsAlive=true;m.Turn=25;m.SandboxFrame=1146;
            m.SeatObservationSequence=50;m.GameId="scope";m.LoadId="load";m.WorldSeed=null;m.BridgeVersion="0.6.20";
            m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddMinutes(10);m.WorldWidth=76;m.WorldHeight=43;
            var a=new ArmyCompleteState{OwnerEmpireIndex=1,ArmyGuid=1699,TileIndex=1166,Column=26,Row=15,
                IsLocked=false,IsAutoExplore=false,State="Idle",MovementSpeed=4,GoToDestinationTileIndex=1165,
                UnitsTotalCount=1,Units=[new(){UnitGuid=1001,MovementRatio=.25f,MovementRatioExact=.25m}],
                OwnCondition=new(){OwnRosterVerified=true,HasGoToAction=true,IsLockedByBattle=false,CanFurtherGoToAction=false}};
            v.Military.OwnArmies=[a];v.Military.VisibleForeignArmies=[];v.Map.HexTilesIncluded=true;
            v.Map.ExploredHexTiles=[new(){TileIndex=1166,Column=26,Row=15,VisibilityState="LiveVisible",VisibleArmyGuid=1699},
                new(){TileIndex=1165,Column=25,Row=15,VisibilityState="LiveVisible"}];
            var q=new RoutePreviewRequestDto{ArmyGuid=1699,ExpectedOriginTileIndex=1166,TargetTileIndex=1165,
                LoadId="load",ExpectedTurn=25,Options=new(){MaxTurns=2}};
            var r=new RoutePreviewResponseDto{ViewerEmpireIndex=1,Turn=25,LoadId="load",OriginTileIndex=1166,
                TargetTileIndex=1165,ArmyGuid=1699,EffectiveOptions=new(){MaxTurns=2},Succeeded=true,
                RequestStatus="Completed",PathResultStatus="Success",AStarResultStatus="Success",TurnsRequired=2,
                TotalSteps=1,StepTileIndices=[1165],Steps=[new(){IsExplored=true,TileIndex=1165,Column=25,
                    Row=15,StepIndex=0,TurnIndex=2,TransitionFlags="None",TransitionCost=.5m,TransitionCostRaw=500}]};
            const string args="""{"armyId":"1699","x":25,"y":15,"maxTurns":2}""";
            string text=LiveMapDatabase.FormatRoutePreview(v,a,25,15,r);
            var path=RouteReading.Capture(v,q,r,args)!;
            string Show()=>path.ActiveDestination(v,q,args,text);
            var shown=Show();
            Assert(shown.StartsWith(text) && shown.Contains("At input F1146 army 1699") && shown.Contains("(25,15)") &&
                shown.Contains("Arrival is unconfirmed.") && shown.Contains("Do not repeat move_army") &&
                path.ActiveDestination(v,q,args,shown)==shown,"active destination notice missing or repeated");
            var proof=ToolDeliveryProof.Capture(shown,1,25,v,v,"map_route",args,path);
            Assert(proof?.HasFullBody(shown)==true && proof.Route==path && !proof.HasFullBody(text),"modified body not bound");
            a.GoToDestinationTileIndex=1164;Assert(Show()==text,"another target");a.GoToDestinationTileIndex=1165;
            a.OwnCondition.HasGoToAction=false;Assert(Show()==text,"cancelled order");a.OwnCondition.HasGoToAction=true;
            v.Map.ExploredHexTiles[0].VisibleArmyGuid=0;Assert(Show()==text,"missing marker");v.Map.ExploredHexTiles[0].VisibleArmyGuid=1699;
            m.SandboxFrame++;Assert(Show()==text,"stale receipt");m.SandboxFrame--;
            m.LoadId="other";Assert(Show()==text,"different load");m.LoadId="load";
            a.OwnerEmpireIndex=2;Assert(Show()==text,"wrong seat");a.OwnerEmpireIndex=1;
            v.Map.ExploredHexTiles[1].VisibilityState="ExploredFogged";Assert(Show()==text,"hidden destination");
        });
        Run("SR37 terrain-only route offers a read-only range for the same army and horizon",()=>{
            var v=TacticalView(2);var m=v.Meta;m.Turn=16;m.SandboxFrame=301;m.GameId="game";m.LoadId="load";
            m.IsAlive=true;m.WorldSeed=null;m.SeatObservationSequence=90;m.CapturedAtUtc=DateTimeOffset.UtcNow;m.BridgeVersion="0.6.20";
            var army=new ArmyCompleteState{OwnerEmpireIndex=2,ArmyGuid=1266,Column=0,Row=0,TileIndex=0,MovementSpeed=6,
                UnitsTotalCount=1,Units=[new(){UnitGuid=1265,MovementRatioExact=1,MovementRatio=1}]};
            v.Military.OwnArmies=[army];v.Military.VisibleForeignArmies.Clear();m.WorldWidth=4;m.WorldHeight=4;
            v.Map.HexTilesIncluded=true;v.Map.ExploredHexTiles=[
                new(){Column=0,Row=0,TileIndex=0,VisibilityState="LiveVisible",VisibleArmyGuid=1266},
                new(){Column=2,Row=0,TileIndex=2,VisibilityState="ExploredFogged",TerrainType="TerrainType_RockyField"}];
            var q=new RoutePreviewRequestDto{ArmyGuid=1266,ExpectedOriginTileIndex=0,TargetTileIndex=2,ExpectedTurn=16,
                LoadId="load",Options=new(){MaxTurns=4}};
            var r=new RoutePreviewResponseDto{ViewerEmpireIndex=2,ArmyGuid=1266,OriginTileIndex=0,Turn=16,LoadId="load",
                TerrainOnly=true,TargetTileIndex=2,Message="PrivateRoad"};
            const string args="{\"armyId\":\"1266\",\"maxTurns\":4,\"x\":2,\"y\":0}";
            string body=LiveMapDatabase.FormatRoutePreview(v,army,2,0,r);
            string Hint()=>RouteReading.RangeHint(v,q,r,args,body);
            string result=Hint();
            Assert(result.StartsWith(body) && result.Contains("range:1266:4") && !result.Contains("PrivateRoad") &&
                RouteReading.Capture(v,q,r,args)==null,"fog "+result);
            q.Options.MaxTurns=2;Assert(Hint()==body,"horizon");q.Options.MaxTurns=4;
            r.LoadId="another";Assert(Hint()==body,"load");r.LoadId="load";
            v.Map.ExploredHexTiles[0].VisibleArmyGuid=0;Assert(Hint()==body,"origin marker");
            v.Map.ExploredHexTiles[0].VisibleArmyGuid=1266;v.Map.ExploredHexTiles[1].VisibilityState="LiveVisible";
            body=LiveMapDatabase.FormatRoutePreview(v,army,2,0,r);
            Assert(Hint().Contains("range:1266:4"),"visible "+body);
            r.RequestStatus="Timeout";Assert(Hint()==body,"transport");
        });
        Run("R291 map_hex distinguishes a stop flag and river flow from a route verdict",()=>{
            var v=TacticalView(2);var m=v.Meta;
            m.BridgeVersion="0.6.20";m.IsAlive=true;m.WorldSeed=null;m.SeatObservationSequence=7;
            m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddMinutes(1);
            var army=new ArmyCompleteState{OwnerEmpireIndex=2,ArmyGuid=16,TileIndex=0,Column=0,Row=0,
                MovementSpeed=4,UnitsTotalCount=1,Units=[new(){UnitGuid=17,MovementRatio=1}]};
            v.Military.OwnArmies=[army];v.Military.VisibleForeignArmies.Clear();v.Military.ActiveBattles.Clear();
            var source=v.Map.ExploredHexTiles[0];var dest=v.Map.ExploredHexTiles[1];
            source.VisibleArmyGuid=16;source.NodeFlags="Stoppable";source.HasRiver=true;
            source.Neighbors=[new(){Direction="East",TileIndex=1,Column=1,Row=0,FlowsToNeighbour=true}];
            dest.Neighbors=[new(){Direction="West",TileIndex=0,Column=0,Row=0}];dest.NodeFlags="CanGoThrough";
            string Panel()=>LiveMapDatabase.ExecuteMapHex(v,null,null,16,null,1);
            const string hint="view_panel(tab=\"military\", targetId=\"range:16:1\")";
            string text=Panel();
            Assert(text.Contains("East:(1,0)[DOWNSTREAM]") && text.Contains("West:(0,0)[UPSTREAM]") &&
                text.Contains("Flow alone cannot confirm a crossing.") && text.Contains("map_route steps for EnteringRiver") &&
                text.Contains("Stop unconfirmed") && !text.Contains("IMPASSABLE") &&
                text.Split(hint).Length==2 && !text.Contains("move_army("),"A map flag became a movement verdict.");
            dest.NodeFlags=null;
            Assert(Panel().Contains("Stop unconfirmed") && !Panel().Contains("IMPASSABLE"),"Missing stop flag.");
            dest.NodeFlags="Stoppable";Assert(!Panel().Contains("Stop unconfirmed"),"Explicit stop flag lost.");
            Assert(!LiveMapDatabase.ExecuteMapHex(v,1,0,null,null).Contains(hint),"Coordinates inherited an army.");
            m.SeatObservationSequence=null;Assert(!Panel().Contains(hint),"Missing input clock.");m.SeatObservationSequence=7;
            army.UnitsTotalCount=2;Assert(!Panel().Contains(hint),"Incomplete roster.");army.UnitsTotalCount=1;
            source.VisibleArmyGuid=0;Assert(!Panel().Contains(hint),"Missing own marker.");source.VisibleArmyGuid=16;
            army.OwnerEmpireIndex=1;v.Military.OwnArmies.Clear();v.Military.VisibleForeignArmies=[army];
            Assert(!Panel().Contains(hint),"A foreign center received an own-army range.");
        });
        Run("R291 detected terrain keeps fog and offers the same scoped read without a path",()=>{
            var v=TacticalView(2);var m=v.Meta;
            m.BridgeVersion="0.6.20";m.IsAlive=true;m.WorldSeed=null;m.SeatObservationSequence=8;
            m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddMinutes(2);
            var a=new ArmyCompleteState{OwnerEmpireIndex=2,ArmyGuid=16,TileIndex=0,Column=0,Row=0,
                MovementSpeed=4,UnitsTotalCount=1,Units=[new(){UnitGuid=17,MovementRatio=1}]};
            v.Military.OwnArmies=[a];v.Military.VisibleForeignArmies.Clear();v.Military.ActiveBattles.Clear();
            v.Map.ExploredHexTiles[0].VisibleArmyGuid=16;
            var tile=v.Map.ExploredHexTiles[3];tile.TerrainType="TerrainType_Grassland";
            var q=new RoutePreviewRequestDto{ArmyGuid=16,ExpectedOriginTileIndex=0,TargetTileIndex=3,ExpectedTurn=m.Turn,
                LoadId=m.LoadId,Options=new(){MaxTurns=2}};
            var r=new RoutePreviewResponseDto{ViewerEmpireIndex=2,ArmyGuid=16,OriginTileIndex=0,Turn=m.Turn,LoadId=m.LoadId,
                TerrainOnly=true,TargetTileIndex=3,Message="hidden diagnostic"};
            const string args="""{"armyId":"16","x":3,"y":0,"maxTurns":2}""";
            string Show(bool wake)=>RouteReading.RangeHint(v,q,r,args,LiveMapDatabase.FormatRouteRead(v,a,3,0,r,wake));
            string fog=Show(false),wakeFog=Show(true);
            tile.VisibilityState="Detected";
            Assert(Show(false)==fog && Show(true)==wakeFog && !wakeFog.Contains("move_army") &&
                wakeFog.Contains("outside live sight") && wakeFog.Contains("range:16:2") &&
                !wakeFog.Contains("hidden diagnostic") && !wakeFog.Contains("Player path status") &&
                RouteReading.Capture(v,q,r,args)==null,"Detection changed fog into a route or a movement order.");
            tile.DistrictName="private";tile.NodeFlags="private";tile.MovementCost=234;
            Assert(Show(true)==wakeFog,"Hidden improvements changed read-only guidance.");
            r.LoadId="other";Assert(!Show(true).Contains("range:16"),"Cross-load hint.");r.LoadId=m.LoadId;
            r.ViewerEmpireIndex=1;Assert(!Show(true).Contains("range:16"),"Cross-seat hint.");r.ViewerEmpireIndex=2;
            tile.VisibilityState="LiveVisible";tile.DistrictName="";tile.NodeFlags="Stoppable";tile.MovementCost=1;
            Assert(Show(true).Contains("No confirmable LiveVisible route") && Show(true).Contains("range:16:2") &&
                RouteReading.Capture(v,q,r,args) is {State:"NoDisclosedPath",Steps.Length:0},"Visible endpoints inferred a path.");
            v.Map.ExploredHexTiles.Remove(tile);
            Assert(!Show(true).Contains("Grassland") && !Show(true).Contains("range:16"),"Unexplored terrain disclosed.");
        });
        Run("SR37 own roster without a tile marker does not create an army pin or a free destination",()=>{
            var v=TacticalView(2);var m=v.Meta;
            m.IsAlive=true;m.WorldSeed=null;m.GameId="g";m.LoadId="l";m.SeatObservationSequence=14;m.Turn=147;
            m.CapturedAtUtc=DateTimeOffset.UtcNow;m.SandboxFrame=697;m.BridgeVersion="0.6.20";m.WorldWidth=5;m.WorldHeight=4;
            var a=new ArmyCompleteState{ArmyGuid=7734,TileIndex=6,Column=1,Row=1,OwnerEmpireIndex=2,
                UnitsTotalCount=1,Units=[new(){UnitGuid=7733}]};
            v.Military.OwnArmies=[a];v.Military.VisibleForeignArmies.Clear();
            var hex=new HexTileCompleteState{TileIndex=6,Column=1,Row=1,VisibilityState="LiveVisible",VisibleArmyGuid=0,
                TerrainType="TerrainType_Grassland",NodeFlags="Stoppable"};
            v.Map.HexTilesIncluded=true;v.Map.ExploredHexTiles=[hex];
            const string label="F697 | Own roster places army 7734 at (1,1)";
            string Army()=>LiveMapDatabase.ExecuteMapHex(v,null,null,7734,null);
            string Map()=>LiveMapDatabase.ExecuteMapHex(v,1,1,null,null);
            string Pins()=>LiveMapDatabase.ExecuteMapPins(v,"military",7734);
            Assert(Army().StartsWith("ERROR: "+label) && Pins().StartsWith("ERROR: "+label) &&
                Map().Contains(label) && !Map().Contains("OwnArmy:7734"),"missing marker "+Army()+" "+Map());
            hex.VisibilityState="ExploredFogged";
            Assert(!Army().Contains(label) && !Map().Contains(label) && !Pins().Contains(label),"hidden");
            hex.VisibilityState="LiveVisible";hex.VisibleArmyGuid=991;
            Assert(!Army().Contains(label) && !Army().Contains("991") && !Map().Contains(label),"different marker");
            hex.VisibleArmyGuid=0;v.Military.OwnArmies.Add(a);
            Assert(!Army().Contains(label) && !Map().Contains(label),"ambiguous");
            v.Military.OwnArmies.RemoveAt(1);hex.VisibleArmyGuid=7734;
            Assert(!Army().StartsWith("ERROR") && Map().Contains("OwnArmy:7734") && !Map().Contains(label),"now present");
        });
        Run("SR37 route shows current own crossings without reserving the proposed stop",()=>{
            var v=TacticalView(2);var m=v.Meta;m.Turn=93;m.SandboxFrame=310;m.GameId="game";m.LoadId="load";
            m.IsAlive=true;m.WorldSeed=null;m.SeatObservationSequence=2;m.CapturedAtUtc=DateTimeOffset.UtcNow;m.BridgeVersion="0.6.20";
            var army=new ArmyCompleteState{OwnerEmpireIndex=2,ArmyGuid=2707,Column=0,Row=0,TileIndex=0};
            var other=new ArmyCompleteState{OwnerEmpireIndex=2,ArmyGuid=2708,Column=1,Row=0,TileIndex=1};
            v.Military.OwnArmies=[army,other];v.Military.VisibleForeignArmies.Clear();
            v.Map.HexTilesIncluded=true;m.WorldWidth=4;m.WorldHeight=4;
            v.Map.ExploredHexTiles=Enumerable.Range(0,3).Select(i=>new HexTileCompleteState{Column=i,Row=0,TileIndex=i,
                VisibilityState="LiveVisible",VisibleArmyGuid=i==0?2707ul:i==1?2708ul:0ul}).ToList();
            var a=new RoutePreviewResponseDto{ViewerEmpireIndex=2,ArmyGuid=2707,OriginTileIndex=0,Turn=93,LoadId="load",
                TargetTileIndex=2,Succeeded=true,RequestStatus="Completed",PathResultStatus="Success",AStarResultStatus="Success",
                EffectiveOptions=new(){MaxTurns=2},TotalSteps=2,TurnsRequired=2,StepTileIndices=[1,2],
                Steps=[new(){TileIndex=1,Column=1,Row=0,StepIndex=0,TurnIndex=1,IsExplored=true,TransitionFlags="MovingOverWater"},
                       new(){TileIndex=2,Column=2,Row=0,StepIndex=1,TurnIndex=2,IsExplored=true,TransitionFlags="MovingOverWater"}]};
            string Show()=>LiveMapDatabase.FormatRoutePreview(v,army,2,0,a);
            var report=Show();
            Assert(report.Contains("F310 | Own army 2708 currently at (1,0) on this path.") && report.Contains("stop (2,0)") &&
                report.Contains("Projected arrival T94.") && !report.Contains("blocked"),"own crossing "+report);
            bool Quiet()=>!Show().Contains("No tile is reserved.");
            v.Military.OwnArmies.Add(other);Assert(Quiet(),"duplicate");v.Military.OwnArmies.RemoveAt(2);
            other.OwnerEmpireIndex=1;Assert(Quiet(),"other viewer");other.OwnerEmpireIndex=2;
            v.Map.ExploredHexTiles[1].VisibleArmyGuid=0;Assert(Quiet(),"without map support");
            v.Map.ExploredHexTiles[1].VisibleArmyGuid=2708;other.Row=1;Assert(Quiet(),"other coordinates");other.Row=0;
            a.Steps[0].TurnIndex=2;Assert(Quiet(),"future");a.Steps[0].TurnIndex=1;
            a.Steps[0].IsExplored=false;Assert(Quiet(),"out of scope");a.Steps[0].IsExplored=true;
            a.EffectiveOptions.ForcedPenultimateTile=1;Assert(Quiet(),"forced");a.EffectiveOptions.ForcedPenultimateTile=null;
            v.UnavailableSections.Add("Map");Assert(Quiet(),"partial");
        });
        static (EmpireCompleteHumanView View,RoutePreviewResponseDto Reply) ForeignRoute()
        {
            var v=new EmpireCompleteHumanView();
            var m=v.Meta;m.EmpireIndex=2;m.NumberOfMajorEmpires=4;m.EmpireGuid=52;m.IsReady=false;
            m.IsAlive=true;m.WorldSeed=null;m.Turn=93;m.GameId="game";m.LoadId="load";m.BridgeVersion="0.6.20";
            m.SandboxFrame=310;m.SeatObservationSequence=8;m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddMinutes(7);
            m.WorldWidth=4;m.WorldHeight=5;
            v.Military.OwnArmies=[new(){OwnerEmpireIndex=2,ArmyGuid=2707,Column=0,Row=0,TileIndex=0,
                IsLocked=false,IsAutoExplore=false,State="Idle",UnitsTotalCount=1,Units=[new(){UnitGuid=700}],
                OwnCondition=new(){OwnRosterVerified=true,IsLockedByBattle=false,HasGoToAction=false}}];
            v.Military.VisibleForeignArmies=[new(){OwnerEmpireIndex=1,ArmyGuid=9007,TileIndex=2,Column=2,Row=0}];
            v.Map.HexTilesIncluded=true;
            v.Map.ExploredHexTiles=Enumerable.Range(0,3).Select(i=>new HexTileCompleteState{Column=i,Row=0,TileIndex=i,
                VisibilityState="LiveVisible",VisibleArmyGuid=i==0?2707UL:i==2?9007UL:0UL}).ToList();
            return (v,new(){ViewerEmpireIndex=2,ArmyGuid=2707,OriginTileIndex=0,Turn=93,LoadId="load",
                TargetTileIndex=2,Succeeded=true,RequestStatus="Completed",PathResultStatus="Success",AStarResultStatus="Success",
                EffectiveOptions=new(){MaxTurns=2,AcceptHostileAtDestination=true},TotalSteps=2,TurnsRequired=2,StepTileIndices=[1,2],
                Steps=[new(){TileIndex=1,Column=1,Row=0,StepIndex=0,TurnIndex=1,IsExplored=true,TransitionFlags="None"},
                       new(){TileIndex=2,Column=2,Row=0,StepIndex=1,TurnIndex=2,IsExplored=true,TransitionFlags="None"}]});
        }
        static string ForeignRender(EmpireCompleteHumanView v,RoutePreviewResponseDto r)=>
            LiveMapDatabase.FormatRoutePreview(v,v.Military.OwnArmies[0],2,0,r);
        foreach(bool accept in new[]{true,false})
        Run("R288 terrain-only foreign destination binds the explicit request "+accept,()=>{
            var (v,r)=ForeignRoute();
            r.Succeeded=false;r.TerrainOnly=true;r.TotalSteps=0;r.TurnsRequired=null;r.StepTileIndices=[];r.Steps=[];
            r.EffectiveOptions=null;r.RequestStatus=null;r.PathResultStatus=null;r.AStarResultStatus=null;
            r.Message="private diagnostic sentinel";
            var q=new RoutePreviewRequestDto{ArmyGuid=2707,ExpectedOriginTileIndex=0,TargetTileIndex=2,ExpectedTurn=93,
                LoadId="load",Options=new(){MaxTurns=3,AcceptHostileAtDestination=accept}};
            string choice=accept?"true":"false";
            string args="""{"armyId":"2707","x":2,"y":0,"maxTurns":3,"acceptHostileAtDestination":"""+choice+"}";
            string body=ForeignRender(v,r);
            string Show(string? raw=null)=>RouteReading.RangeHint(v,q,r,raw??args,body);
            string shown=Show();
            Assert(shown.StartsWith(body) && !shown.Contains("choose acceptHostileAtDestination=true") &&
                !shown.Contains("sentinel") && shown.Contains("No order sent.") &&
                shown.EndsWith("Request only. Own armyId=2707, maxTurns=3, acceptHostileAtDestination="+choice+
                    ". No applied options reported. Military range:2707:3 checks visible stops only. It cannot establish passage or attack permission.") &&
                RouteReading.Capture(v,q,r,args) is {State:"NoDisclosedPath",Steps.Length:0} &&
                ToolDeliveryProof.Capture(shown,2,93,v,v)?.HasFullBody(shown)==true,
                "An explicit choice was repeated as advice or credited as applied.");
            string[] other=[args.Replace("2707","2708"),args.Replace(":3,",":2,"),args.Replace(choice,accept?"false":"true"),
                args.Replace(choice,"\""+choice+"\""),args.Replace("\"maxTurns\":3","\"maxTurns\":3,\"maxTurns\":3"),
                args.Replace("\"maxTurns\":3","\"maxTurns\":3,\"xtra\":0"),args.Replace("\"x\":2","\"x\":3")];
            Assert(other.All(raw=>Show(raw)==body),"A different request inherited an endpoint choice.");
            q.Options!.AcceptHostileAtDestination=null;Assert(Show()==body,"Omitted flag");q.Options.AcceptHostileAtDestination=accept;
            r.LoadId="other";Assert(Show()==body,"Other load");r.LoadId="load";
            r.EffectiveOptions=q.Options;Assert(Show()==body,"Inconsistent hidden path");r.EffectiveOptions=null;
            r.OriginTileIndex=1;Assert(Show()==body,"Wrong origin");r.OriginTileIndex=0;
            var foe=v.Military.VisibleForeignArmies[0];
            foe.IsInvisible=true;Assert(Show()==body,"Hidden endpoint");foe.IsInvisible=false;
            v.Map.ExploredHexTiles[2].VisibleArmyGuid=0;Assert(Show()==body,"No visible marker");
            v.Map.ExploredHexTiles[2].VisibleArmyGuid=9007;
            v.Map.ExploredHexTiles[2].VisibilityState="ExploredFogged";Assert(Show()==body,"Fogged endpoint");
            v.Map.ExploredHexTiles[2].VisibilityState="LiveVisible";
            v.Military.VisibleForeignArmies.Add(foe);Assert(Show()==body,"Duplicate endpoint");
        });
        Run("R288 A-star success alone cannot override the player route status",()=>{
            var (v,r)=ForeignRoute();
            r.Succeeded=false;r.PathResultStatus="Trespassing";r.StepTileIndices=[];r.Steps=[];r.TotalSteps=0;r.TurnsRequired=null;
            string shown=ForeignRender(v,r);
            Assert(shown.Contains("Player path status Trespassing.") && shown.Contains("A* result Success. Search only.") &&
                shown.Contains("No complete route confirmed. No order sent.") && !shown.Contains("REACHABLE"),
                "Search success was conflated with movement authority.");
            r.AStarResultStatus="Fail";Assert(!ForeignRender(v,r).Contains("Search only."),"Unrelated status");
        });
        Run("R281 foreign destination is an input fact, not a stop or an engagement",()=>{
            var (v,r)=ForeignRoute();
            const string args="""{"armyId":"2707","x":2,"y":0,"maxTurns":2,"acceptHostileAtDestination":true}""";
            var q=new RoutePreviewRequestDto{ArmyGuid=2707,ExpectedOriginTileIndex=0,TargetTileIndex=2,ExpectedTurn=93,
                LoadId="load",Options=new(){MaxTurns=2,AcceptHostileAtDestination=true}};
            string s=ForeignRender(v,r);
            var path=RouteReading.Capture(v,q,r,args);
            var proof=ToolDeliveryProof.Capture(s,2,93,v,v,"map_route",args,path);
            Assert(path is {State:"Confirmed",Origin:0,Destination:2,AStar:true,Steps.Length:2} &&
                proof is not null && proof.Route==path && proof.HasFullBody(s) &&
                s.Contains("Input F310: foreign army at goal.") && s.Contains("Stop/attack unverified.") &&
                s.Contains("Projected arrival T94.") && s.Contains("This preview sends no order.") &&
                s.Contains("- T1 (1,0)") && s.Contains("- T2 (2,0)") && !s.Contains("9007") &&
                !s.Contains("targetArmyId") && !s.Contains("blocked"),"Unbound route or occupied destination.");
            v.Meta.SandboxFrame=int.MaxValue;
            var longFrame=ForeignRender(v,r);
            v.Map.ExploredHexTiles[2].VisibleArmyGuid=0;
            var regular=ForeignRender(v,r);
            Assert(longFrame.Contains("Input F2147483647: foreign army at goal.") &&
                longFrame.Length<=regular.Length && !proof!.HasFullBody(regular) &&
                regular.Contains("This preview uses only currently visible tiles.") &&
                r.Succeeded && r.TotalSteps==2 && r.EffectiveOptions.AcceptHostileAtDestination==true,
                "Changed output budget, prior receipt or option.");
        });
        void NoContact(string label,Action<EmpireCompleteHumanView,RoutePreviewResponseDto> change)
        {
            Run("R281 suppress foreign endpoint cue for "+label,()=>{
                var (v,r)=ForeignRoute();change(v,r);
                string s=ForeignRender(v,r);
                Assert(!s.Contains("foreign army at goal.") && !s.Contains("Stop/attack unverified.") &&
                    !s.Contains("9007"),"Unsupported endpoint cue: "+label);
            });
        }
        NoContact("foreign marker missing",(v,_)=>v.Map.ExploredHexTiles[2].VisibleArmyGuid=0);
        NoContact("wrong foreign marker",(v,_)=>v.Map.ExploredHexTiles[2].VisibleArmyGuid=404);
        NoContact("own marker missing",(v,_)=>v.Map.ExploredHexTiles[0].VisibleArmyGuid=0);
        NoContact("repeated cell",(v,_)=>v.Map.ExploredHexTiles.Add(v.Map.ExploredHexTiles[2]));
        NoContact("repeated flag",(v,_)=>v.Map.ExploredHexTiles[1].VisibleArmyGuid=9007);
        NoContact("repeated actor",(v,_)=>v.Military.OwnArmies.Add(v.Military.OwnArmies[0]));
        NoContact("repeated target",(v,_)=>v.Military.VisibleForeignArmies.Add(v.Military.VisibleForeignArmies[0]));
        NoContact("incomplete roster",(v,_)=>v.Military.OwnArmies[0].UnitsTotalCount=2);
        NoContact("locked actor",(v,_)=>v.Military.OwnArmies[0].IsLocked=true);
        NoContact("open battle",(v,_)=>v.Military.ActiveBattles.Add(new(){BattleGuid=777}));
        NoContact("missing observation",(v,_)=>v.Meta.SeatObservationSequence=null);
        NoContact("unknown time",(v,_)=>v.Meta.CapturedAtUtc=default);
        NoContact("wrong protocol",(v,_)=>v.Meta.BridgeVersion="0.6.19");
        NoContact("destination in fog",(v,_)=>v.Map.ExploredHexTiles[2].VisibilityState="ExploredFogged");
        NoContact("middle step in fog",(v,_)=>v.Map.ExploredHexTiles[1].VisibilityState="ExploredFogged");
        NoContact("partial view",(v,_)=>v.UnavailableSections.Add("Military"));
        NoContact("hidden army",(v,_)=>v.Military.VisibleForeignArmies[0].IsInvisible=true);
        NoContact("substitute army",(v,_)=>v.Military.VisibleForeignArmies[0].ArmyGuid=404);
        NoContact("misplaced army",(v,_)=>v.Military.VisibleForeignArmies[0].Column=1);
        NoContact("wrong owner",(v,_)=>v.Military.VisibleForeignArmies[0].OwnerEmpireIndex=2);
        NoContact("army is in battle",(v,_)=>v.Military.VisibleForeignArmies[0].ViewerBattleSlot=0);
        NoContact("absent army",(v,_)=>v.Military.VisibleForeignArmies.Clear());
        NoContact("own occupant",(v,_)=>v.Military.OwnArmies.Add(new(){ArmyGuid=36,OwnerEmpireIndex=2,TileIndex=2,Column=2,Row=0}));
        NoContact("turn changed",(_,r)=>r.Turn=94);
        NoContact("load changed",(_,r)=>r.LoadId="earlier");
        NoContact("wrong seat",(_,r)=>r.ViewerEmpireIndex=1);
        NoContact("wrong army",(_,r)=>r.ArmyGuid=2708);
        NoContact("wrong origin",(_,r)=>r.OriginTileIndex=1);
        NoContact("wrong goal",(_,r)=>r.TargetTileIndex=1);
        NoContact("failed request",(_,r)=>r.RequestStatus="Stale");
        NoContact("not confirmed",(_,r)=>r.Succeeded=false);
        NoContact("no AStar result",(_,r)=>r.AStarResultStatus=null);
        NoContact("omitted acceptance",(_,r)=>r.EffectiveOptions.AcceptHostileAtDestination=null);
        NoContact("acceptance false",(_,r)=>r.EffectiveOptions.AcceptHostileAtDestination=false);
        NoContact("via request",(_,r)=>r.EffectiveOptions.ForcedPenultimateTile=1);
        NoContact("backwards clock",(_,r)=>r.Steps[0].TurnIndex=3);
        NoContact("inconsistent arrival",(_,r)=>r.TurnsRequired=1);
        NoContact("stale step",(_,r)=>r.StepTileIndices[0]=0);
        NoContact("truncated route",(_,r)=>r.TruncatedByUnexplored=true);

        Run("Routes bind to the actual origin including tile zero, and discard stale diagnostics", () =>
        {
            var view = Batch2BaseView();
            var army = view.Military.OwnArmies.Single();
            army.TileIndex = army.Column = army.Row = 0;
            var req = new RoutePreviewRequestDto { ArmyGuid = army.ArmyGuid, ExpectedOriginTileIndex = 0, TargetTileIndex = 1 };
            var reply = new RoutePreviewResponseDto
            {
                ArmyGuid = req.ArmyGuid, ViewerEmpireIndex = 0, OriginTileIndex = 0, TargetTileIndex = 1,
                Message = "Pathfinding failed to tileIndex=1: hidden-sentinel"
            };
            view.Map.ExploredHexTiles.Add(new() { TileIndex = 1, Column = 1, VisibilityState = "LiveVisible" });
            Assert(PlayerViewBoundary.Matches(0, req, reply), "A matched failure must be useful.");
            string Render() => LiveMapDatabase.FormatRoutePreview(view, army, 1, 0, reply);
            Assert(!Render().Contains("hidden-sentinel") && Render().Contains("BLOCKED"), "Failure details must be scoped.");
            reply.OriginTileIndex = 2;
            Assert(!PlayerViewBoundary.Matches(0, req, reply) && !Render().Contains("BLOCKED"), "Stale origin must not diagnose.");
            reply.OriginTileIndex = -1;
            reply.Message = $"Army {army.ArmyGuid} not found for Empire 0.";
            Assert(PlayerViewBoundary.Matches(0, req, reply), "Destroyed-army refresh was lost.");
            reply.Succeeded = true;
            Assert(!PlayerViewBoundary.Matches(0, req, reply), "A successful route must carry its origin.");
        });

        Run("T19 and T237. A current path to a visible foreign administrative center must survive the old urban heuristic", () =>
        {
            var v=TacticalView(2);v.EraAndCulture.AffinityOrientation="Expansionist";
            v.Map.ExploredHexTiles[1].DistrictName="Extension_Base_AdministrativeCenter";
            v.Map.ExploredHexTiles[1].TerritoryIndex=45;
            v.Map.ExploredTerritories=[new(){TerritoryIndex=45,OwnerEmpireIndex=3,
                AdminCenterTileIndex=1,SettlementCenterTileIndex=21,SettlementStatus="City"}];
            var army=new ArmyCompleteState{ArmyGuid=1535,OwnerEmpireIndex=2,Column=0,Row=0,TileIndex=0};
            v.Military.OwnArmies=[army];v.Military.VisibleForeignArmies.Clear();
            var reply=new RoutePreviewResponseDto{ViewerEmpireIndex=2,ArmyGuid=1535,OriginTileIndex=0,Turn=v.Meta.Turn,LoadId=v.Meta.LoadId,
                PathResultStatus="Success",EffectiveOptions=new(){MaxTurns=3},
                TargetTileIndex=1,Succeeded=true,TurnsRequired=1,TotalSteps=1,StepTileIndices=[1],
                Steps=[new(){TileIndex=1,Column=1,Row=0,StepIndex=0,TurnIndex=1,TransitionFlags="None",IsExplored=true}]};
            string Route()=>LiveMapDatabase.FormatRoutePreview(v,army,1,0,reply);
            Assert(Route().Contains("status Success") && !Route().Contains("BLOCKED") &&
                Route().Contains("arrival turn index 1"),"A legacy rule overruled a confirmed route.");
            reply.Succeeded=false;reply.PathResultStatus="Fail";reply.Message="Pathfinding failed";
            Assert(Route().Contains("status Fail") && !Route().Contains("closed borders block"),"No evidence for a specific failure reason.");
        });

        Run("Known terrain under fog ignores hidden road changes and cannot route a fleet over land", () =>
        {
            var v = new EmpireCompleteHumanView();
            v.Meta.EmpireIndex = 1;
            v.Meta.WorldWidth = 5;
            v.Meta.WorldHeight = 3;
            var army = new ArmyCompleteState { ArmyGuid = 7, OwnerEmpireIndex = 1, CanMoveOnWater = true };
            v.Military.OwnArmies.Add(army);
            foreach (int index in new[] { 0, 1, 2, 5, 6 })
                v.Map.ExploredHexTiles.Add(new()
                {
                    TileIndex = index, Column = index % 5, Row = index / 5, VisibilityState = index == 1 ? "Detected" : "LiveVisible",
                    MovementCost = 1, NodeFlags = "CanGoThrough, Stoppable", IsWater = index != 1
                });
            var route = new RoutePreviewResponseDto
            {
                ViewerEmpireIndex = 1, ArmyGuid = 7, OriginTileIndex = 0, TargetTileIndex = 2,
                Succeeded = true, TurnsRequired = 997, StepTileIndices = new() { 1, 2 }
            };
            string Read() => LiveMapDatabase.FormatRoutePreview(v, army, 2, 0, route);
            string first = Read();
            Assert(first.Contains("KNOWN TERRAIN ONLY") && !first.Contains("997") && first.Contains("(1,0)"),
                "Legacy steps disclosed live costs under fog.");
            v.Map.ExploredHexTiles[1].MovementCost = 997;
            Assert(first == Read(), "A road under fog changed the shape of the local terrain plan.");
            army.SpawnType = "Maritime";
            Assert(!Read().Contains("(1,0)") && Read().Contains("(1,1)"), "The local fleet path crossed land.");
        });

        Run("Territory culture and patrol identities require contact for every seat", () =>
        {
            for (int viewer = 0; viewer < 4; viewer++)
            {
                var meta = Batch2BaseView(viewer).Meta;
                int other = (viewer + 1) % 4;
                TerritoryCompleteState Project()
                {
                    var t = new TerritoryCompleteState
                    {
                        DominantCultureEmpireIndex = other, DominantCultureBeliefIndex = 88,
                        DemilitarizedByEmpireIndex = other, Patrolled = true, PatrolledByEmpireBits = 1 << other
                    };
                    ViewerMapProjection.RestrictTerritoryContacts(meta, t);
                    return t;
                }
                var hidden = Project();
                Assert(hidden.DominantCultureEmpireIndex == -1 && hidden.DominantCultureBeliefIndex == -1 &&
                       hidden.DemilitarizedByEmpireIndex == -1 && hidden.Patrolled==true && hidden.PatrolledByEmpireBits == null,
                       "A global belief or patrol table identified an unmet player.");
                meta.KnownFameStandings.Add(new() { EmpireIndex = other });
                var shown = Project();
                Assert(shown.DominantCultureEmpireIndex == other && shown.DominantCultureBeliefIndex == 88 &&
                       shown.DemilitarizedByEmpireIndex == other && shown.PatrolledByEmpireBits == (1 << other),
                       "Confirmed contacts should retain their public facts.");
            }
        });

        Run("A city ID selects its visible main territory, and attached metadata cannot bypass fog", () =>
        {
            var v = new EmpireCompleteHumanView();
            v.Meta.EmpireIndex = 0;
            v.Meta.GameId = "test";
            v.Meta.Turn = 1;
            v.Meta.BridgeVersion = "0.6.14";
            v.Meta.WorldWidth = v.Meta.WorldHeight = 8;
            v.Map.HexTilesIncluded = true;
            v.Map.TotalWorldTiles = 64;
            v.Map.ExploredTileCount = v.Map.VisibleTileCount = 2;
            foreach (int id in new[] { 1, 2 })
            {
                v.Map.ExploredTerritories.Add(new()
                {
                    TerritoryIndex = id, SettlementGuid = 991, SettlementName = "TestCity", SettlementStatus = "City",
                    OwnerEmpireIndex = 1, SettlementCenterTileIndex = 2, Name = "Place" + id, ExploredRatio = 1
                });
                v.Map.ExploredHexTiles.Add(new()
                {
                    TileIndex = id, Column = id, TerritoryIndex = id, VisibilityState = "LiveVisible", BorderDistance = -1
                });
            }
            bool Accepted()
            {
                try { PlayerViewBoundary.Check(v, 0, "test", 1); return true; }
                catch (InvalidDataException) { return false; }
            }
            Assert(Accepted() && LiveMapDatabase.ExecuteMapCity(v, "991", null).Contains("Terr#2") &&
                   LiveMapDatabase.ExecuteMapCity(v, "Terr#1", null).Contains("Terr#1"), "An attached territory replaced the main city.");
            v.Map.ExploredHexTiles[1].VisibilityState = "Detected";
            v.Map.VisibleTileCount = 1;
            Assert(!Accepted(), "Lost sight of the city center but retained the city ID.");
            foreach (var t in v.Map.ExploredTerritories)
            {
                t.SettlementGuid = 0;
                t.SettlementName = "";
                t.SettlementCenterTileIndex = -1;
            }
            var d = new ResourceDepositDto { TileIndex = 2, Column = 2, ResourceName = "Resource03", OwnerEmpireIndex = 1, TerritoryIndex = 2 };
            v.Map.ExploredTerritories[1].ExploredResourceDeposits.Add(d);
            Assert(!Accepted(), "Unrevealed resource location survived.");
            v.Economy.Resources.Add(new() { Name = "Strategic03", HasAppeared = true });
            Assert(Accepted(), "Known location should survive fog.");
            d.ExtractorStateKnown = true;
            Assert(!Accepted(), "Current foreign extractor status survived fog.");
        });
    }
}
