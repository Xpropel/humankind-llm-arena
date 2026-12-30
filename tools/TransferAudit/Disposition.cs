using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static bool Preflight(J a)=>a.S("OrderType")=="PreFlightValidation";
    static bool Dispatched(J a)=>!Preflight(a) && a.S("OrderType").StartsWith("Order",StringComparison.Ordinal) &&
        a.S("OrderType").Length>5 && (a.P("PostOrderResponse").Known() || a.P("PostOrderResponseValue").Known() ||
        a.S("OrderResponse")=="Valid");
    void ReviewNonApplied(J tool,J a,string body,string? delivery,J declined=default,bool exactReceiver=false,int receiver=0)
    {
        int t=a.I("Turn"),e=a.I("EmpireIndex"),r=a.I("Round");
        string kind=a.S("ActionType"),name=tool.S("ToolName"),result=a.S("Outcome");
        int start=tool.At("Observation.InputFrame").D() is decimal n?(int)n:-1;
        var rows=views.Where(x=>x.I("Seat")==e && x.I("Turn")==t && x.S("ToolName")==name &&
            x.S("ActionId")==a.S("ActionId") && x.S("ActionType")==kind).ToArray();
        void Record(string stage,string key,bool ok,string? category=null)=>
            CheckValue(stage,t,e,r,start,kind+"."+key,"1",ok?"1":"0",category);
        if(Preflight(a)){
            Record("Preflight","NotPosted",result=="Rejected" && !a.B("Succeeded") && !a.B("IsTimeout") &&
                !a.P("PostOrderResponse").Known() && !a.P("PostOrderResponseValue").Known() &&
                !tool.B("Succeeded") && tool.I("VerifiedActions")==0 &&
                !rows.Any(x=>x.S("Stage").StartsWith("post_",StringComparison.Ordinal)) &&
                !tool.At("Observation.ReturnedFrame").Known());
            if(name=="advance_era" && a.S("OrderResponse")=="CultureUnavailable"){
                string faction=a.At("Parameters.factionName").Value();
                var arg=Parse(tool.S("ArgumentsJson"));
                Record("Preflight","Bound",tool.S("ErrorCode")=="CultureUnavailable" && start>=0 &&
                    arg.S("culture")==faction && !string.IsNullOrWhiteSpace(faction));
                Record("PreflightFeedback","Denied",body.Contains($"ERROR [CultureUnavailable]: Culture selection at T{t} F{start}. "+
                    "\u0060"+faction+"\u0060 is unavailable.",StringComparison.Ordinal) && body.Contains("No order sent.",StringComparison.Ordinal),delivery);
                // Record later progress separately. Do not relabel the rejected order.
                var later=orders.Where(x=>x.I("EmpireIndex")==e && x.I("Turn")==t &&
                    x.I("Round")>r && x.S("ActionType")==kind && x.S("Outcome")=="Applied" && SuccessfulOrder(x) &&
                    x.S("ActionId")!="" && x.S("ActionId")!=a.S("ActionId")).ToArray();
                var replacements=later.Where(x=>x.At("Parameters.factionName").Value() is {Length:>0} selected &&
                    selected!=faction).ToArray();
                bool corrected=delivery==null && replacements.Length>0 && replacements.Any(x=>tools.Any(z=>
                    z.S("ToolName")==name && z.S("ReceiptId")==x.S("ReceiptId") && z.S("ToolCallId")==x.S("ToolCallId") &&
                    z.B("Succeeded") && z.I("ProviderCallSequence")>tool.I("ProviderCallSequence") &&
                    Parse(z.S("ArgumentsJson")).S("culture")==x.At("Parameters.factionName").Value()));
                Record("LaterCorrection","DifferentChoice",corrected,corrected?"Match":live?"Pending":"NoCorrection");
            }
            return;
        }
        if(result=="Rejected" && name=="battle_command" && kind=="battle_tactical")
            ReviewBattleCursor(tool,a,rows,body,delivery);
        if(result!="PendingOrUnverified")return;
        var earlier=rows.Where(x=>x.S("Stage")=="pre_action").ToArray();
        string stage=name=="research_queue" && kind=="enqueue_technology"?"post_pending":"post_verify";
        var laterViews=rows.Where(x=>x.S("Stage")==stage).ToArray();
        Record("PendingReceipt","Accepted",SuccessfulOrder(a),SuccessfulOrder(a)?null:"Unconfirmed");
        Record("PendingReceipt","NoVerifiedCount",!tool.B("Succeeded") && tool.I("VerifiedActions")==0);
        if(earlier.Length!=1 || laterViews.Length!=1){
            Record("PendingFrames","Pair",false,"Missing");return;
        }
        J Read(J row)=>ReadView(row.S("RelativePath"),t,e,row.I("SandboxFrame"),row.S("Sha256"),false);
        var before=Read(earlier[0]);var after=Read(laterViews[0]);
        // ReadView registers the selected native snapshots. Only these clocks may be used.
        if(name=="diplomacy" && kind=="diplomatic_action")
            PendingConversion(tool,a,declined,body,delivery,exactReceiver,receiver,before,after);
        int end=after.At("Meta.SandboxFrame").GetInt32();
        Record("PendingFrames","Pair",before.At("Meta.SandboxFrame").D()==start && start>=0 &&
            end>start && end==tool.At("Observation.ReturnedFrame").D() && earlier[0].I("Seq")<laterViews[0].I("Seq"));
        Record("PendingFeedback","Warned",body.Contains("[PendingOrUnverified]",StringComparison.Ordinal) &&
            !body.Contains("SUCCESS:",StringComparison.Ordinal),delivery);
    }
}
