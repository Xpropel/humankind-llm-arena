using System.Security.Cryptography;
using System.Text.Json;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

// Controller-only receipts. Never serialize cross-seat authority or another player's
// input digest into the messages, tools or personal state of any seat.
internal static class PlayerControlAudit
{
    internal static bool CurrentManualControl(TurnBarrierStatusDto? state) =>
        state is {BarrierEnabled:true,Config.Enabled:true,Config.RequireManualBattles:true,
            Config.EnableTacticalBattles:true,Config.AutoDelegateActiveBattlesOnEndTurn:false,
            ManualBattleWait.HookBound:true,ManualBattleWait.Enabled:true};

    internal static void Validate(GameOverviewDto game,TurnBarrierStatusDto barrier,
        IReadOnlyDictionary<int,EmpireCompleteHumanView> views,IReadOnlyCollection<int> controllers,ArenaMatchConfig cfg)
    {
        var active=views.Keys.Order().ToArray();
        var assigned=controllers.Order().ToArray();
        if (!game.IsInGame || string.IsNullOrWhiteSpace(game.LoadId) || game.LoadId!=barrier.LoadId ||
            game.GameId!=barrier.GameId || game.Turn!=barrier.Turn || !game.SandboxFrame.HasValue ||
            !barrier.SandboxFrame.HasValue || barrier.SandboxFrame<game.SandboxFrame || !barrier.BarrierEnabled ||
            barrier.Config?.Enabled!=true || game.Spectator?.AllAiAutoPlay!=true || !cfg.RequireModelDecisions ||
            !barrier.Config.HoldTurnUntilLlmReady || !barrier.Config.SuppressNativeAiBrainOnLlmEmpires ||
            barrier.Config.AutoDelegateActiveBattlesOnEndTurn || cfg.EnableTacticalBattles!=barrier.Config.EnableTacticalBattles ||
            cfg.RequireManualBattles!=barrier.Config.RequireManualBattles ||
            cfg.RequireManualBattles && !CurrentManualControl(barrier) || assigned.Distinct().Count()!=assigned.Length ||
            barrier.Config.LlmControlledEmpireIndices==null ||
            !barrier.Config.LlmControlledEmpireIndices.Order().SequenceEqual(assigned) ||
            !game.MajorEmpires.Where(e=>e.IsAlive && assigned.Contains(e.EmpireIndex)).Select(e=>e.EmpireIndex).Order().SequenceEqual(active) ||
            !PlayerFrameBatch.SameCapture(game,active,views.Values.ToArray()))
            throw new InvalidDataException("Unbound turn or conflicting player controls. No player call authorized.");
        var known=game.MajorEmpires.Select(e=>e.EmpireIndex).Order().ToArray();
        if (known.Length!=game.NumberOfMajorEmpires || !known.SequenceEqual(Enumerable.Range(0,known.Length)) ||
            barrier.Empires==null || barrier.Empires.Any(e=>e==null) ||
            !barrier.Empires.Select(e=>e.EmpireIndex).Order().SequenceEqual(known) || assigned.Except(known).Any())
            throw new InvalidDataException("Missing or unexpected empire in the native control register.");
        foreach (var row in barrier.Empires)
        {
            var seat=row.EmpireIndex;
            if (row.IsLlmControlled!=assigned.Contains(seat) ||
                row.IsAlive!=game.MajorEmpires.Single(e=>e.EmpireIndex==seat).IsAlive ||
                row.IsAlive && row.IsLlmControlled && (!views.TryGetValue(seat,out var view) ||
                view.Meta.EmpireIndex!=seat || !view.Meta.IsAlive || view.Meta.WorldSeed.HasValue ||
                view.Meta.NumberOfMajorEmpires!=game.NumberOfMajorEmpires ||
                view.UnavailableSections.Count!=0))
                throw new InvalidDataException("Cross-seat or incomplete control receipt.");
        }
    }

    // Hash the same uncompressed bytes as the archive. A living controller
    // subset can have gaps, so retain its actual seat numbers in sorted order.
    private static string HashView(EmpireCompleteHumanView view)
    {
        using var sha = SHA256.Create();
        using var sink = new CryptoStream(Stream.Null, sha, CryptoStreamMode.Write);
        JsonSerializer.Serialize(sink, view, PlayerArchiveJson.Write);
        sink.FlushFinalBlock();
        return Convert.ToHexString(sha.Hash ?? throw new CryptographicException("Missing player opening digest."));
    }

    internal static object[] HashViews(IReadOnlyDictionary<int,EmpireCompleteHumanView> frames) =>
        frames.OrderBy(p=>p.Key).Select(p=>(object)new { Seat=p.Key, Sha256=HashView(p.Value) }).ToArray();
}

public sealed partial class MatchTelemetryRecorder
{
    internal void RecordPlayerOpening(GameOverviewDto start,IReadOnlyDictionary<int,EmpireCompleteHumanView> views,
        TurnBarrierStatusDto authority,ArenaMatchConfig cfg,string preparation)
    {
        var keys=PlayerControlAudit.HashViews(views);
        var data=new
        {
            Schema=1,Mode="IndependentPlayerOpening",PreparationId=preparation,RunId,
            start.GameId,start.LoadId,start.Turn,start.SandboxFrame,start.NumberOfMajorEmpires,start.Modules,
            start.PluginVersion,BarrierFrame=authority.SandboxFrame,authority.BarrierEnabled,
            MetricOpening=new TurnObservation(start.ReadTurn(),start.ReadFrame(),start.EndGameStatus??"",start.MajorEmpires),
            authority.Config,authority.ManualBattleWait,cfg.RequireModelDecisions,ArchiveSeatSha256=keys,
            FirstPlayableTurnProof=(start.Turn==1 || authority.PreArmProof!=null)
                ? FirstPlayableTurnProofBuilder.Build(start,authority,views,
                    authority.Config?.LlmControlledEmpireIndices is { Count: > 0 } assigned ? assigned : views.Keys.Order().ToArray(),
                    preparation)
                : null,
            Control=authority.Empires.OrderBy(e=>e.EmpireIndex).Select(e=>new
            {
                e.EmpireIndex,e.IsAlive,e.IsLlmControlled,e.IsEngineReady,e.HasSubmittedEndTurnForCurrentTurn,
                e.SuppressedAiBrainRunCount,e.BlockedOrderEmpireReadyCount
            }).ToArray()
        };
        string folder=Path.Combine(RunDirectory,"operator_control");
        string path=Path.Combine(folder,$"turn_{start.ReadTurn():D4}.json");
        lock (_fileLock)
        {
            if (_manifest.GameId!=start.GameId || _manifest.LastLoadId!=start.LoadId || File.Exists(path))
                throw new InvalidDataException("Stale control evidence. A player opening must not be overwritten.");
            Directory.CreateDirectory(folder);
            WriteUtf8Atomic(path,JsonSerializer.Serialize(data));
            // A held opening is now recorded. Only RecordTurnMetrics
            // counts a completed turn. A pause before this point still
            // belongs to the preceding turn's unused boundary.
            _manifest.LastRecordedTurn=start.ReadTurn();
            FlushManifest();
        }
    }
}
