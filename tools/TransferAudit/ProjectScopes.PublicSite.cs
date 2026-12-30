using J=System.Text.Json.JsonElement;
using System.Text.Json;
using System.Text.RegularExpressions;
using static Source;

internal sealed partial class Trial
{
    // Only the full, single active-project line rendered by rc221. Never search a
    // different owner's segment for a missing amount. All old single-row checks stay intact.
    const string SharedLine="- **Active Wonder / Holy Site Constructions (`city_queue(cityId, op='shared', item='<join>')`)**: ";
    static string PublicSiteBesideOwn(J view,string[] lines,string candidate,string project,int seat,string field,string amount)
    {
        const string unknown="Ambiguous";
        var meta=view.P("Meta");
        int w=meta.I("WorldWidth"),h=meta.I("WorldHeight");
        if(seat<0 || meta.I("EmpireIndex")!=seat || w<=0 || h<=0 || candidate.Length>32768 ||
            !candidate.StartsWith(SharedLine,StringComparison.Ordinal) ||
            lines.TakeWhile(x=>!x.StartsWith("<!-- LAYER 4",StringComparison.Ordinal) &&
                !x.StartsWith("## [L4]",StringComparison.Ordinal)).Count(x=>x.StartsWith(SharedLine,StringComparison.Ordinal))!=1)
            return unknown;
        var source=view.At("WondersAndProjects.EmpireWideConstructions");
        if(source.ValueKind!=JsonValueKind.Array || source.GetArrayLength() is <2 or >32 || !UniqueKeys(source))return unknown;
        // Strict subset of SocietyAndWondersPromptSection. Other formats stay unconfirmed.
        var sites=source.EnumerateArray().Where(r=>r.S("Status")!="Finished").ToArray();
        string[] rows=candidate[SharedLine.Length..].Split("; ",StringSplitOptions.None);
        if(rows.Length<2 || rows.Length!=sites.Length || rows.Any(r=>r.Contains(';') || !r.EndsWith(')') ||
            r.Any(char.IsControl) || r.Split("(Owner=E",StringSplitOptions.None).Length!=2))return unknown;
        static bool Matches(string text,string pattern)=>Regex.IsMatch(text,pattern,
            RegexOptions.CultureInvariant|RegexOptions.NonBacktracking,TimeSpan.FromMilliseconds(300));
        static bool Name(string id)=>id.Length<=200 && Matches(id,@"\A[A-Za-z0-9_-]+\z");
        var ids=new HashSet<string>(StringComparer.Ordinal);
        var tiles=new HashSet<int>();
        string? answer=null;
        for(int i=0;i<rows.Length;i++){
            var v=sites[i];
            int owner=v.I("EmpireIndex"),tile=v.I("TileIndex");
            string id=v.S("DefinitionName"),row=rows[i];
            if(!Name(id) || id.Same("Unknown") || !ids.Add(id) || !tiles.Add(tile) ||
                owner<0 || !v.B("IsAllocated") || tile<0 || tile>=(long)w*h)return unknown;
            string label="(`"+id+"`)",coord=$" @({tile%w},{tile/w}) (Owner=E{owner}, ";
            int cut=row.IndexOf(coord,StringComparison.Ordinal);
            if(cut<=0)return unknown;
            string heading=row[..cut],body=row[(cut+coord.Length)..];
            if(heading!="`"+id+"`" && (!heading.EndsWith(" "+label,StringComparison.Ordinal) ||
                heading.Length>label.Length+256 || !Matches(heading[..^(label.Length+1)],@"\A[^\s`;][^`;]*\z")))return unknown;
            if(owner!=seat){
                if(!v.B("VisibleSiteOnly") || v.P("Status").ValueKind!=JsonValueKind.Null ||
                    v.P("InvestedExact").Known() || v.P("CostExact").Known() ||
                    !Matches(body,@"\AProgress=Unknown \(foreign row, FoW\), `visible site`, (?:Base first-owner Fame=`[0-9]+`|CompletionFame=(?:Unknown|`\+[0-9]+(?:\.[0-9]+)?` \(engine\)))\)\z"))return unknown;
                continue;
            }
            string join=v.S("ParticipationDefinitionName");
            if(answer!=null || id!=project || !Name(join) || v.S("Status")!="InConstruction" ||
                v.P("VisibleSiteOnly").ValueKind!=JsonValueKind.False || !v.B("ParticipantsObserved") ||
                v.P("ProductionInvestedRatio").D() is not decimal ratio || ratio is <0 or >1 ||
                v.P("InvestedExact").D() is not decimal invested || invested<0 ||
                v.P("CostExact").D() is not decimal cost || cost<=0 ||
                !body.EndsWith(", join=`"+join+"`)",StringComparison.Ordinal) ||
                body.Split("join=",StringSplitOptions.None).Length!=2 ||
                body.Split("Progress=",StringSplitOptions.None).Length!=2 ||
                Regex.Matches(body,@"[0-9.]+/[0-9.]+",RegexOptions.CultureInvariant|RegexOptions.NonBacktracking,
                    TimeSpan.FromMilliseconds(300)).Count!=1)return unknown;
            string prefix=$"`InConstruction` | Progress=`{Number(ratio*100)}%` (client display of native ratio), ";
            if(!body.StartsWith(prefix,StringComparison.Ordinal))return unknown;
            string pair=$"`{Number(invested)}/{Number(cost)}` Ind, ";
            answer=body.AsSpan(prefix.Length).StartsWith(pair,StringComparison.Ordinal) &&
                (field=="Cost"?Number(cost):Number(invested))==amount?"Match":"Mismatch";
        }
        return answer??unknown;
    }
}
