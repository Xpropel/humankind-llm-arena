using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    static void EnclosedControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit){
        J Row(object x)=>JsonSerializer.SerializeToElement(x);
        string receipt=new string('a',32),key=new string('f',64);
        var q=new PendingFight(147,3,5,97,"3324",6,receipt,"7771");
        var l=new OwnFight(147,3,148,"7861","3324",6,receipt,"Confirmation",true,"7771");var h=l with{Frame=163};
        var src=Row(new{Id=7861,Role="Attacker",State="Confirmation"});
        var lines=new[]{"## Battle 7861 @ (4,3) | State=Confirmation | Round=unknown","Current tactical OwnRole=Attacker"};
        var panel=AttackerPage(src,lines,147,3,6,161,key);
        check(panel!=null && Enclosed(q,[l,h],panel),"99.bounded");
        if(panel==null)return;
        foreach(var p in new[]{panel with{Frame=148},panel with{Frame=163},panel with{Frame=124},panel with{Frame=180},
            panel with{Turn=148},panel with{Seat=1},panel with{Role="Defender"},panel with{Battle="7862"},
            panel with{Round=5},panel with{Digest=""},panel with{State="Deployment"}})
            check(!Enclosed(q,[l,h],p),"99.scope-"+Digest(p.ToString())[..8]);
        foreach(var z in new[]{l with{Bound=false},l with{Target="7770"},l with{Army="3323"},l with{Peer=2},l with{Battle="7862"},
            l with{Receipt=new string('1',32)},l with{State="Deployment"},l with{Seat=1},l with{Frame=165}})
            check(!Enclosed(q,[z,h],panel),"99.receipt-"+Digest(z.ToString())[..8]);
        check(!Enclosed(q,[l,h,l with{Frame=161}],panel) && !Enclosed(q,[l],panel) &&
            !Enclosed(q,[l,h,l with{Frame=148,State="Deployment"}],panel),"99.boundary-only");
        check(AttackerPage(src,[lines[0]],147,3,6,161,key)==null &&
            AttackerPage(src,[..lines,lines[1]],147,3,6,161,key)==null &&
            AttackerPage(src,[lines[0].Replace("7861","7862"),lines[1]],147,3,6,161,key)==null &&
            AttackerPage(src,[lines[0].Replace("Confirmation","Deployment"),lines[1]],147,3,6,161,key)==null,"99.page");
        const string stamp="2026-12-27T04:19:56.5800683Z";
        const string kind="enqueue_construction",order="OrderEnqueueConstructible";
        var sim=Row(new{Seat=3,Frame=125,Battles=new[]{src},Armies=new[]{new{Id=3324,Column=4,Row=3}}});
        var b=new{BattleGuid=7861,AttackerEmpireIndex=3,DefenderEmpireIndex=6,AttackerMainArmyGuid=3324,DefenderMainArmyGuid=7771,
            BattleColumn=4,BattleRow=3,BattleState="Confirmation",IsFinished=false,OwnEngagementReceipt=receipt,
            ViewerTurn=new{EmpireIndex=3,BattleState="Confirmation",OwnContenderVerified=true,ViewerRole="Attacker"}};
        var after=Row(new{Meta=new{SandboxFrame=124,Turn=147,SeatObservationSequence=34,CapturedAtUtc=stamp,GameId="g",LoadId="l",EmpireIndex=3},
            Military=new{ActiveBattles=new[]{b}},UnavailableSections=Array.Empty<string>()});
        var ticket=Row(new{ActionId="command",OrderType=order,ActionType=kind,Succeeded=true,IsTimeout=false,OrderResponse="Valid",PostOrderResponse="Valid",
            PostOrderResponseValue=1,FailureCode=(string?)null,EngineFailureFlags=Array.Empty<string>()});
        string place="`battleId=\"7861\"` @ (4,3)";
        string sides="`Confirmation`, Attacker=E3 (You) vs Defender=Independent People `Visible` (Minor #6, Peaceful=False)";
        string message="SUCCESS: city queue\n- **[LIVE SIMULTANEOUS-TURN ACTIVE BATTLE ALERT]**: **[HARD LOCK | Active Battle]** "+
            place+" (State="+sides+")\n  - Telemetry: "+place+" | State="+sides+", EngagedArmies=[Atk: Army 3324(Str=321) vs Def: Army 7771(Str=175)]";
        J Tool(string s)=>Row(new{ToolName="city_queue",Turn=147,Round=5,EmpireIndex=3,Succeeded=true,
            Delivery=new{Schema=1,ReturnedObservation=34,ReturnedFrame=124,ReturnedCapturedAtUtc=stamp,BodyChars=s.Length,BodySha256=Digest(s)}});
        var w=new ActionWitness(147,3,1,5,124,kind,order,default,default,default,after,message,null){Primary=ticket};
        var t=Tool(message);
        var note=AttachedAlert(w,t,sim);
        var first=l with{Frame=124};
        check(note!=null && BoundNotice(q,[first,l,h],note),"99.actual-notice");
        if(note==null)return;
        check(!BoundNotice(q,[l,h],note) && !BoundNotice(q,[first,l],note with{Target="7780"}) &&
            !BoundNotice(q,[first],note with{Receipt=new string('b',32)}) && !BoundNotice(q,[first],note with{Round=4}),"99.notice-scope");
        foreach(var z in new[]{message+"\n"+message,message.Replace("3324","3320"),message.Replace("7771","7770"),
            message.Replace("Minor #6","Minor #2"),message.Replace("Confirmation","Deployment"),message.Replace("(4,3)","(5,3)"),
            message.Replace("Attacker=E3","Attacker=E1"),message.Replace("7861","7860")})
            check(AttachedAlert(w with{Body=z},Tool(z),sim)==null,"99.notice-"+Digest(z)[..8]);
        foreach(var (label,change) in new (string,Action<JsonNode>)[]{
            ("frame",n=>n["ReturnedFrame"]=110),("obs",n=>n["ReturnedObservation"]=33),
            ("zone",n=>n["ReturnedCapturedAtUtc"]="2026-12-27T04:19:56.5800683"),("stamp",n=>n["ReturnedCapturedAtUtc"]=null),("hash",n=>n["BodySha256"]=key)})
            check(AttachedAlert(w,edit(t,n=>change(n["Delivery"]!)),sim)==null,"99.input-"+label);
        check(AttachedAlert(w,t,edit(sim,n=>n["Armies"]![0]!["Column"]=3))==null &&
            AttachedAlert(w,t,edit(sim,n=>n["Battles"]![0]!["Role"]="Defender"))==null &&
            AttachedAlert(w with{Delivery="Pending"},t,sim)==null && AttachedAlert(w with{After=edit(after,n=>
                n["Military"]!["ActiveBattles"]!.AsArray().Add(JsonSerializer.SerializeToNode(b)))},t,sim)==null,"99.ambiguous");
    }
}