using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void ArmyRequestNoticeControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        void Test(bool ok,string key)=>check(ok,"preview.request-only."+key);
        J Data(object x)=>JsonSerializer.SerializeToElement(x);
        const string raw="{\"armyId\":\"1234\",\"maxTurns\":2,\"targetArmyId\":\"9876\"}";
        const string label="\nRequest only. Own armyId=1234, requested maxTurns=2.";
        string core=WithheldArmyNotice("\r\n"),text=core+label,lf=WithheldArmyNotice("\n");
        string stamp=DateTimeOffset.UnixEpoch.AddSeconds(60).ToString("O");
        J Tool(string s,string args=raw)=>Data(new{Turn=32,EmpireIndex=1,Round=2,ToolName="battle_preview",
            ArgumentsJson=args,TargetKey="battle_preview:1234",ProviderCallSequence=11,ToolCallId="read5",
            ErrorCode="BattlePreviewUnavailable",Succeeded=false,PendingVerification=false,IsEndTurnGate=false,
            VerifiedActions=0,OrderRows=0,Observation=(object?)null,ReceiptId=(string?)null,
            Delivery=new{Schema=1,InputFrame=20,ReturnedFrame=20,InputObservation=18,ReturnedObservation=18,
                InputCapturedAtUtc=stamp,ReturnedCapturedAtUtc=stamp,BodyChars=s.Length,BodySha256=Digest(s)}});
        var tool=Tool(text);
        bool Fits(string s,string args=raw)=>BoundPreviewOrder(Tool(s,args),s)==ArmyWarningOnly;
        Test(core.Length==1098 && text.Length==1151 && Fits(core) && Fits(lf),"legacy-both");
        Test(Fits(text) && Fits(lf+label) && RoutedPreviewAudit(tool,text)=="ContradictoryRefusal","strict-entry-only");
        Test(Fits(text.Replace("maxTurns=2","maxTurns=4"),raw.Replace(":2,",":4,")),"other-horizon");
        int i=0;
        foreach(string bad in new[]{text+" ",text+"\n",text+label,core+"\r"+label,label+core,text[..^1],
            text.Replace("1234","9876"),text.Replace("requested maxTurns","applied maxTurns"),
            text.Replace("NotAdjacent","Confirmed"),text.Replace("Visible=unknown","Visible=true"),
            text.Replace("GoToOrderValid=unknown","GoToOrderValid=true"),text+"\nPathResultStatus=Success",
            text.Replace("No applied route settings were reported.",""),text.Replace("Own armyId","Enemy armyId"),
            text.Replace("\r\n","\n",StringComparison.Ordinal).Replace("\nRequest only","\r\nRequest only")})
            Test(!Fits(bad),"body-"+(++i));
        foreach(string bad in new[]{raw.Replace("1234","0234"),raw.Replace("9876","1234"),raw.Replace("9876","0"),
            raw.Replace("targetArmyId","targetCityId"),raw.Replace("\"1234\"","1234"),raw.Replace("\"9876\"","9876"),
            raw.Replace(":2,",":3,"),raw.Replace(":2,",":2.0,"),raw.Replace(":2,",":\"2\","),
            raw.Replace("1234","\\u0031234"),raw+new string(' ',513),
            raw.Replace("}",",\"maxTurns\":2}"),raw.Replace("}",",\"forcedPenultimateTile\":1}")})
            Test(!Fits(text,bad),"args-"+(++i));
        foreach(var mutate in new Action<JsonNode>[]{
            z=>z["TargetKey"]="battle_preview:9876",z=>z["ReceiptId"]="receipt",z=>z["Observation"]=new JsonObject(),
            z=>z.AsObject().Remove("ReceiptId"),z=>z.AsObject().Remove("Observation"),
            z=>z["ToolCallId"]="",z=>z["OrderRows"]=1,z=>z["VerifiedActions"]=1,z=>z["Succeeded"]=true,
            z=>z["IsEndTurnGate"]=true,z=>z["PendingVerification"]=true,z=>z["ErrorCode"]="Other",
            z=>z["Delivery"]!["ReturnedObservation"]=19,z=>z["Delivery"]!["InputFrame"]=21,
            z=>z["Delivery"]!["ReturnedCapturedAtUtc"]=stamp.Replace("+00:00","+01:00"),
            z=>z["Delivery"]!["BodyChars"]=core.Length,z=>z["Delivery"]!["BodySha256"]=Digest(core),
            z=>z["Delivery"]!["OrderText"]=new JsonObject(),z=>z["Delivery"]!["PanelAlert"]=new JsonObject(),
            z=>z["Delivery"]!["MovementAlert"]=new JsonObject()})
            Test(BoundPreviewOrder(edit(tool,mutate),text)!=ArmyWarningOnly,"ticket-"+(++i));

        J Call(int seq,int r)=>Data(new{CallSequence=seq,Turn=32,EmpireIndex=1,Round=r,SubPhaseIndex=1,
            PhaseKind="Interactive",CallIndexWithinTurn=r,RequestedModel="fixture",ServedModel="fixture",
            WireMatches=true,StreamRequested=false,SseChunkCount=0,Succeeded=true,ParseSucceeded=true,HttpStatusCode=200});
        var source=Call(11,2);var next=Call(13,3);
        J[] batch=Enumerable.Range(1,6).Select(k=>k==5?tool:Data(new{ToolName="map_hex",ToolCallId="read"+k,
            ArgumentsJson="{\"x\":"+k+",\"y\":1}"})).ToArray();
        object Echo(J x)=>new{id=x.S("ToolCallId"),type="function",function=new{name=x.S("ToolName"),arguments=x.S("ArgumentsJson")}};
        var rows=new List<object>{new{role="assistant",tool_calls=batch.Select(Echo).ToArray()}};
        rows.AddRange(batch.Select(x=>new{role="tool",tool_call_id=x.S("ToolCallId"),content=x.Equals(tool)?text:"ok"}));
        var doc=Data(new{messages=rows});
        int Receive(J d,J c)=>ArmyAdviceReceiver(source,c,[source,c],d,batch,tool,text);
        int received=Receive(doc,next);
        Test(received==13,"slot-five");
        foreach(var mutate in new Action<JsonNode>[]{
            z=>z["messages"]![5]!["content"]=text+"\n\nextra",z=>z["messages"]![5]!["content"]=core,
            z=>z["messages"]![5]!["tool_call_id"]="read3",z=>z["messages"]![6]!["tool_call_id"]="read5",
            z=>z["messages"]![0]!["tool_calls"]![4]!["function"]!["arguments"]=raw.Replace("9876","9877"),
            z=>z["messages"]![0]!["tool_calls"]![4]!["function"]!["name"]="attack"})
            Test(Receive(edit(doc,mutate),next)==0,"echo-"+(++i));
        foreach(var mutate in new Action<JsonNode>[]{
            z=>z["EmpireIndex"]=0,z=>z["Turn"]=33,z=>z["Round"]=4,z=>z["CallIndexWithinTurn"]=4,
            z=>z["PhaseKind"]="WakeUp",z=>z["SubPhaseIndex"]=2,z=>z["WireMatches"]=false})
            Test(Receive(doc,edit(next,mutate))==0,"next-"+(++i));
        foreach(int mask in new[]{0,1,2,3,7}){
            var trial=new Trial(new TransitControl([],batch));
            if((mask&1)!=0)trial.transitProviders.Add(11);
            if((mask&2)!=0)trial.transitProviders.Add(13);
            trial.CheckPreviewLabels(tool,text,null,mask==7?0:received);
            bool deferred=trial.checks.Count==0;
            trial.CompleteArmyAdvice();trial.CompleteArmyAdvice();
            Test(deferred && trial.checks is [{Stage:"PreviewOrderBoundary",Key:ArmyWarningOnly} row] &&
                row.Status==(mask==3?"Match":"Unbound"),"paired-"+mask);
        }
        // Production renderer: three platform line breaks, then the selector's LF;
        // eligibility is also separated with an LF, even on Windows.
        string Direct(string result,string nl,bool city=false)
        {
            string[] l=lf.Split('\n');
            bool stale=result is "Stale" or "Unavailable";
            string verdict=stale?l[1]:"- UnavailableReason=\u0060ApproachUnavailable\u0060. No combat verdict for the requested approach. See the separate direct check.";
            string direct=result switch {
                "Confirmed"=>"Confirmed DirectEngineValid=True DirectIsFinished=False — Direct RequestBattlePreview succeeded at the current position (read-only; omit route fields to view full matchup). No order sent.",
                "EngineInvalid"=>"EngineInvalid DirectEngineValid=False DirectIsFinished=False — Direct RequestBattlePreview returned IsValid=false at the current position. No rejection code was supplied. No order sent.",
                "Stale" or "Unavailable"=>result+" — Direct preview projection unavailable; retry shortly. No order sent.",
                _=>"Finished DirectEngineValid="+(result=="FinishedValid"?"True":"False")+" DirectIsFinished=True — Direct RequestBattlePreview marked this battle finished. No order sent."
            };
            string advice=city?"":"\nThe requested approach has no visible result. Neither a path nor a blocker is established. "+
                (stale?"Refresh the player view before another direct preview.":result=="Confirmed"?
                "An AttackArmy menu check does not validate a route. For an occupied destination, review the tool card option for allowing a foreign army at the endpoint. "+
                "For a direct preview from your current position, omit all route fields. Keep the target visible and refresh the army position before another attempt.":
                "Wait for a change before repeating this direct preview.");
            string end=stale || result=="FinishedValid"?l[7]:l[7].Replace("DirectOrderValid=unknown","DirectOrderValid=unverified");
            return l[0]+nl+verdict+nl+l[2]+nl+l[3]+advice+nl+"[DirectEngagementPreview] Status="+direct+nl+l[6]+"\n"+end;
        }
        const string splitKey="WithheldApproachDirectStatus";
        bool SplitFits(string s,string args=raw)=>BoundPreviewOrder(Tool(s,args),s)==splitKey;
        string cityArgs=raw.Replace("targetArmyId","targetCityId");
        string option=raw.Replace("}",",\"acceptHostileAtDestination\":true}");
        foreach(string status in new[]{"Confirmed","EngineInvalid","Finished","FinishedValid","Stale","Unavailable"}){
            string answer=Direct(status,"\r\n");
            Test(SplitFits(answer) && SplitFits(Direct(status,"\n"),option) && !Fits(answer) &&
                RoutedPreviewAudit(Tool(answer),answer)=="ContradictoryRefusal","signed-split-"+status);
            if(status is not ("Stale" or "Unavailable"))
                Test(SplitFits(Direct(status,"\r\n",true),cityArgs) && !SplitFits(answer,cityArgs) &&
                    !SplitFits(Direct(status,"\n",true)),"city-split-"+status);
        }
        Test(Fits(core,option) && Fits(lf,option.Replace("true","false")) && !Fits(text,option) &&
            !Fits(core,option.Replace("true","1")) && !Fits(core,option.Replace("true","\"true\"")),"typed-option");
        string split=Direct("EngineInvalid","\r\n");
        var splitTool=Tool(split);
        foreach(string bad in new[]{split+"!",split+label,split.Replace("DirectIsFinished=False","DirectIsFinished=True"),
            split.Replace("Wait for a change","Move toward the enemy"),split.Replace("EngineInvalid","Confirmed"),
            split.Replace("GoToOrderValid=unknown","GoToOrderValid=true"),split.Replace("Previewable=unknown","Previewable=true"),
            split.Replace("DirectOrderValid=unverified","DirectOrderValid=true"),split.Replace("Status=Unavailable","Status=Confirmed"),
            split.Replace("check.\r\n","check.\n"),split.Replace("See the separate direct check.","No order sent."),
            split.Replace("for the requested approach. See the separate direct check.","was returned.")})
            Test(!SplitFits(bad),"split-body-"+(++i));
        Test(!SplitFits(split,option.Replace("true","null")) && !SplitFits(split,raw.Replace("9876","1234")) &&
            !SplitFits(split,raw.Replace("}",",\"targetCityId\":\"3\"}")),"split-selector");
        foreach(var change in new Action<JsonNode>[]{
            x=>x["OrderRows"]=1,x=>x["ReceiptId"]="order",x=>x["VerifiedActions"]=1,
            x=>x["Delivery"]!["BodySha256"]=Digest(core),x=>x["Delivery"]!["InputObservation"]=17,
            x=>x["TargetKey"]="battle_preview:9876",x=>x["Succeeded"]=true})
            Test(BoundPreviewOrder(edit(splitTool,change),split)!=splitKey,"split-proof-"+(++i));
        J[] updated=batch.ToArray();updated[4]=splitTool;
        var paired=edit(doc,z=>z["messages"]![5]!["content"]=split);
        int ReadPair(J input)=>ArmyAdviceReceiver(source,next,[source,next],input,updated,splitTool,split);
        int pair=ReadPair(paired);
        Test(pair==13 && ReadPair(doc)==0 &&
            ReadPair(edit(paired,n=>n["messages"]![5]!["content"]=split+"\nSUCCESS: claimed"))==0 &&
            ReadPair(edit(paired,n=>n["messages"]!.AsArray().Add(new JsonObject{{"role","user"}})))==0,"split-tail");
        foreach(string missing in new[]{"LastBatch","NoFollowingRequest","WakeBoundary","RetiredView"}){
            var terminal=new Trial(new TransitControl([],updated));
            terminal.transitProviders.Add(11);terminal.transitProviders.Add(13);
            terminal.CheckPreviewLabels(splitTool,split,missing,pair);
            terminal.CompleteArmyAdvice();
            Test(terminal.checks.Count==1 && terminal.checks[0].Status==missing,"split-"+missing);
        }
        foreach(int mask in new[]{0,1,2,3,7}){
            var tr=new Trial(new TransitControl([],updated));
            if((mask&1)!=0)tr.transitProviders.Add(11);
            if((mask&2)!=0)tr.transitProviders.Add(13);
            tr.CheckPreviewLabels(splitTool,split,null,mask==7?0:pair);
            bool deferred=tr.checks.Count==0;
            tr.CompleteArmyAdvice();
            Test(deferred && tr.checks is [{Stage:"PreviewOrderBoundary",Key:splitKey} proof] &&
                proof.Status==(mask==3?"Match":"Unbound"),"split-receiver-"+mask);
        }
    }
}
