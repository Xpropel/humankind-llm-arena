using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;
public static partial class ArchitectureUnitTests
{
    private static void RunBattlePin20Tests(Action<string,Action> Run)
    {
        string key=new string('C',64);
        EmpireCompleteHumanView Sample(int seat=1,bool done=false)
        {
            var v=new EmpireCompleteHumanView{Meta=new(){EmpireIndex=seat,GameId="G",LoadId="L",Turn=39,
                SandboxFrame=done?21:20,IsAlive=true,NumberOfMajorEmpires=4,BridgeVersion="0.6.20"}};
            v.EventsAndNotifications=new(){NotificationCount=1,NotificationsTruncated=false,
                UnreadableNotificationCount=0,RecentNotifications=[new(){
                    Category="BattleAftermath",DataType="BattleAftermathNotificationData",
                    ViewerEmpireIndex=seat,ObservedAtTurn=39,FirstSeenTurn=39,IsNewThisTurn=true,
                    Status=done?"Dismissed":"None",Flags=done?"None":"DeletionLock",NotificationId=121,
                    Fields=new(){{"BattleGUID","1976"},{"AttackerEmpireIndex",seat.ToString()},{"AttackerResult","Victory"}}}]};
            if(!done)v.Military.ReportAcknowledgements.Add(new(){Viewer=seat,Turn=39,
                ResultBattleGuid=1976,ReportId=key,Action=BattlePin.Action,Phase="None",OwnParticipationVerified=true});
            return v;
        }
        static TurnNotificationDto Item(EmpireCompleteHumanView v)=>v.EventsAndNotifications.RecentNotifications[0];
        GameActionCommandDto? Cmd(EmpireCompleteHumanView v,string token)=>
            SimulationOrderToolHandler.TranslateToBridgeCommand("pin","acknowledge_report",
                new(){{"reportId",token}},v).Cmd;
        GameActionResultDto Ticket()=>new(){ActionId="pin",ActionType=BattlePin.Action,OrderType="OrderChangeNotificationStatus",
            Succeeded=true,OrderResponse="Valid",PostOrderResponse="Valid"};
        OrderOutcomeKind Check(EmpireCompleteHumanView a,EmpireCompleteHumanView b,GameActionResultDto? t=null)=>
            SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(a.Meta.EmpireIndex,Cmd(a,key)!,t??Ticket(),a,b).Outcome;

        Run("A battle pin is an explicit close action on exactly one delivered report",()=>{
            for(int seat=0;seat<4;seat++)
            {
                var v=Sample(seat);var a=Cmd(v,key);
                Assert(a!=null && a.ActionType==BattlePin.Action && a.Parameters.Count==1 &&
                    a.Parameters["reportId"]==key && Cmd(v,"121")==null && Cmd(v,"1976")==null,
                    "Notification number or battle id substituted for report key.");
                Assert(PlayerMissionReports.Panel(v).Contains("Dismiss your result pin for battle 1976") &&
                    PlayerMissionReports.Panel(v).Contains(key) && !PlayerMissionReports.Panel(v).Contains("121"),"Unclear operation.");
                foreach(string forged in new[]{"notificationId","status","newStatus","battleId","empireIndex"})
                    Assert(SimulationOrderToolHandler.TranslateToBridgeCommand("attack","acknowledge_report",
                        new(){{"reportId",key},{forged,"2"}},v).Cmd==null,"Extra raw notification field accepted.");
                Assert(Check(v,Sample(seat,true))==OrderOutcomeKind.Applied,"Missed exact dismissed notification.");
            }
        });
        Run("No report pin on unknown, truncated, obsolete, cross-seat or contradictory notice",()=>{
            foreach(Action<EmpireCompleteHumanView> edit in new Action<EmpireCompleteHumanView>[]{
                v=>v.EventsAndNotifications.NotificationCount=0,v=>v.EventsAndNotifications.NotificationsTruncated=true,
                v=>v.EventsAndNotifications.UnreadableNotificationCount=null,v=>Item(v).Status="Dismissed",
                v=>Item(v).Flags="Obsolete",v=>Item(v).ViewerEmpireIndex=3,v=>Item(v).ObservedAtTurn--,
                v=>Item(v).Fields["DefenderEmpireIndex"]="1",v=>Item(v).Fields.Remove("AttackerEmpireIndex"),
                v=>Item(v).Fields["BattleGUID"]="999",v=>Item(v).Category="Other",v=>Item(v).DataType="Other",
                v=>v.Military.ReportAcknowledgements[0].TileIndex=5,v=>v.Meta.BridgeVersion="0.6.19",
                v=>{v.EventsAndNotifications.RecentNotifications.Add(Item(v));v.EventsAndNotifications.NotificationCount=2;}})
            {
                var v=Sample();edit(v);
                Assert(!PlayerMissionReports.Pending(v).Any() && Cmd(v,key)==null,"Accepted an unverified notification.");
            }
        });
        Run("Pin closure does not infer success from a disappearing report or matching title",()=>{
            var v=Sample();
            foreach(Action<EmpireCompleteHumanView> edit in new Action<EmpireCompleteHumanView>[]{
                w=>w.EventsAndNotifications.RecentNotifications.Clear(),w=>Item(w).NotificationId++,
                w=>Item(w).Status="Read",w=>Item(w).Flags="DeletionLock",w=>Item(w).FirstSeenTurn--,
                w=>Item(w).Fields["AttackerResult"]="Defeat",w=>w.Meta.SandboxFrame--,w=>w.Meta.LoadId="another",
                w=>w.Meta.EmpireIndex=3,w=>w.Meta.Turn++,w=>w.Military.ReportAcknowledgements.Add(v.Military.ReportAcknowledgements[0])})
            {
                var w=Sample(done:true);edit(w);
                Assert(Check(v,w)==OrderOutcomeKind.PendingOrUnverified,"False positive for a changed notice.");
            }
            foreach(Action<GameActionResultDto> edit in new Action<GameActionResultDto>[]{
                t=>t.ActionId="other",t=>t.ActionType="ack_bombardment",t=>t.OrderType="OrderBattleEndRound",
                t=>t.PostOrderResponse="Invalid",t=>t.OrderResponse="Invalid"})
            {
                var ticket=Ticket();edit(ticket);
                Assert(Check(v,Sample(done:true),ticket)!=OrderOutcomeKind.Applied,"Unrelated receipt.");
            }
        });
        Run("Held pin selection requires a hashed operator save and one exact current battle",()=>{
            var step=new PreparationOrder{Seat=1,Tool="acknowledge_report",Args=new(){{"reportId","battleResult:1976"}}};
            var plan=new ScenarioPlan{AtHandoff=[step],SeatCount=4,SourceFile="operator.ctr",
                SourceSha256=new string('B',64),SourceTurn=39,TargetTurn=39};
            var v=Sample();
            Assert(step.IsValid(4,39,plan) && !step.IsValid(4) && step.BoundReportInput(v)["reportId"]==key &&
                Cmd(v,"battleResult:1976")==null,"An operator-only binding became a raw player shortcut.");
            plan.Players=new();
            Assert(!step.IsValid(4,39,plan),"Pin handoff exposed to a model plan.");
            plan.Players=null;
            step.Args["reportId"]="battleResult:01976";Assert(!step.IsValid(4,39,plan),"Ambiguous spelling.");
            step.Args["reportId"]="battleResult:1976";
            bool Refused(EmpireCompleteHumanView input)
            {
                try{step.BoundReportInput(input);return false;}catch(InvalidDataException){return true;}
            }
            var lost=Sample();lost.Meta.IsAlive=false;
            var partial=Sample();partial.UnavailableSections.Add("EventsAndNotifications");
            var observer=Sample();observer.Meta.WorldSeed=52;
            Assert(Refused(Sample(2)) && Refused(Sample(1,true)) && Refused(lost) && Refused(partial) &&
                Refused(observer),"Wrong viewer, partial frame or stale pin accepted.");
            var cmd=Cmd(v,key)!;var r=Ticket();r.OutcomeKind=OrderOutcomeKind.Applied;
            var outcome=new ToolProcessOutcome(true,"",[(cmd,r)],Sample(done:true));
            Assert(step.VerifiedBattlePin(v,outcome,"pin"),"Receipt missing.");
            var journal=PlayerOrderObservation.Capture(1,39,v,outcome);
            Assert(journal?.Returned is {} after && after.GetProperty("Selections")[0].GetProperty("Status").GetString()=="Dismissed" &&
                !after.GetRawText().Contains(key) && !after.GetRawText().Contains("121"),"Unexpected private data in pin evidence.");
        });
        Run("A held retreat can only be followed by an explicit pin on the same controlled participant",()=>{
            var battle=new PreparationOrder{Seat=1,Tool="battle_command",Args=new(){{"battleId","1976"},{"action","retreat"}}};
            var pin=new PreparationOrder{Seat=1,Tool="acknowledge_report",Args=new(){{"reportId","battleResult:1976"}}};
            var plan=new ScenarioPlan{SeatCount=4,SourceFile="operator.ctr",SourceTitle="operator",SourceSha256=new string('A',64),
                SourceTurn=39,TargetTurn=39,AtHandoff=[battle,pin]};
            bool Valid(bool model=false)
            {
                try{plan.Validate();PreparationOrder.ValidateFieldChoices(plan,model);return true;}
                catch(InvalidDataException){return false;}
            }
            Assert(Valid() && !Valid(true),"Held operator-only chain.");
            pin.Seat=2;Assert(!Valid(),"Another recipient.");pin.Seat=1;
            pin.Args["reportId"]="battleResult:1977";Assert(!Valid(),"Another battle.");
            pin.Args["reportId"]="battleResult:1976";
            battle.Args["action"]="instant";Assert(!Valid(),"Instant replacement.");battle.Args["action"]="retreat";
            plan.AtHandoff=[pin,battle];Assert(!Valid(),"Wrong order.");
            plan.AtHandoff=[battle,pin,pin];Assert(!Valid(),"Repeated pin.");
            plan.AtHandoff=[pin];Assert(Valid() && !Valid(true),"Operator selection leaked into handoff.");
            var start=Sample();var waiting=Sample();waiting.EventsAndNotifications.RecentNotifications.Clear();
            waiting.EventsAndNotifications.NotificationCount=0;
            Assert(pin.WaitingForPin(start,waiting) && !pin.WaitingForPin(start,Sample()) &&
                !pin.WaitingForPin(start,Sample(1,true)),"Blind retry on stale result.");
            foreach(Action<EmpireCompleteHumanView> edit in new Action<EmpireCompleteHumanView>[]{
                x=>x.Meta.LoadId="other",x=>x.Meta.SandboxFrame--,x=>x.Meta.EmpireIndex=3,
                x=>x.Meta.BridgeVersion="0.6.19",x=>x.EventsAndNotifications.NotificationsTruncated=true})
            {
                var next=Sample();edit(next);
                bool refused=false;
                try{pin.WaitingForPin(start,next);}catch(InvalidDataException){refused=true;}
                Assert(refused,"Stale, truncated or other seat used.");
            }
        });
        Run("Only the bridge picks the native notification number and Dismissed enum for the visible battle pin",()=>{
            var body=V065Code("src/HumankindLLMBridge/Orders/BattlePinOrders.cs");
            Assert(body.Contains("Notification<BattleAftermathNotificationData>") &&
                body.Contains("NotificationStatus.Dismissed") && body.Contains("ReferenceEquals(now.Notice,selected.Notice)") &&
                body.Contains("StrictInput.Only(parameters,") &&
                V065Source("src/HumankindLLMBridge/Orders/BattlePinOrders.cs").Contains("StrictInput.Only(parameters,\"reportId\")") && !body.Contains("LocalEmpire") &&
                body.Split("PostAndWaitOrder(").Length==2 && !body.Contains("OrderBattleEndRound"),"Unscoped pin order.");
        });
    }
}
