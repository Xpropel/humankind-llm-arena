using J=System.Text.Json.JsonElement;
using System.Text.Json;
using static Source;

internal sealed partial class Trial
{
    // Only a direct, manual attack on an already identified and still
    // visible borough. Its settlement's centre and the siege pin may be elsewhere.
    sealed record SiegeOpening(string Army,string Battle,int Origin,int Site,int RoundLimit,
        string[] Members,J[] Reported);
    static SiegeOpening? ReadOwnSiege(ActionWitness w)
    {
        var ticket=w.Primary;var pick=w.Args;var p=w.Parameters;
        var first=w.Before;var last=w.After;var l=first.P("Meta");var m=last.P("Meta");
        string army=pick.S("armyId"),selected=pick.S("targetId"),receipt=ticket.S("EngagementReceipt");
        string city=JoinedNumber(ticket.P("SubmittedVisibleSettlement"));
        int width=l.I("WorldWidth"),height=l.I("WorldHeight"),seats=l.I("NumberOfMajorEmpires");
        int at=ticket.I("SubmittedTargetTile");
        if(w.Kind!="create_battle" || w.Order!="OrderCreateBattle" || w.Phase!=1 || w.T<1 || w.Round<1 ||
           !WholeObject(p,3) || !WholeObject(pick,4) || pick.S("mode")!="direct" || !FieldFalse(pick,"useInstantResolve") ||
           !PositiveId(army) || !PositiveId(selected) || army==selected || city=="" || city==army || city==selected ||
           p.S("attackerArmyGuid")!=army || p.S("targetGuid")!=selected || p.S("useInstantResolve")!="false" ||
           !SuccessfulOrder(ticket) || !UniqueKeys(ticket) || ticket.I("OutcomeKind")!=1 || ticket.S("ActionId")=="" ||
           ticket.S("ActionType")!=w.Kind || ticket.S("OrderType")!=w.Order || ticket.P("PathResultStatus").Known() ||
           ticket.S("SubmittedTargetKind")!="MainBorough" || !Guid.TryParseExact(receipt,"N",out var mark) ||
           mark==Guid.Empty || mark.ToString("N")!=receipt || width<3 || height<1 || (long)width*height>int.MaxValue ||
           at<0 || at>=width*height || seats<2 || w.Seat<0 || w.Seat>=seats || !IsReadyFlag(l,"WorldWrap") ||
           !UniqueKeys(l) || !UniqueKeys(m) ||
           m.I("SandboxFrame")!=w.Frame || l.I("SandboxFrame")<0 || l.I("SandboxFrame")>=w.Frame ||
           l.I("SeatObservationSequence")<=0 || m.I("SeatObservationSequence")<=l.I("SeatObservationSequence") ||
           !(Stamp(l,"CapturedAtUtc")<Stamp(m,"CapturedAtUtc")) || JoinedNumber(l.P("EmpireGuid"))=="" ||
           string.IsNullOrWhiteSpace(l.S("GameId")) || string.IsNullOrWhiteSpace(l.S("LoadId")) ||
           !Version.TryParse(l.S("BridgeVersion"),out var version) || version<new Version(0,6,20) ||
           new[]{"GameId","LoadId","BridgeVersion","EmpireGuid","WorldWrap"}.Any(k=>!SameData(l.P(k),m.P(k))))return null;
        var force=first.P("Military");var updated=last.P("Military");
        if(!HasRows(force,"ActiveBattles") || force.List("ActiveBattles").Any() ||
           !HasRows(force,"ActiveSieges") || force.List("ActiveSieges").Any() ||
           updated.List("ActiveBattles").ToArray() is not [var battle] ||
           updated.List("ActiveSieges").ToArray() is not [var siege])return null;
        string id=JoinedNumber(battle.P("BattleGuid")),siegeId=JoinedNumber(siege.P("SiegeGuid"));
        var turn=battle.P("ViewerTurn");var report=battle.P("Report");
        int peer=battle.I("DefenderEmpireIndex");
        int origin=JoinedOne(force,"OwnArmies","ArmyGuid",army).I("TileIndex");
        bool Cell(J x,int tile)=>tile>=0 && tile<width*height && x.I("TileIndex")==tile &&
            x.I("Column")==tile%width && x.I("Row")==tile/width;
        if(!FieldNeighbor(origin,at,width,l.B("WorldWrap")) || !UniqueKeys(battle) || !UniqueKeys(siege) || !UniqueKeys(turn) || !UniqueKeys(report) ||
           !FieldFalse(battle,"AttackerConfirmationReady") ||
           !UniquePositive([army,selected,id,city,siegeId]) || !CurrentOwnContender(battle,w.Seat,army) ||
           peer>=seats || JoinedNumber(battle.P("AttackerMainArmyGuid"))!=army ||
           battle.I("BattleTileIndex")!=origin || battle.I("BattleColumn")!=origin%width || battle.I("BattleRow")!=origin/width ||
           battle.I("ViewerBattleSlot")!=0 || battle.P("NativeBattleIndex").Known() || battle.S("BattleState")!="Siege" ||
           battle.S("BattleType")!="Siege" || !FieldFalse(battle,"IsFinished") || !FieldFalse(battle,"IsAmbush") ||
           battle.P("CurrentRound").ValueKind!=JsonValueKind.Null || battle.I("MaximumRoundCount")<1 ||
           !turn.B("RequireManualBattles") || !turn.B("PlayerControlEnabled") || turn.S("OwnGroupRole")!="Attacker" ||
           turn.S("ViewerRole")!="Attacker" || turn.I("CurrentTurn")!=0 || !turn.B("CanContinueSiegeNow") ||
           !turn.B("CanAbandonSiegeNow") || !new[]{"ForceAIControl","AutoDeploy","OwnConfirmationReady",
             "DeploymentReady","WantsToContinueSiege","CanConfirmNow"}.All(k=>FieldFalse(turn,k)) ||
           report.I("AttackerEmpireIndex")!=w.Seat || report.I("DefenderEmpireIndex")!=peer ||
           !report.B("Available") || report.S("SimulationBattleState")!="Siege" || report.I("OwnEndRoundCount")!=0 ||
           report.I("AttackerTileIndex")!=origin || report.I("DefenderTileIndex")!=at ||
           report.P("RoundCount").ValueKind!=JsonValueKind.Null)return null;
        var included=siege.List("BesiegingArmyGuids").Select(JoinedNumber).ToArray();
        if(JoinedNumber(siege.P("BattleGuid"))!=id || JoinedNumber(siege.P("SettlementGuid"))!=city ||
           siege.S("SiegeState")!="WaitTurn" || siege.I("ViewerBattleSlot")!=0 ||
           siege.P("NativeBattleIndex").Known() || siege.S("ViewerRole")!="Besieger" ||
           siege.I("BesiegerEmpireIndex")!=w.Seat || siege.I("MainBesiegerEmpireIndex")!=w.Seat ||
           siege.I("DefenderEmpireIndex")!=peer || !siege.B("IsVisibleToViewer") || !FieldFalse(siege,"SiegeDataStale") ||
           !siege.B("WaitingForBesiegerFirstAction") || !siege.B("CanLaunchAssault") || !FieldFalse(siege,"CanLaunchSortie") ||
           !UniquePositive(included) || !included.Contains(army) ||
           !included.Contains(JoinedNumber(siege.P("BesiegerArmyGuid"))) || battle.S("OwnEngagementReceipt")!=receipt)return null;
        string[] members=[];int territory=-1;string label="";
        foreach(bool post in new[]{false,true}){
            var v=post?last:first;var meta=v.P("Meta");var map=v.P("Map");var military=v.P("Military");
            if(!UniqueKeys(map) || !UniqueKeys(military) || !meta.B("IsAlive") || meta.I("Turn")!=w.T || meta.I("EmpireIndex")!=w.Seat ||
               meta.I("NumberOfMajorEmpires")!=seats || meta.I("WorldWidth")!=width || meta.I("WorldHeight")!=height ||
               meta.P("WorldSeed").Known() || !HasRows(v,"UnavailableSections") || v.List("UnavailableSections").Any() ||
               !map.B("HexTilesIncluded") || !HasRows(military,"VisibleForeignArmies") ||
               !HasRows(v.P("EventsAndNotifications"),"RecentNotifications") ||
               map.List("ExploredHexTiles").Where(q=>q.I("TileIndex")==at || q.P("VisibleDistrictGuid").Value()==selected)
                 .Take(2).ToArray() is not [var tile] || !Cell(tile,at) || !UniqueKeys(tile) || tile.S("VisibilityState")!="LiveVisible" ||
               JoinedNumber(tile.P("VisibleDistrictGuid"))!=selected || string.IsNullOrWhiteSpace(tile.S("DistrictName")) ||
               military.List("VisibleForeignArmies").Any(a=>a.P("ArmyGuid").Value()==selected) ||
               v.P("EventsAndNotifications").List("RecentNotifications").Any(n=>n.S("EngagementReceipt")==receipt))return null;
            if(!post){territory=tile.I("TerritoryIndex");label=tile.S("DistrictName");}
            if(territory<0 || tile.I("TerritoryIndex")!=territory || tile.S("DistrictName")!=label ||
               map.List("ExploredTerritories").Where(z=>z.I("TerritoryIndex")==territory).Take(2).ToArray() is not [var region] ||
               !UniqueKeys(region) || region.I("OwnerEmpireIndex")!=peer || JoinedNumber(region.P("SettlementGuid"))!=city)return null;
            var own=JoinedOne(military,"OwnArmies","ArmyGuid",army);
            if(!Cell(own,origin) || !UniqueKeys(own) || !UniqueKeys(own.P("OwnCondition")) || own.I("OwnerEmpireIndex")!=w.Seat || !own.P("OwnCondition").B("OwnRosterVerified") ||
               own.P("IsLocked").ValueKind!=(post?JsonValueKind.True:JsonValueKind.False) ||
               own.At("OwnCondition.IsLockedByBattle").ValueKind!=own.P("IsLocked").ValueKind ||
               (post?own.I("ViewerBattleSlot")!=0:own.P("ViewerBattleSlot").ValueKind!=JsonValueKind.Null) ||
               own.P("NativeBattleIndex").Known() ||
               !FieldFalse(own.P("OwnCondition"),"HasGoToAction") || !FieldFalse(own.P("OwnCondition"),"CanFurtherGoToAction") ||
               own.P("GoToDestinationTurn").ValueKind!=JsonValueKind.Null ||
               own.At("OwnCondition.BattleRole").ValueKind!=JsonValueKind.String ||
               own.At("OwnCondition.BattleRole").Value()!=(post?"MainParticipant":"") ||
               own.P("GoToDestinationTileIndex").ValueKind!=JsonValueKind.Null)return null;
            var ids=own.List("Units").Select(u=>JoinedNumber(u.P("UnitGuid"))).Order().ToArray();
            if(!post)members=ids;
            if(ids.Length<1 || own.I("UnitsTotalCount")!=ids.Length || !UniquePositive(ids) || !ids.SequenceEqual(members) ||
               military.List("OwnArmies").Any(a=>a.P("ArmyGuid").Value()!=army &&
                   a.List("Units").Any(u=>ids.Contains(u.P("UnitGuid").Value()))))return null;
        }
        // Bind each whole own formation separately. The siege lead is not necessarily the initiating army.
        var rows=report.List("Units").Where(x=>x.I("EmpireIndex")==w.Seat).ToArray();
        var idsInBattle=rows.Select(o=>JoinedNumber(o.P("BattleUnitGuid"))).ToArray();
        var ownIds=rows.Select(o=>JoinedNumber(o.P("UnitGuid"))).ToArray();
        if(!UniquePositive(idsInBattle.Concat(ownIds).Concat(included).Concat([selected,id,city,siegeId])) ||
           !included.Order().SequenceEqual(rows.Select(q=>JoinedNumber(q.P("ArmyGuid"))).Distinct().Order()) ||
           !rows.Where(u=>JoinedNumber(u.P("ArmyGuid"))==army).Select(u=>JoinedNumber(u.P("UnitGuid"))).Order().SequenceEqual(members) ||
           rows.Any(u=>!UniqueKeys(u) || !u.B("IsVisibleToViewer") || !u.B("IsUndeployed") || !FieldFalse(u,"IsDead") ||
              u.S("BattleUnitState")!="BeforeBattle" || !included.Contains(JoinedNumber(u.P("ArmyGuid")))))return null;
        foreach(string group in included){
            var own=JoinedOne(updated,"OwnArmies","ArmyGuid",group);
            var ids=rows.Where(q=>JoinedNumber(q.P("ArmyGuid"))==group).Select(u=>JoinedNumber(u.P("UnitGuid"))).Order();
            if(!UniqueKeys(own) || !UniqueKeys(own.P("OwnCondition")) ||
               own.I("OwnerEmpireIndex")!=w.Seat || !own.B("IsLocked") || !own.P("OwnCondition").B("IsLockedByBattle") ||
               !own.P("OwnCondition").B("OwnRosterVerified") || own.I("UnitsTotalCount")!=ids.Count() ||
               !ids.SequenceEqual(own.List("Units").Select(u=>JoinedNumber(u.P("UnitGuid"))).Order()))return null;
        }
        if(ownIds.Any(k=>updated.List("OwnArmies").SelectMany(a=>a.List("Units")).Count(u=>u.P("UnitGuid").Value()==k)!=1))return null;
        return new(army,id,origin,at,battle.I("MaximumRoundCount"),members,rows);
    }
}
