using System.Globalization;
using System.Text.RegularExpressions;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

// Only map cells explicitly identified in this player's rendered page are projected.
// There are no hidden occupants, deposits, order diagnostics or free-text labels.
public sealed record MapCellReading(int Index,int Column,int Row,int Territory,string Sight,
    string Terrain,int Elevation,string Biome)
{
    // null means the page did not carry the channel. Empty is an observed absence.
    public string? NaturalSite {get;init;}
}
public sealed record MapPageReading(int Viewer,int Turn,int Frame,int Width,int Height,int Known,int Visible,
    int? Detected,int Requested,int Ambiguous,MapCellReading[] Cells)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Tools.ReadAlertBoundary? Alert {get;init;}
    private static readonly Regex Cell=new(@"^- \*\*\((\d{1,7}),(\d{1,7})\)\*\*",
        RegexOptions.CultureInvariant|RegexOptions.Multiline|RegexOptions.NonBacktracking);
    static string Name(string? name)=>name is {Length:>0 and <=120} &&
        name.All(c=>char.IsAsciiLetterOrDigit(c) || c is '_' or '-')?name:"";

    // Older LIVE notices have no recorded offset. A notice must never hide
    // a page marker, cell row or a first-page map section, even if indented.
    internal static bool NoticeOnly(string s)=>s.StartsWith("- ",StringComparison.Ordinal) &&
        !s.Contains("[Map E",StringComparison.Ordinal) && !s.Contains("- **(",StringComparison.Ordinal) &&
        !s.Contains("## Hex Cell Inspection",StringComparison.Ordinal) && !s.Contains("**Coverage**",StringComparison.Ordinal);

    static bool PageHeader(string body,string tag)
    {
        int end=body.IndexOf('\n');
        if(end<=tag.Length || end>=body.Length-1)return false;
        var tail=body[tag.Length..end].TrimEnd('\r');
        var match=Regex.Match(tail,@"^([1-9][0-9]{0,9})/([1-9][0-9]{0,9})(?: \| next page=[1-9][0-9]{0,9})?\]$",
            RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1));
        return match.Success && int.TryParse(match.Groups[1].Value,out var page) && int.TryParse(match.Groups[2].Value,out var pages) &&
            page<=pages && tail==(page==pages?$"{page}/{pages}]":$"{page}/{pages} | next page={page+1}]");
    }

    internal static MapPageReading? Capture(string? tool,string? body,EmpireCompleteHumanView? v,
        int viewer,int turn,int? frame)
    {
        if(tool is not ("map_hex" or "map_atlas" or "map_pins") || frame==null || viewer<0 || turn<1 ||
           v?.Meta is not {} meta || meta.EmpireIndex!=viewer || meta.Turn!=turn || meta.SandboxFrame!=frame ||
           meta.WorldWidth<1 || meta.WorldHeight<1 || v.Map is not {HexTilesIncluded:true,ExploredHexTiles:not null} map ||
           string.IsNullOrWhiteSpace(body))return null;
        string tag=$"[Map E{viewer} T{turn} frame {frame} page ";
        if(!body.StartsWith(tag,StringComparison.Ordinal))
        {
            int at=body.IndexOf("\n\n"+tag,StringComparison.Ordinal);
            if(at<0 || !NoticeOnly(body[..at]) || !body.StartsWith("- **[LIVE SIMULTANEOUS-TURN ",StringComparison.Ordinal))return null;
            body=body[(at+2)..];
        }
        if(!PageHeader(body,tag) || body.IndexOf("[Map E",1,StringComparison.Ordinal)>=0)return null;
        var needed=new HashSet<int>();
        int ambiguous=0;
        foreach(Match item in Cell.Matches(body))
        {
            int x=int.Parse(item.Groups[1].Value,CultureInfo.InvariantCulture);
            int y=int.Parse(item.Groups[2].Value,CultureInfo.InvariantCulture);
            long i=(long)y*meta.WorldWidth+x;
            if(x>=meta.WorldWidth || y>=meta.WorldHeight || i>int.MaxValue){ambiguous++;continue;}
            if(!needed.Add((int)i) && tool=="map_hex")ambiguous++;
        }
        var rows=new List<MapCellReading>();
        if(needed.Count!=0){
            var cells=map.ExploredHexTiles.Where(h=>h!=null && needed.Contains(h.TileIndex)).ToLookup(h=>h.TileIndex);
            foreach(int i in needed.Order()){
                var found=cells[i].Take(2).ToArray();
                if(found is not [var h] || h.Column!=i%meta.WorldWidth || h.Row!=i/meta.WorldWidth ||
                    h.VisibilityState is not ("LiveVisible" or "Detected" or "ExploredFogged")){ambiguous++;continue;}
                string label=string.IsNullOrWhiteSpace(h.PoiName)?h.LandmarkName:h.PoiName;
                string? site=tool!="map_hex"?null:CliHost.LiveMapDatabase.IsNaturalModifier(label)?label:"";
                rows.Add(new(i,h.Column,h.Row,h.TerritoryIndex,h.VisibilityState,Name(h.TerrainType),h.Elevation,Name(h.Biome))
                    {NaturalSite=site});
            }
        }
        return new(viewer,turn,frame.Value,meta.WorldWidth,meta.WorldHeight,map.ExploredTileCount,map.VisibleTileCount,
            map.DetectedTileCount,needed.Count,ambiguous,rows.ToArray());
    }
}
