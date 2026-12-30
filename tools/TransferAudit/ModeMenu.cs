using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    sealed record ModeCardReading(string Id,string Ability,string State,bool Stamped,decimal?[] Amounts,bool NamesQueue);
    readonly List<object> modeReceipts=[];
    const string Legality="- **`use_affinity` Target Legality** (";
    const string PriceNumber=@"(\?|-?(?:0|[1-9]\d{0,10})(?:\.\d{1,3})?)";
    static readonly Regex RawModeRates=new("^city raw Ind="+PriceNumber+"/Sci="+PriceNumber+"/Money="+PriceNumber+"$",
        RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);
    static readonly Regex QueueModeRates=new("^queue input Ind="+PriceNumber+"/city Sci="+PriceNumber+"/city Money="+PriceNumber+"$",
        RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);
    static readonly Regex AdjustedModeRates=new("^city before->after Ind="+PriceNumber+"->"+PriceNumber+"/Sci="+PriceNumber+"->"+PriceNumber+"$",
        RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);
    static readonly Regex NamedModeRates=new(@"^city Ind \(base="+PriceNumber+", with affinity="+PriceNumber+
        @"\)/Sci \(base="+PriceNumber+", with affinity="+PriceNumber+@"\)$",
        RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);
    static readonly Regex EmpireModeRates=new("^empire net Research="+PriceNumber+"/Money="+PriceNumber+"$",
        RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);

    // Read just one complete, authenticated menu. Never infer the activation
    // benefit from the two yield columns on a menu.
    static ModeCardReading[]? ReadModeMenu(J tool,string body,int seat,int turn,int frame)
    {
        var receipt=tool.P("Delivery");
        if(tool.S("ToolName")!="view_panel" || !tool.B("Succeeded") || tool.I("Turn")!=turn || turn<1 ||
            tool.I("EmpireIndex")!=seat || seat<0 || frame<0 || receipt.I("InputFrame")!=frame || receipt.I("ReturnedFrame")!=frame ||
            receipt.I("InputObservation")<1 || receipt.I("InputObservation")!=receipt.I("ReturnedObservation") ||
            Stamp(receipt,"InputCapturedAtUtc")==null || Stamp(receipt,"InputCapturedAtUtc")!=Stamp(receipt,"ReturnedCapturedAtUtc") ||
            VerifiedBody(receipt,body)!=body)return null;
        var args=Parse(tool.S("ArgumentsJson"));
        if(!UniqueKeys(args) || args.S("tab")!="cultures" || args.S("targetId") is not ("" or "stars") ||
            args.P("page").Known() && args.P("page").D()!=1 || args.P("targetId").Known() && args.P("targetId").ValueKind!=JsonValueKind.String)
            return null;
        var lines=body.Replace("\r\n","\n").Split('\n');
        if(lines.Length<4 || lines[0]!=$"[Panel input T{turn} E{seat} F{frame}]" || lines[1]!="[Panel page 1/1]" ||
            !lines[2].StartsWith("## Era Stars & Culture Evolution Panel (Current Era ",StringComparison.Ordinal) ||
            lines[2].Contains("[Filter=stars]")!=(args.S("targetId")=="stars") ||
            lines.Skip(2).Any(x=>x.StartsWith("[Panel ",StringComparison.Ordinal)))return null;
        var candidates=lines.Where(x=>x.StartsWith(Legality,StringComparison.Ordinal)).ToArray();
        if(candidates is not [var head])return null;
        bool science=head.StartsWith(Legality+"`Scientist`",StringComparison.Ordinal);
        string ability=science?ScientistMode:BuilderMode;
        string key=science?"ScienceMode":"IndustryMode";
        string label=science?"Scientist":"Builder";
        string open=Legality+$"`{label}` — engine own-target/adjacency/sphere/cooldown/budget facts): {ability} | ready ";
        if(!head.StartsWith(open,StringComparison.Ordinal))return null;
        string list=head[open.Length..];int slash=list.IndexOf(" | ",StringComparison.Ordinal);
        if(slash<1)return null;
        string[] count=list[..slash].Split('/');
        if(count.Length!=2 || !int.TryParse(count[0],out int ready) || !int.TryParse(count[1],out int total) ||
            total<1 || ready<0 || ready>total || total>10000)return null;
        var items=new List<ModeCardReading>();int readies=0;bool? namedStyle=null;
        foreach(string row in list[(slash+3)..].Split(" · ",StringSplitOptions.None)){
            string[] fields=row.Split(" / ",StringSplitOptions.None);
            if(fields.Length<5 || !fields[0].StartsWith("cityId=",StringComparison.Ordinal))return null;
            string id=fields[0][7..];
            if(!PositiveId(id))return null;
            if(fields[1] is "ready" or "ready to switch off")readies++;
            bool queue=row.Contains("queue input Ind=",StringComparison.Ordinal);
            bool named=row.Contains("city Ind (base=",StringComparison.Ordinal);
            if(namedStyle.HasValue && namedStyle.Value!=named || named && (!queue || row.Contains("before->after")))return null;
            namedStyle=named;
            string tag=queue?"queue input Ind=":"city raw Ind=";
            int offset=Array.FindIndex(fields,x=>x.StartsWith(tag,StringComparison.Ordinal));
            if(offset<2 || offset+2>=fields.Length || fields.Count(x=>x.Contains(tag))!=1 ||
                queue && row.Contains("city raw Ind=") ||
                fields.Count(x=>x.Contains(named?"city Ind (base=":"city before->after Ind="))!=1 || fields.Count(x=>x.Contains("empire net Research="))!=1)
                return null;
            string state="";bool stamped=row.Contains("current modifiers only") || row.Contains("Switch outcome");
            if(stamped){
                string[] values=["ON","OFF","unknown"];
                string? text=values.SingleOrDefault(v=>fields[offset-1]==$"{key} {v} at F{frame}. Switch outcome unpreviewed");
                if(text==null || fields.Count(x=>x.Contains("Switch outcome"))!=1 ||
                    text=="ON" && fields[1]=="ready" || text!="ON" && fields[1]=="ready to switch off" ||
                    text=="unknown" && fields[1]=="ready")return null;
                state=text.ToLowerInvariant();
            }
            string prefix=stamped?$"Same frame F{frame}, current modifiers only | ":"";
            if(!fields[offset+1].StartsWith(prefix,StringComparison.Ordinal))return null;
            if(queue && !stamped)return null;
            var inputs=new[]{(queue?QueueModeRates:RawModeRates).Match(fields[offset]),(named?NamedModeRates:AdjustedModeRates).Match(fields[offset+1][prefix.Length..]),
                EmpireModeRates.Match(fields[offset+2])};
            if(inputs.Any(m=>!m.Success))return null;
            var amounts=inputs.SelectMany(m=>m.Groups.Cast<Group>().Skip(1).Select(g=>DecimalOf(g.Value))).ToArray();
            items.Add(new(id,ability,state,stamped,amounts,queue));
        }
        return items.Count==total && readies==ready && UniquePositive(items.Select(x=>x.Id)) &&
            items.Select(x=>(x.Stamped,x.NamesQueue)).Distinct().Count()==1?items.ToArray():null;
    }
    void CheckModeMenu(J tool,string body,string? delivery)
    {
        if(delivery!=null || !tool.B("Succeeded") || tool.S("ToolName")!="view_panel" ||
            !body.Contains(Legality+"`Builder`") && !body.Contains(Legality+"`Scientist`") ||
            !body.Contains("city raw Ind=") && !body.Contains("queue input Ind="))return;
        int turn=tool.I("Turn"),seat=tool.I("EmpireIndex"),round=tool.I("Round"),seq=tool.I("ProviderCallSequence");
        var receipt=tool.P("Delivery");int frame=receipt.I("InputFrame");
        var menu=ReadModeMenu(tool,body,seat,turn,frame);
        void Report(string group,string key,string from,string shown,string? status=null)=>
            CheckValue(group,turn,seat,round,frame,key,from,shown,status);
        const string simGroup="CityModeToModel",feedGroup="CityModeProjection";
        if(menu==null){
            Report(simGroup,"Receipt","one-page","","PartialOrUnrecognized");return;
        }
        bool paired=ReferenceAt(turn,seat,frame,Stamp(receipt,"InputCapturedAtUtc"),"ModePanel",out var sample,out string timing);
        var source=paired?sample.List("Seats").SingleOrDefault(x=>x.I("Seat")==seat):default;
        var sim=source.P("Simulation");int scale=sample.I("One");
        if(!paired || timing!="AsOf" || scale<1 || !PublishedAt(sim.I("Frame"),frame) ||
            sim.I("EconomicReadback")!=1 || !HasRows(source,"OwnSites") || !HasRows(sim,"Settlements")){
            Report(simGroup,"Clock","AsOf",timing,timing=="AsOf"?"Unavailable":timing);return;
        }
        var shown=menu.Select(x=>x.Id).Order().ToArray();
        bool Roster(J origin,string key)=>UniquePositive(origin.List(key).Select(x=>x.P("Id").Value())) &&
            shown.SequenceEqual(origin.List(key).Where(x=>x.S("Status")=="City").Select(x=>x.P("Id").Value()).Order());
        if(!Roster(sim,"Settlements") || !Roster(source,"OwnSites")){
            Report(simGroup,"Roster","bound","different");return;
        }
        foreach(var row in menu){
            int start=checks.Count;
            string id=row.Id,prefix=id+".";
            var city=Identified(source,"OwnSites",id);
            var direct=Identified(sim,"Settlements",id);
            if(!BindSite(new(id,"City",city.I("Column"),city.I("Row"),0),sim,source,seat,frame)){
                Report(simGroup,prefix+"Position","bound","different");continue;
            }
            var amounts=row.Amounts;
            void NumberFact(string group,int i,string label,J raw){
                var value=NativeDecimal(raw,scale);
                Report(group,prefix+label,value.HasValue?Number(value.Value):"",
                    amounts[i] is decimal printed?Number(printed):"",!value.HasValue?"Unavailable":null);
            }
            string[] keys=["Industry","Science","Money"];
            for(int i=0;i<3;i++)
                NumberFact(feedGroup,i,keys[i],city.P("Measures").P(keys[i]));
            // The raw simulation fields and the public settlement fields
            // can differ even while both are current. Check the published
            // queue and science from the same frame, never the most similar value.
            var mapped=sample.I("ModeReadback")==1?PublishedYield(direct,scale):null;
            void FinalRate(int i,string label,decimal? expected)=>
                Report(simGroup,prefix+label,expected is decimal n?Number(n):"",
                    amounts[i] is decimal printed?Number(printed):"",expected.HasValue?null:"Unavailable");
            FinalRate(0,"Queue",mapped?.Queue);
            FinalRate(1,"Science",mapped?.Research);
            NumberFact(simGroup,2,"Money",direct.At("Output.Money"));
            if(row.NamesQueue){
                FinalRate(3,"BeforeIndustry",mapped?.BaseIndustry);
                FinalRate(5,"BeforeScience",mapped?.BaseScience);
            }
            NumberFact(feedGroup,3,"BaseIndustry",city.At("Measures.ProductionNetBeforeAffinityBonus"));
            NumberFact(feedGroup,5,"BaseScience",city.At("Measures.ScienceNetBeforeAffinityBonus"));
            NumberFact(feedGroup,7,"ResearchNet",source.P("ResearchNet"));
            NumberFact(feedGroup,8,"MoneyNet",source.P("MoneyNet"));
            NumberFact(simGroup,7,"ResearchNet",sim.At("Balances.ResearchRate"));
            NumberFact(simGroup,8,"MoneyNet",sim.At("Balances.EconomyRate"));
            bool enhanced=sample.I("ModeReadback")==1;
            if(enhanced){
                NumberFact(simGroup,4,"AdjustedIndustry",direct.At("Modes.Industry"));
                NumberFact(simGroup,6,"AdjustedScience",direct.At("Modes.Science"));
                if(row.Stamped){
                    bool science=row.Ability==ScientistMode;
                    var state=city.P("Modes").P(science?"Scientist":"Builder").P("IsToggledOn");
                    Report(feedGroup,prefix+"Switch",ModeBool(state),row.State);
                    Report(simGroup,prefix+"Mode",ModeBool(direct.At(science?"Modes.Flags.Science":"Modes.Flags.Industry")),row.State);
                }
            }
            var checkedFields=checks.Skip(start).ToArray();
            modeReceipts.Add(new{Turn=turn,Seat=seat,Round=round,Call=seq,Frame=frame,City=id,row.Ability,
                Revision=sample.I("Revision"),At=Stamp(receipt,"InputCapturedAtUtc"),SampleAt=Stamp(sample,"Utc"),
                BodySha256=receipt.S("BodySha256"),SampleSha256=Digest(source.GetRawText()),
                StateLabel=row.Stamped,row.NamesQueue,IndependentRates=enhanced && mapped!=null,IndependentFlag=enhanced && row.Stamped,
                NativeMatches=checkedFields.Count(x=>x.Stage==feedGroup && x.Status=="Match"),
                DirectMatches=checkedFields.Count(x=>x.Stage==simGroup && x.Status=="Match"),
                Conflicts=checkedFields.Count(x=>x.Status=="Mismatch"),Unavailable=checkedFields.Count(x=>x.Status is not ("Match" or "Mismatch")),
                AllRateColumns=enhanced && row.Stamped && checkedFields.Length==(row.NamesQueue?18:16) && checkedFields.All(x=>x.Status=="Match")});
        }
    }
}
