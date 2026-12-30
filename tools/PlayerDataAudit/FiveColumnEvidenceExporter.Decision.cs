using System.Text.Json;
using System.Security.Cryptography;
using System.Text;

public static partial class FiveColumnEvidenceExporter
{
    private static string DecisionStamp(JsonElement manifest)
    {
        static bool Mvid(string s)=>Guid.TryParseExact(s,"N",out var guid) && guid!=Guid.Empty;
        if (!OneKeyEach(manifest) || !manifest.TryGetProperty("Build",out var b) || b.ValueKind!=JsonValueKind.Object ||
            !b.TryGetProperty("Game",out var game) || game.ValueKind!=JsonValueKind.Object ||
            !manifest.TryGetProperty("RedactedConfig",out var config) || config.ValueKind!=JsonValueKind.Object ||
            !config.EnumerateObject().Any() || !Mvid(ReadOptString(game,"Bridge")) ||
            !Mvid(ReadOptString(game,"Contracts")) ||
            !string.Equals(ReadOptString(b,"Contracts"),ReadOptString(game,"Contracts"),StringComparison.OrdinalIgnoreCase) || !Mvid(ReadOptString(game,"Simulation"))) return "";
        string host=ReadOptString(b,"Host"), client=ReadOptString(b,"Client");
        string manuals=ReadOptString(b,"ManualsSha256"), prompt=ReadOptString(manifest,"SystemPromptSha256"),
            catalog=ReadOptString(manifest,"ToolCatalogSha256");
        if (!Mvid(host) || !Mvid(client) || !IsHex64(manuals) || !IsHex64(prompt) || !IsHex64(catalog))return "";
        // Names and output folders vary even on a repeat. Hash the remaining redacted config
        // canonically. Never include its raw settings in the exported evidence.
        var options=config.EnumerateObject().Where(p=>p.Name is not ("RunName" or "RunsOutputDirectory"))
            .ToDictionary(p=>p.Name,p=>p.Value,StringComparer.Ordinal);
        if(options.Count==0)return "";
        string settings=ComputeCanonicalHashExcluding(JsonSerializer.SerializeToElement(options),"");
        string full=string.Join("|",host,client,manuals,prompt,catalog,settings).ToLowerInvariant();
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(full)));
    }

    private static string ResolveDecisionKey(IEnumerable<RunParsedState> source,List<string> warnings)
    {
        var keys=source.Select(r=>r.DecisionVersionKey).Distinct(StringComparer.Ordinal).ToList();
        if (keys.Count==1 && keys[0].Length>0) return keys[0];
        if(keys.Count>0) warnings.Add("Incomplete or mixed model builds. View coverage retained. Export each complete decision cohort separately for model fields, tools and receipts.");
        return "";
    }

    private static void CheckDecisionKeys()
    {
        string Stamp(int variant)=>DecisionStamp(JsonSerializer.SerializeToElement(new {
            Build=new { Game=new {Bridge=new string('1',32),Contracts=new string('2',32),Simulation=new string('3',32)},
                Contracts=variant==10?"":new string(variant==9?'8':'2',32),
                Host=new string(variant==1?'7':'4',32), Client=new string(variant==2?'7':'5',32),
                ManualsSha256=new string(variant==3?'7':'6',64)},
            SystemPromptSha256=variant==7?"":new string(variant==4?'7':'8',64),
            ToolCatalogSha256=new string(variant==5?'7':'9',64),
            RedactedConfig=new { RunName=variant.ToString(), MaxTurns=variant==6?9:8 }
        }));
        if(Enumerable.Range(0,7).Select(Stamp).Distinct().Count()!=7 || Stamp(7)!="" || Stamp(8)!=Stamp(0) ||
            Stamp(9)!="" || Stamp(10)!="" || Stamp(0)=="")
            throw new InvalidDataException("Decision configuration identity test failed.");
    }
}
