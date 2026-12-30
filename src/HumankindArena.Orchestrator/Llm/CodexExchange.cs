using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static HumankindArena.Orchestrator.Llm.CodexWriteReceipt;

namespace HumankindArena.Orchestrator.Llm;

// Operator-only diagnostics after a bound terminal event. Counts are not a write
// receipt, token usage, a response, or permission to retry. No item text or identifiers.
[System.Text.Json.Serialization.JsonUnmappedMemberHandling(System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow)]
public sealed record CodexUnclosedCounts(
    [property:System.Text.Json.Serialization.JsonRequired] int Schema,
    [property:System.Text.Json.Serialization.JsonRequired] int InputsClosed,
    [property:System.Text.Json.Serialization.JsonRequired] int ReasoningOpened,
    [property:System.Text.Json.Serialization.JsonRequired] int ReasoningClosed,
    [property:System.Text.Json.Serialization.JsonRequired] int AnswersOpened,
    [property:System.Text.Json.Serialization.JsonRequired] int AnswersClosed,
    [property:System.Text.Json.Serialization.JsonRequired] int UsageEvents)
{
    internal bool MatchesFailure(LlmCallAuditRecord r) =>
        Schema==1 && InputsClosed==1 && ReasoningClosed>=0 && ReasoningOpened>=ReasoningClosed &&
        AnswersClosed is 0 or 1 && AnswersOpened>=AnswersClosed && UsageEvents>=0 && UsageEvents<=AnswersClosed &&
        (ReasoningOpened>ReasoningClosed || AnswersOpened>AnswersClosed) &&
        9L+ReasoningOpened+ReasoningClosed+AnswersOpened+AnswersClosed+UsageEvents<=262144 &&
        r is {Succeeded:false,ParseSucceeded:false,Attempts:1,TransportTraceVersion:1,HttpStatusCode:0,
            FinalTransportStage:"CodexUnclosedItem",ErrorMessage:"CodexUnclosedItem",
            StreamRequested:false,WireMatches:false,RequestedModel:CodexSeat.Model,ReasoningEffort:"max",
            MaxOutputTokens:CodexSeat.LocalOutputLimit,ServedModel:"",RequestId:"",FinishReason:"",
            PriorRetries:{Count:0},PriorHttpStatuses:{Length:0},PriorConnectionFailures:{Count:0},RetryNotBeforeUtc:null,
            PromptTokens:null,CompletionTokens:null,ReasoningTokens:null,CachedTokens:null,TotalTokens:null,
            UsageReported:false,PromptUsageReported:false,CompletionUsageReported:false,
            ReasoningUsageReported:false,CacheUsageReported:false,ProviderUsage:null,
            CommandCount:0,ResponseChars:0,ReasoningChars:0,SseChunkCount:0,ReturnedToolDigests:{Length:0},
            ConsultedTopics:{Count:0},CodexWrite:null,CodexNotices:null,AgyWrite:null,TtftMs:null,OutputCapExceeded:null} &&
        double.IsFinite(r.TotalElapsedMs) && r.TotalElapsedMs>=0;
}

internal static partial class CodexSeat
{
    // Accept a single, ephemeral thread with one user item and one final
    // structured answer. No server request or secondary execution is allowed.
    internal sealed partial class Exchange(string source,Contract contract,string? expectedFolder=null)
    {
        string earlyStatusThread="";
        internal string ThreadId {get;private set;}="";
        string announcedTurn="",turn="",served="",effort="",noticeThread="",echo="",answer="",answerId="",seatFolder=expectedFolder??"";
        readonly HashSet<string> itemIds=new(StringComparer.Ordinal);
        int state,answers,reports,settings,windows,started,finished,inputs,threadEvents;
        double first;
        Counts? usage;
        readonly HashSet<string> opened=new(StringComparer.Ordinal),closed=new(StringComparer.Ordinal);
        static bool Identifier(string s)=>s.Length is >=1 and <=128 && s.All(c=>char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
        static bool NoItems(J j,string key)=>Absent(j,key) || Empty(j,key);
        bool OwnFolder(J value){
            string folder=Text(value,"cwd");
            if(!Path.IsPathFullyQualified(folder))return false;
            if(seatFolder.Length==0)seatFolder=folder;
            return string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)),
                Path.TrimEndingDirectorySeparator(Path.GetFullPath(seatFolder)),OperatingSystem.IsWindows()?StringComparison.OrdinalIgnoreCase:StringComparison.Ordinal);
        }
        static bool ReadOnly(J policy)=>Text(policy,"type")=="readOnly" && Field(policy,"networkAccess").ValueKind==JsonValueKind.False;
        static bool SameRoot(J t)=>Text(t,"rootTurnId")==Text(t,"id") && Absent(t,"parentTurnId") && Absent(t,"error");
        bool UserEcho(J item){
            var c=Field(item,"content");
            return c.ValueKind==JsonValueKind.Array && c.GetArrayLength()==1 && Text(c[0],"type")=="text" &&
                Text(c[0],"text")==source && NoItems(c[0],"text_elements") && NoItems(c[0],"textElements");
        }
        static bool AnswerShape(J item)=>Text(item,"phase")=="final_answer" && NoItems(item,"questions") && Absent(item,"memoryCitation");
        void IsolatedThread(J thread){
            Check(Yes(thread,"ephemeral") && Text(thread,"model")==Model && Text(thread,"modelProvider")=="openai" &&
                Text(thread,"reasoningEffort")=="max" && NoItems(thread,"environments") &&
                OwnFolder(thread) && Absent(thread,"path") && Absent(thread,"attachedToThreadId") &&
                NoItems(thread,"turns") && Absent(thread,"parentThreadId") && Absent(thread,"forkedFromId"),"CodexThread");
        }

        // Extensions may echo the event's owner and status, never override
        // the canonical thread, turn, root, parent or terminal failure.
        static bool ConsistentTerminal(J p,J t){
            string[] reserved={"threadId","turnId","rootTurnId","parentTurnId","status","error"};
            bool Canonical(J obj)=>obj.ValueKind==JsonValueKind.Object && obj.EnumerateObject().All(f=>
                !reserved.Contains(f.Name,StringComparer.OrdinalIgnoreCase) || reserved.Contains(f.Name,StringComparer.Ordinal));
            static bool Agrees(J obj,string name,string expected)=>Absent(obj,name) ||
                Field(obj,name).ValueKind==JsonValueKind.String && Text(obj,name)==expected;
            return Canonical(p) && Canonical(t) && Absent(p,"error") && Absent(p,"parentTurnId") &&
                Agrees(p,"rootTurnId",Text(t,"id")) && Agrees(p,"status",Text(t,"status")) &&
                Agrees(t,"threadId",Text(p,"threadId")) && Agrees(t,"turnId",Text(t,"id"));
        }

        // A terminal notification can carry a typed error without an earlier
        // error event. Never emit the server text, infer usage, or replay a turn.
        void CheckTerminal(J p,J t)
        {
            Check(state==3 && ++finished==1 && started==1 && Text(p,"threadId")==ThreadId &&
                Text(t,"id")==turn && turn.Length>0 && turn==announcedTurn &&
                Text(t,"rootTurnId")==turn && Absent(t,"parentTurnId") && ConsistentTerminal(p,t),"CodexIncompleteTurn");
            var status=Text(t,"status");
            var error=Field(t,"error");
            if(status=="interrupted")throw new Rejected("CodexTurnInterrupted");
            if(status=="failed"){
                if(!TypedError(error))throw new Rejected("CodexTurnFailed");
                var choice=Category(error);
                throw new Rejected(choice.Error=="CodexError"?"CodexTurnFailed":choice.Error);
            }
            Check(status=="completed" && Absent(t,"error"),"CodexIncompleteTurn");
            Check(threadEvents==1 && settings>0 && inputs==1,"CodexIncompleteInput");
            if(!opened.SetEquals(closed)){
                static int CountItems(HashSet<string> set,string prefix)=>
                    set.Count(key=>key.StartsWith(prefix,StringComparison.Ordinal));
                throw new Rejected("CodexUnclosedItem"){
                    Unclosed=new(1,inputs,CountItems(opened,"reasoning/"),CountItems(closed,"reasoning/"),
                        CountItems(opened,"agentMessage/"),answers,reports)};
            }
            Check(answers==1,"CodexMissingAnswer");
            Check(reports==1,"CodexMissingUsage");
        }

        bool ended;
        internal bool Receive(string line,double ms)
        {
            Check(!ended,"CodexExchangeClosed");
            ended=true;
            bool result=ReceiveOne(line,ms);
            ended=false;
            return result;
        }
        bool ReceiveOne(string line,double ms)
        {
            Check(line.Length>0 && line.Length<=33554432,"CodexFrameSize");
            using var d=JsonDocument.Parse(line);
            var j=d.RootElement;
            Check(j.ValueKind==JsonValueKind.Object && NoDuplicates(j) && Absent(j,"error"),"CodexRpc");
            if(!Absent(j,"id")){
                int id=Count(j,"id");J r=Field(j,"result");
                Check(Absent(j,"method") && r.ValueKind==JsonValueKind.Object && id==state+1 && id is >=1 and <=3,"CodexSequence");
                if(id==1){
                    Check(!string.IsNullOrWhiteSpace(Text(r,"userAgent")),"CodexInitialization");
                }else if(id==2){
                    J th=Field(r,"thread");IsolatedThread(th);
                    Check(earlyStatusThread=="" || earlyStatusThread==Text(th,"id"),"CodexWrongSeat");
                    ThreadId=Text(th,"id");served=Text(r,"model");effort=Text(r,"reasoningEffort");
                    Check(Identifier(ThreadId) && (noticeThread.Length==0 || noticeThread==ThreadId) &&
                        served==Model && Text(r,"modelProvider")=="openai" && effort=="max" &&
                        Text(r,"approvalPolicy")=="never" && ReadOnly(Field(r,"sandbox")) && OwnFolder(r) &&
                        Yes(r,"isolatedDynamicTools") && NoItems(r,"instructionSources"),"CodexIsolation");
                }else{
                    var t=Field(r,"turn");turn=Text(t,"id");
                    Check(Identifier(turn) && turn!=ThreadId && Text(t,"status")=="inProgress" && SameRoot(t) && Empty(t,"items"),"CodexTurnStart");
                    Check(announcedTurn.Length==0 || announcedTurn==turn,"CodexStartSequence");
                }
                state=id;return true;
            }
            var p=Field(j,"params");string method=Text(j,"method");
            if(state<2 && (method=="thread/status/changed" || method=="warning" && !Absent(p,"threadId"))){
                PassiveNotice(method,p);
                return false;
            }
            if(!Absent(p,"threadId"))Check(ThreadId!="" && ThreadId==Text(p,"threadId"),"CodexWrongSeat");
            if(!Absent(p,"turnId"))Check(turn!="" && turn==Text(p,"turnId"),"CodexWrongTurn");
            switch(method){
                case "configWarning": case "warning": case "remoteControl/status/changed":
                case "account/updated": case "account/rateLimits/updated": case "thread/status/changed":
                case "turn/moderationMetadata":break;
                case "item/reasoning/summaryTextDelta":case "item/reasoning/summaryPartAdded":
                case "item/reasoning/textDelta":{
                    string id="reasoning/"+Text(p,"itemId");
                    Check(state==3 && started==1 && inputs==1 && answers==0 && Text(p,"threadId")==ThreadId &&
                        Text(p,"turnId")==turn && opened.Contains(id) && !closed.Contains(id),"CodexReasoningScope");
                    break;
                }
                case "thread/started":{
                    var th=Field(p,"thread");IsolatedThread(th);
                    noticeThread=Text(th,"id");
                    Check(state==2 && ++threadEvents==1 && Identifier(noticeThread) && (ThreadId.Length==0 || ThreadId==noticeThread),"CodexThreadStarted");
                    break;
                }
                case "thread/settings/updated":{
                    var s=Field(p,"threadSettings");
                    Check(state>=2 && state<4 && inputs==0 && threadEvents==1 && ThreadId==Text(p,"threadId") &&
                        Text(s,"model")==Model && Text(s,"modelProvider")=="openai" && Text(s,"effort")=="max" &&
                        Text(s,"approvalPolicy")=="never" && ReadOnly(Field(s,"sandboxPolicy")) && OwnFolder(s) &&
                        NoItems(s,"environments"),"CodexSettings");
                    settings++;break;
                }
                case "turn/started":
                    Check(state is 2 or 3 && ++started==1,"CodexStartCount");
                    announcedTurn=Text(Field(p,"turn"),"id");
                    Check(Identifier(announcedTurn) && (turn.Length==0 || announcedTurn==turn),"CodexStartIdentifier");
                    Check(Text(p,"threadId")==ThreadId,"CodexStartOwner");
                    Check(Text(Field(p,"turn"),"status")=="inProgress" && SameRoot(Field(p,"turn")) &&
                        Empty(Field(p,"turn"),"items"),"CodexStartStatus");
                    break;
                case "item/started":case "item/completed":{
                    var item=Field(p,"item");string kind=Text(item,"type"),key=Text(item,"id");
                    Check(state==3 && started==1 && Text(p,"threadId")==ThreadId && Text(p,"turnId")==turn &&
                        Identifier(key) && kind is "userMessage" or "agentMessage" or "reasoning","CodexExternalStep");
                    key=kind+"/"+key;
                    if(method=="item/started"){
                        Check(settings>0 && itemIds.Add(Text(item,"id")) && opened.Add(key),"CodexRepeatedItem");
                        if(kind=="userMessage")Check(inputs==0 && itemIds.Count==1 && UserEcho(item),"CodexStartEcho");
                        else Check(inputs==1 && answers==0,"CodexItemOrder");
                        if(kind=="agentMessage")Check(AnswerShape(item) && Field(item,"text").ValueKind==JsonValueKind.String && Text(item,"text")=="","CodexInitialAnswer");
                        break;
                    }
                    Check(opened.Contains(key) && closed.Add(key),"CodexUnboundItem");
                    if(kind=="userMessage"){
                        Check(++inputs==1 && UserEcho(item),"CodexInputEcho");
                        echo=Digest(Text(Field(item,"content")[0],"text"));
                    }
                    if(kind=="agentMessage"){
                        Check(inputs==1 && ++answers==1 && AnswerShape(item),"CodexFinalMessage");
                        answerId=Text(item,"id");
                        answer=Text(item,"text");Check(answer.Length>0,"CodexEmpty");
                        if(first==0)first=ms;
                    }
                    break;
                }
                case "item/agentMessage/delta":
                    Check(state==3 && inputs==1 && answers==0 && Text(p,"threadId")==ThreadId &&
                        Text(p,"turnId")==turn && opened.Contains("agentMessage/"+Text(p,"itemId")) &&
                        Text(p,"delta").Length>0,"CodexDelta");
                    if(first==0)first=ms;break;
                case "thread/tokenUsage/updated":{
                    Check(state==3 && started==1 && Text(p,"threadId")==ThreadId && Text(p,"turnId")==turn && inputs==1 && answers==1 && ++reports==1,"CodexUsageEvents");
                    var u=Field(p,"tokenUsage");windows=Count(u,"modelContextWindow");
                    Counts Read(J value)=>new(Count(value,"inputTokens"),Count(value,"outputTokens"),Count(value,"reasoningOutputTokens"),
                        Count(value,"cachedInputTokens"),Count(value,"totalTokens"));
                    usage=Read(Field(u,"total"));
                    Check(windows==EffectiveWindow && usage==Read(Field(u,"last")),"CodexUsageSource");
                    break;
                }
                case "turn/completed":{
                    var t=Field(p,"turn");
                    CheckTerminal(p,t);
                    var final=Field(t,"items");
                    Check(SameRoot(t) && final.ValueKind==JsonValueKind.Array && final.GetArrayLength()==1 &&
                        Text(final[0],"type")=="agentMessage" && Text(final[0],"id")==answerId &&
                        AnswerShape(final[0]) && Text(final[0],"text")==answer,"CodexFinalEcho");
                    state=4;return true;
                }
                case "model/rerouted":throw new Rejected("CodexRerouted");
                case "error": ServerNotice(p);break;
                default:throw new Rejected("CodexUnexpectedEvent");
            }
            return false;
        }

        internal Reply Finish(int exitCode,string binaryHash,string writeHash,long sent,int lines)
        {
            Check(!ended,"CodexExchangeClosed");
            ended=true;
            Check(state==4 && finished==1 && exitCode==0 && usage!=null && echo==Digest(source),"CodexExit");
            string turnDigest=Digest(turn),response=Normalize(answer,contract,turnDigest,served,usage!);
            var receipt=new CodexWriteReceipt(1,"codex-cli",served,effort,exitCode,true,true,true,true,windows,
                LocalOutputLimit,usage!.Input,usage.Output,usage.Reasoning,usage.Cache,usage.Total,
                Digest(source),Digest(contract.Schema),echo,Digest(ThreadId),turnDigest,binaryHash,writeHash,sent,lines,
                Digest(answer),Digest(response),answers,reports,0,noticeThread==ThreadId,started==1 && turn==announcedTurn,true,true).Seal();
            Check(receipt.Verified,"CodexReceipt");
            var diagnostic=CodexNoticeReceipt.Create(notices,receipt);
            Check(diagnostic==null || diagnostic.Matches(receipt),"CodexNotices");
            return new(response,receipt,first){Notices=diagnostic};
        }
    }
}
