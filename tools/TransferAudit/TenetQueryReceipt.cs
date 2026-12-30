using System.Text.Json;
using System.Text.RegularExpressions;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // A failed lookup is still a failed lookup. This records only what a
    // subsequent request received. This does not authenticate a live menu.
    static string TenetQueryReceipt(J tool,string text,string? state)
    {
        if(tool.S("ToolName")!="inspect_definition" || tool.S("ErrorCode") is not ("DefinitionTypeMismatch" or "DefinitionNotFound"))return "Skip";
        var input=Parse(tool.S("ArgumentsJson"));
        string name=input.S("definitionName");
        if(input.S("definitionType")!="tenet" || !Regex.IsMatch(name,@"\AReligionName[0-9]{2}\z",RegexOptions.CultureInvariant))return "Skip";
        if(state!=null)return "NoNextReceipt";
        J d=tool.P("Delivery");int frame=d.I("InputFrame"),t=tool.I("Turn"),e=tool.I("EmpireIndex");
        if(e<0 || t<=0 || frame<0 || tool.I("OrderRows")!=0 || tool.I("VerifiedActions")!=0 ||
           tool.P("Succeeded").ValueKind!=JsonValueKind.False || !UniqueKeys(input) || d.I("InputObservation")<=0 ||
           d.I("ReturnedFrame")!=frame || d.I("ReturnedObservation")!=d.I("InputObservation") ||
           Stamp(d,"InputCapturedAtUtc") is not {} instant || instant!=Stamp(d,"ReturnedCapturedAtUtc") ||
           VerifiedBody(d,text)!=text || text.Contains("SUCCESS:",StringComparison.Ordinal))return "Unbound";
        if(tool.S("ErrorCode")=="DefinitionNotFound"){
            var body=text.Replace("\r\n","\n");
            return body.StartsWith("ERROR [DefinitionNotFound]",StringComparison.Ordinal) &&
                body.Split("- Type=`tenet` | Name=`"+name+"`\n",StringSplitOptions.None).Length==2 &&
                body.Contains("no order was dispatched",StringComparison.Ordinal) && !body.Contains("religionAffinity",StringComparison.Ordinal)
                ?"OriginalMissOnly":"DifferentFormat";
        }
        string first=$"ERROR [DefinitionTypeMismatch] {name} is an optional religionAffinity ID in your T{t} E{e} F{frame} menu. "+
            "For definitionType=\"tenet\", copy a tenet's definitionName from view_panel(tab=\"religion\"). ";
        if(!text.StartsWith(first,StringComparison.Ordinal))return "DifferentFormat";
        var tail=Regex.Match(text[first.Length..],@"\ATier ([1-9][0-9]?) examples include ([A-Za-z0-9_]{1,100}(?:, [A-Za-z0-9_]{1,100}){0,2})\. No order sent\.\z",
            RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1));
        if(!tail.Success)return "DifferentFormat";
        string[] codes=tail.Groups[2].Value.Split(", ",StringSplitOptions.None);
        return codes.Distinct(StringComparer.OrdinalIgnoreCase).Count()==codes.Length &&
            codes.SequenceEqual(codes.Order(StringComparer.Ordinal)) &&
            codes.All(s=>s.StartsWith("ReligionTenet_Tier"+tail.Groups[1].Value+"_Tenet",StringComparison.Ordinal) &&
                Regex.IsMatch(s,@"\AReligionTenet_Tier[1-9][0-9]?_Tenet[0-9]{2}\z",RegexOptions.CultureInvariant))
            ?"ReadOnlyHintDelivered":"DifferentFormat";
    }

    void CheckTenetQuery(J tool,string text,string? state)
    {
        string result=TenetQueryReceipt(tool,text,state);
        if(result=="Skip")return;
        CheckValue("TenetLookupReceipt",tool.I("Turn"),tool.I("EmpireIndex"),tool.I("Round"),tool.P("Delivery").I("InputFrame"),
            "AffinityOrTenet","typed hint",result=="ReadOnlyHintDelivered"?"typed hint":"",result);
    }
    static void TenetReceiptControls(Action<bool,string> check)
    {
        const string old="ERROR [DefinitionNotFound]: unknown\n- Type=`tenet` | Name=`ReligionName02`\n- READ-ONLY: no order was dispatched";
        const string now="ERROR [DefinitionTypeMismatch] ReligionName02 is an optional religionAffinity ID in your T17 E2 F17 menu. "+
            "For definitionType=\"tenet\", copy a tenet's definitionName from view_panel(tab=\"religion\"). Tier 1 examples include "+
            "ReligionTenet_Tier1_Tenet02, ReligionTenet_Tier1_Tenet04. No order sent.";
        var time=DateTimeOffset.UnixEpoch.AddHours(2);
        J Query(string body,bool legacy=false,int n=0,bool success=false)=>JsonSerializer.SerializeToElement(new{
            ToolName="inspect_definition",ErrorCode=legacy?"DefinitionNotFound":"DefinitionTypeMismatch",Succeeded=success,Turn=17,EmpireIndex=2,
            OrderRows=n,VerifiedActions=0,ArgumentsJson="{\"definitionType\":\"tenet\",\"definitionName\":\"ReligionName02\"}",
            Delivery=new{Schema=1,InputFrame=17,ReturnedFrame=17,InputCapturedAtUtc=time,ReturnedCapturedAtUtc=time,
                InputObservation=32,ReturnedObservation=32,BodyChars=body.Length,BodySha256=Digest(body)}});
        check(TenetQueryReceipt(Query(old,true),old,null)=="OriginalMissOnly","173.original");
        check(TenetQueryReceipt(Query(now),now,null)=="ReadOnlyHintDelivered","173.hint");
        check(TenetQueryReceipt(Query(now),now,"Pending")=="NoNextReceipt","173.pending");
        check(TenetQueryReceipt(Query(now),now+"!",null)=="Unbound","173.digest");
        check(TenetQueryReceipt(Query(now,n:1),now,null)=="Unbound" && TenetQueryReceipt(Query(now,success:true),now,null)=="Unbound","173.not-an-order");
        int counter=0;
        foreach(var (from,to) in new[]{("Name02","Name01"),("T17","T18"),("E2","E1"),("F17","F16"),("Tier 1","Tier 2"),
            ("Tenet04","Tenet02"),("Tenet02","Tenet07"),("Tier1_","Tier3_"),("No order sent.","Order sent."),("religionAffinity","tenet")}){
            var altered=now.Replace(from,to);
            check(TenetQueryReceipt(Query(altered),altered,null)=="DifferentFormat","173.mismatch-"+(++counter));
        }
    }
}
