using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MR-08 Beta verification suite:
/// - BetterPropositionPossible (4096) UI/diagnostics across SurrenderBalance, SurrenderReadout,
///   TacticalReplyPrompt, ActionFailureDiagnostics.FormatSurrenderTermsFailureEcho, and SurrenderEvidence.
/// - MR07 P2-1 closure: zero dangling delegate_battle_to_ai references in production src/.
/// - MR07 P2-3 polish: canonical read_manual.topic description and military:air [active]/[inactive] legend.
/// </summary>
public static class MR08SurrenderCliAndDiagnosticsTests
{
    public static void Register(Action<string, Action> run)
    {
        run("MR08-Surrender-1: SurrenderBalance formats pure [ClientEstimate] totals, relies on native FailureFlags, and fails closed on missing exacts", () =>
        {
            var better = BuildForceDraftView(
                winnerWarScore: 50m,
                includedDemandCost: 20m,
                includedTerritoriesCost: 24m,
                submitFlags: "BetterPropositionPossible",
                mustIncludeDemands: false,
                includeSecondDemandExcluded: true,
                includeExploredUnselectedTerritory: true,
                includeUnexploredUnselectedTerritory: true,
                submissionIncluded: false,
                submissionFlags: "None");
            var spBetter = better.Diplomacy.SurrenderPropositions[0];

            string echoBetter = SurrenderBalance.FormatBalanceEcho(spBetter);
            Assert(echoBetter == "WarScoreBalance=44/50 (unused=6) [ClientEstimate]",
                $"Expected pure [ClientEstimate] echo without flag synthesis, got: '{echoBetter}'");

            string headerBetter = SurrenderBalance.FormatHeaderBalance(spBetter);
            Assert(headerBetter.Contains("TotalCost=`44`", StringComparison.Ordinal) &&
                   headerBetter.Contains("WarScoreSlack=`6`", StringComparison.Ordinal) &&
                   headerBetter.Contains("[ClientEstimate]", StringComparison.Ordinal) &&
                   !headerBetter.Contains("BetterPropositionPossible", StringComparison.Ordinal),
                $"Header must display pure [ClientEstimate] cost/slack without synthesized flag, got: '{headerBetter}'");

            string statusBetter = SurrenderBalance.DraftStatus(better, spBetter);
            Assert(statusBetter.Contains("BetterPropositionPossible", StringComparison.Ordinal) &&
                   statusBetter.Contains("[ClientEstimate]", StringComparison.Ordinal) &&
                   statusBetter.Contains("50", StringComparison.Ordinal) &&
                   statusBetter.Contains("44", StringComparison.Ordinal) &&
                   statusBetter.Contains("6", StringComparison.Ordinal) &&
                   !statusBetter.Contains("<= 5 required", StringComparison.Ordinal) &&
                   statusBetter.Contains("Demand#1", StringComparison.Ordinal) &&
                   statusBetter.Contains("Terr#11", StringComparison.Ordinal) &&
                   !statusBetter.Contains("Terr#99", StringComparison.Ordinal) &&
                   statusBetter.Contains("vassalize=true", StringComparison.Ordinal) &&
                   statusBetter.Contains("read-only", StringComparison.Ordinal) &&
                   !statusBetter.Contains("moneyRetribution=", StringComparison.Ordinal) &&
                   !statusBetter.Contains("submit=true", StringComparison.Ordinal),
                $"BetterPropositionPossible draft status missing guidance or leaked restricted token:\n{statusBetter}");

            // Fractional unused values format purely without synthesizing a flag
            var fracBetter = BuildForceDraftView(50m, 20m, 24.9m, "BetterPropositionPossible");
            Assert(SurrenderBalance.FormatBalanceEcho(fracBetter.Diplomacy.SurrenderPropositions[0]) ==
                   "WarScoreBalance=44.9/50 (unused=5.1) [ClientEstimate]",
                "5.1 unused war score must format pure [ClientEstimate] totals without flag synthesis.");

            // Native-enabled submit renders [ClientEstimate] totals without <= 5 rule text
            var validAtFive = BuildForceDraftView(50m, 20m, 25m, "None", submitAllowed: true);
            var spFive = validAtFive.Diplomacy.SurrenderPropositions[0];
            Assert(SurrenderBalance.FormatBalanceEcho(spFive) == "WarScoreBalance=45/50 (unused=5) [ClientEstimate]",
                "Exact unused==5 must format pure [ClientEstimate] totals without flag synthesis.");
            string statusFive = SurrenderBalance.DraftStatus(validAtFive, spFive);
            Assert(statusFive.Contains("[ClientEstimate]", StringComparison.Ordinal) &&
                   !statusFive.Contains("<= 5 window OK", StringComparison.Ordinal) &&
                   statusFive.Contains("submit=true", StringComparison.Ordinal),
                $"Native-enabled draft should allow submit without '<= 5 window OK':\n{statusFive}");

            // Over budget: 20 + 24.1 + 6 (vassalize) = 50.1 > 50 -> unused=-0.1, native flag drives refusal
            var overBudget = BuildForceDraftView(50m, 20m, 24.1m, "NotEnoughWarScore", submissionIncluded: true);
            var spOver = overBudget.Diplomacy.SurrenderPropositions[0];
            Assert(SurrenderBalance.FormatBalanceEcho(spOver) == "WarScoreBalance=50.1/50 (unused=-0.1) [ClientEstimate]",
                "Over-budget draft must format pure [ClientEstimate] totals without flag synthesis.");
            string statusOver = SurrenderBalance.DraftStatus(overBudget, spOver);
            Assert(statusOver.Contains("NotEnoughWarScore", StringComparison.Ordinal) &&
                   statusOver.Contains("vassalize=false", StringComparison.Ordinal) &&
                   !statusOver.Contains("submit=true", StringComparison.Ordinal),
                $"NotEnoughWarScore draft status incorrect:\n{statusOver}");

            // Fail-closed: missing exact score returns empty balance strings (no fabricated 0).
            var missingExact = BuildForceDraftView(50m, 20m, 24m, "BetterPropositionPossible");
            missingExact.Diplomacy.SurrenderPropositions[0].WinnerWarScoreExact = null;
            Assert(SurrenderBalance.FormatBalanceEcho(missingExact.Diplomacy.SurrenderPropositions[0]).Length == 0 &&
                   SurrenderBalance.FormatHeaderBalance(missingExact.Diplomacy.SurrenderPropositions[0]).Length == 0,
                "Missing exact WarScore must fail closed with empty balance text.");

            // Seat isolation: counterparty draft is hidden.
            better.Diplomacy.SurrenderPropositions[0].EmpireToFill = 2;
            Assert(SurrenderBalance.DraftStatus(better, better.Diplomacy.SurrenderPropositions[0]).Length == 0,
                "DraftStatus must not disclose another empire's private draft.");
        });

        run("MR08-Surrender-2: SurrenderReadout and TacticalReplyPrompt show BetterPropositionPossible balance, eligible additions, and read-only reparations", () =>
        {
            var view = BuildForceDraftView(
                winnerWarScore: 50m,
                includedDemandCost: 20m,
                includedTerritoriesCost: 24m,
                submitFlags: "BetterPropositionPossible",
                mustIncludeDemands: false,
                includeSecondDemandExcluded: true,
                includeExploredUnselectedTerritory: true,
                includeUnexploredUnselectedTerritory: true,
                submissionIncluded: false,
                submissionFlags: "None");

            string panel = EnginePanelInspector.InspectPanel(view, "diplomacy", "2");
            Assert(panel.Contains("TotalCost=`44`", StringComparison.Ordinal) &&
                   panel.Contains("WarScoreSlack=`6`", StringComparison.Ordinal) &&
                   panel.Contains("BetterPropositionPossible", StringComparison.Ordinal) &&
                   panel.Contains("[ClientEstimate]", StringComparison.Ordinal) &&
                   !panel.Contains("<= 5 required", StringComparison.Ordinal) &&
                   panel.Contains("Terr#11", StringComparison.Ordinal) &&
                   !panel.Contains("Terr#99", StringComparison.Ordinal) &&
                   panel.Contains("read-only", StringComparison.Ordinal) &&
                   !panel.Contains("moneyRetribution=", StringComparison.Ordinal),
                $"SurrenderReadout must expose native BetterPropositionPossible, [ClientEstimate] balance, and FoW-safe eligible additions:\n{panel}");

            var miWake = typeof(TurnPromptAssembler).GetMethod("BuildWakeUpPeerDiplomacyDossier", BindingFlags.NonPublic | BindingFlags.Static)!;
            string wake = (string)miWake.Invoke(null, new object?[] { view, 2 })!;
            Assert(wake.Contains("TotalCost=`44`", StringComparison.Ordinal) &&
                   wake.Contains("WarScoreSlack=`6`", StringComparison.Ordinal) &&
                   wake.Contains("BetterPropositionPossible", StringComparison.Ordinal) &&
                   wake.Contains("[ClientEstimate]", StringComparison.Ordinal) &&
                   !wake.Contains("<= 5 required", StringComparison.Ordinal) &&
                   wake.Contains("Terr#11", StringComparison.Ordinal) &&
                   !wake.Contains("Terr#99", StringComparison.Ordinal) &&
                   wake.Contains("read-only", StringComparison.Ordinal) &&
                   !wake.Contains("moneyRetribution=", StringComparison.Ordinal),
                $"TacticalReplyPrompt must expose native BetterPropositionPossible, [ClientEstimate] balance, and read-only reparations:\n{wake}");
        });

        run("MR08-Surrender-3: FormatSurrenderTermsFailureEcho and SurrenderEvidence propagate WarScoreBalance and BetterPropositionPossible", () =>
        {
            var live = BuildForceDraftView(
                winnerWarScore: 50m,
                includedDemandCost: 20m,
                includedTerritoriesCost: 24m,
                submitFlags: "BetterPropositionPossible",
                mustIncludeDemands: false,
                includeSecondDemandExcluded: true,
                includeExploredUnselectedTerritory: true,
                submissionIncluded: false,
                submissionFlags: "None");
            string liveEcho = SimulationOrderToolHandler.FormatSurrenderTermsFailureEcho(
                new Dictionary<string, string> { ["otherEmpireIndex"] = "2", ["op"] = "force", ["submit"] = "true" }, live);
            Assert(liveEcho.Contains("WarScoreBalance=44/50 (unused=6) [ClientEstimate]", StringComparison.Ordinal) &&
                   liveEcho.Contains("BetterPropositionPossible", StringComparison.Ordinal) &&
                   !liveEcho.Contains("<= 5 required", StringComparison.Ordinal),
                $"Live failure echo must append [ClientEstimate] WarScoreBalance and native BetterPropositionPossible:\n{liveEcho}");

            // Legacy readable proposition also includes [ClientEstimate] WarScoreBalance when exact fields are present.
            var legacy = BuildForceDraftView(50m, 20m, 24m, "BetterPropositionPossible", bridgeVersion: "0.6.15");
            string legacyEcho = SimulationOrderToolHandler.FormatSurrenderTermsFailureEcho(
                new Dictionary<string, string> { ["otherEmpireIndex"] = "2" }, legacy);
            Assert(legacyEcho.Contains("WarScoreBalance=44/50 (unused=6) [ClientEstimate]", StringComparison.Ordinal),
                $"Legacy readable echo must append [ClientEstimate] WarScoreBalance:\n{legacyEcho}");

            // Rejected submit propagates FailureFlags + [ClientEstimate] WarScoreBalance via SurrenderEvidence.
            var draft = live.Diplomacy.SurrenderPropositions[0];
            var rejectCmd = new GameActionCommandDto
            {
                ActionId = "sr-rej",
                ActionType = "configure_surrender_terms",
                Parameters = new Dictionary<string, string>
                {
                    ["otherEmpireIndex"] = "2",
                    ["op"] = "force",
                    ["submit"] = "true",
                    ["review"] = SurrenderSelection.Review(draft)
                }
            };
            var rejectRes = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                1, rejectCmd, new GameActionResultDto { Succeeded = false, OrderType = "OrderDiplomaticAction" }, live, live);
            Assert(rejectRes.Outcome == OrderOutcomeKind.Failed &&
                   rejectRes.Feedback.Contains("FailureFlags=BetterPropositionPossible.", StringComparison.Ordinal) &&
                   rejectRes.Feedback.Contains("WarScoreBalance=44/50 (unused=6) [ClientEstimate]", StringComparison.Ordinal),
                $"SurrenderEvidence rejected path must propagate FailureFlags and [ClientEstimate] WarScoreBalance:\n{rejectRes.Feedback}");

            // Applied draft-only edit propagates WarScoreBalance and read-only reparations.
            var after = BuildForceDraftView(
                winnerWarScore: 50m,
                includedDemandCost: 20m,
                includedTerritoriesCost: 29m,
                submitFlags: "None",
                submitAllowed: true,
                mustIncludeDemands: false,
                includeSecondDemandExcluded: true,
                includeExploredUnselectedTerritory: true,
                submissionIncluded: false,
                submissionFlags: "None");
            after.Meta.SandboxFrame = live.Meta.SandboxFrame + 1;
            var terrAfter = after.Diplomacy.SurrenderPropositions[0].TerritoryTerms.First(t => t.TerritoryIndex == 11);
            terrAfter.Included = true;
            after.Diplomacy.SurrenderPropositions[0].IncludedTerritoryIndices.Add(11);
            var editCmd = new GameActionCommandDto
            {
                ActionId = "sr-edit",
                ActionType = "configure_surrender_terms",
                Parameters = new Dictionary<string, string>
                {
                    ["otherEmpireIndex"] = "2",
                    ["op"] = "force",
                    ["submit"] = "false",
                    ["territoryIndices"] = "11",
                    ["review"] = SurrenderSelection.Review(draft)
                }
            };
            var editRes = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                1, editCmd, new GameActionResultDto { Succeeded = true, OrderType = "OrderChangeSurrenderTerritoryState" }, live, after);
            Assert(editRes.Outcome == OrderOutcomeKind.Applied &&
                   editRes.Feedback.Contains("WarScoreBalance=49/50 (unused=1) [ClientEstimate]", StringComparison.Ordinal) &&
                   !editRes.Feedback.Contains("<= 5 window OK", StringComparison.Ordinal) &&
                   editRes.Feedback.Contains("(read-only)", StringComparison.Ordinal),
                $"SurrenderEvidence applied draft path must propagate [ClientEstimate] WarScoreBalance without '<= 5 window OK':\n{editRes.Feedback}");
        });

        run("MR08-P2-1: Zero dangling delegate_battle_to_ai references remain in production src/ code", () =>
        {
            string srcDir = Path.Combine(FindRepoRoot(), "src");
            var hits = new List<string>();
            foreach (string file in Directory.GetFiles(srcDir, "*.cs", SearchOption.AllDirectories))
            {
                string norm = file.Replace('\\', '/');
                if (norm.Contains("/Tests/", StringComparison.OrdinalIgnoreCase) ||
                    norm.Contains("/bin/", StringComparison.OrdinalIgnoreCase) ||
                    norm.Contains("/obj/", StringComparison.OrdinalIgnoreCase))
                    continue;
                string content = File.ReadAllText(file);
                if (content.Contains("delegate_battle_to_ai", StringComparison.Ordinal))
                    hits.Add(norm);
            }
            Assert(hits.Count == 0,
                "Production C# files still contain dangling delegate_battle_to_ai: " + string.Join(", ", hits));

            string cliSelfTest = File.ReadAllText(Path.Combine(srcDir, "HumankindArena.CliHost", "CliSelfTestCommand.cs"));
            Assert(cliSelfTest.Contains("ActionType = \"set_battle_ai_control\"", StringComparison.Ordinal) &&
                   cliSelfTest.Contains("[\"enabled\"] = \"true\"", StringComparison.Ordinal),
                "CliSelfTestCommand.cs must use set_battle_ai_control with enabled parameter.");

            string formatter = File.ReadAllText(Path.Combine(srcDir, "HumankindArena.OverlayHud", "ActionSummaryFormatter.cs"));
            Assert(formatter.Contains("case \"set_battle_ai_control\":", StringComparison.Ordinal),
                "ActionSummaryFormatter.cs must format set_battle_ai_control.");
        });

        run("MR08-P2-3: read_manual.topic specifies full canonical IDs and military:air defines [active]/[inactive] legend", () =>
        {
            var spec = TurnToolCatalog.AllSpecs["read_manual"];
            Assert(spec.ShortDescription.Contains("06_action_tools_and_protocol_reference", StringComparison.Ordinal) &&
                   spec.ShortDescription.Contains("not '06'", StringComparison.Ordinal),
                $"read_manual description must clarify full canonical IDs: '{spec.ShortDescription}'");

            using var doc = JsonDocument.Parse(JsonSerializer.Serialize(spec.OpenAiDefinition));
            var topicNode = doc.RootElement.GetProperty("function").GetProperty("parameters").GetProperty("properties").GetProperty("topic");
            string topicDesc = topicNode.GetProperty("description").GetString() ?? string.Empty;
            Assert(topicDesc.Contains("06_action_tools_and_protocol_reference", StringComparison.Ordinal) &&
                   topicDesc.Contains("not '06'", StringComparison.Ordinal),
                $"read_manual.topic description must clarify full canonical IDs: '{topicDesc}'");

            string[] schemaTopics = topicNode.GetProperty("enum").EnumerateArray()
                .Select(e => e.GetString() ?? string.Empty).ToArray();
            Assert(schemaTopics.SequenceEqual(ManualRepository.CanonicalTopics),
                "read_manual.topic enum must stay synced with ManualRepository.CanonicalTopics.");

            var vInline = BuildAirLegendView(cityCount: 2);
            string inlineAir = EnginePanelInspector.InspectPanel(vInline, "military", "air");
            Assert(inlineAir.Contains("[active]=selected spawn slot, [inactive]=built secondary slot", StringComparison.Ordinal) &&
                   inlineAir.Contains("AirportSpawnSites (0)", StringComparison.Ordinal),
                $"Inline military:air header must include [active]/[inactive] legend:\n{inlineAir}");
            string singleCityLine = inlineAir.Split('\n').FirstOrDefault(l => l.Contains("cityId=1002 ", StringComparison.Ordinal)) ?? string.Empty;
            Assert(!singleCityLine.Contains("[active]", StringComparison.Ordinal),
                $"Single-site city row must remain free of [active]: {singleCityLine}");

            var vHoisted = BuildAirLegendView(cityCount: 4);
            string hoistedAir = EnginePanelInspector.InspectPanel(vHoisted, "military", "air");
            Assert(hoistedAir.Contains("[active]=selected spawn slot, [inactive]=built secondary slot", StringComparison.Ordinal) &&
                   hoistedAir.Contains("- Airfields/Airports (0): none in native AirFields list", StringComparison.Ordinal) &&
                   hoistedAir.Contains("AirportSpawnSites", StringComparison.Ordinal),
                $"Hoisted military:air header must include [active]/[inactive] legend and native AirFields separation:\n{hoistedAir}");
        });
    }

    private static EmpireCompleteHumanView BuildForceDraftView(
        decimal winnerWarScore,
        decimal includedDemandCost,
        decimal includedTerritoriesCost,
        string submitFlags,
        bool submitAllowed = false,
        bool mustIncludeDemands = true,
        bool includeSecondDemandExcluded = false,
        bool includeExploredUnselectedTerritory = false,
        bool includeUnexploredUnselectedTerritory = false,
        bool submissionIncluded = false,
        string submissionFlags = "None",
        string bridgeVersion = "0.6.20")
    {
        var view = new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                GameId = "mr08-game",
                LoadId = "mr08-load",
                Turn = 356,
                EmpireIndex = 1,
                SandboxFrame = 100,
                NumberOfMajorEmpires = 3,
                BridgeVersion = bridgeVersion,
                KnownFameStandings = new List<FameStandingDto>
                {
                    new() { EmpireIndex = 1 },
                    new() { EmpireIndex = 2 }
                }
            },
            Map = new MapVisionState
            {
                ExploredTerritories = new List<TerritoryCompleteState>
                {
                    new() { TerritoryIndex = 10, Name = "AlphaTerr", OwnerEmpireIndex = 2 },
                    new() { TerritoryIndex = 11, Name = "BetaTerr", OwnerEmpireIndex = 2 }
                }
            },
            Economy = new EconomyAndResourcesState { MoneyStock = 5000f, MoneyStockExact = 5000m },
            EraAndCulture = new EraAndCultureState(),
            Religion = new ReligionCompleteState(),
            Technology = new TechnologyCompleteState(),
            Military = new MilitaryCompleteState(),
            Settlements = new List<SettlementCompleteState>(),
            Diplomacy = new DiplomacyCompleteState()
        };

        var rel = new MajorDiplomaticRelationDto
        {
            OtherEmpireIndex = 2,
            OtherEmpireName = "Empire 2",
            OtherIsAlive = true,
            IsAtWar = true,
            DiplomaticState = "War",
            WarScoreStatus = "Direct",
            WarStartingTurn = 340,
            WarInitiatorEmpireIndex = 1,
            MyWarSupport = 70f,
            TheirWarSupport = 0f,
            TheirWarSupportKnown = true,
            Conflict = new EmbassyConflictDto
            {
                ViewerEmpireIndex = 1,
                PartnerEmpireIndex = 2,
                RelationState = "War",
                EffectiveState = "War",
                SurrenderSlotsRead = true
            },
            AvailableActions = new List<DiplomaticActionOptionDto>
            {
                new()
                {
                    Action = "ProposeToSurrender",
                    IsAvailable = false,
                    CanAfford = false,
                    FailureFlags = "WrongDiplomaticAction"
                },
                new()
                {
                    Action = "DeclareSurrender",
                    IsAvailable = submitAllowed,
                    CanAfford = submitAllowed,
                    FailureFlags = submitFlags
                },
                new()
                {
                    Action = "CancelSurrenderProposition",
                    IsAvailable = true,
                    CanAfford = true,
                    FailureFlags = "None"
                }
            }
        };
        view.Diplomacy.MajorRelations.Add(rel);

        view.Diplomacy.Demands.Add(new DemandDto
        {
            Index = 0,
            InitiatorEmpireIndex = 1,
            TargetEmpireIndex = 2,
            GrievanceType = "BorderViolation",
            Status = "Valid",
            TargetTerritoryIndex = 10,
            TargetGainType = "Territory",
            TargetGainParamName = "10",
            GrievanceCount = 2,
            TurnCreated = 330
        });

        var demandTerms = new List<SurrenderDemandTermDto>
        {
            new()
            {
                DemandIndex = 0,
                Included = true,
                GrievanceType = "BorderViolation",
                CurrentStatus = "Valid",
                CurrentValidity = true,
                DemandGainType = "Territory",
                TargetTerritoryIndex = 10,
                TargetGainParamName = "10",
                NumberOfGrievances = 2,
                WarCostPerGrievance = 10f,
                WarCostPerGrievanceExact = 10m,
                ClaimCreated = 330
            }
        };

        decimal overallDemandCost = includedDemandCost;
        if (includeSecondDemandExcluded)
        {
            view.Diplomacy.Demands.Add(new DemandDto
            {
                Index = 1,
                InitiatorEmpireIndex = 1,
                TargetEmpireIndex = 2,
                GrievanceType = "ReligiousOppression",
                Status = "Valid",
                TargetTerritoryIndex = -1,
                TargetGainType = "Money",
                TargetGainParamName = "100",
                MoneyValue = 100f,
                MoneyValueExact = 100m,
                GrievanceCount = 1,
                TurnCreated = 335
            });
            demandTerms.Add(new SurrenderDemandTermDto
            {
                DemandIndex = 1,
                Included = false,
                GrievanceType = "ReligiousOppression",
                CurrentStatus = "Valid",
                CurrentValidity = true,
                DemandGainType = "Money",
                TargetTerritoryIndex = -1,
                TargetGainParamName = "100",
                MoneyPerGrievance = 100f,
                MoneyPerGrievanceExact = 100m,
                NumberOfGrievances = 1,
                WarCostPerGrievance = 4f,
                WarCostPerGrievanceExact = 4m,
                ClaimCreated = 335
            });
            overallDemandCost += 4m;
        }

        var terrTerms = new List<SurrenderTerritoryTermDto>
        {
            new()
            {
                TerritoryIndex = 10,
                Included = true,
                WarCost = (float)includedTerritoriesCost,
                WarCostExact = includedTerritoriesCost,
                Connectivity = "Direct",
                FailureFlags = "None"
            }
        };
        if (includeExploredUnselectedTerritory)
        {
            terrTerms.Add(new SurrenderTerritoryTermDto
            {
                TerritoryIndex = 11,
                Included = false,
                WarCost = 5f,
                WarCostExact = 5m,
                Connectivity = "Direct",
                FailureFlags = "None"
            });
        }
        if (includeUnexploredUnselectedTerritory)
        {
            terrTerms.Add(new SurrenderTerritoryTermDto
            {
                TerritoryIndex = 99,
                Included = false,
                WarCost = 5f,
                WarCostExact = 5m,
                Connectivity = "Direct",
                FailureFlags = "None"
            });
        }

        view.Diplomacy.SurrenderPropositions.Add(new SurrenderPropositionDto
        {
            OfferReference = new string('a', 64),
            WinnerEmpireIndex = 1,
            LoserEmpireIndex = 2,
            EmpireToFill = 1,
            EditorSlot = "ForcedOtherToSurrenderProposition",
            ReceivesEdits = true,
            IncludedTermsComplete = true,
            Status = "None",
            WinnerWarScore = (float)winnerWarScore,
            WinnerWarScoreExact = winnerWarScore,
            OverallDemandCost = (float)overallDemandCost,
            OverallDemandCostExact = overallDemandCost,
            IncludedDemandCost = (float)includedDemandCost,
            IncludedDemandCostExact = includedDemandCost,
            IncludedTerritoriesCost = (float)includedTerritoriesCost,
            IncludedTerritoriesCostExact = includedTerritoriesCost,
            MustIncludeDemands = mustIncludeDemands,
            MoneyRetributionIncluded = false,
            MoneyRetributionCount = 0,
            MoneyRetributionGainPer = 100f,
            MoneyRetributionGainPerExact = 100m,
            MoneyRetributionWarCostPer = 10f,
            MoneyRetributionWarCostPerExact = 10m,
            SubmissionIncluded = submissionIncluded,
            SubmissionWarCost = 6f,
            SubmissionWarCostExact = 6m,
            SubmissionFailureFlags = submissionFlags,
            IncludedTerritoryIndices = new List<int> { 10 },
            TerritoryTerms = terrTerms,
            DemandTerms = demandTerms
        });
        return view;
    }

    private static EmpireCompleteHumanView BuildAirLegendView(int cityCount)
    {
        var view = new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                GameId = "mr08-air",
                LoadId = "mr08-air-load",
                Turn = 356,
                EmpireIndex = 0,
                SandboxFrame = 10,
                WorldWidth = 100,
                WorldHeight = 50,
                BridgeVersion = "0.6.20"
            },
            Map = new MapVisionState { TotalWorldTiles = 5000 },
            Economy = new EconomyAndResourcesState(),
            EraAndCulture = new EraAndCultureState(),
            Religion = new ReligionCompleteState(),
            Technology = new TechnologyCompleteState(),
            Military = new MilitaryCompleteState(),
            Settlements = new List<SettlementCompleteState>(),
            Diplomacy = new DiplomacyCompleteState()
        };
        int siloA = 9 * 100 + 69;
        int siloB = 9 * 100 + 72;
        int singleAir = 8 * 100 + 12;
        view.Military.MissileSiloTileIndices.Add(siloA);
        view.Military.MissileSiloTileIndices.Add(siloB);
        view.Settlements.Add(new SettlementCompleteState
        {
            SettlementGuid = 1001UL,
            Name = "Carthage",
            Status = "City",
            UnitSpawnSlots = new List<UnitSpawnSlotDto>
            {
                new() { UnitSpawnType = "Missile", TileIndex = siloA, HasSpawnPoint = true }
            },
            Districts = new List<DistrictCompleteState>
            {
                new() { DistrictGuid = 11UL, DefinitionName = "Extension_Base_MissileSilo", TileIndex = siloA, Status = "Normal" },
                new() { DistrictGuid = 12UL, DefinitionName = "Extension_Base_MissileSilo", TileIndex = siloB, Status = "Normal" },
                new() { DistrictGuid = 13UL, DefinitionName = "Extension_Base_Airport", TileIndex = 19 * 100 + 66, Status = "Normal" }
            }
        });
        view.Settlements.Add(new SettlementCompleteState
        {
            SettlementGuid = 1002UL,
            Name = "SingleAirCity",
            Status = "City",
            UnitSpawnSlots = new List<UnitSpawnSlotDto>
            {
                new() { UnitSpawnType = "Air", TileIndex = singleAir, HasSpawnPoint = true }
            },
            Districts = new List<DistrictCompleteState>
            {
                new() { DistrictGuid = 14UL, DefinitionName = "Extension_Base_Airfield", TileIndex = singleAir, Status = "Normal" }
            }
        });
        for (int i = 2; i < cityCount; i++)
        {
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 1001UL + (ulong)i,
                Name = $"City{i}",
                Status = "City"
            });
        }
        return view;
    }

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                Directory.Exists(Path.Combine(dir.FullName, "src")))
                return dir.FullName;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln from " + AppContext.BaseDirectory);
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("MR08 assertion failed: " + message);
    }
}
