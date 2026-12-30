using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunConsulatePanel17Tests(Action<string,Action> Run)
    {
        const string vision="ShareDiplomatVision", tech="ReduceKnownTechCost";
        static EmpireCompleteHumanView View()
        {
            var v=FieldView();
            v.Diplomacy.ExpansionActive=true;
            v.Diplomacy.HasConsulate=true;
            var r=new MajorDiplomaticRelationDto{OtherEmpireIndex=2,OtherIsAlive=true,IsFullyKnown=true,
                DiplomaticState="Peace",OtherEmpireName="Partner"};
            // Deliberately even the non-button cells read None, as on other
            // agreement rows when the engine validates a single active reply.
            foreach(string agreement in new[]{vision,tech})
                foreach(string action in new[]{"Accept","Refuse","Counter","Propose","Cancel"})
                    r.ConsulateOptions.Add(new(){Viewer=1,Peer=2,Turn=v.Meta.Turn,Agreement=agreement,
                        Action=action,Flags="None"});
            r.ConsulateAgreements.Add(new(){AgreementType=tech,State="Frozen",InitiatorEmpireIndex=2,TurnActivated=92});
            v.Diplomacy.MajorRelations=[r];
            return v;
        }
        static ConsulatePropositionDto Pending() => new(){AgreementType=vision,Status="Proposed",InitiatorEmpireIndex=2,
            SignerEmpireIndex=1,TurnProposed=0,BribeExact=0};
        static Dictionary<string,string> Args(string action,string agreement=vision)=>
            new(){{"op","agreement"},{"empireId","2"},{"action",action},{"agreement",agreement}};
        static GameActionCommandDto? Submit(EmpireCompleteHumanView v,string action,string agreement=vision)=>
            SimulationOrderToolHandler.TranslateToBridgeCommand("co","consulate_action",Args(action,agreement),v).Cmd;
        static string Panel(EmpireCompleteHumanView v)=>EnginePanelInspector.InspectPanel(v,"diplomacy","2");
        static bool Required(EmpireCompleteHumanView v)=>MandatoryDecisionService.EvaluateSameTurnWakeUpItems(v)
            .Any(x=>x.Category=="ConsulateProposal");

        static EmpireCompleteHumanView WakeView()
        {
            var v=View();
            v.Meta.BridgeVersion="0.6.20";
            v.Meta.IsAlive=true;
            v.Diplomacy.MajorRelations.Single().PendingConsulateProposition=Pending();
            return v;
        }
        static string WakeKey(EmpireCompleteHumanView v)=>ReplyFrame.Describe(v)!.Signature;
        Run("R289 consulate wake reopens a pending offer when the first reply appears",()=>
        {
            var v=WakeView();
            var rows=v.Diplomacy.MajorRelations.Single().ConsulateOptions;
            var refuse=rows.Single(x=>x.Action=="Refuse" && x.Agreement==vision);
            var spec=TurnToolCatalog.AllSpecs["consulate_action"];
            rows.Clear();
            string first=WakeKey(v);
            Assert(Required(v) && Panel(v).Contains("No enabled reply confirmed") &&
                !PlayerReplyScope.Allows(spec,Args("Refuse"),v),"Empty reply matrix was treated as actionable.");
            rows.Add(refuse);
            var next=ReplyFrame.Describe(v)!;
            Assert(next.HardLock && next.HasNonBattleMandatory && !next.HasActionableBattlePhase &&
                PlayerReplyScope.Allows(spec,Args("Refuse"),v) &&
                !ArenaMatchRunner.ShouldSkipRepeatedWakeSignature(first,next.Signature,false,false,null,out bool retry) && !retry &&
                ArenaMatchRunner.MayRecheckLateInput(1,3,true,next.Signature,first,-1),
                "The same pending proposal masked its first available reply.");
        });
        Run("R289 consulate wake distinguishes Accept and Refuse at equal button counts",()=>
        {
            var v=WakeView();
            var rows=v.Diplomacy.MajorRelations.Single().ConsulateOptions;
            var accept=rows.Single(x=>x.Action=="Accept" && x.Agreement==vision);
            var refuse=rows.Single(x=>x.Action=="Refuse" && x.Agreement==vision);
            string both=WakeKey(v);
            accept.Flags="CantAfford";
            string refusal=WakeKey(v);
            accept.Flags="None";refuse.Flags="Unavailable";
            string acceptance=WakeKey(v);
            Assert(refusal!=acceptance && refusal!=both && acceptance!=both &&
                !ArenaMatchRunner.MayRecheckLateInput(3,3,true,acceptance,refusal,-1) &&
                !ArenaMatchRunner.MayRecheckLateInput(1,3,false,acceptance,refusal,-1),
                "The reply set collided or renewed an exhausted budget.");
        });
        Run("R289 consulate wake ignores reordering and other or disabled cells",()=>
        {
            var v=WakeView();
            var rows=v.Diplomacy.MajorRelations.Single().ConsulateOptions;
            string both=WakeKey(v);
            rows.Reverse();
            rows.Single(x=>x.Action=="Refuse" && x.Agreement==tech).Flags="Unavailable";
            rows.Single(x=>x.Action=="Counter" && x.Agreement==vision).Flags="Unavailable";
            v.Meta.SandboxFrame++;
            Assert(both==WakeKey(v),"An unrelated cell or frame woke an unchanged proposal.");
            var accept=rows.Single(x=>x.Action=="Accept" && x.Agreement==vision);
            accept.Flags="CantAfford";
            string first=WakeKey(v);
            accept.Flags="Unavailable";
            Assert(ArenaMatchRunner.ShouldSkipRepeatedWakeSignature(first,WakeKey(v),false,false,null,out bool retry) && !retry,
                "A disabled reason or a tactical retry renewed the same reply.");
        });
        Run("R289 consulate wake does not count malformed cells or outgoing records",()=>
        {
            var v=WakeView();
            var r=v.Diplomacy.MajorRelations.Single();
            var row=r.ConsulateOptions.Single(x=>x.Action=="Accept" && x.Agreement==vision);
            r.ConsulateOptions.Add(row);
            Assert(!Required(v),"Duplicate cell.");
            r.ConsulateOptions.Remove(row);row.Viewer=2;
            Assert(!Required(v),"Wrong viewer.");
            row.Viewer=1;row.Turn++;
            Assert(!Required(v),"Stale cell.");
            row.Turn--;var p=r.PendingConsulateProposition!;
            p.InitiatorEmpireIndex=1;p.SignerEmpireIndex=2;
            Assert(!Required(v),"Outgoing offer.");
            p.Status="Countered";p.SignerEmpireIndex=1;
            Assert(!Required(v),"Read-only counter.");
        });
        Run("R289 consulate wake preserves legacy keys and keeps proposal prices distinct",()=>
        {
            var v=WakeView();
            var r=v.Diplomacy.MajorRelations.Single();
            string first=WakeKey(v);
            r.PendingConsulateProposition!.BribeExact=2;
            Assert(Required(v) && first!=WakeKey(v),"Offer price was dropped from the mandatory signature.");
            v.Meta.BridgeVersion="0.6.18";
            string old=WakeKey(v);
            r.ConsulateOptions.Clear();
            Assert(Required(v) && old==WakeKey(v),"Legacy wake key changed.");
        });

        Run("Consulate Countered records stay readable without a button, a charge or a mandatory reply",()=>
        {
            var v=View();var r=v.Diplomacy.MajorRelations.Single();
            var p=r.PendingConsulateProposition=Pending();
            p.Status="Countered";p.InitiatorEmpireIndex=1;p.BribeExact=125.0001m;
            string panel=Panel(v);
            Assert(panel.Contains("Countered") && panel.Contains("Bribe=125.0001") && panel.Contains("Read-only") &&
                !panel.Contains("ActiveCounterFee") && !panel.Contains("consulate_action(") && !Required(v) &&
                !ConsulateChoice.Available(v) && ConsulateChoice.Scoped(v),"Countered became a reply or an assumed payment.");
            foreach(var x in r.ConsulateOptions)
                Assert(Submit(v,x.Action,x.Agreement)==null,"A non-button cell could dispatch "+x.Action);
            p.BribeExact=null;
            Assert(Panel(v).Contains("Bribe=unknown") && !Required(v) && r.ConsulateOptions.Count==10,
                "A missing amount was zeroed or the raw matrix was pruned.");
            v.Meta.BridgeVersion="0.6.16";
            Assert(!Required(v) && Submit(v,"Accept")==null && Panel(v).Contains("Read-only"),
                "An archived record gained a signing control.");
        });

        Run("Only the incoming Proposed row can be answered and disabled reply flags stay visible",()=>
        {
            var v=View();var r=v.Diplomacy.MajorRelations.Single();
            var p=r.PendingConsulateProposition=Pending();
            var accept=r.ConsulateOptions.Single(x=>x.Action=="Accept" && x.Agreement==vision);
            var sent=Submit(v,"Accept");
            Assert(Required(v) && sent?.ActionType=="consulate_agreement" &&
                sent.Parameters["action"]=="Accept" && sent.Parameters["agreement"]==vision &&
                sent.Parameters["otherEmpireIndex"]=="2" && Submit(v,"Refuse")!=null &&
                Submit(v,"Accept",tech)==null && Submit(v,"Cancel",tech)==null && Submit(v,"Counter")==null &&
                Submit(v,"Propose")==null,"Reply not bound to the native panel or T0 hidden.");
            accept.Flags="CantAfford";
            string text=Panel(v);
            var spec=TurnToolCatalog.AllSpecs["consulate_action"];
            Assert(PlayerReplyScope.Allows(spec,Args("refuse"),v) && !PlayerReplyScope.Allows(spec,Args("Accept"),v) &&
                !PlayerReplyScope.Allows(spec,Args("Counter"),v) && !PlayerReplyScope.Allows(spec,Args("Refuse",tech),v),
                "Wake-up permissions differed from the incoming agreement panel.");
            Assert(text.Contains("CantAfford") && text.Contains("\"Refuse\"") && !text.Contains("\"Accept\"") &&
                SimulationOrderToolHandler.ValidateAgainstLiveState(sent!,v)?.Contains("ConsulateUnavailable")==true,
                "A disabled reply remained selectable or lost its native reason.");
            accept.Flags="None";
            p.Status="Countered";
            Assert(ConsulateBinding.Review(v,sent!.ActionType,sent.Parameters)=="" && !Required(v),
                "A stale direct command survived a panel transition.");
            p.Status="Proposed";p.SignerEmpireIndex=2;p.InitiatorEmpireIndex=1;
            Assert(!Required(v) && Submit(v,"Refuse")==null && Submit(v,"Cancel",tech)==null &&
                Panel(v).Contains("Outbound Consulate"),"Outgoing proposition offered actions.");
            p.SignerEmpireIndex=1;
            Assert(!Required(v) && Submit(v,"Accept")==null,"Self-acceptance offered.");
            p.InitiatorEmpireIndex=2;p.TurnProposed=-1;
            Assert(Submit(v,"Accept")==null,"Cleared turn marker used as a valid agreement.");
        });

        Run("Consulate proposals bind both native influence quotes without assuming they agree",()=>
        {
            var v=View();var r=v.Diplomacy.MajorRelations.Single();
            r.ConsulatePanelProposeInfluence=0;r.ConsulateOrderProposeInfluence=8.123456m;
            var proposal=Submit(v,"Propose");
            var cancel=Submit(v,"Cancel",tech);
            string text=Panel(v);
            Assert(proposal!=null && cancel!=null && Submit(v,"Cancel")==null && Submit(v,"Propose",tech)==null &&
                text.Contains("panel quote 0, order quote 8.123456"),"A price was merged with the other or an item was misbound.");
            r.ConsulateOrderProposeInfluence=null;
            Assert(Panel(v).Contains("order quote unknown") &&
                SimulationOrderToolHandler.ValidateAgainstLiveState(proposal!,v)?.Contains("ConsulateUnavailable")==true &&
                ConsulateBinding.Review(v,cancel!.ActionType,cancel.Parameters)==cancel.Parameters["review"],
                "A changed quote was hidden or affected an unrelated cancellation.");
            r.ConsulateOrderProposeInfluence=8.123456m;
            r.ConsulatePanelProposeInfluence=null;
            Assert(ConsulateBinding.Review(v,proposal!.ActionType,proposal.Parameters)!=proposal.Parameters["review"] &&
                Submit(v,"Propose")!=null,"Missing UI quote turned into zero or vetoed a native button.");
            r.PendingConsulateProposition=Pending();
            Assert(ConsulateBinding.Review(v,cancel!.ActionType,cancel.Parameters)=="",
                "Pending selection failed to invalidate a cancellation.");
        });

        Run("Consulate agreement scope rejects duplicate, stale, partial and foreign embassy data",()=>
        {
            var v=View();var r=v.Diplomacy.MajorRelations.Single();
            var p=r.PendingConsulateProposition=Pending();
            var row=r.ConsulateOptions.Single(x=>x.Action=="Refuse" && x.Agreement==vision);
            r.ConsulateOptions.Add(row);
            Assert(!ConsulateChoice.Scoped(v) && Submit(v,"Refuse")==null,"Duplicate cell.");
            r.ConsulateOptions.Remove(row);
            row.Turn++;
            Assert(!ConsulateChoice.Scoped(v) && Submit(v,"Refuse")==null,"Stale turn.");
            row.Turn--;row.Viewer=2;
            Assert(!ConsulateChoice.Scoped(v) && Submit(v,"Refuse")==null,"Foreign viewer.");
            row.Viewer=1;r.IsFullyKnown=false;
            Assert(!ConsulateChoice.Scoped(v) && Submit(v,"Refuse")==null && !Required(v),"Partial contact.");
            r.IsFullyKnown=true;p.InitiatorEmpireIndex=3;
            Assert(!ConsulateChoice.Scoped(v) && Submit(v,"Accept")==null &&
                EnginePanelInspector.ConsulateProposalLine(v,r)=="","Unrelated proposition.");
            p.InitiatorEmpireIndex=2;
            var copy=JsonSerializer.Deserialize<EmpireCompleteHumanView>(JsonSerializer.Serialize(v))!;
            Assert(ConsulateChoice.Scoped(copy) && Submit(copy,"Refuse")!=null,"Own matrix failed round trip.");
        });

        Run("A consulate agreement cannot be sent through the generic diplomacy order or combined with another target",()=>
        {
            var v=View();var r=v.Diplomacy.MajorRelations.Single();
            var generic=new DiplomaticActionOptionDto{Action="ProposeConsulatAgreement",IsAvailable=true,CanAfford=true,FailureFlags="None"};
            r.AvailableActions.Add(generic);
            Assert(!ActionAvailabilityEvaluator.IsHumanActionableDiplomaticOption(v,r,generic),"Generic diplomacy button offered.");
            foreach(string action in new[]{"ProposeConsulatAgreement","ProposeConsulateAgreement","ProposeConsulate"})
                Assert(SimulationOrderToolHandler.TranslateToBridgeCommand("d","diplomacy",
                    new(){{"empireId","2"},{"action",action}},v).Cmd==null,"Generic order path "+action);
            var mixed=Args("Propose");
            mixed["territoryId"]="88";
            Assert(SimulationOrderToolHandler.TranslateToBridgeCommand("co","consulate_action",mixed,v).Cmd==null,
                "Extra target ignored.");
            var cmd=Submit(v,"Propose")!;
            cmd.Parameters["extra"]="1";
            Assert(ConsulateBinding.Review(v,cmd.ActionType,cmd.Parameters)=="","Direct request had additional input.");
            string source=V065Code("src/HumankindLLMBridge/Extractors/ConsulateFacts.cs");
            string dispatch=V065Code("src/HumankindLLMBridge/Orders/ConsulateOrders.cs");
            Assert(source.Contains("own.ConsulateFailuresPerAgreementPerAction") &&
                !source.Contains("ConsulatCursorSnapshot.") && source.Contains("AgreementAction.ProposeCulturalAgreement") &&
                source.Contains("AgreementAction.ProposeConsulatAgreement") && source.Contains("MyEmpireInfluenceCost") &&
                !source.Contains("TryGetActionInfluenceCost") &&
                dispatch.Split("PostAndWaitOrder(").Length==2 && dispatch.Contains("stillCurrent:Live"),
                "A host cursor, guessed price or duplicate order reached the consulate.");
        });
    }
}
