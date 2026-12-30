#nullable disable
using System;
using System.Linq;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    public static partial class CombatPreviewChecks
    {
        public const int UnitTagAsAbilityStealthIndex = 27;

        public static bool UnitHasTacticalStealth(bool[] tagAsAbilities, decimal? stealthValue)
        {
            if (tagAsAbilities == null || tagAsAbilities.Length <= UnitTagAsAbilityStealthIndex) return true;
            if (tagAsAbilities[UnitTagAsAbilityStealthIndex]) return true;
            return !stealthValue.HasValue || stealthValue.Value > 0m;
        }

        public static bool IsSimplifiedEnemyVisibleForInstantPreview(
            bool isOwn, bool collectionVisible, bool hasStealth, bool hasLiveDetectedBattleUnit)
        {
            if (isOwn) return true;
            if (!collectionVisible) return false;
            return !hasStealth || hasLiveDetectedBattleUnit;
        }

        public static bool ShouldCountForeignAirPatroller(bool territoryLiveVisible, bool? collectionInvisible) =>
            territoryLiveVisible && collectionInvisible == false;

        public static bool? UnitIsStealthForBattle(bool[] tagAsAbilities) =>
            tagAsAbilities != null && tagAsAbilities.Length > UnitTagAsAbilityStealthIndex
                ? (bool?)tagAsAbilities[UnitTagAsAbilityStealthIndex]
                : null;

        public static bool CurrentStealthLayer(EmpireCompleteHumanView v) =>
            Version.TryParse(v?.Meta?.BridgeVersion,out var version) && version>=new Version(0,6,20);

        // The unclaimed pin requires one explored tile. When an administrative
        // center replaces it, require that actual center in this seat's map.
        public static TerritoryCompleteState StealthPin(EmpireCompleteHumanView v,int index)
        {
            var m=v?.Meta;
            if(m==null || m.EmpireIndex<0 || m.EmpireIndex>=m.NumberOfMajorEmpires || m.EmpireGuid==0 ||
                !m.IsAlive || m.WorldSeed.HasValue || index<0 || index>short.MaxValue ||
                v.UnavailableSections?.Count!=0 || v.Map?.HexTilesIncluded!=true ||
                v.Map.ExploredHexTiles==null || !ExploredTerritory(v,index) ||
                m.WorldWidth<=0 || m.WorldHeight<=0 || v.EraAndCulture==null ||
                string.IsNullOrWhiteSpace(v.EraAndCulture.CurrentEraName))return null;
            var area=v.Map.ExploredTerritories.First(x=>x!=null && x.TerritoryIndex==index);
            bool center=area.Claimed==true;
            if(!area.Claimed.HasValue || !area.OwnerEmpireIndex.HasValue)return null;
            if(center)
            {
                if(area.OwnerEmpireIndex<0 || area.AdminCenterTileIndex<0 ||
                    (area.OwnerEmpireIndex!=m.EmpireIndex && !KnowsAnyEmpire(v,area.OwnerEmpireIndex.Value)))
                    return null;
            }
            else if(area.OwnerEmpireIndex!=-1 || area.AdminCenterTileIndex>=0 || area.SettlementGuid!=0)return null;
            var cells=v.Map.ExploredHexTiles.Where(h=>h!=null && h.TerritoryIndex==index &&
                h.TileIndex>=0 && h.TileIndex<(long)m.WorldWidth*m.WorldHeight &&
                h.Column==h.TileIndex%m.WorldWidth && h.Row==h.TileIndex/m.WorldWidth &&
                (h.VisibilityState=="LiveVisible" || h.VisibilityState=="ExploredFogged"));
            if(!center)return cells.Any()?area:null;
            int tile=area.AdminCenterTileIndex;
            var point=cells.FirstOrDefault(h=>h.TileIndex==tile);
            if(point==null || v.Map.ExploredHexTiles.Count(h=>h?.TileIndex==tile)!=1)return null;
            if(area.OwnerEmpireIndex!=m.EmpireIndex &&
                (point.VisibilityState!="LiveVisible" || !(point.VisibleDistrictGuid>0)))return null;
            return area;
        }

        private static bool SameStealthPin(EmpireCompleteHumanView before,EmpireCompleteHumanView after,
            TerritoryStealthPreviewDto p)
        {
            if(!CurrentStealthLayer(before) && !CurrentStealthLayer(after))return true;
            if(!CurrentStealthLayer(before) || !CurrentStealthLayer(after) ||
                before.Meta.EmpireGuid!=after.Meta.EmpireGuid ||
                before.Meta.NumberOfMajorEmpires!=after.Meta.NumberOfMajorEmpires)return false;
            var a=StealthPin(before,p.TerritoryIndex);
            var b=StealthPin(after,p.TerritoryIndex);
            if(a==null || b==null || a.AdminCenterTileIndex!=b.AdminCenterTileIndex ||
                a.Claimed!=b.Claimed || a.OwnerEmpireIndex!=b.OwnerEmpireIndex ||
                a.SettlementGuid!=b.SettlementGuid ||
                before.EraAndCulture.CurrentEraIndex!=after.EraAndCulture.CurrentEraIndex ||
                before.EraAndCulture.CurrentEraName!=after.EraAndCulture.CurrentEraName)return false;
            if(a.Claimed==true && a.OwnerEmpireIndex!=before.Meta.EmpireIndex &&
                before.Map.ExploredHexTiles.First(h=>h?.TileIndex==a.AdminCenterTileIndex).VisibleDistrictGuid!=
                after.Map.ExploredHexTiles.First(h=>h?.TileIndex==b.AdminCenterTileIndex).VisibleDistrictGuid)return false;
            if(p.EmpireDetectionExact.HasValue || p.HostileDetectionExact.HasValue ||
                p.DetectionDisplaySource!="FormatUtils.FormatMilitaryStat" ||
                string.IsNullOrWhiteSpace(p.EmpireDetectionDisplay) ||
                string.IsNullOrWhiteSpace(p.HostileDetectionDisplay))return false;
            foreach(var row in p.KnownEmpireDetections)
                if(row==null || row.EmpireIndex==before.Meta.EmpireIndex || row.EmpireIndex<0 ||
                    row.EmpireIndex>=before.Meta.NumberOfMajorEmpires || row.DetectionExact.HasValue ||
                    row.DetectionDisplaySource!="FormatUtils.FormatAmount" ||
                    string.IsNullOrWhiteSpace(row.DetectionDisplay))return false;
            return !p.HostileDetectionKnownEmpireIndex.HasValue ||
                p.KnownEmpireDetections.Any(r=>r.EmpireIndex==p.HostileDetectionKnownEmpireIndex.Value);
        }
    }
}
