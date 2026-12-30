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
/// MR-27 Beta verification suite:
/// - MR25-P2-2: WondersAndDeedsPanels SpaceRace B3 note clarifies absence from
///   EndGameDefinition_LastHumanStanding unless listed in rules:speed_endgame.
/// - MR25-P2-4: ProgressionAndSocietyPanels inlines FormatMaxedNegativeScoreWrapNote(s)
///   on the [Metric: ...] line for maxed negative Era Star scores while staying &lt;= 905L.
/// - MR26-P2-4: watch.cjs W4 self-test asserts all 14 exact Orchestrator tool labels
///   present in watch.js.
/// - Line-count hygiene, CRLF/LF preservation, zero null-coalescing-zero/minus-one,
///   and zero silent catches across Beta's touched C# files.
/// </summary>
public static class MR27UxParityAndW4CoverageTests
{
    private static readonly string[] ExpectedW4Keys =
    {
        "claim_wonder",
        "rename_entity",
        "change_unit_spawn_position",
        "detach_territory",
        "pick_tenet",
        "army_cursor_order",
        "army_action",
        "agent_action",
        "acknowledge_report",
        "minor_action",
        "map_ping",
        "consulate_action",
        "congress_action",
        "culture_transition"
    };

    public static void Register(Action<string, Action> run)
    {
        run("MR27-Beta-1: WondersAndDeedsPanels SpaceRace B3 note clarifies EndGameDefinition_LastHumanStanding and rules:speed_endgame", () =>
        {
            const string expectedUnclaim =
                "Unclaim refunds 0 Influence; cannot unclaim once InConstruction (ArtificialWonderTooLateToUnclaim=1024).";
            const string expectedB3 =
                "SpaceRace note (quirk B3): `EndGameCondition_SpaceRace` triggers even if disabled in rules (see EndGame rules; engine ignores disabled toggle).";
            const string expectedLhsNote =
                "Absent from EndGameDefinition_LastHumanStanding unless listed in rules:speed_endgame.";

            var view = BuildBaseView(seat: 0, width: 20, height: 10, turn: 420, frame: 1500);
            view.WondersAndProjects.ArtificialWonders.Add(new ArtificialWonderDto
            {
                DefinitionName = "Extension_ArtificialWonder_Era3_AngkorWat",
                LocalizedName = "Angkor Wat",
                EraIndex = 3,
                Status = "Unclaimed",
                ClaimCheckKnown = true,
                CanClaimNow = true
            });

            string openPanel = EnginePanelInspector.InspectPanel(view, "wonders", null);
            Assert(openPanel.Contains(expectedUnclaim, StringComparison.Ordinal) &&
                   openPanel.Contains(expectedB3, StringComparison.Ordinal) &&
                   openPanel.Contains(expectedLhsNote, StringComparison.Ordinal) &&
                   !openPanel.Contains("MR-24", StringComparison.Ordinal),
                $"Open wonders panel missing SpaceRace B3 / LastHumanStanding clarification:\n{openPanel}");

            view.WondersAndProjects.ClaimableWondersTotalCount = 0;
            view.WondersAndProjects.ClaimAnyWonderFailures = "AllArtificialWondersAlreadyClaimed";
            view.WondersAndProjects.ArtificialWonders[0].Status = "Built";
            view.WondersAndProjects.ArtificialWonders[0].IsBuilt = true;
            view.WondersAndProjects.ArtificialWonders[0].CanClaimNow = false;
            view.WondersAndProjects.ArtificialWonders[0].ClaimedByEmpireIndex = 1;
            view.WondersAndProjects.ArtificialWonders[0].ClaimerEmpireIndex = 1;
            view.WondersAndProjects.ArtificialWonders[0].CurrentEmpireIndex = 1;

            string claimedPanel = EnginePanelInspector.InspectPanel(view, "wonders", null);
            Assert(claimedPanel.Contains(expectedUnclaim, StringComparison.Ordinal) &&
                   claimedPanel.Contains(expectedB3, StringComparison.Ordinal) &&
                   claimedPanel.Contains(expectedLhsNote, StringComparison.Ordinal),
                $"All-claimed wonders panel missing SpaceRace B3 / LastHumanStanding clarification:\n{claimedPanel}");
        });

        run("MR27-Beta-2: ProgressionAndSocietyPanels appends wrap note on [Metric: ...] for negative maxed Era Star score and stays <= 905L", () =>
        {
            string root = FindRepoRoot();
            string panelPath = Path.Combine(root, "src", "HumankindArena.CliHost", "Panels", "ProgressionAndSocietyPanels.cs");
            int lineCount = File.ReadAllLines(panelPath, Encoding.UTF8).Length;
            Assert(lineCount <= 905,
                $"ProgressionAndSocietyPanels.cs grew to {lineCount}L, exceeding the 905L MR-27 cap.");

            var view = BuildBaseView(seat: 1, width: 76, height: 43, turn: 420, frame: 4200);
            view.Meta.EndGameEraLimit = 6;
            view.EraAndCulture.CurrentEraIndex = 6;
            view.EraAndCulture.CurrentFactionName = "Civilization_Era6_Americans";
            view.EraAndCulture.CurrentFactionLocalizedName = "Americans";
            view.EraAndCulture.AffinityOrientation = "Expansionist";
            view.EraAndCulture.EraStarsEarned = 14;
            view.EraAndCulture.EraStarsRequired = 0;
            view.EraAndCulture.IsNextEraUnlocked = false;
            view.EraAndCulture.EraStars = new List<EraStarDto>
            {
                new()
                {
                    DefinitionName = "Fame_EraStar_Merchant",
                    LocalizedName = "Merchant Stars",
                    Orientation = "Merchant",
                    LocalizedDescription = "Earn Money",
                    UnlockedLevel = 3,
                    MaxLevel = 3,
                    CurrentScore = -1670332f,
                    CurrentScoreExact = -1670332m,
                    FameReward = 0f,
                    FameRewardExact = 0m,
                    FameRewardKnown = true
                },
                new()
                {
                    DefinitionName = "Fame_EraStar_Scientist",
                    LocalizedName = "Scientist Stars",
                    Orientation = "Scientist",
                    LocalizedDescription = "Discover Technologies",
                    UnlockedLevel = 3,
                    MaxLevel = 3,
                    CurrentScore = 72f,
                    CurrentScoreExact = 72m,
                    FameReward = 0f,
                    FameRewardExact = 0m,
                    FameRewardKnown = true
                },
                new()
                {
                    DefinitionName = "Fame_EraStar_Builder",
                    LocalizedName = "Builder Stars",
                    Orientation = "Builder",
                    LocalizedDescription = "Build Districts",
                    UnlockedLevel = 3,
                    MaxLevel = 3,
                    CurrentScore = 0f,
                    CurrentScoreExact = 0m,
                    FameReward = 0f,
                    FameRewardExact = 0m,
                    FameRewardKnown = true
                },
                new()
                {
                    DefinitionName = "Fame_EraStar_Farmer",
                    LocalizedName = "Agrarian Stars",
                    Orientation = "Farmer",
                    LocalizedDescription = "Grow Population",
                    UnlockedLevel = 1,
                    MaxLevel = 3,
                    CurrentScore = 80f,
                    CurrentScoreExact = 80m,
                    NextThreshold = 120f,
                    NextThresholdExact = 120m,
                    FameReward = 200f,
                    FameRewardExact = 200m,
                    FameRewardKnown = true
                }
            };

            const string wrapTag = "[engine 32-bit FixedPoint wrap on maxed total]";
            foreach (string? filter in new string?[] { null, "stars" })
            {
                string panel = EnginePanelInspector.InspectPanel(view, "cultures", filter);
                string[] lines = panel.Split('\n').Select(l => l.TrimEnd('\r')).ToArray();

                string? merchantLine = lines.FirstOrDefault(l => l.Contains("[Metric: Earn Money]", StringComparison.Ordinal));
                Assert(merchantLine != null &&
                       merchantLine.Contains($"[Metric: Earn Money] {wrapTag}", StringComparison.Ordinal) &&
                       merchantLine.Contains("-1670332", StringComparison.Ordinal) &&
                       merchantLine.Contains("(MAXED)", StringComparison.Ordinal),
                    $"Merchant [Metric: ...] line must append wrap note on negative maxed score (filter={filter ?? "null"}):\n{panel}");

                string? scientistLine = lines.FirstOrDefault(l => l.Contains("[Metric: Discover Technologies]", StringComparison.Ordinal));
                string? builderLine = lines.FirstOrDefault(l => l.Contains("[Metric: Build Districts]", StringComparison.Ordinal));
                string? farmerLine = lines.FirstOrDefault(l => l.Contains("[Metric: Grow Population]", StringComparison.Ordinal));
                Assert(scientistLine != null && !scientistLine.Contains(wrapTag, StringComparison.Ordinal) &&
                       builderLine != null && !builderLine.Contains(wrapTag, StringComparison.Ordinal) &&
                       farmerLine != null && !farmerLine.Contains(wrapTag, StringComparison.Ordinal),
                    $"Positive, zero, and non-maxed [Metric: ...] lines must omit wrap note (filter={filter ?? "null"}):\n{panel}");
            }
        });

        run("MR27-Beta-3: watch.cjs W4 self-test asserts all 14/14 new tool labels present in watch.js", () =>
        {
            string root = FindRepoRoot();
            string watchCjs = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.WebDashboard", "tests", "watch.cjs"), Encoding.UTF8);
            string watchJs = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.WebDashboard", "wwwroot", "watch.js"), Encoding.UTF8);

            Match w4Match = Regex.Match(
                watchCjs,
                @"for\s*\(\s*const\s+key\s+of\s*\[(?<items>[^\]]+)\]\s*\)\s*(?:\{\s*)?assert\s*\(\s*Object\.hasOwn\s*\(\s*api\.words\s*,\s*key\s*\)",
                RegexOptions.CultureInvariant);
            Assert(w4Match.Success, "watch.cjs W4 assertion loop over api.words not found.");

            var assertedKeys = Regex.Matches(w4Match.Groups["items"].Value, @"""([^""]+)""", RegexOptions.CultureInvariant)
                .Select(m => m.Groups[1].Value)
                .ToList();
            Assert(assertedKeys.Count == 14 && assertedKeys.Distinct(StringComparer.Ordinal).Count() == 14,
                $"watch.cjs W4 assertion array must list exactly 14 unique keys, found {assertedKeys.Count} ({string.Join(", ", assertedKeys)}).");

            foreach (string key in ExpectedW4Keys)
            {
                Assert(assertedKeys.Contains(key, StringComparer.Ordinal),
                    $"watch.cjs W4 assertion array missing key '{key}'.");
                Assert(Regex.IsMatch(watchJs, $@"\b{Regex.Escape(key)}\s*:\s*""[^""]+""", RegexOptions.CultureInvariant),
                    $"watch.js words map missing non-empty label for key '{key}'.");
            }
        });

        run("MR27-Beta-4: Beta touched files pass line-cap, CRLF/LF preservation, zero null-coalescing-0/-1, and zero silent catches", () =>
        {
            string root = FindRepoRoot();
            var csFiles = new (string RelPath, int MaxLines, bool ExpectCrlf)[]
            {
                ("src/HumankindArena.CliHost/Panels/WondersAndDeedsPanels.cs", 853, true),
                ("src/HumankindArena.CliHost/Panels/ProgressionAndSocietyPanels.cs", 905, true),
                ("src/HumankindArena.Orchestrator/Tests/MR27UxParityAndW4CoverageTests.cs", 950, false)
            };

            var q0Rx = new Regex(@"\?\?\s*0\b", RegexOptions.CultureInvariant);
            var qm1Rx = new Regex(@"\?\?\s*-1\b", RegexOptions.CultureInvariant);
            var silentCatchRx = new Regex(@"\bcatch\s*(?:\([^)]*\))?\s*\{\s*\}", RegexOptions.CultureInvariant);

            foreach (var (relPath, maxLines, expectCrlf) in csFiles)
            {
                string fullPath = Path.Combine(root, relPath.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(fullPath), $"Missing file: {relPath}");
                byte[] bytes = File.ReadAllBytes(fullPath);
                AssertLineEndings(relPath, bytes, expectCrlf);

                string text = Encoding.UTF8.GetString(bytes);
                int lines = CountLines(text);
                Assert(lines <= maxLines, $"{relPath} has {lines} lines, exceeding cap {maxLines}.");
                Assert(!q0Rx.IsMatch(text), $"{relPath} contains disallowed null-coalescing zero fallback.");
                Assert(!qm1Rx.IsMatch(text), $"{relPath} contains disallowed null-coalescing minus-one fallback.");
                Assert(!silentCatchRx.IsMatch(text), $"{relPath} contains disallowed silent catch block.");
            }

            string watchCjsRel = "src/HumankindArena.WebDashboard/tests/watch.cjs";
            byte[] watchCjsBytes = File.ReadAllBytes(Path.Combine(root, watchCjsRel.Replace('/', Path.DirectorySeparatorChar)));
            AssertLineEndings(watchCjsRel, watchCjsBytes, expectCrlf: false);
            int watchCjsLines = CountLines(Encoding.UTF8.GetString(watchCjsBytes));
            Assert(watchCjsLines <= 300, $"{watchCjsRel} has {watchCjsLines} lines, exceeding cap 300.");
        });
    }

    private static void AssertLineEndings(string relPath, byte[] bytes, bool expectCrlf)
    {
        int crlf = 0;
        int lfOnly = 0;
        int crOnly = 0;
        for (int i = 0; i < bytes.Length; i++)
        {
            if (bytes[i] == '\r')
            {
                if (i + 1 < bytes.Length && bytes[i + 1] == '\n')
                {
                    crlf++;
                    i++;
                }
                else
                {
                    crOnly++;
                }
            }
            else if (bytes[i] == '\n')
            {
                lfOnly++;
            }
        }

        Assert(crOnly == 0, $"{relPath} has {crOnly} stray CR bytes.");
        if (expectCrlf)
        {
            Assert(crlf > 0 && lfOnly == 0,
                $"{relPath} must preserve CRLF endings (crlf={crlf}, lfOnly={lfOnly}).");
        }
        else
        {
            Assert(lfOnly > 0 && crlf == 0,
                $"{relPath} must preserve LF endings (lfOnly={lfOnly}, crlf={crlf}).");
        }

        bool hasTrailingNewline = bytes.Length > 0 && bytes[^1] == '\n';
        Assert(hasTrailingNewline, $"{relPath} must end with a trailing newline.");
    }

    private static int CountLines(string text)
    {
        if (text.Length == 0) return 0;
        int count = 0;
        foreach (char ch in text)
        {
            if (ch == '\n') count++;
        }
        return text[^1] == '\n' ? count : count + 1;
    }

    private static EmpireCompleteHumanView BuildBaseView(int seat, int width, int height, int turn, int frame) => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            EmpireIndex = seat,
            GameId = "mr27-beta-test",
            LoadId = "mr27-load",
            BridgeVersion = "0.6.20",
            Turn = turn,
            SandboxFrame = frame,
            WorldWidth = width,
            WorldHeight = height,
            WorldWrap = true,
            NumberOfMajorEmpires = 4,
            IsAlive = true,
            KnownFameStandings = new List<FameStandingDto>
            {
                new() { EmpireIndex = seat, IsSelf = true },
                new() { EmpireIndex = (seat + 1) % 4 }
            }
        },
        Map = new MapVisionState { HexTilesIncluded = true, TotalWorldTiles = width * height },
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
        if (!condition) throw new InvalidOperationException("MR27-Beta assertion failed: " + message);
    }
}
