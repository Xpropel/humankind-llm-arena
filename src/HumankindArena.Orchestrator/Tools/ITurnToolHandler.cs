using System.Diagnostics;
using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial record ToolProcessOutcome(
    bool Succeeded,
    string Feedback,
    List<(GameActionCommandDto Cmd, GameActionResultDto Res)> AuditedActions,
    EmpireCompleteHumanView UpdatedView,
    string ErrorCode = "",
    string TargetKey = "");

public interface ITurnToolHandler
{
    IReadOnlyList<string> HandledTools { get; }

    Task<ToolProcessOutcome> ExecuteAsync(
        ToolSessionContext ctx,
        LlmToolCall call,
        ToolSpec spec,
        Dictionary<string, string> args,
        EmpireCompleteHumanView view,
        CancellationToken ct);
}

/// <summary>
/// Shared per-empire, per-turn execution context passed to modular ITurnToolHandler implementations.
/// Centralizes bridge dispatch, hot-path map disk sync policy, cardinality tracking, and
/// failure/recovery ledger population for next-turn UnrecoverableRejections feedback.
/// </summary>
public sealed class ToolSessionContext
{
    public int Turn { get; }
    public int EmpireIndex { get; }
    public string EnglishEmpireName { get; set; } = string.Empty;
    public int CurrentRoundIndex { get; set; }
    internal InterruptedTool? InFlight { get; set; }
    public ArenaMatchConfig Config { get; }
    public BridgeApiClient Bridge { get; }
    public ManualRepository Manuals { get; }
    public MatchTelemetryRecorder Recorder { get; }
    /// <summary>Optional directory strictly holding offline trial/view sidecars (e.g. tech-tree.json, live-rules.json).</summary>
    public string? OfflineSidecarDirectory { get; set; }
    public IReadOnlyDictionary<int, (int EraStarsCount, int EraStarsRequired)>? PublicFameEraStars { get; private set; }
    internal const string NoLiveView = "ERROR [SnapshotUnavailable] Current player snapshot unavailable. No command submitted. Retry the read.";
    internal bool LastRefreshFailed { get; private set; }
    public bool NeedsFreshViewBeforeNextMutation { get; set; }
    internal bool AfterReady { get; set; }
    // Rendering only. Authorization belongs to PlayerReplyScope and the dispatch guards.
    internal bool ReplyOnlyGuidance { get; set; }

    internal void MarkRefreshFailed()
    {
        ObserveQuietInbox(null);
        LastRefreshFailed = true;
        NeedsFreshViewBeforeNextMutation = true;
    }
    private volatile bool expired;
    internal bool TurnAdvanced => expired;
    internal int? InactiveFrame { get; private set; }
    internal bool InputClosed => expired || InactiveFrame.HasValue;
    internal string StopMessage => InactiveFrame.HasValue ? "No further input after loss of control of this seat." : OldTurn;
    internal const string OldTurn = "The previous turn ended while this reply was in flight. No further orders were sent.";
    private PlayerCounters? _lastCounters;
    private readonly BuyoutForecast _buyoutForecast=new();
    private readonly NegotiationUpdates _terms=new();
    private readonly ParticipantUpdates _reports=new();
    public IncomingDemandProjector? DemandProjector { get; }

    public HashSet<string> SucceededOnceGlobal { get; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> SucceededOnceTargets { get; } = new(StringComparer.OrdinalIgnoreCase);
    public bool SpatialStateMutatedThisTurn { get; set; }

    // v0.6.7 (O-H4): serializes live-view refreshes for this empire/turn. Parallel read-only tool batches
    // (battle_preview / map_route / map_hex / view_panel) may fail at the SAME instant and each request a
    // RefreshViewAfterMutationAsync; the refresh mutates shared per-empire objects (preserved ExploredHexTiles DTOs,
    // DemandProjector scratch, QueuedTilesBySettlement snapshot, SpatialStateMutatedThisTurn) that are NOT safe to
    // write from two threads. The gate makes the "refresh on failure" path behave exactly like a serialized mutation.
    private readonly SemaphoreSlim _refreshGate = new(1, 1);

    // v0.6.7 (O-H4): immutable snapshot of the queued-tile map. SyncQueuedTilesFromView builds a brand-new dictionary
    // and swaps this reference under _queuedTilesSync; readers therefore never observe a half-cleared dictionary and
    // no thread ever Clear()s + refills a dictionary another thread is enumerating.
    private Dictionary<ulong, HashSet<int>> _queuedTilesBySettlement = new();
    private readonly object _queuedTilesSync = new();

    // Tracks failed (ToolName:TargetKey) -> concise diagnostic; cleared automatically if a subsequent call to the same target succeeds!
    private readonly Dictionary<string, string> _unresolvedRejectionsByScope = new(StringComparer.OrdinalIgnoreCase);
    private readonly RouteReadHistory _routeFailures = new();
    internal bool RememberRoute(LlmToolCall call, EmpireCompleteHumanView? input, ToolProcessOutcome result, ToolCallAuditLine? row) =>
        _routeFailures.Observe(_unresolvedRejectionsByScope, this, call, input, result, row);

    // Patrol #108 (FB#69) + Patrol #111 (FB#87) + Patrol #112 (FB#94/#95): Tracks turn-start / already-reported
    // simultaneous multiplayer state (wars, incoming ransacks, participant sieges, Era unlock, own armies, and
    // city/economy baselines) so mid-turn rival battles/declarations/ransacks immediately alert the viewer!
    private readonly HashSet<int> _knownWarEmpires = new();
    private readonly HashSet<string> _knownIncomingDemandKeys = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<int> _knownOtherHasDemandEmpires = new();
    private readonly HashSet<string> _knownIncomingRansackKeys = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<ulong, string> _knownParticipantSieges = new();
    private readonly Dictionary<ulong, string> _knownActiveBattleStates = new();
    private readonly Dictionary<ulong, (int Col, int Row, string Str, int? Units)> _knownOwnArmies = new();
    private readonly Dictionary<ulong, int> _knownThirdPartyBorrowedArmies = new();
    private readonly CultureAvailabilityWatch _cultureList=new();
    private bool? _knownNextEraUnlocked;
    private readonly TurnEconomicChanges _economicChanges = new();
    private OwnArmyMembership? _priorMembership;
    private bool _midTurnBaselineSeeded;

    public ToolSessionContext(
        int turn,
        int empireIndex,
        ArenaMatchConfig config,
        BridgeApiClient bridge,
        ManualRepository manuals,
        MatchTelemetryRecorder recorder,
        IReadOnlyDictionary<int, (int EraStarsCount, int EraStarsRequired)>? publicFameEraStars = null,
        IncomingDemandProjector? demandProjector = null)
    {
        Turn = turn;
        EmpireIndex = empireIndex;
        Config = config;
        Bridge = bridge;
        Manuals = manuals;
        Recorder = recorder;
        PublicFameEraStars = publicFameEraStars;
        DemandProjector = demandProjector;
    }

    public bool ShouldSyncMapOnEveryMutation =>
        string.Equals(Config.MapDiskSyncMode, "EveryMutation", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Snapshot of "settlement GUID -> tile indices already queued in its construction queue" for this turn.
    /// v0.6.7 (O-H4): the backing dictionary is replaced (never mutated in place) so concurrent readers from a parallel
    /// read-only tool batch can enumerate it safely while a refresh swaps in a newer snapshot.
    /// </summary>
    public Dictionary<ulong, HashSet<int>> QueuedTilesBySettlement
    {
        get
        {
            lock (_queuedTilesSync)
                return _queuedTilesBySettlement;
        }
    }

    public bool ShouldSyncMapAtTurnStart =>
        string.Equals(Config.MapDiskSyncMode, "TurnStartAndEnd", StringComparison.OrdinalIgnoreCase) ||
        ShouldSyncMapOnEveryMutation;

    public bool ShouldSyncMapAtTurnEnd =>
        !string.Equals(Config.MapDiskSyncMode, "Disabled", StringComparison.OrdinalIgnoreCase);

    public void RecordToolOutcomeForRejectionFeedback(string toolName, string targetKey, bool succeeded, string errorCode, string feedback)
    {
        string scope = string.IsNullOrWhiteSpace(targetKey) ? toolName : $"{toolName}({targetKey})";
        bool isPending = string.Equals(errorCode, "PendingOrUnverified", StringComparison.OrdinalIgnoreCase);
        if (succeeded && !isPending)
        {
            _unresolvedRejectionsByScope.Remove(scope);
            return;
        }

        // Ignore transient cardinality/max-calls meta errors; keep actionable domain/engine rejections
        if (errorCode is "MaxCallsExceeded" or "OncePerTurnLimit" or "OncePerTargetLimit" or "MandatoryDecisionsPending")
            return;

        string firstLine = (feedback ?? string.Empty).Split('\n')[0].Trim();
        if (firstLine.Length > 180)
            firstLine = firstLine[..177] + "...";

        _unresolvedRejectionsByScope[scope] = $"[{errorCode} @ {scope}] {firstLine}";
    }

    internal const string InvalidBatch="InvalidToolBatch";
    internal const string BatchNotice="["+InvalidBatch+"] A previous batch failed validation before dispatch. No calls in it ran.";
    private (long Sequence,int Phase,int Round) _lastRejectedBatch;

    internal static bool IsRejectedBatch(EmpireCompleteHumanView? input,ToolProcessOutcome result,
        bool expiredAfterReady,string? localBatchError)=>
        input==null && !expiredAfterReady && localBatchError!=null &&
        localBatchError.StartsWith("ERROR ["+InvalidBatch+"] ",StringComparison.Ordinal) &&
        localBatchError.Contains("No calls executed.",StringComparison.Ordinal) &&
        result is {Succeeded:false,ErrorCode:InvalidBatch,TargetKey:"",ReadAlert:null,TurnAlert:null,
            AuditedActions.Count:0} && result.Feedback==localBatchError;

    // The session owns this marker. Do not use a rejected function name as a scope.
    // An invalid sequence still cannot contribute arbitrary names to the next prompt.
    internal bool RecordBatchRejection(long sequence,int phase,int round,EmpireCompleteHumanView? input,ToolProcessOutcome result,
        bool expiredAfterReady,string? localBatchError)
    {
        if(!IsRejectedBatch(input,result,expiredAfterReady,localBatchError))return false;
        if(sequence>_lastRejectedBatch.Sequence && phase>0 && round>0)_lastRejectedBatch=(sequence,phase,round);
        return true;
    }

    // A later valid envelope resolves the format issue, including a terminal-only batch.
    // It is not evidence that any requested action or any other failed tool succeeded.
    internal void ClearBatchRejection(LlmCallAuditRecord call)
    {
        var previous=_lastRejectedBatch;
        if(previous.Sequence>0 && call is {Succeeded:true,ParseSucceeded:true,ReturnedToolDigests:{Length:>0}} &&
            call.CallSequence>previous.Sequence && call.EmpireIndex==EmpireIndex && call.Turn==Turn &&
            call.SubPhase==previous.Phase && call.SubPhaseIndex==previous.Phase && call.Round>previous.Round &&
            call.PhaseKind==(previous.Phase==1?"Interactive":"WakeUp"))
            _lastRejectedBatch=default;
    }

    public List<string> CollectTopUnrecoverableRejections(int maxItems = 5)
    {
        var unresolved=_unresolvedRejectionsByScope.Values.Take(maxItems).ToList();
        if(_lastRejectedBatch.Sequence>0 && unresolved.Count<maxItems)unresolved.Add(BatchNotice);
        return unresolved;
    }

    public async Task<GameActionResultDto> DispatchSingleBridgeCommandAsync(GameActionCommandDto cmd, CancellationToken ct)
    {
        if (InputClosed)return new GameActionResultDto { ActionId=cmd.ActionId, ActionType=cmd.ActionType,
            Succeeded=false, OrderResponse=InactiveFrame.HasValue?"SeatNoLongerActive":"TurnAdvanced", Message=StopMessage };
        if (string.IsNullOrWhiteSpace(cmd.ActionId) || string.IsNullOrWhiteSpace(cmd.ActionType))
            return new GameActionResultDto { ActionId=cmd.ActionId, ActionType=cmd.ActionType,
                Succeeded=false, OrderResponse="InvalidCommand", Message="Missing order identity. No order sent." };
        var request = new GameActionBatchRequest { ExpectedTurn=Turn, Commands=new() { cmd } };
        var sw = Stopwatch.StartNew();
        ct.ThrowIfCancellationRequested();
        InFlight?.Dispatched(cmd);
        var response=await Bridge.ExecuteActionsAsync(EmpireIndex,request,ct);
        sw.Stop();
        // Only the exact ticket for this seat, turn and single submitted command
        // can supply status, flags or evidence. No positional or last-item fallback.
        if (!PlayerViewBoundary.Matches(EmpireIndex,request,response) ||
            response.Results is not [var result] || result.ActionId!=cmd.ActionId ||
            result.ActionType!=cmd.ActionType || string.IsNullOrWhiteSpace(result.OrderResponse))
            throw new InvalidDataException("Unbound order reply. Do not resubmit.");
        InFlight?.Received(cmd,result);
        result.RoundTripMs=sw.Elapsed.TotalMilliseconds;
        return result;
    }

    internal static bool UnresolvedTransport(Exception ex, CancellationToken ct) =>
        !ct.IsCancellationRequested && ex is HttpRequestException or InvalidDataException or IOException
            or System.Text.Json.JsonException or OperationCanceledException or TimeoutException;

    // The HTTP request may have reached the game before the connection failed.
    // Keep caller cancellation intact. A failed observation blocks follow-up writes.
    internal async Task<EmpireCompleteHumanView> ObserveUncertainSubmissionAsync(EmpireCompleteHumanView view,CancellationToken ct)
    {
        MarkRefreshFailed();
        try { return await RefreshViewAfterMutationAsync(view,true,true,ct); }
        catch (Exception e) when (UnresolvedTransport(e,ct))
        {
            MarkRefreshFailed();
            return view;
        }
    }

    public Task<EmpireCompleteHumanView> RefreshViewAfterMutationAsync(
        EmpireCompleteHumanView previous,
        bool includeHexes,
        bool isSpatialMutation,
        CancellationToken ct,
        int settleDelayMs = 140) =>
        RefreshViewAfterMutationAsync(previous,includeHexes,isSpatialMutation,ct,settleDelayMs,null);

    // Only used by a previously submitted manual end_round. The boundary
    // view can validate that receipt, but is never merged into this turn.
    internal async Task<EmpireCompleteHumanView> RefreshViewAfterMutationAsync(
        EmpireCompleteHumanView previous,bool includeHexes,bool isSpatialMutation,
        CancellationToken ct,int settleDelayMs,Action<EmpireCompleteHumanView>? observeBoundary)
    {
        // v0.6.7 (O-H4): a parallel read-only batch can produce several simultaneous failures, each requesting a live
        // refresh. Serialize the whole refresh (settle delay + bridge view fetch + shared-state merge) so no two threads
        // ever write the preserved ExploredHexTiles objects / queued-tile snapshot concurrently.
        await _refreshGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if(InputClosed)return previous;
            // In 15-FPS ZeroRender (~66.7ms/frame), allow 2 Unity frames so AISynchronizationController
            // flushes updated Simulation state (army steps, specialist workplaces, affinity modes) into AISnapshots.
            if (settleDelayMs > 0)
                await Task.Delay(settleDelayMs, ct);

            // A compact response carries no live visibility mask. Do not mix it with an older map
            // in a model session: a move, treaty or lost settlement may have revoked vision.
            if (PlayerViewBoundary.SupportsLiveOrders(previous.Meta.BridgeVersion)) includeHexes = true;
            var after = await Bridge.ReadToolRefreshAsync(EmpireIndex,includeHexes,ct,previous);
            // v0.6.8 (V67-M3): if the live fetch returned null, return the shared snapshot untouched instead of running
            // in-place mutators (PruneBridgeV063ZombieSieges / InjectIncomingDemands) on `previous`.
            if (PlayerViewBoundary.NextTurnAfterReady(previous,after,EmpireIndex,Turn,AfterReady))
            {
                expired=true;
                MarkRefreshFailed();
                observeBoundary?.Invoke(after!);
                return previous;
            }
            LastRefreshFailed = after == null || after.Meta.SandboxFrame < previous.Meta.SandboxFrame ||
                (includeHexes && !after.Map.HexTilesIncluded);
            if (after == null || LastRefreshFailed)
            {
                ObserveQuietInbox(null);
                NeedsFreshViewBeforeNextMutation = true;
                return previous;
            }
            if (PlayerViewBoundary.LiveOwnerConflict(previous,after))
            {
                MarkRefreshFailed();
                return previous;
            }
            if (!PlayerViewBoundary.SameFrameScope(previous, after) || after.Meta.EmpireIndex != EmpireIndex || after.Meta.Turn != Turn)
                throw new InvalidDataException("Player or turn changed during the live refresh. No snapshot was merged.");
            if (previous.Meta.IsAlive && !after.Meta.IsAlive &&
                PlayerViewBoundary.SupportsLiveOrders(previous.Meta.BridgeVersion))
            {
                // A participant snapshot may stop input. Only the operator's
                // overview and control register can waive a ready order.
                InactiveFrame=after.Meta.SandboxFrame;
                MarkRefreshFailed();
                return previous;
            }
            NeedsFreshViewBeforeNextMutation = false;
            PreserveExploredHexesIfOmitted(previous, after);
            EnginePanelInspector.PruneBridgeV063ZombieSieges(after);
            DemandProjector?.UpdateFromOutboundView(EmpireIndex, after);
            DemandProjector?.InjectIncomingDemands(EmpireIndex, after);
            PublicFameEraStars = PlayerCounters.LiveStandings(after);
            SyncQueuedTilesFromView(after);

            if (isSpatialMutation)
            {
                SpatialStateMutatedThisTurn = true;
                if (ShouldSyncMapOnEveryMutation)
                {
                    LiveMapDatabase.SyncEmpirePlayerMap(Recorder.RunDirectory, after);
                }
            }
            return after;
        }
        finally
        {
            _refreshGate.Release();
        }
    }

    public static void PreserveExploredHexesIfOmitted(EmpireCompleteHumanView before, EmpireCompleteHumanView after)
    {
        // v0.6.7 (O-H3/O-H4): defensive null handling — this helper runs from background refresh threads on views
        // whose Map payload may be partially populated by an includeHexes=false refresh.
        if (before?.Map == null || after?.Map == null || after.Map.HexTilesIncluded || !PlayerViewBoundary.SameFrameScope(before, after))
            return;
        if (before.Map.ExploredHexTiles == null || before.Map.ExploredHexTiles.Count == 0)
            return;
        if (after.Map.ExploredHexTiles != null && after.Map.ExploredHexTiles.Count > 0)
            return;

        // v0.6.8 (V67-M3): clone the tile list and shallow-clone any modified HexTileCompleteState instead of mutating
        // `before.Map.ExploredHexTiles` in place, so concurrent parallel read-only tasks never observe torn mutations.
        var preserved = new List<HexTileCompleteState>(before.Map.ExploredHexTiles.Count);
        // Patrol #125 (FB#12): keep preserved hex VisibleArmyGuid reconciled with refreshed live army lists
        // so mid-turn simultaneous moves never leave stale army occupancy on old turn-start tiles.
        if (after.Military != null)
        {
            var liveArmyGuidByTile = new Dictionary<int, ulong>();
            if (after.Military.OwnArmies != null)
                foreach (var a in after.Military.OwnArmies)
                    if (a != null && a.TileIndex >= 0) liveArmyGuidByTile[a.TileIndex] = a.ArmyGuid;
            if (after.Military.VisibleForeignArmies != null)
                foreach (var fa in after.Military.VisibleForeignArmies)
                    if (fa != null && fa.TileIndex >= 0 && !liveArmyGuidByTile.ContainsKey(fa.TileIndex))
                        liveArmyGuidByTile[fa.TileIndex] = fa.ArmyGuid;
            foreach (var hx in before.Map.ExploredHexTiles)
            {
                if (hx == null) continue;
                ulong liveGuid = liveArmyGuidByTile.TryGetValue(hx.TileIndex, out ulong foundGuid) ? foundGuid : 0UL;
                preserved.Add(hx.VisibleArmyGuid == liveGuid ? hx : ShallowCloneHexWithVisibleArmyGuid(hx, liveGuid));
            }
        }
        else
        {
            preserved.AddRange(before.Map.ExploredHexTiles);
        }
        after.Map.ExploredHexTiles = preserved;
    }

    private static HexTileCompleteState ShallowCloneHexWithVisibleArmyGuid(HexTileCompleteState hx, ulong visibleArmyGuid) =>
        new()
        {
            TileIndex = hx.TileIndex,
            Column = hx.Column,
            Row = hx.Row,
            TerritoryIndex = hx.TerritoryIndex,
            VisibilityState = hx.VisibilityState,
            Biome = hx.Biome,
            TerrainType = hx.TerrainType,
            Elevation = hx.Elevation,
            RidgeBitmask = hx.RidgeBitmask,
            IsWater = hx.IsWater,
            HasRiver = hx.HasRiver,
            IsChokePoint = hx.IsChokePoint,
            HigherThanNeighbours = hx.HigherThanNeighbours,
            MovementType = hx.MovementType,
            MovementCost = hx.MovementCost,
            NodeFlags = hx.NodeFlags,
            BaseFims = hx.BaseFims,
            LandmarkName = hx.LandmarkName,
            PoiName = hx.PoiName,
            NaturalWonderName = hx.NaturalWonderName,
            DistrictName = hx.DistrictName,
            ResourceDepositIndex = hx.ResourceDepositIndex,
            ResourceDepositName = hx.ResourceDepositName,
            CollectibleIndex = hx.CollectibleIndex,
            VisibleArmyGuid = visibleArmyGuid,
            VisibleSquadronGuid = hx.VisibleSquadronGuid,
            BattleUnitIndex = hx.BattleUnitIndex,
            BorderDistance = hx.BorderDistance,
            Neighbors = hx.Neighbors
        };

    public void SyncQueuedTilesFromView(EmpireCompleteHumanView view)
    {
        // v0.6.7 (O-H4): build the snapshot off to the side and atomically swap the reference (never Clear()+fill the
        // shared dictionary in place — that could throw "Collection was modified" for a concurrent reader and let two
        // parallel refreshes interleave their writes).
        if (view?.Settlements == null)
            return;
        var next = new Dictionary<ulong, HashSet<int>>(view.Settlements.Count);
        foreach (var s in view.Settlements)
        {
            var set = new HashSet<int>();
            foreach (var q in s.ConstructionQueue)
            {
                if (q.TargetTileIndex >= 0)
                    set.Add(q.TargetTileIndex);
            }
            next[s.SettlementGuid] = set;
        }
        lock (_queuedTilesSync)
            _queuedTilesBySettlement = next;
    }

    /// <summary>Patrol #108 (FB#69): Records turn-start wars, incoming ransacks, and city Industry/Stability baselines.</summary>
    public void SeedMidTurnAlertBaseline(EmpireCompleteHumanView? view)
    {
        if (view == null) return;
        _lastCounters = PlayerCounters.Read(view);
        _buyoutForecast.Seed(view,EmpireIndex,Turn);
        _terms.Seed(view);
        _reports.Seed(view);
        _cultureList.Seed(view,EmpireIndex,Turn);
        PublicFameEraStars = PlayerCounters.LiveStandings(view, PublicFameEraStars);
        _knownWarEmpires.Clear();
        _knownIncomingDemandKeys.Clear();
        _knownOtherHasDemandEmpires.Clear();
        _knownIncomingRansackKeys.Clear();
        _knownParticipantSieges.Clear();
        _knownOwnArmies.Clear();
        if (view.Military?.OwnArmies != null)
        {
            foreach (var a in view.Military.OwnArmies)
                _knownOwnArmies[a.ArmyGuid] = (a.Column, a.Row, ViewerUnitFacts.Measure(a.CombatStrengthExact,a.CombatStrength), a.Units?.Count);
        }
        TrackThirdPartyBorrowedArmies(view);
        _priorMembership=OwnArmyMembership.Capture(view,EmpireIndex,Turn);
        if (view.Diplomacy?.MajorRelations != null)
        {
            foreach (var r in view.Diplomacy.MajorRelations)
            {
                if (r.IsAtWar==true || string.Equals(r.DiplomaticState, "War", StringComparison.OrdinalIgnoreCase))
                    _knownWarEmpires.Add(r.OtherEmpireIndex);
                if (HasOtherHasDemandLock(r))
                    _knownOtherHasDemandEmpires.Add(r.OtherEmpireIndex);
            }
        }
        if (view.Diplomacy?.Demands != null)
        {
            foreach (var d in view.Diplomacy.Demands)
            {
                if (d != null && d.TargetEmpireIndex == EmpireIndex && d.InitiatorEmpireIndex >= 0)
                    _knownIncomingDemandKeys.Add(BuildIncomingDemandTrackingKey(d));
            }
        }
        if (view.Military?.ActiveRansacks != null)
        {
            foreach (var rk in view.Military.ActiveRansacks.Where(ActionAvailabilityEvaluator.IsAllocatedRansack))
            {
                if (rk.TargetEmpireIndex == EmpireIndex)
                    _knownIncomingRansackKeys.Add($"{rk.ArmyGuid}@{rk.TileIndex}");
            }
        }
        if (view.Military?.ActiveSieges != null)
        {
            foreach (var sg in view.Military.ActiveSieges)
            {
                if (sg != null && sg.BattleGuid != 0UL &&
                    BridgeViewerSafetyRules.CanExposeSiegeFullFields(sg.ViewerRole) &&
                    !(string.Equals(sg.SiegeState, "Assault", StringComparison.OrdinalIgnoreCase) &&
                      sg.CanLaunchAssault==false && sg.CanLaunchSortie==false &&
                      !(view.Military.ActiveBattles?.Any(b => b.BattleGuid == sg.BattleGuid && !b.IsFinished) ?? false)))
                {
                    _knownParticipantSieges[sg.BattleGuid] = MapIdentity.Name(sg.SettlementName, $"Settlement_{sg.SettlementGuid}");
                }
            }
        }
        _knownActiveBattleStates.Clear();
        foreach (var b in MandatoryDecisionService.GetBattleHardLockBattles(view))
        {
            if (b != null && b.BattleGuid != 0UL)
                _knownActiveBattleStates[b.BattleGuid] = b.BattleState ?? string.Empty;
        }
        _knownNextEraUnlocked = view.EraAndCulture?.IsNextEraUnlocked;
        _economicChanges.Seed(view,EmpireIndex,Turn);
        _midTurnBaselineSeeded = true;
    }

    /// <summary>
    /// Patrol #112 (FB#94/#95): Synchronizes the tracked own-army baseline after a self-initiated order that
    /// legitimately removes/merges/consumes an own army (e.g. disband, merge, settler_found, battle_command)
    /// so self-caused removals are never mislabeled as simultaneous rival destruction.
    /// </summary>
    public void SyncOwnArmyBaseline(EmpireCompleteHumanView? view)
    {
        if (view?.Military?.OwnArmies == null) return;
        _knownOwnArmies.Clear();
        foreach (var a in view.Military.OwnArmies)
            _knownOwnArmies[a.ArmyGuid] = (a.Column, a.Row, ViewerUnitFacts.Measure(a.CombatStrengthExact,a.CombatStrength), a.Units?.Count);
        TrackThirdPartyBorrowedArmies(view);
        _priorMembership=OwnArmyMembership.Capture(view,EmpireIndex,Turn);
    }

    private void TrackThirdPartyBorrowedArmies(EmpireCompleteHumanView? view)
    {
        _knownThirdPartyBorrowedArmies.Clear();
        if (view?.Economy?.MercenaryInfos == null) return;
        foreach (var m in view.Economy.MercenaryInfos)
        {
            if (m != null && m.ArmyGuid != 0UL &&
                m.BattleThirdPartyReinforcement == true &&
                m.RenterEmpireIndex == EmpireIndex &&
                m.LenderEmpireIndex != EmpireIndex)
            {
                _knownThirdPartyBorrowedArmies[m.ArmyGuid] = m.LenderEmpireIndex;
            }
        }
    }

    /// <summary>
    /// Patrol #108 (FB#69) + Patrol #111 (FB#87) + Patrol #112 (FB#94/#95): Detects simultaneous mid-turn Wars,
    /// foreign Ransacks, Siege resolutions, Era unlocks, and destroyed Own Armies (human UI parity).
    /// </summary>
    public string BuildSimultaneousMidTurnAlertIfChanged(EmpireCompleteHumanView? after, bool suppressOwnArmyLossAlert = false) =>
        BuildMidTurnAlert(after,suppressOwnArmyLossAlert,null);

    internal void ObserveQuietInbox(EmpireCompleteHumanView? view) =>
        _reports.ObserveInbox(view,EmpireIndex,Turn);

    internal string BuildMidTurnAlert(EmpireCompleteHumanView? after,bool suppressOwnArmyLossAlert,TurnEconomicChanges.Completed? order)
    {
        if (after == null || !_midTurnBaselineSeeded)
        {
            ObserveQuietInbox(null);
            return string.Empty;
        }
        var alerts = new List<string>();
        _terms.Update(after,alerts);
        _reports.Observe(after,alerts);
        _cultureList.Observe(after,EmpireIndex,Turn,alerts);
        var live = PlayerCounters.Read(after);
        if (_lastCounters is { } before && before != live)
            alerts.Add("- **Updated this turn** " + live.ChangesFrom(before));
        _lastCounters = live;
        _buyoutForecast.Observe(after,EmpireIndex,Turn,alerts);

        var liveMembership=OwnArmyMembership.Capture(after,EmpireIndex,Turn);
        if (after.Military?.OwnArmies != null)
        {
            var liveOwnIds = after.Military.OwnArmies.Select(a => a.ArmyGuid).ToHashSet();
            if (!suppressOwnArmyLossAlert && _knownOwnArmies.Count > 0)
            {
                var lost = new List<string>();
                var loanedOut = new List<string>();
                var returnedLoans = new List<string>();
                var removedIds = new List<ulong>();
                foreach (var kv in _knownOwnArmies)
                {
                    if (liveOwnIds.Contains(kv.Key)) continue;
                    removedIds.Add(kv.Key);
                    string unitsText = kv.Value.Units.HasValue ? $"{kv.Value.Units.Value}" : "unknown";
                    var matchingLoan = after.Economy?.MercenaryInfos?
                        .Where(m => m != null && m.ArmyGuid == kv.Key &&
                                    m.BattleThirdPartyReinforcement == true &&
                                    m.LenderEmpireIndex == EmpireIndex &&
                                    m.RenterEmpireIndex != EmpireIndex)
                        .Take(2).ToList();
                    if (matchingLoan is { Count: 1 })
                    {
                        var loan = matchingLoan[0];
                        string renter = loan.RenterEmpireIndex >= 0 ? $"E{loan.RenterEmpireIndex}" : "another empire";
                        loanedOut.Add($"Army `{kv.Key}` @ ({kv.Value.Col},{kv.Value.Row}) [Str=`{kv.Value.Str}`, Units=`{unitsText}`] -> loaned to {renter}");
                        continue;
                    }
                    if (_knownThirdPartyBorrowedArmies.TryGetValue(kv.Key, out int lenderIdx))
                    {
                        bool seenBackWithLender = lenderIdx >= 0 &&
                            after.Military.VisibleForeignArmies?.Any(f => f != null && f.ArmyGuid == kv.Key && f.OwnerEmpireIndex == lenderIdx) == true;
                        if (seenBackWithLender)
                            returnedLoans.Add($"Army `{kv.Key}` (previously at ({kv.Value.Col},{kv.Value.Row})) -> returned to lender E{lenderIdx}");
                        else
                        {
                            string lenderLabel = lenderIdx >= 0 ? $"E{lenderIdx}" : "its lender";
                            returnedLoans.Add($"Army `{kv.Key}` (previously at ({kv.Value.Col},{kv.Value.Row})) -> left your control after 3rd-party battle loan (lender {lenderLabel}; check battle result to confirm survival)");
                        }
                        continue;
                    }
                    if(matchingLoan is not {Count:>0} && _priorMembership?.Retained(liveMembership,kv.Key) is string retained){
                        alerts.Add("- **[OWN ARMY MEMBERS RELOCATED]** "+retained);
                        continue;
                    }
                    lost.Add($"Army `{kv.Key}` @ ({kv.Value.Col},{kv.Value.Row}) [Str=`{kv.Value.Str}`, Units=`{unitsText}`]");
                }
                foreach (ulong id in removedIds) _knownOwnArmies.Remove(id);
                if (lost.Count > 0 || loanedOut.Count > 0 || returnedLoans.Count > 0)
                {
                    string liveStr = ViewerUnitFacts.TotalStrength(after.Military.OwnArmies);
                    string upkeepText = after.Economy != null
                        ? TreasuryReading.Stock(TreasuryReading.Upkeep(after.Economy))
                        : "unknown";
                    if (loanedOut.Count > 0)
                        alerts.Add($"- **[3rd-party battle loan]**: {string.Join("; ", loanedOut)} temporarily transferred as a 3rd-party battle reinforcement (not destroyed). Live `OwnArmies={after.Military.OwnArmies.Count}` (`TotalStrength={liveStr}`, `UnitUpkeep={upkeepText}/t`).");
                    if (returnedLoans.Count > 0)
                        alerts.Add($"- **[3rd-party battle loan]**: {string.Join("; ", returnedLoans)} (not flagged as a destroyed own army). Live `OwnArmies={after.Military.OwnArmies.Count}` (`TotalStrength={liveStr}`, `UnitUpkeep={upkeepText}/t`).");
                    if (lost.Count > 0)
                        alerts.Add($"- **[LIVE SIMULTANEOUS-TURN OWN ARMY LOST ALERT]**: {string.Join("; ", lost)} no longer listed in your current army roster. Cause and unit survival are unconfirmed. Live `OwnArmies={after.Military.OwnArmies.Count}` (`TotalStrength={liveStr}`, `UnitUpkeep={upkeepText}/t`). All HUD panels and map tools now reflect your live surviving roster.");
                }
            }
            else if (suppressOwnArmyLossAlert)
            {
                _knownOwnArmies.Clear();
            }
            foreach (var a in after.Military.OwnArmies)
                _knownOwnArmies[a.ArmyGuid] = (a.Column, a.Row, ViewerUnitFacts.Measure(a.CombatStrengthExact,a.CombatStrength), a.Units?.Count);
            TrackThirdPartyBorrowedArmies(after);
        }
        _priorMembership=liveMembership;

        int? withdrawn = null;
        if (after.Diplomacy?.MajorRelations != null)
        {
            foreach (var r in after.Diplomacy.MajorRelations)
            {
                bool atWar = r.IsAtWar==true || string.Equals(r.DiplomaticState, "War", StringComparison.OrdinalIgnoreCase);
                if (atWar && _knownWarEmpires.Add(r.OtherEmpireIndex))
                {
                    string link=EnginePanelInspector.IsLinkedConflict(r)?"Linked conflict without a separate war score.":"Direct war.";
                    alerts.Add($"- **[LIVE SIMULTANEOUS-TURN WAR ALERT]** Empire #{r.OtherEmpireIndex} is now at war with you. {link} Review current agreements and trade access on the diplomacy panel.");
                }
                else if (r.IsAtWar==false && !atWar && _knownWarEmpires.Remove(r.OtherEmpireIndex))
                {
                    alerts.Add($"- [War status changed] E{r.OtherEmpireIndex} is no longer at war with you. Current relationship {r.DiplomaticState}. Check city control and resource access.");
                    if (r.DiplomaticState == "PartialyEliminated")
                        withdrawn = withdrawn == null ? r.OtherEmpireIndex : -1;
                }
            }
        }

        // Match 6 Patrol #27 (FB#30): Detect brand-new mid-turn incoming Demands pressed concurrently by rival empires
        // in simultaneous play (which immediately lock Propose*Agreement/Treaty actions with OtherHasDemand vs turn-start HUD).
        var newlyAlertedDemandEmpires = new HashSet<int>();
        if (after.Diplomacy?.Demands != null)
        {
            foreach (var grp in EnginePanelInspector.ViewerDemandRows(after)
                .Where(d => d.TargetEmpireIndex == EmpireIndex && EnginePanelInspector.IsLiveDemandTerm(d))
                .GroupBy(d => d.InitiatorEmpireIndex))
            {
                var freshDemands = grp.Where(d => _knownIncomingDemandKeys.Add(BuildIncomingDemandTrackingKey(d))).ToList();
                if (freshDemands.Count == 0) continue;
                int initIdx = grp.Key;
                newlyAlertedDemandEmpires.Add(initIdx);
                var demandRelation = after.Diplomacy.MajorRelations.FirstOrDefault(r => r.OtherEmpireIndex == initIdx);
                bool locked = HasOtherHasDemandLock(demandRelation);
                if (locked) _knownOtherHasDemandEmpires.Add(initIdx);
                string items = string.Join("; ", freshDemands.Select(d =>
                {
                    string terms = EnginePanelInspector.FormatGrievanceOrDemandGainSummary(
                        d.TargetGainType, d.TargetGainParamName, d.TargetTerritoryIndex, d.MoneyValue, after, d.GrievanceType, moneyValueExact: d.MoneyValueExact);
                    return $"Demand#{DemandIdentity.Label(d)} (`{d.GrievanceType}`, {terms}, Created=T{d.TurnCreated})";
                }));
                string actions = EnginePanelInspector.FormatDemandResponseActions(demandRelation,view:after);
                string reply = actions.Length == 0 ? "No response confirmed available." : $"Available replies `diplomacy(empireId={initIdx}, action={actions})`.";
                string proposalLock = locked ? " Normal proposals are locked (`OtherHasDemand`)." : "";
                alerts.Add($"- **[LIVE SIMULTANEOUS-TURN INCOMING DEMAND ALERT]**: Empire #{initIdx} issued {items}.{proposalLock} {reply} Inspect `view_panel(tab=\"diplomacy\", targetId=\"{initIdx}\")`.");
            }
        }
        if (after.Diplomacy?.MajorRelations != null)
        {
            foreach (var r in after.Diplomacy.MajorRelations)
            {
                if (HasOtherHasDemandLock(r) &&
                    _knownOtherHasDemandEmpires.Add(r.OtherEmpireIndex) &&
                    !newlyAlertedDemandEmpires.Contains(r.OtherEmpireIndex))
                {
                    alerts.Add($"- **[LIVE SIMULTANEOUS-TURN INCOMING DEMAND ALERT]**: Empire #{r.OtherEmpireIndex} now holds an active incoming Demand against you mid-turn (`OtherHasDemand`), locking normal bilateral agreement/treaty proposals vs your turn-start HUD — inspect `view_panel(tab=\"diplomacy\", targetId=\"{r.OtherEmpireIndex}\")`.");
                }
            }
        }

        if (after.Military?.ActiveRansacks != null)
        {
            var newlyRansacked = new List<string>();
            foreach (var rk in after.Military.ActiveRansacks.Where(ActionAvailabilityEvaluator.IsAllocatedRansack))
            {
                if (rk.TargetEmpireIndex != EmpireIndex) continue;
                string key = $"{rk.ArmyGuid}@{rk.TileIndex}";
                if (_knownIncomingRansackKeys.Add(key))
                {
                    string dName = OfficialEnglishLocalization.FormatDefinitionLabel(null, rk.DistrictDefinitionName);
                    newlyRansacked.Add($"Army `{rk.ArmyGuid}` (E{rk.ArmyEmpireIndex}) ransacking {dName} @ ({rk.Column},{rk.Row}) [{rk.RemainingTurns}t]");
                }
            }
            if (newlyRansacked.Count > 0)
            {
                alerts.Add($"- **[LIVE SIMULTANEOUS-TURN RANSACK ALERT]**: {string.Join("; ", newlyRansacked)} — ransacked districts immediately become **Inactive** (reducing city FIMS/Stability vs turn-start `[L2.4]`; inspect `view_panel(tab=\"military\")` & `view_panel(tab=\"cities\")`).");
            }
        }

        var liveHardBattles = MandatoryDecisionService.GetBattleHardLockBattles(after);
        var liveBattleIds = liveHardBattles.Select(b => b.BattleGuid).ToHashSet();
        foreach (ulong endedId in _knownActiveBattleStates.Keys.Where(id => !liveBattleIds.Contains(id)).ToList())
            _knownActiveBattleStates.Remove(endedId);
        if (liveHardBattles.Count > 0)
        {
            List<MandatoryDecisionItem>? evaluatedLocks = null;
            foreach (var b in liveHardBattles)
            {
                if (b == null || b.BattleGuid == 0UL) continue;
                string stateNow = b.BattleState ?? string.Empty;
                bool isNewOrAdvanced = !_knownActiveBattleStates.TryGetValue(b.BattleGuid, out string? prevState) ||
                                       !string.Equals(prevState, stateNow, StringComparison.OrdinalIgnoreCase);
                if (!isNewOrAdvanced) continue;
                _knownActiveBattleStates[b.BattleGuid] = stateNow;
                evaluatedLocks ??= MandatoryDecisionService.EvaluateAll(after);
                string bRef = b.BattleGuid.ToString(CultureInfo.InvariantCulture);
                var lockItem = evaluatedLocks.FirstOrDefault(it =>
                    string.Equals(it.Category, "ActiveBattle", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(it.ReferenceId, bRef, StringComparison.OrdinalIgnoreCase));
                string telemetry = EnginePanelInspector.FormatBattleTelemetryLine(b, after);
                string reportSuffix = EnginePanelInspector.FormatBattleReportPromptSuffix(b, EmpireIndex);
                string headLine = lockItem != null
                    ? lockItem.ShortPromptLine
                    : $"`battleId=\"{b.BattleGuid}\"` (State=`{b.BattleState}`)";
                int oppIdx = b.AttackerEmpireIndex == EmpireIndex ? b.DefenderEmpireIndex : b.AttackerEmpireIndex;
                bool simultaneousMajorConfirmation =
                    string.Equals(stateNow, BattleActionPolicy.StateConfirmation, StringComparison.OrdinalIgnoreCase) &&
                    oppIdx >= 0 && oppIdx != EmpireIndex && oppIdx < after.Meta.NumberOfMajorEmpires;
                string raceNotice = simultaneousMajorConfirmation
                    ? "\n  - Simultaneous-Turn Notice. Battle state may change before your command arrives. If you receive `BattleClosed`, check your current military panel and any available report."
                    : string.Empty;
                alerts.Add($"- **[LIVE SIMULTANEOUS-TURN ACTIVE BATTLE ALERT]**: {headLine}\n  - Telemetry: {telemetry}{reportSuffix}{raceNotice}");
            }
        }

        if (after.Military?.ActiveSieges != null)
        {
            foreach (var sg in after.Military.ActiveSieges)
            {
                if (sg == null || sg.BattleGuid == 0UL) continue;
                if (!BridgeViewerSafetyRules.CanExposeSiegeFullFields(sg.ViewerRole)) continue;
                bool isZombieAssault = string.Equals(sg.SiegeState, "Assault", StringComparison.OrdinalIgnoreCase) &&
                                       sg.CanLaunchAssault==false && sg.CanLaunchSortie==false &&
                                       !(after.Military.ActiveBattles?.Any(b => b.BattleGuid == sg.BattleGuid && !b.IsFinished) ?? false);
                if (isZombieAssault) continue;
                if (!_knownParticipantSieges.ContainsKey(sg.BattleGuid))
                {
                    string sName = MapIdentity.Name(sg.SettlementName, $"Settlement_{sg.SettlementGuid}");
                    _knownParticipantSieges[sg.BattleGuid] = sName;
                    var decision = EnginePanelInspector.EvaluateLiveSiegeDecision(sg, after);
                    if (decision.AllowedSiegeCommands.Count==0)continue;
                    alerts.Add($"- **[LIVE SIMULTANEOUS-TURN ACTIVE SIEGE ALERT]** {sName}. {EnginePanelInspector.FormatCurrentSiegeOptions(sg,after)}");
                }
            }
        }

        if (_knownParticipantSieges.Count > 0)
        {
            var resolvedSieges = new List<ulong>();
            foreach (var kv in _knownParticipantSieges)
            {
                var liveSg = after.Military?.ActiveSieges?.FirstOrDefault(s => s != null && s.BattleGuid == kv.Key);
                bool stillActive = liveSg != null &&
                    !(string.Equals(liveSg.SiegeState, "Assault", StringComparison.OrdinalIgnoreCase) &&
                      liveSg.CanLaunchAssault==false && liveSg.CanLaunchSortie==false &&
                      after.Military?.ActiveBattles?.Any(b => b.BattleGuid == kv.Key && !b.IsFinished) != true);
                if (!stillActive)
                    resolvedSieges.Add(kv.Key);
            }
            foreach (ulong sgId in resolvedSieges)
            {
                string sName = _knownParticipantSieges[sgId];
                _knownParticipantSieges.Remove(sgId);
                alerts.Add($"- **[LIVE SIMULTANEOUS-TURN SIEGE RESOLVED ALERT]**: Siege `battleId={sgId}` at **{sName}** ended/resolved mid-turn! Live Pop/Food/Money/Science yields and enemy armies may now differ materially from turn-start `[L2]` — inspect `view_panel(tab=\"cities\")`, `view_panel(tab=\"economy\")`, and `view_panel(tab=\"military\")`.");
            }
        }

        if (_knownNextEraUnlocked==false && after.EraAndCulture?.IsNextEraUnlocked==true)
        {
            _knownNextEraUnlocked = true;
            alerts.Add($"- **[LIVE SIMULTANEOUS-TURN ERA UNLOCKED ALERT]**: Next era unlocked, stars `{EraDisplay.StarProgress(after.EraAndCulture.EraStarsEarned,after.EraAndCulture.EraStarsRequired)}`. Check current options with `view_panel(tab=\"cultures\")`.");
        }

        _economicChanges.Observe(after,EmpireIndex,Turn,alerts,order);
        _reports.AppendElimination(after,EmpireIndex,Turn,withdrawn,order,alerts);

        return alerts.Count > 0 ? string.Join("\n", alerts) : string.Empty;
    }

    public void MarkCardinalitySuccess(ToolSpec spec, string targetScopeKey, string bridgeActionType)
    {
        if (spec.Cardinality == ToolCardinalityKind.OncePerTurnGlobal)
            SucceededOnceGlobal.Add(spec.Name);
        if (spec.Cardinality == ToolCardinalityKind.OncePerTargetPerTurn && !string.IsNullOrEmpty(targetScopeKey))
        {
            SucceededOnceTargets.Add(targetScopeKey);
            // #642: Repealing a Civic immediately returns it to Available on the same turn so the player can
            // enact the alternative choice without hitting OncePerTargetLimit from an earlier enact_civic.
            if (spec.Name.Equals("repeal_civic", StringComparison.OrdinalIgnoreCase) &&
                targetScopeKey.StartsWith("repeal_civic:", StringComparison.OrdinalIgnoreCase))
            {
                string civicDef = targetScopeKey["repeal_civic:".Length..];
                SucceededOnceTargets.Remove($"enact_civic:{civicDef}");
            }
        }
    }

    public static string BuildTargetScopeKey(ToolSpec spec, Dictionary<string, string> args)
    {
        // A successful purchase from the catalog cannot resolve a failed order
        // on the existing queue head, or vice versa. Keep the two records separate.
        if (spec.Name=="city_buyout")
        {
            bool catalog=false;
            if (!ulong.TryParse(args.GetValueOrDefault("cityId")?.Trim(),NumberStyles.None,CultureInfo.InvariantCulture,
                    out var city) || city==0 ||
                args.TryGetValue("available",out var choice) && !bool.TryParse(choice,out catalog))return "";
            return city.ToString(CultureInfo.InvariantCulture)+(catalog?":catalog":":queue");
        }
        if (string.IsNullOrEmpty(spec.TargetKeyParam))
        {
            string? fallbackTarget = args.GetValueOrDefault("cityId")
                                     ?? args.GetValueOrDefault("outpostId")
                                     ?? args.GetValueOrDefault("armyId")
                                     ?? args.GetValueOrDefault("empireId");
            return string.IsNullOrWhiteSpace(fallbackTarget) ? string.Empty : fallbackTarget.Trim();
        }

        if (spec.Name=="grievance" && args.TryGetValue("grievanceIds",out var selected))
            return $"grievance:batch:{args.GetValueOrDefault("empireId")}:{selected}";
        args.TryGetValue(spec.TargetKeyParam, out string? primary);
        string p = (primary ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(p)) return string.Empty;

        // Buying and reducing affect the same resource in opposite directions.
        if (spec.Name.Equals("trade_buy", StringComparison.OrdinalIgnoreCase))
        {
            string tradeOp=(args.GetValueOrDefault("op") ?? "").Trim().ToLowerInvariant();
            if (tradeOp is not ("buy" or "reduce"))return string.Empty;
            string target;
            if (args.TryGetValue("resource",out var res) && !string.IsNullOrWhiteSpace(res))target=res.Trim();
            else if (tradeOp=="buy" && args.TryGetValue("category",out var cat) && !string.IsNullOrWhiteSpace(cat))
                target=$"cat:{cat.Trim()}";
            else return string.Empty;
            return $"{spec.Name}:{tradeOp}:{p}:{target}";
        }

        if (!string.IsNullOrEmpty(spec.SecondaryKeyParam) &&
            args.TryGetValue(spec.SecondaryKeyParam, out string? sec) &&
            !string.IsNullOrWhiteSpace(sec))
        {
            return $"{spec.Name}:{p}:{sec.Trim()}";
        }
        return $"{spec.Name}:{p}";
    }

    public static string ExtractErrorCode(string feedback, string defaultCode = "ToolError")
    {
        if (string.IsNullOrWhiteSpace(feedback)) return defaultCode;
        int lb = feedback.IndexOf('[');
        int rb = lb >= 0 ? feedback.IndexOf(']', lb + 1) : -1;
        if (lb >= 0 && rb > lb + 1 && lb < 20)
        {
            string inside = feedback[(lb + 1)..rb].Trim();
            int spaceIdx = inside.IndexOf(' ');
            return spaceIdx > 0 ? inside[..spaceIdx] : inside;
        }
        return defaultCode;
    }

    public static int? TryParseOptionalInt(Dictionary<string, string> args, string key) =>
        args.TryGetValue(key, out string? s) && int.TryParse(s?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v)
            ? v
            : null;

    public static ulong? TryParseOptionalUlong(Dictionary<string, string> args, string key) =>
        args.TryGetValue(key, out string? s) && ulong.TryParse(s?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong v)
            ? v
            : null;

    private static string BuildIncomingDemandTrackingKey(DemandDto d) =>
        $"{d.InitiatorEmpireIndex}#{d.Index}:{d.GrievanceType}:T{d.TurnCreated}";

    private static bool HasOtherHasDemandLock(MajorDiplomaticRelationDto? r) =>
        r?.AvailableActions != null &&
        r.AvailableActions.Any(a =>
            a != null && !a.IsAvailable &&
            !string.IsNullOrWhiteSpace(a.FailureFlags) &&
            a.FailureFlags.Contains("OtherHasDemand", StringComparison.OrdinalIgnoreCase));

    public static bool IsValidWorldCoord(int x, int y, TurnMetaAndVictoryState meta) =>
        x >= 0 && x < Math.Max(1, meta.WorldWidth) && y >= 0 && y < Math.Max(1, meta.WorldHeight);
}
