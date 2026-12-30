using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MR-22 Gamma verification suite:
/// - Strict cross-enum separation on bit 131072 between DiplomaticActionFailureFlags.CannotAffordMoralCost
///   and Simulation.FailureFlags.MinorEmpireNotValidState (minor_* actions only).
/// - ActionFailureDiagnostics.cs / ActionFailureDiagnostics.FlagEcho.cs split (&lt; 800L each),
///   TradeValidator removal of legacyUnscopedFixture (-1, -1), and PlayerEventSelection Osmosis
///   restriction strictly to {TechnologyForSale, CivicsShakedown} (rejecting ScientificOsmosis).
/// - manuals/04 &amp; manuals/05 MR-22 tokens and &lt;= 807-char cap across manuals/00..06.
/// - docs/mr22_scenarios/*.json are 4 strict unique ScenarioPlan specs vs mr08..mr21.
/// </summary>
public static class MR22FlagSeparationOsmosisAndScenariosTests
{
    public static void Register(Action<string, Action> run)
    {
        run("MR22-Gamma-1: Bit 131072 is strictly separated between DiplomaticActionFailureFlags and Simulation.FailureFlags", () =>
        {
            var dipNames = SimulationOrderToolHandler.DecodeHighBitDiplomaticActionFlags(131072UL);
            Assert(dipNames.Count == 1 && dipNames[0] == "CannotAffordMoralCost",
                $"DiplomaticActionFailureFlags(131072) must decode to CannotAffordMoralCost only, got [{string.Join(", ", dipNames)}].");

            var simNames = SimulationOrderToolHandler.DecodeSimulationFailureFlags(8192UL | 32768UL | 131072UL);
            Assert(simNames.Count == 3 &&
                   simNames.Contains("NotInContactWithMinor", StringComparer.Ordinal) &&
                   simNames.Contains("TargetNotMinorEmpire", StringComparer.Ordinal) &&
                   simNames.Contains("MinorEmpireNotValidState", StringComparer.Ordinal),
                $"Simulation.FailureFlags(8192|32768|131072) must decode minor flags only, got [{string.Join(", ", simNames)}].");

            ulong dipOnlyBits = 4096UL | 16384UL | 33554432UL | 1073741824UL |
                                34359738368UL | 68719476736UL | 1099511627776UL | 562949953421312UL;
            Assert(SimulationOrderToolHandler.DecodeSimulationFailureFlags(dipOnlyBits).Count == 0,
                "Non-minor DiplomaticActionFailureFlags bits must never decode under Simulation.FailureFlags.");

            string[] diplomaticActions = { "diplomatic_action", "configure_gift", "configure_surrender_terms" };
            foreach (string actionType in diplomaticActions)
            {
                var view = BuildBaseView(seat: 0, frame: 300, turn: 356);
                var cmd = new GameActionCommandDto
                {
                    ActionId = "mr22-dip-" + actionType,
                    ActionType = actionType,
                    Parameters = actionType == "diplomatic_action"
                        ? new Dictionary<string, string> { ["otherEmpireIndex"] = "3", ["action"] = "DeclareFormalWar" }
                        : new Dictionary<string, string> { ["otherEmpireIndex"] = "3", ["op"] = "force" }
                };
                var res = new GameActionResultDto
                {
                    ActionId = cmd.ActionId,
                    ActionType = cmd.ActionType,
                    Succeeded = false,
                    EngineFailureFlags = new List<string> { "131072" }
                };
                string diag = SimulationOrderToolHandler.AppendEngineDiagnostics(cmd, "ERROR [Rejected]", view, null, res);
                Assert(diag.Contains("[DiplomaticFlags:", StringComparison.Ordinal) &&
                       diag.Contains("CannotAffordMoralCost(131072):", StringComparison.Ordinal) &&
                       !diag.Contains("MinorEmpireNotValidState", StringComparison.Ordinal) &&
                       !diag.Contains("[SimulationFailureFlags:", StringComparison.Ordinal),
                    $"{actionType} must decode CannotAffordMoralCost(131072) without MinorEmpireNotValidState, got: {diag}");

                Assert(SimulationOrderToolHandler.FormatHighBitDiplomaticActionFlagsEcho(
                           cmd, view, "Simulation.FailureFlags:131072").Length == 0,
                    $"Simulation.FailureFlags prefix must not fire on {actionType}.");
                Assert(SimulationOrderToolHandler.FormatHighBitDiplomaticActionFlagsEcho(
                           cmd, view, "Minor.PatronizeFailures:131072").Length == 0,
                    $"Minor prefix must not fire on {actionType}.");
                Assert(SimulationOrderToolHandler.FormatMinorActionFailureFlagsEcho(
                           cmd, view, "Simulation.FailureFlags:131072", res).Length == 0,
                    $"Minor decoder must return empty on {actionType}.");
            }

            string[] minorActions =
            {
                "patronize_minor", "set_patronage_levels", "minor_treaty",
                "rent_mercenary_army", "give_camp_to_minor"
            };
            foreach (string minorAction in minorActions)
            {
                var view = BuildBaseView(seat: 0, frame: 310, turn: 420);
                var cmd = new GameActionCommandDto
                {
                    ActionId = "mr22-minor-" + minorAction,
                    ActionType = minorAction,
                    Parameters = new Dictionary<string, string> { ["minorEmpireIndex"] = "5", ["treaty"] = "TradingCharter" }
                };
                var res131 = new GameActionResultDto
                {
                    ActionId = cmd.ActionId,
                    ActionType = cmd.ActionType,
                    Succeeded = false,
                    EngineFailureFlags = new List<string> { "131072" }
                };
                string diag131 = SimulationOrderToolHandler.AppendEngineDiagnostics(cmd, "ERROR [Rejected]", view, null, res131);
                Assert(diag131.Contains("[SimulationFailureFlags:", StringComparison.Ordinal) &&
                       diag131.Contains("MinorEmpireNotValidState(131072):", StringComparison.Ordinal) &&
                       !diag131.Contains("CannotAffordMoralCost", StringComparison.Ordinal) &&
                       !diag131.Contains("[DiplomaticFlags:", StringComparison.Ordinal),
                    $"{minorAction} must decode MinorEmpireNotValidState(131072) without CannotAffordMoralCost, got: {diag131}");

                foreach (var (minorBit, expectedMinor, forbiddenDip) in new[]
                         {
                             (8192UL, "NotInContactWithMinor", "WrongOnGoingSurrenderState"),
                             (32768UL, "TargetNotMinorEmpire", "WrongSurrenderToOtherState")
                         })
                {
                    var resMinor = new GameActionResultDto
                    {
                        ActionId = cmd.ActionId + "-" + minorBit,
                        ActionType = cmd.ActionType,
                        Succeeded = false,
                        EngineFailureFlags = new List<string> { minorBit.ToString() }
                    };
                    string minorDiag = SimulationOrderToolHandler.AppendEngineDiagnostics(cmd, "ERROR [Rejected]", view, null, resMinor);
                    Assert(minorDiag.Contains("[SimulationFailureFlags:", StringComparison.Ordinal) &&
                           minorDiag.Contains($"{expectedMinor}({minorBit}):", StringComparison.Ordinal) &&
                           !minorDiag.Contains(forbiddenDip, StringComparison.Ordinal) &&
                           !minorDiag.Contains("[DiplomaticFlags:", StringComparison.Ordinal),
                        $"{minorAction} must decode {expectedMinor}({minorBit}) without {forbiddenDip}, got: {minorDiag}");
                }

                foreach (ulong dipBit in new[] { 4096UL, 16384UL, 33554432UL, 1073741824UL })
                {
                    var resDip = new GameActionResultDto
                    {
                        ActionId = cmd.ActionId + "-" + dipBit,
                        ActionType = cmd.ActionType,
                        Succeeded = false,
                        EngineFailureFlags = new List<string> { dipBit.ToString() }
                    };
                    string dipDiag = SimulationOrderToolHandler.AppendEngineDiagnostics(cmd, "ERROR [Rejected]", view, null, resDip);
                    Assert(!dipDiag.Contains("[DiplomaticFlags:", StringComparison.Ordinal) &&
                           !dipDiag.Contains("[SimulationFailureFlags:", StringComparison.Ordinal),
                        $"Non-minor DiplomaticActionFailureFlags bit {dipBit} must never fire on {minorAction}, got: {dipDiag}");
                }

                Assert(SimulationOrderToolHandler.FormatMinorActionFailureFlagsEcho(
                           cmd, view, "DiplomaticActionFailureFlags:131072").Length == 0,
                    $"DiplomaticActionFailureFlags prefix must not fire on {minorAction}.");
                Assert(SimulationOrderToolHandler.FormatHighBitDiplomaticActionFlagsEcho(
                           cmd, view, "DiplomaticActionFailureFlags:131072", res131).Length == 0,
                    $"Diplomatic decoder must return empty on {minorAction}.");
            }
        });

        run("MR22-Gamma-2: ActionFailureDiagnostics split < 800L, TradeValidator drops legacyUnscopedFixture, Osmosis restricts to {3,5}", () =>
        {
            string root = FindRepoRoot();
            string diagMainPath = Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tools", "Simulation", "Diagnostics", "ActionFailureDiagnostics.cs");
            string diagEchoPath = Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tools", "Simulation", "Diagnostics", "ActionFailureDiagnostics.FlagEcho.cs");
            Assert(File.Exists(diagMainPath) && File.Exists(diagEchoPath),
                "ActionFailureDiagnostics.cs and ActionFailureDiagnostics.FlagEcho.cs must both exist.");
            int mainLines = File.ReadAllLines(diagMainPath, Encoding.UTF8).Length;
            int echoLines = File.ReadAllLines(diagEchoPath, Encoding.UTF8).Length;
            Assert(mainLines < 800 && echoLines < 800,
                $"Both split diagnostics files must be < 800 lines (got {mainLines} and {echoLines}).");

            string tradeValidatorSrc = File.ReadAllText(
                Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tools", "Simulation", "Validators", "TradeValidator.cs"),
                Encoding.UTF8);
            Assert(!tradeValidatorSrc.Contains("legacyUnscopedFixture", StringComparison.Ordinal),
                "TradeValidator.cs must not keep the legacyUnscopedFixture (-1, -1) fallback.");

            var vUnscoped = BuildBaseView(seat: 1, frame: 955, turn: 420);
            vUnscoped.Meta.BridgeVersion = "0.6.19";
            vUnscoped.Meta.KnownFameStandings = new List<FameStandingDto> { new() { EmpireIndex = 1 }, new() { EmpireIndex = 2 } };
            var unscopedLink = new TradePartnerStateDto
            {
                TradeFailureFlags = "None",
                IsStrategicTradeAllowed = true,
                StrategicCatalogVisible = true,
                Offers = new List<TradedResourceOfferDto>
                {
                    new() { ResourceName = "Strategic02", ResourceType = "Resource02", IsStrategic = true, PurchasedCount = 5, AvailableCount = 6 }
                }
            };
            vUnscoped.Diplomacy.MajorRelations = new List<MajorDiplomaticRelationDto>
            {
                new()
                {
                    OtherEmpireIndex = 2, OtherIsAlive = true, DiplomaticState = "Peace",
                    ExternalTrade = unscopedLink,
                    Conflict = new EmbassyConflictDto { KnownPartnerLiege = 0 }
                }
            };
            Assert(SimulationOrderToolHandler.FormatB1BuyAllWarning(vUnscoped, unscopedLink, "Strategic", 2) == null,
                "Unscoped (-1, -1) conflict must fail closed after MR21 P2-4 cleanup.");

            // Osmosis: ScientificOsmosis (2) must be rejected; TechnologyForSale (3) & CivicsShakedown (5) stay actionable.
            var osmView = BuildBaseView(seat: 2, frame: 400, turn: 201);
            osmView.Meta.BridgeVersion = "0.6.19";
            osmView.Meta.KnownFameStandings = new List<FameStandingDto> { new() { EmpireIndex = 2, IsSelf = true }, new() { EmpireIndex = 0 } };
            osmView.CultureAndCivics.OsmosisListComplete = true;
            osmView.Settlements = new List<SettlementCompleteState> { new() { SettlementGuid = 1820UL, Status = "City" } };
            string passiveId = PlayerEventIdentity.Offer(2, 201, 2, 0, 1820UL, "ScientificOsmosis", "Technology_Era2_01", "", "mr22", "t");
            string techId = PlayerEventIdentity.Offer(2, 201, 3, 0, 1820UL, "TechnologyForSale", "Technology_Era2_02", "", "mr22", "t");
            string civicId = PlayerEventIdentity.Offer(2, 201, 5, 0, 1820UL, "CivicsShakedown", "Civics_Army01", "Civics_Army01_Choice02", "mr22", "t");
            osmView.CultureAndCivics.ActiveOsmosisEvents = new List<CulturalOsmosisDto>
            {
                new()
                {
                    PlayerEventId = passiveId, Receiver = 2, InfluencerEmpireIndex = 0, SettlementGuid = 1820UL,
                    OsmosisType = "ScientificOsmosis", ItemName = "Technology_Era2_01", IsChoice = true,
                    PurchaseOrderValid = true, DiscardOrderValid = true
                },
                new()
                {
                    PlayerEventId = techId, Receiver = 2, InfluencerEmpireIndex = 0, SettlementGuid = 1820UL,
                    OsmosisType = "TechnologyForSale", ItemName = "Technology_Era2_02", IsChoice = true,
                    PurchaseOrderValid = true, DiscardOrderValid = true
                },
                new()
                {
                    PlayerEventId = civicId, Receiver = 2, InfluencerEmpireIndex = 0, SettlementGuid = 1820UL,
                    OsmosisType = "CivicsShakedown", ItemName = "Civics_Army01", CivicChoiceName = "Civics_Army01_Choice02",
                    IsChoice = true, PurchaseOrderValid = true, DiscardOrderValid = true
                }
            };
            var passiveBuy = SimulationOrderToolHandler.TranslateToBridgeCommand(
                "mr22-osm-passive-buy", "resolve_event",
                new Dictionary<string, string> { ["eventId"] = passiveId, ["choice"] = "purchase" }, osmView);
            var passiveDiscard = SimulationOrderToolHandler.TranslateToBridgeCommand(
                "mr22-osm-passive-dis", "resolve_event",
                new Dictionary<string, string> { ["eventId"] = passiveId, ["choice"] = "discard" }, osmView);
            Assert(passiveBuy.Cmd == null && passiveDiscard.Cmd == null &&
                   (passiveBuy.Error?.Contains("StaleEvent", StringComparison.Ordinal) == true ||
                    passiveBuy.Error?.Contains("TechnologyForSale", StringComparison.Ordinal) == true) &&
                   (passiveDiscard.Error?.Contains("StaleEvent", StringComparison.Ordinal) == true ||
                    passiveDiscard.Error?.Contains("TechnologyForSale", StringComparison.Ordinal) == true),
                $"ScientificOsmosis (2) must be rejected for purchase and discard, got buy={passiveBuy.Error}, discard={passiveDiscard.Error}");

            var techBuy = SimulationOrderToolHandler.TranslateToBridgeCommand(
                "mr22-osm-tech", "resolve_event",
                new Dictionary<string, string> { ["eventId"] = techId, ["choice"] = "purchase" }, osmView);
            var civicBuy = SimulationOrderToolHandler.TranslateToBridgeCommand(
                "mr22-osm-civic", "resolve_event",
                new Dictionary<string, string> { ["eventId"] = civicId, ["choice"] = "purchase" }, osmView);
            Assert(techBuy.Cmd != null && civicBuy.Cmd != null,
                $"TechnologyForSale (3) and CivicsShakedown (5) must remain purchasable (techErr={techBuy.Error}, civicErr={civicBuy.Error}).");
        });

        run("MR22-Gamma-3: manuals/04 & 05 verified MR-22 tokens and <= 807-char cap across manuals/00..06", () =>
        {
            string root = FindRepoRoot();
            string manualsDir = Path.Combine(root, "manuals");
            string[] files = Directory.GetFiles(manualsDir, "0*.md").OrderBy(p => p, StringComparer.Ordinal).ToArray();
            Assert(files.Length == 7, $"Expected 7 manuals (00..06), found {files.Length}.");
            foreach (string path in files)
            {
                string[] lines = File.ReadAllLines(path, Encoding.UTF8);
                int maxLen = lines.Length > 0 ? lines.Max(l => l.Length) : 0;
                Assert(maxLen <= 807, $"{Path.GetFileName(path)} max line length {maxLen} exceeds 807-char cap.");
            }

            string m04 = File.ReadAllText(Path.Combine(manualsDir, "04_diplomacy_grievances_and_war_support.md"), Encoding.UTF8);
            foreach (string tok in new[]
                     {
                         "DiplomaticActionFailureFlags.CannotAffordMoralCost = 131072",
                         "Simulation.FailureFlags.MinorEmpireNotValidState = 131072",
                         "OrderStartCrisisVote",
                         "DeclareInternationalCrisis=47"
                     })
                Assert(m04.Contains(tok, StringComparison.Ordinal), $"manuals/04 missing '{tok}'.");

            string m05 = File.ReadAllText(Path.Combine(manualsDir, "05_technology_civics_religion_and_wonders.md"), Encoding.UTF8);
            foreach (string tok in new[]
                     {
                         "Aesthete", "Agrarian", "Builder", "Expansionist", "Merchant", "Militarist", "Scientist",
                         "Diplomat", "BeginTurnPass_DemilitarizedTerritoryUpdate",
                         "3=TechnologyForSale", "5=CivicsShakedown", "2=ScientificOsmosis",
                         "CanChangeReligion", "EmpireMiscFlags",
                         "HasUnlockedReligion=1024", "IsAtheist=16384", "IsSecular=32768"
                     })
                Assert(m05.Contains(tok, StringComparison.Ordinal), $"manuals/05 missing '{tok}'.");
        });

        run("MR22-Gamma-4: 4 strict unique docs/mr22_scenarios/*.json specs (SHA-256 & TimeoutSeconds vs mr08..mr21)", () =>
        {
            string root = FindRepoRoot();
            string mr22Dir = Path.Combine(root, "docs", "mr22_scenarios");
            string[] expected =
            {
                "mr22_civic_activate_and_cancel.json",
                "mr22_religion_tenet_and_change_gates.json",
                "mr22_seven_affinities_and_osmosis.json",
                "mr22_start_crisis_vote_blocked.json"
            };
            Assert(Directory.Exists(mr22Dir), "docs/mr22_scenarios directory must exist.");
            string[] actual = Directory.GetFiles(mr22Dir, "*.json")
                .Select(p => Path.GetFileName(p)!)
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToArray();
            Assert(actual.SequenceEqual(expected, StringComparer.Ordinal),
                $"Unexpected files in docs/mr22_scenarios: {string.Join(", ", actual)}");

            var seenSha = new Dictionary<string, string>(StringComparer.Ordinal);
            var seenTimeouts = new HashSet<int>();
            var plans = new Dictionary<string, ScenarioPlan>(StringComparer.Ordinal);

            foreach (string file in expected)
            {
                string path = Path.Combine(mr22Dir, file);
                string sha = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
                Assert(!seenSha.ContainsKey(sha), $"Duplicate SHA-256 in docs/mr22_scenarios for {file} ({sha}).");
                seenSha[sha] = file;

                using var doc = ScenarioPlan.Read(path);
                var plan = JsonSerializer.Deserialize<ScenarioPlan>(doc.RootElement.GetRawText(), ScenarioPlan.Options);
                Assert(plan != null, $"{file} deserialized to null.");
                plan!.Validate();
                Assert(plan.Require.Count == 4, $"{file} must specify verification criteria for all 4 seats.");
                Assert(seenTimeouts.Add(plan.TimeoutSeconds),
                    $"{file} shares duplicate TimeoutSeconds={plan.TimeoutSeconds} within MR-22.");
                plans[file] = plan;
            }

            foreach (string siblingDir in new[]
                     {
                         "mr08_scenarios", "mr09_scenarios", "mr10_scenarios", "mr11_scenarios", "mr12_scenarios",
                         "mr13_scenarios", "mr14_scenarios", "mr15_scenarios", "mr16_scenarios", "mr17_scenarios",
                         "mr18_scenarios", "mr19_scenarios", "mr20_scenarios", "mr21_scenarios"
                     })
            {
                string fullDir = Path.Combine(root, "docs", siblingDir);
                if (!Directory.Exists(fullDir)) continue;
                foreach (string path in Directory.GetFiles(fullDir, "*.json"))
                {
                    string sha = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
                    Assert(!seenSha.ContainsKey(sha),
                        $"MR-22 scenario collides with {siblingDir}/{Path.GetFileName(path)} ({sha}).");
                    using var doc = JsonDocument.Parse(File.ReadAllText(path, Encoding.UTF8));
                    if (doc.RootElement.TryGetProperty("TimeoutSeconds", out var ts) && ts.TryGetInt32(out int tVal))
                        Assert(!seenTimeouts.Contains(tVal),
                            $"MR-22 scenario shares TimeoutSeconds={tVal} with {siblingDir}/{Path.GetFileName(path)}.");
                }
            }

            const string t356Sha = "e4fceba8a6d6df81fbea5b68bbc77b88705c8fc0bf7d1f8cefa8597d8b53804c";
            const string t420Sha = "8b85d0f687608ddb1b2713b9521d72c074f883ad6602c01f03986d92a6dbb6d4";

            AssertPin(plans["mr22_civic_activate_and_cancel.json"], "auto-save 1829", t356Sha, 356, "mr22_civic_activate_and_cancel.json");
            AssertPin(plans["mr22_religion_tenet_and_change_gates.json"], "auto-save 1829", t356Sha, 356, "mr22_religion_tenet_and_change_gates.json");
            AssertPin(plans["mr22_seven_affinities_and_osmosis.json"], "auto-save 1819", t420Sha, 420, "mr22_seven_affinities_and_osmosis.json");
            AssertPin(plans["mr22_start_crisis_vote_blocked.json"], "auto-save 1819", t420Sha, 420, "mr22_start_crisis_vote_blocked.json");
        });
    }

    private static EmpireCompleteHumanView BuildBaseView(int seat, int frame, int turn) => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            EmpireIndex = seat, GameId = "mr22-gamma", LoadId = "mr22-load",
            BridgeVersion = "0.6.20", Turn = turn, SandboxFrame = frame,
            WorldWidth = 20, WorldHeight = 10, NumberOfMajorEmpires = 4, IsAlive = true
        },
        Map = new MapVisionState { HexTilesIncluded = true, TotalWorldTiles = 200 },
        Economy = new EconomyAndResourcesState(),
        EraAndCulture = new EraAndCultureState(),
        Religion = new ReligionCompleteState(),
        Technology = new TechnologyCompleteState(),
        CultureAndCivics = new CultureAndCivicsState(),
        WondersAndProjects = new WondersAndProjectsState(),
        Diplomacy = new DiplomacyCompleteState(),
        Military = new MilitaryCompleteState(),
        Settlements = new List<SettlementCompleteState>(),
        UnavailableSections = new List<string>()
    };

    private static void AssertPin(ScenarioPlan plan, string title, string sha, int turn, string name)
    {
        Assert(plan.SourceTitle == title &&
               plan.SourceFile != null &&
               plan.SourceFile.EndsWith("/" + title + ".ctr", StringComparison.Ordinal) &&
               string.Equals(plan.SourceSha256, sha, StringComparison.OrdinalIgnoreCase) &&
               plan.SourceTurn == turn && plan.TargetTurn == turn && plan.SeatCount == 4,
            $"{name} must pin exact {title} (T{turn}) hash and 4-seat contract.");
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
        if (!condition) throw new InvalidOperationException("MR22-Gamma assertion failed: " + message);
    }
}
