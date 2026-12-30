using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // These values never leave ExitPin. Compare only the participant's own two
    // public notifications, not a battle at the same location or another seat.
    sealed record WakeReportSeal(string Facts,string Survivor);
    static string? WakeFacts(J note,J lost)
    {
        var fields=new[]{note.P("Fields"),note.P("Payload"),lost.P("Fields"),lost.P("Payload")};
        return fields.All(x=>x.ValueKind==JsonValueKind.Object && UniqueKeys(x))
            ?Digest(string.Concat(fields.Select(x=>Digest(x.GetRawText())))):null;
    }

    static WakeReportSeal? WakeSeal(J v,J sim,ExitPin key)
    {
        if(key.Members!=1 || Results(v,key.Battle) is not [var note] ||
           v.P("EventsAndNotifications").List("RecentNotifications").Where(x=>x.I("NotificationId")==key.Loss)
               .Take(2).ToArray() is not [var lost] || WakeFacts(note,lost) is not {} facts ||
           sim.List("Aftermath").Where(x=>x.I("Notice")==key.Notice || x.P("Battle").Value()==key.Battle)
               .Take(2).ToArray() is not [var result] || !WholeObject(result,8))return null;
        var own=result.P("OwnWithdrawal");
        if(!WholeObject(own,6) || own.I("Version")!=1 || own.S("Role")!="Defender" ||
           own.S("Resolution")!="Retreat" || own.S("Verdict")!="Defeat" ||
           !WakeFlag(own,"Alive",true) || !WakeId(own.P("Member")))return null;
        return new(facts,Digest(own.GetRawText()));
    }

    // EnginePersonal emits the 8th property only for a live, unacknowledged
    // single-member report. Dismissal must remove the property, not null it.
    static bool WakeNoticeShape(J row,J note,J lost,ExitPin key,bool dismissed)=>
        key.Seal is {} seal && key.Members==1 && WakeFacts(note,lost)==seal.Facts &&
        (dismissed ? WholeObject(row,7) && row.P("OwnWithdrawal").ValueKind==JsonValueKind.Undefined :
            WholeObject(row,8) && WholeObject(row.P("OwnWithdrawal"),6) &&
            Digest(row.P("OwnWithdrawal").GetRawText())==seal.Survivor);

    static bool WakeRosterOrigin(ActionWitness w,J tool,J old,J note,J subject,SimulationWitness a,SimulationWitness b)
    {
        string army=old.P("DefenderMainArmyGuid").Value(),member=subject.P("UnitGuid").Value();
        bool Visible(J view,SimulationWitness s)
        {
            if(view.P("Military").List("OwnArmies").Where(x=>x.P("ArmyGuid").Value()==army)
                    .Take(2).ToArray() is not [var own] ||
               s.Snapshot.List("Seats").Where(x=>x.I("Seat")==w.Seat).Take(2).ToArray() is not [var viewer])return false;
            int tile=own.I("TileIndex");
            long count=(long)s.Width*s.Height;
            if(tile<0 || tile>=count || view.P("Map").List("ExploredHexTiles")
               .Where(x=>x.I("TileIndex")==tile).Take(2).ToArray() is not [var cell] ||
               cell.S("VisibilityState")!="LiveVisible")return false;
            foreach(string k in new[]{"VisibleMask","ExploredMask"})
                if(viewer.P(k).ValueKind!=JsonValueKind.String || !viewer.P(k).TryGetBytesFromBase64(out var bytes) ||
                   bytes.Length!=(count+7)/8 || (bytes[tile>>3]&(1<<(tile&7)))==0)return false;
            return true;
        }
        if(!WakeId(old.P("DefenderMainArmyGuid")) || subject.P("ArmyGuid").Value()!=army ||
           !Visible(w.Before,a) || !Visible(w.After,b) ||
           b.Actual.List("Aftermath").Where(x=>x.I("Notice")==note.I("NotificationId"))
               .Take(2).ToArray() is not [var result] || result.At("OwnWithdrawal.Member").Value()!=member ||
           !w.Primary.S("VerificationMessage").Contains(" Own roster F",StringComparison.Ordinal))return false;
        // The existing single-defender verifier reconstructs the entire receipt,
        // including both positions and the conditional missing-marker sentence.
        return RetreatSeatReadback(w,tool,a,b,old,subject,note,army,member,true);
    }

    // The second receipt may never have been echoed. A matching issuance hash
    // binds only the signed text, never delivery or a further player response.
    static bool WakeExitSignature(ActionWitness w,J tool,string message,bool ack)
    {
        var delivery=tool.P("Delivery");
        string expected="SUCCESS: "+message;
        if(!UniqueKeys(delivery) || VerifiedBody(delivery,expected)!=expected ||
           delivery.P("OrderText").Known() || delivery.P("ReadAlert").Known())return false;
        return w.Delivery==null ? w.Body==expected :
            ack && w.Body=="" && w.Delivery is ("NoFollowingRequest" or "WakeBoundary");
    }

    // The host appends wake reminders inside the last tool text. An older
    // assistant/tool pair anywhere else in the request is not the handoff.
    static bool WakeRetreatTail(J doc,J tool,string signed)
    {
        var rows=doc.List("messages").ToArray();
        if(rows.Length<2 || rows[^2].S("role")!="assistant" ||
           rows[^2].List("tool_calls").ToArray() is not [var call] || !TypedEcho(call,tool))return false;
        var reply=rows[^1];string id=tool.S("ToolCallId");
        return reply.S("role")=="tool" && reply.S("tool_call_id")==id &&
            rows.Count(x=>x.S("role")=="tool" && x.S("tool_call_id")==id)==1 &&
            (!reply.P("name").Known() || reply.S("name")==tool.S("ToolName")) &&
            VerifiedBody(tool.P("Delivery"),reply.S("content"))==signed;
    }

    // CompareMessages already checked the typed, unique assistant/tool echo
    // and stripped unsigned alerts. Verify each provider when its own leg runs.
    static bool WakeExitBatch(ActionWitness w,J tool,int receiver,IEnumerable<J> history,
        IEnumerable<J> issued,Func<J,bool> passage,J cfg,J wakeNext=default)
    {
        // Provider indices use the configured stride. The order ledger retains its own 20-round encoding.
        int rounds=cfg.I("PlayerRoundsPerTurn"),limit=cfg.I("TacticalWakeUpRounds");
        if(w.Phase<=1 || rounds is <1 or >100 || limit is <1 or >40)return false;
        int stride=Math.Max(20,Math.Max(rounds,limit));
        int seq=tool.I("ProviderCallSequence");
        var window=history.Where(x=>x.I("Turn")==w.T && x.I("EmpireIndex")==w.Seat &&
            x.I("CallSequence")>=seq).OrderBy(x=>x.I("CallSequence")).Take(2).ToArray();
        bool Wake(J c,int round)=>c.I("SubPhaseIndex")==w.Phase && c.S("PhaseKind")=="WakeUp" &&
            c.I("SubPhase")==w.Phase && c.I("Round")==round && c.I("Attempts")==1 &&
            round>0 && round<=limit && c.I("CallIndexWithinTurn")==(w.Phase-1L)*stride+round;
        if(window.Length==0 || window[0].I("CallSequence")!=seq || !Wake(window[0],w.Round) ||
           !passage(window[0]))return false;
        var batch=issued.Where(x=>x.I("ProviderCallSequence")==seq).ToArray();
        var hashes=window[0].List("ReturnedToolDigests").Select(x=>x.Value()).ToArray();
        if(batch.Length==0 || batch[0].GetRawText()!=tool.GetRawText() || !OneToOne(batch,hashes) ||
           !batch.Select(x=>ToolDigest(x.S("ToolCallId"),x.S("ToolName"),x.S("ArgumentsJson")))
               .SequenceEqual(hashes,StringComparer.OrdinalIgnoreCase))return false;
        if(w.Kind=="ack_battle_aftermath")
            return batch.Skip(1).All(x=>x.I("EmpireIndex")==w.Seat && x.I("Turn")==w.T &&
                (x.P("SubPhaseIndex").ValueKind==JsonValueKind.Undefined || x.I("SubPhaseIndex")==w.Phase) &&
                (x.P("PhaseKind").ValueKind==JsonValueKind.Undefined || x.S("PhaseKind")=="WakeUp") && x.I("Round")==w.Round &&
                x.S("ToolName") is ("view_panel" or "map_hex") && x.B("Succeeded") &&
                x.I("OrderRows")==0 && x.I("VerifiedActions")==0 && !x.P("ReceiptId").Known() &&
                WakeFlag(x,"PendingVerification",false));
        // Only the retreat needs a next-request echo. Do not require a receipt after a terminal dismissal.
        return w.Kind=="retreat_battle" && batch.Length==1 && ContiguousToolResults(wakeNext,batch,1) &&
            WakeRetreatTail(wakeNext,tool,w.Body) && window is [var from,var to] && receiver>seq &&
            to.I("CallSequence")==receiver && Wake(to,w.Round+1) &&
            from.I("CallIndexWithinTurn")>0 && to.I("CallIndexWithinTurn")==from.I("CallIndexWithinTurn")+1L &&
            from.S("ServedModel")!="" && from.S("ServedModel")==to.S("ServedModel");
    }
}
