using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunSR37PassiveWindows(Action<string,Action> run)
    {
        static EmpireCompleteHumanView View(int frame=307,int playing=0,ulong id=5064)
        {
            var v=FieldView(2);var m=v.Meta;
            m.GameId="game";m.LoadId="load";m.BridgeVersion=ArenaRelease.Current;
            m.SandboxFrame=frame;m.Turn=93;m.IsAlive=true;m.IsReady=false;
            m.MandatoryTurnBlockers=[new(){Category="ActiveBattle",ReferenceId=id.ToString()}];
            v.Military.ActiveBattles=[new(){BattleGuid=id,BattleType="Normal",BattleState="ContenderRound",
                AttackerEmpireIndex=2,DefenderEmpireIndex=0,CurrentRound=4,EmpirePlayingIndex=playing,
                ViewerTurn=new(){EmpireIndex=2,BattleState="ContenderRound",OwnGroupRole="Attacker",CurrentTurn=1,
                    RequireManualBattles=true,OwnContenderVerified=true,PlayerControlEnabled=true,ForceAIControl=false},
                Report=new(){Available=true,SimulationBattleState="ContenderRound",RoundCount=4,Units=[]}}];
            return v;
        }
        static EmpireTurnToolSession Session(int seconds=420)=>new(93,2,new(){
            RequireManualBattles=true,BattleInactivityTimeoutSeconds=seconds,PlayerRoundsPerTurn=80},null!,null!,null!,null!)
            {PassiveBattleWaitPollIntervalMs=0};
        static LlmToolCall Status(ulong id=5064)=>new(){Name="view_panel",Id="status",
            ArgumentsJson="{\"tab\":\"military\",\"targetId\":\"battle:"+id+"\"}"};
        static void Record(EmpireTurnToolSession s,EmpireCompleteHumanView v,int round,params LlmToolCall[] calls)=>
            s.RecordPassiveBattleWaitState(v,new(){ToolCalls=calls.ToList()},null,null,false,false,round);
        static EmpireCompleteHumanView? Wait(EmpireTurnToolSession s,EmpireCompleteHumanView v,int round,
            CancellationToken ct=default,bool final=false)=>s.StopOrWaitPassiveBattleAsync(v,new(){EmpireIndex=2},round,final,
                [new(){Role="tool",Name="view_panel",ToolCallId="status",Content="current"}],ct).GetAwaiter().GetResult();

        run("SR37-19 first battle page returns immediately and only one short window is spent per unchanged selection",()=>
        {
            var s=Session();int reads=0;
            s.PassiveBattlePollOverride=(prior,_)=>{reads++;return Task.FromResult(View(prior.Meta.SandboxFrame+1));};
            var v=View();
            for(int i=1;i<=6;i++){
                Record(s,v,i,Status());v=Wait(s,v,i+1)!;
                Assert(reads==(i==1?0:4),"A new query waited, or an identical status re-opened the window.");
            }
            Assert(EmpireTurnToolSession.MaxStatusWaitMs<=6000,"A refresh can hold a turn for the inactivity timeout.");
        });
        run("SR37-19 no delay on notes, another battle, a different control state, a failed call or a final response",()=>
        {
            var s=Session();int polls=0;
            s.PassiveBattlePollOverride=(prior,_)=>{polls++;return Task.FromResult(prior);};
            var v=View();
            LlmToolCall note=new(){Id="n",Name="save_notes"};
            Record(s,v,1,note);Wait(s,v,2);
            Record(s,v,2,Status(),note);Wait(s,v,3);
            Record(s,v,3,Status());Wait(s,v,4);
            var other=View(310,0,5190);
            Record(s,other,4,Status(5190));Wait(s,other,5);
            other.Military.ActiveBattles.Single().CurrentRound=5;
            Record(s,other,5,Status(5190));Wait(s,other,6);
            s.RecordPassiveBattleWaitState(other,new(){ToolCalls=[Status(5190)]},null,null,false,true,6);
            Wait(s,other,7);
            Record(s,other,7,Status(5190));Wait(s,other,8);
            Record(s,other,8,Status(5190));Wait(s,other,9,final:true);
            Assert(polls==0,"A productive or incomplete batch triggered passive polling.");
        });
        run("SR37-19 a repeated status wakes on own control and stale or cross-load reads cannot replace the player",()=>
        {
            foreach(string mode in new[]{"stale","other load","own","choice"}){
                var s=Session();var v=View();int calls=0;
                Record(s,v,1,Status());Record(s,v,2,Status());
                s.PassiveBattlePollOverride=(previous,ct)=>{
                    calls++;
                    var next=mode=="stale"?previous:View(308,mode=="own"?2:0);
                    if(mode=="other load")next.Meta.LoadId="unrelated";
                    if(mode=="choice")next.EventsAndNotifications.HasPendingNarrativeChoice=true;
                    return Task.FromResult(next);
                };
                var result=Wait(s,v,3)!;
                Assert(calls==1 && result.Meta.LoadId=="load" &&
                    result.Meta.SandboxFrame==(mode is "stale" or "other load"?307:308),"Bad status handoff "+mode);
            }
        });
        run("SR37-19 an expired in-flight refresh retires prior advice without spending the entire inactivity window",()=>
        {
            var s=Session(1);var v=View();int polls=0;
            Record(s,v,1,Status());Record(s,v,2,Status());
            var log=new List<LlmChatMessage>{new(){Role="tool",Content="older"}};
            s.PassiveBattlePollOverride=async (prior,token)=>{
                polls++;await Task.Delay(Timeout.Infinite,token);return View(308);
            };
            var kept=s.StopOrWaitPassiveBattleAsync(v,new(){EmpireIndex=2},3,false,log,default).GetAwaiter().GetResult();
            Assert(ReferenceEquals(kept,v) && polls==1 && log[0].Content!.Contains("may be stale"),"Timeout accepted a stale reading");
            var other=View(310,0,5088);
            Record(s,other,3,Status(5088));Record(s,other,4,Status(5088));Wait(s,other,5);
            Assert(polls==1,"A failed refresh permitted another passive wait.");
        });
        run("SR37-19 cancellation during an opponent refresh is propagated",()=>
        {
            var s=Session();var v=View();
            Record(s,v,1,Status());Record(s,v,2,Status());
            using var stop=new CancellationTokenSource();
            s.PassiveBattlePollOverride=(previous,ct)=>{stop.Cancel();return Task.FromResult(previous);};
            try{ Wait(s,v,3,stop.Token); }
            catch(OperationCanceledException){return;}
            throw new InvalidOperationException("Cancellation was swallowed.");
        });
        run("SR37-19 end intent advice requires the actual menu, a current safe player view and no outstanding decisions",()=>
        {
            var v=View();
            string Notice(bool end=true,bool trusted=true)=>EmpireTurnToolSession.OpponentPhaseNotice(v,2,93,end,trusted);
            Assert(Notice().Contains("end_turn(summary=") && Notice().Contains("T93 E2 F307") && !Notice().Contains("E0") &&
                Notice(false)=="" && Notice(true,false)=="","Hint omitted or exposed a different player.");
            v.UnavailableSections.Add("Map");Assert(Notice()=="","A partial view exposed a hint.");
            v=View(308,2);Assert(Notice()=="","Current player input was ignored.");
            v=View();v.EventsAndNotifications.HasPendingNarrativeChoice=true;
            Assert(Notice()=="","A mandatory choice was ignored.");
            v=View();v.Meta.Turn++;Assert(Notice()=="","Stale turn received advice.");
        });
    }
}
