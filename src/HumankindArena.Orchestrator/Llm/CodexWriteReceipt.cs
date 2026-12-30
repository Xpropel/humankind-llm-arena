using System.Security.Cryptography;
using System.Text;
namespace HumankindArena.Orchestrator.Llm;

// This is a receipt for the local CLI protocol. It identifies the model selected
// by app-server. It is not a remote attestation of the backend that ran the model.
// The output limit is enforced by the game client, not a turn/start parameter.
public sealed record CodexWriteReceipt(
    int Schema,string Provider,string Model,string Effort,int ExitCode,
    bool Isolated,bool Ephemeral,bool ReadOnly,bool NoApprovalRequests,
    int ModelContextWindow,int OutputLimit,int InputTokens,int OutputTokens,int ReasoningTokens,int CachedTokens,int TotalTokens,
    string PayloadSha256,string SchemaSha256,string InputEchoSha256,string ThreadSha256,string TurnSha256,
    string CliSha256,string WritesSha256,long WrittenBytes,int WrittenLines,string AnswerSha256,string ReplySha256,
    int AgentAnswers,int UsageReports,int Reroutes,bool ThreadBound,bool TurnBound,bool Completed,bool Closed)
{
    internal static string Digest(string text)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    private static bool Hash(string text)=>text is {Length:64} && text.All(char.IsAsciiHexDigitUpper);
    public string EvidenceSha256 {get;init;}="";
    // An internal consistency digest over the recorded observations. This is
    // not a signature. Sealed-run archives provide the external inventory.
    private string Binding()=>Digest(string.Join("\n",new object[]{
        Schema,Provider,Model,Effort,ExitCode,
        Isolated,Ephemeral,ReadOnly,NoApprovalRequests,ModelContextWindow,
        OutputLimit,InputTokens,OutputTokens,ReasoningTokens,CachedTokens,
        TotalTokens,PayloadSha256,SchemaSha256,InputEchoSha256,ThreadSha256,
        TurnSha256,CliSha256,WritesSha256,WrittenBytes,WrittenLines,
        AnswerSha256,ReplySha256,AgentAnswers,UsageReports,Reroutes,
        ThreadBound,TurnBound,Completed,Closed}.Select(x=>Convert.ToString(x,System.Globalization.CultureInfo.InvariantCulture))));
    internal CodexWriteReceipt Seal()=>this with{EvidenceSha256=Binding()};
    public bool Verified=>Schema==1 && EvidenceSha256==Binding() && Provider=="codex-cli" && Model==CodexSeat.Model && Effort=="max" && ExitCode==0 &&
        Isolated && Ephemeral && ReadOnly && NoApprovalRequests && ModelContextWindow==CodexSeat.EffectiveWindow &&
        OutputLimit==CodexSeat.LocalOutputLimit && InputTokens>0 && OutputTokens>0 && OutputTokens<=OutputLimit &&
        CachedTokens>=0 && CachedTokens<=InputTokens && ReasoningTokens>=0 && ReasoningTokens<=OutputTokens &&
        (long)InputTokens+OutputTokens==TotalTokens && TotalTokens<=ModelContextWindow &&
        Hash(PayloadSha256) && InputEchoSha256==PayloadSha256 && Hash(ThreadSha256) && Hash(TurnSha256) &&
        ThreadSha256!=TurnSha256 && Hash(SchemaSha256) && Hash(CliSha256) && Hash(WritesSha256) &&
        Hash(AnswerSha256) && Hash(ReplySha256) && WrittenBytes>0 && WrittenLines==4 &&
        AgentAnswers==1 && UsageReports==1 && Reroutes==0 && ThreadBound && TurnBound && Completed && Closed;
    internal bool Matches(LlmStreamCallResult r)=>Verified && r.Succeeded && r.CodexUnclosed==null &&
        (r.CodexNotices==null || r.CodexNotices.Matches(this)) &&
        WrittenBytes>Encoding.UTF8.GetByteCount(r.RequestPayloadJson) && r.RequestedModel==Model && r.RequestId=="codex_"+TurnSha256 &&
        r.ServedModel==Model && r.ReasoningEffort==Effort && r.MaxOutputTokens==OutputLimit &&
        r.HttpStatusCode==200 && r.Attempts==1 && r.UsageReported && r.ReasoningUsageReported && r.CacheUsageReported &&
        r.PromptTokens==InputTokens && r.CompletionTokens==OutputTokens && r.CachedTokens==CachedTokens &&
        r.ReasoningTokens==ReasoningTokens && r.TotalTokens==TotalTokens && r.AgyWrite==null &&
        !string.IsNullOrWhiteSpace(r.RawResponseJson) && Digest(r.RawResponseJson)==ReplySha256 &&
        r.RequestPayloadJson.Length>0 && Digest(r.RequestPayloadJson)==PayloadSha256 &&
        CodexSeat.TryContract(r.RequestPayloadJson,out var contract) && Digest(contract!.Schema)==SchemaSha256;
}
