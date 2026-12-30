using System;
using System.Linq;
using System.Collections.Generic;

namespace HumankindArena.Contracts
{
    public sealed class FormationSelection
    {
        public string GameId { get; set; }
        public string LoadId { get; set; }
        [NativeSentinel("Unset formation query turn sentinel (-1 = unknown/unbound).")]
        public int Turn { get; set; } = -1;
        [NativeSentinel("Unset formation query viewer empire index sentinel (-1 = unknown/unbound).")]
        public int Viewer { get; set; } = -1;
        [NativeSentinel("Unset formation query simulation frame sentinel (-1 = unknown/unbound).")]
        public int FromFrame { get; set; } = -1;
        public bool Air { get; set; }
        public ulong Formation { get; set; }
        [NativeSentinel("Unset formation query tile index sentinel (-1 = unavailable).")]
        public int Tile { get; set; } = -1;
        public ulong[] Units { get; set; } = Array.Empty<ulong>();
    }

    public sealed class FormationButton
    {
        public string Name {get;set;}
        public int? ActionValue {get;set;}
        public bool? Ready {get;set;}
        public float? Money {get;set;}
        public float? Influence {get;set;}
        public float? UnitCost {get;set;}
        public decimal? MoneyExact {get;set;}
        public decimal? InfluenceExact {get;set;}
        public decimal? UnitCostExact {get;set;}
        public int? Duration {get;set;}
        public string UnlockAction {get;set;}
        public bool? NeedUnlock {get;set;}
        public string UnlockType {get;set;}
        public string UnlockName {get;set;}
        public string UnlockSubElement {get;set;}
        public List<EngineFlags> FailureFlags {get;set;}
        public string[] OwnRestrictions {get;set;}=Array.Empty<string>();
        public ulong[] AvailableUnits {get;set;}
        public List<FormationTarget> Targets {get;set;}
    }

    // The three direct outputs of the same native placement check that
    // produced the visible flags. None of these are the generic button price.
    public sealed class CampPlacementPriceDto
    {
        public string GameId {get;set;}
        public string LoadId {get;set;}
        public int? Viewer {get;set;}
        public int? Turn {get;set;}
        public int? Frame {get;set;}
        public int? Tile {get;set;}
        public ulong? ArmyGuid {get;set;}
        public decimal? InstantMoneyCostExact {get;set;}
        public decimal? InstantInfluenceCostExact {get;set;}
        public decimal? InstantUnitCostExact {get;set;}
    }

    public sealed class CurrentSettlementSiteDto
    {
        public int? Tile {get;set;}
        public int? Frame {get;set;}
        public List<EngineFlags> CreateCamp {get;set;}
        public CampPlacementPriceDto CampPrice {get;set;}
        public List<EngineFlags> FoundCity {get;set;}
    }

    public sealed class FormationMenu
    {
        public CurrentSettlementSiteDto CurrentSettlementSite {get;set;}
        public FormationSelection Selection {get;set;}
        [NativeSentinel("Native invalid simulation frame sentinel (-1 = unavailable/unpopulated).")]
        public int Frame {get;set;}=-1;
        public List<FormationButton> Buttons {get;set;}=new List<FormationButton>();
    }
}
