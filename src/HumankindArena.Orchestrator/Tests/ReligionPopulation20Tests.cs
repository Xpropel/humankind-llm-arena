using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static class ReligionPopulation20Tests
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

    private static string StripComments(string source)
    {
        string noBlock = Regex.Replace(source, @"/\*.*?\*/", string.Empty, RegexOptions.Singleline);
        return Regex.Replace(noBlock, @"//[^\r\n]*", string.Empty);
    }

    private static EmpireCompleteHumanView BuildModernView(int unitRows, decimal? nativeTotalPop, decimal? nativeUnits)
    {
        var view = new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.20",
                GameId = "game-relpop20",
                LoadId = "load-relpop20",
                SandboxFrame = 240,
                Turn = 24,
                WorldWidth = 76,
                WorldHeight = 43,
                WorldWrap = true,
                EmpireIndex = 0,
                EmpireName = "Babylonians",
                NumberOfMajorEmpires = 4,
                IsAlive = true,
                FameLeaderboardEnabled = true,
                OwnFameExact = 420m,
                OwnFameRank = 0,
                KnownFameStandings = new List<FameStandingDto>
                {
                    new() { EmpireIndex = 0, EmpireName = "Babylonians", IsSelf = true, IsAlive = true, EraIndex = 1, Rank = 0 }
                },
                EmpireInfo = new EmpireInfoExtraDto
                {
                    PopulationTotal = 6f,
                    PopulationTotalExact = 6m
                }
            },
            EraAndCulture = new EraAndCultureState
            {
                CurrentEraIndex = 1,
                CurrentEraName = "Ancient",
                CurrentFactionName = "Civilization_Era1_Babylon",
                CurrentFactionLocalizedName = "Babylonians",
                AffinityOrientation = "Scientist",
                EraStarsEarned = 2,
                EraStarsRequired = 7
            },
            Economy = new EconomyAndResourcesState
            {
                MoneyStock = 100f,
                MoneyStockExact = 100m,
                InfluenceStock = 50f,
                InfluenceStockExact = 50m,
                CityCap = 2,
                CityCountingTowardCap = 1,
                TotalCitiesPopulation = 6,
                TotalArmiesPopulation = 1,
                TotalPopulationAndUnitsExact = nativeTotalPop,
                TotalUnitsCountExact = nativeUnits
            },
            Religion = new ReligionCompleteState
            {
                StateReligionIndex = -1,
                CanCreateFirstReligion = false,
                FirstReligionPopulationThreshold = 10,
                Tenets = new List<TenetDto>
                {
                    new() { DefinitionName = "ReligionTenet_Tier0_Tenet01", TierIndex = 0, IsAvailable = true }
                }
            },
            Military = new MilitaryCompleteState
            {
                OwnArmyCount = unitRows > 0 ? 1 : 0,
                OwnArmiesTotalCount = unitRows > 0 ? 1 : 0,
                OwnArmies = unitRows > 0
                    ? new List<ArmyCompleteState>
                    {
                        new()
                        {
                            ArmyGuid = 9001UL,
                            OwnerEmpireIndex = 0,
                            UnitsTotalCount = unitRows,
                            Units = Enumerable.Range(1, unitRows)
                                .Select(i => new UnitCompleteState { UnitGuid = (ulong)(9100 + i), DefinitionName = "Unit_Era1_Scout" })
                                .ToList()
                        }
                    }
                    : new List<ArmyCompleteState>()
            }
        };
        return view;
    }

    private static (bool VerifiedOk, string Feedback) InvokeSocietyDiff(
        EmpireCompleteHumanView before,
        EmpireCompleteHumanView after,
        string tenetName)
    {
        var mi = typeof(SimulationOrderToolHandler).GetMethod(
            "TryVerifySocietyAndDiplomacyDiff",
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
        Assert(mi != null, "TryVerifySocietyAndDiplomacyDiff method must exist.");
        var p = new Dictionary<string, string> { ["tenetName"] = tenetName };
        var cmd = new GameActionCommandDto { ActionId = "rel-pop-diff", ActionType = "choose_religious_tenet", Parameters = p };
        var res = new GameActionResultDto { ActionId = "rel-pop-diff", Succeeded = false, OrderType = "OrderCreateFirstReligion" };
        var result = ((bool VerifiedOk, string Feedback)?)mi!.Invoke(null, new object[] { 0, cmd, res, before, after, p, "choose_religious_tenet", Math.Max(1, after.Meta.WorldWidth) });
        Assert(result.HasValue, "choose_religious_tenet must be handled by TryVerifySocietyAndDiplomacyDiff.");
        return result!.Value;
    }

    private static string AssemblePrompt(EmpireCompleteHumanView view)
    {
        string manualsDir = Path.Combine(FindRepoRoot(), "manuals");
        var (prompt, _) = TurnPromptAssembler.Assemble(view, new ManualRepository(manualsDir));
        return prompt;
    }

    public static void Run(ref int passed, ref int failed)
    {
        int localPassed = passed;
        int localFailed = failed;
        Run((name, test) =>
        {
            try
            {
                test();
                localPassed++;
                Console.WriteLine($"  [PASS] {name}");
            }
            catch (Exception ex)
            {
                localFailed++;
                Console.WriteLine($"  [FAIL] {name} -> {ex.Message}\n{ex.StackTrace}");
            }
        });
        passed = localPassed;
        failed = localFailed;
    }

    public static void Run(Action<string, Action> runTest)
    {
        runTest("ReligionPop20-1: Native TotalPopulationAndUnitsExact=10 overrides stale 6+1 and ignores 20 military unit rows", () =>
        {
            var view = BuildModernView(unitRows: 20, nativeTotalPop: 10m, nativeUnits: 4m);

            Assert(EnginePanelInspector.ResolveNativeTotalPopulation(view) == 10m,
                $"Expected native total population 10, got {EnginePanelInspector.ResolveNativeTotalPopulation(view)}.");
            Assert(EnginePanelInspector.ResolveNativeUnitsCount(view) == 4m &&
                   EnginePanelInspector.ResolveLiveArmiesPopulation(view) == 4,
                $"Expected native units count 4 (ignoring 20 OwnArmies rows), got {EnginePanelInspector.ResolveLiveArmiesPopulation(view)}.");

            string relPanel = EnginePanelInspector.InspectPanel(view, "religion", null);
            Assert(relPanel.Contains("`10` (founding threshold met: 10)", StringComparison.Ordinal) &&
                   relPanel.Contains("`Units=4`", StringComparison.Ordinal) &&
                   !relPanel.Contains("`26`", StringComparison.Ordinal) &&
                   !relPanel.Contains("Armies=20", StringComparison.Ordinal) &&
                   !relPanel.Contains("`7/10`", StringComparison.Ordinal),
                $"Religion panel must render native SumOfPopulationAndUnits=10 instead of stale 6+1 or 20 rows:\n{relPanel}");

            string empPanel = EnginePanelInspector.InspectPanel(view, "empire", null);
            Assert(empPanel.Contains("Settlement Population 6 (Units=4, Total Empire Pop=10)", StringComparison.Ordinal) &&
                   !empPanel.Contains("Total Empire Pop=26", StringComparison.Ordinal) &&
                   !empPanel.Contains("Armies=20", StringComparison.Ordinal),
                $"Empire panel must render native Total Empire Pop=10:\n{empPanel}");

            string prompt = AssemblePrompt(view);
            Assert(prompt.Contains("TotalPop=`10` (Units=`4`)", StringComparison.Ordinal) &&
                   prompt.Contains("TotalEmpirePopulation=`10/10`", StringComparison.Ordinal) &&
                   !prompt.Contains("TotalPop=`26`", StringComparison.Ordinal) &&
                   !prompt.Contains("TotalPop=`7`", StringComparison.Ordinal) &&
                   !prompt.Contains("Armies=`20`", StringComparison.Ordinal),
                $"Prompt [L2.3]/[L2.7] must render native TotalPop=10 and TotalEmpirePopulation=10/10:\n{prompt}");

            var (canPick, reason) = ActionAvailabilityEvaluator.EvaluateToolAvailability("pick_tenet", view);
            Assert(!canPick && reason.Contains("TotalPop=10/10", StringComparison.Ordinal) &&
                   !reason.Contains("TotalPop=7", StringComparison.Ordinal) &&
                   !reason.Contains("TotalPop=26", StringComparison.Ordinal),
                $"pick_tenet unavailability reason must report native TotalPop=10/10 (got: {reason}).");

            var after = BuildModernView(unitRows: 20, nativeTotalPop: 10m, nativeUnits: 4m);
            after.Meta.SandboxFrame = 241;
            var diff = InvokeSocietyDiff(view, after, "ReligionTenet_Tier0_Tenet01");
            Assert(!diff.VerifiedOk &&
                   diff.Feedback.Contains("Total population 10, founding threshold 10", StringComparison.Ordinal) &&
                   !diff.Feedback.Contains("Total population 7", StringComparison.Ordinal),
                $"StateDiffVerifier must report native Total population 10 (got: {diff.Feedback}).");
        });

        runTest("ReligionPop20-2: Bridge 0.6.20 with null TotalPopulationAndUnitsExact and 12 OwnArmies units renders unknown (never 12)", () =>
        {
            var view = BuildModernView(unitRows: 12, nativeTotalPop: null, nativeUnits: null);

            Assert(EnginePanelInspector.ResolveNativeTotalPopulation(view) == null,
                $"Bridge 0.6.20 must fail closed to null when TotalPopulationAndUnitsExact is null, got {EnginePanelInspector.ResolveNativeTotalPopulation(view)}.");
            Assert(EnginePanelInspector.ResolveNativeUnitsCount(view) == null &&
                   EnginePanelInspector.ResolveLiveArmiesPopulation(view) != 12,
                $"Bridge 0.6.20 must never count OwnArmies unit rows (12), got {EnginePanelInspector.ResolveLiveArmiesPopulation(view)}.");

            string relPanel = EnginePanelInspector.InspectPanel(view, "religion", null);
            Assert(relPanel.Contains("**Total Empire Pop**: `unknown` (founding threshold: 10)", StringComparison.Ordinal) &&
                   !relPanel.Contains("Armies=12", StringComparison.Ordinal) &&
                   !relPanel.Contains("`18`", StringComparison.Ordinal) &&
                   !relPanel.Contains("`12`", StringComparison.Ordinal),
                $"Religion panel must render unknown (never 12 or 18) when native pop is absent on 0.6.20:\n{relPanel}");

            string empPanel = EnginePanelInspector.InspectPanel(view, "empire", null);
            Assert(empPanel.Contains("Settlement Population 6 (Total Empire Pop=unknown)", StringComparison.Ordinal) &&
                   !empPanel.Contains("Armies=12", StringComparison.Ordinal) &&
                   !empPanel.Contains("Total Empire Pop=18", StringComparison.Ordinal),
                $"Empire panel must render Total Empire Pop=unknown without counting military rows:\n{empPanel}");

            string prompt = AssemblePrompt(view);
            Assert(prompt.Contains("TotalPop=`unknown`", StringComparison.Ordinal) &&
                   prompt.Contains("TotalEmpirePopulation=`unknown/10`", StringComparison.Ordinal) &&
                   !prompt.Contains("TotalPop=`18`", StringComparison.Ordinal) &&
                   !prompt.Contains("TotalPop=`12`", StringComparison.Ordinal) &&
                   !prompt.Contains("Armies=`12`", StringComparison.Ordinal),
                $"Prompt [L2.3]/[L2.7] must render unknown when native pop is null on 0.6.20:\n{prompt}");

            var (canPick, reason) = ActionAvailabilityEvaluator.EvaluateToolAvailability("pick_tenet", view);
            Assert(!canPick && reason.Contains("TotalPop=unknown/10", StringComparison.Ordinal) &&
                   !reason.Contains("12", StringComparison.Ordinal) &&
                   !reason.Contains("7", StringComparison.Ordinal),
                $"pick_tenet failure reason must report TotalPop=unknown/10 (got: {reason}).");

            var after = BuildModernView(unitRows: 12, nativeTotalPop: null, nativeUnits: null);
            after.Meta.SandboxFrame = 241;
            var diff = InvokeSocietyDiff(view, after, "ReligionTenet_Tier0_Tenet01");
            Assert(!diff.VerifiedOk &&
                   diff.Feedback.Contains("Total population unknown, founding threshold 10", StringComparison.Ordinal) &&
                   !diff.Feedback.Contains("Total population 12", StringComparison.Ordinal) &&
                   !diff.Feedback.Contains("Total population 7", StringComparison.Ordinal),
                $"StateDiffVerifier must report Total population unknown (got: {diff.Feedback}).");
        });

        runTest("ReligionPop20-3: Genuine 0m is preserved as 0 (not unknown) while negative sentinels fail closed", () =>
        {
            var zeroView = BuildModernView(unitRows: 5, nativeTotalPop: 0m, nativeUnits: 0m);
            zeroView.Meta.EmpireInfo.PopulationTotal = 0f;
            zeroView.Meta.EmpireInfo.PopulationTotalExact = 0m;

            Assert(EnginePanelInspector.ResolveNativeTotalPopulation(zeroView) == 0m &&
                   EnginePanelInspector.ResolveNativeUnitsCount(zeroView) == 0m &&
                   EnginePanelInspector.ResolveLiveArmiesPopulation(zeroView) == 0,
                "Genuine 0m native population/units must be preserved as 0.");

            string relPanel = EnginePanelInspector.InspectPanel(zeroView, "religion", null);
            Assert(relPanel.Contains("**Total Empire Pop**: `0/10` (`Units=0`)", StringComparison.Ordinal) &&
                   !relPanel.Contains("**Total Empire Pop**: `unknown`", StringComparison.Ordinal),
                $"Religion panel must preserve genuine 0/10 rather than unknown:\n{relPanel}");

            string empPanel = EnginePanelInspector.InspectPanel(zeroView, "empire", null);
            Assert(empPanel.Contains("Settlement Population 0 (Units=0, Total Empire Pop=0)", StringComparison.Ordinal),
                $"Empire panel must preserve genuine 0:\n{empPanel}");

            string prompt = AssemblePrompt(zeroView);
            Assert(prompt.Contains("TotalPop=`0` (Units=`0`)", StringComparison.Ordinal) &&
                   prompt.Contains("TotalEmpirePopulation=`0/10`", StringComparison.Ordinal),
                $"Prompt must preserve genuine 0:\n{prompt}");

            zeroView.Religion.FirstReligionPopulationThreshold = null;
            var (canPickZero, zeroReason) = ActionAvailabilityEvaluator.EvaluateToolAvailability("pick_tenet", zeroView);
            Assert(!canPickZero && zeroReason.Contains("TotalPop=0)", StringComparison.Ordinal) &&
                   !zeroReason.Contains("unknown", StringComparison.Ordinal),
                $"Genuine 0m with null threshold must report TotalPop=0 (got: {zeroReason}).");

            // Negative corrupt reading fails closed to null/unknown on 0.6.20.
            var negView = BuildModernView(unitRows: 5, nativeTotalPop: -1m, nativeUnits: -2m);
            Assert(EnginePanelInspector.ResolveNativeTotalPopulation(negView) == null &&
                   EnginePanelInspector.ResolveNativeUnitsCount(negView) == null,
                "Negative population/unit readings must fail closed to null.");
        });

        runTest("ReligionPop20-4: Source guard confirms MetaEraEconomyExtractor & SandboxAccess read SumOfPopulationAndUnits via TryGetSimMajorEmpire with zero LocalEmpire reads", () =>
        {
            string root = FindRepoRoot();
            string sandboxSrc = StripComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "SandboxAccess.cs")));
            string metaSrc = StripComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "MetaEraEconomyExtractor.cs")));
            string forbidden = "Local" + "Empire";

            Assert(sandboxSrc.Contains("\"SumOfPopulationAndUnits\"", StringComparison.Ordinal) &&
                   sandboxSrc.Contains("\"SumOfUnits\"", StringComparison.Ordinal) &&
                   sandboxSrc.Contains("\"Amplitude.Framework.Simulation.Property\"", StringComparison.Ordinal) &&
                   sandboxSrc.Contains("TryGetSimMajorEmpire(viewerEmpireIndex)", StringComparison.Ordinal) &&
                   sandboxSrc.Contains("FiUnitGuid", StringComparison.Ordinal) &&
                   sandboxSrc.Contains("NativeValue.ExactPrice(", StringComparison.Ordinal) &&
                   sandboxSrc.Contains("TryReadMajorEmpireSumOfPopulationAndUnits", StringComparison.Ordinal) &&
                   sandboxSrc.Contains("TryReadMajorEmpireSumOfUnits", StringComparison.Ordinal) &&
                   !sandboxSrc.Contains(forbidden, StringComparison.Ordinal),
                "SandboxAccess.cs must cache SumOfPopulationAndUnits/SumOfUnits/Property.Value, validate GUID via TryGetSimMajorEmpire, and contain zero forbidden desktop-seat reads.");

            Assert(metaSrc.Contains("e.TotalPopulationAndUnitsExact = SandboxAccess.TryReadMajorEmpireSumOfPopulationAndUnits(me.EmpireIndex, (ulong)me.SimulationEntityGUID);", StringComparison.Ordinal) &&
                   metaSrc.Contains("e.TotalUnitsCountExact = SandboxAccess.TryReadMajorEmpireSumOfUnits(me.EmpireIndex, (ulong)me.SimulationEntityGUID);", StringComparison.Ordinal) &&
                   !metaSrc.Contains(forbidden, StringComparison.Ordinal),
                "MetaEraEconomyExtractor.cs must populate TotalPopulationAndUnitsExact and TotalUnitsCountExact via SandboxAccess with zero forbidden desktop-seat reads.");
        });
    }
}
