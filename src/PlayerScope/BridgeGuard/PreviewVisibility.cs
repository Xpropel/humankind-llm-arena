#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    // Resolve only rows already observed in the selected player's view. No pool IDs
    // and no signal about whether an unobserved formation was filtered out.
    public static class PreviewVisibility
    {
        public static void FinishGroup(BattleGroupPreviewDto group, int? count, int capacity,
            float? nativeStrength, decimal? exactStrength)
        {
            group.ReinforcementCombatStrength = null;
            group.MainArmyInfoIndex = null;
            group.ReinforcementArmyInfoIndexes.Clear();
            group.PotentialThirdPartyArmyInfoIndexes.Clear();
            bool valid = count.HasValue && count.Value >= 0 && count.Value <= capacity;
            group.UnitCount = valid ? (int?)group.Units.Count : null;
            // The native preview can initialize a genuinely empty defender roster.
            // No rows plus a non-zero strength is not evidence of an empty group.
            bool complete = valid && group.Units.Count == count && (count > 0 || nativeStrength == 0);
            group.MainCombatStrength = complete ? nativeStrength : null;
            group.MainCombatStrengthExact = complete ? exactStrength : null;
        }

        public static bool MatchesArmy(EmpireCompleteHumanView v, ulong id, int owner, int tile)
        {
            if (v?.Meta == null || v.Military == null || owner < 0 || tile < 0 || id == 0) return false;
            var list = owner == v.Meta.EmpireIndex ? v.Military.OwnArmies : v.Military.VisibleForeignArmies;
            return list != null && list.Count(a => a != null && a.ArmyGuid == id && a.TileIndex == tile &&
                a.OwnerEmpireIndex == owner) == 1;
        }

        // A visible capture cell does not by itself identify its controlling empire.
        public static bool KnownCaptureOwner(EmpireCompleteHumanView view,int owner)
        {
            var meta=view?.Meta;
            if (meta==null || meta.EmpireIndex<0 || owner<0)return false;
            if (owner==meta.EmpireIndex)return true;
            if (meta.NumberOfMajorEmpires<=0)return false;
            return owner<meta.NumberOfMajorEmpires ? DiplomaticViewerRules.KnowsMajor(meta,owner) :
                view.Diplomacy?.KnownMinorFactions?.Count(m=>m!=null && m.MinorEmpireIndex==owner)==1;
        }

        public static bool VisibleMilitiaSite(EmpireCompleteHumanView view,BattlePreviewDto preview)
        {
            if (view?.Meta==null || preview==null || preview.ViewerEmpireIndex!=view.Meta.EmpireIndex ||
                preview.DefenderGuid==0 || preview.DefenderEmpireIndex<0 ||
                preview.DefenderEmpireIndex==view.Meta.EmpireIndex ||
                (preview.DefenderKind!="District" && preview.DefenderKind!="MainBorough"))return false;
            var tile=FieldIdentity.Visible(view,preview.BattleTileIndex);
            if (tile==null || string.IsNullOrWhiteSpace(tile.DistrictName))return false;
            return view.Map.ExploredTerritories?.Count(t=>t!=null && t.TerritoryIndex==tile.TerritoryIndex &&
                t.OwnerEmpireIndex==preview.DefenderEmpireIndex && (!preview.DefenderSettlementGuid.HasValue ||
                    t.SettlementGuid==preview.DefenderSettlementGuid))==1;
        }

        // A potential third-party army is not a confirmed member. Match the
        // native group's actual reinforcement roster and the viewer's current map.
        public static bool ConfirmedReinforcement(EmpireCompleteHumanView view,BattleGroupPreviewDto group,
            ulong army,int empire)
        {
            return army!=0 && group?.ReinforcementArmies?.Count(r=>r!=null && r.ArmyGuid==army &&
                r.EmpireIndex==empire && r.IsVisibleToViewer && FieldIdentity.Visible(view,r.TileIndex)!=null &&
                MatchesArmy(view,army,empire,r.TileIndex))==1;
        }

        public static bool KnownUnit(ArmyCompleteState own, ulong id, string definition) =>
            own?.Units != null && id != 0 && own.Units.Count(u => u?.UnitGuid == id &&
                u.DefinitionName == definition) == 1;
    }
}
