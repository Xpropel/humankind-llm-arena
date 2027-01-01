using System.Text.Json;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

// Paid calls require an explicit --config AND a positive horizon. Presets may describe
// a preferred player group without ever turning a preparation into an active experiment.
internal sealed class ScenarioPlayers
{
    public int[] Seats {get;set;}=Array.Empty<int>();
    public int Turns {get;set;}
    public bool ManualBattles {get;set;}

    internal bool Valid(int count,int start)=>Seats is {Length:>0} && Seats.Length==Seats.Distinct().Count() &&
        Seats.All(s=>s>=0 && s<count) && Turns>0 && (long)Turns+start<=int.MaxValue;
}

internal sealed record PreparedBranch(ScenarioPlan Plan,string Id,string Game,string Load,int Turn,string Digest)
{
    internal TrialBuild? Build { get; init; }
    internal TrialReentry? Reentry { get; init; }

    internal void RequireBuild(BridgeModulesDto? actual)
    {
        if (Build==null || !Build.Matches(TrialBuild.Require(actual)))
            throw new InvalidDataException("Opening recorded with different game, host, client or manuals. No player calls.");
    }

    internal static PreparedBranch FromReport(JsonElement doc)
    {
        if (doc.ValueKind!=JsonValueKind.Object || doc.GetProperty("Schema").GetInt32()!=2 ||
            !doc.TryGetProperty("FingerprintVersion",out var version) || version.GetInt32()!=OpeningDecisions.Version ||
            !doc.GetProperty("ConditionsMet").GetBoolean() || doc.GetProperty("Failures").GetArrayLength()!=0)
            throw new InvalidDataException("A completed operator report is required.");
        var plan=doc.GetProperty("Plan").Deserialize<ScenarioPlan>(ScenarioPlan.Options) ??
            throw new InvalidDataException("Missing plan.");
        plan.Validate();
        var id=doc.GetProperty("PreparationId").GetString();
        string hash=doc.GetProperty("Fingerprint").GetString()??"";
        string game=doc.GetProperty("GameId").GetString()??"",load=doc.GetProperty("LoadId").GetString()??"";
        int turn=doc.GetProperty("Turn").GetInt32();
        if (string.IsNullOrWhiteSpace(game) || string.IsNullOrWhiteSpace(load) || !ExperimentFiles.ValidId(id) ||
            hash.Length!=64 || !hash.All(Uri.IsHexDigit) || plan.TargetTurn!=turn ||
            plan.ExpectedFingerprint!=null && !hash.Equals(plan.ExpectedFingerprint,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Unbound operator report.");
        var build=doc.TryGetProperty("Build",out var b) ? b.Deserialize<TrialBuild>() : null;
        if (build!=null && (!doc.TryGetProperty("Modules",out var m) ||
            !TrialBuild.SameGame(m.Deserialize<BridgeModulesDto>(),build.Game) || build.Game?.Contracts!=build.Contracts))
            throw new InvalidDataException("Inconsistent recording modules.");
        return new(plan,id!,game,load,turn,hash)
        {
            Build=build,Reentry=TrialReentry.FromReport(plan,id!,game,load,doc)
        };
    }

    internal bool Matches(GameOverviewDto g)=>g.IsInGame && g.GameId==Game && g.LoadId==Load && g.Turn==Turn &&
        g.Session?.PreparationState=="Held" && g.Session.PreparationId==Id && g.Session.PreparationTurn==Turn &&
        !g.Session.LoadingScreenVisible && g.CurrentSandboxState=="SandboxState_TurnMain" &&
        ArenaMatchRunner.IsMatchOngoing(g.EndGameStatus,g.CurrentSandboxState) && g.Spectator?.AllAiAutoPlay==true;

    internal async Task<GameOverviewDto> VerifyAsync(BridgeApiClient client,CancellationToken ct)
    {
        int[] seats=Enumerable.Range(0,Plan.SeatCount).ToArray();
        var g=await client.GetOverviewAsync(true,ct);
        RequireBuild(g.Modules);
        if (!Matches(g))throw new InvalidDataException("This report is not for the held starting turn. No player calls.");
        client.BindLiveMatch(g);client.BindPlayerTurn(Turn);
        for (int i=0;i<3;i++)
        {
            if (i>0)await Task.Delay(400,ct);
            var (frame,players)=await PlayerFrameBatch.CaptureAsync(client,Turn,seats,ct);
            if (!TrialBuild.SameGame(g.Modules,frame.Modules) || !Matches(frame) || frame.SandboxFrame<g.SandboxFrame || ScenarioRunner.InAutomaticBattlePhase(players) ||
                Plan.Check(players).Any() || ScenarioPlan.Fingerprint(players)!=Digest)
                throw new InvalidDataException("Player observations no longer match the report. No player calls.");
            ScenarioRunner.RequireBarrier(await client.GetTurnBarrierStatusAsync(ct),frame,seats);
            g=frame;
        }
        return g;
    }

    // A second CLI launched against the same held report must not race the first player call.
    // Consumed branches must be reloaded for a new trial, even after a network failure.
    internal static void Claim(string id,GameOverviewDto g,int lastPlayableTurn)
    {
        if (!ExperimentFiles.ValidId(id))throw new InvalidDataException("Invalid preparation.");
        Directory.CreateDirectory(ExperimentFiles.DirectoryPath);
        string path=HandoffFiles.ClaimPath(id);
        var stop=new ExperimentStop{Id=id,GameId=g.GameId,LoadId=g.LoadId,StartTurn=g.ReadTurn(),
            SeatCount=g.ReadSeatCount(),StopTurn=checked(lastPlayableTurn+1)};
        if (!stop.Matches(id,g.GameId,g.LoadId,g.ReadTurn(),g.ReadSeatCount()) ||
            g.Session?.PreparationId!=id || g.Session.PreparationState!="Held" ||
            g.Session.PreparationStopTurn>=0 || g.Session.PreparationResultHeld || g.Session.PreparationTurn!=g.Turn)
            throw new InvalidDataException("The local starting turn cannot be reserved.");
        try
        {
            using var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);
            JsonSerializer.Serialize(file,stop);
        }
        catch(IOException) {throw new IOException("Cannot claim this starting turn. An earlier run may have used it. Reload the original plan for a new trial.");}
    }
}
