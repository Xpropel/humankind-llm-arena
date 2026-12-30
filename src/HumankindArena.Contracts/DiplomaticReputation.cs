using System;
using System.Collections.Generic;

namespace HumankindArena.Contracts
{
    public sealed class ReputationBadge
    {
        public string Name { get; set; } = "";
        public int Level { get; set; }
        // Only the local side of the diplomacy screen receives this array.
        public int? RemainingTurns { get; set; }
    }

    public sealed class DiplomaticReputation
    {
        [NativeSentinel("Unset viewer empire index sentinel (-1 = unknown/unbound).")]
        public int Viewer { get; set; } = -1;
        [NativeSentinel("Unset owner empire index sentinel (-1 = unknown/unbound).")]
        public int Owner { get; set; } = -1;
        [NativeSentinel("Unset turn sentinel (-1 = unknown/unbound).")]
        public int Turn { get; set; } = -1;
        public string DisplayState { get; set; } = "";
        public List<ReputationBadge> Badges { get; set; } = new List<ReputationBadge>();
    }
}
