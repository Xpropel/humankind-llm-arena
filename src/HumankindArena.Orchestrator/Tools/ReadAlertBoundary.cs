using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;

namespace HumankindArena.Orchestrator.Tools;

public sealed record ReadAlertBoundary(int Chars,string Sha256)
{
    internal static ReadAlertBoundary From(string text)=>new(text.Length,
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))));
}

public sealed partial record ToolProcessOutcome
{
    // Preserve the server-generated boundary at the only two sites that
    // prepend turn alerts. Never look for a plausible header in arbitrary output.
    [JsonIgnore] internal ReadAlertBoundary? ReadAlert {get;private init;}

    [JsonIgnore] internal ReadAlertBoundary? TurnAlert {get;private init;}

    internal ToolProcessOutcome AppendTurnAlert(string alert)
    {
        string suffix="\n"+alert;
        return this with {Feedback=Feedback+suffix,TurnAlert=ReadAlertBoundary.From(suffix.TrimEnd())};
    }

    internal ToolProcessOutcome PrependReadAlert(string alert)
    {
        string prefix=alert+"\n\n";
        return this with {Feedback=prefix+Feedback,ReadAlert=ReadAlertBoundary.From(prefix)};
    }
}
