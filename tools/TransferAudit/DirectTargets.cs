using J=System.Text.Json.JsonElement;
using System.Text.Json;
using static Source;

internal sealed partial class Trial
{
    // A clock pair is useful for finding samples. It says nothing by itself
    // about a command, its chosen target or the engine's final disposition.
    sealed record SimulationWitness(int Turn,int Viewer,int Frame,int Width,int Height,int Scale,J Actual,string NativeSha256,J Snapshot=default);
    sealed record TargetAssessment(string State,string Evidence,string? Pre=null,string? Post=null,
        string? NativeBefore=null,string? NativeAfter=null,string? PeerBefore=null,string? PeerAfter=null)
    {
        [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public PriorMarch[]? ExistingMarch {get;init;}
        [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public string? SenderObservation {get;init;}
        [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public string? OwnWithdrawalObservation {get;init;}
        [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public WakeDefense? WakeDefenseReadback {get;init;}
        [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public SingleDefense? SingleDefenseReadback {get;init;}
        [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public ProcessionObservation? ProcessionReadback {get;init;}
        [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public ForestObservation? ForestStartReadback {get;init;}
        [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public WarTermEvidence? OwnAlliedTerm {get;init;}
        [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public OwnSiegeObservation? OwnSiegeReadback {get;init;}
        [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public InvestmentEconomy? OwnInvestmentEconomy {get;init;}
        [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public OwnMoneySlots? OwnMoneyDemandSlots {get;init;}
    }
    readonly Dictionary<string,SimulationWitness> directByView=new(StringComparer.OrdinalIgnoreCase);
    readonly List<(Outcome Order,TargetAssessment Evidence)> directTargets=[];

    void RegisterDirect(J sample,J sim,J meta,string hash,int t,int seat,int frame,int scale,string basis)
    {
        int width=meta.I("WorldWidth"),height=meta.I("WorldHeight");
        if(basis is not ("AsOf" or "AfterCapture") || sample.I("DetailSchema")!=3 || t<=0 || seat<0 || scale<=0 ||
            width<=0 || height<=0 || (long)width*height!=sample.I("Tiles") ||
            sim.I("Seat")!=seat || !PublishedAt(sim.I("Frame"),frame))return;
        var value=new SimulationWitness(t,seat,frame,width,height,scale,sim,Digest(sim.GetRawText()),sample);
        if(basis!="AsOf"){
            if(AfterView(sample,meta,value,basis) is {} diagnostic)
                Require(laterByView.TryAdd(hash,diagnostic),"Duplicated delayed target");
            return;
        }
        Require(directByView.TryAdd(hash,value),"Duplicated target sample");
    }

    static bool WitnessPair(SimulationWitness a,SimulationWitness b,int t,int seat,int first,int last)=>
        t>0 && a.Turn==t && b.Turn==t && seat>=0 && seat==a.Viewer && seat==b.Viewer &&
        a.Actual.I("Seat")==seat && b.Actual.I("Seat")==seat && first>=0 && last>first &&
        a.Frame==first && b.Frame==last && PublishedAt(a.Actual.I("Frame"),first) && PublishedAt(b.Actual.I("Frame"),last) &&
        a.Scale>0 && a.Scale==b.Scale && a.Width>0 && a.Height>0 && a.Width==b.Width && a.Height==b.Height;

    // Sidecar only. Unapplied rows are absent from DirectResult and stay unassessed.
    readonly List<object> tacticalGapNotes=[];
    TargetAssessment DirectResult(ActionWitness w,J pre,J post,Check[] rows,J order=default,J tool=default)
    {
        var outcome=DirectResultCore(w,pre,post,rows);
        if(!live && !preparation && order.Known() && tool.Known() && outcome.State=="Match" &&
           w.Kind is ("toggle_auto_explore" or "confirm_battle"))
            NoteLateSetting(w,order,tool,outcome);
        if(outcome is {State:"Mismatch",Evidence:"IndependentDistrictOrAccess"} &&
           tool.S("ToolName")=="develop_deposit" && StableLuxuryAddition(w,pre,post,rows,order,tool))
            outcome=outcome with{State="Match",Evidence="NewStrategicExtractorWithStableLuxuryDistricts"};
        if(AnnexCase(w) && order.Known() && tool.Known())
            return AnnexTarget(w,order,tool,pre,post,outcome,rows);
        if(w.Kind=="buyout_construction" && outcome is {State:"Match",Evidence:"NativePaymentAndQueueWithCompletionReceipt"})
            NoteFaithChange(w,pre,post,order,tool);
        if(w.Kind=="invest_resource_deposit" && outcome is {State:"OutsideScope",Evidence:"NoDirectRule"} &&
            directByView.TryGetValue(pre.S("Sha256"),out var left) && directByView.TryGetValue(post.S("Sha256"),out var right) &&
            OwnInvestmentReading(w,order,tool,pre,post,left,right,rows) is {} balance)
            outcome=outcome with{OwnInvestmentEconomy=balance};
        if(w.Kind=="change_unit_spawn_position" && outcome is {State:"ContextOnly",Evidence:"OwnSpawnTargetObservedNoNativeOrigin"} &&
            FreshMaritimeSlot(w,pre,post,rows,order,tool))
            outcome=outcome with{State="Match",Evidence="OwnMaritimeSpawnInvalidToSelected"};
        if(w.Kind=="battle_tactical" && outcome.State is "ContextOnly" or "Unavailable" &&
            SuccessfulOrder(w.Primary)){
            string first=pre.S("Sha256"),last=post.S("Sha256");
            directByView.TryGetValue(first,out var a);
            directByView.TryGetValue(last,out var b);
            var facts=ExplainTactical(true,outcome.Evidence,w.T,w.Seat,w.Parameters,w.Before,w.After,w.Primary,a,b);
            if(outcome.Evidence=="NoTwoVisibleContactReadings" && a!=null && b!=null &&
                AcknowledgedImpact(w,order,tool,rows,outcome,facts,a,b) is {} confirmed)return confirmed;
            facts=WithOwnStrike(w,rows,a,b,outcome.Evidence,facts,revisions);
            facts=facts with { OwnReportEvent=VisibleOwnStrike(w,a,b,outcome.Evidence,facts) };
            object Note(TacticalGap g)=>new{Turn=w.T,w.Seat,w.Round,InputFrame=pre.I("SandboxFrame"),w.Frame,
                Pre=first,Post=last,outcome.State,outcome.Evidence,Diagnostic=g};
            int slot=tacticalGapNotes.Count;
            tacticalGapNotes.Add(Note(facts));
            if(DeliveredOwnIndex(w,order,tool,rows,outcome,facts,a,b) is {} index)
                pendingOwnIndices.Add((slot,index,Note(facts with{OwnEventIndex=index})));
        }
        if(outcome is {State:"Unavailable",Evidence:"NoScopedSimulationPair"} &&
           tool.S("ToolName")=="city_queue" && w.Kind is ("remove_construction" or "enqueue_construction")){
            cityQueueMissingScope++;
            if(CityQueueWindow(w,pre,post,order,tool,rows) is {} gap)cityQueueGaps.Add(gap);
        }
        if(!live && !preparation && m.S("Status")=="Completed" &&
            outcome is {State:"Unavailable",Evidence:"NoScopedSimulationPair"} &&
            w.Kind=="buyout_construction" && w.Order=="OrderBuyoutConstructionAt" &&
            w.Parameters.S("currency")=="Money" && tool.S("ToolName")=="city_buyout" && order.Known())
            cashWindows.Add(BeforeDispatchBuyout(w,order,tool,pre,post,rows));
        return outcome;
    }
    TargetAssessment DirectResultCore(ActionWitness w,J pre,J post,Check[] rows)
    {
        string p=pre.S("Sha256"),q=post.S("Sha256");
        if(rows.Count(c=>c.Stage=="ExecutionPair" && c.Status=="Match")!=1 ||
            rows.Count(c=>c.Stage=="OrderReceipt" && c.Status=="Match")!=2 ||
            rows.Count(c=>c.Stage=="ActionFrames" && c.Status=="Match")!=1)
            return new("Unbound","ExecutionOrFrame",p,q);
        if(!directByView.TryGetValue(p,out var a) || !directByView.TryGetValue(q,out var b) ||
            !WitnessPair(a,b,w.T,w.Seat,pre.I("SandboxFrame"),w.Frame))
        {
            ReviewDelayedQueue(w,pre,post,rows);
            return new("Unavailable","NoScopedSimulationPair",p,q);
        }
        var result=ConfirmedTranscend(w)?TranscendTarget(w,a,b,rows)
            : IsAgreementReduction(w)?AgreementReductionTarget(w,a,b,rows)
            : EnemyCase(w)?EnemyTarget(w,a,b,rows)
            : IncomingConversionCase(w)?ConversionPaymentTarget(w,a,b,rows)
            : ConversionFiling(w)?ConversionTarget(w,a,b,rows)
            : WarVariant(w)?AlliedTermTarget(w,a,b,rows)
            : InvestorAction(w)?InvestorTarget(w,a,b,rows)
            : w.Kind=="battle_tactical" && w.Parameters.S("operation")=="deploy_reserve"
            ? ReserveAtEntry(w,a,b,pre,post,rows)
            : w.Kind=="manage_siege" && w.Parameters.S("decision")=="assault"
            ? AssaultToConfirmation(w,a,b,pre,post,rows) : ObserveTarget(w,a,b,post,rows);
        if(result is {State:"Unavailable",Evidence:"IncompleteDirectDistrictReadback"} && DirectMoneyCandidate(w))
            result=ReadCashDistrictNative(w,a,b,rows,(this,pre,post));
        if(EndUnitOperation(w) && result.Evidence=="NoDirectBattleRule")result=UnitEndContext(w,a,b,pre,post,rows);
        if(w.Kind=="patronize_minor")result=WithPatronInvestment(w,a,b,result);
        if(w.Kind=="grievance_action")result=WithSenderFiling(w,a,b,result);
        if(result.OwnAlliedTerm!=null)result=LinkOwnAlliedTerm(w,pre,post,result);
        return result with {Pre=p,Post=q,NativeBefore=a.NativeSha256,NativeAfter=b.NativeSha256,
            ExistingMarch=ExplainPriorMarch(w,a,b,result)};
    }
    static TargetAssessment Observed(bool ok,string detail)=>new(ok?"Match":"Mismatch",detail);
    static TargetAssessment Unread(string detail)=>new("Unavailable",detail);
    static TargetAssessment ObserveTarget(ActionWitness w,SimulationWitness a,SimulationWitness b,J post,Check[] rows)
    {
        var p=w.Parameters;J start=a.Actual,end=b.Actual;
        switch(w.Kind){
            case "change_unit_spawn_position":return SpawnTarget(w,a,b,rows);
            case "remove_technology_at":case "move_technology":case "reorder_construction":
                if(rows.Count(c=>c.Stage=="GameEffect" && c.Key==w.Kind+".IndexAndRows" && c.Status=="Match" &&
                    c.Seat==w.Seat && c.Turn==w.T && c.Round==w.Round && c.Frame==w.Frame)!=1)return Unread("NoBoundQueueEdit");
                if(w.Kind=="reorder_construction")return EconomicTarget(w,a,b);
                return ScienceEditTarget(w,start.P("Science"),end.P("Science"),a.Scale);
            case "use_affinity_ability" when p.S("ability") is BuilderMode or ScientistMode:return ModeTarget(w,a,b);
            case "use_affinity_ability" when p.S("ability")==CulturalBlitz:return BlitzTarget(w,a,b);
            case "use_affinity_ability" when p.S("ability")==MigrationId:return MigrationTarget(w,a,b);
            case "further_actions":return ContinuationTarget(w,a,b);
            case "heal_units" when w.Order=="OrderHealUnits":return HealTarget(w,a,b,rows);
            case "disband_units" when IsSingleDisband(w):return SingleDisbandTarget(w,a,b,rows);
            case "disband_units" when FullGroupDisband(w):return WholeDisbandTarget(w,a,b,rows);
            case "upgrade_units" when w.Order=="OrderUpgradeUnits":return UpgradeTarget(w,a,b,rows);
            case "toggle_auto_explore":return ExploreTarget(w,a,b,rows);
            case "trade_resource" when w.Args.S("op")=="reduce" && w.Args.I("count")==0:return ClearedTarget(w,a,b);
            case "trade_resource" when w.Args.S("op")=="buy" && w.Args.I("count")==1:return ImportTarget(w,a,b);
            case "trade_resource" when w.Args.S("op")=="buy" && w.Args.I("count")>1:return IncreaseTarget(w,a,b);
            case "patronize_minor" when w.Order=="OrderPatronizeMinorEmpire":return PatronTarget(w,a,b,rows);
            case "minor_treaty" when p.S("replaces")!="":return DirectMinorExchange(w,a,b);
            case "activate_civic":return LawTarget(w,a,b);
            case "cancel_civic":return RepealTarget(w,a,b);
            case "grievance_action" when RenouncedEnemyAlliance(w):
                return rows.Where(x=>x.Stage=="GameEffect").ToArray() is [var state] &&
                    state.Key=="Grievance.EnemyAllianceRenounced" && state.Status=="Match" && state.Seat==w.Seat &&
                    state.Frame==w.Frame && state.Round==w.Round && state.Turn==w.T
                    ? RenouncedClaimTarget(w,a,b):Unread("NoBoundEnemyAllianceGrievance");
            case "grievance_action" when RefusedFiling(w):return RefusedTarget(w,a,b,rows);
            case "grievance_action" when p.S("action")=="CreateDemand":return OutboundTarget(w,a,b,true);
            case "grievance_action" when NoncashWarRenunciation(w) || ReligionRenunciation(w) || RefusedTreatyRenunciation(w):return RenouncedClaimTarget(w,a,b);
            case "grievance_action_batch" when BatchMoneyCase(w):return MoneyBatchTarget(w,a,b,rows);
            case "grievance_action_batch" when BatchRenunciation(w):return TrespassTarget(w,a,b,rows);
            case "diplomatic_action" when p.S("action")=="WithdrawDemands":
                return TerritoryClaim(w)?DirectLandWithdrawal(w,a,b):OutboundTarget(w,a,b,false);
            case "choose_religious_tenet" when w.Order=="OrderCreateFirstReligion":return FaithTarget(w,a,b);
            case "choose_religious_tenet" when w.Order=="OrderChooseNextTenet":return NextFaithTarget(w,a,b);
            case "change_state_religion" when w.Order=="OrderChangeReligion":return AdoptedTarget(w,a,b);
            case "resolve_osmosis_event" when w.Order==AcceptedCivic && p.S("decision")=="purchase" && CivicOffer(w):
                return AcceptedLawTarget(w,a,b,rows);
            case "resolve_osmosis_event" when w.Order=="OrderDiscardCulturalOsmosisEvent" && p.S("decision")=="discard":
                return CivicOffer(w)?CivicTransition(w,a,b):ScienceTransition(w,a,b);
            case "attach_territory_to_city":return AttachedRegion(w,a,b);
            case "detach_territory_from_city":return DetachedRegion(w,a,b,rows);
            case PlaceShared:return SiteTarget(w,a,b);
            case "enqueue_technology":
                if(w.Before.At("Technology.Queue").ValueKind==JsonValueKind.Array &&
                    !w.Before.P("Technology").List("Queue").Any() && w.After.At("Technology.Queue").ValueKind==JsonValueKind.Array &&
                    !w.After.P("Technology").List("Queue").Any())
                    return InstantTarget(w,a,b);
                return ResearchTarget(p,start.P("Science"),end.P("Science"),post);
            case "ack_battle_aftermath":return DismissalTarget(w,a,b,rows);
            case "goto_and_join_battle":return JoinedWitness(w,a,b,rows);
            case "goto_and_create_battle":return ObserveApproach(w,a,b,rows);
            case "buyout_available_construction" when w.Parameters.P("review").Known():return ExtractorResult(w,a,b,rows);
            case "buyout_construction":case "buyout_available_construction":return PurchaseResult(w,a,b,rows);
            case "claim_wonder":return ReservationTarget(w,a,b,rows);
            case ReleaseWonder:return ReleasedClaimTarget(w,a,b,rows);
            case "cancel_army_movement":return CancellationTarget(w,a,b,rows);
            case "army_cursor_order" when CursorRule(w):return CursorTarget(w,a,b,rows);
            case "army_cursor_order" when SplitRequested(w):return SplitTarget(w,a,b,rows);
            case "cut_forest" or "goto_and_cut_forest" when ForestStartRule(w):return ForestTarget(w,a,b,rows);
            case "ransack_tile" when StartRaidRule(w):return StationaryRaidTarget(w,a,b,rows);
            case "move_army":
                if(!MoveSelection(w.Args,p,a.Width,a.Height))return Unread("UnboundMoveOptions");
                var arrival=ArmyDestination(p,a,b);
                if(arrival.State=="NotArrived" && int.TryParse(p.S("tileIndex"),out int cell)){
                    string id=p.S("armyGuid");
                    J Actor(J snapshot)=>snapshot.P("Military").List("OwnArmies").FirstOrDefault(x=>x.P("ArmyGuid").Value()==id);
                    var assessment=IndependentRoute(start,end,Actor(w.Before),Actor(w.After),id,w.Seat,a.Width,a.Height,cell);
                    if(assessment=="ConfirmedRouteOnly")return new("InTransit","ConfirmedRouteOnly");
                    if(ShortTrip(w.Before,w.After,w.Seat,id,cell) is {} shortMove &&
                        NativeStop(shortMove,a,b,Actor(w.Before),Actor(w.After)))
                        return new("NotArrived","DisplacedAndRouteStopped");
                    if(assessment=="Mismatch" && RouteRecorded(Actor(w.Before),Actor(w.After),cell,w.Seat,a.Width,a.Height))
                        return Observed(false,"UnconfirmedRouteTarget");
                }
                return arrival;
            case "split_army":case "transfer_units":
                return TransferTarget(p,a,b,w.Kind=="split_army");
            case "battle_tactical" when p.S("operation") is "attack_unit" or "move_attack":
                return w.Primary.P("ObservedTargetImpact").Known()?VisibleImpact(w,a,b,rows):VisibleDefeat(w,a,b,rows);
            case "battle_tactical" when p.S("operation")=="swap_units" && p.S("phase")=="Deployment":
                return DeploymentSwapTarget(w,a,b,rows);
            case "battle_tactical" when p.S("operation")=="move_unit":
                return AttributedMovement(w,a,b,rows);
            case "enqueue_construction":case "participate_shared_project":case "remove_construction":
            case "adjust_workplace_population":case "found_outpost":case "goto_and_settle":case "evolve_outpost_to_city":
                return EconomicTarget(w,a,b);
            case "battle_tactical":case "confirm_battle":case "retreat_battle":case "manage_siege":
            case "set_assignment_policy":case "evolve_culture":case "adopt_culture":
            case "cancel_culture_change":case "confirm_culture_change":
                return CommandTarget(w,a,b);
            case "configure_surrender_terms" when p.S("op")=="cancel":
                return CanceledDraftContext(w,a,b,rows);
            case "configure_surrender_terms" when ForceCase(w):return WinTarget(w,a,b,rows);
            case "configure_surrender_terms" when OpeningDraft(w):
                return ObservedDraftContext(w,a,b);
            case "diplomatic_action" when p.S("action")=="RefuseDemands":return RefusalContext(w,a,b,rows);
            case "choose_narrative_event":case "diplomatic_action":
                return DecisionTarget(w,a,b);
            default:
                return new("OutsideScope","NoDirectRule");
        }
    }
    static bool ConfirmedTarget((Outcome Order,TargetAssessment Evidence) x)=>
        x.Order is {State:"Match",Acknowledged:"Match",NativePaired:true} &&
        x.Order.Before is {SimulationAligned:true} && x.Order.After is {SimulationAligned:true} &&
        x.Evidence is {State:"Match",Pre:{Length:64},Post:{Length:64},NativeBefore:{Length:64},NativeAfter:{Length:64}};
    void SaveDirect(Outcome outcome,TargetAssessment? evidence)
    {
        var value=evidence??new("Unbound","NoActionPair");
        directTargets.Add((outcome,value));
        CheckValue("SimulationTarget",outcome.Turn,outcome.Seat,outcome.Round,outcome.Frame,
            outcome.Action+"."+value.Evidence,"independent",value.State=="Match"?"independent":"",value.State);
    }
    object TargetEvidence()
    {
        var sent=orders.Where(x=>x.S("Outcome") is not ("TurnControl" or "NotGameOrder") && Dispatched(x)).ToArray();
        int applied=sent.Count(x=>x.S("Outcome")=="Applied");
        int observed=directTargets.Count(ConfirmedTarget);
        return new{
            Scope="Only exact command targets before and after a bound engine receipt. A visible enemy contact also needs both independent owner samples at the same clocks. A retained monetary demand also requires matching terms in the sender's own readback. Missing domains, context and in-transit orders remain unverified. This does not certify unrelated facts.",
            ReferenceSha256=referenceDigest,
            Posted=sent.Length,Applied=applied,Assessed=directTargets.Count,
            CoveredApplied=Ratio(observed,applied),CoveredPosted=Ratio(observed,sent.Length),
            AlsoWithSpecificFeedback=Ratio(directTargets.Count(x=>ConfirmedTarget(x)&&Specific(x.Order)),sent.Length),
            AlsoWithAlignedFeedback=Ratio(directTargets.Count(x=>ConfirmedTarget(x)&&AlignedReceipt(x.Order)),sent.Length),
            AlignedWithoutExclusions=Ratio(directTargets.Count(x=>ConfirmedTarget(x) && AlignedReceipt(x.Order) &&
                ZeroExclusions(x.Order.Before,x.Order.After)),sent.Length),
            ByRule=directTargets.GroupBy(x=>(x.Evidence.State,x.Evidence.Evidence)).Select(g=>new{g.Key.State,Rule=g.Key.Evidence,Count=g.Count()}),
            Rows=directTargets.Select(x=>new{x.Order.Turn,x.Order.Seat,x.Order.Round,x.Order.Sequence,x.Order.Ordinal,
                x.Order.Action,x.Order.InputFrame,x.Order.Frame,x.Order.Acknowledged,PlayerEffect=x.Order.State,
                SpecificFeedback=Specific(x.Order),AlignedFeedback=AlignedReceipt(x.Order),Validated=ConfirmedTarget(x),
                NoFrameExclusions=ZeroExclusions(x.Order.Before,x.Order.After),Result=x.Evidence})
        };
    }

    static bool UniquePositive(IEnumerable<string> source)
    {
        var ids=source.ToArray();
        return ids.All(PositiveId) && ids.Distinct(StringComparer.Ordinal).Count()==ids.Length;
    }
    static bool HasRows(J x,string key)=>x.P(key).ValueKind==JsonValueKind.Array;
    static J Identified(J x,string group,string id)
    {
        if(!PositiveId(id))return default;
        var hits=x.List(group).Where(u=>u.P("Id").Value()==id).Take(2).ToArray();
        return hits is [var only]?only:default;
    }
    static int TileOf(J row,SimulationWitness scope)
    {
        int x=row.I("Column"),y=row.I("Row");
        return x>=0 && y>=0 && x<scope.Width && y<scope.Height ? checked(y*scope.Width+x):-1;
    }

    static TargetAssessment ResearchTarget(J p,J start,J end,J post)
    {
        const string proof="TechnologyAndQueueOrder";
        string wanted=p.S("technologyName");
        if(!HasRows(start,"Rows") || !HasRows(end,"Rows"))return Unread("NoScienceRows");
        var old=start.List("Rows").ToArray();var now=end.List("Rows").ToArray();
        bool ValidRows(J[] items)=>items.All(z=>z.I("Index")>=0 && z.S("Definition")!="") &&
            items.Select(z=>z.I("Index")).Distinct().Count()==items.Length &&
            items.Select(z=>z.S("Definition")).Distinct().Count()==items.Length;
        if(!ValidRows(old) || !ValidRows(now) || wanted=="" || !bool.TryParse(p.P("atTop").Value(),out var top))
            return Observed(false,proof);
        var auto=post.List("AutoQueuedPrerequisites").Select(z=>z.Value()).ToArray();
        var fresh=auto.Append(wanted).ToArray();
        var previous=old.Select(z=>z.S("Definition")).ToArray();
        var desired=top?fresh.Concat(previous):previous.Concat(fresh);
        return Observed(auto.All(s=>s!="") && now.Select(z=>z.S("Definition")).SequenceEqual(desired) &&
            old.All(v=>now.Any(z=>z.I("Index")==v.I("Index") && z.S("Definition")==v.S("Definition"))),proof);
    }
}
