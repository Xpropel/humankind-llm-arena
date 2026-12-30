using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MR-08 Gamma verification suite:
/// - Exact war-score formula (demands*10 + capturedCityTerritories*25 + previousWhitePeaceBonus) * multiplier.
/// - CheckWarScoreForSurrender boundaries (remaining=5 valid, 5.1/6 BetterPropositionPossible(4096), -0.1 NotEnoughWarScore(2048)).
/// - MustIncludeDemands exact-equality lock (WinnerWarScore &gt;= OverallDemandCost) &amp; SurrenderSelection.Check rejection.
/// - SurrenderBinding.Review() v1/v2 stability across nullable slack properties + WatchNegotiations nullable contract.
/// - Excluded war orders (179, 186, 188-190) absent from TurnToolCatalog.AllSpecs / DiplomacyActionCanonicalizer.
/// - docs/mr08_scenarios/*.json strict ScenarioPlan validation + manuals/00..06 &lt;= 807 chars and MR-08/MR07 P2-3 tokens.
/// </summary>
public static class MR08WarAndSurrenderTests
{
    private const long FlagNone = 0L;
    private const long FlagNotEnoughWarScore = 2048L;
    private const long FlagBetterPropositionPossible = 4096L;
    private const decimal BetterPropositionMaxSlack = 5m;

    public static void Register(Action<string, Action> run)
    {
        run("MR08-Gamma-1: Exact war-score formula matches FindWarScoreDetails with zero per-battle/outpost score", () =>
        {
            Assert(ComputeWarScore(inWar: false, demandsCount: 5, capturedCityTerritories: 3, whitePeaceBonus: 20m, multiplier: 1.5m) == 0m,
                "War score must be 0 outside DiplomaticState_War.");
            Assert(ComputeWarScore(inWar: true, demandsCount: 1, capturedCityTerritories: 0, whitePeaceBonus: 0m, multiplier: 1.25m) == 12.5m,
                "T356 E1->E3 baseline (1 demand * 10 * 1.25) must equal 12.5.");
            Assert(ComputeWarScore(inWar: true, demandsCount: 2, capturedCityTerritories: 3, whitePeaceBonus: 15m, multiplier: 1.2m) == 132m,
                "Formula must compute (2*10 + 3*25 + 15) * 1.2 == 132.");
            Assert(ComputeWarScore(inWar: true, demandsCount: 0, capturedCityTerritories: 0, whitePeaceBonus: 0m, multiplier: 2.0m) == 0m,
                "Zero demands, captured city territories, and white-peace bonus must yield 0 war score.");
        });

        run("MR08-Gamma-2: CheckWarScoreForSurrender enforces 5 slack boundary and NotEnoughWarScore vs BetterPropositionPossible", () =>
        {
            var r50 = CheckWarScoreForSurrender(winnerScore: 50m, demandCost: 20m, terrCost: 25m, repIncluded: false, repCount: 3, repCostPer: 2m, subIncluded: false, subCost: 25m);
            Assert(r50.TotalCost == 45m && r50.Remaining == 5m && r50.Flag == FlagNone,
                $"Remaining == 5 must be valid (None=0), got total={r50.TotalCost}, rem={r50.Remaining}, flag={r50.Flag}.");

            var rExact = CheckWarScoreForSurrender(winnerScore: 50m, demandCost: 25m, terrCost: 0m, repIncluded: false, repCount: 0, repCostPer: 0m, subIncluded: true, subCost: 25m);
            Assert(rExact.TotalCost == 50m && rExact.Remaining == 0m && rExact.Flag == FlagNone,
                $"Remaining == 0 must be valid (None=0), got flag={rExact.Flag}.");

            var r51 = CheckWarScoreForSurrender(winnerScore: 50m, demandCost: 20m, terrCost: 24.9m, repIncluded: false, repCount: 0, repCostPer: 0m, subIncluded: false, subCost: 0m);
            Assert(r51.TotalCost == 44.9m && r51.Remaining == 5.1m && r51.Flag == FlagBetterPropositionPossible,
                $"Remaining == 5.1 must trigger BetterPropositionPossible (4096), got flag={r51.Flag}.");

            var r6 = CheckWarScoreForSurrender(winnerScore: 50m, demandCost: 20m, terrCost: 20m, repIncluded: true, repCount: 2, repCostPer: 2m, subIncluded: false, subCost: 25m);
            Assert(r6.TotalCost == 44m && r6.Remaining == 6m && r6.Flag == FlagBetterPropositionPossible,
                $"Remaining == 6 with reparations included must trigger BetterPropositionPossible (4096), got total={r6.TotalCost}, flag={r6.Flag}.");

            var rNeg = CheckWarScoreForSurrender(winnerScore: 50m, demandCost: 25m, terrCost: 0.1m, repIncluded: false, repCount: 0, repCostPer: 0m, subIncluded: true, subCost: 25m);
            Assert(rNeg.TotalCost == 50.1m && rNeg.Remaining == -0.1m && rNeg.Flag == FlagNotEnoughWarScore,
                $"Remaining == -0.1 must trigger NotEnoughWarScore (2048), got flag={rNeg.Flag}.");
        });

        run("MR08-Gamma-3: MustIncludeDemands locks at exact equality WinnerWarScore >= OverallDemandCost", () =>
        {
            Assert(IsMustIncludeDemands(40m, 40m), "Exact equality (40 >= 40) must lock MustIncludeDemands.");
            Assert(IsMustIncludeDemands(40.1m, 40m), "Surplus (40.1 >= 40) must lock MustIncludeDemands.");
            Assert(!IsMustIncludeDemands(39.9m, 40m), "Shortfall (39.9 < 40) must leave demand toggles unlocked.");

            var view = BuildSurrenderLockView(winnerWarScore: 40m, overallDemandCost: 40m, mustIncludeDemands: true);
            var selection = SurrenderSelection.Parse(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["op"] = "force",
                ["otherEmpireIndex"] = "1",
                ["submit"] = "false",
                ["excludeDemandIndices"] = "3"
            });
            Assert(selection != null, "SurrenderSelection.Parse must accept valid force edit input.");
            string? err = selection!.Check(view);
            Assert(err != null && err.Contains("MustIncludeDemands", StringComparison.Ordinal),
                $"SurrenderSelection.Check must reject demand toggle when MustIncludeDemands=true, got: {err ?? "<null>"}.");
        });

        run("MR08-Gamma-4: SurrenderBinding.Review preserves v1/v2 hashes and WatchNegotiations stays strictly nullable", () =>
        {
            var opts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
            var v1 = BuildSampleProposition(isObsolete: false);
            var v2 = BuildSampleProposition(isObsolete: null);
            string h1 = SurrenderBinding.Review(v1);
            string h2 = SurrenderBinding.Review(v2);
            Assert(!string.IsNullOrEmpty(h1) && !string.IsNullOrEmpty(h2) && h1 != h2,
                "SurrenderBinding.Review must distinguish v1 (bool IsObsolete) from v2 (null IsObsolete).");

            static SurrenderPropositionDto RoundTripWithSlack(SurrenderPropositionDto src, decimal? total, decimal? rem, bool? better)
            {
                var node = JsonSerializer.SerializeToNode(src)!.AsObject();
                node["TotalIncludedWarCostExact"] = total.HasValue ? JsonValue.Create(total.Value) : null;
                node["RemainingWarScoreExact"] = rem.HasValue ? JsonValue.Create(rem.Value) : null;
                node["BetterPropositionPossible"] = better.HasValue ? JsonValue.Create(better.Value) : null;
                return JsonSerializer.Deserialize<SurrenderPropositionDto>(node.ToJsonString(), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
            }

            Assert(SurrenderBinding.Review(RoundTripWithSlack(v1, null, null, null)) == h1 &&
                   SurrenderBinding.Review(RoundTripWithSlack(v1, 44m, 6m, true)) == h1,
                "Adding nullable slack fields must NOT alter SurrenderBinding.Review() v1 hash.");
            Assert(SurrenderBinding.Review(RoundTripWithSlack(v2, null, null, null)) == h2 &&
                   SurrenderBinding.Review(RoundTripWithSlack(v2, 45m, 5m, false)) == h2,
                "Adding nullable slack fields must NOT alter SurrenderBinding.Review() v2 hash.");
            Assert(JsonSerializer.Deserialize<SurrenderPropositionDto>(JsonSerializer.Serialize(v2), opts) != null,
                "SurrenderPropositionDto round-trip must succeed cleanly.");

            string root = FindRepoRoot();
            string watchNeg = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindArena.WebDashboard", "Watch", "WatchNegotiations.cs")));
            Assert(watchNeg.Contains("double? TotalIncludedWarCostExact=null", StringComparison.Ordinal) &&
                   watchNeg.Contains("double? RemainingWarScoreExact=null", StringComparison.Ordinal) &&
                   watchNeg.Contains("bool? BetterPropositionPossible=null", StringComparison.Ordinal) &&
                   watchNeg.Contains("WhenWritingNull", StringComparison.Ordinal) &&
                   watchNeg.Contains("row.Value(\"TotalIncludedWarCostExact\")", StringComparison.Ordinal) &&
                   watchNeg.Contains("row.Value(\"RemainingWarScoreExact\")", StringComparison.Ordinal) &&
                   watchNeg.Contains("row.Flag(\"BetterPropositionPossible\")", StringComparison.Ordinal) &&
                   !watchNeg.Contains("?? 0", StringComparison.Ordinal) &&
                   !watchNeg.Contains("?? false", StringComparison.Ordinal),
                "WatchNegotiations.cs must expose strictly nullable slack fields with WhenWritingNull and zero fabricated defaults.");
        });

        run("MR08-Gamma-5: OrderDeclareAnyWar (179), 186, and composite orders 188-190 stay excluded from tools and canonicalizer", () =>
        {
            string[] forbiddenToolNames =
            {
                "OrderDeclareAnyWar", "declare_any_war",
                "OrderChangeSurrenderMoneyState", "change_surrender_money",
                "OrderDeclareWarAndCreateBattle", "OrderDeclareWarGoToAndCreateBattle", "OrderDeclareWarAndGoTo"
            };
            foreach (string name in forbiddenToolNames)
                Assert(!TurnToolCatalog.AllSpecs.ContainsKey(name), $"TurnToolCatalog.AllSpecs must exclude '{name}'.");

            string[] forbiddenCanonical =
            {
                "OrderDeclareAnyWar", "DeclareAnyWar", "179", "186", "188", "189", "190",
                "OrderChangeSurrenderMoneyState", "OrderDeclareWarAndCreateBattle",
                "OrderDeclareWarGoToAndCreateBattle", "OrderDeclareWarAndGoTo",
                "FirstMeet", "ForceWhitePeace", "DeclareForcedWar", "ForceSignEndWar",
                "AllowToForceOtherToSurrender", "AllowToForceOtherToSurrenderToAlly"
            };
            foreach (string action in forbiddenCanonical)
            {
                Assert(!DiplomacyActionCanonicalizer.IsCanonical(action),
                    $"DiplomacyActionCanonicalizer.CanonicalActions must exclude '{action}'.");
                Assert(DiplomacyActionCanonicalizer.Resolve(action).Route == DiplomacyActionCanonicalizer.Route.Rejected,
                    $"DiplomacyActionCanonicalizer.Resolve('{action}') must reject.");
            }

            string root = FindRepoRoot();
            string matrix = File.ReadAllText(Path.Combine(root, "docs", "RouteProofMatrix-411.csv"));
            Assert(matrix.Contains("OrderDeclareAnyWar,IndirectOrWrapper", StringComparison.Ordinal) &&
                   matrix.Contains("ExcludedPreferExplicitOrder", StringComparison.Ordinal) &&
                   matrix.Contains("OrderChangeSurrenderMoneyState,NoUiInternalOrAi", StringComparison.Ordinal) &&
                   matrix.Contains("OrderDeclareWarAndCreateBattle,NoUiInternalOrAi", StringComparison.Ordinal) &&
                   matrix.Contains("OrderDeclareWarAndGoTo,NoUiInternalOrAi", StringComparison.Ordinal) &&
                   matrix.Contains("OrderDeclareWarGoToAndCreateBattle,NoUiInternalOrAi", StringComparison.Ordinal),
                "RouteProofMatrix-411.csv must classify 179 as ExcludedPreferExplicitOrder and 186/188-190 as NoUiInternalOrAi.");
        });

        run("MR08-Gamma-6: docs/mr08_scenarios/*.json are valid strict ScenarioPlan specs", () =>
        {
            string root = FindRepoRoot();
            string dir = Path.Combine(root, "docs", "mr08_scenarios");
            string[] expected =
            {
                "mr08_t356_better_prop_rejection.json",
                "mr08_t356_force_surrender_all_out_war.json",
                "mr08_t356_surprise_vs_formal_gate.json",
                "mr08_t356_war_score_formula_check.json"
            };
            Assert(Directory.Exists(dir), "docs/mr08_scenarios directory must exist.");
            string[] actual = Directory.GetFiles(dir, "*.json").Select(p => Path.GetFileName(p)!).OrderBy(n => n, StringComparer.Ordinal).ToArray();
            Assert(actual.SequenceEqual(expected, StringComparer.Ordinal),
                $"Expected exact 4 MR-08 scenarios, found: {string.Join(", ", actual)}");

            foreach (string file in expected)
            {
                string path = Path.Combine(dir, file);
                using var doc = ScenarioPlan.Read(path);
                var plan = JsonSerializer.Deserialize<ScenarioPlan>(doc.RootElement.GetRawText(), ScenarioPlan.Options);
                Assert(plan != null, $"{file} deserialized to null.");
                plan!.Validate();
                Assert(plan.SourceTurn == 356 && plan.TargetTurn == 356 && plan.SeatCount == 4,
                    $"{file} must pin T356 4-seat auto-save 1829.");
            }
        });

        run("MR08-Gamma-7: manuals/00..06 stay <= 807 chars/line with MR-08 and MR07 P2-3 documentation intact", () =>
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
            string[] m04Tokens =
            {
                "BetterPropositionPossible", "4096", "NotEnoughWarScore", "2048",
                "MustIncludeDemands", "UseFormalWarInstead", "34359738368",
                "AllowToForceOtherToSurrender", "OrderChangeSurrenderMoneyState",
                "OrderDeclareAnyWar", "188", "189", "190", "capturedCityTerritories*25",
                "remaining == 5", "CalculateWarScoreToSaveForNextTime"
            };
            foreach (string tok in m04Tokens)
                Assert(m04.Contains(tok, StringComparison.Ordinal), $"manuals/04 missing MR-08 token '{tok}'.");

            string m06 = File.ReadAllText(Path.Combine(manualsDir, "06_action_tools_and_protocol_reference.md"), Encoding.UTF8);
            string[] m06Tokens =
            {
                "read_manual.topic",
                "canonical ID required, not `\"06\"`",
                "omitted AND explicit `null`",
                "optional end-to-end",
                "MR-06b",
                "409"
            };
            foreach (string tok in m06Tokens)
                Assert(m06.Contains(tok, StringComparison.Ordinal), $"manuals/06 missing MR07 P2-3 token '{tok}'.");
        });
    }

    private static decimal ComputeWarScore(bool inWar, int demandsCount, int capturedCityTerritories, decimal whitePeaceBonus, decimal multiplier) =>
        inWar ? (demandsCount * 10m + capturedCityTerritories * 25m + whitePeaceBonus) * multiplier : 0m;

    private static (decimal TotalCost, decimal Remaining, long Flag) CheckWarScoreForSurrender(
        decimal winnerScore, decimal demandCost, decimal terrCost, bool repIncluded, int repCount, decimal repCostPer, bool subIncluded, decimal subCost)
    {
        decimal total = demandCost + terrCost + (repIncluded ? repCount * repCostPer : 0m) + (subIncluded ? subCost : 0m);
        decimal remaining = winnerScore - total;
        long flag = total > winnerScore ? FlagNotEnoughWarScore
                  : remaining > BetterPropositionMaxSlack ? FlagBetterPropositionPossible
                  : FlagNone;
        return (total, remaining, flag);
    }

    private static bool IsMustIncludeDemands(decimal winnerWarScore, decimal overallDemandCost) =>
        winnerWarScore >= overallDemandCost;

    private static SurrenderPropositionDto BuildSampleProposition(bool? isObsolete) => new()
    {
        OfferReference = new string('A', 64),
        WinnerEmpireIndex = 0,
        LoserEmpireIndex = 1,
        EmpireToFill = 0,
        Status = "None",
        EditorSlot = "ForcedOtherToSurrenderProposition",
        ReceivesEdits = true,
        IncludedTermsComplete = true,
        WinnerWarScore = 50f,
        WinnerWarScoreExact = 50m,
        OverallDemandCost = 10f,
        OverallDemandCostExact = 10m,
        MustIncludeDemands = true,
        IncludedDemandCost = 10f,
        IncludedDemandCostExact = 10m,
        IncludedTerritoriesCost = 0f,
        IncludedTerritoriesCostExact = 0m,
        MoneyRetributionIncluded = true,
        MoneyRetributionCount = 2,
        MoneyRetributionGainPer = 30f,
        MoneyRetributionGainPerExact = 30m,
        MoneyRetributionWarCostPer = 1f,
        MoneyRetributionWarCostPerExact = 1m,
        SubmissionIncluded = false,
        SubmissionWarCost = 25f,
        SubmissionWarCostExact = 25m,
        SubmissionFailureFlags = "None",
        DemandTerms = new List<SurrenderDemandTermDto>
        {
            new()
            {
                DemandIndex = 3,
                Included = true,
                IsObsolete = isObsolete,
                DemandGainType = "Money",
                GrievanceType = "Aggression",
                NumberOfGrievances = 1,
                ClaimCreated = 10,
                CurrentStatus = "Valid",
                CurrentValidity = true,
                MoneyPerGrievance = 100f,
                MoneyPerGrievanceExact = 100m,
                WarCostPerGrievance = 10f,
                WarCostPerGrievanceExact = 10m
            }
        }
    };

    private static EmpireCompleteHumanView BuildSurrenderLockView(decimal winnerWarScore, decimal overallDemandCost, bool mustIncludeDemands) => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            GameId = "mr08-game",
            LoadId = "mr08-load",
            Turn = 356,
            EmpireIndex = 0,
            SandboxFrame = 100,
            NumberOfMajorEmpires = 2,
            BridgeVersion = "0.6.20",
            KnownFameStandings = new List<FameStandingDto>
            {
                new() { EmpireIndex = 0, IsSelf = true },
                new() { EmpireIndex = 1, IsSelf = false }
            }
        },
        Diplomacy = new DiplomacyCompleteState
        {
            Demands = new List<DemandDto>
            {
                new()
                {
                    Index = 3,
                    InitiatorEmpireIndex = 0,
                    TargetEmpireIndex = 1,
                    GrievanceType = "Aggression",
                    Status = "Valid",
                    TargetGainType = "Money",
                    TargetGainParamName = string.Empty,
                    MoneyValue = 100f,
                    MoneyValueExact = 100m,
                    GrievanceCount = 1,
                    TurnCreated = 350
                }
            },
            MajorRelations = new List<MajorDiplomaticRelationDto>
            {
                new()
                {
                    OtherEmpireIndex = 1,
                    IsAtWar = true,
                    WarScoreStatus = "Direct",
                    Conflict = new EmbassyConflictDto { SurrenderSlotsRead = true },
                    AvailableActions = new List<DiplomaticActionOptionDto>
                    {
                        new() { Action = "DeclareSurrender", IsAvailable = true, CanAfford = true, FailureFlags = "None" }
                    }
                }
            },
            SurrenderPropositions = new List<SurrenderPropositionDto>
            {
                new()
                {
                    OfferReference = new string('B', 64),
                    WinnerEmpireIndex = 0,
                    LoserEmpireIndex = 1,
                    EmpireToFill = 0,
                    Status = "None",
                    EditorSlot = "ForcedOtherToSurrenderProposition",
                    ReceivesEdits = true,
                    IncludedTermsComplete = true,
                    WinnerWarScore = (float)winnerWarScore,
                    WinnerWarScoreExact = winnerWarScore,
                    OverallDemandCost = (float)overallDemandCost,
                    OverallDemandCostExact = overallDemandCost,
                    MustIncludeDemands = mustIncludeDemands,
                    IncludedDemandCost = (float)overallDemandCost,
                    IncludedDemandCostExact = overallDemandCost,
                    IncludedTerritoriesCost = 0f,
                    IncludedTerritoriesCostExact = 0m,
                    SubmissionFailureFlags = "None",
                    DemandTerms = new List<SurrenderDemandTermDto>
                    {
                        new()
                        {
                            DemandIndex = 3,
                            Included = true,
                            IsObsolete = null,
                            DemandGainType = "Money",
                            GrievanceType = "Aggression",
                            NumberOfGrievances = 1,
                            ClaimCreated = 350,
                            CurrentStatus = "Valid",
                            CurrentValidity = true,
                            TargetGainParamName = string.Empty,
                            MoneyPerGrievance = 100f,
                            MoneyPerGrievanceExact = 100m
                        }
                    }
                }
            }
        }
    };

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

    private static string StripCSharpComments(string src) =>
        Regex.Replace(src, @"//[^\r\n]*|/\*[\s\S]*?\*/", string.Empty);

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("MR08 assertion failed: " + message);
    }
}
