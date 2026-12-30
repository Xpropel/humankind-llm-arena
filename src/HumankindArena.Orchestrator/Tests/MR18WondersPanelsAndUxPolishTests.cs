using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MR-18 Beta verification suite:
/// - WondersAndDeedsPanels zero-refund unclaim note (ArtificialWonderTooLateToUnclaim=1024) and SpaceRace B3 cross-ref
///   while preserving existing AllArtificialWondersAlreadyClaimed / *Engine Rule* assertions.
/// - AirProduction skips occupied missile silo tiles when picking BuildableSites example coordinates, warns [occupied silo]
///   when only an occupied silo exists, dedupes repeated multi-city zero-site lines, preserves pinned assertions,
///   and maintains strict viewer-only squadron isolation.
/// - TreasuryReading.PlayerDebt surfaces MoneyDeficitStreak=&lt;n&gt;t when Consecutive &gt; 0 (seat-isolated on EmpireLiveRulesDto),
///   omits when 0 or null, and keeps EconomyAndTradePanels.cs &lt;= 970L.
/// - SettlementOperations clarifies AbsorbableCities merge direction (merge src=&lt;id&gt; INTO target=&lt;id&gt;).
/// - LiveEmpirePreviewPanel offline cities:merge_liberate fails closed with cities panel and manuals/02 pointers.
/// </summary>
public static class MR18WondersPanelsAndUxPolishTests
{
    public static void Register(Action<string, Action> run)
    {
        run("MR18-Beta-1: WondersAndDeedsPanels emits zero-refund unclaim note (1024) and SpaceRace B3 cross-ref without restoring *Engine Rule*", () =>
        {
            const string expectedUnclaim =
                "Unclaim refunds 0 Influence; cannot unclaim once InConstruction (ArtificialWonderTooLateToUnclaim=1024).";
            const string expectedB3 =
                "EndGameCondition_SpaceRace";

            var view = BuildBaseView(seat: 0, width: 20, height: 10, turn: 210, frame: 800);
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
                   openPanel.Contains("quirk B3", StringComparison.Ordinal) &&
                   openPanel.Contains("triggers even if disabled in rules", StringComparison.Ordinal) &&
                   openPanel.Contains("(see EndGame rules; engine ignores disabled toggle)", StringComparison.Ordinal) && !openPanel.Contains("MR-24", StringComparison.Ordinal),
                $"Open wonders panel must display 0 Influence unclaim refund, ArtificialWonderTooLateToUnclaim=1024, and SpaceRace B3 note:\n{openPanel}");

            // Also present when AllArtificialWondersAlreadyClaimed == true, without emitting *Engine Rule*.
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
                   !claimedPanel.Contains("*Engine Rule*", StringComparison.Ordinal),
                $"All-claimed wonders panel must keep unclaim/B3 note and omit *Engine Rule*:\n{claimedPanel}");
        });

        run("MR18-Beta-2: AirProduction skips occupied missile silo in BuildableSites example, dedupes multi-city zero-site lines, and stays seat-isolated", () =>
        {
            var view = BuildBaseView(seat: 0, width: 100, height: 40, turn: 420, frame: 1500);
            int siloTile = 9 * 100 + 69;
            int freeTile = 10 * 100 + 68;
            view.Military.MissileSiloTileIndices.Add(siloTile);
            view.Military.OwnSquadrons.Add(new SquadronCompleteState
            {
                SquadronGuid = 42350UL, OwnerEmpireIndex = 0, Column = 69, Row = 9, TileIndex = siloTile,
                SquadronState = "Idle", LeaderUnitDefinitionName = "AirUnit_Era6_Common_CruiseMissile",
                UnitCount = 1, OwnRosterVerified = true, OwnSquadronType = "Missile",
                OwnAirfieldDistrictGuid = 7202UL, OwnAirfieldStatus = "Normal",
                Units = new List<UnitCompleteState> { new() { UnitGuid = 42351UL, DefinitionName = "AirUnit_Era6_Common_CruiseMissile" } }
            });

            string[] names = { "Carthage", "Assur", "Nineveh", "Babylon", "Susa", "Persepolis" };
            for (int c = 0; c < names.Length; c++)
            {
                bool first = c == 0;
                view.Settlements.Add(new SettlementCompleteState
                {
                    SettlementGuid = (ulong)(800 + c), Name = names[c], Status = "City",
                    Districts = first
                        ? new List<DistrictCompleteState> { new() { DistrictGuid = 7202UL, DefinitionName = "Extension_Base_MissileSilo", TileIndex = siloTile, Status = "Normal" } }
                        : new List<DistrictCompleteState>(),
                    UnitSpawnSlots = first
                        ? new List<UnitSpawnSlotDto> { new() { UnitSpawnType = "Missile", HasSpawnPoint = true, TileIndex = siloTile } }
                        : new List<UnitSpawnSlotDto>(),
                    AvailableConstructions = new List<AvailableConstructionDto>
                    {
                        new()
                        {
                            DefinitionName = "Extension_Base_Airfield", Category = "Air", IsPositionable = true,
                            IsAvailable = true, ProductionCost = 600f,
                            ValidPlacementTilesTotalCount = first ? 2 : 0,
                            ValidPlacementTilesTruncated = false,
                            ValidPlacementTiles = first
                                ? new List<DistrictPlacementOptionDto>
                                {
                                    new() { TileIndex = siloTile, Column = 69, Row = 9 },
                                    new() { TileIndex = freeTile, Column = 68, Row = 10 }
                                }
                                : new List<DistrictPlacementOptionDto>()
                        },
                        new()
                        {
                            DefinitionName = "Extension_Base_Airport", Category = "Air", IsPositionable = true,
                            IsAvailable = true, ProductionCost = 900f, ValidPlacementTilesTotalCount = 0,
                            ValidPlacementTilesTruncated = false
                        },
                        new()
                        {
                            DefinitionName = "Extension_Base_MissileSilo", Category = "Missile", IsPositionable = true,
                            IsAvailable = true, ProductionCost = 1100f, ValidPlacementTilesTotalCount = 0,
                            ValidPlacementTilesTruncated = false
                        }
                    }
                });
            }

            string airPanel = EnginePanelInspector.InspectPanel(view, "military", "air");
            Assert(airPanel.Contains("Extension_Base_Airfield | BuildableSites=2 (e.g. (68,10))", StringComparison.Ordinal) &&
                   !airPanel.Contains("BuildableSites=2 (e.g. (69,9))", StringComparison.Ordinal) &&
                   airPanel.Contains("occupied MissileSilo", StringComparison.Ordinal) &&
                   airPanel.Contains("Unlocked facilities — 0 valid placement tiles for new/additional build in this city (checked per city)", StringComparison.Ordinal) &&
                   airPanel.Contains("= 0 new tiles.", StringComparison.Ordinal) &&
                   airPanel.Contains("Unlocked facilities — 0 valid placement tiles for new/additional build in this city: Extension_Base_Airport (Ind=900); Extension_Base_MissileSilo (1 already built @ (69,9), 0 tiles for an additional copy, Ind=1100)", StringComparison.Ordinal) &&
                   airPanel.Contains("  0 new tiles: same as Assur", StringComparison.Ordinal) &&
                   airPanel.Length < 12000,
                $"AirProduction must skip occupied silo (69,9) in BuildableSites example, dedupe repeated zero-site rows, and preserve pinned strings:\n{airPanel}");

            // Only the occupied silo candidate -> explicitly annotate [occupied silo].
            view.Settlements[0].AvailableConstructions[0].ValidPlacementTilesTotalCount = 1;
            view.Settlements[0].AvailableConstructions[0].ValidPlacementTiles.RemoveAt(1);
            string onlySiloPanel = EnginePanelInspector.InspectPanel(view, "military", "air");
            Assert(onlySiloPanel.Contains("BuildableSites=1 (e.g. (69,9) [occupied silo])", StringComparison.Ordinal),
                $"When only an occupied missile silo tile is listed, example coordinate must warn [occupied silo]:\n{onlySiloPanel}");

            // Seat isolation: foreign squadron at siloTile must never mark it as occupied for viewer.
            view.Military.OwnSquadrons[0].OwnerEmpireIndex = 2;
            view.Settlements[0].AvailableConstructions[0].ValidPlacementTilesTotalCount = 2;
            view.Settlements[0].AvailableConstructions[0].ValidPlacementTiles.Add(new() { TileIndex = freeTile, Column = 68, Row = 10 });
            string foreignOccPanel = EnginePanelInspector.InspectPanel(view, "military", "air");
            Assert(!foreignOccPanel.Contains("[occupied silo]", StringComparison.Ordinal),
                $"Foreign squadron must never mark viewer silo occupied:\n{foreignOccPanel}");
        });

        run("MR18-Beta-3: TreasuryReading.PlayerDebt surfaces MoneyDeficitStreak when Consecutive > 0 (omits on 0/null, seat-isolated) and keeps EconomyAndTradePanels <= 970L", () =>
        {
            var view = BuildBaseView(seat: 0, width: 20, height: 10, turn: 420, frame: 1500);
            view.Economy.MoneyStock = -500f;
            view.Economy.MoneyStockExact = -500m;
            view.Economy.MoneyNet = -25f;
            view.Economy.MoneyNetExact = -25m;
            view.Economy.ConsecutiveTurnsInMoneyDeficit = 126;

            string debtPos = TreasuryReading.Explain(view);
            string econPos = EnginePanelInspector.InspectPanel(view, "economy", null);
            Assert(debtPos.Contains("Money now -500.0 (MoneyDeficitStreak=126t).", StringComparison.Ordinal) &&
                   econPos.Contains("MoneyDeficitStreak=126t", StringComparison.Ordinal),
                $"Positive ConsecutiveTurnsInMoneyDeficit must surface MoneyDeficitStreak=126t in PlayerDebt and economy panel:\n{debtPos}\n---\n{econPos}");

            // Consecutive == 0 omits MoneyDeficitStreak (and retains escalation warning).
            view.Economy.ConsecutiveTurnsInMoneyDeficit = 0;
            string debtZero = TreasuryReading.Explain(view);
            Assert(!debtZero.Contains("MoneyDeficitStreak=", StringComparison.Ordinal) &&
                   debtZero.Contains("GameEffect_MajorEmpire_Bankrupt", StringComparison.Ordinal),
                $"Consecutive == 0 must omit MoneyDeficitStreak while preserving escalation warning:\n{debtZero}");

            // Null consecutive omits MoneyDeficitStreak.
            view.Economy.ConsecutiveTurnsInMoneyDeficit = null;
            Assert(!TreasuryReading.Explain(view).Contains("MoneyDeficitStreak=", StringComparison.Ordinal),
                "Null consecutive count must omit MoneyDeficitStreak.");

            // Matching-seat EmpireLiveRulesDto overrides with live ConsecutiveTurnEndedInMoneyDeficit; foreign seat is ignored.
            var ownRules = new EmpireLiveRulesDto
            {
                GameId = view.Meta.GameId, LoadId = view.Meta.LoadId, Turn = 420, SandboxFrame = 1500, EmpireIndex = 0,
                EvaluatedMultipliers = new Dictionary<string, decimal?> { ["ConsecutiveTurnEndedInMoneyDeficit"] = 126m }
            };
            var foreignRules = new EmpireLiveRulesDto
            {
                GameId = view.Meta.GameId, LoadId = view.Meta.LoadId, Turn = 420, SandboxFrame = 1500, EmpireIndex = 2,
                EvaluatedMultipliers = new Dictionary<string, decimal?> { ["ConsecutiveTurnEndedInMoneyDeficit"] = 99m }
            };
            Assert(TreasuryReading.Explain(view, ownRules).Contains("(MoneyDeficitStreak=126t)", StringComparison.Ordinal) &&
                   !TreasuryReading.Explain(view, foreignRules).Contains("MoneyDeficitStreak=", StringComparison.Ordinal),
                "EmpireLiveRulesDto deficit streak must strictly enforce viewer seat isolation.");

            string repo = FindRepoRoot();
            int econLines = File.ReadAllLines(Path.Combine(repo, "src", "HumankindArena.CliHost", "Panels", "EconomyAndTradePanels.cs")).Length;
            int treasuryLines = File.ReadAllLines(Path.Combine(repo, "src", "HumankindArena.CliHost", "Panels", "TreasuryReading.cs")).Length;
            Assert(econLines <= 970, $"EconomyAndTradePanels.cs must stay <= 970L, got {econLines}L.");
            Assert(treasuryLines <= 400, $"TreasuryReading.cs must stay <= 400L, got {treasuryLines}L.");
        });

        run("MR18-Beta-4: SettlementOperations clarifies AbsorbableCities merge direction (src INTO target)", () =>
        {
            var view = BuildBaseView(seat: 0, width: 20, height: 10, turn: 220, frame: 900);
            var city = new SettlementCompleteState
            {
                SettlementGuid = 818UL,
                Name = "Memphis",
                Status = "City",
                MainTerritoryIndex = 1,
                AbsorbableCities = new List<MergeCityOptionDto>
                {
                    new() { TargetCityGuid = 949UL, TargetCityName = "Thebes", CanMergeNow = true, CostExact = 450m, FailureFlags = "None" }
                }
            };
            view.Settlements.Add(city);

            string actions = SettlementOperations.Read(view, new[] { city }, "actions");
            Assert(actions.Contains("targetCityId=949", StringComparison.Ordinal) &&
                   actions.Contains("cityId absorbed -> targetCityId survives", StringComparison.Ordinal) &&
                   actions.Contains("merge src=818 INTO target=949", StringComparison.Ordinal),
                $"SettlementOperations must explicitly clarify merge direction src=818 INTO target=949:\n{actions}");

            // Guard against TargetCityGuid == 0 emitting an empty Direction line.
            city.AbsorbableCities = new List<MergeCityOptionDto>
            {
                new() { TargetCityGuid = 0UL, TargetCityName = "Invalid", CanMergeNow = false, FailureFlags = "ActionLocked" }
            };
            string actionsZero = SettlementOperations.Read(view, new[] { city }, "actions");
            Assert(!actionsZero.Contains("Direction (cityId absorbed", StringComparison.Ordinal),
                $"AbsorbableCities with TargetCityGuid == 0 must not emit empty Direction line:\n{actionsZero}");
        });

        run("MR18-Beta-5: LiveEmpirePreviewPanel offline cities:merge_liberate fails closed with cities panel and manuals/02 pointers", () =>
        {
            var view = BuildBaseView(seat: 0, width: 20, height: 10, turn: 220, frame: 900);
            view.Settlements.Add(new SettlementCompleteState { SettlementGuid = 818UL, Name = "Memphis", Status = "City" });

            var empireOffline = LiveEmpirePreviewPanel.ReadAsync(
                view, 0, 220, "cities", "merge_liberate", null, null, CancellationToken.None).GetAwaiter().GetResult();
            var cityOffline = LiveEmpirePreviewPanel.ReadAsync(
                view, 0, 220, "cities", "818:merge_liberate", null, null, CancellationToken.None).GetAwaiter().GetResult();

            foreach (var res in new[] { empireOffline, cityOffline })
            {
                Assert(!res.Succeeded &&
                       res.ErrorCode == "EmpirePreviewUnavailable" &&
                       res.Feedback.Contains("view_panel(tab=\"cities\")", StringComparison.Ordinal) &&
                       res.Feedback.Contains("read_manual(topic=\"02_settlements_districts_and_economy\")", StringComparison.Ordinal) &&
                       res.Feedback.Contains("no offline preview data is fabricated", StringComparison.OrdinalIgnoreCase) &&
                       !res.Feedback.Contains("CanMergeNow=", StringComparison.Ordinal) &&
                       !res.Feedback.Contains("CostExact=", StringComparison.Ordinal) &&
                       !res.Feedback.Contains("Liberate=", StringComparison.Ordinal),
                    $"Offline merge_liberate must fail closed with cities/manuals/02 pointers and zero fabricated data:\n{res.Feedback}");
            }

            string repo = FindRepoRoot();
            Assert(new ManualRepository(Path.Combine(repo, "manuals")).ReadChapter("02_settlements_districts_and_economy") != null,
                "Referenced manual topic 02_settlements_districts_and_economy must exist.");
        });
    }

    private static EmpireCompleteHumanView BuildBaseView(int seat, int width, int height, int turn, int frame) => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            EmpireIndex = seat, GameId = "mr18-beta-test", LoadId = "mr18-load",
            BridgeVersion = "0.6.20", Turn = turn, SandboxFrame = frame,
            WorldWidth = width, WorldHeight = height, NumberOfMajorEmpires = 4, IsAlive = true,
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
        string dir = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir))
        {
            if (File.Exists(Path.Combine(dir, "HumankindLLMArena.sln"))) return dir;
            string? parent = Path.GetDirectoryName(dir);
            if (parent == dir) break;
            dir = parent!;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln from BaseDirectory.");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
