using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Based on the synthetic acknowledgement example in ReviewMap37/EndUnit256.
    private enum UnitProofMode { Test }
    Trial(UnitProofMode _){game="G";load="L";id=path=output="fixture";m=default;live=preparation=false;calls=tools=orders=views=[];}
    static J UnitJson(object obj)=>JsonSerializer.SerializeToElement(obj);
    static J UnitEdit(J x,Action<JsonNode> edit){
        var node=JsonNode.Parse(x.GetRawText())!;edit(node);return UnitJson(node);
    }
    sealed record EndRoundSample(ActionWitness W,J Tool,J Row,J Start,J Result);
    static EndRoundSample UnitIntervalSample(){
        const string kind="battle_tactical",order="OrderBattleEndUnitRound",key="unit-end",toolName="battle_command";
        const string left="2026-12-01T09:04:20.0000000Z",right="2026-12-01T09:04:25.0000000Z";
        const int fight=5050,who=5100,seat=1,t=20,r=11,f=206,g=223,tile=1704,x=32,y=22;
        const string begin="ContenderRound",ack="ContenderRoundAcknowledge";
        var p=UnitJson(new{battleGuid="5050",operation="end_unit",battleUnitGuid="5100",battleTurn="0",round="0",phase=begin,
            from="1704",tileIndex="-1",target=""});
        var arg=UnitJson(new{battleId="5050",action="end_unit",battleUnitId="5100"});
        const string message="Battle 5050 verified end_unit. Phase=ContenderRoundAcknowledge, round=1. "+
            "The engine is completing the previous phase. No ack is needed. Refresh the battle panel to see the next decision."+
            "\nOwn observations F206 -> F223: battleUnitId=5100 HP 58.2% -> 5.2%. Other actions may have occurred in this interval.";
        const string text="SUCCESS: "+message;
        var ticket=UnitJson(new{ActionId=key,ActionType=kind,Succeeded=true,IsTimeout=false,OrderType=order,OrderResponse="Valid",
            PostOrderResponse="Valid",PostOrderResponseValue=1,FailureCode="",EngineFailureFlags=Array.Empty<int>(),OutcomeKind=1,
            VerificationMessage=message});
        object Self(bool after)=>new{BattleUnitGuid=who,UnitGuid=112,TileIndex=tile,IsDead=false,IsUndeployed=false,
            IsTurnFinished=false,IsDeployedAndIdle=true,AttackCount=0,MoveAttackCount=0,EndUnitOrderCount=after?1:0};
        object Excerpt(bool after)=>new{UnavailableSections=Array.Empty<int>(),Selections=new[]{new{OwnBattle=new{
            BattleGuid=fight,EmpireIndex=seat,ViewerRole="Defender",OwnGroupRole="Defender",OwnContenderVerified=true,
            BattleState=after?ack:begin,CurrentTurn=0,CurrentRound=after?1:0,IsFinished=false,PlayerControlEnabled=true,RequireManualBattles=true,
            ForceAIControl=false,AutoDeploy=false,OwnActing=after?(bool?)null:true,OwnEndRoundCount=0,OwnActor=Self(after)}}}};
        J View(bool after){
            var mode=after?ack:begin;
            var viewer=new{EmpireIndex=seat,ViewerRole="Defender",OwnGroupRole="Defender",OwnContenderVerified=true,
                BattleState=mode,CurrentTurn=0,PlayerControlEnabled=true,ForceAIControl=false,AutoDeploy=false,RequireManualBattles=true};
            var active=new{EmpireIndex=seat,OwnBattleUnitGuid=who,TileIndex=tile,Column=x,Row=y,State="Deployed",
                IsVisibleToViewer=true,IsDead=false,OwnActionDoneInBattleFlags=after?"HasEndedRound":"HasNotPlayed"};
            var unit=new{EmpireIndex=seat,UnitGuid=112,BattleUnitGuid=who,ArmyGuid=87,DefinitionName="SyntheticMember",
                IsVisibleToViewer=true,IsDead=false,IsUndeployed=false,BattleUnitState="Deployed",TileIndex=tile,Column=x,Row=y,
                HealthRatio=after?.052m:.582m,ViewerTurn=new{IsTurnFinished=false,IsDeployedAndIdle=true,AttackCount=0,
                    MoveAttackCount=0,EndUnitOrderCount=after?1:0,OwnRoundActions=new{EnumType="BattleUnitAction",Names=Array.Empty<string>(),MaskHex="0x0"}}};
            var report=new{Available=true,SimulationBattleState=mode,RoundCount=after?1:0,OwnEndRoundCount=0,Units=new[]{unit}};
            var b=new{BattleGuid=fight,BattleState=mode,CurrentRound=after?1:0,ArenaSize=8,IsFinished=false,AttackerEmpireIndex=2,
                DefenderEmpireIndex=seat,EmpirePlayingIndex=after?-1:seat,ViewerTurn=viewer,Report=report,BattleUnits=new[]{active}};
            return UnitJson(new{Meta=new{GameId="G",LoadId="L",PlayerControl=true,BridgeVersion="0.6.20",WorldWidth=76,WorldHeight=45,
                WorldWrap=true,EmpireIndex=seat,EmpireGuid=110,Turn=t,IsAlive=true,SandboxFrame=after?g:f,SeatObservationSequence=after?38:34,
                CapturedAtUtc=after?right:left},UnavailableSections=Array.Empty<string>(),Economy=new{FixedPointScale=1000},
                Military=new{ActiveBattles=new[]{b}}});
        }
        J Native(bool after){
            int frame=after?g:f;
            var controls=new{Seat=seat,Role="Defender",Turn=0,Acting=after?(bool?)null:true,Automatic=false,EndRoundCount=0};
            var flags=new{Viewer=seat,Battle=fight,Unit=who,Round=0,RoundMask=0,BattleMask=0};
            var member=new{Id=who,Column=x,Row=y,State="Deployed",UnitHealth=after?52:582,Actions=after?null:flags};
            var battle=new{Id=fight,State=after?ack:begin,Role="Defender",Round=after?1:0,Controls=controls,Units=new[]{member}};
            var sim=new{Seat=seat,Frame=frame+1,CommandReadback=1,BattleActionReadback=1,Battles=new[]{battle}};
            return UnitJson(new{Game="G",Load="L",One=1000,Turn=t,DetailSchema=3,Frame=frame,Revision=0,Tiles=76*45,
                CommandReadback=1,BattleActionReadback=1,BeganUtc=after?"2026-12-01T09:04:22Z":"2026-12-01T09:04:18Z",
                Utc=after?"2026-12-01T09:04:23Z":"2026-12-01T09:04:19Z",Seats=new[]{new{Seat=seat,IsAlive=true,Simulation=sim}}});
        }
        var tool=UnitJson(new{ToolName=toolName,ToolCallId="call",ReceiptId="receipt",ProviderCallSequence=26,Turn=t,EmpireIndex=seat,
            Round=r,SubPhaseIndex=1,OrderRows=1,VerifiedActions=1,Succeeded=true,PendingVerification=false,ArgumentsJson=arg.GetRawText(),
            Delivery=new{Schema=1,BodyChars=text.Length,BodySha256=Digest(text),InputFrame=f,ReturnedFrame=g,
                InputObservation=34,ReturnedObservation=38,InputCapturedAtUtc=left,ReturnedCapturedAtUtc=right},
            Observation=new{Turn=t,EmpireIndex=seat,GameId="G",LoadId="L",InputFrame=f,ReturnedFrame=g,
                ActionIds=new[]{key},Input=Excerpt(false),Returned=Excerpt(true)}});
        var row=UnitJson(new{ActionId=key,ActionType=kind,OrderType=order,Outcome="Applied",Parameters=p,ToolCallId="call",ReceiptId="receipt",
            Turn=t,EmpireIndex=seat,Round=r,SubPhaseIndex=1});
        var w=new ActionWitness(t,seat,1,r,g,kind,order,p,arg,View(false),View(true),text,null){Primary=ticket};
        return new(w,tool,row,Native(false),Native(true));
    }
    static (string effect,string feedback,string target,string why) InspectUnitInterval(EndRoundSample c,bool stale=false){
        var x=new Trial(UnitProofMode.Test);var w=c.W;
        if(!x.RegisterSample(c.Start)||!x.RegisterSample(c.Result))return ("-","-","Unavailable","BadClock");
        var first=UnitJson(new{Turn=20,Seat=1,ActionType="battle_tactical",ActionId="unit-end",ToolName="battle_command",Stage="pre_action",
            SandboxFrame=206,Seq=1,Sha256=Digest(w.Before.GetRawText())});
        var last=UnitJson(new{Turn=20,Seat=1,ActionType="battle_tactical",ActionId="unit-end",ToolName="battle_command",Stage="post_settle",
            SandboxFrame=223,Seq=2,Sha256=Digest(w.After.GetRawText())});
        void Add(J record,J index,J v){
            var sim=record.List("Seats").First().P("Simulation");
            x.RegisterDirect(record,sim,v.P("Meta"),index.S("Sha256"),20,1,index.I("SandboxFrame"),1000,"AsOf");
        }
        Add(c.Start,first,w.Before);Add(c.Result,last,w.After);
        if(stale){
            var replacement=UnitEdit(c.Result,z=>{z["Revision"]=1;z["BeganUtc"]="2026-12-01T09:04:24Z";
                z["Utc"]="2026-12-01T09:04:24.5Z";z["Seats"]![0]!["Other"]=1;});
            if(!x.RegisterSample(replacement))throw new ApplicationException("revision");
        }
        foreach(string stage in new[]{"OrderReceipt","ActionFrames","ExecutionPair","OrderReceipt"})
            x.CheckValue(stage,w.T,w.Seat,w.Round,w.Frame,w.Kind,"1","1");
        x.CheckUnitEnd(w,c.Row,c.Tool,0,1);
        var direct=x.DirectResult(w,first,last,x.checks.ToArray());
        return (x.checks.Single(e=>e.Stage=="GameEffect").Status,
            x.checks.SingleOrDefault(e=>e.Stage=="FeedbackFacts")?.Status??"none",direct.State,direct.Evidence);
    }
    static EndRoundSample CurrentEndSample(bool newNotice){
        var f=UnitIntervalSample();
        const string note="Battle 5050 verified end_unit. Phase=ContenderRound, round=0. "+
            "Currently visible opposing unit cells E2 (1,1). Check battle:5050:roster before another unit order.";
        const string selected=" Own battleUnitId=5100 recorded end_unit in round 0. Your side's end_round count stayed at 0.";
        string phrase=newNotice?note+selected:note;
        string body="SUCCESS: "+phrase;
        void Actor(JsonNode u){
            u["IsTurnFinished"]=true;u["IsDeployedAndIdle"]=false;
        }
        J SourceView(J view,bool current)=>UnitEdit(view,n=>{
            var b=n["Military"]!["ActiveBattles"]![0]!;
            var flag=b["BattleUnits"]![0]!;
            flag["CombatHealthRatio"]=.582m;flag["DefinitionName"]="SyntheticMember";
            if(!current)return;
            b["BattleState"]="ContenderRound";b["CurrentRound"]=0;b["EmpirePlayingIndex"]=1;
            b["ViewerTurn"]!["BattleState"]="ContenderRound";
            var rep=b["Report"]!;rep["RoundCount"]=0;rep["SimulationBattleState"]="ContenderRound";
            var actor=rep["Units"]![0]!;actor["HealthRatio"]=.582m;
            var state=actor["ViewerTurn"]!;Actor(state);var mask=state["OwnRoundActions"]!;
            mask["Names"]=new JsonArray("HasEndedRound");mask["MaskHex"]="0x10000";
        });
        var w=f.W with{Before=SourceView(f.W.Before,false),After=SourceView(f.W.After,true),Body=body,
            Primary=UnitEdit(f.W.Primary,n=>n["VerificationMessage"]=phrase)};
        var tool=UnitEdit(f.Tool,n=>{
            var owned=n["Observation"]!["Returned"]!["Selections"]![0]!["OwnBattle"]!;
            owned["BattleState"]="ContenderRound";owned["CurrentRound"]=0;owned["OwnActing"]=true;
            Actor(owned["OwnActor"]!);n["Delivery"]!["BodySha256"]=Digest(body);n["Delivery"]!["BodyChars"]=body.Length;
        });
        var last=UnitEdit(f.Result,n=>{
            var b=n["Seats"]![0]!["Simulation"]!["Battles"]![0]!;
            b["State"]="ContenderRound";b["Round"]=0;b["Controls"]!["Acting"]=true;
            var member=b["Units"]![0]!;member["UnitHealth"]=582;
            member["Actions"]=new JsonObject{["Battle"]=5050,["Unit"]=5100,["Viewer"]=1,["Round"]=0,
                ["RoundMask"]=65536,["BattleMask"]=65536};
        });
        return f with{W=w,Tool=tool,Result=last};
    }
    static void UnitIntervalChecks(Action<bool,string> check){
        void Good(bool result,string test)=>check(result,"end-unit-same-round."+test);
        var ack=UnitIntervalSample();var old=CurrentEndSample(false);var f=CurrentEndSample(true);
        Good(InspectUnitInterval(ack) is ("Match","Match","ContextOnly",_),"ack-remains-context");
        Good(InspectUnitInterval(old) is ("Match","BattleOnly","Match","OwnUnitEndedWhileSideStillActing"),"old-receipt");
        Good(InspectUnitInterval(f) is ("Match","Match","Match","OwnUnitEndedWhileSideStillActing"),"new-selection");
        Good(InspectUnitInterval(f,true).target=="Unavailable","not-latest");
        Good(InspectUnitInterval(f with{Tool=old.Tool}).feedback!="Match","digest");
        Good(InspectUnitInterval(f with{W=f.W with{Delivery="LastBatch"}}).feedback=="LastBatch","no-successor");
        void Reject(string why,Action<JsonNode> change,bool before=false){
            J Edit(J v)=>UnitEdit(v,n=>change(n["Military"]!["ActiveBattles"]![0]!));
            var w=before?f.W with{Before=Edit(f.W.Before)}:f.W with{After=Edit(f.W.After)};
            Good(InspectUnitInterval(f with{W=w}).target!="Match",why);
        }
        Reject("selected-round",b=>b["CurrentRound"]=1);
        Reject("not-our-phase",b=>b["EmpirePlayingIndex"]=2);
        Reject("not-deployed",b=>b["BattleUnits"]![0]!["State"]="Deploying");
        Reject("wrong-tile",b=>b["BattleUnits"]![0]!["TileIndex"]=1705);
        Reject("changed-hp",b=>b["Report"]!["Units"]![0]!["HealthRatio"]=.580m);
        Reject("other-map-hp",b=>b["BattleUnits"]![0]!["CombatHealthRatio"]=.581m);
        Reject("mismatched-definition",b=>b["BattleUnits"]![0]!["DefinitionName"]="other");
        Reject("missing-definition",b=>b["BattleUnits"]![0]!.AsObject().Remove("DefinitionName"));
        Reject("not-ended",b=>b["Report"]!["Units"]![0]!["ViewerTurn"]!["IsTurnFinished"]=false);
        Reject("stale-mask",b=>b["Report"]!["Units"]![0]!["ViewerTurn"]!["OwnRoundActions"]!["MaskHex"]="0x0");
        Reject("wrong-mask",b=>b["BattleUnits"]![0]!["OwnActionDoneInBattleFlags"]="HasNotPlayed");
        Reject("same-unit-attack",b=>b["Report"]!["Units"]![0]!["ViewerTurn"]!["AttackCount"]=1);
        Reject("already-finished",b=>b["Report"]!["Units"]![0]!["ViewerTurn"]!["EndUnitOrderCount"]=1,true);
        Reject("acting-auto",b=>b["ViewerTurn"]!["ForceAIControl"]=true);
        Reject("side-ended",b=>b["Report"]!["OwnEndRoundCount"]=1);
        void Native(string key,Action<JsonNode> change,string status){
            var edited=UnitEdit(f.Result,n=>change(n["Seats"]![0]!["Simulation"]!["Battles"]![0]!));
            Good(InspectUnitInterval(f with{Result=edited}).target==status,key);
        }
        Native("no-native-flag",b=>b["Units"]![0]!["Actions"]=null,"Unavailable");
        Native("different-native-mask",b=>b["Units"]![0]!["Actions"]!["RoundMask"]=0,"Mismatch");
        Native("different-battle-mask",b=>b["Units"]![0]!["Actions"]!["BattleMask"]=0,"Mismatch");
        Native("wrong-native-hp",b=>b["Units"]![0]!["UnitHealth"]=580,"Mismatch");
        Native("different-native-actor",b=>b["Units"]![0]!["Id"]=5101,"Unavailable");
        Native("lost-control",b=>b["Controls"]!["Acting"]=false,"Unavailable");
    }
}
