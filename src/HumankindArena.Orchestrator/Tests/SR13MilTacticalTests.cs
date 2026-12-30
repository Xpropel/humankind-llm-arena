using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-13 Military &amp; Tactical tests (all military: tactical + air/nuclear + siege/assault + naval/embark):
/// - Verifies V065FollowupRenderFacts.BuildEmpireInfoExtraLines lifts allSiegeUnits.Take(MaxRows)
///   and the 360-char clamp under highCapacity: true while keeping legacy compact output byte-identical.
/// - Verifies OrderBattleLaunchCityAssault (SR14 IL L7-105) and naval/embark/coastal (SR13 IL L2175-2662)
///   source pins, TryGetOwnNomadicArmyGrowth zero-init cleanup, and hygiene/purity caps.
/// </summary>
public static class SR13MilTacticalTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR13-1: BuildEmpireInfoExtraLines lifts AvailableSiegeUnits MaxRows cap and 360-char clamp under highCapacity while keeping legacy identical", () =>
        {
            var info = new EmpireInfoExtraDto();
            for (int i = 1; i <= 7; i++)
            {
                info.AvailableSiegeUnits.Add(new EmpireAvailableSiegeUnitDto
                {
                    UnitDefinitionName = $"SiegeEngine_LongName_{i:00}_VeryDetailedEntry",
                    LocalizedName = $"Siege Engine Number {i} Heavy Bombard Battery",
                    Cost = 100f * i,
                    CostExact = 100m * i
                });
            }

            string legacy3 = string.Join("\n", V065FollowupRenderFacts.BuildEmpireInfoExtraLines(info, compact: true, view: null));
            string legacy4 = string.Join("\n", V065FollowupRenderFacts.BuildEmpireInfoExtraLines(info, compact: true, view: null, highCapacity: false));
            Assert(string.Equals(legacy3, legacy4, StringComparison.Ordinal),
                "Legacy 3-arg compact output and explicit highCapacity: false must be byte-identical.");
            Assert(legacy3.Contains("Siege Engine Number 1", StringComparison.Ordinal) &&
                   legacy3.Contains("Siege Engine Number 3", StringComparison.Ordinal) &&
                   !legacy3.Contains("Siege Engine Number 4", StringComparison.Ordinal) &&
                   legacy3.Contains("+4 more in view_panel(tab=\"economy\")", StringComparison.Ordinal),
                $"Legacy compact output must stay capped at MaxRows=3:\n{legacy3}");

            string highCap = string.Join("\n", V065FollowupRenderFacts.BuildEmpireInfoExtraLines(info, compact: true, view: null, highCapacity: true));
            for (int i = 1; i <= 7; i++)
            {
                Assert(highCap.Contains($"Siege Engine Number {i} Heavy Bombard Battery(Cost={100 * i} SiegeWorks)", StringComparison.Ordinal),
                    $"HighCapacity output dropped siege unit {i}:\n{highCap}");
            }
            Assert(!highCap.Contains("more in view_panel", StringComparison.Ordinal) && highCap.Length > 360,
                $"HighCapacity output must omit +N more suffix and 360-char clamp:\n{highCap}");

            string root = FindRepoRoot();
            string coreEcon = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.CliHost", "Prompts", "Sections", "CoreAndEconomyPromptSection.cs"), Encoding.UTF8);
            Assert(coreEcon.Contains("V065FollowupRenderFacts.BuildEmpireInfoExtraLines(m.EmpireInfo, compact: true, view, ctx.BudgetPolicy.IsHighCapacity)", StringComparison.Ordinal),
                "CoreAndEconomyPromptSection.cs must forward ctx.BudgetPolicy.IsHighCapacity to BuildEmpireInfoExtraLines.");
        });

        run("SR13-2 (SR14 IL L7-105): OrderBattleLaunchCityAssault keeps native anchor, role, and CanEmpireLaunchAssault/Sortie guards", () =>
        {
            string root = FindRepoRoot();
            string orders = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "PlayerBattleOrders.cs"), Encoding.UTF8);
            Assert(orders.Contains("new OrderBattleLaunchCityAssault", StringComparison.Ordinal) &&
                   orders.Contains("origin.GetDirectionToNeighbour(position)", StringComparison.Ordinal) &&
                   orders.Contains("BattleGroupRoleType.Defender : BattleGroupRoleType.Attacker", StringComparison.Ordinal) &&
                   orders.Contains("live.SimulationBattleState != BattlePhase.StateSiege", StringComparison.Ordinal),
                "PlayerBattleOrders.cs must retain OrderBattleLaunchCityAssault role/direction/siege-state guards.");

            string diag = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "SandboxOrderDiagnostics.MilitaryAndBattle.cs"), Encoding.UTF8);
            Assert(diag.Contains("Battle.CanEmpireLaunchAssault", StringComparison.Ordinal) &&
                   diag.Contains("Battle.CanEmpireLaunchSortie", StringComparison.Ordinal) &&
                   diag.Contains("if (order.AssaultRole == BattleGroupRoleType.Attacker && attackerLeader != seat) return;", StringComparison.Ordinal) &&
                   diag.Contains("if (order.AssaultRole == BattleGroupRoleType.Defender && defenderLeader != seat) return;", StringComparison.Ordinal),
                "SandboxOrderDiagnostics.MilitaryAndBattle.cs must gate assault/sortie checks on role leader match.");

            string siege = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "SiegeDataMerge.cs"), Encoding.UTF8);
            Assert(siege.Contains("LiveSiegeLaunchAllowed", StringComparison.Ordinal) &&
                   siege.Contains("MiSiegeMergeCanLaunchAssault", StringComparison.Ordinal) &&
                   siege.Contains("MiSiegeMergeCanLaunchSortie", StringComparison.Ordinal) &&
                   siege.Contains("MiSiegeMergeIsCityBreached", StringComparison.Ordinal) &&
                   siege.Contains("MiSiegeMergeGetMaxMilitiaFatigueStock", StringComparison.Ordinal),
                "SiegeDataMerge.cs must keep native siege predicate and fatigue reads.");
        });

        run("SR13-3 (SR13 IL L2175-2662): Naval/embark/coastal rules stay native, foreign LostAtSea stays masked, and nomadic growth removes -1f init", () =>
        {
            string root = FindRepoRoot();
            string battleFacts = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "BattleTurnFacts.cs"), Encoding.UTF8);
            Assert(battleFacts.Contains("FindMethod(_battleUnitType, \"IsEmbarked\", 0)", StringComparison.Ordinal) &&
                   battleFacts.Contains("_miBattleUnitIsEmbarked.Invoke(battleUnit, null) as bool?", StringComparison.Ordinal),
                "BattleTurnFacts.cs must call native BattleUnit.IsEmbarked() directly (handles Gunship exemption natively).");

            string milExt = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "MilitaryAndCombatExtractor.cs"), Encoding.UTF8);
            Assert(milExt.Contains("NavalSpeed = NativeValue.Number(unit.NavalSpeed)", StringComparison.Ordinal) &&
                   milExt.Contains("growthStock = 0f; growthLimit = 0f;", StringComparison.Ordinal) &&
                   !milExt.Contains("growthStock = " + "-1f;", StringComparison.Ordinal) &&
                   !milExt.Contains("growthLimit = " + "-1f;", StringComparison.Ordinal),
                "MilitaryAndCombatExtractor.cs must read native NavalSpeed and initialize TryGetOwnNomadicArmyGrowth outs to 0f.");

            string desens = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "ForeignArmyDesensitizer.cs"), Encoding.UTF8);
            Assert(desens.Contains("army.LostAtSeaDamageRatio = null;", StringComparison.Ordinal) &&
                   desens.Contains("army.IsLostAtSeaFatal = null;", StringComparison.Ordinal) &&
                   desens.Contains("army.IsLostAtSea = null;", StringComparison.Ordinal),
                "ForeignArmyDesensitizer.cs must keep LostAtSea fields null for foreign armies.");

            string rules = File.ReadAllText(Path.Combine(root, "src", "PlayerScope", "PlayerRules", "TacticalRules.cs"), Encoding.UTF8);
            Assert(rules.Contains("SeaLandIncompatible", StringComparison.Ordinal) &&
                   rules.Contains("LandSeaIncompatible", StringComparison.Ordinal) &&
                   rules.Contains("LandSeafaringIncompatible", StringComparison.Ordinal),
                "TacticalRules.cs must decode all three naval/land attack incompatibility flags.");
        });

        run("SR13-4: Touched files obey line caps, exact EOL, zero BOM, balanced braces, and strict purity", () =>
        {
            string root = FindRepoRoot();
            CheckFile(Path.Combine(root, "src", "HumankindArena.CliHost", "Panels", "V065FollowupRenderFacts.cs"), 970, expectCrlf: false);
            CheckFile(Path.Combine(root, "src", "HumankindArena.CliHost", "Prompts", "Sections", "CoreAndEconomyPromptSection.cs"), 1000, expectCrlf: true);
            CheckFile(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "MilitaryAndCombatExtractor.cs"), 960, expectCrlf: true);
            CheckFile(Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "SR13MilTacticalTests.cs"), 1000, expectCrlf: false);
        });
    }

    private static void CheckFile(string path, int maxLines, bool expectCrlf)
    {
        byte[] bytes = File.ReadAllBytes(path);
        Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
            $"{Path.GetFileName(path)} must not have a UTF-8 BOM.");
        string text = Encoding.UTF8.GetString(bytes);
        int crlf = Regex.Matches(text, "\r\n").Count;
        int lf = Regex.Matches(text, "\n").Count;
        Assert(expectCrlf ? crlf == lf && crlf > 0 : crlf == 0,
            $"{Path.GetFileName(path)} EOL mismatch (crlf={crlf}, lf={lf}, expectCrlf={expectCrlf}).");
        int lineCount = text.Split('\n').Length - (text.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
        Assert(lineCount <= maxLines, $"{Path.GetFileName(path)} has {lineCount} lines (cap {maxLines}).");
        string code = StripCommentsAndStrings(text);
        Assert(CountBraces(code) == 0, $"{Path.GetFileName(path)} has unbalanced braces.");
        Assert(!Regex.IsMatch(code, @"\?\?\s*0\b") &&
               !Regex.IsMatch(code, @"\?\?\s*int\.MaxValue\b") &&
               !Regex.IsMatch(code, @"\bcatch\s*\{\s*\}"),
            $"{Path.GetFileName(path)} violates strict fallback purity.");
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

    private static string StripCommentsAndStrings(string source) =>
        Regex.Replace(
            source,
            @"(@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*')|//[^\r\n]*|/\*[\s\S]*?\*/",
            m => m.Groups[1].Success ? "\"\"" : string.Empty);

    private static int CountBraces(string code)
    {
        int depth = 0;
        foreach (char c in code)
        {
            if (c == '{') depth++;
            else if (c == '}') depth--;
        }
        return depth;
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("SR13-MilTactical assertion failed: " + message);
    }
}
