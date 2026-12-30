using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace HumankindArena.Contracts
{
    // Local operator data only. These types are never included in a human view, a prompt,
    // a tool schema, or a GameActionBatch. No HTTP body supplies the adjustments.
    public sealed class ExperimentStock
    {
        [NativeSentinel("Unset experiment stock seat empire index sentinel (non-native config default, future int?; -1 = unspecified).")]
        public int Seat { get; set; } = -1;
        public decimal? Money { get; set; }
        public decimal? Influence { get; set; }
    }

    // An operator claim may schedule one more pause. It carries no actions, balance
    // edits, file names or paths, and is bound to a single already held load.
    public sealed class ExperimentStop
    {
        public string Id { get; set; } = "";
        public string GameId { get; set; } = "";
        public string LoadId { get; set; } = "";
        public int StartTurn { get; set; }
        public int StopTurn { get; set; }
        public int SeatCount { get; set; }
    }

    public sealed class ExperimentSetup
    {
        public string Id { get; set; } = "";
        public string SourceTitle { get; set; } = "";
        [NativeSentinel("Unset experiment source save turn sentinel (non-native config default, future int?; -1 = unspecified).")]
        public int SourceTurn { get; set; } = -1;
        public int SeatCount { get; set; }
        public int TargetTurn { get; set; }
        public long ExpiresUtcTicks { get; set; }
        public List<int> InputTurns { get; set; } = new List<int>();
        public List<ExperimentStock> Stocks { get; set; } = new List<ExperimentStock>();
    }
}
