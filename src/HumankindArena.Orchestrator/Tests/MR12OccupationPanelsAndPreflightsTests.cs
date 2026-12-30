using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MR-12 Beta verification suite:
/// - OccupationReading stability reflection (100 - 2 * PublicOrderCurrent), liberate_settlement
///   OriginalEmpire == null constraint, and zero partisan/rebel spawn system notes (with FoW/privacy preserved).
/// - SettlementDynamics RansackHealthRatio + EstimatedRansackDamagePerTurn rendering (including reflection
///   guard for finite non-negative float/double/decimal and fail-closed null/NaN/negative handling).
/// - CityAdminPreflights liberate_settlement guard preservation and explicit CanDetachAllTerritories echo.
/// - BattleOrderEvidence MR11 P2-5 s != null ActiveSieges guards (L156/L157).
/// - Batch2PanelRendering.Siege MR11 P2-1 MilitiaFatigueNet drain/recovery wording (no misleading +Net).
/// - MilitaryNativeBreakdownPanel MR11 P2-1 inline/hoisted empty airfield header clarity while preserving
///   MR02/MR08/MR10/MR11 substrings.
/// </summary>
public static class MR12OccupationPanelsAndPreflightsTests
{
    private sealed class MockRansackDistrictFloat
    {
        public float? EstimatedRansackDamagePerTurn { get; set; }
    }

    private sealed class MockRansackDistrictDouble
    {
        public double? EstimatedRansackDamagePerTurn { get; set; }
    }

    private sealed class MockRansackDistrictDecimal
    {
        public decimal? EstimatedRansackDamagePerTurn { get; set; }
    }

    public static void Register(Action<string, Action> run)
    {
        run("MR12-Occ-1: OccupationReading documents stability reflection, liberate_settlement OriginalEmpire == null, and zero partisans without leaking unmet owners", () =>
        {
            var view = BuildBaseView(seat: 0, width: 40, height: 30, turn: 150, frame: 800);
            view.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = 1, IsAlive = true });
            view.Economy.CityCounts = new EmpireCityCountsDto
            {
                ViewerEmpireIndex = 0,
                Turn = 150,
                SandboxFrame = 800,
                SettlementCount = 2m,
                CityCount = 1m,
                CapturedCityCount = 1m,
                OccupiedCityCount = 0m,
                ArmyCount = 3
            };

            var metCaptured = new SettlementCompleteState
            {
                SettlementGuid = 2001UL,
                Name = "Babylon",
                Status = "City",
                OriginalEmpireIndex = 1,
                CityFlags = "Captured",
                IsAbleToProduce = false
            };
            string metText = OccupationReading.City(view, metCaptured);
            Assert(metText.Contains("[Captured city", StringComparison.Ordinal) &&
                   metText.Contains("original owner E1", StringComparison.Ordinal) &&
                   !metText.Contains("100 - 2 * PublicOrderCurrent", StringComparison.Ordinal) &&
                   metText.Contains("[Reference only]", StringComparison.Ordinal) &&
                   metText.Contains("liberate_settlement", StringComparison.Ordinal) &&
                   !metText.Contains("No partisan/rebel spawn system", StringComparison.Ordinal),
                $"Captured city line must separate player observations from manual guidance:\n{metText}");

            // Unmet original owner E3 must never leak while mechanics note remains intact.
            var unmetCaptured = new SettlementCompleteState
            {
                SettlementGuid = 2002UL,
                Name = "Hidden",
                Status = "City",
                OriginalEmpireIndex = 3,
                CityFlags = "Captured",
                IsAbleToProduce = true
            };
            string unmetText = OccupationReading.City(view, unmetCaptured);
            Assert(!unmetText.Contains("E3", StringComparison.Ordinal) &&
                   unmetText.Contains("[Reference only]", StringComparison.Ordinal),
                $"Unmet original owner E3 must stay hidden:\n{unmetText}");

            // Non-captured city returns empty.
            var regularCity = new SettlementCompleteState
            {
                SettlementGuid = 2003UL,
                Name = "Ur",
                Status = "City",
                OriginalEmpireIndex = -1,
                CityFlags = "None"
            };
            Assert(OccupationReading.City(view, regularCity) == string.Empty,
                "Non-captured city must return empty OccupationReading.City text.");

            // AppendPanel shows mechanics note when captured/occupied > 0, omits when 0/0.
            var activeSb = new StringBuilder();
            OccupationReading.AppendPanel(activeSb, view);
            string activePanel = activeSb.ToString();
            Assert(activePanel.Contains("[Reference only]", StringComparison.Ordinal) &&
                   !activePanel.Contains("100 - 2 * PublicOrderCurrent", StringComparison.Ordinal) &&
                   !activePanel.Contains("No partisan/rebel spawn system", StringComparison.Ordinal),
                $"AppendPanel with CapturedCityCount > 0 must include capture mechanics note:\n{activePanel}");

            view.Economy.CityCounts.CapturedCityCount = 0m;
            view.Economy.CityCounts.OccupiedCityCount = 0m;
            var calmSb = new StringBuilder();
            OccupationReading.AppendPanel(calmSb, view);
            Assert(!calmSb.ToString().Contains("[Reference only]", StringComparison.Ordinal),
                "AppendPanel with 0 captured and 0 occupied cities should not emit capture mechanics note.");
        });

        run("MR12-Occ-2: SettlementDynamics renders ransack-damaged extensions and EstimatedRansackDamagePerTurn safely when present", () =>
        {
            var ransackOnlyCity = new SettlementCompleteState
            {
                SettlementGuid = 3001UL,
                Name = "Susa",
                Status = "City",
                Districts = new List<DistrictCompleteState>
                {
                    new()
                    {
                        DistrictType = "Extension",
                        DefinitionName = "Extension_Base_Food",
                        LocalizedName = "Farmers Quarter",
                        Column = 4,
                        Row = 7,
                        Status = "Built",
                        InactiveFlags = "None",
                        HealthRatio = 1f,
                        RansackHealthRatio = 0.6f,
                        FortificationLevel = 0
                    }
                }
            };
            string alert = EnginePanelInspector.FormatDistrictStatusAlertLine(ransackOnlyCity);
            Assert(alert.Contains("RansackHealthRatio=`60%`", StringComparison.Ordinal) &&
                   !alert.Contains("EstimatedRansackDamagePerTurn", StringComparison.Ordinal),
                $"Ransack-damaged-only extension must emit alert without fabricating EstimatedRansackDamagePerTurn:\n{alert}");

            var quietCity = new SettlementCompleteState
            {
                SettlementGuid = 3002UL,
                Name = "Kish",
                Status = "City",
                Districts = new List<DistrictCompleteState>
                {
                    new()
                    {
                        DistrictType = "Extension",
                        DefinitionName = "Extension_Base_Food",
                        Status = "Built",
                        InactiveFlags = "None",
                        HealthRatio = 1f,
                        RansackHealthRatio = null,
                        FortificationLevel = 0
                    }
                }
            };
            Assert(EnginePanelInspector.FormatDistrictStatusAlertLine(quietCity) == string.Empty,
                "Healthy unfortified city without ransack damage must return empty alert line.");

            MethodInfo? miRead = typeof(EnginePanelInspector).GetMethod(
                "ReadEstimatedRansackDamagePerTurn",
                BindingFlags.NonPublic | BindingFlags.Static);
            MethodInfo? miFormat = typeof(EnginePanelInspector).GetMethod(
                "FormatRansackHealthAlert",
                BindingFlags.NonPublic | BindingFlags.Static);
            Assert(miRead != null && miFormat != null,
                "SettlementDynamics must expose ReadEstimatedRansackDamagePerTurn and FormatRansackHealthAlert helpers.");

            Assert((decimal?)miRead!.Invoke(null, new object?[] { null }) == null, "Null target must return null.");
            Assert((decimal?)miRead.Invoke(null, new object?[] { new MockRansackDistrictFloat { EstimatedRansackDamagePerTurn = null } }) == null, "Null float must return null.");
            Assert((decimal?)miRead.Invoke(null, new object?[] { new MockRansackDistrictFloat { EstimatedRansackDamagePerTurn = float.NaN } }) == null, "NaN must fail closed to null.");
            Assert((decimal?)miRead.Invoke(null, new object?[] { new MockRansackDistrictFloat { EstimatedRansackDamagePerTurn = float.PositiveInfinity } }) == null, "Infinity must fail closed to null.");
            Assert((decimal?)miRead.Invoke(null, new object?[] { new MockRansackDistrictFloat { EstimatedRansackDamagePerTurn = -0.25f } }) == null, "Negative float must fail closed to null.");
            Assert((decimal?)miRead.Invoke(null, new object?[] { new MockRansackDistrictDecimal { EstimatedRansackDamagePerTurn = -1m } }) == null, "Negative decimal must fail closed to null.");
            Assert((decimal?)miRead.Invoke(null, new object?[] { new MockRansackDistrictFloat { EstimatedRansackDamagePerTurn = 1e25f } }) == null, "Overflowing float must fail closed to null.");
            Assert((decimal?)miRead.Invoke(null, new object?[] { new MockRansackDistrictFloat { EstimatedRansackDamagePerTurn = 0.25f } }) == 0.25m, "Finite float 0.25 must read cleanly.");
            Assert((decimal?)miRead.Invoke(null, new object?[] { new MockRansackDistrictDouble { EstimatedRansackDamagePerTurn = 0.375d } }) == 0.375m, "Finite double 0.375 must read cleanly.");
            Assert((decimal?)miRead.Invoke(null, new object?[] { new MockRansackDistrictDecimal { EstimatedRansackDamagePerTurn = 0.5m } }) == 0.5m, "Non-negative decimal 0.5 must read cleanly.");

            string withDamage = (string)miFormat!.Invoke(null, new object?[] { 0.6f, 0.25m })!;
            Assert(withDamage == "RansackHealthRatio=`60%` (EstimatedRansackDamagePerTurn=`0.25/t`)",
                $"Unexpected FormatRansackHealthAlert with damage: '{withDamage}'");
            string withoutDamage = (string)miFormat.Invoke(null, new object?[] { 0.6f, null })!;
            Assert(withoutDamage == "RansackHealthRatio=`60%`",
                $"Unexpected FormatRansackHealthAlert without damage: '{withoutDamage}'");
        });

        run("MR12-Occ-3: CityAdminPreflights preserves captured guard and explicitly echoes CanDetachAllTerritories failures", () =>
        {
            var view = BuildBaseView(seat: 1, width: 40, height: 30, turn: 80, frame: 500);
            view.Settlements.Add(new SettlementCompleteState { SettlementGuid = 101UL, Name = "Cap", Status = "City", IsCapital = true, OriginalEmpireIndex = -1 });
            view.Settlements.Add(new SettlementCompleteState { SettlementGuid = 102UL, Name = "CapturedByIdx", Status = "City", IsCapital = false, OriginalEmpireIndex = 2 });
            view.Settlements.Add(new SettlementCompleteState { SettlementGuid = 103UL, Name = "CapturedByFlag", Status = "City", IsCapital = false, OriginalEmpireIndex = -1, CityFlags = "Captured" });
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 104UL,
                Name = "BlockedDetach",
                Status = "City",
                IsCapital = false,
                OriginalEmpireIndex = -1,
                SettlementActionSummaries = new List<SettlementActionSummaryDto>
                {
                    new() { OperationName = "liberate", AvailabilityKnown = true, CanDoNow = false, FailureFlags = "CanDetachAllTerritories" }
                }
            });
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 105UL,
                Name = "DetachOnlyFlag",
                Status = "City",
                IsCapital = false,
                OriginalEmpireIndex = -1,
                SettlementActionSummaries = new List<SettlementActionSummaryDto>
                {
                    new() { OperationName = "liberate", AvailabilityKnown = true, CanDoNow = true, FailureFlags = "CanDetachAllTerritories" }
                }
            });
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 106UL,
                Name = "CleanCity",
                Status = "City",
                IsCapital = false,
                OriginalEmpireIndex = -1,
                SettlementActionSummaries = new List<SettlementActionSummaryDto>
                {
                    new() { OperationName = "liberate", AvailabilityKnown = true, CanDoNow = true, FailureFlags = string.Empty }
                }
            });

            string? Check(string id, string detach)
            {
                var p = new Dictionary<string, string> { ["settlementGuid"] = id, ["detachAllTerritories"] = detach };
                var cmd = new GameActionCommandDto { ActionId = "lib-" + id, ActionType = "liberate_settlement", Parameters = p };
                return SimulationOrderToolHandler.ValidateCityAdminOpPreflight(cmd, view, p, "liberate_settlement");
            }

            Assert(Check("101", "false")?.Contains("ERROR [CannotLiberateCapital]", StringComparison.Ordinal) == true, "Capital must stay blocked.");
            Assert(Check("102", "true")?.Contains("ERROR [SettlementCaptured]", StringComparison.Ordinal) == true, "OriginalEmpireIndex >= 0 must stay blocked.");
            Assert(Check("103", "false")?.Contains("ERROR [SettlementCaptured]", StringComparison.Ordinal) == true, "CityFlags=Captured must stay blocked.");

            string? blockedDetachTrue = Check("104", "true");
            Assert(blockedDetachTrue != null &&
                   blockedDetachTrue.Contains("ERROR [LiberateUnavailable]", StringComparison.Ordinal) &&
                   blockedDetachTrue.Contains("CanDetachAllTerritories", StringComparison.Ordinal) &&
                   blockedDetachTrue.Contains("detachAllTerritories=true", StringComparison.Ordinal) &&
                   blockedDetachTrue.Contains("detachAllTerritories=false", StringComparison.Ordinal),
                $"Expected explicit CanDetachAllTerritories note when CanDoNow=false and detachAllTerritories=true: '{blockedDetachTrue}'");

            string? blockedDetachFalse = Check("104", "false");
            Assert(blockedDetachFalse != null &&
                   blockedDetachFalse.Contains("ERROR [LiberateUnavailable]", StringComparison.Ordinal) &&
                   blockedDetachFalse.Contains("EngineFailureFlags=`CanDetachAllTerritories`", StringComparison.Ordinal) &&
                   !blockedDetachFalse.Contains("while `detachAllTerritories=true`", StringComparison.Ordinal),
                $"detachAllTerritories=false must echo flag without detachAllTerritories=true retry note: '{blockedDetachFalse}'");

            string? detachOnlyTrue = Check("105", "true");
            Assert(detachOnlyTrue != null &&
                   detachOnlyTrue.Contains("ERROR [LiberateDetachAllUnavailable]", StringComparison.Ordinal) &&
                   detachOnlyTrue.Contains("CanDetachAllTerritories", StringComparison.Ordinal),
                $"CanDoNow=true with CanDetachAllTerritories flagged must reject detachAllTerritories=true: '{detachOnlyTrue}'");

            Assert(Check("105", "false") == null, "CanDoNow=true with detachAllTerritories=false must remain allowed.");
            Assert(Check("106", "true") == null, "Clean own non-capital non-captured city with detachAllTerritories=true must remain allowed.");
        });

        run("MR12-P2-5: BattleOrderEvidence.cs ActiveSieges assault/sortie lookup is null-safe (L156/L157)", () =>
        {
            const int tile = 23;
            static SiegeSummaryDto MakeSiege(string siegeState, bool canAssault) => new()
            {
                SiegeGuid = 901UL,
                BattleGuid = 900UL,
                SettlementGuid = 4040UL,
                SettlementName = "Sidon",
                SiegeState = siegeState,
                TileIndex = tile,
                Column = 3,
                Row = 1,
                BesiegerEmpireIndex = 0,
                DefenderEmpireIndex = 1,
                ViewerRole = "Besieger",
                IsVisibleToViewer = true,
                SiegeDataStale = false,
                WaitingForBesiegerFirstAction = false,
                CanLaunchAssault = canAssault
            };

            static EmpireCompleteHumanView MakeBattleView(int frame, string battleState, List<SiegeSummaryDto>? sieges)
            {
                var v = BuildBaseView(seat: 0, width: 20, height: 10, turn: 93, frame: frame);
                v.Meta.IsAlive = true;
                v.Military.ActiveBattles.Add(new BattleCompleteState
                {
                    BattleGuid = 900UL,
                    BattleType = "Siege",
                    BattleState = battleState,
                    AttackerEmpireIndex = 0,
                    DefenderEmpireIndex = 1,
                    ViewerBattleSlot = 0,
                    ViewerTurn = new BattleViewerTurnDto
                    {
                        EmpireIndex = 0,
                        BattleState = battleState,
                        OwnContenderVerified = true,
                        ViewerRole = "Attacker",
                        OwnGroupRole = "Attacker"
                    }
                });
                v.Military.ActiveSieges = sieges!;
                return v;
            }

            var cmd = new GameActionCommandDto
            {
                ActionId = "assault-1",
                ActionType = "manage_siege",
                Parameters = new Dictionary<string, string> { ["battleGuid"] = "900", ["decision"] = "assault" }
            };
            var ticket = new GameActionResultDto
            {
                ActionId = "assault-1",
                ActionType = "manage_siege",
                OrderType = "OrderBattleLaunchCityAssault",
                Succeeded = true,
                OrderResponse = "Valid",
                PostOrderResponse = "Valid",
                PostOrderResponseValue = 1
            };

            var beforeWithNull = MakeBattleView(500, "Siege", new List<SiegeSummaryDto> { null!, MakeSiege("WaitTurn", true) });
            var afterWithNull = MakeBattleView(505, "Deployment", new List<SiegeSummaryDto> { null!, MakeSiege("Assault", false) });
            var okRes = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cmd, ticket, beforeWithNull, afterWithNull);
            Assert(okRes.Outcome == OrderOutcomeKind.Applied,
                $"Null row alongside valid siege row must not throw and must verify Applied: {okRes.Outcome} {okRes.Feedback}");

            var beforeOnlyNull = MakeBattleView(500, "Siege", new List<SiegeSummaryDto> { null! });
            var onlyNullRes = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cmd, ticket, beforeOnlyNull, afterWithNull);
            Assert(onlyNullRes.Outcome == OrderOutcomeKind.PendingOrUnverified,
                $"Only-null ActiveSieges must fail closed to PendingOrUnverified: {onlyNullRes.Outcome}");

            var beforeNullList = MakeBattleView(500, "Siege", null);
            var nullListRes = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cmd, ticket, beforeNullList, afterWithNull);
            Assert(nullListRes.Outcome == OrderOutcomeKind.PendingOrUnverified,
                $"Null ActiveSieges list must fail closed to PendingOrUnverified: {nullListRes.Outcome}");

            string src = File.ReadAllText(Path.Combine(FindRepoRoot(), "src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/BattleOrderEvidence.cs".Replace('/', Path.DirectorySeparatorChar)));
            Assert(!Regex.IsMatch(src, @"ActiveSieges\.Where\s*\(\s*s\s*=>\s*s\.BattleGuid\s*==\s*id\s*\)"),
                "BattleOrderEvidence.cs must not contain unguarded ActiveSieges.Where(s => s.BattleGuid == id).");
            int safeCount = Regex.Matches(src, @"ActiveSieges\?\.Where\s*\(\s*s\s*=>\s*s\s*!=\s*null\s*&&\s*s\.BattleGuid\s*==\s*id\s*\)").Count;
            Assert(safeCount >= 2, $"Expected >= 2 null-safe ActiveSieges?.Where(s => s != null && s.BattleGuid == id) guards, found {safeCount}.");
        });

        run("MR12-P2-1-Siege: Batch2PanelRendering.Siege formats MilitiaFatigueNet Drain/Recovery cleanly without misleading +Net sign", () =>
        {
            var view = BuildBaseView(seat: 0, width: 40, height: 30, turn: 93, frame: 500);
            var siege = new SiegeSummaryDto
            {
                SiegeGuid = 5065UL,
                BattleGuid = 5064UL,
                SettlementGuid = 801UL,
                SettlementName = "Sidon",
                SiegeState = "Assault",
                TileIndex = 25 * 40 + 23,
                Column = 23,
                Row = 25,
                BesiegerEmpireIndex = 2,
                DefenderEmpireIndex = 0,
                ViewerRole = "Defender",
                IsVisibleToViewer = true,
                SiegeDataSource = "Merged",
                MilitiaMaximumSize = 4f,
                CurrentMilitiaCount = 4,
                MilitiaFatigueStock = 50f,
                MilitiaFatigueNet = 24f,
                MilitiaFatigueMax = 50f,
                MilitiaFatigueMaxSpeedScaled = true,
                TurnsUntilMilitiaLoss = 3,
                IsCityBreached = false,
                SiegeAssaultReason = "blocked:not_attacker"
            };

            string drainLine = EnginePanelInspector.FormatSiegeLine(siege, view);
            Assert(drainLine.Contains("DefenderFatigue=`50/50`", StringComparison.Ordinal) &&
                   drainLine.Contains("MilitiaFatigueNet Drain=`24/t`, subtracted from stock", StringComparison.Ordinal) &&
                   drainLine.Contains("[speed-scaled]", StringComparison.Ordinal) &&
                   drainLine.Contains("TurnsUntilMilitiaLoss=`3`", StringComparison.Ordinal) &&
                   !drainLine.Contains("+24/t", StringComparison.Ordinal) &&
                   !drainLine.Contains("Net=`+", StringComparison.Ordinal),
                $"Speed-scaled fatigue drain must drop misleading +24/t sign:\n{drainLine}");

            siege.MilitiaFatigueMax = null;
            siege.MilitiaFatigueMaxSpeedScaled = null;
            string unknownCapDrain = EnginePanelInspector.FormatSiegeLine(siege, view);
            Assert(unknownCapDrain.Contains("DefenderFatigue=`50/unknown`", StringComparison.Ordinal) &&
                   unknownCapDrain.Contains("MilitiaFatigueNet Drain=`24/t`, subtracted from stock", StringComparison.Ordinal) &&
                   !unknownCapDrain.Contains("+24/t", StringComparison.Ordinal),
                $"Null-cap fatigue drain must drop misleading +24/t sign:\n{unknownCapDrain}");

            siege.MilitiaFatigueMax = 50f;
            siege.MilitiaFatigueMaxSpeedScaled = true;
            siege.MilitiaFatigueNet = -5f;
            string recoveryLine = EnginePanelInspector.FormatSiegeLine(siege, view);
            Assert(recoveryLine.Contains("MilitiaFatigueNet Recovery=`5/t`, added to stock", StringComparison.Ordinal) &&
                   !recoveryLine.Contains("TurnsUntilMilitiaLoss", StringComparison.Ordinal),
                $"Negative MilitiaFatigueNet must label Recovery and suppress TurnsUntilMilitiaLoss:\n{recoveryLine}");

            siege.MilitiaFatigueNet = 0f;
            string zeroLine = EnginePanelInspector.FormatSiegeLine(siege, view);
            Assert(zeroLine.Contains("MilitiaFatigueNet=`0/t`", StringComparison.Ordinal) &&
                   !zeroLine.Contains("TurnsUntilMilitiaLoss", StringComparison.Ordinal),
                $"Zero MilitiaFatigueNet must label 0/t and suppress TurnsUntilMilitiaLoss:\n{zeroLine}");
        });

        run("MR12-P2-1-Air: MilitaryNativeBreakdownPanel clarifies Aerodromes (0), pre-air era, and Airport requirement unknown without breaking MR02/MR08/MR10", () =>
        {
            EmpireCompleteHumanView BuildAirView(int cityCount, List<int> extraAirportTiles, bool markSpawnBlocked)
            {
                var v = BuildBaseView(seat: 0, width: 100, height: 50, turn: 93, frame: 42);
                v.EraAndCulture = new EraAndCultureState { CurrentEraIndex = 3, CurrentEraName = "Medieval Era" };
                for (int i = 0; i < cityCount; i++)
                {
                    var districts = new List<DistrictCompleteState>();
                    if (i == 0)
                    {
                        foreach (int t in extraAirportTiles)
                            districts.Add(new DistrictCompleteState { DistrictGuid = (ulong)(10000 + t), DefinitionName = "Extension_Base_Airport", TileIndex = t, Status = "Normal" });
                    }
                    var avail = markSpawnBlocked
                        ? new List<AvailableConstructionDto> { new() { DefinitionName = "AirUnit_Era6_Common_JetFighter", Category = "AirUnit", IsPositionable = false, IsAvailable = false, FailureFlags = "NoAirSpawnPointAvailable" } }
                        : new List<AvailableConstructionDto>();
                    v.Settlements.Add(new SettlementCompleteState
                    {
                        SettlementGuid = (ulong)(1001 + i),
                        Name = $"City{i}",
                        Status = "City",
                        Districts = districts,
                        AvailableConstructions = avail
                    });
                }
                return v;
            }

            string inlineEmpty = EnginePanelInspector.InspectPanel(BuildAirView(2, new List<int>(), false), "military", "air");
            Assert(inlineEmpty.Contains("Airfields/Airports (0): AirportSpawnSites (0) (none built) [native AirFields]", StringComparison.Ordinal) &&
                   inlineEmpty.Contains("Aerodromes (0)", StringComparison.Ordinal) &&
                   inlineEmpty.Contains("pre-air era", StringComparison.Ordinal) &&
                   inlineEmpty.Contains("'Airport requirement unknown' means oil-access prerequisite telemetry is unavailable", StringComparison.Ordinal) &&
                   !inlineEmpty.Contains("[active]=selected spawn slot", StringComparison.Ordinal),
                $"Inline empty air panel missing Aerodromes (0) or clarity note:\n{inlineEmpty}");

            string inlineExtra = EnginePanelInspector.InspectPanel(BuildAirView(2, new List<int> { 15 * 100 + 25 }, false), "military", "air");
            Assert(inlineExtra.Contains("Airfields/Airports (0): AirportSpawnSites (0) [native AirFields] | Aerodromes (0)", StringComparison.Ordinal) &&
                   !inlineExtra.Contains("(none built)", StringComparison.Ordinal),
                $"Inline extra-only air panel must emit Aerodromes (0) without claiming none built:\n{inlineExtra}");

            string hoistedEmpty = EnginePanelInspector.InspectPanel(BuildAirView(4, new List<int>(), true), "military", "air");
            Assert(hoistedEmpty.Contains("- Airfields/Airports (0): none built | Aerodromes (0) | AirportSpawnSites (0)", StringComparison.Ordinal),
                $"Hoisted empty air panel must align Aerodromes (0) and AirportSpawnSites (0):\n{hoistedEmpty}");

            string hoistedExtra = EnginePanelInspector.InspectPanel(BuildAirView(4, new List<int> { 15 * 100 + 25 }, true), "military", "air");
            Assert(hoistedExtra.Contains("- Airfields/Airports (0): none in native AirFields list", StringComparison.Ordinal) &&
                   !hoistedExtra.Contains("- Airfields/Airports (0): none built", StringComparison.Ordinal),
                $"Hoisted extra-only air panel must preserve MR02 non-zero distinction:\n{hoistedExtra}");
        });

        run("MR12-Hygiene: All MR-12 Beta files stay <= 950 lines (OccupationReading <= 900)", () =>
        {
            string root = FindRepoRoot();
            (string Path, int Cap)[] files =
            {
                ("src/HumankindArena.CliHost/Panels/OccupationReading.cs", 900),
                ("src/HumankindArena.CliHost/Panels/SettlementDynamics.cs", 950),
                ("src/HumankindArena.Orchestrator/Tools/Simulation/Validators/CityAdminPreflights.cs", 950),
                ("src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/BattleOrderEvidence.cs", 950),
                ("src/HumankindArena.CliHost/Panels/Batch2PanelRendering.Siege.cs", 950),
                ("src/HumankindArena.CliHost/Panels/MilitaryNativeBreakdownPanel.cs", 950),
                ("src/HumankindArena.Orchestrator/Tests/MR12OccupationPanelsAndPreflightsTests.cs", 950)
            };
            foreach (var (rel, cap) in files)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), $"Missing file: {rel}");
                int lineCount = File.ReadAllLines(full).Length;
                Assert(lineCount > 0 && lineCount <= cap, $"{rel} has {lineCount} lines (cap {cap}).");
            }
        });
    }

    private static EmpireCompleteHumanView BuildBaseView(int seat, int width, int height, int turn, int frame) => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            GameId = "mr12-game",
            LoadId = "mr12-load",
            Turn = turn,
            EmpireIndex = seat,
            SandboxFrame = frame,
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
        if (!condition) throw new InvalidOperationException("MR12 assertion failed: " + message);
    }
}
