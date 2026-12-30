using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;
public static partial class ArchitectureUnitTests
{
    private static void RunBattleBudget17Tests(Action<string,Action> Run)
    {
        Closing11Tests(Run);
        Run("19 restricted tactical replies keep the charter and actor while excluding unrelated strategy",()=>
        {
            var v=TacticalView(3);
            v.Meta.IsAlive=true; v.Meta.IsReady=false;
            var b=v.Military.ActiveBattles.Single();
            b.ViewerTurn.RequireManualBattles=true;
            b.Report.SimulationBattleState=b.BattleState;
            v.Meta.MandatoryTurnBlockers.Add(new(){Category="ActiveBattle",ReferenceId=b.BattleGuid.ToString()});
            var manuals=new HumankindArena.CliHost.ManualRepository();
            string? Reply()=>HumankindArena.CliHost.TurnPromptAssembler.TacticalReply(v,manuals)?.PromptMarkdown;
            string? turn=Reply();
            Assert(turn!=null && turn.Contains("## Battle 99") && turn.Contains("E3") &&
                turn.Contains("LAYER 1: DETERMINISTIC MECHANICS REFERENCE") && !turn.Contains("## [L3]"),
                "Tactical reply lost its actor, panel or shared charter.");
            b.ViewerTurn.EmpireIndex=2;
            Assert(Reply()==null,"Observer obtained the participant prompt.");
            b.ViewerTurn.EmpireIndex=3;b.Report.Available=false;
            Assert(Reply()==null,"A missing report suppressed the full player view.");
            b.Report.Available=true;
            v.UnavailableSections.Add("Domain10.Diplomacy");
            Assert(Reply()==null,"Missing decision section bypassed.");
        });

        Run("19 closing response is opt-in, within the existing waves and requires explicit confirmation",()=>
        {
            var cfg=new ArenaMatchConfig { RequireModelDecisions=true, PlayerRoundsPerTurn=16,
                MaxSameTurnWakeUpWaves=2,MaxSubPhasesPerTurn=3 };
            var view=TacticalView(3);
            view.Meta.IsReady=false;view.Meta.IsAlive=true;
            view.Meta.LoadId="instance";view.Meta.GameId="game";view.Meta.BridgeVersion=ArenaRelease.Current;
            bool Own(int seat=3,int turn=127,int round=16,int tools=1,bool bad=false)=>
                EmpireTurnToolSession.CanRequestClosingReply(cfg,view,seat,turn,round,16,tools,bad);
            Assert(!Own(),"Ordinary control group unexpectedly gets a closing reply.");
            var before=TacticalView(3);
            before.Meta.LoadId="instance";before.Meta.GameId="game";
            bool Review(int count=1)=>EmpireTurnToolSession.CanReviewRejectedResponse(cfg,before,view,3,127,16,16,count);
            Assert(!Review(),"Rejected commands bypassed default.");
            cfg.AllowClosingReviewAfterRejection=true;
            Assert(!Review(),"Missing closing opt-in.");
            cfg.AllowClosingReplyAtLimit=true;
            Assert(Review() && !Review(0),"Fresh final review or empty response.");
            before.Meta.LoadId="other";Assert(!Review(),"Cross-load review.");before.Meta.LoadId="instance";
            before.Meta.SandboxFrame++;Assert(!Review(),"Stale frame.");before.Meta.SandboxFrame--;
            view.Meta.IsAlive=false;Assert(!Review(),"Eliminated player.");view.Meta.IsAlive=true;
            view.UnavailableSections.Add("Domain3.Economy");Assert(!Review(),"Incomplete review.");view.UnavailableSections.Clear();
            Assert(Own() && !Own(2) && !Own(turn:126) && !Own(round:15) && !Own(tools:0) && !Own(bad:true),
                "Closing request must have a successful final call at the same live seat.");
            var result=new EmpireTurnSessionResult{ClosingReplyAtLimit=true,TotalRounds=16,PromptTokens=1};
            Assert(ArenaMatchRunner.CanFinishInReplyPhase(cfg,result) && !result.CalledEndTurnCleanly,
                "Missing response or forced end.");
            result.ProviderFailed=true;
            Assert(!ArenaMatchRunner.CanFinishInReplyPhase(cfg,result),"Outage became a final decision.");
            result.ProviderFailed=false;
            view.Meta.IsReady=true;
            Assert(!Own(),"Already confirmed player received another phase.");
            view.Meta.IsReady=false;
            cfg.MaxSameTurnWakeUpWaves=0;
            Assert(!Own() && !ArenaMatchRunner.CanFinishInReplyPhase(cfg,result),"Disabled response cap bypassed.");
        });

        Run("A private note cannot finish the turn or renew strategic orders while a surrender draft is open",()=>
        {
            var v=NegotiationView();v.Meta.IsReady=false;v.Meta.IsAlive=true;v.Meta.Turn=356;
            var cfg=new ArenaMatchConfig{RequireModelDecisions=true,MaxSameTurnWakeUpWaves=2,MaxSubPhasesPerTurn=3,
                PlayerRoundsPerTurn=55};
            var item=new SurrenderPropositionDto{WinnerEmpireIndex=1,LoserEmpireIndex=2,EmpireToFill=1,
                PoolAllocationIndex=5,Status="None",ReceivesEdits=true,EditorSlot="ForcedOtherToSurrenderProposition"};
            v.Diplomacy.SurrenderPropositions=[item];
            bool CanReply()=>ArenaMatchRunner.OwnDraftAtLimit(cfg,v,1,356);
            Assert(!CanReply(),"An entry without a reported blocker granted extra input.");
            v.Meta.MandatoryTurnBlockers.Add(new(){Category="SurrenderTerms",ReferenceId="2"});
            Assert(CanReply() && !ArenaMatchRunner.OwnDraftAtLimit(cfg,v,2,356) &&
                !ArenaMatchRunner.OwnDraftAtLimit(cfg,v,1,355),"Draft input was not bound to the owner and turn.");
            var result=new EmpireTurnSessionResult{OpenDraftAtLimit=true,PromptTokens=40,TotalRounds=55};
            Assert(ArenaMatchRunner.CanFinishInReplyPhase(cfg,result) && !result.CalledEndTurnCleanly,
                "Obligation was dropped or a private note confirmed a turn.");
            var line=new ToolCallAuditLine{EmpireIndex=1,Turn=356,Round=55,ToolName="save_notes",Succeeded=true};
            Assert(TrialReplies.FinalPrivateNote([line],1,356,55) && !TrialReplies.FinalPrivateNote([line,line],1,356,55),
                "Only an isolated private note qualifies.");
            line.PendingVerification=true;
            Assert(!TrialReplies.FinalPrivateNote([line],1,356,55),"An unresolved order became a private note.");
            var m=new List<LlmChatMessage>{new(){Role="user",Content="first"},new(){Role="tool",Content="latest"}};
            void Notify(int seat,int round)=>EmpireTurnToolSession.ReportRemainingResponses(m,v,seat,356,round,55,false);
            Notify(2,55);Notify(1,1);
            Assert(m[1].Content=="latest","First input or another seat changed.");
            Notify(1,54);Notify(1,54);
            Assert(m[0].Content=="first" && m[1].Content!.Contains("SurrenderDraft") &&
                m[1].Content!.Split("response 54/55").Length==2 && m[1].Content!.Contains("2 response(s) left"),
                "The remaining calls or own pending decision were missing or repeated.");
            item.ReceivesEdits=false;Assert(!CanReply(),"Obsolete draft renewed.");
            item.ReceivesEdits=true;item.EmpireToFill=2;
            Assert(!CanReply(),"Foreign draft renewed.");
            item.EmpireToFill=1;cfg.MaxSameTurnWakeUpWaves=0;
            Assert(!CanReply() && !ArenaMatchRunner.CanFinishInReplyPhase(cfg,result),"Disabled replies were enabled.");
        });
        Run("A final read may only use pre-existing manual replies when a current seat battle requires input",()=>
        {
            var cfg=new ArenaMatchConfig{EnableTacticalBattles=true,RequireManualBattles=true,
                RequireModelDecisions=true,PlayerRoundsPerTurn=55,MaxTacticalWakeUpWaves=20};
            var v=TacticalView(3);
            v.Meta.IsReady=false;
            var b=v.Military.ActiveBattles.Single();
            b.ViewerTurn.RequireManualBattles=true;
            v.Meta.MandatoryTurnBlockers.Add(new(){Category="ActiveBattle",ReferenceId=b.BattleGuid.ToString()});
            bool Own()=>ArenaMatchRunner.OwnBattleAtLimit(cfg,v,3,127);
            Assert(Own(),"The same player's outstanding manual input was lost.");
            Assert(!ArenaMatchRunner.OwnBattleAtLimit(cfg,v,2,127) && !ArenaMatchRunner.OwnBattleAtLimit(cfg,v,3,128),
                "Wrong player or turn.");
            b.EmpirePlayingIndex=0;Assert(!Own(),"Out-of-turn input.");b.EmpirePlayingIndex=3;
            cfg.RequireManualBattles=false;Assert(!Own(),"Automatic seat continued.");cfg.RequireManualBattles=true;
            v.Meta.MandatoryTurnBlockers.Clear();Assert(!Own(),"An ordinary session gained a second budget.");
            var r=new EmpireTurnSessionResult{TotalRounds=55,PromptTokens=1234,ManualBattleAtLimit=true};
            bool Continue()=>ArenaMatchRunner.CanFinishInReplyPhase(cfg,r);
            Assert(Continue(),"A manual reply was blocked.");
            r.TotalRounds=54;Assert(!Continue(),"Budget had not been spent.");r.TotalRounds=55;
            cfg.MaxTacticalWakeUpWaves=0;Assert(!Continue(),"Disabled tactical replies were enabled.");
        });
        Run("A late manual continuation requires a successful inspection and preserves model ownership",()=>
        {
            var last=new ToolCallAuditLine{Round=55,Turn=252,EmpireIndex=3,ToolName="view_panel",Succeeded=true};
            bool OK()=>TrialReplies.FinalInspections([last],3,252,55);
            Assert(OK() && !TrialReplies.FinalInspections([],3,252,55),"Empty or valid final read misclassified.");
            last.EmpireIndex=1;Assert(!OK(),"Foreign seat.");last.EmpireIndex=3;
            last.Succeeded=false;Assert(!OK(),"An unsuccessful read became a decision.");last.Succeeded=true;
            last.PendingVerification=true;Assert(!OK(),"Pending actions replayed.");last.PendingVerification=false;
            last.ToolName="move_army";Assert(!OK(),"A strategic order became a free reply.");
        });
    }
}
