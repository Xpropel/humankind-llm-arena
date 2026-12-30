using System.Globalization;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.CliHost;

public static partial class NativeCombatPreviewPanels
{
    // InspectLeechTargetsPreview emits a nullable pair. No disclosed flags
    // means the eligibility is equally unknown. A visible, successful row
    // has an explicit "None" from CombatPreviewDescribeArmyFlags.
    public static bool ConsistentLeechFlags(NativeCombatQueryResponse? response)
    {
        if(response==null)return false;
        if(!response.Succeeded || response.Selection?.Kind!=CombatPreviewChecks.LeechTargetsKind)return true;
        if(response.LeechTargets?.Targets is not {} rows)return false;
        foreach(var row in rows){
            if(row==null)return false;
            if(row.FailureFlags==null){
                if(row.CanLeech.HasValue)return false;
                continue;
            }
            if(!row.CanLeech.HasValue || row.CanLeech.Value!=(row.FailureFlags=="None"))return false;
            if(row.CanLeech.Value)continue;
            if(row.FailureFlags.Length is 0 or >4096)return false;
            foreach(var flag in row.FailureFlags.Split('|')){
                if(!FormationButtonChecks.Identifier(flag) || string.Equals(flag,"None",StringComparison.OrdinalIgnoreCase) ||
                    FormationButtonChecks.IsSensitiveFlagName(flag))return false;
                if(flag.StartsWith("0x",StringComparison.Ordinal)){
                    if(!ulong.TryParse(flag.AsSpan(2),NumberStyles.HexNumber,CultureInfo.InvariantCulture,out var bits) || bits==0)return false;
                }else if(!char.IsAsciiLetter(flag[0]) && flag[0]!='_')return false;
            }
        }
        return true;
    }
}
