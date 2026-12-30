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
/// MR-21 Gamma verification suite:
/// - ActionFailureDiagnostics decodes raw-verified DiplomaticActionFailureFlags
///   (4096, 8192, 16384, 32768, 131072=CannotAffordMoralCost) alongside the 6 MR-20 high-bit flags,
///   separately from Simulation.FailureFlags (131072=MinorEmpireNotValidState on minor_* only),
///   and gates whole-string bare numeric parsing on allowBareNumeric (MR20 P2-2).
/// - TradeValidator enforces strict seat scope on OwnerIsLiege/KnownPartnerLiege (fail closed on
///   unscoped (-1, -1) fixtures after MR19-Gamma-1 was updated in MR-22).
/// - manuals/04 MR-21 tokens and &lt;= 807-char cap across manuals/00..06.
/// - docs/mr21_scenarios/*.json are 4 strict unique ScenarioPlan specs vs mr08..mr20.
/// </summary>
public static class MR21SurrenderDiagnosticsManualsAndScenariosTests
{
    public static void Register(Action<string, Action> run)
    {
        run("MR21-Gamma-1: ActionFailureDiagnostics separates DiplomaticActionFailureFlags vs Simulation.FailureFlags (131072) and gates bare numeric prose", () =>
        {
            var mr21DipFlags = new (ulong Bit, string Name, string ActionType)[]
            {
                (4096UL, "BetterPropositionPossible", "configure_surrender_terms"),
                (8192UL, "WrongOnGoingSurrenderState", "configure_surrender_terms"),
                (16384UL, "WrongForceOtherToSurrenderState", "configure_surrender_terms"),
                (32768UL, "WrongSurrenderToOtherState", "configure_surrender_terms"),
                (131072UL, "CannotAffordMoralCost", "diplomatic_action")
            };

            ulong mr21Mask = 0UL;
            foreach (var (bit, name, actionType) in mr21DipFlags)
            {
                Assert((bit & (bit - 1UL)) == 0UL, $"{name} must be a single bit ({bit}).");
                mr21Mask |= bit;

                var single = SimulationOrderToolHandler.DecodeHighBitDiplomaticActionFlags(bit);
                Assert(single.Count == 1 && single[0] == name,
                    $"Expected single DiplomaticActionFailureFlags {name} for {bit}, got [{string.Join(", ", single)}].");

                var view = BuildBaseView(seat: 0, frame: 200, turn: 356);
                var cmd = new GameActionCommandDto
                {
                    ActionId = "mr21-flag-" + name,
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
                    EngineFailureFlags = new List<string> { bit.ToString() }
                };
                string diag = SimulationOrderToolHandler.AppendEngineDiagnostics(cmd, "ERROR [Rejected]", view, null, res);
                Assert(diag.Contains("[DiplomaticFlags:", StringComparison.Ordinal) &&
                       diag.Contains($"{name}({bit}):", StringComparison.Ordinal) &&
                       !diag.Contains("MinorEmpireNotValidState", StringComparison.Ordinal),
                    $"AppendEngineDiagnostics must decode {name} ({bit}) for {actionType} without MinorEmpireNotValidState, got: {diag}");

                // Whole-string bare numeric prose must NOT spoof flags when allowBareNumeric == false (MR20 P2-2).
                string bareProse = SimulationOrderToolHandler.FormatHighBitDiplomaticActionFlagsEcho(
                    cmd, view, bit.ToString());
                Assert(bareProse.Length == 0,
                    $"Whole-string bare numeric rawMsg '{bit}' must be ignored when allowBareNumeric=false, got: {bareProse}");

                // Prefixed flag tokens in rawMsg must still decode cleanly.
                string prefixed = SimulationOrderToolHandler.FormatHighBitDiplomaticActionFlagsEcho(
                    cmd, view, $"DiplomaticActionFailureFlags:{bit}");
                Assert(prefixed.Contains($"{name}({bit}):", StringComparison.Ordinal),
                    $"Prefixed rawMsg DiplomaticActionFailureFlags:{bit} must decode {name}, got: {prefixed}");
            }

            // Combined 5 MR-21 + 6 MR-20 diplomatic flags decode all 11 distinctly.
            ulong mr20Mask = 33554432UL | 1073741824UL | 34359738368UL | 68719476736UL |
                             1099511627776UL | 562949953421312UL;
            var allDecoded = SimulationOrderToolHandler.DecodeHighBitDiplomaticActionFlags(mr21Mask | mr20Mask);
            Assert(allDecoded.Count == 11 &&
                   allDecoded.Contains("CannotAffordMoralCost", StringComparer.Ordinal) &&
                   !allDecoded.Contains("MinorEmpireNotValidState", StringComparer.Ordinal),
                $"Expected all 11 decoded DiplomaticActionFailureFlags with CannotAffordMoralCost, got {allDecoded.Count}: [{string.Join(", ", allDecoded)}].");

            // Separate Simulation.FailureFlags decoder strictly for minor_* actions.
            // Raw IL (10e_mr20_21_dfa_minors.il.txt) confirms 8192, 32768, and 131072 are emitted by minor routines.
            var minorAll = SimulationOrderToolHandler.DecodeSimulationFailureFlags(8192UL | 32768UL | 131072UL);
            Assert(minorAll.Count == 3 &&
                   minorAll.Contains("NotInContactWithMinor", StringComparer.Ordinal) &&
                   minorAll.Contains("TargetNotMinorEmpire", StringComparer.Ordinal) &&
                   minorAll.Contains("MinorEmpireNotValidState", StringComparer.Ordinal),
                $"Expected minor Simulation.FailureFlags 8192/32768/131072, got [{string.Join(", ", minorAll)}].");
            Assert(SimulationOrderToolHandler.DecodeSimulationFailureFlags(4096UL | 16384UL | 33554432UL | 1073741824UL).Count == 0,
                "Non-minor DiplomaticActionFailureFlags bits must never decode under Simulation.FailureFlags.");

            // Check minor_treaty and patronize_minor routing, cross-enum isolation, and bare numeric prose gating.
            foreach (string minorAction in new[] { "minor_treaty", "patronize_minor" })
            {
                var minorCmd = new GameActionCommandDto
                {
                    ActionId = "mr21-" + minorAction + "-131072",
                    ActionType = minorAction,
                    Parameters = new Dictionary<string, string> { ["minorEmpireIndex"] = "5", ["treaty"] = "TradingCharter" }
                };
                var minorRes = new GameActionResultDto
                {
                    ActionId = minorCmd.ActionId,
                    ActionType = minorCmd.ActionType,
                    Succeeded = false,
                    EngineFailureFlags = new List<string> { "131072" }
                };
                string minorDiag = SimulationOrderToolHandler.AppendEngineDiagnostics(
                    minorCmd, "ERROR [Rejected]", BuildBaseView(seat: 0, frame: 201, turn: 356), null, minorRes);
                Assert(minorDiag.Contains("[SimulationFailureFlags:", StringComparison.Ordinal) &&
                       minorDiag.Contains("MinorEmpireNotValidState(131072):", StringComparison.Ordinal) &&
                       !minorDiag.Contains("CannotAffordMoralCost", StringComparison.Ordinal),
                    $"{minorAction} must decode MinorEmpireNotValidState(131072) without CannotAffordMoralCost, got: {minorDiag}");

                string minorPrefixed = SimulationOrderToolHandler.FormatMinorActionFailureFlagsEcho(
                    minorCmd, BuildBaseView(seat: 0, frame: 202, turn: 356), "Simulation.FailureFlags:131072");
                Assert(minorPrefixed.Contains("MinorEmpireNotValidState(131072):", StringComparison.Ordinal),
                    $"Prefixed Simulation.FailureFlags:131072 must decode on {minorAction}, got: {minorPrefixed}");

                string wrongPrefix = SimulationOrderToolHandler.FormatMinorActionFailureFlagsEcho(
                    minorCmd, BuildBaseView(seat: 0, frame: 202, turn: 356), "DiplomaticActionFailureFlags:131072");
                Assert(wrongPrefix.Length == 0,
                    $"DiplomaticActionFailureFlags prefix must not decode on {minorAction}, got: {wrongPrefix}");

                string proseNoHit = SimulationOrderToolHandler.FormatHighBitDiplomaticActionFlagsEcho(
                    minorCmd, BuildBaseView(seat: 0, frame: 202, turn: 356), "33554432");
                Assert(proseNoHit.Length == 0,
                    $"Diplomatic decoder must return empty on {minorAction}, got: {proseNoHit}");

                string minorBareNoHit = SimulationOrderToolHandler.FormatMinorActionFailureFlagsEcho(
                    minorCmd, BuildBaseView(seat: 0, frame: 203, turn: 356), "131072");
                Assert(minorBareNoHit.Length == 0,
                    $"Whole-string bare numeric '131072' in rawMsg must be ignored on {minorAction}, got: {minorBareNoHit}");
            }

            var surrCmd = new GameActionCommandDto
            {
                ActionId = "mr21-surr-prose",
                ActionType = "configure_surrender_terms",
                Parameters = new Dictionary<string, string> { ["otherEmpireIndex"] = "3", ["op"] = "force" }
            };
            string proseMixed = SimulationOrderToolHandler.FormatHighBitDiplomaticActionFlagsEcho(
                surrCmd, BuildBaseView(seat: 0, frame: 203, turn: 356), "Surrender draft turn 4096 ignored");
            Assert(proseMixed.Length == 0,
                $"Prose containing unrelated number 4096 must be ignored, got: {proseMixed}");
        });

        run("MR21-Gamma-2: TradeValidator enforces strict seat scope on OwnerIsLiege/KnownPartnerLiege (Audit19/MR19-Gamma-1 safe)", () =>
        {
            static EmpireCompleteHumanView BuildMarket(bool knowZero, int p0 = 5, int a0 = 6, int p1 = 2, int a1 = 2)
            {
                var v = BuildBaseView(seat: 1, frame: 950, turn: 420);
                v.Meta.BridgeVersion = "0.6.19";
                v.Meta.KnownFameStandings = new List<FameStandingDto>
                {
                    new() { EmpireIndex = 1 },
                    new() { EmpireIndex = 2 }
                };
                if (knowZero) v.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = 0 });
                v.Economy.MoneyStockExact = 1300m;
                v.Economy.Resources = new List<EmpireResourceStateDto>
                {
                    new()
                    {
                        Name = "Strategic02", MapResourceName = "Resource02", IsStrategic = true,
                        IsDiscovered = true, HasAppeared = true, HaveGodAccess = false,
                        TotalAccessCount = 51, TotalAccessCountExact = 51
                    },
                    new()
                    {
                        Name = "Strategic03", MapResourceName = "Resource03", IsStrategic = true,
                        IsDiscovered = true, HasAppeared = true, HaveGodAccess = false,
                        TotalAccessCount = 146, TotalAccessCountExact = 146
                    }
                };
                var trade = new TradePartnerStateDto
                {
                    TradeFailureFlags = "None",
                    IsStrategicTradeAllowed = true,
                    StrategicCatalogVisible = true,
                    Offers = new List<TradedResourceOfferDto>
                    {
                        new()
                        {
                            ResourceName = "Strategic02", ResourceType = "Resource02", IsStrategic = true,
                            PurchasedCount = p0, AvailableCount = a0, AffordableCount = 2,
                            IncreaseTradeFailures = "None", DecreaseTradeFailures = "None", MoneyCostExact = 88m,
                            ValidAccesses = new List<TradeResourceSourceDto> { new() { Value = p0 } },
                            FrozenAccesses = new List<TradeResourceSourceDto>()
                        },
                        new()
                        {
                            ResourceName = "Strategic03", ResourceType = "Resource03", IsStrategic = true,
                            PurchasedCount = p1, AvailableCount = a1, AffordableCount = 2,
                            IncreaseTradeFailures = "None", DecreaseTradeFailures = "None", MoneyCostExact = 514m
                        }
                    }
                };
                v.Diplomacy.MajorRelations = new List<MajorDiplomaticRelationDto>
                {
                    new()
                    {
                        OtherEmpireIndex = 2, OtherIsAlive = true,
                        DiplomaticState = "Peace", ExternalTrade = trade
                    }
                };
                return v;
            }

            // (a) Audit19 2-row buyAllCategory order remains valid.
            var audit = BuildMarket(knowZero: true, p0: 5, a0: 6, p1: 0, a1: 2);
            var auditCmd = SimulationOrderToolHandler.TranslateToBridgeCommand(
                "mr21-audit19", "trade_buy",
                new Dictionary<string, string> { ["empireId"] = "2", ["op"] = "buy", ["category"] = "Strategic" },
                audit).Cmd;
            Assert(auditCmd != null && SimulationOrderToolHandler.ValidateAgainstLiveState(auditCmd!, audit) == null,
                "Audit19 2-row buyAllCategory order must remain allowed.");

            // (b) Exact seat scope tests.
            var v = BuildMarket(knowZero: true);
            var rel = v.Diplomacy.MajorRelations.Single();
            var link = rel.ExternalTrade;

            rel.Conflict = new EmbassyConflictDto { ViewerEmpireIndex = 1, PartnerEmpireIndex = 2, OwnerIsLiege = true };
            Assert(SimulationOrderToolHandler.FormatB1BuyAllWarning(v, link, "Strategic", 2)?.Contains("vassal-linked seller") == true,
                "Exact seat scope with OwnerIsLiege=true must warn.");

            rel.Conflict = new EmbassyConflictDto { ViewerEmpireIndex = 1, PartnerEmpireIndex = 2, OwnerIsLiege = false };
            Assert(SimulationOrderToolHandler.FormatB1BuyAllWarning(v, link, "Strategic", 2) == null,
                "Exact seat scope with OwnerIsLiege=false must not warn.");

            rel.Conflict = new EmbassyConflictDto { ViewerEmpireIndex = 1, PartnerEmpireIndex = 2, KnownPartnerLiege = 0 };
            Assert(SimulationOrderToolHandler.FormatB1BuyAllWarning(v, link, "Strategic", 2)?.Contains("vassal-linked seller") == true,
                "Exact seat scope with known partner liege E0 must warn.");

            rel.Conflict = new EmbassyConflictDto { ViewerEmpireIndex = 1, PartnerEmpireIndex = 2, KnownPartnerLiege = 1 };
            Assert(SimulationOrderToolHandler.FormatB1BuyAllWarning(v, link, "Strategic", 2)?.Contains("vassal-linked seller") == true,
                "Exact seat scope where viewer E1 is partner's liege must warn.");

            rel.Conflict = new EmbassyConflictDto { ViewerEmpireIndex = 1, PartnerEmpireIndex = 2, KnownPartnerLiege = 2 };
            Assert(SimulationOrderToolHandler.FormatB1BuyAllWarning(v, link, "Strategic", 2) == null,
                "Self-liege KnownPartnerLiege == PartnerEmpireIndex must fail closed.");

            // FoW check: unmet E0 under exact seat scope must fail closed.
            var fog = BuildMarket(knowZero: false);
            var fogRel = fog.Diplomacy.MajorRelations.Single();
            fogRel.Conflict = new EmbassyConflictDto { ViewerEmpireIndex = 1, PartnerEmpireIndex = 2, KnownPartnerLiege = 0 };
            Assert(SimulationOrderToolHandler.FormatB1BuyAllWarning(fog, fogRel.ExternalTrade, "Strategic", 2) == null,
                "Exact seat scope with unmet KnownPartnerLiege E0 must fail closed.");

            // Partial / mismatched / invalid negative seat scopes must fail closed.
            var rejectedConflicts = new[]
            {
                new EmbassyConflictDto { ViewerEmpireIndex = 1, PartnerEmpireIndex = -1, OwnerIsLiege = true },
                new EmbassyConflictDto { ViewerEmpireIndex = -1, PartnerEmpireIndex = 2, KnownPartnerLiege = 0 },
                new EmbassyConflictDto { ViewerEmpireIndex = 1, PartnerEmpireIndex = -1, KnownPartnerLiege = 0 },
                new EmbassyConflictDto { ViewerEmpireIndex = -1, PartnerEmpireIndex = 2, OwnerIsLiege = true },
                new EmbassyConflictDto { ViewerEmpireIndex = 0, PartnerEmpireIndex = 2, OwnerIsLiege = true },
                new EmbassyConflictDto { ViewerEmpireIndex = 1, PartnerEmpireIndex = 3, KnownPartnerLiege = 0 },
                new EmbassyConflictDto { ViewerEmpireIndex = -2, PartnerEmpireIndex = -2, KnownPartnerLiege = 0 }
            };
            foreach (var bad in rejectedConflicts)
            {
                rel.Conflict = bad;
                Assert(SimulationOrderToolHandler.FormatB1BuyAllWarning(v, link, "Strategic", 2) == null,
                    $"Partial/mismatched seat scope ({bad.ViewerEmpireIndex},{bad.PartnerEmpireIndex}) must fail closed.");
            }

            // (c) Unscoped (-1, -1) conflicts must fail closed (MR21 P2-4 fixed in MR-22).
            fogRel.Conflict = new EmbassyConflictDto { KnownPartnerLiege = 0 };
            Assert(SimulationOrderToolHandler.FormatB1BuyAllWarning(fog, fogRel.ExternalTrade, "Strategic", 2) == null,
                "Unscoped (-1, -1) fixture with KnownPartnerLiege=0 must fail closed.");
            fogRel.Conflict = new EmbassyConflictDto { KnownPartnerLiege = 2 };
            Assert(SimulationOrderToolHandler.FormatB1BuyAllWarning(fog, fogRel.ExternalTrade, "Strategic", 2) == null,
                "Unscoped (-1, -1) fixture with self-liege must fail closed.");
        });

        run("MR21-Gamma-3: manuals/04 verified MR-21 tokens and <= 807-char cap across manuals/00..06", () =>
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
                         "BetterPropositionPossible = 4096",
                         "WinnerWarScore - totalCost > 5",
                         "WrongOnGoingSurrenderState = 8192",
                         "WrongForceOtherToSurrenderState = 16384",
                         "WrongSurrenderToOtherState = 32768",
                         "OrderChangeSurrenderMoneyState",
                         "OrderSetPatronageInvestmentLevels",
                         "TradeResourceLifeGainRPN",
                         "Ceiling(AddedLifeTimeInTurnsForNewPatronnage * DefaultGameSpeedMultiplier)",
                         "Simulation.FailureFlags.MinorEmpireNotValidState = 131072",
                         "DiplomaticActionFailureFlags.CannotAffordMoralCost = 131072"
                     })
                Assert(m04.Contains(tok, StringComparison.Ordinal), $"manuals/04 missing '{tok}'.");
        });

        run("MR21-Gamma-4: 4 strict unique docs/mr21_scenarios/*.json specs (SHA-256 & TimeoutSeconds vs mr08..mr20)", () =>
        {
            string root = FindRepoRoot();
            string mr21Dir = Path.Combine(root, "docs", "mr21_scenarios");
            string[] expected =
            {
                "mr21_give_camp_to_minor_faction.json",
                "mr21_minor_patronize_treaty_and_rent.json",
                "mr21_surrender_better_proposition_4096.json",
                "mr21_vassal_liberate_and_share_check.json"
            };
            Assert(Directory.Exists(mr21Dir), "docs/mr21_scenarios directory must exist.");
            string[] actual = Directory.GetFiles(mr21Dir, "*.json")
                .Select(p => Path.GetFileName(p)!)
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToArray();
            Assert(actual.SequenceEqual(expected, StringComparer.Ordinal),
                $"Unexpected files in docs/mr21_scenarios: {string.Join(", ", actual)}");

            var seenSha = new Dictionary<string, string>(StringComparer.Ordinal);
            var seenTimeouts = new HashSet<int>();
            var plans = new Dictionary<string, ScenarioPlan>(StringComparer.Ordinal);

            foreach (string file in expected)
            {
                string path = Path.Combine(mr21Dir, file);
                string sha = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
                Assert(!seenSha.ContainsKey(sha), $"Duplicate SHA-256 in docs/mr21_scenarios for {file} ({sha}).");
                seenSha[sha] = file;

                using var doc = ScenarioPlan.Read(path);
                var plan = JsonSerializer.Deserialize<ScenarioPlan>(doc.RootElement.GetRawText(), ScenarioPlan.Options);
                Assert(plan != null, $"{file} deserialized to null.");
                plan!.Validate();
                Assert(plan.Require.Count == 4, $"{file} must specify verification criteria for all 4 seats.");
                Assert(seenTimeouts.Add(plan.TimeoutSeconds),
                    $"{file} shares duplicate TimeoutSeconds={plan.TimeoutSeconds} within MR-21.");
                plans[file] = plan;
            }

            foreach (string siblingDir in new[]
                     {
                         "mr08_scenarios", "mr09_scenarios", "mr10_scenarios", "mr11_scenarios", "mr12_scenarios",
                         "mr13_scenarios", "mr14_scenarios", "mr15_scenarios", "mr16_scenarios", "mr17_scenarios",
                         "mr18_scenarios", "mr19_scenarios", "mr20_scenarios"
                     })
            {
                string fullDir = Path.Combine(root, "docs", siblingDir);
                if (!Directory.Exists(fullDir)) continue;
                foreach (string path in Directory.GetFiles(fullDir, "*.json"))
                {
                    string sha = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
                    Assert(!seenSha.ContainsKey(sha),
                        $"MR-21 scenario collides with {siblingDir}/{Path.GetFileName(path)} ({sha}).");
                    using var doc = JsonDocument.Parse(File.ReadAllText(path, Encoding.UTF8));
                    if (doc.RootElement.TryGetProperty("TimeoutSeconds", out var ts) && ts.TryGetInt32(out int tVal))
                        Assert(!seenTimeouts.Contains(tVal),
                            $"MR-21 scenario shares TimeoutSeconds={tVal} with {siblingDir}/{Path.GetFileName(path)}.");
                }
            }

            const string t356Sha = "e4fceba8a6d6df81fbea5b68bbc77b88705c8fc0bf7d1f8cefa8597d8b53804c";
            const string t420Sha = "8b85d0f687608ddb1b2713b9521d72c074f883ad6602c01f03986d92a6dbb6d4";

            AssertPin(plans["mr21_surrender_better_proposition_4096.json"], "auto-save 1829", t356Sha, 356, "mr21_surrender_better_proposition_4096.json");
            AssertPin(plans["mr21_vassal_liberate_and_share_check.json"], "auto-save 1829", t356Sha, 356, "mr21_vassal_liberate_and_share_check.json");
            AssertPin(plans["mr21_minor_patronize_treaty_and_rent.json"], "auto-save 1819", t420Sha, 420, "mr21_minor_patronize_treaty_and_rent.json");
            AssertPin(plans["mr21_give_camp_to_minor_faction.json"], "auto-save 1819", t420Sha, 420, "mr21_give_camp_to_minor_faction.json");
        });
    }

    private static EmpireCompleteHumanView BuildBaseView(int seat, int frame, int turn) => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            EmpireIndex = seat, GameId = "mr21-gamma", LoadId = "mr21-load",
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
        if (!condition) throw new InvalidOperationException("MR21-Gamma assertion failed: " + message);
    }
}
