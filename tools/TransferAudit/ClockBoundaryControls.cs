using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void ClockBoundaryControls(Action<bool,string> verify)
    {
        void Test(bool ok,string key)=>verify(ok,"clockBoundary."+key);
        var origin=new DateTimeOffset(2031,1,1,0,0,0,TimeSpan.Zero);
        DateTimeOffset At(long tick)=>origin.AddTicks(tick);
        J Row(int rev,long start){
            var users=Enumerable.Range(0,4).Select(i=>new{Seat=i,
                Simulation=new{Seat=i,Frame=20,TestValue=rev,Aftermath=new[]{new{State="None"}}}});
            var windows=new{Schema=1,DiagnosticOnly=true,
                EnteredUtcTicks=Enumerable.Range(0,4).Select(i=>At(start+10+30*i).Ticks),
                FinishedUtcTicks=Enumerable.Range(0,4).Select(i=>At(start+30+30*i).Ticks)};
            var offsets=Enumerable.Range(0,4).Select(i=>Enumerable.Range(0,8).Select(j=>30*i+j));
            return JsonSerializer.SerializeToElement(new{Version=1,DetailSchema=3,TimingReadback=1,Process=3,Token="scope",
                Game="test-game",Load="test-load",Turn=5,Frame=19,Revision=rev,Tiles=64,One=1000,Seats=users,
                BeganUtc=At(start),Utc=At(start+160),DiagnosticSeatWindow=windows,
                DiagnosticSampleCost=new{Schema=1,Frequency=10000000,End=145,Offsets=offsets},
                DiagnosticPayloadWindow=new{Schema=1,BeforePayload=110,AfterPayload=130,AfterDedupe=131,Repeat=rev>0}});
        }
        var zero=Row(0,100);var one=Row(1,500);
        J Change(Action<JsonNode> edit){
            var j=JsonNode.Parse(one.GetRawText())!;edit(j);return Parse(j.ToJsonString());
        }
        ClockEdge See(int time,int seat=1,J last=default)=>ClockBoundary([zero,last.Known()?last:one],5,seat,19,At(time),1);
        Test(See(535) is {Root:"LaterRevisionOverlap",SeatWindow:"BeforeSeat",Revision:1,
            PriorEndMs:-0.0275m,BeginMs:-0.0035m,EndMs:0.0125m,EnterMs:0.0005m,LeaveMs:0.0025m},"wholeFirst");
        Test(See(535,0).SeatWindow=="AfterSeat","sameBatchOtherSeat");
        Test(See(99).Root=="BeforeFirstBatch","futureOnly");
        Test(See(100).Root=="FirstBatchOverlap","firstStart");
        Test(See(500).Root=="LaterRevisionOverlap","secondStart");
        Test(See(540).SeatWindow=="SeatBoundary" && See(560).SeatWindow=="SeatBoundary","seatTies");
        Test(See(541).SeatWindow=="InsideSeat" && See(559).SeatWindow=="InsideSeat","oneTickInside");
        Test(See(561).SeatWindow=="AfterSeat" && See(539).SeatWindow=="BeforeSeat","oneTickOutside");
        Test(See(260).Root=="Inconclusive" && See(499).Root=="Inconclusive" && See(660).Root=="Inconclusive","rootAcceptedElsewhere");
        Test(RevisionFor([zero,one],At(499))==0 && RevisionFor([zero,one],At(500))==-1 &&
            RevisionFor([zero,one],At(659))==-1 && RevisionFor([zero,one],At(660))==1,"wholeCutoff");
        void Bad(string name,Action<JsonNode> edit)=>Test(See(535,last:Change(edit)).SeatWindow=="Invalid",name);
        Bad("missingSeat",j=>j["DiagnosticSeatWindow"]!["FinishedUtcTicks"]!.AsArray().RemoveAt(3));
        Bad("overlapSeats",j=>j["DiagnosticSeatWindow"]!["EnteredUtcTicks"]![1]=At(529).Ticks);
        Bad("wrongSeat",j=>j["Seats"]![1]!["Simulation"]!["Seat"]=2);
        Bad("wrongNativeFrame",j=>j["Seats"]![1]!["Simulation"]!["Frame"]=19);
        Bad("earlierThanBatch",j=>j["DiagnosticSeatWindow"]!["EnteredUtcTicks"]![0]=At(499).Ticks);
        Bad("laterThanBatch",j=>j["DiagnosticSeatWindow"]!["FinishedUtcTicks"]![3]=At(661).Ticks);
        Bad("invertedSeat",j=>j["DiagnosticSeatWindow"]!["FinishedUtcTicks"]![1]=At(539).Ticks);
        Bad("zeroSeatDuration",j=>j["DiagnosticSeatWindow"]!["FinishedUtcTicks"]![1]=At(540).Ticks);
        Bad("encodedString",j=>j["DiagnosticSeatWindow"]!["EnteredUtcTicks"]![1]="123");
        Bad("repeatMissing",j=>j["DiagnosticPayloadWindow"]!["Repeat"]=false);
        Bad("brokenOffsets",j=>j["DiagnosticSampleCost"]!["Offsets"]![1]![3]=-1);
        Bad("invertedOrder",j=>{
            var a=j["DiagnosticSeatWindow"]!["EnteredUtcTicks"]!;var b=j["DiagnosticSeatWindow"]!["FinishedUtcTicks"]!;
            a[0]=At(540).Ticks;b[0]=At(560).Ticks;a[1]=At(510).Ticks;b[1]=At(530).Ticks;
        });
        Test(See(535,last:Change(j=>j["DiagnosticSeatWindow"]=null)) is
            {Root:"LaterRevisionOverlap",SeatWindow:"Unavailable",LeaveMs:null},"legacy");
        Test(See(535,last:Change(j=>j["Load"]="reloaded")).Root=="Inconclusive","laterLoad");
        Test(See(535,last:Change(j=>j["Token"]="new")).Root=="Inconclusive","differentRun");
        Test(See(535,last:Change(j=>j["Revision"]=2)).Root=="Inconclusive","missingRevision");
        Test(See(535,last:Change(j=>j["BeganUtc"]=At(250))).Root=="Inconclusive","rootOverlap");
        var trial=new Trial(new TransitControl([],[]));
        Test(trial.RegisterSample(zero) && trial.RegisterSample(one),"validRevisionGroup");
        for(int j=0;j<4;j++)Test(!trial.ReferenceAt(5,1,19,At(535),j==0?"SeatObservation":"view_panel",
            out var selected,out var basis) && !selected.Known() && basis=="Ambiguous","noFallback"+j);
        int count=trial.checks.Count;
        var output=JsonSerializer.SerializeToElement(trial.ClockBoundaries());
        Test(output.List("Rows").ToArray() is [var unique] && unique.I("Calls")==4 &&
            unique.S("Root")=="LaterRevisionOverlap" && unique.S("SeatWindow")=="BeforeSeat","oneWindow");
        Test(trial.checks.Count==count && trial.timings.Count==4 && trial.checks.All(k=>k.Status=="Ambiguous") &&
            output.I("NewDirectCredit")==0 && output.I("NewReceiptCredit")==0 && output.B("DiagnosticOnly"),"scoresUntouched");
        Test(!output.GetRawText().Contains("test-load") && !output.GetRawText().Contains("Aftermath"),"noSnapshot");
    }
}
