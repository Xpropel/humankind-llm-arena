using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

// A single ordinary continuation may distinguish the opening count from later
// player readings. No map, contact, tool text or alert is retained by the cue.
internal sealed partial class NextReceiptMenu
{
    internal static bool Tracks(string name,NextReceiptMenu? pending)=>
        name is "attack" or "auto_explore" or "city_buyout" or "diplomacy" ||
        name=="city_queue" && pending?.sight!=null;

    private sealed record Sight(Stamp Clock,int Visible);
    private sealed record SightBatch(long Source,int Round,string Request,DecisionViewStamp Decision,
        string[] Traces,Sight After,List<Leg> Steps)
    {
        internal int LastVisible {get;set;}=After.Visible;
        internal string? Placed {get;set;}
    }
    private SightBatch? sight;

    private static Sight? CountSight(EmpireCompleteHumanView v,int seat,int turn)
    {
        if(Read(v,seat,turn) is not {} at || v.Map is not {HexTilesIncluded:true,ExploredHexTiles:{} tiles,
               ExploredTerritories:not null} map || map.TotalWorldTiles!=(long)v.Meta.WorldWidth*v.Meta.WorldHeight ||
           map.ExploredTileCount!=tiles.Count || map.VisibleTileCount<0 || map.VisibleTileCount>tiles.Count ||
           v.DiagnosticsWarnings?.Contains("Missing explored tile metadata. Map is incomplete.")!=false)return null;
        // Recount the same public channel as the opening. Detection can overlap it.
        int n=0,detected=0,width=v.Meta.WorldWidth;
        // Use a bit per cell on dense maps. Never size an allocation to an unbounded world.
        var bits=map.TotalWorldTiles<=64L*tiles.Count?new System.Collections.BitArray(map.TotalWorldTiles):null;
        var sparse=bits==null?new HashSet<int>(tiles.Count):null;
        foreach(var cell in tiles){
            if(cell==null || cell.TileIndex<0 || cell.TileIndex>=map.TotalWorldTiles ||
               cell.Column!=cell.TileIndex%width || cell.Row!=cell.TileIndex/width ||
               (bits==null?!sparse!.Add(cell.TileIndex):bits[cell.TileIndex]))return null;
            if(bits!=null)bits[cell.TileIndex]=true;
            if(cell.VisibilityState=="LiveVisible")n++;
            else if(cell.VisibilityState=="Detected")detected++;
            else if(cell.VisibilityState!="ExploredFogged")return null;
        }
        if(map.DetectedTileCount is int coverage && (coverage<detected || coverage>n+detected))return null;
        return n==map.VisibleTileCount?new(at,n):null;
    }

    private static bool SightContact(EmpireCompleteHumanView v,int peer,string state,out MajorDiplomaticRelationDto? row)
    {
        row=null;
        if(peer==v.Meta.EmpireIndex || v.Meta.KnownFameStandings?.Where(x=>x?.EmpireIndex==peer)
               .Take(2).ToArray() is not [{IsSelf:false,IsAlive:true}] ||
           v.Diplomacy?.MajorRelations?.Where(x=>x?.OtherEmpireIndex==peer).Take(2).ToArray() is not
               [{IsFullyKnown:true,OtherIsAlive:true,Conflict:{} conflict} contact] ||
           contact.DiplomaticState!=state || contact.IsAtWar!=(state=="War") ||
           conflict.RelationState!=state || conflict.EffectiveState!=state ||
           DiplomaticViewerRules.PartialContact(contact) || !DiplomaticViewerRules.ConflictVisible(v.Meta,contact))return false;
        row=contact;
        return true;
    }

    private static bool SightOrder(ToolCallAuditLine row,GameActionCommandDto cmd,GameActionResultDto ticket,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after,ToolProcessOutcome outcome,string text)
    {
        if(row.ToolName!="diplomacy" || cmd.ActionId!=row.ToolCallId || cmd.ActionType!="diplomatic_action" ||
           ticket.OrderType!="OrderDiplomaticAction" || cmd.Parameters is not {Count:2} p ||
           p.GetValueOrDefault("action") is not ("DeclareEndOfAlliance" or "DeclareFormalWar") ||
           !int.TryParse(p.GetValueOrDefault("otherEmpireIndex"),NumberStyles.None,CultureInfo.InvariantCulture,out int peer) ||
           row.TargetKey!=peer.ToString(CultureInfo.InvariantCulture) || p["otherEmpireIndex"]!=row.TargetKey ||
           !ToolDeliveryProof.MatchesOfferSelection(row.ArgumentsJson,p["action"],peer))return false;
        bool war=p["action"]=="DeclareFormalWar";
        if(!SightContact(before,peer,war?"Peace":"Alliance",out _) ||
           !SightContact(after,peer,war?"War":"Peace",out var now) || now==null || now.TurnWhenStateBegun!=row.Turn ||
           war && (now.WarStartingTurn!=row.Turn || now.WarInitiatorEmpireIndex!=row.EmpireIndex) ||
           SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(row.EmpireIndex,cmd,ticket,before,after)
               !=(OrderOutcomeKind.Applied,ticket.VerificationMessage))return false;
        string main="SUCCESS: "+ticket.VerificationMessage;
        if(row.StateDiffSummary!=main || !text.StartsWith(main,StringComparison.Ordinal))return false;
        string tail=text[main.Length..];
        return tail.Length==0?outcome.TurnAlert==null:
            outcome.TurnAlert==ReadAlertBoundary.From(tail) && ToolDeliveryProof.NoticePart(tail,false);
    }

    // A trailing city order can advance the decision frame. It supplies no
    // evidence of the diplomatic result and is never described in this hint.
    private static bool QueueStep(ToolCallAuditLine row,GameActionCommandDto cmd,GameActionResultDto ticket)
    {
        if(row.ToolName!="city_queue" || cmd.ActionId!=row.ToolCallId+"_0" ||
           cmd.ActionType is not ("reorder_construction" or "enqueue_construction") ||
           ticket.OrderType!=EditableQueueToolHandler.NativeQueueOrder(cmd.ActionType) ||
           !TurnToolCatalog.TryParseArguments(row.ToolName,row.ArgumentsJson,out var args) ||
           !ulong.TryParse(args.GetValueOrDefault("cityId"),NumberStyles.None,CultureInfo.InvariantCulture,out ulong id) ||
           id==0 || row.TargetKey!=id.ToString(CultureInfo.InvariantCulture) ||
           cmd.Parameters.GetValueOrDefault("settlementGuid")!=row.TargetKey)return false;
        var op=args.GetValueOrDefault("op");
        return cmd.ActionType=="reorder_construction"?op=="move":op is "add" or "top";
    }

    private void ObserveSight(LlmCallAuditRecord call,ToolCallAuditLine row,EmpireCompleteHumanView? input,
        ToolProcessOutcome result,string body,int slot)
    {
        var prior=sight;
        sight=null;
        try{
            if(slot<0 || (prior==null ? slot!=0 : slot!=prior.Steps.Count) || input==null ||
               call is not {SubPhase:1,SubPhaseIndex:1,PhaseKind:"Interactive",Round:>0,CallSequence:>0,
                   Succeeded:true,WireMatches:true,ParseSucceeded:true,HttpStatusCode:200,Attempts:1,StreamRequested:false,
                   BudgetCheck:{Enforced:true,PreflightViolation:null,PostflightViolation:null},FinishReason:"tool_calls",
                   RequestSha256:{Length:64} request,ReturnedToolDigests:{Length:>0 and <=64} traces,DecisionView:{Schema:1} point} ||
               call.CommandCount!=traces.Length || slot>=traces.Length || call.CallIndexWithinTurn!=call.Round ||
               !request.All(char.IsAsciiHexDigitUpper) || call.OutputCapExceeded==true ||
               call.TimestampUtc.Offset!=TimeSpan.Zero || point.Turn!=call.Turn || point.Seat!=call.EmpireIndex ||
               point.SeatObservation<=0 || point.Frame<0 || point.CapturedAtUtc==default ||
               point.CapturedAtUtc.Offset!=TimeSpan.Zero || point.CapturedAtUtc>=call.TimestampUtc ||
               call.CallSequence!=row.ProviderCallSequence || call.Round!=row.Round || call.EmpireIndex!=row.EmpireIndex ||
               call.Turn!=row.Turn || call.ActiveTools.Count(n=>n==row.ToolName)!=1 ||
               prior!=null && (prior.Source!=call.CallSequence || prior.Request!=request || prior.Round!=row.Round ||
                   prior.Decision!=point || !traces.SequenceEqual(prior.Traces,StringComparer.Ordinal)) ||
               row is not {Succeeded:true,OrderRows:1,VerifiedActions:1,PendingVerification:false,IsEndTurnGate:false,
                   DegradedSoftGatePass:false,Delivery:{OrderText:null} proof,Observation:{ActionIds:[var id],Returned:{} last} obs} ||
               !string.IsNullOrEmpty(row.ErrorCode) || string.IsNullOrWhiteSpace(row.ToolCallId) ||
               !Guid.TryParseExact(row.ReceiptId,"N",out var receipt) || receipt==Guid.Empty ||
               traces[slot]!=Trace(row.ToolCallId,row.ToolName,row.ArgumentsJson) ||
               result is not {Succeeded:true,ReadAlert:null,AuditedActions:[(var cmd,var ticket)],UpdatedView:{} after} ||
               !string.IsNullOrEmpty(result.ErrorCode) || result.TargetKey!=row.TargetKey ||
               cmd.ActionId!=id || ticket.ActionId!=id || ticket.ActionType!=cmd.ActionType ||
               ticket is not {Succeeded:true,IsTimeout:false,OrderResponse:"Valid",PostOrderResponse:"Valid",
                   PostOrderResponseValue:1,OutcomeKind:OrderOutcomeKind.Applied,VerificationMessage:{Length:>0}} ||
               ticket.EngineFailureFlags is {Count:>0} || !string.IsNullOrEmpty(ticket.FailureCode) ||
               slot==0 && cmd.Parameters.GetValueOrDefault("action") is not ("DeclareEndOfAlliance" or "DeclareFormalWar") ||
               body!=result.Feedback || !proof.HasFullBody(body) ||
               proof!=ToolDeliveryProof.Capture(body,row.EmpireIndex,row.Turn,input,after,row.ToolName,row.ArgumentsJson,action:row.ToolCallId) ||
               PlayerOrderObservation.Capture(row.EmpireIndex,row.Turn,input,result) is not {Returned:{} actual} expected ||
               obs.GameId!=expected.GameId || obs.LoadId!=expected.LoadId || obs.EmpireIndex!=row.EmpireIndex || obs.Turn!=row.Turn ||
               obs.InputFrame!=expected.InputFrame || obs.ReturnedFrame!=expected.ReturnedFrame ||
               obs.Input.GetRawText()!=expected.Input.GetRawText() || last.GetRawText()!=actual.GetRawText() ||
               Read(input,row.EmpireIndex,row.Turn) is not {} first || Read(after,row.EmpireIndex,row.Turn) is not {} end ||
               first.Scope!=end.Scope || first.Frame>=end.Frame || first.Observation>=end.Observation || first.At>=end.At ||
               point.Frame>first.Frame || point.SeatObservation>=first.Observation || call.TimestampUtc>=first.At ||
               row.TimestampUtc.Offset!=TimeSpan.Zero || row.TimestampUtc<end.At)return;
            var step=new Leg(end,Digest(row.ToolCallId),traces[slot],Digest(receipt.ToString("N")),
                row.TimestampUtc,proof.BodyChars,proof.BodySha256);
            if(prior==null){
                if(!SightOrder(row,cmd,ticket,input,after,result,body[..proof.BodyChars]) ||
                   CountSight(input,row.EmpireIndex,row.Turn) is not {} old ||
                   CountSight(after,row.EmpireIndex,row.Turn) is not {} current || old.Visible==current.Visible)return;
                sight=new(call.CallSequence,row.Round,request,point,traces.ToArray(),current,[step]);
            }else if(prior.Steps[^1].End==first && prior.Steps[^1].Issued<end.At &&
                prior.LastVisible==input.Map?.VisibleTileCount && CountSight(after,row.EmpireIndex,row.Turn) is {} saved &&
                prior.Steps.All(x=>x.Call!=step.Call && x.Ticket!=step.Ticket) && QueueStep(row,cmd,ticket)){
                prior.LastVisible=saved.Visible;
                prior.Steps.Add(step);
                sight=prior;
            }
        }catch(Exception ex) when(ex is not (OperationCanceledException or OutOfMemoryException)){
            Console.Error.WriteLine("[Map] Could not verify the optional visibility comparison.");
        }
    }

    private void BindSightTail(List<LlmChatMessage> messages,string? mount)
    {
        var batch=sight;
        sight=null;
        if(batch==null || batch.Placed!=null || batch.Traces.Length!=batch.Steps.Count ||
           messages.Count<batch.Steps.Count+3 || messages[^1] is not {Role:"tool",HostClock:null,Content:string text})return;
        var last=batch.Steps[^1];
        string extra=string.IsNullOrEmpty(mount)?"":"\n"+mount;
        if(text.Length<last.Length || text.TrimEnd()!=text[..last.Length]+extra.TrimEnd() ||
           Digest(text[..last.Length])!=last.Reply)return;
        batch.Placed=Digest(text.TrimEnd());
        sight=batch;
    }

    private static bool ShownOpening(string text,EmpireCompleteHumanView start,int count)
    {
        const string title="### Spatial Orientation Index (Map ";
        int i=text.IndexOf(title,StringComparison.Ordinal);
        if(i<0 || i!=text.LastIndexOf(title,StringComparison.Ordinal))return false;
        int end=text.IndexOf('\n',i);
        if(end<0)return false;
        string line=text[i..end].TrimEnd('\r');
        return line.StartsWith(title+$"`{start.Meta.WorldWidth}x{start.Meta.WorldHeight}`,",StringComparison.Ordinal) &&
            line.Contains($" | Explored `{start.Map.ExploredTileCount}/{start.Map.TotalWorldTiles}` ",StringComparison.Ordinal) &&
            line.Contains($", LiveVisible `{count}`",StringComparison.Ordinal) &&
            line.IndexOf("LiveVisible",StringComparison.Ordinal)==line.LastIndexOf("LiveVisible",StringComparison.Ordinal);
    }

    private static bool KeptSight(SightBatch batch,List<LlmChatMessage> messages,int turn,int seat,int round,int limit)
    {
        int n=batch.Steps.Count,at=messages.Count-n;
        if(batch.Placed==null || at<3 || messages[at-1] is not {Role:"assistant",ToolCalls:{} calls} || calls.Count!=n)return false;
        for(int i=0;i<n;i++){
            var part=batch.Steps[i];var call=calls[i];var row=messages[at+i];
            if(call.Name!=(i==0?"diplomacy":"city_queue") || Digest(call.Id)!=part.Call ||
               Trace(call.Id,call.Name,call.ArgumentsJson)!=part.Trace || row.Role!="tool" || row.Name!=call.Name ||
               row.ToolCallId!=call.Id || messages.Count(x=>x.Role=="tool" && x.ToolCallId==call.Id)!=1 ||
               row.Content is not string text || text.Length<part.Length || Digest(text[..part.Length])!=part.Reply)return false;
            if(i<n-1){
                if(row.HostClock!=null || text.TrimEnd().Length!=part.Length)return false;
                continue;
            }
            string header=$"[T{turn} E{seat} turn response {round}/{limit}] {limit-round+1} response(s) left including this one.";
            if(row.HostClock is not {} clock || clock.Line!=header || clock.At<part.Length+2 || clock.At>text.Length ||
               !text.AsSpan(clock.At).StartsWith(header,StringComparison.Ordinal) ||
               !text.AsSpan(clock.At-2,2).SequenceEqual("\n\n") || Digest(text[..(clock.At-2)])!=batch.Placed)return false;
        }
        return true;
    }

    private DynamicToolPaletteSnapshot? SightMenu(DynamicToolPaletteSnapshot menu,EmpireCompleteHumanView? opening,
        EmpireCompleteHumanView view,List<LlmChatMessage> messages,int seat,int turn,int round,int limit)
    {
        if(sight is not {} batch || batch.Round!=round-1 || round>=limit || opening==null ||
           !KeptSight(batch,messages,turn,seat,round,limit) ||
           messages[1] is not {Role:"user",Content:string text} ||
           CountSight(opening,seat,turn) is not {} start || CountSight(view,seat,turn) is not {} now ||
           start.Clock.Scope!=batch.After.Clock.Scope || now.Clock!=batch.Steps[^1].End ||
           start.Clock.Frame>batch.Decision.Frame ||
           (start.Clock.Observation==batch.Decision.SeatObservation?
               start.Clock.Frame!=batch.Decision.Frame || start.Clock.At!=batch.Decision.CapturedAtUtc:
               start.Clock.Observation>batch.Decision.SeatObservation || start.Clock.At>=batch.Decision.CapturedAtUtc) ||
           !ShownOpening(text,opening,start.Visible) || start.Visible==batch.After.Visible ||
           start.Visible==now.Visible || now.Visible!=batch.LastVisible)return null;
        const string tool="map_atlas";
        int index=menu.ActiveToolNames.IndexOf(tool);
        if(index<0 || index!=menu.ActiveToolNames.LastIndexOf(tool) || menu.OpenAiTools.Count!=menu.ActiveToolNames.Count ||
           menu.ExcludedToolsWithReason.ContainsKey(tool) ||
           !ReferenceEquals(menu.OpenAiTools[index],TurnToolCatalog.AllSpecs[tool].OpenAiDefinition) ||
           JsonSerializer.SerializeToNode(menu.OpenAiTools[index]) is not JsonObject copy ||
           copy["function"] is not JsonObject fn || fn["name"]?.ToString()!=tool ||
           fn["description"]?.GetValue<string>() is not {Length:>0} description)return null;
        string update=FormattableString.Invariant($" Your LiveVisible tile count was {start.Visible} at turn start and {batch.After.Visible} after diplomacy (F{batch.After.Clock.Frame}).");
        if(now.Clock!=batch.After.Clock)update+=now.Visible==batch.After.Visible?
            FormattableString.Invariant($" Same count at decision F{now.Clock.Frame}."):
            FormattableString.Invariant($" Decision F{now.Clock.Frame} showed {now.Visible}.");
        update+=" Cause unknown.";
        if(update.Length>180)return null;
        fn["description"]=description+update;
        var marked=new DynamicToolPaletteSnapshot{ActiveToolNames=new(menu.ActiveToolNames),OpenAiTools=new(menu.OpenAiTools),
            ExcludedToolsWithReason=new(menu.ExcludedToolsWithReason,menu.ExcludedToolsWithReason.Comparer)};
        marked.OpenAiTools[index]=copy;
        return marked;
    }
}
