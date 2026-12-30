using System;
using System.Collections.Generic;
using System.Linq;

namespace HumankindArena.Contracts
{
    public sealed class CampRequestDto
    {
        [NativeSentinel("Unset viewer empire index sentinel (-1 = unknown/unbound).")]
        public int ViewerEmpireIndex {get;set;}=-1;
        [NativeSentinel("Native invalid minor empire index sentinel (-1 = unknown).")]
        public int MinorEmpireIndex {get;set;}=-1;
        public ulong ArmyGuid {get;set;}
        [NativeSentinel("Native invalid camp tile index sentinel (-1 = unavailable).")]
        public int TileIndex {get;set;}=-1;
        // Empty indicates a missing check, not permission to give away territory.
        public bool CanAccept {get;set;}
        public string FailureFlags {get;set;}="";
        // This native quote names a requester. It supplies no list of camps.
        public List<ulong> OfferedCampGuids {get;set;}
        public bool? PlayerSelectsCamp {get;set;}
    }
}
