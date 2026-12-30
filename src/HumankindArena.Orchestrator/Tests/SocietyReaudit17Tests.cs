using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindLLMBridge;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private enum EventOrdinal { None, One, Two, Three }
    [Flags] private enum EventBits:ulong { None, A=1, B=2, HiddenArmy=4, Wide=1UL<<63 }
    private struct EmptyNotice { }
    private struct NoticeConfig { public static int ReminderPeriod; }
    private readonly record struct NoticeData(int ReminderPeriod);

    private static void RunSocietyReaudit17Tests(Action<string,Action> Run)
    {
        const string bridge="src/HumankindLLMBridge/";
        Run("Society re-audit: transfers preserve uncovered condition slots and distinguish permanent statuses",()=>
        {
            var dto=new DefinitionInspectionDto{Succeeded=true,DefinitionType="status",DefinitionName="Festival",
                Source=DefinitionInspectionCodes.SourceEngine,EffectiveDurationTurns=int.MaxValue,Groups=[
                new(){ConditionIndex=7,ConditionHeader="",EffectLines=["First"]},
                new(){ConditionIndex=8,ConditionHeader="",EffectLines=["Second"]},
                new(){ConditionIndex=null,ConditionHeader="",EffectLines=["Missing"]}]};
            var display=DefinitionInspectFormatter.FormatResult(dto,FieldView());
            Assert(display.Contains("index=7") && display.Contains("index=8") && display.Contains("index=unknown") &&
                display.Contains("Forever"),"Unresolved conditions or the permanent sentinel were lost. "+display);
            var city=new SettlementCompleteState{ProcessionAction=new(){EffectIsPermanent=true,StatusDefinitionName="Festival"}};
            Assert(CityActionQuote.Read(null,city,"procession")?.TimedEffect.Contains("Forever")==true,
                "Permanent effect has a fabricated turn count.");
            string cache=V065Code(bridge+"DefinitionEffectCache.cs");
            string inspector=V065Code(bridge+"DefinitionInspector.cs");
            Assert(cache.Contains("definition.DefaultDuration <= 0") && cache.Contains("StatusDefinition.Forever") &&
                !inspector.Contains("(unresolved condition)") && inspector.Contains("snapshot.HasConditionIndex"),
                "Engine invalid default or placeholder condition restored.");
        });
        Run("Society re-audit: deferred session failures end both requests and telegram reads require a live mutex",()=>
        {
            string session=V065Code(bridge+"SessionController.cs");
            string telegram=V065Code(bridge+"DiplomaticTelegramBus.cs");
            string http=V065Code(bridge+"BridgeHttpServer.cs");
            Assert(session.Contains("GuardSession(DoLoadSaveCoroutine") && session.Contains("GuardSession(DoNewGameCoroutine") &&
                session.Contains("catch (PlayerInputError") && session.Contains("SetStatus(failure, error.Message)") &&
                !telegram.Contains("AISnapshots.Game?.Turn ?? 0") && telegram.Contains("session != SnapshotSyncHook.CacheKey") &&
                telegram.Contains("ResolveKnownMajorEmpires(game, viewerEmpireIndex.Value)") &&
                http.Contains("failure.GetType().Name"),"Deferred error, unguarded contact read or silent HTTP error.");
            var replies = new ScriptedObservations();
            using var client = new BridgeApiClient(new HttpClient(replies){BaseAddress=new Uri("http://test.invalid")});
            try { client.GetAllTelegramsAsync(299,default).GetAwaiter().GetResult(); throw new Exception("Opened an unbound observer feed."); }
            catch (InvalidDataException) { }
            Assert(replies.Requests.Count==0,"Queried a mailbox before binding the game.");
            client.BindLiveMatch(new(){IsInGame=true,PluginVersion=ArenaRelease.Current,GameId="trial",LoadId="instance",NumberOfMajorEmpires=4});
            client.BindPlayerTurn(300);
            replies.Miss();
            replies.Add(new TelegramFeedDto{Turn=301,TotalCount=0,GameId="trial",LoadId="instance",Audience="Observer",SinceTurn=299,NumberOfMajorEmpires=4});
            var feed = client.GetAllTelegramsAsync(299,default).GetAwaiter().GetResult();
            Assert(feed.Turn==301 && replies.Requests.Count==2 &&
                replies.Requests.All(r=>r=="GET /api/v1/diplomacy/telegrams?sinceTurn=299"),
                "A busy telegram snapshot discarded telemetry or replayed an order.");
            replies.Add(new { TotalCount=0 });
            try { client.GetAllTelegramsAsync(0,default).GetAwaiter().GetResult(); throw new Exception("Absent turn treated as zero."); }
            catch (InvalidDataException) { }
            replies.Replies.Enqueue(new HttpResponseMessage(System.Net.HttpStatusCode.Conflict));
            try { client.GetAllTelegramsAsync(299,default).GetAwaiter().GetResult(); throw new Exception("Conflict retried."); }
            catch (HttpRequestException ex) when(ex.StatusCode==System.Net.HttpStatusCode.Conflict) { }
        });
        Run("Society re-audit: native supply, shortage and diversion stay separate even if totals disagree",()=>
        {
            var offer=new TradedResourceOfferDto{PurchasedCount=5,ReceivedCount=2};
            Assert(offer.Received()==2,"Legacy delivery unreadable.");
            offer.ReceivedCount=null;
            offer.ValidAccesses=[new(){Value=5,ShortSupply=1,LeechedResources=1}];
            offer.FrozenAccesses=[];
            Assert(offer.Received()==3 && EnginePanelInspector.DeliveryText(null,offer).Contains("short=1, leeched=1"),
                "Source components lost.");
            offer.FrozenAccesses.Add(offer.ValidAccesses[0]);
            Assert(!offer.Received().HasValue,"Ambiguous supplier rows became one delivery.");
            offer.ValidAccesses=[];
            Assert(offer.Received()==0,"Frozen entitlement treated as an active delivery.");
            offer.SharedCount=1;
            Assert(!offer.Received().HasValue,"Shared and purchased entitlements were combined.");
            var r = new ResourceReceiptDto{Cities=2,Foreign=3};
            Assert(r.Fits(4.99f) && !r.Fits(float.NaN),"A measurement difference erased the tooltip.");
            string raw = File.ReadAllText(Path.Combine(TestProjectRoot,bridge+"ResourceReceipt.cs"));
            Assert(raw.Contains("DiplomaticViewerRules.KnowsMajor") && raw.Contains("view.Settlements.Exists") &&
                !raw.Contains("LeechingEmpireIndex") && !raw.Contains(".ReceivedCount ="), "Unauthorized source or computed delivery in bridge.");
        });
        Run("Society re-audit: no cross-city eligibility or cooldown is synthesized from per-target data",()=>
        {
            string status = V065Code(bridge+"Extractors/MetaEraEconomyExtractor.cs");
            string occupied = V065Code(bridge+"Extractors/OccupiedCityFacts.cs");
            string targets = V065Code(bridge+"Extractors/AffinityTargets.cs");
            Assert(!status.Contains("CityEligibility") && !status.Contains("cFlags ==") &&
                !targets.Contains("Common(") && targets.Contains("NativeValue.FiniteTurns") &&
                status.Contains("NativeValue.FiniteTurns") && occupied.Contains("NativeValue.ExactPrice(n.Value)"),
                "A partial timer, city count or eligibility became a generic verdict.");
            var c = JsonSerializer.Deserialize<EmpireCityCountsDto>("""{"CityCount":0,"OccupiedCityCount":0.00390625}""")!;
            Assert(c.CityCount==0 && c.CapturedCityCount==null && c.OccupiedCityCount==0.00390625m,
                "Unknown, true zero and fractional city counters collapsed.");
        });
        Run("Society re-audit: a cultural territory must remain explored, claimed and under the current seat",()=>
        {
            var v=FieldView(2);
            v.Map.ExploredTerritories=[new(){TerritoryIndex=0,OwnerEmpireIndex=2}];
            v.EraAndCulture.AffinityOrientation="Cultural";
            v.EraAndCulture.AffinityTargets=new(){ViewerEmpireIndex=2,Turn=v.Meta.Turn,SandboxFrame=v.Meta.SandboxFrame,
                Ability=AffinityGuard.Cultural,Targets=[new(){TargetId=0,FailureFlags=new string('X',730)}]};
            Assert(AffinityGuard.Controls(v,2,0) && AffinityChoices.Scoped(v),"Long native flags removed an owned territory.");
            Assert(!AffinityGuard.Controls(v,1,0) && !AffinityGuard.Controls(v,2,9) && !AffinityGuard.Controls(v,2,-1),
                "Invalid territory became an empire-level query.");
            v.Map.ExploredTerritories.Add(new(){TerritoryIndex=0,OwnerEmpireIndex=3});
            Assert(!AffinityGuard.Controls(v,2,0),"Duplicate territory row guessed a target.");
            bool Current(bool explored=true,bool claimed=true,int seat=2,int index=0,int owner=2)=>
                AffinityGuard.CurrentTerritory(seat,0,0,explored,2,index,claimed,owner);
            Assert(Current() && !Current(false) && !Current(claimed:false) && !Current(seat:1) &&
                !Current(index:1) && !Current(owner:0),"A transferred territory retained its old diagnostics.");
            var source=V065Code(bridge+"Orders/ProgressionAndEventsOrders.cs");
            var diag=V065Code(bridge+"SandboxOrderDiagnostics.cs");
            Assert(source.Contains("stillCurrent:()=>SandboxAccess.OwnExploredTerritory") &&
                diag.Contains("when SandboxAccess.OwnExploredTerritory") && !source.Contains("AffinityChoices.Ready"),
                "Territory reads must be gated both at dispatch and on diagnostic rechecks.");
        });

        Run("Society re-audit: the merchant guard binds identity and price without choosing an order or rejecting a new outcome",()=>
        {
            var v=FieldView();
            v.Economy.InfluenceStockExact=0;
            v.Economy.Resources=[new(){Name="Tungsten",MapResourceName="Resource47",HasAppeared=true}];
            v.Map.ExploredHexTiles[0].ResourceDepositIndex=43;
            v.Map.ExploredTerritories=[new(){TerritoryIndex=1,OwnerEmpireIndex=2,ExploredResourceDeposits=[
                new(){TerritoryIndex=1,OwnerEmpireIndex=2,DepositIndex=43,TileIndex=0,ResourceName="Resource47",
                    HasExtractor=true,ExtractorStateKnown=true,IsRansacked=true}]}];
            var q=new InvestmentQuoteDto{ViewerEmpireIndex=1,OwnerEmpireIndex=2,TileIndex=0,DepositIndex=43,
                Resource="Resource47",Outcome="FutureOutcome",InfluenceCostExact=500m};
            var x=v.EraAndCulture.PowerInvestor=new(){ViewerEmpireIndex=1,Turn=v.Meta.Turn,Deposits=[q]};
            var p=new Dictionary<string,string>{{"tileIndex","0"},{"depositIndex","43"},{"buyout","false"},
                {"review",InvestorGuard.Review(x,q,false)}};
            Assert(InvestorGuard.Match(v,p)==q && !PowerInvestorRules.Ready(v,q),"A client-only rule entered the scope check.");
            p["buyout"]="true";
            Assert(InvestorGuard.Match(v,p)==null,"The selected order was changed after review.");
            p["buyout"]="false";q.InfluenceCostExact+=.001m;
            Assert(InvestorGuard.Match(v,p)==null,"A changed price remained bound.");
            p["review"]=InvestorGuard.Review(x,q,false);v.Map.ExploredHexTiles[0].VisibilityState="ExploredFogged";
            Assert(InvestorGuard.Match(v,p)==null,"A stale foreign investment survived the loss of visibility.");
        });

        Run("Society re-audit: the selected religion and exact tier determine one named native order",()=>
        {
            var v=FieldView();
            var rel=v.Religion=new(){StateReligionIndex=-1,CanCreateFirstReligion=true,
                Tenets=[new(){TierIndex=0,IsAvailable=true,DefinitionName="Origin",OwnerReligionIndex=-1}]};
            GameActionCommandDto? Pick(string id)=>SimulationOrderToolHandler.TranslateToBridgeCommand("r","pick_tenet",
                new(){{"tenet",id}},v).Cmd;
            var first=Pick("Origin")!;
            Assert(first.Parameters["orderKind"]=="OrderCreateFirstReligion" && first.Parameters["expectedTier"]=="0" &&
                first.Parameters["expectedReligion"]=="-1" && !first.Parameters.ContainsKey("religionAffinity"),
                "A founding order was selected silently or got a fabricated affinity.");
            rel.Tenets.Add(new(){TierIndex=0,DefinitionName="ORIGIN",IsAvailable=true});
            Assert(Pick("Origin")==null,"Ambiguous tenet was selected.");
            rel.StateReligionIndex=2;rel.CurrentTierIndex=0;rel.CanCreateFirstReligion=false;
            rel.KnownReligions=[new(){ReligionIndex=2,LeaderEmpireIndex=1,Tier=0,FollowersCount=9}];
            rel.TenetTiers=[new(){TierIndex=1,CanChoose=true,FollowersThreshold=9,NumberOfRemainingTenets=1}];
            rel.Tenets=[new(){TierIndex=1,IsAvailable=true,DefinitionName="Next",OwnerReligionIndex=-1,ChooseFailureFlags="None"}];
            var next=Pick("Next");
            Assert(next!=null && next.Parameters["orderKind"]=="OrderChooseNextTenet" &&
                next.Parameters["expectedReligion"]=="2" && next.Parameters["expectedTier"]=="1",
                "A current leader could not bind the next tenet.");
            rel.KnownReligions[0].LeaderEmpireIndex=0;
            Assert(Pick("Next")==null,"A different leader's religion received the choice.");
        });

        Run("Society re-audit: choice and pending event identities are checked during dispatch",()=>
        {
            var source=V065Code(bridge+"Orders/ProgressionAndEventsOrders.cs");
            var main=source.IndexOf("private static bool SocietyCurrent",StringComparison.Ordinal);
            Assert(main>0 && source.IndexOf("AISnapshots.Religion",StringComparison.Ordinal)>main &&
                source.Contains("Monitor.TryEnter(mutex,0,ref taken)") &&
                source.Contains("stillCurrent:()=>SocietyCurrent(empireIndex,currentTurn,_=>NarrativeCurrent") &&
                source.Contains("stillCurrent:()=>SocietyCurrent(empireIndex,currentTurn,_=>MatchingOsmosisPopup") &&
                source.Contains("me=>TenetCurrent(me,name,religion,tier,affinity)") &&
                source.Contains("CultureReadings.Read(empireIndex)") && !source.Contains("TryGetGameSnapshotEmpireInfo"),
                "A stale UI choice or cross-thread event read can reach dispatch.");
        });

        Run("Society re-audit: mutable reminder metadata, genuinely empty notifications and this player's own assets",()=>
        {
            NoticeConfig.ReminderPeriod=17;
            Assert(NotificationGuard.ReminderPeriod(typeof(NoticeConfig))==17 &&
                NotificationGuard.ReminderPeriod(typeof(NoticeData))==null,"A static duration was mistaken for an instance.");
            NoticeConfig.ReminderPeriod=0;
            Assert(NotificationGuard.ReminderPeriod(typeof(NoticeConfig))==0 && NotificationGuard.Fieldless(typeof(EmptyNotice)) &&
                !NotificationGuard.Fieldless(typeof(NoticeConfig)) && !NotificationGuard.Fieldless(typeof(NoticeData)),
                "A stale period or discarded notification appeared complete.");
            var v=FieldView();v.Meta.EmpireGuid=80;
            v.Settlements=[new(){SettlementGuid=100,Districts=[new(){DistrictGuid=101}]}];
            var assets=NotificationGuard.Assets(v,1);
            Assert(new ulong[]{80,100,101,700,71,33,31}.All(assets.Contains) && !assets.Contains(500) &&
                !assets.Contains(0) && NotificationGuard.Assets(v,0).Count==0,"A seat crossed the ownership boundary.");
        });

        Run("Society re-audit: notification ordinals remain intact and sensitive mask names are withheld",()=>
        {
            Assert(NativeFlags.Describe(EventOrdinal.Three)=="Three" && NativeFlags.Describe((EventOrdinal)12)=="12" &&
                NativeFlags.Describe(EventBits.A|EventBits.B)=="A|B" &&
                NativeFlags.Read(EventBits.Wide|EventBits.A)?.MaskHex=="0x8000000000000001",
                "Ordinal composition or high-bit truncation.");
            Assert(NativeFlags.Read(EventBits.HiddenArmy|EventBits.A)==null &&
                NativeFlags.Describe(EventBits.HiddenArmy|EventBits.Wide)==null,"A hidden name bypassed mask redaction.");
        });

        Run("Society re-audit: a dependent formula is not literal zero and new public technology effects are visible",()=>
        {
            var row=new NarrativeEffectDto{Kind="SimulationEventEffect_AddFame",AmountRpnDefinition="AwardByEra",Amount=0};
            var effect=NarrativeEffects.Lines(new(){Effects=[row]},true).Single();
            Assert(effect.Contains("AwardByEra") && !effect.Contains("Fame 0"),"A dynamic award was shown as zero.");
            row.AmountRpnDefinition=null!;
            Assert(NarrativeEffects.Lines(new(){Effects=[row]},true).Single()=="Fame 0","A real zero was lost.");
            var tech=new TechnologyNodeDto{PublicEffects=[new(){Kind="SimulationEventEffect_FutureType",Amount=1.125m}]};
            Assert(NarrativeEffects.Technology(tech).Single()=="FutureType +1.125","An unlisted technology effect was dropped.");
            var code=V065Code(bridge+"Extractors/SocietyWondersEventsExtractor.cs");
            Assert(code.Contains("PublicEffect(entry?.SimulationEventEffect)") && code.Contains("PublicEffect(effect)") &&
                code.Contains("eff.Hidden || !ActiveContent(eff.DlcPrerequisite)") &&
                !V065Code(bridge+"SandboxAccess.cs").Contains("FiLocParamFloatValue"),"A hidden effect or default numeric placeholder leaked.");
        });

        Run("Society re-audit: public end state stays separate from client summaries and disabled pollution",()=>
        {
            var v=FieldView();
            var end=v.Meta.EndGame;
            end.EndGameStatus="NotEnded";end.TurnLimit=250;
            end.Conditions=[new(){TypeName="Pollution",IsEnabled=true},new(){TypeName="TurnLimit",IsEnabled=true,TurnLimit=300}];
            v.Economy.PollutionEnabled=false;
            v.Economy.GlobalPollutionStockExact=v.Economy.GlobalEndGamePollutionThresholdExact=0m;
            string saved=JsonSerializer.Serialize(end);
            string panel=EnginePanelInspector.FormatEndGameStatusLine(v);
            Assert(panel.Contains("Turn=127/250") && !panel.Contains("[REACHED]") &&
                EndGameViewerProgress.Standing(v)?.GlobalPollutionReached==null &&
                saved==JsonSerializer.Serialize(end),"A local estimate altered the native observation.");
            var reader=V065Code(bridge+"SandboxLegalityAccess.cs");
            var projection=V065Code(bridge+"Extractors/EndGameFacts.cs");
            Assert(reader.Contains("EndGameConditionType? TriggeredType") && !reader.Contains("FiEndGameTriggeredCondition") &&
                !projection.Contains("EndGameViewerProgress.") && !projection.Contains("GlobalPollutionReached"),
                "A pending trigger or a manufactured counter overrode the public condition.");
        });
    }
}
