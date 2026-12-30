using System.Globalization;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    // Positive movement alone cannot establish that the next transition
    // is legal. Keep fractional balances distinct from an exhausted unit.
    private static string RemainingShare(float fraction)
    {
        float n=fraction*100f;
        string whole=n.ToString("F0",CultureInfo.InvariantCulture);
        if(fraction>0f && fraction<1f && whole is "0" or "100")
            return n.ToString("G6",CultureInfo.InvariantCulture);
        return whole;
    }

    private static string FractionalMove(float mpLeft,float speed,bool compact)
    {
        string value=mpLeft.ToString("G6",CultureInfo.InvariantCulture);
        string allowance=speed.ToString("0.0",CultureInfo.InvariantCulture);
        if(compact)return $"<0.1/{allowance} (>0%, {value} MP, check route)";
        return $"`<0.1/{allowance}` (`>0%`, {value} MP. Check map_route to see whether there is 1 final step left this turn.)";
    }
}
