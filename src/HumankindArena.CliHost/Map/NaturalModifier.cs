namespace HumankindArena.CliHost;

public static partial class LiveMapDatabase
{
    // A site points to a tile, never a resource deposit or a wonder card.
    // Match the full engine identifier and no user-provided suffixes.
    public static bool IsNaturalModifier(string? label)
    {
        const string prefix="POI_NaturalModifier";
        return label!=null && label.Length>prefix.Length && label.Length<=64 &&
            label.StartsWith(prefix,StringComparison.Ordinal) && label.Skip(prefix.Length).All(char.IsAsciiDigit);
    }
}
