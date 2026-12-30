using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunAirMission19Tests(Action<string,Action> Run)
    {
        static PreparationOrder Step()=>new(){Seat=1,Tool="air_command",Args=new(){
            {"op","air_strike"},{"squadronId","700"},{"units","71,72"},{"x","2"},{"y","0"}}};
        static EmpireCompleteHumanView View(int frame=332,bool flying=false)
        {
            var v=FieldView();
            v.Meta.IsAlive=true;v.Meta.BridgeVersion=ArenaRelease.Current;v.Meta.SandboxFrame=frame;
            v.Diplomacy.MajorRelations.Add(new(){OtherEmpireIndex=2,IsAtWar=true});
            var s=v.Military.OwnSquadrons[0];
            s.SquadronState=flying?"OnMission":"Idle";s.IsLockedByAirStrike=flying;
            if(flying)foreach(var u in s.Units)u.Operations.FlightState="OnMission";
            return v;
        }
        static void Add(EmpireCompleteHumanView v,char token)
        {
            var id=new string(token,64);
            v.Military.ReportAcknowledgements.Add(new(){Action="ack_bombardment",Phase="AirStrike",TileIndex=2,
                OwnParticipationVerified=true,Viewer=1,Turn=v.Meta.Turn,ReportId=id});
            v.Military.OwnStrikeReports.Add(new(){Viewer=1,AsInitiator=true,Action="AirStrike",OwnFormation=700,
                TileIndex=2,OwnUnitIds=[72,71],SourceReportId=id});
        }
        static GameActionResultDto Ticket()=>new(){ActionId="held",ActionType="air_strike",OrderType="OrderCreateAirStrike",
            Succeeded=true,OrderResponse="Valid",PostOrderResponse="Valid"};
        static GameActionCommandDto Order(EmpireCompleteHumanView v)
        {
            var step=Step();
            var (err,cmd)=SimulationOrderToolHandler.TranslateToBridgeCommand("held",step.Tool,step.Args,v);
            Assert(cmd?.ActionType=="air_strike",err??"Wrong translation.");
            return cmd!;
        }

        Run("Held air mission accepts only a hash-pinned branch and a fresh native preview for the selected opponents",()=>
        {
            var step=Step();
            Assert(step.IsValid(4,127) && !step.IsValid(4),"Wrong handoff.");
            foreach(var (key,change) in new[]{("op","patrol"),("units","71,71"),("squadronId","0"),("x","-1"),("units","")})
            {
                var bad=Step();bad.Args[key]=change;
                Assert(!bad.IsValid(4,127),"Invalid air input.");
            }
            var plan=new ScenarioPlan{AtHandoff=[step]};
            bool Pinned()
            {
                try {PreparationOrder.ValidateAirSteps(plan);return true;}
                catch(InvalidDataException){return false;}
            }
            Assert(!Pinned(),"Unpinned branch.");
            plan.SourceFile="trial.ctr";plan.SourceSha256=new string('A',64);
            Assert(Pinned(),"Pinned branch rejected.");
            plan.AtHandoff.Add(Step());Assert(!Pinned(),"Double use of a formation.");
            var v=View();var current=View(335);
            var q=step.AirPreview(v)!;
            var answer=new StrikeAnswer{Selection=q,SandboxFrame=334,Preview=new(){Available=true,IsValid=true,
                CenterTileIndex=2,AttackerEmpireIndex=1,AttackerInvolvedUnitCount=2,DamageActionType="AirStrike",
                FailureFlags="None",FailureMasks=[new(){EnumType="ArmyActionFailureFlags_Part1",MaskHex="0x0",Names=[]},
                    new(){EnumType="ArmyActionFailureFlags_Part2",MaskHex="0x0",Names=[]}],
                Results=[new(){TileIndex=2,EmpireIndex=2,TargetEntityType="Army",EntityGuid=500}]}};
            bool Valid()=>step.AirApproved(v,current,q,answer);
            Assert(Valid(),"Missed an exact visible target.");
            answer.SandboxFrame=338;Assert(!Valid(),"Future preview.");
            answer.SandboxFrame=334;answer.Preview.AttackerInvolvedUnitCount=1;Assert(!Valid(),"Contributor mismatch.");
            answer.Preview.AttackerInvolvedUnitCount=2;current.Diplomacy.MajorRelations[0].IsAtWar=false;
            Assert(!Valid(),"Third party or peace.");
            current.Diplomacy.MajorRelations[0].IsAtWar=true;current.Map.ExploredHexTiles[2].VisibilityState="ExploredFogged";
            Assert(!Valid(),"Lost sight.");
            current.Map.ExploredHexTiles[2].VisibilityState="LiveVisible";current.Military.OwnSquadrons[0].Units[0].UnitGuid=75;
            Assert(!Valid(),"Reassigned unit.");
        });

        Run("Busy aircraft alone remain unverified and one published matching intermediate report survives return",()=>
        {
            var v=View();var busy=View(333,true);var eventFrame=View(334,true);var back=View(335);
            var cmd=Order(v);var ticket=Ticket();
            var pending=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,ticket,v,busy);
            Assert(pending.Outcome==OrderOutcomeKind.PendingOrUnverified &&
                pending.Feedback.Contains("Do not resubmit automatically"),pending.Feedback);
            Add(eventFrame,'A');
            int calls=0;
            var latest=SimulationOrderToolHandler.ReadAirMissionAsync(v,busy,cmd,ticket,700,
                (_,_)=>Task.FromResult(++calls==1?eventFrame:back),CancellationToken.None).GetAwaiter().GetResult();
            Assert(calls==2 && latest==back && latest.Military.OwnStrikeReports.Count==0 &&
                ticket.ObservedAirReport?.ObservedAtFrame==334,"Replaced the current panel or lost the intermediate report.");
            ticket.OutcomeKind=OrderOutcomeKind.Applied;
            bool Valid()=>Step().SameAirMission(v,"held",new(true,"",[(cmd,ticket)],latest));
            Assert(Valid(),"Missing mission receipt.");
            ticket.ObservedAirReport!.SquadronGuid=701;Assert(!Valid(),"Another formation.");
            ticket.ObservedAirReport.SquadronGuid=700;ticket.ObservedAirReport.ActionId="other";Assert(!Valid(),"Different order.");
            ticket.ObservedAirReport.ActionId="held";ticket.ObservedAirReport.LoadId="different";Assert(!Valid(),"Replay.");
        });

        Run("Air report refresh permits a lagging first frame and rejects competing published reports",()=>
        {
            var v=View();var first=View();var flying=View(333,true);var final=View(334);
            Add(flying,'A');Add(final,'B');
            var cmd=Order(v);var t=Ticket();
            int calls=0;
            var latest=SimulationOrderToolHandler.ReadAirMissionAsync(v,first,cmd,t,700,
                (_,_)=>Task.FromResult(++calls==1?flying:final),CancellationToken.None).GetAwaiter().GetResult();
            Assert(calls==2 && latest==final && t.ObservedAirReport==null,"Accepted one of two competing reports.");
            Add(final,'A');
            latest=SimulationOrderToolHandler.ReadAirMissionAsync(v,flying,cmd,t,700,
                (_,_)=>Task.FromResult(final),CancellationToken.None).GetAwaiter().GetResult();
            Assert(latest==final && t.ObservedAirReport==null,"A second matching result did not invalidate the earlier receipt.");
            var stale=View(335);stale.Meta.LoadId="new-load";
            try
            {
                SimulationOrderToolHandler.ReadAirMissionAsync(v,flying,cmd,t,700,
                    (_,_)=>Task.FromResult(stale),CancellationToken.None).GetAwaiter().GetResult();
                throw new Exception("Cross-load refresh.");
            }
            catch (InvalidDataException) { Assert(t.ObservedAirReport==null,"A stale sample left a receipt."); }
        });

        Run("A previous or unbound notification cannot verify a mission even when its roster and cell match",()=>
        {
            var v=View();var w=View(333,true);Add(w,'A');
            var cmd=Order(v);var t=Ticket();
            bool Applied()=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,t,v,w).Outcome==OrderOutcomeKind.Applied;
            Assert(Applied(),"Matching final report.");
            t.PostOrderResponse="Invalid";Assert(!Applied(),"Rejected native order.");
            t.PostOrderResponse="Valid";t.ActionId="other";Assert(!Applied(),"Another ticket.");
            t.ActionId="held";var ack=w.Military.ReportAcknowledgements.Single();
            ack.TileIndex=1;Assert(!Applied(),"Different target.");
            ack.TileIndex=2;ack.Viewer=2;Assert(!Applied(),"Another seat.");
            ack.Viewer=1;ack.Turn--;Assert(!Applied(),"Another turn.");
            ack.Turn++;ack.Phase="Start";Assert(!Applied(),"Animation receipt.");
            ack.Phase="AirStrike";v.Military.ReportAcknowledgements.Add(ack);Assert(!Applied(),"Previously published row.");
            v.Military.ReportAcknowledgements.Clear();Add(w,'B');Assert(!Applied(),"Ambiguous new reports.");
        });
    }
}
