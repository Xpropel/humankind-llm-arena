using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Synthetic data only. All three witnesses are in the same batch. Mutate
    // just one while leaving two valid peers, to catch silent partial fallback.
    static void RunPeerControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        int number=0;
        void Test(string name,bool pass)=>check(pass,"163."+name);
        J Data(object value)=>JsonSerializer.SerializeToElement(value);
        const string notice="- **Updated this turn** Fame=2150";
        const string livePrefix="- **[LIVE SIMULTANEOUS-TURN WAR ALERT]** sample";
        const string header="[Map E3 T18 frame 287 page 1/3 | next page=2]\n";
        const string cellLine="- **(2,1)** [Terr#9 (A) Owner=Unknown, `ExploredFogged`, Move=Unknown] [Ocean,Elev=2,Biome:Taiga]";
        var stamp=DateTimeOffset.UnixEpoch.AddMinutes(1);
        J Ticket(string title,string body,bool tagged=false,string id="a"){
            string text=title+"\n\n"+body;
            var map=new{Viewer=3,Turn=18,Frame=287,Width=4,Height=2,Known=1,Visible=0,Requested=1,Ambiguous=0,
                Cells=new[]{new{Index=6,Column=2,Row=1,Territory=9,Sight="ExploredFogged",Terrain="TerrainType_Ocean",Elevation=2,Biome=""}},
                Alert=tagged?new{Chars=title.Length+2,Sha256=Digest(title+"\n\n")}:null};
            return Data(new{ToolName="map_hex",ToolCallId=id,ArgumentsJson="{}",ProviderCallSequence=77,Turn=18,EmpireIndex=3,Round=5,
                Succeeded=true,StateDiffSummary=FirstAlertLine(text),Delivery=new{Schema=1,BodyChars=text.Length,BodySha256=Digest(text),
                InputFrame=287,ReturnedFrame=287,InputObservation=115,ReturnedObservation=115,InputCapturedAtUtc=stamp,ReturnedCapturedAtUtc=stamp,
                MapPage=tagged || id!="a"?map:null}});
        }
        J Native(DateTimeOffset start,DateTimeOffset end,int rev=0,int fame=2150000)=>Data(
            new{DetailSchema=3,BeganUtc=start,Turn=18,Frame=287,Utc=end,Revision=rev,One=1000,Tiles=8,Seats=new[]{
                new{Seat=3,Fame=fame,Explored=1,Visible=0,VisibleMask="AA==",ExploredMask="QA==",Simulation=new{Frame=288},
                    Terrain=new[]{new object[]{6,9,2,"TerrainType_Ocean"}}}}});
        J Direct(string id,string page){
            var p=Ticket(notice,page,false,id);
            return edit(p,n=>{
                n["StateDiffSummary"]=FirstAlertLine(page);
                n["Delivery"]!["BodyChars"]=page.Length;
                n["Delivery"]!["BodySha256"]=Digest(page);
            });
        }
        MapPeerBatch? Batch(J subject,J[] peers,string[] sent,string fault=""){
            var rows=new[]{subject}.Concat(peers).ToArray();
            var hashes=rows.Select(z=>ToolDigest(z.S("ToolCallId"),z.S("ToolName"),z.S("ArgumentsJson"))).ToArray();
            var menu=new HashSet<string>{"map_hex"};
            var repeated=new HashSet<string>();
            var messages=peers.Select((p,i)=>Data(new{role="tool",tool_call_id=p.S("ToolCallId"),name="map_hex",content=sent[i]})).ToList();
            var echoes=peers.Select(p=>Data(new{id=p.S("ToolCallId"),type="function",function=new{name="map_hex",arguments=p.S("ArgumentsJson")}})).ToList();
            switch(fault){
                case "last-batch":return null;
                case "missing-message":messages.RemoveAt(0);break;
                case "duplicate-message":messages.Add(messages[0]);break;
                case "missing-echo":echoes.RemoveAt(0);break;
                case "duplicate-echo":echoes.Add(echoes[0]);break;
                case "echo-name":echoes[0]=edit(echoes[0],z=>z["function"]!["name"]="map_pins");break;
                case "echo-args":echoes[0]=edit(echoes[0],z=>z["function"]!["arguments"]="{\"page\":2}");break;
                case "args-object":echoes[0]=edit(echoes[0],z=>z["function"]!["arguments"]=new JsonObject());break;
                case "args-number":echoes[0]=edit(echoes[0],z=>z["function"]!["arguments"]=42);break;
                case "echo-type":echoes[0]=edit(echoes[0],z=>z["type"]="other");break;
                case "echo-id":echoes[0]=edit(echoes[0],z=>z["id"]="wrong");break;
                case "message-name":messages[0]=edit(messages[0],z=>z["name"]="map_atlas");break;
                case "message-role":messages[0]=edit(messages[0],z=>z["role"]="system");break;
                case "message-id":messages[0]=edit(messages[0],z=>z["tool_call_id"]="wrong");break;
                case "digest-mismatch":hashes[1]=Digest("different");break;
                case "reused-id":repeated.Add(peers[0].S("ToolCallId"));break;
                case "menu":menu.Clear();break;
            }
            return new MapPeerBatch(18,3,5,77,rows,hashes,menu,repeated,messages.ToLookup(z=>z.S("tool_call_id")),echoes.ToLookup(z=>z.S("id")));
        }

        string page=header+cellLine;
        var current=Ticket(notice,page);
        var original=Direct("one",page);
        var two=Direct("two",page);var three=Direct("three",page);
        var older=Native(stamp.AddSeconds(-2),stamp.AddSeconds(-1));
        string body=notice+"\n\n"+page;
        bool Eligible(J first,string sent,string fault="",bool before=false){
            J[] others=before?[two,three,first]:[first,two,three];
            var batch=Batch(current,others,before?[page,page,sent]:[sent,page,page],fault);
            var result=batch?.Verify(current,page,older,18,3,5)??(Reason:"Unavailable",Cells:0);
            check(result==("Match",1) || result==("Unavailable",0),"163.map-peer-status-"+(++number));
            return result==("Match",1);
        }
        Test("peers-three",Eligible(original,page));
        Test("peers-three-reordered",Eligible(original,page,before:true));
        Test("peers-appended-host-text",Eligible(original,page+"\nextra"));
        Test("peers-appended-glued",!Eligible(original,page+"extra"));
        Test("peers-whole-body-altered",!Eligible(original,page.Replace("Ocean","Land")));
        Test("peers-whole-body-short",!Eligible(original,page[..^1]));
        Test("peers-late-peer-short",!Eligible(original,page[..^1],before:true));
        foreach(var f in new[]{"last-batch","missing-message","duplicate-message","missing-echo","duplicate-echo","echo-name",
            "echo-args","echo-id","args-object","args-number","echo-type","message-name","message-role","message-id","digest-mismatch","reused-id","menu"})
            Test("peers-"+f,!Eligible(original,page,f));
        foreach(var (issue,mutation) in new (string,Action<JsonNode>)[]{
            ("summary",z=>z["StateDiffSummary"]="other"),("seat",z=>z["EmpireIndex"]=2),("turn",z=>z["Turn"]=17),
            ("round",z=>z["Round"]=6),("provider",z=>z["ProviderCallSequence"]=88),
            ("pending",z=>z["PendingVerification"]=true),("actions",z=>z["VerifiedActions"]=1),("duplicate-id",z=>z["ToolCallId"]="two"),
            ("page-ordinal",z=>z["ArgumentsJson"]="{\"page\":2}"),
            ("schema",z=>z["Delivery"]!["Schema"]=2),("digest",z=>z["Delivery"]!["BodySha256"]=Digest("wrong")),
            ("chars",z=>z["Delivery"]!["BodyChars"]=0),("no-delivery",z=>z["Delivery"]=null),
            ("no-map",z=>z["Delivery"]!["MapPage"]=null),("no-time",z=>z["Delivery"]!["InputCapturedAtUtc"]=null),
            ("returned-time",z=>z["Delivery"]!["ReturnedCapturedAtUtc"]=stamp.AddTicks(1)),
            ("returned-obs",z=>z["Delivery"]!["ReturnedObservation"]=116),("wrong-input-frame",z=>z["Delivery"]!["InputFrame"]=285),
            ("viewer",z=>z["Delivery"]!["MapPage"]!["Viewer"]=1),("frame",z=>z["Delivery"]!["MapPage"]!["Frame"]=286),
            ("ambiguous",z=>z["Delivery"]!["MapPage"]!["Ambiguous"]=1),("count",z=>z["Delivery"]!["MapPage"]!["Requested"]=2),
            ("wrong-index",z=>z["Delivery"]!["MapPage"]!["Cells"]![0]!["Index"]=3),
            ("wrong-terrain",z=>z["Delivery"]!["MapPage"]!["Cells"]![0]!["Terrain"]="TerrainType_Land"),
            ("wrong-sight",z=>z["Delivery"]!["MapPage"]!["Cells"]![0]!["Sight"]="LiveVisible"),
            ("wrong-obs-same-stamp",z=>{z["Delivery"]!["InputObservation"]=116;z["Delivery"]!["ReturnedObservation"]=116;})})
            Test("peers-ledger-"+issue,!Eligible(edit(original,mutation),page));
        int altered=0;
        foreach(var text in new[]{page.Replace("E3","E2"),page.Replace("T18","T17"),page.Replace("frame 287","frame 288"),
            page.Replace("1/3","1/3suffix"),page.Replace("page=2","page=3"),page+"\n"+page,page+"\n"+cellLine,
            livePrefix+"\n"+cellLine+"\n\n"+page,livePrefix+"\n"+page.Replace("E3","E1")+"\n\n"+page,
            page.Replace("Elev=2","Elev=2x"),page.Replace("2,1","0,1"),page.Replace("ExploredFogged","LiveVisible")})
            Test("peers-invalid-page-"+(++altered),!Eligible(Direct("one",text),text));
        Test("peers-authenticated-preamble",Eligible(Ticket(notice,page,true,"one"),body));
        Test("peers-bad-authenticated-preamble",!Eligible(edit(Ticket(notice,page,true,"one"),z=>z["Delivery"]!["MapPage"]!["Alert"]!["Chars"]=1),body));
        string live=livePrefix+"\n  - Telemetry: sample\n\n"+page;
        Test("peers-legal-legacy-live",Eligible(Direct("one",live),live));
        var later=edit(original,z=>{var d=z["Delivery"]!;
            d["InputObservation"]=116;d["ReturnedObservation"]=116;
            d["InputCapturedAtUtc"]=stamp.AddSeconds(1);d["ReturnedCapturedAtUtc"]=stamp.AddSeconds(1);
            d["MapPage"]!["Width"]=5;});
        Test("peers-separate-read-not-used",Eligible(later,page));
    }
}
