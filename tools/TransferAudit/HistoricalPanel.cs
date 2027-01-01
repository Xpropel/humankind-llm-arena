using System.Text.Json;
using System.Text.RegularExpressions;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // An expired panel is never a fresh delivery. For historical diagnosis only,
    // undo the three fixed host phrases, re-hash, then repeat the transformation.
    static bool HistoricalPanel(J proof,string wire,int turn,int seat,int response,int current,out string original,bool endOffered=false)
    {
        original="";
        int start=proof.I("InputFrame");
        if(proof.I("Schema")!=1 || turn<=0 || seat<0 || response<=0 || start<0 || current<=start ||
            proof.I("ReturnedFrame")!=start || proof.P("InputObservation").D() is not >0 ||
            proof.P("InputObservation").D()!=proof.P("ReturnedObservation").D() ||
            proof.I("BodyChars")<=0 || wire.Length>1000000)return false;
        string oldTag=$"[Player view T{turn} E{seat} F{start}]";
        string head=$"[Superseded T{turn} E{seat} F{start}. Historical observation only. "+
            $"Use the current controls at F{current}, or refresh before acting.]";
        if(!wire.StartsWith(head+"\n",StringComparison.Ordinal))return false;
        int cut=wire.LastIndexOf($"\n\n[T{turn} E{seat} turn response {response}/",StringComparison.Ordinal);
        if(cut<=head.Length || wire.Length-cut>600)return false;
        string footer=wire[cut..];
        string count=Match(footer,@"turn response \d+/(\d+)\]");
        if(!int.TryParse(count,out int budget) || budget<response)return false;
        string tick=$"\n\n[T{turn} E{seat} turn response {response}/{budget}] {budget-response+1} response(s) left including this one.";
        string expired=$" Tactical instructions from frames before T{turn} E{seat} F{current} have expired. Check current controls before acting.";
        string hint=$"\nAt T{turn} E{seat} F{current}, no tactical input is due from you. Continue other actions if needed. "+
            "If finished, use end_turn(summary=\"...\") last with your own nonempty summary. This records your intent. "+
            "The game can ask you for further decisions this turn.";
        if(footer!=tick+expired && (!endOffered || footer!=tick+expired+hint && footer!=tick+hint))return false;
        return ReverseOldPanel(proof,wire[..cut],turn,seat,response,current,out original);
    }
    static bool ReverseOldPanel(J proof,string wire,int turn,int seat,int response,int current,out string original)
    {
        original="";
        int start=proof.I("InputFrame");
        if(proof.I("Schema")!=1 || turn<=0 || seat<0 || response<=0 || start<0 || current<=start ||
            proof.I("ReturnedFrame")!=start || proof.P("InputObservation").D() is not >0 ||
            proof.P("InputObservation").D()!=proof.P("ReturnedObservation").D() ||
            proof.I("BodyChars")<=0 || wire.Length>1000000)return false;
        string oldTag=$"[Player view T{turn} E{seat} F{start}]";
        string head=$"[Superseded T{turn} E{seat} F{start}. Historical observation only. "+
            $"Use the current controls at F{current}, or refresh before acting.]";
        if(!wire.StartsWith(head+"\n",StringComparison.Ordinal))return false;
        (string old,string now)[] terms=[
            ("No current unit input for this seat. Wait for your own phase before using :unit or tactical orders.","[Previous phase]"),
            ("No `battle_command` available (","Previous battle command status ("),
            ("You can end this side's round directly with","Previous round control was")];
        string delivered=wire[head.Length..];
        if(delivered.Contains("[Player view T") || delivered.Contains("[Superseded T"))return false;
        string restored=delivered;
        foreach(var pair in terms)restored=restored.Replace(pair.now,pair.old,StringComparison.Ordinal);
        string first=oldTag+restored;
        if(first.Length!=proof.I("BodyChars") || VerifiedBody(proof,first)==null)return false;
        foreach(var pair in terms)restored=restored.Replace(pair.old,pair.now,StringComparison.Ordinal);
        if(restored!=delivered)return false;
        original=first;
        return true;
    }
    // The response clock is appended once, to the final tool of the whole
    // completion. Earlier panels have no footer of their own. They still have
    // to pass the original digest and reversible substitutions independently.
    static bool SharedHistoryClock(J receipt,string wire,int t,int e,int r,int current,string phase,bool afterWait=false,ulong deployment=0)
    {
        if(r<2 || current<0 || phase is not ("WakeUp" or "Interactive") ||
            receipt.P("ReturnedObservation").D() is not >0 || (!afterWait ? receipt.I("ReturnedFrame")!=current :
                phase!="Interactive" || receipt.I("InputFrame")<0 || receipt.I("InputFrame")!=receipt.I("ReturnedFrame") ||
                receipt.I("ReturnedFrame")>=current || receipt.P("InputObservation").D()!=receipt.P("ReturnedObservation").D()) ||
            VerifiedBody(receipt,wire) is not {} clean)return false;
        var extra=wire[clean.Length..];
        if(extra.Length>4096)return false;
        string prefix=$"\n\n[T{t} E{e} {(phase=="WakeUp"?"reply":"turn")} response ";
        int tick=extra.IndexOf(prefix,StringComparison.Ordinal);
        if(tick<0 || tick!=extra.LastIndexOf(prefix,StringComparison.Ordinal))return false;
        if(afterWait){
            if(!Regex.IsMatch(extra[..tick],
                @"\A\n\[PassiveBattleWaitEnded: skipped [1-9][0-9]{0,4} unchanged poll\(s\) without spending PlayerRoundsPerTurn; visible state changed or control returned\.\]\z",
                RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1)))return false;
        }else if(tick>0 && !Regex.IsMatch(extra[..tick],
            @"\A(?:\n\[Dynamic Palette Update — [^\r\n]+\])+\z",
            RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1)))return false;
        string text=extra[(tick+prefix.Length)..];
        int cut=text.IndexOf(']');
        if(cut<0 || !text.StartsWith(r+"/",StringComparison.Ordinal) ||
           !int.TryParse(text[(r.ToString().Length+1)..cut],System.Globalization.NumberStyles.None,
              System.Globalization.CultureInfo.InvariantCulture,out int limit) || limit<r || limit>10000)return false;
        string head=$"{r}/{limit}] {limit-r+1} response(s) left including this one.";
        if(!text.StartsWith(head,StringComparison.Ordinal))return false;
        string tail=text[head.Length..];
        string proof=$" Tactical instructions from frames before T{t} E{e} F{current} have expired. Check current controls before acting.";
        if(afterWait && !tail.StartsWith(proof,StringComparison.Ordinal))return false;
        if(tail=="")return !afterWait && deployment==0;
        if(tail==proof)return deployment==0;
        if(tail.StartsWith(proof,StringComparison.Ordinal))tail=tail[proof.Length..];
        // Only use the time, seat, frame and identified pending decisions. This
        // validation never treats host reminders as facts in the panel itself.
        string position=$" Your observed decisions at frame {current}: ";
        if(!tail.StartsWith(position,StringComparison.Ordinal))return false;
        string rest=tail[position.Length..];
        int dot=rest.IndexOf('.');
        if(dot<=0)return false;
        string itemsText=rest[..dot],afterDot=rest[(dot+1)..];
        var battleIds=new List<ulong>();
        foreach(var item in itemsText.Split(", ",StringSplitOptions.None)){
            if(item.StartsWith("ActiveBattle ",StringComparison.Ordinal)){
                if(!ulong.TryParse(item["ActiveBattle ".Length..],System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture,out ulong bid) || bid==0 || battleIds.Contains(bid))return false;
                battleIds.Add(bid);
            }else if(!Regex.IsMatch(item,
                @"\A(?:DiplomaticProposal \d+:[A-Za-z]+:[A-Za-z]+|NarrativeEvent [1-9]\d*|OsmosisEvent [^\r\n,]+|EraTransition [^\r\n,]+)\z",
                RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1)))return false;
        }
        if(afterDot=="")return deployment==0 && battleIds.Count==0;
        if(battleIds.Count==0 || !afterDot.StartsWith("\n",StringComparison.Ordinal))return false;
        string manual=afterDot[1..];
        if(deployment!=0){
            if(!battleIds.Contains(deployment) || phase!="Interactive" || afterWait || tick!=0 || !extra.Contains(proof,StringComparison.Ordinal))return false;
            string deployed=$"Manual input for E{e} at T{t} F{current}. Instant resolution and AI delegation are disabled.\n"+
                $"battleId={deployment}, phase=Deployment. Inspect view_panel(tab=\"military\",targetId=\"battle:{deployment}\"). "+
                "Use end_deployment to finish this phase.";
            return manual==deployed;
        }
        return battleIds.Any(id=>{
            string control=$"Manual input for E{e} at T{t} F{current}. Instant resolution and AI delegation are disabled.\n"+
                $"battleId={id}, phase=ContenderRound. Inspect view_panel(tab=\"military\",targetId=\"battle:{id}\"). "+
                "Use end_round to finish this phase.";
            return manual==control || manual==control+" Your private notes do not close decisions or submit end_turn.";
        });
    }
    static DateTimeOffset? ExplicitOffsetStamp(J j,string name)=>j.P(name).ValueKind==JsonValueKind.String &&
        Regex.IsMatch(j.S(name),@"(?:Z|[+-]\d{2}:\d{2})\z",RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1)) &&
        j.P(name).TryGetDateTimeOffset(out var value) && value!=default ? value : null;
    static bool ReadOnlyCompanionTool(string name)=>
        name is "map_city" or "map_route" or "map_hex" or "view_panel" or "map_atlas" or "read_manual" or "inspect_definition";
    static bool MutatingPeer(J k){
        var d=k.P("Delivery");
        return k.I("OrderRows")>0 && k.I("VerifiedActions")>0 &&
            d.I("ReturnedFrame")>d.I("InputFrame") && d.P("ReturnedObservation").D()>d.P("InputObservation").D();
    }
    static bool ReadOnlyPeer(J k){
        var d=k.P("Delivery");
        return k.I("OrderRows")==0 && k.I("VerifiedActions")==0 &&
            (ReadOnlyCompanionTool(k.S("ToolName")) || k.S("ToolName")=="battle_preview") &&
            d.I("ReturnedFrame")==d.I("InputFrame") && d.P("ReturnedObservation").D()==d.P("InputObservation").D();
    }
    static bool RejectedOrderPeer(J k){
        var d=k.P("Delivery");
        return !k.B("Succeeded") && k.S("ErrorCode")!="" && k.I("VerifiedActions")==0 &&
            k.I("OrderRows") is 0 or 1 && d.I("ReturnedFrame")>=d.I("InputFrame") &&
            d.P("ReturnedObservation").D()>=d.P("InputObservation").D();
    }
    static bool CompanionPanelCore(J tool,string wire,J[] sent,J resumed,J first,J next,J request,int current,out string restored,out bool waited)
    {
        restored="";waited=false;
        if(sent.Length<2 || first.S("PhaseKind")!=next.S("PhaseKind") ||
           !OneToOne(sent,first.List("ReturnedToolDigests").Select(x=>x.Value()).ToArray()))return false;
        var batch=request.List("messages").Reverse().TakeWhile(m=>m.S("role")=="tool").Reverse().ToArray();
        int idx=Array.FindIndex(sent,s=>s.S("ToolCallId")==tool.S("ToolCallId"));
        if(batch.Length!=sent.Length || !batch.Select(m=>m.S("tool_call_id")).SequenceEqual(sent.Select(s=>s.S("ToolCallId"))) ||
           idx<0 || idx>=sent.Length-1)return false;
        var anchor=sent[^1];
        int t=tool.I("Turn"),e=tool.I("EmpireIndex"),r=tool.I("Round");
        var start=tool.P("Delivery");var stamp=anchor.P("Delivery");
        int sentFrame=stamp.I("ReturnedFrame");
        var dv=next.P("DecisionView");
        bool phaseOk=next.S("PhaseKind") is "Interactive" or "WakeUp";
        bool hasDv=dv.ValueKind==JsonValueKind.Object && dv.I("Schema")==1 && dv.I("Turn")==t && dv.I("Seat")==e &&
            dv.I("Frame")==sentFrame && dv.P("SeatObservation").D() is >0 &&
            dv.P("SeatObservation").D()==stamp.P("ReturnedObservation").D() &&
            ExplicitOffsetStamp(dv,"CapturedAtUtc") is {} dvAt && Stamp(stamp,"ReturnedCapturedAtUtc")==dvAt &&
            Stamp(resumed,"InputCapturedAtUtc") is {} resAt && resAt>dvAt;
        bool nullDvAfterMutation=dv.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined &&
            sent.Skip(idx+1).Any(MutatingPeer) &&
            Stamp(stamp,"ReturnedCapturedAtUtc") is {} stampAt &&
            Stamp(resumed,"InputCapturedAtUtc") is {} resAt2 && resAt2>stampAt;
        bool concurrentDecision=sentFrame>start.I("ReturnedFrame") && current>sentFrame && phaseOk &&
            resumed.I("InputFrame")==current && resumed.P("InputObservation").D()>stamp.P("ReturnedObservation").D() &&
            (hasDv || nullDvAfterMutation) &&
            !batch[^1].S("content").Contains("\n[PassiveBattleWaitEnded:",StringComparison.Ordinal);
        waited=!concurrentDecision && sentFrame<current;
        int clockFrame=concurrentDecision?sentFrame:current;
        if(waited){
            if(resumed.I("InputFrame")!=current || resumed.P("InputObservation").D() is not >0 ||
                resumed.P("InputObservation").D()<=stamp.P("ReturnedObservation").D() ||
                sent.Any(k=>k.I("OrderRows")!=0 || k.I("VerifiedActions")!=0 || !k.B("Succeeded") ||
                  k.S("ToolName") is not ("map_route" or "map_hex" or "view_panel" or "map_atlas" or "read_manual" or "inspect_definition") ||
                  k.At("Delivery.InputFrame").D()!=start.I("InputFrame") || k.At("Delivery.ReturnedFrame").D()!=start.I("InputFrame") ||
                  k.At("Delivery.InputObservation").D()!=start.P("InputObservation").D() ||
                  k.At("Delivery.ReturnedObservation").D()!=start.P("ReturnedObservation").D()))return false;
        }
        var prev=start;
        int lastMut=-1;
        for(int k=idx+1;k<sent.Length;k++){
            var peer=sent[k];var pd=peer.P("Delivery");
            decimal? inObs=pd.P("InputObservation").D(),prevOut=prev.P("ReturnedObservation").D();
            bool obsLinked=inObs==prevOut || (!waited && MutatingPeer(sent[k-1]) && ReadOnlyPeer(peer) && inObs==prevOut+1m);
            if((!peer.B("Succeeded") && (waited || !RejectedOrderPeer(peer))) ||
               peer.I("Turn")!=t || peer.I("EmpireIndex")!=e || peer.I("Round")!=r ||
               pd.I("InputFrame")!=prev.I("ReturnedFrame") || pd.I("ReturnedFrame")<pd.I("InputFrame") ||
               !obsLinked || pd.P("ReturnedObservation").D()<inObs)return false;
            if(MutatingPeer(peer))lastMut=k;
            prev=pd;
        }
        bool trailingAfterMut=!waited && lastMut>idx && lastMut<sent.Length-1 &&
            stamp.I("ReturnedFrame")==clockFrame &&
            Enumerable.Range(lastMut+1,sent.Length-lastMut-1).All(k=>
                (ReadOnlyPeer(sent[k]) || RejectedOrderPeer(sent[k])) &&
                sent[k].P("Delivery").I("ReturnedFrame")<=clockFrame);
        if(!waited && ((stamp.P("ReturnedObservation").D()<=stamp.P("InputObservation").D() && !trailingAfterMut) ||
               stamp.I("ReturnedFrame")<=start.I("ReturnedFrame") ||
               stamp.P("ReturnedObservation").D()<=start.P("ReturnedObservation").D()) ||
           !SharedHistoryClock(stamp,batch[^1].S("content"),t,e,r+1,clockFrame,next.S("PhaseKind"),waited))return false;
        // ToolDeliveryProof.Record hashes TrimEnd(). Earlier Windows panels,
        // unlike the last message, may still carry one renderer CRLF.
        if(wire.EndsWith("\r\n",StringComparison.Ordinal))wire=wire[..^2];
        return ReverseOldPanel(start,wire,t,e,r+1,clockFrame,out restored);
    }
    bool CompanionPanel(J tool,string wire,J first,J next,J request,int current,out string restored)
    {
        var sent=tools.Where(k=>k.I("ProviderCallSequence")==first.I("CallSequence")).ToArray();
        var resumed=tools.FirstOrDefault(x=>x.I("ProviderCallSequence")==next.I("CallSequence")).P("Delivery");
        bool exact=CompanionPanelCore(tool,wire,sent,resumed,first,next,request,current,out restored,out bool waited);
        if(waited && exact)CheckValue("HistoricalPassiveWait",tool.I("Turn"),tool.I("EmpireIndex"),tool.I("Round"),
            tool.P("Delivery").I("ReturnedFrame"),"VerifiedAt","F"+current,"F"+current);
        return exact;
    }
    const string ReportMenu="\n[Dynamic Palette Update — Newly Mounted Tool(s) Now Active in Your Function List for the Next Round: `acknowledge_report`]";
    static bool RestoreAfterWait(J proof,string text,int t,int seat,int r,int current,bool added,out string original)
    {
        original="";
        int stop=text.IndexOf("\n[PassiveBattleWaitEnded:",StringComparison.Ordinal);
        if(stop<0 || stop!=text.LastIndexOf("\n[PassiveBattleWaitEnded:",StringComparison.Ordinal))return false;
        string prefix=text[..stop];
        if(prefix.EndsWith(ReportMenu,StringComparison.Ordinal))
        {
            if(!added)return false;
            prefix=prefix[..^ReportMenu.Length];
        }
        if(!ReverseOldPanel(proof,prefix,t,seat,r,current,out var restored) ||
            !SharedHistoryClock(proof,restored+text[stop..],t,seat,r,current,"Interactive",true))return false;
        original=restored;
        return true;
    }
    bool FinalWaitPanel(J tool,string text,J first,J next,J request,J earliest,int current,out string historical)
    {
        historical="";
        int t=tool.I("Turn"),e=tool.I("EmpireIndex"),r=tool.I("Round");
        var proof=tool.P("Delivery");var resumed=earliest.P("Delivery");
        if(first.S("PhaseKind")!="Interactive" || next.S("PhaseKind")!="Interactive" ||
            proof.I("ReturnedFrame")>=current || resumed.I("InputFrame")!=current ||
            resumed.P("InputObservation").D() is not >0 ||
            resumed.P("InputObservation").D()<=proof.P("ReturnedObservation").D())return false;
        var sent=tools.Where(a=>a.I("ProviderCallSequence")==first.I("CallSequence")).ToArray();
        var batch=request.List("messages").Reverse().TakeWhile(m=>m.S("role")=="tool").Reverse().ToArray();
        if(sent.Length==0 || batch.Length!=sent.Length || !OneToOne(sent,first.List("ReturnedToolDigests").Select(x=>x.Value()).ToArray()) ||
            !batch.Select(m=>m.S("tool_call_id")).SequenceEqual(sent.Select(k=>k.S("ToolCallId"))) ||
            sent[^1].S("ToolCallId")!=tool.S("ToolCallId") || batch[^1].S("content")!=text ||
            sent.Any(k=>k.I("Turn")!=t || k.I("EmpireIndex")!=e || k.I("Round")!=r || k.I("OrderRows")!=0 ||
                k.I("VerifiedActions")!=0 || !k.B("Succeeded") ||
                k.S("ToolName") is not ("map_route" or "map_hex" or "view_panel" or "map_atlas" or "read_manual" or "inspect_definition") ||
                k.At("Delivery.InputFrame").D()!=proof.I("InputFrame") || k.At("Delivery.ReturnedFrame").D()!=proof.I("InputFrame") ||
                k.At("Delivery.InputObservation").D()!=proof.P("InputObservation").D() ||
                k.At("Delivery.ReturnedObservation").D()!=proof.P("ReturnedObservation").D()))return false;
        bool mounted=text.Contains(ReportMenu,StringComparison.Ordinal) &&
            !Request(first).List("tools").Any(z=>z.At("function.name").Value()=="acknowledge_report") &&
            request.List("tools").Count(z=>z.At("function.name").Value()=="acknowledge_report")==1;
        if(!RestoreAfterWait(proof,text,t,e,r+1,current,mounted,out historical))return false;
        CheckValue("HistoricalPassiveWait",t,e,r,proof.I("InputFrame"),"FinalAt","F"+current,"F"+current);
        return true;
    }
    bool CheckExpiredView(J tool,string text,J first,J next,J request,J[] cameAfter,J source=default)
    {
        bool isPreview=tool.S("ToolName")=="battle_preview" && !tool.B("Succeeded") &&
            tool.S("ErrorCode")=="BattlePreviewUnavailable" && tool.I("OrderRows")==0 && tool.I("VerifiedActions")==0;
        if(!isPreview && (tool.S("ToolName")!="view_panel" || !tool.B("Succeeded") ||
            Parse(tool.S("ArgumentsJson")).S("tab")!="military") || !next.Known())return false;
        int t=tool.I("Turn"),e=tool.I("EmpireIndex"),r=tool.I("Round");
        var p=tool.P("Delivery");
        var earliest=cameAfter.FirstOrDefault();
        int current=earliest.At("Delivery.InputFrame").ValueKind==JsonValueKind.Number ? earliest.P("Delivery").I("InputFrame"):-1;
        var menu=request.List("tools").Select(x=>x.At("function.name").Value()).ToHashSet(StringComparer.Ordinal);
        var hashes=next.List("ReturnedToolDigests").Select(x=>x.Value()).ToArray();
        // Phase is a provider-call field. The tool ledger joins through ProviderCallSequence.
        bool sameStream=first.I("CallSequence")==tool.I("ProviderCallSequence") && first.I("SubPhaseIndex")>=0 &&
            next.I("Turn")==t && next.I("EmpireIndex")==e && next.I("Round")==r+1 &&
            next.I("SubPhaseIndex")==first.I("SubPhaseIndex") && next.I("CallSequence")>first.I("CallSequence") &&
            earliest.I("ProviderCallSequence")==next.I("CallSequence") &&
            OneToOne(cameAfter,hashes) && Binds(earliest,t,e,r+1,hashes,menu);
        string historical="";
        bool direct=sameStream && HistoricalPanel(p,text,t,e,r+1,current,out historical,menu.Contains("end_turn"));
        bool shared=!direct && sameStream && CompanionPanel(tool,text,first,next,request,current,out historical);
        bool final=!direct && !shared && sameStream && FinalWaitPanel(tool,text,first,next,request,earliest,current,out historical);
        bool concurrent=!direct && !shared && !final && sameStream &&
            ConcurrentRetirement(tool,text,first,next,request,earliest,current,out historical);
        bool released=!direct && !shared && !final && !concurrent && sameStream &&
            ReleasedPanel(tool,text,first,next,request,earliest,current,out historical);
        bool confirmation=!direct && !shared && !final && !concurrent && !released && sameStream &&
            RetiredOnConfirmation(tool,text,first,next,request,earliest,current,out historical);
        bool civic=!direct && !shared && !final && !concurrent && !released && !confirmation && sameStream &&
            RetiredCivicBatch(tool,text,first,next,source,request,cameAfter,current,out historical);
        bool ok=direct || shared || final || concurrent || released || confirmation || civic;
        if(ok && isPreview && BoundPreviewPosition(tool,historical,out _) is not ("Separated" or "Withheld" or ArmyWarningOnly or SplitAdviceOnly))
            ok=false;
        if(civic)CheckValue("HistoricalCivicBatch",t,e,r,p.I("InputFrame"),"RetiredAtFinalRead","bound","bound");
        if(confirmation)CheckValue("HistoricalConfirmation",t,e,r,p.I("InputFrame"),"OwnDeploymentAndFooter","bound","bound");
        if(released)CheckValue("HistoricalRelease",t,e,r,p.I("InputFrame"),"SignedChangeAndFooter","bound","bound");
        if(concurrent)CheckValue("HistoricalConcurrent",t,e,r,p.I("InputFrame"),"ActionThenOtherSeat","bound","bound");
        if(shared)CheckValue("HistoricalBatch",t,e,r,p.I("InputFrame"),"SharedClock","reversible","reversible");
        CheckValue("HistoricalPanel",t,e,r,p.I("InputFrame"),"RetiredAt","old-hash-and-current-clock",
            ok?"old-hash-and-current-clock":"",ok?null:"UnverifiedRetirement");
        if(ok){
            if(isPreview)CheckPanelAlert(tool,historical,null);
            else{CheckTacticalPanel(tool,historical,null,true);RangeAudit(tool,historical,true);}
        }
        return ok;
    }
}
