using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class LiveMapDatabase
{
    // Supplementary catalogue positions are never evaluated candidates. Keep the
    // original ordering and pagination. Visibility comes only from this map read.
    private static void AppendSnapshotSites(StringBuilder output,IReadOnlyList<SnapshotPlacementSiteDto> sites,
        int page,int size,bool requiresSight,IReadOnlyDictionary<int,HexTileCompleteState> cells,
        IReadOnlyList<TerritoryCompleteState> territories,int viewer,ulong city)
    {
        var owned=territories.GroupBy(t=>t.TerritoryIndex).Where(g=>g.Count()==1 &&
            g.First().SettlementGuid==city && g.First().OwnerEmpireIndex==viewer).Select(g=>g.Key).ToHashSet();
        var lines=new StringBuilder();
        string previous="";
        int count=0,width=0;
        foreach(var site in sites.Skip((page-1)*size).Take(size))
        {
            if(site==null || site.TileIndex<0 || site.Column<0 || site.Row<0 || viewer<0 || city==0 ||
               !cells.TryGetValue(site.TileIndex,out var cell) || cell.Column!=site.Column || cell.Row!=site.Row ||
               cell.TerritoryIndex!=site.TerritoryIndex || cell.VisibilityState is not ("LiveVisible" or "ExploredFogged" or "Detected") ||
               site.TerritoryIndex<0 || !owned.Contains(site.TerritoryIndex))
            {
                output.AppendLine("- Snapshot site details unavailable for this page.");
                return;
            }
            string label=cell.VisibilityState=="LiveVisible"?"  [Snapshot | skip]":"  [Fog | skip]";
            string at=$" ({site.Column},{site.Row})";
            if(label!=previous || count==6 || width+at.Length>72)
            {
                if(lines.Length>0)lines.AppendLine();
                lines.Append(label);
                previous=label;
                width=label.Length;
                count=0;
            }
            lines.Append(at);
            width+=at.Length;
            count++;
        }
        output.AppendLine($"- Snapshot only ({sites.Count}) · excluded from the live placement counts. Placement and site details unconfirmed.");
        if(lines.Length==0)return;
        output.AppendLine("  Read only. Skip these snapshot coordinates. Recheck map_city for current candidates before ordering."+
            (requiresSight?" This item also requires live vision.":""));
        output.Append(lines).AppendLine();
    }
}
