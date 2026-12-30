using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // A receipt proves the choice of an object, not the correctness of its simulation
    // effects. Static aliases and city scope are separate from the object header.
    private sealed record DefinitionResult(string Kind,string Object,string Scope,bool MorePages=false);
    private sealed record DefinitionTrace(int Call,int Receiver,int Seat,int Turn,int Round,int Frame,int Observation,
        string Ticket,DefinitionResult Result);
    private readonly List<DefinitionTrace> definitionTraces=[];
    private static readonly TimeSpan DefinitionLimit=TimeSpan.FromMilliseconds(200);
    private static Match DefLine(string s,string pattern)=>Regex.Match(s,@"\A"+pattern+@"\z",
        RegexOptions.CultureInvariant,DefinitionLimit);
    private static bool DefKey(string text)=>DefLine(text,@"[A-Za-z0-9_.:-]{1,160}").Success;
    private static bool DefInteger(string text,out long value)=>
        long.TryParse(text,NumberStyles.None,CultureInfo.InvariantCulture,out value) &&
        value>=0 && value.ToString(CultureInfo.InvariantCulture)==text;

    // The caller already validated both provider envelopes, the exact typed echo,
    // original digest, and the id uniqueness in a seat/turn/phase stream.
    private static bool DefinitionPhase(J call){
        int phase=call.I("SubPhaseIndex");
        var raw=call.P("SubPhase");
        return phase>0 && raw.ValueKind==JsonValueKind.Number && raw.TryGetInt64(out long value) &&
            value==phase && call.S("PhaseKind")==(phase==1?"Interactive":"WakeUp");
    }
    private static bool DefNext(J source,J receiver,J tool,bool wholeBatch,bool contiguous,bool immediate)=>
        wholeBatch && contiguous && immediate && source.I("CallSequence")>0 &&
        source.I("CallSequence")==tool.I("ProviderCallSequence") && receiver.I("CallSequence")>source.I("CallSequence") &&
        source.I("CallIndexWithinTurn")>0 && receiver.I("CallIndexWithinTurn")==1+source.I("CallIndexWithinTurn") &&
        source.I("Round")==tool.I("Round") && receiver.I("Round")==source.I("Round")+1 &&
        source.I("EmpireIndex")==tool.I("EmpireIndex") && receiver.I("EmpireIndex")==source.I("EmpireIndex") &&
        source.I("Turn")==tool.I("Turn") && receiver.I("Turn")==source.I("Turn") && DefinitionPhase(source) &&
        DefinitionPhase(receiver) && receiver.I("SubPhaseIndex")==source.I("SubPhaseIndex") &&
        (!tool.P("SubPhaseIndex").Known() || tool.I("SubPhaseIndex")==source.I("SubPhaseIndex"));

    private void NoteDefinition(J tool,J source,J receiver,string body,string? state,bool oneToOne,bool contiguous,bool immediate)
    {
        if(tool.S("ToolName")!="inspect_definition" || !tool.B("Succeeded"))return;
        var d=tool.P("Delivery");
        bool seen=state==null && DefNext(source,receiver,tool,oneToOne,contiguous,immediate);
        var result=seen?IdentifyDefinition(tool,body):new DefinitionResult("Unknown",
            state is "LastBatch" or "WakeBoundary" or "Pending" or "NoFollowingRequest"?"NoFollowingRequest":"Unbound","Unknown");
        definitionTraces.Add(new(tool.I("ProviderCallSequence"),seen?receiver.I("CallSequence"):-1,tool.I("EmpireIndex"),
            tool.I("Turn"),tool.I("Round"),d.I("InputFrame"),d.I("InputObservation"),
            ToolDigest(tool.S("ToolCallId"),tool.S("ToolName"),tool.S("ArgumentsJson")),result));
    }

    private static DefinitionResult IdentifyDefinition(J tool,string text)
    {
        var bad=new DefinitionResult("Unknown","Unbound","Unknown");
        var d=tool.P("Delivery");
        int frame=d.I("InputFrame"),e=tool.I("EmpireIndex"),t=tool.I("Turn");
        if(tool.S("ToolName")!="inspect_definition" || !tool.B("Succeeded") || tool.S("ErrorCode")!="" ||
           tool.P("PendingVerification").ValueKind is not (JsonValueKind.Undefined or JsonValueKind.False) ||
           tool.P("IsEndTurnGate").ValueKind is not (JsonValueKind.Undefined or JsonValueKind.False) ||
           tool.P("ErrorCode").ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Null or JsonValueKind.String) ||
           tool.I("Round")<1 || tool.I("OrderRows")!=0 || tool.I("VerifiedActions")!=0 || e<0 || t<=0 || frame<0 ||
           d.I("InputObservation")<=0 || d.I("ReturnedObservation")!=d.I("InputObservation") ||
           d.I("ReturnedFrame")!=frame || Stamp(d,"InputCapturedAtUtc") is not {} now ||
           now!=Stamp(d,"ReturnedCapturedAtUtc") || text.Length is 0 or >65536 || VerifiedBody(d,text)!=text)
            return bad;
        J a;
        try{a=Parse(tool.S("ArgumentsJson"));}
        catch(JsonException){return bad;}
        if(a.ValueKind!=JsonValueKind.Object || !UniqueKeys(a))return bad;
        string typ=a.S("definitionType"), key=a.S("definitionName"), city=a.S("contextCityId"),choice=a.S("choiceName");
        if(typ is not ("constructible" or "era" or "unit" or "faction" or "tenet" or "civic" or
            "grievance" or "resource" or "naturalWonder" or "technology" or "status") || !DefKey(key) ||
            a.EnumerateObject().Any(x=>x.Name is not ("definitionType" or "definitionName" or "choiceName" or "contextCityId" or "page" or "maxLines")))
            return new("Other","UnsupportedSelection","Unknown");
        var missing=new DefinitionResult(typ,"UnsupportedFormat","Unknown");
        static int Positive(J value,int fallback,int max){
            if(value.ValueKind==JsonValueKind.Undefined)return fallback;
            string token=value.ValueKind==JsonValueKind.Number?value.GetRawText():
                value.ValueKind==JsonValueKind.String?value.GetString()!:"";
            return DefInteger(token,out long n) && n>0 && n<=max?(int)n:-1;
        }
        int page=Positive(a.P("page"),1,999999),cap=Positive(a.P("maxLines"),0,500);
        var later=new DefinitionResult(typ,"LaterOrInvalidPage","Unknown");
        if(cap<0 || page<1 || page>1 && (page!=2 || cap!=1 || city==""))return later;
        if(a.P("choiceName").ValueKind!=JsonValueKind.Undefined && (typ!="civic" || !DefKey(choice)) ||
           a.P("contextCityId").ValueKind!=JsonValueKind.Undefined && (typ!="constructible" || !DefInteger(city,out long id) || id<1))
            return bad;
        string normalized=text.Replace("\r\n","\n",StringComparison.Ordinal);
        if(normalized.Any(c=>c!='\n' && (char.IsControl(c) || c is '\u2028' or '\u2029')))return bad;
        string[] lines=normalized.Split('\n');
        int At(string prefix)=>lines.Count(x=>x.TrimStart().StartsWith(prefix,StringComparison.OrdinalIgnoreCase));
        if(lines.Length<2 || cap>0 && lines.Length-1>cap || At("[Definition page ")!=1)return missing;
        var header=DefLine(lines[0],@"\[Definition page ([1-9][0-9]{0,5})/([1-9][0-9]{0,5})(?: \| next page=([1-9][0-9]{0,5}))?\](?: (- Own settlement contextCityId=.+))?");
        if(!header.Success || header.Groups[1].Value!=page.ToString(CultureInfo.InvariantCulture) ||
            !DefInteger(header.Groups[2].Value,out long total) || total<page)return missing;
        bool more=total>page,inline=header.Groups[4].Success;
        if(header.Groups[3].Value!=(more?(page+1).ToString(CultureInfo.InvariantCulture):"") || inline && cap!=1)return missing;
        int p=1;
        string target=tool.S("TargetKey");
        string scope=city==""?"NotRequested":"CityNotReported";
        var conflict=new DefinitionResult(typ,"Conflict",city==""?"NotRequested":"CityConflict");
        bool panel=false;
        if(normalized.Contains("contextCityId",StringComparison.OrdinalIgnoreCase)){
            string tag=inline?header.Groups[4].Value:lines[p];
            if(city=="" || normalized.IndexOf("contextCityId",StringComparison.OrdinalIgnoreCase)!=normalized.LastIndexOf("contextCityId",StringComparison.OrdinalIgnoreCase) ||
               inline!=(cap==1) || target!=typ+":"+key)return conflict;
            string before=$"- Own settlement contextCityId={city} | E{e} T{t} | Input F{frame} | ";
            const string after=". Context only. Availability, placement and yield changes are not confirmed.";
            panel=tag==before+"Source=own panel"+after;
            if(!panel){
                string left=before+"Definition F";
                if(!tag.StartsWith(left,StringComparison.Ordinal) || !tag.EndsWith(after,StringComparison.Ordinal) ||
                    tag.Length<=left.Length+after.Length || !DefInteger(tag[left.Length..^after.Length],out long definition) ||
                    definition<frame || definition>int.MaxValue)return conflict;
            }
            if(!inline)p++;
            scope=panel?"ReportedPanelCity":"ReportedCity";
        }
        if(lines.Length<=p)return missing;
        if(!panel && normalized.Contains("Source=own panel",StringComparison.OrdinalIgnoreCase))return conflict;
        bool FragmentType(string line){
            string prefix=$"- Type=\u0060{typ}\u0060 | Definition=\u0060{key}\u0060";
            return line==prefix || line.StartsWith(prefix,StringComparison.Ordinal) &&
                DefLine(line[prefix.Length..],@" \| Localized=\x60[^\x60\r\n|]{1,240}\x60").Success;
        }
        int body=lines.Length-p;
        const string title="## Definition Inspection (READ-ONLY, no order dispatched)";
        const string family="National project family ";
        if(page==2){
            // Only an explicitly tagged type line. Other pages cannot complete a prior header.
            if(!inline || panel || total<4 || body!=1 || !FragmentType(lines[p]))
                return later;
            return new(typ,"TypeFragment","CityLabelOnly",more);
        }
        if(At(family)>0 || panel){
            if(typ!="constructible" || target!=typ+":"+key || At(family)!=1 ||
               lines[p]!=$"{family}{key} | E{e} T{t} frame {frame}" || scope=="ReportedCity" ||
               At("## Definition Inspection")+At("- Type=")+At("- Viewer=")+At("Era Star rule ")+At("Public objective formula ")!=0 ||
               body==1 && (!more || cap!=lines.Length-1))return conflict;
            return new(typ,"PanelFamilyHeader",scope,more);
        }
        if(typ=="civic" && (At("## Civic")>0 || At("### choice=")>0)){
            if(choice!="" || target!=typ+":"+key || more || text.Length>2500 ||
               !CivicComparisonHeaders(lines,key,e,t))return missing;
            return new(typ,"ComparisonHeaders",scope);
        }
        if(body<3){
            if(!more || cap!=lines.Length-1 || lines[p]!=title || target!=typ+":"+key ||
               body==2 && !FragmentType(lines[p+1]) ||
               body==1 && total<4 || choice!="")return missing;
            return new(typ,"HeaderFragment",scope=="ReportedCity"?"CityLabelOnly":scope,more);
        }
        if(body==3 && (!more || cap!=lines.Length-1))return missing;
        if(typ=="era" && (lines[p].StartsWith("Public objective formula ",StringComparison.Ordinal) ||
            lines[p].StartsWith("Era Star rule ",StringComparison.Ordinal)))
            return EraCardReceipt(lines,p,key,target,e,t,frame,more);

        if(lines[p]!="## Definition Inspection (READ-ONLY, no order dispatched)" || At("## Definition Inspection")!=1 ||
           At("- Type=")!=1 || At("- Viewer=")!=1 || At("Public objective formula ")!=0 || At("Era Star rule ")!=0)
            return missing;
        var match=DefLine(lines[p+1],@"- Type=\x60([A-Za-z]+)\x60 \| Definition=\x60([A-Za-z0-9_.:-]{1,160})\x60(?: \| Choice=\x60([A-Za-z0-9_.:-]{1,160})\x60)?(.*)");
        if(!match.Success || match.Groups[1].Value!=typ || match.Groups[3].Value!=choice ||
           !DefLine(lines[p+2],$@"- Viewer=E{e} \| Turn={t} \| Source=\x60Engine\x60(?: \| Lines=[0-9]+)?").Success)
            return conflict;
        string suffix=match.Groups[4].Value;
        // A displayed numeric choice identifier is distinct from the requested engine choice name.
        bool localized=DefLine(suffix,@" \| Localized=\x60[^\x60\r\n|]{1,240}\x60").Success;
        bool civicDisplay=typ=="civic" && choice.Length>0 &&
            DefLine(suffix,@" \| Civic title=\x60[\p{L}\p{Nd} &'’.,()·-]{1,100}\x60 \| Option=\x60[\p{L}\p{Nd} &'’.,()·-]{1,100}\x60 \| \x60choice=(?:0|[1-9][0-9]{0,8})\x60 \(identifier only\)").Success;
        if(suffix!="" && !localized && !civicDisplay)return conflict;
        string selected=match.Groups[2].Value;
        if(typ=="status" && page==1 && total==1 && scope=="NotRequested" && choice=="" && city=="" &&
           UniqueKeys(tool) && StatusAliasHeader(key,target,selected))
            return new(typ,"StatusAliasHeaderOnly",scope);
        if(target!=typ+":"+selected)return conflict;
        if(selected==key)return new(typ,choice.Length==0?"ExactHeader":"ExactChoice",scope,more);
        if(city!="")return conflict;
        // A canonical-name echo only. It cannot on its own verify the alias mapping.
        if(typ=="resource" && DefLine(key,@"Resource[0-9]{1,3}").Success &&
           DefLine(selected,@"(?:Luxury|Strategic)[0-9]{1,3}").Success)
            return new(typ,"CanonicalHeaderOnly",scope,more);
        return new(typ,"OtherName",scope,more);
    }
}
