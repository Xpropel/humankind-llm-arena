using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    // A scope hint is distinct from a successful definition card. Preserve
    // the original failure including for builds which predate the hint.
    static string ClassifyModeHint(J tool,string body)
    {
        if(tool.S("ToolName")!="inspect_definition" || tool.S("ErrorCode")!="DefinitionNotFound")return "Skip";
        var input=Parse(tool.S("ArgumentsJson"));
        if(input.S("definitionType")!="status" ||
            input.S("definitionName").Split('_') is not ["Status","City" or "Settlement" or "Empire",var key] ||
            key is not ("ScienceMode" or "IndustryMode"))return "Skip";
        string name=input.S("definitionName"),ability=key=="ScienceMode"?ScientistMode:BuilderMode;
        var d=tool.P("Delivery");int frame=d.I("InputFrame"),turn=tool.I("Turn"),seat=tool.I("EmpireIndex");
        if(turn<1 || seat<0 || frame<0 || d.I("ReturnedFrame")!=frame || d.I("InputObservation")<1 ||
            d.I("InputObservation")!=d.I("ReturnedObservation") || tool.P("Succeeded").ValueKind!=JsonValueKind.False ||
            !UniqueKeys(input) || tool.P("OrderRows").D()!=0 || VerifiedBody(d,body)!=body)return "Unbound";
        string text=body.Replace("\r","");
        if(!text.StartsWith("ERROR [DefinitionNotFound]",StringComparison.Ordinal) ||
            !text.Contains($"- Type=`status` | Name=`{name}`\n") || text.Contains("SUCCESS:") ||
            !text.Contains("no order was dispatched"))return "ChangedFailure";
        const string hint="For this city mode, use view_panel(tab=\"cultures\").";
        var parts=text.Split(hint,StringSplitOptions.None);
        if(parts.Length==1)return text.Contains("Current culture ability T")?"Misrouted":"NoModeHint";
        return parts.Length==2 && parts[1].Contains("The status lookup failed and sent no order.") &&
            parts[1].Split("Current culture ability T",StringSplitOptions.None).Length==2 &&
            parts[1].Contains($"Current culture ability T{turn} E{seat} F{frame}. Ability `{ability}`") &&
            parts[1].Contains($"\n{ability} | ready ") && !parts[1].Contains(ability==ScientistMode?BuilderMode:ScientistMode)
            ?"ScopedReminder":"Misrouted";
    }

    void CheckModeHint(J tool,string body,string? delivery)
    {
        if(delivery!=null)return;
        string value=ClassifyModeHint(tool,body);
        if(value=="Skip")return;
        CheckValue("MissingModeLookup",tool.I("Turn"),tool.I("EmpireIndex"),tool.I("Round"),tool.P("Delivery").I("InputFrame"),
            value,"linked",value=="ScopedReminder"?"linked":"different",value is "NoModeHint" or "Unbound"?value:null);
    }
    static void ModeHintControls(Action<bool,string> check)
    {
        string message="ERROR [DefinitionNotFound]: failed\n- Type=`status` | Name=`Status_City_ScienceMode`\n- READ-ONLY: no order was dispatched";
        string extra="\nFor this city mode, use view_panel(tab=\"cultures\"). The status lookup failed and sent no order."+
            "\nCurrent culture ability T11 E1 F67. Ability `scientist_science_mode`\nscientist_science_mode | ready 1/1";
        J Tool(string body,int count=0,bool sent=false)=>JsonSerializer.SerializeToElement(new{
            ToolName="inspect_definition",ErrorCode="DefinitionNotFound",Succeeded=sent,OrderRows=count,Turn=11,EmpireIndex=1,
            ArgumentsJson="{\"definitionType\":\"status\",\"definitionName\":\"Status_City_ScienceMode\"}",
            Delivery=new{Schema=1,InputFrame=67,ReturnedFrame=67,InputObservation=67,ReturnedObservation=67,BodyChars=body.Length,BodySha256=Digest(body)}});
        var full=message+extra;
        check(ClassifyModeHint(Tool(message),message)=="NoModeHint" &&
            ClassifyModeHint(Tool(full),full)=="ScopedReminder","64.old-new-hint");
        check(ClassifyModeHint(Tool(full,1),full)=="Unbound" && ClassifyModeHint(Tool(full,0,true),full)=="Unbound" &&
            ClassifyModeHint(Tool(full),message)=="Unbound","64.observation");
        foreach(var (key,wrong) in new[]{("T11","T12"),("E1","E2"),("F67","F66"),("scientist_science_mode","builder_industry_mode"),
            ("sent no order","placed an order"),("no order was dispatched","SUCCESS:"),("Status_City_","Status_Unit_")}){
            string changed=full.Replace(key,wrong);
            check(ClassifyModeHint(Tool(changed),changed) is "ChangedFailure" or "Misrouted","64.crosscheck-"+key);
        }
    }
}