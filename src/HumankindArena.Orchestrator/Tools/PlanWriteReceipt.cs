using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

internal static class PlanWriteReceipt
{
    // Presentation only. The caller has already persisted this seat's notebook and
    // recorded the original mirror ticket. Never expose the authored strings here.
    internal static string? Describe(int seat,int turn,EmpireCompleteHumanView view,LlmToolCall call,
        Dictionary<string,string> args,EmpireStrategicNotebookDto book,GameActionCommandDto mirror,
        GameActionResultDto ticket)
    {
        if(seat<0 || turn<1 || view.Meta is not {IsAlive:true,BridgeVersion:"0.6.20",EmpireGuid:>0,
            WorldSeed:null,SandboxFrame:>=0,SeatObservationSequence:>0} m ||
            m.Turn!=turn || m.EmpireIndex!=seat || m.CapturedAtUtc==default || m.CapturedAtUtc.Offset!=TimeSpan.Zero ||
            view.UnavailableSections is not {Count:0} || string.IsNullOrWhiteSpace(m.GameId) ||
            string.IsNullOrWhiteSpace(m.LoadId) || book.GameId!=m.GameId || book.LoadId!=m.LoadId ||
            book.EmpireIndex!=seat || book.LastUpdatedTurn!=turn || book.PinnedMilestones==null ||
            book.TurnChronicle==null || call.Name!="save_notes" || string.IsNullOrWhiteSpace(call.Id) ||
            call.ArgumentsJson is not {Length:>0 and <=49152} raw || args.Count!=3 ||
            mirror.ActionId!=call.Id || mirror.ActionType!="update_strategic_scratchpad" ||
            mirror.Parameters is not {Count:3} p || ticket.ActionId!=call.Id || ticket.ActionType!=mirror.ActionType ||
            p.GetValueOrDefault("turnNote")!="" || p.GetValueOrDefault("grudgeAndPromiseLedger")!=book.DiplomacyAndMilitaryLedger ||
            !ticket.Succeeded || ticket.IsTimeout || ticket.OutcomeKind==OrderOutcomeKind.PendingOrUnverified ||
            ticket.OrderType!="EmpireMemoryScratchpad" || ticket.OrderResponse!="NotGameOrder" ||
            !string.IsNullOrEmpty(ticket.FailureCode) || ticket.EngineFailureFlags is {Count:>0} ||
            ticket.PostOrderResponse!=null || ticket.PostOrderResponseValue!=null)return null;
        try{
            using var doc=JsonDocument.Parse(raw);
            var fields=doc.RootElement;
            bool Bound(string key,string stored)=>
                fields.TryGetProperty(key,out var value) && value.ValueKind==JsonValueKind.String &&
                value.GetString() is string text && text==args.GetValueOrDefault(key) &&
                !string.IsNullOrWhiteSpace(text) && !string.IsNullOrEmpty(stored) &&
                stored.Length<=EmpireStrategicMemoryStore.SoftSectionCharLimit &&
                text.Trim()==stored;
            if(fields.ValueKind!=JsonValueKind.Object || fields.EnumerateObject().Count()!=3 ||
                !Bound("strategy",book.GrandStrategyAndEraPlan) || !Bound("cityPlan",book.CityAndEconomyPlan) ||
                !Bound("techAndSociety",book.ResearchSocietyAndReligionPlan))return null;
        }
        catch(Exception ex) when(ex is JsonException or InvalidOperationException or ArgumentException)
        {
            Console.Error.WriteLine("[PlanWriteReceipt] Could not validate the three notebook fields. Kept the original receipt.");
            return null;
        }
        if(p.GetValueOrDefault("strategicGoals")!="[STRATEGY] "+book.GrandStrategyAndEraPlan+
            "\n\n[CITIES] "+book.CityAndEconomyPlan+"\n\n[TECH/SOCIETY] "+book.ResearchSocietyAndReligionPlan)return null;
        // Totals are retained. This describes this write, not a before/after delta.
        return FormattableString.Invariant(
            $"SUCCESS: [L4] Set only strategy, cityPlan, techAndSociety. No new pin/note. T{turn} Pinned={book.PinnedMilestones.Count}, Chronicle={book.TurnChronicle.Count}.");
    }
}
