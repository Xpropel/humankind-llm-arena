using J=System.Text.Json.JsonElement;
using System.Text.Json;
using static Source;

internal sealed partial class Trial
{
    // An event receipt binds this command to the generated battle id.
    // The independent witness reads the attacker's contender, never a
    // second player's ledger. Only the player's own report maps members.
    sealed record OwnSiegeObservation(string Battle,string Army,int InputObservation,int ReturnedObservation,
        int BeforeRevision,int AfterRevision,int Members,int Participants,int Receiver)
    {
        public bool EventBound=>true;
        public string Phase=>"Siege";
        public string Role=>"Attacker";
        public string UnitLink=>"OwnReportOnly";
        public bool FirstDecisionPending=>true;
        public string SelectionEvidence=>"VisibleBoroughAndOwnDispatchEvent";
        public bool NativeTargetIdentity=>false;
        public bool NativeDefenderVerified=>false;
        public bool CombatRoundVerified=>false;
        public bool AssaultVerified=>false;
        public bool OutcomeVerified=>false;
    }

    bool OwnSiegeSamples(ActionWitness w,SiegeOpening d,SimulationWitness a,SimulationWitness b)
    {
        if(!WitnessPair(a,b,w.T,w.Seat,w.Before.At("Meta.SandboxFrame").GetInt32(),w.Frame) ||
           !(Stamp(w.Before.P("Meta"),"CapturedAtUtc")<Stamp(b.Snapshot,"BeganUtc")))return false;
        foreach(bool after in new[]{false,true}){
            var f=after?b:a;var raw=f.Snapshot;var sim=f.Actual;
            var v=after?w.After:w.Before;var m=v.P("Meta");int rev=raw.I("Revision");
            if(!revisions.TryGetValue((w.T,f.Frame),out var timeline) || rev<0 || rev>=timeline.Count ||
               RevisionFor(timeline,Stamp(m,"CapturedAtUtc"))!=rev || !raw.Equals(timeline[rev]) ||
               Digest(sim.GetRawText())!=f.NativeSha256)return false;
            // A duplicate used frame must corroborate the same own opening.
            // Later samples are excluded, even when they would support it.
            for(int i=0;i<=rev;i++){
                var q=timeline[i];
                if(q.List("Seats").Where(x=>x.I("Seat")==w.Seat).Take(2).ToArray() is not [var own] ||
                   !own.P("Simulation").Known() || i==rev && Digest(own.P("Simulation").GetRawText())!=f.NativeSha256 ||
                   i>0 && !(Stamp(timeline[i-1],"Utc")<Stamp(q,"BeganUtc")) ||
                   !OwnSiegeFrame(w,d,f,after,i,q,own))return false;
            }
        }
        return true;
    }

    static bool OwnSiegeFrame(ActionWitness w,SiegeOpening d,SimulationWitness f,bool after,int index,J raw,J side)
    {
        var v=after?w.After:w.Before;var m=v.P("Meta");var sim=side.P("Simulation");
        if(raw.I("Revision")!=index || !PublishedAt(sim.I("Frame"),f.Frame) || sim.I("Seat")!=w.Seat ||
           after && !(Stamp(w.Before.P("Meta"),"CapturedAtUtc")<Stamp(raw,"BeganUtc")) ||
           f.Width!=m.I("WorldWidth") || f.Height!=m.I("WorldHeight") ||
           f.Scale!=v.At("Economy.FixedPointScale").D() || raw.I("One")!=f.Scale ||
           raw.S("Game")!=m.S("GameId") || raw.S("Load")!=m.S("LoadId") ||
           raw.I("Turn")!=w.T || raw.I("Frame")!=f.Frame || raw.I("Tiles")!=(long)f.Width*f.Height ||
           raw.I("DetailSchema")!=3 || TravelVersion(raw)!=1 || sim.I("TravelReadback")!=1 ||
           sim.I("CommandReadback")!=1 || !HasRows(sim,"Battles") ||
           !(Stamp(raw,"BeganUtc")<=Stamp(raw,"Utc") && Stamp(raw,"Utc")<=Stamp(m,"CapturedAtUtc")) ||
           side.I("Seat")!=w.Seat || !UniqueKeys(side) || !UniqueKeys(raw) || !UniqueKeys(sim))return false;
        foreach(string property in new[]{"VisibleMask","ExploredMask"}){
            var bytes=side.P(property);
            if(bytes.ValueKind!=JsonValueKind.String || !bytes.TryGetBytesFromBase64(out var mask) || mask==null ||
               mask.Length!=(raw.I("Tiles")+7L)/8 || new[]{d.Origin,d.Site}.Any(t=>(mask[t/8]&(1<<(t%8)))==0))return false;
        }
        var army=JoinedOne(sim,"Armies","Id",d.Army);var travel=JoinedOne(sim,"Travel","Id",d.Army);
        var own=JoinedOne(v.P("Military"),"OwnArmies","ArmyGuid",d.Army);
        var seen=JoinedOne(side,"OwnArmies","Id",d.Army);
        if(!UniqueKeys(army) || !UniqueKeys(seen) || !UniqueKeys(travel) || TileOf(army,f)!=d.Origin || army.S("State")!="Idle" || army.S("State")!=own.S("State") ||
           !TravelStamp(travel,own,w.Seat,f.Width,f.Height) || !FieldFalse(travel,"Active") ||
           seen.I("TileIndex")!=d.Origin || seen.P("IsLocked").ValueKind!=own.P("IsLocked").ValueKind ||
           !army.List("Units").Select(JoinedNumber).Order().SequenceEqual(d.Members) ||
           !seen.List("Members").Select(x=>JoinedNumber(x.P("Id"))).Order().SequenceEqual(d.Members) ||
           !travel.List("Units").Select(x=>JoinedNumber(x.P("Id"))).Order().SequenceEqual(d.Members) ||
           d.Members.Any(k=>sim.List("Armies").SelectMany(g=>g.List("Units")).Count(x=>x.Value()==k)!=1 ||
             sim.List("Travel").SelectMany(g=>g.List("Units")).Count(u=>u.P("Id").Value()==k)!=1))return false;
        if(!after)return !sim.List("Battles").Any();
        foreach(var group in d.Reported.GroupBy(r=>JoinedNumber(r.P("ArmyGuid")))){
            var ids=group.Select(o=>JoinedNumber(o.P("UnitGuid"))).Order();
            var formation=JoinedOne(sim,"Armies","Id",group.Key);
            if(!UniqueKeys(formation) || !formation.List("Units").Select(JoinedNumber).Order().SequenceEqual(ids) ||
               ids.Any(k=>sim.List("Armies").SelectMany(g=>g.List("Units")).Count(x=>x.Value()==k)!=1))return false;
        }
        if(sim.List("Battles").ToArray() is not [var battle] || JoinedNumber(battle.P("Id"))!=d.Battle ||
           battle.S("State")!="Siege" || battle.S("Role")!="Attacker" || battle.I("MaxRound")!=d.RoundLimit ||
           NoRound(battle,"Siege",v.P("Military").List("ActiveBattles").Single().P("CurrentRound"))!="NativeSentinel")return false;
        var controls=battle.P("Controls");
        if(!UniqueKeys(battle) || !UniqueKeys(controls) || !OwnCommandState(battle,controls,w.Seat) ||
           controls.I("Turn")!=0 || controls.I("EndRoundCount")!=0 ||
           !new[]{"Automatic","Confirmation","Deployment","WantsSiege"}.All(k=>FieldFalse(controls,k)) ||
           !battle.List("Units").Select(o=>JoinedNumber(o.P("Id"))).Order().SequenceEqual(
              d.Reported.Select(q=>JoinedNumber(q.P("BattleUnitGuid"))).Order()))return false;
        foreach(var row in d.Reported){
            var unit=JoinedOne(battle,"Units","Id",JoinedNumber(row.P("BattleUnitGuid")));
            int hp=unit.I("UnitHealth");
            if(!UniqueKeys(unit) || unit.S("State")!="BeforeBattle" || unit.P("Column").D() is not <0 ||
               unit.P("Row").D() is not <0 || hp<=0 || hp>f.Scale ||
               row.P("HealthRatio").D()!=(decimal)hp/f.Scale)return false;
        }
        return true;
    }

    static bool OwnSiegeReply(ActionWitness w,J tool,SiegeOpening d)
    {
        string verified=w.Primary.S("VerificationMessage");
        string options=$"Options via `siege_command(battleId=\"{d.Battle}\", action=<continue|assault|abandon>)`.";
        string header=$"Siege verified for army {d.Army} in battleId={d.Battle} (Siege). "+options;
        var battle=w.After.P("Military").List("ActiveBattles").Single();
        var siege=w.After.P("Military").List("ActiveSieges").Single();
        int peer=battle.I("DefenderEmpireIndex"),width=w.After.P("Meta").I("WorldWidth");
        static bool PublicLabel(string label)=>System.Text.RegularExpressions.Regex.IsMatch(label,
            @"\A[A-Za-z0-9 _'-]{1,96}\z") && !string.IsNullOrWhiteSpace(label);
        if(w.Delivery!=null || VerifiedBody(tool.P("Delivery"),w.Body)!=w.Body ||
           !UniqueKeys(tool.P("Delivery")) || tool.At("Delivery.MovementAlert").Known() ||
           w.After.P("Diplomacy").List("MajorRelations").Where(q=>q.I("OtherEmpireIndex")==peer).Take(2).ToArray() is not [var other] ||
           !UniqueKeys(other) || !PublicLabel(other.S("OtherEmpireName")) || w.Body.Contains(w.Primary.S("EngagementReceipt"),StringComparison.OrdinalIgnoreCase))return false;
        string banner=$"- **[NEW ACTIVE BATTLE ALERT]** `battleId=\"{d.Battle}\"` @ ({d.Origin%width},{d.Origin/width}) "+
            $"(State=`Siege`, Attacker=E{w.Seat} (You) vs Defender=E{peer} ({other.S("OtherEmpireName")})). "+options;
        if(verified!=header+"\n"+banner)return false;
        string signed="SUCCESS: "+verified;
        if(w.Body==signed)return true;
        string town=siege.S("SettlementName");
        return PublicLabel(town) && w.Body==signed+$"\n- **[LIVE SIMULTANEOUS-TURN ACTIVE SIEGE ALERT]** {town}. "+options;
    }

    TargetAssessment VisibleSiegeOpening(J order,J tool,ActionWitness w,TargetAssessment ev)
    {
        if(ev is not {State:"OutsideScope",Evidence:"NoDirectRule",Pre:{Length:64},Post:{Length:64},
              NativeBefore:{Length:64},NativeAfter:{Length:64}} ||
           ev.Pre.Same(ev.Post) || ev.NativeBefore.Same(ev.NativeAfter) ||
           !WholeObject(order.P("Parameters"),3) || !OwnSingleActionBound(w,order,tool,0,1,"attack") || !SuccessfulOrder(order) || !Dispatched(order) ||
           order.S("ActionId")!=tool.S("ToolCallId") || !DraftCancellationClock(tool,w.Before,w.After) ||
           ReadOwnSiege(w) is not {} d ||
           order.P("SubmittedVisibleSettlement").ValueKind!=JsonValueKind.Undefined &&
              !SameData(order.P("SubmittedVisibleSettlement"),w.Primary.P("SubmittedVisibleSettlement")) ||
           new[]{"SubmittedTargetKind","SubmittedTargetTile","EngagementReceipt","VerificationMessage"}
                .Any(k=>!SameData(order.P(k),w.Primary.P(k))) ||
           orders.Count(x=>x.I("Turn")==w.T && x.I("EmpireIndex")==w.Seat &&
              (x.S("ActionId")==order.S("ActionId") || x.S("ReceiptId")==order.S("ReceiptId") ||
               x.S("ToolCallId")==order.S("ToolCallId") || x.S("EngagementReceipt")==order.S("EngagementReceipt")))!=1 ||
           !attemptLinks.TryGetValue(order,out var links) || links is not [{Slot:0,Count:1,State:"ExactToolBody"} hit] ||
           hit.Call!=tool.I("ProviderCallSequence") || hit.Digest!=Digest(order.S("ReceiptId")) ||
           !deploymentReaders.TryGetValue(tool,out int receiver) || receiver<=hit.Call || !OwnSiegeReply(w,tool,d))return ev;
        var obs=tool.P("Observation");
        if(!UniqueKeys(obs) || !UniqueKeys(obs.P("Input")) || !UniqueKeys(obs.P("Returned")) ||
           obs.List("ActionIds").Single().ValueKind!=JsonValueKind.String ||
           !directByView.TryGetValue(ev.Pre,out var a) || !directByView.TryGetValue(ev.Post,out var b) ||
           a.NativeSha256!=ev.NativeBefore || b.NativeSha256!=ev.NativeAfter || !OwnSiegeSamples(w,d,a,b))return ev;
        var proof=new OwnSiegeObservation(d.Battle,d.Army,w.Before.P("Meta").I("SeatObservationSequence"),
            w.After.P("Meta").I("SeatObservationSequence"),a.Snapshot.I("Revision"),b.Snapshot.I("Revision"),
            d.Members.Length,d.Reported.Length,receiver);
        return ev with{State="Match",Evidence="OwnAttackerSiegeCreated",OwnSiegeReadback=proof};
    }
}
