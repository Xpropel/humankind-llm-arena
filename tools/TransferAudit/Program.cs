using System.Globalization;
using System.Text;
using System.Security.Cryptography;
using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;
using J=System.Text.Json.JsonElement;
using static Source;

static class Source
{
    public static J P(this J j,string key)=>j.ValueKind==JsonValueKind.Object && j.TryGetProperty(key,out var v)?v:default;
    public static J At(this J j,string path)=>path.Split('.').Aggregate(j,(p,k)=>p.P(k));
    public static bool Known(this J j)=>j.ValueKind!=JsonValueKind.Undefined && j.ValueKind!=JsonValueKind.Null;
    public static string S(this J j,string key)=>j.P(key).ValueKind==JsonValueKind.String?j.P(key).GetString()!:"";
    public static int I(this J j,string key)=>j.P(key).ValueKind==JsonValueKind.Number && j.P(key).TryGetInt32(out int i)?i:-1;
    public static bool B(this J j,string key)=>j.P(key).ValueKind==JsonValueKind.True;
    public static IEnumerable<J> List(this J j,string key)=>j.P(key).ValueKind==JsonValueKind.Array?j.P(key).EnumerateArray():[];
    public static decimal? D(this J j)=>j.ValueKind==JsonValueKind.Number && j.TryGetDecimal(out var n)?n:null;
    public static string Value(this J j)=>!j.Known()?"":j.ValueKind==JsonValueKind.Number?(j.D()?.ToString("G29",CultureInfo.InvariantCulture)??j.GetRawText()):j.ToString();
    public static string Digest(byte[] b)=>Convert.ToHexString(SHA256.HashData(b));
    public static string Digest(string s)=>Digest(Encoding.UTF8.GetBytes(s));
    public static string ToolDigest(string id,string name,string args)=>Digest(Digest(id)+Digest(name)+Digest(args));
    public static bool Same(this string a,string b)=>!string.IsNullOrEmpty(a) && string.Equals(a,b,StringComparison.OrdinalIgnoreCase);
    public static bool UniqueKeys(J j){
        if(j.ValueKind==JsonValueKind.Array)return j.EnumerateArray().All(UniqueKeys);
        if(j.ValueKind!=JsonValueKind.Object)return true;
        var seen=new HashSet<string>(StringComparer.Ordinal);
        return j.EnumerateObject().All(p=>seen.Add(p.Name)&&UniqueKeys(p.Value));
    }
    public static J Parse(byte[] data){
        using var d=JsonDocument.Parse(data);
        return d.RootElement.Clone();
    }
    public static J Parse(string data)=>Parse(Encoding.UTF8.GetBytes(data));
    public static void Require(bool ok,string reason){if(!ok)throw new InvalidDataException(reason);}
}

internal sealed record Check(string Stage,int Turn,int Seat,int Round,int Frame,string Key,string Status,string Expected,string Seen);
internal static class Program
{
    public static int Main(string[] args){
        CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
        try{
            if(args.Length==3 && args[0]=="--replay-battles")return new Trial(args[1],args[2]).ReplayAttacks(true);
            if(args.Length==4 && args[0]=="--opening")return new Trial(args[1],args[2],args[3],true).Run();
            if(args.Length==3 && args[0]=="--replay-attacks")return new Trial(args[1],args[2]).ReplayAttacks();
            if(args.Length==3 && args[0]=="--exercise")return new Trial(args[1],args[2]).Exercise();
            bool strict=args.Length>2 && args[^1]=="--closed";
            if(strict)args=args[..^1];
            if(args.Length!=2 && (args.Length!=4 || args[2]!="--reference"))
                throw new ArgumentException("TransferAudit run_dir out_dir [--reference native.jsonl] [--closed]");
            return new Trial(args[0],args[1],args.Length==4?args[3]:null).Run(strict);
        }catch(Exception e){
            Console.Error.WriteLine("TransferAudit stopped: "+e.GetType().Name+" "+(e is InvalidDataException?e.Message:"Invalid or unreadable archive."));
            return 2;
        }
    }
}
internal sealed partial class Trial
{
    readonly string path,output;
    readonly J m;
    readonly List<Check> checks=[];
    readonly J[] calls,tools,orders,views;
    readonly string game,load,id;
    readonly bool live,preparation;
    readonly Dictionary<(int,int),int> openings=new();
    public Trial(string input,string dest,string? samplesFile=null,bool openingOnly=false){
        path=Path.TrimEndingDirectorySeparator(Path.GetFullPath(input));output=Path.GetFullPath(dest);
        Require(!output.StartsWith(path+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)&&!output.Same(path),"Output overlaps trial");
        preparation=openingOnly;
        string report="match_manifest.json";
        if(preparation){
            string[] available=Directory.GetDirectories(Child("turns"),"turn_*");
            Require(available.Length==1 && Regex.IsMatch(Path.GetFileName(available[0]),@"^turn_[0-9]{4,8}$"),
                "A held observation must contain exactly one published turn");
            report="turns/"+Path.GetFileName(available[0])+"/operator.json";
        }
        m=Parse(ReadPublishedBytes(Child(report)));
        if(preparation)Require(m.I("Turn")>=1 && report==$"turns/turn_{m.I("Turn"):D4}/operator.json",
            "Mismatched opening turn");
        live=m.S("Status")=="Running";
        id=m.S(preparation?"PreparationId":"RunId");game=m.S("GameId");load=m.S(preparation?"LoadId":"LastLoadId");
        Require(id.Length>0&&game.Length>0&&load.Length>0&&UniqueKeys(m),"Unbound manifest");
        if (!preparation) JournalStable(path);
        calls=ReadRows("llm_calls.jsonl");tools=ReadRows("tool_calls.jsonl");
        Require(calls.All(ConsistentUnclosed),"Inconsistent incomplete CLI item diagnostic.");
        orders=ReadRows("action_audit.jsonl");views=ReadRows("action_view_index.jsonl");
        if (!preparation) JournalStable(path);
        if(!preparation)BindActionPages();
        if(samplesFile!=null)LoadSamples(samplesFile);
    }
    string Child(string rel){
        Require(!Path.IsPathRooted(rel)&&!rel.Contains(':')&&!rel.Split('\\','/').Contains(".."),"Unsafe archived path");
        string p=Path.GetFullPath(Path.Combine(path,rel));
        Require(p.StartsWith(path+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase),"Escaped input");
        for(string? which=p; which!=null&&!which.Same(path);which=Path.GetDirectoryName(which))
            if(File.Exists(which)||Directory.Exists(which))
                Require(!File.GetAttributes(which).HasFlag(FileAttributes.ReparsePoint),"Linked trial path");
        return p;
    }
    J[] ReadRows(string key){
        var p=Child(key);
        bool strictIndex=!preparation && key=="action_view_index.jsonl" && HumankindArena.Recording.ActionPageCodec.Packed(m);
        if(strictIndex)Require(!Directory.Exists(p),"Invalid packed action index");
        if(!File.Exists(p))return [];
        var all=new List<J>();
        var data=live?ReadPublishedBytes(p):null;
        using Stream opened=data==null?File.OpenRead(p):new MemoryStream(data,0,CompleteLength(data),false);
        if(strictIndex){
            foreach(string s in HumankindArena.Recording.ActionPageCodec.IndexRows(opened)){
                var item=Parse(s);
                Require(UniqueKeys(item),"Duplicate action index keys");
                all.Add(item);
            }
            return all.ToArray();
        }
        using var input=new StreamReader(opened,new System.Text.UTF8Encoding(false,true));
        while(input.ReadLine() is string line){
            if(line.Length==0)continue;
            var row=Parse(line);Require(UniqueKeys(row),"Duplicate ledger keys");all.Add(row);
        }
        return all.ToArray();
    }
    // Only decode sibling frames for printing evidence, without moving native
    // discrepancies to the earlier order. The sibling keeps its own audit.
    J DecodeVerifiedView(string rel,int t,int e,int frame,string hash,bool gz){
        var v=ReadIndexedViewBody(rel,t,e,frame,hash,gz,out var page);
        return ValidateDecodedPage(v,t,e,frame,page);
    }
    J ValidateDecodedPage(J v,int t,int e,int frame,IndexedActionPage? page){
        if(page?.Storage!=null)HumankindArena.Recording.ActionPageCodec.CheckIdentity(v,e,t,frame,game,load);
        var meta=v.P("Meta");
        Require(meta.I("Turn")==t && meta.I("EmpireIndex")==e && meta.S("GameId")==game && meta.S("LoadId")==load &&
            meta.I("SandboxFrame")==frame && UniqueViewKeys(v,page!=null),"View identity or structure mismatch");
        if(page!=null)page.Inspected=true;
        return v;
    }
    J ReadView(string rel,int t,int e,int frame,string hash,bool gz){
        var v=DecodeVerifiedView(rel,t,e,frame,hash,gz);
        return InspectPlayerPage(v,t,e,frame,hash,gz);
    }
    J InspectPlayerPage(J v,int t,int e,int frame,string hash,bool gz){
        RecordFields(v,hash,gz,t,e,frame);
        RememberDecisionView(v,hash,gz,t,e,frame);
        StoreRosters(v,t,e,frame,hash);
        NoteEngagements(v,t,e,frame);
        CompareSample(v,t,e,frame,hash);
        RememberFaithWindow(v,hash,t,e,frame);
        RememberTransitClock(v,hash);
        RememberWonderPoint(v,hash,t,e,frame);
        RememberBattleRoleView(v,hash,t,e,frame);
        return v;
    }
    static string Number(decimal v)=>v.ToString("G29",CultureInfo.InvariantCulture);
    static string Safe(string s)=>s.Length<=70 && Regex.IsMatch(s,@"^[a-zA-Z0-9_+.,%#=/\- ]*$")?s:"withheld";
    void CheckValue(string stage,int t,int e,int r,int frame,string name,string expected,string actual,string? state=null){
        state??=expected.Length==0?"NoSource":actual.Length==0?"Missing":expected==actual?"Match":"Mismatch";
        checks.Add(new(stage,t,e,r,frame,name,state,Safe(expected),Safe(actual)));
    }
    static string Match(string text,string exp,int n=1){
        var m=Regex.Match(text,exp,RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1));return m.Success?m.Groups[n].Value:"";
    }
    void CheckPreparedOpening(){
        int t=m.I("Turn"),frame=m.I("EndFrame");
        var seats=m.List("ArchiveSeatSha256").ToArray();
        Require(m.I("Schema")==2 && m.B("ConditionsMet") && !m.List("Failures").Any() &&
            t>=1 && frame>=0 && m.S("Fingerprint").Length==64 && seats.Length==4 &&
            m.List("Seats").Select(v=>v.I("Seat")).SequenceEqual([0,1,2,3]),"Missing held opening identity");
        for(int seat=0;seat<4;seat++){
            string rel=$"turns/turn_{t:D4}/empire_{seat}/human_view.json.gz";
            ReadView(rel,t,seat,frame,seats[seat].Value(),true);
            openings.Add((t,seat),frame);
        }
        CheckValue("OpeningScope",t,-1,0,frame,"ExactNativeSeats","4",paired.Count.ToString(),
            paired.Count==4?"Match":"NoNativeFrame");
    }
    int RunChecks(){
        if(preparation){
            CheckPreparedOpening();
            return checks.Count(x=>x.Status=="Mismatch");
        }
        CompareOpening();
        CheckSeatCoverage();
        CompareMessages();
        CheckBoundaries();
        AuditLedger();
        CheckConstructionCarry(Request,DecodeVerifiedView);
        CheckWakeExits();
        CheckQueueWakeReceipts(Request);
        CheckPendingCulture();
        EngagementLinks();
        QueueFollowups();
        LinkRanges();
        ReviewDelayedSites();
        ReviewSiteRoutes();
        return checks.Count(x=>x.Status=="Mismatch");
    }
    public int Run(bool strict=false){
        var conflicts=RunChecks();
        CheckUnreadPackedPages();
        var stats=checks.GroupBy(c=>c.Stage).OrderBy(g=>g.Key).Select(g=>new{
            Stage=g.Key,Matches=g.Count(c=>c.Status=="Match"),Conflicts=g.Count(c=>c.Status=="Mismatch"),
            Missing=g.Count(c=>c.Status=="Missing"),Other=g.Count(c=>c.Status!="Match"&&c.Status!="Mismatch"&&c.Status!="Missing"),
            Total=g.Count(),Kinds=g.GroupBy(c=>c.Status).ToDictionary(q=>q.Key,q=>q.Count())}).ToArray();
        var failures=Failures();
        var (scope,queue)=QueueReviews(conflicts,out var orderOnly);
        var obj=new{Run=id,Strict=strict,ClosedEvidenceProblems=failures,State=preparation?"HeldOpening":m.S("Status"),At=DateTime.UtcNow,OpeningSeats=openings.Count,Calls=calls.Length,Tools=tools.Length,
            ActionRows=orders.Length,ActionViews=views.Length,NativeSamples=samples.Count,NativeRevisions=revisions.Values.Sum(g=>g.Count-1),ReferenceSha256=referenceDigest,
            NativeSeatFrames=paired.Count,Conflicts=conflicts,Stages=stats,SharedInvestmentReview=scope,QueueConflictReview=queue};
        Directory.CreateDirectory(output);
        void Store(string file,object value)=>ReportOutput.Write(Path.Combine(output,file),value);
        Store("field-openings.json",new{DiagnosticOnly=true,Rows=fieldOpenings,
            Scope="Direct manual attack from a visible field contact. Own receipt links the selection. The native sample covers the attacker and own battle only. No defender, result or damage credit."});
        Store("major-field-openings.json",MajorFieldReport());
        Store("major-field-transit.json",MajorFieldTransitReport());
        Store("deployment-joins.json",new{DiagnosticOnly=true,Rows=deploymentJoins,
            Scope="Defending join at deployment. Separate native sets and player-only membership links. No reserve or deployment credit."});
        Store("execution-pairs.json",new{Eligible=executionRequired,Verified=executionVerified,Rows=executionPairs});
        Store("arrival-marker.json",new{DiagnosticOnly=true,Rows=arrivalMarkers});
        Store("queued-replacement.json",ReplacementReport());
        Store("paired-move-windows.json",new{DiagnosticOnly=true,NewDirectCredit=0,NewReceiptCredit=0,
            Scope="Two distinct own movers. Native net displacement between AsOf outer samples. The middle sample agrees off-clock only.",
            Required="Adjacent FullBody receipts. Only the acting army changes tile and spends MP at each pair of player views.",
            Limits="No as-of middle or per-order attribution. ExplicitZero is a missing marker. Points are sampled, not a full path.",
            Rows=pairedArrivals});
        Store("trade-policy-window.json",new{DiagnosticOnly=true,DirectCredit=false,IndividualAttribution=false,
            Scope="Outer buyer and expert-policy endpoints. Middle sample after capture. No attribution to either order.",
            Rows=tradePolicyWindows});
        Store("definition-receipts.json",new{DiagnosticOnly=true,Rows=definitionTraces});
        Store("era-player-receipts.json",EraEntryReport(Request,DecodeVerifiedView,()=>ReadRows("trial_continuations.jsonl").Length>0));
        Store("end-turn-evidence.json",new{Scope="Provider decisions and successful game posts. Markers and native receipts verified separately in TurnRelease.",Rows=gateProofs});
        Store("release-loss-diagnostics.json",ReleaseLossReport());
        Store("released-signing.json",new{DiagnosticOnly=true,Rows=ReleasedSignatures(Request,DecodeVerifiedView)});
        Store("peace-openings.json",PeaceHistoryReport(Request,DecodeVerifiedView,()=>ReadRows("trial_continuations.jsonl").Length>0));
        Store("gift-openings.json",GiftOpeningReport(Request,DecodeVerifiedView,()=>ReadRows("trial_continuations.jsonl").Length>0));
        Store("procession-openings.json",ProcessionOpenings(Request,DecodeVerifiedView,()=>ReadRows("trial_continuations.jsonl").Length>0));
        Store("xs-max.json",RelayProof());
        Store("wire-sizes.json",WireSizeReport());
        Store("decision-views.json",DecisionViewReport());
        Store("expired-panel-openings.json",ExpiredPanelOpenings(Request,DecodeVerifiedView,()=>ReadRows("trial_continuations.jsonl").Length>0));
        Store("opening-city-positions.json",OpeningCityReport(Request,DecodeVerifiedView,()=>ReadRows("trial_continuations.jsonl").Length>0));
        if(MixedAttempt())Store("mixed-max.json",MixedProof());
        Store("consistency.json",Consistency());
        Store("attempt-trace.json",AttemptEvidence());
        Store("catalog-detail.json",new{DiagnosticOnly=true,Scope="The native reading covers city identity only. Clause order is a literal subset of the exact player view.",Rows=catalogReadings});
        Store("engagements.json",engagementHistory);
        Store("battle-role-context.json",BattleRoleContext());
        Store("approach-confirmations.json",ApproachConfirmations());
        if(!live && !preparation)Store("late-approach-settings.json",LateApproachSettings());
        Store("withdrawal-notice-chain.json",ExitPinHistory(directTargets,exitLegs,transitProviders,orders));
        Store("queue-batches.json",queueFollowups);
        Store("project-stops.json",new{ConservationOnly=true,OrderCredit=0,PlacementCredit=0,ReceiptCredit=0,
            Scope="One verified preflight refusal and one unchanged view per pair. No site result. Unsigned tail excluded.",
            Rows=projectStops});
        Store("rejected-tails.json",rejectedTails);
        Store("population-comparison.json",populationReads);
        Store("observation-cost.json",CostReport());
        Store("clock-boundaries.json",ClockBoundaries());
        Store("single-sampling-overlaps.json",SingleSamplingOverlaps());
        Store("city-queue-cutoffs.json",CityQueueCoverage());
        Store("before-dispatch-buyout.json",CashWindowReport());
        Store("faith-row-context.json",new{DiagnosticOnly=true,ScoreCredit=0,
            Scope="Own player district IDs and definitions, independent faith by tile. Later values are context only. No delivery, causation or score inferred.",
            Rows=faithRowChanges});
        Store("faith-clock.json",new{Scope="Independent city property, listed districts and settlement total. Later samples are for context only. Legacy conflicts retained.",Rows=faithClocks});
        Store("faith-observation-windows.json",FaithWindowReport());
        Store("upgrade-faith-delivery.json",UpgradeFaithReport());
        Store("faith-adjacent-panels.json",AdjacentFaithPanels(Request,DecodeVerifiedView));
        Store("shared-participation.json",participations);
        Store("target-evidence.json",TargetEvidence());
        Store("annex-toggle.json",AnnexReport());
        Store("diplomatic-detail.json",new{DiagnosticOnly=true,Rows=diplomaticDetailRows});
        var agreementNotices=ReductionNotices();
        Store("agreement-reduction-envelopes.json",new{DiagnosticOnly=true,FeedbackCredit=0,Rows=agreementNotices});
        var claimNotices=MoneyNotices();
        Store("money-demand-envelopes.json",new{DiagnosticOnly=true,FeedbackCredit=0,TargetCredit=0,
            Scope="Only the selected IDs, their published links and validity are in the signed ticket. No amount, payment, acceptance, independent grievance mapping or tactical result is established by the suffix.",
            Rows=claimNotices});
        Store("diplomatic-notice-bindings.json",DiplomaticNoticeBindings(agreementNotices,claimNotices));
        Store("tactical-gaps.json",new{DiagnosticOnly=true,Rows=tacticalGapNotes});
        var delayedMoves=DeferredMoves();
        Store("deferred-moves.json",delayedMoves);
        Store("in-transit-receipts.json",TransitSummary(JsonSerializer.SerializeToElement(delayedMoves)));
        Store("transit-followups.json",TransitFollowups());
        Store("transit-receipt-links.json",TransitReceiptLinks());
        Store("retreating-route-trace.json",RetreatingMoveReport());
        Store("transit-boundaries.json",TransitBoundaryNotes());
        if(strict && !live && !preparation)Store("route-offers.json",RouteOfferCards());
        if(strict && !live && !preparation)
            Store("move-handoffs.json",MoveHandoffReport(Request,()=>ReadRows("trial_continuations.jsonl").Length>0));
        if(strict && !live && !preparation && calls.Any(c=>c.P("PreviousMoveSegments").ValueKind!=JsonValueKind.Undefined))
            Store("move-segments.json",MoveSegmentReport());
        Store("split-movement.json",SplitReport());
        Store("outpost-routes.json",new{Scope="Route evidence and later cancellation only. No attribution of arrival or settlement.",Rows=siteJourneyRows});
        Store("city-index.json",sitePanels);
        Store("continuation-site-gaps.json",ContinuationSiteReport());
        Store("city-mode-panels.json",modeReceipts);
        Store("deferred-sites.json",new{Scope="Later proof only. No original result or immediate count is replaced.",Rows=delayedSites});
        Store("range-to-move.json",rangeHistory);
        Store("range-after-inspection.json",moveAfterReads);
        Store("source-discrepancies.json",Differences());
        Store("queue-source-evidence.json",QueueSourceReport());
        Store("outpost-route-progress.json",new{DiagnosticOnly=true,Eligible=siteJourneyRows.Count,
            Scope="Bound next openings only. Later movement and observed own sites do not credit the original order.",
            MatchedOpenings=outpostProgress.Count,Rows=outpostProgress});
        Store("deposit-openings.json",depositPrompts);
        Store("shared-project-readback.json",projectRows);
        Store("shared-project-scopes.json",ScopeSummary());
        Store("project-input-levels.json",ProjectInputLevels());
        Store("shared-project-views.json",ProjectViewIndex());
        Store("wonder-panel-observations.json",WonderPanelReport());
        Store("queue-alignment-context.json",QueueScopeTrace());
        Store("wake-receipts.json",handoffChecks);
        if(!preparation)Store("wake-tactical-boundaries.json",WakeTacticalReport(Request));
        Store("queue-wake-receipts.json",new{Scope="Authenticated same-turn queue reminders only. No credit for full tool bodies, current visibility, next-turn summaries or battle exits.",Rows=queueWakeRows});
        Store("battle-stops.json",battleStops);
        Store("science-delivery.json",scienceReceipts);
        Store("science-observations.json",scienceObservations);
        Store("science-constrained.json",ConstrainedResearchReport());
        Store("science-queue-comparison.json",QueueCrosscheckReport());
        Store("science-order-only.json",orderOnly);
        Store("science-order-windows.json",ResearchOrderWindows());
        Store("retired-panel-batches.json",HistoryFollowupReport());
        Store("superseded-text.json",SupersededReport());
        Store("retired-panel-wording.json",RetiredPanelWordingReport());
        if(!preparation)Store("published-land-windows.json",LandPairReport());
        Store("retired-text-only.json",RetiredTextReport());
        Store("retired-wake-panels.json",WakeHistoryReport());
        if(!live && !preparation)Store("retired-wake-moves.json",WakeMoveHistoryReport());
        Store("retired-confirmation-interleaving.json",ConfirmationInterleavingReport(Request,DecodeVerifiedView));
        Store("retired-research-panels.json",ResearchPanelHistoryReport(Request,DecodeVerifiedView));
        Store("empire-squadron-scope.json",EmpireSquadronReport(Request,DecodeVerifiedView));
        Store("pending-conversions.json",new{DiagnosticOnly=true,HistoricalCredit=0,Rows=conversionReadings});
        Store("local-packing.json",new{DiagnosticOnly=true,
            Scope="Locally archived CLI inputs after an interrupted attempt. Receipt, model activity and usage remain unknown. Scores unchanged.",
            Rows=preparedInputs});
        Store("relay-packing.json",new{DiagnosticOnly=true,
            Scope="Bodies in an archived relay request after a failed attempt. No provider acknowledgement, delivery credit or usage inference.",
            Rows=relayInputs});
        Store("receipt-windows.json",new{DiagnosticOnly=true,DeliveryCredit=0,
            Scope="Next recorded same-session call versus the legacy comparison call. A retry attempt is not a new call. No receipt or billing inferred.",
            Rows=receiptWindows});
        Store("resumed-relay-reads.json",new{DiagnosticOnly=true,
            Scope="Read-only batches in a failed local input, followed by a fresh same-seat request. No inference of remote receipt, usage, restored history or recovery permission.",
            Rows=resumedRelayReads});
        Store("prior-queue-evidence.json",priorEvidence);
        Store("closing-explore-history.json",ExploreHistoryReport());
        Store("released-edits.json",new{DiagnosticOnly=true,Rows=ReleasedEdits(Request,DecodeVerifiedView)});
        Store("released-construction.json",new{DiagnosticOnly=true,Rows=constructionCarry});
        Store("released-queue-chain.json",new{DiagnosticOnly=true,ScoreCredit=0,
            Scope="Previously observed edits at each tool end. The opening queue is a separate view. No original tool body, current display, payment or completion is inferred.",
            Rows=ReleasedQueueChains(Request,DecodeVerifiedView)});
        Store("study-boundaries.json",StudyBoundaries());
        Store("fields.json",FieldReport());Store("field-opportunities.json",OpportunityReport());Store("roster-timing.json",rosterDrift);Store("choices.json",choiceTraces);Store("research.json",transitions);Store("terrain.json",grids);Store("timing.json",timings);Store("late-queue.json",delayedQueue);Store("checks.json",checks);Store("scorecard.json",Scorecard());Store("summary.json",obj);
        Console.WriteLine($"Opening seats={openings.Count} calls={calls.Length} tools={tools.Length} actions={orders.Length} state={m.S("Status")}");
        foreach(var s in stats)Console.WriteLine($"{s.Stage,-22} matched={s.Matches} mismatch={s.Conflicts} missing={s.Missing} other={s.Other}");
        Console.WriteLine($"Diagnostic only. Raw conflicts={scope.RawConflicts} explained by local and shared project amounts={scope.ExplainedSharedInvestments} (including {scope.IncludedRepeatRows} repeat rows) remaining to review={scope.RemainingRawConflictsToReview}");
        return conflicts>0 || strict && failures.Length>0 || preparation && (paired.Count!=4 || checks.Any(c=>c.Status=="Missing")) ? 1 : 0;
    }
}
