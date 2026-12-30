using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    const string AnnexAbility="expansionist_annex",AnnexOrder="OrderToggleArmyStealTerritoryAction";
    sealed record AnnexChange(CursorMove Formation,bool Started,int Duration,string Text);
    static bool AnnexCase(ActionWitness w)=>w.Kind=="use_affinity_ability" && w.Order==AnnexOrder &&
        w.Parameters.S("ability")==AnnexAbility;

    // The selectable army and its tile are public to this player. No ownership
    // change, annexation result or remaining duration is read from another seat.
    static AnnexChange? ReadAnnexChange(ActionWitness w)
    {
        var p=w.Parameters;var arg=w.Args;var r=w.Primary;
        var a=w.Before.P("Meta");var b=w.After.P("Meta");
        string id=arg.S("armyId");int width=a.I("WorldWidth"),height=a.I("WorldHeight");
        if(!AnnexCase(w) || !WholeObject(arg,2) || !WholeObject(p,4) || arg.S("ability")!=AnnexAbility ||
           !PositiveId(id) || p.S("armyGuid")!=id || p.S("expectedState") is not ("Idle" or "StealingTerritory") ||
           !SuccessfulOrder(r) || !UniqueKeys(r) || r.S("ActionId")=="" || r.S("ActionType")!=w.Kind ||
           r.S("OrderType")!=AnnexOrder || r.I("OutcomeKind")!=1 || r.P("PathResultStatus").Known() ||
           w.Phase!=1 || w.T<1 || w.Round<1 || w.Seat is <0 or >3 || w.Seat>=a.I("NumberOfMajorEmpires") ||
           a.I("SandboxFrame")<0 || a.I("SandboxFrame")>=w.Frame || b.I("SandboxFrame")!=w.Frame ||
           width<=0 || height<=0 || (long)width*height>int.MaxValue || !IsReadyFlag(a,"WorldWrap") ||
           a.I("SeatObservationSequence")<=0 || a.I("SeatObservationSequence")>=b.I("SeatObservationSequence") ||
           !(Stamp(a,"CapturedAtUtc")<Stamp(b,"CapturedAtUtc")) || JoinedNumber(a.P("EmpireGuid"))=="" ||
           a.S("GameId")=="" || a.S("LoadId")=="" || a.S("BridgeVersion")=="" ||
           new[]{"GameId","LoadId","BridgeVersion","EmpireGuid","NumberOfMajorEmpires","WorldWidth","WorldHeight","WorldWrap"}
               .Any(k=>!SameData(a.P(k),b.P(k))))return null;
        bool start=p.S("expectedState")=="Idle";
        var before=JoinedOne(w.Before.P("Military"),"OwnArmies","ArmyGuid",id);
        var after=JoinedOne(w.After.P("Military"),"OwnArmies","ArmyGuid",id);
        int tile=before.I("TileIndex"),territory=before.I("TerritoryIndex");
        if(tile<0 || tile>=(long)width*height || territory<0 ||
           p.S("expectedOrigin")!=tile.ToString(System.Globalization.CultureInfo.InvariantCulture))return null;
        string[]? roster=null;
        int quote=-1,total=-1;
        string pin="";
        foreach(bool post in new[]{false,true}){
            var v=post?w.After:w.Before;var meta=v.P("Meta");var era=v.P("EraAndCulture");
            var menu=era.P("AffinityTargets");var map=v.P("Map");var mil=v.P("Military");
            var army=post?after:before;var own=army.P("OwnCondition");bool active=post==start;
            var q=JoinedOne(menu,"Targets","TargetId",id);
            if(!UniqueKeys(meta) || !UniqueKeys(menu) || !UniqueKeys(army) || !meta.B("IsAlive") ||
               meta.P("WorldSeed").Known() || meta.I("EmpireIndex")!=w.Seat || meta.I("Turn")!=w.T ||
               !HasRows(v,"UnavailableSections") || v.List("UnavailableSections").Any() ||
               era.S("AffinityOrientation")!="Expansionist" || menu.S("Ability")!=AnnexAbility ||
               menu.I("Turn")!=w.T || menu.I("ViewerEmpireIndex")!=w.Seat ||
               menu.I("SandboxFrame")!=meta.I("SandboxFrame") ||
               !UniquePositive(menu.List("Targets").Select(x=>JoinedNumber(x.P("TargetId")))) ||
               q.S("FailureFlags")!="None" || !IsReadyFlag(q,"Annexing") || q.B("Annexing")!=active ||
               q.P("CooldownTurns").ValueKind!=JsonValueKind.Null || q.P("ToggledOn").Known() || q.P("CityOrderValid").Known() ||
               !KnownPosition(ArmyMark(army),width,height,w.Seat) || army.I("TileIndex")!=tile ||
               army.I("TerritoryIndex")!=territory || army.S("State")!=(active?"StealingTerritory":"Idle") ||
               !own.B("OwnRosterVerified") || !FieldFalse(army,"IsLocked") || !FieldFalse(army,"IsRetreating") ||
               !FieldFalse(army,"IsAutoExplore") || !FieldFalse(own,"IsLockedByBattle") ||
               !FieldFalse(own,"HasGoToAction") || !FieldFalse(own,"CanFurtherGoToAction") ||
               army.P("GoToDestinationTileIndex").ValueKind!=JsonValueKind.Null ||
               army.P("GoToDestinationTurn").ValueKind!=JsonValueKind.Null ||
               !UniquePositive(mil.List("OwnArmies").Select(x=>JoinedNumber(x.P("ArmyGuid")))) ||
               !UniquePositive(mil.List("OwnArmies").SelectMany(x=>x.List("Units")).Select(u=>JoinedNumber(u.P("UnitGuid")))) ||
               mil.List("OwnArmies").Count(x=>x.I("TileIndex")==tile)!=1 ||
               !map.B("HexTilesIncluded") || map.List("ExploredHexTiles").Where(x=>x.I("TileIndex")==tile ||
                   x.I("Column")==tile%width && x.I("Row")==tile/width).Take(2).ToArray() is not [var cell] ||
               !UniqueKeys(cell) || cell.S("VisibilityState")!="LiveVisible" || cell.I("TileIndex")!=tile ||
               cell.I("Column")!=tile%width || cell.I("Row")!=tile/width || cell.I("TerritoryIndex")!=territory ||
               JoinedNumber(cell.P("VisibleArmyGuid"))!=id ||
               map.List("ExploredHexTiles").Count(x=>x.P("VisibleArmyGuid").Value()==id)!=1)return null;
            var ids=army.List("Units").Select(x=>JoinedNumber(x.P("UnitGuid"))).Order().ToArray();
            if(ids.Length<1 || ids.Length!=army.I("UnitsTotalCount") || ids.Contains(id) ||
               roster!=null && !roster.SequenceEqual(ids) || army.List("Units").Any(x=>
                   x.P("MovementRatioExact").D() is not (>=0 and <=1)))return null;
            roster=ids;
            var timer=own.P("Annexation");
            if(!active){
                if(timer.Known() || q.I("TerritoryActionTurns") is <=0 or int.MaxValue)return null;
                quote=q.I("TerritoryActionTurns");
            }else{
                int issued=timer.I("TurnAtStart"),observed=timer.I("ObservedTurn");
                total=timer.I("TotalTurns");
                if(q.P("TerritoryActionTurns").Known() || total is <=0 or int.MaxValue || observed!=w.T ||
                    issued<1 || issued>observed || start && issued!=w.T || (long)issued+total<=observed)return null;
                if(start)pin=FormattableString.Invariant($" {total}/{total} turns left [client calculation from UI pin, started T{issued}, observed T{observed}].");
            }
        }
        if(start && quote!=total)return null;
        string text=FormattableString.Invariant($"{AnnexAbility} (armyId={id}) | Own formation at ({tile%width},{tile/width}) changed state {before.S("State")} → {after.S("State")}.{pin}");
        return new(new(id,"",tile,false,before,after,default,default),start,total,text);
    }
}
