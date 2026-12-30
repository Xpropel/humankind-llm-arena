#nullable disable
using System;
using System.Linq;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    // Wire identifiers and seat boundaries only. The game owns the current cooldown,
    // city status and action availability; these do not authorize visibility.
    public static class AffinityGuard
    {
        public const string Builder="builder_industry_mode";
        public const string Scientist="scientist_science_mode";
        public const string Farmer="agrarian_steal_pop";
        public const string Militarist="militarist_raise_militia";
        public const string Cultural="aesthete_culture_bomb";
        public const string Expansionist="expansionist_annex";
        public static string Current(string orientation)
        {
            return (orientation??"").Trim().ToLowerInvariant() switch
            {
                "farmer" or "agrarian"=>Farmer,
                "warmonger" or "militarist"=>Militarist,
                "cultural" or "aesthete"=>Cultural,
                "builder"=>Builder, "scientist"=>Scientist, "expansionist"=>Expansionist,
                _=>""
            };
        }
        public static string Field(string ability) => ability==Cultural?"territoryIndex":
            ability==Expansionist?"armyGuid":"settlementGuid";
        public static bool KnownOwner(EmpireCompleteHumanView v,TerritoryCompleteState t)=>
            t?.OwnerEmpireIndex is int owner && owner!=v.Meta.EmpireIndex && ViewerMapProjection.KnowsOwner(v,owner);


        // StealPopulationTooltipBrick.Bind falls back to a generic brief for
        // non-owned, captured or invalid settlements. Never project a total then.
        public static bool HasMigrationTooltip(AffinityChoice q)
        {
            if (q==null || q.TargetId==0 || string.IsNullOrWhiteSpace(q.FailureFlags))return false;
            foreach (var token in q.FailureFlags.Split(','))
                switch(token.Trim())
                {
                    case "": case "Undefined": case "ActionProhibited": case "NoCitySelected":
                    case "SettlementIsNotYours": case "SettlementStatusPrerequisite": case "SettlementCaptured":return false;
                }
            return true;
        }

        public static bool VisibleContact(EmpireCompleteHumanView v,TerritoryCompleteState t,HexTileCompleteState h)=>
            v?.Meta!=null && h!=null && h.VisibilityState=="LiveVisible" && h.TileIndex>=0 && KnownOwner(v,t) &&
            t.TerritoryIndex==h.TerritoryIndex && !string.IsNullOrWhiteSpace(h.DistrictName);

        // A cursor quote is more specific than general ownership. Require
        // the visible administrative center and its actual settlement.
        public static bool CulturalSite(EmpireCompleteHumanView v,int viewer,int index,out ulong id)
        {
            id=0;
            if(!Controls(v,viewer,index) || !v.Meta.IsAlive || v.Meta.Turn<1 || v.Meta.SandboxFrame<0 ||
                string.IsNullOrWhiteSpace(v.Meta.GameId) || viewer>=v.Meta.NumberOfMajorEmpires ||
                v.Meta.WorldWidth<=0 || v.Meta.WorldHeight<=0 || v.Map.HexTilesIncluded!=true ||
                v.Map.ExploredHexTiles==null || v.Settlements==null ||
                Current(v.EraAndCulture?.AffinityOrientation)!=Cultural)return false;
            var land=v.Map.ExploredTerritories.Single(t=>t?.TerritoryIndex==index);
            int tile=land.AdminCenterTileIndex;
            if(tile<0 || land.SettlementGuid==0 || land.SettlementCenterTileIndex<0 ||
                land.SettlementStatus!="Camp" && land.SettlementStatus!="City")return false;
            var place=v.Settlements.Where(s=>s!=null && s.SettlementGuid==land.SettlementGuid).Take(2).ToArray();
            if(place.Length!=1 || place[0].Status!=land.SettlementStatus || place[0].TileIndex!=land.SettlementCenterTileIndex)return false;
            var centers=v.Map.ExploredHexTiles.Where(h=>h!=null && h.TileIndex==tile).Take(2).ToArray();
            if(centers.Length!=1 || centers[0].TerritoryIndex!=index || centers[0].VisibilityState!="LiveVisible" ||
                centers[0].Column!=tile%v.Meta.WorldWidth || centers[0].Row!=tile/v.Meta.WorldWidth ||
                centers[0].Row>=v.Meta.WorldHeight)return false;
            id=land.SettlementGuid;
            return true;
        }

        public static bool Controls(EmpireCompleteHumanView v,int viewer,int index)
        {
            if (viewer<0 || v?.Meta?.EmpireIndex!=viewer || index<0 || v.Map?.ExploredTerritories==null)return false;
            var rows=v.Map.ExploredTerritories.Where(t=>t?.TerritoryIndex==index).Take(2).ToArray();
            return rows.Length==1 && rows[0].OwnerEmpireIndex==viewer;
        }

        public static bool CurrentTerritory(int seat,int requested,int observedIndex,bool explored,
            int observedOwner,int liveIndex,bool claimed,int liveOwner)=>
            seat>=0 && requested>=0 && observedIndex==requested && explored && observedOwner==seat &&
            liveIndex==requested && claimed && liveOwner==seat;
    }
}
