using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MR-24 Beta verification suite:
/// - EndGameRuleText surfaces B3 (SpaceRace ignores activation in BOTH completion and notification paths),
///   B4 (OptionalEmpireIndexes uses .Length only across 4 subclasses), and Q1 (no holding period + duel alert suppression).
/// - EndGameVisibility surfaces B4 and B8 annotations (float32 CeilToInt vs trunc) while respecting hidden flags.
/// - CurrentRulesPanel.EndGameWarnings renders B3, B7 (branch 2 dead code even when First == Second), and
///   B8 (float32 vs double edge cases) while keeping CurrentRulesPanel.Sections.cs &lt;= 890L pure LF.
/// - WatchPodium keeps native RankedEmpireIndexes order authoritative (never re-sorts) and emits the
///   truncated-tie audit badge when raw decimal order diverges from native truncated order.
/// </summary>
public static class MR24EndGamePanelsWatchAndTieBreakTests
{
    public static void Register(Action<string, Action> run)
    {
        run("MR24-Beta-1: EndGameRuleText surfaces B3 (both SpaceRace bypasses), B4 (.Length only), and Q1 (duel suppression)", () =>
        {
            var view = BuildBaseView(seat: 0, turn: 420, frame: 1200);
            view.Meta.EndGame = new EndGameStatusDto
            {
                ActiveDefinitionName = "EndGameDefinition_Custom",
                EndGameStatus = "NotEnded",
                Conditions = new List<EndGameConditionDto>
                {
                    new() { TypeName = "SpaceRace", DefinitionName = "EndGameCondition_SpaceRace", IsEnabled = false, IsHidden = false },
                    new()
                    {
                        TypeName = "EmpireEliminated",
                        DefinitionName = "EndGameCondition_EmpireEliminated",
                        IsEnabled = true,
                        IsHidden = false,
                        ParameterNotes = new List<string> { "OptionalEmpireIndexes=2,3" }
                    },
                    new()
                    {
                        TypeName = "DeedAccomplished",
                        DefinitionName = "EndGameCondition_DeedAccomplished",
                        IsEnabled = true,
                        IsHidden = false,
                        ParameterNotes = new List<string> { "OptionalEmpireIndexes=1,2" }
                    },
                    new()
                    {
                        TypeName = "SpecificDiplomaticRelation",
                        DefinitionName = "EndGameCondition_SpecificDiplomaticRelation",
                        IsEnabled = true,
                        IsHidden = false,
                        ParameterNotes = new List<string> { "OptionalEmpireIndexes=2" }
                    },
                    new()
                    {
                        TypeName = string.Empty,
                        DefinitionName = "EndGameCondition_ValueTreshold",
                        IsEnabled = true,
                        IsHidden = false,
                        ParameterNotes = new List<string> { "OptionalEmpireIndexes=0,2" }
                    },
                    new()
                    {
                        TypeName = "AllEmpireVassalized",
                        DefinitionName = "EndGameCondition_AllPlayerVassalized",
                        IsEnabled = true,
                        IsHidden = false,
                        NumberOfConcurentTurnBeforeEnd = 10
                    },
                    new()
                    {
                        TypeName = "WarWon",
                        DefinitionName = "EndGameCondition_WarWon",
                        IsEnabled = true,
                        IsHidden = false,
                        ParameterNotes = new List<string> { "OptionalEmpireIndexes=2,3" }
                    }
                }
            };

            string panel = EnginePanelInspector.FormatEndGameStatusLine(view);
            Assert(panel.Contains("SpaceRace B3 warning (configured disabled, still active)", StringComparison.Ordinal) &&
                   panel.Contains("TriggerEndGameAtEndOfTurn(13)", StringComparison.Ordinal) &&
                   panel.Contains("SimulationEventRaised_EmpireWideConstructionStarted", StringComparison.Ordinal) &&
                   panel.Contains("ignore EndGameConditionActivation[i]", StringComparison.Ordinal) &&
                   panel.Contains("IsValid() always false", StringComparison.Ordinal),
                $"B3 SpaceRace must warn about BOTH completion and approaching notification bypass even when disabled:\n{panel}");

            Assert(panel.Contains("zero survivors in its scenario group", StringComparison.Ordinal) &&
                   panel.Contains("B4: OptionalEmpireIndexes uses .Length only", StringComparison.Ordinal) &&
                   panel.Contains("Sandbox.MajorEmpires[0..len-1]", StringComparison.Ordinal) &&
                   panel.Contains("DeedAccomplished B4 warning:", StringComparison.Ordinal) &&
                   panel.Contains("SpecificDiplomaticRelation B4 warning:", StringComparison.Ordinal) &&
                   panel.Contains("EndGameCondition_ValueTreshold B4 warning:", StringComparison.Ordinal) &&
                   !panel.Contains("WarWon B4 warning:", StringComparison.Ordinal),
                $"B4 must annotate all 4 affected subclasses (including ValueTreshold spelling) and exclude WarWon:\n{panel}");

            Assert(panel.Contains("direct vassals, with no holding period", StringComparison.Ordinal) &&
                   panel.Contains("NumberOfConcurentTurnBeforeEnd unused", StringComparison.Ordinal) &&
                   panel.Contains("Q1: TryNotify suppresses approaching alert when aliveCount == 2", StringComparison.Ordinal),
                $"Q1 AllEmpireVassalized must note unused holding period and duel alert suppression:\n{panel}");

            // Hidden SpaceRace must never leak B3 warning into player panel.
            var hiddenView = BuildBaseView(seat: 0, turn: 420, frame: 1200);
            hiddenView.Meta.EndGame = new EndGameStatusDto
            {
                EndGameStatus = "NotEnded",
                Conditions = new List<EndGameConditionDto>
                {
                    new() { TypeName = "SpaceRace", DefinitionName = "EndGameCondition_SpaceRace", IsEnabled = false, IsHidden = true }
                }
            };
            string hiddenPanel = EnginePanelInspector.FormatEndGameStatusLine(hiddenView);
            Assert(!hiddenPanel.Contains("SpaceRace", StringComparison.Ordinal) &&
                   !hiddenPanel.Contains("B3", StringComparison.Ordinal),
                $"Hidden SpaceRace must not leak B3 warning:\n{hiddenPanel}");
        });

        run("MR24-Beta-2: EndGameVisibility emits B4 and B8 annotations using float precision without leaking hidden rules", () =>
        {
            var view = BuildBaseView(seat: 0, turn: 50, frame: 300);
            view.Meta.EndGame = new EndGameStatusDto
            {
                EndGameStatus = "NotEnded",
                TurnLimit = 107,
                Conditions = new List<EndGameConditionDto>
                {
                    new()
                    {
                        TypeName = "TurnLimit",
                        DefinitionName = "EndGameCondition_TurnLimit",
                        IsEnabled = true,
                        IsHidden = false,
                        TurnLimit = 100,
                        ParameterNotes = new List<string> { "EffectiveTurnLimitCeil=108" }
                    },
                    new()
                    {
                        TypeName = "EmpireEliminated",
                        DefinitionName = "EndGameCondition_EmpireEliminated",
                        IsEnabled = true,
                        IsHidden = false,
                        ParameterNotes = new List<string> { "OptionalEmpireIndexes=2" }
                    },
                    new()
                    {
                        TypeName = "DeedAccomplished",
                        DefinitionName = "EndGameCondition_DeedAccomplished",
                        IsEnabled = true,
                        IsHidden = false,
                        ParameterNotes = new List<string> { "OptionalEmpireIndexes=1,2" }
                    }
                }
            };

            string panel = EnginePanelInspector.FormatEndGameStatusLine(view);
            Assert(panel.Contains("Turns remaining=57 (B8: controller trunc=107 vs GetTurnLimit ceil=108)", StringComparison.Ordinal),
                $"EndGameVisibility must surface B8 truncation vs float ceiling mismatch:\n{panel}");
            Assert(panel.Contains("Living majors in public standings=3/3 (eliminated=0; scenario-scoped) [B4: OptionalEmpireIndexes uses .Length only -> MajorEmpires[0..len-1]]", StringComparison.Ordinal) &&
                   panel.Contains("B4(DeedAccomplished): OptionalEmpireIndexes uses .Length only (MajorEmpires[0..len-1])", StringComparison.Ordinal),
                $"EndGameVisibility must preserve scenario-scoped wording and append B4 notes:\n{panel}");

            // Standings unavailable -> B4 annotation for EmpireEliminated must still surface.
            view.Meta.KnownFameStandings.Clear();
            string noStandings = EnginePanelInspector.FormatEndGameStatusLine(view);
            Assert(noStandings.Contains("B4(EmpireEliminated,DeedAccomplished): OptionalEmpireIndexes uses .Length only", StringComparison.Ordinal),
                $"B4 must not be dropped when standings are unavailable:\n{noStandings}");

            // Hidden TurnLimit suppresses B8 completely.
            view.Meta.EndGame.Conditions[0].IsHidden = true;
            string hiddenTl = EnginePanelInspector.FormatEndGameStatusLine(view);
            Assert(!hiddenTl.Contains("B8:", StringComparison.Ordinal) &&
                   !hiddenTl.Contains("Turns remaining=", StringComparison.Ordinal) &&
                   !hiddenTl.Contains("108", StringComparison.Ordinal),
                $"Hidden TurnLimit must not leak B8 or remaining turns:\n{hiddenTl}");

            // Fallback B8 note when EffectiveTurnLimitCeil is absent but base != scaled live limit.
            view.Meta.EndGame.Conditions[0].IsHidden = false;
            view.Meta.EndGame.Conditions[0].ParameterNotes.Clear();
            string fallbackB8 = EnginePanelInspector.FormatEndGameStatusLine(view);
            Assert(fallbackB8.Contains("Turns remaining=57 (B8: controller truncates (int)((float)base*mult) vs GetTurnLimit CeilToInt)", StringComparison.Ordinal),
                $"Scaled TurnLimit without EffectiveTurnLimitCeil note must still note B8 truncation formula:\n{fallbackB8}");
        });

        run("MR24-Beta-3: CurrentRulesPanel.EndGameWarnings renders B3, B7 (branch 2 dead code), and float32 B8, keeping Sections <= 890L", () =>
        {
            string repo = FindRepoRoot();
            string sectionsPath = Path.Combine(repo, "src", "HumankindArena.CliHost", "Panels", "CurrentRulesPanel.Sections.cs");
            byte[] sectionsBytes = File.ReadAllBytes(sectionsPath);
            Assert(!sectionsBytes.Contains((byte)'\r'), "CurrentRulesPanel.Sections.cs must preserve pure LF endings.");
            int sectionsLines = File.ReadAllLines(sectionsPath).Length;
            Assert(sectionsLines <= 890, $"CurrentRulesPanel.Sections.cs must stay <= 890L, got {sectionsLines}L.");

            foreach (string rel in new[]
                     {
                         "src/HumankindArena.CliHost/Panels/EndGameRuleText.cs",
                         "src/HumankindArena.CliHost/EndGameVisibility.cs",
                         "src/HumankindArena.CliHost/Panels/CurrentRulesPanel.EndGameWarnings.cs",
                         "src/HumankindArena.WebDashboard/Watch/WatchPodium.cs"
                     })
            {
                string full = Path.Combine(repo, rel.Replace('/', Path.DirectorySeparatorChar));
                byte[] bytes = File.ReadAllBytes(full);
                Assert(!bytes.Contains((byte)'\r'), $"{rel} must preserve pure LF endings.");
                int count = File.ReadAllLines(full).Length;
                Assert(count <= 950, $"{rel} must stay <= 950L, got {count}L.");
            }

            // Case 1: B8 float32 edge case (100 * 1.07f -> 107.000008f -> trunc=107, float ceil=108; double ceil would wrongly be 107!)
            var view = BuildBaseView(seat: 0, turn: 20, frame: 100);
            view.Meta.EndGame = new EndGameStatusDto
            {
                TurnLimit = 107,
                Conditions = new List<EndGameConditionDto>
                {
                    new()
                    {
                        TypeName = "TurnLimit",
                        DefinitionName = "EndGameCondition_TurnLimit",
                        IsEnabled = true,
                        IsHidden = false,
                        TurnLimit = 100,
                        ParameterNotes = new List<string>
                        {
                            "FirstNotificationDelay=25",
                            "SecondNotificationDelay=5",
                            "SecondNotificationDelayBug=DeadCode_EngineUsesFirstNotificationDelayTwice_B7"
                        }
                    }
                }
            };
            var rules = MakeSpeedRules(baseTurnLimit: 100, liveTurnLimit: 107, mult: 1.07f, spaceRaceEnabled: false);
            string panel = CurrentRulesPanel.Format(view, rules, null, "speed_endgame");
            Assert(panel.Contains("B3 warning (configured disabled, still active)", StringComparison.Ordinal) &&
                   panel.Contains("TriggerEndGameAtEndOfTurn(13)", StringComparison.Ordinal) &&
                   panel.Contains("SimulationEventRaised_EmpireWideConstructionStarted", StringComparison.Ordinal),
                $"speed_endgame must render B3 warning on disabled SpaceRace:\n{panel}");
            Assert(panel.Contains("B7 (SecondNotificationDelayBug)", StringComparison.Ordinal) &&
                   panel.Contains("reads FirstNotificationDelay twice", StringComparison.Ordinal) &&
                   panel.Contains("branch 2 (LastNotification) is dead code even when First == Second", StringComparison.Ordinal) &&
                   panel.Contains("(first=25, second=5)", StringComparison.Ordinal),
                $"speed_endgame must render B7 dead-code warning with observed delays:\n{panel}");
            Assert(panel.Contains("B8 MISMATCH: EndGameController.SetEndGameCondition truncates (int)((float)100*1.07)=107, while EndGameCondition_TurnLimit.GetTurnLimit CeilToInt=108", StringComparison.Ordinal),
                $"speed_endgame must compute float32 B8 ceiling (100 * 1.07f -> 107 vs 108, NOT double 107):\n{panel}");

            // Case 2: 300 * 0.33f -> 99.000008f -> trunc=99, float ceil=100 (double ceil would wrongly be 99).
            var r033 = MakeSpeedRules(baseTurnLimit: 300, liveTurnLimit: 99, mult: 0.33f, spaceRaceEnabled: true);
            string p033 = CurrentRulesPanel.Format(view, r033, null, "speed_endgame");
            Assert(p033.Contains("B8 MISMATCH:", StringComparison.Ordinal) &&
                   p033.Contains("=99", StringComparison.Ordinal) &&
                   p033.Contains("CeilToInt=100", StringComparison.Ordinal) &&
                   p033.Contains("B3 warning (active)", StringComparison.Ordinal),
                $"speed_endgame must detect 300 * 0.33f float32 B8 mismatch (99 vs 100):\n{p033}");

            // Case 3: 300 * 1.1f -> exact float32 330.0f (trunc=330 == float ceil=330; double (double)300*(double)1.1f would wrongly be 331).
            var r110 = MakeSpeedRules(baseTurnLimit: 300, liveTurnLimit: 330, mult: 1.1f, spaceRaceEnabled: null);
            string p110 = CurrentRulesPanel.Format(view, r110, null, "speed_endgame");
            Assert(!p110.Contains("B8 MISMATCH:", StringComparison.Ordinal) &&
                   p110.Contains("B3 warning (activation unknown, still active)", StringComparison.Ordinal),
                $"speed_endgame must NOT emit false B8 mismatch on 300 * 1.1f (float32 exact 330):\n{p110}");

            // Case 4: Disabled TurnLimit emits neither B7 nor B8; hidden viewCond never leaks notification delays.
            var rDis = MakeSpeedRules(baseTurnLimit: 100, liveTurnLimit: 107, mult: 1.07f, spaceRaceEnabled: false, turnLimitEnabled: false);
            string pDis = CurrentRulesPanel.Format(view, rDis, null, "speed_endgame");
            Assert(!pDis.Contains("B7 (", StringComparison.Ordinal) && !pDis.Contains("B8 MISMATCH:", StringComparison.Ordinal),
                $"Disabled TurnLimit must not emit B7 or B8 warnings:\n{pDis}");

            view.Meta.EndGame.Conditions[0].IsHidden = true;
            string pHidden = CurrentRulesPanel.Format(view, rules, null, "speed_endgame");
            Assert(!pHidden.Contains("first=25", StringComparison.Ordinal) && !pHidden.Contains("second=5", StringComparison.Ordinal),
                $"Hidden viewer TurnLimit condition must not leak notification delays into speed_endgame:\n{pHidden}");
        });

        run("MR24-Beta-4: WatchPodium preserves native order (never re-sorts) and emits truncated-tie audit badge", () =>
        {
            string repo = FindRepoRoot();
            string webCsproj = File.ReadAllText(Path.Combine(repo, "src", "HumankindArena.WebDashboard", "HumankindArena.WebDashboard.csproj"));
            Assert(!webCsproj.Contains("PlayerScope", StringComparison.OrdinalIgnoreCase),
                "WebDashboard.csproj must keep zero PlayerScope project reference.");

            var webAsm = LoadWebDashboardAssembly(repo);
            var podiumType = webAsm.GetType("HumankindArena.WebDashboard.WatchPodium", throwOnError: true)!;
            var fromOverview = podiumType.GetMethod("FromOverview", BindingFlags.NonPublic | BindingFlags.Static)!;
            var standingsProp = podiumType.GetProperty("Standings", BindingFlags.Public | BindingFlags.Instance)!;
            var badgeProp = podiumType.GetProperty("TieBreakAuditBadge", BindingFlags.Public | BindingFlags.Instance)!;
            var camelJson = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

            (int[] Seats, string? Badge, string Json) EvalOverview(string json, int count)
            {
                using var doc = JsonDocument.Parse(json);
                object? podium = fromOverview.Invoke(null, new object[] { doc.RootElement, count });
                Assert(podium != null, $"Expected non-null WatchPodium for: {json}");
                var arr = (Array)standingsProp.GetValue(podium)!;
                int[] seats = new int[arr.Length];
                for (int i = 0; i < arr.Length; i++)
                {
                    object item = arr.GetValue(i)!;
                    seats[i] = (int)item.GetType().GetProperty("Seat")!.GetValue(item)!;
                }
                string? badge = (string?)badgeProp.GetValue(podium);
                string serialized = JsonSerializer.Serialize(podium, camelJson);
                return (seats, badge, serialized);
            }

            // (a) Truncated tie where raw decimal order [E1(1200.9), E3(1200.1)] differs from native [E3, E1].
            var div = EvalOverview(
                """{"Turn":420,"NumberOfMajorEmpires":2,"EndGameStatus":"EndGame","FinalScoreboard":{"EndGameStatus":"EndGame","RankedEmpireIndexes":[1,0],"FinalFamePerEmpireIndex":[1200.9,1200.1]}}""",
                count: 2);
            Assert(div.Seats.SequenceEqual(new[] { 1, 0 }) &&
                   div.Badge == "truncated-tie-order-differs-from-decimal" &&
                   div.Json.Contains("\"tieBreakAuditBadge\":\"truncated-tie-order-differs-from-decimal\"", StringComparison.Ordinal),
                $"WatchPodium must preserve native [1,0] order and emit truncated-tie audit badge; got seats=[{string.Join(",", div.Seats)}] badge={div.Badge} json={div.Json}");

            // (b) Exact decimal tie [E2(500.0), E0(500.0)] -> native order preserved, no decimal-vs-truncated badge.
            var exactTie = EvalOverview(
                """{"Turn":420,"NumberOfMajorEmpires":3,"EndGameStatus":"EndGame","FinalScoreboard":{"EndGameStatus":"EndGame","RankedEmpireIndexes":[2,0,1],"FinalFamePerEmpireIndex":[500.0,400.0,500.0]}}""",
                count: 3);
            Assert(exactTie.Seats.SequenceEqual(new[] { 2, 0, 1 }) &&
                   exactTie.Badge == null &&
                   !exactTie.Json.Contains("tieBreakAuditBadge", StringComparison.Ordinal),
                $"Exact tie following native rule must keep [2,0,1] and omit audit badge; got seats=[{string.Join(",", exactTie.Seats)}] badge={exactTie.Badge} json={exactTie.Json}");

            // (c) Distinct truncated integer fame [E0(501.0), E2(500.9)] -> native order preserved, no badge.
            var distinct = EvalOverview(
                """{"Turn":420,"NumberOfMajorEmpires":2,"EndGameStatus":"EndGame","FinalScoreboard":{"EndGameStatus":"EndGame","RankedEmpireIndexes":[0,1],"FinalFamePerEmpireIndex":[501.0,500.9]}}""",
                count: 2);
            Assert(distinct.Seats.SequenceEqual(new[] { 0, 1 }) &&
                   distinct.Badge == null &&
                   !distinct.Json.Contains("tieBreakAuditBadge", StringComparison.Ordinal),
                $"Distinct truncated fame must keep [0,1] and omit audit badge; got badge={distinct.Badge} json={distinct.Json}");

            // (d) Hypothetical native order violating truncated rule [E0(1200.9), E1(1200.1)] -> NEVER re-sort, flag mismatch badge!
            var nativeMismatch = EvalOverview(
                """{"Turn":420,"NumberOfMajorEmpires":2,"EndGameStatus":"EndGame","FinalScoreboard":{"EndGameStatus":"EndGame","RankedEmpireIndexes":[0,1],"FinalFamePerEmpireIndex":[1200.9,1200.1]}}""",
                count: 2);
            Assert(nativeMismatch.Seats.SequenceEqual(new[] { 0, 1 }) &&
                   nativeMismatch.Badge == "native-order-differs-from-truncated-tie-rule" &&
                   nativeMismatch.Json.Contains("\"tieBreakAuditBadge\":\"native-order-differs-from-truncated-tie-rule\"", StringComparison.Ordinal),
                $"WatchPodium must NEVER re-sort native order even when violating truncated rule; got seats=[{string.Join(",", nativeMismatch.Seats)}] badge={nativeMismatch.Badge} json={nativeMismatch.Json}");
        });
    }

    private static MatchRulesSnapshotDto MakeSpeedRules(
        int baseTurnLimit,
        int liveTurnLimit,
        float mult,
        bool? spaceRaceEnabled,
        bool turnLimitEnabled = true) => new()
    {
        GameId = "mr24-beta",
        LoadId = "mr24-load",
        ExtractedTurn = 20,
        SandboxFrame = 100,
        DatabaseRevision = 1,
        GameSpeed = new GameSpeedRulesDto
        {
            DefinitionName = "GameSpeed_Custom",
            EndGameTurnLimitMultiplier = mult
        },
        EndGame = new EndGameRulesDto
        {
            DefinitionName = "EndGameDefinition_Custom",
            IsEndless = false,
            TurnLimit = turnLimitEnabled ? liveTurnLimit : null,
            Conditions = new List<EndGameConditionRuleDto>
            {
                new() { DefinitionName = "EndGameCondition_TurnLimit", TypeName = "TurnLimit", IsEnabled = turnLimitEnabled, TurnLimit = baseTurnLimit },
                new() { DefinitionName = "EndGameCondition_SpaceRace", TypeName = "SpaceRace", IsEnabled = spaceRaceEnabled }
            }
        }
    };

    private static EmpireCompleteHumanView BuildBaseView(int seat, int turn, int frame) => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            EmpireIndex = seat,
            Turn = turn,
            SandboxFrame = frame,
            GameId = "mr24-beta",
            LoadId = "mr24-load",
            BridgeVersion = "0.6.20",
            IsAlive = true,
            WorldWidth = 20,
            WorldHeight = 10,
            NumberOfMajorEmpires = 3,
            KnownFameStandings = new List<FameStandingDto>
            {
                new() { EmpireIndex = 0, IsSelf = seat == 0, IsAlive = true },
                new() { EmpireIndex = 1, IsSelf = seat == 1, IsAlive = true },
                new() { EmpireIndex = 2, IsSelf = seat == 2, IsAlive = true }
            }
        },
        Economy = new EconomyAndResourcesState(),
        EraAndCulture = new EraAndCultureState(),
        CultureAndCivics = new CultureAndCivicsState(),
        Religion = new ReligionCompleteState(),
        Diplomacy = new DiplomacyCompleteState(),
        Military = new MilitaryCompleteState(),
        Map = new MapVisionState(),
        EventsAndNotifications = new EventsAndNotificationsState(),
        WondersAndProjects = new WondersAndProjectsState()
    };

    private static Assembly LoadWebDashboardAssembly(string repo)
    {
        string rel = Path.Combine(repo, "src", "HumankindArena.WebDashboard", "bin", "Release", "net8.0", "HumankindArena.WebDashboard.dll");
        if (File.Exists(rel)) return Assembly.LoadFrom(rel);
        string dbg = Path.Combine(repo, "src", "HumankindArena.WebDashboard", "bin", "Debug", "net8.0", "HumankindArena.WebDashboard.dll");
        if (File.Exists(dbg)) return Assembly.LoadFrom(dbg);
        throw new FileNotFoundException("HumankindArena.WebDashboard.dll not built; run dotnet build first.");
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "src", "HumankindArena.CliHost", "Panels", "CurrentRulesPanel.EndGameWarnings.cs")))
                return dir.FullName;
            dir = dir.Parent;
        }
        return Directory.GetCurrentDirectory();
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
