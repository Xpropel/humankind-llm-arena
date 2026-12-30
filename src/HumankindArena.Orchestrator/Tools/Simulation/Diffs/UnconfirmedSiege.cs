using System.Globalization;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    // Some city attacks do not publish an active receipt. Never infer one from the city.
    // A contradictory or reused token, when present, vetoes attribution for this battle.
    private static bool SiegeReceiptConflict(GameActionResultDto ticket,BattleCompleteState current,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after)
    {
        var issued=ticket.EngagementReceipt;
        var seen=current.OwnEngagementReceipt;
        if (!string.IsNullOrEmpty(seen) && seen!=issued)return true;
        if (string.IsNullOrEmpty(issued))return false;
        return !Guid.TryParseExact(issued,"N",out var id) || id==Guid.Empty ||
            before.Military.ActiveBattles.Any(b=>b?.OwnEngagementReceipt==issued) ||
            after.Military.ActiveBattles.Any(b=>!ReferenceEquals(b,current) && b?.OwnEngagementReceipt==issued) ||
            before.EventsAndNotifications?.RecentNotifications?.Any(n=>n?.EngagementReceipt==issued)==true;
    }

    // An active group siege may list a different first besieger. A participant
    // view can prove the actor's current lock without proving the causal target.
    private static (OrderOutcomeKind Outcome,string Feedback)? CurrentSiegeWithFog(int me,GameActionCommandDto cmd,GameActionResultDto ticket,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after,ulong actor,ulong target,int tile)
    {
        if(cmd.ActionType!="create_battle" || cmd.Parameters is not {Count:3} p ||
            !BoundNativeChange(cmd,ticket,"OrderCreateBattle",before,after) ||
            !ConsistentNativeResult(ticket) || ticket.SubmittedTargetKind!="MainBorough" ||
            ticket.SubmittedTargetTile!=tile || tile<0 || ticket.SubmittedVisibleSettlement!=null ||
            !Guid.TryParseExact(ticket.EngagementReceipt,"N",out var token) || token==Guid.Empty ||
            p.GetValueOrDefault("attackerArmyGuid")!=actor.ToString(CultureInfo.InvariantCulture) ||
            p.GetValueOrDefault("targetGuid")!=target.ToString(CultureInfo.InvariantCulture) ||
            !bool.TryParse(p.GetValueOrDefault("useInstantResolve"),out bool instant) || instant ||
            actor==0 || target==0 || actor==target || me<0 || before.Meta.EmpireIndex!=me ||
            !IdentifiedObservation(before) || !before.Meta.IsAlive || !after.Meta.IsAlive ||
            before.Meta.BridgeVersion!="0.6.20" || before.Meta.WorldSeed!=null || after.Meta.WorldSeed!=null ||
            before.Meta.NumberOfMajorEmpires!=after.Meta.NumberOfMajorEmpires ||
            me>=before.Meta.NumberOfMajorEmpires || before.Meta.Turn<=0 ||
            before.Meta.SeatObservationSequence is not >0 || after.Meta.SeatObservationSequence is not >0 ||
            after.Meta.SeatObservationSequence<=before.Meta.SeatObservationSequence ||
            before.Meta.CapturedAtUtc==default || after.Meta.CapturedAtUtc<=before.Meta.CapturedAtUtc ||
            before.Map?.HexTilesIncluded!=true || after.Map?.HexTilesIncluded!=true)return null;

        int width=before.Meta.WorldWidth;
        if(width<1 || before.Meta.WorldHeight<1 || tile>=(long)width*before.Meta.WorldHeight ||
            before.Map.ExploredHexTiles?.Where(h=>h?.TileIndex==tile).ToArray() is not [var site] ||
            site.VisibilityState!="LiveVisible" || site.Column!=tile%width || site.Row!=tile/width ||
            site.VisibleDistrictGuid!=target || string.IsNullOrWhiteSpace(site.DistrictName) ||
            site.TerritoryIndex<0 || before.Map.ExploredHexTiles.Count(h=>h?.VisibleDistrictGuid==target)!=1 ||
            after.Map.ExploredHexTiles?.Where(h=>h?.TileIndex==tile).ToArray() is not [var fog] ||
            fog.TerritoryIndex!=site.TerritoryIndex || fog.Column!=site.Column || fog.Row!=site.Row ||
            fog.VisibilityState!="ExploredFogged" || fog.VisibleDistrictGuid is >0 ||
            !string.IsNullOrEmpty(fog.DistrictName) || fog.VisibleArmyGuid!=0)return null;

        var first=before.Military;var last=after.Military;
        if(first.OwnArmies.Where(a=>a?.ArmyGuid==actor).ToArray() is not [var prior] ||
            last.OwnArmies.Where(a=>a?.ArmyGuid==actor).ToArray() is not [var own] ||
            prior.OwnerEmpireIndex!=me || own.OwnerEmpireIndex!=me || prior.TileIndex!=own.TileIndex ||
            own.TileIndex<0 || own.TileIndex==tile || own.TileIndex>=(long)width*before.Meta.WorldHeight ||
            prior.OwnCondition is not {IsLockedByBattle:false,OwnRosterVerified:true} ||
            prior.ViewerBattleSlot is >=0 || own.OwnCondition is not {IsLockedByBattle:true,OwnRosterVerified:true} ||
            own.ViewerBattleSlot is not int slot || slot<0 || last.ActiveBattles==null || slot>=last.ActiveBattles.Count ||
            first.ActiveBattles==null || first.ActiveSieges==null || last.ActiveSieges==null)return null;
        var battle=last.ActiveBattles[slot];
        if(battle is not {BattleGuid:>0,BattleType:"Siege",BattleState:"Siege",IsFinished:false,IsAmbush:false,
                ViewerTurn:{OwnContenderVerified:true,OwnGroupRole:"Attacker",ViewerRole:"Attacker",BattleState:"Siege"},
                Report:{Available:true,SimulationBattleState:"Siege",DefenderTileIndex:-1}} ||
            battle.NativeBattleIndex!=null || battle.ViewerBattleSlot!=slot || battle.ViewerTurn.EmpireIndex!=me ||
            battle.AttackerEmpireIndex!=me || battle.AttackerMainArmyGuid!=actor ||
            battle.BattleTileIndex!=own.TileIndex || battle.Report.AttackerTileIndex!=own.TileIndex ||
            !string.IsNullOrEmpty(battle.OwnEngagementReceipt) && battle.OwnEngagementReceipt!=ticket.EngagementReceipt ||
            battle.DefenderEmpireIndex<0 || battle.DefenderEmpireIndex==me ||
            battle.DefenderEmpireIndex>=before.Meta.NumberOfMajorEmpires ||
            first.ActiveBattles.Any(b=>b==null || b.BattleGuid==battle.BattleGuid || b.AttackerMainArmyGuid==actor ||
                b.OwnEngagementReceipt==ticket.EngagementReceipt) ||
            last.ActiveBattles.Any(b=>b==null || !ReferenceEquals(b,battle) && b.OwnEngagementReceipt==ticket.EngagementReceipt) ||
            last.ActiveBattles.Count(b=>b.BattleGuid==battle.BattleGuid || b.ViewerBattleSlot==slot ||
                b.AttackerMainArmyGuid==actor)!=1)return null;
        foreach(var view in new[]{before,after}){
            if(view.Map.ExploredTerritories?.Where(t=>t?.TerritoryIndex==site.TerritoryIndex).ToArray() is not [var region] ||
                region.OwnerEmpireIndex!=battle.DefenderEmpireIndex)return null;
        }
        if(last.ActiveSieges.Where(s=>s!=null && (s.BattleGuid==battle.BattleGuid || s.ViewerBattleSlot==slot ||
                s.BesiegingArmyGuids?.Contains(actor)==true)).ToArray() is not [var siege] ||
            siege.SiegeGuid==0 || siege.BattleGuid!=battle.BattleGuid || siege.ViewerBattleSlot!=slot ||
            siege.NativeBattleIndex!=null || siege.SiegeDataStale || siege.IsVisibleToViewer!=true ||
            siege.ViewerRole!="Besieger" || siege.BesiegerEmpireIndex!=me ||
            siege.MainBesiegerEmpireIndex!=me || siege.DefenderEmpireIndex!=battle.DefenderEmpireIndex ||
            siege.BesiegingArmyGuids is not {Count:>0} members || !members.Contains(actor) ||
            members.Any(id=>id==0) || members.Distinct().Count()!=members.Count ||
            first.ActiveSieges.Any(s=>s==null || s.SiegeGuid==siege.SiegeGuid || s.BattleGuid==battle.BattleGuid ||
                s.BesiegingArmyGuids?.Contains(actor)==true))return null;

        // The bridge only attaches this receipt on the same direct order, ticket and
        // newly initialized district battle. Participant identity alone is insufficient.
        if(battle.OwnEngagementReceipt==ticket.EngagementReceipt)
            return (OrderOutcomeKind.Applied,FormattableString.Invariant($"Siege verified for army {actor} in battleId={battle.BattleGuid} (Siege). The game linked your accepted order to this battle. The selected district is now under fog. Inspect view_panel(tab=\"military\",targetId=\"battle:{battle.BattleGuid}\")."));
        return (OrderOutcomeKind.PendingOrUnverified,FormattableString.Invariant($"Attack accepted. Your army {actor} is locked in the newly observed siege battleId={battle.BattleGuid}. The selected district is now under fog, so its link to this battle is unverified. Do not repeat the attack. Inspect view_panel(tab=\"military\",targetId=\"battle:{battle.BattleGuid}\")."));
    }
}
