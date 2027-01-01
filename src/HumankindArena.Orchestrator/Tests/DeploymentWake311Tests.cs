using System.Reflection;
using System.Text.Json.Nodes;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunDeploymentWake311Tests(Action<string,Action> run)
    {
        const ArenaMatchRunner.WakeUpWaveKind tactical=ArenaMatchRunner.WakeUpWaveKind.Tactical;
        static EmpireCompleteHumanView Page(List<int>? area,int step=1,int seat=1)=>
            DeploymentPage311(area,seat,step);
        static ReplyFrame.Signal Signal(EmpireCompleteHumanView v)=>ReplyFrame.Describe(v)!;
        static LlmCallAuditRecord Call(EmpireCompleteHumanView v,DynamicToolPaletteSnapshot menu,int round=1)=>
            new(){Succeeded=true,ParseSucceeded=true,WireMatches=true,HttpStatusCode=200,PhaseKind="WakeUp",
                SubPhase=3,SubPhaseIndex=3,Round=round,Turn=v.Meta.Turn,EmpireIndex=v.Meta.EmpireIndex,
                ActiveTools=[..menu.ActiveToolNames]};
        static void Show(DeploymentWake.Batch batch,EmpireCompleteHumanView v,int round=1)
        {
            var menu=DeploymentPalette311(v);
            batch.Observe(v,menu,Call(v,menu,round),true,default);
        }
        static DeploymentWake Seen(EmpireCompleteHumanView v)
        {
            var history=new DeploymentWake();
            var batch=new DeploymentWake.Batch();
            Show(batch,v);
            Assert(batch.Latest.Length==1,"The active player's actual deployment option was not retained.");
            history.Commit(v.Meta.EmpireIndex,batch);
            return history;
        }

        run("R311 deployment wake distinguishes new locations from ordering, loss and reappearance",()=>{
            var a=Page([0,1,2],0);
            var before=Signal(a);
            var history=Seen(a);
            foreach(var next in new[]{Page([2,1,0]),Page([1,2]),Page([0]),Page(null),Page([]),Page([1,1,2])})
            {
                var probe=Signal(next);
                Assert(probe.Signature==before.Signature && !history.Changed(1,probe,tactical),
                    "An area permutation, loss or duplicate restarted a wake.");
            }
            var replacement=Page([0,1,3]);
            Assert(Signal(replacement).Signature==before.Signature && history.Changed(1,Signal(replacement),tactical),
                "A new battle-only location of equal list size was missed.");
            var batch=new DeploymentWake.Batch();
            Show(batch,replacement);
            history.Commit(1,batch);
            foreach(var v in new[]{Page([1,2,3],2),Page([2,1,0],3),Page([3],4)})
                Assert(!history.Changed(1,Signal(v),tactical),"A location already offered in this cycle was replayed.");
        });

        run("R311 deployment wake accepts a first new placement after unknown or empty input",()=>{
            foreach(var v in new[]{Page(null,0),Page([],0),Page([0],0)})
            {
                var history=Seen(v);
                Assert(!history.Changed(1,Signal(Page([0])),tactical) && !history.Changed(1,Signal(Page(null)),tactical) &&
                    history.Changed(1,Signal(Page([1])),tactical),"The unit's origin was treated as a placement.");
                var occupied=Page([1]);
                occupied.Military.ActiveBattles[0].BattleUnits.Add(new(){IsVisibleToViewer=true,TileIndex=1,
                    EmpireIndex=1,Column=1,Row=0});
                Assert(!history.Changed(1,Signal(occupied),tactical),"An unmatched marker authorized a new wake.");
            }
        });

        run("R311 deployment wake ignores ambiguous identity, old clocks and unavailable placement evidence",()=>{
            var history=Seen(Page([],0));
            for(int i=0;i<24;i++)
            {
                var v=Page([1]);var b=v.Military.ActiveBattles[0];var t=b.ViewerTurn;
                switch(i)
                {
                    case 0:v.Meta.LoadId="other";break;
                    case 1:v.Meta.GameId="other";break;
                    case 2:v.Meta.Turn++;break;
                    case 3:b.BattleGuid=77;break;
                    case 4:t.CurrentTurn++;break;
                    case 5:b.CurrentRound=b.Report.RoundCount=0;break;
                    case 6:b.ViewerBattleSlot=1;break;
                    case 7:b.Report.Warnings.Add(BattleReportReadings.PartialRoster);break;
                    case 8:t.DeploymentReady=true;break;
                    case 9:t.AutoDeploy=null;break;
                    case 10:t.OwnContenderVerified=null;break;
                    case 11:t.ForceAIControl=true;break;
                    case 12:v.UnavailableSections.Add("Domain9.Military");break;
                    case 13:v.Meta.SeatObservationSequence=12;break;
                    case 14:v.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(12);break;
                    case 15:v.Meta.SandboxFrame-=2;break;
                    case 16:v.Map.ExploredHexTiles[1].VisibilityState="ExploredFogged";break;
                    case 17:v.Meta.BridgeVersion="0.6.19";break;
                    case 18:v.Military.ActiveBattles.Add(b);break;
                    case 19:t.EmpireIndex=2;break;
                    case 20:b.Report.Units.Add(b.Report.Units.Single());break;
                    case 21:t.VisibleArenaTiles.Remove(1);break;
                    case 22:b.Report.Units[0].Column=2;break;
                    case 23:t.RequireManualBattles=false;break;
                }
                var sample=Signal(Page([1])) with {Deployments=DeploymentWake.Read(v)};
                Assert(!history.Changed(1,sample,tactical),"An invalid deployment provided retry evidence: "+i);
            }
            var next=Signal(Page([1]));
            Assert(!history.Changed(1,Signal(Page([1],1,2)),tactical) && !history.Changed(2,next,tactical) &&
                !history.Changed(1,next with {HasNonBattleMandatory=true},tactical) &&
                !history.Changed(1,next,ArenaMatchRunner.WakeUpWaveKind.None) &&
                !history.Changed(1,next,ArenaMatchRunner.WakeUpWaveKind.Regular),
                "An ordinary choice, denied wave or another seat gained an extra attempt.");
        });

        run("R311 deployment wake records every successful menu in one response session",()=>{
            var batch=new DeploymentWake.Batch();
            var history=new DeploymentWake();
            Show(batch,Page([1],0));
            Show(batch,Page([2],1),2);
            Show(batch,Page([],2),3);
            Assert(!history.Changed(1,Signal(Page([3],3)),tactical),"A pending worker modified coordinator state.");
            history.Commit(1,batch);
            Assert(!history.Changed(1,Signal(Page([1,2],3)),tactical) &&
                history.Changed(1,Signal(Page([2,3],3)),tactical),"A later menu was forgotten or a fresh site suppressed.");
            var other=new DeploymentWake.Batch();
            Show(other,Page([3],3,2));
            history.Commit(2,other);
            Assert(history.Changed(1,Signal(Page([3],4)),tactical) &&
                !history.Changed(2,Signal(Page([3],4,2)),tactical),"Seat histories crossed.");
        });

        run("R311 deployment wake does not arm from a failed, cancelled, missing or inconsistent menu",()=>{
            for(int i=0;i<15;i++)
            {
                var batch=new DeploymentWake.Batch();
                var v=Page([1],1);var menu=DeploymentPalette311(v);var call=Call(v,menu);
                var fn=(JsonObject)menu.OpenAiTools[menu.ActiveToolNames.IndexOf("battle_command")];
                var fields=fn["function"]!["parameters"]!["properties"]!;
                switch(i)
                {
                    case 0:call.Succeeded=false;break;
                    case 1:call.ParseSucceeded=false;break;
                    case 2:call.WireMatches=false;break;
                    case 3:call.HttpStatusCode=503;break;
                    case 4:call.Round=2;break;
                    case 5:call.ActiveTools.Remove("battle_command");break;
                    case 6:fields["battleId"]!["enum"]=new JsonArray("71");break;
                    case 7:fields["action"]!["enum"]=new JsonArray("end_deployment");break;
                    case 8:fields["action"]!["description"]="Actions now available by battle. 71 end_deployment.";break;
                    case 9:call.PhaseKind="Interactive";break;
                    case 10:call.EmpireIndex=2;break;
                    case 11:call.Turn++;break;
                    case 14:call.OutputCapExceeded=true;break;
                }
                batch.Observe(v,menu,call,i!=12,new CancellationToken(i==13));
                Assert(batch.Latest.Length==0 && batch.Shown.Count==0,"Unverified menu counted: "+i);
                var history=Seen(Page([],0));
                history.Commit(1,batch);
                Assert(!history.Changed(1,Signal(Page([1],2)),tactical),"An unconfirmed dispatch could loop.");
            }
        });

        run("R311 deployment wake binds the extra opportunity to the compact observation of the same cycle",()=>{
            const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
            var runner=new ArenaMatchRunner(new(){TacticalWakeUpRounds=8},null!,null!,null!);
            var live=typeof(ArenaMatchRunner).GetMethod("LiveWake",flags)!;
            var state=Activator.CreateInstance(live.GetParameters()[4].ParameterType,true)!;
            FieldInfo Field(string name)=>state.GetType().GetField(name,flags)!;
            var last=(Dictionary<int,string>)Field("Last").GetValue(state)!;
            var retries=(Dictionary<int,string>)Field("TacticalRetrySignature").GetValue(state)!;
            var history=(DeploymentWake)Field("Deployment").GetValue(state)!;
            var initial=Page([],0);var batch=new DeploymentWake.Batch();
            Show(batch,initial);history.Commit(1,batch);
            last[1]=Signal(initial).Signature;
            var compact=Page([1],2);
            compact.Map.HexTilesIncluded=false;
            compact.Map.ExploredHexTiles.Clear();
            var m=compact.Meta;var signal=Signal(compact);
            var probe=signal.Deployments.Single();
            bool Admit(EmpireCompleteHumanView full,params DeploymentWake.Area[] areas)
            {
                var scan=new ReplyFrame(m.GameId,m.LoadId,m.SandboxFrame,m.CapturedAtUtc,false,
                    new Dictionary<int,ReplyFrame.Signal?>{{1,signal with {Deployments=areas}}});
                return live.Invoke(runner,[scan,full,1,m.Turn,state,false,1,3])!=null;
            }
            Assert(Admit(Page([1],3)),"A missing deployment probe removed the existing tactical retry.");
            retries[1]=last[1];
            var backward=Page([1],3);
            backward.Meta.SeatObservationSequence=13;
            var changedFrame=Page([1],2);changedFrame.Meta.SandboxFrame++;
            var changedTime=Page([1],2);changedTime.Meta.CapturedAtUtc=m.CapturedAtUtc.AddTicks(1);
            Assert(probe.Observation==14 && !Admit(backward,probe) && !Admit(changedFrame,probe) &&
                !Admit(changedTime,probe),"An older or inconsistent observation supplied an extra deployment wake.");
            Assert(Admit(Page([1],2),probe) && Admit(Page([1],3),probe),
                "An exact observation reuse or a fresh update was rejected.");
            var key=probe.Key;
            foreach(var other in new[]{key with {Seat=2},key with {Battle=71},
                key with {BattleTurn=key.BattleTurn+1},key with {Round=key.Round+1}})
            {
                var foreign=probe with {Key=other};
                Assert(!Admit(Page([1],3),foreign) && Admit(Page([1],3),foreign,probe),
                    "A different seat, battle or phase supplied or blocked this cycle's observation.");
            }
            Assert(!Admit(Page([1],3)) && !Admit(Page([1],3),probe,probe),
                "Missing or duplicate cycle evidence supplied an extra deployment wake.");
            var newBattle=Page([1],3);newBattle.Military.ActiveBattles.Single().BattleGuid=71;
            var newPhase=Page([1],3);newPhase.Military.ActiveBattles.Single().ViewerTurn.CurrentTurn++;
            Assert(Admit(newBattle,probe) && Admit(newPhase,probe),
                "The deployment exception blocked an ordinary new battle or phase signature.");
        });

        run("R311 deployment wake rechecks the actual full menu after compact selection within existing limits",()=>{
            const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
            var runner=new ArenaMatchRunner(new(){TacticalWakeUpRounds=8},null!,null!,null!);
            var select=typeof(ArenaMatchRunner).GetMethod("SelectWake",flags)!;
            var live=typeof(ArenaMatchRunner).GetMethod("LiveWake",flags)!;
            var state=Activator.CreateInstance(select.GetParameters()[4].ParameterType,true)!;
            FieldInfo Field(string name)=>state.GetType().GetField(name,flags)!;
            var last=(Dictionary<int,string>)Field("Last").GetValue(state)!;
            var retries=(Dictionary<int,string>)Field("TacticalRetrySignature").GetValue(state)!;
            var history=(DeploymentWake)Field("Deployment").GetValue(state)!;
            var first=Page([],0);var batch=new DeploymentWake.Batch();
            Show(batch,first);history.Commit(1,batch);
            last[1]=Signal(first).Signature;
            var compact=Page([1]);
            compact.Map.HexTilesIncluded=false;
            compact.Map.ExploredHexTiles.Clear();
            var m=compact.Meta;var signal=Signal(compact);
            var scan=new ReplyFrame(m.GameId,m.LoadId,m.SandboxFrame,m.CapturedAtUtc,false,
                new Dictionary<int,ReplyFrame.Signal?>{{1,signal}});
            object? Probe()=>select.Invoke(runner,[scan,signal,1,m.Turn,state,false,1,3]);
            object? Full(EmpireCompleteHumanView v)=>live.Invoke(runner,[scan,v,1,m.Turn,state,false,1,3]);
            Assert(signal.Signature==last[1] && Probe()!=null && Full(Page([],2))!=null,
                "The existing one tactical retry was removed.");
            retries[1]=last[1];
            Field("TacticalWaves").SetValue(state,2);
            Assert(Probe()!=null && Full(Page([],2))==null && Full(Page([1],2))!=null &&
                Full(Page([1,1],2))==null,"The probe alone authorized a wave, or a real new choice was lost.");
            Field("TacticalWaves").SetValue(state,3);
            Assert(Probe()==null && Full(Page([1],2))==null &&
                !ArenaMatchRunner.MayRecheckLateInput(3,3,true,last[1],null,1) &&
                !ArenaMatchRunner.MayRecheckLateInput(2,3,true,last[1],null,2),
                "Placement progress bypassed a cap or final-scan bound.");
            Field("TacticalWaves").SetValue(state,2);
            var next=new DeploymentWake.Batch();
            Show(next,Page([1],2));history.Commit(1,next);
            Assert(Probe()==null && Full(Page([1],3))==null && retries[1]==last[1],
                "A successful menu reopened the old tactical retry.");
        });
    }
}
