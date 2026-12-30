using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunCongress19Tests(Action<string,Action> run)
    {
        const string label="E1-E2-E1-T125-T132";
        static EmpireCompleteHumanView Player(bool after=false)
        {
            var v=FieldView();
            v.Meta.BridgeVersion="0.6.19";
            v.Meta.GameId="congress-game";
            v.Meta.LoadId="congress-load";
            v.Meta.Turn=127;
            if (after)v.Meta.SandboxFrame++;
            var x=v.Diplomacy.InternationalCongress=CongressExample();
            x.ActiveCivicVoteIndex=null;
            x.ActiveCrisisVotes[0].PoolAllocationIndex=null;
            foreach (var choice in x.Options.Where(a=>VoteBinding.CrisisAction(a.Action)))
            {
                choice.CrisisSelection=label;
                choice.CrisisId=null;
            }
            return v;
        }

        static GameActionCommandDto? Select(EmpireCompleteHumanView v,string id,string side="targeted",bool extra=false)
        {
            var args=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase)
                {["op"]="vote_crisis",["crisisId"]=id,["side"]=side};
            if (extra)args["crisisVoteIndex"]="1";
            return SimulationOrderToolHandler.TranslateToBridgeCommand("ballot","congress_action",args,v).Cmd;
        }

        static bool Verified(EmpireCompleteHumanView v,EmpireCompleteHumanView a,GameActionCommandDto req) =>
            SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,req,
                new(){OrderResponse="Valid",OrderType="OrderInternationalAction",Succeeded=true},v,a).Outcome==OrderOutcomeKind.Applied;

        run("Audit19 Congress maps only a unique public ballot to a seat-specific selection",()=>{
            var v=Player();
            var x=v.Diplomacy.InternationalCongress;
            var row=x.ActiveCrisisVotes[0];
            Assert(VoteBinding.Selector(v.Meta,row)==label && CongressRules.Scoped(v.Meta,x),"Current ballot rejected.");
            var current=Select(v,label);
            Assert(current!=null && current.Parameters["crisisSelection"]==label &&
                !current.Parameters.ContainsKey("crisisVoteIndex") && current.Parameters.ContainsKey("review") &&
                Select(v,"0")==null && Select(v,"E2-E2-E1-T125-T132")==null && Select(v,label,extra:true)==null &&
                Select(v,label,"declarator")==null,"A legacy ID, wrong seat, inactive button, or mixed selector was sent.");
            string panel=EnginePanelInspector.InspectPanel(v,"diplomacy",null);
            Assert(panel.Contains("crisisId="+label) && !panel.Contains("crisisId=0") &&
                !panel.Contains(current!.Parameters["review"]),"Selector missing or a review token entered the panel.");
            var after=Player(true);
            after.Diplomacy.InternationalCongress.ActiveCrisisVotes[0].MySidedEmpireIndex=1;
            Assert(Verified(v,after,current!),"A valid signed side was not confirmed.");
            after.Meta.LoadId="reloaded";
            Assert(!Verified(v,after,current!),"A replacement match confirmed a prior vote.");
            after=Player(true);
            after.Diplomacy.InternationalCongress.ActiveCrisisVotes[0].TurnEnd++;
            Assert(!Verified(v,after,current!),"Different deadline confirmed old ballot.");
            var raw=new Dictionary<string,string>{{"action","SideWithCrisisTargeted"},{"crisisVoteIndex","0"}};
            Assert(VoteBinding.Select(v.Meta,x,"vote_congress",raw,out _)==null,
                "Direct numeric slot entered current Bridge validation.");
            x.ActiveCrisisVotes.Add(row);x.ActiveCrisisVotesCount++;
            Assert(Select(v,label)==null && !CongressRules.Scoped(v.Meta,x),"Duplicate visible ballot disambiguated by slot.");
        });

        run("Audit19 Congress denies archive metadata, unbound bribes and mismatched civic sessions",()=>{
            var v=Player();
            var x=v.Diplomacy.InternationalCongress;
            x.ActiveCrisisVotes[0].PoolAllocationIndex=0;
            Assert(!CongressRules.Scoped(v.Meta,x) && Select(v,label)==null,"Archive crisis number accepted.");
            x.ActiveCrisisVotes[0].PoolAllocationIndex=null;
            x.ActiveCivicVoteIndex=7;
            Assert(!CongressRules.Scoped(v.Meta,x) && Select(v,label)==null,"Archive civic number accepted.");
            x.ActiveCivicVoteIndex=null;
            x.Options[2].CrisisId=9;
            Assert(!CongressRules.Scoped(v.Meta,x),"Archive option index accepted.");
            x.Options[2].CrisisId=null;
            x.Options[2].CrisisSelection="E1-E2-E1-T125-T130";
            Assert(!CongressRules.Scoped(v.Meta,x),"Unlinked public identifier accepted.");
            x.Options[2].CrisisSelection=label;
            var bribe=new CongressOptionDto {ViewerEmpireIndex=1,Action="BribeForCrisisVote",CrisisSelection=label,EmpireIndex=2,
                Flags="None",LeveragePerActionExact=1,LeveragePerAction=1,Purchased=1,CanBuy=2};
            x.Options.Add(bribe);
            GameActionCommandDto? Buy(string id)=>SimulationOrderToolHandler.TranslateToBridgeCommand("branched","congress_action",
                new(){["op"]="bribe_crisis",["crisisId"]=id,["empireId"]="2",["bribeCount"]="1"},v).Cmd;
            Assert(Buy("0")==null && Buy(label)?.Parameters["crisisSelection"]==label,"An unbound payment reached a ballot.");
            var civic=SimulationOrderToolHandler.TranslateToBridgeCommand("civic","congress_action",
                new(){["op"]="vote_civic",["choice"]="2"},v).Cmd;
            var a=Player(true);
            var active=a.Diplomacy.InternationalCongress.ActiveCivicVote;
            active.MyChoiceIndex=2;
            Assert(civic!=null && Verified(v,a,civic),"Known civic vote requires a global index.");
            active.CivicName="NewSession";
            Assert(!Verified(v,a,civic!),"Recycled civic session confirmed a prior order.");
        });

        run("Audit19 Congress order slots stay inside the game-thread check and the menu only reads cached DLC flags",()=>{
            var bridge=V065Code("src/HumankindLLMBridge/Orders/CongressOrders.cs");
            var mapping=V065Code("src/HumankindLLMBridge/Extractors/CongressFacts.Selections.cs");
            var facts=V065Code("src/HumankindLLMBridge/Extractors/CongressFacts.cs");
            var menu=V065Code("src/HumankindLLMBridge/SessionController.ContentReadout.cs");
            var tick=V065Code("src/HumankindLLMBridge/SessionController.cs");
            Assert(bridge.Contains("VoteBinding.Current(v.Meta)") && !bridge.Contains("order.CrisisVoteIndex=") &&
                bridge.Contains("CongressFacts.BindCurrentBallot(") && !facts.Contains("PoolAllocationIndex=i") &&
                !facts.Contains("x.ActiveCivicVoteIndex=") && mapping.Contains("crisis.PoolAllocationIndex!=slot") &&
                mapping.Contains("order.CrisisVoteIndex=slot") && mapping.Contains("ambiguous.Add(key)") &&
                mapping.Contains("pool.Frame!=intl.CrisisVoteInfos.Frame") && mapping.Contains("UniqueActiveCivic(votes,index)"),
                "Slot assignment bypassed the current relation or an ambiguous ballot.");
            Assert(tick.Contains("menuObserved && !loadingVis && !SandboxManager.IsStarted") &&
                menu.Contains("service.TryGetValue((int)pack") && menu.Contains("content.Accessibility") &&
                !new[]{".Activate(",".Deactivate(",".IsInstalled(",".IsSubscribed(",".Query","AccountId","Ticket","Token","Registry"}
                    .Any(menu.Contains),"Menu status requested a store operation, identity or mutable DLC data.");
        });
    }
}
