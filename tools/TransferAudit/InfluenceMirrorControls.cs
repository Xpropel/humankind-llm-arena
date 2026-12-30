using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void InfluenceMirrorControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit,ActionWitness w)
    {
        const string label="InfluenceStockSameFixedAndSingleDifferentSpelling";
        J Ledger(J v,int raw,decimal display)=>edit(v,n=>{
            n["Meta"]!["EmpireGuid"]=99;
            n["Meta"]!["CapturedAtUtc"]="2030-01-01T00:00:04Z";
            n["Economy"]!["InfluenceStockRaw"]=raw;
            n["Economy"]!["InfluenceStockExact"]=raw/1000m;
            n["Economy"]!["InfluenceStock"]=display;
        });
        J a=Ledger(w.Before,10591211,10591.211m),b=Ledger(w.Before,10591211,10591.2109m);
        J after=edit(Ledger(w.After,10574961,10574.961m),n=>n["Meta"]!["CapturedAtUtc"]="2030-01-01T00:00:05Z");
        int Bits(J v)=>BitConverter.SingleToInt32Bits(v.At("Economy.InfluenceStock").GetSingle());
        check(Bits(a)==1176861912 && Bits(b)==Bits(a) && a.At("Economy.InfluenceStock").D()!=b.At("Economy.InfluenceStock").D(),
            "mirror.single-and-decimal");
        bool Bound(J v)=>MigrationPair(w with{Before=v,After=after},out _,out _);
        check(Bound(a) && !Bound(b),"mirror.legacy-comparison-retained");
        var native=JsonSerializer.SerializeToElement(new{Version=1,DetailSchema=3,Revision=0,Game="g",Load="l",
            Turn=9,Frame=81,Tiles=76*43,One=1000,EconomicReadback=1,BeganUtc="2030-01-01T00:00:01Z",
            Utc="2030-01-01T00:00:02Z",Seats=new object[]{new{Seat=0},new{Seat=1},
                new{Seat=2,IsAlive=true,InfluenceStock=10591211,
                    Simulation=new{Seat=2,Frame=82,EconomicReadback=1,Balances=new{Influence=10591211}}},new{Seat=3}}});
        string? Classify(J x,J y,params J[] group)=>InfluenceMirrorLabel(x,y,9,2,81,group);
        check(Classify(a,b,native)==label && Classify(b,a,native)==label && Classify(a,a,native)==null &&
            Classify(a,b)==null && InfluenceMirrorLabel(a,b,9,1,81,[native])==null,"mirror.same-reading-only");
        foreach(var (key,mut) in new (string,Action<JsonNode>)[]{
            ("scope",n=>n["Meta"]!["EmpireIndex"]=1),("guid",n=>n["Meta"]!["EmpireGuid"]=100),
            ("load",n=>n["Meta"]!["LoadId"]="new"),("game",n=>n["Meta"]!["GameId"]="new"),
            ("turn",n=>n["Meta"]!["Turn"]=10),("frame",n=>n["Meta"]!["SandboxFrame"]=82),
            ("seq",n=>n["Meta"]!["SeatObservationSequence"]=83),
            ("utc",n=>n["Meta"]!["CapturedAtUtc"]="2030-01-01T00:00:04.0000001Z"),
            ("missing",n=>n["UnavailableSections"]!.AsArray().Add("Economy")),
            ("scale",n=>n["Economy"]!["FixedPointScale"]=999),("raw",n=>n["Economy"]!["InfluenceStockRaw"]=10591212),
            ("exact",n=>n["Economy"]!["InfluenceStockExact"]=10591.2109m),
            ("single",n=>n["Economy"]!["InfluenceStock"]=10591.212m),
            ("unknown-spelling",n=>n["Economy"]!["InfluenceStock"]=10591.2109375m),
            ("null",n=>n["Economy"]!["InfluenceStock"]=null),
            ("string",n=>n["Economy"]!["InfluenceStock"]="10591.2109")})
            check(Classify(a,edit(b,mut),native)==null,"mirror.view."+key);
        foreach(var (key,mut) in new (string,Action<JsonNode>)[]{
            ("scale",n=>n["One"]=1),("projection",n=>n["Seats"]![2]!["InfluenceStock"]=10591210),
            ("sim",n=>n["Seats"]![2]!["Simulation"]!["Balances"]!["Influence"]=10591210),
            ("viewer",n=>n["Seats"]![2]!["Simulation"]!["Seat"]=1),
            ("frame",n=>n["Seats"]![2]!["Simulation"]!["Frame"]=81),
            ("revision",n=>n["Revision"]=1),("meter",n=>n["EconomicReadback"]=0),
            ("load",n=>n["Load"]="other"),("overlap",n=>n["Utc"]="2030-01-01T00:00:04.0000001Z")})
            check(Classify(a,b,edit(native,mut))==null,"mirror.native."+key);
        J c=Ledger(w.Before,32768000,32768m),d=Ledger(w.Before,32768001,32768m);
        var high=edit(native,n=>{n["Seats"]![2]!["InfluenceStock"]=32768000;
            n["Seats"]![2]!["Simulation"]!["Balances"]!["Influence"]=32768000;});
        check(Bits(c)==Bits(d) && Classify(c,d,high)==null,"mirror.equal-bits-real-delta");
        var overlap=edit(native,n=>{n["Revision"]=1;n["BeganUtc"]="2030-01-01T00:00:03Z";
            n["Utc"]="2030-01-01T00:00:05Z";n["Seats"]![2]!["InfluenceStock"]=10591210;});
        check(Classify(a,b,native,overlap)==null && !Bound(b),"mirror.no-fallback");
    }
}
