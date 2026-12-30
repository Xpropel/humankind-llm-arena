using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunDiplomacyIdentity17Tests(Action<string,Action> Run)
    {
        Run("R267. An offer receipt binds one exact action and numeric peer",()=>
        {
            const string op="IgnoreTreaty";
            Assert(ToolDeliveryProof.MatchesOfferSelection("{\"empireId\":2,\"action\":\"IgnoreTreaty\"}",op,2),
                "Reordered fields lost the selection.");
            foreach(string? input in new string?[]{null,"","{","[]","null","{\"empireId\":2,\"action\":\"IgnoreAgreement\"}",
                "{\"action\":\"IgnoreTreaty\",\"empireId\":\"2\"}","{\"action\":\"IgnoreTreaty\",\"empireId\":2.0}",
                "{\"action\":\"IgnoreTreaty\",\"empireId\":3}","{\"action\":\"IgnoreTreaty\",\"empireId\":2,\"empireId\":2}",
                "{\"action\":\"IgnoreTreaty\",\"empireId\":2} {}","{\"action\":\"\uD800\",\"empireId\":2}"})
                Assert(!ToolDeliveryProof.MatchesOfferSelection(input,op,2),"Ambiguous offer evidence was accepted.");
        });
        static EmpireCompleteHumanView World(bool? war,string state="Peace")
        {
            var v=FieldView(1);
            v.Meta.IsAlive=true;
            v.Diplomacy.MajorRelations=[new(){OtherEmpireIndex=2,OtherEmpireName="Partner",
                DiplomaticState=state,IsAtWar=war,WarScoreStatus=war==true?"Direct":"None"}];
            return v;
        }

        Run("P11 a historical AI deficit counter cannot affect a new player opening fingerprint",()=>
        {
            var v=World(false);
            var all=new Dictionary<int,EmpireCompleteHumanView>{{1,v}};
            string before=ScenarioPlan.Fingerprint(all);
            v.Economy.ConsecutiveTurnsInMoneyDeficit=123;
            Assert(ScenarioPlan.Fingerprint(all)==before &&
                !JsonSerializer.Serialize(ScenarioPlan.Describe(all)).Contains("ConsecutiveTurnsInMoneyDeficit"),
                "Internal debt duration influenced the player experiment.");
        });

        Run("Diplomacy. Opening identities distinguish disabled, unverified, absent and measured leverage", () =>
        {
            var v = World(false);
            var r = v.Diplomacy.MajorRelations.Single();
            var views = new Dictionary<int, EmpireCompleteHumanView> { [1] = v };
            string Sign() => ScenarioPlan.Fingerprint(views);
            JsonElement Seat() => JsonSerializer.SerializeToElement(ScenarioPlan.Describe(views))[0];
            JsonElement Stock() => Seat().GetProperty("Relations")[0].GetProperty("MyLeverageStock");
            Assert(OpeningDecisions.Version >= 14, "The previous opening hash format cannot be reused.");
            v.Diplomacy.ExpansionActive = false;
            string off = Sign();
            r.MyLeverageStockExact = 128.125m;
            Assert(off == Sign() && Stock().ValueKind == JsonValueKind.Null &&
                !Seat().GetProperty("Rules").GetProperty("DiplomacyExpansionActive").GetBoolean(),
                "Disabled expansion emitted an unused balance.");
            v.Diplomacy.ExpansionActive = null;
            string unverified = Sign();
            Assert(unverified != off && Stock().ValueKind == JsonValueKind.Null, "Unknown flag copied optional stock.");
            r.MyLeverageStockExact = null;
            v.Diplomacy.ExpansionActive = true;
            string missing = Sign();
            r.MyLeverageStockExact = 0m;
            string zero = Sign();
            Assert(Stock().GetDecimal() == 0m, "Activation lost a verified zero.");
            r.MyLeverageStockExact = 0.001m;
            Assert(Stock().GetDecimal() == 0.001m &&
                new HashSet<string> { off, unverified, missing, zero, Sign() }.Count == 5,
                "Changing the expansion, stock presence or amount must change the opening identity.");
        });

        Run("DiplomacyIdentity17. Era zero, eliminated, non-war and missing readings survive the wire separately",()=>
        {
            var old=JsonSerializer.Deserialize<MajorDiplomaticRelationDto>(
                """{"OtherEmpireIndex":2,"OtherEraIndex":0,"OtherIsAlive":false,"IsAtWar":false}""")!;
            var missing=JsonSerializer.Deserialize<MajorDiplomaticRelationDto>("{}")!;
            var again=JsonSerializer.Deserialize<MajorDiplomaticRelationDto>(JsonSerializer.Serialize(missing))!;
            Assert(old.OtherEraIndex==0 && old.OtherIsAlive==false && old.IsAtWar==false &&
                again.OtherEraIndex==null && again.OtherIsAlive==null && again.IsAtWar==null,
                "Missing peer data became an eliminated Neolithic partner at peace.");
            var v=World(null);
            string panel=EnginePanelInspector.InspectPanel(v,"diplomacy","2");
            Assert(panel.Contains("Era Unknown") && panel.Contains("Alive=`Unknown`") && !panel.Contains("No current war") &&
                EnginePanelInspector.CurrentWarScore(v.Diplomacy.MajorRelations[0])=="Unknown",
                "No data was presented as a known age or a confirmed non-war.");
            v.Diplomacy.MajorRelations=[old];
            string eliminated=EnginePanelInspector.InspectPanel(v,"diplomacy","2");
            Assert(eliminated.Contains("Era 0") && eliminated.Contains("Alive=`False`"),"Actual era zero or eliminated status lost.");
        });

        Run("DiplomacyIdentity17. Neither a one-way contact nor a reused embassy authorizes another seat",()=>
        {
            for(int seat=0;seat<4;seat++)
            {
                int peer=(seat+1)%4;
                Assert(DiplomaticViewerRules.BoundContact(seat,peer,seat,peer,true) &&
                    !DiplomaticViewerRules.BoundContact(seat,peer,seat,peer,false) &&
                    !DiplomaticViewerRules.BoundContact(seat,peer,(peer+1)%4,peer,true) &&
                    !DiplomaticViewerRules.BoundContact(seat,peer,seat,(peer+1)%4,true) &&
                    !DiplomaticViewerRules.BoundContact(seat,seat,seat,seat,true),
                    "Wrong side, slot or owner accepted.");
            }
            var bus=V065Code("src/HumankindLLMBridge/DiplomaticTelegramBus.cs");
            Assert(bus.Contains("DiplomaticViewerRules.BoundContact(empireIndex,j,") &&
                bus.Contains("ResolveKnownMajorEmpires(gameSnap, other.EmpireIndex).Contains(req.SenderEmpireIndex)"),
                "Telegram recipient filtering bypassed the seat or reciprocal contact gate.");
        });

        Run("DiplomacyIdentity17. Snapshot extraction uses the effective embassy state independently of the linked AI entity",()=>
        {
            string source=V065Code("src/HumankindLLMBridge/Extractors/DiplomacyAndMinorExtractor.cs");
            Assert(source.Contains("OtherEraIndex = other == null ? null") &&
                source.Contains("OtherIsAlive = other?.IsAlive") &&
                source.Contains("var effectiveState = emb.UsedState") &&
                source.Contains("effectiveState == DiplomaticStateType.War") &&
                !source.Contains("bool isAtWar = rel != null"),"Unbound AI entity became a political fact.");
            var v=World(true,"VassalToExternal");
            var peer=v.Diplomacy.MajorRelations[0];
            peer.WarScoreStatus="Linked";
            Assert(EnginePanelInspector.IsLinkedConflict(peer) &&
                EnginePanelInspector.CurrentWarScore(peer)=="No separate score","Linked war was given a direct score.");
        });

        Run("DiplomacyIdentity17. A one-way partner remains visible with the native contact, era and action rows",()=>
        {
            var v=World(false,"PartialyKnown");
            var peer=v.Diplomacy.MajorRelations.Single();
            peer.IsFullyKnown=false;
            peer.OtherIsAlive=true;
            peer.OtherEraIndex=3;
            peer.MyWarSupport=7;
            peer.TheirWarSupport=11;
            peer.TheirWarSupportKnown=true;
            peer.AvailableActions=[new(){Action="IntroduceYourself",IsAvailable=false,FailureFlags="StateChanged"}];
            var manuals=new ManualRepository(Path.Combine(TestProjectRoot,"manuals"));
            string panel=EnginePanelInspector.InspectPanel(v,"diplomacy","2");
            string prompt=TurnPromptAssembler.Assemble(v,manuals,null,null,0).Item1;
            Assert(panel.Contains("Contact=PartialyKnown") && !panel.Contains("Contact=Met") &&
                panel.Contains("Era 3") && panel.Contains("Partner") && EnginePanelInspector.OtherSupport(peer)=="11" &&
                prompt.Contains("Contact=`PartialyKnown`") && !prompt.Contains("Contact=`Met`"),
                "A single-sided observation disappeared or became mutual.");
            var advice=SimulationOrderToolHandler.ValidateAgainstLiveState(new GameActionCommandDto{
                ActionType="diplomatic_action",Parameters=new(){{"otherEmpireIndex","2"},{"action","IntroduceYourself"}}},v);
            Assert(advice!=null && !advice.Contains("ALREADY formally met"),"A denied action fabricated mutual contact.");
            var message=SimulationOrderToolHandler.ValidateAgainstLiveState(new GameActionCommandDto{
                ActionType="send_diplomatic_telegram",Parameters=new(){{"recipientEmpireIndex","2"}}},v);
            Assert(message?.Contains("UnmetEmpire")==true,"A one-way contact was offered a direct message.");
            peer.IsFullyKnown=null;
            Assert(DiplomaticViewerRules.Meeting(peer)==false,"Legacy one-way contact was upgraded.");
            peer.DiplomaticState="Peace";
            Assert(EnginePanelInspector.ContactLabel(peer)=="Met","Recorded peace dropped from legacy contact UI.");
            peer.DiplomaticState="";
            Assert(EnginePanelInspector.ContactLabel(peer)=="Unknown","A row alone implied a meeting.");
        });

        Run("DiplomacyIdentity17. Partial contact through a vassal cannot reveal badges, a private letter or partner links",()=>
        {
            var v=World(false,"VassalToExternal");
            var peer=v.Diplomacy.MajorRelations.Single();
            peer.IsFullyKnown=false;
            peer.OtherIsAlive=true;
            peer.Conflict=new(){ViewerEmpireIndex=1,PartnerEmpireIndex=2,RelationState="VassalToExternal",
                EffectiveState="PartialyKnown",ExternalSubState="PartialyKnown",CrisisStatus="None"};
            Assert(!DiplomaticViewerRules.HasPrivateDiplomacyRows(v) && DiplomaticViewerRules.Meeting(peer)==false,
                "Safe one-way state suppressed.");
            v.IncomingTelegrams=[new(){SenderEmpireIndex=2,RecipientEmpireIndex=1,Subject="private"}];
            Assert(DiplomaticViewerRules.HasPrivateDiplomacyRows(v),"Unconfirmed recipient got a message.");
            v.IncomingTelegrams.Clear();
            peer.PublicReputation=new(){Viewer=1,Owner=2,Turn=v.Meta.Turn,DisplayState="Peace"};
            Assert(DiplomaticViewerRules.HasPrivateDiplomacyRows(v),"A forged status exposed partner reputation.");
            peer.PublicReputation=null;
            v.Meta.KnownFameStandings.Add(new(){EmpireIndex=3});
            peer.Conflict.EffectiveState="Peace";
            peer.Conflict.KnownPartnerLiege=3;
            Assert(DiplomaticViewerRules.HasPrivateDiplomacyRows(v) && EnginePanelInspector.ConflictLine(v,peer,false)=="",
                "An unmet partner's political links were disclosed.");
            string source=V065Code("src/HumankindLLMBridge/Extractors/DiplomacyRelationFacts.cs");
            Assert(source.Contains("summary.IsFullyKnown()") && source.Contains("VassalToExternalSubState=embassy.CurrentStateDetails.VassalToExternalSubState"),
                "Native contact status lost its external substate.");
        });

        Run("DiplomacyIdentity17. Introducing yourself needs a confirmed change from one-way to full contact",()=>
        {
            var before=World(false,"PartialyKnown");
            var after=World(false);
            after.Meta.SandboxFrame++;
            var a=before.Diplomacy.MajorRelations.Single();
            var b=after.Diplomacy.MajorRelations.Single();
            a.IsFullyKnown=b.IsFullyKnown=false;
            bool Applied()=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,
                new(){ActionType="diplomatic_action",Parameters=new(){{"action","IntroduceYourself"},{"otherEmpireIndex","2"}}},
                new(){OrderResponse="Valid",OrderType="OrderDiplomaticAction",Succeeded=true},before,after)
                .Outcome==OrderOutcomeKind.Applied;
            Assert(!Applied(),"A changed label alone confirmed a meeting.");
            b.IsFullyKnown=true;
            Assert(Applied(),"Confirmed mutual contact did not verify.");
            a.IsFullyKnown=null;
            a.DiplomaticState="";
            Assert(!Applied(),"An unknown prior state counted as a known one-way contact.");
        });

        Run("DiplomacyIdentity17. A missing update cannot announce peace or a second declaration",()=>
        {
            var v=World(true,"War");
            var ctx=new ToolSessionContext(v.Meta.Turn,1,new ArenaMatchConfig(),null!,
                new ManualRepository(Path.Combine(TestProjectRoot,"manuals")),null!);
            ctx.SeedMidTurnAlertBaseline(v);
            string gap=ctx.BuildSimultaneousMidTurnAlertIfChanged(World(null));
            string back=ctx.BuildSimultaneousMidTurnAlertIfChanged(World(true,"War"));
            string peace=ctx.BuildSimultaneousMidTurnAlertIfChanged(World(false));
            Assert(!gap.Contains("no longer at war") && !back.Contains("WAR ALERT") && peace.Contains("no longer at war"),
                "Unknown war state fabricated a transition or swallowed a later confirmed change.");
        });

        Run("DiplomacyIdentity17. A declaration receipt requires an observed prior non-war state",()=>
        {
            var before=World(null);
            var after=World(true,"War");
            after.Meta.SandboxFrame++;
            var peer=after.Diplomacy.MajorRelations[0];
            peer.WarStartingTurn=after.Meta.Turn;
            peer.WarInitiatorEmpireIndex=1;
            bool Applied()=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,
                new(){ActionType="diplomatic_action",Parameters=new(){{"action","DeclareFormalWar"},{"otherEmpireIndex","2"}}},
                new(){OrderResponse="Valid",OrderType="OrderDiplomaticAction",Succeeded=true},before,after)
                .Outcome==OrderOutcomeKind.Applied;
            Assert(!Applied(),"Unobserved prior status gave a positive declaration receipt.");
            before.Diplomacy.MajorRelations[0].IsAtWar=false;
            Assert(Applied(),"Known change did not verify.");
        });

        Run("DiplomacyIdentity17. Opening fingerprints distinguish age, life, war and meeting status",()=>
        {
            var views=Enumerable.Range(0,4).ToDictionary(i=>i,FieldView);
            views[1]=World(null);
            var condition=new ScenarioPlan {SeatCount=4,SourceTitle="Diplomacy",SourceTurn=127,TargetTurn=127,
                Require=[new(){Seat=1,AtPeaceWith=[2]}]};
            var peer=views[1].Diplomacy.MajorRelations.Single();
            var hashes=new HashSet<string>{ScenarioPlan.Fingerprint(views)};
            Assert(condition.Check(views).Any(),"Missing effective state passed the opening peace requirement.");
            peer.OtherEraIndex=0;hashes.Add(ScenarioPlan.Fingerprint(views));
            peer.OtherIsAlive=true;hashes.Add(ScenarioPlan.Fingerprint(views));
            peer.IsAtWar=false;hashes.Add(ScenarioPlan.Fingerprint(views));
            peer.IsFullyKnown=true;hashes.Add(ScenarioPlan.Fingerprint(views));
            Assert(hashes.Count==5 && !condition.Check(views).Any(),"A diplomatic reading was not signed or peace was lost.");
        });
    }
}
