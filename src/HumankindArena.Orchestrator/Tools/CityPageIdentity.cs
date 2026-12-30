using System.Globalization;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

internal static class CityPageIdentity
{
    // Page counts belong to the rendered selection, not the number of
    // settlements. A bare cities query selects the index even after a camp.
    internal static string SingleSelection(EmpireCompleteHumanView v,int seat,int turn,string? target,string page,bool ok)
    {
        if(string.IsNullOrEmpty(page) || v?.Meta is not {IsAlive:true,WorldSeed:null,SeatObservationSequence:>0,
            SandboxFrame:>=0,BridgeVersion:"0.6.20"} m || seat<0 || turn<=0 || m.EmpireIndex!=seat || m.Turn!=turn ||
            m.CapturedAtUtc==default || string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
            v.UnavailableSections is not {Count:0} || v.Settlements is not {Count:>0} sites ||
            sites.Any(s=>s==null || s.SettlementGuid==0) || sites.Select(s=>s.SettlementGuid).Distinct().Count()!=sites.Count)return page;
        const string label="[Panel page 1/1]";
        const string invalid="ERROR [InvalidPage]: this selection has 1 page(s). Omit page or use page=1 with the same selection.";
        if(string.IsNullOrEmpty(target) || target=="index"){
            if(!ok)return page==invalid?page+" This is the settlement index. For one settlement, set targetId to its cityId and start at page=1.":page;
            if(!page.StartsWith(label+$"\n## Your settlements | T{turn} | E{seat} | {sites.Count} records\n",StringComparison.Ordinal))return page;
            return page.Insert(label.Length," Settlement index only. Open a cityId separately at page=1.");
        }
        if(!ok || target.Length>20 || !ulong.TryParse(target,NumberStyles.None,CultureInfo.InvariantCulture,out var id) ||
            id==0 || target!=id.ToString(CultureInfo.InvariantCulture) ||
            sites.SingleOrDefault(s=>s.SettlementGuid==id) is not {Status:"Camp" or "City"} selected ||
            !page.StartsWith(label+"\n## Settlements & Full Build Catalogs (1)",StringComparison.Ordinal))return page;
        var lines=page.Split('\n');
        string mark=$"(`cityId={target}`, Status=`{selected.Status}`,";
        if(lines.Length<3 || lines[1].TrimEnd('\r')!="## Settlements & Full Build Catalogs (1)" ||
            lines.Count(s=>s.StartsWith("### ",StringComparison.Ordinal) && s.Contains("(`cityId=",StringComparison.Ordinal))!=1 ||
            !lines.Any(s=>s.StartsWith("### ",StringComparison.Ordinal) && s.Contains(mark,StringComparison.Ordinal)))return page;
        return page.Insert(label.Length,$" Only page for targetId=\"{target}\". Omitting targetId opens the settlement index.");
    }

    // The final content may differ with filters, display mode, and frame.
    // Keep the page header and all original content slices byte-for-byte.
    internal static string Describe(EmpireCompleteHumanView v,int seat,int turn,string? target,string page,bool ok)
    {
        if(string.IsNullOrEmpty(target) || target.Length>32 || string.IsNullOrEmpty(page) ||
            v?.Meta is not {IsAlive:true,WorldSeed:null,SeatObservationSequence:>0,SandboxFrame:>=0,
                BridgeVersion:"0.6.20"} m || seat<0 || turn<=0 || m.EmpireIndex!=seat || m.Turn!=turn ||
            m.CapturedAtUtc==default || string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
            v.UnavailableSections is not {Count:0} || v.Settlements==null)return page;
        bool catalog=target.EndsWith(":catalog",StringComparison.Ordinal);
        string number=catalog?target[..^8]:target;
        if(!ulong.TryParse(number,NumberStyles.None,CultureInfo.InvariantCulture,out ulong cityId) ||
            cityId==0 || number!=cityId.ToString(CultureInfo.InvariantCulture) ||
            v.Settlements.Where(c=>c?.SettlementGuid==cityId).Take(2).ToArray() is not [{Status:"City"}])return page;
        string tag=$"targetId=\"{target}\"";
        if(!ok){
            if(!page.StartsWith("ERROR [InvalidPage]: this selection has ",StringComparison.Ordinal))return page;
            return page+$" Page count for {tag} only. Start at page=1 after changing targetId."+
                (catalog ? " Catalog pages can change between views even for the same targetId. Use the current page count." : "");
        }
        int index=page.IndexOf("]\n",StringComparison.Ordinal);
        if(index is <13 or >80 || !page.StartsWith("[Panel page ",StringComparison.Ordinal))return page;
        var numbers=page.AsSpan("[Panel page ".Length,index-"[Panel page ".Length);
        int slash=numbers.IndexOf('/'),pipe=numbers.IndexOf(' ');
        if(slash<1 || pipe>=0 && pipe<=slash+1 || !int.TryParse(numbers[..slash],NumberStyles.None,CultureInfo.InvariantCulture,out int n) ||
            !int.TryParse(numbers[(slash+1)..(pipe<0?numbers.Length:pipe)],NumberStyles.None,CultureInfo.InvariantCulture,out int total) ||
            total<=1 || n<1 || n>total)return page;
        string header=n<total?$"[Panel page {n}/{total} | next page={n+1}]":$"[Panel page {n}/{total}]";
        if(page[..(index+1)]!=header)return page;
        string note=n<total?$" Keep {tag} for page={n+1}.":$" Last page for {tag}.";
        if(n==1)note+=catalog?" Switching to the full city starts a separate page=1.":
            $" For a separate catalog start at targetId=\"{number}:catalog\", page=1.";
        return page.Insert(index+1,note);
    }
}