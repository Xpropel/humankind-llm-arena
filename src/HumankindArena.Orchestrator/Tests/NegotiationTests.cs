using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static EmpireCompleteHumanView NegotiationView()
    {
        var v=FieldView();
        v.Diplomacy.MajorRelations.Add(new() {OtherEmpireIndex=2,IsAtWar=true,DiplomaticState="War",WarScoreStatus="Direct",
            MyWarSupport=48,TheirWarSupport=99,TheirWarSupportKnown=true,
            AvailableActions={new(){Action="StartToFillSurrenderProposition",IsAvailable=true,CanAfford=true}}});
        return v;
    }

    private static void RunNegotiationTests(Action<string,Action> Run)
    {
        RunSurrenderDecision286Tests(Run);
        RunDiplomacyDecision288Tests(Run);
        Run("A direct zero score, unavailable score and linked vassal war describe different observations",()=>
        {
            var v=NegotiationView();
            var r=v.Diplomacy.MajorRelations[0];
            Assert(EnginePanelInspector.CurrentWarScore(r)=="Unknown","An unread war score became 0/0.");
            r.MyCurrentWarScoreExact=0;r.TheirCurrentWarScoreExact=0;
            Assert(EnginePanelInspector.CurrentWarScore(r)=="0/0","True zero lost.");
            r.WarScoreStatus="Unavailable";r.TheirWarSupportKnown=false;
            Assert(EnginePanelInspector.CurrentWarScore(r)=="Unknown" && EnginePanelInspector.OtherSupport(r)=="Unknown",
                "Unreadable score or support defaulted to zero.");
            r.WarScoreStatus="Linked";
            Assert(EnginePanelInspector.CurrentWarScore(r)=="No separate score" &&
                !ActionAvailabilityEvaluator.EvaluateToolAvailability("surrender_terms",v).IsAvailable,"Wrong principal.");
        });
        Run("T212 both sides had positive morale when the game permitted a voluntary draft",()=>
        {
            var v=NegotiationView();
            var p=new Dictionary<string,string>{{"otherEmpireIndex","2"},{"op","propose"},{"submit","false"}};
            Assert(ActionAvailabilityEvaluator.EvaluateToolAvailability("surrender_terms",v).IsAvailable &&
                SurrenderSelection.Parse(p)?.Check(v)==null,"Hard-coded zero support threshold.");
            p["op"]="force";
            Assert(SurrenderSelection.Parse(p)?.Check(v)!=null,"Wrong principal.");
            p["op"]="propose";p["submit"]="true";
            Assert(SurrenderSelection.Parse(p)?.Check(v)!=null,"Unseen terms submitted.");
            p["submit"]="not-a-bool";
            Assert(SurrenderSelection.Parse(p)==null,"Invalid booleans accepted.");
            p["submit"]="false";p["force"]="true";
            Assert(SurrenderSelection.Parse(p)==null,"Proposal silently changed sides.");
        });
        Run("A private draft stays with the editor and accepts only the displayed non-obsolete terms",()=>
        {
            var v=NegotiationView();
            var p=new Dictionary<string,string>{{"otherEmpireIndex","2"},{"op","propose"},{"demandIndices","71"}};
            var draft=new SurrenderPropositionDto {WinnerEmpireIndex=2,LoserEmpireIndex=1,EmpireToFill=1,PoolAllocationIndex=33,Status="Draft",
                DemandTerms={new(){DemandIndex=71,IsObsolete=false},new(){DemandIndex=27,IsObsolete=true}}};
            v.Diplomacy.SurrenderPropositions.Add(draft);
            Assert(DiplomaticViewerRules.CanReadSurrender(1,2,1,1,"Draft") &&
                !DiplomaticViewerRules.CanReadSurrender(2,2,1,1,"Draft") &&
                !DiplomaticViewerRules.CanReadSurrender(3,2,1,1,"Draft"),"Draft crossed seats.");
            var choice=SurrenderSelection.Parse(p);
            Assert(choice!=null && choice.Check(v)==null && !choice.TermsMatch(draft),"Not linked.");
            string hash=SurrenderSelection.Review(draft);
            draft.DemandTerms[0].Included=true;
            Assert(choice!.TermsMatch(draft) && hash!=SurrenderSelection.Review(draft),"A change to the bill was lost.");
            foreach(string bad in new[]{"0","1","27","77","-1","71,","71,71"})
            {
                p["demandIndices"]=bad;
                var request=SurrenderSelection.Parse(p);
                Assert(request==null || request.Check(v)!=null,"Unknown, duplicate or obsolete term accepted.");
            }
            p["demandIndices"]="71";p["excludeDemandIndices"]="71";
            Assert(SurrenderSelection.Parse(p)==null,"Conflicting changes accepted.");
            p.Remove("excludeDemandIndices");p["submit"]="true";
            Assert(SurrenderSelection.Parse(p)?.Check(v)!=null,"Edits and final submission combined.");
            var mandatory=MandatoryDecisionService.EvaluateSameTurnWakeUpItems(v);
            Assert(!mandatory.Any(d=>d.Category=="SurrenderDraft") &&
                MandatoryDecisionService.EvaluateAll(v).Any(d=>d.Category=="SurrenderDraft" && d.IsAdvisoryOnly),
                "An editor for voluntary surrender must be visible without forcing a reply.");
        });
        Run("Surrender evidence is scoped to one negotiation and refuses unrelated proposition churn",()=>
        {
            var v=NegotiationView();
            var w=NegotiationView();w.Meta.SandboxFrame++;
            var cmd=new GameActionCommandDto{ActionType="configure_surrender_terms",Parameters=new(){{"op","propose"},{"otherEmpireIndex","2"}}};
            bool Ok()=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,new(){Succeeded=true},v,w).Outcome==OrderOutcomeKind.Applied;
            w.Diplomacy.SurrenderPropositions.Add(new(){WinnerEmpireIndex=3,LoserEmpireIndex=1,EmpireToFill=1,Status="Draft"});
            Assert(!Ok(),"Wrong negotiation.");
            w.Diplomacy.SurrenderPropositions[0].WinnerEmpireIndex=2;
            Assert(Ok(),"Matching draft missed.");
            w.Diplomacy.SurrenderPropositions[0].EmpireToFill=2;
            Assert(!Ok(),"Wrong editor.");
        });
    }
}
