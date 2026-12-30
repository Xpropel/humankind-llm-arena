using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.Contracts;
namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    internal static void AssertRangeAdmissionEvidence()
    {
        var v=FieldView(0);var army=v.Military.OwnArmies.Single();army.IsLocked=false;army.MovementSpeed=6;
        army.Units.ForEach(x=>{x.MovementRatio=1;x.MovementRatioExact=1;});army.UnitsTotalCount=army.Units.Count;
        var b=TacticalView(0).Military.ActiveBattles.Single();
        var own=b.ViewerTurn;own.OwnContenderVerified=true;own.OwnGroupRole="Attacker";
        own.VisibleReinforcementEdges=[1];own.VisibleArenaTiles=[1];
        var r=new BattleReinforcementDto{ArmyGuid=army.ArmyGuid,TileIndex=0,EmpireIndex=0,OwnCandidate=true,
            IsVisibleToViewer=true,CanJoinHere=true,PositionJoinAllowed=false,OrderCheckFrame=v.Meta.SandboxFrame,
            PositionJoinCheckFrame=v.Meta.SandboxFrame};
        b.Reinforcements=[r];v.Military.ActiveBattles.Add(b);
        var selection=MovementSearch.TrySelect(v,army.ArmyGuid,1,out _)!;
        var overlay=new MovementRange{Selection=selection,RequestStatus="Completed",PathResultStatus="Success",
            SandboxFrame=v.Meta.SandboxFrame,VisibleStops=[]};
        string Show()=>ReinforcementReadout.ForRange(v,selection,overlay);
        string none=Show();
        Assert(none.Contains("No visible battle edge") && none.Contains("Do not repeat blocked arena-perimeter join attempts; use DirectJoin only when CanJoinHere=true.") &&
            none.Contains("may return PlayerPathUnavailable") && none.Contains("no confirmed route here") &&
            !none.Contains("will fail") && !none.Contains("move_reinforce"),"Range was treated as an endpoint verdict.");
        Assert(none.Contains("DirectJoin=True") && none.Contains("PositionCheck(RequestJoinBattleAvailability)=Blocked") &&
            !none.Contains("Direct option"),"Conflicting direct checks recommended an order.");
        r.PositionJoinAllowed=true;
        Assert(Show().Contains("Direct option"),"Consistent approval lost.");
        overlay.VisibleStops=[1];string inside=Show();
        Assert(inside.Contains("Visible edges also in this range") && inside.Contains("move_reinforce") &&
            inside.Contains("path and admission separately"),"Reachable edge or its separate admission check lost.");
        r.PositionJoinAllowed=false;
        r.PositionJoinFailure=new(){EnumType="BattleReinforcementFailureFlags",MaskHex="0x800",Names=["CannotIncludeRetreatingArmy"]};
        string leaving=Show();
        Assert(leaving.Contains("CannotIncludeRetreatingArmy") && !leaving.Contains("Direct option") &&
            !leaving.Contains("move_reinforce"),"Retreating army directed to reinforce.");
        r.PositionJoinAllowed=true;r.PositionJoinFailure=null;overlay.SandboxFrame++;
        string delayed=Show();
        Assert(delayed.Contains("Refresh the current battle") && !delayed.Contains("Direct option") &&
            !delayed.Contains("move_reinforce"),"Mixed-frame checks recommended an order.");
    }

    private static void RunSR37RouteProof(Action<string,Action> run)
    {
        run("SR37-04 tiny balances do not guarantee a last step or round remaining movement to zero",()=>
        {
            string Display(float ratio,float speed)=>EnginePanelInspector.FormatArmyMpDisplay(ratio,speed);
            string real=Display(.003f,6f);
            Assert(real.Contains("0.018 MP") && real.Contains("<0.1/6.0") && real.Contains("Check map_route to see whether") &&
                !real.Contains("— 1 final step left"),"Small balance treated as a legal transition.");
            Assert(Display(.003f,30).Contains("0.3%") && Display(.999f,6).Contains("99.9%"),"A balance rounded to empty/full.");
            Assert(Display(0,6)=="`0.0/6.0` (`0%`)" && Display(1,6)=="`6.0/6.0` (`100%`)" &&
                Display(float.NaN,6)=="Unknown","Movement endpoints or missing data mishandled.");
        });
        run("SR37-04 range receipts separate the input and engine search frame and reject stale results",()=>
        {
            var v=FieldView();v.Meta.GameId="scope";v.Meta.LoadId="same";v.Meta.SandboxFrame=318;v.Meta.Turn=93;
            var own=v.Military.OwnArmies.Single();own.IsLocked=false;own.State="Idle";own.MovementSpeed=6;
            own.Units.ForEach(u=>{u.MovementRatio=1;u.MovementRatioExact=1m;});own.UnitsTotalCount=own.Units.Count;
            ToolProcessOutcome Query(int frame,params int[] stops)=>LiveMovementPanel.ReadAsync(v,1,93,"range:33:1",null,
                (q,_)=>Task.FromResult<MovementRange?>(new(){Selection=q,SandboxFrame=frame,RequestStatus="Completed",
                    PathResultStatus="Success",VisibleStops=stops.ToList()}),default).GetAwaiter().GetResult();
            var good=Query(319,1);
            Assert(good.Succeeded && good.Range is {Viewer:1,InputFrame:318,SearchFrame:319,Candidates:1} &&
                good.Feedback.Contains("Army and battle controls F318. Range result F319."),"Visible time distinction lost.");
            Assert(Query(317,1).Range==null && Query(318,1,1).Range==null && Query(319,987654).Range==null,
                "A stale, duplicate or off-map range returned proof.");
            const string args="""{"tab":"military","targetId":"range:33:1"}""";
            RangeReading? Delivered(string json)=>ToolDeliveryProof.Capture(good.Feedback,1,93,v,v,"view_panel",json,null,good.Range)?.Range;
            Assert(Delivered("{")==null && Delivered("[]")==null,"Malformed selector supplied a range.");
            Assert(Delivered(args)!=null && Delivered(args.Replace("33","35"))==null && Delivered(args.Replace(":1",":2"))==null &&
                Delivered(args.Replace("military","cities"))==null,"Unrelated selector claimed the range.");
            v.Meta.LoadId="different";Assert(Delivered(args)==null,"Unrelated load claimed the range.");
        });
        run("SR37-04 only the selected visible route can certify a delivered path",()=>
        {
            var v=TacticalView(2);var m=v.Meta;m.Turn=93;m.SandboxFrame=310;m.GameId="game";m.LoadId="load";
            var army=new ArmyCompleteState{OwnerEmpireIndex=2,ArmyGuid=2707,Column=0,Row=0,TileIndex=0};
            v.Military.OwnArmies=[army];v.Military.VisibleForeignArmies.Clear();
            var q=new RoutePreviewRequestDto{LoadId="load",ExpectedTurn=93,ExpectedOriginTileIndex=0,
                TargetTileIndex=1,ArmyGuid=2707,Options=new(){MaxTurns=1}};
            var a=new RoutePreviewResponseDto{ViewerEmpireIndex=2,ArmyGuid=2707,OriginTileIndex=0,Turn=93,LoadId="load",
                TargetTileIndex=1,Succeeded=true,RequestStatus="Completed",PathResultStatus="Success",AStarResultStatus="Success",
                EffectiveOptions=new(){MaxTurns=1},TotalSteps=1,TurnsRequired=2,StepTileIndices=[1],
                Steps=[new(){TileIndex=1,Column=1,Row=0,StepIndex=0,TurnIndex=2,IsExplored=true,TransitionFlags="MovingOverWater",
                    TransitionCost=1m,TransitionCostRaw=1000}],Message="never retain"};
            const string args="""{"armyId":"2707","x":1,"y":0,"maxTurns":1}""";
            RouteReading? Read(string json=args)=>RouteReading.Capture(v,q,a,json);
            var route=Read();
            Assert(route is {Viewer:2,Frame:310,Horizon:1,State:"Confirmed",Steps:[{Tile:1,Index:2,Cost:1,NativeScale:true}]} &&
                !JsonSerializer.Serialize(route).Contains("never retain"),"No route reading or unexpected free text retained");
            string body=LiveMapDatabase.FormatRoutePreview(v,army,1,0,a);
            ToolDeliveryProof Proof(string json=args)=>ToolDeliveryProof.Capture(body,2,93,v,v,"map_route",json,route)!;
            Assert(Proof().HasFullBody(body) && Proof().Route!=null && Proof(args+" ").Route==null,"Mismatched arguments accepted");
            m.LoadId="other";Assert(Proof().Route==null && Read()==null,"Stale scope accepted");m.LoadId="load";
            Assert(Read("{")==null && Read("[]")==null,"Malformed selector supplied a route.");
            Assert(Read(args.Replace("2707","2708"))==null && Read(args.Replace("\"x\":1","\"x\":2"))==null &&
                Read(args.Replace("\"x\":1","\"x\":1,\"x\":1"))==null,"Changed route selection accepted");
            a.EffectiveOptions.MaxTurns=2;Assert(Read()==null,"Wrong horizon");a.EffectiveOptions.MaxTurns=1;
            a.Steps[0].TransitionFlags="EnemyOnTile";Assert(Read()==null,"Sensitive step admitted");
            a.Steps[0].TransitionFlags="None";a.Steps[0].TurnIndex=3;Assert(Read()==null,"Step clock conflict");
            a.Steps[0].TurnIndex=2;
            var cell=v.Map.ExploredHexTiles.Single(h=>h.TileIndex==1);
            var prior=cell.VisibilityState;cell.VisibilityState="ExploredFogged";Assert(Read()==null,"Hidden step admitted");
            cell.VisibilityState=prior;
            a.TerrainOnly=true;Assert(Read()==null,"A withheld path carried steps");
            a.Succeeded=false;a.Steps.Clear();a.StepTileIndices.Clear();a.TotalSteps=0;a.TurnsRequired=null;
            a.RequestStatus=a.PathResultStatus=a.AStarResultStatus=null;a.EffectiveOptions=null;
            Assert(Read() is {State:"NoDisclosedPath",Steps.Length:0},"A withheld path became a failure verdict");
        });
    }
}
