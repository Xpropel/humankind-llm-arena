using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    const string FiledRefusalKey="GrievanceAndNewDemand";
    static bool RefusedFiling(ActionWitness w)=>w.Kind=="grievance_action" && w.Parameters.S("action")=="CreateDemand" &&
        w.Before.P("Diplomacy").List("Grievances").Any(g=>g.I("Index")==w.Args.I("grievanceId") &&
            g.S("GrievanceType")=="RefusedMyAgreement" && g.S("TargetGainType")=="DiplomaticAction");

    static FiledClaim? ReadRefusedFiling(ActionWitness w)
    {
        if(!RefusedFiling(w) || ReadFiledClaim(w,true) is not {Relation:"Peace",Initially:"None",Locked:true,
                Previous.Length:0,Added:{Kind:"RefusedMyAgreement",Gain:"DiplomaticAction",Region:-1}} f ||
            w.Args.P("grievanceId").GetRawText()!=f.Source.ToString() || w.Args.P("empireId").GetRawText()!=f.Added.Target.ToString() ||
            !UniqueKeys(w.Primary) || !UniqueKeys(w.Before.P("Diplomacy")) || !UniqueKeys(w.After.P("Diplomacy")))return null;
        var origin=w.Before.P("Meta");
        if(origin.P("WorldWrap").ValueKind is not (JsonValueKind.True or JsonValueKind.False))return null;
        foreach(var (v,post) in new[]{(w.Before,false),(w.After,true)}){
            var d=v.P("Diplomacy");var m=v.P("Meta");var r=Peer(v,w.Seat,f.Added.Target);
            if(m.P("WorldWrap").ValueKind!=origin.P("WorldWrap").ValueKind || m.I("NumberOfMajorEmpires")!=4 || w.Seat>=4 || f.Added.Target>=4 ||
               m.I("WorldWidth")<=0 || m.I("WorldHeight")<=0 ||
               m.I("WorldWidth")!=origin.I("WorldWidth") || m.I("WorldHeight")!=origin.I("WorldHeight") ||
               m.P("EmpireGuid").ValueKind!=JsonValueKind.Number || !PositiveId(m.P("EmpireGuid").Value()) || !SameData(m.P("EmpireGuid"),origin.P("EmpireGuid")) ||
               m.List("KnownFameStandings").Count(x=>x.I("EmpireIndex")==f.Added.Target)!=1 ||
               !r.B("IsFullyKnown") || !HasRows(r,"GrievanceOpportunities") || !HasRows(r,"AvailableActions") ||
               d.List("Grievances").ToArray() is not [var g] || d.List("Demands").Count()!=(post?1:0) ||
               (long)w.T-f.Born>=g.I("MaxDuration") || g.I("TargetTerritoryIndex")!=-1 ||
               !g.P("TargetTerritoryIndex").TryGetInt32(out _) || !g.P("LinkedDemandIndex").TryGetInt32(out _))return null;
            var choices=r.List("GrievanceOpportunities").ToArray();
            if(post){
                if(!r.List("AvailableActions").Any(x=>x.S("Action").StartsWith("Propose",StringComparison.Ordinal) &&
                    x.P("IsAvailable").ValueKind==JsonValueKind.False && x.S("FailureFlags").Split(new[]{'|',',',' '},
                        StringSplitOptions.RemoveEmptyEntries).Contains("OwnerHasDemand",StringComparer.Ordinal)))return null;
                if(choices.Length!=0 || !d.List("Demands").Single().P("TargetTerritoryIndex").TryGetInt32(out _))return null;
            }else{
                if(choices.Length!=2 || r.List("AvailableActions").Any(x=>x.S("FailureFlags").Contains("OwnerHasDemand",StringComparison.Ordinal)))return null;
                foreach(string op in new[]{"CreateDemand","RenounceGrievance"})
                    if(choices.Count(x=>x.S("Action")==op && x.I("GrievanceIndex")==f.Source &&
                        x.S("GrievanceType")==f.Added.Kind && x.I("TurnObserved")==f.Born &&
                        x.B("IsAvailable") && x.S("FailureFlags")=="None")!=1)return null;
            }
        }
        return f;
    }

    bool ExactRefusedBody(ActionWitness w,J tool,J pre,string core)
    {
        var d=tool.P("Delivery");
        if(w.Delivery!=null || !UpperDigest(d.S("BodySha256")) || VerifiedBody(d,w.Body)!=w.Body ||
           d.P("OrderText").ValueKind!=JsonValueKind.Undefined || d.P("MovementAlert").Known() ||
           d.P("ReadAlert").Known() || d.P("PanelAlert").Known() ||
           core!="SUCCESS: "+w.Primary.S("VerificationMessage"))return false;
        if(w.Body==core)return true;
        if(!w.Body.StartsWith(PlayerInboxBanner,StringComparison.Ordinal) || w.Body.Length>core.Length+512)return false;
        // Reconstruct only a new-message alert. Neither content nor sender is exported.
        var prior=views.Where(x=>x.I("Seat")==w.Seat && x.I("Turn")==w.T && x.I("Seq")<pre.I("Seq"))
            .OrderByDescending(x=>x.I("Seq")).FirstOrDefault();
        if(prior.I("Seq")<1 || views.Count(x=>x.I("Seq")==prior.I("Seq"))!=1 ||
           prior.I("SandboxFrame")<0 || prior.I("SandboxFrame")>=pre.I("SandboxFrame") ||
           prior.S("Sha256").Length!=64 || !prior.S("Sha256").All(char.IsAsciiHexDigit))return false;
        var previous=DecodeVerifiedView(prior.S("RelativePath"),w.T,w.Seat,prior.I("SandboxFrame"),prior.S("Sha256"),false);
        return MoveInboxStep(previous,w.Before,w.After,w.Seat,w.T,out var lead) && w.Body==lead+"\n\n"+core;
    }

    void AuditRefusedFiling(ActionWitness w,J row,J tool,J pre,J post,int position,int count,int receiving)
    {
        // Share the existing one-row grievance clock and next ordinary request gates.
        bool bound=TrespassBinding(w,row,tool,pre,post,position,count) &&
            tool.S("ArgumentsJson").Trim()==w.Args.GetRawText() &&
            views.Count(x=>x.I("Seq")==pre.I("Seq"))==1 && views.Count(x=>x.I("Seq")==post.I("Seq"))==1;
        var f=bound?ReadRefusedFiling(w):null;
        CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,FiledRefusalKey,"created",f!=null?"created":"",
            f==null?"UnboundNoncashFiling":null);
        if(f==null)return;
        string core="SUCCESS: "+w.Primary.S("VerificationMessage");
        bool rich=core==FiledReply(f,true);
        bool source=TrespassReceiver(w,tool,receiving) &&
            calls.Single(x=>x.I("CallSequence")==tool.I("ProviderCallSequence")).List("ReturnedToolDigests")
                .Count(x=>x.Value().Same(ToolDigest(tool.S("ToolCallId"),"grievance",tool.S("ArgumentsJson"))))==1;
        bool next=source && SignPassage(calls.Single(x=>x.I("CallSequence")==receiving));
        bool matched=source && (rich || core==FiledReply(f,false)) && ExactRefusedBody(w,tool,pre,core);
        if(source && !next && !mixedChecks.Any(x=>x.Sequence==receiving))
            waitingFilings.Add(new(tool.I("ProviderCallSequence"),receiving,outcomes.Count,checks.Count,matched,rich));
        bool exact=next && matched;
        string? missing=w.Delivery??(!next?"UnboundFilingReceiver":null);
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,"ClaimantSlotPeerCrisis","exact",
            exact?"exact":"different",missing);
        CheckValue("FilingDetail",w.T,w.Seat,w.Round,w.Frame,"DiplomaticAction","explicit",
            exact && rich?"explicit":"",missing??(!exact?"Unverified":!rich?"NoAcceptanceCaveat":null));
    }

    // CompareMessages validates the receiving provider on its next iteration.
    // Keep only positions and the result of the already bound body check.
    readonly record struct WaitingFiling(int Source,int Receiver,int OutcomeAt,int FeedbackAt,bool Exact,bool Rich);
    readonly List<WaitingFiling> waitingFilings=[];

    void FinishFilingReceipts()
    {
        const string missing="UnboundFilingReceiver";
        if(waitingFilings.Count==0)return;
        foreach(var p in waitingFilings){
            if(p.OutcomeAt<0 || p.OutcomeAt>=outcomes.Count || p.OutcomeAt>=directTargets.Count ||
               p.FeedbackAt<1 || p.FeedbackAt>=checks.Count-1 ||
               waitingFilings.Count(x=>x.OutcomeAt==p.OutcomeAt || x.FeedbackAt==p.FeedbackAt)!=1 ||
               calls.Where(x=>x.I("CallSequence")==p.Source).ToArray() is not [var first] ||
               calls.Where(x=>x.I("CallSequence")==p.Receiver).ToArray() is not [var next] ||
               !SignPassage(first) || !SignPassage(next))continue;
            var o=outcomes[p.OutcomeAt];var target=directTargets[p.OutcomeAt];
            if(o is not {Action:"grievance_action",Tool:"grievance",Ordinal:0,Acknowledged:"Match",
                State:"Match",Returned:missing,Receipt:"FullBody",EffectChecks:1,FeedbackChecks:1} ||
               o.Sequence!=p.Source || !ReferenceEquals(target.Order,o) ||
               first.I("Turn")!=o.Turn || first.I("EmpireIndex")!=o.Seat || first.I("Round")!=o.Round ||
               next.I("Turn")!=o.Turn || next.I("EmpireIndex")!=o.Seat || next.I("Round")!=o.Round+1)continue;
            var effect=checks[p.FeedbackAt-1];var reply=checks[p.FeedbackAt];var note=checks[p.FeedbackAt+1];
            bool Here(Check x)=>x.Turn==o.Turn && x.Seat==o.Seat && x.Round==o.Round && x.Frame==o.Frame;
            if(!Here(effect) || !Here(reply) || !Here(note) ||
               effect is not {Stage:"GameEffect",Key:FiledRefusalKey,Status:"Match"} ||
               reply is not {Stage:"FeedbackFacts",Key:"ClaimantSlotPeerCrisis",Status:missing,Expected:"exact",Seen:"different"} ||
               note is not {Stage:"FilingDetail",Key:"DiplomaticAction",Status:missing,Expected:"explicit",Seen:""})continue;
            // RecordOutcome shares the immutable Outcome across three indexes.
            var links=byAction.Where(x=>x.Key.Turn==o.Turn && x.Key.Seat==o.Seat &&
                x.Value.Any(v=>ReferenceEquals(v,o))).Take(2).ToArray();
            if(links is not [var link] || link.Value.Count!=1)continue;
            var updated=o with{Returned=p.Exact?"Match":"Mismatch",Issues=o.Issues+(p.Exact?0:1)};
            checks[p.FeedbackAt]=reply with{Status=updated.Returned,Seen=p.Exact?"exact":"different"};
            checks[p.FeedbackAt+1]=note with{Status=!p.Exact?"Unverified":p.Rich?"Match":"NoAcceptanceCaveat",
                Seen=p.Exact && p.Rich?"explicit":""};
            outcomes[p.OutcomeAt]=link.Value[0]=updated;
            directTargets[p.OutcomeAt]=(updated,target.Evidence);
        }
        waitingFilings.Clear();
    }

    static TargetAssessment RefusedTarget(ActionWitness w,SimulationWitness a,SimulationWitness b,Check[] rows)
    {
        if(rows.Where(c=>c.Stage=="GameEffect").ToArray() is not [var record] ||
           record.Key!=FiledRefusalKey || record.Status!="Match" || record.Turn!=w.T ||
           record.Seat!=w.Seat || record.Round!=w.Round || record.Frame!=w.Frame ||
           ReadRefusedFiling(w) is not {} f || !WitnessPair(a,b,w.T,w.Seat,f.Frame,w.Frame))
            return Unread("UnboundNoncashFiling");
        // Same-seat outgoing registration only. Valid/StoredValidity are the same
        // storage bit. The sampler does not calculate effective non-money validity.
        int revision=-1;
        foreach(var s in new[]{a,b}){
            var v=s.Actual;var root=s.Snapshot;
            if(root.I("Version")!=1 || root.I("DetailSchema")!=3 || root.I("One")!=s.Scale ||
               root.S("Game")!=w.Before.At("Meta.GameId").Value() || root.S("Load")!=w.Before.At("Meta.LoadId").Value() ||
               root.I("Tiles")!=(long)s.Width*s.Height ||
               root.I("Turn")!=w.T || root.I("Frame")!=s.Frame || v.I("Frame")!=(long)s.Frame+1 ||
               s.Width!=w.Before.At("Meta.WorldWidth").D() || s.Height!=w.Before.At("Meta.WorldHeight").D() ||
               root.List("Seats").Where(x=>x.I("Seat")==w.Seat).ToArray() is not [var self] ||
               !self.P("Simulation").Equals(v) && !SameData(self.P("Simulation"),v) ||
               !UniqueKeys(v.P("OutgoingDemands")) || !UniqueKeys(v.P("Partners")) ||
               new[]{"PersonalReadback","EconomicReadback","BilateralReadback","TermReadback"}.Any(k=>root.I(k)!=1 || v.I(k)!=1) ||
               v.List("Partners").Where(x=>x.I("Peer")==f.Added.Target).ToArray() is not [var tie] ||
               tie.I("Updated")<=revision || s.Frame==b.Frame && tie.I("Updated")<=a.Frame)
                return Unread("IncompleteBilateralFiling");
            revision=tie.I("Updated");
        }
        return FiledTarget(w,a,b,true);
    }
}
