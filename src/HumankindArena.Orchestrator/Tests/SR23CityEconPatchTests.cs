using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-23 city-econ feedback closure tests:
/// - SR23-CEP-1: ExpansionQuote.Detach(s, view) surfaces observed pre-detach Stability, attached count,
///   territory name/districts/facilities/deposits, and explicitly discloses what the engine does not
///   pre-simulate (zero fabricated deltas), while preserving 1-arg Detach(s) and duplicate-territory safety.
/// - SR23-CEP-2: NotificationReadout.EnrichSummary clarifies CanBuildFirstSettlement (embarked-on-water own
///   army check + non-verification disclaimer, idempotent, handles string and numeric ArmyGUID).
/// - SR23-CEP-3: Touched files obey line caps, exact EOL (CRLF for SettlementPanels.cs, LF for others),
///   zero BOM, balanced braces, and strict fallback purity.
/// </summary>
public static class SR23CityEconPatchTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR23-CEP-1: ExpansionQuote.Detach(s, view) surfaces factual pre-detach context without fabricating deltas", () =>
        {
            var city = new SettlementCompleteState
            {
                SettlementGuid = 1820UL,
                Name = "Sidon",
                Status = "City",
                MainTerritoryIndex = 40,
                AttachedTerritoryIndices = new List<int> { 40, 39 },
                StabilityCurrent = 65f,
                StabilityTarget = 22f,
                DetachOptions = new List<DetachOptionDto>
                {
                    new() { TerritoryIndex = 39, CanDetachNow = true, FailureFlags = "None" }
                }
            };
            var view = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState { EmpireIndex = 0, Turn = 98, BridgeVersion = ArenaRelease.Current },
                Map = new MapVisionState
                {
                    ExploredTerritories = new List<TerritoryCompleteState>
                    {
                        new()
                        {
                            TerritoryIndex = 39,
                            Name = "Pipirima",
                            NumberOfDistricts = 4,
                            HasHarbour = true,
                            HasMilitaryDistrict = true,
                            ExploredResourceDeposits = new List<ResourceDepositDto>
                            {
                                new() { ResourceName = "Iron" },
                                new() { ResourceName = "Horses" }
                            }
                        }
                    }
                },
                Settlements = new List<SettlementCompleteState> { city }
            };

            string rich = ExpansionQuote.Detach(city, view);
            Assert(rich.Contains("detach_territory(cityId, territoryId)", StringComparison.Ordinal) &&
                   rich.Contains("#39 available (Pipirima, Districts=4, Facilities=Harbour/MilitaryDistrict, Deposits=2)", StringComparison.Ordinal) &&
                   rich.Contains("Stability=`65%->22%`", StringComparison.Ordinal) &&
                   rich.Contains("AttachedCount=2", StringComparison.Ordinal) &&
                   rich.Contains("does not pre-simulate post-detach StabilityTarget", StringComparison.Ordinal) &&
                   rich.Contains("attach-back Influence cost", StringComparison.Ordinal),
                $"Unexpected Detach(s, view) output: {rich}");

            // 1-arg overload stays concise and compatible with PureCity17Tests.
            string legacy = ExpansionQuote.Detach(city);
            Assert(legacy.Contains("#39 available", StringComparison.Ordinal) &&
                   !legacy.Contains("Pipirima", StringComparison.Ordinal),
                $"1-arg Detach(s) must stay unchanged: {legacy}");

            // Duplicate territory rows must not silently pick the first row.
            view.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 39, Name = "Duplicate", NumberOfDistricts = 9 });
            string dup = ExpansionQuote.Detach(city, view);
            Assert(dup.Contains("#39 available", StringComparison.Ordinal) &&
                   !dup.Contains("Pipirima", StringComparison.Ordinal) &&
                   !dup.Contains("Duplicate", StringComparison.Ordinal),
                $"Duplicate TerritoryIndex must be omitted cleanly: {dup}");
        });

        run("SR23-CEP-2: notifications panel clarifies CanBuildFirstSettlement for embarked and land states", () =>
        {
            var view = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState { EmpireIndex = 3, Turn = 358, BridgeVersion = ArenaRelease.Current },
                Military = new MilitaryCompleteState
                {
                    OwnArmies = new List<ArmyCompleteState>
                    {
                        new() { ArmyGuid = 29768UL, OwnerEmpireIndex = 3, IsOnWater = true },
                        new() { ArmyGuid = 11111UL, OwnerEmpireIndex = 3, IsOnWater = false }
                    }
                }
            };

            view.EventsAndNotifications.RecentNotifications.Add(new TurnNotificationDto
            {
                NotificationId = 1,
                ViewerEmpireIndex = 3,
                Category = "CanBuildFirstSettlement",
                Priority = "Medium",
                Status = "Unread",
                Turn = 358,
                ObservedAtTurn = 358,
                FirstSeenTurn = 358,
                IsNewThisTurn = true,
                PayloadComplete = true,
                Fields = new Dictionary<string, string> { ["ArmyGUID"] = "29768" }
            });
            string waterText = EnginePanelInspector.InspectPanel(view, "notifications", null);
            Assert(waterText.Contains("Army 29768 is currently embarked on water", StringComparison.Ordinal) &&
                   waterText.Contains("does not verify dry-land site availability or reachability", StringComparison.Ordinal),
                $"Expected embarked-on-water clarification:\n{waterText}");

            // Numeric ArmyGUID payload must also be parsed.
            view.EventsAndNotifications.RecentNotifications.Clear();
            view.EventsAndNotifications.RecentNotifications.Add(new TurnNotificationDto
            {
                NotificationId = 2,
                ViewerEmpireIndex = 3,
                Category = "CanBuildFirstSettlement",
                Priority = "Medium",
                Status = "Unread",
                Turn = 358,
                ObservedAtTurn = 358,
                FirstSeenTurn = 358,
                IsNewThisTurn = true,
                PayloadComplete = true,
                Payload = new Dictionary<string, object> { ["ArmyGUID"] = 29768UL }
            });
            string numericText = EnginePanelInspector.InspectPanel(view, "notifications", null);
            Assert(numericText.Contains("Army 29768 is currently embarked on water", StringComparison.Ordinal) &&
                   numericText.Contains("does not verify dry-land site availability or reachability", StringComparison.Ordinal),
                $"Numeric ArmyGUID payload must be parsed:\n{numericText}");

            // Land army omits the water warning while keeping the non-verification disclaimer.
            view.EventsAndNotifications.RecentNotifications.Clear();
            view.EventsAndNotifications.RecentNotifications.Add(new TurnNotificationDto
            {
                NotificationId = 3,
                ViewerEmpireIndex = 3,
                Category = "CanBuildFirstSettlement",
                Priority = "Medium",
                Status = "Unread",
                Turn = 358,
                ObservedAtTurn = 358,
                FirstSeenTurn = 358,
                IsNewThisTurn = true,
                PayloadComplete = true,
                Fields = new Dictionary<string, string> { ["ArmyGUID"] = "11111" }
            });
            string landText = EnginePanelInspector.InspectPanel(view, "notifications", null);
            Assert(!landText.Contains("embarked on water", StringComparison.Ordinal) &&
                   landText.Contains("does not verify dry-land site availability or reachability", StringComparison.Ordinal),
                $"Land army must still include non-verification note without water warning:\n{landText}");
        });

        run("SR23-CEP-3: Touched files obey line caps, exact EOL, zero BOM, balanced braces, and strict purity", () =>
        {
            string root = FindRepoRoot();
            var targets = new[]
            {
                ("src/HumankindArena.CliHost/ExpansionQuote.cs", 400, true),
                ("src/HumankindArena.CliHost/Panels/SettlementPanels.cs", 970, false),
                ("src/HumankindArena.CliHost/Panels/SettlementOperations.cs", 970, true),
                ("src/HumankindArena.CliHost/Prompts/Sections/SettlementPromptSection.cs", 980, true),
                ("src/HumankindArena.CliHost/Panels/NotificationReadout.cs", 970, true),
                ("src/HumankindArena.CliHost/Panels/EmpireAndNotificationPanels.cs", 980, true),
                ("src/HumankindArena.Orchestrator/Tests/SR23CityEconPatchTests.cs", 250, true)
            };
            foreach (var (rel, cap, pureLf) in targets)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                byte[] bytes = File.ReadAllBytes(full);
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
                    $"{rel} must not contain a UTF-8 BOM.");
                string raw = Encoding.UTF8.GetString(bytes);
                if (pureLf) Assert(!raw.Contains('\r'), $"{rel} must remain pure LF.");
                else Assert(raw.Contains("\r\n", StringComparison.Ordinal), $"{rel} must preserve CRLF.");
                int lines = raw.Split('\n').Length - (raw.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(lines <= cap, $"{rel} exceeded line cap: {lines}/{cap}.");
                string code = StripCommentsAndStrings(raw);
                Assert(code.Count(c => c == '{') == code.Count(c => c == '}'), $"{rel} has unbalanced braces.");
                Assert(!Regex.IsMatch(code, @"\?\?\s*0(?:\b|m|f|d|L|UL)", RegexOptions.CultureInvariant),
                    $"{rel} contains forbidden null-coalesce zero.");
                Assert(!Regex.IsMatch(code, @"\bcatch\s*(?:\([^)]*\))?\s*\{\s*\}", RegexOptions.CultureInvariant),
                    $"{rel} contains forbidden empty catch.");
            }
        });
    }

    private static string StripCommentsAndStrings(string source) =>
        Regex.Replace(
            source,
            @"(@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*')|//[^\r\n]*|/\*[\s\S]*?\*/",
            m => m.Groups[1].Success ? "\"\"" : string.Empty);

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                Directory.Exists(Path.Combine(dir.FullName, "src")))
                return dir.FullName;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln.");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("SR23CityEconPatchTests assertion failed: " + message);
    }
}
