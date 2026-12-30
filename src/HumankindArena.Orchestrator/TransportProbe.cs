using System.Text.Json;

namespace HumankindArena.Orchestrator;

// One diagnostic dialogue without a game, a player prompt or an order handler.
// Only the transport result and timing are persisted. No match directory is created.
internal static class TransportProbe
{
    private const string Tool="confirm_connection";
    internal sealed record Report(bool Passed, bool? StreamRequested, int SseChunkCount, int HttpStatusCode,
        int Attempts,double TotalElapsedMs,bool UsageReported,int? PromptTokens,int? CompletionTokens)
    {
        public string Status=>Passed?"SmokeTestPassed":"SmokeTestFailed";
        public string Mode=>"ConnectionOnly";

        internal string Save(string root)
        {
            string folder=Path.Combine(Path.GetFullPath(root),"connection-checks");
            Directory.CreateDirectory(folder);
            string path=Path.Combine(folder,Guid.NewGuid().ToString("N")+".json");
            using var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);
            JsonSerializer.Serialize(file,this);
            return path;
        }
    }

    internal static async Task<Report> RunAsync(LlmEndpointProfile profile,OpenAiStreamingClient client,CancellationToken ct)
    {
        if (profile.MissingCredential())
            throw new InvalidOperationException("Missing provider key for the selected profile.");
        string nonce=Guid.NewGuid().ToString("N");
        var schema=new {type="function",function=new {name=Tool, description="Return the supplied connection code.",
            parameters=new {type="object",properties=new {code=new {type="string"}},required=new[]{"code"},additionalProperties=false}}};
        var call=await client.CompleteAsync(profile,[new LlmChatMessage{Role="user",
            Content=$"Call {Tool} exactly once with code {nonce}. This is a connection test."}],ct,[schema],"auto");
        var report = Verify(call,nonce);
        return profile.IsCodexCli() && MatchTelemetryRecorder.ComputeAuditWireMatches(call,profile) != true
            ? report with { Passed = false } : report;
    }

    internal static Report Verify(LlmStreamCallResult call,string nonce)
    {
        bool valid=false;
        if (call.Succeeded && call.HttpStatusCode is >=200 and <300 && call.StreamRequested==false &&
            call.SseChunkCount==0 && call.FinishReason=="tool_calls" &&
            call.ToolCalls is [{Name:Tool} only] && !string.IsNullOrWhiteSpace(only.Id) && !string.IsNullOrWhiteSpace(nonce))
        {
            try
            {
                using var doc=JsonDocument.Parse(only.ArgumentsJson);
                var root=doc.RootElement;
                valid=root.ValueKind==JsonValueKind.Object && root.EnumerateObject().Count()==1 &&
                    root.TryGetProperty("code",out var code) && code.ValueKind==JsonValueKind.String && code.GetString()==nonce;
            }
            catch (JsonException ex)
            {
                Console.Error.WriteLine($"[TransportProbe] Malformed tool arguments JSON: {ex.Message}");
            }
        }
        return new Report(valid,call.StreamRequested,call.SseChunkCount,call.HttpStatusCode,call.Attempts,
            call.TotalElapsedMs,call.UsageReported,call.HasPrompt?call.PromptTokens:null,
            call.HasCompletion?call.CompletionTokens:null);
    }
}
