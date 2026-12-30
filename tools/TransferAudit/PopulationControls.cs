using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    static void PopulationControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        J Data(object x)=>JsonSerializer.SerializeToElement(x);
        int checks=0;
        void Test(bool ok)=>check(ok,"112.commitments."+(++checks));
        J Direct(int count=2,int held=1,int spent=0){
            var ledger=new{Viewer=3,City=1820,Population=count*1000,Queued=held*1000,Invested=spent*1000};
            var source=new{Id=1820,Column=24,Row=30,Status="City",Output=new{Population=count*1000},PopulationLedger=ledger};
            return Data(new{Seat=3,Frame=767,EconomicReadback=1,ScienceOfferReadback=1,LawReadback=1,CivicOfferReadback=1,
                MinorTreatyReadback=1,MinorTreaties=new{Viewer=3,Relations=Array.Empty<object>()},BattleActionReadback=1,
                PopulationReadback=1,Settlements=new[]{source}});
        }
        J Player(int count=2,int held=1,int spent=0){
            var meta=new{Turn=147,EmpireIndex=3,GameId="test",LoadId="live",SeatObservationSequence=74,WorldWidth=76,
                WorldHeight=43,SandboxFrame=766,IsAlive=true};
            var c=new{SettlementGuid=1820,Column=24,Row=30,TileIndex=2304,Status="City",Population=count,QueuedPopulation=held,
                LiveMeasures=new{ExactYields=new{Population=count},QueuedPopulation=held,InvestedPopulation=spent}};
            return Data(new{Meta=meta,Settlements=new[]{c},UnavailableSections=Array.Empty<string>()});
        }
        var v=Player();var s=Direct();
        PopulationPair? Read(J v,J d)=>PopulationReading(v,d,d.List("Settlements").First(),147,3,766,1000);
        Test(Read(v,s) is {Count:2,Held:1,Invested:0,Exact:2,Shown:2,Reservation:1,HeldMirror:1,Spent:0,Unreserved:1,PlayerUnreserved:1});
        Test(Read(Player(2,2),Direct(2,2)) is {Held:2,PlayerUnreserved:0,Unreserved:0});
        Test(Read(Player(0,0,1),Direct(0,0,1)) is {Spent:1,Invested:1,PlayerUnreserved:0,Unreserved:0});
        Test(Read(Player(2,1,1),Direct(2,1,1)) is {Spent:1,Invested:1,PlayerUnreserved:1,Unreserved:1});
        Test(Read(Player(3,2),Direct(2,2)) is {PlayerUnreserved:1,Unreserved:0,Count:2,Shown:3});
        Test(Read(Player(2,2),s) is {Reservation:2,Held:1,PlayerUnreserved:0,Unreserved:1});
        Test(Read(Player(0,1),Direct(0,1)) is {PlayerUnreserved:null,Unreserved:null});
        Test(Read(Player(2,1,1),s) is {Spent:1,Invested:0,Unreserved:1});
        var sample=Data(new{DetailSchema=3,EconomicReadback=1,ScienceOfferReadback=1,CivicOfferReadback=1,MinorTreatyReadback=1,
            BattleActionReadback=1,PopulationReadback=1,Seats=new[]{new{Seat=3,Simulation=s}}});
        JsonNode Sim(JsonNode row)=>row["Seats"]![0]!["Simulation"]!;
        JsonNode Town(JsonNode row)=>row["Settlements"]![0]!;
        JsonNode Ledger(JsonNode row)=>Town(row)["PopulationLedger"]!;
        Test(PopulationSchema(sample)==1);
        Test(PopulationSchema(Data(new{}))==0);
        Test(PopulationSchema(edit(sample,x=>Town(Sim(x))["PopulationLedger"]=null))==1);
        foreach(Action<JsonNode> change in new Action<JsonNode>[]{
            n=>n["PopulationReadback"]=2,n=>n["BattleActionReadback"]=null,n=>n.AsObject().Remove("PopulationReadback"),
            n=>Sim(n)["PopulationReadback"]=null,n=>Sim(n)["Seat"]=0,n=>Town(Sim(n)).AsObject().Remove("PopulationLedger"),
            n=>Town(Sim(n))["Status"]="Camp",n=>Ledger(Sim(n))["Viewer"]=1,n=>Ledger(Sim(n))["City"]=201,
            n=>Ledger(Sim(n))["Queued"]="1000",n=>Ledger(Sim(n))["Invested"]=null,n=>Ledger(Sim(n))["Population"]=12.1})
            Test(PopulationSchema(edit(sample,change))<0);
        foreach(Action<JsonNode> change in new Action<JsonNode>[]{
            n=>n["Meta"]!["GameId"]="",n=>n["Meta"]!["LoadId"]=null,n=>n["Meta"]!["EmpireIndex"]=2,n=>n["Meta"]!["IsAlive"]=false,
            n=>n["Meta"]!["SandboxFrame"]=765,n=>n["Meta"]!["Turn"]=150,n=>n["Meta"]!["SeatObservationSequence"]=null,n=>n["Meta"]!["WorldSeed"]=3,
            n=>n["UnavailableSections"]=new JsonArray("World"),n=>Town(n)["Status"]="Camp",n=>Town(n)["TileIndex"]=0,
            n=>Town(n)["SettlementGuid"]="1820",n=>n["Settlements"]!.AsArray().Add(Town(n).DeepClone())})
            Test(Read(edit(v,change),s)==null);
        foreach(Action<JsonNode> change in new Action<JsonNode>[]{
            n=>n["PopulationReadback"]=2,n=>n["EconomicReadback"]=0,n=>n["Seat"]=1,n=>n["Frame"]=766,
            n=>Town(n)["Id"]=1819,n=>Town(n)["Row"]=29,n=>Town(n)["Output"]!["Population"]=1000,n=>Town(n)["Status"]="Camp",
            n=>n["Settlements"]!.AsArray().Add(Town(n).DeepClone()),n=>Ledger(n)["Viewer"]=1,n=>Ledger(n)["City"]=1819,
            n=>Ledger(n)["Queued"]=int.MaxValue,n=>Ledger(n)["Invested"]=int.MinValue,n=>Ledger(n)["Population"]=null,
            n=>Ledger(n)["Queued"]=-1,n=>Ledger(n)["Invested"]=-1,n=>Ledger(n)["Queued"]="1000"})Test(Read(v,edit(s,change))==null);
        foreach(Action<JsonNode> change in new Action<JsonNode>[]{
            n=>Town(n)["Population"]=null,n=>Town(n)["QueuedPopulation"]="1",n=>Town(n)["LiveMeasures"]!["QueuedPopulation"]=0,
            n=>Town(n)["LiveMeasures"]!["ExactYields"]!["Population"]=3,n=>Town(n)["LiveMeasures"]!["QueuedPopulation"]=null})
            Test(Read(edit(v,change),s) is {Unreserved:1,PlayerUnreserved:null});
        Test(Read(edit(v,n=>Town(n)["LiveMeasures"]!["InvestedPopulation"]=null),s) is {Spent:null,Invested:0,PlayerUnreserved:1});
        Test(Read(v,edit(s,n=>Ledger(n)["Queued"]=500)) is {Held:0.5m,Unreserved:null});
        Test(PopulationReading(v,s,s.List("Settlements").First(),147,3,766,0)==null);
    }
}