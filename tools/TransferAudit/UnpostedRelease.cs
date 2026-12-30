using J=System.Text.Json.JsonElement;
using K=System.Text.Json.JsonValueKind;
using static Source;

internal sealed partial class Trial
{
    sealed record UnsentDecision(bool Attempted,J Marker);

    // A claimed release might be in flight even if the order ledger has no row.
    // Round 99 can also contain an ordinary interactive command.
    static bool ReleaseArtifact(J doc,int turn,int seat)
    {
        var req=doc.P("Request");var res=doc.P("Response");
        return !UniqueKeys(doc) || doc.I("Turn")!=turn || doc.I("EmpireIndex")!=seat || doc.I("SubPhase")!=99 ||
            doc.S("PhaseKind") is not ("Interactive" or "WakeUp") || doc.I("Round")<1 || doc.I("SubPhaseIndex")<1 ||
            !req.List("Commands").Any() || !res.List("Results").Any() || !ExplicitFalse(res,"EmpireMarkedReady") ||
            req.List("Commands").Any(c=>c.S("ActionType") is "" or "end_turn") ||
            res.List("Results").Any(r=>r.S("ActionType") is "" or "end_turn" || r.S("OrderType")=="OrderEmpireReady");
    }

    UnsentDecision ReadUnsentDecision(int turn,int seat)
    {
        string rel=$"turns/turn_{turn:D4}/empire_{seat}",dir=Child(rel);
        if(!Directory.Exists(dir) || Directory.EnumerateFileSystemEntries(dir,"session_complete.marker.*.attempt").Any())
            return new(true,default);
        foreach(string item in Directory.EnumerateFileSystemEntries(dir,"execution_subphase_99*.json")){
            var file=Path.GetFileName(item);
            if(!file.Equals("execution_subphase_99.json",StringComparison.OrdinalIgnoreCase) &&
               !file.StartsWith("execution_subphase_99_",StringComparison.OrdinalIgnoreCase))
                continue;
            if(ReleaseArtifact(Parse(ReadPublishedBytes(Child(rel+"/"+file))),turn,seat))return new(true,default);
        }
        var name=Child(rel+"/session_complete.marker");
        if(Directory.Exists(name))return new(true,default);
        return new(false,File.Exists(name)?Parse(ReadPublishedBytes(name)):default);
    }

    GateRef[]? UnpostedGates(int t,int e,int start,int end,UnsentDecision unposted)
    {
        bool Here(J row)=>row.I("Turn")==t && row.I("EmpireIndex")==e;
        bool Later(J row)=>row.I("Turn")>t && row.I("EmpireIndex")==e;
        var stream=calls.Where(Here).ToArray();
        var batch=tools.Where(Here).ToArray();
        if(unposted.Attempted || calls.Any(Later) || tools.Any(Later) || orders.Any(Later) ||
           expectedPlayers.Any(x=>x.Seat==e && x.Turn>t) ||
           views.Any(v=>v.I("Seat")==e && (v.I("Turn")>t || v.I("Turn")==t &&
               (v.I("SandboxFrame")<start || v.I("SandboxFrame")>end))) ||
           orders.Where(Here).Any(x=>x.S("Outcome")=="TurnControl" || x.S("ActionType")=="end_turn" ||
               x.S("OrderType")=="OrderEmpireReady" || x.S("PhaseKind")=="BarrierRelease" ||
               x.I("SubPhase")==99 && x.S("PhaseKind") is not ("Interactive" or "WakeUp")))return null;
        foreach(var call in stream){
            int seq=call.I("CallSequence");var stamp=call.P("DecisionView");
            var chosen=tools.Where(x=>x.I("ProviderCallSequence")==seq).ToArray();
            if(!Valid(call) || seq<=0 || calls.Count(x=>x.I("CallSequence")==seq)!=1 ||
               chosen.Any(x=>!Here(x) || x.I("Round")!=call.I("Round")) ||
               !OneToOne(chosen,call.List("ReturnedToolDigests").Select(x=>x.Value()).ToArray()) ||
               stamp.ValueKind!=K.Undefined && (stamp.I("Schema")!=1 || stamp.I("Turn")!=t ||
                   stamp.I("Seat")!=e || stamp.I("Frame")<start || stamp.I("Frame")>end))return null;
        }
        foreach(var tool in batch){
            var stamp=tool.P("Delivery");
            if(stream.Count(c=>c.I("CallSequence")==tool.I("ProviderCallSequence"))!=1 ||
               stamp.I("InputFrame")<start || stamp.I("ReturnedFrame")<stamp.I("InputFrame") ||
               stamp.I("ReturnedFrame")>end || tool.B("IsEndTurnGate") && tool.S("ToolName")!="end_turn")
                return null;
        }
        var gates=batch.Where(x=>x.S("ToolName")=="end_turn" && x.B("Succeeded"))
            .OrderBy(x=>x.I("ProviderCallSequence")).ToArray();
        var mark=unposted.Marker;
        if(gates.Length==0)return mark.ValueKind==K.Undefined ? Array.Empty<GateRef>() : null;
        if(gates.Any(g=>batch.Count(x=>x.S("ToolCallId")==g.S("ToolCallId"))!=1) ||
           !DecisionKeys(mark) || mark.EnumerateObject().Count()!=6 || mark.S("GameId")!=game || mark.S("LoadId")!=load ||
           mark.I("Turn")!=t || mark.I("Seat")!=e || mark.S("CallId")!=gates[0].S("ToolCallId") ||
           !Guid.TryParseExact(mark.S("Id"),"D",out var stampId) || stampId==Guid.Empty ||
           gates.Any(x=>x.P("ReceiptId").ValueKind!=K.Null || x.P("OrderRows").ValueKind!=K.Null ||
               !ExplicitFalse(x,"PendingVerification") || x.I("VerifiedActions")!=0))return null;
        return VerifyRecordedGates(t,e,start,stream,batch,gates,false,true);
    }

    int[] ReleaseControllers(J row,J op,J[] played,int[] active,J[] ready,J[] losses,bool journal,
        Func<int,int,UnsentDecision> files)
    {
        int t=row.I("Turn"),f=row.I("OpeningFrame");
        var claims=losses.Where(c=>c.I("Turn")==t).ToArray();
        var before=row.P("BeforeRelease");
        bool reported=before.List("Empires").Any(x=>active.Contains(x.I("EmpireIndex")) && ExplicitFalse(x,"IsAlive"));
        var bound=new Dictionary<int,GateRef[]>();
        bool Verify(){
            if(!journal)return false;
            if(live || !reported && claims.Length==0)return true;
            if(claims is not [var claim] || !OpeningControllers(op,row,active,out var opened))return false;
            var lost=claim.List("Seats").Select(x=>x.I("Seat")).ToArray();
            if(!ReleaseTimeline(row,op,claim,played,opened,active,lost))return false;
            foreach(int seat in lost){
                var phases=UnpostedGates(t,seat,f,before.I("Frame"),files(t,seat));
                if(phases==null || !bound.TryAdd(seat,phases))return false;
            }
            // A stranger's or duplicate post cannot stand in for a survivor.
            return ready.Select(x=>x.I("EmpireIndex")).Order().SequenceEqual(active.Except(lost).Order()) &&
                ready.All(a=>a.I("Turn")==t && a.S("ActionType")=="end_turn" && a.S("Outcome")=="TurnControl" &&
                    a.S("OrderType")=="OrderEmpireReady" && a.S("PhaseKind")=="BarrierRelease" &&
                    a.I("SubPhase")==99 && SuccessfulOrder(a));
        }

        bool valid=Verify();
        if(!valid){
            bound.Clear();
            CheckValue("TurnRelease",t,-1,0,f,"EliminationEvidence","verified","invalid");
        }
        foreach(var (seat,phases) in bound){
            // No synthetic success, release marker or engine order. A verified
            // decision, if any, remains separate from an actual release.
            gateProofs.Add(new(t,seat,f,phases.Length,0,"EliminatedBeforeRelease",phases));
            CheckValue("ReleaseExemption",t,seat,0,before.I("Frame"),"EliminatedBeforeRelease","verified","verified");
        }
        var required=active.Where(e=>!bound.ContainsKey(e)).ToArray();
        CheckValue("TurnTransition",t,-1,0,f,"Controllers",required.Length.ToString(),ready.Length.ToString(),
            valid?null:"Mismatch");
        return required;
    }
}
