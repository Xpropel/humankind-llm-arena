using System.Globalization;
using System.Text;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

/// <summary>
/// Handles all Zone A non-terminal HUD tools: view_panel, read_manual, map_atlas, map_city, map_hex, map_pins,
/// map_route, battle_preview, inspect_definition, save_notes, send_feedback.
/// </summary>
public sealed partial class InspectionAndMetaToolHandler : ITurnToolHandler
{
    private const int ManualChapterMaxChars = 16000;

    internal static string SanitizeWithWarning(string? text) => EnginePanelInspector.SanitizePlayerText(text);

    private static ToolProcessOutcome RenderCityMap(ToolSessionContext ctx,EmpireCompleteHumanView view,
        List<(GameActionCommandDto Cmd,GameActionResultDto Res)> audited,PlacementRead observation,CityMapQuery query)
    {
        var (cityId,previewItem,compact,freeOnly,page,x,y,queued,check)=query;
        var live=observation.Placement;
        string cityRaw = LiveMapDatabase.ExecuteMapCity(observation.View,cityId,live?.Build.DefinitionName??previewItem,compact,freeOnly,live,page,pageSize: null,highCapacity: ResolvePanelHighCapacity(ctx));
        if (cityRaw.StartsWith("ERROR [PlacementUnverified]",StringComparison.Ordinal))
            return new(false,SanitizeWithWarning(cityRaw),audited,view,"PlacementUnverified",cityId??"");
        if (cityRaw.StartsWith("ERROR [InvalidPage]",StringComparison.Ordinal))
            return new(false,cityRaw,audited,view,"InvalidPage");
        bool ok = !cityRaw.StartsWith("ERROR:", StringComparison.OrdinalIgnoreCase);
        if (ok && WonderMenuGate.Notice(observation,view,ctx.EmpireIndex,ctx.Turn,cityId,previewItem,x,y,queued,ctx) is string note)
            cityRaw=note+"\n"+cityRaw;
        else if (ok && x.HasValue && y.HasValue)
        {
            bool snapshotOnly=live?.SnapshotOnlyTiles?.Any(t=>t.Column==x && t.Row==y)==true;
            string tooltip=snapshotOnly
                ? $"({x},{y}) appears only in the city snapshot. The live evaluation returned no site or tooltip here. Placement unconfirmed."
                : queued??observation.WonderSite?.Format(observation.View,live,x.Value,y.Value)??
                    LiveMapDatabase.FormatPlacementBreakdown(live?.Selected, x.Value, y.Value,
                    EnginePanelInspector.IsPollutionDisabledInMatch(observation.View));
            if (snapshotOnly && queued!=null)tooltip=queued+"\n"+tooltip;
            cityRaw = tooltip + "\n" + cityRaw;
        }
        if (live?.Build.Category=="NationalProject" && observation.Context is string national)
            cityRaw=national+"\n"+cityRaw;
        if(check.Length!=0)cityRaw=check.Trim()+"\n"+cityRaw;
        string res = SanitizeWithWarning(cityRaw);
        return new ToolProcessOutcome(ok, res, audited, view, ok ? "" : "InvalidCityOrTerritory", cityId ?? "");
    }

    public IReadOnlyList<string> HandledTools { get; } = new[]
    {
        "view_panel", "read_manual", "map_atlas", "map_city", "map_hex", "map_pins", "map_route", "army_cursor_preview", "battle_preview",
        "inspect_definition", "save_notes", "send_feedback"
    };

    public async Task<ToolProcessOutcome> ExecuteAsync(
        ToolSessionContext ctx,
        LlmToolCall call,
        ToolSpec spec,
        Dictionary<string, string> args,
        EmpireCompleteHumanView view,
        CancellationToken ct)
    {
        var audited = new List<(GameActionCommandDto Cmd, GameActionResultDto Res)>();
        string lower = spec.Name.ToLowerInvariant();

        switch (lower)
        {
            case "view_panel":
                return await ExecuteViewPanelAsync(ctx, view, args, audited, ct);

            case "read_manual":
            {
                string rawTopic = (args.GetValueOrDefault("topic") ?? string.Empty).Trim();
                if (string.IsNullOrEmpty(rawTopic))
                {
                    string allTopics = string.Join(", ", ctx.Manuals.ListChapters().Select(c => $"`{c.TopicId}`"));
                    return new ToolProcessOutcome(false, $"ERROR [MissingTopic]: Pass `topic` ({allTopics}).", audited, view, "MissingTopic");
                }

                var chapter = ctx.Manuals.ReadChapter(rawTopic);
                if (chapter == null)
                {
                    string allTopics = string.Join(", ", ctx.Manuals.ListChapters().Select(c => $"`{c.TopicId}`"));
                    return new ToolProcessOutcome(false, $"ERROR [UnknownManualTopic]: `{rawTopic}` not found. Available chapters: {allTopics}", audited, view, "UnknownManualTopic", rawTopic);
                }

                var sb = new StringBuilder();
                string body = chapter.MarkdownContent.Trim();
                sb.AppendLine(body);

                if (chapter.Summary.TopicId.StartsWith("06_", StringComparison.OrdinalIgnoreCase))
                {
                    sb.AppendLine();
                    sb.AppendLine(TurnToolCatalog.FormatLiveCatalogMarkdownSummary());
                }

                var content = sb.ToString().TrimEnd();
                var selectedPage = args.GetValueOrDefault("page") ?? "1";
                if (!PanelPages.TryRead(content, selectedPage, out var selectedText, ManualChapterMaxChars, "Manual"))
                    return new ToolProcessOutcome(false, selectedText, audited, view, "InvalidPage", chapter.Summary.TopicId);
                return new ToolProcessOutcome(true, selectedText, audited, view, TargetKey: chapter.Summary.TopicId);
            }

            case "map_atlas":
            case "map_hex":
            case "map_pins":
                return ReadMapPage(view, ctx.EmpireIndex, ctx.Turn, spec, args);

            case "map_city":
                return await ReadMapCityAsync(ctx,view,args,audited,ct);

            case "army_cursor_preview":
                return await ReadArmyCursorAsync(ctx,view,args,audited,ct);
            case "map_route":
            {
                ulong? aId = ToolSessionContext.TryParseOptionalUlong(args, "armyId");
                int? x = ToolSessionContext.TryParseOptionalInt(args, "x");
                int? y = ToolSessionContext.TryParseOptionalInt(args, "y");
                if (!x.HasValue || !y.HasValue)
                    return new ToolProcessOutcome(false, "ERROR [MissingCoordinates]: `map_route` requires integer `x` and `y`.", audited, view, "MissingCoordinates");

                if (!aId.HasValue || aId.Value==0 || ctx.EmpireIndex!=view.Meta.EmpireIndex || ctx.Turn!=view.Meta.Turn)
                    return new ToolProcessOutcome(false,"ERROR [InvalidArmy]: Choose your own current armyId explicitly for a route.",
                        audited,view,"InvalidArmy");
                var army=FieldOperationRules.Army(view,aId.Value);
                if (army == null)
                {
                    string ownList = view.Military.OwnArmies.Count > 0
                        ? string.Join(", ", view.Military.OwnArmies.Select(a => $"armyId={a.ArmyGuid}@({a.Column},{a.Row})"))
                        : "None";
                    return new ToolProcessOutcome(false, $"ERROR [InvalidArmy]: Own army `{aId}` not found. Own armies: {ownList}", audited, view, "InvalidArmy", aId?.ToString() ?? "");
                }

                if (!ToolSessionContext.IsValidWorldCoord(x.Value, y.Value, view.Meta))
                    return new ToolProcessOutcome(false, $"ERROR [OutOfBounds]: `({x.Value},{y.Value})` is outside map bounds `x:[0..{view.Meta.WorldWidth - 1}], y:[0..{view.Meta.WorldHeight - 1}]`.", audited, view, "OutOfBounds");

                if (!PlayerRouteInput.Parse(args,out var options,out var pathError))
                    return new ToolProcessOutcome(false,pathError!,audited,view,"InvalidPathOptions");
                if (army.Column == x.Value && army.Row == y.Value)
                {
                    return new ToolProcessOutcome(true, SanitizeWithWarning(LiveMapDatabase.FormatRoutePreview(view, army, x.Value, y.Value, null)), audited, view, TargetKey: $"{army.ArmyGuid}->({x.Value},{y.Value})");
                }

                var query = new RoutePreviewRequestDto
                {
                    ArmyGuid = army.ArmyGuid,
                    ExpectedTurn=view.Meta.Turn,LoadId=view.Meta.LoadId,Options=options,
                    ExpectedOriginTileIndex = army.TileIndex,
                    TargetTileIndex = y.Value * view.Meta.WorldWidth + x.Value
                };
                var preview = await ctx.Bridge.TryPreviewArmyRouteAsync(ctx.EmpireIndex, query, ct);
                ToolProcessOutcome Unavailable(EmpireCompleteHumanView current) =>
                    new(false, "ERROR [RoutePreviewUnavailable]: No verified reply for this army and destination. Refresh the map before relying on a route.",
                        audited, current, "RoutePreviewUnavailable", army.ArmyGuid.ToString(CultureInfo.InvariantCulture));
                if (preview == null)return Unavailable(view);
                if (preview.RequestStatus=="AiSnapshotBusy" || preview.OriginTileIndex==-1)
                {
                    if(!RouteReading.BoundReadFailure(view,query,preview,call))return Unavailable(view);
                    if(preview.RequestStatus=="AiSnapshotBusy")
                        return new(true,"Route read temporarily unavailable (AiSnapshotBusy). No path verdict. No order sent.",
                            audited,view,TargetKey:$"{army.ArmyGuid}->({x.Value},{y.Value})");
                    var fresh = await ctx.RefreshViewAfterMutationAsync(view, includeHexes: false, isSpatialMutation: false, ct, settleDelayMs: 40);
                    if(ctx.LastRefreshFailed || !RouteReading.AbsentFromRoster(view,fresh,army.ArmyGuid))return Unavailable(fresh);
                    return new(false,$"ERROR [RoutePreviewUnavailable]: Army {army.ArmyGuid} is absent from your refreshed roster. Cause unknown. No order sent.",
                        audited,fresh,"RoutePreviewUnavailable",army.ArmyGuid.ToString(CultureInfo.InvariantCulture));
                }
                var routeText=LiveMapDatabase.FormatRouteRead(view,army,x.Value,y.Value,preview,ctx.ReplyOnlyGuidance);
                routeText=RouteReading.RangeHint(view,query,preview,call.ArgumentsJson,routeText);
                var recordedRoute=RouteReading.Capture(view,query,preview,call.ArgumentsJson);
                if(recordedRoute!=null)routeText=recordedRoute.ActiveDestination(view,query,call.ArgumentsJson,routeText);
                routeText=SelectedApproachAdvice.Preview(view,recordedRoute,call.ArgumentsJson,routeText);
                return new ToolProcessOutcome(true, SanitizeWithWarning(routeText), audited, view, TargetKey: $"{army.ArmyGuid}->({x.Value},{y.Value})")
                    { Route=recordedRoute };
            }

            case "battle_preview":
            {
                if (view.Meta.EmpireIndex!=ctx.EmpireIndex || view.Meta.Turn!=ctx.Turn)
                    return new ToolProcessOutcome(false,"ERROR [BattlePreviewUnavailable] Refresh this player's current turn. No request sent.",
                        audited,view,"BattlePreviewUnavailable");
                // Batch 2 (P0-B): read-only engine battle preview. This case NEVER dispatches an order and never
                // exposes the AI-only instant-resolve prediction; every failure carries a machine-readable reason.
                ulong? armyIdArg = ToolSessionContext.TryParseOptionalUlong(args, "armyId");
                if (!armyIdArg.HasValue || armyIdArg.Value == 0UL)
                {
                    return new ToolProcessOutcome(false,
                        "ERROR [MissingArmy]: `battle_preview` requires `armyId` (an own attacking army GUID from your military HUD).",
                        audited, view, "MissingArmy");
                }

                ArmyCompleteState? ownArmy = view.Military.OwnArmies.FirstOrDefault(a => a.ArmyGuid == armyIdArg.Value);
                if (ownArmy == null)
                {
                    string ownList = view.Military.OwnArmies.Count > 0
                        ? string.Join(", ", view.Military.OwnArmies.Select(a => $"armyId={a.ArmyGuid}@({a.Column},{a.Row})"))
                        : "None";
                    return new ToolProcessOutcome(false,
                        $"ERROR [InvalidArmy]: Own army `{armyIdArg}` not found. Own armies: {ownList}",
                        audited, view, "InvalidArmy", armyIdArg.Value.ToString(CultureInfo.InvariantCulture));
                }

                var (previewRequest, selectorError, selectorErrorCode) = BuildBattlePreviewRequest(args, view, armyIdArg.Value);
                string targetKey = $"battle_preview:{armyIdArg.Value.ToString(CultureInfo.InvariantCulture)}";
                if (previewRequest == null)
                {
                    return new ToolProcessOutcome(false,
                        selectorError ?? "ERROR [BattlePreviewUnavailable]: invalid battle_preview arguments.",
                        audited, view, selectorErrorCode ?? "BattlePreviewUnavailable", targetKey);
                }

                if (ctx.Bridge == null)
                {
                    return new ToolProcessOutcome(false,
                        "ERROR [BattlePreviewUnavailable]: bridge client unavailable; the engine battle preview cannot be computed offline " +
                        "(read-only; NO order was dispatched).",
                        audited, view, "BattlePreviewUnavailable", targetKey);
                }

                // Look only at seat scope, visibility and the requested identifiers. The native
                // preview decides whether this combination of units, diplomacy and terrain works.
                var preflight = TryPreflightBattlePreview(view, ownArmy, previewRequest);
                if (preflight.IsBlocked)
                    return new ToolProcessOutcome(false, preflight.Message, audited, view, preflight.ErrorCode, targetKey);

                previewRequest.ExpectedGameId = view.Meta.GameId;
                previewRequest.ExpectedTurn = view.Meta.Turn;
                previewRequest.ExpectedLoadId=view.Meta.LoadId;
                var cityOrigin=CityPreviewOrigin.Capture(view,previewRequest,ctx.EmpireIndex,ctx.Turn);
                var annexInput=PreviewReadAdvice.CaptureAnnex(ctx,view,previewRequest);
                var previewMark=BattlePreviewIssues.Capture(ctx,call,view,previewRequest);
                var previewStamp=BattlePreviewIssues.RequestStamp.Capture(previewMark,ctx,call,view,previewRequest);
                BattlePreviewDto? preview = await ctx.Bridge.TryPreviewBattleAsync(ctx.EmpireIndex, previewRequest, ct);
                if (preview == null)
                {
                    return new ToolProcessOutcome(false,
                        "ERROR [BattlePreviewUnavailable]: bridge did not return a battle preview (missing route / older bridge / transport failure). " +
                        "NO order was dispatched — this is not an engine rejection.",
                        audited, view, "BattlePreviewUnavailable", targetKey);
                }

                if (!preview.Succeeded || !preview.IsValid)
                {
                    // The native explanation may itself contain open-turn instructions.
                    bool restrictedHint=ctx.ReplyOnlyGuidance && !preview.Succeeded &&
                        preview.UnavailableReason is "NotVisible" or "UnderFog" or "NeedAdjacentFirst";
                    string splitBlocks=FormatSplitPreviewBlocks(previewRequest,preview,null,null,restrictedHint);
                    var (code,detail)=FormatBattlePreviewFailure(preview,includeEligibility:splitBlocks.Length==0,
                        restrictedHint:restrictedHint);
                    if (preview.Succeeded && preview.EngineValid==false && preview.IsFinished==false)
                    {
                        string context=await PreviewRefusalContext(view,previewRequest,preview,
                            token=>ctx.Bridge.ReadToolRefreshAsync(ctx.EmpireIndex,true,token,view),ct,replyOnly:ctx.ReplyOnlyGuidance);
                        return new ToolProcessOutcome(false,detail+context+splitBlocks,audited,view,code,targetKey);
                    }
                    if (preview.UnavailableReason?.StartsWith("Approach",StringComparison.Ordinal)==true)
                    {
                        detail=BattleApproachFeedback.Failure(view,previewRequest,preview)??detail+
                            (annexInput?.Advice(ctx,view,previewRequest,preview) ??
                             CityPreviewOrigin.Advice(cityOrigin,view,previewRequest,preview,ctx.EmpireIndex,ctx.Turn));
                        if (preview.UnavailableReason=="ApproachFail" && preview.PathResultStatus=="Fail" ||
                            preview.UnavailableReason=="ApproachPenultimateMismatch")
                            detail+=PlayerReadFeedback.Approach(view,previewRequest);
                    }
                    detail+=AmbiguousPreviewHelp(view,ctx.EmpireIndex,ctx.Turn,previewRequest,preview);
                    string verdict=preview.EngineValid.HasValue?$" IsValid={preview.EngineValid}.":"";
                    if (preview.IsFinished.HasValue)verdict+=$" IsFinished={preview.IsFinished}.";
                    if (FormationButtonChecks.Identifier(preview.PathResultStatus) &&
                        !detail.Contains("PathResultStatus=",StringComparison.Ordinal))
                        verdict+=$" PathResultStatus={preview.PathResultStatus}.";
                    var bound=BattlePreviewIssues.Bind(previewMark,ctx,call,view,previewRequest,preview);
                    string body=BattlePreviewIssues.RequestIdentity(previewStamp,bound,ctx,call,view,previewRequest,
                        preview,code,detail+verdict+splitBlocks);
                    return new ToolProcessOutcome(false,body,audited,view,code,targetKey).WithPreviewIssue(bound);
                }
                if (!PlayerViewBoundary.VisibleBattlePreview(view,previewRequest,preview))
                    return new ToolProcessOutcome(false,"ERROR [BattlePreviewUnavailable] Refresh the current player view.",
                        audited,view,"BattlePreviewUnavailable",targetKey);

                return new ToolProcessOutcome(true,
                    FormatBattlePreviewResult(view, ownArmy, preview, armyIdArg.Value, replyOnly: ctx.ReplyOnlyGuidance)+
                    FormatSplitPreviewBlocks(previewRequest,preview,view,ownArmy), audited, view, TargetKey: targetKey)
                    .WithPreviewIssue(BattlePreviewIssues.Bind(previewMark,ctx,call,view,previewRequest,preview));
            }

            case "inspect_definition":
            {
                if (ctx.EmpireIndex != view.Meta.EmpireIndex || ctx.Turn != view.Meta.Turn)
                    return new ToolProcessOutcome(false, "ERROR [DefinitionInspectUnavailable]: current player view is unavailable.",
                        audited, view, "DefinitionInspectUnavailable", "inspect_definition");
                if(args.ContainsKey("contextCityId") && (view.Settlements==null || view.Settlements.Any(c=>c==null)))
                    return new(false,"ERROR [DefinitionInspectUnavailable]: refresh the settlement list. No order was dispatched.",
                        audited,view,"DefinitionInspectUnavailable","inspect_definition");
                var (request, buildError, buildCode) = DefinitionInspectFormatter.BuildInspectionRequest(args, view);
                string inspectTarget = request != null
                    ? $"{request.DefinitionType}:{request.DefinitionName}" +
                      (request.ContextUnitId.Length > 0 ? $":unit:{request.ContextUnitId}" : "")
                    : "inspect_definition";
                if (request == null)
                {
                    return new ToolProcessOutcome(false,
                        buildError ?? "ERROR [InvalidArguments]: could not build the inspect_definition request.",
                        audited, view, buildCode, inspectTarget);
                }

                string? selected = args.GetValueOrDefault("page");
                if (selected != null && (!int.TryParse(selected.Trim(), NumberStyles.None,
                    CultureInfo.InvariantCulture, out int number) || number < 1))
                    return new(false, "ERROR [InvalidPage]: use a positive integer, starting at page=1.",
                        audited, view, "InvalidPage", inspectTarget);
                // Pre-0.6.20 project history is a synchronous read of the existing panel.
                // These older views can lack the seat clock. Never mint a live inspection caption for them.
                if(!string.IsNullOrEmpty(request.ContextCityId) &&
                    Version.TryParse(view.Meta.BridgeVersion,out var priorVersion) &&
                    priorVersion>=new Version(0,6,17) && priorVersion<new Version(0,6,20) &&
                    EnginePanelInspector.InspectNationalProjectFamily(view,request) is string legacyProject)
                {
                    if(PanelPages.TryDefinition(legacyProject,selected,request.MaxLines,out string page))
                        return new(true,page,audited,view,TargetKey:inspectTarget);
                    return new(false,page,audited,view,"InvalidPage",inspectTarget);
                }
                bool selectedCity=!string.IsNullOrEmpty(request.ContextCityId);
                var settlement=selectedCity?SettlementDefinitionScope.Capture(request,view,ctx.EmpireIndex,ctx.Turn):null;
                bool SameSelection()=>selectedCity ? settlement!=null &&
                    settlement==SettlementDefinitionScope.Capture(request,view,ctx.EmpireIndex,ctx.Turn) :
                    string.IsNullOrEmpty(request.ContextCityId);
                ToolProcessOutcome ExpiredSelection()=>new(false,
                    "ERROR [DefinitionInspectUnavailable]: refresh this settlement and inspect the definition again. No order was dispatched.",
                    audited,view,"DefinitionInspectUnavailable",inspectTarget);
                if(selectedCity && settlement==null)return ExpiredSelection();

                ToolProcessOutcome DefinitionPage(ToolProcessOutcome outcome,DefinitionInspectionDto? source=null,bool panel=false)
                {
                    if(!SameSelection())return ExpiredSelection();
                    string? context=null;
                    if(settlement!=null && outcome.Succeeded){
                        context=settlement.Caption(request,view,source,panel,outcome.Feedback);
                        if(context==null)return ExpiredSelection();
                    }
                    if (PanelPages.TryDefinition(outcome.Feedback, selected, request.MaxLines, out string text,context))
                        return outcome with { Feedback = text };
                    return new(false, text, audited, view, "InvalidPage", inspectTarget);
                }

                if(await InspectPendingAgreementAsync(request,view,inspectTarget,ctx.Bridge==null?null:ctx.Bridge.TryInspectDefinitionAsync,ct) is {} agreement)
                    return DefinitionPage(agreement);

                if (await ReadPanelDefinitionAsync(ctx,view,request,ct) is {} panelCard)
                    return DefinitionPage(new(true,panelCard,audited,view,TargetKey:inspectTarget),panel:true);

                if (ctx.Bridge == null)
                {
                    return new ToolProcessOutcome(false,
                        "ERROR [DefinitionInspectUnavailable]: bridge client unavailable; engine definition effects cannot be " +
                        "evaluated offline. This is READ-ONLY: no order was dispatched and no game state changed.",
                        audited, view, "DefinitionInspectUnavailable", inspectTarget);
                }

                var comparison = await DefinitionInspectionSession.TryCompareCivicAsync(
                    request, view, inspectTarget, ctx.Bridge.TryInspectDefinitionAsync, ct);
                if (comparison != null) return DefinitionPage(comparison);

                var wonder=WonderStability.Capture(request,view,ctx.EmpireIndex,ctx.Turn);
                DefinitionInspectionDto? inspection = await ctx.Bridge.TryInspectDefinitionAsync(ctx.EmpireIndex, request, ct);
                if(!SameSelection())return ExpiredSelection();
                if (inspection == null || !DefinitionInspectionSession.MatchesRequest(request, inspection, view))
                {
                    return new ToolProcessOutcome(false,
                        "ERROR [DefinitionInspectUnavailable]: no current definition inspection for this player and turn. " +
                        "No order was dispatched.",
                        audited, view, "DefinitionInspectUnavailable", inspectTarget);
                }

                if (!inspection.Succeeded)
                {
                    if (PlayerLookupRecovery.UpgradeTargetFailure(request, inspection, view) is {} upgrade)
                        return new ToolProcessOutcome(false, upgrade, audited, view, "DefinitionNotFound", inspectTarget);
                    var (failureCode, failureText) = DefinitionInspectFormatter.FormatFailureForInput(request, inspection, view, args);
                    return new ToolProcessOutcome(false, failureText, audited, view, failureCode, inspectTarget);
                }

                string definitionCard=DefinitionInspectFormatter.FormatResult(inspection, view, includeDiagnostics: false, requestedDuration: request.DurationTurns);
                if (wonder!=null)
                    definitionCard=wonder.Compare(request,inspection,view,ctx.EmpireIndex,ctx.Turn,definitionCard);
                return DefinitionPage(new(true,definitionCard
                    +ConstructionLookupHint.MenuOperation(request,inspection,view), audited, view, TargetKey:inspectTarget),inspection);
            }

            case "save_notes":
            {
                var allowedNoteKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                {
                    "strategy", "goals", "cityPlan", "techAndSociety", "diplomacy", "pinMilestone", "note"
                };
                var unknownKeys = args.Keys.Where(k => !allowedNoteKeys.Contains(k)).OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToList();
                string? strat = args.GetValueOrDefault("strategy") ?? args.GetValueOrDefault("goals");
                string? cityPlan = args.GetValueOrDefault("cityPlan");
                string? techSoc = args.GetValueOrDefault("techAndSociety");
                string? dip = args.GetValueOrDefault("diplomacy");
                string? pin = args.GetValueOrDefault("pinMilestone");
                string? note = args.GetValueOrDefault("note");

                bool anyValidFieldProvided = strat != null || cityPlan != null || techSoc != null || dip != null || pin != null || note != null;
                if (unknownKeys.Count > 0 && !anyValidFieldProvided)
                {
                    return new ToolProcessOutcome(false,
                        $"ERROR [UnknownParameters]: Unrecognized `save_notes` field(s): `{string.Join("`, `", unknownKeys)}`. Valid parameters are: `strategy`, `cityPlan`, `techAndSociety`, `diplomacy`, `pinMilestone`, `note`.",
                        audited, view, "UnknownParameters", "notebook");
                }

                var (nb, softWarnings) = EmpireStrategicMemoryStore.UpdateNotebookWithDiagnostics(
                    ctx.Recorder.RunDirectory,
                    view,
                    ctx.Turn,
                    grandStrategy: strat,
                    cityAndEconomyPlan: cityPlan,
                    researchSocietyAndReligionPlan: techSoc,
                    diplomacyAndMilitaryLedger: dip,
                    pinMilestone: pin,
                    turnNote: note,
                    isEndTurnSummary: false);

                string combinedGoals = string.Join("\n\n", new[]
                {
                    string.IsNullOrWhiteSpace(nb.GrandStrategyAndEraPlan) ? null : $"[STRATEGY] {nb.GrandStrategyAndEraPlan}",
                    string.IsNullOrWhiteSpace(nb.CityAndEconomyPlan) ? null : $"[CITIES] {nb.CityAndEconomyPlan}",
                    string.IsNullOrWhiteSpace(nb.ResearchSocietyAndReligionPlan) ? null : $"[TECH/SOCIETY] {nb.ResearchSocietyAndReligionPlan}"
                }.Where(x => x != null));

                var mirrorCmd = new GameActionCommandDto
                {
                    ActionId = call.Id,
                    ActionType = "update_strategic_scratchpad",
                    Parameters = new Dictionary<string, string>
                    {
                        ["strategicGoals"] = combinedGoals,
                        ["grudgeAndPromiseLedger"] = nb.DiplomacyAndMilitaryLedger,
                        ["turnNote"] = note ?? string.Empty
                    }
                };
                GameActionResultDto mirrorRes;
                try { mirrorRes=await ctx.DispatchSingleBridgeCommandAsync(mirrorCmd,ct); }
                catch (Exception e) when (ToolSessionContext.UnresolvedTransport(e,ct))
                {
                    mirrorRes=new GameActionResultDto { ActionId=mirrorCmd.ActionId,ActionType=mirrorCmd.ActionType,
                        OrderResponse="NoResponse",OutcomeKind=OrderOutcomeKind.PendingOrUnverified };
                }
                audited.Add((mirrorCmd,mirrorRes));
                if (mirrorRes.OutcomeKind==OrderOutcomeKind.PendingOrUnverified && !mirrorRes.Succeeded)
                    return new ToolProcessOutcome(true,"WARNING [PendingOrUnverified] The local notebook was updated. "+
                        "The game copy could not be verified. Do not resubmit.",audited,view,"PendingOrUnverified","notebook");

                if (unknownKeys.Count==0 && softWarnings.Count==0 &&
                    PlanWriteReceipt.Describe(ctx.EmpireIndex,ctx.Turn,view,call,args,nb,mirrorCmd,mirrorRes) is string receipt)
                    return new ToolProcessOutcome(true,receipt,audited,view,TargetKey:"notebook");
                string unknownWarn = unknownKeys.Count > 0
                    ? $"\n- WARNING [UnknownParametersIgnored]: Unrecognized field(s) `{string.Join("`, `", unknownKeys)}` were ignored (valid keys: `strategy`, `cityPlan`, `techAndSociety`, `diplomacy`, `pinMilestone`, `note`)."
                    : string.Empty;
                string warnBanner = softWarnings.Count > 0
                    ? $"\n- [SoftLimitNotice]: {string.Join(" | ", softWarnings)}"
                    : string.Empty;
                return new ToolProcessOutcome(true,
                    $"SUCCESS: Updated [L4] Strategic Notebook (Turn={nb.LastUpdatedTurn}, Pinned={nb.PinnedMilestones.Count}, Chronicle={nb.TurnChronicle.Count}; omitted sections preserved).{unknownWarn}{warnBanner}",
                    audited, view, TargetKey: "notebook");
            }

            case "send_feedback":
            {
                string cat = args.GetValueOrDefault("type") ?? "suggestion";
                string sev = args.GetValueOrDefault("severity") ?? "low";
                string tgt = args.GetValueOrDefault("target") ?? "general";
                string issue = args.GetValueOrDefault("issue") ?? string.Empty;
                string sugg = args.GetValueOrDefault("suggestion") ?? string.Empty;

                if (string.IsNullOrWhiteSpace(issue))
                    return new ToolProcessOutcome(false, "ERROR [MissingIssue]: Provide a concrete English description in `issue`.", audited, view, "MissingIssue");

                var saved = ctx.Recorder.RecordBridgeFeedback(new BridgeFeedbackRecordDto
                {
                    Turn = ctx.Turn,
                    EmpireIndex = ctx.EmpireIndex,
                    FactionName = view.EraAndCulture.CurrentFactionName,
                    RoundIndex = ctx.CurrentRoundIndex,
                    Type = cat.Trim(),
                    Severity = sev.Trim(),
                    Target = tgt.Trim(),
                    Issue = issue.Trim(),
                    Suggestion = sugg.Trim()
                });

                Console.WriteLine($"  [FEEDBACK #{saved.FeedbackId} T{ctx.Turn} E{ctx.EmpireIndex} | {saved.Severity}/{saved.Type} @ {saved.Target}]: {saved.Issue}");
                return new ToolProcessOutcome(true, $"SUCCESS: Bridge feedback logged (`{saved.Type}` / `{saved.Severity}`). Continue your turn.", audited, view, TargetKey: saved.Target);
            }

            default:
                return new ToolProcessOutcome(false, $"ERROR [UnhandledInspectionTool]: `{lower}`.", audited, view, "UnhandledInspectionTool");
        }
    }

    private static async Task<ToolProcessOutcome> ReadMatchRulesPanelAsync(
        ToolSessionContext ctx,
        EmpireCompleteHumanView view,
        string? section,
        string? page,
        List<(GameActionCommandDto Cmd, GameActionResultDto Res)> audited,
        CancellationToken ct)
    {
        MatchRulesSnapshotDto? matchRules = null;
        EmpireLiveRulesDto? liveRules = null;
        if (ctx.Bridge != null)
        {
            matchRules = await ctx.Bridge.GetCachedMatchRulesAsync(view.Meta.GameId, ct);
            if (ctx.EmpireIndex == view.Meta.EmpireIndex && ctx.Turn == view.Meta.Turn)
                liveRules = await ctx.Bridge.GetEmpireLiveRulesAsync(ctx.EmpireIndex, ct);
        }

        string? offlineSidecarDir = ctx.Bridge == null ? ctx.OfflineSidecarDirectory : null;
        string panelText = CurrentRulesPanel.Format(view, matchRules, liveRules, section, offlineSidecarDir);
        if (view.UnavailableSections is { Count: > 0 })
            panelText = $"**Unavailable this frame** {string.Join(", ", view.UnavailableSections)}. Affected values are unknown.\n" + panelText;
        panelText = SanitizeWithWarning(panelText);

        string targetKey = string.IsNullOrWhiteSpace(section) ? "rules" : $"rules:{section.Trim()}";
        if (!PanelPages.ReadSelection(panelText, page, out var pageText, false))
            return new ToolProcessOutcome(false, pageText, audited, view, ErrorCode: "InvalidPage", TargetKey: targetKey);
        return new ToolProcessOutcome(true, pageText, audited, view, TargetKey: targetKey);
    }

    private static async Task<ToolProcessOutcome> ReadResearchTreePanelAsync(
        ToolSessionContext ctx,
        EmpireCompleteHumanView view,
        string? page,
        List<(GameActionCommandDto Cmd, GameActionResultDto Res)> audited,
        CancellationToken ct)
    {
        AllTechnologiesSnapshotDto? liveTree = null;
        if (ctx.Bridge != null && ctx.EmpireIndex == view.Meta.EmpireIndex && ctx.Turn == view.Meta.Turn)
            liveTree = await ctx.Bridge.GetAllTechnologiesAsync(ctx.EmpireIndex, ct);
        string panelText = liveTree != null && EnginePanelInspector.IsAllTechnologiesInScope(view, liveTree)
            ? EnginePanelInspector.FormatTechTreePanel(view, liveTree)
            : EnginePanelInspector.RenderResearchTreeOffline(view, ctx.Bridge == null ? ctx.OfflineSidecarDirectory : null);
        if (view.UnavailableSections is { Count: > 0 })
            panelText = $"**Unavailable this frame** {string.Join(", ", view.UnavailableSections)}. Affected values are unknown.\n" + panelText;
        panelText = SanitizeWithWarning(panelText);
        if (!PanelPages.ReadTreeSelection(panelText, page, out var pageText, TreeQueueNeedsReview(view, liveTree)))
            return new ToolProcessOutcome(false, pageText, audited, view, ErrorCode: "InvalidPage", TargetKey: "research:tree");
        return new ToolProcessOutcome(true, pageText, audited, view, TargetKey: "research:tree");
    }
}
