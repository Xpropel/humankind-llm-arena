using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

// Host-only. The only injected operations are player capture, formation menu
// and cursor preview. Never publish the captured view or any raw panel text.
internal static partial class MilitaryReadAudit
{
    internal const string Usage="audit-military-reads --seat N [--turn T] (--army ID [--forest | --target ID --x X --y Y] | --completed ID | --squadron ID --units CSV --x X --y Y)";
    internal sealed record Options(int Seat,int? Turn,ulong Id,string Mode,ulong[] Units,int? X,int? Y,ulong? Target=null)
    {
        internal static Options Parse(string[] args)
        {
            var values=new Dictionary<string,string>();
            bool forest=false;
            for (int i=0;i<args.Length;i++)
            {
                if (args[i]=="--forest")
                {
                    if (forest)throw new ArgumentException(Usage);
                    forest=true;
                    continue;
                }
                if (i+1>=args.Length || args[i] is not ("--seat" or "--turn" or "--army" or "--squadron" or
                    "--completed" or "--target" or "--units" or "--x" or "--y") || !values.TryAdd(args[i],args[i+1]))
                    throw new ArgumentException(Usage);
                i++;
            }
            int Number(string flag)=>int.TryParse(values.GetValueOrDefault(flag),NumberStyles.None,
                CultureInfo.InvariantCulture,out var n)?n:throw new ArgumentException(Usage);
            var kinds=values.Keys.Where(k=>k is "--army" or "--completed" or "--squadron").ToArray();
            if (kinds.Length!=1 || !ulong.TryParse(values[kinds[0]],NumberStyles.None,CultureInfo.InvariantCulture,
                out var id) || id==0)throw new ArgumentException(Usage);
            bool air=kinds[0]=="--squadron";
            ulong? target=null;
            if (values.TryGetValue("--target",out var selection))
            {
                if (kinds[0]!="--army" || !ulong.TryParse(selection,NumberStyles.None,CultureInfo.InvariantCulture,
                    out var other) || other==0 || other==id)throw new ArgumentException(Usage);
                target=other;
            }
            if (forest && (kinds[0]!="--army" || target.HasValue))throw new ArgumentException(Usage);
            bool position=air || target.HasValue;
            ulong[] units=[];
            if (air && !FieldIdentity.TryUnits(values.GetValueOrDefault("--units"),out units) ||
                !air && values.ContainsKey("--units") || !position && values.Keys.Any(k=>k is "--x" or "--y"))
                throw new ArgumentException(Usage);
            return new(Number("--seat"),values.ContainsKey("--turn")?Number("--turn"):null,id,
                forest?"forest":target.HasValue?"engagement":kinds[0][2..],units,position?Number("--x"):null,position?Number("--y"):null,target);
        }
    }

    internal static async Task<int> RunAsync(string[] args,CancellationToken ct)
    {
        var o=Options.Parse(args);
        using var bridge=new BridgeApiClient(new HttpClient(new HttpClientHandler
        {
            AllowAutoRedirect=false,UseProxy=false,AutomaticDecompression=DecompressionMethods.GZip|DecompressionMethods.Deflate
        }) {BaseAddress=new Uri("http://127.0.0.1:18765"),Timeout=TimeSpan.FromSeconds(45)});
        try
        {
            var g=await bridge.GetOverviewAsync(true,ct);
            if (!g.IsInGame || g.PluginVersion!=ArenaRelease.Current || o.Seat>=g.ReadSeatCount() ||
                o.Turn.HasValue && o.Turn!=g.ReadTurn())throw new InvalidDataException();
            bridge.BindLiveMatch(g);
            bridge.BindPlayerTurn(g.ReadTurn());
            async Task<EmpireCompleteHumanView?> Capture(CancellationToken token)
            {
                var v=await bridge.GetEmpireHumanViewAsync(o.Seat,true,true,token);
                return v?.Meta.Turn==g.ReadTurn() && v.Meta.GameId==g.GameId && v.Meta.LoadId==g.LoadId &&
                    v.Meta.BridgeVersion==g.PluginVersion?v:null;
            }
            return await ReadAsync(o,Capture,bridge.TryFormationMenuAsync,bridge.TryStrikePreviewAsync,Console.Out,ct,
                bridge.TryPreviewBattleAsync,bridge.TryCombatPreviewAsync,bridge.TryPreviewArmyRouteAsync);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            Console.Error.WriteLine($"Military audit unavailable ({ex.GetType().Name}). No order endpoints used.");
            return 1;
        }
    }

    private static readonly string[] CostFields=["HealCost","HealCostExact","HealCostKnown","UpgradeTotalCost"];
    private static readonly string[] ReceivedFields=["TurnCompleted","ScienceRewardReceivedExact","FoodRewardReceivedExact",
        "MoneyRewardReceivedExact","FameRewardReceivedExact","InfluenceRewardReceivedExact","PopulationRewardReceivedExact"];

    // Preserve a reported zero and false. Never report an empty result list as
    // evidence for its item type. Store only the property name, not its value.
    private static void Presence<T>(T row,SortedSet<string> present,string[]? keys=null)
    {
        var element=JsonSerializer.SerializeToElement(row);
        foreach (var field in element.EnumerateObject())
        {
            if (keys!=null && !keys.Contains(field.Name))continue;
            var v=field.Value;
            if (v.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined ||
                v.ValueKind==JsonValueKind.String && string.IsNullOrWhiteSpace(v.GetString()) ||
                v.ValueKind==JsonValueKind.Array && v.GetArrayLength()==0 ||
                field.Name=="EmpireIndex" && v.GetInt32()<0)continue;
            present.Add(typeof(T).Name+"."+field.Name);
        }
    }

    private static ActiveRansackDto? Completion(EmpireCompleteHumanView v,ulong id)
    {
        var rows=v.Military.CompletedRansacks?.Where(r=>r?.ArmyGuid==id && FieldIdentity.OwnRansackResult(v,r))
            .Take(2).ToArray();
        return rows?.Length==1?rows[0]:null;
    }

    internal static async Task<int> ReadAsync(Options o,Func<CancellationToken,Task<EmpireCompleteHumanView?>> capture,
        Func<FormationSelection,CancellationToken,Task<FormationMenu?>> menu,
        Func<StrikeSelection,CancellationToken,Task<StrikeAnswer?>> preview,TextWriter output,CancellationToken ct,
        Func<int,BattlePreviewRequestDto,CancellationToken,Task<BattlePreviewDto?>>? battle=null,
        Func<NativeCombatQueryRequest,EmpireCompleteHumanView,CancellationToken,Task<NativeCombatQueryResponse?>>? forest=null,
        Func<int,RoutePreviewRequestDto,CancellationToken,Task<RoutePreviewResponseDto?>>? path=null)
    {
        ct.ThrowIfCancellationRequested();
        int calls=0,orders=0;
        var first=await capture(ct);
        bool Current(EmpireCompleteHumanView? v)=>v?.Meta?.EmpireIndex==o.Seat && v.Meta.Turn>=0 &&
            (!o.Turn.HasValue || v.Meta.Turn==o.Turn) && v.Meta.SandboxFrame>=0 && v.Map.HexTilesIncluded &&
            !string.IsNullOrWhiteSpace(v.Meta.GameId) && !string.IsNullOrWhiteSpace(v.Meta.LoadId) &&
            v.Meta.BridgeVersion==ArenaRelease.Current && v.UnavailableSections?.Count==0;
        var watch=Stopwatch.StartNew();
        var sheet=new SortedSet<string>(StringComparer.Ordinal);
        var panels=new SortedSet<string>(StringComparer.Ordinal);
        EmpireCompleteHumanView? last=null;
        int? responseFrame=null,visibleEffects=null;
        bool? accepted=null;
        BattlePreviewDto? engagement=null;
        ForestReport? forestReport=null;
        int Finish(bool ok)
        {
            watch.Stop();
            output.WriteLine(JsonSerializer.Serialize(new{seat=o.Seat,mode=o.Mode,turn=first?.Meta.Turn,
                verified=ok,firstFrame=first?.Meta.SandboxFrame,responseFrame=ok?responseFrame:null,
                lastFrame=Current(last) && PlayerViewBoundary.SameFrameScope(first,last)?last?.Meta.SandboxFrame:null,
                queries=calls,orders,elapsedMs=watch.ElapsedMilliseconds,previewValid=ok?accepted:null,
                visibleEffects=ok?visibleEffects:null,directOrderAllowed=ok?engagement?.DirectOrderAllowed:null,
                battleCreationAllowed=ok?engagement?.BattleCreationAllowed:null,
                attackDiplomaticAbility=ok?engagement?.AttackDiplomaticAbility:null,
                isFinished=ok?engagement?.IsFinished:null,forest=ok?forestReport:null,
                snapshotFields=ok?sheet.ToArray():[],
                onDemandFields=ok?panels.ToArray():[]}));
            return ok?0:2;
        }
        if (!Current(first) || first==null)return Finish(false);
        bool Stable()=>Current(last) && PlayerViewBoundary.SameFrameScope(first,last) &&
            last!.Meta.SandboxFrame>=first.Meta.SandboxFrame &&
            (!responseFrame.HasValue || last.Meta.SandboxFrame>=responseFrame);
        if (o.Mode=="completed")
        {
            var row=Completion(first,o.Id);
            if (row==null || !EnginePanelInspector.InspectPanel(first,"military","operations")
                .Contains($"completed T{row.TurnCompleted} at ({row.Column},{row.Row})",StringComparison.Ordinal))
                return Finish(false);
            last=await capture(ct);
            if (!Stable() || Completion(last!,o.Id) is not {} copy ||
                JsonSerializer.Serialize(row)!=JsonSerializer.Serialize(copy))return Finish(false);
            Presence(row,sheet,ReceivedFields);
            return Finish(true);
        }

        bool air=o.Mode=="squadron";
        var source=FormationRoster.Select(first,air,o.Id);
        if (source==null)return Finish(false);
        if (o.Mode=="forest")
        {
            if (forest==null || path==null || FieldIdentity.Visible(first,source.Tile)==null)return Finish(false);
            var q=new NativeCombatQueryRequest{Viewer=o.Seat,GameId=first.Meta.GameId,LoadId=first.Meta.LoadId,
                Turn=first.Meta.Turn,ArmyGuid=o.Id,Kind=CombatPreviewChecks.CutForestKind};
            calls++;
            var raw=await forest(q,first,ct);
            if (raw?.Succeeded!=true || !CombatPreviewChecks.SafeResponse(first,first,q,raw) ||
                raw.CutForest?.Targets==null)return Finish(false);
            responseFrame=raw.SandboxFrame;
            last=await capture(ct);
            if (!Stable() || !source.Matches(last!) || !ForestStable(first,last!,q,raw))return Finish(false);
            var frame=last!;
            var routes=new Dictionary<int,(RoutePreviewRequestDto Query,RoutePreviewResponseDto? Response)>();
            foreach(var tile in EligibleForest(raw.CutForest))
            {
                ct.ThrowIfCancellationRequested();
                if (tile.TileIndex==source.Tile ||
                    !PreparationOrder.FieldSourceCurrent(first,o.Id,tile.TileIndex,true) ||
                    !PreparationOrder.FieldSourceCurrent(frame,o.Id,tile.TileIndex,true))continue;
                // The native FillAvailableCutForest search is limited to this turn.
                // A read never changes that horizon or submits a GoTo order.
                var requestPath=new RoutePreviewRequestDto {ArmyGuid=o.Id,LoadId=first.Meta.LoadId,
                    ExpectedTurn=first.Meta.Turn,ExpectedOriginTileIndex=source.Tile,TargetTileIndex=tile.TileIndex,
                    Options=new(){MaxTurns=1}};
                calls++;
                routes.Add(tile.TileIndex,(requestPath,await path(o.Seat,requestPath,ct)));
            }
            if (routes.Count!=0)
            {
                last=await capture(ct);
                if (!Stable() || last!.Meta.SandboxFrame<frame.Meta.SandboxFrame || !source.Matches(last) ||
                    !ForestStable(first,last,q,raw))return Finish(false);
            }
            forestReport=ForestEvidence(first,frame,last!,source,raw.CutForest,routes);
            Presence(raw.CutForest,panels);
            foreach(var t in EligibleForest(raw.CutForest))Presence(t,panels);
            return Finish(true);
        }
        if (o.Mode=="engagement")
        {
            if (battle==null || o.Target is not ulong target || o.X is not int x || o.Y is not int y ||
                !ToolSessionContext.IsValidWorldCoord(x,y,first.Meta) || (long)y*first.Meta.WorldWidth+x>int.MaxValue)
                return Finish(false);
            int tile=y*first.Meta.WorldWidth+x;
            var q=InspectionAndMetaToolHandler.BuildBattlePreviewRequest(new(){
                {"targetArmyId",target.ToString(CultureInfo.InvariantCulture)}},first,o.Id).Request;
            bool Contact(EmpireCompleteHumanView v,out int opponent)
            {
                opponent=-1;
                if (q==null || FieldIdentity.Army(v,o.Id) is not {} a || FieldIdentity.Visible(v,a.TileIndex)==null ||
                    v.Map.ExploredHexTiles.Count(h=>h.TileIndex==tile)!=1 ||
                    FieldIdentity.VisibleForeignArmy(v,tile) is not {} foe || foe.ArmyGuid!=target ||
                    v.Military.VisibleForeignArmies.Count(f=>f.ArmyGuid==target)!=1 ||
                    InspectionAndMetaToolHandler.TryPreflightBattlePreview(v,a,q).IsBlocked)return false;
                opponent=foe.OwnerEmpireIndex;
                return true;
            }
            if (q==null || !Contact(first,out int owner))return Finish(false);
            calls++;
            var p=await battle(o.Seat,q,ct);
            // The game can refuse a combination even when both contacts are still
            // visible. Keep that answer separate from a missing read or order eligibility.
            if (p==null || !PlayerViewBoundary.Matches(o.Seat,q,p) || !p.Succeeded ||
                p.DefenderEmpireIndex!=owner || p.BattleTileIndex!=tile || p.EngineValid==null ||
                p.IsFinished==null || p.ResultFrame is not int at || at<first.Meta.SandboxFrame ||
                p.AttackerTileIndex!=FieldIdentity.Army(first,o.Id)?.TileIndex ||
                p.AttackerPositionTileIndex!=p.AttackerTileIndex ||
                p.IsValid && !PlayerViewBoundary.VisibleBattlePreview(first,q,p))return Finish(false);
            responseFrame=at;
            last=await capture(ct);
            if (!Stable() || !source.Matches(last!) || !Contact(last!,out int currentOwner) ||
                currentOwner!=owner || FieldIdentity.Army(last!,o.Id)?.TileIndex!=p.AttackerTileIndex)return Finish(false);
            engagement=p;
            accepted=p.EngineValid;
            Presence(p,panels,["EngineValid","IsFinished","DirectOrderAllowed","BattleCreationAllowed","AttackDiplomaticAbility"]);
            return Finish(true);
        }
        if (!air)
        {
            FormationMenu? response=null;
            var result=await LiveFormationPanel.ReadAsync(first,o.Seat,first.Meta.Turn,$"actions:army:{o.Id}",null,
                async (q,token)=>{calls++;return response=await menu(q,token);},ct);
            orders=result.AuditedActions.Count;
            if (!result.Succeeded || orders!=0 || calls!=1 || response?.Safe(source)!=true ||
                !response.InView(first))return Finish(false);
            responseFrame=response.Frame;
            last=await capture(ct);
            if (!Stable() || !source.Matches(last!) || !response.InView(last!) ||
                FieldIdentity.Army(first,o.Id) is not {} a || FieldIdentity.Army(last!,o.Id) is not {} b ||
                !FormationQuoteScope.Safe(first,a) || !FormationQuoteScope.Safe(last!,b) ||
                a.HealCost!=b.HealCost || a.HealCostKnown!=b.HealCostKnown || a.HealCostExact!=b.HealCostExact ||
                a.UpgradeTotalCost!=b.UpgradeTotalCost ||
                JsonSerializer.Serialize(a.OwnCondition?.HealQuote)!=JsonSerializer.Serialize(b.OwnCondition?.HealQuote) ||
                JsonSerializer.Serialize(a.OwnCondition?.UpgradeQuote)!=JsonSerializer.Serialize(b.OwnCondition?.UpgradeQuote))
                return Finish(false);
            Presence(a,sheet,CostFields);
            foreach (var button in response.Buttons)Presence(button,panels);
            return Finish(true);
        }

        StrikeAnswer? answer=null;
        StrikeSelection? request=null;
        string selector=$"bombard:air_strike:{o.Id}:{string.Join(",",o.Units)}:{o.X}:{o.Y}";
        var reply=await LiveStrikePanel.ReadAsync(first,o.Seat,first.Meta.Turn,selector,null,
            async (q,token)=>{calls++;request=q;return answer=await preview(q,token);},ct);
        orders=reply.AuditedActions.Count;
        if (!reply.Succeeded || calls!=1 || orders!=0 || request==null || answer==null ||
            !StrikePreviewRules.Safe(first,request,answer))return Finish(false);
        responseFrame=answer.SandboxFrame;
        last=await capture(ct);
        if (!Stable() || !source.Matches(last!) || !StrikePreviewRules.Current(last!,request) ||
            FieldIdentity.Visible(first,request.Tile) is not {} old || FieldIdentity.Visible(last!,request.Tile) is not {} now ||
            old.VisibleDistrictGuid!=now.VisibleDistrictGuid || old.TerritoryIndex!=now.TerritoryIndex ||
            answer.Preview.Results.Any(r=>!StrikePreviewRules.MatchesTarget(last!,request,r)))return Finish(false);
        accepted=answer.Preview.IsValid;
        visibleEffects=answer.Preview.Results.Count;
        Presence(answer.Preview,panels);
        foreach (var target in answer.Preview.Results)Presence(target,panels);
        return Finish(true);
    }
}
