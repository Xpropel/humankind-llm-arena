using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void SiteGapControls(Action<bool,string> check)
    {
        void Test(bool ok,string id)=>check(ok,"site-projection."+id);
        var at=DateTimeOffset.UnixEpoch.AddDays(5);
        object Row(int id,int x,string status)=>new{Id=id,Column=x,Row=1,TileIndex=x+10,OwnerEmpireIndex=1,Status=status};
        object Shown(int id,int x,string status)=>new{SettlementGuid=id,Column=x,Row=1,TileIndex=x+10,OwnerEmpireIndex=1,Status=status};
        var city=Row(10,1,"City");var baseCity=Shown(10,1,"City");
        var pending=Row(20,2,"BeingSettled");var next=Row(30,3,"BeingSettled");
        var sample=QJson(new{Version=1,DetailSchema=3,Game="board",Load="session",Turn=6,Frame=42,One=1000,Tiles=80,
            Revision=0,EconomicReadback=1,BeganUtc=at.AddSeconds(-2),Utc=at.AddSeconds(-1),Process=10,Token="example",
            Seats=new[]{new{Seat=1,OwnSites=new[]{pending,city},
                Simulation=new{Seat=1,Frame=43,EconomicReadback=1,Settlements=new[]{city,pending,next}}}}});
        var view=QJson(new{Meta=new{IsAlive=true,Turn=6,EmpireIndex=1,GameId="board",LoadId="session",BridgeVersion="0.6.20",
                WorldWidth=10,WorldHeight=8,NumberOfMajorEmpires=4,SandboxFrame=42,SeatObservationSequence=4,CapturedAtUtc=at},
            Economy=new{FixedPointScale=1000},UnavailableSections=Array.Empty<string>(),
            Settlements=new[]{Shown(30,3,"BeingSettled"),baseCity,Shown(20,2,"BeingSettled")}});
        Trial Review(J snapshot,J v,int pairs=2,J? later=null)
        {
            var t=new Trial(new TransitControl([],[]));
            t.revisions[(6,42)]=[snapshot];
            if(later is {} added)t.revisions[(6,42)].Add(added);
            foreach(var field in new[]{"SiteCount","SiteIDs","SiteCount"}.Take(pairs))
                t.checks.Add(new("NativeRoster",6,1,0,42,field,"Mismatch","a","b"));
            t.RecordDiscrepancies(snapshot,snapshot.List("Seats").First(),v,"AsOf",Digest(v.GetRawText()),0);
            return t;
        }
        static JsonNode Seat(JsonNode n)=>n["Seats"]![0]!;
        static JsonArray List(JsonNode n)=>n["Settlements"]!.AsArray();
        static JsonArray Sites(JsonNode n)=>List(Seat(n)["Simulation"]!);
        static JsonArray Feed(JsonNode n)=>Seat(n)["OwnSites"]!.AsArray();
        static RosterClock? Clock(Trial t)=>t.discrepancies[0].RosterVersions;
        var t=Review(sample,view);
        Test(Clock(t) is {Difference:"MissingProjectedBeingSettled",ProjectedCount:2,ListedCount:3,SimulationCount:3,
            Revision:0,InnerFrame:43,Observation:4,DiagnosticOnly:true},"being-settled");
        Test(t.checks.Count==2 && t.checks.All(x=>x.Status=="Mismatch") && t.discrepancies.Count==2 &&
            t.discrepancies.All(x=>x.Shown==x.Simulation && x.Projection!=x.Shown && x.Result=="SimulationAgreesWithPlayer") &&
            t.discrepancies[1].RosterVersions==null,"raw-pair-stays");
        var camp=QEdit(sample,n=>Sites(n)[2]!["Status"]="Camp");
        var displayed=QEdit(view,n=>List(n)[0]!["Status"]="Camp");
        Test(Clock(Review(camp,displayed))?.Difference=="MissingProjectedCamp","camp");
        var extras=QEdit(camp,n=>{
            Feed(n)[0]=Sites(n)[2]!.DeepClone();Sites(n).RemoveAt(2);Sites(n).RemoveAt(1);
        });
        Test(Clock(Review(extras,QEdit(view,n=>{List(n).RemoveAt(2);List(n).RemoveAt(0);})))?.Difference=="ExtraProjectedCamp",
            "removed-camp");
        foreach(var (label,change) in new (string,Action<JsonNode>)[]{
            ("game",n=>n["Game"]="other"),("load",n=>n["Load"]="other"),
            ("revision",n=>n["Revision"]=1),("overlap",n=>n["Utc"]=at.AddSeconds(1)),
            ("seat",n=>Seat(n)["Seat"]=0),("inner-frame",n=>Seat(n)["Simulation"]!["Frame"]=44),
            ("ambiguous",n=>n["Seats"]!.AsArray().Add(Seat(n).DeepClone())),
            ("owner",n=>Sites(n)[2]!["OwnerEmpireIndex"]=2),("state",n=>Sites(n)[2]!["Status"]="Camp"),
            ("unknown",n=>Feed(n)[0]!["Status"]="Other"),("duplicate",n=>Sites(n)[2]!["Id"]=20),
            ("tile",n=>Sites(n)[2]!["TileIndex"]=14),("same-tile",n=>{Sites(n)[2]!["Column"]=2;Sites(n)[2]!["TileIndex"]=12;}),
            ("changed-common",n=>Feed(n)[0]!["Status"]="City"),("missing-more",n=>Feed(n).RemoveAt(0)),
            ("id-substitution",n=>Feed(n)[0]!["Id"]=100),("empty",n=>Feed(n).Clear())}){
            var bad=Review(QEdit(sample,change),view);
            Test(Clock(bad)==null && bad.discrepancies.All(x=>x.Result!="SimulationAgreesWithPlayer"),label);
        }
        Test(Clock(Review(sample,QEdit(view,n=>List(n)[0]!["OwnerEmpireIndex"]=0)))==null,"viewer");
        Test(Clock(Review(sample,QEdit(view,n=>List(n)[0]!["SettlementGuid"]=10)))==null,"view-duplicate");
        Test(Clock(Review(sample,QEdit(view,n=>n["Meta"]!["WorldSeed"]=9)))==null,"privileged");
        Test(Clock(Review(sample,view,1))==null && Clock(Review(sample,view,3))==null,"incomplete-pair");
        Test(Clock(Review(QEdit(sample,n=>Sites(n)[2]!["Status"]="City"),QEdit(view,n=>List(n)[0]!["Status"]="City")))==null,
            "new-city-out-of-scope");
        var newer=QEdit(sample,n=>{
            n["Revision"]=1;n["BeganUtc"]=at.AddSeconds(1);n["Utc"]=at.AddSeconds(2);
            Feed(n).Add(Sites(n)[2]!.DeepClone());
        });
        Test(Clock(Review(sample,view,later:newer)) is {Revision:0,Subsequent:{Revision:1,Comparison:"LaterMatchesPlayer"}},
            "later-separate");
        Test(Clock(Review(camp,view,later:newer))==null,"no-later-fill");
    }
}
