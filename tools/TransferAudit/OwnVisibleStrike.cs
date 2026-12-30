using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // DiagnosticOnly. The receipt and this passive read both use the retained
    // battle report. Neither substitutes for a defender's two independent reads.
    string? VisibleOwnStrike(ActionWitness w,SimulationWitness? a,SimulationWitness? b,string rule,TacticalGap gap)
    {
        if(gap.OwnActorOnly is "OwnActorDeployedAtOrigin" or "OwnActorDeployedAtNewAttackOrigin")
            return OwnAcknowledgedStrike(w,a,b,rule,gap,revisions);
        if(rule!="NoSameClockDefender" || gap.OwnActorOnly!="OwnActorDeadAtOrigin" ||
            gap.AcknowledgementBoundary!=true || gap.BeforeVisibleLivingCell!=true || gap.AfterVisibleLivingCell!=false ||
            !gap.ScopedPair || !gap.OwnCommandPair || gap.TargetOutsideMajorSeats!=true || gap.HasSameClockOwnerPair!=false ||
            a==null || b==null || !WitnessPair(a,b,w.T,w.Seat,w.Before.P("Meta").I("SandboxFrame"),w.Frame))return null;
        var p=w.Parameters;var death=w.Primary.P("ObservedTargetDeath");var selection=death.P("Selection");
        int seat=w.Seat,from=selection.I("From"),to=selection.I("To"),peer=VisibleOwner(p);
        string battle=p.S("battleGuid"),actor=p.S("battleUnitGuid"),member=death.P("OwnUnitGuid").Value();
        if(seat is <0 or >=4 || peer<4 || !death.B("IsDead") || death.I("ObservedAtFrame")<=a.Frame ||
            death.I("ObservedAtFrame")>b.Frame || !(Stamp(w.Before.P("Meta"),"CapturedAtUtc")<Stamp(b.Snapshot,"BeganUtc")))return null;

        bool Endpoint(J view,SimulationWitness s,bool after)
        {
            var m=view.P("Meta");var sample=s.Snapshot;var sim=s.Actual;int rev=sample.I("Revision");
            if(sample.I("Turn")!=w.T || sample.I("Frame")!=s.Frame || sample.I("DetailSchema")!=3 ||
                sample.S("Game")!=m.S("GameId") || sample.S("Load")!=m.S("LoadId") || sample.I("One")!=s.Scale ||
                sample.I("Tiles")!=(long)s.Width*s.Height || m.I("NumberOfMajorEmpires")!=4 ||
                (long)s.Frame+1!=sim.I("Frame") || sample.I("FirstStrikeReadback")!=1 || sim.I("FirstStrikeReadback")!=1 ||
                !revisions.TryGetValue((w.T,s.Frame),out var set) || rev<0 || rev>=set.Count ||
                RevisionFor(set,Stamp(m,"CapturedAtUtc"))!=rev || set[rev].GetRawText()!=sample.GetRawText() ||
                sample.List("Seats").Where(x=>x.I("Seat")==seat).Take(2).ToArray() is not [var mine] ||
                !mine.B("IsAlive") || !mine.P("Simulation").Known() ||
                !Digest(mine.P("Simulation").GetRawText()).Same(s.NativeSha256) || !UniqueKeys(sim))return false;
            var local=Identified(sim,"Battles",battle);var eventRow=local.P("OwnFirstStrike");var pair=eventRow.P("Mutual");
            var own=OneBattle(view,battle);var report=own.P("Report");var map=view.P("Map");
            if(local.List("Units").Take(2).ToArray() is not [var unit] || unit.P("Id").Value()!=actor ||
                local.S("Role")!=(own.I("AttackerEmpireIndex")==seat?"Attacker":"Defender") ||
                own.I(local.S("Role")+"EmpireIndex")!=seat ||
                own.I(local.S("Role")=="Attacker"?"DefenderEmpireIndex":"AttackerEmpireIndex")!=peer ||
                report.List("Units").Where(x=>x.I("EmpireIndex")==seat).Take(2).ToArray() is not [var marked] ||
                marked.P("BattleUnitGuid").Value()!=actor || marked.P("UnitGuid").Value()!=member ||
                marked.At("ViewerTurn.AttackCount").D()!=(after?1:0) || marked.At("ViewerTurn.MoveAttackCount").D()!=0 ||
                marked.P("UnitsKilled").D()!=(after?1:0) || !map.B("HexTilesIncluded") ||
                map.List("ExploredHexTiles").Where(x=>x.I("TileIndex")==to).Take(2).ToArray() is not [var cell] ||
                cell.I("Column")!=to%s.Width || cell.I("Row")!=to/s.Width || cell.S("VisibilityState")!="LiveVisible" ||
                eventRow.ValueKind!=JsonValueKind.Object || !UniqueKeys(eventRow) || eventRow.EnumerateObject().Count()!=4 ||
                eventRow.P("Actor").ValueKind!=JsonValueKind.Number || eventRow.P("Actor").Value()!=actor ||
                eventRow.P("Member").ValueKind!=JsonValueKind.Number || eventRow.P("Member").Value()!=member ||
                eventRow.I("Count")!=(after?1:0))return false;
            if(!after)return pair.ValueKind==JsonValueKind.Null && local.P("Controls").B("Acting");
            return local.At("Controls.Acting").ValueKind==JsonValueKind.Null &&
                !report.List("Units").Any(x=>x.I("TileIndex")==to) && !own.List("BattleUnits").Any(x=>x.I("TileIndex")==to) &&
                pair.ValueKind==JsonValueKind.Object && UniqueKeys(pair) && pair.EnumerateObject().Count()==3 &&
                pair.I("From")==from && pair.I("To")==to && pair.B("EventSight");
        }
        return Endpoint(w.Before,a,false) && Endpoint(w.After,b,true)?"FirstDirectAttackMutualLossInVisibleReport":null;
    }
}
