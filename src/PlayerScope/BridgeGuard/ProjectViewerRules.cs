#nullable disable
using System;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    public static class ProjectViewerRules
    {
        public static bool VisibleSite(TurnMetaAndVictoryState meta, int? owner, int tile, Func<int, bool> visible)
        {
            if (!owner.HasValue || !DiplomaticViewerRules.KnowsMajor(meta, owner.Value) || meta.WorldWidth <= 0 || meta.WorldHeight <= 0 ||
                tile < 0 || tile >= (long)meta.WorldHeight * meta.WorldWidth || visible == null) return false;
            return visible(tile);
        }

        // Called only after resolving the owner's exact active or historical
        // tile. A current district has to identify the same project family.
        public static string ObservedStage(string family,bool active,ulong activeDistrict,string activeName,
            ulong districtId,string districtFamily,string districtName)
        {
            if (districtId==0 || string.IsNullOrWhiteSpace(family) || family!=districtFamily ||
                string.IsNullOrWhiteSpace(districtName))return null;
            if (active)
            {
                if(activeDistrict!=districtId || !string.IsNullOrEmpty(activeName) && activeName!=districtName)return null;
            }
            else if(activeDistrict!=0 || !string.IsNullOrEmpty(activeName))return null;
            return districtName;
        }

        public static bool HasPrivateProgress(ArtificialWonderDto row) =>
            row.ProductionInvestedRatio.HasValue || row.ProgressPercent>=0 ||
            row.RawProductionTimer.HasValue || row.NumberOfRemainingProductionTurns.HasValue ||
            row.RemainingTurns.HasValue || row.ProductionTimeState!=null ||
            row.IsFrozen.HasValue || !string.IsNullOrEmpty(row.EwcFailureFlags);

        // Claims are public. The claimant does not necessarily still control a completed wonder.
        // Coordinates are a single fact. Never release one representation without checking the others.
        public static void RestrictWonder(TurnMetaAndVictoryState meta, ArtificialWonderDto row,
                                          int tile, Func<int, bool> visible)
        {
            int? owner = row.CurrentEmpireIndex;
            if (owner is not >=0 && !row.IsBuilt) owner = row.ClaimerEmpireIndex;
            bool own = owner >= 0 && owner == meta.EmpireIndex;
            // An estimate using this player's bonus cannot be treated as
            // another owner's reward after a claim changes hands.
            bool open = !row.IsClaimedByViewer && row.ClaimCheckKnown==true && row.CanClaimNow &&
                row.ClaimerEmpireIndex is not >=0 && row.CurrentEmpireIndex is not >=0 && !row.IsInConstruction;
            if (row.IsBuilt || !(open || own && row.IsClaimedByViewer && row.ClaimerEmpireIndex==meta.EmpireIndex))
                row.ViewerFameAtCurrentBonusExact=null;
            if (!own || !row.IsClaimedByViewer)
            {
                if (row.ProductionCostSource=="L1Ewc")
                {
                    row.EngineProductionCostExact=null;
                    row.ProductionCost=row.EngineProductionCost=null;
                    row.ProductionCostSource=null;
                    row.IsEngineProductionCostExact=null;
                }
                row.EmpireWideConstructionIndex = -1;
                row.PlacementSettlementGuid = 0;
                row.PlacementSettlementName = string.Empty;
                row.ProductionInvestedRatio = null;
                row.ProgressPercent = null;
                row.RawProductionTimer = null;
                row.NumberOfRemainingProductionTurns = null;
                row.RemainingTurns = null;
                row.ProductionTimeState = null;
                row.IsFrozen = null;
                row.EwcFailureFlags = string.Empty;
            }
            if (tile < 0 || row.Row < 0 || row.Column < 0 || row.Column >= meta.WorldWidth ||
                row.Row >= meta.WorldHeight || (long)row.Row * meta.WorldWidth + row.Column != tile ||
                (!own && !VisibleSite(meta, owner, tile, visible)))
            {
                row.Column = row.Row = row.BuiltTileIndex = -1;
            }
            else row.BuiltTileIndex = row.IsBuilt ? tile : -1;

            int? Public(int? id)=>id.HasValue && DiplomaticViewerRules.KnowsMajor(meta,id.Value) ? id : null;
            row.CurrentEmpireIndex = Public(row.CurrentEmpireIndex);
            row.ClaimerEmpireIndex = Public(row.ClaimerEmpireIndex);
            row.ClaimedByEmpireIndex = Public(row.ClaimedByEmpireIndex);
        }
    }
}
