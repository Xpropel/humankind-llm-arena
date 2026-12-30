using System.Reflection;
using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunFinalExploreChangeTests(Action<string,Action> run)
    {
        const int turn=12,seat=1;
        const long sequence=15;
        const string tool="auto_explore";
        const string enabled="auto_explore armyId=33 AutoExplore=False->True verified=1 F30";

        static EmpireCompleteHumanView Page(bool on,int frame)
        {
            var v=FieldView(seat);
            var m=v.Meta;
            m.IsAlive=true;m.BridgeVersion="0.6.20";m.EmpireGuid=810;m.Turn=turn;m.SandboxFrame=frame;
            m.SeatObservationSequence=frame+17;m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(frame);
            var army=v.Military.OwnArmies.Single();
            army.IsAutoExplore=on;army.State="Idle";army.TerritoryIndex=7;
            army.OwnCondition=new(){OwnRosterVerified=true,IsLockedByBattle=false,AwakeState="Awake"};
            army.UnitsTotalCount=army.Units.Count;
            v.Military.OwnArmies.Add(new(){OwnerEmpireIndex=seat,ArmyGuid=35,TileIndex=1,Column=1,Row=0,
                UnitsTotalCount=1,Units=[new(){UnitGuid=36}],OwnCondition=new(){OwnRosterVerified=true}});
            v.Military.OwnArmyCount=v.Military.OwnArmiesTotalCount=2;
            var home=v.Map.ExploredHexTiles[0];
            home.VisibleArmyGuid=33;home.TerritoryIndex=7;home.NodeFlags="Stoppable";
            home.Neighbors=[new(){Direction="SE",TileIndex=12,Column=0,Row=1}];
            v.Map.ExploredHexTiles[1].VisibleArmyGuid=35;
            return v;
        }

        static GameActionResultDto Accepted(GameActionCommandDto cmd,string order)=>new(){
            ActionId=cmd.ActionId,ActionType=cmd.ActionType,OrderType=order,OrderResponse="Valid",
            PostOrderResponse="Valid",PostOrderResponseValue=1,Succeeded=true,OutcomeKind=OrderOutcomeKind.Applied};

        static (EmpireCompleteHumanView Input,ToolProcessOutcome Result) Pair(bool on=true)
        {
            var a=Page(!on,27);var b=Page(on,30);
            b.Military.OwnArmies[0].Units.Reverse();
            var args=new Dictionary<string,string>{{"armyId","33"},{"enabled",on?"true":"false"}};
            var cmd=SimulationOrderToolHandler.TranslateToBridgeCommand("synthetic-toggle",tool,args,a).Cmd!;
            var ticket=Accepted(cmd,"OrderToggleAutoExplore");
            var verified=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(seat,cmd,ticket,a,b);
            Assert(verified.Outcome==OrderOutcomeKind.Applied &&
                verified.Feedback.EndsWith("This confirms the setting only. Check movement separately.",StringComparison.Ordinal),
                "The test toggle needs a real setting-only verification.");
            ticket.VerificationMessage=verified.Feedback;
            return (a,new(true,"SUCCESS: "+verified.Feedback,[(cmd,ticket)],b,
                TargetKey:ToolSessionContext.BuildTargetScopeKey(TurnToolCatalog.AllSpecs[tool],args)));
        }

        static FinalToolObservation[] Capture(EmpireCompleteHumanView a,ToolProcessOutcome result)
        {
            var facts=new FinalBatchObservations();
            facts.Observe(sequence,seat,turn,tool,a,result);
            return facts.For(sequence,result.UpdatedView);
        }

        static string Show(params FinalToolObservation[] rows) =>
            StrategicNotebookPromptRenderer.RenderForPrompt(new EmpireStrategicNotebookDto{
                EmpireIndex=seat,GameId="unit-test",LoadId="current",LastUpdatedTurn=turn,FinalBatch=rows.ToList()});

        run("Final explore: both setting changes survive a round trip without action text or a movement claim",()=>{
            foreach(bool on in new[]{false,true}){
                var (a,result)=Pair(on);
                var row=Capture(a,result).Single();
                var json=JsonSerializer.Serialize(row);
                var restored=JsonSerializer.Deserialize<FinalToolObservation>(json)!;
                string text=Show(restored);
                Assert(restored==row && row.ArmyId==33 && text.Contains(on?enabled:
                    "auto_explore armyId=33 AutoExplore=True->False verified=1 F30") &&
                    text.Contains("Prior observations only.") && !text.Contains("arrived") && !text.Contains("in-transit") &&
                    !json.Contains("synthetic-toggle") && !json.Contains("SUCCESS") && !json.Contains("Terr#") &&
                    !json.Contains("unit-test") && !json.Contains("SeatObservationSequence"),
                    "Lost a setting transition or copied unrelated information into the final batch.");
            }
        });

        run("Final explore: two two-item queue edits, a toggle and notes share one ending batch",()=>{
            var (a,result)=Pair();
            var facts=new FinalBatchObservations();
            void Build(int start,int end,ulong id,string left,string right)
            {
                var b=Page(false,start);var z=Page(false,end);
                b.Settlements=[new(){SettlementGuid=id,TileIndex=14,Column=2,Row=1,ObservedConstructionQueueLength=0}];
                z.Settlements=[new(){SettlementGuid=id,TileIndex=14,Column=2,Row=1,ObservedConstructionQueueLength=2}];
                var orders=new List<(GameActionCommandDto,GameActionResultDto)>();
                foreach(string item in new[]{left,right}){
                    var cmd=new GameActionCommandDto{ActionId="enqueue-"+item,ActionType="enqueue_construction",
                        Parameters=new(){{"settlementGuid",id.ToString()},{"constructibleName",item},{"atTop","false"}}};
                    z.Settlements[0].ConstructionQueue.Add(new(){ConstructionId=id*10+(ulong)orders.Count,
                        DefinitionName=item,QueueIndex=orders.Count,TargetTileIndex=-1,TargetColumn=-1,TargetRow=-1});
                    orders.Add((cmd,Accepted(cmd,"OrderEnqueueConstructible")));
                }
                facts.Observe(sequence,seat,turn,"city_queue",b,new(true,"queue",orders,z));
            }
            Build(21,24,81,"Granary","Library");
            Build(24,27,82,"Market","Workshop");
            facts.Observe(sequence,seat,turn,tool,a,result);
            var gate=result.UpdatedView;
            facts.Observe(sequence,seat,turn,"save_notes",gate,new(true,"notes",[],gate));
            var rows=facts.For(sequence,gate);
            var (book,_)=EmpireStrategicMemoryStore.UpdateNotebookWithDiagnostics(null,gate,turn,
                turnNote:"End",isEndTurnSummary:true,finalBatch:rows);
            string text=StrategicNotebookPromptRenderer.RenderForPrompt(book);
            Assert(rows.Length==3 && rows.Sum(x=>x.Verified)==5 &&
                text.Contains("cityId=81 queued=[0]=Granary,[1]=Library queueSize=2 verified=2 F24 | "+
                    "city_queue cityId=82 queued=[0]=Market,[1]=Workshop queueSize=2 verified=2 F27 | "+enabled),
                "The setting displaced a queue row or repeated the notes.");
            facts.Observe(sequence+1,seat,turn,"save_notes",gate,new(true,"notes",[],gate));
            Assert(facts.For(sequence,gate).Length==0 && facts.For(sequence+1,gate).Length==0,
                "A later batch borrowed an earlier toggle.");
        });

        run("Final explore: reject absent, ambiguous, moved or changed own observations on either side",()=>{
            Action<EmpireCompleteHumanView>[] changes=[
                v=>v.Meta.EmpireGuid=0,v=>v.Meta.EmpireGuid++,v=>v.Meta.EmpireIndex++,v=>v.Meta.Turn++,
                v=>v.Meta.GameId="different",v=>v.Meta.LoadId="other",v=>v.Meta.BridgeVersion="0.6.19",
                v=>v.Meta.IsAlive=false,v=>v.Meta.WorldSeed=1,v=>v.Meta.NumberOfMajorEmpires--,
                v=>v.Meta.WorldWrap=!v.Meta.WorldWrap,v=>v.Meta.SeatObservationSequence=null,
                v=>v.Meta.CapturedAtUtc=default,v=>v.Meta.CapturedAtUtc=v.Meta.CapturedAtUtc.ToOffset(TimeSpan.FromHours(1)),
                v=>v.UnavailableSections.Add("Domain9.Military"),v=>v.Map.HexTilesIncluded=false,
                v=>v.Map.ExploredHexTiles[0].VisibleArmyGuid=0,v=>v.Map.ExploredHexTiles[0].VisibleArmyGuid=35,
                v=>v.Map.ExploredHexTiles[0].VisibilityState="Detected",v=>v.Map.ExploredHexTiles[0].VisibilityState="ExploredFogged",
                v=>v.Map.ExploredHexTiles[0].TerritoryIndex++,v=>v.Map.ExploredHexTiles[1].VisibleArmyGuid=33,
                v=>v.Map.ExploredHexTiles[1].TileIndex=0,v=>v.Map.ExploredHexTiles[1].Column=0,
                v=>v.Military.OwnArmyCount--,v=>v.Military.OwnArmiesTotalCount++,
                v=>v.Military.OwnArmies[0].OwnerEmpireIndex++,v=>v.Military.OwnArmies[0].IsAutoExplore=null,
                v=>v.Military.OwnArmies[0].OwnCondition.OwnRosterVerified=null,
                v=>v.Military.OwnArmies[0].OwnCondition.OwnRosterVerified=false,
                v=>v.Military.OwnArmies[0].UnitsTotalCount++,v=>v.Military.OwnArmies[0].Units[0].UnitGuid=39,
                v=>v.Military.OwnArmies[0].Units[0].UnitGuid=v.Military.OwnArmies[0].Units[1].UnitGuid,
                v=>v.Military.OwnArmies[1].ArmyGuid=33,v=>v.Military.OwnArmies[1].TileIndex=0,
                v=>v.Military.OwnArmies[1].Units[0].UnitGuid=31,v=>v.Military.OwnSquadrons[0].Units[0].UnitGuid=32,
                v=>v.Military.VisibleForeignArmies[0].TileIndex=0,v=>v.Military.VisibleForeignArmies[0].ArmyGuid=33
            ];
            foreach(bool prior in new[]{false,true})
            for(int i=0;i<changes.Length;i++){
                var (a,r)=Pair();
                changes[i](prior?a:r.UpdatedView);
                Assert(Capture(a,r).All(x=>x.Exploration==null && x.ArmyId==null),$"Side {prior}, mutation {i}.");
            }
            var (input,outcome)=Pair();
            var end=outcome.UpdatedView;
            end.Military.OwnArmies[0].Column=end.Military.OwnArmies[0].TileIndex=2;
            end.Map.ExploredHexTiles[0].VisibleArmyGuid=0;end.Map.ExploredHexTiles[2].VisibleArmyGuid=33;
            end.Map.ExploredHexTiles[2].TerritoryIndex=7;end.Military.VisibleForeignArmies.Clear();
            Assert(Capture(input,outcome).Single().Exploration==null,"Moved formation acquired a stationary summary.");
        });

        run("Final explore: require one matching applied ticket, exact target, chronology and setting-only text",()=>{
            for(int i=0;i<33;i++){
                var (a,r)=Pair();
                var b=r.UpdatedView;
                var (cmd,ticket)=r.AuditedActions.Single();
                switch(i){
                    case 0:ticket.ActionId="wrong";break;
                    case 1:ticket.OrderType="OrderGoTo";break;
                    case 2:ticket.ActionType=cmd.ActionType="move_army";break;
                    case 3:ticket.OutcomeKind=OrderOutcomeKind.PendingOrUnverified;break;
                    case 4:ticket.OrderResponse="Invalid";break;
                    case 5:ticket.PostOrderResponse="Invalid";break;
                    case 6:ticket.PostOrderResponseValue=0;break;
                    case 7:ticket.IsTimeout=true;break;
                    case 8:ticket.FailureCode="NotApplied";break;
                    case 9:ticket.EngineFailureFlags=["Locked"];break;
                    case 10:cmd.Parameters["enabled"]="false";break;
                    case 11:cmd.Parameters["armyGuid"]="033";break;
                    case 12:cmd.Parameters["other"]="33";break;
                    case 13:cmd.Parameters["enabled"]="True";break;
                    case 14:r=r with{TargetKey="auto_explore:35:true"};break;
                    case 15:r=r with{TargetKey="auto_explore:33:false"};break;
                    case 16:r=r with{ErrorCode="PendingOrUnverified"};break;
                    case 17:r=r with{Feedback="notice\n"+r.Feedback};break;
                    case 18:ticket.VerificationMessage+=" extra";r=r with{Feedback="SUCCESS: "+ticket.VerificationMessage};break;
                    case 19:r.AuditedActions.Add((new(){ActionId="two",ActionType=cmd.ActionType},
                        Accepted(new(){ActionId="two",ActionType=cmd.ActionType},ticket.OrderType)));break;
                    case 20:b.Meta.SeatObservationSequence=a.Meta.SeatObservationSequence;break;
                    case 21:b.Meta.CapturedAtUtc=a.Meta.CapturedAtUtc;break;
                    case 22:b.Meta.SandboxFrame=a.Meta.SandboxFrame;break;
                    case 23:a.Military.OwnArmies[0].IsAutoExplore=true;break;
                    case 24:b.Military.OwnArmies[0].IsAutoExplore=false;break;
                    case 25:ticket.VerificationMessage="";break;
                    case 26:ticket.Succeeded=false;break;
                    case 27:r=r with{Succeeded=false};break;
                    case 28:r=r.AppendTurnAlert("extra") with{Feedback=r.Feedback};break;
                    case 29:r=r.PrependReadAlert("extra") with{Feedback=r.Feedback};break;
                    case 30:ticket.ValidationReadings=[new(){Accepted=false}];break;
                    case 31:ticket.ValidationFrame=b.Meta.SandboxFrame;break;
                    case 32:ticket.ValidationStatus="Rechecked";break;
                }
                Assert(Capture(a,r).All(x=>x.Exploration==null && x.ArmyId==null),$"Bad ticket or clock {i}.");
            }
        });

        run("Final explore: end-turn scope may advance but cannot backdate or change the owner",()=>{
            var (a,r)=Pair();
            var facts=new FinalBatchObservations();
            facts.Observe(sequence,seat,turn,tool,a,r);
            var later=Page(false,31);
            Assert(Show(facts.For(sequence,later)).Contains(enabled),"A later state rewrote an earlier observation.");
            later.Meta.EmpireGuid++;
            Assert(facts.For(sequence,later).Single().Exploration==null,"Changed closing owner.");
            later=Page(true,31);later.Meta.SeatObservationSequence=r.UpdatedView.Meta.SeatObservationSequence;
            Assert(facts.For(sequence,later).Single().Exploration==null,"Reused observation at another frame.");
            later=Page(true,31);later.Meta.CapturedAtUtc=r.UpdatedView.Meta.CapturedAtUtc;
            Assert(facts.For(sequence,later).Single().Exploration==null,"Frame advanced without time.");
            later=Page(true,31);later.Meta.LoadId="other";
            Assert(facts.For(sequence,later).Length==0,"Cross-load history.");
        });

        run("Final explore: original row bytes stay stable and the new detail participates in the same binding",()=>{
            var (a,r)=Pair();
            var actual=Capture(a,r).Single();
            var old=new FinalToolObservation(turn,seat,30,tool,1);
            var shape=new {old.Turn,old.Seat,old.Frame,old.Tool,old.Verified,old.EventId,old.Choice,
                old.NextCulture,old.Selection,old.CityId,old.QueueLength,old.OriginalSlot,old.RequestedSlot,
                old.RemovedFromQueue,old.NotSubmitted,old.QueueStop,old.QueueChanges,old.ArmyId,
                old.ObservedX,old.ObservedY,old.TargetX,old.TargetY};
            Assert(JsonSerializer.SerializeToUtf8Bytes(old).SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(shape)) &&
                Show(old).Contains("auto_explore verified=1 F30"),"Changed the historical envelope.");
            // Exercise the internal digest and display checks in memory. No notebook file is read or written.
            var scope=typeof(EmpireStrategicMemoryStore).Assembly.GetType("HumankindArena.CliHost.FinalBatchScope",true)!;
            const BindingFlags flags=BindingFlags.NonPublic|BindingFlags.Static;
            var recordMethod=scope.GetMethod("Record",flags)!;
            var checkMethod=scope.GetMethod("Check",flags)!;
            var m=r.UpdatedView.Meta;
            EmpireStrategicNotebookDto Bound(FinalToolObservation row){
                var book=new EmpireStrategicNotebookDto{GameId=m.GameId,LoadId=m.LoadId,EmpireIndex=seat};
                recordMethod.Invoke(null,[book,"synthetic-run",m,turn,true,new[]{row}]);
                return JsonSerializer.Deserialize<EmpireStrategicNotebookDto>(JsonSerializer.Serialize(book))!;
            }
            bool Display(EmpireStrategicNotebookDto book,int offset=1,string dir="synthetic-run"){
                var next=Page(false,41);
                next.Meta.Turn=turn+offset;
                checkMethod.Invoke(null,[book,dir,next.Meta,true]);
                return book.FinalBatch is {Count:1} && book.FinalBatchBinding is {Length:64};
            }
            Assert(Display(Bound(old)) && Display(Bound(actual)) && !Display(Bound(actual),2) &&
                !Display(Bound(actual),1,"different-run"),"Broken scope or stale display.");
            var tampered=Bound(actual);
            tampered.FinalBatch![0]=actual with{Exploration=actual.Exploration! with{Before=true,After=false}};
            Assert(!Display(tampered),"A changed pair reused the old digest.");
            var detail=actual.Exploration!;
            foreach(var broken in new[]{detail with{Before=null},detail with{After=null},detail with{Before=true},
                detail with{Turn=turn+1},detail with{Seat=seat+1},detail with{Frame=32},detail with{Army=35}}){
                var row=actual with{Exploration=broken};
                Assert(!Show(row).Contains("armyId=") && !Display(Bound(row)),"An incomplete detail was rebound.");
            }
        });
    }
}
