using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    private sealed record Outcome(int Turn,int Seat,int Round,int Sequence,int Ordinal,string Action,string Tool,int Frame,
        string Acknowledged,string State,string Returned,string Receipt,bool NativePaired,int EffectChecks,int FeedbackChecks,int Issues,int InputFrame,
        Observation? Before,Observation? After);
    readonly List<Outcome> outcomes=[];
    void RecordOutcome(J a,J tool,int index,int start,string? delivery,string body,TargetAssessment? evidence)
    {
        var rows=checks.Skip(start).ToArray();
        var effect=rows.Where(c=>c.Stage=="GameEffect").ToArray();
        var reply=rows.Where(c=>c.Stage=="FeedbackFacts").ToArray();
        int t=a.I("Turn"),e=a.I("EmpireIndex"),r=a.I("Round");
        int frame=rows.FirstOrDefault(c=>c.Stage=="ActionFrames")?.Frame??-1;
        bool pair=rows.Any(c=>c.Stage=="ActionFrames" && c.Status=="Match");
        string Grade(Check[] group){
            if(group.Length==0)return "Unverified";
            if(group.Any(c=>c.Status=="Mismatch"))return "Mismatch";
            if(group.All(c=>c.Status=="Match"))return "Match";
            if(group.All(c=>c.Status is "InTransit" or "Match"))return "InTransit";
            return group.First(c=>c.Status!="Match").Status;
        }
        string feedback=delivery??Grade(reply);
        string name=tool.S("ToolName");
        var proof=tool.P("Delivery");
        var actionViews=views.Where(v=>v.I("Turn")==t && v.I("Seat")==e && v.S("ActionId")==a.S("ActionId") &&
            v.S("ActionType")==a.S("ActionType") && v.S("ToolName")==name).ToArray();
        var initial=actionViews.Where(v=>v.S("Stage")=="pre_action").ToArray();
        var settled=BoundCompletionRows(actionViews,a,tool);
        int readFrame=initial.Length==1?initial[0].I("SandboxFrame"):-1;
        var before=AtObservation(initial,t,e,readFrame);
        var after=AtObservation(settled,t,e,frame);
        int size=proof.I("BodyChars");
        bool full=proof.I("Schema")==1 && size>0 && body.Length>=size &&
            (body.Length==size || char.IsWhiteSpace(body[size])) && Digest(body[..size]).Same(proof.S("BodySha256"));
        outcomes.Add(new(t,e,r,tool.I("ProviderCallSequence"),index,a.S("ActionType"),name,frame,
            Grade(rows.Where(c=>c.Stage=="OrderReceipt").ToArray()),pair?Grade(effect):"MissingFrames",
            feedback,delivery??(full?"FullBody":proof.Known()?"NoBodyProof":"Legacy"),
            pair && referenceToken!=null && Timed(before,after),
            effect.Length,reply.Length,rows.Count(c=>c.Status=="Mismatch"),readFrame,before,after));
        queueOrderRanges[outcomes[^1]]=(start,start+rows.Length);
        NoteDiplomaticDetails(outcomes[^1],rows);
        var key=(t,e,a.S("ActionId"));
        if(!byAction.TryGetValue(key,out var matched))byAction[key]=matched=[];
        matched.Add(outcomes[^1]);
        SaveDirect(outcomes[^1],evidence);
    }

    static object Ratio(int good,int total)=>new{Verified=good,Eligible=total,
        Percent=total==0?(decimal?)null:Math.Round(100m*good/total,4,MidpointRounding.AwayFromZero)};
    bool NextReceipt(Outcome o)=>o.Returned=="LastBatch" && boundCount.Contains(o);
    bool DetailedNext(Outcome x)=>NextReceipt(x) && boundDetail.Contains(x) || wakeDeliveries.Contains(x);
    static bool FullyReturned(Outcome x)=>x.Returned=="Match" && x.Receipt=="FullBody";
    object Scorecard()
    {
        var applied=orders.Where(a=>a.S("Outcome")=="Applied").ToArray();
        var gameOrders=orders.Where(a=>a.S("Outcome") is not ("TurnControl" or "NotGameOrder")).ToArray();
        var preflights=gameOrders.Where(Preflight).ToArray();
        var sent=gameOrders.Where(Dispatched).ToArray();
        var postedApplied=sent.Where(x=>x.S("Outcome")=="Applied").ToArray();
        bool Closed(Outcome x)=>x.Acknowledged=="Match" && x.State=="Match" &&
            (x.Returned=="Match" && x.Receipt=="FullBody" || NextReceipt(x) || wakeDeliveries.Contains(x));
        bool Exact(Outcome x)=>x.NativePaired && !checks.Any(c=>c.Turn==x.Turn && c.Seat==x.Seat &&
            (c.Frame==x.Frame || c.Frame==x.InputFrame) && (c.Stage.StartsWith("Native",StringComparison.Ordinal) || c.Stage.StartsWith("Simulation",StringComparison.Ordinal)) &&
            c.Status is "Mismatch" or "Missing" or "Ambiguous");
        var replies=checks.Where(OrdinaryReply).ToArray();
        var comparable=replies.Where(ComparableReply).ToArray();
        object Facts(string stage){
            var a=checks.Where(c=>c.Stage==stage).ToArray();
            return new{Stage=stage,Compared=Ratio(a.Count(c=>c.Status=="Match"),a.Count(c=>c.Status is "Match" or "Mismatch")),
                Coverage=Ratio(a.Count(c=>c.Status is "Match" or "Mismatch"),a.Length),
                States=a.GroupBy(c=>c.Status).ToDictionary(g=>g.Key,g=>g.Count())};
        }
        return new{
            Seats=SeatMetrics(),RouteReceiptSummary=RouteReceiptSummary(),
            State=preparation?"HeldOpening":m.S("Status"),FinishedTurns=m.I("TotalTurnsCompleted"),FormalResearchGate=false,
            Provider=Ratio(calls.Count(Valid),calls.Length),Tools=Ratio(tools.Count(x=>x.B("Succeeded")),tools.Length),
            UnsuccessfulTools=tools.Where(x=>!x.B("Succeeded")).GroupBy(x=>(Name:x.S("ToolName"),Error:x.S("ErrorCode")))
                .Select(g=>new{g.Key.Name,g.Key.Error,Count=g.Count()}).OrderByDescending(x=>x.Count),
            Orders=new{
                Outcomes=orders.GroupBy(a=>a.S("Outcome")).ToDictionary(g=>g.Key,g=>g.Count()),
                Attempts=gameOrders.Length,PreflightOnly=preflights.Length,Posted=sent.Length,
                PathNotSent=gameOrders.Count(a=>IsPathStop(a)||NoRouteStatus(a)||BusyPathNotSent(a)),
                PathExplicitFail=gameOrders.Count(IsPathStop),PathStatusUndisclosed=gameOrders.Count(NoRouteStatus),
                PathReadUnavailable=gameOrders.Count(BusyPathNotSent),
                SettlementCursorNotSent=gameOrders.Count(StoppedSite),
                DepositChannelNotSent=gameOrders.Count(StoppedDeposit),
                BattleCursorNotSent=gameOrders.Count(BattleCursorNotSent),
                DispatchUnknown=gameOrders.Count(a=>!Preflight(a) && !Dispatched(a) && !IsPathStop(a) && !NoRouteStatus(a) &&
                    !StoppedSite(a) && !StoppedDeposit(a) && !BattleCursorNotSent(a) && !BusyPathNotSent(a)),
                AppliedAmongPosted=Ratio(postedApplied.Length,sent.Length),
                ValidReceiptsAmongPosted=Ratio(sent.Count(SuccessfulOrder),sent.Length),
                PositiveEffectsWithDeliveryAmongPosted=Ratio(outcomes.Count(Closed),sent.Length),
                PairedWithoutObservedConflict=Ratio(outcomes.Count(x=>Closed(x)&&Exact(x)),gameOrders.Length),
                Applied=Ratio(applied.Length,gameOrders.Length),VerifiedNativeReceipts=Ratio(outcomes.Count(x=>x.Acknowledged=="Match"),gameOrders.Length),
                AlignedEffectAndSpecificFeedbackAmongPosted=Ratio(outcomes.Count(AlignedReceipt),sent.Length),
                DirectEffects=Ratio(outcomes.Count(x=>x.State=="Match"),gameOrders.Length),
                Transit=outcomes.Count(x=>x.State=="InTransit"),WithBothNativeFrames=Ratio(outcomes.Count(x=>x.NativePaired),gameOrders.Length),
                SemanticFeedback=Ratio(outcomes.Count(x=>x.Returned=="Match"),gameOrders.Length),
                VerifiedWithSpecificFeedback=Ratio(outcomes.Count(x=>x.Acknowledged=="Match" && x.State=="Match" &&
                    (FullyReturned(x) || DetailedNext(x))),gameOrders.Length),
                VerifiedWithSpecificFeedbackAmongPosted=Ratio(outcomes.Count(x=>x.Acknowledged=="Match" && x.State=="Match" &&
                    (FullyReturned(x) || DetailedNext(x))),sent.Length),
                LastBatchPrompt=outcomes.Count(NextReceipt),
                WakeReceipts=outcomes.Count(wakeDeliveries.Contains),
                QueueWakeReceipts=queueWakeRows.Count(v=>v.Status=="Match"),
                QueueWakeSources=queueWakeRows.Count(v=>v.SourceBound),
                QueueWakeUnverifiedClaims=queueWakeRows.Count(v=>v.Claimed && v.Status!="Match"),
                LastBatchDetails=outcomes.Count(x=>NextReceipt(x) && boundDetail.Contains(x)),
                LastBatchOnlyCounts=outcomes.Count(x=>NextReceipt(x) && !boundDetail.Contains(x)),
                LastBatchTools=new{
                    Bound=checks.Count(x=>x.Stage=="NextPromptReceipt" && x.Status=="Match"),
                    Specific=checks.Count(x=>x.Stage=="NextPromptDetail" && x.Status=="Match"),
                    CountOnly=checks.Count(x=>x.Stage=="NextPromptDetail" && x.Status=="CountOnly")
                },
                ReceiptEffectAndFeedback=Ratio(outcomes.Count(x=>x.Acknowledged=="Match" && x.State=="Match" &&
                    (x.Returned=="Match" && x.Receipt=="FullBody" || NextReceipt(x) || wakeDeliveries.Contains(x))),gameOrders.Length)
            },
            NextToolMessage=Ratio(comparable.Count(c=>c.Status=="Match"),comparable.Length),InFlight=replies.Length-comparable.Length,
            Terrain=new{Frames=grids.Count(x=>x.First),Cells=grids.Where(x=>x.First).Sum(x=>x.Compared),
                Problems=grids.Where(x=>x.First).Sum(x=>x.DifferentCells),
                RepeatFrames=grids.Count(x=>!x.First),RepeatProblems=grids.Where(x=>!x.First).Sum(x=>x.DifferentCells)},
            Dimensions=new[]{"SeatCoverage","OverviewToSeat","CityScope","CityBreakdown","CitiesToPrompt","SeatToPrompt","QueueToPrompt","DepositToPrompt","MilitaryEvidence","MilitaryToPanel","MilitaryToPrompt","ResearchStock","LaterResearch","EngineFrame","NativeFacts","NativeFog","NativeRoster","NativeArmy","NativeUnits",
                "NativeCity","NativeQueue","NativeTerrain","NativeCulture","NativeStars","SimulationStars","SimulationClock","SimulationTravel","SimulationControl","SimulationCulture","SimulationPriority","SimulationTarget","SimulationEconomy","SimulationCity","SimulationPopulation","SimulationPopulationRepeat","SimulationCityFaith","SimulationCityFaithRepeat","SimulationJobs","SimulationConstruction","SimulationProject","ProjectToModel","SimulationRelations","SimulationNarrative","WakeReceipt","BattleStop","HistoricalPanel","HistoricalBattle","SimulationQueue","ResearchToPlayer","SimulationArmy","SimulationExplore","SimulationRouteTime","SeaForecast","FoundingRoute","RouteCancellation","PurchasePrice","SimulationBattle","SimulationBattleActions","SimulationBattleActionsRepeat","SimulationReport","BattleToModel","SimulationArmyToModel","ClosedBattleToModel","HistoricalClosedBattle","SimulationTrade","SimulationBuyer","BuyerToModel","NativeProduction","NativeDetection","NativeRevision","QueueStop","Preflight","PreflightFeedback","DeclinedJoin","DeclinedJoinFeedback","MoveDenied","MoveDeniedFeedback","LaterEngagement",
                "LaterCorrection","PendingReceipt","PendingFrames","PendingFeedback","RouteInput","RouteToPlayer","RangeToPlayer","HistoricalRange","PanelInput","MapDelivery","MapEvidence","MapReadback","MapEngineFrame","NativeReadback","FrameOnlyReadback","NativeClock","ReceiptLink",
                "ChosenTool","ArgumentSchema","CityEditDelivery","WholeFeedbackBody","FeedbackFacts","NextPromptReceipt","NextPromptDetail","ChoiceTrace","TurnRelease","TurnTransition","UsageDetail"}.Select(Facts),
            Details=outcomes
        };
    }
    string[] Failures()
    {
        if(preparation)return [];
        var reasons=new List<string>();
        void Need(bool ok,string note){if(!ok)reasons.Add(note);}
        Need(m.S("Status")=="Completed" && m.I("TotalTurnsCompleted")>0,"run-incomplete");
        Need(calls.Length>0 && calls.All(Valid),"provider-not-verified");
        if(MixedAttempt())Need(MixedProof().AllSeats,"mixed-provider-not-verified");
        Need(expectedPlayers.Count>0 && expectedPlayers.SetEquals(openings.Keys) &&
            expectedPlayers.Select(x=>x.Turn).Distinct().Count()==m.I("TotalTurnsCompleted") &&
            checks.Any(c=>c.Stage=="SeatCoverage" && c.Key=="Declared") &&
            checks.Where(c=>c.Stage=="SeatCoverage").All(c=>c.Status=="Match"),"seat-coverage");
        Need(tools.Length>0 && checks.Count(c=>c.Stage=="ChosenTool" && c.Status=="Match")==tools.Length,"tool-binding");
        Need(orders.Count(a=>a.S("Outcome")=="Applied")==outcomes.Count && outcomes.Count>0,"action-coverage");
        Need(m.I("PendingOrders")==0 && m.I("RejectedOrders")==0,"non-applied-orders");
        Need(directTargets.Count==outcomes.Count && directTargets.All(ConfirmedTarget),"direct-target-coverage");
        Need(outcomes.All(x=>x.Acknowledged=="Match" && x.State=="Match"),"effect-not-demonstrated");
        Need(outcomes.All(x=>FullyReturned(x) || DetailedNext(x)),"feedback-not-demonstrated");
        Need(!queueWakeRows.Any(v=>v.Claimed && v.Status!="Match"),"unverified-queue-wake-claim");
        Need(referenceToken!=null && paired.Count>0 && outcomes.All(x=>x.NativePaired),"independent-samples-incomplete");
        Need(outcomes.Count>0 && outcomes.All(AlignedReceipt),"uncertain-observation-or-feedback");
        Need(openings.Count>0 && checks.Any(c=>c.Stage=="SeatToPrompt") && checks.Any(c=>c.Stage=="TurnRelease"),"turn-proof");
        foreach(string name in new[]{"Conservation","ActionFrames","ReceiptLink","ProviderProof","EngineFrame","NativeClock","OverviewToSeat",
            "SeatToPrompt","NativeFacts","NativeRoster","NativeArmy","NativeUnits","NativeFog","NativeCity","NativeQueue","NativeStars","SimulationStars",
            "MapEvidence","MapEngineFrame","MapDelivery","MapReadback","NativeReadback","ToolCount","WholeFeedbackBody","TurnRelease"}){
            Need(!checks.Any(x=>x.Stage==name && x.Status is not ("Match" or "NativeSentinel" or "NoQueueSnapshot" or "RetiredView")),name);
        }
        Need(checks.Count(c=>c.Stage=="WholeFeedbackBody" && c.Status=="RetiredView")==
            checks.Count(c=>c.Stage=="HistoricalPanel" && c.Status=="Match"),"historical-receipts");
        Need(tools.All(x=>x.P("Delivery").Known() || x.B("IsEndTurnGate")),"tool-receipt");
        Need(executionRequired>0 && executionVerified==executionRequired &&
            executionRequired==orders.Count(x=>x.S("Outcome") is "Applied" or "Rejected" or "PendingOrUnverified"),"execution-coverage");
        Need(checks.Count(x=>x.Stage=="ToolBatch" && x.Status=="Match")==calls.Length,"tool-batch");
        Need(checks.Count(x=>x.Stage=="FeedbackInRequest")==tools.Length &&
            checks.Count(x=>x.Stage=="WholeFeedbackBody" && x.Status is "Match" or "RetiredView")==
            checks.Count(x=>x.Stage=="FeedbackInRequest" && x.Status=="Match"),"response-coverage");
        Need(!checks.Any(c=>c.Status is "Mismatch" or "Missing" or "Unhandled" || c.Stage=="FeedbackInRequest" &&
            c.Status is not ("Match" or "LastBatch" or "TurnClosed" or "WakeBoundary") || c.Stage=="WakeReceipt" && c.Status!="Match"),"unresolved-checks");
        return reasons.Distinct().ToArray();
    }
}
