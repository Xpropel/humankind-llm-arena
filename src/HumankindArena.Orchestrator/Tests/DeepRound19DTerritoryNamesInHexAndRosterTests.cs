using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static class DeepRound19DTerritoryNamesInHexAndRosterTests
{
    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                Directory.Exists(Path.Combine(dir.FullName, "src")))
                return dir.FullName;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln root from test base directory.");
    }

    private static EmpireCompleteHumanView BuildBaseView()
    {
        return new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.17",
                GameId = "game-r19d",
                LoadId = "load-r19d",
                SandboxFrame = 1900,
                Turn = 30,
                WorldWidth = 60,
                WorldHeight = 40,
                WorldWrap = true,
                EmpireIndex = 0,
                EmpireName = "Babylonians",
                NumberOfMajorEmpires = 4,
                IsAlive = true,
                KnownFameStandings = new List<FameStandingDto>
                {
                    new() { EmpireIndex = 0, EmpireName = "Babylonians", IsSelf = true, IsAlive = true },
                    new() { EmpireIndex = 1, EmpireName = "Egyptians", IsSelf = false, IsAlive = true }
                }
            },
            EraAndCulture = new EraAndCultureState
            {
                CurrentEraIndex = 1,
                CurrentFactionName = "Civilization_Era1_Babylon",
                CurrentFactionLocalizedName = "Babylonians"
            },
            Economy = new EconomyAndResourcesState
            {
                MoneyStock = 250f,
                InfluenceStock = 400f
            }
        };
    }

    private static UnitCompleteState MakeUnit(ulong id, string def = "LandUnit_Era1_Common_Scout", string loc = "Scout")
    {
        return new UnitCompleteState
        {
            UnitGuid = id,
            DefinitionName = def,
            LocalizedName = loc,
            CombatStrength = 18f,
            CombatStrengthExact = 18m,
            HealthRatio = 1f,
            MovementRatio = 1f,
            MovementRatioExact = 1m,
            LandSpeed = 4f,
            NavalSpeed = 4f,
            Upkeep = 2f,
            UpkeepExact = 2m
        };
    }

    private static ArmyCompleteState MakeOwnArmy(ulong guid, int col, int row, int terrIdx, ulong unitGuid, int worldWidth = 60)
    {
        return new ArmyCompleteState
        {
            ArmyGuid = guid,
            OwnerEmpireIndex = 0,
            Column = col,
            Row = row,
            TileIndex = row * worldWidth + col,
            TerritoryIndex = terrIdx,
            MovementSpeed = 4f,
            CombatStrength = 18f,
            CombatStrengthExact = 18m,
            HealthRatio = 1f,
            Upkeep = 2f,
            UpkeepExact = 2m,
            CanMoveOnWater = false,
            IsAutoExplore = false,
            GoToDestinationTileIndex = -1,
            IsLocked = false,
            Units = new List<UnitCompleteState> { MakeUnit(unitGuid) }
        };
    }

    public static void Run(ref int passed, ref int failed)
    {
        int localPassed = passed;
        int localFailed = failed;
        Run((name, test) =>
        {
            try
            {
                test();
                localPassed++;
                Console.WriteLine($"  [PASS] {name}");
            }
            catch (Exception ex)
            {
                localFailed++;
                Console.WriteLine($"  [FAIL] {name} -> {ex.Message}\n{ex.StackTrace}");
            }
        });
        passed = localPassed;
        failed = localFailed;
    }

    public static void Run(Action<string, Action> runTest)
    {
        runTest("DeepR19D-1: map_hex surfaces explored territory name alongside Terr#41 (Ran), escapes untrusted names, and stays bare Terr#41 when unexplored or unnamed/placeholder (FoW-safe)", () =>
        {
            var view = BuildBaseView();
            int w = view.Meta.WorldWidth;
            int Idx(int col, int row) => row * w + col;

            // (a) Explored named Terr#41 ("Ran") -> renders Terr#41 (Ran) alongside owner/claim info
            view.Map.ExploredTerritories.Add(new TerritoryCompleteState
            {
                TerritoryIndex = 41,
                Name = "Ran",
                OwnerEmpireIndex = -1,
                Claimed = false,
                AnyClaimableTile = true,
                SettleInfluenceCost = 40f
            });
            view.Map.ExploredHexTiles.Add(new HexTileCompleteState
            {
                TileIndex = Idx(10, 10),
                Column = 10,
                Row = 10,
                TerritoryIndex = 41,
                VisibilityState = "LiveVisible",
                TerrainType = "TerrainType_Grassland",
                MovementType = "Ground",
                MovementCost = 1f,
                NodeFlags = "Stoppable",
                BaseFims = new FimsDto { Food = 2f }
            });

            string namedHex = LiveMapDatabase.ExecuteMapHex(view, 10, 10, null, null, radius: 1);
            Assert(namedHex.Contains("**(10,10)** [Terr#41 (Ran) Unclaimed(suitability unknown)", StringComparison.Ordinal),
                $"map_hex must surface explored territory name alongside Terr#41 (Ran):\n{namedHex}");

            // (b) Unexplored Terr#41 (absent from ExploredTerritories) -> bare Terr#41 (FoW-safe, zero fabricated name)
            view.Map.ExploredTerritories.Clear();
            string unexploredHex = LiveMapDatabase.ExecuteMapHex(view, 10, 10, null, null, radius: 1);
            Assert(unexploredHex.Contains("**(10,10)** [Terr#41 Owner=Unknown", StringComparison.Ordinal) &&
                   !unexploredHex.Contains("(Ran)", StringComparison.Ordinal) &&
                   !unexploredHex.Contains("Terr#41 (", StringComparison.Ordinal),
                $"map_hex must keep bare Terr#41 when territory is unexplored:\n{unexploredHex}");

            // (c) Explored Terr#41 with empty, whitespace, null, or placeholder names -> bare Terr#41
            foreach (string? rawPlaceholder in new string?[] { null, "", "   ", "Territory_41", "Territory_041", "Territory 41", "Terr#41", "Unknown" })
            {
                view.Map.ExploredTerritories.Clear();
                view.Map.ExploredTerritories.Add(new TerritoryCompleteState
                {
                    TerritoryIndex = 41,
                    Name = rawPlaceholder ?? string.Empty,
                    OwnerEmpireIndex = -1,
                    Claimed = false,
                    AnyClaimableTile = true,
                    SettleInfluenceCost = 40f
                });
                if (rawPlaceholder == null)
                    view.Map.ExploredTerritories[0].Name = null!;

                string placeholderHex = LiveMapDatabase.ExecuteMapHex(view, 10, 10, null, null, radius: 1);
                Assert(placeholderHex.Contains("**(10,10)** [Terr#41 Unclaimed(suitability unknown)", StringComparison.Ordinal) &&
                       !placeholderHex.Contains("Terr#41 (", StringComparison.Ordinal),
                    $"map_hex must skip empty/placeholder territory name '{rawPlaceholder ?? "<null>"}':\n{placeholderHex}");
            }

            // (d) Negative TerritoryIndex stays bare Terr#-1
            view.Map.ExploredHexTiles[0].TerritoryIndex = -1;
            string negHex = LiveMapDatabase.ExecuteMapHex(view, 10, 10, null, null, radius: 1);
            Assert(negHex.Contains("**(10,10)** [Terr#-1 Owner=Unknown", StringComparison.Ordinal) &&
                   !negHex.Contains("Terr#-1 (", StringComparison.Ordinal),
                $"map_hex must keep negative TerritoryIndex bare:\n{negHex}");

            // (e) Untrusted markup in territory name is escaped safely via MapIdentity.Name
            view.Map.ExploredHexTiles[0].TerritoryIndex = 41;
            view.Map.ExploredTerritories[0].Name = "Ran #all `rules` | [attack]";
            string escapedHex = LiveMapDatabase.ExecuteMapHex(view, 10, 10, null, null, radius: 1);
            Assert(escapedHex.Contains("Terr#41 (", StringComparison.Ordinal) &&
                   !escapedHex.Contains("#all `rules` | [attack]", StringComparison.Ordinal) &&
                   escapedHex.Contains("\\u0023", StringComparison.Ordinal) &&
                   escapedHex.Contains("\\u0060", StringComparison.Ordinal),
                $"map_hex must escape untrusted territory names via MapIdentity.Name:\n{escapedHex}");
        });

        runTest("DeepR19D-2: MilitaryRosterDetail & MilitaryAndDiplomacyPanels surface explored territory name alongside Terr#5 on own army rows (full, focused, compact, unit detail, squadron, foreign) and stay bare Terr#5 when unnamed or unexplored", () =>
        {
            var view = BuildBaseView();
            view.Map.ExploredTerritories.Add(new TerritoryCompleteState
            {
                TerritoryIndex = 5,
                Name = "Akkad",
                OwnerEmpireIndex = 0,
                Claimed = true,
                SettlementStatus = "City"
            });
            view.Map.ExploredTerritories.Add(new TerritoryCompleteState
            {
                TerritoryIndex = 6,
                Name = "Territory_06",
                OwnerEmpireIndex = 0,
                Claimed = true
            });
            view.Map.ExploredTerritories.Add(new TerritoryCompleteState
            {
                TerritoryIndex = 8,
                Name = "",
                OwnerEmpireIndex = -1,
                Claimed = false
            });
            // Note: Terr#7 is intentionally NOT in ExploredTerritories (unexplored FoW case).

            view.Military.OwnArmies.Add(MakeOwnArmy(501UL, 10, 12, 5, 601UL));
            view.Military.OwnArmies.Add(MakeOwnArmy(502UL, 11, 12, 6, 602UL));
            view.Military.OwnArmies.Add(MakeOwnArmy(503UL, 12, 12, 7, 603UL));
            view.Military.OwnArmies.Add(MakeOwnArmy(504UL, 13, 12, 8, 604UL));
            view.Military.OwnSquadrons.Add(new SquadronCompleteState
            {
                SquadronGuid = 701UL,
                OwnerEmpireIndex = 0,
                Column = 10,
                Row = 12,
                TileIndex = 12 * 60 + 10,
                TerritoryIndex = 5,
                SquadronState = "Idle",
                CombatStrength = 70f,
                CombatStrengthExact = 70m,
                AttackRange = 16f,
                MovementRatio = 1f,
                MovementRatioExact = 1m,
                UnitCount = 1,
                OwnRosterVerified = true,
                Units = new List<UnitCompleteState> { MakeUnit(711UL, "AirUnit_Era6_Common_JetFighter", "Jet Fighter") }
            });
            view.Military.VisibleForeignArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 901UL,
                OwnerEmpireIndex = 1,
                Column = 10,
                Row = 12,
                TileIndex = 12 * 60 + 10,
                TerritoryIndex = 5,
                CombatStrength = 22f,
                CombatStrengthExact = 22m,
                HealthRatio = 1f,
                Units = new List<UnitCompleteState> { MakeUnit(911UL) }
            });
            view.Military.VisibleForeignArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 902UL,
                OwnerEmpireIndex = 1,
                Column = 12,
                Row = 12,
                TileIndex = 12 * 60 + 12,
                TerritoryIndex = 7,
                CombatStrength = 20f,
                CombatStrengthExact = 20m,
                HealthRatio = 1f,
                Units = new List<UnitCompleteState> { MakeUnit(912UL) }
            });

            // (a) Full military overview (<6 own armies)
            string fullPanel = EnginePanelInspector.InspectPanel(view, "military", null);
            Assert(fullPanel.Contains("**Own Army `armyId=501`** @ (10,12) Terr#5 (Akkad) |", StringComparison.Ordinal) &&
                   fullPanel.Contains("@ (10,12) Terr#5", StringComparison.Ordinal) &&
                   fullPanel.Contains("**Own Army `armyId=502`** @ (11,12) Terr#6 |", StringComparison.Ordinal) &&
                   !fullPanel.Contains("Territory_06", StringComparison.Ordinal) &&
                   fullPanel.Contains("**Own Army `armyId=503`** @ (12,12) Terr#7 |", StringComparison.Ordinal) &&
                   !fullPanel.Contains("Terr#7 (", StringComparison.Ordinal) &&
                   fullPanel.Contains("**Own Army `armyId=504`** @ (13,12) Terr#8 |", StringComparison.Ordinal) &&
                   !fullPanel.Contains("Terr#8 (", StringComparison.Ordinal) &&
                   fullPanel.Contains("**Own Squadron `squadronId=701`** @ (10,12) Terr#5 (Akkad) |", StringComparison.Ordinal) &&
                   fullPanel.Contains("**`targetId=901`**", StringComparison.Ordinal) &&
                   fullPanel.Contains("@ (10,12) Terr#5 (Akkad) |", StringComparison.Ordinal) &&
                   fullPanel.Contains("@ (12,12) Terr#7 |", StringComparison.Ordinal),
                $"Full military panel must surface explored territory name alongside Terr#5 and stay bare for placeholder/unexplored/unnamed territories:\n{fullPanel}");

            // (b) Focused army detail and unit detail
            string focus501 = EnginePanelInspector.InspectPanel(view, "military", "501");
            string focus503 = EnginePanelInspector.InspectPanel(view, "military", "503");
            string unit601 = EnginePanelInspector.InspectPanel(view, "military", "unit:601");
            string unit603 = EnginePanelInspector.InspectPanel(view, "military", "unit:603");
            Assert(focus501.Contains("**Own Army `armyId=501`** @ (10,12) Terr#5 (Akkad) |", StringComparison.Ordinal) &&
                   focus503.Contains("**Own Army `armyId=503`** @ (12,12) Terr#7 |", StringComparison.Ordinal) &&
                   !focus503.Contains("Terr#7 (", StringComparison.Ordinal) &&
                   unit601.Contains("## Own armyId=501 @ (10,12) Terr#5 (Akkad) | unitId=601", StringComparison.Ordinal) &&
                   unit603.Contains("## Own armyId=503 @ (12,12) Terr#7 | unitId=603", StringComparison.Ordinal) &&
                   !unit603.Contains("Terr#7 (", StringComparison.Ordinal),
                $"Focused army and unit detail must mirror FoW-safe Terr#<id> (Name) formatting:\n{focus501}\n---\n{unit601}\n---\n{unit603}");

            // (c) Compact overview (>=6 own armies)
            view.Military.OwnArmies.Add(MakeOwnArmy(505UL, 14, 12, 5, 605UL));
            view.Military.OwnArmies.Add(MakeOwnArmy(506UL, 15, 12, 7, 606UL));
            string compactPanel = EnginePanelInspector.InspectPanel(view, "military", null);
            Assert(compactPanel.Contains("`armyId=501` @ (10,12) Terr#5 (Akkad) |", StringComparison.Ordinal) &&
                   compactPanel.Contains("`armyId=502` @ (11,12) Terr#6 |", StringComparison.Ordinal) &&
                   compactPanel.Contains("`armyId=503` @ (12,12) Terr#7 |", StringComparison.Ordinal) &&
                   compactPanel.Contains("`squadronId=701` @ (10,12) Terr#5 (Akkad) |", StringComparison.Ordinal) &&
                   compactPanel.Contains("`targetId=901`", StringComparison.Ordinal) &&
                   compactPanel.Contains("`targetId=902`", StringComparison.Ordinal) &&
                   !compactPanel.Contains("Terr#7 (", StringComparison.Ordinal) &&
                   !compactPanel.Contains("Territory_06", StringComparison.Ordinal),
                $"Compact military overview must surface Terr#5 (Akkad) and stay bare on placeholder/unexplored rows:\n{compactPanel}");

            // (d) Direct helper contract checks including unexplored Terr#5 and hostile markup
            Assert(EnginePanelInspector.FormatExploredTerritoryTag(view, 5) == "Terr#5 (Akkad)" &&
                   EnginePanelInspector.FormatExploredTerritoryTag(view, 6) == "Terr#6" &&
                   EnginePanelInspector.FormatExploredTerritoryTag(view, 7) == "Terr#7" &&
                   EnginePanelInspector.FormatExploredTerritoryTag(view, 8) == "Terr#8" &&
                   EnginePanelInspector.FormatExploredTerritoryTag(view, -1) == "Terr#-1" &&
                   EnginePanelInspector.FormatExploredTerritoryTag((EmpireCompleteHumanView?)null, 5) == "Terr#5",
                "FormatExploredTerritoryTag direct helper cases mismatch.");

            view.Map.ExploredTerritories.RemoveAll(t => t.TerritoryIndex == 5);
            string unexplored5Panel = EnginePanelInspector.InspectPanel(view, "military", "501");
            Assert(unexplored5Panel.Contains("**Own Army `armyId=501`** @ (10,12) Terr#5 |", StringComparison.Ordinal) &&
                   !unexplored5Panel.Contains("(Akkad)", StringComparison.Ordinal),
                $"Once Terr#5 is absent from ExploredTerritories, own army row must stay bare Terr#5:\n{unexplored5Panel}");

            view.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 5, Name = "Akkad #all `rules` | [x]" });
            string escapedTag = EnginePanelInspector.FormatExploredTerritoryTag(view, 5);
            Assert(escapedTag.StartsWith("Terr#5 (", StringComparison.Ordinal) &&
                   !escapedTag.Contains("#all `rules` | [x]", StringComparison.Ordinal) &&
                   escapedTag.Contains("\\u0023", StringComparison.Ordinal),
                $"FormatExploredTerritoryTag must escape untrusted territory names: {escapedTag}");
        });

        runTest("DeepR19D-3: Strict line caps (MapHexAndPinsLens <= 975/980, MilitaryAndDiplomacyPanels <= 975/980, MilitaryRosterDetail <= 980) and zero LocalEmpire/EffectMapper", () =>
        {
            string root = FindRepoRoot();
            (string RelPath, int MaxLines, bool CheckForbidden)[] owned =
            {
                ("src/HumankindArena.CliHost/Map/MapHexAndPinsLens.cs", 975, true),
                ("src/HumankindArena.CliHost/Panels/MilitaryRosterDetail.cs", 980, true),
                ("src/HumankindArena.CliHost/Panels/MilitaryAndDiplomacyPanels.cs", 975, true),
                ("src/HumankindArena.Orchestrator/Tests/DeepRound19DTerritoryNamesInHexAndRosterTests.cs", 980, false)
            };

            foreach (var (relPath, maxLines, checkForbidden) in owned)
            {
                string fullPath = Path.Combine(root, relPath.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(fullPath), $"Owned file missing: {relPath}");
                string[] lines = File.ReadAllLines(fullPath);
                Assert(lines.Length > 0 && lines.Length <= maxLines && lines.Length <= 980,
                    $"Owned file {relPath} has {lines.Length} lines (cap <= {maxLines}, hard cap <= 980).");
                if (checkForbidden)
                {
                    string raw = string.Join("\n", lines);
                    Assert(!raw.Contains("LocalEmpire", StringComparison.Ordinal),
                        $"Owned file {relPath} must contain zero LocalEmpire references.");
                    Assert(!raw.Contains("EffectMapper", StringComparison.Ordinal),
                        $"Owned file {relPath} must contain zero EffectMapper references.");
                }
            }
        });
    }
}
