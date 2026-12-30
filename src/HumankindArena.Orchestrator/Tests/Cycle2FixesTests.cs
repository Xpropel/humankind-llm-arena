using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using QueueTool = HumankindArena.Orchestrator.Tools.EditableQueueToolHandler;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    internal static void RunCycle2FixesTests(Action<string, Action> Run)
    {
        Run("Cycle2A-1: EliminationCountdown forwards native engine fields (nullable zero-defaults) and renders them across Empire/Cities/Economy panels", () =>
        {
            // (a) DTO defaults must stay strictly null (never fabricated 0/false/-1).
            var freshMeta = new TurnMetaAndVictoryState();
            Assert(freshMeta.EliminationCountdown == null &&
                   freshMeta.IsEliminationCountdownActive == null &&
                   freshMeta.EliminationCountdownDuration == null &&
                   freshMeta.HasAlreadyFoundACity == null &&
                   freshMeta.IsAtAllOutWar == null &&
                   freshMeta.IsEliminationCountdownAllowed == null,
                "TurnMetaAndVictoryState elimination fields must default to null.");

            // (b) Collapsing empire at T356 with active countdown + all native engine fields populated.
            var v = TacticalView(3);
            v.Meta.Turn = 356;
            v.Meta.IsAlive = true;
            v.Meta.EliminationCountdown = 4;
            v.Meta.IsEliminationCountdownActive = true;
            v.Meta.EliminationCountdownDuration = 5;
            v.Meta.HasAlreadyFoundACity = true;
            v.Meta.IsAtAllOutWar = true;
            v.Meta.IsEliminationCountdownAllowed = true;
            v.Military.ActiveBattles.Clear();
            v.Settlements.Clear();
            v.Military.OwnArmies.Clear();
            v.Economy.CityCounts = new EmpireCityCountsDto
            {
                ViewerEmpireIndex = 3, Turn = 356, SandboxFrame = v.Meta.SandboxFrame,
                ArmyCount = 0, SettlementCount = 0, CityCount = 0,
                OccupiedCityCount = 2, CapturedCityCount = 0
            };

            string alert = OccupationReading.Alert(v);
            Assert(alert.Contains("[ELIMINATION COUNTDOWN ACTIVE]", StringComparison.Ordinal) &&
                   alert.Contains("EliminationCountdown = 4", StringComparison.Ordinal) &&
                   alert.Contains("EliminationCountdownDuration=5", StringComparison.Ordinal) &&
                   alert.Contains("IsEliminationCountdownActive=True", StringComparison.Ordinal) &&
                   alert.Contains("IsEliminationCountdownAllowed=True", StringComparison.Ordinal) &&
                   alert.Contains("HasAlreadyFoundACity=True", StringComparison.Ordinal) &&
                   alert.Contains("IsAtAllOutWar=True", StringComparison.Ordinal) &&
                   !alert.Contains("decrements EliminationCountdown", StringComparison.Ordinal),
                $"Alert must surface all observed native countdown facts. Got:\n{alert}");

            foreach (string tab in new[] { "empire", "cities", "economy" })
            {
                string panel = EnginePanelInspector.InspectPanel(v, tab, null);
                Assert(panel.Contains("EliminationCountdown = 4", StringComparison.Ordinal) &&
                       panel.Contains("EliminationCountdownDuration=5", StringComparison.Ordinal) &&
                       panel.Contains("IsEliminationCountdownActive=True", StringComparison.Ordinal) &&
                       panel.Contains("HasAlreadyFoundACity=True", StringComparison.Ordinal) &&
                       panel.Contains("IsAtAllOutWar=True", StringComparison.Ordinal),
                    $"Panel '{tab}' must render native countdown metadata. Got:\n{panel}");
            }

            // (c) Native zero remains active; -1 with IsEliminationCountdownActive=false renders inactive without active banner.
            v.Meta.EliminationCountdown = 0;
            v.Meta.IsEliminationCountdownActive = true;
            Assert(OccupationReading.Alert(v).Contains("[ELIMINATION COUNTDOWN ACTIVE]", StringComparison.Ordinal) &&
                   OccupationReading.Alert(v).Contains("EliminationCountdown = 0", StringComparison.Ordinal),
                "EliminationCountdown=0 with IsEliminationCountdownActive=true must remain active.");

            v.Meta.EliminationCountdown = -1;
            v.Meta.IsEliminationCountdownActive = false;
            v.Meta.IsAtAllOutWar = false;
            Assert(OccupationReading.Alert(v).Length == 0,
                "Inactive countdown must not emit an active alert.");
            string inactiveEmpire = EnginePanelInspector.InspectPanel(v, "empire", null);
            Assert(inactiveEmpire.Contains("EliminationCountdown = inactive", StringComparison.Ordinal) &&
                   inactiveEmpire.Contains("EliminationCountdownDuration=5", StringComparison.Ordinal) &&
                   inactiveEmpire.Contains("IsEliminationCountdownActive=False", StringComparison.Ordinal) &&
                   inactiveEmpire.Contains("IsAtAllOutWar=False", StringComparison.Ordinal),
                $"Inactive empire panel must render inactive plus observed native metadata. Got:\n{inactiveEmpire}");

            v.Meta.IsEliminationCountdownActive=null;
            v.Meta.EliminationCountdown=3;
            var unresolved=EnginePanelInspector.InspectPanel(v,"empire",null);
            Assert(unresolved.Contains("EliminationCountdown = 3 (activity unknown)") &&
                !unresolved.Contains("COUNTDOWN ACTIVE"),"Missing active bit fabricated a countdown state.");
            // (d) Missing/null fields stay unknown without fabricating values.
            v.Meta.EliminationCountdown = null;
            v.Meta.IsEliminationCountdownActive = null;
            v.Meta.EliminationCountdownDuration = null;
            v.Meta.HasAlreadyFoundACity = null;
            v.Meta.IsAtAllOutWar = null;
            v.Meta.IsEliminationCountdownAllowed = null;
            string unknownEmpire = EnginePanelInspector.InspectPanel(v, "empire", null);
            Assert(unknownEmpire.Contains("EliminationCountdown = unknown", StringComparison.Ordinal) &&
                   !unknownEmpire.Contains("EliminationCountdownDuration=", StringComparison.Ordinal) &&
                   !unknownEmpire.Contains("IsAtAllOutWar=", StringComparison.Ordinal),
                $"Unobserved elimination metadata must not be fabricated. Got:\n{unknownEmpire}");

            // (e) Bridge extractor source contract: reads native engine members inside Bound().
            string occupiedSrc = V065Code("src/HumankindLLMBridge/Extractors/OccupiedCityFacts.cs");
            Assert(occupiedSrc.Contains("IsEliminationCountdownActive", StringComparison.Ordinal) &&
                   occupiedSrc.Contains("CurrentGameSpeedDefinition", StringComparison.Ordinal) &&
                   occupiedSrc.Contains("EliminationCountdownDuration", StringComparison.Ordinal) &&
                   occupiedSrc.Contains("EmpireMiscFlags.HasAlreadyFoundACity", StringComparison.Ordinal) &&
                   occupiedSrc.Contains("IsAtAllOutWar", StringComparison.Ordinal) &&
                   occupiedSrc.Contains("IsEliminationCountdownAllowed", StringComparison.Ordinal),
                "OccupiedCityFacts.cs must forward all native EliminationController/MajorEmpire fields.");
        });

        Run("Cycle2A-2: PreviewFieldApproach retries transient AiApiMutex busy (2x20ms) and surfaces native PathResultStatus without leaking fog", () =>
        {
            string routeSrc = V065Code("src/HumankindLLMBridge/Orders/MilitaryAndCombatOrdersRoutePreview.cs");
            Assert(routeSrc.Contains("FindOwnArmy(seat,id,out bool mutexBusy)", StringComparison.Ordinal) &&
                   routeSrc.Contains("MaxBusyRetries=2", StringComparison.Ordinal) &&
                   routeSrc.Contains("BusyRetryDelayMs=20", StringComparison.Ordinal) &&
                   routeSrc.Contains("Thread.Sleep(BusyRetryDelayMs)", StringComparison.Ordinal) &&
                   routeSrc.Contains("SnapshotSyncHook.MatchesLoad(load)", StringComparison.Ordinal) &&
                   routeSrc.Contains("AiSnapshotBusy", StringComparison.Ordinal),
                "QueryPlayerPath must retry transient AiApiMutex contention 2x20ms off main thread and surface AiSnapshotBusy.");

            int visibilityIdx = routeSrc.IndexOf("if (!EntireRouteVisible(viewer,q))", StringComparison.Ordinal);
            int statusAssignIdx = routeSrc.IndexOf("dto.PathResultStatus=q.PathResultStatus.ToString();", StringComparison.Ordinal);
            Assert(visibilityIdx > 0 && statusAssignIdx > visibilityIdx,
                "PreviewFieldApproach must gate PathResultStatus strictly behind EntireRouteVisible to prevent fog leaks.");

            Assert(routeSrc.Contains("q.PathResultStatus.ToString()", StringComparison.Ordinal) &&
                   routeSrc.Contains("q.MaximumNumberOfTurns", StringComparison.Ordinal) &&
                   routeSrc.Contains("q.AcceptHostileAtDestination", StringComparison.Ordinal) &&
                   routeSrc.Contains("ApproachIncomplete", StringComparison.Ordinal) &&
                   routeSrc.Contains("ApproachPenultimateMismatch", StringComparison.Ordinal),
                "PreviewFieldApproach must surface native PathResultStatus and effective approach constraints.");

            string battlePreviewSrc = V065Code("src/HumankindLLMBridge/Orders/BattlePreviewOrders.cs");
            Assert(battlePreviewSrc.Contains("out var approachReason,out var approachMessage", StringComparison.Ordinal) &&
                   battlePreviewSrc.Contains("string.IsNullOrEmpty(approachReason)", StringComparison.Ordinal),
                "BattlePreviewOrders must forward PreviewFieldApproach's concrete reason and message.");

            string handlerSrc = V065Code("src/HumankindArena.Orchestrator/Tools/InspectionAndMetaToolHandler.cs");
            Assert(handlerSrc.Contains("preview.UnavailableReason?.StartsWith(Approach", StringComparison.Ordinal),
                "InspectionAndMetaToolHandler must still attach PlayerReadFeedback.Approach for concrete Approach* reasons.");

            // Behavioral formatting checks for concrete reasons vs fog-withheld fallback.
            var failDto = new BattlePreviewDto
            {
                Succeeded = false, IsValid = false,
                UnavailableReason = "ApproachFail",
                PathResultStatus = "Fail",
                ApproachStatus = FieldApproachStatus.NoPath,
                Message = "Approach path failed with native PathResultStatus=Fail (maxTurns=2, acceptHostileAtDestination=False)."
            };
            var (failCode, failText) = InspectionAndMetaToolHandler.FormatBattlePreviewFailure(failDto);
            Assert(failCode == "BattlePreviewUnavailable" &&
                   failText.Contains("PathResultStatus=Fail", StringComparison.Ordinal) &&
                   failText.Contains("UnavailableReason=`ApproachFail`", StringComparison.Ordinal) &&
                   failText.Contains("acceptHostileAtDestination=False", StringComparison.Ordinal),
                $"Concrete ApproachFail diagnostics must surface cleanly. Got:\n{failText}");

            var busyDto = new BattlePreviewDto
            {
                Succeeded = false, IsValid = false,
                RequestStatus = "AiSnapshotBusy",
                UnavailableReason = "AiSnapshotBusy",
                Message = "Player path request AiSnapshotBusy (transient AI snapshot lock contention). Retry shortly. No order sent."
            };
            var (_, busyText) = InspectionAndMetaToolHandler.FormatBattlePreviewFailure(busyDto);
            Assert(busyText.Contains("AiSnapshotBusy", StringComparison.Ordinal) &&
                   !busyText.Contains("PathResultStatus=", StringComparison.Ordinal),
                $"AiSnapshotBusy must surface lock contention without fabricating PathResultStatus. Got:\n{busyText}");
        });

        Run("T356 preview distinguishes native approach failure and dispatch failure",()=>
        {
            var r=new BattlePreviewDto{UnavailableReason="DispatchUnavailable",Message="Target resolution busy."};
            var busy=InspectionAndMetaToolHandler.FormatBattlePreviewFailure(r);
            Assert(busy.ErrorCode=="BattlePreviewDispatchUnavailable" && busy.Text.Contains("DispatchUnavailable")
                && !busy.Text.Contains("PathResultStatus=") && !busy.Text.Contains("map_route"),"Dispatch failure became route data.");
            r.UnavailableReason="ApproachFail";
            r.Message="Approach path failed.";
            var noResult=InspectionAndMetaToolHandler.FormatBattlePreviewFailure(r);
            Assert(!noResult.Text.Contains("map_route"),"Withheld path data was interpreted as a path result.");
            r.PathResultStatus="Fail";
            var failed=InspectionAndMetaToolHandler.FormatBattlePreviewFailure(r);
            Assert(failed.ErrorCode=="BattlePreviewUnavailable" && failed.Text.Contains("map_route") &&
                !failed.Text.Contains("DispatchUnavailable"),"Native path refusal was treated as a busy preview.");
        });

        Run("Cycle2A-3: ConstructibleLocked deduplicates repeated flag tokens (no 'ConstructionInsideBattle ConstructionInsideBattle')", () =>
        {
            Assert(QueueTool.FormatConstructibleFailureFlags("ConstructionInsideBattle", "ConstructionInsideBattle") == "ConstructionInsideBattle",
                "Identical FailureFlags and FullFailureFlags must collapse to one token.");
            Assert(QueueTool.FormatConstructibleFailureFlags("ConstructionInsideBattle ConstructionInsideBattle", "ConstructionInsideBattle") == "ConstructionInsideBattle",
                "Duplicate tokens inside a single string must also deduplicate.");
            Assert(QueueTool.FormatConstructibleFailureFlags("ConstructionInsideBattle, MissingTech", "ConstructionInsideBattle | LockedByCivic") == "ConstructionInsideBattle, MissingTech, LockedByCivic",
                "Distinct tokens across FailureFlags and FullFailureFlags must be preserved in order without duplicates.");
            Assert(QueueTool.FormatConstructibleFailureFlags("None", "EmpireWideConstructionFrozen") == "EmpireWideConstructionFrozen",
                "Sentinel 'None' must be stripped when another failure flag exists.");
            Assert(QueueTool.FormatConstructibleFailureFlags("None", "") == string.Empty &&
                   QueueTool.FormatConstructibleUnavailable("District_Test is unavailable.", null, "None") == "District_Test is unavailable.",
                "Empty/None flags must leave no trailing space.");

            // End-to-end check through MakeQueuePlan for ConstructibleLocked.
            var v = ExplicitQueueView();
            v.Settlements[0].AvailableConstructions.Add(new AvailableConstructionDto
            {
                DefinitionName = "Barracks",
                IsAvailable = false,
                IsPositionable = false,
                FailureFlags = "ConstructionInsideBattle",
                FullFailureFlags = "ConstructionInsideBattle"
            });
            try
            {
                QueueTool.MakeQueuePlan(v, "c1", new Dictionary<string, string>
                {
                    ["cityId"] = "791", ["op"] = "add", ["item"] = "Barracks"
                }, research: false);
                throw new InvalidOperationException("Locked construction unexpectedly succeeded.");
            }
            catch (QueueTool.QueueInputException ex)
            {
                Assert(ex.Code == "ConstructibleLocked" &&
                       ex.Message == "Barracks is unavailable. ConstructionInsideBattle" &&
                       !ex.Message.Contains("ConstructionInsideBattle ConstructionInsideBattle", StringComparison.Ordinal),
                    $"Expected single deduplicated flag in ConstructibleLocked message, got: {ex.Message}");
            }
        });

        Run("Cycle2A-4: LiveBattleCellPanel and LiveBattleChoices include observed BattleState and ViewerRole in BattleCellUnavailable", () =>
        {
            // (a) Battle in Deployment phase: battle:99:unit:88:targets goes through LiveBattleChoices.
            var v = TacticalView(1);
            var b = v.Military.ActiveBattles.Single();
            b.BattleState = b.ViewerTurn.BattleState = "Deployment";
            b.ViewerTurn.ViewerRole = "Attacker";
            int calls = 0;
            ToolProcessOutcome Read(EmpireCompleteHumanView view, int seat, int turn, string selector) =>
                LiveBattleCellPanel.ReadAsync(view, seat, turn, selector, null,
                    (_, _) => { calls++; return Task.FromResult<BattleCellResult?>(null); },
                    CancellationToken.None).GetAwaiter().GetResult();

            var depTargets = Read(v, 1, 127, "battle:99:unit:88:targets");
            Assert(!depTargets.Succeeded && depTargets.ErrorCode == "BattleCellUnavailable" && calls == 0 &&
                   depTargets.Feedback.Contains("BattleState=Deployment", StringComparison.Ordinal) &&
                   depTargets.Feedback.Contains("ViewerRole=Attacker", StringComparison.Ordinal),
                $"Deployment BattleCellUnavailable must include observed BattleState and ViewerRole. Got:\n{depTargets.Feedback}");

            // (b) Battle in ContenderRoundAcknowledge phase: battle:99:attacks:2:0 and battle:99:unit:88:1:0.
            b.BattleState = b.ViewerTurn.BattleState = BattlePhase.StateContenderRoundAcknowledge;
            b.ViewerTurn.ViewerRole = "Defender";
            var ackAttacks = Read(v, 1, 127, "battle:99:attacks:2:0");
            Assert(!ackAttacks.Succeeded && ackAttacks.ErrorCode == "BattleCellUnavailable" && calls == 0 &&
                   ackAttacks.Feedback.Contains("BattleState=ContenderRoundAcknowledge", StringComparison.Ordinal) &&
                   ackAttacks.Feedback.Contains("ViewerRole=Defender", StringComparison.Ordinal),
                $"ContenderRoundAcknowledge BattleCellUnavailable must include phase and role. Got:\n{ackAttacks.Feedback}");

            var ackUnit = Read(v, 1, 127, "battle:99:unit:999:1:0");
            Assert(!ackUnit.Succeeded && ackUnit.ErrorCode == "BattleCellUnavailable" && calls == 0 &&
                   ackUnit.Feedback.Contains("BattleState=ContenderRoundAcknowledge", StringComparison.Ordinal) &&
                   ackUnit.Feedback.Contains("ViewerRole=Defender", StringComparison.Ordinal),
                $"Single-cell BattleCellUnavailable must include observed BattleState and ViewerRole. Got:\n{ackUnit.Feedback}");

            var ackReject = Read(v, 1, 127, "battle:99:unit:88:1:0:via:1:0");
            Assert(!ackReject.Succeeded && ackReject.ErrorCode == "BattleCellUnavailable" && calls == 0 &&
                   ackReject.Feedback.Contains("BattleState=ContenderRoundAcknowledge", StringComparison.Ordinal) &&
                   ackReject.Feedback.Contains("ViewerRole=Defender", StringComparison.Ordinal),
                $"Reject() BattleCellUnavailable must include observed BattleState and ViewerRole. Got:\n{ackReject.Feedback}");

            // (c) Non-existent battle ID must not fabricate BattleState or ViewerRole.
            var unknownBattle = Read(v, 1, 127, "battle:9999:unit:88:targets");
            Assert(!unknownBattle.Succeeded && unknownBattle.ErrorCode == "BattleCellUnavailable" &&
                   !unknownBattle.Feedback.Contains("BattleState=", StringComparison.Ordinal) &&
                   !unknownBattle.Feedback.Contains("ViewerRole=", StringComparison.Ordinal),
                $"Unknown battle must not emit phase/role context. Got:\n{unknownBattle.Feedback}");

            // (d) Seat mismatch or foreign ViewerTurn must never disclose another seat's role or state.
            var wrongSeat = Read(v, 2, 127, "battle:99:unit:88:targets");
            Assert(!wrongSeat.Succeeded && !wrongSeat.Feedback.Contains("BattleState=", StringComparison.Ordinal) &&
                   !wrongSeat.Feedback.Contains("ViewerRole=", StringComparison.Ordinal),
                $"Wrong seat must never receive observed battle context. Got:\n{wrongSeat.Feedback}");

            b.ViewerTurn.EmpireIndex = 2;
            var foreignTurn = Read(v, 1, 127, "battle:99:unit:88:targets");
            Assert(!foreignTurn.Succeeded &&
                   foreignTurn.Feedback.Contains("BattleState=ContenderRoundAcknowledge", StringComparison.Ordinal) &&
                   foreignTurn.Feedback.Contains("ViewerRole=unknown", StringComparison.Ordinal) &&
                   !foreignTurn.Feedback.Contains("ViewerRole=Defender", StringComparison.Ordinal),
                $"ViewerTurn belonging to another seat must report ViewerRole=unknown. Got:\n{foreignTurn.Feedback}");
        });

        Run("Cycle2A-5: Pure-forwarding P1 cleanups (typed EndGameConditionType, dynamic UnitSpawnType enum, no magic -3 telegram window)", () =>
        {
            string endGameSrc = V065Code("src/HumankindLLMBridge/Extractors/EndGameFacts.cs");
            Assert(endGameSrc.Contains("Enum.TryParse(c.TypeName, false, out EndGameConditionType conditionType)", StringComparison.Ordinal) &&
                   endGameSrc.Contains("conditionType == EndGameConditionType.TurnLimit", StringComparison.Ordinal) &&
                   !endGameSrc.Contains("IndexOf(TurnLimit", StringComparison.Ordinal),
                "EndGameFacts.ShouldSuppressDisabledTurnLimit must rely strictly on typed EndGameConditionType, not substring IndexOf.");

            string spawnSrc = V065Code("src/HumankindLLMBridge/Extractors/SettlementSpawnFacts.cs");
            Assert(spawnSrc.Contains("Enum.GetValues(typeof(UnitSpawnType))", StringComparison.Ordinal) &&
                   spawnSrc.Contains("UnitSpawnType.None", StringComparison.Ordinal) &&
                   spawnSrc.Contains("UnitSpawnType.Count", StringComparison.Ordinal) &&
                   spawnSrc.Contains("Enum.IsDefined(typeof(UnitSpawnType), spawnType)", StringComparison.Ordinal) &&
                   !spawnSrc.Contains("UnitSpawnType.Land, UnitSpawnType.Maritime, UnitSpawnType.Air, UnitSpawnType.Missile", StringComparison.Ordinal),
                "SettlementSpawnFacts must enumerate UnitSpawnType dynamically excluding None/Count.");

            string stateCoreSrc = V065Code("src/HumankindLLMBridge/Extractors/StateExtractorCore.cs");
            Assert(stateCoreSrc.Contains("DiplomaticTelegramBus.GetTelegramsForEmpire(me.EmpireIndex, knownEmpires, 0)", StringComparison.Ordinal) &&
                   !stateCoreSrc.Contains("gameSnap.Turn - 3", StringComparison.Ordinal),
                "StateExtractorCore must not hardcode a magic Turn - 3 telegram truncation window.");
        });
    }
}
