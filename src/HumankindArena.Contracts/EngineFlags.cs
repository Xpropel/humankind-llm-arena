using System.Collections.Generic;

namespace HumankindArena.Contracts
{
    /// <summary>Unsigned masks travel as hex strings, including across a JavaScript client.</summary>
    public sealed class EngineFlags
    {
        public string EnumType {get;set;}
        public string MaskHex {get;set;}
        public string[] Names {get;set;}
    }

    public sealed class FormationTarget
    {
        [NativeSentinel("Native invalid tile index sentinel (-1 = unavailable/unselected).")]
        public int Tile {get;set;} = -1;
        public ulong? Entity {get;set;}
        public List<EngineFlags> FailureFlags {get;set;}
    }
}
