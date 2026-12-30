using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static class DeepRound17DR16ResidualPanelGapsTests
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

    private static EmpireCompleteHumanView BuildBaseView(int seat = 0, int turn = 42, int majorCount = 4)
    {
        return new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.17",
                GameId = "game-r17d",
                LoadId = "load-r17d",
                SandboxFrame = 4200,
                Turn = turn,
                WorldWidth = 76,
                WorldHeight = 43,
                WorldWrap = true,
                EmpireIndex = seat,
                EmpireName = $"Empire{seat}",
                NumberOfMajorEmpires = majorCount,
                IsAlive = true,
                IsInBattle = false,
                FameLeaderboardEnabled = true,
                OwnFameExact = 1200m,
                OwnFameRank = seat,
                KnownFameStandings = new List<FameStandingDto>
                {
                    new() { EmpireIndex = seat, EmpireName = $"Empire{seat}", IsSelf = true, IsAlive = true, EraIndex = 2, Rank = seat },
                    new() { EmpireIndex = 1, EmpireName = "Empire1", IsSelf = false, IsAlive = true, EraIndex = 2, Rank = 1 }
                },
                EmpireInfo = new EmpireInfoExtraDto()
            },
            EraAndCulture = new EraAndCultureState
            {
                CurrentEraIndex = 2,
                CurrentEraName = "Classical",
                CurrentFactionName = "Civilization_Era2_Romans",
                CurrentFactionLocalizedName = "Romans",
                EraStarsEarned = 3,
                EraStarsRequired = 7
            },
            Diplomacy = new DiplomacyCompleteState
            {
                ExpansionActive = false,
                LiegeEmpireIndex = -1,
                VassalEmpireIndices = new List<int>()
            }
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
        runTest("DeepR17D-1: view_panel(tab=\"territories\") surfaces PatrolledBy=E1 without the hidden continent flag while respecting FoW on unmet patrollers", () =>
        {
            var view = BuildBaseView(seat: 0);
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 701UL,
                Name = "Roma",
                Status = "City",
                IsCapital = true,
                MainTerritoryIndex = 0,
                AttachedTerritoryIndices = new List<int> { 0, 1 }
            });

            var patrolledNewWorld = new TerritoryCompleteState
            {
                TerritoryIndex = 0,
                OwnerEmpireIndex = 0,
                Name = "Latium",
                ContinentIndex = 1,
                SettlementGuid = 701UL,
                Claimed = true,
                Patrolled = true,
                PatrolledByEmpireBits = 1 << 1, // E1 is known
                IsNewWorld = true,
                DominantCultureEmpireIndex = 0
            };

            var unmetPatrolled = new TerritoryCompleteState
            {
                TerritoryIndex = 1,
                OwnerEmpireIndex = 0,
                Name = "Sabinum",
                ContinentIndex = 1,
                SettlementGuid = 701UL,
                Patrolled = true,
                PatrolledByEmpireBits = 1 << 2, // E2 is unmet
                DominantCultureEmpireIndex = 0
            };
            ViewerMapProjection.RestrictTerritoryContacts(view.Meta, unmetPatrolled);
            Assert(unmetPatrolled.Patrolled == true && unmetPatrolled.PatrolledByEmpireBits == null,
                "Bridge FoW guard must null unmet patroller bitmask while preserving Patrolled=true.");

            var plainOwned = new TerritoryCompleteState
            {
                TerritoryIndex = 2,
                OwnerEmpireIndex = 0,
                Name = "Etruria",
                ContinentIndex = 1,
                DominantCultureEmpireIndex = 0
            };

            view.Map.ExploredTerritories = new List<TerritoryCompleteState> { patrolledNewWorld, unmetPatrolled, plainOwned };

            string allTerrs = EnginePanelInspector.InspectPanel(view, "territories", null);
            string normalizedTerrs = allTerrs.Replace("\r\n", "\n");
            Assert(normalizedTerrs.Contains("### Terr#0 Latium | cityId=701 (City) [Claimed,PatrolledBy=E1]", StringComparison.Ordinal),
                $"Owned territory header must append FormatTerritoryStatusTag with PatrolledBy=E1 without the hidden continent flag:\n{allTerrs}");
            Assert(normalizedTerrs.Contains("### Terr#1 Sabinum | cityId=701 (City) [Patrolled]", StringComparison.Ordinal) &&
                   !normalizedTerrs.Contains("E2", StringComparison.Ordinal),
                $"Unmet patroller territory must fall back to bare [Patrolled] with zero E2 leak:\n{allTerrs}");
            Assert(normalizedTerrs.Contains("### Terr#2 Etruria | Settlement link unknown\n", StringComparison.Ordinal) &&
                   !normalizedTerrs.Contains("[]", StringComparison.Ordinal),
                $"Territory with empty status tag must not append trailing brackets:\n{allTerrs}");

            // PlayerPanelTests:125 parity: clearing KnownFameStandings never leaks unmet E2 contender.
            view.Meta.KnownFameStandings.Clear();
            view.Map.ExploredTerritories = new List<TerritoryCompleteState>
            {
                new() { TerritoryIndex = 0, OwnerEmpireIndex = 0, Name = "Home", HasHarbour = true, DominantCultureEmpireIndex = 0 }
            };
            view.CultureAndCivics.TerritoryCulturalSpheres.Add(new TerritoryBeliefDto
            {
                TerritoryIndex = 0, TurnsBeforeConversion = 2, ConversionDurationTurns = 8, ContestantCultureEmpireIndex = 2, CanBeInfluenced = true
            });
            string cleared = EnginePanelInspector.InspectPanel(view, "territories", null);
            Assert(!cleared.Contains("E2", StringComparison.Ordinal),
                $"Clearing KnownFameStandings must never leak unmet E2 in territories panel:\n{cleared}");
        });

        runTest("DeepR17D-2: BuildBattleReportPanelLines and military panel label Minor#4 (never E4) across Attacker/Defender/Units/Support and unify pre-tactical Confirmation/Unstack rounds", () =>
        {
            var view = BuildBaseView(seat: 0, majorCount: 4);

            // Row 0 battle proves view.Meta.WorldWidth is forwarded directly by BuildBattleReportPanelLines(battle, view).
            var battle = new BattleCompleteState
            {
                BattleGuid = 91041UL,
                BattleType = "Field",
                BattleState = "Confirmation",
                IsFinished = false,
                CurrentRound = -1,
                MaximumRoundCount = 3,
                BattleTileIndex = 13, // Row 0, Col 13
                BattleColumn = 13,
                BattleRow = 0,
                AttackerEmpireIndex = 4, // Unmet minor faction (#4 >= NumberOfMajorEmpires=4)
                DefenderEmpireIndex = 0,
                Report = new BattleReportDto
                {
                    Available = true,
                    SimulationBattleState = "Confirmation",
                    RoundCount = -1,
                    MaximumRoundPerTurn = 3,
                    AttackerEmpireIndex = 4,
                    DefenderEmpireIndex = 0,
                    AttackerTileIndex = 12, // (12,0)
                    DefenderTileIndex = 13, // (13,0)
                    Attacker = new BattleReportGroupDto
                    {
                        Role = "Attacker",
                        LeaderEmpireIndex = 4,
                        ThirdPartyReinforcementEmpireIndexes = new List<int> { 5 }
                    },
                    Units = new List<BattleReportUnitDto>
                    {
                        new()
                        {
                            BattleUnitGuid = 1001UL, UnitGuid = 2001UL, EmpireIndex = 4,
                            DefinitionName = "LandUnit_Era1_Common_Warrior", LocalizedName = "Warrior",
                            HealthRatio = 1f, AttackDamage = 18f, UnitsKilled = 0f, IsVisibleToViewer = true
                        },
                        new()
                        {
                            BattleUnitGuid = 1002UL, UnitGuid = 2002UL, EmpireIndex = 0,
                            DefinitionName = "LandUnit_Era1_Common_Scout", LocalizedName = "Scout",
                            HealthRatio = 0.8f, AttackDamage = 14f, UnitsKilled = 1f, IsVisibleToViewer = true
                        }
                    }
                }
            };
            view.Military.ActiveBattles.Add(battle);

            string directReport = string.Join("\n", V065FollowupRenderFacts.BuildBattleReportPanelLines(battle, view));
            string militaryPanel = EnginePanelInspector.InspectPanel(view, "military", null);

            foreach (var (label, rendered) in new[] { ("direct", directReport), ("military", militaryPanel) })
            {
                Assert(rendered.Contains("Attacker=Minor#4", StringComparison.Ordinal) &&
                       rendered.Contains("Defender=E0", StringComparison.Ordinal) &&
                       rendered.Contains("OriginalAttackerGroupThirdParties=[Minor#5]", StringComparison.Ordinal) &&
                       rendered.Contains("Minor#4:", StringComparison.Ordinal) &&
                       rendered.Contains("E0:", StringComparison.Ordinal) &&
                       !rendered.Contains("E4", StringComparison.Ordinal) &&
                       !rendered.Contains("E5", StringComparison.Ordinal),
                    $"{label} must format Minor #4/#5 as Minor#4/Minor#5 (never E4/E5) while keeping E0:\n{rendered}");
                Assert(rendered.Contains("Round=`unknown/3` (pre-tactical)", StringComparison.Ordinal) &&
                       !rendered.Contains("Rounds=`Unknown`", StringComparison.Ordinal),
                    $"{label} must unify pre-tactical Confirmation round display as Round=`unknown/3` (pre-tactical):\n{rendered}");
                Assert(rendered.Contains("InitHex: Atk=(12,0) Def=(13,0)", StringComparison.Ordinal),
                    $"{label} must resolve Row 0 InitHex coordinates using view.Meta.WorldWidth:\n{rendered}");
            }

            // Known minor faction appends trimmed name cleanly (still never E4).
            view.Diplomacy.KnownMinorFactions.Add(new MinorFactionRelationDto
            {
                MinorEmpireIndex = 4,
                Name = "  Caral  ",
                IsPeaceful = false
            });
            string namedMinorReport = string.Join("\n", V065FollowupRenderFacts.BuildBattleReportPanelLines(battle, view));
            Assert(namedMinorReport.Contains("Attacker=Minor#4(Caral)", StringComparison.Ordinal) &&
                   namedMinorReport.Contains("Minor#4(Caral):", StringComparison.Ordinal) &&
                   !namedMinorReport.Contains("E4", StringComparison.Ordinal),
                $"Known minor faction should format concisely with trimmed name as Minor#4(Caral):\n{namedMinorReport}");

            // Unstack & Deployment pre-tactical phases unify identically; Siege keeps Siege prep; active round preserves 0 and >0.
            battle.BattleState = "Unstack";
            battle.Report.SimulationBattleState = "Unstack";
            string unstackReport = string.Join("\n", V065FollowupRenderFacts.BuildBattleReportPanelLines(battle, view));
            Assert(unstackReport.Contains("Round=`unknown/3` (pre-tactical)", StringComparison.Ordinal),
                $"Pre-tactical Unstack must render Round=`unknown/3` (pre-tactical):\n{unstackReport}");

            battle.BattleState = "Deployment";
            battle.Report.SimulationBattleState = "Deployment";
            battle.Report.RoundCount = null;
            string deployReport = string.Join("\n", V065FollowupRenderFacts.BuildBattleReportPanelLines(battle, view));
            Assert(deployReport.Contains("Round=`unknown/3` (pre-tactical)", StringComparison.Ordinal),
                $"Pre-tactical Deployment with null RoundCount must render Round=`unknown/3` (pre-tactical):\n{deployReport}");

            battle.BattleState = "Siege";
            battle.Report.SimulationBattleState = "Siege";
            battle.Report.RoundCount = -1;
            battle.Report.MaximumRoundPerTurn = 18;
            string siegeReport = string.Join("\n", V065FollowupRenderFacts.BuildBattleReportPanelLines(battle, view));
            Assert(siegeReport.Contains("Siege prep (MaxRoundPerTurn=`18`)", StringComparison.Ordinal),
                $"Siege prep wording must remain preserved:\n{siegeReport}");

            battle.BattleState = "ContenderRound";
            battle.Report.SimulationBattleState = "ContenderRound";
            battle.Report.RoundCount = 0;
            battle.Report.MaximumRoundPerTurn = 3;
            string roundZeroReport = string.Join("\n", V065FollowupRenderFacts.BuildBattleReportPanelLines(battle, view));
            Assert(roundZeroReport.Contains("Rounds=`0` (MaxRoundPerTurn=`3`)", StringComparison.Ordinal),
                $"Active native RoundCount=0 must preserve Rounds=`0` (MaxRoundPerTurn=`3`):\n{roundZeroReport}");

            // External support actor labeling uses FormatBattleReportActorLabel as well (never E4 for minor index).
            var minorSeatView = BuildBaseView(seat: 4, majorCount: 4);
            var supportBattle = new BattleCompleteState
            {
                BattleGuid = 91042UL,
                BattleState = "ContenderRound",
                AttackerEmpireIndex = 4,
                DefenderEmpireIndex = 0,
                Report = new BattleReportDto
                {
                    Available = true,
                    SimulationBattleState = "ContenderRound",
                    RoundCount = 1,
                    MaximumRoundPerTurn = 3,
                    AttackerEmpireIndex = 4,
                    DefenderEmpireIndex = 0,
                    SupportRosterAvailable = true,
                    ExternalSupports = new List<BattleExternalSupportDto>
                    {
                        new()
                        {
                            EmpireIndex = 4, EntityGuid = 88100UL, SupportType = "Bombard",
                            UnitCount = 2, CombatStrength = 45f, CombatStrengthExact = 45m, IsVisibleToViewer = true
                        }
                    }
                }
            };
            string supportReport = string.Join("\n", V065FollowupRenderFacts.BuildBattleReportPanelLines(supportBattle, minorSeatView));
            Assert(supportReport.Contains("Bombard Minor#4:armyId=88100(Units=2,Str=45)", StringComparison.Ordinal) &&
                   !supportReport.Contains("E4", StringComparison.Ordinal),
                $"External support line must label minor empire 4 as Minor#4 (never E4):\n{supportReport}");

            // Preserve DeepRound08B:166-168 exact FormatBattleRoundTag contract.
            var unstackTag = new BattleCompleteState { BattleState = "Unstack", CurrentRound = -1, MaximumRoundCount = 5 };
            Assert(EnginePanelInspector.FormatBattleRoundTag(unstackTag) == "Round=`unknown/5`",
                $"DeepRound08B contract broken for FormatBattleRoundTag(Unstack): {EnginePanelInspector.FormatBattleRoundTag(unstackTag)}");

            // Preserve DeepRound16A 2-arg (battle, int) and 3-arg (battle, int, int) overloads.
            var legacyBattle = new BattleCompleteState
            {
                BattleGuid = 91043UL,
                BattleState = "Battle",
                BattleTileIndex = 5 * 76 + 13,
                BattleColumn = 13,
                BattleRow = 5,
                AttackerEmpireIndex = 0,
                DefenderEmpireIndex = 1,
                Report = new BattleReportDto
                {
                    Available = true,
                    SimulationBattleState = "Battle",
                    RoundCount = 1,
                    MaximumRoundPerTurn = 3,
                    AttackerEmpireIndex = 0,
                    DefenderEmpireIndex = 1,
                    AttackerTileIndex = 5 * 76 + 12,
                    DefenderTileIndex = 5 * 76 + 13
                }
            };
            string twoArg = string.Join("\n", V065FollowupRenderFacts.BuildBattleReportPanelLines(legacyBattle, 0));
            string threeArg = string.Join("\n", V065FollowupRenderFacts.BuildBattleReportPanelLines(legacyBattle, 0, 76));
            Assert(twoArg.Contains("Attacker=E0", StringComparison.Ordinal) &&
                   twoArg.Contains("InitHex: Atk=(12,5) Def=(13,5)", StringComparison.Ordinal) &&
                   threeArg == twoArg,
                $"DeepRound16A 2-arg and 3-arg BuildBattleReportPanelLines overloads must stay intact.\n2-arg:\n{twoArg}\n3-arg:\n{threeArg}");
        });

        runTest("DeepR17D-3: BattlePositionAndTelemetry.FormatVisibleBattleUnitsTag labels minor units as Minor#4 while keeping majors as E0", () =>
        {
            var view = BuildBaseView(seat: 0, majorCount: 4);
            var battle = new BattleCompleteState
            {
                BattleGuid = 92001UL,
                BattleType = "Field",
                BattleState = "ContenderRound",
                CurrentRound = 1,
                MaximumRoundCount = 3,
                BattleTileIndex = 5 * 76 + 11,
                BattleColumn = 11,
                BattleRow = 5,
                AttackerEmpireIndex = 0,
                DefenderEmpireIndex = 4,
                BattleUnits = new List<BattleUnitDto>
                {
                    new() { EmpireIndex = 0, State = "Idle", TileIndex = 5 * 76 + 10, Column = 10, Row = 5, IsVisibleToViewer = true },
                    new() { EmpireIndex = 4, State = "Idle", TileIndex = 5 * 76 + 11, Column = 11, Row = 5, IsVisibleToViewer = true },
                    new() { EmpireIndex = 5, State = "Hidden", TileIndex = 5 * 76 + 12, Column = 12, Row = 5, IsVisibleToViewer = false }
                }
            };
            view.Military.ActiveBattles.Add(battle);

            string tagWithView = EnginePanelInspector.FormatVisibleBattleUnitsTag(battle, view);
            string telemetryLine = EnginePanelInspector.FormatBattleTelemetryLine(battle, view);
            string militaryPanel = EnginePanelInspector.InspectPanel(view, "military", null);

            foreach (var (label, rendered) in new[] { ("tag", tagWithView), ("telemetry", telemetryLine), ("military", militaryPanel) })
            {
                Assert(rendered.Contains("E0:Idle@(10,5)", StringComparison.Ordinal) &&
                       rendered.Contains("Minor#4:Idle@(11,5)", StringComparison.Ordinal) &&
                       !rendered.Contains("E4:", StringComparison.Ordinal) &&
                       !rendered.Contains("Hidden", StringComparison.Ordinal),
                    $"{label} must render major unit as E0 and minor unit as Minor#4 without hidden units:\n{rendered}");
            }

            // Legacy 1-arg overload preserves fail-closed E{i} rendering without view.
            string legacyTag = EnginePanelInspector.FormatVisibleBattleUnitsTag(battle);
            Assert(legacyTag.Contains("E0:Idle@(10,5)", StringComparison.Ordinal) &&
                   !legacyTag.Contains("Hidden", StringComparison.Ordinal),
                $"Legacy 1-arg FormatVisibleBattleUnitsTag must remain intact:\n{legacyTag}");
        });

        runTest("DeepR17D-4: Strict line caps (V065FollowupRenderFacts.cs <= 975, Helpers <= 250 with zero static fields, all others <= 980) and zero LocalEmpire/EffectMapper", () =>
        {
            string root = FindRepoRoot();
            (string RelPath, int MaxLines, bool CheckForbidden)[] owned =
            {
                ("src/HumankindArena.CliHost/Panels/OwnedTerritories.cs", 980, true),
                ("src/HumankindArena.CliHost/Panels/V065FollowupRenderFacts.Helpers.cs", 250, true),
                ("src/HumankindArena.CliHost/Panels/V065FollowupRenderFacts.cs", 975, true),
                ("src/HumankindArena.CliHost/Panels/MilitaryAndDiplomacyPanels.Squadron.cs", 980, true),
                ("src/HumankindArena.CliHost/Panels/BattlePositionAndTelemetry.cs", 980, true),
                ("src/HumankindArena.Orchestrator/Tests/DeepRound17DR16ResidualPanelGapsTests.cs", 980, false)
            };

            foreach (var (relPath, maxLines, checkForbidden) in owned)
            {
                string fullPath = Path.Combine(root, relPath.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(fullPath), $"Missing Round 17D owned file: {relPath}");
                string[] lines = File.ReadAllLines(fullPath);
                Assert(lines.Length > 0 && lines.Length <= maxLines,
                    $"Owned file {relPath} has {lines.Length} lines (strict cap <= {maxLines}).");
                if (checkForbidden)
                {
                    string raw = string.Join("\n", lines);
                    Assert(!raw.Contains("LocalEmpire", StringComparison.OrdinalIgnoreCase) &&
                           !raw.Contains("EffectMapper", StringComparison.OrdinalIgnoreCase),
                        $"Owned file {relPath} must contain zero LocalEmpire or EffectMapper references.");
                }
            }

            string helpersRaw = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.CliHost", "Panels", "V065FollowupRenderFacts.Helpers.cs"));
            Assert(!helpersRaw.Contains("static readonly", StringComparison.Ordinal) &&
                   helpersRaw.Contains("public static partial class V065FollowupRenderFacts", StringComparison.Ordinal) &&
                   !Regex.IsMatch(helpersRaw, @"(?m)^\s*(?:public|private|internal|protected)\s+static\s+(?!partial\s+class\b)[^\r\n(]+;"),
                "V065FollowupRenderFacts.Helpers.cs must declare public static partial class V065FollowupRenderFacts with zero static fields.");
        });
    }
}
