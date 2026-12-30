#nullable disable
using System.Collections.Generic;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    public static class BattleReportReadings
    {
        public const string PartialRoster="Own battle report incomplete. Missing unit rows are unknown.";
    }

    public static class VisibleFortificationExtensions
    {
        public static bool Visible(this VisibleFortification source, EmpireCompleteHumanView v,BattleCompleteState battle)
        {
            if (v?.Map?.HexTilesIncluded!=true || v.Meta==null || v.Meta.WorldWidth<=0 || v.Meta.EmpireIndex<0 ||
                battle?.ViewerTurn==null || battle.ViewerTurn.EmpireIndex!=v.Meta.EmpireIndex ||
                !TacticalGuard.Participant(battle,v.Meta.EmpireIndex) || battle.ViewerTurn.BattleState!=battle.BattleState ||
                battle.ViewerTurn.VisibleArenaTiles?.Contains(source.TileIndex)!=true || source.TileIndex<0 ||
                source.TileIndex>=(long)v.Meta.WorldWidth*v.Meta.WorldHeight || !(source.HealthRatio>=0 && source.HealthRatio<=1) ||
                source.EmpireIndex<0 || source.EmpireIndex!=v.Meta.EmpireIndex &&
                DiplomaticViewerRules.KnownMajorOrUnknown(v.Meta,source.EmpireIndex)!=source.EmpireIndex &&
                v.Diplomacy?.KnownMinorFactions?.Exists(m=>m.MinorEmpireIndex==source.EmpireIndex)!=true)
                return false;
            var cells=v.Map.ExploredHexTiles.FindAll(t=>t.TileIndex==source.TileIndex);
            if (cells.Count!=1)return false;
            var h=cells[0];
            if (h.VisibilityState!="LiveVisible" || h.Column!=source.TileIndex%v.Meta.WorldWidth ||
                h.Row!=source.TileIndex/v.Meta.WorldWidth || string.IsNullOrWhiteSpace(h.DistrictName))return false;
            // Occupation and third-party reinforcement can separate district
            // control from the owner named on the strategic territory.
            if (source.VisibleGroupRole!=null)
                return battle.ViewerTurn.OwnContenderVerified==true &&
                    (source.VisibleGroupRole=="Attacker" || source.VisibleGroupRole=="Defender");
            return (source.EmpireIndex==battle.AttackerEmpireIndex || source.EmpireIndex==battle.DefenderEmpireIndex) &&
                v.Map.ExploredTerritories.FindAll(t=>t.TerritoryIndex==h.TerritoryIndex && t.OwnerEmpireIndex==source.EmpireIndex).Count==1;
        }
    }

    public static class BattleExternalSupportDtoExtensions
    {

        public static bool MatchesRoster(this BattleExternalSupportDto source, MilitaryCompleteState mil,int viewer)
        {
            if (mil==null || viewer<0 || source.EmpireIndex!=viewer || !source.IsVisibleToViewer || source.EntityGuid==0 ||
                source.TileIndex<0 || source.UnitCount is not >0 || string.IsNullOrWhiteSpace(source.SupportType) ||
                source.AttackRange is float range && (range<0 || float.IsInfinity(range) || float.IsNaN(range))) return false;
            if (source.IsSquadron)
                return mil.OwnSquadrons.FindAll(s=>s.SquadronGuid==source.EntityGuid && s.OwnerEmpireIndex==viewer &&
                    s.OwnRosterVerified==true && s.TileIndex==source.TileIndex && s.UnitCount==source.UnitCount && s.Units.Count==source.UnitCount).Count==1;
            return mil.OwnArmies.FindAll(a=>a.ArmyGuid==source.EntityGuid &&
                a.OwnerEmpireIndex==viewer && a.TileIndex==source.TileIndex && a.Units.Count==source.UnitCount).Count==1;
        }
    }

    public static class BattleReinforcementDtoExtensions
    {
        // A remote reinforcement check can consult concealed occupancy and
        // another empire's unlocks. Only expose own-action or public-area facts
        // for a confirmed rejection on the selected army's current square.
        public static bool PublicJoinRefusal(EngineFlags flags)
        {
            if (flags?.EnumType!="BattleReinforcementFailureFlags" || flags.Names?.Length!=1 ||
                !FormationButtonChecks.SafeFlags(new List<EngineFlags>{flags}))return false;
            switch (flags.Names[0])
            {
                case "ActionLocked":
                case "InvalidBattle":
                case "InvalidPosition":
                case "NotYourTurn":
                case "CannotIncludeRetreatingArmy":
                case "CannotJoinInnerAreaOfBattle":
                case "ArmyAlreadyInBattle":return true;
                default:return false;
            }
        }

        public const int FailureFlagNone = 0;
        public const int FailureFlagOccupiedPosition = 16;

        // Pure 0-bit-leak stealth-safe projection of DepartmentOfBattles.GetBattleReinforcementFailureFlag
        // at a live-visible GoTo destination edge tile:
        //   None (0) -> true
        //   OccupiedPosition (16) -> false ONLY if a viewer-visible other army OR a visible
        //                            uncrossable fortified district explains occupancy; otherwise
        //                            (undetected stealthed enemy army) fall back to the stealth-free
        //                            commonFailureFlagRaw (GetCommonBattleReinforcementFailureFlag) so
        //                            empty and stealthed-enemy tiles return mathematically identical
        //                            true/false outputs (0 bits leaked; null only if helper unavailable).
        //   Any other non-zero flag -> false.
        public static bool? ResolveCanJoinAtDestination(
            int failureFlagRaw,
            bool hasVisibleOtherArmyAtDestination,
            bool hasVisibleUncrossableFortifiedDistrictAtDestination,
            int? commonFailureFlagRaw = null)
        {
            if (failureFlagRaw == FailureFlagNone) return true;
            if (failureFlagRaw == FailureFlagOccupiedPosition)
            {
                if (hasVisibleOtherArmyAtDestination || hasVisibleUncrossableFortifiedDistrictAtDestination)
                    return false;
                return commonFailureFlagRaw.HasValue ? (bool?)(commonFailureFlagRaw.Value == FailureFlagNone) : null;
            }
            return false;
        }

        public static bool CanRequestJoin(this BattleReinforcementDto source, bool approach)
        {
            if (!source.OwnCandidate) return source.CanJoin == true; // historical snapshots
            if (source.CanJoinHere != false) return true;
            return approach && source.DestinationTileIndex >= 0 && source.CanJoinAtDestination != false;
        }
    }
}
