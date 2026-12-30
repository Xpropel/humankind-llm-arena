using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-03 tests for MandatoryDecisionService legacy soft-gate annotation and unclipped demand types,
/// PromptBudget HighCapacity1M70 queue/quarter/infra/breakdown resolvers, Settlement/Core wiring,
/// and MilitaryAndDiplomacyPromptSection partial split.
/// </summary>
public static class SR03PromptSchemaTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR03-1: MandatoryDecisionService documents DefaultSoftGateDegradeAfterRound as legacy compat and WakeUp renders all incoming demand types", () =>
        {
            Assert(MandatoryDecisionService.DefaultSoftGateDegradeAfterRound == 10,
                "DefaultSoftGateDegradeAfterRound must stay 10 for legacy caller signature compatibility.");

            string root = FindRepoRoot();
            string mdsSrc = File.ReadAllText(Path.Combine(root, "src/HumankindArena.CliHost/MandatoryDecisionService.cs"), Encoding.UTF8);
            string wakeSrc = File.ReadAllText(Path.Combine(root, "src/HumankindArena.CliHost/MandatoryDecisionService.WakeUp.cs"), Encoding.UTF8);
            Assert(mdsSrc.Contains("legacy caller signature compatibility", StringComparison.Ordinal),
                "MandatoryDecisionService.cs must document DefaultSoftGateDegradeAfterRound as legacy compatibility only.");
            Assert(wakeSrc.Contains("EvaluateMultiTurnDeferrableNoticesForPolicy(", StringComparison.Ordinal) &&
                   wakeSrc.Contains("policy?.IsHighCapacity == true", StringComparison.Ordinal),
                "MandatoryDecisionService.WakeUp.cs must gate unclipped demand types under HighCapacity while preserving legacy .Take(3).");

            var view = BuildBaseView();
            view.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = 1 });
            view.Diplomacy = new DiplomacyCompleteState
            {
                MajorRelations = new List<MajorDiplomaticRelationDto>
                {
                    new MajorDiplomaticRelationDto { OtherEmpireIndex = 1, DiplomaticState = "Peace" }
                },
                Demands = Enumerable.Range(1, 5).Select(i => new DemandDto
                {
                    InitiatorEmpireIndex = 1,
                    TargetEmpireIndex = 0,
                    GrievanceType = $"DemandType_{i:D2}",
                    Status = "Valid"
                }).ToList()
            };
            var legNotices = MandatoryDecisionService.EvaluateMultiTurnDeferrableNotices(view);
            string legDemandLine = legNotices.FirstOrDefault(n => n.Contains("incoming Demand(s)", StringComparison.Ordinal)) ?? string.Empty;
            var hiNotices = MandatoryDecisionService.EvaluateMultiTurnDeferrableNoticesForPolicy(view, PromptBudgetPolicy.HighCapacity1M70);
            string hiDemandLine = hiNotices.FirstOrDefault(n => n.Contains("incoming Demand(s)", StringComparison.Ordinal)) ?? string.Empty;
            Assert(legDemandLine.Contains("+2 more; use view_panel", StringComparison.Ordinal),
                $"Legacy EvaluateMultiTurnDeferrableNotices must keep +2 more overflow marker:\n{legDemandLine}");
            Assert(hiDemandLine.Contains("DemandType_01", StringComparison.Ordinal) &&
                   hiDemandLine.Contains("DemandType_05", StringComparison.Ordinal) &&
                   !hiDemandLine.Contains("more; use", StringComparison.Ordinal),
                $"HighCapacity EvaluateMultiTurnDeferrableNoticesForPolicy must list all 5 incoming demand types:\n{hiDemandLine}");
        });

        run("SR03-2: PromptBudget queue, buyout preview, quarter group, infrastructure, and breakdown resolvers scale monotonically", () =>
        {
            var leg = PromptBudgetPolicy.Legacy80K;
            var mid = PromptBudgetPolicy.FromContextWindow(500_000, 0.70, true);
            var hi = PromptBudgetPolicy.HighCapacity1M70;
            var v0 = PromptVerbosity.ForLevel(0);
            var v1 = PromptVerbosity.ForLevel(1);
            var v2 = PromptVerbosity.ForLevel(2);
            var v3 = PromptVerbosity.ForLevel(3);

            Assert(PromptBudget.ResolveMaxQueueRows(v0, leg) == 8 &&
                   PromptBudget.ResolveMaxQueueRows(v1, leg) == 5 &&
                   PromptBudget.ResolveMaxQueueRows(v2, leg) == 3 &&
                   PromptBudget.ResolveMaxQueueRows(v3, leg) == 1 &&
                   PromptBudget.ResolveMaxQueueRows(v0, hi) == 24 &&
                   PromptBudget.ResolveMaxQueueRows(v1, hi) == 16 &&
                   PromptBudget.ResolveMaxQueueRows(v2, hi) == 10 &&
                   PromptBudget.ResolveMaxQueueRows(v3, hi) == 6 &&
                   PromptBudget.ResolveMaxQueueRows(v0, mid) > 8 &&
                   PromptBudget.ResolveMaxQueueRows(v0, mid) < 24,
                "ResolveMaxQueueRows scaling mismatch.");

            Assert(PromptBudget.ResolveMaxQueueRowsWithBuyoutPreview(leg) == 2 &&
                   PromptBudget.ResolveMaxQueueRowsWithBuyoutPreview(hi) == 12 &&
                   PromptBudget.ResolveMaxQueueRowsWithBuyoutPreview(mid) > 2 &&
                   PromptBudget.ResolveMaxQueueRowsWithBuyoutPreview(mid) < 12,
                "ResolveMaxQueueRowsWithBuyoutPreview scaling mismatch.");

            Assert(PromptBudget.ResolveMaxCompactQuarterGroups(leg) == 4 &&
                   PromptBudget.ResolveMaxCompactQuarterGroups(hi) == 24 &&
                   PromptBudget.ResolveMaxCompactQuarterGroups(mid) > 4 &&
                   PromptBudget.ResolveMaxCompactQuarterGroups(mid) < 24,
                "ResolveMaxCompactQuarterGroups scaling mismatch.");

            Assert(PromptBudget.ShouldCompactInfrastructures(11, v0, leg) &&
                   !PromptBudget.ShouldCompactInfrastructures(11, v0, hi) &&
                   PromptBudget.ShouldCompactInfrastructures(41, v0, hi) &&
                   PromptBudget.ShouldCompactInfrastructures(6, v1, leg) &&
                   !PromptBudget.ShouldCompactInfrastructures(15, v1, hi),
                "ShouldCompactInfrastructures scaling mismatch.");

            Assert(PromptBudget.ResolveEmpireBreakdownTopN(v0, leg) == 3 &&
                   PromptBudget.ResolveEmpireBreakdownTopN(v1, leg) == 2 &&
                   PromptBudget.ResolveEmpireBreakdownTopN(v0, hi) == 16 &&
                   PromptBudget.ResolveEmpireBreakdownTopN(v1, hi) == 8 &&
                   PromptBudget.ResolveEmpireBreakdownTopN(v0, mid) > 3 &&
                   PromptBudget.ResolveEmpireBreakdownTopN(v0, mid) < 16,
                "ResolveEmpireBreakdownTopN scaling mismatch.");
        });

        run("SR03-3: AppendBuiltAssetsLines clips compact quarter groups at 4 on Legacy80K and keeps all 8 groups on HighCapacity1M70", () =>
        {
            var city = new SettlementCompleteState
            {
                SettlementGuid = 6001UL,
                Name = "Metro",
                Status = "City",
                BuiltInfrastructures = Enumerable.Range(1, 14).Select(i => new BuiltInfrastructureDto
                {
                    DefinitionName = $"Infra_Test_{i:D2}"
                }).ToList()
            };
            var quarters = new List<DistrictCompleteState>();
            for (int g = 1; g <= 8; g++)
            {
                for (int k = 0; k < 2; k++)
                {
                    quarters.Add(new DistrictCompleteState
                    {
                        DefinitionName = $"Extension_Group_{g:D2}",
                        DistrictType = "Extension",
                        Column = g,
                        Row = k
                    });
                }
            }

            var mi = typeof(TurnPromptAssembler).GetMethod(
                "AppendBuiltAssetsLines",
                BindingFlags.NonPublic | BindingFlags.Static,
                null,
                new[]
                {
                    typeof(StringBuilder),
                    typeof(SettlementCompleteState),
                    typeof(List<DistrictCompleteState>),
                    typeof(string),
                    typeof(PromptVerbosity),
                    typeof(bool),
                    typeof(PromptBudgetPolicy)
                },
                null);
            Assert(mi != null, "Missing policy-aware AppendBuiltAssetsLines.");

            var sbLeg = new StringBuilder();
            bool defLeg = (bool)mi!.Invoke(null, new object[] { sbLeg, city, quarters, "Metro", PromptVerbosity.Full, false, PromptBudgetPolicy.Legacy80K })!;
            string legText = sbLeg.ToString();

            var sbHi = new StringBuilder();
            bool defHi = (bool)mi.Invoke(null, new object[] { sbHi, city, quarters, "Metro", PromptVerbosity.Full, false, PromptBudgetPolicy.HighCapacity1M70 })!;
            string hiText = sbHi.ToString();

            Assert(defLeg && legText.Contains("+4 more type(s)", StringComparison.Ordinal),
                $"Legacy80K AppendBuiltAssetsLines must compact infras (>10) and cap quarter groups at 4:\n{legText}");
            Assert(!defHi &&
                   !hiText.Contains("more type(s)", StringComparison.Ordinal) &&
                   hiText.Contains("Extension_Group_08", StringComparison.Ordinal) &&
                   hiText.Contains("Infra_Test_14", StringComparison.Ordinal),
                $"HighCapacity1M70 AppendBuiltAssetsLines must render all 8 quarter groups and 14 infrastructures:\n{hiText}");
        });

        run("SR03-4: MilitaryAndDiplomacyPromptSection partial split preserves headroom, reflection helpers, and V067/SR02 invariants", () =>
        {
            string root = FindRepoRoot();
            string milMain = Path.Combine(root, "src/HumankindArena.CliHost/Prompts/Sections/MilitaryAndDiplomacyPromptSection.cs");
            string milHelpers = Path.Combine(root, "src/HumankindArena.CliHost/Prompts/Sections/MilitaryAndDiplomacyPromptSection.Helpers.cs");
            Assert(File.Exists(milHelpers), "Missing MilitaryAndDiplomacyPromptSection.Helpers.cs partial.");

            int mainLines = CountLines(milMain);
            int helperLines = CountLines(milHelpers);
            Assert(mainLines <= 860 && helperLines <= 200,
                $"Split line bounds exceeded: main={mainLines} (<=860), helpers={helperLines} (<=200).");

            var miShorten = typeof(TurnPromptAssembler).GetMethod("ShortenCompactDiagnostics", BindingFlags.NonPublic | BindingFlags.Static);
            var miOrderForeign = typeof(TurnPromptAssembler).GetMethod("OrderVisibleForeignArmiesForPrompt", BindingFlags.NonPublic | BindingFlags.Static);
            var miOrderRel = typeof(TurnPromptAssembler).GetMethod("OrderMajorRelationsForPrompt", BindingFlags.NonPublic | BindingFlags.Static);
            var miFilterEmb = typeof(TurnPromptAssembler).GetMethod("FilterEmbassyOptionsWithoutExpansion", BindingFlags.NonPublic | BindingFlags.Static);
            Assert(miShorten != null && miOrderForeign != null && miOrderRel != null && miFilterEmb != null,
                "Moved partial helper methods must remain reachable on typeof(TurnPromptAssembler).");

            string mainSrc = File.ReadAllText(milMain, Encoding.UTF8);
            Assert(mainSrc.Contains("var (militarySubBudget, diplomacySubBudget) = PromptBudget.ResolveL29SubBudgets(v.Level);", StringComparison.Ordinal) &&
                   mainSrc.Contains("ResolveMaxForeignUnitsShown(", StringComparison.Ordinal) &&
                   mainSrc.Contains("ResolveTradeOfferSummaryLimits(", StringComparison.Ordinal) &&
                   mainSrc.Contains("ResolveMaxMinorFactionsShown(", StringComparison.Ordinal),
                "MilitaryAndDiplomacyPromptSection.cs must preserve V067 C-C3 and SR-02 HighCapacity wiring.");

            string settSrc = File.ReadAllText(Path.Combine(root, "src/HumankindArena.CliHost/Prompts/Sections/SettlementPromptSection.cs"), Encoding.UTF8);
            string coreSrc = File.ReadAllText(Path.Combine(root, "src/HumankindArena.CliHost/Prompts/Sections/CoreAndEconomyPromptSection.cs"), Encoding.UTF8);
            Assert(settSrc.Contains("PromptBudget.ResolveMaxCompactQuarterGroups(policy)", StringComparison.Ordinal) &&
                   settSrc.Contains("PromptBudget.ShouldCompactInfrastructures(", StringComparison.Ordinal) &&
                   settSrc.Contains("PromptBudget.ResolveMaxQueueRows(v, policy)", StringComparison.Ordinal) &&
                   coreSrc.Contains("PromptBudget.ResolveEmpireBreakdownTopN(v, ctx.BudgetPolicy)", StringComparison.Ordinal),
                "SettlementPromptSection and CoreAndEconomyPromptSection must wire SR-03 PromptBudget resolvers.");
        });
    }

    private static int CountLines(string path)
    {
        string text = File.ReadAllText(path, Encoding.UTF8);
        return text.Split('\n').Length - (text.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
    }

    private static EmpireCompleteHumanView BuildBaseView() => new EmpireCompleteHumanView
    {
        Meta = new TurnMetaAndVictoryState
        {
            EmpireIndex = 0,
            Turn = 31,
            NumberOfMajorEmpires = 4,
            KnownFameStandings = new List<FameStandingDto> { new FameStandingDto { EmpireIndex = 0 } }
        },
        EraAndCulture = new EraAndCultureState { CurrentEraIndex = 2 },
        Diplomacy = new DiplomacyCompleteState(),
        Technology = new TechnologyCompleteState(),
        Economy = new EconomyAndResourcesState(),
        Military = new MilitaryCompleteState(),
        Settlements = new List<SettlementCompleteState>()
    };

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new InvalidOperationException($"Could not locate HumankindLLMArena.sln above {AppContext.BaseDirectory}.");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("ASSERTION FAILED: " + message);
    }
}
