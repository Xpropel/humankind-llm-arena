using System.Globalization;

namespace HumankindArena.CliHost;

public static class PlayerRuleRanges
{
    // Game enums serialize as Include/Exclude. Historical sidecars also contain
    // Inclusive/Exclusive. Unknown boundaries carry no claim about equality.
    private static bool? Included(string? kind) => kind?.Trim().ToUpperInvariant() switch
    {
        "INCLUDE" or "INCLUSIVE" => true,
        "EXCLUDE" or "EXCLUSIVE" => false,
        _ => null
    };

    public static bool Known(string? kind) => Included(kind).HasValue;

    private static string Read(string? min,string? minType,string? max,string? maxType)
    {
        bool? low=min==null?null:Included(minType);
        bool? high=max==null?null:Included(maxType);
        if(low.HasValue && high.HasValue)
            return (low.Value?"[":"(") + min + ".." + max + (high.Value?"]":")");
        static string Bound(string? value,bool? include) => value==null?"unknown":
            value+(include switch {true=>" included",false=>" excluded",null=>" (boundary unknown)"});
        return "min="+Bound(min,low)+", max="+Bound(max,high);
    }

    public static string Integer(int? min,string? minType,int? max,string? maxType) =>
        Read(min?.ToString(CultureInfo.InvariantCulture),minType,max?.ToString(CultureInfo.InvariantCulture),maxType);

    // Shortest round-trip text avoids moving a threshold by a display rounding step.
    private static string? Number(float? value) =>
        value is float f && float.IsFinite(f)?f.ToString("R",CultureInfo.InvariantCulture):null;

    public static string Fraction(float? min,string? minType,float? max,string? maxType) =>
        Read(Number(min),minType,Number(max),maxType);
}
