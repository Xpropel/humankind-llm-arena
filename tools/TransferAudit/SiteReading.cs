using System.Text.Json;
using System.Text.RegularExpressions;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static bool NaturalId(string name)
    {
        const string p="POI_NaturalModifier";
        return name.Length>p.Length && name.Length<=64 && name.StartsWith(p,StringComparison.Ordinal) &&
            name.Skip(p.Length).All(char.IsAsciiDigit);
    }

    // Parse only the NaturalSite field of this one authenticated hex row.
    // Store no free-text display labels, sighted units or deposit values.
    static string DisplayedSite(string line)
    {
        var fields=line.Split(" | ",StringSplitOptions.None)
            .Where(x=>x.StartsWith("NaturalSite:",StringComparison.Ordinal)).ToArray();
        if(fields.Length==0)return "none";
        if(fields.Length!=1)return "ambiguous";
        var text=fields[0];
        if(!text.Contains("POI_NaturalModifier",StringComparison.Ordinal))return "none";
        if(text.Split("POI_NaturalModifier",StringSplitOptions.None).Length!=2)return "ambiguous";
        var matches=Regex.Matches(text,@"(?<![A-Za-z0-9_])(POI_NaturalModifier[0-9]{1,45})(?![A-Za-z0-9_])",
            RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1));
        return matches.Count==1 && NaturalId(matches[0].Groups[1].Value)?matches[0].Groups[1].Value:"invalid";
    }

    static string? SiteAt(J native,int seat,int tile)
    {
        if(native.I("NaturalSiteReadback")!=1 || native.I("Seat")!=seat || seat<0 || tile<0 ||
            !HasRows(native,"NaturalSites"))return null;
        var rows=native.List("NaturalSites").ToArray();
        if(rows.Select(x=>x.I("Index")).Distinct().Count()!=rows.Length ||
            rows.Any(x=>x.I("Index")<0 || !NaturalId(x.S("Site"))))return null;
        var match=rows.SingleOrDefault(x=>x.I("Index")==tile);
        return match.Known()?match.S("Site"):"none";
    }

    void CheckSiteReading(J tool,string line,int turn,int viewer,int round,int frame,int index,J seat,bool explored,string timing)
    {
        var rows=tool.At("Delivery.MapPage").List("Cells").Where(x=>x.I("Index")==index).Take(2).ToArray();
        string? source=rows is [var single] && single.P("NaturalSite").ValueKind==JsonValueKind.String?
            single.S("NaturalSite"):"";
        if(rows.Length!=1 || rows[0].P("NaturalSite").ValueKind!=JsonValueKind.String)return;
        string key="hex."+index;
        var declared=source==""?"none":NaturalId(source)?source:"invalid";
        var shown=DisplayedSite(line);
        // Never count absent/absent pairs as verified site labels.
        var raw=explored && timing=="AsOf"?SiteAt(seat,viewer,index):null;
        if(declared=="none" && shown=="none" && raw is null or "none")return;
        CheckValue("NaturalSiteToModel",turn,viewer,round,frame,key,declared,shown,
            declared=="invalid" || shown is "invalid" or "ambiguous"?"Mismatch":null);
        CheckValue("NativeNaturalSite",turn,viewer,round,frame,key,raw??"",declared,
            raw!=null?null:timing!="AsOf"?timing:"NoSiteReadback");
    }

    static void SiteReadingControls(Action<bool,string> verify)
    {
        const string code="POI_NaturalModifier18";
        const string field=" | NaturalSite:River Spring (`POI_NaturalModifier18`) [map_hex only]";
        string valid="- **(34,27)** [Prairie]"+field+" | Adj: {}";
        J Data(params object[] sites)=>JsonSerializer.SerializeToElement(new{NaturalSiteReadback=1,Seat=1,NaturalSites=sites});
        var item=new{Index=2086,Site=code};
        verify(DisplayedSite(valid)==code && DisplayedSite(valid+field)=="ambiguous","21.site.row");
        verify(DisplayedSite(valid.Replace("NaturalSite:","Other:"))=="none" &&
            DisplayedSite(valid.Replace(code,code+"x"))=="invalid","21.site.suffix");
        verify(SiteAt(Data(item),1,2086)==code && SiteAt(Data(item),1,2313)=="none" &&
            SiteAt(Data(item),2,2086)==null,"21.site.cell");
        verify(SiteAt(Data(item,item),1,2086)==null &&
            SiteAt(Data(item with{Site="POI_ResourceDeposit18"}),1,2086)==null,"21.site.no-deposit");
    }
}
