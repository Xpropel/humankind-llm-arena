using HumankindArena.Contracts;
using HumankindArena.CliHost;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunOngoingMove277Tests(Action<string,Action> run)
    {
        const int goal = 1623;
        const ulong army = 2599;
        const string selector = """{"armyId":"2599","x":27,"y":21,"maxTurns":6}""";
        const string marker = " Map marker unconfirmed at the reported position. Check the military panel and map_hex there before targeting. Do not repeat move_army to check progress.";
        static EmpireCompleteHumanView View(int index, int seat = 2)
        {
            var (turn,frame,obs,tile,hint) = index switch {
                0 => (57,226,105,2312,-1), 1 => (57,231,106,2235,5), 2 => (57,234,108,2234,5),
                3 => (57,282,131,2234,5), _ => (58,425,145,2234,3)
            };
            var v = FieldView(seat);
            var m = v.Meta;
            m.GameId="game"; m.LoadId="same"; m.EmpireIndex=seat; m.EmpireGuid=(ulong)(seat+5);
            m.Turn=turn; m.SandboxFrame=frame; m.SeatObservationSequence=obs;
            m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(frame);
            m.BridgeVersion=ArenaRelease.Current; m.NumberOfMajorEmpires=4; m.IsAlive=true;
            m.WorldWidth=76; m.WorldHeight=43; m.WorldSeed=null; m.WorldWrap=true;
            v.UnavailableSections=[]; v.Map.VisibleCollectibles=[]; v.Map.ExploredTileCount=4; v.Map.HexTilesIncluded=true; v.Map.ExploredHexTiles=[];
            foreach(int cell in new[]{2312,2235,2234,goal})
                v.Map.ExploredHexTiles.Add(new(){TileIndex=cell,Column=cell%76,Row=cell/76,
                    TerritoryIndex=33,VisibilityState="LiveVisible",VisibleArmyGuid=cell==tile && index!=2 ? army : 0UL});
            v.Military.OwnSquadrons=[]; v.Military.VisibleForeignArmies=[];
            int mp=index is 0 or 4 ? 1 : 0;
            v.Military.OwnArmiesTotalCount=1;
            v.Military.OwnArmies=[new(){ArmyGuid=army,OwnerEmpireIndex=seat,Column=tile%76,Row=tile/76,TileIndex=tile,
                TerritoryIndex=33,State="Idle",MovementSpeed=index==4?4:2,IsLocked=false,IsRetreating=index<4,IsAutoExplore=false,
                GoToDestinationTileIndex=index==0?null:goal,GoToDestinationTurn=index==0?null:hint,
                OwnCondition=new(){HasGoToAction=index!=0,CanFurtherGoToAction=index==4,
                    OwnRosterVerified=true,IsLockedByBattle=false},UnitsTotalCount=2,
                Units=[new(){UnitGuid=7101,MovementRatio=mp,MovementRatioExact=mp},
                       new(){UnitGuid=7102,MovementRatio=mp,MovementRatioExact=mp}]}];
            return v;
        }
        static GameActionCommandDto Command()=>new(){ActionId="route",ActionType="move_army",
            Parameters=new(){["armyGuid"]="2599",["tileIndex"]="1623",["maxTurns"]="6"}};
        static GameActionResultDto Ticket()=>new(){ActionId="route",ActionType="move_army",OrderType="OrderGoTo",
            Succeeded=true,OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,
            OutcomeKind=OrderOutcomeKind.Applied,PathResultStatus="Success"};
        static LlmToolCall Call()=>new(){Name="move_army",Id="route",ArgumentsJson=selector};
        static string Pair(string feedback,GameActionCommandDto cmd,GameActionResultDto ticket,
            EmpireCompleteHumanView a,EmpireCompleteHumanView b)
        {
            var method=typeof(SimulationOrderToolHandler).GetMethod("WithMovePair",
                System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static)
                ?? throw new InvalidOperationException("No movement pair renderer.");
            return (string)method.Invoke(null,new object[]{feedback,cmd,ticket,a,b})!;
        }
        static ArmyCompleteState Actor(EmpireCompleteHumanView v)=>v.Military.OwnArmies[0];
        static HexTileCompleteState Cell(EmpireCompleteHumanView v)=>v.Map.ExploredHexTiles.Single(h=>h.TileIndex==Actor(v).TileIndex);

        static string Core(EmpireCompleteHumanView a,EmpireCompleteHumanView b,
            GameActionCommandDto c,GameActionResultDto r)
        {
            var result=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(a.Meta.EmpireIndex,c,r,a,b);
            Assert(result.Outcome==OrderOutcomeKind.Applied && result.Item2.StartsWith("Army ",StringComparison.Ordinal) &&
                result.Item2.Contains("Destination (27,21) remains active. Arrival is unconfirmed."),"Incomplete move setup.");
            return result.Item2;
        }

        static EmpireCompleteHumanView Ordinary(int index,int seat=2)
        {
            var v=View(index,seat);
            Actor(v).IsRetreating=false;
            Cell(v).VisibleArmyGuid=army;
            return v;
        }
        static string VerifyLine(EmpireCompleteHumanView a,EmpireCompleteHumanView b,GameActionCommandDto? cmd=null,
            GameActionResultDto? result=null)=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                a.Meta.EmpireIndex,cmd??Command(),result??Ticket(),a,b).Item2;

        run("R280 a new active move can have no further step without a March or a resend",()=>
        {
            const string old="Read your army again before issuing another order";
            foreach(int seat in Enumerable.Range(0,4))
            foreach(int reading in new[]{0,1,2,3})
            {
                var a=Ordinary(0,seat);var b=Ordinary(2,seat);
                var last=Actor(b);var u=last.Units[1];
                if(reading==1){u.MovementRatio=0.25f;u.MovementRatioExact=0.25m;}
                if(reading==2)u.MovementRatioExact=null;
                if(reading==3)u.MovementRatio=0.1f;
                var cmd=Command();var reply=Ticket();
                string line=Core(a,b,cmd,reply);
                string advice=reading==0?"0 MP each. Check military without resending":
                    "Check military for progress without resending";
                Assert(line.EndsWith(advice+".",StringComparison.Ordinal) && !line.Contains(old) &&
                    line.Contains("MultiTurnGoTo=`(27,21)`") && !line.Contains("turns left") &&
                    !line.Contains("reached.") && !line.Contains("route ended") && line.Contains("0 MP each.")==(reading==0) &&
                    advice.Length<=old.Length,"Wrong remaining allowance or an arrival prediction.");
                if(reading>1)continue;
                string summary=FoundingMovement.MoveOrderLine(a,b,army,goal);
                string full=Pair(line,cmd,reply,a,b);
                reply.VerificationMessage=full;
                string body="SUCCESS: "+full;
                var d=ToolDeliveryProof.Capture(body,seat,57,a,b,"move_army",selector,action:cmd.ActionId)!;
                Assert(summary.EndsWith("Continue action unavailable now.",StringComparison.Ordinal) &&
                    full==line+"\n"+summary && d.MovePairVersion==1 && d.March==null && d.HasFullBody(body) &&
                    !d.HasFullBody(body.Replace(advice,old)) &&
                    SimulationOrderToolHandler.InitialMovePair(cmd,reply,a,b,army,goal),
                    "A new receipt lost its own-order line or accepted a different body.");
            }
        });

        run("R280 displacement to target reports the residual flag independently of position",()=>
        {
            foreach(var (on,can,listed,field) in new (bool?,bool,int?,string)[]{
                (true,false,goal,"GoTo(active)=`(27,21)`"),(true,true,2235,"GoTo(active)=`(31,29)`"),
                (false,false,2235,"GoTo(off)=`(31,29)`"),(null,false,2235,"GoTo(unknown)=`(31,29)`"),
                (false,true,2235,"GoTo(unknown)=`(31,29)`"),(true,false,null,"GoTo active, goal=?"),
                (null,false,null,"GoTo unknown"),(false,false,null,"MultiTurnGoTo=`None`")})
            {
                var a=Ordinary(0);var b=Ordinary(2);var last=Actor(b);
                Cell(b).VisibleArmyGuid=0;
                last.TileIndex=goal;last.Column=27;last.Row=21;
                Cell(b).VisibleArmyGuid=army;
                last.GoToDestinationTileIndex=listed;last.GoToDestinationTurn=listed.HasValue?1:null;
                last.OwnCondition.HasGoToAction=on;last.OwnCondition.CanFurtherGoToAction=can;
                var result=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(2,Command(),Ticket(),a,b);
                string expected=listed==null?"None":listed==goal?"(27,21)":"(31,29)";
                Assert(result.Outcome==OrderOutcomeKind.Applied && result.Item2.Contains("now at `(27,21)`") &&
                    result.Item2.Contains(", "+field+", NewlyRevealedHexes=") &&
                    !result.Item2.Contains("without resending") && !result.Item2.Contains("remains active.") &&
                    !result.Item2.Contains("route ended") && !result.Item2.Contains("turns left") &&
                    field.Length<=("MultiTurnGoTo=`"+expected+"`").Length,"Position silently cleared or started a route.");
            }
        });

        run("R280 advice requires this army, ticket, route, clock and visible endpoints",()=>
        {
            void Old(Action<EmpireCompleteHumanView,EmpireCompleteHumanView>? edit=null,Action<GameActionResultDto>? alter=null)
            {
                var a=Ordinary(0);var b=Ordinary(2);var r=Ticket();
                edit?.Invoke(a,b);alter?.Invoke(r);
                string text=VerifyLine(a,b,result:r);
                Assert(!text.Contains("without resending") && !text.Contains("0 MP each."),"Unbound no-repeat advice.");
            }
            foreach(var change in new Action<EmpireCompleteHumanView,EmpireCompleteHumanView>[]{
                (a,b)=>Actor(b).OwnCondition.HasGoToAction=null,
                (a,b)=>Actor(b).OwnCondition.HasGoToAction=false,
                (a,b)=>Actor(b).OwnCondition.CanFurtherGoToAction=true,
                (a,b)=>Actor(b).OwnCondition.CanFurtherGoToAction=null,
                (a,b)=>Actor(b).GoToDestinationTileIndex=2235,
                (a,b)=>Actor(b).Units[1].UnitGuid=8888,
                (a,b)=>Actor(b).OwnCondition.OwnRosterVerified=false,
                (a,b)=>Actor(a).IsRetreating=true,
                (a,b)=>Actor(b).ViewerBattleSlot=0,
                (a,b)=>Actor(a).IsAutoExplore=true,
                (a,b)=>Actor(b).IsLocked=true,
                (a,b)=>b.Meta.CapturedAtUtc=a.Meta.CapturedAtUtc,
                (a,b)=>b.Meta.SeatObservationSequence=a.Meta.SeatObservationSequence,
                (a,b)=>b.Meta.LoadId="other",
                (a,b)=>Cell(b).VisibleArmyGuid=0,
                (a,b)=>Cell(b).VisibleArmyGuid=987,
                (a,b)=>b.Map.ExploredHexTiles.Add(Cell(b)),
                (a,b)=>b.Map.ExploredHexTiles.Last().VisibilityState="ExploredFogged",
                (a,b)=>b.Military.OwnSquadrons.Add(new(){Units=[new(){UnitGuid=7101}]}),
                (a,b)=>b.Military.VisibleForeignArmies.Add(new(){ArmyGuid=777,TileIndex=2234})
            })Old(change);
            Old(alter:r=>r.PathResultStatus="Failed");Old(alter:r=>r.IsTimeout=true);
            Old(alter:r=>r.ActionId="older");Old(alter:r=>r.PostOrderResponseValue=0);
        });

        run("R280 a second order in the same turn keeps the earlier observation and the redirected goal apart",()=>
        {
            var a=Ordinary(0);var b=Ordinary(1);var c=Ordinary(2);
            var cmd=Command();var r=Ticket();
            string first=Pair(Core(a,b,cmd,r),cmd,r,a,b);
            var next=Command();var reply=Ticket();
            next.ActionId=reply.ActionId="different";
            next.Parameters["tileIndex"]="2312";
            Actor(c).GoToDestinationTileIndex=2312;
            string second=Pair(VerifyLine(b,c,next,reply),next,reply,b,c);
            Assert(first.Contains("without resending") && first.Contains("selected (27,21) active.") &&
                second.Contains("prior target (27,21)") && second.Contains("selected (32,30) active.") &&
                second.Contains("Destination (32,30) remains active. Arrival is unconfirmed. Read your army again") &&
                !second.Contains("without resending"),"The new goal inherited old advice or the first receipt was rewritten.");
            Cell(c).VisibleArmyGuid=0;
            Actor(c).TileIndex=2235;Actor(c).Column=31;Actor(c).Row=29;Cell(c).VisibleArmyGuid=army;
            string rest=VerifyLine(b,c,next,reply);
            Assert(rest.Contains("redirected `MultiTurnGoTo` from `(27,21)` -> `(32,30)`") &&
                rest.Contains("No displacement observed") && !rest.Contains("without resending"),
                "An at-rest redirection became a new move with displacement.");
        });

        run("Ongoing move: verified retreat flag and live zero marker with the original march and pair",()=>
        {
            foreach(int seat in Enumerable.Range(0,4))
            {
                var a=View(0,seat);var mid=View(1,seat);var b=View(2,seat);
                var cmd=Command();var reply=Ticket();var call=Call();
                string line=Core(a,b,cmd,reply);
                var window=SimulationOrderToolHandler.MarchWindow.Open(a,cmd,reply)!;
                window.Add(mid);window.Add(b);
                var (march,rich)=window.DescribeArrival(line,b,cmd,reply,call);
                const string extra=" At F234 your roster shows IsRetreating=true and GoTo active. No army flag on the reported tile. Recheck map_hex(x=30,y=29) before targeting."+
                    " Next turn check position and continue_routes in view_panel(tab=\"military\"). DestinationTurn alone cannot confirm progress.";
                Assert(rich==line+extra && !rich.Contains(marker) && !rich.Contains("DestinationTurn=") &&
                    !rich.Contains("turns left") && !rich.Contains("T58") &&
                    march is {Viewer:>=0,Target:1623,Horizon:6,Positions:[{Frame:226,Observation:105,Tile:2312},
                        {Frame:231,Observation:106,Tile:2235},{Frame:234,Observation:108,Tile:2234}]},"Crossed motion and timer.");
                var last=FoundingMovement.MoveOrderLine(a,b,army,goal);
                var text=Pair(SimulationOrderToolHandler.WithMarchDetails(rich,march,""),cmd,reply,a,b);
                reply.VerificationMessage=text;
                Assert(text==line+extra+"\n"+march!.Line()+"\n"+last &&
                    last.EndsWith("Continue action unavailable now.",StringComparison.Ordinal) &&
                    !SimulationOrderToolHandler.InitialMovePair(cmd,reply,a,b,army,goal),
                    "The added caution became an ordinary follow-up or changed a sampled row.");
                string body="SUCCESS: "+text;
                var proof=ToolDeliveryProof.Capture(body,seat,57,a,b,"move_army",selector,march:march,action:cmd.ActionId)!;
                Assert(proof.MovePairVersion==1 && proof.March==march && proof.HasFullBody(body) &&
                    !proof.HasFullBody(body.Replace(extra,"")) &&
                    !proof.HasFullBody(body.Replace("F231","F232")) && proof.InputObservation==105 &&
                    proof.ReturnedObservation==108,"Receipt or march lost its original clock.");
                var replay=window.DescribeArrival(rich,b,cmd,reply,call);
                Assert(replay.Message==rich,"Repeated caution.");
            }
        });

        // Synthetic publication lag. There is no extra step between the two last player reads.
        static EmpireCompleteHumanView Waiting(int frame=233,long observation=107)
        {
            var page=View(2);
            page.Meta.SandboxFrame=frame;
            page.Meta.SeatObservationSequence=observation;
            page.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(frame);
            Actor(page).OwnCondition.HasGoToAction=false;
            return page;
        }
        run("Pending retreat route: final flag updates the existing waiting position without predicting arrival",()=>
        {
            var a=View(0);var mid=View(1);var wait=Waiting();var b=View(2);
            foreach(var u in Actor(mid).Units){u.MovementRatio=0.5f;u.MovementRatioExact=0.5m;}
            Actor(mid).OwnCondition.HasGoToAction=false;
            var cmd=Command();var ticket=Ticket();var tool=Call();
            int unchanged=0;
            Assert(!SimulationOrderToolHandler.ShouldContinueMoveArmySettlePoll(
                    Actor(wait),goal,57,Actor(mid).TileIndex,0.5f,1,ref unchanged,true) &&
                SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(2,cmd,ticket,a,wait).Outcome==
                    OrderOutcomeKind.PendingOrUnverified,"The stale publication must reach the pending loop.");
            var window=SimulationOrderToolHandler.MarchWindow.Open(a,cmd,ticket)!;
            window.Add(mid);window.Add(wait);
            string core=Core(a,b,cmd,ticket);
            Assert(window.Finish(wait,cmd,ticket,tool)==null && window.Finish(b,cmd,ticket,tool)==null,
                "Unrecorded last observation was inferred.");
            window.ObservePendingRoute(wait,b,cmd,ticket,tool,true);
            var (series,line)=window.DescribeArrival(core,b,cmd,ticket,tool);
            Assert(series is {Positions:[{Frame:226,Tile:2312},{Frame:231,Tile:2235},
                {Frame:234,Observation:108,Tile:2234}]} && line.StartsWith(core,StringComparison.Ordinal) &&
                line.Contains("At F234 your roster shows IsRetreating=true and GoTo active.") &&
                !line.Contains("arrived") && !line.Contains("T58"),"A new position or an arrival was invented.");
            var body=Pair(SimulationOrderToolHandler.WithMarchDetails(line,series,""),cmd,ticket,a,b);
            ticket.VerificationMessage=body;
            Assert(body.EndsWith("active. Arrival unconfirmed. Continue action unavailable now.",StringComparison.Ordinal) &&
                !SimulationOrderToolHandler.InitialMovePair(cmd,ticket,a,b,army,goal),"Retreat became normal history.");
            string received="SUCCESS: "+body;
            var delivery=ToolDeliveryProof.Capture(received,2,57,a,b,"move_army",selector,march:series,action:cmd.ActionId)!;
            Assert(delivery.MovePairVersion==1 && delivery.March==series && delivery.HasFullBody(received) &&
                !delivery.HasFullBody(received.Replace("F234","F233")) && delivery.ReturnedObservation==108,
                "The final emitted body or observation no longer matches.");
        });

        run("Pending retreat route: a changing counter at one position supplies neither movement nor arrival",()=>
        {
            var a=View(0);var first=Waiting(232,106);var wait=Waiting();var b=View(2);
            var cmd=Command();var ticket=Ticket();var tool=Call();
            var window=SimulationOrderToolHandler.MarchWindow.Open(a,cmd,ticket)!;
            Actor(first).GoToDestinationTurn=7;
            Actor(wait).GoToDestinationTurn=6;
            window.Add(first);
            window.ObservePendingRoute(first,wait,cmd,ticket,tool,true);
            Assert(window.Finish(wait,cmd,ticket,tool)==null,"Inactive latest read became a live route.");
            window.ObservePendingRoute(wait,b,cmd,ticket,tool,true);
            Assert(window.Finish(b,cmd,ticket,tool) is {Positions:[{Frame:226,Tile:2312},{Frame:234,Tile:2234}]},
                "Three clocks on one intermediate tile became extra steps.");
            var untouched=SimulationOrderToolHandler.MarchWindow.Open(a,cmd,ticket)!;
            untouched.Add(wait);
            untouched.ObservePendingRoute(wait,View(4),cmd,ticket,tool,true);
            Assert(untouched.Finish(View(4),cmd,ticket,tool)==null,"A later turn supplied this receipt.");
        });

        run("Pending retreat route: no bridge over mismatched goals, rosters, evidence or clocks",()=>
        {
            void Reject(Action<EmpireCompleteHumanView,EmpireCompleteHumanView>? change=null,
                Action<GameActionResultDto>? alter=null,bool usable=true,string? raw=null)
            {
                var a=View(0);var wait=Waiting();var b=View(2);
                var cmd=Command();var ticket=Ticket();
                var window=SimulationOrderToolHandler.MarchWindow.Open(a,cmd,ticket)!;
                window.Add(wait);
                change?.Invoke(wait,b);
                alter?.Invoke(ticket);
                var tool=raw==null?Call():new LlmToolCall{Id="route",Name="move_army",ArgumentsJson=raw};
                window.ObservePendingRoute(wait,b,cmd,ticket,tool,usable);
                Assert(window.Finish(View(2),Command(),Ticket(),Call())==null,"Reused a conflicting observation.");
                window.ObservePendingRoute(Waiting(),View(2),Command(),Ticket(),Call(),true);
                Assert(window.Finish(View(2),Command(),Ticket(),Call())==null,"A later read concealed a conflict.");
            }
            foreach(var change in new Action<EmpireCompleteHumanView,EmpireCompleteHumanView>[]{
                (a,b)=>Actor(a).OwnCondition.HasGoToAction=null,
                (a,b)=>Actor(a).OwnCondition.HasGoToAction=true,
                (a,b)=>Actor(b).OwnCondition.HasGoToAction=null,
                (a,b)=>Actor(a).GoToDestinationTileIndex=2235,
                (a,b)=>Actor(b).GoToDestinationTileIndex=2235,
                (a,b)=>Actor(b).OwnCondition.CanFurtherGoToAction=true,
                (a,b)=>Actor(b).IsRetreating=false,
                (a,b)=>Actor(b).IsLocked=true,
                (a,b)=>Actor(b).OwnCondition.IsLockedByBattle=true,
                (a,b)=>Actor(b).ViewerBattleSlot=0,
                (a,b)=>Actor(b).Units[0].UnitGuid=99,
                (a,b)=>Actor(b).Units[0].MovementRatioExact=null,
                (a,b)=>Actor(b).OwnCondition.OwnRosterVerified=false,
                (a,b)=>b.Military.OwnArmies.Add(Actor(b)),
                (a,b)=>b.Map.ExploredHexTiles.Last().VisibilityState="ExploredFogged",
                (a,b)=>{Actor(b).TileIndex=goal;Actor(b).Column=27;Actor(b).Row=21;},
                (a,b)=>a.Meta.SandboxFrame--,
                (a,b)=>b.Meta.SandboxFrame=a.Meta.SandboxFrame,
                (a,b)=>b.Meta.SeatObservationSequence=a.Meta.SeatObservationSequence,
                (a,b)=>b.Meta.CapturedAtUtc=a.Meta.CapturedAtUtc,
                (a,b)=>b.Meta.LoadId="other",
                (a,b)=>b.Meta.EmpireGuid++,
                (a,b)=>b.Meta.Turn++,
                (a,b)=>b.UnavailableSections.Add("Domain9.Military")
            }) Reject(change);
            Reject(usable:false);Reject(alter:r=>r.IsTimeout=true);Reject(alter:r=>r.PostOrderResponseValue=0);
            Reject(alter:r=>r.ActionId="other");Reject(alter:r=>r.PathResultStatus="Failed");
            Reject(raw:selector.Replace("27","28"));
        });

        run("Ongoing move: ordinary marker and receipt remain separate from the retreat observation",()=>
        {
            var a=View(0);var b=View(2);
            Actor(a).IsRetreating=Actor(b).IsRetreating=false;
            var cmd=Command();var reply=Ticket();
            string line=Core(a,b,cmd,reply);
            var window=SimulationOrderToolHandler.MarchWindow.Open(a,cmd,reply)!;
            window.Add(b);
            var (march,unchanged)=window.DescribeArrival(line,b,cmd,reply,Call());
            string text=Pair(SimulationOrderToolHandler.WithMarchDetails(unchanged,march,""),cmd,reply,a,b);
            reply.VerificationMessage=text;
            Assert(unchanged==line && !text.Contains("IsRetreating") &&
                text.EndsWith("Continue action unavailable now."+marker,StringComparison.Ordinal) &&
                SimulationOrderToolHandler.InitialMovePair(cmd,reply,a,b,army,goal),
                "Existing non-retreat marker guard changed.");
        });

        run("Ongoing move: changed counter, speed, new turn allowance and same position prove no extra step",()=>
        {
            var prior=View(2);var later=View(3);var held=View(4);
            Assert(Actor(prior).TileIndex==Actor(later).TileIndex && Actor(later).TileIndex==Actor(held).TileIndex &&
                Actor(later).MovementSpeed==2 && Actor(held).MovementSpeed==4 &&
                HumankindArena.PlayerScope.ArmyReadinessOptions.Continuing(later) is {Length:0} &&
                HumankindArena.PlayerScope.ArmyReadinessOptions.Continuing(held) is [{ArmyGuid:2599}] &&
                EnginePanelInspector.ArmyPathTime(later,Actor(later)).Contains("DestinationTurn=5") &&
                EnginePanelInspector.ArmyPathTime(held,Actor(held)).Contains("DestinationTurn=3") &&
                FoundingMovement.MoveOrderLine(later,held,army,goal)=="","Time change became a submitted order.");
            var ctx=SimulationOrderToolHandler.MarchWindow.Open(View(0),Command(),Ticket())!;
            ctx.Add(held);
            Assert(ctx.Finish(held,Command(),Ticket(),Call())==null,"A held turn became a same-order sample.");
        });

        run("Ongoing move: reject other selectors, incomplete clocks, ambiguous markers, stale rosters and mixed statuses",()=>
        {
            var baseLine=Core(View(0),View(2),Command(),Ticket());
            void Unchanged(Action<EmpireCompleteHumanView,EmpireCompleteHumanView>? edit=null,
                Action<GameActionResultDto>? ticket=null,string? raw=null,string? supplied=null)
            {
                var a=View(0);var b=View(2);
                var cmd=Command();var reply=Ticket();
                edit?.Invoke(a,b);
                var window=SimulationOrderToolHandler.MarchWindow.Open(a,cmd,reply)!;
                window.Add(View(1));window.Add(b);
                ticket?.Invoke(reply);
                string content=supplied??baseLine;
                var chosen=raw==null?Call():new LlmToolCall{Id="route",Name="move_army",ArgumentsJson=raw};
                Assert(window.DescribeArrival(content,b,cmd,reply,chosen).Message==content,"Unverified retreat cue.");
            }
            foreach(var change in new Action<EmpireCompleteHumanView,EmpireCompleteHumanView>[]{
                (a,b)=>Actor(a).IsRetreating=false, (a,b)=>Actor(b).IsRetreating=false,
                (a,b)=>Actor(b).IsLocked=true, (a,b)=>Actor(a).IsAutoExplore=true,
                (a,b)=>Actor(b).OwnCondition.IsLockedByBattle=true, (a,b)=>Actor(b).ViewerBattleSlot=0,
                (a,b)=>Actor(a).NativeBattleIndex=0, (a,b)=>Actor(a).State="Ransacking",
                (a,b)=>Actor(b).State="Idle ", (a,b)=>Actor(a).GoToDestinationTurn=1,
                (a,b)=>Actor(b).GoToDestinationTurn=int.MaxValue, (a,b)=>Actor(b).GoToDestinationTurn=null,
                (a,b)=>Actor(a).OwnCondition.HasGoToAction=true, (a,b)=>Actor(b).OwnCondition.HasGoToAction=null,
                (a,b)=>Actor(b).OwnCondition.CanFurtherGoToAction=true,
                (a,b)=>Actor(a).OwnCondition.CanFurtherGoToAction=null,
                (a,b)=>Actor(b).OwnCondition.OwnRosterVerified=false, (a,b)=>Actor(b).Units[0].UnitGuid=99,
                (a,b)=>Actor(b).Units[0].MovementRatioExact=null, (a,b)=>Actor(b).Units[1].MovementRatio=0.1f,
                (a,b)=>Actor(b).MovementSpeed=4, (a,b)=>b.Military.OwnArmiesTotalCount++,
                (a,b)=>Cell(b).VisibleArmyGuid=army, (a,b)=>Cell(b).VisibleArmyGuid=900,
                (a,b)=>Cell(a).VisibleArmyGuid=0, (a,b)=>b.Map.ExploredHexTiles[0].VisibleArmyGuid=army,
                (a,b)=>b.Map.ExploredHexTiles.Last().VisibilityState="ExploredFogged",
                (a,b)=>b.Map.ExploredHexTiles.Add(Cell(b)),
                (a,b)=>a.Military.OwnSquadrons.Add(new(){Units=[new(){UnitGuid=7101}]}),
                (a,b)=>b.Military.VisibleForeignArmies.Add(new(){ArmyGuid=984,TileIndex=2234}),
                (a,b)=>{b.Military.OwnArmies.Add(new(){ArmyGuid=99,OwnerEmpireIndex=2,TileIndex=2234});b.Military.OwnArmiesTotalCount++;},
                (a,b)=>b.Meta.GameId="other", (a,b)=>b.Meta.LoadId="other",
                (a,b)=>b.Meta.SeatObservationSequence=106, (a,b)=>b.Meta.CapturedAtUtc=a.Meta.CapturedAtUtc,
                (a,b)=>b.Meta.EmpireIndex=1, (a,b)=>b.Meta.Turn=58, (a,b)=>b.Meta.EmpireGuid++,
                (a,b)=>b.UnavailableSections.Add("Domain9.Military")
            }) Unchanged(change);
            Unchanged(ticket:r=>r.PathResultStatus="Failed"); Unchanged(ticket:r=>r.PathResultStatus=null!);
            Unchanged(ticket:r=>r.IsTimeout=true); Unchanged(ticket:r=>r.PostOrderResponseValue=0);
            Unchanged(ticket:r=>r.ActionId="other");
            Unchanged(raw:selector.Replace("2599","2600")); Unchanged(raw:selector.Replace("27","28"));
            Unchanged(raw:selector.Replace(":6}",":3}")); Unchanged(supplied:"unrelated");
            Unchanged(supplied:baseLine+"\nOther"); Unchanged(supplied:baseLine.Replace("2599","9999"));
            Unchanged(supplied:baseLine.Replace("(30,29)","(31,29)"));
        });
    }
}
