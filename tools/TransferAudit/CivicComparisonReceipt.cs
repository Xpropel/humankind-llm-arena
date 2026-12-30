internal sealed partial class Trial
{
    // Diagnostic only. The comparison renderer omits child Type/Viewer and native DTO clocks.
    // A shared printed parent and two option labels do not prove an enactment or a native index.
    private static bool CivicComparisonHeaders(string[] rows,string key,int seat,int turn)
    {
        const string group="Definition — Effects (civic choice, viewer-scoped)";
        if(rows.Length<16 || rows[0]!="[Definition page 1/1]" ||
           rows[1]!=$"## Civic \u0060{key}\u0060 | E{seat} | T{turn} | READ-ONLY" ||
           DefLine(key,@"(?i:.*_Choice[0-9]+)").Success ||
           rows.Any(row=>row.Any(c=>char.GetUnicodeCategory(c)==System.Globalization.UnicodeCategory.Format)))return false;
        static bool UnsafeLabel(string value)=>
            string.IsNullOrWhiteSpace(value) || value.Trim()!=value || value.Contains('\u0060') || value.Contains("##") ||
            DefLine(value,@"(?i:.*(?:Source\s*=|choice\s*=|Type\s*=|Viewer\s*=|Effects unavailable|Effects \(simple\):|TRUNCATED|DEGRADED SOURCE|Definition page|National project family|Era Star rule|Public objective formula).*)").Success;
        int cursor=2,active=0;
        var ids=new HashSet<long>();
        bool Take(string value){
            if(cursor>=rows.Length || rows[cursor]!=value)return false;
            cursor++;
            return true;
        }
        for(int index=0;index<2;index++){
            if(!Take("") || cursor>=rows.Length)return false;
            var option=DefLine(rows[cursor++],@"### choice=([01]) \x60([A-Za-z0-9_.:-]{1,160})\x60 ([\p{L}\p{M}\p{Nd} &'’.,()/·-]{1,160})( \[ACTIVE\])? \| ([\p{L}\p{M}\p{Nd} &'’.,()/·-]{1,100}) [+-][1-9][0-9]{0,8}");
            string child=option.Groups[2].Value,prefix=key+"_Choice";
            if(!option.Success || option.Groups[1].Value!=(index==0?"0":"1") ||
               !child.StartsWith(prefix,StringComparison.Ordinal) ||
               !DefLine(child[prefix.Length..],@"[0-9]{1,9}").Success ||
               !long.TryParse(child[prefix.Length..],System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture,out long suffix) || !ids.Add(suffix) ||
               UnsafeLabel(option.Groups[3].Value) || UnsafeLabel(option.Groups[5].Value) ||
               option.Groups[4].Success && ++active>1)return false;
            if(cursor>=rows.Length)return false;
            var origin=DefLine(rows[cursor++],@"Source=\x60Engine\x60 \| Lines=([1-9][0-9]{0,5})");
            if(!origin.Success || !DefInteger(origin.Groups[1].Value,out long remaining) ||
               !Take("") || !Take("### [1] "+group) || !Take("Effects (simple):"))return false;
            int number=1,rank=0;
            for(;;){
                int start=cursor;
                while(cursor<rows.Length && rows[cursor].StartsWith("- ",StringComparison.Ordinal)){
                    string value=rows[cursor++][2..];
                    // CountTotalLines excludes Notes and Requirements. CleanLines may omit blank native rows.
                    if(UnsafeLabel(value) || rank<=2 && --remaining<0)return false;
                }
                if(start==cursor)return false;
                if(cursor==rows.Length || rows[cursor]=="" && cursor+1<rows.Length &&
                    rows[cursor+1].StartsWith("### choice=",StringComparison.Ordinal))break;
                if(Take("")){
                    if(!Take($"### [{++number}] "+group) || cursor>=rows.Length ||
                       UnsafeLabel(rows[cursor]) ||
                       !DefLine(rows[cursor++],@"- Condition: [^\x60#]+ \(index=(?:0|[1-9][0-9]{0,8}|unknown)\)").Success ||
                       !Take("Effects (conditional/structured):"))return false;
                    rank=1;
                }else{
                    int next=rows[cursor++] switch{
                        "Effects (conditional/structured):"=>1,"Cost modifiers:"=>2,"Requirements:"=>3,"Notes:"=>4,_=>-1};
                    if(next<=rank)return false;
                    rank=next;
                }
            }
        }
        return cursor==rows.Length;
    }
}
