using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void WakeHistoryControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit){
        J V(object x)=>JsonSerializer.SerializeToElement(x);
        void Test(bool ok,string name)=>check(ok,"WakeHistory."+name);
        foreach(int round in new[]{8,9}){
            bool roster=round==8;
            int f=roster?181:194,g=roster?187:200,h=roster?194:207;
            int o=roster?95:99;string stamp(int i)=>DateTimeOffset.UnixEpoch.AddSeconds(i).ToString("O");
            string title=$"[Player view T52 E2 F{f}]";
            string old=$"[Superseded T52 E2 F{f}. Historical observation only. Use the current controls at F{g}, or refresh before acting.]";
            const string plain="You can end this side's round directly with",changed="Previous round control was";
            const string notice=" Your private notes do not close decisions or submit end_turn.";
            string line=plain+" battle_command(battleId=\"4135\",action=\"end_round\").";
            string original=(title+"\n[Panel page 1/1]\n"+line+"\r\n").PadRight(roster?4687:17615,'A');
            string shown=original.Replace(title,old).Replace(plain,changed)+"\r\n";
            string vm=new string('Q',roster?377:378),core="SUCCESS: "+vm;
            string tail=(roster?"\n\n[T52 E2 reply response 9/12] 4":"\n\n[T52 E2 reply response 10/12] 3")+
                $" response(s) left including this one. Tactical instructions from frames before T52 E2 F{g} have expired. Check current controls before acting."+
                $" Your observed decisions at frame {g}: ActiveBattle 4135.\nManual input for E2 at T52 F{g}. Instant resolution and AI delegation are disabled.\n"+
                "battleId=4135, phase=ContenderRound. Inspect view_panel(tab=\"military\",targetId=\"battle:4135\"). Use end_round to finish this phase."+
                (roster?"":notice);
            const string ticket="11111111111111111111111111111111";
            string[] menu=["view_panel","battle_command"];
            var functions=menu.Select(name=>new{type="function",function=new{name}}).ToArray();
            var prior=new{role="tool",name="view_panel",tool_call_id="earlier",content="[Player view T52 E2 F160]\nEarlier page"};
            var source=V(new{tools=functions,messages=new[]{prior}});
            J Row(bool action,bool later){
                string tool=menu[action?1:0],id=(later?"b":"a")+tool,text=action?core:original;
                string args=(action?V(new{battleId="4135",battleUnitId="701",action="attack_unit",x=3,y=2}):
                    V(new{tab="military",targetId=roster?"battle:4135:roster":"battle:4135"})).GetRawText();
                int x=later?h:f,y=!action?x:later?h+6:g,n=later?o+4:o,d=action?n+3:n;
                return V(new{Turn=52,EmpireIndex=2,Round=later?round+1:round,ProviderCallSequence=later?11:10,
                    ToolName=tool,ToolCallId=id,TargetKey=action?"":"military",ReceiptId=action?(later?ticket.Replace('1','2'):ticket):null,
                    OrderRows=action?1:0,VerifiedActions=action?1:0,ArgumentsJson=args,Succeeded=true,PendingVerification=false,IsEndTurnGate=false,
                    Observation=action?new{GameId="g",LoadId="l",Turn=52,EmpireIndex=2,InputFrame=x,ReturnedFrame=y,ActionIds=new[]{id}}:null,
                    Delivery=new{Schema=1,BodyChars=text.Length,BodySha256=Digest(text),InputFrame=x,InputObservation=n,
                        InputCapturedAtUtc=stamp(n),ReturnedFrame=y,ReturnedObservation=d,ReturnedCapturedAtUtc=stamp(d)}});
            }
            J[] batch=[Row(false,false),Row(true,false)],laterBatch=[Row(false,true),Row(true,true)];
            var echo=new{role="assistant",tool_calls=batch.Select(z=>new{id=z.S("ToolCallId"),type="function",
                function=new{name=z.S("ToolName"),arguments=z.S("ArgumentsJson")}}).ToArray()};
            J Reply(string page,string last)=>V(new{tools=functions,messages=new object[]{prior,echo,
                new{role="tool",name="view_panel",tool_call_id="aview_panel",content=page},
                new{role="tool",name="battle_command",tool_call_id="abattle_command",content=last}}});
            var request=Reply(shown,core+tail);
            J Call(int i,J doc,J[] rows)=>V(new{Turn=52,EmpireIndex=2,Round=round+i,CallSequence=10+i,CallIndexWithinTurn=80+round+i,
                PhaseKind="WakeUp",SubPhase=2,SubPhaseIndex=2,CommandCount=1,Succeeded=true,ParseSucceeded=true,HttpStatusCode=200,
                WireMatches=true,StreamRequested=false,SseChunkCount=0,RequestedModel="test",ServedModel="test",RequestSha256=Digest(doc.GetRawText()),
                ActiveTools=menu,ActiveToolCount=menu.Length,ReturnedToolDigests=rows.Select(z=>ToolDigest(z.S("ToolCallId"),z.S("ToolName"),z.S("ArgumentsJson")))});
            var sender=Call(0,source,batch);var recipient=Call(1,request,laterBatch);
            var order=V(new{Turn=52,EmpireIndex=2,Round=round,SubPhase=20+round,SubPhaseIndex=2,PhaseKind="WakeUp",
                ActionId="abattle_command",ToolCallId="abattle_command",ReceiptId=ticket,OrderType="OrderBattleAttack",ActionType="battle_tactical",
                Succeeded=true,IsTimeout=false,OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,Outcome="Applied",
                FailureCode="",EngineFailureFlags=Array.Empty<string>(),VerificationMessage=vm,
                Parameters=new{operation="attack_unit",phase="ContenderRound",battleGuid="4135",battleUnitGuid="701"}});
            WakePage? Read(J? msg=null,J? a=null,J? b=null,J? cmd=null,J? panel=null,J? first=null,J? second=null,J? sale=null,J? before=null)=>
                ReadWakePage(a??sender,b??recipient,before??source,msg??request,[panel??batch[0],cmd??batch[1]],
                    [first??laterBatch[0],second??laterBatch[1]],sale??order,"g","l",80,12);
            var row=Read();
            Test(row!=null && !row.OriginalBodyReceived && row.ReconstructedOriginalDigestMatches && row.InputFrame==f &&
                row.RetiredFrame==g && row.NextFrame==h && row.PresentedChars==shown.Length && row.ReconstructedChars==original.Length &&
                row.CommandChars==core.Length && row.FooterChars==(roster?447:510),"Rewritten"+round);
            int i=0;
            foreach(var page in new[]{original,shown[..^2],shown+"\r\n",shown[..^2]+"\n",shown+" ",shown.Replace(old,title),
                shown.Replace(changed,plain),shown.Replace(changed,changed+" "+changed),shown.Replace("F"+g,"F"+h),
                shown.Replace("T52","T53"),shown.Replace("E2","E3"),shown.Replace("4135","4136"),shown.Replace("AAAA","AAAB")})
                Test(Read(Reply(page,core+tail))==null,"Edit"+round+"."+i++);
            i=0;
            foreach(var footer in new[]{tail+" ",tail.Replace("reply","turn"),tail.Replace("/12","/13"),tail.Replace("F"+g,"F"+h),
                tail.Replace("ActiveBattle 4135","ActiveBattle 7135"),tail.Replace("ContenderRound","Deployment"),
                roster?tail+notice:tail.Replace(notice,""),tail+"\n\n"+tail})
                Test(Read(Reply(shown,core+footer))==null,"Clock"+round+"."+i++);
            if(!roster)continue;
            J Reissued(string value)=>edit(batch[0],n=>{
                n["Delivery"]!["BodyChars"]=value.Length;
                n["Delivery"]!["BodySha256"]=Digest(value);
            });
            foreach(var (authored,received,label) in new[]{
                (line,line.Replace(plain,changed),"TwoRounds"),
                ("No "+"\u0060battle_command\u0060 available (","Previous battle command status (","OtherRewrite"),
                ("[Panel page 2/2]","[Panel page 2/2]","TwoPages")}){
                string reissued=original+"\r\n"+authored;
                Test(Read(Reply(shown+received+"\r\n",core+tail),panel:Reissued(reissued))==null,label);
            }
            Test(Read(Reply(shown,core+" "+tail))==null,"Extra");
            Test(Read(Reply(shown,core.Replace('Q','X')+tail))==null,"Command");
            Test(Read(edit(request,n=>n["messages"]![2]!["tool_call_id"]="abattle_command"))==null,"Order");
            Test(Read(edit(request,n=>n["messages"]![1]!["tool_calls"]![0]!["function"]!["arguments"]="{}"))==null,"Echo");
            Test(Read(edit(request,n=>n["messages"]![0]!["content"]="extra"))==null,"Prior");
            Test(Read(b:edit(recipient,n=>n["SubPhaseIndex"]=3))==null,"Phase");
            Test(Read(b:edit(recipient,n=>n["Round"]=10))==null,"Gap");
            Test(Read(a:edit(sender,n=>n["CallIndexWithinTurn"]=28))==null,"Index");
            Test(Read(a:edit(sender,n=>n["EmpireIndex"]=1))==null,"Seat");
            Test(Read(a:edit(sender,n=>n["CommandCount"]=2))==null,"Multiplicity");
            Test(Read(a:edit(sender,n=>n["ReturnedToolDigests"]![0]=Digest("other")))==null,"Digest");
            Test(Read(panel:edit(batch[0],n=>n["Delivery"]!["BodySha256"]=Digest(shown)))==null,"RewrittenDigest");
            Test(Read(panel:edit(batch[0],n=>n["Delivery"]!["PanelAlert"]=true))==null,"Notice");
            Test(Read(panel:edit(batch[0],n=>n["Delivery"]!["ReturnedObservation"]=96))==null,"PanelClock");
            Test(Read(cmd:edit(batch[1],n=>n["Observation"]!["ActionIds"]![0]="other"))==null,"Ticket");
            Test(Read(cmd:edit(batch[1],n=>n["Delivery"]!["InputCapturedAtUtc"]=stamp(96)))==null,"PostClock");
            Test(Read(second:edit(laterBatch[1],n=>n["Observation"]!["LoadId"]="other"))==null,"NewLoad");
            Test(Read(first:edit(laterBatch[0],n=>n["Delivery"]!["InputFrame"]=187))==null,"Resumption");
            Test(Read(sale:edit(order,n=>n["SubPhase"]=2))==null,"Composite");
            Test(Read(sale:edit(order,n=>n["Parameters"]!["battleGuid"]="4141"))==null,"Battle");
            Test(Read(sale:edit(order,n=>n["VerificationMessage"]=vm+"."))==null,"Signature");
            Test(Read(sale:edit(order,n=>n["ReceiptId"]=ticket.Replace('1','2')))==null,"Receipt");
            if(row==null)continue;
            Check C(string stage,string key,int frame=-1,string state="Match")=>new(stage,52,2,round,frame,key,state,"","");
            Check[] facts=[C("ToolBatch","OneToOne"),C("HistoricalPanel","RetiredAt",f,"UnverifiedRetirement"),
                C("WholeFeedbackBody","view_panel",f,"Mismatch"),C("WholeFeedbackBody","battle_command",g),
                C("ActionFrames","battle_tactical",g),C("ExecutionPair","battle_tactical",g),C("OrderReceipt","battle_tactical.Execution",g),
                ..new[]{"ChosenTool","FeedbackInRequest","ArgumentSchema"}.SelectMany(s=>menu.Select(k=>C(s,k)))];
            Test(WakeChecks(facts,row),"CurrentSlice");
            Test(!WakeChecks([..facts,facts[2]],row),"Conflict");
            Test(!WakeChecks(facts.Where(x=>x.Stage!="ExecutionPair").ToArray(),row),"NoExecution");
            Test(!WakeChecks(facts.Select(x=>x.Status=="Mismatch"?x with{Status="Match"}:x).ToArray(),row),"NoOverride");
        }
    }
}
