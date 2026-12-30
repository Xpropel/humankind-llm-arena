using System.Collections.Generic;

namespace HumankindArena.Contracts
{
    /// <summary>
    /// Batch 2 (P0-B): request body for the read-only wonder placement preview
    /// (<c>POST /api/v1/empires/{empireIndex}/wonder-placement-preview</c>).
    /// Live selections require the specific owned city under the placement cursor.
    /// This is a pure read: no order, no claim state mutation, no Influence spend.
    /// </summary>
    public sealed class WonderPlacementPreviewRequestDto
    {
        /// <summary>Wonders / empire-wide construction definition name (e.g. "Extension_ArtificialWonder_Era3_AngkorWat").</summary>
        public string DefinitionName { get; set; } = string.Empty;

        /// <summary>Explicit owned settlement. Zero and omission are invalid for a live cursor.</summary>
        public ulong? SettlementGuid {get;set;}
        public string LoadId {get;set;}
        public int? ExpectedTurn {get;set;}
    }

    /// <summary>
    /// Player-visible placement sites are independent from the engine's claim decision.
    /// </summary>
    public sealed class WonderPlacementPreviewDto
    {
        public bool Succeeded { get; set; }
        public string LoadId {get;set;}
        public int? Turn {get;set;}
        public int? ResultFrame {get;set;}
        public string RequestStatus {get;set;}
        public List<int> EngineFimsSortedTileIndices {get;set;}
        public ulong SettlementGuid { get; set; }
        public string Message { get; set; } = string.Empty;

        public string DefinitionName { get; set; } = string.Empty;
        [NativeSentinel("Native invalid empire index sentinel (-1 = unknown).")]
        public int EmpireIndex { get; set; } = -1;

        /// <summary>Total engine-valid placement tiles across the evaluated settlements. Null if unavailable.</summary>
        public int? ValidTileCount { get; set; }

        /// <summary>Engine exclusion radius for national projects (null = not applicable / unknown).</summary>
        public int? ExclusionRadius { get; set; }

        /// <summary>Flat list of engine-valid tile indexes (viewer-explored only; may be capped by the Bridge).</summary>
        public List<int> ValidTileIndices { get; set; } = new List<int>();

        /// <summary>
        /// Full per-tile placement options (reusing <see cref="DistrictPlacementOptionDto"/>); the Bridge may
        /// populate only TileIndex/Column/Row/TerritoryIndex when no FIMS evaluation is available.
        /// </summary>
        public List<DistrictPlacementOptionDto> ValidTiles { get; set; } = new List<DistrictPlacementOptionDto>();

        /// <summary>Per-settlement breakdown (only own settlements are ever emitted).</summary>
        public List<WonderPlacementSiteDto> PerSettlement { get; set; } = new List<WonderPlacementSiteDto>();

        /// <summary>True when <see cref="ValidTileIndices"/>/<see cref="ValidTiles"/> were capped by the Bridge.</summary>
        public bool ValidTilesTruncated { get; set; }

        public List<string> Warnings { get; set; } = new List<string>();
    }

    /// <summary>Batch 2 (P0-B): per-settlement wonder placement site summary (viewer-owned settlements only).</summary>
    public sealed class WonderPlacementSiteDto
    {
        public ulong SettlementGuid { get; set; }
        public string SettlementName { get; set; } = string.Empty;
        public int? ValidTileCount { get; set; }

        /// <summary>Engine-valid tile indexes of this settlement (may be capped by the Bridge).</summary>
        public List<int> ValidTileIndices { get; set; } = new List<int>();
    }
}
