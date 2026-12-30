using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static class CulturalWonderLookup
{
    // Only name the type for a unique ID already present in the player's
    // artificial wonder menu. Never treat an arbitrary prefix as proof.
    public static bool Listed(EmpireCompleteHumanView? v,string? name)
    {
        const string stem="Extension_ArtificialWonder_";
        if(v?.Meta is not {SandboxFrame:>=0,Turn:>0,EmpireIndex:>=0,WorldSeed:null,SeatObservationSequence:>0} m ||
            string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
            v.UnavailableSections is not {Count:0} || !ActionAvailabilityEvaluator.SupportsBridgeVersion(v,0,6,20) ||
            name is not {Length:>0 and <=140} || name.Length==stem.Length || !name.StartsWith(stem,StringComparison.Ordinal) ||
            !name.All(c=>char.IsAsciiLetterOrDigit(c) || c=='_') || v.WondersAndProjects?.ArtificialWonders is not {} rows ||
            rows.Any(w=>w==null) || rows.Where(w=>string.Equals(w.DefinitionName,name,StringComparison.OrdinalIgnoreCase))
                .Take(2).ToArray() is not [var match])return false;
        return match.DefinitionName==name;
    }
}