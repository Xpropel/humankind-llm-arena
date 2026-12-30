using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace HumankindArena.Contracts
{
    // One horizon for the current viewer selection. The player cannot set a vision mask or origin.
    public sealed class MovementSelection
    {
        public string GameId {get;set;}
        public string LoadId {get;set;}
        [NativeSentinel("Unset movement query viewer empire index sentinel (-1 = unknown/unbound).")]
        public int Viewer {get;set;}=-1;
        [NativeSentinel("Unset movement query turn sentinel (-1 = unknown/unbound).")]
        public int Turn {get;set;}=-1;
        [NativeSentinel("Unset movement query origin tile index sentinel (-1 = unavailable).")]
        public int Origin {get;set;}=-1;
        public ulong Army {get;set;}
        public string Roster {get;set;}
        public int? MaxTurns {get;set;}
    }

    public sealed class MovementRange
    {
        public MovementSelection Selection {get;set;}
        [NativeSentinel("Native invalid SandboxFrame simulation frame sentinel (-1 = unavailable/unpopulated).")]
        public int SandboxFrame {get;set;}=-1;
        // Transport state and engine path verdict have different lifetimes.
        public string RequestStatus {get;set;}
        public string PathResultStatus {get;set;}
        // Set only for a completed native breadth-first query that returned
        // Fail with a zero-length closed set. Never expose unfiltered counts.
        public bool? NoReachableTiles {get;set;}
        public string ObservationIssue {get;set;}
        public List<int> VisibleStops {get;set;}=new List<int>();
    }
}
