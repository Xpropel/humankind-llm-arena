using System.Text.RegularExpressions;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Track FirstObservedPendingTurn as a viewer's observation. This is not a
    // simulation timestamp and never changes the fixed opening-view denominator.
    readonly List<object> choiceTraces=[];
    void CheckPendingCulture()
    {
        foreach(var reservation in orders.Where(a=>a.S("ActionType") is "adopt_culture" or "evolve_culture" or "transcend_culture" &&
            a.S("Outcome")=="Applied" && SuccessfulOrder(a) && bool.TryParse(a.At("Parameters.confirm").Value(),out bool yes) && !yes))
        {
            int t=reservation.I("Turn"),e=reservation.I("EmpireIndex"),r=reservation.I("Round"),phase=reservation.I("SubPhaseIndex");
            string target=reservation.At("Parameters.factionName").Value();
            var other=orders.Where(a=>a.I("Turn")==t && a.I("EmpireIndex")==e && a.I("SubPhaseIndex")==phase &&
                a.I("Round")>=r && a.S("ActionType") is "cancel_culture_change" or "confirm_culture_change" &&
                a.At("Parameters.expectedCulture").Value()==target && a.S("Outcome")=="Applied" && SuccessfulOrder(a))
                .OrderBy(a=>a.I("Round")).ToArray();
            if(other.Length==0)continue;
            var closing=other[0];
            int close=closing.I("Round");
            var events=new List<object>();
            bool allValid=true;J pendingStart=default,pendingEnd=default;
            J Stage(J order,string which,int n)
            {
                var rows=views.Where(x=>x.I("Seat")==e && x.I("Turn")==t && x.S("ActionId")==order.S("ActionId") &&
                    x.S("ActionType")==order.S("ActionType") && x.S("Stage")==which).ToArray();
                if(rows.Length!=1)return default;
                var row=rows[0];int frame=row.I("SandboxFrame");
                var data=ReadView(row.S("RelativePath"),t,e,frame,row.S("Sha256"),false);
                var c=data.At("EraAndCulture.NextFactionChoice");
                var first=c.P("FirstObservedPendingTurn");
                bool pending=n is 1 or 2;
                bool confirmed=n==3 && closing.S("ActionType")=="confirm_culture_change";
                bool alive=data.At("Meta.IsAlive").Value()=="True" && data.P("UnavailableSections").ValueKind==
                    System.Text.Json.JsonValueKind.Array && !data.List("UnavailableSections").Any();
                bool valid=alive && c.S("NextFactionName")==((pending||confirmed)?target:"") &&
                    c.P("IsChosen").Value()==(pending||confirmed).ToString() && c.P("IsConfirmed").Value()==confirmed.ToString() &&
                    (pending?first.D()==t:first.ValueKind==System.Text.Json.JsonValueKind.Null);
                allValid&=valid;
                if(n==1)pendingStart=data;
                if(n==2)pendingEnd=data;
                CheckValue("ChoiceTrace",t,e,order.I("Round"),frame,"Choice"+n,"bound",valid?"bound":"different");
                events.Add(new{Stage=which,Action=order.S("ActionType"),Frame=frame,Sha256=row.S("Sha256"),
                    FirstObserved=first.D(),NativePendingSince=c.P("PendingSinceTurn").D(),Verified=valid});
                return row;
            }
            var old=Stage(reservation,"pre_action",0);var begin=Stage(reservation,"post_settle",1);
            var last=Stage(closing,"pre_action",2);var end=Stage(closing,"post_settle",3);
            if(!old.Known() || !begin.Known() || !last.Known() || !end.Known()){
                CheckValue("ChoiceTrace",t,e,r,-1,"Lifecycle","4","","Missing");continue;
            }
            int low=begin.I("SandboxFrame"),high=last.I("SandboxFrame");
            bool ordered=old.I("Seq")<begin.I("Seq") && begin.I("Seq")<last.I("Seq") &&
                last.I("Seq")<end.I("Seq") && old.I("SandboxFrame")<low && low<=high && high<end.I("SandboxFrame");
            CheckValue("ChoiceTrace",t,e,r,low,"InOrder","1",ordered?"1":"0");
            var observed=new List<object>();
            var panels=tools.Where(x=>x.I("Turn")==t && x.I("EmpireIndex")==e &&
                calls.Count(c=>c.I("CallSequence")==x.I("ProviderCallSequence") && c.I("SubPhaseIndex")==phase &&
                    c.I("EmpireIndex")==e && c.I("Turn")==t && c.I("Round")==x.I("Round") && Valid(c))==1 &&
                x.I("Round")>r && x.I("Round")<close && x.S("ToolName")=="view_panel" && x.B("Succeeded") &&
                Parse(x.S("ArgumentsJson")).S("tab")=="cultures");
            foreach(var panel in panels){
                int frame=panel.At("Delivery.InputFrame").D() is decimal input?(int)input:-1;
                if(frame<low || frame>high)continue;
                var next=calls.Where(c=>c.I("EmpireIndex")==e && c.I("Turn")==t && c.I("SubPhaseIndex")==phase &&
                    c.I("CallSequence")>panel.I("ProviderCallSequence") && Valid(c)).OrderBy(c=>c.I("CallSequence")).FirstOrDefault();
                if(!next.Known())continue;
                var request=Request(next);
                var hits=request.List("messages").Where(x=>x.S("role")=="tool" && x.S("tool_call_id")==panel.S("ToolCallId")).ToArray();
                string body=hits.Length==1?hits[0].S("content"):"";
                int size=panel.At("Delivery.BodyChars").D() is decimal length?(int)length:-1;
                bool digest=size>0 && size<=body.Length && Digest(body[..size]).Same(panel.At("Delivery.BodySha256").Value());
                var lines=digest?body[..size].Split('\n').Select(s=>s.TrimEnd('\r')).ToArray():[];
                bool seen=lines.Count(x=>x==$"[Panel input T{t} E{e} F{frame}]")==1 &&
                    lines.Count(x=>x.StartsWith("- Reserved ",StringComparison.Ordinal) && x.Contains("(`"+target+"`)") &&
                        x.Contains("IsChosen=True, IsConfirmed=False"))==1 &&
                    lines.Count(x=>x.StartsWith("- **State**:",StringComparison.Ordinal) &&
                        x.Contains($"FirstObservedPendingTurn=`{t}`"))==1;
                var profile=m.At("RedactedConfig.EmpireModelOverrides").P(e.ToString());
                if(!profile.Known())profile=m.At("RedactedConfig.DefaultModelProfile");
                bool codex=CodexProfile(profile),local=codex || profile.S("ProviderName")=="agy-cli";
                bool written=codex?CodexInputBound(next,request):local && InputWritten(next,request);
                string selector=Parse(panel.S("ArgumentsJson")).S("targetId");
                bool effect=EffectSelector(selector,lines);
                if(effect && digest && size==body.Length && allValid && ordered && (!local || written) &&
                   ChoiceCardOnly(panel,next,pendingStart,pendingEnd,target,body) is {} role){
                    CheckValue("ChoiceTrace",t,e,panel.I("Round"),frame,"PendingInRequest","NotApplicable",role,"EffectCardOnly");
                    observed.Add(new{Panel="CultureEffects",InputFrame=frame,ReadingRound=panel.I("Round"),FollowingRound=next.I("Round"),
                        RequestSha256=next.S("RequestSha256"),BodySha256=panel.At("Delivery.BodySha256").Value(),
                        LocalInputHashVerified=local?(bool?)written:null,Verified=false,Scope=role,PendingEvidence=false});
                    continue;
                }
                bool reached=!effect && seen && (!local || written);
                CheckValue("ChoiceTrace",t,e,panel.I("Round"),frame,"PendingInRequest","bound",reached?"bound":"different");
                observed.Add(new{Panel=Safe(selector),InputFrame=frame,ReadingRound=panel.I("Round"),FollowingRound=next.I("Round"),
                    RequestSha256=next.S("RequestSha256"),BodySha256=panel.At("Delivery.BodySha256").Value(),
                    LocalInputHashVerified=local?(bool?)written:null,Verified=reached});
            }
            choiceTraces.Add(new{Field="NextFactionChoiceDto.FirstObservedPendingTurn",Turn=t,Seat=e,
                Culture=Safe(target),Scope="SameTurnReservation",OpeningDenominatorChanged=false,Stages=events,Panels=observed});
        }
    }
}