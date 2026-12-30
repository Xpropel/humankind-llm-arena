using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using Editor = HumankindArena.Orchestrator.Tools.EditableQueueToolHandler;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunInfrastructureBattleMenuTests(Action<string,Action> Run)
    {
        const string flag="ConstructionInsideBattle";
        const string tool="city_queue";
        const string note="IsAbleToProduce=true does not override a battle lock on infrastructure.";
        static string Key(int i)=>"Infrastructure_MenuCheck_"+i;
        static AvailableConstructionDto Row(int i)=>new()
        {
            DefinitionName=Key(i), Category="SettlementImprovement", IsPositionable=false, IsAvailable=false,
            FailureFlags=flag, FullFailureFlags=flag, IsSharedParticipation=false, IsEmpireWideConstruction=false,
            IsArtificialWonder=false, ProviderEmpireIndex=-1
        };
        static EmpireCompleteHumanView View(int id=801,int count=4)
        {
            var v=ExplicitQueueView(304);
            v.Meta.BridgeVersion="0.6.20";v.Meta.IsAlive=true;v.Meta.WorldSeed=null;
            v.Meta.Turn=53;v.Meta.EmpireIndex=1;v.Meta.EmpireGuid=91;v.Meta.SeatObservationSequence=196;
            v.UnavailableSections.Clear();
            v.Settlements=[new(){SettlementGuid=(ulong)id,Status="City",Name="Menu",IsAbleToProduce=true,
                MainTerritoryIndex=3,AttachedTerritoryIndices=[3],ObservedConstructionQueueLength=0,
                AvailableConstructions=Enumerable.Range(0,count).Select(Row).ToList()}];
            v.Map.ExploredTerritories=[new(){TerritoryIndex=3,OwnerEmpireIndex=1,SettlementGuid=(ulong)id}];
            v.Military.ActiveBattles.Clear();
            return v;
        }
        static Dictionary<string,string> Add(int id=801,int count=4)=>new()
        {
            ["cityId"]=id.ToString(), ["op"]="add",
            ["items"]=JsonSerializer.Serialize(Enumerable.Range(0,count).Select(i=>new{item=Key(i)}))
        };
        static ToolProcessOutcome Reject(EmpireCompleteHumanView v, Dictionary<string,string>? args=null,
            int turn=53, int seat=1, bool stale=false)
        {
            var ctx=new ToolSessionContext(turn,seat,new(),null!,null!,null!);
            if (stale) ctx.MarkRefreshFailed();
            var result=new Editor().ExecuteAsync(ctx,new(){Id="menu",Name=tool},
                TurnToolCatalog.AllSpecs[tool],args??Add(),v,default).GetAwaiter().GetResult();
            Assert(!result.Succeeded && result.AuditedActions.Count==0 && ReferenceEquals(result.UpdatedView,v) &&
                v.Settlements[0].ConstructionQueue.Count==0,"Lock advice changed the input or dispatched an order.");
            return result;
        }
        Run("Queue lock uses only the input city's menu and retains the initial rejection",()=>
        {
            foreach(var (id,n) in new[]{(801,4),(1315,4),(1093,2)})
            {
                var v=View(id,n);
                var args=Add(id,n);
                var r=Reject(v,args);
                string existing=$"ERROR [ConstructibleLocked] cityId={id} add request 1/{n}. "+
                    $"No orders sent from this batch (0/{n}). Earlier requests are unchanged. {Key(0)} is unavailable. {flag}";
                Assert(r.ErrorCode=="ConstructibleLocked" && r.TargetKey==id.ToString() &&
                    r.Feedback==existing+$". At F304 the menu shows a battle lock on all {n} requested items despite IsAbleToProduce=true. "+
                    $"Recheck view_panel(tab=\"cities\",targetId=\"{id}:infra:compact\"). Skip locked rows." &&
                    r.Feedback.Length-existing.Length<=180,"Preflight lost its original rejection, count or exact selector.");
                try
                {
                    Editor.MakeQueuePlan(v,"menu",args,false);
                    Assert(false,"Locked catalogue rows reached order creation.");
                }
                catch(Editor.QueueInputException ex)
                {
                    Assert(ex.Message==$"{Key(0)} is unavailable. {flag}","Changed the single-order recheck message.");
                }
            }
        });
        Run("Battle lock in one row cannot establish an untested batch or another city's state",()=>
        {
            for(int i=0;i<10;i++)
            {
                var v=View();var rows=v.Settlements[0].AvailableConstructions;var args=Add();
                switch(i)
                {
                    case 0:rows[1].IsAvailable=true;rows[1].FailureFlags=rows[1].FullFailureFlags="None";break;
                    case 1:rows.RemoveAt(1);v.Settlements.Add(View(802).Settlements[0]);break;
                    case 2:rows.Add(Row(1));break;
                    case 3:rows[1].FullFailureFlags="None";break;
                    case 4:rows[1].ProviderEmpireIndex=3;break;
                    case 5:rows[1].IsPositionable=true;break;
                    case 6:args["items"]=JsonSerializer.Serialize(new[]{new{item=Key(0)},new{item=Key(0)}});break;
                    case 7:rows[1].IsSharedParticipation=true;break;
                    case 8:rows[1].DefinitionName=Key(1).ToLowerInvariant();break;
                    case 9:rows[1].FullFailureFlags=flag+"|MissingTech";break;
                }
                var r=Reject(v,args);
                Assert(r.ErrorCode=="ConstructibleLocked" && r.Feedback.Contains("battle lock on this entry") &&
                    !r.Feedback.Contains("requested items") && !r.Feedback.Contains("802:infra") &&
                    !r.Feedback.Contains("battleId="),"Unbound rows counted together "+i);
            }
            var w=View();var first=w.Settlements[0].AvailableConstructions[0];
            first.IsAvailable=true;first.FailureFlags=first.FullFailureFlags="None";
            var second=Reject(w);
            Assert(second.Feedback.Contains("request 2/4. No orders sent from this batch (0/4)") &&
                second.Feedback.Contains("battle lock on this entry"),"Earlier planned row counted as sent.");
        });
        Run("Only a fresh, unambiguous matching infrastructure refusal gets a menu recheck",()=>
        {
            for(int i=0;i<17;i++)
            {
                var v=View();var c=v.Settlements[0];var row=c.AvailableConstructions[0];
                switch(i)
                {
                    case 0:row.ProviderEmpireIndex=2;break;
                    case 1:row.IsPositionable=null;break;
                    case 2:row.Category="Unit";break;
                    case 3:row.IsArtificialWonder=true;break;
                    case 4:row.FailureFlags="None";break;
                    case 5:row.FullFailureFlags=flag+"|MissingTech";break;
                    case 6:row.IsSharedParticipation=null;break;
                    case 7:c.AvailableConstructions.Add(Row(0));break;
                    case 8:c.IsAbleToProduce=false;break;
                    case 9:v.Meta.SeatObservationSequence=null;break;
                    case 10:v.Meta.BridgeVersion="0.6.19";break;
                    case 11:v.UnavailableSections.Add("Settlements");break;
                    case 12:v.Meta.IsAlive=false;break;
                    case 13:v.Meta.WorldSeed=5;break;
                    case 14:v.Meta.EmpireGuid=0;break;
                    case 15:v.Meta.SandboxFrame=0;break;
                    case 16:row.FailureFlags=row.FullFailureFlags="ConstructionInsideBattleOther";break;
                }
                var r=Reject(v);
                Assert(!r.Feedback.Contains(":infra:compact") && !r.Feedback.Contains("menu shows a battle lock"),
                    "A missing, stale or conflicting field gave new advice "+i);
            }
            foreach(var r in new[]{Reject(View(),turn:52),Reject(View(),seat:2),Reject(View(),stale:true)})
                Assert(!r.Feedback.Contains(":infra:compact"),"A stale or foreign session received advice.");
        });
        Run("Infrastructure order parameters and legal items are unchanged",()=>
        {
            var v=View();var c=v.Settlements[0];
            var args=new Dictionary<string,string>{{"cityId","801"},{"op","top"},{"item",Key(0)}};
            var locked=Reject(v,args);
            Assert(locked.Feedback.Contains("No order sent for this request.") &&
                locked.Feedback.Contains("battle lock on this entry"),"Single top scope drift.");
            foreach(var row in c.AvailableConstructions)
            {
                row.IsAvailable=true;row.FailureFlags=row.FullFailureFlags="None";
            }
            var top=Editor.MakeQueuePlan(v,"menu",args,false).Orders.Single();
            var add=Editor.MakeQueuePlan(v,"menu",Add(),false);
            Assert(top.ActionType=="enqueue_construction" && top.Parameters["atTop"]=="true" &&
                add.Orders.Count==4 && add.Orders.All(x=>x.Parameters["atTop"]=="false") &&
                add.Orders.Select(x=>x.Parameters["constructibleName"]).SequenceEqual(Enumerable.Range(0,4).Select(Key)),
                "The diagnostic changed order identity or position.");
        });
        Run("Locked menu headings preserve pagination, category filtering and map caveats",()=>
        {
            var v=View();var c=v.Settlements[0];
            foreach(bool compact in new[]{false,true})
            {
                string Page(string cat,int page)=>EnginePanelInspector.FormatCitySelectableBuildMenu(
                    c,v,6,cat,compact,page,false,2);
                string second=Page("infra",2);
                Assert(second.Contains(note) && second.Contains("Page 2/2") && second.Contains(Key(2)) &&
                    second.Contains(Key(3)) && !second.Contains(Key(0)) && !Page("units",1).Contains(note),
                    "A menu heading changed rows, pages or category scope.");
            }
            foreach(var row in c.AvailableConstructions)row.FailureFlags=row.FullFailureFlags="MissingTech";
            Assert(!EnginePanelInspector.FormatCitySelectableBuildMenu(c,v,categoryFilter:"infra",compactMode:true)
                .Contains(note),"Unrelated failure shown as a battle.");
            c.ConstructionQueue.Add(new(){QueueIndex=0,ConstructionId=11,TargetTileIndex=-1,
                DefinitionName=Key(7),FailureFlags=flag});
            c.ObservedConstructionQueueLength=1;
            string map=LiveMapDatabase.ExecuteMapCity(v,"801",null);
            Assert(map.Contains("Non-map items can also carry") && !map.Contains("may still enqueue") &&
                !map.Contains("battleId="),"Map inferred an exemption or a battle identity.");
        });
    }
}
