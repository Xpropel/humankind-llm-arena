using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    sealed record EraEntryFixture(J[] Calls,J[] Tools,J[] Views,J Manifest);
    Trial(EraEntryFixture x):this(new TransitControl([],x.Tools),x.Calls,x.Manifest){views=x.Views;}

    // Entirely synthetic. Re-issue the original signatures after changing semantic content.
    static void EraEntryControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        J D(object value)=>JsonSerializer.SerializeToElement(value);
        string Utc(int n)=>DateTimeOffset.UnixEpoch.AddSeconds(n).ToString("O");
        const string owner="Fame_EraStar_Synthetic",formula="Fame_EraStar_Threshold",id="local-only";
        const string baseLine="Exact star level 1/2 | Score 17 | Next 20 | Goals L1 10, L2 20 | Earned L1 T10 Fame 9 | Current L2 Fame 12";
        const string tick="\n\n[T12 E1 turn response 2/80] 79 response(s) left including this one.";
        const string notice=" Your observed decisions at frame 18: NarrativeEvent 4321.";
        var profile=new{ProviderName="XS",Model=RelayModel,Stream=false,RequireServedModelMatch=true};
        var manifest=D(new{Status="Completed",GameId="game",LastLoadId="load",
            RedactedConfig=new{PlayerRoundsPerTurn=80,DefaultModelProfile=profile}});
        J View(int frame,int n,int second)=>D(new{Meta=new{Turn=12,EmpireIndex=1,EmpireGuid=7654,GameId="game",
            LoadId="load",SandboxFrame=frame,SeatObservationSequence=n,CapturedAtUtc=Utc(second),
            BridgeVersion="0.6.20",NumberOfMajorEmpires=4,IsAlive=true},UnavailableSections=Array.Empty<string>(),
            EraAndCulture=new{EraStars=new[]{new{DefinitionName=owner,Orientation="Builder",UnlockedLevel=1,
                MaxLevel=2,CurrentScoreExact=17,NextThresholdExact=20,AllThresholdsExact=new[]{10,20},FameRewardKnown=true,
                FameRewardExact=12,EarnedTiers=new[]{new{Level=1,UnlockTurn=10,UnlockedRewardExact=9}}}}}});
        J star=View(18,27,3).At("EraAndCulture.EraStars")[0];
        void Case(string name,string expected,string? visible=null,string? receipt=null)
        {
            bool rule=name=="rule",later=name=="later";
            var open=View(name=="different-frame"?17:18,25,1);
            var sibling=View(18,later?30:27,later?6:3);
            void Mutate(Action<JsonNode> change)=>sibling=edit(sibling,change);
            void Star(Action<JsonNode> change)=>Mutate(x=>change(x["EraAndCulture"]!["EraStars"]![0]!));
            string line=baseLine;
            switch(name){
                case "wrong-owner":Star(x=>x["DefinitionName"]=formula);break;
                case "duplicate":Mutate(x=>x["EraAndCulture"]!["EraStars"]!.AsArray().Add(JsonNode.Parse(star.GetRawText())));break;
                case "duplicate-alias":Mutate(x=>x["EraAndCulture"]!["EraStars"]!.AsArray()
                    .Add(JsonNode.Parse(edit(star,y=>y["DefinitionName"]=owner.ToLowerInvariant()).GetRawText())));break;
                case "invalid-tier":Star(x=>x["EarnedTiers"]![0]!["Level"]=2);break;
                case "future-tier":Star(x=>x["EarnedTiers"]![0]!["UnlockTurn"]=13);break;
                case "decimal-noise":Star(x=>x["CurrentScoreExact"]=17.0001m);break;
                case "alias-number":Star(x=>x["CurrentScoreExact"]="17");break;
                case "negative-next":Star(x=>x["NextThresholdExact"]=-1);break;
                case "goal-conflict":Star(x=>x["AllThresholdsExact"]![1]=30);break;
                case "wrong-orientation":Star(x=>x["Orientation"]="Merchant");break;
                case "gap":Star(x=>x["EarnedTiers"]=new JsonArray());
                    line=baseLine.Replace("T10 Fame 9","Fame unknown");break;
                case "unearned":
                    Star(x=>{x["UnlockedLevel"]=0;x["EarnedTiers"]=new JsonArray();x["NextThresholdExact"]=10;});
                    line="Exact star level 0/2 | Score 17 | Next 10 | Goals L1 10, L2 20 | Current L1 Fame 12";break;
                case "complete":
                    Star(x=>{x["UnlockedLevel"]=2;x["FameRewardKnown"]=false;x["NextThresholdExact"]=null;x["FameRewardExact"]=null;
                        x["EarnedTiers"]!.AsArray().Add(new JsonObject{["Level"]=2,["UnlockTurn"]=12,["UnlockedRewardExact"]=23});});
                    line="Exact star level 2/2 | Score 17 | Next complete | Goals L1 10, L2 20 | Earned L1 T10 Fame 9 | Earned L2 T12 Fame 23";break;
                case "unknown-next":Star(x=>{x["FameRewardKnown"]=false;x["FameRewardExact"]=null;});
                    line=baseLine.Replace("Current L2 Fame 12","Current L2 Fame unknown");break;
                case "missing-award":Star(x=>x.AsObject().Remove("FameRewardExact"));break;
                case "hidden-reward":Star(x=>x["FameRewardKnown"]=false);break;
                case "one-observation-two-times":Mutate(x=>x["Meta"]!["CapturedAtUtc"]=Utc(4));break;
                case "one-time-two-observations":Mutate(x=>x["Meta"]!["SeatObservationSequence"]=29);break;
                case "overlap":Mutate(x=>x["Meta"]!["CapturedAtUtc"]=Utc(1));break;
                case "other-seat":Mutate(x=>x["Meta"]!["EmpireIndex"]=2);break;
                case "other-empire":Mutate(x=>x["Meta"]!["EmpireGuid"]=1234);break;
                case "other-load":Mutate(x=>x["Meta"]!["LoadId"]="elsewhere");break;
                case "other-game":Mutate(x=>x["Meta"]!["GameId"]="elsewhere");break;
                case "missing-section":Mutate(x=>x["UnavailableSections"]!.AsArray().Add("EraAndCulture"));break;
                case "changed-score":line=baseLine.Replace("Score 17","Score 18");break;
                case "wrong-earned":line=baseLine.Replace("Fame 9","Fame 12");break;
                case "wrong-next-award":line=baseLine.Replace("Fame 12","Fame 9");break;
                case "wrong-threshold":line=baseLine.Replace("Next 20","Next 21").Replace("L2 20","L2 21");break;
                case "no-current":line=EraReceiptEmpty;break;
            }
            string key=rule?owner:formula;
            string raw=D(new{definitionType="era",definitionName=key}).GetRawText();
            string body="[Definition page 1/1]\n"+(rule?"":$"Public objective formula {formula} | threshold base for {owner}\n"+
                $"Expression (unevaluated) x + 1\n{EraReceiptFormula}\n")+
                $"Era Star rule {owner} [public rules T12 F18]\n"+
                $"Orientation Builder | Orientation bonus yes | Factor 1 | MaxFame basis 100\n"+
                $"Threshold base {formula} | L1 formula IncA | L2 formula IncB\n{EraReceiptBasis}\n"+
                $"Player E1 T12 F18 | {line}\n{EraReceiptHelp}";
            body=name switch{
                "wrong-player"=>body.Replace("Player E1","Player E2"),
                "wrong-player-frame"=>body.Replace("Player E1 T12 F18","Player E1 T12 F19"),
                "wrong-formula"=>body.Replace("Threshold base "+formula,"Threshold base Other"),
                "wrong-object"=>body.Replace("for "+owner,"for Fame_EraStar_Other"),
                "old-public"=>body.Replace("rules T12 F18","rules T12 F17"),
                "later-public"=>body.Replace("rules T12 F18","rules T12 F19"),
                "more-pages"=>body.Replace("1/1]","1/2 | next page=2]"),
                "extra-player"=>body+"\nPlayer E1 T12 F18 | "+baseLine,
                "claim-award"=>body.Replace("Current L2","Earned L2"),_=>body};
            string wire=name switch{
                "clock"=>body+tick,"decision"=>body+tick+notice,
                "wrong-tail-frame"=>body+tick+notice.Replace("18","17"),
                "wrong-tail-id"=>body+tick+notice.Replace("4321","0"),
                "wrong-tail-turn"=>body+tick.Replace("T12","T13"),
                "two-tails"=>body+tick+tick,
                "tail-player"=>body+tick+"\nPlayer E1 T12 F18 | "+baseLine,
                "unsigned-addition"=>body+"\nnotice","cut"=>body[..^2],"substitute"=>body.Replace("Score 17","Score 18"),_=>body};
            const string toolName="inspect_definition";
            var tool=D(new{Turn=12,EmpireIndex=1,Round=1,ProviderCallSequence=10,TimestampUtc=Utc(4),ToolName=toolName,
                ToolCallId=id,TargetKey="era:"+key,ArgumentsJson=raw,OrderRows=0,VerifiedActions=0,
                Succeeded=true,ErrorCode="",IsEndTurnGate=false,PendingVerification=false,
                Delivery=new{Schema=1,BodyChars=body.Length,BodySha256=Digest(body),InputFrame=18,ReturnedFrame=18,
                    InputObservation=27,ReturnedObservation=27,InputCapturedAtUtc=Utc(3),ReturnedCapturedAtUtc=Utc(3)}});
            switch(name){
                case "return-stamp":tool=edit(tool,x=>x["Delivery"]!["ReturnedCapturedAtUtc"]=Utc(4));break;
                case "return-obs":tool=edit(tool,x=>x["Delivery"]!["ReturnedObservation"]=28);break;
                case "posted":tool=edit(tool,x=>x["OrderRows"]=1);break;
                case "alert":tool=edit(tool,x=>x["Delivery"]!["ReadAlert"]="extra");break;
                case "receipt":tool=edit(tool,x=>x["ReceiptId"]="extra");break;
                case "pending":tool=edit(tool,x=>x["PendingVerification"]=true);break;
                case "phase":tool=edit(tool,x=>x["SubPhaseIndex"]=2);break;
                case "target":tool=edit(tool,x=>x["TargetKey"]="era:"+owner);break;
                case "bad-order":tool=edit(tool,x=>x["TimestampUtc"]=Utc(2));break;
                case "bad-hash":tool=edit(tool,x=>x["Delivery"]!["BodySha256"]=Digest("other"));break;
            }
            J Envelope(bool receiver){
                var list=new List<object>{new{role="system",content="synthetic"},new{role="user",content="DO_NOT_EXPORT"}};
                if(receiver){
                    list.Add(new{role="assistant",content=(string?)null,tool_calls=new[]{new{index=0,id,type="function",
                        function=new{name=toolName,arguments=name=="other-echo"?"{}":raw}}}});
                    list.Add(new{role="tool",tool_call_id=name=="other-id"?"other":id,content=wire});
                }
                return D(new{model=RelayModel,stream=false,messages=list,tools=new[]{new{type="function",function=new{name=toolName}}}});
            }
            J[] docs=[Envelope(false),Envelope(true)];
            J Call(int i){
                string bytes=docs[i].GetRawText();
                return D(new{CallSequence=i==0?10:13,Turn=12,EmpireIndex=1,TimestampUtc=Utc(i==0?2:7),Round=i+1,
                    CallIndexWithinTurn=i+1,PhaseKind="Interactive",SubPhase=1,SubPhaseIndex=1,Attempts=1,
                    PriorRetries=Array.Empty<object>(),PriorHttpStatuses=Array.Empty<int>(),PriorConnectionFailures=new Dictionary<string,string>(),
                    TotalElapsedMs=25,StreamRequested=false,SseChunkCount=0,Succeeded=true,ParseSucceeded=true,
                    WireMatches=true,HttpStatusCode=200,ServedModel=RelayModel,RequestedModel=RelayModel,
                    FinishReason="tool_calls",PromptTokens=500,CompletionTokens=10,ActiveTools=new[]{toolName},ActiveToolCount=1,
                    RequestSha256=Digest(bytes),CompactionApplied=false,BudgetCheck=new{Enforced=true,
                        CandidateUtf8Bytes=Encoding.UTF8.GetByteCount(bytes)},ReturnedToolDigests=new[]{
                            i==0?ToolDigest(id,toolName,raw):Digest("next")}});
            }
            J[] calls=[Call(0),Call(1)];
            switch(name){
                case "retry":calls[0]=edit(calls[0],x=>x["Attempts"]=2);break;
                case "missing-provider":calls[1]=edit(calls[1],x=>x["Succeeded"]=false);break;
                case "bad-sequence":calls[1]=edit(calls[1],x=>x["CallIndexWithinTurn"]=5);break;
                case "other-receiver":calls[1]=edit(calls[1],x=>x["EmpireIndex"]=2);break;
                case "early-receiver":calls[1]=edit(calls[1],x=>x["TimestampUtc"]=Utc(4));break;
                case "compacted":calls[1]=edit(calls[1],x=>x["CompactionApplied"]=true);break;
                case "unexpected-earlier":calls=[..calls,D(new{CallSequence=11,EmpireIndex=1,Turn=12,Succeeded=false})];break;
                case "other-digest":calls[0]=edit(calls[0],x=>x["ReturnedToolDigests"]![0]=Digest("bad"));break;
                case "missing-menu":calls[0]=edit(calls[0],x=>x["ActiveTools"]![0]="other");break;
            }
            var record=D(new{Seat=name=="cross-seat-index"?0:1,Turn=12,SandboxFrame=18,TimestampUtc=Utc(7),Seq=1,
                Stage="pre_action",RelativePath="action_views/T0012_E1_seq0001_pre_action.json",
                Bytes=Encoding.UTF8.GetByteCount(sibling.GetRawText()),Deduplicated=false,
                Sha256=Digest(sibling.GetRawText()).ToLowerInvariant()});
            switch(name){
                case "bad-stored-time":record=edit(record,x=>x["TimestampUtc"]=Utc(2));break;
                case "orphan-alias":record=edit(record,x=>x["Deduplicated"]=true);break;
                case "wrong-file":record=edit(record,x=>x["RelativePath"]="action_views/T0012_E2_seq0001_pre_action.json");break;
                case "bad-index-hash":record=edit(record,x=>x["Sha256"]=Digest("other"));break;
                case "bad-byte-count":record=edit(record,x=>x["Bytes"]=1);break;
            }
            J[] index=name is "early" or "different-frame"?[]:[record];
            if(name=="duplicate-index")index=[record,record];
            if(name=="alias")index=[record,edit(record,x=>{x["Seq"]=2;x["Deduplicated"]=true;})];
            var tr=new Trial(new EraEntryFixture(calls,[tool],index,manifest));
            for(int i=0;i<2;i++){
                int n=i==0?10:13;
                tr.mixedChecks.Add(new(n,1,"RemoteHttp",true,true,true,true,i==0 || name!="bad-passage"));
                tr.transitProviders.Add(n);
                tr.NoteWireSize(calls[i],docs[i]);
            }
            int frame=open.P("Meta").I("SandboxFrame");
            tr.openings[(12,1)]=frame;tr.signOpeningHashes[(12,1)]=Digest(open.GetRawText());
            tr.expectedPlayers.Add((12,1));
            if(name!="undeclared")tr.CheckValue("SeatCoverage",12,-1,0,frame,"Declared","bound","bound");
            if(name!="missing-trace")tr.NoteDefinition(tool,calls[0],calls[1],body,null,true,true,true);
            int baseline=tr.checks.Count,clockCount=tr.timings.Count,identityCount=tr.definitionTraces.Count;
            J Report()=>D(tr.EraEntryReport(c=>docs[c.I("CallSequence")==10?0:1],
                (_,_,_,_,_,opening)=>opening?open:sibling,()=>name=="resumed"));
            var report=Report();var row=report.List("Rows").Single();
            var compared=row.List("Views").ToArray();var point=compared.LastOrDefault();
            string data=report.GetRawText();
            bool safe=data==Report().GetRawText() && tr.checks.Count==baseline && tr.timings.Count==clockCount &&
                tr.definitionTraces.Count==identityCount && report.B("DiagnosticOnly") && report.I("ScoreCredit")==0 &&
                report.I("OrderCredit")==0 && report.I("ToolBodyCredit")==0 && report.I("FeedbackCredit")==0 &&
                !new[]{owner,formula,"DO_NOT_EXPORT","4321",id,"Score 17","action_views/",Utc(3)}.Any(s=>data.Contains(s,StringComparison.Ordinal));
            bool extra=name switch{
                "rule"=>row.S("Card")=="EraRuleHeader" && row.I("RuleFrame")==18,
                "formula"=>row.S("Card")=="FormulaAndOwner" && row.I("Receiver")==13 && row.I("Slot")==0,
                "later-public"=>row.I("RuleFrame")==19 && row.I("Frame")==18,
                "alias"=>compared.Length==2,
                "changed-score"=>point.S("Score")=="Different" && point.S("EarnedAwards")=="Same",
                "wrong-earned"=>point.S("EarnedAwards")=="Different" && point.S("NextAward")=="Same",
                "wrong-next-award"=>point.S("EarnedAwards")=="Same" && point.S("NextAward")=="Different",
                "wrong-threshold"=>point.S("NextGoal")=="Different" && point.S("Thresholds")=="Different",
                "gap"=>point.S("EarnedAwards")=="IncludesUnknown",
                "unknown-next"=>point.S("NextAward")=="IncludesUnknown" && point.S("EarnedAwards")=="Same",
                "unearned"=>point.S("EarnedAwards")=="NotShown" && point.S("NextAward")=="Same",
                "complete"=>point.S("NextGoal")=="Complete" && point.S("NextAward")=="NotShown" && point.S("EarnedAwards")=="Same",
                "resumed"=>report.S("Scope")=="Resumed",
                _=>true};
            bool relations=expected switch{
                "SameFrameOnly"=>compared.Length==(later?2:1) && compared[0].S("Relation")=="EarlierSameFrame" &&
                    (!later || point.S("Relation")=="LaterSameFrame") && compared.All(x=>x.S("PlayerLine")=="Same"),
                "ExactPlayerLine" or "ExactLineWithGaps" or "ExactLineDiffers" or "NoExactStar"=>
                    compared.Length==2 && point.S("Relation")=="ExactClock" && point.I("Observation")==27,
                _=>compared.Length==0};
            check(safe && extra && relations && row.S("Comparison")==expected &&
                (visible==null || point.S("PlayerLine")==visible) && (receipt==null || row.S("Envelope")==receipt),
                "era-entry."+name);
        }
        foreach(string x in new[]{"rule","formula","unearned","complete","alias","later-public"})
            Case(x,"ExactPlayerLine","Same","SignedBody");
        Case("clock","ExactPlayerLine","Same","SignedBodyAndClock");
        Case("decision","ExactPlayerLine","Same","SignedBodyClockAndDecisionShape");
        Case("gap","ExactLineWithGaps","SameWithGaps");Case("unknown-next","ExactLineWithGaps","SameWithGaps");
        foreach(string x in new[]{"early","later","cross-seat-index"})Case(x,"SameFrameOnly");
        Case("different-frame","NoSameFrameView");
        Case("no-current","NoUniqueProgress");
        foreach(string x in new[]{"changed-score","wrong-earned","wrong-next-award","wrong-threshold"})
            Case(x,"ExactLineDiffers","Different");
        foreach(string x in new[]{"wrong-owner","duplicate","duplicate-alias","invalid-tier","future-tier","decimal-noise",
            "alias-number","negative-next","goal-conflict","wrong-orientation","hidden-reward","missing-award"})Case(x,"NoExactStar","Unavailable");
        foreach(string x in new[]{"one-observation-two-times","one-time-two-observations"})Case(x,"ClockConflict");
        foreach(string x in new[]{"overlap","other-seat","other-empire","other-load","other-game","missing-section",
            "bad-stored-time","orphan-alias","wrong-file","bad-index-hash","bad-byte-count","duplicate-index","undeclared"})
            Case(x,"InvalidViewIndex");
        foreach(string x in new[]{"wrong-tail-frame","wrong-tail-id","wrong-tail-turn","two-tails","tail-player","unsigned-addition"})
            Case(x,"UnverifiedTail",null,"SignedBodyOnly");
        foreach(string x in new[]{"wrong-player","wrong-player-frame","wrong-formula","wrong-object","old-public","more-pages",
            "extra-player","claim-award","cut","substitute","return-stamp","return-obs","posted","alert","receipt","pending",
            "phase","target","bad-order","bad-hash","other-echo","other-id","retry","missing-provider","bad-sequence",
            "other-receiver","early-receiver","compacted","unexpected-earlier","other-digest","missing-menu","bad-passage",
            "resumed","missing-trace"})Case(x,"NotExamined",null,"Unbound");
    }
}
