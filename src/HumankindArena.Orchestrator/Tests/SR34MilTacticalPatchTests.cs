using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-34 military/tactical Gate-1 regression suite:
/// - SR34-MT-1: CannotIncludeRetreatingArmy guard, PositionCheck readout, BattleScope leak gate, F07/E24 pin.
/// - SR34-MT-2: Order 137 attribution DTO/telemetry, lock-safe Bridge recording, pinned verdict strings.
/// - SR34-MT-3: CityFlags numeric bitmask (&amp; 2) occupation vs ownership &amp; ClosedSiegeEvidence stage tags.
/// - SR34-MT-4: settler_found / move_settler_found schema + validator &amp; X-2 DLC6 army_cursor gating.
/// - SR34-MT-5: Hygiene (line caps, EOL preserving CRLF, zero BOM, zero secrets, PY_COUNT == 0).
/// </summary>
public static class SR34MilTacticalPatchTests
{
    public static void Register(Action<string, Action> run)
    {
        run("SR34-MT-1: CannotIncludeRetreatingArmy blocks retreating/PositionCheck joins, renders hint, and gates PositionJoinFailure in BattleScope", () =>
        {
            var view = MakeBaseView(expansionActive: true);
            var retreating = MakeArmy(3636UL, 0, 11, isRetreating: true);
            var ready = MakeArmy(3637UL, 0, 12, isRetreating: false);
            view.Military.OwnArmies.Add(retreating);
            view.Military.OwnArmies.Add(ready);
            var posFail = new EngineFlags { EnumType = "BattleReinforcementFailureFlags", MaskHex = "0x800", Names = new[] { "CannotIncludeRetreatingArmy" } };
            var battle = MakeBattle(8532UL, 10, new List<BattleReinforcementDto>
            {
                new() { ArmyGuid = 3636UL, EmpireIndex = 0, TileIndex = 11, OwnCandidate = true, IsVisibleToViewer = true, CanJoin = true, CanJoinHere = true, PositionJoinAllowed = false, PositionJoinFailure = posFail, PositionJoinCheckFrame = 42, OrderCheckFrame = 42 },
                new() { ArmyGuid = 3637UL, EmpireIndex = 0, TileIndex = 12, OwnCandidate = true, IsVisibleToViewer = true, CanJoin = true, CanJoinHere = true, PositionJoinAllowed = false, PositionJoinFailure = posFail, PositionJoinCheckFrame = 42, OrderCheckFrame = 42 }
            });
            view.Military.ActiveBattles.Add(battle);

            foreach (string act in new[] { "join_battle", "reinforce_battle", "goto_and_join_battle" })
            {
                var p = new Dictionary<string, string> { ["armyGuid"] = "3636", ["battleGuid"] = "8532" };
                if (act == "goto_and_join_battle") p["tileIndex"] = "10";
                string? err = SimulationOrderToolHandler.ValidateAgainstLiveState(new GameActionCommandDto { ActionType = act, Parameters = p }, view);
                Assert(err != null && err.Contains("ERROR [CannotIncludeRetreatingArmy]", StringComparison.Ordinal), $"Retreat block {act}: {err}");
            }
            string? posErr = SimulationOrderToolHandler.ValidateAgainstLiveState(new GameActionCommandDto { ActionType = "reinforce_battle", Parameters = new Dictionary<string, string> { ["armyGuid"] = "3637", ["battleGuid"] = "8532" } }, view);
            Assert(posErr != null && posErr.Contains("ERROR [CannotIncludeRetreatingArmy]", StringComparison.Ordinal) && posErr.Contains("@F42", StringComparison.Ordinal), $"PosCheck block: {posErr}");
            string statusTrue = ReinforcementReadout.ThreeLevelStatus(battle.Reinforcements[0]);
            Assert(statusTrue.Contains("OrderCheck returned True, but PositionCheck blocked", StringComparison.Ordinal) && statusTrue.Contains("army is retreating; wait until retreat finishes before reinforcing", StringComparison.Ordinal), $"ThreeLevelStatus: {statusTrue}");
            var falseRow = new BattleReinforcementDto { ArmyGuid = 3638UL, EmpireIndex = 0, TileIndex = 12, OwnCandidate = true, IsVisibleToViewer = true, CanJoinHere = false, PositionJoinAllowed = false, PositionJoinFailure = posFail };
            Assert(ReinforcementReadout.ThreeLevelStatus(falseRow).Contains("army is retreating; wait until retreat finishes before reinforcing", StringComparison.Ordinal), "Retreat hint missing when CanJoinHere=false.");
            var reportLines = V065FollowupRenderFacts.BuildBattleReportPanelLines(battle, view, highCapacity: true);
            Assert(reportLines.Any(l => l.Contains("PositionBlocked=CannotIncludeRetreatingArmy", StringComparison.Ordinal)), "V065 PositionBlocked missing.");
            var visible = new HashSet<int> { 10, 11, 12 };
            Assert(BattleScope.IsSafe(view, visible, out string okReason), $"BattleScope valid failed: {okReason}");
            battle.Reinforcements[1].PositionJoinAllowed = true;
            Assert(!BattleScope.IsSafe(view, visible, out string leakReason) && leakReason == "BattleScope.Reinforcements", $"Leak gate failed: {leakReason}");
            battle.Reinforcements[1].PositionJoinAllowed = false;
            battle.Reinforcements[1].PositionJoinFailure = new EngineFlags { EnumType = "BattleReinforcementFailureFlags", MaskHex = "0x1", Names = new[] { "InternalOnlyFlag" } };
            Assert(!BattleScope.IsSafe(view, visible, out string nonPubReason) && nonPubReason == "BattleScope.Reinforcements", $"Non-public gate failed: {nonPubReason}");
            string root = FindRepoRoot();
            Assert(File.ReadAllText(Path.Combine(root, "src/HumankindLLMBridge/Extractors/OwnReinforcementFacts.cs")).Contains("DirectJoinFailure = null,", StringComparison.Ordinal), "F07/E24 pin broken.");
            string milOrders = File.ReadAllText(Path.Combine(root, "src/HumankindLLMBridge/Orders/MilitaryAndCombatOrders.cs"));
            Assert(milOrders.Contains("army.IsRetreating", StringComparison.Ordinal) && milOrders.Contains("!cur.IsRetreating", StringComparison.Ordinal), "Bridge IsRetreating guard missing.");
        });

        run("SR34-MT-2: Order 137 attribution DTO, lock-safe Bridge recording, state-17 lock, and pinned verdict strings", () =>
        {
            var stats = new BattleAckShimStatsDto();
            Assert(stats.RecentOrder137Initiators != null && stats.RecentOrder137Initiators.Count == 0, "RecentOrder137Initiators must default empty.");
            var rec = new BattleResultAckAttributionDto { BattleGuid = 77UL, EmpireIndex = 0, OrderId = BattleAckShimConstants.OrderIdResultAck, Initiator = "PlayerTool", ActionId = "a1" };
            Assert(rec.OrderId == 137 && rec.Initiator == "PlayerTool" && rec.ActionId == "a1", "Unexpected attribution DTO fields.");
            string root = FindRepoRoot();
            string shim = File.ReadAllText(Path.Combine(root, "src/HumankindLLMBridge/Orders/ZeroRenderBattleAckShim.cs"));
            Assert(shim.Contains("item.BattleState != BattleAckShimConstants.StateResultAcknowledge", StringComparison.Ordinal), "State-17 lock broken.");
            Assert(shim.Contains("else if (item.OrderId == BattleAckShimConstants.OrderIdResultAck) RecordOrder137Initiator(", StringComparison.Ordinal) && shim.Contains("case BattleAckShimConstants.OrderIdResultAck: _order137Count++; break;", StringComparison.Ordinal), "Order 137 initiator must be recorded outside StatsLock.");
            Assert(File.ReadAllText(Path.Combine(root, "src/HumankindLLMBridge/Orders/PlayerBattleOrders.cs")).Contains("ZeroRenderBattleAckShim.RecordOrder137Initiator(guid, viewer, \"PlayerTool\", id);", StringComparison.Ordinal), "PlayerBattleOrders attribution missing.");
            const string pin = "[Stage=BattleResultAcknowledged; DistinctFrom=ack_battle_aftermath,TurnRelease]";
            Assert(File.ReadAllText(Path.Combine(root, "src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/BattleOrderEvidence.cs")).Contains($"{pin} [Initiator=PlayerTool]", StringComparison.Ordinal) && File.ReadAllText(Path.Combine(root, "src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/TacticalReceipt.cs")).Contains($"{pin} [Initiator=PlayerTool]", StringComparison.Ordinal), "Pinned verdict + [Initiator=PlayerTool] missing.");
        });

        run("SR34-MT-3: OccupationReading parses numeric CityFlags bitmask (& 2) and ClosedSiegeEvidence tags occupation vs ownership", () =>
        {
            Assert(OccupationReading.Captured(new SettlementCompleteState { Status = "City", CityFlags = "2" }), "CityFlags 2 must be captured.");
            Assert(OccupationReading.Captured(new SettlementCompleteState { Status = "City", CityFlags = "3" }), "CityFlags 3 must be captured.");
            Assert(OccupationReading.Captured(new SettlementCompleteState { Status = "City", CityFlags = "Captured" }), "CityFlags Captured must be captured.");
            Assert(OccupationReading.Captured(new SettlementCompleteState { Status = "City", CityFlags = "Besieged,Captured" }), "CityFlags Besieged,Captured must be captured.");
            foreach (string neg in new[] { "1", "128", "0", "-1", "None" })
                Assert(!OccupationReading.Captured(new SettlementCompleteState { Status = "City", CityFlags = neg }), $"CityFlags '{neg}' must not be captured.");
            Assert(!OccupationReading.Captured(new SettlementCompleteState { Status = "Outpost", CityFlags = "2" }), "Non-City outpost must not be captured.");
            string cse = File.ReadAllText(Path.Combine(FindRepoRoot(), "src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/ClosedSiegeEvidence.cs"));
            Assert(cse.Contains("[Stage=CityOccupied; OwnerTransfer=PendingPeaceOrSurrender", StringComparison.Ordinal) && cse.Contains("DiplomaticViewerRules.KnowsMajor(after.Meta,capturedRow.OriginalEmpireIndex)", StringComparison.Ordinal) && cse.Contains("[Stage=CityControlTransferred; OwnershipVerified=SeeCityOwnerChanged]", StringComparison.Ordinal) && cse.Contains("[Stage=CityControlLost; TreatyOwnership=Separate]", StringComparison.Ordinal), "ClosedSiegeEvidence stage tags missing.");
        });

        run("SR34-MT-4: settler_found/move_settler_found schema+validator and X-2 DLC6 army_cursor gating", () =>
        {
            var baseView = MakeBaseView(expansionActive: false);
            var scout = MakeArmy(500UL, 0, 5, isRetreating: false);
            baseView.Military.OwnArmies.Add(scout);
            string[] dlc6 = { "WatchCity", "ManipulateCity", "DisruptDistrict", "ExploitDistrict" };
            var curParamsOff = new JsonObject { ["properties"] = new JsonObject { ["cursor"] = new JsonObject() } };
            DynamicActionSchemaPersonalizer.EnrichMilitarySchema("army_cursor_order", curParamsOff, baseView);
            var cursorsOff = ReadExamples(curParamsOff, "cursor");
            Assert(cursorsOff.Contains("StealTerritory") && cursorsOff.Contains("StealTrade") && dlc6.All(c => !cursorsOff.Contains(c)), "Base-game StealTerritory/StealTrade must stay on and DLC6 cursors must be gated when ExpansionActive=false.");
            var viewOn = MakeBaseView(expansionActive: true);
            viewOn.Military.OwnArmies.Add(MakeArmy(501UL, 0, 5, isRetreating: false));
            var curParamsOn = new JsonObject { ["properties"] = new JsonObject { ["cursor"] = new JsonObject() } };
            DynamicActionSchemaPersonalizer.EnrichMilitarySchema("army_cursor_order", curParamsOn, viewOn);
            Assert(dlc6.All(ReadExamples(curParamsOn, "cursor").Contains), "DLC6 cursors must appear when ExpansionActive=true.");
            var viewNull = MakeBaseView(expansionActive: null);
            viewNull.Military.OwnArmies.Add(MakeArmy(502UL, 0, 5, isRetreating: false));
            var curParamsNull = new JsonObject { ["properties"] = new JsonObject { ["cursor"] = new JsonObject() } };
            DynamicActionSchemaPersonalizer.EnrichMilitarySchema("army_cursor_order", curParamsNull, viewNull);
            Assert(ReadExamples(curParamsNull, "cursor").Contains("WatchCity"), "Null ExpansionActive must fail open.");
            string? moveSettlerErr = SimulationOrderToolHandler.ValidateAgainstLiveState(new GameActionCommandDto { ActionType = "goto_and_use_settler_ability", Parameters = new Dictionary<string, string> { ["armyGuid"] = "500", ["tileIndex"] = "6" } }, baseView);
            Assert(moveSettlerErr != null && moveSettlerErr.Contains("ERROR [DontHaveSettlerAbility]", StringComparison.Ordinal) && moveSettlerErr.Contains("move_settler_found", StringComparison.Ordinal), $"move_settler_found error: {moveSettlerErr}");
            baseView.Military.ActiveBattles.Add(MakeBattle(9001UL, 10, new List<BattleReinforcementDto>()));
            var upkeepNoSettler = new JsonObject { ["properties"] = new JsonObject { ["op"] = new JsonObject() } };
            DynamicActionSchemaPersonalizer.EnrichMilitarySchema("army_upkeep", upkeepNoSettler, baseView);
            var opsNoSettler = ReadExamples(upkeepNoSettler, "op");
            Assert(!opsNoSettler.Contains("settler_found") && !opsNoSettler.Contains("move_settler_found"), "Must not emit settler ops without Settler: tag.");
            scout.IsRetreating = true;
            var upkeepRetreating = new JsonObject { ["properties"] = new JsonObject { ["op"] = new JsonObject() } };
            DynamicActionSchemaPersonalizer.EnrichMilitarySchema("army_upkeep", upkeepRetreating, baseView);
            var opsRetreating = ReadExamples(upkeepRetreating, "op");
            Assert(!opsRetreating.Contains("reinforce") && !opsRetreating.Contains("move_reinforce"), "Must suppress reinforce when all unlocked armies retreat.");
            var settler = MakeArmy(503UL, 0, 6, isRetreating: false);
            settler.AvailableUnitTags = new List<string> { "Settler:AtLeastOne" };
            baseView.Military.OwnArmies.Add(settler);
            var upkeepSettler = new JsonObject { ["properties"] = new JsonObject { ["op"] = new JsonObject() } };
            DynamicActionSchemaPersonalizer.EnrichMilitarySchema("army_upkeep", upkeepSettler, baseView);
            var opsSettler = ReadExamples(upkeepSettler, "op");
            Assert(opsSettler.Contains("settler_found") && opsSettler.Contains("move_settler_found") && opsSettler.Contains("reinforce"), "Settler-tag non-retreating army must emit settler_found, move_settler_found, and reinforce.");
        });

        run("SR34-MT-5: Hygiene (line caps, exact EOL, zero BOM, zero Python in active tree)", () =>
        {
            string root = FindRepoRoot();
            var caps = new (string Rel, int Max, bool Crlf)[]
            {
                ("src/HumankindArena.Contracts/BattleAckAttributionModels.cs", 100, false),
                ("src/HumankindArena.Contracts/BattleAckShimModels.cs", 300, false),
                ("src/HumankindLLMBridge/Orders/ZeroRenderBattleAckShim.Initiator.cs", 120, false),
                ("src/HumankindLLMBridge/Orders/ZeroRenderBattleAckShim.Telemetry.cs", 200, false),
                ("src/HumankindLLMBridge/Orders/ZeroRenderBattleAckShim.cs", 960, false),
                ("src/HumankindLLMBridge/Orders/PlayerBattleOrders.cs", 960, false),
                ("src/HumankindLLMBridge/Orders/MilitaryAndCombatOrders.cs", 1000, true),
                ("src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/BattleOrderEvidence.cs", 500, false),
                ("src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/TacticalReceipt.cs", 600, false),
                ("src/HumankindArena.CliHost/Panels/OccupationReading.cs", 900, false),
                ("src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/ClosedSiegeEvidence.cs", 980, false),
                ("src/HumankindArena.Orchestrator/Tools/Simulation/Validators/MilitaryAndSocietyValidator.cs", 1000, false),
                ("src/HumankindArena.CliHost/Panels/ReinforcementReadout.cs", 150, false),
                ("src/HumankindArena.CliHost/Panels/V065FollowupRenderFacts.cs", 950, false),
                ("src/HumankindArena.CliHost/Panels/BattleTurnPanel.cs", 950, false),
                ("src/HumankindArena.Orchestrator/BattleScope.cs", 260, false),
                ("src/HumankindArena.Orchestrator/Tools/Catalog/DynamicActionSchemaPersonalizer.Military.cs", 950, false),
                ("src/HumankindArena.Orchestrator/Tools/Catalog/MilitaryAndCombatToolDefs.cs", 250, true),
                ("src/HumankindArena.Orchestrator/Tests/SR34MilTacticalPatchTests.cs", 250, false)
            };
            foreach (var (rel, max, crlf) in caps)
            {
                byte[] raw = File.ReadAllBytes(Path.Combine(root, rel));
                Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), $"{rel} has UTF-8 BOM.");
                string text = Encoding.UTF8.GetString(raw);
                int cr = text.Count(c => c == '\r'), lf = text.Count(c => c == '\n');
                Assert(crlf ? cr == lf && lf > 0 : cr == 0 && lf > 0, $"{rel} EOL mismatch.");
                Assert(lf <= max, $"{rel} exceeds {max}L ({lf}L).");
            }
            Assert(!Directory.EnumerateFiles(root, "*.py", SearchOption.AllDirectories).Any(), "Zero .py files permitted.");
        });
    }

    private static EmpireCompleteHumanView MakeBaseView(bool? expansionActive) => new()
    {
        Meta = new TurnMetaAndVictoryState { GameId = "g1", LoadId = "l1", Turn = 10, SandboxFrame = 100, EmpireIndex = 0, NumberOfMajorEmpires = 2, WorldWidth = 10, WorldHeight = 10, IsAlive = true, BridgeVersion = "0.6.20", KnownFameStandings = new List<FameStandingDto> { new() { EmpireIndex = 1 } } },
        Diplomacy = new DiplomacyCompleteState { ExpansionActive = expansionActive },
        Military = new MilitaryCompleteState { OwnArmies = new List<ArmyCompleteState>(), VisibleForeignArmies = new List<ArmyCompleteState>(), ActiveBattles = new List<BattleCompleteState>(), ActiveSieges = new List<SiegeSummaryDto>() },
        Map = new MapVisionState { ExploredHexTiles = new List<HexTileCompleteState>() },
        UnavailableSections = new List<string>()
    };

    private static ArmyCompleteState MakeArmy(ulong guid, int owner, int tile, bool isRetreating) => new()
    {
        ArmyGuid = guid, OwnerEmpireIndex = owner, TileIndex = tile, Column = tile % 10, Row = tile / 10, IsLocked = false, IsRetreating = isRetreating, UnitsTotalCount = 1,
        Units = new List<UnitCompleteState> { new() { UnitGuid = guid * 10 + 1, DefinitionName = "Unit_Scout", HealthRatio = 1f } },
        AvailableUnitTags = new List<string>()
    };

    private static BattleCompleteState MakeBattle(ulong guid, int tile, List<BattleReinforcementDto> reinforcements) => new()
    {
        ViewerBattleSlot = 0, BattleGuid = guid, BattleTileIndex = tile, BattleColumn = tile % 10, BattleRow = tile / 10,
        AttackerEmpireIndex = 0, DefenderEmpireIndex = 1, EmpirePlayingIndex = 0, BattleState = "Deployment", IsFinished = false,
        BattleUnits = new List<BattleUnitDto>(), Reinforcements = reinforcements,
        ViewerTurn = new BattleViewerTurnDto { EmpireIndex = 0, BattleState = "Deployment", ViewerRole = "Attacker", OwnContenderVerified = true, OwnGroupRole = "Attacker", VisibleArenaTiles = new List<int> { tile }, VisibleReinforcementEdges = new List<int> { tile } }
    };

    private static string[] ReadExamples(JsonObject parameters, string prop) =>
        parameters["properties"]![prop]!["examples"]!.AsArray().Select(n => n!.GetValue<string>()).ToArray();

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) && Directory.Exists(Path.Combine(dir.FullName, "docs")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate repository root.");
    }

    private static void Assert(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
