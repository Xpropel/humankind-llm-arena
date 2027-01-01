using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    const string WinReceiverUnknown="UnboundSurrenderReceiver";
    static string WinStepKey(WinStep step)=>step switch{
        WinStep.Open=>"surrender.OwnWinnerDraftOpened",WinStep.Add=>"surrender.OwnDraftTerritoryAdded",
        WinStep.Send=>"surrender.WinnerSubmittedAwaitingDecision",_=>"surrender.AcceptedPeaceAndDebit"};

    // Generated from the existing player-visible command result, never from a future view.
    static string? WinReply(ActionWitness w,WinProof f,bool named)
    {
        var t=f.Terms;int peer=f.Peer;
        if(f.Step==WinStep.Send)
            return $"Your winner-side surrender proposal was sent to E{peer}. Await their decision. War continues until settlement.";
        if(f.Step==WinStep.Accept){
            foreach(var view in new[]{w.Before,w.After}){
                var counts=view.At("Economy.CityCounts");
                if(counts.I("ViewerEmpireIndex")!=w.Seat || counts.I("Turn")!=w.T ||
                   counts.I("SandboxFrame")!=view.P("Meta").I("SandboxFrame"))return null;
            }
            var c=w.After.At("Economy.CityCounts");
            if(c.P("CityCount").D() is not decimal count || count<0 || count>int.MaxValue || decimal.Truncate(count)!=count ||
               c.P("CapturedCityCount").D()!=0 || c.P("OccupiedCityCount").D()!=0)return null;
            string Stock(decimal value)=>value.ToString("0.0###########################",CultureInfo.InvariantCulture);
            return $"War with E{peer} ended. Current state Peace. Observed own Money {Stock(f.Start)} → {Stock(f.End)} including concurrent changes. "+
                $"Controlled cities excluding captures={Number(count)}.  Check current ownership and other active wars.";
        }
        string total=Number(t.Estimate),score=Number(t.Score),left=Number(t.Score-t.Estimate),amount=Number(t.Quote);
        string selected=named && f.Step==WinStep.Add?
            $" Territory {f.Target} changed from excluded to included in this draft. No transfer confirmed.":"";
        return $"Draft only with E{peer}. Winner E{w.Seat}, loser E{peer}. "+
            $"Score={score}, territories cost={Number(t.Land)}, demands cost=0, reparations=True (read-only), vassalize=False."+
            selected+$" WarScoreBalance={total}/{score} (unused={left}) [ClientEstimate]. "+
            "Submit available=True, cancel available=True. Submit Influence cost=0 (\u0060DeclareSurrender\u0060). "+
            $"WarScore balance {total}/{score} (unused {left}) [ClientEstimate]. To send the reviewed draft use op=force, submit=true with no edits. "+
            $"Money claims 0 + separate reparations {amount}. Listed loser payment {amount}. Review view_panel(tab=\"diplomacy\",targetId=\"{peer}\").";
    }

    static string? WinAlerts(ActionWitness w,WinProof f,bool clocked=false)
    {
        string header=$"\n- [Surrender changed with E{f.Peer}] ";
        string inspect=$" Refresh view_panel(tab=\"diplomacy\",targetId=\"{f.Peer}\").";
        const string stop=" Ignore its earlier mandatory prompt. Do not retry the old action. Check current diplomacy for any new decision.";
        if(clocked && f.Step==WinStep.Send)
            return header+"The earlier forced draft is no longer open. Another item remains. "+
                "Check current mandatory decisions and refresh diplomacy before acting."+
                header+"Terms submitted. Await a response."+inspect;
        if(f.Step==WinStep.Send)return header+"Your earlier draft is no longer open. The old draft task has ended."+
            stop+header+"Terms submitted. Await a response."+inspect;
        if(f.Step!=WinStep.Accept)
            return header+"Your force draft is open. Review your terms before editing or submitting."+inspect;
        var a=w.Before.P("Economy");var b=w.After.P("Economy");
        if(a.At("CityCounts.OccupiedCityCount").D() is not >0 || a.At("CityCounts.CapturedCityCount").D()!=0 ||
           a.I("CityCountingTowardCap")<=b.I("CityCountingTowardCap") || b.I("CityCountingTowardCap")<0 ||
           a.I("CityCap")<=0 || a.I("CityCap")!=b.I("CityCap"))return null;
        return header+"The previous offer is no longer visible. Its disappearance alone does not confirm a settlement."+
            stop+"\n- [City control changed] No occupations currently reported. Refresh the cities panel."+
            $"\n- **Updated this turn** Money={Number(f.End)}, CityCap={b.I("CityCountingTowardCap")}/{b.I("CityCap")}"+
            $"\n- [War status changed] E{f.Peer} is no longer at war with you. Current relationship Peace. Check city control and resource access.";
    }
    static string WinBodyResult(ActionWitness w,WinProof f,J tool,WinReturn window=default)
    {
        bool clocked=window.Clocked.HasValue;
        if(window.MissingClock && f.Terms.Coins==0 ||
           clocked && (window.Clocked!=f.Step || !WinClockPage(w,f)))return "Unverified";
        var d=tool.P("Delivery");
        if(w.Delivery!=null || !UpperDigest(d.S("BodySha256")) || VerifiedBody(d,w.Body)!=w.Body ||
           new[]{"OrderText","MovementAlert","ReadAlert","PanelAlert","March"}.Any(k=>d.P(k).Known()) ||
           WinReply(w,f,false) is not {} main || WinAlerts(w,f,clocked) is not {} alerts)return "Unverified";
        string actual=w.Primary.S("VerificationMessage");
        if(clocked && f.Step==WinStep.Add && actual==main ||
           actual!=main && (f.Step!=WinStep.Add || actual!=WinReply(w,f,true)) ||
           w.Body!="SUCCESS: "+actual+alerts)return "Unverified";
        return f.Step==WinStep.Add && actual==main?"DraftCostWithoutTerritory":"Match";
    }

    // CompareMessages already binds request digests, typed echoes and the issued body.
    // Keep the original acceptance clock separate from the two forced-draft clocks.
    const string WinPalette="\n[Dynamic Palette Update] Currently unavailable: \u0060surrender_terms\u0060. "+
        "Check the current panel for pending choices. Removing a tool does not confirm resolution.";
    readonly record struct WinReturn(int Received,WinStep? Clocked=null,bool MissingClock=false);
    WinReturn WinWindow(J source,J receiver,J[] stream,J doc,J next,J[] issued,J tool,J[] messages,string body,J prev)
    {
        if(tool.S("ToolName")!="surrender_terms" || tool.I("OrderRows")!=1 || messages is not [var result] ||
           !ContiguousToolResults(next,issued,1) || result.S("role")!="tool" ||
           result.S("tool_call_id")!=tool.S("ToolCallId") ||
           result.P("name").Known() && result.S("name")!="surrender_terms" ||
           source.S("PhaseKind")!="Interactive" || receiver.S("PhaseKind")!="Interactive" ||
           source.S("ServedModel")=="" || source.S("ServedModel")!=receiver.S("ServedModel") ||
           TransitRecipient(source,receiver,tool,stream,issued.Length,body) is not {Immediate:true} echo)return default;
        bool lastTool=result.Equals(next.List("messages").LastOrDefault());
        // A missing decision marker cannot turn a stripped single-result clock
        // into legacy evidence. Only zero-reparation terms consume this flag.
        if(result.S("content")==body)return new(echo.Received,MissingClock:issued.Length==1);
        if(!lastTool)return default;
        var args=Parse(tool.S("ArgumentsJson"));
        if(args.S("op")=="force")return ForcedClockWindow(source,receiver,doc,next,issued,tool,args,result,body,prev);
        if(args.S("op")!="accept" ||
           !CivicPanelMenu(source,doc,out var old) || !CivicPanelMenu(receiver,next,out var now) ||
           !old.Remove("surrender_terms") || !old.SetEquals(now))return default;
        int t=source.I("Turn"),seat=source.I("EmpireIndex"),r=source.I("Round");
        string label=$"[T{t} E{seat} turn response ";
        var last=doc.List("messages").LastOrDefault();
        string previous=last.S("content");
        if(r<=1 || last.S("role")!="tool" ||
           !int.TryParse(Match(previous,Regex.Escape(label+r+"/")+@"([1-9][0-9]{0,2})\]"),out int n) ||
           n<=r || previous.Split(label,StringSplitOptions.None).Length!=2 ||
           !previous.Contains($"\n\n{label}{r}/{n}] {n-r+1} response(s) left including this one.",StringComparison.Ordinal))return default;
        return result.S("content")==body+WinPalette+$"\n\n{label}{r+1}/{n}] {n-r} response(s) left including this one."?new WinReturn(echo.Received):default;
    }

    static bool WinActionBound(ActionWitness w,J action,J tool,J pre,J post,int n,int count)
    {
        if(!OwnSingleActionBound(w,action,tool,n,count,"surrender_terms") ||
           !DraftCancellationClock(tool,w.Before,w.After) || !SuccessfulOrder(action) ||
           tool.P("IsEndTurnGate").ValueKind!=JsonValueKind.False || tool.S("ErrorCode")!="" ||
           !Guid.TryParseExact(tool.S("ReceiptId"),"N",out var receipt) || receipt==Guid.Empty ||
           action.S("ActionId")!=tool.S("ToolCallId") || w.Phase!=1 || action.S("PhaseKind")!="Interactive" ||
           action.I("SubPhase")!=w.Round || w.Primary.S("VerificationMessage")!=action.S("VerificationMessage") ||
           pre.S("Stage")!="pre_action" || post.S("Stage")!="post_settle" || pre.I("Seq")<1 ||
           pre.I("Seq")>=post.I("Seq") || pre.I("SandboxFrame")!=w.Before.P("Meta").I("SandboxFrame") ||
           post.I("SandboxFrame")!=w.Frame || pre.S("Sha256").Same(post.S("Sha256")))return false;
        return new[]{pre,post}.All(z=>z.S("ActionId")==action.S("ActionId") &&
            z.S("ActionType")==w.Kind && z.S("ToolName")=="surrender_terms" && z.I("Turn")==w.T && z.I("Seat")==w.Seat &&
            z.S("Sha256").Length==64 && z.S("Sha256").All(char.IsAsciiHexDigit));
    }

    readonly record struct WaitingTerms(int Source,int Receiver,int OutcomeAt,int FactsAt,int DetailAt,string Key,string Status);
    readonly List<WaitingTerms> termsWaiting=[];

    void CheckWinTerms(ActionWitness w,J action,J tool,J pre,J post,int n,int count,WinReturn window)
    {
        var proof=WinActionBound(w,action,tool,pre,post,n,count) &&
            views.Count(v=>v.I("Seq")==pre.I("Seq"))==1 && views.Count(v=>v.I("Seq")==post.I("Seq"))==1 &&
            views.Count(v=>v.S("ActionId")==action.S("ActionId"))==2 &&
            orders.Count(v=>v.S("ActionId")==action.S("ActionId") || v.S("ReceiptId").Same(action.S("ReceiptId")) ||
                v.S("ToolCallId")==tool.S("ToolCallId") && v.I("Turn")==w.T && v.I("EmpireIndex")==w.Seat)==1 &&
            tools.Count(v=>v.S("ReceiptId").Same(tool.S("ReceiptId")) ||
                v.S("ToolCallId")==tool.S("ToolCallId") && v.I("Turn")==w.T && v.I("EmpireIndex")==w.Seat)==1?
            ReadWinTerms(w):null;
        string key=proof!=null?WinStepKey(proof.Step):"surrender.WinnerTerms";
        CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,key,"verified",proof!=null?"verified":"",
            proof==null?"UnboundWinnerTerms":null);
        if(proof==null)return;
        int receiver=window.Received;
        string status=WinBodyResult(w,proof,tool,window);
        if(status!="Unverified" && TrespassReceiver(w,tool,receiver))
            termsWaiting.Add(new(tool.I("ProviderCallSequence"),receiver,outcomes.Count,checks.Count,diplomaticDetailRows.Count,key,status));
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,key,"exact","",w.Delivery??WinReceiverUnknown);
    }

    // The next provider has not been checked when the issuer is visited. Keep positions
    // and the evidence class only. Do not retain an offer, a body or a private identifier.
    void FinishWinTerms()
    {
        foreach(var p in termsWaiting){
            if(p.FactsAt<1 || p.FactsAt>=checks.Count || p.OutcomeAt<0 || p.OutcomeAt>=outcomes.Count ||
               p.OutcomeAt>=directTargets.Count || p.DetailAt<0 || p.DetailAt>=diplomaticDetailRows.Count ||
               termsWaiting.Count(x=>x.FactsAt==p.FactsAt || x.OutcomeAt==p.OutcomeAt || x.DetailAt==p.DetailAt)!=1 ||
               calls.Where(x=>x.I("CallSequence")==p.Source).ToArray() is not [var first] ||
               calls.Where(x=>x.I("CallSequence")==p.Receiver).ToArray() is not [var last] ||
               !SignPassage(first) || !SignPassage(last))continue;
            var o=outcomes[p.OutcomeAt];var target=directTargets[p.OutcomeAt];var detail=diplomaticDetailRows[p.DetailAt];
            if(o is not {Action:"configure_surrender_terms",Tool:"surrender_terms",Ordinal:0,Acknowledged:"Match",
                   State:"Match",Returned:WinReceiverUnknown,Receipt:"FullBody",EffectChecks:1,FeedbackChecks:1} ||
               o.Sequence!=p.Source || !ReferenceEquals(target.Order,o) || detail.State!="PrimaryReceiptIncomplete" ||
               detail.Call!=o.Sequence || detail.Turn!=o.Turn || detail.Seat!=o.Seat || detail.Round!=o.Round ||
               detail.Frame!=o.Frame || detail.Ordinal!=o.Ordinal || detail.Details.Length!=0 ||
               first.I("Turn")!=o.Turn || first.I("EmpireIndex")!=o.Seat || first.I("Round")!=o.Round ||
               last.I("Turn")!=o.Turn || last.I("EmpireIndex")!=o.Seat || last.I("Round")!=o.Round+1 ||
               p.Status is not ("Match" or "DraftCostWithoutTerritory"))continue;
            var reply=checks[p.FactsAt];var effect=checks[p.FactsAt-1];
            if(effect.Stage!="GameEffect" || effect.Status!="Match" || reply.Stage!="FeedbackFacts" ||
               reply.Status!=WinReceiverUnknown || new[]{reply,effect}.Any(c=>c.Key!=p.Key || c.Turn!=o.Turn ||
                c.Seat!=o.Seat || c.Round!=o.Round || c.Frame!=o.Frame))continue;
            var links=byAction.Where(x=>x.Key.Turn==o.Turn && x.Key.Seat==o.Seat &&
                x.Value.Any(v=>ReferenceEquals(v,o))).Take(2).ToArray();
            if(links is not [var link] || link.Value.Count!=1)continue;
            var updated=o with{Returned=p.Status};
            checks[p.FactsAt]=reply with{Status=p.Status,Seen=p.Status=="Match"?"exact":"summary"};
            outcomes[p.OutcomeAt]=link.Value[0]=updated;
            directTargets[p.OutcomeAt]=(updated,target.Evidence);
            if(p.Status=="Match")diplomaticDetailRows[p.DetailAt]=detail with{State="NoCompanionRule"};
        }
        termsWaiting.Clear();
    }
}
