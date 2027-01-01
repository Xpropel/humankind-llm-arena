using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

// Scheduler only. All views stay local to one capture. A model that needs
// to respond still obtains its own fresh, complete view immediately before use.
internal sealed record ReplyFrame(string GameId,string LoadId,int Frame,DateTimeOffset Captured,
    bool Advanced,IReadOnlyDictionary<int,ReplyFrame.Signal?> Seats)
{
    internal sealed record Signal(
        string[] Categories,
        string Signature,
        bool OwnTacticalPhase,
        bool HardLock,
        bool HasActionableBattlePhase = false,
        bool HasNonBattleMandatory = false)
    {
        internal DeploymentWake.Area[] Deployments {get;init;}=[];
    }

    internal static bool IsActionableBattlePhase(EmpireCompleteHumanView? view, BattleCompleteState? b)
    {
        if (view?.Meta == null || b == null || b.BattleGuid == 0UL) return false;
        string state = b.BattleState ?? string.Empty;
        if (state != BattlePhase.StateConfirmation &&
            state != BattlePhase.StateDeployment &&
            state != BattlePhase.StateContenderRound &&
            state != BattlePhase.StateResult &&
            state != BattlePhase.StateResultAcknowledge)
            return false;
        return MandatoryDecisionService.BattleRequiresViewerCommandNow(view, b);
    }

    // A missing IsAlive, seat 0 or frame 0 must not become a real observation.
    internal static void RequireExplicitMeta(string raw)
    {
        static JsonElement Single(JsonElement node,string key)
        {
            if (node.ValueKind==JsonValueKind.Object && node.EnumerateObject()
                .Where(p=>string.Equals(p.Name,key,StringComparison.OrdinalIgnoreCase)).Take(2).ToArray() is [var p])
                return p.Value;
            throw new InvalidDataException("Incomplete player identity in reply scan.");
        }
        using var doc=JsonDocument.Parse(raw);
        var m=Single(doc.RootElement,"Meta");
        if (Single(m,"IsAlive").ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
            !Single(m,"EmpireIndex").TryGetInt32(out _) || !Single(m,"Turn").TryGetInt32(out _) ||
            !Single(m,"SandboxFrame").TryGetInt32(out _) || !Single(m,"CapturedAtUtc").TryGetDateTimeOffset(out _) ||
            Single(m,"GameId").ValueKind!=JsonValueKind.String || Single(m,"LoadId").ValueKind!=JsonValueKind.String)
            throw new InvalidDataException("Invalid player identity in reply scan.");
    }

    internal static Signal? Describe(EmpireCompleteHumanView view)
    {
        if (!view.Meta.IsAlive)return null;
        var categories=MandatoryDecisionService.EvaluateSameTurnWakeUpItems(view)
            .Select(i=>i.Category).Distinct().ToArray();
        bool ownTactical=view.Military?.ActiveBattles?.Any(b=>TacticalRules.IsOurPhase(b,view.Meta.EmpireIndex))==true;
        bool actionableBattle=view.Military?.ActiveBattles?.Any(b=>IsActionableBattlePhase(view,b))==true;
        bool nonBattleMandatory=categories.Any(c=>!string.Equals(c,"ActiveBattle",StringComparison.OrdinalIgnoreCase));
        return new(categories,MandatoryDecisionService.BuildSameTurnWakeUpSignature(view),
            ownTactical,MandatoryDecisionService.HasUnresolvedHardEngineLocks(view),
            actionableBattle,nonBattleMandatory)
            {Deployments=ownTactical && actionableBattle ? DeploymentWake.Read(view) : []};
    }

    // The overview starts one new publication. Requests for different seats
    // never use a shared player endpoint or require separate fresh extractions.
    private static async Task<EmpireCompleteHumanView?[]> ReadSeats(BridgeApiClient bridge,
        int turn,int[] seats,CancellationToken ct)
    {
        using var cancel=CancellationTokenSource.CreateLinkedTokenSource(ct);
        return await Task.WhenAll(seats.Select(async seat=>
        {
            cancel.Token.ThrowIfCancellationRequested();
            try { return await bridge.ReadReplySeatAsync(seat,turn,cancel.Token); }
            catch { cancel.Cancel(); throw; }
        }));
    }

    internal static async Task<ReplyFrame> CaptureAsync(BridgeApiClient bridge,int turn,
        int[] seats,ReplyFrame? previous,bool afterReady,CancellationToken ct)
    {
        if (seats.Any(x=>x<0) || seats.Distinct().Count()!=seats.Length)
            throw new InvalidDataException("Ambiguous seat roster for reply scan.");
        var clock=previous?.Captured;
        int? minimumFrame=previous?.Frame;
        bool verifyAdvance=false;
        for(int attempt=0;attempt<5;attempt++)
        {
            ct.ThrowIfCancellationRequested();
            var game=await bridge.GetOverviewAsync(true,ct);
            ct.ThrowIfCancellationRequested();
            if (!game.IsInGame || string.IsNullOrWhiteSpace(game.GameId) || string.IsNullOrWhiteSpace(game.LoadId) ||
                game.SandboxFrame is not >=0 || game.CapturedAtUtc==default ||
                game.SandboxFrame<minimumFrame || game.CapturedAtUtc<clock ||
                previous!=null && (previous.GameId!=game.GameId || previous.LoadId!=game.LoadId ||
                    previous.Advanced))
                throw new InvalidDataException("Reply scan changed match or lost its clock.");
            if (game.SandboxFrame==minimumFrame && game.CapturedAtUtc==clock)
            {
                if (attempt<4)await Task.Delay(100,ct);
                continue;
            }
            int frame=game.ReadFrame();
            if (afterReady && turn<int.MaxValue && game.Turn==turn+1)
                return new(game.GameId,game.LoadId,frame,game.CapturedAtUtc,true,new Dictionary<int,Signal?>());
            if (verifyAdvance || game.Turn!=turn || game.MajorEmpires==null ||
                seats.Any(i=>game.MajorEmpires.Count(e=>e?.EmpireIndex==i)!=1))
                throw new InvalidDataException("Reply scan changed turn or lost its roster.");

            clock=game.CapturedAtUtc;
            minimumFrame=frame;
            var views=await ReadSeats(bridge,turn,seats,ct);
            ct.ThrowIfCancellationRequested();
            foreach(var v in views)
            {
                if (v==null || v.Meta.Turn==turn)continue;
                if (!afterReady || turn==int.MaxValue || v.Meta.Turn!=turn+1)
                    throw new InvalidDataException("Unexpected turn in compact reply scan.");
                verifyAdvance=true; // require a new host publication before accepting the transition
            }
            if ((seats.Length==0 || PlayerFrameBatch.SameCapture(game,seats,views,includeHexes:false)) &&
                views.All(v=>v!=null && v.Meta.BridgeVersion==game.PluginVersion &&
                    v.Meta.NumberOfMajorEmpires==game.NumberOfMajorEmpires && v.Meta.WorldWrap==game.WorldWrap &&
                    game.MajorEmpires.Single(e=>e?.EmpireIndex==v.Meta.EmpireIndex).IsAlive==v.Meta.IsAlive &&
                    v.UnavailableSections?.Contains("Domain1.Meta")==false &&
                    (!v.Meta.IsAlive || EmpireTurnToolSession.HasDecisionFrame(v))))
            {
                var signals=views.ToDictionary(v=>v!.Meta.EmpireIndex,v=>Describe(v!));
                ct.ThrowIfCancellationRequested();
                return new(game.GameId,game.LoadId,frame,game.CapturedAtUtc,false,signals);
            }
            // Another publication can replace a cached compact GET. Never mix
            // generations, even if the sandbox frame and turn did not change.
            if (attempt<4)await Task.Delay(100,ct);
        }
        throw new InvalidDataException("No complete reply scan available. Turn retained.");
    }
}
