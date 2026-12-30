using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public sealed partial class EmpireTurnToolSession
{
    // A successful final action (including a reply to a peer) must not be
    // interpreted as a vote to release the turn. Reuse the reply-only budget.
    internal static bool CanRequestClosingReply(ArenaMatchConfig config,EmpireCompleteHumanView view,
        int seat,int turn,int round,int limit,int toolCount,bool unreliable) =>
        config.AllowClosingReplyAtLimit && config.RequireModelDecisions && !unreliable &&
        config.MaxSameTurnWakeUpWaves>0 && ArenaMatchRunner.ComputeEffectiveWakeUpWaveCap(config)>0 &&
        toolCount>0 && round==limit && limit==Math.Clamp(config.PlayerRoundsPerTurn,1,100) &&
        view.Meta?.EmpireIndex==seat && view.Meta.Turn==turn && view.Meta.IsReady==false &&
        view.Meta.IsAlive && !string.IsNullOrEmpty(view.Meta.LoadId) && !string.IsNullOrEmpty(view.Meta.GameId) &&
        PlayerViewBoundary.SupportsLiveOrders(view.Meta.BridgeVersion) && HasDecisionFrame(view) &&
        view.UnavailableSections?.Count==0;

    internal static bool CanReviewRejectedResponse(ArenaMatchConfig config,EmpireCompleteHumanView before,
        EmpireCompleteHumanView? fresh,int seat,int turn,int round,int limit,int count) =>
        config.AllowClosingReviewAfterRejection && fresh?.Meta!=null && before?.Meta!=null &&
        !ReferenceEquals(before,fresh) && before.Meta.EmpireIndex==seat && before.Meta.Turn==turn &&
        before.Meta.GameId==fresh.Meta.GameId && before.Meta.LoadId==fresh.Meta.LoadId &&
        fresh.Meta.SandboxFrame>=before.Meta.SandboxFrame &&
        CanRequestClosingReply(config,fresh,seat,turn,round,limit,count,false);

    internal static string ManualInputNotice(EmpireCompleteHumanView view,int viewer,int turn,bool manual)
    {
        if(!manual || viewer<0 || view?.Meta==null || view.Meta.EmpireIndex!=viewer ||
            view.Meta.Turn!=turn || view.Meta.SandboxFrame<0 || !view.Meta.IsAlive || !HasDecisionFrame(view))
            return "";
        var active=view.Military.ActiveBattles;
        var observed=new List<string>();
        foreach(var b in active)
        {
            if(b?.ViewerTurn is not {RequireManualBattles:true,OwnContenderVerified:true} ||
                !TacticalRules.IsOurPhase(b,viewer) || active.Count(x=>x?.BattleGuid==b.BattleGuid)!=1)continue;
            string end=b.BattleState==BattlePhase.StateDeployment?TacticalRules.EndPlacement:TacticalRules.EndRound;
            observed.Add($"battleId={b.BattleGuid}, phase={b.BattleState}. Inspect view_panel(tab=\"military\",targetId=\"battle:{b.BattleGuid}\"). Use {end} to finish this phase.");
        }
        return observed.Count==0?"":$"Manual input for E{viewer} at T{turn} F{view.Meta.SandboxFrame}. "+
            "Instant resolution and AI delegation are disabled.\n"+string.Join("\n",observed);
    }

    // Put the clock next to the most recent returned observation. Preserve the
    // system prompt, earlier answers, model-issued tool calls and reasoning.
    private void MarkProviderPause(EmpireTurnSessionResult sessionResult,LlmStreamCallResult callRes)
    {
        sessionResult.ProviderFailed = true;
        sessionResult.ProviderFailureHttpStatus = callRes.HttpStatusCode;
        sessionResult.ProviderFailureStage = callRes.FinalTransportStage;
        sessionResult.ProviderFailureAttempts = callRes.Attempts;
        sessionResult.RetryHold=callRes.RetryHold;
        if(callRes.RetryHold is {} held)
            Console.WriteLine($"  [Session T{_turn} E{_empireIndex}] {held.Note} No game commands dispatched for this response.");
        else if(callRes.FinalTransportStage=="BudgetPreflight" && callRes.Attempts==0)
            Console.WriteLine($"  [Session T{_turn} E{_empireIndex}] Local budget blocked input before send. No orders dispatched.");
        else Console.WriteLine($"  [Session T{_turn} E{_empireIndex}] Provider response failed or incomplete (HTTP={callRes.HttpStatusCode}, attempts={callRes.Attempts}, stage={callRes.FinalTransportStage}). No calls dispatched.");
    }

    internal static MilitaryRefresh? ReportRemainingResponses(List<LlmChatMessage> messages,EmpireCompleteHumanView view,
        int viewer,int turn,int round,int limit,bool reply,bool manual=false,RequestBudgetCheck? previousInput=null,bool canOfferEnd=false)
    {
        if(round<2 || round>limit || messages.Count==0 || messages[^1].Role!="tool" ||
            view.Meta.EmpireIndex!=viewer || view.Meta.Turn!=turn || !HasDecisionFrame(view))return null;
        var last=messages[^1];
        string tag=$"[T{turn} E{viewer} {(reply?"reply":"turn")} response {round}/{limit}]";
        int remaining=limit-round+1;
        string header=tag+$" {remaining} response(s) left including this one.";
        if(last.HostClock is {} prior && prior.Line==header && last.Content is {} text &&
            prior.At>=0 && prior.At<=text.Length && text.AsSpan(prior.At).StartsWith(header,StringComparison.Ordinal))return null;
        MilitaryRefresh? retired=null;
        bool oldPanels=manual && SupersedeTacticalPanels(messages,view,out retired);
        var waiting=MandatoryDecisionService.EvaluateSameTurnWakeUpItems(view);
        string message=header;
        if(oldPanels)
            message+=$" Tactical instructions from frames before T{turn} E{viewer} F{view.Meta.SandboxFrame} have expired. Check current controls before acting.";
        if(waiting.Count>0)
        {
            message+=$" Your observed decisions at frame {view.Meta.SandboxFrame}: "+
                string.Join(", ",waiting.Select(x=>x.Category+" "+x.ReferenceId))+".";
            // Show full player controls when there is room for one response
            // per pending choice and the explicit end request, or less.
            if(remaining<=waiting.Count+1)
                message+="\n"+string.Join("\n",waiting.Select(x=>x.ShortPromptLine));
        }
        string tactical=ManualInputNotice(view,viewer,turn,manual);
        if(tactical.Length!=0)message+="\n"+tactical;
        if(manual && !reply && canOfferEnd && tactical.Length==0 && waiting.Count==0)
        {
            string notice=OpponentPhaseNotice(view,viewer,turn,canOfferEnd,true);
            if(notice.Length!=0)message+="\n"+notice;
        }
        if(remaining<=waiting.Count+2)
            message+=" Your private notes do not close decisions or submit end_turn.";
        if(remaining>waiting.Count+2)message+=LocalInputLimit.Advisory(previousInput);
        var body=(last.Content??"").TrimEnd();
        last.Content=body+"\n\n"+message;
        last.HostClock=(body.Length+2,header);
        return reply || round>=limit || message.Contains("no tactical input",StringComparison.OrdinalIgnoreCase) ? null : retired;
    }
}
