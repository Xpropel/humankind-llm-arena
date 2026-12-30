using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Restrict this reader to a bound, unedited city-index reply. A receipt,
    // later settlement inspection or verbose catalog cannot supply its numbers.
    sealed record SiteHeader(string Id,string Status,int X,int Y,int Offset);
    sealed record SitePanel(int Turn,int Seat,int Round,int Sequence,int Frame,long Observation,
        string Id,string Status,int X,int Y,DateTimeOffset? Captured,string Body,bool AsOf,bool Matched)
    {
        // Diagnostic only. Keep both native bases beside the published rates, with no extra checks.
        [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public CityYieldProof? PublishedRates { get; init; }
    }
    readonly List<SitePanel> sitePanels=[];
    static readonly Regex IndexHeading=new(@"^### [^\r\n]+ \| ([A-Za-z]+) cityId=([1-9][0-9]{0,19}) @ \(([0-9]{1,7}),([0-9]{1,7})\)(?: \| [^\r\n]*)?$",
        RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);
    static SiteHeader[] Headers(string[] input)
    {
        var list=new List<SiteHeader>();
        for(int i=0;i<input.Length;i++){
            var m=IndexHeading.Match(input[i]);
            if(m.Success)list.Add(new(m.Groups[2].Value,m.Groups[1].Value,int.Parse(m.Groups[3].Value),int.Parse(m.Groups[4].Value),i));
        }
        return list.ToArray();
    }

    const string SingleIndexLabel="[Panel page 1/1] Settlement index only. Open a cityId separately at page=1.";

    static string? IndexPage(J tool,string content,int seat,int turn,int frame,bool complete=false)
    {
        if(tool.S("ToolName")!="view_panel" || !tool.B("Succeeded") || tool.I("EmpireIndex")!=seat ||
            tool.I("Turn")!=turn || turn<=0 || seat<0 || frame<0 || tool.At("Delivery.InputFrame").D()!=frame ||
            tool.At("Delivery.ReturnedFrame").D()!=frame || !Digest(content).Same(tool.At("Delivery.BodySha256").Value()))return null;
        var p=Parse(tool.S("ArgumentsJson"));
        if(!UniqueKeys(p) || p.S("tab")!="cities" || (p.P("targetId").Known() &&
           (p.P("targetId").ValueKind!=JsonValueKind.String || p.S("targetId").Trim()!="")))return null;
        string text=content.Replace("\r\n","\n");
        if(!text.StartsWith($"[Panel input T{turn} E{seat} F{frame}]\n[Panel page ",StringComparison.Ordinal) ||
            text.Split("\n[Panel input ",StringSplitOptions.None).Length!=1 ||
            text.Split("\n[Panel page ",StringSplitOptions.None).Length!=2)return null;
        var page=text.Split('\n',3);
        if(page.Length==3 && page[1]==SingleIndexLabel){
            // CityPageIdentity.SingleSelection adds exactly one sentence to this signed page.
            // Do not trim or replace it in the received text, or accept arbitrary page suffixes.
            string prefix=$"[Panel input T{turn} E{seat} F{frame}]\n{SingleIndexLabel}\n";
            if(!content.StartsWith(prefix,StringComparison.Ordinal) || content.Length-prefix.Length>14000 ||
               char.IsWhiteSpace(content[^1]))return null;
            var d=tool.P("Delivery");
            if(!complete || !WholeObject(p,1) || !UniqueKeys(tool) || tool.I("OrderRows")!=0 || tool.I("VerifiedActions")!=0 ||
               tool.S("ErrorCode")!="" || tool.I("ProviderCallSequence")<1 || tool.I("Round")<1 ||
               d.I("Schema")!=1 || d.I("BodyChars")!=content.Length || d.P("ReadAlert").Known() || d.P("PanelAlert").Known() ||
               d.I("InputObservation")<1 || d.I("ReturnedObservation")!=d.I("InputObservation") ||
               Stamp(d,"InputCapturedAtUtc") is not {} origin || Stamp(d,"ReturnedCapturedAtUtc")!=origin ||
               text.Contains('\r') || text.Contains('\0') || text.Split(SingleIndexLabel).Length!=2)return null;
            string[] lines=page[2].Split('\n');
            var ids=Headers(lines);
            if(ids.Length==0 || lines[0]!=$"## Your settlements | T{turn} | E{seat} | {ids.Length} records" ||
               lines.Count(x=>x.StartsWith("## ",StringComparison.Ordinal))!=1 ||
               lines.Count(x=>x.StartsWith("### ",StringComparison.Ordinal))!=ids.Length ||
               ids.Any(x=>!PositiveId(x.Id) || x.Status is not ("City" or "Camp")) ||
               ids.Select(x=>x.Id).Distinct().Count()!=ids.Length ||
               ids.Select(x=>(x.X,x.Y)).Distinct().Count()!=ids.Length)return null;
            return page[2];
        }
        if(page.Length!=3 || !int.TryParse(Match(page[1],@"^\[Panel page ([1-9]\d*)/[1-9]\d*\]$"),out int selected) ||
            !int.TryParse(Match(page[1],@"^\[Panel page [1-9]\d*/([1-9]\d*)\]$"),out int last) || selected>last ||
            selected>1 || p.P("page").Known() && p.P("page").Value()!="1" ||
            !page[2].StartsWith($"## Your settlements | T{turn} | E{seat} | ",StringComparison.Ordinal))return null;
        return page[2];
    }

    static bool BindSite(SiteHeader header,J sim,J cached,int seat,int frame)
    {
        if(!PositiveId(header.Id) || header.X<0 || header.Y<0 || sim.I("Seat")!=seat || !PublishedAt(sim.I("Frame"),frame) ||
           sim.I("EconomicReadback")!=1 || cached.I("Seat")!=seat)return false;
        var current=Identified(sim,"Settlements",header.Id);var projected=Identified(cached,"OwnSites",header.Id);
        return new[]{current,projected}.All(x=>x.Known() && x.S("Status")==header.Status &&
            x.I("Column")==header.X && x.I("Row")==header.Y);
    }

    static (string Label,string[] Values)? IndexLines(string[] lines)
    {
        if(lines.Count(x=>x.StartsWith("Pop=",StringComparison.Ordinal))!=1)return null;
        string numbers=lines.Single(x=>x.StartsWith("Pop=",StringComparison.Ordinal));
        const string number=@"([+-]?[0-9]+(?:\.[0-9]+)?|\?)";
        const string common=@"^Pop="+number+"/"+number+@" \| Stability="+number;
        const string rest=@" \| F/I/M/S="+number+"/"+number+"/"+number+"/"+number+@", Influence=[^\r\n,]*, Faith="+number;
        static Match One(string s,string exp)=>Regex.Match(s,exp,RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);
        static string[] Fields(Match parsed)=>parsed.Groups.Cast<Group>().Skip(1).Select(g=>g.Value).ToArray();
        var old=One(numbers,common+@"% → "+number+@"% [^|\r\n]*"+rest+@", Growth="+number+"$");
        var delta=lines.Where(x=>x.StartsWith("NetFood=",StringComparison.Ordinal)).ToArray();
        if(old.Success && delta.Length==0)return ("NetOnly",Fields(old));
        var current=One(numbers,common+@"% \([^|\r\n]*\) → target "+number+@"% \([^|\r\n]*\)"+rest+"$");
        if(!current.Success || delta.Length!=1)return null;
        var flow=One(delta[0],"^NetFood="+number+@"/t \| GrowthBox="+number+"/"+number+@" \| StockDelta="+number+"/t$");
        return flow.Success?("WithBox",Fields(current).Concat(Fields(flow)).ToArray()):null;
    }

    void CompareIndex(J tool,string body,string? delivery,bool complete=false)
    {
        int t=tool.I("Turn"),e=tool.I("EmpireIndex"),r=tool.I("Round"),seq=tool.I("ProviderCallSequence");
        var receipt=tool.P("Delivery");int f=receipt.I("InputFrame");
        if(delivery!=null || IndexPage(tool,body,e,t,f,complete) is not {} page)return;
        var lines=page.Split('\n');
        var heads=Headers(lines);
        if(heads.Length==0)return;
        var at=Stamp(receipt,"InputCapturedAtUtc");
        bool found=ReferenceAt(t,e,f,at,"SettlementIndex",out var sample,out string timing);
        var ss=found?sample.List("Seats").SingleOrDefault(x=>x.I("Seat")==e):default;
        J sim=ss.P("Simulation");
        int scale=sample.I("One");
        int modeVersion=found?ModeSchema(sample):0;
        for(int i=0;i<heads.Length;i++){
            var h=heads[i];string prefix=h.Id+".";
            int last=i+1<heads.Length?heads[i+1].Offset:lines.Length;
            var block=lines[(h.Offset+1)..last];
            bool unique=heads.Count(x=>x.Id==h.Id)==1 && heads.Count(x=>x.X==h.X&&x.Y==h.Y)==1;
            bool measured=unique && timing=="AsOf" && scale>0 && sim.I("EconomicReadback")==1 &&
                PublishedAt(sim.I("Frame"),f) && HasRows(sim,"Settlements") && HasRows(ss,"OwnSites");
            bool bound=measured && BindSite(h,sim,ss,e,f);
            string stage="CityListToModel";
            CheckValue(stage,t,e,r,f,prefix+"Header","paired",bound?"paired":"different",!unique?"Mismatch":
                !measured?timing!="AsOf"?timing:"NoScopedCityPair":null);
            var values=bound?IndexLines(block):null;
            var city=bound?Identified(sim,"Settlements",h.Id):default;
            // Output has pre-affinity bases. A mode-aware city publishes ProductionNet
            // and ScienceNet. A broken mode record cannot fall back to a matching base.
            bool modeRates=h.Status=="City" && modeVersion!=0;
            var published=values!=null && modeRates && modeVersion==1?PublishedYield(city,scale):null;
            if(unique)sitePanels.Add(new(t,e,r,seq,f,receipt.I("InputObservation"),h.Id,h.Status,h.X,h.Y,at,
                receipt.S("BodySha256"),measured,bound){PublishedRates=published});
            if(!bound)continue;
            if(values==null){
                CheckValue(stage,t,e,r,f,prefix+"Readings","","","PartialOrUnrecognized");
                continue;
            }
            var (label,items)=values.Value;
            var actual=city.P("Output");
            var raw=Identified(ss,"OwnSites",h.Id).P("Measures");
            string[] keys=["Population","PopulationLimit","StabilityCurrent","StabilityTarget","FoodProduced",
                "Industry","Money","Science","Faith","Net","Stock","Limit","GainOrLoss"];
            for(int j=0;j<items.Length;j++){
                string key=keys[j];decimal? shown=DecimalOf(items[j]);
                string written=shown.HasValue?Number(shown.Value):"";
                void Read(string group,decimal? amount){
                    CheckValue(group,t,e,r,f,prefix+key,amount.HasValue?Number(amount.Value):"",written,
                        amount.HasValue?null:"Unavailable");
                }
                Read("CityListCache",NativeDecimal(raw.P(key),scale));
                if(modeRates && key is ("Industry" or "Science"))
                    Read(stage,key=="Industry"?published?.Queue:published?.Research);
                else if(key is not ("Faith" or "Limit" or "GainOrLoss"))
                    Read(stage,NativeDecimal(actual.P(key=="Net"?"Growth":key),scale));
            }
            CheckValue("GrowthLabel",t,e,r,f,prefix+"SeparateNetAndDelta","WithBox",label,label=="NetOnly"?"NetOnly":null);
        }
    }
}
