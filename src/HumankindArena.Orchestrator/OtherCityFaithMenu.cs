using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Llm;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public sealed partial class EmpireTurnToolSession
{
    private bool CanShowFaith(bool wake,int phase,int round,int limit,PromptContextBudgetConfig? budget,LlmEndpointProfile profile) =>
        !_replyOnly && !wake && phase==1 && _spentRounds==0 && _interruption==null && _closing==null &&
        !_ctx.AfterReady && round<limit && budget?.EqualBudgetResearchMode==true && profile.IsXsRelay();

    // Unchanged checks for the existing higher-priority menus and the optional city cue.
    // Reserve and full payload must both pass before changing even the local palette.
    internal static void FitSeatMenu(string system,PromptContextBudgetConfig budget,LlmEndpointProfile profile,
        SessionBudgetResolution limits,List<LlmChatMessage> messages,DynamicToolPaletteSnapshot marked,
        ref DynamicToolPaletteSnapshot palette,ref int chars,ref int tokens)
    {
        var cost=MeasureSystemAndToolOverhead(system,marked.OpenAiTools);
        if(cost.EstimatedSystemAndToolTokens<=budget.SystemAndToolSchemaReserveTokens &&
           RequestBudgetCheck.Measure(limits,budget.ContextWindowTokens,profile,
               OpenAiStreamingClient.BuildChatCompletionsPayloadJson(profile,messages,false,marked.OpenAiTools,"auto",true))
               is {Enforced:true,PreflightViolation:null})
        {
            palette=marked;
            chars=cost.ToolSchemaChars;
            tokens=cost.EstimatedSystemAndToolTokens;
        }
    }
}

// Local to one batch. Retain only digests and historical numbers, never the
// views, names, prompts or receipts. A concurrent reading is not an order effect.
internal sealed partial class OtherCityFaithMenu
{
    private sealed record Prior(string Scope,int Round,int Slot,string Batch,string Reply,int Frame,long Observation,
        DateTimeOffset Issued,ulong City,int Center,int Region,int Count,decimal Field,decimal Total,string Roster,BuyerStamp? BuyerObservation=null);
    private Prior? one;
    private bool ambiguous;

    private static string? Scope(EmpireCompleteHumanView? v,int seat,int turn)
    {
        if(v?.Meta is not {IsAlive:true,IsReady:false,BridgeVersion:"0.6.20",WorldSeed:null,EmpireGuid:>0,
            WorldWidth:>0,WorldHeight:>0,SandboxFrame:>=0,SeatObservationSequence:>0} m ||
            m.EmpireIndex!=seat || seat<0 || seat>=m.NumberOfMajorEmpires || m.Turn!=turn || turn<1 ||
            m.CapturedAtUtc==default || m.CapturedAtUtc.Offset!=TimeSpan.Zero ||
            string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
            v.UnavailableSections is not {Count:0} || v.Map?.HexTilesIncluded!=true || v.Economy?.FixedPointScale!=1000 ||
            v.Settlements is not {Count:>=2 and <=64} towns || towns.Any(t=>t==null || t.SettlementGuid==0) ||
            towns.Select(t=>t.SettlementGuid).Distinct().Count()!=towns.Count)return null;
        return MarchReading.Digest(FormattableString.Invariant(
            $"{MarchReading.ScopeOf(m)}/{seat}/{turn}/{m.EmpireGuid}/{m.WorldWidth}/{m.WorldHeight}/{m.WorldWrap}/{m.NumberOfMajorEmpires}"));
    }
    private static string Stamp(string id,string name,string args)=>
        MarchReading.Digest(MarchReading.Digest(id)+MarchReading.Digest(name)+MarchReading.Digest(args));

    // CurrentFaithChange and CurrentFaithAgreement have already checked rows,
    // tiles, unique ownership, exact values and the Single mirrors.
    private static string Roster(SettlementCompleteState c)=>MarchReading.Digest(string.Join("|",
        c.Districts.OrderBy(d=>d.TileIndex).Select(d=>FormattableString.Invariant(
            $"{d.DistrictGuid}/{d.TileIndex}/{d.Yields.Faith:R}/{d.DefinitionName.Length}:{d.DefinitionName}"))));

    private static bool Selection(string json,string buyer)
    {
        if(json.Length is 0 or >512)return false;
        using var doc=JsonDocument.Parse(json);
        var args=doc.RootElement;
        return args.ValueKind==JsonValueKind.Object && args.EnumerateObject().Count()==3 &&
            args.TryGetProperty("cityId",out var city) && city.ValueKind is (JsonValueKind.String or JsonValueKind.Number) &&
            city.ToString()==buyer && args.TryGetProperty("mode",out var mode) && mode.ValueEquals("money") &&
            args.TryGetProperty("index",out var index) && index.ValueKind==JsonValueKind.Number && index.GetRawText()=="0";
    }

    internal void Observe(LlmCallAuditRecord a,ToolCallAuditLine t,EmpireCompleteHumanView? input,
        ToolProcessOutcome result,string body,int slot)
    {
        if(ambiguous)return;
        try
        {
            if(input==null || Scope(input,t.EmpireIndex,t.Turn) is not string scope ||
               a is not {Round:>0,SubPhase:1,SubPhaseIndex:1,PhaseKind:"Interactive",CallSequence:>0,
                   Succeeded:true,WireMatches:true,ParseSucceeded:true,HttpStatusCode:200,Attempts:1,
                   BudgetCheck:{Enforced:true,PreflightViolation:null},FinishReason:"tool_calls",
                   RequestSha256:{Length:64},ReturnedToolDigests:{Length:>1 and <=64} hashes} ||
               a.EmpireIndex!=t.EmpireIndex || a.Turn!=t.Turn || a.Round!=t.Round || a.CallSequence!=t.ProviderCallSequence ||
               a.TimestampUtc==default || a.TimestampUtc>=input.Meta.CapturedAtUtc || a.TimestampUtc.Offset!=TimeSpan.Zero ||
               a.ActiveTools.Count(n=>n=="city_buyout")!=1 || a.RequestSha256.Any(c=>!char.IsAsciiHexDigitUpper(c)) ||
               slot<0 || slot>=hashes.Length || slot==hashes.Length-1 && (slot!=1 || one is {BuyerObservation:null}) ||
               t is not {ToolName:"city_buyout",OrderRows:1,VerifiedActions:1,Succeeded:true,PendingVerification:false,
                   IsEndTurnGate:false,Delivery:{OrderText:null} d,Observation:{} obs} || !string.IsNullOrEmpty(t.ErrorCode) ||
               !Guid.TryParseExact(t.ReceiptId,"N",out var receipt) || receipt==Guid.Empty ||
               t.TimestampUtc.Offset!=TimeSpan.Zero || string.IsNullOrWhiteSpace(t.ToolCallId) ||
               hashes[slot]!=Stamp(t.ToolCallId,t.ToolName,t.ArgumentsJson) ||
               result is not {Succeeded:true,ReadAlert:null,AuditedActions:[(var cmd,var r)],UpdatedView:{} after} ||
               !string.IsNullOrEmpty(result.ErrorCode) || result.TargetKey!=t.TargetKey || Scope(after,t.EmpireIndex,t.Turn)!=scope ||
               after.Meta.CapturedAtUtc>t.TimestampUtc || d!=ToolDeliveryProof.Capture(body,t.EmpireIndex,t.Turn,input,after,
                   t.ToolName,t.ArgumentsJson,action:t.ToolCallId) || d.BodyChars!=body.Length || body!=result.Feedback ||
               obs.ActionIds is not [var id] || id!=t.ToolCallId || obs.EmpireIndex!=t.EmpireIndex || obs.Turn!=t.Turn ||
               obs.GameId!=input.Meta.GameId || obs.LoadId!=input.Meta.LoadId ||
               obs.InputFrame!=input.Meta.SandboxFrame || obs.ReturnedFrame!=after.Meta.SandboxFrame ||
               cmd.ActionId!=id || cmd.ActionType!="buyout_construction" ||
               r is not {Succeeded:true,IsTimeout:false,OrderType:"OrderBuyoutConstructionAt",OrderResponse:"Valid",
                   PostOrderResponse:"Valid",PostOrderResponseValue:1,OutcomeKind:OrderOutcomeKind.Applied,
                   VerificationMessage:{Length:>0} vm,ObservedBuyout:{SettlementGuid:>0,ConstructionId:>0,
                   Completed:true,HasBeenBoughtOut:true,FailureFlags:"None",OrderCurrencyType:"Money",MoneyPaidExact:>0,
                   Project:null,TileIndex:>=0,DefinitionName:string def} purchase} ||
               r.ActionType!=cmd.ActionType || r.ActionId!=id || purchase.ActionId!=id || purchase.OrderType!=r.OrderType ||
               purchase.ViewerEmpireIndex!=t.EmpireIndex || purchase.Turn!=t.Turn || purchase.GameId!=obs.GameId ||
               purchase.LoadId!=obs.LoadId || !def.StartsWith("Extension_Base_",StringComparison.Ordinal) ||
               !BuyoutPaymentGuard.Bound(cmd,purchase) || r.EngineFailureFlags is {Count:>0} || !string.IsNullOrEmpty(r.FailureCode) ||
               body.Contains("Faith/t field=",StringComparison.Ordinal) || !body.StartsWith("SUCCESS: "+vm,StringComparison.Ordinal))
                return;
            string tail=body[("SUCCESS: ".Length+vm.Length)..];
            if(tail.Length==0?result.TurnAlert!=null:
                result.TurnAlert!=ReadAlertBoundary.From(tail) || !ToolDeliveryProof.NoticePart(tail,false))return;
            string buyer=purchase.SettlementGuid.ToString(CultureInfo.InvariantCulture);
            if(cmd.Parameters is not {Count:4} p || p.GetValueOrDefault("constructionIndex")!="0" ||
               p.GetValueOrDefault("settlementGuid")!=buyer || t.TargetKey!=buyer+":queue" ||
               p.GetValueOrDefault("constructionId")!=purchase.ConstructionId.ToString(CultureInfo.InvariantCulture) ||
               !Selection(t.ArgumentsJson,buyer) ||
               !input.Settlements.Any(c=>c.SettlementGuid==purchase.SettlementGuid && c.Status=="City") ||
               !after.Settlements.Any(c=>c.SettlementGuid==purchase.SettlementGuid && c.Status=="City"))return;
            if(slot==hashes.Length-1)
            {
                if(one?.BuyerObservation!=null){one=null;ambiguous=true;return;}
                if(!body.Contains("Faith",StringComparison.OrdinalIgnoreCase))
                    one??=Buyer(a,t,input,after,cmd,r,scope);
                return;
            }
            foreach(var town in after.Settlements)
            {
                ulong city=town.SettlementGuid;
                if(city==purchase.SettlementGuid || town.Status!="City" ||
                   town.LiveMeasures?.ExactYields?.Faith is not decimal field ||
                   town.LiveMeasures?.SumOfFaithInSettlementExact is not decimal total || field==total ||
                   EnginePanelInspector.CurrentFaithChange(input,after,city)==null)continue;
                var old=input.Settlements.Single(c=>c.SettlementGuid==city);
                if(old.LiveMeasures?.ExactYields?.Faith!=field || old.LiveMeasures?.SumOfFaithInSettlementExact!=field ||
                   EnginePanelInspector.ListedDistrictFaith(old)!=field || EnginePanelInspector.ListedDistrictFaith(town)!=total)continue;
                var prior=old.Districts.ToDictionary(x=>x.TileIndex,x=>x.Yields.Faith);
                if(town.Districts.Count(x=>x.Yields.Faith!=prior[x.TileIndex])!=1)continue;
                if(one!=null){one=null;ambiguous=true;return;}
                one=new(scope,a.Round,slot,MarchReading.Digest(string.Concat(hashes)),d.BodySha256,
                    after.Meta.SandboxFrame,after.Meta.SeatObservationSequence!.Value,t.TimestampUtc,city,
                    town.TileIndex,town.MainTerritoryIndex,town.Districts.Count,field,total,Roster(town));
            }
        }
        catch(Exception ex) when(ex is not OutOfMemoryException){one=null;ambiguous=true;}
    }

    internal DynamicToolPaletteSnapshot? Take(DynamicToolPaletteSnapshot menu,EmpireCompleteHumanView current,
        List<LlmChatMessage> messages,int seat,int turn,int round)
    {
        var x=one;one=null;ambiguous=true;
        try
        {
            if(x is {BuyerObservation:{} buyer})
                return BuyerLine(x,buyer,current,messages,seat,turn,round) is {} line?Describe(menu,line):null;
            if(x==null || round-1!=x.Round || Scope(current,seat,turn)!=x.Scope ||
               current.Meta.SandboxFrame<=x.Frame || !(current.Meta.SeatObservationSequence>x.Observation) ||
               current.Meta.CapturedAtUtc<=x.Issued ||
               current.Settlements.Where(c=>c.SettlementGuid==x.City).Take(2).ToArray() is not [var own] ||
               own.TileIndex!=x.Center || own.MainTerritoryIndex!=x.Region || own.Districts.Count!=x.Count ||
               !EnginePanelInspector.CurrentFaithAgreement(current,own,x.Total) || Roster(own)!=x.Roster)return null;
            int start=messages.Count;
            while(start>0 && messages[start-1].Role=="tool")start--;
            if(start==0 || messages[start-1] is not {Role:"assistant",ToolCalls:{} calls} ||
               start+calls.Count!=messages.Count || x.Slot>=calls.Count-1 ||
               calls.Any(c=>c.Name is not ("research_queue" or "city_queue" or "city_buyout") || string.IsNullOrWhiteSpace(c.Id)) ||
               calls.Select(c=>c.Id).Distinct(StringComparer.Ordinal).Count()!=calls.Count ||
               calls.Where((c,pos)=>messages[start+pos].ToolCallId!=c.Id || messages[start+pos].Name!=c.Name).Any() ||
               MarchReading.Digest(string.Concat(calls.Select(c=>Stamp(c.Id,c.Name,c.ArgumentsJson))))!=x.Batch ||
               messages.Count(row=>row.Role=="tool" && row.ToolCallId==calls[x.Slot].Id)!=1 ||
               messages[start+x.Slot].Content is not string body || MarchReading.Digest(body)!=x.Reply)return null;
            var m=current.Meta;
            string note=FormattableString.Invariant($" Own faith/t, city {x.City} T{turn} F{x.Frame} O{x.Observation} | FaithNetFromDistricts={x.Field:G29}, {x.Count} district rows sum={x.Total:G29}, city total={x.Total:G29}. T{turn} F{m.SandboxFrame} O{m.SeatObservationSequence} | all {x.Total:G29}. Cause unknown. See cities {x.City}:overview.");
            return Describe(menu,note);
        }
        catch(Exception ex) when(ex is not (OperationCanceledException or OutOfMemoryException))
        {
            System.Diagnostics.Trace.TraceWarning("Skipped the optional city faith comparison because its menu could not be prepared ({0}).",ex.GetType().Name);
            return null;
        }
    }

    private static DynamicToolPaletteSnapshot? Describe(DynamicToolPaletteSnapshot menu,string note)
    {
        int i=menu.ActiveToolNames.IndexOf("view_panel");
        if(i<0 || i!=menu.ActiveToolNames.LastIndexOf("view_panel") || menu.ExcludedToolsWithReason.ContainsKey("view_panel") ||
           menu.OpenAiTools.Count!=menu.ActiveToolNames.Count || menu.OpenAiTools[i] is not JsonObject entry ||
           entry["function"] is not JsonObject f || f["name"]?.ToString()!="view_panel" ||
           f["parameters"]?["properties"] is not JsonObject props || props["tab"]?["enum"] is not JsonArray tabs ||
           tabs.Count(t=>t?.ToString()=="cities")!=1 || props["targetId"] is not JsonObject selector ||
           selector["type"]?.ToString()!="string" || selector.ContainsKey("enum") ||
           f["description"] is not JsonValue label || !label.TryGetValue<string>(out var text) ||
           string.IsNullOrWhiteSpace(text) || text.Contains("Own faith/t, city ",StringComparison.Ordinal))return null;
        if(note.Length>180)return null;
        var copy=entry.DeepClone();
        copy["function"]!["description"]=text+note;
        var marked=new DynamicToolPaletteSnapshot{ActiveToolNames=new(menu.ActiveToolNames),OpenAiTools=new(menu.OpenAiTools),
            ExcludedToolsWithReason=new(menu.ExcludedToolsWithReason,menu.ExcludedToolsWithReason.Comparer)};
        marked.OpenAiTools[i]=copy;
        return marked;
    }
}
