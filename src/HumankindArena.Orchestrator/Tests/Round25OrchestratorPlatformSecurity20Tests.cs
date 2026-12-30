using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// Round 25 Track 3 (Orchestrator Diffs/Arguments/Sanitizer + WebDashboard Research CSP/XSS
/// + OverlayHud Observer-Safe Polling &amp; Parsing) deterministic offline regression tests.
/// </summary>
public static class Round25OrchestratorPlatformSecurity20Tests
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
            Path.GetDirectoryName(typeof(Round25OrchestratorPlatformSecurity20Tests).Assembly.Location) ?? string.Empty,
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

    private static Assembly LoadOverlayHudAssembly()
    {
        string repo = FindRepoRoot();
        string rel = Path.Combine(repo, "src", "HumankindArena.OverlayHud", "bin", "Release", "net8.0-windows", "HumankindArena.OverlayHud.dll");
        if (File.Exists(rel)) return Assembly.LoadFrom(rel);
        string dbg = Path.Combine(repo, "src", "HumankindArena.OverlayHud", "bin", "Debug", "net8.0-windows", "HumankindArena.OverlayHud.dll");
        if (File.Exists(dbg)) return Assembly.LoadFrom(dbg);
        throw new FileNotFoundException("HumankindArena.OverlayHud.dll not built; run dotnet build first.");
    }

    private static EmpireCompleteHumanView BuildView(
        int seat = 1, int turn = 40, int frame = 500, bool isReady = false, int width = 10, int height = 10)
    {
        var v = new EmpireCompleteHumanView
        {
            Meta = new()
            {
                EmpireIndex = seat, Turn = turn, IsAlive = true, IsReady = isReady,
                NumberOfMajorEmpires = 4, GameId = "r25-game", LoadId = "r25-load",
                BridgeVersion = ArenaRelease.Current, SandboxFrame = frame,
                WorldWidth = width, WorldHeight = height,
                KnownFameStandings = Enumerable.Range(0, 4).Select(i => new FameStandingDto
                {
                    EmpireIndex = i, IsSelf = i == seat, IsAlive = true, EmpireName = $"Empire{i}", Rank = i + 1
                }).ToList()
            }
        };
        v.Map.HexTilesIncluded = true;
        return v;
    }

    private static GameActionCommandDto Cmd(string actionType, Dictionary<string, string>? p = null, string id = "r25-1") =>
        new() { ActionId = id, ActionType = actionType, Parameters = p ?? new() };

    private static GameActionResultDto OkTicket(
        string actionType, string orderType, string actionId = "r25-1", string post = "Valid", byte postVal = 1) => new()
    {
        ActionId = actionId, ActionType = actionType, Succeeded = true,
        OrderType = orderType, OrderResponse = "Valid", PostOrderResponse = post, PostOrderResponseValue = postVal
    };

    private static BattleCompleteState BuildBattle(
        ulong bid, int atk, int def, int viewer, string state, int round = 1, int battleTurn = 40,
        bool confirmed = true, bool playerControl = true)
    {
        string role = viewer == atk ? "Attacker" : "Defender";
        return new BattleCompleteState
        {
            BattleGuid = bid, AttackerEmpireIndex = atk, DefenderEmpireIndex = def,
            BattleState = state, CurrentRound = round, MaximumRoundCount = 3,
            EmpirePlayingIndex = viewer, IsFinished = state is "Result" or "ResultAcknowledge",
            AttackerMainArmyGuid = 401UL, DefenderMainArmyGuid = 402UL, ViewerBattleSlot = 0,
            ViewerTurn = new BattleViewerTurnDto
            {
                EmpireIndex = viewer, BattleState = state, ViewerRole = role, OwnGroupRole = role,
                OwnContenderVerified = true, OwnConfirmationReady = confirmed,
                PlayerControlEnabled = playerControl, RequireManualBattles = playerControl, ForceAIControl = false,
                CurrentTurn = battleTurn,
                CanContinueSiegeNow = state is "Siege" or "SiegeContinued",
                CanAbandonSiegeNow = state is "Siege" or "SiegeContinued",
                CanSurrenderNow = state is "Siege" or "SiegeContinued",
                VisibleArenaTiles = new() { 0, 1, 2, 3 }
            },
            Report = new BattleReportDto
            {
                Available = true, SimulationBattleState = state, RoundCount = round,
                Units = new()
            }
        };
    }

    private static RetainedBattleResult BuildRetained(
        ulong bid, int viewer, int turn, string role, string result, string victoryType, bool siege = true) => new()
    {
        BattleGuid = bid, ObservedAtTurn = turn, ObservedAtFrame = 510, NotificationId = 701,
        ViewerEmpireIndex = viewer, GameId = "r25-game", LoadId = "r25-load", OwnGroupRole = role,
        GroupResult = result, VictoryType = victoryType, WasSiege = siege, WasAmbush = false,
        NumberOfRounds = 1, NumberOfOwnUnits = 1
    };

    private static void PutFieldAndPayload(TurnNotificationDto n, string key, object value)
    {
        n.Payload[key] = value;
        n.Fields[key] = Convert.ToString(value, CultureInfo.InvariantCulture)!;
    }

    private static void AddBattleAftermathNotif(
        EmpireCompleteHumanView view, ulong bid, int notifId, int turn, int atk, int def,
        string ownRole, string ownResult, string victoryType, bool siege = true)
    {
        var n = new TurnNotificationDto
        {
            NotificationId = notifId, Turn = turn, ObservedAtTurn = turn, FirstSeenTurn = turn,
            IsNewThisTurn = true, ViewerEmpireIndex = view.Meta.EmpireIndex,
            Category = "BattleAftermath", DataType = "BattleAftermathNotificationData",
            Status = "None", Flags = "None", PayloadComplete = true, Summary = "Battle aftermath"
        };
        PutFieldAndPayload(n, "BattleGUID", bid);
        PutFieldAndPayload(n, "AttackerEmpireIndex", atk);
        PutFieldAndPayload(n, "DefenderEmpireIndex", def);
        PutFieldAndPayload(n, "OwnGroupRole", ownRole);
        PutFieldAndPayload(n, ownRole + "Result", ownResult);
        PutFieldAndPayload(n, ownRole + "Units", 2);
        PutFieldAndPayload(n, ownRole + "DeadUnits", ownResult == "Defeat" ? 2 : 0);
        PutFieldAndPayload(n, "VictoryType", victoryType);
        PutFieldAndPayload(n, "NumberOfRounds", 1);
        PutFieldAndPayload(n, "WasSiege", siege);
        PutFieldAndPayload(n, "WasAmbush", false);
        view.EventsAndNotifications.RecentNotifications.Add(n);
        view.EventsAndNotifications.NotificationCount = view.EventsAndNotifications.RecentNotifications.Count;
        view.EventsAndNotifications.UnreadableNotificationCount = 0;
        view.EventsAndNotifications.NotificationsTruncated = false;
    }

    private sealed class ScriptedHttpHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> fn) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => fn(request, ct);
    }

    private static HttpResponseMessage JsonResponse(object payload, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json") };

    public static void Register(Action<string, Action> run)
    {
        run("R25-1 (B-P0-1): GrievanceBatchEvidence native same-territory superseded sibling handling", () =>
        {
            static EmpireCompleteHumanView GrievanceBatchView(int frame, (int idx, string gainType, int terr)[] rows)
            {
                var v = BuildView(seat: 3, turn: 20, frame: frame);
                v.Diplomacy.GrievanceViewerEmpireIndex = 3;
                var link = new MajorDiplomaticRelationDto
                {
                    OtherEmpireIndex = 0, OtherEmpireName = "Partner", OtherIsAlive = true,
                    DiplomaticState = "Peace", IsAtWar = false
                };
                foreach (var (idx, gainType, terr) in rows)
                {
                    v.Diplomacy.Grievances.Add(new GrievanceDto
                    {
                        AggrievedEmpireIndex = 3, OffenderEmpireIndex = 0, Index = idx,
                        TurnCreated = 10, Status = "Active", GrievanceType = "BorderFriction",
                        TargetGainType = gainType, TargetTerritoryIndex = terr,
                        Renounced = false, OverridedByDemand = false, LinkedDemandIndex = -1
                    });
                    foreach (string act in new[] { "CreateDemand", "RenounceGrievance" })
                    {
                        link.GrievanceOpportunities.Add(new GrievanceOpportunityDto
                        {
                            Action = act, GrievanceIndex = idx, GrievanceType = "BorderFriction",
                            TurnObserved = 10, IsAvailable = true, FailureFlags = "None",
                            NumberOfUsableGrievances = rows.Length, BatchAvailable = true
                        });
                    }
                }
                v.Diplomacy.MajorRelations.Add(link);
                return v;
            }

            static (OrderOutcomeKind Outcome, string Feedback) Verify(
                GameActionCommandDto cmd, EmpireCompleteHumanView before, EmpireCompleteHumanView after) =>
                SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(
                    3, cmd, OkTicket(cmd.ActionType, "OrderExecuteGrievanceActionBatch", cmd.ActionId), before, after);

            static DemandDto TermFor(GrievanceDto g, int demandIdx) => new()
            {
                InitiatorEmpireIndex = g.AggrievedEmpireIndex, TargetEmpireIndex = g.OffenderEmpireIndex,
                Index = demandIdx, GrievanceType = g.GrievanceType, GrievanceCount = 1,
                TargetGainType = g.TargetGainType, TargetTerritoryIndex = g.TargetTerritoryIndex,
                Status = "Valid", TurnCreated = 20
            };

            // Positive A: slot 0 Territory#5 creates Demand#10, slot 1 Territory#5 superseded, slot 2 Money creates Demand#11.
            var spec3 = new[] { (8, "Territory", 5), (13, "Territory", 5), (21, "Money", -1) };
            var b3 = GrievanceBatchView(500, spec3);
            var cmd3 = SimulationOrderToolHandler.TranslateToBridgeCommand("g-sup-1", "grievance",
                new() { ["empireId"] = "0", ["action"] = "demand_all", ["grievanceIds"] = "8,13,21" }, b3).Cmd!;
            var a3 = GrievanceBatchView(501, spec3);
            a3.Diplomacy.Grievances[0].LinkedDemandIndex = 10;
            a3.Diplomacy.Grievances[0].Status = "Demanded";
            a3.Diplomacy.Demands.Add(TermFor(a3.Diplomacy.Grievances[0], 10));
            a3.Diplomacy.Grievances[1].OverridedByDemand = true;
            a3.Diplomacy.Grievances[1].Status = "Superseded";
            a3.Diplomacy.Grievances[1].LinkedDemandIndex = -1;
            a3.Diplomacy.Grievances[2].LinkedDemandIndex = 11;
            a3.Diplomacy.Grievances[2].Status = "Demanded";
            a3.Diplomacy.Demands.Add(TermFor(a3.Diplomacy.Grievances[2], 11));
            var ok3 = Verify(cmd3, b3, a3);
            Assert(ok3.Outcome == OrderOutcomeKind.Applied && ok3.Feedback.Contains("Demand#10") && ok3.Feedback.Contains("Demand#11"),
                $"Same-territory superseded sibling batch should be Applied: {ok3}");

            // Negative 1: superseded sibling with wrong status / renounced / linked demand / null flag must be rejected.
            a3.Diplomacy.Grievances[1].Status = "Active";
            Assert(Verify(cmd3, b3, a3).Outcome == OrderOutcomeKind.PendingOrUnverified, "Superseded row with Status=Active must fail.");
            a3.Diplomacy.Grievances[1].Status = "Superseded";
            a3.Diplomacy.Grievances[1].Renounced = true;
            Assert(Verify(cmd3, b3, a3).Outcome == OrderOutcomeKind.PendingOrUnverified, "Superseded row with Renounced=true must fail.");
            a3.Diplomacy.Grievances[1].Renounced = false;
            a3.Diplomacy.Grievances[1].LinkedDemandIndex = 10;
            Assert(Verify(cmd3, b3, a3).Outcome == OrderOutcomeKind.PendingOrUnverified, "Superseded row with LinkedDemandIndex>=0 must fail.");
            a3.Diplomacy.Grievances[1].LinkedDemandIndex = -1;
            a3.Diplomacy.Grievances[1].OverridedByDemand = null;
            Assert(Verify(cmd3, b3, a3).Outcome == OrderOutcomeKind.PendingOrUnverified, "Row with OverridedByDemand=null must fail.");
            a3.Diplomacy.Grievances[1].OverridedByDemand = true;

            // Negative 2: non-Territory row (Money slot 2) superseded must be rejected.
            a3.Diplomacy.Grievances[2].OverridedByDemand = true;
            a3.Diplomacy.Grievances[2].Status = "Superseded";
            a3.Diplomacy.Grievances[2].LinkedDemandIndex = -1;
            Assert(Verify(cmd3, b3, a3).Outcome == OrderOutcomeKind.PendingOrUnverified, "Non-Territory superseded row must fail.");

            // Negative 3: slot 0 superseded while slot 1 creates the same-territory demand must be rejected.
            var spec2Same = new[] { (8, "Territory", 5), (13, "Territory", 5) };
            var bSlot0 = GrievanceBatchView(500, spec2Same);
            var cmdSlot0 = SimulationOrderToolHandler.TranslateToBridgeCommand("g-sup-2", "grievance",
                new() { ["empireId"] = "0", ["action"] = "demand_all", ["grievanceIds"] = "8,13" }, bSlot0).Cmd!;
            var aSlot0 = GrievanceBatchView(501, spec2Same);
            aSlot0.Diplomacy.Grievances[0].OverridedByDemand = true;
            aSlot0.Diplomacy.Grievances[0].Status = "Superseded";
            aSlot0.Diplomacy.Grievances[1].LinkedDemandIndex = 14;
            aSlot0.Diplomacy.Grievances[1].Status = "Demanded";
            aSlot0.Diplomacy.Demands.Add(TermFor(aSlot0.Diplomacy.Grievances[1], 14));
            Assert(Verify(cmdSlot0, bSlot0, aSlot0).Outcome == OrderOutcomeKind.PendingOrUnverified, "Slot 0 superseded must fail.");

            // Negative 4: duplicate non-overridden rows BOTH creating demands on same known Territory#5 must be rejected.
            var aDupTerr = GrievanceBatchView(501, spec2Same);
            for (int i = 0; i < 2; i++)
            {
                aDupTerr.Diplomacy.Grievances[i].LinkedDemandIndex = 30 + i;
                aDupTerr.Diplomacy.Grievances[i].Status = "Demanded";
                aDupTerr.Diplomacy.Demands.Add(TermFor(aDupTerr.Diplomacy.Grievances[i], 30 + i));
            }
            Assert(Verify(cmdSlot0, bSlot0, aDupTerr).Outcome == OrderOutcomeKind.PendingOrUnverified, "Duplicate non-overridden demands on same known territory must fail.");

            // Negative 5: unmatched territory (Territory#9 superseded when only Territory#5 created) must be rejected.
            var specDiff = new[] { (8, "Territory", 5), (13, "Territory", 9) };
            var bDiff = GrievanceBatchView(500, specDiff);
            var cmdDiff = SimulationOrderToolHandler.TranslateToBridgeCommand("g-sup-3", "grievance",
                new() { ["empireId"] = "0", ["action"] = "demand_all", ["grievanceIds"] = "8,13" }, bDiff).Cmd!;
            var aDiff = GrievanceBatchView(501, specDiff);
            aDiff.Diplomacy.Grievances[0].LinkedDemandIndex = 40;
            aDiff.Diplomacy.Grievances[0].Status = "Demanded";
            aDiff.Diplomacy.Demands.Add(TermFor(aDiff.Diplomacy.Grievances[0], 40));
            aDiff.Diplomacy.Grievances[1].OverridedByDemand = true;
            aDiff.Diplomacy.Grievances[1].Status = "Superseded";
            Assert(Verify(cmdDiff, bDiff, aDiff).Outcome == OrderOutcomeKind.PendingOrUnverified, "Unmatched territory superseded row must fail.");

            // Positive B + Negative 6: unknown territory (-1) matches only unknown territory (-1), never known territory.
            var specUnk = new[] { (8, "Territory", -1), (13, "Territory", -1) };
            var bUnk = GrievanceBatchView(500, specUnk);
            var cmdUnk = SimulationOrderToolHandler.TranslateToBridgeCommand("g-sup-4", "grievance",
                new() { ["empireId"] = "0", ["action"] = "demand_all", ["grievanceIds"] = "8,13" }, bUnk).Cmd!;
            var aUnk = GrievanceBatchView(501, specUnk);
            aUnk.Diplomacy.Grievances[0].LinkedDemandIndex = 41;
            aUnk.Diplomacy.Grievances[0].Status = "Demanded";
            aUnk.Diplomacy.Demands.Add(TermFor(aUnk.Diplomacy.Grievances[0], 41));
            aUnk.Diplomacy.Grievances[1].OverridedByDemand = true;
            aUnk.Diplomacy.Grievances[1].Status = "Superseded";
            Assert(Verify(cmdUnk, bUnk, aUnk).Outcome == OrderOutcomeKind.Applied, "Unknown-territory superseded sibling should pass.");

            // Negative 7: RenounceGrievance strictly requires OverridedByDemand == false.
            var cmdRen = SimulationOrderToolHandler.TranslateToBridgeCommand("g-ren-1", "grievance",
                new() { ["empireId"] = "0", ["action"] = "renounce_all", ["grievanceIds"] = "8,13" }, bSlot0).Cmd!;
            var aRen = GrievanceBatchView(501, spec2Same);
            aRen.Diplomacy.Grievances[0].Renounced = true;
            aRen.Diplomacy.Grievances[0].Status = "Renounced";
            aRen.Diplomacy.Grievances[1].Renounced = true;
            aRen.Diplomacy.Grievances[1].Status = "Renounced";
            aRen.Diplomacy.Grievances[1].OverridedByDemand = true;
            Assert(Verify(cmdRen, bSlot0, aRen).Outcome == OrderOutcomeKind.PendingOrUnverified, "RenounceGrievance must reject OverridedByDemand=true.");
        });

        run("R25-2 (B-P0-2): Air Squadron heal_units & upgrade_units unblocked end-to-end while disband stays army-only", () =>
        {
            var spec = TurnToolCatalog.AllSpecs["army_upkeep"];
            Assert(spec.ParameterNames.Contains("squadronId") && !spec.RequiredParameters.Contains("squadronId"),
                "army_upkeep schema must declare optional squadronId.");

            // MilitaryOrderArguments positive & negative checks.
            Assert(MilitaryOrderArguments.Check("army_upkeep", new() { ["op"] = "heal", ["squadronId"] = "700", ["units"] = "71" }) == null,
                "army_upkeep heal with squadronId should pass argument check.");
            Assert(MilitaryOrderArguments.Check("army_upkeep", new() { ["op"] = "upgrade", ["squadronId"] = "700", ["units"] = "71", ["upgradeNames"] = "AirUnit_Jet" }) == null,
                "army_upkeep upgrade with squadronId should pass argument check.");
            Assert(MilitaryOrderArguments.Check("army_upkeep", new() { ["op"] = "heal", ["armyId"] = "100", ["squadronId"] = "700", ["units"] = "71" }) != null,
                "Providing both armyId and squadronId must be rejected.");
            Assert(MilitaryOrderArguments.Check("army_upkeep", new() { ["op"] = "heal", ["units"] = "71" }) != null,
                "Providing neither armyId nor squadronId must be rejected.");
            Assert(MilitaryOrderArguments.Check("army_upkeep", new() { ["op"] = "upgrade", ["squadronId"] = "0", ["units"] = "71" }) != null,
                "Zero squadronId must be rejected.");
            Assert(MilitaryOrderArguments.Check("army_upkeep", new() { ["op"] = "disband", ["squadronId"] = "700", ["units"] = "71" }) != null,
                "army_upkeep disband must remain army-only and reject squadronId.");

            static EmpireCompleteHumanView AirView(int frame, float hp, string defName, decimal money)
            {
                var v = BuildView(seat: 1, turn: 60, frame: frame);
                v.Economy.MoneyStock = (float)money;
                v.Economy.MoneyStockExact = money;
                v.Military.OwnSquadrons.Add(new SquadronCompleteState
                {
                    SquadronGuid = 700UL, OwnerEmpireIndex = 1, TileIndex = 12, Column = 2, Row = 1,
                    UnitCount = 1, IsLockedByBattle = false,
                    Units = new()
                    {
                        new UnitCompleteState
                        {
                            UnitGuid = 71UL, DefinitionName = defName, HealthRatio = hp,
                            CanHealNow = hp < 1f, HealResourcesMet = true, HealCost = 50f,
                            HasUpgrade = defName == "AirUnit_Biplane", UpgradeDefinitionName = defName == "AirUnit_Biplane" ? "AirUnit_Fighter" : "",
                            CanUpgradeNow = defName == "AirUnit_Biplane", UpgradeResourcesMet = true, UpgradeCost = 100f
                        }
                    }
                });
                return v;
            }

            // Full end-to-end: heal squadron
            var bHeal = AirView(500, 0.5f, "AirUnit_Biplane", 500m);
            var (hErr, hCmd) = SimulationOrderToolHandler.TranslateToBridgeCommand("sq-heal", "army_upkeep",
                new() { ["op"] = "heal", ["squadronId"] = "700", ["units"] = "71" }, bHeal);
            Assert(hErr == null && hCmd != null && hCmd.ActionType == "heal_units" && hCmd.Parameters["entityGuid"] == "700",
                $"Squadron heal translation failed: {hErr}");
            Assert(SimulationOrderToolHandler.ValidateAgainstLiveState(hCmd!, bHeal) == null, "Squadron heal live validation failed.");
            var (hSan, hNotes) = CommandPreFlightSanitizer.SanitizeBatch(bHeal, new() { hCmd! });
            Assert(hSan.Count == 1 && hNotes.Count == 0, $"Sanitizer rejected valid squadron heal: {string.Join("; ", hNotes)}");
            var aHeal = AirView(501, 1.0f, "AirUnit_Biplane", 450m);
            var hDiff = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, hCmd!, OkTicket("heal_units", "OrderHealUnits", "sq-heal"), bHeal, aHeal);
            Assert(hDiff.Outcome == OrderOutcomeKind.Applied && hDiff.Feedback.Contains("Squadron 700"), $"Squadron heal diff failed: {hDiff}");

            // Full end-to-end: upgrade squadron
            var (uErr, uCmd) = SimulationOrderToolHandler.TranslateToBridgeCommand("sq-upg", "army_upkeep",
                new() { ["op"] = "upgrade", ["squadronId"] = "700", ["units"] = "71", ["upgradeNames"] = "AirUnit_Fighter" }, bHeal);
            Assert(uErr == null && uCmd != null && uCmd.ActionType == "upgrade_units" && uCmd.Parameters["entityGuid"] == "700",
                $"Squadron upgrade translation failed: {uErr}");
            Assert(SimulationOrderToolHandler.ValidateAgainstLiveState(uCmd!, bHeal) == null, "Squadron upgrade live validation failed.");
            var (uSan, uNotes) = CommandPreFlightSanitizer.SanitizeBatch(bHeal, new() { uCmd! });
            Assert(uSan.Count == 1 && uNotes.Count == 0, $"Sanitizer rejected valid squadron upgrade: {string.Join("; ", uNotes)}");
            var aUpg = AirView(501, 0.5f, "AirUnit_Fighter", 400m);
            var uDiff = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, uCmd!, OkTicket("upgrade_units", "OrderUpgradeUnits", "sq-upg"), bHeal, aUpg);
            Assert(uDiff.Outcome == OrderOutcomeKind.Applied && uDiff.Feedback.Contains("Squadron 700"), $"Squadron upgrade diff failed: {uDiff}");

            // Sanitizer negative checks: disband_units rejects squadron; heal_units rejects wrong unitGuid.
            var disbandSqCmd = Cmd("disband_units", new() { ["entityGuid"] = "700", ["unitGuids"] = "71" }, "sq-dis");
            Assert(CommandPreFlightSanitizer.SanitizeBatch(bHeal, new() { disbandSqCmd }).SanitizedCommands.Count == 0,
                "Sanitizer must keep disband_units army-only and reject squadron GUID.");
            var wrongUnitCmd = Cmd("heal_units", new() { ["entityGuid"] = "700", ["unitGuids"] = "999" }, "sq-bad");
            Assert(CommandPreFlightSanitizer.SanitizeBatch(bHeal, new() { wrongUnitCmd }).SanitizedCommands.Count == 0,
                "Sanitizer must reject unit GUID not in squadron.");
        });

        run("R25-3 (B-P1-1): OrderBattleAbandonSiege VictoryType=Surrender & Minor/0-Morale ClosedSiegeEvidence", () =>
        {
            const ulong bid = 925UL, sid = 926UL;
            // 1. Boundary abandon requires VictoryType=Surrender (rejects Retreat / Annihilation / Victory).
            var bAb = BuildView(seat: 1, turn: 40, frame: 500, isReady: true);
            bAb.Military.ActiveBattles.Add(BuildBattle(bid, 1, 2, 1, "Siege"));
            bAb.Military.ActiveSieges.Add(new SiegeSummaryDto { SiegeGuid = sid, BattleGuid = bid, BesiegerEmpireIndex = 1, DefenderEmpireIndex = 2, ViewerRole = "Besieger", SiegeState = "Siege", SettlementGuid = 3002UL, TileIndex = 24 });
            var abCmd = Cmd("manage_siege", new() { ["battleGuid"] = bid.ToString(), ["decision"] = "abandon" }, "ab-1");
            var abTick = OkTicket("manage_siege", "OrderBattleAbandonSiege", "ab-1");

            var aAbSurrender = BuildView(seat: 1, turn: 41, frame: 550);
            aAbSurrender.Military.RetainedBattleResults.Add(BuildRetained(bid, 1, 40, "Attacker", "Defeat", "Surrender"));
            Assert(SimulationOrderToolHandler.TryBoundaryEndRound(1, abCmd, abTick, bAb, aAbSurrender) is { Outcome: OrderOutcomeKind.Applied },
                "Boundary abandon with VictoryType=Surrender must be Applied.");

            var aAbRetreat = BuildView(seat: 1, turn: 41, frame: 550);
            aAbRetreat.Military.RetainedBattleResults.Add(BuildRetained(bid, 1, 40, "Attacker", "Defeat", "Retreat"));
            Assert(SimulationOrderToolHandler.TryBoundaryEndRound(1, abCmd, abTick, bAb, aAbRetreat) == null,
                "Boundary abandon with VictoryType=Retreat must be rejected (native IL uses Surrender=4).");

            var bSur = BuildView(seat: 1, turn: 40, frame: 500, isReady: true);
            bSur.Military.ActiveBattles.Add(BuildBattle(bid, 2, 1, 1, "Siege"));
            bSur.Military.ActiveSieges.Add(new SiegeSummaryDto { SiegeGuid = sid, BattleGuid = bid, BesiegerEmpireIndex = 2, DefenderEmpireIndex = 1, ViewerRole = "Defender", SiegeState = "Siege", SettlementGuid = 3001UL, TileIndex = 24 });
            var surCmd = Cmd("manage_siege", new() { ["battleGuid"] = bid.ToString(), ["decision"] = "surrender" }, "sur-1");
            var surTick = OkTicket("manage_siege", "OrderBattleSurrender", "sur-1");
            var aSurBadType = BuildView(seat: 1, turn: 41, frame: 550);
            aSurBadType.Military.RetainedBattleResults.Add(BuildRetained(bid, 1, 40, "Defender", "Defeat", "Annihilation"));
            Assert(SimulationOrderToolHandler.TryBoundaryEndRound(1, surCmd, surTick, bSur, aSurBadType) == null,
                "Boundary surrender must require VictoryType=Surrender and reject Annihilation.");

            // 2. Same-turn ClosedSiegeEvidence without BattleLost (Minor/0-Morale) using BattleAftermath Surrender+Defeat.
            var bMinorAb = BuildView(seat: 1, turn: 40, frame: 500);
            bMinorAb.Military.ActiveBattles.Add(BuildBattle(bid, 1, 9, 1, "Siege"));
            bMinorAb.Military.ActiveSieges.Add(new SiegeSummaryDto { SiegeGuid = sid, BattleGuid = bid, BesiegerEmpireIndex = 1, DefenderEmpireIndex = 9, ViewerRole = "Besieger", SiegeState = "Siege", SettlementGuid = 3009UL, TileIndex = 24 });
            bMinorAb.Military.OwnArmies.Add(new ArmyCompleteState { ArmyGuid = 401UL, OwnerEmpireIndex = 1, TileIndex = 23, IsRetreating = false, ViewerBattleSlot = 0 });
            var aMinorAb = BuildView(seat: 1, turn: 40, frame: 505);
            aMinorAb.Military.OwnArmies.Add(new ArmyCompleteState { ArmyGuid = 401UL, OwnerEmpireIndex = 1, TileIndex = 22, IsRetreating = true, ViewerBattleSlot = -1 });
            AddBattleAftermathNotif(aMinorAb, bid, 701, 40, 1, 9, "Attacker", "Defeat", "Surrender");
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, abCmd, abTick, bMinorAb, aMinorAb).Outcome == OrderOutcomeKind.Applied,
                "Minor/0-Morale abandon with BattleAftermath(Surrender,Defeat) + IsRetreating must be Applied.");

            // Negative: IsRetreating=false must still fail even with BattleAftermath(Surrender,Defeat).
            aMinorAb.Military.OwnArmies[0].IsRetreating = false;
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, abCmd, abTick, bMinorAb, aMinorAb).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Abandon must preserve IsRetreating corroboration.");
            aMinorAb.Military.OwnArmies[0].IsRetreating = true;
            PutFieldAndPayload(aMinorAb.EventsAndNotifications.RecentNotifications[0], "VictoryType", "Retreat");
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, abCmd, abTick, bMinorAb, aMinorAb).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "ClosedSiegeEvidence must reject BattleAftermath with VictoryType=Retreat.");

            // Same-turn Minor/0-Morale surrender without BattleLost: requires BattleAftermath(Surrender,Defeat) + settlement loss + CityOwnerChanged.
            var bMinorSur = BuildView(seat: 1, turn: 40, frame: 500);
            bMinorSur.Military.ActiveBattles.Add(BuildBattle(bid, 9, 1, 1, "Siege"));
            bMinorSur.Military.ActiveSieges.Add(new SiegeSummaryDto { SiegeGuid = sid, BattleGuid = bid, BesiegerEmpireIndex = 9, DefenderEmpireIndex = 1, ViewerRole = "Defender", SiegeState = "Siege", SettlementGuid = 3001UL, TileIndex = 24 });
            bMinorSur.Settlements.Add(new SettlementCompleteState { SettlementGuid = 3001UL, TileIndex = 24, Name = "Cap" });
            var aMinorSur = BuildView(seat: 1, turn: 40, frame: 505);
            AddBattleAftermathNotif(aMinorSur, bid, 702, 40, 9, 1, "Defender", "Defeat", "Surrender");
            aMinorSur.EventsAndNotifications.RecentNotifications.Add(new TurnNotificationDto
            {
                NotificationId = 703, Turn = 40, ObservedAtTurn = 40, FirstSeenTurn = 40, IsNewThisTurn = true,
                ViewerEmpireIndex = 1, Category = "CityOwnerChanged", DataType = "CityOwnerChangedNotificationData",
                Fields = new() { ["CityGUID"] = "3001", ["NewEmpireIndex"] = "9", ["TileIndex"] = "24" }
            });
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, surCmd, surTick, bMinorSur, aMinorSur).Outcome == OrderOutcomeKind.Applied,
                "Minor/0-Morale surrender with BattleAftermath(Surrender,Defeat) + CityOwnerChanged + lost settlement must be Applied.");

            // Negative: removing CityOwnerChanged must fail surrender corroboration.
            aMinorSur.EventsAndNotifications.RecentNotifications.RemoveAt(1);
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, surCmd, surTick, bMinorSur, aMinorSur).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Surrender must preserve CityOwnerChanged corroboration.");
        });

        run("R25-4 (B-P1-2): SimulationOrderToolHandler AfterReady boundary check includes manage_siege surrender", () =>
        {
            string handlerSrc = ReadRepo("src/HumankindArena.Orchestrator/Tools/Simulation/SimulationOrderToolHandler.cs");
            Assert(handlerSrc.Contains("is \"abandon\" or \"continue\" or \"surrender\"", StringComparison.Ordinal),
                "SimulationOrderToolHandler.cs AfterReady boundary check must include manage_siege surrender.");

            // Also verify TryBoundaryEndRound confirms manage_siege(decision=surrender) across T40->T41 after ready.
            const ulong bid = 930UL, sid = 931UL;
            var b = BuildView(seat: 1, turn: 40, frame: 500, isReady: true);
            b.Military.ActiveBattles.Add(BuildBattle(bid, 2, 1, 1, "Siege"));
            b.Military.ActiveSieges.Add(new SiegeSummaryDto { SiegeGuid = sid, BattleGuid = bid, BesiegerEmpireIndex = 2, DefenderEmpireIndex = 1, ViewerRole = "Defender", SiegeState = "Siege", SettlementGuid = 3001UL, TileIndex = 24 });
            var a = BuildView(seat: 1, turn: 41, frame: 550);
            a.Military.RetainedBattleResults.Add(BuildRetained(bid, 1, 40, "Defender", "Defeat", "Surrender"));
            var cmd = Cmd("manage_siege", new() { ["battleGuid"] = bid.ToString(), ["decision"] = "surrender" }, "sur-b");
            var res = SimulationOrderToolHandler.TryBoundaryEndRound(1, cmd, OkTicket("manage_siege", "OrderBattleSurrender", "sur-b"), b, a);
            Assert(res is { Outcome: OrderOutcomeKind.Applied }, $"manage_siege(surrender) boundary receipt failed: {res}");
        });

        run("R25-5 (B-P1-3): BattleOrderEvidence in-battle phase-transition OrderBattleMove receipt", () =>
        {
            static EmpireCompleteHumanView MoveBattleView(int frame, string phase, int round, int unitTile)
            {
                var v = BuildView(seat: 1, turn: 40, frame: frame);
                for (int t = 0; t < 4; t++)
                    v.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = t, Column = t, Row = 0, VisibilityState = "LiveVisible" });
                var b = BuildBattle(950UL, 1, 2, 1, phase, round: round);
                b.Report!.Units.Add(new BattleReportUnitDto
                {
                    BattleUnitGuid = 801UL, UnitGuid = 501UL, ArmyGuid = 401UL, EmpireIndex = 1,
                    DefinitionName = "Unit_Scout", BattleUnitState = "Deployed",
                    IsVisibleToViewer = true, IsDead = false, IsUndeployed = false,
                    CanMove = true, CanAttack = true, HealthRatio = 1f,
                    TileIndex = unitTile, Column = unitTile, Row = 0,
                    ViewerTurn = new()
                    {
                        IsDeployedAndIdle = true, IsTurnFinished = false,
                        OwnRoundActions = new EngineFlags { EnumType = "BattleUnitAction", Names = Array.Empty<string>() }
                    }
                });
                v.Military.ActiveBattles.Add(b);
                return v;
            }

            var before = MoveBattleView(500, "ContenderRound", round: 1, unitTile: 0);
            var q = new BattleCellRequest
            {
                Viewer = 1, GameId = "r25-game", LoadId = "r25-load", Turn = 40,
                BattleGuid = 950UL, BattleTurn = 40, Round = 1, Phase = "ContenderRound",
                Unit = 801UL, From = 0, To = 1, Target = "open"
            };
            var cmd = Cmd("battle_tactical", TacticalGuard.Bind(q, TacticalGuard.Move), "mv-phase");
            var ticket = OkTicket("battle_tactical", "OrderBattleMove", "mv-phase");
            ticket.ObservedBattleMove = new ObservedBattleMove
            {
                ActionId = "mv-phase", OrderType = "OrderBattleMove", Selection = q,
                SelectionFrame = 500, ObservedAtFrame = 501, OwnUnitGuid = 501UL, DestinationTile = 1
            };

            // Positive: phase transitioned ContenderRound -> ResultAcknowledge with confirmed ObservedBattleMove.
            var afterPhase = MoveBattleView(505, "ResultAcknowledge", round: 2, unitTile: 1);
            var ok = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, afterPhase);
            Assert(ok.Outcome == OrderOutcomeKind.Applied && ok.Feedback.Contains("Phase=ResultAcknowledge"),
                $"In-battle phase-transition move_unit with ObservedBattleMove must be Applied: {ok}");

            // Negative 1: phase transitioned WITHOUT ObservedBattleMove receipt -> PendingOrUnverified.
            var noReceipt = OkTicket("battle_tactical", "OrderBattleMove", "mv-phase");
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, noReceipt, before, afterPhase).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Phase-transition move_unit without ObservedBattleMove must be rejected.");

            // Negative 2: mismatched DestinationTile in ObservedBattleMove -> PendingOrUnverified.
            ticket.ObservedBattleMove.DestinationTile = 2;
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, afterPhase).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Phase-transition move_unit with wrong DestinationTile must be rejected.");
            ticket.ObservedBattleMove.DestinationTile = 1;

            // Negative 3: SameBattleParticipant fails (role mismatch) -> PendingOrUnverified.
            afterPhase.Military.ActiveBattles[0].ViewerTurn.ViewerRole = "Defender";
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, afterPhase).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Phase-transition move_unit with broken SameBattleParticipant must be rejected.");
        });

        run("R25-6 (B-P1-4): ArmyCursorEvidence instant OrderGoToAndRansack & multi-turn OrderGoToAndMerge", () =>
        {
            static ArmyCompleteState MakeArmy(ulong id, int tile, string state, params ulong[] units) => new()
            {
                ArmyGuid = id, TileIndex = tile, Column = tile, Row = 0, OwnerEmpireIndex = 1,
                State = state, UnitsTotalCount = units.Length, TerritoryIndex = 8,
                OwnCondition = new() { OwnRosterVerified = true, HasGoToAction = false },
                Units = units.Select(u => new UnitCompleteState { UnitGuid = u, DefinitionName = "Scout" }).ToList()
            };
            static EmpireCompleteHumanView CursorView(int frame)
            {
                var v = BuildView(seat: 1, turn: 40, frame: frame);
                for (int i = 0; i < 6; i++)
                    v.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = i, Column = i, Row = 0, VisibilityState = "LiveVisible" });
                v.Military.OwnArmies = new() { MakeArmy(11UL, 0, "Idle", 4UL, 7UL, 9UL), MakeArmy(12UL, 4, "Idle", 13UL) };
                foreach (var cell in v.Map.ExploredHexTiles) cell.TerritoryIndex = 8;
                v.Map.ExploredHexTiles[0].VisibleArmyGuid = 11;
                v.Map.ExploredHexTiles[4].VisibleArmyGuid = 12;
                return v;
            }

            // 1. Instant OrderGoToAndRansack completion.
            var bRk = CursorView(500);
            var rkCmd = SimulationOrderToolHandler.TranslateToBridgeCommand("cur-rk", "army_cursor_order", new()
            {
                ["armyId"] = "11", ["units"] = "4,7,9", ["cursor"] = "Ransack",
                ["x"] = "2", ["y"] = "0", ["penultimate"] = "-1", ["ranged"] = "false", ["acceptConditions"] = "None"
            }, bRk).Cmd!;
            var rkTicket = OkTicket("army_cursor_order", "OrderGoToAndRansack", "cur-rk");
            rkTicket.PathResultStatus = "Success";

            var aRk = CursorView(501);
            aRk.Military.OwnArmies[0].TileIndex = 2;
            aRk.Military.OwnArmies[0].Column = 2;
            aRk.Military.OwnArmies[0].State = "Idle";
            var doneRow = new ActiveRansackDto
            {
                ArmyGuid = 11UL, ArmyEmpireIndex = 1, TileIndex = 2, Column = 2, Row = 0,
                TurnCompleted = 40, InitialDuration = 1, TargetEmpireIndex = -1, TargetType = "District"
            };
            aRk.Military.CompletedRansacks.Add(doneRow);
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, rkCmd, rkTicket, bRk, aRk).Outcome == OrderOutcomeKind.Applied,
                "Instant OrderGoToAndRansack with new CompletedRansacks + Idle must be Applied.");

            // Negative: stale CompletedRansacks already in before -> PendingOrUnverified.
            bRk.Military.CompletedRansacks.Add(doneRow);
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, rkCmd, rkTicket, bRk, aRk).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Stale CompletedRansacks already present in before must be rejected.");
            bRk.Military.CompletedRansacks.Clear();

            // Negative: army still Ransacking or still in ActiveRansacks -> PendingOrUnverified.
            aRk.Military.OwnArmies[0].State = "Ransacking";
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, rkCmd, rkTicket, bRk, aRk).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Instant ransack requires army.State == Idle.");
            aRk.Military.OwnArmies[0].State = "Idle";
            aRk.Military.ActiveRansacks.Add(new ActiveRansackDto { ArmyGuid = 11UL, ArmyEmpireIndex = 1, TileIndex = 5 });
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, rkCmd, rkTicket, bRk, aRk).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Instant ransack must reject if source still has an active ransack.");

            // 2. Multi-turn full-roster OrderGoToAndMerge.
            var bFull = CursorView(500);
            var fullCmd = SimulationOrderToolHandler.TranslateToBridgeCommand("cur-mf", "army_cursor_order", new()
            {
                ["armyId"] = "11", ["units"] = "4,7,9", ["cursor"] = "Transfer", ["targetArmyId"] = "12",
                ["x"] = "4", ["y"] = "0", ["penultimate"] = "-1", ["ranged"] = "false", ["acceptConditions"] = "None"
            }, bFull).Cmd!;
            var mgTicket = OkTicket("army_cursor_order", "OrderGoToAndMerge", "cur-mf");
            mgTicket.PathResultStatus = "Success";

            var aFull = CursorView(501);
            aFull.Military.OwnArmies[0].TileIndex = 1;
            aFull.Military.OwnArmies[0].Column = 1;
            aFull.Military.OwnArmies[0].GoToDestinationTileIndex = 4;
            aFull.Map.ExploredHexTiles[0].VisibleArmyGuid = 0;
            aFull.Map.ExploredHexTiles[1].VisibleArmyGuid = 11;
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, fullCmd, mgTicket, bFull, aFull).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "A stored merge destination without an active GoTo action must not count as progress.");
            aFull.Military.OwnArmies[0].OwnCondition.HasGoToAction = true;
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, fullCmd, mgTicket, bFull, aFull).Outcome == OrderOutcomeKind.Applied,
                "Multi-turn full-roster OrderGoToAndMerge with GoToDestinationTileIndex==tile must be Applied.");

            aFull.Military.OwnArmies[0].GoToDestinationTileIndex = 3;
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, fullCmd, mgTicket, bFull, aFull).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Full-roster merge with wrong GoToDestinationTileIndex must be rejected.");

            // 3. Multi-turn partial-roster OrderGoToAndMerge.
            var bPart = CursorView(500);
            var partCmd = SimulationOrderToolHandler.TranslateToBridgeCommand("cur-mp", "army_cursor_order", new()
            {
                ["armyId"] = "11", ["units"] = "7,4", ["cursor"] = "Transfer", ["targetArmyId"] = "12",
                ["x"] = "4", ["y"] = "0", ["penultimate"] = "-1", ["ranged"] = "false", ["acceptConditions"] = "None"
            }, bPart).Cmd!;
            var mpTicket = OkTicket("army_cursor_order", "OrderGoToAndMerge", "cur-mp");
            mpTicket.PathResultStatus = "Success";

            var aPart = CursorView(501);
            var sep = MakeArmy(99UL, 2, "Idle", 4UL, 7UL);
            sep.GoToDestinationTileIndex = 4;
            sep.OwnCondition.HasGoToAction = true;
            aPart.Map.ExploredHexTiles[2].VisibleArmyGuid = 99;
            aPart.Military.OwnArmies = new() { MakeArmy(11UL, 0, "Idle", 9UL), MakeArmy(12UL, 4, "Idle", 13UL), sep };
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, partCmd, mpTicket, bPart, aPart).Outcome == OrderOutcomeKind.Applied,
                "Multi-turn partial-roster OrderGoToAndMerge with new separate army marching to tile must be Applied.");

            sep.GoToDestinationTileIndex = -1;
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, partCmd, mpTicket, bPart, aPart).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Partial-roster merge without GoToDestinationTileIndex==tile must be rejected.");
        });

        run("R25-7 (B-P2-1): EngagementEvidence multi-turn goto_and_create_battle against foreign Districts/MainBorough", () =>
        {
            static EmpireCompleteHumanView EngageView(int frame, string? distName, string vis, int goTo)
            {
                var v = BuildView(seat: 1, turn: 40, frame: frame);
                v.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = 1, Column = 1, Row = 0, VisibilityState = "LiveVisible" });
                v.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = 5, Column = 5, Row = 0, VisibilityState = vis, DistrictName = distName ?? "" });
                v.Military.OwnArmies.Add(new ArmyCompleteState
                {
                    ArmyGuid = 11UL, OwnerEmpireIndex = 1, TileIndex = 1, Column = 1, Row = 0,
                    GoToDestinationTileIndex = goTo, UnitsTotalCount = 1,
                    Units = new() { new UnitCompleteState { UnitGuid = 101UL, MovementRatio = 0.25f } }
                });
                return v;
            }

            var cmd = Cmd("goto_and_create_battle", new()
            {
                ["attackerArmyGuid"] = "11", ["targetGuid"] = "8888", ["tileIndex"] = "5", ["maxTurns"] = "3"
            }, "eng-1");
            foreach (string kind in new[] { "District", "MainBorough" })
            {
                var before = EngageView(500, "Extension_Base_Food", "LiveVisible", -1);
                var after = EngageView(501, "Extension_Base_Food", "LiveVisible", 5);
                var tick = OkTicket("goto_and_create_battle", "OrderGoToAndCreateBattle", "eng-1");
                tick.SubmittedTargetKind = kind;
                tick.SubmittedTargetTile = 5;
                var res = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, tick, before, after);
                Assert(res.Outcome == OrderOutcomeKind.Applied && res.Feedback.Contains("Approach queued"),
                    $"Multi-turn goto_and_create_battle against {kind} should confirm queued approach: {res}");
            }

            // Negative checks: empty DistrictName, fogged tile, wrong SubmittedTargetKind, already queued before order.
            var tickBad = OkTicket("goto_and_create_battle", "OrderGoToAndCreateBattle", "eng-1");
            tickBad.SubmittedTargetKind = "District";
            tickBad.SubmittedTargetTile = 5;
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, tickBad,
                EngageView(500, "", "LiveVisible", -1), EngageView(501, "", "LiveVisible", 5)).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Empty DistrictName tile must be rejected.");
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, tickBad,
                EngageView(500, "Extension_Base_Food", "ExploredFogged", -1), EngageView(501, "Extension_Base_Food", "ExploredFogged", 5)).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Fogged tile must be rejected.");
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, tickBad,
                EngageView(500, "Extension_Base_Food", "LiveVisible", 5), EngageView(501, "Extension_Base_Food", "LiveVisible", 5)).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Pre-existing GoTo to the same tile must be rejected.");
            tickBad.SubmittedTargetKind = "Army";
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, tickBad,
                EngageView(500, "Extension_Base_Food", "LiveVisible", -1), EngageView(501, "Extension_Base_Food", "LiveVisible", 5)).Outcome == OrderOutcomeKind.PendingOrUnverified,
                "Non-District/MainBorough kind with foe==null must be rejected.");
        });

        run("R25-8 (C-P0-5): WebDashboard research.html strict CSP & app.js XSS escaping", () =>
        {
            string html = ReadRepo("src/HumankindArena.WebDashboard/wwwroot/research.html");
            var cspMatch = Regex.Match(html, "<meta\\s+http-equiv=\"Content-Security-Policy\"\\s+content=\"([^\"]+)\"", RegexOptions.IgnoreCase);
            Assert(cspMatch.Success, "research.html must include a Content-Security-Policy meta tag.");
            string csp = cspMatch.Groups[1].Value;
            Assert(csp.Contains("default-src 'self'", StringComparison.Ordinal) &&
                   csp.Contains("script-src 'self'", StringComparison.Ordinal) &&
                   csp.Contains("connect-src 'self'", StringComparison.Ordinal) &&
                   csp.Contains("object-src 'none'", StringComparison.Ordinal),
                $"research.html CSP missing required strict directives: {csp}");
            var scriptSrc = Regex.Match(csp, "script-src\\s+([^;]+)", RegexOptions.IgnoreCase).Groups[1].Value;
            Assert(!scriptSrc.Contains("unsafe-inline", StringComparison.OrdinalIgnoreCase) &&
                   !scriptSrc.Contains("unsafe-eval", StringComparison.OrdinalIgnoreCase),
                $"script-src must not permit unsafe-inline or unsafe-eval: {scriptSrc}");

            string js = ReadRepo("src/HumankindArena.WebDashboard/wwwroot/app.js");
            Assert(!Regex.IsMatch(js, "onclick\\s*=\\s*\"", RegexOptions.IgnoreCase),
                "app.js must not emit inline onclick= attributes blocked by strict script-src 'self'.");
            Assert(js.Contains("data-hk-fly", StringComparison.Ordinal) && js.Contains("data-hk-jump", StringComparison.Ordinal),
                "app.js must wire delegated data-hk-fly / data-hk-jump click handlers.");
            Assert(!js.Contains("${st.short}", StringComparison.Ordinal) &&
                   !js.Contains("${m.label}", StringComparison.Ordinal) &&
                   !js.Contains("${m ? m.label :", StringComparison.Ordinal) &&
                   !js.Contains("${inModal ? st.short + ' · ' : ''}${m.label}", StringComparison.Ordinal) &&
                   !js.Contains("${empStyle(army.empireIndex).short}", StringComparison.Ordinal) &&
                   js.Contains("${esc(empStyle(army.empireIndex).short)}", StringComparison.Ordinal),
                "All 8 unescaped st.short / m.label innerHTML sinks in app.js must be wrapped in esc(...).");
            Assert(js.Contains(".replace(/'/g, '&#39;')", StringComparison.Ordinal),
                "app.js esc() must also escape single quotes.");
        });

        run("R25-9 (C-P1-4): OverlayHud observer-safe polling, loopback validation, SubPhaseIndex, E-1 guard, no stale path", () =>
        {
            string progSrc = ReadRepo("src/HumankindArena.OverlayHud/Program.cs");
            Assert(!progSrc.Contains(@"X:\legacy\arena\runs", StringComparison.OrdinalIgnoreCase),
                "OverlayHud Program.cs must not hardcode stale X:\\legacy\\arena\\runs path.");

            var asm = LoadOverlayHudAssembly();
            var trackerType = asm.GetType("HumankindArena.OverlayHud.LiveArenaStateTracker")!;
            var inspectorType = asm.GetType("HumankindArena.OverlayHud.EmpireInspectorService")!;
            var snapType = asm.GetType("HumankindArena.OverlayHud.OverlaySnapshot")!;
            var programType = asm.GetType("HumankindArena.OverlayHud.Program")!;

            // 1. Loopback-only validation (positive & negative).
            var validateUrl = trackerType.GetMethod("ValidateLoopbackBridgeUrl", BindingFlags.NonPublic | BindingFlags.Static)!;
            Assert((string)validateUrl.Invoke(null, new object[] { "http://127.0.0.1:18765/" })! == "http://127.0.0.1:18765", "127.0.0.1 must pass.");
            Assert((string)validateUrl.Invoke(null, new object[] { "http://localhost:18765" })! == "http://localhost:18765", "localhost must pass.");
            Assert((string)validateUrl.Invoke(null, new object[] { "http://[::1]:18765" })! == "http://[::1]:18765", "[::1] must pass.");
            foreach (string badUrl in new[] { "", "http://192.168.1.10:18765", "https://example.com", "http://127.0.0.1.evil.test:18765", "http://user:pass@127.0.0.1:18765", "ftp://127.0.0.1:18765" })
            {
                bool threw = false;
                try { validateUrl.Invoke(null, new object[] { badUrl }); }
                catch (TargetInvocationException tie) when (tie.InnerException is ArgumentException) { threw = true; }
                Assert(threw, $"Non-loopback or malformed bridge URL must be rejected: '{badUrl}'.");
            }

            // 2. HttpClientHandler flags: UseProxy=false, AllowAutoRedirect=false.
            var createHandler = trackerType.GetMethod("CreateObserverHttpHandler", BindingFlags.NonPublic | BindingFlags.Static)!;
            using (var h = (HttpClientHandler)createHandler.Invoke(null, null)!)
            {
                Assert(!h.UseProxy && !h.AllowAutoRedirect, "Observer HttpClientHandler must disable proxy and auto-redirect.");
            }

            // 3. BuildObserverPollUrl cleanly merges fresh=false&cacheOnly=true.
            var buildUrl = trackerType.GetMethod("BuildObserverPollUrl", BindingFlags.NonPublic | BindingFlags.Static)!;
            string u1 = (string)buildUrl.Invoke(null, new object[] { "http://127.0.0.1:18765", "/api/v1/health" })!;
            string u2 = (string)buildUrl.Invoke(null, new object[] { "http://127.0.0.1:18765", "/api/v1/empires/1/human-view?includeHexes=false" })!;
            string u3 = (string)buildUrl.Invoke(null, new object[] { "http://127.0.0.1:18765", "/api/v1/game/overview?fresh=true&cacheOnly=false" })!;
            Assert(u1 == "http://127.0.0.1:18765/api/v1/health?fresh=false&cacheOnly=true" &&
                   u2 == "http://127.0.0.1:18765/api/v1/empires/1/human-view?includeHexes=false&fresh=false&cacheOnly=true" &&
                   u3 == "http://127.0.0.1:18765/api/v1/game/overview?fresh=false&cacheOnly=true",
                $"BuildObserverPollUrl mismatch: {u1} | {u2} | {u3}");

            // 4. End-to-end scripted PollOnceAsync & EmpireInspectorService.LoadBundleAsync assert cacheOnly + X-Arena-Observer: 1.
            var seenRequests = new List<(string Uri, string? ObserverHeader)>();
            var handler = new ScriptedHttpHandler((req, _) =>
            {
                string? obs = req.Headers.TryGetValues("X-Arena-Observer", out var vals) ? string.Join(",", vals) : null;
                seenRequests.Add((req.RequestUri!.ToString(), obs));
                string path = req.RequestUri.AbsolutePath;
                if (path.EndsWith("/health", StringComparison.Ordinal))
                    return Task.FromResult(JsonResponse(new BridgeHealthDto { IsInGame = true, Turn = 12 }));
                if (path.EndsWith("/overview", StringComparison.Ordinal))
                    return Task.FromResult(JsonResponse(new GameOverviewDto { IsInGame = true, Turn = 12, NumberOfMajorEmpires = 2 }));
                return Task.FromResult(JsonResponse(BuildView(seat: 1, turn: 12, frame: 55)));
            });
            var internalCtor = trackerType.GetConstructor(BindingFlags.NonPublic | BindingFlags.Instance, null,
                new[] { typeof(string), typeof(string), typeof(HttpMessageHandler), typeof(bool) }, null)!;
            using var tracker = (IDisposable)internalCtor.Invoke(new object?[] { "http://127.0.0.1:18765", Path.Combine(Path.GetTempPath(), "r25_no_runs"), handler, false });
            var pollOnce = trackerType.GetMethod("PollOnceAsync", BindingFlags.NonPublic | BindingFlags.Instance)!;
            ((Task)pollOnce.Invoke(tracker, new object[] { CancellationToken.None })!).GetAwaiter().GetResult();

            var inspector = Activator.CreateInstance(inspectorType, tracker)!;
            var loadBundle = inspectorType.GetMethod("LoadBundleAsync", BindingFlags.Public | BindingFlags.Instance)!;
            ((Task)loadBundle.Invoke(inspector, new object[] { 1, 12, true })!).GetAwaiter().GetResult();

            Assert(seenRequests.Count == 3 && seenRequests.All(r =>
                       r.Uri.Contains("fresh=false", StringComparison.Ordinal) &&
                       r.Uri.Contains("cacheOnly=true", StringComparison.Ordinal) &&
                       r.ObserverHeader == "1"),
                $"All OverlayHud bridge requests must carry fresh=false&cacheOnly=true and X-Arena-Observer: 1. Observed: {string.Join(" | ", seenRequests)}");

            // 5. GetSubPhaseProp reads SubPhaseIndex first, falling back to SubPhase ONLY when absent.
            var getSubPhase = trackerType.GetMethod("GetSubPhaseProp", BindingFlags.NonPublic | BindingFlags.Static)!;
            int ReadSubPhase(string json)
            {
                using var doc = JsonDocument.Parse(json);
                return (int)getSubPhase.Invoke(null, new object[] { doc.RootElement })!;
            }
            Assert(ReadSubPhase("{\"SubPhaseIndex\":3,\"SubPhase\":99}") == 3, "SubPhaseIndex must take priority over legacy SubPhase.");
            Assert(ReadSubPhase("{\"SubPhaseIndex\":0,\"SubPhase\":7}") == 0, "Explicit SubPhaseIndex=0 must not fall back to SubPhase.");
            Assert(ReadSubPhase("{\"SubPhaseIndex\":null,\"SubPhase\":7}") == 0, "Present null SubPhaseIndex must not fall back to SubPhase.");
            Assert(ReadSubPhase("{\"SubPhase\":4}") == 4, "Absent SubPhaseIndex must fall back to legacy SubPhase.");
            Assert(ReadSubPhase("{}") == 0, "Missing both fields must default to 0.");

            // 6. EmpireInspectorService.BuildEmpireStateText guards negative Attacker/Defender empire indices.
            var negBattleView = BuildView(seat: 1, turn: 12, frame: 55);
            negBattleView.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 777UL, BattleType = "Field", BattleState = "Confirmation",
                AttackerEmpireIndex = -1, DefenderEmpireIndex = -1, CurrentRound = 0, MaximumRoundCount = 3
            });
            negBattleView.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 778UL, BattleType = "Siege", BattleState = "Siege",
                AttackerEmpireIndex = 1, DefenderEmpireIndex = -1, CurrentRound = 1, MaximumRoundCount = 3
            });
            var buildStateText = inspectorType.GetMethod("BuildEmpireStateText", BindingFlags.NonPublic | BindingFlags.Static)!;
            string rendered = (string)buildStateText.Invoke(null, new object?[] { 1, 12, negBattleView, Activator.CreateInstance(snapType)! })!;
            Assert(!rendered.Contains("E-1", StringComparison.Ordinal) &&
                   rendered.Contains("Attacker ? vs. defender ?", StringComparison.Ordinal) &&
                   rendered.Contains("Attacker E1 vs. defender ?", StringComparison.Ordinal),
                $"Negative empire indices must never render as E-1: {rendered}");

            // 7. ResolveRunsDirectory uses relative/configurable default (never hardcoded stale path).
            var resolveRuns = programType.GetMethod("ResolveRunsDirectory", BindingFlags.NonPublic | BindingFlags.Static)!;
            string? priorEnv = Environment.GetEnvironmentVariable("HK_ARENA_RUNS_DIR");
            try
            {
                Environment.SetEnvironmentVariable("HK_ARENA_RUNS_DIR", null);
                string defDir = (string)resolveRuns.Invoke(null, new object?[] { null })!;
                Assert(!defDir.Equals(@"X:\legacy\arena\runs", StringComparison.OrdinalIgnoreCase) &&
                       defDir.EndsWith(Path.DirectorySeparatorChar + "runs", StringComparison.OrdinalIgnoreCase),
                    $"Default runs directory should be cwd-relative ./runs, got: {defDir}");
            }
            finally
            {
                Environment.SetEnvironmentVariable("HK_ARENA_RUNS_DIR", priorEnv);
            }
        });
    }
}
