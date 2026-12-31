using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public sealed partial class EmpireTurnToolSession
{
    // Keep the existing signing opportunity and all priority openings first.
    private ExpiredPanelReads.PeaceLink? FinishOpening(bool ordinary,int round,EmpireCompleteHumanView initial,
        EmpireCompleteHumanView current,LlmEndpointProfile profile,SessionBudgetResolution budget,
        DynamicToolPaletteSnapshot menu,List<LlmChatMessage> messages,ref string prompt,int offset,
        string assembled,PromptSectionReport report)
    {
        var peace=OpenPeace(ordinary,round,initial,current,profile,budget,menu,messages,ref prompt,offset);
        if(ordinary && round==1)
            _recorder.PreviousMoves.AppendAfterStop(peace==null && !_replyOnly && _closing==null &&
                _interruption==null && !_ctx.InputClosed && !_ctx.LastRefreshFailed && !_ctx.NeedsFreshViewBeforeNextMutation &&
                ReferenceEquals(initial,current) && _config.ContextBudget?.EqualBudgetResearchMode==true,
                _empireIndex,_turn,current,profile,budget,_config.ContextBudget?.ContextWindowTokens,
                menu.OpenAiTools,messages,ref prompt,offset,assembled,report);
        if(ordinary && round==1 && peace==null && _strikeRound is {} token && !_replyOnly && _closing==null &&
            _interruption==null && !_ctx.InputClosed && !_ctx.LastRefreshFailed && !_ctx.NeedsFreshViewBeforeNextMutation &&
            ReferenceEquals(initial,current) && _config.ContextBudget?.EqualBudgetResearchMode==true)
            _recorder.ExpiredPanels.AppendMilitaryCounter(token,current,_empireIndex,_turn,profile,budget,
                _config.ContextBudget?.ContextWindowTokens,menu.OpenAiTools,messages,ref prompt,offset,assembled,report);
        return peace;
    }
}

internal sealed partial class PreviousMoveHistory
{
    // At most one surviving army from the last two-army continuation per seat.
    // Store no record of the stopped actor, original text, path or automated action.
    private readonly Dictionary<int,Note> afterStop=new();

    private static bool OneCell(EmpireCompleteHumanView v,int tile)
    {
        int width=v.Meta.WorldWidth;
        return RouteDisclosure.CurrentCell(v,tile) &&
            v.Map.ExploredHexTiles.Count(h=>h.Column==tile%width && h.Row==tile/width)==1;
    }

    private static bool SameOwnRow(string user,ArmyCompleteState army,int width)
    {
        string tag=FormattableString.Invariant($"- **Own Army `armyId=\"{army.ArmyGuid}\"`** @ **({army.Column},{army.Row})** Terr#");
        int start=user.IndexOf(tag,StringComparison.Ordinal);
        if(start<0 || start>0 && user[start-1]!='\n' || user.LastIndexOf(tag,StringComparison.Ordinal)!=start)return false;
        int end=user.IndexOf('\n',start);
        var row=user.AsSpan(start,(end<0?user.Length:end)-start);
        if(army.GoToDestinationTileIndex is not int tile)return !row.Contains(", GoTo=",StringComparison.Ordinal);
        string goal=FormattableString.Invariant($", GoTo=`({tile%width},{tile/width})` [DestinationTurn={army.GoToDestinationTurn}]");
        return row.Contains(goal,StringComparison.Ordinal) &&
            row.IndexOf(", GoTo=",StringComparison.Ordinal)==row.LastIndexOf(", GoTo=",StringComparison.Ordinal);
    }

    internal bool AppendAfterStop(bool eligible,int seat,int turn,EmpireCompleteHumanView v,LlmEndpointProfile profile,
        EmpireTurnToolSession.SessionBudgetResolution budget,int? window,IReadOnlyList<object> tools,
        List<LlmChatMessage> messages,ref string prompt,int offset,string assembled,PromptSectionReport report)
    {
        Note n;
        lock(notes){
            if(!afterStop.Remove(seat,out var found) || notes.Keys.Any(k=>k.Seat==seat))return false;
            n=found;
        }
        try{
            const string marker="[Own moves T";
            if(!eligible || (long)n.Turn+1!=turn || n.AfterContinuation is not int at ||
                v?.Meta is not {IsReady:false} m || Identify(v,seat,turn)!=n.Scope ||
                m.SandboxFrame<=n.Frame || m.SeatObservationSequence<=n.Sequence || m.CapturedAtUtc<=n.Time ||
                v.Military.OwnArmyCount!=v.Military.OwnArmies.Count || !OneCell(v,at) || !OneCell(v,n.Goal) ||
                Own(v,n.Army,n.Members) is not {State:"Idle",OwnCondition:{HasGoToAction:bool active,CanFurtherGoToAction:bool next}} army ||
                ArmyReadinessOptions.Continuing(v) is not {} group || group.Contains(army)!=next ||
                !OneCell(v,army.TileIndex) ||
                messages is not [{Role:"system",Content:{Length:>0} system},{Role:"user",Content:{} user}] ||
                offset!=prompt.Length || user!=prompt || user!=assembled || !SameOwnRow(user,army,n.Scope.Width) ||
                system.Contains(marker,StringComparison.OrdinalIgnoreCase) || user.Contains(marker,StringComparison.OrdinalIgnoreCase) ||
                !profile.IsXsRelay() || profile.IsLocalCli() || profile.Stream || !profile.RequireServedModelMatch ||
                !profile.ParallelToolCalls || !profile.DeepSeekTools() || budget.BudgetMode!="EqualBudgetResearch" ||
                !budget.Policy.IsHighCapacity || window is not >0 || tools.Count==0 ||
                report.TotalChars!=assembled.Length || report.GuardLevel!=0 || report.GuardDemotions.Count!=0)return false;
            string state;
            if(active){
                if(army.TileIndex==n.Goal || army.GoToDestinationTileIndex!=n.Goal ||
                    army.GoToDestinationTurn is not (>=0 and <int.MaxValue))return false;
                state="Same goal active. Arrival unconfirmed.";
            }else{
                if(next || army.GoToDestinationTileIndex!=null || army.GoToDestinationTurn!=null)return false;
                state=army.TileIndex==n.Goal?"At the selected tile. GoTo inactive.":"Off target. GoTo inactive. Cause unknown.";
            }
            int w=n.Scope.Width;
            string line=FormattableString.Invariant($"\n{marker}{n.Turn}, checked at T{turn} E{seat} F{m.SandboxFrame}]\n")+
                FormattableString.Invariant($"Army {n.Army} at ({army.Column},{army.Row}). After continue_routes F{n.Frame} ({at%w},{at/w}), goal ({n.Goal%w},{n.Goal/w}). ")+
                state+" Do not repeat orders to check progress.\n";
            long size=(long)prompt.Length+line.Length;
            if(line.Length>256 || size>Math.Min(report.EffectiveSoftBudgetChars,report.EffectiveTargetUserPromptChars) ||
                size>Math.Min(budget.Policy.SoftBudgetChars,budget.Policy.TargetUserPromptChars) ||
                size>Math.Min(budget.Policy.ContinuationHardBudgetChars,budget.Policy.ContinuationTriggerChars))return false;
            string proposed=prompt+line;
            string wire=OpenAiStreamingClient.BuildChatCompletionsPayloadJson(profile,
                [messages[0],new LlmChatMessage{Role="user",Content=proposed}],false,tools,"auto",true);
            if(RequestBudgetCheck.Measure(budget,window,profile,wire) is not {Enforced:true,PreflightViolation:null})return false;
            messages[1].Content=prompt=proposed;
            return true;
        }catch(Exception ex) when(ex is not (OperationCanceledException or OutOfMemoryException)){
            System.Diagnostics.Trace.TraceWarning("Skipped a route reminder ({0}).",ex.GetType().Name);
            return false;
        }
    }
}
