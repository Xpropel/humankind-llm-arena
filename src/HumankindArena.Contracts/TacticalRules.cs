using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace HumankindArena.Contracts
{
    /// <summary>A selection on the current player's battle panel. The tool never accepts a seat override.</summary>
    public sealed class BattleCellRequest
    {
        [NativeSentinel("Unset battle cell request viewer empire index sentinel (-1 = unknown/unbound).")]
        public int Viewer { get; set; } = -1;
        public string GameId { get; set; } = "";
        public string LoadId { get; set; } = "";
        [NativeSentinel("Unset battle cell request turn sentinel (-1 = unknown/unbound).")]
        public int Turn { get; set; } = -1;
        public ulong BattleGuid { get; set; }
        public string Phase { get; set; } = "";
        [NativeSentinel("Unset battle turn sentinel (-1 = unknown/unbound).")]
        public int BattleTurn { get; set; } = -1;
        [NativeSentinel("Unset battle round sentinel (-1 = unknown/unbound).")]
        public int Round { get; set; } = -1;
        public ulong Unit { get; set; }
        [NativeSentinel("Unset battle cell origin tile index sentinel (-1 = unavailable).")]
        public int From { get; set; } = -1;
        [NativeSentinel("Unset battle cell destination tile index sentinel (-1 = unavailable).")]
        public int To { get; set; } = -1;
        public string Target { get; set; } = "";
        public int ReservePosition {get;set;}
        /// <summary>Player-selected approach for a move-and-attack. Omission lets the game choose.</summary>
        public int? PenultimateTileIndex { get; set; }
    }

    public sealed class BattleCellResult
    {
        public bool Succeeded { get; set; }
        public BattleCellRequest Selection { get; set; }
        [NativeSentinel("Native invalid SandboxFrame simulation frame sentinel (-1 = unavailable/unpopulated).")]
        public int SandboxFrame { get; set; } = -1;
        public string Action { get; set; } = "";
        public List<int> Path { get; set; } = new List<int>();
        public List<int> Reachable { get; set; } = new List<int>();
        public bool Ranged { get; set; }
        public bool? OutOfSight { get; set; }
        public int? LineOfSightObstructionTileIndex { get; set; }
        /// <summary>Returned by the engine only for a validated attack path.</summary>
        public int? PenultimateTileIndex { get; set; }
        public EngineFlags ActionFailureMask { get; set; }
        public string ActorRestriction {get;set;} = "";
        public BattleExchangeForecast Forecast {get;set;}
    }

    // Only the highlighted positions. The native target IDs and unfiltered
    // count stay inside the bridge. The cursor binds the center to its path.
    public sealed class BattleTargetHighlights
    {
        public BattleCellResult Cursor {get;set;}
        /// <summary>Native movement-cursor flags for this verified read-only selection, never order permission.</summary>
        public string CursorFailureFlags {get;set;}
        [NativeSentinel("Native invalid battle highlight origin tile index sentinel (-1 = unavailable).")]
        public int OriginTileIndex {get;set;}=-1;
        public List<int> Tiles {get;set;}
    }

    /// <summary>Raw breakdown type and signed gain for one selected combatant.
    /// Only the player's own lines may carry their native display text.</summary>
    public sealed class BattleStrengthLine
    {
        public string BaseValue { get; set; }
        public ulong? BaseValueCode { get; set; }
        public decimal? Gain { get; set; }
        public string OwnLabel { get; set; }
    }

    /// <summary>One own actor and one visible unit or fortification. Secondary damage,
    /// target identifiers, random samples and hidden modifiers are never exported.</summary>
    public sealed class BattleExchangeForecast
    {
        public ulong OwnBattleUnit {get;set;}
        [NativeSentinel("Native invalid battle contact tile index sentinel (-1 = unavailable/no contact).")]
        public int ContactTile {get;set;}=-1;
        public bool TargetIsFortification { get; set; }
        public int? AttackerTileIndex { get; set; }
        public List<BattleStrengthLine> OwnCombatStrengthBreakdown { get; set; }
        public List<BattleStrengthLine> ContactCombatStrengthBreakdown { get; set; }
        public float? OwnStrength {get;set;}
        public float? ContactStrength {get;set;}
        public float? DamageMin {get;set;}
        public float? DamageMax {get;set;}
        public float? ResponseMin {get;set;}
        public float? ResponseMax {get;set;}
    }
}
