using System.Text.Json;
using J=System.Text.Json.JsonElement;

namespace HumankindArena.Orchestrator.Llm;

// These are observations on one stdio exchange. A server reconnect never
// submits another turn, adds a client attempt or confers a second answer.
public sealed record CodexNoticeReceipt(int Schema,int EarlyStatus,int EarlyWarning,int RetryNotices,
    string Events,string ParentSha256,string Digest)
{
    private static string Binding(int status,int warning,int retries,string sequence,string parent)=>
        CodexWriteReceipt.Digest(FormattableString.Invariant($"codex-notices-v1\n{status}\n{warning}\n{retries}\n{sequence}\n{parent}"));
    internal static CodexNoticeReceipt? Create(string sequence,CodexWriteReceipt parent){
        if(sequence.Length==0)return null;
        int s=sequence.Count(c=>c=='S'),w=sequence.Count(c=>c=='W'),r=sequence.Length-s-w;
        return new(1,s,w,r,sequence,parent.EvidenceSha256,Binding(s,w,r,sequence,parent.EvidenceSha256));
    }
    public bool Matches(CodexWriteReceipt? parent)=>parent is {Verified:true} && Schema==1 &&
        ParentSha256==parent.EvidenceSha256 && EarlyStatus is >=0 and <=8 && EarlyWarning is >=0 and <=8 &&
        RetryNotices is >=0 and <=4 && Events is {Length:>0 and <=20} && Events.Length==EarlyStatus+EarlyWarning+RetryNotices &&
        Events.Count(c=>c=='S')==EarlyStatus && Events.Count(c=>c=='W')==EarlyWarning &&
        Events.Take(EarlyStatus+EarlyWarning).All(c=>c is 'S' or 'W') &&
        Events.Skip(EarlyStatus+EarlyWarning).All(c=>c is 'H' or 'C' or 'D' or 'O' or 'I') &&
        Digest==Binding(EarlyStatus,EarlyWarning,RetryNotices,Events,ParentSha256);
}

internal static partial class CodexSeat
{
    internal sealed partial class Exchange
    {
        string notices="";
        int preStatus,preWarning,retries;

        // An early informational notice does not establish the thread. Only
        // thread/start may do that after its identity and isolation are verified.
        void PassiveNotice(string method,J p){
            string owner=Text(p,"threadId");
            Check(state==1 && Identifier(owner) && (earlyStatusThread=="" || earlyStatusThread==owner),"CodexEarlyThreadConflict");
            if(method=="warning"){
                Check(Exact(p,"threadId","message") && Text(p,"message").Length is >=1 and <=16384 &&
                    ++preWarning<=8,"CodexEarlyWarning");
                notices+="W";
            }else{
                var status=Field(p,"status");string kind=Text(status,"type");
                Check(method=="thread/status/changed" && Exact(p,"threadId","status") &&
                    (kind is ("idle" or "notLoaded") && Exact(status,"type") ||
                    kind=="active" && Exact(status,"type","activeFlags") && Empty(status,"activeFlags")) &&
                    ++preStatus<=8,"CodexEarlyStatus");
                notices+="S";
            }
            earlyStatusThread=owner;
        }

        // Use only typed protocol data. Never parse, record or emit server messages.
        static (char Code,string Error) Category(J error){
            var info=Field(error,"codexErrorInfo");
            if(info.ValueKind==JsonValueKind.String){
                return info.GetString() switch{
                    "serverOverloaded"=>('O',"CodexServerOverloaded"),
                    "internalServerError"=>('I',"CodexInternalServerError"),
                    "rateLimitExceeded"=>('!',"CodexRateLimit"),
                    "contextWindowExceeded"=>('!',"CodexWindowExceeded"),
                    "sessionBudgetExceeded" or "usageLimitExceeded" or "apiKeySpendLimitExceeded" or "projectSpendLimitExceeded" or
                        "organizationSpendLimitExceeded" or "gatewaySpendLimitExceeded"=>('!',"CodexBudgetOrUsageLimit"),
                    "unauthorized"=>('!',"CodexUnauthorized"),
                    "modelNotFound"=>('!',"CodexModelUnavailable"),
                    "badRequest"=>('!',"CodexRequestInvalid"),
                    _=>('!',"CodexError")
                };
            }
            if(info.ValueKind!=JsonValueKind.Object || info.EnumerateObject().ToArray() is not [var x])return ('!',"CodexError");
            if(x.Name is not ("responseTooManyFailedAttempts" or "httpConnectionFailed" or
                "responseStreamConnectionFailed" or "responseStreamDisconnected"))return ('!',"CodexError");
            if(x.Value.ValueKind!=JsonValueKind.Object || x.Value.EnumerateObject().Any(p=>p.Name!="httpStatusCode"))
                return ('!',"CodexError");
            var code=Field(x.Value,"httpStatusCode");
            if(!Absent(x.Value,"httpStatusCode")){
                if(code.ValueKind!=JsonValueKind.Number || !code.TryGetInt32(out int n) || n is <100 or >599)
                    return ('!',"CodexError");
                if(x.Name!="responseTooManyFailedAttempts" && n is not (408 or 500 or 502 or 503 or 504))
                    return ('!',"CodexConnectionRejected");
            }
            if(x.Name=="responseTooManyFailedAttempts")return ('!',"CodexRetryExhausted");
            return x.Name switch{
                "httpConnectionFailed"=>('H',"CodexConnectionFailed"),
                "responseStreamConnectionFailed"=>('C',"CodexStreamConnectFailed"),
                "responseStreamDisconnected"=>('D',"CodexStreamDisconnected"),
                _=>('!',"CodexError")
            };
        }
        static bool TypedError(J error)=>
            error.ValueKind==JsonValueKind.Object && Field(error,"message").ValueKind==JsonValueKind.String &&
            Absent(error,"misalignment") &&
            error.EnumerateObject().All(f=>f.Name is "message" or "additionalDetails" or "codexErrorInfo" or "misalignment") &&
            (Absent(error,"additionalDetails") || Field(error,"additionalDetails").ValueKind==JsonValueKind.String);
        void ServerNotice(J p){
            // Only the CLI can decide to retry. Never repeat a sent input.
            var error=Field(p,"error");
            // A terminal error is only attributable after its owner, shape and
            // retry decision are bound. Never infer a cause from the message.
            Check(Exact(p,"error","threadId","turnId","willRetry") && TypedError(error) &&
                Field(p,"willRetry").ValueKind is JsonValueKind.True or JsonValueKind.False &&
                state==3 && started==1 && ThreadId==Text(p,"threadId") && turn==Text(p,"turnId"),
                "CodexUnsafeRetryNotice");
            var kind=Category(error);
            Check(kind.Code!='!' && Yes(p,"willRetry"),kind.Error);
            Check(threadEvents==1 && settings>=1 && inputs==1 && answers==0 && reports==0 && first==0 &&
                opened.Count==1 && opened.SetEquals(closed) && itemIds.Count==1 && ++retries<=4,
                "CodexUnsafeRetryNotice");
            notices+=kind.Code;
        }
    }
}
