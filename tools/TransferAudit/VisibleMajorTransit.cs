using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Operator-only. The signed player ticket supplies the two public contacts.
    // The middle read has no corresponding player view and never enters directByView.
    sealed record FieldTransitMark(int Turn,int Seat,int Round,int Call,int Receiver,int Start,int End,int StartObservation,int EndObservation);
    readonly List<FieldTransitMark> fieldTransitMarks=[];

    void NoteFieldTransit(ActionWitness w,MajorPost posted,SimulationWitness a,SimulationWitness b,
        IReadOnlyList<J> first,IReadOnlyList<J> last)
    {
        if(posted.Receiver is not int receiver || receiver<=posted.Call || posted.Call<=0 ||
           !FieldTransitSamples(w,posted.Field,a,b,first,last))return;
        fieldTransitMarks.Add(new(w.T,w.Seat,w.Round,posted.Call,receiver,a.Frame,b.Frame,
            w.Before.P("Meta").I("SeatObservationSequence"),w.After.P("Meta").I("SeatObservationSequence")));
    }

    static bool FieldTransitSamples(ActionWitness w,FieldStart d,SimulationWitness a,SimulationWitness b,
        IReadOnlyList<J> first,IReadOnlyList<J> last)
    {
        // Both AsOf inputs remain revision 0. The second sample of the earlier
        // frame must start strictly later than the player's original observation.
        if(first.Count!=2 || last.Count!=1 || !a.Snapshot.Equals(first[0]) || !b.Snapshot.Equals(last[0]) ||
           a.Snapshot.I("Revision")!=0 || first[1].I("Revision")!=1 || b.Snapshot.I("Revision")!=0 ||
           a.Scale!=1000 || !FieldSamples(w,d,a,b))return false;
        var meta=w.Before.P("Meta");
        var scope=new ApproachScope(w.T,w.Seat,meta.S("GameId"),meta.S("LoadId"),JoinedNumber(meta.P("EmpireGuid")),
            meta.S("BridgeVersion"),d.Width,d.Height,a.Scale,meta.B("WorldWrap"));
        var pair=new ApproachPair(d.Actor,d.Selected,d.Peer,d.Site,w.Primary.S("EngagementReceipt"));
        if(scope.Bridge!="0.6.20" || meta.I("NumberOfMajorEmpires")!=4 ||
           ApproachAt(w.Before,a,first,scope,pair,"",false) is not {} start ||
           ApproachAt(w.After,b,last,scope,pair,d.Battle,false) is not {} end ||
           !ApproachLater(start,end) || start.Site!=d.Origin || end.Site!=d.Origin ||
           !start.Marker || !end.Marker || !start.Members.SequenceEqual(d.Members) ||
           !end.Members.SequenceEqual(d.Members) || end.Participants.Length!=d.Participants.Length ||
           Stamp(first[1],"BeganUtc") is not {} began || Stamp(first[1],"Utc") is not {} until ||
           !(start.Captured<began && began<=until && until<end.Began) ||
           !OpposingInput(a,d.Peer).Known() || !OpposingInput(b,d.Peer).Known())return false;
        int PublicCount(J view){
            var row=JoinedOne(view.P("Military"),"VisibleForeignArmies","ArmyGuid",d.Selected);
            return row.I("UnitsTotalCount")==row.List("Units").Count()?row.I("UnitsTotalCount"):-1;
        }
        int visibleCount=PublicCount(w.Before);
        if(visibleCount<=0 || PublicCount(w.After)!=visibleCount)return false;

        // No substitution of the late read for a player-bound sample. Only
        // the native geometry and participant rows below are compared at r1.
        FieldTransitUnit[]? priorOwn=null,priorOther=null;
        for(int i=0;i<3;i++){
            bool locked=i==2;
            var raw=locked?last[0]:first[i];
            int frame=locked?b.Frame:a.Frame;
            if(raw.S("Game")!=scope.Game || raw.S("Load")!=scope.Load || raw.I("Turn")!=scope.Turn ||
               raw.I("DetailSchema")!=3 || raw.I("Frame")!=frame || raw.I("One")!=scope.Scale ||
               raw.I("Tiles")!=(long)scope.Width*scope.Height || !FieldTransitKeys(raw) ||
               !HasRows(raw,"Seats"))return false;
            var own=FieldTransitSide(raw,d,scope,false,i);
            if(own==null || !own.Select(u=>u.Id).SequenceEqual(d.Members))return false;
            var other=FieldTransitSide(raw,d,scope,true,i);
            if(other==null || other.Length!=visibleCount ||
               other.Any(u=>d.Members.Contains(u.Id)) ||
               priorOwn!=null && !priorOwn.SequenceEqual(own) ||
               priorOther!=null && !priorOther.SequenceEqual(other))return false;
            priorOwn=own;priorOther=other;
        }
        return true;
    }

    static bool FieldTransitKeys(J row)=>row.ValueKind==JsonValueKind.Object &&
        row.EnumerateObject().Select(p=>p.Name).Distinct(StringComparer.Ordinal).Count()==row.EnumerateObject().Count();

    // Values are local to this check. Never emit the other formation's id, roster,
    // route endpoint, roster digest, sample, coordinates, or engagement token.
    readonly record struct FieldTransitUnit(string Id,decimal Health,decimal Movement);
    static FieldTransitUnit[]? FieldTransitSide(J raw,FieldStart d,ApproachScope scope,bool defending,int step)
    {
        bool locked=step==2,active=defending && step==0;
        int seat=defending?d.Peer:scope.Seat,at=defending?d.Site:d.Origin;
        string id=defending?d.Selected:d.Actor,role=defending?"Defender":"Attacker";
        if(raw.List("Seats").Where(x=>x.I("Seat")==seat).Take(2).ToArray() is not [var side] ||
           !UniqueKeys(side) || !HasRows(side,"OwnArmies"))return null;
        if(!defending){
            if(!ApproachSight(side,scope,d.Origin,d.Site))return null;
        }else{
            foreach(string field in new[]{"VisibleMask","ExploredMask"})
                if(side.P(field).ValueKind!=JsonValueKind.String || !side.P(field).TryGetBytesFromBase64(out var mask) ||
                   mask.Length!=((long)scope.Width*scope.Height+7)/8 || (mask[at>>3]&(1<<(at&7)))==0)return null;
        }
        var sim=side.P("Simulation");
        if(sim.I("Seat")!=seat || !PublishedAt(sim.I("Frame"),raw.I("Frame")) ||
           sim.I("CommandReadback")!=1 || sim.I("TravelReadback")!=1 ||
           !HasRows(sim,"Battles") || !HasRows(sim,"Travel") || !HasRows(sim,"Armies"))return null;
        if(!locked){
            if(sim.List("Battles").Any())return null;
        }else{
            if(sim.List("Battles").ToArray() is not [var fight] ||
               JoinedNumber(fight.P("Id"))!=d.Battle || fight.S("State")!="Confirmation" ||
               fight.S("Role")!=role || fight.P("Round").D()!=-1 || fight.I("MaxRound")!=d.Limit ||
               !HasRows(fight,"Units") || !fight.List("Units").Any() ||
               fight.List("Units").Any(u=>u.S("State")!="BeforeBattle") ||
               !UniquePositive(fight.List("Units").Select(u=>JoinedNumber(u.P("Id")))))return null;
            var ctl=fight.P("Controls");
            if(!OwnCommandState(fight,ctl,seat) || ctl.I("Turn")!=0 || !FieldFalse(ctl,"Automatic") ||
               !FieldFalse(ctl,"Confirmation") || !FieldFalse(ctl,"Deployment"))return null;
        }
        bool Here(J x)=>x.I("Column")==at%scope.Width && x.I("Row")==at/scope.Width;
        J At(J parent,string list,Func<J,bool> here)=>
            parent.List(list).Where(x=>here(x) || x.P("Id").Value()==id).Take(2).ToArray() is [var hit] &&
            JoinedNumber(hit.P("Id"))==id && here(hit)?hit:default;
        var army=At(sim,"Armies",Here);
        var travel=At(sim,"Travel",Here);
        var projected=At(side,"OwnArmies",x=>x.I("TileIndex")==at);
        if(army.S("State")!="Idle" || army.I("OwnerEmpireIndex")!=seat || projected.S("State")!="Idle" ||
           projected.P("IsLocked").ValueKind!=(locked?JsonValueKind.True:JsonValueKind.False) ||
           travel.I("Viewer")!=seat || travel.P("Active").ValueKind!=(active?JsonValueKind.True:JsonValueKind.False) ||
           projected.P("OwnerEmpireIndex").ValueKind!=JsonValueKind.Undefined && projected.I("OwnerEmpireIndex")!=seat ||
           projected.P("EmpireIndex").ValueKind!=JsonValueKind.Undefined && projected.I("EmpireIndex")!=seat)return null;
        if(active){
            int to=travel.I("Destination");
            if(to<0 || to>=(long)scope.Width*scope.Height || to==at)return null;
        }else if(travel.P("Destination").ValueKind!=JsonValueKind.Null)return null;

        var members=army.List("Units").Select(JoinedNumber).Order().ToArray();
        if(members.Length==0 || !UniquePositive(members) || members.Intersect(new[]{d.Actor,d.Selected,d.Battle}).Any() ||
           !travel.List("Units").Select(u=>JoinedNumber(u.P("Id"))).Order().SequenceEqual(members) ||
           !projected.List("Members").Select(u=>JoinedNumber(u.P("Id"))).Order().SequenceEqual(members))return null;
        var values=new List<FieldTransitUnit>(members.Length);
        foreach(string member in members){
            var direct=JoinedOne(travel,"Units","Id",member);
            var shown=JoinedOne(projected,"Members","Id",member);
            if(sim.List("Armies").SelectMany(g=>g.List("Units")).Count(u=>u.Value()==member)!=1 ||
               sim.List("Travel").SelectMany(g=>g.List("Units")).Count(u=>u.P("Id").Value()==member)!=1 ||
               side.List("OwnArmies").SelectMany(g=>g.List("Members")).Count(u=>u.P("Id").Value()==member)!=1 ||
               NativeDecimal(direct.P("Health"),scope.Scale) is not decimal health || health is <=0 or >1 ||
               NativeDecimal(shown.P("HealthRaw"),scope.Scale)!=health ||
               NativeDecimal(direct.P("Movement"),scope.Scale) is not decimal movement || movement is <0 or >1 ||
               NativeDecimal(shown.P("MovementRaw"),scope.Scale)!=movement)return null;
            values.Add(new(member,health,movement));
        }
        return values.ToArray();
    }

    // Source and receiver passage checks are populated only after the message pass.
    object MajorFieldTransitReport()
    {
        bool Signed(FieldTransitMark x,int seq,int r)=>
            calls.Where(row=>row.I("CallSequence")==seq).Take(2).ToArray() is [var c] && SignPassage(c) &&
            c.I("Turn")==x.Turn && c.I("EmpireIndex")==x.Seat && c.S("PhaseKind")=="Interactive" &&
            c.I("SubPhaseIndex")==1 && c.I("Round")==r && c.I("CallIndexWithinTurn")==r;
        bool Retained(FieldTransitMark x)=>directTargets.Count(y=>y.Order.Turn==x.Turn && y.Order.Seat==x.Seat &&
            y.Order.Round==x.Round && y.Order.Sequence==x.Call && y.Order.Frame==x.End &&
            y.Order is {Action:"create_battle",Tool:"attack",Receipt:"FullBody"} &&
            y.Evidence is {State:"Unavailable",Evidence:"NoBoundVisibleFieldPair",PeerBefore:null,PeerAfter:null})==1;
        return new{
            DiagnosticOnly=true,NewDirectCredit=0,NewReceiptCredit=0,
            Scope="Operator only. Visible contacts on both player views. No third player observation is inferred. "+
                "Input revision 1 is later than the input view and never replaces revision 0.",
            Limits="No attribution of route changes, arrival, combat, damage or outcome. No peer unit linkage to tactical ids.",
            Rows=fieldTransitMarks.Where(x=>fieldTransitMarks.Count(y=>y.Call==x.Call)==1 &&
                Retained(x) && Signed(x,x.Call,x.Round) && Signed(x,x.Receiver,x.Round+1)).Select(x=>new{
                x.Turn,x.Seat,x.Round,x.Call,x.Receiver,x.Start,x.End,x.StartObservation,x.EndObservation,
                Original="Unavailable/NoBoundVisibleFieldPair",
                Reading="DefenderRouteThenLateInactiveThenFieldConfirmation",
                Input="AsOfR0",Intermediate="SameFrameR1AfterCaptureUnlockedNoBattle",Returned="AsOfR0",
                SamePositionsAndRosters=true,UnchangedHealthAndMovement=true,ManualConfirmationPending=true,
                SourceSigned=true,ReceiverSigned=true,RouteCauseVerified=false,ArrivalVerified=false,OutcomeVerified=false
            }).ToArray()
        };
    }
}
