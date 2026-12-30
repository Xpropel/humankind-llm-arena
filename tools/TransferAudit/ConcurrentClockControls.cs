using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    static void ConcurrentClockControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        const string first="[Player view T148 E2 F697]\nVisible in this panel";
        const string marked="[Superseded T148 E2 F697. Historical observation only. Use the current controls at F714, or refresh before acting.]\nVisible in this panel";
        const string body="Verified movement";
        const string footer="\n\n[T148 E2 turn response 28/80] 53 response(s) left including this one."+
            " Tactical instructions from frames before T148 E2 F714 have expired. Check current controls before acting.";
        var clock=new InterleavedClock(2,148,697,714,720,147,150,134,139);
        var a=new LinkedTransition(148,1,135,136,714,717,149);
        var b=new LinkedTransition(148,1,137,138,717,720,149);
        var p=JsonSerializer.SerializeToElement(new{Schema=1,InputFrame=697,ReturnedFrame=697,InputObservation=143,
            ReturnedObservation=143,BodyChars=first.Length,BodySha256=Digest(first)});
        var end=JsonSerializer.SerializeToElement(new{Schema=1,InputFrame=697,ReturnedFrame=714,InputObservation=143,
            ReturnedObservation=152,BodyChars=body.Length,BodySha256=Digest(body)});
        bool Validated(string panel=marked,string tail=body+footer,int reply=28,string phase="Interactive",J? front=null,J? back=null)=>
           ReconstructConcurrent(clock,[a,b],front??p,panel,back??end,tail,reply,phase,out string old) && old==first;
        check(Validated() && Validated(marked+"\r\n"),"143.anchor");
        string deploy=body+footer+
           " Your observed decisions at frame 714: ActiveBattle 7996.\nManual input for E2 at T148 F714. "+
           "Instant resolution and AI delegation are disabled.\nbattleId=7996, phase=Deployment. "+
           "Inspect view_panel(tab=\"military\",targetId=\"battle:7996\"). Use end_deployment to finish this phase.";
        bool Deploy(string tail,ulong id=7996)=>ReconstructConcurrent(clock,[a,b],p,marked,end,tail,28,"Interactive",out var old,id) && old==first;
        check(Deploy(deploy),"143.deployment");
        foreach(string part in new[]{"Deployment","end_deployment","714","E2","battleId=7996","battle:7996","80","ActiveBattle 7996","Manual input"})
            check(!Deploy(deploy.Replace(part,"changed")),"143.deployment-"+part);
        check(!Deploy(deploy,6997) && !Deploy(deploy,0) && !Deploy(body+footer) && !Validated(tail:deploy),"143.deploy-requires-proof");
        int i=0;
        foreach(var c in new[]{clock with{Seat=-1},clock with{Turn=0},clock with{Open=714},clock with{Sent=720},
            clock with{Resumed=721},clock with{First=0},clock with{Next=149},clock with{PostSeq=133},clock with{PreSeq=140}})
            check(!ContiguousOtherSeat(c,[a,b]),"143.clock-"+i++);
        foreach(var step in new[]{a with{Seat=2},a with{Seat=-1},a with{Turn=147},a with{StartFrame=715},a with{EndFrame=716},
           a with{Seq=134},a with{Stop=135},a with{Call=147},a with{Call=150},a with{EndFrame=714}})
            check(!ContiguousOtherSeat(clock,[step,b]),"143.other-"+i++);
        check(!ContiguousOtherSeat(clock,[a]) && !ContiguousOtherSeat(clock,[]) &&
            !ContiguousOtherSeat(clock,[b,a]) && !ContiguousOtherSeat(clock,[a,b with{Call=148}]),"143.missing");
        foreach(var panel in new[]{marked+"x",marked+"\r\n\r\n",marked.Replace("F714","F720"),marked.Replace("T148","T149"),
            marked.Replace("E2","E3"),marked.Replace("Visible","Hidden"),marked.Replace("697","696")})
            check(!Validated(panel),"143.panel-"+i++);
        foreach(var tail in new[]{body+footer.Replace("714","720"),body+footer.Replace("148","147"),body+footer.Replace("E2","E1"),
            body+footer.Replace("53","54"),body+footer+footer,body+footer+"!",body+footer.Replace("28/80","27/80"),"Other"+footer})
            check(!Validated(tail:tail),"143.footer-"+i++);
        check(!Validated(phase:"WakeUp") && !Validated(reply:29),"143.trial");
        foreach(var (key,value) in new (string,int)[]{("InputFrame",714),("ReturnedFrame",698),("Schema",2),("InputObservation",0),("ReturnedObservation",144),("BodyChars",3)})
            check(!Validated(front:edit(p,n=>n[key]=value)),"143.first-"+key);
        foreach(var (key,value) in new (string,int)[]{("InputFrame",696),("ReturnedFrame",720),("Schema",2),("InputObservation",142),("ReturnedObservation",143),("BodyChars",1)})
            check(!Validated(back:edit(end,n=>n[key]=value)),"143.last-"+key);
        check(!Validated(front:edit(p,n=>n["BodySha256"]=Digest(marked))) &&
              !Validated(back:edit(end,n=>n["BodySha256"]=Digest(footer))),"143.hash");
    }
}
