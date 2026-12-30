using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>
/// v0.6.7 (deep-audit wave) CliHost/hard-lock regression suite (#270-#276). Covers the three CliHost
/// CRITICALs (C-C1 SiegeContinued must never hard-lock end_turn, C-C2 an already-confirmed side must not be
/// locked, C-C3 independent [L2.9] military/diplomacy sub-budgets) plus the high-frequency HIGHs
/// (C-H1 zombie-siege BridgeVersion/SiegeDataSource judgement, C-H2 reinforcement/garrison/tactical locks,
/// C-H3 tenet tier never stuck at Tier0, C-H4 foreign EWC FoW progress, C-H7 TopPolluter masking,
/// C-H8 map-tool sanitize wiring) and the offline-checkable C-M items. Behaviour assertions drive the REAL
/// public helpers/panels; source scans are comment-aware.
/// </summary>
public static partial class ArchitectureUnitTests
{
    private static void RunV067CliHardlockTests(Action<string, Action> Run)
    {
        Run("270. V067 C-C1: SiegeContinued requires no command, hard lock or AI delegation", () =>
        {
            Assert(MandatoryDecisionService.IsSiegeFamilyBattleState("SiegeContinued"),
                "C-C1: SiegeContinued must be classified as a passive siege state exactly like Siege.");
            Assert(MandatoryDecisionService.IsMultiTurnNonBlockingBattleState("SiegeContinued"),
                "C-C1: SiegeContinued must be a multi-turn non-blocking battle state (no end_turn hard lock).");
            Assert(MandatoryDecisionService.IsMultiTurnNonBlockingBattleState("Siege"),
                "the canonical Siege state must stay non-blocking (regression guard).");

            var view = V065BattleView(0);
            var siegeBattle = new BattleCompleteState
            {
                BattleGuid = 770042UL,
                ViewerBattleSlot = 0,
                BattleState = "SiegeContinued",
                BattleType = "Siege",
                AttackerEmpireIndex = 0,
                DefenderEmpireIndex = 1,
                AttackerMainArmyGuid = 501UL,
                DefenderMainArmyGuid = 9002UL
            };
            view.Military.ActiveBattles = new List<BattleCompleteState> { siegeBattle };
            Assert(!MandatoryDecisionService.BattleRequiresViewerCommandNow(view, siegeBattle),
                "C-C1: a passive SiegeContinued battle must never require a battle_command.");
            Assert(MandatoryDecisionService.GetBattleHardLockBattles(view).Count == 0,
                "C-C1: GetBattleHardLockBattles must not report a SiegeContinued battle.");
            Assert(!MandatoryDecisionService.HasUnresolvedHardEngineLocks(view),
                "C-C1: end_turn must stay reachable during a SiegeContinued siege.");
            Assert(MandatoryDecisionService.EvaluateAll(view).All(i => i.Category != "ActiveBattle"),
                "C-C1: EvaluateAll must not emit an ActiveBattle hard-lock item for SiegeContinued.");

            // A stale WaitTurn label and old buttons cannot reopen the phase.
            view.Meta.BridgeVersion="0.6.17";
            var siege = new SiegeSummaryDto
            {
                BattleGuid=770042UL, SiegeState="WaitTurn", ViewerRole="Besieger", BesiegerEmpireIndex=0, DefenderEmpireIndex=1,
                CanLaunchAssault=true, WaitingForBesiegerFirstAction=false
            };
            view.Military.ActiveSieges=[siege];
            siegeBattle.ViewerTurn=new(){EmpireIndex=0,BattleState="SiegeContinued",ViewerRole="Attacker",
                OwnContenderVerified=true,CanContinueSiegeNow=true,CanAbandonSiegeNow=true};
            Assert(!ActionAvailabilityEvaluator.EvaluateToolAvailability("siege_command", view).IsAvailable &&
                !ActionAvailabilityEvaluator.EvaluateToolAvailability("battle_command",view).IsAvailable &&
                BattleActionPolicy.ForActiveSiege(siege,siegeBattle,0).AllowedSiegeCommands.Count==0,
                "SiegeContinued kept a command mounted.");
            string notice=string.Join(" ",MandatoryDecisionService.EvaluateMultiTurnDeferrableNotices(view));
            string panel=EnginePanelInspector.InspectPanel(view,"military",null);
            Assert(notice.Contains("SiegeContinued") && !notice.Contains("siege_command(") &&
                !panel.Contains("siege_command(") && !panel.Contains("battle_command(") &&
                !panel.Contains("active assault combat running"),"Waiting was misreported as an active choice.");
            var command=new GameActionCommandDto {ActionType="manage_siege",Parameters={{"battleGuid","770042"},{"decision","assault"}}};
            string? denied=SimulationOrderToolHandler.ValidateAgainstLiveState(command,view);
            Assert(denied!=null && denied.Contains("SiegeContinued") && !denied.Contains("NextStep"),
                "A passive phase must never offer a substitute action.");
            siegeBattle.BattleState=siegeBattle.ViewerTurn.BattleState="Siege";
            Assert(ActionAvailabilityEvaluator.EvaluateToolAvailability("siege_command",view).IsAvailable &&
                SimulationOrderToolHandler.ValidateAgainstLiveState(command,view)==null,
                "The new Siege phase must honor the player's available assault.");
            command.Parameters.Remove("decision");
            Assert(SimulationOrderToolHandler.ValidateAgainstLiveState(command,view)!=null,
                "An omitted action became an implicit continue.");
            siegeBattle.BattleState=siegeBattle.ViewerTurn.BattleState="SiegeContinued";

            // Source contract: all five surfaces special-case SiegeContinued.
            string wakeUp = V065Code("src/HumankindArena.CliHost/MandatoryDecisionService.WakeUp.cs");
            Batch2AssertContains(wakeUp, "string.Equals(battleState, SiegeContinued, StringComparison.OrdinalIgnoreCase);",
                "C-C1: the hard-lock predicate must treat SiegeContinued as a passive siege");
            string metaEra = V065Code("src/HumankindLLMBridge/Extractors/MetaEraEconomyExtractor.cs");
            Batch2AssertContains(metaEra, "b.State != BattleState.Siege && b.State != BattleState.SiegeContinued)",
                "C-C1: the Bridge must exempt BOTH Siege and SiegeContinued from the hard-lock/AI-delegation list");
            string policy = V065Code("src/HumankindArena.CliHost/Rules/BattleActionPolicy.cs");
            Batch2AssertContains(policy, "case StateSiegeContinued:", "C-C1: BattleActionPolicy must case SiegeContinued explicitly");
            string availability = V065Code("src/HumankindArena.CliHost/ActionAvailabilityEvaluator.cs");
            Batch2AssertContains(availability, "EvaluateLiveSiegeDecision", "C-C1: use the current siege menu.");
            string orders = V065Code("src/HumankindLLMBridge/Orders/OrderExecutorCore.cs");
            Batch2AssertNotContains(orders,"AutoDelegateActiveBattlesOnEndTurn","C-C1: no battle delegation on end_turn.");
        });

        Run("271. V067 C-C2: a battle participant that ALREADY confirmed is not hard-locked while it merely waits for the opponent", () =>
        {
            var view = V065BattleView(0);
            var battle = new BattleCompleteState
            {
                BattleGuid = 770042UL,
                ViewerBattleSlot = 0,
                BattleState = "Confirmation",
                AttackerEmpireIndex = 0,
                DefenderEmpireIndex = 1,
                AttackerMainArmyGuid = 501UL,
                DefenderMainArmyGuid = 9002UL,
                AttackerConfirmationReady = true,
                DefenderConfirmationReady = false
            };
            view.Military.ActiveBattles = new List<BattleCompleteState> { battle };

            Assert(!MandatoryDecisionService.BattleStateRequiresViewerCommand(battle, 0),
                "C-C2: the already-confirmed attacker must not owe a battle command.");
            Assert(MandatoryDecisionService.IsViewerWaitingForOpponentConfirmation(battle, 0),
                "C-C2: the already-confirmed attacker must be classified as waiting for the opponent.");
            Assert(!MandatoryDecisionService.BattleRequiresViewerCommandNow(view, battle),
                "C-C2: the already-confirmed side must not be hard-locked.");
            Assert(!MandatoryDecisionService.HasUnresolvedHardEngineLocks(view),
                "C-C2: end_turn must be reachable for the already-confirmed side.");
            var evalAll = MandatoryDecisionService.EvaluateAll(view).Where(i => i.Category == "ActiveBattle").ToList();
            Assert(evalAll.Count == 1 && evalAll[0].IsAdvisoryOnly && !evalAll[0].IsHardEngineLock &&
                   evalAll[0].ShortPromptLine.Contains("WAITING FOR OPPONENT", StringComparison.Ordinal),
                "C-C2: EvaluateAll must emit exactly one non-blocking [WAITING FOR OPPONENT] advisory item for the already-confirmed side.");
            List<string> notices = MandatoryDecisionService.EvaluateMultiTurnDeferrableNotices(view);
            Assert(!notices.Any(n => n.Contains("WAITING FOR OPPONENT", StringComparison.Ordinal)),
                "C-C2/V068: EvaluateMultiTurnDeferrableNotices must not duplicate the [WAITING FOR OPPONENT] advisory already emitted by EvaluateAll.");

            // The NOT-yet-confirmed side keeps the genuine lock.
            Assert(MandatoryDecisionService.BattleStateRequiresViewerCommand(battle, 1),
                "C-C2: the side that has not confirmed yet must still owe a confirm command.");
            var defenderView = V065BattleView(1);
            defenderView.Military.ActiveBattles = new List<BattleCompleteState> { battle };
            Assert(MandatoryDecisionService.BattleRequiresViewerCommandNow(defenderView, battle),
                "C-C2: the unconfirmed defender must keep the real battle hard lock.");

            // Both sides confirmed: neither side is command-locked.
            var bothConfirmed = new BattleCompleteState
            {
                BattleGuid = 770042UL, ViewerBattleSlot = 0, BattleState = "Confirmation",
                AttackerEmpireIndex = 0, DefenderEmpireIndex = 1,
                AttackerMainArmyGuid = 501UL, DefenderMainArmyGuid = 9002UL,
                AttackerConfirmationReady = true, DefenderConfirmationReady = true
            };
            var bothView = V065BattleView(0);
            bothView.Military.ActiveBattles = new List<BattleCompleteState> { bothConfirmed };
            Assert(!MandatoryDecisionService.BattleStateRequiresViewerCommand(bothConfirmed, 0) &&
                   !MandatoryDecisionService.BattleStateRequiresViewerCommand(bothConfirmed, 1),
                "C-C2: once both sides confirmed, neither owes another command (the engine resolves).");
            Assert(!MandatoryDecisionService.HasUnresolvedHardEngineLocks(bothView),
                "C-C2: a fully confirmed battle must not hard-lock end_turn.");

            // Source contract: both hard-lock paths use the same localNeedsConfirm truth table.
            string wakeUp = V065Code("src/HumankindArena.CliHost/MandatoryDecisionService.WakeUp.cs");
            Batch2AssertContains(wakeUp, "bool localNeedsConfirm =", "C-C2: the wake-up hard lock must use the localNeedsConfirm truth table");
            Batch2AssertContains(wakeUp, "if (string.Equals(state, Confirmation, StringComparison.OrdinalIgnoreCase))",
                "C-C2: the Confirmation branch must be explicit");
            Batch2AssertContains(wakeUp, "IsViewerWaitingForOpponentConfirmation", "C-C2: the waiting-side notice must share the predicate");
            string service = V065Code("src/HumankindArena.CliHost/MandatoryDecisionService.cs");
            Batch2AssertContains(service, "IsViewerWaitingForOpponentConfirmation(b, selfIdx)",
                "C-C2: EvaluateAll must apply the same already-confirmed release");
            Batch2AssertContains(service, "YourConfirm=`AlreadyConfirmed`",
                "C-C2: the waiting line must state the already-confirmed state");
        });

        Run("272. V067 C-C3: Guard 2/3 give [L2.9] military and diplomacy INDEPENDENT sub-budgets so a huge army roster can never trim the diplomacy tail", () =>
        {
            Assert(PromptBudget.ResolveL29SubBudgets(0) == (PromptBudget.MaxL29RostersChars, PromptBudget.MaxL29DiplomacyChars),
                "C-C3: natural level must keep the legacy 4,600 military / 4,000 diplomacy caps.");
            Assert(PromptBudget.ResolveL29SubBudgets(2) == (2_200, 2_200),
                "C-C3: Guard 2 must split 2,200 military + 2,200 diplomacy (independently capped).");
            Assert(PromptBudget.ResolveL29SubBudgets(3) == (1_200, 1_200),
                "C-C3: Guard 3 must split 1,200 military + 1,200 diplomacy.");
            Assert(PromptBudget.ResolveL29SubBudgets(3).Military > 0 && PromptBudget.ResolveL29SubBudgets(3).Diplomacy > 0,
                "C-C3: neither chunk may be starved to zero at the highest guard level.");

            // Rendering: a worst-case army roster must NOT remove the diplomacy chunk (war support / treaties).
            var view = Batch2BaseView(0);
            view.Military.OwnArmies.Clear();
            for (int i = 0; i < 30; i++)
            {
                var army = V065MakeArmy(8000UL + (ulong)i, 0, 10 + i % 20, 10 + i % 10, unitCount: 3, name: $"Army{i}");
                view.Military.OwnArmies.Add(army);
            }
            view.Military.OwnArmyCount = 30;
            view.Diplomacy.MajorRelations.Clear();
            for (int i = 1; i <= 4; i++)
            {
                var relation = V065MakeRelation(i, atWar: i == 1);
                relation.OtherEmpireName = $"Rival{i}";
                relation.ActiveAgreements = "OpenBorders";
                relation.AvailableActions.Add(new DiplomaticActionOptionDto { Action = "ProposeEndWarTreaty", IsAvailable = true, CanAfford = true });
                view.Diplomacy.MajorRelations.Add(relation);
            }
            string prompt = V065Prompt(view);
            Batch2AssertContains(prompt, "Military Forces", "[L2.9] military chunk must still render");
            Batch2AssertContains(prompt, "WarSupport: **Mine=", "C-C3: the [L2.9] diplomacy chunk must survive a huge military roster");
            Batch2AssertContains(prompt, "Rival4", "C-C3: the treaty/diplomacy intelligence must not be tail-trimmed away");

            string section = V065Code("src/HumankindArena.CliHost/Prompts/Sections/MilitaryAndDiplomacyPromptSection.cs");
            Batch2AssertContains(section, "var (militarySubBudget, diplomacySubBudget) = PromptBudget.ResolveL29SubBudgets(v.Level);",
                "C-C3: the [L2.9] producer must resolve independent sub-budgets from the guard level");
            Batch2AssertContains(section, "CapTextAtLineBoundary(sectionText[..diplomacyStart].TrimEnd(),",
                "C-C3: the military chunk must be capped separately");
            Batch2AssertContains(section, "militarySubBudget,", "C-C3: the military chunk must use its own sub-budget");
            Batch2AssertContains(section, "CapTextAtLineBoundary(sectionText[diplomacyStart..].TrimEnd(),",
                "C-C3: the diplomacy chunk must be capped separately");
            Batch2AssertContains(section, "diplomacySubBudget,", "C-C3: the diplomacy chunk must use its own sub-budget");
            string budget = V065Code("src/HumankindArena.CliHost/Prompts/PromptBudget.cs");
            Batch2AssertContains(budget, "public static (int Military, int Diplomacy) ResolveL29SubBudgets(int level)",
                "C-C3: the shared sub-budget resolver must exist");
            Batch2AssertContains(budget, "level >= 2 ? (MaxL29MilitaryCharsGuardLevel2, MaxL29DiplomacyOnlyCharsGuardLevel2)",
                "C-C3: Guard 2 must apply both independent caps");
        });

        Run("273. V067 C-H1/C-H2/C-H3: zombie-siege pruning is BridgeVersion/SiegeDataSource aware, reinforcement/garrison/tactical battle locks are kept, and the next tenet tier never sticks at Tier 0", () =>
        {
            // (a) C-H1: an L1-backed v0.6.5 passive siege (BattleIndex -1) is REAL and must not be pruned.
            var modernView = Batch2BaseView(0);
            modernView.Meta.BridgeVersion = "0.6.5";
            var realSiege = V065MakeSiege(BattleActionPolicy.ViewerRoleBesieger);
            realSiege.ViewerBattleSlot = -1;
            realSiege.SiegeDataSource = "L1";
            Assert(!EnginePanelInspector.IsBridgeV063ZombieSiege(realSiege, modernView),
                "C-H1: a v0.6.5 L1-backed passive siege must never be deleted as a legacy zombie.");
            var modernMerged = V065MakeSiege(BattleActionPolicy.ViewerRoleBesieger);
            modernMerged.ViewerBattleSlot = -1;
            modernMerged.SiegeDataSource = "Merged";
            Assert(!EnginePanelInspector.IsBridgeV063ZombieSiege(modernMerged, modernView),
                "C-H1: a merged L1-backed row is likewise real.");

            // The legacy v0.6.3 pool-tail signature is still pruned.
            var legacyView = Batch2BaseView(0);
            legacyView.Meta.BridgeVersion = "0.6.3";
            var zombie = V065MakeSiege(BattleActionPolicy.ViewerRoleBesieger, includeNewFields: false);
            zombie.BattleGuid = 770042UL;
            zombie.ViewerBattleSlot = -1;
            zombie.SiegeDataSource = string.Empty;
            Assert(EnginePanelInspector.IsBridgeV063ZombieSiege(zombie, legacyView),
                "C-H1: a pre-v0.6.5 participant row with BattleIndex -1 must still be pruned as the legacy zombie signature.");

            // A visible THIRD-PARTY siege never mounts siege_command for the viewer.
            var thirdView = Batch2BaseView(0);
            thirdView.Meta.BridgeVersion = "0.6.5";
            thirdView.Military.ActiveSieges.Clear();
            thirdView.Settlements[0].ActiveSiege = null;
            var thirdParty = V065MakeSiege(BattleActionPolicy.ViewerRoleThirdPartyVisible);
            thirdParty.BesiegerEmpireIndex = 1;
            thirdParty.DefenderEmpireIndex = 2;
            thirdParty.MainBesiegerEmpireIndex = 1;
            thirdParty.BattleGuid = 0UL;
            thirdParty.ViewerBattleSlot = -1;
            thirdParty.SiegeDataSource = string.Empty;
            thirdView.Military.ActiveSieges.Add(thirdParty);
            Assert(!EnginePanelInspector.IsBridgeV063ZombieSiege(thirdParty, thirdView),
                "C-H1: a visible third-party row is public info, not a zombie.");
            Assert(!ActionAvailabilityEvaluator.EvaluateToolAvailability("siege_command", thirdView).IsAvailable,
                "C-H1: a third-party siege must never mount siege_command for the viewer.");

            // (b) C-H2: a viewer reinforcement/garrison keeps the battle lock even when the main army is gone.
            var reinforcementView = V065BattleView(0);
            reinforcementView.Military.OwnArmies.Clear();
            var battle = new BattleCompleteState
            {
                BattleGuid = 770042UL,
                ViewerBattleSlot = 0,
                BattleState = "Confirmation",
                AttackerEmpireIndex = 0,
                DefenderEmpireIndex = 1,
                AttackerMainArmyGuid = 501UL,
                DefenderMainArmyGuid = 9002UL,
                AttackerConfirmationReady = false,
                BattleUnits = new List<BattleUnitDto>(),
                Reinforcements = new List<BattleReinforcementDto>
                {
                    new() { EmpireIndex = 0, ArmyGuid = 777UL, CanJoin = true }
                }
            };
            reinforcementView.Military.ActiveBattles = new List<BattleCompleteState> { battle };
            Assert(MandatoryDecisionService.ViewerHasKnownSurvivingBattleUnits(reinforcementView, battle),
                "C-H2: a declared viewer reinforcement army means units may still survive.");
            Assert(MandatoryDecisionService.BattleRequiresViewerCommandNow(reinforcementView, battle),
                "C-H2: the reinforcement battle must keep the hard lock (no unsatisfiable-lock misclassification).");

            // Garrison militia: a besieged OWN settlement is a surviving participant even without OwnArmies.
            var garrisonView = Batch2BaseView(0);
            garrisonView.Military.OwnArmies.Clear();
            var garrisonSiege = V065MakeSiege(BattleActionPolicy.ViewerRoleDefender);
            garrisonSiege.BattleGuid = 770099UL;
            garrisonSiege.ViewerBattleSlot = 0;
            garrisonSiege.SiegeDataSource = "Merged";
            garrisonSiege.DefenderEmpireIndex = 0;
            garrisonSiege.BesiegerEmpireIndex = 1;
            garrisonSiege.MainBesiegerEmpireIndex = 1;
            garrisonView.Settlements[0].ActiveSiege = garrisonSiege;
            var garrisonBattle = new BattleCompleteState
            {
                BattleGuid = 770099UL,
                ViewerBattleSlot = 0,
                BattleState = "Confirmation",
                AttackerEmpireIndex = 1,
                DefenderEmpireIndex = 0,
                AttackerMainArmyGuid = 9001UL,
                DefenderMainArmyGuid = 9002UL,
                DefenderConfirmationReady = false,
                BattleTileIndex = garrisonSiege.TileIndex,
                BattleUnits = new List<BattleUnitDto>()
            };
            garrisonView.Military.ActiveBattles = new List<BattleCompleteState> { garrisonBattle };
            Assert(MandatoryDecisionService.ViewerHasKnownSurvivingBattleUnits(garrisonView, garrisonBattle),
                "C-H2: a besieged own settlement always has garrison militia participants.");
            Assert(MandatoryDecisionService.BattleRequiresViewerCommandNow(garrisonView, garrisonBattle),
                "C-H2: the garrison battle must keep the hard lock.");

            // Tactical states after confirmation (Unstack / ContenderRound) now require a command.
            foreach (string tactical in new[] { "Unstack", "UnstackAcknowledge", "ContenderRound", "ContenderRoundAcknowledge" })
            {
                var tacticalBattle = new BattleCompleteState
                {
                    BattleGuid = 770042UL, ViewerBattleSlot = 0, BattleState = tactical,
                    AttackerEmpireIndex = 0, DefenderEmpireIndex = 1,
                    AttackerMainArmyGuid = 501UL, DefenderMainArmyGuid = 9002UL
                };
                Assert(MandatoryDecisionService.BattleStateRequiresViewerCommand(tacticalBattle, 0),
                    $"C-H2: tactical state `{tactical}` still owes the viewer a battle_command(action=\"ai\").");
                var tacticalView = V065BattleView(0);
                tacticalView.Military.ActiveBattles = new List<BattleCompleteState> { tacticalBattle };
                Assert(MandatoryDecisionService.BattleRequiresViewerCommandNow(tacticalView, tacticalBattle),
                    $"C-H2: tactical state `{tactical}` must keep the genuine hard lock.");
            }

            // (c) C-H3: a founded religion whose Tier 0 is already unavailable must surface the NEXT engine tier.
            var religionView = Batch2BaseView(0);
            var religion = religionView.Religion;
            religion.StateReligionIndex = 0;
            religion.KnownReligions = new List<ReligionSummaryDto>
            {
                new() { ReligionIndex = 0, Name = "Faith0", Tier = 0, FollowersCount = 12 }
            };
            religion.Tenets = new List<TenetDto>();
            religion.TenetTiers = new List<TenetTierInfoDto>
            {
                new() { TierIndex = 0, FailureFlags = "TenetTierUnavailable", CanChoose = false, FollowersThreshold = -1, NumberOfRemainingTenets = -1 },
                new() { TierIndex = 1, FailureFlags = "NotEnoughFollowers", CanChoose = false, FollowersThreshold = 25, NumberOfRemainingTenets = 1 }
            };
            string panel = V065Panel(religionView, "religion");
            Batch2AssertContains(panel, "Next Tenet Tier", "C-H3: the religion panel must render the next engine tenet tier");
            Batch2AssertContains(panel, "FollowersThreshold=25",
                "C-H3: the panel must expose the NEXT tier's engine follower threshold (never a stuck Tier 0)");
            Batch2AssertNotContains(panel, "FollowersThreshold=-1", "C-H3: an unavailable Tier 0 must not be presented as the actionable tier");

            string availability = V065Code("src/HumankindArena.CliHost/ActionAvailabilityEvaluator.cs");
            Batch2AssertContains(availability, "var tierInfo = ResolveTenetTierInfo(v.Religion, nextTier);",
                "C-H3: pick_tenet must consume the extracted TenetTierInfo row");
            Batch2AssertContains(availability, "if (tierInfo != null && tierInfo.CanChoose == true)",
                "C-H3: the engine CanChoose flag must win over the hard-coded threshold table");
            int engineTierAt = availability.IndexOf("ResolveTenetTierInfo(v.Religion, nextTier)", StringComparison.Ordinal);
            int legacyThresholdAt = availability.IndexOf("ResolveTenetTierFollowerThreshold(v.Religion, nextTier", StringComparison.Ordinal);
            Assert(engineTierAt >= 0 && legacyThresholdAt > engineTierAt,
                "C-H3: the legacy follower-threshold table must only be the fallback after the engine DTO.");
        });

        Run("274. V067 C-H4/C-H7/C-H8: foreign EWC progress stays unknown, TopPolluter is masked for unmet empires, and all five map tools pass through the l10n/sentinel sanitizer", () =>
        {
            // (a) C-H4: foreign EWC progress is FoW-private — never render an invested/cost pair.
            var wonderView = Batch2BaseView(0);
            wonderView.WondersAndProjects.EmpireWideConstructions.Clear();
            wonderView.WondersAndProjects.EmpireWideConstructions.Add(new EmpireWideConstructionDto
            {
                DefinitionName = "Extension_ArtificialWonder_Era3_AngkorWat",
                LocalizedName = "Angkor Wat",
                ParticipationDefinitionName = "Participation_AngkorWat",
                EmpireIndex = 1,
                TileIndex = 15 * 76 + 22,
                Cost = 1_000f,
                InvestedResource = 500f,
                Invested = 500f,
                ProgressPercent = 50,
                Status = "InProgress"
            });
            string wondersPanel = V065Panel(wonderView, "wonders");
            Batch2AssertContains(wondersPanel, "Progress=Unknown (foreign row, FoW)",
                "C-H4: a foreign shared construction may expose owner/status/tile only, never progress numbers");
            Batch2AssertNotContains(wondersPanel, "`500/1,000`",
                "C-H4: the legacy invested/cost leak must be gone for foreign rows");

            // Own EWC row: the canonical engine Invested amount is allowed. With no city participant row the
            // panel must fall back to the engine Invested/Cost pair (never fabricate a 0/Cost reading).
            var ownWonders = Batch2BaseView(0);
            ownWonders.Settlements.Clear();
            ownWonders.WondersAndProjects.EmpireWideConstructions.Clear();
            ownWonders.WondersAndProjects.EmpireWideConstructions.Add(new EmpireWideConstructionDto
            {
                DefinitionName = "Extension_ArtificialWonder_Era3_AngkorWat",
                LocalizedName = "Angkor Wat",
                ParticipationDefinitionName = "Participation_AngkorWat",
                EmpireIndex = 0,
                TileIndex = 15 * 76 + 22,
                Cost = 1_000f,
                Invested = 500f,
                Status = "InProgress"
            });
            string ownWondersPanel = V065Panel(ownWonders, "wonders");
            Batch2AssertContains(ownWondersPanel, "Active Shared / Wonder Constructions",
                "C-H4: the active-construction section must render the viewer's own row");
            Batch2AssertContains(ownWondersPanel, "ActiveAt[0]=NONE",
                "C-H4: an OWN row must use the own-empire progress branch (participant scan), never the foreign FoW label");
            Batch2AssertNotContains(ownWondersPanel, "Progress=Unknown (foreign row, FoW)",
                "C-H4: the own row must not be labelled as a foreign FoW row");

            // (b) C-H7: TopPolluter of an unmet empire is masked exactly like the participant rows.
            var economyView = Batch2BaseView(0);
            economyView.Economy.PollutionEnabled = true;
            economyView.Economy.EmpirePollutionNet = 5f;
            economyView.Economy.GlobalPollutionStock = 10f;
            economyView.Economy.GlobalPollutionNet = 2f;
            economyView.Economy.TopPolluterEmpireIndex = 3;
            economyView.Diplomacy.MajorRelations.Clear();
            string economyPanel = V065Panel(economyView, "economy");
            Batch2AssertContains(economyPanel, "TopPolluter=`Unknown Empire`",
                "C-H7: an unmet top polluter must be masked as Unknown Empire (no identity reverse-engineering)");
            Batch2AssertNotContains(economyPanel, "TopPolluter=`E3`", "C-H7: the raw unmet empire index must never leak as TopPolluter.");

            // (c) C-H8: every one of the five map tools returns through the shared sanitizer.
            string handler = V065Code("src/HumankindArena.Orchestrator/Tools/InspectionAndMetaToolHandler.cs");
            string page = V065Code("src/HumankindArena.Orchestrator/Tools/InspectionAndMetaToolHandler.Map.cs");
            Batch2AssertContains(handler, "return ReadMapPage(view,", "C-H8: map selections must use the shared player page reader");
            foreach (string lens in new[]{"ExecuteMapAtlas", "ExecuteMapHex", "ExecuteMapPins"})
                Batch2AssertContains(page, "LiveMapDatabase."+lens+"(", $"C-H8: {lens} must use the sanitized reader");
            int cleaned = page.IndexOf("string safe = SanitizeWithWarning(raw)", StringComparison.Ordinal);
            Assert(cleaned >= 0 && page.IndexOf("PanelPages.TryRead(safe,", StringComparison.Ordinal) > cleaned,
                "C-H8: each page must be taken from the same complete, already sanitized map text.");
            Batch2AssertContains(handler, "SanitizeWithWarning(cityRaw)", "C-H8: map_city must be sanitized");
            Batch2AssertContains(handler, "SanitizeWithWarning(LiveMapDatabase.FormatRoutePreview", "C-H8: map_route must be sanitized");
        });

        Run("275. V067 C-M1/M2/M3/M4/M6b/M7/M8/M9/M10: render + availability + wake-up gaps closed (Domain/Atk, ResearchCost, culture version parity, siege engines 0, 0-site claim gate, Expansionist army, freed gifts, forced surrender roles, shown/total header)", () =>
        {
            // (a) C-M1: the military panel foreign rows mirror the [L2.9] Domain / attack-preflight vocabulary.
            var militaryView = Batch2BaseView(0);
            militaryView.Military.VisibleForeignArmies.Clear();
            V065AddForeignArmy(militaryView, 7001UL, 1, 22, 15, domain: "Land", atWar: true);
            string militaryPanel = V065Panel(militaryView, "military");
            Batch2AssertContains(militaryPanel, "Domain=`Land`", "C-M1: the military panel must print the engine Domain for visible foreign armies");
            Batch2AssertContains(militaryPanel, "Atk=", "C-M1: the military panel must print the attack-preflight legality tag");

            // (b) C-M2: the research panel uses the real engine ResearchCost when present (never the stale Cost).
            var techView = Batch2BaseView(0);
            techView.Technology.AllTechnologies.Clear();
            techView.Technology.AllTechnologies.Add(new TechnologyNodeDto
            {
                DefinitionName = "Technology_Era1_Calendar", LocalizedName = "Calendar",
                State = "LockedByEra", EraIndex = 1, Cost = 999f, ResearchCost = 123f, InvestedScience = 0f
            });
            string researchPanel = V065Panel(techView, "research");
            Batch2AssertContains(researchPanel, "Cost=`123`", "C-M2: the research panel must render the engine ResearchCost (123)");
            Batch2AssertNotContains(researchPanel, "Cost=`999`", "C-M2: the stale legacy Cost must not override the engine ResearchCost");
            var quote = techView.Technology.AllTechnologies.Single();
            quote.ResearchCostExact = 0m;
            Batch2AssertContains(V065Panel(techView, "research"), "Cost=`0`", "C-M2: observed zero research cost must override the fallback");
            quote.ResearchCostExact = null;
            quote.ResearchCost = null;
            Batch2AssertContains(V065Panel(techView, "research"), "Cost=`999`", "C-M2: use the base cost only when no UI reading exists");

            // (c) C-M3: culture_transition hard lock and palette are gated by the SAME BridgeVersion >= v0.6.3 gate.
            var legacyView = Batch2BaseView(0);
            legacyView.Meta.BridgeVersion = "0.6.2";
            legacyView.EraAndCulture.NextFactionChoice = new NextFactionChoiceDto
            {
                NextFactionName = "Civilization_Era2_Test", NextFactionDisplayName = "Test Culture",
                IsChosen = true, IsConfirmed = false, CanConfirm = true, CanCancel = true
            };
            legacyView.EraAndCulture.HasChosenNextFaction = true;
            legacyView.EraAndCulture.IsNextFactionConfirmed = false;
            Assert(ActionAvailabilityEvaluator.HasPendingUnconfirmedCultureChoice(legacyView),
                "C-M3: the fixture must be a genuine pending-unconfirmed culture choice.");
            var legacyAvailability = ActionAvailabilityEvaluator.EvaluateToolAvailability("culture_transition", legacyView);
            Assert(!legacyAvailability.IsAvailable && legacyAvailability.Reason.Contains("RequiresBridgeV063", StringComparison.Ordinal),
                $"C-M3: culture_transition must be pruned on a pre-v0.6.3 Bridge (got {legacyAvailability.Reason}).");
            Assert(MandatoryDecisionService.TryBuildCultureConfirmationItem(legacyView) == null,
                "C-M3: the hard lock must be pruned with the very same version gate (no unsatisfiable lock).");
            Assert(MandatoryDecisionService.EvaluateAll(legacyView).All(i => i.Category != MandatoryDecisionService.CultureConfirmationCategory),
                "C-M3: EvaluateAll must not emit the culture hard lock on an old Bridge.");
            Assert(!MandatoryDecisionService.EvaluateSameTurnWakeUpItems(legacyView)
                    .Any(i => i.Category == MandatoryDecisionService.CultureConfirmationCategory),
                "C-M3: an old Bridge cannot service a culture confirmation wake-up.");

            var modernView = Batch2BaseView(0);
            modernView.Meta.BridgeVersion = "0.6.3";
            modernView.EraAndCulture.NextFactionChoice = legacyView.EraAndCulture.NextFactionChoice;
            modernView.EraAndCulture.HasChosenNextFaction = true;
            modernView.EraAndCulture.IsNextFactionConfirmed = false;
            var modernAvailability = ActionAvailabilityEvaluator.EvaluateToolAvailability("culture_transition", modernView);
            Assert(modernAvailability.IsAvailable && modernAvailability.Reason.StartsWith("PendingCultureConfirmation", StringComparison.Ordinal),
                $"C-M3: on v0.6.3+ the culture_transition tool must mount (got {modernAvailability.Reason}).");
            Assert(MandatoryDecisionService.TryBuildCultureConfirmationItem(modernView) != null,
                "C-M3: on v0.6.3+ the pending culture choice must produce the hard-lock item.");
            Assert(MandatoryDecisionService.HasUnresolvedHardEngineLocks(modernView),
                "C-M3: on v0.6.3+ the pending culture choice must hard-lock end_turn.");

            // (d) C-M4: a fresh 0-engine siege renders as a real 0 (never hidden / Unknown).
            var siege = V065MakeSiege(BattleActionPolicy.ViewerRoleBesieger);
            siege.SiegeEnginesCount = 0;
            var siegeView = V065SiegeView(siege);
            string siegePanel = V065Panel(siegeView, "military");
            Batch2AssertContains(siegePanel, "SiegeEngines=`0`", "C-M4: a fresh 0-engine siege must render an explicit 0 (meaningful value)");
            string siegePrompt = V065Prompt(siegeView);
            Batch2AssertContains(siegePrompt, "SiegeEngines=`0`", "C-M4: [L2.9]/[L2.1] siege telemetry must not hide the 0-engine fact");

            // (e) C-M6b: a claimable wonder whose engine pre-check proves 0 sites must be blocked BEFORE any mount shortcut.
            var claimView = Batch2BaseView(0);
            claimView.WondersAndProjects.ArtificialWonders.Clear();
            claimView.WondersAndProjects.ArtificialWonders.Add(V065MakeWonder("Extension_ArtificialWonder_Era3_Colosseum", claimableNow: true, sitesKnown: true, siteCount: 0, cityCount: 0));
            var claimAvailability = ActionAvailabilityEvaluator.EvaluateToolAvailability("claim_wonder", claimView);
            Assert(!claimAvailability.IsAvailable && claimAvailability.Reason.Contains("NoClaimableWonderWithValidPlacementSite", StringComparison.Ordinal),
                $"C-M6b: a known 0-site claimable wonder must not mount claim_wonder (got {claimAvailability.Reason}).");

            // (f) C-M7: Expansionist annex needs a qualifying unlocked LAND army (0 armies must block, not stay mounted).
            var affinityView = Batch2BaseView(0);
            affinityView.EraAndCulture.CurrentEraIndex = 2;
            affinityView.EraAndCulture.AffinityOrientation = "Expansionist";
            affinityView.EraAndCulture.AffinityStatus = new Dictionary<string, string>();
            affinityView.Military.OwnArmies.Clear();
            var noArmy = ActionAvailabilityEvaluator.EvaluateToolAvailability("use_affinity", affinityView);
            Assert(!noArmy.IsAvailable && noArmy.Reason.Contains("NoEligibleAffinityArmyTarget", StringComparison.Ordinal),
                $"C-M7: an annex with no qualifying land army must prune use_affinity (got {noArmy.Reason}).");
            affinityView.Military.OwnArmies.Add(V065MakeArmy(501UL, 0, 21, 15, name: "AnnexArmy"));
            Assert(!ActionAvailabilityEvaluator.EvaluateToolAvailability("use_affinity", affinityView).IsAvailable,
                "An unknown lock state must not authorize annexation.");
            affinityView.Military.OwnArmies[0].IsLocked = false;
            var withArmy = ActionAvailabilityEvaluator.EvaluateToolAvailability("use_affinity", affinityView);
            Assert(!withArmy.Reason.Contains("NoEligibleAffinityArmyTarget", StringComparison.Ordinal),
                "C-M7: a ready unlocked land army must satisfy the Expansionist annex gate.");

            // (g) C-M8: freed PoolAllocator gift slots (-2) never keep the diplomacy tool mounted.
            var giftView = Batch2BaseView(0);
            giftView.Diplomacy.MajorRelations.Clear();
            giftView.Diplomacy.MajorRelations.Add(V065MakeRelation(1, atWar: false));
            giftView.Diplomacy.PendingGifts.Clear();
            giftView.Diplomacy.PendingGifts.Add(new GiftPropositionDto
            {
                GiftPropositionIndex = -2,
                Status = "Proposed",
                InitiatorEmpireIndex = 1,
                OtherEmpireIndex = 0,
                IsInitiator = false
            });
            Assert(!ActionAvailabilityEvaluator.IsActionablePendingGift(giftView, giftView.Diplomacy.PendingGifts[0]),
                "C-M8: a freed gift pool slot (-2) is not actionable.");
            Assert(!ActionAvailabilityEvaluator.EvaluateToolAvailability("diplomacy", giftView).IsAvailable,
                "C-M8: a freed gift slot must not keep the diplomacy tool mounted.");
            giftView.Diplomacy.PendingGifts[0].GiftPropositionIndex = 0;
            Assert(ActionAvailabilityEvaluator.IsActionablePendingGift(giftView, giftView.Diplomacy.PendingGifts[0]),
                "C-M8: a live allocated gift from a living counterparty stays actionable.");
            Assert(ActionAvailabilityEvaluator.EvaluateToolAvailability("diplomacy", giftView).IsAvailable,
                "C-M8: the live gift must keep diplomacy mounted.");

            // (h) C-M9: on the current Bridge, proposed forced terms require the receiving player only.
            var winnerView = Batch2BaseView(0);
            winnerView.Diplomacy.SurrenderPropositions.Clear();
            winnerView.Diplomacy.SurrenderPropositions.Add(new SurrenderPropositionDto
            {
                PoolAllocationIndex = 0, Status = "Proposed", IsForced = true,
                WinnerEmpireIndex = 0, LoserEmpireIndex = 1, EmpireToFill = -1
            });
            winnerView.Meta.BridgeVersion = "0.6.17";
            Assert(!MandatoryDecisionService.EvaluateSameTurnWakeUpItems(winnerView).Any(x=>x.Category=="ForcedSurrender"),
                "C-M9: the winner cannot force proposed terms a second time.");

            var loserView = Batch2BaseView(0);
            loserView.Diplomacy.SurrenderPropositions.Clear();
            loserView.Diplomacy.SurrenderPropositions.Add(new SurrenderPropositionDto
            {
                PoolAllocationIndex = 0, Status = "Proposed", IsForced = true,
                WinnerEmpireIndex = 1, LoserEmpireIndex = 0, EmpireToFill = -1
            });
            loserView.Meta.BridgeVersion = "0.6.17";
            Assert(MandatoryDecisionService.EvaluateSameTurnWakeUpItems(loserView)
                .Any(x=>x.Category=="ForcedSurrender" && x.ShortPromptLine.Contains("accept") && x.ShortPromptLine.Contains("refuse")),
                "C-M9: the receiving player must see the choice of response.");

            // (i) C-M10: the military header prints SHOWN/TOTAL for the own order of battle.
            var headerView = Batch2BaseView(0);
            headerView.Military.OwnArmies.Clear();
            headerView.Military.OwnArmies.Add(V065MakeArmy(501UL, 0, 21, 15, name: "OwnArmy501"));
            headerView.Military.OwnArmyCount = 1;
            headerView.Military.OwnArmiesTotalCount = 30;
            string headerPrompt = V065Prompt(headerView);
            Batch2AssertContains(headerPrompt, "OwnArmies=`1/30`",
                "C-M10: the military header must print rendered/total (shown-then-total), never total/shown");
            Batch2AssertNotContains(headerPrompt, "OwnArmies=`30/1`", "C-M10: the inverted numerator/denominator wording must be gone.");
        });

        Run("276. V067 Suite Hygiene: new files stay <=1,000 lines, test numbers #257-#276 are unique/complete, the 256 baseline is intact, RunAll is wired, and the static tool surface is unchanged", () =>
        {
            string testsDir = Path.Combine(V065RepoRoot, "src", "HumankindArena.Orchestrator", "Tests");
            foreach (string file in new[] { "V067BridgeContractTests.cs", "V067OrchestratorContractTests.cs", "V067CliHardlockTests.cs" })
            {
                string path = Path.Combine(testsDir, file);
                Assert(File.Exists(path), $"the v0.6.7 test file must exist: {file}");
                int lines = File.ReadAllLines(path).Length;
                Assert(lines <= 1000, $"{file} must stay <=1,000 lines (got {lines}).");
            }
            var oversized = Directory.GetFiles(Path.Combine(V065RepoRoot, "src"), "*.cs", SearchOption.AllDirectories)
                .Where(p => !p.Contains("\\bin\\", StringComparison.OrdinalIgnoreCase) &&
                            !p.Contains("\\obj\\", StringComparison.OrdinalIgnoreCase))
                .Select(p => (Path: p, Lines: File.ReadAllLines(p).Length))
                .Where(x => x.Lines > 1000)
                .ToList();
            Assert(oversized.Count == 0,
                "every source file must stay <=1,000 lines. Oversized: " +
                string.Join(", ", oversized.Select(x => $"{Path.GetFileName(x.Path)}({x.Lines})")));

            var numberToFile = new Dictionary<int, string>();
            var duplicates = new List<string>();
            var regex = new Regex("Run\\(\"(\\d+)\\.", RegexOptions.Compiled);
            foreach (string file in Directory.GetFiles(testsDir, "*.cs", SearchOption.AllDirectories))
            {
                if (file.Contains("\\bin\\", StringComparison.OrdinalIgnoreCase) ||
                    file.Contains("\\obj\\", StringComparison.OrdinalIgnoreCase)) continue;
                foreach (Match match in regex.Matches(File.ReadAllText(file)))
                {
                    int number = int.Parse(match.Groups[1].Value);
                    if (numberToFile.TryGetValue(number, out string? existing))
                    {
                        duplicates.Add($"#{number} in {Path.GetFileName(file)} and {Path.GetFileName(existing)}");
                        continue;
                    }
                    numberToFile[number] = file;
                }
            }
            Assert(duplicates.Count == 0, "test numbers must stay unique across the suite: " + string.Join("; ", duplicates));
            for (int number = 257; number <= 276; number++)
                Assert(numberToFile.ContainsKey(number), $"the v0.6.7 suite must register test #{number}.");
            for (int number = 1; number <= 256; number++)
                Assert(numberToFile.ContainsKey(number), $"the frozen 1..256 baseline lost test #{number}.");
            Assert(numberToFile.Keys.Max() >= 276, $"the suite must cover at least through #276 (highest={numberToFile.Keys.Max()}).");

            string runAll = File.ReadAllText(Path.Combine(testsDir, "ArchitectureUnitTests.cs"));
            foreach (string runner in new[] { "RunV067BridgeContractTests(Run)", "RunV067OrchestratorContractTests(Run)", "RunV067CliHardlockTests(Run)" })
                Assert(runAll.Contains(runner, StringComparison.Ordinal),
                    $"ArchitectureUnitTests.RunAll must invoke `{runner}` (new tests must never become dead code).");
            Assert(runAll.Contains("=== UNIT TEST SUMMARY:", StringComparison.Ordinal),
                "RunAll must keep printing the aggregate UNIT TEST SUMMARY line consumed by the verification script.");

            // Check the current static tool wire surface (54 tools, 12 fixed Zone A).
            Assert(TurnToolCatalog.AllSpecs.Count == 54, $"the static tool catalog must stay at 54 tools (got {TurnToolCatalog.AllSpecs.Count}).");
            int fixedZoneACount = TurnToolCatalog.AllSpecs.Values.Count(s => s.IsFixedPanelTool);
            Assert(fixedZoneACount == 12, $"exactly 12 fixed Zone A tools must stay mounted (got {fixedZoneACount}).");

            // Manual 00 stays frozen; no manual line may blow the line budget.
            string manualsDir = Path.Combine(V065RepoRoot, "manuals");
            string charter = File.ReadAllText(Path.Combine(manualsDir, "00_core_rules_charter.md"));
            Assert(charter.Length is > 0 and <= 15_589, $"manual 00 must stay within 15,589 chars (got {charter.Length}).");
            foreach (string manual in Directory.GetFiles(manualsDir, "*.md"))
            {
                int maxLine = File.ReadAllLines(manual).Select(l => l.Length).DefaultIfEmpty(0).Max();
                Assert(maxLine <= 900, $"manual {Path.GetFileName(manual)} has an oversized line ({maxLine} > 900).");
            }
        });
    }
}
