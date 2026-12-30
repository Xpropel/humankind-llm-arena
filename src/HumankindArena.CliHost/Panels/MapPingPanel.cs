using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static class MapPingPanel
{
    public const string Selector="view_panel(tab=\"diplomacy\",targetId=\"pings\")";
    public static bool Available(EmpireCompleteHumanView v)=>
        v?.Meta is {IsAlive:true} && ActionAvailabilityEvaluator.SupportsBridgeVersion(v,0,6,19) &&
        v.UnavailableSections is {Count:0} && v.Map?.MapPings!=null && PlayerPingScope.Scoped(v);

    public static string Summary(EmpireCompleteHumanView view)
    {
        if (!Available(view))return "";
        var board=view.Map.MapPings;
        int own=board.Items.Count(x=>x.SourceEmpireIndex==board.ViewerEmpireIndex);
        return $"- Map messages · sent {own} · received {board.Items.Count-own}. Open {Selector} for current pins and references.";
    }

    public static string Read(EmpireCompleteHumanView view)
    {
        if (!Available(view))return "No current map message panel. Use a complete player view with a known major contact.";
        var board=view.Map.MapPings;
        var sb=new StringBuilder();
        sb.AppendLine($"## Map messages | E{board.ViewerEmpireIndex} T{board.Turn} F{board.Frame}");
        sb.AppendLine("Contents · "+string.Join(", ",board.Contents));
        sb.AppendLine("Audience options · "+string.Join(", ",board.TargetFilters));
        sb.AppendLine("map_ping create requires x, y, content and targetFilter. The position must be on your explored map.");
        if (board.TargetFilters.Contains("TileOwner"))
            sb.AppendLine("TileOwner requires expectedOwner from a currently visible tile with a known foreign major owner.");
        if (board.TargetFilters.Contains("AllMajorEmpires"))
            sb.AppendLine("AllMajorEmpires can include empires you have yet to meet. A sent marker gives no confirmation of delivery.");
        sb.AppendLine("One active marker per content. To move one, use withdraw, refresh the panel and make a separate decision. For messages addressed to you use acknowledge.");
        if (board.Items.Count==0)sb.AppendLine("No visible map messages.");
        // Keep private native pool ordering out of the player channel.
        foreach (var row in board.Items.OrderBy(x=>x.SourceEmpireIndex).ThenBy(x=>x.Content,StringComparer.Ordinal))
        {
            int tile=row.TileIndex!.Value,w=view.Meta.WorldWidth;
            bool own=row.SourceEmpireIndex==board.ViewerEmpireIndex;
            sb.AppendLine($"- {(own?"Own":"Received")} E{row.SourceEmpireIndex} | {row.Content} @({tile%w},{tile/w}) | "+
                $"op={(own?"withdraw":"acknowledge")} reference={row.Reference}");
        }
        return sb.ToString().TrimEnd();
    }
}
