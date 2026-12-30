using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunRefusedDemandQuoteTests(Action<string,Action> run)
    {
        const string note=" Prior AcceptDemands quote for 3 terms: 6000 Money. Treasury 612.214 → 612.214. No net debit observed. Individual charges cannot be inferred.";
        static EmpireCompleteHumanView View(bool post)
        {
            var v=FieldView(1);var m=v.Meta;
            m.GameId="fixture";m.LoadId="load";m.Turn=50;m.BridgeVersion="0.6.20";m.EmpireGuid=17;
            m.EmpireIndex=1;m.NumberOfMajorEmpires=4;m.IsReady=false;m.IsAlive=true;m.WorldSeed=null;
            m.SandboxFrame=post?637:634;m.SeatObservationSequence=post?279:277;
            m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(m.SandboxFrame);
            m.KnownFameStandings=[new(){EmpireIndex=2,IsAlive=true}];
            v.UnavailableSections.Clear();
            v.Economy.FixedPointScale=1000;v.Economy.MoneyStockRaw=612214;
            v.Economy.MoneyStock=612.214f;v.Economy.MoneyStockExact=612.214m;
            v.Diplomacy.GrievanceViewerEmpireIndex=1;
            string error=post?"DemandRefused":"None";
            v.Diplomacy.MajorRelations=[new(){OtherEmpireIndex=2,IsFullyKnown=true,OtherIsAlive=true,IsAtWar=false,
                DiplomaticState="Peace",TurnWhenStateBegun=25,MyWarSupport=85,TheirWarSupport=55,TheirWarSupportKnown=true,
                Conflict=new(){ViewerEmpireIndex=1,PartnerEmpireIndex=2,EffectiveState="Peace",DemandSourcesRead=true,
                    LastRefuserEmpireIndex=post?1:null,MustAnswerEnforcedDemand=false,HasStalled=!post,
                    CrisisStatus=post?"DemandRefused":"OnGoing"},
                ExternalTrade=new(){TradeFailureFlags="OnGoingCrisis"},
                AvailableActions=[new(){Action="RefuseDemands",IsAvailable=!post,CanAfford=true,FailureFlags=error},
                    new(){Action="AcceptDemands",IsAvailable=!post,CanAfford=true,FailureFlags=error},
                    new(){Action="StallForTime",IsAvailable=false,FailureFlags=post?"WrongTreatyStatus":"AlreadyStalling"},
                    new(){Action="ProposeMilitaryAgreement",IsAvailable=false,FailureFlags="OtherHasDemand"}]}];
            v.Diplomacy.Demands=[];
            foreach(int slot in new[]{1,2,3}){
                var term=new DemandDto{InitiatorEmpireIndex=2,TargetEmpireIndex=1,GrievanceType="UnprovokedAttack",TurnCreated=50,
                    TargetGainType="Money",GrievanceCount=1,Status="Valid",MoneyValue=2000,MoneyValueExact=2000};
                Assert(DemandIdentity.Bind(m,term,slot,"synthetic-claim"),"Fixture identity");
                v.Diplomacy.Demands.Add(term);
            }
            if(post)v.Diplomacy.Demands.Reverse();
            return v;
        }
        static GameActionCommandDto Command(EmpireCompleteHumanView a)=>new(){
            ActionId="order",ActionType="diplomatic_action",Parameters=new(){["action"]="RefuseDemands",["otherEmpireIndex"]="2",
                ["review"]=DemandBundle.Review(a.Meta,a.Diplomacy.Demands,2,"RefuseDemands")}};
        static GameActionResultDto Ticket()=>new(){ActionId="order",ActionType="diplomatic_action",Succeeded=true,
            OrderType="OrderDiplomaticAction",OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1};
        run("Money refusal preserves the published rows and labels the prior conditional quote",()=>{
            var a=View(false);var b=View(true);var cmd=Command(a);var ticket=Ticket();
            Assert(DemandBundle.Payment(a,2) is {MoneyDueOnAcceptance:6000,WouldEnterOrIncreaseDebt:true} &&
                DemandBundle.Payment(b,2)==null,"Fixture quote and button state");
            Assert(RefusedDemandNotice.Quote(1,2,cmd,ticket,a,b)==note,"Quote not reproduced");
            var result=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,ticket,a,b);
            Assert(result.Outcome==OrderOutcomeKind.Applied && result.Feedback.Contains("Retained rows") &&
                result.Feedback.EndsWith(note,StringComparison.Ordinal) && result.Feedback.IndexOf(note,StringComparison.Ordinal)==
                result.Feedback.LastIndexOf(note,StringComparison.Ordinal),"One appended quote without rewriting the refusal");
            Assert(b.Economy.MoneyStockRaw==612214 && b.Diplomacy.Demands.Count==3,"Formatting changed the view");
        });
        run("A missing or contradictory quote cannot change a confirmed response",()=>{
            var a=View(false);var b=View(true);var cmd=Command(a);var ticket=Ticket();
            b.Economy.MoneyStockRaw=612215;
            var result=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,ticket,a,b);
            Assert(result.Outcome==OrderOutcomeKind.Applied && result.Feedback.Contains("Retained rows") &&
                !result.Feedback.Contains("Prior AcceptDemands"),"Account evidence changed the verdict");
        });
        run("Quote requires the same viewer, review, receipt, retained claims, permissions and balance",()=>{
            void Reject(Action<EmpireCompleteHumanView,EmpireCompleteHumanView,GameActionCommandDto,GameActionResultDto> change){
                var a=View(false);var b=View(true);var cmd=Command(a);var ticket=Ticket();change(a,b,cmd,ticket);
                Assert(string.IsNullOrEmpty(RefusedDemandNotice.Quote(1,2,cmd,ticket,a,b)),"Unbound quote");
            }
            Reject((a,b,_,_)=>b.Meta.GameId="other");
            Reject((a,b,_,_)=>b.Meta.LoadId="other");
            Reject((a,b,_,_)=>b.Meta.EmpireIndex=2);
            Reject((a,b,_,_)=>b.Meta.SeatObservationSequence=a.Meta.SeatObservationSequence);
            Reject((a,b,_,_)=>b.Meta.CapturedAtUtc=a.Meta.CapturedAtUtc);
            Reject((a,b,_,_)=>b.UnavailableSections.Add("Diplomacy"));
            Reject((a,b,_,_)=>b.Diplomacy.MajorRelations[0].Conflict.LastRefuserEmpireIndex=2);
            Reject((a,b,_,_)=>b.Diplomacy.MajorRelations[0].AvailableActions[1].IsAvailable=true);
            Reject((a,b,_,_)=>a.Diplomacy.MajorRelations[0].AvailableActions[1].CanAfford=false);
            Reject((a,b,_,_)=>a.Diplomacy.MajorRelations[0].AvailableActions[1].IsAvailable=false);
            Reject((a,b,_,_)=>a.Diplomacy.MajorRelations[0].AvailableActions.Add(a.Diplomacy.MajorRelations[0].AvailableActions[1]));
            Reject((a,b,_,_)=>a.Diplomacy.Demands[0].ConversionGainExact=0);
            Reject((a,b,_,_)=>b.Diplomacy.Demands[0].MoneyValueExact=1999);
            Reject((a,b,_,_)=>b.Diplomacy.Demands[0].IncomingReference=b.Diplomacy.Demands[1].IncomingReference);
            Reject((a,b,_,_)=>b.Diplomacy.Demands.RemoveAt(0));
            Reject((a,b,_,_)=>b.Economy.FixedPointScale=1);
            Reject((a,b,_,_)=>a.Economy.MoneyStockExact=null);
            Reject((a,b,_,_)=>b.Economy.MoneyStock=600);
            Reject((a,b,_,_)=>{b.Economy.MoneyStockExact=600;b.Economy.MoneyStock=600;b.Economy.MoneyStockRaw=600000;});
            Reject((_,_,cmd,_)=>cmd.Parameters["action"]="StallForTime");
            Reject((_,_,cmd,_)=>cmd.Parameters["review"]=new string('A',64));
            Reject((_,_,_,r)=>r.IsTimeout=true);
            Reject((_,_,_,r)=>r.ActionId="other");
            Reject((_,_,_,r)=>r.PostOrderResponseValue=2);
        });
    }
}
