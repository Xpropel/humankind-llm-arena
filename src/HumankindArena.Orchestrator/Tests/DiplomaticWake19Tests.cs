using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunDiplomaticWake19Tests(Action<string,Action> run)
    {
        static EmpireCompleteHumanView View(int me,int peer)
        {
            var v=FieldView(me);v.Meta.BridgeVersion="0.6.19";v.Meta.IsAlive=true;
            v.Meta.KnownFameStandings=[new(){EmpireIndex=peer,IsAlive=true}];
            v.Diplomacy.MajorRelations=[new(){OtherEmpireIndex=peer,IsFullyKnown=true,OtherIsAlive=true,
                DiplomaticState="Peace",IsAtWar=false,AvailableActions=new[]{"AcceptGift","RefuseGift","AcceptDemands",
                    "RefuseDemands","IgnoreAgreement","SignAgreement","WithdrawDemands","DeclareFormalWar"}.Select(action=>
                    new DiplomaticActionOptionDto{Action=action,IsAvailable=true,CanAfford=true,FailureFlags="None"}).ToList()}];
            return v;
        }
        static string Wake(EmpireCompleteHumanView v)=>MandatoryDecisionService.BuildSameTurnWakeUpSignature(v);
        static Dictionary<string,string> Reply(string action,int peer)=>new(){{"empireId",peer.ToString()},{"action",action}};
        static bool Allows(EmpireCompleteHumanView v,string action,int peer)=>
            PlayerReplyScope.Allows(TurnToolCatalog.AllSpecs["diplomacy"],Reply(action,peer),v);
        run("Audit19 A woken recipient may accept or refuse only its own current gift from a living known sender",()=>{
            for(int seat=0;seat<4;seat++)
            {
                int sender=(seat+1)%4;
                var v=View(seat,sender);var r=v.Diplomacy.MajorRelations.Single();
                var offer=new GiftPropositionDto{InitiatorEmpireIndex=sender,OtherEmpireIndex=seat,IsInitiator=false,
                    ProposedAtTurn=127,Status="Proposed",MoneyExact=25,MoneyCurrent=25,InfluenceExact=0,InfluenceCurrent=0,
                    Review=new string('C',64)};
                v.Diplomacy.PendingGifts=[offer];
                var items=MandatoryDecisionService.EvaluateSameTurnWakeUpItems(v);
                var gift=items.Single(x=>x.Category=="DiplomaticGift");
                var spec=TurnToolCatalog.AllSpecs["diplomacy"];
                bool Receive(string action)=>Allows(v,action,sender);
                Assert(gift.DiplomaticPeer==sender && gift.ReferenceId==$"E{sender}->E{seat}@T127" &&
                    Receive("AcceptGift") && Receive("RefuseGift") && !Receive("DeclareFormalWar") &&
                    !Receive("OpenGift") && !Allows(v,"AcceptGift",(sender+1)%4) &&
                    PlayerReplyScope.Filter(TurnToolCatalog.EvaluateDynamicPalette(v,new HashSet<string>()),v)
                        .ActiveToolNames.Contains("diplomacy"),"Receipt label blocked a valid reply or authorized an unrelated operation.");
                var injected=Reply("AcceptGift",sender);injected["amount"]="26";
                Assert(!PlayerReplyScope.Allows(spec,injected,v),"An edit was accepted in place of an answer.");
                string sig=Wake(v);
                string? Command()=>SimulationOrderToolHandler.TranslateToBridgeCommand("accept","diplomacy",
                    Reply("AcceptGift",sender),v).Cmd?.Parameters.GetValueOrDefault("review");
                string? reviewed=Command();
                Assert(reviewed?.Length==64 && !sig.Contains(offer.Review) && !sig.Contains(reviewed) &&
                    !MandatoryDecisionService.BuildSameTurnWakeUpBanner(127,1,items).Contains(offer.Review),
                    "Private proof exposed or accepted reply missed.");
                v.Meta.SandboxFrame++;v.Economy.MoneyStockExact=500;
                Assert(Wake(v)==sig,"Frame or unrelated income caused another wake.");
                offer.MoneyExact=26;
                Assert(!Receive("AcceptGift") && Command()==null,"Inconsistent amount could be accepted.");
                offer.MoneyCurrent=26;
                Assert(Wake(v)!=sig && Command()!=reviewed,"Changed amount reused an earlier review.");
                string second=Wake(v);offer.Review=new string('E',64);
                Assert(Wake(v)!=second,"Another real submission at the same price was suppressed.");
                r.AvailableActions[0].CanAfford=false;
                Assert(!Receive("AcceptGift") && Receive("RefuseGift"),"Disabled button allowed or legal refusal removed.");
                offer.OtherEmpireIndex=(seat+2)%4;
                Assert(!Receive("AcceptGift") && !Receive("RefuseGift"),"Another recipient was authorized.");
                offer.OtherEmpireIndex=seat;r.OtherIsAlive=false;
                Assert(!Receive("RefuseGift"),"Eliminated sender retained a live settlement.");
            }
        });
        run("Audit19 The mandatory response signature follows the active proposal and enforced terms, never unrelated offers",()=>{
            var v=View(1,2);var r=v.Diplomacy.MajorRelations.Single();
            r.PendingAgreementProposition=new(){Category="Economical",InitiatorEmpireIndex=1,SignerEmpireIndex=1,
                Status="Countered",TurnProposed=127,Bribe=32768,BribeExact=32768m};
            string one=Wake(v);
            Assert(Allows(v,"SignAgreement",2) && !Allows(v,"SignTreaty",2),"An intended signature was redirected.");
            r.PendingAgreementProposition.BribeExact=32768.001m;
            Assert(Wake(v)!=one,"A different exact amount with the same float did not wake the signer.");
            one=Wake(v);r.PendingAgreementProposition.Category="Cultural";
            Assert(Wake(v)!=one,"Agreement category was ignored.");
            r.PendingAgreementProposition=null;
            v.Meta.MandatoryTurnBlockers.Add(new(){Category="EnforcedDemand",ReferenceId="2"});
            var claim=new DemandDto {InitiatorEmpireIndex=2,TargetEmpireIndex=1,Status="Valid",TurnCreated=127,
                GrievanceType="Disagreement",TargetGainType="Money",MoneyValue=35,MoneyValueExact=35,GrievanceCount=1};
            Assert(DemandIdentity.Bind(v.Meta,claim,7,"private"),"Unable to bind public claim.");
            v.Diplomacy.Demands=[claim];one=Wake(v);
            Assert(Allows(v,"AcceptDemands",2) && Allows(v,"RefuseDemands",2) &&
                !Allows(v,"WithdrawDemands",2) && !Allows(v,"DeclareFormalWar",2),"Enforced response broadened.");
            claim.MoneyValue=36;claim.MoneyValueExact=36;
            Assert(Wake(v)!=one,"Another claim used a stale lock.");
            claim.IncomingReference=null;
            Assert(!Allows(v,"AcceptDemands",2),"An unbound enforced demand was answerable.");
        });
    }
}
