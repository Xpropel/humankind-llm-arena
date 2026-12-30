using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace HumankindArena.Contracts
{
    /// <summary>Observed map structure. The live entity and pool slot remain private.</summary>
    public sealed class VisibleStrikeSite
    {
        [NativeSentinel("Native invalid strike target tile index sentinel (-1 = unavailable).")]
        public int TileIndex {get;set;}=-1;
        public int? MinorEmpireIndex {get;set;}
        public string Kind {get;set;}
    }

    public sealed class StrikeSelection
    {
        public string GameId { get; set; }
        public string LoadId { get; set; }
        [NativeSentinel("Unset strike preview turn sentinel (-1 = unknown/unbound).")]
        public int Turn { get; set; } = -1;
        [NativeSentinel("Unset strike preview viewer empire index sentinel (-1 = unknown/unbound).")]
        public int Viewer { get; set; } = -1;
        public string Operation { get; set; }
        public ulong Parent { get; set; }
        public ulong[] Units { get; set; }
        [NativeSentinel("Unset strike origin tile index sentinel (-1 = unavailable).")]
        public int From { get; set; } = -1;
        [NativeSentinel("Unset strike target tile index sentinel (-1 = unavailable).")]
        public int Tile { get; set; } = -1;
        public string VisibleTarget { get; set; }
    }

    public sealed class StrikeAnswer
    {
        public StrikeSelection Selection { get; set; }
        [NativeSentinel("Native invalid SandboxFrame simulation frame sentinel (-1 = unavailable/unpopulated).")]
        public int SandboxFrame { get; set; } = -1;
        public BombardPreviewDto Preview { get; set; }
    }
}
