using System.Text.Json;
using System.Text.Json.Nodes;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    static void QueueRevisionControls(Action<bool,string> check)
    {
        ResearchConstraintControls(check);
        ScienceChildControls(check);
        ResearchOrderWindowControls(check);
        const string start="R|1:G|1:L|2|93|3|6:Parent|5:Child|5:Other|Links|1|0|1|";
        static J Data(string[] names,int frame,bool link=true,int viewer=2){
            var q=names.Select((DefinitionName,QueueIndex)=>new{DefinitionName,QueueIndex,EraIndex=2,CostExact=9.1m,InvestedScienceExact=0m}).ToArray();
            var all=new[]{"Parent","Child","Other"}.Select(n=>new{DefinitionName=n,IsInQueue=names.Contains(n),
                State=names.Contains(n)?"Queued":n=="Parent"?"Available":"LockedByTechnology"}).ToArray();
            return JsonSerializer.SerializeToElement(new{Meta=new{Turn=93,EmpireIndex=2,WorldWidth=76,WorldHeight=55,SandboxFrame=frame,GameId="G",LoadId="L"},
                Technology=new{QueueObserved=true,QueueViewerEmpireIndex=viewer,QueueSource="Simulation.TechnologyQueue",Queue=q,
                    AllTechnologies=all,QueueConstraints=link?new[]{new{Parent="Parent",Child="Child"}}:[]}});
        }
        J Json(object a)=>JsonSerializer.SerializeToElement(a);
        var first=Data(["Parent","Child","Other"],22);
        var gone=Data(["Other"],25,false);
        var remove=new ActionWitness(93,2,3,5,25,"remove_technology_at","OrderRemoveTechnologyAt",
            Json(new{queueIndex="0",expectedQueue=start}),Json(new{op="remove",index=0}),first,gone,"","LastBatch");
        var yes=CheckSelection(remove);
        check(yes!=null && yes.Label=="Removed from the observed queue: Parent, Child." &&
            EditSummary([yes.Edit],true,25,[])==" removed=[0]=Parent,[1]=Child queueSize=1","27.two-tech-removal");
        check(CheckSelection(remove with{After=Data(["Child","Other"],25,false)})==null &&
            CheckSelection(remove with{After=Data([],25,false)})==null &&
            CheckSelection(remove with{After=Data(["Other"],25,false,1)})==null,"27.missing-or-extra-removal");
        check(CheckSelection(remove with{Args=Json(new{op="remove",index=1})})==null &&
            CheckSelection(remove with{Order="OrderRemoveTechnologyByName"})==null &&
            CheckSelection(remove with{Parameters=Json(new{queueIndex="0",expectedQueue=start.Replace("2|93","2|94")})})==null,
            "27.selected-index-token-and-type");
        var moved=remove with{Kind="move_technology",Order="OrderMoveTechnologyInQueue",Args=Json(new{op="move",from=0,to=2}),
            Parameters=Json(new{fromIndex="0",toIndex="2",expectedQueue=start}),After=Data(["Other","Parent","Child"],25)};
        var accepted=CheckSelection(moved);
        check(accepted!=null && accepted.Label=="Requested Parent [0] to [2]. Observed at F22 [0] and F25 [1]." &&
            EditSummary([accepted.Edit],true,25,[])==" requested from=[0] to=[2] observed=[1]=Parent queueSize=3","27.technology-effective-slot");
        check(CheckSelection(moved with{After=Data(["Child","Other","Parent"],25)})==null &&
            CheckSelection(moved with{After=Data(["Other","Parent","Child"],25,false)})==null &&
            CheckSelection(moved with{After=first})==null,"27.changed-prerequisite-or-no-move");
        var stayed=moved with{Args=Json(new{op="move",from=0,to=1}),
            Parameters=Json(new{fromIndex="0",toIndex="1",expectedQueue=start}),After=Data(["Parent","Child","Other"],25)};
        check(CheckSelection(stayed) is {} same && same.Edit.Text=="[0]=Parent" && same.Edit.Move!.Contains("observed"),
            "27.dependency-no-false-promotion");
        J Native(params (string name,int index)[] rows)=>Json(new{Rows=rows.Select(x=>new{Definition=x.name,Index=x.index,EraIndex=2,Cost=9100,Invested=0}).ToArray()});
        var science=Native(("Parent",18),("Child",24),("Other",21));
        var retained=Native(("Other",21));
        bool Exact(ActionWitness source,J rows)=>ScienceEditTarget(source,science,rows,1000).State=="Match";
        check(Exact(remove,retained) && !Exact(remove,Native(("Other",18))) && !Exact(remove,Native(("Other",21),("Child",24))) &&
            !Exact(remove,Native()) && !Exact(remove,Native(("Child",21))) && ScienceEditTarget(remove,science,retained,100).State!="Match",
            "27.science-removed-with-survivor-identity");
        check(ScienceEditTarget(moved,science,Native(("Other",21),("Parent",18),("Child",24)),1000).State=="Constrained" &&
            ScienceEditTarget(stayed,science,science,1000).Evidence=="NoEffectiveResearchMove","27.no-direct-credit-for-adjusted-position");
        var reordered=moved with{Args=Json(new{op="move",from=2,to=0}),Parameters=Json(new{fromIndex="2",toIndex="0",expectedQueue=start})};
        check(Exact(reordered,Native(("Other",21),("Parent",18),("Child",24))) &&
            !Exact(reordered,Native(("Parent",18),("Child",24),("Other",21))) &&
            !Exact(reordered,Native(("Other",21),("Parent",21),("Child",24))),"27.research-target-index-and-full-roster");
        static J Town(int frame,params int[] ids)=>JsonSerializer.SerializeToElement(new{
            Meta=new{Turn=93,EmpireIndex=2,SandboxFrame=frame,WorldWidth=76,WorldHeight=50,GameId="G",LoadId="L"},
            Settlements=new[]{new{SettlementGuid=903,ObservedConstructionQueueLength=ids.Length,
                ConstructionQueue=ids.Select((id,index)=>new{QueueIndex=index,DefinitionName="Unit",
                    ConstructionId=id,TargetTileIndex=-1,TargetColumn=-1,TargetRow=-1}).ToArray()}}});
        const string two="C|1:G|1:L|2|93|903|2|4:Unit|70|-1|4:Unit|71|-1|";
        var city=moved with{Kind="reorder_construction",Order="OrderMoveConstructionInConstructionQueue",
            Parameters=Json(new{settlementGuid="903",fromIndex="1",toIndex="0",expectedQueue=two}),
            Args=Json(new{op="move",from=1,to=0,cityId="903"}),Before=Town(22,70,71),After=Town(25,71,70)};
        check(CheckSelection(city) is {} placed &&
            EditSummary([placed.Edit],false,25,[])==" cityId=903 moved from=[1] to=[0]=Unit queueSize=2","27.city-two-unit-types");
        check(CheckSelection(city with{After=Town(25,70,71)})==null && CheckSelection(city with{After=Town(25,71,71)})==null &&
            CheckSelection(city with{After=Town(25,72,70)})==null && CheckSelection(city with{Args=Json(new{op="move",from=1,to=0,cityId="904"})})==null,
            "27.city-must-verify-identity");
    }
}
