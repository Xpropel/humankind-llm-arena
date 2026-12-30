using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // A posted but invalid final request is neither an accepted item nor
    // a pre-submit stop. Only accept a prefix with a fully explained ending.
    private readonly List<object> rejectedTails=[];
    private const string NoRecruit="NotEnoughPopulation";
    private const string AddUnitOrder="OrderEnqueueConstructible";

    static bool InvalidRecruit(J row,J native,int frame)
    {
        var readings=row.List("ValidationReadings").ToArray();
        return frame>0 && row.I("ValidationFrame")==frame && row.S("ValidationStatus")=="Rechecked" &&
            row.S("Outcome")=="Rejected" && row.P("Succeeded").ValueKind==JsonValueKind.False &&
            row.P("IsTimeout").ValueKind==JsonValueKind.False && row.P("FailureCode").ValueKind==JsonValueKind.Null &&
            row.S("OrderType")==AddUnitOrder && row.S("OrderResponse")=="Invalid" && row.S("PostOrderResponse")=="Invalid" &&
            row.I("PostOrderResponseValue")==2 && row.List("EngineFailureFlags").ToArray() is [var flag] && flag.Value()==NoRecruit &&
            readings is [var check,var reason] && check.S("Source")=="DepartmentOfIndustry.ValidateOrderEnqueueConstructible" &&
            check.P("Accepted").ValueKind==JsonValueKind.False && check.P("Masks").ValueKind==JsonValueKind.Null &&
            reason.S("Source")=="AvailableConstruction.FailureFlags" && reason.I("ProviderEmpireIndex")==-1 &&
            reason.P("Accepted").ValueKind==JsonValueKind.Null && reason.List("Masks").ToArray() is [var mask] &&
            mask.S("EnumType")=="ConstructionFailureFlags" && mask.S("MaskHex")=="0x4" && mask.List("Names").ToArray() is [var name] &&
            name.Value()==NoRecruit && native.I("OutcomeKind")==0 &&
            SameData(row.P("ValidationReadings"),native.P("ValidationReadings"));
    }

    static bool RecruitmentItems(J tool,J[] rows,RequestRow[] items,int phase,int end,J[] natives)
    {
        int count=rows.Length;
        string call=tool.S("ToolCallId"),receipt=tool.S("ReceiptId");
        var arg=Parse(tool.S("ArgumentsJson"));var stamp=tool.P("Observation");
        string city=arg.P("cityId").Value();
        if(count<2 || count!=items.Length || count!=natives.Length || !UniqueKeys(arg) || !PositiveId(city) ||
            !Guid.TryParseExact(receipt,"N",out var g) || g==Guid.Empty || string.IsNullOrWhiteSpace(call) ||
            tool.S("ToolName")!="city_queue" || tool.S("ErrorCode")!="Invalid" || tool.P("Succeeded").ValueKind!=JsonValueKind.False ||
            tool.P("PendingVerification").ValueKind!=JsonValueKind.False || tool.I("OrderRows")!=count || tool.I("VerifiedActions")!=count-1 ||
            arg.S("op")!="add" || arg.EnumerateObject().Count()!=3 || items.Any(x=>x.Site!="" || !x.Name.StartsWith("LandUnit_",StringComparison.Ordinal) ||
                !x.Name.All(c=>char.IsAsciiLetterOrDigit(c) || c=='_')) || arg.List("items").Any(a=>a.ValueKind==JsonValueKind.Object &&
                    a.EnumerateObject().Count()!=1) || !stamp.List("ActionIds").Select(x=>x.Value()).SequenceEqual(rows.Select(x=>x.S("ActionId"))))
            return false;
        for(int i=0;i<count;i++){
            var a=rows[i];var p=a.P("Parameters");
            if(a.S("ActionId")!=call+"_"+i || a.S("ToolCallId")!=call || a.S("ReceiptId")!=receipt ||
               a.I("Turn")!=tool.I("Turn") || a.I("EmpireIndex")!=tool.I("EmpireIndex") || a.I("Round")!=tool.I("Round") ||
               a.I("SubPhaseIndex")!=phase || a.S("ActionType")!="enqueue_construction" || a.S("OrderType")!=AddUnitOrder ||
               p.S("settlementGuid")!=city || p.S("constructibleName")!=items[i].Name || p.S("atTop")!="false" ||
               p.EnumerateObject().Count()!=3 || natives[i].S("ActionId")!=a.S("ActionId") ||
               (i<count-1 ? a.S("Outcome")!="Applied" || !SuccessfulOrder(a) || natives[i].I("OutcomeKind")!=1
                           : !InvalidRecruit(a,natives[i],end)))return false;
        }
        return true;
    }

    static bool RecruitFrames(J tool,J[] history,J initial,J returned,int count)
    {
        var d=tool.P("Delivery");var obs=tool.P("Observation");
        int t=tool.I("Turn"),e=tool.I("EmpireIndex"),start=d.I("InputFrame"),end=d.I("ReturnedFrame");
        string call=tool.S("ToolCallId");
        bool Stamp(J m,string which,int frame)=>t>0 && e>=0 && m.I("Turn")==t && m.I("EmpireIndex")==e &&
            m.S("GameId")!="" && m.S("LoadId")!="" && m.S("GameId")==obs.S("GameId") && m.S("LoadId")==obs.S("LoadId") &&
            m.I("SandboxFrame")==frame && m.I("SeatObservationSequence")==d.I(which+"Observation") &&
            m.S("CapturedAtUtc")!="" && m.S("CapturedAtUtc")==d.S(which+"CapturedAtUtc");
        if(count<2 || history.Length!=count*2 || string.IsNullOrWhiteSpace(call) || start<0 || end<=start ||
            obs.I("Turn")!=t || obs.I("EmpireIndex")!=e || obs.I("InputFrame")!=start || obs.I("ReturnedFrame")!=end ||
            d.I("Schema")!=1 || d.I("InputObservation")<=0 || d.I("ReturnedObservation")<=d.I("InputObservation") ||
            !Stamp(initial,"Input",start) || !Stamp(returned,"Returned",end) ||
            !DateTimeOffset.TryParse(d.S("InputCapturedAtUtc"),out var at) ||
            !DateTimeOffset.TryParse(d.S("ReturnedCapturedAtUtc"),out var until) || until<=at ||
            history[0].I("SandboxFrame")!=start || history[^3].I("SandboxFrame")!=end)return false;
        for(int i=0;i<history.Length;i++){
            var v=history[i];bool before=i%2==0,denied=i==history.Length-1;
            if(v.I("Seq")<=0 || i>0 && v.I("Seq")<=history[i-1].I("Seq") || v.I("Turn")!=t || v.I("Seat")!=e ||
                v.S("Stage")!=(before?"pre_action":denied?"post_reject":"post_accept") ||
                v.S("Disposition")!=(before?"pre_action":denied?"rejected":"confirmed") ||
                v.S("NativeOrder")!=AddUnitOrder || v.S("ActionType")!="enqueue_construction" || v.S("ToolName")!="city_queue" ||
                v.I("ItemIndex")!=i/2+1 || v.I("BatchTotal")!=count || v.S("ActionId")!=call+"_"+(i/2) ||
                v.S("BatchId")!=call+"_0" || v.List("AutoQueuedPrerequisites").Any() || v.S("RelativePath")=="" ||
                v.S("Sha256").Length!=64 || !v.S("Sha256").All(char.IsAsciiHexDigit))return false;
            if(i==0)continue;
            var last=history[i-1];
            if(before || denied){
                if(v.I("SandboxFrame")!=last.I("SandboxFrame") || !v.S("Sha256").Same(last.S("Sha256")) ||
                    v.S("RelativePath")!=last.S("RelativePath"))return false;
            }else if(v.I("SandboxFrame")<=last.I("SandboxFrame") || v.S("Sha256").Same(last.S("Sha256")))return false;
        }
        return true;
    }

    static bool PrintedRecruitRejection(string body,string city,RequestRow[] wanted,J[] rows,J[] history)
    {
        int count=wanted.Length;
        if(count<2 || rows.Length!=count || history.Length!=count*2 || !PositiveId(city) ||
            body.Contains("SUCCESS:",StringComparison.Ordinal) || body.Contains("[Pending",StringComparison.Ordinal))return false;
        var parts=body.Replace("\r\n","\n").Split('\n');
        if(parts.Length<count+3 || parts.Count(x=>x.StartsWith("BatchBreakdown:",StringComparison.Ordinal))!=1 ||
            parts.Count(x=>x.Contains("Confirmed enqueue_construction in frame ",StringComparison.Ordinal))!=count-1 ||
            parts.Count(x=>x.Contains("Matched replies ",StringComparison.Ordinal))!=1 ||
            body.Split("[Stop reason]").Length!=2 || body.Split("[Applied]").Length!=2 || body.Split("[Unsubmitted remaining]").Length!=2 ||
            body.Split("ERROR [").Length!=2 || body.Split("EngineFailureFlags=").Length!=3 ||
            body.Split("ConstructionFailureFlags=").Length!=3)return false;
        var denied=wanted[^1].Label;var applied=string.Join(", ",wanted.Take(count-1).Select(x=>x.Label));
        const string stop="Rejected. No further orders sent.";
        const string invalid="enqueue_construction returned Invalid. EngineFailureFlags=NotEnoughPopulation. Order OrderEnqueueConstructible returned Invalid. "+
            "Check current player restrictions and refresh the target. [ConstructionFailureFlags=NotEnoughPopulation] "+stop;
        if(rows[^1].S("VerificationMessage")!=stop ||
           parts[0]!=$"ERROR [Invalid] cityId={city} add request {count}/{count} ({count-1} confirmed) {denied}. {invalid} Attempted {count}/{count}. Matched replies {count}." ||
           parts[count]!=$"BatchBreakdown: [Applied]=[{applied}] | [Auto-enqueued prerequisites]=[none] | [Unsubmitted remaining]=[none] | [Stop reason]=Invalid: {denied} — {invalid} "+
            "(do not replay applied items; submit only remaining unsubmitted intents)" ||
           !parts[count+1].StartsWith("- **",StringComparison.Ordinal) || !parts[count+1].Contains(" Live Construction Queue ("))return false;
        for(int i=0;i<count-1;i++){
            var line=parts[i+1];
            string start=$"Confirmed enqueue_construction in frame {history[i*2+1].I("SandboxFrame")}. Observations=";
            if(line!=rows[i].S("VerificationMessage") || !line.StartsWith(start,StringComparison.Ordinal) ||
               !line.EndsWith(".",StringComparison.Ordinal) || line.Length<=start.Length+1 ||
               !int.TryParse(line[start.Length..^1],out int n) || n<1 || line!=start+n+".")return false;
        }
        return true;
    }

    static bool RecruitBalance(J view,string city,string unit)
    {
        var towns=view.List("Settlements").Where(x=>x.P("SettlementGuid").Value()==city).ToArray();
        if(towns is not [var town] || town.S("Status")!="City" || town.I("ObservedConstructionQueueLength")<1 ||
            town.I("ObservedConstructionQueueLength")!=town.List("ConstructionQueue").Count() ||
            town.List("AvailableConstructions").Where(x=>x.S("DefinitionName")==unit).ToArray() is not [var slot] ||
            slot.I("ProviderEmpireIndex")!=-1 || slot.S("Category")!="Unit" || slot.S("FullFailureFlags")!=NoRecruit ||
            slot.P("PopulationInstantExact").D() is not decimal cost || cost<=0 ||
            slot.P("PopulationInstantCost").D()!=cost || town.P("Population").D() is not decimal total ||
            town.At("LiveMeasures.ExactYields.Population").D()!=total || town.I("QueuedPopulation")<0 ||
            town.At("LiveMeasures.QueuedPopulation").D()!=town.I("QueuedPopulation"))return false;
        return total>=town.I("QueuedPopulation") && total-town.I("QueuedPopulation")<cost;
    }

    int RecruitmentConfirmations(ActionWitness c,J tool,J[] rows,int position)
    {
        int count=rows.Length;
        if(count<2 || tool.S("ToolName")!="city_queue" || c.Kind!="enqueue_construction" ||
           rows[^1].S("Outcome")!="Rejected" || rows[^1].S("OrderResponse")!="Invalid" ||
           !rows[^1].List("EngineFailureFlags").Any(x=>x.Value()==NoRecruit))return count;
        int t=c.T,e=c.Seat,end=tool.P("Delivery").I("ReturnedFrame");
        string id=tool.S("ToolCallId"),receipt=tool.S("ReceiptId"),city=c.Args.P("cityId").Value();
        var wanted=ReadRequested(c.Args,false);
        var history=views.Where(x=>x.I("Turn")==t && x.I("Seat")==e &&
            (x.S("BatchId")==id+"_0" || rows.Any(a=>a.S("ActionId")==x.S("ActionId")))).OrderBy(x=>x.I("Seq")).ToArray();
        var results=new J[count];
        var reports=evidenceBySeat.TryGetValue((t,e),out var seat)?seat[receipt].ToArray():[];
        bool matched=c.Primary.Known() && reports.Length==1 && rows.Length==orders.Count(x=>x.S("ReceiptId")==receipt) &&
            tools.Count(x=>x.S("ReceiptId")==receipt)==1 &&
            rows.Select((a,k)=>AlignExecution(a,reports[0].row,k,count,out results[k])).All(x=>x) &&
            RecruitmentItems(tool,rows,wanted,c.Phase,end,results);
        bool bound=false,told=false,balanced=false;
        if(matched && history.Length==2*count){
            J Cached(J s)=>DecodeVerifiedView(s.S("RelativePath"),t,e,s.I("SandboxFrame"),s.S("Sha256"),false);
            var b=position==0?c.Before:Cached(history[0]);var f=position==count-2?c.After:Cached(history[^3]);
            bound=RecruitFrames(tool,history,b.P("Meta"),f.P("Meta"),count);
            if(bound){
                balanced=RecruitBalance(f,city,wanted[^1].Name);
                told=c.Delivery==null && VerifiedBody(tool.P("Delivery"),c.Body)==c.Body &&
                    PrintedRecruitRejection(c.Body,city,wanted,rows,history);
            }
        }
        if(position==0){
            CheckValue("QueueRejectedTail",t,e,c.Round,end,"Execution","1",matched?"1":"0");
            CheckValue("QueueRejectedTail",t,e,c.Round,end,"SameSnapshot","1",bound?"1":"0");
            CheckValue("QueueRejectedTail",t,e,c.Round,end,"Reservation","1",balanced?"1":"0");
            CheckValue("QueueRejectedTail",t,e,c.Round,end,"RejectionShown","1",told?"1":"0",c.Delivery);
            rejectedTails.Add(new {Turn=t,Seat=e,c.Round,Sequence=tool.I("ProviderCallSequence"),ReturnedFrame=end,Attempted=count,
                Execution=matched,SameSnapshot=bound,PlayerBudget=balanced,Reported=told,RejectedOrdinal=count-1,
                ConfirmedCount=matched&&bound&&balanced?count-1:(int?)null,BodyHash=told?Digest(c.Body):null,
                ExecutionHash=matched?reports[0].digest:null,ReturnedHash=bound?history[^1].S("Sha256"):null});
        }
        return matched && bound && balanced && told?count-1:count;
    }
}
