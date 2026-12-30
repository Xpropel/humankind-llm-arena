using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void MoveHandoffControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        void C(bool ok,string name)=>check(ok,"MoveHandoff."+name);
        J D(object o)=>JsonSerializer.SerializeToElement(o);
        const int width=76;
        const string group="1699,1777";
        const string rows="\n[Own moves T62, checked at T63 E1 F283]\n"+
            "Army 1699 at (33,22). GoTo active for the same destination. CanFurtherGoToAction=true.\n"+
            "Army 1777 at (32,25). GoTo active for the same destination. CanFurtherGoToAction=true.\n"+
            "Do not repeat move_army to check progress. Check the military panel for the full continue_routes group.\n";
        int Cell(int x,int y)=>x+width*y;
        var time=new TransitClock("121","0.6.20",true,90,DateTimeOffset.UnixEpoch.AddSeconds(100));
        var shared=new RouteRelease(73,81,1,1,318,0,0,0,Digest("advance"),Digest("receipt"));
        MoveHandoff Part(bool second){
            string id=second?"1777":"1699";int n=second?5:2;
            int goal=second?Cell(32,21):Cell(33,20);
            int start=second?Cell(31,29):Cell(31,26),posted=second?Cell(32,25):Cell(33,22);
            int f=second?213:198,g=second?230:213;
            var receipt=new RouteRelease(52,56,second?3:2,4,second?838:685,0,0,0,Digest("action"+id),Digest("receipt"+id));
            var a=new RouteTraceOrder(62,52,f,g,second?68:61,second?75:68,0,0,start,posted,null,goal,n,
                "PostedStillActive",0,true,true,"FullBody",false,receipt,null);
            var b=new RouteTraceOrder(63,73,305,319,100,107,0,0,posted,goal,goal,null,n,
                "LaterAtGoalRouteEnded",0,true,true,"FullBody",true,shared,null);
            var trace=new RouteTraceRow(62,1,52,id,goal,"LaterContinuationEnded","AtTargetEnded",true,true,true,[a,b]);
            return new(trace,new(63,283,"SameRouteActive",posted,goal,BattleLockAtOpening:false),
                time,width,43,Enumerable.Range(second?21:11,n).Select(i=>i.ToString()).ToArray(),
                second?43:41,50,group,Cell(33,22)+","+Cell(32,25),
                Digest("view"+f),Digest("view"+g),Digest("sim"+f),Digest("sim"+g));
        }
        var left=Part(false);var right=Part(true);var b=right.Trace;
        var initial=b.Orders[0];var end=b.Orders[1];var r=initial.Exact!;
        var joined=JoinHandoffs([right,left]);
        C(joined is {Length:2} && joined[0]==left && joined[1]==right,"sorted-intervening-foreign-order");
        if(joined==null)return;
        C(HandoffSuffix(joined)==rows && rows.Length==319 && rows.IndexOf("Army 1777",StringComparison.Ordinal)==128,"invariant-shape");
        C(JoinHandoffs([left])==null && JoinHandoffs([left,right,left])==null,"partial-or-replayed");
        void No(MoveHandoff bad,string name)=>C(JoinHandoffs([left,bad])==null,name);
        void Trace(RouteTraceRow bad,string name)=>No(right with{Trace=bad},name);
        void A(RouteTraceOrder bad,string name)=>Trace(b with{Orders=[bad,end]},name);
        void B(RouteTraceOrder bad,string name)=>Trace(b with{Orders=[initial,bad]},name);
        No(right with{Before=Digest("moved")},"shared-clock-view");
        No(right with{BeforeSim=Digest("other")},"shared-clock-native");
        No(right with{Roster=["11","22","23","24","25"]},"army-member-reuse");
        No(right with{Index=left.Index},"reused-initial");
        No(right with{SharedIndex=51},"different-ledger-row");
        No(right with{Clock=time with{Sequence=91}},"different-observation");
        No(right with{Clock=time with{Empire="122"}},"different-empire");
        No(right with{Clock=time with{Captured=time.Captured.AddTicks(1)}},"different-utc");
        No(right with{Group="1777,1699"},"csv");
        No(right with{Origins=left.Origins+",123"},"extra-origin");
        No(right with{Opening=right.Opening with{BattleLockAtOpening=null}},"unknown-lock");
        No(right with{Opening=right.Opening with{ListedGoal=null}},"inactive");
        No(right with{Opening=right.Opening with{Tile=end.To}},"already-at-opening");
        No(right with{Opening=right.Opening with{Observation="DifferentRoute"}},"redirected");
        Trace(b with{Seat=2},"foreign-seat");
        Trace(b with{Turn=61},"foreign-turn");
        Trace(b with{Target=left.Trace.Target},"same-goal-not-identity");
        Trace(b with{Army=left.Trace.Army},"second-copy");
        Trace(b with{LaterArrival=false},"no-later-endpoint");
        Trace(b with{LaterReceipt=false},"no-later-echo");
        Trace(b with{EveryOrderReceipt=false},"incomplete-echoes");
        Trace(b with{Boundary="NewMoveOrder"},"new-order");
        Trace(b with{Orders=[initial]},"truncated");
        A(initial with{Exact=null},"unsigned");
        A(initial with{InputObservation=69},"bad-reuse");
        A(initial with{Frame=283},"late-source");
        A(initial with{From=initial.To},"no-progress");
        A(initial with{BeforeGoal=initial.AfterGoal},"old-target");
        A(initial with{Exact=r with{Slot=2}},"same-slot");
        A(initial with{Exact=r with{Slot=4}},"intervening-slot");
        A(initial with{Exact=r with{Count=5}},"batch-count");
        A(initial with{Exact=r with{Receiver=57}},"different-receiver");
        A(initial with{Exact=r with{ReceiptSha=shared.ReceiptSha}},"duplicate-receipt");
        A(initial with{Exact=r with{ClockChars=610}},"other-tail");
        A(initial with{Exact=r with{Leading=1}},"extra-prefix");
        B(end with{Exact=shared with{SignedChars=317}},"size");
        B(end with{Exact=shared with{Receiver=83}},"later-call");
        B(end with{Exact=shared with{ActionSha=Digest("other")}},"other-action");
        B(end with{Exact=shared with{ReceiptSha=Digest("other")}},"other-receipt");
        B(end with{AssociationConflict="InterveningSelection"},"ambiguous");
        B(end with{InputObservation=101},"unshared-clock");
        B(end with{To=end.From},"ended-short");
        B(end with{AfterGoal=end.To},"inactive-not-proved");
        B(end with{Fact="MovedStillActive"},"still-moving");
        B(end with{Fact="SameGoalNewOrder"},"reissued");
        MoveHandoff Reindex(MoveHandoff z,int slot){
            var firstStep=z.Trace.Orders[0];var issue=firstStep.Exact!;
            return z with{Trace=z.Trace with{Orders=[firstStep with{Exact=issue with{Slot=slot,Count=2}},z.Trace.Orders[1]]}};
        }
        C(JoinHandoffs([Reindex(left,1),Reindex(right,2)]) is {Length:2},"first-and-terminal-slot");
        var inter=right with{Opening=right.Opening with{Tile=right.Opening.Tile+1},
            Trace=b with{Orders=[initial,end with{From=end.From+1}]},Origins=Cell(33,22)+","+Cell(33,25)};
        var changed=JoinHandoffs([left with{Origins=inter.Origins},inter]);
        C(changed!=null && HandoffSuffix(changed)==rows.Replace("(32,25)","(33,25)"),"new-opening-coordinate");
        C(SameContinuation(joined,[right,left]),"duplicate-group");
        C(SameContinuation(joined,[right with{SharedIndex=77},left]),"same-action-across-groups");

        var actor=D(new{ArmyGuid=1777,OwnerEmpireIndex=1,TileIndex=end.From,Column=32,Row=25,State="Idle",
            IsLocked=false,IsAutoExplore=false,IsRetreating=false,GoToDestinationTileIndex=end.To,GoToDestinationTurn=1,
            OwnCondition=new{HasGoToAction=true,CanFurtherGoToAction=true,OwnRosterVerified=true,IsLockedByBattle=false}});
        bool Live(J j)=>ActiveHandoffArmy(j,1,width,43,end.From,end.To);
        C(Live(actor),"live");
        var ready=edit(actor,q=>q["ArmyGuid"]=1699);
        var extra=edit(actor,q=>q["ArmyGuid"]=2555);
        var idle=edit(extra,q=>{q["OwnCondition"]!["HasGoToAction"]=false;q["OwnCondition"]!["CanFurtherGoToAction"]=false;});
        C(HandoffGroup([actor,idle,ready],1,group),"two-ready-one-idle");
        C(!HandoffGroup([actor,extra,ready],1,group),"third-ready");
        C(!HandoffGroup([actor,ready,ready],1,group),"duplicate-ready");
        C(!HandoffGroup([actor,ready],2,group),"other-group-owner");
        C(!HandoffGroup([actor,ready],1,"1777,1699"),"wrong-csv-order");
        C(!HandoffGroup([actor,ready,edit(idle,q=>q["OwnCondition"]!["HasGoToAction"]=null)],1,group),"unknown-third");
        C(!HandoffGroup([actor,ready,edit(idle,q=>q["OwnCondition"]!["CanFurtherGoToAction"]=true)],1,group),"inactive-contradiction");
        C(!Live(edit(actor,q=>q["Column"]=33)),"wrong-position");
        C(!Live(edit(actor,q=>q["OwnerEmpireIndex"]=2)),"wrong-owner");
        C(!Live(edit(actor,q=>q["GoToDestinationTileIndex"]=end.To-1)),"different-target");
        C(!Live(edit(actor,q=>q["IsRetreating"]=true)),"retreat");
        C(!Live(edit(actor,q=>q["OwnCondition"]!["OwnRosterVerified"]=false)),"roster");
        C(!Live(edit(actor,q=>q["OwnCondition"]!["HasGoToAction"]=false)),"orphan-destination");
        C(!Live(edit(actor,q=>q["OwnCondition"]!["CanFurtherGoToAction"]=false)),"cannot-continue");
        C(!Live(edit(actor,q=>q["OwnCondition"]!["CanFurtherGoToAction"]=null)),"cannot-prove-continue");

        string prefix=new('p',133138);
        const string heading="For continue_routes only. Use the latest complete CanFurtherGoToAction CSV. Live now: T63 E1 F283 ";
        J Doc(string suffix,string csv=group,string sys="instructions"){
            var props=new{armyIds=new{type="string",examples=new[]{csv},
                description=heading+"complete armyIds=\""+csv+"\". Check again after movement."},
                op=new{type="string",examples=new[]{"continue_routes"}}};
            return D(new{model=RelayModel,stream=false,messages=new[]{new{role="system",content=sys},new{role="user",content=prefix+suffix}},
                tools=new[]{new{type="function",function=new{name="army_upkeep",parameters=new{properties=props}}}}});
        }
        var original=Doc(rows);
        var first=D(new{Turn=63,EmpireIndex=1,Round=1,CallSequence=62,CallIndexWithinTurn=1,SubPhaseIndex=1,
            PhaseKind="Interactive",Attempts=1,ContinuationChars=0,PromptChars=prefix.Length,CompactionApplied=false,
            BudgetCheck=new{Enforced=true},RequestedModel=RelayModel,RequestSha256=Digest(original.GetRawText()),
            TimestampUtc=time.Captured.AddSeconds(2).ToString("O"),TotalElapsedMs=1000});
        var wire=new WireMeasure("Bound",FirstUserChars:prefix.Length+rows.Length,ContinuationChars:0);
        HandoffWire Read(J doc){
            var c=edit(first,q=>q["RequestSha256"]=Digest(doc.GetRawText()));
            int n=doc.P("messages")[1].S("content").Length;
            return HandoffText(joined,c,doc,wire with{FirstUserChars=n});
        }
        var yes=Read(original);
        C(yes is {State:"ExactOwnMovesBlock",Menu:"SameCompleteExample",Call:62,BaseChars:133138,UserChars:133457,BlockChars:319},"first-xs");
        var summary=D(HandoffDescription(joined,yes));
        var groupRow=summary.P("Continuation");var army=summary.List("Armies").ToArray();
        C(summary.I("InitialMoveReceipts")==2 && summary.P("InitialArrivalCredit").ValueKind==JsonValueKind.False &&
            groupRow.I("Orders")==1 && groupRow.I("Receipts")==1 && groupRow.I("AtTargetEndedArmies")==2 &&
            groupRow.I("Call")==73 && groupRow.I("Receiver")==81 && army.Length==2 &&
            army[0].P("Issue").I("Slot")==2 && army[1].P("Issue").I("Slot")==3,"one-order-one-receipt");
        C(!summary.GetRawText().Contains("Own moves") && !summary.GetRawText().Contains(shared.ActionSha) &&
            !summary.GetRawText().Contains(shared.ReceiptSha),"no-text-no-identifiers");
        C(Read(Doc(rows,group+",1900")) is {State:"ExactOwnMovesBlock",Menu:"NotEstablished"},"menu-independent");
        void Block(string text,string name)=>C(Read(Doc(text)).State=="ProjectionNotEstablished",name);
        Block(rows.TrimEnd(),"trailing-lf");
        Block(rows+rows,"duplicate");
        Block("other"+rows,"other-prelude");
        Block(rows+"notice","other-trailer");
        Block(rows.Replace("T62","T61"),"wrong-origin-turn");
        Block(rows.Replace("T63","T64"),"wrong-open-turn");
        Block(rows.Replace("E1","E2"),"wrong-seat");
        Block(rows.Replace("F283","F284"),"wrong-frame");
        Block(rows.Replace("(33,22)","(33,20)"),"writes-goal-as-position");
        Block(rows.Replace("1777","1699"),"wrong-army");
        Block(rows.Replace("true.","false."),"negated");
        Block(rows.Replace("do not repeat","repeat",StringComparison.OrdinalIgnoreCase),"omitted-warning");
        Block(rows[0..41]+rows[128..215]+rows[41..128]+rows[215..],"line-order");
        C(Read(Doc(rows,sys:rows)).State=="ProjectionNotEstablished","system-duplicate");
        C(Read(edit(original,q=>q["messages"]![1]!["role"]="assistant")).State=="UnboundEnvelope","wrong-role");
        C(HandoffText(joined,first,Doc(rows.Replace("T63","T64")),wire).State=="UnboundEnvelope","wrong-hash");
        C(HandoffText(joined,first,original,wire with{Binding="JsonOnly"}).State=="UnboundEnvelope","unbound");
        C(HandoffText(joined,first,original,wire with{FirstUserChars=null}).State=="UnboundEnvelope","unknown-size");
        void Fail(Action<JsonNode> editCall,string name)=>C(HandoffText(joined,edit(first,editCall),original,wire).State!="ExactOwnMovesBlock",name);
        Fail(q=>q["Turn"]=62,"same-turn");
        Fail(q=>q["CallSequence"]=56,"receipt-is-not-opening");
        Fail(q=>q["CallSequence"]=74,"after-continuation");
        Fail(q=>q["EmpireIndex"]=2,"other-seat");
        Fail(q=>q["Attempts"]=2,"retried");
        Fail(q=>q["ContinuationChars"]=3,"continued");
        Fail(q=>q["PromptChars"]=133137,"offset");
        Fail(q=>q["PromptChars"]=133457,"in-memory");
        Fail(q=>q["PhaseKind"]="WakeUp","wake");
        Fail(q=>q["CompactionApplied"]=true,"compaction");
        Fail(q=>q["TotalElapsedMs"]=2000,"overlap");
        Fail(q=>q["BudgetCheck"]!["PostflightViolation"]="x","budget");
    }
}
