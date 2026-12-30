using System.Globalization;

internal sealed partial class Trial
{
    // This checks a displayed identity, never an evaluated formula, score or reward.
    // The public rule envelope is refreshed separately from the player's observation.
    const string EraReceiptBasis="MaxFame is the basis for each award. The game scales it by era progress, already earned levels and any matching orientation adjustment, rounds, then applies the Fame bonus. Future payouts may change. Levels and BaseRpn describe objectives.";
    const string EraReceiptHelp="For active objectives and rewards read view_panel(tab=\"cultures\",targetId=\"stars\").";
    const string EraReceiptFormula="This formula describes the objective. Use the player's observed goals for actual thresholds and Fame for awards.";
    const string EraReceiptGroup="Public objective formulas (unevaluated). Use player goals for actual thresholds. These expressions do not award Fame.";
    const string EraReceiptEmpty="No unique current progress entry for this exact star.";
    const string EraReceiptId=@"Fame_EraStar_[A-Za-z0-9_]{1,83}";
    static bool EraReceiptNumber(string s,bool signed=false)=>
        decimal.TryParse(s,NumberStyles.Float,CultureInfo.InvariantCulture,out var n) &&
        (signed || n>=0) && n.ToString("G29",CultureInfo.InvariantCulture)==s;
    static bool EraReceiptAmount(string s)=>s=="unknown" || EraReceiptNumber(s);
    static bool EraReceiptExpression(string expression)=>expression.Length is >0 and <=768 &&
        !string.IsNullOrWhiteSpace(expression) && expression.All(c=>char.IsAsciiLetterOrDigit(c) || " _()+-*/.,^".Contains(c));
    static bool EraReceiptScope(string s)=>s is "" or " Together We Rule is active." or
        " Together We Rule is inactive in this match." or " Together We Rule activation is unknown.";

    static bool EraReceiptPlayer(string text,int tiers,int turn)
    {
        if(text==EraReceiptEmpty)return true;
        var parts=text.Split(" | ",StringSplitOptions.None);
        if(parts.Length<3)return false;
        var level=DefLine(parts[0],@"Exact star level ([0-9]{1,2})/"+tiers);
        if(!level.Success || !DefInteger(level.Groups[1].Value,out long earned) || earned>tiers ||
           !parts[1].StartsWith("Score ",StringComparison.Ordinal) || parts[1][6..]!="unknown" && !EraReceiptNumber(parts[1][6..],true) ||
           !parts[2].StartsWith("Next ",StringComparison.Ordinal))return false;
        string next=parts[2][5..];
        if(earned==tiers?next!="complete":!EraReceiptAmount(next))return false;
        int i=3;
        if(i<parts.Length && parts[i].StartsWith("Goals ",StringComparison.Ordinal)){
            var goals=parts[i++][6..].Split(", ",StringSplitOptions.None);
            if(goals.Length!=tiers)return false;
            bool any=false;
            for(int j=0;j<tiers;j++){
                string prefix=$"L{j+1} ";
                if(!goals[j].StartsWith(prefix,StringComparison.Ordinal))return false;
                string value=goals[j][prefix.Length..];
                if(!EraReceiptAmount(value) || j==earned && next!="unknown" && value!="unknown" && next!=value)return false;
                any|=value!="unknown";
            }
            if(!any)return false;
        }
        if(earned>0 && i<parts.Length && parts[i]=="Earned Fame unknown")i++;
        else for(int j=1;j<=earned;j++){
            if(i==parts.Length)return false;
            var tier=DefLine(parts[i++],@"Earned L"+j+@"(?: T([0-9]{1,10}))? Fame (\S+)");
            if(!tier.Success || !EraReceiptAmount(tier.Groups[2].Value) ||
               tier.Groups[1].Success && (!DefInteger(tier.Groups[1].Value,out long t) || t>turn))return false;
        }
        if(earned<tiers){
            string prefix=$"Current L{earned+1} Fame ";
            if(i>=parts.Length || !parts[i].StartsWith(prefix,StringComparison.Ordinal) || !EraReceiptAmount(parts[i++][prefix.Length..]))return false;
        }
        return i==parts.Length;
    }

    static bool EraGroupedExpression(string text)
    {
        foreach(string suffix in new[]{" Together We Rule is active."," Together We Rule is inactive in this match.",
                                       " Together We Rule activation is unknown."})
            if(text.EndsWith(suffix,StringComparison.Ordinal))return EraReceiptExpression(text[..^suffix.Length]);
        return EraReceiptExpression(text);
    }

    static bool EraReceiptGroups(string[] lines,int at,int tiers)
    {
        if(lines.Length-at<3 || lines.Length-at>tiers+2 || lines[at++]!=EraReceiptGroup ||
           !lines[at].StartsWith("Base = ",StringComparison.Ordinal) || !EraGroupedExpression(lines[at++][7..]))return false;
        var used=new HashSet<int>();var expressions=new HashSet<string>(StringComparer.Ordinal);
        int previous=0;
        for(;at<lines.Length;at++){
            var split=lines[at].Split(" increment = ",StringSplitOptions.None);
            if(split.Length!=2 || !EraGroupedExpression(split[1]) || !expressions.Add(split[1]))return false;
            int last=0;
            foreach(var token in split[0].Split(", ",StringSplitOptions.None)){
                if(token.Length is <2 or >3 || token[0]!='L' || !DefInteger(token[1..],out long level) ||
                   level<=last || level>tiers || !used.Add((int)level))return false;
                if(last==0){
                    if(level<=previous)return false;
                    previous=(int)level;
                }
                last=(int)level;
            }
        }
        return used.Count==tiers;
    }

    static DefinitionResult EraCardReceipt(string[] lines,int p,string key,string target,int seat,int turn,int frame,bool more)
    {
        var missing=new DefinitionResult("era","UnsupportedFormat","Unknown");
        var conflict=new DefinitionResult("era","Conflict","NotRequested");
        bool formula=lines[p].StartsWith("Public objective formula ",StringComparison.Ordinal);
        int rule=p+(formula?3:0);
        if(more || p!=1 || lines.Length<rule+6 || lines.Length>rule+40 || !DefLine(key,EraReceiptId).Success)return missing;
        if(target!="era:"+key)return conflict;
        var title=DefLine(lines[rule],@"Era Star rule ("+EraReceiptId+@") \[public rules T([0-9]{1,10}) F([0-9]{1,10})\]");
        if(!title.Success)return missing;
        string star=title.Groups[1].Value;
        if(!DefInteger(title.Groups[2].Value,out long tick) || tick!=turn ||
           !DefInteger(title.Groups[3].Value,out long stamp) || stamp>int.MaxValue ||
           !formula && star!=key || formula && star.Equals(key,StringComparison.OrdinalIgnoreCase))return conflict;
        var meta=DefLine(lines[rule+1],@"Orientation [A-Za-z0-9_]{1,96} \| Orientation bonus (?:yes|no|unknown) \| Factor (\S+) \| MaxFame basis (\S+)");
        string factor=meta.Groups[1].Value;
        if(!meta.Success || !EraReceiptAmount(meta.Groups[2].Value) || factor!="unknown" &&
            (!float.TryParse(factor,NumberStyles.Float,CultureInfo.InvariantCulture,out float value) ||
            !float.IsFinite(value) || value.ToString("R",CultureInfo.InvariantCulture)!=factor))return missing;
        var refs=lines[rule+2].Split(" | ",StringSplitOptions.None);
        int count=refs.Length-1;
        var start=DefLine(refs[0],@"Threshold base ([A-Za-z0-9_]{1,96})");
        if(!start.Success || count is <1 or >32 || lines[rule+3]!=EraReceiptBasis || lines[rule+5]!=EraReceiptHelp)return missing;
        var slots=new string?[count+1];
        slots[0]=start.Groups[1].Value;
        for(int i=1;i<=count;i++){
            var cell=DefLine(refs[i],"L"+i+@" (formula|delta) (\S+)");
            if(!cell.Success)return missing;
            string name=cell.Groups[2].Value;
            if(cell.Groups[1].Value=="delta"){
                if(!EraReceiptNumber(name,true))return missing;
            }else{
                if(!DefLine(name,@"[A-Za-z0-9_]{1,96}").Success)return missing;
                slots[i]=name;
            }
        }
        if(slots.Any(s=>star.Equals(s,StringComparison.OrdinalIgnoreCase)))return conflict;
        string player=$"Player E{seat} T{turn} F{frame} | ";
        if(!lines[rule+4].StartsWith(player,StringComparison.Ordinal))return conflict;
        if(!EraReceiptPlayer(lines[rule+4][player.Length..],count,turn))return missing;

        if(formula){
            var header=DefLine(lines[p],@"Public objective formula ("+EraReceiptId+@") \| (?:threshold base|L([1-9][0-9]?) threshold increment) for ("+EraReceiptId+")");
            const string expr="Expression (unevaluated) ";
            if(lines.Length!=rule+6 || !header.Success || !lines[p+1].StartsWith(expr,StringComparison.Ordinal) ||
               !EraReceiptExpression(lines[p+1][expr.Length..]) || !lines[p+2].StartsWith(EraReceiptFormula,StringComparison.Ordinal) ||
               !EraReceiptScope(lines[p+2][EraReceiptFormula.Length..]))return missing;
            int slot=header.Groups[2].Success?int.Parse(header.Groups[2].Value,CultureInfo.InvariantCulture):0;
            if(header.Groups[1].Value!=key || header.Groups[3].Value!=star || slot>count || slots[slot]!=key ||
               slots.Count(s=>key.Equals(s,StringComparison.OrdinalIgnoreCase))!=1 ||
               key.EndsWith("_Deprecated",StringComparison.OrdinalIgnoreCase) || key.Contains("_Deprecated_",StringComparison.OrdinalIgnoreCase))return conflict;
        }else if(lines.Length>rule+6 &&
                 (slots[0]=="unreported" || slots.Any(s=>s==null) ||
                  slots.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=slots.Length ||
                  !EraReceiptGroups(lines,rule+6,count)))return missing;
        if(stamp<frame)return new("era","RuleClockBehind","NotRequested");
        return new("era",formula?"FormulaAndOwner":"EraRuleHeader","NotRequested");
    }
}
