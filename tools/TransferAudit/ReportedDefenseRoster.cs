using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // The existing multi-member defense controls, native clocks and individual
    // roster checks have already passed. Recreate ONLY the supplemental text.
    // A map flag never establishes movement or identifies the command sender.
    static bool ExactDefenseRosterLine(ActionWitness w,J battle,J note,string main,int count,bool missing,
        SimulationWitness a,SimulationWitness b,J first,J last,string prefix,string submitted)
    {
        var report=battle.P("Report");
        var defender=report.P("Defender");
        var id=battle.P("BattleGuid").Value();
        var pinSet=w.After.P("Military").List("ReportAcknowledgements").ToArray();
        var actorRows=report.List("Units").ToArray();
        if(!UniqueKeys(battle) || !UniqueKeys(note) || !WakeId(defender.P("ArmyGuid")) || defender.P("ArmyGuid").Value()!=main ||
            defender.I("LeaderEmpireIndex")!=w.Seat || defender.S("Role") is not ("" or "Defender") ||
            report.I("DefenderEmpireIndex")!=w.Seat || battle.P("NativeBattleIndex").Known() ||
            battle.I("ViewerBattleSlot")!=0 || battle.P("AttackerMainArmyGuid").Value()==main ||
            actorRows.Any(x=>x.ValueKind!=JsonValueKind.Object) ||
            actorRows.Where(x=>x.I("EmpireIndex")==w.Seat).Any(u=>actorRows.Count(y=>
                y.P("UnitGuid").Value()==u.P("UnitGuid").Value() ||
                y.P("BattleUnitGuid").Value()==u.P("BattleUnitGuid").Value())!=1) ||
            actorRows.Any(x=>x.I("EmpireIndex")!=w.Seat && x.P("ArmyGuid").Value()==main) ||
            w.Before.P("Military").List("ReportAcknowledgements").Any(x=>x.ValueKind!=JsonValueKind.Object ||
                x.P("ResultBattleGuid").Value()==id) ||
            pinSet.Any(x=>x.ValueKind!=JsonValueKind.Object) ||
            pinSet.Where(x=>x.P("ResultBattleGuid").Value()==id).ToArray() is not [var pin] ||
            !WakeId(pin.P("ResultBattleGuid")) || pin.P("TileIndex").Known() || pin.S("ReportId").Length!=64 ||
            !pin.S("ReportId").All(char.IsAsciiHexDigit) || pinSet.Count(x=>x.S("ReportId")==pin.S("ReportId"))!=1 ||
            string.IsNullOrWhiteSpace(note.S("Flags")) || note.S("Flags").Contains("Obsolete",StringComparison.Ordinal))
            return false;

        bool Endpoint(J view,SimulationWitness sample,J projection,bool after,out J own)
        {
            own=default;
            var m=view.P("Military");var roster=m.List("OwnArmies").ToArray();
            var raw=Identified(sample.Actual,"Armies",main);
            var outer=Identified(projection,"OwnArmies",main);
            if(!UniqueKeys(m) || !UniqueKeys(raw) || !UniqueKeys(outer) || m.I("OwnArmyCount")!=roster.Length || m.I("OwnArmiesTotalCount")!=roster.Length ||
                m.I("VisibleForeignArmyCount")!=m.List("VisibleForeignArmies").Count() ||
                m.I("VisibleForeignArmiesTotalCount")!=m.I("VisibleForeignArmyCount") ||
                m.List("VisibleForeignArmies").Any(x=>x.ValueKind!=JsonValueKind.Object) ||
                roster.Concat(m.List("OwnSquadrons")).Any(x=>!HasRows(x,"Units") ||
                    x.List("Units").Any(u=>u.ValueKind!=JsonValueKind.Object)) ||
                roster.Any(x=>x.P("ArmyGuid").Value()!=main && x.I("ViewerBattleSlot")==0) ||
                roster.Where(x=>x.P("ArmyGuid").Value()==main).ToArray() is not [var army] ||
                army.P("NativeBattleIndex").Known() || (after?army.P("ViewerBattleSlot").Known():army.I("ViewerBattleSlot")!=0) ||
                raw.I("OwnerEmpireIndex")!=w.Seat || !WakeFlag(raw.P("Flags"),"AutoExplore",false) ||
                !WakeFlag(outer,"IsLocked",!after) || !WakeFlag(outer,"AutoExplore",false) ||
                outer.I("TerritoryIndex")!=army.I("TerritoryIndex"))return false;
            own=army;return true;
        }
        if(!Endpoint(w.Before,a,first,false,out var start) || !Endpoint(w.After,b,last,true,out var end))return false;
        string marker=missing?" No matching map marker reported there.":" Matching map marker.";
        string Point(J v,J army)=>FormattableString.Invariant($"F{v.P("Meta").I("SandboxFrame")} O{v.P("Meta").I("SeatObservationSequence")} ({army.I("Column")},{army.I("Row")})");
        string suffix=FormattableString.Invariant($" Own roster | armyId={main}, same {count} members | {Point(w.Before,start)} battle-locked | {Point(w.After,end)} retreating, battle lock clear.{marker} Cause of position change unverified. Recheck military before acting.");
        return submitted==prefix+suffix;
    }
}
