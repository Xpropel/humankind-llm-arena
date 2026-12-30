#nullable disable
using System;
using System.Globalization;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    public sealed partial class LateMapVisibility
    {
        // A current station, harbor or terrain tooltip must refer to the same map
        // definition, not merely an allocated slot left on this tile.
        public bool ForeignDefinition(int index,ulong guid,int owner,string definition)
        {
            var cell=Cell(index);
            if(cell==null || cell.VisibilityState!="LiveVisible" || cell.VisibleDistrictGuid!=guid ||
                string.IsNullOrWhiteSpace(definition) || cell.DistrictName!=definition ||
                owner==view.Meta.EmpireIndex || owners.ContainsKey(guid))return false;
            var area=Area(cell.TerritoryIndex);
            return area!=null && area.OwnerEmpireIndex!=view.Meta.EmpireIndex &&
                (!(area.OwnerEmpireIndex is int known) || known<0 || known==owner);
        }

        public static bool PublicDistrictCard(DistrictCombatDetailDto row)
        {
            if(row?.IsOwnedByViewer!=false || row.FortificationHealthRatioExact.HasValue ||
                row.FortificationHealthRegenExact.HasValue || row.FortificationBonusExact.HasValue ||
                row.AntiAirCombatStrengthExact.HasValue || row.BombardmentDamageMultiplierExact.HasValue ||
                row.HasTrainStation==false || row.AllowsShipping==false || row.HasAirport==false || row.IsHolySite.HasValue ||
                row.InactiveFlags!=null || row.DistrictStatus!=null && row.DistrictStatus!="Inactive")return false;
            string text=row.FortificationBonusDisplay;
            if(text==null)return row.FortificationBonusDisplaySource==null &&
                (row.HasTrainStation==true || row.AllowsShipping==true || row.HasAirport==true || row.DistrictStatus!=null);
            // The native tooltip emits an invariant "0.#" string. Do not accept a
            // substitute raw measurement, additional precision or arbitrary labels.
            if(row.FortificationBonusDisplaySource!="FixedPointExtension.Format" || text.Length==0 ||
                !decimal.TryParse(text,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var value) ||
                value<0m)return false;
            return value.ToString("0.#",CultureInfo.InvariantCulture)==text;
        }

        private static bool DistrictShape(EmpireCompleteHumanView view,DistrictCombatDetailDto row)
        {
            if(!Version.TryParse(view?.Meta?.BridgeVersion,out var build) || build<new Version(0,6,20))
                return row.FortificationBonusDisplay==null && row.FortificationBonusDisplaySource==null;
            if(row.IsOwnedByViewer==true)return !row.FortificationHealthRegenExact.HasValue &&
                row.FortificationBonusDisplay==null && row.FortificationBonusDisplaySource==null;
            return PublicDistrictCard(row);
        }
    }
}
