using System.Globalization;
using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

// Only a one-item queue and a visible conversion on the same district.
// Keep typed facts. Neither a quote nor a later treasury can identify the payment.
internal sealed record ClosingPurchase(ulong City,int Center,int Region,ulong Construction,int Site,ulong District,
    string Name,int At,decimal Paid,decimal Before,decimal After)
{
    private static decimal? Money(EmpireCompleteHumanView v)=>
        v.Economy is {FixedPointScale:1000,MoneyStockRaw:not null,MoneyStockExact:decimal n} e &&
        BalanceReading.Consistent(e.MoneyStock,n,e.MoneyStockRaw,e.FixedPointScale)?n:null;

    private bool Listed(EmpireCompleteHumanView view,bool prior)
    {
        int width=view.Meta.WorldWidth;
        if(width<=0 || Center<0 || Center>=(long)width*view.Meta.WorldHeight || Region<0 || Site==Center ||
           view.Settlements is not {} cities || cities.Any(x=>x==null || x.Districts==null || x.Districts.Any(d=>d==null)) ||
           cities.Where(x=>x.SettlementGuid==City || x.TileIndex==Center).Take(2).ToArray() is not [{Status:"City"} c] ||
           c.SettlementGuid!=City || c.TileIndex!=Center || c.Column!=Center%width || c.Row!=Center/width ||
           c.MainTerritoryIndex!=Region || c.ConstructionQueue is not {} queue ||
           c.ObservedConstructionQueueLength!=queue.Count || queue.Count!=(prior?1:0) ||
           prior && (queue[0] is not {QueueIndex:0} q || q.ConstructionId!=Construction ||
             q.DefinitionName!=Name || q.TargetTileIndex!=Site || q.TargetColumn!=Site%width || q.TargetRow!=Site/width) ||
           FieldIdentity.Visible(view,Site) is not {} h || h.VisibleDistrictGuid!=District || h.TerritoryIndex!=Region ||
           view.Map.ExploredHexTiles.Any(x=>x==null) ||
           view.Map.ExploredHexTiles.Count(x=>x.TileIndex==Site || x.VisibleDistrictGuid==District ||
              x.Column==h.Column && x.Row==h.Row)!=1 ||
           cities.SelectMany(x=>x.Districts).Count(x=>x.TileIndex==Site || x.DistrictGuid==District)!=1 ||
           c.Districts.Where(x=>x.TileIndex==Site).Take(2).ToArray()
                is not [{DistrictType:"Extension",InactiveFlags:"None",ExtractResource:false} d] ||
           d.DistrictGuid!=District || d.Column!=h.Column || d.Row!=h.Row || h.DistrictName!=d.DefinitionName ||
           string.IsNullOrWhiteSpace(d.DefinitionName))return false;
        return prior?d.DefinitionName!=Name:d.DefinitionName==Name;
    }

    private static bool ExactSelection(string args,ulong id)
    {
        if(args.Length is 0 or >512)return false;
        using var doc=JsonDocument.Parse(args);
        var p=doc.RootElement;
        return p.ValueKind==JsonValueKind.Object && p.EnumerateObject().Count()==3 &&
            p.TryGetProperty("cityId",out var key) && key.ValueKind==JsonValueKind.String &&
            key.GetString()==id.ToString(CultureInfo.InvariantCulture) &&
            p.TryGetProperty("index",out var slot) && slot.ValueKind==JsonValueKind.Number &&
            slot.TryGetInt32(out int n) && n==0 && p.TryGetProperty("mode",out var mode) &&
            mode.ValueKind==JsonValueKind.String && mode.GetString()=="money";
    }

    internal static ClosingPurchase? Read(ToolCallAuditLine row,EmpireCompleteHumanView input,ToolProcessOutcome result)
    {
        if(row is not {ToolName:"city_buyout",OrderRows:1,VerifiedActions:1,Observation:{} obs,Delivery:{} d,
              PendingVerification:false,Succeeded:true,IsEndTurnGate:false} || !string.IsNullOrEmpty(row.ErrorCode) ||
           !Guid.TryParseExact(row.ReceiptId,"N",out var key) || key==Guid.Empty ||
           result is not {Succeeded:true,ReadAlert:null,UpdatedView:{} output,AuditedActions:[(var c,var r)]} ||
           !string.IsNullOrEmpty(result.ErrorCode) || c is not {ActionType:"buyout_construction",Parameters:{Count:4} p} ||
           c.ActionId!=row.ToolCallId || string.IsNullOrWhiteSpace(c.ActionId) ||
           r is not {Succeeded:true,IsTimeout:false,OrderType:"OrderBuyoutConstructionAt",PostOrderResponseValue:1,
              OrderResponse:"Valid",PostOrderResponse:"Valid",OutcomeKind:OrderOutcomeKind.Applied,
              ObservedBuyout:{SettlementGuid:>0,ConstructionId:>0,Completed:true,HasBeenBoughtOut:true,FailureFlags:"None",
                 HasBeenBuyWith:"Money",OrderCurrencyType:"Money",MoneyPaidExact:decimal paid,TileIndex:int tile,Project:null,
                 InfluencePaidExact:null,PopulationInvested:null,CompletionMoneyPaidExact:null,
                 CompletionPopulationInvestedExact:null} proof} ||
           r.ActionId!=c.ActionId || r.ActionType!=c.ActionType || r.EngineFailureFlags is {Count:>0} ||
           !string.IsNullOrEmpty(r.FailureCode) || paid<=0 || !BuyoutPaymentGuard.Bound(c,proof) ||
           p.GetValueOrDefault("settlementGuid")!=proof.SettlementGuid.ToString(CultureInfo.InvariantCulture) ||
           p.GetValueOrDefault("constructionIndex")!="0" || p.GetValueOrDefault("currency")!="Money" ||
           p.GetValueOrDefault("constructionId")!=proof.ConstructionId.ToString(CultureInfo.InvariantCulture) ||
           !ExactSelection(row.ArgumentsJson,proof.SettlementGuid) ||
           proof.DefinitionName is not {Length:>10 and <=72} name || !name.StartsWith("Extension_",StringComparison.Ordinal) ||
           name.Any(x=>!char.IsAsciiLetterOrDigit(x) && x!='_') ||
           Money(input) is not decimal first || Money(output) is not decimal last || first-last!=paid ||
           input.Settlements.Where(s=>s?.SettlementGuid==proof.SettlementGuid).Take(2).ToArray() is not [var city] ||
           FieldIdentity.Visible(output,tile)?.VisibleDistrictGuid is not ulong district || district==0)return null;
        var note=new ClosingPurchase(proof.SettlementGuid,city.TileIndex,city.MainTerritoryIndex,proof.ConstructionId,
            tile,district,name,output.Meta.SandboxFrame,paid,first,last);
        if(!note.Listed(input,true) || !note.Listed(output,false) ||
           row.EmpireIndex!=input.Meta.EmpireIndex || row.Turn!=input.Meta.Turn ||
           d!=ToolDeliveryProof.Capture(result.Feedback,row.EmpireIndex,row.Turn,input,output,
               row.ToolName,row.ArgumentsJson,action:row.ToolCallId) ||
           d.InputFrame!=input.Meta.SandboxFrame || d.ReturnedFrame!=note.At ||
           obs.Turn!=row.Turn || obs.EmpireIndex!=row.EmpireIndex || obs.GameId!=input.Meta.GameId ||
           obs.LoadId!=input.Meta.LoadId || obs.InputFrame!=d.InputFrame || obs.ReturnedFrame!=d.ReturnedFrame ||
           obs.ActionIds is not [var action] || action!=c.ActionId || obs.Input.ValueKind!=JsonValueKind.Object ||
           obs.Returned is not {ValueKind:JsonValueKind.Object} returned ||
           PlayerOrderObservation.Capture(row.EmpireIndex,row.Turn,input,result) is not {Returned:{} end} expected ||
           obs.Input.GetRawText()!=expected.Input.GetRawText() || returned.GetRawText()!=end.GetRawText())return null;
        var read=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(row.EmpireIndex,c,r,input,output);
        var body=result.Feedback.TrimEnd();
        string main="SUCCESS: "+read.Feedback;
        if(read.Outcome!=OrderOutcomeKind.Applied || r.VerificationMessage!=read.Feedback ||
           !body.StartsWith(main,StringComparison.Ordinal) || d.BodyChars!=body.Length)return null;
        string tail=body[main.Length..];
        if(tail.Length==0?result.TurnAlert!=null:
           result.TurnAlert!=ReadAlertBoundary.From(tail) || !ToolDeliveryProof.NoticePart(tail,false))return null;
        return note;
    }

    internal string? Opening(EmpireCompleteHumanView current,int turn,int seat)
    {
        if(!Listed(current,false) || Money(current) is not decimal cash)return null;
        return FormattableString.Invariant(
            $"[Prior buyout T{turn-1} E{seat} F{At}] City {City} completed {Name} (queue ID {Construction}). Paid {Paid:G29} Money. Treasury then {Before:G29} -> {After:G29}. T{turn} F{current.Meta.SandboxFrame}: district still visible, queue empty, treasury {cash:G29}.");
    }
}
