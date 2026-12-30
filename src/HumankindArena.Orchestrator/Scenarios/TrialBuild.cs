using System.Security.Cryptography;
using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>Versions of the loaded modules, independent of deploy paths and human-readable release labels.
/// Private provenance for the operator only. An old capture without provenance cannot be promoted to a matched trial.</summary>
internal sealed record TrialBuild(BridgeModulesDto? Game,string Contracts,string Host,string Client,string? ManualsSha256)
{
    internal static bool SameGame(BridgeModulesDto? first, BridgeModulesDto? second)
    {
        static bool Id(string? s) => Guid.TryParseExact(s,"N",out var id) && id!=Guid.Empty;
        return first!=null && second!=null && Id(first.Bridge) && Id(first.Simulation) && Id(first.Contracts) &&
            first.Bridge==second.Bridge && first.Contracts==second.Contracts && first.Simulation==second.Simulation;
    }

    internal bool Matches(TrialBuild? other) => other!=null && SameGame(Game,other.Game) &&
        Contracts==Game!.Contracts && Contracts==other.Contracts && Host==other.Host && Client==other.Client &&
        ManualsSha256 is { Length:64 } && ManualsSha256==other.ManualsSha256;

    internal static TrialBuild Require(BridgeModulesDto? game)
    {
        var actual=Current(game,new ManualRepository());
        if (!actual.Matches(actual)) throw new InvalidDataException("Missing module evidence or mismatched Contracts build.");
        return actual;
    }

    internal static TrialBuild Current(BridgeModulesDto? game,ManualRepository manuals)
    {
        string? digest=null;
        var root=manuals.ManualsDir;
        if(Directory.Exists(root))
        {
            var chapters=Directory.EnumerateFiles(root,"*.md").OrderBy(Path.GetFileName,StringComparer.Ordinal)
                .Select(f=>new{Name=Path.GetFileName(f),Hash=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f)))}).ToArray();
            if(chapters.Length>0)digest=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(chapters)));
        }
        static string Id(Type type)=>type.Assembly.ManifestModule.ModuleVersionId.ToString("N");
        return new(game,Id(typeof(GameOverviewDto)),Id(typeof(ArenaMatchRunner)),Id(typeof(ManualRepository)),digest);
    }
}
