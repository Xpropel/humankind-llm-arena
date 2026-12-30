using System;
using System.Collections.Generic;
using System.Reflection;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MR-13 Beta verification suite:
/// - MR12 P2-1 fix: V065RenderFacts.FormatSiegeFatigueTag matches IL (stock - net) Drain/Recovery/0/t
///   and Ceiling(stock / net) turns to militia loss across direct call and CliHost callers.
/// - Naval combat &amp; coastal siege UI: BattleActionPolicy.ClassifyBattleArenaKind, BattleTurnPanel
///   ArenaConfig/WaterBattle/Embarked/Land tags, MilitaryAndDiplomacyPanels coastal embarkation summary
///   and null AirportTileIndices safety, and Batch2PanelRendering.Siege CoastalSiege note.
/// - MR12 P2-6 closure: BattleOrderEvidence PostOrderResponseValue null safety on &gt;= 0.6.20 vs legacy
///   0.6.17 and Finished/ResultAcknowledge ack-flag checks.
/// </summary>
public static class MR13NavalPanelsAndFatigueTagTests
{
    public static void Register(Action<string, Action> run)
    {
        run("MR13-Beta-1: V065RenderFacts.FormatSiegeFatigueTag uses IL Drain/Recovery and Ceiling(stock/net) (closes MR12 P2-1)", () =>
        {
            var v065Type = typeof(EnginePanelInspector).Assembly.GetType("HumankindArena.CliHost.V065RenderFacts", throwOnError: true)!;
            var formatFatigue = v065Type.GetMethod(
                "FormatSiegeFatigueTag",
                BindingFlags.Public | BindingFlags.Static,
                null,
                new[] { typeof(SiegeSummaryDto) },
                null);
            Assert(formatFatigue != null, "Could not locate V065RenderFacts.FormatSiegeFatigueTag.");
            string FormatTag(SiegeSummaryDto s) => (string)formatFatigue!.Invoke(null, new object[] { s })!;

            // Exact MR12 T93 repro: stock=50, cap=50, net=24 => Drain=`24/t`, ~3t (NOT Net=`+24/t`, NOT (cap-stock)/net = 0).
            var siege50 = new SiegeSummaryDto
            {
                SiegeDataSource = "Merged",
                MilitiaMaximumSize = 4f,
                CurrentMilitiaCount = 4,
                MilitiaFatigueStock = 50f,
                MilitiaFatigueMax = 50f,
                MilitiaFatigueNet = 24f
            };
            string tag50 = FormatTag(siege50);
            Assert(tag50 == "DefenderFatigue=`50/50` (Drain=`24/t`, subtracted from stock, ~3t to militia loss)",
                $"stock=50, cap=50, net=24 must match IL Drain & ceil(50/24)=3: '{tag50}'");
            Assert(!tag50.Contains("Net=`+", StringComparison.Ordinal) &&
                   !tag50.Contains("~0t", StringComparison.Ordinal) &&
                   !tag50.Contains("to 50", StringComparison.Ordinal),
                $"Inverted formula or +Net leaked in '{tag50}'");

            // stock=25, cap=100, net=25 => Drain=`25/t`, ~1t (NOT ~3t from (100-25)/25).
            var siege25 = new SiegeSummaryDto
            {
                SiegeDataSource = "Merged",
                MilitiaMaximumSize = 6f,
                CurrentMilitiaCount = 6,
                MilitiaFatigueStock = 25f,
                MilitiaFatigueMax = 100f,
                MilitiaFatigueNet = 25f
            };
            string tag25 = FormatTag(siege25);
            Assert(tag25 == "DefenderFatigue=`25/100` (Drain=`25/t`, subtracted from stock, ~1t to militia loss)",
                $"stock=25, cap=100, net=25 must yield ~1t (NOT ~3t): '{tag25}'");

            // net=0 omits ETA.
            siege50.MilitiaFatigueNet = 0f;
            string tagZero = FormatTag(siege50);
            Assert(tagZero == "DefenderFatigue=`50/50` (0/t)" &&
                   !tagZero.Contains("militia loss", StringComparison.Ordinal),
                $"net=0 must render (0/t) with no ETA: '{tagZero}'");

            // net=-5 labels Recovery and omits ETA.
            siege50.MilitiaFatigueNet = -5f;
            string tagRecovery = FormatTag(siege50);
            Assert(tagRecovery == "DefenderFatigue=`50/50` (Recovery=`5/t`, added to stock)" &&
                   !tagRecovery.Contains("militia loss", StringComparison.Ordinal),
                $"net=-5 must label Recovery with no ETA: '{tagRecovery}'");

            // net=null / NaN omits net gloss and ETA cleanly.
            siege50.MilitiaFatigueNet = null;
            Assert(FormatTag(siege50) == "DefenderFatigue=`50/50`", "null net must omit net gloss.");
            siege50.MilitiaFatigueNet = float.NaN;
            Assert(FormatTag(siege50) == "DefenderFatigue=`50/50`", "NaN net must omit net gloss.");

            // Unknown cap still computes IL turns-to-loss from stock / net.
            siege50.MilitiaFatigueMax = null;
            siege50.MilitiaFatigueNet = 24f;
            Assert(FormatTag(siege50) == "DefenderFatigue=`50` (Drain=`24/t`, subtracted from stock, ~3t to militia loss)",
                "Unknown cap must still report exact Drain and ceil(stock/net).");

            // Negative stock fails closed to empty.
            siege50.MilitiaFatigueStock = -1f;
            Assert(FormatTag(siege50).Length == 0, "Negative stock must return empty tag.");

            // Verify downstream callers (Batch2PanelRendering.FormatSettlementSiegeTag & MilitaryRosterDetail).
            var view = BuildBaseView(seat: 0, width: 40, height: 30, turn: 93, frame: 350);
            var callerSiege = new SiegeSummaryDto
            {
                SiegeGuid = 5065UL,
                BattleGuid = 5064UL,
                SettlementGuid = 801UL,
                SettlementName = "Sidon",
                TileIndex = 10 * 40 + 10,
                Column = 10,
                Row = 10,
                BesiegerEmpireIndex = 2,
                DefenderEmpireIndex = 0,
                ViewerRole = BattleActionPolicy.ViewerRoleDefender,
                SiegeState = "WaitTurn",
                IsVisibleToViewer = true,
                SiegeDataSource = "Merged",
                CurrentMilitiaCount = 4,
                MilitiaMaximumSize = 4f,
                MilitiaFatigueStock = 50f,
                MilitiaFatigueMax = 50f,
                MilitiaFatigueNet = 24f
            };
            string settlementTag = EnginePanelInspector.FormatSettlementSiegeTag(callerSiege, view, view.Meta.WorldWidth);
            Assert(settlementTag.Contains("Drain=`24/t`, subtracted from stock, ~3t to militia loss", StringComparison.Ordinal) &&
                   !settlementTag.Contains("Net=`+24/t`", StringComparison.Ordinal),
                $"FormatSettlementSiegeTag must emit fixed Drain tag:\n{settlementTag}");

            view.Military.ActiveSieges.Add(callerSiege);
            view.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 5064UL,
                BattleType = "Siege",
                BattleState = "ContenderRound",
                CurrentRound = 1,
                MaximumRoundCount = 9,
                AttackerEmpireIndex = 2,
                DefenderEmpireIndex = 0,
                Report = new BattleReportDto
                {
                    Available = true,
                    RoundCount = 1,
                    Units = new List<BattleReportUnitDto>
                    {
                        new()
                        {
                            EmpireIndex = 0, BattleUnitGuid = 9101UL, ArmyGuid = 5066UL,
                            DefinitionName = "Militia_Era2", LocalizedName = "Peasant Levy",
                            Column = 10, Row = 10, TileIndex = 410, HealthRatio = 1f, IsVisibleToViewer = true
                        }
                    }
                }
            });
            string? virtualCard = EnginePanelInspector.TryRenderOwnVirtualBattleArmyInspection(view, 5066UL);
            Assert(virtualCard != null &&
                   virtualCard.Contains("Drain=`24/t`, subtracted from stock, ~3t to militia loss", StringComparison.Ordinal) &&
                   !virtualCard.Contains("Net=`+24/t`", StringComparison.Ordinal),
                $"MilitaryRosterDetail virtual card must emit fixed Drain tag:\n{virtualCard}");
        });

        run("MR13-Beta-2: BattleActionPolicy.ClassifyBattleArenaKind handles Ambush, Ground, NavalLowRange, NavalHighRange, and fail-closed null", () =>
        {
            Assert(BattleActionPolicy.ClassifyBattleArenaKind(true, false, null) == "Ambush" &&
                   BattleActionPolicy.ClassifyBattleArenaKind(true, true, 5f) == "Ambush" &&
                   BattleActionPolicy.ClassifyBattleArenaKind(true, true, 1f) == "Ambush",
                "Ambush must always classify as Ambush.");
            Assert(BattleActionPolicy.ClassifyBattleArenaKind(false, false, null) == "Ground" &&
                   BattleActionPolicy.ClassifyBattleArenaKind(false, false, 4f) == "Ground",
                "Non-ambush non-naval battle must classify as Ground.");
            Assert(BattleActionPolicy.ClassifyBattleArenaKind(false, true, 3f) == "NavalHighRange" &&
                   BattleActionPolicy.ClassifyBattleArenaKind(false, true, 5.5f) == "NavalHighRange",
                "Naval battle with maxRange >= 3 must classify as NavalHighRange.");
            Assert(BattleActionPolicy.ClassifyBattleArenaKind(false, true, 0f) == "NavalLowRange" &&
                   BattleActionPolicy.ClassifyBattleArenaKind(false, true, 1f) == "NavalLowRange" &&
                   BattleActionPolicy.ClassifyBattleArenaKind(false, true, 2.9f) == "NavalLowRange",
                "Naval battle with 0 <= maxRange < 3 must classify as NavalLowRange.");
            Assert(BattleActionPolicy.ClassifyBattleArenaKind(false, true, null) == null &&
                   BattleActionPolicy.ClassifyBattleArenaKind(false, true, -1f) == null &&
                   BattleActionPolicy.ClassifyBattleArenaKind(false, true, float.NaN) == null &&
                   BattleActionPolicy.ClassifyBattleArenaKind(false, true, float.PositiveInfinity) == null,
                "Naval battle with null, negative, or non-finite maxRange must fail closed to null.");
        });

        run("MR13-Beta-3: BattleTurnPanel renders ArenaConfig, WaterBattle, naval retaliation note, and own Embarked/Land tags without leaking foreign units", () =>
        {
            var view = BuildBaseView(seat: 0, width: 40, height: 30, turn: 120, frame: 500);
            var battle = new BattleCompleteState
            {
                BattleGuid = 91001UL,
                BattleType = "Naval",
                BattleState = "ContenderRound",
                IsAmbush = false,
                IsNavalBattle = true,
                IsWaterBattle = true,
                BattleArenaConfigKind = "NavalHighRange",
                CurrentRound = 1,
                MaximumRoundCount = 12,
                AttackerEmpireIndex = 0,
                DefenderEmpireIndex = 1,
                BattleTileIndex = 410,
                BattleColumn = 10,
                BattleRow = 10,
                ViewerTurn = new BattleViewerTurnDto
                {
                    EmpireIndex = 0,
                    BattleState = "ContenderRound",
                    PlayerControlEnabled = true,
                    OwnContenderVerified = true,
                    OwnGroupRole = "Attacker",
                    VisibleArenaTiles = new List<int> { 410, 411 }
                },
                Report = new BattleReportDto
                {
                    Available = true,
                    RoundCount = 1,
                    Units = new List<BattleReportUnitDto>
                    {
                        new()
                        {
                            EmpireIndex = 0, BattleUnitGuid = 101UL, UnitGuid = 201UL, ArmyGuid = 301UL,
                            DefinitionName = "LandUnit_Era3_Common_Knights", LocalizedName = "Knights",
                            Column = 10, Row = 10, TileIndex = 410, HealthRatio = 1f, IsVisibleToViewer = true,
                            IsEmbarked = true, IsLandUnit = true
                        },
                        new()
                        {
                            EmpireIndex = 0, BattleUnitGuid = 102UL, UnitGuid = 202UL, ArmyGuid = 301UL,
                            DefinitionName = "NavalUnit_Era3_Common_Carrack", LocalizedName = "Carrack",
                            Column = 11, Row = 10, TileIndex = 411, HealthRatio = 1f, IsVisibleToViewer = true,
                            IsEmbarked = false, IsLandUnit = false
                        },
                        new()
                        {
                            EmpireIndex = 1, BattleUnitGuid = 999UL, UnitGuid = 998UL, ArmyGuid = 997UL,
                            DefinitionName = "EnemySecretShip", LocalizedName = "Secret enemy",
                            Column = 12, Row = 10, TileIndex = 412, HealthRatio = 1f, IsVisibleToViewer = true,
                            IsEmbarked = true, IsLandUnit = false
                        }
                    }
                }
            };
            view.Military.ActiveBattles.Add(battle);

            string panel = EnginePanelInspector.InspectPanel(view, "military", "battle:91001");
            Assert(panel.Contains("| ArenaConfig=NavalHighRange", StringComparison.Ordinal) &&
                   panel.Contains("| WaterBattle=True", StringComparison.Ordinal) &&
                   panel.Contains("SpawnType==Maritime(1) or IsEmbarked on both sides", StringComparison.Ordinal) &&
                   panel.Contains("Naval/embarked retaliation: SpawnType==Maritime(1) or IsEmbarked required on both sides", StringComparison.Ordinal) &&
                   panel.Contains("Ship x Ship = true", StringComparison.Ordinal) &&
                   panel.Contains("Ship x Embarked = true", StringComparison.Ordinal) &&
                   panel.Contains("Embarked x Embarked = true", StringComparison.Ordinal) &&
                   panel.Contains("Land x Land = false", StringComparison.Ordinal) &&
                   panel.Contains("Ship x Land = false", StringComparison.Ordinal) &&
                   panel.Contains("Embarked x Land = false", StringComparison.Ordinal) &&
                   !panel.Contains("SpawnType==Land(1)", StringComparison.Ordinal) &&
                   !panel.Contains("Ship x Ship = false", StringComparison.Ordinal) &&
                   panel.Contains("Embarked Land", StringComparison.Ordinal) &&
                   panel.Contains("NotEmbarked NonLand", StringComparison.Ordinal) &&
                   !panel.Contains("Secret enemy", StringComparison.Ordinal),
                $"Naval BattleTurnPanel missing expected ArenaConfig/WaterBattle/domain tags or leaked enemy row:\n{panel}");

            // Unstarted Confirmation with non-null MaximumRoundCount clarifies max from Battle.GetMaximumRoundCount (P2-1).
            battle.BattleState = "Confirmation";
            battle.ViewerTurn.BattleState = "Confirmation";
            battle.CurrentRound = null;
            battle.Report.RoundCount = -1;
            battle.MaximumRoundCount = 3;
            battle.IsAmbush = false;
            string confirmPanel = EnginePanelInspector.InspectPanel(view, "military", "battle:91001");
            Assert(confirmPanel.Contains("Round=`unknown/3` (unstarted; max from Battle.GetMaximumRoundCount)", StringComparison.Ordinal) &&
                   confirmPanel.Contains("do not assume GetValueFor(x)==x", StringComparison.Ordinal),
                $"Confirmation BattleTurnPanel must clarify unstarted round and GetValueFor:\n{confirmPanel}");
            battle.BattleState = "ContenderRound";
            battle.ViewerTurn.BattleState = "ContenderRound";
            battle.CurrentRound = 1;
            battle.Report.RoundCount = 1;
            battle.MaximumRoundCount = 12;

            // Null optional naval fields must omit cleanly.
            battle.BattleArenaConfigKind = null;
            battle.IsWaterBattle = null;
            battle.IsNavalBattle = false;
            battle.Report.Units[0].IsEmbarked = null;
            battle.Report.Units[0].IsLandUnit = null;
            battle.Report.Units[1].IsEmbarked = null;
            battle.Report.Units[1].IsLandUnit = null;
            string plainPanel = EnginePanelInspector.InspectPanel(view, "military", "battle:91001");
            string plainUnitLines = string.Join("\n", plainPanel.Split('\n')
                .Where(l => !l.StartsWith("Retaliation & vision:", StringComparison.Ordinal)));
            Assert(!plainPanel.Contains("ArenaConfig=", StringComparison.Ordinal) &&
                   !plainPanel.Contains("WaterBattle=", StringComparison.Ordinal) &&
                   !plainPanel.Contains("Naval/embarked retaliation:", StringComparison.Ordinal) &&
                   !plainUnitLines.Contains(" Embarked", StringComparison.Ordinal) &&
                   !plainUnitLines.Contains(" NotEmbarked", StringComparison.Ordinal),
                $"Null naval/domain fields must omit cleanly:\n{plainPanel}");
        });

        run("MR13-Beta-4: MilitaryAndDiplomacyPanels shows coastal embarkation BestNavalTransport, guards null AirportTileIndices, and Batch2PanelRendering.Siege notes CoastalSiege", () =>
        {
            var view = BuildBaseView(seat: 0, width: 40, height: 30, turn: 150, frame: 600);
            int coastTile = 5 * 40 + 6;
            int waterTile = 5 * 40 + 7;
            int inlandTile = 5 * 40 + 12;
            view.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = waterTile, Column = 7, Row = 5, IsWater = true, MovementType = "ShallowWater", TerrainType = "TerrainType_CoastalWater", VisibilityState = "LiveVisible" });
            view.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = coastTile, Column = 6, Row = 5, IsWater = false, VisibilityState = "LiveVisible", Neighbors = new List<HexNeighborEdgeDto> { new() { TileIndex = waterTile, Column = 7, Row = 5, Direction = "East" } } });
            view.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = inlandTile, Column = 12, Row = 5, IsWater = false, VisibilityState = "LiveVisible" });

            view.Military.OwnBestNavalTransportDefinitionName = "Unit_NavalTransport_Era5_SteamTransport";
            view.Military.AirportTileIndices = null!;
            view.Military.OwnSquadrons.Add(new SquadronCompleteState
            {
                SquadronGuid = 7701UL, OwnerEmpireIndex = 0, TileIndex = inlandTile, Column = 12, Row = 5, TerritoryIndex = 1,
                SquadronState = "Idle", CombatStrength = 40f, AttackRange = 6f, MovementRatio = 1f, UnitCount = 1,
                Units = new List<UnitCompleteState> { new() { UnitGuid = 7702UL, DefinitionName = "AirUnit_Era6_Common_JetFighter", LocalizedName = "Fighter", HealthRatio = 1f, CombatStrength = 40f } }
            });
            view.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 6001UL, OwnerEmpireIndex = 0, TileIndex = coastTile, Column = 6, Row = 5, TerritoryIndex = 1,
                State = "Idle", CombatStrength = 30f, MovementSpeed = 4f, HealthRatio = 1f, IsOnWater = false,
                Units = new List<UnitCompleteState> { new() { UnitGuid = 6002UL, DefinitionName = "LandUnit_Era3_Common_Knights", LocalizedName = "Knights", HealthRatio = 1f, MovementRatio = 1f, LandSpeed = 4f, IsEmbarked = false } }
            });
            view.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 6003UL, OwnerEmpireIndex = 0, TileIndex = waterTile, Column = 7, Row = 5, TerritoryIndex = 1,
                State = "Idle", CombatStrength = 35f, MovementSpeed = 4f, HealthRatio = 1f, IsOnWater = true,
                Units = new List<UnitCompleteState> { new() { UnitGuid = 6004UL, DefinitionName = "NavalUnit_Era3_Common_Cog", LocalizedName = "Cog", HealthRatio = 1f, MovementRatio = 1f, NavalSpeed = 4f, IsEmbarked = false } }
            });
            view.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 6005UL, OwnerEmpireIndex = 0, TileIndex = waterTile, Column = 7, Row = 5, TerritoryIndex = 1,
                State = "Idle", CombatStrength = 25f, MovementSpeed = 3f, HealthRatio = 1f, IsOnWater = true,
                Units = new List<UnitCompleteState> { new() { UnitGuid = 6006UL, DefinitionName = "LandUnit_Era3_Common_Pikemen", LocalizedName = "Pikemen", HealthRatio = 1f, MovementRatio = 1f, LandSpeed = 3f, IsEmbarked = true } }
            });

            string expectedLabel = OfficialEnglishLocalization.FormatDefinitionLabel(null, view.Military.OwnBestNavalTransportDefinitionName);
            string coastalPanel = EnginePanelInspector.InspectPanel(view, "military", null);
            Assert(coastalPanel.Contains($"Embarkation summary: embarked=1, naval=1, coastalLand=1; BestNavalTransport={expectedLabel}", StringComparison.Ordinal) &&
                   coastalPanel.Contains("Aerodromes=`unknown`, AirportSpawnSites=`unknown`", StringComparison.Ordinal) &&
                   !coastalPanel.Contains("BestNavalTransport=``", StringComparison.Ordinal),
                $"Coastal military panel must split embarkation summary buckets and survive null AirportTileIndices:\n{coastalPanel}");

            // Null OwnBestNavalTransportDefinitionName fails closed to Unknown (never fabricating "None").
            view.Military.OwnBestNavalTransportDefinitionName = null!;
            string unknownTransportPanel = EnginePanelInspector.InspectPanel(view, "military", null);
            Assert(unknownTransportPanel.Contains("Embarkation summary: embarked=1, naval=1, coastalLand=1; BestNavalTransport=Unknown", StringComparison.Ordinal),
                $"Missing BestNavalTransport must fail closed to Unknown:\n{unknownTransportPanel}");

            // Inland-only army omits embarkation summary.
            view.Military.OwnArmies.RemoveRange(1, 2);
            view.Military.OwnArmies[0].TileIndex = inlandTile;
            view.Military.OwnArmies[0].Column = 12;
            string inlandPanel = EnginePanelInspector.InspectPanel(view, "military", null);
            Assert(!inlandPanel.Contains("Embarkation summary:", StringComparison.Ordinal),
                $"Inland-only army must omit embarkation summary:\n{inlandPanel}");

            // CoastalSiege participant vs third-party note.
            var coastalSiege = new SiegeSummaryDto
            {
                SiegeGuid = 9201UL,
                BattleGuid = 9202UL,
                SettlementGuid = 9203UL,
                SettlementName = "Carthage",
                TileIndex = coastTile,
                Column = 6,
                Row = 5,
                BesiegerEmpireIndex = 0,
                DefenderEmpireIndex = 1,
                ViewerRole = BattleActionPolicy.ViewerRoleBesieger,
                SiegeState = "WaitTurn",
                IsVisibleToViewer = true,
                SiegeEngineFailureFlags = "CoastalSiege",
                CanLaunchAssault = false,
                CanLaunchSortie = false
            };
            view.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 9202UL, BattleType = "Siege", BattleState = "Siege",
                AttackerEmpireIndex = 0, DefenderEmpireIndex = 1,
                ViewerTurn = new BattleViewerTurnDto { EmpireIndex = 0, BattleState = "Siege", OwnContenderVerified = true }
            });
            string participantSiege = EnginePanelInspector.FormatSiegeLine(coastalSiege, view);
            Assert(participantSiege.Contains("water tiles skip siege engines", StringComparison.Ordinal) &&
                   participantSiege.Contains("BestNavalTransportDefinition != null", StringComparison.Ordinal) &&
                   participantSiege.Contains("militia/embarked/seafaring", StringComparison.Ordinal) &&
                   participantSiege.Contains("UnitTagAsAbility[11]/[12]", StringComparison.Ordinal),
                $"Participant CoastalSiege line missing sortie/engine explanation:\n{participantSiege}");

            var thirdPartyView = BuildBaseView(seat: 3, width: 40, height: 30, turn: 150, frame: 600);
            coastalSiege.ViewerRole = BattleActionPolicy.ViewerRoleThirdPartyVisible;
            string thirdPartySiege = EnginePanelInspector.FormatSiegeLine(coastalSiege, thirdPartyView);
            Assert(!thirdPartySiege.Contains("BestNavalTransportDefinition", StringComparison.Ordinal) &&
                   !thirdPartySiege.Contains("UnitTagAsAbility[11]/[12]", StringComparison.Ordinal),
                $"Third-party CoastalSiege line must not expose participant-only note:\n{thirdPartySiege}");
        });

        run("MR13-Beta-5: BattleOrderEvidence closes MR12 P2-6 — rejects null PostOrderResponseValue on >=0.6.20 while preserving 0.6.17 legacy & Finished(19)", () =>
        {
            EmpireCompleteHumanView MakeAckView(string bridgeVersion, int frame, string state, bool isFinished, bool? canAck, bool? hasAck, bool? nativePres)
            {
                var v = BuildBaseView(seat: 0, width: 40, height: 30, turn: 93, frame: frame);
                v.Meta.BridgeVersion = bridgeVersion;
                v.Meta.IsAlive = true;
                v.Military.ActiveBattles.Add(new BattleCompleteState
                {
                    BattleGuid = 5064UL,
                    BattleState = state,
                    IsFinished = isFinished,
                    CurrentRound = 6,
                    AttackerEmpireIndex = 0,
                    DefenderEmpireIndex = 2,
                    ViewerTurn = new BattleViewerTurnDto
                    {
                        EmpireIndex = 0,
                        BattleState = state,
                        OwnContenderVerified = true,
                        OwnGroupRole = "Attacker",
                        ViewerRole = "Attacker",
                        PlayerControlEnabled = true,
                        ForceAIControl = false,
                        AutoDeploy = false,
                        CurrentTurn = 1,
                        CanAcknowledgeResultNow = canAck,
                        HasAcknowledgedPhase = hasAck,
                        NativeResultPresentationActive = nativePres
                    }
                });
                return v;
            }

            var cmd = new GameActionCommandDto
            {
                ActionId = "ack-mr13",
                ActionType = "acknowledge_battle_result",
                Parameters = new Dictionary<string, string> { ["battleGuid"] = "5064" }
            };
            GameActionResultDto MakeTicket(byte? postVal) => new()
            {
                ActionId = "ack-mr13",
                ActionType = "acknowledge_battle_result",
                OrderType = "OrderBattleResultAcknowledge",
                Succeeded = true,
                OrderResponse = "Valid",
                PostOrderResponse = "Valid",
                PostOrderResponseValue = postVal
            };

            // >= 0.6.20: null and 0 PostOrderResponseValue must fail closed.
            var before20 = MakeAckView("0.6.20", 350, "ResultAcknowledge", false, true, false, false);
            var afterFinished20 = MakeAckView("0.6.20", 351, "Finished", true, null, null, null);
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cmd, MakeTicket(null), before20, afterFinished20).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "0.6.20 acknowledge_battle_result with null PostOrderResponseValue must fail closed.");
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cmd, MakeTicket(0), before20, afterFinished20).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "0.6.20 acknowledge_battle_result with PostOrderResponseValue=0 must fail closed.");
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cmd, MakeTicket(1), before20, afterFinished20).Outcome == OrderOutcomeKind.Applied,
                "0.6.20 acknowledge_battle_result with PostOrderResponseValue=1 to Finished(19) must verify Applied.");

            // Finished with explicit HasAcknowledgedPhase=false or CanAcknowledgeResultNow=true fails closed.
            var afterFinishedFalse = MakeAckView("0.6.20", 351, "Finished", true, null, false, null);
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cmd, MakeTicket(1), before20, afterFinishedFalse).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Finished(19) with HasAcknowledgedPhase=false must fail closed.");
            var afterStillAckNull = MakeAckView("0.6.20", 351, "ResultAcknowledge", false, false, null, false);
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cmd, MakeTicket(1), before20, afterStillAckNull).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "ResultAcknowledge with HasAcknowledgedPhase=null must fail closed.");

            // Legacy 0.6.17 keeps PostOrderResponseValue=null compatibility while rejecting explicit 0.
            var before17 = MakeAckView("0.6.17", 350, "ResultAcknowledge", false, true, false, false);
            var after17 = MakeAckView("0.6.17", 351, "ResultAcknowledge", false, false, true, false);
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cmd, MakeTicket(null), before17, after17).Outcome == OrderOutcomeKind.Applied,
                "Legacy 0.6.17 acknowledge_battle_result with null PostOrderResponseValue must stay compatible.");
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cmd, MakeTicket(0), before17, after17).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Legacy 0.6.17 acknowledge_battle_result with PostOrderResponseValue=0 must fail closed.");
        });
    }

    private static EmpireCompleteHumanView BuildBaseView(int seat, int width, int height, int turn, int frame) => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            EmpireIndex = seat,
            GameId = "mr13-beta-test",
            LoadId = "mr13-load",
            BridgeVersion = "0.6.20",
            Turn = turn,
            SandboxFrame = frame,
            WorldWidth = width,
            WorldHeight = height,
            NumberOfMajorEmpires = 4,
            IsAlive = true
        },
        Map = new MapVisionState { HexTilesIncluded = true, TotalWorldTiles = width * height },
        Economy = new EconomyAndResourcesState(),
        EraAndCulture = new EraAndCultureState(),
        Religion = new ReligionCompleteState(),
        Technology = new TechnologyCompleteState(),
        Diplomacy = new DiplomacyCompleteState(),
        Military = new MilitaryCompleteState(),
        Settlements = new List<SettlementCompleteState>(),
        UnavailableSections = new List<string>()
    };

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("MR13-Beta assertion failed: " + message);
    }
}
