using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    static void RunRouteAlertTests(Action<string,Action> run)
    {
        const string notice="- Simultaneous turn changes\n  - Your army has a new alert\n- Battle round started";
        const string answer="Route withheld outside live sight. No current step cost, position or blocker is available.";
        run("SR37 route alerts bind the exact notice and no-details reply without moving an army",()=>{
            var input=FieldView(1);
            var m=input.Meta;
            m.GameId="route";m.LoadId="load";m.IsAlive=true;m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddDays(9);
            m.SeatObservationSequence=84;m.EmpireIndex=1;m.SandboxFrame=22;m.Turn=4;m.WorldSeed=null;
            const string args="{\"armyId\":\"33\",\"x\":1,\"y\":0,\"maxTurns\":2}";
            var call=new LlmToolCall{Id="lookup",Name="map_route",ArgumentsJson=args};
            var raw=new ToolProcessOutcome(true,answer,new(),input);
            var result=raw.PrependReadAlert(notice);
            string body=result.Feedback;
            ToolDeliveryProof Record(ToolProcessOutcome r,string s)=>ToolDeliveryProof
                .Capture(s,1,4,input,input,call.Name,args,r.Route)!
                .WithRouteAlert(call,r,input,1,4,s);
            var receipt=Record(result,body);
            Assert(receipt.RouteAlert is {Schema:1} a && a.Answer==ReadAlertBoundary.From(answer) &&
                a.Leading==ReadAlertBoundary.From(notice+"\n\n") && receipt.BodyChars==body.Length &&
                receipt.BodySha256==ReadAlertBoundary.From(body).Sha256 && receipt.Route==null &&
                result.Feedback==body && result.AuditedActions.Count==0,"Lost or changed bound route answer.");
            Assert(Record(result,body+"\r\n").RouteAlert==receipt.RouteAlert,"Line end normalized in the wrong segment.");
            Assert(Record(raw,answer).RouteAlert==null &&
                receipt.WithRouteAlert(call,raw,input,1,4,body).RouteAlert==null,"Stale alert reused.");
            foreach(string altered in new[]{body[1..],body+" extra",body.Replace("current","other"),
                body.Replace("\n\n","\n"),body.Replace("Simultaneous","Prior"),answer+"\n\n"+notice})
                Assert(Record(result,altered).RouteAlert==null,"Mismatched route receipt accepted.");
            foreach(string fake in new[]{"- Player path status Fail.",notice+"\n- Steps 2",
                "- T2 (1,0) · cost unknown","- No confirmable LiveVisible route for Army 1",
                "- SUCCESS: Done","- Route withheld outside live sight.","- ## Army 30",
                "- Note\n\n- Another","- [Superseded T2 E1]","- arrival turn index 1."}){
                var altered=raw.PrependReadAlert(fake);
                Assert(Record(altered,altered.Feedback).RouteAlert==null,"Notice supplied a route fact.");
            }
            Assert(Record(result with{Succeeded=false},body).RouteAlert==null &&
                Record(result with{UpdatedView=FieldView(1)},body).RouteAlert==null &&
                Record(result with{ErrorCode="Invalid"},body).RouteAlert==null,"Failed or cross-scope route retained.");
            Assert(receipt.WithRouteAlert(call,result,input,2,4,body).RouteAlert==null &&
                receipt.WithRouteAlert(call,result,input,1,5,body).RouteAlert==null,"Wrong seat or turn.");
            m.SeatObservationSequence++;
            Assert(receipt.WithRouteAlert(call,result,input,1,4,body).RouteAlert==null,"Observation shift ignored.");
        });
    }
}
