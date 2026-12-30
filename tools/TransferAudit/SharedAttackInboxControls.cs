using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    Trial(TransitControl fixture,J[] providers,J[] index,string gameKey,string loadKey)
        :this(fixture,gameKey,loadKey){calls=providers;views=index;}

    static void SharedAttackInboxControls(Action<bool,string> check,ActionWitness original,J order,J attack,
        SimulationWitness first,SimulationWitness last)
    {
        const string subject="synthetic-title",message="synthetic-inbox-payload";
        string banner=PlayerInboxLine(1);
        var epoch=DateTimeOffset.UnixEpoch;
        J priorLetter=FlagJson(new{Turn=9,TelegramId=1,MailboxLoadId="L",MailboxEmpireIndex=2});
        J letter=FlagJson(new{Turn=10,TelegramId=3,MailboxLoadId="L",MailboxEmpireIndex=2,
            SenderEmpireIndex=1,RecipientEmpireIndex=2,IsPublicBroadcast=false,
            CreatedAtUtc=epoch.AddSeconds(45),Subject=subject,Message=message});
        J View(J source,bool old,bool arena)=>FlagEdit(source,n=>{
            n["Meta"]!["KnownFameStandings"]=new JsonArray(new JsonObject{["EmpireIndex"]=1});
            n["Diplomacy"]=JsonNode.Parse(FlagJson(new{MajorRelations=new[]{
                new{OtherEmpireIndex=1,IsFullyKnown=true,OtherIsAlive=true}}}).GetRawText());
            n["IncomingTelegrams"]=JsonNode.Parse(FlagJson(old?new[]{priorLetter}:new[]{priorLetter,letter}).GetRawText());
            if(old){
                n["Meta"]!["SandboxFrame"]=27;
                n["Meta"]!["SeatObservationSequence"]=60;
                n["Meta"]!["CapturedAtUtc"]=epoch.AddSeconds(20);
            }
            if(!arena)return;
            var f=n["Military"]!["ActiveBattles"]![0]!;
            f["ViewerTurn"]!["VisibleArenaTiles"]!.AsArray().Add(16);
            f["ViewerTurn"]!["BattleSightOnly"]=new JsonArray();
            f["BattleUnits"]![2]!["BattleSightOnly"]=false;
            f["BattleUnits"]![2]!["CombatHealthRatio"]=f["Report"]!["Units"]![2]!["HealthRatio"]!.DeepClone();
            n["Map"]!["ExploredHexTiles"]![2]!["VisibilityState"]="LiveVisible";
        });
        string arg=FlagJson(new{empireId=2,subject,body=message}).GetRawText();
        var send=FlagJson(new{Turn=10,EmpireIndex=1,Round=5,ProviderCallSequence=40,ToolName="send_message",
            ToolCallId="send",ReceiptId="receipt-mail",Succeeded=true,ErrorCode="",OrderRows=1,VerifiedActions=0,
            PendingVerification=false,TimestampUtc=epoch.AddSeconds(50),ArgumentsJson=arg});
        var telegram=FlagJson(new{Turn=10,EmpireIndex=1,Round=5,PhaseKind="Interactive",SubPhaseIndex=1,
            ToolCallId="send",ActionId="send",ReceiptId="receipt-mail",ActionType="send_diplomatic_telegram",
            OrderType="DiplomaticTelegram",OrderResponse="NotGameOrder",Outcome="NotGameOrder",Succeeded=true,
            Parameters=new{recipientEmpireIndex="2",subject,message}});
        J Stage(J v,int seq,string phase,bool prior=false)=>FlagJson(new{Turn=10,Seat=2,Seq=seq,Stage=phase,
            ActionId=prior?"prior":"A",ActionType="battle_tactical",ToolName="battle_command",
            SandboxFrame=v.At("Meta.SandboxFrame").GetInt32(),RelativePath="synthetic-"+seq,Sha256=Digest(v.GetRawText())});

        void Case(string label,bool ok=false)
        {
            J Mutate(J j,string key,Action<JsonNode> edit)=>label==key?FlagEdit(j,edit):j;
            bool arena=label!="sight-only";
            var before=View(original.Before,false,arena);
            var after=View(original.After,false,arena);
            var old=View(original.Before,true,arena);
            old=Mutate(old,"prior-obs",n=>n["Meta"]!["SeatObservationSequence"]=70);
            old=Mutate(old,"prior-time",n=>n["Meta"]!["CapturedAtUtc"]=epoch.AddSeconds(46));
            old=Mutate(old,"prior-load",n=>n["Meta"]!["LoadId"]="other");
            old=Mutate(old,"prior-seat",n=>n["Meta"]!["EmpireIndex"]=3);
            old=Mutate(old,"replayed",n=>n["IncomingTelegrams"]!.AsArray().Add(JsonNode.Parse(letter.GetRawText())));
            old=Mutate(old,"two-new",n=>n["IncomingTelegrams"]=new JsonArray());
            before=Mutate(before,"prior-row-changed",n=>n["IncomingTelegrams"]![0]!["Turn"]=8);
            after=Mutate(after,"returned-changed",n=>n["IncomingTelegrams"]![1]!["Message"]="altered");
            after=Mutate(after,"returned-unavailable",n=>n["UnavailableSections"]=new JsonArray("missing"));
            if(label is "broadcast" or "other-mailbox" or "other-seat" or "old-mail"){
                void Edit(JsonNode n){
                    var item=n["IncomingTelegrams"]![1]!;
                    if(label=="broadcast")item["IsPublicBroadcast"]=true;
                    if(label=="other-mailbox")item["MailboxLoadId"]="other";
                    if(label=="other-seat")item["RecipientEmpireIndex"]=0;
                    if(label=="old-mail")item["CreatedAtUtc"]=epoch.AddSeconds(19);
                }
                before=FlagEdit(before,Edit);after=FlagEdit(after,Edit);
            }
            var left=Stage(before,7,"pre_action");var right=Stage(after,8,"post_settle");
            var prior=Stage(old,2,"post_settle",true);
            if(label=="mixed")prior=FlagEdit(prior,n=>n["Sha256"]=Digest(old.GetRawText()).ToLowerInvariant());
            prior=Mutate(prior,"non-digest",n=>n["Sha256"]=new string('Z',64));
            var sent=Mutate(send,"wrong-send-time",n=>n["TimestampUtc"]=epoch.AddSeconds(61));
            sent=Mutate(sent,"same-call",n=>n["ProviderCallSequence"]=41);
            sent=Mutate(sent,"missing-args",n=>n["ArgumentsJson"]="{");
            sent=Mutate(sent,"failed-send",n=>n["Succeeded"]=false);
            sent=Mutate(sent,"other-message",n=>n["ArgumentsJson"]=arg.Replace(message,"altered"));
            var posted=Mutate(telegram,"ledger-failed",n=>n["Succeeded"]=false);
            posted=Mutate(posted,"unrelated-ledger",n=>n["ReceiptId"]="elsewhere");
            posted=Mutate(posted,"ledger-action",n=>n["ActionId"]="A");
            posted=Mutate(posted,"ledger-body",n=>n["Parameters"]!["message"]="altered");
            posted=Mutate(posted,"ledger-recipient",n=>n["Parameters"]!["recipientEmpireIndex"]="3");
            posted=Mutate(posted,"wrong-order",n=>n["OrderType"]="Other");
            var issuer=MilitaryFixtureCall(40,1,10,5,[sent]);
            issuer=Mutate(issuer,"unbound-provider",n=>n["WireMatches"]=false);
            issuer=Mutate(issuer,"digest",n=>n["ReturnedToolDigests"]![0]=Digest("other"));
            issuer=Mutate(issuer,"passage-inbox-cap",n=>n["OutputCapExceeded"]=true);

            string body=banner+"\n\n"+original.Body;
            body=label switch{
                "wrong-banner"=>PlayerInboxLine(3)+"\n\n"+original.Body,
                "duplicate"=>banner+"\n\n"+body,
                "extra"=>body+"!",
                "newline"=>body.Replace("\n\n","\r\n\r\n"),
                "other-amount"=>body.Replace("0.2.","0.3."),
                "extra-line"=>banner+"\nnot bound\n"+original.Body,
                _=>body};
            var w=original with{Before=before,After=after,Body=body};
            var tool=FlagEdit(attack,n=>{
                n["StateDiffSummary"]=label=="wrong-summary"?"changed":banner;
                n["Delivery"]!["BodyChars"]=body.Length;n["Delivery"]!["BodySha256"]=Digest(body);
            });
            tool=Mutate(tool,"wrong-hash",n=>n["Delivery"]!["BodySha256"]=Digest(original.Body));
            tool=Mutate(tool,"wrong-clock",n=>n["Delivery"]!["InputObservation"]=69);
            // The attack can be followed by unrelated tools within the same request.
            var batch=new List<J>{tool};
            if(label=="mixed")
                for(int k=1;k<=10;k++)batch.Add(FlagJson(new{ToolCallId="more-"+k,ToolName=k==6?"save_notes":"view_panel",
                    ProviderCallSequence=41,Turn=10,EmpireIndex=2,Round=8,ArgumentsJson="{}",OrderRows=k==6?1:0}));
            var src=MilitaryFixtureCall(41,2,10,8,batch.ToArray());var dst=MilitaryFixtureCall(46,2,10,9);
            src=Mutate(src,"passage-source-cap",n=>n["OutputCapExceeded"]=true);
            dst=Mutate(dst,"passage-reader-cap",n=>n["OutputCapExceeded"]=true);
            var index=new List<J>{prior,left,right};
            if(label=="missing-prior")index.RemoveAt(0);
            if(label=="prior-duplicate")index.Insert(1,prior);
            if(label=="wrong-end")index[2]=FlagEdit(right,n=>n["Stage"]="post_accept");
            if(label=="bad-index")index[1]=FlagEdit(left,n=>n["Sha256"]=Digest("wrong"));
            if(label=="out-of-order")index.Reverse();
            if(label=="intervening")index.Insert(1,Stage(old,4,"pre_action",true));
            var ledger=new List<J>{order,posted};var issued=new List<J>(batch){sent};
            if(label=="no-ledger")ledger.RemoveAt(1);
            if(label=="duplicate-ledger")ledger.Add(posted);
            if(label=="duplicate-send")issued.Add(sent);
            var trial=new Trial(new TransitControl(ledger.ToArray(),issued.ToArray()),[src,dst,issuer],index.ToArray(),"G","L");
            trial.directByView[left.S("Sha256")]=first;trial.directByView[right.S("Sha256")]=last;
            trial.revisions[(10,33)]=[first.Snapshot];trial.revisions[(10,36)]=[last.Snapshot];
            trial.CheckBattle(w,w.Primary,true);
            var facts=trial.checks.ToList();
            void Add(string stage,string k,int f=36)=>facts.Add(new(stage,10,2,8,f,k,"Match","1","1"));
            Add("OrderReceipt","battle_tactical",-1);Add("OrderReceipt","battle_tactical.Execution");
            Add("ExecutionPair","battle_tactical");Add("ActionFrames","battle_tactical");
            var rows=facts.ToArray();
            var functions=batch.Select(t=>FlagJson(new{id=t.S("ToolCallId"),type="function",
                function=new{name=t.S("ToolName"),arguments=t.S("ArgumentsJson")}})).ToArray();
            var replies=batch.Select(t=>FlagJson(new{role="tool",tool_call_id=t.S("ToolCallId"),
                content=t.Equals(tool)?body+(label=="unsigned-tail"?" extra":""):"synthetic"})).ToArray();
            var packet=FlagJson(new{messages=new[]{FlagJson(new{role="assistant",tool_calls=functions})}.Concat(replies).ToArray()});
            if(label!="missing-receiver" && ExactOwnEcho(tool,replies[0],functions[0],body))
                trial.JoinReader(tool,src,dst,[src,dst],batch.ToArray(),packet);
            trial.RememberAttempt(order,tool,1,0,1,body,null);
            var target=trial.DirectResult(w,left,right,rows);
            var originalResult=FlagJson(target).GetRawText();
            var originalChecks=FlagJson(trial.checks).GetRawText();
            var gap=ExplainTactical(true,target.Evidence,w.T,w.Seat,w.Parameters,before,after,w.Primary,first,last);
            gap=WithOwnStrike(w,rows,first,last,target.Evidence,gap,trial.revisions);
            J Read(string path,int t,int seat,int frame,string hash,bool compressed){
                if(label=="unreadable")throw new InvalidDataException();
                if(path!="synthetic-2" || t!=10 || seat!=2 || frame!=27 || !hash.Same(Digest(old.GetRawText())) || compressed)
                    throw new InvalidOperationException("Unexpected synthetic witness");
                return old;
            }
            trial.AddMilitaryFixturePassage(src,label!="passage-source");
            var proof=trial.ReadDeliveredOwnIndex(w,order,tool,rows,target,gap,first,last,Read);
            if(proof!=null)trial.pendingOwnIndices.Add((0,proof,new{Diagnostic=gap with{OwnEventIndex=proof}}));
            trial.transitProviders.UnionWith([41,46]);
            if(label!="sender-not-bound")trial.transitProviders.Add(40);
            // Even an earlier sender may be processed after the attacker's entire seat.
            trial.AddMilitaryFixturePassage(dst,label!="passage-reader");
            if(label!="passage-inbox-missing")trial.AddMilitaryFixturePassage(issuer,label!="passage-inbox");
            if(label=="passage-inbox-duplicate")trial.AddMilitaryFixturePassage(issuer);
            if(label.StartsWith("passage-",StringComparison.Ordinal))
                check(proof?.InboxProvider==40 && trial.pendingOwnIndices.Count==1 && trial.transitProviders.Count==3,
                    "OwnIndex.Inbox.Queued."+label);
            trial.CompleteOwnIndices();trial.CompleteOwnIndices();
            var result=FlagJson(trial.tacticalGapNotes.Single()).At("Diagnostic.OwnEventIndex");
            check(ok?result.S("Source")=="SharedNativeReport" && result.I("Issued")==41 && result.I("Received")==46 &&
                result.B("VisibleArenaTilesAtBothEnds") && result.B("SignedPrimaryLine") && result.B("DirectCounterRoseOnce") &&
                result.P("IndependentDefender").ValueKind==JsonValueKind.False &&
                result.P("DirectCredit").ValueKind==JsonValueKind.False && !result.P("InboxProvider").Known() &&
                !result.GetRawText().Contains(subject) && !result.GetRawText().Contains(message):!result.Known(),
                "OwnIndex.Inbox."+label);
            check(originalResult==FlagJson(trial.DirectResultCore(w,left,right,rows)).GetRawText() &&
                originalChecks==FlagJson(trial.checks).GetRawText() &&
                (!ok || target is {State:"Unavailable",Evidence:"NoSameClockContactOwner"}),
                "OwnIndex.Inbox.NoCredit."+label);
        }
        Case("single",true);Case("mixed",true);
        foreach(string label in new[]{"sight-only","prior-obs","prior-time","prior-load","prior-seat","replayed",
            "two-new","prior-row-changed","returned-changed","returned-unavailable","broadcast","other-mailbox",
            "other-seat","old-mail","wrong-send-time","same-call","missing-args","failed-send","other-message",
            "ledger-failed","unrelated-ledger","ledger-action","ledger-body","ledger-recipient","wrong-order",
            "unbound-provider","digest","wrong-banner","duplicate","extra","newline","other-amount","extra-line",
            "wrong-summary","wrong-hash","wrong-clock","missing-prior","prior-duplicate","wrong-end","bad-index","non-digest",
            "out-of-order","intervening","no-ledger","duplicate-ledger","duplicate-send","unreadable",
            "unsigned-tail","missing-receiver","sender-not-bound",
            "passage-source","passage-reader","passage-inbox","passage-source-cap","passage-reader-cap",
            "passage-inbox-cap","passage-inbox-missing","passage-inbox-duplicate"})Case(label);
    }
}
