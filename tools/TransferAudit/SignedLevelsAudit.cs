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

    // A bare tool can vouch only for itself. Multi-line delivery must be
    // checked as a complete block in the order of the provider's tool calls.
    static string VerifySignedLevel(J tool,J receiver,string expected,string prompt)=>
        VerifySigningBlock(tool,receiver,prompt,[(tool.S("ReceiptId"),expected)],null,null);

    static readonly string[] SigningHeaders=["[Earlier queue result","[Earlier agreement result","[Earlier battle result"];
    static string VerifySigningBlock(J tool,J receiver,string prompt,(string Id,string Text)[] block,
        string? queue,string? battle)
    {
        int seat=tool.I("EmpireIndex"),turn=tool.I("Turn");
        if(!QueueReceiptKey(tool.S("ReceiptId")) || seat<0 || turn<1 ||
            tool.I("ProviderCallSequence")<=0 || receiver.I("CallSequence")<=tool.I("ProviderCallSequence") ||
            receiver.I("EmpireIndex")!=seat || receiver.I("Turn")<turn || receiver.I("Turn")>(long)turn+1)return "WrongReceiver";
        var tags=receiver.P("PreviousAgreementReceiptIds");
        var ids=receiver.List("PreviousAgreementReceiptIds").ToArray();
        int Count(string marker){
            int count=0;
            for(int i=0;(i=prompt.IndexOf(marker,i,StringComparison.OrdinalIgnoreCase))>=0;i+=marker.Length)count++;
            return count;
        }
        if(ids.Length==0 && (!tags.Known() || tags.ValueKind==JsonValueKind.Array) && Count(SigningHeaders[1])==0)
            return "NotReported";
        if(block.Length is <1 or >12 || ids.Length!=block.Length || ids.Any(i=>i.ValueKind!=JsonValueKind.String) ||
            !ids.Select(i=>i.Value()).SequenceEqual(block.Select(x=>x.Id),StringComparer.Ordinal) ||
            block.Count(x=>x.Id==tool.S("ReceiptId"))!=1 ||
            block.Select(x=>x.Text).Distinct(StringComparer.Ordinal).Count()!=block.Length ||
            Count(SigningHeaders[1])!=block.Length)return "Mismatch";
        var used=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool Private(string id)=>id.Length==32 && QueueReceiptKey(id) && used.Add(id) &&
            !prompt.Contains(id,StringComparison.OrdinalIgnoreCase);
        bool Other(string key,int kind,string? line)=>line==null
            ? !receiver.P(key).Known() && Count(SigningHeaders[kind])==0
            : Private(receiver.S(key)) && Count(SigningHeaders[kind])==1 &&
              line.StartsWith(SigningHeaders[kind]+" ",StringComparison.Ordinal);
        if(block.Any(x=>!Private(x.Id) || !x.Text.StartsWith(SigningHeaders[1]+" ",StringComparison.Ordinal)) ||
            !Other("PreviousQueueReceiptId",0,queue) || !Other("PreviousRoundReceiptId",2,battle))return "Mismatch";
        // Historic envelopes use both LF and CRLF and may have blank separators.
        var lines=prompt.TrimEnd('\r','\n').Split('\n').Select(x=>x.TrimEnd('\r')).Where(x=>x.Length>0).ToArray();
        var tail=new List<string>();
        if(queue!=null)tail.Add(queue);
        tail.AddRange(block.Select(x=>x.Text));
        if(battle!=null)tail.Add(battle);
        return lines.Length>=tail.Count && lines[^tail.Count..].SequenceEqual(tail)?"Match":"Mismatch";
    }

    // Keep only the small receipt and outcome records, never a decoded player view.
    sealed record SigningItem(J Tool,Outcome Order,string Text,string BeforeHash,string AfterHash);
    sealed record SigningGroup(SigningItem[] Items,bool Ordered);
    readonly Dictionary<int,SigningGroup> signingGroups=[];

    J SigningView(Outcome x,string action,string stage,int frame,Func<string,int,int,int,string,bool,J> read,out string sha)
    {
        var rows=views.Where(v=>v.I("Turn")==x.Turn && v.I("Seat")==x.Seat && v.S("ActionId")==action &&
            v.S("Stage")==stage && v.S("ActionType")==x.Action && v.S("ToolName")==x.Tool).Take(2).ToArray();
        sha="";
        if(rows is not [var row] || row.I("SandboxFrame")!=frame)return default;
        sha=row.S("Sha256");
        return read(row.S("RelativePath"),x.Turn,x.Seat,frame,sha,false);
    }

    bool SigningOrigin(J tool,out J order,out Outcome result)
    {
        order=default;result=null!;
        string id=tool.S("ReceiptId");
        int turn=tool.I("Turn"),seat=tool.I("EmpireIndex");
        if(!QueueReceiptKey(id) || tools.Count(v=>v.S("ReceiptId").Same(id))!=1 ||
            orders.Where(v=>v.S("ReceiptId").Same(id)).Take(2).ToArray() is not [var row] || row.S("ReceiptId")!=id ||
            row.I("Turn")!=turn || row.I("EmpireIndex")!=seat || row.I("Round")!=tool.I("Round") ||
            row.S("ToolCallId")!=tool.S("ToolCallId") || string.IsNullOrWhiteSpace(row.S("ActionId")) ||
            !byAction.TryGetValue((turn,seat,row.S("ActionId")),out var results) || results is not [var x] ||
            x.Turn!=turn || x.Seat!=seat || x.Round!=tool.I("Round") || x.Sequence!=tool.I("ProviderCallSequence") ||
            x.Tool!=tool.S("ToolName") || x.Action!=row.S("ActionType") || x.Ordinal!=0 ||
            x.Acknowledged!="Match" || x.State!="Match" || x.InputFrame<0 || x.Frame<=x.InputFrame)return false;
        order=row;result=x;
        return true;
    }

    SigningItem? ReadSigning(J c,J tool,bool treaty,bool multiple,Func<string,int,int,int,string,bool,J> read)
    {
        if(!SigningOrigin(tool,out var order,out var x) || order.S("ActionId")!=tool.S("ToolCallId") ||
            !SuccessfulOrder(order) || order.S("Outcome")!="Applied" ||
            x.Action!="diplomatic_action" || order.S("OrderType")!="OrderDiplomaticAction" ||
            order.I("SubPhaseIndex")!=c.I("SubPhaseIndex") || tool.B("PendingVerification") || tool.S("ErrorCode")!="" ||
            (treaty ? !TryTreatyExit(x) : x.Returned!="WakeBoundary" || x.Issues!=0))return null;
        int t=x.Turn,e=x.Seat;
        var proof=tool.P("Delivery");var obs=tool.P("Observation");
        if(proof.I("InputFrame")!=x.InputFrame || proof.I("ReturnedFrame")!=x.Frame ||
            obs.S("GameId")!=game || obs.S("LoadId")!=load || obs.I("EmpireIndex")!=e || obs.I("Turn")!=t ||
            obs.I("ReturnedFrame")!=x.Frame || obs.I("InputFrame")!=x.InputFrame ||
            obs.List("ActionIds").ToArray() is not [var action] || action.Value()!=order.S("ActionId"))return null;
        var before=SigningView(x,action.Value(),"pre_action",x.InputFrame,read,out var pre);
        var after=SigningView(x,action.Value(),"post_settle",x.Frame,read,out var post);
        var m=before.P("Meta");var n=after.P("Meta");
        if(!QueueObservation(m.P("SeatObservationSequence"),out var input) ||
            !QueueObservation(n.P("SeatObservationSequence"),out var end) || end<=input ||
            input!=proof.P("InputObservation").D() || end!=proof.P("ReturnedObservation").D())return null;
        // Keep the single-result clock contract. A sequence needs a physical
        // clock at each endpoint before two consecutive readings can be linked.
        if(multiple && (proof.I("Schema")!=1 || Stamp(m,"CapturedAtUtc") is not {} from ||
            Stamp(n,"CapturedAtUtc") is not {} to || to<=from || Stamp(proof,"InputCapturedAtUtc")!=from ||
            Stamp(proof,"ReturnedCapturedAtUtc")!=to))return null;
        var arg=Parse(tool.S("ArgumentsJson"));int peer=arg.I("empireId");
        if(!UniqueKeys(arg))return null;
        string? text=treaty?TreatyExitText(new(t,e,c.I("SubPhaseIndex"),x.Round,x.Frame,x.Action,order.S("OrderType"),
            order.P("Parameters"),arg,before,after,"",null),peer,proof):
            SignedLevelText(before,after,order.P("Parameters"),t,e,peer,x.Frame);
        return text==null?null:new(tool,x,text,pre,post);
    }

    static bool FollowsSigning(SigningItem left,SigningItem right)
    {
        var prior=left.Tool.P("Delivery");var next=right.Tool.P("Delivery");
        int f=prior.I("ReturnedFrame"),g=next.I("InputFrame");
        if(!QueueObservation(prior.P("ReturnedObservation"),out var a) ||
            !QueueObservation(next.P("InputObservation"),out var b) ||
            Stamp(prior,"ReturnedCapturedAtUtc") is not {} p || Stamp(next,"InputCapturedAtUtc") is not {} q)return false;
        // A second capture in the same frame can be newer. A reused
        // observation, however, has exactly one authenticated payload.
        return b==a?f==g && p==q && left.AfterHash.Same(right.BeforeHash):b>a && g>=f && q>p;
    }

    SigningGroup ReadSigningGroup(J c,Func<string,int,int,int,string,bool,J> read)
    {
        int seq=c.I("CallSequence");
        var batch=tools.Where(v=>v.I("ProviderCallSequence")==seq).ToArray();
        var hashes=c.List("ReturnedToolDigests").Select(x=>x.Value()).ToArray();
        // Only an alliance uses this channel. An independently proven peace signature
        // is handled by the separate peace audit and cannot supply an agreement row.
        bool Peace(J v)=>SigningOrigin(v,out _,out var x) && directTargets.Any(p=>ReferenceEquals(p.Order,x) &&
            p.Evidence is {State:"Match",Evidence:"IncomingEndWarSignedAndPeaceOnBothSides"});
        var signed=batch.Where(v=>LastWakeSignature(c,v) || WakeTreaty(c,v) && !Peace(v)).ToArray();
        bool ordered=transitProviders.Contains(seq) && OneToOne(batch,hashes) &&
            signed.Length is >0 and <=12 && batch.All(v=>v.I("Turn")==c.I("Turn") &&
            v.I("EmpireIndex")==c.I("EmpireIndex") && v.I("Round")==c.I("Round"));
        // Only mutations are sequential. Parallel reads need not be filed in provider order.
        // Do not sort by empire, agreement category, receipt ID or per-tool action ordinal.
        var items=new List<SigningItem>();
        int last=-1;
        foreach(var v in signed){
            string hash=ToolDigest(v.S("ToolCallId"),v.S("ToolName"),v.S("ArgumentsJson"));
            int index=Array.FindIndex(hashes,s=>s.Same(hash));
            if(index<=last)ordered=false;
            last=index;
            if(ReadSigning(c,v,WakeTreaty(c,v),signed.Length>1,read) is not {} item){ordered=false;continue;}
            if(items.Count>0 && !FollowsSigning(items[^1],item))ordered=false;
            items.Add(item);
        }
        return new(items.ToArray(),ordered);
    }

    // These two channels have independent audits. Rebuild their text here
    // only to delimit the agreement block. Never credit a companion here.
    string? SigningQueue(J next,string id)
    {
        if(!QueueReceiptKey(id) || tools.Where(v=>v.S("ReceiptId")==id).Take(2).ToArray() is not [var tool] ||
            !QueueWakeReceiver(tool,next) || !SigningOrigin(tool,out var row,out var x) ||
            x.Tool!="city_queue" || x.Returned!="LastBatch" ||
            calls.Where(c=>c.I("CallSequence")==x.Sequence).ToArray() is not [var src])return null;
        var batch=tools.Where(v=>v.I("ProviderCallSequence")==x.Sequence).ToArray();
        if(!SuccessfulOrder(row) || !QueueWakeScope(src,batch,tool,row,x.InputFrame,x.Frame,game,load,x.Action=="reorder_construction"))return null;
        string edit=FinalEdits(tool,[row],x.Frame);
        return edit==""?null:QueueWakeText(x.Turn,x.Seat,x.Frame,edit);
    }

    string? SigningBattle(J c,string id,Func<string,int,int,int,string,bool,J> read)
    {
        if(!QueueReceiptKey(id) || tools.Where(v=>v.S("ReceiptId")==id).Take(2).ToArray() is not [var tool] ||
            !SigningOrigin(tool,out var row,out var x) || x.Sequence!=c.I("CallSequence") || !LastWakeAction(c,tool) ||
            !SuccessfulOrder(row) || row.S("OrderType")!="OrderBattleEndRound" || row.I("SubPhaseIndex")!=c.I("SubPhaseIndex") ||
            x.Returned!="WakeBoundary" || tool.At("Delivery.InputFrame").D()!=x.InputFrame ||
            tool.At("Delivery.ReturnedFrame").D()!=x.Frame)return null;
        var obs=tool.P("Observation");
        if(obs.S("GameId")!=game || obs.S("LoadId")!=load || obs.I("EmpireIndex")!=x.Seat || obs.I("Turn")!=x.Turn ||
            obs.I("InputFrame")!=x.InputFrame || obs.I("ReturnedFrame")!=x.Frame ||
            obs.List("ActionIds").ToArray() is not [var action] || action.Value()!=row.S("ActionId"))return null;
        string battle=row.P("Parameters").S("battleGuid");
        J Read(string stage,int frame){
            var view=SigningView(x,action.Value(),stage,frame,read,out _);
            return view.P("Military").List("ActiveBattles").Where(b=>b.P("BattleGuid").Value()==battle)
                .Take(2).ToArray() is [var match]?match:default;
        }
        return ExitText(Read("pre_action",x.InputFrame),Read("post_settle",x.Frame),x.Turn,x.Seat,x.Frame,battle);
    }

    static IEnumerable<string> SigningClaims(J c)=>c.List("PreviousAgreementReceiptIds").Select(v=>v.Value())
        .Append(c.S("PreviousQueueReceiptId")).Append(c.S("PreviousRoundReceiptId"));

    string SigningDelivery(SigningGroup group,SigningItem item,J c,J next,J request,Func<string,int,int,int,string,bool,J> read)
    {
        var messages=request.List("messages").ToArray();
        if(messages.Where(m=>m.S("role")=="user").ToArray() is not [var user] ||
            user.P("content").ValueKind!=JsonValueKind.String)return "Mismatch";
        var block=group.Items.Select(x=>(Id:x.Tool.S("ReceiptId"),Text:x.Text)).ToArray();
        string? queue=SigningQueue(next,next.S("PreviousQueueReceiptId"));
        string? battle=SigningBattle(c,next.S("PreviousRoundReceiptId"),read);
        string status=VerifySigningBlock(item.Tool,next,user.S("content"),block,queue,battle);
        if(status!="Match")return status;
        int seq=c.I("CallSequence"),to=next.I("CallSequence");
        if(!group.Ordered || !transitProviders.Contains(to) || next.I("Round")!=1 ||
            calls.Any(k=>k.I("EmpireIndex")==item.Order.Seat && k.I("CallSequence")>seq && k.I("CallSequence")<to) ||
            messages.Any(m=>m.S("role")!="user" && SigningHeaders.Any(h=>m.S("content").Contains(h,StringComparison.OrdinalIgnoreCase))))
            return "Mismatch";
        var ids=SigningClaims(next).Where(s=>s.Length>0).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if(calls.SelectMany(SigningClaims).Count(ids.Contains)!=ids.Count)return "Ambiguous";
        return messages.Any(m=>m.S("role")!="user" && ids.Any(id=>m.S("content").Contains(id,StringComparison.OrdinalIgnoreCase)))
            ?"Mismatch":"Match";
    }

    void CheckSigningExit(Outcome x,J c,J next)=>CheckSigningHistory(x,c,next,Request,DecodeVerifiedView);

    void CheckSigningHistory(Outcome x,J c,J next,Func<J,J> request,Func<string,int,int,int,string,bool,J> read)
    {
        int t=x.Turn,e=x.Seat;
        string? text=null;string status="UnboundOrder";
        bool treaty=x.Returned!="WakeBoundary";
        if(!signingGroups.TryGetValue(x.Sequence,out var group))
            signingGroups[x.Sequence]=group=ReadSigningGroup(c,read);
        if(group.Items.Where(v=>ReferenceEquals(v.Order,x)).ToArray() is [var item]){
            text=item.Text;
            if(!next.Known())status=live?"Pending":"TerminalHorizon";
            else if(next.I("Turn")==t && next.I("SubPhaseIndex")<=c.I("SubPhaseIndex"))status="WrongReceiver";
            else status=SigningDelivery(group,item,c,next,request(next),read);
        }
        if(treaty)status=TreatyDisposition(status,x.Issues);
        if(status=="Match")wakeDeliveries.Add(x);
        CheckValue("WakeReceipt",t,e,x.Round,x.Frame,treaty?"SignTreaty":"SignAgreement","exact",status=="Match"?"exact":"",status);
        handoffChecks.Add(new{Turn=t,Seat=e,Call=x.Sequence,x.Frame,NextCall=next.Known()?(int?)next.I("CallSequence"):null,
            NextTurn=next.Known()?(int?)next.I("Turn"):null,Expected=text,Status=status,FrameConflicts=x.Issues,Awarded=status=="Match"});
    }
}
