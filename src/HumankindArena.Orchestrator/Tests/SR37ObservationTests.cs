using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.Orchestrator.Llm;
using System.Text.Json;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunSR37Observations(Action<string,Action> run)
    {
        RunSR37PanelCoverage(run);
        run("R273 unclaim quote and claim stock notes require consistent readings", () =>
            Assert(R273UnclaimTests.Run(true,true)==81, "Unclaim checks did not complete."));
        run("R273 local and global project amounts remain distinct on compact and wonder pages", () =>
            Assert(R273SharedReadTests.Run(true)==139, "Shared project view checks did not complete."));
        RunDelayedPlacementTests(run);
        RunMovementInvestmentTests(run);
        RunQueueRowTests(run);
        RunPendingRoundNotice(run);
        RunReadAlertTests(run);
        RunTurnEconomicTests(run);
        RunQueryFaultTests(run);
        RunLedgerWriterTests(run);
        MatchTelemetryRecorder.ActionViewJournal308Tests.Register(run);
        ActionPageCodec309Tests.Register(run);
        MatchTelemetryRecorder.PackedActionViews309Tests.Register(run);
        RunOwnMemberTests(run);
        RunTerritorySelectorRecoveryTests(run);
        RunSiegeParticipationTests(run);
        RunInvestmentReceiptTests(run);
        RunVisibleTargetTests(run);
        RunCampMenuBudgetTests(run);
        RunModeReadingTests(run);
        RunWorkplaceRankTests(run);
        RunWorkerCapacity275(run);
        RunWorkerSlotHints275(run);
        RunMarchReadings(run);
        RunUnitCollectionChecks(run);
        RunProviderAttemptTests(run);
        RunTrialPauseBindings(run);
        RunPublicStarFormulaTests(run);
        RunLookupDirections274(run);
        RunAxisDirections290(run);
        RunCampUpgradePriceChecks(run);
        RunAttachmentChecks(run);
        RunFoundingTransitChecks(run);
        RunAgreementLevelChecks(run);
        RunSignedLevelChecks(run);
        RunSignedPeace283(run);
        RunStrengthReadback259(run);
        RunExtractorObservationChecks(run);
        RunCityResearchChecks(run);
        RunCampRejectionChecks(run);
        RunCulturalGuideChecks(run);
        RunCulturalCursorChecks(run);
        RunProposalNameChecks(run);
        RunEndPhaseChecks(run);
        RunMeetingTermsChecks(run);
        RunOsmosisScienceChecks(run);
        RunDepositPermissionChecks(run);
        RunConstructionProgressChecks(run);
        RunTerritoryDistrictTests(run);
        RunVacantTileTests(run);
        RunBuyoutForecastTests(run);
        RunMigrationChangeTests(run);
        RunRouteContinuationTests(run);
        run("SR37 read time, map fog and unconfirmed occupancy", () =>
            Assert(R273TerritorySightTests.Run(true) == 34, "Territory sight checks did not complete."));
        RunPreviewIssueChecks276(run);
        run("SR37 battle preview during a current annexation", () =>
            Assert(R273AnnexPreviewTests.Run(true) == 67, "Annexation preview checks did not complete."));
        run("SR37 visible zero setup quotes and unknown receipt channels", () =>
            Assert(R272VisibleTests.Run(true, true) == 78, "Visible trade and resource checks did not complete."));
        run("SR37 strike and ransack ownership readouts", () =>
            Assert(R272WarNoticeTests.Run(true) == 35, "War notice checks did not complete."));
        run("SR37 optional sea condition and current warning identity", () =>
            Assert(R272SeaStatusTests.Run(true) == 52, "Sea condition checks did not complete."));
        RunFirstTradeTests(run);
        RunCivicIdentityTests(run);
        RunExtractorConflictTests(run);
        RunFirstReligionTests(run);
        RunResourceLagTests(run);
        RunClaimTermTests(run);
        RunWithdrawalTests(run);
        RunRoutedMatchupTests(run);
        RunCatalogSourceTests(run);
        RunPanelReadAlertTests(run);
        RunRouteAlertTests(run);
        RunConvertedDemandTests(run);
        RunSelectorBoundaryTests(run);
        RunQueueScienceTests(run);
        RunTradeBudgetTests(run);
        RunMissingModeTests(run);
        RunArmyPathTimeTests(run);
        RunListedRoute275(run);
        RunSharedSiteReceiptTests(run);
        RunFundingShiftTests(run);
        NonLethalTacticalImpact20Tests.RunVisibleTileChecks(run);
        run("SR37-18 era star queries require an exact public rule and never borrow progress from an orientation",()=>
        {
            var v=FieldView(0);var m=v.Meta;m.BridgeVersion=ArenaRelease.Current;m.Turn=2;m.SandboxFrame=223;
            string rule="Fame_EraStar_Scientist";
            var request=DefinitionInspectFormatter.BuildInspectionRequest(
                new Dictionary<string,string>{{"definitionType","era"},{"definitionName",rule}},v).Request!;
            MatchRulesSnapshotDto Rules()=>new(){GameId=m.GameId,LoadId=m.LoadId,ExtractedTurn=2,SandboxFrame=225,
                TimelineAndEras=new(){EraStars=[new(){DefinitionName=rule,GameplayOrientation="Scientist",MaxFameRewardExact=100,
                    EnableGameplayOrientationBonus=true,GameplayOrientationFactor=.5f,BaseRpnName=rule+"_Base",LevelsCount=3,
                    Levels=Enumerable.Range(1,3).Select(n=>new EraStarLevelRuleDto{LevelIndex=n,
                        UseCustomDelta=false,DeltaRpnName=rule+"_Level"+n}).ToList()}]}};
            var rules=Rules();
            string? Get()=>InspectionAndMetaToolHandler.ExplainEraStar(v,0,2,request,rules);
            v.EraAndCulture.EraStars=[new(){DefinitionName="Fame_EraStar_Prehistoric_Knowledge",Orientation="Scientist",
                CurrentScoreExact=33,NextThresholdExact=111,MaxLevel=1,UnlockedLevel=1}];
            var first=Get();
            Assert(first!=null && first.Contains("public rules T2 F225") && first.Contains("Player E0 T2 F223") &&
                first.Contains("MaxFame basis 100") && first.Contains("No unique current progress") &&
                first.Contains("L3 formula "+rule+"_Level3") && first.Contains("cultures") && !first.Contains("Score 33"),
                "Star incorrectly bound to the same orientation in a different era");
            var exact=new EraStarDto{DefinitionName=rule,Orientation="Scientist",CurrentScoreExact=5.125m,
                NextThresholdExact=9,MaxLevel=3,UnlockedLevel=1};
            v.EraAndCulture.EraStars.Add(exact);
            Assert(Get()?.Contains("Exact star level 1/3 | Score 5.125 | Next 9")==true,"No exact progress");
            exact.AllThresholdsExact=[2m,9m,25m];
            exact.EarnedTiers=[new(){Level=1,UnlockTurn=1,UnlockedRewardExact=0}];
            exact.FameRewardExact=250.125m;exact.FameRewardKnown=true;
            string detail=Get()!;
            var panel=CurrentRulesPanel.Format(v,rules,null,"eras_stars");
            foreach(string s in new[]{detail,panel})
                Assert(s.Contains("Earned L1 T1 Fame 0") && s.Contains("Current L2 Fame 250.125") &&
                    s.Contains("Goals L1 2, L2 9, L3 25") && !s.Contains("Current L3") &&
                    s.Contains(CurrentRulesPanel.StarBasisHelp),"Star reward conflicts "+s);
            exact.LocalizedOrientation="Scholarly";rules.LoadId=null!;
            string legacy=CurrentRulesPanel.Format(v,rules,null,"eras_stars");
            Assert(legacy.Contains("(Scholarly)") && !legacy.Contains("Current L2 Fame") && Get()==null,
                "Legacy label confused with a current award");
            rules=Rules();exact.FameRewardKnown=false;
            Assert(Get()!.Contains("Current L2 Fame unknown"),"Unobserved reward exposed");
            exact.FameRewardKnown=true;exact.FameRewardExact=0;
            Assert(Get()!.Contains("Current L2 Fame 0"),"Zero and unknown collapsed");
            exact.EarnedTiers[0].UnlockTurn=3;exact.EarnedTiers[0].UnlockedRewardExact=9999;
            Assert(!Get()!.Contains("9999"),"Future reward");
            exact.EarnedTiers[0].UnlockTurn=2;exact.EarnedTiers.Add(exact.EarnedTiers[0]);
            Assert(Get()!.Contains("Earned Fame unknown"),"Duplicate historical reward");
            exact.MaxLevel=4;Assert(!Get()!.Contains("Current L2"),"Mismatched level count");
            exact.MaxLevel=3;exact.Orientation="Builder";Assert(!Get()!.Contains("Current L2"),"Mismatched orientation");
            exact.Orientation="Scientist";
            exact.UnlockedLevel=3;Assert(Get()?.Contains("Next complete")==true && !Get()!.Contains("Current L"),"Max level invented another target");
            v.EraAndCulture.EraStars.Add(exact);Assert(Get()?.Contains("Score 5.125")==false,"Duplicated player entry");
            var pick=rules.TimelineAndEras.EraStars[0].Levels[1];pick.UseCustomDelta=true;pick.CustomDeltaExact=2.125m;
            Assert(Get()?.Contains("L2 delta 2.125")==true && Get()?.Contains("_Level2")==false,"RPN overrode a public custom level");
            foreach(Action<MatchRulesSnapshotDto> edit in new Action<MatchRulesSnapshotDto>[]{
                x=>x.LoadId="other",x=>x.GameId="other",x=>x.ExtractedTurn=1,x=>x.SandboxFrame=222,
                x=>x.TimelineAndEras.EraStars.Add(x.TimelineAndEras.EraStars[0]),
                x=>x.TimelineAndEras.EraStars[0].Levels[1].LevelIndex=1,
                x=>x.TimelineAndEras.EraStars[0].Levels[0].UseCustomDelta=null,
                x=>x.TimelineAndEras.EraStars[0].Levels[0].DeltaRpnName="untrusted\ntext",
                x=>x.TimelineAndEras.EraStars[0].MaxFameRewardExact=-1,
                x=>x.TimelineAndEras.EraStars[0].LevelsCount=2,
                x=>x.TimelineAndEras.EraStars[0].GameplayOrientationFactor=float.NaN}){
                rules=Rules();edit(rules);Assert(Get()==null,"Stale, incomplete or ambiguous star passed");
            }
            rules=Rules();request.DefinitionName=rule+"_Base";Assert(Get()==null,"Formula became a star");
            request.DefinitionName=rule+"_Level2";Assert(Get()==null,"Level became a star");
            request.DefinitionName="Era0";Assert(Get()==null,"Ordinary Era shadowed");
            request.DefinitionName=rule;request.ContextArmyId="687";Assert(Get()==null,"Foreign context attached");
            request.ContextArmyId="";Assert(InspectionAndMetaToolHandler.ExplainEraStar(v,1,2,request,rules)==null,"Foreign viewer");
        });

        run("SR37-21 map_hex records only canonical natural sites on the selected player's explored cells",()=>
        {
            var v=FieldView(1);var m=v.Meta;m.Turn=2;m.SandboxFrame=95;v.Map.HexTilesIncluded=true;
            var first=v.Map.ExploredHexTiles.Single(h=>h.TileIndex==0);
            first.PoiName="POI_NaturalModifier18";
            var other=v.Map.ExploredHexTiles.Single(h=>h.TileIndex==1);
            other.PoiName="POI_NaturalModifier03";
            string cell="[Map E1 T2 frame 95 page 1/1]\n- **(0,0)**";
            string? Read(string type="map_hex")=>MapPageReading.Capture(type,cell,v,1,2,95)?.Cells.SingleOrDefault()?.NaturalSite;
            Assert(Read()==first.PoiName && Read("map_pins")==null,"Other tool or unprinted site");
            first.LandmarkName=first.PoiName;first.PoiName="POI_ResourceDeposit99";
            Assert(Read()=="","An undiscovered deposit became a natural site");
            first.PoiName="";Assert(Read()==first.LandmarkName,"Eligible fallback site omitted");
            first.PoiName="POI_NaturalModifier18 [secret]";Assert(Read()=="","Unexpected free text");
            first.VisibilityState="Unexplored";first.PoiName="POI_NaturalModifier18";
            Assert(Read()==null && MapPageReading.Capture("map_hex",cell,v,1,2,96)==null,"Unexplored or wrong clock");
        });

        run("SR37-29 selected catalog counts retain engine flags and distinguish population shortfalls from build capacity",()=>
        {
            var v=FieldView(0);v.Meta.BridgeVersion=ArenaRelease.Current;
            var tribe=new AvailableConstructionDto{DefinitionName="LandUnit_Era0_Common_Tribesmen",Category="Unit",
                IsAvailable=true,FailureFlags="None",FullFailureFlags="NotEnoughPopulation",
                PopulationInstantExact=1,PopulationInstantCost=0};
            var camp=new SettlementCompleteState{Status="Camp",SettlementGuid=746,Population=1,IsAbleToProduce=true,
                LiveMeasures=new(){ExactYields=new(){Population=0}},AvailableConstructions=[tribe]};
            v.Settlements=[camp];
            string Summary()=>EnginePanelInspector.SettlementIndex(v);
            Assert(Summary().Contains("Queue unavailable") && !Summary().Contains("city production status only"),"Unobserved queue assumed empty");
            camp.ObservedConstructionQueueLength=0;
            Assert(Summary().Contains("Unit=1 [flagged=1, population short=1 (requires 1, have 0)]") &&
                Summary().Contains("city production status only"),"A flagged unit was offered as ready");
            camp.LiveMeasures.ExactYields.Population=1;
            Assert(Summary().Contains("Unit=1 [flagged=1]") && !Summary().Contains("population short="),
                "Ignored an independent flag or invented a shortfall");
            tribe.FullFailureFlags="None";camp.LiveMeasures.ExactYields.Population=.999m;
            Assert(Summary().Contains("Unit=1 [population short=1 (requires 1, have 0.999)]"),
                "Rounded population made an unaffordable unit appear ready");
            camp.AvailableConstructions.Add(new(){IsAvailable=true,Category="Unit",PopulationInstantExact=0,
                DefinitionName="Zero",FailureFlags="None",FullFailureFlags="None"});
            Assert(Summary().Contains("Unit=2 [population short=1]"),"Mixed options shared one price");
            tribe.IsAvailable=false;Assert(!Summary().Contains("population short="),"Unavailable row was counted");
            tribe.IsAvailable=true;tribe.PopulationInstantExact=null;tribe.PopulationInstantCost=null;
            Assert(!Summary().Contains("population short="),"Missing cost became a positive cost");
        });
        run("SR37 prior route shown after direct founding only when the two visible positions and actors match",()=>{
            EmpireCompleteHumanView Sample(bool pre){
                var v=FieldView(1);var m=v.Meta;m.WorldWidth=8;m.WorldHeight=6;m.IsAlive=true;
                m.GameId="g";m.LoadId="l";m.EmpireIndex=1;m.Turn=3;m.BridgeVersion="0.6.20";
                m.SandboxFrame=pre?12:15;m.SeatObservationSequence=pre?8:9;m.WorldSeed=null;
                m.CapturedAtUtc=DateTimeOffset.Parse(pre?"2026-12-01T12:00:01Z":"2026-12-01T12:00:02Z");
                v.Military.OwnArmies=[new(){ArmyGuid=84,OwnerEmpireIndex=1,TileIndex=17,Column=1,Row=2,
                    MovementSpeed=4,IsAutoExplore=false,GoToDestinationTileIndex=pre?27:null,GoToDestinationTurn=pre?2:null,
                    OwnCondition=new(){IsLockedByBattle=false,OwnRosterVerified=true,HasGoToAction=pre,CanFurtherGoToAction=false},
                    UnitsTotalCount=1,Units=[new(){UnitGuid=90,MovementRatio=0,MovementRatioExact=0}]}];
                v.Map.HexTilesIncluded=true;v.Map.ExploredHexTiles=[
                    new(){TileIndex=17,Column=1,Row=2,VisibilityState="LiveVisible",VisibleArmyGuid=84},
                    new(){TileIndex=27,Column=3,Row=3,VisibilityState="LiveVisible",VisibleArmyGuid=0}];
                v.Settlements=[];if(!pre)v.Settlements.Add(new(){SettlementGuid=91,TileIndex=17,Column=1,Row=2,Status="Camp"});
                return v;
            }
            var a=Sample(true);var b=Sample(false);
            string Read()=>FoundingMovement.Observation(a,b,"found_outpost","OrderArmySettle",84,17);
            bool NoRoute()=>!Read().Contains("Previous destination");
            Assert(Read().Contains("Previous destination (3,3) active at F12. No active route at F15. Army 84 remains at (1,2).") &&
                Read().Contains("MP 0/4 -> 0/4"),"No lost-route observation.");
            b.Military.OwnArmies[0].OwnCondition.HasGoToAction=true;Assert(NoRoute(),"Route retained.");
            b=Sample(false);b.Settlements.Clear();Assert(NoRoute(),"Missing city.");
            b=Sample(false);b.Military.OwnArmies[0].GoToDestinationTurn=0;Assert(NoRoute(),"Residual route turn.");
            b=Sample(false);a.Map.ExploredHexTiles[1].VisibilityState="ExploredFogged";
            Assert(NoRoute() && Read().Contains("MP 0/4 -> 0/4"),"Fogged destination.");
            a=Sample(true);a.Meta.SeatObservationSequence=10;Assert(NoRoute(),"Stale view.");
        });
        run("SR37-17 direct founding distinguishes retained units with no MP from missing or deferred evidence",()=>
        {
            EmpireCompleteHumanView Sheet(int frame,decimal first,decimal second){
                var v=FieldView(0);v.Meta.Turn=1;v.Meta.BridgeVersion=ArenaRelease.Current;v.Meta.SandboxFrame=frame;
                v.Military.OwnArmies=[new(){ArmyGuid=687,TileIndex=0,Column=0,Row=0,MovementSpeed=4,OwnerEmpireIndex=0,
                    OwnCondition=new(){OwnRosterVerified=true},UnitsTotalCount=2,Units=[
                    new(){UnitGuid=688,MovementRatio=(float)first,MovementRatioExact=first},
                    new(){UnitGuid=733,MovementRatio=(float)second,MovementRatioExact=second}]}];
                return v;
            }
            var a=Sheet(77,.5m,.75m);var b=Sheet(83,0,0);
            string Observe(string action="found_outpost",string order="OrderArmySettle")=>
                FoundingMovement.Observation(a,b,action,order,687,0);
            string note=FoundingMovement.PlacementNote(a,687,0);
            Assert(note.Contains("0 MP") && note.Contains("UnitCost=0") && note.Contains("Input F77 army 687 MP=2/4"),
                "Placement price alone hides movement");
            Assert(Observe().Contains("MP 2/4 -> 0/4 (F77 to F83)") && Observe().Contains("0 MP (2/2)") &&
                Observe(order:"OrderArmyConvertToCity")==Observe(),"No movement receipt");
            Assert(Observe("goto_and_settle","OrderGoToAndSettle")=="" && Observe(order:"OrderGoTo")=="" &&
                Observe("move_army")=="","Route claimed a direct placement cost");
            b=Sheet(83,0,.25m);Assert(!Observe().Contains("All remaining"),"Minimum MP was treated as all units empty");
            b=Sheet(83,0,0);b.Military.OwnArmies[0].Units.Reverse();
            Assert(Observe().Contains("0 MP (2/2)"),"Sorted unit identity");
            b.Military.OwnArmies[0].Units[0].UnitGuid=722;Assert(Observe()=="","Changed actor");
            b=Sheet(83,0,0);b.Military.OwnArmies[0].Units[1].MovementRatio=.25f;Assert(Observe()=="","Conflicting ratios");
            b=Sheet(83,0,0);b.Meta.LoadId="other";Assert(Observe()=="","Other load");
            b=Sheet(77,0,0);Assert(Observe()=="","Same frame");
            b=Sheet(83,0,0);b.Military.OwnArmies.Clear();Assert(Observe()=="","Consumed army invented");
        });

        RunSR37QueuePanelCoverage(run);
        RunSR37PassiveWindows(run);
        RunSR37RouteStatus(run);
        RunSR37RouteProof(run);
        RunSR37QueueReceipts(run);
        RunSR37Ordering(run);
        RunSR37WakeReceipts(run);
        RunSR37CellGuidance(run);
        RunSR37ApproachTests(run);
        RunDelayedBattle281(run);
        RunSR37TerritoryHints(run);
        RunSR37ClockTests(run);
        run("SR37-12 a remembered settlement reports only the bound input and never issues a fallback",()=>
        {
            var v=FieldView(2);v.Meta.BridgeVersion=ArenaRelease.Current;
            var a=FieldIdentity.Army(v,33);a.TileIndex=0;a.Column=0;a.Row=0;a.OwnCondition=new(){OwnRosterVerified=true};
            v.Map.ExploredHexTiles[1].VisibilityState="ExploredFogged";
            var args=new Dictionary<string,string>{{"armyId","33"},{"x","1"},{"y","0"},{"mode","move"},{"convertIntoCity","false"},{"maxTurns","3"}};
            var cmd=SimulationOrderToolHandler.TranslateToBridgeCommand("input","found_outpost",args,v).Cmd!;
            var ticket=new GameActionResultDto{ActionType=cmd.ActionType,ActionId=cmd.ActionId,OrderResponse="SettlementCursorUnconfirmed"};
            string Read()=>SimulationOrderToolHandler.SiteRejection(cmd,ticket,v)!;
            var note=Read();
            Assert(note.Contains("army 33 at (0,0), selected site (1,0), maxTurns=3.") &&
                note.Contains("No alternative order was issued.") && note.Contains("move alone"),note);
            ticket.ValidationStatus="TileIsOccupied";ticket.PathResultStatus="Success";ticket.Message="private";
            ticket.OrderResponse="Invalid";ticket.OrderType="OrderGoToAndSettle";ticket.PostOrderResponse="Invalid";
            Assert(note==Read(),"Hidden status changed a fog response.");
            v.Map.ExploredHexTiles[1].DistrictName="SECRET_UNOBSERVED";
            Assert(note==Read(),"Hidden district changed feedback.");
            v.Meta.SandboxFrame++;Assert(!Read().Contains("Input F"),"Stale input frame.");
            v.Meta.SandboxFrame--;cmd.Parameters["observedRoster"]="999999";
            Assert(!Read().Contains("Input F"),"Unmatched roster.");
        });
        RunSR37PathDenials(run);
        RunSR37SiegeFeedback(run);
        RunSR37SharedAndForeign(run);
        run("SR37-24 battle 828 labels a participant wildlife side without a strategic army contact",()=>
        {
            var v=FieldView(3);v.Meta.BridgeVersion=ArenaRelease.Current;v.Meta.NumberOfMajorEmpires=4;
            v.Diplomacy.KnownMinorFactions.Clear();v.Military.VisibleForeignArmies.Clear();
            var b=new BattleCompleteState{BattleGuid=828,AttackerEmpireIndex=72,DefenderEmpireIndex=3,
                AttackerIsWildlife=true,BattleState="Confirmation"};
            v.Military.ActiveBattles=[b];
            string Who()=>OfficialEnglishLocalization.FormatEmpireActorLabel(v,72);
            Assert(Who().Contains("Wildlife") && !Who().Contains("72"),"Wildlife side lost or incorrect contact exposed.");
            b.AttackerIsWildlife=null;Assert(!Who().Contains("Wildlife")&&!Who().Contains("Minor"),"Inferred a class by index.");
            b.AttackerIsWildlife=true;b.DefenderEmpireIndex=0;Assert(!Who().Contains("Wildlife"),"Third-party battle leaked.");
            b.AttackerEmpireIndex=3;b.DefenderEmpireIndex=72;b.DefenderIsWildlife=true;b.AttackerIsWildlife=null;
            Assert(Who().Contains("Wildlife"),"Defender wildlife lost.");
            v.Military.ActiveBattles.Add(b);Assert(!Who().Contains("Wildlife"),"Duplicate battle inferred.");
        });
        run("SR37-12 tactical feedback includes own observed cells and distinguishes coincident damage",()=>
        {
            EmpireCompleteHumanView Build(int frame,int x,float hp)
            {
                var view=FieldView(3);view.Meta.BridgeVersion=ArenaRelease.Current;view.Meta.SandboxFrame=frame;
                var battle=new BattleCompleteState{BattleGuid=828,BattleState="Deployment",AttackerEmpireIndex=72,DefenderEmpireIndex=3,
                    ViewerTurn=new(){EmpireIndex=3,BattleState="Deployment"},Report=new(){Units=[
                        new(){UnitGuid=697,BattleUnitGuid=829,ArmyGuid=696,EmpireIndex=3,
                            IsVisibleToViewer=true,Column=x,Row=0,TileIndex=x,HealthRatio=hp},
                        new(){BattleUnitGuid=1001,EmpireIndex=72,IsVisibleToViewer=true,Column=0,Row=1,TileIndex=1,HealthRatio=hp}
                    ]}};
                view.Military.ActiveBattles=[battle];return view;
            }
            var b=Build(517,0,1f);var f=Build(520,1,0.77f);
            var c=new GameActionCommandDto{ActionType="battle_tactical",
                Parameters=new(){{"operation","move_unit"},{"battleGuid","828"},{"battleUnitGuid","829"}}};
            string Feedback()=>SimulationOrderToolHandler.ObservedTacticalChange(c,b,f);
            string text=Feedback();
            Assert(text.Contains("battleUnitId=829 position (0,0) -> (1,0) HP 100% -> 77%") &&
                !text.Contains("1001") && text.Contains("Other actions"),"Own or foreign observations confused.");
            f.Military.ActiveBattles[0].Report.Units[0].IsVisibleToViewer=false;
            Assert(Feedback()=="","Hidden unit echoed.");
            f=Build(520,1,0.77f);f.Meta.LoadId="another";Assert(Feedback()=="","Different loads combined.");
        });
        run("SR37-15 failed unit and era definitions share only current own IDs",()=>
        {
            var v=FieldView();var m=v.Meta;
            v.EraAndCulture.CurrentEraName="Era1";
            var own=v.Military.OwnArmies.Single(a=>a.ArmyGuid==33);
            own.OwnCondition=new(){OwnRosterVerified=true};own.UnitsTotalCount=own.Units.Count;
            own.Units[0].DefinitionName="LandUnit_Era1_Common_Scouts";
            var q=new DefinitionInspectionRequestDto{DefinitionType="unit",DefinitionName="LandUnit_Era0_Common_Scouts"};
            var e=new DefinitionInspectionDto{GameId=m.GameId,LoadId=m.LoadId,Turn=m.Turn,SandboxFrame=m.SandboxFrame,
                ViewerEmpireIndex=m.EmpireIndex,DefinitionName=q.DefinitionName,DefinitionType=q.DefinitionType,FailureReason="DefinitionNotFound"};
            string Read()=>PlayerLookupRecovery.Hint(q,e,v,"DefinitionNotFound");
            Assert(Read().Contains("LandUnit_Era1_Common_Scouts") && !Read().Contains("LandUnit_Era0_Common_Scouts"),
                "Own unit card missing or guessed alternative accepted.");
            own.OwnCondition.OwnRosterVerified=false;
            Assert(!Read().Contains("LandUnit_Era1_Common_Scouts"),"Unverified roster emitted.");
            q.DefinitionType=e.DefinitionType="era";q.DefinitionName=e.DefinitionName="Fame_EraStar_Builder_Level1";
            Assert(Read().Contains("Era1") && Read().Contains("stars"),"Wrong era route.");
            e.ViewerEmpireIndex++; Assert(Read()=="","Wrong empire.");
        });
        run("SR37-12 an observed wildlife result requires the right battle, seat, current notice and pin",()=>
        {
            var start=FieldView(3);var finish=FieldView(3);
            foreach(var v in new[]{start,finish}){
                v.Meta.BridgeVersion=ArenaRelease.Current;v.Meta.NumberOfMajorEmpires=4;v.Meta.Turn=3;
                v.EventsAndNotifications=new(){NotificationCount=0,NotificationsTruncated=false,UnreadableNotificationCount=0,RecentNotifications=[]};
            }
            finish.Meta.SandboxFrame++;
            var old=new BattleCompleteState{BattleGuid=828,BattleState="ContenderRound",AttackerEmpireIndex=72,
                AttackerIsWildlife=true,DefenderEmpireIndex=3,ViewerTurn=new(){EmpireIndex=3,OwnContenderVerified=true,
                    OwnGroupRole="Defender",BattleState="ContenderRound"}};
            start.Military.ActiveBattles.Add(old);finish.Military.ActiveBattles.Clear();
            var record=new TurnNotificationDto{ViewerEmpireIndex=3,ObservedAtTurn=3,FirstSeenTurn=3,IsNewThisTurn=true,
                DataType="BattleAftermathNotificationData",Category="BattleAftermath",Status="None",Flags="None",NotificationId=20,
                Fields=new(){{"BattleGUID","828"},{"OwnGroupRole","Defender"},{"DefenderEmpireIndex","3"},
                    {"DefenderResult","Victory"},{"DefenderUnits","1"},{"DefenderDeadUnits","0"},
                    {"WasSiege","False"},{"NumberOfRounds","3"},{"VictoryType","Attrition"}}};
            finish.EventsAndNotifications.NotificationCount=1;finish.EventsAndNotifications.RecentNotifications.Add(record);
            finish.Military.ReportAcknowledgements=[new(){Viewer=3,Turn=3,ResultBattleGuid=828,Action="ack_battle_aftermath",
                ReportId=new string('F',64),Phase="None",OwnParticipationVerified=true}];
            string Result()=>SimulationOrderToolHandler.EndRoundAftermath(start,finish,old);
            Assert(Result().Contains("Victory (Attrition)") && Result().Contains("losses=0/1"),"Missing participant result.");
            record.ViewerEmpireIndex=0;Assert(Result()=="","Opponent's result.");record.ViewerEmpireIndex=3;
            old.AttackerIsWildlife=null;Assert(Result()=="","Inferred missing opponent.");old.AttackerIsWildlife=true;
            record.Fields["DefenderDeadUnits"]="2";Assert(Result()=="","Impossible losses.");record.Fields["DefenderDeadUnits"]="0";
            finish.Military.ReportAcknowledgements.Clear();Assert(Result()=="","No matching current pin.");
        });
        run("SR37-19 require a measured, unsent continuation before classifying a local pause",()=>
        {
            var model=new LlmEndpointProfile{MaxOutputTokens=65536};
            var check=new RequestBudgetCheck("EqualBudgetResearch",320000,65536,1000000,857137,null,342855,"EstimatedInputCapExceeded");
            LlmCallAuditRecord Blocked()=>new(){
                Turn=3,EmpireIndex=3,Round=39,CallIndexWithinTurn=39,SubPhaseIndex=1,PhaseKind="Interactive",CallSequence=179,
                RequestedModel=model.Model,ReasoningEffort=model.ReasoningEffort,MaxOutputTokens=model.MaxOutputTokens,
                WireMatches=false,StreamRequested=false,ReturnedToolDigests=[],FinalTransportStage="BudgetPreflight",
                ErrorMessage=check.PreflightViolation!,BudgetCheck=check,BudgetMode=check.Mode,EffectiveInputTokenCap=320000,
                EffectiveInputBudgetTokens=320000,ConfiguredContextWindowTokens=1000000,EffectiveOutputReserveTokens=65536};
            bool Ok(LlmCallAuditRecord r)=>TrialReplies.InspectPauseRecoverability(r,80,model).Recoverable;
            Assert(Ok(Blocked()) && !TrialReplies.Recoverable(Blocked(),39,model),"Local pause renewed budget or no remaining calls.");
            foreach(Action<LlmCallAuditRecord> edit in new Action<LlmCallAuditRecord>[]{
                x=>x.Attempts=1,x=>x.PriorHttpStatuses=[503],x=>x.HttpStatusCode=500,x=>x.CommandCount=1,x=>x.PromptTokens=0,
                x=>x.RequestId="id",x=>x.ResponseChars=2,x=>x.StreamRequested=null,x=>x.WireMatches=true,x=>x.RequestSha256="x",
                x=>x.Round=1,x=>x.UsageReported=true,x=>x.ParallelToolCallsWireSent=true,x=>x.ReasoningChars=1,x=>x.ServedModel=model.Model,
                x=>x.BudgetCheck=null,x=>x.BudgetCheck=check with{ActualInput=90},x=>x.EffectiveInputTokenCap=12,
                x=>x.BudgetCheck=check with{EstimatedInputTokens=300000},x=>x.BudgetCheck=check with{CandidateUtf8Bytes=10},
                x=>x.PriorRetries=[new(1,RetryReason.TimeoutBeforeHeaders,0,1200,30)],x=>x.ErrorMessage="Request timeout after 1s",
                x=>x.ReturnedToolDigests=["x"],x=>x.FinalTransportStage="RequestTimeout"}){
                var r=Blocked();edit(r);Assert(!Ok(r),"Inconsistent preflight evidence qualified.");
            }
            string msg=ArenaMatchRunner.FormatProviderPauseDetail(new EmpireTurnSessionResult{ProviderFailureHttpStatus=0,
                ProviderFailureStage="BudgetPreflight",ProviderFailureAttempts=0});
            Assert(msg.Contains("before sending")&&!msg.Contains("ambiguous"),"Risk stage inaccurate.");
            var valid=check with{PreflightViolation=null,ActualInput=90000,EstimatedInputTokens=224000};
            Assert(LocalInputLimit.Advisory(check)=="" && LocalInputLimit.Advisory(valid with{EstimatedInputTokens=223999})=="" &&
                LocalInputLimit.Advisory(valid).Contains("70%") && LocalInputLimit.Advisory(valid with{ActualInput=null})=="","Incorrect advice.");
        });
        run("SR37-19 byte-efficient UTF8 wire preserves quoted arguments, reasoning and tool bodies",()=>
        {
            string arg="{\"单位\":\"\\u2605\\n号\",\"id\":731}";
            string reasoning="原文 \n\"quoted\"\\ \u2028 \uD83C\uDF0D ⚔ <script>+x</script> & 减少";
            var src=new[]{new{role="assistant",reasoning_content=reasoning,content=arg},new{role="tool",reasoning_content="",content=reasoning}};
            var bytes=JsonSerializer.SerializeToUtf8Bytes(src,OpenAiStreamingClient.CompactJsonOptions);
            var rows=JsonSerializer.Deserialize<JsonElement>(bytes);
            Assert(bytes.Length<JsonSerializer.SerializeToUtf8Bytes(src).Length &&
                rows[0].GetProperty("reasoning_content").GetString()==reasoning && rows[0].GetProperty("content").GetString()==arg &&
                rows[1].GetProperty("content").GetString()==reasoning,"Wire semantics changed.");
        });
        run("SR37-18 distinguish the disabled minimum button from a placement quote and nomadic cost",()=>
        {
            var b=new FormationButton{Name="CreateCamp",Ready=false,InfluenceExact=20m,Influence=20f};
            string Hint(bool nomad,int? frame=100,bool one=true)=>CampAffordability.Explain(nomad,7,b,100,frame,true,one);
            Assert(Hint(false).Contains("minimum shortfall=13") && Hint(false).Contains("non-nomadic army") &&
                Hint(false).Contains("can cost more") && !Hint(true).Contains("non-nomadic army"),"Wrong cost scope.");
            Assert(Hint(false,99)=="" && Hint(false,null)=="" && Hint(false,100,false)=="","Stale or ambiguous general button.");
            b.Influence=8f;Assert(!Hint(false).Contains("shortfall="),"Contradictory numeric readings.");
            b.InfluenceExact=0;Assert(!Hint(false).Contains("shortfall="),"Default zero treated as a minimum.");
            b.Ready=true;Assert(Hint(false)=="","Eligible button treated as a blocker.");
        });
        run("SR37-16 remaining manual reads include all calls in a parallel batch and never carry to another seat",()=>
        {
            string[] names=["read_manual","view_panel","save_notes","send_feedback","move_army","end_turn"];
            var template=new DynamicToolPaletteSnapshot {
                ActiveToolNames=names.ToList(),OpenAiTools=names.Select(k=>TurnToolCatalog.AllSpecs[k].OpenAiDefinition).ToList()
            };
            string original=JsonSerializer.Serialize(template);
            var ledger=new Dictionary<string,int>{{"read_manual",4},{"view_panel",200},{"save_notes",6},{"move_army",150},{"end_turn",2}};
            var next=SessionQuotaMenu.Show(template,ledger);
            string Description(DynamicToolPaletteSnapshot menu,string name)=>JsonSerializer.SerializeToElement(
                menu.OpenAiTools[menu.ActiveToolNames.IndexOf(name)]).GetProperty("function").GetProperty("description").GetString()!;
            Assert(Description(next,"read_manual").Contains("2/6") && Description(next,"send_feedback").Contains("8/8") &&
                next.ExcludedToolsWithReason["save_notes"]=="CallLimitReached" && !next.ActiveToolNames.Contains("save_notes"),"Quota missing.");
            ledger["read_manual"]=6;ledger["send_feedback"]=9;
            next=SessionQuotaMenu.Show(template,ledger);
            Assert(next.ActiveToolNames.SequenceEqual(["view_panel","move_army","end_turn"]) &&
                next.OpenAiTools.Select(x=>JsonSerializer.SerializeToElement(x).GetProperty("function").GetProperty("name").GetString())
                    .SequenceEqual(next.ActiveToolNames),"Quota changed an order or a gate.");
            Assert(JsonSerializer.Serialize(template)==original &&
                Description(SessionQuotaMenu.Show(template,new Dictionary<string,int>()),"read_manual").Contains("6/6"),"Another seat was charged.");
        });
        run("SR37-21 detection coverage and viewer intel are independent measurements",()=>
        {
            var v=FieldView(1);v.Meta.BridgeVersion=ArenaRelease.Current;
            v.Map.DetectedTileCount=7;
            v.LateWarTelemetry=new(){ViewerEmpireIndex=1,OwnStealthIntelSightings=[]};
            string[] ReadMap()=>[LiveMapDatabase.BuildCompactPromptSpatialIndex(v),LiveMapDatabase.ExecuteMapAtlas(v,"all",null),
                TurnPromptAssembler.BuildCompactSpatialIndexForPrompt(v)];
            string Intel()=>LateTelemetryInlineSummaries.FormatMilitaryLateWarSummary(v);
            Assert(ReadMap().All(x=>x.Contains("StealthDetected") && x.Contains("explored tiles with detection coverage")) &&
                Intel().Contains("StealthIntelSightings=`0` records of stealth armies"),"Map detection mistaken for enemy count.");
            v.Map.DetectedTileCount=null;v.LateWarTelemetry.OwnStealthIntelSightings=null;
            Assert(ReadMap().All(x=>!x.Contains("StealthDetected")) && Intel().Contains("StealthIntelSightings=`unknown`"),"Absent data became zero.");
            v.LateWarTelemetry.ViewerEmpireIndex=2;
            Assert(Intel()=="","Foreign telemetry published.");
        });
        run("SR37-06 invalidate a stale option on the same player's later frame without exposing a lock owner",()=>
        {
            EmpireCompleteHumanView At(int frame,bool unlocked)
            {
                var v=FieldView(3);var m=v.Meta;
                m.Turn=1;m.SandboxFrame=frame;m.EmpireIndex=3;m.GameId="test-game";m.LoadId="test-load";
                m.BridgeVersion=ArenaRelease.Current;m.IsAlive=true;m.IsReady=false;
                var c=v.EraAndCulture;c.CurrentEraIndex=0;c.CurrentFactionName="Civilization_Era0_DefaultTribe";
                c.IsNextEraUnlocked=true;c.NextEraCultureOptions=[new(){
                    FactionName="Civilization_Era1_EgyptianKingdom",EraIndex=1,IsAvailable=unlocked,
                    Status=unlocked?"Unlocked":"LockedByOthers",LockingEmpireIndex=unlocked?null:9}];
                return v;
            }
            var watch=new CultureAvailabilityWatch();var notes=new List<string>();
            watch.Seed(At(43,true),3,1);
            foreach(Action<EmpireCompleteHumanView> change in new Action<EmpireCompleteHumanView>[]{
                x=>x.Meta.GameId="unexpected",x=>x.Meta.LoadId="other",x=>x.Meta.EmpireIndex=2,x=>x.Meta.IsReady=true,
                x=>x.Meta.Turn=2,x=>x.Meta.SandboxFrame=43,x=>x.Meta.SandboxFrame=1,x=>x.Meta.BridgeVersion="0.6.19",
                x=>x.UnavailableSections.Add("EraAndCulture"),x=>x.EraAndCulture.CurrentEraIndex=1}){
                var v=At(93,false);change(v);watch.Observe(v,3,1,notes);
            }
            Assert(notes.Count==0,"Unbound or older update leaked.");
            watch.Observe(At(93,false),3,1,notes);watch.Observe(At(96,false),3,1,notes);
            Assert(notes.Count==1 && notes[0].Contains("T1 E3 F93") && notes[0].Contains("Civilization_Era1_EgyptianKingdom") &&
                notes[0].Contains("LockedByOthers") && !notes[0].Contains("E9"),"Missing, repeated, or unscoped culture correction.");
            watch.Observe(At(97,true),3,1,notes);
            Assert(notes.Count==2 && notes[^1].Contains("available again"),"Restored option suppressed.");
            watch.Seed(At(43,true),3,1);var duplicate=At(93,false);
            duplicate.EraAndCulture.NextEraCultureOptions.Add(duplicate.EraAndCulture.NextEraCultureOptions[0]);
            watch.Observe(duplicate,3,1,notes);Assert(notes.Count==2,"Ambiguous lock announced.");
        });
        run("SR37-26 a selected nomad arrives with newly observed members and a fresh pickup",()=>
        {
            const string item="Curiosity_Era0_Nomadic_Food02";
            static ArmyCompleteState Army(ulong id,int tile,params ulong[] units)=>new()
            {
                OwnerEmpireIndex=2,ArmyGuid=id,TileIndex=tile,Column=tile,Row=0,TerritoryIndex=8,IsNomadic=true,
                IsLocked=false,IsRetreating=false,State="Idle",OwnCondition=new(){OwnRosterVerified=true},
                UnitsTotalCount=units.Length,Units=units.Select(u=>new UnitCompleteState{UnitGuid=u,DefinitionName="Nomad"}).ToList()
            };
            EmpireCompleteHumanView Sample(bool arrived)
            {
                var v=TacticalView(2);v.Meta.SandboxFrame=arrived?185:178;v.Meta.Turn=2;
                v.Meta.BridgeVersion=ArenaRelease.Current;v.Meta.IsAlive=true;
                v.EraAndCulture.CurrentEraIndex=0;v.Military.ActiveBattles.Clear();
                v.Military.OwnArmies=arrived?[Army(693,0,731),Army(792,2,694,793,794)]:[Army(693,0,694,731)];
                v.Map.ExploredHexTiles[0].VisibleArmyGuid=693;v.Map.ExploredHexTiles[0].TerritoryIndex=8;
                var cell=v.Map.ExploredHexTiles[2];cell.TerritoryIndex=8;
                cell.VisibleArmyGuid=arrived?792UL:0UL;cell.CollectibleIndex=arrived?-1:20;
                if(!arrived)v.Map.VisibleCollectibles=[new(){TileIndex=2,Column=2,Row=0,TerritoryIndex=8,CollectibleIndex=20,
                    DefinitionName=item,CollectibleType=item,IsAvailableToCollect=true,IsVisible=true}];
                else v.EventsAndNotifications.RecentNotifications=[new(){DataType="CuriosityCollectedNotificationData",
                    NotificationId=14,IsNewThisTurn=true,ViewerEmpireIndex=2,FirstSeenTurn=2,ObservedAtTurn=2,
                    Fields=new(){["ArmyGUID"]="792",["TileIndex"]="2",["CuriosityDefinitionName"]=item},
                    Payload=new(){["ArmyGUID"]=792UL,["TileIndex"]=2,["CuriosityDefinitionName"]=item}}];
                return v;
            }
            var before=Sample(false);
            var cmd=SimulationOrderToolHandler.TranslateToBridgeCommand("arrive","army_cursor_order",
                new Dictionary<string,string>{["armyId"]="693",["x"]="2",["y"]="0",["cursor"]="Move",
                    ["units"]="694",["acceptConditions"]="None"},before).Cmd!;
            Assert(cmd!=null,"Could not translate cursor.");
            var ticket=new GameActionResultDto{ActionId=cmd!.ActionId,ActionType=cmd.ActionType,Succeeded=true,
                OrderType="OrderSplitAndGoTo",OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,PathResultStatus="Success"};
            var after=Sample(true);
            bool Applied()=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(2,cmd,ticket,before,after).Outcome==OrderOutcomeKind.Applied;
            Assert(Applied(),"Selected nomad and pickup were observed together.");
            foreach(Action<EmpireCompleteHumanView> change in new Action<EmpireCompleteHumanView>[]{
                a=>a.Military.OwnArmies[1].Units[0].UnitGuid=799,
                a=>a.Military.OwnArmies[1].Units[1].DefinitionName="other",
                a=>a.Military.OwnArmies[0].OwnCondition.OwnRosterVerified=null,
                a=>a.EventsAndNotifications.RecentNotifications.Clear(),
                a=>a.EventsAndNotifications.RecentNotifications[0].Payload["TileIndex"]=9,
                a=>a.EventsAndNotifications.RecentNotifications[0].Fields["ArmyGUID"]="777",
                a=>a.Map.ExploredHexTiles[2].VisibilityState="ExploredFogged",
                a=>a.Map.ExploredHexTiles[2].CollectibleIndex=20,
                a=>a.Meta.SandboxFrame=178,a=>a.Meta.LoadId="other"}){
                after=Sample(true);change(after);Assert(!Applied(),"Conflict passed as a verified arrival.");
            }
            after=Sample(true);before.EventsAndNotifications.RecentNotifications=after.EventsAndNotifications.RecentNotifications;
            Assert(!Applied(),"Old notification treated as proof of pickup.");
            before=Sample(false);ticket.PostOrderResponseValue=null;Assert(!Applied(),"Missing native code accepted.");
            ticket.PostOrderResponseValue=1;after=Sample(true);
            var moved=after.Military.OwnArmies[1];
            moved.Units.RemoveRange(1,2);moved.UnitsTotalCount=1;
            before.Map.VisibleCollectibles.Clear();before.Map.ExploredHexTiles[2].CollectibleIndex=-1;
            after.EventsAndNotifications.RecentNotifications.Clear();
            Assert(Applied(),"Exact selected roster was not recognized.");
            moved.Units[0].DefinitionName="other";Assert(!Applied(),"Unit identity changed.");
            moved.Units[0].DefinitionName="Nomad";moved.Column=1;Assert(!Applied(),"Wrong arrival position.");
            moved.TileIndex=1;moved.GoToDestinationTileIndex=2;
            after.Map.ExploredHexTiles[1].TerritoryIndex=8;
            after.Map.ExploredHexTiles[1].VisibleArmyGuid=moved.ArmyGuid;after.Map.ExploredHexTiles[2].VisibleArmyGuid=0;
            moved.OwnCondition.HasGoToAction=false;
            Assert(!Applied(),"A destination flag alone does not verify transit.");
            moved.OwnCondition.HasGoToAction=true;Assert(Applied(),"Active route was discarded.");
            after.Military.OwnSquadrons.Add(new(){SquadronGuid=444,OwnerEmpireIndex=2,Units=[new(){UnitGuid=694}]});
            Assert(!Applied(),"Cross-roster collision accepted.");
            before.Military.OwnArmies.Add(Army(732,2,801));
            before.Map.ExploredHexTiles[2].VisibleArmyGuid=732;
            after=Sample(true);after.Military.OwnArmies[1]=Army(732,2,801,694);
            after.Map.ExploredHexTiles[2].VisibleArmyGuid=732;after.EventsAndNotifications.RecentNotifications.Clear();
            cmd=SimulationOrderToolHandler.TranslateToBridgeCommand("merge","army_cursor_order",
                new Dictionary<string,string>{["armyId"]="693",["x"]="2",["y"]="0",["cursor"]="Transfer",
                    ["targetArmyId"]="732",["units"]="694",["acceptConditions"]="None"},before).Cmd!;
            Assert(cmd!=null,"Could not bind a receiving army.");
            ticket.ActionId=cmd!.ActionId;ticket.OrderType="OrderGoToAndMerge";
            Assert(Applied(),"Completed transfer lost.");
            after.Military.OwnArmies[1].Units[0].DefinitionName="other";
            Assert(!Applied(),"Receiver member changed identity.");
        });
        run("SR37-21 tool proofs carry observation clocks only for valid player views",()=>
        {
            var a=FieldView(1);var b=FieldView(1);
            a.Meta.CapturedAtUtc=new DateTimeOffset(2026,12,26,8,0,0,TimeSpan.FromHours(8));
            b.Meta.CapturedAtUtc=a.Meta.CapturedAtUtc.AddSeconds(12);
            a.Meta.SeatObservationSequence=9;b.Meta.SeatObservationSequence=10;
            ToolDeliveryProof Stamp()=>ToolDeliveryProof.Capture("example",1,a.Meta.Turn,a,b)!;
            var proof=Stamp();
            Assert(proof.InputFrame==proof.ReturnedFrame && proof.InputCapturedAtUtc==a.Meta.CapturedAtUtc &&
                proof.InputCapturedAtUtc?.Offset==TimeSpan.Zero && proof.ReturnedCapturedAtUtc==b.Meta.CapturedAtUtc &&
                proof.InputObservation==9 && proof.ReturnedObservation==10,"Replaced a capture time with a tool time.");
            b.Meta.LoadId="foreign";proof=Stamp();
            Assert(proof.InputCapturedAtUtc==null && proof.ReturnedCapturedAtUtc==null &&
                proof.InputObservation==null && proof.ReturnedObservation==null,"Unbound clocks persisted.");
        });
        run("SR37-06 current culture reservations require consistent player cards and a matching complete ticket",()=>
        {
            EmpireCompleteHumanView State(bool selected)
            {
                var v=TacticalView(2);var ec=v.EraAndCulture;
                v.Meta.BridgeVersion=ArenaRelease.Current;v.Meta.IsAlive=true;v.Meta.Turn=2;v.Meta.SandboxFrame=selected?188:185;
                ec.CurrentEraIndex=0;ec.CurrentFactionName="Civilization_Era0_DefaultTribe";
                ec.NextFactionName=ec.NextFactionChoice.NextFactionName=selected?"Civilization_Era1_ZhouChina":"";
                ec.HasChosenNextFaction=ec.NextFactionChoice.IsChosen=selected;
                ec.IsNextFactionConfirmed=ec.NextFactionChoice.IsConfirmed=false;
                return v;
            }
            var start=State(false);var finish=State(true);
            var cmd=new GameActionCommandDto{ActionId="reserve",ActionType="adopt_culture",
                Parameters=new(){["factionName"]="Civilization_Era1_ZhouChina",["confirm"]="false"}};
            GameActionResultDto Accepted()=>new(){ActionId=cmd.ActionId,ActionType=cmd.ActionType,Succeeded=true,
                OrderType="OrderChangeFaction",OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1};
            var ticket=Accepted();
            bool Ok()=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(2,cmd,ticket,start,finish).Outcome==OrderOutcomeKind.Applied;
            Assert(Ok(),"A matching live reservation was lost.");
            foreach(Action<GameActionResultDto> change in new Action<GameActionResultDto>[]{
                x=>x.ActionId="elsewhere",x=>x.ActionType="evolve_culture",x=>x.PostOrderResponseValue=null,
                x=>x.PostOrderResponseValue=0,x=>x.FailureCode="failed",x=>x.EngineFailureFlags=["LockedByOthers"]}){
                ticket=Accepted();change(ticket);Assert(!Ok(),"Wrong or incomplete culture receipt accepted.");
            }
            ticket=Accepted();finish.EraAndCulture.NextFactionChoice.IsConfirmed=null;
            Assert(!Ok(),"Missing card status inferred.");
            finish=State(true);start.Meta.BridgeVersion="0.6.19";Assert(!Ok(),"Culture proof crossed bridge versions.");
        });
        run("SR37-27 reservation cleared and movement position survive a simultaneous end_turn",()=>
        {
            const string culture="Civilization_Era1_ZhouChina";
            var v=FieldView(2);var end=FieldView(2);
            foreach(var reading in new[]{v,end}){
                var era=reading.EraAndCulture;era.CurrentFactionName="Civilization_Era0_DefaultTribe";
                reading.Meta.BridgeVersion=ArenaRelease.Current;reading.Meta.IsAlive=true;reading.Meta.Turn=2;
                era.NextFactionName=era.NextFactionChoice.NextFactionName=reading==v?culture:"";
                era.HasChosenNextFaction=era.NextFactionChoice.IsChosen=reading==v;
                era.IsNextFactionConfirmed=era.NextFactionChoice.IsConfirmed=false;
            }
            v.Meta.SandboxFrame=195;end.Meta.SandboxFrame=198;
            var cmd=new GameActionCommandDto{ActionId="private-action",ActionType="cancel_culture_change",
                Parameters=new(){{"expectedCulture",culture}}};
            var ticket=new GameActionResultDto{ActionId=cmd.ActionId,ActionType=cmd.ActionType,Succeeded=true,
                OrderType="OrderCancelChangeFaction",OrderResponse="Valid",PostOrderResponse="Valid",
                PostOrderResponseValue=1,OutcomeKind=OrderOutcomeKind.Applied};
            var facts=new FinalBatchObservations();
            void Observe(long seq,string name)=>facts.Observe(seq,2,2,name,v,new(true,"private-feedback",[(cmd,ticket)],end));
            string Read(FinalToolObservation item){
                var (nb,_)=EmpireStrategicMemoryStore.UpdateNotebookWithDiagnostics(null,end,2,turnNote:"done",
                    isEndTurnSummary:true,finalBatch:[item]);
                return StrategicNotebookPromptRenderer.RenderForPrompt(JsonSerializer.Deserialize<EmpireStrategicNotebookDto>(
                    JsonSerializer.Serialize(nb))!);
            }
            Observe(20,"culture_transition");var got=facts.For(20,end).Single();
            var display=Read(got);
            Assert(display.Contains($"nextCulture={culture} reservation=cleared verified=1 F198") &&
                !display.Contains("private-") && !Read(got with{NextCulture="Civilization_Era1_A\ninjected"}).Contains("injected"),
                "Wrong selection or unsafe text in the next-turn receipt.");
            end.EraAndCulture.NextFactionChoice.IsChosen=true;Observe(21,"culture_transition");
            Assert(facts.For(21,end).Single().NextCulture==null,"A contradictory card marked the change complete.");
            ticket.ActionType=cmd.ActionType="move_army";ticket.OrderType="OrderGoTo";
            cmd.Parameters=new(){{"armyGuid","33"},{"tileIndex","2"}};
            var a=end.Military.OwnArmies.Single(x=>x.ArmyGuid==33);
            a.Column=a.TileIndex=2;a.Row=0;
            Observe(22,"move_army");
            Assert(Read(facts.For(22,end).Single()).Contains("armyId=33 observed=(2,0) target=(2,0) arrived"),"Arrival lost.");
            a.Column=a.TileIndex=1;a.GoToDestinationTileIndex=2;a.OwnCondition=new(){HasGoToAction=true};
            Observe(23,"move_army");
            Assert(Read(facts.For(23,end).Single()).Contains("observed=(1,0) target=(2,0) in-transit"),"In-transit reported as arrival.");
            a.Column=6;Observe(24,"move_army");
            Assert(facts.For(24,end).Single().ArmyId==null,"Inconsistent destination reported.");
        });
        run("SR37-19 live retry state distinguishes headers, backoff and which attempts have uncertain usage",()=>
        {
            var tmp=Directory.CreateTempSubdirectory("sr37-retry-");
            try{
                string folder=Path.Combine(tmp.FullName,"turns","turn_0011","empire_2");
                Directory.CreateDirectory(folder);
                string path=Path.Combine(folder,"seat_progress.json");
                var v=FieldView(2);v.Meta.Turn=11;
                using var progress=new SeatTurnProgress(tmp.FullName,v.Meta,1,false);
                progress.Mark(SeatTurnProgress.State.Request,6,0);
                var evidence=new List<JsonElement>();
                void Observe(){
                    string raw=File.ReadAllText(path);
                    Assert(!raw.Contains("fixture-secret") && !raw.Contains("private-body") && !raw.Contains("example.invalid"),
                        "Request content or endpoint reached the operator status.");
                    evidence.Add(JsonSerializer.Deserialize<JsonElement>(raw).GetProperty("Transport"));
                }
                const string ok="""{"id":"r","model":"qwen4-max","choices":[{"index":0,"message":{"role":"assistant","content":"OK"},"finish_reason":"stop"}],"usage":{"prompt_tokens":20,"completion_tokens":3}}""";
                var clock=new TestProviderDeadline();
                var fake=new ProviderFixture(
                    ()=>{Observe();throw clock.Expire("fixture-secret");},
                    ()=>{Observe();return new(System.Net.HttpStatusCode.BadGateway){Content=new StringContent("private-body")};},
                    ()=>{Observe();return new(System.Net.HttpStatusCode.OK){Content=new StringContent(ok)};});
                using var client=new OpenAiStreamingClient(fake,(_,_)=>{Observe();return Task.CompletedTask;},clock.Start);
                var profile=new LlmEndpointProfile{Model="qwen4-max",ProviderName="XS",BaseUrl="https://example.invalid/v1",
                    MaxRetries=3,RequestTimeoutSeconds=300,Stream=false,ReasoningEffort="xhigh",MaxOutputTokens=65536,RequireServedModelMatch=true};
                var result=client.CompleteBudgetedAsync(profile,[new(){Content="private-body"}],CancellationToken.None,
                    [new{}],"auto",null,null,progress).GetAwaiter().GetResult();
                Observe();
                Assert(result.Succeeded && evidence.Count==6 && evidence.Select(x=>x.GetProperty("Attempt").GetInt32())
                    .SequenceEqual([1,1,2,2,3,3]) && evidence[1].GetProperty("Activity").GetString()=="RetryPlanned" &&
                    evidence[1].GetProperty("PriorUsageUnknown").GetInt32()==1 &&
                    evidence[3].GetProperty("HttpStatus").GetInt32()==502 && evidence[4].GetProperty("PriorUsageUnknown").GetInt32()==2 &&
                    evidence[5].GetProperty("HttpStatus").GetInt32()==200 && evidence[5].GetProperty("Activity").GetString()=="HeadersReceived",
                    "Failed to observe normalized retry progress.");
                progress.Backoff(new(3,RetryReason.TimeoutBeforeHeaders,0,500,300));
                Observe();
                Assert(evidence[^1].GetProperty("Activity").GetString()=="HeadersReceived","Status contradicted received headers.");
                progress.Mark(SeatTurnProgress.State.Executing,6,0);
                progress.Attempting(4,5,300);Observe();
                Assert(evidence[^1].ValueKind==JsonValueKind.Null,"Old attempt overwrote execution.");
            }finally{tmp.Delete(true);}
        });
    }
}
