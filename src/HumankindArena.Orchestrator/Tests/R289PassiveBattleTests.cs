using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

internal static class R289PassiveBattleTests
{
    internal static void Register(Action<string,Action> run,Func<int,int,int,EmpireCompleteHumanView> waiting)
    {
        // A belongs to this seat but another contender is playing. The setting on B
        // delegates tactics only. Confirmation and acknowledgements remain separate.
        EmpireCompleteHumanView Pair(bool due,int frame=12000)
        {
            var v=waiting(frame,3,1);
            v.Military.ActiveBattles.Add(new()
            {
                BattleGuid=7001,ViewerBattleSlot=1,BattleType="Normal",BattleState="Confirmation",
                AttackerEmpireIndex=0,DefenderEmpireIndex=2,CurrentRound=-1,DefenderConfirmationReady=!due,
                ViewerTurn=new(){EmpireIndex=2,ViewerRole="Defender",OwnGroupRole="Defender",
                    BattleState="Confirmation",OwnContenderVerified=true,PlayerControlEnabled=true,
                    ForceAIControl=true,RequireManualBattles=true,OwnConfirmationReady=!due,CanConfirmNow=due}
            });
            v.Meta.MandatoryTurnBlockers.Add(new(){Category="ActiveBattle",ReferenceId="7001"});
            return v;
        }

        static void Check(bool value,string message)
        {
            if (!value) throw new InvalidOperationException(message);
        }
        static void CheckGate(EmpireCompleteHumanView v,bool due)
        {
            var items=MandatoryDecisionService.EvaluateSameTurnWakeUpItems(v);
            Check(due ? items is [{Category:"ActiveBattle",ReferenceId:"7001"}] : items.Count==0,
                "Wrong own battle obligation in fixture.");
            string digest=EmpireTurnToolSession.ComputeVisibleWakeDigest(v,2);
            Check(EmpireTurnToolSession.CanWaitOnOpponentBattle(v,2,true)==!due &&
                EmpireTurnToolSession.ShouldSkipPassiveBattleWait(v,2,2,digest,true,false)==!due,
                "Passive polling disagreed with the current viewer's decision.");
        }
        void RepeatStatus(bool due)
        {
            var s=new EmpireTurnToolSession(74,2,new(){RequireManualBattles=true,PlayerRoundsPerTurn=14,
                BattleInactivityTimeoutSeconds=30},null!,null!,null!,null!){PassiveBattleWaitPollIntervalMs=0};
            var v=Pair(due);
            int reads=0;
            s.PassiveBattlePollOverride=(_,_)=>Task.FromResult(Pair(true,12000+(++reads)));
            var result=new EmpireTurnSessionResult{EmpireIndex=2};
            for (int round=1;round<=2;round++)
            {
                var call=new LlmToolCall{Id="status"+round,Name="view_panel",
                    ArgumentsJson="{\"tab\":\"military\",\"targetId\":\"battle:2966\"}"};
                var answer=new LlmStreamCallResult{ToolCalls=[call]};
                Check(EmpireTurnToolSession.OnlyWaitingBattles(answer,v,2),"A should still be waiting.");
                s.RecordPassiveBattleWaitState(v,answer,null,null,false,false,round);
                result.TotalRounds=round;
                var messages=new List<LlmChatMessage>{new(){Role="tool",ToolCallId=call.Id,Name=call.Name,Content="status"}};
                var next=s.StopOrWaitPassiveBattleAsync(v,result,round+1,false,messages,default).GetAwaiter().GetResult();
                bool poll=round==2 && !due;
                Check(reads==(poll?1:0) && result.SkippedPassiveBattleWaitPolls==reads && result.TotalRounds==round,
                    "A passive read waited unnecessarily, missed a handoff or spent a player round.");
                Check(poll ? next?.Military.ActiveBattles[1].ViewerTurn?.CanConfirmNow==true :
                    ReferenceEquals(next,v) && messages[0].Content=="status","Wrong handoff or changed receipt.");
            }
        }
        run("R289 passive battle stops on a second own confirmation even under AI tactics",()=>CheckGate(Pair(true),true));
        run("R289 passive battle stops on a separate own result acknowledgement",()=>
        {
            var v=Pair(false);
            var b=v.Military.ActiveBattles[1];var t=b.ViewerTurn!;
            b.BattleState=t.BattleState="ResultAcknowledge";
            t.CanAcknowledgeResultNow=true;t.HasAcknowledgedPhase=false;t.NativeResultPresentationActive=false;
            CheckGate(v,true);
        });
        run("R289 passive battle keeps raw battle markers passive after confirmation",()=>
        {
            var v=Pair(false);
            CheckGate(v,false);
            v.Military.ActiveBattles[1].ViewerTurn!.ForceAIControl=false;
            CheckGate(v,false);
        });
        run("R289 passive battle does not poll a repeated page while another battle needs input",()=>RepeatStatus(true));
        run("R289 passive battle polls a repeated page once and hands off newly due input",()=>RepeatStatus(false));
    }
}
