using System.Globalization;
using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

// Label the existing pre-dispatch money notice only. Nothing is read from
// another seat. An unbound result always retains its original wording.
internal static class TenetNotice
{
    static string? Label(EmpireCompleteHumanView? input,int seat,int turn)
    {
        if(input?.Meta is not {} m || !m.IsAlive || seat<0 || m.EmpireIndex!=seat || turn<=0 || m.Turn!=turn ||
           m.SandboxFrame<0 || m.SeatObservationSequence is not >0 || m.CapturedAtUtc==default ||
           string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
           m.WorldSeed.HasValue || input.UnavailableSections is not {Count:0} ||
           input.Economy is not {FixedPointScale:>0,MoneyStockRaw:not null,MoneyStockExact:{} amount} e ||
           !BalanceReading.Consistent(e.MoneyStock,amount,e.MoneyStockRaw,e.FixedPointScale))return null;
        return FormattableString.Invariant($"- Before pick_tenet at F{m.SandboxFrame} O{m.SeatObservationSequence}, your treasury was {amount:G29} Money. The following changes were already visible before this order.");
    }

    internal static string Annotate(string alert,LlmToolCall call,ToolProcessOutcome result,EmpireCompleteHumanView? input,int seat,int turn)
    {
        if(call.Name!="pick_tenet" || !result.Succeeded || result.AuditedActions is not [{Cmd:{} cmd,Res:{} ticket}] ||
           cmd.ActionType!="choose_religious_tenet" || ticket.ActionType!=cmd.ActionType || ticket.OrderType!="OrderChooseNextTenet" ||
           string.IsNullOrWhiteSpace(call.Id) || call.Id!=cmd.ActionId || call.Id!=ticket.ActionId ||
           !PlayerViewBoundary.SameFrameScope(input,result.UpdatedView) || Label(input,seat,turn) is not {} label ||
           !alert.StartsWith("- **Updated this turn** Money=",StringComparison.Ordinal) ||
           alert.Split('\n')[0]!="- **Updated this turn** Money="+input!.Economy.MoneyStockExact!.Value.ToString("G29",CultureInfo.InvariantCulture) ||
           !ToolDeliveryProof.NoticePart(alert+"\n\n",true) || label.Length+alert.Length+3>8192)return alert;
        return label+"\n"+alert;
    }

    internal static bool Bound(string prefix,LlmToolCall call,GameActionCommandDto cmd,GameActionResultDto result,
        EmpireCompleteHumanView source,EmpireCompleteHumanView after)
    {
        if(cmd.Parameters is not {Count:4} p || p.GetValueOrDefault("tenetName") is not {Length:>0 and <=160} choice ||
           choice.Any(c=>!char.IsAsciiLetterOrDigit(c) && c is not ('_' or '-')) ||
           string.IsNullOrWhiteSpace(call.ArgumentsJson) || Label(source,source.Meta.EmpireIndex,source.Meta.Turn) is not {} label ||
           !prefix.StartsWith(label+"\n- **Updated this turn** Money="+source.Economy.MoneyStockExact!.Value.ToString("G29",CultureInfo.InvariantCulture)+"\n",StringComparison.Ordinal) ||
           prefix.Split("- Before pick_tenet",StringSplitOptions.None).Length!=2 ||
           prefix.Split("Updated this turn",StringSplitOptions.None).Length!=2 ||
           SimulationOrderToolHandler.NextTenetReading(cmd,result,source,after) is not {Length:>0} detail)return false;
        try{
            using var doc=JsonDocument.Parse(call.ArgumentsJson);
            var args=doc.RootElement;
            if(args.ValueKind!=JsonValueKind.Object || args.EnumerateObject().Count()!=1 ||
               !args.TryGetProperty("tenet",out var key) || key.ValueKind!=JsonValueKind.String || !key.ValueEquals(choice))return false;
        }catch(JsonException){
            Console.Error.WriteLine("[TenetNotice] Invalid argument JSON. No tenet notification evidence was recorded.");
            return false;
        }
        return result.VerificationMessage==$"Adopted Religious Tenet `{choice}` (StateReligionIndex=`{p["expectedReligion"]}`, Tier=`{p["expectedTier"]}`)!"+detail;
    }
}
