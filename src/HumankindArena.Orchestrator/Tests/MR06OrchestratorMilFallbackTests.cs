using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MR-06 Beta verification suite:
/// - Purges all 15 Orchestrator MR-06 MUST_PURGE fallbacks per Blueprint Section 2.3.
/// - MilitaryTranslator upgrade separates HasUpgrade==null from HasUpgrade==false vs true (Rank #3 P0).
/// - army_cursor_preview / army_cursor_order omit penultimate &amp; ranged from schema required while staying backward-compatible (Rank #4 P0).
/// - BattleOrderObservation fixes ReservePosition IndexOf+1 off-by-one and records catch diagnostics.
/// - AgentStandaloneEvidence.CountActiveTradeTheft returns int? (null on corrupt/ambiguous instead of -1).
/// - MilitaryDiffVerifier, DynamicActionSchemaPersonalizer.Military, PlayerViewBoundary.Entities, and ActionFailureDiagnostics eliminate silent fallback sentinels.
/// - Closes MR05 P2-1 (develop_deposit empty-ops schema &amp; trade_buy.category reduce-only wording).
/// </summary>
public static class MR06OrchestratorMilFallbackTests
{
    public static void Register(Action<string, Action> run)
    {
        run("MR06-Mil-1: MilitaryTranslator upgrade separates HasUpgrade==null from false and true", () =>
        {
            static EmpireCompleteHumanView UpgradeView(bool? hasUpgrade, string upgradeName)
            {
                var v = BuildLiveView(seat: 1, frame: 50);
                v.Military.OwnArmies.Add(new ArmyCompleteState
                {
                    ArmyGuid = 501UL,
                    OwnerEmpireIndex = 1,
                    TileIndex = 10,
                    Column = 10,
                    Row = 0,
                    IsLocked = false,
                    UnitsTotalCount = 1,
                    OwnCondition = new OwnArmyConditionDto { OwnRosterVerified = true, IsLockedByBattle = false },
                    Units = new List<UnitCompleteState>
                    {
                        new()
                        {
                            UnitGuid = 601UL,
                            DefinitionName = "Unit_Warrior",
                            HealthRatio = 1f,
                            MovementRatio = 1f,
                            HasUpgrade = hasUpgrade,
                            UpgradeDefinitionName = upgradeName,
                            CanUpgradeNow = hasUpgrade == true,
                            UpgradeCost = 90f,
                            UpgradeCostExact = 90m
                        }
                    }
                });
                return v;
            }

            var args = new Dictionary<string, string>
            {
                ["op"] = "upgrade",
                ["armyId"] = "501",
                ["units"] = "601"
            };

            var (nullErr, nullCmd) = SimulationOrderToolHandler.TranslateToBridgeCommand(
                "u-null", "army_upkeep", args, UpgradeView(null, "Unit_Swordsman"));
            Assert(nullCmd == null && nullErr != null &&
                   nullErr.Contains("[UpgradeLegalityUnavailable]", StringComparison.Ordinal),
                $"HasUpgrade==null must fail closed with [UpgradeLegalityUnavailable], got: {nullErr}");

            var (falseErr, falseCmd) = SimulationOrderToolHandler.TranslateToBridgeCommand(
                "u-false", "army_upkeep", args, UpgradeView(false, "Unit_Swordsman"));
            Assert(falseCmd == null && falseErr != null &&
                   falseErr.Contains("[UpgradeTargetUnavailable]", StringComparison.Ordinal),
                $"HasUpgrade==false must fail closed with [UpgradeTargetUnavailable], got: {falseErr}");

            var (trueErr, trueCmd) = SimulationOrderToolHandler.TranslateToBridgeCommand(
                "u-true", "army_upkeep", args, UpgradeView(true, "Unit_Swordsman"));
            Assert(trueErr == null && trueCmd != null &&
                   trueCmd.ActionType == "upgrade_units" &&
                   trueCmd.Parameters["upgradeNames"] == "Unit_Swordsman",
                $"HasUpgrade==true must emit upgrade_units with exact upgradeNames, got error: {trueErr}");
        });

        run("MR06-Mil-2: army_cursor_* schemas omit penultimate/ranged from required while keeping optional backward compatibility", () =>
        {
            foreach (string toolName in new[] { "army_cursor_preview", "army_cursor_order" })
            {
                var spec = TurnToolCatalog.AllSpecs[toolName];
                Assert(!spec.RequiredParameters.Contains("penultimate") &&
                       !spec.RequiredParameters.Contains("ranged"),
                    $"{toolName} RequiredParameters must omit penultimate and ranged.");

                var node = JsonSerializer.SerializeToNode(spec.OpenAiDefinition)!.AsObject();
                var reqArr = node["function"]!["parameters"]!["required"]!.AsArray()
                    .Select(x => x!.GetValue<string>()).ToList();
                Assert(!reqArr.Contains("penultimate") && !reqArr.Contains("ranged"),
                    $"{toolName} JSON schema required must omit penultimate and ranged.");
                var props = node["function"]!["parameters"]!["properties"]!.AsObject();
                Assert(props.ContainsKey("penultimate") && props.ContainsKey("ranged"),
                    $"{toolName} must keep optional backward-compatible penultimate and ranged properties.");
            }

            var v = BuildLiveView(seat: 1, frame: 22);
            v.Map.ExploredHexTiles = Enumerable.Range(0, 5)
                .Select(i => new HexTileCompleteState
                {
                    TileIndex = i,
                    Column = i,
                    Row = 0,
                    VisibilityState = "LiveVisible"
                }).ToList();
            v.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 11UL,
                OwnerEmpireIndex = 1,
                TileIndex = 0,
                Column = 0,
                Row = 0,
                UnitsTotalCount = 2,
                Units = new List<UnitCompleteState>
                {
                    new() { UnitGuid = 4UL },
                    new() { UnitGuid = 7UL }
                }
            });

            var omitted = new Dictionary<string, string>
            {
                ["armyId"] = "11",
                ["units"] = "4",
                ["cursor"] = "Move",
                ["x"] = "2",
                ["y"] = "0"
            };
            string? previewErr = ArmyCursorCommands.Read(omitted, v, submit: false, out var q);
            Assert(previewErr == null && q != null && q.Penultimate == null && q.Ranged == null,
                $"Omitting penultimate/ranged must pass null through for preview (MR-06b), got: err={previewErr}, pen={q?.Penultimate}, rng={q?.Ranged}");

            var omittedSubmit = new Dictionary<string, string>(omitted)
            {
                ["acceptConditions"] = "None"
            };
            var (orderErr, orderCmd) = ArmyCursorCommands.Order("cur-opt", omittedSubmit, v);
            Assert(orderErr == null && orderCmd != null &&
                   !orderCmd.Parameters.ContainsKey("penultimate") &&
                   !orderCmd.Parameters.ContainsKey("ranged") &&
                   q != null && q.Corresponds(ArmyCursorCommands.Bound(orderCmd, v)),
                $"Omitting penultimate/ranged must omit wire keys and stay bound to ArmyCursorWire (MR-06b), got: {orderErr}");

            var explicitValid = new Dictionary<string, string>(omittedSubmit)
            {
                ["penultimate"] = "-1",
                ["ranged"] = "false"
            };
            var (validErr, validCmd) = ArmyCursorCommands.Order("cur-leg", explicitValid, v);
            Assert(validErr == null && validCmd != null,
                $"Explicit legacy penultimate=-1 and ranged=false must remain accepted, got: {validErr}");

            foreach (var bad in new[] { ("penultimate", "0"), ("penultimate", "-2"), ("ranged", "true"), ("ranged", "0") })
            {
                var invalid = new Dictionary<string, string>(omittedSubmit)
                {
                    [bad.Item1] = bad.Item2
                };
                var (badErr, badCmd) = ArmyCursorCommands.Order("cur-bad", invalid, v);
                Assert(badCmd == null && badErr != null &&
                       (badErr.Contains("live-visible hex adjacent", StringComparison.Ordinal) ||
                        badErr.Contains("needs ranged=false", StringComparison.Ordinal) ||
                        badErr.Contains("Use true or false for 'ranged'.", StringComparison.Ordinal)),
                    $"Invalid explicit {bad.Item1}={bad.Item2} must be rejected, got: {badErr}");
            }
        });

        run("MR06-Mil-3: BattleOrderObservation returns null ReservePosition when missing and records catch diagnostics", () =>
        {
            var v = BuildBattleObservationView(seat: 1, includeReserveQueue: false);
            var q = TacticalRules.Select(v, 99UL, 88UL, -1, "end_unit");
            Assert(q != null, "Expected valid end_unit selection for reserve test.");
            var cmd = new GameActionCommandDto
            {
                ActionId = "bt-1",
                ActionType = "battle_tactical",
                Parameters = TacticalRules.Bind(q!, "end_unit")
            };

            var missingObj = BattleOrderObservation.Select(v, cmd, v);
            Assert(missingObj != null, "Expected BattleOrderObservation output when unit is not in reserve.");
            var missingJson = JsonSerializer.SerializeToNode(missingObj)!.AsObject();
            var missingActorObj = missingJson["OwnBattle"]!["OwnActor"]!.AsObject();
            Assert(missingActorObj.ContainsKey("ReservePosition") && missingActorObj["ReservePosition"] == null,
                $"Missing reserve unit must report ReservePosition=null (never 0), got: {missingActorObj["ReservePosition"]?.ToJsonString()}");

            var queuedView = BuildBattleObservationView(seat: 1, includeReserveQueue: true);
            var q2 = TacticalRules.Select(queuedView, 99UL, 88UL, -1, "end_unit");
            Assert(q2 != null, "Expected valid end_unit selection for queued reserve test.");
            var cmd2 = new GameActionCommandDto
            {
                ActionId = "bt-2",
                ActionType = "battle_tactical",
                Parameters = TacticalRules.Bind(q2!, "end_unit")
            };
            var queuedObj = BattleOrderObservation.Select(queuedView, cmd2, queuedView);
            Assert(queuedObj != null, "Expected BattleOrderObservation output when unit is in reserve.");
            var queuedJson = JsonSerializer.SerializeToNode(queuedObj)!.AsObject();
            int pos = queuedJson["OwnBattle"]!["OwnActor"]!["ReservePosition"]!.GetValue<int>();
            Assert(pos == 2, $"Unit at reserve queue index 1 must report 1-based ReservePosition=2, got {pos}.");

            BattleOrderObservation.ResetObservationDiagnosticsForTests();
            try
            {
                var caught = BattleOrderObservation.Select(v, null!, v);
                Assert(caught == null &&
                       BattleOrderObservation.ObservationErrorCount == 1 &&
                       BattleOrderObservation.LastObservationError == "unknown:NullReferenceException",
                    $"Catch path must stay non-fatal and record diagnostic, got count={BattleOrderObservation.ObservationErrorCount}, err={BattleOrderObservation.LastObservationError}");
            }
            finally
            {
                BattleOrderObservation.ResetObservationDiagnosticsForTests();
            }
        });

        run("MR06-Mil-4: AgentStandaloneEvidence CountActiveTradeTheft uses int? null and SameVerifiedArmyUnits rejects null UnitGuid", () =>
        {
            var missingView = BuildLiveView(seat: 1, frame: 100);
            missingView.Military.ActiveTradeThefts = null!;
            Assert(SimulationOrderToolHandler.CountActiveTradeTheft(missingView, 1, 501UL, 12) == null,
                "Null ActiveTradeThefts must return null (not -1).");

            var zeroArmy = BuildLiveView(seat: 1, frame: 100);
            zeroArmy.Military.ActiveTradeThefts = new List<ActiveTradeTheftDto>();
            Assert(SimulationOrderToolHandler.CountActiveTradeTheft(zeroArmy, 1, 0UL, 12) == null,
                "Zero armyGuid must return null (not -1).");

            var before = BuildLiveView(seat: 1, frame: 100);
            before.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 501UL,
                OwnerEmpireIndex = 1,
                TileIndex = 12,
                State = "Idle",
                UnitsTotalCount = 1,
                Units = new List<UnitCompleteState> { new() { UnitGuid = null } }
            });
            before.Military.ActiveTradeThefts = new List<ActiveTradeTheftDto>();
            var after = BuildLiveView(seat: 1, frame: 101);
            after.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 501UL,
                OwnerEmpireIndex = 1,
                TileIndex = 12,
                State = "StealingTrade",
                UnitsTotalCount = 1,
                Units = new List<UnitCompleteState> { new() { UnitGuid = null } }
            });
            after.Military.ActiveTradeThefts = new List<ActiveTradeTheftDto>
            {
                new() { AllocationVerified = true, ArmyGuid = 501UL, StealerEmpireIndex = 1, TileIndex = 12, IsStealing = true }
            };
            var cmd = new GameActionCommandDto
            {
                ActionId = "st-null-uid",
                ActionType = "steal_trade",
                Parameters = new Dictionary<string, string> { ["armyGuid"] = "501", ["tileIndex"] = "12", ["stop"] = "false" }
            };
            var ticket = new GameActionResultDto
            {
                ActionId = "st-null-uid",
                ActionType = "steal_trade",
                OrderType = "OrderStealTrade",
                Succeeded = true,
                OrderResponse = "Valid",
                PostOrderResponse = "Valid"
            };
            var diff = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, after);
            Assert(diff.Outcome == OrderOutcomeKind.PendingOrUnverified,
                $"Null UnitGuid must never coalesce to 0UL and match across frames, got {diff.Outcome}.");
        });

        run("MR06-Mil-5: MilitaryDiffVerifier and DynamicActionSchemaPersonalizer.Military never fabricate missing army/unit counts or GUIDs", () =>
        {
            var before = BuildLiveView(seat: 1, frame: 200);
            var after = BuildLiveView(seat: 1, frame: 201);
            after.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 700UL,
                OwnerEmpireIndex = 1,
                TileIndex = 11,
                Column = 11,
                Row = 0,
                MovementSpeed = 4f,
                UnitsTotalCount = 1,
                Units = new List<UnitCompleteState> { new() { UnitGuid = 701UL, MovementRatio = 0.5f } }
            });
            var moveCmd = new GameActionCommandDto
            {
                ActionId = "mv-missing-before",
                ActionType = "move_army",
                Parameters = new Dictionary<string, string> { ["armyGuid"] = "700", ["tileIndex"] = "11" }
            };
            var moveTicket = new GameActionResultDto
            {
                ActionId = "mv-missing-before",
                ActionType = "move_army",
                Succeeded = true,
                OrderResponse = "Valid",
                PostOrderResponse = "Valid"
            };
            var moveRes = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, moveCmd, moveTicket, before, after);
            Assert(moveRes.Outcome != OrderOutcomeKind.Applied,
                $"Missing pre-order army must not fabricate movement from -1, got: {moveRes.Outcome} ({moveRes.Feedback})");

            // Null Units in an extra army must suppress bogus EmpireUnits diff.
            before.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 700UL,
                OwnerEmpireIndex = 1,
                TileIndex = 10,
                Column = 10,
                Row = 0,
                MovementSpeed = 4f,
                UnitsTotalCount = 1,
                Units = new List<UnitCompleteState> { new() { UnitGuid = 701UL, MovementRatio = 1f } }
            });
            before.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 705UL,
                OwnerEmpireIndex = 1,
                TileIndex = 12,
                UnitsTotalCount = 2,
                Units = null!
            });
            var moveRes2 = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, moveCmd, moveTicket, before, after);
            Assert(!moveRes2.Feedback.Contains("EmpireUnits=", StringComparison.Ordinal),
                $"Null Units list must not be counted as 0 in EmpireUnits diff, got: {moveRes2.Feedback}");

            // Disband with null UnitGuid entry skips null without coalescing to 0UL.
            var disBefore = BuildLiveView(seat: 1, frame: 210);
            disBefore.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 800UL,
                OwnerEmpireIndex = 1,
                TileIndex = 10,
                UnitsTotalCount = 2,
                Units = new List<UnitCompleteState> { new() { UnitGuid = 801UL }, new() { UnitGuid = null } }
            });
            var disAfter = BuildLiveView(seat: 1, frame: 211);
            var disCmd = new GameActionCommandDto
            {
                ActionId = "dis-null",
                ActionType = "disband_units",
                Parameters = new Dictionary<string, string> { ["entityGuid"] = "800" }
            };
            var disTicket = new GameActionResultDto { ActionId = "dis-null", ActionType = "disband_units", Succeeded = true };
            var disRes = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, disCmd, disTicket, disBefore, disAfter);
            Assert(disRes.Outcome == OrderOutcomeKind.PendingOrUnverified,
                $"Full-army disband containing null UnitGuid must stay PendingOrUnverified, got: {disRes.Outcome}");

            // EnrichAttack and EnrichArmyTransfer handle Units == null && UnitsTotalCount > 0 cleanly.
            var schemaView = BuildLiveView(seat: 1, frame: 220);
            schemaView.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 901UL,
                OwnerEmpireIndex = 1,
                TileIndex = 10,
                Column = 10,
                Row = 0,
                IsLocked = false,
                UnitsTotalCount = 2,
                Units = null!
            });
            var atkParams = CloneParams("attack");
            var trnParams = CloneParams("army_transfer");
            DynamicActionSchemaPersonalizer.EnrichMilitarySchema("attack", atkParams, schemaView);
            DynamicActionSchemaPersonalizer.EnrichMilitarySchema("army_transfer", trnParams, schemaView);
            Assert(ReadEnum(atkParams, "mode").SequenceEqual(DynamicActionSchemaPersonalizer.CanonicalAttackModes) &&
                   ReadEnum(trnParams, "op").SequenceEqual(DynamicActionSchemaPersonalizer.CanonicalArmyTransferOps),
                "Null Units list with positive UnitsTotalCount must fail open cleanly without fabricating count 0.");
        });

        run("MR06-Mil-6: PlayerViewBoundary legacy FIMS check removes ?? true and ActionFailureDiagnostics prints unknown for null Units", () =>
        {
            var v = BuildLiveView(seat: 0, frame: 100);
            v.Meta.BridgeVersion = "0.6.10";
            v.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 3, OwnerEmpireIndex = 0 });
            v.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = 1, Column = 1, Row = 0, TerritoryIndex = 3, VisibilityState = "LiveVisible" });
            v.Settlements.Add(new SettlementCompleteState { SettlementGuid = 791UL, Status = "City", AttachedTerritoryIndices = new List<int> { 3 } });
            v.WondersAndProjects.ArtificialWonders.Add(new ArtificialWonderDto
            {
                DefinitionName = "Wonder",
                Status = "Claimed",
                IsClaimedByViewer = true,
                ClaimerEmpireIndex = 0,
                ClaimedByEmpireIndex = 0,
                PlacementCheckKnown = true,
                CanPlaceNow = true
            });
            var preview = new WonderPlacementPreviewDto
            {
                EmpireIndex = 0,
                Succeeded = true,
                DefinitionName = "Wonder",
                ValidTileCount = 1,
                SettlementGuid = 791UL,
                LoadId = v.Meta.LoadId,
                Turn = v.Meta.Turn,
                ResultFrame = v.Meta.SandboxFrame,
                EngineFimsSortedTileIndices = null!,
                ValidTilesTruncated = false,
                ValidTileIndices = new List<int> { 1 },
                ValidTiles = new List<DistrictPlacementOptionDto> { new() { TileIndex = 1, Column = 1, Row = 0, TerritoryIndex = 3 } },
                PerSettlement = new List<WonderPlacementSiteDto> { new() { SettlementGuid = 791UL, ValidTileCount = 1, ValidTileIndices = new List<int> { 1 } } }
            };
            Assert(PlayerViewBoundary.WonderSitesInScope(v, preview),
                "Legacy preview with null EngineFimsSortedTileIndices must remain accepted.");
            preview.EngineFimsSortedTileIndices = new List<int> { 999 };
            Assert(!PlayerViewBoundary.WonderSitesInScope(v, preview),
                "Legacy preview with out-of-set EngineFimsSortedTileIndices must be rejected.");

            var diagView = BuildLiveView(seat: 1, frame: 100);
            diagView.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 400UL,
                OwnerEmpireIndex = 1,
                TileIndex = 10,
                Units = null!
            });
            diagView.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 401UL,
                OwnerEmpireIndex = 1,
                TileIndex = 10,
                Units = new List<UnitCompleteState>()
            });
            string nullUnitsEcho = SimulationOrderToolHandler.FormatArmyAwakeStateFailureEcho(
                new Dictionary<string, string> { ["armyGuid"] = "400" }, diagView);
            string emptyUnitsEcho = SimulationOrderToolHandler.FormatArmyAwakeStateFailureEcho(
                new Dictionary<string, string> { ["armyGuid"] = "401" }, diagView);
            Assert(nullUnitsEcho.Contains("DamagedUnits=unknown/unknown", StringComparison.Ordinal) &&
                   emptyUnitsEcho.Contains("DamagedUnits=0/0", StringComparison.Ordinal),
                $"Expected unknown/unknown for null Units and 0/0 for empty Units; got '{nullUnitsEcho}' / '{emptyUnitsEcho}'.");
        });

        run("MR06-Mil-7: MR05 P2-1 develop_deposit empty-ops clears misleading enums and trade_buy.category notes reduce-only", () =>
        {
            string staticDeposit = JsonSerializer.Serialize(TurnToolCatalog.AllSpecs["develop_deposit"].OpenAiDefinition);
            var view = BuildLiveView(seat: 1, frame: 356);
            view.EraAndCulture.AffinityOrientation = "Farmer";
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 9001UL,
                Status = "City",
                DepositDevelopmentOptions = new List<DepositDevelopmentOptionDto>
                {
                    new()
                    {
                        TileIndex = 10,
                        DepositIndex = 1,
                        ExtractorDefinitionName = "Extension_Base_Strategic01",
                        AlreadyExtracted = true
                    }
                }
            });

            var depTool = CloneTool("develop_deposit");
            DynamicActionSchemaPersonalizer.ApplyDynamicSchemas(new List<JsonObject> { depTool }, view);
            var depProps = depTool["function"]!["parameters"]!["properties"]!.AsObject();
            var opProp = depProps["op"]!.AsObject();
            var currProp = depProps["currency"]!.AsObject();
            Assert(!opProp.ContainsKey("enum") && !currProp.ContainsKey("enum"),
                "develop_deposit empty-ops must remove static op/currency enums instead of leaving [invest,buyout] or emitting empty enum.");
            string opDesc = opProp["description"]!.GetValue<string>();
            Assert(opDesc.Contains("[currently unavailable: no invest affinity and no unextracted deposit candidates]", StringComparison.Ordinal),
                $"develop_deposit op description must state unavailability explicitly, got: {opDesc}");
            Assert(JsonSerializer.Serialize(TurnToolCatalog.AllSpecs["develop_deposit"].OpenAiDefinition) == staticDeposit,
                "develop_deposit static catalog entry must remain immutable.");

            // trade_buy reduce-only clarifies category applies to op="buy" only.
            view.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = 2, IsAlive = true });
            view.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 2,
                OtherIsAlive = true,
                ExternalTrade = new TradePartnerStateDto
                {
                    Offers = new List<TradedResourceOfferDto>
                    {
                        new()
                        {
                            ResourceName = "Silk",
                            IsStrategic = false,
                            AvailableCount = 1,
                            PurchasedCount = 1,
                            AffordableCount = 0,
                            IncreaseTradeFailures = "LimitReached",
                            DecreaseTradeFailures = "None"
                        }
                    }
                }
            });
            var tradeTool = CloneTool("trade_buy");
            DynamicActionSchemaPersonalizer.ApplyDynamicSchemas(new List<JsonObject> { tradeTool }, view);
            var tradeProps = tradeTool["function"]!["parameters"]!["properties"]!.AsObject();
            Assert(ReadEnum(tradeTool["function"]!["parameters"]!.AsObject(), "op").SequenceEqual(new[] { "reduce" }),
                "Expected reduce-only trade_buy.op.");
            string catDesc = tradeProps["category"]!["description"]!.GetValue<string>();
            Assert(catDesc.Contains("op=\"buy\" only", StringComparison.Ordinal),
                $"Reduce-only trade_buy.category must clarify op=\"buy\" only, got: {catDesc}");
        });

        run("MR06-Mil-8: Source hygiene gate confirms all 15 Orchestrator MR-06 fallbacks purged and line limits honored", () =>
        {
            string root = FindRepoRoot();
            var bannedByFile = new Dictionary<string, string[]>
            {
                ["src/HumankindArena.Orchestrator/Tools/Simulation/Translators/MilitaryTranslator.cs"] =
                    new[] { "HasUpgrade.GetValueOrDefault()" },
                ["src/HumankindArena.Orchestrator/Tools/Catalog/DynamicActionSchemaPersonalizer.Military.cs"] =
                    new[] { "army.Units?.Count ?? 0" },
                ["src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/AgentStandaloneEvidence.cs"] =
                    new[] { "u?.UnitGuid ?? 0UL", "internal static int CountActiveTradeTheft(", "return -1;" },
                ["src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/MilitaryDiffVerifier.cs"] =
                    new[] { "bArmy?.TileIndex ?? -1", "bArmy?.GoToDestinationTileIndex ?? -1", "Units?.Count ?? 0", "u?.UnitGuid ?? 0UL", "bu?.UnitGuid ?? 0UL" },
                ["src/HumankindArena.Orchestrator/BattleOrderObservation.cs"] =
                    new[] { "IndexOf(q.Unit)+1" },
                ["src/HumankindArena.Orchestrator/PlayerViewBoundary.Entities.cs"] =
                    new[] { "All(seen.Contains)??true" },
                ["src/HumankindArena.Orchestrator/Tools/Simulation/Diagnostics/ActionFailureDiagnostics.cs"] =
                    new[] { "army.Units?.Count ?? 0", "army.Units?.Count(u => u != null && u.HealthRatio < 0.995f) ?? 0" }
            };

            foreach (var kv in bannedByFile)
            {
                string full = Path.Combine(root, kv.Key.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), $"Missing expected file: {kv.Key}");
                int lines = File.ReadAllLines(full).Length;
                Assert(lines > 0 && lines <= 970, $"{kv.Key} has {lines} lines (must be <= 970).");
                string text = File.ReadAllText(full);
                foreach (string banned in kv.Value)
                {
                    Assert(!text.Contains(banned, StringComparison.Ordinal),
                        $"{kv.Key} still contains banned MR-06 fallback pattern: {banned}");
                }
            }

            string obsText = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.Orchestrator", "BattleOrderObservation.cs"));
            Assert(obsText.Contains("queueIdx>=0", StringComparison.Ordinal) &&
                   obsText.Contains("_observationErrorCount", StringComparison.Ordinal),
                "BattleOrderObservation.cs must guard queueIdx >= 0 and increment _observationErrorCount.");
        });
    }

    private static EmpireCompleteHumanView BuildLiveView(int seat, int frame) => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            BridgeVersion = ArenaRelease.Current,
            GameId = "mr06-game",
            LoadId = "mr06-load",
            Turn = 40,
            SandboxFrame = frame,
            EmpireIndex = seat,
            NumberOfMajorEmpires = 4,
            WorldWidth = 30,
            WorldHeight = 20,
            WorldWrap = false,
            IsAlive = true,
            KnownFameStandings = new List<FameStandingDto> { new() { EmpireIndex = seat, IsSelf = true, IsAlive = true } }
        },
        Economy = new EconomyAndResourcesState(),
        EraAndCulture = new EraAndCultureState(),
        Diplomacy = new DiplomacyCompleteState(),
        Map = new MapVisionState
        {
            HexTilesIncluded = true,
            TotalWorldTiles = 600,
            ExploredTerritories = new List<TerritoryCompleteState>(),
            ExploredHexTiles = new List<HexTileCompleteState>
            {
                new() { TileIndex = 10, Column = 10, Row = 0, VisibilityState = "LiveVisible" },
                new() { TileIndex = 11, Column = 11, Row = 0, VisibilityState = "LiveVisible" }
            }
        },
        Military = new MilitaryCompleteState
        {
            OwnArmies = new List<ArmyCompleteState>(),
            OwnSquadrons = new List<SquadronCompleteState>(),
            VisibleForeignArmies = new List<ArmyCompleteState>(),
            ActiveBattles = new List<BattleCompleteState>(),
            ActiveSieges = new List<SiegeSummaryDto>()
        },
        Settlements = new List<SettlementCompleteState>(),
        WondersAndProjects = new WondersAndProjectsState(),
        EventsAndNotifications = new EventsAndNotificationsState(),
        UnavailableSections = new List<string>()
    };

    private static EmpireCompleteHumanView BuildBattleObservationView(int seat, bool includeReserveQueue)
    {
        var v = BuildLiveView(seat, frame: 332);
        v.Meta.WorldWidth = 10;
        v.Meta.WorldHeight = 10;
        v.Map.ExploredHexTiles = new List<HexTileCompleteState>
        {
            new() { TileIndex = 0, Column = 0, Row = 0, VisibilityState = "LiveVisible" }
        };
        var units = new List<BattleReportUnitDto>
        {
            new()
            {
                BattleUnitGuid = 88UL,
                UnitGuid = 808UL,
                ArmyGuid = 501UL,
                EmpireIndex = seat,
                DefinitionName = "Unit_Warrior",
                TileIndex = 0,
                Column = 0,
                Row = 0,
                IsVisibleToViewer = true,
                IsDead = false,
                IsUndeployed = false,
                BattleUnitState = includeReserveQueue ? "Reserve" : "Active",
                ViewerTurn = new BattleViewerUnitTurnDto { AttackCount = 0 }
            }
        };
        var reserves = new List<ReserveQueue>();
        if (includeReserveQueue)
        {
            units.Add(new BattleReportUnitDto
            {
                BattleUnitGuid = 87UL,
                UnitGuid = 807UL,
                ArmyGuid = 501UL,
                EmpireIndex = seat,
                DefinitionName = "Unit_Scout",
                TileIndex = -1,
                IsVisibleToViewer = true,
                IsDead = false,
                IsUndeployed = true,
                BattleUnitState = "Reserve",
                ViewerTurn = new BattleViewerUnitTurnDto()
            });
            reserves.Add(new ReserveQueue
            {
                Units = new List<ulong> { 87UL, 88UL },
                Reorderable = new List<ulong> { 87UL, 88UL }
            });
        }
        v.Military.ActiveBattles.Add(new BattleCompleteState
        {
            BattleGuid = 99UL,
            BattleState = BattlePhase.StateContenderRound,
            CurrentRound = 0,
            IsFinished = false,
            AttackerEmpireIndex = seat,
            DefenderEmpireIndex = 2,
            EmpirePlayingIndex = seat,
            ViewerTurn = new BattleViewerTurnDto
            {
                EmpireIndex = seat,
                BattleState = BattlePhase.StateContenderRound,
                ViewerRole = "Attacker",
                OwnGroupRole = "Attacker",
                OwnContenderVerified = true,
                CurrentTurn = 0,
                PlayerControlEnabled = true,
                ForceAIControl = false,
                VisibleArenaTiles = new List<int> { 0 },
                OwnReserves = reserves,
                OwnReserveQueuesComplete = includeReserveQueue
            },
            Report = new BattleReportDto
            {
                Available = true,
                SimulationBattleState = BattlePhase.StateContenderRound,
                RoundCount = 0,
                OwnEndRoundCount = 0,
                Units = units
            }
        });
        return v;
    }

    private static JsonObject CloneTool(string toolName) =>
        (JsonObject)JsonSerializer.SerializeToNode(TurnToolCatalog.AllSpecs[toolName].OpenAiDefinition)!;

    private static JsonObject CloneParams(string toolName) =>
        CloneTool(toolName)["function"]!["parameters"]!.AsObject();

    private static string[] ReadEnum(JsonObject parameters, string propName)
    {
        var prop = parameters["properties"]?[propName]?.AsObject();
        if (prop == null || !prop.TryGetPropertyValue("enum", out JsonNode? node) || !(node is JsonArray arr))
            return Array.Empty<string>();
        return arr.Select(x => x?.GetValue<string>() ?? string.Empty).ToArray();
    }

    private static string FindRepoRoot()
    {
        foreach (string start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            var dir = new DirectoryInfo(start);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")))
                    return dir.FullName;
                dir = dir.Parent;
            }
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln.");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
