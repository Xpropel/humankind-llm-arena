using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MajorRound-06 deterministic offline regression tests for CliHost military fallback purges
/// (Blueprint §2.3 + Rank #2 P0 MapGeometryAndRules:719 + MapRouteObservation:141 + PanelInspectorCore),
/// MR05 P2-2 per-city Air/Missile spawn-site completeness, and manuals/06 MR05 P2-6/P2-8 sync.
/// </summary>
public static class MR06CliHostMilFallbackAndAirLinesTests
{
    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static string FindRepoRoot()
    {
        foreach (string start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "src")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "manuals")))
                    return dir.FullName;
            }
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln root from test base directory.");
    }

    private static EmpireCompleteHumanView BuildBaseView(int seat = 1, int turn = 356, int era = 6) =>
        new()
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.20",
                GameId = "mr06_test",
                LoadId = "mr06_load_1",
                EmpireIndex = seat,
                EmpireName = "Chinese",
                Turn = turn,
                SandboxFrame = 12000,
                WorldWidth = 76,
                WorldHeight = 43,
                WorldWrap = true,
                NumberOfMajorEmpires = 4,
                IsAlive = true
            },
            EraAndCulture = new EraAndCultureState
            {
                CurrentEraIndex = era,
                CurrentEraName = era == 0 ? "Neolithic" : $"Era{era}"
            },
            Economy = new EconomyAndResourcesState { MoneyStock = 4000f, MoneyStockExact = 4000m },
            Military = new MilitaryCompleteState(),
            Diplomacy = new DiplomacyCompleteState(),
            Map = new MapVisionState(),
            Technology = new TechnologyCompleteState(),
            Settlements = new List<SettlementCompleteState>()
        };

    public static void Register(Action<string, Action> run)
    {
        run("MR06-T1: FindActiveBattleInTerritories fails closed on null BattleType (never assumes Siege)", () =>
        {
            var view = BuildBaseView(seat: 0, turn: 80, era: 2);
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 500UL,
                Name = "BesiegedTown",
                Status = "City",
                MainTerritoryIndex = 7,
                ActiveSiege = new SiegeSummaryDto { BattleGuid = 777UL, BesiegerEmpireIndex = 1, DefenderEmpireIndex = 0 }
            });
            var terrIds = new HashSet<int> { 7 };
            var hexMap = new Dictionary<int, HexTileCompleteState>();

            view.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 9001UL,
                BattleType = null!,
                BattleState = "Deployment",
                IsFinished = false
            });
            var nullTypeMatch = LiveMapDatabase.FindActiveBattleInTerritories(view, terrIds, hexMap);
            Assert(nullTypeMatch == null, "Null BattleType must NOT be classified as a Siege battle in a besieged territory.");

            view.Military.ActiveBattles.Clear();
            view.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 9002UL,
                BattleType = "Land",
                BattleState = "Deployment",
                IsFinished = false
            });
            Assert(LiveMapDatabase.FindActiveBattleInTerritories(view, terrIds, hexMap) == null,
                "Non-Siege BattleType 'Land' without hex/army overlap must not match.");

            view.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 9003UL,
                BattleType = "Siege",
                BattleState = "Siege",
                IsFinished = false
            });
            var siegeMatch = LiveMapDatabase.FindActiveBattleInTerritories(view, terrIds, hexMap);
            Assert(siegeMatch != null && siegeMatch.BattleGuid == 9003UL,
                "Explicit BattleType 'Siege' must still match besieged territory.");
        });

        run("MR06-T2: FormatHumanizedHealFailureReason treats null EraAndCulture as unknown era (never assumes Era 1)", () =>
        {
            var army = new ArmyCompleteState
            {
                ArmyGuid = 4100UL,
                OwnerEmpireIndex = 0,
                TerritoryIndex = 3,
                HealthRatio = 0.5f,
                IsLocked = false,
                Units = new List<UnitCompleteState>
                {
                    new() { UnitGuid = 4101UL, DefinitionName = "Unit_Warrior", HealthRatio = 0.5f }
                }
            };

            var neoView = BuildBaseView(seat: 0, turn: 10, era: 0);
            neoView.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 3, OwnerEmpireIndex = 0 });
            string neoText = EnginePanelInspector.FormatHumanizedHealFailureReason(army, neoView, "FullLifeUnitCantBeHealed");
            Assert(neoText.Contains("PrehistoricEra", StringComparison.Ordinal),
                $"Era 0 must explain PrehistoricEra restriction, got: {neoText}");

            var nullEraView = BuildBaseView(seat: 0, turn: 10, era: 2);
            nullEraView.EraAndCulture = null!;
            nullEraView.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 3, OwnerEmpireIndex = 0 });
            string unknownText = EnginePanelInspector.FormatHumanizedHealFailureReason(army, nullEraView, "FullLifeUnitCantBeHealed");
            Assert(unknownText.Contains("current era unknown", StringComparison.OrdinalIgnoreCase) &&
                   !unknownText.StartsWith("ELIGIBLE", StringComparison.OrdinalIgnoreCase),
                $"Null EraAndCulture must render unknown era (never assume Era 1 or ELIGIBLE), got: {unknownText}");

            var era1View = BuildBaseView(seat: 0, turn: 20, era: 1);
            era1View.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 3, OwnerEmpireIndex = 0 });
            string era1Text = EnginePanelInspector.FormatHumanizedHealFailureReason(army, era1View, "FullLifeUnitCantBeHealed");
            Assert(era1Text.StartsWith("ELIGIBLE", StringComparison.Ordinal),
                $"Confirmed Era 1 in own territory must report ELIGIBLE, got: {era1Text}");
        });

        run("MR06-T3: MR05 P2-2 per-city Air/Missile lines list ALL 2+ aerodromes and 2+ silos matching empire list 1:1", () =>
        {
            const int w = 76;
            int T(int x, int y) => y * w + x;

            var view = BuildBaseView(seat: 1, turn: 356, era: 6);
            int h1 = T(56, 13);
            int h2 = T(45, 16);
            int c1 = T(67, 5);
            int c2 = T(71, 16);
            int s1 = T(69, 9);
            int s2 = T(72, 9);
            int extraPort = T(30, 20);
            int singleAir = T(12, 8);

            view.Military.AirportTileIndices.AddRange(new[] { h1, h2, c1, c2, singleAir });
            view.Military.MissileSiloTileIndices.AddRange(new[] { s1, s2 });

            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 1001UL,
                Name = "Haojing",
                Status = "City",
                MainTerritoryIndex = 1,
                Districts = new List<DistrictCompleteState>
                {
                    new() { DistrictGuid = 2001UL, DefinitionName = "Extension_Base_Airfield", TileIndex = h1, Column = 56, Row = 13, Status = "Normal" },
                    new() { DistrictGuid = 2002UL, DefinitionName = "Extension_Base_Airfield", TileIndex = h2, Column = 45, Row = 16, Status = "Normal" }
                },
                UnitSpawnSlots = new List<UnitSpawnSlotDto>
                {
                    new() { UnitSpawnType = "Air", HasSpawnPoint = true, TileIndex = h1, Column = 56, Row = 13 }
                }
            });
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 1002UL,
                Name = "Carthage",
                Status = "City",
                MainTerritoryIndex = 2,
                Districts = new List<DistrictCompleteState>
                {
                    new() { DistrictGuid = 2003UL, DefinitionName = "Extension_Base_Airfield", TileIndex = c1, Column = 67, Row = 5, Status = "Normal" },
                    new() { DistrictGuid = 2004UL, DefinitionName = "Extension_Base_Airfield", TileIndex = c2, Column = 71, Row = 16, Status = "Normal" },
                    new() { DistrictGuid = 2005UL, DefinitionName = "Extension_Base_MissileSilo", TileIndex = s1, Column = 69, Row = 9, Status = "Normal" },
                    new() { DistrictGuid = 2006UL, DefinitionName = "Extension_Base_MissileSilo", TileIndex = s2, Column = 72, Row = 9, Status = "Normal" }
                },
                UnitSpawnSlots = new List<UnitSpawnSlotDto>
                {
                    new() { UnitSpawnType = "Air", HasSpawnPoint = true, TileIndex = c1, Column = 67, Row = 5 },
                    new() { UnitSpawnType = "Missile", HasSpawnPoint = true, TileIndex = s1, Column = 69, Row = 9 }
                }
            });
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 1003UL,
                Name = "PortCity",
                Status = "City",
                MainTerritoryIndex = 3,
                Districts = new List<DistrictCompleteState>
                {
                    new() { DistrictGuid = 2007UL, DefinitionName = "Extension_Base_Airport", TileIndex = extraPort, Column = 30, Row = 20, Status = "Normal" }
                }
            });
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 1004UL,
                Name = "SingleAirCity",
                Status = "City",
                MainTerritoryIndex = 4,
                Districts = new List<DistrictCompleteState>
                {
                    new() { DistrictGuid = 2008UL, DefinitionName = "Extension_Base_Airfield", TileIndex = singleAir, Column = 12, Row = 8, Status = "Normal" }
                },
                UnitSpawnSlots = new List<UnitSpawnSlotDto>
                {
                    new() { UnitSpawnType = "Air", HasSpawnPoint = true, TileIndex = singleAir, Column = 12, Row = 8 }
                }
            });

            string airPanel = EnginePanelInspector.InspectPanel(view, "military", "air");
            string haojingLine = airPanel.Split('\n').FirstOrDefault(l => l.Contains("cityId=1001 ", StringComparison.Ordinal)) ?? string.Empty;
            string carthageLine = airPanel.Split('\n').FirstOrDefault(l => l.Contains("cityId=1002 ", StringComparison.Ordinal)) ?? string.Empty;
            string portLine = airPanel.Split('\n').FirstOrDefault(l => l.Contains("cityId=1003 ", StringComparison.Ordinal)) ?? string.Empty;
            string singleLine = airPanel.Split('\n').FirstOrDefault(l => l.Contains("cityId=1004 ", StringComparison.Ordinal)) ?? string.Empty;

            Assert(haojingLine.Contains("Air (56,13) [active], (45,16)", StringComparison.Ordinal),
                $"Haojing line must list BOTH aerodromes (56,13) and (45,16). Got: {haojingLine}");
            Assert(carthageLine.Contains("Air (67,5) [active], (71,16)", StringComparison.Ordinal) &&
                   carthageLine.Contains("Missile (69,9) [active], (72,9)", StringComparison.Ordinal),
                $"Carthage line must list BOTH aerodromes and BOTH silos. Got: {carthageLine}");
            Assert(portLine.Contains("ExtraAirport (30,20)", StringComparison.Ordinal) &&
                   !portLine.Contains("No built air/missile spawn", StringComparison.Ordinal),
                $"PortCity must show ExtraAirport (30,20) separately from native AirFields. Got: {portLine}");
            Assert(singleLine.Contains("Air (12,8)", StringComparison.Ordinal) &&
                   !singleLine.Contains("[active]", StringComparison.Ordinal),
                $"SingleAirCity with 1 site must keep clean 'Air (12,8)' label without '[active]'. Got: {singleLine}");
        });

        run("MR06-T4: Null Meta/Actions/Coords fail closed without fabricating E-1, T-1, empty Actions, or (-1,-1)", () =>
        {
            var view = BuildBaseView(seat: 0, turn: 50, era: 3);
            view.Meta = null!;
            view.Military.ActiveInfiltrations.Add(new ActiveInfiltrationDto { ArmyEmpireIndex = -1, ArmyGuid = 77UL });
            view.Military.ActiveTradeThefts.Add(new ActiveTradeTheftDto { StealerEmpireIndex = -1, IsStealing = true });
            string opsPanel = EnginePanelInspector.FormatRansacksAndInfiltrationsPanel(view);
            Assert(opsPanel.Contains("Eunknown Tunknown", StringComparison.Ordinal) &&
                   !opsPanel.Contains("E-1", StringComparison.Ordinal) &&
                   !opsPanel.Contains("T-1", StringComparison.Ordinal) &&
                   !opsPanel.Contains("Army `77`", StringComparison.Ordinal) &&
                   !opsPanel.Contains("Stealer=E-1", StringComparison.Ordinal),
                $"Null Meta must render Eunknown Tunknown and exclude sentinel -1 rows:\n{opsPanel}");

            var actionResp = new ArmyUnitsActionResponseDto
            {
                Succeeded = true,
                ArmyGuid = 123UL,
                Units = new List<ArmyUnitActionsRowDto>
                {
                    new() { UnitGuid = 124UL, DefinitionName = "Unit_Warrior", Actions = null! }
                }
            };
            string actionsPanel = EnginePanelInspector.FormatArmyActionsPanel(BuildBaseView(), actionResp);
            Assert(actionsPanel.Contains("Actions: unavailable", StringComparison.Ordinal) &&
                   !actionsPanel.Contains("Actions: none", StringComparison.Ordinal),
                $"Null unit Actions list must render unavailable, not none:\n{actionsPanel}");

            var coordView = BuildBaseView(seat: 0, turn: 60, era: 2);
            coordView.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 888UL,
                BattleType = "Land",
                BattleState = "ContenderRound",
                AttackerEmpireIndex = 0,
                DefenderEmpireIndex = 1,
                BattleUnits = new List<BattleUnitDto>
                {
                    new() { OwnBattleUnitGuid = 555UL, EmpireIndex = 0, DefinitionName = "Unit_Warrior", State = "Idle", Column = -1, Row = -1 }
                }
            });
            string buCard = EnginePanelInspector.TryRenderOwnBattleUnitInspection(coordView, 555UL) ?? string.Empty;
            Assert(buCard.Length > 0 && !buCard.Contains("(-1,-1)", StringComparison.Ordinal),
                $"Missing battle-unit coordinates must omit posTag instead of (-1,-1):\n{buCard}");

            var noDipView = BuildBaseView(seat: 0, turn: 90, era: 4);
            var warRel = new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 1,
                DiplomaticState = "War",
                IsAtWar = true,
                AvailableActions = new List<DiplomaticActionOptionDto>
                {
                    new() { Action = "AllowToForceOtherToSurrender", IsAvailable = true }
                }
            };
            noDipView.Diplomacy.SurrenderPropositions = null!;
            Assert(EnginePanelInspector.FormatBridgeV063ForceSurrenderStatusLine(noDipView, warRel) == string.Empty,
                "Null SurrenderPropositions must fail closed and suppress Force Surrender banner.");

            var nullUnitsView = BuildBaseView(seat: 0, turn: 90, era: 4);
            nullUnitsView.Meta = null!;
            nullUnitsView.Economy = null!;
            Assert(EnginePanelInspector.ResolveLiveArmiesPopulation(nullUnitsView) == 0,
                "Null Meta/Economy must safely return 0 without throwing.");
        });

        run("MR06-T5: manuals/06 reflects >20s stuck threshold, optional army_cursor args, Order153 count note, and all manuals <= 807 chars", () =>
        {
            string manualsDir = Path.Combine(FindRepoRoot(), "manuals");
            string m06 = File.ReadAllText(Path.Combine(manualsDir, "06_action_tools_and_protocol_reference.md"));
            Assert(m06.Contains(">20s; `ShimStuckOrderThresholdMs=20000`", StringComparison.Ordinal) &&
                   !m06.Contains("(>5s)", StringComparison.Ordinal),
                "manuals/06 must report >20s (ShimStuckOrderThresholdMs=20000), not >5s.");
            Assert(m06.Contains("`penultimate` and `ranged` are optional", StringComparison.Ordinal) &&
                   m06.Contains("`-1`/`false`", StringComparison.Ordinal),
                "manuals/06 must note army_cursor_* penultimate and ranged are optional with Bridge defaults -1/false.");
            Assert(m06.Contains("`Order153ClientAckCount` counts HTTP posts", StringComparison.Ordinal) &&
                   m06.Contains("unique `orderUid`s", StringComparison.Ordinal),
                "manuals/06 must document Order 153 HTTP-post vs unique-orderUid count distinction.");

            string[] manualFiles = Directory.GetFiles(manualsDir, "*.md")
                .Where(p => Path.GetFileName(p).Length >= 2 && char.IsDigit(Path.GetFileName(p)[0]) && char.IsDigit(Path.GetFileName(p)[1]))
                .OrderBy(p => p, StringComparer.Ordinal)
                .ToArray();
            Assert(manualFiles.Length >= 7, $"Expected manuals/00..06 (7 files), found {manualFiles.Length}.");
            foreach (string file in manualFiles)
            {
                string[] lines = File.ReadAllLines(file);
                int maxLen = lines.Length == 0 ? 0 : lines.Max(l => l.Length);
                Assert(maxLen <= 807, $"Manual {Path.GetFileName(file)} exceeds 807-char line limit: max={maxLen}.");
            }
        });
    }
}
