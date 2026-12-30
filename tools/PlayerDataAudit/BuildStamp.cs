using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using Mono.Cecil;

internal sealed record BuildStamp(string Bridge,string Contracts,string Simulation,string Host,string Client,string ManualsSha256)
{
    private static string Id(string path)
    {
        using var module=ModuleDefinition.ReadModule(path);
        return module.Mvid.ToString("N");
    }

    internal static BuildStamp Current(string root,string host,string bridge)
    {
        string path=Assembly.GetExecutingAssembly().GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(a=>a.Key=="SimulationAssembly").Value!;
        var manuals=Directory.EnumerateFiles(Path.Combine(root,"manuals"),"*.md")
            .OrderBy(Path.GetFileName,StringComparer.Ordinal)
            .Select(f=>new{Name=Path.GetFileName(f),Hash=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f)))}).ToArray();
        if (manuals.Length==0)throw new InvalidDataException("No current manuals.");
        return new(Id(Path.Combine(bridge,"HumankindLLMBridge.dll")),Id(Path.Combine(host,"HumankindArena.Contracts.dll")),
            Id(path),Id(Path.Combine(host,"HumankindArena.Orchestrator.dll")),Id(Path.Combine(host,"HumankindArena.CliHost.dll")),
            Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(manuals))));
    }

    internal static BuildStamp? Read(JsonElement row)
    {
        string Field(JsonElement value,string key) => value.ValueKind==JsonValueKind.Object &&
            value.TryGetProperty(key,out var found) && found.ValueKind==JsonValueKind.String ? found.GetString()! : "";
        if (!row.TryGetProperty("Modules",out var modules))return null;
        string bridge=Field(modules,"Bridge"), contracts=Field(modules,"Contracts"), simulation=Field(modules,"Simulation");
        if (new[]{bridge,contracts,simulation}.Any(id=>!Guid.TryParseExact(id,"N",out var guid) || guid==Guid.Empty))return null;
        if (!row.TryGetProperty("Build",out var build))return new(bridge,contracts,simulation,"","","");
        if (!build.TryGetProperty("Game",out var game) || Field(game,"Bridge")!=bridge ||
            Field(game,"Simulation")!=simulation || Field(game,"Contracts")!=contracts || Field(build,"Contracts")!=contracts)
            throw new InvalidDataException("Inconsistent observation group module identifiers.");
        return new(bridge,contracts,simulation,Field(build,"Host"),Field(build,"Client"),Field(build,"ManualsSha256"));
    }
}
