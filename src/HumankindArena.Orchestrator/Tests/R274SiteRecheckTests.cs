using System.Text.Json;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using QueueTool=HumankindArena.Orchestrator.Tools.EditableQueueToolHandler;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunSiteRecheck274(Action<string,Action> run)
    {
        const string item="Extension_Base_Food",tool="city_queue";
        static EmpireCompleteHumanView View()
        {
            var v=ExplicitQueueView(75);
            v.Meta.BridgeVersion="0.6.20";v.Meta.IsAlive=true;v.Meta.Turn=12;v.Meta.EmpireIndex=0;
            v.Meta.EmpireGuid=99;v.Meta.SeatObservationSequence=57;v.Meta.WorldSeed=null;
            v.UnavailableSections.Clear();
            var city=v.Settlements[0];city.Status="City";city.IsAbleToProduce=true;
            var selected=city.AvailableConstructions.Single(a=>a.DefinitionName=="Quarter");
            selected.DefinitionName=item;selected.Category="ExtensionDistrict";
            return v;
        }
        static Dictionary<string,string> Pick(string op="top",string name=item)=>
            new(){["op"]=op,["cityId"]="791",["item"]=name};
        static ToolProcessOutcome Refusal(EmpireCompleteHumanView v,Dictionary<string,string> args,
            bool stale=false,int seat=0,int turn=12)
        {
            var ctx=new ToolSessionContext(turn,seat,new(),null!,null!,null!);
            if(stale)ctx.MarkRefreshFailed();
            var q=v.Settlements[0].ConstructionQueue;
            int count=q.Count;
            var r=new QueueTool().ExecuteAsync(ctx,new(){Name=tool,Id="request"},TurnToolCatalog.AllSpecs[tool],
                args,v,default).GetAwaiter().GetResult();
            Assert(!r.Succeeded && r.AuditedActions.Count==0 && ReferenceEquals(v,r.UpdatedView) &&
                ReferenceEquals(v.Settlements[0].ConstructionQueue,q) && q.Count==count,"Refusal changed a queue.");
            return r;
        }
        run("A missing district site offers a read without asserting any map or candidate",()=>{
            const string help=" Use read-only map_city with the same cityId, previewItem set to this item and compact=true. "+
                "Omit x,y on this read. Follow any next page with unchanged filters. Candidates do not guarantee placement.";
            foreach(var op in new[]{"add","top"}){
                var v=View();var args=Pick(op);
                string old=$"ERROR [MissingCoordinates] cityId=791 {op} request 1/1. No order sent for this request. "+
                    $"Choose x and y for {item} in the city placement preview.";
                var r=Refusal(v,args);
                Assert(r.ErrorCode=="MissingCoordinates" && r.TargetKey=="791" && r.Feedback==old+help,"Incorrect read path.");
                v.Map.ExploredHexTiles.Clear();
                Assert(Refusal(v,args).Feedback==old+help && Refusal(v,args,stale:true).Feedback==old &&
                    Refusal(v,args,turn:13).Feedback==old && Refusal(v,args,seat:1).ErrorCode=="SnapshotUnavailable",
                    "Map contents, stale observation or seat influenced the suggestion.");
            }
            var batch=new Dictionary<string,string>{{"op","add"},{"cityId","791"},
                {"items","[{\"item\":\"Workshop\"},{\"item\":\"Extension_Base_Food\"}]"}};
            var blocked=Refusal(View(),batch);
            Assert(blocked.ErrorCode=="MissingCoordinates" && blocked.Feedback.EndsWith(help,StringComparison.Ordinal) &&
                blocked.Feedback.Contains("request 2/2. No orders sent from this batch (0/2)."),
                "An earlier planned item was treated as a submitted order.");
        });
        run("Coordinate help preserves locks, malformed pairs, separate previews and exact payloads",()=>{
            void Reject(EmpireCompleteHumanView v,Dictionary<string,string> a,string code){
                var r=Refusal(v,a);
                Assert(r.ErrorCode==code && !r.Feedback.Contains("read-only map_city"),"Crossed into "+code);
            }
            foreach(string k in new[]{"x","y"}){
                var a=Pick();a[k]="1";Reject(View(),a,"InvalidArguments");
            }
            var v=View();var district=v.Settlements[0].AvailableConstructions.Single(c=>c.DefinitionName==item);
            district.IsAvailable=false;district.FailureFlags=district.FullFailureFlags="ConstructionInsideBattle";
            Reject(v,Pick(),"ConstructibleLocked");
            district.IsAvailable=true;district.FailureFlags=district.FullFailureFlags="None";
            district.Category="Terraformation";Reject(v,Pick(),"MissingCoordinates");
            district.IsPositionable=null;Reject(v,Pick(),"PlacementUnverified");
            Reject(View(),Pick("start_shared","Temple"),"MissingCoordinates");
            var outside=Pick();outside["x"]="999";outside["y"]="1";Reject(View(),outside,"OutOfBounds");
            foreach(string op in new[]{"add","top"}){
                var args=Pick(op);args["x"]="1";args["y"]="1";
                var cmd=QueueTool.MakeQueuePlan(View(),"site",args,false).Orders.Single();
                Assert(cmd.ActionType=="enqueue_construction" && cmd.Parameters.Count==4 &&
                    cmd.Parameters["atTop"]==(op=="top"?"true":"false") && cmd.Parameters["tileIndex"]=="77" &&
                    cmd.Parameters["constructibleName"]==item && cmd.Parameters["settlementGuid"]=="791","Changed selection.");
            }
            Assert(!QueueTool.MakeQueuePlan(View(),"plain",Pick("top","Workshop"),false)
                .Orders.Single().Parameters.ContainsKey("tileIndex"),"Non-site now requires coordinates.");
        });
        run("The static and personalized schemas explain add and top without requiring x,y for every item",()=>{
            var def=JsonSerializer.SerializeToNode(TurnToolCatalog.AllSpecs[tool].OpenAiDefinition)!.AsObject();
            void Check()
            {
                var fn=def["function"]!;
                var p=fn["parameters"]!;
                var text=fn["description"]!.GetValue<string>();
                Assert(text.Contains("Sites need x,y for add/top.") && text.Contains("top prepends one") &&
                    text.Contains("item(+x,y)") && text.Contains("items=[") && text.Contains("move edits one row") &&
                    p["required"]!.AsArray().Select(x=>x!.GetValue<string>()).SequenceEqual(new[]{"cityId","op"}),
                    "Required fields or placement guidance drifted.");
            }
            Check();
            DynamicActionSchemaPersonalizer.ApplyDynamicSchemas(new List<System.Text.Json.Nodes.JsonObject>{def},View());
            Check();
        });
    }
}
