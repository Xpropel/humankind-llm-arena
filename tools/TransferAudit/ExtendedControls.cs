using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    void TransferControls(Action<bool,string> check,J first)
    {
        CheckOwnDeploymentSwaps(check);
        JoinedControls(check,Change);
        SharedEntryControls(check);
        ForestStartControls(check);
        CheckNewDeployment(check);
        OwnLossImpactControls(check);
        OwnStrikeFlagControls(check);
        StationaryImpactControls(check);
        SharedAttackIndexControls(check);
        CaptureReadControls(check);
        LocalAttemptControls(check,Change);
        HistoryFollowupControls(check,Change);
        CheckNotices(check);
        ClockBoundaryControls(check);
        SingleSamplingControls(check);
        CityQueueCoverageControls(check,Change);
        MovementNoticeControls(check);
        RosterNoticeControls(check);
        OutsideControls(check);
        QueueCarryControls(check);
        QueueRevisionControls(check);
        ProjectControls(check);
        ProjectStopControls(check,Change);
        PlaceSiteControls(check);
        FoggedPlacementControls(check,Change);
        ClaimControls(check,Change);
        FundingControls(check);
        CityFaithControls(check,Change);
        StallInboxControls(check,Change);
        LaterFaithControls(check,Change);
        AdjacentFaithControls(check,Change);
        AllianceControls(check);
        RefusedMoneyControls(check,Change);
        RefusedHistoryControls(check,Change);
        ReductionNoticeControls(check,Change);
        DiplomaticInboxControls(check);
        RefusalControls(check,Change);
        WakeChecks(check);
        DatedRefusalControls(check,Change);
        QueueWakeChecks(check);
        ExpiredPanelOpeningControls(check,Change);
        CampAssetControls(check,Change);
        OwnConfirmationControls(check,Change);
        ConfirmationInterleavingControls(check,Change);
        ResearchPanelHistoryControls(check,Change);
        EmpireSquadronControls(check,Change);
        UpgradeFaithControls(check,Change);
        UpgradeFaithBindingControls(check,Change);
        SampleCostControls(check,Change);
        AttemptTraceControls(check,Change);
        TransitControls(check,Change);
        DeniedRouteAdviceControls(check,Change);
        DeniedMapControls(check,Change);
        BusyPathReadControls(check,Change);
        TransitLedgerControls(check,Change);
        FrameLabelControls(check,Change);
        CatalogPanelControls(check,Change);
        PanelAlertControls(check,Change);
        NoticeTailControls(check,Change);
        AttestedPreviewControls(check,Change);
        SigningChecks(check);
        StopControls(check);
        RecruitmentTailControls(check,Change);
        NoticeControls(check);
        SiteStopControls(check,Change);
        StopMarchControls(check,Change);
        PurchaseControls(check,Change);
        LiveTransfer302Controls(check,Change);
        LiveTransfer303Controls(check,Change);
        UnavailableScienceBuyoutControls(check);
        LiveTransfer304Controls(check,Change);
        LiveTransfer305Controls(check,Change);
        LiveTransfer306Controls(check,Change);
        ExtractorControls(check,Change);
        InvestorCampControls(check);
        LuxuryControls(check,Change);
        StableLuxuryControls(check,Change);
        SharedCashControls(check);
        LandClaimControls(check,Change);
        EnclosedControls(check,Change);
        BlitzControls(check,Change);
        MigrationControls(check,Change);
        AnnexControls(check,Change);
        DefensePhaseControls(false,check);
        DefensePhaseControls(true,check);
        ApproachConfirmationControls(check);
        ContinuationControls(check,Change);
        ImportControls(check,Change);
        AvailablePopulationDistrictControls(check,Change);
        DirectPeopleBuildingControls(check);
        DirectMoneyControls(check,Change);
        TimedFoodControls(check);
        ReplacementControls(check);
        ClosedProcessionControls(check);
        PatronControls(check);
        PatronInvestmentControls(check);
        PingMapControls(check);
        TermsIntegrityControls(check);
        CancelFrameControls(check);
        FogReceiptControls(check);
        FieldOpeningControls(check,Change);
        MajorFieldControls(check,Change);
        UpgradeIntentControls(check);
        LocalProgressControls(check);
        RosterLocationControls(check);
        LawNoticeControls(check);
        QueueOriginControls(check);
        BuyerControls(check,Change);
        TradePageControls(check);
        ExplorerControls(check,Change);
        SwitchControls(check);
        RouteClockControls(check,Change);
        CivicControls(check,Change);
        RepealControls(check,Change);
        ConcurrentClockControls(check,Change);
        ReleasedPanelCases(check,Change);
        FramedOrderCases(check,Change);
        CreedControls(check,Change);
        OutgoingControls(check,Change);
        MoneyDemandControls(check,Change);
        PreviewControls(check);
        AbilityQueryControls(check);
        ModeHintControls(check);
        TenetReceiptControls(check);
        DefinitionReceiptControls(check);
        EraEntryControls(check,Change);
        YieldControls(check,Change);
        OfferTextChecks(check,Change);
        ReleaseControls(check,Change);
        IntroductionControls(check,Change);
        GrantControls(check,Change);
        BookControls(check,Change);
        InstantControls(check,Change);
        SiteRouteControls(check,Change);
        OutpostProgressControls(check,Change);
        SplitChecks(check);
        UnitIntervalChecks(check);
        RouteClassControls(check);
        RouteNoticeControls(check);
        CheckMapAlertControls(check,Change);
        RunPromotionTests(check,Change);
        RunAdoptionTests(check,Change);
        ReplyCoverageTests(check);
        RunDiplomaticClosureControls(check,Change);
        RunPeerControls(check,Change);
        RunMapEchoBlockControls(check);
        FiledTests(check,Change);
        CheckOrderClockControls(check);
        SaleDisplayControls(check);
        PressureControls(check,Change);
        MinorSwapControls(check,Change);
        UnitActionControls(check,Change);
        PopulationControls(check,Change);
        ForecastControls(check,Change);
        PopulationProjectControls(check,Change);
        FaithClockControls(check,Change);
        CancellationControls(check,Change);
        PollControls(check,Change);
        OpportunityControls(check);
        CashRecruitmentControls(check,Change);
        BuyoutCityShiftControls(check,Change);
        ReadbackScopeTests(check);
        ArmyHealControls(check,Change);
        ScienceCountControls(check,Change);
        RouteScienceAlertControls(check);
        DepositChannelControls(check,Change);
        ShiftControls(check,Change);
        ConstructionStatusControls(check);
        OpeningPaymentControls(check,Change);
        ApproachReplyControls(check,Change);
        BattleTicketControls(check,Change);
        check(ApproachPath(JsonSerializer.SerializeToElement(new{}))=="NotReported" &&
            ApproachPath(JsonSerializer.SerializeToElement(new{PathResultStatus="Success"}))=="Match" &&
            ApproachPath(JsonSerializer.SerializeToElement(new{PathResultStatus=0}))=="Mismatch" &&
            ApproachPath(JsonSerializer.SerializeToElement(new{PathResultStatus="Fail"}))=="Mismatch","12.withheld-path-is-not-success");
        var routeArg=JsonSerializer.SerializeToElement(new{armyId="2768",targetId="2707",mode="move",maxTurns=2,acceptHostileAtDestination=true});
        var routeCmd=JsonSerializer.SerializeToElement(new{attackerArmyGuid="2768",targetGuid="2707",maxTurns="2",acceptHostileAtDestination="true"});
        var originActor=JsonSerializer.SerializeToElement(new{Meta=new{EmpireIndex=0,WorldWidth=76,WorldHeight=43},
            Military=new{VisibleForeignArmies=new[]{new{ArmyGuid=2707,OwnerEmpireIndex=2,Column=26,Row=10,TileIndex=786}}},
            Map=new{HexTilesIncluded=true,ExploredHexTiles=new[]{new{TileIndex=786,Column=26,Row=10,VisibleArmyGuid=2707,VisibilityState="LiveVisible"}}}});
        bool Selected(J v,J arg,J cmd)=>SelectedArmyCell(v,arg,cmd,0)==786;
        var withXY=Change(routeArg,k=>{k["x"]=26;k["y"]=10;});var withTile=Change(routeCmd,k=>k["tileIndex"]="786");
        check(Selected(originActor,routeArg,routeCmd) && Selected(originActor,withXY,withTile) &&
            !Selected(originActor,Change(routeArg,k=>k["x"]=26),withTile) && !Selected(originActor,routeArg,withTile) &&
            !Selected(originActor,withXY,routeCmd) && !Selected(originActor,Change(withXY,k=>k["y"]=11),withTile),"12.target-reference-and-coordinates");
        check(!Selected(Change(originActor,k=>k["Map"]!["ExploredHexTiles"]![0]!["VisibilityState"]="ExploredFogged"),routeArg,routeCmd) &&
            !Selected(Change(originActor,k=>k["Map"]!["ExploredHexTiles"]![0]!["VisibleArmyGuid"]=999),routeArg,routeCmd) &&
            !Selected(Change(originActor,k=>k["Military"]!["VisibleForeignArmies"]![0]!["IsInvisible"]=true),routeArg,routeCmd) &&
            !Selected(Change(originActor,k=>k["Meta"]!["EmpireIndex"]=1),routeArg,routeCmd),"12.contact-must-be-visible");
        check(!Selected(Change(originActor,k=>k["Military"]!["VisibleForeignArmies"]!.AsArray().Add(
            k["Military"]!["VisibleForeignArmies"]![0]!.DeepClone())),routeArg,routeCmd) &&
            !Selected(Change(originActor,k=>k["Map"]!["ExploredHexTiles"]!.AsArray().Add(
            k["Map"]!["ExploredHexTiles"]![0]!.DeepClone())),routeArg,routeCmd),"12.duplicate-approach-target");
        check(ApproachOptions(routeArg,routeCmd) && !ApproachOptions(routeArg,Change(routeCmd,n=>n["acceptHostileAtDestination"]="false")) &&
            !ApproachOptions(routeArg,Change(routeCmd,n=>n["forcedPenultimateTile"]="780")) &&
            !ApproachOptions(Change(routeArg,n=>n["acceptFriendlyAtDestination"]=true),routeCmd) &&
            !ApproachOptions(Change(routeArg,n=>n["useInstantResolve"]=false),routeCmd),"12.route-parameters-paired");

        J HexTool(int f,int writes=0,string key="x")=>JsonSerializer.SerializeToElement(new{ToolName="map_hex",ToolCallId=key,
            Succeeded=true,VerifiedActions=0,OrderRows=writes,Delivery=new{Schema=1,InputFrame=f,ReturnedFrame=f,
            BodySha256=Digest("cell"),BodyChars=4}});
        J Echo(string value,string key="x")=>JsonSerializer.SerializeToElement(new{role="tool",tool_call_id=key,content=value});
        check(ReadOnlyHex(HexTool(510),501,510) && !ReadOnlyHex(HexTool(511),501,510) &&
            !ReadOnlyHex(HexTool(500),501,510) && !ReadOnlyHex(HexTool(510,1),501,510),"04.range.intervening-reads");
        check(ExactIn([Echo("cell")],HexTool(510),out var matchHex) && matchHex=="cell" &&
            !ExactIn([Echo("cell"),Echo("cell")],HexTool(510),out _) &&
            !ExactIn([Echo("cell","y")],HexTool(510),out _) && !ExactIn([Echo("cells")],HexTool(510),out _) &&
            !ExactIn([Echo("past")],HexTool(510),out _),"04.range.retained-transcript");

        J Change(J from,Action<JsonNode> apply){
            var copy=JsonNode.Parse(from.GetRawText())!;apply(copy);return JsonSerializer.SerializeToElement(copy);
        }
        check(RosterEqual([2,0,1,3],[0,1,2,3]) && !RosterEqual([],[]) && !RosterEqual([0,1],[0]) &&
            !RosterEqual([0,1],[0,0]) && !RosterEqual([1,1],[1,1]),"01.active-roster");
        checks.Clear();int frame=first.P("Meta").I("SandboxFrame");
        CompareWire(first,1,0,frame);
        var observed=checks.Where(x=>x.Stage=="SeatToPrompt").ToArray();
        check(CorePromptFacts(observed,1,0,frame) && !CorePromptFacts(observed,1,1,frame) &&
            !CorePromptFacts(observed,1,0,frame+1),"02.opening-identity");
        check(!CorePromptFacts(observed.Where(c=>c.Key!="Faction"),1,0,frame) &&
            !CorePromptFacts(observed.Concat(observed),1,0,frame) && !CorePromptFacts([],1,0,frame),"02.incomplete-openings");
        var request=ReadRequested(Parse("""{"op":"add","cityId":"903","items":[{"item":"Science","x":9,"y":32},{"item":"Food","x":13,"y":29},{"item":"PublicOrder","x":17,"y":30}]}"""),false);
        const string text="ERROR [PlacementUnverified] cityId=903 add request 2/3 (1 confirmed) Food (13,29). Site unavailable. Attempted 1/3. Matched replies 1.\n"+
            "BatchBreakdown: [Applied]=[Science (9,32)] | [Auto-enqueued prerequisites]=[none] | "+
            "[Unsubmitted remaining]=[Food (13,29), PublicOrder (17,30)] | [Stop reason]=PlacementUnverified: Food (13,29) — Site unavailable.";
        bool Saw(string response)=>Breakdown(response,"PlacementUnverified",request,1);
        check(request.Length==3 && Saw(text) && !Saw(text+"\n"+text) && !Saw(text.Replace("1/3","1/2")) &&
            !Saw(text.Replace("replies 1","replies 2")) && !Saw(text.Replace("(9,32)","(10,32)")),"29.partial-prefix");
        check(!Saw(text.Replace(", PublicOrder (17,30)","")) && !Saw(text.Replace("Food","Science")) &&
            !Saw(text.Replace("PlacementUnverified","InvalidPosition")) && !Saw(text.Replace("1 confirmed","3 confirmed")) &&
            !Breakdown(text,"PlacementUnverified",request,2),"29.unsubmitted-suffix");
        check(ReadRequested(Parse("""{"op":"add","items":[{"item":"A","x":1}]}"""),false).Length==0 &&
            ReadRequested(Parse("""{"op":"add","items":[],"item":"B"}"""),false).Length==0 &&
            ReadRequested(Parse("""{"op":"add","techs":["T1","T2"]}"""),true).Length==2,"29.batch-plan-cardinality");
        var pre=JsonSerializer.SerializeToElement(new{Turn=93,Seat=2,SandboxFrame=209,ToolName="city_queue",BatchId="id_0",
            ActionId="id_1",ItemIndex=2,BatchTotal=3,ActionType="enqueue_construction",NativeOrder="OrderEnqueueConstructible",
            Seq=45,Stage="pre_action",Disposition="pre_action",Sha256=Digest("source")});
        var post=Change(pre,n=>{n["Seq"]=46;n["Stage"]="post_unsubmitted";n["Disposition"]="not_submitted";});
        bool Bound(J test)=>BoundStop(pre,test,93,2,"city_queue","id",1,3,209);
        check(Bound(post) && !Bound(Change(post,n=>n["ItemIndex"]=1)) && !Bound(Change(post,n=>n["SandboxFrame"]=210)) &&
            !Bound(Change(post,n=>n["Seat"]=1)) && !Bound(Change(post,n=>n["ActionId"]="id_2")),"29.bound-stop");
        check(!Bound(Change(post,n=>n["Sha256"]=Digest("wrong"))) && !Bound(Change(post,n=>n["BatchTotal"]=2)) &&
            !Bound(Change(post,n=>n["Stage"]="post_accept")) && !Bound(Change(post,n=>n["Seq"]=43)) &&
            !Bound(Change(post,n=>n["Disposition"]="confirmed")),"29.reject-orphan-views");
        var city=JsonSerializer.SerializeToElement(new{Round=-1,State="Siege"});
        var absent=JsonSerializer.SerializeToElement<object?>(null);
        check(NoRound(city,"Siege",absent)=="NativeSentinel" && NoRound(city,"Siege",default)==null &&
            NoRound(city,"Confirmation",absent)==null && NoRound(city,"Siege",JsonSerializer.SerializeToElement(0))==null,
            "12.siege-sentinel");
        check(NoRound(Change(city,n=>n["Round"]=0),"Siege",absent)==null && NoRound(Change(city,n=>n["Round"]="-1"),"Siege",absent)==null,
            "12.no-invented-round");
        var instant=new Observation(1,2,23,"AsOf",true,0,0,0,0);
        var next=instant with {Frame=25};
        check(VerifiedPair(instant,next) && !VerifiedPair(instant,instant) && !VerifiedPair(next,instant) &&
            !VerifiedPair(instant,next with {Turn=2}) && !VerifiedPair(instant,next with {Seat=1}),"21.bound-pair");
        check(!VerifiedPair(instant,next with {Missing=1}) && !VerifiedPair(instant,next with {ProjectionDifferences=1}) &&
            !VerifiedPair(instant with {SimulationDifferences=1},next) && !VerifiedPair(instant with {Clock="AfterCapture"},next) &&
            !VerifiedPair(null,next) && !VerifiedPair(instant,next with {SimulationAligned=false}),"21.require-both-witnesses");
        var offer=JsonSerializer.SerializeToElement(new{Category="Military",Status="Proposed",InitiatorEmpireIndex=0,SignerEmpireIndex=3,
            TurnProposed=93,Bribe=18.296m,BribeExact=18.296m});
        string review=TermReview(offer,true,3,0);
        check(review.Length==64 && TermReview(offer,true,0,3)=="" && TermReview(offer,false,3,0)=="" &&
            TermReview(offer,true,3,1)=="","25.partner-locked-review");
        check(review!=TermReview(Change(offer,n=>n["BribeExact"]=18.297m),true,3,0) &&
            review!=TermReview(Change(offer,n=>n["TurnProposed"]=94),true,3,0),"25.terms-not-reusable");
        check(SentProposal(offer,true,"Military",0,3,93) && !SentProposal(offer,true,"Military",3,0,93) &&
            !SentProposal(offer,true,"Military",0,3,92) && !SentProposal(offer,true,"Cultural",0,3,93) &&
            !SentProposal(offer,true,"Military",0,3,93,"Refused"),"25.proposed-not-accepted");
        var claim=JsonSerializer.SerializeToElement(new{InitiatorEmpireIndex=1,TargetEmpireIndex=2,Index=19,TurnCreated=67,
            Status="Valid",ConversionGainExact=0,ConversionGain=0,GrievanceType="UnprovokedAttack",GrievanceCount=1,
            TargetGainType="Money",TargetTerritoryIndex=-1,MoneyValue=3,MoneyValueExact=3,TargetGainParamName="",IncomingReference=Digest("a")});
        string Reviewed(params J[] all)=>ResponseReview(all,2,1,93,"StallForTime");
        check(Reviewed(claim).Length==64 && Reviewed(claim,claim)=="" && Reviewed()=="" &&
            Reviewed(Change(claim,n=>n["TargetEmpireIndex"]=0))=="" && Reviewed(Change(claim,n=>n["TurnCreated"]=94))=="",
            "25.bound-demands");
        check(Reviewed(claim)!=Reviewed(Change(claim,n=>n["GrievanceCount"]=2)) &&
            Reviewed(claim)!=Reviewed(Change(claim,n=>n["MoneyValueExact"]=4)) &&
            Reviewed(claim)!=Reviewed(Change(claim,n=>n["IncomingReference"]=Digest("b"))),"25.identity-price-count");
        var witness=new PendingFight(93,0,9,54,"2768",2,Guid.NewGuid().ToString("N"));
        var combat=new OwnFight(93,0,60,"5225","2768",2,witness.Receipt,"Confirmation",true);
        check(LaterFight(witness,combat) && !LaterFight(witness,combat with{Frame=54}) && !LaterFight(witness,combat with{Turn=92}) &&
            !LaterFight(witness,combat with{Seat=2}) && !LaterFight(witness,combat with{Peer=1}),"12.delayed-engagement");
        check(!LaterFight(witness,combat with{Receipt=Guid.NewGuid().ToString("N")}) && !LaterFight(witness,combat with{Bound=false}) &&
            !LaterFight(witness,combat with{Army="2707"}) && !LaterFight(witness with{Receipt=""},combat with{Receipt=""}),"12.no-ticket-no-battle");
        string combatBanner="- **[LIVE SIMULTANEOUS-TURN ACTIVE BATTLE ALERT]**: **[HARD LOCK | Active Battle]** `battleId=\"5225\"` @ (25,11) (State=`Confirmation`, Attacker=E0 (You) vs Defender=E2 (Aztecs))";
        string line="  - Telemetry: `battleId=\"5225\"` @ (25,11) | State=`Confirmation`, Attacker=E0 (You) vs Defender=E2 (Aztecs), EngagedArmies=[Atk: Army 2768(Str=120)]";
        string force="- **Own Army `armyId=2768`** @ (25,11) Terr#4";
        var nativeAlert=JsonSerializer.SerializeToElement(new{Seat=0,Frame=59,
            Battles=new[]{new{Id=5225,Role="Attacker",State="Confirmation"}},Armies=new[]{new{Id=2768,Column=25,Row=11}}});
        var detected=ConfirmAlert([combatBanner,line,force],"2768",93,0,10,58,nativeAlert);
        check(detected!=null && ConfirmAlert([combatBanner,line,force],"army:2768",93,0,10,58,nativeAlert)==detected &&
            new[]{"army:2769","army:02768","army:2768:1","actions:army:2768","army:0"}.All(key=>
                ConfirmAlert([combatBanner,line,force],key,93,0,10,58,nativeAlert)==null),"R289.selected-alert");
        check(detected!=null && SameAlert(witness,combat,detected) && !SameAlert(witness,combat,detected with{Seat=1}) &&
            !SameAlert(witness,combat,detected with{Army="1"}) && !SameAlert(witness,combat,detected with{Frame=61}) &&
            !SameAlert(witness,combat,detected with{Frame=54}) && !SameAlert(witness,combat,detected with{Battle="12"}),"12.earlier-combatBanner");
        check(ConfirmAlert([combatBanner,line,line,force],"2768",93,0,10,58,nativeAlert)==null &&
            ConfirmAlert([combatBanner,combatBanner,line,force],"2768",93,0,10,58,nativeAlert)==null &&
            ConfirmAlert([combatBanner,line,force,force],"2768",93,0,10,58,nativeAlert)==null,"12.no-duplicate-combatBanner");
        check(ConfirmAlert([combatBanner,line,force],"2768",93,0,10,57,nativeAlert)==null &&
            ConfirmAlert([combatBanner,line,force],"2768",93,1,10,58,nativeAlert)==null &&
            ConfirmAlert([combatBanner,line,force],"2768",93,0,10,58,Change(nativeAlert,n=>n["Battles"]![0]!["State"]="Siege"))==null &&
            ConfirmAlert([combatBanner,line,force],"2768",93,0,10,58,Change(nativeAlert,n=>n["Armies"]![0]!["Column"]=24))==null,"12.bound-simulation");
        check(ConfirmAlert([combatBanner,line.Replace("2768","2769"),force],"2768",93,0,10,58,nativeAlert)==null &&
            ConfirmAlert([combatBanner.Replace("E2","E3"),line,force],"2768",93,0,10,58,nativeAlert)==null &&
            ConfirmAlert([combatBanner,line,force.Replace("25,11","25,12")],"2768",93,0,10,58,nativeAlert)==null,"12.army-combatBanner-tamper");
        var directed=JsonSerializer.SerializeToElement(new{Viewer=2,Peer=1});
        var publicRow=JsonSerializer.SerializeToElement(new{OtherEmpireIndex=1,IsFullyKnown=true,
            Conflict=new{ViewerEmpireIndex=2,PartnerEmpireIndex=1}});
        check(SameContact(directed,publicRow,2,1) && !SameContact(directed,publicRow,1,2) &&
            !SameContact(directed,Change(publicRow,n=>n["IsFullyKnown"]=false),2,1) &&
            !SameContact(directed,Change(publicRow,n=>n["Conflict"]!["ViewerEmpireIndex"]=0),2,1),"21.known-contacts");
        var treaty=JsonSerializer.SerializeToElement(new{Category="EndWar",Status="Proposed",Turn=93,Initiator=0,Signer=2});
        var shown=JsonSerializer.SerializeToElement(new{Category="EndWar",Status="Proposed",TurnProposed=93,
            InitiatorEmpireIndex=0,SignerEmpireIndex=2});
        check(ActiveTerms(treaty,shown,0,2,93) && !ActiveTerms(treaty,shown,0,3,93) &&
            !ActiveTerms(treaty,Change(shown,n=>n["Status"]="Refused"),0,2,93) && !ActiveTerms(treaty,shown,0,2,92) &&
            !ActiveTerms(Change(treaty,n=>n["Initiator"]=2),shown,0,2,93),"21.terms-and-signer");
        var narrative=JsonSerializer.SerializeToElement(new{NarrativeListComplete=true,HasPendingNarrativeChoice=true,
            PendingNarrativeEvents=new[]{new{EventGuid=5224,TriggerTurn=93,ViewerEmpireIndex=1,ObservedAtTurn=93,
                ObservedLoadId="own",Choices=new[]{new{ChoiceIndex=1,IsAvailable=true,FailureFlags="None"}}}}});
        bool Offered(J j)=>ActiveEvent(j,93,1,"own","5224",1);
        check(Offered(narrative) && !Offered(Change(narrative,n=>n["NarrativeListComplete"]=false)) &&
            !Offered(Change(narrative,n=>n["PendingNarrativeEvents"]![0]!["Choices"]![0]!["FailureFlags"]="Blocked")) &&
            !Offered(Change(narrative,n=>n["PendingNarrativeEvents"]![0]!["ObservedLoadId"]="other")) &&
            !ActiveEvent(narrative,93,1,"own","5224",0),"05.chosen-option");
        var econ=JsonSerializer.SerializeToElement(new{DetailSchema=3,EconomicReadback=1});
        check(EconomyVersion(econ)==1 && EconomyVersion(Change(econ,n=>n.AsObject().Remove("EconomicReadback")))==0 &&
            EconomyVersion(Change(econ,n=>n["EconomicReadback"]=false))==-1 &&
            EconomyVersion(Change(econ,n=>n["DetailSchema"]=2))==-1,"21.economy-version");
        var rawMoney=JsonSerializer.SerializeToElement(5201);
        check(NativeDecimal(rawMoney,1000)==5.201m && NativeDecimal(rawMoney,0)==null &&
            NativeDecimal(JsonSerializer.SerializeToElement(int.MaxValue),1000)==null &&
            NativeDecimal(JsonSerializer.SerializeToElement("5201"),1000)==null,"21.economy-fixed-point");
        var tile=JsonSerializer.SerializeToElement(new{Placed=true,Column=1,Row=2});
        var entry=JsonSerializer.SerializeToElement(new{TargetColumn=1,TargetRow=2,TargetTileIndex=9});
        check(ExactQueueSite(tile,entry,4,4) && !ExactQueueSite(Change(tile,n=>n["Row"]=3),entry,4,4) &&
            !ExactQueueSite(tile,Change(entry,n=>n["TargetTileIndex"]=8),4,4) &&
            !ExactQueueSite(tile,entry,4,2),"21.building-coordinate");
        var none=JsonSerializer.SerializeToElement(new{Placed=false,Column=-1,Row=-1});
        var emptyQueueTile=JsonSerializer.SerializeToElement(new{TargetColumn=-1,TargetRow=-1,TargetTileIndex=-1});
        check(ExactQueueSite(none,emptyQueueTile,4,4) && !ExactQueueSite(none,Change(emptyQueueTile,n=>n.AsObject().Remove("TargetRow")),4,4) &&
            !ExactQueueSite(Change(none,n=>n["Column"]=null),emptyQueueTile,4,4) && !ExactQueueSite(tile,emptyQueueTile,4,4),
            "21.building-sentinel");
        var measured=JsonSerializer.SerializeToElement(new{Seat=2,Frame=18,EconomicReadback=1,
            Balances=new{Money=12550,Influence=12069,EconomyRate=-50,InfluenceRate=200,ResearchRate=5000,FameScore=1000},
            Settlements=Array.Empty<object>()});
        var capture=JsonSerializer.SerializeToElement(new{Meta=new{EmpireIndex=2,Turn=3,SandboxFrame=17,OwnFameExact=1},
            Economy=new{MoneyStockExact=12.55m,InfluenceStockExact=12.069m,MoneyNetExact=-0.05m,
                InfluenceNetExact=0.2m,ResearchNetExact=5m},Settlements=Array.Empty<object>()});
        bool CompareMoney(J actor,J dto){
            checks.Clear();EconomicReadback(dto,actor,3,2,17,1000,true);
            return checks.Count==7 && checks.All(x=>x.Status=="Match");
        }
        check(CompareMoney(measured,capture) && !CompareMoney(Change(measured,n=>n["Frame"]=17),capture) &&
            !CompareMoney(Change(measured,n=>n["Seat"]=1),capture) &&
            !CompareMoney(measured,Change(capture,n=>n["Meta"]!["Turn"]=4)) &&
            !CompareMoney(measured,Change(capture,n=>n["Economy"]!["MoneyNetExact"]=0.05m)),"21.bound-economy");
        checks.Clear();
        string priorPanel="[Player view T93 E2 F246]\nNo current unit input for this seat. Wait for your own phase before using :unit or tactical orders.\n"+
            "No `battle_command` available (ManualBattleExperiment).\nYou can end this side's round directly with...";
        var stampPanel=JsonSerializer.SerializeToElement(new{Schema=1,InputFrame=246,ReturnedFrame=246,InputObservation=2031,
            ReturnedObservation=2031,BodyChars=priorPanel.Length,BodySha256=Digest(priorPanel)});
        string retired="[Superseded T93 E2 F246. Historical observation only. Use the current controls at F303, or refresh before acting.]\n"+
            "[Previous phase]\nPrevious battle command status (ManualBattleExperiment).\nPrevious round control was..."+
            "\n\n[T93 E2 turn response 43/80] 38 response(s) left including this one. Tactical instructions from frames before T93 E2 F303 have expired. Check current controls before acting.";
        bool VerifiedHistory(J stamp,string hint)=>HistoricalPanel(stamp,hint,93,2,43,303,out var back) && back==priorPanel;
        string detached=retired.Split("\n\n[T93")[0];
        string ackPeer="acknowledged";
        var peer=JsonSerializer.SerializeToElement(new{Schema=1,ReturnedFrame=303,ReturnedObservation=2032,
            BodyChars=ackPeer.Length,BodySha256=Digest(ackPeer)});
        string footer=ackPeer+"\n\n[T93 E2 reply response 2/12] 11 response(s) left including this one."+
            " Your observed decisions at frame 303: ActiveBattle 5064.\nManual input for E2 at T93 F303. "+
            "Instant resolution and AI delegation are disabled.\nbattleId=5064, phase=ContenderRound. "+
            "Inspect view_panel(tab=\"military\",targetId=\"battle:5064\"). Use end_round to finish this phase.";
        bool Clock(string text)=>SharedHistoryClock(peer,text,93,2,2,303,"WakeUp");
        var stale=JsonSerializer.SerializeToElement(new{Schema=1,InputFrame=246,ReturnedFrame=246,InputObservation=2031,ReturnedObservation=2031,
            BodyChars=ackPeer.Length,BodySha256=Digest(ackPeer)});
        string alert="\n[PassiveBattleWaitEnded: skipped 147 unchanged poll(s) without spending PlayerRoundsPerTurn; visible state changed or control returned.]";
        string afterPoll=footer.Replace("reply response","turn response").Replace(ackPeer,ackPeer+alert)
            .Replace(" Your observed decisions"," Tactical instructions from frames before T93 E2 F303 have expired. Check current controls before acting. Your observed decisions");
        bool Past(string text)=>SharedHistoryClock(stale,text,93,2,2,303,"Interactive",true);
        string frozen=detached+ReportMenu+afterPoll[ackPeer.Length..];
        bool FinalPanel(string wire,bool added=true)=>RestoreAfterWait(stampPanel,wire,93,2,2,303,added,out var rebuilt) && rebuilt==priorPanel;
        check(FinalPanel(frozen) && FinalPanel(frozen.Replace(ReportMenu,""),false) &&
            !FinalPanel(frozen,false) && !FinalPanel(frozen.Replace("acknowledge_report","unrelated")),"13.final-after-wait");
        check(!FinalPanel(frozen.Replace("[Previous phase]","injected")) && !FinalPanel(frozen+alert) &&
            !FinalPanel(frozen.Replace("147","0")) && !FinalPanel(frozen.Replace("F303","F304")) &&
            !FinalPanel(frozen.Replace(ReportMenu,ReportMenu+ReportMenu)),"13.final-after-wait-injection");
        check(Past(afterPoll) && !Past(afterPoll.Replace(alert,"")) && !Past(afterPoll.Replace("147","0")) &&
            !Past(afterPoll.Replace("F303","F304")),"13.wait-clock-anchored");
        check(!SharedHistoryClock(stale,afterPoll,93,2,2,303,"Interactive") && !Past(afterPoll+alert) &&
            !SharedHistoryClock(stale,afterPoll,93,2,2,246,"Interactive",true),"13.wait-cannot-certify-itself");
        check(!VerifiedHistory(stampPanel,detached) && ReverseOldPanel(stampPanel,detached,93,2,43,303,out var exact) &&
            exact==priorPanel && !ReverseOldPanel(stampPanel,detached+" ",93,2,43,303,out _),"13.earlier-panel-must-have-peer");
        check(Clock(footer) && !Clock(footer.Replace("11 response","10 response")) &&
            !SharedHistoryClock(peer,footer,93,2,2,303,"Interactive"),"13.shared-response-tick");
        check(!Clock(footer.Replace("T93 F303","T93 F302")) && !Clock(footer.Replace("E2","E3")) &&
            !Clock(footer.Replace("battleId=5064","battleId=5065")),"13.same-battle-and-viewer");
        check(!Clock("x"+footer) && !Clock(footer+"extra") && !Clock(footer+footer) &&
            !Clock(footer.Replace("reply response 2/12","reply response 2]")),"13.shared-response-ambiguous");
        string withHint=retired+"\nAt T93 E2 F303, no tactical input is due from you. Continue other actions if needed. "+
            "If finished, use end_turn(summary=\"...\") last with your own nonempty summary. This records your intent. "+
            "The game can ask you for further decisions this turn.";
        check(HistoricalPanel(stampPanel,withHint,93,2,43,303,out _,true) && !VerifiedHistory(stampPanel,withHint) &&
            !HistoricalPanel(stampPanel,withHint.Replace("If finished","Automatically"),93,2,43,303,out _,true),"13.end-intent-menu");
        check(VerifiedHistory(stampPanel,retired) && VerifiedBody(stampPanel,retired)==null &&
            !VerifiedHistory(stampPanel,retired.Replace("ManualBattleExperiment","Other")) &&
            !VerifiedHistory(stampPanel,retired+" OK"),"13.history-not-current");
        check(!VerifiedHistory(stampPanel,retired.Replace("F303","F304")) &&
            !VerifiedHistory(stampPanel,retired.Replace("E2","E1")) &&
            !VerifiedHistory(stampPanel,retired.Replace("43/80","42/80")) &&
            !VerifiedHistory(Change(stampPanel,n=>n["ReturnedObservation"]=2030),retired),"13.history-scope");
        J Specialist(int sci,int food)=>JsonSerializer.SerializeToElement(new{SettlementGuid=949,Status="City",
            UiInputs=new{AssignedPopulation=11},LiveMeasures=new{ExactYields=new{Population=11},UnemployedPopulation=0},
            Workplaces=new[]{new{WorkplaceType="Science",AssignedPopulation=sci,MaxSlots=13},new{WorkplaceType="Food",AssignedPopulation=food,MaxSlots=6}}});
        var assigned=Specialist(9,2);var reassigned=Specialist(5,6);
        bool Moved(J j)=>TransferCount(assigned,j,"Science","Food",4);
        check(Moved(reassigned) && !Moved(Specialist(6,5)) && !Moved(Specialist(5,5)) &&
            !TransferCount(assigned,reassigned,"Food","Science",4),"29.worker-transfer");
        check(!Moved(Change(reassigned,n=>n["SettlementGuid"]=950)) &&
            !Moved(Change(reassigned,n=>n["Workplaces"]![0]!["WorkplaceType"]="Food")) &&
            !Moved(Change(reassigned,n=>n["Workplaces"]![1]!["MaxSlots"]=5)) &&
            !Moved(Change(reassigned,n=>n["UiInputs"]!["AssignedPopulation"]=8)),"29.worker-id-capacity");
        check(DisplayPrecision(5.61m,5.6m)=="RoundedToTenth" && DisplayPrecision(5.61m,5.61m)==null &&
            DisplayPrecision(null,0m)==null && DisplayPrecision(5.61m,5.59m)==null,"29.worker-precision");
        var shAction=JsonSerializer.SerializeToElement(new{op="shared",item="part",cityId="949"});
        var shCommand=JsonSerializer.SerializeToElement(new{settlementGuid="949",constructibleName="part"});
        check(SharedIntent(shAction,shCommand) && !SharedIntent(Change(shAction,n=>n["x"]=5),shCommand) &&
            !SharedIntent(Change(shAction,n=>n["item"]="other"),shCommand) &&
            !SharedIntent(shAction,Change(shCommand,n=>n["tileIndex"]="-1")) &&
            !SharedIntent(shAction,Change(shCommand,n=>n["settlementGuid"]="100")),"29.shared-intent");
        var project=JsonSerializer.SerializeToElement(new{EmpireIndex=1,DefinitionName="project",TileIndex=1634,
            ParticipationDefinitionName="part",ProjectReference=new string('A',64),ParticipantsObserved=true,
            ParticipatingSettlementGuids=new[]{925},Status="InConstruction",CostExact=700,InvestedExact=15,
            VisibleSiteOnly=false,IsAllocated=true});
        var joined=Change(project,n=>n["ParticipatingSettlementGuids"]!.AsArray().Add(949));
        bool Joined(J u)=>SharedChange(project,u,"949","part",1);
        check(Joined(joined) && !Joined(project) && !Joined(Change(joined,n=>n["ParticipantsObserved"]=false)) &&
            !Joined(Change(joined,n=>n["VisibleSiteOnly"]=true)) && !Joined(Change(joined,n=>n["EmpireIndex"]=0)),
            "29.shared-viewer");
        check(!Joined(Change(joined,n=>n["ProjectReference"]=new string('B',64))) &&
            !Joined(Change(joined,n=>n["TileIndex"]=1633)) && !Joined(Change(joined,n=>n["IsAllocated"]=false)) &&
            !Joined(Change(joined,n=>n["DefinitionName"]="other")),"29.shared-project-id");
        check(!Joined(Change(joined,n=>n["ParticipatingSettlementGuids"]!.AsArray().RemoveAt(0))) &&
            !Joined(Change(joined,n=>n["ParticipatingSettlementGuids"]!.AsArray().Add(949))) &&
            !Joined(Change(joined,n=>n["ParticipatingSettlementGuids"]![1]=948)),"29.shared-participants");
        var sharedHead=JsonSerializer.SerializeToElement(new{Category="EmpireWideConstructionParticipation",QueueIndex=0,
            DefinitionName="part",ConstructionId=671,TargetColumn=-1,TargetRow=-1,TargetTileIndex=-1,
            ProductionCostExact=700,InvestedProductionExact=15});
        check(FitsShared(sharedHead,joined) && !FitsShared(Change(sharedHead,n=>n["QueueIndex"]=1),joined) &&
            !FitsShared(Change(sharedHead,n=>n["TargetColumn"]=0),joined) &&
            !FitsShared(Change(sharedHead,n=>n.AsObject().Remove("TargetRow")),joined) &&
            !FitsShared(sharedHead,Change(joined,n=>n["CostExact"]=701)) &&
            !FitsShared(sharedHead,Change(joined,n=>n["InvestedExact"]=16)),"29.shared-head");
        var noPath=JsonSerializer.SerializeToElement(new{ActionType="goto_and_join_battle",Outcome="Rejected",Succeeded=false,
            IsTimeout=false,OrderType="",OrderResponse="PlayerPathUnavailable",Message=MissingRoute,
            PathResultStatus=(string?)null,PostOrderResponse=(string?)null,PostOrderResponseValue=(byte?)null,
            ValidationFrame=(int?)null,ValidationStatus=(string?)null,ValidationReadings=(string?)null,
            EngineFailureFlags=(string?)null,FailureCode=(string?)null});
        var withheldMove=Change(noPath,n=>{n["ActionType"]="move_army";n["ReceiptId"]="scope";n["ActionId"]="move";});
        var declined=Change(withheldMove,n=>n["OutcomeKind"]=0);
        check(MoveEvidence(withheldMove,declined) && !MoveEvidence(noPath,declined) &&
            !MoveEvidence(withheldMove,Change(declined,n=>n["ActionId"]="elsewhere")),"04.no-post-move");
        check(!MoveEvidence(withheldMove,Change(declined,n=>n["IsTimeout"]=true)) &&
            !MoveEvidence(withheldMove,Change(declined,n=>n["PathResultStatus"]="Fail")) &&
            !MoveEvidence(withheldMove,Change(declined,n=>n["OrderType"]="OrderGoTo")),"04.unknown-path-state");
        check(!MoveEvidence(Change(withheldMove,n=>n["PostOrderResponseValue"]=1),declined) &&
            !MoveEvidence(withheldMove,Change(declined,n=>n.AsObject().Remove("ValidationReadings"))) &&
            !MoveEvidence(withheldMove,Change(declined,n=>n["Message"]="uncertain")),"04.incomplete-move");
        check(IsUnconfirmedRoute(noPath) && !Dispatched(noPath) && !IsPathStop(noPath) &&
            !IsUnconfirmedRoute(Change(noPath,n=>n["OrderType"]="OrderGoToAndJoinBattle")) &&
            !IsUnconfirmedRoute(Change(noPath,n=>n["IsTimeout"]=true)),"12.path-undisclosed");
        check(!IsUnconfirmedRoute(Change(noPath,n=>n["PostOrderResponseValue"]=1)) &&
            !IsUnconfirmedRoute(Change(noPath,n=>n["PathResultStatus"]="Fail")) &&
            !IsUnconfirmedRoute(Change(noPath,n=>n.AsObject().Remove("PathResultStatus"))) &&
            !IsUnconfirmedRoute(Change(noPath,n=>n["ValidationReadings"]=new JsonArray())),"12.path-unknown-evidence");
        string note="ERROR [PlayerPathUnavailable] "+MissingRoute+" You selected maxTurns=1 for move_reinforce. "+
            "No route status was disclosed. No battle order was posted. Please check range:2380:1 before retrying move_reinforce, "+
            "and use army_upkeep(op=\"reinforce\") only if DirectJoin=true. No automatic retry.";
        check(UnconfirmedRouteBody(note,"2380",1) && !UnconfirmedRouteBody(note,"2381",1) && !UnconfirmedRouteBody(note,"2380",2) &&
            !UnconfirmedRouteBody(note+" Status=Fail","2380",1) && !UnconfirmedRouteBody(note.Replace("No order sent.",""),"2380",1),
            "12.path-unknown-feedback");
        var path=JsonSerializer.SerializeToElement(new{Outcome="Rejected",Succeeded=false,IsTimeout=false,OrderType="",OrderResponse="PlayerPathUnavailable",
            PathResultStatus="Fail",PostOrderResponse=(string?)null,PostOrderResponseValue=(int?)null,Message="No order sent."});
        check(IsPathStop(path) && !Dispatched(path) && !IsPathStop(Change(path,n=>n["PostOrderResponseValue"]=2)) &&
            !IsPathStop(Change(path,n=>n["Message"]="Unknown")) && !IsPathStop(Change(path,n=>n["IsTimeout"]=true)),"12.unsent-path");
        string notice="Battle 55 closed | Defeat (Retreat), rounds=0, siege=False, own side losses=0/1, first observed T93. "+
            "Source is your battle result notification. No active command. [Source=LiveAftermathNotification; PinPending=True]";
        var receipt=JsonSerializer.SerializeToElement(new{ClosedBattle=new{Viewer=2,Turn=93,Frame=140,Id=55,Result="Defeat",Resolution="Retreat",
            Rounds=0,Siege=false,SideLosses=0,SideUnits=1,FirstSeen=93,Reinforcement=false}});
        bool Card(J evidence,string line,J active){
            checks.Clear();CheckNotification(evidence,[line],"55",93,2,22,140,active);
            return checks.Count>=8 && checks.All(c=>c.Status=="Match");
        }
        var empty=JsonSerializer.SerializeToElement(Array.Empty<int>());
        check(Card(receipt,notice,empty) && !Card(receipt,notice.Replace("Retreat","Other"),empty) &&
            !Card(receipt,notice.Replace("0/1","1/1"),empty),"12.notification-facts");
        check(!Card(receipt,notice,JsonSerializer.SerializeToElement(new[]{new{Id=55}})) &&
            !Card(Change(receipt,n=>n["ClosedBattle"]!["Viewer"]=1),notice,empty) &&
            !Card(Change(receipt,n=>n["ClosedBattle"]!["Frame"]=139),notice,empty),"12.notification-scope");
        checks.Clear();
    }
}
