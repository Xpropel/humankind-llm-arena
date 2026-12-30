using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    static void JoinedControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        DeploymentJoinControls(check,edit);
        J Elem(object z)=>JsonSerializer.SerializeToElement(z);
        object V(bool after){
            int pos=after?15:23;var army=new {ArmyGuid=100,OwnerEmpireIndex=2,State=after?"Attacking":"Idle",
                Column=7,Row=pos/8,TileIndex=pos,IsLocked=after,OwnCondition=new {IsLockedByBattle=after},UnitsTotalCount=1,
                Units=new[]{new {UnitGuid=101}}};
            var roster=new List<object>{new {ArmyGuid=11,EmpireIndex=2,BattleUnitGuid=201,UnitGuid=12}};
            if(after)roster.Add(new {ArmyGuid=100,EmpireIndex=2,BattleUnitGuid=202,UnitGuid=101,TileIndex=15,Column=7,Row=1,
                BattleUnitState="Deploying",IsVisibleToViewer=true,IsDead=false,IsUndeployed=true,HealthRatio=1});
            var battle=new {BattleGuid=300,BattleState="ContenderRound",IsFinished=false,CurrentRound=1,MaximumRoundCount=3,
                EmpirePlayingIndex=2,AttackerEmpireIndex=2,DefenderEmpireIndex=0,
                ViewerTurn=new {EmpireIndex=2,CurrentTurn=3,BattleState="ContenderRound",OwnGroupRole="Attacker",ViewerRole="Attacker",
                  OwnContenderVerified=true,PlayerControlEnabled=true,ForceAIControl=false,AutoDeploy=false,OwnReserveQueuesComplete=true,
                  VisibleReinforcementEdges=new[]{15,21},OwnReserves=after?new[]{new {Units=new[]{202},EntryAvailable=true}}:[]},
                Reinforcements=new[]{new {ArmyGuid=100,EmpireIndex=2,TileIndex=pos,Role="Attacker",OwnCandidate=true,IsThirdParty=false,IsVisibleToViewer=true}},
                Report=new {Available=true,SimulationBattleState="ContenderRound",RoundCount=1,Units=roster}};
            return new {Meta=new {WorldWidth=8,WorldHeight=6,SandboxFrame=after?12:10,Turn=4,EmpireIndex=2,IsAlive=true,
                GameId="g",LoadId="h",EmpireGuid=38,SeatObservationSequence=after?9:7,
                CapturedAtUtc=after?"2025-01-01T01:00:01Z":"2025-01-01T01:00:00Z"},UnavailableSections=Array.Empty<string>(),
                Military=new {OwnArmies=new[]{army},ActiveBattles=new[]{battle}}};
        }
        var arg=Elem(new{op="move_reinforce",armyId="100",battleId="300",x=7,y=1,maxTurns=1,acceptDirectTransition=true});
        var p=Elem(new{armyGuid="100",battleGuid="300",tileIndex="15",maxTurns="1",acceptDirectTransition="true"});
        var exact=new JoinedEvidence("100","300","101","202",23,15,8,6,3,1,3,["201"]);
        string key="goto_and_join_battle",order="OrderGoToAndJoinBattle",note=JoinedNote(exact),body="SUCCESS: "+note;
        var r=Elem(new{ActionId="z",Succeeded=true,OutcomeKind=1,IsTimeout=false,ActionType=key,OrderType=order,
            OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,FailureCode="",EngineFailureFlags=Array.Empty<int>(),
            PathResultStatus="Success",VerificationMessage=note});
        var w=new ActionWitness(4,2,1,5,12,key,order,p,arg,Elem(V(false)),Elem(V(true)),body,null){Primary=r};
        var proof=Elem(new{ToolName="army_upkeep",ToolCallId="z",ReceiptId="y",Turn=4,EmpireIndex=2,Round=5,Succeeded=true,
            ProviderCallSequence=10,PendingVerification=false,VerifiedActions=1,OrderRows=1,ArgumentsJson=arg.GetRawText(),
            Delivery=new{Schema=1,InputFrame=10,ReturnedFrame=12,InputObservation=7,ReturnedObservation=9,
             InputCapturedAtUtc="2025-01-01T01:00:00Z",ReturnedCapturedAtUtc="2025-01-01T01:00:01Z",
             BodyChars=body.Length,BodySha256=Digest(body)}});
        void Test(bool yes,string n)=>check(yes,"join."+n);
        var d=JoinedTransition(w);
        Test(d is not null && d.Actor==exact.Actor && d.Member==exact.Member && d.Tile==15 &&
             d.Existing.SequenceEqual(exact.Existing) && JoinedReply(w,proof,d),"bound");
        JsonNode Army(JsonNode x)=>x["Military"]!["OwnArmies"]![0]!;
        JsonNode B(JsonNode x)=>x["Military"]!["ActiveBattles"]![0]!;
        JsonNode T(JsonNode x)=>B(x)["ViewerTurn"]!;
        JsonNode Units(JsonNode x)=>B(x)["Report"]!["Units"]!;
        JsonNode New(JsonNode x)=>Units(x)[1]!;
        void Reject(ActionWitness sample,string label)=>Test(JoinedTransition(sample)==null,label);
        void After(Action<JsonNode> act,string label)=>Reject(w with{After=edit(w.After,act)},label);
        void Before(Action<JsonNode> act,string label)=>Reject(w with{Before=edit(w.Before,act)},label);
        foreach(var k in new[]{"armyId","battleId","maxTurns","acceptDirectTransition","x","y","op"})
            Reject(w with {Args=edit(arg,x=>x[k]=null)},"argument."+k);
        foreach(var k in new[]{"armyGuid","battleGuid","maxTurns","acceptDirectTransition","tileIndex"})
            Reject(w with {Parameters=edit(p,x=>x[k]="4")},"param."+k);
        Reject(w with{Args=edit(arg,x=>x["extra"]=true)},"extra");
        Reject(w with{Primary=edit(r,x=>x["PathResultStatus"]="Fail")},"noPath");
        Reject(w with{Primary=edit(r,x=>x["PostOrderResponse"]="Invalid")},"declined");
        Reject(w with{Primary=edit(r,x=>x["OrderType"]="OrderJoinBattle")},"anotherOrder");
        After(x=>x["Meta"]!["SandboxFrame"]=10,"sameFrame");
        After(x=>x["Meta"]!["SeatObservationSequence"]=7,"sameSample");
        After(x=>x["Meta"]!["GameId"]="x","game");
        After(x=>x["Meta"]!["EmpireGuid"]=88,"empire");
        After(x=>x["Meta"]!["LoadId"]="x","load");
        After(x=>x["Meta"]!["WorldWidth"]=7,"width");
        Before(x=>Army(x)["IsLocked"]=true,"alreadyLocked");
        Before(x=>Army(x)["State"]="Attacking","wrongAction");
        Before(x=>Army(x)["Row"]=1,"standing");
        Before(x=>Units(x)[0]!["ArmyGuid"]=100,"sameActor");
        Before(x=>Units(x)[0]!["UnitGuid"]=101,"sameUnit");
        Before(x=>Units(x)[0]!["BattleUnitGuid"]=202,"sameMember");
        After(x=>Army(x)["OwnCondition"]!["IsLockedByBattle"]=false,"notInBattle");
        After(x=>Army(x)["Units"]![0]!["UnitGuid"]=102,"replacementUnit");
        After(x=>Army(x)["TileIndex"]=14,"differentTarget");
        After(x=>B(x)["DefenderEmpireIndex"]=1,"defender");
        After(x=>B(x)["CurrentRound"]=2,"round");
        After(x=>B(x)["BattleGuid"]=302,"differentBattle");
        After(x=>B(x)["Reinforcements"]![0]!["IsThirdParty"]=true,"thirdParty");
        After(x=>T(x)["OwnReserves"]![0]!["Units"]![0]=201,"differentQueue");
        After(x=>T(x)["OwnReserves"]![0]!["EntryAvailable"]=false,"unavailable");
        After(x=>T(x)["VisibleReinforcementEdges"]![0]=11,"noEdge");
        After(x=>T(x)["ForceAIControl"]=true,"ai");
        After(x=>T(x)["OwnReserveQueuesComplete"]=false,"partial");
        After(x=>New(x)["BattleUnitState"]="Deployed","deployed");
        After(x=>New(x)["IsUndeployed"]=false,"notReserve");
        After(x=>New(x)["IsVisibleToViewer"]=false,"hidden");
        After(x=>New(x)["IsDead"]=true,"dead");
        After(x=>New(x)["UnitGuid"]=100,"differentIdentity");
        After(x=>New(x)["HealthRatio"]=0,"hp");
        After(x=>Units(x).AsArray().Add(New(x).DeepClone()),"duplicate");
        After(x=>Units(x)[0]!["BattleUnitGuid"]=203,"roster");
        bool Candidate(string segment){
            string msg=note+segment,answer="SUCCESS: "+msg;
            var ticket=edit(r,x=>x["VerificationMessage"]=msg);
            var delivery=edit(proof,x=>{x["Delivery"]!["BodyChars"]=answer.Length;x["Delivery"]!["BodySha256"]=Digest(answer);});
            return JoinedReply(w with{Primary=ticket,Body=answer},delivery,exact);
        }
        string detail=JoinedDetail(exact,w.Frame);
        Test(Candidate(detail),"queue-note");
        Test(!Candidate(detail.Replace("202","201")),"wrong-member");
        Test(!Candidate(detail.Replace("7,1","6,1")),"wrong-position");
        Test(!Candidate(detail.Replace("F12","F13")),"wrong-frame");
        Test(!Candidate(detail.Replace("awaiting deployment","fully deployed")),"bad-state");
        Test(!Candidate(detail+detail),"duplicate-note");
        Test(!Candidate(detail+" SUCCESS: deployed"),"multiple");
        Test(!Candidate(detail.Replace("deploy_reserve","end_round")),"wrong-instruction");
        Test(!JoinedReply(w with{Delivery="LastBatch"},proof,exact),"horizon");
        Test(!JoinedReply(w with{Body=body+"."},proof,exact),"tail");
        Test(!JoinedReply(w with{Primary=edit(r,x=>x["VerificationMessage"]=note.Replace("100","101"))},proof,exact),"differentMessage");
        Test(!JoinedReply(w,edit(proof,x=>x["Delivery"]!["InputObservation"]=6),exact),"differentObs");
        Test(!JoinedReply(w,edit(proof,x=>x["ToolCallId"]="xx"),exact),"differentId");
        Test(!JoinedReply(w,edit(proof,x=>x["Delivery"]!["BodySha256"]=Digest("x")),exact),"differentHash");
        SimulationWitness Native(bool after){
            var rows=new List<object>{new {Id=201}};
            if(after)rows.Add(new {Id=202,State="Deploying",Column=7,Row=1,UnitHealth=1000});
            var sim=Elem(new{Seat=2,Frame=after?13:11,Armies=new[]{new{Id=100,Column=7,Row=after?1:2,State=after?"Attacking":"Idle",Units=new[]{101}}},
                Battles=new[]{new {Id=300,State="ContenderRound",Role="Attacker",Round=1,MaxRound=3,
                    Controls=new {Seat=2,Role="Attacker",Turn=3,Acting=true,Automatic=false},Units=rows}}});
            return new(4,2,after?12:10,8,6,1000,sim,Digest(sim.GetRawText()));
        }
        var left=Native(false);var right=Native(true);
        Test(JoinedNative(exact,2,left,right),"native");
        void RejectNative(Action<JsonNode> act,string label)=>Test(!JoinedNative(exact,2,left,right with {Actual=edit(right.Actual,act)}),"native."+label);
        JsonNode Battle(JsonNode x)=>x["Battles"]![0]!;
        JsonNode Unit(JsonNode x)=>Battle(x)["Units"]![1]!;
        RejectNative(x=>x["Seat"]=0,"seat");
        RejectNative(x=>x["Armies"]![0]!["Units"]![0]=103,"differentUnit");
        RejectNative(x=>x["Armies"]![0]!["State"]="Idle","idle");
        RejectNative(x=>Battle(x)["Id"]=301,"battle");
        RejectNative(x=>Battle(x)["Controls"]!["Turn"]=4,"turn");
        RejectNative(x=>Battle(x)["Controls"]!["Automatic"]=true,"automatic");
        RejectNative(x=>Battle(x)["Round"]=2,"round");
        RejectNative(x=>Unit(x)["Id"]=207,"id");
        RejectNative(x=>Unit(x)["State"]="Deployed","state");
        RejectNative(x=>Unit(x)["Column"]=6,"col");
        RejectNative(x=>Unit(x)["UnitHealth"]=999,"health");
        RejectNative(x=>Battle(x)["Units"]!.AsArray().Add(Unit(x).DeepClone()),"duplicate");
    }
}
