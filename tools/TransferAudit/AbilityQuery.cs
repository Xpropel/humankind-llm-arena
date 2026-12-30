using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // A successful generic empire page does not answer an ability query.
    static string? AbilityPanelBody(J tool,string tab,string source)
    {
        var original=source;
        var d=tool.P("Delivery");int t=tool.I("Turn"),e=tool.I("EmpireIndex"),f=d.I("InputFrame");
        if(!UniqueKeys(tool) || tool.I("Round")<1 || t<1 || e<0 || f<0 ||
           d.I("ReturnedFrame")!=f || d.I("InputObservation")<1 || d.I("InputObservation")!=d.I("ReturnedObservation") ||
           Stamp(d,"InputCapturedAtUtc") is not {} captured || Stamp(d,"ReturnedCapturedAtUtc")!=captured ||
           VerifiedBody(d,original)!=original)return null;
        if(PanelAnswer(tool,source,out var inner) is "InvalidPanelProof" or "UnseparatedNotice")return null;
        source=inner;
        if(!source.Contains("[Player view",StringComparison.OrdinalIgnoreCase) &&
           !source.Contains("[Panel input",StringComparison.OrdinalIgnoreCase) &&
           !source.Contains("[Superseded",StringComparison.OrdinalIgnoreCase))return source;
        if(tab is not ("military" or "empire" or "cities" or "territories" or
               "cultures" or "technology" or "research" or "economy" or "resources" or "treasury" or "diplomacy" or
               "religion" or "trade" or "civics" or "notifications" or "events" or "wonders"))return null;
        string text=source.Replace("\r\n","\n");
        string label=tab=="military" && text.StartsWith("[Player view ",StringComparison.Ordinal)?"Player view":"Panel input";
        string header=FormattableString.Invariant($"[{label} T{t} E{e} F{f}]\n");
        if(!text.StartsWith(header,StringComparison.Ordinal) || text.Contains('\r'))return null;
        string part=text[header.Length..];
        if(part.Length==0 || part.Contains("[Panel input",StringComparison.OrdinalIgnoreCase) ||
           part.Contains("[Player view",StringComparison.OrdinalIgnoreCase) ||
           part.Contains("[Superseded",StringComparison.OrdinalIgnoreCase))return null;
        return part;
    }

    static string AbilityLookup(J tool,string body)
    {
        if(tool.S("ToolName")!="view_panel")return "Skip";
        var x=Parse(tool.S("ArgumentsJson"));string panel=x.S("tab").Trim().ToLowerInvariant();
        string key=x.S("targetId").Trim();
        if(!key.StartsWith("ability_fx:",StringComparison.OrdinalIgnoreCase))return "Skip";
        if(!UniqueKeys(x) || !IsReadyFlag(tool,"Succeeded") || !tool.P("Delivery").Known() ||
           tool.P("OrderRows").D()!=0 || string.IsNullOrEmpty(body))return "Unbound";
        if(AbilityPanelBody(tool,panel,body) is not {} panelText)return "Unbound";
        body=panelText;
        if(body.TrimStart().StartsWith("- ",StringComparison.Ordinal) ||
            body.Contains("This exact read has failed",StringComparison.OrdinalIgnoreCase) ||
            body.Contains("[Rechecked.",StringComparison.OrdinalIgnoreCase))return "Unbound";
        if(panel!="diplomacy"){
            if(tool.B("Succeeded"))return "IgnoredAbilityFilter";
            if(tool.S("ErrorCode")!="WrongAbilityPanel")return "OtherRefusal";
            return body.StartsWith("ERROR [WrongAbilityPanel]",StringComparison.Ordinal) &&
                body.Contains("view_panel(tab=\"cultures\")") && body.Contains("view_panel(tab=\"diplomacy\"") &&
                !body.Contains("## Diplomatic Ability Effect Preview:")?"CorrectedRoute":"MissingGuidance";
        }
        if(!tool.B("Succeeded"))return "OtherRefusal";
        string[] q=key.Split(':',StringSplitOptions.TrimEntries);
        if(q.Length!=3 || int.TryParse(q[^1],out _))return "AlternateSelector";
        // Mirror NativeExtrasChecks.TryResolveAgreementPair. The rendered title
        // contains the canonical catalog name, with no optional selector prefix.
        const string prefix="DiplomaticAbility_",title="## Diplomatic Ability Effect Preview: ";
        string ability=q[2].StartsWith(prefix,StringComparison.OrdinalIgnoreCase)?q[2][prefix.Length..]:q[2];
        static bool Name(string s)=>s.Length>0 && s.All(c=>char.IsAsciiLetterOrDigit(c) || c=='_');
        if(!Name(q[1]) || !Name(ability))return "Unbound";
        int first=body.IndexOf(title,StringComparison.OrdinalIgnoreCase);
        if(first<0 || first!=body.LastIndexOf(title,StringComparison.OrdinalIgnoreCase))return "UnrelatedAbility";
        string heading=$"{title}`{q[1]}` / `{ability}` ";
        return body.Replace("\r\n","\n").Split('\n').Any(s=>s.StartsWith(heading,StringComparison.OrdinalIgnoreCase))?
            "RequestedAgreement":"UnrelatedAbility";
    }
    void CheckAbilityLookup(J tool,string body,string? delivery)
    {
        if(tool.S("ToolName")!="view_panel" || delivery!=null)return;
        string result=AbilityLookup(tool,body);
        if(result=="Skip")return;
        bool good=result is "CorrectedRoute" or "RequestedAgreement";
        CheckValue("AbilityQuery",tool.I("Turn"),tool.I("EmpireIndex"),tool.I("Round"),tool.P("Delivery").I("InputFrame"),
            result,"specific",good?"specific":result,result is "Unbound" or "OtherRefusal" or "AlternateSelector"?result:null);
    }
    static string AbilityTextControl(J input,string value)
    {
        // Content mutation tests use a fresh complete synthetic delivery for
        // every variant, so they reach the title parser and never pass on a bad hash.
        const string at="2026-12-26T04:00:00Z";
        var tool=System.Text.Json.JsonSerializer.SerializeToElement(new{
            ToolName=input.S("ToolName"),Succeeded=input.B("Succeeded"),OrderRows=input.I("OrderRows"),Turn=11,
            Round=1,EmpireIndex=1,ErrorCode=input.S("ErrorCode"),ArgumentsJson=input.S("ArgumentsJson"),
            Delivery=new{Schema=1,InputFrame=4,ReturnedFrame=4,InputObservation=12,ReturnedObservation=12,
                InputCapturedAtUtc=at,ReturnedCapturedAtUtc=at,BodyChars=value.Length,BodySha256=Digest(value)}});
        return AbilityLookup(tool,value);
    }

    static void AbilityQueryControls(Action<bool,string> check)
    {
        J Invoke(string tab,string key,bool ok)=>System.Text.Json.JsonSerializer.SerializeToElement(new{ToolName="view_panel",Succeeded=ok,
            OrderRows=0,Delivery=new{InputFrame=4},ErrorCode=ok?"":"WrongAbilityPanel",
            ArgumentsJson=System.Text.Json.JsonSerializer.Serialize(new{tab,targetId=key})});
        string actual="## Diplomatic Ability Effect Preview: `Military` / `AllowHealingAndUpgrade` (Level=`6`)";
        var valid=Invoke("diplomacy","ability_fx:Military:AllowHealingAndUpgrade",true);
        check(AbilityTextControl(valid,actual)=="RequestedAgreement","ability.real");
        check(AbilityTextControl(valid,actual+"\n"+actual)=="UnrelatedAbility" &&
            AbilityTextControl(valid,actual.Replace("Military","Economical"))=="UnrelatedAbility" &&
            AbilityTextControl(valid,actual.Replace("AllowHealingAndUpgrade","similar"))=="UnrelatedAbility","ability.mutation");
        foreach(var tab in new[]{"rules","empire","military","cities"}){
            string k="ability_fx:scientist_science_mode";
            check(AbilityTextControl(Invoke(tab,k,true),"## E1 | Turn 11")=="IgnoredAbilityFilter","ability.unrelated."+tab);
            var negative=Invoke(tab,k,false);
            check(AbilityTextControl(negative,"ERROR [WrongAbilityPanel] view_panel(tab=\"diplomacy\") view_panel(tab=\"cultures\")")=="CorrectedRoute" &&
                AbilityTextControl(negative,"missing")=="MissingGuidance","ability.corrected."+tab);
        }
    }
}