using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public sealed partial class MatchTelemetryRecorder
{
    internal NoteWindowHistory NoteWindows {get;}=new();
}

public sealed partial class EmpireTurnToolSession
{
    private NoteWindowHistory.Pass? _noteWindow;

    private void BeginNotes(bool ordinary,LlmEndpointProfile profile,EmpireCompleteHumanView view)
    {
        _noteWindow=_recorder.NoteWindows.Begin(ordinary && _spentRounds==0 && _interruption==null &&
            !_replyOnly && _closing==null && !_ctx.InputClosed && !_ctx.LastRefreshFailed &&
            !_ctx.NeedsFreshViewBeforeNextMutation && _config.ContextBudget?.EqualBudgetResearchMode==true,
            _empireIndex,_turn,profile,view);
    }

    private void FinishNotes(int round,bool sameView,EmpireCompleteHumanView current,
        LlmEndpointProfile profile,SessionBudgetResolution budget,DynamicToolPaletteSnapshot menu,
        List<LlmChatMessage> messages,ref string assembled,ref string user,ref int offset,
        PromptTokenBreakdownDto tokens,ref PromptSectionReport report)
    {
        if(_noteWindow?.Offer is not {} offer)return;
        _noteWindow.Discard();
        if(round==1 && sameView && !_ctx.LastRefreshFailed && !_ctx.NeedsFreshViewBeforeNextMutation &&
            !_ctx.InputClosed && _closing==null && current.Meta?.IsReady==false && _noteWindow.Fresh(current))
            AcceptNotes(offer,current,profile,budget,_config.ContextBudget?.ContextWindowTokens,menu.OpenAiTools,
                messages,ref assembled,ref user,ref offset,tokens,ref report);
    }

    // Do not reserve space before the existing HUD, receipts or menu take their share.
    // Work on copies. A failed fit keeps the original prompt, offset and accounting.
    internal static bool AcceptNotes(ThreeFragmentOpening offer,EmpireCompleteHumanView current,
        LlmEndpointProfile profile,SessionBudgetResolution budget,int? window,IReadOnlyList<object> tools,
        List<LlmChatMessage> messages,ref string assembled,ref string user,ref int offset,
        PromptTokenBreakdownDto tokens,ref PromptSectionReport report)
    {
        try{
            if(messages is not [{Role:"system",Content:{Length:>0}},{Role:"user",Content:{} text}] ||
               text!=user || offset!=user.Length || !user.StartsWith(assembled,StringComparison.Ordinal) ||
               !profile.IsXsRelay() || profile.IsLocalCli() || profile.Stream || !profile.RequireServedModelMatch ||
               !profile.ParallelToolCalls || !profile.DeepSeekTools() || budget.BudgetMode!="EqualBudgetResearch" ||
               window is not >0 || tools.Count==0 || !budget.Policy.IsHighCapacity ||
               tokens.EmpireIndex!=current.Meta.EmpireIndex || tokens.Turn!=current.Meta.Turn ||
               tokens.TotalChars!=assembled.Length || report.TotalChars!=assembled.Length ||
               report.GuardLevel!=0 || report.GuardDemotions.Count!=0 || !report.WithinTarget || !report.WithinSoftBudget ||
               !offer.TryRender(current,assembled,out string next,out int layerTokens))return false;
            string proposed=next+user[assembled.Length..];
            int delta=next.Length-assembled.Length;
            if(delta<=0 || proposed.Length>Math.Min(budget.Policy.SoftBudgetChars,budget.Policy.TargetUserPromptChars) ||
               proposed.Length>Math.Min(report.EffectiveSoftBudgetChars,report.EffectiveTargetUserPromptChars) ||
               proposed.Length>budget.Policy.ContinuationTriggerChars ||
               proposed.Length>budget.Policy.ContinuationHardBudgetChars)return false;
            var changed=PromptBudget.Measure(next);
            changed.SoftBudgetCharsOverride=report.SoftBudgetCharsOverride;
            changed.TargetUserPromptCharsOverride=report.TargetUserPromptCharsOverride;
            if(changed.TotalChars!=next.Length || changed.GetSectionChars("L4")!=report.GetSectionChars("L4")+delta ||
               changed.SectionChars.Count!=report.SectionChars.Count ||
               report.SectionChars.Any(p=>p.Key!="L4" && changed.GetSectionChars(p.Key)!=p.Value))return false;
            string wire=OpenAiStreamingClient.BuildChatCompletionsPayloadJson(profile,
                [messages[0],new LlmChatMessage{Role="user",Content=proposed}],false,tools,"auto",true);
            if(RequestBudgetCheck.Measure(budget,window,profile,wire) is not {Enforced:true,PreflightViolation:null})
                return false;
            int estimated=ManualRepository.EstimateTokens(next);
            report=changed;
            tokens.Layer4MemoryAndActionsTokens=layerTokens;
            tokens.TotalChars=next.Length;
            tokens.TotalEstimatedTokens=estimated;
            assembled=next;
            user=proposed;
            offset=proposed.Length;
            messages[1].Content=proposed;
            return true;
        }catch(Exception ex) when(ex is not (OperationCanceledException or OutOfMemoryException)){
            System.Diagnostics.Trace.TraceWarning("Kept the original notebook prompt because the final request check failed ({0}).",ex.GetType().Name);
            return false;
        }
    }
}
