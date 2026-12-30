using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void ReleasedPanelCases(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        const string old="[Player view T95 E0 F18]\nA\nNo current unit input for this seat. Wait for your own phase before using :unit or tactical orders.";
        const string panel="[Superseded T95 E0 F18. Historical observation only. Use the current controls at F21, or refresh before acting.]\nA\n[Previous phase]";
        const string body="confirmed";
        const string sent=body+"\n\n[T95 E0 turn response 2/80] 79 response(s) left including this one."+
            "\nAt T95 E0 F21, no tactical input is due from you. Continue other actions if needed. "+
            "If finished, use end_turn(summary=\"...\") last with your own nonempty summary. This records your intent. "+
            "The game can ask you for further decisions this turn.";
        J Stamp(string text,int f,int n)=>JsonSerializer.SerializeToElement(new{
            Schema=1,InputFrame=18,InputObservation=27,ReturnedFrame=f,ReturnedObservation=n,
            BodyChars=text.Length,BodySha256=Digest(text)});
        var p=Stamp(old,18,27);var b=Stamp(body,21,32);
        void Case(bool good,string name)=>check(good,"216.release."+name);
        bool Exact(string text=panel,string tail=sent,int turn=95,int seat=0,int response=2,int current=22,decimal? tick=33,
            bool end=true,J? pre=null,J? post=null)=>ReleasedPanelClock(pre??p,text,post??b,tail,turn,seat,response,current,tick,end,out string restored) && restored==old;
        Case(Exact() && Exact(panel+"\r\n") && Exact(current:21,tick:32),"next-frame-independent");
        Case(!Exact(panel+"\n") && !Exact(panel+" ") && !Exact(panel+"\r\n\r\n"),"suffix");
        Case(!Exact(tail:sent.Replace("F21","F22")) && !Exact(panel.Replace("F21","F22")),"resumed-not-issuer");
        Case(!Exact(tail:sent.Replace("confirmed","attempted")) && !Exact(tail:sent.Replace("79 ","78 ")),"tail");
        Case(!Exact(tail:sent.Replace("2/80","2/080")) && !Exact(tail:sent.Replace("2/80","2/1")),"limits");
        Case(!Exact(tail:sent+"\n") && !Exact(tail:sent+sent) && !Exact(tail:sent.Replace("Continue","Act")),"extra");
        Case(!Exact(turn:94) && !Exact(seat:1) && !Exact(response:3) && !Exact(end:false),"scope");
        Case(!Exact(current:20) && !Exact(tick:32) && !Exact(tick:null) && !Exact(current:21,tick:31),"clock");
        Case(!Exact(pre:edit(p,x=>x["InputObservation"]=26)) && !Exact(post:edit(b,x=>x["ReturnedObservation"]=27)),"stamps");
        Case(!Exact(pre:edit(p,x=>x["BodySha256"]=Digest(old+" "))) && !Exact(post:edit(b,x=>x["BodyChars"]=4)),"digests");
        Case(!Exact(post:edit(b,x=>x["InputFrame"]=19)) && !Exact(post:edit(b,x=>x["ReturnedFrame"]=18)),"frames");
        Case(!Exact(pre:edit(p,x=>x["Schema"]=2)) && !Exact(post:edit(b,x=>x["Schema"]=0)),"version");

        var offer=JsonSerializer.SerializeToElement(new{
            UnavailableSections=Array.Empty<string>(),
            Meta=new{Turn=95,EmpireIndex=0,MandatoryTurnBlockers=new[]{new{Category="ActiveBattle",ReferenceId="5064"}}},
            Diplomacy=new{MajorRelations=new[]{new{OtherEmpireIndex=3,PendingAgreementProposition=new{
                Status="Proposed",InitiatorEmpireIndex=3,SignerEmpireIndex=0,TurnProposed=95}}}},
            Military=new{ActiveBattles=new[]{new{BattleGuid=5064,BattleState="ContenderRound",IsFinished=false,
                ViewerTurn=new{EmpireIndex=0,OwnContenderVerified=true,BattleState="ContenderRound"}}}}
        });
        bool Decision(J v)=>PendingDecisions(v,95,0)==new BattleChange(3,5064);
        Case(Decision(offer),"observed-proposal");
        Case(!Decision(edit(offer,x=>x["Meta"]!["EmpireIndex"]=1)) &&
             !Decision(edit(offer,x=>x["Meta"]!["MandatoryTurnBlockers"]![0]!["ReferenceId"]="5065")),"seat-battle");
        Case(!Decision(edit(offer,x=>x["Diplomacy"]!["MajorRelations"]![0]!["PendingAgreementProposition"]!["SignerEmpireIndex"]=3)) &&
             !Decision(edit(offer,x=>x["Diplomacy"]!["MajorRelations"]![0]!["PendingAgreementProposition"]!["TurnProposed"]=96)),"signer-clock");
        Case(!Decision(edit(offer,x=>x["Diplomacy"]!["MajorRelations"]![0]!["PendingAgreementProposition"]!["Status"]="Refused")) &&
             !Decision(edit(offer,x=>x["Military"]!["ActiveBattles"]![0]!["ViewerTurn"]!["OwnContenderVerified"]=false)),"agreement-battle");
        Case(!Decision(edit(offer,x=>x["Military"]!["ActiveBattles"]![0]!["IsFinished"]=true)) &&
             !Decision(edit(offer,x=>x["Military"]!["ActiveBattles"]![0]!["BattleState"]="Deployment")),"finished");
        Case(!Decision(edit(offer,x=>x["UnavailableSections"]=null)) &&
             !Decision(edit(offer,x=>x["Meta"]!["MandatoryTurnBlockers"]![0]!["ReferenceId"]="05064")),"incomplete");
        var initial=JsonSerializer.SerializeToElement(new{ActiveTools=new[]{"research_queue","end_turn"}});
        var active=JsonSerializer.SerializeToElement(new{ActiveTools=new[]{"research_queue","battle_command","end_turn"}});
        var menu=JsonSerializer.SerializeToElement(new{tools=new[]{"research_queue","end_turn","battle_command"}.Select(n=>new{function=new{name=n}})});
        Case(ActiveBattleChanged(initial,active,menu),"added");
        Case(!ActiveBattleChanged(initial,initial,menu) && !ActiveBattleChanged(active,active,menu) &&
             !ActiveBattleChanged(initial,active,edit(menu,x=>x["tools"]![2]!["function"]!["name"]="end_turn")),"menu");
        string alert=body+MountedBattle+"\n\n[T95 E0 turn response 2/80] 79 response(s) left including this one."+
            " Tactical instructions from frames before T95 E0 F21 have expired. Check current controls before acting."+
            " Your observed decisions at frame 21: DiplomaticProposal 3:Agreement:Proposed, ActiveBattle 5064.\n"+
            "Manual input for E0 at T95 F21. Instant resolution and AI delegation are disabled.\n"+
            "battleId=5064, phase=ContenderRound. Inspect view_panel(tab=\"military\",targetId=\"battle:5064\"). Use end_round to finish this phase.";
        bool IsRetired(string s,int peer=3,ulong battleId=5064)=>ReleasedPanelClock(p,panel,b,s,95,0,2,22,33,true,out var back,
           new BattleChange(peer,battleId)) && back==old;
        Case(IsRetired(alert) && !Exact(tail:alert) && !IsRetired(sent),"mixed");
        Case(!IsRetired(alert,2) && !IsRetired(alert,3,5065) && !IsRetired(alert,0),"mixed-identity");
        Case(!IsRetired(alert.Replace("Proposed","Refused")) && !IsRetired(alert.Replace(":Agreement:Proposed","")),"mixed-status");
        Case(!IsRetired(alert.Replace(MountedBattle,"")) && !IsRetired(alert.Replace(MountedBattle,MountedBattle+MountedBattle)),"palette");
        Case(!IsRetired(alert.Replace("E0 at","E1 at")) && !IsRetired(alert.Replace("Manual input","Delegated input")),"manual");
        Case(!IsRetired(alert.Replace("F21","F22")) && !IsRetired(alert.Replace("5064.","5065.")),"mixed-clock");
        J Row(string name,string id,J receipt,bool action)=>JsonSerializer.SerializeToElement(new{
           Turn=95,EmpireIndex=0,Round=1,ProviderCallSequence=3,PendingVerification=false,
           OrderRows=action?1:0,VerifiedActions=action?1:0,ReceiptId=action?"receipt":null,
           ToolName=name,ToolCallId=id,ArgumentsJson="{}",Succeeded=true,Delivery=receipt});
        var a=Row("view_panel","q1",p,false);var read=Row("map_hex","q2",p,false);var op=Row("city_workers","q3",b,true);
        J[] group=[a,read,op];var echo=group.Select(v=>new{id=v.S("ToolCallId"),type="function",function=new{name=v.S("ToolName"),arguments="{}"}}).ToArray();
        J batch=JsonSerializer.SerializeToElement(new{messages=new object[]{
            new{role="assistant",tool_calls=echo},new{role="tool",tool_call_id="q1",content=panel},
            new{role="tool",tool_call_id="q2",content=body},new{role="tool",tool_call_id="q3",content=sent}}});
        bool Bind(J[]? g=null,J? doc=null)=>SameReleasedBatch(g??group,doc??batch,95,0,1,3,a,panel);
        Case(Bind(),"batch");
        Case(!Bind([read,a,op]) && !Bind([a,a,op]) && !Bind([a,op]),"order");
        Case(!Bind([a,edit(read,x=>x["PendingVerification"]=true),op]) &&
             !Bind([a,edit(read,x=>x["OrderRows"]=1),op]),"passive");
        Case(!Bind([a,edit(read,x=>x["Delivery"]!["ReturnedObservation"]=28),op]) &&
             !Bind([a,read,edit(op,x=>x["ReceiptId"]=null)]),"read-and-write");
        Case(!Bind([a,read,edit(op,x=>x["EmpireIndex"]=2)]) &&
             !Bind([a,edit(read,x=>x["ProviderCallSequence"]=17),op]),"routing");
        Case(!Bind(doc:edit(batch,x=>x["messages"]![0]!["tool_calls"]![2]!["function"]!["arguments"]="[]")) &&
             !Bind(doc:edit(batch,x=>x["messages"]![1]!["content"]=panel+" ")),"echo");
        Case(!Bind(doc:edit(batch,x=>x["messages"]![2]!["tool_call_id"]="q1")) &&
             !Bind(doc:edit(batch,x=>x["messages"]![0]!["tool_calls"]![1]!["id"]="q1")),"ids");
    }
}
