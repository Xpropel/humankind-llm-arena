using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static class DeepRound13BExpansionLeverageGrievanceCostsTests
{
    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                Directory.Exists(Path.Combine(dir.FullName, "src")))
                return dir.FullName;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln root from test base directory.");
    }

    private static string StripCSharpComments(string source)
    {
        var sb = new StringBuilder(source.Length);
        bool inLine = false, inBlock = false, inStr = false, inVerbatim = false, inChar = false;
        for (int i = 0; i < source.Length; i++)
        {
            char c = source[i];
            char next = i + 1 < source.Length ? source[i + 1] : '\0';
            if (inLine)
            {
                if (c == '\n') { inLine = false; sb.Append(c); }
                continue;
            }
            if (inBlock)
            {
                if (c == '*' && next == '/') { inBlock = false; i++; }
                else if (c == '\n') sb.Append(c);
                continue;
            }
            if (inVerbatim)
            {
                sb.Append(c);
                if (c == '"' && next == '"') { sb.Append(next); i++; }
                else if (c == '"') inVerbatim = false;
                continue;
            }
            if (inStr)
            {
                sb.Append(c);
                if (c == '\\' && next != '\0') { sb.Append(next); i++; }
                else if (c == '"') inStr = false;
                continue;
            }
            if (inChar)
            {
                sb.Append(c);
                if (c == '\\' && next != '\0') { sb.Append(next); i++; }
                else if (c == '\'') inChar = false;
                continue;
            }
            if (c == '/' && next == '/') { inLine = true; i++; continue; }
            if (c == '/' && next == '*') { inBlock = true; i++; continue; }
            if (c == '@' && next == '"') { inVerbatim = true; sb.Append(c); sb.Append(next); i++; continue; }
            if (c == '"') { inStr = true; sb.Append(c); continue; }
            if (c == '\'') { inChar = true; sb.Append(c); continue; }
            sb.Append(c);
        }
        return sb.ToString();
    }

    private static MethodInfo GetFollowupMethod(string name) =>
        typeof(EnginePanelInspector).Assembly
            .GetType("HumankindArena.CliHost.V065FollowupRenderFacts", throwOnError: true)!
            .GetMethod(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
        ?? throw new MissingMethodException($"V065FollowupRenderFacts.{name} not found.");

    private static string InvokeEmbassyOptions(MajorDiplomaticRelationDto rel, bool verbose, EmpireCompleteHumanView? view) =>
        (string)GetFollowupMethod("FormatDiplomacyEmbassyOptions").Invoke(null, new object?[] { rel, verbose, view })!;

    private static string InvokeGrievanceRow(GrievanceOpportunityDto op, bool verbose, bool live, EmpireCompleteHumanView? view) =>
        (string)GetFollowupMethod("FormatGrievanceOpportunityRow").Invoke(null, new object?[] { op, verbose, live, view })!;

    private static EmpireCompleteHumanView BuildBaseView(bool? expansionActive, int viewer = 0, int partner = 1, int turn = 356)
    {
        var view = new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.17",
                GameId = "game-r13b",
                LoadId = "load-r13b",
                SandboxFrame = 4560,
                Turn = turn,
                WorldWidth = 50,
                WorldHeight = 40,
                WorldWrap = true,
                EmpireIndex = viewer,
                EmpireName = $"Empire{viewer}",
                NumberOfMajorEmpires = 4,
                IsAlive = true,
                KnownFameStandings = new List<FameStandingDto>
                {
                    new() { EmpireIndex = viewer, EmpireName = "Turks", IsSelf = true, IsAlive = true },
                    new() { EmpireIndex = partner, EmpireName = "Egyptians", IsSelf = false, IsAlive = true }
                }
            },
            EraAndCulture = new EraAndCultureState
            {
                CurrentEraIndex = 6,
                CurrentFactionName = "Civilization_Era6_Turks",
                CurrentFactionLocalizedName = "Turks"
            },
            Diplomacy = new DiplomacyCompleteState
            {
                ExpansionActive = expansionActive,
                HasConsulate = false,
                GrievanceViewerEmpireIndex = viewer
            }
        };
        return view;
    }

    private static MajorDiplomaticRelationDto BuildRelationWithDeadLeverageAndBribe(int partner = 1)
    {
        var actions = new List<LeverageActionDto>();
        for (int i = 0; i < 15; i++)
        {
            actions.Add(new LeverageActionDto
            {
                Name = i == 0 ? "LeverageReduceWarScore" : $"LeverageDeadAction{i}",
                IsAvailable = false,
                FailureFlags = "InitiatorHasNoFunctionalConsulat, NotEnoughLeveragePoints",
                LeveragePointCost = 5f,
                LeveragePointCostExact = 5m,
                Value = -10f,
                ValueExact = -10m,
                DurationTurns = 5
            });
        }
        return new MajorDiplomaticRelationDto
        {
            OtherEmpireIndex = partner,
            OtherEmpireName = "Egyptians",
            OtherFactionName = "Civilization_Era1_Egypt",
            OtherEraIndex = 6,
            OtherIsAlive = true,
            IsFullyKnown = true,
            DiplomaticState = "Peace",
            IsAtWar = false,
            LeverageActions = actions,
            BribeCosts = new List<BribeCostDto>
            {
                new() { CostKind = "TreatyType", Name = "Alliance", Index = 1, Cost = 250f, CostExact = 250m }
            },
            InstantMoraleGainByLeverageActionReduceWar = -10f,
            RenounceGrievanceLeveragePoint = 5f,
            RenounceGrievanceLeveragePointExact = 5m
        };
    }

    public static void Run(Action<string, Action> runTest)
    {
        runTest("DeepR13B-1: ExpansionActive == false suppresses Leverage actions, ReduceWarMorale, and RenounceGrievanceLP with clear Together We Rule banner, while true and null keep Leverage intact", () =>
        {
            var disabledView = BuildBaseView(expansionActive: false);
            var rel = BuildRelationWithDeadLeverageAndBribe(partner: 1);
            disabledView.Diplomacy.MajorRelations = new List<MajorDiplomaticRelationDto> { rel };

            string dipPanelOff = EnginePanelInspector.InspectPanel(disabledView, "diplomacy", "1");
            Assert(dipPanelOff.Contains("Diplomacy Expansion (*Together We Rule*) DISABLED in this match", StringComparison.Ordinal) &&
                   dipPanelOff.Contains("Consulates, Agents, Leverage actions, and International Congress are permanently inactive", StringComparison.Ordinal) &&
                   dipPanelOff.Contains("base-game diplomacy, grievances, demands, treaties, and wars remain active", StringComparison.Ordinal),
                $"ExpansionActive==false must print clear Together We Rule disabled banner:\n{dipPanelOff}");
            Assert(!dipPanelOff.Contains("Leverage=[", StringComparison.Ordinal) &&
                   !dipPanelOff.Contains("InitiatorHasNoFunctionalConsulat", StringComparison.Ordinal) &&
                   !dipPanelOff.Contains("LeverageDeadAction", StringComparison.Ordinal) &&
                   !dipPanelOff.Contains("ReduceWarMorale=", StringComparison.Ordinal) &&
                   !dipPanelOff.Contains("RenounceGrievanceLP=", StringComparison.Ordinal) &&
                   dipPanelOff.Contains("Bribes=[TreatyType:Alliance=250 Money]", StringComparison.Ordinal),
                $"ExpansionActive==false must suppress all dead Leverage actions and scalars while preserving base-game Bribes:\n{dipPanelOff}");

            // Compact prompt path (verbose: false) also suppresses LeverageActions=15(none usable now), ReduceWarMorale, RenounceGrievanceLP.
            string compactOff = InvokeEmbassyOptions(rel, verbose: false, disabledView);
            Assert(!compactOff.Contains("Leverage", StringComparison.Ordinal) &&
                   !compactOff.Contains("ReduceWarMorale", StringComparison.Ordinal) &&
                   !compactOff.Contains("RenounceGrievanceLP", StringComparison.Ordinal) &&
                   compactOff.Contains("Bribes=[Alliance=250 Money]", StringComparison.Ordinal),
                $"Compact embassy options must suppress Leverage/scalars when ExpansionActive==false. Got: {compactOff}");

            // Without bribes and with ExpansionActive==false, embassy options collapse completely to empty.
            rel.BribeCosts.Clear();
            Assert(InvokeEmbassyOptions(rel, verbose: true, disabledView).Length == 0 &&
                   InvokeEmbassyOptions(rel, verbose: false, disabledView).Length == 0,
                "With no bribes and ExpansionActive==false, FormatDiplomacyEmbassyOptions must return empty.");

            // ExpansionActive == true and ExpansionActive == null MUST keep Leverage actions and scalars intact.
            foreach (bool? activeState in new bool?[] { true, null })
            {
                var v = BuildBaseView(expansionActive: activeState);
                var r = BuildRelationWithDeadLeverageAndBribe(partner: 1);
                v.Diplomacy.MajorRelations = new List<MajorDiplomaticRelationDto> { r };
                string panel = EnginePanelInspector.InspectPanel(v, "diplomacy", "1");
                string compact = InvokeEmbassyOptions(r, verbose: false, v);
                Assert(panel.Contains("Leverage=[LeverageReduceWarScore(BLOCKED(InitiatorHasNoFunctionalConsulat, NotEnoughLeveragePoints)", StringComparison.Ordinal) &&
                       panel.Contains("ReduceWarMorale=-10", StringComparison.Ordinal) &&
                       panel.Contains("RenounceGrievanceLP=+5", StringComparison.Ordinal) &&
                       !panel.Contains("DISABLED in this match", StringComparison.Ordinal) &&
                       compact.Contains("LeverageActions=15(none usable now)", StringComparison.Ordinal) &&
                       compact.Contains("ReduceWarMorale=-10", StringComparison.Ordinal),
                    $"ExpansionActive=={activeState?.ToString() ?? "null"} must keep Leverage actions and scalars intact:\n{panel}");
            }
        });

        runTest("DeepR13B-2: Live CreateDemand/RenounceGrievance print Cost=0 (free) (never Cost=unknown or legacy Cost=99) and suppress LP gain=0 when expansion disabled or on CreateDemand", () =>
        {
            var disabledView = BuildBaseView(expansionActive: false);
            var enabledView = BuildBaseView(expansionActive: true);
            var demandOp = new GrievanceOpportunityDto
            {
                Action = "CreateDemand",
                GrievanceIndex = 7,
                GrievanceType = "BorderFriction",
                IsAvailable = true,
                FailureFlags = "None",
                Cost = 99f,
                LeveragePointGain = 0f,
                LeveragePointGainExact = 0m,
                TurnObserved = 356,
                HasMoralPreview = true,
                MoralGain = 10f,
                MoralGainExact = 10m,
                OtherMoralGain = -5f,
                OtherMoralGainExact = -5m,
                NumberOfUsableGrievances = 1
            };
            var renounceZeroLp = new GrievanceOpportunityDto
            {
                Action = "RenounceGrievance",
                GrievanceIndex = 7,
                GrievanceType = "BorderFriction",
                IsAvailable = true,
                FailureFlags = "None",
                Cost = 99f,
                LeveragePointGain = 0f,
                LeveragePointGainExact = 0m,
                TurnObserved = 356,
                HasMoralPreview = true,
                MoralGain = -5f,
                MoralGainExact = -5m,
                OtherMoralGain = 5f,
                OtherMoralGainExact = 5m,
                NumberOfUsableGrievances = 1
            };
            var renouncePositiveLp = new GrievanceOpportunityDto
            {
                Action = "RenounceGrievance",
                GrievanceIndex = 7,
                GrievanceType = "BorderFriction",
                IsAvailable = true,
                FailureFlags = "None",
                Cost = 99f,
                LeveragePointGain = 10f,
                LeveragePointGainExact = 10m,
                TurnObserved = 356,
                HasMoralPreview = true,
                MoralGain = -5f,
                MoralGainExact = -5m,
                OtherMoralGain = 5f,
                OtherMoralGainExact = 5m,
                NumberOfUsableGrievances = 1
            };

            // Expansion disabled: both CreateDemand and RenounceGrievance show Cost=0 (free), never Cost=99/Cost=unknown, and suppress LP gain=0.
            string demandOff = InvokeGrievanceRow(demandOp, verbose: true, live: true, disabledView);
            string renounceOff = InvokeGrievanceRow(renounceZeroLp, verbose: true, live: true, disabledView);
            Assert(demandOff.Contains("Cost=0 (free)", StringComparison.Ordinal) &&
                   !demandOff.Contains("Cost=99", StringComparison.Ordinal) &&
                   !demandOff.Contains("Cost=unknown", StringComparison.Ordinal) &&
                   !demandOff.Contains("LP gain=", StringComparison.Ordinal),
                $"CreateDemand with ExpansionActive==false must show Cost=0 (free) and omit LP gain=0. Got: {demandOff}");
            Assert(renounceOff.Contains("Cost=0 (free)", StringComparison.Ordinal) &&
                   !renounceOff.Contains("Cost=99", StringComparison.Ordinal) &&
                   !renounceOff.Contains("Cost=unknown", StringComparison.Ordinal) &&
                   !renounceOff.Contains("LP gain=", StringComparison.Ordinal),
                $"RenounceGrievance with ExpansionActive==false must show Cost=0 (free) and omit LP gain=0. Got: {renounceOff}");

            // Expansion enabled: CreateDemand still omits LP gain=0; RenounceGrievance preserves positive LP gain=10 and native 0.
            string demandOn = InvokeGrievanceRow(demandOp, verbose: true, live: true, enabledView);
            string renounceOnPos = InvokeGrievanceRow(renouncePositiveLp, verbose: true, live: true, enabledView);
            string renounceOnZero = InvokeGrievanceRow(renounceZeroLp, verbose: true, live: true, enabledView);
            Assert(demandOn.Contains("Cost=0 (free)", StringComparison.Ordinal) &&
                   !demandOn.Contains("LP gain=0", StringComparison.Ordinal),
                $"CreateDemand must suppress LP gain=0 even when expansion is active. Got: {demandOn}");
            Assert(renounceOnPos.Contains("Cost=0 (free)", StringComparison.Ordinal) &&
                   !renounceOnPos.Contains("Cost=99", StringComparison.Ordinal) &&
                   renounceOnPos.Contains("LP gain=10", StringComparison.Ordinal),
                $"RenounceGrievance with ExpansionActive==true must keep LP gain=10 and Cost=0 (free). Got: {renounceOnPos}");
            Assert(renounceOnZero.Contains("Cost=0 (free)", StringComparison.Ordinal) &&
                   renounceOnZero.Contains("LP gain=0", StringComparison.Ordinal),
                $"RenounceGrievance with ExpansionActive==true must preserve native 0 LP gain. Got: {renounceOnZero}");

            // End-to-end diplomacy panel check (live snapshot with BridgeVersion 0.6.17).
            disabledView.Diplomacy.Grievances = new List<GrievanceDto>
            {
                new() { Index = 7, Status = "Active", AggrievedEmpireIndex = 0, OffenderEmpireIndex = 1, TurnCreated = 356, GrievanceType = "BorderFriction", LinkedDemandIndex = -1 }
            };
            var rel = BuildRelationWithDeadLeverageAndBribe(partner: 1);
            rel.GrievanceOpportunities = new List<GrievanceOpportunityDto>
            {
                demandOp,
                new() { Action = "RenounceGrievance", GrievanceIndex = 7, GrievanceType = "BorderFriction", IsAvailable = true, FailureFlags = "None", Cost = 99f, TurnObserved = 356, NumberOfUsableGrievances = 1 }
            };
            disabledView.Diplomacy.MajorRelations = new List<MajorDiplomaticRelationDto> { rel };
            string dipPanel = EnginePanelInspector.InspectPanel(disabledView, "diplomacy", "1");
            Assert(dipPanel.Contains("Cost=0 (free)", StringComparison.Ordinal) &&
                   !dipPanel.Contains("Cost=unknown", StringComparison.Ordinal) &&
                   !dipPanel.Contains("Cost=99", StringComparison.Ordinal) &&
                   !dipPanel.Contains("LP gain=0", StringComparison.Ordinal),
                $"Diplomacy panel must render Cost=0 (free) without Cost=unknown/Cost=99/LP gain=0:\n{dipPanel}");

            // Unrecognized future action still fails closed to Cost=unknown; legacy non-live explicit cost preserved.
            var unknownAction = new GrievanceOpportunityDto { Action = "FutureCustomAction", GrievanceIndex = 9, Cost = 99f, IsAvailable = true };
            Assert(InvokeGrievanceRow(unknownAction, verbose: true, live: true, enabledView).Contains("Cost=unknown", StringComparison.Ordinal),
                "Unrecognized live grievance action must still fail closed to Cost=unknown.");
            Assert(InvokeGrievanceRow(unknownAction, verbose: true, live: false, enabledView).Contains("Cost=99", StringComparison.Ordinal),
                "Legacy non-live snapshot with explicit Cost must remain backward compatible.");
        });

        runTest("DeepR13B-3: LateTelemetryInlineSummaries tags AgentCap=0/4 (Diplomacy expansion disabled) cleanly while keeping enabled/null verbatim and preserving FormatAgentSlotsSummary", () =>
        {
            var view = BuildBaseView(expansionActive: false);
            view.Meta.EmpireInfo = new EmpireInfoExtraDto
            {
                CurrentAgentCount = 0f,
                CurrentAgentCountExact = 0m,
                OverallAgentCount = 0f,
                OverallAgentCountExact = 0m
            };
            view.LateWarTelemetry = new LateWarTelemetryDto
            {
                ViewerEmpireIndex = 0,
                Turn = 356,
                SandboxFrame = 4560,
                OwnAirInfrastructure = new OwnAirInfrastructureDto { AirFieldsInProgressCount = 0 },
                TerritoryAirPatrols = new List<TerritoryAirPatrolDto>(),
                OwnAgentCap = new AgentCapSummaryDto { AgentCountingTowardHardCap = 0m, AgentHardCap = 4m },
                OwnStealthIntelSightings = new List<StealthIntelSightingDto>(),
                OwnArmyStatuses = new List<EntityActiveStatusesDto>()
            };

            string inlineOff = LateTelemetryInlineSummaries.FormatMilitaryLateWarSummary(view);
            string milPanelOff = EnginePanelInspector.InspectPanel(view, "military", null);
            Assert(inlineOff.Contains("AgentCap=`0/4` (Diplomacy expansion disabled),", StringComparison.Ordinal) &&
                   milPanelOff.Contains("AgentCap=`0/4` (Diplomacy expansion disabled),", StringComparison.Ordinal),
                $"Military inline telemetry must tag AgentCap=`0/4` (Diplomacy expansion disabled) when ExpansionActive==false:\n{inlineOff}");

            // Preserve FormatAgentSlotsSummary existing substring verbatim (DeepRound02C contract).
            string econOff = EnginePanelInspector.InspectPanel(view, "economy", null);
            Assert(econOff.Contains("Agents=`0/0` (active slots; AgentHardCap=`4`; espionage/consulate slots inactive)", StringComparison.Ordinal),
                $"FormatAgentSlotsSummary contract must remain untouched:\n{econOff}");

            // Enabled and null matches keep exact verbatim AgentCap without disabled tag.
            view.LateWarTelemetry.OwnAgentCap.AgentCountingTowardHardCap = 2m;
            foreach (bool? activeState in new bool?[] { true, null })
            {
                view.Diplomacy.ExpansionActive = activeState;
                string inlineOn = LateTelemetryInlineSummaries.FormatMilitaryLateWarSummary(view);
                Assert(inlineOn.Contains("AgentCap=`2/4`, StealthIntelSightings=`0`", StringComparison.Ordinal) &&
                       !inlineOn.Contains("Diplomacy expansion disabled", StringComparison.Ordinal),
                    $"ExpansionActive=={activeState?.ToString() ?? "null"} must keep AgentCap verbatim:\n{inlineOn}");
            }

            // Wrong-seat LateWarTelemetry must stay silent.
            view.Diplomacy.ExpansionActive = false;
            view.LateWarTelemetry.ViewerEmpireIndex = 2;
            Assert(LateTelemetryInlineSummaries.FormatMilitaryLateWarSummary(view).Length == 0,
                "Wrong-seat LateWarTelemetry must return empty string.");
        });

        runTest("DeepR13B-4: LateWarTelemetryPanels notes Diplomacy expansion disabled and omits dead LevPerFlawlessBattleWin/LevActionCostMult while keeping enabled/null/2-arg verbatim", () =>
        {
            var data = new LateWarTelemetryDto
            {
                ViewerEmpireIndex = 0,
                Turn = 356,
                OwnAgentCap = new AgentCapSummaryDto
                {
                    AgentHardCap = 4m,
                    AgentCountingTowardHardCap = 0m,
                    OverallQueuedAgent = 0m,
                    StealthDetectionGlobalBonusExact = 0m,
                    BonusSciencePerIntelCollectExact = 50m,
                    BonusInfluencePerIntelCollectExact = null,
                    BonusLeveragePerBattleWinWithoutLossExact = 0m,
                    LeverageActionCostMultiplierExact = 1m
                }
            };

            var disabledView = BuildBaseView(expansionActive: false);
            var sbOff = new StringBuilder();
            LateWarTelemetryPanels.AppendStealthIntelAndSurveillance(sbOff, data, disabledView);
            string textOff = sbOff.ToString();
            Assert(textOff.Contains("Agent Cap & Stealth**: HardCap=`4`, Counted=`0`, Queued=`0`, GlobalStealthDetectBonus=`0` (Diplomacy expansion disabled — Agents & Leverage inactive)", StringComparison.Ordinal) &&
                   textOff.Contains("Intel Modifiers: SciPerIntel=`50`, InfPerIntel=`unknown`", StringComparison.Ordinal) &&
                   !textOff.Contains("LevPerFlawlessBattleWin", StringComparison.Ordinal) &&
                   !textOff.Contains("LevActionCostMult", StringComparison.Ordinal),
                $"ExpansionActive==false must note disabled expansion and omit dead Leverage modifiers:\n{textOff}");

            // ExpansionActive == true, null, and legacy 2-arg overload remain verbatim with Leverage modifiers.
            var enabledView = BuildBaseView(expansionActive: true);
            var nullView = BuildBaseView(expansionActive: null);
            foreach (var testCase in new (string Label, Action<StringBuilder> Invoke)[]
                     {
                         ("ExpansionActive=true", sb => LateWarTelemetryPanels.AppendStealthIntelAndSurveillance(sb, data, enabledView)),
                         ("ExpansionActive=null", sb => LateWarTelemetryPanels.AppendStealthIntelAndSurveillance(sb, data, nullView)),
                         ("2-arg overload", sb => LateWarTelemetryPanels.AppendStealthIntelAndSurveillance(sb, data))
                     })
            {
                var sb = new StringBuilder();
                testCase.Invoke(sb);
                string text = sb.ToString();
                Assert(text.Contains("HardCap=`4`, Counted=`0`, Queued=`0`, GlobalStealthDetectBonus=`0`", StringComparison.Ordinal) &&
                       !text.Contains("Diplomacy expansion disabled", StringComparison.Ordinal) &&
                       text.Contains("Intel/Leverage Modifiers: SciPerIntel=`50`, InfPerIntel=`unknown`, LevPerFlawlessBattleWin=`0`, LevActionCostMult=`1`", StringComparison.Ordinal),
                    $"{testCase.Label} must preserve verbatim Agent Cap & Intel/Leverage Modifiers:\n{text}");
            }
        });

        runTest("DeepR13B-5: The bridge reads leverage only for a positively identified expansion and keeps base diplomacy independent", () =>
        {
            string root = FindRepoRoot();
            string relFactsPath = Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "DiplomacyRelationFacts.cs");
            Assert(File.Exists(relFactsPath), "DiplomacyRelationFacts.cs must exist.");
            string code = StripCSharpComments(File.ReadAllText(relFactsPath));

            string extraction = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge",
                "Extractors", "DiplomacyAndMinorExtractor.cs")));
            Assert(extraction.Contains("dip.ExpansionActive=ConsulateFacts.Expansion()", StringComparison.Ordinal) &&
                   extraction.Contains("FillViewerEmbassyFacts(relDto, emb, gameSnap.Turn, dip.ExpansionActive)", StringComparison.Ordinal) &&
                   !extraction.Contains("emb.LeverageActionPointStock", StringComparison.Ordinal) &&
                   code.Contains("if (expansionActive == true)", StringComparison.Ordinal) &&
                   code.Contains("dto.MyLeverageStockExact = NativeValue.ExactPrice(emb.LeverageActionPointStock)", StringComparison.Ordinal) &&
                   code.Contains("dto.MyLeverageStock = NativeValue.Price(emb.LeverageActionPointStock)", StringComparison.Ordinal) &&
                   code.Contains("FillLeverageActions(dto, emb, currentTurn);", StringComparison.Ordinal) &&
                   code.Contains("FillBribeCosts(dto, emb);", StringComparison.Ordinal) &&
                   code.Contains("FillGrievanceOpportunities(dto, emb);", StringComparison.Ordinal) &&
                   code.Contains("bool expansionDisabled = expansionActive != true;", StringComparison.Ordinal),
                "Leverage must require a verified expansion in the same snapshot. Unknown is not active.");

            Assert(!code.Contains("LocalEmpire", StringComparison.OrdinalIgnoreCase) &&
                   !code.Contains("EffectMapper", StringComparison.OrdinalIgnoreCase),
                "DiplomacyRelationFacts.cs must contain zero LocalEmpire or EffectMapper references.");
        });

        runTest("DeepR13B-6: Round 13B source hygiene, zero LocalEmpire/EffectMapper, and strict line caps across all owned files", () =>
        {
            string root = FindRepoRoot();
            (string RelPath, int MaxLines, bool CheckForbidden)[] ownedFiles =
            {
                ("src/HumankindLLMBridge/Extractors/DiplomacyRelationFacts.cs", 980, true),
                ("src/HumankindArena.CliHost/Panels/V065FollowupRenderFacts.cs", 975, true),
                ("src/HumankindArena.CliHost/Panels/ConsulatePanel.cs", 400, true),
                ("src/HumankindArena.CliHost/Panels/LateTelemetryInlineSummaries.cs", 980, true),
                ("src/HumankindArena.CliHost/Panels/LateWarTelemetryPanels.cs", 650, true),
                ("src/HumankindArena.Orchestrator/Tests/GrievanceLiveTests.cs", 980, false),
                ("src/HumankindArena.Orchestrator/Tests/SocietyNativeFieldTests.cs", 980, false),
                ("src/HumankindArena.Orchestrator/Tests/DeepRound13BExpansionLeverageGrievanceCostsTests.cs", 980, false)
            };

            foreach (var (relPath, maxLines, checkForbidden) in ownedFiles)
            {
                string fullPath = Path.Combine(root, relPath.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(fullPath), $"Owned file missing: {relPath}");
                string[] lines = File.ReadAllLines(fullPath);
                Assert(lines.Length > 0 && lines.Length <= maxLines,
                    $"Owned file {relPath} has {lines.Length} lines (strict cap <= {maxLines}).");
                if (checkForbidden)
                {
                    string raw = string.Join("\n", lines);
                    Assert(!raw.Contains("LocalEmpire", StringComparison.OrdinalIgnoreCase) &&
                           !raw.Contains("EffectMapper", StringComparison.OrdinalIgnoreCase),
                        $"Owned file {relPath} must contain zero LocalEmpire or EffectMapper references.");
                }
            }
        });
    }
}
