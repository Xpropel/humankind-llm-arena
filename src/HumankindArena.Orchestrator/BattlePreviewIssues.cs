using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools
{
    public sealed partial record ToolProcessOutcome
    {
        // Local receipt metadata. A tool's text (including a quoted error) cannot create a marker.
        [JsonIgnore] internal BattlePreviewIssues.Mark? PreviewIssue { get; private init; }
        internal ToolProcessOutcome WithPreviewIssue(BattlePreviewIssues.Mark? mark)=>
            mark==null?this:this with {PreviewIssue=mark with {Body=ReadAlertBoundary.From(Feedback.TrimEnd())}};
    }
}

namespace HumankindArena.Orchestrator
{
    public sealed partial class MatchTelemetryRecorder
    {
        internal BattlePreviewIssues PreviewIssues { get; } = new();
    }

    // One recorder per run. Keep only one turn per seat. Nothing is restored from files.
    internal sealed partial class BattlePreviewIssues
    {
        internal const int Limit=64;
        internal sealed record Mark(string Run,int Seat,int Turn,int Frame,long Observation,DateTimeOffset Time,
            bool City,string Pair,string Call,string Query,int Origin,bool Resolved=false,ReadAlertBoundary? Body=null,string? Contact=null);

        private static string? Run(EmpireCompleteHumanView? v,int seat,int turn)
        {
            if(v?.Meta is not {IsAlive:true,WorldSeed:null,EmpireGuid:>0,SandboxFrame:>=0,SeatObservationSequence:>0,
                    WorldWidth:>0,WorldHeight:>0} m || seat<0 || seat>=m.NumberOfMajorEmpires || m.EmpireIndex!=seat ||
                turn<1 || m.Turn!=turn || m.CapturedAtUtc==default || v.UnavailableSections is not { Count:0 } ||
                !PlayerViewBoundary.SupportsLiveOrders(m.BridgeVersion) || string.IsNullOrWhiteSpace(m.GameId) ||
                string.IsNullOrWhiteSpace(m.LoadId))return null;
            return MarchReading.Digest(FormattableString.Invariant(
                $"{MarchReading.ScopeOf(m)}|{seat}|{m.EmpireGuid}|{m.BridgeVersion}|{m.WorldWidth}|{m.WorldHeight}|{m.WorldWrap}|{m.NumberOfMajorEmpires}"));
        }

        private static string CallKey(string id,string args,string key)=>
            MarchReading.Digest(MarchReading.Digest(id)+MarchReading.Digest(args)+MarchReading.Digest(key));

        // Use the typed selection that is actually sent. The call digest binds the exact spelling and options,
        // while the pending key deliberately ignores variations in those options.
        internal static Mark? Capture(ToolSessionContext ctx,LlmToolCall call,EmpireCompleteHumanView v,BattlePreviewRequestDto q)
        {
            if(call==null || ctx.InputClosed || ctx.LastRefreshFailed || ctx.AfterReady || call.Name!="battle_preview" ||
                string.IsNullOrWhiteSpace(call.Id) || Run(v,ctx.EmpireIndex,ctx.Turn) is not string run ||
                q.Approach is not {MaxTurns:>0} || q.ArmyGuid==0 || (q.TargetArmyGuid>0)==(q.TargetSettlementGuid>0) ||
                q.TargetArmyGuid==q.ArmyGuid || q.TargetDistrictGuid!=0 || q.TargetGuid!=0 ||
                q.TargetTileIndex!=-1 || q.IncludeInstantForecast ||
                FieldIdentity.Army(v,q.ArmyGuid) is not {TileIndex:>=0} own ||
                !TurnToolCatalog.TryParseArguments(call.Name,call.ArgumentsJson,out var args) ||
                !ulong.TryParse(args.GetValueOrDefault("armyId"),NumberStyles.None,CultureInfo.InvariantCulture,out var army) ||
                army!=q.ArmyGuid || !args.ContainsKey(q.TargetSettlementGuid>0?"targetCityId":"targetArmyId") ||
                InspectionAndMetaToolHandler.BuildBattlePreviewRequest(args,v,army).Request is not {} rebuilt)return null;
            string query=JsonSerializer.Serialize(q);
            if(JsonSerializer.Serialize(rebuilt)!=query)return null;
            var m=v.Meta;
            bool city=q.TargetSettlementGuid>0;
            string pair=MarchReading.Digest(FormattableString.Invariant(
                $"{run}|{m.Turn}|{army}|{city}|{(city?q.TargetSettlementGuid:q.TargetArmyGuid)}"));
            return new(run,ctx.EmpireIndex,m.Turn,m.SandboxFrame,m.SeatObservationSequence!.Value,m.CapturedAtUtc,
                city,pair,CallKey(call.Id,call.ArgumentsJson,"battle_preview:"+army.ToString(CultureInfo.InvariantCulture)),
                MarchReading.Digest(query),own.TileIndex);
        }

        // Called only for a bound failure or after VisibleBattlePreview accepted a success.
        // A failed city approach need not echo the city GUID. Count the issued selector, never infer a defender.
        internal static Mark? Bind(Mark? mark,ToolSessionContext ctx,LlmToolCall call,EmpireCompleteHumanView v,
            BattlePreviewRequestDto q,BattlePreviewDto p)
        {
            if(mark==null || mark!=Capture(ctx,call,v,q) || !PlayerViewBoundary.Matches(mark.Seat,q,p) ||
                p.AttackerArmyGuid!=q.ArmyGuid || p.AttackerEmpireIndex!=mark.Seat || p.AttackerTileIndex!=mark.Origin ||
                p.DefenderEmpireIndex<0 || p.DefenderEmpireIndex==mark.Seat || p.DefenderGuid==0 ||
                (mark.City ? p.TargetSelector!="targetCityId" || p.DefenderKind!="MainBorough" ||
                    p.DefenderSettlementGuid.HasValue && p.DefenderSettlementGuid!=q.TargetSettlementGuid :
                    p.TargetSelector!="targetArmyId" || p.DefenderKind!="Army" || p.DefenderGuid!=q.TargetArmyGuid))return null;
            if(p.Succeeded && p.IsValid && p.ResultFrame>=mark.Frame && p.ApproachPreviewStatus=="Confirmed" &&
                p.ApproachStatus==FieldApproachStatus.PathFound && p.PathResultStatus=="Success" &&
                string.IsNullOrEmpty(p.UnavailableReason) && string.IsNullOrEmpty(p.ApproachFailureReason))
                return mark with {Resolved=true};
            return p is {Succeeded:false,IsValid:false,UnavailableReason:"ApproachUnavailable",
                ApproachFailureReason:"ApproachUnavailable",ApproachPreviewStatus:"Unavailable",
                ApproachStatus:FieldApproachStatus.Unknown,DirectPreviewStatus:"NotAdjacent",AttackerIsAdjacent:false,
                EngineValid:null,IsFinished:null,DirectEngineValid:null,DirectIsFinished:null,EffectiveApproach:null,
                PathResultStatus:null,ResultFrame:null,AttackerPositionTileIndex:null}
                ? mark with {Contact=mark.City ? null : ContactKey(p.DefenderGuid,p.DefenderEmpireIndex,
                    p.BattleTileIndex,p.BattleColumn,p.BattleRow)} : null;
        }

        private sealed class Pending(Mark first)
        {
            internal readonly string Run=first.Run;
            internal readonly int Turn=first.Turn;
            internal int Frame=first.Frame;
            internal long Observation=first.Observation;
            internal DateTimeOffset Time=first.Time,Committed;
            internal long Sequence;
            internal readonly Dictionary<string,(bool City,long Sequence,int Round,string Legacy,MenuReceipt? Receipt)> Pairs=new(StringComparer.Ordinal);
            internal bool Partial;
        }
        private readonly Dictionary<int,Pending> seats=new();

        // Commit order is call order, independent of bridge task completion order.
        internal bool Record(ToolCallAuditLine t,EmpireCompleteHumanView? view,ToolProcessOutcome result,string text,int slot=0)
        {
            if(result.PreviewIssue is not {Body:{} body} x || view==null || !ReferenceEquals(view,result.UpdatedView) ||
                t is not {ToolName:"battle_preview",OrderRows:0,VerifiedActions:0,PendingVerification:false,Round:>0,
                    IsEndTurnGate:false,ReceiptId:null,Observation:null,ProviderCallSequence:long seq and >0,Delivery:{Schema:1} d} ||
                result.AuditedActions.Count!=0 || x.Resolved!=result.Succeeded || t.Succeeded!=result.Succeeded ||
                t.ErrorCode!=result.ErrorCode || t.ErrorCode!=(x.Resolved?"":"BattlePreviewUnavailable") ||
                t.TargetKey!=result.TargetKey || string.IsNullOrWhiteSpace(t.ToolCallId) || string.IsNullOrWhiteSpace(t.ArgumentsJson) ||
                string.IsNullOrEmpty(t.TargetKey) || CallKey(t.ToolCallId,t.ArgumentsJson,t.TargetKey)!=x.Call || t.EmpireIndex!=x.Seat || t.Turn!=x.Turn ||
                Run(view,t.EmpireIndex,t.Turn)!=x.Run || view.Meta.SandboxFrame!=x.Frame ||
                view.Meta.SeatObservationSequence!=x.Observation || view.Meta.CapturedAtUtc!=x.Time ||
                d.InputFrame!=x.Frame || d.ReturnedFrame!=x.Frame || d.InputObservation!=x.Observation ||
                d.ReturnedObservation!=x.Observation || d.InputCapturedAtUtc!=x.Time || d.ReturnedCapturedAtUtc!=x.Time ||
                t.TimestampUtc<x.Time || !d.HasFullBody(text) || d.BodyChars!=text.TrimEnd().Length)return false;
            // Recreate the optional active-battle header. It lies outside both host alert boundaries.
            var call=new LlmToolCall{Id=t.ToolCallId,Name=t.ToolName,ArgumentsJson=t.ArgumentsJson};
            string framed=EmpireTurnToolSession.FramePlayerPanel(call,view,result.Feedback).TrimEnd();
            int prefix=result.ReadAlert?.Chars??0;
            if(!text.StartsWith(framed,StringComparison.Ordinal) || prefix<0 || prefix>result.Feedback.Length ||
                body.Chars<=0 || body.Chars>result.Feedback.Length-prefix ||
                result.ReadAlert!=null && ReadAlertBoundary.From(result.Feedback[..prefix])!=result.ReadAlert ||
                ReadAlertBoundary.From(result.Feedback.Substring(prefix,body.Chars))!=body)return false;
            var receipt=ForMenu(x,t,view,result,text,slot);
            lock(seats)
            {
                if(!seats.TryGetValue(x.Seat,out var state) || state.Turn<x.Turn)
                    seats[x.Seat]=state=new(x);
                if(state.Turn!=x.Turn || state.Run!=x.Run || state.Sequence>seq || state.Committed>t.TimestampUtc ||
                    state.Frame>x.Frame || state.Observation>x.Observation || state.Time>x.Time ||
                    (state.Observation==x.Observation && (state.Frame!=x.Frame || state.Time!=x.Time)))return false;
                state.Frame=x.Frame;
                state.Observation=x.Observation;
                state.Time=x.Time;
                state.Committed=t.TimestampUtc;
                state.Sequence=seq;
                // Same-call tools may run concurrently. Their ledger positions do not establish a later read.
                if(x.Resolved)
                {
                    if(state.Pairs.TryGetValue(x.Pair,out var failed) && seq>failed.Sequence && t.Round>failed.Round)
                        state.Pairs.Remove(x.Pair);
                }
                else if(state.Pairs.Count<Limit || state.Pairs.ContainsKey(x.Pair))
                {
                    // An older actor-wide warning can obscure which selector failed. Never clear on text.
                    string legacy=$"[BattlePreviewUnavailable @ battle_preview({t.TargetKey})] ERROR [BattlePreviewUnavailable]: Cannot confirm this route in the current player view.";
                    if(receipt!=null && state.Pairs.TryGetValue(x.Pair,out var prior) &&
                        prior.Sequence<seq && prior.Round<t.Round && prior.Receipt is {} previous &&
                        previous.Id!=receipt.Id && previous.Horizon!=receipt.Horizon &&
                        previous.Identity==receipt.Identity && previous.Frame<x.Frame &&
                        previous.Observation<x.Observation && previous.Issued<x.Time)
                        receipt=receipt with {AlsoAt=prior.Round};
                    state.Pairs[x.Pair]=(x.City,seq,t.Round,MarchReading.Digest(legacy),receipt);
                }
                else state.Partial=true;
                return true;
            }
        }

        internal IReadOnlyList<string>? Opening(IReadOnlyList<string>? previous,EmpireCompleteHumanView v,int seat,int turn)
        {
            if(previous?.Count>=5 || Run(v,seat,turn) is not string run)return previous;
            lock(seats)
            {
                if(!seats.TryGetValue(seat,out var state) || state.Run!=run || state.Turn!=turn-1 ||
                    v.Meta.SandboxFrame<=state.Frame || v.Meta.SeatObservationSequence<=state.Observation ||
                    v.Meta.CapturedAtUtc<=state.Committed || state.Pairs.Count==0 && !state.Partial)return previous;
                var shown=previous?.Where(s=>!string.IsNullOrWhiteSpace(s)).Select(MarchReading.Digest).ToHashSet();
                var pending=state.Pairs.Values.Where(x=>shown?.Contains(x.Legacy)!=true).ToArray();
                if(!state.Partial && pending.Length==0)return previous;
                int cities=pending.Count(x=>x.City);
                string note=state.Partial
                    ? "[BattlePreviewUnavailable] Previous approach history incomplete. Recheck positions and visibility before repeating."
                    : FormattableString.Invariant($"[BattlePreviewUnavailable] Prior pairs with no confirmed routed preview in a later round (city center {cities}, army {pending.Length-cities}). Recheck positions and visibility before repeating.");
                return previous?.Contains(note)==true?previous:[..(previous??Array.Empty<string>()),note];
            }
        }
    }
}
