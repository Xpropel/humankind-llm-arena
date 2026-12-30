using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Operator-only target proof. The battle-only visibility grant is checked independently
    // at both endpoints BEFORE the target owner's two already-selected snapshots are compared.
    // This path makes no claim that a later request carried a receipt or that a battle ended.
    TargetAssessment? AcknowledgedImpact(ActionWitness w,J order,J tool,Check[] rows,TargetAssessment result,
        TacticalGap gap,SimulationWitness a,SimulationWitness b)
    {
        const string kind="battle_tactical";
        bool inPlace=w.Order=="OrderBattleAttack";
        string action=inPlace?"attack_unit":"move_attack",attack=inPlace?"OrderBattleAttack":"OrderBattleMoveAndAttack";
        var p=w.Parameters;var x=w.Primary;var proof=x.P("ObservedTargetImpact");var q=proof.P("Selection");
        bool lost=proof.B("OwnIsDead");
        var first=w.Before.P("Meta");var last=w.After.P("Meta");
        if(result is not {State:"Unavailable",Evidence:"NoTwoVisibleContactReadings",PeerBefore:null,PeerAfter:null} ||
           result.Pre is not {Length:64} || result.Post is not {Length:64} || result.Pre.Same(result.Post) ||
           gap is not {Category:"TwoVisibleCellsAcrossAcknowledgement",ScopedPair:true,OwnCommandPair:true,
               TargetOutsideMajorSeats:false,HasSameClockOwnerPair:true,BeforeVisibleLivingCell:true,
               AfterVisibleLivingCell:true,AcknowledgementBoundary:true} ||
           w.Kind!=kind || w.Order!=attack || p.S("operation")!=action || w.Seat is <0 or >=4 ||
           !WitnessPair(a,b,w.T,w.Seat,first.I("SandboxFrame"),w.Frame) ||
           result.NativeBefore!=a.NativeSha256 || result.NativeAfter!=b.NativeSha256 ||
           a.Width*(long)a.Height>int.MaxValue || !UniqueKeys(p) || !UniqueKeys(w.Args) ||
           !UniqueKeys(x) || !UniqueKeys(proof) || !UniqueKeys(q) ||
           !OwnSingleActionBound(w,order,tool,0,1,"battle_command") || !DraftCancellationClock(tool,w.Before,w.After) ||
           tool.P("ErrorCode").Known() && (tool.P("ErrorCode").ValueKind!=JsonValueKind.String || tool.S("ErrorCode")!="") ||
           !SuccessfulOrder(order) || !SuccessfulOrder(x) || x.I("OutcomeKind")!=1 ||
           x.S("ActionId")!=tool.S("ToolCallId") || order.P("ObservedTargetDeath").Known() ||
           !SameData(order.P("ObservedTargetImpact"),proof) ||
           orders.Count(r=>r.I("Turn")==w.T && r.I("EmpireIndex")==w.Seat && r.S("ActionId")==x.S("ActionId"))!=1 ||
           orders.Count(r=>r.S("ReceiptId")==order.S("ReceiptId"))!=1 ||
           tools.Count(r=>r.S("ReceiptId")==order.S("ReceiptId"))!=1 ||
           x.EnumerateObject().Any(k=>k.Name!="ObservedTargetImpact" && k.Value.Known() &&
              (k.Name.StartsWith("Observed",StringComparison.Ordinal) || k.Name=="EngagementReceipt")) ||
           x.S("ActionType")!=kind || x.S("OrderType")!=attack || !IsReadyFlag(proof,"OwnIsDead") ||
           lost && (!inPlace || w.Phase<=1 || order.S("PhaseKind")!="WakeUp" ||
              proof.I("SelectionFrame")!=a.Frame || JoinedNumber(proof.P("OwnUnitGuid"))=="") ||
           proof.I("ObservedAtFrame")<=a.Frame || q.I("ReservePosition")!=0 || q.P("PenultimateTileIndex").Known() ||
           !BoundMovingSelection(w,q,proof.I("AttackOrigin"),false) ||
           !PositiveId(first.P("EmpireGuid").Value()) || !SameData(first.P("EmpireGuid"),last.P("EmpireGuid")) ||
           a.Snapshot.S("Token")=="" || a.Snapshot.S("Token")!=b.Snapshot.S("Token") ||
           a.Snapshot.I("Process")<1 || a.Snapshot.I("Process")!=b.Snapshot.I("Process") ||
           !(Stamp(b.Snapshot,"BeganUtc")>Stamp(first,"CapturedAtUtc")))return null;

        bool Exactly(string stage,string suffix,int frame)=>rows.Count(z=>z.Stage==stage && z.Turn==w.T &&
           z.Seat==w.Seat && z.Round==w.Round && z.Frame==frame && z.Key==suffix && z.Status=="Match")==1;
        if(rows.Any(z=>z.Stage is ("GameEffect" or "OrderReceipt" or "ActionFrames" or "ExecutionPair") && z.Status!="Match") ||
           !Exactly("OrderReceipt",kind,-1) || !Exactly("OrderReceipt",kind+".Execution",w.Frame) ||
           !Exactly("ActionFrames",kind,w.Frame) || !Exactly("ExecutionPair",kind,w.Frame) ||
           !new[]{"Intent","Order","Requested","Battle","Control","Actor","Contact","SameActor","OwnEvent",
              "SingleReceipt","Selection","NativeEvent","Counts","Damage","OwnState","Origin"}.All(k=>Exactly("GameEffect",action+"."+k,w.Frame)) ||
           ContactReadings(w,x,true) is not {Hit:>0,Peer:>=0 and <4} c || c.Peer==c.Viewer || c.ActorDied!=lost ||
           c.Start!=a.Frame || c.End!=b.Frame || c.Before-c.After!=c.Hit ||
           c.Origin==c.Target || (c.From==c.Origin)!=inPlace || c.Origin<0 || c.Origin>=a.Width*a.Height)return null;
        if(inPlace && (proof.I("PriorAttackCount")<0 || proof.I("PriorMoveAttackCount")<0 ||
           q.S("Target")!=p.S("target") || w.Args.P("penultimateTileIndex").ValueKind!=JsonValueKind.Undefined ||
           p.P("penultimateTileIndex").ValueKind!=JsonValueKind.Undefined ||
           VisibleOwner(p)!=c.Peer || c.Peer==w.Seat || q.I("From")!=c.Origin))return null;

        string opposite=c.Role=="Attacker"?"Defender":"Attacker";
        string Phase(bool after)=>after?"ContenderRoundAcknowledge":"ContenderRound";
        bool Readable(J view,SimulationWitness s,bool after,out J own)
        {
            own=default;
            var m=view.P("Meta");var snap=s.Snapshot;int rev=snap.I("Revision");var sim=s.Actual;
            var battle=OneBattle(view,c.Battle);var v=battle.P("ViewerTurn");var report=battle.P("Report");
            if(!UniqueKeys(m) || !UniqueKeys(snap) || !UniqueKeys(sim) || !UniqueKeys(battle) ||
               !UniqueKeys(v) || !UniqueKeys(report) || !m.B("IsAlive") || m.S("BridgeVersion")!="0.6.20" ||
               m.I("NumberOfMajorEmpires")!=4 || m.I("WorldWidth")!=s.Width || m.I("WorldHeight")!=s.Height ||
               snap.I("DetailSchema")!=3 || snap.S("Game")!=q.S("GameId") || snap.S("Load")!=q.S("LoadId") ||
               snap.I("One")!=s.Scale || snap.I("Tiles")!=s.Width*s.Height || snap.I("Turn")!=w.T || snap.I("Frame")!=s.Frame ||
               !revisions.TryGetValue((w.T,s.Frame),out var history) || rev<0 || rev>=history.Count ||
               Stamp(snap,"BeganUtc")==null || RevisionFor(history,Stamp(m,"CapturedAtUtc"))!=rev ||
               !snap.Equals(history[rev]) || snap.List("Seats").Where(r=>r.I("Seat")==w.Seat).Take(2).ToArray() is not [var mine] ||
               !mine.B("IsAlive") || !mine.P("Simulation").Known() || !s.NativeSha256.Same(Digest(mine.P("Simulation").GetRawText())) ||
               !s.NativeSha256.Same(Digest(sim.GetRawText())) || sim.I("CommandReadback")!=1 ||
               battle.I(c.Role+"EmpireIndex")!=w.Seat || battle.I(opposite+"EmpireIndex")!=c.Peer ||
               !v.B("RequireManualBattles") || v.P("AutoDeploy").ValueKind!=JsonValueKind.False ||
               !HasRows(v,"BattleSightOnly") || v.List("BattleSightOnly").Count(i=>i.D()==c.Target)!=(inPlace?0:1) ||
               v.List("VisibleArenaTiles").Count(i=>i.D()==c.Target)!=(inPlace?1:0) ||
               battle.List("BattleUnits").Where(u=>u.I("TileIndex")==c.Target).Take(2).ToArray() is not [var seen] ||
               seen.P("BattleSightOnly").ValueKind!=(inPlace?JsonValueKind.False:JsonValueKind.True) ||
               seen.P("OwnBattleUnitGuid").Known() || seen.S("State")!="Deployed" ||
               report.List("Units").Where(u=>u.I("TileIndex")==c.Target).Take(2).ToArray() is not [var contact] ||
               !UniqueKeys(contact) || !UniqueKeys(seen) || seen.S("DefinitionName")!=contact.S("DefinitionName") ||
               contact.P("CanMove").Known() || contact.P("CanAttack").Known() ||
               report.List("Units").Where(u=>u.P("BattleUnitGuid").Value()==c.Actor ||
                   u.P("UnitGuid").Value()==proof.P("OwnUnitGuid").Value()).Take(2).ToArray() is not [var actor] ||
               !UniqueKeys(actor) || !PositiveId(actor.P("ArmyGuid").Value()) ||
               !MemoryName(actor.S("DefinitionName")) || actor.I("UnitsKilled")<0 ||
               actor.At("ViewerTurn.AttackCount").D()!=(long)proof.I("PriorAttackCount")+(inPlace && after?1:0) ||
               actor.At("ViewerTurn.MoveAttackCount").D()!=(long)proof.I("PriorMoveAttackCount")+(!inPlace && after?1:0))return false;
            var tiles=v.List("BattleSightOnly").Concat(v.List("VisibleArenaTiles"))
                .Select(u=>u.ValueKind==JsonValueKind.Number && u.TryGetInt32(out int pos)?pos:-1).ToArray();
            if(tiles.Length>battle.I("ArenaSize") || tiles.Any(k=>k<0 || k>=s.Width*s.Height) ||
               tiles.Distinct().Count()!=tiles.Length ||
               view.P("Map").List("ExploredHexTiles").Where(h=>h.I("TileIndex")==c.Target).Take(2).ToArray() is not [var label] ||
               !UniqueKeys(label) || label.S("VisibilityState")!=(inPlace?"LiveVisible":"Detected") ||
               label.I("Column")!=c.Target%s.Width || label.I("Row")!=c.Target/s.Width)return false;
            var native=Identified(sim,"Battles",c.Battle);var ctl=native.P("Controls");
            var hero=Identified(native,"Units",c.Actor);int here=after?c.Origin:c.From;
            // The actor's death must be positively identified in both the report
            // and the native own battle. An empty origin alone is not evidence.
            bool dead=lost && after;
            if(lost && (!ctl.B("Confirmation") || !ctl.B("Deployment") ||
               JoinedNumber(actor.P("BattleUnitGuid"))!=c.Actor || JoinedNumber(hero.P("Id"))!=c.Actor ||
               JoinedNumber(actor.P("UnitGuid"))!=JoinedNumber(proof.P("OwnUnitGuid")) ||
               JoinedNumber(actor.P("ArmyGuid"))=="" ||
               report.List("Units").Count(u=>u.I("TileIndex")==here)!=1 ||
               native.List("Units").Count(u=>TileOf(u,s)==here)!=1 ||
               dead && (c.ActorAfter!=0 || !actor.B("IsDead") || !actor.B("IsVisibleToViewer") ||
                   !FieldFalse(actor,"IsUndeployed") || hero.P("Actions").ValueKind!=JsonValueKind.Null)))return false;
            if(!UniqueKeys(native) || !UniqueKeys(ctl) || !UniqueKeys(hero) || !OwnCommandState(native,ctl,w.Seat) ||
               native.S("Role")!=c.Role || native.S("State")!=Phase(after) || native.I("Round")!=c.Round ||
               ctl.I("Turn")!=q.I("BattleTurn") || ctl.P("Automatic").ValueKind!=JsonValueKind.False ||
               ctl.P("Acting").ValueKind!=(after?JsonValueKind.Null:JsonValueKind.True) ||
               !after && battle.I("EmpirePlayingIndex")!=w.Seat ||
               ctl.I("EndRoundCount")<0 || ctl.I("EndRoundCount")!=report.I("OwnEndRoundCount") ||
               report.List("Units").Count(u=>u.I("TileIndex")==here && u.S("BattleUnitState")=="Deployed" &&
                   u.B("IsVisibleToViewer") && u.P("IsDead").ValueKind==JsonValueKind.False)!=(dead?0:1) ||
               !UniquePositive(native.List("Units").Select(u=>u.P("Id").Value())) ||
               native.List("Units").Count(u=>u.S("State")=="Deployed" && TileOf(u,s)==here)!=(dead?0:1) ||
               hero.S("State")!=(dead?"Dead":"Deployed") || TileOf(hero,s)!=here ||
               hero.I("UnitHealth")!=(after?c.ActorAfter:c.ActorBefore)*s.Scale)return false;
            if(inPlace && !AtOriginContact(view,s,mine,battle,seen,actor,c,after))return false;
            own=actor;
            return true;
        }
        if(!Readable(w.Before,a,false,out var prior) || !Readable(w.After,b,true,out var later) ||
           prior.P("ArmyGuid").Value()!=later.P("ArmyGuid").Value() || prior.S("DefinitionName")!=later.S("DefinitionName") ||
           prior.I("UnitsKilled")!=later.I("UnitsKilled") ||
           OneBattle(w.Before,c.Battle).At("Report.OwnEndRoundCount").D()!=
             OneBattle(w.After,c.Battle).At("Report.OwnEndRoundCount").D())return null;

        // No other target, seat, location, frame or revision is consulted. Do not publish identities.
        bool Peer(SimulationWitness s,bool after,out string key,out string digest)
        {
            key=digest="";
            var sim=OpposingInput(s,c.Peer);var group=Identified(sim,"Battles",c.Battle);var ctl=group.P("Controls");
            if(!UniqueKeys(sim) || sim.I("CommandReadback")!=1 || !UniqueKeys(group) || !UniqueKeys(ctl) ||
               !OwnCommandState(group,ctl,c.Peer) || ctl.I("Turn")!=q.I("BattleTurn") || group.S("Role")!=opposite ||
               group.S("State")!=Phase(after) || group.I("Round")!=c.Round || !HasRows(group,"Units") ||
               !UniquePositive(group.List("Units").Select(r=>r.P("Id").Value())) ||
               group.List("Units").Where(r=>r.S("State")=="Deployed" && TileOf(r,s)==c.Target).Take(2).ToArray() is not [var unit] ||
               !UniqueKeys(unit) || unit.P("Id").Value()==c.Actor || unit.I("UnitHealth")!=(after?c.After:c.Before)*s.Scale)return false;
            key=unit.P("Id").Value();digest=Digest(sim.GetRawText());
            return true;
        }
        return Peer(a,false,out var u,out var l) && Peer(b,true,out var y,out var r) && u==y
            ?result with {State="Match",Evidence=lost?"VisibleStationaryImpactAndOwnDeathAtAcknowledgement":
                inPlace?"VisibleStationaryImpactAtAcknowledgement":
                "VisibleMoveImpactAtAcknowledgement",PeerBefore=l,PeerAfter=r}:null;
    }
}
