using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void RouteNoticeControls(Action<bool,string> check)
    {
        const string note="- Simultaneous turn changes\n  - Your army is ready\n- Battle alert\n\n";
        const string hidden="Route withheld outside live sight. No current step cost, position or blocker is available.";
        const string refused="No confirmable LiveVisible route for Army 20 (0,0) → (1,0) (no steps or path status were disclosed). No order sent.";
        const string stationary="Army 20 is already at (0,0). No route requested.";
        const string path="## Army 20 · (0,0) → (1,0)\r\nPlayer path status Fail. Search horizon 2 turn(s).\r\nNo complete route confirmed. No order sent.";
        const string args="{\"armyId\":\"20\",\"x\":1,\"y\":0,\"maxTurns\":2}";
        const string stamp="2025-02-06T02:05:40.1501Z";
        object Signed(string s)=>new{Chars=s.Length,Sha256=Digest(s)};
        J Message(string n,string a,string? state){
            var body=n+a;
            return JsonSerializer.SerializeToElement(new{
                ToolName="map_route",ToolCallId="lookup",ArgumentsJson=args,Succeeded=true,Turn=7,Round=4,EmpireIndex=2,
                OrderRows=0,VerifiedActions=0,ErrorCode="",PendingVerification=false,IsEndTurnGate=false,
                Delivery=new{Schema=1,InputFrame=12,ReturnedFrame=12,InputObservation=139,ReturnedObservation=139,
                    InputCapturedAtUtc=stamp,ReturnedCapturedAtUtc=stamp,BodyChars=body.Length,BodySha256=Digest(body),
                    Route=state==null?null:new{State=state,Width=2,Height=2,Turn=7,Viewer=2,Frame=12,
                        Origin=0,Destination=1,Army=20,Horizon=2,Direct=false,AStar=false,Via=(int?)null,Steps=Array.Empty<int>()},
                    RouteAlert=new{Schema=1,ToolDigest=ToolDigest("lookup","map_route",args),Leading=Signed(n),Answer=Signed(a)}}});
        }
        J Edit(J src,Action<JsonObject> change){
            var obj=JsonNode.Parse(src.GetRawText())!.AsObject();
            change(obj);
            return JsonSerializer.SerializeToElement(obj);
        }
        var valid=Message(note,refused,"NoDisclosedPath");
        string full=note+refused;
        var p=valid.At("Delivery.Route");var query=Parse(args);
        check(!PublishedPath(p,query,full) && RouteReadCore(valid,full) is {} core &&
            PublishedPath(p,query,core),"route.alert.visible-withheld");
        foreach(var (text,state) in new (string,string?)[]{(hidden,null),(stationary,null),(refused,"NoDisclosedPath"),
            (path,"Fail"),(path.Replace("Fail","Success"),"Confirmed")}){
            foreach(string current in new[]{note,"- Newly available\n\n","- 本席更新 📍\n\n"}){
                var input=Message(current,text,state);
                string body=current+text;
                check(RouteReadCore(input,body)==text,"route.alert.utf16");
                foreach(string bad in new[]{body[1..],body[..^1],body+" ",text+current,text,body.Replace("\n\n","\r\n\r\n")})
                    check(RouteReadCore(input,bad)==null,"route.alert.wire");
            }
        }
        foreach(string fake in new[]{"",note.TrimEnd(),note+"\n","- No confirmable route","- No order sent.",
                "- Player path status Fail.","- T1 (3,2)","- Steps 4","- arrival turn index 10","- ## Army 32",
                "- Search horizon 3","- Route withheld outside live sight.","- SUCCESS: done","- ERROR","- Travel time 2",
                "- [Superseded T0]","- [Rechecked. Same]","- [Panel input T4]","- "+new string('a',8190)}){
            string n=fake.StartsWith("- ",StringComparison.Ordinal) && fake!=note.TrimEnd() &&
                !fake.StartsWith(note,StringComparison.Ordinal)?fake+"\n\n":fake;
            check(RouteReadCore(Message(n,refused,"NoDisclosedPath"),n+refused)==null,"route.alert.notice-claim");
        }
        foreach(string key in new[]{"ToolCallId","ToolName","ArgumentsJson","Succeeded","Turn","Round","EmpireIndex",
                "PendingVerification","VerifiedActions","OrderRows","IsEndTurnGate"})
            check(RouteReadCore(Edit(valid,o=>o.Remove(key)),full)==null,"route.alert.tool."+key);
        foreach(string key in new[]{"BodySha256","BodyChars","InputFrame","ReturnedFrame","InputObservation","ReturnedObservation",
            "InputCapturedAtUtc","ReturnedCapturedAtUtc","Schema"})
            check(RouteReadCore(Edit(valid,o=>o["Delivery"]!.AsObject().Remove(key)),full)==null,"route.alert.scope."+key);
        foreach(string key in new[]{"Leading","Answer"}){
            foreach(string field in new[]{"Chars","Sha256"})
                check(RouteReadCore(Edit(valid,o=>o["Delivery"]!["RouteAlert"]![key]!.AsObject().Remove(field)),full)==null,
                    "route.alert.bound."+field);
        }
        foreach(string key in new[]{"OrderText","March","MovementAlert","SeaForecast","MapPage","PanelAlert","Range","ArmyPanel",
                "ClosedBattle"})
            check(RouteReadCore(Edit(valid,o=>o["Delivery"]![key]=new JsonObject()),full)==null,"route.alert.extra."+key);
        foreach(var mutation in new Action<JsonObject>[]{
            o=>o["Delivery"]!["RouteAlert"]!["ToolDigest"]=Digest("other"),
            o=>o["Delivery"]!["RouteAlert"]!["Leading"]!["Chars"]=int.MaxValue,
            o=>o["Delivery"]!["RouteAlert"]!["Answer"]!["Chars"]=-1,
            o=>o["Delivery"]!["RouteAlert"]!["Leading"]!["Sha256"]=Digest("other"),
            o=>o["Delivery"]!["RouteAlert"]!["Answer"]!["Sha256"]=Digest("other"),
            o=>o["Delivery"]!["RouteAlert"]!["Other"]=true,
            o=>o["Delivery"]!["ReturnedFrame"]=14,o=>o["Delivery"]!["ReturnedObservation"]=140,
            o=>o["Delivery"]!["RouteAlert"]=null,o=>o["Delivery"]!["Route"]!["State"]="Fail",
            o=>o["ToolCallId"]="other",o=>o["ErrorCode"]="Invalid",o=>o["OrderRows"]=1})
            check(RouteReadCore(Edit(valid,mutation),full)==null,"route.alert.mutation");
        check(RouteReadCore(Edit(valid,o=>o["Delivery"]!.AsObject().Remove("RouteAlert")),full)==full,
            "route.alert.legacy-do-not-split");
    }
}
