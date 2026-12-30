using System.Globalization;
using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

internal sealed partial class InterruptedTool
{
    // After finalization and before Completed(). Preserve the command, the bridge
    // ticket and its verification message. Only the bound player reply may grow.
    internal ToolProcessOutcome WithMoneyRequests(LlmToolCall call,long sequence,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after,ToolProcessOutcome output)
    {
        if(!ReferenceEquals(ctx.InFlight,this) || kind!="Interactive" || phase!=1 || sequence<=0 ||
           line.ProviderCallSequence!=sequence || line.Round<=0 || line.Round!=ctx.CurrentRoundIndex ||
           line.Turn!=ctx.Turn || line.EmpireIndex!=ctx.EmpireIndex || ctx.InputClosed || ctx.AfterReady ||
           ctx.NeedsFreshViewBeforeNextMutation || ctx.LastRefreshFailed || line.ToolName!="grievance" ||
           call.Name!=line.ToolName || call.Id!=line.ToolCallId || string.IsNullOrWhiteSpace(call.Id) ||
           call.ArgumentsJson!=line.ArgumentsJson || !output.Succeeded || !string.IsNullOrEmpty(output.ErrorCode) ||
           output.ReadAlert!=null || output.TurnAlert!=null || !ReferenceEquals(after,output.UpdatedView) ||
           seen.Count!=1 || output.AuditedActions is not [{Cmd:{} cmd,Res:{} result}] ||
           !ReferenceEquals(seen[0].Cmd,cmd) || !ReferenceEquals(seen[0].Res,result) ||
           cmd.ActionId!=call.Id || result.ActionId!=call.Id || cmd.ActionType!="grievance_action_batch" ||
           result.ActionType!=cmd.ActionType || result.OrderType!="OrderExecuteGrievanceActionBatch" ||
           !result.Succeeded || SimulationOrderToolHandler.IsTimeoutResult(result) ||
           OrderAudit.Kind(result)!=OrderAudit.Applied || result.PostOrderResponseValue!=1 ||
           result.OrderResponse!="Valid" || result.PostOrderResponse!="Valid" ||
           !string.IsNullOrEmpty(result.FailureCode) || result.EngineFailureFlags is {Count:>0} ||
           !string.IsNullOrEmpty(result.ValidationStatus) || result.ValidationFrame.HasValue ||
           result.ValidationReadings is {Count:>0} || !string.IsNullOrEmpty(result.PathResultStatus) ||
           !string.IsNullOrEmpty(result.EngagementReceipt) || result.ObservedBuyout!=null || result.ObservedLicenseChange!=null ||
           output.Feedback!="SUCCESS: "+result.VerificationMessage)return output;
        var detail=MoneyRequestDetail.Read(ctx.EmpireIndex,ctx.Turn,call.ArgumentsJson,
            cmd.Parameters,result.VerificationMessage,before,after);
        return detail==null?output:output with{Feedback=output.Feedback+"\n"+detail};
    }
}

internal static class MoneyRequestDetail
{
    const string Attack="UnprovokedAttack";

    static bool SameOrder(string arguments,GrievanceBatch batch)
    {
        if(string.IsNullOrEmpty(arguments))return false;
        using var doc=JsonDocument.Parse(arguments);
        var args=doc.RootElement;
        return args.ValueKind==JsonValueKind.Object && args.EnumerateObject().Count()==3 &&
            args.TryGetProperty("action",out var op) && op.ValueKind==JsonValueKind.String && op.ValueEquals("demand_all") &&
            args.TryGetProperty("empireId",out var peer) && peer.ValueKind==JsonValueKind.Number &&
            peer.GetRawText()==batch.Other.ToString(CultureInfo.InvariantCulture) &&
            args.TryGetProperty("grievanceIds",out var ids) && ids.ValueKind==JsonValueKind.String &&
            ids.ValueEquals(batch.Indices);
    }

    static bool Visible(EmpireCompleteHumanView v,int seat,int turn,int peer,bool added,
        out decimal balance,out MajorDiplomaticRelationDto? relation)
    {
        balance=0;relation=null;
        if(v?.Meta is not {} m || m.EmpireIndex!=seat || m.Turn!=turn || !m.IsAlive || m.IsReady!=false ||
           m.WorldSeed.HasValue || m.BridgeVersion!="0.6.20" || m.NumberOfMajorEmpires<=Math.Max(seat,peer) ||
           m.KnownFameStandings?.Where(x=>x?.EmpireIndex==peer).Take(2).ToArray() is not [{IsAlive:true}] ||
           v.UnavailableSections?.Count!=0 || v.Diplomacy is not {} d || d.GrievanceViewerEmpireIndex!=seat ||
           d.Grievances==null || d.Grievances.Any(x=>x==null) || d.Demands==null || d.Demands.Any(x=>x==null) ||
           d.MajorRelations?.Where(x=>x?.OtherEmpireIndex==peer).Take(2).ToArray() is not [var other] ||
           !DiplomaticViewerRules.CanReadGrievancePartner(v,peer) || !DiplomaticViewerRules.CanReadDemand(m,seat,seat,peer) ||
           DiplomaticViewerRules.PartialContact(other) || other.OtherIsAlive!=true || other.IsFullyKnown!=true ||
           other.IsAtWar!=false || other.DiplomaticState!="Peace" ||
           other.TurnWhenStateBegun is not int since || since<0 || since>turn ||
           other.MyWarSupport is not (>=0 and <=100) || other.TheirWarSupportKnown!=true ||
           other.TheirWarSupport is not (>=0 and <=100) || other.GrievanceOpportunities==null ||
           other.GrievanceOpportunities.Any(x=>x==null) || added && other.GrievanceOpportunities.Count!=0 ||
           other.Conflict is not {} conflict || conflict.ViewerEmpireIndex!=seat || conflict.PartnerEmpireIndex!=peer ||
           conflict.HasStalled!=false || conflict.MustAnswerEnforcedDemand!=false || conflict.DemandSourcesRead!=true ||
           conflict.CrisisStatus!=(added?"OnGoing":"DemandRefused") ||
           v.Economy is not {FixedPointScale:1000,MoneyStockRaw:>=0 and <int.MaxValue,MoneyStockExact:{} amount} e ||
           !BalanceReading.Consistent(e.MoneyStock,amount,e.MoneyStockRaw,e.FixedPointScale))return false;
        balance=amount;relation=other;return true;
    }

    static bool Card(GrievanceDto g,int seat,int peer,int turn)=>
        g.Index>=0 && g.AggrievedEmpireIndex==seat && g.OffenderEmpireIndex==peer &&
        g.GrievanceType==Attack && g.TargetGainType=="Money" && g.TargetGainParamName=="" &&
        g.TargetTerritoryIndex==-1 && g.TargetEntityGuid==null && g.Status=="Active" &&
        g.Renounced==false && g.OverridedByDemand==false && g.IsCurrentlyValid==true &&
        g.TurnCreated>=0 && g.TurnCreated<=turn && g.MaxDuration is >0 && turn-g.TurnCreated<g.MaxDuration.Value &&
        g.MoneyValueExact is decimal amount && amount is >0 and <=int.MaxValue && decimal.Truncate(amount)==amount &&
        g.MoneyValue is float shown && (double)shown==(double)amount;

    static bool Term(DemandDto d,GrievanceDto g,int turn)=>
        d.Index>=0 && d.Status=="Valid" && d.GrievanceCount==1 && d.IncomingReference==null &&
        d.ConversionGain==null && d.ConversionGainExact==null && d.WarScoreCost==null && d.WarScoreCostExact==null &&
        DiplomaticViewerRules.RelatedTerm(g,d,turn);

    // A rejected supplement cannot erase the committed order. Retain only an
    // aggregate diagnostic count. Never log arguments, a player view or exception text.
    static long malformedReads;
    internal static long MalformedReads => System.Threading.Interlocked.Read(ref malformedReads);
    internal static string? Read(int seat,int turn,string arguments,Dictionary<string,string> p,string receipt,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after)
    {
        try { return ReadBound(seat,turn,arguments,p,receipt,before,after); }
        catch(Exception e) when(e is JsonException or InvalidOperationException or ArgumentException or
            OverflowException or NullReferenceException or IndexOutOfRangeException or KeyNotFoundException)
        {
            System.Threading.Interlocked.Increment(ref malformedReads);
            return null;
        }
    }

    private static string? ReadBound(int seat,int turn,string arguments,Dictionary<string,string> p,string receipt,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after)
    {
        if(!PlayerViewBoundary.SameFrameScope(before,after) || before.Meta is not {} a || after.Meta is not {} b ||
           seat is <0 or >3 || turn<=0 || a.EmpireGuid==0 || a.EmpireGuid!=b.EmpireGuid ||
           string.IsNullOrWhiteSpace(a.GameId) || string.IsNullOrWhiteSpace(a.LoadId) ||
           a.WorldWidth<=0 || a.WorldHeight<=0 || a.NumberOfMajorEmpires!=b.NumberOfMajorEmpires ||
           a.SandboxFrame<0 || b.SandboxFrame<=a.SandboxFrame || a.SeatObservationSequence is not >0 ||
           !(b.SeatObservationSequence>a.SeatObservationSequence) || a.CapturedAtUtc==default ||
           b.CapturedAtUtc<=a.CapturedAtUtc || a.CapturedAtUtc.Offset!=TimeSpan.Zero || b.CapturedAtUtc.Offset!=TimeSpan.Zero ||
           p==null || p.Count!=4 || !p.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(
               new[]{"action","otherEmpireIndex","grievanceIndices","review"}) ||
           p["action"]!=GrievanceBatch.Demand ||
           !int.TryParse(p["otherEmpireIndex"],NumberStyles.None,CultureInfo.InvariantCulture,out int peer) ||
           peer is <0 or >3 || peer==seat || p["otherEmpireIndex"]!=peer.ToString(CultureInfo.InvariantCulture) ||
           !Visible(before,seat,turn,peer,false,out decimal funds,out var old) || old==null ||
           !Visible(after,seat,turn,peer,true,out decimal now,out var current) || current==null ||
           funds!=now || old.MyWarSupport!=current.MyWarSupport || old.TheirWarSupport!=current.TheirWarSupport ||
           old.TurnWhenStateBegun is not int stateStart || stateStart!=current.TurnWhenStateBegun || GrievanceBatch.Checked(before,p) is not {} batch ||
           batch.Action!=GrievanceBatch.Demand || batch.Other!=peer || !SameOrder(arguments,batch))return null;
        var input=before.Diplomacy;var output=after.Diplomacy;
        int n=batch.Rows.Count,total=input.Grievances.Count;
        var options=old.GrievanceOpportunities;
        if(n<2 || total>8 || total<=n || output.Grievances.Count!=total ||
           input.Demands.Count!=total-n || output.Demands.Count!=total || options.Count!=2*n ||
           !options.Where(x=>x.Action==GrievanceBatch.Renounce).Select(x=>x.GrievanceIndex)
               .SequenceEqual(batch.Rows.Select(x=>x.Index)))return null;
        var seen=new HashSet<int>();var slots=new HashSet<int>();
        var fresh=new Dictionary<int,DemandDto>();
        foreach(var g in input.Grievances){
            if(!seen.Add(g.Index) || !Card(g,seat,peer,turn) ||
               output.Grievances.Where(x=>x.Index==g.Index).Take(2).ToArray() is not [var h] ||
               !Card(h,seat,peer,turn) || h.TurnCreated!=g.TurnCreated || h.MaxDuration!=g.MaxDuration ||
               h.RemainingTurns!=g.RemainingTurns || h.ObsoleteGainExact!=g.ObsoleteGainExact ||
               h.OriginalOffenderEmpireIndex!=g.OriginalOffenderEmpireIndex ||
               h.OriginalVictimEmpireIndex!=g.OriginalVictimEmpireIndex || h.TileIndex!=g.TileIndex ||
               h.Column!=g.Column || h.Row!=g.Row || h.MoneyValueExact!=g.MoneyValueExact ||
               !slots.Add(h.LinkedDemandIndex) ||
               output.Demands.Where(item=>item.Index==h.LinkedDemandIndex).Take(2).ToArray() is not [var d] ||
               !Term(d,h,turn))return null;
            if(g.LinkedDemandIndex==-1){
                if(!batch.Rows.Any(x=>x.Index==g.Index) || d.TurnCreated!=turn || input.Demands.Any(x=>x.Index==d.Index) ||
                   options.Where(x=>x.GrievanceIndex==g.Index).Any(x=>x.Category!="Aggression" || x.GrievanceType!=Attack ||
                     x.TurnObserved!=g.TurnCreated || x.MaxDuration!=g.MaxDuration || x.NumberOfUsableGrievances!=n ||
                     !x.IsAvailable || x.FailureFlags!="None" || x.BatchAvailable!=true))return null;
                fresh.Add(g.Index,d);
            }else if(g.LinkedDemandIndex!=h.LinkedDemandIndex || d.TurnCreated>=turn ||
                d.TurnCreated<stateStart ||
                input.Demands.Where(x=>x.Index==d.Index).Take(2).ToArray() is not [var first] ||
                !Term(first,g,turn) || first.TurnCreated!=d.TurnCreated)return null;
        }
        if(fresh.Count!=n || batch.Rows.Any(g=>!fresh.ContainsKey(g.Index)))return null;
        var lines=new List<string>();var requests=new List<string>();
        foreach(var g in batch.Rows){
            var d=fresh[g.Index];
            lines.Add(FormattableString.Invariant($"Grievance#{g.Index} → Demand#{d.Index} created, validity=Valid."));
            requests.Add(FormattableString.Invariant($"Demand#{d.Index}={d.MoneyValueExact:G29}"));
        }
        if(receipt!=$"E{peer} CreateDemand confirmed for grievance IDs [{batch.Indices}]. "+string.Join(" ",lines))return null;
        return FormattableString.Invariant($"Your embassy asks E{peer} to pay Money (new {string.Join(", ",requests)}). ")+
            FormattableString.Invariant($"Your treasury read {funds:G29} at F{a.SandboxFrame} and F{b.SandboxFrame}. Acceptance and payment are unconfirmed.");
    }
}
