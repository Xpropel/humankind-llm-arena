using System;
using System.Collections.Generic;
using System.Linq;

namespace HumankindArena.Contracts
{
    // Operator transport only. The selected city, queue and time are never
    // taken from arbitrary model arguments. The client constructs this scope.
    public sealed class PlacementScope
    {
        public string Game {get;set;}
        public string Load {get;set;}
        [NativeSentinel("Unset placement viewer seat empire index sentinel (-1 = unknown/unbound).")]
        public int Seat {get;set;}=-1;
        [NativeSentinel("Unset placement turn sentinel (-1 = unknown/unbound).")]
        public int Turn {get;set;}=-1;
        [NativeSentinel("Unset placement simulation SandboxFrame sentinel (-1 = unknown/unbound).")]
        public int Frame {get;set;}=-1;
        public ulong[] Queue {get;set;}
        public int[] QueueSites {get;set;}
    }

    // A group has no global ID. Its membership is only returned if all
    // members are owned, live-visible and present in this city's own list.
    public sealed class BoroughGroup
    {
        public bool CanExtend {get;set;}
        public List<int> Sites {get;set;}=new List<int>();
        public List<int> Contributors {get;set;}=new List<int>();
    }

    public sealed class BoroughLayout
    {
        public List<BoroughGroup> Groups {get;set;}=new List<BoroughGroup>();
        public List<string> NeedsExtension {get;set;}=new List<string>();
        public List<string> Unrestricted {get;set;}=new List<string>();
    }
}
