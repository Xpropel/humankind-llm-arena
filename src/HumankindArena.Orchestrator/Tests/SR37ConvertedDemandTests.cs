using HumankindArena.Contracts;
using HumankindArena.CliHost;
using HumankindArena.PlayerScope;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    static void RunConvertedDemandTests(Action<string,Action> run)
    {
        static void Money(EmpireCompleteHumanView v,int n){
            v.Economy.FixedPointScale=1000;
            v.Economy.MoneyStockRaw=n;
            v.Economy.MoneyStockExact=n/1000M;
            v.Economy.MoneyStock=(float)(n/1000M);
        }
        static EmpireCompleteHumanView Side(bool before)
        {
            var v=new EmpireCompleteHumanView{
                UnavailableSections=[],
                Meta=new(){
                    BridgeVersion="0.6.20",GameId="test-conversion",LoadId="test-read",
                    WorldWidth=44,WorldHeight=30,EmpireIndex=1,EmpireGuid=4,Turn=21,NumberOfMajorEmpires=4,
                    SandboxFrame=before?220:224,IsAlive=true,SeatObservationSequence=before?11:14,
                    CapturedAtUtc=DateTimeOffset.UnixEpoch.AddHours(1).AddSeconds(before?1:4),
                    KnownFameStandings=[new(){EmpireIndex=1,IsSelf=true},new(){EmpireIndex=2,IsSelf=false}]},
                Economy=new(),
                Diplomacy=new(){
                    GrievanceViewerEmpireIndex=1,Demands=[],
                    MajorRelations=[new(){OtherEmpireIndex=2,IsFullyKnown=true,OtherIsAlive=true,IsAtWar=false,
                        TurnWhenStateBegun=4,DiplomaticState="Peace",MyWarSupport=41,TheirWarSupport=33,TheirWarSupportKnown=true,
                        Conflict=new(){ViewerEmpireIndex=1,PartnerEmpireIndex=2,RelationState="Peace",EffectiveState="Peace",
                            CrisisStatus=before?"OnGoing":"None",HasStalled=before,MustAnswerEnforcedDemand=false,
                            DemandSourcesRead=true},
                        AvailableActions=[new(){Action="AcceptDemands",CanAfford=true,IsAvailable=before,DestinationState="Peace",
                            MyWarSupportGain=before?6:0,MyWarSupportGainExact=before?6:0,
                            FailureFlags=before?"None":"OtherHasNoDemand"}]}]
                }
            };
            Money(v,before?406625:356500);
            if(before)Add(v,3,50.125M);
            return v;
        }
        static void Add(EmpireCompleteHumanView v,int index,decimal quote,bool ordinary=false)
        {
            var term=new DemandDto{InitiatorEmpireIndex=2,TargetEmpireIndex=1,TurnCreated=20,
                GrievanceType="AtWarWithAlly",GrievanceCount=3,TargetTerritoryIndex=-1,
                Status=ordinary?"Valid":"Invalid",TargetGainType=ordinary?"Money":"DiplomaticAction"};
            if(ordinary){term.MoneyValueExact=quote;term.MoneyValue=(float)quote;}
            else{term.ConversionGainExact=quote;term.ConversionGain=(float)quote;}
            Assert(DemandIdentity.Bind(v.Meta,term,index,"fixture-conversion"),"Test term unavailable.");
            v.Diplomacy.Demands.Add(term);
        }
        static GameActionCommandDto Make(EmpireCompleteHumanView v)=>new(){
            ActionId="conversion",ActionType="diplomatic_action",Parameters=new(){
                ["action"]="AcceptDemands",["otherEmpireIndex"]="2",
                ["review"]=DemandBundle.Review(v.Meta,v.Diplomacy.Demands,2,"AcceptDemands")}};
        static GameActionResultDto Reply()=>new(){
            ActionId="conversion",ActionType="diplomatic_action",OrderType="OrderDiplomaticAction",Succeeded=true,
            OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1};
        static (OrderOutcomeKind Outcome,string Feedback) Check(EmpireCompleteHumanView a,EmpireCompleteHumanView b,
            GameActionCommandDto cmd,GameActionResultDto reply)=>
            SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,reply,a,b);

        run("SR37 Invalid demand shows the accepting player's conditional Money payment",()=>{
            var v=Side(true);var r=v.Diplomacy.MajorRelations.Single();
            var q=EnginePanelInspector.AcceptanceEstimate(v,2);
            Assert(q is {Terms:1,Conversion:50.125M,Money:0M,Projected:356.5M},"Conversion multiplied by grievance count.");
            var warning=EnginePanelInspector.AcceptanceWarning(v,2);
            Assert(warning.Contains("you pay 50.125 Money") && warning.Contains("406.625 → 356.5") &&
                !warning.Contains(v.Diplomacy.Demands[0].IncomingReference!),"Wrong payer or private term exposed.");
            foreach(bool compact in new[]{true,false})
                Assert(EnginePanelInspector.FormatPerEmpireDemandsLines(v,r,compact:compact).Any(x=>x.Contains(warning)),
                    "Missing conversion cost.");
            Assert(EnginePanelInspector.AcceptanceWarning(v,3)=="" &&
                EnginePanelInspector.AcceptanceEstimate(v,1)==null,"Different counterparty quoted.");
            Money(v,3125);
            Assert(EnginePanelInspector.AcceptanceWarning(v,2).Contains("debt"),"Negative projection hidden.");
        });
        run("SR37 mixed cash and conversion amounts have separate multipliers",()=>{
            var v=Side(true);
            Add(v,4,50.125M);Add(v,5,15M,true);
            Assert(EnginePanelInspector.AcceptanceEstimate(v,2) is {Terms:2,Conversion:100.25M,Money:45M,Projected:261.375M},
                "Mixed price or unit count.");
            v.Diplomacy.Demands[0].ConversionGainExact=null;
            string note=EnginePanelInspector.AcceptanceWarning(v,2);
            Assert(note.Contains("Total unknown") && !note.Contains("45"),"Partial price presented as total.");
        });
        run("SR37 confirmation binds the accepted terms, both clocks, decline in cash and cleared crisis",()=>{
            var a=Side(true);var b=Side(false);
            var r=Check(a,b,Make(a),Reply());
            Assert(r.Outcome==OrderOutcomeKind.Applied && r.Feedback.Contains("Conversion quote 50.125 Money") &&
                r.Feedback.Contains("406.625 -> 356.5") && r.Feedback.Contains("F220 -> F224") &&
                r.Feedback.Contains("preview +6"),"Missing exact settlement.");
            Add(a,7,50.125M);Money(b,306375);
            Assert(Check(a,b,Make(a),Reply()).Outcome==OrderOutcomeKind.Applied,"Two identical per-term quotes.");
        });
        run("SR37 conversion declines stale, ambiguous or unsafe evidence",()=>{
            for(int i=0;i<36;i++){
                var a=Side(true);var b=Side(false);var cmd=Make(a);var ticket=Reply();
                var row=a.Diplomacy.Demands[0];var rel=b.Diplomacy.MajorRelations[0];
                switch(i){
                    case 0:b.Meta.LoadId="changed";break;
                    case 1:b.Meta.SandboxFrame=a.Meta.SandboxFrame;break;
                    case 2:b.Meta.CapturedAtUtc=a.Meta.CapturedAtUtc;break;
                    case 3:b.Meta.SeatObservationSequence=a.Meta.SeatObservationSequence;break;
                    case 4:b.Meta.EmpireGuid++;break;
                    case 5:b.Meta.Turn++;break;
                    case 6:b.Meta.EmpireIndex=3;break;
                    case 7:b.Meta.WorldSeed=12;break;
                    case 8:b.UnavailableSections.Add("Diplomacy");break;
                    case 9:row.ConversionGainExact=50;break;
                    case 10:row.ConversionGain=float.NaN;break;
                    case 11:row.ConversionGainExact=null;break;
                    case 12:a.Economy.MoneyStockRaw++;break;
                    case 13:b.Economy.MoneyStockExact=null;break;
                    case 14:Money(b,356501);break;
                    case 15:Money(b,406625);break;
                    case 16:b.Diplomacy.Demands.Add(row);break;
                    case 17:rel.Conflict!.CrisisStatus="OnGoing";break;
                    case 18:rel.Conflict!.DemandSourcesRead=false;break;
                    case 19:rel.IsAtWar=true;break;
                    case 20:rel.AvailableActions.Clear();break;
                    case 21:cmd.Parameters["review"]="changed";break;
                    case 22:ticket.IsTimeout=true;break;
                    case 23:ticket.PostOrderResponseValue=0;break;
                    case 24:ticket.ActionId="cross";break;
                    case 25:ticket.OrderResponse="Invalid";break;
                    case 26:ticket.PostOrderResponse="Invalid";break;
                    case 27:ticket.Succeeded=false;break;
                    case 28:row.IncomingReference=null;break;
                    case 29:row.GrievanceCount=0;break;
                    case 30:rel.Conflict!.HasStalled=true;break;
                    case 31:b.Meta.WorldWidth++;break;
                    case 32:b.Economy.FixedPointScale=0;break;
                    case 33:a.Diplomacy.Demands.Add(row);break;
                    case 34:ticket.FailureCode="Rejected";break;
                    case 35:rel.OtherIsAlive=false;break;
                }
                Assert(Check(a,b,cmd,ticket).Outcome!=OrderOutcomeKind.Applied,"Invalid evidence accepted "+i);
            }
        });
    }
}
