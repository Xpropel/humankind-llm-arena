using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void ArmyDiagnostic11Tests(Action<string,Action> run)
    {
        static EmpireCompleteHumanView View(int seat=2)
        {
            var v=TacticalView(seat);
            v.Meta.BridgeVersion=ArenaRelease.Current;
            v.Meta.IsAlive=true;
            v.Military.ActiveBattles.Clear();
            v.Military.OwnArmies=[new(){OwnerEmpireIndex=seat,ArmyGuid=11,TileIndex=0,Column=0,Row=0,IsLocked=false,
                UnitsTotalCount=3,Units=[new(){UnitGuid=7},new(){UnitGuid=8},new(){UnitGuid=9}]}];
            v.Military.VisibleForeignArmies.Clear();
            return v;
        }
        static Dictionary<string,string> Ask(string cursor="StealTerritory")=>new(){
            ["cursor"]=cursor,["armyId"]="11",["units"]="7,8,9",["x"]="2",["y"]="0",["penultimate"]="-1",["ranged"]="false"};
        static GameActionCommandDto Move()=>new(){ActionId="m",ActionType="move_army",
            Parameters=new(){{"armyGuid","11"},{"tileIndex","2"},{"maxTurns","3"}}};
        static GameActionResultDto Fail()=>new(){ActionId="m",ActionType="move_army",OrderResponse="Invalid",
            PathResultStatus="Fail",Message="No complete route for the selected destination and turn horizon. No order sent."};
        static RoutePreviewResponseDto Path(EmpireCompleteHumanView v)=>new(){ViewerEmpireIndex=v.Meta.EmpireIndex,
            ArmyGuid=11,Turn=v.Meta.Turn,LoadId=v.Meta.LoadId,TargetTileIndex=2,OriginTileIndex=0,
            PathResultStatus="Fail",RequestStatus="Completed",EffectiveOptions=new(){MaxTurns=3}};
        static string Show(EmpireCompleteHumanView v)=>LiveMapDatabase.FormatRoutePreview(
            v,v.Military.OwnArmies[0],2,0,Path(v));

        run("ArmyDiagnostic11 combined cursor uses exact own roster, coordinates and explicit movement options",()=>
        {
            foreach(int seat in Enumerable.Range(0,4))
            foreach(string cursor in new[]{"StealTerritory","Ransack","StealTrade","WatchCity","ManipulateCity","DisruptDistrict","ExploitDistrict"})
            {
                var v=View(seat);
                var p=Ask(cursor);
                string Err()=>ArmyCursorCommands.Read(p,v,false,out _)??"";
                p["units"]="9,7";
                Assert(Err().Contains("full current roster") && Err().Contains("2 of 3") && !Err().Contains("receiver"),Err());
                p["units"]="9,7,123";
                Assert(Err().Contains("current members") && !Err().Contains("123"),"Unverified unit identified.");
                p["units"]="9,7,8";p["penultimate"]="1";
                Assert(Err().Length==0,Err());
                p["penultimate"]="5";
                Assert(Err().Contains("adjacent") && !Err().Contains("receiver"),Err());
                p["penultimate"]="-2";
                Assert(Err().Contains("adjacent") && !Err().Contains("receiver"),Err());
                p["penultimate"]="-1";p["ranged"]="true";
                Assert(Err().Contains("ranged=false"),Err());
                p["ranged"]="false";
                Assert(ArmyCursorCommands.Read(p,v,false,out var q)==null && q?.Source.Viewer==seat && q.Target==2 &&
                    q.SelectedUnits.SequenceEqual(new ulong[]{9,7,8}) && q.Receiver==null,"Native input changed.");
                p["acceptConditions"]="None";
                var z=ArmyCursorCommands.Order("c",p,v);
                Assert(z.Error==null && z.Cmd?.ActionType=="army_cursor_order" &&
                    z.Cmd.Parameters["unitGuids"]=="9,7,8" && z.Cmd.Parameters["cursor"]==cursor,
                    "Substituted operation or changed selected units.");
            }
        });
        run("StealTerritory on the occupied tile rejects both request forms without an inferred target",()=>
        {
            for(int seat=0;seat<4;seat++)
            {
                var v=View(seat);
                var p=Ask();p["x"]="0";
                var error=ArmyCursorCommands.Read(p,v,false,out var request);
                Assert(request==null && error!=null && error.Contains("already occupies") &&
                    error.Contains("different destination") && error.Contains("No order sent"),
                    "Same-tile preview must not turn into a movement or affinity order.");
                p["acceptConditions"]="None";
                var denied=ArmyCursorCommands.Order("same",p,v);
                Assert(denied.Cmd==null && denied.Error?.Contains("different destination")==true,
                    "Explicit submission bypassed the current-tile boundary.");
                p["x"]="2";
                Assert(ArmyCursorCommands.Order("other",p,v).Cmd?.ActionType=="army_cursor_order",
                    "A separate live destination stopped reaching the existing order selector.");
            }
        });
        run("ArmyDiagnostic11 unknown and non-live cursor endpoints reveal no destination facts or alternate operation",()=>
        {
            var v=View();var p=Ask();p["x"]="3";
            var h=v.Map.ExploredHexTiles[3];
            string Read()=>ArmyCursorCommands.Read(p,v,false,out _)??"";
            string no=Read();
            Assert(no.Contains("StealTerritory requires live sight at (3,0)") && !no.Contains("receiver") && !no.Contains("move_army"),no);
            h.NodeFlags="SECRET";h.VisibleArmyGuid=555;h.DistrictName="SECRET";h.TerrainType="SECRET";
            Assert(no==Read(),"An unseen road, district or occupant changed a hint.");
            h.VisibilityState="Detected";
            Assert(no==Read(),"Detection was interpreted as live sight.");
            v.Map.ExploredHexTiles.Remove(h);Assert(no==Read(),"Unexplored cell disclosed a different verdict.");
            p["x"]="2";
            v.Map.ExploredHexTiles.Add(v.Map.ExploredHexTiles[2]);
            Assert(Read().Contains("live sight"),"Duplicate map row authorized a destination.");
            p["acceptConditions"]="None";
            Assert(ArmyCursorCommands.Order("c",p,v).Cmd==null,"Selection was replaced.");
        });
        run("ArmyDiagnostic11 current cell and transfer errors refer to their actual player choices",()=>
        {
            var v=View();var p=Ask();p["x"]="0";
            string Read()=>ArmyCursorCommands.Read(p,v,false,out _)??"";
            Assert(Read().Contains("already occupies (0,0)") && Read().Contains("use_affinity") && !Read().Contains("targetArmyId"),Read());
            p["cursor"]="Transfer";p["targetArmyId"]="678";p["x"]="2";
            string none=Read();
            v.Military.VisibleForeignArmies.Add(new(){ArmyGuid=678,OwnerEmpireIndex=1,TileIndex=2});
            Assert(none==Read() && none.Contains("different current army of yours") && !none.Contains("678"),Read());
            p["targetArmyId"]="11";Assert(none==Read(),"Source cannot receive itself.");
            p=Ask("Move");
            Assert(Read().Contains("move_army") && Read().Contains("maxTurns"),"Whole-army guidance lost.");
            p["units"]="8,9";p["x"]="3";Assert(!Read().Contains("move_army"),"Split substituted a whole army.");
        });
        run("ArmyDiagnostic11 a mismatched turn or seat never receives another formation's diagnostic",()=>
        {
            var v=View();
            foreach(var id in new[]{"army_cursor_preview","army_cursor_order"})
            foreach(bool other in new[]{false,true})
            {
                var p=Ask("Move");if(id=="army_cursor_order")p["acceptConditions"]="None";
                var http=new ScriptedObservations();
                using var bridge=new BridgeApiClient(new HttpClient(http){BaseAddress=new Uri("http://test.invalid")});
                var ctx=new ToolSessionContext(other?127:128,other?3:2,new(),bridge,null!,null!);
                ITurnToolHandler handler=id=="army_cursor_preview"?new InspectionAndMetaToolHandler():new SimulationOrderToolHandler();
                var outcome=handler.ExecuteAsync(ctx,new(){Id="p",Name=id},TurnToolCatalog.AllSpecs[id],p,v,default).GetAwaiter().GetResult();
                Assert(!outcome.Succeeded && http.Requests.Count==0 && outcome.AuditedActions.Count==0 &&
                    outcome.Feedback.Contains("Refresh your current turn") && !outcome.Feedback.Contains("entire army"),outcome.Feedback);
            }
        });
        run("ArmyDiagnostic11 acknowledged route failure and missing path status remain distinct, neither retried",()=>
        {
            var v=View();
            foreach(string? code in new string?[]{"Fail",null})
            {
                var http=new ScriptedObservations();var f=Fail();f.PathResultStatus=code;
                if(code==null)f.Message="A complete player route could not be confirmed. No order sent.";
                http.Add(new GameActionBatchResponse{Turn=127,EmpireIndex=2,TotalCommands=1,FailedCount=1,Results=[f]});
                http.Replies.Enqueue(new HttpResponseMessage(System.Net.HttpStatusCode.NotFound));
                using var bridge=new BridgeApiClient(new HttpClient(http){BaseAddress=new Uri("http://test.invalid")});
                var ctx=new ToolSessionContext(127,2,new(),bridge,null!,null!);
                var result=new SimulationOrderToolHandler().ExecuteAsync(ctx,new(){Id="m",Name="move_army"},
                    TurnToolCatalog.AllSpecs["move_army"],new(){{"armyId","11"},{"x","2"},{"y","0"},{"maxTurns","3"}},
                    v,default).GetAwaiter().GetResult();
                string s=result.Feedback;
                Assert(!result.Succeeded && result.ErrorCode=="Invalid" && result.AuditedActions.Count==1 &&
                    result.AuditedActions.Single().Cmd.Parameters.Count==3 &&
                    http.Requests.Count(r=>r.StartsWith("POST "))==1 && s.Contains("range:11:3") &&
                    s.Contains("No order sent.") && !s.Contains("blocked") &&
                    (code=="Fail"?s.Split("Player path status Fail.").Length==2 && s.Contains("before an order was posted"):
                    s.Contains("missing path status") && !s.Contains("path status Fail")),s);
            }
        });
        run("ArmyDiagnostic11 route guidance requires matching evidence before declaring a pre-order failure",()=>
        {
            var v=View();var c=Move();
            string Read(GameActionResultDto r)=>SimulationOrderToolHandler.PathFailureDetail(c,r,v);
            foreach(var mutate in new Action<GameActionResultDto>[] {
                r=>r.ActionId="other",r=>r.ActionType="other",r=>r.OrderType="OrderGoTo",r=>r.PostOrderResponse="Invalid",
                r=>r.PostOrderResponseValue=1,r=>r.IsTimeout=true,r=>r.OutcomeKind=OrderOutcomeKind.PendingOrUnverified})
            {
                var r=Fail();mutate(r);Assert(!Read(r).Contains("before an order"),"Mismatched diagnosis.");
            }
            Assert(Read(Fail()).Contains("Pathfinding to (2,0)"),"Own destination absent.");
            v.Map.ExploredHexTiles[2].VisibilityState="ExploredFogged";
            Assert(!Read(Fail()).Contains("Pathfinding to (2,0)"),"Unseen endpoint promoted.");
            var invalid=Fail();invalid.OrderType="OrderGoTo";invalid.PathResultStatus=null;
            Assert(Read(invalid)=="","Missing path status diagnosed as a pre-order refusal after dispatch.");
        });
        run("ArmyDiagnostic11 map observations do not fabricate a blocker, diplomatic state or inaccessible terrain",()=>
        {
            var v=View();var h=v.Map.ExploredHexTiles[2];
            h.TerritoryIndex=5;h.Elevation=6;h.NodeFlags="NoRoad";
            v.Map.ExploredTerritories.Add(new(){TerritoryIndex=5,OwnerEmpireIndex=1});
            v.Diplomacy.MajorRelations.Add(new(){OtherEmpireIndex=1});
            v.Map.ExploredHexTiles[0].Neighbors.Add(new(){TileIndex=2,Column=2,Row=0});
            string s=Show(v);
            Assert(s.Contains("NodeFlags=NoRoad") && s.Contains("Elevation 0 → 6") && s.Contains("failure cause is unconfirmed") &&
                !s.Contains("impassable") && !s.Contains("cliff") && !s.Contains("NotAtWar") && !s.Contains("non-hostile"),s);
            v.Map.ExploredHexTiles[0].Neighbors.Clear();Assert(!Show(v).Contains("Elevation"),"Estimated a missing edge.");
            v.Diplomacy.MajorRelations[0].ViewerAccess=new(){ViewerEmpireIndex=0,PartnerEmpireIndex=1,CanCrossTerritory=false};
            Assert(!Show(v).Contains("CanCross"),"Wrong viewer.");
            v.Diplomacy.MajorRelations[0].ViewerAccess.ViewerEmpireIndex=2;
            Assert(Show(v).Contains("ViewerAccess.CanCrossTerritory=False"),"Explicit access observation missing.");
        });
        run("ArmyDiagnostic11 foreign destination contact requires positive current evidence before disclosure",()=>
        {
            var v=View();var h=v.Map.ExploredHexTiles[2];
            var army=new ArmyCompleteState{ArmyGuid=752,OwnerEmpireIndex=1,TileIndex=2,Column=2,Row=0};
            v.Military.VisibleForeignArmies.Add(army);
            Assert(!Show(v).Contains("752"),"No positive contact.");
            h.VisibleArmyGuid=752;Assert(Show(v).Contains("752"),"Matching live map and player army.");
            army.IsInvisible=true;Assert(!Show(v).Contains("752"),"Concealed army.");
            army.IsInvisible=false;h.VisibleArmyGuid=753;Assert(!Show(v).Contains("752"),"Another occupant.");
            h.VisibleArmyGuid=752;army.Row=1;Assert(!Show(v).Contains("752"),"Moved occupant.");
            army.Row=0;v.Military.VisibleForeignArmies.Add(army);Assert(!Show(v).Contains("752"),"Ambiguous occupant.");
        });
    }
}
