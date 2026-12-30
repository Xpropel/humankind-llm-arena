using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunProposalNameChecks(Action<string,Action> run)
    {
        const string outgoing="ProposeEconomicalAgreement";
        EmpireCompleteHumanView V(int viewer,int frame,bool offer)
        {
            var v=FieldView(viewer);var m=v.Meta;
            m.GameId="g";m.LoadId="l";m.EmpireIndex=viewer;m.Turn=7;m.SandboxFrame=frame;m.IsAlive=true;
            m.NumberOfMajorEmpires=4;m.KnownFameStandings=[new(){EmpireIndex=2},new(){EmpireIndex=3}];
            m.BridgeVersion=ArenaRelease.Current;v.UnavailableSections.Clear();
            DiplomaticPropositionDto Party()=>new(){Category="Economical",InitiatorEmpireIndex=2,SignerEmpireIndex=3,
                TurnProposed=7,Status="Proposed",BribeExact=6.856M,Bribe=6.856F};
            v.Diplomacy.MajorRelations=[new(){OtherEmpireIndex=5-viewer,IsFullyKnown=true,OtherIsAlive=true,
                DiplomaticState="Peace",ActiveAgreements="'NonAggression, ForbidNewTrade, ClosedBorder, ShareCapitalPosition'",
                CurrentLevels=new(){Military="NonAggression",Cultural="ClosedBorder",Economical="ForbidNewTrade",Information="ShareCapitalPosition"},
                NextLevels=new(){Economical="LuxuryTrade"},MaximumLevels=new(){Economical="AllResourceTrade",Military="NonAggression",
                    Cultural="OpenBorder",Information="ShareMaps"},
                PendingAgreementProposition=offer?Party():null,
                Conflict=new(){ViewerEmpireIndex=viewer,PartnerEmpireIndex=5-viewer,EffectiveState="Peace",Agreement=offer?Party():null},
                AvailableActions=[new(){Action=viewer==3?"SignAgreement":outgoing,CanAfford=true,IsAvailable=true,DestinationState="Peace",
                    FailureFlags="None",DestinationAgreements="'NonAggression, LuxuryTrade, ClosedBorder, ShareCapitalPosition'"}]}];
            return v;
        }
        MajorDiplomaticRelationDto Peer(EmpireCompleteHumanView v)=>v.Diplomacy.MajorRelations[0];
        run("SR37 economic proposal separates active, offered, and maximum levels in mandatory replies",()=>{
            var signer=V(3,1287,true);
            var item=MandatoryDecisionService.EvaluateAll(signer).Single(x=>x.Category=="DiplomaticProposal" && x.DiplomaticPeer==2);
            Assert(item.IsHardEngineLock && item.ShortPromptLine==item.DetailedGatePrompt &&
                item.ShortPromptLine.Contains("If signed Economical:LuxuryTrade.") &&
                item.ShortPromptLine.Contains("choiceName=\"LuxuryTrade\"") && !item.ShortPromptLine.Contains("AllResourceTrade"),
                "Missing or substituted agreement.");
            var r=Peer(signer);var ids=PendingAgreementLevel.ActiveReferences(signer,r);
            Assert(ids.Contains("`Economical:ForbidNewTrade`") && ids.Contains("`Military:NonAggression`") &&
                !ids.Contains("AllResourceTrade") && !ids.Contains("LuxuryTrade"),"Active lookup uses pending or maximum.");
            r.Conflict.EffectiveState="War";
            Assert(PendingAgreementLevel.Read(signer,r)==null && PendingAgreementLevel.ActiveReferences(signer,r)=="","Inconsistent conflict state.");
            r.Conflict.EffectiveState="Peace";
            r.ActiveAgreements="'NonAggression, LuxuryTrade, ClosedBorder, ShareCapitalPosition'";
            Assert(PendingAgreementLevel.ActiveReferences(signer,r)=="" &&
                !MandatoryDecisionService.EvaluateAll(signer).Single(x=>x.Category=="DiplomaticProposal" && x.DiplomaticPeer==2)
                    .ShortPromptLine.Contains("If signed"),"Conflicting active levels.");
        });
        run("SR37 economic proposal sender needs the exact four-track preview and the same pending offer",()=>{
            var prior=V(2,1284,false);
            string Text(EmpireCompleteHumanView v)=>PendingAgreementLevel.SentTerms(prior,v,3,outgoing);
            Assert(Text(V(2,1287,true))==" Active Economical level ForbidNewTrade. Proposed level LuxuryTrade awaits acceptance.",
                "Unexpected sender status.");
            foreach(var action in new Action<EmpireCompleteHumanView>[]{
                v=>v.Meta.SandboxFrame=1284,v=>v.Meta.LoadId="x",v=>v.Meta.GameId="x",v=>v.Meta.EmpireIndex=3,
                v=>Peer(v).Conflict.EffectiveState="War",v=>Peer(v).Conflict.Agreement.TurnRefused=7,
                v=>Peer(v).OtherIsAlive=false,v=>Peer(v).IsFullyKnown=false,v=>Peer(v).Conflict.Agreement.Status="Countered",
                v=>Peer(v).NextLevels.Economical="AllResourceTrade",v=>Peer(v).PendingAgreementProposition=null,
                v=>Peer(v).CurrentLevels.Cultural="OpenBorder",v=>v.Diplomacy.MajorRelations.Add(Peer(v))})
            {var later=V(2,1287,true);action(later);Assert(Text(later)=="","Unbound sender offer.");}
            Peer(prior).AvailableActions[0].DestinationAgreements="'NonAggression, AllResourceTrade, ClosedBorder, ShareCapitalPosition'";
            Assert(Text(V(2,1287,true))=="","Treaty assumed without matching destination.");
        });
    }
}
