using System.Collections.Generic;

namespace HumankindArena.Contracts
{
    // Bound by the caller, never supplied by a player. No arbitrary tile scan,
    // forced action type, currency, or order parameters.
    public sealed class CityActionSitesQuery
    {
        public PlacementScope Source {get;set;}
        public ulong SettlementGuid {get;set;}
        public string DefinitionName {get;set;}
    }

    public sealed class CityActionSite
    {
        public int? TileIndex {get;set;}
        // Internal equality check against the current own district at this cell.
        public ulong? DistrictGuid {get;set;}
        // Only RazeDistrictPlacementEvaluation supplies a per-site condition.
        public string ConditionFlags {get;set;}
    }

    public sealed class CityActionSitesAnswer
    {
        public CityActionSitesQuery Selection {get;set;}
        public int? ResultFrame {get;set;}
        public string ActionType {get;set;}
        // A missing list is not the same as an evaluated empty selection.
        public List<CityActionSite> Sites {get;set;}
    }
}
