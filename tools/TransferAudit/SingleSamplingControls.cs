using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void SingleSamplingControls(Action<bool,string> verify)
    {
        void Test(bool ok,string key)=>verify(ok,"singleSampling."+key);
        // Synthetic identity and epoch. Durations reproduce the independently
        // supplied AL E1 timing example. No order, target or gameplay values.
        var at=new DateTimeOffset(2032,1,1,0,0,1,TimeSpan.Zero);
        DateTimeOffset Tick(long relative)=>at.AddTicks(relative);
        long[] Marks(params long[] times)=>times.Select(t=>Tick(t).Ticks).ToArray();
        long[][] offsets=[
            [56,7284,8563,14253,62167,68596,81320,81764],
            [81782,89338,90947,96968,150597,156796,168686,169187],
            [169203,176179,177731,182520,217573,223152,230977,231313],
            [231327,239238,239638,242329,242351,245431,250988,251282]];
        var sample=JsonSerializer.SerializeToElement(new{
            Version=1,DetailSchema=3,TimingReadback=1,Phase="LateUpdate",PriorityPass=true,
            Game="synthetic-game",Load="synthetic-load",Process=3,Token="synthetic-scope",
            Turn=51,Frame=74,Revision=0,Tiles=64,One=1000,BeganUtc=Tick(-207164),Utc=Tick(45257),
            Seats=Enumerable.Range(0,4).Select(i=>new{Seat=i,Simulation=new{Seat=i,Frame=75}}),
            DiagnosticSeatWindow=new{Schema=1,DiagnosticOnly=true,
                EnteredUtcTicks=Marks(-207164,-121713,-35437,25176),FinishedUtcTicks=Marks(-121713,-35437,25176,45257)},
            DiagnosticSampleCost=new{Schema=1,Frequency=10000000,End=375134,Offsets=offsets},
            DiagnosticPayloadWindow=new{Schema=1,BeforePayload=251291,AfterPayload=375131,AfterDedupe=375133,Repeat=false}});
        J Change(Action<JsonNode> edit){
            var j=JsonNode.Parse(sample.GetRawText())!;edit(j);return Parse(j.ToJsonString());
        }
        ClockEdge See(long t=0,int seat=1,J value=default)=>
            SingleSamplingWindow([value.Known()?value:sample],51,seat,74,Tick(t),Tick(45257),1);
        Test(See() is {Root:"FirstBatchOverlap",Revisions:1,Revision:0,PriorEndMs:null,SeatWindow:"AfterSeat",
            BeginMs:-20.7164m,EndMs:4.5257m,EnterMs:-12.1713m,LeaveMs:-3.5437m},"relative");
        Test(See(0,2).SeatWindow=="InsideSeat" && See(0,3).SeatWindow=="BeforeSeat","differentSeats");
        Test(See(-121713).SeatWindow=="SeatBoundary" && See(-35437).SeatWindow=="SeatBoundary","tied");
        Test(See(-35438).SeatWindow=="InsideSeat" && See(-35436).SeatWindow=="AfterSeat","oneTick");
        Test(See(-207165).Root=="Inconclusive" && See(-207164).Root=="FirstBatchOverlap" &&
            See(45256).Root=="FirstBatchOverlap" && See(45257).Root=="Inconclusive","halfOpen");
        Test(RevisionFor([sample],Tick(45256))==-1 && RevisionFor([sample],Tick(45257))==0,"rootUnchanged");
        Test(SingleSamplingWindow([sample],51,1,74,at,Tick(45258),1).Root=="Inconclusive","otherEnd");
        Test(SingleSamplingWindow([sample,sample],51,1,74,at,Tick(45257),1).Root=="Inconclusive","twoRows");
        Test(ClockBoundary([sample],51,1,74,at,1).Root=="Inconclusive","legacyExcludesSingle");
        Test(See(value:Change(j=>j["DiagnosticSeatWindow"]=null)) is
            {Root:"FirstBatchOverlap",SeatWindow:"Unavailable",LeaveMs:null},"noWindow");
        void Bad(string key,Action<JsonNode> edit)=>Test(See(value:Change(edit)) is
            {Root:"FirstBatchOverlap",SeatWindow:"Invalid",EnterMs:null,LeaveMs:null},key);
        Bad("falseFlag",j=>j["DiagnosticSeatWindow"]!["DiagnosticOnly"]=false);
        Bad("textFlag",j=>j["DiagnosticSeatWindow"]!["DiagnosticOnly"]="true");
        Bad("missingSeat",j=>j["DiagnosticSeatWindow"]!["FinishedUtcTicks"]!.AsArray().RemoveAt(3));
        Bad("overlap",j=>j["DiagnosticSeatWindow"]!["EnteredUtcTicks"]![2]=Tick(-35438).Ticks);
        Bad("tieWithinSeat",j=>j["DiagnosticSeatWindow"]!["FinishedUtcTicks"]![1]=Tick(-121713).Ticks);
        Bad("wrongSeat",j=>j["Seats"]![1]!["Simulation"]!["Seat"]=2);
        Bad("offClock",j=>j["Seats"]![1]!["Simulation"]!["Frame"]=74);
        Bad("badCost",j=>j["DiagnosticSampleCost"]!["Offsets"]![1]![4]=-1);
        Bad("payloadEarly",j=>j["DiagnosticPayloadWindow"]!["BeforePayload"]=251281);
        Bad("payloadMissing",j=>j["DiagnosticPayloadWindow"]=null);
        Bad("repeat",j=>j["DiagnosticPayloadWindow"]!["Repeat"]=true);
        Test(See(value:Change(j=>j["Turn"]=52)).Root=="Inconclusive" &&
            See(value:Change(j=>j["Frame"]=75)).Root=="Inconclusive" &&
            See(value:Change(j=>j["Load"]="")).Root=="Inconclusive" &&
            See(value:Change(j=>j["Revision"]=1)).Root=="Inconclusive","sourceBinding");

        var trial=new Trial(new TransitControl([],[]));
        Test(trial.RegisterSample(sample),"registered");
        for(int i=0;i<3;i++)Test(!trial.ReferenceFor(51,1,74,at,i==0?"SeatObservation":"another",
            out var bound) && !bound.Known(),"stillRefused"+i);
        Test(!trial.ReferenceFor(51,1,74,Tick(-207165),"early",out _) &&
            trial.ReferenceFor(51,1,74,Tick(45257),"onTime",out _),"otherClasses");
        int oldChecks=trial.checks.Count,oldTimings=trial.timings.Count;
        string old=JsonSerializer.Serialize(trial.ClockBoundaries());
        var report=JsonSerializer.SerializeToElement(trial.SingleSamplingOverlaps());
        Test(report.List("Rows").ToArray() is [var one] && one.I("Calls")==3 && one.I("Seat")==1 &&
            one.S("SeatWindow")=="AfterSeat" && one.P("LeaveMs").D()==-3.5437m,"grouped");
        Test(report.B("DiagnosticOnly") && report.I("NewDirectCredit")==0 && report.I("NewReceiptCredit")==0 &&
            trial.timings.Count==oldTimings && trial.checks.Count==oldChecks &&
            old==JsonSerializer.Serialize(trial.ClockBoundaries()),"noScoreOrLegacyChange");
        string output=report.GetRawText();
        Test(!new[]{"synthetic-","Captured","AfterPayload","Simulation","2032-","FinishedUtcTicks","another"}
            .Any(s=>output.Contains(s,StringComparison.Ordinal)),"privateFieldsAbsent");
        Test(!trial.ReferenceFor(51,1,74,Tick(-1),"nearby",out _) &&
            !trial.ReferenceFor(51,2,74,at,"otherSeat",out _) &&
            JsonSerializer.SerializeToElement(trial.SingleSamplingOverlaps()).List("Rows").Count()==3,"separateViews");
    }
}
