using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Entirely synthetic. Re-sign changed requests to exercise the semantic
    // checks beyond the byte boundary. No filesystem, game or provider.
    static void GiftOpeningControls(Action<bool,string> verify,Func<J,Action<JsonNode>,J> edit)
    {
        const string receipt="aaaaaaaa22224333b444555555555555",action="gift-control",type="configure_gift";
        const string prefix="Decision text only. \u2606\r\nSynthetic heading.";
        const string history="\n[Past incoming gift T6 E1 F15] You accepted a gift from E2. Your Money rose by 12.5 then. Check current funds before spending.\n";
        const string reply="SUCCESS: Accepted gift from E2. Received 12.5 Money, 0 Influence and 0 assets.";
        const string arguments="{\"action\":\"AcceptGift\",\"empireId\":2}";
        const string reviewInput="1|2|Proposed|5|12.5|0|41480000|00000000|";
        string seed=new('B',64);
        var review=Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(seed),Encoding.UTF8.GetBytes(reviewInput)));
        J Item(object v)=>JsonSerializer.SerializeToElement(v);
        string At(int i)=>DateTimeOffset.UnixEpoch.AddHours(2).AddSeconds(i).ToString("O");
        var gift=Item(new{InitiatorEmpireIndex=2,OtherEmpireIndex=1,IsInitiator=false,Status="Proposed",
            ProposedAtTurn=5,Review=seed,MoneyExact=12.500m,InfluenceExact=0m,
            MoneyCurrent=12.5f,InfluenceCurrent=0f,AvailableEntities=Array.Empty<object>()});
        J Page(int f,int obs,decimal cash)=>Item(new{
            Meta=new{GameId="case",LoadId="load",Turn=f==30?7:6,EmpireIndex=1,EmpireGuid=505,IsAlive=true,IsReady=false,
                SandboxFrame=f,SeatObservationSequence=obs,CapturedAtUtc=At(f),NumberOfMajorEmpires=4,
                WorldWidth=8,WorldHeight=7,WorldWrap=true,BridgeVersion="0.6.20",KnownFameStandings=new[]{
                    new{EmpireIndex=1,IsSelf=true,IsAlive=true},new{EmpireIndex=2,IsSelf=false,IsAlive=true}}},
            Map=new{HexTilesIncluded=true},UnavailableSections=Array.Empty<string>(),
            Diplomacy=new{GrievanceViewerEmpireIndex=1,MajorRelations=new[]{new{OtherEmpireIndex=2,
                IsFullyKnown=true,OtherIsAlive=true,DiplomaticState="Peace",
                AvailableActions=new[]{new{Action="AcceptGift",IsAvailable=true,CanAfford=true,FailureFlags="None"}},
                Conflict=new{ViewerEmpireIndex=1,PartnerEmpireIndex=2,
                    RelationState="Peace",EffectiveState="Peace"}}},PendingGifts=f is 8 or 12?new[]{gift}:Array.Empty<J>()},
            Economy=new{FixedPointScale=1000,MoneyStock=(float)cash,MoneyStockRaw=(int)(1000*cash),MoneyStockExact=cash,
                InfluenceStock=14f,InfluenceStockRaw=14000,InfluenceStockExact=14m}});
        var manifest=Item(new{Status="Completed",GameId="case",LastLoadId="load",RedactedConfig=new{
            RequireManualBattles=true,ContextBudget=new{EqualBudgetResearchMode=true},
            PlayerRoundsPerTurn=80,TacticalWakeUpRounds=12,DefaultModelProfile=new{
                ProviderName="XS",Model=RelayModel,Stream=false,ParallelToolCalls=true,RequireServedModelMatch=true}}});
        var offer=Item(new{Turn=6,EmpireIndex=1,Round=1,SubPhaseIndex=2,SubPhase=21,PhaseKind="WakeUp",
            ReceiptId=receipt,ToolCallId=action,ActionId=action,ActionType=type,OrderType="OrderDiplomaticAction",
            Parameters=new{op="accept",otherEmpireIndex="2",review},TimestampUtc=At(16),
            Succeeded=true,IsTimeout=false,OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,
            FailureCode=(string?)null,EngineFailureFlags=Array.Empty<string>(),Outcome="Applied",VerificationMessage=reply[9..]});
        var select=new{UnavailableSections=Array.Empty<string>(),Selections=new object?[]{null}};

        void Case(string mode,string expected="Denied",string oldBody="Unverified")
        {
            var a=Page(12,9,21m);var b=Page(15,10,33.5m);var opening=Page(30,19,99m);
            var earlierRead=Page(8,6,31m);
            var order=offer;
            string arg=mode=="wrong-action"?arguments.Replace("AcceptGift","RefuseGift"):arguments;
            string signed=mode=="unknown-tail"?reply+"\n- Synthetic advisory.":reply;
            var tool=Item(new{ToolName="diplomacy",ProviderCallSequence=2,Turn=6,EmpireIndex=1,Round=1,
                ToolCallId=action,TargetKey="2",ReceiptId=receipt,ArgumentsJson=arg,StateDiffSummary=reply,OrderRows=1,VerifiedActions=1,
                PendingVerification=false,DegradedSoftGatePass=false,IsEndTurnGate=false,Succeeded=true,TimestampUtc=At(17),
                Observation=new{Turn=6,EmpireIndex=1,GameId="case",LoadId="load",InputFrame=12,ReturnedFrame=15,
                    ActionIds=new[]{action},Input=select,Returned=select},
                Delivery=new{Schema=1,InputFrame=12,InputObservation=9,InputCapturedAtUtc=At(12),ReturnedFrame=15,
                    ReturnedObservation=10,ReturnedCapturedAtUtc=At(15),BodyChars=signed.Length,BodySha256=Digest(signed)}});
            JsonNode Pending(JsonNode j)=>j["Diplomacy"]!["PendingGifts"]![0]!;
            switch(mode){
                case "debt":a=Page(12,9,-25m);b=Page(15,10,-12.5m);break;
                case "sentinel":a=edit(a,j=>j["Economy"]!["MoneyStockRaw"]=int.MinValue);break;
                case "credit-crosses-zero":a=Page(12,9,-5m);b=Page(15,10,7.5m);break;
                case "no-button":a=edit(a,j=>j["Diplomacy"]!["MajorRelations"]![0]!["AvailableActions"]=new JsonArray());break;
                case "duplicate-button":a=edit(a,j=>{
                    var menu=j["Diplomacy"]!["MajorRelations"]![0]!["AvailableActions"]!.AsArray();
                    menu.Add(JsonNode.Parse(menu[0]!.ToJsonString()));
                });break;
                case "disabled":a=edit(a,j=>j["Diplomacy"]!["MajorRelations"]![0]!["AvailableActions"]![0]!["IsAvailable"]=false);break;
                case "decision-seed":earlierRead=edit(earlierRead,j=>Pending(j)["Review"]=new string('F',64));break;
                case "decision-button":earlierRead=edit(earlierRead,j=>j["Diplomacy"]!["MajorRelations"]![0]!["AvailableActions"]![0]!["CanAfford"]=false);break;
                case "decision-amount":earlierRead=edit(earlierRead,j=>{Pending(j)["MoneyExact"]=12;Pending(j)["MoneyCurrent"]=12;});break;
                case "moved-funds":b=Page(15,10,33.501m);break;
                case "short-credit":b=Page(15,10,33.499m);break;
                case "float":b=edit(b,j=>j["Economy"]!["MoneyStock"]=33);break;
                case "raw":a=edit(a,j=>j["Economy"]!["MoneyStockRaw"]=21001);break;
                case "influence":b=edit(b,j=>{var k=j["Economy"]!;k["InfluenceStockRaw"]=13000;k["InfluenceStockExact"]=13;k["InfluenceStock"]=13;});break;
                case "offer-remains":b=edit(b,j=>j["Diplomacy"]!["PendingGifts"]!.AsArray().Add(JsonNode.Parse(gift.GetRawText())));break;
                case "repeat":a=edit(a,j=>j["Diplomacy"]!["PendingGifts"]!.AsArray().Add(JsonNode.Parse(gift.GetRawText())));break;
                case "wrong-sender":a=edit(a,j=>Pending(j)["InitiatorEmpireIndex"]=0);break;
                case "outgoing":a=edit(a,j=>Pending(j)["IsInitiator"]=true);break;
                case "future":a=edit(a,j=>Pending(j)["ProposedAtTurn"]=7);break;
                case "asset":a=edit(a,j=>Pending(j)["AvailableEntities"]!.AsArray().Add(new JsonObject()));break;
                case "wrong-seed":a=edit(a,j=>Pending(j)["Review"]=new string('D',64));break;
                case "offer-float":a=edit(a,j=>Pending(j)["MoneyCurrent"]=12);break;
                case "offer-index":a=edit(a,j=>Pending(j)["GiftPropositionIndex"]=1);break;
                case "eliminated":b=edit(b,j=>j["Diplomacy"]!["MajorRelations"]![0]!["OtherIsAlive"]=false);break;
                case "partial":b=edit(b,j=>j["Diplomacy"]!["MajorRelations"]![0]!["IsFullyKnown"]=false);break;
                case "other-party":b=edit(b,j=>j["Diplomacy"]!["MajorRelations"]![0]!["Conflict"]!["PartnerEmpireIndex"]=3);break;
                case "foreign-owner":b=edit(b,j=>j["Meta"]!["EmpireGuid"]=999);break;
                case "other-load":opening=edit(opening,j=>j["Meta"]!["LoadId"]="different");break;
                case "other-game":b=edit(b,j=>j["Meta"]!["GameId"]="different");break;
                case "incomplete":opening=edit(opening,j=>j["UnavailableSections"]!.AsArray().Add("Economy"));break;
                case "ready":opening=edit(opening,j=>j["Meta"]!["IsReady"]=true);break;
                case "world":opening=edit(opening,j=>j["Meta"]!["WorldWrap"]=false);break;
                case "review":order=edit(order,j=>j["Parameters"]!["review"]=seed);break;
                case "invalid":order=edit(order,j=>j["PostOrderResponseValue"]=2);break;
                case "pending":order=edit(order,j=>j["Outcome"]="PendingOrUnverified");break;
                case "before-capture":order=edit(order,j=>j["TimestampUtc"]=At(14));break;
                case "tool-after-opening":tool=edit(tool,j=>j["TimestampUtc"]=At(30));break;
                case "target":tool=edit(tool,j=>j["TargetKey"]="3");break;
                case "selection":tool=edit(tool,j=>j["Observation"]!["Input"]!["Selections"]![0]=new JsonObject());break;
                case "observation":tool=edit(tool,j=>j["Delivery"]!["ReturnedObservation"]=11);break;
                case "body-hash":tool=edit(tool,j=>j["Delivery"]!["BodySha256"]=Digest("changed"));break;
                case "lower-body":tool=edit(tool,j=>j["Delivery"]!["BodySha256"]=Digest(signed).ToLowerInvariant());break;
                case "short-body":tool=edit(tool,j=>j["Delivery"]!["BodyChars"]=reply.Length-1);break;
                case "missing-summary":tool=edit(tool,j=>j.AsObject().Remove("StateDiffSummary"));break;
                case "other-body":tool=edit(tool,j=>j["StateDiffSummary"]=reply+"!");break;
            }
            var report=edit(order,j=>{
                j["Request"]=JsonNode.Parse(Item(new{ExpectedTurn=6,Commands=new[]{order}}).GetRawText());
                j["Response"]=JsonNode.Parse(Item(new{Turn=6,EmpireIndex=1,TotalCommands=1,FailedCount=0,SucceededCount=1,
                    Results=new[]{edit(order,x=>x["OutcomeKind"]=1)}}).GetRawText());
            });
            if(mode=="receipt")report=edit(report,j=>j["Response"]!["Results"]![0]!["VerificationMessage"]="other");
            // The recorder keeps action digests lowercase and opening digests uppercase.
            // Exercise malformed values on both sides so equality alone cannot pass.
            string ActionHash(J page,bool image){
                string hex=Digest(page.GetRawText());
                string mixed=hex[..32].ToLowerInvariant()+hex[32..];
                return mode switch{
                    "lower-pages" or "decision-lower"=>hex.ToLowerInvariant(),
                    "decision-mixed"=>image?hex:mixed,
                    "mixed-conflict" when !image && page.Equals(b)=>(mixed[0]=='0'?"1":"0")+mixed[1..],
                    "short-page"=>hex[1..],
                    "long-page"=>hex+"0",
                    "nonhex-page"=>"G"+hex[1..],
                    "decision-nonhex" when page.Equals(earlierRead)=>hex[..63]+"g",
                    _=>hex};
            }
            J Index(J page,bool first)=>Item(new{Turn=6,Seat=1,Seq=first?3:4,SandboxFrame=first?12:15,
                Stage=first?"pre_action":"post_settle",ActionId=action,ActionType=type,ToolName="diplomacy",
                TimestampUtc=At(first?12:15),RelativePath=first?"pre":"post",Sha256=ActionHash(page,false)});
            var pre=Index(a,true);var post=Index(b,false);
            if(mode=="index")post=edit(post,j=>j["Sha256"]=Digest("changed"));
            if(mode=="late-index")post=edit(post,j=>j["TimestampUtc"]=At(17));
            if(mode=="batch-alias")pre=edit(pre,j=>j["BatchId"]="extra");
            string prior=mode switch{
                "duplicate-marker"=>prefix+"[PaSt Incoming Gift T","earlier"=>prefix+"[Earlier agreement result",
                "exposed"=>prefix+receipt,"expired"=>prefix+"[Expired panel reads]","attack"=>prefix+"[Past own attack T",_=>prefix};
            string suffix=mode switch{
                "wrong-frame"=>history.Replace("F15","F14"),"wrong-party"=>history.Replace("from E2","from E3"),
                "wrong-amount"=>history.Replace("12.5","12.50"),"extra"=>history+"!","crlf"=>history.Replace("\n","\r\n"),
                "no-line"=>"",_=>history};
            J Doc(bool source)=>Item(new{model=RelayModel,stream=false,tools=new[]{new{type="function",function=new{name="diplomacy"}}},
                messages=new[]{new{role="system",content=!source && mode=="system"?history:"Example"},
                    new{role="user",content=source?"Decision":prior+suffix}}});
            var left=Doc(true);var right=Doc(false);
            J Call(bool first){
                int turn=first?6:7,phase=first?2:1;
                var raw=(first?left:right).GetRawText();
                return Item(new{Turn=turn,EmpireIndex=1,Round=1,SubPhaseIndex=phase,SubPhase=phase,
                    PhaseKind=first?"WakeUp":"Interactive",CallSequence=first?2:4,CallIndexWithinTurn=first?81:1,
                    DecisionView=new{Schema=1,Turn=turn,Seat=1,Frame=first?8:30,SeatObservation=first?6:19,CapturedAtUtc=At(first?8:30)},
                    TimestampUtc=At(first?10:32),TotalElapsedMs=800,Attempts=1,Succeeded=true,HttpStatusCode=200,FinishReason="tool_calls",
                    StreamRequested=false,SseChunkCount=0,ParseSucceeded=true,WireMatches=true,CommandCount=1,
                    PromptTokens=100,CompletionTokens=7,ServedModel=RelayModel,RequestedModel=RelayModel,RequestSha256=Digest(raw),
                    PromptChars=first?8:prior.Length-1,ContinuationChars=0,CompactionApplied=false,
                    PriorRetries=Array.Empty<object>(),PriorHttpStatuses=Array.Empty<int>(),PriorConnectionFailures=new Dictionary<string,string>(),
                    ActiveToolCount=1,ActiveTools=new[]{"diplomacy"},ReturnedToolDigests=new[]{ToolDigest(first?action:"fresh","diplomacy",first?arg:"{}")},
                    BudgetMode="EqualBudgetResearch",EffectiveInputBudgetTokens=570784,EffectiveInputTokenCap=570784,
                    ConfiguredContextWindowTokens=1000000,EffectiveOutputReserveTokens=393216,
                    BudgetCheck=new{Enforced=true,Mode="EqualBudgetResearch",ContextWindow=1000000,
                        InputLimit=570784,OutputReserve=393216,ActualInput=100,CandidateUtf8Bytes=Encoding.UTF8.GetByteCount(raw)}});
            }
            var src=Call(true);var next=Call(false);
            if(mode!="legacy")next=edit(next,j=>j[GiftClaimKey]=new JsonObject{
                ["Schema"]=1,["ReceiptId"]=receipt,["PrefixChars"]=prior.Length,["PrefixSha256"]=Digest(prior)});
            switch(mode){
                case "null":next=edit(next,j=>j[GiftClaimKey]=null);break;
                case "schema":next=edit(next,j=>j[GiftClaimKey]!["Schema"]=2);break;
                case "alias":next=edit(next,j=>j["previous_gift_receipt"]=null);break;
                case "extra-field":next=edit(next,j=>j[GiftClaimKey]!["Extra"]=false);break;
                case "hash":next=edit(next,j=>j[GiftClaimKey]!["PrefixSha256"]=Digest(prior.TrimEnd('.')));break;
                case "lower-prefix":next=edit(next,j=>j[GiftClaimKey]!["PrefixSha256"]=Digest(prior).ToLowerInvariant());break;
                case "cut":next=edit(next,j=>j[GiftClaimKey]!["PrefixChars"]=prior.Length-1);break;
                case "foreign":next=edit(next,j=>j[GiftClaimKey]!["ReceiptId"]=new string('7',32));break;
                case "mixed":next=edit(next,j=>j["PreviousAgreementReceiptIds"]=new JsonArray(receipt));break;
                case "empty-agreements":next=edit(next,j=>j["PreviousAgreementReceiptIds"]=new JsonArray());break;
                case "other-marker":next=edit(next,j=>j["previous_tactical_receipt_id"]="conflicting");break;
                case "moves":next=edit(next,j=>j["PreviousMoveSegments"]=new JsonObject());break;
                case "request-hash":next=edit(next,j=>j["RequestSha256"]=Digest("other"));break;
                case "lower-request":next=edit(next,j=>j["RequestSha256"]=Digest(right.GetRawText()).ToLowerInvariant());break;
                case "source-claim":src=edit(src,j=>j["PreviousRoundReceiptId"]=receipt);break;
                case "phase":src=edit(src,j=>j["SubPhaseIndex"]=1);break;
                case "wrong-seat":next=edit(next,j=>j["EmpireIndex"]=3);break;
                case "different-turn":next=edit(next,j=>j["Turn"]=8);break;
                case "second":next=edit(next,j=>j["Round"]=2);break;
                case "compaction":next=edit(next,j=>j["CompactionApplied"]=true);break;
                case "source-overlap":src=edit(src,j=>j["TotalElapsedMs"]=2000);break;
                case "receiver-overlap":next=edit(next,j=>j["TotalElapsedMs"]=2000);break;
                case "changed-read":next=edit(next,j=>j["DecisionView"]!["SeatObservation"]=20);break;
            }
            var earlier=Item(new{Turn=6,EmpireIndex=1,Round=1,SubPhaseIndex=1,CallSequence=1,CallIndexWithinTurn=1,TimestampUtc=At(4)});
            var c=new List<J>{earlier,src};
            if(mode!="gap")c.Add(Item(new{Turn=6,EmpireIndex=mode=="interrupted"?1:0,CallSequence=3,Succeeded=false}));
            c.Add(next);
            if(mode=="duplicate-claim")c.Add(edit(next,j=>j["CallSequence"]=5));
            var following=Item(new{ProviderCallSequence=4,Turn=7,EmpireIndex=1,Round=1,ToolName="diplomacy",
                ToolCallId="fresh",ArgumentsJson="{}"});
            var archive=new List<J>{pre,post};
            bool savedQuote=mode.StartsWith("decision-",StringComparison.Ordinal);
            if(savedQuote)archive.Insert(0,Item(new{Turn=6,Seat=1,Seq=2,SandboxFrame=8,
                Stage="post_settle",ActionId="earlier",ToolName="diplomacy",ActionType="diplomatic_action",
                RelativePath="prior",Sha256=ActionHash(earlierRead,false)}));
            var tr=new Trial(new TransitControl([order],[tool,following]),c.ToArray(),archive.ToArray(),manifest);
            if(savedQuote)tr.RememberDecisionView(earlierRead,ActionHash(earlierRead,true),false,6,1,8);
            tr.expectedPlayers.Add((6,1));tr.expectedPlayers.Add((7,1));tr.openings[(7,1)]=30;
            string head=Digest(opening.GetRawText());
            tr.signOpeningHashes[(7,1)]=mode=="lower-opening"?head.ToLowerInvariant():head;
            foreach(var page in new[]{a,b,opening}){
                var z=page.P("Meta");
                string sha=page.Equals(opening)?tr.signOpeningHashes[(7,1)]:ActionHash(page,true);
                tr.RememberDecisionView(page,sha,page.Equals(opening),z.I("Turn"),1,z.I("SandboxFrame"));
            }
            if(mode=="same-clock-conflict"){
                var other=Page(15,10,33m);
                tr.RememberDecisionView(other,Digest(other.GetRawText()).ToLowerInvariant(),false,6,1,15);
            }
            tr.RememberAttempt(order,tool,2,0,1,"","NoFollowingRequest");
            var x=new Outcome(6,1,1,2,0,type,"diplomacy",15,"Match","Unverified","NoFollowingRequest","NoFollowingRequest",
                false,0,0,mode=="conflict"?1:0,12,null,null);
            tr.byAction[(6,1,action)]=[x];tr.outcomes.Add(x);
            tr.evidenceBySeat[(6,1)]=new[]{(row:report,digest:Digest(report.GetRawText()))}.ToLookup(k=>receipt);
            tr.gateProofs.Add(new(6,1,2,1,1,"Linked",[new(1,1,"Interactive",1,3,2,"FrameAndObservation",0,"GateDecision","","")]));
            foreach(var k in new[]{"SingleReadyOrder","BoundEndTurnAndWakes","Ledger","SessionMarker","Submitted","EngineReady"})
                tr.CheckValue("TurnRelease",6,1,0,2,k,"1","1");
            foreach(var k in new[]{"Controllers","NoRoundCap","Barrier","NextTurn","NextFrame"})
                tr.CheckValue("TurnTransition",6,-1,0,2,k,"1","1");
            foreach(var k in new[]{"Turn","Seat","Era","Faction","Fame","Stars","StarsRequired","MoneyStockExact","MoneyNetExact",
                    "InfluenceStockExact","InfluenceNetExact","Stability","ResearchNetExact","WorldWidth","WorldHeight","Explored","Visible"})
                tr.CheckValue("SeatToPrompt",7,1,1,30,k,"1","1");
            if(mode=="barrier")tr.checks.RemoveAll(z=>z.Key=="Barrier");
            foreach(var call in new[]{src,next}){
                int seq=call.I("CallSequence");
                tr.mixedChecks.Add(new(seq,1,"RemoteHttp",true,true,true,true,mode!="provider" || seq!=4));
                tr.transitProviders.Add(seq);tr.NoteWireSize(call,seq==2?left:right);
            }
            var unchanged=tr.checks.ToArray();
            J Audit()=>Item(tr.GiftOpeningReport(k=>k.I("CallSequence")==2?left:right,
                (path,_,_,_,_,gz)=>gz?opening:path=="prior"?earlierRead:path=="pre"?a:b,()=>mode=="resumed"));
            var result=Audit();string serialized=result.GetRawText();
            var rows=result.List("Rows").ToArray();
            bool ok=expected=="Denied"?rows.Length>0 && rows.All(y=>y.S("History")!="VerifiedOpeningHistory" &&
                y.S("History")!="EvidenceUnavailable"):expected=="Legacy"?rows.Length==0:
                rows is [var row] && row.S("History")==expected && row.S("OriginalBody")==oldBody &&
                row.S("DecisionQuote")==(savedQuote?"DecisionAndInput":"InputOnly");
            verify(ok && Audit().GetRawText()==serialized && !serialized.Contains(receipt) && !serialized.Contains(seed) &&
                !serialized.Contains(review) && !serialized.Contains("12.5") && !serialized.Contains("Synthetic heading") &&
                result.B("DiagnosticOnly") && result.I("ScoreCredit")==0 && result.I("DeliveryCredit")==0 &&
                result.I("FeedbackCredit")==0 && result.I("OrderCredit")==0 && result.I("NativeCredit")==0 &&
                tr.checks.SequenceEqual(unchanged) && tr.outcomes.SequenceEqual(new[]{x}) && tr.wakeDeliveries.Count==0 &&
                tr.boundCount.Count==0 && tr.boundDetail.Count==0 && tr.executionVerified==0 && tr.executionRequired==0,"GiftOpening."+mode);
        }
        Case("bare","VerifiedOpeningHistory","ReconstructedBareBody");
        Case("debt","VerifiedOpeningHistory","ReconstructedBareBody");
        Case("credit-crosses-zero","VerifiedOpeningHistory","ReconstructedBareBody");
        Case("decision-checked","VerifiedOpeningHistory","ReconstructedBareBody");
        Case("lower-pages","VerifiedOpeningHistory","ReconstructedBareBody");
        Case("decision-lower","VerifiedOpeningHistory","ReconstructedBareBody");
        Case("decision-mixed","VerifiedOpeningHistory","ReconstructedBareBody");
        Case("unknown-tail","VerifiedOpeningHistory");
        Case("legacy","Legacy");
        foreach(var mode in new[]{"moved-funds","short-credit","float","raw","influence","offer-remains","repeat",
            "wrong-sender","outgoing","future","asset","wrong-seed","offer-float","offer-index","eliminated","partial",
            "other-party","foreign-owner","other-load","other-game","incomplete","ready","world","review","invalid",
            "pending","before-capture","tool-after-opening","target","selection","observation","body-hash","short-body","missing-summary",
            "other-body","receipt","index","duplicate-marker","earlier","exposed","wrong-frame","wrong-party","wrong-amount",
            "extra","crlf","no-line","system","wrong-action","null","schema","alias","extra-field","hash","cut","foreign",
            "mixed","request-hash","source-claim","phase","wrong-seat","different-turn","second","compaction","source-overlap",
            "receiver-overlap","changed-read","gap","interrupted","duplicate-claim","conflict","barrier","provider","resumed",
            "sentinel","no-button","duplicate-button","disabled","decision-seed","decision-button","decision-amount",
            "expired","attack","empty-agreements","moves","late-index","batch-alias","other-marker",
            "mixed-conflict","same-clock-conflict","short-page","long-page","nonhex-page","decision-nonhex",
            "lower-body","lower-prefix","lower-request","lower-opening"})Case(mode);
    }
}
