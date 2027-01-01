using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

// One writer per seat. Lives only for this turn, before any ready orders.
// A completed wave authorizes one more inspection in the existing ordinary
// budget. It never represents consent, a tool command or a tactical reply.
internal sealed class ClosingReview
{
    private readonly int seat,turn;
    private readonly string game,load;
    private int frame,completed,active,lastWave,cap,seen,expected;
    private bool clean;
    private readonly Dictionary<string,int> spent=new(StringComparer.OrdinalIgnoreCase);

    private readonly FinalResponseFacts? finalFacts;
    private string history="";
    private ClosingReview(TurnMetaAndVictoryState m,EmpireTurnSessionResult result)
    {
        if (result.ClosingReviewRequired && result.FailedToolAttempts>0)finalFacts=result.FinalFacts;
        seat=m.EmpireIndex;turn=m.Turn;game=m.GameId;load=m.LoadId;frame=m.SandboxFrame;
    }

    private static bool Enabled(ArenaMatchConfig config) =>
        config.RequireModelDecisions && config.AllowClosingReplyAtLimit &&
        config.AllowClosingReviewAfterRejection && config.MaxSameTurnWakeUpWaves>0 &&
        ArenaMatchRunner.ComputeEffectiveWakeUpWaveCap(config)>0;

    internal static ClosingReview? Start(ArenaMatchConfig config,TurnMetaAndVictoryState m,EmpireTurnSessionResult result) =>
        Enabled(config) && m.EmpireIndex==result.EmpireIndex && m.IsAlive && m.IsReady==false &&
        m.SandboxFrame>=0 && m.Turn>=0 && !string.IsNullOrWhiteSpace(m.GameId) && !string.IsNullOrWhiteSpace(m.LoadId) &&
        result.ClosingReplyAtLimit && !result.ManualBattleAtLimit && !result.OpenDraftAtLimit &&
        !result.FinalEndBlockedByLiveDecision && ArenaMatchRunner.CanFinishInReplyPhase(config,result)
            ? new(m,result) : null;

    internal bool Repeated=>completed>0;
    internal bool Permits(ArenaMatchConfig config,ReplyFrame scan,int player,int current,int wave) =>
        Enabled(config) && player==seat && current==turn && !scan.Advanced && scan.GameId==game && scan.LoadId==load &&
        scan.Frame>=frame && active==completed && wave>lastWave && wave>=completed+1 &&
        wave<=ArenaMatchRunner.ComputeEffectiveWakeUpWaveCap(config) &&
        scan.Seats.TryGetValue(seat,out var s) && s is {Categories.Length:0,Signature:"",HardLock:false,OwnTacticalPhase:false};

    private bool Clear(EmpireCompleteHumanView v) =>
        v?.Meta is {IsAlive:true,IsReady:false} m && m.GameId==game && m.LoadId==load &&
        m.EmpireIndex==seat && m.Turn==turn && m.SandboxFrame>=frame &&
        PlayerViewBoundary.SupportsLiveOrders(m.BridgeVersion) && v.UnavailableSections?.Count==0 &&
        EmpireTurnToolSession.HasDecisionFrame(v) && !MandatoryDecisionService.HasUnresolvedHardEngineLocks(v) &&
        !v.Military.ActiveBattles.Any(b=>TacticalRules.IsOurPhase(b,seat));

    internal bool Open(ArenaMatchConfig config,ReplyFrame scan,int player,int current,int wave,
        EmpireCompleteHumanView v,Dictionary<string,int> usage)
    {
        history="";
        if (!Permits(config,scan,player,current,wave) || !Clear(v) || v.Meta.SandboxFrame<scan.Frame || usage.Count!=0)
            return false;
        active=completed+1;lastWave=wave;frame=v.Meta.SandboxFrame;cap=ArenaMatchRunner.ComputeEffectiveWakeUpWaveCap(config);
        foreach(var (key,count) in spent)usage.Add(key,count);
        clean=true;expected=seen=0;
        history=finalFacts?.ForReview(v.Meta)??"";
        return true;
    }

    internal string Banner() =>
        $"Closing review wave {lastWave}/{cap}. "+(lastWave==cap ?
            "This is your last ordinary reply wave. " :
            $"At most {cap-lastWave} ordinary reply wave(s) remain after this one. ")+
        (Repeated ? "Only inspect your own current view or submit end_turn. No further notes or strategic actions. " :
            "Inspections and saved notes do not submit end_turn. ")+
        "When ready and clear of pending decisions, call end_turn alone with a non-empty summary.\n"+history;

    internal void AppendLimit(List<LlmChatMessage> messages,int round,int limit)
    {
        if (lastWave!=cap || round<limit-1 || messages.Count==0 || messages[^1].Role is not ("user" or "tool"))return;
        messages[^1].Content+="\n"+(round==limit ?
            "No ordinary review responses remain after this one. Without an explicit, accepted end_turn the turn will be held." :
            "One response remains after this one in the last ordinary review wave. Only your accepted end_turn can close your input.");
    }

    internal void ObserveResponse(int round,LlmStreamCallResult response,bool valid)
    {
        clean&=valid && response.PromptTokens>0 && response.ToolCalls.Count>0 && round==seen+1 && expected==0;
        seen=round;expected=response.ToolCalls.Count;
    }

    internal static bool PermittedRead(string name)=>EmpireTurnToolSession.ParallelSafeReadOnlyTools.Contains(name) &&
        TurnToolCatalog.TryGetSpec(name,out var spec) && spec.IsFixedPanelTool &&
        spec.Cardinality==ToolCardinalityKind.ReadOnlyInspection;

    internal void ObserveTool(LlmToolCall call,ToolProcessOutcome result)
    {
        --expected;
        if (!result.Succeeded || !string.IsNullOrEmpty(result.ErrorCode) || expected<0 || !Clear(result.UpdatedView))
        {clean=false;return;}
        frame=result.UpdatedView.Meta.SandboxFrame;
        if (PermittedRead(call.Name))clean&=result.AuditedActions.Count==0;
        else clean&=!Repeated && call.Name=="save_notes" && result.AuditedActions is [var note] &&
            note.Cmd.ActionType=="update_strategic_scratchpad" && note.Cmd.ActionId==call.Id &&
            note.Res is {Succeeded:true,IsTimeout:false,OrderType:"EmpireMemoryScratchpad",OrderResponse:"NotGameOrder",
                PostOrderResponse:null,PostOrderResponseValue:null} &&
            note.Res.ActionType==note.Cmd.ActionType && note.Res.ActionId==call.Id &&
            note.Res.OutcomeKind!=OrderOutcomeKind.PendingOrUnverified;
    }

    internal void Finish(EmpireTurnSessionResult result,EmpireCompleteHumanView view,
        Dictionary<string,int> counts,int rounds,bool failed)
    {
        if (!clean || failed || active!=completed+1 || lastWave>=cap || expected!=0 || seen!=rounds || rounds<1 ||
            result.TotalRounds!=rounds || result.EmpireIndex!=seat || result.CalledEndTurnCleanly ||
            !string.IsNullOrEmpty(result.EndTurnCallId) || result.FailedToolAttempts!=0 ||
            result.ProviderFailed || result.ReplyExpired || result.InactiveFrame.HasValue ||
            result.PromptTokens<=0 || result.VerifiedSucceededActions!=0 || !Clear(view))return;
        foreach(var (name,count) in counts)spent[name]=count;
        frame=view.Meta.SandboxFrame;
        completed=active;
    }
}

public sealed partial class EmpireTurnToolSession
{
    private ClosingReview? _closing;
    internal bool BeginClosingReview(ClosingReview review,ReplyFrame scan,int wave,EmpireCompleteHumanView view)
    {
        if (!review.Open(_config,scan,_empireIndex,_turn,wave,view,_toolCallCounts))return false;
        _closing=review;
        return true;
    }

    internal bool AllowedClosingTool(string name)
    {
        if (_closing==null)return true;
        if (string.Equals(name,"acknowledge_report",StringComparison.OrdinalIgnoreCase))return false;
        return !_closing.Repeated || name=="end_turn" || ClosingReview.PermittedRead(name);
    }

    internal DynamicToolPaletteSnapshot ClosingPalette(DynamicToolPaletteSnapshot palette)
    {
        if (_closing==null)return palette;
        for(int i=palette.ActiveToolNames.Count-1;i>=0;i--)
        {
            var name=palette.ActiveToolNames[i];
            if (AllowedClosingTool(name) && (!_closing.Repeated ||
                (TurnToolCatalog.TryGetSpec(name,out var spec) && !spec.QuotaReached(_toolCallCounts.TryGetValue(name,out int usedCount)?usedCount:0))))continue;
            palette.ExcludedToolsWithReason[name]="ReviewOnly";
            palette.ActiveToolNames.RemoveAt(i);
            palette.OpenAiTools.RemoveAt(i);
        }
        return palette;
    }
}

public sealed partial class ArenaMatchRunner
{
    private sealed class SameTurnInputState
    {
        internal readonly HashSet<int> PendingEnd=new();
        internal readonly HashSet<int> Withdrawn=new();
        internal readonly HashSet<int> NoEnd=new();
        internal readonly HashSet<int> Reconfirm=new();
        internal readonly HashSet<int> Review=new();
        internal readonly Dictionary<int,ClosingReview> Closing=new();
        internal void AddPending(ArenaMatchConfig config,TurnMetaAndVictoryState view,EmpireTurnSessionResult result)
        {
            PendingEnd.Add(result.EmpireIndex);
            if(result.ClosingReviewRequired)Review.Add(result.EmpireIndex);
            if(result.ManualBattleAtLimit || result.OpenDraftAtLimit || result.ClosingReplyAtLimit)NoEnd.Add(result.EmpireIndex);
            if (ClosingReview.Start(config,view,result) is {} ordinary)Closing.Add(result.EmpireIndex,ordinary);
        }
        internal int Waves;
        internal int RegularWaves;
        internal int TacticalWaves;
        internal readonly Dictionary<int,int> SeatRegularWaves = new();
        internal readonly Dictionary<int,string> Last = new();
        internal readonly Dictionary<int,string> TacticalRetrySignature = new();
        internal readonly DeploymentWake Deployment = new();
    }

}
