using System.Globalization;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    // AddActionFlag accumulates into two different masks. ResetRound only
    // clears ActionDoneInRoundFlags. ActionDoneInBattleFlags cannot date an
    // action or recover a missing current-round reading.
    private static string[]? CurrentBattleActions(EngineFlags? flags)
    {
        if (flags?.Names is not {} names || flags.EnumType is not (null or "" or "BattleUnitAction")) return null;
        uint bits=0;
        foreach(string token in names){
            uint bit=token switch {
                "HasMoved"=>1u,"HasAttacked"=>2u,"HasMovedTwice"=>4u,"HasAttackedTwice"=>8u,
                "HasKilled"=>16u,"CannotRetaliate"=>32u,"HasEndedRound"=>65536u,_=>0u
            };
            if (bit==0 || (bits&bit)!=0) return null;
            bits|=bit;
        }
        // Some archived cards predate numeric masks and have a named action only.
        if (string.IsNullOrEmpty(flags.MaskHex))
            return string.IsNullOrEmpty(flags.EnumType) && names.Length>0 ? names : null;
        return string.Equals(flags.MaskHex,"0x"+bits.ToString("X",CultureInfo.InvariantCulture),StringComparison.OrdinalIgnoreCase)
            ? names : null;
    }

    private static string FormatOwnRoundActionsText(EngineFlags flags)
    {
        if (CurrentBattleActions(flags) is not {} names) return "unknown";
        if (names.Length==0) return "none (0x0)";
        string code=string.IsNullOrEmpty(flags.MaskHex)?"":flags.MaskHex+" ";
        return code+"["+string.Join(", ",names)+"]";
    }
}