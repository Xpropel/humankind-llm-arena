using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Reuse the existing single-territory fixtures for identities, tickets and diplomacy.
    // Rebuild each review from that seat's own document after changing the selection.
    static void LandPublicationControls(Action<bool,string> check,ActionWitness submit,ActionWitness accept)
    {
        static string At(int second)=>DateTimeOffset.UnixEpoch.AddSeconds(second).ToString("O");
        static JsonNode Copy(J template)=>JsonNode.Parse(template.GetRawText())!;
        void C(bool ok,string name)=>check(ok,"multi-land."+name);

        Trial Build(string change)
        {
            var pages=new List<J>();
            var actions=new List<J>();
            var results=new List<J>();
            var stream=new List<J>();
            var inputs=new List<(ActionWitness Witness,J Action,J Tool,J Before,J After,int To)>();
            int turn=submit.T,winner=submit.Seat,loser=accept.Seat;
            var manifest=PJ(new{GameId="sample",LastLoadId="session",PluginVersion="0.6.20",NumberOfMajorEmpires=4,
                WorldWidth=change=="scope"?11:12,WorldHeight=8,WorldWrap=false,Status=change=="live"?"Running":
                change=="completed"?"Completed":"Paused"});
            for(int i=0;i<2;i++){
                bool responding=i==1;
                var w=responding?accept:submit;
                int seat=w.Seat,round=w.Round;
                int from=8+4*i,begin=100+40*i,to=from+2;
                string actor=responding?"synthetic-reply":"synthetic-submission";
                string receipt=new string(responding?'2':'1',32);
                int firstFrame=40+20*i,lastFrame=firstFrame+2;
                if(responding && change=="overlap")firstFrame=42;
                if(responding && change=="reversal")begin=90;
                J Page(bool post)
                {
                    bool editor=!responding && !post;
                    return PE(post?w.After:w.Before,n=>{
                        var meta=n["Meta"]!;
                        meta["SandboxFrame"]=post?lastFrame:firstFrame;
                        meta["CapturedAtUtc"]=At(begin+(post?10:5));
                        if(responding && change=="load")meta["LoadId"]="different";
                        if(responding && change=="height")meta["WorldHeight"]=9;
                        if(responding && post && change=="owner-id")meta["EmpireGuid"]=111;
                        if(responding && change=="protocol")meta["BridgeVersion"]="0.6.19";
                        if(responding && change=="wrong-turn")meta["Turn"]=turn+1;
                        var map=n["Map"]!;
                        map["HexTilesIncluded"]=true;
                        var regions=new JsonArray();
                        for(int id=1;id<=8;id++)regions.Add(new JsonObject{
                            ["TerritoryIndex"]=id,["Claimed"]=true,["OwnerEmpireIndex"]=id<=3?winner:loser});
                        map["ExploredTerritories"]=regions;
                        if(responding && post && change=="mixed-control")regions[1]!["OwnerEmpireIndex"]=loser;
                        if(responding && !post && change=="missing-land")regions.RemoveAt(0);
                        if(editor && change=="duplicate-marker")regions.Add(regions[0]!.DeepClone());
                        if(editor && change=="unclaimed")regions[4]!["Claimed"]=false;
                        if(!responding && post && change=="context-controller")regions[3]!["OwnerEmpireIndex"]=winner;
                        var rel=n["Diplomacy"]!["MajorRelations"]![0]!;
                        var list=n["Diplomacy"]!["SurrenderPropositions"]!.AsArray();
                        if(responding && post){
                            if(change=="still-proposed")
                                list.Add(Copy(w.Before.P("Diplomacy").List("SurrenderPropositions").Single()));
                            if(change=="unreadable")rel["Conflict"]!.AsObject().Remove("SurrenderSlotsRead");
                            if(change=="peace-read")rel["Conflict"]!["SurrenderSlotsRead"]=true;
                            if(change=="no-peace")rel["DiplomaticState"]="War";
                            if(change=="epoch")rel["TurnWhenStateBegun"]=turn-1;
                            if(change=="war-remains")rel["WarStartingTurn"]=turn-1;
                            if(change=="conflict")rel["Conflict"]!["EffectiveState"]="War";
                            return;
                        }
                        if(responding && change=="other-war"){
                            rel["WarStartingTurn"]=turn-1;
                            rel["TurnWhenStateBegun"]=turn-1;
                        }
                        if(responding && change=="not-offered")rel["AvailableActions"]![0]!["IsAvailable"]=false;
                        if(responding && change=="unread")rel["Conflict"]!["SurrenderSlotsRead"]=false;
                        var terms=list[0]!;
                        var land=new JsonArray();
                        void Add(int id,bool active,int cost,string link,string flags="None")=>
                            land.Add(new JsonObject{["TerritoryIndex"]=id,["Included"]=active,["WarCost"]=cost,
                                ["WarCostExact"]=cost,["Connectivity"]=link,["FailureFlags"]=flags,["TargetedByDemandCount"]=0});
                        if(responding)Add(3,true,5,"OccupiedCity");
                        Add(1,true,responding && change=="reprice"?4:3,"NearBorder");
                        Add(2,true,responding && change=="reprice"?4:5,
                            responding && change=="relink"?"NearBorder":"NearIncludedTerritory");
                        if(!responding)Add(3,true,5,"OccupiedCity");
                        if(editor){
                            Add(4,false,2,"None","CityCenterNotOccupied");
                            Add(5,false,1,"NearIncludedTerritory","CityCenterNotOccupied");
                            Add(6,false,4,"NearBorder");
                            Add(7,false,3,"NearIncludedTerritory");
                            Add(8,false,1,"None");
                            if(change=="unknown-context")land[3]!["FailureFlags"]="Unknown";
                            if(change=="missing-price")land[4]!["WarCostExact"]=null;
                            if(change=="unselected-demand")land[6]!["TargetedByDemandCount"]=1;
                            if(change=="no-editor")terms["ReceivesEdits"]=false;
                            if(change=="draft-rule")terms["MustIncludeDemands"]=false;
                        }
                        terms["WinnerWarScore"]=13;terms["WinnerWarScoreExact"]=13;
                        terms["IncludedTerritoriesCost"]=13;terms["IncludedTerritoriesCostExact"]=13;
                        terms["TerritoryTerms"]=land;
                        terms["IncludedTerritoryIndices"]=new JsonArray(2,1,3);
                        if(responding){
                            if(change=="partial")terms["IncludedTermsComplete"]=false;
                            if(change=="unknown-link")land[1]!["Connectivity"]="Unknown";
                            if(change=="selected-failure")land[1]!["FailureFlags"]="CityCenterNotOccupied";
                            if(change=="repeat")land.Add(land[1]!.DeepClone());
                            if(change=="wrong-list")terms["IncludedTerritoryIndices"]=new JsonArray(1,1,3);
                            if(change=="cost")land[0]!["WarCost"]=4;
                            if(change=="mirror")land[0]!["WarCost"]=5.00000004m;
                            if(change=="sum"){terms["WinnerWarScore"]=12;terms["WinnerWarScoreExact"]=12;
                                terms["IncludedTerritoriesCost"]=12;terms["IncludedTerritoriesCostExact"]=12;}
                            if(change=="unselected")Add(4,false,3,"None");
                            if(change=="disabled")terms["MoneyRetributionIncluded"]=false;
                            if(change=="missing-zero")terms.AsObject().Remove("MoneyRetributionCount");
                            if(change=="string-zero")terms["MoneyRetributionCount"]="0";
                            if(change=="payment")terms["MoneyRetributionCount"]=1;
                            if(change=="vassal")terms["SubmissionIncluded"]=true;
                            if(change=="vassal-cost"){terms["SubmissionWarCost"]=9;terms["SubmissionWarCostExact"]=9;}
                            if(change=="demand")terms["DemandTerms"]=new JsonArray(new JsonObject());
                            if(change=="previous-turn")terms["ProposedAtTurn"]=turn-1;
                            if(change=="not-forced")terms["IsForced"]=false;
                            if(change=="switched")terms["WinnerEmpireIndex"]=loser;
                            if(change=="duplicate-offer")list.Add(terms.DeepClone());
                        }else if(post && change=="other-editor")
                            terms["OfferReference"]=new string('C',64);
                    });
                }
                var a=Page(false);var b=Page(true);
                var initial=a.P("Diplomacy").List("SurrenderPropositions").First();
                var review=responding?WinSealedReview(initial):CanceledDraftReview(initial);
                var parameters=PE(w.Parameters,n=>n["review"]=responding && change=="stale"?"stale":review);
                var args=responding && change=="extra-args"?PE(w.Args,n=>n["submit"]=true):w.Args;
                string message=responding?$"War with E{winner} ended. Current state Peace. Synthetic reading.":
                    $"Your winner-side surrender proposal was sent to E{loser}. Await their decision. War continues until settlement.";
                if(responding && change=="wrong-result")message="Synthetic result for a different action.";
                if(change=="supplement")message+="\nSynthetic milestone.";
                string body="SUCCESS: "+message;
                if(change=="alerts")body="Synthetic tick.\n\n"+body+"\nSynthetic notice.";
                if(responding && change=="substring")body="Other text "+body;
                if(responding && change=="repeat-line")body+="\n"+body;
                var primary=PE(w.Primary,n=>{
                    n["ActionId"]=actor;n["VerificationMessage"]=message;
                    if(responding && change=="invalid")n["PostOrderResponseValue"]=2;
                });
                w=w with{Before=a,After=b,Frame=lastFrame,Parameters=parameters,Args=args,Primary=primary,Body=body};
                var action=PE(primary,n=>{
                    n.AsObject().Remove("OutcomeKind");n["Outcome"]="Applied";n["Parameters"]=Copy(parameters);
                    n["Turn"]=turn;n["EmpireIndex"]=seat;n["Round"]=round;n["SubPhase"]=round;
                    n["SubPhaseIndex"]=1;n["PhaseKind"]="Interactive";n["ReceiptId"]=receipt;n["ToolCallId"]=actor;
                    n["TimestampUtc"]=At(begin+12);
                });
                var side=new{UnavailableSections=Array.Empty<string>()};
                var tool=PJ(new{Turn=turn,EmpireIndex=seat,Round=round,ProviderCallSequence=from,
                    ToolName="surrender_terms",ToolCallId=actor,ReceiptId=receipt,ArgumentsJson=args.GetRawText(),
                    TimestampUtc=At(begin+13),OrderRows=1,VerifiedActions=1,Succeeded=true,
                    PendingVerification=false,IsEndTurnGate=false,ErrorCode="",
                    Delivery=new{Schema=1,BodyChars=body.Length,BodySha256=Digest(responding && change=="altered"?body+"!":body),
                        InputFrame=firstFrame,ReturnedFrame=lastFrame,InputObservation=27,ReturnedObservation=31,
                        InputCapturedAtUtc=At(begin+5),ReturnedCapturedAtUtc=At(begin+10)},
                    Observation=new{Turn=turn,EmpireIndex=seat,GameId="sample",LoadId="session",ActionIds=new[]{actor},
                        InputFrame=firstFrame,ReturnedFrame=lastFrame,Input=side,Returned=side}});
                J Index(bool post)=>PJ(new{Seq=1+i*2+(post?1:0),Turn=turn,Seat=seat,
                    Stage=post?"post_settle":"pre_action",ActionType=w.Kind,ToolName="surrender_terms",ActionId=actor,
                    SandboxFrame=post?lastFrame:firstFrame,Sha256=Digest((post?b:a).GetRawText()),
                    TimestampUtc=At(begin+(post?11:6))});
                var pre=Index(false);var last=Index(true);
                if(responding && change=="late-index")last=PE(last,n=>n["TimestampUtc"]=At(begin+14));
                if(responding && change=="echo")pre=PE(pre,n=>n["SeatObservationSequence"]=999);
                if(responding && change=="wrong-stage")last=PE(last,n=>n["Stage"]="post_reject");
                if(responding && change=="duplicate-seq")last=PE(last,n=>n["Seq"]=2);
                pages.Add(pre);pages.Add(last);
                actions.Add(action);results.Add(tool);
                inputs.Add((w,action,tool,pre,last,to));
                J Call(bool next){
                    int seq=next?to:from,r=round+(next?1:0);
                    return PJ(new{CallSequence=seq,Turn=turn,EmpireIndex=seat,Round=r,SubPhase=1,SubPhaseIndex=1,
                        PhaseKind="Interactive",CallIndexWithinTurn=r,Attempts=1,Succeeded=true,ParseSucceeded=true,
                        HttpStatusCode=200,StreamRequested=false,SseChunkCount=0,WireMatches=true,RequestedModel=RelayModel,
                        ServedModel=RelayModel,FinishReason="tool_calls",OutputCapExceeded=false,PromptTokens=15,CompletionTokens=9,
                        TimestampUtc=At(begin+(next?16:4)),TotalElapsedMs=500,RequestSha256=Digest("synthetic-"+seq),
                        ActiveTools=new[]{"surrender_terms"},ReturnedToolDigests=new[]{next?Digest("next-"+seq):
                            ToolDigest(actor,"surrender_terms",args.GetRawText())},
                        DecisionView=new{Schema=1,Turn=turn,Seat=seat,Frame=next?lastFrame:firstFrame-1,
                            SeatObservation=next?31:26,CapturedAtUtc=At(begin+(next?10:2))}});
                }
                var source=Call(false);var receiver=Call(true);
                if(responding && change=="late-source")source=PE(source,n=>n["TimestampUtc"]=At(begin+6));
                if(responding && change=="missing-decision")source=PE(source,n=>n.AsObject().Remove("DecisionView"));
                if(responding && change=="late-decision")receiver=PE(receiver,n=>n["DecisionView"]!["SeatObservation"]=32);
                if(responding && change=="short-period")receiver=PE(receiver,n=>n["TotalElapsedMs"]=3100);
                stream.Add(source);
                if(responding && change=="same-seat-gap")stream.Add(PE(source,n=>{n["CallSequence"]=from+1;n["Round"]=2;}));
                stream.Add(receiver);
            }
            if(change=="duplicate-action")actions.Add(actions[1]);
            if(change=="duplicate-tool")results.Add(results[0]);
            if(change is "intervening" or "earlier" or "different-peer"){
                actions.Add(PE(actions[0],n=>{
                    n["ActionId"]="other";n["ToolCallId"]="other";n["ReceiptId"]=new string('7',32);
                    n["Parameters"]!["submit"]="false";
                    if(change=="different-peer")n["Parameters"]!["otherEmpireIndex"]="0";
                    n["TimestampUtc"]=At(change=="earlier"?96:122);
                }));
            }
            var trial=new Trial(new TransitControl(actions.ToArray(),results.ToArray()),stream.ToArray(),
                pages.ToArray(),manifest,change=="held");
            foreach(var call in stream){
                int seq=call.I("CallSequence");
                trial.transitProviders.Add(seq);
                trial.mixedChecks.Add(new(seq,call.I("EmpireIndex"),"RemoteHttp",true,true,true,true,
                    !(seq==14 && change=="unsigned-next" || seq==8 && change=="unsigned-source")));
            }
            void Observe(int index)
            {
                var x=inputs[index];
                using var a=JsonDocument.Parse(x.Witness.Before.GetRawText());
                using var b=JsonDocument.Parse(x.Witness.After.GetRawText());
                var w=x.Witness with{Before=a.RootElement,After=b.RootElement};
                if(change=="original")trial.CheckWinTerms(w,x.Action,x.Tool,x.Before,x.After,0,1,default);
                trial.NoteLandPair(w,x.Action,x.Tool,x.Before,x.After,0,1,x.To);
                if(change=="duplicate" && index==0)trial.NoteLandPair(w,x.Action,x.Tool,x.Before,x.After,0,1,x.To);
            }
            // CompareMessages can visit the respondent first. The pages must already
            // be disposed by the time the report is requested.
            if(change=="reverse")Observe(1);
            Observe(0);
            if(change is not ("reverse" or "absent"))Observe(1);
            return trial;
        }

        var original=Build("original");
        var existing=original.checks.ToArray();
        C(existing.Length==2 && existing.All(c=>c is {Stage:"GameEffect",Status:"UnboundWinnerTerms"}) &&
            original.PublishedLandWindows().Length==1 && PJ(original.LandPairReport()).I("Windows")==1 &&
            original.checks.SequenceEqual(existing) && original.termsWaiting.Count==0 && original.outcomes.Count==0,
            "retained-original-classification");
        foreach(string mode in new[]{"ordinary","reverse","earlier","different-peer","peace-read","completed","alerts","supplement"}){
            var trial=Build(mode);
            var report=PJ(trial.LandPairReport());
            C(trial.PublishedLandWindows() is [{SelectedTerritories:3,ListedWarScoreCost:13}] &&
                report.B("DiagnosticOnly") && report.I("Windows")==1 && report.I("ScoreCredit")==0 &&
                report.I("ExecutionCredit")==0 && report.I("DeliveryCredit")==0 &&
                trial.checks.Count==0 && trial.outcomes.Count==0 && trial.directTargets.Count==0 &&
                !report.GetRawText().Contains("OfferReference",StringComparison.Ordinal) &&
                !report.GetRawText().Contains("synthetic-",StringComparison.Ordinal),mode);
        }
        foreach(string mode in new[]{"live","held","scope","protocol","wrong-turn","overlap","reversal","load","height","owner-id","mixed-control",
            "missing-land","duplicate-marker","unclaimed","context-controller","still-proposed","unreadable",
            "no-peace","epoch","war-remains","conflict","other-war","not-offered","unread","unknown-context",
            "missing-price","unselected-demand","no-editor","draft-rule","reprice","relink","partial","unknown-link",
            "selected-failure","repeat","wrong-list","cost","mirror","sum","unselected","disabled","missing-zero",
            "string-zero","payment","vassal","vassal-cost","demand","previous-turn","not-forced","switched","duplicate-offer",
            "other-editor","stale","extra-args","invalid","altered","late-index","echo","wrong-stage","duplicate-seq",
            "wrong-result","substring","repeat-line","missing-decision","late-source","late-decision","short-period",
            "same-seat-gap","duplicate-action","duplicate-tool",
            "intervening","unsigned-next","unsigned-source","duplicate","absent"}){
            var trial=Build(mode);
            C(trial.PublishedLandWindows().Length==0 && trial.checks.Count==0 && trial.outcomes.Count==0 &&
                trial.directTargets.Count==0,mode);
        }
    }
}
