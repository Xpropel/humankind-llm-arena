using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// Round 30 Track 2 (CliHost Tactical/Militia Unification, Besieged Queue Timing, Stability Target Header,
/// Native Patrol Rule, Air/Rules Polish &amp; Manuals) deterministic offline verification suite.
/// </summary>
public static class Round30CliHostTacticalMilitiaAndUx20Tests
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

    private static EmpireCompleteHumanView BuildLive0620View(int seat = 0, int turn = 93, int era = 2) =>
        new()
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.20", GameId = "r30_live_test", LoadId = "r30_load_1",
                EmpireIndex = seat, EmpireName = "Phoenicians", Turn = turn, SandboxFrame = 9800,
                WorldWidth = 76, WorldHeight = 43, WorldWrap = true, NumberOfMajorEmpires = 4,
                IsAlive = true, OwnFame = 3200f, OwnFameExact = 3200m, OwnFameRank = 0,
                FameLeaderboardEnabled = true, GameSpeedMultiplier = 1f,
                KnownFameStandings = new List<FameStandingDto>
                {
                    new() { EmpireIndex = 0, EmpireName = "Phoenicians", CurrentFactionName = "Civilization_Era2_Phoenicians", Fame = 3200f, FameExact = 3200m, EraIndex = era, Rank = 0, IsSelf = seat == 0, IsAlive = true },
                    new() { EmpireIndex = 1, EmpireName = "Babylonians", CurrentFactionName = "Civilization_Era2_Babylonians", Fame = 2900f, FameExact = 2900m, EraIndex = era, Rank = 1, IsSelf = seat == 1, IsAlive = true }
                }
            },
            EraAndCulture = new EraAndCultureState
            {
                CurrentEraIndex = era, CurrentEraName = $"Era{era}",
                CurrentFactionName = "Civilization_Era2_Phoenicians",
                CurrentFactionLocalizedName = "Phoenicians",
                AffinityOrientation = "Merchant",
                EraStarsEarned = 5, EraStarsRequired = era >= 6 ? 0 : 7, IsNextEraUnlocked = false,
                HistoricalFactionNames = new List<string> { "Civilization_Era0_Tribe", "Civilization_Era2_Phoenicians" }
            },
            Economy = new EconomyAndResourcesState
            {
                MoneyStock = 4000f, MoneyStockExact = 4000m, MoneyNet = 120f, MoneyNetExact = 120m,
                InfluenceStock = 2500f, InfluenceStockExact = 2500m, InfluenceNet = 80f, InfluenceNetExact = 80m,
                ResearchNet = 150f, ResearchNetExact = 150m, FaithTotal = 45f, FaithTotalExact = 45m,
                Stability = 64f, PublicOrderCrisisThreshold = 30f, PublicOrderEcstaticThreshold = 90f,
                CityCap = 4, CityCountingTowardCap = 2
            },
            CultureAndCivics = new CultureAndCivicsState { CivicEffectsPopulatedByBridge = true, AxesUnlocked = true },
            Diplomacy = new DiplomacyCompleteState { GrievanceViewerEmpireIndex = seat, ExpansionActive = true },
            EventsAndNotifications = new EventsAndNotificationsState { NarrativeListComplete = true },
            Map = new MapVisionState { HexTilesIncluded = true, ExploredTileCount = 400, VisibleTileCount = 180 }
        };

    public static void Register(Action<string, Action> run)
    {
        run("R30-T2-P0-1: Unified TryRenderOwnBattleUnitInspection & BattleTurnPanel live LandSpeed/NavalSpeed, cumulative battle history separation, HP sentinels, XP threshold, and fail-closed guards", () =>
        {
            OfficialEnglishLocalization.ResetLegacyMercuryDbForTest();
            long beforeLegacy = OfficialEnglishLocalization.LegacyMercuryDbAccessCount;

            var view = BuildLive0620View(seat: 0, turn: 93, era: 2);
            view.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 5001UL, OwnerEmpireIndex = 0, Column = 12, Row = 10, TileIndex = 10 * 76 + 12, TerritoryIndex = 1,
                Units = new List<UnitCompleteState>
                {
                    new()
                    {
                        UnitGuid = 6001UL, DefinitionName = "LandUnit_Era2_Common_Swordsmen", LocalizedName = "Swordsmen",
                        HealthRatio = 0.75f, MovementRatio = 1f, VeterancyLevel = 2f, Experience = 24f,
                        OwnCondition = new OwnUnitConditionDto
                        {
                            ExperienceToNextLevelExact = 16m, ExperienceThresholdExact = 40m, IsMaxVeterancyLevel = false
                        }
                    }
                }
            });

            var battle = new BattleCompleteState
            {
                BattleGuid = 93001UL, BattleType = "Siege", BattleState = "ContenderRound",
                CurrentRound = 2, MaximumRoundCount = 6, BattleColumn = 10, BattleRow = 10, BattleTileIndex = 10 * 76 + 10,
                AttackerEmpireIndex = 1, DefenderEmpireIndex = 0, EmpirePlayingIndex = 1,
                ViewerTurn = new BattleViewerTurnDto
                {
                    EmpireIndex = 0, ViewerRole = "Defender", OwnGroupRole = "Defender", BattleState = "ContenderRound",
                    CurrentTurn = 93, PlayerControlEnabled = true, OwnContenderVerified = true
                },
                BattleUnits = new List<BattleUnitDto>
                {
                    // Own regular unit: HealthRatio sentinel (-1f) on report falls back to 0.75f here; stale prior-round flags while opponent E1 acts
                    new()
                    {
                        EmpireIndex = 0, OwnBattleUnitGuid = 7101UL, DefinitionName = "LandUnit_Era2_Common_Swordsmen",
                        LocalizedName = "Swordsmen", State = "Deployed", TileIndex = 10 * 76 + 10, Column = 10, Row = 10,
                        IsVisibleToViewer = false, CombatHealthRatio = 0.75f, OwnActionDoneInBattleFlags = "HasMoved|HasAttacked"
                    },
                    // Own unit with invalid HP on both sources (-1f and NaN) -> HP=Unknown
                    new()
                    {
                        EmpireIndex = 0, OwnBattleUnitGuid = 7102UL, DefinitionName = "LandUnit_Era2_Common_Archers",
                        LocalizedName = "Archers", State = "Reserve", TileIndex = -1, Column = -1, Row = -1,
                        IsVisibleToViewer = false, CombatHealthRatio = -1f, OwnActionDoneInBattleFlags = ""
                    },
                    // Own history without a report has no current-round reading.
                    new()
                    {
                        EmpireIndex = 0, OwnBattleUnitGuid = 7103UL, DefinitionName = "Unit_Spearman",
                        LocalizedName = "Spearman", State = "Idle", TileIndex = 10 * 76 + 11, Column = 11, Row = 10,
                        IsVisibleToViewer = false, CombatHealthRatio = 0.8f, OwnActionDoneInBattleFlags = "HasMoved"
                    },
                    // Foreign unit -> must fail closed (null)
                    new()
                    {
                        EmpireIndex = 1, OwnBattleUnitGuid = 7999UL, DefinitionName = "LandUnit_Era2_Common_Swordsmen",
                        LocalizedName = "Enemy Swordsmen", State = "Deployed", TileIndex = 10 * 76 + 13, Column = 13, Row = 10,
                        IsVisibleToViewer = true, CombatHealthRatio = 1f
                    }
                },
                Report = new BattleReportDto
                {
                    Available = true, RoundCount = 2,
                    Units = new List<BattleReportUnitDto>
                    {
                        new()
                        {
                            EmpireIndex = 0, BattleUnitGuid = 7101UL, UnitGuid = 6001UL, ArmyGuid = 5001UL,
                            DefinitionName = "LandUnit_Era2_Common_Swordsmen", LocalizedName = "Swordsmen",
                            UnitClassName = "Melee", BattleUnitState = "Deployed",
                            TileIndex = 10 * 76 + 10, Column = 10, Row = 10,
                            HealthRatio = -1f, CombatStrengthExact = 32m, CanMove = false, CanAttack = false,
                            IsVisibleToViewer = true,
                            ViewerTurn = new BattleViewerUnitTurnDto
                            {
                                MovementRatio = 1f, LandSpeed = 6, NavalSpeed = 4, AttackRange = 1f, VisionRange = 2f,
                                VeterancyLevel = 2f, IsTurnFinished = false, IsDeployedAndIdle = true,
                                OwnRoundActions = new EngineFlags { MaskHex = "0x0", Names = Array.Empty<string>() }
                            }
                        },
                        new()
                        {
                            EmpireIndex = 0, BattleUnitGuid = 7102UL, UnitGuid = 0UL, ArmyGuid = 0UL,
                            DefinitionName = "LandUnit_Era2_Common_Archers", LocalizedName = "Archers",
                            UnitClassName = "Ranged", BattleUnitState = "Reserve",
                            TileIndex = -1, Column = -1, Row = -1,
                            HealthRatio = float.NaN, CanMove = false, CanAttack = true,
                            IsVisibleToViewer = false,
                            ViewerTurn = new BattleViewerUnitTurnDto
                            {
                                OwnRoundActions = new EngineFlags { MaskHex = "0x1", Names = new[] { "HasMoved" } }
                            }
                        },
                        new()
                        {
                            EmpireIndex = 1, BattleUnitGuid = 7999UL, UnitGuid = 0UL, ArmyGuid = 8888UL,
                            DefinitionName = "LandUnit_Era2_Common_Swordsmen", LocalizedName = "Enemy Swordsmen",
                            BattleUnitState = "Deployed", IsVisibleToViewer = true
                        }
                    }
                }
            };
            view.Military.ActiveBattles.Add(battle);

            string? card7101 = EnginePanelInspector.TryRenderOwnBattleUnitInspection(view, 7101UL);
            Assert(card7101 != null, "Own tactical unit 7101 must render.");
            Assert(card7101!.Contains("Round=2/6", StringComparison.Ordinal) &&
                   card7101.Contains("HP=75%", StringComparison.Ordinal) &&
                   !card7101.Contains("-100%", StringComparison.Ordinal) &&
                   card7101.Contains("LandSpeed=6, NavalSpeed=4", StringComparison.Ordinal) &&
                   card7101.Contains("HasMoved=`False`, HasAttacked=`False`, CanMove=`False`, CanAttack=`False`", StringComparison.Ordinal) &&
                   card7101.Contains("- Battle history (cumulative)=HasMoved|HasAttacked.", StringComparison.Ordinal) &&
                   !card7101.Contains("PriorRoundActionFlags=", StringComparison.Ordinal) &&
                   !card7101.Contains("- ActionDoneInBattleFlags=", StringComparison.Ordinal) &&
                   card7101.Contains("XP=24, XPToNextLevel=16 (next threshold 40)", StringComparison.Ordinal) &&
                   card7101.Contains("- Live preview pointer: use strategic unit:6001 (or live bridge veterancy:6001 / unit_props:6001); tactical [bu=7101] is not accepted by live veterancy/unit_props.", StringComparison.Ordinal) &&
                   card7101.Contains("view_panel(tab=\"military\", targetId=\"battle:93001\")", StringComparison.Ordinal) &&
                   !card7101.Contains("tab=\"battle\"", StringComparison.Ordinal),
                $"Unified tactical unit card 7101 contract failed:\n{card7101}");

            string? card7102 = EnginePanelInspector.TryRenderOwnBattleUnitInspection(view, 7102UL);
            Assert(card7102 != null &&
                   card7102.Contains("HP=Unknown", StringComparison.Ordinal) &&
                   card7102.Contains("HasMoved=`True`, HasAttacked=`False`, CanMove=`False`, CanAttack=`True`", StringComparison.Ordinal) &&
                   card7102.Contains("Militia", StringComparison.Ordinal),
                $"Unified tactical unit card 7102 (NaN/-1f HP + ArmyGuid=0 militia) failed:\n{card7102}");

            string? card7103 = EnginePanelInspector.TryRenderOwnBattleUnitInspection(view, 7103UL);
            Assert(card7103 != null &&
                   card7103.Contains("HP=80%", StringComparison.Ordinal) &&
                   card7103.Contains("Battle history (cumulative)=HasMoved.", StringComparison.Ordinal) &&
                   card7103.Contains("HasMoved=`Unknown`, HasAttacked=`Unknown`", StringComparison.Ordinal),
                $"bu-only tactical unit 7103 fallback failed:\n{card7103}");

            // BattleTurnPanel roster must also emit live LandSpeed/NavalSpeed
            string roster = EnginePanelInspector.InspectPanel(view, "military", "battle:93001:roster");
            Assert(roster.Contains("LandSpeed=6 NavalSpeed=4", StringComparison.Ordinal),
                $"battle:<id>:roster must render live LandSpeed/NavalSpeed:\n{roster}");

            // Fail-closed: foreign unit
            Assert(EnginePanelInspector.TryRenderOwnBattleUnitInspection(view, 7999UL) == null,
                "Foreign tactical unit 7999 must return null fail-closed.");

            // Fail-closed: non-participant battle
            var thirdPartyView = BuildLive0620View(seat: 2, turn: 93, era: 2);
            thirdPartyView.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 93002UL, BattleState = "ContenderRound", AttackerEmpireIndex = 0, DefenderEmpireIndex = 1,
                BattleUnits = new List<BattleUnitDto> { new() { EmpireIndex = 2, OwnBattleUnitGuid = 7101UL, State = "Idle" } }
            });
            Assert(EnginePanelInspector.TryRenderOwnBattleUnitInspection(thirdPartyView, 7101UL) == null,
                "Non-participant battle must return null fail-closed.");

            // Fail-closed: multi-battle ambiguity
            view.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 93009UL, BattleState = "ContenderRound", AttackerEmpireIndex = 0, DefenderEmpireIndex = 1,
                BattleUnits = new List<BattleUnitDto> { new() { EmpireIndex = 0, OwnBattleUnitGuid = 7101UL, State = "Idle" } }
            });
            Assert(EnginePanelInspector.TryRenderOwnBattleUnitInspection(view, 7101UL) == null,
                "Tactical unit matching >1 active battle must return null fail-closed.");

            // Direct parity with Round28Platform:595-616 & Round29Platform:222-235 when LiveUnitPanel delegates to TryRenderOwnBattleUnitInspection
            var platformView = BuildLive0620View(seat: 1, turn: 40, era: 2);
            platformView.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 9001UL, BattleState = "ContenderRound", CurrentRound = 2, MaximumRoundCount = 6,
                AttackerEmpireIndex = 1, DefenderEmpireIndex = 2,
                BattleUnits = new List<BattleUnitDto>
                {
                    new() { OwnBattleUnitGuid = 7701UL, EmpireIndex = 1, DefinitionName = "Unit_Spearman", LocalizedName = "Spearman", Column = 5, Row = 6, TileIndex = 65, CombatHealthRatio = 0.8f, OwnActionDoneInBattleFlags = "HasMoved", State = "Idle" },
                    new() { OwnBattleUnitGuid = 7799UL, EmpireIndex = 2, DefinitionName = "Unit_Enemy", LocalizedName = "Enemy Knight", Column = 6, Row = 6, CombatHealthRatio = 1f }
                },
                Report = new BattleReportDto
                {
                    Units = new List<BattleReportUnitDto>
                    {
                        new() { BattleUnitGuid = 7702UL, EmpireIndex = 1, ArmyGuid = 0UL, DefinitionName = "Unit_Militia", LocalizedName = "City Militia", UnitClassName = "Melee", Column = 4, Row = 5, TileIndex = 54, HealthRatio = 0.5f, CombatStrength = 24f, CanMove = true, CanAttack = true, BattleUnitState = "Idle" },
                        new() { BattleUnitGuid = 7798UL, EmpireIndex = 2, DefinitionName = "Unit_EnemyArcher", LocalizedName = "Enemy Archer", Column = 7, Row = 7, HealthRatio = 1f }
                    }
                }
            });
            string? plat7701 = EnginePanelInspector.TryRenderOwnBattleUnitInspection(platformView, 7701UL);
            string? plat7702 = EnginePanelInspector.TryRenderOwnBattleUnitInspection(platformView, 7702UL);
            Assert(plat7701 != null &&
                   plat7701.Contains("[bu=7701]", StringComparison.Ordinal) &&
                   plat7701.Contains("9001", StringComparison.Ordinal) &&
                   plat7701.Contains("Battle history (cumulative)=HasMoved.", StringComparison.Ordinal) &&
                   plat7701.Contains("HasMoved=`Unknown`, HasAttacked=`Unknown`", StringComparison.Ordinal) &&
                   !plat7701.Contains("HasMoved=`True`", StringComparison.Ordinal) &&
                   plat7701.Contains("view_panel(tab=\"military\", targetId=\"battle:9001\")", StringComparison.Ordinal) &&
                   !plat7701.Contains("tab=\"battle\"", StringComparison.Ordinal),
                $"Round28Platform/LiveUnitPanel delegation contract failed for 7701:\n{plat7701}");
            Assert(plat7702 != null &&
                   plat7702.Contains("[bu=7702]", StringComparison.Ordinal) &&
                   plat7702.Contains("Militia", StringComparison.Ordinal) &&
                   plat7702.Contains("Melee", StringComparison.Ordinal) &&
                   plat7702.Contains("CanMove=`True`, CanAttack=`True`", StringComparison.Ordinal),
                $"Round28Platform/LiveUnitPanel delegation contract failed for 7702:\n{plat7702}");
            Assert(EnginePanelInspector.TryRenderOwnBattleUnitInspection(platformView, 7799UL) == null &&
                   EnginePanelInspector.TryRenderOwnBattleUnitInspection(platformView, 7798UL) == null,
                "Round28Platform foreign 7799/7798 must fail closed.");

            Assert(!OfficialEnglishLocalization.IsLegacyMercuryDbLoaded &&
                   OfficialEnglishLocalization.LegacyMercuryDbAccessCount == beforeLegacy,
                "R30-T2-P0-1 must never touch LegacyMercuryDb on live 0.6.20.");
        });

        run("R30-T2-P0-2: Read-only virtual militia/garrison battle army card (armyId=5066) + strict fail-closed foreign/unknown/strategic/ambiguous guards + Native Previews clarification", () =>
        {
            var view = BuildLive0620View(seat: 0, turn: 93, era: 2);
            view.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 5001UL, OwnerEmpireIndex = 0, Column = 12, Row = 10, TileIndex = 10 * 76 + 12, TerritoryIndex = 1,
                Units = new List<UnitCompleteState>
                {
                    new() { UnitGuid = 6001UL, DefinitionName = "LandUnit_Era2_Common_Swordsmen", LocalizedName = "Swordsmen", HealthRatio = 1f, MovementRatio = 1f }
                }
            });
            view.Military.ActiveSieges.Add(new SiegeSummaryDto
            {
                SiegeGuid = 93000UL, BattleGuid = 93001UL, SettlementGuid = 801UL, SettlementName = "Sidon",
                Column = 10, Row = 10, BesiegerEmpireIndex = 1, DefenderEmpireIndex = 0, ViewerRole = "Defender",
                SiegeState = "Siege", CurrentMilitiaCount = 4, MilitiaMaximumSize = 4f,
                MilitiaFatigueStock = 25f, MilitiaFatigueMax = 100f, MilitiaFatigueNet = 10f,
                SiegeDataSource = "Merged", IsVisibleToViewer = true
            });
            view.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 93001UL, BattleType = "Siege", BattleState = "ContenderRound",
                CurrentRound = 1, MaximumRoundCount = 3, AttackerEmpireIndex = 1, DefenderEmpireIndex = 0,
                BattleUnits = new List<BattleUnitDto>
                {
                    new() { EmpireIndex = 0, OwnBattleUnitGuid = 7102UL, CombatHealthRatio = 0.9f, State = "Deployed", Column = 10, Row = 10, TileIndex = 770 },
                    new() { EmpireIndex = 0, OwnBattleUnitGuid = 7103UL, CombatHealthRatio = 1f, State = "Deployed", Column = 11, Row = 10, TileIndex = 771 }
                },
                Report = new BattleReportDto
                {
                    Available = true, RoundCount = 1,
                    Units = new List<BattleReportUnitDto>
                    {
                        new()
                        {
                            EmpireIndex = 0, BattleUnitGuid = 7102UL, UnitGuid = 0UL, ArmyGuid = 5066UL,
                            DefinitionName = "Militia_Era2", LocalizedName = "Peasant Levy", UnitClassName = "Melee",
                            Column = 10, Row = 10, TileIndex = 770, HealthRatio = 0.9f, CombatStrengthExact = 22m,
                            IsVisibleToViewer = true,
                            ViewerTurn = new BattleViewerUnitTurnDto
                            {
                                LandSpeed = 4, NavalSpeed = 3, VeterancyLevel = 1f, IsTurnFinished = false,
                                OwnRoundActions = new EngineFlags { MaskHex = "0x0", Names = Array.Empty<string>() }
                            }
                        },
                        new()
                        {
                            EmpireIndex = 0, BattleUnitGuid = 7103UL, UnitGuid = 0UL, ArmyGuid = 5066UL,
                            DefinitionName = "Militia_Era2", LocalizedName = "Peasant Levy", UnitClassName = "Melee",
                            Column = 11, Row = 10, TileIndex = 771, HealthRatio = 1f, CombatStrengthExact = 22m,
                            IsVisibleToViewer = true,
                            ViewerTurn = new BattleViewerUnitTurnDto
                            {
                                LandSpeed = 4, NavalSpeed = 3, VeterancyLevel = 0f, IsTurnFinished = true,
                                OwnRoundActions = new EngineFlags { MaskHex = "0x3", Names = new[] { "HasMoved", "HasAttacked" } }
                            }
                        },
                        new()
                        {
                            EmpireIndex = 1, BattleUnitGuid = 7999UL, UnitGuid = 0UL, ArmyGuid = 81UL,
                            DefinitionName = "Militia_Era2", LocalizedName = "Foreign Levy", IsVisibleToViewer = true
                        }
                    }
                }
            });

            string? direct = EnginePanelInspector.TryRenderOwnVirtualBattleArmyInspection(view, 5066UL);
            string viaPanel = EnginePanelInspector.InspectPanel(view, "military", "5066");
            Assert(direct != null && viaPanel == direct, $"Virtual battle army 5066 must render identically via InspectPanel:\n{viaPanel}");
            Assert(direct!.Contains("## Virtual Garrison / Militia Battle Army #5066 (Read-Only) | battleId=93001 (Siege, State=ContenderRound, Round 1/3)", StringComparison.Ordinal) &&
                   direct.Contains("not a strategic `OwnArmies` entity", StringComparison.Ordinal) &&
                   direct.Contains("battle_command", StringComparison.Ordinal) &&
                   direct.Contains("City=`Sidon` (cityId=801)", StringComparison.Ordinal) &&
                   direct.Contains("Militia=`4/4`", StringComparison.Ordinal) &&
                   direct.Contains("DefenderFatigue=`25/100`", StringComparison.Ordinal) &&
                   direct.Contains("[bu=7102]", StringComparison.Ordinal) &&
                   direct.Contains("Peasant Levy", StringComparison.Ordinal) &&
                   direct.Contains("Class=Melee", StringComparison.Ordinal) &&
                   direct.Contains("@ (10,10)", StringComparison.Ordinal) &&
                   direct.Contains("HP=90%", StringComparison.Ordinal) &&
                   direct.Contains("Strength=22", StringComparison.Ordinal) &&
                   direct.Contains("LandSpeed=4, NavalSpeed=3", StringComparison.Ordinal) &&
                   direct.Contains("Veterancy=1", StringComparison.Ordinal) &&
                   direct.Contains("OwnRoundActions=none (0x0)", StringComparison.Ordinal) &&
                   direct.Contains("TurnFinished=False", StringComparison.Ordinal) &&
                   direct.Contains("[bu=7103]", StringComparison.Ordinal) &&
                   direct.Contains("TurnFinished=True", StringComparison.Ordinal) &&
                   direct.Contains("battle:93001", StringComparison.Ordinal) &&
                   direct.Contains("battle:93001:roster", StringComparison.Ordinal) &&
                   direct.Contains("unit:7102", StringComparison.Ordinal) &&
                   !direct.Contains("Foreign Levy", StringComparison.Ordinal),
                $"Virtual garrison card #5066 missing required fields:\n{direct}");

            // Third-party siege must never leak siege full fields
            view.Military.ActiveSieges[0].ViewerRole = "ThirdPartyVisible";
            string? noThirdPartySiege = EnginePanelInspector.TryRenderOwnVirtualBattleArmyInspection(view, 5066UL);
            Assert(noThirdPartySiege != null && !noThirdPartySiege.Contains("Linked Siege:", StringComparison.Ordinal),
                $"ThirdPartyVisible siege must not be exposed on virtual army card:\n{noThirdPartySiege}");

            // Strict fail-closed rejections
            Assert(EnginePanelInspector.TryRenderOwnVirtualBattleArmyInspection(view, 0UL) == null &&
                   EnginePanelInspector.TryRenderOwnVirtualBattleArmyInspection(view, 5001UL) == null &&
                   EnginePanelInspector.TryRenderOwnVirtualBattleArmyInspection(view, 81UL) == null &&
                   EnginePanelInspector.TryRenderOwnVirtualBattleArmyInspection(view, 9999UL) == null,
                "0, strategic OwnArmies ID, foreign battle army 81, and unknown 9999 must all return null.");
            string miss = EnginePanelInspector.InspectPanel(view, "military", "9999");
            Assert(miss.Contains("No matching own army", StringComparison.Ordinal) &&
                   EnginePanelInspector.InspectPanel(view, "military", "81") == miss &&
                   EnginePanelInspector.InspectPanel(view, "military", "0") == miss &&
                   EnginePanelInspector.InspectPanel(view, "military", "oops") == miss,
                "Foreign/zero/malformed army selectors must still return 'No matching own army...'.");

            // Military overview Native Previews clarifies strategicUnitId for unit_props/veterancy
            string overview = EnginePanelInspector.InspectPanel(view, "military", null);
            Assert(overview.Contains("\"unit_props:<strategicUnitId>\" (live bridge) | \"veterancy:<strategicUnitId>\" (live bridge; strategic OwnArmies ID, not tactical [bu=<id>])", StringComparison.Ordinal),
                $"Military overview Native Previews must clarify strategicUnitId vs tactical [bu=<id>]:\n{overview}");
        });

        run("R30-T2-P1-1: Besieged city applies Besieged & Turns=null to queued rows (QueueIndex >= 0) while preserving QueueIndex==0 exact observation", () =>
        {
            var view = BuildLive0620View(seat: 0, turn: 93, era: 2);
            var city = new SettlementCompleteState
            {
                SettlementGuid = 801UL, Name = "Sidon", Status = "City", CityFlags = "Capital, Besieged",
                Column = 10, Row = 10, TileIndex = 770, MainTerritoryIndex = 1, AttachedTerritoryIndices = new() { 1 },
                Yields = new FimsDto { Industry = 60f },
                ConstructionQueue = new List<QueuedConstructionDto>
                {
                    new()
                    {
                        QueueIndex = 0, DefinitionName = "Extension_Base_Food", LocalizedName = "Farmers Quarter",
                        ProductionCostExact = 300m, InvestedProductionExact = 180m,
                        Presentation = new() { Started = true, RemainingProductionTurns = 2, ProductionTurns = 5, ProductionGainExact = 60m, ConstructionQueueFrame = 100 }
                    },
                    new()
                    {
                        QueueIndex = 1, DefinitionName = "LandUnit_Era2_Common_Archers", LocalizedName = "Archers",
                        ProductionCostExact = 60m, InvestedProductionExact = 0m,
                        Presentation = new() { Started = false, RemainingProductionTurns = 1, ProductionTurns = 1, ProductionGainExact = 60m, ConstructionQueueFrame = 100 }
                    },
                    new()
                    {
                        QueueIndex = 2, DefinitionName = "LandUnit_Era2_Common_Swordsmen", LocalizedName = "Swordsmen",
                        ProductionCostExact = 90m, InvestedProductionExact = 0m
                    }
                }
            };
            view.Settlements.Add(city);

            var t0 = ConstructionQueueTiming.For(city.ConstructionQueue[0], city, view);
            var t1 = ConstructionQueueTiming.For(city.ConstructionQueue[1], city, view);
            var t2 = ConstructionQueueTiming.For(city.ConstructionQueue[2], city, view);

            Assert(t0.Besieged && t0.Turns == null &&
                   t0.Observation == " [besieged — city production paused/uncertain while under siege; pre-siege UI quote=2t incl. reserve]",
                $"QueueIndex==0 besieged observation must remain unchanged: '{t0.Observation}'");
            Assert(t1.Besieged && t1.Turns == null && t1.Duration == "?" &&
                   t1.Observation == " [besieged — queued behind paused production while under siege; pre-siege UI quote=1t]",
                $"QueueIndex==1 besieged timing mismatch: Turns={t1.Turns}, Obs='{t1.Observation}'");
            Assert(t2.Besieged && t2.Turns == null && t2.Duration == "?" &&
                   t2.Observation == " [besieged — queued behind paused production while under siege]",
                $"QueueIndex==2 (no UI quote) besieged timing mismatch: Turns={t2.Turns}, Obs='{t2.Observation}'");

            string prog1 = BuyoutLedger.NativeProgress(city.ConstructionQueue[1], t1);
            Assert(prog1.Contains("besieged — queued behind paused production while under siege; pre-siege UI quote=1t", StringComparison.Ordinal) &&
                   !prog1.Contains("· remaining 1t", StringComparison.Ordinal),
                $"BuyoutLedger.NativeProgress must emit besieged observation on QueueIndex>0 instead of '· remaining 1t':\n{prog1}");

            string cityPanel = EnginePanelInspector.InspectPanel(view, "cities", "801:queue");
            Assert(!cityPanel.Contains("(~1t, Cumul ~?t", StringComparison.Ordinal) &&
                   cityPanel.Contains("[1]` Archers", StringComparison.Ordinal) &&
                   cityPanel.Contains("besieged — queued behind paused production while under siege; pre-siege UI quote=1t", StringComparison.Ordinal),
                $"Besieged city queue panel must never print contradictory (~1t, Cumul ~?t) for [1] Archers:\n{cityPanel}");
        });

        run("R30-T2-P1-2: Target Stability Breakdown drift header & StabilityBreakdownFormatter native drift rate from LiveMeasures (zero hardcoded numbers)", () =>
        {
            var view = BuildLive0620View(seat: 0, turn: 93, era: 2);
            var city = new SettlementCompleteState
            {
                SettlementGuid = 801UL, Name = "Sidon", Status = "City", IsCapital = true,
                Column = 10, Row = 10, TileIndex = 770, MainTerritoryIndex = 1, AttachedTerritoryIndices = new() { 1 },
                StabilityCurrent = 51f, StabilityTarget = 10f,
                CurrentPublicOrderState = "Contentment", TargetPublicOrderState = "Unrest",
                IsInCrisis = false,
                LiveMeasures = new SettlementLiveMeasuresDto
                {
                    IsInCrisis = false, PublicOrderMinimum = 0f, PublicOrderMaximum = 100f,
                    NativePublicOrderGainPoints = -5m
                },
                StabilityTooltipBreakdown = new List<PropertyBreakdownLineDto>
                {
                    new() { Label = "Base", GainExact = 40m, BaseValue = "Standard" },
                    new() { Label = "from District", GainExact = -30m, BaseValue = "Standard" }
                }
            };
            view.Settlements.Add(city);

            string panel = EnginePanelInspector.InspectPanel(view, "cities", "801");
            Assert(panel.Contains("Stability=51% -> target 10% (now -> target: `Contentment` -> `Unrest`, drift -5/t, UI crisis=False)", StringComparison.Ordinal) &&
                   panel.Contains("- **Stability Breakdown (Target; Uncapped=`10%`; Current drifts toward Target each turn)**:", StringComparison.Ordinal),
                $"Cities panel must render native drift rate and Target/drift stability breakdown header:\n{panel}");

            // Equal Current == Target omits drift
            city.StabilityCurrent = 10f;
            string equalPanel = EnginePanelInspector.InspectPanel(view, "cities", "801");
            Assert(!equalPanel.Contains(", drift ", StringComparison.Ordinal),
                $"When Current == Target, stability header must omit drift:\n{equalPanel}");

            // Null NativePublicOrderGainPoints omits drift (no fabricated drift rate)
            city.StabilityCurrent = 51f;
            city.LiveMeasures.NativePublicOrderGainPoints = null;
            string nullDriftPanel = EnginePanelInspector.InspectPanel(view, "cities", "801");
            Assert(nullDriftPanel.Contains("Stability=51% -> target 10% (now -> target: `Contentment` -> `Unrest`, UI crisis=False)", StringComparison.Ordinal) &&
                   !nullDriftPanel.Contains(", drift ", StringComparison.Ordinal),
                $"When NativePublicOrderGainPoints is null, drift must be omitted:\n{nullDriftPanel}");
        });

        run("R30-T2-P1-3 & P2-1 & Hygiene: Native IL air patrol rule (FieldOperationsPanel + Manuals 03 & 06), AirProduction comma & buildable air unit wording, offline rules:pollution, line caps <=970, manuals <=807c & zero secrets", () =>
        {
            var view = BuildLive0620View(seat: 0, turn: 356, era: 6);
            int airTile = 24 * 76 + 6;
            view.Military.AirportTileIndices.Add(airTile);
            view.Military.OwnSquadrons.Add(new SquadronCompleteState
            {
                SquadronGuid = 44001UL, OwnerEmpireIndex = 0, Column = 6, Row = 24, TileIndex = airTile,
                SquadronState = "Idle", UnitCount = 1, OwnRosterVerified = true,
                Units = new List<UnitCompleteState>
                {
                    new() { UnitGuid = 101UL, DefinitionName = "AirUnit_Era6_Common_MultiRoleFighters", HealthRatio = 1f, MovementRatio = 1f, IsPatrolling = true }
                }
            });
            for (int c = 1; c <= 4; c++)
            {
                var city = new SettlementCompleteState
                {
                    SettlementGuid = (ulong)(900 + c), Name = c == 1 ? "Gothiscandza" : $"City{c}", Status = "City", MainTerritoryIndex = c,
                    AvailableConstructions = new List<AvailableConstructionDto>
                    {
                        new() { DefinitionName = "Extension_Base_Airfield", Category = "Air", IsPositionable = true, IsAvailable = true, ValidPlacementTilesTotalCount = 0, ValidPlacementTilesTruncated = false, ProductionCostExact = 844m },
                        new() { DefinitionName = "AirUnit_Era6_Common_MultiRoleFighters", Category = "Air", IsPositionable = false, IsAvailable = c == 1, FailureFlags = c == 1 ? "None" : "NoAirSpawnPointAvailable", ProductionCostExact = 900m }
                    }
                };
                if (c == 1)
                {
                    city.Districts.Add(new DistrictCompleteState { DistrictGuid = 9901UL, DefinitionName = "Extension_Base_Airfield", DistrictType = "Extension", TileIndex = airTile, Column = 6, Row = 24, Status = "Normal" });
                    city.UnitSpawnSlots.Add(new UnitSpawnSlotDto { UnitSpawnType = "Air", HasSpawnPoint = true, TileIndex = airTile });
                }
                view.Settlements.Add(city);
            }

            string airPanel = EnginePanelInspector.InspectPanel(view, "military", "air");
            Assert(airPanel.Contains("`patrol(enabled=false)` zeroes MovementRatio=0 for this turn", StringComparison.Ordinal) &&
                   airPanel.Contains("patrolling units at 100% Movement can execute fly_to/split/merge/air_strike DIRECTLY without calling patrol=false first", StringComparison.Ordinal),
                $"FieldOperationsPanel military:air footer must document exact native IL patrol-off MovementRatio=0 rule:\n{airPanel}");
            Assert(airPanel.Contains("Extension_Base_Airfield (1 already built @ (6,24), 0 tiles for an additional copy, Ind=844)", StringComparison.Ordinal) &&
                   airPanel.Contains("Buildable air unit (ready to queue here): AirUnit_Era6_Common_MultiRoleFighters", StringComparison.Ordinal),
                $"AirProduction must replace nested '; ' with ', ' and clarify single buildable air unit in Gothiscandza:\n{airPanel}");

            // Offline rules:pollution note clarity
            view.Economy.PollutionEnabled = true;
            view.LateSocietyEconomy = new LateSocietyEconomyTelemetryDto
            {
                ViewerEmpireIndex = 0, Turn = 356, SandboxFrame = 9800,
                ClimateAndTimeline = new ClimateAndTimelineDto
                {
                    IsPollutionDisabled = false, HasWorldPollutionStarted = true,
                    AtmospherePollutionLevel = 0, AtmospherePollutionLevelName = "Low", AtmospherePollutionStatusName = "Polluted",
                    AtmospherePollutionTiers = new List<AtmospherePollutionTierDto>
                    {
                        new() { Level = 0, LevelName = "Low", ThresholdExact = 5000m, StatusName = "Polluted" }
                    }
                }
            };
            string rulesPolOffline = CurrentRulesPanel.Format(view, null, null, "pollution");
            Assert(rulesPolOffline.Contains("Effective scaled atmosphere tiers and live stock/net above come from the turn snapshot", StringComparison.Ordinal) &&
                   rulesPolOffline.Contains("rulebook-only fields", StringComparison.Ordinal) &&
                   rulesPolOffline.Contains("unavailable", StringComparison.Ordinal),
                $"Offline rules:pollution note must distinguish turn-snapshot tiers from rulebook-only fields:\n{rulesPolOffline}");

            // Manuals 03 & 06 sync and strict <= 807 chars/line across ALL manuals
            string root = FindRepoRoot();
            string m03 = File.ReadAllText(Path.Combine(root, "manuals", "03_military_movement_and_combat_commander.md"));
            string m06 = File.ReadAllText(Path.Combine(root, "manuals", "06_action_tools_and_protocol_reference.md"));
            Assert(m03.Contains("patrol(enabled=false)", StringComparison.Ordinal) &&
                   m03.Contains("MovementRatio=0", StringComparison.Ordinal) &&
                   m03.Contains("without calling `patrol=false` first", StringComparison.Ordinal),
                "manuals/03 must document the exact native IL patrol-off MovementRatio=0 rule.");
            Assert(m06.Contains("patrol(enabled=false)", StringComparison.Ordinal) &&
                   m06.Contains("MovementRatio=0", StringComparison.Ordinal) &&
                   m06.Contains("virtual garrison/militia card", StringComparison.Ordinal) &&
                   m06.Contains("veterancy:<strategicUnitId>", StringComparison.Ordinal),
                "manuals/06 must document native patrol rule, virtual militia armyId card, and strategic veterancy:<strategicUnitId>.");

            var longManualLines = new List<string>();
            foreach (string md in Directory.EnumerateFiles(Path.Combine(root, "manuals"), "*.md", SearchOption.AllDirectories))
            {
                string[] mdLines = File.ReadAllLines(md);
                for (int i = 0; i < mdLines.Length; i++)
                    if (mdLines[i].Length > 807)
                        longManualLines.Add($"{Path.GetFileName(md)}:{i + 1}({mdLines[i].Length})");
            }
            Assert(longManualLines.Count == 0, "Manual line(s) exceed 807 chars: " + string.Join(", ", longManualLines));

            // Strict CliHost line caps (<= 970, Helpers <= 250, MilitaryAndDiplomacyPanels <= 945) & zero secrets
            var oversizedCli = new List<string>();
            foreach (string cs in Directory.EnumerateFiles(Path.Combine(root, "src", "HumankindArena.CliHost"), "*.cs", SearchOption.AllDirectories))
            {
                int count = File.ReadAllLines(cs).Length;
                if (count > 970)
                    oversizedCli.Add($"{Path.GetRelativePath(root, cs)}({count})");
            }
            Assert(oversizedCli.Count == 0, "CliHost file(s) exceed 970 lines: " + string.Join(", ", oversizedCli));
            int helpersLines = File.ReadAllLines(Path.Combine(root, "src", "HumankindArena.CliHost", "Panels", "V065FollowupRenderFacts.Helpers.cs")).Length;
            int milDipLines = File.ReadAllLines(Path.Combine(root, "src", "HumankindArena.CliHost", "Panels", "MilitaryAndDiplomacyPanels.cs")).Length;
            Assert(helpersLines <= 250, $"V065FollowupRenderFacts.Helpers.cs must stay <= 250 lines (got {helpersLines}).");
            Assert(milDipLines <= 945, $"MilitaryAndDiplomacyPanels.cs must stay <= 945 lines (got {milDipLines}).");

            var secretRx = new Regex(@"(?:sk-[A-Za-z0-9]{20,}|ghp_[A-Za-z0-9]{20,}|AIza[0-9A-Za-z\-_]{20,})", RegexOptions.CultureInvariant);
            foreach (string rel in new[]
            {
                "src/HumankindArena.CliHost/Panels/MilitaryRosterDetail.cs",
                "src/HumankindArena.CliHost/Panels/BattleTurnPanel.cs",
                "src/HumankindArena.CliHost/Panels/MilitaryAndDiplomacyPanels.cs",
                "src/HumankindArena.CliHost/Panels/ConstructionQueueTiming.cs",
                "src/HumankindArena.CliHost/Panels/BuyoutLedger.cs",
                "src/HumankindArena.CliHost/Panels/SettlementPanels.cs",
                "src/HumankindArena.CliHost/Panels/StabilityBreakdownFormatter.cs",
                "src/HumankindArena.CliHost/Panels/FieldOperationsPanel.cs",
                "src/HumankindArena.CliHost/Panels/AirProduction.cs",
                "src/HumankindArena.CliHost/Panels/CurrentRulesPanel.cs",
                "src/HumankindArena.Orchestrator/Tests/Round30CliHostTacticalMilitiaAndUx20Tests.cs"
            })
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                Assert(!secretRx.IsMatch(File.ReadAllText(full)), $"Secret token detected in {rel}.");
            }
        });
    }
}
