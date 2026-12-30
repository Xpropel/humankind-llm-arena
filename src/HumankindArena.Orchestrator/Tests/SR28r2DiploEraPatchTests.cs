using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator
{
    /// <summary>
    /// SR-28r2 Diplomacy / MapPing / Elimination closure suite (diplo-era-eng):
    /// - SR28r2-DiploEra-1 (SR28-A llm_calls:263): BuildAuditParsedSummary counts map_ping in Commands
    ///   (CommandCount=1) while keeping read-only map_* lenses in ConsultManualTopics (CommandCount=0).
    /// - SR28r2-DiploEra-2 (SR28-A BF#7): map_ping content schema exposes Defense|Offense|Desire statically
    ///   and narrows dynamically from live MapPings.Contents.
    /// - SR28r2-DiploEra-3 (SR28-A BF#1): OccupationReading.Alert lists CheckEliminationCountdownFor
    ///   pause/stop evaluation conditions without hardcoded turn timers.
    /// - SR28r2-DiploEra-4 (SR28-A BF#4): SurrenderBalance.DraftStatus surfaces live pre-submit
    ///   InfluenceCostExact on both sendable and blocked/reverted drafts, omitting when null.
    /// - SR28r2-DiploEra-5: Line caps (incl. DemandResponses.cs &lt;= 400L), exact EOL, 0 BOM, 0 secrets, 0 *.py.
    /// </summary>
    public static class SR28r2DiploEraPatchTests
    {
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        public static void Register(Action<string, Action> run)
        {
            run("SR28r2-DiploEra-1 (SR28-A llm_calls:263): BuildAuditParsedSummary counts map_ping in Commands while keeping map_city read-only", () =>
            {
                var method = typeof(EmpireTurnToolSession).GetMethod("BuildAuditParsedSummary", BindingFlags.NonPublic | BindingFlags.Static);
                Assert(method != null, "BuildAuditParsedSummary method not found on EmpireTurnToolSession.");

                var mixed = new LlmStreamCallResult
                {
                    Succeeded = true,
                    ToolCalls = new List<LlmToolCall>
                    {
                        new() { Id = "c1", Name = "map_ping", ArgumentsJson = """{"op":"create","x":1,"y":0,"content":"Desire","targetFilter":"Allies"}""" },
                        new() { Id = "c2", Name = "view_panel", ArgumentsJson = """{"tab":"diplomacy"}""" },
                        new() { Id = "c3", Name = "view_panel", ArgumentsJson = """{"tab":"military"}""" }
                    }
                };
                var parsedMixed = (ParsedTurnDecision)method!.Invoke(null, new object[] { mixed })!;
                Assert(parsedMixed.ParseSucceeded &&
                       parsedMixed.Commands.Count == 1 &&
                       parsedMixed.Commands[0].ActionType == "map_ping" &&
                       parsedMixed.ConsultManualTopics.Count == 2,
                    $"map_ping must increment Commands (got Commands={parsedMixed.Commands.Count}, Consult={parsedMixed.ConsultManualTopics.Count}).");

                var readOnly = new LlmStreamCallResult
                {
                    Succeeded = true,
                    ToolCalls = new List<LlmToolCall>
                    {
                        new() { Id = "r1", Name = "map_city", ArgumentsJson = """{"cityId":"1"}""" }
                    }
                };
                var parsedRead = (ParsedTurnDecision)method.Invoke(null, new object[] { readOnly })!;
                Assert(parsedRead.ParseSucceeded &&
                       parsedRead.Commands.Count == 0 &&
                       parsedRead.ConsultManualTopics.SequenceEqual(new[] { "map_city" }),
                    $"Read-only map_city must remain in ConsultManualTopics (Commands={parsedRead.Commands.Count}).");
            });

            run("SR28r2-DiploEra-2 (SR28-A BF#7): map_ping content schema exposes Defense|Offense|Desire statically and narrows dynamically", () =>
            {
                var spec = TurnToolCatalog.AllSpecs["map_ping"];
                var staticTool = (JsonObject)System.Text.Json.JsonSerializer.SerializeToNode(spec.OpenAiDefinition)!;
                var staticEnum = staticTool["function"]!["parameters"]!["properties"]!["content"]!["enum"]!
                    .AsArray().Select(n => n!.GetValue<string>()).ToArray();
                Assert(staticEnum.SequenceEqual(new[] { "Defense", "Offense", "Desire" }),
                    "Static map_ping.content enum mismatch: [" + string.Join(",", staticEnum) + "]");

                var v = BuildPingView(new List<string> { "Defense", "Desire" });
                var dynParams = new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject
                    {
                        ["op"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("create", "withdraw", "acknowledge") },
                        ["content"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("Defense", "Offense", "Desire") }
                    }
                };
                DynamicActionSchemaPersonalizer.Enrich("map_ping", dynParams, v);
                var dynEnum = dynParams["properties"]!["content"]!["enum"]!
                    .AsArray().Select(n => n!.GetValue<string>()).ToArray();
                Assert(dynEnum.SequenceEqual(new[] { "Defense", "Desire" }),
                    "Dynamic map_ping.content enum must narrow from live board.Contents: [" + string.Join(",", dynEnum) + "]");
            });

            run("SR28r2-DiploEra-3 (SR28-A BF#1): OccupationReading.Alert lists live stop/pause evaluation conditions", () =>
            {
                var active = new EmpireCompleteHumanView
                {
                    Meta = new TurnMetaAndVictoryState
                    {
                        BridgeVersion = "0.6.20", EmpireIndex = 0, Turn = 363, SandboxFrame = 1679,
                        IsAlive = true, EliminationCountdown = 4, EliminationCountdownDuration = 4,
                        IsEliminationCountdownActive = true, IsEliminationCountdownAllowed = true,
                        HasAlreadyFoundACity = true, IsAtAllOutWar = true
                    }
                };
                string alert = OccupationReading.Alert(active);
                Assert(alert.Contains("Active per engine IsEliminationCountdownActive=True", StringComparison.Ordinal) &&
                       alert.Contains("regaining a controlled/occupied/captured city or clearing the evaluated all-out-war/active-battle conditions may pause or clear the timer on re-check", StringComparison.Ordinal),
                    "EliminationCountdown alert missing stop/pause evaluation note: " + alert);

                active.Meta.IsEliminationCountdownActive = false;
                Assert(OccupationReading.Alert(active).Length == 0, "Inactive countdown must emit no alert.");
            });

            run("SR28r2-DiploEra-4 (SR28-A BF#4): SurrenderBalance.DraftStatus surfaces live pre-submit Influence cost", () =>
            {
                var v = BuildDraftView(infCost: 1440m, submitAllowed: true, flags: "None");
                string sendText = SurrenderBalance.DraftStatus(v, v.Diplomacy.SurrenderPropositions[0]);
                Assert(sendText.Contains("Submit Influence cost=1440 (`DeclareSurrender`).", StringComparison.Ordinal) &&
                       sendText.Contains("submit=true", StringComparison.Ordinal),
                    "Sendable draft missing live Influence cost: " + sendText);

                var blocked = BuildDraftView(infCost: 1800m, submitAllowed: false, flags: "NotEnoughWarScore");
                string blockedText = SurrenderBalance.DraftStatus(blocked, blocked.Diplomacy.SurrenderPropositions[0]);
                Assert(blockedText.Contains("Submit Influence cost=1800 (`DeclareSurrender`).", StringComparison.Ordinal) &&
                       blockedText.Contains("Submission blocked (NotEnoughWarScore).", StringComparison.Ordinal),
                    "Blocked/reverted draft missing live Influence cost: " + blockedText);

                var noCost = BuildDraftView(infCost: null, submitAllowed: true, flags: "None");
                string noCostText = SurrenderBalance.DraftStatus(noCost, noCost.Diplomacy.SurrenderPropositions[0]);
                Assert(!noCostText.Contains("Submit Influence cost=", StringComparison.Ordinal),
                    "Null InfluenceCost must omit cost tag: " + noCostText);
            });

            run("SR28r2-DiploEra-5: Line caps, exact EOL, zero BOM, zero secrets, and zero Python files", () =>
            {
                string root = FindRepoRoot();
                var checks = new[]
                {
                    ("src/HumankindArena.Orchestrator/EmpireTurnToolSession.Dispatch.cs", 300, false),
                    ("src/HumankindArena.Orchestrator/Tools/Catalog/DiplomacyAndSocietyToolDefs.cs", 350, true),
                    ("src/HumankindArena.Orchestrator/Tools/Catalog/DynamicActionSchemaPersonalizer.Economy.cs", 970, false),
                    ("src/HumankindArena.CliHost/Panels/OccupationReading.cs", 900, false),
                    ("src/HumankindArena.CliHost/Panels/SurrenderBalance.cs", 980, false),
                    ("src/HumankindArena.CliHost/Panels/DemandResponses.cs", 400, false),
                    ("src/PlayerScope/PlayerRules/FieldOperationRules.cs", 250, false),
                    ("src/HumankindArena.CliHost/ActionAvailabilityEvaluator.cs", 970, true),
                    ("src/HumankindArena.Orchestrator/Tools/Catalog/DynamicActionSchemaPersonalizer.Military.cs", 950, false),
                    ("src/HumankindArena.Orchestrator/Tests/SR28r2DiploEraPatchTests.cs", 300, false)
                };
                string secretPrefix = "sk-" + "st-";
                foreach (var (relPath, maxLines, expectCrlf) in checks)
                {
                    string full = Path.Combine(root, relPath.Replace('/', Path.DirectorySeparatorChar));
                    byte[] raw = File.ReadAllBytes(full);
                    Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), $"{relPath} must have 0 BOM.");
                    string text = Utf8NoBom.GetString(raw);
                    Assert(!text.Contains(secretPrefix, StringComparison.Ordinal), $"{relPath} contains forbidden secret prefix.");
                    int crlf = text.Split("\r\n").Length - 1;
                    int lf = text.Split('\n').Length - 1;
                    Assert(expectCrlf ? crlf == lf && lf > 0 : crlf == 0, $"{relPath} EOL mismatch (crlf={crlf}, lf={lf}).");
                    Assert(lf <= maxLines, $"{relPath} has {lf} lines (cap {maxLines}).");
                }
                Assert(Directory.EnumerateFiles(root, "*.py", SearchOption.AllDirectories)
                    .All(p => p.Contains(Path.DirectorySeparatorChar + ".git" + Path.DirectorySeparatorChar, StringComparison.Ordinal)),
                    "Zero *.py files permitted in repo.");
            });

            run("SR28r2-DiploEra-6 (SR28r2-A NoAgentAvailable): CanStealTrade mounts agent_action with steal_trade only for stealth armies", () =>
            {
                var prowlers = new ArmyCompleteState
                {
                    ArmyGuid = 19145, OwnerEmpireIndex = 2, TileIndex = 539, IsLocked = false,
                    IsDiplomat = false, HasDiplomat = false, IsIntelGatherer = false, StealthMax = 7f,
                    OwnCondition = new OwnArmyConditionDto { StealTradePower = 3f },
                    Units = new List<UnitCompleteState> { new() { UnitGuid = 1, OwnCondition = new OwnUnitConditionDto { StealTradePower = 3f, StealthMax = 7f } } }
                };
                Assert(!FieldOperationRules.HasAgent(prowlers) && FieldOperationRules.CanStealTrade(prowlers),
                    "Prowlers must satisfy CanStealTrade without widening HasAgent.");
                var v = BuildDraftView(infCost: null, submitAllowed: false, flags: "None");
                v.Meta.EmpireIndex = 2;
                v.Diplomacy.ExpansionActive = true;
                v.Map.HexTilesIncluded = true;
                v.Map.ExploredHexTiles = new List<HexTileCompleteState> { new() { TileIndex = 539, Column = 7, Row = 7, TerritoryIndex = 22, VisibilityState = "LiveVisible" } };
                v.Military.OwnArmies = new List<ArmyCompleteState> { prowlers };
                v.Military.VisibleForeignArmies = new List<ArmyCompleteState> { new() { ArmyGuid = 777, OwnerEmpireIndex = 1, TileIndex = 539 } };
                var avail = ActionAvailabilityEvaluator.EvaluateToolAvailability("agent_action", v);
                Assert(avail.IsAvailable && avail.Reason == "OwnOperations",
                    $"agent_action must mount for Prowlers (got {avail.IsAvailable}, {avail.Reason}).");
                var agentParams = new JsonObject { ["type"] = "object", ["properties"] = new JsonObject { ["op"] = new JsonObject { ["type"] = "string" } } };
                DynamicActionSchemaPersonalizer.EnrichMilitarySchema("agent_action", agentParams, v);
                var ops = agentParams["properties"]!["op"]!["examples"]!.AsArray().Select(n => n!.GetValue<string>()).ToArray();
                Assert(ops.SequenceEqual(new[] { "steal_trade" }),
                    "CanStealTrade must expose steal_trade only (never DLC6 agent ops): [" + string.Join(",", ops) + "]");

                var mixedStack = new ArmyCompleteState { ArmyGuid = 2, OwnerEmpireIndex = 2, IsLocked = false, StealthMax = 0f, Units = new List<UnitCompleteState> { new() { UnitGuid = 3, OwnCondition = new OwnUnitConditionDto { StealthMax = 20f, StealTradePower = 1f } } } };
                var bareStealth = new ArmyCompleteState { ArmyGuid = 7, OwnerEmpireIndex = 2, IsLocked = false, StealthMax = 20f };
                var diplomat = new ArmyCompleteState { ArmyGuid = 4, OwnerEmpireIndex = 2, IsLocked = false, HasDiplomat = true, StealthMax = 7f, OwnCondition = new OwnArmyConditionDto { StealTradePower = 3f } };
                var locked = new ArmyCompleteState { ArmyGuid = 5, OwnerEmpireIndex = 2, IsLocked = true, StealthMax = 7f, OwnCondition = new OwnArmyConditionDto { StealTradePower = 3f } };
                var infantry = new ArmyCompleteState { ArmyGuid = 6, OwnerEmpireIndex = 2, IsLocked = false, StealthMax = 0f, OwnCondition = new OwnArmyConditionDto { StealTradePower = 1f } };
                Assert(FieldOperationRules.CanStealTrade(mixedStack) && !FieldOperationRules.CanStealTrade(bareStealth) &&
                       !FieldOperationRules.CanStealTrade(diplomat) && !FieldOperationRules.CanStealTrade(locked) && !FieldOperationRules.CanStealTrade(infantry),
                    "CanStealTrade mixed/bare/diplomat/locked/infantry guard mismatch.");
                v.Military.OwnArmies = new List<ArmyCompleteState> { infantry };
                Assert(!ActionAvailabilityEvaluator.EvaluateToolAvailability("agent_action", v).IsAvailable,
                    "Plain infantry without stealth must not mount agent_action.");
            });
        }

        private static EmpireCompleteHumanView BuildPingView(List<string> contents) => new()
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.20", GameId = "g", LoadId = "l", EmpireIndex = 1, Turn = 12, SandboxFrame = 25,
                WorldWidth = 9, WorldHeight = 5, NumberOfMajorEmpires = 4, IsAlive = true,
                KnownFameStandings = new List<FameStandingDto> { new() { EmpireIndex = 1, IsSelf = true }, new() { EmpireIndex = 2 } }
            },
            UnavailableSections = new List<string>(),
            Diplomacy = new DiplomacyCompleteState { MajorRelations = new List<MajorDiplomaticRelationDto> { new() { OtherEmpireIndex = 2, OtherIsAlive = true, DiplomaticState = "Peace" } } },
            Map = new MapVisionState
            {
                HexTilesIncluded = true,
                ExploredHexTiles = new List<HexTileCompleteState> { new() { TileIndex = 0, Column = 0, Row = 0, TerritoryIndex = 3, VisibilityState = "LiveVisible" } },
                ExploredTerritories = new List<TerritoryCompleteState> { new() { TerritoryIndex = 3, OwnerEmpireIndex = 2 } },
                MapPings = new PlayerPingsDto
                {
                    GameId = "g", LoadId = "l", Turn = 12, Frame = 25, ViewerEmpireIndex = 1,
                    Contents = contents, TargetFilters = new List<string> { "AllMajorEmpires", "Allies", "TileOwner" },
                    Items = new List<PlayerPingDto>()
                }
            }
        };

        private static EmpireCompleteHumanView BuildDraftView(decimal? infCost, bool submitAllowed, string flags) => new()
        {
            Meta = new TurnMetaAndVictoryState
            {
                GameId = "sr28-g", LoadId = "sr28-l", Turn = 359, EmpireIndex = 1, SandboxFrame = 1000,
                NumberOfMajorEmpires = 4, BridgeVersion = "0.6.20", IsAlive = true,
                KnownFameStandings = new List<FameStandingDto> { new() { EmpireIndex = 1, IsSelf = true }, new() { EmpireIndex = 2 } }
            },
            Economy = new EconomyAndResourcesState { MoneyStock = 5000f, MoneyStockExact = 5000m, InfluenceStock = 3000f, InfluenceStockExact = 3000m },
            Map = new MapVisionState { ExploredTerritories = new List<TerritoryCompleteState> { new() { TerritoryIndex = 10, Name = "T10", OwnerEmpireIndex = 2 } } },
            Diplomacy = new DiplomacyCompleteState
            {
                MajorRelations = new List<MajorDiplomaticRelationDto>
                {
                    new()
                    {
                        OtherEmpireIndex = 2, OtherEmpireName = "E2", OtherIsAlive = true, IsAtWar = true, DiplomaticState = "War", WarScoreStatus = "Direct",
                        Conflict = new EmbassyConflictDto { ViewerEmpireIndex = 1, PartnerEmpireIndex = 2, RelationState = "War", EffectiveState = "War", SurrenderSlotsRead = true },
                        AvailableActions = new List<DiplomaticActionOptionDto>
                        {
                            new() { Action = "DeclareSurrender", IsAvailable = submitAllowed, CanAfford = submitAllowed, FailureFlags = flags, InfluenceCostExact = infCost, InfluenceCost = infCost.HasValue ? (float)infCost.Value : null },
                            new() { Action = "CancelSurrenderProposition", IsAvailable = true, CanAfford = true, FailureFlags = "None" }
                        }
                    }
                },
                SurrenderPropositions = new List<SurrenderPropositionDto>
                {
                    new()
                    {
                        OfferReference = new string('b', 64), WinnerEmpireIndex = 1, LoserEmpireIndex = 2, EmpireToFill = 1,
                        EditorSlot = "ForcedOtherToSurrenderProposition", ReceivesEdits = true, IncludedTermsComplete = true, Status = "None",
                        WinnerWarScore = 50f, WinnerWarScoreExact = 50m, IncludedDemandCostExact = 0m, IncludedTerritoriesCostExact = 0m,
                        MustIncludeDemands = false, SubmissionIncluded = false
                    }
                }
            }
        };

        private static string FindRepoRoot()
        {
            string dir = AppContext.BaseDirectory;
            for (int i = 0; i < 10 && !string.IsNullOrEmpty(dir); i++)
            {
                if (File.Exists(Path.Combine(dir, "docs", "RouteProofMatrix-411.csv"))) return dir;
                dir = Path.GetDirectoryName(dir) ?? string.Empty;
            }
            throw new DirectoryNotFoundException("Could not locate repo root containing docs/RouteProofMatrix-411.csv.");
        }

        private static void Assert(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
