using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void CheckRetries(Action<bool,string> verify)
    {
        // Negative controls operate on synthetic provider traces.
        var profile=JsonSerializer.SerializeToElement(new{RequestTimeoutSeconds=60,MaxRetries=3});
        var clean=new {
            TransportTraceVersion=1,Attempts=3,TotalElapsedMs=70100,PriorHttpStatuses=new[]{504},PriorConnectionFailures=new{},
            PriorRetries=new[]{
                new{Attempt=1,Reason="TimeoutBeforeHeaders",HttpStatus=0,AttemptMs=60000,PlannedDelayMs=2000,UpstreamUsageUnknown=true},
                new{Attempt=2,Reason="HttpStatus",HttpStatus=504,AttemptMs=100,PlannedDelayMs=5000,UpstreamUsageUnknown=true}
            }
        };
        void Expect(bool pass,string label,Action<JsonNode> change){
            var node=JsonSerializer.SerializeToNode(clean)!;change(node);
            verify(RetriesMatch(JsonSerializer.SerializeToElement(node),profile)==pass,"24.attempt."+label);
        }
        static JsonNode One(JsonNode j)=>j["PriorRetries"]![0]!;
        static JsonNode Two(JsonNode j)=>j["PriorRetries"]![1]!;
        Expect(true,"two-prior",x=>{});
        Expect(true,"legacy-504",x=>{x.AsObject().Remove("TransportTraceVersion");Two(x)["UpstreamUsageUnknown"]=false;});
        Expect(true,"dns",x=>{
            One(x)["Reason"]="PreConnect";One(x)["UpstreamUsageUnknown"]=false;
            x["PriorConnectionFailures"]!["1"]="NameResolutionError";});
        Expect(true,"reset",x=>{One(x)["Reason"]="ResetAfterSend";x["PriorConnectionFailures"]!["1"]="PostSendTransportReset";});
        Expect(true,"throttle",x=>{Two(x)["UpstreamUsageUnknown"]=false;Two(x)["HttpStatus"]=429;x["PriorHttpStatuses"]![0]=429;});
        Expect(true,"fallback",x=>{Two(x)["UpstreamUsageUnknown"]=false;Two(x)["Reason"]="ParallelParameterRejected";
            Two(x)["HttpStatus"]=422;Two(x)["PlannedDelayMs"]=0;x["PriorHttpStatuses"]![0]=422;});
        Expect(false,"missing",x=>x.AsObject().Remove("PriorRetries"));
        Expect(false,"index",x=>Two(x)["Attempt"]=1);
        Expect(false,"timeout",x=>One(x)["AttemptMs"]=10);
        Expect(false,"elapsed",x=>x["TotalElapsedMs"]=66000);
        Expect(false,"count",x=>x["Attempts"]=2);
        Expect(false,"extra-link",x=>x["PriorConnectionFailures"]!["3"]="ConnectionRefused");
        Expect(false,"masked-reset",x=>x["PriorConnectionFailures"]!["1"]="PostSendTransportReset");
        Expect(false,"missing-link",x=>One(x)["Reason"]="ResetAfterSend");
        Expect(false,"code",x=>x["PriorHttpStatuses"]![0]=502);
        Expect(false,"status",x=>x["PriorHttpStatuses"]=new JsonArray());
        Expect(false,"uncertain",x=>Two(x)["UpstreamUsageUnknown"]=false);
        Expect(false,"unknown-version",x=>x["TransportTraceVersion"]=8);
        Expect(false,"early-delay",x=>Two(x)["PlannedDelayMs"]=49);
        Expect(false,"very-long-delay",x=>Two(x)["PlannedDelayMs"]=60100);
        Expect(false,"successful-cooldown",x=>x["RetryNotBeforeUtc"]="future");
        Expect(false,"successful-pause",x=>x["FinalTransportStage"]="RequestTimeout");
        Expect(false,"authentication",x=>{x["PriorHttpStatuses"]![0]=401;Two(x)["HttpStatus"]=401;});
        Expect(false,"delay-string",x=>One(x)["PlannedDelayMs"]="2000");
    }
}
