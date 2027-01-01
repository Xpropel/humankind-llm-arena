using System.Globalization;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Recover a single, fully delivered attachment surrounded by two separate
    // player updates. Do not attribute an earlier trade, a milestone, or city
    // changes to the attachment. Never use a later observation for the quote.
    static bool AttachmentWithUpdates(ActionWitness w,J tool,AttachmentLink link)
    {
        var d=tool.P("Delivery");var a=w.Before;var b=w.After;var p=w.Primary;
        if(w.Delivery!=null || w.ExactReceiver<=tool.I("ProviderCallSequence") || tool.I("ProviderCallSequence")<=0 ||
           !ExactOrderTool(tool.S("ToolName")) || tool.S("ToolName")!="attach_outpost" ||
           tool.S("ToolCallId")=="" || tool.S("ToolCallId")!=p.S("ActionId") ||
           !SuccessfulOrder(p) || p.I("OutcomeKind")!=1 || p.S("ActionType")!=w.Kind || p.S("OrderType")!=w.Order ||
           !UniqueKeys(p) || !UniqueKeys(d) || !DraftCancellationClock(tool,a,b) || d.P("OrderText").Known() ||
           d.P("MovementAlert").Known() || VerifiedBody(d,w.Body)!=w.Body ||
           link.Currency!="Influence" || link.Cost<=0 || w.Body.Contains('\r') ||
           !(w.Body.StartsWith("- **Updated this turn** Money=",StringComparison.Ordinal) ||
             w.Body.StartsWith("- **Updated this turn** ScienceStock=",StringComparison.Ordinal)) ||
           w.Body.Split("SUCCESS: ").Length!=2 || a.At("Meta.BridgeVersion").Value()!="0.6.20" ||
           a.At("Meta.BridgeVersion").Value()!=b.At("Meta.BridgeVersion").Value() ||
           !PositiveId(a.At("Meta.EmpireGuid").Value()) || !SameData(a.At("Meta.EmpireGuid"),b.At("Meta.EmpireGuid")) ||
           new[]{a,b}.Any(v=>v.At("Meta.WorldSeed").Known() || !v.P("Meta").B("IsAlive") ||
               v.At("Economy.FixedPointScale").D()!=1000 || !HasRows(v.P("Economy"),"MoneyBreakdown") ||
               v.List("Settlements").Any(c=>c.P("OwnerEmpireIndex").Known() && c.I("OwnerEmpireIndex")!=w.Seat)))return false;
        int start=a.At("Meta.SandboxFrame").GetInt32();
        var from=a.P("Economy");var to=b.P("Economy");
        if(PlayerCash(a) is not decimal cash || PlayerCash(b)!=cash || !Price39(from,"InfluenceStock",out var prior) ||
           !Price39(to,"InfluenceStock",out var paid) || prior-paid!=link.Cost ||
           NativeDecimal(from.P("InfluenceStockRaw"),1000)!=prior || NativeDecimal(to.P("InfluenceStockRaw"),1000)!=paid ||
           from.P("MoneyNetExact").D() is not decimal net || to.P("MoneyNetExact").D() is not decimal next ||
           a.List("Settlements").Count()!=b.List("Settlements").Count()+1 ||
           b.List("Settlements").Any(c=>c.S("Status")!="City") ||
           a.List("Settlements").Where(c=>c.S("Status")!="City").ToArray() is not [var original] ||
           original.P("SettlementGuid").Value()!=link.Camp)return false;
        int split=w.Body.IndexOf("\n\n",StringComparison.Ordinal);
        if(split<=0 || split>8192)return false;
        var leadLines=w.Body[..split].Split('\n');
        if(leadLines[0].StartsWith("- **Updated this turn** ScienceStock=",StringComparison.Ordinal)){
            if(!AttachmentSciencePreLead(a,leadLines[0]))return false;
            if(LateCityQueueForecast(a,w.T,w.Seat,start,cash,true) is not {} sciForecast)return false;
            if(sciForecast.Length==0){
                if(leadLines.Length!=1)return false;
            }else if(leadLines.Length!=2 || leadLines[1]!=sciForecast)return false;
        }else{
            if(AttachmentPreForecast(a,w.T,w.Seat,start,cash) is not {Length:>0} forecast ||
               leadLines.Length is not (2 or 3) ||
               leadLines[0]!="- **Updated this turn** Money="+Number(cash) ||
               leadLines[1]!=forecast ||
               (leadLines.Length==3 && !TenetMacro(leadLines[2],net)))return false;
        }
        J Home(J v)=>v.List("Settlements").Single(x=>x.P("SettlementGuid").Value()==link.City);
        var old=Home(a);var town=Home(b);
        if(old.P("StabilityTarget").D() is not decimal low || town.P("StabilityTarget").D() is not decimal high ||
           BuyoutJobs(town) is not {Length:>0} jobs || BuyoutHeadAt(town,cash) is not {} queue ||
           AttachmentExpansionistStars(w,out var updateExtra) is not {Length:>0} star)return false;
        string header=w.Body[..(split+2)];
        string Amount(decimal n)=>n.ToString("0.0###########################",CultureInfo.InvariantCulture);
        string Percent(decimal n)=>n.ToString("0.###",CultureInfo.InvariantCulture);
        string receipt=$"Outpost {link.Camp} in territory {link.Area} joined city {link.City}. "+
            $"Stability target {Percent(low)} -> {Percent(high)}. Influence {Amount(prior)} -> {Amount(paid)}, "+
            $"Money {Amount(cash)} -> {Amount(cash)} (all balance changes)."+
            $" Attachment quote F{start} was {Number(link.Cost)} {link.Currency}. "+
            $"At F{w.Frame} the administrative center is ({link.CampTile%link.Width},{link.CampTile/link.Width}), "+
            $"city center ({link.CityTile%link.Width},{link.CityTile/link.Width})."+
            $" Later cityId={link.City} F{w.Frame} | {jobs}{queue}."+star;
        if(p.S("VerificationMessage")!=receipt)return false;
        string update="- **Updated this turn** Influence="+Number(paid)+updateExtra;
        return EconomicUpdateLines(w,["SUCCESS: "+receipt,update],net,next,true) is {} complete &&
            w.Body==header+complete;
    }

    static string? AttachmentPreForecast(J view,int turn,int seat,int frame,decimal funds)
    {
        var prices=new List<string>();
        foreach(var city in view.List("Settlements")){
            if(city.S("Status")!="City" || !city.B("IsAbleToProduce"))continue;
            if(!UniqueKeys(city))return null;
            string id=city.P("SettlementGuid").Value();
            if(OrderedState(view,turn,seat,id) is not {} state)return null;
            if(state.Rows.Length==0)continue;
            var q=state.Rows[0];var ui=q.P("Presentation");
            if(!UniqueKeys(q) || !UniqueKeys(ui) || ui.P("Frozen").ValueKind!=JsonValueKind.False ||
               ui.S("FailureFlags")!="None" || q.S("FailureFlags")!="None")return null;
            if(q.S("Category")=="EmpireWideConstructionParticipation"){
                if(ui.P("MoneyAllowed").ValueKind!=JsonValueKind.False ||
                   q.P("BuyoutMoneyExact").ValueKind!=JsonValueKind.Null ||
                   q.P("BuyoutMoneyCost").ValueKind!=JsonValueKind.Null)return null;
                continue;
            }
            if(!ui.B("MoneyAllowed") || q.P("BuyoutMoneyExact").D() is not decimal cost || cost<0 || cost>=int.MaxValue ||
               cost!=q.P("BuyoutMoneyCost").D() || ui.P("MoneyAffordable").ValueKind!=(funds>=cost?JsonValueKind.True:JsonValueKind.False))return null;
            string side=funds>=cost?Number(funds-cost)+" left":"short "+Number(cost-funds);
            prices.Add($"cityId={id} constructionId={q.P("ConstructionId").Value()} cost {Number(cost)}, {side}");
        }
        if(prices.Count is 0 or >8)return null;
        string prefix=FormattableString.Invariant($"- Buyout estimates F{frame}, each from {Number(funds)} Money | ")+string.Join(" | ",prices);
        return prices.Count<=3?prefix:prefix+FormattableString.Invariant($" | {prices.Count}/{prices.Count} estimates shown.");
    }

    static string? AttachmentExpansionistStars(ActionWitness w,out string updateExtra)
    {
        updateExtra="";
        if(ScopedProgress(w,false,true) is {Length:>0} existing)return existing;
        var a=w.Before.P("EraAndCulture");var b=w.After.P("EraAndCulture");
        int era=a.I("CurrentEraIndex");
        int earnedA=a.I("EraStarsEarned"),earnedB=b.I("EraStarsEarned");
        int reqA=a.I("EraStarsRequired"),reqB=b.I("EraStarsRequired");
        if(era<=0 || era!=b.I("CurrentEraIndex") || earnedA<0 || (earnedB!=earnedA && earnedB!=earnedA+1) ||
           reqA<0 || reqA!=reqB || !HasRows(a,"EraStars") || !HasRows(b,"EraStars"))return null;
        var old=a.List("EraStars").ToArray();var now=b.List("EraStars").ToArray();
        if(now.Length is 0 or >128 || old.Length!=now.Length ||
           new[]{old,now}.Any(set=>set.Any(x=>!UniqueKeys(x) || !MemoryName(x.S("DefinitionName"))) ||
               set.Select(x=>x.S("DefinitionName")).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=set.Length))return null;
        string? progressFrag=null;
        bool leveledUp=false;
        foreach(var cur in now){
            string id=cur.S("DefinitionName"),label=cur.S("LocalizedName"),orientation=cur.S("Orientation");
            int tier=cur.I("UnlockedLevel"),max=cur.I("MaxLevel");
            if(old.Where(q=>q.S("DefinitionName")==id).ToArray() is not [var prev] ||
               prev.S("Orientation")!=orientation || tier<0 || max<=0 || tier>max || prev.I("MaxLevel")!=max ||
               prev.P("CurrentScoreExact").D() is not decimal left || cur.P("CurrentScoreExact").D() is not decimal right)return null;
            int prevTier=prev.I("UnlockedLevel");
            if(left==right && prevTier==tier)continue;
            if(progressFrag!=null || orientation!="Expansionist" || id!="Fame_EraStar_Expansionist" ||
               label.Length is <1 or >80 || label!=label.Trim() || label!=prev.S("LocalizedName") ||
               label.Any(k=>!char.IsLetter(k) && k!=' ') || left<0 || right<=0 ||
               left!=decimal.Truncate(left) || right-left!=1m)return null;
            string suffix=label.Contains(orientation,StringComparison.OrdinalIgnoreCase)?"":" ("+orientation+")";
            if(earnedB==earnedA){
                if(prevTier!=tier || tier>=max || prev.P("NextThresholdExact").D() is not decimal goal ||
                   cur.P("NextThresholdExact").D()!=goal || left>=goal || right>=goal || decimal.Round(goal,3)!=goal)return null;
                progressFrag=$"{label}{suffix} `{Number(left)} -> {Number(right)}/{Number(goal)}` (need `+{Number(goal-right)}` L{tier}/{max})";
            }else{
                if(tier!=prevTier+1 || prev.P("NextThresholdExact").D() is not decimal prevGoal ||
                   right!=prevGoal || decimal.Round(prevGoal,3)!=prevGoal)return null;
                leveledUp=true;
                if(tier<max){
                    if(cur.P("NextThresholdExact").D() is not decimal nextGoal || nextGoal<=right || decimal.Round(nextGoal,3)!=nextGoal)return null;
                    progressFrag=$"{label}{suffix} `{Number(left)} -> {Number(right)}/{Number(nextGoal)}` (need `+{Number(nextGoal-right)}` L{prevTier}->L{tier}/{max})";
                }else{
                    if(cur.P("NextThresholdExact").Known())return null;
                    progressFrag=$"{label}{suffix} `{Number(left)} -> {Number(right)}` [MAXED L{prevTier}->L{tier}/{max}]";
                }
            }
        }
        if(progressFrag==null || leveledUp!=(earnedB==earnedA+1))return null;
        string starCount=reqB>0?FormattableString.Invariant($"{earnedB}/{reqB}"):FormattableString.Invariant($"{earnedB} earned (no threshold listed)");
        string head=$"\n- **[ERA STAR PROGRESS]**: {progressFrag} | EraStars=`{starCount}` (live anytime via `view_panel(tab=\"cultures\")`).";
        if(!leveledUp)return head;
        var ma=w.Before.P("Meta");var mb=w.After.P("Meta");
        if(ma.P("OwnFameExact").D() is not decimal fameA || mb.P("OwnFameExact").D() is not decimal fameB ||
           fameA<0 || fameB<=fameA || ma.P("OwnFame").D()!=fameA || mb.P("OwnFame").D()!=fameB)return null;
        string earnedTag=reqB>0?FormattableString.Invariant($"{earnedA} -> {earnedB}/{reqB}"):FormattableString.Invariant($"{earnedA} -> {earnedB}");
        updateExtra=reqB>0
            ?FormattableString.Invariant($", Fame={Number(fameB)}, Era={era}, Stars={earnedB}/{reqB}")
            :FormattableString.Invariant($", Fame={Number(fameB)}, Era={era}, Stars={earnedB}");
        return head+$"\n- **[ERA STAR EARNED]**: Era Stars `{earnedTag}`, Fame `{Number(fameA)} -> {Number(fameB)}`.";
    }
}
