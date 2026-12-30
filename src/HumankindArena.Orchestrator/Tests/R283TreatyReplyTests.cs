using System.Reflection;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunTreatyReply283(Action<string,Action> run)
    {
        const string pair = "action=\"SignTreaty\" | \"IgnoreTreaty\"";
        const string badge = "[Actionable: accept/refuse]";
        static EmpireCompleteHumanView View(int seat,int frame,string status="Proposed")
        {
            var v = new EmpireCompleteHumanView();
            int other = 3-seat;
            var m = v.Meta;
            m.EmpireIndex=seat; m.EmpireGuid=(ulong)(100+seat); m.IsAlive=true; m.NumberOfMajorEmpires=4;
            m.GameId="synthetic"; m.LoadId="same"; m.BridgeVersion="0.6.20"; m.SandboxFrame=frame;
            m.WorldWidth=12; m.WorldHeight=10; m.Turn=38; m.SeatObservationSequence=frame;
            m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(frame);
            m.KnownFameStandings=[new(){EmpireIndex=seat,IsAlive=true,IsSelf=true}, new(){EmpireIndex=other,IsAlive=true}];
            bool incoming = seat==2 && status=="Proposed";
            var r = new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex=other,OtherIsAlive=true,IsFullyKnown=true,DiplomaticState="War",IsAtWar=true,
                MyWarSupport=seat==1?83:72,TheirWarSupport=seat==1?72:83,TheirWarSupportKnown=true,
                WarInitiatorEmpireIndex=1,WarStartingTurn=27,TurnWhenStateBegun=27,
                Conflict=new(){ViewerEmpireIndex=seat,PartnerEmpireIndex=other,RelationState="War",EffectiveState="War"}
            };
            if(status!="")
                r.Conflict.Treaty=new(){Category="EndWar",Status=status,InitiatorEmpireIndex=1,SignerEmpireIndex=2,TurnProposed=38};
            if(status=="Proposed")
                r.PendingTreatyPropositions.Add(new(){TreatyType="EndWar",PropositionStatus=status,
                    InitiatorEmpireIndex=1,SignerEmpireIndex=2,TurnProposed=38});
            foreach(string op in new[]{"SignTreaty","IgnoreTreaty","CounterTreaty"})
            {
                bool ready=incoming && op!="CounterTreaty";
                r.AvailableActions.Add(new(){Action=op,IsAvailable=ready,CanAfford=true,
                    FailureFlags=ready?"None":op=="CounterTreaty"?"WrongDiplomaticAction":seat==1?"WrongEmpire":"WrongTreatyStatus",
                    DestinationState=op=="SignTreaty"?"Peace":"War",HasWarSupportPreview=true,
                    MyWarSupportGain=0,OtherWarSupportGain=0,MyWarSupportGainExact=0,OtherWarSupportGainExact=0});
            }
            if(seat==1 && status=="")
                r.AvailableActions.Add(new(){Action="ProposeEndWarTreaty",DestinationState="Peace",
                    IsAvailable=true,CanAfford=true,FailureFlags="None"});
            v.Diplomacy.NumberOfWars=1; v.Diplomacy.GrievanceViewerEmpireIndex=seat;
            v.Diplomacy.MajorRelations=[r];
            return v;
        }
        static MajorDiplomaticRelationDto Peer(EmpireCompleteHumanView v)=>v.Diplomacy.MajorRelations.Single();
        static string Offer(EmpireCompleteHumanView v)=>EnginePanelInspector.InspectPanel(v,"diplomacy",Peer(v).OtherEmpireIndex.ToString())
            .Split('\n').Single(s=>s.Contains("**Pending Treaty Proposition**"));
        static string Wake(EmpireCompleteHumanView v)=>(string)typeof(TurnPromptAssembler)
            .GetMethod("BuildWakeUpPeerDiplomacyDossier",BindingFlags.Static|BindingFlags.NonPublic)!
            .Invoke(null,new object[]{v,Peer(v).OtherEmpireIndex})!;
        static string Gate(EmpireCompleteHumanView v)=>MandatoryDecisionService.EvaluateSameTurnWakeUpItems(v)
            .Single(x=>x.IsHardEngineLock && x.Category=="DiplomaticProposal" && x.ReferenceId.StartsWith("1:Treaty:")).ShortPromptLine;
        static Dictionary<string,string> Args(string op)=>new(){{"empireId","1"},{"action",op}};
        static bool Reply(EmpireCompleteHumanView v,string op)=>
            PlayerReplyScope.Allows(TurnToolCatalog.AllSpecs["diplomacy"],Args(op),v);
        static GameActionCommandDto? Translate(EmpireCompleteHumanView v,string op)=>
            SimulationOrderToolHandler.TranslateToBridgeCommand("offer","diplomacy",Args(op),v).Cmd;
        static (OrderOutcomeKind Outcome,string Feedback) Result(EmpireCompleteHumanView a,EmpireCompleteHumanView b,string op)
        {
            var cmd=SimulationOrderToolHandler.TranslateToBridgeCommand("offer","diplomacy",
                new(){{"empireId",Peer(a).OtherEmpireIndex.ToString()},{"action",op}},a).Cmd!;
            return SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(a.Meta.EmpireIndex,cmd,
                new(){ActionId=cmd.ActionId,ActionType=cmd.ActionType,OrderType="OrderDiplomaticAction",Succeeded=true,
                    OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1},a,b);
        }

        RunWakeDiplomacyMenu283(run,View);
        run("R283 EndWar on two independent seats keeps both unpriced replies and two distinct War receipts",()=>{
            var sent=View(1,30); var got=View(2,36); var refused=View(2,39,"Refused");
            Assert(Offer(sent).Contains("Outgoing: no accept/refuse") && !Offer(sent).Contains("Call `diplomacy") &&
                !MandatoryDecisionService.EvaluateAll(sent).Any(x=>x.Category=="DiplomaticProposal"),
                "The sender was asked to sign its own proposal.");
            foreach(string s in new[]{Offer(got),Gate(got),Wake(got)})
                Assert(s.Contains(pair) && !s.Contains("\"CounterTreaty\""),"The unpriced reply list changed.");
            Assert(Offer(got).Contains(badge) && Reply(got,"SignTreaty") && Reply(got,"IgnoreTreaty") &&
                !Reply(got,"CounterTreaty") && Wake(got).Contains("Mine `72` vs Theirs `83`"),"Signer or support mismatch.");
            string options=EnginePanelInspector.InspectPanel(got,"diplomacy","1").Split('\n')
                .Single(s=>s.Contains("**Available `diplomacy` Actions**"));
            Assert(options.Contains("`SignTreaty`") && options.Contains("NextState=`Peace`") &&
                options.Contains("`IgnoreTreaty`") && options.Contains("NextState=`War`") &&
                options.Contains("MyWS=0,TheirWS=0") && !options.Contains("`CounterTreaty`"),
                "A preview delta was confused with war support or a conditional destination was lost.");
            Assert(Result(View(1,27,""),sent,"ProposeEndWarTreaty")==(OrderOutcomeKind.Applied,
                "Confirmed ProposeEndWarTreaty with E2. State War -> War. Your proposal is awaiting their reply.") &&
                Result(got,refused,"IgnoreTreaty")==(OrderOutcomeKind.Applied,
                "Confirmed IgnoreTreaty with E1. State War -> War."),"Proposal, refusal and peace were conflated.");
            var wrongSeat=View(2,39,"Refused"); wrongSeat.Meta.EmpireIndex=1;
            Assert(Result(got,refused,"SignTreaty").Outcome==OrderOutcomeKind.PendingOrUnverified &&
                Result(got,View(2,39,""),"IgnoreTreaty").Outcome==OrderOutcomeKind.PendingOrUnverified &&
                Result(got,wrongSeat,"IgnoreTreaty").Outcome==OrderOutcomeKind.PendingOrUnverified,
                "Refusal, disappearance or a different seat proved a signature or reply.");
            var peace=View(2,39,""); var p=Peer(peace);
            p.DiplomaticState=p.Conflict.RelationState=p.Conflict.EffectiveState="Peace"; p.IsAtWar=false;
            p.WarStartingTurn=p.WarInitiatorEmpireIndex=-1; p.TurnWhenStateBegun=38; peace.Diplomacy.NumberOfWars=0;
            p.MyWarSupport=p.TheirWarSupport=0;
            Assert(Result(got,peace,"SignTreaty").Outcome==OrderOutcomeKind.Applied &&
                Result(got,peace,"IgnoreTreaty").Outcome==OrderOutcomeKind.PendingOrUnverified,"Signature and refusal were interchangeable.");
            Peer(got).TheirWarSupportKnown=false;
            Assert(Wake(got).Contains("Mine `72` vs Theirs `Unknown`"),"Unknown support reused a stale number.");
            got.Diplomacy.GrievanceViewerEmpireIndex=1;
            Assert(Wake(got)=="" && !EnginePanelInspector.InspectPanel(got,"diplomacy","1").Contains(pair),
                "Another viewer's embassy appeared.");
        });
        run("R283 EndWar without a quote cannot establish free actions or a possible counter",()=>{
            var v=View(2,48);
            var p=Peer(v);
            v.Economy.InfluenceStock=50;v.Economy.InfluenceStockExact=50;
            p.AvailableActions[0].InfluenceCostExact=7;
            p.AvailableActions[0].InfluenceCost=7;
            const string unknown="No bribe quoted. Check action costs.";
            foreach(string s in new[]{Offer(v),Gate(v),Wake(v),Offer(View(1,48))})
                Assert(s.Contains(unknown) && !s.Contains("Counter price unknown") &&
                    !s.Contains("0 Money") && !s.Contains("free of charge"),"An absent price was treated as a quote.");
            Assert(Wake(v).Contains("`SignTreaty`(Inf=7, CanAfford=True)") &&
                Gate(v).Contains(pair) && Translate(v,"SignTreaty")!=null && Translate(v,"IgnoreTreaty")!=null &&
                !Reply(v,"CounterTreaty"),"Costs and the reviewed reply list are independent.");
            Assert(!EnginePanelInspector.FormatTreatyTermsSummary("EndWar",0,"Proposed",true,0).Contains(unknown) &&
                EnginePanelInspector.FormatTreatyTermsSummary("Alliance",12,"Proposed",true,12).Contains("optional Counter fee") &&
                EnginePanelInspector.FormatTreatyTermsSummary("Alliance",null,"Countered").Contains("Money transfer unknown"),
                "Other offer types or a reported price were overwritten.");
        });
        run("R283 Treaty lock remains while actionable labels track the actual subset",()=>{
            var v=View(2,36); var r=Peer(v);
            r.AvailableActions[0].CanAfford=false;
            Assert(!Offer(v).Contains(badge) && Offer(v).Contains("action=\"IgnoreTreaty\"") &&
                !Reply(v,"SignTreaty") && Reply(v,"IgnoreTreaty"),"Unaffordable signing hid refusal or promised both.");
            r.AvailableActions[0].CanAfford=true; r.AvailableActions[1].FailureFlags="WrongTreatyStatus";
            Assert(!Offer(v).Contains(badge) && Offer(v).Contains("action=\"SignTreaty\"") &&
                Reply(v,"SignTreaty") && !Reply(v,"IgnoreTreaty"),"A failed refusal erased signing.");
            r.AvailableActions[0].IsAvailable=false;
            Assert(!Offer(v).Contains(badge) && Offer(v).Contains("No reply confirmed available") &&
                Gate(v).Contains("Refresh `view_panel") && !Wake(v).Contains("Available Reply Actions"),
                "No usable reply must retain the lock and refresh instruction.");
            v.Meta.BridgeVersion="0.6.19";
            Assert(Offer(v).Contains(badge),"Legacy panel wording changed.");
        });
        run("R283 A returned counteroffer distinguishes the original initiator from the current signer",()=>{
            var v=View(2,36); var r=Peer(v); var t=r.PendingTreatyPropositions.Single(); var native=r.Conflict.Treaty;
            var manuals=new ManualRepository();
            string IncomingLine() => TurnPromptAssembler.AssembleWithReport(v,manuals,matchMaxTurns:300).Item1
                .Split('\n').First(s=>s.Contains("INCOMING TREATY PROPOSITION",StringComparison.Ordinal));
            Assert(IncomingLine().Contains("From E1, Proposed T38"),"The incoming offer lost its known sender.");
            r.DiplomaticState=r.Conflict.RelationState=r.Conflict.EffectiveState="Peace"; r.IsAtWar=false;
            r.WarStartingTurn=r.WarInitiatorEmpireIndex=-1; v.Diplomacy.NumberOfWars=0;
            t.TreatyType=native.Category="Alliance"; t.PropositionStatus=native.Status="Countered";
            t.InitiatorEmpireIndex=native.InitiatorEmpireIndex=2;
            r.AvailableActions[0].DestinationState="Alliance"; r.AvailableActions[1].DestinationState="Peace";
            string line=IncomingLine();
            Assert(line.Contains("Original initiator=E2, Current signer=E2") && !line.Contains("From E2") &&
                line.Contains("IgnoreTreaty") && !line.Contains("SignTreaty"),"The counteroffer conflated sender, signer or quote.");
        });
        run("R283 Countered treaty requires a reviewable charge only on signature",()=>{
            var v=View(2,36); var r=Peer(v); var t=r.PendingTreatyPropositions.Single(); var native=r.Conflict.Treaty;
            r.DiplomaticState=r.Conflict.RelationState=r.Conflict.EffectiveState="Peace"; r.IsAtWar=false;
            r.WarStartingTurn=r.WarInitiatorEmpireIndex=-1; v.Diplomacy.NumberOfWars=0;
            t.TreatyType=native.Category="Alliance"; t.PropositionStatus=native.Status="Countered";
            t.InitiatorEmpireIndex=native.InitiatorEmpireIndex=2;
            r.AvailableActions[0].DestinationState="Alliance"; r.AvailableActions[1].DestinationState="Peace";
            Assert(EnginePanelInspector.CanAnswerProposal(2,r,"SignTreaty") &&
                Translate(v,"SignTreaty")==null && Translate(v,"IgnoreTreaty")!=null,
                "Control no longer isolates the missing signature price.");
            var bad=new GameActionCommandDto{ActionType="diplomatic_action",Parameters={{"action","CounterTreaty"},{"otherEmpireIndex","1"}}};
            foreach(string s in new[]{Offer(v),Gate(v),Wake(v),SimulationOrderToolHandler.ValidateAgainstLiveState(bad,v)??""})
                Assert(s.Contains("action=\"IgnoreTreaty\"") && !s.Contains("\"SignTreaty\"") && !s.Contains(badge),
                    "An unreviewable signature leaked into the reply guidance.");
            t.Bribe=native.Bribe=10; t.BribeExact=native.BribeExact=10;
            Assert(Translate(v,"SignTreaty")!=null && Offer(v).Contains(pair) && Gate(v).Contains(pair),
                "A reviewable counteroffer lost a response.");
            r.PendingTreatyPropositions.Add(t);
            Assert(Gate(v).Contains("No reply confirmed available") && !Wake(v).Contains("Available Reply Actions"),
                "A duplicate slot still offered a response.");
        });
        run("R283 Agreement replies use the same review as the embassy without changing the obligation",()=>{
            var v=View(2,36,""); var r=Peer(v);
            r.DiplomaticState=r.Conflict.RelationState=r.Conflict.EffectiveState="Peace"; r.IsAtWar=false;
            r.WarStartingTurn=r.WarInitiatorEmpireIndex=-1; v.Diplomacy.NumberOfWars=0;
            var p=new DiplomaticPropositionDto{Status="Countered",Category="Military",SignerEmpireIndex=2,
                InitiatorEmpireIndex=2,TurnProposed=38};
            r.PendingAgreementProposition=r.Conflict.Agreement=p;
            DiplomaticActionOptionDto Button(string action)=>new(){Action=action,IsAvailable=true,CanAfford=true,FailureFlags="None"};
            r.AvailableActions=[Button("SignAgreement"),Button("IgnoreAgreement"),Button("CounterAgreement")];
            string PanelLine()=>EnginePanelInspector.InspectPanel(v,"diplomacy","1").Split('\n')
                .Single(x=>x.Contains("**Pending Agreement Proposal**"));
            string Duty()=>MandatoryDecisionService.EvaluateSameTurnWakeUpItems(v)
                .Single(x=>x.IsHardEngineLock && x.ReferenceId=="1:Agreement:"+p.Status).ShortPromptLine;
            var counter=new GameActionCommandDto{ActionType="diplomatic_action",
                Parameters={{"otherEmpireIndex","1"},{"action","CounterAgreement"}}};
            Assert(Translate(v,"SignAgreement")==null && Translate(v,"IgnoreAgreement")!=null,"Fixture lost its mixed eligibility.");
            foreach(string row in new[]{PanelLine(),Duty(),Wake(v),SimulationOrderToolHandler.ValidateAgainstLiveState(counter,v)??""})
                Assert(row.Contains("action=\"IgnoreAgreement\"") && !row.Contains("\"SignAgreement\"") &&
                    !row.Contains("\"CounterAgreement\"") && !row.Contains(badge),"An unreviewable answer was advertised.");
            p.Bribe=4; p.BribeExact=4;
            Assert(PanelLine().Contains(badge) && Duty().Contains("action=\"SignAgreement\" | \"IgnoreAgreement\"") &&
                !Duty().Contains("\"CounterAgreement\""),"A priced return lost an answer or gained a second counter.");
            r.AvailableActions[1].CanAfford=false;
            Assert(!PanelLine().Contains(badge) && Duty().Contains("action=\"SignAgreement\"") &&
                !Duty().Contains("\"IgnoreAgreement\""),"Unavailable refusal changed signing.");
            r.AvailableActions[0].FailureFlags="WrongTreatyStatus";
            Assert(Duty().Contains("No reply confirmed available") && !PanelLine().Contains(badge),"Empty options promoted.");
            v.Meta.BridgeVersion="0.6.19";
            Assert(PanelLine().Contains(badge),"Legacy rendering changed.");
            v.Meta.BridgeVersion="0.6.20";
            p.Status="Proposed"; p.InitiatorEmpireIndex=1; p.Bribe=null; p.BribeExact=null;
            r.AvailableActions=[Button("SignAgreement"),Button("IgnoreAgreement"),Button("CounterAgreement"),Button("InsultAgreement")];
            Assert(Duty().Contains("action=\"SignAgreement\" | \"IgnoreAgreement\" | \"CounterAgreement\" | \"InsultAgreement\"") &&
                Translate(v,"SignAgreement")!=null,"A proposed signature or another allowed option was removed.");
            r.PendingAgreementProposition=r.Conflict.Agreement=null;
            r.AvailableActions.Add(new(){Action="ProposeAllianceTreaty",FailureFlags="AnswerPropositionFirst"});
            counter.Parameters["action"]="ProposeAllianceTreaty";
            var rejection=SimulationOrderToolHandler.ValidateAgainstLiveState(counter,v)??"";
            Assert(rejection.Contains("AnswerPropositionFirst") && !rejection.Contains("INCOMING AGREEMENT PROPOSAL"),
                "Old agreement buttons invented a pending offer.");
        });
        run("R283 only the original proposer can sign a returned treaty or agreement",()=>{
            var v=View(2,49);var r=Peer(v);var t=r.PendingTreatyPropositions.Single();var mirror=r.Conflict.Treaty;
            r.DiplomaticState=r.Conflict.RelationState=r.Conflict.EffectiveState="Peace";r.IsAtWar=false;
            r.WarStartingTurn=r.WarInitiatorEmpireIndex=-1;v.Diplomacy.NumberOfWars=0;
            t.TreatyType=mirror.Category="Alliance";
            t.PropositionStatus=mirror.Status="Countered";t.SignerEmpireIndex=mirror.SignerEmpireIndex=1;
            t.Bribe=mirror.Bribe=9;t.BribeExact=mirror.BribeExact=9;
            var manuals=new ManualRepository();
            string Hud()=>TurnPromptAssembler.AssembleWithReport(v,manuals,matchMaxTurns:300).Item1;
            string line=Hud().Split('\n').Single(s=>s.Contains("[OUTBOUND TREATY COUNTER]"));
            Assert(line.Contains("awaiting original proposer E1") && line.Contains("rival pays YOU `9`") &&
                Offer(v).Contains("[OUTBOUND COUNTER]") && !Offer(v).Contains("Call `diplomacy") &&
                !Reply(v,"SignTreaty") && !Reply(v,"IgnoreTreaty") && !Wake(v).Contains("Available Reply Actions"),
                "A counter became cash, a completed signature or a local task.");
            mirror.BribeExact=10;
            Assert(!Offer(v).Contains("[OUTBOUND COUNTER]"),"Different treaty prices joined.");
            mirror.BribeExact=9;
            int priorTurn=t.TurnProposed;
            foreach(int invalid in new[]{-1,v.Meta.Turn+1}){
                t.TurnProposed=invalid;mirror.TurnProposed=invalid;
                Assert(!Hud().Contains("[OUTBOUND TREATY COUNTER]") && !Offer(v).Contains("[OUTBOUND COUNTER]"),
                    "Out-of-window counter treated as a pending reply.");
            }
            t.TurnProposed=priorTurn;mirror.TurnProposed=priorTurn;
            r.PendingTreatyPropositions.Add(t);
            Assert(!Hud().Contains("[OUTBOUND TREATY COUNTER]"),"Duplicate treaty slot joined.");
            r.PendingTreatyPropositions.RemoveAt(1);r.Conflict.PartnerEmpireIndex=0;
            Assert(!Offer(v).Contains("[OUTBOUND COUNTER]"),"Foreign conflict slot joined.");
            r.Conflict.PartnerEmpireIndex=1;
            r.PendingTreatyPropositions.Clear();r.Conflict.Treaty=null;
            var a=new DiplomaticPropositionDto{Category="Military",InitiatorEmpireIndex=1,SignerEmpireIndex=1,
                TurnProposed=38,Status="Countered",Bribe=12,BribeExact=12};
            r.PendingAgreementProposition=r.Conflict.Agreement=a;
            var shown=Hud().Split('\n').Single(s=>s.Contains("[OUTBOUND AGREEMENT COUNTER]"));
            Assert(shown.Contains("awaiting original proposer E1") && shown.Contains("rival pays YOU `12`") &&
                !shown.Contains("does not match your seat") && !Reply(v,"SignAgreement"),
                "Agreement counter marked unrelated or attributed to the signer.");
            a.Status="Proposed";
            Assert(!Hud().Contains("[OUTBOUND AGREEMENT COUNTER]"),"A stale signer-only state implied a return.");
        });
        run("R283 Ordinary proposals and agreement breaks do not become wake replies",()=>{
            var v=View(2,36); var r=Peer(v);
            foreach(string op in new[]{"ProposeEndWarTreaty","BreakEconomicalAgreement"}){
                var opt=new DiplomaticActionOptionDto{Action=op,IsAvailable=true,CanAfford=true,FailureFlags="None"};
                r.AvailableActions.Add(opt);
                Assert(ActionAvailabilityEvaluator.IsHumanActionableDiplomaticOption(v,r,opt) && !Reply(v,op),
                    "The control must be an ordinary action and fail the reply-only scope.");
            }
            string line=Wake(v).Split('\n').Single(s=>s.Contains("Available Reply Actions"));
            Assert(line.Contains("`SignTreaty`") && line.Contains("`IgnoreTreaty`") &&
                !line.Contains("ProposeEndWarTreaty") && !line.Contains("BreakEconomicalAgreement"),
                "Non-replies were recommended or valid responses were removed.");
            r.PendingTreatyPropositions.Clear(); r.Conflict.Treaty=null;
            r.AvailableActions.Add(new(){Action="ProposeAllianceTreaty",FailureFlags="AnswerPropositionFirst"});
            var cmd=new GameActionCommandDto{ActionType="diplomatic_action",Parameters={{"action","ProposeAllianceTreaty"},{"otherEmpireIndex","1"}}};
            string notice=SimulationOrderToolHandler.ValidateAgainstLiveState(cmd,v)??"";
            Assert(notice.Contains("AnswerPropositionFirst") && !notice.Contains("INCOMING TREATY PROPOSITION"),
                "A stale action row invented an incoming offer.");
        });
    }
}
