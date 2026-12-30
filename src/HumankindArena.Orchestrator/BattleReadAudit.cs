using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

// Host-only diagnostic. The injected operations are a fresh seat observation and
// a read-only cursor. No order, controller, observer or game-start path is used.
internal static class BattleReadAudit
{
    internal const string Usage="audit-battle-reads --seat N --battle ID [--x X --y Y | --unit ID] [--page N] [--batch] or audit-battle-reads --seat N --battle ID --around --unit ID";
    internal sealed record Options(int Seat,ulong Battle,int? X,int? Y,ulong? Unit,int Page,bool Around=false,bool Batch=false,bool ExplicitPage=false)
    {
        internal static Options Parse(string[] args)
        {
            int? seat=null,x=null,y=null;
            ulong? battle=null,unit=null;
            int page=1;
            bool around=false,batch=false;
            var seen=new HashSet<string>();
            for (int i=0;i<args.Length;)
            {
                string option=args[i++];
                if (!seen.Add(option))throw new ArgumentException(Usage);
                if (option=="--around") { around=true; continue; }
                if (option=="--batch") { batch=true; continue; }
                if (i>=args.Length || !ulong.TryParse(args[i++],NumberStyles.None,CultureInfo.InvariantCulture,out var n))
                    throw new ArgumentException(Usage);
                switch (option)
                {
                    case "--seat" when n<=int.MaxValue: seat=(int)n;break;
                    case "--battle" when n>0: battle=n;break;
                    case "--unit" when n>0: unit=n;break;
                    case "--x" when n<=int.MaxValue: x=(int)n;break;
                    case "--y" when n<=int.MaxValue: y=(int)n;break;
                    case "--page" when n is >0 and <=int.MaxValue: page=(int)n;break;
                    default:throw new ArgumentException(Usage);
                }
            }
            if (seat==null || battle==null || x.HasValue!=y.HasValue || unit.HasValue && x.HasValue)
                throw new ArgumentException(Usage);
            if (around && (batch || !unit.HasValue || seen.Contains("--page")))throw new ArgumentException(Usage);
            return new(seat.Value,battle.Value,x,y,unit,page,around,batch,seen.Contains("--page"));
        }
    }

    internal static async Task<int> RunAsync(string[] args,CancellationToken ct)
    {
        var options=Options.Parse(args);
        using var bridge=new BridgeApiClient("http://127.0.0.1:18765");
        try
        {
            var game=await bridge.GetOverviewAsync(true,ct);
            if (!game.IsInGame || game.PluginVersion!=ArenaRelease.Current || options.Seat>=game.ReadSeatCount())
                throw new InvalidDataException();
            bridge.BindLiveMatch(game);
            bridge.BindPlayerTurn(game.ReadTurn());
            async Task<EmpireCompleteHumanView?> Capture(CancellationToken token)
            {
                var v=await bridge.GetEmpireHumanViewAsync(options.Seat,true,true,token);
                return v?.Meta.Turn==game.ReadTurn() && v.Meta.BridgeVersion==ArenaRelease.Current ? v : null;
            }
            return options.Around
                ? await AroundAsync(options,Capture,bridge.TryBattleTargetsAsync,Console.Out,ct)
                : options.Batch
                    ? await CompareBatchAsync(options,Capture,bridge.TryBattleCellAsync,bridge.TryBattleCellsBatchAsync,Console.Out,ct)
                    : await CompareAsync(options,Capture,bridge.TryBattleCellAsync,Console.Out,ct);
        }
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            Console.Error.WriteLine($"Battle read audit unavailable ({e.GetType().Name}). No orders sent.");
            return 1;
        }
    }

    internal static async Task<int> AroundAsync(Options o,Func<CancellationToken,Task<EmpireCompleteHumanView?>> capture,
        Func<BattleCellRequest,CancellationToken,Task<BattleTargetHighlights?>> inspect,TextWriter output,CancellationToken ct)
    {
        if (!o.Around || o.Unit is not ulong actor)throw new ArgumentException(Usage);
        ct.ThrowIfCancellationRequested();
        var before=await capture(ct);
        if (before?.Meta.EmpireIndex!=o.Seat || before.UnavailableSections?.Count!=0)
        {
            output.WriteLine(JsonSerializer.Serialize(new{seat=o.Seat,mode="around",verified=false,reason="No current seat frame.",orders=0}));
            return 2;
        }
        int calls=0;
        BattleCellRequest? selection=null;
        BattleTargetHighlights? answer=null;
        var timer=Stopwatch.StartNew();
        var result=await LiveBattleCellPanel.ReadAsync(before,o.Seat,before.Meta.Turn,
            $"battle:{o.Battle}:unit:{actor}:around",null,
            (_,_)=>throw new InvalidOperationException("Unexpected cursor operation."),ct,
            async (q,token)=>
            {
                calls++;
                selection=q;
                answer=await inspect(q,token);
                return answer;
            });
        timer.Stop();
        var after=calls==1 ? await capture(ct) : null;
        bool safe=calls==1 && selection!=null && answer!=null && BattleHighlightChecks.Safe(before,selection,answer);
        bool stable=safe && after!=null && PlayerViewBoundary.SameFrameScope(before,after) &&
            after.Meta.BridgeVersion==before.Meta.BridgeVersion && after.UnavailableSections?.Count==0 &&
            after.Meta.SandboxFrame>=answer!.Cursor.SandboxFrame && BattleHighlightChecks.CanQuery(after,selection!) &&
            answer.Tiles.All(tile=>BattleHighlightChecks.Contact(after,selection!,tile)!=null);
        bool verified=stable && result.Succeeded && result.AuditedActions.Count==0;
        output.WriteLine(JsonSerializer.Serialize(new
        {
            seat=o.Seat,battle=o.Battle,unit=actor,mode="around",turn=before.Meta.Turn,round=selection?.Round,
            calls,orders=result.AuditedActions.Count,verified,stable,elapsedMs=Math.Round(timer.Elapsed.TotalMilliseconds,2),
            frames=new int?[]{before.Meta.SandboxFrame,safe?answer!.Cursor.SandboxFrame:null,after?.Meta.SandboxFrame},
            highlights=verified ? answer!.Tiles.Count : (int?)null,
            cursorFailureFlags=safe ? answer!.CursorFailureFlags : null,
            status=verified ? "Verified" : calls==0 ? "NotSelectable" : safe ? "FrameChanged" : "Unverified"
        }));
        return verified ? 0 : 2;
    }

    private sealed record Read(BattleCellRequest Selection,BattleCellResult? Reply);
    private sealed record Pass(double Milliseconds,List<Read> Reads,ToolProcessOutcome Outcome)
    {
        public object Metrics(EmpireCompleteHumanView v)=>new
        {
            elapsedMs=Math.Round(Milliseconds,2),previews=Reads.Count,
            verified=Reads.Count(r=>Verified(v,r)),
            frames=Reads.Select(r=>r.Reply?.SandboxFrame).ToArray()
        };
    }

    private static bool Verified(EmpireCompleteHumanView view,Read read) =>
        read.Reply is {} result && TacticalRules.VisibleAttackTarget(view,read.Selection) &&
        (TacticalRules.AttackAction(result.Action) && TacticalRules.SafeAnswer(view,read.Selection,result) ||
            BattleRestrictionFlags.Match(result.ActionFailureMask) && TacticalGuard.SafeFailure(view,read.Selection,result));

    private static JsonNode? Content(BattleCellResult? result)
    {
        if (result==null)return null;
        var node=JsonSerializer.SerializeToNode(result)!.AsObject();
        node.Remove(nameof(BattleCellResult.SandboxFrame));
        return node;
    }

    internal static async Task<int> CompareAsync(Options o,Func<CancellationToken,Task<EmpireCompleteHumanView?>> capture,
        Func<BattleCellRequest,CancellationToken,Task<BattleCellResult?>> inspect,TextWriter output,CancellationToken ct)
    {
        int Stop(string reason)
        {
            output.WriteLine(JsonSerializer.Serialize(new {seat=o.Seat,battle=o.Battle,reason,equivalent=false,orders=0}));
            return 2;
        }
        bool Ready(EmpireCompleteHumanView? v) => v?.Meta.EmpireIndex==o.Seat && v.UnavailableSections?.Count==0 &&
            TacticalRules.Find(v,o.Battle) is {BattleState:"ContenderRound"} b && TacticalRules.IsOurPhase(b,o.Seat) &&
            b.Report?.Available==true && b.CurrentRound>=0 &&
            BattlePhase.ReportRoundMatches(b.BattleState,b.Report.SimulationBattleState,b.Report.RoundCount,b.CurrentRound);
        ct.ThrowIfCancellationRequested();
        var first=await capture(ct);
        if (first==null || !Ready(first))return Stop("No active participant round for this seat.");
        var battle=TacticalRules.Find(first,o.Battle)!;
        bool SameRound(EmpireCompleteHumanView? v,int minimumFrame) => v!=null && Ready(v) &&
            PlayerViewBoundary.SameFrameScope(first,v) && v.Meta.BridgeVersion==first.Meta.BridgeVersion &&
            v.Meta.SandboxFrame>=minimumFrame && TacticalRules.Find(v,o.Battle) is {} b &&
            b.CurrentRound>=0 && battle.CurrentRound>=0 && b.CurrentRound==battle.CurrentRound &&
            b.ViewerTurn.CurrentTurn>=0 && battle.ViewerTurn.CurrentTurn>=0 && b.ViewerTurn.CurrentTurn==battle.ViewerTurn.CurrentTurn &&
            b.AttackerEmpireIndex>=0 && battle.AttackerEmpireIndex>=0 && b.AttackerEmpireIndex==battle.AttackerEmpireIndex &&
            b.DefenderEmpireIndex>=0 && battle.DefenderEmpireIndex>=0 && b.DefenderEmpireIndex==battle.DefenderEmpireIndex &&
            b.ViewerTurn.OwnGroupRole==battle.ViewerTurn.OwnGroupRole;
        string selector;
        if (o.Unit is ulong unit)selector=$"battle:{o.Battle}:unit:{unit}:targets";
        else
        {
            int width=first.Meta.WorldWidth;
            if (width<=0)return Stop("No readable map.");
            var tile=TacticalRules.VisibleOpponents(first,battle).Select(u=>(int?)u.TileIndex)
                .Concat(battle.ViewerTurn.VisibleFortifications.Where(w=>w.TileIndex>=0 && w.EmpireIndex>=0 && w.EmpireIndex!=o.Seat && w.HealthRatio>0 &&
                    w.Visible(first,battle)).Select(w=>(int?)w.TileIndex)).Order().FirstOrDefault();
            if (tile==null)return Stop("No currently visible contact.");
            selector=$"battle:{o.Battle}:attacks:{o.X??tile.Value%width}:{o.Y??tile.Value/width}";
        }

        async Task<Pass> Measure(EmpireCompleteHumanView v,bool serial)
        {
            var reads=new List<Read>();
            // Both passes enter exactly the production menu. Only the scheduling
            // of the read callback changes. Keep results in selection order.
            using var gate=new SemaphoreSlim(1,1);
            async Task<BattleCellResult?> Probe(BattleCellRequest q,CancellationToken token)
            {
                int i;
                lock (reads) { i=reads.Count;reads.Add(new(q,null)); }
                if (serial)await gate.WaitAsync(token);
                try
                {
                    var reply=await inspect(q,token);
                    lock (reads) reads[i]=new(q,reply);
                    return reply;
                }
                finally { if (serial)gate.Release(); }
            }
            var watch=Stopwatch.StartNew();
            var outcome=await LiveBattleChoices.ReadAsync(v,o.Seat,v.Meta.Turn,selector.Split(':'),
                o.Page.ToString(CultureInfo.InvariantCulture),Probe,ct);
            return new(watch.Elapsed.TotalMilliseconds,reads,outcome);
        }

        var serial=await Measure(first,true);
        if (serial.Reads.Count==0)return Stop("No visible pairs on the selected page.");
        var middle=await capture(ct);
        bool Current(EmpireCompleteHumanView v,Read r) => !(r.Reply?.SandboxFrame>v.Meta.SandboxFrame) &&
            TacticalRules.Same(r.Selection,TacticalRules.Select(v,o.Battle,r.Selection.Unit,r.Selection.To,"inspect")) &&
            TacticalRules.VisibleAttackTarget(v,r.Selection);
        if (middle==null || !SameRound(middle,first.Meta.SandboxFrame) || !serial.Reads.All(r=>Current(middle,r)))
            return Stop("Battle changed after sequential reads.");
        var parallel=await Measure(middle,false);
        var final=await capture(ct);
        bool sameInputs=serial.Reads.Count==parallel.Reads.Count && serial.Reads.Zip(parallel.Reads)
            .All(p=>TacticalRules.Same(p.First.Selection,p.Second.Selection));
        bool stable=SameRound(final,middle.Meta.SandboxFrame) && parallel.Reads.All(r=>Current(final!,r));
        bool equivalent=stable && sameInputs && serial.Outcome.Succeeded && parallel.Outcome.Succeeded &&
            serial.Outcome.AuditedActions.Count==0 && parallel.Outcome.AuditedActions.Count==0 &&
            serial.Outcome.Feedback==parallel.Outcome.Feedback && serial.Reads.Zip(parallel.Reads).All(p=>
                Verified(first,p.First) && Verified(middle,p.Second) &&
                JsonNode.DeepEquals(Content(p.First.Reply),Content(p.Second.Reply)));
        output.WriteLine(JsonSerializer.Serialize(new
        {
            seat=o.Seat,battle=o.Battle,turn=first.Meta.Turn,round=battle.CurrentRound,page=o.Page,
            mode=o.Unit.HasValue?"targets":"attacks",sameInputs,stable,equivalent,orders=0,
            observationFrames=new int?[]{first.Meta.SandboxFrame,middle.Meta.SandboxFrame,final?.Meta.SandboxFrame},
            sequential=serial.Metrics(first),parallel=parallel.Metrics(middle),
            speedup=equivalent && parallel.Milliseconds>0 ? Math.Round(serial.Milliseconds/parallel.Milliseconds,2) : (double?)null
        }));
        return equivalent ? 0 : 2;
    }

    internal static async Task<int> CompareBatchAsync(
        Options o,
        Func<CancellationToken,Task<EmpireCompleteHumanView?>> capture,
        Func<BattleCellRequest,CancellationToken,Task<BattleCellResult?>> inspectSingle,
        Func<IReadOnlyList<BattleCellRequest>,CancellationToken,Task<BattleCellResult?[]?>> inspectBatch,
        TextWriter output,
        CancellationToken ct)
    {
        int Stop(string reason)
        {
            output.WriteLine(JsonSerializer.Serialize(new {seat=o.Seat,battle=o.Battle,mode="batch",reason,equivalent=false,orders=0}));
            return 2;
        }
        bool Ready(EmpireCompleteHumanView? v) => v?.Meta.EmpireIndex==o.Seat && v.UnavailableSections?.Count==0 &&
            TacticalRules.Find(v,o.Battle) is {BattleState:"ContenderRound"} b && TacticalRules.IsOurPhase(b,o.Seat) &&
            b.Report?.Available==true && b.CurrentRound>=0 &&
            BattlePhase.ReportRoundMatches(b.BattleState,b.Report.SimulationBattleState,b.Report.RoundCount,b.CurrentRound);
        ct.ThrowIfCancellationRequested();
        var first=await capture(ct);
        if (first==null || !Ready(first))return Stop("No active participant round for this seat.");
        var battle=TacticalRules.Find(first,o.Battle)!;
        bool SameRound(EmpireCompleteHumanView? v,int minimumFrame) => v!=null && Ready(v) &&
            PlayerViewBoundary.SameFrameScope(first,v) && v.Meta.BridgeVersion==first.Meta.BridgeVersion &&
            v.Meta.SandboxFrame>=minimumFrame && TacticalRules.Find(v,o.Battle) is {} b &&
            b.CurrentRound>=0 && battle.CurrentRound>=0 && b.CurrentRound==battle.CurrentRound &&
            b.ViewerTurn.CurrentTurn>=0 && battle.ViewerTurn.CurrentTurn>=0 && b.ViewerTurn.CurrentTurn==battle.ViewerTurn.CurrentTurn &&
            b.AttackerEmpireIndex>=0 && battle.AttackerEmpireIndex>=0 && b.AttackerEmpireIndex==battle.AttackerEmpireIndex &&
            b.DefenderEmpireIndex>=0 && battle.DefenderEmpireIndex>=0 && b.DefenderEmpireIndex==battle.DefenderEmpireIndex &&
            b.ViewerTurn.OwnGroupRole==battle.ViewerTurn.OwnGroupRole;
        int? fixedTargetTile=null;
        if (!o.Unit.HasValue)
        {
            int width=first.Meta.WorldWidth,height=first.Meta.WorldHeight;
            if (width<=0 || height<=0)return Stop("No readable map.");
            if (o.X.HasValue && o.Y.HasValue)
            {
                if (o.X.Value>=width || o.Y.Value>=height || (long)o.Y.Value*width+o.X.Value>int.MaxValue)
                    return Stop("No currently visible contact.");
                fixedTargetTile=o.Y.Value*width+o.X.Value;
            }
            else
            {
                fixedTargetTile=TacticalRules.VisibleOpponents(first,battle).Select(u=>(int?)u.TileIndex)
                    .Concat(battle.ViewerTurn.VisibleFortifications.Where(w=>w.TileIndex>=0 && w.EmpireIndex>=0 && w.EmpireIndex!=o.Seat && w.HealthRatio>0 &&
                        w.Visible(first,battle)).Select(w=>(int?)w.TileIndex)).Order().FirstOrDefault();
                if (!fixedTargetTile.HasValue)return Stop("No currently visible contact.");
            }
        }

        BattleCellRequest[] SelectTargets(EmpireCompleteHumanView v)
        {
            if (TacticalRules.Find(v,o.Battle) is not {} b || b.Report?.Units==null)return Array.Empty<BattleCellRequest>();
            var visible=TacticalRules.VisibleOpponents(v,b).Select(u=>u.TileIndex)
                .Concat(b.ViewerTurn.VisibleFortifications.Where(w=>w.TileIndex>=0 && w.EmpireIndex>=0 && w.EmpireIndex!=o.Seat && w.HealthRatio>0 && w.Visible(v,b))
                    .Select(w=>w.TileIndex)).Distinct().Order().ToArray();
            var actors=b.Report.Units.Where(u=>TacticalRules.CanSelect(b,u,o.Seat,TacticalRules.Attack) ||
                TacticalRules.CanSelect(b,u,o.Seat,TacticalRules.Breach))
                .Select(u=>u.BattleUnitGuid).Distinct().Order().ToArray();
            if (o.Unit is ulong unit)
            {
                if (!actors.Contains(unit))return Array.Empty<BattleCellRequest>();
                actors=[unit];
            }
            else
            {
                if (!fixedTargetTile.HasValue || !visible.Contains(fixedTargetTile.Value))return Array.Empty<BattleCellRequest>();
                visible=[fixedTargetTile.Value];
            }
            var all=(from who in actors from tile in visible
                     let q=TacticalRules.Select(v,o.Battle,who,tile,"inspect")
                     where q!=null && TacticalRules.VisibleAttackTarget(v,q)
                     select q).ToArray();
            return o.ExplicitPage
                ? all.Skip((o.Page-1)*LiveBattleChoices.Size).Take(LiveBattleChoices.Size).ToArray()
                : all;
        }

        var firstTargets=SelectTargets(first);
        if (firstTargets.Length==0)return Stop("No visible pairs on the selected page.");

        var serialReads=new List<Read>(firstTargets.Length);
        var serialWatch=Stopwatch.StartNew();
        foreach (var q in firstTargets)
        {
            ct.ThrowIfCancellationRequested();
            var reply=await inspectSingle(q,ct);
            serialReads.Add(new(q,reply));
        }
        serialWatch.Stop();

        var middle=await capture(ct);
        bool Current(EmpireCompleteHumanView v,Read r) => !(r.Reply?.SandboxFrame>v.Meta.SandboxFrame) &&
            TacticalRules.Same(r.Selection,TacticalRules.Select(v,o.Battle,r.Selection.Unit,r.Selection.To,"inspect")) &&
            TacticalRules.VisibleAttackTarget(v,r.Selection);
        if (middle==null || !SameRound(middle,first.Meta.SandboxFrame) || !serialReads.All(r=>Current(middle,r)))
            return Stop("Battle changed after sequential reads.");

        var secondTargets=SelectTargets(middle);
        var batchReads=new List<Read>(secondTargets.Length);
        int chunks=0;
        bool batchFailed=false;
        var batchWatch=Stopwatch.StartNew();
        for (int offset=0;offset<secondTargets.Length;offset+=LiveBattleChoices.Size)
        {
            ct.ThrowIfCancellationRequested();
            int len=Math.Min(LiveBattleChoices.Size,secondTargets.Length-offset);
            var chunk=new BattleCellRequest[len];
            Array.Copy(secondTargets,offset,chunk,0,len);
            chunks++;
            var replies=await inspectBatch(chunk,ct);
            if (replies==null || replies.Length!=len)
            {
                batchFailed=true;
                for (int k=0;k<len;k++)batchReads.Add(new(chunk[k],null));
            }
            else
            {
                for (int k=0;k<len;k++)batchReads.Add(new(chunk[k],replies[k]));
            }
        }
        batchWatch.Stop();

        var final=await capture(ct);
        bool sameInputs=serialReads.Count==batchReads.Count && serialReads.Zip(batchReads)
            .All(p=>TacticalRules.Same(p.First.Selection,p.Second.Selection));
        bool stable=SameRound(final,middle.Meta.SandboxFrame) && batchReads.All(r=>Current(final!,r));
        var mismatches=new List<int>();
        int matched=0;
        int pairCount=Math.Min(serialReads.Count,batchReads.Count);
        for (int i=0;i<pairCount;i++)
        {
            bool ok=Verified(first,serialReads[i]) && Verified(middle,batchReads[i]) &&
                JsonNode.DeepEquals(Content(serialReads[i].Reply),Content(batchReads[i].Reply));
            if (ok)matched++;
            else mismatches.Add(i);
        }
        bool equivalent=stable && sameInputs && !batchFailed && serialReads.Count>0 && mismatches.Count==0;
        double serialMs=serialWatch.Elapsed.TotalMilliseconds;
        double batchMs=batchWatch.Elapsed.TotalMilliseconds;
        output.WriteLine(JsonSerializer.Serialize(new
        {
            seat=o.Seat,battle=o.Battle,turn=first.Meta.Turn,round=battle.CurrentRound,
            page=o.ExplicitPage?o.Page:(int?)null,mode="batch",
            targetAxis=o.Unit.HasValue?"targets":"attacks",
            targets=serialReads.Count,chunks,sameInputs,stable,equivalent,matched,mismatches,orders=0,
            observationFrames=new int?[]{first.Meta.SandboxFrame,middle.Meta.SandboxFrame,final?.Meta.SandboxFrame},
            sequential=new
            {
                elapsedMs=Math.Round(serialMs,2),previews=serialReads.Count,
                verified=serialReads.Count(r=>Verified(first,r)),
                frames=serialReads.Select(r=>r.Reply?.SandboxFrame).ToArray()
            },
            batched=new
            {
                elapsedMs=Math.Round(batchMs,2),previews=batchReads.Count,chunks,
                verified=batchReads.Count(r=>Verified(middle,r)),
                frames=batchReads.Select(r=>r.Reply?.SandboxFrame).ToArray()
            },
            speedup=equivalent && batchMs>0 ? Math.Round(serialMs/batchMs,2) : (double?)null
        }));
        return equivalent ? 0 : 2;
    }
}
