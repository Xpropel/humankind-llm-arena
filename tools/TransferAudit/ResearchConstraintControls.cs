using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static void ResearchConstraintControls(Action<bool,string> check)
    {
        J Json(object x)=>System.Text.Json.JsonSerializer.SerializeToElement(x);
        J View(string[] order,int frame,bool satisfied=false,bool link=true){
            var q=order.Select((id,i)=>new{DefinitionName=id,QueueIndex=i,CostExact=12m,InvestedScienceExact=i==0?2m:0m});
            var book=order.Select(id=>new{DefinitionName=id,State=id=="Child"?"LockedByTechnology":"Available",
                PrerequisiteSatisfied=id!="Child" || satisfied,Prerequisites=id=="Child"?new[]{"Parent"}:Array.Empty<string>(),IsInQueue=true});
            return Json(new{Meta=new{Turn=3,EmpireIndex=0,WorldWidth=12,WorldHeight=7,SandboxFrame=frame,GameId="G",LoadId="L"},
                Technology=new{AllTechnologies=book,QueueObserved=true,QueueSource="Simulation.TechnologyQueue",
                    QueueViewerEmpireIndex=0,ResearchNetExact=7.5m,Queue=q,
                    QueueConstraints=link?new[]{new{Parent="Parent",Child="Child"}}:[]}});
        }
        string[] final=["Head","Parent","Child","Other"];
        foreach(bool same in new[]{false,true}){
            int from=same?2:3,origin=from-1;
            var prior=View(same?final:["Head","Other","Parent","Child"],10);var now=View(final,13);
            string token=OrderedState(prior,3,0,"")!.Binding;
            const string generic="SUCCESS Queue edits confirmed.";
            string rule=same?"NoEffectiveResearchMove":"ResearchPositionAdjusted";
            string status=same?"unchanged":"changed";
            string current=$"SUCCESS Research order accepted. Queue order {status}. Requested slot [1], actual [2].";
            string start=same?"OK (no-op: dependency constraint kept Parent ahead of Child). ":"";
            string row=start+$"Confirmed move_technology in frame 13. Observations=1. Requested Child [{from}] to [1]. "+
                $"Observed at F10 [{from}] and F13 [2]. Both reads link parent Parent [{origin}] to [1] and child Child [{from}] to [2]. "+
                "The game can move linked entries together.";
            string body=generic+" Attempted 1/1. Matched replies 1.\n"+row+"\n"+
                "- **Live Research Queue (4 tech(s), `7.5` Sci/turn | Science department)**:\n"+
                string.Join("\n",final.Select((key,i)=>$"  - `[{i}]` {key} (`{key}`) `{(i==0?2:0)}/12` Sci"));
            var w=new ActionWitness(3,0,1,2,13,"move_technology","OrderMoveTechnologyInQueue",
                Json(new{fromIndex=from.ToString(),toIndex="1",expectedQueue=token}),Json(new{op="move",from,to=1}),prior,now,body,null)
                {Primary=Json(new{VerificationMessage=row})};
            void C(bool ok,string key)=>check(ok,"ConstrainedScience."+status+"."+key);
            string marked=body.Replace(generic,current,StringComparison.Ordinal);
            string WithWindowsList(string input){
                int startOfTable=input.IndexOf('\n',input.IndexOf('\n')+1)+1;
                return input[..startOfTable]+input[startOfTable..].Replace("\n","\r\n",StringComparison.Ordinal);
            }
            string local=WithWindowsList(body);
            C(ResearchPullReceipt(w with{Body=local},rule) is {Heading:"OriginalGeneric"},"native-list");
            C(ResearchPullReceipt(w with{Body=WithWindowsList(marked)},rule) is {Heading:"ExplicitPosition"},"changed-list");
            C(ResearchPullReceipt(w with{Body=local.Replace("\r\n  - "+(char)96+"[1]","\n  - "+(char)96+"[1]")},rule)==null,"mixed");
            C(ResearchPullReceipt(w with{Body=body.Replace("\n","\r\n")},rule)==null,"other-header");
            C(ResearchPullReceipt(w with{Body=local.Replace("\r\n","\r\r\n")},rule)==null,"double-cr");
            C(ResearchPullReceipt(w with{Body=local+"\r"},rule)==null,"final-cr");
            C(ResearchPullReceipt(w with{Body=local.Replace("Observed","Ob\rserved")},rule)==null,"injected-cr");
            C(ResearchPullReceipt(w,rule) is {Heading:"OriginalGeneric",ParentAfter:1,Actual:2} old &&
                old.WholeOrderUnchanged==same && old.From==from && old.ParentFrom==origin,"old");
            C(ResearchPullReceipt(w with{Body=marked},rule) is {Heading:"ExplicitPosition",Requested:1,Actual:2},"new");
            C(ResearchPullReceipt(w,same?"ResearchPositionAdjusted":"NoEffectiveResearchMove")==null,"rule");
            C(ResearchPullReceipt(w with{After=View(final,13,true)},rule)==null,"notLocked");
            C(ResearchPullReceipt(w with{After=View(final,13,false,false)},rule)==null,"missingLink");
            C(ResearchPullReceipt(w with{After=View(["Head","Other","Parent","Child"],13)},rule)==null,"otherOrder");
            C(ResearchPullReceipt(w with{Parameters=Json(new{fromIndex=from.ToString(),toIndex="1",expectedQueue=token+" "})},rule)==null,"wrongToken");
            string wrong=row.Replace("F13 [2]","F13 [1]");
            C(ResearchPullReceipt(w with{Primary=Json(new{VerificationMessage=wrong}),Body=body.Replace(row,wrong)},rule)==null,"sameForgedClaim");
            int ordinal=0;
            foreach(string bad in new[]{marked.Replace("actual [2]","actual [1]"),marked.Replace("Requested slot [1]","Requested slot [2]"),
                marked.Replace("Queue order "+status,"Queue order "+(same?"changed":"unchanged")),body+"\nOther",
                body.Replace("2/12","3/12"),body.Replace("(`Parent`)","(`Other`)"),body.Replace("Science department","AI"),
                body.Replace("Matched replies 1","Matched replies 2"),body.Replace("F13 [2]","F13 [1]")})
                C(ResearchPullReceipt(w with{Body=bad},rule)==null,"body"+(++ordinal));
        }
    }
}
