using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Preserve conflicts even if the terminal diplomatic fact is known.
    // A perfectly reproduced historical line cannot clear a source mismatch.
    static string TreatyDisposition(string state,int issues)=>
        state=="Match" && issues!=0?"MessageWithConflicts":state;

    static bool WakeTreaty(J call,J tool)=>call.S("PhaseKind")=="WakeUp" && tool.S("ToolName")=="diplomacy" &&
        tool.B("Succeeded") && tool.I("OrderRows")==1 && tool.I("VerifiedActions")==1 &&
        Parse(tool.S("ArgumentsJson")).S("action")=="SignTreaty";

    static string? TreatyExitText(ActionWitness w,int peer,J proof)
    {
        if(!AllianceOffer(w,peer))return null;
        var m=w.Before.P("Meta");var n=w.After.P("Meta");
        var a=Peer(w.Before,w.Seat,peer);var b=Peer(w.After,w.Seat,peer);
        if(m.S("GameId")=="" || m.S("LoadId")=="" || m.S("GameId")!=n.S("GameId") || m.S("LoadId")!=n.S("LoadId") ||
            m.I("SandboxFrame")<0 || m.I("SandboxFrame")>=w.Frame || n.I("SandboxFrame")!=w.Frame ||
            m.I("SandboxFrame")!=proof.I("InputFrame") || w.Frame!=proof.I("ReturnedFrame") ||
            proof.I("Schema")!=1 || m.P("SeatObservationSequence").D() is not decimal anchor || anchor<=0 ||
            n.P("SeatObservationSequence").D() is not decimal next || next<=anchor ||
            proof.P("InputObservation").D()!=anchor || proof.P("ReturnedObservation").D()!=next ||
            Stamp(m,"CapturedAtUtc") is not {} from || Stamp(n,"CapturedAtUtc") is not {} to || from>=to ||
            Stamp(proof,"InputCapturedAtUtc")!=from || Stamp(proof,"ReturnedCapturedAtUtc")!=to ||
            new[]{m,n}.Any(x=>x.I("Turn")!=w.T || x.I("EmpireIndex")!=w.Seat || x.P("WorldSeed").Known() ||
                !x.B("IsAlive") || x.S("BridgeVersion")!="0.6.20") ||
            a.At("Conflict.EffectiveState").Value()!="Peace" || b.At("Conflict.EffectiveState").Value()!="Alliance" ||
            a.At("Conflict.Treaty.Status").Value()!="Proposed" || a.At("Conflict.Treaty.TurnProposed").D() is not >0 ||
            a.List("AvailableActions").Where(x=>x.S("Action")=="SignTreaty").Take(2).ToArray() is not [var option] ||
            !option.B("IsAvailable") || !option.B("CanAfford") || option.S("DestinationState")!="Alliance" ||
            option.S("FailureFlags") is not ("None" or ""))return null;
        return $"[Earlier agreement result T{w.T} E{w.Seat} F{w.Frame}] SignTreaty with E{peer} confirmed. "+
            "State Peace -> Alliance. Historical only. Check the current relationship before acting.";
    }
    // Keep FeedbackInRequest unchanged. A verified later history line
    // cannot supply a same-phase tool message that never existed.
    bool TryTreatyExit(Outcome x)
    {
        if(x.Tool!="diplomacy" || x.Action!="diplomatic_action" ||
            x.Returned is not ("NoFollowingRequest" or "Pending") ||
            !directTargets.Any(pair=>ReferenceEquals(pair.Order,x) &&
                pair.Evidence is {State:"Match",Evidence:"AllianceAndFourLevelsOnBothSides"}))return false;
        var call=calls.Single(v=>v.I("CallSequence")==x.Sequence);
        return tools.Any(t=>t.I("ProviderCallSequence")==x.Sequence && WakeTreaty(call,t));
    }

    static bool LastWakeSignature(J call,J tool)=>call.S("PhaseKind")=="WakeUp" && tool.S("ToolName")=="diplomacy" &&
        tool.B("Succeeded") && tool.I("OrderRows")==1 && tool.I("VerifiedActions")==1 &&
        Parse(tool.S("ArgumentsJson")).S("action")=="SignAgreement";

    static string? SignedLevelText(J before,J after,J p,int turn,int seat,int peer,int frame)
    {
        var first=Peer(before,seat,peer);var last=Peer(after,seat,peer);
        var a=first.P("PendingAgreementProposition");
        string kind=a.S("Category"),initial=first.P("CurrentLevels").S(kind),final=last.P("CurrentLevels").S(kind);
        bool Code(string s)=>s.Length is >0 and <=70 && char.IsAsciiLetter(s[0]) &&
            s is not ("Unknown" or "None" or "Count") && s.All(c=>char.IsAsciiLetterOrDigit(c) || c=='_');
        if(turn<1 || seat<0 || peer<0 || frame<0 || seat==peer || !first.B("IsFullyKnown") || !last.B("IsFullyKnown") ||
            !first.B("OtherIsAlive") || !last.B("OtherIsAlive") || p.S("action")!="SignAgreement" ||
            p.S("otherEmpireIndex")!=peer.ToString() || p.S("review").Length!=64 || p.S("review")!=TermReview(a,true,seat,peer) ||
            p.S("review")!=TermReview(first.At("Conflict.Agreement"),true,seat,peer) ||
            first.S("DiplomaticState") is not ("Peace" or "Alliance") || last.S("DiplomaticState")!=first.S("DiplomaticState") ||
            first.At("Conflict.EffectiveState").Value()!=first.S("DiplomaticState") ||
            last.At("Conflict.EffectiveState").Value()!=last.S("DiplomaticState") ||
            a.I("TurnProposed")<1 || a.I("TurnProposed")>turn || a.P("TurnRefused").D()>=0 ||
            kind is not ("Military" or "Economical" or "Cultural" or "Information") ||
            !Code(initial) || !Code(final) || initial==final || first.P("NextLevels").S(kind)!=final ||
            last.P("PendingAgreementProposition").ValueKind!=JsonValueKind.Null || last.At("Conflict.Agreement").ValueKind!=JsonValueKind.Null ||
            first.List("AvailableActions").Where(x=>x.S("Action")=="SignAgreement").ToArray() is not [var option] ||
            !option.B("IsAvailable") || !option.B("CanAfford") || option.S("FailureFlags") is not ("None" or "") ||
            option.S("DestinationState")!=last.S("DiplomaticState"))return null;
        string[] keys=["Military","Economical","Cultural","Information"];
        string[] Read(J j)=>keys.Select(k=>j.P("CurrentLevels").S(k)).ToArray();
        bool Same(string text,string[] expected){
            if(text.Length>640 || text.Any(char.IsControl))return false;
            if(text.Length>=2 && text.StartsWith('\'') && text.EndsWith('\''))text=text[1..^1];
            var parts=text.Split(',',StringSplitOptions.TrimEntries);
            return parts.Length==4 && expected.All(Code) && expected.Distinct().Count()==4 && expected.Order().SequenceEqual(parts.Order());
        }
        if(!Same(first.S("ActiveAgreements"),Read(first)) || !Same(last.S("ActiveAgreements"),Read(last)) ||
            !Same(option.S("DestinationAgreements"),Read(last)) ||
            keys.Any(k=>k!=kind && first.P("CurrentLevels").S(k)!=last.P("CurrentLevels").S(k)))return null;
        return $"[Earlier agreement result T{turn} E{seat} F{frame}] SignAgreement with E{peer} confirmed. "+
            $"{kind} level {initial} -> {final}. Historical only. Check the current agreement before acting.";
    }

    static string VerifySignedLevel(J tool,J receiver,string expected,string prompt)
    {
        string receipt=tool.S("ReceiptId");
        int seat=tool.I("EmpireIndex"),turn=tool.I("Turn");
        if(!Guid.TryParseExact(receipt,"N",out var gid) || gid==Guid.Empty || seat<0 || turn<1 ||
            tool.I("ProviderCallSequence")<=0 || receiver.I("CallSequence")<=tool.I("ProviderCallSequence") ||
            receiver.I("EmpireIndex")!=seat || receiver.I("Turn")<turn || receiver.I("Turn")>(long)turn+1)return "WrongReceiver";
        const string prefix="[Earlier agreement result ";
        var ids=receiver.List("PreviousAgreementReceiptIds").Select(x=>x.Value()).ToArray();
        var lines=prompt.TrimEnd().Split('\n').Select(x=>x.TrimEnd('\r')).Where(x=>x.Length>0).ToArray();
        var found=lines.Where(x=>x.StartsWith(prefix,StringComparison.Ordinal)).ToArray();
        if(ids.Length==0 && found.Length==0)return "NotReported";
        int bound=Array.IndexOf(ids,receipt);
        int end=lines.Length;
        if(end>0 && lines[^1].StartsWith("[Earlier battle result ",StringComparison.Ordinal))end--;
        return bound>=0 && ids.Length is >0 and <=12 && ids.Distinct().Count()==ids.Length &&
            ids.All(i=>Guid.TryParseExact(i,"N",out var id) && id!=Guid.Empty && !prompt.Contains(i,StringComparison.Ordinal)) &&
            found.Length==ids.Length && found.Distinct().Count()==found.Length && found[bound]==expected &&
            end>=ids.Length && lines[(end-ids.Length)..end].SequenceEqual(found)?"Match":"Mismatch";
    }

    void CheckSigningExit(Outcome x,J c,J next)
    {
        int t=x.Turn,e=x.Seat;
        string? text=null;string status="UnboundOrder";
        bool treaty=x.Returned!="WakeBoundary";
        var batch=tools.Where(v=>v.I("ProviderCallSequence")==x.Sequence && (treaty?WakeTreaty(c,v):LastWakeSignature(c,v))).ToArray();
        foreach(var candidate in batch){
            string id=candidate.S("ReceiptId");
            if(orders.Where(v=>v.S("ReceiptId")==id).ToArray() is not [var order] ||
                !byAction.TryGetValue((t,e,order.S("ActionId")),out var refs) || refs is not [var target] || !ReferenceEquals(target,x))continue;
            var proof=candidate.P("Delivery");var observation=candidate.P("Observation");
            if(id=="" || tools.Count(v=>v.S("ReceiptId")==id)!=1 || order.S("OrderType")!="OrderDiplomaticAction" ||
                order.I("EmpireIndex")!=e || order.I("Turn")!=t || order.I("SubPhaseIndex")!=c.I("SubPhaseIndex") ||
                order.S("ToolCallId")!=candidate.S("ToolCallId") || x.Action!="diplomatic_action" ||
                x.Acknowledged!="Match" || x.State!="Match" || (!treaty && x.Issues!=0) || proof.I("ReturnedFrame")!=x.Frame ||
                proof.I("InputFrame")!=x.InputFrame || observation.S("GameId")!=game || observation.S("LoadId")!=load ||
                observation.I("EmpireIndex")!=e || observation.I("Turn")!=t || observation.I("ReturnedFrame")!=x.Frame ||
                observation.I("InputFrame")!=x.InputFrame || observation.List("ActionIds").ToArray() is not [var action] ||
                action.Value()!=order.S("ActionId"))break;
            J Read(string stage,int frame){
                var records=views.Where(v=>v.I("Turn")==t && v.I("Seat")==e && v.S("ActionId")==order.S("ActionId") &&
                    v.I("SandboxFrame")==frame && v.S("Stage")==stage && v.S("ActionType")==x.Action && v.S("ToolName")==x.Tool).ToArray();
                if(records is not [var row])return default;
                return DecodeVerifiedView(row.S("RelativePath"),t,e,frame,row.S("Sha256"),false);
            }
            var start=Read("pre_action",x.InputFrame);var finish=Read("post_settle",x.Frame);
            var index=start.At("Meta.SeatObservationSequence").D();var seen=finish.At("Meta.SeatObservationSequence").D();
            if(!(index>0 && seen>index) || index!=proof.P("InputObservation").D() || seen!=proof.P("ReturnedObservation").D())break;
            var arg=Parse(candidate.S("ArgumentsJson"));int peer=arg.I("empireId");
            text=treaty?TreatyExitText(new(t,e,c.I("SubPhaseIndex"),x.Round,x.Frame,x.Action,order.S("OrderType"),
                order.P("Parameters"),arg,start,finish,"",null),peer,proof):
                SignedLevelText(start,finish,order.P("Parameters"),t,e,peer,x.Frame);
            if(text==null)break;
            if(!next.Known())status=live?"Pending":"TerminalHorizon";
            else if(next.I("Turn")==t && next.I("SubPhaseIndex")<=c.I("SubPhaseIndex"))status="WrongReceiver";
            else {
                var prompt=Request(next).List("messages").FirstOrDefault(m=>m.S("role")=="user").S("content");
                status=VerifySignedLevel(candidate,next,text,prompt);
                if(status=="Match" && calls.Where(Valid).SelectMany(k=>k.List("PreviousAgreementReceiptIds"))
                    .Count(i=>i.Value()==id)!=1)status="Ambiguous";
            }
            break;
        }
        if(treaty)status=TreatyDisposition(status,x.Issues);
        if(status=="Match")wakeDeliveries.Add(x);
        CheckValue("WakeReceipt",t,e,x.Round,x.Frame,treaty?"SignTreaty":"SignAgreement","exact",status=="Match"?"exact":"",status);
        handoffChecks.Add(new{Turn=t,Seat=e,Call=x.Sequence,x.Frame,NextCall=next.Known()?(int?)next.I("CallSequence"):null,
            NextTurn=next.Known()?(int?)next.I("Turn"):null,Expected=text,Status=status,FrameConflicts=x.Issues,Awarded=status=="Match"});
    }
}
