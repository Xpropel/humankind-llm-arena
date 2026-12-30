using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static InternationalVoteStateDto CongressExample()=>new() {
        SnapshotKnown=true,ViewerEmpireIndex=1,IsCrisisVoteUnlocked=true,IsCivicVoteUnlocked=true,
        IsIdeologicalConsensusUnlocked=true,ActiveCivicVoteIndex=7,AnyActiveCivicVote=true,
        ActiveCivicVote=new(){CivicName="CivicX",SessionLeaderEmpireIndex=2,TurnBegin=126,TurnEnd=130,State="Active",MyBallotKnown=true},
        ActiveCrisisVotesCount=1,
        ActiveCrisisVotes=[new(){DeclaratorEmpireIndex=2,TargetedEmpireIndex=1,PoolAllocationIndex=0,
            TurnBegin=125,TurnEnd=132,State="Active",MyBallotKnown=true}],
        IdeologicalConsensuses=[new(){DefinitionName="Axis",ConsensusIndex=4,MyContributionCount=1}],
        Options=[
            new(){ViewerEmpireIndex=1,Action="VoteForCivicChoiceIndex",Definition="CivicX",Choice=0,ChoiceName="First",Flags="None"},
            new(){ViewerEmpireIndex=1,Action="VoteForCivicChoiceIndex",Definition="CivicX",Choice=2,ChoiceName="Third",Flags="None"},
            new(){ViewerEmpireIndex=1,Action="SideWithCrisisTargeted",CrisisId=0,Flags="None"},
            new(){ViewerEmpireIndex=1,Action="SideWithCrisisDeclarator",CrisisId=0,Flags="NotEnoughSway"},
            new(){ViewerEmpireIndex=1,Action="BribeForCivicVote",Definition="CivicX",EmpireIndex=2,LeveragePerAction=2.75f,CanBuy=2,Purchased=3,Flags="None"},
            new(){ViewerEmpireIndex=1,Action="ContributeToIdeologicalConsensus",Definition="Axis",Choice=4,Flags="None",Influence=143.5f}
        ]};

    private static void RunCongressTests(Action<string,Action> Run)
    {
        static EmpireCompleteHumanView View(bool later=false)
        {
            var v=FieldView();
            v.Diplomacy.InternationalCongress=CongressExample();
            if (later)v.Meta.SandboxFrame++;
            return v;
        }
        static GameActionCommandDto? Act(EmpireCompleteHumanView v,string op,params string[] data)
        {
            var args=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase){{"op",op}};
            for(int i=0;i<data.Length;i+=2)args.Add(data[i],data[i+1]);
            return SimulationOrderToolHandler.TranslateToBridgeCommand("congress","congress_action",args,v).Cmd;
        }
        static bool Verified(EmpireCompleteHumanView b,EmpireCompleteHumanView a,GameActionCommandDto cmd,string order="OrderInternationalAction")=>
            SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,
                new(){OrderResponse="Valid",OrderType=order,Succeeded=true},b,a).Outcome==OrderOutcomeKind.Applied;
        RunCongress19Tests(Run);
        Run("Audit19 Congress accepts anonymous public totals and rejects private or cross-side identities",()=>
        {
            var v=View();var ic=v.Diplomacy.InternationalCongress;
            var civic=ic.ActiveCivicVote;
            bool Valid()=>CongressRules.Scoped(v.Meta,ic) && VoteBinding.ScopedIdentities(v.Meta,ic);
            civic.ChoiceTallies=[new(){ChoiceIndex=0,VoterCount=2,KnownVoterEmpireIndices=[2],TotalSwayExact=15}];
            civic.KnownBallots=[new(){EmpireIndex=2,ChoiceIndex=0,SwayContributionExact=7}];
            Assert(Valid(),"Public aggregate with anonymous vote rejected.");
            civic.ChoiceTallies[0].KnownVoterEmpireIndices.Add(3);civic.KnownBallots.Add(new(){EmpireIndex=3,ChoiceIndex=0});
            Assert(!Valid(),"Unmet voter included in both duplicate representations.");
            civic.ChoiceTallies[0].KnownVoterEmpireIndices.RemoveAt(1);
            Assert(!Valid(),"Unmet voter included in detailed ballot only.");
            civic.KnownBallots.RemoveAt(1);civic.KnownBallots[0].ChoiceIndex=2;
            Assert(!Valid(),"Vote contradicts the public tally.");
            civic.KnownBallots[0].ChoiceIndex=0;
            var crisis=ic.ActiveCrisisVotes[0];
            crisis.SideTallies=[new(){ChoiceIndex=0,VoterCount=1}];Assert(!Valid(),"Unrelated crisis side.");
            crisis.SideTallies[0].ChoiceIndex=2;Assert(Valid(),"Anonymous crisis voter rejected.");
            crisis.WinnerEmpireIndex=2;crisis.LoserEmpireIndex=1;Assert(!Valid(),"Active vote result exposed.");
            crisis.State="EndedByAllEmpireVotes";crisis.IsWaitingForResult=true;Assert(Valid(),"Real outcome hidden.");
            crisis.WinnerEmpireIndex=3;Assert(!Valid(),"Foreign winner disclosed.");
        });
        Run("Audit19 Only a live named signer can receive an exact diplomatic transfer",()=>
        {
            var v=View();
            var offer=new DiplomaticPropositionDto {Category="Military",Status="Proposed",
                InitiatorEmpireIndex=2,SignerEmpireIndex=1,TurnProposed=v.Meta.Turn,BribeExact=22.25m};
            var relation=new MajorDiplomaticRelationDto {OtherEmpireIndex=2,PendingAgreementProposition=offer};
            decimal? Quote(string key="SignAgreement")=>EmbassyBinding.SigningTransfer(v.Meta,relation,key);
            Assert(!Quote().HasValue && !Quote("DeclareSurpriseWar").HasValue &&
                !Quote("CounterAgreement").HasValue,"A future counter or an absent charge became an immediate bill.");
            offer.Status="Countered";Assert(Quote()==22.25m,"Observed counter lost.");
            offer.BribeExact=0;Assert(Quote()==0,"True zero lost.");
            offer.BribeExact=null;offer.Bribe=15;Assert(!Quote().HasValue,"Float upgraded to an exact quote.");
            offer.BribeExact=30;offer.TurnProposed++;Assert(!Quote().HasValue,"Future proposal accepted.");
            offer.TurnProposed--;offer.SignerEmpireIndex=2;Assert(!Quote().HasValue,"Wrong payer.");
            var treaty=new PendingTreatyPropositionDto {TreatyType="Alliance",PropositionStatus="Countered",
                InitiatorEmpireIndex=1,SignerEmpireIndex=1,TurnProposed=v.Meta.Turn,BribeExact=200};
            relation.PendingTreatyPropositions=[treaty];
            Assert(Quote("SignTreaty")==200,"A returned counter can have the original proposer as signer.");
            relation.PendingTreatyPropositions.Add(treaty);Assert(!Quote("SignTreaty").HasValue,"Duplicate treaty.");
        });
        Run("Congress uses this seat's actual choice indices, active vote and matching receipt",()=>
        {
            var b=View();var a=View(true);
            var cmd=Act(b,"vote_civic","choice","2");
            Assert(cmd!=null && Act(b,"vote_civic","choice","1")==null,"Inferred a binary choice.");
            a.Diplomacy.InternationalCongress.ActiveCivicVote.MyChoiceIndex=0;
            Assert(!Verified(b,a,cmd!),"Different vote credited.");
            a.Diplomacy.InternationalCongress.ActiveCivicVote.MyChoiceIndex=2;
            Assert(Verified(b,a,cmd!) && !Verified(b,a,cmd!,"OrderStartCivicVote"),"Wrong ticket.");
            a.Diplomacy.InternationalCongress.ActiveCivicVote.TurnBegin--;
            Assert(!Verified(b,a,cmd!),"Credited a reused slot.");
            b.Diplomacy.InternationalCongress.ActiveCivicVote.MyBallotKnown=false;
            Assert(Act(b,"vote_civic","choice","0")==null,"Unknown read as unvoted.");
        });
        Run("Crisis slots and sides must be open and known to this player",()=>
        {
            var b=View();var a=View(true);
            Assert(Act(b,"vote_crisis","crisisId","0","side","declarator")==null &&
                Act(b,"vote_crisis","crisisId","1","side","targeted")==null,"Blocked or invented slot.");
            var c=Act(b,"vote_crisis","crisisId","0","side","targeted")!;
            var r=a.Diplomacy.InternationalCongress.ActiveCrisisVotes[0];
            r.MySidedEmpireIndex=2;
            Assert(!Verified(b,a,c),"Wrong side.");
            r.MySidedEmpireIndex=1;
            Assert(Verified(b,a,c),"Exact side discarded.");
            r.DeclaratorEmpireIndex=0;
            Assert(!CongressRules.Scoped(a.Meta,a.Diplomacy.InternationalCongress) && !Verified(b,a,c),"Unknown participant leaked.");
        });
        Run("Congress bribes bind the exact payment quantity, price and purchase counter before voting",()=>
        {
            var b=View();var a=View(true);
            Assert(Act(b,"bribe_civic","empireId","2")==null && Act(b,"bribe_civic","empireId","2","bribeCount","3")==null,
                "Paid without explicit authority.");
            var c=Act(b,"bribe_civic","empireId","2","bribeCount","2")!;
            var x=a.Diplomacy.InternationalCongress;
            x.Options[4].Purchased=4;
            Assert(!Verified(b,a,c),"Wrong quantity.");
            x.Options[4].Purchased=5;
            Assert(Verified(b,a,c),"Wrong counter.");
            b.Diplomacy.InternationalCongress.Options[4].LeveragePerAction=17;
            Assert(!Verified(b,a,c),"Quote changed.");
            b.Diplomacy.InternationalCongress.ActiveCivicVote.MyChoiceIndex=2;
            Assert(Act(b,"bribe_civic","empireId","2","bribeCount","1")==null,"Already voted.");
        });
        Run("Global consensus movement cannot be credited to this player",()=>
        {
            var b=View();var a=View(true);
            var c=Act(b,"contribute_consensus","choice","4")!;
            var axis=a.Diplomacy.InternationalCongress.IdeologicalConsensuses[0];
            axis.GlobalConsensus++;axis.ContributionCount++;
            Assert(!Verified(b,a,c),"Another seat contributed.");
            axis.MyContributionCount++;
            Assert(Verified(b,a,c),"Real contribution missing.");
            var x=b.Diplomacy.InternationalCongress;
            x.Options[5].Influence=null;
            Assert(Act(b,"contribute_consensus","choice","4")==null,"Unknown price as zero.");
        });
        Run("Congress cannot read another player's proposal list or order metadata",()=>
        {
            var v=View();var x=v.Diplomacy.InternationalCongress;
            x.Options[0].ViewerEmpireIndex=2;
            Assert(!CongressRules.Scoped(v.Meta,x) && Act(v,"vote_civic","choice","2")==null,"Foreign offer.");
            x.Options[0].ViewerEmpireIndex=1;
            x.NextSessionLeaderEmpireIndex=2;x.NumberOfProposableCivics=2;
            Assert(!CongressRules.Scoped(v.Meta,x),"Foreign proposal count.");
            x.NumberOfProposableCivics=0;x.ViewerEmpireIndex=0;
            Assert(!CongressRules.Scoped(v.Meta,x),"Foreign ballot.");
        });
        Run("Starting a civic requires the current leader, actual session and named proposal",()=>
        {
            var b=View();var a=View(true);var x=b.Diplomacy.InternationalCongress;
            x.ActiveCivicVote=null;x.ActiveCivicVoteIndex=-1;x.AnyActiveCivicVote=false;
            x.Options=[new(){Action="start_civic_vote",Definition="CivicX",ViewerEmpireIndex=1,Flags="None"}];
            x.NextSessionTurnBegin=128;x.NextSessionLeaderEmpireIndex=1;
            Assert(Act(b,"start_civic_vote","civic","CivicX")==null,"Started too soon.");
            x.NextSessionTurnBegin=127;
            var cmd=Act(b,"start_civic_vote","civic","CivicX")!;
            var c=a.Diplomacy.InternationalCongress.ActiveCivicVote;
            c.TurnBegin=127;
            Assert(!Verified(b,a,cmd,"OrderStartCivicVote"),"Different session leader.");
            c.SessionLeaderEmpireIndex=1;
            Assert(Verified(b,a,cmd,"OrderStartCivicVote"),"Same vote not recognized.");
        });
    }
}
