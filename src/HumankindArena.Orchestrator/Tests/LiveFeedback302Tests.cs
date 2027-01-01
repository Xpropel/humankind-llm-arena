using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

internal static class LiveFeedback302Tests
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static EmpireCompleteHumanView BuildBaseView() => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            EmpireIndex = 1,
            EmpireGuid = 9101UL,
            Turn = 67,
            SandboxFrame = 210,
            BridgeVersion = "0.6.20",
            GameId = "g-302",
            LoadId = "l-302",
            IsAlive = true,
            WorldWidth = 20,
            WorldHeight = 12,
            SeatObservationSequence = 42,
            CapturedAtUtc = DateTimeOffset.UnixEpoch.AddMinutes(30),
            EndGame = new()
            {
                ActiveDefinitionName = "EndGameDefinition_LastHumanStanding",
                Conditions = new List<EndGameConditionDto>
                {
                    new() { TypeName = "EmpireEliminated", DefinitionName = "EndGameCondition_EmpireEliminated", IsEnabled = true },
                    new() { TypeName = "Pollution", DefinitionName = "EndGameCondition_Pollution", IsEnabled = true },
                    new() { TypeName = "AllEmpireVassalized", DefinitionName = "EndGameCondition_AllEmpireVassalized", IsEnabled = true }
                }
            }
        },
        Economy = new EconomyAndResourcesState
        {
            MoneyStock = 2400f,
            MoneyStockExact = 2400m,
            MoneyStockRaw = 2400000,
            FixedPointScale = 1000,
            PollutionEnabled = false
        },
        LateSocietyEconomy = new LateSocietyEconomyTelemetryDto
        {
            ViewerEmpireIndex = 1,
            Turn = 67,
            SandboxFrame = 210,
            ClimateAndTimeline = new ClimateAndTimelineDto
            {
                IsPollutionDisabled = true,
                AtmospherePollutionLevel = 1,
                AtmospherePollutionLevelName = "Low",
                AtmospherePollutionTiers = new List<AtmospherePollutionTierDto>
                {
                    new() { Level = 0, LevelName = "None", ThresholdExact = 0m },
                    new() { Level = 1, LevelName = "Low", ThresholdExact = 1000m }
                }
            }
        }
    };

    public static void Register(Action<string, Action> run)
    {
        run("R302 1 BattleRoster explains ContenderRoundAcknowledge handover and attacker-first order while preserving ContenderRound line", () =>
        {
            var view = BuildBaseView();
            var battle = new BattleCompleteState
            {
                BattleGuid = 8480UL,
                BattleState = "ContenderRoundAcknowledge",
                AttackerEmpireIndex = 0,
                DefenderEmpireIndex = 1,
                EmpirePlayingIndex = 0,
                CurrentRound = 0,
                MaximumRoundCount = 3,
                ViewerTurn = new()
                {
                    EmpireIndex = 1,
                    PlayerControlEnabled = true,
                    BattleState = "ContenderRoundAcknowledge",
                    ViewerRole = "Defender",
                    ForceAIControl = false,
                    OwnContenderVerified = true
                },
                Report = new()
                {
                    Available = true,
                    RoundCount = 0,
                    SimulationBattleState = "ContenderRoundAcknowledge",
                    AttackerEmpireIndex = 0,
                    DefenderEmpireIndex = 1,
                    Units =
                    {
                        new() { BattleUnitGuid = 901UL, UnitGuid = 501UL, EmpireIndex = 1, IsVisibleToViewer = true, IsDead = false, BattleUnitState = "Deployed", DefinitionName = "Unit_Era5_LineInfantry", TileIndex = 44, Column = 4, Row = 2 },
                        new() { BattleUnitGuid = 902UL, UnitGuid = 502UL, EmpireIndex = 1, IsVisibleToViewer = true, IsDead = true, BattleUnitState = "Dead", DefinitionName = "Unit_Era5_LineInfantry", TileIndex = 45, Column = 5, Row = 2 }
                    }
                }
            };
            view.Military.ActiveBattles.Add(battle);

            string ackRoster = EnginePanelInspector.InspectReplyMilitary(view, "battle:8480:roster", true);
            Check(ackRoster.Contains("Attacker acts first each round", StringComparison.Ordinal) &&
                  ackRoster.Contains("ContenderRoundAcknowledge is the automatic transition", StringComparison.Ordinal) &&
                  ackRoster.Contains("no acknowledge command is needed", StringComparison.Ordinal) &&
                  !ackRoster.Contains("No current unit input for this seat. Wait for your own phase before using :unit or tactical orders.", StringComparison.Ordinal),
                $"ContenderRoundAcknowledge roster must explain round handover without colliding with ContenderRound text:\n{ackRoster}");

            battle.BattleState = "ContenderRound";
            battle.ViewerTurn.BattleState = "ContenderRound";
            battle.Report.SimulationBattleState = "ContenderRound";
            string waitRoster = EnginePanelInspector.InspectReplyMilitary(view, "battle:8480:roster", true);
            Check(waitRoster.Contains("No current unit input for this seat. Wait for your own phase before using :unit or tactical orders.", StringComparison.Ordinal) &&
                  !waitRoster.Contains("ContenderRoundAcknowledge is the automatic transition", StringComparison.Ordinal),
                $"ContenderRound opponent phase must keep the exact existing wait text:\n{waitRoster}");
        });

        run("R302 2 Battle targets and cell panel explain adjacent-arena-hex sight rule when pair forecast is withheld", () =>
        {
            var view = BuildBaseView();
            view.Map.HexTilesIncluded = true; view.Map.TotalWorldTiles = 240; view.Map.ExploredTileCount = 2; view.Map.VisibleTileCount = 2;
            view.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = 44, Column = 4, Row = 2, VisibilityState = "LiveVisible" });
            view.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = 45, Column = 5, Row = 2, VisibilityState = "LiveVisible" });
            var battle = new BattleCompleteState
            {
                BattleGuid = 8481UL,
                BattleState = "ContenderRound",
                IsAmbush = false,
                AttackerEmpireIndex = 1,
                DefenderEmpireIndex = 2,
                EmpirePlayingIndex = 1,
                CurrentRound = 1,
                MaximumRoundCount = 3,
                ViewerTurn = new()
                {
                    EmpireIndex = 1,
                    PlayerControlEnabled = true,
                    BattleState = "ContenderRound",
                    ViewerRole = "Attacker",
                    OwnGroupRole = "Attacker",
                    ForceAIControl = false,
                    OwnContenderVerified = true,
                    CurrentTurn = 0,
                    VisibleArenaTiles = new List<int> { 44, 45 }
                },
                BattleUnits =
                {
                    new() { EmpireIndex = 1, OwnBattleUnitGuid = 911UL, TileIndex = 44, Column = 4, Row = 2, IsVisibleToViewer = true },
                    new() { EmpireIndex = 2, TileIndex = 45, Column = 5, Row = 2, IsVisibleToViewer = true }
                },
                Report = new()
                {
                    Available = true,
                    RoundCount = 1,
                    SimulationBattleState = "ContenderRound",
                    AttackerEmpireIndex = 1,
                    DefenderEmpireIndex = 2,
                    Units =
                    {
                        new()
                        {
                            BattleUnitGuid = 911UL, UnitGuid = 511UL, EmpireIndex = 1, IsVisibleToViewer = true, IsDead = false,
                            BattleUnitState = "Deployed", TileIndex = 44, Column = 4, Row = 2, DefinitionName = "Unit_Era5_LineInfantry",
                            CanAttack = true, CanMove = true, HealthRatio = 1f,
                            ViewerTurn = new() { IsDeployedAndIdle = true, IsTurnFinished = false }
                        },
                        new()
                        {
                            BattleUnitGuid = 0UL, UnitGuid = 0UL, EmpireIndex = 2, IsVisibleToViewer = true, IsDead = false,
                            BattleUnitState = "Deployed", TileIndex = 45, Column = 5, Row = 2, DefinitionName = "Unit_Era5_LineInfantry",
                            HealthRatio = 1f
                        }
                    }
                }
            };
            view.Military.ActiveBattles.Add(battle);

            Task<BattleCellResult?> FakeInspect(BattleCellRequest q, CancellationToken _) => Task.FromResult<BattleCellResult?>(
                new BattleCellResult { Selection = q, Action = "attack_unit", Succeeded = true, SandboxFrame = 210 });

            var targets = LiveBattleChoices.ReadAsync(view, 1, 67, new[] { "battle", "8481", "unit", "911", "targets" }, "1", FakeInspect, default)
                .GetAwaiter().GetResult();
            Check(targets.Succeeded &&
                  targets.Feedback.Contains(" | no pair estimate", StringComparison.Ordinal) &&
                  targets.Feedback.Contains("adjacent arena hex around the attack origin or target outside live battle sight", StringComparison.Ordinal),
                $"targets panel must explain adjacent-arena-hex sight rule when no pair estimate is shown:\n{targets.Feedback}");

            var cell = LiveBattleCellPanel.ReadAsync(view, 1, 67, "battle:8481:unit:911:5:2", null, FakeInspect, default)
                .GetAwaiter().GetResult();
            Check(cell.Succeeded &&
                  cell.Feedback.Contains("Pair-specific damage unavailable. The cursor only confirms the selected action.", StringComparison.Ordinal) &&
                  cell.Feedback.Contains("live battle sight on all adjacent arena hexes around the attack origin and target", StringComparison.Ordinal),
                $"cell panel must keep existing prefix and add adjacent-arena-hex sight explanation:\n{cell.Feedback}");
        });

        run("R302 3 Rules speed_endgame and Batch2 EndGame panel reconcile GameOption overrides while keeping preset switches verbatim", () =>
        {
            var view = BuildBaseView();
            var rules = new MatchRulesSnapshotDto
            {
                GameId = "g-302",
                LoadId = "l-302",
                ExtractedTurn = 67,
                SandboxFrame = 210,
                DatabaseRevision = 1,
                EndGame = new EndGameRulesDto
                {
                    DefinitionName = "EndGameDefinition_LastHumanStanding",
                    IsEndless = false,
                    Conditions = new List<EndGameConditionRuleDto>
                    {
                        new() { TypeName = "EmpireEliminated", DefinitionName = "EndGameCondition_EmpireEliminated", IsEnabled = true },
                        new() { TypeName = "Pollution", DefinitionName = "EndGameCondition_Pollution", IsEnabled = true },
                        new() { TypeName = "AllEmpireVassalized", DefinitionName = "EndGameCondition_AllEmpireVassalized", IsEnabled = true }
                    }
                },
                PollutionAndClimate = new PollutionAndClimateRulesDto { IsPollutionDisabled = true },
                DiplomacyAndWarScore = new DiplomacyAndWarScoreRulesDto { IsVassalizationDisabled = true },
                VisibleSessionOptions = new Dictionary<string, string>
                {
                    ["GameOption_PollutionEnabled"] = "False",
                    ["GameOption_VassalizationEnabled"] = "False"
                }
            };

            string speedPanel = CurrentRulesPanel.Format(view, rules, null, "speed_endgame");
            Check(speedPanel.Contains("- ActivationSwitches: enabled=[EmpireEliminated, Pollution, AllEmpireVassalized] | disabled=[none]", StringComparison.Ordinal) &&
                  speedPanel.Contains("- EffectiveMatchEndTriggers: active=[EmpireEliminated] | sessionOverridden=[Pollution (GameOption_PollutionEnabled=False), AllEmpireVassalized (GameOption_VassalizationEnabled=False)]", StringComparison.Ordinal) &&
                  speedPanel.Contains("overridden inactive by GameOption_VassalizationEnabled=False", StringComparison.Ordinal) &&
                  speedPanel.Contains("- GameOption_VassalizationEnabled = False [vassalization disabled in this session", StringComparison.Ordinal) &&
                  speedPanel.Contains("- GameOption_PollutionEnabled = False [disables Pollution EndGame trigger", StringComparison.Ordinal),
                $"speed_endgame must keep ActivationSwitches verbatim and emit EffectiveMatchEndTriggers + GameOption notes:\n{speedPanel}");

            string endGamePanel = EnginePanelInspector.FormatEndGameStatusLine(view);
            Check(endGamePanel.Contains("Definition=`EndGameDefinition_LastHumanStanding` (ruleset preset container; active match-end triggers: enabled=[EmpireEliminated, Pollution, AllEmpireVassalized])", StringComparison.Ordinal) &&
                  endGamePanel.Contains("- **Effective Session Overrides**: `Pollution` end-game trigger is overridden inactive", StringComparison.Ordinal),
                $"EndGame panel must preserve Definition line verbatim and append Effective Session Overrides:\n{endGamePanel}");
        });

        run("R302 4 BuyoutLedger keeps [map x,y required] per row and adds compact map_city guidance for direct district buyouts", () =>
        {
            var view = BuildBaseView();
            var city = new SettlementCompleteState
            {
                SettlementGuid = 2398UL,
                Name = "San Lorenzo",
                Status = "City",
                IsAbleToProduce = true,
                Population = 14,
                AvailableConstructions = new List<AvailableConstructionDto>
                {
                    new()
                    {
                        DefinitionName = "Extension_Base_Science",
                        LocalizedName = "Research Quarter",
                        Category = "ExtensionDistrict",
                        IsAvailable = true,
                        IsPositionable = true,
                        ProductionCost = 400f,
                        ProductionCostExact = 400m,
                        CanBeBoughtOutWithMoney = true,
                        BuyoutMoneyExact = 900m,
                        OrderMoneyBuyoutExact = 900m,
                        CanAffordMoneyBuyout = true
                    }
                }
            };
            view.Settlements.Add(city);

            string buyoutPanel = BuyoutLedger.Render(view, view.Settlements);
            Check(buyoutPanel.Contains("| [map x,y required]", StringComparison.Ordinal) &&
                  buyoutPanel.Contains("map_city(cityId=\"2398\", previewItem=\"<definitionName>\", compact=true, freeOnly=true)", StringComparison.Ordinal),
                $"BuyoutLedger must keep [map x,y required] and surface map_city compact freeOnly hint:\n{buyoutPanel}");

            string singleItem = BuyoutLedger.Selected(view, "2398:buyout:item:Extension_Base_Science") ?? string.Empty;
            Check(singleItem.Contains("| [map x,y required]", StringComparison.Ordinal) &&
                  !singleItem.Contains("previewItem=\"<definitionName>\"", StringComparison.Ordinal),
                $"Single-item buyout selector must remain concise without list-level boilerplate:\n{singleItem}");
        });

        run("R302 5 FramedOrder frames Money buyout_available_construction with pre-read alert and rejects mismatched currency or tile", () =>
        {
            var before = BuildBaseView();
            before.Meta.SandboxFrame = 1129;
            before.Meta.SeatObservationSequence = 150;
            before.Meta.CapturedAtUtc = DateTimeOffset.UnixEpoch.AddMinutes(40);
            var after = BuildBaseView();
            after.Meta.SandboxFrame = 1132;
            after.Meta.SeatObservationSequence = 151;
            after.Meta.CapturedAtUtc = DateTimeOffset.UnixEpoch.AddMinutes(41);

            string leadAlert = "- **Updated this turn** Money=3995.468\n- Buyout estimates F1129, each from 3995.468 Money | cityId=2942 constructionId=1474 cost 1557, 2438.468 left";
            string vm = "Native completion confirmed for Infrastructure_PublicOrder_Family04_01 in settlement 2942 using Money.";
            string tailAlert = "- **Updated this turn** Money=3001.468";

            var call = new LlmToolCall { Id = "c_avail", Name = "city_buyout", ArgumentsJson = """{"cityId":"2942","item":"Infrastructure_PublicOrder_Family04_01","available":true,"mode":"money"}""" };
            var cmd = new GameActionCommandDto
            {
                ActionId = "c_avail",
                ActionType = "buyout_available_construction",
                Parameters = new Dictionary<string, string>
                {
                    ["settlementGuid"] = "2942",
                    ["constructibleName"] = "Infrastructure_PublicOrder_Family04_01",
                    ["currency"] = "Money"
                }
            };
            var res = new GameActionResultDto
            {
                ActionId = "c_avail",
                ActionType = "buyout_available_construction",
                OrderType = "OrderBuyoutAvailableConstruction",
                Succeeded = true,
                OrderResponse = "Valid",
                PostOrderResponse = "Valid",
                PostOrderResponseValue = 1,
                OutcomeKind = OrderOutcomeKind.Applied,
                VerificationMessage = vm,
                ObservedBuyout = new OwnBuyoutCompletionDto
                {
                    ActionId = "c_avail",
                    OrderType = "OrderBuyoutAvailableConstruction",
                    ViewerEmpireIndex = 1,
                    Turn = 67,
                    GameId = "g-302",
                    LoadId = "l-302",
                    SettlementGuid = 2942UL,
                    ConstructionId = 777UL,
                    DefinitionName = "Infrastructure_PublicOrder_Family04_01",
                    Completed = true,
                    HasBeenBoughtOut = true,
                    OrderCurrencyType = "Money",
                    HasBeenBuyWith = "Money",
                    FailureFlags = "None",
                    TileIndex = null,
                    MoneyPaidExact = 994m,
                    InfluencePaidExact = 0m
                }
            };
            var outcome = new ToolProcessOutcome(true, "SUCCESS: " + vm, new List<(GameActionCommandDto, GameActionResultDto)> { (cmd, res) }, after)
                .PrependReadAlert(leadAlert)
                .AppendTurnAlert(tailAlert);
            string full = outcome.Feedback;
            var proof = ToolDeliveryProof.Capture(full, 1, 67, before, after, "city_buyout")!
                .WithFramedOrder(call, outcome, before, 1, 67, full);
            Check(proof.OrderText != null &&
                  proof.OrderText.Action == "buyout_available_construction" &&
                  proof.OrderText.Leading == ReadAlertBoundary.From(leadAlert + "\n\n") &&
                  proof.OrderText.Reply == ReadAlertBoundary.From("SUCCESS: " + vm) &&
                  proof.OrderText.Trailing == ReadAlertBoundary.From("\n" + tailAlert),
                "FramedOrder must bind Money buyout_available_construction with pre-read leading alert.");

            // Negative: non-null TileIndex on available construction must NOT frame
            res.ObservedBuyout.TileIndex = 44;
            var badTile = ToolDeliveryProof.Capture(full, 1, 67, before, after, "city_buyout")!
                .WithFramedOrder(call, outcome, before, 1, 67, full);
            Check(badTile.OrderText == null, "buyout_available_construction with non-null TileIndex must not frame.");
        });
    }
}
