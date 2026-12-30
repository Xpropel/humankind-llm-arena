using System.Globalization;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Supplemental, zero-based UTF-16 ranges. Neither the separate notices nor
    // the later city and star lines can supply any part of the faith clause.
    sealed record PopulationFirstSpan(int VmOffset,int SignedOffset,int FaithChars,
        int ExcludedVmTailChars,int ExcludedNoticeChars,bool VmTailBound,bool NoticeBound);

    static object? PopulationFirstNote(UpgradeFaithNote n,RouteRelease? release)
    {
        if(n.Verification!="OutsideOrderClause")return null;
        var span=n.Position;
        string state=span==null?"UnverifiedClause":
            !span.VmTailBound?"UnverifiedVmTail":!span.NoticeBound?"UnverifiedNotice":
            release==null || release.Leading!=0 || release.ClockChars!=0 ||
            release.Trailing!=span.ExcludedNoticeChars ||
            release.SignedChars!=span.SignedOffset+span.FaithChars+span.ExcludedVmTailChars+span.ExcludedNoticeChars
                ?"UnverifiedReceiver":
            n.NativeAfter==null?"UnverifiedNative":"PopulationBeforeThreeMeters";
        return new{State=state,VerifiedRange=state=="PopulationBeforeThreeMeters"?span:null,
            DiagnosticOnly=true,ScoreCredit=0,CausalAttribution=false};
    }

    // A posted upgrade, its immediate signed receipt and the as-of sample
    // remain separate requirements. Preserve all legacy classifications.
    static PopulationFirstSpan? PopulationFirstClause(ActionWitness w,J tool,J order,J city,string label)
    {
        string vm=w.Primary.S("VerificationMessage"),id=w.Parameters.S("settlementGuid");
        var first=w.Before.P("Meta");var d=tool.P("Delivery");
        if(!UniqueKeys(tool) || !UniqueKeys(order) || !UniqueKeys(w.Primary) ||
           !UniqueKeys(w.Before) || !UniqueKeys(w.After) || order.S("VerificationMessage")!=vm ||
           !UpgradeFaithEnvelope(w.Body,vm) || VerifiedBody(d,w.Body)!=w.Body ||
           d.EnumerateObject().Any(p=>p.Value.Known() && p.Name is not
               ("Schema" or "BodyChars" or "BodySha256" or "InputFrame" or "ReturnedFrame" or
                "InputObservation" or "ReturnedObservation" or "InputCapturedAtUtc" or "ReturnedCapturedAtUtc")) ||
           !label.Contains(" The separate city total is ",StringComparison.Ordinal) ||
           UpgradeFaithHead(w,city) is not {} head || UpgradePopulationLedger(w) is not {} pop ||
           w.After.P("Economy").I("TotalCitiesPopulation")!=pop.Total ||
           w.Before.List("Settlements").Concat(w.After.List("Settlements")).Any(s=>
               s.P("OwnerEmpireIndex").Known() && s.I("OwnerEmpireIndex")!=w.Seat))return null;

        string population=FormattableString.Invariant($" F{first.I("SandboxFrame")} to F{w.Frame}, settlement {id} population {pop.Was} (camp) to {pop.Now} (city). City population across your empire {pop.Prior} to {pop.Total}, excluding camps.");
        string prefix=head+population;
        if(!vm.StartsWith(prefix+label,StringComparison.Ordinal))return null;
        string later=vm[(prefix.Length+label.Length)..];
        bool trailer=BuyoutJobs(city) is {Length:>0} jobs && HasRows(city,"ConstructionQueue") &&
            !city.List("ConstructionQueue").Any() && city.I("ObservedConstructionQueueLength")==0 &&
            UpgradeStarTail(w) is {} stars &&
            later==FormattableString.Invariant($" Later cityId={id} F{w.Frame} | {jobs}Queue empty.")+stars;
        const string success="SUCCESS: ";
        string extra=w.Body[(success.Length+vm.Length)..];
        return new(prefix.Length,success.Length+prefix.Length,label.Length,later.Length,extra.Length,
            trailer,UpgradeCounterBoundary(w,extra));
    }

    // Only the unchanged-level, single Expansionist increment with an
    // unchanged threshold is supported. The score is not a settlement yield.
    static string? UpgradeStarTail(ActionWitness w)
    {
        var a=w.Before.P("EraAndCulture");var b=w.After.P("EraAndCulture");
        var old=a.List("EraStars").ToArray();var now=b.List("EraStars").ToArray();
        if(a.I("CurrentEraIndex")<=0 || a.I("CurrentEraIndex")!=b.I("CurrentEraIndex") ||
           a.I("EraStarsEarned")<0 || a.I("EraStarsEarned")!=b.I("EraStarsEarned") ||
           a.I("EraStarsRequired")<=0 || a.I("EraStarsRequired")!=b.I("EraStarsRequired") ||
           old.Length is 0 or >128 || old.Length!=now.Length ||
           new[]{old,now}.Any(set=>set.Any(k=>!MemoryName(k.S("DefinitionName"))) ||
               set.Select(k=>k.S("DefinitionName")).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=set.Length))return null;
        string? delta=null;
        foreach(var z in now){
            string key=z.S("DefinitionName");
            if(old.Where(k=>k.S("DefinitionName")==key).ToArray() is not [var p] ||
               p.S("Orientation")!=z.S("Orientation") || p.I("UnlockedLevel")!=z.I("UnlockedLevel") ||
               p.I("MaxLevel")!=z.I("MaxLevel") || p.P("CurrentScoreExact").D() is not decimal left ||
               z.P("CurrentScoreExact").D() is not decimal right)return null;
            if(left==right)continue;
            int tier=z.I("UnlockedLevel"),max=z.I("MaxLevel");
            if(delta!=null || key!="Fame_EraStar_Expansionist" || z.S("Orientation")!="Expansionist" ||
               z.S("LocalizedName")!="Expansionist Stars" || p.S("LocalizedName")!=z.S("LocalizedName") ||
               tier<0 || tier>=max || max!=3 || left<0 || left>=int.MaxValue || left!=decimal.Truncate(left) ||
               right!=left+1 || z.P("NextThresholdExact").D() is not decimal goal || goal<=right ||
               goal>=int.MaxValue || goal!=decimal.Truncate(goal) || p.P("NextThresholdExact").D()!=goal ||
               p.P("ExtraThresholdExact").Known() || z.P("ExtraThresholdExact").Known())return null;
            delta=FormattableString.Invariant($"\n- **[ERA STAR PROGRESS]**: Expansionist Stars `{left:G29} -> {right:G29}/{goal:G29}` (need `+{goal-right:G29}` L{tier}/{max}) | EraStars=`{b.I("EraStarsEarned")}/{b.I("EraStarsRequired")}` (live anytime via `view_panel(tab=\"cultures\")`).");
        }
        return delta;
    }

    // Only a signed three-line notice after the VM. Reconstruct it to bound
    // the text, without attributing changes in other cities to the upgrade.
    static bool UpgradeCounterBoundary(ActionWitness w,string text)
    {
        if(!EnvelopeNotice(text,false) || text.Split('\n').Length!=4)return false;
        var a=w.Before.P("Economy");var b=w.After.P("Economy");
        if(b.P("InfluenceStockExact").D() is not decimal funds || a.P("InfluenceStockExact").D()==funds ||
           a.I("CityCountingTowardCap")<0 || b.I("CityCountingTowardCap")<0 || b.I("CityCap")<0 ||
           a.I("CityCountingTowardCap")==b.I("CityCountingTowardCap") && a.I("CityCap")==b.I("CityCap"))return false;
        string updated=FormattableString.Invariant($"\n- **Updated this turn** Influence={funds:G29}, CityCap={b.I("CityCountingTowardCap")}/{b.I("CityCap")}");
        var changes=new List<string>();
        foreach(var current in w.After.List("Settlements").Where(s=>s.S("Status")=="City")){
            string id=JoinedNumber(current.P("SettlementGuid"));
            if(id==w.Parameters.S("settlementGuid"))continue;
            if(w.Before.List("Settlements").Where(s=>JoinedNumber(s.P("SettlementGuid"))==id).ToArray() is not [var prior] ||
               prior.S("Status")!="City" || prior.S("Name")!=current.S("Name"))return false;
            var fields=new List<string>();
            bool Field(string name,string path,string format,bool pct=false){
                if(prior.P("LiveMeasures").At(path).D() is not decimal x ||
                   current.P("LiveMeasures").At(path).D() is not decimal y ||
                   decimal.Round(x,3)!=x || decimal.Round(y,3)!=y)return false;
                if(x!=y)fields.Add(name+" `"+x.ToString(format,CultureInfo.InvariantCulture)+(pct?"%":"")+
                    "->"+y.ToString(format,CultureInfo.InvariantCulture)+(pct?"%":"/t")+"`");
                return true;
            }
            if(!Field("FoodNet","Growth.Net","+0.0##;-0.0##;0.0") || !Field("Ind","ExactYields.Industry","0.0##") ||
               !Field("StabTarget","ExactYields.StabilityTarget","0.###",true))return false;
            if(fields.Count==0)continue;
            string raw=current.S("Name");
            if(ShiftCityName(raw) is not {} title || new[]{w.Before,w.After}.Any(v=>
                v.List("Settlements").Count(s=>s.S("Name")==raw)!=1))return false;
            changes.Add(title+": "+string.Join(", ",fields));
        }
        var rates=new List<string>();
        foreach(var (label,key) in new[]{("MoneyNet","MoneyNetExact"),("SciNet","ResearchNetExact")}){
            if(a.P(key).D() is not decimal x || b.P(key).D() is not decimal y)return false;
            if(x!=y)rates.Add(label+" `"+PatronSigned(x)+"->"+PatronSigned(y)+"/t`");
        }
        return changes.Count>0 && rates.Count>0 &&
            text==updated+"\n  - *Affected City Shifts vs previous observation `[L2.4]`*: "+string.Join("; ",changes)+
                "\n  - *Empire Macro Shift vs previous observation `[L2.3]`*: "+string.Join(", ",rates);
    }
}
