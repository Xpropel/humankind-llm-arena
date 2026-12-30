using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static class ExploredWonderName
{
    private const string Prefix="NaturalWonder_";
    private static bool Identifier(string? name)=>name is {Length:>14 and <=128} &&
        name.StartsWith(Prefix,StringComparison.Ordinal) && name.All(c=>char.IsAsciiLetterOrDigit(c) || c=='_');

    // Only the label or short ID of a unique already-explored wonder is an alias.
    // Do not query the global database or reveal where an unseen wonder exists.
    public static string Resolve(EmpireCompleteHumanView? view,string input)
    {
        if(string.IsNullOrWhiteSpace(input) || input.Length>128 || input.Any(char.IsControl) ||
            input.StartsWith(Prefix,StringComparison.OrdinalIgnoreCase) ||
            view?.Meta is not {} m || m.EmpireIndex<0 || m.Turn<=0 || m.SandboxFrame<0 ||
            string.IsNullOrWhiteSpace(m.LoadId) || string.IsNullOrWhiteSpace(m.GameId) ||
            m.WorldWidth<=0 || m.WorldHeight<=0 || view.UnavailableSections is not {Count:0} ||
            view.Map is not {HexTilesIncluded:true,ExploredHexTiles:not null} map ||
            map.ExploredTileCount!=map.ExploredHexTiles.Count)return input;
        var keys=new HashSet<int>();
        var names=new HashSet<string>(StringComparer.Ordinal);
        foreach(var tile in map.ExploredHexTiles){
            if(tile==null || tile.Column<0 || tile.Row<0 || tile.Column>=m.WorldWidth || tile.Row>=m.WorldHeight ||
                (long)tile.Row*m.WorldWidth+tile.Column!=tile.TileIndex || !keys.Add(tile.TileIndex) ||
                tile.VisibilityState is not ("LiveVisible" or "Detected" or "ExploredFogged"))return input;
            if(Identifier(tile.NaturalWonderName))names.Add(tile.NaturalWonderName);
        }
        string? found=null;
        foreach(string name in names){
            if(!input.Equals(name[Prefix.Length..],StringComparison.OrdinalIgnoreCase) &&
                !input.Equals(OfficialEnglishLocalization.ResolveOfficialTitle(name),StringComparison.OrdinalIgnoreCase))continue;
            if(found!=null)return input;
            found=name;
        }
        return found??input;
    }

    internal static string Label(string? name)
    {
        if(!Identifier(name))return OfficialEnglishLocalization.FormatDefinitionLabel(null,name);
        var title=OfficialEnglishLocalization.ResolveOfficialTitle(name);
        return !string.IsNullOrWhiteSpace(title) && !string.Equals(name,title,StringComparison.Ordinal)?
            $"{title} (`{name}`)":$"`{name}`";
    }
}