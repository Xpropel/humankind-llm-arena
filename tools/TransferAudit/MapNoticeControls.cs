using J=System.Text.Json.JsonElement;
using System.Text.Json;
using System.Text.Json.Nodes;
using static Source;

internal sealed partial class Trial
{
    static void CheckMapAlertControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        const string title="- **Updated this turn** Fame=2150";
        const string head=title+"\n\n";
        const string cell="- **(2,1)** [Terr#9 (A), ";
        string map="[Map E3 T18 frame 287 page 1/3 | next page=2]\n"+cell+
            "`ExploredFogged`, Move=Unknown] [Ocean,Elev=2,Biome:Taiga]\r\n";
        var body=head+map;
        var time=DateTimeOffset.UnixEpoch.AddMinutes(1);
        J Data(object record)=>JsonSerializer.SerializeToElement(record);
        J Packet(string text,bool enabled){
            var city=new{Viewer=3,Turn=18,Frame=287,Width=4,Height=2,Known=1,Visible=0,
                Alert=new{Chars=head.Length,Sha256=Digest(head)}};
            return Data(new{ToolName="map_hex",ToolCallId="a",ProviderCallSequence=77,Turn=18,EmpireIndex=3,Round=5,Succeeded=true,
                StateDiffSummary=title,Delivery=new{Schema=1,BodyChars=text.Length,BodySha256=Digest(text),
                    InputFrame=287,ReturnedFrame=287,InputObservation=115,ReturnedObservation=115,InputCapturedAtUtc=time,
                    ReturnedCapturedAtUtc=time,MapPage=enabled?city:null}});
        }
        var ticket=Packet(body,true);var legacy=Packet(body,false);
        var witness=Data(new{Turn=18,Frame=287,Utc=time.AddSeconds(-1),One=1000,Tiles=8,Seats=new[]{
            new{Seat=3,Fame=2150000,Explored=1,Visible=0,VisibleMask="AA==",ExploredMask="QA==",Simulation=new{Frame=288},
                Terrain=new[]{new object[]{6,9,2,"TerrainType_Ocean"}}}}});
        check(MapNotice(ticket,18,3,body,out var page) && page==map,"157.read");
        check(HistoricalMapNotice(legacy,18,3,body,witness,out var parsed) && parsed==map,"157.previous");
        check(!HistoricalMapNotice(ticket,18,3,body,witness,out _),"157.bound-first");
        foreach(var (label,change) in new (string,Action<JsonNode>)[]{
            ("body",n=>n["BodySha256"]=""),("chars",n=>n["BodyChars"]=1),("to",n=>n["ReturnedFrame"]=290),
            ("obs",n=>n["InputObservation"]=116),("stale",n=>n["InputCapturedAtUtc"]=time.AddSeconds(-1)),
            ("read",n=>n["InputCapturedAtUtc"]=null),("scope",n=>n["Schema"]=3)})
            check(!MapNotice(edit(ticket,n=>change(n["Delivery"]!)),18,3,body,out _) &&
                !HistoricalMapNotice(edit(legacy,n=>change(n["Delivery"]!)),18,3,body,witness,out _),"157.base-"+label);
        foreach(var (label,change) in new (string,Action<JsonNode>)[]{
            ("length",n=>n["Alert"]!["Chars"]=head.Length-1),("digest",n=>n["Alert"]!["Sha256"]=Digest("other")),
            ("missing",n=>n["Alert"]=null),("extra",n=>n["Alert"]!["Other"]=1),("turn",n=>n["Turn"]=17),
            ("viewer",n=>n["Viewer"]=1),("frame",n=>n["Frame"]=286)})
            check(!MapNotice(edit(ticket,n=>change(n["Delivery"]!["MapPage"]!)),18,3,body,out _),"157.hidden-"+label);
        foreach(string text in new[]{body+"\n"+map,body.Replace("2150","2151"),body.Replace("E3","E1"),"\n"+body,
            body.Replace("287","300"),body.Replace("Fame","Funds"),head+"other\n"+map})
            check(!MapNotice(Packet(text,true),18,3,text,out _) &&
                !HistoricalMapNotice(Packet(text,false),18,3,text,witness,out _),"157.header-"+Digest(text)[..8]);
        foreach(var (label,c) in new (string,Action<JsonNode>)[]{
            ("seat",n=>n["Seats"]![0]!["Seat"]=1),("clock",n=>n["Utc"]=time.AddSeconds(1)),("scale",n=>n["One"]=100),
            ("fame",n=>n["Seats"]![0]!["Fame"]=2150001),("turn",n=>n["Turn"]=19),("frame",n=>n["Frame"]=286),
            ("sim",n=>n["Seats"]![0]!["Simulation"]!["Frame"]=287)})
            check(!HistoricalMapNotice(legacy,18,3,body,edit(witness,c),out _),"157.historical-"+label);
        var peer=edit(ticket,n=>n["ToolCallId"]="neighbor");
        check(VerifyLegacyHexes([peer],legacy,map,witness,18,3)==("Match",1),"157.cells");
        check(VerifyLegacyHexes([ticket],legacy,map,witness,18,3).Reason=="Unavailable","157.no-self");
        foreach(string line in new[]{map.Replace("Terr#9","Terr#7"),map.Replace("Elev=2","Elev=3"),map.Replace("Ocean","Land"),
            map.Replace("ExploredFogged","LiveVisible"),map.Replace("(2,1)","(3,1)"),map+map,map.Replace("(2,1)","(4,1)")})
            check(VerifyLegacyHexes([peer],legacy,line,witness,18,3).Reason=="Mismatch","157.cells-"+Digest(line)[..8]);
        foreach(var (label,c) in new (string,Action<JsonNode>)[]{
            ("frame",n=>n["ReturnedFrame"]=289),("stamp",n=>n["InputCapturedAtUtc"]=time.AddSeconds(1)),
            ("source",n=>n["InputObservation"]=114),("viewer",n=>n["MapPage"]!["Viewer"]=1),
            ("width",n=>n["MapPage"]!["Width"]=5),("known",n=>n["MapPage"]!["Known"]=2)})
            check(VerifyLegacyHexes([edit(peer,n=>c(n["Delivery"]!))],legacy,map,witness,18,3).Reason=="Unavailable","157.peers-"+label);
    }
}
