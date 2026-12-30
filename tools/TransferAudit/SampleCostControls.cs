using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    static void SampleCostControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        int n=0;
        void Verify(bool ok)=>check(ok,"241.fame-and-capture."+(++n));
        J Data(object x)=>JsonSerializer.SerializeToElement(x);
        J Costs(int[] order)=>Data(new{Schema=1,Frequency=1000,End=37,Offsets=order.Select(i=>
            Enumerable.Range(0,8).Select(t=>t+i*9).ToArray()).ToArray()});
        var measured=Costs([0,1,2,3]);
        Verify(ReadSampleCost(measured) is {TotalMs:37} frame && frame.Sections.Length==7 && frame.Sections.All(x=>x==4));
        Verify(ReadSampleCost(Costs([1,2,0,3]))!=null);
        Verify(ReadSampleCost(Costs([0,0,2,3]))==null);
        Verify(ReadSampleCost(Costs([0,1,2]))==null);
        Verify(ReadSampleCost(Costs([0,1,2,3,4]))==null);
        foreach(Action<JsonNode> bad in new Action<JsonNode>[]{
            x=>x["End"]=33,x=>x["End"]=-1,x=>x["End"]=600001,x=>x["Frequency"]=0,x=>x["Schema"]=2,
            x=>x["Offsets"]![1]![2]=0,x=>x["Offsets"]![0]![0]=-1,x=>x["Offsets"]![2]![7]=45,
            x=>x["Offsets"]![0]=null,x=>x["Offsets"]![0]![2]=2.1m,x=>x["Offsets"]![1]![3]=null})
            Verify(ReadSampleCost(edit(measured,bad))==null);
        var baseline=ReadSampleCost(measured)!;
        Verify(baseline.BeforeFirstSeatMs==0 && baseline.BetweenSeatsMs==6 && baseline.AfterLastSeatMs==3 &&
            baseline.TotalMs==baseline.BeforeFirstSeatMs+baseline.Sections.Sum()+baseline.BetweenSeatsMs+baseline.AfterLastSeatMs);
        var shifted=Data(new{Schema=1,Frequency=2000,End=44,Offsets=new[]{2,3,0,1}.Select(i=>
            Enumerable.Range(0,8).Select(t=>t+i*9+2).ToArray()).ToArray()});
        var frame2=ReadSampleCost(shifted)!;
        Verify(frame2.BeforeFirstSeatMs==1 && frame2.BetweenSeatsMs==3 && frame2.AfterLastSeatMs==4 &&
            frame2.TotalMs==22 && frame2.Sections.All(x=>x==2));
        var marks=Data(new{Schema=1,BeforePayload=37,AfterPayload=41,AfterDedupe=43,Repeat=false});
        Verify(ReadPayloadCost(frame2,marks,Data(0)) is {BeforeSerializationMs:0.5,SerializationMs:2,
            DedupeWindowMs:1,AfterDedupeMs:0.5,Repeat:false});
        Verify(ReadPayloadCost(frame2,edit(marks,x=>x["Repeat"]=true),Data(1)) is {Repeat:true});
        Verify(ReadPayloadCost(frame2,edit(marks,x=>{
            x["BeforePayload"]=36;x["AfterPayload"]=36;x["AfterDedupe"]=44;
        }),Data(0)) is {BeforeSerializationMs:0,SerializationMs:0,DedupeWindowMs:4,AfterDedupeMs:0});
        foreach(Action<JsonNode> change in new Action<JsonNode>[]{
            x=>x["Schema"]=2,x=>x["Schema"]="1",x=>x["Extra"]=true,x=>x["BeforePayload"]=35,
            x=>x["BeforePayload"]=42,x=>x["AfterPayload"]=44,x=>x["AfterDedupe"]=45,x=>x["Repeat"]=true,
            x=>x["Repeat"]=0,x=>x["AfterPayload"]=41.1,x=>x["BeforePayload"]=-1,x=>x["AfterDedupe"]=null})
            Verify(ReadPayloadCost(frame2,edit(marks,change),Data(0))==null);
        foreach(string key in new[]{"Schema","BeforePayload","AfterPayload","AfterDedupe","Repeat"})
            Verify(ReadPayloadCost(frame2,edit(marks,x=>x.AsObject().Remove(key)),Data(0))==null);
        foreach(J invalid in new[]{default(J),Data(-1),Data("0"),Data(1),Data(false),Data(0.9),Data(2147483648L)})
            Verify(ReadPayloadCost(frame2,marks,invalid)==null);
        Verify(ReadPayloadCost(frame2,default,Data(0))==null && ReadSampleCost(shifted)!.TotalMs==22);
        J Meta(decimal bonus)=>Data(new{Turn=18,EmpireIndex=3,SandboxFrame=57,GameId="G",LoadId="L",IsAlive=true,
            SeatObservationSequence=2,FameGainBonus=bonus});
        J Sim(int? raw)=>Data(new{Seat=3,Frame=58,EconomicReadback=1,FameModifierReadback=1,FameGainBonusRaw=raw});
        foreach(int raw in new[]{0,1,-1,100,-250,1555,-330,2000,50}){
            Verify(FameMeter(Sim(raw),Meta(raw/1000m),18,3,57,1000,"AsOf")=="Match");
            Verify(FameMeter(Sim(raw),Meta((raw+1)/1000m),18,3,57,1000,"AsOf")=="Mismatch");
        }
        foreach(int? raw in new int?[]{null,int.MaxValue,int.MinValue})
            Verify(FameMeter(Sim(raw),Meta(0),18,3,57,1000,"AsOf")=="Unavailable");
        Verify(FameMeter(Sim(0),edit(Meta(0),x=>x["FameGainBonus"]=null),18,3,57,1000,"AsOf")=="Missing");
        Verify(FameMeter(Sim(0),Meta(0),18,3,57,1000,"AfterCapture")=="OffClock");
        Verify(FameMeter(Sim(0),Meta(0),18,3,57,0,"AsOf")=="Unbound");
        foreach(string key in new[]{"Turn","EmpireIndex","SandboxFrame","SeatObservationSequence","IsAlive","GameId","LoadId"})
            Verify(FameMeter(Sim(0),edit(Meta(0),x=>x[key]=null),18,3,57,1000,"AsOf")=="Unbound");
        foreach(string key in new[]{"FameModifierReadback","EconomicReadback","Seat","Frame"})
            Verify(FameMeter(edit(Sim(0),x=>x[key]=null),Meta(0),18,3,57,1000,"AsOf")=="Unbound");
        var row=Data(new{DetailSchema=3,EconomicReadback=1,FameModifierReadback=1,Seats=new[]{new{Simulation=Sim(0)}}});
        Verify(FameSampleVersion(row)==1);Verify(FameSampleVersion(Data(new{DetailSchema=3}))==0);
        Verify(FameSampleVersion(edit(row,x=>x.AsObject().Remove("FameModifierReadback")))==-1);
        Verify(FameSampleVersion(edit(row,x=>x["FameModifierReadback"]=0))==-1);
        Verify(FameSampleVersion(edit(row,x=>x["Seats"]![0]!["Simulation"]!["FameGainBonusRaw"]="0"))==-1);
    }
}
