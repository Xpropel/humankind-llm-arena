using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

// During the same turn an outage may occur after another seat acted.
// Keep the latest frame for decisions, the original frame for measurement.
internal static class TrialOpeningReceipt
{
    internal static GameOverviewDto Original(string path,MatchManifestRecord saved,GameOverviewDto live,
        string id,int[] seats,int[]? controllers=null,ArenaMatchConfig? config=null)
    {
        int turn=live.ReadTurn();
        string label=$"turn_{turn:D4}";
        using var document=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(path,"operator_control",label+".json")));
        var proof=document.RootElement;
        var prior=proof.GetProperty("MetricOpening").Deserialize<TurnObservation>();
        if (prior==null || prior.Turn!=turn || prior.Frame>live.ReadFrame() ||
            prior.Frame!=proof.GetProperty("SandboxFrame").GetInt32() ||
            proof.GetProperty("Schema").GetInt32()!=1 || proof.GetProperty("Mode").GetString()!="IndependentPlayerOpening" ||
            proof.GetProperty("PreparationId").GetString()!=id || proof.GetProperty("RunId").GetString()!=saved.RunId ||
            proof.GetProperty("Turn").GetInt32()!=turn || proof.GetProperty("GameId").GetString()!=live.GameId ||
            proof.GetProperty("LoadId").GetString()!=live.LoadId || saved.GameId!=live.GameId || saved.LastLoadId!=live.LoadId ||
            !proof.GetProperty("BarrierEnabled").GetBoolean() ||
            !proof.GetProperty("RequireModelDecisions").GetBoolean() ||
            !prior.Empires.Select(e=>e.EmpireIndex).Order().SequenceEqual(live.MajorEmpires.Select(e=>e.EmpireIndex).Order()) ||
            seats.Any(s=>prior.Empires.Count(e=>e.EmpireIndex==s && e.IsAlive)!=1))
            throw new InvalidDataException("Lost or mismatched original player turn observation.");
        var hashes=proof.GetProperty("ArchiveSeatSha256").EnumerateArray()
            .ToDictionary(r=>r.GetProperty("Seat").GetInt32(),r=>r.GetProperty("Sha256").GetString());
        // Audit every seat that actually opened this turn. A later loss
        // cannot erase the seat's original hash or transfer it to a survivor.
        var recorded=controllers==null ? seats : prior.Empires.Where(e=>e.IsAlive && controllers.Contains(e.EmpireIndex))
            .Select(e=>e.EmpireIndex).Order().ToArray();
        if (!hashes.Keys.Order().SequenceEqual(recorded) || seats.Except(recorded).Any())
            throw new InvalidDataException("Player archive selection changed.");
        if (recorded.Length!=seats.Length)
        {
            var control=proof.GetProperty("Control").Deserialize<TurnBarrierEmpireStateDto[]>();
            var policy=proof.GetProperty("Config").Deserialize<TurnBarrierConfigDto>();
            if (control==null || config==null || policy==null || !policy.Enabled || !policy.HoldTurnUntilLlmReady ||
                policy.RequireManualBattles!=config.RequireManualBattles || policy.EnableTacticalBattles!=config.EnableTacticalBattles ||
                config.RequireManualBattles && proof.GetProperty("ManualBattleWait").Deserialize<ManualBattleWaitStatusDto>()
                    is not {HookBound:true,Enabled:true} ||
                !policy.SuppressNativeAiBrainOnLlmEmpires || policy.AutoDelegateActiveBattlesOnEndTurn ||
                !policy.LlmControlledEmpireIndices.Order().SequenceEqual(controllers!) ||
                !control.Select(e=>e.EmpireIndex).Order().SequenceEqual(prior.Empires.Select(e=>e.EmpireIndex).Order()) ||
                control.Any(e=>e.IsLlmControlled!=controllers!.Contains(e.EmpireIndex) ||
                    e.IsAlive!=prior.Empires.Single(p=>p.EmpireIndex==e.EmpireIndex).IsAlive ||
                    e.IsAlive && e.IsLlmControlled && (e.IsEngineReady!=false || e.HasSubmittedEndTurnForCurrentTurn)) ||
                proof.GetProperty("BarrierFrame").GetInt32()<prior.Frame ||
                proof.GetProperty("BarrierFrame").GetInt32()>=live.ReadFrame())
                throw new InvalidDataException("Original life status or controller authority is unavailable.");
        }
        foreach (int seat in recorded)
        {
            using var stream=File.OpenRead(Path.Combine(path,"turns",label,$"empire_{seat}","human_view.json.gz"));
            using var raw=new GZipStream(stream,CompressionMode.Decompress);
            if (Convert.ToHexString(SHA256.HashData(raw))!=hashes[seat])
                throw new InvalidDataException("Opening view no longer matches the original player.");
        }
        return new GameOverviewDto {IsInGame=true,Turn=turn,SandboxFrame=prior.Frame,EndGameStatus=prior.Status,
            GameId=live.GameId,LoadId=live.LoadId,NumberOfMajorEmpires=live.NumberOfMajorEmpires,MajorEmpires=prior.Empires};
    }
}

public sealed partial class MatchTelemetryRecorder
{
    internal void RestoreOpeningCounts(int turn,List<LlmCallAuditRecord> rows)
    {
        lock (_fileLock)
        {
            if (_turnCallAggregates.ContainsKey(turn) || rows.Any(r=>r.Turn!=turn))
                throw new InvalidDataException("Cannot count this turn's earlier calls twice.");
            foreach (var r in rows)AccumulateTurnCall(turn,r);
        }
    }
}
