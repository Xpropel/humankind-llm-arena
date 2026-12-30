using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    Trial(TransitControl fixture,string gameKey,string loadKey):this(fixture){game=gameKey;load=loadKey;}

    internal static void SharedAttackIndexControls(Action<bool,string> check)
    {
        void Case(string label,bool expected=false,bool kill=false,int initial=-1){
            var s=FlagFixture(lethal:kill,acknowledge:label=="acknowledgement");
            var w=s.W;
            bool nine=initial>=0;
            J Change(J src,string key,Action<JsonNode> alter)=>label==key?FlagEdit(src,alter):src;
            J View(J v,bool last){
                var result=FlagEdit(v,n=>{
                    var fight=n["Military"]!["ActiveBattles"]![0]!;
                    var turn=fight["ViewerTurn"]!;var units=fight["Report"]!["Units"]!;
                    var cells=n["Map"]!["ExploredHexTiles"]!;
                    var visible=fight["BattleUnits"]!;
                    turn["VisibleArenaTiles"]=new JsonArray(13,14,15);turn["BattleSightOnly"]=new JsonArray(16);
                    cells[2]!["VisibilityState"]="Detected";
                    if(!last || !kill){
                        visible[2]!["State"]="Deployed";visible[2]!["BattleSightOnly"]=true;
                        visible[2]!["DefinitionName"]="SyntheticContact";
                    }
                    if(label=="zero-prefix" || nine)units[0]!["ViewerTurn"]!["AttackCount"]=last?1:0;
                    if(nine){
                        for(int j=1;j<=7;j++){
                            var unit=units[1]!.DeepClone();var active=visible[1]!.DeepClone();
                            unit["BattleUnitGuid"]=39+j;unit["UnitGuid"]=94+j;active["OwnBattleUnitGuid"]=39+j;
                            var cell=cells[0]!.DeepClone();
                            foreach(var row in new[]{unit,active,cell}){row["TileIndex"]=j;row["Column"]=j%7;row["Row"]=j/7;}
                            units.AsArray().Add(unit);visible.AsArray().Add(active);cells.AsArray().Add(cell);
                            turn["VisibleArenaTiles"]!.AsArray().Add(j);
                        }
                        units[1]!["UnitsKilled"]=initial>=5?12:9;
                        for(int j=0;j<initial;j++){
                            int i=j==0?1:j+2;units[i]!["ViewerTurn"]!["AttackCount"]=1;
                            visible[i]!["OwnActionDoneInBattleFlags"]="HasMoved|HasAttacked|HasEndedRound";
                        }
                    }
                    if(!last)return;
                    switch(label){
                    case "false-view":turn["PlayerControlEnabled"]=false;break;
                    case "automatic":turn["AutoDeploy"]=true;break;
                    case "unknown-manual":turn["RequireManualBattles"]=null;break;
                    case "forgot-cell":turn["BattleSightOnly"]=new JsonArray();break;
                    case "battle-only":turn["BattleSightOnly"]=null;break;
                    case "missing-arena":turn["VisibleArenaTiles"]=null;break;
                    case "mixed-sight":turn["VisibleArenaTiles"]!.AsArray().Add(16);break;
                    case "duplicate-sight":turn["BattleSightOnly"]!.AsArray().Add(16);break;
                    case "bad-sight":turn["BattleSightOnly"]!.AsArray().Add(-1);break;
                    case "unrelated-dup":turn["VisibleArenaTiles"]!.AsArray().Add(13);break;
                    case "wrong-column":cells[2]!["Column"]=3;break;
                    case "strategic-label":cells[2]!["VisibilityState"]="LiveVisible";break;
                    case "not-filtered":visible[2]!["BattleSightOnly"]=false;break;
                    case "unit-leak":visible[2]!["OwnBattleUnitGuid"]=48;break;
                    case "unit-claim":visible[2]!["DefinitionName"]="Different";break;
                    case "unexpected-action":units[2]!["CanAttack"]=false;break;
                    case "ambiguous-cell":cells.AsArray().Add(cells[2]!.DeepClone());break;
                    case "fog":n["Map"]!["ExploredHexTiles"]![2]!["VisibilityState"]="ExploredFogged";break;
                    case "owner-switch":units[0]!["EmpireIndex"]=3;break;
                    case "extra-member":units.AsArray().Add(units[1]!.DeepClone());break;
                    case "lost-member":units.AsArray().RemoveAt(1);break;
                    case "duplicate-member":units[1]!["UnitGuid"]=93;break;
                    case "changed-army":units[1]!["ArmyGuid"]=47;break;
                    case "changed-member":units[1]!["UnitGuid"]=97;break;
                    case "no-counter":units[0]!["ViewerTurn"]!["AttackCount"]=null;break;
                    case "own-move-count":units[0]!["ViewerTurn"]!["MoveAttackCount"]=1;break;
                    case "other-move-count":units[1]!["ViewerTurn"]!["MoveAttackCount"]=1;break;
                    case "other-direct-count":units[1]!["ViewerTurn"]!["AttackCount"]=1;break;
                    case "other-kill-count":units[1]!["UnitsKilled"]=1;break;
                    case "other-missing-count":units[1]!["ViewerTurn"]!["MoveAttackCount"]=null;break;
                    case "other-non-visible":units[1]!["IsVisibleToViewer"]=false;break;
                    case "bad-seat-seq":n["Meta"]!["SeatObservationSequence"]=70;break;
                    case "new-load":n["Meta"]!["LoadId"]="N";break;
                    case "mixed-clock":n["Meta"]!["Turn"]=11;break;
                    case "foreign-projection":units[2]!["UnitGuid"]=92;break;
                    case "unseen-contact":units[2]!["IsVisibleToViewer"]=false;break;
                    case "changed-tag":units[2]!["DefinitionName"]="Other";break;
                    case "replacement-at-cell":units.AsArray().Add(JsonNode.Parse(s.W.Before.At("Military.ActiveBattles").EnumerateArray().First().At("Report.Units").EnumerateArray().Last().GetRawText()));break;
                    }
                });
                return result;
            }
            SimulationWitness Native(SimulationWitness witness,bool last){
                var sim=FlagEdit(witness.Actual,n=>{
                    var fight=n["Battles"]![0]!;
                    if(nine){
                        var list=fight["Units"]!.AsArray();
                        for(int j=1;j<=7;j++){
                            var extra=list[1]!.DeepClone();
                            extra["Id"]=39+j;extra["Column"]=j%7;extra["Row"]=j/7;extra["Actions"]!["Unit"]=39+j;
                            list.Add(extra);
                        }
                        for(int j=1;j<=initial;j++)list[j]!["Actions"]!["BattleMask"]=65539;
                    }
                    int count=nine?initial+(last?1:0):label=="zero-prefix"?(last?1:0):(last?2:1);
                    if(label=="absent" || label=="one-end" && !last)return;
                    var m=new JsonObject{["Schema"]=1,["Direct"]=count,["LastOwnActor"]=count==0?0:nine&&!last?39:38};
                    fight["OwnDirectIndex"]=m;
                    if(!last){
                        if(label=="prior-missing-actor")m["LastOwnActor"]=0;
                        if(label=="prior-idle-actor")m["LastOwnActor"]=39;
                        if(label=="prior-zero-drift")m["Direct"]=0;
                        return;
                    }
                    switch(label){
                    case "bad-schema":m["Schema"]=2;break;
                    case "null-entry":fight["OwnDirectIndex"]=null;break;
                    case "extra-member-field":m["Unrelated"]=true;break;
                    case "negative-count":m["Direct"]=-1;break;
                    case "above-cap":m["Direct"]=2049;break;
                    case "flat-count":m["Direct"]=count-1;break;
                    case "double-count":m["Direct"]=count+1;break;
                    case "wrong-actor":m["LastOwnActor"]=39;break;
                    case "actor-string":m["LastOwnActor"]="38";break;
                    case "actor-null":m["LastOwnActor"]=null;break;
                    case "foreign-seat":n["Seat"]=3;break;
                    case "bad-sim-frame":n["Frame"]=36;break;
                    case "auto":fight["Controls"]!["Automatic"]=true;break;
                    case "not-acting":fight["Controls"]!["Acting"]=false;break;
                    case "missing-flags":fight["Units"]![0]!["Actions"]=null;break;
                    case "old-flag":fight["Units"]![0]!["Actions"]!["RoundMask"]=0;break;
                    case "duplicate-battle":n["Battles"]!.AsArray().Add(fight.DeepClone());break;
                    }
                });
                J raw=FlagEdit(witness.Snapshot,n=>{
                    if(label!="different-json" || !last)n["Seats"]![0]!["Simulation"]=JsonNode.Parse(sim.GetRawText());
                    if(!last)return;
                    if(label=="revision")n["Revision"]=1;
                    if(label=="late")n["Utc"]="1970-01-01T00:03:00Z";
                    if(label=="overlap")n["BeganUtc"]="1970-01-01T00:00:01Z";
                });
                return witness with{Actual=sim,Snapshot=raw,NativeSha256=last && label=="wrong-digest"?Digest("bad"):Digest(sim.GetRawText())};
            }
            var a=Native(s.First,false);var b=Native(s.Last,true);
            string line=kill?"Battle 45 recorded the selected target's death during your attack_unit in round 4.":
                "Battle 45 recorded your attack_unit in round 4. The selected contact's native damage ratio for this attack was 0.2. "+
                "Visible HP at (2,2) was 70% at F33 and 50% at F36. The tile may hold a different unit. Check battle:45:roster for current actions.";
            if(label=="inject-text")line+=" More.";
            if(label=="different-hp")line=line.Replace("50%","51%");
            if(label=="missing-caution")line=line.Replace("The tile may hold a different unit. ","");
            string body="SUCCESS: "+line;
            if(label=="wrong-start")body="IGNORED: "+line;
            if(label=="duplicate-line")body+="\n"+line;
            var ticket=FlagEdit(w.Primary,n=>{
                n["VerificationMessage"]=line;
                if(label=="zero-prefix" || nine)n["ObservedTargetImpact"]!["PriorAttackCount"]=0;
                if(label=="missing-event")n["ObservedTargetImpact"]=null;
                if(label=="wrong-action")n["ObservedTargetImpact"]!["ActionId"]="B";
            });
            w=w with{Before=View(w.Before,false),After=View(w.After,true),Body=body,Primary=ticket,Delivery=label=="last-batch"?"LastBatch":null};
            var order=FlagEdit(ticket,n=>{
                n["Turn"]=10;n["EmpireIndex"]=2;n["Round"]=8;n["SubPhaseIndex"]=1;n["ToolCallId"]="A";
                n["ReceiptId"]="receipt";n["Outcome"]="Applied";n["Parameters"]=JsonNode.Parse(w.Parameters.GetRawText());
                if(label=="wrong-tile")n["Parameters"]!["tileIndex"]="17";
                if(label=="mismatched-ticket")n["VerificationMessage"]="Other";
                if(label=="invalid-post")n["PostOrderResponse"]="Invalid";
            });
            J tool=FlagJson(new{ToolName="battle_command",ToolCallId="A",ReceiptId="receipt",ProviderCallSequence=41,
                Turn=10,EmpireIndex=2,Round=8,SubPhaseIndex=1,ArgumentsJson=w.Args.GetRawText(),VerifiedActions=1,OrderRows=1,
                PendingVerification=false,Succeeded=true,Delivery=new{Schema=1,BodyChars=body.Length,BodySha256=Digest(body),
                    InputFrame=33,ReturnedFrame=36,InputObservation=70,ReturnedObservation=71,
                    InputCapturedAtUtc=w.Before.P("Meta").S("CapturedAtUtc"),ReturnedCapturedAtUtc=w.After.P("Meta").S("CapturedAtUtc")}});
            tool=Change(tool,"wrong-seq",n=>n["Delivery"]!["ReturnedObservation"]=72);
            tool=Change(tool,"bad-body-hash",n=>n["Delivery"]!["BodySha256"]=Digest("other"));
            tool=Change(tool,"wrong-time",n=>n["Delivery"]!["InputCapturedAtUtc"]="1970-01-01T00:00:02Z");
            tool=Change(tool,"partial",n=>n["Delivery"]!["BodyChars"]=10);
            tool=Change(tool,"wrong-tool",n=>n["ToolCallId"]="B");
            tool=Change(tool,"wrong-args",n=>n["ArgumentsJson"]="{}");
            tool=Change(tool,"wrong-receipt",n=>n["ReceiptId"]="different");
            tool=Change(tool,"many-orders",n=>n["OrderRows"]=2);
            tool=Change(tool,"no-verification",n=>n["VerifiedActions"]=0);
            tool=Change(tool,"pending",n=>n["PendingVerification"]=true);
            tool=Change(tool,"tool-failure",n=>n["Succeeded"]=false);
            tool=Change(tool,"error",n=>n["ErrorCode"]=false);
            var left=MilitaryFixtureCall(41,2,10,8,[tool]);
            var right=MilitaryFixtureCall(46,2,10,9);
            right=Change(right,"wrong-phase",n=>n["SubPhaseIndex"]=2);
            right=Change(right,"wrong-viewer",n=>n["EmpireIndex"]=3);
            right=Change(right,"wrong-turn",n=>n["Turn"]=11);
            right=Change(right,"failed",n=>n["Succeeded"]=false);
            right=Change(right,"bad-round",n=>n["Round"]=10);
            left=Change(left,"passage-source-cap",n=>n["OutputCapExceeded"]=true);
            right=Change(right,"passage-reader-cap",n=>n["OutputCapExceeded"]=true);
            var trial=new Trial(new TransitControl(label=="reused-order"?[order,order]:[order],label=="reused-tool"?[tool,tool]:[tool]),
                [left,right],[],"G","L");
            var pre=FlagJson(new{Sha256=Digest("first"),SandboxFrame=33});
            var post=FlagJson(new{Sha256=Digest("last"),SandboxFrame=36});
            trial.directByView[pre.S("Sha256")]=a;trial.directByView[post.S("Sha256")]=b;
            trial.revisions[(10,33)]=[a.Snapshot];trial.revisions[(10,36)]=[b.Snapshot];
            if(label=="missing-clock")trial.revisions.Remove((10,36));
            trial.CheckBattle(w,w.Primary,true);
            var rows=trial.checks.ToList();
            void Gate(string stage,string name,int frame=36)=>rows.Add(new(stage,10,2,8,frame,name,"Match","1","1"));
            Gate("OrderReceipt","battle_tactical",-1);Gate("OrderReceipt","battle_tactical.Execution");
            Gate("ExecutionPair","battle_tactical");Gate("ActionFrames","battle_tactical");
            if(label=="no-pair")rows.RemoveAll(r=>r.Stage=="ExecutionPair");
            if(label=="duplicate-feedback")Gate("FeedbackFacts","attack_unit.Message");
            if(label=="no-amount")rows.RemoveAll(r=>r.Key=="attack_unit.Amount");
            if(label=="no-death")rows.RemoveAll(r=>r.Key=="attack_unit.NoDamageClaim");
            var function=FlagJson(new{id="A",type="function",function=new{name="battle_command",arguments=w.Args.GetRawText()}});
            function=Change(function,"bad-function",n=>n["function"]!["name"]="map_route");
            function=Change(function,"echo-arguments",n=>n["function"]!["arguments"]="{}");
            var message=FlagJson(new{role="tool",tool_call_id="A",content=body});
            message=Change(message,"no-echo",n=>n["tool_call_id"]="B");
            message=Change(message,"external-tail",n=>n["content"]=body+"\nextra");
            message=Change(message,"signed-suffix",n=>n["content"]=body+"\r\n");
            J envelope=FlagJson(new{messages=new object[]{new{role="assistant",tool_calls=new[]{function}},message}});
            envelope=Change(envelope,"interrupted",n=>n["messages"]!.AsArray().Insert(1,new JsonObject{["role"]="other"}));
            string[] digests=[ToolDigest("A","battle_command",label=="bad-digest"?"{}":w.Args.GetRawText())];
            if(label!="no-next" && OneToOne([tool],digests) && Binds(tool,10,2,8,digests,["battle_command"]) &&
                ExactOwnEcho(tool,message,function,body))
                trial.JoinReader(tool,left,right,label=="gap"?[left,MilitaryFixtureCall(43,2,10,9),right]:[left,right],[tool],envelope);
            trial.RememberAttempt(order,tool,1,0,1,w.Body,w.Delivery);
            if(label=="duplicated-attempt")trial.RememberAttempt(order,tool,1,0,1,w.Body,w.Delivery);
            if(label!="reader-unverified")trial.transitProviders.Add(46);
            if(label!="sender-unverified")trial.transitProviders.Add(41);
            trial.AddMilitaryFixturePassage(left,label!="passage-source");
            var checks=FlagJson(trial.checks).GetRawText();var evidence=rows.ToArray();
            var legacy=trial.DirectResult(w,pre,post,evidence);
            J Note()=>trial.tacticalGapNotes.Count==0?FlagJson(new{Diagnostic=new{}}):FlagJson(trial.tacticalGapNotes.Single());
            string baseline=Note().GetRawText();
            trial.tacticalGapNotes.Clear();
            var proposed=trial.DirectResult(w,pre,post,evidence,order,tool);
            bool delayed=baseline==Note().GetRawText();
            if(label.StartsWith("passage-",StringComparison.Ordinal))
                check(trial.pendingOwnIndices.Count==1 && trial.transitProviders.Count==2,"OwnIndex.Queued."+label);
            trial.AddMilitaryFixturePassage(right,label!="passage-reader");
            trial.CompleteOwnIndices();trial.CompleteOwnIndices();
            var value=Note();
            var report=value.At("Diagnostic.OwnEventIndex");
            bool verified=report.S("Source")=="SharedNativeReport" && report.I("Issued")==41 && report.I("Received")==46 &&
                report.B("SignedPrimaryLine") && report.B("LastOwnActorBound") && report.B("DirectCounterRoseOnce") &&
                report.B("BattleSightOnlyAtBothEnds") && report.P("StrategicSightGranted").ValueKind==JsonValueKind.False &&
                report.B("QualifiedCellReadings") && report.B("OwnKillCountersUnchanged") && report.B("OwnHealthUnreported") &&
                report.P("IndependentDefender").ValueKind==JsonValueKind.False && report.P("DirectCredit").ValueKind==JsonValueKind.False &&
                report.EnumerateObject().Count()==13;
            check(expected?verified:!report.Known(),"OwnIndex."+label);
            var stripped=FlagEdit(value,n=>n["Diagnostic"]!.AsObject().Remove("OwnEventIndex"));
            check(delayed && stripped.GetRawText()==baseline && FlagJson(legacy).GetRawText()==FlagJson(proposed).GetRawText() &&
                proposed.State!="Match" && checks==FlagJson(trial.checks).GetRawText(),"OwnIndex.Unchanged."+label);
            if(label=="nine-2")SharedAttackInboxControls(check,w,order,tool,a,b);
        }
        Case("impact",true);Case("lethal",false,true);Case("zero-prefix",true);
        foreach(int x in new[]{0,1,2,5,6})Case("nine-"+x,true,false,x);
        foreach(var k in new[]{"acknowledgement","no-death","replacement-at-cell"})Case(k,false,true);
        foreach(var k in new[]{"absent","one-end","wrong-digest","negative-count","above-cap","bad-schema","null-entry",
            "extra-member-field","flat-count","double-count","prior-missing-actor","prior-idle-actor","prior-zero-drift",
            "wrong-actor","actor-string","actor-null","bad-sim-frame","foreign-seat","auto","not-acting","missing-flags",
            "old-flag","duplicate-battle","revision","late","overlap","different-json","missing-clock","false-view",
            "automatic","unknown-manual","forgot-cell","battle-only","missing-arena","mixed-sight","duplicate-sight",
            "bad-sight","strategic-label","not-filtered","unit-leak","unit-claim","unexpected-action","ambiguous-cell","fog","owner-switch","extra-member","lost-member",
            "duplicate-member","changed-army","changed-member","no-counter","own-move-count","other-move-count",
            "other-direct-count","other-kill-count","other-missing-count","other-non-visible","bad-seat-seq","new-load",
            "mixed-clock","foreign-projection","unseen-contact","changed-tag","inject-text","different-hp","missing-caution",
            "wrong-start","duplicate-line","missing-event","wrong-action","wrong-tile","mismatched-ticket","invalid-post",
            "wrong-seq","bad-body-hash","wrong-time","partial","wrong-tool","wrong-args","wrong-receipt","many-orders",
            "no-verification","pending","tool-failure","reused-order","reused-tool","no-pair","duplicate-feedback",
            "no-amount","wrong-phase","wrong-turn","wrong-viewer","failed","bad-round","no-echo","no-next","gap",
            "bad-function","echo-arguments","external-tail","signed-suffix","interrupted","bad-digest","error","unrelated-dup","wrong-column",
            "duplicated-attempt","reader-unverified","sender-unverified","last-batch",
            "passage-source","passage-reader","passage-source-cap","passage-reader-cap"})Case(k);
    }
}
