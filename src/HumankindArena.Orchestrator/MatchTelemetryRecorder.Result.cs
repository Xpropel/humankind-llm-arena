using System.Text;
using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

// A completed trial or a finished game without a published podium has no winner record.
public sealed record NativeMatchOutcome(string GameId,string LoadId,int Turn,int SandboxFrame,
    string? DefinitionName,string? TriggeredConditionType,int FirstPlaceEmpireIndex,
    IReadOnlyList<NativeFinalRank> Standings)
{
    // The live match recorder must see the podium and the terminal sandbox in
    // one observation. An early scoreboard can arrive while TurnFinish is active.
    internal static NativeMatchOutcome? Published(GameOverviewDto g) =>
        g.CurrentSandboxState=="SandboxState_GameOver" ? Read(g) : null;

    internal static NativeMatchOutcome? Read(GameOverviewDto g)
    {
        if (!g.IsInGame || string.IsNullOrWhiteSpace(g.GameId) || string.IsNullOrWhiteSpace(g.LoadId) ||
            g.Turn is not >=0 || g.SandboxFrame is not >=0 || g.NumberOfMajorEmpires is not >=2 ||
            !ScoreboardScope.Complete(g.EndGameStatus,g.FinalScoreboard,g.NumberOfMajorEmpires) ||
            g.MajorEmpires?.Count!=g.NumberOfMajorEmpires ||
            !g.MajorEmpires.Select(e=>e.EmpireIndex).Order().SequenceEqual(Enumerable.Range(0,g.ReadSeatCount())))
            return null;
        var board=g.FinalScoreboard;
        var rows=board.RankedEmpireIndexes.Select((seat,i)=>new NativeFinalRank(i+1,seat,
            board.FinalFamePerEmpireIndex[seat]!.Value)).ToArray();
        return new(g.GameId,g.LoadId,g.ReadTurn(),g.ReadFrame(),board.DefinitionName,board.TriggeredConditionType,
            rows[0].EmpireIndex,rows);
    }
}

public sealed record NativeFinalRank(int Rank,int EmpireIndex,decimal FinalFame);

public sealed partial class MatchTelemetryRecorder
{
    internal NativeMatchOutcome? RecordGameEnd(GameOverviewDto g,GameOverviewDto? first=null)
    {
        lock (_fileLock)
        {
            if (!g.IsInGame || g.GameId!=_manifest.GameId || string.IsNullOrEmpty(g.LoadId) ||
                g.LoadId!=_manifest.LastLoadId || g.Turn is not >=0 || g.Turn<_manifest.LastRecordedTurn ||
                g.NumberOfMajorEmpires!=_manifest.NumberOfMajorEmpires ||
                (g.EndGameStatus!="EndGame" && g.CurrentSandboxState!="SandboxState_GameOver"))
                throw new InvalidDataException("The end state is not bound to this recording.");
            if (first!=null && (!first.IsInGame || first.GameId!=g.GameId || first.LoadId!=g.LoadId ||
                first.Turn!=g.Turn || first.PluginVersion!=g.PluginVersion || first.SandboxFrame is not >=0 ||
                first.SandboxFrame>g.SandboxFrame || first.NumberOfMajorEmpires!=g.NumberOfMajorEmpires ||
                first.EndGameStatus!="EndGame" && first.CurrentSandboxState!="SandboxState_GameOver"))
                throw new InvalidDataException("The original end signal does not match the final observation.");
            _manifest.ConfirmedGameEnd=true;
            // Legacy standalone imports may have neither a sandbox field nor a
            // separate first signal. Both live paths always supply the signal.
            var official=first==null && g.CurrentSandboxState==null
                ? NativeMatchOutcome.Read(g) : NativeMatchOutcome.Published(g);
            if (official!=null)
            {
                _manifest.GameResult=official;
                var rows=g.MajorEmpires.ToDictionary(e=>e.EmpireIndex);
                _manifest.FinalStandings=official.Standings.Select(rank=>
                {
                    var copy=JsonSerializer.Deserialize<EmpireSummaryDto>(JsonSerializer.Serialize(rows[rank.EmpireIndex]))!;
                    copy.Fame=(float)rank.FinalFame;
                    copy.FameExact=rank.FinalFame;
                    copy.FameRank=rank.Rank;
                    return copy;
                }).ToList();
                // Preserve the engine's own ordering and per-seat numeric array
                // separately. Equal scores must not be re-sorted by the host.
                var (matchesTieBreakRule, tieBreakAuditWarning) = AuditNativeTieBreakOrder(official);
                var witness=new
                {
                    Schema=1,Mode="NativeScoreboard",RunId,g.PluginVersion,g.Modules,
                    g.GameId,g.LoadId,g.Turn,g.SandboxFrame,g.NumberOfMajorEmpires,
                    g.CurrentSandboxState,g.EndGameStatus,g.FinalScoreboard,
                    NativeTieBreakRuleMatched=matchesTieBreakRule,
                    TieBreakAuditWarning=tieBreakAuditWarning,
                    InitialEndSignal=first==null?null:new{first.Turn,first.SandboxFrame,first.EndGameStatus,first.CurrentSandboxState}
                };
                WriteUtf8Atomic(Path.Combine(RunDirectory,"native_scoreboard.json"),JsonSerializer.Serialize(witness,PrettyJson));
                WriteUtf8Atomic(Path.Combine(RunDirectory,"game_result.json"),JsonSerializer.Serialize(official,PrettyJson));
            }
            FlushManifest();
            return official;
        }
    }

    // Read-only audit witness against FameScoreEmpireSorter (truncated int fame desc,
    // higher EmpireIndex wins ties). Never mutates or re-sorts native standings.
    internal static (bool MatchesRule, string? Warning) AuditNativeTieBreakOrder(NativeMatchOutcome official)
    {
        if (official?.Standings == null || official.Standings.Count == 0)
            return (false, "Native standings unavailable for FameScoreEmpireSorter tie-break audit.");
        var ordered = official.Standings.Select(r => (r.EmpireIndex, r.FinalFame)).ToArray();
        bool matches = ScoreboardScope.MatchesNativeTieBreakRule(ordered);
        return matches
            ? (true, null)
            : (false, "Native RankedEmpireIndexes order differs from FameScoreEmpireSorter (truncated int fame desc, higher EmpireIndex wins ties). Native order preserved unmodified.");
    }

    internal static bool? ComputeAuditWireMatches(LlmStreamCallResult? callResult, LlmEndpointProfile? profile)
    {
        if (callResult == null)
            return null;
        if (callResult.CodexUnclosed!=null || callResult.StreamRequested != false || callResult.SseChunkCount != 0)
            return false;
        if (string.IsNullOrWhiteSpace(callResult.RequestedModel))
            return false;
        if (!string.IsNullOrEmpty(callResult.ErrorMessage) &&
            callResult.ErrorMessage.Contains(OpenAiStreamingClient.ReasonStreamingResponseRejected, StringComparison.Ordinal))
            return false;
        if ((profile?.ClaimsCodexRoute()==true || CodexEndpointValidation.Reserved(callResult.RequestedModel)) &&
            (profile?.IsCodexCli()!=true || !callResult.Succeeded || callResult.WireMatches!=true || callResult.CodexWrite?.Matches(callResult)!=true))
            return false;
        bool requireServedModelMatch = profile == null || profile.RequireServedModelMatch || profile.IsLocalCli();
        if (profile != null &&
            ((!string.IsNullOrWhiteSpace(profile.Model) && callResult.RequestedModel != profile.Model) ||
             callResult.MaxOutputTokens != profile.MaxOutputTokens ||
             callResult.ReasoningEffort != profile.ReasoningEffort))
            return false;
        if (requireServedModelMatch &&
            (string.IsNullOrWhiteSpace(callResult.ServedModel) || callResult.ServedModel != callResult.RequestedModel))
            return false;
        return callResult.WireMatches;
    }

    internal static string FormatEffectiveSeatModels(MatchManifestRecord? manifest)
    {
        if (manifest == null || manifest.RedactedConfig == null)
            return "unknown";
        var cfg = manifest.RedactedConfig;

        var seats = new SortedSet<int>();
        if (cfg.PlayerSeats is { Length: > 0 })
        {
            foreach (int seat in cfg.PlayerSeats)
            {
                if (seat >= 0) seats.Add(seat);
            }
        }
        else
        {
            int count = cfg.EmpireCount > 0 ? cfg.EmpireCount : 0;
            if (manifest.NumberOfMajorEmpires is int majorCount && majorCount > 0)
                count = Math.Min(count, majorCount);
            for (int i = 0; i < count; i++)
                seats.Add(i);

            if (cfg.EmpireModelOverrides != null)
            {
                foreach (int seat in cfg.EmpireModelOverrides.Keys)
                {
                    if (seat >= 0 && (manifest.NumberOfMajorEmpires is not int maxSeats || maxSeats <= 0 || seat < maxSeats))
                        seats.Add(seat);
                }
            }
        }

        if (seats.Count == 0)
        {
            string? fallbackModel = cfg.DefaultModelProfile?.Model;
            return string.IsNullOrWhiteSpace(fallbackModel) ? "unknown" : fallbackModel;
        }

        var parts = new List<string>(seats.Count);
        foreach (int seat in seats)
        {
            string? model = cfg.ResolveProfileForEmpire(seat)?.Model;
            parts.Add($"Seat {seat}: {(string.IsNullOrWhiteSpace(model) ? "unknown" : model)}");
        }
        return string.Join(", ", parts);
    }

    private void AppendStandings(StringBuilder sb)
    {
        if (_manifest.GameResult is {} game)
        {
            sb.AppendLine("## Official final standings");
            sb.AppendLine($"Turn {game.Turn}, frame {game.SandboxFrame}. The game ranked E{game.FirstPlaceEmpireIndex} first.");
            sb.AppendLine("| Rank | Seat | Final fame |");
            sb.AppendLine("|---:|---:|---:|");
            foreach(var r in game.Standings)sb.AppendLine(FormattableString.Invariant($"| {r.Rank} | E{r.EmpireIndex} | {r.FinalFame:G29} |"));
            return;
        }
        if (_manifest.ConfirmedGameEnd)
            sb.AppendLine("The game ended. The final scoreboard was unavailable.");
        if (_manifest.LatestStandings.Count==0)return;
        sb.AppendLine("## Latest observed standings");
        if (_manifest.StandingsObservedTurn is int turn)
            sb.AppendLine($"Observed at turn {turn}, frame {_manifest.StandingsObservedFrame}. No official result recorded.");
        sb.AppendLine("| Seat | Faction | Era | Fame | Stars | Cities | Territories | Armies | Alive |");
        sb.AppendLine("|---:|---|---:|---:|---|---:|---:|---:|---|");
        foreach(var e in _manifest.LatestStandings)
        {
            string fame=e.FameExact?.ToString("G29",System.Globalization.CultureInfo.InvariantCulture) ??
                e.Fame?.ToString("R",System.Globalization.CultureInfo.InvariantCulture) ?? "—";
            sb.AppendLine($"| E{e.EmpireIndex} | `{e.CurrentFactionName}` | {e.EraIndex} | {fame} | {HumankindArena.CliHost.EraDisplay.StarProgress(e.EraStarsCount,e.EraStarsRequired)} | {e.CityCount}/{e.CityCap} | {e.TerritoryCount} | {e.ArmyCount} | {e.IsAlive} |");
        }
    }
}
