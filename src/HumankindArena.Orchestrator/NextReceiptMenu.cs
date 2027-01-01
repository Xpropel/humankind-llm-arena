using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

// One session-local candidate, consumed before the next provider call. The existing
// paid-city cue keeps its own checks. Its eligible batches cannot contain attacks.
internal sealed partial class NextReceiptMenu
{
    private OtherCityFaithMenu? faith;
    private sealed record Stamp(string Scope,int Frame,long Observation,DateTimeOffset At);
    private sealed record Leg(Stamp End,string Call,string Trace,string Ticket,
        DateTimeOffset Issued,int Length,string Reply);
    private sealed record March(long Source,int Round,string SourceSha,string Second,Leg First,ulong Actor,
        int Route,string Pair);
    private sealed record Seen(Leg Second,ulong Battle);
    private March? march;
    private Seen? observed;
    private int count;
    private bool closed;
    private string? placed;

    private static string Digest(string text)=>MarchReading.Digest(text);
    private static string Trace(string id,string name,string args)=>Digest(Digest(id)+Digest(name)+Digest(args));
    private static string Pair(ulong actor,ulong target,int owner,string token)=>
        Digest(FormattableString.Invariant($"{actor}/{target}/{owner}/")+token);

    private static Stamp? Read(EmpireCompleteHumanView? view,int seat,int turn)
    {
        if(view?.Meta is not {IsAlive:true,IsReady:false,BridgeVersion:"0.6.20",WorldSeed:null,EmpireGuid:>0,
                WorldWidth:>0,WorldHeight:>0,SandboxFrame:>=0,SeatObservationSequence:>0} m ||
            seat<0 || seat>=m.NumberOfMajorEmpires || turn<1 || m.EmpireIndex!=seat || m.Turn!=turn ||
            m.CapturedAtUtc==default || m.CapturedAtUtc.Offset!=TimeSpan.Zero || string.IsNullOrWhiteSpace(m.GameId) ||
            string.IsNullOrWhiteSpace(m.LoadId) || view.UnavailableSections is not {Count:0})return null;
        string key=Digest(FormattableString.Invariant(
            $"{MarchReading.ScopeOf(m)}/{seat}/{turn}/{m.EmpireGuid}/{m.WorldWidth}/{m.WorldHeight}/{m.WorldWrap}/{m.NumberOfMajorEmpires}"));
        return new(key,m.SandboxFrame,m.SeatObservationSequence!.Value,m.CapturedAtUtc);
    }

    private static bool Id(JsonElement args,string key,out ulong id)
    {
        id=0;
        return args.TryGetProperty(key,out var v) && v.ValueKind==JsonValueKind.String &&
            ulong.TryParse(v.GetString(),NumberStyles.None,CultureInfo.InvariantCulture,out id) && id!=0 &&
            id.ToString(CultureInfo.InvariantCulture)==v.GetString();
    }

    private static bool EnRoute(EmpireCompleteHumanView v,ulong id,int destination)=>
        v.Military.ActiveBattles is {Count:0} &&
        FieldIdentity.Army(v,id) is {IsLocked:false,ViewerBattleSlot:null,OwnCondition:{HasGoToAction:true,
            IsLockedByBattle:false,OwnRosterVerified:true}} a &&
        a.GoToDestinationTileIndex==destination && a.TileIndex!=destination;

    private static BattleCompleteState? Current(EmpireCompleteHumanView v,March x)
    {
        int seat=v.Meta.EmpireIndex;
        if(v.Military.ActiveBattles is not [{BattleType:"Normal",BattleGuid:>0,IsFinished:false,
            BattleState:"Confirmation",CurrentRound:-1,IsAmbush:false,ViewerBattleSlot:0,NativeBattleIndex:null,
            AttackerConfirmationReady:false,DefenderMainArmyGuid:>0,DefenderEmpireIndex:>=0,OwnEngagementReceipt:string token,
            ViewerTurn:{ViewerRole:"Attacker",OwnGroupRole:"Attacker"}} b] ||
            !ManualBattleWindow.Published(v,b,seat,v.Meta.GameId,v.Meta.LoadId,v.Meta.Turn) ||
            b.AttackerEmpireIndex!=seat || b.ViewerTurn.EmpireIndex!=seat || b.DefenderEmpireIndex==seat ||
            b.DefenderEmpireIndex>=v.Meta.NumberOfMajorEmpires || b.AttackerMainArmyGuid!=x.Actor ||
            b.DefenderMainArmyGuid==x.Actor || Pair(x.Actor,b.DefenderMainArmyGuid,b.DefenderEmpireIndex,token)!=x.Pair ||
            FieldIdentity.Army(v,x.Actor) is not {IsLocked:true,ViewerBattleSlot:0,NativeBattleIndex:null,
                OwnCondition:{OwnRosterVerified:true,IsLockedByBattle:true}} ||
            v.Military.OwnArmies.Any(u=>u.ArmyGuid==b.DefenderMainArmyGuid) ||
            b.Reinforcements.Any(r=>r.ArmyGuid==x.Actor || r.ArmyGuid==b.DefenderMainArmyGuid))return null;
        return b;
    }

    internal void Observe(LlmCallAuditRecord call,ToolCallAuditLine tool,EmpireCompleteHumanView? input,
        ToolProcessOutcome result,string body,int slot)
    {
        if(closed)return;
        if(tool.ToolName is "diplomacy" or "city_queue")
        {
            ObserveSight(call,tool,input,result,body,slot);
            return;
        }
        if(tool.ToolName=="city_buyout")
        {
            (faith??=new()).Observe(call,tool,input,result,body,slot);
            return;
        }
        try
        {
            if(slot!=count++ || slot is <0 or >1 || input==null || slot==1 && march==null ||
                call is not {SubPhase:1,SubPhaseIndex:1,PhaseKind:"Interactive",Round:>0,CallSequence:>0,
                    Succeeded:true,WireMatches:true,ParseSucceeded:true,HttpStatusCode:200,Attempts:1,
                    BudgetCheck:{Enforced:true,PreflightViolation:null},FinishReason:"tool_calls",
                    RequestSha256:{Length:64},ReturnedToolDigests:[var h0,var h1]} ||
                call.RequestSha256.Any(c=>!char.IsAsciiHexDigitUpper(c)) || call.TimestampUtc==default ||
                call.TimestampUtc.Offset!=TimeSpan.Zero || tool.TimestampUtc.Offset!=TimeSpan.Zero ||
                call.CallSequence!=tool.ProviderCallSequence || call.Round!=tool.Round || call.EmpireIndex!=tool.EmpireIndex ||
                call.Turn!=tool.Turn || tool.ToolName!=(slot==0?"attack":"auto_explore") ||
                call.ActiveTools.Count(n=>n==tool.ToolName)!=1 ||
                tool is not {Succeeded:true,OrderRows:1,VerifiedActions:1,PendingVerification:false,IsEndTurnGate:false,
                    Delivery:{OrderText:null} d,Observation:{ActionIds:[var id]} o,ArgumentsJson:{Length:>0 and <=512}} ||
                !string.IsNullOrEmpty(tool.ErrorCode) || string.IsNullOrWhiteSpace(id) || id!=tool.ToolCallId ||
                !Guid.TryParseExact(tool.ReceiptId,"N",out var ticket) || ticket==Guid.Empty ||
                Trace(id,tool.ToolName,tool.ArgumentsJson)!=(slot==0?h0:h1) ||
                result is not {Succeeded:true,ReadAlert:null,AuditedActions:[(var cmd,var r)],UpdatedView:{} after} ||
                !string.IsNullOrEmpty(result.ErrorCode) || body!=result.Feedback || body.Length>8192 ||
                Read(input,call.EmpireIndex,call.Turn) is not {} a || Read(after,call.EmpireIndex,call.Turn) is not {} z ||
                z.Scope!=a.Scope || a.Frame>=z.Frame || a.Observation>=z.Observation || a.At>=z.At ||
                call.TimestampUtc>=a.At || z.At>tool.TimestampUtc || o.EmpireIndex!=call.EmpireIndex || o.Turn!=call.Turn ||
                o.GameId!=input.Meta.GameId || o.LoadId!=input.Meta.LoadId || o.InputFrame!=a.Frame || o.ReturnedFrame!=z.Frame ||
                d!=ToolDeliveryProof.Capture(body,call.EmpireIndex,call.Turn,input,after,tool.ToolName,tool.ArgumentsJson,action:id) ||
                d.BodyChars!=body.Length || cmd.ActionId!=id || cmd.ActionType!=r.ActionType || r.ActionId!=id ||
                r is not {Succeeded:true,IsTimeout:false,OrderResponse:"Valid",PostOrderResponse:"Valid",
                    PostOrderResponseValue:1,OutcomeKind:OrderOutcomeKind.Applied,VerificationMessage:{Length:>0} vm} ||
                r.EngineFailureFlags is {Count:>0} || !string.IsNullOrEmpty(r.FailureCode) ||
                cmd.ActionType!=(slot==0?"goto_and_create_battle":"toggle_auto_explore") ||
                !body.StartsWith("SUCCESS: "+vm,StringComparison.Ordinal) ||
                SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(call.EmpireIndex,cmd,r,input,after)
                    !=(OrderOutcomeKind.Applied,vm))return;
            using var json=JsonDocument.Parse(tool.ArgumentsJson);
            var args=json.RootElement;
            if(!Id(args,"armyId",out ulong army))return;
            var leg=new Leg(z,Digest(id),slot==0?h0:h1,Digest(ticket.ToString("N")),tool.TimestampUtc,d.BodyChars,d.BodySha256);
            var p=cmd.Parameters;
            if(slot==0)
            {
                if(r.OrderType!="OrderGoToAndCreateBattle" ||
                    r.SubmittedTargetKind!="Army" || r.SubmittedTargetTile is not int route || route<0 ||
                    !Guid.TryParseExact(r.EngagementReceipt,"N",out var token) || token==Guid.Empty ||
                    args.EnumerateObject().Count()!=5 || args.GetProperty("mode").GetString()!="move" ||
                    !Id(args,"targetId",out ulong target) || target==army ||
                    args.GetProperty("acceptHostileAtDestination").ValueKind!=JsonValueKind.True ||
                    args.GetProperty("maxTurns") is not {ValueKind:JsonValueKind.Number} horizon ||
                    !horizon.TryGetInt32(out int limit) || limit<=0 || limit.ToString(CultureInfo.InvariantCulture)!=horizon.GetRawText() ||
                    p is not {Count:4} || p["maxTurns"]!=horizon.GetRawText() || p["acceptHostileAtDestination"]!="true" ||
                    p["attackerArmyGuid"]!=args.GetProperty("armyId").GetString() || p["targetGuid"]!=args.GetProperty("targetId").GetString() ||
                    input.Military.ActiveBattles is not {Count:0} || !EnRoute(after,army,route) ||
                    FieldIdentity.Army(input,army) is not {IsLocked:false,ViewerBattleSlot:null,OwnCondition.OwnRosterVerified:true} ||
                    FieldIdentity.VisibleForeignArmy(input,route) is not {} foe || foe.ArmyGuid!=target ||
                    foe.OwnerEmpireIndex>=input.Meta.NumberOfMajorEmpires ||
                    body!="SUCCESS: "+vm || result.TurnAlert!=null ||
                    !vm.StartsWith($"Approach queued for army {army}. Combat has not been verified.\nOwn position F",StringComparison.Ordinal) ||
                    !vm.EndsWith("Route active. Check the next battle alert before issuing another attack.",StringComparison.Ordinal))return;
                march=new(call.CallSequence,call.Round,call.RequestSha256,h1,leg,army,route,Pair(army,target,foe.OwnerEmpireIndex,r.EngagementReceipt));
                return;
            }

            if(march is not {} first || first.Source!=call.CallSequence || first.Round!=call.Round || first.SourceSha!=call.RequestSha256 ||
                first.First.Trace!=h0 || first.Second!=h1 || first.First.End!=a || first.First.Issued>=z.At ||
                first.First.Ticket==leg.Ticket || first.First.Call==leg.Call || army==first.Actor ||
                !EnRoute(input,first.Actor,first.Route) || r.OrderType!="OrderToggleAutoExplore" ||
                !string.IsNullOrEmpty(r.EngagementReceipt) || args.EnumerateObject().Count()!=2 ||
                args.GetProperty("enabled").ValueKind!=JsonValueKind.True || p is not {Count:2} ||
                p["armyGuid"]!=args.GetProperty("armyId").GetString() || p["enabled"]!="true" ||
                FieldIdentity.Army(input,army) is not {IsLocked:false,ViewerBattleSlot:null,IsAutoExplore:false} ||
                FieldIdentity.Army(after,army) is not {IsLocked:false,ViewerBattleSlot:null,IsAutoExplore:true} ||
                Current(after,first) is not {} battle ||
                !vm.Contains("This confirms the setting only. Check movement separately.",StringComparison.Ordinal) ||
                !vm.Contains($"\n- **[NEW ACTIVE BATTLE ALERT]** `battleId=\"{battle.BattleGuid}\"`",StringComparison.Ordinal))return;
            string tail=body[("SUCCESS: ".Length+vm.Length)..];
            if(result.TurnAlert!=ReadAlertBoundary.From(tail) ||
                !tail.StartsWith("\n- **[LIVE SIMULTANEOUS-TURN ACTIVE BATTLE ALERT]**: ",StringComparison.Ordinal) ||
                !tail.Contains("\n  - Telemetry: ",StringComparison.Ordinal) ||
                tail.Contains("SUCCESS:",StringComparison.OrdinalIgnoreCase) || tail.Contains("ERROR",StringComparison.OrdinalIgnoreCase))return;
            observed=new(leg,battle.BattleGuid);
        }
        catch(Exception ex) when(ex is not (OperationCanceledException or OutOfMemoryException))
        {
            march=null;observed=null;
            Console.Error.WriteLine("[NextReceiptMenu] Could not bind both actions. Discarded the optional battle hint.");
        }
    }

    internal void Placed(List<LlmChatMessage> messages,string? menu)
    {
        if(!closed && sight!=null)BindSightTail(messages,menu);
        if(closed || observed is not {} y || placed!=null || messages.Count<3 ||
            menu is {Length:>2048} || messages[^1] is not {Role:"tool",HostClock:null,Content:string body} ||
            y.Second.Length>body.Length || Digest(body[..y.Second.Length])!=y.Second.Reply ||
            body[y.Second.Length..]!=(string.IsNullOrEmpty(menu)?"":"\n"+menu))return;
        placed=Digest(body);
    }

    // Only the two signed bodies are evidence. An appended menu or response clock
    // supplies no facts about the fight. Never retain order text or contact IDs.
    private bool Kept(List<LlmChatMessage> messages,March x,Seen y,int turn,int seat,int round)
    {
        if(placed==null || messages.Count<3 || messages[^3] is not {Role:"assistant",ToolCalls:[var one,var two]} ||
            one.Name!="attack" || two.Name!="auto_explore" || one.Id==two.Id)return false;
        bool Same(Leg leg,LlmToolCall call,LlmChatMessage row,bool last)=>
            row.Role=="tool" && row.Name==call.Name && row.ToolCallId==call.Id && row.Content is {} content &&
            Digest(call.Id)==leg.Call && Trace(call.Id,call.Name,call.ArgumentsJson)==leg.Trace &&
            messages.Count(r=>r.Role=="tool" && r.ToolCallId==call.Id)==1 &&
            (last?row.HostClock is {} tag && tag.At>=leg.Length+2 && tag.At<=content.Length &&
                tag.Line.StartsWith($"[T{turn} E{seat} turn response {round}/",StringComparison.Ordinal) &&
                content.AsSpan(tag.At).StartsWith(tag.Line,StringComparison.Ordinal) &&
                content.AsSpan(tag.At-2,2).SequenceEqual("\n\n") && Digest(content[..(tag.At-2)])==placed &&
                content.AsSpan(leg.Length).StartsWith("\n",StringComparison.Ordinal):content.Length==leg.Length) &&
            Digest(content[..leg.Length])==leg.Reply;
        return Same(x.First,one,messages[^2],false) && Same(y.Second,two,messages[^1],true);
    }

    internal DynamicToolPaletteSnapshot? Take(DynamicToolPaletteSnapshot menu,EmpireCompleteHumanView view,
        List<LlmChatMessage> messages,int seat,int turn,int round,EmpireCompleteHumanView? opening=null,int limit=0)
    {
        if(closed)return null;
        closed=true;
        if(faith!=null)return faith.Take(menu,view,messages,seat,turn,round);
        try
        {
            if(sight!=null)return SightMenu(menu,opening,view,messages,seat,turn,round,limit);
            if(count!=2 || march is not {} x || observed is not {} y || round-1!=x.Round ||
                Read(view,seat,turn)!=y.Second.End || Current(view,x)?.BattleGuid!=y.Battle ||
                !Kept(messages,x,y,turn,seat,round))return null;
            int i=menu.ActiveToolNames.IndexOf("battle_command");
            if(i<0 || menu.ActiveToolNames.LastIndexOf("battle_command")!=i ||
                menu.ExcludedToolsWithReason.ContainsKey("battle_command") || menu.OpenAiTools.Count!=menu.ActiveToolNames.Count ||
                menu.OpenAiTools[i] is not JsonObject entry || entry["function"] is not JsonObject f ||
                f["name"]?.ToString()!="battle_command" || f["parameters"]?["properties"] is not JsonObject props ||
                props["battleId"]?["enum"] is not JsonArray ids || ids.Count!=1 ||
                ids[0]?.GetValue<string>()!=y.Battle.ToString(CultureInfo.InvariantCulture) ||
                props["action"]?["enum"] is not JsonArray actions || actions.Count(s=>s?.GetValue<string>()=="confirm")!=1 ||
                f["description"] is not JsonValue label || !label.TryGetValue<string>(out var text) ||
                string.IsNullOrWhiteSpace(text) || text.Contains("observation attached to auto_explore",StringComparison.Ordinal))return null;
            string line=FormattableString.Invariant($" Own army {x.Actor} was on approach at F{x.First.End.Frame}. The F{y.Second.End.Frame} observation attached to auto_explore shows matching battle {y.Battle} in Confirmation. Outcome unknown.");
            if(line.Length>180)return null;
            var copy=entry.DeepClone();
            copy["function"]!["description"]=text+line;
            var marked=new DynamicToolPaletteSnapshot{ActiveToolNames=new(menu.ActiveToolNames),OpenAiTools=new(menu.OpenAiTools),
                ExcludedToolsWithReason=new(menu.ExcludedToolsWithReason,menu.ExcludedToolsWithReason.Comparer)};
            marked.OpenAiTools[i]=copy;
            return marked;
        }
        catch(Exception ex) when(ex is not (OperationCanceledException or OutOfMemoryException))
        {
            Console.Error.WriteLine("[NextReceiptMenu] Could not verify the menu and its history. Kept the original commands.");
            return null;
        }
    }
}
