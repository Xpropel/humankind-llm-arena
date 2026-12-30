using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunManualBattleWindow19Tests(Action<string,Action> Run)
    {
        RunBattleResultPlayback19Tests(Run);
        RunBattleReinforcement288(Run);
        RunBattleSiegeFlags288(Run);
        static EmpireCompleteHumanView Participant(int me,string phase)
        {
            var v=TacticalView(me);
            v.Meta.IsAlive=true;
            var b=v.Military.ActiveBattles.Single();
            var t=b.ViewerTurn;
            t.OwnContenderVerified=true;t.OwnGroupRole="Attacker";t.RequireManualBattles=true;
            b.BattleState=t.BattleState=phase;
            if (phase=="Confirmation")
            {
                b.CurrentRound=-1;t.CanConfirmNow=true;t.OwnConfirmationReady=false;
            }
            if (phase=="Deployment")
            {
                b.CurrentRound=-1;t.DeploymentReady=false;
            }
            return v;
        }
        static bool Published(EmpireCompleteHumanView v,int me)=>ManualBattleWindow.Published(v,
            v.Military.ActiveBattles[0],me,"unit-test","current",127);
        Run("TurnFinish accepts only a current, published and controllable mandatory decision",()=>
        {
            foreach (int me in Enumerable.Range(0,4))
            foreach (string phase in new[]{"Confirmation","Deployment","ContenderRound"})
            {
                var v=Participant(me,phase);
                var b=v.Military.ActiveBattles[0];var t=b.ViewerTurn;
                bool Bound()=>Published(v,me);
                Assert(Bound() && !Published(v,(me+1)%4),phase+" actor.");
                v.Meta.IsAlive=false;Assert(!Bound(),"Eliminated actor.");v.Meta.IsAlive=true;
                v.Meta.LoadId="reload";Assert(!Bound(),"Different load.");v.Meta.LoadId="current";
                v.Meta.Turn++;Assert(!Bound(),"Different game turn.");v.Meta.Turn--;
                t.RequireManualBattles=false;Assert(!Bound(),"No manual barrier.");t.RequireManualBattles=true;
                t.ForceAIControl=true;Assert(!Bound(),"Already delegated.");t.ForceAIControl=false;
                t.PlayerControlEnabled=false;Assert(!Bound(),"Native player.");t.PlayerControlEnabled=true;
                t.OwnContenderVerified=null;Assert(!Bound(),"Unread membership.");t.OwnContenderVerified=true;
                t.OwnGroupRole=null;Assert(!Bound(),"Unverified group.");t.OwnGroupRole="Attacker";
                v.UnavailableSections.Add("Domain9.Military");Assert(!Bound(),"No current military view.");
                v.UnavailableSections.Clear();
                v.Military.ActiveBattles.Add(b);Assert(!Bound(),"Duplicate battle identity.");
                v.Military.ActiveBattles.RemoveAt(1);
                b.AttackerEmpireIndex=5;Assert(!Bound(),"Another participant or independent people.");
                t.ViewerRole="Reinforcement";Assert(Bound(),"A verified actor reinforcing its group lost input.");
                if (phase=="Confirmation")t.OwnConfirmationReady=true;
                if (phase=="Deployment")t.DeploymentReady=true;
                if (phase=="ContenderRound")b.EmpirePlayingIndex=6;
                Assert(!Bound(),"A completed or foreign phase continued to wait.");
            }
        });
        Run("TurnFinish resumes without any player action throughout animation, resolution and passive phases",()=>
        {
            foreach(string phase in new[]{"None","Initialized","Start","Unstack","UnstackAcknowledge",
                "DeploymentAcknowledge","ContenderRoundAcknowledge","WaitingSandboxTurnBegin","WaitingStrike",
                "InstantResolve","DefenderEmpty","DefenderRetreat","AttackerRetreat","Result","ResultAcknowledge",
                "Cancelled","Finished","Siege","SiegeContinued","Unknown"})
            {
                var v=Participant(1,phase);
                var b=v.Military.ActiveBattles[0];
                b.ViewerTurn.CanAcknowledgeResultNow=true;b.ViewerTurn.HasAcknowledgedPhase=false;
                Assert(!Published(v,1) && !ManualBattleWindow.Current(b,1,99,phase,0,1,false,1,"Attacker",
                    false,false,false,1,true),"Waited during "+phase);
            }
        });
        Run("An already published manual window expires immediately when the simulation moves on",()=>
        {
            foreach(string phase in new[]{"Confirmation","Deployment","ContenderRound"})
            {
                var v=Participant(2,phase);
                var b=v.Military.ActiveBattles[0];
                bool Live(ulong battle=99,int turn=0,int? actor=2,bool? ended=false,bool? forced=false,
                    bool? done=false,bool? allowed=true,string? livePhase=null,int? round=null,string group="Attacker",
                    int? contender=2)=>ManualBattleWindow.Current(b,2,battle,livePhase??phase,turn,round??b.CurrentRound,
                        ended,contender,group,forced,done,done,actor,allowed);
                Assert(Live() && !Live(turn:1) && !Live(battle:88) && !Live(ended:true) && !Live(ended:null) &&
                    !Live(forced:true) && !Live(forced:null) && !Live(allowed:false) && !Live(allowed:null) &&
                    !Live(livePhase:"WaitingStrike") && !Live(round:9) && !Live(group:"Defender") &&
                    !Live(contender:3) && !Live(contender:null),"Stale native state in "+phase);
                if (phase=="ContenderRound")
                    Assert(!Live(actor:6) && !Live(actor:null) && !Live(actor:0),"Opponent, minor or absent actor.");
                else Assert(!Live(done:true) && !Live(done:null),"Unread or completed readiness.");
            }
        });
        Run("P07 HarmonyX branch labels 1, 2 and 3 must resolve uniquely to the same next-seat instruction",()=>
        {
            // Reproduce the runtime instruction map, not Cecil's shared operand identity.
            var host=new System.Reflection.Emit.DynamicMethod("BranchLabels",typeof(void),Type.EmptyTypes);
            var il=host.GetILGenerator();
            var labels=Enumerable.Range(0,6).Select(_=>il.DefineLabel()).ToArray();
            var code=Enumerable.Range(0,39).Select(_=>new List<System.Reflection.Emit.Label>()).ToArray();
            const int human=13;
            code[30].Add(labels[0]);
            code[26].AddRange([labels[1],labels[2],labels[3]]);
            code[5].Add(labels[4]);
            string? Issue(object a,object b,object c)=>HumankindLLMBridge.ManualWaitLabels.SkipIssue(
                code,row=>row,human+13,a,b,c);
            string? Live()=>Issue(labels[1],labels[2],labels[3]);
            Assert(!labels[1].Equals(labels[2]) && Live()==null && Issue(labels[1],labels[1],labels[1])==null,
                "Shared destination rejected when Harmony materialised independent labels.");
            code[26].Reverse();Assert(Live()==null,"Label order changed the branch.");
            code[26].Remove(labels[2]);
            Assert(Live()?.Contains("[26,-1,26]")==true,"Missing label was resolved.");
            code[27].Add(labels[2]);Assert(Live()?.Contains("[26,27,26]")==true,"Different destination.");
            code[26].Add(labels[2]);Assert(Live()?.Contains("[26,-2,26]")==true,"Ambiguous destination.");
            code[27].Clear();
            code[26].Add(labels[2]);Assert(Live()!=null,"Duplicate label on the same instruction.");
            code[26].Remove(labels[2]);
            Assert(Live()==null && Issue(26,labels[2],labels[3])?.Contains("non-label")==true &&
                Issue(labels[0],labels[0],labels[0])!=null && Issue(labels[4],labels[4],labels[4])!=null,
                "Matching an operand or an unrelated common target is not sufficient.");
            var matcher=V065Code("src/HumankindLLMBridge/ManualBattleWait.Shape.cs");
            var verifier=V065Code("tools/BindingVerifier/ManualBattleWaitBindings.cs");
            Assert(matcher.Contains("ManualWaitLabels.SkipIssue(code,c=>c.labels,h+13") &&
                matcher.Contains("code[h+13].opcode!=OpCodes.Ldloc_1") && matcher.Contains("OpCodes.Stfld") &&
                matcher.Contains("hostSandboxImpatience") && matcher.Contains("code[h+12].opcode!=OpCodes.Ret") &&
                verifier.Contains("ReferenceEquals(code[h-2].Operand,code[h+13])") &&
                verifier.Contains("ReferenceEquals(code[h+1].Operand,code[h+13])") &&
                verifier.Contains("ReferenceEquals(code[h+4].Operand,code[h+13])") &&
                verifier.Contains("code[h+13].OpCode!=OpCodes.Ldloc_1"),
                "The native checker and runtime patch no longer require the original loop tail.");
        });
        Run("TurnFinish waiting audit counts actual holds, release transitions and compatibility releases separately",()=>
        {
            var journal=new ManualBattleWaitJournal();
            var before=journal.Read(true,true,127);
            Assert(before.WaitingAtLastCheck==null && before.LastCheckedTurn==null,"Invented first observation.");
            journal.Observe(127,true,false);journal.Observe(127,true,false);journal.Observe(127,false,false);
            journal.Observe(127,false,true);
            var a=journal.Read(true,true,127);
            Assert(a.Enabled && a.Checks==4 && a.WaitPasses==2 && a.Windows==1 && a.Released==1 &&
                a.WaitingAtLastCheck==false && a.ReadFailures==1 && a.ObservedForcedReleases==0,"Mismatched counters.");
            journal.Observe(127,true,false);journal.ObserveForcedRelease();
            var b=journal.Read(true,true,128);
            Assert(b.Windows==2 && b.Released==2 && b.WaitingAtLastCheck==false && b.ObservedForcedReleases==1 &&
                b.LastCheckedTurn==127 && a.Windows==1,"Stale hold or mutable status copy.");
            journal.Observe(128,true,false);
            Assert(journal.Read(true,false,128).Released==3 && !journal.Read(false,true,128).Enabled &&
                new ManualBattleWaitJournal().Read(true,true,128).Checks==0,"Disabled hook or reload kept a window.");
            var patch=V065Code("src/HumankindLLMBridge/ManualBattleWait.cs");
            Assert(patch.Contains("ReserveBattleInputLocked(seat)") && patch.Contains("AuthorizedEndTurnEmpires.Contains(seat)") &&
                patch.Contains("ReservedTacticalWait(") && patch.Contains("WaitingForLiveParticipant(") &&
                patch.Contains("OpCodes.Brtrue,nativeWait") && !patch.Contains("OpCodes.Stfld") &&
                !patch.Contains("SetValue(") && !patch.Contains("PostOrder") && !patch.Contains("OrderForceFinishTurn"),
                "The wait path must bind the existing branch and perform no writes or order dispatch.");
        });
    }
}
