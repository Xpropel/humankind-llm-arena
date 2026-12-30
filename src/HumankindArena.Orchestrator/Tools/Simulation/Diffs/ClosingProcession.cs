using System.Globalization;
using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

// Temporary per-profile evidence only. No saved text, settlement label, religion label or order ID.
internal sealed record ClosingProcession(ulong City,int Center,int Land,int At,DateTimeOffset Captured,
    long Observation,int Duration,decimal Quote,decimal Before,decimal After)
{
    internal const string Header="[Prior procession T";
    private const string Effect="Status_Settlement_Procession";

    private static decimal? Cash(EmpireCompleteHumanView v)=>
        v.Economy is {FixedPointScale:1000,MoneyStockRaw:not null,MoneyStockExact:decimal n} e &&
        BalanceReading.Consistent(e.MoneyStock,n,e.MoneyStockRaw,e.FixedPointScale)?n:null;

    private SettlementCompleteState? Own(EmpireCompleteHumanView v)
    {
        if(City==0 || Land<0 || Center<0 || v.Settlements is not {} cities ||
           cities.Any(c=>c==null || c.AttachedTerritoryIndices==null) ||
           cities.Where(c=>c.SettlementGuid==City || c.TileIndex==Center ||
               c.MainTerritoryIndex==Land || c.AttachedTerritoryIndices.Contains(Land)).Take(2).ToArray()
               is not [{Status:"City",ActiveStatuses:not null} own] ||
           own.SettlementGuid!=City || own.TileIndex!=Center || own.MainTerritoryIndex!=Land ||
           FieldIdentity.Visible(v,Center) is not {} cell || cell.Column!=own.Column || cell.Row!=own.Row ||
           cell.TerritoryIndex!=Land ||
           v.Map.ExploredHexTiles.Any(h=>h==null) || v.Map.ExploredHexTiles.Count(h=>
               h.TileIndex==Center || h.Column==own.Column && h.Row==own.Row)!=1 ||
           v.Map.ExploredTerritories is not {} areas || areas.Any(a=>a==null) ||
           areas.Where(a=>a.TerritoryIndex==Land).Take(2).ToArray() is not [{Claimed:true,IsOwnedByCity:true} region] ||
           region.OwnerEmpireIndex!=v.Meta.EmpireIndex || region.SettlementGuid!=City ||
           region.SettlementStatus!="City" || region.SettlementCenterTileIndex!=Center)return null;
        return own;
    }
    private bool Running(SettlementCompleteState? city,int applied,int remaining)=>
        city?.ActiveStatuses is [{DefinitionName:Effect,State:"Running"} s] && s.TurnWhenApplied==applied &&
        s.InitialDuration==Duration && s.RemainingTurns==remaining && remaining>0;
    internal bool StillCurrent(EmpireCompleteHumanView v,int turn)=>Running(Own(v),turn,Duration);

    private static bool Selected(string json,ulong city)
    {
        if(json.Length is 0 or >512)return false;
        using var parsed=JsonDocument.Parse(json);
        var p=parsed.RootElement;
        return p.ValueKind==JsonValueKind.Object && p.EnumerateObject().Count()==2 &&
            p.TryGetProperty("cityId",out var id) && id.ValueKind==JsonValueKind.String &&
            id.GetString()==city.ToString(CultureInfo.InvariantCulture) &&
            p.TryGetProperty("op",out var op) && op.ValueKind==JsonValueKind.String && op.GetString()=="procession";
    }

    // Called inside the same strict seat, profile, game, load and UTC gates as ClosingPurchase.
    internal static ClosingProcession? Read(ToolCallAuditLine row,EmpireCompleteHumanView input,ToolProcessOutcome result)
    {
        if(row is not {ToolName:"city_admin",OrderRows:1,VerifiedActions:1,Observation:{} obs,Delivery:{Schema:1} d,
                PendingVerification:false,Succeeded:true,IsEndTurnGate:false} || !string.IsNullOrEmpty(row.ErrorCode) ||
           !Guid.TryParseExact(row.ReceiptId,"N",out var key) || key==Guid.Empty ||
           result is not {Succeeded:true,ReadAlert:null,UpdatedView:{} output,AuditedActions:[(var c,var r)]} ||
           !string.IsNullOrEmpty(result.ErrorCode) || c is not {ActionType:"settlement_procession",Parameters:{Count:1} p} ||
           c.ActionId!=row.ToolCallId || string.IsNullOrWhiteSpace(c.ActionId) ||
           r is not {Succeeded:true,IsTimeout:false,OrderType:"OrderSettlementStartProcession",OrderResponse:"Valid",
               PostOrderResponse:"Valid",PostOrderResponseValue:1,OutcomeKind:OrderOutcomeKind.Applied} ||
           r.ActionId!=c.ActionId || r.ActionType!=c.ActionType || r.EngineFailureFlags is {Count:>0} ||
           !string.IsNullOrEmpty(r.FailureCode) ||
           !ulong.TryParse(p.GetValueOrDefault("settlementGuid"),NumberStyles.None,CultureInfo.InvariantCulture,out var id) ||
           id==0 || p["settlementGuid"]!=id.ToString(CultureInfo.InvariantCulture) || !Selected(row.ArgumentsJson,id) ||
           input.Settlements.Where(x=>x?.SettlementGuid==id).Take(2).ToArray() is not [var town] ||
           town.ProcessionAction is not {ActionName:"Procession",IsAvailable:true,FailureFlags:"None",StatusDefinitionName:Effect,
               EffectIsPermanent:false,EffectDurationTurns:int length,RemainingCooldown:null or 0,MoneyCostExact:decimal price,
               InfluenceCostExact:0,PopulationCostExact:0} offer ||
           length is <2 or int.MaxValue || price<=0 || offer.MoneyCost!=(float)price ||
           Cash(input) is not decimal before || Cash(output) is not decimal after || after<0 || before-after!=price ||
           row.EmpireIndex!=input.Meta.EmpireIndex || row.Turn!=input.Meta.Turn || output.Meta.SandboxFrame<=input.Meta.SandboxFrame ||
           output.Meta.SeatObservationSequence is not long stamp || stamp<1 ||
           d!=ToolDeliveryProof.Capture(result.Feedback,row.EmpireIndex,row.Turn,input,output,row.ToolName,row.ArgumentsJson,action:row.ToolCallId) ||
           d.InputFrame!=input.Meta.SandboxFrame || d.ReturnedFrame!=output.Meta.SandboxFrame ||
           obs.Turn!=row.Turn || obs.EmpireIndex!=row.EmpireIndex || obs.GameId!=input.Meta.GameId ||
           obs.LoadId!=input.Meta.LoadId || obs.InputFrame!=d.InputFrame || obs.ReturnedFrame!=d.ReturnedFrame ||
           obs.ActionIds is not [var token] || token!=c.ActionId || obs.Input.ValueKind!=JsonValueKind.Object ||
           obs.Returned is not {ValueKind:JsonValueKind.Object} returned ||
           PlayerOrderObservation.Capture(row.EmpireIndex,row.Turn,input,result) is not {Returned:{} end} expected ||
           obs.Input.GetRawText()!=expected.Input.GetRawText() || returned.GetRawText()!=end.GetRawText())return null;
        var note=new ClosingProcession(id,town.TileIndex,town.MainTerritoryIndex,output.Meta.SandboxFrame,
            output.Meta.CapturedAtUtc,stamp,length,price,before,after);
        if(note.Own(input) is not {ActiveStatuses:{Count:0}} ||
           note.Own(output) is not {ProcessionAction:{ActionName:"Procession",StatusDefinitionName:Effect,
               EffectIsPermanent:false,IsAvailable:false,FailureFlags:"ActionNotReady",RemainingCooldown:>0} used} current ||
           used.RemainingCooldown!=used.CooldownDuration || used.EffectDurationTurns!=length ||
           used.MoneyCostExact!=price || used.MoneyCost!=(float)price || !note.Running(current,row.Turn,length))return null;

        var check=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(row.EmpireIndex,c,r,input,output);
        string head="SUCCESS: "+check.Feedback,body=result.Feedback.TrimEnd();
        if(check.Outcome!=OrderOutcomeKind.Applied || check.Feedback!=r.VerificationMessage ||
           !body.StartsWith(head,StringComparison.Ordinal) || d.BodyChars!=body.Length)return null;
        string tail=body[head.Length..];
        if(tail.Length==0?result.TurnAlert!=null:
           result.TurnAlert!=ReadAlertBoundary.From(tail) || !ToolDeliveryProof.NoticePart(tail,false))return null;
        return note;
    }

    internal string? Opening(EmpireCompleteHumanView current,int turn,int seat)
    {
        if(turn<=1 || current.Meta.Turn!=turn || current.Meta.EmpireIndex!=seat ||
           !Running(Own(current),turn-1,Duration-1))return null;
        return FormattableString.Invariant(
            $"[Prior procession T{turn-1} E{seat} F{At} O{Observation}] City {City} showed a running procession ({Duration}/{Duration}t). Quote {Quote:G29} Money. Treasury then {Before:G29} -> {After:G29}. T{turn} F{current.Meta.SandboxFrame} O{current.Meta.SeatObservationSequence}: T{turn-1} status still listed ({Duration-1}/{Duration}t). Do not resubmit.");
    }
}
