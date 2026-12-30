using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MR-09 Beta verification suite:
/// - Tactical combat explainability in BattleTurnPanel and NativeCombatPreviewPanels
///   (severe disadvantage tail, simultaneous damage-before-death, 4-part ranged retaliation,
///   axial step-2 backstab, DetectionMap vs VisibilityMap for Stealth (27), Ambush=3 / arena round cap,
///   and graceful omission of optional BattleTileTerrainHints / BattleArenaConfigKind).
/// - MR08 P2-5 UX polish: MilitaryNativeBreakdownPanel Air & Missile legend, ResearchTreePanel
///   non-self-referential offline footer, DiplomacyPanel offline warscore hint, and
///   MilitaryAndCombatToolDefs battle_command(action="ai") wording + schema diet caps.
/// </summary>
public static class MR09TacticalPanelsAndExplainabilityTests
{
    public static void Register(Action<string, Action> run)
    {
        run("MR09-Explain-1: Severe disadvantage tail formula, round-cap modes, and optional Alpha properties fail closed cleanly", () =>
        {
            Assert(EnginePanelInspector.FormatSevereDisadvantageTailNote(null).Length == 0,
                "Null atk-def must produce empty tail note.");
            Assert(EnginePanelInspector.FormatSevereDisadvantageTailNote(-4m).Length == 0,
                "atk-def == -4 must not trigger disadvantage tail note.");

            string minus5 = EnginePanelInspector.FormatSevereDisadvantageTailNote(-5m);
            Assert(minus5.Contains("ceil((atk-def)/10)", StringComparison.Ordinal) &&
                   minus5.Contains("Min=0, Max=Max(25 + ceil((atk-def)/10)*5, 5)", StringComparison.Ordinal) &&
                   minus5.Contains("5-25", StringComparison.Ordinal),
                $"atk-def == -5 should explain -4 floor clamp before <= -10 tail: '{minus5}'");

            // Exact IL semantics (09b_battle_arena_ability.il.txt:281): FixedPoint.Ceiling(-15 / 10) == -1 -> 25 - 5 == 20.
            string minus15 = EnginePanelInspector.FormatSevereDisadvantageTailNote(-15m);
            Assert(minus15.Contains("steps=-1", StringComparison.Ordinal) &&
                   minus15.Contains("= 20.", StringComparison.Ordinal) &&
                   minus15.Contains("Min=0, Max=Max(25 + ceil((atk-def)/10)*5, 5)", StringComparison.Ordinal),
                $"atk-def == -15 must match FixedPoint.Ceiling (-1 step, Max=20): '{minus15}'");

            string minus20 = EnginePanelInspector.FormatSevereDisadvantageTailNote(-20m);
            Assert(minus20.Contains("steps=-2", StringComparison.Ordinal) &&
                   minus20.Contains("= 15.", StringComparison.Ordinal),
                $"atk-def == -20 must yield steps=-2, Max=15: '{minus20}'");

            string minus50 = EnginePanelInspector.FormatSevereDisadvantageTailNote(-50m);
            Assert(minus50.Contains("steps=-5", StringComparison.Ordinal) &&
                   minus50.Contains("= 5.", StringComparison.Ordinal),
                $"atk-def == -50 must clamp Max at floor 5: '{minus50}'");

            var ambushBattle = new BattleCompleteState { BattleGuid = 7001UL, IsAmbush = true, MaximumRoundCount = 3 };
            string ambushNote = EnginePanelInspector.FormatBattleRoundCapNote(ambushBattle);
            Assert(ambushNote.Contains("Ambush=3", StringComparison.Ordinal) &&
                   ambushNote.Contains("max=3", StringComparison.Ordinal),
                $"Ambush battle note must state Ambush=3: '{ambushNote}'");

            var reportAmbush = new BattleCompleteState
            {
                BattleGuid = 7002UL,
                IsAmbush = null,
                Report = new BattleReportDto { Available = true, IsAmbush = true },
                MaximumRoundCount = 3
            };
            Assert(EnginePanelInspector.FormatBattleRoundCapNote(reportAmbush).Contains("Ambush=3", StringComparison.Ordinal),
                "Report.IsAmbush=true must select Ambush=3 round-cap mode.");

            var normalBattle = new BattleCompleteState { BattleGuid = 7003UL, IsAmbush = false, MaximumRoundCount = 12 };
            string normalNote = EnginePanelInspector.FormatBattleRoundCapNote(normalBattle);
            Assert(normalNote.Contains("Ground/NavalLowRange/NavalHighRange", StringComparison.Ordinal) &&
                   normalNote.Contains("config.GetValueFor(Max(2, unitCount)) * 3", StringComparison.Ordinal) &&
                   normalNote.Contains("max=12", StringComparison.Ordinal),
                $"Normal battle note must explain round-cap formula: '{normalNote}'");

            // Populated Alpha VisibleTileTerrainTags + BattleArenaConfigKind render cleanly.
            var taggedBattle = new BattleCompleteState
            {
                BattleGuid = 7004UL,
                IsAmbush = false,
                BattleArenaConfigKind = "Ground",
                MaximumRoundCount = 12,
                VisibleTileTerrainTags = new List<BattleTileTerrainTagDto>
                {
                    new() { TileIndex = 101, RawTileTypeFlags = 1, Tags = new List<string> { "Regular" } },
                    new() { TileIndex = 102, RawTileTypeFlags = 6, Tags = new List<string> { "River", "Forest" } }
                }
            };
            string taggedHints = EnginePanelInspector.FormatOptionalBattleTileTerrainHints(taggedBattle);
            Assert(EnginePanelInspector.ReadOptionalBattleArenaConfigKind(taggedBattle) == "Ground" &&
                   taggedHints.StartsWith("Arena terrain hints: 2 visible tiles", StringComparison.Ordinal) &&
                   taggedHints.Contains("Forest=1", StringComparison.Ordinal) &&
                   taggedHints.Contains("River=1", StringComparison.Ordinal) &&
                   taggedHints.Contains("Regular=1", StringComparison.Ordinal) &&
                   taggedHints.Contains("tile=102:River+Forest", StringComparison.Ordinal),
                $"Populated VisibleTileTerrainTags failed to render: '{taggedHints}'");

            // Optional Alpha properties (when absent or null) omit cleanly with zero exception.
            string hints = EnginePanelInspector.FormatOptionalBattleTileTerrainHints(normalBattle);
            Assert(hints.Length == 0 || hints.StartsWith("Arena terrain hints:", StringComparison.Ordinal),
                $"Optional BattleTileTerrainHints must omit cleanly or use expected prefix: '{hints}'");
            string? cfgKind = EnginePanelInspector.ReadOptionalBattleArenaConfigKind(normalBattle);
            Assert(cfgKind == null || cfgKind.Length > 0,
                "Optional BattleArenaConfigKind must return null or non-empty trimmed string.");
            Assert(EnginePanelInspector.FormatOptionalBattleTileTerrainHints(null).Length == 0 &&
                   EnginePanelInspector.ReadOptionalBattleArenaConfigKind(null) == null,
                "Null battle must fail closed cleanly.");
        });

        run("MR09-Explain-2: BattleTurnPanel renders tactical explainability on main view and round-cap on :terrain without breaking :targets or negative contracts", () =>
        {
            var view = BuildBaseView(seat: 0, width: 40, height: 30);
            var battle = new BattleCompleteState
            {
                BattleGuid = 81001UL,
                BattleType = "Field",
                BattleState = "ContenderRound",
                IsAmbush = true,
                CurrentRound = 1,
                MaximumRoundCount = 3,
                AttackerEmpireIndex = 0,
                DefenderEmpireIndex = 1,
                BattleTileIndex = 10 * 40 + 12,
                BattleColumn = 12,
                BattleRow = 10,
                ViewerTurn = new BattleViewerTurnDto
                {
                    EmpireIndex = 0,
                    BattleState = "ContenderRound",
                    PlayerControlEnabled = true,
                    OwnContenderVerified = true,
                    OwnGroupRole = "Attacker",
                    VisibleArenaTiles = new List<int> { 10 * 40 + 12 }
                },
                Report = new BattleReportDto
                {
                    Available = true,
                    RoundCount = 1,
                    IsAmbush = true,
                    Units = new List<BattleReportUnitDto>()
                }
            };
            view.Military.ActiveBattles.Add(battle);

            string mainPanel = EnginePanelInspector.InspectPanel(view, "military", "battle:81001");
            Assert(mainPanel.Contains("Ambush=3", StringComparison.Ordinal) &&
                   mainPanel.Contains("SetIsInvincible", StringComparison.Ordinal) &&
                   mainPanel.Contains("simultaneous damage-before-death", StringComparison.Ordinal) &&
                   mainPanel.Contains("Min=0, Max=Max(25 + ceil((atk-def)/10)*5, 5)", StringComparison.Ordinal) &&
                   mainPanel.Contains("ranged retaliation requires (1) ranged unit, (2) SpawnType==Maritime(1) or IsEmbarked on both sides (Ship x Ship/Embarked = true, Embarked x Embarked = true, Land x Land = false, Ship x Land = false, Embarked x Land = false), (3) detected & alive, (4) zero attack/ranged failure flags", StringComparison.Ordinal) &&
                   !mainPanel.Contains("same Land/Embarked domain", StringComparison.Ordinal) &&
                   !mainPanel.Contains("SpawnType==Land(1)", StringComparison.Ordinal) &&
                   mainPanel.Contains("axial opposite-side step 2 + elevation check", StringComparison.Ordinal) &&
                   mainPanel.Contains("Stealth (27)", StringComparison.Ordinal) &&
                   mainPanel.Contains("DetectionMap", StringComparison.Ordinal) &&
                   mainPanel.Contains("VisibilityMap", StringComparison.Ordinal),
                $"Main BattleTurnPanel missing explainability annotations:\n{mainPanel}");
            Assert(!mainPanel.Contains(" Ranged", StringComparison.Ordinal) &&
                   !mainPanel.Contains("Round=0", StringComparison.Ordinal),
                $"BattleTurnPanel must preserve DeepR8B-1 negative string contracts:\n{mainPanel}");

            string terrainPanel = EnginePanelInspector.InspectPanel(view, "military", "battle:81001:terrain");
            Assert(terrainPanel.Contains("Round-cap mode: Ambush=3", StringComparison.Ordinal),
                $"Terrain panel must include round-cap mode:\n{terrainPanel}");

            // Siege :targets must remain compact (< 500 chars) and omit the full tactical rules block.
            var siegeView = BuildBaseView(seat: 0, width: 40, height: 30);
            siegeView.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 81002UL,
                BattleType = "Siege",
                BattleState = "Siege",
                CurrentRound = null,
                MaximumRoundCount = 18,
                AttackerEmpireIndex = 0,
                DefenderEmpireIndex = 1,
                ViewerTurn = new BattleViewerTurnDto { EmpireIndex = 0, BattleState = "Siege", OwnContenderVerified = true }
            });
            siegeView.Military.ActiveSieges.Add(new SiegeSummaryDto
            {
                BattleGuid = 81002UL,
                SettlementGuid = 500UL,
                SettlementName = "TestCity",
                BesiegerEmpireIndex = 0,
                DefenderEmpireIndex = 1,
                ViewerRole = "Besieger",
                SiegeState = "WaitTurn",
                IsVisibleToViewer = true
            });
            string siegeTargets = EnginePanelInspector.InspectPanel(siegeView, "military", "battle:81002:targets");
            Assert(siegeTargets.Length < 500 && !siegeTargets.Contains("SetIsInvincible", StringComparison.Ordinal),
                $"Siege :targets must remain compact (<500 chars, got {siegeTargets.Length}):\n{siegeTargets}");
        });

        run("MR09-Explain-3: NativeCombatPreviewPanels InstantBattle explains simultaneous resolution, 4-part ranged retaliation, disadvantage gap, and enforces participant isolation", () =>
        {
            var view = BuildBaseView(seat: 0, width: 40, height: 30);
            view.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 82001UL,
                BattleType = "Ambush",
                BattleState = "Confirmation",
                IsAmbush = true,
                MaximumRoundCount = 3,
                AttackerEmpireIndex = 0,
                DefenderEmpireIndex = 1
            });

            var resp = new NativeCombatQueryResponse
            {
                Selection = new NativeCombatQueryRequest { Kind = CombatPreviewChecks.InstantBattleKind },
                SandboxFrame = 42,
                Succeeded = true,
                RequestStatus = "Completed",
                InstantBattle = new InstantBattlePreviewDto
                {
                    BattleGuid = 82001UL,
                    BattleType = "PlannedAssault",
                    RequestSuccess = true,
                    Winner = "Attacker",
                    TotalFortificationDamageExact = 5m,
                    AttackerUnits = new List<UnitSimplifiedPreviewDto>
                    {
                        new() { UnitGuid = 111UL, CombatStrengthExact = 34.25m, IsRanged = false, CanRetaliate = true }
                    },
                    DefenderUnits = new List<UnitSimplifiedPreviewDto>
                    {
                        new() { UnitGuid = null, CombatStrengthExact = 20m, IsRanged = true, CanRetaliate = false }
                    }
                }
            };

            string formatted = NativeCombatPreviewPanels.Format(view, resp);
            Assert(formatted.Contains("Ambush=3", StringComparison.Ordinal) &&
                   formatted.Contains("simultaneous damage-before-death", StringComparison.Ordinal) &&
                   formatted.Contains("SetIsInvincible", StringComparison.Ordinal) &&
                   formatted.Contains("CanRetaliate=false reported on a ranged unit", StringComparison.Ordinal) &&
                   formatted.Contains("SpawnType==Maritime(1) or IsEmbarked on both sides (Ship x Ship/Embarked = true, Land x Land = false, Ship x Land = false)", StringComparison.Ordinal) &&
                   !formatted.Contains("same Land/Embarked domain", StringComparison.Ordinal) &&
                   !formatted.Contains("SpawnType==Land(1)", StringComparison.Ordinal) &&
                   formatted.Contains("detected & alive", StringComparison.Ordinal) &&
                   formatted.Contains("zero attack/ranged failure flags", StringComparison.Ordinal) &&
                   formatted.Contains("axial opposite-side step 2 + elevation check", StringComparison.Ordinal) &&
                   formatted.Contains("DetectionMap", StringComparison.Ordinal) &&
                   formatted.Contains("atk-def=-14.25", StringComparison.Ordinal) &&
                   formatted.Contains("= 20.", StringComparison.Ordinal),
                $"InstantBattle preview missing tactical explainability:\n{formatted}");

            // Third-party viewer must NOT pull private ambush metadata from an unrelated ActiveBattles entry.
            var outsiderView = BuildBaseView(seat: 2, width: 40, height: 30);
            outsiderView.Military.ActiveBattles.Add(view.Military.ActiveBattles[0]);
            string outsiderFormatted = NativeCombatPreviewPanels.Format(outsiderView, resp);
            Assert(!outsiderFormatted.Contains("Ambush=3", StringComparison.Ordinal),
                $"Non-participant viewer must not see matched battle Ambush round-cap note:\n{outsiderFormatted}");
        });

        run("MR09-P2-5-AirLegend: MilitaryNativeBreakdownPanel clarifies [active]/[inactive] legend covers both Air & Missile slots", () =>
        {
            var inlineView = BuildAirLegendView(cityCount: 2);
            string inlineAir = EnginePanelInspector.InspectPanel(inlineView, "military", "air");
            Assert(inlineAir.Contains("[active]=selected spawn slot, [inactive]=built secondary slot (both Air & Missile slots)", StringComparison.Ordinal),
                $"Inline military:air legend must cover both Air & Missile slots:\n{inlineAir}");

            var hoistedView = BuildAirLegendView(cityCount: 4);
            string hoistedAir = EnginePanelInspector.InspectPanel(hoistedView, "military", "air");
            Assert(hoistedAir.Contains("[active]=selected spawn slot, [inactive]=built secondary slot (both Air & Missile slots)", StringComparison.Ordinal),
                $"Hoisted military:air legend must cover both Air & Missile slots:\n{hoistedAir}");
        });

        run("MR09-P2-5-ResearchFooter: ResearchTreePanel offline footer is non-self-referential and distinguishes summary vs tech-tree.json sidecar", () =>
        {
            var emptyView = BuildBaseView(seat: 0, width: 40, height: 30);
            emptyView.Technology = new TechnologyCompleteState { AvailableCount = null, AllTechnologies = new List<TechnologyNodeDto>() };
            string emptyOffline = EnginePanelInspector.FormatOfflineTechTreeFallback(emptyView);
            Assert(emptyOffline.Contains("[offline view.Research summary; live /tech-tree unavailable]", StringComparison.Ordinal) &&
                   emptyOffline.Contains("[offline view.Research summary]", StringComparison.Ordinal) &&
                   emptyOffline.Contains("[offline sidecar: tech-tree.json]", StringComparison.Ordinal) &&
                   !emptyOffline.Contains("targetId=\"tree\"", StringComparison.Ordinal),
                $"Empty offline research:tree footer must distinguish summary vs sidecar without self-reference:\n{emptyOffline}");

            var popView = BuildBaseView(seat: 0, width: 40, height: 30);
            popView.Technology = new TechnologyCompleteState
            {
                CompletedCount = 1,
                AvailableCount = 1,
                AllTechnologies = new List<TechnologyNodeDto>
                {
                    new() { DefinitionName = "Technology_Era1_Carpentry", EraIndex = 1, State = "Completed" },
                    new() { DefinitionName = "Technology_Era1_Writing", EraIndex = 1, State = "Available" }
                }
            };
            string popOffline = EnginePanelInspector.FormatOfflineTechTreeFallback(popView);
            Assert(popOffline.Contains("[offline view.Research summary]", StringComparison.Ordinal) &&
                   popOffline.Contains("[offline sidecar: tech-tree.json]", StringComparison.Ordinal) &&
                   !popOffline.Contains("targetId=\"tree\"", StringComparison.Ordinal),
                $"Populated offline research:tree footer must distinguish summary vs sidecar without self-reference:\n{popOffline}");
        });

        run("MR09-P2-5-DiplomacyWarScore: DiplomacyPanel.Compact emits live-only warscore endpoint hint strictly for direct wars", () =>
        {
            var view = BuildBaseView(seat: 1, width: 40, height: 30);
            view.Meta.NumberOfMajorEmpires = 3;
            view.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = 1, IsSelf = true, IsAlive = true });
            view.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = 2, IsSelf = false, IsAlive = true });

            var directWar = new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 2,
                OtherEmpireName = "Peer2",
                OtherIsAlive = true,
                IsAtWar = true,
                DiplomaticState = "War",
                WarScoreStatus = "Direct",
                ExternalTrade = new TradePartnerStateDto { RoadStatus = "Suspended", Offers = new List<TradedResourceOfferDto>() }
            };
            view.Diplomacy.MajorRelations.Add(directWar);

            string hint = EnginePanelInspector.FormatOfflineWarScoreDetailHint(1, directWar);
            Assert(hint.Contains("POST /api/v1/empires/1/diplomacy-details", StringComparison.Ordinal) &&
                   hint.Contains("Kind=\"warscore\"", StringComparison.Ordinal) &&
                   hint.Contains("live-only", StringComparison.Ordinal),
                $"Direct war hint malformed: '{hint}'");

            Assert(EnginePanelInspector.FormatOfflineWarScoreDetailHint(-1, directWar).Length == 0 &&
                   EnginePanelInspector.FormatOfflineWarScoreDetailHint(1, null).Length == 0 &&
                   EnginePanelInspector.FormatOfflineWarScoreDetailHint(1, new MajorDiplomaticRelationDto { OtherEmpireIndex = 2, IsAtWar = false, DiplomaticState = "Peace", WarScoreStatus = "Unavailable" }).Length == 0 &&
                   EnginePanelInspector.FormatOfflineWarScoreDetailHint(1, new MajorDiplomaticRelationDto { OtherEmpireIndex = 2, IsAtWar = true, DiplomaticState = "War", WarScoreStatus = "Linked" }).Length == 0,
                "Offline warscore hint must suppress invalid seats, null relations, peace, and linked wars.");

            string overview = EnginePanelInspector.InspectPanel(view, "diplomacy", null);
            string partner = EnginePanelInspector.InspectPanel(view, "diplomacy", "2");
            Assert(overview.Contains("POST /api/v1/empires/1/diplomacy-details", StringComparison.Ordinal) &&
                   overview.Contains("Kind=\"warscore\"", StringComparison.Ordinal) &&
                   partner.Contains("POST /api/v1/empires/1/diplomacy-details", StringComparison.Ordinal) &&
                   partner.Contains("Kind=\"warscore\"", StringComparison.Ordinal),
                $"Both overview and focused partner diplomacy panels must surface live-only warscore hint:\nOverview:\n{overview}\nPartner:\n{partner}");
        });

        run("MR09-P2-5-BattleToolDef: battle_command clarifies action=ai vs internal set_battle_ai_control and keeps Round14 schema caps", () =>
        {
            var spec = TurnToolCatalog.AllSpecs["battle_command"];
            using var doc = JsonDocument.Parse(JsonSerializer.Serialize(spec.OpenAiDefinition));
            string fnDesc = doc.RootElement.GetProperty("function").GetProperty("description").GetString() ?? string.Empty;
            Assert(spec.ShortDescription.Contains("battle_command(action=\"ai\")", StringComparison.Ordinal) &&
                   spec.ShortDescription.Contains("set_battle_ai_control is internal Bridge action", StringComparison.Ordinal) &&
                   fnDesc.Contains("battle_command(action=\"ai\")", StringComparison.Ordinal) &&
                   fnDesc.Contains("set_battle_ai_control is internal Bridge action", StringComparison.Ordinal) &&
                   fnDesc.Contains("confirm=manual", StringComparison.Ordinal) &&
                   fnDesc.Contains("battle:<id>", StringComparison.Ordinal),
                $"battle_command description must clarify action=ai vs internal set_battle_ai_control: '{fnDesc}'");

            var allDefs = TurnToolCatalog.AllSpecs.Values.Select(s => s.OpenAiDefinition).ToList();
            string fullToolsJson = JsonSerializer.Serialize(allDefs);
            Assert(fullToolsJson.Length <= 52_000, $"ToolsJson exceeded 52,000 cap: {fullToolsJson.Length}");

            int totalDesc = 0;
            foreach (var s in TurnToolCatalog.AllSpecs.Values)
            {
                var elem = JsonSerializer.SerializeToElement(s.OpenAiDefinition);
                var fn = elem.GetProperty("function");
                totalDesc += (fn.GetProperty("description").GetString() ?? string.Empty).Length;
                foreach (var prop in fn.GetProperty("parameters").GetProperty("properties").EnumerateObject())
                    totalDesc += (prop.Value.GetProperty("description").GetString() ?? string.Empty).Length;
            }
            Assert(totalDesc <= 24_500, $"Total tool description chars exceeded 24,500 cap: {totalDesc}");
        });

        run("MR09-Hygiene: All MR-09 Beta files stay <= 970 lines with zero LocalEmpire/EffectMapper", () =>
        {
            string root = FindRepoRoot();
            string[] files =
            {
                "src/HumankindArena.CliHost/Panels/BattleTurnPanel.cs",
                "src/HumankindArena.CliHost/Panels/NativeCombatPreviewPanels.cs",
                "src/HumankindArena.CliHost/Panels/MilitaryNativeBreakdownPanel.cs",
                "src/HumankindArena.CliHost/Panels/ResearchTreePanel.cs",
                "src/HumankindArena.CliHost/Panels/DiplomacyPanel.Compact.cs",
                "src/HumankindArena.Orchestrator/Tools/Catalog/MilitaryAndCombatToolDefs.cs",
                "src/HumankindArena.Orchestrator/Tests/MR09TacticalPanelsAndExplainabilityTests.cs"
            };
            foreach (string rel in files)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), $"Missing file: {rel}");
                string[] lines = File.ReadAllLines(full);
                Assert(lines.Length > 0 && lines.Length <= 970, $"{rel} has {lines.Length} lines (> 970).");
                if (!rel.EndsWith("Tests.cs", StringComparison.Ordinal))
                {
                    string raw = string.Join("\n", lines);
                    Assert(!raw.Contains("LocalEmpire", StringComparison.OrdinalIgnoreCase) &&
                           !raw.Contains("EffectMapper", StringComparison.OrdinalIgnoreCase),
                        $"{rel} must not contain LocalEmpire or EffectMapper.");
                }
            }
        });
    }

    private static EmpireCompleteHumanView BuildBaseView(int seat, int width, int height) => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            GameId = "mr09-game",
            LoadId = "mr09-load",
            Turn = 93,
            EmpireIndex = seat,
            SandboxFrame = 42,
            WorldWidth = width,
            WorldHeight = height,
            BridgeVersion = "0.6.20"
        },
        Map = new MapVisionState { TotalWorldTiles = width * height },
        Economy = new EconomyAndResourcesState(),
        EraAndCulture = new EraAndCultureState(),
        Religion = new ReligionCompleteState(),
        Technology = new TechnologyCompleteState(),
        Military = new MilitaryCompleteState(),
        Settlements = new List<SettlementCompleteState>(),
        Diplomacy = new DiplomacyCompleteState()
    };

    private static EmpireCompleteHumanView BuildAirLegendView(int cityCount)
    {
        var view = BuildBaseView(seat: 0, width: 100, height: 50);
        int siloA = 9 * 100 + 69;
        int siloB = 9 * 100 + 72;
        view.Military.MissileSiloTileIndices.Add(siloA);
        view.Military.MissileSiloTileIndices.Add(siloB);
        view.Settlements.Add(new SettlementCompleteState
        {
            SettlementGuid = 1001UL,
            Name = "Carthage",
            Status = "City",
            UnitSpawnSlots = new List<UnitSpawnSlotDto>
            {
                new() { UnitSpawnType = "Missile", TileIndex = siloA, HasSpawnPoint = true }
            },
            Districts = new List<DistrictCompleteState>
            {
                new() { DistrictGuid = 11UL, DefinitionName = "Extension_Base_MissileSilo", TileIndex = siloA, Status = "Normal" },
                new() { DistrictGuid = 12UL, DefinitionName = "Extension_Base_MissileSilo", TileIndex = siloB, Status = "Normal" }
            }
        });
        for (int i = 1; i < cityCount; i++)
        {
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 1001UL + (ulong)i,
                Name = $"City{i}",
                Status = "City"
            });
        }
        return view;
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

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("MR09 assertion failed: " + message);
    }
}
