using System.Globalization;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Ephemeral and local to one CompareActions call. The first input view is a
    // player clock, not an extra requirement for an independent native sample.
    sealed record ScienceChild(J Tool,int Phase,int Slot,string Id,long Seq,RetiredStamp End,string Pre,string Post);

    static ScienceChild? ScienceChildStep(ScienceChild? prior,ActionWitness w,J row,J tool,
        J pre,J post,int slot,int count)
    {
        var before=w.Before.P("Meta");var after=w.After.P("Meta");
        var o=tool.P("Observation");var d=tool.P("Delivery");
        string call=tool.S("ToolCallId"),batch=call+"_0";
        string id=call+"_"+slot.ToString(CultureInfo.InvariantCulture);
        if(w.Args.ValueKind!=JsonValueKind.Object || tool.S("ToolName")!="research_queue" || string.IsNullOrWhiteSpace(call) ||
           !OrderedPairs(row.P("Parameters"),w.Parameters) || tool.S("ArgumentsJson").Trim()!=w.Args.GetRawText() ||
           !AttemptIds(row,tool,w.Phase,slot,count) || !SuccessfulOrder(row) || row.S("Outcome")!="Applied" ||
           !SuccessfulOrder(w.Primary) || w.Primary.I("OutcomeKind")!=1 ||
           row.S("ActionId")!=id || w.Primary.S("ActionId")!=id ||
           row.S("ActionType")!=w.Kind || row.S("OrderType")!=w.Order ||
           w.Primary.S("ActionType")!=w.Kind || w.Primary.S("OrderType")!=w.Order ||
           tool.I("Turn")!=w.T || tool.I("EmpireIndex")!=w.Seat || tool.I("Round")!=w.Round ||
           tool.I("VerifiedActions")!=count || !tool.B("Succeeded") || w.Delivery!=null ||
           tool.P("PendingVerification").ValueKind!=JsonValueKind.False ||
           o.I("Turn")!=w.T || o.I("EmpireIndex")!=w.Seat || o.S("GameId")=="" || o.S("LoadId")=="" ||
           d.I("Schema")!=1 || o.I("InputFrame")!=d.I("InputFrame") ||
           o.I("ReturnedFrame")!=d.I("ReturnedFrame") ||
           CivicPanelClock(before,"") is not {} left || CivicPanelClock(after,"") is not {} right ||
           left.Frame>=right.Frame || left.Observation>=right.Observation || left.Time>=right.Time ||
           right.Frame!=w.Frame || !HasRows(w.Before,"UnavailableSections") || w.Before.List("UnavailableSections").Any() ||
           !HasRows(w.After,"UnavailableSections") || w.After.List("UnavailableSections").Any())return null;
        bool Seat(J m)=>m.I("Turn")==w.T && m.I("EmpireIndex")==w.Seat &&
            m.S("GameId")==o.S("GameId") && m.S("LoadId")==o.S("LoadId");
        bool Entry(J stage,string name,string disposition,int frame)=>
            stage.S("Stage")==name && stage.S("Disposition")==disposition && stage.S("ToolName")=="research_queue" &&
            stage.I("Turn")==w.T && stage.I("Seat")==w.Seat && stage.I("SandboxFrame")==frame &&
            stage.S("ActionId")==id && stage.S("ActionType")==w.Kind && stage.S("NativeOrder")==w.Order &&
            stage.S("BatchId")==batch && stage.I("ItemIndex")==slot+1 && stage.I("BatchTotal")==count &&
            UpperDigest(stage.S("Sha256").ToUpperInvariant()) && stage.S("Sha256").Any(c=>c!='0');
        bool Index(J list)=>list.ValueKind==JsonValueKind.Array && list.GetArrayLength()==count;
        bool Selected(J side){
            var list=side.P("Selections");
            if(!HasRows(side,"UnavailableSections") || side.List("UnavailableSections").Any() || !Index(list))return false;
            var item=list[slot];
            return item.S("ActionId")==id && item.I("QueueViewerEmpireIndex")==w.Seat &&
                item.S("QueueSource")=="Simulation.TechnologyQueue" && item.B("QueueObserved");
        }
        var ids=o.P("ActionIds");
        if(!Seat(before) || !Seat(after) || !Entry(pre,"pre_action","pre_action",left.Frame) ||
           !Entry(post,"post_accept","confirmed",right.Frame) || pre.I("Seq")<=0 || post.I("Seq")<=pre.I("Seq") ||
           !Index(ids) || ids[slot].ValueKind!=JsonValueKind.String || ids[slot].GetString()!=id ||
           !Selected(o.P("Input")) || !Selected(o.P("Returned")) ||
           (slot==0 ? prior!=null || CivicPanelClock(d,"Input")!=left :
            prior==null || !prior.Tool.Equals(tool) || prior.Phase!=w.Phase || prior.Slot!=slot-1 ||
            prior.Seq>=pre.I("Seq") || prior.End!=left || !prior.Post.Same(pre.S("Sha256"))) ||
           slot==count-1 && CivicPanelClock(d,"Returned")!=right)return null;
        if(w.Kind=="move_technology"){
            if(count!=1 || w.Order!="OrderMoveTechnologyInQueue" || w.Args.S("op")!="move" ||
               !WholeObject(w.Args,3) || !WholeObject(w.Parameters,3) || w.Parameters.S("expectedQueue")=="" ||
               w.Args.I("from")<0 || w.Args.I("to")<0 || w.Args.I("from")==w.Args.I("to") ||
               w.Args.I("from").ToString(CultureInfo.InvariantCulture)!=w.Parameters.S("fromIndex") ||
               w.Args.I("to").ToString(CultureInfo.InvariantCulture)!=w.Parameters.S("toIndex"))return null;
        }else{
            if(w.Kind!="enqueue_technology" || w.Order!="OrderEnqueueTechnology" ||
               w.Args.S("op") is not ("add" or "top") || !WholeObject(w.Args,2) || !WholeObject(w.Parameters,2))return null;
            var names=w.Args.P("techs");
            bool top=w.Args.S("op")=="top";
            var requested=names.ValueKind==JsonValueKind.Undefined && count==1?w.Args.P("tech"):
                !top && Index(names)?names[slot]:default;
            if(requested.ValueKind!=JsonValueKind.String || !MemoryName(requested.GetString()!) ||
               requested.GetString()!=w.Parameters.S("technologyName") ||
               w.Parameters.S("atTop")!=(top?"true":"false"))return null;
        }
        return new(tool,w.Phase,slot,id,post.I("Seq"),right,pre.S("Sha256"),post.S("Sha256"));
    }
    // The army channel retains the original bare identifier. A queue child
    // must terminate the same chain on the final independently checked pair.
    static bool QueueRecipientId(ActionWitness w,J tool,TargetAssessment proof,int count,ScienceChild? step)
    {
        string id=w.Primary.S("ActionId");
        if(w.Kind=="move_army")return count==1 && id==tool.S("ToolCallId");
        return step!=null && step.Tool.Equals(tool) && step.Phase==w.Phase && step.Slot==count-1 &&
            step.Id==id && step.Pre.Same(proof.Pre??"") && step.Post.Same(proof.Post??"");
    }
}
