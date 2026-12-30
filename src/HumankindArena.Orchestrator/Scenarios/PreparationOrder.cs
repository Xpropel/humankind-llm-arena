using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

// Operators may pre-play selected visible game actions in a disposable branch.
// Every action uses the same player-scoped handlers and authoritative execution path as the model.
internal sealed partial class PreparationOrder
{
    public int Turn { get; set; } = -1;
    public int Seat { get; set; } = -1;
    public string Tool { get; set; } = "";
    public int? ExpectedPurchased {get;set;}
    public int? ExpectedReceived {get;set;}
    [System.Text.Json.Serialization.JsonConverter(typeof(PreparationArguments))]
    public Dictionary<string,string> Args { get; set; } = new();

    internal bool IsValid(int count,int? heldTurn=null,ScenarioPlan? plan=null) =>
        (heldTurn.HasValue ? Turn==-1 || Turn==heldTurn : Turn>=1) && Seat>=0 && Seat<count && Args is { Count:>0 } &&
        (Tool is ("advance_era" or "trade_buy" or "develop_deposit" or "city_queue" or "city_buyout" or
            "research_queue" or "change_unit_spawn_position" or "city_workers") ||
            StrategicStep(count,heldTurn.HasValue) || Tool=="acknowledge_report" && HeldBattlePin(plan,heldTurn) ||
            heldTurn.HasValue && Tool is ("attack" or "move_army" or "siege_command" or "battle_command")) &&
        (FieldChoice==null || heldTurn.HasValue && heldTurn==plan?.TargetTurn && IsolatedFieldChoice(plan)) &&
        (ExpectedWithdrawalIds==null || heldTurn.HasValue && WithdrawalChoice(count)) &&
        (!ExpectedClaimInfluence.HasValue || heldTurn.HasValue && Tool=="claim_wonder" && ReadWonder()!=null) &&
        (!ExpectedTransfer.HasValue || heldTurn.HasValue && IsProposalReply && ReadOfferStep(count)!=null) &&
        (!(ExpectedClaimMoney.HasValue || ExpectedReparations.HasValue || UseExistingDraft || AllowWinnerSurrender) ||
            heldTurn.HasValue && Tool=="surrender_terms" && ReadSettlement(count)!=null) &&
        (!AllowBattleAck || heldTurn.HasValue && Tool=="battle_command" && Args.GetValueOrDefault("action")=="ack") &&
        (!AllowOpenGiftDraft || heldTurn.HasValue && IsGiftAction && Args.GetValueOrDefault("action") is "OpenGift" or "SetGiftAmount" or "SetGiftEntity") &&
        (!ExpectedReceived.HasValue || ExpectedReceived>=0 && ExpectedReceived<=ExpectedPurchased) &&
        (!ExpectedPurchased.HasValue ||
            Tool=="trade_buy" && ExpectedPurchased>=0 && ExpectedTrade(count)) &&
        TurnToolCatalog.TryGetSpec(Tool,out var spec) && spec.RequiredParameters.All(Args.ContainsKey) &&
        Args.All(pair=>(spec.ParameterNames.Contains(pair.Key) || LegacyQueueAssertion(pair.Key,pair.Value)) &&
            !string.IsNullOrWhiteSpace(pair.Value)) &&
        (heldTurn.HasValue && IsCultureStep ? HeldCulture()!=null : ExplicitSelection(count));

    // Only player controls with an independently observable outcome. No inbox
    // writes, free-form orders, internal shortcuts or unreviewed proposal replies.
    private bool StrategicStep(int count,bool held)
    {
        bool Id(string key)=>ulong.TryParse(Args.GetValueOrDefault(key),out var id) && id!=0;
        bool Exact(params string[] keys)=>keys.Length==Args.Count && keys.All(Args.ContainsKey);
        bool Index(string key)=>int.TryParse(Args.GetValueOrDefault(key),out var i) && i>=0;
        switch (Tool)
        {
            case "claim_wonder":return held && ReadWonder()!=null;
            case "city_admin":return held && (ReadWonder()!=null || IsSocietyAndAdminHandoffStep(count,held));
            case "culture_transition":return held && HeldCulture()!=null;
            case "surrender_terms":return held && ReadSettlement(count)!=null;
            case "grievance":
                if (Args.GetValueOrDefault("action")=="demand")return held && SingleGrievance(count);
                if (!held || !Exact("empireId","action","grievanceIds") ||
                    Args["action"] is not ("demand_all" or "renounce_all") ||
                    !int.TryParse(Args["empireId"],System.Globalization.NumberStyles.None,
                        System.Globalization.CultureInfo.InvariantCulture,out int other) ||
                    other==Seat || other>=count)return false;
                var ids=Args["grievanceIds"]?.Split(',');
                return ids is {Length:>0} && ids.Distinct().Count()==ids.Length &&
                    ids.All(s=>int.TryParse(s,System.Globalization.NumberStyles.None,
                        System.Globalization.CultureInfo.InvariantCulture,out int id) &&
                        id.ToString(System.Globalization.CultureInfo.InvariantCulture)==s);
            case "diplomacy":
                if (Args.GetValueOrDefault("action")=="WithdrawDemands")return held && WithdrawalChoice(count);
                if (held && IsGiftAction)return ReadGiftStep(count)!=null;
                if (IsProposalReply)return held && ReadOfferStep(count)!=null;
                return Exact("empireId","action") && int.TryParse(Args["empireId"],out int to) && to!=Seat && to>=0 && to<count &&
                    Args["action"] is "DeclareFormalWar" or "DeclareSurpriseWar" or "ProposeAllianceTreaty" or
                        "ProposeEndWarTreaty" or "DeclareEndOfAlliance" or "ProposeEconomicalAgreement" or
                        "ProposeMilitaryAgreement" or "ProposeCulturalAgreement" or "ProposeInformationAgreement";
            case "enact_civic":return Exact("civic","choice") && Index("choice");
            case "attach_outpost":return Exact("cityId","outpostId") && Id("cityId") && Id("outpostId");
            case "detach_territory":return Exact("cityId","territoryId") && Id("cityId") && Index("territoryId");
            case "upgrade_outpost":return Exact("outpostId") && Id("outpostId");
            case "air_command":return held && ReadAirStep()!=null;
            case "agent_action":return held && ReadAgentStep();
            case "army_upkeep":
                if (IsFieldStart)return held && ReadFieldStart()!=null;
                if (held && IsSocietyAndAdminHandoffStep(count,held))return true;
                return Exact("armyId","op","units") && Id("armyId") && Args["op"] is ("heal" or "upgrade") &&
                    FieldOperationRules.TryUnits(Args["units"],out _);
            case "minor_action":
                if (!Index("minorId") || !byte.TryParse(Args["minorId"],out _))return false;
                return Args.GetValueOrDefault("op") switch
                {
                    "treaty"=>Exact("op","minorId","treaty"),
                    "rent_army"=>Exact("op","minorId","armyId") && Id("armyId"),
                    "give_camp"=>Exact("op","minorId","armyId","outpostId") && Id("armyId") && Id("outpostId"),
                    "patronize"=>Exact("op","minorId","currency","level"),
                    _=>false
                };
            default:return IsSocietyAndAdminHandoffStep(count,held) || IsStage3HandoffStep(count,held);
        }
    }

    private bool ExpectedTrade(int count)
    {
        if (!Args.TryGetValue("resource",out var resource) || string.IsNullOrWhiteSpace(resource) || resource.Contains(',') ||
            !int.TryParse(Args.GetValueOrDefault("empireId"),out var peer) || peer<0 || peer>=count || peer==Seat)return false;
        string? op=Args.GetValueOrDefault("op");
        if (Args.Count!=4 || !int.TryParse(Args.GetValueOrDefault("count"),out var goal))return false;
        return op=="buy" && goal>ExpectedPurchased || op=="reduce" && goal>=0 && goal<ExpectedPurchased;
    }

    // Trade orders take a TOTAL number of licenses from one supplier. Prevent
    // an increase from turning into a cancellation if the branch drifted in transit.
    internal bool MatchesTrade(EmpireCompleteHumanView v)
    {
        if (!ExpectedPurchased.HasValue)return true;
        if (v.Meta.EmpireIndex!=Seat || !int.TryParse(Args["empireId"],out var partner))return false;
        var offers=v.Diplomacy.MajorRelations.Where(r=>r.OtherEmpireIndex==partner)
            .SelectMany(r=>r.ExternalTrade?.Offers??new()).Where(o=>o.ResourceName==Args["resource"] || o.ResourceType==Args["resource"]).ToList();
        return offers.Count==1 && offers[0].PurchasedCount==ExpectedPurchased.Value &&
            (!ExpectedReceived.HasValue || offers[0].Received()==ExpectedReceived) &&
            (Args["op"]=="buy" || offers[0].DecreaseTradeFailures=="None");
    }

    internal static async Task ExecuteAsync(BridgeApiClient bridge, ScenarioPlan plan, string id, GameOverviewDto game, CancellationToken ct,bool finalTurn=false)
    {
        int[] seats=Enumerable.Range(0,plan.SeatCount).ToArray();
        var steps=finalTurn?plan.AtHandoff.ToArray():plan.BeforeHandoff.Where(x=>x.Turn==game.Turn).ToArray();
        string phase=finalTurn?"Held":"OperatorInput";
        if (game.Session?.PreparationId!=id || game.Session.PreparationState!=phase ||
            game.Session.PreparationTurn!=game.Turn || finalTurn!=(game.Turn==plan.TargetTurn) ||
            steps.Length==0 || steps.Any(x=>!x.IsValid(plan.SeatCount,finalTurn?game.Turn:null,plan)))
            throw new InvalidDataException("Unexpected input turn.");
        if (finalTurn)ValidateFieldChoices(plan);
        var gifts=new PreparedGifts(game,steps,plan.SeatCount);
        var offers=finalTurn ? new PreparedOffers(game,plan) : null;
        var cultures=finalTurn ? new PreparedCultures(game,plan) : null;
        var wonders=finalTurn ? new PreparedWonders(game,plan) : null;
        ScenarioRunner.RequireBarrier(await bridge.GetTurnBarrierStatusAsync(ct),game,seats);
        bridge.BindLiveMatch(game);
        bridge.BindPlayerTurn(game.ReadTurn());
        var cfg=new ArenaMatchConfig
        {
            RunName="prepare_"+game.Turn,RunsOutputDirectory=Path.Combine(ExperimentFiles.DirectoryPath,id),
            EmpireCount=plan.SeatCount,MaxTurns=game.ReadTurn()
        };
        var recorder=new MatchTelemetryRecorder(cfg,"operator");
        recorder.UpdateGameMetadata(game);
        Console.WriteLine($"Operator turn {game.Turn} archive {recorder.RunDirectory}");
        var manuals=new ManualRepository();
        var contexts=seats.ToDictionary(i=>i,i=>new ToolSessionContext(game.ReadTurn(),i,cfg,bridge,manuals,recorder));
        int counter=0;
        try
        {
            foreach (var step in steps)
            {
                var ctx=contexts[step.Seat];
                ctx.CurrentRoundIndex=++counter;
                var sides=offers==null ? null : await offers.SettlementInputAsync(step,bridge,ct);
                var v=sides?.Actor ?? await bridge.GetEmpireHumanViewAsync(step.Seat,true,true,ct)
                    ?? throw new InvalidDataException("No current player snapshot.");
                PlayerViewBoundary.Check(v,step.Seat,game.GameId,game.Turn);
                if (string.IsNullOrWhiteSpace(game.LoadId) || v.Meta.LoadId!=game.LoadId ||
                    v.Meta.BridgeVersion!=game.PluginVersion)
                    throw new InvalidDataException("Preparation load or game build changed. No order sent.");
                if (step.Tool=="acknowledge_report")
                    v=await step.WaitForReportAsync(v,bridge,ct);
                if (step.Tool is "siege_command" or "battle_command")
                {
                    if (step.Tool=="battle_command" && step.FieldChoice==null)
                        v=await step.WaitForAutomaticPhaseAsync(v,bridge,ct);
                    if (step.FieldChoice!=null && !step.CanChooseFieldBattle(v))
                        throw new InvalidDataException("Select a current field confirmation for this participant. No order sent.");
                    if (v.Meta.LoadId!=game.LoadId || !PlayerViewBoundary.SupportsLiveOrders(v.Meta.BridgeVersion) ||
                        !EmpireTurnToolSession.CombatInputAllowed(step.Tool,step.Args,v))
                        throw new InvalidDataException("This battle choice is not available to the selected player. No order sent.");
                }
                if (step.IsFieldStart)
                {
                    if (!finalTurn)throw new InvalidDataException("Field preparations require a held opening.");
                    ValidateFieldSteps(plan);
                    v=await step.ReviewFieldAsync(bridge,v,ct);
                }
                if (step.Tool=="air_command")
                {
                    if (!finalTurn)throw new InvalidDataException("Air preparations require a held opening.");
                    ValidateAirSteps(plan);
                    v=await step.ReviewAirAsync(bridge,v,ct);
                }
                if (step.ExpectedWithdrawalIds!=null && !step.ReviewWithdrawal(v,plan.SeatCount))
                    throw new InvalidDataException("The current outbound claims do not match this player and selection. No withdrawal sent.");
                if (!step.MatchesTrade(v))
                    throw new InvalidDataException($"E{step.Seat} license count, deliveries or seller changed before trade. Check current offers and prepare again.");
                int moveTile=-1;
                if (step.Tool is "attack" or "move_army")
                {
                    if (!int.TryParse(step.Args["x"],out int x) || !int.TryParse(step.Args["y"],out int y) ||
                        x<0 || x>=v.Meta.WorldWidth || y<0 || y>=v.Meta.WorldHeight ||
                        FieldOperationRules.Visible(v,y*v.Meta.WorldWidth+x)==null ||
                        step.Tool=="attack" && !FieldOperationRules.VisibleForeignEntity(v,y*v.Meta.WorldWidth+x))
                        throw new InvalidDataException("Opening moves require a currently visible tile, attacks a player-visible opponent.");
                    if (step.Tool=="move_army") moveTile=y*v.Meta.WorldWidth+x;
                    else await step.BindOpeningTargetAsync(bridge,v,y*v.Meta.WorldWidth+x,ct);
                }
                bool hasSpec = TurnToolCatalog.TryGetSpec(step.Tool, out var spec);
                var palette = TurnToolCatalog.EvaluateDynamicPalette(v, ctx.SucceededOnceGlobal);
                if (!v.Meta.IsAlive || v.UnavailableSections.Count > 0 || !hasSpec ||
                    !palette.ActiveToolNames.Contains(step.Tool))
                    throw new InvalidDataException(FormatToolUnavailableDiagnostic(step.Seat, step.Tool, game.Turn, v, hasSpec, palette));
                ITurnToolHandler handler = step.Tool is "research_queue" or "city_queue" ?
                    new EditableQueueToolHandler():new SimulationOrderToolHandler();
                var pinArgs=step.Tool=="acknowledge_report"?step.BoundReportInput(v):null;
                var call=new LlmToolCall{Id="operator-"+counter,Name=step.Tool,ArgumentsJson=JsonSerializer.Serialize(pinArgs??step.Args)};
                var gift=await gifts.ReviewAsync(step,v,call.Id,bridge,ct);
                var offer=offers==null ? null : await offers.ReviewAsync(step,v,call.Id,bridge,ct);
                var settlement=sides==null ? null : offers!.CheckSettlement(sides.Step,v,sides.Peer,call.Id);
                using var ledger=settlement==null ? null :
                    offers!.ReserveSettlement(settlement,sides!,recorder.RunDirectory,id,counter);
                var culture=cultures?.Review(step,v,call.Id);
                var wonder=wonders?.Review(step,v,call.Id);
                using var scope=new InterruptedTool(ctx,call,counter,1,"Operator");
                var timer=System.Diagnostics.Stopwatch.StartNew();
                var result=await handler.ExecuteAsync(ctx,call,spec,pinArgs??step.PlayerArguments(v,call.Id),v,ct);
                timer.Stop();
                scope.Completed();
                string excerpt=result.Feedback.Split('\n')[0];
                if (excerpt.Length>400) excerpt=excerpt[..400];
                var orders=result.AuditedActions;
                recorder.CommitTool(new ToolCallAuditLine
                {
                    Turn=game.ReadTurn(), EmpireIndex=step.Seat, Round=counter,
                    ToolName=step.Tool, ToolCallId=call.Id, ArgumentsJson=call.ArgumentsJson,
                    ErrorCode=result.ErrorCode, TargetKey=result.TargetKey, Succeeded=result.Succeeded,
                    DurationMs=timer.Elapsed.TotalMilliseconds, StateDiffSummary=excerpt,
                    Observation=PlayerOrderObservation.Capture(step.Seat,game.ReadTurn(),v,result),
                    PendingVerification=orders.Any(o=>OrderAudit.Kind(o.Res)==OrderAudit.Pending),
                    VerifiedActions=OrderAudit.VerifiedActions(orders.Select(o=>o.Res))
                }, orders,1,"Operator");
                Console.WriteLine($"Preparation E{step.Seat} {step.Tool} frames {v.Meta.SandboxFrame} -> {result.UpdatedView.Meta.SandboxFrame}, "+
                    $"read failed {ctx.LastRefreshFailed}, {excerpt}");
                bool engagement=step.Tool!="attack" || step.SameEngagement(v,call.Id,result);
                if (step.Tool=="diplomacy" && step.Args["action"] is "DeclareFormalWar" or "DeclareSurpriseWar")
                {
                    int opponent=int.Parse(step.Args["empireId"],System.Globalization.CultureInfo.InvariantCulture);
                    var target=await bridge.GetEmpireHumanViewAsync(opponent,true,true,ct);
                    if (target==null || target.Meta.LoadId!=game.LoadId || target.Meta.EmpireIndex!=opponent ||
                        target.Meta.Turn!=game.Turn || !target.Diplomacy.MajorRelations.Any(r=>r.OtherEmpireIndex==step.Seat &&
                            r.IsAtWar==true && r.WarInitiatorEmpireIndex==step.Seat && r.WarStartingTurn==game.Turn))
                        throw new InvalidDataException("Both embassies must confirm the declaration before continuing. No model calls.");
                }
                bool arrived=moveTile<0 || result.Succeeded && result.ErrorCode!="PendingOrUnverified" &&
                    orders.Count==1 && orders[0].Res.OutcomeKind==OrderOutcomeKind.Applied &&
                    await ObserveArrivalAsync(v,result.UpdatedView,ulong.Parse(step.Args["armyId"]),moveTile,
                        token=>bridge.GetEmpireHumanViewAsync(step.Seat,true,true,token),ct);
                if (step.ExpectedWithdrawalIds!=null && !step.ObservedWithdrawal(v,plan.SeatCount,call.Id,result))
                    throw new InvalidOperationException("Withdrawal not confirmed for the selected embassy. No further preparation actions.");
                bool allowAllyPending = settlement?.Step.IsAllowAlly == true &&
                    result.ErrorCode == "PendingOrUnverified" &&
                    orders.Count == 1 &&
                    orders[0].Res.Succeeded && !orders[0].Res.IsTimeout &&
                    orders[0].Res.OrderType == "OrderDiplomaticAction" &&
                    orders[0].Res.OrderResponse == "Valid" &&
                    orders[0].Res.PostOrderResponse == "Valid";
                if ((!result.Succeeded && !allowAllyPending) || !engagement || !arrived ||
                    (result.ErrorCode=="PendingOrUnverified" && !allowAllyPending) || orders.Count==0 ||
                    (step.Tool is "siege_command" or "battle_command") &&
                        (orders.Count!=1 || !step.SameBattleChoice(orders[0].Cmd)) ||
                    step.Tool=="battle_command" && step.FieldChoice!=null && !step.SameFieldChoice(v,call.Id,result) ||
                    step.IsFieldStart && !step.SameFieldStart(v,call.Id,result) ||
                    step.Tool=="air_command" && !step.SameAirMission(v,call.Id,result) ||
                    pinArgs!=null && !step.VerifiedBattlePin(v,result,call.Id) ||
                    (!allowAllyPending && orders.Any(x=>x.Res.OutcomeKind!=OrderOutcomeKind.Applied)) ||
                    !PlayerViewBoundary.SameFrameScope(v,result.UpdatedView))
                    throw new InvalidOperationException("Preparation was not verified. Turn held. Discard the trial branch or inspect it before continuing.");
                if (gift!=null)await gifts.ConfirmAsync(gift,result,bridge,ct);
                if (offer!=null)await offers!.ConfirmAsync(offer,result,bridge,ct);
                if (settlement!=null)await offers!.ConfirmSettlementAsync(settlement,result,bridge,ledger!,ct);
                if (culture!=null)cultures!.Confirm(culture,result);
                if (wonder!=null)wonders!.Confirm(wonder,result);
            }
            var fresh=await bridge.GetOverviewAsync(true,ct);
            ScenarioRunner.RequireBarrier(await bridge.GetTurnBarrierStatusAsync(ct),fresh,seats);
            if (fresh.Turn!=game.Turn || fresh.Session?.PreparationId!=id || fresh.Session.PreparationState!=phase)
                throw new InvalidOperationException("Local preparation changed before release.");
            if (finalTurn)
            {
                recorder.FinalizeRun("Completed","Operator orders complete. The game remains held.");
                return;
            }
            var state=await bridge.SetTurnBarrierConfigAsync(new()
            {
                Enabled=false,EnableTacticalBattles=false,HoldTurnUntilLlmReady=false,
                LlmControlledEmpireIndices=new(),SuppressNativeAiBrainOnLlmEmpires=false,AutoDelegateActiveBattlesOnEndTurn=false
            },ct);
            if (state.BarrierEnabled) throw new InvalidOperationException("The native continuation was not released.");
            recorder.FinalizeRun("Completed","Operator preparation only. No model decisions.");
        }
        catch
        {
            recorder.FinalizeRun("PreparationIncomplete","Check the preparation log. No model was called.");
            throw;
        }
    }

    internal static string FormatToolUnavailableDiagnostic(
        int seat,
        string tool,
        int? turn,
        EmpireCompleteHumanView view,
        bool hasSpec,
        DynamicToolPaletteSnapshot palette)
    {
        string unavailable = view.UnavailableSections is { Count: > 0 }
            ? string.Join(",", view.UnavailableSections)
            : string.Empty;
        string reason;
        if (!hasSpec)
            reason = "UnknownToolSpec";
        else if (palette.ExcludedToolsWithReason.TryGetValue(tool, out var excludedReason) &&
                 !string.IsNullOrWhiteSpace(excludedReason))
            reason = excludedReason;
        else if (!view.Meta.IsAlive)
            reason = "EmpireNotAlive";
        else if (view.UnavailableSections is { Count: > 0 })
            reason = "UnavailableSectionsPresent";
        else if (!palette.ActiveToolNames.Contains(tool))
            reason = "NotInActivePalette";
        else
            reason = "Unavailable";

        return $"E{seat} {tool} is unavailable at T{turn} " +
               $"(Alive={view.Meta.IsAlive}, Frame={view.Meta.SandboxFrame}, UnavailableSections=[{unavailable}], Reason={reason}).";
    }
}
