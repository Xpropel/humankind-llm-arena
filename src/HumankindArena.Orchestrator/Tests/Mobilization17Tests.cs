using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunMobilization17Tests(Action<string,Action> Run)
    {
        static ToolProcessOutcome Read(EmpireCompleteHumanView v,string id,
            Func<MovementSelection,MovementRange?> reader)=>LiveMovementPanel.ReadAsync(v,v.Meta.EmpireIndex,
                v.Meta.Turn,id,null,(selection,_)=>Task.FromResult(reader(selection)),default).GetAwaiter().GetResult();
        static EmpireCompleteHumanView Fleet()
        {
            var v=FieldView(0);
            v.Meta.Turn=92;
            var army=v.Military.OwnArmies.Single();
            army.ArmyGuid=3753;
            army.IsOnWater=true;
            army.IsLocked=false;
            army.State="Idle";
            army.MovementSpeed=3;
            army.Units.RemoveAt(1);
            army.UnitsTotalCount=1;
            army.Units[0].MovementRatio=1;
            army.Units[0].MovementRatioExact=1;
            return v;
        }

        Run("Fleet range distinguishes a native empty result from a missing or canceled query",()=>
        {
            var v=Fleet();
            foreach (int horizon in new[]{1,3})
            {
                int reads=0;
                ToolProcessOutcome Query(string? status,bool? empty)=>Read(v,$"range:3753:{horizon}",q=>
                {
                    reads++;
                    Assert(q.Army==3753 && q.MaxTurns==horizon && q.Turn==92 && q.Viewer==0,"The query changed seat or horizon.");
                    return new(){Selection=q,SandboxFrame=v.Meta.SandboxFrame+1,RequestStatus="Completed",
                        PathResultStatus=status,NoReachableTiles=empty};
                });
                var empty=Query("Fail",true);
                Assert(empty.Succeeded && empty.Feedback.Contains("zero reachable tiles") && empty.Feedback.Contains("Fail") &&
                    empty.AuditedActions.Count==0 && reads==1,"Empty native result treated as an error or retried.");
                var filtered=Query("Success",null);
                Assert(filtered.Succeeded && filtered.Feedback.Contains("No visible movement destinations") &&
                    !filtered.Feedback.Contains("zero reachable tiles"),"Filtered destinations reported an unobserved count.");
                foreach (string? status in new string?[]{null,"Fail","BadContext","OutOfWorld","Canceled","PathfindRunning"})
                {
                    var denied=Query(status,null);
                    Assert(!denied.Succeeded && !denied.Feedback.Contains("zero reachable tiles") &&
                        !denied.Feedback.Contains("Use range:") && (status==null || denied.Feedback.Contains(status)),
                        "A missing result or a native failure became a usage error or a usable movement range.");
                }
                Assert(!Query("BadContext",true).Succeeded,"BadContext cannot assert an empty search.");
            }
        });

        Run("Only required observations gate the roster and a transient dispatch has one bound retry",()=>
        {
            var v=Fleet();
            v.UnavailableSections.Add("Domain7.Religion");
            int count=0;
            MovementSelection? first=null;
            MovementRange Reply(MovementSelection q)
            {
                count++;first??=q;
                Assert(first.Matches(q),"Retry changed the selection.");
                return count==1 ? new(){Selection=q,SandboxFrame=v.Meta.SandboxFrame,RequestStatus="DispatchUnavailable"} :
                    new(){Selection=q,SandboxFrame=v.Meta.SandboxFrame,RequestStatus="Completed",PathResultStatus="Success",VisibleStops=[1]};
            }
            var result=Read(v,"range:3753:1",Reply);
            Assert(result.Succeeded && result.Feedback.Contains("(1,0)") && count==2,"Unrelated section blocked range or retry.");
            var stale=Read(v,"range:3753:1",q=>new(){Selection=q,SandboxFrame=v.Meta.SandboxFrame,RequestStatus="Stale",ObservationIssue="SightChanged"});
            Assert(!stale.Succeeded && stale.Feedback.Contains("visible area changed"),"Stale read mislabeled as syntax.");
            v.UnavailableSections.Add("Domain8.Map");
            Assert(!Read(v,"range:3753:1",Reply).Succeeded && count==2,"Incomplete visibility still queried.");
            v.UnavailableSections.Clear();
            v.Military.OwnArmies[0].Units[0].MovementRatioExact=.999m;
            Assert(!first!.Current(v),"A stale but equally rounded movement balance passed.");
            v.Military.OwnArmies[0].Units[0].UnitGuid=null;
            Assert(Read(v,"range:3753:1",Reply).Feedback.Contains("roster") && count==2,"Inconsistent unit list sent.");
            Assert(Read(v,"range:3753:0",Reply).ErrorCode=="InvalidRangeSelector" && count==2,"Invalid horizon sent.");
        });

        Run("Range and battle panels separate direct admission, visible edge candidates and unavailable edge data",()=>
        {
            var v=Fleet();
            var b=TacticalView(0).Military.ActiveBattles.Single();
            b.BattleGuid=5048;
            var t=b.ViewerTurn;t.OwnContenderVerified=true;t.OwnGroupRole="Attacker";
            t.VisibleArenaTiles.Add(3);t.VisibleReinforcementEdges=[1,2,3];
            var row=new BattleReinforcementDto{ArmyGuid=3753,TileIndex=0,EmpireIndex=0,OwnCandidate=true,
                IsVisibleToViewer=true,CanJoinHere=false,DirectJoinFailure=new(){EnumType="BattleReinforcementFailureFlags",
                MaskHex="0x1000",Names=["CannotJoinInnerAreaOfBattle"]}};
            b.Reinforcements.Add(row);v.Military.ActiveBattles.Add(b);
            string ReadPanel()=>Read(v,"range:3753:1",q=>new(){Selection=q,RequestStatus="Completed",PathResultStatus="Success",
                VisibleStops=[1],SandboxFrame=v.Meta.SandboxFrame}).Feedback;
            string initial=ReadPanel();
            Assert(initial.Contains("Battle 5048") && initial.Contains("CannotJoinInnerAreaOfBattle") &&
                initial.Contains("move_reinforce") && !initial.Contains("(3,0)") && !initial.Contains("(2,0)") &&
                !initial.Contains("Direct option"),"Unconfirmed or hidden destination advertised.");
            row.DirectJoinFailure.Names=["OccupiedPosition"];
            Assert(!ReadPanel().Contains("OccupiedPosition"),"A concealed obstacle became a sensor.");
            row.DirectJoinFailure=null;row.CanJoinHere=true;
            t.VisibleReinforcementEdges=[];
            Assert(ReadPanel().Contains("Direct option") && !ReadPanel().Contains("move_reinforce"),"No-edge state changed admission.");
            t.VisibleReinforcementEdges=null;
            Assert(ReadPanel().Contains("edge data unavailable"),"Unavailable edges became a confirmed empty set.");
            row.EmpireIndex=1;
            Assert(!ReadPanel().Contains("5048"),"An unrelated candidate leaked into the movement result.");
            row.EmpireIndex=0;t.OwnContenderVerified=false;
            Assert(!ReadPanel().Contains("5048"),"Observer received a reinforcement option.");
            t.OwnContenderVerified=true;b.IsFinished=true;
            Assert(!ReadPanel().Contains("5048"),"Finished battle advertised a candidate.");
        });

        Run("E3 T356 fogged sea destination returns only known terrain and an explicit whole-army route hint",()=>
        {
            var v=TacticalView(3);v.Meta.BridgeVersion=ArenaRelease.Current;
            var army=new ArmyCompleteState{ArmyGuid=29768,OwnerEmpireIndex=3,TileIndex=0,Column=0,Row=0,
                State="Idle",Units={new(){UnitGuid=101}}};
            v.Military.OwnArmies.Add(army);
            var h=v.Map.ExploredHexTiles.Single(h=>h.TileIndex==3);
            h.TerrainType="TerrainType_Ocean";
            var request=new RoutePreviewRequestDto{ArmyGuid=29768,LoadId=v.Meta.LoadId,ExpectedTurn=v.Meta.Turn,
                TargetTileIndex=3,ExpectedOriginTileIndex=0,Options=new(){MaxTurns=4}};
            var reply=new RoutePreviewResponseDto{ViewerEmpireIndex=3,ArmyGuid=29768,LoadId=v.Meta.LoadId,Turn=v.Meta.Turn,
                TargetTileIndex=3,OriginTileIndex=0,TerrainOnly=true};
            string Render()=>LiveMapDatabase.FormatRoutePreview(v,army,3,0,reply);
            string text=Render();
            Assert(PlayerViewBoundary.Matches(3,request,reply) && text.Contains("TerrainType_Ocean") &&
                text.Contains("move_army") && text.Contains("maxTurns") && !text.Contains("REACHABLE"),text);
            h.MovementCost=971;h.DistrictName="PrivateRoad";h.VisibleArmyGuid=998;
            reply.Message="PrivateReport";
            Assert(Render()==text,"A hidden road, entity or raw diagnostic changed the known-terrain output.");
            reply.AStarResultStatus="Fail";
            Assert(!PlayerViewBoundary.Matches(3,request,reply) && !Render().Contains("Ocean"),"Search result attached to a fog envelope.");
            reply.AStarResultStatus=null;reply.EffectiveOptions=new(){MaxTurns=4};
            Assert(!PlayerViewBoundary.Matches(3,request,reply),"Fogged path options escaped.");
            reply.EffectiveOptions=null;reply.TotalSteps=1;
            Assert(!PlayerViewBoundary.Matches(3,request,reply),"Hidden path length escaped.");
            reply.TotalSteps=0;reply.ViewerEmpireIndex=1;
            Assert(!Render().Contains("Ocean"),"Another seat's reply.");
            reply.ViewerEmpireIndex=3;
            var cursor=new Dictionary<string,string>{{"cursor","Move"},{"armyId","29768"},{"units","101"},
                {"x","3"},{"y","0"},{"penultimate","-1"},{"ranged","false"}};
            string? error=ArmyCursorCommands.Read(cursor,v,false,out var selected);
            Assert(selected==null && error?.Contains("proper subset")==true && error.Contains("move_army") &&
                !error.Contains("PrivateRoad"),error??"Unsupported cursor.");
            var command=new GameActionCommandDto{ActionType="move_army",Parameters=new(){{"armyGuid","29768"},{"tileIndex","3"},{"maxTurns","4"}}};
            string reason=SimulationOrderToolHandler.PathFailureDetail(command,new(){OrderResponse="Invalid"});
            Assert(reason.Contains("maxTurns=4") && reason.Contains("range:29768:4") && !reason.Contains("PrivateRoad"),reason);
            v.Map.ExploredHexTiles.Remove(h);
            Assert(!Render().Contains("Ocean"),"Unexplored terrain invented.");
        });
        Run("A path failure is reported once and never interpreted as a reinforcement rejection",()=>
        {
            var cmd=new GameActionCommandDto{ActionType="goto_and_join_battle",
                Parameters=new(){{"armyGuid","3753"},{"battleGuid","5048"},{"tileIndex","1"},{"maxTurns","1"}}};
            var reply=new GameActionResultDto{Message="No complete route. Player path status Fail.",PathResultStatus="Fail"};
            foreach (string message in new[]{reply.Message,"No complete route. No order sent."})
            {
                reply.Message=message;
                string detail=message+SimulationOrderToolHandler.PathFailureDetail(cmd,reply);
                Assert(detail.Split("Player path status Fail.").Length==2 && detail.Contains("admission was not tested") &&
                    detail.Contains("range:3753:1") && !detail.Contains("blocked by"),detail);
            }
            var v=Fleet();
            var a=v.Military.OwnArmies.Single();
            var answer=new RoutePreviewResponseDto{ViewerEmpireIndex=0,ArmyGuid=3753,TargetTileIndex=1,OriginTileIndex=0,
                Turn=v.Meta.Turn,LoadId=v.Meta.LoadId,RequestStatus="Timeout",Message="private"};
            string Route()=>LiveMapDatabase.FormatRoutePreview(v,a,1,0,answer);
            Assert(Route().Contains("Timeout") && !Route().Contains("private"),"Transport failure lost or unsafe details exposed.");
            answer.RequestStatus="Completed";answer.PathResultStatus="Fail";answer.EffectiveOptions=new(){MaxTurns=1};
            Assert(Route().Contains("status Fail") && !Route().Contains("zero reachable tiles"),"A* failed route confused with an empty range.");
        });

        Run("Direct and routed reinforcement remain distinct explicit orders",()=>
        {
            var v=Fleet();
            var args=new Dictionary<string,string>{{"op","move_reinforce"},{"armyId","3753"},{"battleId","5048"},
                {"x","1"},{"y","0"},{"maxTurns","1"}};
            GameActionCommandDto? Translate()=>SimulationOrderToolHandler.TranslateToBridgeCommand("p","army_upkeep",args,v).Cmd;
            Assert(Translate()?.ActionType=="goto_and_join_battle","Routed join lost.");
            args.Remove("maxTurns");Assert(Translate()==null,"A default horizon was inserted.");
            args["op"]="reinforce";Assert(Translate()==null,"Direct join accepted ignored coordinates.");
            args.Remove("x");args.Remove("y");
            Assert(Translate()?.ActionType=="join_battle","A direct join was converted into an approach.");
        });
    }
}
