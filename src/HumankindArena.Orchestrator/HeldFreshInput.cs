using System.Security.Cryptography;
using System.Text;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public sealed partial class ArenaMatchRunner
{
    internal HeldDecisionPermit? HeldAdvance { get; init; }

    // Recovery has already checked the raw ledger and the operator authorization.
    // Bind the actual host input to the same seat, phase and interrupted response.
    private void CheckHeldEntry(bool attach, string? directory, bool startFresh)
    {
        if (HeldAdvance is not { } permit)
        {
            if (Replies is { } resumed && resumed.EarlierCalls.Any(c => !c.Succeeded &&
                c.FinalTransportStage == "AmbiguousPostSend" && resumed.Interrupted.TryGetValue(c.EmpireIndex, out var lost) &&
                c.Turn == lost.Turn && c.Round == lost.Spent)) throw HeldFirstSend.Refused();
            return;
        }
        if (!attach || startFresh || string.IsNullOrWhiteSpace(directory) || Prepared == null ||
            !Path.IsPathFullyQualified(directory) || Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory)) != permit.RunDirectory ||
            Replies is not { Boundary: null, OfficialContinuation: false, SchedulerWave: 0, Waves: 0,
                OriginalOpening: not null, Interrupted.Count: 1, Pending.Length: 0 } source ||
            source.Id != Prepared.Id || source.Start != Prepared.Turn || source.Game != permit.GameId ||
            source.Load != permit.LoadId || source.Turn != permit.Turn || !source.Seats.Contains(permit.Seat) ||
            !source.Interrupted.TryGetValue(permit.Seat, out var pause) || pause.Spent != permit.Round ||
            !pause.Valid(permit.Seat, permit.Turn, Math.Clamp(_config.PlayerRoundsPerTurn, 1, 100)) ||
            _config.ResumeOnOfficialDeepSeek || !_config.RequireManualBattles || !_config.EnableTacticalBattles ||
            !_config.RequireModelDecisions || _config.MaxTurns != source.Stop - 1)
            throw HeldFirstSend.Refused();

        var profile = _config.ResolveProfileForEmpire(permit.Seat);
        if (!OpenAiStreamingClient.StrictHeldProfile(profile) ||
            !HeldFailureBound(source.EarlierCalls, profile, permit.Seat, permit.Turn, permit.Round,
                permit.CallSequence, permit.RequestSha256, permit.FailedAtUtc))
            throw HeldFirstSend.Refused();
    }

    // Rechecking the typed record is side-effect free. It cannot issue or consume a permit.
    internal static bool HeldFailureBound(IReadOnlyList<LlmCallAuditRecord> earlier, LlmEndpointProfile profile,
        int seat, int turn, int spent, long sequence, string previous, DateTimeOffset failed)
    {
        if (seat < 0 || turn <= 0 || spent is <1 or >=100 || sequence <= 0 || failed == default ||
            failed.Offset != TimeSpan.Zero || failed >= DateTimeOffset.UtcNow ||
            previous is not {Length:64} || !previous.All(char.IsAsciiHexDigitUpper) ||
            earlier.Count == 0 || earlier[^1].CallSequence != sequence || earlier[^1].EmpireIndex != seat)
            return false;
        int round = 0;
        long prior = 0;
        for (int i = 0; i < earlier.Count; ++i)
        {
            var c = earlier[i];
            if (c.Turn != turn || c.PhaseKind != "Interactive" || c.SubPhase != 1 || c.SubPhaseIndex != 1 ||
                c.CallSequence <= 0 || c.CallIndexWithinTurn != c.Round ||
                i < earlier.Count - 1 && (c.CallSequence >= sequence || !c.Succeeded)) return false;
            if (c.EmpireIndex != seat) continue;
            if (c.Round != ++round || c.CallSequence <= prior) return false;
            prior = c.CallSequence;
        }
        var last = earlier[^1];
        return round == spent && last.TimestampUtc.EqualsExact(failed) && last.RequestSha256 == previous &&
            last.RequestedModel == profile.Model && last.ReasoningEffort == profile.ReasoningEffort &&
            last.MaxOutputTokens == profile.MaxOutputTokens && last is
            {
                Succeeded: false, ParseSucceeded: false, HttpStatusCode: 0, FinalTransportStage: "AmbiguousPostSend",
                StreamRequested: false, WireMatches: false, SseChunkCount: 0, CommandCount: 0, ResponseChars: 0, ReasoningChars: 0,
                ReturnedToolDigests: {Length:0}, DecisionView: null, Attempts: >0, TransportTraceVersion: 1,
                ProviderUsage: null, UsageReported: false, PromptUsageReported: false, CompletionUsageReported: false,
                ReasoningUsageReported: false, CacheUsageReported: false,
                PromptTokens: null, CompletionTokens: null, TotalTokens: null, ReasoningTokens: null, CachedTokens: null
            };
    }

    // Inspection repeats every read-only startup check without opening a recorder,
    // changing render settings, constructing a send guard or retaining this probe.
    internal async Task VerifyHeldInputAsync(GameOverviewDto live, string directory, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (HeldAdvance is not { } permit) throw HeldFirstSend.Refused();
        CheckHeldEntry(true, directory, false);
        RecordingSpace.Require(directory);
        RequireCompleteRoster(live, live.ReadSeatCount());
        Reentry?.Controllers(_config, Prepared, live, Replies?.Controllers);
        MatchTelemetryRecorder.ValidateResume(directory, live, _config);
        await PrepareRunAsync(ct, live);
        _ = await ReadHeldProbeAsync(permit, live, ct);
    }

    internal static void RequireHeldHealth(BridgeHealthDto? health, GameOverviewDto live, string? render)
    {
        if (health is not {IsInGame:true} || health.PluginVersion != ArenaRelease.Current ||
            health.PluginVersion != live.PluginVersion || !TrialBuild.SameGame(health.Modules, live.Modules) ||
            health.Modules.Contracts != typeof(GameOverviewDto).Assembly.ManifestModule.ModuleVersionId.ToString("N") ||
            !string.IsNullOrWhiteSpace(render) && !string.Equals(health.Render?.Mode, render, StringComparison.OrdinalIgnoreCase))
            throw HeldFirstSend.Refused();
    }

    private async Task RecheckHeldControlAsync(HeldDecisionPermit permit, CancellationToken ct)
    {
        var live = await _bridge.ReadControllerOverviewAsync(ct);
        RequireCompleteRoster(live, _config.EmpireCount);
        var resumed = Replies ?? throw HeldFirstSend.Refused();
        Reentry?.Controllers(_config, Prepared, live, resumed.Controllers);
        permit.RequireCurrent(live, await _bridge.GetTurnBarrierStatusAsync(ct), _config, resumed);
    }

    private async Task<(GameOverviewDto, HeldFirstSend)> VerifyRestoredHeldAsync(
        HeldDecisionPermit permit, CancellationToken ct)
    {
        if (Replies is not { } resumed) throw HeldFirstSend.Refused();
        var current = await _bridge.ReadControllerOverviewAsync(ct);
        RequireCompleteRoster(current, _config.EmpireCount);
        Reentry?.Controllers(_config, Prepared, current, resumed.Controllers);
        await PrepareRunAsync(ct, current);
        var input = await BeginHeldInputAsync(permit, current, ct);
        var atClaim = await _bridge.ReadControllerOverviewAsync(ct);
        permit.RequireCurrent(atClaim, await _bridge.GetTurnBarrierStatusAsync(ct), _config, resumed);
        ct.ThrowIfCancellationRequested();
        return (atClaim, input);
    }

    private async Task<HeldFirstSend> BeginHeldInputAsync(HeldDecisionPermit permit, GameOverviewDto game, CancellationToken ct)
    {
        var m = await ReadHeldProbeAsync(permit, game, ct);
        return new(m, permit.FailedAtUtc, permit.Round, permit.RequestSha256, permit.CommitSend);
    }

    // A probe is only a lower clock bound. The actual decision uses the next complete player capture.
    private async Task<TurnMetaAndVictoryState> ReadHeldProbeAsync(HeldDecisionPermit permit, GameOverviewDto game,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (game.GameId != permit.GameId || game.LoadId != permit.LoadId || game.Turn != permit.Turn ||
            game.SandboxFrame is not >= 0 || game.WorldWidth is not > 0 || game.WorldHeight is not > 0)
            throw HeldFirstSend.Refused();
        var page = await _bridge.GetEmpireHumanViewAsync(permit.Seat, true, true, ct);
        if (page == null) throw HeldFirstSend.Refused();
        PlayerViewBoundary.Check(page, permit.Seat, permit.GameId, permit.Turn);
        var m = page.Meta;
        if (!HeldFirstSend.Probe(m, permit.FailedAtUtc) || m.GameId != permit.GameId ||
            m.LoadId != permit.LoadId || m.EmpireIndex != permit.Seat || m.Turn != permit.Turn ||
            m.SandboxFrame < game.ReadFrame() || m.WorldWidth != game.WorldWidth ||
            m.WorldHeight != game.WorldHeight || m.WorldWrap != game.WorldWrap ||
            m.NumberOfMajorEmpires != game.NumberOfMajorEmpires || m.BridgeVersion != game.PluginVersion ||
            page.UnavailableSections is not {Count:0} || !EmpireTurnToolSession.HasDecisionFrame(page) ||
            page.Settlements == null || page.Technology == null || page.Economy == null ||
            page.Religion == null || page.WondersAndProjects == null ||
            page.Map is not {HexTilesIncluded:true,ExploredHexTiles:{} tiles,ExploredTerritories:not null} map ||
            map.ExploredTileCount != tiles.Count || map.TotalWorldTiles != (long)m.WorldWidth * m.WorldHeight ||
            page.DiagnosticsWarnings?.Contains("Missing explored tile metadata. Map is incomplete.") != false)
            throw HeldFirstSend.Refused();
        var state = await ReadSeatRegisterAsync(permit.GameId, permit.LoadId, m.SandboxFrame, ct);
        if (state?.SnapshotReadable != true || Replies == null || !Replies.Matches(game, state, _config))
            throw HeldFirstSend.Refused();
        CheckSeatRegister(game, state, Replies.Controllers, m.SandboxFrame);
        ct.ThrowIfCancellationRequested();
        return m;
    }
}

public sealed partial class EmpireTurnToolSession
{
    private HeldFirstSend? heldInput;

    internal void BindHeldInput(HeldFirstSend send, EmpireCompleteHumanView opening)
    {
        if (heldInput != null || _interruption == null || _spentRounds != send.Spent ||
            _turn != send.Turn || _empireIndex != send.Seat || !send.Fresh(opening.Meta))
            throw HeldFirstSend.Refused();
        heldInput = send;
        _interruption += FormattableString.Invariant(
            $"\nNew decision R{send.Spent + 1} from F{opening.Meta.SandboxFrame} O{opening.Meta.SeatObservationSequence}. Prior request delivery is unknown.");
    }

    private HeldFirstSend? HeldPost(MatchTelemetryRecorder.DecisionPoint? candidate, EmpireCompleteHumanView opening,
        EmpireCompleteHumanView current, int round, int phase)
    {
        if (heldInput == null || heldInput.Committed && round > _spentRounds + 1) return null;
        if (_replyOnly || _ctx.AfterReady || _ctx.InputClosed || _ctx.LastRefreshFailed ||
            _ctx.NeedsFreshViewBeforeNextMutation || _ctx.InFlight != null || _ctx.CurrentRoundIndex != round ||
            _spentRounds != heldInput.Spent || !ReferenceEquals(opening, current) || candidate == null)
            throw HeldFirstSend.Refused();
        heldInput.Bind(current.Meta, round, phase, candidate.ForHeldSend(_recorder, round));
        return heldInput;
    }
}

public sealed partial class MatchTelemetryRecorder
{
    internal sealed partial class DecisionPoint
    {
        // Export only the validated input clock. Finish still requires a successful provider response.
        internal DecisionViewStamp ForHeldSend(MatchTelemetryRecorder recorder, int expectedRound)
        {
            if (!Bound(recorder) || phase != 1 || kind != "Interactive" || round != expectedRound || afterNote != null)
                throw HeldFirstSend.Refused();
            return point;
        }
    }
}

public sealed partial class OpenAiStreamingClient
{
    internal static bool StrictHeldProfile(LlmEndpointProfile profile) => RequiresXsParallelField(profile);
}

// Per-session, single-use state. It never retains a player view, old request or credentials.
internal sealed class HeldFirstSend
{
    internal static InvalidDataException Refused() => new("Unverified fresh decision. No provider request authorized.");
    private readonly string game, load, previous;
    private readonly ulong owner;
    private readonly DecisionViewStamp probe;
    private readonly Action<string, DecisionViewStamp> commit;
    private DecisionViewStamp? input;
    private int state;
    internal int Seat => probe.Seat;
    internal int Turn => probe.Turn;
    internal int Spent { get; }
    internal bool Committed => Volatile.Read(ref state) == 2;

    internal HeldFirstSend(TurnMetaAndVictoryState m, DateTimeOffset failed, int spent, string oldRequest,
        Action<string, DecisionViewStamp> commitSend)
    {
        if (!Probe(m, failed) ||
            spent is <1 or >=100 || oldRequest is not { Length:64 } || !oldRequest.All(char.IsAsciiHexDigitUpper))
            throw Refused();
        game = m.GameId;
        load = m.LoadId;
        owner = m.EmpireGuid;
        probe = Stamp(m);
        Spent = spent;
        previous = oldRequest;
        commit = commitSend;
    }

    internal static bool Probe(TurnMetaAndVictoryState m, DateTimeOffset failed) =>
        Live(m) && failed != default && failed.Offset == TimeSpan.Zero && m.CapturedAtUtc > failed;

    private static bool Live(TurnMetaAndVictoryState m) =>
        m is {IsAlive:true, IsReady:false, WorldSeed:null, EmpireGuid:>0, Turn:>0, EmpireIndex:>=0,
            SandboxFrame:>=0, SeatObservationSequence:>0, BridgeVersion:"0.6.20"} &&
        m.EmpireIndex < m.NumberOfMajorEmpires && !string.IsNullOrWhiteSpace(m.GameId) &&
        !string.IsNullOrWhiteSpace(m.LoadId) && m.CapturedAtUtc != default &&
        m.CapturedAtUtc.Offset == TimeSpan.Zero && m.CapturedAtUtc <= DateTimeOffset.UtcNow;

    private static DecisionViewStamp Stamp(TurnMetaAndVictoryState m) =>
        new(1, m.Turn, m.EmpireIndex, m.SandboxFrame, m.SeatObservationSequence!.Value, m.CapturedAtUtc);

    // A held simulation may keep its frame number. Both the player's own
    // observation sequence and capture time must advance past the read-only probe.
    internal bool Fresh(TurnMetaAndVictoryState m) =>
        Live(m) && m.GameId == game && m.LoadId == load && m.EmpireGuid == owner &&
        m.Turn == Turn && m.EmpireIndex == Seat && m.SandboxFrame >= probe.Frame &&
        m.SeatObservationSequence > probe.SeatObservation && m.CapturedAtUtc > probe.CapturedAtUtc;

    internal void Bind(TurnMetaAndVictoryState m, int round, int phase, DecisionViewStamp point)
    {
        if (!Fresh(m) || phase != 1 || round != Spent + 1 || point != Stamp(m) ||
            point.CapturedAtUtc.Offset != TimeSpan.Zero ||
            Interlocked.CompareExchange(ref input, point, null) != null) throw Refused();
    }

    internal void CheckRequest(bool strict, List<LlmChatMessage> messages, IReadOnlyList<object>? tools, string? choice)
    {
        if (!strict || input == null || Volatile.Read(ref state) != 0 || tools is not {Count:>0} ||
            choice != "auto" || messages is not [{Role:"system"}, {Role:"user"}] ||
            messages.Any(m => string.IsNullOrWhiteSpace(m.Content) || m.ToolCalls != null ||
                m.ToolCallId != null || m.ReasoningContent != null)) throw Refused();
    }

    internal void Commit(string payload, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (input is not {} point || string.IsNullOrWhiteSpace(payload)) throw Refused();
        string digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload)));
        if (digest == previous || Interlocked.CompareExchange(ref state, 1, 0) != 0) throw Refused();
        ct.ThrowIfCancellationRequested();
        commit(digest, point);
        Volatile.Write(ref state, 2);
    }
}
