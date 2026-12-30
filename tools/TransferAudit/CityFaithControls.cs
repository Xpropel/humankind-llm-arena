using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    void CityFaithControls(Action<bool,string> verify,Func<J,Action<JsonNode>,J> edit)
    {
        J D(object x)=>JsonSerializer.SerializeToElement(x);
        var source=D(new{Id=757,Status="City",Column=48,Row=14,Belief=new{Total=0,DistrictSum=6000,
            Rows=new[]{new[]{48,15,3000},new[]{53,16,3000},new[]{48,14,0}}}});
        object Part(int x,int y,int n)=>new{Column=x,Row=y,TileIndex=y*76+x,Yields=new{Faith=n}};
        var town=D(new{SettlementGuid=757,Status="City",Column=48,Row=14,TileIndex=1112,
            LiveMeasures=new{SumOfFaithInSettlementExact=0m,SumOfFaithInSettlement=0f,ExactYields=new{Faith=6m}},
            Yields=new{Faith=6f},Districts=new[]{Part(48,14,0),Part(53,16,3),Part(48,15,3)}});
        string Read(J raw,J shown)=>CityFaithTest(raw,shown,76,50,1000);
        string Left(Action<JsonNode> change)=>Read(edit(source,change),town);
        string Right(Action<JsonNode> change)=>Read(source,edit(town,change));
        int ix=0;
        void C(bool ok)=>verify(ok,"80.belief."+(++ix));
        C(Read(source,town)=="Match");
        C(Left(n=>n["Belief"]!["Total"]=6000)=="TotalMismatch");
        C(Left(n=>n["Belief"]!["DistrictSum"]=0)=="InvalidAggregate");
        C(Left(n=>n["Belief"]!["Rows"]![0]![2]=int.MaxValue)=="InvalidRoster");
        C(Left(n=>n["Belief"]!["Rows"]![0]![0]=-1)=="InvalidRoster");
        C(Left(n=>n["Belief"]!["Rows"]![0]![1]=14)=="InvalidRoster");
        C(Left(n=>n["Belief"]!["Rows"]![0]![0]=49)=="DifferentRoster");
        C(Left(n=>n["Belief"]=null)=="Unavailable");
        C(Left(n=>n["Id"]=23)=="Unbound");
        C(Right(n=>n["LiveMeasures"]!["SumOfFaithInSettlementExact"]=1)=="MirrorMismatch");
        C(Right(n=>n["Yields"]!["Faith"]=5)=="MirrorMismatch");
        C(Right(n=>{n["Yields"]!["Faith"]=3;n["LiveMeasures"]!["ExactYields"]!["Faith"]=3;})=="DistrictSumMismatch");
        C(Right(n=>n["Districts"]![1]!["TileIndex"]=1188)=="DifferentRoster");
        C(Right(n=>n["Districts"]![2]!["Yields"]!["Faith"]=null)=="Unavailable");
        C(Right(n=>{n["Districts"]![1]!["Yields"]!["Faith"]=4;n["Districts"]![2]!["Yields"]!["Faith"]=2;})=="DistrictMismatch");
        C(Right(n=>n["Districts"]!.AsArray().RemoveAt(1))=="DifferentRoster");
        C(Right(n=>n["Status"]="Camp")=="Unbound");
        C(CityFaithVersion(D(new{DetailSchema=3,EconomicReadback=1}))==0);
        C(CityFaithVersion(D(new{DetailSchema=3,EconomicReadback=1,CityFaithReadback=1}))==1);
        C(CityFaithVersion(D(new{DetailSchema=3,EconomicReadback=0,CityFaithReadback=1}))==-1);
        C(CityFaithVersion(D(new{DetailSchema=3,EconomicReadback=1,CityFaithReadback=2}))==-1);
        var native=D(new{Seat=3,Frame=91,CityFaithReadback=1,Settlements=new[]{source}});
        var v=D(new{Meta=new{Turn=13,EmpireIndex=3,SandboxFrame=90,WorldWidth=76,WorldHeight=50},
            Economy=new{FixedPointScale=1000},Settlements=new[]{town}});
        string Observed(J direct,J view,string clock="AsOf"){
            checks.Clear();ObserveCityFaith(direct,view,13,3,90,1000,clock,true);
            return checks.Single().Status;
        }
        C(Observed(native,v)=="Match");
        C(Observed(native,v,"AfterCapture")=="OffClock");
        C(Observed(edit(native,n=>n["Seat"]=2),v)=="OffClock");
        C(Observed(edit(native,n=>n["Frame"]=89),v)=="OffClock");
        C(Observed(native,edit(v,n=>n["Settlements"]![0]!["SettlementGuid"]=758))=="Ambiguous");
        C(Observed(native,edit(v,n=>n["Economy"]!["FixedPointScale"]=1))=="Unavailable");
        checks.Clear();
    }
}
