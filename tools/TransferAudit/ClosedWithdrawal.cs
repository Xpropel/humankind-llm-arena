using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // A disappearing contender, movement and a result never identify the sender
    // of the native order. Add an optional diagnostic, never an eligibility flag.
    TargetAssessment WithClosedWithdrawal(ActionWitness w,J row,J tool,int ordinal,int count,
        J pre,J post,int begin,TargetAssessment evidence)
    {
        if(evidence is not {State:"Unavailable",Evidence:"NoRetainedContender"} ||
            w.Kind!="retreat_battle" || w.Order!="OrderBattleRetreat" || w.Delivery!=null ||
            ordinal!=0 || count!=1 || !AttemptIds(row,tool,w.Phase,ordinal,count) || tool.S("ToolName")!="battle_command" ||
            !tool.B("Succeeded") || tool.I("VerifiedActions")!=1 || tool.P("PendingVerification").ValueKind!=JsonValueKind.False ||
            row.S("Outcome")!="Applied" || row.S("ActionType")!=w.Kind || row.S("OrderType")!=w.Order ||
            row.S("ActionId")!=w.Primary.S("ActionId") || row.I("Turn")!=w.T || row.I("EmpireIndex")!=w.Seat ||
            row.I("Round")!=w.Round || !OrderedPairs(row.P("Parameters"),w.Parameters) ||
            w.Args.ValueKind!=JsonValueKind.Object || !UniqueKeys(w.Args) || w.Args.EnumerateObject().Count()!=2 ||
            tool.S("ArgumentsJson").Trim()!=w.Args.GetRawText() || w.Args.S("action")!="retreat" ||
            w.Parameters.EnumerateObject().Count()!=1 || !SuccessfulOrder(row) || !SuccessfulOrder(w.Primary) ||
            w.Primary.S("ActionType")!=w.Kind || w.Primary.S("OrderType")!=w.Order || w.Primary.I("OutcomeKind")!=1 ||
            !UniqueKeys(w.Primary) || w.Primary.EnumerateObject().Any(x=>x.Value.Known() &&
                (x.Name.StartsWith("Observed",StringComparison.Ordinal) || x.Name.StartsWith("Submitted",StringComparison.Ordinal) ||
                    x.Name is "EngagementReceipt" or "PathResultStatus")) ||
            !directByView.TryGetValue(pre.S("Sha256"),out var a) || !directByView.TryGetValue(post.S("Sha256"),out var b) ||
            pre.S("Sha256")!=evidence.Pre || post.S("Sha256")!=evidence.Post || pre.I("Seq")<0 || pre.I("Seq")>=post.I("Seq") ||
            a.NativeSha256!=evidence.NativeBefore || b.NativeSha256!=evidence.NativeAfter)return evidence;
        var facts=checks.Skip(begin).ToArray();
        bool Good(string stage,string key)=>facts.Where(x=>x.Stage==stage && x.Key=="retreat."+key &&
            x.Turn==w.T && x.Seat==w.Seat && x.Round==w.Round && x.Frame==w.Frame).ToArray() is [{Status:"Match"}];
        if(!new[]{"Bound","Available","NewEvidence","Withdrawal"}.All(x=>Good("GameEffect",x)) ||
            !new[]{"Battle","Role","Rounds"}.All(x=>Good("FeedbackFacts",x)) ||
            facts.Any(x=>x.Stage is "GameEffect" or "FeedbackFacts" && x.Status!="Match"))return evidence;
        if((w.Before.P("Military").List("ActiveBattles").Any(x=>x.I("AttackerEmpireIndex")<0) ||
            Results(w.After,w.Parameters.S("battleGuid")).Any(n=>n.P("ParticipantVerdictNotificationId").Known())) &&
           !OwnSingleActionBound(w,row,tool,ordinal,count,"battle_command"))return evidence;
        string? diagnostic=ClosedWithdrawal(w,tool,a,b);
        if(diagnostic==null && (w.Phase>1 && row.S("PhaseKind")=="WakeUp" ||
           w.Phase==1 && row.S("PhaseKind")=="Interactive") &&
           attemptLinks.TryGetValue(row,out var links) && links is [{Slot:0,Count:1,State:"ExactToolBody"} link] &&
           link.Call==tool.I("ProviderCallSequence") && link.Digest==Digest(row.S("ReceiptId")) &&
           orders.Count(x=>x.I("Turn")==w.T && x.I("EmpireIndex")==w.Seat &&
               (x.S("ActionId")==row.S("ActionId") || x.S("ToolCallId")==row.S("ToolCallId") ||
                x.S("ReceiptId")==row.S("ReceiptId")))==1)
            return WakeDefenseNote(evidence,w,row,tool,a,b,revisions);
        return diagnostic==null?evidence:evidence with{OwnWithdrawalObservation=diagnostic};
    }

    string? ClosedWithdrawal(ActionWitness w,J tool,SimulationWitness a,SimulationWitness b)
    {
        var before=w.Before;var after=w.After;var left=before.P("Meta");var right=after.P("Meta");
        string battle=w.Parameters.S("battleGuid");int seat=w.Seat,t=w.T;
        var o=tool.P("Observation");var d=tool.P("Delivery");
        bool No(J j,string name)=>j.P(name).ValueKind==JsonValueKind.False;
        bool Id(J x,string key,string expected)=>x.P(key).ValueKind==JsonValueKind.Number &&
            x.P(key).TryGetUInt64(out var v) && v>0 && x.P(key).Value()==expected;
        if(!WitnessPair(a,b,t,seat,left.I("SandboxFrame"),w.Frame) || w.Frame!=right.I("SandboxFrame") ||
            (long)a.Width*a.Height>int.MaxValue || !PositiveId(battle) || w.Args.P("battleId").Value()!=battle ||
            !PositiveId(left.P("EmpireGuid").Value()) || !SameData(left.P("EmpireGuid"),right.P("EmpireGuid")) ||
            !IsReadyFlag(left,"WorldWrap") || !SameData(left.P("WorldWrap"),right.P("WorldWrap")) ||
            new[]{"GameId","LoadId","BridgeVersion"}.Any(k=>left.S(k)=="" || left.S(k)!=right.S(k)) ||
            left.I("SeatObservationSequence")<1 || right.I("SeatObservationSequence")<=left.I("SeatObservationSequence") ||
            Stamp(left,"CapturedAtUtc") is not {} first || !(first<Stamp(b.Snapshot,"BeganUtc")) ||
            o.I("EmpireIndex")!=seat || o.I("Turn")!=t || o.S("GameId")!=left.S("GameId") || o.S("LoadId")!=left.S("LoadId") ||
            o.List("ActionIds").ToArray() is not [var action] || action.Value()!=w.Primary.S("ActionId") ||
            !AllNotes(before) || !AllNotes(after) ||
            before.P("Military").List("ActiveBattles").Take(2).ToArray() is not [var old] ||
            !Id(old,"BattleGuid",battle) || old.S("BattleType")!="Normal" || !No(old,"IsFinished") || !No(old,"IsAmbush") ||
            old.I("DefenderEmpireIndex")!=seat || old.I("AttackerEmpireIndex")==seat || old.S("BattleState")!="Confirmation" ||
            old.P("CurrentRound").D()!=-1 || !old.P("Report").B("Available") ||
            old.P("Report").List("Units").Where(x=>x.I("EmpireIndex")==seat).Take(2).ToArray() is not [var subject])return null;
        var turn=old.P("ViewerTurn");
        string army=old.P("DefenderMainArmyGuid").Value(),member=subject.P("UnitGuid").Value();
        string actor=subject.P("BattleUnitGuid").Value();
        if(!Id(old,"DefenderMainArmyGuid",army) || !Id(subject,"UnitGuid",member) || !Id(subject,"ArmyGuid",army) ||
            !Id(subject,"BattleUnitGuid",actor) || !subject.B("IsVisibleToViewer") || !No(subject,"IsDead") ||
            turn.S("ViewerRole")!="Defender" || turn.S("OwnGroupRole")!="Defender" || turn.I("CurrentTurn")!=0 ||
            turn.I("EmpireIndex")!=seat || turn.S("BattleState")!="Confirmation" || !turn.B("OwnContenderVerified") ||
            !No(old,"DefenderConfirmationReady") || !No(turn,"OwnConfirmationReady") ||
            !turn.B("CanRetreatNow") || !turn.B("PlayerControlEnabled") || !No(turn,"ForceAIControl") || !No(turn,"AutoDeploy") ||
            turn.P("OwnRetreatInProgress").Known() || after.P("Military").List("ActiveBattles").Any() ||
            Results(before,battle).Length!=0 || Pins(before,battle).Length!=0 || Results(after,battle) is not [var note] ||
            Pins(after,battle) is not [var pin] || !CurrentPin(pin,seat,t) || pin.S("Phase")!=note.S("Status") ||
            note.I("ViewerEmpireIndex")!=seat || note.I("ObservedAtTurn")!=t || note.I("FirstSeenTurn")!=t ||
            !note.B("IsNewThisTurn") || note.S("Category")!="BattleAftermath" || note.I("NotificationId")<0 ||
            note.P("Turn").Known() && note.I("Turn")!=t)return null;
        bool linked=note.P("ParticipantVerdictNotificationId").Known();
        if(linked && !DirectRetreatPair(w,old,note))return null;
        int notice=note.I("NotificationId");
        var fields=note.P("Fields");var payload=note.P("Payload");
        bool Label(string key,string value)=>fields.S(key)==value && payload.S(key)==value;
        bool Count(string key,int value)=>fields.S(key)==value.ToString() && payload.I(key)==value;
        bool Flag(string key)=>bool.TryParse(fields.S(key),out var value) && !value && No(payload,key);
        if(!UniqueKeys(note) || fields.S("BattleGUID")!=battle || !Id(payload,"BattleGUID",battle) ||
            !Label("OwnGroupRole","Defender") || !Label("VictoryType","Retreat") || !Label("DefenderResult","Defeat") ||
            !Count("DefenderEmpireIndex",seat) || !Count("NumberOfRounds",0) ||
            !Count("DefenderUnits",1) || !Count("DefenderDeadUnits",0) || !Flag("WasSiege") || !Flag("WasAmbush") ||
            fields.P("AttackerResult").Known() || payload.P("AttackerResult").Known())return null;

        bool withheld=old.I("AttackerEmpireIndex")<0;
        if((withheld || linked) && !RetreatSeatReadback(w,tool,a,b,old,subject,note,army,member,linked))return null;

        int Endpoint(J v,SimulationWitness s,bool end,out J verdict)
        {
            verdict=default;
            var m=v.P("Meta");var own=v.P("Military");var sim=s.Actual;var sample=s.Snapshot;
            string side=end?"Returned":"Input";var obs=o.P(side);
            var notices=v.P("EventsAndNotifications");
            int rev=sample.I("Revision");
            if(m.I("WorldWidth")!=s.Width || m.I("WorldHeight")!=s.Height || m.I("Turn")!=t ||
                m.I("EmpireIndex")!=seat || !m.B("IsAlive") || m.P("WorldSeed").Known() ||
                !HasRows(v,"UnavailableSections") || v.List("UnavailableSections").Any() ||
                !HasRows(own,"ActiveBattles") || !HasRows(own,"RetainedBattleResults") ||
                own.List("RetainedBattleResults").Any(x=>!x.Known() || x.P("BattleGuid").Value()==battle) ||
                !HasRows(own,"ReportAcknowledgements") || !HasRows(notices,"RecentNotifications") ||
                notices.List("RecentNotifications").Any(x=>x.I("ViewerEmpireIndex")!=seat || x.I("ObservedAtTurn")!=t ||
                    x.I("NotificationId")<0 || !linked && x.S("Category")=="BattleLost" && x.I("FirstSeenTurn")==t ||
                    !end && x.I("NotificationId")==notice || x.I("NotificationId")!=notice &&
                    (x.At("Fields.BattleGUID").Value()==battle || x.At("Payload.BattleGUID").Value()==battle)) ||
                d.I(side+"Frame")!=s.Frame || o.I(side+"Frame")!=s.Frame ||
                d.I(side+"Observation")!=m.I("SeatObservationSequence") ||
                Stamp(m,"CapturedAtUtc")!=Stamp(d,side+"CapturedAtUtc") || !HasRows(obs,"UnavailableSections") ||
                obs.List("UnavailableSections").Any() || obs.List("Selections").Take(2).ToArray() is not [var choice] ||
                sample.I("Frame")!=s.Frame || sample.I("Turn")!=t || sample.I("DetailSchema")!=3 ||
                sample.S("Game")!=m.S("GameId") || sample.S("Load")!=m.S("LoadId") || sample.I("One")!=s.Scale ||
                sample.I("Tiles")!=(long)s.Width*s.Height || (long)s.Frame+1!=sim.I("Frame") ||
                sample.I("PersonalReadback")!=1 || sim.I("PersonalReadback")!=1 ||
                sample.I("CommandReadback")!=1 || sim.I("CommandReadback")!=1 || !UniqueKeys(sim) ||
                !HasRows(sim,"Aftermath") || !HasRows(sim,"Battles") ||
                !revisions.TryGetValue((t,s.Frame),out var timeline) || rev<0 || rev>=timeline.Count ||
                RevisionFor(timeline,Stamp(m,"CapturedAtUtc"))!=rev || timeline[rev].GetRawText()!=sample.GetRawText() ||
                sample.List("Seats").Where(x=>x.I("Seat")==seat).Take(2).ToArray() is not [var seatData] ||
                !seatData.B("IsAlive") || !seatData.P("Simulation").Known() || !Digest(sim.GetRawText()).Same(s.NativeSha256) ||
                !Digest(seatData.P("Simulation").GetRawText()).Same(s.NativeSha256))return -1;
            var inbox=sim.List("Aftermath").ToArray();
            if(inbox.Any(n=>n.I("Viewer")!=seat || !n.B("Contender") || n.I("Notice")<0 ||
                !PositiveId(n.P("Battle").Value())) || inbox.Select(n=>n.I("Notice")).Distinct().Count()!=inbox.Length)return -1;
            var selected=inbox.Where(n=>n.I("Notice")==notice || n.P("Battle").Value()==battle).ToArray();
            if(!end){
                var initial=choice.P("OwnBattle");
                bool legacy=withheld && choice.ValueKind==JsonValueKind.Null;
                if(selected.Length!=0 || choice.P("OwnRetreatResult").Known() ||
                     !legacy && (!Id(initial,"BattleGuid",battle) ||
                    !new[]{"EmpireIndex","ViewerRole","OwnGroupRole","OwnContenderVerified","CanRetreatNow","CurrentTurn",
                       "BattleState","PlayerControlEnabled","ForceAIControl","AutoDeploy"}.All(k=>SameData(initial.P(k),turn.P(k))) ||
                    !No(initial,"OwnConfirmationReady") || initial.P("OwnRetreatInProgress").Known() ||
                    !No(initial,"IsFinished") || initial.P("CurrentRound").D()!=-1) ||
                    sim.List("Battles").Take(2).ToArray() is not [var g] || !Id(g,"Id",battle) ||
                    g.S("State")!="Confirmation" || g.P("Round").D()!=-1 || g.S("Role")!="Defender" ||
                    !OwnCommandState(g,g.P("Controls"),seat) || g.P("Controls").I("Turn")!=0 ||
                    !No(g.P("Controls"),"Confirmation") ||
                    !No(g.P("Controls"),"Automatic") || g.List("Units").Take(2).ToArray() is not [var u] ||
                    !Id(u,"Id",actor) || u.S("State")!=subject.S("BattleUnitState") ||
                    u.I("UnitHealth")<=0 || u.I("UnitHealth")>s.Scale ||
                    u.I("UnitHealth")!=subject.P("HealthRatio").D()*s.Scale)return -1;
            }
            else{
                var result=choice.P("OwnRetreatResult");
                if(choice.P("OwnBattle").Known() || !Id(result,"BattleGuid",battle) || result.I("NotificationId")!=notice ||
                    result.I("ObservedAtTurn")!=t || result.I("SeenInFrame")!=s.Frame || result.S("OwnGroupRole")!="Defender" ||
                    result.S("VictoryType")!="Retreat" || result.S("GroupResult")!="Defeat" || result.I("NumberOfRounds")!=0 ||
                    sim.List("Battles").Any() || selected is not [var n] || !Id(n,"Battle",battle) || n.I("Notice")!=notice ||
                    n.I("Rounds")!=0 || !No(n,"Obsolete") || n.S("State")!=note.S("Status"))return -1;
                verdict=n.P("OwnWithdrawal");
            }
            var map=v.P("Map");
            if(own.List("OwnArmies").Where(x=>x.P("ArmyGuid").Value()==army).Take(2).ToArray() is not [var armyRow] ||
                !Id(armyRow,"ArmyGuid",army) || armyRow.I("OwnerEmpireIndex")!=seat || armyRow.S("State")!="Idle" ||
                !armyRow.P("OwnCondition").B("OwnRosterVerified") || armyRow.I("UnitsTotalCount")!=1 ||
                armyRow.P("IsRetreating").ValueKind!=(end?JsonValueKind.True:JsonValueKind.False) ||
                armyRow.List("Units").Take(2).ToArray() is not [var live] || !Id(live,"UnitGuid",member) ||
                own.List("OwnArmies").SelectMany(x=>x.List("Units")).Count(x=>x.P("UnitGuid").Value()==member)!=1 ||
                sim.List("Armies").Where(x=>x.P("Id").Value()==army).Take(2).ToArray() is not [var native] ||
                !Id(native,"Id",army) || native.S("State")!="Idle" || native.List("Units").Take(2).ToArray() is not [var unit] ||
                unit.ValueKind!=JsonValueKind.Number || unit.Value()!=member ||
                sim.List("Armies").SelectMany(x=>x.List("Units")).Count(x=>x.Value()==member)!=1)return -1;
            int tile=TileOf(native,s);
            if(tile<0 || armyRow.I("TileIndex")!=tile || armyRow.I("Column")!=tile%s.Width || armyRow.I("Row")!=tile/s.Width ||
                !map.B("HexTilesIncluded") || map.List("ExploredHexTiles").Where(h=>h.I("TileIndex")==tile)
                    .Take(2).ToArray() is not [var at] || at.S("VisibilityState")!="LiveVisible" ||
                at.I("Column")!=tile%s.Width || at.I("Row")!=tile/s.Width)return -1;
            return tile;
        }
        int x=Endpoint(before,a,false,out _),y=Endpoint(after,b,true,out var outcome);
        if(x<0 || y<0 || x==y)return null;
        if(outcome.ValueKind==JsonValueKind.Undefined)return withheld||linked?null:"OwnMemberMovedAndNewAftermath";
        return outcome.ValueKind==JsonValueKind.Object && outcome.EnumerateObject().Count()==6 && outcome.I("Version")==1 &&
            outcome.S("Role")=="Defender" && outcome.S("Verdict")=="Defeat" && outcome.S("Resolution")=="Retreat" &&
            Id(outcome,"Member",member) && outcome.B("Alive")?"OwnMemberMovedAndNativeRetreatDefeat":null;
    }
}
