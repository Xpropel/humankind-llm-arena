using System.Text.Json.Serialization;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

// Lengths are UTF-16 code units, as in ToolDeliveryProof.BodyChars.
// Alert hashes describe only bytes emitted by the turn formatter. No text
// from these envelopes can complete a missing order fact.
public sealed record FramedOrder(int Schema,string Action,Tools.ReadAlertBoundary? Leading,
    Tools.ReadAlertBoundary Reply,Tools.ReadAlertBoundary? Trailing);

public sealed partial record ToolDeliveryProof
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public FramedOrder? OrderText {get;init;}

    internal static bool NoticePart(string piece,bool leading)
    {
        if(piece.Length is <4 or >8192 || (leading ? !piece.EndsWith("\n\n",StringComparison.Ordinal)
           : !piece.StartsWith("\n",StringComparison.Ordinal)))return false;
        string text=leading?piece[..^2]:piece[1..];
        if(!MapPageReading.NoticeOnly(text) || text.Contains('\r') || text.Contains('\0') ||
           new[]{"SUCCESS:","ERROR","Observed army ","Own order ","MultiTurnGoTo","Destination (",
                 "Workplaces=[","Changes=[","City Yields:","Empire Totals:","[Player view T","[Superseded T"}
               .Any(t=>text.Contains(t,StringComparison.OrdinalIgnoreCase)))return false;
        var lines=text.Split('\n');
        if(lines.Length>64 || !lines[0].StartsWith("- ",StringComparison.Ordinal))return false;
        foreach(var line in lines){
            int at=line.StartsWith("- ",StringComparison.Ordinal)?2:line.StartsWith("  - ",StringComparison.Ordinal)?4:0;
            if(at==0 || line.Length<=at || char.IsWhiteSpace(line[at]))return false;
        }
        return true;
    }
    internal ToolDeliveryProof WithFramedOrder(LlmToolCall call,Tools.ToolProcessOutcome outcome,
        EmpireCompleteHumanView? source,int viewer,int turn,string delivered)
    {
        var head=outcome.ReadAlert;
        var end=outcome.TurnAlert;
        var after=outcome.UpdatedView;
        ToolDeliveryProof Empty()=>OrderText==null?this:this with {OrderText=null};
        if(head==null && end==null || call.Name is not ("move_army" or "city_workers" or "enact_civic" or "city_buyout" or "resolve_event" or "diplomacy" or "army_upkeep" or "pick_tenet") ||
           !outcome.Succeeded || outcome.AuditedActions is not [{Cmd:{} cmd,Res:{} result}] ||
           call.Id is not {Length:>0} || cmd.ActionId!=call.Id || result.ActionId!=call.Id ||
           cmd.ActionType!=result.ActionType || (call.Name,result.ActionType,result.OrderType) is not
             (("move_army","move_army","OrderGoTo") or
              ("city_workers","adjust_workplace_population","OrderMoveWorkplacePopulation") or
              ("enact_civic","activate_civic","OrderActivateCivic") or
              ("army_upkeep","disband_units","OrderDisbandUnits") or
              ("diplomacy","diplomatic_action","OrderDiplomaticAction") or
              ("resolve_event","resolve_osmosis_event","OrderPurchaseCulturalOsmosisEvent") or
              ("pick_tenet","choose_religious_tenet","OrderChooseNextTenet") or
              ("city_buyout","buyout_construction","OrderBuyoutConstructionAt") or
              ("city_buyout","buyout_available_construction","OrderBuyoutAvailableConstruction")) ||
           !result.Succeeded || result.IsTimeout || result.OrderResponse!="Valid" || result.PostOrderResponse!="Valid" ||
           OrderAudit.Kind(result)!=OrderAudit.Applied || string.IsNullOrWhiteSpace(result.VerificationMessage) ||
           source?.Meta is not {} a || after?.Meta is not {} b || !PlayerViewBoundary.SameFrameScope(source,after) ||
           a.EmpireIndex!=viewer || a.Turn!=turn || !a.IsAlive || !b.IsAlive || a.WorldSeed.HasValue || b.WorldSeed.HasValue ||
           InputFrame!=a.SandboxFrame || ReturnedFrame!=b.SandboxFrame || InputFrame>=ReturnedFrame ||
           InputObservation is not >0 || InputObservation!=a.SeatObservationSequence || ReturnedObservation!=b.SeatObservationSequence ||
           !(ReturnedObservation>InputObservation) || InputCapturedAtUtc!=a.CapturedAtUtc || ReturnedCapturedAtUtc!=b.CapturedAtUtc ||
           !(ReturnedCapturedAtUtc>InputCapturedAtUtc) || !HasFullBody(delivered) ||
           delivered[..BodyChars]!=outcome.Feedback.TrimEnd())return Empty();
        // Keep both notices. The separate buyout ledger remains the source of the payment.
        if(call.Name=="city_buyout"){
            bool queuedBuyout=result.ActionType=="buyout_construction";
            if(head==null || result.PostOrderResponseValue!=1 ||
               !string.IsNullOrEmpty(result.FailureCode) || result.EngineFailureFlags is {Count:>0} ||
               cmd.Parameters?.GetValueOrDefault("currency")!="Money" ||
               result.ObservedBuyout is not {Completed:true,HasBeenBoughtOut:true,OrderCurrencyType:"Money",
                   HasBeenBuyWith:"Money",FailureFlags:"None",Project:null,MoneyPaidExact:>=0,
                   PopulationInvested:null,CompletionMoneyPaidExact:null,
                   CompletionPopulationInvestedExact:null,SettlementGuid:>0,ConstructionId:>0} stamp ||
               stamp.ActionId!=call.Id || stamp.OrderType!=result.OrderType || stamp.ViewerEmpireIndex!=viewer ||
               stamp.Turn!=turn || stamp.GameId!=a.GameId || stamp.LoadId!=a.LoadId ||
               string.IsNullOrWhiteSpace(a.GameId) || string.IsNullOrWhiteSpace(a.LoadId) ||
               cmd.Parameters.GetValueOrDefault("settlementGuid")!=stamp.SettlementGuid.ToString(System.Globalization.CultureInfo.InvariantCulture))return Empty();
            if(queuedBuyout){
                if(stamp.TileIndex is not >=0 || stamp.InfluencePaidExact!=null || cmd.Parameters.Count!=4 ||
                   cmd.Parameters.GetValueOrDefault("constructionIndex")!="0" ||
                   cmd.Parameters.GetValueOrDefault("constructionId")!=stamp.ConstructionId.ToString(System.Globalization.CultureInfo.InvariantCulture))return Empty();
            }else{
                if(stamp.TileIndex!=null || stamp.InfluencePaidExact is not (null or 0m) ||
                   string.IsNullOrWhiteSpace(stamp.DefinitionName) || !stamp.DefinitionName.StartsWith("Infrastructure_",StringComparison.Ordinal) || cmd.Parameters.Count!=3 ||
                   cmd.Parameters.GetValueOrDefault("constructibleName")!=stamp.DefinitionName)return Empty();
            }
        }
        int first=head?.Chars??0,last=end?.Chars??0;
        if(first is <0 or >8192 || last is <0 or >8192 || first+last>=BodyChars)return Empty();
        string prefix=delivered[..first],suffix=delivered[(BodyChars-last)..BodyChars];
        if(head!=null && (!NoticePart(prefix,true) || Tools.ReadAlertBoundary.From(prefix)!=head) ||
           end!=null && (!NoticePart(suffix,false) || Tools.ReadAlertBoundary.From(suffix)!=end))return Empty();
        if(call.Name=="pick_tenet" && (head==null || end!=null || !string.IsNullOrEmpty(outcome.ErrorCode) ||
           !TenetNotice.Bound(prefix,call,cmd,result,source,after)))return Empty();
        if(call.Name=="army_upkeep" && (head==null || end!=null || !string.IsNullOrEmpty(outcome.ErrorCode) ||
           !Tools.SimulationOrderToolHandler.ExactRemovalWithFame(call,cmd,result,source,after,prefix)))return Empty();
        if(call.Name=="resolve_event"){
            // Frame only the exact bound civic purchase. The notices cannot supply the result.
            string detail=Tools.SimulationOrderToolHandler.OsmosisCivicPurchase(cmd,result,source,after);
            if(detail.Length==0 || !result.VerificationMessage.TrimEnd().EndsWith(detail,StringComparison.Ordinal) ||
                new[]{"Cultural osmosis","Active civic choice","Purchase quote","stability | Current",
                    "resolved via","completed technologies"}.Any(s=>prefix.Contains(s,StringComparison.OrdinalIgnoreCase) ||
                        suffix.Contains(s,StringComparison.OrdinalIgnoreCase)))return Empty();
            try{
                if(string.IsNullOrWhiteSpace(call.ArgumentsJson))return Empty();
                using var arguments=System.Text.Json.JsonDocument.Parse(call.ArgumentsJson);
                var args=arguments.RootElement;
                if(args.ValueKind!=System.Text.Json.JsonValueKind.Object || args.EnumerateObject().Count()!=2 ||
                    !args.TryGetProperty("eventId",out var key) || key.ValueKind!=System.Text.Json.JsonValueKind.String ||
                    key.GetString()!=cmd.Parameters["playerEventId"] || !args.TryGetProperty("choice",out var choice) ||
                    choice.ValueKind!=System.Text.Json.JsonValueKind.String || !choice.ValueEquals("purchase"))return Empty();
            }catch(Exception e) when(e is System.Text.Json.JsonException or InvalidOperationException or ArgumentException){return Empty();}
        }
        if(call.Name=="diplomacy" && (!string.IsNullOrEmpty(outcome.ErrorCode) ||
            !(cmd.Parameters?.GetValueOrDefault("action")=="SignAgreement"
                ?ExactSignedOrder(call,cmd,result,source,after,prefix,suffix)
                :ExactOfferOrder(call,cmd,result,source,after,prefix,suffix))))return Empty();
        string reply=delivered[first..(BodyChars-last)];
        if(reply!="SUCCESS: "+result.VerificationMessage.TrimEnd() || reply.Split("SUCCESS: ").Length!=2 ||
           reply.Split('\n').Any(l=>l.StartsWith("ERROR",StringComparison.Ordinal)))return Empty();
        return this with {OrderText=new(1,result.ActionType,head,Tools.ReadAlertBoundary.From(reply),end)};
    }
}
