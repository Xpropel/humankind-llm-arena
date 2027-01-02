using System.Globalization;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

internal static partial class Round19WarBattleLifecycle20Tests
{
    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) && Directory.Exists(Path.Combine(dir.FullName, "src")))
                return dir.FullName;
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln root.");
    }

    private static string StripCSharpComments(string source) => Regex.Replace(
        source,
        @"(@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*')|(/\*[\s\S]*?\*/|//[^\r\n]*)",
        m => m.Groups[1].Success ? m.Groups[1].Value : string.Empty);

    private static EmpireCompleteHumanView BuildLifecycleBattleView(
        int seat = 1, int turn = 40, int frame = 500, string phase = "ContenderRound",
        int round = 1, bool isReady = false, bool isSiege = false, bool isSortie = false, bool includeWall = false)
    {
        int foe = (seat + 1) % 4;
        int att = seat, def = foe;
        var v = new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                EmpireIndex = seat, EmpireName = "R19Empire", IsAlive = true, IsReady = isReady,
                GameId = "r19-game", LoadId = "r19-load", BridgeVersion = ArenaRelease.Current,
                Turn = turn, SandboxFrame = frame, WorldWidth = 12, WorldHeight = 10, NumberOfMajorEmpires = 4
            }
        };
        v.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = seat, IsSelf = true });
        v.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = foe });
        v.Map.HexTilesIncluded = true;
        v.Map.TotalWorldTiles = 120;
        var visTiles = new[] { 0, 1, 2, 3, 4, 5 };
        foreach (int t in visTiles)
            v.Map.ExploredHexTiles.Add(new HexTileCompleteState
            {
                TileIndex = t, Column = t % 12, Row = t / 12, TerrainType = "Plain",
                VisibilityState = "LiveVisible", BattleUnitIndex = -1, BorderDistance = -1,
                TerritoryIndex = t == 4 ? 7 : -1, DistrictName = t == 4 && includeWall ? "CityWall" : null
            });
        if (includeWall) v.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 7, OwnerEmpireIndex = foe });
        v.Map.ExploredTileCount = v.Map.ExploredHexTiles.Count;
        v.Map.VisibleTileCount = visTiles.Length;
        v.EventsAndNotifications.NotificationCount = 0;
        v.EventsAndNotifications.UnreadableNotificationCount = 0;
        v.EventsAndNotifications.NotificationsTruncated = false;

        var battle = new BattleCompleteState
        {
            BattleGuid = 900UL, BattleType = isSiege || isSortie ? "Siege" : "Normal",
            BattleState = phase, IsFinished = false, IsAmbush = false, CurrentRound = round, MaximumRoundCount = 3,
            AttackerEmpireIndex = att, DefenderEmpireIndex = def,
            EmpirePlayingIndex = phase == "ContenderRound" ? seat : -1,
            AttackerConfirmationReady = att == seat ? (phase == "Confirmation" ? false : (bool?)true) : null,
            DefenderConfirmationReady = def == seat ? (phase == "Confirmation" ? false : (bool?)true) : null,
            ViewerBattleSlot = 0,
            ViewerTurn = new BattleViewerTurnDto
            {
                EmpireIndex = seat, PlayerControlEnabled = true, RequireManualBattles = true, BattleState = phase,
                ViewerRole = att == seat ? "Attacker" : "Defender",
                OwnGroupRole = isSortie ? "Defender" : (att == seat ? "Attacker" : "Defender"),
                OwnContenderVerified = true, ForceAIControl = false,
                OwnConfirmationReady = phase == "Confirmation" ? false : (bool?)true,
                CanConfirmNow = phase == "Confirmation" ? true : (bool?)false,
                DeploymentReady = phase == "Deployment" ? false : (bool?)true,
                CanRetreatNow = phase is "Confirmation" or "Deployment" or "ContenderRound",
                OwnRetreatInProgress = false, CurrentTurn = 0,
                VisibleArenaTiles = visTiles.ToList(), ViewerDeploymentTiles = new List<int> { 0, 1, 2 }
            },
            BattleUnits = new List<BattleUnitDto>
            {
                new() { EmpireIndex = seat, TileIndex = 0, Column = 0, Row = 0, IsVisibleToViewer = true, State = "Deployed", OwnBattleUnitGuid = 801UL },
                new() { EmpireIndex = foe, TileIndex = 2, Column = 2, Row = 0, IsVisibleToViewer = true, State = "Deployed" }
            },
            Report = new BattleReportDto
            {
                Available = true, RoundCount = round, SimulationBattleState = phase,
                AttackerEmpireIndex = att, DefenderEmpireIndex = def, OwnEndRoundCount = 0,
                Units = new List<BattleReportUnitDto>
                {
                    new()
                    {
                        EmpireIndex = seat, UnitGuid = 501UL, ArmyGuid = 701UL, BattleUnitGuid = 801UL,
                        TileIndex = 0, Column = 0, Row = 0, BattleUnitState = "Deployed", IsVisibleToViewer = true,
                        CanMove = true, CanAttack = true, HealthRatio = 0.5f, DefinitionName = "Unit_Swordsman",
                        ViewerTurn = new()
                        {
                            IsDeployedAndIdle = true, IsTurnFinished = false, AttackCount = 0, MoveAttackCount = 0,
                            OwnRoundActions = new EngineFlags { EnumType = "BattleUnitAction", Names = Array.Empty<string>() }
                        }
                    },
                    new()
                    {
                        EmpireIndex = foe, TileIndex = 2, Column = 2, Row = 0, BattleUnitState = "Deployed",
                        IsVisibleToViewer = true, HealthRatio = 0.8f, DefinitionName = "Unit_Spearman"
                    }
                }
            }
        };
        if (includeWall)
            battle.ViewerTurn.VisibleFortifications.Add(new VisibleFortification { EmpireIndex = foe, TileIndex = 4, HealthRatio = 0.6f, VisibleGroupRole = "Defender" });
        v.Military.ActiveBattles.Add(battle);

        if (isSiege || isSortie)
            v.Military.ActiveSieges.Add(new SiegeSummaryDto
            {
                SiegeGuid = 9001UL, BattleGuid = 900UL, SettlementGuid = 3001UL, SettlementName = "BesiegedCity",
                BesiegerEmpireIndex = isSortie ? foe : seat, DefenderEmpireIndex = isSortie ? seat : foe,
                ViewerRole = isSortie ? BattlePhase.ViewerRoleDefender : BattlePhase.ViewerRoleBesieger,
                SiegeState = isSortie ? "Sortie" : "Siege", TileIndex = 4, Column = 4, Row = 0,
                IsVisibleToViewer = true, CanLaunchAssault = !isSortie, CanLaunchSortie = false
            });
        return v;
    }

    private static void PutFieldAndPayload(TurnNotificationDto n, string key, object value)
    {
        n.Payload[key] = value;
        n.Fields[key] = Convert.ToString(value, CultureInfo.InvariantCulture)!;
    }

    private static TurnNotificationDto AddAftermath(
        EmpireCompleteHumanView view, ulong battleGuid, int notifId, int firstSeenTurn,
        string ownRole, string result, string victoryType, bool wasSiege = false,
        string status = "None", string flags = "None")
    {
        int me = view.Meta.EmpireIndex, foe = (me + 1) % 4;
        var n = new TurnNotificationDto
        {
            Category = "BattleAftermath", DataType = "BattleAftermathNotificationData",
            ViewerEmpireIndex = me, NotificationId = notifId, Turn = firstSeenTurn,
            ObservedAtTurn = view.Meta.Turn, FirstSeenTurn = firstSeenTurn,
            IsNewThisTurn = firstSeenTurn == view.Meta.Turn, Status = status, Flags = flags,
            PayloadComplete = true, Summary = "Battle aftermath"
        };
        PutFieldAndPayload(n, "BattleGUID", battleGuid);
        PutFieldAndPayload(n, "AttackerEmpireIndex", ownRole == "Attacker" ? me : foe);
        PutFieldAndPayload(n, "DefenderEmpireIndex", ownRole == "Defender" ? me : foe);
        PutFieldAndPayload(n, "OwnGroupRole", ownRole);
        PutFieldAndPayload(n, ownRole + "Result", result);
        PutFieldAndPayload(n, ownRole + "Units", 2);
        PutFieldAndPayload(n, ownRole + "DeadUnits", result == "Defeat" ? 2 : 0);
        PutFieldAndPayload(n, "VictoryType", victoryType);
        PutFieldAndPayload(n, "NumberOfRounds", 1);
        PutFieldAndPayload(n, "WasSiege", wasSiege);
        PutFieldAndPayload(n, "WasAmbush", false);
        view.EventsAndNotifications.RecentNotifications.Add(n);
        view.EventsAndNotifications.NotificationCount = view.EventsAndNotifications.RecentNotifications.Count;
        return n;
    }

    private static RetainedBattleResult BuildRetainedResult(
        EmpireCompleteHumanView before, ulong battleGuid, int notifId, string ownRole,
        string groupResult, string victoryType, bool wasSiege = false, int rounds = 1) => new()
    {
        GameId = before.Meta.GameId, LoadId = before.Meta.LoadId, ViewerEmpireIndex = before.Meta.EmpireIndex,
        NotificationId = notifId, ObservedAtTurn = before.Meta.Turn, ObservedAtFrame = before.Meta.SandboxFrame + 5,
        BattleGuid = battleGuid, OwnGroupRole = ownRole, GroupResult = groupResult, VictoryType = victoryType,
        NumberOfRounds = rounds, WasSiege = wasSiege, WasAmbush = false, NumberOfOwnUnits = 1
    };

    internal static void Run(Action<string, Action> run)
    {
        run("R19-1 (P0-1): BattlePinRetention rules, 1-turn carryover max, BattlePin.Active, and 1 bounded post-resolution pin round", () =>
        {
            // (a) Pure retention decision truth table
            Assert(BattlePin.ShouldRetainNotification(50, BattlePin.StatusNone, 0, 50, false, false),
                "Post-OrderEmpireReady notification (id >= watermark) must be retained.");
            Assert(BattlePin.ShouldRetainNotification(51, 1, 0, 50, false, false),
                "Post-OrderEmpireReady Read notification must still be retained (vanilla human parity).");
            Assert(!BattlePin.ShouldRetainNotification(49, BattlePin.StatusNone, 0, 50, false, false),
                "Pre-ready non-battle notification must NOT be retained.");
            Assert(BattlePin.ShouldRetainNotification(10, BattlePin.StatusNone, 0, 50, true, false),
                "Pre-ready unacknowledged own BattleAftermath (Status=None) must be retained across turn barrier.");
            Assert(BattlePin.ShouldRetainNotification(10, BattlePin.StatusNone, 0, null, true, false),
                "Unacknowledged own BattleAftermath must be retained even when watermark is absent.");
            Assert(BattlePin.ShouldRetainNotification(10, BattlePin.StatusRead, 0, 50, true, false),
                "Pre-ready Read aftermath must also be retained until Dismissed (Seat-0 hover symmetry).");
            Assert(BattlePin.ShouldRetainNotification(11, BattlePin.StatusNone, 0, 50, false, true),
                "BattleWon/BattleLost matching an unacknowledged aftermath must be retained.");

            // Negative & strict 1-turn carryover guards
            Assert(!BattlePin.ShouldRetainNotification(55, BattlePin.StatusDismissed, 0, 50, true, true), "Dismissed must never retain.");
            Assert(!BattlePin.ShouldRetainNotification(55, BattlePin.StatusNone, BattlePin.FlagObsolete, 50, true, true), "Obsolete must never retain.");
            Assert(!BattlePin.ShouldRetainNotification(55, BattlePin.StatusNone, BattlePin.FlagUsedToBeDeletionLocked, 50, true, true), "UsedToBeDeletionLocked (16) must enforce strict 1-turn carryover max.");
            Assert(!BattlePin.ShouldRetainNotification(55, BattlePin.StatusNone, BattlePin.FlagDeletionLock, 50, true, true), "Already DeletionLocked (8) is a no-op.");
            Assert(!BattlePin.ShouldRetainNotification(-1, BattlePin.StatusNone, 0, 0, true, true), "Negative notificationId must be rejected.");

            // (b) BattlePin.Active + ShouldOfferPostResolutionBattlePinRound (1 bounded round only)
            var v = BuildLifecycleBattleView(seat: 1, turn: 40, frame: 500);
            v.Military.ActiveBattles.Clear();
            var pinNotice = AddAftermath(v, 900UL, 77, 40, "Attacker", "Victory", "Elimination");
            v.Military.ReportAcknowledgements.Add(new PendingReportAck
            {
                ReportId = "battle-pin-900", Action = BattlePin.Action, Viewer = 1, Turn = 40,
                Phase = "None", ResultBattleGuid = 900UL, OwnParticipationVerified = true
            });
            var active = BattlePin.Active(v);
            Assert(active.Count == 1 && active[0].NotificationId == 77, $"Expected 1 active battle pin #77, got {active.Count}.");

            Assert(EmpireTurnToolSession.ShouldOfferPostResolutionBattlePinRound(v, new HashSet<int>(), false, false),
                "New battle pin after wake-up resolution must grant 1 post-resolution round.");
            Assert(!EmpireTurnToolSession.ShouldOfferPostResolutionBattlePinRound(v, new HashSet<int>(), true, false),
                "Already-offered flag must cap post-resolution pin offers to 1 round.");
            Assert(!EmpireTurnToolSession.ShouldOfferPostResolutionBattlePinRound(v, new HashSet<int> { 77 }, false, false),
                "Pre-existing pin must NOT trigger an extra post-resolution round.");
            Assert(!EmpireTurnToolSession.ShouldOfferPostResolutionBattlePinRound(v, new HashSet<int>(), false, true),
                "ClosingReview sessions must NOT open a battle-pin round.");
            pinNotice.Status = "Dismissed";
            Assert(BattlePin.Active(v).Count == 0, "Dismissed pin must not appear in BattlePin.Active.");

            // (c) Bridge source checks: never patch generic Notify<T>, Priority.High before OwnBattleResultHistory, Reset wired
            string root = FindRepoRoot();
            string retentionCode = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "BattlePinRetention.cs")));
            Assert(!retentionCode.Contains("Notify<", StringComparison.Ordinal) && !retentionCode.Contains("\"Notify\"", StringComparison.Ordinal) &&
                   retentionCode.Contains("ProcessOrderEmpireReady", StringComparison.Ordinal) &&
                   retentionCode.Contains("TurnEnd_ClearNotifications", StringComparison.Ordinal) &&
                   retentionCode.Contains("[HarmonyPriority(Priority.High)]", StringComparison.Ordinal) &&
                   retentionCode.Contains("LlmTurnBarrierController.IsLlmControlled(", StringComparison.Ordinal),
                "BattlePinRetention.cs must patch ProcessOrderEmpireReady & Priority.High TurnEnd_ClearNotifications without Notify<T>.");
            string barrierCode = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "LlmTurnBarrierController.cs")));
            Assert(barrierCode.Contains("BattlePinRetention.Reset();", StringComparison.Ordinal),
                "LlmTurnBarrierController.CloseScenario must reset BattlePinRetention.");
        });

        run("R19-2 (P0-2): LiveActionable 5 phases, decoupled regular vs tactical wave budgets, 1 bounded no-progress retry, and 1000ms TurnFinish polling", () =>
        {
            // (a) ManualBattleWindow.LiveActionable covers all 5 actionable phases and rejects inactive/finished/AI/passive states
            Assert(ManualBattleWindow.LiveActionable(1, 900UL, BattlePhase.StateConfirmation, false, 1, false, false, null, false, null, true) &&
                   !ManualBattleWindow.LiveActionable(1, 900UL, BattlePhase.StateConfirmation, false, 1, false, true, null, false, null, true) &&
                   ManualBattleWindow.LiveActionable(1, 900UL, BattlePhase.StateDeployment, false, 1, false, null, false, false, null, true) &&
                   !ManualBattleWindow.LiveActionable(1, 900UL, BattlePhase.StateDeployment, false, 1, false, null, true, false, null, true) &&
                   ManualBattleWindow.LiveActionable(1, 900UL, BattlePhase.StateContenderRound, false, 1, false, null, null, true, null, true) &&
                   !ManualBattleWindow.LiveActionable(1, 900UL, BattlePhase.StateContenderRound, false, 1, false, null, null, false, null, true) &&
                   ManualBattleWindow.LiveActionable(1, 900UL, BattlePhase.StateResult, false, 1, false, null, null, false, false, true) &&
                   ManualBattleWindow.LiveActionable(1, 900UL, BattlePhase.StateResultAcknowledge, false, 1, false, null, null, false, false, true) &&
                   !ManualBattleWindow.LiveActionable(1, 900UL, BattlePhase.StateResultAcknowledge, false, 1, false, null, null, false, true, true),
                "LiveActionable must hold exactly the 5 actionable phases and release once acted.");
            Assert(!ManualBattleWindow.LiveActionable(1, 900UL, BattlePhase.StateContenderRound, true, 1, false, null, null, true, null, true) &&
                   !ManualBattleWindow.LiveActionable(1, 900UL, BattlePhase.StateContenderRound, false, 1, true, null, null, true, null, true) &&
                   !ManualBattleWindow.LiveActionable(1, 900UL, BattlePhase.StateContenderRound, false, 2, false, null, null, true, null, true) &&
                   !ManualBattleWindow.LiveActionable(1, 900UL, BattlePhase.StateSiege, false, 1, false, false, false, true, false, true) &&
                   !ManualBattleWindow.LiveActionable(1, 900UL, BattlePhase.StateWaitingSandboxTurnBegin, false, 1, false, false, false, true, false, true),
                "LiveActionable must reject finished, ForceAI, foreign contender, and passive Siege/WaitingSandboxTurnBegin battles.");

            // (b) Config defaults & ReplyAllowance clamp 60
            var defaults = new ArenaMatchConfig();
            Assert(defaults.MaxTacticalWakeUpWaves == 24 && defaults.TacticalWakeUpRounds == 12 && ArenaMatchRunner.ReplyAllowance(defaults) == 27,
                $"Expected defaults 24/12 and ReplyAllowance 27, got {defaults.MaxTacticalWakeUpWaves}/{defaults.TacticalWakeUpRounds}/{ArenaMatchRunner.ReplyAllowance(defaults)}.");
            var capped = new ArenaMatchConfig { MaxTacticalWakeUpWaves = 120, MaxSameTurnWakeUpWaves = 3, MaxSubPhasesPerTurn = 4 };
            Assert(ArenaMatchRunner.ComputeTacticalWakeUpWaveCap(capped) == 60 && ArenaMatchRunner.ReplyAllowance(capped) == 63,
                "Tactical wave cap must clamp at 60 (ReplyAllowance = 63).");
            var noTactical = new ArenaMatchConfig { EnableTacticalBattles = false, MaxTacticalWakeUpWaves = 24 };
            Assert(ArenaMatchRunner.ComputeTacticalWakeUpWaveCap(noTactical) == 0 && ArenaMatchRunner.ReplyAllowance(noTactical) == 3,
                "EnableTacticalBattles=false must yield 0 tactical waves.");

            // (c) ReplyFrame.Describe distinguishes HasActionableBattlePhase vs HasNonBattleMandatory
            var vBattle = BuildLifecycleBattleView(seat: 1, phase: "ResultAcknowledge", round: 2);
            vBattle.Military.ActiveBattles[0].ViewerTurn.HasAcknowledgedPhase = false;
            vBattle.Military.ActiveBattles[0].ViewerTurn.CanAcknowledgeResultNow = true;
            var sigBattle = ReplyFrame.Describe(vBattle);
            Assert(sigBattle != null && sigBattle.HasActionableBattlePhase && !sigBattle.HasNonBattleMandatory,
                "ResultAcknowledge must set HasActionableBattlePhase=true, HasNonBattleMandatory=false.");
            var sigConfirm = ReplyFrame.Describe(BuildLifecycleBattleView(seat: 1, phase: "Confirmation", round: -1));
            Assert(sigConfirm != null && sigConfirm.HasActionableBattlePhase && !sigConfirm.HasNonBattleMandatory,
                "Unconfirmed Confirmation must set HasActionableBattlePhase=true.");
            var sigSiege = ReplyFrame.Describe(BuildLifecycleBattleView(seat: 1, phase: "Siege", round: -1, isSiege: true));
            Assert(sigSiege != null && !sigSiege.HasActionableBattlePhase && !sigSiege.HasNonBattleMandatory,
                "Passive Siege must NOT set HasActionableBattlePhase.");

            // (d) Decoupled budgets: 24 tactical waves NEVER starve post-battle Surrender/Narrative/Diplomacy regular waves
            var tacticalSig = new ReplyFrame.Signal(new[] { "ActiveBattle" }, "ActiveBattle:900", true, true, true, false);
            var surrenderSig = new ReplyFrame.Signal(new[] { "SurrenderProposal" }, "SurrenderProposal:2", false, true, false, true);
            var closingSig = new ReplyFrame.Signal(Array.Empty<string>(), "", false, false, false, false);
            int regSpent = 0, tacSpent = 0;
            for (int w = 0; w < 24; w++)
            {
                Assert(ArenaMatchRunner.ClassifySeatWakeUp(tacticalSig, false, regSpent, 3, tacSpent, 24) == ArenaMatchRunner.WakeUpWaveKind.Tactical, "Expected Tactical wave.");
                tacSpent++;
            }
            Assert(regSpent == 0 && tacSpent == 24 &&
                   ArenaMatchRunner.ClassifySeatWakeUp(tacticalSig, false, regSpent, 3, tacSpent, 24) == ArenaMatchRunner.WakeUpWaveKind.None,
                "24 tactical waves must leave regularWavesSpent=0 and cap at 24.");
            for (int r = 0; r < 3; r++)
            {
                Assert(ArenaMatchRunner.ClassifySeatWakeUp(surrenderSig, false, regSpent, 3, tacSpent, 24) == ArenaMatchRunner.WakeUpWaveKind.Regular, "Post-battle surrender must still get Regular waves.");
                regSpent++;
            }
            Assert(ArenaMatchRunner.ClassifySeatWakeUp(surrenderSig, false, regSpent, 3, tacSpent, 24) == ArenaMatchRunner.WakeUpWaveKind.None &&
                   ArenaMatchRunner.ClassifySeatWakeUp(closingSig, true, 3, 3, 0, 24) == ArenaMatchRunner.WakeUpWaveKind.None,
                "Exhausted regular waves must cap at 3 and never borrow tactical reserve for closing review.");

            // (e) 1 bounded tacticalNoProgressRetry per phase signature, reset on progress
            Assert(!ArenaMatchRunner.ShouldSkipRepeatedWakeSignature(null, "B:R1", false, true, null, out bool c1) && !c1 &&
                   !ArenaMatchRunner.ShouldSkipRepeatedWakeSignature("B:R1", "B:R1", false, true, null, out bool c2) && c2 &&
                   ArenaMatchRunner.ShouldSkipRepeatedWakeSignature("B:R1", "B:R1", false, true, "B:R1", out bool c3) && !c3 &&
                   !ArenaMatchRunner.ShouldSkipRepeatedWakeSignature("B:R1", "B:R2", false, true, "B:R1", out bool c4) && !c4 &&
                   ArenaMatchRunner.ShouldSkipRepeatedWakeSignature("N:5", "N:5", false, false, null, out bool c5) && !c5,
                "Tactical no-progress retry must be strictly bounded to 1 per signature and reset when signature advances.");

            // (f) 1000ms polling cadence during SandboxState_TurnFinish or hadActiveBattles; 3000ms when idle
            Assert(ArenaMatchRunner.ShouldPollTurnAdvanceViews("SandboxState_TurnFinish", false, 1) &&
                   ArenaMatchRunner.ShouldPollTurnAdvanceViews("SandboxState_TurnBegin", true, 1) &&
                   !ArenaMatchRunner.ShouldPollTurnAdvanceViews("SandboxState_TurnBegin", false, 1) &&
                   !ArenaMatchRunner.ShouldPollTurnAdvanceViews("SandboxState_TurnBegin", false, 2) &&
                   ArenaMatchRunner.ShouldPollTurnAdvanceViews("SandboxState_TurnBegin", false, 3),
                "WaitForTurnAdvance must poll every cycle (1000ms) during TurnFinish/hadActiveBattles and every 3rd cycle when idle.");
        });
        RunBattleReceipt294Tests(run);
        run("R19-3 (P0-3 Paths 1-3): Move flag capture, closing-blow retaliation self-kill, and fort:* wall breach (zero false positives)", () =>
        {
            // Path 1: Flag capture via move_unit
            {
                var before = BuildLifecycleBattleView(seat: 1, turn: 40, frame: 500, isReady: true);
                var q = TacticalRules.Select(before, 900UL, 801UL, 1, TacticalRules.Move)!;
                var cmd = new GameActionCommandDto { ActionId = "mv-1", ActionType = "battle_tactical", Parameters = TacticalGuard.Bind(q, TacticalRules.Move) };
                var ticket = new GameActionResultDto
                {
                    ActionId = "mv-1", ActionType = "battle_tactical", Succeeded = true, OrderType = "OrderBattleMove",
                    OrderResponse = "Valid", PostOrderResponse = "Valid", PostOrderResponseValue = 1,
                    ObservedBattleMove = new ObservedBattleMove
                    {
                        ActionId = "mv-1", OrderType = "OrderBattleMove", Selection = q,
                        SelectionFrame = 500, ObservedAtFrame = 501, OwnUnitGuid = 501UL, DestinationTile = 1
                    }
                };
                Assert(BattleMoveChecks.NativeMatch(q, 501UL, 1, 801UL, 1, 801UL, 501UL, 1) &&
                       !BattleMoveChecks.NativeMatch(q, 501UL, 1, 801UL, 1, 801UL, 501UL, 2) &&
                       BattleMoveChecks.Bound(1, 40, cmd, ticket),
                    "BattleMoveChecks must enforce exact destination tile and binding.");

                var afterClosed = BuildLifecycleBattleView(seat: 1, turn: 40, frame: 505, isReady: true);
                afterClosed.Military.ActiveBattles.Clear();
                Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, afterClosed).Outcome == OrderOutcomeKind.PendingOrUnverified,
                    "Path 1 must reject next==null without aftermath.");
                AddAftermath(afterClosed, 900UL, 80, 40, "Attacker", "Victory", "FlagCapture");
                Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, afterClosed).Outcome == OrderOutcomeKind.Applied,
                    "Path 1 move flag capture with ObservedBattleMove + aftermath must be Applied.");
                var ticketNoMove = new GameActionResultDto
                {
                    ActionId = "mv-1", ActionType = "battle_tactical", Succeeded = true, OrderType = "OrderBattleMove",
                    OrderResponse = "Valid", PostOrderResponse = "Valid", PostOrderResponseValue = 1
                };
                Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticketNoMove, before, afterClosed).Outcome == OrderOutcomeKind.PendingOrUnverified,
                    "Path 1 must reject aftermath without ObservedBattleMove.");

                var afterT1 = BuildLifecycleBattleView(seat: 1, turn: 41, frame: 510, isReady: false);
                afterT1.Military.ActiveBattles.Clear();
                Assert(SimulationOrderToolHandler.TryBoundaryEndRound(1, cmd, ticket, before, afterT1) == null, "Path 1 T->T+1 must reject missing closure.");
                afterT1.Military.RetainedBattleResults.Add(BuildRetainedResult(before, 900UL, 80, "Attacker", "Victory", "FlagCapture"));
                Assert(SimulationOrderToolHandler.TryBoundaryEndRound(1, cmd, ticket, before, afterT1)?.Outcome == OrderOutcomeKind.Applied,
                    "Path 1 T->T+1 with RetainedBattleResults must be Applied.");
            }

            // Path 2: Closing-blow retaliation self-kill (attack_unit & move_attack)
            foreach (string op in new[] { TacticalRules.Attack, TacticalRules.MoveAttack })
            {
                var before = BuildLifecycleBattleView(seat: 1, turn: 40, frame: 500, isReady: true);
                bool moving = op == TacticalRules.MoveAttack;
                var q = TacticalRules.Select(before, 900UL, 801UL, 2, op, 0, moving ? 1 : (int?)null)!;
                var cmd = new GameActionCommandDto { ActionId = "sk-1", ActionType = "battle_tactical", Parameters = TacticalGuard.Bind(q, op) };
                GameActionResultDto MakeTicket(bool? ownDead) => new()
                {
                    ActionId = "sk-1", ActionType = "battle_tactical", Succeeded = true,
                    OrderType = moving ? "OrderBattleMoveAndAttack" : "OrderBattleAttack",
                    OrderResponse = "Valid", PostOrderResponse = "Valid", PostOrderResponseValue = 1,
                    ObservedTargetImpact = new ObservedBattleImpact
                    {
                        ActionId = "sk-1", OrderType = moving ? "OrderBattleMoveAndAttack" : "OrderBattleAttack",
                        Selection = q, SelectionFrame = 500, ObservedAtFrame = 501, OwnUnitGuid = 501UL,
                        AttackOrigin = moving ? 1 : 0, PriorAttackCount = 0, PriorMoveAttackCount = 0,
                        PrimaryAttackDamage = 0.2m, OwnIsDead = ownDead
                    }
                };
                var selfKill = MakeTicket(true);
                var survived = MakeTicket(false);
                var afterClosed = BuildLifecycleBattleView(seat: 1, turn: 40, frame: 505, isReady: true);
                afterClosed.Military.ActiveBattles.Clear();
                Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, selfKill, before, afterClosed).Outcome == OrderOutcomeKind.PendingOrUnverified,
                    $"Path 2 {op} must reject next==null without aftermath.");
                AddAftermath(afterClosed, 900UL, 81, 40, "Attacker", "Defeat", "Elimination");
                Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, selfKill, before, afterClosed).Outcome == OrderOutcomeKind.Applied &&
                       SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, survived, before, afterClosed).Outcome == OrderOutcomeKind.PendingOrUnverified,
                    $"Path 2 {op} must require OwnIsDead==true + aftermath.");
                var afterT1 = BuildLifecycleBattleView(seat: 1, turn: 41, frame: 510, isReady: false);
                afterT1.Military.ActiveBattles.Clear();
                afterT1.Military.RetainedBattleResults.Add(BuildRetainedResult(before, 900UL, 81, "Attacker", "Defeat", "Elimination"));
                Assert(SimulationOrderToolHandler.TryBoundaryEndRound(1, cmd, selfKill, before, afterT1)?.Outcome == OrderOutcomeKind.Applied,
                    $"Path 2 {op} T->T+1 self-kill must be Applied.");
            }

            // Path 3: breach / move_breach (fort:*)
            foreach (string op in new[] { TacticalRules.Breach, TacticalRules.MoveBreach })
            {
                var before = BuildLifecycleBattleView(seat: 1, turn: 40, frame: 500, isReady: true, includeWall: true);
                bool moving = op == TacticalRules.MoveBreach;
                var q = TacticalRules.Select(before, 900UL, 801UL, 4, op, 0, moving ? 3 : (int?)null)!;
                var cmd = new GameActionCommandDto { ActionId = "br-1", ActionType = "battle_tactical", Parameters = TacticalGuard.Bind(q, op) };
                var ticket = new GameActionResultDto
                {
                    ActionId = "br-1", ActionType = "battle_tactical", Succeeded = true,
                    OrderType = moving ? "OrderBattleMoveAndAttack" : "OrderBattleAttack",
                    OrderResponse = "Valid", PostOrderResponse = "Valid", PostOrderResponseValue = 1,
                    ObservedWallBreach = new ObservedWallBreach
                    {
                        ActionId = "br-1", OrderType = moving ? "OrderBattleMoveAndAttack" : "OrderBattleAttack",
                        Selection = q, SelectionFrame = 500, ObservedAtFrame = 501, OwnUnitGuid = 501UL,
                        AttackOrigin = moving ? 3 : 0, TargetTile = 4, FortificationDamage = 0.35m,
                        FortificationHealthAfter = 0.25f, OwnIsDead = false
                    }
                };
                Assert(WallBreachChecks.NativeMatch(q, moving ? 3 : 0, 501UL, 12345UL, 1, 801UL, 1, 801UL, 501UL, moving ? 3 : 0, unchecked((int)12345UL), 12345UL, 4, 0.35m, 0.25f) &&
                       !WallBreachChecks.NativeMatch(q, moving ? 3 : 0, 501UL, 12345UL, 1, 801UL, 1, 801UL, 501UL, moving ? 3 : 0, unchecked((int)99999UL), 12345UL, 4, 0.35m, 0.25f) &&
                       !WallBreachChecks.NativeMatch(q, moving ? 3 : 0, 501UL, 12345UL, 1, 801UL, 1, 801UL, 501UL, moving ? 3 : 0, unchecked((int)12345UL), 12345UL, 4, 0m, 0.6f),
                    "WallBreachChecks.NativeMatch must enforce AdditionalData==districtGuid and AttackDamage > 0.");

                var afterSame = BuildLifecycleBattleView(seat: 1, turn: 40, frame: 505, isReady: true, includeWall: true);
                afterSame.Military.ActiveBattles[0].ViewerTurn.VisibleFortifications[0].HealthRatio = 0.25f;
                var afterDestroyed = BuildLifecycleBattleView(seat: 1, turn: 40, frame: 505, isReady: true, includeWall: false);
                var afterRound = BuildLifecycleBattleView(seat: 1, turn: 40, frame: 505, round: 2, isReady: true, includeWall: true);
                Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, afterSame).Outcome == OrderOutcomeKind.Applied &&
                       SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, afterDestroyed).Outcome == OrderOutcomeKind.Applied &&
                       SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, afterRound).Outcome == OrderOutcomeKind.Applied,
                    $"Path 3 {op} must succeed across sameRound, wall destroyed, and round advance.");

                var afterClosed = BuildLifecycleBattleView(seat: 1, turn: 40, frame: 505, isReady: true, includeWall: false);
                afterClosed.Military.ActiveBattles.Clear();
                Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, afterClosed).Outcome == OrderOutcomeKind.PendingOrUnverified,
                    $"Path 3 {op} next==null without aftermath must be PendingOrUnverified.");
                AddAftermath(afterClosed, 900UL, 82, 40, "Attacker", "Victory", "Elimination");
                Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, afterClosed).Outcome == OrderOutcomeKind.Applied,
                    $"Path 3 {op} next==null with aftermath must be Applied.");

                var afterT1 = BuildLifecycleBattleView(seat: 1, turn: 41, frame: 510, isReady: false, includeWall: false);
                afterT1.Military.ActiveBattles.Clear();
                afterT1.Military.RetainedBattleResults.Add(BuildRetainedResult(before, 900UL, 82, "Attacker", "Victory", "Elimination"));
                Assert(SimulationOrderToolHandler.TryBoundaryEndRound(1, cmd, ticket, before, afterT1)?.Outcome == OrderOutcomeKind.Applied,
                    $"Path 3 {op} T->T+1 closed battle must be Applied.");
            }
        });

        run("R19-4 (P0-3 Paths 4-6): confirm_battle closure, end_deployment transitions/closure, and retreat_battle Deployment/Result/T->T+1", () =>
        {
            // Path 4: confirm_battle
            {
                var before = BuildLifecycleBattleView(seat: 1, turn: 40, frame: 500, phase: "Confirmation", round: -1, isReady: true);
                var cmd = new GameActionCommandDto { ActionId = "cf-1", ActionType = "confirm_battle", Parameters = new() { ["battleGuid"] = "900" } };
                var ticket = new GameActionResultDto
                {
                    ActionId = "cf-1", ActionType = "confirm_battle", Succeeded = true, OrderType = "OrderBattleConfirmation",
                    OrderResponse = "Valid", PostOrderResponse = "Valid", PostOrderResponseValue = 1
                };
                var afterClosed = BuildLifecycleBattleView(seat: 1, turn: 40, frame: 505, isReady: true);
                afterClosed.Military.ActiveBattles.Clear();
                Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, afterClosed).Outcome == OrderOutcomeKind.PendingOrUnverified,
                    "Path 4 must reject next==null without aftermath.");
                AddAftermath(afterClosed, 900UL, 83, 40, "Attacker", "Victory", "Elimination");
                Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, afterClosed).Outcome == OrderOutcomeKind.Applied,
                    "Path 4 confirm_battle closure must be Applied.");
                ticket.PostOrderResponseValue = 0;
                Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, afterClosed).Outcome == OrderOutcomeKind.PendingOrUnverified,
                    "Path 4 must reject PostOrderResponseValue != 1.");
                ticket.PostOrderResponseValue = 1;
                var afterT1 = BuildLifecycleBattleView(seat: 1, turn: 41, frame: 510, isReady: false);
                afterT1.Military.ActiveBattles.Clear();
                afterT1.Military.RetainedBattleResults.Add(BuildRetainedResult(before, 900UL, 83, "Attacker", "Victory", "Elimination"));
                Assert(SimulationOrderToolHandler.TryBoundaryEndRound(1, cmd, ticket, before, afterT1)?.Outcome == OrderOutcomeKind.Applied,
                    "Path 4 T->T+1 confirm_battle closure must be Applied.");
            }

            // Path 5: end_deployment
            {
                var before = BuildLifecycleBattleView(seat: 1, turn: 40, frame: 500, phase: "Deployment", round: 0, isReady: true);
                var q = TacticalRules.Select(before, 900UL, 0UL, -1, TacticalRules.EndPlacement)!;
                var cmd = new GameActionCommandDto { ActionId = "ed-1", ActionType = "battle_tactical", Parameters = TacticalGuard.Bind(q, TacticalRules.EndPlacement) };
                var ticket = new GameActionResultDto
                {
                    ActionId = "ed-1", ActionType = "battle_tactical", Succeeded = true, OrderType = "OrderBattleEndDeployment",
                    OrderResponse = "Valid", PostOrderResponse = "Valid", PostOrderResponseValue = 1,
                    ObservedEndDeployment = new ObservedDeploymentEnd
                    {
                        ActionId = "ed-1", Selection = q, SelectionFrame = 500, ObservedAtFrame = 501,
                        OwnGroupRole = "Attacker", EventType = "EndDeployment", EmpireIndex = 1, DeploymentReady = true
                    }
                };
                foreach (string state in new[] { "WaitingSandboxTurnBegin", "Result", "ResultAcknowledge", "DefenderRetreat", "AttackerRetreat" })
                {
                    var afterState = BuildLifecycleBattleView(seat: 1, turn: 40, frame: 505, phase: state, round: 0, isReady: true);
                    afterState.Military.ActiveBattles[0].ViewerTurn.DeploymentReady = true;
                    Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, afterState).Outcome == OrderOutcomeKind.Applied,
                        $"Path 5 end_deployment -> {state} must be Applied.");
                }
                var afterClosed = BuildLifecycleBattleView(seat: 1, turn: 40, frame: 505, isReady: true);
                afterClosed.Military.ActiveBattles.Clear();
                Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, afterClosed).Outcome == OrderOutcomeKind.PendingOrUnverified,
                    "Path 5 must reject next==null without aftermath.");
                AddAftermath(afterClosed, 900UL, 84, 40, "Attacker", "Victory", "Elimination");
                Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, afterClosed).Outcome == OrderOutcomeKind.Applied,
                    "Path 5 end_deployment next==null + aftermath must be Applied.");
                var afterT1 = BuildLifecycleBattleView(seat: 1, turn: 41, frame: 510, isReady: false);
                afterT1.Military.ActiveBattles.Clear();
                afterT1.Military.RetainedBattleResults.Add(BuildRetainedResult(before, 900UL, 84, "Attacker", "Victory", "Elimination"));
                Assert(SimulationOrderToolHandler.TryBoundaryEndRound(1, cmd, ticket, before, afterT1)?.Outcome == OrderOutcomeKind.Applied,
                    "Path 5 end_deployment T->T+1 must be Applied.");
            }

            // Path 6: retreat_battle
            {
                var cmd = new GameActionCommandDto { ActionId = "rt-1", ActionType = "retreat_battle", Parameters = new() { ["battleGuid"] = "900" } };
                var ticket = new GameActionResultDto
                {
                    ActionId = "rt-1", ActionType = "retreat_battle", Succeeded = true, OrderType = "OrderBattleRetreat",
                    OrderResponse = "Valid", PostOrderResponse = "Valid", PostOrderResponseValue = 1
                };
                foreach (string oldState in new[] { "Confirmation", "Deployment", "ContenderRound" })
                {
                    int r0 = oldState == "Confirmation" ? -1 : (oldState == "Deployment" ? 0 : 1);
                    var before = BuildLifecycleBattleView(seat: 1, turn: 40, frame: 500, phase: oldState, round: r0, isReady: true);
                    foreach (string nextState in new[] { "AttackerRetreat", "Result", "ResultAcknowledge" })
                    {
                        var after = BuildLifecycleBattleView(seat: 1, turn: 40, frame: 505, phase: nextState, round: r0, isReady: true);
                        var result=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,ticket,before,after);
                        bool ownStart=nextState=="AttackerRetreat";
                        Assert(result.Outcome==(ownStart?OrderOutcomeKind.Applied:OrderOutcomeKind.PendingOrUnverified) &&
                            result.Feedback.Contains("started withdrawing",StringComparison.Ordinal)==ownStart &&
                            result.Feedback.Contains("[Stage=RetreatInitiated;",StringComparison.Ordinal)==ownStart &&
                            !result.Feedback.Contains("AftermathConfirmed",StringComparison.Ordinal),
                            $"Path 6 retreat_battle {oldState} -> {nextState} must identify a withdrawal by our side.");
                    }
                }
                var beforeDeploy = BuildLifecycleBattleView(seat: 1, turn: 40, frame: 500, phase: "Deployment", round: 0, isReady: true);
                var afterT1Ret = BuildLifecycleBattleView(seat: 1, turn: 41, frame: 510, isReady: false);
                afterT1Ret.Military.ActiveBattles.Clear();
                afterT1Ret.Military.RetainedBattleResults.Add(BuildRetainedResult(beforeDeploy, 900UL, 85, "Attacker", "Defeat", "Retreat", rounds: 0));
                Assert(SimulationOrderToolHandler.TryBoundaryEndRound(1, cmd, ticket, beforeDeploy, afterT1Ret)?.Outcome == OrderOutcomeKind.Applied,
                    "Path 6 retreat_battle T->T+1 RetainedBattleResults(Retreat) must be Applied.");
                afterT1Ret.Military.RetainedBattleResults[0].VictoryType = "Surrender";
                Assert(SimulationOrderToolHandler.TryBoundaryEndRound(1, cmd, ticket, beforeDeploy, afterT1Ret) == null,
                    "Path 6 retreat_battle T->T+1 must reject VictoryType != Retreat.");

                var afterT1Carry = BuildLifecycleBattleView(seat: 1, turn: 41, frame: 510, isReady: false);
                afterT1Carry.Military.ActiveBattles.Clear();
                AddAftermath(afterT1Carry, 900UL, 86, 40, "Attacker", "Defeat", "Retreat", flags: "UsedToBeDeletionLocked");
                Assert(SimulationOrderToolHandler.TryBoundaryEndRound(1, cmd, ticket, beforeDeploy, afterT1Carry)?.Outcome == OrderOutcomeKind.Applied,
                    "Path 6 retreat_battle T->T+1 carried-over BattleAftermathNotificationData must be Applied.");
            }
        });

        run("R19-5 (P0-3 Paths 7 & 8): Capturer-side empty-city assault takeover and failed siege sortie -> SiegeContinued/Siege role-swap", () =>
        {
            // Path 7: Capturer-side manage_siege(decision="assault") empty-city takeover
            {
                var before = BuildLifecycleBattleView(seat: 1, turn: 40, frame: 500, phase: "Siege", round: -1, isSiege: true);
                var cmd = new GameActionCommandDto { ActionId = "as-1", ActionType = "manage_siege", Parameters = new() { ["battleGuid"] = "900", ["decision"] = "assault" } };
                var ticket = new GameActionResultDto
                {
                    ActionId = "as-1", ActionType = "manage_siege", Succeeded = true, OrderType = "OrderBattleLaunchCityAssault",
                    OrderResponse = "Valid", PostOrderResponse = "Valid", PostOrderResponseValue = 1
                };
                EmpireCompleteHumanView BuildCapturedAfter()
                {
                    var after = BuildLifecycleBattleView(seat: 1, turn: 40, frame: 505, phase: "Siege", round: -1, isSiege: false);
                    after.Military.ActiveBattles.Clear();
                    after.Military.ActiveSieges.Clear();
                    AddAftermath(after, 900UL, 90, 40, "Attacker", "Victory", "Extermination", wasSiege: true);
                    var cityNotice = new TurnNotificationDto
                    {
                        Category = "CityOwnerChanged", DataType = "CityOwnerChangedNotificationData",
                        ViewerEmpireIndex = 1, NotificationId = 91, Turn = 40, ObservedAtTurn = 40, FirstSeenTurn = 40, IsNewThisTurn = true
                    };
                    PutFieldAndPayload(cityNotice, "CityGUID", 3001UL);
                    PutFieldAndPayload(cityNotice, "NewEmpireIndex", 1);
                    PutFieldAndPayload(cityNotice, "TileIndex", 4);
                    after.EventsAndNotifications.RecentNotifications.Add(cityNotice);
                    after.EventsAndNotifications.NotificationCount = after.EventsAndNotifications.RecentNotifications.Count;
                    after.Settlements.Add(new SettlementCompleteState { SettlementGuid = 3001UL, Name = "BesiegedCity", TileIndex = 4 });
                    return after;
                }
                var resOk = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, BuildCapturedAfter());
                Assert(resOk.Outcome == OrderOutcomeKind.Applied && resOk.Feedback.Contains("captured city 3001", StringComparison.Ordinal),
                    $"Path 7 empty-city assault takeover must be Applied, got {resOk.Outcome}: {resOk.Feedback}");

                ticket.PostOrderResponseValue = 0;
                Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, BuildCapturedAfter()).Outcome == OrderOutcomeKind.PendingOrUnverified, "Path 7 must reject PostOrderResponseValue != 1.");
                ticket.PostOrderResponseValue = 1;
                var noCityNotice = BuildCapturedAfter();
                noCityNotice.EventsAndNotifications.RecentNotifications.RemoveAll(n => n.Category == "CityOwnerChanged");
                noCityNotice.EventsAndNotifications.NotificationCount = noCityNotice.EventsAndNotifications.RecentNotifications.Count;
                Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, noCityNotice).Outcome == OrderOutcomeKind.PendingOrUnverified, "Path 7 must reject missing CityOwnerChanged.");
                var wrongOwner = BuildCapturedAfter();
                wrongOwner.EventsAndNotifications.RecentNotifications.Single(n => n.Category == "CityOwnerChanged").Fields["NewEmpireIndex"] = "2";
                Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, wrongOwner).Outcome == OrderOutcomeKind.PendingOrUnverified, "Path 7 must reject wrong NewEmpireIndex.");
                var missingSettlement = BuildCapturedAfter();
                missingSettlement.Settlements.Clear();
                Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, missingSettlement).Outcome == OrderOutcomeKind.PendingOrUnverified, "Path 7 must reject unowned SettlementGuid.");
                var defeat = BuildCapturedAfter();
                defeat.EventsAndNotifications.RecentNotifications.Single(n => n.Category == "BattleAftermath").Fields["AttackerResult"] = "Defeat";
                Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmd, ticket, before, defeat).Outcome == OrderOutcomeKind.PendingOrUnverified, "Path 7 must reject non-Victory aftermath.");
            }

            // Path 8: Failed siege sortie -> SiegeContinued (20) / Siege (2) role-swap
            foreach (string targetPhase in new[] { "SiegeContinued", "Siege" })
            {
                var beforeSortie = BuildLifecycleBattleView(seat: 1, turn: 40, frame: 500, phase: "ContenderRound", round: 1, isSortie: true);
                var afterReturn = BuildLifecycleBattleView(seat: 1, turn: 40, frame: 505, phase: targetPhase, round: -1, isSortie: true);
                var bAfter = afterReturn.Military.ActiveBattles[0];
                bAfter.AttackerEmpireIndex = 2;
                bAfter.DefenderEmpireIndex = 1;
                bAfter.AttackerConfirmationReady = null;
                bAfter.DefenderConfirmationReady = true;
                bAfter.ViewerTurn.ViewerRole = "Defender";
                bAfter.ViewerTurn.OwnGroupRole = "Defender";
                bAfter.CurrentRound = null;
                afterReturn.Military.ActiveSieges[0].SiegeState = "Siege";

                Assert(SimulationOrderToolHandler.IsSortieRoleSwapToSiege(beforeSortie, afterReturn, beforeSortie.Military.ActiveBattles[0], bAfter, 1),
                    $"Path 8 must accept sortie -> {targetPhase} role-swap.");

                var qEnd = TacticalRules.Select(beforeSortie, 900UL, 0UL, -1, TacticalRules.EndRound)!;
                var cmdEnd = new GameActionCommandDto { ActionId = "er-8", ActionType = "battle_tactical", Parameters = TacticalGuard.Bind(qEnd, TacticalRules.EndRound) };
                var ticketEnd = new GameActionResultDto
                {
                    ActionId = "er-8", ActionType = "battle_tactical", Succeeded = true, OrderType = "OrderBattleEndRound",
                    OrderResponse = "Valid", PostOrderResponse = "Valid", PostOrderResponseValue = 1, ObservedEndRound = qEnd
                };
                Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmdEnd, ticketEnd, beforeSortie, afterReturn).Outcome == OrderOutcomeKind.Applied,
                    $"Path 8 end_round sortie -> {targetPhase} must be Applied.");

                var cmdRet = new GameActionCommandDto { ActionId = "rt-8", ActionType = "retreat_battle", Parameters = new() { ["battleGuid"] = "900" } };
                var ticketRet = new GameActionResultDto
                {
                    ActionId = "rt-8", ActionType = "retreat_battle", Succeeded = true, OrderType = "OrderBattleRetreat",
                    OrderResponse = "Valid", PostOrderResponse = "Valid", PostOrderResponseValue = 1
                };
                Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1, cmdRet, ticketRet, beforeSortie, afterReturn).Outcome == OrderOutcomeKind.Applied,
                    $"Path 8 retreat_battle sortie -> {targetPhase} must be Applied.");

                var badPhase = BuildLifecycleBattleView(seat: 1, turn: 40, frame: 505, phase: "ContenderRound", round: 2, isSortie: true);
                badPhase.Military.ActiveBattles[0].AttackerEmpireIndex = 2;
                badPhase.Military.ActiveBattles[0].DefenderEmpireIndex = 1;
                badPhase.Military.ActiveBattles[0].ViewerTurn.ViewerRole = "Defender";
                Assert(!SimulationOrderToolHandler.IsSortieRoleSwapToSiege(beforeSortie, badPhase, beforeSortie.Military.ActiveBattles[0], badPhase.Military.ActiveBattles[0], 1),
                    "Path 8 must reject role-swap outside SiegeContinued/Siege.");
                afterReturn.Military.ActiveSieges[0].SiegeGuid = 9999UL;
                Assert(!SimulationOrderToolHandler.IsSortieRoleSwapToSiege(beforeSortie, afterReturn, beforeSortie.Military.ActiveBattles[0], bAfter, 1),
                    "Path 8 must reject mismatched SiegeGuid.");
            }
        });

        run("R19-6 (P1): Stealth-safe CanJoinAtDestination, BattleScope guard, single-source MaxBattleCellBatchSize=8, and strict Bridge/Contracts red-line audit", () =>
        {
            // (a) 0-bit-leak stealth-safe CanJoinAtDestination truth table:
            // Unexplained OccupiedPosition(16) falls back to GetCommonBattleReinforcementFailureFlag so
            // empty tile (0) and undetected-stealthed-enemy tile (16, common=0) are indistinguishable (both true),
            // and common failure (16, common=2048) matches non-occupied common failure (2048 -> false).
            Assert(BattleReinforcementDtoExtensions.ResolveCanJoinAtDestination(0, false, false) == true &&
                   BattleReinforcementDtoExtensions.ResolveCanJoinAtDestination(16, true, false, 0) == false &&
                   BattleReinforcementDtoExtensions.ResolveCanJoinAtDestination(16, false, true, 0) == false &&
                   BattleReinforcementDtoExtensions.ResolveCanJoinAtDestination(16, false, false, 0) == true &&
                   BattleReinforcementDtoExtensions.ResolveCanJoinAtDestination(16, false, false, 2048) == false &&
                   BattleReinforcementDtoExtensions.ResolveCanJoinAtDestination(16, false, false, null) == null &&
                   BattleReinforcementDtoExtensions.ResolveCanJoinAtDestination(4, false, false) == false &&
                   BattleReinforcementDtoExtensions.ResolveCanJoinAtDestination(2048, false, false) == false &&
                   BattleReinforcementDtoExtensions.ResolveCanJoinAtDestination(4096, false, false) == false &&
                   BattleReinforcementDtoExtensions.ResolveCanJoinAtDestination(65536, false, false) == false,
                "Stealth guard must return mathematically identical true/false via commonFailureFlagRaw for unexplained OccupiedPosition(16), null only when common helper unavailable, and false for explained occupancy or other flags.");

            // (b) BattleScope.IsSafe enforces CanJoinAtDestination != null => DestinationTileIndex >= 0
            var v = BuildLifecycleBattleView(seat: 1, turn: 40, frame: 500);
            v.Military.OwnArmies.Add(new ArmyCompleteState { ArmyGuid = 799UL, OwnerEmpireIndex = 1, TileIndex = 3, Column = 3, Row = 0, ViewerBattleSlot = null });
            v.Military.ActiveBattles[0].ViewerTurn.VisibleReinforcementEdges = new List<int> { 1 };
            var reinf = new BattleReinforcementDto
            {
                ArmyGuid = 799UL, EmpireIndex = 1, TileIndex = 3, OwnCandidate = true, IsVisibleToViewer = true,
                CanJoinHere = false, DestinationTileIndex = 1, CanJoinAtDestination = true
            };
            v.Military.ActiveBattles[0].Reinforcements.Add(reinf);
            var visibleSet = v.Map.ExploredHexTiles.Select(h => h.TileIndex).ToHashSet();
            Assert(BattleScope.IsSafe(v, visibleSet), "Valid CanJoinAtDestination with live-visible DestinationTileIndex>=0 must pass BattleScope.IsSafe.");
            reinf.DestinationTileIndex = -1;
            Assert(!BattleScope.IsSafe(v, visibleSet), "CanJoinAtDestination=true with DestinationTileIndex<0 must fail BattleScope.IsSafe.");
            reinf.CanJoinAtDestination = false;
            Assert(!BattleScope.IsSafe(v, visibleSet), "CanJoinAtDestination=false with DestinationTileIndex<0 must fail BattleScope.IsSafe.");
            reinf.CanJoinAtDestination = null;
            Assert(BattleScope.IsSafe(v, visibleSet), "CanJoinAtDestination=null with DestinationTileIndex==-1 must pass BattleScope.IsSafe.");

            // (c) Single-source MaxBattleCellBatchSize == 8
            Assert(BattleScopeGuard.MaxBattleCellBatchSize == 8 && LiveBattleChoices.Size == 8,
                $"Expected MaxBattleCellBatchSize == LiveBattleChoices.Size == 8, got {BattleScopeGuard.MaxBattleCellBatchSize}/{LiveBattleChoices.Size}.");

            // (d) Strict C# 7.3 / net472, line-cap <= 980, zero LocalEmpire, zero EffectMapper across ALL modified/added Bridge/Contracts/BridgeGuard files
            string root = FindRepoRoot();
            string[] strictFiles =
            {
                "src/HumankindLLMBridge/Extractors/BattlePinRetention.cs",
                "src/HumankindLLMBridge/Extractors/BattleVerdictNotice.cs",
                "src/HumankindLLMBridge/Extractors/BattleWaitFacts.cs",
                "src/HumankindLLMBridge/Extractors/OwnReinforcementFacts.cs",
                "src/HumankindLLMBridge/ManualBattleWait.cs",
                "src/HumankindLLMBridge/LlmTurnBarrierController.cs",
                "src/HumankindLLMBridge/BridgeHttpServer.BattleBatch.cs",
                "src/HumankindLLMBridge/Orders/OwnBattleMoveObserver.cs",
                "src/HumankindLLMBridge/Orders/OwnBattleDeathObserver.cs",
                "src/HumankindLLMBridge/Orders/TacticalOrders.cs",
                "src/HumankindArena.Contracts/ObservedBattleImpact.cs",
                "src/HumankindArena.Contracts/ActionAndTurnBarrierModels.cs",
                "src/PlayerScope/BridgeGuard/BattlePin.cs",
                "src/PlayerScope/BridgeGuard/ManualBattleWindow.cs",
                "src/PlayerScope/BridgeGuard/BattleReceiptChecks.cs",
                "src/PlayerScope/BridgeGuard/BattleImpactChecks.cs",
                "src/PlayerScope/BridgeGuard/BattleDeathChecks.cs",
                "src/PlayerScope/BridgeGuard/DeploymentEndChecks.cs",
                "src/PlayerScope/BridgeGuard/BattleReportModels.cs",
                "src/PlayerScope/BridgeGuard/BattleScopeGuard.cs"
            };
            foreach (string rel in strictFiles)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), $"Expected file missing: {rel}");
                int lines = File.ReadAllLines(full).Length;
                Assert(lines > 0 && lines <= 980, $"{rel} has {lines} lines (limit <= 980).");
                string code = StripCSharpComments(File.ReadAllText(full));
                Assert(!code.Contains("LocalEmpire", StringComparison.Ordinal), $"{rel} must NEVER reference LocalEmpire.");
                Assert(!code.Contains("EffectMapper", StringComparison.Ordinal), $"{rel} must NEVER reference EffectMapper.");
                Assert(!code.Contains("is not null", StringComparison.Ordinal) &&
                       !Regex.IsMatch(code, @"\bnew\(\)") &&
                       !Regex.IsMatch(code, @"\bswitch\s*\{") &&
                       !code.Contains("^1", StringComparison.Ordinal) &&
                       !Regex.IsMatch(code, @"(?m)^\s*namespace\s+[\w.]+\s*;"),
                    $"{rel} must strictly comply with C# 7.3 / net472.");
            }
            string tacticalOrdersCode = StripCSharpComments(File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "TacticalOrders.cs")));
            Assert(tacticalOrdersCode.Contains("BattleScopeGuard.MaxBattleCellBatchSize", StringComparison.Ordinal) &&
                   !tacticalOrdersCode.Contains("request.Items.Count > 4", StringComparison.Ordinal),
                "TacticalOrders.cs must use BattleScopeGuard.MaxBattleCellBatchSize instead of magic 4.");
            int runnerLines = File.ReadAllLines(Path.Combine(root, "src", "HumankindArena.Orchestrator", "ArenaMatchRunner.cs")).Length;
            Assert(runnerLines <= 1000, $"ArenaMatchRunner.cs has {runnerLines} lines (limit <= 1000).");
        });
    }
}
