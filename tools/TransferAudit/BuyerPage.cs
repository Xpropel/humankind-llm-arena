using System.Text.Json;
using System.Text.RegularExpressions;
using System.Globalization;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    // A non-cropped single-partner trade page delivered in a later model request.
    // Only the buyer's positive cost magnitudes and own access counts are checked.
    sealed record BuyerLine(string Resource,int Bought,int? Delivered,int Sold);
    sealed record BuyerSheet(int Seller,decimal Base,decimal Current,BuyerLine[] Items,string Status);
    static readonly Regex LinkPattern=new(@"^- Link upkeep \| Current=([0-9]+(?:\.[0-9]{1,3})?)/t \| Base=([0-9]+(?:\.[0-9]{1,3})?)/t \| AddType=",
        RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);
    static readonly Regex LicensePattern=new(@"^- (Resource[0-9]{2}) [^|]+ \((?:strategic|luxury)\) \| Bought=([0-9]+) Sold=([0-9]+) Shared=0 Avail=[0-9]+ ",
        RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);
    static readonly Regex DeliveredPattern=new(@" \| delivering `([0-9]+)/([0-9]+)` copies \(native\)(?: |$)",
        RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);

    // The route section can have "#### Exports -> E3" above the partner's
    // market. Only a heading beginning with E and its actual integer identity
    // is a market. Never silently skip an unrecognized E... or another peer.
    static bool UniqueTradeParty(string[] lines,int begin,int partner)
    {
        if(begin<3)return false;
        var sections=new HashSet<string>(StringComparer.Ordinal);
        for(int i=3;i<lines.Length;i++){
            string s=lines[i];
            if(i==begin)continue;
            if(!s.Contains("#### ",StringComparison.Ordinal))continue;
            if(i>=begin || !s.StartsWith("#### ",StringComparison.Ordinal))return false;
            var hit=Regex.Match(s,@"^#### (Exports ->|Imports <-|Deposit/Transit routes with) E([0-9]{1,4}) \(([1-9][0-9]{0,4}) route\(s\)\)(?:(?: \[LINK LEECHED\])?(?: \[EXCHANGE SHORT SUPPLY\])? \(exchange-level; check per-resource short=/leeched= below\))?$",
                RegexOptions.CultureInvariant|RegexOptions.NonBacktracking,TimeSpan.FromSeconds(1));
            if(!hit.Success || hit.Groups[2].Value!=partner.ToString(CultureInfo.InvariantCulture) ||
               !sections.Add(hit.Groups[1].Value))return false;
        }
        return true;
    }
    static BuyerSheet? BuyerPage(J tool,string body,int seat,int turn,int frame,int partner)
    {
        var page=TradeTerms(tool,body,seat,turn,frame,partner);
        return page is {Status:"Active"} && page.Items.Any(r=>r.Bought>0)?page:null;
    }

    static BuyerSheet? TradeTerms(J tool,string body,int seat,int turn,int frame,int partner)
    {
        var d=tool.P("Delivery");var a=Parse(tool.S("ArgumentsJson"));
        if(tool.S("ToolName")!="view_panel" || !tool.B("Succeeded") || tool.P("OrderRows").D()!=0 || !UniqueKeys(a) ||
            a.S("tab")!="trade" || a.S("targetId")!=partner.ToString(CultureInfo.InvariantCulture) ||
            a.P("page").Known() && a.P("page").D()!=1 || turn<1 || frame<0 || seat<0 || partner<0 || partner==seat ||
            tool.I("Turn")!=turn || tool.I("EmpireIndex")!=seat || d.I("InputFrame")!=frame || d.I("ReturnedFrame")!=frame ||
            d.I("InputObservation")<1 || d.I("InputObservation")!=d.I("ReturnedObservation") ||
            Stamp(d,"InputCapturedAtUtc")==null || Stamp(d,"InputCapturedAtUtc")!=Stamp(d,"ReturnedCapturedAtUtc") ||
            VerifiedBody(d,body)!=body)return null;
        var lines=body.Replace("\r","").Split('\n');
        if(lines.Length<7 || lines[0]!=$"[Panel input T{turn} E{seat} F{frame}]" || lines[1]!="[Panel page 1/1]" ||
            lines[2]!=$"## Trade | T{turn} | E{seat}" || lines.Skip(2).Any(s=>s.StartsWith("[Panel ",StringComparison.Ordinal)) ||
            lines.Any(s=>s.TrimStart().StartsWith("#### ",StringComparison.Ordinal) && !s.StartsWith("#### ",StringComparison.Ordinal)) ||
            lines.Count(s=>s.StartsWith("- Link upkeep |",StringComparison.Ordinal))!=1)return null;
        string heading=$"#### E{partner} | Road=";
        int begin=Array.FindIndex(lines,s=>s.StartsWith(heading,StringComparison.Ordinal));
        if(!UniqueTradeParty(lines,begin,partner) || begin+1>=lines.Length)return null;
        string status=lines[begin][heading.Length..].Split(" | ",2)[0];
        if(status is not ("Active" or "Suspended" or "None") || lines[begin].Split("Road=").Length!=2 ||
            !lines[begin].StartsWith(heading+status+" | Flags=",StringComparison.Ordinal))return null;
        var text=lines[begin+1];var m=LinkPattern.Match(text);
        if(!m.Success || text.Split("Current=").Length!=2 || text.Split("Base=").Length!=2 ||
            DecimalOf(m.Groups[1].Value) is not decimal pay || DecimalOf(m.Groups[2].Value) is not decimal basis)return null;
        var items=new List<BuyerLine>();
        foreach(var source in lines.Skip(begin+2)){
            if(!source.StartsWith("- Resource",StringComparison.Ordinal)){
                if(source.Contains("Bought=",StringComparison.Ordinal) || source.Contains(" Sold=",StringComparison.Ordinal) ||
                   source.Contains("delivering `",StringComparison.Ordinal))return null;
                continue;
            }
            var g=LicensePattern.Match(source);int? sent=null;
            if(!g.Success || !int.TryParse(g.Groups[2].Value,out int n) || !int.TryParse(g.Groups[3].Value,out int sold) ||
                source.Split("Bought=").Length!=2 || source.Split("Sold=").Length!=2 || source.Split("Shared=").Length!=2 ||
                items.Any(x=>x.Resource==g.Groups[1].Value))return null;
            if(source.Contains("delivering") || n>0){
                var actual=DeliveredPattern.Match(source);
                if(source.Split("delivering").Length!=2 || !actual.Success || !int.TryParse(actual.Groups[1].Value,out int seen) ||
                    !int.TryParse(actual.Groups[2].Value,out int copies) || n!=copies || seen>copies)return null;
                sent=seen;
            }
            items.Add(new(g.Groups[1].Value,n,sent,sold));
        }
        if(items.Count==0 && lines.Count(s=>s=="- No revealed offers or licenses.")!=1)return null;
        if(items.Count>0 && lines.Contains("- No revealed offers or licenses."))return null;
        return new(partner,basis,pay,items.ToArray(),status);
    }
    void CheckBuyerPage(J tool,string body,string? delivery)
    {
        if(delivery!=null || tool.S("ToolName")!="view_panel" || !tool.B("Succeeded") || !body.Contains("- Link upkeep |"))return;
        var args=Parse(tool.S("ArgumentsJson"));
        if(args.S("tab")!="trade" || !int.TryParse(args.S("targetId"),out int peer) || peer<0)return;
        int t=tool.I("Turn"),e=tool.I("EmpireIndex"),r=tool.I("Round");var d=tool.P("Delivery");int f=d.I("InputFrame");
        void Report(string key,decimal? source,decimal? number,string? state=null)=>
            CheckValue("BuyerToModel",t,e,r,f,key,source.HasValue?Number(source.Value):"",number.HasValue?Number(number.Value):"",
                state??(source.HasValue?null:"Unavailable"));
        if(TradeTerms(tool,body,e,t,f,peer) is not {} shown){Report("Page",null,null,"PartialOrUnrecognized");return;}
        string kind=shown.Items.Any(x=>x.Bought>0) ? (shown.Items.Any(x=>x.Sold>0)?"TwoWay":"PurchasesOnly"):
            shown.Items.Any(x=>x.Sold>0)?"SalesOnly":"NoShownLicenses";
        CheckValue("TradePageScope",t,e,r,f,shown.Status,kind,kind,"Displayed");
        if(!ReferenceAt(t,e,f,Stamp(d,"InputCapturedAtUtc"),"TradePanel",out var sample,out var timing) ||
            timing!="AsOf" || sample.I("One")<1 || sample.List("Seats").Where(x=>x.I("Seat")==e).ToArray() is not [var src]){
            Report("Clock",null,null,timing=="AsOf"?"Unavailable":timing);return;
        }
        var sim=src.P("Simulation");int scale=sample.I("One");
        if(sim.I("Seat")!=e || !PublishedAt(sim.I("Frame"),f) || sim.I("BuyerReadback")!=1 ||
            sim.List("BuyerLedger").Where(x=>x.I("Seller")==peer).ToArray() is not [var link] || link.I("Buyer")!=e ||
            !HasRows(link,"Items")){Report("Account",null,null,"Unbound");return;}
        VerifyDisplayedSales(sample,tool,shown,sim,link,scale);
        bool both=sim.I("MaintenanceReadback")==1;
        var basis=NativeDecimal(link.P("Maintenance"),scale);
        if(both && NativeDecimal(link.P("BaseMaintenance"),scale)!=basis){
            Report("Basis",null,null,"InconsistentSource");return;
        }
        Report("Base",basis,shown.Base);
        Report("Current",both?NativeDecimal(link.P("DiversifiedMaintenance"),scale):null,shown.Current,both?null:"NoDirectCurrent");
        int index=0;
        foreach(var item in shown.Items){
            string mark="Line"+(++index)+".";
            if(link.List("Items").Where(x=>x.S("Code")==item.Resource).ToArray() is not [var one] || one.S("Name")==""){
                Report(mark+"Identity",null,null,"Unbound");continue;
            }
            Report(mark+"Bought",NativeDecimal(one.P("Licensed"),scale),item.Bought);
            if(item.Delivered.HasValue)Report(mark+"Delivered",NativeDecimal(one.P("Delivered"),scale),item.Delivered);
        }
        foreach(var entry in link.List("Items").Where(x=>x.P("Licensed").D()>0 || x.P("Delivered").D()>0))
            if(!shown.Items.Any(i=>i.Resource==entry.S("Code")))Report("Additional",null,null,"MissingVisibleRow");
    }
}