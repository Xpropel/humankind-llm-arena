using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-12 city occupation / production-lock native reason &amp; RequestPropertyBreakdownEvaluation audit:
/// - SR12-CE-1: Captured City (IsAbleToProduce=false) emits explicit native reason across OccupationReading,
///   SettlementIndex, SettlementPanels, and TurnPromptAssembler — never mislabeled as Outpost Camp.
/// - SR12-CE-2: Non-captured City (IsAbleToProduce=false) reports exact native CityFlags/ActiveSiege/lock
///   status timers (or explicit absence) without guessing "captured-city lock".
/// - SR12-CE-3: City with IsAbleToProduce=true &amp; empty catalog is not called Outpost Camp; Camp keeps Camp text.
/// - SR12-CE-4: RequestPropertyBreakdownEvaluation source audit matches 05_followup IL &amp; R50-1 guards.
/// - SR12-CE-5: Line caps, EOL (CRLF for SettlementPanels.cs, LF for others), zero BOM, braces &amp; strict purity.
/// </summary>
public static class SR12CityEconTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR12-CE-1: Captured City (IsAbleToProduce=false) surfaces native reason everywhere and is never labeled Outpost Camp", () =>
        {
            var view = BaseView(1);
            var captured = new SettlementCompleteState
            {
                SettlementGuid = 4409UL, Name = "Nassau", Status = "City", CityFlags = "Captured",
                OriginalEmpireIndex = 0, IsAbleToProduce = false, MainTerritoryIndex = 12,
                ConstructionQueue = new List<QueuedConstructionDto>(),
                ObservedConstructionQueueLength = 0,
                ActiveStatuses = new List<ActiveStatusDto>
                {
                    new() { DefinitionName = "SettlementStatus_CapturedResistance", LocalizedName = "Occupation Resistance", CategoryName = "Occupation", RemainingTurns = 4 },
                    new() { DefinitionName = "SettlementStatus_OccupiedPermanent", LocalizedName = "Occupied Lock", CategoryName = "Capture", RemainingTurns = int.MaxValue }
                }
            };
            view.Settlements.Add(captured);

            string brief = OccupationReading.FormatProductionUnavailableBrief(view, captured);
            Assert(brief.Contains("captured-city lock", StringComparison.Ordinal) &&
                   brief.Contains("CityFlags=Captured", StringComparison.Ordinal) &&
                   brief.Contains("Occupation Resistance (4t remaining)", StringComparison.Ordinal) &&
                   brief.Contains("Occupied Lock (permanent)", StringComparison.Ordinal),
                $"Captured brief mismatch: {brief}");

            string index = EnginePanelInspector.SettlementIndex(view);
            Assert(index.Contains("Queue empty | Production unavailable (captured-city lock; CityFlags=Captured;", StringComparison.Ordinal) &&
                   index.Contains("Occupation Resistance (4t remaining)", StringComparison.Ordinal),
                $"SettlementIndex must show native captured-city reason:\n{index}");

            string catalog = EnginePanelInspector.InspectPanel(view, "cities", "4409:catalog");
            Assert(catalog.Contains("**Production Unavailable**: Production unavailable (captured-city lock;", StringComparison.Ordinal) &&
                   catalog.Contains("CityFlags=Captured", StringComparison.Ordinal),
                $"SettlementPanels catalog must explain why City build catalog is hidden:\n{catalog}");

            string promptOut = InvokeOutpostPromptHelper(view, captured);
            Assert(promptOut.Contains("**Production Unavailable**: Production unavailable (captured-city lock;", StringComparison.Ordinal) &&
                   !promptOut.Contains("Outpost Camp Construction", StringComparison.Ordinal) &&
                   !promptOut.Contains("upgrade_outpost", StringComparison.Ordinal) &&
                   !promptOut.Contains("attach_outpost", StringComparison.Ordinal),
                $"Captured City must never receive Outpost Camp guidance:\n{promptOut}");
        });

        run("SR12-CE-2: Non-captured City (IsAbleToProduce=false) reports exact native flags/siege/timers without guessing captured", () =>
        {
            var view = BaseView(1);
            view.Military.ActiveBattles.Add(new BattleCompleteState { BattleGuid = 99UL, IsFinished = false });
            var besieged = new SettlementCompleteState
            {
                SettlementGuid = 5001UL, Name = "Frontier", Status = "City", CityFlags = "ScienceMode",
                IsAbleToProduce = false, MainTerritoryIndex = 15,
                ActiveSiege = new SiegeSummaryDto { SiegeGuid = 55UL, BattleGuid = 99UL },
                ActiveStatuses = new List<ActiveStatusDto>
                {
                    new() { DefinitionName = "SettlementStatus_ProductionSuspended", LocalizedName = "Production Suspended", CategoryName = "Lock", RemainingTurns = 2 }
                }
            };
            view.Settlements.Add(besieged);

            string brief = OccupationReading.FormatProductionUnavailableBrief(view, besieged);
            Assert(brief.Contains("IsAbleToProduce=False", StringComparison.Ordinal) &&
                   brief.Contains("CityFlags=ScienceMode", StringComparison.Ordinal) &&
                   brief.Contains("ActiveSiege(siegeId=55)", StringComparison.Ordinal) &&
                   brief.Contains("Production Suspended (2t remaining)", StringComparison.Ordinal) &&
                   !brief.Contains("captured-city lock", StringComparison.Ordinal),
                $"Non-captured besieged brief mismatch: {brief}");

            var unexplained = new SettlementCompleteState
            {
                SettlementGuid = 5002UL, Name = "Silent", Status = "City", CityFlags = "None",
                IsAbleToProduce = false, MainTerritoryIndex = 16
            };
            string bareBrief = OccupationReading.FormatProductionUnavailableBrief(view, unexplained);
            Assert(bareBrief.Contains("IsAbleToProduce=False", StringComparison.Ordinal) &&
                   bareBrief.Contains("engine did not report a specific lock flag or timer", StringComparison.Ordinal) &&
                   !bareBrief.Contains("captured-city lock", StringComparison.Ordinal) &&
                   !bareBrief.Contains("CityFlags=None", StringComparison.Ordinal),
                $"Unexplained City lock must report absence truthfully: {bareBrief}");
        });

        run("SR12-CE-3: Empty-catalog City (IsAbleToProduce=true) stays City; Camp retains Outpost Camp guidance", () =>
        {
            var view = BaseView(1);
            var city = new SettlementCompleteState
            {
                SettlementGuid = 6001UL, Name = "EmptyCat", Status = "City",
                IsAbleToProduce = true, MainTerritoryIndex = 20,
                AvailableConstructions = new List<AvailableConstructionDto>()
            };
            var camp = new SettlementCompleteState
            {
                SettlementGuid = 6002UL, Name = "Outpost", Status = "Camp",
                IsAbleToProduce = false, MainTerritoryIndex = 21,
                AvailableConstructions = new List<AvailableConstructionDto>()
            };
            view.Settlements.Add(city);
            view.Settlements.Add(camp);

            string cityPrompt = InvokeOutpostPromptHelper(view, city);
            Assert(cityPrompt.Contains("`IsAbleToProduce=True`, `AvailableConstructions=0`", StringComparison.Ordinal) &&
                   cityPrompt.Contains("not an Outpost Camp", StringComparison.Ordinal) &&
                   !cityPrompt.Contains("Outpost Camp Construction", StringComparison.Ordinal),
                $"Empty-catalog City must not be labeled Outpost Camp:\n{cityPrompt}");

            string campPrompt = InvokeOutpostPromptHelper(view, camp);
            Assert(campPrompt.Contains("Outpost Camp Construction", StringComparison.Ordinal) &&
                   campPrompt.Contains("upgrade_outpost", StringComparison.Ordinal),
                $"Actual Camp must retain Outpost Camp guidance:\n{campPrompt}");
        });

        run("SR12-CE-4: RequestPropertyBreakdownEvaluation Bridge call sites stay aligned with 05_followup IL & R50-1 guards", () =>
        {
            string root = FindRepoRoot();
            string ext = File.ReadAllText(Path.Combine(root, "src/HumankindLLMBridge/Orders/EmpireAndSocietyPreviews.Extended.cs"));
            string tip = File.ReadAllText(Path.Combine(root, "src/HumankindLLMBridge/SandboxTooltipEvaluators.cs"));
            Assert(ext.Contains("var req = new RequestPropertyBreakdownEvaluation", StringComparison.Ordinal) &&
                   ext.Contains("Options = catalog.Empire ? BreakdownOptions.TranslateValueWithDecimals : BreakdownOptions.None", StringComparison.Ordinal) &&
                   ext.Contains("Lines = MapBreakdownLines(req.PropertyBreakdownOutput)", StringComparison.Ordinal) &&
                   ext.Contains("LineHierarchy = BuildPropertyBreakdownLineHierarchy(req.PropertyBreakdownOutput)", StringComparison.Ordinal) &&
                   ext.Contains("return FailEmpirePreview(q, \"OutOfScope\");", StringComparison.Ordinal) &&
                   ext.Contains("RequestStatus = EmpirePreviewChecks.UnknownPropertyNameStatus", StringComparison.Ordinal),
                "EmpireAndSocietyPreviews.Extended.cs lost RequestPropertyBreakdownEvaluation binding or guards.");
            Assert(tip.Contains("new RequestPropertyBreakdownEvaluation", StringComparison.Ordinal) &&
                   tip.Contains("PropertyName = \"PublicOrderTarget\"", StringComparison.Ordinal) &&
                   tip.Contains("Options = Amplitude.Mercury.Simulation.BreakdownOptions.None", StringComparison.Ordinal) &&
                   tip.Contains("Read(viewer, id, stability, stability.PropertyBreakdownOutput)", StringComparison.Ordinal),
                "SandboxTooltipEvaluators.cs lost PublicOrderTarget RequestPropertyBreakdownEvaluation binding.");
        });

        run("SR12-CE-5: Line caps, consistent EOL, zero BOM, balanced braces, and strict-gate purity", () =>
        {
            string root = FindRepoRoot();
            (string Rel, int Cap, bool ExpectLf)[] files =
            {
                ("src/HumankindArena.CliHost/Panels/OccupationReading.cs", 900, true),
                ("src/HumankindArena.CliHost/Panels/SettlementPanels.cs", 970, false),
                ("src/HumankindArena.CliHost/Panels/SettlementIndex.cs", 1000, true),
                ("src/HumankindArena.CliHost/Prompts/Sections/SettlementPromptSection.cs", 1000, true),
                ("src/HumankindArena.Orchestrator/Tests/SR12CityEconTests.cs", 1000, true)
            };
            foreach (var (rel, cap, expectLf) in files)
            {
                byte[] raw = File.ReadAllBytes(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
                Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), rel + " must not contain UTF-8 BOM.");
                string text = Encoding.UTF8.GetString(raw);
                int lines = CountLines(text);
                Assert(lines <= cap, $"{rel} exceeded cap ({lines} > {cap}).");
                if (expectLf) Assert(!text.Contains('\r'), rel + " must use pure LF.");
                else Assert(Regex.Matches(text, "\r\n").Count == text.Count(c => c == '\n'), rel + " must keep pure CRLF.");
                string code = StripCommentsAndStrings(text);
                Assert(CountBraces(code) == 0, rel + " has unbalanced braces.");
                Assert(!Regex.IsMatch(code, @"catch\s*(\([^)]*\))?\s*\{\s*\}", RegexOptions.Singleline), rel + " has empty catch.");
                Assert(!code.Contains("?? int.MaxValue", StringComparison.Ordinal), rel + " uses ?? int.MaxValue.");
                Assert(!code.Contains(".GetValueOrDefault(", StringComparison.Ordinal), rel + " uses GetValueOrDefault().");
                if (!rel.EndsWith("SR12CityEconTests.cs", StringComparison.Ordinal))
                    Assert(!Regex.IsMatch(code, @"\?\?\s*0(?:\b|m|f|d|L|UL)", RegexOptions.CultureInvariant), rel + " contains ?? 0.");
            }
        });
    }

    private static EmpireCompleteHumanView BaseView(int seat) => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            EmpireIndex = seat, Turn = 297, BridgeVersion = "0.6.20", NumberOfMajorEmpires = 4,
            KnownFameStandings = new List<FameStandingDto>
            {
                new() { EmpireIndex = seat, IsSelf = true },
                new() { EmpireIndex = 0 }
            }
        },
        Economy = new EconomyAndResourcesState(),
        EraAndCulture = new EraAndCultureState(),
        Military = new MilitaryCompleteState { ActiveBattles = new List<BattleCompleteState>() },
        Settlements = new List<SettlementCompleteState>()
    };

    private static string InvokeOutpostPromptHelper(EmpireCompleteHumanView view, SettlementCompleteState settlement)
    {
        var method = typeof(TurnPromptAssembler).GetMethod(
            "AppendOutpostStatusAndActions", BindingFlags.NonPublic | BindingFlags.Static);
        Assert(method != null, "TurnPromptAssembler.AppendOutpostStatusAndActions must exist.");
        var sb = new StringBuilder();
        method!.Invoke(null, new object[] { sb, view, settlement, view.EraAndCulture });
        return sb.ToString();
    }

    private static int CountLines(string text)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        int count = text.Count(ch => ch == '\n');
        return text.EndsWith('\n') ? count : count + 1;
    }

    private static int CountBraces(string code)
    {
        int depth = 0;
        for (int i = 0; i < code.Length; i++)
        {
            if (code[i] == '{') depth++;
            else if (code[i] == '}') depth--;
        }
        return depth;
    }

    private static string StripCommentsAndStrings(string source) =>
        Regex.Replace(
            source,
            @"//[^\r\n]*|/\*.*?\*/|@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*'",
            string.Empty,
            RegexOptions.Singleline);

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
        if (!condition)
            throw new InvalidOperationException("SR12-CityEcon assertion failed: " + message);
    }
}
