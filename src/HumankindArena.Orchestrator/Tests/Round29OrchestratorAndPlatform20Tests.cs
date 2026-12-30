using System;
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
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// Round 29 Track 3 (Orchestrator Preflight/UnitPanel/Stage3/QueuePolling/Diagnostics &amp;
/// Research Platform Audit Dedup, Parity Inspector, Crossover Compare, Bounded GZip,
/// Numeric Turn Sort, OverlayHud RelativePath &amp; Observer Hardening) offline unit tests.
/// </summary>
public static class Round29OrchestratorAndPlatform20Tests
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
            Path.GetDirectoryName(typeof(Round29OrchestratorAndPlatform20Tests).Assembly.Location) ?? string.Empty,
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

    private static Assembly LoadSiblingAssembly(string projectDir, string tfm, string dllName)
    {
        string repo = FindRepoRoot();
        string rel = Path.Combine(repo, "src", projectDir, "bin", "Release", tfm, dllName);
        if (File.Exists(rel)) return Assembly.LoadFrom(rel);
        string dbg = Path.Combine(repo, "src", projectDir, "bin", "Debug", tfm, dllName);
        if (File.Exists(dbg)) return Assembly.LoadFrom(dbg);
        throw new FileNotFoundException($"{dllName} not built; run dotnet build first.");
    }

    private static EmpireCompleteHumanView BuildView(
        int seat = 1, int turn = 40, int frame = 500, string? version = null, int width = 10, int height = 10)
    {
        var v = new EmpireCompleteHumanView
        {
            Meta = new()
            {
                EmpireIndex = seat, Turn = turn, IsAlive = true, IsReady = false,
                NumberOfMajorEmpires = 4, GameId = "r29-game", LoadId = "r29-load",
                BridgeVersion = version ?? "0.6.20", SandboxFrame = frame,
                WorldWidth = width, WorldHeight = height, WorldWrap = true,
                KnownFameStandings = Enumerable.Range(0, 4).Select(i => new FameStandingDto
                {
                    EmpireIndex = i, IsSelf = i == seat, IsAlive = true, EmpireName = $"Empire{i}", Rank = i + 1
                }).ToList()
            },
            Economy = new()
            {
                MoneyStock = 1200f, MoneyStockExact = 1200m,
                InfluenceStock = 800f, InfluenceStockExact = 800m,
                MoneyNet = 20f, InfluenceNet = 15f, ResearchNet = 30f, Stability = 85f
            }
        };
        v.Map.HexTilesIncluded = true;
        return v;
    }

    private static void WriteGzipJson(string path, object payload)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var fs = File.Create(path);
        using var gz = new GZipStream(fs, CompressionLevel.Fastest);
        byte[] bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload));
        gz.Write(bytes, 0, bytes.Length);
    }

    public static void Register(Action<string, Action> run)
    {
        // R29-1 (B-P0-1): LiveCombatPreviewPanel ManipulatedStatus preflight aligned with Bridge >= 0.6.20 & legacy < 0.6.20
        run("R29-1 (B-P0-1): ManipulatedStatus >=0.6.20 allows fogged infiltrated & own cities, fast-fails un-infiltrated visible foreign, keeps <0.6.20 fallback", () =>
        {
            static EmpireCompleteHumanView MakeManipView(string ver, bool hasOwnManip)
            {
                var v = BuildView(seat: 1, turn: 40, frame: 500, version: ver);
                v.Settlements.Add(new SettlementCompleteState { SettlementGuid = 101UL, Name = "OwnCity", Status = "City", MainTerritoryIndex = 1 });
                v.Map.ExploredTerritories.Add(new TerritoryCompleteState
                {
                    TerritoryIndex = 2, OwnerEmpireIndex = 2, SettlementGuid = 202UL, SettlementCenterTileIndex = 22
                });
                v.Map.ExploredTerritories.Add(new TerritoryCompleteState
                {
                    TerritoryIndex = 3, OwnerEmpireIndex = 2, SettlementGuid = 303UL, SettlementCenterTileIndex = 33
                });
                v.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = 22, Column = 2, Row = 2, TerritoryIndex = 2, VisibilityState = "LiveVisible" });
                v.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = 33, Column = 3, Row = 3, TerritoryIndex = 3, VisibilityState = "ExploredFogged" });
                if (hasOwnManip)
                {
                    v.Military.ActiveInfiltrations.Add(new ActiveInfiltrationDto
                    {
                        ArmyEmpireIndex = 1, ArmyGuid = 700UL, TileIndex = 33,
                        InfiltrationType = "ManipulateCity", IsFinished = true, EffectTurnsRemaining = 3
                    });
                }
                return v;
            }

            static Task<NativeCombatQueryResponse?> OkResp(NativeCombatQueryRequest req, EmpireCompleteHumanView v, CancellationToken _) =>
                Task.FromResult<NativeCombatQueryResponse?>(new NativeCombatQueryResponse
                {
                    Selection = req, SandboxFrame = v.Meta.SandboxFrame + 1, Succeeded = true,
                    ManipulatedStatus = new ManipulatedStatusPreviewDto
                    {
                        SettlementGuid = req.SettlementGuid!.Value,
                        Categories = new()
                        {
                            new()
                            {
                                Category = "StatusCategory_Manipulated",
                                EffectLines = new() { "-10% Science" },
                                CostModifierLines = new()
                            }
                        }
                    }
                });

            // >= 0.6.20: fogged infiltrated city MUST pass preflight and query bridge
            int fogCalls = 0;
            var v20 = MakeManipView("0.6.20", hasOwnManip: true);
            var fogOk = LiveCombatPreviewPanel.ReadAsync(v20, 1, 40, "military", "manipulated:303", null,
                (r, v, ct) => { fogCalls++; return OkResp(r, v, ct); }, CancellationToken.None).GetAwaiter().GetResult();
            Assert(fogOk.Succeeded && fogCalls == 1, $"Fogged infiltrated city on >=0.6.20 must pass: {fogOk.Feedback}");

            // >= 0.6.20: visible un-infiltrated foreign city MUST fast-fail with CombatPreviewOutOfScope without calling bridge
            int visCalls = 0;
            var visFail = LiveCombatPreviewPanel.ReadAsync(v20, 1, 40, "military", "manipulated:202", null,
                (r, v, ct) => { visCalls++; return OkResp(r, v, ct); }, CancellationToken.None).GetAwaiter().GetResult();
            Assert(!visFail.Succeeded && visCalls == 0 && visFail.ErrorCode == "CombatPreviewOutOfScope" &&
                   visFail.Feedback.Contains("Settlement `202` is neither owned nor actively targeted by your own ManipulateCity operation.", StringComparison.Ordinal),
                $"Un-infiltrated visible foreign city on >=0.6.20 must fast-fail: {visFail.ErrorCode} {visFail.Feedback}");

            // >= 0.6.20: own settlement passes
            var ownOk = LiveCombatPreviewPanel.ReadAsync(v20, 1, 40, "military", "manipulated:101", null, OkResp, CancellationToken.None).GetAwaiter().GetResult();
            Assert(ownOk.Succeeded, $"Own settlement on >=0.6.20 must pass: {ownOk.Feedback}");

            // < 0.6.20 legacy ("0.6.17"): visible foreign city still passes via VisibleSettlement fallback
            var v17 = MakeManipView("0.6.17", hasOwnManip: false);
            var legacyOk = LiveCombatPreviewPanel.ReadAsync(v17, 1, 40, "military", "manipulated:202", null, OkResp, CancellationToken.None).GetAwaiter().GetResult();
            Assert(legacyOk.Succeeded, $"Legacy 0.6.17 visible foreign city fallback must stay green: {legacyOk.Feedback}");
        });

        // R29-2 (B-P0-2): LiveUnitPanel tactical card fixes (tab="military", KnownRatio -1f fallback, HasMoved/HasAttacked vs CanMove/CanAttack)
        run("R29-2 (B-P0-2): LiveUnitPanel fixes tab=\"military\", -1f HP sentinel fallback & off-turn CanMove/CanAttack separation", () =>
        {
            var bv = BuildView(seat: 1, turn: 40, frame: 600);
            bv.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 9001UL, BattleState = "ContenderRound", CurrentRound = 2, MaximumRoundCount = 6,
                AttackerEmpireIndex = 1, DefenderEmpireIndex = 2,
                BattleUnits = new()
                {
                    new()
                    {
                        OwnBattleUnitGuid = 7701UL, EmpireIndex = 1, DefinitionName = "Unit_Spearman",
                        LocalizedName = "Spearman", Column = 5, Row = 6, TileIndex = 65,
                        CombatHealthRatio = 0.75f, OwnActionDoneInBattleFlags = "", State = "Deployed"
                    },
                    new()
                    {
                        OwnBattleUnitGuid = 7702UL, EmpireIndex = 1, DefinitionName = "Unit_Archer",
                        LocalizedName = "Archer", Column = 4, Row = 6, TileIndex = 64,
                        CombatHealthRatio = -1f, OwnActionDoneInBattleFlags = "", State = "Reserve"
                    }
                },
                Report = new BattleReportDto
                {
                    Units = new()
                    {
                        new()
                        {
                            BattleUnitGuid = 7701UL, EmpireIndex = 1, DefinitionName = "Unit_Spearman",
                            LocalizedName = "Spearman", UnitClassName = "Melee", Column = 5, Row = 6, TileIndex = 65,
                            HealthRatio = -1f, CanMove = false, CanAttack = false, BattleUnitState = "Deployed"
                        },
                        new()
                        {
                            BattleUnitGuid = 7702UL, EmpireIndex = 1, DefinitionName = "Unit_Archer",
                            LocalizedName = "Archer", UnitClassName = "Ranged", Column = -1, Row = -1, TileIndex = -1,
                            HealthRatio = float.NaN, CanMove = false, CanAttack = true, BattleUnitState = "Reserve",
                            ViewerTurn = new BattleViewerUnitTurnDto
                            {
                                OwnRoundActions = new EngineFlags { Names = new[] { "HasMoved" } }
                            }
                        }
                    }
                }
            });

            var res1 = LiveUnitPanel.ReadAsync(bv, 1, 40, "unit:7701", null, null, CancellationToken.None).GetAwaiter().GetResult();
            Assert(res1.Succeeded &&
                   res1.Feedback.Contains("view_panel(tab=\"military\", targetId=\"battle:9001\")", StringComparison.Ordinal) &&
                   !res1.Feedback.Contains("tab=\"battle\"", StringComparison.Ordinal) &&
                   res1.Feedback.Contains("HP=75%", StringComparison.Ordinal) &&
                   !res1.Feedback.Contains("-100%", StringComparison.Ordinal) &&
                   res1.Feedback.Contains("HasMoved=`Unknown`, HasAttacked=`Unknown`, CanMove=`False`, CanAttack=`False`", StringComparison.Ordinal),
                $"LiveUnitPanel off-turn/sentinel check failed:\n{res1.Feedback}");

            var res2 = LiveUnitPanel.ReadAsync(bv, 1, 40, "unit:7702", null, null, CancellationToken.None).GetAwaiter().GetResult();
            Assert(res2.Succeeded &&
                   res2.Feedback.Contains("HP=Unknown", StringComparison.Ordinal) &&
                   res2.Feedback.Contains("HasMoved=`True`, HasAttacked=`False`, CanMove=`False`, CanAttack=`True`", StringComparison.Ordinal),
                $"LiveUnitPanel OwnRoundActions & NaN/-1f HP check failed:\n{res2.Feedback}");
        });

        // R29-3 (B-P0-3): PreparationOrder.Stage3Actions deploy_reserve no-coords + swap/district/reorder_reserve
        run("R29-3 (B-P0-3): PreparationOrder.Stage3Actions aligns deploy_reserve (no x/y) and admits swap/district/reorder_reserve", () =>
        {
            var deployNoCoords = new PreparationOrder { Seat = 1, Tool = "battle_command", Args = new() { ["action"] = "deploy_reserve", ["battleId"] = "9001", ["battleUnitId"] = "7702" } };
            var deployWithCoords = new PreparationOrder { Seat = 1, Tool = "battle_command", Args = new() { ["action"] = "deploy_reserve", ["battleId"] = "9001", ["battleUnitId"] = "7702", ["x"] = "4", ["y"] = "4" } };
            Assert(deployNoCoords.IsValid(4, heldTurn: 40), "deploy_reserve without coordinates must be valid in AtHandoff.");
            Assert(!deployNoCoords.IsValid(4, heldTurn: null), "deploy_reserve must remain rejected in BeforeHandoff.");
            Assert(!deployWithCoords.IsValid(4, heldTurn: 40), "deploy_reserve WITH x/y coordinates MUST be rejected.");
            Assert(deployNoCoords.SameBattleChoice(new GameActionCommandDto
            {
                ActionType = "battle_tactical",
                Parameters = new() { ["battleGuid"] = "9001", ["operation"] = "deploy_reserve", ["battleUnitGuid"] = "7702" }
            }), "SameBattleChoice must match deploy_reserve.");

            PreparationOrder[] newlyAdmitted =
            {
                new() { Seat = 1, Tool = "battle_command", Args = new() { ["action"] = "swap_units", ["battleId"] = "9001", ["battleUnitId"] = "7701", ["x"] = "5", ["y"] = "6" } },
                new() { Seat = 1, Tool = "battle_command", Args = new() { ["action"] = "attack_district", ["battleId"] = "9001", ["battleUnitId"] = "7701", ["x"] = "5", ["y"] = "7" } },
                new() { Seat = 1, Tool = "battle_command", Args = new() { ["action"] = "move_attack_district", ["battleId"] = "9001", ["battleUnitId"] = "7701", ["x"] = "5", ["y"] = "7" } },
                new() { Seat = 1, Tool = "battle_command", Args = new() { ["action"] = "move_attack_district", ["battleId"] = "9001", ["battleUnitId"] = "7701", ["x"] = "5", ["y"] = "7", ["penultimateTileIndex"] = "65" } },
                new() { Seat = 1, Tool = "battle_command", Args = new() { ["action"] = "reorder_reserve", ["battleId"] = "9001", ["battleUnitId"] = "7702", ["position"] = "2" } }
            };
            foreach (var o in newlyAdmitted)
            {
                Assert(o.IsValid(4, heldTurn: 40), $"Stage 3 battle_command {o.Args["action"]} must be valid in AtHandoff.");
                Assert(!new PreparationOrder { Turn = 39, Seat = o.Seat, Tool = o.Tool, Args = new(o.Args) }.IsValid(4, heldTurn: null),
                    $"Stage 3 battle_command {o.Args["action"]} must be rejected in BeforeHandoff.");
                Assert(o.SameBattleChoice(new GameActionCommandDto
                {
                    ActionType = "battle_tactical",
                    Parameters = new() { ["battleGuid"] = "9001", ["operation"] = o.Args["action"], ["battleUnitGuid"] = o.Args["battleUnitId"] }
                }), $"SameBattleChoice must match {o.Args["action"]}.");
            }

            foreach (string badPos in new[] { "0", "-1", "01", "abc" })
            {
                var badReorder = new PreparationOrder { Seat = 1, Tool = "battle_command", Args = new() { ["action"] = "reorder_reserve", ["battleId"] = "9001", ["battleUnitId"] = "7702", ["position"] = badPos } };
                Assert(!badReorder.IsValid(4, heldTurn: 40), $"reorder_reserve with non-canonical position '{badPos}' must be rejected.");
            }
        });

        // R29-4 (B-P1-1 & B-P1-2): QueueExecution bounded wall-clock/frame-advance polling & OrderVerificationPolling headroom = 2
        run("R29-4 (B-P1-1 & B-P1-2): QueueExecution polls slow Era 6 frames with 140/250ms settle & early stop; OrderVerificationPolling defaults postAdvanceExtraChecks=2", () =>
        {
            static EmpireCompleteHumanView CityView(int frame, bool withProject)
            {
                var v = BuildView(seat: 1, turn: 280, frame: frame);
                v.Meta.SeatObservationSequence=frame;v.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddMilliseconds(frame);
                var city = new SettlementCompleteState
                {
                    SettlementGuid = 791UL, Name = "Babylon", Status = "City", IsAbleToProduce = true,
                    // Distinguish the known empty starting queue from a missing queue buffer.
                    ObservedConstructionQueueLength = withProject ? 1 : 0,
                    TileIndex=0,Column=0,Row=0,MainTerritoryIndex=1,
                    AvailableConstructions = new List<AvailableConstructionDto>
                    {
                        new() { DefinitionName = "Constructible_SpaceRace_Satellite", IsAvailable = true, IsPositionable = false, ProductionCost = 2000f }
                    }
                };
                if (withProject)
                {
                    city.ConstructionQueue.Add(new QueuedConstructionDto
                    {
                        QueueIndex = 0, ConstructionId = 55, DefinitionName = "Constructible_SpaceRace_Satellite", TargetTileIndex = -1, TargetColumn = -1, TargetRow = -1
                    });
                }
                v.Settlements.Add(city);
                return v;
            }

            var before = CityView(900, false);
            var plan = EditableQueueToolHandler.MakeQueuePlan(before, "r29-q1",
                new() { ["op"] = "add", ["cityId"] = "791", ["item"] = "Constructible_SpaceRace_Satellite" }, research: false);
            var delays = new List<int>();
            var seq = new[]
            {
                CityView(900, false), CityView(900, false), CityView(900, false), CityView(900, false),
                CityView(901, false), // frame advanced, diff lands 1 frame later
                CityView(902, true)   // obs 6 observes real diff!
            };
            int rIdx = 0;
            var okOut = EditableQueueToolHandler.ExecuteSteps(
                before, plan, (_, _) => Task.CompletedTask,
                cmd => Task.FromResult(new GameActionResultDto
                {
                    ActionId = cmd.ActionId, ActionType = cmd.ActionType, Succeeded = true,
                    OrderType = "OrderEnqueueConstructible", OrderResponse = "Valid", PostOrderResponse = "Valid", PostOrderResponseValue = 1
                }),
                (_, delayMs) => { delays.Add(delayMs); return Task.FromResult<EmpireCompleteHumanView?>(seq[Math.Min(rIdx++, seq.Length - 1)]); },
                CancellationToken.None).GetAwaiter().GetResult();

            Assert(okOut.Succeeded && rIdx == 6 && delays.Count == 6 &&
                   delays[0] == 140 && delays.Skip(1).All(d => d == 250) &&
                   okOut.Feedback.Contains("Observations=6", StringComparison.Ordinal),
                $"QueueExecution should confirm slow Era 6 edit on obs 6 with 140/250ms delays: ok={okOut.Succeeded}, rIdx={rIdx}, delays=[{string.Join(",", delays)}]");

            // Early stop once bound && newerUnverifiedFrames >= 2
            int earlyReads = 0;
            var unchangedSeq = new[] { CityView(901, false), CityView(902, false), CityView(903, false), CityView(904, false) };
            var earlyOut = EditableQueueToolHandler.ExecuteSteps(
                before, plan, (_, _) => Task.CompletedTask,
                cmd => Task.FromResult(new GameActionResultDto
                {
                    ActionId = cmd.ActionId, ActionType = cmd.ActionType, Succeeded = true,
                    OrderType = "OrderEnqueueConstructible", OrderResponse = "Valid", PostOrderResponse = "Valid", PostOrderResponseValue = 1
                }),
                (_, _) => Task.FromResult<EmpireCompleteHumanView?>(unchangedSeq[Math.Min(earlyReads++, unchangedSeq.Length - 1)]),
                CancellationToken.None).GetAwaiter().GetResult();
            Assert(!earlyOut.Succeeded && earlyOut.ErrorCode == "PendingOrUnverified" && earlyReads == 2,
                $"QueueExecution must stop early after 2 bound unverified frames: reads={earlyReads}, code={earlyOut.ErrorCode}");

            // B-P1-2: OrderVerificationPolling postAdvanceExtraChecks default == 2
            var pollMethod = typeof(SimulationOrderToolHandler).GetMethod("PollNextFrameOrderAsync", BindingFlags.Static | BindingFlags.NonPublic)!;
            var extraParam = pollMethod.GetParameters().Single(p => p.Name == "postAdvanceExtraChecks");
            Assert(extraParam.HasDefaultValue && (int)extraParam.DefaultValue! == 2,
                $"PollNextFrameOrderAsync postAdvanceExtraChecks default must be 2, got {extraParam.DefaultValue}.");

            EmpireCompleteHumanView SpawnAt(int frame, int tile)
            {
                var v = BuildView(frame: frame);
                v.Settlements.Add(new SettlementCompleteState
                {
                    SettlementGuid = 101UL, Status = "City",
                    UnitSpawnSlots = new() { new() { UnitSpawnType = "Land", HasSpawnPoint = true, TileIndex = tile, Column = tile % 10, Row = tile / 10 } }
                });
                return v;
            }
            var spBefore = SpawnAt(500, 11);
            var spCmd = new GameActionCommandDto { ActionId = "sp-1", ActionType = "change_unit_spawn_position", Parameters = new() { ["settlementGuid"] = "101", ["spawnType"] = "Land", ["tileIndex"] = "54" } };
            var spTicket = new GameActionResultDto { ActionId = "sp-1", ActionType = "change_unit_spawn_position", Succeeded = true, OrderType = "OrderChangeUnitSpawnPosition", OrderResponse = "Valid", PostOrderResponse = "Valid" };
            var spFrames = new[] { SpawnAt(501, 11), SpawnAt(502, 11), SpawnAt(503, 54) };
            int spIdx = 0;
            var spFinal = SimulationOrderToolHandler.PollNextFrameOrderAsync(
                1, spCmd, spTicket, spBefore, SpawnAt(500, 11),
                (_, _) => Task.FromResult(spFrames[Math.Min(spIdx++, spFrames.Length - 1)]),
                () => false, CancellationToken.None).GetAwaiter().GetResult();
            var spOutcome = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, spCmd, spTicket, spBefore, spFinal);
            Assert(spOutcome.Outcome == OrderOutcomeKind.Applied && spFinal.Meta.SandboxFrame == 503 && spIdx == 3,
                $"Default postAdvanceExtraChecks=2 must capture 2-frame delayed diff: outcome={spOutcome.Outcome}, frame={spFinal.Meta.SandboxFrame}, polls={spIdx}");
        });

        // R29-5 (B-P2-1): ActionFailureDiagnostics parameter key fixes & missing air/agent op echoes
        run("R29-5 (B-P2-1): ActionFailureDiagnostics reads operation/playerEventId and echoes 5 air ops + 2 agent ops", () =>
        {
            var v = BuildView(seat: 1, turn: 60, frame: 700);
            v.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 9001UL, BattleState = "ContenderRound", EmpirePlayingIndex = 1,
                AttackerEmpireIndex = 1, DefenderEmpireIndex = 2,
                BattleUnits = new() { new() { OwnBattleUnitGuid = 7701UL, EmpireIndex = 1, DefinitionName = "Unit_Spearman", Column = 2, Row = 2, State = "Deployed" } }
            });
            v.CultureAndCivics.ActiveOsmosisEvents.Add(new CulturalOsmosisDto
            {
                PlayerEventId = "osmosis:99", OsmosisType = "Civic", ItemName = "Civic_Test",
                PurchaseOrderValid = false, AcceptFailureFlags = "NotEnoughMoney"
            });
            v.Military.OwnSquadrons.Add(new SquadronCompleteState
            {
                SquadronGuid = 801UL, OwnerEmpireIndex = 1, Column = 1, Row = 1, UnitCount = 2, SquadronState = "Idle",
                Units = new() { new() { UnitGuid = 8001UL, DefinitionName = "Unit_Fighter" } }
            });
            v.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 501UL, OwnerEmpireIndex = 1, Column = 3, Row = 3, State = "Idle", IsLocked = false
            });

            string tacDiag = SimulationOrderToolHandler.AppendEngineDiagnostics(
                new GameActionCommandDto { ActionType = "battle_tactical", Parameters = new() { ["battleGuid"] = "9001", ["operation"] = "swap_units", ["battleUnitGuid"] = "7701" } },
                "Rejected", v);
            Assert(tacDiag.Contains("Action=swap_units", StringComparison.Ordinal) && tacDiag.Contains("BattleUnit=7701", StringComparison.Ordinal),
                $"FormatBattleTacticalFailureEcho must read p[\"operation\"]: {tacDiag}");

            string osmDiag = SimulationOrderToolHandler.AppendEngineDiagnostics(
                new GameActionCommandDto { ActionType = "resolve_osmosis_event", Parameters = new() { ["playerEventId"] = "osmosis:99", ["decision"] = "purchase" } },
                "Rejected", v);
            Assert(osmDiag.Contains("Item=Civic_Test", StringComparison.Ordinal) && osmDiag.Contains("NotEnoughMoney", StringComparison.Ordinal),
                $"FormatOsmosisEventFailureEcho must read p[\"playerEventId\"]: {osmDiag}");

            foreach (string airOp in new[] { "fly_squadron", "merge_squadron", "split_squadron", "toggle_squadron_patrol", "disband_air_units" })
            {
                string airDiag = SimulationOrderToolHandler.AppendEngineDiagnostics(
                    new GameActionCommandDto { ActionType = airOp, Parameters = new() { ["squadronGuid"] = "801", ["tileIndex"] = "22", ["unitGuids"] = "8001", ["enabled"] = "true", ["targetSquadronGuid"] = "802" } },
                    "Rejected", v);
                Assert(airDiag.Contains($"[{airOp}: Squadron=801", StringComparison.Ordinal),
                    $"Missing squadron echo for {airOp}: {airDiag}");
            }

            foreach (string agOp in new[] { "track_army", "create_army_decoy" })
            {
                string agDiag = SimulationOrderToolHandler.AppendEngineDiagnostics(
                    new GameActionCommandDto { ActionType = agOp, Parameters = new() { ["armyGuid"] = "501", ["tileIndex"] = "34", ["unitGuid"] = "6001", ["targetGuid"] = "901" } },
                    "Rejected", v);
                Assert(agDiag.Contains($"[AgentOp: Op={agOp}, Army=501", StringComparison.Ordinal),
                    $"Missing agent op echo for {agOp}: {agDiag}");
            }
        });

        // R29-6 (P0-3): WebDashboard ActionAuditExport deduplicates timeouts across tool_calls + action_audit
        run("R29-6 (P0-3): ActionAuditExport deduplicates ReceiptId and legacy (seat,turn,round,toolCallId) timeouts while preserving orphan audit timeouts", () =>
        {
            var webAsm = LoadSiblingAssembly("HumankindArena.WebDashboard", "net8.0", "HumankindArena.WebDashboard.dll");
            var svcType = webAsm.GetType("HumankindArena.WebDashboard.LiveTelemetryService")!;
            string tempRoot = Path.Combine(Path.GetTempPath(), "hk_r29_audit_" + Guid.NewGuid().ToString("N")[..8]);
            string runDir = Path.Combine(tempRoot, "run_dedup");
            Directory.CreateDirectory(runDir);
            try
            {
                File.WriteAllText(Path.Combine(runDir, "match_manifest.json"), JsonSerializer.Serialize(new
                {
                    Status = "Completed", NumberOfMajorEmpires = 2,
                    RedactedConfig = new { PlayerSeats = new[] { 0 }, DefaultModelProfile = new { Model = "gpt-5.4" } }
                }));
                File.WriteAllText(Path.Combine(runDir, "tool_calls.jsonl"),
                    JsonSerializer.Serialize(new { Turn = 1, Round = 1, EmpireIndex = 0, ToolCallId = "tc-1", ReceiptId = "rcpt-1", ToolName = "move_army", Succeeded = false, ErrorCode = "BridgeTimeout", IsTimeout = true }) + "\n" +
                    JsonSerializer.Serialize(new { Turn = 1, Round = 2, EmpireIndex = 0, ToolCallId = "tc-legacy", ToolName = "city_queue", Succeeded = false, ErrorCode = "Timeout", IsTimeout = true }) + "\n");
                File.WriteAllText(Path.Combine(runDir, "action_audit.jsonl"),
                    JsonSerializer.Serialize(new { Turn = 1, Round = 1, EmpireIndex = 0, ToolCallId = "tc-1", ReceiptId = "rcpt-1", ActionType = "move_army", IsTimeout = true }) + "\n" +
                    JsonSerializer.Serialize(new { Turn = 1, Round = 2, EmpireIndex = 0, ToolCallId = "tc-legacy", ActionType = "enqueue_construction", IsTimeout = true }) + "\n" +
                    JsonSerializer.Serialize(new { Turn = 1, Round = -1, EmpireIndex = 0, ActionType = "end_turn_barrier", IsTimeout = true }) + "\n");

                using var svc = (IDisposable)Activator.CreateInstance(svcType, new object?[] { tempRoot, "http://127.0.0.1:18765" })!;
                using var ms = new MemoryStream();
                ((Task)svcType.GetMethod("StreamActionAuditCsvAsync")!.Invoke(svc, new object?[]
                {
                    "run_dedup", Path.Combine(runDir, "tool_calls.jsonl"), ms, CancellationToken.None
                })!).GetAwaiter().GetResult();
                string csv = Encoding.UTF8.GetString(ms.ToArray()).Trim();
                string[] lines = csv.Split('\n');
                Assert(lines.Length == 2, $"Expected header + 1 seat row, got:\n{csv}");
                // 1 ReceiptId timeout (deduped) + 1 legacy timeout (deduped) + 1 orphan barrier timeout = 3 timeouts total (NOT 5!)
                string[] cols = lines[1].Trim().Split(',');
                Assert(cols[^2] == "3", $"Expected exactly 3 deduplicated timeouts (got {cols[^2]}): {lines[1]}");
            }
            finally
            {
                if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
            }
        });

        // R29-7 (P1-4): Parity Inspector API (clean pass + frame/yield/FoW violations + zero WorldSeed leak)
        run("R29-7 (P1-4): ParityInspector reconciles GodView vs human_view and flags frame drift, yield drift & all FoW/isolation leaks", () =>
        {
            var webAsm = LoadSiblingAssembly("HumankindArena.WebDashboard", "net8.0", "HumankindArena.WebDashboard.dll");
            var svcType = webAsm.GetType("HumankindArena.WebDashboard.LiveTelemetryService")!;
            string tempRoot = Path.Combine(Path.GetTempPath(), "hk_r29_parity_" + Guid.NewGuid().ToString("N")[..8]);
            string cleanRun = Path.Combine(tempRoot, "run_clean");
            string dirtyRun = Path.Combine(tempRoot, "run_dirty");
            Directory.CreateDirectory(cleanRun);
            Directory.CreateDirectory(dirtyRun);
            try
            {
                File.WriteAllText(Path.Combine(cleanRun, "match_manifest.json"), JsonSerializer.Serialize(new { Status = "Completed", GameId = "g-par", LoadId = "l-par" }));
                WriteGzipJson(Path.Combine(cleanRun, "turns", "turn_0001", "god_view_summary.json.gz"), new
                {
                    Overview = new
                    {
                        GameId = "g-par", LoadId = "l-par", Turn = 1, SandboxFrame = 100, NumberOfMajorEmpires = 2, WorldSeed = 987654321,
                        MajorEmpires = new[]
                        {
                            new { EmpireIndex = 0, EraIndex = 1, Fame = 120.0, FameExact = 120.5m, MoneyStockExact = 50.0m, MoneyNetExact = 10.0m, InfluenceStockExact = 30.0m, InfluenceNetExact = 5.0m, ResearchNetExact = 8.0m, Stability = 90.0, CityCount = 1, ArmyCount = 1 }
                        }
                    }
                });
                WriteGzipJson(Path.Combine(cleanRun, "turns", "turn_0001", "empire_0", "human_view.json.gz"), new
                {
                    Meta = new { EmpireIndex = 0, GameId = "g-par", LoadId = "l-par", Turn = 1, SandboxFrame = 100, NumberOfMajorEmpires = 2, OwnFameExact = 120.5m, WorldSeed = 987654321 },
                    EraAndCulture = new { CurrentEraIndex = 1 },
                    Economy = new { MoneyStockExact = 50.02m, MoneyNetExact = 10.0m, InfluenceStockExact = 30.0m, InfluenceNetExact = 5.0m, ResearchNetExact = 8.0m, Stability = 90.0 },
                    Settlements = new[] { new { Status = "City" }, new { Status = "Outpost" } },
                    Map = new { HexTilesIncluded = true, ExploredHexTiles = new[] { new { TileIndex = 10, VisibilityState = "LiveVisible" }, new { TileIndex = 11, VisibilityState = "ExploredFogged" } } },
                    Military = new
                    {
                        OwnArmies = new[] { new { OwnerEmpireIndex = 0 } },
                        OwnSquadrons = new[] { new { OwnerEmpireIndex = 0 } },
                        VisibleForeignArmies = new[] { new { OwnerEmpireIndex = 1, TileIndex = 10, OwnCondition = (object?)null } }
                    },
                    IncomingTelegrams = new[] { new { IsPublicBroadcast = false, SenderEmpireIndex = 1, RecipientEmpireIndex = 0, Message = "secret" }, new { IsPublicBroadcast = true, SenderEmpireIndex = 1, RecipientEmpireIndex = -1, Message = "pub" } },
                    EventsAndNotifications = new { RecentNotifications = new[] { new { ViewerEmpireIndex = 0 } } },
                    Diplomacy = new { GrievanceViewerEmpireIndex = 0 }
                });

                File.WriteAllText(Path.Combine(dirtyRun, "match_manifest.json"), JsonSerializer.Serialize(new { Status = "Completed", GameId = "g-par", LoadId = "l-par" }));
                WriteGzipJson(Path.Combine(dirtyRun, "turns", "turn_0002", "god_view_full_hexes.json.gz"), new
                {
                    Overview = new
                    {
                        GameId = "g-par", LoadId = "l-par", Turn = 2, SandboxFrame = 200, NumberOfMajorEmpires = 2,
                        MajorEmpires = new[]
                        {
                            new { EmpireIndex = 0, EraIndex = 2, FameExact = 300.0m, MoneyStockExact = 100.0m, CityCount = 2, ArmyCount = 2 }
                        }
                    }
                });
                WriteGzipJson(Path.Combine(dirtyRun, "turns", "turn_0002", "empire_0", "human_view.json.gz"), new
                {
                    Meta = new { EmpireIndex = 0, GameId = "g-par", LoadId = "l-par", Turn = 2, SandboxFrame = 203, NumberOfMajorEmpires = 2, OwnFameExact = 250.0m },
                    EraAndCulture = new { CurrentEraIndex = 1 },
                    Economy = new { MoneyStockExact = 120.0m },
                    Settlements = new[] { new { Status = "City" } },
                    Map = new { HexTilesIncluded = true, ExploredHexTiles = new[] { new { TileIndex = 10, VisibilityState = "ExploredFogged" }, new { TileIndex = 12, VisibilityState = "Unexplored" } } },
                    Military = new
                    {
                        OwnArmies = new[] { new { OwnerEmpireIndex = 1 } },
                        OwnSquadrons = new[] { new { OwnerEmpireIndex = 1 } },
                        VisibleForeignArmies = new[] { new { OwnerEmpireIndex = 1, TileIndex = 10, OwnCondition = new { InHealingArea = true } } }
                    },
                    IncomingTelegrams = new[] { new { IsPublicBroadcast = false, SenderEmpireIndex = 1, RecipientEmpireIndex = 2, Message = "PRIVATE_LEAK_BODY" } },
                    EventsAndNotifications = new { RecentNotifications = new[] { new { ViewerEmpireIndex = 1 } } },
                    Diplomacy = new { GrievanceViewerEmpireIndex = 1 }
                });

                using var svc = (IDisposable)Activator.CreateInstance(svcType, new object?[] { tempRoot, "http://127.0.0.1:18765" })!;
                var parityMethod = svcType.GetMethod("TryBuildParityReport")!;

                object?[] cleanArgs = { "run_clean", null, null, null, null, null, 0 };
                Assert((bool)parityMethod.Invoke(svc, cleanArgs)! && (int)cleanArgs[6]! == 200, "Clean parity call must return 200.");
                string cleanJson = JsonSerializer.Serialize(cleanArgs[4]);
                Assert(!cleanJson.Contains("987654321", StringComparison.Ordinal) && !cleanJson.Contains("WorldSeed", StringComparison.OrdinalIgnoreCase),
                    $"Parity report must never leak WorldSeed: {cleanJson}");
                using (var doc = JsonDocument.Parse(cleanJson))
                {
                    var root = doc.RootElement;
                    Assert(root.GetProperty("overallPassed").GetBoolean() &&
                           root.GetProperty("turnsInspected").GetInt32() == 1 &&
                           root.GetProperty("frameMismatchCount").GetInt32() == 0 &&
                           root.GetProperty("yieldMismatchCount").GetInt32() == 0 &&
                           root.GetProperty("fowViolationCount").GetInt32() == 0,
                        $"Clean parity must pass with zero issues: {cleanJson}");
                }

                object?[] dirtyArgs = { "run_dirty", 2, 0, null, null, null, 0 };
                Assert((bool)parityMethod.Invoke(svc, dirtyArgs)! && (int)dirtyArgs[6]! == 200, "Dirty parity call must return 200 with violations.");
                string dirtyJson = JsonSerializer.Serialize(dirtyArgs[4]);
                Assert(!dirtyJson.Contains("PRIVATE_LEAK_BODY", StringComparison.Ordinal), "Parity report must never leak telegram body.");
                using (var doc = JsonDocument.Parse(dirtyJson))
                {
                    var root = doc.RootElement;
                    Assert(!root.GetProperty("overallPassed").GetBoolean() &&
                           root.GetProperty("frameMismatchCount").GetInt32() >= 1 &&
                           root.GetProperty("yieldMismatchCount").GetInt32() >= 4 &&
                           root.GetProperty("fowViolationCount").GetInt32() >= 7,
                        $"Dirty parity must flag frame, yield, and all FoW/isolation violations: {dirtyJson}");
                }

                // Invalid / missing runId rejected cleanly
                object?[] badArgs = { "../evil", null, null, null, null, null, 0 };
                Assert(!(bool)parityMethod.Invoke(svc, badArgs)! && (int)badArgs[6]! == 400, "Traversal runId must return 400.");
                Assert(ReadRepo("src/HumankindArena.WebDashboard/Program.cs").Contains("/api/runs/{runId}/parity", StringComparison.Ordinal),
                    "Program.cs must map /api/runs/{runId}/parity.");
            }
            finally
            {
                if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
            }
        });

        // R29-8 (P1-5): /api/compare Crossover & Seat-Swap pairing removes spawn bias + non-crossover detection
        run("R29-8 (P1-5): /api/compare detects 2-arm seat-swap crossover, computes paired deltas & flags non-crossover runs", () =>
        {
            var webAsm = LoadSiblingAssembly("HumankindArena.WebDashboard", "net8.0", "HumankindArena.WebDashboard.dll");
            var svcType = webAsm.GetType("HumankindArena.WebDashboard.LiveTelemetryService")!;
            string tempRoot = Path.Combine(Path.GetTempPath(), "hk_r29_xover_" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(tempRoot);
            try
            {
                void WriteArm(string name, string gameId, string loadId, string m0, string m1, double f0, double f1)
                {
                    string dir = Path.Combine(tempRoot, name);
                    Directory.CreateDirectory(dir);
                    File.WriteAllText(Path.Combine(dir, "match_manifest.json"), JsonSerializer.Serialize(new
                    {
                        Status = "Completed", GameId = gameId, LoadId = loadId,
                        FirstRecordedTurn = 1, LastRecordedTurn = 50, NumberOfMajorEmpires = 2,
                        PluginVersion = "0.6.20",
                        Build = new { Contracts = "aaaa1111", Host = "bbbb2222" },
                        RedactedConfig = new
                        {
                            MaxTurns = 50, PlayerSeats = new[] { 0, 1 },
                            DefaultModelProfile = new { Model = m0 },
                            EmpireModelOverrides = new Dictionary<string, object> { ["0"] = new { Model = m0 }, ["1"] = new { Model = m1 } }
                        }
                    }));
                    File.WriteAllText(Path.Combine(dir, "turn_metrics.jsonl"), JsonSerializer.Serialize(new
                    {
                        Turn = 50,
                        Empires = new[] { new { EmpireIndex = 0, Fame = f0, EraIndex = 3 }, new { EmpireIndex = 1, Fame = f1, EraIndex = 3 } }
                    }) + "\n");
                }

                // Strong seat-0 spawn bias (seat 0 always wins 1-1), but model-A beats model-B on BOTH seats!
                WriteArm("arm_a", "same-map", "load-1", "model-A", "model-B", 600.0, 400.0);
                WriteArm("arm_b", "same-map", "load-2", "model-B", "model-A", 520.0, 460.0);
                WriteArm("other_map", "diff-map", "load-3", "model-B", "model-A", 520.0, 460.0);

                using var svc = (IDisposable)Activator.CreateInstance(svcType, new object?[] { tempRoot, "http://127.0.0.1:18765" })!;
                var cmpMethod = svcType.GetMethod("TryBuildRunsComparison")!;

                object?[] swapArgs = { "arm_a,arm_b", null, null, 0 };
                Assert((bool)cmpMethod.Invoke(svc, swapArgs)! && (int)swapArgs[3]! == 200, "2-arm swap compare must return 200.");
                string swapJson = JsonSerializer.Serialize(swapArgs[1]);
                using (var doc = JsonDocument.Parse(swapJson))
                {
                    var root = doc.RootElement;
                    Assert(root.GetProperty("runCount").GetInt32() == 2 && root.GetProperty("sameBuild").GetBoolean(),
                        "Existing /api/compare fields must remain backwards-compatible.");
                    var xo = root.GetProperty("crossover");
                    Assert(xo.GetProperty("detected").GetBoolean() &&
                           xo.GetProperty("mode").GetString() == "two_arm_seat_swap" &&
                           xo.GetProperty("strictComparable").GetBoolean() &&
                           xo.GetProperty("warnings").GetArrayLength() == 0 &&
                           xo.GetProperty("seatMatrix").GetArrayLength() == 2,
                        $"Expected strict two_arm_seat_swap crossover: {swapJson}");
                    var paired = xo.GetProperty("pairedModelSummary");
                    Assert(paired.GetArrayLength() == 2 &&
                           paired[0].GetProperty("model").GetString() == "model-A" &&
                           Math.Abs(paired[0].GetProperty("meanSeatAdjustedDelta").GetDouble() - 35.0) < 0.01 &&
                           Math.Abs(paired[0].GetProperty("pairedVsPeerMeanDelta").GetDouble() - 70.0) < 0.01 &&
                           paired[1].GetProperty("model").GetString() == "model-B" &&
                           Math.Abs(paired[1].GetProperty("meanSeatAdjustedDelta").GetDouble() + 35.0) < 0.01,
                        $"Paired crossover summary must remove spawn bias (+35/+70 vs -35/-70): {swapJson}");
                }

                // Different GameId -> non-crossover
                object?[] nonSwapArgs = { "arm_a,other_map", null, null, 0 };
                Assert((bool)cmpMethod.Invoke(svc, nonSwapArgs)!, "Non-crossover compare must still return 200.");
                using (var doc = JsonDocument.Parse(JsonSerializer.Serialize(nonSwapArgs[1])))
                {
                    var xo = doc.RootElement.GetProperty("crossover");
                    Assert(!xo.GetProperty("detected").GetBoolean() &&
                           xo.GetProperty("mode").GetString() == "none" &&
                           !xo.GetProperty("strictComparable").GetBoolean() &&
                           xo.GetProperty("warnings").GetArrayLength() > 0,
                        "Different GameId runs must not be detected as crossover.");
                }

                string appJs = ReadRepo("src/HumankindArena.WebDashboard/wwwroot/app.js");
                Assert(appJs.Contains("data.crossover", StringComparison.Ordinal) &&
                       appJs.Contains("pairedModelSummary", StringComparison.Ordinal) &&
                       appJs.Contains("esc(m.model)", StringComparison.Ordinal),
                    "app.js must render crossover badge & escaped paired model summary.");
            }
            finally
            {
                if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
            }
        });

        // R29-9 (P1-6 & P2-2): Bounded GZip zip-bomb protection, RunTailCache numeric turn sort/fallback, OverlayHud Relative*Path & Observer 404 narrowing
        run("R29-9 (P1-6 & P2-2): Bounded GZip rejects overflow, RunTailCache numeric turn fallback, OverlayHud Relative*Path & Observer 404 filter", () =>
        {
            var webAsm = LoadSiblingAssembly("HumankindArena.WebDashboard", "net8.0", "HumankindArena.WebDashboard.dll");
            var hudAsm = LoadSiblingAssembly("HumankindArena.OverlayHud", "net8.0-windows", "HumankindArena.OverlayHud.dll");
            var svcType = webAsm.GetType("HumankindArena.WebDashboard.LiveTelemetryService")!;
            var inspType = hudAsm.GetType("HumankindArena.OverlayHud.EmpireInspectorService")!;

            // 1) Bounded GZip rejects payload exceeding cap in BOTH WebDashboard & OverlayHud
            byte[] bombGz;
            using (var rawMs = new MemoryStream())
            {
                using (var gz = new GZipStream(rawMs, CompressionLevel.Optimal, leaveOpen: true))
                    gz.Write(new byte[4096], 0, 4096);
                bombGz = rawMs.ToArray();
            }

            var webBounded = svcType.GetMethod("ReadGzipBytesBounded", BindingFlags.NonPublic | BindingFlags.Static)!;
            bool webThrew = false;
            try
            {
                using var ms = new MemoryStream(bombGz);
                webBounded.Invoke(null, new object[] { ms, 1024 });
            }
            catch (TargetInvocationException tie) when (tie.InnerException is InvalidDataException) { webThrew = true; }
            Assert(webThrew, "WebDashboard ReadGzipBytesBounded must throw InvalidDataException on overflow.");

            using (var msOk = new MemoryStream(bombGz))
            {
                byte[] okBytes = (byte[])webBounded.Invoke(null, new object[] { msOk, 4096 })!;
                Assert(okBytes.Length == 4096, "ReadGzipBytesBounded must accept payload equal to limit.");
            }

            var hudBounded = inspType.GetMethod("ReadGzipBytesBoundedAsync", BindingFlags.NonPublic | BindingFlags.Static)!;
            bool hudThrew = false;
            try
            {
                using var ms = new MemoryStream(bombGz);
                ((Task<byte[]>)hudBounded.Invoke(null, new object[] { ms, 1024, CancellationToken.None })!).GetAwaiter().GetResult();
            }
            catch (InvalidDataException) { hudThrew = true; }
            Assert(hudThrew, "OverlayHud ReadGzipBytesBoundedAsync must throw InvalidDataException on overflow.");

            // 2) RunTailCache GetDiskGodFallback: numeric sort (turn_10000 > turn_9999) + skips corrupt mid-write latest turn
            string tempRoot = Path.Combine(Path.GetTempPath(), "hk_r29_plat_" + Guid.NewGuid().ToString("N")[..8]);
            string runDir = Path.Combine(tempRoot, "run_sort");
            string outsideDir = Path.Combine(tempRoot, "outside");
            Directory.CreateDirectory(runDir);
            Directory.CreateDirectory(outsideDir);
            try
            {
                WriteGzipJson(Path.Combine(runDir, "turns", "turn_9999", "god_view_summary.json.gz"), new { Overview = new { Turn = 9999 } });
                WriteGzipJson(Path.Combine(runDir, "turns", "turn_10000", "god_view_summary.json.gz"), new { Overview = new { Turn = 10000 } });
                Directory.CreateDirectory(Path.Combine(runDir, "turns", "turn_10001"));
                File.WriteAllBytes(Path.Combine(runDir, "turns", "turn_10001", "god_view_summary.json.gz"), Encoding.UTF8.GetBytes("corrupt-partial-write"));

                var cacheType = svcType.GetNestedType("RunTailCache", BindingFlags.NonPublic)!;
                var cache = Activator.CreateInstance(cacheType, new object[] { "run_sort", runDir })!;
                var fallbackMethod = cacheType.GetMethod("GetDiskGodFallback", BindingFlags.NonPublic | BindingFlags.Instance)!;
                var node = fallbackMethod.Invoke(cache, Array.Empty<object>());
                Assert(node != null && node.ToString()!.Contains("10000", StringComparison.Ordinal),
                    $"GetDiskGodFallback must sort turn_10000 > turn_9999 and skip corrupt turn_10001, got: {node}");

                string tailCore = ReadRepo("src/HumankindArena.WebDashboard/Telemetry/RunTailCache.Core.cs");
                Assert(tailCore.Contains("IsSafeDirectory(turnsDir)", StringComparison.Ordinal) &&
                       tailCore.Contains("ParseTurnDirNumber(d.Name)", StringComparison.Ordinal) &&
                       tailCore.Contains("IsSafeRegularFile(gzPath)", StringComparison.Ordinal),
                    "RunTailCache.Core.cs GetDiskGodFallback must enforce ReparsePoint safety and numeric turn sorting.");
                Assert(ReadRepo("src/HumankindArena.WebDashboard/TimelineArchiveBuilder.cs").Contains("ParseTurnDirNumber(d.Name)", StringComparison.Ordinal) &&
                       ReadRepo("src/HumankindArena.WebDashboard/Analytics/RunAnalyticsIndexer.cs").Contains("ParseTurnDirNumber(d.Name)", StringComparison.Ordinal),
                    "TimelineArchiveBuilder & RunAnalyticsIndexer must sort turn_* numerically.");

                // 3) OverlayHud EmpireInspectorService ResolveSafeCallArtifactPath prefers Relative*Path and rejects traversal
                string empTurnDir = Path.Combine(runDir, "turns", "turn_0040", "empire_1");
                Directory.CreateDirectory(empTurnDir);
                string seqFile = Path.Combine(empTurnDir, "call_01_seq17_reasoning.md");
                string legacyFile = Path.Combine(empTurnDir, "call_01_reasoning.md");
                string outsideFile = Path.Combine(outsideDir, "secret.md");
                File.WriteAllText(seqFile, "seq-wakeup-reasoning");
                File.WriteAllText(legacyFile, "legacy-reasoning");
                File.WriteAllText(outsideFile, "secret");

                var resolvePath = inspType.GetMethod("ResolveSafeCallArtifactPath", BindingFlags.NonPublic | BindingFlags.Static)!;
                string pickedRel = (string)resolvePath.Invoke(null, new object?[] { runDir, empTurnDir, "turns/turn_0040/empire_1/call_01_seq17_reasoning.md", "call_01_reasoning.md" })!;
                Assert(string.Equals(Path.GetFullPath(pickedRel), Path.GetFullPath(seqFile), StringComparison.OrdinalIgnoreCase),
                    $"ResolveSafeCallArtifactPath must prefer valid RelativeReasoningPath: {pickedRel}");

                string pickedTraversal = (string)resolvePath.Invoke(null, new object?[] { runDir, empTurnDir, "../outside/secret.md", "call_01_reasoning.md" })!;
                Assert(string.Equals(Path.GetFullPath(pickedTraversal), Path.GetFullPath(legacyFile), StringComparison.OrdinalIgnoreCase),
                    $"ResolveSafeCallArtifactPath must reject traversal and fall back to legacy path: {pickedTraversal}");

                string pickedEmpty = (string)resolvePath.Invoke(null, new object?[] { runDir, empTurnDir, "", "call_01_reasoning.md" })!;
                Assert(string.Equals(Path.GetFullPath(pickedEmpty), Path.GetFullPath(legacyFile), StringComparison.OrdinalIgnoreCase),
                    $"ResolveSafeCallArtifactPath must fall back when relative path is empty: {pickedEmpty}");

                // 4) Observer ExportWatchPacker.cs narrows series exception handling to WatchHttpException 404
                string expWatch = ReadRepo("tools/Observer/Src/ExportWatchPacker.cs");
                Assert(expWatch.Contains("catch (WatchHttpException ex) when (ex.StatusCode == 404)", StringComparison.Ordinal),
                    "ExportWatchPacker.cs must narrow series exception handling to HTTP 404.");
            }
            finally
            {
                if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
            }
        });

        // R29-10 (Hygiene, Line Caps <= 980 & Frozen High-Water Files Untouched)
        run("R29-10 (Hygiene & Caps): All R29 C# files <= 980 lines, zero LocalEmpire/secrets & zero frozen files modified", () =>
        {
            string root = FindRepoRoot();
            string[] r29Files =
            {
                "src/HumankindArena.Orchestrator/Tools/LiveCombatPreviewPanel.cs",
                "src/HumankindArena.Orchestrator/Tools/LiveUnitPanel.cs",
                "src/HumankindArena.Orchestrator/Scenarios/PreparationOrder.Stage3Actions.cs",
                "src/HumankindArena.Orchestrator/Tools/Queues/QueueExecution.cs",
                "src/HumankindArena.Orchestrator/Tools/Simulation/OrderVerificationPolling.cs",
                "src/HumankindArena.Orchestrator/Tools/Simulation/Diagnostics/ActionFailureDiagnostics.cs",
                "src/HumankindArena.Orchestrator/Tools/Simulation/Diagnostics/ActionFailureDiagnostics.Extended.cs",
                "src/HumankindArena.Orchestrator/Tests/Round29OrchestratorAndPlatform20Tests.cs",
                "src/HumankindArena.WebDashboard/Program.cs",
                "src/HumankindArena.WebDashboard/TimelineArchiveBuilder.cs",
                "src/HumankindArena.WebDashboard/Analytics/RunAnalyticsIndexer.cs",
                "src/HumankindArena.WebDashboard/Analytics/RunAnalyticsStreamParser.cs",
                "src/HumankindArena.WebDashboard/Telemetry/LiveTelemetryService.cs",
                "src/HumankindArena.WebDashboard/Telemetry/LiveTelemetryService.ActionAuditExport.cs",
                "src/HumankindArena.WebDashboard/Telemetry/LiveTelemetryService.ResearchExport.cs",
                "src/HumankindArena.WebDashboard/Telemetry/LiveTelemetryService.ParityInspector.cs",
                "src/HumankindArena.WebDashboard/Telemetry/LiveTelemetryService.CompareCrossover.cs",
                "src/HumankindArena.WebDashboard/Telemetry/RunTailCache.Core.cs",
                "src/HumankindArena.WebDashboard/Watch/WatchLibrary.cs",
                "src/HumankindArena.WebDashboard/Watch/WatchSeries.cs",
                "src/HumankindArena.OverlayHud/EmpireInspectorService.cs"
            };
            foreach (string rel in r29Files)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), $"Missing R29 file: {rel}");
                int lines = File.ReadAllLines(full).Length;
                Assert(lines <= 980, $"Line cap exceeded for {rel}: {lines} > 980.");
                string raw = File.ReadAllText(full);
                Assert(!Regex.IsMatch(raw, @"sk-[A-Za-z0-9]{10,}"), $"{rel} must not contain synthetic sk- secrets.");
                if (!rel.EndsWith("Tests.cs", StringComparison.Ordinal))
                    Assert(!raw.Contains("LocalEmpire", StringComparison.Ordinal), $"{rel} must not reference LocalEmpire.");
            }
        });
    }
}
