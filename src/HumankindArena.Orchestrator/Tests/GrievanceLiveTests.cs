using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunGrievanceLiveTests(Action<string, Action> Run)
    {
        RunVisibleMoneyReceipts(Run);
        RunGrievanceChoices314Tests(Run);
        Run("SR37 filed territory and participation requests report only the requested term",()=>{
            for(int i=0;i<30;i++){
                var a=FieldView(2);var b=FieldView(2);
                foreach(var v in new[]{a,b}){
                    var m=v.Meta;m.EmpireIndex=2;m.IsAlive=true;m.LoadId="l";m.GameId="g";m.Turn=148;m.WorldSeed=null;
                    m.SandboxFrame=v==a?168:171;m.SeatObservationSequence=v==a?42:44;
                    m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(m.SandboxFrame);m.BridgeVersion=ArenaRelease.Current;
                    v.UnavailableSections.Clear();v.Diplomacy=new(){GrievanceViewerEmpireIndex=2,Grievances=[],Demands=[]};
                }
                var g=new GrievanceDto{Index=4,TurnCreated=145,GrievanceType="UnderMyInfluence",TargetGainType="Territory",
                    TargetTerritoryIndex=39,LinkedDemandIndex=1,OffenderEmpireIndex=0,AggrievedEmpireIndex=2,Status="Active",
                    Renounced=false,OverridedByDemand=false,IsCurrentlyValid=true};
                var d=new DemandDto{Index=1,TurnCreated=148,InitiatorEmpireIndex=2,TargetEmpireIndex=0,Status="Valid",
                    TargetTerritoryIndex=39,GrievanceCount=1,TargetGainType="Territory",GrievanceType="UnderMyInfluence"};
                b.Diplomacy.Grievances.Add(g);b.Diplomacy.Demands.Add(d);
                if(i is 1 or 2 or 3){
                    d.GrievanceType=g.GrievanceType="NotJoiningWar";d.TargetGainType=g.TargetGainType="DiplomaticAction";
                    g.TargetTerritoryIndex=d.TargetTerritoryIndex=-1;
                }
                switch(i){
                    case 2:d.TargetTerritoryIndex=g.TargetTerritoryIndex=30;break;
                    case 3:g.TargetGainParamName="Other";break;
                    case 4:g.Status="Renounced";break;
                    case 5:g.OverridedByDemand=true;break;
                    case 6:g.TargetTerritoryIndex=40;break;
                    case 7:d.TargetEmpireIndex=3;break;
                    case 8:d.InitiatorEmpireIndex=0;break;
                    case 9:d.Status="Invalid";break;
                    case 10:d.GrievanceCount=2;break;
                    case 11:d.MoneyValueExact=1;break;
                    case 12:d.ConversionGain=0;break;
                    case 13:d.TargetGainParamName="Stored";break;
                    case 14:d.TurnCreated=147;break;
                    case 15:g.IsCurrentlyValid=null;break;
                    case 16:g.LinkedDemandIndex=0;break;
                    case 17:b.Diplomacy.Demands.Add(d);break;
                    case 18:a.Diplomacy.Demands.Add(d);break;
                    case 19:b.Diplomacy.Grievances.Add(g);break;
                    case 20:b.Meta.Turn++;break;
                    case 21:b.Meta.LoadId="other";break;
                    case 22:b.Meta.CapturedAtUtc=a.Meta.CapturedAtUtc;break;
                    case 23:a.Meta.SeatObservationSequence=null;break;
                    case 24:b.UnavailableSections.Add("Diplomacy");break;
                    case 25:b.Meta.WorldSeed=1;break;
                    case 26:d.GrievanceType=g.GrievanceType="Other";break;
                    case 27:a.Diplomacy.GrievanceViewerEmpireIndex=3;break;
                    case 28:g.TargetTerritoryIndex=d.TargetTerritoryIndex=-1;break;
                    case 29:b.Meta.SandboxFrame=a.Meta.SandboxFrame;break;
                }
                string text=SimulationOrderToolHandler.FiledRequestDetail(g,d,a,b);
                Assert(i==0?text==" Requested territory 39. No transfer or acceptance is confirmed.":
                    i==1?text==" Requested diplomatic action for NotJoiningWar. Acceptance and participation remain unconfirmed.":
                    text=="","demand detail "+i);
            }
        });
        static EmpireCompleteHumanView Snapshot(int viewer)
        {
            int peer = (viewer + 1) % 4;
            var v = Batch2BaseView(viewer);
            v.Meta.GameId = "grievance-live";
            v.Meta.KnownFameStandings = new() { new() { EmpireIndex = peer, EmpireName = "Partner", IsAlive = true } };
            v.Diplomacy.GrievanceViewerEmpireIndex = viewer;
            v.Diplomacy.MajorRelations = new()
            {
                new()
                {
                    OtherEmpireIndex = peer, OtherEmpireName = "Partner", OtherIsAlive = true, OtherEraIndex = 1,
                    DiplomaticState = "Peace", GrievanceOpportunities =
                    {
                        new() { Action = "CreateDemand", GrievanceIndex = 8, TurnObserved = 10,
                            GrievanceType = "BorderFriction", FailureFlags = "OwnerHasDemand", NumberOfUsableGrievances = 0 },
                        new() { Action = "RenounceGrievance", GrievanceIndex = 8, TurnObserved = 10,
                            GrievanceType = "BorderFriction", IsAvailable = true, FailureFlags = "None",
                            HasMoralPreview = true, MoralGain = -1, OtherMoralGain = 0,
                            LeveragePointGain = 4, NumberOfUsableGrievances = 1 }
                    }
                }
            };
            v.Diplomacy.Grievances = new()
            {
                new() { AggrievedEmpireIndex = viewer, OffenderEmpireIndex = peer, Index = 8,
                    TurnCreated = 10, Status = "Active", GrievanceType = "BorderFriction", RemainingTurns = 3 }
            };
            return v;
        }

        static GameActionCommandDto Command(int viewer, string action) => new()
        {
            ActionType = "grievance_action",
            Parameters = new() { ["otherEmpireIndex"] = ((viewer + 1) % 4).ToString(), ["action"] = action, ["grievanceIndex"] = "8" }
        };

        static EmpireCompleteHumanView BatchFrame(int viewer,int frame=5)
        {
            var v=Snapshot(viewer);
            v.Meta.BridgeVersion="0.6.17";v.Meta.LoadId="grievance-batch";v.Meta.Turn=20;
            v.Meta.SandboxFrame=frame;v.Meta.IsAlive=true;v.Meta.IsReady=false;
            var link=v.Diplomacy.MajorRelations.Single();
            link.IsAtWar=false;
            link.GrievanceOpportunities.Clear();
            v.Diplomacy.Grievances.Clear();v.Diplomacy.Demands.Clear();
            foreach(int index in new[]{8,13})
            {
                v.Diplomacy.Grievances.Add(new(){AggrievedEmpireIndex=viewer,OffenderEmpireIndex=link.OtherEmpireIndex,
                    TurnCreated=10,Index=index,GrievanceType="BorderFriction",Status="Active",Renounced=false,OverridedByDemand=false});
                foreach(string action in new[]{"CreateDemand","RenounceGrievance"})
                    link.GrievanceOpportunities.Add(new(){Action=action,GrievanceIndex=index,GrievanceType="BorderFriction",
                        TurnObserved=10,IsAvailable=true,FailureFlags="None",NumberOfUsableGrievances=2,BatchAvailable=true});
            }
            return v;
        }
        static GameActionCommandDto? BatchChoice(EmpireCompleteHumanView v,string action="demand_all",string ids="8,13",
            string? extra=null)
        {
            var args=new Dictionary<string,string>{{"empireId",((v.Meta.EmpireIndex+1)%4).ToString()},
                {"action",action},{"grievanceIds",ids}};
            if(extra!=null)args[extra]="8";
            return SimulationOrderToolHandler.TranslateToBridgeCommand("batch","grievance",args,v).Cmd;
        }

        Run("Grievance batch is one current embassy action with the full ordered list on each seat",()=>
        {
            for(int seat=0;seat<4;seat++)
            {
                var v=BatchFrame(seat);
                var cmd=BatchChoice(v)!;
                var peer=v.Diplomacy.MajorRelations.Single();
                string Panel()=>EnginePanelInspector.InspectPanel(v,"diplomacy",peer.OtherEmpireIndex.ToString());
                Assert(Panel().Contains("grievanceIds=\"8,13\"") && cmd.ActionType=="grievance_action_batch" &&
                    cmd.Parameters.Count==4 && cmd.Parameters["action"]=="CreateDemand" &&
                    cmd.Parameters["grievanceIndices"]=="8,13" && cmd.Parameters["review"].Length==64 &&
                    SimulationOrderToolHandler.ValidateAgainstLiveState(cmd,v)==null &&
                    BatchChoice(v,"renounce_all")?.Parameters["action"]=="RenounceGrievance","Lost the selected batch.");
                foreach(var ids in new[]{"","8","13","8,8","8,99","13,8","8,13,","8, 13","8,13,89"})
                    Assert(BatchChoice(v,ids:ids)==null,"Partial, expanded or reordered selection accepted.");
                Assert(BatchChoice(v,extra:"grievanceId")==null && BatchChoice(v,extra:"targetEntityGuid")==null &&
                    BatchChoice(v,"demand")==null && BatchChoice(v,"renounce")==null,"Mixed selectors accepted.");
                var old=v.Diplomacy.Grievances[0];
                old.MoneyValueExact=13;
                Assert(SimulationOrderToolHandler.ValidateAgainstLiveState(cmd,v)!=null,"Changed public terms accepted.");
                old.MoneyValueExact=null;
                peer.GrievanceOpportunities[0].NumberOfUsableGrievances=1;
                Assert(BatchChoice(v)==null && BatchChoice(v,"renounce_all")!=null,"One action changed the sibling count.");
                peer.GrievanceOpportunities[0].NumberOfUsableGrievances=2;
                peer.GrievanceOpportunities[0].BatchAvailable=null;
                Assert(BatchChoice(v)==null,"Unknown native batch permission accepted.");
                peer.GrievanceOpportunities[0].BatchAvailable=true;
                old.AggrievedEmpireIndex=peer.OtherEmpireIndex;
                Assert(BatchChoice(v)==null && !Panel().Contains("grievanceIds="),"Wrong holder exposed a batch.");
                old.AggrievedEmpireIndex=seat;
                v.Diplomacy.GrievanceViewerEmpireIndex=peer.OtherEmpireIndex;
                Assert(BatchChoice(v)==null,"Foreign pool authorized.");
                v.Diplomacy.GrievanceViewerEmpireIndex=seat;
                v.Meta.IsReady=true;Assert(BatchChoice(v)==null,"End-turn seat ordered a batch.");
                v.Meta.IsReady=false;peer.IsAtWar=true;Assert(BatchChoice(v)==null,"Wartime order escaped.");
                peer.IsAtWar=false;v.Diplomacy.Grievances.Add(old);
                Assert(BatchChoice(v)==null,"Duplicate identity accepted.");
            }
        });

        Run("Grievance batch receipts require each selected disposition and the exact native ticket",()=>
        {
            foreach(bool create in new[]{false,true})
            {
                var a=BatchFrame(3);var z=BatchFrame(3,6);
                var cmd=BatchChoice(a,create?"demand_all":"renounce_all")!;
                var ticket=new GameActionResultDto{Succeeded=true,ActionId=cmd.ActionId,ActionType=cmd.ActionType,
                    OrderType="OrderExecuteGrievanceActionBatch",OrderResponse="Valid",PostOrderResponse="Valid"};
                bool Confirmed()=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(3,cmd,ticket,a,z).Outcome==OrderOutcomeKind.Applied;
                foreach(var g in z.Diplomacy.Grievances)
                {
                    Assert(!Confirmed(),"An unprocessed or partial batch was credited.");
                    if(create)
                    {
                        g.LinkedDemandIndex=g.Index+20;
                        z.Diplomacy.Demands.Add(new(){InitiatorEmpireIndex=3,TargetEmpireIndex=0,Index=g.LinkedDemandIndex,
                            GrievanceType=g.GrievanceType,GrievanceCount=1,Status="Valid",TurnCreated=z.Meta.Turn});
                    }
                    else {g.Renounced=true;g.Status="Renounced";}
                }
                Assert(Confirmed(),"All selected outcomes should confirm.");
                ticket.IsTimeout=true;Assert(!Confirmed(),"A timeout was credited.");ticket.IsTimeout=false;
                ticket.OrderType="OrderExecuteGrievanceAction";Assert(!Confirmed(),"A single action confirmed a batch.");
                ticket.OrderType="OrderExecuteGrievanceActionBatch";
                z.Meta.SandboxFrame=5;Assert(!Confirmed(),"A stale frame confirmed.");z.Meta.SandboxFrame=6;
                if(create)
                {
                    z.Diplomacy.Demands[0].TargetEmpireIndex=1;Assert(!Confirmed(),"A different recipient passed.");
                    z.Diplomacy.Demands[0].TargetEmpireIndex=0;
                    z.Diplomacy.Grievances[0].OverridedByDemand=true;Assert(!Confirmed(),"Superseded row confirmed.");
                    z.Diplomacy.Grievances[0].OverridedByDemand=false;
                }
                z.Diplomacy.Grievances.RemoveAt(0);Assert(!Confirmed(),"A missing row was credited.");
            }
        });

        Run("19 T356 one accepted batch creates distinct valid and invalid demands",()=>
        {
            var a=BatchFrame(3);var z=BatchFrame(3,6);
            var cmd=BatchChoice(a)!;
            var ticket=new GameActionResultDto { Succeeded=true,ActionId=cmd.ActionId,ActionType=cmd.ActionType,
                OrderType="OrderExecuteGrievanceActionBatch",OrderResponse="Valid",PostOrderResponse="Valid" };
            for (int i=0;i<2;i++)
            {
                var g=z.Diplomacy.Grievances[i];g.LinkedDemandIndex=i;
                z.Diplomacy.Demands.Add(new(){InitiatorEmpireIndex=3,TargetEmpireIndex=0,Index=i,GrievanceType=g.GrievanceType,
                    GrievanceCount=1,Status=i==0?"Valid":"Invalid",TurnCreated=z.Meta.Turn,
                    ConversionGainExact=i==1?1920m:null});
            }
            (OrderOutcomeKind Outcome,string Feedback) Read()=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(3,cmd,ticket,a,z);
            var r=Read();
            Assert(r.Outcome==OrderOutcomeKind.Applied && r.Feedback.Contains("Demand#0 created, validity=Valid") &&
                r.Feedback.Contains("Demand#1 created, validity=Invalid, conversion quote=1920"),"Validity was confused with existence.");
            var terms=z.Diplomacy.Demands;
            terms[1].Status="Unknown";Assert(Read().Outcome==OrderOutcomeKind.PendingOrUnverified,"Unknown term.");
            terms[1].Status="Invalid";terms.Add(terms[1]);Assert(Read().Outcome==OrderOutcomeKind.PendingOrUnverified,"Duplicate identity.");
            terms.RemoveAt(2);a.Diplomacy.Demands.Add(terms[0]);Assert(Read().Outcome==OrderOutcomeKind.PendingOrUnverified,"Reused term.");
            a.Diplomacy.Demands.Clear();terms[1].GrievanceType="Other";
            Assert(Read().Outcome==OrderOutcomeKind.PendingOrUnverified,"Unrelated term.");
            var step=new PreparationOrder{Seat=3,Tool="grievance",Args=new()
                {["action"]="demand_all",["empireId"]="0",["grievanceIds"]="8,13"}};
            Assert(step.IsValid(4,20) && !step.IsValid(4),"Selection must be limited to the held branch.");
            step.Args["grievanceIds"]="8,8";Assert(!step.IsValid(4,20),"Repeated selection.");
        });

        Run("T273 demand creation links the exact bilateral term even when its index differs from the grievance",()=>
        {
            var a=Snapshot(3);var z=Snapshot(3);
            a.Meta.BridgeVersion=z.Meta.BridgeVersion="0.6.17";
            a.Meta.Turn=z.Meta.Turn=273;a.Meta.SandboxFrame=6;z.Meta.SandboxFrame=8;
            var claim=z.Diplomacy.Grievances.Single();
            claim.Status="Demanded";
            claim.LinkedDemandIndex=1;
            var term=new DemandDto{Index=1,InitiatorEmpireIndex=3,TargetEmpireIndex=0,GrievanceCount=1,Status="Valid",
                GrievanceType=claim.GrievanceType,TurnCreated=273};
            z.Diplomacy.Demands.Add(term);
            var cmd=Command(3,"CreateDemand");
            bool Applied()=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(3,cmd,
                new(){Succeeded=true,OrderResponse="Valid"},a,z).Outcome==OrderOutcomeKind.Applied;
            Assert(Applied(),"Linked active demand not verified.");
            claim.Status="Active";
            var actual=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(3,cmd,
                new(){Succeeded=true,OrderResponse="Valid"},a,z);
            Assert(actual.Outcome==OrderOutcomeKind.Applied && actual.Feedback.Contains("linked demand `-1 -> 1`") &&
                actual.Feedback.Contains("1 linked, 0 renounced") && !actual.Feedback.Contains("Active -> Active"),
                "Native active grievances with a newly assigned demand were described as unchanged or inactive.");
            term.Index=8;Assert(!Applied(),"Matched by grievance slot.");
            term.Index=1;term.TargetEmpireIndex=2;Assert(!Applied(),"Other embassy matched.");
            term.TargetEmpireIndex=0;claim.Status="Superseded";Assert(!Applied(),"Superseded demand confirmed.");
            claim.Status="Demanded";a.Diplomacy.Demands.Add(term);Assert(!Applied(),"Old demand was reused.");
        });

        Run("Grievance preview is per action and viewer, with signed war support, LP gain and free cost", () =>
        {
            for (int viewer = 0; viewer < 4; viewer++)
            {
                var view = Snapshot(viewer);
                string Panel() => EnginePanelInspector.InspectPanel(view, "diplomacy", null);
                string panel = Panel();
                Assert(panel.Contains("mine=-1 theirs=0") && panel.Contains("LP gain=4") &&
                       panel.Contains("Cost=0 (free)") && !panel.Contains("Cost=unknown") &&
                       panel.Contains("WarSupport=unknown") &&
                       panel.Contains("Usable=0") && panel.Contains("Usable=1"), "Signed or missing previews confused.");
                var option = view.Diplomacy.MajorRelations[0].GrievanceOpportunities[1];
                option.MoralGain = 7;
                option.OtherMoralGain = -3;
                Assert(Panel().Contains("mine=+7 theirs=-3"), "Stale preview.");
                Assert(SimulationOrderToolHandler.ValidateAgainstLiveState(Command(viewer, "CreateDemand"), view)
                           ?.Contains("OwnerHasDemand") == true &&
                       SimulationOrderToolHandler.ValidateAgainstLiveState(Command(viewer, "RenounceGrievance"), view) == null,
                       "A blocked grievance action hid its available sibling, or its blocker was ignored.");
                option.TurnObserved--;
                Assert(!Panel().Contains("LP gain=4") &&
                       !ActionAvailabilityEvaluator.EvaluateToolAvailability("grievance", view).Item1,
                       "Stale opportunity on a reused grievance index.");
            }
        });

        Run("Missing contact, foreign pool and lost grievance rows never expose terms or confirm the order", () =>
        {
            foreach (var change in new Action<EmpireCompleteHumanView>[]
            {
                v => v.Meta.KnownFameStandings.Clear(),
                v => v.Diplomacy.MajorRelations.Clear(),
                v => v.Diplomacy.GrievanceViewerEmpireIndex = 2,
                v => v.Diplomacy.MajorRelations[0].OtherIsAlive = false
            })
            {
                var before = Snapshot(1);
                var after = Snapshot(1);
                change(after);
                string panel = EnginePanelInspector.InspectPanel(after, "diplomacy", null);
                Assert(!panel.Contains("BorderFriction") && !panel.Contains("LP gain=4") &&
                       !ActionAvailabilityEvaluator.EvaluateToolAvailability("grievance", after).Item1,
                       "Lost contact left a stale grievance visible.");
                after.Diplomacy.Grievances.Clear();
                var outcome = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,
                    Command(1, "RenounceGrievance"), new() { Succeeded = true, OrderResponse = "Valid" }, before, after);
                Assert(outcome.Outcome == OrderOutcomeKind.PendingOrUnverified, "Loss of contact incorrectly confirmed the order.");
            }
        });
    }
}
