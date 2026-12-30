using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public sealed partial class EmpireTurnToolSession
{
    private readonly BattlePreviewIssues.ReadGroup _previewReads=new();
    private DynamicToolPaletteSnapshot? PreviewHistoryMenu(DynamicToolPaletteSnapshot menu,
        EmpireCompleteHumanView view,List<LlmChatMessage> messages,int round,int limit,int phase) =>
        _replyOnly || phase!=1 || _spentRounds!=0 || _interruption!=null || _closing!=null || _ctx.AfterReady
            ? null : _recorder.PreviewIssues.NextMenu(menu,view,messages,_empireIndex,_turn,round,limit,_previewReads);
}

internal sealed partial class BattlePreviewIssues
{
    // Only a typed, committed NotAdjacent + unavailable approach can supply a cue.
    // Keep digests in the existing turn-local pair table. Never retain bodies or contacts.
    internal sealed record MenuReceipt(string Id,string Call,string Identity,string Contact,int Slot,int Horizon,int Frame,
        long Observation,DateTimeOffset Captured,DateTimeOffset Issued,ReadAlertBoundary Body,int? AlsoAt=null);

    private static bool Id(JsonElement arg,out ulong value)
    {
        value=0;
        return arg.ValueKind==JsonValueKind.String &&
            ulong.TryParse(arg.GetString(),NumberStyles.None,CultureInfo.InvariantCulture,out value) &&
            value>0 && value.ToString(CultureInfo.InvariantCulture)==arg.GetString();
    }

    private static string ContactKey(ulong target,int owner,int tile,int column,int row)=>
        MarchReading.Digest(FormattableString.Invariant($"{target}/{owner}/{tile}/{column}/{row}"));

    // This does not infer any path or blocker from sight. Check both the issuing
    // view and the current menu view, without carrying forward an enemy ID.
    private static string? VisiblePair(EmpireCompleteHumanView v,string raw,out ulong army,out int horizon,out string contact)
    {
        army=0;horizon=0;contact="";
        if(v.Meta.BridgeVersion!="0.6.20" || v.Meta.IsReady==true || v.Military?.ActiveBattles is not {Count:0} ||
            !TurnToolCatalog.TryParseArguments("battle_preview",raw,out var args) || args.Count!=3)return null;
        using var json=JsonDocument.Parse(raw);
        var root=json.RootElement;
        if(!root.TryGetProperty("armyId",out var a) || !Id(a,out army) ||
            !root.TryGetProperty("targetArmyId",out var t) || !Id(t,out var target) || army==target ||
            !root.TryGetProperty("maxTurns",out var n) || n.ValueKind!=JsonValueKind.Number ||
            !n.TryGetInt32(out horizon) || horizon<=0 || n.GetRawText()!=horizon.ToString(CultureInfo.InvariantCulture) ||
            FieldIdentity.Army(v,army) is not {} own || PreviewReadAdvice.OwnReadKey(v,army,own.TileIndex)==null ||
            FormationRoster.Select(v,false,army) is not {} roster ||
            v.Military.VisibleForeignArmies.Where(x=>x.ArmyGuid==target).Take(2).ToArray() is not [var foe] ||
            foe.IsInvisible==true || foe.TileIndex==own.TileIndex || !RouteDisclosure.CurrentCell(v,foe.TileIndex) ||
            FieldIdentity.VisibleForeignArmy(v,foe.TileIndex)!=foe ||
            FieldIdentity.Visible(v,foe.TileIndex) is not {} h || h.Column!=foe.Column || h.Row!=foe.Row ||
            v.Military.OwnArmies.Any(x=>x.ArmyGuid==target || x.TileIndex==foe.TileIndex ||
                x!=own && x.Units?.Any(u=>u?.UnitGuid is ulong id && roster.Units.Contains(id))!=false) ||
            v.Military.VisibleForeignArmies.Count(x=>x.TileIndex==foe.TileIndex)!=1 ||
            v.Map.ExploredHexTiles.Count(x=>x.VisibilityState=="LiveVisible" && x.VisibleArmyGuid==target)!=1)
            return null;
        contact=ContactKey(target,foe.OwnerEmpireIndex,foe.TileIndex,foe.Column,foe.Row);
        return MarchReading.Digest(FormattableString.Invariant($"{army}/{target}/{foe.OwnerEmpireIndex}/")+
            string.Join(",",roster.Units.Select(unit=>unit.ToString(CultureInfo.InvariantCulture))));
    }

    private static MenuReceipt? ForMenu(Mark x,ToolCallAuditLine t,EmpireCompleteHumanView v,
        ToolProcessOutcome result,string text,int slot)
    {
        if(slot<=0 || x.Resolved || x.City || x.Body is not {} body || result.ReadAlert!=null || result.TurnAlert!=null ||
            result.Feedback!=text || ReadAlertBoundary.From(text)!=body ||
            VisiblePair(v,t.ArgumentsJson,out ulong army,out int horizon,out string contact) is not string key ||
            contact!=x.Contact ||
            FieldIdentity.Army(v,army)?.TileIndex!=x.Origin)return null;
        return new(MarchReading.Digest(t.ToolCallId),x.Call,key,contact,slot,horizon,x.Frame,x.Observation,x.Time,t.TimestampUtc,body);
    }

    private static JsonObject? Properties(DynamicToolPaletteSnapshot menu,string name,out int index)
    {
        index=menu.ActiveToolNames.IndexOf(name);
        if(index<0 || index!=menu.ActiveToolNames.LastIndexOf(name) || menu.ExcludedToolsWithReason.ContainsKey(name) ||
            menu.OpenAiTools[index] is not JsonObject item || item["function"] is not JsonObject fn ||
            fn["name"]?.ToString()!=name || fn["parameters"] is not JsonObject parameters)return null;
        return parameters["properties"] as JsonObject;
    }

    // Never edit a tool result, clock, previous request or shared schema. Only
    // the immediate interactive menu can be decorated, subject to both budget checks.
    internal DynamicToolPaletteSnapshot? NextMenu(DynamicToolPaletteSnapshot menu,EmpireCompleteHumanView v,
        List<LlmChatMessage> messages,int seat,int turn,int round,int limit,ReadGroup? group=null)
    {
        if(round<=1 || round>=limit || messages.Count<2 ||
            messages[^1] is not {Role:"tool",Name:"battle_preview" or "view_panel",HostClock:{} clock,HostLimit:null,Content:string last} ||
            messages[^1].Name=="view_panel" && group?.Complete!=true ||
            Run(v,seat,turn) is not string run || menu.ActiveToolNames.Count!=menu.OpenAiTools.Count)return null;
        string header=$"[T{turn} E{seat} turn response {round}/{limit}] {limit-round+1} response(s) left including this one.";
        if(clock.Line!=header || clock.At<3 || clock.At!=last.Length-header.Length ||
            !last.EndsWith("\n\n"+header,StringComparison.Ordinal))return null;
        int first=messages.Count;
        while(first>0 && messages[first-1].Role=="tool")first--;
        if(first==0 || messages[first-1] is not {Role:"assistant",ToolCalls:{Count:>0} calls} ||
            first+calls.Count!=messages.Count || calls.Any(c=>c==null || string.IsNullOrWhiteSpace(c.Id)) ||
            calls.Select(c=>c.Id).Distinct(StringComparer.Ordinal).Count()!=calls.Count)return null;
        bool mixed=messages[^1].Name=="view_panel";
        long sequence;
        MenuReceipt?[] pending;
        lock(seats)
        {
            if(!seats.TryGetValue(seat,out var state) || state.Run!=run || state.Turn!=turn || state.Partial)return null;
            sequence=state.Sequence;
            pending=state.Pairs.Values.Where(p=>!p.City && p.Round==round-1 && p.Sequence==state.Sequence)
                .Select(p=>p.Receipt).ToArray();
        }
        if(pending.Length is <1 or >2 || pending.Any(p=>p==null))return null;

        if(mixed && (pending is not [MenuReceipt preview] || group==null ||
            !group.Bound(run,turn,round,sequence,preview,calls,messages,first,clock.At-2)))return null;

        var notes=new List<string>();
        var requested=new List<string>();
        var actors=new HashSet<ulong>();
        var m=v.Meta;
        for(int i=0;i<calls.Count;i++)
        {
            var call=calls[i];var row=messages[first+i];
            if(row.ToolCallId!=call.Id || row.Name!=call.Name ||
                !EmpireTurnToolSession.ParallelSafeReadOnlyTools.Contains(call.Name))return null;
            if(call.Name!="battle_preview")continue;
            if(row.Content is not string body || messages.Count(r=>r.Role=="tool" && r.ToolCallId==call.Id)!=1 ||
                VisiblePair(v,call.ArgumentsJson,out ulong actor,out int horizon,out string contact) is not string identity ||
                mixed && group?.Origin!=FieldIdentity.Army(v,actor)?.TileIndex || !actors.Add(actor))return null;
            string key=CallKey(call.Id,call.ArgumentsJson,"battle_preview:"+actor.ToString(CultureInfo.InvariantCulture));
            if(pending.Where(p=>p?.Call==key).ToArray() is not [MenuReceipt x] ||
                x.Slot!=i+1 || x.Contact!=contact || x.Identity!=identity || x.Horizon!=horizon || x.Frame!=m.SandboxFrame ||
                x.Observation!=m.SeatObservationSequence || x.Captured!=m.CapturedAtUtc ||
                ReadAlertBoundary.From(i==calls.Count-1?body[..(clock.At-2)]:body)!=x.Body)return null;
            string tag=x.AlsoAt is int earlier
                ? FormattableString.Invariant($" (same IDs also unconfirmed in R{earlier} with a different requested horizon)") : "";
            notes.Add(actor.ToString(CultureInfo.InvariantCulture)+tag);
            if(x.AlsoAt==null && (i==calls.Count-1?body.AsSpan(0,clock.At-2):body.AsSpan())
                .EndsWith(PreviewRequestLine(actor,horizon),StringComparison.Ordinal))
                requested.Add(FormattableString.Invariant($"{actor}={horizon}"));
        }
        if(notes.Count!=pending.Length ||
            Properties(menu,"view_panel",out _) is not {} panels || panels["tab"] is not JsonObject tab ||
            tab["enum"] is not JsonArray tabs || tabs.Count(t=>t?.ToString()=="military")!=1 ||
            panels["targetId"] is not JsonObject target || target["type"]?.ToString()!="string" || target.ContainsKey("enum") ||
            Properties(menu,"battle_preview",out int index) is not {} props || props["maxTurns"] is not JsonObject field ||
            field["description"] is not JsonValue desc || !desc.TryGetValue<string>(out var prior) ||
            string.IsNullOrWhiteSpace(prior) || prior.Contains("Past preview",StringComparison.Ordinal))return null;

        var expected=JsonSerializer.SerializeToNode(TurnToolCatalog.AllSpecs["battle_preview"].OpenAiDefinition)!
            ["function"]!["parameters"]!.AsObject();
        DynamicActionSchemaPersonalizer.Enrich("battle_preview",expected,v);
        if(!JsonNode.DeepEquals(expected["properties"],props))return null;
        string hint=FormattableString.Invariant($" Past preview T{turn} R{round-1} F{m.SandboxFrame}. No approach confirmed for own army IDs ")+
            string.Join(", ",notes)+". Check visible stops with military range:<armyId>:1. A map_route result alone cannot confirm an attack approach.";
        // Only name the two requested limits when both signed results explicitly
        // echo them. Never borrow the horizon from a map_route in the same batch.
        if(requested.Count==2 && !mixed)
        {
            string paired=FormattableString.Invariant($" Past preview input T{turn} R{round-1} F{m.SandboxFrame}. No approach confirmed for own army IDs ")+
                string.Join(", ",notes)+". Requested maxTurns by army "+string.Join(", ",requested)+
                ". Both direct previews skipped (NotAdjacent). No blocker confirmed. "+
                "Military range:<armyId>:1 shows visible stops only. A map_route alone cannot confirm an attack.";
            if(paired.Length<=300)hint=paired;
        }
        if(mixed)
        {
            if(actors.Count!=1)return null;
            string actor=actors.Single().ToString(CultureInfo.InvariantCulture);
            hint=FormattableString.Invariant($" Past preview input T{turn} R{round-1} F{m.SandboxFrame}. Direct preview skipped for own army {actor} (NotAdjacent). ")+
                $"No approach or blocker confirmed. For movement stops check military range:{actor}:1. "+
                "Neither map_route nor unit AttackRange confirms an attack. Bombardment has separate checks.";
        }
        if(hint.Length>300)return null;
        var copy=((JsonObject)menu.OpenAiTools[index]).DeepClone();
        copy["function"]!["parameters"]!["properties"]!["maxTurns"]!["description"]=prior+hint;
        var next=new DynamicToolPaletteSnapshot{OpenAiTools=new(menu.OpenAiTools),ActiveToolNames=new(menu.ActiveToolNames),
            ExcludedToolsWithReason=new(menu.ExcludedToolsWithReason,menu.ExcludedToolsWithReason.Comparer)};
        next.OpenAiTools[index]=copy;
        return next;
    }
}
