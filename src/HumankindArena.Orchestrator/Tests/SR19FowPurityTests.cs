using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-19 FoW / cache / overflow-count regression tests:
/// - SR19-FP-1: MapAndSettlementExtractor.cs:633 gates tile.Squadron on OnOwnSquadronTile (defined in Reservist.cs)
/// - SR19-FP-2: SnapshotSyncHook.Player() keeps Round24-4 matchesOverviewFrame contract while rejecting backward frame skew
/// - SR19-FP-3: DiplomaticTelegramBus.GetRequestedFeed + BridgeHttpServer + BridgeApiClient enforce strict mailbox/observer separation
/// - SR19-FP-4: Batch2PromptFormatters.FormatPopulationAssignmentPolicyLine emits exact > +N more overflow count beyond 8 entries
/// - SR19-FP-5: BattlefieldVisibility.Project re-prunes BattleSightOnly units after Known() rewriting & report.Units redaction (SR19-P0-1)
/// - SR19-FP-6: BattleScope.IsSafe / HasSafeOperations / PlayerViewBoundary emit strictly non-leaking predicate-only reason codes
/// </summary>
public static class SR19FowPurityTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR19-FP-1: MapAndSettlementExtractor gates tile.Squadron on OnOwnSquadronTile within line caps", () =>
        {
            string root = FindRepoRoot();
            string mapExtPath = Path.Combine(root, "src/HumankindLLMBridge/Extractors/MapAndSettlementExtractor.cs");
            string reservistPath = Path.Combine(root, "src/HumankindLLMBridge/Extractors/MapAndSettlementExtractor.Reservist.cs");
            string mapExt = File.ReadAllText(mapExtPath, Encoding.UTF8);
            string reservist = File.ReadAllText(reservistPath, Encoding.UTF8);

            int mapExtLines = CountLines(mapExt);
            int reservistLines = CountLines(reservist);
            Assert(mapExtLines <= 959, $"MapAndSettlementExtractor.cs grew to {mapExtLines}L (cap 959L).");
            Assert(reservistLines <= 100, $"MapAndSettlementExtractor.Reservist.cs grew to {reservistLines}L (cap 100L).");

            Assert(mapExt.Contains("OnOwnSquadronTile(tile.Squadron.EmpireIndex, tile.Squadron.SimulationEntityGUID, t)", StringComparison.Ordinal),
                "MapAndSettlementExtractor.cs must guard tile.Squadron with OnOwnSquadronTile.");
            Assert(reservist.Contains("private static bool OnOwnSquadronTile(int ownerEmpireIndex, ulong squadronGuid, int tileIndex)", StringComparison.Ordinal) &&
                   reservist.Contains("ArmySightMembers.Squadron.IsInstanceOfType(entity)", StringComparison.Ordinal) &&
                   reservist.Contains("TryGetUnitGuid(entity) != squadronGuid", StringComparison.Ordinal) &&
                   reservist.Contains("ArmySightMembers.SquadronOwner?.GetValue(entity, null)", StringComparison.Ordinal) &&
                   reservist.Contains("pos.ToTileIndex() != tileIndex", StringComparison.Ordinal) &&
                   reservist.Contains("CaptureDiagnostics.Unavailable();", StringComparison.Ordinal),
                "OnOwnSquadronTile must verify live Squadron identity, slot, owner, tile, and report unavailable diagnostics on exception.");
        });

        run("SR19-FP-2: SnapshotSyncHook.Player() rejects backward frame skew while preserving Round24-4 matchesOverviewFrame", () =>
        {
            string root = FindRepoRoot();
            string syncHook = File.ReadAllText(Path.Combine(root, "src/HumankindLLMBridge/SnapshotSyncHook.cs"), Encoding.UTF8);
            int start = syncHook.IndexOf("internal static PlayerObservation Player(", StringComparison.Ordinal);
            int end = syncHook.IndexOf("private static int? ReadLiveSandboxFrame()", start, StringComparison.Ordinal);
            Assert(start > 0 && end > start, "Could not locate SnapshotSyncHook.Player bounds.");
            string body = syncHook.Substring(start, end - start);

            Assert(body.Contains("matchesOverviewFrame", StringComparison.Ordinal) &&
                   body.Contains("if (matchesLiveFrame || matchesOverviewFrame)", StringComparison.Ordinal) &&
                   body.Contains("liveGame.SandboxFrame >= cached.View.Meta.SandboxFrame", StringComparison.Ordinal),
                "SnapshotSyncHook.Player() must preserve Round24-4 matchesOverviewFrame while rejecting backward SandboxFrame skew.");
            Assert(CountLines(syncHook) <= 960, $"SnapshotSyncHook.cs exceeded 960L cap: {CountLines(syncHook)}L.");
        });

        run("SR19-FP-3: DiplomaticTelegramBus and BridgeHttpServer isolate player mailboxes from Observer GetAllTelegrams", () =>
        {
            string root = FindRepoRoot();
            string bus = File.ReadAllText(Path.Combine(root, "src/HumankindLLMBridge/DiplomaticTelegramBus.cs"), Encoding.UTF8);
            string server = File.ReadAllText(Path.Combine(root, "src/HumankindLLMBridge/BridgeHttpServer.cs"), Encoding.UTF8);
            string client = File.ReadAllText(Path.Combine(root, "src/HumankindArena.Orchestrator/BridgeApiClient.cs"), Encoding.UTF8);

            Assert(server.Contains("DiplomaticTelegramBus.GetRequestedFeed(req.Query)", StringComparison.Ordinal),
                "BridgeHttpServer GET /api/v1/diplomacy/telegrams must route through GetRequestedFeed.");
            Assert(bus.Contains("StrictInput.Only(p,\"empire\",\"sinceTurn\")", StringComparison.Ordinal) &&
                   bus.Contains("StrictInput.NonNegative(p,\"empire\")", StringComparison.Ordinal) &&
                   bus.Contains("if (viewerEmpireIndex<0 || viewerEmpireIndex>=majors.Length)", StringComparison.Ordinal) &&
                   bus.Contains("viewerEmpireIndex.HasValue", StringComparison.Ordinal) &&
                   bus.Contains("? GetTelegramsForEmpire(", StringComparison.Ordinal) &&
                   bus.Contains(": GetAllTelegrams(sinceTurn);", StringComparison.Ordinal),
                "DiplomaticTelegramBus must fail closed on misspelled/out-of-range empire params and restrict GetAllTelegrams to null viewerEmpireIndex.");
            Assert(client.Contains("TelegramWire.RequireObserver(feed,game,load,turn,sinceTurn,roster);", StringComparison.Ordinal),
                "BridgeApiClient.GetAllTelegramsAsync must validate observer feed boundaries.");
        });

        run("SR19-FP-4: FormatPopulationAssignmentPolicyLine emits exact > +N more overflow count beyond 8 entries", () =>
        {
            var method = typeof(TurnPromptAssembler).GetMethod(
                "FormatPopulationAssignmentPolicyLine",
                BindingFlags.NonPublic | BindingFlags.Static);
            Assert(method != null, "Could not locate TurnPromptAssembler.FormatPopulationAssignmentPolicyLine.");

            var city10 = new SettlementCompleteState
            {
                PopulationAssignmentPolicyName = "Policy_Expert",
                WorkplacePriorityOrder = new List<string>
                {
                    "Food", "Industry", "Money", "Science", "Influence", "Faith", "Stability", "Growth", "Extra1", "Extra2"
                }
            };
            var city8 = new SettlementCompleteState
            {
                PopulationAssignmentPolicyName = "Policy_Expert",
                WorkplacePriorityOrder = new List<string>
                {
                    "Food", "Industry", "Money", "Science", "Influence", "Faith", "Stability", "Growth"
                }
            };

            string line10 = (string)method!.Invoke(null, new object?[] { city10 })!;
            string line8 = (string)method.Invoke(null, new object?[] { city8 })!;

            Assert(line10.Contains("PriorityOrder=[Food > Industry > Money > Science > Influence > Faith > Stability > Growth > +2 more]", StringComparison.Ordinal),
                $"Expected > +2 more for 10 priority items, got: {line10}");
            Assert(line8.Contains("PriorityOrder=[Food > Industry > Money > Science > Influence > Faith > Stability > Growth]", StringComparison.Ordinal) &&
                   !line8.Contains("more", StringComparison.Ordinal),
                $"8 priority items must not emit overflow count, got: {line8}");
        });

        run("SR19-FP-5: BattlefieldVisibility.Project re-prunes unbacked and ambiguous BattleSightOnly rows (SR19-P0-1)", () =>
        {
            var visible = new HashSet<int> { 1990, 2066 };

            // Case A: Exact SR19-A battle=814 repro — unknown minor/wildlife EmpireIndex=72 on BattleSightOnly tile 1989.
            var wildlife = BuildBattleSightView(foeEmpire: 72, unitDef: "Animal_Bear", duplicateReportRow: false);
            var b = wildlife.Military.ActiveBattles[0];
            Assert(!BattleScope.IsSafe(wildlife, visible, out string preReason) && !string.IsNullOrEmpty(preReason),
                "Unprojected BattleSightOnly snapshot must fail BattleScope.IsSafe.");

            BattlefieldVisibility.Project(wildlife);
            Assert(b.BattleUnits.TrueForAll(u => u.TileIndex != 1989) &&
                   b.Report!.Units.TrueForAll(u => u.TileIndex != 1989),
                "Unknown wildlife/minor on BattleSightOnly tile must be stripped from both BattleUnits and Report.Units.");
            Assert(BattleScope.IsSafe(wildlife, visible, out string postReason),
                $"Projected SR19-A repro must pass BattleScope.IsSafe, got reason: {postReason}");
            Assert(postReason.Length == 0, $"Passing BattleScope.IsSafe must emit empty reason, got: {postReason}");
            PlayerViewBoundary.Check(wildlife, 2, "sr19-fp", 3);

            // Case B: Known major EmpireIndex=1 with duplicate identical BattleSightOnly report rows on tile 1989.
            var dup = BuildBattleSightView(foeEmpire: 1, unitDef: "Unit_Warrior", duplicateReportRow: true);
            var db = dup.Military.ActiveBattles[0];
            BattlefieldVisibility.Project(dup);
            Assert(db.BattleUnits.TrueForAll(u => u.TileIndex != 1989) &&
                   db.Report!.Units.TrueForAll(u => u.TileIndex != 1989),
                "Ambiguous duplicate BattleSightOnly unit and orphaned foreign report rows must both be removed.");
            Assert(BattleScope.IsSafe(dup, visible, out string dupReason),
                $"Projected duplicate BattleSightOnly view must pass BattleScope.IsSafe, got reason: {dupReason}");
            PlayerViewBoundary.Check(dup, 2, "sr19-fp", 3);
        });

        run("SR19-FP-6: PlayerViewBoundary emits non-leaking static predicate reason codes for BattleScope and HasSafeOperations", () =>
        {
            var visible = new HashSet<int> { 1990, 2066 };

            // 1. BattleScope.BattleUnitSightOnly
            var v1 = BuildBattleSightView(foeEmpire: 72, unitDef: "Animal_Bear", duplicateReportRow: false);
            BattlefieldVisibility.Project(v1);
            v1.Military.ActiveBattles[0].BattleUnits.Add(new BattleUnitDto
            {
                EmpireIndex = -1,
                State = "Deployed",
                TileIndex = 1989,
                Column = 89,
                Row = 19,
                IsVisibleToViewer = true,
                BattleSightOnly = true,
                IsDead = false,
                DefinitionName = "Animal_Bear"
            });
            Assert(!BattleScope.IsSafe(v1, visible, out string r1) && r1 == "BattleScope.BattleUnitSightOnly",
                $"Expected BattleScope.BattleUnitSightOnly, got: {r1}");
            AssertBoundaryThrowsStaticReason(v1, "BattleScope.BattleUnitSightOnly", "1989", "Animal_Bear", "72");

            // 2. BattleScope.ReportUnitForeign
            var v2 = BuildBattleSightView(foeEmpire: 72, unitDef: "Animal_Bear", duplicateReportRow: false);
            BattlefieldVisibility.Project(v2);
            v2.Military.ActiveBattles[0].Report!.Units.Add(new BattleReportUnitDto
            {
                EmpireIndex = -1,
                UnitGuid = 999999UL,
                TileIndex = 1990,
                Column = 90,
                Row = 19,
                IsVisibleToViewer = true,
                BattleUnitState = "Deployed"
            });
            Assert(!BattleScope.IsSafe(v2, visible, out string r2) && r2 == "BattleScope.ReportUnitForeign",
                $"Expected BattleScope.ReportUnitForeign, got: {r2}");
            AssertBoundaryThrowsStaticReason(v2, "BattleScope.ReportUnitForeign", "999999", "1990");

            // 3. HasSafeOperations.ForeignArmyLeak
            var v3 = BuildBattleSightView(foeEmpire: 72, unitDef: "Animal_Bear", duplicateReportRow: false);
            BattlefieldVisibility.Project(v3);
            v3.Military.VisibleForeignArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 888888UL,
                OwnerEmpireIndex = 1,
                TileIndex = 1990,
                Column = 90,
                Row = 19,
                TerritoryIndex = 0,
                IsInvisible = true
            });
            Assert(!PlayerViewBoundary.HasSafeOperations(v3, visible, out string r3) && r3 == "HasSafeOperations.ForeignArmyLeak",
                $"Expected HasSafeOperations.ForeignArmyLeak, got: {r3}");
            AssertBoundaryThrowsStaticReason(v3, "HasSafeOperations.ForeignArmyLeak", "888888", "1990");
        });
    }

    private static EmpireCompleteHumanView BuildBattleSightView(int foeEmpire, string unitDef, bool duplicateReportRow)
    {
        var v = new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                EmpireIndex = 2,
                GameId = "sr19-fp",
                LoadId = "current",
                BridgeVersion = "0.6.20",
                Turn = 3,
                SandboxFrame = 268,
                WorldWidth = 100,
                WorldHeight = 50,
                NumberOfMajorEmpires = 4,
                FameLeaderboardEnabled = true
            }
        };
        v.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = 2, IsSelf = true });
        v.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = 1, IsSelf = false });
        v.Map.HexTilesIncluded = true;
        v.Map.TotalWorldTiles = 5000;
        v.Map.ExploredTileCount = 3;
        v.Map.VisibleTileCount = 2;
        foreach (int tile in new[] { 1989, 1990, 2066 })
        {
            v.Map.ExploredHexTiles.Add(new HexTileCompleteState
            {
                TileIndex = tile,
                Column = tile % 100,
                Row = tile / 100,
                TerritoryIndex = 0,
                TerrainType = "Plain",
                BattleUnitIndex = -1,
                MovementCost = null,
                BorderDistance = -1,
                CollectibleIndex = -1,
                VisibilityState = tile == 1989 ? "ExploredFogged" : "LiveVisible"
            });
        }
        var report = new BattleReportDto
        {
            Available = true,
            SimulationBattleState = "ContenderRound",
            RoundCount = 0,
            AttackerEmpireIndex = 2,
            DefenderEmpireIndex = foeEmpire,
            AttackerTileIndex = -1,
            DefenderTileIndex = -1
        };
        report.Units.Add(new BattleReportUnitDto
        {
            EmpireIndex = 2,
            UnitGuid = 44UL,
            BattleUnitGuid = 88UL,
            TileIndex = 1990,
            Column = 90,
            Row = 19,
            BattleUnitState = "Deployed",
            IsVisibleToViewer = true,
            CanMove = true,
            CanAttack = true,
            DefinitionName = "Unit_Tribe",
            ViewerTurn = new BattleViewerUnitTurnDto { IsDeployedAndIdle = true, IsTurnFinished = false }
        });
        int foeRows = duplicateReportRow ? 2 : 1;
        for (int i = 0; i < foeRows; i++)
        {
            report.Units.Add(new BattleReportUnitDto
            {
                EmpireIndex = foeEmpire,
                TileIndex = 1989,
                Column = 89,
                Row = 19,
                BattleUnitState = "Deployed",
                IsVisibleToViewer = true,
                IsDead = false,
                IsUndeployed = false,
                DefinitionName = unitDef
            });
        }
        var b = new BattleCompleteState
        {
            BattleGuid = 814UL,
            NativeBattleIndex = 0,
            BattleState = "ContenderRound",
            IsAmbush = false,
            ArenaSize = 18,
            BattleTileIndex = 1990,
            BattleColumn = 90,
            BattleRow = 19,
            CurrentRound = 0,
            MaximumRoundCount = 3,
            AttackerEmpireIndex = 2,
            DefenderEmpireIndex = foeEmpire,
            EmpirePlayingIndex = 2,
            ViewerTurn = new BattleViewerTurnDto
            {
                EmpireIndex = 2,
                PlayerControlEnabled = true,
                BattleState = "ContenderRound",
                ViewerRole = "Attacker",
                OwnGroupRole = "Attacker",
                OwnContenderVerified = true,
                ForceAIControl = false,
                CurrentTurn = 0,
                VisibleArenaTiles = new List<int> { 1990, 2066 },
                BattleSightOnly = new List<int> { 1989 }
            },
            Report = report
        };
        b.BattleUnits.Add(new BattleUnitDto
        {
            OwnBattleUnitGuid = 88UL,
            EmpireIndex = 2,
            State = "Deployed",
            TileIndex = 1990,
            Column = 90,
            Row = 19,
            IsVisibleToViewer = true,
            BattleSightOnly = false,
            DefinitionName = "Unit_Tribe"
        });
        b.BattleUnits.Add(new BattleUnitDto
        {
            EmpireIndex = foeEmpire,
            State = "Deployed",
            TileIndex = 1989,
            Column = 89,
            Row = 19,
            IsVisibleToViewer = true,
            BattleSightOnly = true,
            IsDead = false,
            DefinitionName = unitDef
        });
        v.Military.ActiveBattles.Add(b);
        return v;
    }

    private static void AssertBoundaryThrowsStaticReason(EmpireCompleteHumanView view, string expectedReason, params string[] forbiddenSubstrings)
    {
        try
        {
            PlayerViewBoundary.Check(view, 2, "sr19-fp", 3);
        }
        catch (InvalidDataException ex)
        {
            Assert(ex.Message.Contains(expectedReason, StringComparison.Ordinal),
                $"Expected boundary exception to include '{expectedReason}', got: {ex.Message}");
            foreach (string s in forbiddenSubstrings)
                Assert(!ex.Message.Contains(s, StringComparison.Ordinal),
                    $"Boundary exception leaked '{s}': {ex.Message}");
            return;
        }
        throw new InvalidOperationException($"Expected InvalidDataException({expectedReason}) from PlayerViewBoundary.Check.");
    }

    private static int CountLines(string text) =>
        text.Length == 0 ? 0 : text.Split('\n').Length - (text.EndsWith('\n') ? 1 : 0);

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new InvalidOperationException($"Could not locate HumankindLLMArena.sln above {AppContext.BaseDirectory}.");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("ASSERTION FAILED: " + message);
    }
}
