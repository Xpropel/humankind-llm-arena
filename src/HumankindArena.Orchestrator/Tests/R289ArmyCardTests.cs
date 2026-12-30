using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunArmyCard289(Action<string,Action> run)
    {
        static EmpireCompleteHumanView Frame()
        {
            var v=TacticalView(2);
            v.Meta.BridgeVersion=ArenaRelease.Current;
            v.Meta.IsAlive=true;
            v.Military.ActiveBattles.Clear();
            v.Military.OwnArmies=[
                new(){ArmyGuid=2001,OwnerEmpireIndex=2,Column=0,Row=0,TileIndex=0,
                    UnitsTotalCount=1,Units=[new(){UnitGuid=7}]},
                new(){ArmyGuid=2004,OwnerEmpireIndex=2,Column=1,Row=0,TileIndex=1,
                    UnitsTotalCount=1,Units=[new(){UnitGuid=8}]}];
            v.Military.VisibleForeignArmies.Clear();
            return v;
        }
        static ToolProcessOutcome Read(EmpireCompleteHumanView v,string target,bool reply=false,
            int seat=2,int turn=127,string? page=null)
        {
            var script=new ScriptedObservations();
            using var bridge=new BridgeApiClient(new HttpClient(script){BaseAddress=new Uri("http://127.0.0.1/")});
            var ctx=new ToolSessionContext(turn,seat,new(),bridge,null!,null!){ReplyOnlyGuidance=reply};
            var args=new Dictionary<string,string>{{"tab","military"},{"targetId",target}};
            if(page!=null)args.Add("page",page);
            var result=new InspectionAndMetaToolHandler().ExecuteAsync(ctx,new(){Id="card",Name="view_panel"},
                TurnToolCatalog.AllSpecs["view_panel"],args,v,default).GetAwaiter().GetResult();
            Assert(args["targetId"]==target && script.Requests.Count==0 && result.AuditedActions.Count==0,
                "A roster selection mutated the request, fetched a preview or dispatched an order.");
            return result;
        }
        run("R289 army card resolves the exact owned army without changing the receipt",()=>
        {
            foreach(bool reply in new[]{false,true})
            foreach(string id in new[]{"2001","2004"})
            {
                var v=Frame();
                var exact=Read(v,id,reply);
                var prefix=Read(v,"army:"+id,reply);
                var other=id=="2001"?"2004":"2001";
                Assert(exact.Succeeded && prefix.Succeeded && prefix.Feedback==exact.Feedback &&
                    prefix.Feedback.Contains("Own Army `armyId="+id+"`") &&
                    !prefix.Feedback.Contains("Own Army `armyId="+other+"`"),
                    "The roster alias must return exactly the current own formation card.");
            }
        });
        run("R289 army card keeps invalid pages invalid in strategic and reply reads",()=>
        {
            foreach(bool reply in new[]{false,true})
            {
                var v=Frame();
                var a=Read(v,"2001",reply,page:"999");var b=Read(v,"army:2001",reply,page:"999");
                Assert(!a.Succeeded && !b.Succeeded && a.ErrorCode=="InvalidPage" && a.ErrorCode==b.ErrorCode &&
                    a.Feedback==b.Feedback,"An army selector changed military page checks.");
            }
        });
        run("R289 army card refuses malformed selectors, overflow and unknown IDs",()=>
        {
            foreach(string key in new[]{"army:","army:0","army:02001","army:+2001","army:-2001","army:2001:actions",
                "army: 2001","army:2 001","army:2001\n","army:18446744073709551616","army:9999999"})
            {
                var r=Read(Frame(),key);
                Assert(!r.Succeeded && !r.Feedback.Contains("Own Army ") && !r.Feedback.Contains("TotalStrength="),
                    "Malformed selector exposed a roster or became an overview.");
            }
        });
        run("R289 army card receipt binds the single requested formation",()=>
        {
            var v=Frame();
            const string key="""{"tab":"military","targetId":"army:2001"}""";
            const string body="[Panel input T127 E2 F332]\n- **Own Army \u0060armyId=2001\u0060** @ (0,0) Terr#1";
            static ArmyPanelReading? Capture(string json,string text,EmpireCompleteHumanView v) =>
                ArmyPanelReading.Capture("view_panel",json,text,v,2,127,332);
            Assert(Capture(key,body,v) is {Rows:[{Id:2001}],Ambiguous:0},"No signed roster entry for an owned army.");
            Assert(Capture(key.Replace("army:",""),body,v) is {Rows:[{Id:2001}],Ambiguous:0},
                "The plain numeric request must retain the same proof.");
            foreach(var bad in new[]{key.Replace("2001","2004"),key.Replace("2001","02001"),
                key.Replace("army:2001","2004"),"""{"tab":"military","TargetId":"army:2004","targetId":"army:2001"}""",
                key.Replace("2001","2001:actions"),key.Replace("2001","2001\\u0000"),
                """{"tab":"military","targetId":"army:2004","targetId":"army:2001"}"""})
                Assert(Capture(bad,body,v)==null,"Wrong or ambiguous request was credited as an owned army.");
            Assert(Capture(key,body+"\n"+body.Split('\n')[1],v)==null &&
                Capture(key,body.Replace("2001","2004"),v)==null,"Duplicate or mismatched card.");
        });
        run("R289 army card rejects foreign, duplicate, stale and unavailable inputs",()=>
        {
            void Denied(EmpireCompleteHumanView v,int seat=2,int turn=127)
            {
                var r=Read(v,"army:2001",seat:seat,turn:turn);
                Assert(!r.Succeeded && !r.Feedback.Contains("Own Army ") && !r.Feedback.Contains("TotalStrength="),
                    "An unbound formation was used.");
            }
            Denied(Frame(),seat:1);Denied(Frame(),turn:126);
            var v=Frame();v.Military.OwnArmies[0].OwnerEmpireIndex=3;Denied(v);
            v=Frame();v.Military.OwnArmies[1].ArmyGuid=2001;Denied(v);
            v=Frame();v.Military.VisibleForeignArmies.Add(new(){OwnerEmpireIndex=1,ArmyGuid=2001});
            v.Military.OwnArmies.RemoveAt(0);Denied(v);
            v=Frame();v.Military.VisibleForeignArmies.Add(new(){ArmyGuid=2001,OwnerEmpireIndex=3});Denied(v);
            v=Frame();v.Meta.IsAlive=false;Denied(v);
            v=Frame();v.Meta.LoadId="";Denied(v);
            v=Frame();v.UnavailableSections.Add("Military");Denied(v);
        });
    }
}
