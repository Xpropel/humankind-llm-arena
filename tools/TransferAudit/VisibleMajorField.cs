using J=System.Text.Json.JsonElement;
using System.Text.Json;
using static Source;

internal sealed partial class Trial
{
    sealed record MajorPost(FieldStart Field,int Call,int? Receiver);
    sealed record MajorEvent(int Turn,int Seat,int Call,int? Receiver,int Start,int End,string Combat,int Members,
        int BattleMembers,bool OwnerPair);
    readonly List<MajorEvent> majorEvents=[];

    // The selected target must be a retained visible army on *both* player reads.
    // The ticket and the participant's receipt bind this particular new field encounter.
    MajorPost? MajorFieldBound(ActionWitness w,J row,J tool)
    {
        var ticket=w.Primary;
        if(w.Kind!="create_battle" || ticket.S("SubmittedTargetKind")!="Army" ||
           !WholeObject(row.P("Parameters"),3) || !OwnSingleActionBound(w,row,tool,0,1,"attack") ||
           row.S("ActionId")!=tool.S("ToolCallId") || !Dispatched(row) || !SuccessfulOrder(row) ||
           !DraftCancellationClock(tool,w.Before,w.After) ||
           row.P("SubmittedVisibleSettlement").Known() || row.P("PathResultStatus").Known() ||
           new[]{"SubmittedTargetKind","SubmittedTargetTile","EngagementReceipt","VerificationMessage"}
               .Any(k=>!SameData(row.P(k),ticket.P(k))) ||
           ReadDirectField(w,true) is not {} d ||
           orders.Count(x=>x.I("Turn")==w.T && x.I("EmpireIndex")==w.Seat &&
               (x.S("ActionId")==row.S("ActionId") || x.S("ToolCallId")==row.S("ToolCallId")))!=1 ||
           orders.Count(x=>x.S("ReceiptId").Same(row.S("ReceiptId")) ||
               x.S("EngagementReceipt").Same(ticket.S("EngagementReceipt")))!=1 ||
           sightings.Any(x=>x.Seat==w.Seat && (x.Turn<w.T || x.Turn==w.T && x.Frame<w.Frame) &&
               (x.Battle==d.Battle || x.Receipt.Same(ticket.S("EngagementReceipt")))) ||
           majorEvents.Any(x=>x.Seat==w.Seat && x.Combat==d.Battle && x.Call!=tool.I("ProviderCallSequence")) ||
           !attemptLinks.TryGetValue(row,out var links) || links is not [{Slot:0,Count:1} hit] ||
           hit.Call!=tool.I("ProviderCallSequence") || hit.Digest!=Digest(row.S("ReceiptId")) ||
           w.After.P("Military").List("ActiveBattles").ToArray() is not [var b] ||
           !FieldFalse(b,"AttackerConfirmationReady") || b.P("NativeBattleIndex").Known() ||
           !b.P("ViewerTurn").B("CanRetreatNow") || !IsReadyFlag(b,"CanHumanInstantResolve"))return null;
        foreach(var v in new[]{w.Before,w.After}){
            var f=v.P("Military");var own=JoinedOne(f,"OwnArmies","ArmyGuid",d.Actor);
            var foe=JoinedOne(f,"VisibleForeignArmies","ArmyGuid",d.Selected);
            if(!UniqueKeys(own) || !UniqueKeys(foe) || !FieldFalse(own,"IsAutoExplore") ||
               !FieldFalse(own,"IsRetreating") || f.List("ActiveSieges").Any() ||
               foe.I("OwnerEmpireIndex")!=d.Peer || JoinedNumber(foe.P("ArmyGuid"))!=d.Selected)return null;
        }
        int? receiver=hit.State=="ExactToolBody" && deploymentReaders.TryGetValue(tool,out int r) && r>hit.Call &&
            majorFieldEchoes.TryGetValue(tool,out var echo) && echo.Echo.Issued==hit.Call && echo.Echo.Received==r &&
            echo.Battle==d.Battle && MajorFieldReceipt(w,tool,d,b)?r:null;
        return new(d,hit.Call,receiver);
    }

    // Called downstream of DirectResultCore with both bound hashes. A missing receipt
    // never becomes an inferred player response and never negates a native observation.
    TargetAssessment MajorFieldTarget(ActionWitness w,MajorPost posted,TargetAssessment old)
    {
        if(old is not {State:"OutsideScope",Evidence:"NoDirectRule",Pre:{Length:64},Post:{Length:64},
            NativeBefore:{Length:64},NativeAfter:{Length:64}} || old.Pre.Same(old.Post) ||
           old.NativeBefore.Same(old.NativeAfter) || !directByView.TryGetValue(old.Pre,out var a) ||
           !directByView.TryGetValue(old.Post,out var b) || a.NativeSha256!=old.NativeBefore ||
           b.NativeSha256!=old.NativeAfter || !revisions.TryGetValue((w.T,a.Frame),out var prev) ||
           !revisions.TryGetValue((w.T,b.Frame),out var next))return old;
        var d=posted.Field;
        var native=MajorFieldSamples(w,d,a,b,prev,next);
        if(native==null)NoteFieldTransit(w,posted,a,b,prev,next);
        majorEvents.Add(new(w.T,w.Seat,posted.Call,posted.Receiver,d.From,w.Frame,d.Battle,d.Members.Length,
            d.Participants.Length,native!=null));
        return native is {} pair ? old with{State="Match",Evidence="VisibleMajorFieldPairToConfirmation",
            PeerBefore=pair.First,PeerAfter=pair.Last} : old with{State="Unavailable",Evidence="NoBoundVisibleFieldPair"};
    }

    object MajorFieldReport()
    {
        // mixedChecks for the receiver exist only after the entire message pass.
        bool Signed(int seq)=>calls.Where(c=>c.I("CallSequence")==seq).Take(2).ToArray() is [var call] && SignPassage(call);
        return new{DiagnosticOnly=true,
            Scope="Selected visible armies at their original hexes. The report supplies the own unit mapping. "+
                "Native pairs check both visible formations and the new matching contender roles. "+
                "No opponent member identity, combat, readiness change, result or damage credit.",
            Rows=majorEvents.Select(x=>new{x.Turn,x.Seat,x.Call,x.Start,x.End,x.Combat,x.Members,x.BattleMembers,
                Phase="Confirmation",PendingOwnConfirmation=true,SelectedVisibleAtBoth=true,NativePair=x.OwnerPair,
                MembershipLink="OwnReportOnly",NativeEnemyUnitLink=false,OutcomeVerified=false,
                SpecificReceiver=x.Receiver,SourceSigned=Signed(x.Call),
                ReceiverSigned=x.Receiver is int seq?(bool?)Signed(seq):null})};
    }
}
