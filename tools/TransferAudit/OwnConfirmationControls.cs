using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void OwnConfirmationControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        int n=0;
        void Test(bool x)=>check(x,"239.confirmed-deployment."+(++n));
        const string old="2026-12-08T12:07:11Z",current="2026-12-08T12:07:12Z",fresh="2026-12-08T12:07:13Z";
        J Data(object obj)=>JsonSerializer.SerializeToElement(obj);
        J View(bool first){
            string phase=first?"Confirmation":"Deployment";
            var meta=new{Turn=5,EmpireIndex=2,IsAlive=true,GameId="G",LoadId="B",SandboxFrame=first?111:114,
                SeatObservationSequence=first?14:16,CapturedAtUtc=first?old:current};
            var own=new{EmpireIndex=2,BattleState=phase,ViewerRole="Defender",OwnContenderVerified=true,RequireManualBattles=true,
                PlayerControlEnabled=true,ForceAIControl=false,DeploymentReady=false,OwnConfirmationReady=!first,CanConfirmNow=first};
            var battle=new{BattleGuid=911,IsFinished=false,BattleState=phase,Report=new{SimulationBattleState=phase},ViewerTurn=own};
            return Data(new{Meta=meta,Military=new{ActiveBattles=new[]{battle}},UnavailableSections=Array.Empty<string>()});
        }
        var a=View(true);var b=View(false);
        var panel=Data(new{InputFrame=111,ReturnedFrame=111,InputObservation=14,ReturnedObservation=14,
            InputCapturedAtUtc=old,ReturnedCapturedAtUtc=old});
        var action=Data(new{InputFrame=111,ReturnedFrame=114,InputObservation=14,ReturnedObservation=16,
            InputCapturedAtUtc=old,ReturnedCapturedAtUtc=current});
        var next=Data(new{InputFrame=114,InputObservation=17,InputCapturedAtUtc=fresh});
        bool Match(J? pre=null,J? post=null,J? p=null,J? q=null,J? s=null,int t=5,int e=2,ulong id=911)=>
            ConfirmedDeployment(pre??a,post??b,p??panel,q??action,s??next,t,e,id);
        Test(Match());Test(!Match(b,a));Test(!Match(t:4));Test(!Match(e:3));Test(!Match(id:0));Test(!Match(id:912));
        Test(!Match(s:edit(next,x=>x["InputObservation"]=15)));
        Test(!Match(s:edit(next,x=>x["InputCapturedAtUtc"]=old)));
        Test(!Match(s:edit(next,x=>x["InputFrame"]=111)));
        foreach(var key in new[]{"InputObservation","ReturnedObservation","InputFrame","ReturnedFrame",
            "InputCapturedAtUtc","ReturnedCapturedAtUtc"}){
            Test(!Match(p:edit(panel,x=>x[key]=null)));
            Test(!Match(q:edit(action,x=>x[key]=null)));
        }
        JsonNode Battle(JsonNode x)=>x["Military"]!["ActiveBattles"]![0]!;
        foreach(Action<JsonNode> mutation in new Action<JsonNode>[]{
            x=>x["Meta"]!["GameId"]="X",x=>x["Meta"]!["LoadId"]="Y",x=>x["Meta"]!["Turn"]=6,
            x=>x["Meta"]!["IsAlive"]=false,x=>x["Meta"]!["EmpireIndex"]=1,x=>x["Meta"]!["WorldSeed"]=1,
            x=>x["Meta"]!["CapturedAtUtc"]=fresh,x=>x["Meta"]!["SeatObservationSequence"]=17,
            x=>x["Meta"]!["SandboxFrame"]=107,x=>x["UnavailableSections"]!.AsArray().Add("Military"),
            x=>x["Military"]!["ActiveBattles"]!.AsArray().Add(Battle(x).DeepClone()),
            x=>Battle(x)["BattleGuid"]=123,x=>Battle(x)["BattleState"]="Unknown",x=>Battle(x)["IsFinished"]=true,
            x=>Battle(x)["Report"]!["SimulationBattleState"]="Unknown",x=>Battle(x)["ViewerTurn"]!["ViewerRole"]="Attacker"}){
            Test(!Match(pre:edit(a,mutation)));Test(!Match(post:edit(b,mutation)));
        }
        foreach(var name in new[]{"EmpireIndex","BattleState","ViewerRole","OwnContenderVerified","RequireManualBattles",
            "PlayerControlEnabled","ForceAIControl","DeploymentReady","OwnConfirmationReady","CanConfirmNow"}){
            Test(!Match(pre:edit(a,x=>Battle(x)["ViewerTurn"]![name]=null)));
            Test(!Match(post:edit(b,x=>Battle(x)["ViewerTurn"]![name]=null)));
        }
    }
}
