using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Confirmation can withhold an attacker's identity. Only the original player's
    // complete inputs, native own verdict and own surviving member may bridge
    // a legacy null selection. This never identifies the native command sender.
    // Known opponents require the new linked public pair and explicit selections.
    static bool RetreatSeatReadback(ActionWitness w,J tool,SimulationWitness a,SimulationWitness b,
        J old,J subject,J note,string army,string member,bool linked)
    {
        var left=w.Before.P("Meta");var right=w.After.P("Meta");
        string battle=w.Parameters.S("battleGuid");
        if(old.P("AttackerEmpireIndex").ValueKind!=JsonValueKind.Number ||
           !old.P("AttackerEmpireIndex").TryGetInt32(out int masked) || (linked?masked<0:masked!=-1) ||
           !old.P("ViewerTurn").B("RequireManualBattles") || subject.S("BattleUnitState")!="BeforeBattle" ||
           old.P("Report").S("SimulationBattleState")!="Confirmation" || old.At("Report.RoundCount").D()!=-1 ||
           old.P("Report").List("Units").Count(u=>u.P("UnitGuid").Value()==member ||
               u.P("BattleUnitGuid").Value()==subject.P("BattleUnitGuid").Value())!=1 ||
           tool.S("ToolCallId")!=w.Primary.S("ActionId") || w.Args.S("battleId")!=battle ||
           w.Parameters.P("battleGuid").ValueKind!=JsonValueKind.String || left.S("BridgeVersion")!="0.6.20" ||
           !DraftCancellationClock(tool,w.Before,w.After) || VerifiedBody(tool.P("Delivery"),w.Body)!=w.Body ||
           a.Snapshot.S("Token")=="" || a.Snapshot.S("Token")!=b.Snapshot.S("Token") ||
           a.Snapshot.I("Process")<=0 || a.Snapshot.I("Process")!=b.Snapshot.I("Process") ||
           !linked && new[]{"Fields","Payload"}.Any(p=>new[]{"AttackerEmpireIndex","AttackerResult"}.Any(k=>
               note.P(p).P(k).ValueKind!=JsonValueKind.Undefined)))return false;
        var selected=tool.At("Observation.Input").List("Selections").ToArray();
        var returned=tool.At("Observation.Returned").List("Selections").ToArray();
        if(selected.Length!=1 || returned is not [var end] || end.ValueKind!=JsonValueKind.Object ||
           end.EnumerateObject().Count()!=1 || end.P("OwnRetreatResult").ValueKind!=JsonValueKind.Object ||
           end.P("OwnRetreatResult").EnumerateObject().Count()!=8)return false;
        bool legacy=selected[0].ValueKind==JsonValueKind.Null;
        if(legacy && linked)return false;
        if(!legacy && (selected[0].ValueKind!=JsonValueKind.Object || selected[0].EnumerateObject().Count()!=1 ||
            !selected[0].P("OwnBattle").B("RequireManualBattles")))return false;

        bool Seen(J v,SimulationWitness s,bool last,out J row,out bool empty)
        {
            row=default;empty=false;
            var own=v.P("Military");var sim=s.Actual;
            if(TravelVersion(s.Snapshot)!=1 || sim.I("TravelReadback")!=1 ||
               own.List("OwnArmies").Where(x=>x.P("ArmyGuid").Value()==army).Take(2).ToArray() is not [var copy] ||
               copy.List("Units").Take(2).ToArray() is not [var unit] || unit.P("UnitGuid").Value()!=member ||
               copy.P("IsLocked").ValueKind!=(last?JsonValueKind.False:JsonValueKind.True) ||
               copy.At("OwnCondition.IsLockedByBattle").ValueKind!=copy.P("IsLocked").ValueKind ||
               copy.At("OwnCondition.CanFurtherGoToAction").ValueKind!=JsonValueKind.False ||
               copy.P("IsAutoExplore").ValueKind!=JsonValueKind.False || copy.P("GoToDestinationTurn").Known() ||
               Identified(sim,"Travel",army) is not {ValueKind:JsonValueKind.Object} route ||
               !TravelStamp(route,copy,w.Seat,s.Width,s.Height) || route.B("Active") ||
               route.List("Units").Take(2).ToArray() is not [var one] || one.P("Id").Value()!=member ||
               sim.List("Travel").SelectMany(x=>x.List("Units")).Count(u=>u.P("Id").Value()==member)!=1 ||
               NativeDecimal(one.P("Health"),s.Scale) is not decimal hp || hp is <=0 or >1 ||
               unit.P("HealthRatio").D()!=hp || !last && subject.P("HealthRatio").D()!=hp ||
               NativeDecimal(one.P("Movement"),s.Scale) is not decimal mp || mp is <0 or >1 ||
               unit.P("MovementRatioExact").D()!=mp)return false;
            int tile=copy.I("TileIndex");
            if(copy.I("TerritoryIndex")<0 || own.List("OwnArmies").Count(r=>r.I("TileIndex")==tile)!=1 ||
               !HasRows(own,"VisibleForeignArmies") || own.List("VisibleForeignArmies")
                   .Any(r=>r.I("TileIndex")==tile || r.P("ArmyGuid").Value()==army) ||
               own.List("OwnSquadrons").SelectMany(z=>z.List("Units")).Any(u=>u.P("UnitGuid").Value()==member) ||
               v.P("Map").List("ExploredHexTiles").Where(h=>h.I("TileIndex")==tile ||
                 h.I("Column")==copy.I("Column") && h.I("Row")==copy.I("Row")).Take(2).ToArray() is not [var cell] ||
               cell.I("TileIndex")!=tile || cell.I("TerritoryIndex")!=copy.I("TerritoryIndex") ||
               cell.P("VisibleArmyGuid").ValueKind!=JsonValueKind.Number ||
               v.P("Map").List("ExploredHexTiles").Any(h=>h.I("TileIndex")!=tile &&
                   h.S("VisibilityState")=="LiveVisible" && h.P("VisibleArmyGuid").Value()==army))return false;
            row=copy;empty=last && cell.P("VisibleArmyGuid").D()==0;
            return empty || cell.P("VisibleArmyGuid").Value()==army;
        }
        if(!Seen(w.Before,a,false,out var start,out _) || !Seen(w.After,b,true,out var finish,out var gap))return false;
        string signed=$"Your new battle report confirms withdrawal from battle {battle}. "+
            "Own group Defender. Native result Defeat, Retreat. Reported rounds 0. "+
            "[Stage=AftermathConfirmed; ReportPin=check_reports; AckOrder=separate; TurnRelease=separate]";
        string Point(J r)=>$"({r.I("Column")},{r.I("Row")})";
        if(!legacy && (!linked || w.Primary.S("VerificationMessage")!=signed))signed+=$" Own roster F{a.Frame} -> F{b.Frame} | armyId={army} {Point(start)} -> {Point(finish)}, "+
            "now retreating. Battle lock cleared."+(gap?$" No army marker at {Point(finish)}.":"")+
            " Refresh view_panel(tab=\"military\") before acting.";
        return w.Primary.S("VerificationMessage")==signed && w.Body=="SUCCESS: "+signed;
    }
}
