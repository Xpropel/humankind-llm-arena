using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Only the own formation state is a native finding. The clock comes from
    // the player-visible UI pin. No ownership result or hidden target is inspected.
    sealed record AnnexObservation(int Turn,int Seat,int Round,int Call,string Army,int Tile,int Members,
        int InputFrame,int Frame,string StateChange,int? ClientPinTurns,int? ReceiptCandidate,
        TargetAssessment Legacy);
    readonly List<AnnexObservation> annexNotes=[];

    static bool AnnexTicket(ActionWitness w,J row,J tool,J pre,J post,AnnexChange change)
    {
        string id=tool.S("ToolCallId");
        if(!OwnSingleActionBound(w,row,tool,0,1,"use_affinity") || !DraftCancellationClock(tool,w.Before,w.After) ||
           !BoundArmyObservation(w,tool,"use_affinity") || !QueueReceiptKey(tool.S("ReceiptId")) ||
           !FieldFalse(tool,"IsEndTurnGate") || tool.S("ErrorCode")!="" || !Dispatched(row) ||
           !SuccessfulOrder(row) || row.S("ActionId")!=id || row.S("PhaseKind")!="Interactive" ||
           row.At("Parameters.armyGuid").Value()!=change.Formation.Army ||
           row.P("PathResultStatus").Known() || pre.S("Stage")!="pre_action" || post.S("Stage")!="post_settle" ||
           pre.I("Seq")<1 || pre.I("Seq")>=post.I("Seq") || pre.I("SandboxFrame")!=w.Before.At("Meta.SandboxFrame").D() ||
           post.I("SandboxFrame")!=w.Frame || pre.S("Sha256").Same(post.S("Sha256")))return false;
        return new[]{pre,post}.All(v=>v.S("ActionId")==id && v.S("ActionType")==w.Kind &&
            v.S("ToolName")=="use_affinity" && v.I("Turn")==w.T && v.I("Seat")==w.Seat &&
            v.S("Sha256").Length==64 && v.S("Sha256").All(char.IsAsciiHexDigit));
    }

    bool AnnexNative(ActionWitness w,AnnexChange change,TargetAssessment result)
    {
        var actor=change.Formation;
        int frame=w.Before.P("Meta").I("SandboxFrame");
        if(ReadTransitPoint(result.Pre,result.NativeBefore,actor.Army,w.Seat,w.T,frame) is not {} a ||
           ReadTransitPoint(result.Post,result.NativeAfter,actor.Army,w.Seat,w.T,w.Frame) is not {} b ||
           !LaterPoint(a,b) || !WitnessPair(a.Source,b.Source,w.T,w.Seat,frame,w.Frame) ||
           a.Clock.Captured!=Stamp(w.Before.P("Meta"),"CapturedAtUtc") || b.Clock.Captured!=Stamp(w.After.P("Meta"),"CapturedAtUtc") ||
           a.Clock.Sequence!=w.Before.At("Meta.SeatObservationSequence").D() || b.Clock.Sequence!=w.After.At("Meta.SeatObservationSequence").D() ||
           a.At!=actor.Tile || b.At!=actor.Tile || a.Destination!=null || b.Destination!=null ||
           ArmyTargetIssue(w,a.Source,b.Source,actor)!=null)return false;
        foreach(var point in new[]{a,b}){
            var sim=point.Source.Actual;
            var row=Identified(sim,"Armies",actor.Army);
            if(!UniqueKeys(row) || row.I("OwnerEmpireIndex")!=w.Seat ||
               JoinedNumber(row.P("Id"))!=actor.Army || !row.List("Units").Select(JoinedNumber).Order().SequenceEqual(point.Roster) ||
               point.Source.Snapshot.List("Seats").Where(z=>z.I("Seat")==w.Seat).Take(2).ToArray() is not [var own] ||
               own.List("OwnArmies").Any(x=>x.P("Id").Value()!=actor.Army &&
                   x.List("Members").Any(u=>point.Roster.Contains(u.P("Id").Value()))))return false;
        }
        return true;
    }

    static bool AnnexText(ActionWitness w,J tool,AnnexChange change)
    {
        var d=tool.P("Delivery");
        return w.ExactReceiver>tool.I("ProviderCallSequence") && w.Delivery==null &&
            !d.P("OrderText").Known() && !d.P("MovementAlert").Known() && !d.P("PanelAlert").Known() &&
            w.Primary.S("VerificationMessage")==change.Text && w.Body=="SUCCESS: "+change.Text &&
            VerifiedBody(d,w.Body)==w.Body;
    }

    // No receiver or message requirement here. A rejected or merely proposed
    // order cannot identify an observed change on the player's own army.
    AnnexChange? BoundAnnex(ActionWitness w,J row,J tool,J pre,J post)
    {
        if(ReadAnnexChange(w) is not {} change || !AnnexTicket(w,row,tool,pre,post,change) ||
           !attemptLinks.TryGetValue(row,out var links) || links is not [{Slot:0,Count:1} link] ||
           link.Call!=tool.I("ProviderCallSequence") || link.Digest!=Digest(tool.S("ReceiptId")) ||
           orders.Count(x=>x.S("ReceiptId").Same(row.S("ReceiptId")) || x.I("Turn")==w.T &&
               x.I("EmpireIndex")==w.Seat && x.S("ActionId")==row.S("ActionId"))!=1 ||
           tools.Count(x=>x.S("ReceiptId").Same(tool.S("ReceiptId")))!=1 ||
           views.Count(v=>v.I("Seq")==pre.I("Seq"))!=1 || views.Count(v=>v.I("Seq")==post.I("Seq"))!=1 ||
           views.Any(v=>v.I("Seat")==w.Seat && v.I("Turn")==w.T && v.I("Seq")>pre.I("Seq") && v.I("Seq")<post.I("Seq")))return null;
        return change;
    }

    static string AnnexStateKey(AnnexChange c)=>c.Started?"OwnArmyStartedStealingTerritory":"OwnArmyStoppedStealingTerritory";

    void CheckAnnex(ActionWitness w,J row,J tool,J pre,J post)
    {
        if(BoundAnnex(w,row,tool,pre,post) is not {} change){
            CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,"Expansionist.OwnFormationState","bound","","UnboundAnnexToggle");
            return;
        }
        CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,AnnexStateKey(change),"observed","observed");
        bool exact=attemptLinks[row][0].State=="ExactToolBody" && row.S("VerificationMessage")==change.Text &&
            AnnexText(w,tool,change);
        bool receiver=TrespassReceiver(w,tool,w.ExactReceiver);
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,"Expansionist.OwnFormationState","exact",exact?"exact":"different",
            w.Delivery??(!receiver?"UnboundAnnexReceiver":null));
    }

    // DirectResult has already joined the original pair of frames. The
    // independent check is solely the state transition. Keep the UI pin and
    // the later signed receiver check in the diagnostic separately.
    TargetAssessment AnnexTarget(ActionWitness w,J row,J tool,J pre,J post,TargetAssessment result,Check[] rows)
    {
        if(result is not {State:"OutsideScope",Evidence:"NoDirectRule"} || result.Pre!=pre.S("Sha256") ||
           result.Post!=post.S("Sha256") || BoundAnnex(w,row,tool,pre,post) is not {} change ||
           !AnnexNative(w,change,result))return result;
        var facts=rows.Where(c=>c.Stage is "OrderReceipt" or "ExecutionPair" or "ActionFrames" or "GameEffect").ToArray();
        bool Here(Check c)=>c.Seat==w.Seat && c.Turn==w.T && c.Round==w.Round && c.Frame==w.Frame;
        if(facts.Length!=5 || facts.Any(x=>x.Status!="Match" || x.Seat!=w.Seat || x.Turn!=w.T || x.Round!=w.Round) ||
           facts.Count(x=>x.Stage=="OrderReceipt")!=2 || facts.Count(x=>x.Stage=="ExecutionPair" && Here(x))!=1 ||
           facts.Count(x=>x.Stage=="ActionFrames" && Here(x))!=1 ||
           facts.Count(x=>x.Stage=="GameEffect" && Here(x) && x.Key==AnnexStateKey(change))!=1)return result;
        bool candidate=rows.Where(c=>c.Stage=="FeedbackFacts").ToArray() is [{Key:"Expansionist.OwnFormationState",Status:"Match"} f] &&
            Here(f) && attemptLinks[row][0].State=="ExactToolBody" && row.S("VerificationMessage")==change.Text &&
            AnnexText(w,tool,change) && TrespassReceiver(w,tool,w.ExactReceiver);
        var army=change.Formation;
        annexNotes.Add(new(w.T,w.Seat,w.Round,tool.I("ProviderCallSequence"),army.Army,army.Tile,army.First.I("UnitsTotalCount"),
            pre.I("SandboxFrame"),w.Frame,change.Started?"IdleToStealingTerritory":"StealingTerritoryToIdle",
            change.Started?change.Duration:null,candidate?w.ExactReceiver:null,result));
        return result with{State="Match",Evidence=AnnexStateKey(change)};
    }

    bool AnnexReceived(AnnexObservation x)=>x.ReceiptCandidate is int receiver && receiver>x.Call &&
        transitProviders.Contains(x.Call) && transitProviders.Contains(receiver) &&
        calls.Where(c=>c.I("CallSequence")==x.Call).Take(2).ToArray() is [var a] &&
        calls.Where(c=>c.I("CallSequence")==receiver).Take(2).ToArray() is [var b] &&
        SignPassage(a) && SignPassage(b) && a.I("EmpireIndex")==x.Seat && b.I("EmpireIndex")==x.Seat &&
        a.I("Turn")==x.Turn && b.I("Turn")==x.Turn && a.I("Round")==x.Round && b.I("Round")==x.Round+1;

    object AnnexReport()=>new{DiagnosticOnly=true,CompletionEvidence=false,TerritoryTransferEvidence=false,
        Scope="Posted use_affinity toggles only. Same own army, members and tile. Client pin values do not establish completion.",
        Rows=annexNotes.Select(x=>new{x.Turn,x.Seat,x.Round,x.Call,x.Army,x.Tile,x.Members,x.InputFrame,x.Frame,
            x.StateChange,x.ClientPinTurns,Receiver=AnnexReceived(x)?x.ReceiptCandidate:null,
            x.Legacy.Pre,x.Legacy.Post,x.Legacy.NativeBefore,x.Legacy.NativeAfter,Baseline=x.Legacy.Evidence})};
}
