using System.Globalization;
using System.Text;
using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

// Additional evidence for two held-turn cases only. No input history is sent
// to a session. A provider sequence, not a seat/round pair, identifies a call.
internal sealed class WakeReplayProof
{
    private readonly Dictionary<long,LlmCallAuditRecord> calls = [];
    private readonly Dictionary<long,int> seen = [];
    private readonly Dictionary<int,ToolCallAuditLine> votes = [];
    private readonly Dictionary<int,long> latest = [];
    private readonly Dictionary<int,DateTimeOffset> latestTime = [];
    private readonly HashSet<int> seats;
    private readonly GameOverviewDto game;
    private readonly int low, high, wave;
    private readonly DateTimeOffset first, end;
    private readonly WakeReadStop? stop;
    private string hash=MatchTelemetryRecorder.ActionAuditGenesisHash;
    private bool finalTactical;

    private static void Require(bool ok)
    {
        if(!ok)throw new InvalidDataException("Incomplete or conflicting held-turn evidence. Do not repeat orders.");
    }

    private static bool Utc(DateTimeOffset stamp) => stamp!=default && stamp.Offset==TimeSpan.Zero;
    private static bool Digest(string? s) => s is {Length:64} && s.All(Uri.IsHexDigit);
    private static bool DistinctFields(JsonElement node)
    {
        if(node.ValueKind==JsonValueKind.Array)return node.EnumerateArray().All(DistinctFields);
        if(node.ValueKind!=JsonValueKind.Object)return true;
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return node.EnumerateObject().All(p=>names.Add(p.Name.Trim()) && DistinctFields(p.Value));
    }

    internal WakeReplayProof(MatchManifestRecord saved,int? schema,ArenaMatchConfig config,
        GameOverviewDto game,TurnBarrierStatusDto state,int[] players,int opening,
        List<LlmCallAuditRecord> earlier,int wave,DateTimeOffset first,bool changed)
    {
        this.game=game;
        low=opening;
        high=game.ReadFrame();
        this.wave=wave;
        this.first=first;
        end=saved.EndedAtUtc ?? throw new InvalidDataException("Missing end time on a held turn.");
        seats=players.ToHashSet();
        stop=saved.SameTurnWake?.BeforeFirst;
        Require(!changed && schema==1 && saved.SameTurnIndexSchema==1 && saved.Status=="PausedForPlayerInput" &&
            saved.SameTurnWake!=null && (wave==0)==(stop!=null) && config.RequireManualBattles &&
            config.EnableTacticalBattles && PlayerControlAudit.CurrentManualControl(state) &&
            game.PluginVersion==ArenaRelease.Current && saved.PluginVersion==game.PluginVersion &&
            low>=0 && high>=low && Utc(end) && Utc(game.CapturedAtUtc) && seats.Count>0);
        foreach(var call in earlier)
        {
            Require(call.Turn==game.Turn && seats.Contains(call.EmpireIndex) && call.CallSequence>0 &&
                Utc(call.TimestampUtc) && call.TimestampUtc<=end && calls.TryAdd(call.CallSequence,call));
            if(!call.Succeeded)
            {
                // LoadPaused has already verified the specific empty interruption.
                Require(call.PhaseKind=="Interactive" && call.SubPhaseIndex==1 && call.CommandCount==0 &&
                    call.ReturnedToolDigests is not {Length:>0});
                continue;
            }
            var profile=config.ResolveProfileForEmpire(call.EmpireIndex);
            Require(call.HttpStatusCode==200 && call.WireMatches==true && call.ParseSucceeded &&
                call.PromptTokens>0 && call.OutputCapExceeded!=true && Digest(call.RequestSha256) &&
                call.DecisionView is {Schema:1,SeatObservation:>0} d && d.Seat==call.EmpireIndex &&
                d.Turn==call.Turn && d.Frame>=low && d.Frame<=high && Utc(d.CapturedAtUtc) &&
                d.CapturedAtUtc<=call.TimestampUtc &&
                call.RequestedModel==profile.Model && call.MaxOutputTokens==profile.MaxOutputTokens &&
                call.ReasoningEffort==profile.ReasoningEffort && call.FinishReason is "tool_calls" or "stop" &&
                call.ReturnedToolDigests is {Length:>0} ds && ds.All(Digest) && ds.Distinct().Count()==ds.Length);
            seen.Add(call.CallSequence,0);
        }
    }

    internal LlmCallAuditRecord Tool(ToolCallAuditLine tool,JsonElement root)
    {
        if(tool.ProviderCallSequence is not long seq || !calls.TryGetValue(seq,out var c) || !c.Succeeded)
            throw new InvalidDataException("Unbound tool in a held player turn.");
        int seat=tool.EmpireIndex;
        bool wake=c.PhaseKind=="WakeUp";
        Require(DistinctFields(root) && root.TryGetProperty("EmpireIndex",out _) && root.TryGetProperty("PendingVerification",out _) &&
            root.TryGetProperty("IsEndTurnGate",out _) && root.TryGetProperty("VerifiedActions",out _) &&
            seat==c.EmpireIndex && tool.Round==c.Round && tool.Turn==c.Turn &&
            Utc(tool.TimestampUtc) && tool.TimestampUtc>=c.TimestampUtc && tool.TimestampUtc<=end &&
            (tool.TimestampUtc>=first)==wake && seq>=latest.GetValueOrDefault(seat) &&
            tool.TimestampUtc>=latestTime.GetValueOrDefault(seat) &&
            !tool.PendingVerification && (!wake || votes.ContainsKey(seat)));
        latest[seat]=seq;
        latestTime[seat]=tool.TimestampUtc;
        var order=c.ReturnedToolDigests!;
        Require(seen[seq]<order.Length && order[seen[seq]++]==ProviderToolReceipt.Digests(new LlmStreamCallResult
            {ToolCalls=[new(){Id=tool.ToolCallId,Name=tool.ToolName,ArgumentsJson=tool.ArgumentsJson}]})[0]);
        if(!tool.IsEndTurnGate && !wake)return c;
        if(tool.Delivery is not {Schema:1, BodyChars:>0, InputFrame:int a,ReturnedFrame:int b,
            InputObservation:long source,ReturnedObservation:long result,InputCapturedAtUtc:DateTimeOffset at,
            ReturnedCapturedAtUtc:DateTimeOffset returned} proof)
            throw new InvalidDataException("Missing reply or decision clock.");
        Require(Digest(proof.BodySha256) && a>=low && a<=b && b<=high && source>0 && source<=result &&
            Utc(at) && Utc(returned) && at<=returned && returned<=tool.TimestampUtc &&
            (source==result ? a==b && at==returned : at<returned) && returned<=game.CapturedAtUtc);
        var d=c.DecisionView!;
        Require(d.Frame<=a && d.SeatObservation<=source && (d.SeatObservation==source ?
            d.Frame==a && d.CapturedAtUtc==at : d.CapturedAtUtc<at));
        if(wake)
        {
            var prior=votes[seat].Delivery!;
            Require(!tool.IsEndTurnGate && prior.ReturnedFrame<=d.Frame && prior.ReturnedObservation<d.SeatObservation &&
                prior.ReturnedCapturedAtUtc<d.CapturedAtUtc && votes[seat].TimestampUtc<=c.TimestampUtc);
        }
        else if(tool.Succeeded)
        {
            Require(tool.ToolName=="end_turn" && source==result && !tool.DegradedSoftGatePass &&
                tool.GateDecision is {Schema:1,Session:"Interactive",Allowed:true,Blockers:0} &&
                tool.GateBlockingCategories is {Count:0} && tool.OrderRows==null && tool.ReceiptId==null &&
                tool.Observation==null && tool.VerifiedActions==0 && c.CommandCount>0 &&
                TurnToolCatalog.TryParseArguments("end_turn",tool.ArgumentsJson,out var args) &&
                !string.IsNullOrWhiteSpace(args.GetValueOrDefault("summary")) && votes.TryAdd(seat,tool));
        }
        return c;
    }

    internal void Chain(ActionAuditLine row,string line)
    {
        Require(row.PrevHash==hash && Digest(row.Hash));
        if(row.Turn==game.Turn)Require(row.Hash==MatchTelemetryRecorder.ComputeCanonicalActionAuditHash(
            Encoding.UTF8.GetBytes(line),"Hash"));
        hash=row.Hash!;
    }

    internal void Order(ActionAuditLine row,ToolCallAuditLine tool,JsonElement root)
    {
        var c=calls[tool.ProviderCallSequence!.Value];
        Require(root.TryGetProperty("EmpireIndex",out _) && row.ActionType!="end_turn" &&
            row.PhaseKind==c.PhaseKind && row.SubPhaseIndex==c.SubPhaseIndex &&
            row.SubPhase==(c.SubPhaseIndex-1)*20+c.Round && Utc(row.TimestampUtc) &&
            row.TimestampUtc>=c.TimestampUtc && row.TimestampUtc<=tool.TimestampUtc &&
            row.Outcome!=OrderAudit.Pending && !row.IsTimeout);
        if(c.PhaseKind!="WakeUp")return;
        Require(root.TryGetProperty("IsTimeout",out var timeout) && timeout.ValueKind==JsonValueKind.False &&
            !tool.IsEndTurnGate && tool.Succeeded && tool.OrderRows==1 && tool.VerifiedActions==1 && c.CommandCount>0 &&
            tool.ToolName=="battle_command" && tool.ToolCallId==row.ActionId && row.ActionType=="battle_tactical" &&
            row.Succeeded && row.Outcome==OrderAudit.Applied && row.OrderResponse=="Valid" &&
            row.PostOrderResponse=="Valid" && row.PostOrderResponseValue==1 && string.IsNullOrEmpty(row.FailureCode) &&
            row.EngineFailureFlags is not {Count:>0} && tool.Delivery is {} page &&
            page.InputObservation<page.ReturnedObservation && page.ReturnedCapturedAtUtc<=row.TimestampUtc &&
            tool.Observation is {ActionIds.Length:1,Returned:JsonElement after} o &&
            o.InputFrame==page.InputFrame && o.ReturnedFrame==page.ReturnedFrame &&
            root.TryGetProperty("Parameters",out var parameters) && SameSelection(row,tool,o.Input,after,parameters));
        finalTactical=row.SubPhaseIndex==wave+1;
    }

    private static bool SameSelection(ActionAuditLine row,ToolCallAuditLine tool,JsonElement input,JsonElement after,JsonElement fields)
    {
        if(fields.ValueKind!=JsonValueKind.Object || fields.EnumerateObject().Count()!=row.Parameters.Count ||
            fields.EnumerateObject().Select(x=>x.Name.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=row.Parameters.Count ||
            !TurnToolCatalog.TryParseArguments(tool.ToolName,tool.ArgumentsJson,out var args) || args.Count!=2 ||
            !args.TryGetValue("battleId",out var id) || !ulong.TryParse(id,NumberStyles.None,CultureInfo.InvariantCulture,out var battle) ||
            battle==0 || id!=battle.ToString(CultureInfo.InvariantCulture) ||
            args.GetValueOrDefault("action")!=TacticalRules.EndRound || row.OrderType!="OrderBattleEndRound" ||
            !Bound(input,battle,row.EmpireIndex,out var b) || !Bound(after,battle,row.EmpireIndex,out _) ||
            !Number(b,"CurrentTurn",out int turn) || !Number(b,"CurrentRound",out int round) ||
            !b.TryGetProperty("BattleState",out var state) || state.ValueKind!=JsonValueKind.String ||
            state.GetString()!="ContenderRound" || !Yes(b,"OwnActing") ||
            !Yes(b,"PlayerControlEnabled") || !Yes(b,"RequireManualBattles") ||
            !b.TryGetProperty("ForceAIControl",out var ai) || ai.ValueKind!=JsonValueKind.False ||
            !b.TryGetProperty("IsFinished",out var done) || done.ValueKind!=JsonValueKind.False)return false;
        // End round has no unit, cell, reserve slot or path. Do not infer any
        // other tactical selection from a successful native order alone.
        var expected=TacticalRules.Bind(new BattleCellRequest
            {BattleGuid=battle,BattleTurn=turn,Round=round,Phase="ContenderRound"},TacticalRules.EndRound);
        return expected.Count==row.Parameters.Count && expected.All(p=>row.Parameters.GetValueOrDefault(p.Key)==p.Value);

        static bool Bound(JsonElement page,ulong id,int seat,out JsonElement b)
        {
            b=default;
            return page.ValueKind==JsonValueKind.Object && page.TryGetProperty("UnavailableSections",out var missing) &&
                missing.ValueKind==JsonValueKind.Array && missing.GetArrayLength()==0 &&
                page.TryGetProperty("Selections",out var choices) && choices.ValueKind==JsonValueKind.Array &&
                choices.GetArrayLength()==1 && choices[0].ValueKind==JsonValueKind.Object &&
                choices[0].TryGetProperty("OwnBattle",out b) && b.ValueKind==JsonValueKind.Object &&
                b.TryGetProperty("BattleGuid",out var guid) && guid.ValueKind==JsonValueKind.Number &&
                guid.TryGetUInt64(out var found) && found==id && Number(b,"EmpireIndex",out int me) && me==seat &&
                Yes(b,"OwnContenderVerified");
        }
        static bool Yes(JsonElement b,string k)=>b.TryGetProperty(k,out var v) && v.ValueKind==JsonValueKind.True;
        static bool Number(JsonElement b,string k,out int n)
        {
            n=-1;
            return b.TryGetProperty(k,out var v) && v.ValueKind==JsonValueKind.Number && v.TryGetInt32(out n) && n>=0;
        }
    }

    internal void Finish(List<int> pending)
    {
        Require(pending.Count==0 && seats.SetEquals(votes.Keys) &&
            seen.All(pair=>calls[pair.Key].ReturnedToolDigests!.Length==pair.Value));
        if(stop==null){Require(finalTactical);return;}
        Require(votes.TryGetValue(stop.Seat,out var vote) && stop.Frame>=vote.Delivery!.ReturnedFrame &&
            stop.Observation>vote.Delivery.ReturnedObservation && stop.CapturedAtUtc>vote.Delivery.ReturnedCapturedAtUtc &&
            stop.Frame<=high && Utc(stop.CapturedAtUtc) && stop.CapturedAtUtc<=end &&
            stop.CapturedAtUtc<=game.CapturedAtUtc && votes.Values.All(t=>t.TimestampUtc<=stop.CapturedAtUtc));
    }
}
