using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    private static string? ClosedSiegeEvidence(int me,GameActionCommandDto cmd,string op,BattleCompleteState old,GameActionResultDto ticket,
        EmpireCompleteHumanView before,EmpireCompleteHumanView after,bool allowNextTurnBoundary=false)
    {
        // Same numeric format as OccupationReading.Captured. Besieged (1) and Captured (2) can coexist.
        static bool HasBesiegedFlag(string? flags) =>
            !string.IsNullOrWhiteSpace(flags) &&
            (int.TryParse(flags.Trim(),NumberStyles.Integer,CultureInfo.InvariantCulture,out int raw)
                ? raw>=0 && (raw & 1)!=0
                : flags.Split(',', StringSplitOptions.TrimEntries).Contains("Besieged", StringComparer.OrdinalIgnoreCase));
        if (old.BattleState!="Siege" || op is not ("surrender" or "abandon" or "assault") ||
            !ticket.Succeeded || IsTimeoutResult(ticket) ||
            before.Military?.ActiveSieges == null ||
            after.Military?.ActiveSieges == null || after.Military.ActiveBattles == null ||
            before.Settlements is not { } beforeSettlements ||
            after.Settlements is not { } afterSettlements ||
            !after.Military.ActiveSieges.All(s => s != null && s.BattleGuid != old.BattleGuid) ||
            !after.Military.ActiveBattles.All(b => b != null && b.BattleGuid != old.BattleGuid))return null;
        var matches=before.Military.ActiveSieges.Where(s => s != null && s.BattleGuid==old.BattleGuid).Take(2).ToArray();
        if (matches.Length!=1 || !BattleActionPolicy.ForActiveSiege(matches[0],old,me).AllowedSiegeCommands.Contains(op))
            return null;
        var siege=matches[0];
        int tile=siege.TileIndex, w=before.Meta.WorldWidth;
        bool hasTile=tile>=0;
        if (siege.SiegeGuid==0 ||
            before.Military.ActiveSieges.Count(s=>s != null && s.SiegeGuid==siege.SiegeGuid)!=1 ||
            after.Military.ActiveSieges.Any(s=>s.SiegeGuid==siege.SiegeGuid))return null;
        if (hasTile && (w<=0 || tile>=(long)w*before.Meta.WorldHeight ||
            before.Military.ActiveSieges.Count(s=>s != null && s.TileIndex==tile)!=1 ||
            after.Military.ActiveSieges.Any(s=>s.TileIndex==tile) ||
            after.Military.ActiveBattles.Any(b=>b.BattleTileIndex==tile &&
                string.Equals(b.BattleState,"SiegeContinued",StringComparison.OrdinalIgnoreCase))))return null;
        if (after.Settlements != null && after.Settlements.Any(s => s?.ActiveSiege != null &&
            (s.ActiveSiege.SiegeGuid == siege.SiegeGuid || s.ActiveSiege.BattleGuid == old.BattleGuid ||
             (hasTile && s.ActiveSiege.TileIndex == tile))))return null;
        var previous=before.EventsAndNotifications.RecentNotifications;
        var notes=after.EventsAndNotifications.RecentNotifications;
        bool SingleNew(string category,Func<Dictionary<string,string>,bool> check)
        {
            bool TurnMatches(TurnNotificationDto n)
            {
                int? observed=n.ObservedAtTurn??n.Turn;
                if (!allowNextTurnBoundary)
                    return n.FirstSeenTurn==after.Meta.Turn && observed==after.Meta.Turn && n.IsNewThisTurn;
                return after.Meta.Turn==before.Meta.Turn+1 &&
                    ((n.FirstSeenTurn==before.Meta.Turn && !n.IsNewThisTurn && (observed==before.Meta.Turn || observed==after.Meta.Turn)) ||
                     (n.FirstSeenTurn==after.Meta.Turn && n.IsNewThisTurn && observed==after.Meta.Turn));
            }
            var found=notes.Where(n=>n.Category==category && n.DataType==category+"NotificationData" &&
                TurnMatches(n) &&
                (n.ViewerEmpireIndex==null || n.ViewerEmpireIndex==me) &&
                n.Fields!=null && check(n.Fields)).Take(2).ToList();
            return found.Count==1 && !previous.Any(n=>n.NotificationId==found[0].NotificationId) &&
                notes.Count(n=>n.NotificationId==found[0].NotificationId)==1;
        }
        if (op=="assault")
        {
            string? aftermathSummary=null;
            if (!allowNextTurnBoundary)
            {
                if (ParticipantAftermath.NewlyClosed(before,after,old) is {Siege:true,Result:"Victory"} aftermath)
                    aftermathSummary=aftermath.Summary;
            }
            else if (HasClosedBattleResult(before,after,old,out string boundaryAftermath,
                         requiredGroupResult:"Victory",requireSiege:true))
            {
                aftermathSummary=boundaryAftermath;
            }
            if (siege.BesiegerEmpireIndex!=me || siege.SiegeDataStale ||
                !MatchingAcknowledgement(cmd,ticket,"OrderBattleLaunchCityAssault") ||
                ticket.PostOrderResponseValue!=1 ||
                aftermathSummary==null)
                return null;
            ulong capturedCity=siege.SettlementGuid;
            int expectedTile=tile;
            SettlementCompleteState capturedRow;
            if (capturedCity==0)
            {
                // Occluded besieged city center: Siege.SettlementGuid/TileIndex can be 0/-1 before capture,
                // while capture reveals the newly gained settlement in after.Settlements + CityOwnerChanged.
                var gained=afterSettlements.Where(s=>s!=null && s.SettlementGuid!=0 &&
                    !beforeSettlements.Any(b=>b!=null && b.SettlementGuid==s.SettlementGuid) &&
                    (!hasTile || s.TileIndex<0 || s.TileIndex==tile)).Take(2).ToArray();
                if (gained.Length!=1)return null;
                capturedRow=gained[0];
                capturedCity=capturedRow.SettlementGuid;
                if (!hasTile && capturedRow.TileIndex>=0) expectedTile=capturedRow.TileIndex;
            }
            else
            {
                if (beforeSettlements.Any(s=>s!=null && s.SettlementGuid==capturedCity)) return null;
                var afterMatches=afterSettlements.Where(s=>s!=null && s.SettlementGuid==capturedCity &&
                    (!hasTile || s.TileIndex<0 || s.TileIndex==tile)).Take(2).ToArray();
                if (afterMatches.Length!=1) return null;
                capturedRow=afterMatches[0];
            }
            // SiegeContinued(20) keeps Besieged/ActiveSiege set and never captures the city.
            if (capturedRow.ActiveSiege!=null || HasBesiegedFlag(capturedRow.CityFlags))
                return null;
            if (notes.Any(n => n != null && n.Category == "BattleAftermath" &&
                n.Fields != null &&
                n.Fields.GetValueOrDefault("BattleGUID") == old.BattleGuid.ToString(CultureInfo.InvariantCulture) &&
                (string.Equals(n.Fields.GetValueOrDefault("BattleState"), "SiegeContinued", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(n.Fields.GetValueOrDefault("VictoryType"), "SiegeContinued", StringComparison.OrdinalIgnoreCase))))
                return null;
            if (!SingleNew("CityOwnerChanged",f=>
                    f.GetValueOrDefault("CityGUID")==capturedCity.ToString(CultureInfo.InvariantCulture) &&
                    f.GetValueOrDefault("NewEmpireIndex")==me.ToString(CultureInfo.InvariantCulture) &&
                    (expectedTile<0 || !f.TryGetValue("TileIndex",out var tRaw) || tRaw==expectedTile.ToString(CultureInfo.InvariantCulture))))
                return null;
            bool occupied=OccupationReading.Captured(capturedRow) || capturedRow.OriginalEmpireIndex>=0;
            string origNote=occupied && capturedRow.OriginalEmpireIndex>=0 && DiplomaticViewerRules.KnowsMajor(after.Meta,capturedRow.OriginalEmpireIndex)?$"; OriginalOwner=E{capturedRow.OriginalEmpireIndex}":"";
            string stageTag=occupied?$" [Stage=CityOccupied; OwnerTransfer=PendingPeaceOrSurrender{origNote}]":" [Stage=CityControlTransferred; OwnershipVerified=SeeCityOwnerChanged]";
            return $"Siege {old.BattleGuid} assault captured city {capturedCity}. {aftermathSummary}{stageTag}";
        }
        if (ticket.OrderType!=(op=="abandon"?"OrderBattleAbandonSiege":"OrderBattleSurrender"))return null;
        int other=op=="abandon"?siege.DefenderEmpireIndex:siege.BesiegerEmpireIndex;
        bool hasLossEvidence =
            SingleNew("BattleLost",f=>f.GetValueOrDefault("OtherEmpireIndex")==other.ToString(CultureInfo.InvariantCulture) &&
                f.GetValueOrDefault("IsSiege")=="True" &&
                (!hasTile || f.GetValueOrDefault("BattlePosition")==$"({tile%w},{tile/w}#{tile})") &&
                f.GetValueOrDefault("IsRetreat")=="True") ||
            HasClosedBattleResult(before,after,old,out _,requiredVictoryType:"Surrender",requiredGroupResult:"Defeat");
        if (!hasLossEvidence)return null;
        if (op=="abandon")
        {
            ulong id=old.AttackerMainArmyGuid;
            var prior=FieldOperationRules.Army(before,id);
            var current=FieldOperationRules.Army(after,id);
            if (siege.BesiegerEmpireIndex!=me || prior==null || prior.IsRetreating ||
                prior.ViewerBattleSlot!=old.ViewerBattleSlot ||
                (allowNextTurnBoundary
                    ? current!=null && current.ViewerBattleSlot>=0
                    : current?.IsRetreating!=true || current.ViewerBattleSlot>=0))return null;
            return allowNextTurnBoundary
                ? $"Siege {old.BattleGuid} abandoned across turn transition. Your army {id} left the siege."
                : $"Siege {old.BattleGuid} abandoned. Your army {id} is retreating.";
        }
        if (siege.DefenderEmpireIndex!=me)return null;
        ulong city=siege.SettlementGuid;
        int surrenderTile=tile;
        if (city==0)
        {
            var lost=beforeSettlements.Where(s=>s!=null && s.SettlementGuid!=0 &&
                !afterSettlements.Any(a=>a!=null && a.SettlementGuid==s.SettlementGuid) &&
                (!hasTile || s.TileIndex==tile)).Take(2).ToArray();
            if (lost.Length!=1)return null;
            city=lost[0].SettlementGuid;
            if (!hasTile && lost[0].TileIndex>=0) surrenderTile=lost[0].TileIndex;
        }
        else if (beforeSettlements.Count(s=>s!=null && s.SettlementGuid==city && (!hasTile || s.TileIndex==tile))!=1 ||
            afterSettlements.Any(s=>s!=null && s.SettlementGuid==city))
            return null;
        if (!SingleNew("CityOwnerChanged",f=>
                (surrenderTile<0 || f.GetValueOrDefault("TileIndex")==surrenderTile.ToString(CultureInfo.InvariantCulture)) &&
                f.GetValueOrDefault("CityGUID")==city.ToString(CultureInfo.InvariantCulture) &&
                f.GetValueOrDefault("NewEmpireIndex")==other.ToString(CultureInfo.InvariantCulture)))
            return null;
        return $"Siege {old.BattleGuid} ended. Your city {city} changed control to E{other} in your city notification. [Stage=CityControlLost; TreatyOwnership=Separate]";
    }
}
