using System.Security.Cryptography;
using System.Text;

namespace HumankindArena.Orchestrator.Llm;

// Evidence of a completed local write. This cannot establish what a remote model understood.
// Keep the schema and stdin digests separate from the OpenAI-compatible envelope.
public sealed record AgyWriteReceipt(int Schema,string SourceSha256,string RenderedSha256,
    string InputLineSha256,int InputBytes,string ToolSchemaSha256)
{
    internal static readonly HttpRequestOptionsKey<AgyWriteReceipt> Option=new("HumankindArena.LocalWrite");
    private static string Hash(string text)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    internal static AgyWriteReceipt Capture(string source,string prompt,string line,string schema)=>
        new(1,Hash(source),Hash(prompt),Hash(line),Encoding.UTF8.GetByteCount(line),Hash(schema));

    public bool Matches(string source)
    {
        if(!AgyCliProtocol.TryParseOpenAiRequest(source,out var parsed,out _))return false;
        var prompt=AgyCliProtocol.RenderPrompt(parsed);
        var schema=AgyCliProtocol.BuildJsonSchemaJson(parsed.ActiveToolNames,parsed.ParallelToolCalls);
        return this==Capture(source,prompt,AgyCliProtocol.BuildStdinNdjsonLine(prompt),schema);
    }
}
