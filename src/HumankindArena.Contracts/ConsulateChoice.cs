using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace HumankindArena.Contracts
{
    public sealed class ConsulateOption
    {
        [NativeSentinel("Native invalid empire index sentinel (-1 = unknown viewer).")]
        public int Viewer { get; set; }=-1;
        [NativeSentinel("Native invalid empire index sentinel (-1 = unknown peer).")]
        public int Peer { get; set; }=-1;
        [NativeSentinel("Native invalid turn sentinel (-1 = unknown).")]
        public int Turn { get; set; }=-1;
        public string Agreement { get; set; }="";
        public string Action { get; set; }="";
        public string Flags { get; set; }="";
    }

    public sealed class DemilitarizationState
    {
        [NativeSentinel("Native invalid empire index sentinel (-1 = unknown viewer).")]
        public int Viewer { get; set; }=-1;
        [NativeSentinel("Native invalid turn sentinel (-1 = unknown).")]
        public int Turn { get; set; }=-1;
        public int? Cooldown { get; set; }
        public int? Duration { get; set; }
        public string Flags { get; set; }="";
        public int? ActiveTerritory { get; set; }
        public Dictionary<int,string> TerritoryFlags {get;set;}=new Dictionary<int,string>();
        public List<int> Eligible {get;set;}=new List<int>();
    }
}
