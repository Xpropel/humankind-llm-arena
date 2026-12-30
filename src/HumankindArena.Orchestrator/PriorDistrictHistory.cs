using System.Globalization;
using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public sealed partial class EmpireTurnToolSession
{
    internal PriorDistrictHistory DistrictHistory {get;}=new();
    private void ObserveDistrict(LlmCallAuditRecord call,ToolCallAuditLine row,EmpireCompleteHumanView? input,
        ToolProcessOutcome result,Dictionary<string,string> bodies)
    {
        bool eligible=!_replyOnly && !_ctx.AfterReady && !_ctx.InputClosed && !_ctx.LastRefreshFailed &&
            _interruption==null && _spentRounds==0 && call.EmpireIndex==_empireIndex && call.Turn==_turn;
        DistrictHistory.Record(call,row,eligible?input:null,result,bodies[row.ToolCallId],bodies.Count-1);
    }
}

// One ordinary session. This history never changes a call, receipt, command or rejection.
// The next ordinary opening can qualify one existing diagnostic, never mount an extra one.
internal sealed class PriorDistrictHistory
{
    private sealed record Site(string Scope,int Turn,ulong City,int Center,int Region,int Tile,
        ulong Construction,string Name);
    private sealed record Failed(Site Item,int Round,long Sequence,int Frame,long Observation,DateTimeOffset Issued,
        Guid Receipt,string Remainder,string Original,string Lead);
    private sealed record Completed(Failed Trigger,int Frame,long Observation,DateTimeOffset Issued,ulong District);
    private readonly Dictionary<string,Failed> failed=new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string,Completed> finished=new(StringComparer.OrdinalIgnoreCase);
    private static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
    private static string? Scope(EmpireCompleteHumanView? v,int seat,int turn)
    {
        if(v?.Meta is not {IsAlive:true,IsReady:false,WorldSeed:null,EmpireGuid:>0,WorldWidth:>0,WorldHeight:>0,
            SandboxFrame:>=0,SeatObservationSequence:>0} m || seat<0 || seat>=m.NumberOfMajorEmpires ||
            m.EmpireIndex!=seat || turn<1 || m.Turn!=turn || m.CapturedAtUtc==default ||
            m.CapturedAtUtc.Offset!=TimeSpan.Zero || string.IsNullOrWhiteSpace(m.GameId) ||
            string.IsNullOrWhiteSpace(m.LoadId) || v.UnavailableSections is not {Count:0} ||
            !ActionAvailabilityEvaluator.SupportsBridgeVersion(v,0,6,20) ||
            !PlayerViewBoundary.SupportsLiveOrders(m.BridgeVersion))return null;
        return MarchReading.Digest(FormattableString.Invariant(
            $"{MarchReading.ScopeOf(m)}|{seat}|{m.EmpireGuid}|{m.BridgeVersion}|{m.WorldWidth}|{m.WorldHeight}|{m.WorldWrap}|{m.NumberOfMajorEmpires}"));
    }

    private static SettlementCompleteState? City(EmpireCompleteHumanView v,ulong id,int tile)
    {
        if(id==0 || FieldIdentity.Visible(v,tile) is not {TerritoryIndex:>=0} h ||
            v.Map.ExploredHexTiles.Count(cell=>cell.TileIndex==tile || cell.Column==h.Column && cell.Row==h.Row)!=1 ||
            v.Map.ExploredTerritories.Where(x=>x.TerritoryIndex==h.TerritoryIndex).Take(2).ToArray() is not [var t] ||
            t.OwnerEmpireIndex!=v.Meta.EmpireIndex || t.SettlementGuid!=id ||
            v.Settlements.Where(x=>x.SettlementGuid==id).Take(2).ToArray() is not [{Status:"City"} c] ||
            c.TileIndex<0 || c.TileIndex==tile || c.TileIndex>=(long)v.Meta.WorldWidth*v.Meta.WorldHeight ||
            c.Column!=c.TileIndex%v.Meta.WorldWidth || c.Row!=c.TileIndex/v.Meta.WorldWidth ||
            v.Settlements.Count(x=>x.TileIndex==c.TileIndex)!=1 || c.ConstructionQueue is not {} q ||
            c.ObservedConstructionQueueLength!=q.Count || q.Count>0 && QueueIdentity.For(v,id)==null)return null;
        return c;
    }

    // Compare every other construction in order. The head may have changed since the failed attempt.
    private static string Remainder(SettlementCompleteState c,ulong id)=>MarchReading.Digest(string.Join(",",
        c.ConstructionQueue.Where(x=>x.ConstructionId!=id).OrderBy(x=>x.QueueIndex).Select(x=>
            FormattableString.Invariant($"{x.ConstructionId}/{x.TargetTileIndex}/{MarchReading.Digest(x.DefinitionName)}"))));

    private static bool Queued(EmpireCompleteHumanView v,SettlementCompleteState c,Site site,bool head)
    {
        var h=FieldIdentity.Visible(v,site.Tile);
        return c.TileIndex==site.Center && h!=null && h.TerritoryIndex==site.Region &&
            string.IsNullOrEmpty(h.DistrictName) && h.VisibleDistrictGuid==null &&
            !v.Settlements.SelectMany(x=>x.Districts).Any(x=>x.TileIndex==site.Tile) &&
            v.Settlements.SelectMany(x=>x.ConstructionQueue).Count(x=>x.ConstructionId==site.Construction ||
                x.TargetTileIndex==site.Tile)==1 &&
            c.ConstructionQueue.SingleOrDefault(x=>x.ConstructionId==site.Construction) is {Category:"ExtensionDistrict"} q &&
            q.DefinitionName==site.Name && q.TargetTileIndex==site.Tile && q.TargetColumn==h.Column &&
            q.TargetRow==h.Row && (head?q.QueueIndex==0:q.QueueIndex>0);
    }

    private static ulong Built(EmpireCompleteHumanView v,Site site)
    {
        if(City(v,site.City,site.Tile) is not {} c || c.TileIndex!=site.Center ||
            v.Settlements.SelectMany(x=>x.ConstructionQueue).Any(q=>q.ConstructionId==site.Construction ||
                q.TargetTileIndex==site.Tile) ||
            FieldIdentity.Visible(v,site.Tile) is not {VisibleDistrictGuid:ulong id} h || id==0 ||
            h.DistrictName!=site.Name || h.TerritoryIndex!=site.Region ||
            v.Map.ExploredHexTiles.Count(x=>x.VisibleDistrictGuid==id)!=1 ||
            v.Settlements.SelectMany(x=>x.Districts).Count(x=>x.DistrictGuid==id || x.TileIndex==site.Tile)!=1 ||
            c.Districts.SingleOrDefault(x=>x.TileIndex==site.Tile) is not {DistrictType:"Extension",ConstructibleType:"ExtensionDistrict",
                InactiveFlags:"None",ExtractResource:false} d ||
            d.DistrictGuid!=id || d.DefinitionName!=site.Name || d.Column!=h.Column || d.Row!=h.Row)return 0;
        return id;
    }

    private static decimal? Money(EmpireCompleteHumanView v)=>
        v.Economy is {FixedPointScale:1000,MoneyStockRaw:not null,MoneyStockExact:decimal amount} e &&
        BalanceReading.Consistent(e.MoneyStock,amount,e.MoneyStockRaw,e.FixedPointScale)?amount:null;

    internal void Record(LlmCallAuditRecord c,ToolCallAuditLine row,EmpireCompleteHumanView? input,
        ToolProcessOutcome outcome,string text,int slot)
    {
        try{
            if(row.ToolName!="city_buyout")return;
            // Supersede even identical error text. Only the latest failure in the catalog scope can participate.
            if(row.TargetKey.EndsWith(":catalog",StringComparison.OrdinalIgnoreCase)){
                failed.Remove(row.TargetKey);finished.Remove(row.TargetKey);
            }
            if(input==null || Scope(input,row.EmpireIndex,row.Turn) is not string scope ||
                c is not {Succeeded:true,ParseSucceeded:true,WireMatches:true,PhaseKind:"Interactive",
                    Attempts:1,HttpStatusCode:200,FinishReason:"tool_calls",RequestSha256:{Length:64},
                    SubPhase:1,SubPhaseIndex:1,Round:>0,CallSequence:>0,ReturnedToolDigests:{} hashes} ||
                row is not {OrderRows:1,PendingVerification:false,IsEndTurnGate:false,Observation:{} o,Delivery:{Schema:1} d} ||
                row.Turn!=c.Turn || row.EmpireIndex!=c.EmpireIndex || row.Round!=c.Round ||
                row.ProviderCallSequence!=c.CallSequence || c.TimestampUtc==default || c.TimestampUtc>=row.TimestampUtc ||
                c.TimestampUtc.Offset!=TimeSpan.Zero || row.TimestampUtc.Offset!=TimeSpan.Zero ||
                c.RequestSha256.Any(ch=>!char.IsAsciiHexDigitUpper(ch)) || c.ActiveTools?.Count(name=>name=="city_buyout")!=1 ||
                slot<0 || slot>=hashes.Length || string.IsNullOrWhiteSpace(row.ToolCallId) ||
                hashes[slot]!=MarchReading.Digest(MarchReading.Digest(row.ToolCallId)+MarchReading.Digest(row.ToolName)+
                    MarchReading.Digest(row.ArgumentsJson)) ||
                !Guid.TryParseExact(row.ReceiptId,"N",out var receipt) || receipt==Guid.Empty ||
                outcome.AuditedActions is not [(var cmd,var r)] || outcome.TargetKey!=row.TargetKey ||
                row.Succeeded!=outcome.Succeeded || row.ErrorCode!=outcome.ErrorCode ||
                cmd.ActionId!=row.ToolCallId || r.ActionId!=cmd.ActionId || r.ActionType!=cmd.ActionType ||
                !d.HasFullBody(text) || d.BodyChars!=text.TrimEnd().Length || outcome.Feedback!=text ||
                o.GameId!=input.Meta.GameId || o.LoadId!=input.Meta.LoadId || o.EmpireIndex!=row.EmpireIndex ||
                o.Turn!=row.Turn || o.ActionIds is not [var action] || action!=cmd.ActionId ||
                o.InputFrame!=d.InputFrame || d.InputFrame!=input.Meta.SandboxFrame ||
                d.InputObservation!=input.Meta.SeatObservationSequence || d.InputCapturedAtUtc!=input.Meta.CapturedAtUtc ||
                outcome.UpdatedView is not {} after || Scope(after,row.EmpireIndex,row.Turn)!=scope ||
                d.ReturnedFrame!=after.Meta.SandboxFrame || d.ReturnedObservation!=after.Meta.SeatObservationSequence ||
                d.ReturnedCapturedAtUtc!=after.Meta.CapturedAtUtc || after.Meta.CapturedAtUtc>row.TimestampUtc ||
                row.ArgumentsJson is not {Length:>0 and <=1024})return;
            using var doc=JsonDocument.Parse(row.ArgumentsJson);
            var p=cmd.Parameters;var a=doc.RootElement;
            string? key=p.GetValueOrDefault("settlementGuid");
            if(!ulong.TryParse(key,NumberStyles.None,Inv,out ulong city) || city==0 || key!=city.ToString(Inv) ||
                a.GetProperty("cityId").GetString()!=key || a.GetProperty("mode").GetString()!="money" ||
                p.Count!=4 || p.GetValueOrDefault("currency")!="Money")return;
            var catalog=key+":catalog";
            if(row.TargetKey==catalog){
                if(row.Succeeded || row.VerifiedActions!=0 || row.ErrorCode!="DuplicateQueuedHex" ||
                    !ReferenceEquals(input,after) || o.ReturnedFrame!=null ||
                    cmd.ActionType!="buyout_available_construction" || r is not {Succeeded:false,IsTimeout:false,
                    OrderType:"PreFlightValidation",OrderResponse:"DuplicateQueuedHex",PostOrderResponseValue:null,
                    ObservedBuyout:null} || !string.IsNullOrEmpty(r.PostOrderResponse) || OrderAudit.Kind(r)!=OrderAudit.Rejected ||
                    a.EnumerateObject().Count()!=6 || !a.GetProperty("available").GetBoolean() ||
                    p.GetValueOrDefault("constructibleName") is not {Length:>10 and <=72} item ||
                    !item.StartsWith("Extension_Base_",StringComparison.Ordinal) || a.GetProperty("item").GetString()!=item ||
                    !int.TryParse(p.GetValueOrDefault("tileIndex"),NumberStyles.None,Inv,out var tile) ||
                    City(input,city,tile) is not {} town || FieldIdentity.Visible(input,tile) is not {} h ||
                    h.Column!=a.GetProperty("x").GetInt32() || h.Row!=a.GetProperty("y").GetInt32() ||
                    town.ConstructionQueue.SingleOrDefault(entry=>entry.TargetTileIndex==tile) is not {ConstructionId:>0} q ||
                    r.Message!=outcome.Feedback || SimulationOrderToolHandler.ValidateAgainstLiveState(cmd,input)!=r.Message)return;
                var site=new Site(scope,c.Turn,city,town.TileIndex,h.TerritoryIndex,tile,q.ConstructionId,item);
                if(!Queued(input,town,site,false))return;
                string prefix=$"[DuplicateQueuedHex @ city_buyout({catalog})] ";
                string first=text.Split('\n')[0].Trim();
                string lead=prefix+FormattableString.Invariant(
                    $"ERROR [DuplicateQueuedHex] F{input.Meta.SandboxFrame} cityId={city} ({h.Column},{h.Row})");
                string original=prefix+(first.Length<=180?first:first[..177]+"...");
                if(!original.StartsWith(lead+" is occupied by queue [",StringComparison.Ordinal))return;
                failed[catalog]=new(site,c.Round,c.CallSequence,input.Meta.SandboxFrame,input.Meta.SeatObservationSequence!.Value,
                    row.TimestampUtc,receipt,Remainder(town,q.ConstructionId),MarchReading.Digest(original),lead);
                return;
            }
            if(row.TargetKey!=key+":queue" || !failed.Remove(catalog,out var prior))return;
            var x=prior.Item;
            if(x.Scope!=scope || x.Turn!=row.Turn || x.City!=city || prior.Receipt==receipt ||
                c.Round<=prior.Round || c.CallSequence<=prior.Sequence || c.TimestampUtc<=prior.Issued ||
                input.Meta.SandboxFrame<=prior.Frame || input.Meta.SeatObservationSequence<=prior.Observation ||
                input.Meta.CapturedAtUtc<=prior.Issued || after.Meta.SandboxFrame<=input.Meta.SandboxFrame ||
                after.Meta.SeatObservationSequence<=input.Meta.SeatObservationSequence ||
                after.Meta.CapturedAtUtc<=input.Meta.CapturedAtUtc || after.Meta.CapturedAtUtc<=c.TimestampUtc ||
                !row.Succeeded || row.VerifiedActions!=1 || !string.IsNullOrEmpty(row.ErrorCode) ||
                o.ReturnedFrame!=d.ReturnedFrame || a.EnumerateObject().Count()!=3 || a.GetProperty("index").GetInt32()!=0 ||
                cmd.ActionType!="buyout_construction" || p.GetValueOrDefault("constructionIndex")!="0" ||
                p.GetValueOrDefault("constructionId")!=x.Construction.ToString(Inv) ||
                r is not {Succeeded:true,IsTimeout:false,OrderType:"OrderBuyoutConstructionAt",OrderResponse:"Valid",
                    PostOrderResponse:"Valid",PostOrderResponseValue:1,OutcomeKind:OrderOutcomeKind.Applied,
                    ObservedBuyout:{MoneyPaidExact:decimal paid,Project:null,CompletionMoneyPaidExact:null,
                        CompletionPopulationInvestedExact:null} b} || paid<=0 || !string.IsNullOrEmpty(r.FailureCode) ||
                r.EngineFailureFlags is {Count:>0} || b.SettlementGuid!=city || b.TileIndex!=x.Tile ||
                b.DefinitionName!=x.Name || b.ConstructionId!=x.Construction ||
                Money(input) is not decimal before || Money(after) is not decimal end || before-end!=paid ||
                City(input,city,x.Tile) is not {} initial || !Queued(input,initial,x,true) ||
                Remainder(initial,x.Construction)!=prior.Remainder || City(after,city,x.Tile) is not {} final ||
                Remainder(final,x.Construction)!=prior.Remainder)return;
            ulong district=Built(after,x);
            if(district==0)return;
            var check=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(row.EmpireIndex,cmd,r,input,after);
            if(check.Outcome!=OrderOutcomeKind.Applied || r.VerificationMessage!=check.Feedback ||
                !text.StartsWith("SUCCESS: "+check.Feedback,StringComparison.Ordinal) ||
                text.Length>check.Feedback.Length+9 && text[check.Feedback.Length+9]!='\n')return;
            finished[catalog]=new(prior,after.Meta.SandboxFrame,after.Meta.SeatObservationSequence!.Value,row.TimestampUtc,district);
        }catch(Exception e) when(e is not (OutOfMemoryException or OperationCanceledException)){
            failed.Clear();finished.Clear();
        }
    }

    internal IReadOnlyList<string>? Opening(IReadOnlyList<string>? original,EmpireCompleteHumanView v,int seat,int turn)
    {
        if(original is not {Count:>0 and <=5} || finished.Count==0)return original;
        try{
            if(Scope(v,seat,turn) is not string scope)return original;
            string[]? copy=null;
            foreach(var info in finished.Values){
                var previous=info.Trigger;var x=previous.Item;
                if(x.Turn!=turn-1 || scope!=x.Scope || v.Meta.SandboxFrame<=info.Frame ||
                    v.Meta.SeatObservationSequence<=info.Observation || v.Meta.CapturedAtUtc<=info.Issued ||
                    Built(v,x)!=info.District)continue;
                int[] positions=Enumerable.Range(0,original.Count).Where(i=>MarchReading.Digest(original[i])==previous.Original).ToArray();
                if(positions.Length!=1)continue;
                string note=previous.Lead+FormattableString.Invariant(
                    $" ... No order sent. Later F{info.Frame}: same queued item completed. No retry needed.");
                if(note.Length>180 || note.Length>original[positions[0]].Length || original.Contains(note))continue;
                (copy??=original.ToArray())[positions[0]]=note;
            }
            return copy??original;
        }catch(Exception e) when(e is not (OutOfMemoryException or OperationCanceledException)){return original;}
    }
}
