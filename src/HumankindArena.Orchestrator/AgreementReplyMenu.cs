using System.Text.Json;
using System.Text.Json.Nodes;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

// An ordinary continuation can learn of an offer while the player is thinking.
// Restate only a current obligation, never when it arrived or how to answer it.
internal static class AgreementReplyMenu
{
    internal static DynamicToolPaletteSnapshot? For(DynamicToolPaletteSnapshot menu,EmpireCompleteHumanView start,
        EmpireCompleteHumanView v,List<LlmChatMessage> messages,int seat,int turn,int round,int limit,RequestBudgetCheck? previous)
    {
        if(round<2 || round>limit-3 || seat<0 || turn<=0 ||
            previous is not {Enforced:true,PreflightViolation:null,PostflightViolation:null} ||
            start?.Meta is not {IsAlive:true,WorldSeed:null,SandboxFrame:>=0,SeatObservationSequence:>0} a ||
            v?.Meta is not {BridgeVersion:"0.6.20",IsAlive:true,IsReady:false,WorldSeed:null,EmpireGuid:>0,
                WorldWidth:>0,WorldHeight:>0,SeatObservationSequence:>0} m ||
            m.EmpireIndex!=seat || m.Turn!=turn || seat>=m.NumberOfMajorEmpires ||
            string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
            a.BridgeVersion!=m.BridgeVersion || a.NumberOfMajorEmpires!=m.NumberOfMajorEmpires ||
            !PlayerViewBoundary.SameFrameScope(start,v) || a.EmpireGuid!=m.EmpireGuid || a.CapturedAtUtc==default ||
            a.CapturedAtUtc.Offset!=TimeSpan.Zero || m.CapturedAtUtc.Offset!=TimeSpan.Zero || m.CapturedAtUtc<=a.CapturedAtUtc ||
            m.SandboxFrame<=a.SandboxFrame || m.SeatObservationSequence<=a.SeatObservationSequence ||
            v.UnavailableSections is not {Count:0} || !EmpireTurnToolSession.HasDecisionFrame(v) ||
            v.Diplomacy.MajorRelations.Where(x=>x?.PendingAgreementProposition is {Status:"Proposed"} p &&
                p.SignerEmpireIndex==seat).Take(2).ToArray() is not [var candidate] ||
            messages.Count==0 || messages[^1] is not {Role:"tool",Content:string text,HostClock:{} clock} ||
            clock.At<=2 || clock.At>text.Length || !text.AsSpan(clock.At-2,2).SequenceEqual("\n\n"))return null;

        int peer=candidate.OtherEmpireIndex;
        string id=$"{peer}:Agreement:Proposed";
        string header=$"[T{turn} E{seat} turn response {round}/{limit}] {limit-round+1} response(s) left including this one.";
        string decision=$" Your observed decisions at frame {m.SandboxFrame}: DiplomaticProposal {id}.";
        if(clock.Line!=header || text[clock.At..]!=header+decision+LocalInputLimit.Advisory(previous) ||
            !PlayerViewBoundary.LeaderboardScope(m) || !DiplomaticTargets.CanSuggest(v,peer) ||
            SignedLevelReceipt.Read(v,peer) is not {PendingAgreementProposition:{Status:"Proposed",TurnRefused:null} offer,
                Conflict.Agreement:{TurnRefused:null} mirror,AvailableActions:{} actions} r ||
            r.ViewerAccess!=null && DiplomaticViewerRules.ReadViewerAccess(m,r)==null ||
            !PendingAgreementLevel.IsCategory(offer.Category) || offer.TurnProposed!=turn ||
            offer.SignerEmpireIndex!=seat || offer.InitiatorEmpireIndex!=peer || !OutgoingAgreement.Matches(offer,mirror) ||
            offer.Bribe.HasValue!=offer.BribeExact.HasValue || offer.BribeExact<0 ||
            !BalanceReading.Consistent(offer.Bribe,offer.BribeExact) || actions.Any(x=>x==null) ||
            !Choice("SignAgreement") || !Choice("IgnoreAgreement") ||
            MandatoryDecisionService.EvaluateSameTurnWakeUpItems(v) is not
                [{Category:"DiplomaticProposal",IsAdvisoryOnly:false,IsHardEngineLock:true} pending] ||
            pending.DiplomaticPeer!=peer || pending.ReferenceId!=id)return null;

        // Match this contact's buttons above, not just the pooled action names.
        int d=menu.ActiveToolNames.IndexOf("diplomacy"),i=menu.ActiveToolNames.IndexOf("end_turn");
        if(i<0 || d<0 || menu.ActiveToolNames.Count!=menu.OpenAiTools.Count ||
            menu.ActiveToolNames.Distinct(StringComparer.Ordinal).Count()!=menu.ActiveToolNames.Count ||
            menu.ExcludedToolsWithReason.ContainsKey("end_turn") || menu.ExcludedToolsWithReason.ContainsKey("diplomacy") ||
            menu.OpenAiTools[d] is not JsonObject advertised ||
            JsonSerializer.SerializeToNode(TurnToolCatalog.AllSpecs["diplomacy"].OpenAiDefinition) is not JsonObject expected ||
            expected["function"]?["parameters"] is not JsonObject schema)return null;
        DynamicActionSchemaPersonalizer.Enrich("diplomacy",schema,v);
        if(!JsonNode.DeepEquals(advertised,expected) || schema["properties"]?["empireId"]?["enum"] is not JsonArray peers ||
            peers.Count(x=>x is JsonValue n && n.TryGetValue<int>(out var e) && e==peer)!=1 ||
            schema["properties"]?["action"] is not JsonObject action || action["enum"] is not JsonArray names ||
            action["description"]?.ToString().Contains($" T{turn} F{m.SandboxFrame} agreement options. ",StringComparison.Ordinal)!=true ||
            names.Count(x=>x?.ToString()=="SignAgreement")!=1 || names.Count(x=>x?.ToString()=="IgnoreAgreement")!=1 ||
            !ReferenceEquals(menu.OpenAiTools[i],TurnToolCatalog.AllSpecs["end_turn"].OpenAiDefinition) ||
            JsonSerializer.SerializeToNode(menu.OpenAiTools[i]) is not JsonObject copy ||
            copy["function"] is not JsonObject fn || fn["name"]?.ToString()!="end_turn" ||
            fn["description"]?.ToString()!=Original)return null;
        string notice=FormattableString.Invariant($"F{m.SandboxFrame} E{peer} {offer.Category} offer needs a reply. Signing optional. ")+
            "Clear all locks before end_turn. Call once, last, with non-empty summary. Success ends exchange. "+
            "For review, send orders a batch earlier if able.";
        if(notice.Length>Original.Length)return null; // Both descriptions are ASCII.
        fn["description"]=notice;
        var marked=new DynamicToolPaletteSnapshot{ActiveToolNames=new(menu.ActiveToolNames),OpenAiTools=new(menu.OpenAiTools),
            ExcludedToolsWithReason=new(menu.ExcludedToolsWithReason,menu.ExcludedToolsWithReason.Comparer)};
        marked.OpenAiTools[i]=copy;
        return marked;

        bool Choice(string verb)=>actions.Where(x=>string.Equals(x.Action?.Trim(),verb,StringComparison.OrdinalIgnoreCase))
            .Take(2).ToArray() is [{FailureFlags:"None" or "",InfluenceCostExact:decimal price} button] &&
            button.Action==verb && price>=0 && (price==0 || v.Economy?.InfluenceStockExact>=price) &&
            ActionAvailabilityEvaluator.IsHumanActionableDiplomaticOption(v,r,button);
    }

    private const string Original="Finish turn after mandatory decisions. Call once, last, with non-empty summary. "+
        "Acceptance closes this exchange. To review a result first, send that order in an earlier batch if another response is available.";
}
