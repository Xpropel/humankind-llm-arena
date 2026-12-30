using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MR-23 Beta verification suite:
/// - CurrentRulesPanel (eras_stars) flags B10 div-by-zero when BaseGlobalEraThreshold &gt; 0 &amp;&amp;
///   TheoreticalTurnCount &lt;= 0, and notes the native skip (keeps 1.0f) when BaseGlobalEraThreshold &lt;= 0.
/// - MandatoryDecisionService.TryBuildCultureConfirmationItem warns when EraLimit.Trigger ==
///   FactionConfirmation that confirm_culture_change jumps directly to EndGameStatus=2
///   (SandboxState_GameOver, bypassing LastTurn).
/// - ActionAvailabilityEvaluator.IsActionableOsmosis restricts actionable offers strictly to
///   {TechnologyForSale, CivicsShakedown} (rejecting ScientificOsmosis, Invalid, None, empty/null).
/// - LiveEraReadout renders CultureLockLeakWarnings (faithful to [ERRATA-1]), stays clean when empty,
///   surfaces EraLimit FactionConfirmation warning &amp; [ERRATA-3] rounding note, and keeps watch files bounded.
/// </summary>
public static class MR23EraPanelsOsmosisAndEraLimitTests
{
    private const string ExpectedB10DivWarn = "[B10 div-by-zero: native clamps Infinity to 1.0f]";
    private const string ExpectedB10SkipNote = "[native skips div when GlobalThreshold<=0, keeps 1.0f]";

    public static void Register(Action<string, Action> run)
    {
        run("MR23-Beta-1: CurrentRulesPanel flags B10 div-by-zero only when GlobalThreshold > 0 and TheoreticalTurns <= 0", () =>
        {
            var view = BuildBaseView(seat: 0, turn: 120, frame: 500);
            var rules = new MatchRulesSnapshotDto
            {
                GameId = view.Meta.GameId,
                LoadId = view.Meta.LoadId,
                ExtractedTurn = view.Meta.Turn,
                SandboxFrame = view.Meta.SandboxFrame,
                DatabaseRevision = 1,
                TimelineAndEras = new TimelineAndErasRulesDto
                {
                    TimelineDefinitionName = "Timeline_Default",
                    StartingEraIndex = 0,
                    EndingEraIndex = 6,
                    Eras = new List<EraRuleDto>
                    {
                        new() { EraIndex = 1, DefinitionName = "Era1_DivZero", TheoreticalTurnCount = 0, BaseGlobalEraThreshold = 50, EraStarsRequiredExact = 7m },
                        new() { EraIndex = 2, DefinitionName = "Era2_NegTurns", TheoreticalTurnCount = -1, BaseGlobalEraThreshold = 40, EraStarsRequiredExact = 7m },
                        new() { EraIndex = 3, DefinitionName = "Era3_ZeroThr", TheoreticalTurnCount = 0, BaseGlobalEraThreshold = 0, EraStarsRequiredExact = 7m },
                        new() { EraIndex = 4, DefinitionName = "Era4_NegThr", TheoreticalTurnCount = 0, BaseGlobalEraThreshold = -5, EraStarsRequiredExact = 7m },
                        new() { EraIndex = 5, DefinitionName = "Era5_Healthy", TheoreticalTurnCount = 30, BaseGlobalEraThreshold = 50, EraStarsRequiredExact = 7m },
                        new() { EraIndex = 6, DefinitionName = "Era6_Unknown", TheoreticalTurnCount = null, BaseGlobalEraThreshold = 50, EraStarsRequiredExact = 0m }
                    }
                }
            };

            string panel = CurrentRulesPanel.Format(view, rules, null, "eras_stars").Replace("\r\n", "\n");
            string[] lines = panel.Split('\n');
            string LineFor(string name) => lines.First(l => l.Contains(name, StringComparison.Ordinal));

            Assert(LineFor("Era1_DivZero").Contains(ExpectedB10DivWarn, StringComparison.Ordinal),
                $"BaseGlobalEraThreshold=50, TheoreticalTurnCount=0 must emit B10 div-by-zero warning:\n{panel}");
            Assert(LineFor("Era2_NegTurns").Contains(ExpectedB10DivWarn, StringComparison.Ordinal),
                $"BaseGlobalEraThreshold=40, TheoreticalTurnCount=-1 must emit B10 div-by-zero warning:\n{panel}");

            string zeroThr = LineFor("Era3_ZeroThr");
            Assert(!zeroThr.Contains(ExpectedB10DivWarn, StringComparison.Ordinal) &&
                   zeroThr.Contains(ExpectedB10SkipNote, StringComparison.Ordinal),
                $"BaseGlobalEraThreshold=0 must note native skip without B10 div-by-zero warning:\n{zeroThr}");

            string negThr = LineFor("Era4_NegThr");
            Assert(!negThr.Contains(ExpectedB10DivWarn, StringComparison.Ordinal) &&
                   negThr.Contains(ExpectedB10SkipNote, StringComparison.Ordinal),
                $"BaseGlobalEraThreshold=-5 must note native skip without B10 div-by-zero warning:\n{negThr}");

            string healthy = LineFor("Era5_Healthy");
            Assert(!healthy.Contains(ExpectedB10DivWarn, StringComparison.Ordinal) &&
                   !healthy.Contains(ExpectedB10SkipNote, StringComparison.Ordinal),
                $"Healthy era row must emit neither B10 warning nor skip note:\n{healthy}");

            string unknownTurns = LineFor("Era6_Unknown");
            Assert(!unknownTurns.Contains(ExpectedB10DivWarn, StringComparison.Ordinal) &&
                   !unknownTurns.Contains(ExpectedB10SkipNote, StringComparison.Ordinal),
                $"Null TheoreticalTurnCount must fail closed without emitting div-by-zero warning:\n{unknownTurns}");
        });

        run("MR23-Beta-2: MandatoryDecisionService warns on immediate EndGameStatus=2 when EraLimit.Trigger == FactionConfirmation", () =>
        {
            var view = BuildPendingCultureView(currentEra: 5, nextFaction: "Faction_Era6_Americans");
            view.Meta.EndGame = new EndGameStatusDto
            {
                Conditions = new List<EndGameConditionDto>
                {
                    new()
                    {
                        TypeName = "EraLimit",
                        IsEnabled = true,
                        IsHidden = false,
                        EraLimit = 6,
                        ParameterNotes = new List<string> { "Trigger=FactionConfirmation" }
                    }
                }
            };

            var item = MandatoryDecisionService.TryBuildCultureConfirmationItem(view);
            Assert(item != null &&
                   item.DetailedGatePrompt.Contains("EndGameStatus=2", StringComparison.Ordinal) &&
                   item.DetailedGatePrompt.Contains("SandboxState_GameOver", StringComparison.Ordinal) &&
                   item.DetailedGatePrompt.Contains("bypassing `LastTurn`", StringComparison.Ordinal) &&
                   item.DetailedGatePrompt.Contains("confirm_culture_change", StringComparison.Ordinal),
                $"Era 5->6 with EraLimit.Trigger=FactionConfirmation must warn of immediate EndGameStatus=2:\n{item?.DetailedGatePrompt}");

            // Mid-game transition (Era 3->4 while EraLimit=6) must NOT falsely claim game-over now.
            var midGame = BuildPendingCultureView(currentEra: 3, nextFaction: "Faction_Era4_OttomanEmpire");
            midGame.Meta.EndGame = view.Meta.EndGame;
            var midItem = MandatoryDecisionService.TryBuildCultureConfirmationItem(midGame);
            Assert(midItem != null && !midItem.DetailedGatePrompt.Contains("EndGameStatus=2", StringComparison.Ordinal),
                $"Era 3->4 below EraLimit=6 must not warn of immediate EndGameStatus=2:\n{midItem?.DetailedGatePrompt}");

            // Trigger=TurnEnd, disabled, hidden, or unknown enabled flag must stay clean (fail-closed).
            foreach (var cond in new[]
                     {
                         new EndGameConditionDto { TypeName = "EraLimit", IsEnabled = true, IsHidden = false, EraLimit = 6, ParameterNotes = new List<string> { "Trigger=TurnEnd" } },
                         new EndGameConditionDto { TypeName = "EraLimit", IsEnabled = false, IsHidden = false, EraLimit = 6, ParameterNotes = new List<string> { "Trigger=FactionConfirmation" } },
                         new EndGameConditionDto { TypeName = "EraLimit", IsEnabled = null, IsHidden = false, EraLimit = 6, ParameterNotes = new List<string> { "Trigger=FactionConfirmation" } },
                         new EndGameConditionDto { TypeName = "EraLimit", IsEnabled = true, IsHidden = true, EraLimit = 6, ParameterNotes = new List<string> { "Trigger=FactionConfirmation" } }
                     })
            {
                view.Meta.EndGame.Conditions = new List<EndGameConditionDto> { cond };
                var cleanItem = MandatoryDecisionService.TryBuildCultureConfirmationItem(view);
                Assert(cleanItem != null && !cleanItem.DetailedGatePrompt.Contains("EndGameStatus=2", StringComparison.Ordinal),
                    $"Inactive/TurnEnd/hidden EraLimit must not emit FactionConfirmation warning:\n{cleanItem?.DetailedGatePrompt}");
            }

            // Unknown EraLimit (null) emits qualified warning without fabricating Era 6.
            view.Meta.EndGame.Conditions = new List<EndGameConditionDto>
            {
                new() { TypeName = "EraLimit", IsEnabled = true, IsHidden = false, EraLimit = null, ParameterNotes = new List<string> { "Trigger=FactionConfirmation" } }
            };
            var qualItem = MandatoryDecisionService.TryBuildCultureConfirmationItem(view);
            Assert(qualItem != null &&
                   qualItem.DetailedGatePrompt.Contains("ending era unknown", StringComparison.Ordinal) &&
                   qualItem.DetailedGatePrompt.Contains("EndGameStatus=2", StringComparison.Ordinal) &&
                   !qualItem.DetailedGatePrompt.Contains("EraLimit=6", StringComparison.Ordinal),
                $"Null EraLimit must emit qualified warning without inventing Era 6:\n{qualItem?.DetailedGatePrompt}");
        });

        run("MR23-Beta-3: ActionAvailabilityEvaluator.IsActionableOsmosis accepts only TechnologyForSale and CivicsShakedown", () =>
        {
            static CulturalOsmosisDto MakeLegacy(string? type) => new()
            {
                InfluencerEmpireIndex = 2,
                TerritoryIndex = 9,
                OsmosisType = type,
                Details = "Item=Technology_Era3_01, Choice=, AcceptCost=120, DiscardCost=0"
            };

            static CulturalOsmosisDto MakeLive(string? type) => new()
            {
                Receiver = 1,
                InfluencerEmpireIndex = 2,
                PoolAllocationIndex = 3,
                PlayerEventId = "osmosis:mr23-test",
                OsmosisType = type,
                ItemName = type == "CivicsShakedown" ? "Civics_Army01" : "Technology_Era3_01",
                CivicChoiceName = type == "CivicsShakedown" ? "Civics_Army01_Choice01" : string.Empty,
                IsChoice = true,
                PurchaseOrderValid = true,
                DiscardOrderValid = true
            };

            foreach (string allowed in new[] { "TechnologyForSale", "CivicsShakedown" })
            {
                Assert(ActionAvailabilityEvaluator.IsActionableOsmosis(MakeLegacy(allowed), selfEmpireIndex: 1),
                    $"Legacy {allowed} must be actionable.");
                Assert(ActionAvailabilityEvaluator.IsActionableOsmosis(MakeLive(allowed), selfEmpireIndex: 1, current: true),
                    $"Live {allowed} must be actionable.");
            }

            foreach (string? rejected in new string?[] { "ScientificOsmosis", "Invalid", "None", "", null, "technologyforsale" })
            {
                Assert(!ActionAvailabilityEvaluator.IsActionableOsmosis(MakeLegacy(rejected), selfEmpireIndex: 1),
                    $"Legacy '{rejected ?? "<null>"}' must NOT be actionable.");
                Assert(!ActionAvailabilityEvaluator.IsActionableOsmosis(MakeLive(rejected), selfEmpireIndex: 1, current: true),
                    $"Live '{rejected ?? "<null>"}' must NOT be actionable.");
            }

            var view = BuildBaseView(seat: 1, turn: 160, frame: 600);
            var sci = MakeLive("ScientificOsmosis");
            view.CultureAndCivics.OsmosisListComplete = true;
            view.CultureAndCivics.ActiveOsmosisEvents = new List<CulturalOsmosisDto> { sci };
            Assert(!PlayerEventReadings.CanOsmosis(view, sci),
                "PlayerEventReadings.CanOsmosis must reject ScientificOsmosis.");
        });

        run("MR23-Beta-4: LiveEraReadout renders CultureLockLeakWarnings, EraLimit note, rounding note, and stays within file caps", () =>
        {
            var view = BuildBaseView(seat: 0, turn: 296, frame: 900);
            view.EraAndCulture.CurrentEraIndex = 5;
            view.EraAndCulture.CurrentFactionName = "Faction_Era5_Germany";
            view.EraAndCulture.IsNextEraUnlocked = true;
            view.EraAndCulture.EraStarsEarned = 7;
            view.EraAndCulture.EraStarsRequired = 7;
            view.EraAndCulture.CultureLockLeakWarnings = new List<string>();
            view.EraAndCulture.EraStars = new List<EraStarDto>
            {
                new()
                {
                    DefinitionName = "EraStar_Builder",
                    Orientation = "Builder",
                    UnlockedLevel = 1,
                    MaxLevel = 3,
                    CurrentScoreExact = 10m,
                    NextThresholdExact = 15m,
                    FameRewardKnown = true,
                    FameRewardExact = 126.5m,
                    CurrentRewardBeforeFameBonusExact = 110m
                }
            };

            Assert(LiveEraReadout.CultureLockWarnings(view) == string.Empty &&
                   LiveEraReadout.FormatCulturePanelWarnings(view) == string.Empty,
                "Empty CultureLockLeakWarnings and no FactionConfirmation trigger must produce clean output.");

            view.EraAndCulture.CultureLockLeakWarnings.Add("  ");
            Assert(LiveEraReadout.CultureLockWarnings(view) == string.Empty,
                "Whitespace-only CultureLockLeakWarnings entry must stay clean.");

            view.EraAndCulture.CultureLockLeakWarnings = new List<string> { "Faction_Era5_France" };
            view.Meta.EndGame = new EndGameStatusDto
            {
                Conditions = new List<EndGameConditionDto>
                {
                    new()
                    {
                        TypeName = "EraLimit",
                        IsEnabled = true,
                        IsHidden = false,
                        EraLimit = 6,
                        ParameterNotes = new List<string> { "Trigger=FactionConfirmation" }
                    }
                }
            };

            string lockText = LiveEraReadout.CultureLockWarnings(view);
            Assert(lockText.Contains("[B5]", StringComparison.Ordinal) &&
                   lockText.Contains("Faction_Era5_France", StringComparison.Ordinal) &&
                   lockText.Contains("IgnoreFactionStatus", StringComparison.Ordinal) &&
                   lockText.Contains("not normal `OrderChangeFaction`", StringComparison.Ordinal),
                $"CultureLockWarnings must reflect [ERRATA-1] accurately:\n{lockText}");

            string panel = EnginePanelInspector.InspectPanel(view, "cultures", null);
            Assert(panel.Contains("Faction_Era5_France", StringComparison.Ordinal) &&
                   panel.Contains("EndGameStatus=2", StringComparison.Ordinal) &&
                   panel.Contains("SandboxState_GameOver", StringComparison.Ordinal) &&
                   panel.Contains("Before Fame bonus: 110 Fame", StringComparison.Ordinal) &&
                   panel.Contains("without re-rounding", StringComparison.Ordinal),
                $"Cultures panel must render B5 warning, EraLimit FactionConfirmation note, and [ERRATA-3] rounding note:\n{panel}");

            // Guard watch-zone line counts and CRLF/LF hygiene across MR-23 Beta files.
            string repo = FindRepoRoot();
            var caps = new (string Rel, int MaxLines, bool RequireLf)[]
            {
                ("src/HumankindArena.CliHost/Panels/CurrentRulesPanel.Sections.cs", 940, true),
                ("src/HumankindArena.CliHost/MandatoryDecisionService.cs", 940, true),
                ("src/HumankindArena.CliHost/ActionAvailabilityHelpers.cs", 940, false),
                ("src/HumankindArena.CliHost/Panels/LiveEraReadout.cs", 200, true),
                ("src/HumankindArena.CliHost/Panels/ProgressionAndSocietyPanels.cs", 915, false)
            };
            foreach (var (rel, maxLines, requireLf) in caps)
            {
                byte[] bytes = File.ReadAllBytes(Path.Combine(repo, rel));
                bool hasCr = Array.IndexOf(bytes, (byte)'\r') >= 0;
                Assert(requireLf ? !hasCr : hasCr, $"{rel} line-ending style changed unexpectedly.");
                int lineCount = Encoding.UTF8.GetString(bytes).Replace("\r\n", "\n").TrimEnd('\n').Split('\n').Length;
                Assert(lineCount <= maxLines, $"{rel} has {lineCount} lines (limit <= {maxLines}).");
            }
        });
    }

    private static EmpireCompleteHumanView BuildPendingCultureView(int currentEra, string nextFaction)
    {
        var view = BuildBaseView(seat: 0, turn: 296, frame: 900);
        view.EraAndCulture.CurrentEraIndex = currentEra;
        view.EraAndCulture.CurrentFactionName = "Faction_Era5_Germany";
        view.EraAndCulture.IsNextEraUnlocked = true;
        view.EraAndCulture.HasChosenNextFaction = true;
        view.EraAndCulture.NextFactionName = nextFaction;
        view.EraAndCulture.IsNextFactionConfirmed = false;
        view.EraAndCulture.NextFactionChoice = new NextFactionChoiceDto
        {
            IsChosen = true,
            NextFactionName = nextFaction,
            NextFactionDisplayName = nextFaction,
            IsConfirmed = false,
            CanConfirm = true,
            CanCancel = true
        };
        return view;
    }

    private static EmpireCompleteHumanView BuildBaseView(int seat, int turn, int frame) => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            EmpireIndex = seat,
            Turn = turn,
            SandboxFrame = frame,
            GameId = "mr23-beta",
            LoadId = "mr23-load",
            BridgeVersion = "0.6.20",
            IsAlive = true,
            WorldWidth = 20,
            WorldHeight = 10,
            KnownFameStandings = new List<FameStandingDto>
            {
                new() { EmpireIndex = 0, IsSelf = seat == 0, IsAlive = true },
                new() { EmpireIndex = 1, IsSelf = seat == 1, IsAlive = true },
                new() { EmpireIndex = 2, IsAlive = true }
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

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "src", "HumankindArena.CliHost", "Panels", "LiveEraReadout.cs")))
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
