#nullable disable
using System;
using System.Collections.Generic;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{

    /// <summary>
    /// Canonical engine <c>UnitSpawnType</c> names usable by the Batch 3
    /// <c>change_unit_spawn_position</c> action (the engine's <c>None</c> / <c>Count</c> sentinels are
    /// deliberately excluded). Shared by the Bridge action mapping, the Orchestrator static tool schema
    /// and the CliHost availability evaluator so the four-empire enum stays byte-identical.
    /// </summary>
    public static class UnitSpawnTypeNames
    {
        public const string Land = "Land";
        public const string Maritime = "Maritime";
        public const string Air = "Air";
        public const string Missile = "Missile";

        /// <summary>Stable canonical order used by static tool schemas.</summary>
        public static readonly IReadOnlyList<string> All = new[]
        {
            Land, Maritime, Air, Missile
        };

        /// <summary>Case-insensitive validation of a raw spawnType value; sentinels / unknown =&gt; false.</summary>
        public static bool IsValid(string rawSpawnType)
        {
            if (string.IsNullOrEmpty(rawSpawnType)) return false;
            string value = rawSpawnType.Trim();
            for (int i = 0; i < All.Count; i++)
            {
                if (string.Equals(value, All[i], StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }
    }
}
