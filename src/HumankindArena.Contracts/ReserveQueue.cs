using System;
using System.Collections.Generic;
using System.Linq;

namespace HumankindArena.Contracts
{
    // One queue per contributing party in the participant's own roster. Position
    // in the UI is 1-based. No internal participant or foreign identifier is sent.
    public sealed class ReserveQueue
    {
        public List<ulong> Units {get;set;}=new List<ulong>();
        public List<ulong> Reorderable {get;set;}=new List<ulong>();
        public bool? EntryAvailable {get;set;}
    }
}
