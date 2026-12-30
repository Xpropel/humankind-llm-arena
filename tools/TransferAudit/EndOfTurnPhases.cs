using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // There is only one OrderEmpireReady. A later wake may finish its own
    // tool batch with end_turn. Its ID cannot replace the saved decision.
    sealed record GateRef(int ProviderCall,int Phase,string Kind,int Round,int Frame,int? Observation,string Clock,int AdvisoryCount,string AdvisorySource,
        string CallIdDigest,string ReplyDigest);
    sealed record EndOfTurnEvidence(int Turn,int Seat,int OpeningFrame,int SuccessfulGates,int ReadyOrders,
        string State,GateRef[] Phases);
    readonly List<EndOfTurnEvidence> gateProofs=[];

    static GateRef[]? EndOfTurnPhases(int turn,int seat,int opening,J[] stages,J[] batch,J[] posts,bool archivedFrames=false,bool typed=false)
    {
        if(turn<1 || seat<0 || opening<0 || posts.Length!=1 || posts[0].I("Turn")!=turn ||
            posts[0].I("EmpireIndex")!=seat || posts[0].S("Outcome")!="TurnControl" ||
            posts[0].S("ActionType")!="end_turn" || posts[0].S("OrderType")!="OrderEmpireReady" ||
            posts[0].I("SubPhase")!=99 || !SuccessfulOrder(posts[0]))return null;
        var successes=batch.Where(t=>t.S("ToolName")=="end_turn" && t.B("Succeeded")).OrderBy(t=>t.I("ProviderCallSequence")).ToArray();
        if(successes.Length==0 || posts[0].S("ActionId")!=successes[0].S("ToolCallId") ||
            successes.Select(x=>x.S("ToolCallId")).Distinct().Count()!=successes.Length)return null;
        return VerifyRecordedGates(turn,seat,opening,stages,batch,successes,archivedFrames,typed);
    }

    // A decision can precede elimination without ever becoming a ready post.
    // Keep the gate checks independent of the existing posted-order requirement.
    static GateRef[]? VerifyRecordedGates(int turn,int seat,int opening,J[] stages,J[] batch,J[] successes,bool archivedFrames,bool typed)
    {
        var rows=new List<GateRef>();int last=0,seq=0,frame=opening,observation=0;
        DateTimeOffset time=DateTimeOffset.MinValue;
        foreach(var gate in successes){
            int link=gate.I("ProviderCallSequence");
            if(link<=seq || !gate.B("IsEndTurnGate") || !gate.B("Succeeded") || gate.I("EmpireIndex")!=seat ||
                gate.I("Turn")!=turn || gate.S("ErrorCode")!="" || gate.P("DegradedSoftGatePass").ValueKind!=JsonValueKind.False ||
                !HasRows(gate,"GateBlockingCategories") ||
                stages.Where(c=>c.I("CallSequence")==link).Take(2).ToArray() is not [var source] || !Valid(source) ||
                source.I("Turn")!=turn || source.I("EmpireIndex")!=seat || source.I("Round")!=gate.I("Round") ||
                source.I("Round")<1 || !OneToOne(batch.Where(c=>c.I("ProviderCallSequence")==link).ToArray(),
                    source.List("ReturnedToolDigests").Select(x=>x.Value()).ToArray()))return null;
            int current=source.I("SubPhaseIndex");string kind=source.S("PhaseKind");
            if(current<=last || kind is not ("Interactive" or "WakeUp") || (kind=="Interactive")!=(current==1) ||
                (last!=0 && kind!="WakeUp") || stages.Any(c=>c.I("SubPhaseIndex")==current && c.I("CallSequence")>link) ||
                stages.Count(c=>c.I("SubPhaseIndex")==current && c.I("Round")==source.I("Round"))!=1)return null;
            var proof=gate.P("Delivery");var body=gate.S("StateDiffSummary");
            if(proof.I("Schema")!=1 || proof.I("InputFrame")<frame || proof.I("InputFrame")!=proof.I("ReturnedFrame") ||
                body!=$"End request recorded for T{turn} E{seat}. Engine readiness is checked separately." ||
                body.Length!=proof.I("BodyChars") || !Digest(body).Same(proof.S("BodySha256")))return null;
            if(archivedFrames){
                if(typed || successes.Length!=1 || new[]{"InputObservation","ReturnedObservation","InputCapturedAtUtc","ReturnedCapturedAtUtc"}
                    .Any(k=>proof.P(k).ValueKind!=JsonValueKind.Undefined))return null;
            }else{
                if(proof.I("InputObservation")<=observation || proof.I("InputObservation")!=proof.I("ReturnedObservation") ||
                    proof.P("InputCapturedAtUtc").ValueKind!=JsonValueKind.String || !proof.P("InputCapturedAtUtc").TryGetDateTimeOffset(out var now) ||
                    now<time || proof.S("ReturnedCapturedAtUtc")!=proof.S("InputCapturedAtUtc"))return null;
                time=now;observation=proof.I("InputObservation");
            }
            var notes=gate.List("GateBlockingCategories").Select(x=>x.Value()).ToArray();
            var decision=gate.P("GateDecision");
            if(typed){
                if(notes.Length>0 || !UniqueKeys(decision) || decision.I("Schema")!=1 || decision.S("Session")!=kind ||
                    !HasRows(decision,"AdvisoryCategories") || decision.I("Blockers")!=0 || !decision.B("Allowed") ||
                    decision.List("AdvisoryCategories").Any(x=>x.ValueKind!=JsonValueKind.String || !MemoryName(x.Value())))return null;
                notes=decision.List("AdvisoryCategories").Select(x=>x.Value()).ToArray();
            }else{
                if(decision.Known() || notes.Distinct().Count()!=notes.Length)return null;
                // Prior releases serialized passive confirmation reminders in
                // the blocker array, even on the ordinary, non-degraded path.
                const string legacy="Degraded:ActiveBattle:";
                if(notes.Any(n=>!n.StartsWith(legacy,StringComparison.Ordinal) || !PositiveId(n[legacy.Length..])))return null;
            }
            last=current;seq=link;frame=proof.I("InputFrame");
            rows.Add(new(link,current,kind,source.I("Round"),frame,archivedFrames?null:observation,
                archivedFrames?"FrameOnly":"FrameAndObservation",notes.Length,typed?"GateDecision":notes.Length>0?"LegacyWaitingNotice":"None",
                Digest(gate.S("ToolCallId")),proof.S("BodySha256")));
        }
        return rows.ToArray();
    }
}
