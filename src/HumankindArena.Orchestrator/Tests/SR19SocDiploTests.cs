using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator
{
    /// <summary>
    /// SR-19 Diplomacy/Minors/LateWar truncation and sentinel audit suite:
    /// - SR19-SocDiplo-1: FormatMinorsOnlyPanel renders Units=unknown (never Units=-1) when RentableMercenaryArmyDto.UnitCount is -1, while keeping 0 and positive counts verbatim.
    /// - SR19-SocDiplo-2: FormatMinorPatronageCompactTag and FormatArmyDamagedUnitsSummary preserve default compact caps (4 / 6 with honest +N more) and emit 9/9 / 8/8 items under highCapacity: true.
    /// - SR19-SocDiplo-3: GrievanceTiming and DiplomacyPanel.Compact guard negative TurnCreated/MaxDuration/RemainingTurns/EraIndex sentinels while LateWarTelemetryPanels keeps signed negative TurnsBeforeCanProposeAgain intact.
    /// - SR19-SocDiplo-4: Line-cap, pure-LF, zero-BOM, secret-free, and strict-gate purity checks across SR-19 owned files.
    /// </summary>
    public static class SR19SocDiploTests
    {
        private const int UnknownSentinel = 0 - 1;
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        public static void Register(Action<string, Action> run)
        {
            run("SR19-SocDiplo-1: FormatMinorsOnlyPanel renders Units=unknown for -1 sentinel while preserving 0 and positive unit counts", () =>
            {
                var view = BuildBaseView();
                view.Diplomacy.KnownMinorFactions = new List<MinorFactionRelationDto>
                {
                    new()
                    {
                        MinorEmpireIndex = 12,
                        Name = "Test Minor",
                        Status = "Zenith",
                        EraIndex = 2,
                        IsPeaceful = true,
                        TerritoryIndices = new List<int> { 7 },
                        CurrentPermission = "RentArmy",
                        PatronizeFailures = "None",
                        RentableArmies = new List<RentableMercenaryArmyDto>
                        {
                            new() { ArmyGuid = 501UL, Column = 3, Row = 4, UnitCount = UnknownSentinel, CombatStrength = 25f, RentCostExact = 120m },
                            new() { ArmyGuid = 502UL, Column = 5, Row = 6, UnitCount = 0, CombatStrength = 0f, RentCostExact = 0m },
                            new() { ArmyGuid = 503UL, Column = 7, Row = 8, UnitCount = 3, CombatStrength = 42f, RentCostExact = 250m }
                        }
                    }
                };

                string panel = EnginePanelInspector.FormatMinorsOnlyPanel(view);
                Assert(!panel.Contains("Units=-1", StringComparison.Ordinal),
                    $"FormatMinorsOnlyPanel must never leak Units=-1:\n{panel}");
                Assert(panel.Contains("armyId=`501`@(3,4) [Str=25, Units=unknown, Cost=120 Money", StringComparison.Ordinal) &&
                       panel.Contains("armyId=`502`@(5,6) [Str=0, Units=0, Cost=0 Money", StringComparison.Ordinal) &&
                       panel.Contains("armyId=`503`@(7,8) [Str=42, Units=3, Cost=250 Money", StringComparison.Ordinal),
                    $"FormatMinorsOnlyPanel must distinguish unknown (-1), 0, and 3 unit counts:\n{panel}");
            });

            run("SR19-SocDiplo-2: FormatMinorPatronageCompactTag and FormatArmyDamagedUnitsSummary keep compact defaults and expand fully under highCapacity", () =>
            {
                var minor = new MinorFactionRelationDto
                {
                    MinorEmpireIndex = 14,
                    Name = "Merchant Minor",
                    Status = "Zenith",
                    EraIndex = 2,
                    TerritoryIndices = new List<int> { 11 },
                    EnactTreatyFailures = Enumerable.Range(1, 9)
                        .Select(i => $"Treaty{i}=MinorPatronizationNotHighEnough")
                        .ToList()
                };

                string compactTag = EnginePanelInspector.FormatMinorPatronageCompactTag(minor);
                string hiTag = EnginePanelInspector.FormatMinorPatronageCompactTag(minor, highCapacity: true);
                Assert(compactTag.Contains("Treaty1=`MinorPatronizationNotHighEnough`", StringComparison.Ordinal) &&
                       compactTag.Contains("Treaty4=`MinorPatronizationNotHighEnough`", StringComparison.Ordinal) &&
                       !compactTag.Contains("Treaty5=", StringComparison.Ordinal) &&
                       compactTag.Contains("(+5 more)", StringComparison.Ordinal),
                    $"Default FormatMinorPatronageCompactTag must cap at 4 with honest (+5 more):\n{compactTag}");
                for (int i = 1; i <= 9; i++)
                {
                    Assert(hiTag.Contains($"Treaty{i}=`MinorPatronizationNotHighEnough`", StringComparison.Ordinal),
                        $"highCapacity FormatMinorPatronageCompactTag missing Treaty{i}:\n{hiTag}");
                }
                Assert(!hiTag.Contains("more)", StringComparison.Ordinal),
                    $"highCapacity FormatMinorPatronageCompactTag must not truncate:\n{hiTag}");

                var army = new ArmyCompleteState
                {
                    ArmyGuid = 900UL,
                    Units = Enumerable.Range(1, 8)
                        .Select(i => new UnitCompleteState
                        {
                            UnitGuid = (ulong)(9000 + i),
                            LocalizedName = $"Unit{i}",
                            HealthRatio = 0.5f
                        })
                        .ToList()
                };

                string compactDmg = EnginePanelInspector.FormatArmyDamagedUnitsSummary(army);
                string hiDmg = EnginePanelInspector.FormatArmyDamagedUnitsSummary(army, highCapacity: true);
                Assert(compactDmg.Contains("9001:Unit1(50%)", StringComparison.Ordinal) &&
                       compactDmg.Contains("9006:Unit6(50%)", StringComparison.Ordinal) &&
                       !compactDmg.Contains("9007:", StringComparison.Ordinal) &&
                       compactDmg.Contains("+2 more", StringComparison.Ordinal),
                    $"Default FormatArmyDamagedUnitsSummary must cap at 6 with +2 more:\n{compactDmg}");
                for (int i = 1; i <= 8; i++)
                {
                    Assert(hiDmg.Contains($"{9000 + i}:Unit{i}(50%)", StringComparison.Ordinal),
                        $"highCapacity FormatArmyDamagedUnitsSummary missing unit {i}:\n{hiDmg}");
                }
                Assert(!hiDmg.Contains("more", StringComparison.Ordinal),
                    $"highCapacity FormatArmyDamagedUnitsSummary must not truncate:\n{hiDmg}");
            });

            run("SR19-SocDiplo-3: Negative GrievanceTiming and EraIndex sentinels render unknown while signed negative TurnsBeforeCanProposeAgain stays intact", () =>
            {
                string negMax = EnginePanelInspector.GrievanceTiming(new GrievanceDto { TurnCreated = 12, MaxDuration = UnknownSentinel, RemainingTurns = UnknownSentinel });
                string negTurn = EnginePanelInspector.GrievanceTiming(new GrievanceDto { TurnCreated = UnknownSentinel, MaxDuration = 10 });
                string negLegacy = EnginePanelInspector.GrievanceTiming(new GrievanceDto { TurnCreated = 4, RemainingTurns = -2 });
                string validMax = EnginePanelInspector.GrievanceTiming(new GrievanceDto { TurnCreated = 12, MaxDuration = 10 });
                Assert(negMax == "Expiration unknown" &&
                       negTurn == "Observed=unknown, MaxDuration=10" &&
                       negLegacy == "Expiration unknown" &&
                       validMax == "Observed=T12, MaxDuration=10",
                    $"Unexpected GrievanceTiming results: negMax={negMax} | negTurn={negTurn} | negLegacy={negLegacy} | validMax={validMax}");

                var negEraMinor = new MinorFactionRelationDto
                {
                    MinorEmpireIndex = 19,
                    Name = "Legacy Rebel",
                    Status = "Cityless",
                    EraIndex = UnknownSentinel,
                    IsPeaceful = false,
                    PatronizeFailures = "NoCity",
                    HomeStatus = "NoCity",
                    TerritoryIndices = new List<int>()
                };
                string statusText = EnginePanelInspector.FormatMinorStatusDisplay(negEraMinor, includeEra: true);
                string headerText = EnginePanelInspector.FormatMinorPanelHeaderLine(negEraMinor);
                string embeddedText = EnginePanelInspector.FormatEmbeddedDiplomacyMinorHeaderLine(negEraMinor);
                Assert(!statusText.Contains("Era=`-1`", StringComparison.Ordinal) &&
                       !headerText.Contains("Era=`-1`", StringComparison.Ordinal) &&
                       !embeddedText.Contains("Era=`-1`", StringComparison.Ordinal) &&
                       statusText.Contains("Era=`unknown`", StringComparison.Ordinal) &&
                       headerText.Contains("Era=`unknown`", StringComparison.Ordinal) &&
                       embeddedText.Contains("Era=`unknown`", StringComparison.Ordinal),
                    $"Negative EraIndex must render unknown:\n{statusText}\n{headerText}\n{embeddedText}");

                negEraMinor.EraIndex = 0;
                Assert(EnginePanelInspector.FormatMinorStatusDisplay(negEraMinor, includeEra: true).Contains("Era=`0`", StringComparison.Ordinal),
                    "EraIndex=0 must stay verbatim.");

                var sb = new StringBuilder();
                var late = new LateWarTelemetryDto
                {
                    Turn = 147,
                    DiplomaticExhaustionAndLogs = new List<BilateralWarExhaustionDto>
                    {
                        new()
                        {
                            OtherEmpireIndex = 2,
                            NumberOfTurnsBeforeCanProposeAgain = -3,
                            WarScoreGlobalMultiplierExact = 1m
                        }
                    }
                };
                LateWarTelemetryPanels.AppendDiplomaticExhaustionAndLogs(sb, late, 2);
                string lateOut = sb.ToString();
                Assert(lateOut.Contains("TurnsBeforeCanProposeAgain=`-3`", StringComparison.Ordinal),
                    $"LateWarTelemetryPanels must preserve signed negative TurnsBeforeCanProposeAgain:\n{lateOut}");
            });

            run("SR19-SocDiplo-4: Owned SR-19 files obey line caps, pure LF, zero BOM, secret-free, and strict purity", () =>
            {
                string repo = FindRepoRoot();
                var files = new (string Rel, int MaxLines)[]
                {
                    ("src/HumankindArena.CliHost/Panels/DiplomacyPanel.Compact.cs", 970),
                    ("src/HumankindArena.CliHost/Panels/MilitaryAndDiplomacyPanels.Minor.cs", 1000),
                    ("src/HumankindArena.CliHost/Panels/LateWarTelemetryPanels.cs", 1000),
                    ("src/HumankindArena.Orchestrator/Tests/SR19SocDiploTests.cs", 1000)
                };

                var banned = new[]
                {
                    (Name: "null-coalesce-zero", Rx: new Regex(@"\?\?\s*0\b")),
                    (Name: "null-coalesce-max", Rx: new Regex(@"\?\?\s*int\.MaxValue\b")),
                    (Name: "empty-catch", Rx: new Regex(@"catch\s*(?:\([^)]*\))?\s*\{\s*\}")),
                    (Name: "zero-arg-gvod", Rx: new Regex(@"\.GetValueOrDefault\(\s*\)")),
                    (Name: "secret-prefix", Rx: new Regex(@"sk-" + "st-"))
                };

                foreach (var (rel, maxLines) in files)
                {
                    string full = Path.Combine(repo, rel.Replace('/', Path.DirectorySeparatorChar));
                    Assert(File.Exists(full), $"Missing file: {rel}");
                    byte[] bytes = File.ReadAllBytes(full);
                    Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
                        $"{rel} must have zero UTF-8 BOM.");
                    string text = Utf8NoBom.GetString(bytes);
                    Assert(!text.Contains('\r'), $"{rel} must use pure LF line endings.");
                    string[] lines = text.Split('\n');
                    int lineCount = text.EndsWith("\n", StringComparison.Ordinal) ? lines.Length - 1 : lines.Length;
                    Assert(lineCount <= maxLines, $"{rel} has {lineCount} lines (cap {maxLines}).");

                    foreach (var (name, rx) in banned)
                        Assert(!rx.IsMatch(text), $"{rel} violated strict gate ({name}).");

                    for (int i = 0; i < lines.Length; i++)
                    {
                        string negAssign = "= " + "-1";
                        if (lines[i].Contains(negAssign, StringComparison.Ordinal) &&
                            !lines[i].TrimStart().StartsWith("//", StringComparison.Ordinal))
                        {
                            Assert(false, $"{rel}:{i + 1} introduced forbidden literal assignment token.");
                        }
                    }
                }
            });
        }

        private static EmpireCompleteHumanView BuildBaseView() => new()
        {
            Meta = new TurnMetaAndVictoryState
            {
                EmpireIndex = 1,
                Turn = 147,
                SandboxFrame = 200,
                GameId = "sr19-g",
                LoadId = "sr19-l",
                BridgeVersion = "0.6.20",
                NumberOfMajorEmpires = 4,
                IsAlive = true
            },
            Diplomacy = new DiplomacyCompleteState()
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
