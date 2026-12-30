using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // A separate, non-scoring description. The signed report covers a defending
    // group. Only its main army moved, the second own army remained in place.
    sealed record WakeDefense(int ReportedDefenders,int MainArmyMembers,int OtherArmyMembers,string DestinationMarker)
    {
        public string MainArmy=>"MovedUnlockedPlayerRetreating";
        public string OtherArmy=>"SameTileUnlockedPlayerNotRetreating";
        public string NativeEvidence=>"OwnBattleRosterPositionsAndNewAftermath";
        public string NativeOrderAttribution=>"NotEstablished";
    }

    // A regular turn with only the main army has no evidence about a second formation.
    sealed record SingleDefense(int ReportedDefenders,int MainArmyMembers,string DestinationMarker)
    {
        public string MainArmy=>"MovedUnlockedPlayerRetreating";
        public string NativeEvidence=>"OwnBattleRosterPositionsAndNewAftermath";
        [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public string? RosterNotice {get;init;}
        public string NativeOrderAttribution=>"NotEstablished";
    }

    static bool WakeId(J id)=>id.ValueKind==JsonValueKind.Number && id.TryGetUInt64(out var n) && n>0;
    static bool WakeFlag(J row,string key,bool value)=>row.P(key).ValueKind==(value?JsonValueKind.True:JsonValueKind.False);

    // Called only after WithClosedWithdrawal's order, tool, effect, receipt and view digest gates.
    static TargetAssessment WakeDefenseNote(TargetAssessment prior,ActionWitness w,J row,J tool,
        SimulationWitness a,SimulationWitness b,IReadOnlyDictionary<(int,int),List<J>> timeline)
    {
        bool single=w.Phase==1 && row.S("PhaseKind")=="Interactive";
        if(prior is not {State:"Unavailable",Evidence:"NoRetainedContender",OwnWithdrawalObservation:null,
                WakeDefenseReadback:null,SingleDefenseReadback:null} ||
           !single && (w.Phase<=1 || row.S("PhaseKind")!="WakeUp") ||
           tool.P("PhaseKind").Known() && tool.S("PhaseKind")!=row.S("PhaseKind") ||
           w.Kind!="retreat_battle" || w.Order!="OrderBattleRetreat" || w.Delivery!=null ||
           w.Args.ValueKind!=JsonValueKind.Object || !UniqueKeys(w.Args) || w.Args.EnumerateObject().Count()!=2 ||
           w.Parameters.ValueKind!=JsonValueKind.Object || w.Parameters.EnumerateObject().Count()!=1 ||
           !OwnSingleActionBound(w,row,tool,0,1,"battle_command") || !DraftCancellationClock(tool,w.Before,w.After) ||
           row.S("ActionId")!=tool.S("ToolCallId") || !SuccessfulOrder(w.Primary) || !SuccessfulOrder(row) ||
           w.Primary.I("OutcomeKind")!=1 || w.Primary.S("OrderType")!=w.Order || w.Primary.S("ActionType")!=w.Kind ||
           prior.NativeBefore!=a.NativeSha256 || prior.NativeAfter!=b.NativeSha256 ||
           !WitnessPair(a,b,w.T,w.Seat,w.Before.P("Meta").I("SandboxFrame"),w.Frame) ||
           (long)a.Width*a.Height>int.MaxValue || a.Snapshot.S("Token")=="" || a.Snapshot.S("Token")!=b.Snapshot.S("Token") ||
           a.Snapshot.I("Process")<=0 || a.Snapshot.I("Process")!=b.Snapshot.I("Process"))return prior;
        string id=w.Parameters.S("battleGuid");
        var left=w.Before.P("Meta");var right=w.After.P("Meta");
        string signed=$"Your new battle report confirms withdrawal from battle {id}. "+
            "Own group Defender. Native result Defeat, Retreat. Reported rounds 0. "+
            "[Stage=AftermathConfirmed; ReportPin=check_reports; AckOrder=separate; TurnRelease=separate]";
        string submitted=row.S("VerificationMessage");
        bool detail=submitted!=signed;
        if(!PositiveId(id) || w.Args.S("battleId")!=id || w.Args.S("action")!="retreat" ||
           detail && (!single || !submitted.StartsWith(signed+" Own roster | armyId=",StringComparison.Ordinal)) ||
           w.Primary.S("VerificationMessage")!=submitted ||
           w.Body!="SUCCESS: "+submitted || VerifiedBody(tool.P("Delivery"),w.Body)!=w.Body ||
           !WakeId(left.P("EmpireGuid")) || !SameData(left.P("EmpireGuid"),right.P("EmpireGuid")) ||
           !IsReadyFlag(left,"WorldWrap") || !SameData(left.P("WorldWrap"),right.P("WorldWrap")) ||
           !(Stamp(left,"CapturedAtUtc")<Stamp(b.Snapshot,"BeganUtc")) ||
           new[]{"GameId","LoadId"}.Any(k=>left.S(k)=="" || left.S(k)!=right.S(k)) ||
           w.Before.P("Military").List("ActiveBattles").Take(2).ToArray() is not [var battle] ||
           !WakeId(battle.P("BattleGuid")) || battle.P("BattleGuid").Value()!=id ||
           !WakeId(battle.P("DefenderMainArmyGuid")) || battle.I("DefenderEmpireIndex")!=w.Seat ||
           battle.S("BattleType")!="Normal" || battle.S("BattleState")!="Confirmation" || battle.P("CurrentRound").D()!=-1 ||
           !WakeFlag(battle,"IsAmbush",false) || !WakeFlag(battle,"IsFinished",false) ||
           !WakeFlag(battle,"DefenderConfirmationReady",false) || !battle.P("Report").B("Available") ||
           battle.P("Report").S("SimulationBattleState")!="Confirmation" || battle.At("Report.RoundCount").D()!=-1 ||
           !WakeSelection(w,tool,battle,out var note,out int count))return prior;

        string main=battle.P("DefenderMainArmyGuid").Value();
        var units=battle.P("Report").List("Units").Where(x=>x.I("EmpireIndex")==w.Seat).ToArray();
        if(units.Length!=count || count<2 || units.Any(u=>!u.B("IsVisibleToViewer") || !WakeFlag(u,"IsDead",false) ||
              u.S("BattleUnitState")!="BeforeBattle" || !WakeId(u.P("ArmyGuid")) || !WakeId(u.P("UnitGuid")) ||
              !WakeId(u.P("BattleUnitGuid")) || u.P("HealthRatio").D() is not (>0 and <=1)) ||
           !UniquePositive(units.Select(u=>u.P("UnitGuid").Value())) ||
           !UniquePositive(units.Select(u=>u.P("BattleUnitGuid").Value())))return prior;
        var others=units.Select(u=>u.P("ArmyGuid").Value()).Where(g=>g!=main).Distinct().ToArray();
        int primary=units.Count(u=>u.P("ArmyGuid").Value()==main);
        if(primary<=1 || (single ? others.Length!=0 || primary!=count : others.Length!=1 || primary>=count) ||
           !WakeObservation(w.Before,a,timeline,id,note,units,false,out var first) ||
           !WakeObservation(w.After,b,timeline,id,note,units,true,out var last))return prior;
        bool missing=false;
        foreach(var actor in others.Prepend(main)){
            bool primaryArmy=actor==main;
            var members=units.Where(u=>u.P("ArmyGuid").Value()==actor).ToArray();
            if(!WakeFormation(w.Before,a,first,actor,members,false,false,out int from,out _) ||
               !WakeFormation(w.After,b,last,actor,members,true,primaryArmy,out int to,out bool gap) ||
               (from!=to)!=primaryArmy)return prior;
            if(primaryArmy)missing=gap;
        }
        string marker=missing?"MissingOnLiveTile":"PresentOnLiveTile";
        if(detail && !ExactDefenseRosterLine(w,battle,note,main,primary,missing,a,b,first,last,signed,submitted))return prior;
        if(single)return prior with {OwnWithdrawalObservation="InteractiveSingleDefenderArmyMoved",
            SingleDefenseReadback=new(count,primary,marker){RosterNotice=detail?"ExactOwnRosterAndMarker":null}};
        return prior with {OwnWithdrawalObservation="WakeDefenderMainMovedSupportStationary",
            WakeDefenseReadback=new(count,primary,count-primary,marker)};
    }

    static bool WakeSelection(ActionWitness w,J tool,J battle,out J note,out int count)
    {
        note=default;count=-1;
        string id=w.Parameters.S("battleGuid");
        var actor=battle.P("ViewerTurn");
        if(!AllNotes(w.Before) || !AllNotes(w.After) || Pins(w.Before,id).Length!=0 || Results(w.Before,id).Length!=0 ||
           Pins(w.After,id) is not [var pin] || !CurrentPin(pin,w.Seat,w.T) ||
           Results(w.After,id) is not [var n] || !UniqueKeys(n) || n.S("Status")!=pin.S("Phase") ||
           n.S("Category")!="BattleAftermath" || n.I("NotificationId")<0 || n.I("ViewerEmpireIndex")!=w.Seat ||
           n.I("ObservedAtTurn")!=w.T || n.I("FirstSeenTurn")!=w.T || !n.B("IsNewThisTurn") ||
           n.P("Turn").Known() && n.I("Turn")!=w.T || !DirectRetreatPair(w,battle,n) ||
           actor.I("EmpireIndex")!=w.Seat || actor.S("ViewerRole")!="Defender" || actor.S("OwnGroupRole")!="Defender" ||
           actor.S("BattleState")!="Confirmation" || actor.I("CurrentTurn")!=0 || actor.P("OwnRetreatInProgress").Known() ||
           new[]{"OwnContenderVerified","CanRetreatNow","PlayerControlEnabled","RequireManualBattles"}.Any(k=>!actor.B(k)) ||
           new[]{"OwnConfirmationReady","ForceAIControl","AutoDeploy"}.Any(k=>!WakeFlag(actor,k,false)) ||
           tool.At("Observation.Input").List("Selections").ToArray() is not [var from] ||
           tool.At("Observation.Returned").List("Selections").ToArray() is not [var to] ||
           from.ValueKind!=JsonValueKind.Object || from.EnumerateObject().Count()!=1 ||
           to.ValueKind!=JsonValueKind.Object || to.EnumerateObject().Count()!=1)return false;
        var first=from.P("OwnBattle");var last=to.P("OwnRetreatResult");
        if(!SameData(first.P("BattleGuid"),battle.P("BattleGuid")) ||
           new[]{"ViewerRole","OwnGroupRole","EmpireIndex","BattleState","OwnContenderVerified","CanRetreatNow",
               "PlayerControlEnabled","RequireManualBattles","OwnConfirmationReady","ForceAIControl","AutoDeploy",
               "CurrentTurn","OwnRetreatInProgress"}.Any(k=>!SameData(first.P(k),actor.P(k))) ||
           !WakeFlag(first,"IsFinished",false) || first.P("CurrentRound").D()!=-1 ||
           last.ValueKind!=JsonValueKind.Object || last.EnumerateObject().Count()!=8 ||
           !SameData(last.P("BattleGuid"),battle.P("BattleGuid")) || last.I("NotificationId")!=n.I("NotificationId") ||
           last.I("ObservedAtTurn")!=w.T || last.I("SeenInFrame")!=w.Frame || last.S("OwnGroupRole")!="Defender" ||
           last.S("VictoryType")!="Retreat" || last.S("GroupResult")!="Defeat" || last.I("NumberOfRounds")!=0)return false;

        // The participant projection deliberately omits private fields. Verify both representations
        // of each public fact; do not treat the whole payload as complete.
        var f=n.P("Fields");var p=n.P("Payload");
        bool Label(string k,string s)=>f.S(k)==s && p.S(k)==s;
        bool Number(string k,int a)=>a>=0 && p.I(k)==a && f.S(k)==a.ToString(System.Globalization.CultureInfo.InvariantCulture);
        count=p.I("DefenderUnits");
        if(!Label("OwnGroupRole","Defender") || !Label("VictoryType","Retreat") || !Label("DefenderResult","Defeat") ||
           !Number("DefenderEmpireIndex",w.Seat) || !Number("NumberOfRounds",0) || !Number("DefenderUnits",count) ||
           !Number("DefenderDeadUnits",0) || f.S("BattleGUID")!=id || !SameData(p.P("BattleGUID"),battle.P("BattleGuid")))
            return false;
        note=n;
        return true;
    }

    static bool WakeObservation(J v,SimulationWitness s,IReadOnlyDictionary<(int,int),List<J>> timeline,
        string battle,J note,J[] group,bool after,out J own)
    {
        own=default;
        int t=s.Turn,seat=s.Viewer,notice=note.I("NotificationId");
        var m=v.P("Meta");var military=v.P("Military");var native=s.Snapshot;var sim=s.Actual;
        int revision=native.I("Revision");
        if(m.I("Turn")!=t || m.I("EmpireIndex")!=seat || !m.B("IsAlive") || m.P("WorldSeed").Known() ||
           m.S("BridgeVersion")!="0.6.20" || m.I("WorldWidth")!=s.Width || m.I("WorldHeight")!=s.Height ||
           m.I("SandboxFrame")!=s.Frame || !HasRows(v,"UnavailableSections") || v.List("UnavailableSections").Any() ||
           new[]{"ActiveBattles","RetainedBattleResults","ReportAcknowledgements","VisibleForeignArmies","OwnArmies",
               "OwnSquadrons"}.Any(k=>!HasRows(military,k)) || military.List("RetainedBattleResults").Any() ||
           military.List("ActiveBattles").Count()!=(after?0:1) ||
           v.P("EventsAndNotifications").List("RecentNotifications").Any(n=>n.I("ViewerEmpireIndex")!=seat ||
               n.I("ObservedAtTurn")!=t || n.I("NotificationId")<0 || !after && n.I("NotificationId")==notice ||
               n.I("NotificationId")!=notice && (n.At("Fields.BattleGUID").Value()==battle || n.At("Payload.BattleGUID").Value()==battle)) ||
           native.I("Turn")!=t || native.I("Frame")!=s.Frame || native.I("DetailSchema")!=3 || native.I("One")!=s.Scale ||
           native.S("Game")!=m.S("GameId") || native.S("Load")!=m.S("LoadId") || native.I("Tiles")!=(long)s.Width*s.Height ||
           new[]{"CommandReadback","TravelReadback","PersonalReadback"}.Any(k=>native.I(k)!=1 || sim.I(k)!=1) ||
           Stamp(m,"CapturedAtUtc") is not {} captured || Stamp(native,"BeganUtc") is not {} began ||
           Stamp(native,"Utc") is not {} end || began>end || end>captured ||
           !timeline.TryGetValue((t,s.Frame),out var samples) || revision<0 || revision>=samples.Count ||
           RevisionFor(samples,captured)!=revision || samples[revision].GetRawText()!=native.GetRawText() ||
           native.List("Seats").Where(x=>x.I("Seat")==seat).ToArray() is not [var supplied] ||
           !supplied.B("IsAlive") || !HasRows(supplied,"OwnArmies") || !UniqueKeys(supplied) ||
           supplied.P("Simulation").ValueKind!=JsonValueKind.Object || sim.ValueKind!=JsonValueKind.Object ||
           !Digest(sim.GetRawText()).Same(s.NativeSha256) ||
           !Digest(supplied.P("Simulation").GetRawText()).Same(s.NativeSha256) ||
           new[]{"Battles","Aftermath","Armies","Travel"}.Any(k=>!HasRows(sim,k)))return false;
        own=supplied;
        var reports=sim.List("Aftermath").ToArray();
        if(reports.Any(x=>x.I("Viewer")!=seat || !x.B("Contender") || x.I("Notice")<0 || !WakeId(x.P("Battle"))) ||
           reports.Select(x=>x.I("Notice")).Distinct().Count()!=reports.Length)return false;
        var relevant=reports.Where(x=>x.P("Battle").Value()==battle || x.I("Notice")==notice).ToArray();
        if(after)
            return !sim.List("Battles").Any() && relevant is [var result] && result.P("Battle").Value()==battle &&
                result.I("Notice")==notice && result.I("Rounds")==0 && result.S("State")==note.S("Status") &&
                WakeFlag(result,"Obsolete",false) && result.P("OwnWithdrawal").ValueKind==JsonValueKind.Undefined;

        if(relevant.Length!=0 || sim.List("Battles").Take(2).ToArray() is not [var prior] ||
           !WakeId(prior.P("Id")) || prior.P("Id").Value()!=battle || prior.S("State")!="Confirmation" ||
           prior.S("Role")!="Defender" || prior.P("Round").D()!=-1 || !OwnCommandState(prior,prior.P("Controls"),seat) ||
           prior.P("Controls").I("Turn")!=0 || !WakeFlag(prior.P("Controls"),"Confirmation",false) ||
           !WakeFlag(prior.P("Controls"),"Automatic",false) || prior.List("Units").Count()!=group.Length)return false;
        foreach(var u in group){
            var actor=Identified(prior,"Units",u.P("BattleUnitGuid").Value());
            if(!WakeId(actor.P("Id")) || actor.S("State")!="BeforeBattle" ||
               NativeDecimal(actor.P("UnitHealth"),s.Scale)!=u.P("HealthRatio").D())return false;
        }
        return true;
    }

    static bool WakeFormation(J v,SimulationWitness s,J side,string id,J[] people,bool after,bool moves,
        out int tile,out bool gap)
    {
        tile=-1;gap=false;
        var military=v.P("Military");var sim=s.Actual;var map=v.P("Map");
        if(people.Length==0 ||
           military.List("OwnArmies").Where(r=>r.P("ArmyGuid").Value()==id).Take(2).ToArray() is not [var army] ||
           !WakeId(army.P("ArmyGuid")) || army.I("OwnerEmpireIndex")!=s.Viewer || army.S("State")!="Idle" ||
           army.I("UnitsTotalCount")!=people.Length || !army.P("OwnCondition").B("OwnRosterVerified") ||
           !WakeFlag(army,"IsLocked",!after) || !WakeFlag(army.P("OwnCondition"),"IsLockedByBattle",!after) ||
           !WakeFlag(army,"IsRetreating",moves) || !WakeFlag(army,"IsAutoExplore",false) ||
           !WakeFlag(army.P("OwnCondition"),"CanFurtherGoToAction",false) || army.P("GoToDestinationTurn").Known())
            return false;

        var raw=Identified(sim,"Armies",id);var route=Identified(sim,"Travel",id);var outer=Identified(side,"OwnArmies",id);
        int at=TileOf(raw,s);
        if(at<0 || !ExactSite(raw,army,s.Width,s.Height) || outer.I("TileIndex")!=at ||
           !WakeId(raw.P("Id")) || !WakeId(route.P("Id")) || !WakeId(outer.P("Id")) ||
           raw.S("State")!="Idle" || outer.S("State")!="Idle" || !TravelStamp(route,army,s.Viewer,s.Width,s.Height) ||
           !WakeFlag(route,"Active",false) || army.I("TerritoryIndex")<0 || !map.B("HexTilesIncluded") ||
           military.List("OwnArmies").Count(r=>r.I("TileIndex")==at)!=1 ||
           military.List("VisibleForeignArmies").Any(r=>r.I("TileIndex")==at || r.P("ArmyGuid").Value()==id) ||
           map.List("ExploredHexTiles").Where(h=>h.I("TileIndex")==at ||
               h.I("Column")==army.I("Column") && h.I("Row")==army.I("Row")).Take(2).ToArray() is not [var cell] ||
           cell.I("TileIndex")!=at || cell.S("VisibilityState")!="LiveVisible" ||
           cell.I("Column")!=at%s.Width || cell.I("Row")!=at/s.Width || cell.I("TerritoryIndex")!=army.I("TerritoryIndex") ||
           cell.P("VisibleArmyGuid").ValueKind!=JsonValueKind.Number || !cell.P("VisibleArmyGuid").TryGetUInt64(out var flag) ||
           flag==0 && !moves || flag!=0 && !SameData(cell.P("VisibleArmyGuid"),army.P("ArmyGuid")) ||
           map.List("ExploredHexTiles").Any(h=>h.I("TileIndex")!=at && h.P("VisibleArmyGuid").Value()==id))return false;
        foreach(string k in new[]{"VisibleMask","ExploredMask"})
            if(side.P(k).ValueKind!=JsonValueKind.String || !side.P(k).TryGetBytesFromBase64(out var bytes) ||
               bytes.Length!=((long)s.Width*s.Height+7)/8 || (bytes[at>>3]&(1<<(at&7)))==0)return false;

        if(army.List("Units").Count()!=people.Length || raw.List("Units").Count()!=people.Length ||
           route.List("Units").Count()!=people.Length || outer.List("Members").Count()!=people.Length)return false;
        foreach(var u in people){
            string unit=u.P("UnitGuid").Value();
            var travel=Identified(route,"Units",unit);var displayed=Identified(outer,"Members",unit);
            if(army.List("Units").Where(x=>x.P("UnitGuid").Value()==unit).Take(2).ToArray() is not [var shown] ||
               !WakeId(shown.P("UnitGuid")) || !WakeId(displayed.P("Id")) || !WakeId(travel.P("Id")) ||
               raw.List("Units").Count(x=>WakeId(x) && x.Value()==unit)!=1 ||
               military.List("OwnArmies").SelectMany(x=>x.List("Units")).Count(x=>x.P("UnitGuid").Value()==unit)!=1 ||
               military.List("OwnSquadrons").SelectMany(x=>x.List("Units")).Any(x=>x.P("UnitGuid").Value()==unit) ||
               sim.List("Armies").SelectMany(x=>x.List("Units")).Count(x=>x.Value()==unit)!=1 ||
               sim.List("Travel").SelectMany(x=>x.List("Units")).Count(x=>x.P("Id").Value()==unit)!=1 ||
               side.List("OwnArmies").SelectMany(x=>x.List("Members")).Count(x=>x.P("Id").Value()==unit)!=1 ||
               NativeDecimal(travel.P("Health"),s.Scale) is not decimal hp || hp is <=0 or >1 ||
               NativeDecimal(displayed.P("HealthRaw"),s.Scale)!=hp || shown.P("HealthRatio").D()!=hp ||
               !after && u.P("HealthRatio").D()!=hp ||
               NativeDecimal(travel.P("Movement"),s.Scale) is not decimal mp || mp is <0 or >1 ||
               NativeDecimal(displayed.P("MovementRaw"),s.Scale)!=mp || shown.P("MovementRatioExact").D()!=mp)return false;
        }
        tile=at;gap=flag==0;
        return true;
    }
}
