using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MR-22 Beta verification suite:
/// - CongressPanel documents diplomacy(action="DeclareInternationalCrisis") and warns against
///   congress_action(start_crisis_vote) (debug-overlay-only in native game).
/// - Diplomat cooldown readouts (ConsulatePanel.DiplomaticZones and CurrentRulesPanel rules:live)
///   explicitly note DemilitarizeTerritoryCooldown ticks in BeginTurnPass_DemilitarizedTerritoryUpdate
///   (NOT end-of-turn TurnEnd_CollectAffinityGauges).
/// - Osmosis &amp; Religion panels clarify OrderPurchaseCulturalOsmosisEvent applies strictly to
///   {3=TechnologyForSale, 5=CivicsShakedown} (not 2=ScientificOsmosis) and CanChangeReligion gates
///   reference EmpireMiscFlags (HasUnlockedReligion=1024, IsAtheist=16384, IsSecular=32768) + not vassal
///   (distinct from ReligionFailureFlags).
/// </summary>
public static class MR22CongressAffinityAndOsmosisPanelsTests
{
    private const string ExpectedCrisisNote =
        "diplomacy(action=\"DeclareInternationalCrisis\")";
    private const string ExpectedCrisisWarn =
        "congress_action(start_crisis_vote)";
    private const string ExpectedDemilitTick =
        "BeginTurnPass_DemilitarizedTerritoryUpdate";
    private const string ExpectedDemilitNot =
        "TurnEnd_CollectAffinityGauges";
    private const string ExpectedOsmosisTypes =
        "{3=TechnologyForSale, 5=CivicsShakedown}";
    private const string ExpectedOsmosisExcluded =
        "2=ScientificOsmosis";
    private const string ExpectedMiscFlags =
        "EmpireMiscFlags";

    public static void Register(Action<string, Action> run)
    {
        run("MR22-Beta-1: CongressPanel documents DeclareInternationalCrisis and warns against start_crisis_vote", () =>
        {
            var view = BuildBaseView(seat: 1, turn: 210, frame: 750);
            view.Diplomacy.ExpansionActive = true;
            view.Diplomacy.InternationalCongress = new InternationalVoteStateDto
            {
                SnapshotKnown = true,
                ViewerEmpireIndex = 1,
                IsCivicVoteUnlocked = true,
                IsCrisisVoteUnlocked = true,
                IsIdeologicalConsensusUnlocked = false,
                ActiveCrisisVotesCount = 1,
                ActiveCrisisVotes = new List<InternationalCrisisVoteDto>
                {
                    new()
                    {
                        State = "Active",
                        DeclaratorEmpireIndex = 1,
                        TargetedEmpireIndex = 2,
                        TurnBegin = 209,
                        TurnEnd = 214,
                        MyBallotKnown = true,
                        MySidedEmpireIndex = 1
                    }
                },
                Options = new List<CongressOptionDto>
                {
                    new() { ViewerEmpireIndex = 1, Action = "start_crisis_vote", Definition = "Crisis_Debug" }
                }
            };

            string panel = LateSocietyEconomyPanels.FormatInternationalCongressPanel(view);
            Assert(panel.Contains(ExpectedCrisisNote, StringComparison.Ordinal) &&
                   panel.Contains(ExpectedCrisisWarn, StringComparison.Ordinal) &&
                   panel.Contains("debug-overlay-only", StringComparison.Ordinal) &&
                   !panel.Contains("op=start_crisis_vote", StringComparison.Ordinal) &&
                   !panel.Contains("Empire #0", StringComparison.Ordinal),
                $"CongressPanel must document DeclareInternationalCrisis and warn against start_crisis_vote without exposing it as an op:\n{panel}");

            // Also present when no active crisis vote exists yet (so agents know how to start one).
            view.Diplomacy.InternationalCongress.ActiveCrisisVotes.Clear();
            view.Diplomacy.InternationalCongress.ActiveCrisisVotesCount = 0;
            string idlePanel = LateSocietyEconomyPanels.FormatInternationalCongressPanel(view);
            Assert(idlePanel.Contains(ExpectedCrisisNote, StringComparison.Ordinal) &&
                   idlePanel.Contains(ExpectedCrisisWarn, StringComparison.Ordinal),
                $"CongressPanel without active crisis votes must still emit crisis routing note:\n{idlePanel}");
        });

        run("MR22-Beta-2: Diplomat cooldown readouts note BeginTurnPass_DemilitarizedTerritoryUpdate and preserve seat/null guards", () =>
        {
            var view = BuildBaseView(seat: 1, turn: 127, frame: 500);
            view.Diplomacy.ExpansionActive = true;
            view.Map.HexTilesIncluded = true;
            view.Map.ExploredHexTiles = new List<HexTileCompleteState>
            {
                new() { TileIndex = 2, Column = 2, Row = 0, TerritoryIndex = 9, VisibilityState = "LiveVisible" }
            };
            view.Map.ExploredTerritories = new List<TerritoryCompleteState>
            {
                new() { TerritoryIndex = 9, OwnerEmpireIndex = 2, AdminCenterTileIndex = 2 }
            };
            view.Diplomacy.Demilitarization = new DemilitarizationState
            {
                Viewer = 1,
                Turn = 127,
                Duration = 6,
                Cooldown = 3,
                Flags = "ActionNotReady",
                Eligible = new List<int> { 9 }
            };

            string dipPanel = EnginePanelInspector.InspectPanel(view, "diplomacy", null);
            Assert(dipPanel.Contains("DemilitarizeTerritoryCooldown", StringComparison.Ordinal) &&
                   dipPanel.Contains(ExpectedDemilitTick, StringComparison.Ordinal) &&
                   dipPanel.Contains(ExpectedDemilitNot, StringComparison.Ordinal) &&
                   dipPanel.Contains("cooldown 3", StringComparison.Ordinal),
                $"DiplomaticZones must note BeginTurnPass_DemilitarizedTerritoryUpdate timing:\n{dipPanel}");

            // Seat mismatch fails closed (never emits note for wrong viewer).
            view.Diplomacy.Demilitarization.Viewer = 2;
            string wrongSeatPanel = EnginePanelInspector.InspectPanel(view, "diplomacy", null);
            Assert(!wrongSeatPanel.Contains(ExpectedDemilitTick, StringComparison.Ordinal),
                $"Wrong-seat Demilitarization state must fail closed:\n{wrongSeatPanel}");

            // rules:live annotates DemilitarizeTerritoryCooldown while preserving unrelated keys & null->unknown.
            var live = new EmpireLiveRulesDto
            {
                GameId = view.Meta.GameId,
                LoadId = view.Meta.LoadId,
                Turn = view.Meta.Turn,
                EmpireIndex = view.Meta.EmpireIndex,
                SandboxFrame = view.Meta.SandboxFrame,
                ExtendedRules = new EmpireExtendedLiveRulesDto
                {
                    LiveCooldowns = new Dictionary<string, int?>
                    {
                        ["DemilitarizeTerritoryCooldown"] = 2,
                        ["CultureAffinityCooldown"] = 0,
                        ["TurnWhenLastCapitalChanged"] = null
                    }
                }
            };
            string rulesLive = CurrentRulesPanel.Format(view, null, live, "live").Replace("\r\n", "\n");
            Assert(rulesLive.Contains($"DemilitarizeTerritoryCooldown: 2 (ticks in `{ExpectedDemilitTick}`, NOT end-of-turn `{ExpectedDemilitNot}`)", StringComparison.Ordinal) &&
                   rulesLive.Contains("CultureAffinityCooldown: 0\n", StringComparison.Ordinal) &&
                   rulesLive.Contains("TurnWhenLastCapitalChanged: unknown", StringComparison.Ordinal),
                $"rules:live must annotate DemilitarizeTerritoryCooldown without altering other cooldowns:\n{rulesLive}");

            // Null DemilitarizeTerritoryCooldown stays unknown while keeping the tick-pass note.
            live.ExtendedRules.LiveCooldowns["DemilitarizeTerritoryCooldown"] = null;
            string rulesNull = CurrentRulesPanel.Format(view, null, live, "live");
            Assert(rulesNull.Contains($"DemilitarizeTerritoryCooldown: unknown (ticks in `{ExpectedDemilitTick}`", StringComparison.Ordinal),
                $"Null DemilitarizeTerritoryCooldown must preserve unknown semantics:\n{rulesNull}");
        });

        run("MR22-Beta-3: Osmosis and Religion panels clarify {3=TechnologyForSale, 5=CivicsShakedown} and EmpireMiscFlags (1024/16384/32768)", () =>
        {
            var view = BuildBaseView(seat: 1, turn: 150, frame: 600);
            view.EraAndCulture.CurrentEraIndex = 2;
            view.EraAndCulture.CurrentFactionName = "Faction_Era2_Romans";
            view.EraAndCulture.AffinityOrientation = "Expansionist";
            view.CultureAndCivics.OsmosisListComplete = true;
            view.CultureAndCivics.ActiveOsmosisEvents = new List<CulturalOsmosisDto>
            {
                new()
                {
                    PlayerEventId = "osm-sci-1",
                    Receiver = 1,
                    InfluencerEmpireIndex = 2,
                    TerritoryIndex = 9,
                    OsmosisType = "ScientificOsmosis",
                    ItemName = "Tech_Era2_Feudalism",
                    IsChoice = false
                }
            };

            string culturesPanel = EnginePanelInspector.InspectPanel(view, "cultures", null);
            Assert(culturesPanel.Contains("OrderPurchaseCulturalOsmosisEvent", StringComparison.Ordinal) &&
                   culturesPanel.Contains(ExpectedOsmosisTypes, StringComparison.Ordinal) &&
                   culturesPanel.Contains(ExpectedOsmosisExcluded, StringComparison.Ordinal),
                $"Cultures panel Active Cultural Osmosis section must clarify purchase scope:\n{culturesPanel}");

            string eventsPanel = EnginePanelInspector.InspectPanel(view, "events", null);
            Assert(eventsPanel.Contains("OrderPurchaseCulturalOsmosisEvent", StringComparison.Ordinal) &&
                   eventsPanel.Contains(ExpectedOsmosisTypes, StringComparison.Ordinal) &&
                   eventsPanel.Contains(ExpectedOsmosisExcluded, StringComparison.Ordinal),
                $"Events panel with active osmosis event must clarify purchase scope:\n{eventsPanel}");

            string previewText = NativeEmpirePreviewPanels.Format(view, new NativeEmpireQueryResponse
            {
                Succeeded = true,
                SandboxFrame = 600,
                Selection = new NativeEmpireQueryRequest
                {
                    Viewer = 1, GameId = view.Meta.GameId, LoadId = view.Meta.LoadId, Turn = 150,
                    Kind = EmpirePreviewChecks.CulturalOsmosisKind
                },
                CulturalOsmosis = new CulturalOsmosisPreviewDto
                {
                    OsmosisEventId = "osm-sale-1",
                    EventType = "TechnologyForSale",
                    ItemName = "Tech_Era2_Feudalism",
                    TechnologyName = "Tech_Era2_Feudalism"
                }
            });
            Assert(previewText.Contains("OrderPurchaseCulturalOsmosisEvent", StringComparison.Ordinal) &&
                   previewText.Contains(ExpectedOsmosisTypes, StringComparison.Ordinal) &&
                   previewText.Contains(ExpectedOsmosisExcluded, StringComparison.Ordinal),
                $"NativeEmpirePreviewPanels osmosis preview must clarify purchase scope:\n{previewText}");

            var osmosisEntry = EmpireNativeBreakdownPanels.AuditedNativeRequests
                .FirstOrDefault(e => e.NativeRequestType == "RequestCulturalOsmosisSaleItem");
            Assert(osmosisEntry != null &&
                   osmosisEntry.ScopeRule.Contains(ExpectedOsmosisTypes, StringComparison.Ordinal) &&
                   osmosisEntry.ScopeRule.Contains(ExpectedOsmosisExcluded, StringComparison.Ordinal),
                "AuditedNativeRequests entry for RequestCulturalOsmosisSaleItem must clarify sale-only scope.");

            // Without osmosis events, Events panel must omit the osmosis routing clutter.
            view.CultureAndCivics.ActiveOsmosisEvents.Clear();
            string emptyEvents = EnginePanelInspector.InspectPanel(view, "events", null);
            Assert(!emptyEvents.Contains("OrderPurchaseCulturalOsmosisEvent", StringComparison.Ordinal),
                $"Events panel without osmosis events should omit osmosis routing note:\n{emptyEvents}");

            // Religion panel documents CanChangeReligion gates via EmpireMiscFlags (1024/16384/32768) + not vassal.
            view.Religion.StateReligionIndex = 1;
            view.Religion.IsAtheist = true;
            string religionPanel = EnginePanelInspector.InspectPanel(view, "religion", null);
            Assert(religionPanel.Contains("CanChangeReligion", StringComparison.Ordinal) &&
                   religionPanel.Contains(ExpectedMiscFlags, StringComparison.Ordinal) &&
                   religionPanel.Contains("HasUnlockedReligion=1024", StringComparison.Ordinal) &&
                   religionPanel.Contains("IsAtheist=16384", StringComparison.Ordinal) &&
                   religionPanel.Contains("IsSecular=32768", StringComparison.Ordinal) &&
                   religionPanel.Contains("not vassal", StringComparison.Ordinal) &&
                   religionPanel.Contains("ReligionFailureFlags", StringComparison.Ordinal) &&
                   !religionPanel.Contains("Civics_Religion06", StringComparison.Ordinal),
                $"Religion panel must document EmpireMiscFlags (1024/16384/32768) + not vassal without fabricating Civics_Religion06:\n{religionPanel}");

            // Guard file line caps and line-ending hygiene.
            string repo = FindRepoRoot();
            var caps = new (string Rel, int MaxLines, bool RequireLf)[]
            {
                ("src/HumankindArena.CliHost/Panels/CongressPanel.cs", 980, true),
                ("src/HumankindArena.CliHost/Panels/ConsulatePanel.cs", 980, true),
                ("src/HumankindArena.CliHost/Panels/CurrentRulesPanel.cs", 900, true),
                ("src/HumankindArena.CliHost/Panels/NativeEmpirePreviewPanels.cs", 980, true),
                ("src/HumankindArena.CliHost/Panels/PlayerEventChoices.cs", 980, true),
                ("src/HumankindArena.CliHost/Panels/EmpireNativeBreakdownPanels.cs", 800, true),
                ("src/HumankindArena.CliHost/Panels/ProgressionAndSocietyPanels.cs", 980, false),
                ("src/HumankindArena.CliHost/Panels/ReligionAndCivicsPanels.cs", 980, false)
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

    private static EmpireCompleteHumanView BuildBaseView(int seat, int turn, int frame) => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            EmpireIndex = seat,
            Turn = turn,
            SandboxFrame = frame,
            GameId = "mr22-beta",
            LoadId = "mr22-load",
            BridgeVersion = "0.6.20",
            IsAlive = true,
            WorldWidth = 20,
            WorldHeight = 10,
            KnownFameStandings = new List<FameStandingDto>
            {
                new() { EmpireIndex = 1, IsSelf = true, IsAlive = true },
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
            if (File.Exists(Path.Combine(dir.FullName, "src", "HumankindArena.CliHost", "Panels", "CongressPanel.cs")))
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
