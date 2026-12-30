using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    static void FaithClockControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        RetainedFaithControls(check);
        FaithObservationWindowControls(check,edit);
        int seq=0;void Test(bool ok)=>check(ok,"121.faith.clock."+(++seq));
        J Data(object o)=>JsonSerializer.SerializeToElement(o);
        string Time(int second)=>"2026-12-01T00:00:0"+second+"Z";
        J Sample(int r,int amount){
            var c=new{Id=3,Status="City",Column=1,Row=1,TileIndex=11,Measures=new{Faith=amount}};
            var b=new{Total=13000,DistrictSum=10000,Rows=new[]{new[]{1,1,7500},new[]{1,2,2500}}};
            var sim=new{Seat=0,Frame=94,CityFaithReadback=1,Settlements=new[]{new{Id=3,Column=1,Row=1,Status="City",Belief=b}}};
            return Data(new{Game="G",Load="L",Turn=7,Frame=93,Token="T",Process=5,Tiles=80,Revision=r,One=1000,
                DetailSchema=3,EconomicReadback=1,CityFaithReadback=1,BeganUtc=Time(1+r*3),Utc=Time(2+r*3),
                Seats=new[]{new{Seat=0,OwnSites=new[]{c},Simulation=sim}}});
        }
        var m=new{GameId="G",LoadId="L",Turn=7,IsAlive=true,EmpireIndex=0,SandboxFrame=93,
            WorldWidth=10,WorldHeight=8,SeatObservationSequence=2,CapturedAtUtc=Time(3)};
        object District(int y,int id,decimal faith)=>new{DistrictGuid=id,Column=1,Row=y,TileIndex=y*10+1,Yields=new{Faith=faith}};
        var town=new{SettlementGuid=3,Status="City",Column=1,Row=1,TileIndex=11,Yields=new{Faith=4m},
            LiveMeasures=new{ExactYields=new{Faith=4m},SumOfFaithInSettlementExact=13m,SumOfFaithInSettlement=13m},
            Districts=new[]{District(1,5,7.5m),District(2,6,2.5m)}};
        var v=Data(new{Meta=m,Settlements=new[]{town},UnavailableSections=Array.Empty<string>(),Economy=new{FixedPointScale=1000}});
        var a=Sample(0,4000);var b=Sample(1,10000);
        FaithReading? First(J source,J view)=>ThreeFaithMeters(source,view,7,0,93,1000,"3");
        FaithReading? Later(J source,J view,J then)=>LaterFaithMeter(source,then,view,7,0,93,1000,"3");
        Test(First(a,v)==new FaithReading(4,10,13,2));Test(First(b,v)==null);
        Test(Later(a,v,b)==new FaithReading(10,10,13,2));Test(Later(a,v,Sample(1,5000))?.Field==5);
        Test(First(a,edit(v,x=>x["Meta"]!["CapturedAtUtc"]=Time(2)))!=null);
        Test(Later(a,edit(v,x=>x["Meta"]!["CapturedAtUtc"]=Time(4)),b)==null);
        Test(ThreeFaithMeters(a,v,7,0,93,1000,"4")==null);
        JsonNode City(JsonNode x)=>x["Settlements"]![0]!;
        JsonNode Seat(JsonNode x)=>x["Seats"]![0]!;
        JsonNode Projection(JsonNode x)=>Seat(x)["OwnSites"]![0]!;
        JsonNode Simulation(JsonNode x)=>Seat(x)["Simulation"]!;
        JsonNode Direct(JsonNode x)=>City(Simulation(x));
        foreach(Action<JsonNode> change in new Action<JsonNode>[]{
            x=>x["Game"]="H",x=>x["Load"]="z",x=>x["One"]=1,x=>x["Frame"]=92,x=>x["Turn"]=8,x=>x["Revision"]=-1,
            x=>x["Utc"]=Time(0),x=>x["BeganUtc"]=null,x=>x["Tiles"]=81,x=>x["CityFaithReadback"]=0,x=>Seat(x)["Seat"]=2,
            x=>Projection(x)["TileIndex"]=21,x=>Projection(x)["Column"]=2,x=>Projection(x)["Status"]="Camp",
            x=>Projection(x)["Measures"]!["Faith"]=int.MaxValue,x=>Direct(x)["Belief"]!["Total"]=0,
            x=>Direct(x)["Belief"]!["DistrictSum"]=4000,x=>Direct(x)["Belief"]!["Rows"]![0]![2]=8500,
            x=>Simulation(x)["Seat"]=1,x=>Simulation(x)["Frame"]=93,x=>Simulation(x)["CityFaithReadback"]=2,
            x=>Direct(x)["Id"]=4,x=>Seat(x)["OwnSites"]!.AsArray().Add(Projection(x).DeepClone())}){
            Test(First(edit(a,change),v)==null);Test(Later(a,v,edit(b,change))==null);
        }
        foreach(Action<JsonNode> change in new Action<JsonNode>[]{
            x=>x["Meta"]!["CapturedAtUtc"]=Time(1),x=>x["Meta"]!["CapturedAtUtc"]="2026-12-01T00:00:03",
            x=>x["Meta"]!["SeatObservationSequence"]=0,x=>x["Meta"]!["WorldSeed"]=1,x=>x["Meta"]!["IsAlive"]=false,
            x=>x["UnavailableSections"]!.AsArray().Add("Settlements"),x=>City(x)["Yields"]!["Faith"]=10,
            x=>City(x)["LiveMeasures"]!["ExactYields"]!["Faith"]=10,x=>City(x)["Districts"]![0]!["DistrictGuid"]=6,
            x=>City(x)["Districts"]![1]!["Yields"]!["Faith"]=null,x=>City(x)["Districts"]![0]!["TileIndex"]=21,
            x=>{City(x)["LiveMeasures"]!["SumOfFaithInSettlementExact"]=10;City(x)["LiveMeasures"]!["SumOfFaithInSettlement"]=10;}})
            Test(First(a,edit(v,change))==null);
        foreach(Action<JsonNode> change in new Action<JsonNode>[]{
            x=>x["Token"]="other",x=>x["Process"]=7,x=>x["Revision"]=2,x=>x["BeganUtc"]=Time(3)})
            Test(Later(a,v,edit(b,change))==null);
    }
}
