using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>
/// Round 23 Track 3 (Orchestrator Action/Diff/Validator Fixes + WebDashboard &amp; Platform)
/// offline regression tests covering Auditor A P1-1/P1-6, Auditor B P1-1..P1-4 &amp; P2-2,
/// and Auditor C P1-4 #1, P1-5, P2 #6 &amp; P2 #7.
/// </summary>
public static class Round23OrchestratorActionsAndPlatform20Tests
{
    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static string FindRepoRoot()
    {
        foreach (string start in new[]
        {
            AppContext.BaseDirectory,
            Path.GetDirectoryName(typeof(Round23OrchestratorActionsAndPlatform20Tests).Assembly.Location) ?? string.Empty,
            Directory.GetCurrentDirectory()
        })
        {
            if (string.IsNullOrEmpty(start)) continue;
            for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "src")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "manuals")))
                    return dir.FullName;
            }
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln root.");
    }

    private static string ReadRepo(string relPath) =>
        File.ReadAllText(Path.Combine(FindRepoRoot(), relPath.Replace('/', Path.DirectorySeparatorChar)));

    private static string StripComments(string src)
    {
        string noBlock = Regex.Replace(src, @"/\*.*?\*/", string.Empty, RegexOptions.Singleline);
        return Regex.Replace(noBlock, @"//[^\r\n]*", string.Empty);
    }

    private static Assembly LoadWebDashboardAssembly()
    {
        string repoRoot = FindRepoRoot();
        string releaseDll = Path.Combine(repoRoot, "src", "HumankindArena.WebDashboard", "bin", "Release", "net8.0", "HumankindArena.WebDashboard.dll");
        if (File.Exists(releaseDll)) return Assembly.LoadFrom(releaseDll);
        string debugDll = Path.Combine(repoRoot, "src", "HumankindArena.WebDashboard", "bin", "Debug", "net8.0", "HumankindArena.WebDashboard.dll");
        if (File.Exists(debugDll)) return Assembly.LoadFrom(debugDll);
        throw new FileNotFoundException("HumankindArena.WebDashboard.dll not built; run dotnet build first.");
    }

    private static void WriteGzipJson(string path, object payload)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        byte[] utf8 = JsonSerializer.SerializeToUtf8Bytes(payload);
        using var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        using var gz = new GZipStream(fs, CompressionLevel.Fastest);
        gz.Write(utf8, 0, utf8.Length);
    }

    private static EmpireCompleteHumanView BuildLiveView(
        int seat = 1, int turn = 40, int frame = 500, string? bridgeVersion = null, int width = 20, int height = 20)
    {
        var v = new EmpireCompleteHumanView
        {
            Meta = new()
            {
                EmpireIndex = seat, Turn = turn, IsAlive = true, IsReady = false,
                NumberOfMajorEmpires = 4, GameId = "r23-fixture", LoadId = "r23-load",
                BridgeVersion = bridgeVersion ?? ArenaRelease.Current,
                SandboxFrame = frame, WorldWidth = width, WorldHeight = height
            }
        };
        v.Map.HexTilesIncluded = true;
        return v;
    }

    private static ArmyCompleteState MakeArmy(int owner, ulong armyGuid, int tile, int width, params ulong[] unitGuids) =>
        new()
        {
            OwnerEmpireIndex = owner, ArmyGuid = armyGuid, TileIndex = tile,
            Column = tile % width, Row = tile / width, State = "Idle",
            UnitsTotalCount = unitGuids.Length,
            OwnCondition = new() { OwnRosterVerified = true },
            Units = unitGuids.Select(u => new UnitCompleteState
            {
                UnitGuid = u, DefinitionName = "Unit_Era0_Land_Nomad", LocalizedName = "Tribe"
            }).ToList()
        };

    public static void Register(Action<string, Action> run)
    {
        // R23-1: Auditor B P1-1 — ransack_tile validator fixes
        run("R23-1: ransack_tile allows own territory, exempts Roundhouse/Jetty/MinorSpawnPoint, and defers on Bridge >= 0.6.19", () =>
        {
            var ownLegacy = BuildLiveView(seat: 0, turn: 20, frame: 100, bridgeVersion: "0.6.15");
            ownLegacy.Military.OwnArmies.Add(MakeArmy(0, 101, 5, 20, 1001));
            ownLegacy.Map.ExploredTerritories.Add(new() { TerritoryIndex = 1, OwnerEmpireIndex = 0, SettlementStatus = "City" });
            ownLegacy.Map.ExploredHexTiles.Add(new()
            {
                TileIndex = 5, Column = 5, Row = 0, TerritoryIndex = 1,
                VisibilityState = "LiveVisible", DistrictName = "Extension_Base_Food"
            });
            string? ownErr = SimulationOrderToolHandler.ValidateRansackTilePreflight(ownLegacy, new()
            {
                ["armyGuid"] = "101", ["tileIndex"] = "5", ["stop"] = "false"
            });
            Assert(ownErr == null, $"Own-territory district ransack must not be blocked on legacy view; got: {ownErr}");

            foreach (string kind in new[] { "Roundhouse", "Jetty", "MinorSpawnPoint" })
            {
                var siteView = BuildLiveView(seat: 0, turn: 20, frame: 100, bridgeVersion: "0.6.15");
                siteView.Military.OwnArmies.Add(MakeArmy(0, 102, 6, 20, 1002));
                siteView.Map.ExploredTerritories.Add(new() { TerritoryIndex = 2, OwnerEmpireIndex = 1, SettlementStatus = "City" });
                siteView.Map.ExploredHexTiles.Add(new()
                {
                    TileIndex = 6, Column = 6, Row = 0, TerritoryIndex = 2,
                    VisibilityState = "LiveVisible", DistrictName = string.Empty, PoiName = string.Empty
                });
                siteView.Military.VisibleStrikeSites.Add(new() { TileIndex = 6, Kind = kind });
                string? siteErr = SimulationOrderToolHandler.ValidateRansackTilePreflight(siteView, new()
                {
                    ["armyGuid"] = "102", ["tileIndex"] = "6", ["stop"] = "false"
                });
                Assert(siteErr == null, $"Legacy ransack preflight must exempt IRansackableEntity kind='{kind}'; got: {siteErr}");
            }

            var emptyLegacy = BuildLiveView(seat: 0, turn: 20, frame: 100, bridgeVersion: "0.6.15");
            emptyLegacy.Military.OwnArmies.Add(MakeArmy(0, 103, 7, 20, 1003));
            emptyLegacy.Map.ExploredTerritories.Add(new() { TerritoryIndex = 3, OwnerEmpireIndex = 1, SettlementStatus = "City" });
            emptyLegacy.Map.ExploredHexTiles.Add(new()
            {
                TileIndex = 7, Column = 7, Row = 0, TerritoryIndex = 3,
                VisibilityState = "LiveVisible", DistrictName = string.Empty, PoiName = string.Empty
            });
            string? emptyErr = SimulationOrderToolHandler.ValidateRansackTilePreflight(emptyLegacy, new()
            {
                ["armyGuid"] = "103", ["tileIndex"] = "7", ["stop"] = "false"
            });
            Assert(emptyErr != null && emptyErr.Contains("NoRansackableTargetOnTile", StringComparison.Ordinal),
                $"Empty legacy City tile must still report NoRansackableTargetOnTile; got: {emptyErr}");

            foreach (string ver in new[] { "0.6.19", ArenaRelease.Current, "0.7.0" })
            {
                var modern = BuildLiveView(seat: 0, turn: 20, frame: 100, bridgeVersion: ver);
                modern.Military.OwnArmies.Add(MakeArmy(0, 104, 8, 20, 1004));
                modern.Map.ExploredTerritories.Add(new() { TerritoryIndex = 4, OwnerEmpireIndex = 0, SettlementStatus = "City" });
                modern.Map.ExploredHexTiles.Add(new()
                {
                    TileIndex = 8, Column = 8, Row = 0, TerritoryIndex = 4,
                    VisibilityState = "LiveVisible", DistrictName = string.Empty
                });
                string? startErr = SimulationOrderToolHandler.ValidateRansackTilePreflight(modern, new()
                {
                    ["armyGuid"] = "104", ["tileIndex"] = "8", ["stop"] = "false"
                });
                Assert(startErr == null, $"Bridge {ver} start-ransack must defer legality to native flags; got: {startErr}");

                string? stopErr = SimulationOrderToolHandler.ValidateRansackTilePreflight(modern, new()
                {
                    ["armyGuid"] = "104", ["tileIndex"] = "8", ["stop"] = "true"
                });
                Assert(stopErr != null && stopErr.Contains("NoActiveRansack", StringComparison.Ordinal),
                    $"Bridge {ver} stop=true without active ransack must still reject with NoActiveRansack; got: {stopErr}");
            }
        });

        // R23-2: Auditor B P1-2 — use_airport auto-merge StateDiffVerifier
        run("R23-2: use_airport StateDiffVerifier verifies legal auto-merge into destination army and rejects missing/extra units", () =>
        {
            static (EmpireCompleteHumanView Before, EmpireCompleteHumanView After) BuildAirportPair(
                bool autoMerge, ulong[]? destAfterUnits = null, bool destExistedBefore = true, bool unverifiedRoster = false)
            {
                var before = BuildLiveView(seat: 1, turn: 80, frame: 1000);
                var after = BuildLiveView(seat: 1, turn: 80, frame: 1005);
                foreach (var v in new[] { before, after })
                {
                    v.Map.ExploredHexTiles.Add(new() { TileIndex = 5, Column = 5, Row = 0, VisibilityState = "LiveVisible" });
                    v.Map.ExploredHexTiles.Add(new() { TileIndex = 25, Column = 5, Row = 1, VisibilityState = "LiveVisible" });
                }
                before.Military.OwnArmies.Add(MakeArmy(1, 500, 5, 20, 5001, 5002));
                if (autoMerge)
                {
                    if (destExistedBefore) before.Military.OwnArmies.Add(MakeArmy(1, 600, 25, 20, 6001));
                    var merged = MakeArmy(1, 600, 25, 20, destAfterUnits ?? new ulong[] { 6001, 5001, 5002 });
                    if (unverifiedRoster) merged.OwnCondition!.OwnRosterVerified = false;
                    after.Military.OwnArmies.Add(merged);
                }
                else
                {
                    after.Military.OwnArmies.Add(MakeArmy(1, 500, 25, 20, 5001, 5002));
                }
                return (before, after);
            }

            var cmd = new GameActionCommandDto
            {
                ActionId = "air-1", ActionType = "use_airport",
                Parameters = new() { ["armyGuid"] = "500", ["tileIndex"] = "25" }
            };
            var ticket = new GameActionResultDto
            {
                ActionId = "air-1", ActionType = "use_airport", Succeeded = true,
                OrderType = "OrderUseAirport", OrderResponse = "Valid", PostOrderResponse = "Valid"
            };

            var (bNorm, aNorm) = BuildAirportPair(autoMerge: false);
            var normRes = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, bNorm, aNorm);
            Assert(normRes.Outcome == OrderOutcomeKind.Applied, $"Non-merge use_airport must be Applied; got {normRes.Outcome}: {normRes.Feedback}");

            var (bMerge, aMerge) = BuildAirportPair(autoMerge: true);
            var mergeRes = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, bMerge, aMerge);
            Assert(mergeRes.Outcome == OrderOutcomeKind.Applied && mergeRes.Feedback.Contains("merged into own army 600", StringComparison.Ordinal),
                $"Auto-merge use_airport must be Applied; got {mergeRes.Outcome}: {mergeRes.Feedback}");

            var (bMiss, aMiss) = BuildAirportPair(autoMerge: true, destAfterUnits: new ulong[] { 6001, 5001 });
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, bMiss, aMiss).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Partial unit arrival on auto-merge must stay PendingOrUnverified.");

            var (bExtra, aExtra) = BuildAirportPair(autoMerge: true, destAfterUnits: new ulong[] { 6001, 5001, 5002, 9999 });
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, bExtra, aExtra).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Unrelated extra unit at destination must stay PendingOrUnverified.");

            var (bNoDest, aNoDest) = BuildAirportPair(autoMerge: true, destAfterUnits: new ulong[] { 5001, 5002 }, destExistedBefore: false);
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, bNoDest, aNoDest).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Auto-merge without pre-existing own army at destination must stay PendingOrUnverified.");

            var (bUnver, aUnver) = BuildAirportPair(autoMerge: true, unverifiedRoster: true);
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, bUnver, aUnver).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Unverified destination roster must stay PendingOrUnverified.");
        });

        // R23-3: Auditor B P1-3 — ClosedSiegeEvidence handles tile < 0 / capturedCity == 0
        run("R23-3: ClosedSiegeEvidence verifies occluded siege assault capture, abandon, and surrender with tile=-1 & settlementGuid=0", () =>
        {
            static EmpireCompleteHumanView BuildSiegeView(int seat, int frame, bool besieger, bool active)
            {
                var v = BuildLiveView(seat: seat, turn: 55, frame: frame);
                v.Meta.KnownFameStandings.Add(new() { EmpireIndex = seat, IsSelf = true, IsAlive = true });
                v.Meta.KnownFameStandings.Add(new() { EmpireIndex = 2, IsAlive = true });
                if (active)
                {
                    v.Military.ActiveBattles.Add(new()
                    {
                        BattleGuid = 900, BattleType = "Siege", BattleState = "Siege",
                        AttackerEmpireIndex = besieger ? seat : 2, DefenderEmpireIndex = besieger ? 2 : seat,
                        AttackerMainArmyGuid = 700, ViewerBattleSlot = 0,
                        ViewerTurn = new()
                        {
                            EmpireIndex = seat, BattleState = "Siege", OwnContenderVerified = true,
                            ViewerRole = besieger ? "Attacker" : "Defender",
                            OwnGroupRole = besieger ? "Attacker" : "Defender",
                            CanSurrenderNow = !besieger, CanAbandonSiegeNow = besieger
                        }
                    });
                    v.Military.ActiveSieges.Add(new()
                    {
                        BattleGuid = 900, SiegeGuid = 901,
                        ViewerRole = besieger ? "Besieger" : "Defender",
                        BesiegerEmpireIndex = besieger ? seat : 2, DefenderEmpireIndex = besieger ? 2 : seat,
                        TileIndex = -1, SettlementGuid = 0, SiegeState = "WaitTurn",
                        CanLaunchAssault = besieger, WaitingForBesiegerFirstAction = false
                    });
                }
                return v;
            }

            static void PutPayload(TurnNotificationDto n, string key, object val)
            {
                n.Payload[key] = val;
                n.Fields[key] = Convert.ToString(val, CultureInfo.InvariantCulture)!;
            }

            // (a) Occluded assault instant-capture
            {
                var before = BuildSiegeView(seat: 1, frame: 500, besieger: true, active: true);
                var after = BuildSiegeView(seat: 1, frame: 505, besieger: true, active: false);
                after.Settlements.Add(new() { SettlementGuid = 4040, Name = "CapturedCity", TileIndex = 23 });
                var aftermath = new TurnNotificationDto
                {
                    NotificationId = 801, Category = "BattleAftermath", DataType = "BattleAftermathNotificationData",
                    ViewerEmpireIndex = 1, Turn = 55, ObservedAtTurn = 55, FirstSeenTurn = 55, IsNewThisTurn = true,
                    PayloadComplete = true, Summary = "Battle aftermath"
                };
                PutPayload(aftermath, "BattleGUID", 900UL);
                PutPayload(aftermath, "AttackerEmpireIndex", 1);
                PutPayload(aftermath, "DefenderEmpireIndex", 2);
                PutPayload(aftermath, "OwnGroupRole", "Attacker");
                PutPayload(aftermath, "AttackerResult", "Victory");
                PutPayload(aftermath, "AttackerUnits", 2);
                PutPayload(aftermath, "AttackerDeadUnits", 0);
                PutPayload(aftermath, "VictoryType", "Extermination");
                PutPayload(aftermath, "NumberOfRounds", 1);
                PutPayload(aftermath, "WasSiege", true);
                PutPayload(aftermath, "WasAmbush", false);
                after.EventsAndNotifications.RecentNotifications.Add(aftermath);
                var cityNotice = new TurnNotificationDto
                {
                    NotificationId = 802, Category = "CityOwnerChanged", DataType = "CityOwnerChangedNotificationData",
                    ViewerEmpireIndex = 1, Turn = 55, ObservedAtTurn = 55, FirstSeenTurn = 55, IsNewThisTurn = true
                };
                PutPayload(cityNotice, "CityGUID", 4040UL);
                PutPayload(cityNotice, "NewEmpireIndex", 1);
                PutPayload(cityNotice, "TileIndex", 23);
                after.EventsAndNotifications.RecentNotifications.Add(cityNotice);
                after.EventsAndNotifications.NotificationCount = after.EventsAndNotifications.RecentNotifications.Count;
                var cmd = new GameActionCommandDto { ActionId = "occ-assault", ActionType = "manage_siege", Parameters = new() { ["battleGuid"] = "900", ["decision"] = "assault" } };
                var ticket = new GameActionResultDto { ActionId = "occ-assault", ActionType = "manage_siege", Succeeded = true, OrderType = "OrderBattleLaunchCityAssault", OrderResponse = "Valid", PostOrderResponse = "Valid", PostOrderResponseValue = 1 };
                var ok = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, after);
                Assert(ok.Outcome == OrderOutcomeKind.Applied && ok.Feedback.Contains("captured city 4040", StringComparison.Ordinal),
                    $"Occluded siege assault instant-capture must be Applied; got {ok.Outcome}: {ok.Feedback}");

                after.Settlements.Add(new() { SettlementGuid = 4041, Name = "OtherCity", TileIndex = 24 });
                Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, after).Outcome == OrderOutcomeKind.PendingOrUnverified,
                    "Ambiguous dual newly gained cities with SettlementGuid=0 must stay PendingOrUnverified.");
            }

            // (b) Occluded abandon
            {
                var before = BuildSiegeView(seat: 1, frame: 500, besieger: true, active: true);
                var after = BuildSiegeView(seat: 1, frame: 505, besieger: true, active: false);
                var aBefore = MakeArmy(1, 700, 10, 20, 7001); aBefore.ViewerBattleSlot = 0; aBefore.IsRetreating = false;
                var aAfter = MakeArmy(1, 700, 10, 20, 7001); aAfter.ViewerBattleSlot = -1; aAfter.IsRetreating = true;
                before.Military.OwnArmies.Add(aBefore); after.Military.OwnArmies.Add(aAfter);
                after.EventsAndNotifications.RecentNotifications.Add(new()
                {
                    NotificationId = 803, Category = "BattleLost", DataType = "BattleLostNotificationData",
                    ViewerEmpireIndex = 1, Turn = 55, ObservedAtTurn = 55, FirstSeenTurn = 55, IsNewThisTurn = true,
                    Fields = new() { ["OtherEmpireIndex"] = "2", ["IsSiege"] = "True", ["IsRetreat"] = "True", ["BattlePosition"] = "(3,1#23)" }
                });
                var cmd = new GameActionCommandDto { ActionId = "occ-abandon", ActionType = "manage_siege", Parameters = new() { ["battleGuid"] = "900", ["decision"] = "abandon" } };
                var ticket = new GameActionResultDto { ActionId = "occ-abandon", ActionType = "manage_siege", Succeeded = true, OrderType = "OrderBattleAbandonSiege", OrderResponse = "Valid", PostOrderResponse = "Valid" };
                var ok = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, after);
                Assert(ok.Outcome == OrderOutcomeKind.Applied && ok.Feedback.Contains("abandoned", StringComparison.Ordinal),
                    $"Occluded siege abandon must be Applied; got {ok.Outcome}: {ok.Feedback}");

                aAfter.IsRetreating = false;
                Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, after).Outcome == OrderOutcomeKind.PendingOrUnverified,
                    "Occluded siege abandon without retreating main army must stay PendingOrUnverified.");
            }

            // (c) Occluded surrender
            {
                var before = BuildSiegeView(seat: 1, frame: 500, besieger: false, active: true);
                var after = BuildSiegeView(seat: 1, frame: 505, besieger: false, active: false);
                before.Settlements.Add(new() { SettlementGuid = 5050, Name = "LostCity", TileIndex = 31 });
                after.EventsAndNotifications.RecentNotifications.Add(new()
                {
                    NotificationId = 804, Category = "BattleLost", DataType = "BattleLostNotificationData",
                    ViewerEmpireIndex = 1, Turn = 55, ObservedAtTurn = 55, FirstSeenTurn = 55, IsNewThisTurn = true,
                    Fields = new() { ["OtherEmpireIndex"] = "2", ["IsSiege"] = "True", ["IsRetreat"] = "True", ["BattlePosition"] = "(11,1#31)" }
                });
                after.EventsAndNotifications.RecentNotifications.Add(new()
                {
                    NotificationId = 805, Category = "CityOwnerChanged", DataType = "CityOwnerChangedNotificationData",
                    ViewerEmpireIndex = 1, Turn = 55, ObservedAtTurn = 55, FirstSeenTurn = 55, IsNewThisTurn = true,
                    Fields = new() { ["CityGUID"] = "5050", ["NewEmpireIndex"] = "2", ["TileIndex"] = "31" }
                });
                var cmd = new GameActionCommandDto { ActionId = "occ-surrender", ActionType = "manage_siege", Parameters = new() { ["battleGuid"] = "900", ["decision"] = "surrender" } };
                var ticket = new GameActionResultDto { ActionId = "occ-surrender", ActionType = "manage_siege", Succeeded = true, OrderType = "OrderBattleSurrender", OrderResponse = "Valid", PostOrderResponse = "Valid" };
                var ok = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, after);
                Assert(ok.Outcome == OrderOutcomeKind.Applied && ok.Feedback.Contains("5050", StringComparison.Ordinal),
                    $"Occluded siege surrender must be Applied; got {ok.Outcome}: {ok.Feedback}");
            }
        });

        // R23-4: Auditor B P1-4 — transfer_units / merge_armies nomadic growth spawn
        run("R23-4: transfer_units StateDiffVerifier allows newly spawned nomadic unit when source emptied into nomadic target", () =>
        {
            static (EmpireCompleteHumanView Before, EmpireCompleteHumanView After, GameActionCommandDto Cmd, GameActionResultDto Ticket)
                BuildTransfer(bool nomadicTarget, bool emptySource, ulong[] targetAfterUnits, ulong[]? thirdArmyBeforeUnits = null, bool truncateThird = false)
            {
                var before = BuildLiveView(seat: 0, turn: 4, frame: 40);
                var after = BuildLiveView(seat: 0, turn: 4, frame: 41);
                var srcBefore = MakeArmy(0, 10, 2, 20, emptySource ? new ulong[] { 101 } : new ulong[] { 101, 102 });
                srcBefore.IsNomadic = true; srcBefore.NomadicGrowthStock = 15f;
                var dstBefore = MakeArmy(0, 20, 3, 20, 201);
                dstBefore.IsNomadic = nomadicTarget; dstBefore.NomadicGrowthStock = 10f;
                before.Military.OwnArmies.Add(srcBefore); before.Military.OwnArmies.Add(dstBefore);
                if (thirdArmyBeforeUnits != null)
                {
                    var third = MakeArmy(0, 30, 8, 20, thirdArmyBeforeUnits);
                    if (truncateThird) third.UnitsTotalCount = thirdArmyBeforeUnits.Length + 1;
                    before.Military.OwnArmies.Add(third);
                    after.Military.OwnArmies.Add(MakeArmy(0, 30, 8, 20, thirdArmyBeforeUnits));
                }
                if (!emptySource)
                {
                    var srcAfter = MakeArmy(0, 10, 2, 20, 102); srcAfter.IsNomadic = true;
                    after.Military.OwnArmies.Add(srcAfter);
                }
                var dstAfter = MakeArmy(0, 20, 3, 20, targetAfterUnits); dstAfter.IsNomadic = nomadicTarget;
                after.Military.OwnArmies.Add(dstAfter);
                var cmd = new GameActionCommandDto { ActionId = "tr-nomad", ActionType = "transfer_units", Parameters = new() { ["sourceArmyGuid"] = "10", ["targetArmyGuid"] = "20", ["unitGuids"] = "101" } };
                var ticket = new GameActionResultDto { ActionId = "tr-nomad", ActionType = "transfer_units", Succeeded = true, OrderType = "OrderTransferUnits", OrderResponse = "Valid", PostOrderResponse = "Valid", PostOrderResponseValue = 1 };
                return (before, after, cmd, ticket);
            }

            var (bOk, aOk, cOk, tOk) = BuildTransfer(nomadicTarget: true, emptySource: true, targetAfterUnits: new ulong[] { 201, 101, 9001 });
            var okRes = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cOk, tOk, bOk, aOk);
            Assert(okRes.Outcome == OrderOutcomeKind.Applied, $"Nomadic growth spawn transfer must be Applied; got {okRes.Outcome}: {okRes.Feedback}");

            var (bNon, aNon, cNon, tNon) = BuildTransfer(nomadicTarget: false, emptySource: true, targetAfterUnits: new ulong[] { 201, 101, 9001 });
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cNon, tNon, bNon, aNon).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Non-nomadic target must never accept extra unit GUIDs.");

            var (bPart, aPart, cPart, tPart) = BuildTransfer(nomadicTarget: true, emptySource: false, targetAfterUnits: new ulong[] { 201, 101, 9001 });
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cPart, tPart, bPart, aPart).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Partial transfer (source not emptied) must not accept extra unit GUIDs.");

            var (bPre, aPre, cPre, tPre) = BuildTransfer(nomadicTarget: true, emptySource: true, targetAfterUnits: new ulong[] { 201, 101, 3001 }, thirdArmyBeforeUnits: new ulong[] { 3001 });
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cPre, tPre, bPre, aPre).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Pre-existing unit GUID from another army must not be accepted as a nomadic growth spawn.");

            var (bTrunc, aTrunc, cTrunc, tTrunc) = BuildTransfer(nomadicTarget: true, emptySource: true, targetAfterUnits: new ulong[] { 201, 101, 9001 }, thirdArmyBeforeUnits: new ulong[] { 3001 }, truncateThird: true);
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cTrunc, tTrunc, bTrunc, aTrunc).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Truncated before-roster must stay PendingOrUnverified.");
        });

        // R23-5: Auditor A P1-1 & P1-6 — Orchestrator Live Society Purity
        run("R23-5: SocietyAndDiplomacyDiffVerifier uses live native effects and EconomyAndSocietyTranslator avoids hardcoded Civics_Religion06", () =>
        {
            // (a) activate_civic reads live EffectLines and suppresses static fallback on live Bridge
            {
                var before = BuildLiveView(seat: 0, turn: 30, frame: 300);
                var after = BuildLiveView(seat: 0, turn: 30, frame: 305);
                before.CultureAndCivics.CivicEffectsPopulatedByBridge = true;
                after.CultureAndCivics.CivicEffectsPopulatedByBridge = true;
                before.CultureAndCivics.Civics.Add(new()
                {
                    DefinitionName = "Civics_Army01",
                    Choices = new() { new() { ChoiceIndex = 0, Name = "Civics_Army01_Choice01", LocalizedName = "Standing Army", EffectLines = new() { "+15% Combat Strength (Live Native)" } } }
                });
                after.CultureAndCivics.Civics.Add(new()
                {
                    DefinitionName = "Civics_Army01", ActiveChoiceName = "Civics_Army01_Choice01", LocalizedActiveChoiceName = "Standing Army",
                    Choices = new() { new() { ChoiceIndex = 0, Name = "Civics_Army01_Choice01", LocalizedName = "Standing Army", EffectLines = new() { "+15% Combat Strength (Live Native)" } } }
                });
                var cmd = new GameActionCommandDto { ActionId = "civ-1", ActionType = "activate_civic", Parameters = new() { ["civicName"] = "Civics_Army01", ["choiceIndex"] = "0" } };
                var res = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cmd, new() { Succeeded = true, OrderType = "OrderEnactCivic" }, before, after);
                Assert(res.Outcome == OrderOutcomeKind.Applied && res.Feedback.Contains("+15% Combat Strength (Live Native)", StringComparison.Ordinal),
                    $"Live activate_civic must surface native EffectLines; got: {res.Feedback}");

                before.CultureAndCivics.Civics[0].Choices[0].EffectLines.Clear();
                after.CultureAndCivics.Civics[0].Choices[0].EffectLines.Clear();
                var resEmpty = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cmd, new() { Succeeded = true, OrderType = "OrderEnactCivic" }, before, after);
                Assert(resEmpty.Outcome == OrderOutcomeKind.Applied && !resEmpty.Feedback.Contains("ChoiceNote:", StringComparison.Ordinal),
                    $"Live activate_civic with empty EffectLines must not fall back to static description; got: {resEmpty.Feedback}");
            }

            // (b) choose_narrative_event legacy trait uses native description and suppresses static fallback on live Bridge
            {
                var before = BuildLiveView(seat: 0, turn: 5, frame: 50);
                var after = BuildLiveView(seat: 0, turn: 5, frame: 55);
                before.EventsAndNotifications.NarrativeListComplete = true;
                before.EventsAndNotifications.HasPendingNarrativeChoice = true;
                after.EventsAndNotifications.NarrativeListComplete = true;
                after.EventsAndNotifications.HasPendingNarrativeChoice = false;
                before.EventsAndNotifications.PendingNarrativeEvents.Add(new()
                {
                    EventGuid = 777, DefinitionName = "NarrativeEvent_Era0_Story", Title = "Story",
                    ViewerEmpireIndex = 0, ObservedAtTurn = 5, ObservedLoadId = "r23-load", TriggerTurn = 5,
                    Choices = new()
                    {
                        new()
                        {
                            ChoiceIndex = 0, Title = "Science Path", IsAvailable = true, FailureFlags = "None",
                            Effects = new() { new() { DefinitionNames = new() { "LegacyTrait_Era0_Science" }, LocalizedDescription = "+1 Science per Population (Live Native)" } }
                        }
                    }
                });
                after.EraAndCulture.LegacyTraitNames.Add("LegacyTrait_Era0_Science");
                var cmd = new GameActionCommandDto { ActionId = "ev-1", ActionType = "choose_narrative_event", Parameters = new() { ["eventGuid"] = "777", ["choiceIndex"] = "0" } };
                var ticket = new GameActionResultDto { ActionId = "ev-1", ActionType = "choose_narrative_event", Succeeded = true, OrderType = "OrderMakeNarrativeEventChoice", OrderResponse = "Valid", PostOrderResponse = "Valid" };
                var res = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cmd, ticket, before, after);
                Assert(res.Outcome == OrderOutcomeKind.Applied && res.Feedback.Contains("+1 Science per Population (Live Native)", StringComparison.Ordinal),
                    $"Live narrative legacy trait must use native description; got: {res.Feedback}");

                before.EventsAndNotifications.PendingNarrativeEvents[0].Choices[0].Effects.Clear();
                var resNoNative = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cmd, ticket, before, after);
                Assert(resNoNative.Outcome == OrderOutcomeKind.Applied &&
                       resNoNative.Feedback.Contains("**LegacyTrait_Era0_Science** (`LegacyTrait_Era0_Science`)", StringComparison.Ordinal),
                    $"Live narrative legacy trait without native text must not synthesize static description; got: {resNoNative.Feedback}");
            }

            // (c) claim_wonder reads live aw.EffectLines and suppresses static fallback on live Bridge
            {
                var before = BuildLiveView(seat: 0, turn: 30, frame: 300);
                var after = BuildLiveView(seat: 0, turn: 30, frame: 305);
                before.WondersAndProjects.ArtificialWonders.Add(new()
                {
                    DefinitionName = "Wonder_PyramidsOfGiza", LocalizedName = "Pyramids of Giza",
                    ClaimedByEmpireIndex = -1, Status = "Available", FirstOwnerFameBaseAmount = 100
                });
                after.WondersAndProjects.ArtificialWonders.Add(new()
                {
                    DefinitionName = "Wonder_PyramidsOfGiza", LocalizedName = "Pyramids of Giza",
                    ClaimedByEmpireIndex = 0, Status = "Claimed", FirstOwnerFameBaseAmount = 100,
                    EffectLines = new() { "-25% District Industry Cost (Live Native)" }
                });
                var cmd = new GameActionCommandDto { ActionId = "w-1", ActionType = "claim_wonder", Parameters = new() { ["wonderName"] = "Wonder_PyramidsOfGiza" } };
                var ticket = new GameActionResultDto { ActionId = "w-1", ActionType = "claim_wonder", Succeeded = true, OrderType = "OrderClaimArtificialWonder", OrderResponse = "Valid", PostOrderResponse = "Valid" };
                var res = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cmd, ticket, before, after);
                Assert(res.Outcome == OrderOutcomeKind.Applied && res.Feedback.Contains("-25% District Industry Cost (Live Native)", StringComparison.Ordinal),
                    $"Live claim_wonder must use native aw.EffectLines; got: {res.Feedback}");

                after.WondersAndProjects.ArtificialWonders[0].EffectLines.Clear();
                var resEmpty = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cmd, ticket, before, after);
                Assert(resEmpty.Outcome == OrderOutcomeKind.Applied && !resEmpty.Feedback.Contains("| Effects:", StringComparison.Ordinal),
                    $"Live claim_wonder with empty EffectLines must not fall back to static description; got: {resEmpty.Feedback}");
            }

            // (d) EconomyAndSocietyTranslator pick_tenet uses EmpireMiscFlags without fabricating Civics_Religion06
            {
                var vLegacy = BuildLiveView(seat: 0, turn: 40, frame: 400, bridgeVersion: "0.6.15");
                vLegacy.Religion.IsAtheist = true;
                vLegacy.Religion.Tenets.Add(new() { DefinitionName = "ReligionTenet_Tier0_Tenet01", TierIndex = 0, IsAvailable = true });
                var (err, _) = SimulationOrderToolHandler.TranslateToBridgeCommand(
                    "t-1", "pick_tenet", new() { ["tenet"] = "ReligionTenet_Tier0_Tenet01" }, vLegacy);
                Assert(err != null && err.Contains("ReligionLockedByIrreligion", StringComparison.Ordinal) &&
                       err.Contains("EmpireMiscFlags", StringComparison.Ordinal) &&
                       err.Contains("State Atheism", StringComparison.Ordinal) &&
                       !err.Contains("Civics_Religion06", StringComparison.Ordinal),
                    $"pick_tenet irreligion lock must describe EmpireMiscFlags without fabricating Civics_Religion06; got: {err}");
            }
        });

        // R23-6: Auditor B P2-2 — SetGiftAmount case-insensitive currency
        run("R23-6: diplomacy SetGiftAmount accepts case-insensitive money/influence and canonicalizes to Money/Influence for BilateralEvidence", () =>
        {
            static EmpireCompleteHumanView BuildGiftView(int frame, decimal money = 0m, decimal influence = 0m, string review = "gift-rev-1")
            {
                var v = BuildLiveView(seat: 0, turn: 50, frame: frame);
                v.Meta.KnownFameStandings.Add(new() { EmpireIndex = 0, IsSelf = true, IsAlive = true });
                v.Meta.KnownFameStandings.Add(new() { EmpireIndex = 1, IsAlive = true });
                v.Diplomacy.MajorRelations.Add(new()
                {
                    OtherEmpireIndex = 1, OtherIsAlive = true, DiplomaticState = "Peace",
                    GiftDraft = new() { Sender = 0, Recipient = 1, Review = review, Money = money, Influence = influence, Entities = new() }
                });
                return v;
            }

            var before = BuildGiftView(frame: 500);
            foreach (var (rawCur, canonical) in new[]
            {
                ("money", "Money"), ("MONEY", "Money"), (" Money ", "Money"),
                ("influence", "Influence"), ("INFLUENCE", "Influence"), (" Influence ", "Influence")
            })
            {
                var (err, cmd) = SimulationOrderToolHandler.TranslateToBridgeCommand(
                    "g-1", "diplomacy", new()
                    {
                        ["empireId"] = "1", ["action"] = "SetGiftAmount", ["currency"] = rawCur, ["amount"] = "25.5"
                    }, before);
                Assert(err == null && cmd != null && cmd.ActionType == "configure_gift" &&
                       cmd.Parameters["currency"] == canonical && cmd.Parameters["amount"] == "25.5",
                    $"SetGiftAmount currency='{rawCur}' must canonicalize to '{canonical}'; err={err}, cur={cmd?.Parameters.GetValueOrDefault("currency")}");

                var after = canonical == "Money" ? BuildGiftView(frame: 505, money: 25.5m, review: "gift-rev-2") : BuildGiftView(frame: 505, influence: 25.5m, review: "gift-rev-2");
                var ticket = new GameActionResultDto { ActionId = "g-1", ActionType = "configure_gift", Succeeded = true, OrderType = "OrderUpdateGiftFimsInfo", OrderResponse = "Valid", PostOrderResponse = "Valid" };
                var diff = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cmd!, ticket, before, after);
                Assert(diff.Outcome == OrderOutcomeKind.Applied,
                    $"Canonicalized SetGiftAmount({canonical}) must verify via BilateralEvidence; got {diff.Outcome}: {diff.Feedback}");
            }

            var (badErr, _) = SimulationOrderToolHandler.TranslateToBridgeCommand(
                "g-bad", "diplomacy", new() { ["empireId"] = "1", ["action"] = "SetGiftAmount", ["currency"] = "Population", ["amount"] = "10" }, before);
            Assert(badErr != null && badErr.Contains("InvalidGift", StringComparison.Ordinal), $"Invalid gift currency must be rejected; got: {badErr}");
        });

        // R23-7: Auditor C P1-4 #1 — offline/snapshot map_city QueuedSiteCard fallback
        run("R23-7: map_city resolves QueuedSiteCard even when live == null (offline/snapshot fallback)", () =>
        {
            const string district = "Extension_Base_Food";
            const string otherDistrict = "Extension_Base_PublicOrder";
            const string wonder = "Wonder_PyramidsOfGiza";

            var v = BuildLiveView(seat: 3, turn: 47, frame: 8039, width: 76, height: 43);
            var city = new SettlementCompleteState
            {
                SettlementGuid = 827, Status = "City", IsAbleToProduce = true,
                MainTerritoryIndex = 38, ObservedConstructionQueueLength = 3, Name = "Fixture"
            };
            v.Settlements.Add(city);
            v.Map.ExploredTerritories.Add(new() { TerritoryIndex = 38, SettlementGuid = 827, OwnerEmpireIndex = 3 });
            foreach (var (idx, col, row, def, cost) in new[]
            {
                (0, 45, 14, district, 438m),
                (1, 47, 14, otherDistrict, 418m),
                (2, 71, 27, wonder, 1200m)
            })
            {
                int tile = row * 76 + col;
                city.ConstructionQueue.Add(new()
                {
                    QueueIndex = idx, ConstructionId = 9007199254740993UL + (ulong)idx,
                    DefinitionName = def, Category = "ExtensionDistrict",
                    TargetColumn = col, TargetRow = row, TargetTileIndex = tile, FailureFlags = "None",
                    Presentation = new()
                    {
                        ProductionCostExact = cost, ProductionInvestedExact = 0m,
                        ProductionTurns = 1, RemainingProductionTurns = 3,
                        FailureFlags = "None", Frozen = false, Started = false
                    }
                });
                v.Map.ExploredHexTiles.Add(new() { TileIndex = tile, Column = col, Row = row, TerritoryIndex = 38, VisibilityState = "LiveVisible" });
            }
            v.Map.ExploredHexTiles.Add(new() { TileIndex = 14 * 76 + 46, Column = 46, Row = 14, TerritoryIndex = 38, VisibilityState = "LiveVisible" });
            city.AvailableConstructions.Add(new()
            {
                DefinitionName = district, IsAvailable = true, IsPositionable = true,
                IsEmpireWideConstruction = false, IsArtificialWonder = false, IsSharedParticipation = false, AllowsBoroughExtension = true
            });

            var offlineCtx = new ToolSessionContext(47, 3, new(), bridge: null!, recorder: null!, manuals: null!);
            var handler = new InspectionAndMetaToolHandler();
            var spec = TurnToolCatalog.AllSpecs["map_city"];

            var rFood = handler.ExecuteAsync(offlineCtx, new() { Id = "q1", Name = "map_city" }, spec,
                new() { ["cityId"] = "827", ["previewItem"] = district, ["x"] = "45", ["y"] = "14", ["compact"] = "true" }, v, default).GetAwaiter().GetResult();
            Assert(rFood.Succeeded && rFood.Feedback.Contains("is already queued", StringComparison.Ordinal) &&
                   rFood.Feedback.Contains("ProductionCost=438", StringComparison.Ordinal) &&
                   !rFood.Feedback.Contains("Engine placement tooltip (45,14) unavailable", StringComparison.Ordinal),
                $"Offline map_city on queued repeatable district must return QueuedSiteCard; got:\n{rFood.Feedback}");

            var rWonder = handler.ExecuteAsync(offlineCtx, new() { Id = "q2", Name = "map_city" }, spec,
                new() { ["cityId"] = "827", ["previewItem"] = wonder, ["x"] = "71", ["y"] = "27", ["compact"] = "true" }, v, default).GetAwaiter().GetResult();
            Assert(rWonder.Succeeded && rWonder.Feedback.Contains("[2] (71,27) " + wonder + " is already queued", StringComparison.Ordinal) &&
                   rWonder.Feedback.Contains("ProductionCost=1200", StringComparison.Ordinal) &&
                   !rWonder.Feedback.Contains("Engine placement tooltip (71,27) unavailable", StringComparison.Ordinal),
                $"Offline map_city on queued wonder (71,27) must return QueuedSiteCard; got:\n{rWonder.Feedback}");

            var rOther = handler.ExecuteAsync(offlineCtx, new() { Id = "q3", Name = "map_city" }, spec,
                new() { ["cityId"] = "827", ["previewItem"] = district, ["x"] = "47", ["y"] = "14", ["compact"] = "true" }, v, default).GetAwaiter().GetResult();
            Assert(rOther.Succeeded && rOther.Feedback.Contains("has a different queued definition", StringComparison.Ordinal) &&
                   !rOther.Feedback.Contains("ProductionCost=418", StringComparison.Ordinal),
                $"Offline map_city on differently queued hex must report different queued definition without leaking cost; got:\n{rOther.Feedback}");

            var rEmpty = handler.ExecuteAsync(offlineCtx, new() { Id = "q4", Name = "map_city" }, spec,
                new() { ["cityId"] = "827", ["previewItem"] = district, ["x"] = "46", ["y"] = "14", ["compact"] = "true" }, v, default).GetAwaiter().GetResult();
            Assert(rEmpty.Succeeded && !rEmpty.Feedback.Contains("is already queued", StringComparison.Ordinal) &&
                   rEmpty.Feedback.Contains("Engine placement tooltip (46,14) unavailable", StringComparison.Ordinal),
                $"Offline map_city on unqueued hex must keep standard unavailable tooltip; got:\n{rEmpty.Feedback}");
        });

        // R23-8: Auditor C P1-5 — WatchSeries live-match late-finishing seats cache
        run("R23-8: WatchSeries invalidates cache immediately when Seats 1..3 finish the latest Running turn without waiting for T+1", () =>
        {
            var asm = LoadWebDashboardAssembly();
            var libType = asm.GetType("HumankindArena.WebDashboard.WatchLibrary")!;
            string tempRoot = Path.Combine(Path.GetTempPath(), "hk_r23_watch_" + Guid.NewGuid().ToString("N"));
            try
            {
                string runDir = Path.Combine(tempRoot, "live_running_match");
                Directory.CreateDirectory(Path.Combine(runDir, "turns", "turn_0001"));
                File.WriteAllText(Path.Combine(runDir, "match_manifest.json"), JsonSerializer.Serialize(new
                {
                    GameId = "game-r23-live", LoadId = "load-r23", Status = "Running",
                    NumberOfMajorEmpires = 4, FirstRecordedTurn = 1, LastRecordedTurn = 1,
                    TotalLlmCalls = 4, StartedAtUtc = "2026-12-17T00:00:00Z",
                    RedactedConfig = new { RunName = "R23 Live Test", PlayerSeats = new[] { 0, 1, 2, 3 } }
                }));

                static object SeatView(int seat, double fame, double money) => new
                {
                    Meta = new { GameId = "game-r23-live", LoadId = "load-r23", Turn = 1, SandboxFrame = 100 + seat, EmpireIndex = seat, NumberOfMajorEmpires = 4, WorldWidth = 10, WorldHeight = 10, OwnFame = fame, OwnFameExact = (decimal)fame },
                    EraAndCulture = new { CurrentEraIndex = 0, CurrentFactionName = $"Culture_{seat}" },
                    Economy = new { MoneyStock = money, MoneyNet = 5.0, InfluenceStock = 10.0, ResearchNet = 3.0, TotalCitiesPopulation = 2 },
                    Military = new { OwnArmies = Array.Empty<object>(), ActiveBattles = Array.Empty<object>(), ActiveSieges = Array.Empty<object>() },
                    Settlements = Array.Empty<object>(),
                    Diplomacy = new { NumberOfWars = 0, Demands = Array.Empty<object>(), SurrenderPropositions = Array.Empty<object>() },
                    Technology = new { CompletedCount = 0 }
                };

                WriteGzipJson(Path.Combine(runDir, "turns", "turn_0001", "empire_0", "human_view.json.gz"), SeatView(0, 100, 50));

                using var lib = (IDisposable)Activator.CreateInstance(
                    libType, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public, null,
                    new object[] { tempRoot, string.Empty, "http://127.0.0.1:18780" }, null)!;
                var listMethod = libType.GetMethod("List", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;
                var seriesMethod = libType.GetMethod("Series", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;

                var archives = (Array)listMethod.Invoke(lib, new object[] { true })!;
                Assert(archives.Length == 1, $"Expected 1 Running archive, got {archives.Length}.");
                var archive = archives.GetValue(0)!;

                static int[] ExtractSeats(Array? lines) =>
                    lines == null ? Array.Empty<int>()
                    : lines.Cast<object>().Select(l => (int)l.GetType().GetProperty("Seat")!.GetValue(l)!).OrderBy(x => x).ToArray();

                var god1 = (Array?)seriesMethod.Invoke(lib, new object[] { archive, -1 });
                Assert(ExtractSeats(god1).SequenceEqual(new[] { 0 }), $"Initial god series should contain only Seat 0; got [{string.Join(",", ExtractSeats(god1))}].");
                Assert(seriesMethod.Invoke(lib, new object[] { archive, 1 }) == null, "Seat 1 series must be null before empire_1 finishes Turn 1.");

                WriteGzipJson(Path.Combine(runDir, "turns", "turn_0001", "empire_1", "human_view.json.gz"), SeatView(1, 110, 60));
                WriteGzipJson(Path.Combine(runDir, "turns", "turn_0001", "empire_2", "human_view.json.gz"), SeatView(2, 120, 70));
                WriteGzipJson(Path.Combine(runDir, "turns", "turn_0001", "empire_3", "human_view.json.gz"), SeatView(3, 130, 80));

                var god2 = (Array?)seriesMethod.Invoke(lib, new object[] { archive, -1 });
                Assert(ExtractSeats(god2).SequenceEqual(new[] { 0, 1, 2, 3 }), $"God series must immediately reflect Seats 1..3 on same Running turn; got [{string.Join(",", ExtractSeats(god2))}].");
                var seat1After = (Array?)seriesMethod.Invoke(lib, new object[] { archive, 1 });
                Assert(ExtractSeats(seat1After).SequenceEqual(new[] { 1 }), $"Seat 1 series must immediately appear on same Running turn; got [{string.Join(",", ExtractSeats(seat1After))}].");

                string seat0Path = Path.Combine(runDir, "turns", "turn_0001", "empire_0", "human_view.json.gz");
                WriteGzipJson(seat0Path, SeatView(0, 250, 999));
                File.SetLastWriteTimeUtc(seat0Path, DateTime.UtcNow.AddSeconds(5));
                var seat0Updated = (Array?)seriesMethod.Invoke(lib, new object[] { archive, 0 });
                var seat0Points = (IList)seat0Updated!.GetValue(0)!.GetType().GetProperty("Points")!.GetValue(seat0Updated.GetValue(0)!)!;
                double? updatedFame = (double?)seat0Points[0]!.GetType().GetProperty("Fame")!.GetValue(seat0Points[0]!);
                Assert(updatedFame == 250.0, $"In-place update on latest Running turn must refresh cached value; got Fame={updatedFame}.");
            }
            finally
            {
                if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
            }
        });

        // R23-9: Auditor C P2 #7 & #6 — CSV Formula Injection & territoryId/empireId Normalization
        run("R23-9: CsvEscape neutralizes spreadsheet formulas while preserving numbers, and territoryId/empireId accept integers and numeric strings", () =>
        {
            var asm = LoadWebDashboardAssembly();
            var svcType = asm.GetType("HumankindArena.WebDashboard.LiveTelemetryService")!;
            var csvEscape = svcType.GetMethod("CsvEscape", BindingFlags.NonPublic | BindingFlags.Static)!;
            string Esc(string? s) => (string)csvEscape.Invoke(null, new object?[] { s })!;

            Assert(Esc("Alpha, \"The Great\"\nLine2") == "\"Alpha, \"\"The Great\"\" Line2\"", "Existing RFC 4180 quoting must remain unchanged.");
            Assert(Esc("=HYPERLINK(\"a\",\"b\")") == "\"'=HYPERLINK(\"\"a\"\",\"\"b\"\")\"", $"Formula =HYPERLINK must be neutralized; got: {Esc("=HYPERLINK(\"a\",\"b\")")}");
            Assert(Esc("@SUM(A1)") == "'@SUM(A1)", $"Formula @SUM must be neutralized; got: {Esc("@SUM(A1)")}");
            Assert(Esc("+cmd|' /C calc'!A0").StartsWith("'+", StringComparison.Ordinal), "Leading + formula must be neutralized.");
            Assert(Esc("-2+3") == "'-2+3", $"Leading - formula must be neutralized; got: {Esc("-2+3")}");
            Assert(Esc("  =1+1") == "'  =1+1", $"Whitespace-padded = formula must be neutralized; got: {Esc("  =1+1")}");
            Assert(Esc("\t=1+1") == "'\t=1+1", $"Tab-prefixed formula must be neutralized; got: {Esc("\t=1+1")}");
            Assert(Esc("-9.5") == "-9.5" && Esc("-12.5") == "-12.5" && Esc("+3") == "+3" && Esc("42") == "42",
                $"Legitimate finite numeric values must export cleanly; got -9.5=>{Esc("-9.5")}, +3=>{Esc("+3")}");

            string tempRoot = Path.Combine(Path.GetTempPath(), "hk_r23_csv_" + Guid.NewGuid().ToString("N"));
            try
            {
                string runDir = Path.Combine(tempRoot, "run_csv");
                Directory.CreateDirectory(runDir);
                File.WriteAllText(Path.Combine(runDir, "match_manifest.json"), JsonSerializer.Serialize(new
                {
                    GameId = "g-csv", Status = "Completed", NumberOfMajorEmpires = 1,
                    RedactedConfig = new { RunName = "CSV Test", PlayerSeats = new[] { 0 } }
                }));
                File.WriteAllText(Path.Combine(runDir, "turn_metrics.jsonl"),
                    JsonSerializer.Serialize(new
                    {
                        Turn = 42, TimestampUtc = "2026-12-17T01:00:00Z", TurnElapsedMs = 120.5,
                        Empires = new[]
                        {
                            new
                            {
                                EmpireIndex = 0, EmpireName = "=HYPERLINK(\"x\",\"y\")", CurrentFactionLocalizedName = "@SUM(A1)",
                                EraIndex = 1, EraStarsCount = 3, Fame = 100.0, CityCount = 1,
                                MoneyStock = 50.0, MoneyNet = -9.5, InfluenceStock = 20.0, InfluenceNet = -12.5,
                                ResearchNet = 10.0, Stability = 85.0
                            }
                        }
                    }) + "\n");

                var svc = Activator.CreateInstance(svcType, new object[] { tempRoot, "http://127.0.0.1:18765" })!;
                var resolveExport = svcType.GetMethod("TryResolveExportRun")!;
                object?[] rArgs = { "run_csv", "turn_metrics.jsonl", null, null, null, 0 };
                Assert((bool)resolveExport.Invoke(svc, rArgs)!, "TryResolveExportRun failed.");
                using var ms = new MemoryStream();
                ((Task)svcType.GetMethod("StreamTurnsCsvAsync")!.Invoke(svc, new object?[] { rArgs[2], rArgs[3], ms, CancellationToken.None })!).GetAwaiter().GetResult();
                string csv = Encoding.UTF8.GetString(ms.ToArray());
                Assert(csv.Contains("\"'=HYPERLINK(\"\"x\"\",\"\"y\"\")\"", StringComparison.Ordinal) &&
                       csv.Contains("'@SUM(A1)", StringComparison.Ordinal) &&
                       csv.Contains(",42,", StringComparison.Ordinal) &&
                       csv.Contains(",-9.5,", StringComparison.Ordinal) &&
                       csv.Contains(",-12.5,", StringComparison.Ordinal),
                    $"Exported turns.csv must neutralize formula text while keeping numeric columns clean:\n{csv}");
            }
            finally
            {
                if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
            }

            var mapView = BuildLiveView(seat: 0, turn: 10, frame: 100);
            mapView.Map.ExploredTerritories.Add(new() { TerritoryIndex = 7, OwnerEmpireIndex = 0, SettlementStatus = "City", SettlementGuid = 300 });
            mapView.Map.ExploredHexTiles.Add(new() { TileIndex = 0, Column = 0, Row = 0, TerritoryIndex = 7, VisibilityState = "LiveVisible" });
            mapView.Settlements.Add(new() { SettlementGuid = 300, Status = "City", MainTerritoryIndex = 0, AttachedTerritoryIndices = new() { 7 } });
            mapView.Diplomacy.MajorRelations.Add(new() { OtherEmpireIndex = 2, OtherIsAlive = true, DiplomaticState = "Peace" });

            foreach (var (tool, intJson, strJson) in new[]
            {
                ("map_hex", "{\"territoryId\":7}", "{\"territoryId\":\"7\"}"),
                ("map_atlas", "{\"scope\":\"empire\",\"empireId\":0}", "{\"scope\":\"empire\",\"empireId\":\"0\"}"),
                ("map_pins", "{\"type\":\"frontiers\",\"territoryId\":7}", "{\"type\":\"frontiers\",\"territoryId\":\"7\"}")
            })
            {
                bool okInt = TurnToolCatalog.TryParseArguments(tool, intJson, out var pInt);
                bool okStr = TurnToolCatalog.TryParseArguments(tool, strJson, out var pStr);
                Assert(okInt && okStr, $"TryParseArguments failed for {tool} int/string forms.");
                var rInt = InspectionAndMetaToolHandler.ReadMapPage(mapView, 0, 10, TurnToolCatalog.AllSpecs[tool], pInt!);
                var rStr = InspectionAndMetaToolHandler.ReadMapPage(mapView, 0, 10, TurnToolCatalog.AllSpecs[tool], pStr!);
                Assert(rInt.Succeeded && rStr.Succeeded && rInt.Feedback == rStr.Feedback,
                    $"{tool} integer vs string argument mismatch: int={rInt.Succeeded}, str={rStr.Succeeded}");
            }

            foreach (var (tool, intJson, strJson, expectedParam, expectedVal) in new[]
            {
                ("diplomacy", "{\"empireId\":2,\"action\":\"DeclareWar\"}", "{\"empireId\":\"2\",\"action\":\"DeclareWar\"}", "otherEmpireIndex", "2"),
                ("detach_territory", "{\"cityId\":\"300\",\"territoryId\":7}", "{\"cityId\":\"300\",\"territoryId\":\"7\"}", "territoryIndex", "7"),
                ("city_admin", "{\"op\":\"buy_territory\",\"cityId\":\"300\",\"territoryId\":7}", "{\"op\":\"buy_territory\",\"cityId\":\"300\",\"territoryId\":\"7\"}", "territoryIndex", "7"),
                ("use_affinity", "{\"ability\":\"aesthete_culture_bomb\",\"territoryId\":7}", "{\"ability\":\"aesthete_culture_bomb\",\"territoryId\":\"7\"}", "territoryIndex", "7")
            })
            {
                bool okInt = TurnToolCatalog.TryParseArguments(tool, intJson, out var pInt);
                bool okStr = TurnToolCatalog.TryParseArguments(tool, strJson, out var pStr);
                Assert(okInt && okStr, $"TryParseArguments failed for {tool}.");
                var (eInt, cInt) = SimulationOrderToolHandler.TranslateToBridgeCommand("p-i", tool, pInt!, mapView);
                var (eStr, cStr) = SimulationOrderToolHandler.TranslateToBridgeCommand("p-s", tool, pStr!, mapView);
                Assert(eInt == null && eStr == null && cInt != null && cStr != null &&
                       cInt.Parameters[expectedParam] == expectedVal && cStr.Parameters[expectedParam] == expectedVal,
                    $"{tool} must translate integer & numeric-string args identically to {expectedParam}={expectedVal}; eInt={eInt}, eStr={eStr}");
            }
        });

        // R23-10: Source hygiene & line-cap invariants
        run("R23-10: R23 modified files satisfy line-cap and zero-hardcoding hygiene invariants", () =>
        {
            string[] cap980 =
            {
                "src/HumankindArena.Orchestrator/Tools/Simulation/Validators/LegalityPreflights.cs",
                "src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/FieldOperationEvidence.cs",
                "src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/ClosedSiegeEvidence.cs",
                "src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/RosterEvidence.cs",
                "src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/SocietyAndDiplomacyDiffVerifier.cs",
                "src/HumankindArena.Orchestrator/Tools/Simulation/Translators/EconomyAndSocietyTranslator.cs",
                "src/HumankindArena.Orchestrator/Tools/Simulation/Translators/DiplomacyTranslator.cs",
                "src/HumankindArena.Orchestrator/Tools/Simulation/Translators/CityAdminTranslator.cs",
                "src/HumankindArena.Orchestrator/Tools/Simulation/Translators/AffinityTargetTranslator.cs",
                "src/HumankindArena.Orchestrator/Tools/InspectionAndMetaToolHandler.cs",
                "src/HumankindArena.Orchestrator/Tools/InspectionAndMetaToolHandler.Placement.cs",
                "src/HumankindArena.WebDashboard/Watch/WatchSeries.cs",
                "src/HumankindArena.WebDashboard/Watch/WatchLibrary.cs",
                "src/HumankindArena.WebDashboard/Telemetry/LiveTelemetryService.ResearchExport.cs",
                "src/HumankindArena.Orchestrator/Tests/Round23OrchestratorActionsAndPlatform20Tests.cs"
            };
            foreach (string rel in cap980)
            {
                int lines = ReadRepo(rel).Split('\n').Length;
                Assert(lines <= 980, $"{rel} exceeded 980-line hygiene cap ({lines} lines).");
            }

            string preflightCode = StripComments(ReadRepo("src/HumankindArena.Orchestrator/Tools/Simulation/Validators/LegalityPreflights.cs"));
            Assert(!preflightCode.Contains("OwnTerritoryCannotRansack", StringComparison.Ordinal),
                "LegalityPreflights.cs must not reintroduce false OwnTerritoryCannotRansack rejection.");

            string econCode = StripComments(ReadRepo("src/HumankindArena.Orchestrator/Tools/Simulation/Translators/EconomyAndSocietyTranslator.cs"));
            Assert(!econCode.Contains("Civics_Religion06", StringComparison.Ordinal),
                "EconomyAndSocietyTranslator.cs must not hardcode Civics_Religion06.");
        });
    }
}
