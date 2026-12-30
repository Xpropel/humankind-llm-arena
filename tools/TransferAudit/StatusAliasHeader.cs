internal sealed partial class Trial
{
    // Diagnostic only. These are R255's shared explicit status domains and the two
    // directed formatter swaps. A header cannot prove database identity or effects.
    private static readonly string[] DefStatusDomains={
        "Status_City_","Status_Settlement_","Status_Unit_","Status_UnitCollection_",
        "Status_Army_","Status_District_","Status_Territory_","Status_Empire_","Status_Battle_"
    };
    private static bool StatusAliasHeader(string key,string target,string selected)
    {
        if(key==selected || !DefStatusDomains.Any(p=>selected.StartsWith(p,StringComparison.Ordinal) &&
           DefLine(selected[p.Length..],@"[A-Za-z][A-Za-z0-9]{0,99}").Success))return false;
        string input=key.StartsWith("GameEffect_Status_",StringComparison.Ordinal)?key["GameEffect_".Length..]:key;
        bool final=target=="status:"+selected;
        if(input==selected)return final;
        string? mapped=input switch{
            "Status_City_Procession" => "Status_Settlement_Procession",
            "Status_Settlement_Defiant" => "Status_City_Defiant",
            _=>null
        };
        if(mapped!=null)return final && selected==mapped;
        // An unqualified ID can reach the bridge unchanged. An explicit domain
        // cannot be discarded. Decline fuzzy, localized and multi-part matches.
        bool simple=input.StartsWith("Status_",StringComparison.Ordinal);
        string stem=simple?input["Status_".Length..]:input;
        return DefLine(stem,@"[A-Za-z][A-Za-z0-9]{0,99}").Success &&
            (final || simple && target=="status:"+input) && DefStatusDomains.Any(p=>selected==p+stem);
    }
}
