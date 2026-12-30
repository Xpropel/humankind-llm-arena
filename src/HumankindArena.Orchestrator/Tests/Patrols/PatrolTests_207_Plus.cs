using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunPatrolTests_207_Plus(Action<string, Action> Run)
    {
        Run("207. Bridge v0.6.4 Upgrade: Contracts BattleActionPolicy (WaitTurn + AlreadyConfirmed), Winner Force Surrender, army_upkeep(cancel_action), and Merchant Deposit Tile Fallback", () =>
        {
            // (a) WaitTurn is a UI label. A per-seat phase and the live buttons control the menu.
            var siegeView = V065BattleView(3);
            siegeView.Meta.BridgeVersion = "0.6.17";
            var siege = new SiegeSummaryDto
            {
                BattleGuid=9001,SiegeState="WaitTurn",ViewerRole="Defender",BesiegerEmpireIndex=2,
                DefenderEmpireIndex=3,CanLaunchAssault=true,CanLaunchSortie=true,WaitingForBesiegerFirstAction=true
            };
            siegeView.Military.ActiveSieges=[siege];
            bool Mounted()=>ActionAvailabilityEvaluator.EvaluateToolAvailability("siege_command", siegeView).IsAvailable;
            List<string> Options()=>EnginePanelInspector.EvaluateLiveSiegeDecision(siege,siegeView).AllowedSiegeCommands;
            Assert(!Mounted() && Options().Count==0,"WaitTurn alone exposed siege actions.");
            var phase = new BattleViewerTurnDto {EmpireIndex=3,BattleState="Siege",ViewerRole="Defender",
                OwnContenderVerified=true,WantsToContinueSiege=false};
            var battle = new BattleCompleteState{BattleGuid=9001,BattleState="Siege",BattleType="Siege",
                AttackerEmpireIndex=2,DefenderEmpireIndex=3,ViewerTurn=phase};
            siegeView.Military.ActiveBattles=[battle];
            Assert(Mounted() && Options().SequenceEqual(["sortie"]),"An unverified defender continue was added.");
            siege.WaitingForBesiegerFirstAction=false;
            phase.CanContinueSiegeNow=true;
            Assert(Options().Contains("continue") && Options().Contains("sortie") && !Options().Contains("assault"),
                "A live defender lost a valid choice.");
            phase.CanContinueSiegeNow=false;
            Assert(!Options().Contains("continue"),"Blocked continuation was offered.");
            siegeView.Meta.EmpireIndex=2;
            Assert(!Mounted(),"An old defender projection leaked into a besieger menu.");
            siege.ViewerRole="Besieger";
            phase.EmpireIndex=2;
            phase.ViewerRole="Attacker";
            phase.CanContinueSiegeNow=true;
            phase.CanAbandonSiegeNow=true;
            Assert(Mounted() && Options().Order().SequenceEqual(new[]{"abandon","assault","continue"}),
                "The besieger did not receive exactly the supported actions.");
            phase.CanAbandonSiegeNow=null;
            phase.WantsToContinueSiege=true;
            Assert(Options().SequenceEqual(["assault"]),"Unknown abandon or repeated continue was offered.");

            // (b) The confirming player's own response cannot be changed into an automatic second command.
            battle.BattleState=phase.BattleState="Confirmation";
            battle.AttackerConfirmationReady=true;
            battle.CanHumanInstantResolve=true;
            phase.CanConfirmNow=false;
            phase.CanRequestInstantResolveNow=false;
            var directAtk=BattleActionPolicy.Evaluate(battle,2,true);
            Assert(!Mounted() && !directAtk.AllowedBattleCommands.Contains("confirm") &&
                !directAtk.AllowedBattleCommands.Contains("instant") && string.IsNullOrEmpty(directAtk.RecommendedAction),
                "Confirmation reopened a siege order or recommended a substitute.");
            battle.AttackerConfirmationReady=null;
            battle.DefenderConfirmationReady=false;
            battle.ViewerTurn=new(){EmpireIndex=3,BattleState="Confirmation",ViewerRole="Defender",
                OwnContenderVerified=true,CanConfirmNow=true,ForceAIControl=false};
            Assert(BattleActionPolicy.Evaluate(battle,3,true).AllowedBattleCommands.Contains("confirm"),
                "Unconfirmed defender lost the current confirmation button.");

            // (c) Backlog #26: Bridge v0.6.4 unlocks Winner-Side Force Surrender via surrender_terms(op="force")
            var winV064 = BuildBaseEra1View();
            winV064.Meta.EmpireIndex = 2;
            winV064.Meta.BridgeVersion = "0.6.4";
            winV064.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 3,
                OtherEmpireName = "Egyptians",
                DiplomaticState = "War",
                IsAtWar = true,
                MyWarSupport = 24,
                TheirWarSupport = 0,
                MyWarScore = 50,
                TheirWarScore = 0,
                AvailableActions = new List<DiplomaticActionOptionDto>
                {
                    new() { Action = "ProposeEndWarTreaty", IsAvailable = true, CanAfford = true, FailureFlags = "None" },
                    new() { Action = "StartToFillSurrenderProposition", IsAvailable = true, CanAfford = true, FailureFlags = "None" },
                    new() { Action = "AllowToForceOtherToSurrender", IsAvailable = true, CanAfford = true, FailureFlags = "None" }
                }
            });
            var surAvail064 = ActionAvailabilityEvaluator.EvaluateToolAvailability("surrender_terms", winV064);
            Assert(surAvail064.IsAvailable && surAvail064.Reason == "CanForceEnemySurrender",
                $"Bridge v0.6.4 winner with AllowToForceOtherToSurrender must mount surrender_terms (CanForceEnemySurrender). Got: {surAvail064}");
            string dip064 = EnginePanelInspector.InspectPanel(winV064, "diplomacy", "3");
            Assert(dip064.Contains("[FORCE SURRENDER READY (Winner-Side)]", StringComparison.Ordinal) &&
                   dip064.Contains("op=\"force\"", StringComparison.Ordinal),
                $"Bridge v0.6.4 winner diplomacy panel must display [FORCE SURRENDER READY (Winner-Side)]. Got:\n{dip064}");

            var forceCmd = new GameActionCommandDto
            {
                ActionType = "configure_surrender_terms",
                Parameters = new Dictionary<string, string> { ["otherEmpireIndex"] = "3", ["op"] = "force", ["vassalize"] = "true" }
            };
            Assert(SimulationOrderToolHandler.ValidateAgainstLiveState(forceCmd, winV064) == null,
                "Bridge v0.6.4 configure_surrender_terms(op=force) must pass pre-flight!");

            var afterPeace = BuildBaseEra1View();
            afterPeace.Meta.EmpireIndex = 2;
            afterPeace.Meta.BridgeVersion = "0.6.4";
            afterPeace.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 3,
                OtherEmpireName = "Egyptians",
                DiplomaticState = "Peace",
                IsAtWar = false
            });
            var (surDiffOk, surDiffMsg) = SimulationOrderToolHandler.VerifySimulationStateDiff(
                2, forceCmd, new GameActionResultDto { Succeeded = true, OrderResponse = "ForceSurrenderDeclared" }, winV064, afterPeace);
            Assert(surDiffOk && surDiffMsg.Contains("Peace", StringComparison.Ordinal),
                $"configure_surrender_terms diff verifier must confirm War->Peace surrender execution. Got: ok={surDiffOk}, msg={surDiffMsg}");

            // (d) Backlog #16: army_upkeep(op="cancel_action") translates on v0.6.4, blocks on v0.6.3, and verifies diff
            var ransackBefore = BuildBaseEra1View();
            ransackBefore.Meta.BridgeVersion = "0.6.4";
            ransackBefore.Military.OwnArmies[0].State = "Ransacking";
            ransackBefore.Military.OwnArmies[0].OvertimeRemainingTurns = 3;
            var ransackAfter = BuildBaseEra1View();
            ransackAfter.Meta.BridgeVersion = "0.6.4";
            ransackAfter.Military.OwnArmies[0].State = "Idle";
            ransackAfter.Military.OwnArmies[0].OvertimeRemainingTurns = 0;

            var cancelCmd = new GameActionCommandDto
            {
                ActionType = "cancel_army_action",
                Parameters = new Dictionary<string, string> { ["armyGuid"] = ransackBefore.Military.OwnArmies[0].ArmyGuid.ToString() }
            };
            var (cancelOk, cancelMsg) = SimulationOrderToolHandler.VerifySimulationStateDiff(
                0, cancelCmd, new GameActionResultDto { Succeeded = true }, ransackBefore, ransackAfter);
            Assert(cancelOk && cancelMsg.Contains("Idle", StringComparison.Ordinal),
                $"cancel_army_action diff verifier must confirm Ransacking->Idle transition. Got: ok={cancelOk}, msg={cancelMsg}");

            // Manual Ch.03 & Ch.04 reflect v0.6.4 capabilities without bloating lines
            var manuals = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));
            Assert((manuals.ReadChapter("03")?.MarkdownContent ?? string.Empty).Contains("cancel_annexation", StringComparison.Ordinal),
                "The manual must specify the dedicated annexation stop.");
            Assert((manuals.ReadChapter("04")?.MarkdownContent ?? string.Empty).Contains("op=\"force\"", StringComparison.Ordinal),
                "Manual Ch.04 must document winner-side surrender_terms(op=force) for v0.6.4.");

            // (e) Backlog #6: invest_resource_deposit allows depositIndex=-1 tile fallback on v0.6.4 while blocking on v0.6.3
            var merchView = BuildBaseEra1View();
            merchView.Meta.WorldWidth = 76;
            merchView.Meta.BridgeVersion = "0.6.4";
            merchView.EraAndCulture.AffinityOrientation = "Merchant";
            merchView.Economy.Resources.Add(new EmpireResourceStateDto { Name = "Strategic01", IsStrategic = true, IsExtractionUnlocked = true, HasAppeared = true });
            merchView.Map.ExploredTerritories.Add(new TerritoryCompleteState
            {
                TerritoryIndex = 10,
                OwnerEmpireIndex = 0,
                ExploredResourceDeposits = new List<ResourceDepositDto>
                {
                    new() { ResourceName = "Strategic01", TileIndex = 760 + 5, Column = 5, Row = 10, TerritoryIndex = 10, DepositIndex = -1 }
                }
            });
            var invCmd = new GameActionCommandDto
            {
                ActionType = "invest_resource_deposit",
                Parameters = new Dictionary<string, string>
                {
                    ["tileIndex"] = (760 + 5).ToString(),
                    ["depositIndex"] = "-1",
                    ["buyout"] = "true"
                }
            };
            Assert(SimulationOrderToolHandler.ValidateAgainstLiveState(invCmd, merchView) == null,
                "Bridge v0.6.4 must allow invest_resource_deposit with tileIndex fallback when depositIndex=-1.");
            merchView.Meta.BridgeVersion = "0.6.3";
            string? invErr063 = SimulationOrderToolHandler.ValidateAgainstLiveState(invCmd, merchView);
            Assert(invErr063 != null && invErr063.Contains("DepositIndexUnavailableOnBridgeV063", StringComparison.Ordinal),
                $"Bridge v0.6.3 must still reject depositIndex=-1 for invest_resource_deposit. Got: {invErr063}");
        });

        Run("208. FB#132-#162 Regression: Ghost PoolAllocator Gift#-2 & Dead-Empire Gift Hard-Lock Removal, Wartime Locked InfCost Tooltip, Duplicate Trade Access Tag, and ClaimWonder Claimer Echo", () =>
        {
            var view = BuildBaseEra1View();
            view.Meta.EmpireIndex = 2;
            view.Meta.BridgeVersion = "0.6.4";
            view.Economy.InfluenceStock = 12f;
            view.Economy.Resources.Add(new EmpireResourceStateDto { Name = "Luxury11", IsStrategic = false, TotalAccessCount = 2, HasAppeared = true });
            view.Economy.Resources.Add(new EmpireResourceStateDto { Name = "Strategic01", IsStrategic = true, TotalAccessCount = 1, HasAppeared = true });

            view.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 3,
                OtherEmpireName = "Egyptians",
                DiplomaticState = "PartialyEliminated",
                IsAtWar = false
            });
            view.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 0,
                OtherEmpireName = "Celts",
                DiplomaticState = "War",
                IsAtWar = true,
                MyWarSupport = 35,
                TheirWarSupport = 42,
                AvailableActions = new List<DiplomaticActionOptionDto>
                {
                    new()
                    {
                        Action = "ProposeEndWarTreaty",
                        IsAvailable = false,
                        CanAfford = false,
                        InfluenceCost = 40f,
                        FailureFlags = "NotEnoughInfluence"
                    }
                }
            });
            view.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 1,
                OtherEmpireName = "Nubians",
                DiplomaticState = "Peace",
                ActiveAgreements = "AllResourceTrade",
                ExternalTrade = new TradePartnerStateDto
                {
                    RoadStatus = "Valid",
                    IsLuxuryTradeAllowed = true,
                    IsStrategicTradeAllowed = true,
                    CurrentUpkeep = 10f,
                    IncreaseResourceUpkeep = 16f,
                    Offers = new List<TradedResourceOfferDto>
                    {
                        new() { ResourceType = "Luxury11", ResourceName = "Luxury11", LocalizedName = "Ebony", IsStrategic = false, AvailableCount = 1, PurchasedCount = 0, AffordableCount = 1, MoneyCost = 50f, IncreaseTradeFailures = "None", DecreaseTradeFailures = "None" },
                        new() { ResourceType = "Strategic01", ResourceName = "Strategic01", LocalizedName = "Copper", IsStrategic = true, AvailableCount = 1, PurchasedCount = 0, AffordableCount = 1, MoneyCost = 60f, IncreaseTradeFailures = "None", DecreaseTradeFailures = "None" }
                    }
                }
            });

            // 1. Deallocated PoolAllocator ghost gift (GiftPropositionIndex = -2) from alive empire E1
            var ghostSlotGift = new GiftPropositionDto
            {
                GiftPropositionIndex = -2,
                InitiatorEmpireIndex = 1,
                OtherEmpireIndex = 1,
                Status = "Proposed",
                IsInitiator = false,
                MoneyCurrent = 100f
            };
            // 2. Stale gift from eliminated empire E3 (PartialyEliminated)
            var deadSenderGift = new GiftPropositionDto
            {
                GiftPropositionIndex = 0,
                InitiatorEmpireIndex = 3,
                OtherEmpireIndex = 3,
                Status = "Proposed",
                IsInitiator = false,
                MoneyCurrent = 50f
            };
            // 3. Genuine live incoming gift from alive empire E1
            var validGift = new GiftPropositionDto
            {
                GiftPropositionIndex = 1,
                InitiatorEmpireIndex = 1,
                OtherEmpireIndex = 2,
                Status = "Proposed",
                IsInitiator = false,
                MoneyCurrent = 250f
            };

            Assert(!ActionAvailabilityEvaluator.IsActionablePendingGift(view, ghostSlotGift),
                "FB#137-#162: GiftPropositionIndex=-2 deallocated PoolAllocator slot must be rejected!");
            Assert(!ActionAvailabilityEvaluator.IsActionablePendingGift(view, deadSenderGift),
                "FB#137-#162: Gift from PartialyEliminated dead empire E3 must be rejected!");
            Assert(ActionAvailabilityEvaluator.IsActionablePendingGift(view, validGift),
                "Valid live incoming gift from alive empire E1 must remain actionable!");

            // With ONLY ghost + dead gifts present -> 0 DiplomaticGift mandatory locks AND hidden from diplomacy panel!
            view.Diplomacy.PendingGifts.Add(ghostSlotGift);
            view.Diplomacy.PendingGifts.Add(deadSenderGift);
            var locks = MandatoryDecisionService.EvaluateAll(view);
            Assert(!locks.Any(l => l.Category == "DiplomaticGift"),
                $"Ghost Gift#-2 & dead-empire gifts must produce ZERO DiplomaticGift hard-locks! Got: {string.Join("; ", locks.Select(l => l.ShortPromptLine))}");
            string dipPanel = EnginePanelInspector.InspectPanel(view, "diplomacy", null);
            Assert(!dipPanel.Contains("Gift#-2", StringComparison.Ordinal) &&
                   !dipPanel.Contains("Pending Diplomatic Gifts", StringComparison.Ordinal),
                $"Ghost Gift#-2 & dead-empire gifts must be hidden from diplomacy panel. Got:\n{dipPanel}");

            // Locked Wartime Actions tooltip renders exact InfluenceCost vs YourInf (FB#132/#134/#144)
            Assert(dipPanel.Contains("Locked Wartime Actions (Greyed Tooltip)", StringComparison.Ordinal) &&
                   dipPanel.Contains("`ProposeEndWarTreaty`(InfCost=`40`, YourInf=`12`, Flags=`NotEnoughInfluence`)", StringComparison.Ordinal),
                $"FB#132/#134/#144 wartime diplomacy panel must render Locked Wartime Actions with InfCost/YourInf. Got:\n{dipPanel}");

            // FB#140: preserve the current access units, without inferring unreported bonus effects.
            string dipPartner1 = EnginePanelInspector.InspectPanel(view, "diplomacy", "1");
            Assert(dipPartner1.Contains("[ResourceId=Luxury11, EmpireTotalAccess=2]", StringComparison.Ordinal) &&
                   dipPartner1.Contains("[ResourceId=Strategic01, EmpireTotalAccess=1]", StringComparison.Ordinal) &&
                   !dipPartner1.Contains("duplicate luxury type gives NO extra Stability", StringComparison.Ordinal),
                $"FB#140 trade panel must show known per-type access. Got:\n{dipPartner1}");

            // Pre-flight NotEnoughInfluence echoes exact InfluenceCost vs InfluenceStock (FB#134/#144)
            var peaceCmd = new GameActionCommandDto
            {
                ActionType = "diplomatic_action",
                Parameters = new Dictionary<string, string> { ["otherEmpireIndex"] = "0", ["action"] = "ProposeEndWarTreaty" }
            };
            string? peaceErr = SimulationOrderToolHandler.ValidateAgainstLiveState(peaceCmd, view);
            Assert(peaceErr != null &&
                   peaceErr.Contains("InfluenceCost=`40`", StringComparison.Ordinal) &&
                   peaceErr.Contains("InfluenceStock=`12.0`", StringComparison.Ordinal),
                $"FB#134/#144 NotEnoughInfluence pre-flight must echo exact InfluenceCost vs InfluenceStock. Got: {peaceErr}");

            // Pre-flight claim_wonder echoes Status & ClaimedBy empire index (FB#145)
            view.WondersAndProjects.ArtificialWonders.Add(new ArtificialWonderDto
            {
                DefinitionName = "Extension_ArtificialWonder_Era2_ColossusOfRhodes",
                Status = "Claimed",
                ClaimedByEmpireIndex = 1,
                CanClaimNow = false,
                ClaimFailureFlags = "ArtificialWonderAlreadyClaimed"
            });
            var claimCmd = new GameActionCommandDto
            {
                ActionType = "claim_wonder",
                Parameters = new Dictionary<string, string> { ["wonderName"] = "Extension_ArtificialWonder_Era2_ColossusOfRhodes" }
            };
            string? claimErr = SimulationOrderToolHandler.ValidateAgainstLiveState(claimCmd, view);
            Assert(claimErr != null &&
                   claimErr.Contains("Status=`Claimed`", StringComparison.Ordinal) &&
                   claimErr.Contains("ClaimedBy=`E1`", StringComparison.Ordinal),
                $"FB#145 claim_wonder rejection must echo Status and ClaimedBy=E1. Got: {claimErr}");

            // configure_gift state-diff verifier confirms valid legacy gift resolution cleanly (SF-12 requires legacy BridgeVersion + non-blank OrderType)
            var giftBefore = BuildBaseEra1View();
            giftBefore.Meta.BridgeVersion = "0.6.4";
            giftBefore.Meta.EmpireIndex = 2;
            giftBefore.Diplomacy.PendingGifts.Add(validGift);
            var giftAfter = BuildBaseEra1View();
            giftAfter.Meta.BridgeVersion = "0.6.4";
            giftAfter.Meta.EmpireIndex = 2;
            var accGiftCmd = new GameActionCommandDto
            {
                ActionType = "configure_gift",
                Parameters = new Dictionary<string, string> { ["otherEmpireIndex"] = "1", ["op"] = "accept" }
            };
            var (giftOk, giftMsg) = SimulationOrderToolHandler.VerifySimulationStateDiff(
                2, accGiftCmd, new GameActionResultDto { Succeeded = true, OrderType = "OrderDiplomaticAction" }, giftBefore, giftAfter);
            Assert(giftOk && giftMsg.Contains("transitioned", StringComparison.OrdinalIgnoreCase) &&
                   giftMsg.Contains("1 -> 0", StringComparison.Ordinal),
                $"configure_gift diff verifier must confirm incoming gift resolution. Got: ok={giftOk}, msg={giftMsg}");
        });

        Run("209. Patrol #123 (FB#2/#3/#4): Water/Land battle_preview Domain Diagnostic, Aesthete Cultural Blitz Own-Territory Gate, and Concurrent Hard-Lock Palette Unmount Notice", () =>
        {
            // (a) FB#2: Embarked attacker on CoastalWater vs adjacent Land army on Forest emits Water/Land domain mismatch
            var waterView = BuildBaseEra1View();
            waterView.Meta.EmpireIndex = 2;
            waterView.Meta.WorldWidth = 76;
            waterView.Military.OwnArmies.Clear();
            waterView.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 3167UL, OwnerEmpireIndex = 2, Column = 50, Row = 23, TileIndex = 23 * 76 + 50,
                IsOnWater = true, MovementSpeed = 4f,
                Units = new List<UnitCompleteState> { new() { UnitGuid = 1UL, MovementRatio = 1f, HealthRatio = 1f } }
            });
            waterView.Military.VisibleForeignArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 1576UL, OwnerEmpireIndex = 1, Column = 51, Row = 23, TileIndex = 23 * 76 + 51, IsOnWater = false
            });
            waterView.Map.ExploredHexTiles.Add(new()
            {
                TileIndex = 23 * 76 + 50, Column = 50, Row = 23, IsWater = true, MovementType = "CoastalWater", Elevation = 3
            });
            waterView.Map.ExploredHexTiles.Add(new()
            {
                TileIndex = 23 * 76 + 51, Column = 51, Row = 23, IsWater = false, TerrainType = "Forest", Elevation = 4
            });
            string waterDiag = InspectionAndMetaToolHandler.FormatBattlePreviewInvalidTargetDiagnostics(
                waterView, 3167UL, new BattlePreviewRequestDto { ArmyGuid = 3167UL, TargetArmyGuid = 1576UL, TargetTileIndex = 23 * 76 + 51 });
            Assert(waterDiag.Contains("Water/Land domain mismatch", StringComparison.Ordinal) &&
                   waterDiag.Contains("disembark", StringComparison.OrdinalIgnoreCase),
                $"FB#2 Water vs Land battle_preview diagnostic must explain embarked-vs-land restriction. Got:\n{waterDiag}");

            // (b) FB#3: Aesthete aesthete_culture_bomb rejects foreign/unclaimed territories pre-flight with own territory list
            var aesView = BuildBaseEra1View();
            aesView.Meta.EmpireIndex = 0;
            aesView.EraAndCulture.AffinityOrientation = "Aesthete";
            aesView.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 12, Name = "Beijing", OwnerEmpireIndex = 0 });
            aesView.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 38, Name = "Babylon", OwnerEmpireIndex = 1 });
            aesView.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 44, Name = "Wilds", OwnerEmpireIndex = -1 });
            var foreignBlitz = new GameActionCommandDto
            {
                ActionType = "use_affinity_ability",
                Parameters = new Dictionary<string, string> { ["ability"] = "aesthete_culture_bomb", ["territoryIndex"] = "38" }
            };
            string? foreignErr = SimulationOrderToolHandler.ValidateAgainstLiveState(foreignBlitz, aesView);
            Assert(foreignErr != null &&
                   foreignErr.Contains("CulturalBlitzRequiresOwnTerritory", StringComparison.Ordinal) &&
                   foreignErr.Contains("SettlementIsNotYours", StringComparison.Ordinal) &&
                   foreignErr.Contains("territoryId=\"12\"", StringComparison.Ordinal),
                $"FB#3 foreign aesthete_culture_bomb must fail pre-flight with SettlementIsNotYours & own territoryId list. Got: {foreignErr}");
            var unclaimedBlitz = new GameActionCommandDto
            {
                ActionType = "use_affinity_ability",
                Parameters = new Dictionary<string, string> { ["ability"] = "aesthete_culture_bomb", ["territoryIndex"] = "44" }
            };
            string? unclaimedErr = SimulationOrderToolHandler.ValidateAgainstLiveState(unclaimedBlitz, aesView);
            Assert(unclaimedErr != null && unclaimedErr.Contains("EngineFailureFlag=NoCity", StringComparison.Ordinal),
                $"FB#3 unclaimed aesthete_culture_bomb must fail pre-flight with NoCity. Got: {unclaimedErr}");
            var ownBlitz = new GameActionCommandDto
            {
                ActionType = "use_affinity_ability",
                Parameters = new Dictionary<string, string> { ["ability"] = "aesthete_culture_bomb", ["territoryIndex"] = "12" }
            };
            Assert(SimulationOrderToolHandler.ValidateAgainstLiveState(ownBlitz, aesView) == null,
                "Own claimed territory must pass aesthete_culture_bomb pre-flight cleanly.");

            // (c) FB#4: Unmounting battle_command when a concurrent battle finishes emits clear lock-resolved notice
            var prevPal = new DynamicToolPaletteSnapshot { ActiveToolNames = new List<string> { "view_panel", "battle_command", "end_turn" } };
            var nextPal = new DynamicToolPaletteSnapshot { ActiveToolNames = new List<string> { "view_panel", "end_turn" } };
            string? notice = EmpireTurnToolSession.FormatNewlyMountedToolsNotice(prevPal, nextPal);
            Assert(!string.IsNullOrEmpty(notice) &&
                   notice.Contains("Resolved/Unmounted Lock Tool(s): `battle_command`", StringComparison.Ordinal) &&
                   notice.Contains("no hard lock remains", StringComparison.OrdinalIgnoreCase),
                $"FB#4 unmounting battle_command must notify the model that the concurrent battle lock resolved. Got: {notice}");

            // Manuals Ch.01 & Ch.03 updated cleanly
            var manuals = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));
            Assert((manuals.ReadChapter("01")?.MarkdownContent ?? string.Empty).Contains("SettlementIsNotYours", StringComparison.Ordinal),
                "Manual Ch.01 must state own-territory requirement & SettlementIsNotYours for Aesthete Cultural Blitz.");
            Assert((manuals.ReadChapter("03")?.MarkdownContent ?? string.Empty).Contains("Water vs. Land Domain Rule", StringComparison.Ordinal),
                "Manual Ch.03 must document Water vs. Land Domain Rule for embarked/naval attacks.");
        });

        Run("210. Patrol #124 (FB#5-#10): Upgrade LOCKED vs READY Consistency in [L2.9], Water/Land army_transfer Gate, and battle_preview Standing-District GUID & AdministrativeCenter Diagnostics", () =>
        {
            // (a) FB#5/#6/#9: Embarked army with CanUpgradeAnyNow=False, UpgradeReadyUnitCount=4, UpgradeFailureFlags=UpgradeUnavailableAtPosition
            // MUST render Upgrade LOCKED in BOTH [L2.9] prompt AND military panel (NEVER contradictory "Upgrade READY")!
            var upgView = BuildBaseEra1View();
            upgView.Meta.EmpireIndex = 1;
            upgView.Military.OwnArmies[0].IsOnWater = true;
            upgView.Military.OwnArmies[0].HasUpgradeRightHere = false;
            upgView.Military.OwnArmies[0].CanUpgradeAnyNow = false;
            upgView.Military.OwnArmies[0].UpgradeReadyUnitCount = 4;
            upgView.Military.OwnArmies[0].UpgradeCandidateUnitCount = 4;
            upgView.Military.OwnArmies[0].UpgradeTotalCost = 800f;
            upgView.Military.OwnArmies[0].UpgradeFailureFlags = "UpgradeUnavailableAtPosition";
            upgView.Military.OwnArmies[0].Units[0].HasUpgrade = true;
            upgView.Military.OwnArmies[0].Units[0].CanUpgradeNow = false;
            upgView.Military.OwnArmies[0].Units[0].UpgradeBlockedReason = "UpgradeUnavailableAtPosition";

            var (upgPrompt, _) = TurnPromptAssembler.Assemble(upgView, new ManualRepository(Path.Combine(TestProjectRoot, "manuals")));
            Assert(!upgPrompt.Contains("Upgrade READY", StringComparison.Ordinal) &&
                   upgPrompt.Contains("**Upgrade LOCKED**", StringComparison.Ordinal) &&
                   upgPrompt.Contains("UpgradeUnavailableAtPosition", StringComparison.Ordinal),
                $"FB#5/#6/#9 [L2.9] must render Upgrade LOCKED (never READY) when CanUpgradeAnyNow=False even if UpgradeReadyUnitCount>0. Got:\n{upgPrompt}");

            // (b) FB#7: army_transfer(op=merge) across Water/Land boundary rejects pre-flight with WaterLandTransferBlocked
            var txView = BuildBaseEra1View();
            txView.Meta.WorldWidth = 76;
            txView.Military.OwnArmies.Clear();
            txView.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 1576UL, OwnerEmpireIndex = 1, Column = 27, Row = 19, TileIndex = 19 * 76 + 27, IsOnWater = true,
                Units = new List<UnitCompleteState> { new() { UnitGuid = 101UL, MovementRatio = 1f, HealthRatio = 1f } }
            });
            txView.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 4787UL, OwnerEmpireIndex = 1, Column = 26, Row = 19, TileIndex = 19 * 76 + 26, IsOnWater = false,
                Units = new List<UnitCompleteState> { new() { UnitGuid = 202UL, MovementRatio = 1f, HealthRatio = 1f } }
            });
            var mergeCross = new GameActionCommandDto
            {
                ActionType = "transfer_units",
                Parameters = new Dictionary<string, string> { ["sourceArmyGuid"] = "1576", ["targetArmyGuid"] = "4787", ["unitGuids"] = "101" }
            };
            string? mergeErr = SimulationOrderToolHandler.ValidateAgainstLiveState(mergeCross, txView);
            Assert(mergeErr != null && mergeErr.Contains("ERROR [WaterLandTransferBlocked]", StringComparison.Ordinal),
                $"FB#7 cross-domain Water/Land merge must fail pre-flight with WaterLandTransferBlocked. Got: {mergeErr}");

            // (c) FB#8: TryExtractStandingDistrictGuid parses "(guid=2960)" & FormatBattlePreviewInvalidTargetDiagnostics never recommends same targetX/targetY circularly
            Assert(InspectionAndMetaToolHandler.TryExtractStandingDistrictGuid(
                    "Target army stands on built district 'Extension_Era3_Mississippi' (guid=2960) — preview/attack the district.", out ulong parsedGuid) &&
                   parsedGuid == 2960UL,
                "FB#8 must parse standing district guid=2960 from Bridge v0.6.4 message.");

            var distView = BuildBaseEra1View();
            distView.Meta.EmpireIndex = 1;
            distView.Meta.WorldWidth = 76;
            distView.Military.OwnArmies[0].ArmyGuid = 2576UL;
            distView.Military.OwnArmies[0].Column = 30;
            distView.Military.OwnArmies[0].Row = 30;
            distView.Military.OwnArmies[0].TileIndex = 30 * 76 + 30;
            distView.Map.ExploredHexTiles.Add(new() { TileIndex = 30 * 76 + 30, Column = 30, Row = 30, Elevation = 3 });
            distView.Map.ExploredHexTiles.Add(new() { TileIndex = 30 * 76 + 31, Column = 31, Row = 30, Elevation = 3, TerritoryIndex = 46, DistrictName = "Extension_Era3_Mississippi" });
            distView.Map.ExploredHexTiles.Add(new() { TileIndex = 34 * 76 + 31, Column = 31, Row = 34, Elevation = 3, TerritoryIndex = 47, DistrictName = "Extension_Base_AdministrativeCenter" });

            string fb8Diag = InspectionAndMetaToolHandler.FormatBattlePreviewInvalidTargetDiagnostics(
                distView, 2576UL,
                new BattlePreviewRequestDto { ArmyGuid = 2576UL, TargetTileIndex = 30 * 76 + 31 },
                "Target army stands on built district 'Extension_Era3_Mississippi' (guid=2960)");
            Assert(fb8Diag.Contains("targetCityId=\"2960\"", StringComparison.Ordinal) &&
                   !fb8Diag.Contains("targetX=31, targetY=30", StringComparison.Ordinal),
                $"FB#8 diagnostic must direct to targetCityId=\"2960\" and NEVER circularly repeat targetX=31, targetY=30. Got:\n{fb8Diag}");

            // (d) FB#10: Unoccupied enemy Administrative Center diagnostic explains ransack workflow
            string fb10Diag = InspectionAndMetaToolHandler.FormatBattlePreviewInvalidTargetDiagnostics(
                distView, 2576UL,
                new BattlePreviewRequestDto { ArmyGuid = 2576UL, TargetTileIndex = 34 * 76 + 31 });
            Assert(fb10Diag.Contains("Extension_Base_AdministrativeCenter", StringComparison.Ordinal) &&
                   fb10Diag.Contains("ransack", StringComparison.OrdinalIgnoreCase),
                $"FB#10 unoccupied Administrative Center diagnostic must explain unwalled ransack workflow. Got:\n{fb10Diag}");
        });

        Run("211. Patrol #125 (FB#12): map_hex & PreserveExploredHexesIfOmitted Reconcile Live Visible Foreign Army Positions After Mid-Turn Refresh", () =>
        {
            int oldTile = 30 * 76 + 29;
            int newTile = 29 * 76 + 30;
            var before = BuildBaseEra1View();
            before.Meta.EmpireIndex = 1;
            before.Meta.WorldWidth = 76;
            before.Map.ExploredHexTiles.Add(new() { TileIndex = oldTile, Column = 29, Row = 30, VisibilityState = "LiveVisible", VisibleArmyGuid = 4844UL, TerrainType = "TerrainType_Prairie" });
            before.Map.ExploredHexTiles.Add(new() { TileIndex = newTile, Column = 30, Row = 29, VisibilityState = "ExploredFogged", VisibleArmyGuid = 0UL, DistrictName = "Extension_Base_Military", TerrainType = "TerrainType_Prairie" });

            // After mid-turn includeHexes=false refresh: foreign army 4844 moved from (29,30) -> (30,29) and is LiveVisible in VisibleForeignArmies
            var after = BuildBaseEra1View();
            after.Meta.EmpireIndex = 1;
            after.Meta.WorldWidth = 76;
            after.Map.ExploredHexTiles.Clear();
            after.Military.VisibleForeignArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 4844UL, OwnerEmpireIndex = 2, Column = 30, Row = 29, TileIndex = newTile, CombatStrength = 104f
            });

            ToolSessionContext.PreserveExploredHexesIfOmitted(before, after);
            Assert(after.Map.ExploredHexTiles.First(h => h.TileIndex == oldTile).VisibleArmyGuid == 0UL &&
                   after.Map.ExploredHexTiles.First(h => h.TileIndex == newTile).VisibleArmyGuid == 4844UL,
                "PreserveExploredHexesIfOmitted must clear stale VisibleArmyGuid on old tile and set live VisibleArmyGuid on new tile.");

            string hexOut = LiveMapDatabase.ExecuteMapHex(after, 30, 29, null, null, 1);
            Assert(hexOut.Contains("(30,29)") &&
                   hexOut.Contains("ForeignArmy:4844(E2,Str=104)", StringComparison.Ordinal) &&
                   !hexOut.Contains("(29,30)` [Terr#0") &&
                   hexOut.IndexOf("ForeignArmy:4844", StringComparison.Ordinal) > hexOut.IndexOf("(30,29)", StringComparison.Ordinal),
                $"FB#12 map_hex must display live VisibleForeignArmies occupancy at (30,29) even when preserved hex VisibilityState was ExploredFogged. Got:\n{hexOut}");
        });

        Run("212. Patrol #126 (FB#13/#14): claim_wonder Preserves NoValidWonderPlacementSite Over Contradictory LiveWonderStateChanged & map_city Wonder EngineNetDelta Local-Scope Disclaimer", () =>
        {
            // (a) FB#13. Exercise the real claim handler against an offline native rejection.
            var observed=ExplicitQueueView();
            const string wonder="Eiffel";
            observed.WondersAndProjects.ArtificialWonders=[new() { DefinitionName=wonder,Status="Unclaimed",
                CanClaimNow=true,ClaimCheckKnown=true,ValidPlacementSitesKnown=true,ValidPlacementSiteCount=0 }];
            var script=new ScriptedObservations();
            using var http=new HttpClient(script) { BaseAddress=new Uri("http://test.invalid") };
            using var bridge=new BridgeApiClient(http);
            var ctx=new ToolSessionContext(observed.Meta.Turn,0,new(),bridge,null!,null!);
            script.Add(new GameActionBatchResponse { EmpireIndex=0,Turn=observed.Meta.Turn,TotalCommands=1,FailedCount=1,
                Results=[new() { ActionId="fb13",ActionType="claim_wonder",OrderType="OrderClaimArtificialWonder",
                    Succeeded=false,OrderResponse="Invalid",PostOrderResponse="Invalid",Message="NoValidWonderPlacementSite" }] });
            script.Miss();
            script.Miss();
            var receipt=new SimulationOrderToolHandler().ExecuteAsync(ctx,new() { Id="fb13",Name="claim_wonder" },
                TurnToolCatalog.AllSpecs["claim_wonder"],new() { ["wonder"]=wonder },observed,CancellationToken.None).GetAwaiter().GetResult();
            var (sent,engine)=receipt.AuditedActions.Single();
            Assert(!receipt.Succeeded && !engine.Succeeded && engine.OrderResponse=="Invalid" &&
                engine.Message=="NoValidWonderPlacementSite" && receipt.Feedback.Contains("NoValidWonderPlacementSite") &&
                !receipt.Feedback.Contains("LiveWonderStateChanged") && sent.Parameters.Count==1 &&
                sent.Parameters["wonderName"]==wonder && script.Requests.Count(x=>x.StartsWith("POST "))==1 &&
                script.Requests.First().EndsWith("/actions",StringComparison.Ordinal),
                $"FB#13 the selected claim and the engine refusal must survive unchanged. {receipt.Feedback}");

            // (b) FB#14: map_city(previewItem=Extension_ArtificialWonder_Era5_EiffelTower) emits explicit local-only scope note for EngineNetDelta
            var wView = BuildBaseEra1View();
            wView.Meta.WorldWidth = 76;
            wView.Settlements[0].SettlementGuid = 827UL;
            wView.Settlements[0].Name = "Babylon";
            wView.Settlements[0].MainTerritoryIndex = 38;
            int siteTile = 10 * 76 + 27;
            wView.Map.ExploredHexTiles.Add(new()
            {
                TileIndex = siteTile, Column = 27, Row = 10, TerritoryIndex = 38,
                TerrainType = "TerrainType_Prairie", VisibilityState = "LiveVisible", NodeFlags = "Stoppable"
            });
            wView.Settlements[0].AvailableConstructions.Add(new AvailableConstructionDto
            {
                DefinitionName = "Extension_ArtificialWonder_Era5_EiffelTower",
                LocalizedName = "Eiffel Tower",
                IsAvailable = true,
                ValidPlacementTiles = new List<DistrictPlacementOptionDto>
                {
                    new()
                    {
                        TileIndex = siteTile, Column = 27, Row = 10, HasExactEngineBreakdown = true,
                        SettlementGain = new FimsDto { Industry = 20f }
                    }
                }
            });
            string eiffelPreview = LiveMapDatabase.ExecuteMapCity(wView, "827", "Extension_ArtificialWonder_Era5_EiffelTower", compact: true);
            Assert(eiffelPreview.Contains("Placement Preview Scope (`EngineNetDelta`)", StringComparison.Ordinal) &&
                   eiffelPreview.Contains("local hex & adjacency placement-pin yields only", StringComparison.Ordinal) &&
                   eiffelPreview.Contains("inspect_definition", StringComparison.Ordinal),
                $"FB#14 map_city preview for Cultural Wonders must clarify EngineNetDelta is local-only and point to inspect_definition. Got:\n{eiffelPreview}");
        });

        Run("213. Patrol #127 (FB#15/#16): army_transfer TargetArmyStackCapExceeded Pre-Flight & DestinationOccupiedByOwnArmy Adjacent Merge Hex Hint", () =>
        {
            // (a) FB#15: Merging 1 unit into a full 6/6 stack rejects pre-flight with TargetArmyStackCapExceeded (free slots=0)
            var capView = BuildBaseEra1View();
            capView.Meta.WorldWidth = 76;
            capView.Military.ArmyMaximumSize = 6f;
            capView.Military.OwnArmies.Clear();
            capView.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 4822UL, OwnerEmpireIndex = 2, Column = 30, Row = 25, TileIndex = 25 * 76 + 30, IsOnWater = false,
                Units = new List<UnitCompleteState> { new() { UnitGuid = 11UL, MovementRatio = 0.5f, HealthRatio = 1f } }
            });
            capView.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 4844UL, OwnerEmpireIndex = 2, Column = 30, Row = 26, TileIndex = 26 * 76 + 30, IsOnWater = false,
                Units = Enumerable.Range(20, 6).Select(i => new UnitCompleteState { UnitGuid = (ulong)i, MovementRatio = 0.5f, HealthRatio = 1f }).ToList()
            });
            var overCapMerge = new GameActionCommandDto
            {
                ActionType = "transfer_units",
                Parameters = new Dictionary<string, string> { ["sourceArmyGuid"] = "4822", ["targetArmyGuid"] = "4844", ["unitGuids"] = "11" }
            };
            string? capErr = SimulationOrderToolHandler.ValidateAgainstLiveState(overCapMerge, capView);
            Assert(capErr != null &&
                   capErr.Contains("ERROR [TargetArmyStackCapExceeded]", StringComparison.Ordinal) &&
                   capErr.Contains("6/6", StringComparison.Ordinal) &&
                   capErr.Contains("free slots=`0`", StringComparison.Ordinal),
                $"FB#15 merge into full 6/6 stack must reject with TargetArmyStackCapExceeded. Got: {capErr}");

            // (b) FB#16: move_army onto own army hex includes nearest open same-domain adjacent merge hex(es)
            int occTile = 19 * 76 + 26;
            int adjFreeTile = 19 * 76 + 25;
            capView.Military.OwnArmies[0].Column = 23;
            capView.Military.OwnArmies[0].Row = 19;
            capView.Military.OwnArmies[0].TileIndex = 19 * 76 + 23;
            capView.Military.OwnArmies[1].Column = 26;
            capView.Military.OwnArmies[1].Row = 19;
            capView.Military.OwnArmies[1].TileIndex = occTile;
            capView.Map.ExploredHexTiles.Add(new()
            {
                TileIndex = occTile, Column = 26, Row = 19, IsWater = false, NodeFlags = "Stoppable",
                Neighbors = new List<HexNeighborEdgeDto> { new() { Direction = "W", TileIndex = adjFreeTile, Column = 25, Row = 19, HasRidge = false } }
            });
            capView.Map.ExploredHexTiles.Add(new()
            {
                TileIndex = adjFreeTile, Column = 25, Row = 19, IsWater = false, NodeFlags = "Stoppable"
            });
            var moveOntoOwn = new GameActionCommandDto
            {
                ActionType = "move_army",
                Parameters = new Dictionary<string, string> { ["armyGuid"] = "4822", ["tileIndex"] = occTile.ToString() }
            };
            string? moveOwnErr = SimulationOrderToolHandler.ValidateAgainstLiveState(moveOntoOwn, capView);
            Assert(moveOwnErr != null &&
                   moveOwnErr.Contains("ERROR [DestinationOccupiedByOwnArmy]", StringComparison.Ordinal) &&
                   moveOwnErr.Contains("Nearest open same-domain adjacent merge hex(es): `(25,19)`", StringComparison.Ordinal),
                $"FB#16 DestinationOccupiedByOwnArmy must suggest nearest open adjacent merge hex. Got: {moveOwnErr}");
        });

        Run("214. Patrol #129 (FB#22): Military Unit Population Buyout Explicit PopulationBuyoutUnavailable Error & Manual Ch.02 Parity", () =>
        {
            var uView = BuildBaseEra1View();
            uView.Economy.MoneyStock = 300f;
            uView.Settlements[0].SettlementGuid = 1701UL;
            uView.Settlements[0].Name = "Kiš";
            uView.Settlements[0].Population = 12f;
            uView.Settlements[0].ConstructionQueue.Clear();
            uView.Settlements[0].ConstructionQueue.Add(new()
            {
                DefinitionName = "LandUnit_Era4_Common_Halberdiers",
                LocalizedName = "Halberdiers",
                Presentation = new(){MoneyAllowed=true,MoneyAffordable=true,PopulationAllowed=false},
                BuyoutMoneyCost = 240f,
                BuyoutPopulationCost = 0f
            });
            var popUnitBuyout = new GameActionCommandDto
            {
                ActionType = "buyout_construction",
                Parameters = new Dictionary<string, string>
                {
                    ["settlementGuid"] = "1701",
                    ["constructionIndex"] = "0",
                    ["currency"] = "Population"
                }
            };
            string? popUnitErr = SimulationOrderToolHandler.ValidateAgainstLiveState(popUnitBuyout, uView);
            Assert(popUnitErr != null &&
                   popUnitErr.Contains("ERROR [PopulationBuyoutUnavailable]", StringComparison.Ordinal) &&
                   popUnitErr.Contains("CanBeBoughtOutWithPopulation=False", StringComparison.Ordinal) &&
                   popUnitErr.Contains("MoneyBuyout=240", StringComparison.Ordinal),
                $"FB#22 Military unit Population buyout must fail with PopulationBuyoutUnavailable & MoneyBuyout hint. Got: {popUnitErr}");

            var manuals = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));
            Assert((manuals.ReadChapter("02")?.MarkdownContent ?? string.Empty).Contains("CanBeBoughtOutWithPopulation=False", StringComparison.Ordinal),
                "Manual Ch.02 must document that Military Units cannot use PopBuyout.");
        });

        Run("215. Patrol #130 (FB#25-#28): BuyoutBlockedByActiveBattle Pre-Flight, Compact [L2.4] Queue Pause Tag, Post-Battle Stale Note & inspect_definition v1 Context Matrix", () =>
        {
            // (a) FB#25/#26: city_buyout on queue row carrying ConstructionInsideBattle fails cleanly pre-flight & [L2.4] shows PAUSED tag
            var bView = BuildBaseEra1View();
            bView.Economy.MoneyStock = 500f;
            bView.Settlements[0].SettlementGuid = 1020UL;
            bView.Settlements[0].Name = "Sippar";
            bView.Settlements[0].ConstructionQueue.Clear();
            bView.Settlements[0].ConstructionQueue.Add(new()
            {
                DefinitionName = "Extension_Base_PublicOrder",
                LocalizedName = "Commons Quarter",
                BuyoutMoneyCost = 123f,
                FailureFlags = "ConstructionInsideBattle"
            });
            bView.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 5443UL, BattleType = "Field", BattleState = "ContenderRound", IsFinished = false,
                BattleColumn = 26, BattleRow = 18, AttackerEmpireIndex = 2, DefenderEmpireIndex = 1
            });
            var blockedBuyout = new GameActionCommandDto
            {
                ActionType = "buyout_construction",
                Parameters = new Dictionary<string, string> { ["settlementGuid"] = "1020", ["constructionIndex"] = "0", ["currency"] = "Money" }
            };
            string? blockedErr = SimulationOrderToolHandler.ValidateAgainstLiveState(blockedBuyout, bView);
            Assert(blockedErr != null &&
                   blockedErr.Contains("ERROR [BuyoutBlockedByActiveBattle]", StringComparison.Ordinal) &&
                   blockedErr.Contains("battleId=5443", StringComparison.Ordinal),
                $"FB#25/#26 buyout on ConstructionInsideBattle row must reject pre-flight naming battleId=5443. Got: {blockedErr}");
            var (bPrompt, _) = TurnPromptAssembler.Assemble(bView, new ManualRepository(Path.Combine(TestProjectRoot, "manuals")));
            Assert(bPrompt.Contains("[**PAUSED:`ConstructionInsideBattle`**]", StringComparison.Ordinal),
                $"FB#25 compact [L2.4] queue row must surface ConstructionInsideBattle pause tag. Got:\n{bPrompt}");

            // (b) FB#27: When ActiveBattles is empty after battle closes mid-turn, FormatQueueConstructionInsideBattleBanner includes stale-tick note
            bView.Military.ActiveBattles.Clear();
            string staleBanner = EnginePanelInspector.FormatQueueConstructionInsideBattleBanner(bView.Settlements[0], bView);
            Assert(staleBanner.Contains("no active battle remains in your live military roster", StringComparison.Ordinal),
                $"FB#27 post-battle ConstructionInsideBattle banner must explain mid-turn tick clearing. Got: {staleBanner}");

            // (c) FB#28: inspect_definition tool schema explicitly documents supported context matrix
            Assert(TurnToolCatalog.TryGetSpec("inspect_definition", out var idSpec), "inspect_definition spec must exist.");
            string schemaJson = System.Text.Json.JsonSerializer.Serialize(idSpec.OpenAiDefinition);
            Assert(schemaJson.Contains("supported ONLY for definitionType=", StringComparison.Ordinal) &&
                   schemaJson.Contains("UNSUPPORTED for all definitionTypes in v1", StringComparison.Ordinal),
                $"FB#28 inspect_definition schema must clarify v1 context matrix. Got: {schemaJson}");
        });

        Run("216. Patrol #132 (FB#34): Bridge v0.6.4 Bogus FullLifeUnitCantBeHealed Suppression on Damaged Armies (Military Panel, [L2.9], Pre-Flight Unblock & Foreign-Territory PositionNotValid)", () =>
        {
            // (a) Exact T155 E1 Army 5807: damaged units (68.5%, 69.5%, 47.5%) inside own Terr#38 carrying Bridge v0.6.4
            // bogus FullLifeUnitCantBeHealed (EditableProperty.Value reflection bug)
            var hView = BuildBaseEra1View();
            hView.Meta.EmpireIndex = 1;
            hView.Meta.BridgeVersion = "0.6.4";
            hView.EraAndCulture.CurrentEraIndex = 5;
            hView.Economy.MoneyStock = 368.3f;
            hView.Settlements[0].MainTerritoryIndex = 38;
            hView.Map.ExploredTerritories.Add(new TerritoryCompleteState
            {
                TerritoryIndex = 38, Name = "Shama", OwnerEmpireIndex = 1, SettlementStatus = "City"
            });
            hView.Map.ExploredTerritories.Add(new TerritoryCompleteState
            {
                TerritoryIndex = 99, Name = "EnemyCoast", OwnerEmpireIndex = 2, SettlementStatus = "City"
            });
            hView.Military.OwnArmies.Clear();
            var army5807 = new ArmyCompleteState
            {
                ArmyGuid = 5807UL, OwnerEmpireIndex = 1, Column = 31, Row = 16, TileIndex = 16 * 76 + 31,
                TerritoryIndex = 38, IsOnWater = true, MovementSpeed = 5f, CombatStrength = 107f, HealthRatio = 0.618f,
                IsLocked = false, CanHealNow = false, HealCost = 0f,
                HealFailureFlags = "FullLifeUnitCantBeHealed",
                HealFailureReason = "FullLifeUnitCantBeHealed (all units already at 100% HP)",
                Units = new List<UnitCompleteState>
                {
                    new() { UnitGuid = 5806UL, LocalizedName = "Halberdiers", DefinitionName = "LandUnit_Era4_Common_Halberdiers", HealthRatio = 0.685f, MovementRatio = 1f, CombatStrength = 36f, HealFailureFlags = "FullLifeUnitCantBeHealed" },
                    new() { UnitGuid = 5813UL, LocalizedName = "Halberdiers", DefinitionName = "LandUnit_Era4_Common_Halberdiers", HealthRatio = 0.695f, MovementRatio = 1f, CombatStrength = 36f, HealFailureFlags = "FullLifeUnitCantBeHealed" },
                    new() { UnitGuid = 5817UL, LocalizedName = "Great Swordsmen", DefinitionName = "LandUnit_Era3_Common_GreatSwordsmen", HealthRatio = 0.475f, MovementRatio = 1f, CombatStrength = 35f, HealFailureFlags = "FullLifeUnitCantBeHealed" }
                }
            };
            var armyForeign = new ArmyCompleteState
            {
                ArmyGuid = 5900UL, OwnerEmpireIndex = 1, Column = 40, Row = 16, TileIndex = 16 * 76 + 40,
                TerritoryIndex = 99, MovementSpeed = 4f, CombatStrength = 70f, HealthRatio = 0.70f,
                IsLocked = false, CanHealNow = false, HealCost = 0f,
                HealFailureFlags = "FullLifeUnitCantBeHealed",
                HealFailureReason = "FullLifeUnitCantBeHealed (all units already at 100% HP)",
                Units = new List<UnitCompleteState>
                {
                    new() { UnitGuid = 5901UL, LocalizedName = "Halberdiers", HealthRatio = 0.70f, MovementRatio = 1f, CombatStrength = 35f }
                }
            };
            var armyFullHp = new ArmyCompleteState
            {
                ArmyGuid = 5999UL, OwnerEmpireIndex = 1, Column = 30, Row = 16, TileIndex = 16 * 76 + 30,
                TerritoryIndex = 38, MovementSpeed = 4f, CombatStrength = 36f, HealthRatio = 1.0f,
                IsLocked = false, CanHealNow = false, HealCost = 0f,
                HealFailureFlags = "FullLifeUnitCantBeHealed",
                HealFailureReason = "FullLifeUnitCantBeHealed (all units already at 100% HP)",
                Units = new List<UnitCompleteState>
                {
                    new() { UnitGuid = 5998UL, LocalizedName = "Halberdiers", HealthRatio = 1.0f, MovementRatio = 1f, CombatStrength = 36f }
                }
            };
            hView.Military.OwnArmies.Add(army5807);
            hView.Military.OwnArmies.Add(armyForeign);
            hView.Military.OwnArmies.Add(armyFullHp);

            Assert(EnginePanelInspector.IsBridgeV064BrokenFullLifeHealDiag(army5807),
                "FB#34 damaged army 5807 with FullLifeUnitCantBeHealed must trigger IsBridgeV064BrokenFullLifeHealDiag.");
            Assert(!EnginePanelInspector.IsBridgeV064BrokenFullLifeHealDiag(armyFullHp),
                "FB#34 genuinely full-HP army 5999 must NOT trigger IsBridgeV064BrokenFullLifeHealDiag.");

            string milPanel = EnginePanelInspector.InspectPanel(hView, "military", null);
            Assert(!milPanel.Contains("FullLifeUnitCantBeHealed", StringComparison.Ordinal) &&
                   milPanel.Contains("InstantHeal=`ELIGIBLE (friendly Terr#38; DamagedUnits=[5806:Halberdiers(", StringComparison.Ordinal) &&
                   milPanel.Contains("InstantHeal=`LOCKED (PositionNotValid (Army stands in foreign Terr#99", StringComparison.Ordinal),
                $"FB#34 military panel must suppress bogus FullLifeUnitCantBeHealed and show ELIGIBLE in own Terr#38 + PositionNotValid in foreign Terr#99. Got:\n{milPanel}");

            var (hPrompt, _) = TurnPromptAssembler.Assemble(hView, new ManualRepository(Path.Combine(TestProjectRoot, "manuals")));
            Assert(!hPrompt.Contains("FullLifeUnitCantBeHealed", StringComparison.Ordinal) &&
                   hPrompt.Contains("**Heal ELIGIBLE** (friendly Terr#38", StringComparison.Ordinal),
                $"FB#34 [L2.9] prompt must suppress bogus FullLifeUnitCantBeHealed and show Heal ELIGIBLE for friendly Terr#38. Got:\n{hPrompt}");

            // Pre-flight unblocks heal in friendly Terr#38, blocks in foreign Terr#99 with PositionNotValid, and still blocks genuinely full-HP army!
            var healFriendly = new GameActionCommandDto { ActionType = "heal_units", Parameters = new() { ["entityGuid"] = "5807", ["unitGuids"] = "5806,5813,5817" } };
            Assert(SimulationOrderToolHandler.ValidateAgainstLiveState(healFriendly, hView) == null,
                "FB#34 heal_units in friendly Terr#38 must pass preflight despite Bridge v0.6.4 bogus FullLifeUnitCantBeHealed.");

            var healForeign = new GameActionCommandDto { ActionType = "heal_units", Parameters = new() { ["entityGuid"] = "5900", ["unitGuids"] = "5901" } };
            string? foreignErr = SimulationOrderToolHandler.ValidateAgainstLiveState(healForeign, hView);
            Assert(foreignErr != null &&
                   foreignErr.Contains("PositionNotValid", StringComparison.Ordinal) &&
                   !foreignErr.Contains("FullLifeUnitCantBeHealed", StringComparison.Ordinal),
                $"FB#34 heal_units in foreign Terr#99 must reject with PositionNotValid (never FullLifeUnitCantBeHealed). Got: {foreignErr}");

            var healFull = new GameActionCommandDto { ActionType = "heal_units", Parameters = new() { ["entityGuid"] = "5999", ["unitGuids"] = "5998" } };
            string? fullErr = SimulationOrderToolHandler.ValidateAgainstLiveState(healFull, hView);
            Assert(fullErr != null && fullErr.Contains("ERROR [FullLifeUnitCantBeHealed]", StringComparison.Ordinal),
                $"FB#34 genuinely 100%-HP army must still be rejected with FullLifeUnitCantBeHealed. Got: {fullErr}");

            // SummarizeArmyMaintenanceBlockFlags suppresses bogus FullLifeUnitCantBeHealed too
            string blockSummary = ActionAvailabilityEvaluator.SummarizeArmyMaintenanceBlockFlags(new[] { army5807 });
            Assert(!blockSummary.Contains("FullLifeUnitCantBeHealed", StringComparison.Ordinal),
                $"FB#34 SummarizeArmyMaintenanceBlockFlags must suppress bogus FullLifeUnitCantBeHealed on damaged armies. Got: {blockSummary}");
        });

        Run("217. Patrol #133 (FB#35): Transparent BattlePreview Target Redirect Disclosure (Army on MainBorough -> City Siege/Assault) & Explicit Battle Scope Labeling", () =>
        {
            // (a) Exact T159 E1 FB#35 scenario: requested targetArmyId=5865 standing on Extension_Base_Food @(49,27),
            // auto-resolved via Patrol #124 to enclosing MainBorough 826 (Militia main defender + Army 5865 reinforcing)
            var bpView = BuildBaseEra1View();
            bpView.Meta.EmpireIndex = 1;
            bpView.Meta.WorldWidth = 76;
            var army5807 = new ArmyCompleteState
            {
                ArmyGuid = 5807UL, OwnerEmpireIndex = 1, Column = 50, Row = 26, TileIndex = 26 * 76 + 50,
                IsOnWater = true, CombatStrength = 107f, MovementSpeed = 5f
            };
            var boroughPreview = new BattlePreviewDto
            {
                Succeeded = true,
                IsValid = true,
                DefenderGuid = 826UL,
                DefenderKind = "MainBorough",
                DefenderEmpireIndex = 2,
                BattleTileIndex = 27 * 76 + 49,
                BattleColumn = 49,
                BattleRow = 27,
                Attacker = new BattleGroupPreviewDto { EmpireIndex = 1, MainCombatStrength = 107f, ReinforcementCombatStrength = 72f },
                Defender = new BattleGroupPreviewDto { EmpireIndex = 2, MainCombatStrength = 238f, ReinforcementCombatStrength = 84f }
            };
            string bridgeMsg = "Engine rejected this battle combination (RequestBattlePreview.IsValid=false): Target army stands on built district 'Extension_Base_Food' (guid=826) — preview/attack the district.";
            Assert(InspectionAndMetaToolHandler.TryExtractStandingDistrictName(bridgeMsg) == "Extension_Base_Food",
                "FB#35 TryExtractStandingDistrictName must extract 'Extension_Base_Food'.");

            string redirectedOut = InspectionAndMetaToolHandler.FormatBattlePreviewResult(
                bpView, army5807, boroughPreview, 5807UL, requestedArmyGuid: 5865UL, resolvedFromDistrictMessage: bridgeMsg);
            Assert(redirectedOut.Contains("[TARGET REDIRECT — STANDALONE ARMY ATTACK IMPOSSIBLE HERE]", StringComparison.Ordinal) &&
                   redirectedOut.Contains("targetArmyId=\"5865\"", StringComparison.Ordinal) &&
                   redirectedOut.Contains("DepartmentOfBattles.CheckBattleCombinations", StringComparison.Ordinal) &&
                   redirectedOut.Contains("Extension_Base_Food", StringComparison.Ordinal) &&
                   redirectedOut.Contains("MainBorough 826", StringComparison.Ordinal) &&
                   redirectedOut.Contains("Army `5865` joining as a Defender Reinforcement", StringComparison.Ordinal) &&
                   redirectedOut.Contains("**Battle Scope**: **CITY / MAINBOROUGH SIEGE-ASSAULT**", StringComparison.Ordinal) &&
                   redirectedOut.Contains("If you intend to initiate this **City Siege / MainBorough Assault**", StringComparison.Ordinal),
                $"FB#35 redirected battle_preview must explicitly disclose Army->MainBorough redirect, engine rule, and City Siege/Assault scope. Got:\n{redirectedOut}");

            // (b) Direct MainBorough preview (no army redirect): shows City Siege-Assault Battle Scope WITHOUT redirect banner
            string directBoroughOut = InspectionAndMetaToolHandler.FormatBattlePreviewResult(bpView, army5807, boroughPreview, 5807UL);
            Assert(!directBoroughOut.Contains("[TARGET REDIRECT", StringComparison.Ordinal) &&
                   directBoroughOut.Contains("**Battle Scope**: **CITY / MAINBOROUGH SIEGE-ASSAULT**", StringComparison.Ordinal),
                $"FB#35 direct MainBorough preview must label CITY / MAINBOROUGH SIEGE-ASSAULT without redirect banner. Got:\n{directBoroughOut}");

            // (c) Standard Field Army preview: shows FIELD ARMY BATTLE without redirect or siege-assault warnings
            var fieldPreview = new BattlePreviewDto
            {
                Succeeded = true,
                IsValid = true,
                DefenderGuid = 5865UL,
                DefenderKind = "Army",
                DefenderEmpireIndex = 2,
                BattleTileIndex = 27 * 76 + 49,
                BattleColumn = 49,
                BattleRow = 27,
                Attacker = new BattleGroupPreviewDto { EmpireIndex = 1, MainCombatStrength = 107f },
                Defender = new BattleGroupPreviewDto { EmpireIndex = 2, MainCombatStrength = 84f }
            };
            string fieldOut = InspectionAndMetaToolHandler.FormatBattlePreviewResult(
                bpView, army5807, fieldPreview, 5807UL, requestedArmyGuid: 5865UL);
            Assert(!fieldOut.Contains("[TARGET REDIRECT", StringComparison.Ordinal) &&
                   !fieldOut.Contains("CITY / MAINBOROUGH SIEGE-ASSAULT", StringComparison.Ordinal) &&
                   fieldOut.Contains("**Battle Scope**: **FIELD ARMY BATTLE**", StringComparison.Ordinal),
                $"FB#35 field army preview must label FIELD ARMY BATTLE cleanly. Got:\n{fieldOut}");
        });
    }
}
