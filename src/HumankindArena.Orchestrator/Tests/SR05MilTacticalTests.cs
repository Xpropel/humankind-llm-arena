using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// SR-05 Military &amp; Tactical Combat research-blocker closure tests:
/// - R19: steal_target &amp; leech_targets bind TileIndex, (Column, Row), TerritoryIndex, visibility, and frame.
/// - R08: Incomplete aircraft squadrons never report Patrolling (1/1) or drop unobserved aircraft;
///   ViewerArmyProjection preserves upstream unknown (-1) counts when no foreign rows are present.
/// </summary>
public static class SR05MilTacticalTests
{
    private const int Seat = 0, Turn = 200, BaseFrame = 500, Width = 20, Height = 20;
    private const int TerrIdx = 3, OtherTerrIdx = 9, LiveTile = 25, FogTile = 27;
    private const ulong ArmyGuid = 501UL;

    public static void Register(Action<string, Action> run)
    {
        run("SR05-1 (R19): steal_target binds tile, coordinates, territory, visibility, and frame fail-closed", () =>
        {
            var before = BuildR19View(BaseFrame);
            var after = BuildR19View(BaseFrame + 1);
            var req = new NativeCombatQueryRequest
            {
                Kind = CombatPreviewChecks.StealTargetKind,
                Viewer = Seat,
                GameId = before.Meta.GameId,
                LoadId = before.Meta.LoadId,
                Turn = Turn,
                ArmyGuid = ArmyGuid,
                TerritoryIndex = TerrIdx
            };
            NativeCombatQueryResponse MakeResp(int frame, bool? has, int? tile, int? col, int? row) => new()
            {
                Selection = req,
                SandboxFrame = frame,
                Succeeded = true,
                RequestStatus = "Completed",
                StealTarget = new StealTargetPreviewDto
                {
                    ArmyGuid = ArmyGuid,
                    TerritoryIndex = TerrIdx,
                    HasStealableTarget = has,
                    StealableTileIndex = tile,
                    Column = col,
                    Row = row
                }
            };

            // Normal visible matching tile & coords passes and formats exact coordinates.
            var ok = MakeResp(BaseFrame + 1, true, LiveTile, 5, 1);
            Assert(CombatPreviewChecks.SafeResponse(before, after, req, ok),
                "Valid steal_target with matching visible coords and territory must pass.");
            string okText = NativeCombatPreviewPanels.Format(after, ok);
            Assert(okText.Contains("HasStealableTarget: `true`", StringComparison.Ordinal) &&
                   okText.Contains("StealableTile: (5,1) [tile=25]", StringComparison.Ordinal),
                $"Valid steal_target formatting mismatch:\n{okText}");

            // Null coords on valid visible tile still accepted (CombatPreviews17 compatibility).
            Assert(CombatPreviewChecks.SafeResponse(before, after, req, MakeResp(BaseFrame + 1, true, LiveTile, null, null)),
                "steal_target with null coords and valid visible tile must pass.");

            // Coordinate mismatch (points to tile 27) rejected by guard AND formatter.
            var badCoords = MakeResp(BaseFrame + 1, true, LiveTile, 7, 1);
            Assert(!CombatPreviewChecks.SafeResponse(before, after, req, badCoords),
                "steal_target with mismatched (Column, Row) must fail closed.");
            string badText = NativeCombatPreviewPanels.Format(after, badCoords);
            Assert(!badText.Contains("(7,1) [tile=25]", StringComparison.Ordinal) &&
                   badText.Contains("unverified: coordinate mismatch", StringComparison.Ordinal),
                $"steal_target formatter must refuse mismatched coords:\n{badText}");

            // Half-specified coords fail closed.
            Assert(!CombatPreviewChecks.SafeResponse(before, after, req, MakeResp(BaseFrame + 1, true, LiveTile, 5, null)),
                "steal_target with half-specified coordinates must fail closed.");

            // Fogged tile fails closed.
            Assert(!CombatPreviewChecks.SafeResponse(before, after, req, MakeResp(BaseFrame + 1, true, FogTile, 7, 1)),
                "steal_target pointing to ExploredFogged tile must fail closed.");

            // Stale frame fails closed.
            Assert(!CombatPreviewChecks.SafeResponse(before, after, req, MakeResp(BaseFrame - 1, true, LiveTile, 5, 1)),
                "steal_target with stale frame must fail closed.");

            // Territory mismatch fails closed in guard AND formatter.
            var wrongTerrView = BuildR19View(BaseFrame + 1);
            wrongTerrView.Map.ExploredHexTiles.Single(h => h.TileIndex == LiveTile).TerritoryIndex = OtherTerrIdx;
            Assert(!CombatPreviewChecks.SafeResponse(before, wrongTerrView, req, ok),
                "steal_target with tile in wrong territory must fail closed.");
            string wrongTerrText = NativeCombatPreviewPanels.Format(wrongTerrView, ok);
            Assert(wrongTerrText.Contains("unverified: territory mismatch", StringComparison.Ordinal),
                $"steal_target formatter must flag territory mismatch:\n{wrongTerrText}");

            // None / false preserves HasStealableTarget=`false` AND clarifies hidden vs absent.
            var noneResp = MakeResp(BaseFrame + 1, false, null, null, null);
            Assert(CombatPreviewChecks.SafeResponse(before, after, req, noneResp),
                "steal_target with HasStealableTarget=false and null tile must pass.");
            string noneText = NativeCombatPreviewPanels.Format(after, noneResp);
            Assert(noneText.Contains("HasStealableTarget: `false`", StringComparison.Ordinal) &&
                   noneText.Contains("no visible target currently", StringComparison.Ordinal) &&
                   noneText.Contains("hidden vs absent", StringComparison.Ordinal),
                $"steal_target none wording must distinguish hidden vs absent:\n{noneText}");

            // Unknown renders `unknown`.
            string unkText = NativeCombatPreviewPanels.Format(after, MakeResp(BaseFrame + 1, null, null, null, null));
            Assert(unkText.Contains("HasStealableTarget: `unknown`", StringComparison.Ordinal),
                $"steal_target null must render unknown:\n{unkText}");
        });

        run("SR05-2 (R19): leech_targets binds tile, coordinates, territory, visibility, and Bridge checks TileInfo.TerritoryIndex", () =>
        {
            var before = BuildR19View(BaseFrame);
            var after = BuildR19View(BaseFrame + 1);
            var req = new NativeCombatQueryRequest
            {
                Kind = CombatPreviewChecks.LeechTargetsKind,
                Viewer = Seat,
                GameId = before.Meta.GameId,
                LoadId = before.Meta.LoadId,
                Turn = Turn,
                ArmyGuid = ArmyGuid,
                TerritoryIndex = TerrIdx
            };
            NativeCombatQueryResponse MakeResp(int frame, int tile, int? col, int? row, bool? can = true, string? flags = "None") => new()
            {
                Selection = req,
                SandboxFrame = frame,
                Succeeded = true,
                RequestStatus = "Completed",
                LeechTargets = new LeechTargetsPreviewDto
                {
                    ArmyGuid = ArmyGuid,
                    TerritoryIndex = TerrIdx,
                    Targets = new List<LeechTargetPreviewDto>
                    {
                        new() { TileIndex = tile, Column = col, Row = row, CanLeech = can, FailureFlags = flags }
                    }
                }
            };

            Assert(CombatPreviewChecks.SafeResponse(before, after, req, MakeResp(BaseFrame + 1, LiveTile, 5, 1)),
                "Valid leech_targets with matching visible coords and territory must pass.");

            var badCoords = MakeResp(BaseFrame + 1, LiveTile, 7, 1, can: null, flags: null);
            Assert(!CombatPreviewChecks.SafeResponse(before, after, req, badCoords),
                "leech_targets with mismatched coords must fail closed.");
            string badText = NativeCombatPreviewPanels.Format(after, badCoords);
            Assert(!badText.Contains("(7,1) [tile=25]", StringComparison.Ordinal) &&
                   badText.Contains("unverified: coordinate mismatch", StringComparison.Ordinal),
                $"leech_targets formatter must refuse mismatched coords:\n{badText}");

            var wrongTerrView = BuildR19View(BaseFrame + 1);
            wrongTerrView.Map.ExploredHexTiles.Single(h => h.TileIndex == LiveTile).TerritoryIndex = OtherTerrIdx;
            Assert(!CombatPreviewChecks.SafeResponse(before, wrongTerrView, req, MakeResp(BaseFrame + 1, LiveTile, 5, 1)),
                "leech_targets with tile in wrong territory must fail closed.");
            Assert(NativeCombatPreviewPanels.Format(wrongTerrView, MakeResp(BaseFrame + 1, LiveTile, 5, 1))
                    .Contains("unverified: territory mismatch", StringComparison.Ordinal),
                "leech_targets formatter must flag territory mismatch.");

            Assert(!CombatPreviewChecks.SafeResponse(before, after, req, MakeResp(BaseFrame + 1, FogTile, 7, 1)),
                "leech_targets exposing fogged tile must fail closed.");
            Assert(!CombatPreviewChecks.SafeResponse(before, after, req, MakeResp(BaseFrame - 1, LiveTile, 5, 1)),
                "leech_targets with stale frame must fail closed.");

            // Source check: Bridge checks world.TileInfo[].TerritoryIndex and CombatPreviewTryTileCoords for both previews.
            string bridgeSrc = ReadRepo(FindRepoRoot(), "src/HumankindLLMBridge/Orders/CombatAndAirPreviews.Extended.cs");
            Assert(bridgeSrc.Contains("world.TileInfo[rawTile].TerritoryIndex == territoryIndex", StringComparison.Ordinal) &&
                   bridgeSrc.Contains("world.TileInfo[tile].TerritoryIndex != territoryIndex", StringComparison.Ordinal) &&
                   bridgeSrc.Contains("CombatPreviewTryTileCoords(world, rawTile, out col, out row)", StringComparison.Ordinal) &&
                   bridgeSrc.Contains("!CombatPreviewTryTileCoords(world, tile, out int? col, out int? row)", StringComparison.Ordinal),
                "CombatAndAirPreviews.Extended.cs must gate steal_target and leech_targets on TerritoryIndex and TryTileCoords.");
        });

        run("SR05-3 (R08): Incomplete aircraft squadrons never claim 1/1 patrol and ViewerArmyProjection preserves unknown -1 counts", () =>
        {
            // Incomplete squadron: native UnitCount=4, only 1 observed patrolling unit.
            var incView = BuildR19View(BaseFrame);
            incView.Military.OwnSquadrons.Add(new SquadronCompleteState
            {
                SquadronGuid = 801UL, OwnerEmpireIndex = Seat, Column = 5, Row = 1, TileIndex = LiveTile,
                SquadronState = "Idle", UnitCount = 4, OwnRosterVerified = false,
                Units = new List<UnitCompleteState>
                {
                    new() { UnitGuid = 11UL, DefinitionName = "AirUnit_Era6_Fighter", HealthRatio = 1f, MovementRatio = 1f, IsPatrolling = true }
                }
            });
            string incAir = EnginePanelInspector.InspectPanel(incView, "military", "air");
            Assert(!incAir.Contains("Patrolling (1/1)", StringComparison.Ordinal) &&
                   incAir.Contains("TotalAirUnits=4", StringComparison.Ordinal) &&
                   incAir.Contains("Observed=1/4 (incomplete)", StringComparison.Ordinal) &&
                   incAir.Contains("1 observed patrolling/4 total; 1/4 observed, incomplete", StringComparison.Ordinal),
                $"Incomplete squadron must report 4 total and incomplete observation, never 1/1:\n{incAir}");

            // Complete squadron preserves exact Patrolling (2/2) wording.
            var fullView = BuildR19View(BaseFrame);
            fullView.Military.OwnSquadrons.Add(new SquadronCompleteState
            {
                SquadronGuid = 802UL, OwnerEmpireIndex = Seat, Column = 5, Row = 1, TileIndex = LiveTile,
                SquadronState = "Idle", UnitCount = 2, OwnRosterVerified = true,
                Units = new List<UnitCompleteState>
                {
                    new() { UnitGuid = 21UL, DefinitionName = "AirUnit_Era6_Fighter", HealthRatio = 1f, MovementRatio = 1f, IsPatrolling = true },
                    new() { UnitGuid = 22UL, DefinitionName = "AirUnit_Era6_Fighter", HealthRatio = 1f, MovementRatio = 1f, IsPatrolling = true }
                }
            });
            string fullAir = EnginePanelInspector.InspectPanel(fullView, "military", "air");
            Assert(fullAir.Contains("Patrolling (2/2)", StringComparison.Ordinal) &&
                   fullAir.Contains("TotalAirUnits=2 (Patrolling=2, NonPatrolling=0)", StringComparison.Ordinal),
                $"Complete squadron must preserve exact Patrolling (2/2) output:\n{fullAir}");

            // ViewerArmyProjection preserves upstream -1 unknown when foreign list is empty and nothing was removed (either field).
            var unkForeign = BuildR19View(BaseFrame);
            unkForeign.Military.VisibleForeignArmies = new List<ArmyCompleteState>();
            unkForeign.Military.VisibleForeignArmiesTotalCount = -1;
            unkForeign.Military.ForeignArmyUnitsTotalCount = -1;
            ViewerArmyProjection.Refresh(unkForeign, Seat);
            Assert(unkForeign.Military.VisibleForeignArmiesTotalCount == -1 &&
                   unkForeign.Military.VisibleForeignArmyCount == -1 &&
                   unkForeign.Military.ForeignArmyUnitsTotalCount == -1,
                $"ViewerArmyProjection must preserve upstream -1 unknown when no foreign rows were removed (got armies={unkForeign.Military.VisibleForeignArmiesTotalCount}, units={unkForeign.Military.ForeignArmyUnitsTotalCount}).");

            // Setting ONLY VisibleForeignArmyCount = -1 preserves -1 on all 3 counters (sr05-Forwarding.log line 3).
            var unkOnlyCount = BuildR19View(BaseFrame);
            unkOnlyCount.Military.VisibleForeignArmies = new List<ArmyCompleteState>();
            unkOnlyCount.Military.VisibleForeignArmyCount = -1;
            unkOnlyCount.Military.VisibleForeignArmiesTotalCount = 0;
            unkOnlyCount.Military.ForeignArmyUnitsTotalCount = 0;
            ViewerArmyProjection.Refresh(unkOnlyCount, Seat);
            Assert(unkOnlyCount.Military.VisibleForeignArmyCount == -1 &&
                   unkOnlyCount.Military.VisibleForeignArmiesTotalCount == -1 &&
                   unkOnlyCount.Military.ForeignArmyUnitsTotalCount == -1,
                "Setting only VisibleForeignArmyCount=-1 on empty non-filtered list must propagate -1 to all 3 foreign counters.");

            // True zero stays 0.
            var zeroForeign = BuildR19View(BaseFrame);
            zeroForeign.Military.VisibleForeignArmies = new List<ArmyCompleteState>();
            zeroForeign.Military.VisibleForeignArmiesTotalCount = 0;
            zeroForeign.Military.ForeignArmyUnitsTotalCount = 0;
            ViewerArmyProjection.Refresh(zeroForeign, Seat);
            Assert(zeroForeign.Military.VisibleForeignArmiesTotalCount == 0 &&
                   zeroForeign.Military.ForeignArmyUnitsTotalCount == 0,
                "ViewerArmyProjection must keep true zero as 0.");
        });

        run("SR05-4: Modified and created SR-05 files obey line caps, LF EOL, zero BOM, balanced braces, C# 7.3, and strict purity", () =>
        {
            string root = FindRepoRoot();
            var files = new (string Rel, int MaxLines, bool CheckCs73)[]
            {
                ("src/PlayerScope/BridgeGuard/CombatPreviewChecks.Extended.cs", 1000, true),
                ("src/HumankindLLMBridge/Orders/CombatAndAirPreviews.Extended.cs", 1000, true),
                ("src/HumankindArena.CliHost/Panels/NativeCombatPreviewPanels.cs", 1000, false),
                ("src/HumankindArena.CliHost/Panels/NativeCombatPreviewPanels.Extended.cs", 1000, false),
                ("src/HumankindArena.Orchestrator/Tools/LiveCombatPreviewPanel.cs", 1000, false),
                ("src/PlayerScope/BridgeGuard/ViewerArmyProjection.cs", 1000, true),
                ("src/HumankindArena.CliHost/Panels/FieldOperationsPanel.cs", 1000, false),
                ("src/HumankindArena.CliHost/Panels/V065FollowupRenderFacts.cs", 1000, false),
                ("src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/EngagementEvidence.cs", 1000, false),
                ("src/HumankindArena.Orchestrator/Tests/SR05MilTacticalTests.cs", 1000, false)
            };

            foreach (var (rel, maxLines, checkCs73) in files)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                byte[] bytes = File.ReadAllBytes(full);
                Assert(!(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
                    rel + " must not contain a UTF-8 BOM.");
                Assert(!bytes.Contains((byte)'\r'), rel + " must use pure LF line endings.");
                string raw = Encoding.UTF8.GetString(bytes);
                int lines = raw.Split('\n').Length - (raw.EndsWith("\n", StringComparison.Ordinal) ? 1 : 0);
                Assert(lines <= maxLines, $"{rel} has {lines} lines (cap {maxLines}).");
                string stripped = StripCommentsAndStrings(raw);
                Assert(CountBraces(stripped) == 0, rel + " has unbalanced braces.");
                Assert(!Regex.IsMatch(stripped, @"catch\s*\{\s*\}"), rel + " must not contain empty catch blocks.");
                Assert(!Regex.IsMatch(stripped, @"\?\?\s*0\b") && !Regex.IsMatch(stripped, @"\?\?\s*int\.MaxValue\b"),
                    rel + " must not contain ?? 0 or ?? int.MaxValue.");
                if (checkCs73)
                {
                    Assert(!Regex.IsMatch(stripped, @"\bis\s+not\b") &&
                           !Regex.IsMatch(stripped, @"\bswitch\s*\{") &&
                           !Regex.IsMatch(stripped, @"(?<![A-Za-z0-9_])new\s*\("),
                        rel + " must stay strict C# 7.3 compatible.");
                }
            }
        });

        run("SR05-5 (R02 District 714/715 + R09 battleFormatterOnly 35/35): Strict site-conflict rejection ahead of receipt, reordered/concurrent battles, and HighCapacity reinforcements", () =>
        {
            const int me = 0, defender = 2, turn = 421, w = 40;
            const int col = 10, row = 4, tile = row * w + col;
            const int otherCol = 15, otherRow = 4, otherTile = otherRow * w + otherCol;
            const ulong actorGuid = 37901UL, cityGuid = 900UL, battleGuid = 58101UL;
            string token = Guid.NewGuid().ToString("N");
            string pos = $"({col},{row}#{tile})";
            string wrongPos = $"({otherCol},{otherRow}#{otherTile})";

            EmpireCompleteHumanView MakeDistrictView(int frame, bool withAftermath, string? receipt = null,
                string? rawPos = null, int? verdictId = null, TurnNotificationDto[]? extraNotes = null, bool reverseNotes = false)
            {
                var v = BuildR19View(frame);
                v.Meta.Turn = turn;
                v.Meta.WorldWidth = w;
                v.Map.ExploredTerritories.Clear();
                v.Map.ExploredHexTiles.Clear();
                v.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 7, OwnerEmpireIndex = defender, SettlementGuid = cityGuid });
                v.Map.ExploredHexTiles.Add(new HexTileCompleteState
                {
                    TileIndex = tile, Column = col, Row = row, TerritoryIndex = 7,
                    VisibilityState = "LiveVisible", DistrictName = "Extension_CityCenter"
                });
                v.Military.OwnArmies.Clear();
                v.Military.OwnArmies.Add(new ArmyCompleteState
                {
                    ArmyGuid = actorGuid, OwnerEmpireIndex = me, TileIndex = tile - 1, Column = col - 1, Row = row,
                    Units = new List<UnitCompleteState> { new() { UnitGuid = 1UL, MovementRatio = 0f, MovementRatioExact = 0m } }
                });
                if (withAftermath)
                {
                    var fields = new Dictionary<string, string>
                    {
                        ["BattleGUID"] = battleGuid.ToString(),
                        ["VictoryType"] = "Extermination",
                        ["WasSiege"] = "True",
                        ["WasAmbush"] = "False",
                        ["NumberOfRounds"] = "3",
                        ["AttackerEmpireIndex"] = me.ToString(),
                        ["DefenderEmpireIndex"] = defender.ToString(),
                        ["OwnGroupRole"] = "Attacker",
                        ["AttackerResult"] = "Victory",
                        ["AttackerUnits"] = "4",
                        ["AttackerDeadUnits"] = "1"
                    };
                    if (rawPos != null) fields["BattlePosition"] = rawPos;
                    var list = new List<TurnNotificationDto>
                    {
                        new()
                        {
                            NotificationId = 714, Turn = turn, ObservedAtTurn = turn, FirstSeenTurn = turn,
                            IsNewThisTurn = true, ViewerEmpireIndex = me, EngagementReceipt = receipt,
                            ParticipantVerdictNotificationId = verdictId,
                            Category = "BattleAftermath", DataType = "BattleAftermathNotificationData",
                            Fields = fields
                        }
                    };
                    if (extraNotes != null) list.AddRange(extraNotes);
                    if (reverseNotes) list.Reverse();
                    v.EventsAndNotifications.RecentNotifications = list;
                    v.EventsAndNotifications.NotificationCount = list.Count;
                }
                return v;
            }

            TurnNotificationDto Banner(int id, string position, bool isSiege = true) => new()
            {
                NotificationId = id, Turn = turn, ObservedAtTurn = turn, FirstSeenTurn = turn,
                IsNewThisTurn = true, ViewerEmpireIndex = me,
                Category = "BattleWon", DataType = "BattleWonNotificationData",
                Fields = new Dictionary<string, string>
                {
                    ["OtherEmpireIndex"] = defender.ToString(),
                    ["BattlePosition"] = position,
                    ["IsSiege"] = isSiege ? "True" : "False",
                    ["IsAmbush"] = "False"
                }
            };

            var cmd = new GameActionCommandDto
            {
                ActionType = "create_battle",
                Parameters = new Dictionary<string, string>
                {
                    ["attackerArmyGuid"] = actorGuid.ToString(), ["targetGuid"] = cityGuid.ToString(), ["targetTileIndex"] = tile.ToString()
                }
            };
            GameActionResultDto Ticket(string? receipt) => new()
            {
                Succeeded = true, IsTimeout = false, OrderType = "OrderCreateBattle", OrderResponse = "Valid", PostOrderResponse = "Valid",
                SubmittedTargetKind = "MainBorough", SubmittedTargetTile = tile, SubmittedVisibleSettlement = cityGuid,
                EngagementReceipt = receipt
            };
            var before = MakeDistrictView(500, withAftermath: false);

            // (1) WrongSite with token-bound receipt AND linked verdict notice 715 at wrong tile -> PendingOrUnverified!
            var wrongSite = MakeDistrictView(502, true, token, verdictId: 715, extraNotes: new[] { Banner(715, wrongPos) });
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(me, cmd, Ticket(token), before, wrongSite).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "R02 WrongSite (714 vs 715 wrong pos) must fail closed even with matching receipt.");

            // (1b) WrongSite unlinked (no VerdictNotice, single fresh banner at wrongPos) -> PendingOrUnverified!
            var wrongSiteUnlinked = MakeDistrictView(502, true, token, extraNotes: new[] { Banner(715, wrongPos) });
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(me, cmd, Ticket(token), before, wrongSiteUnlinked).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "R02 WrongSite unlinked banner must fail closed even with matching receipt.");

            // (2) RightSite (714 + 715 matching pos, also reordered [715, 714]) -> Applied!
            var rightSite = MakeDistrictView(502, true, token, verdictId: 715, extraNotes: new[] { Banner(715, pos) }, reverseNotes: true);
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(me, cmd, Ticket(token), before, rightSite).Outcome == OrderOutcomeKind.Applied,
                "R02 RightSite (reordered 715 before 714) must verify Applied.");

            // (3) WrongSiteNoToken -> PendingOrUnverified!
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(me, cmd, Ticket(null), before, wrongSite).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "R02 WrongSiteNoToken must fail closed.");

            // (4) WrongSiteRaw -> PendingOrUnverified!
            var wrongRaw = MakeDistrictView(502, true, token, rawPos: wrongPos);
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(me, cmd, Ticket(token), before, wrongRaw).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "R02 WrongSiteRaw must fail closed.");

            // (5) RightSiteRaw -> Applied!
            var rightRaw = MakeDistrictView(502, true, token, rawPos: pos);
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(me, cmd, Ticket(token), before, rightRaw).Outcome == OrderOutcomeKind.Applied,
                "R02 RightSiteRaw must verify Applied.");

            // (6) Two concurrent district battles: linked verdict 715 at pos succeeds even with second banner 716 at otherPos;
            //     unlinked with 2 banners (one wrongPos) fails closed!
            var twoLinked = MakeDistrictView(502, true, token, verdictId: 715, extraNotes: new[] { Banner(715, pos), Banner(716, wrongPos) });
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(me, cmd, Ticket(token), before, twoLinked).Outcome == OrderOutcomeKind.Applied,
                "R02 concurrent battle with explicit linked VerdictNotice at right site must verify Applied.");
            var twoUnlinked = MakeDistrictView(502, true, token, extraNotes: new[] { Banner(715, pos), Banner(716, wrongPos) });
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(me, cmd, Ticket(token), before, twoUnlinked).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "R02 unlinked ambiguous concurrent banners must fail closed.");

            // (7) R09 battleFormatterOnly: 35 reinforcement refusals cap at 30 legacy, expand all 35/35 in highCapacity!
            var rfView = BuildR19View(502);
            var battle = new BattleCompleteState
            {
                BattleGuid = 9901UL, AttackerEmpireIndex = me, DefenderEmpireIndex = defender,
                Reinforcements = Enumerable.Range(1, 35).Select(i => new BattleReinforcementDto
                {
                    ArmyGuid = (ulong)(40000 + i), EmpireIndex = me, OwnCandidate = true, IsVisibleToViewer = true,
                    CanJoinHere = false, DestinationTileIndex = -1,
                    DirectJoinFailure = new EngineFlags { EnumType = "BattleReinforcementFailureFlags", MaskHex = "0x1", Names = new[] { "InvalidPosition" } }
                }).ToList()
            };
            string legacyRf = string.Join("\n", V065FollowupRenderFacts.BuildBattleReportPanelLines(battle, rfView, highCapacity: false));
            string hiRf = string.Join("\n", V065FollowupRenderFacts.BuildBattleReportPanelLines(battle, rfView, highCapacity: true));
            Assert(legacyRf.Contains("(+5 more)", StringComparison.Ordinal) && !legacyRf.Contains("40035", StringComparison.Ordinal),
                $"Legacy BuildBattleReportPanelLines must cap at 30:\n{legacyRf}");
            Assert(!hiRf.Contains("(+5 more)", StringComparison.Ordinal) && hiRf.Contains("40035", StringComparison.Ordinal),
                $"HighCapacity BuildBattleReportPanelLines must emit all 35/35 IDs:\n{hiRf}");
        });
    }

    private static EmpireCompleteHumanView BuildR19View(int frame)
    {
        var view = new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                EmpireIndex = Seat, Turn = Turn, SandboxFrame = frame,
                GameId = "sr05-mil-game", LoadId = "sr05-mil-load",
                BridgeVersion = ArenaRelease.Current,
                WorldWidth = Width, WorldHeight = Height, WorldWrap = true,
                NumberOfMajorEmpires = 4, IsAlive = true,
                KnownFameStandings = Enumerable.Range(0, 4).Select(i => new FameStandingDto
                {
                    EmpireIndex = i, IsSelf = i == Seat, IsAlive = true, EmpireName = $"Empire{i}", Rank = i + 1
                }).ToList()
            }
        };
        view.Map.HexTilesIncluded = true;
        view.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = TerrIdx, OwnerEmpireIndex = 1 });
        view.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = OtherTerrIdx, OwnerEmpireIndex = 2 });
        view.Map.ExploredHexTiles.Add(new HexTileCompleteState
        {
            TileIndex = LiveTile, Column = LiveTile % Width, Row = LiveTile / Width,
            TerritoryIndex = TerrIdx, VisibilityState = "LiveVisible"
        });
        view.Map.ExploredHexTiles.Add(new HexTileCompleteState
        {
            TileIndex = FogTile, Column = FogTile % Width, Row = FogTile / Width,
            TerritoryIndex = TerrIdx, VisibilityState = "ExploredFogged"
        });
        view.Military.OwnArmies.Add(new ArmyCompleteState
        {
            ArmyGuid = ArmyGuid, OwnerEmpireIndex = Seat,
            TileIndex = LiveTile, Column = LiveTile % Width, Row = LiveTile / Width
        });
        return view;
    }

    private static string ReadRepo(string root, string rel) =>
        File.ReadAllText(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)), Encoding.UTF8);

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

    private static string StripCommentsAndStrings(string source) =>
        Regex.Replace(
            source,
            @"(@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*')|//[^\r\n]*|/\*[\s\S]*?\*/",
            m => m.Groups[1].Success ? "\"\"" : string.Empty);

    private static int CountBraces(string code)
    {
        int depth = 0;
        foreach (char c in code)
        {
            if (c == '{') depth++;
            else if (c == '}') depth--;
        }
        return depth;
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException("SR05-MilTactical assertion failed: " + message);
    }
}
