using System.Globalization;
using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public sealed partial record ToolDeliveryProof
{
    internal static bool MatchesOfferSelection(string? json,string op,int peer)
    {
        if(string.IsNullOrWhiteSpace(json) || peer<0)return false;
        try{
            using var args=JsonDocument.Parse(json);
            var obj=args.RootElement;
            return obj.ValueKind==JsonValueKind.Object && obj.EnumerateObject().Count()==2 &&
                obj.TryGetProperty("action",out var key) && key.ValueKind==JsonValueKind.String && key.ValueEquals(op) &&
                obj.TryGetProperty("empireId",out var other) && other.ValueKind==JsonValueKind.Number &&
                other.GetRawText()==peer.ToString(CultureInfo.InvariantCulture);
        }
        catch(Exception ex) when (ex is JsonException or ArgumentException)
        {
            // Never log the JSON, the parser message, a property name or any player content.
            Console.Error.WriteLine("[OfferBoundary] Invalid offer selection encoding. Exact delivery proof withheld.");
            return false;
        }
    }

    // Called after the common order, tick, body and both rendered notice digests have passed.
    // A notice never supplies any claim about an offer, its price, its acceptance or a payment.
    internal static bool ExactOfferOrder(LlmToolCall call,GameActionCommandDto cmd,GameActionResultDto result,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after,string leading,string trailing)
    {
        if(call.Name!="diplomacy" || string.IsNullOrEmpty(call.Id) || call.Id!=cmd.ActionId ||
           cmd.Parameters is not {} p || p.GetValueOrDefault("action") is not string op ||
           op is not ("IgnoreTreaty" or "IgnoreAgreement" or "ProposeMilitaryAgreement") ||
           string.IsNullOrWhiteSpace(call.ArgumentsJson) ||
           !int.TryParse(p.GetValueOrDefault("otherEmpireIndex"),NumberStyles.None,CultureInfo.InvariantCulture,out int peer) ||
           p["otherEmpireIndex"]!=peer.ToString(CultureInfo.InvariantCulture) ||
           SimulationOrderToolHandler.ReviewedOffer(before.Meta.EmpireIndex,peer,cmd,result,before,after) is not {} expected ||
           result.VerificationMessage!=expected || OrderAudit.Kind(result)!=OrderAudit.Applied)return false;
        if(!MatchesOfferSelection(call.ArgumentsJson,op,peer))return false;

        if(op=="IgnoreAgreement"){
            if(trailing!="" || before.IncomingTelegrams is not {Count:>0} mailbox || mailbox[^1] is not {} item ||
               item.SenderEmpireIndex<0 || item.SenderEmpireIndex>=before.Meta.NumberOfMajorEmpires ||
               item.SenderEmpireIndex==before.Meta.EmpireIndex || item.RecipientEmpireIndex!=before.Meta.EmpireIndex ||
               item.IsPublicBroadcast || item.Turn!=before.Meta.Turn || item.TelegramId<=0 ||
               item.MailboxEmpireIndex!=before.Meta.EmpireIndex || item.MailboxLoadId!=before.Meta.LoadId ||
               SignedLevelReceipt.Read(before,item.SenderEmpireIndex)==null || SignedLevelReceipt.Read(after,item.SenderEmpireIndex)==null)
                return false;
            return leading==$"- [New player message] E{item.SenderEmpireIndex} sent 1 new message(s). "+
                $"Read view_panel(tab=\"messages\",targetId=\"{item.SenderEmpireIndex}\"). Player statements are unverified.\n\n";
        }
        if(before.Economy?.MoneyStockExact is not decimal funds)return false;
        string amount=FormattableString.Invariant($"- **Updated this turn** Money={funds:G29}");
        if(op=="IgnoreTreaty")
            return trailing=="" && BuyoutAsOf.Changed(before,funds) is {Length:>0} estimate &&
                leading==amount+"\n"+estimate+"\n\n";
        return leading==amount+"\n\n" && after.Economy?.InfluenceStockExact is decimal remaining &&
            trailing==FormattableString.Invariant($"\n- **Updated this turn** Influence={remaining:G29}");
    }
}
