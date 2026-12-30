using System.Globalization;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static bool InvestorBound(ActionWitness w,J row,J tool,int slot,int count)=>
        InvestorTool(w) is {} name && OwnSingleActionBound(w,row,tool,slot,count,name) &&
        (name!="use_affinity" || tool.S("ToolCallId")==row.S("ActionId") && DraftCancellationClock(tool,w.Before,w.After));

    static bool OwnSingleActionBound(ActionWitness w,J row,J tool,int slot,int count,string toolName){
        var a=w.Before.P("Meta");var b=w.After.P("Meta");var d=tool.P("Delivery");var o=tool.P("Observation");
        bool At(J m,string name)=>d.I(name+"Frame")==m.I("SandboxFrame") && o.I(name+"Frame")==m.I("SandboxFrame") &&
            d.I(name+"Observation")==m.I("SeatObservationSequence") && Stamp(d,name+"CapturedAtUtc")==Stamp(m,"CapturedAtUtc") &&
            HasRows(o.P(name),"UnavailableSections") && !o.P(name).List("UnavailableSections").Any();
        return slot==0 && count==1 && AttemptIds(row,tool,w.Phase,slot,count) && tool.S("ToolName")==toolName &&
            tool.B("Succeeded") && tool.I("VerifiedActions")==1 && tool.P("PendingVerification").ValueKind==JsonValueKind.False &&
            tool.S("ArgumentsJson").Trim()==w.Args.GetRawText() && row.S("ActionId")==w.Primary.S("ActionId") &&
            row.S("OrderType")==w.Order && row.S("ActionType")==w.Kind && row.S("Outcome")=="Applied" &&
            row.I("Turn")==w.T && row.I("EmpireIndex")==w.Seat && row.I("Round")==w.Round &&
            OrderedPairs(row.P("Parameters"),w.Parameters) && o.I("Turn")==w.T && o.I("EmpireIndex")==w.Seat &&
            o.S("GameId")==a.S("GameId") && o.S("LoadId")==a.S("LoadId") &&
            o.List("ActionIds").Select(i=>i.Value()).ToArray() is [var id] && id==row.S("ActionId") && At(a,"Input") && At(b,"Returned");
    }

    // These session notices can compare a different prior observation. Only
    // accept their narrow form when the same public endpoints reproduce it.
    static string? InvestorNotices(ActionWitness w,InvestorChange c){
        var a=c.Before;var b=c.After;var ea=w.Before.P("Economy");var eb=w.After.P("Economy");
        if(a.Money!=b.Money || a.Influence==b.Influence)return null;
        string tail="\n- **Updated this turn** Influence="+Number(b.Influence);
        if(a.Home.S("Status")=="Camp")return ea.P("MoneyNetExact").D() is decimal net && eb.P("MoneyNetExact").D()==net &&
            ea.P("ResearchNetExact").D() is decimal science && eb.P("ResearchNetExact").D()==science?tail:null;
        decimal? Industry(InvestorSite s)=>s.Home.At("LiveMeasures.ExactYields.Industry").D();
        if(Industry(a) is not decimal old || Industry(b) is not decimal now ||
            ea.P("MoneyNetExact").D() is not decimal cash || cash!=eb.P("MoneyNetExact").D() ||
            ea.P("ResearchNetExact").D() is not decimal from || eb.P("ResearchNetExact").D() is not decimal to)return null;
        if(old!=now){
            string name=a.Home.S("Name");
            if(name.Length is <1 or >64 || name!=b.Home.S("Name") || name.Trim()!=name ||
                name.Any(x=>!char.IsAsciiLetter(x) && x!=' ') ||
                new[]{w.Before,w.After}.Any(v=>v.List("Settlements").Count(t=>t.S("Name")==name)!=1) ||
                old<0 || now<0 || decimal.Round(old,3)!=old || decimal.Round(now,3)!=now)return null;
            if(name.Contains(' '))name=JsonSerializer.Serialize(name);
            tail+=FormattableString.Invariant($"\n  - *Affected City Shifts vs previous observation `[L2.4]`*: {name}: Ind `{old:0.0##}->{now:0.0##}/t`");
        }
        if(from!=to)tail+=$"\n  - *Empire Macro Shift vs previous observation `[L2.3]`*: SciNet `{PatronSigned(from)}->{PatronSigned(to)}/t`";
        return tail;
    }

    static string? InvestorReadingsText(ActionWitness w,InvestorChange c)
    {
        var a=c.Before;var b=c.After;var m=w.Before.P("Meta");
        if(a.Resource.Length!=10 || !a.Resource.StartsWith("Resource",StringComparison.Ordinal) ||
            !a.Resource[8..].All(char.IsAsciiDigit) || a.Ledger!="Strategic"+a.Resource[8..] ||
            !Version.TryParse(m.S("BridgeVersion"),out var version) || version<new Version(0,6,17) ||
            new[]{w.Before,w.After}.Any(v=>v.P("Economy").List("Resources")
                .Where(r=>r.S("MapResourceName").Same(a.Resource) || r.S("Name").Same(a.Ledger)).Take(2).ToArray()
                is not [var item] || item.P("HaveGodAccess").ValueKind!=JsonValueKind.False))return null;
        string where=CampFirstListing(c)?
            $" Own camp {a.Place}, extractor {b.District} now listed. Camp source 0->{Number(b.Produced-a.Produced)}.":
            a.Home.S("Status")=="Camp"?
            $" Own camp {a.Place}, district {b.District} changed from Exploitation to extractor. Camp source 0->{Number(b.Produced-a.Produced)}.":
            $" Own city {a.Place}, extractor {b.District}.";
        return where+FormattableString.Invariant($" Net readings F{m.I("SandboxFrame")}->F{w.Frame}. ")+
            $"Influence stock {Number(a.Influence)}->{Number(b.Influence)}. {a.Ledger} produced access {Number(a.Produced)}->{Number(b.Produced)}, total access {Number(a.Access)}->{Number(b.Access)}."+SeparateCampCount(w,c);
    }

    // The host compares against its previous observation. Two visible endpoints can
    // reproduce these lines even if another observation intervened. This proves
    // their content only, never a causal effect on city growth or science.
    static string? InvestorGrowthTail(ActionWitness w,InvestorChange c,string original){
        static decimal? Fixed(J raw){
            if(raw.D() is not decimal v || v is <=-2147483.648m or >=2147483.647m)return null;
            string text=raw.GetRawText();int dot=text.IndexOf('.');
            return text.IndexOfAny(['e','E'])<0 && (dot<0 || text.TrimEnd('0').Length<=dot+4)?v:null;
        }
        static bool Keys(J row)=>row.ValueKind==JsonValueKind.Object && row.EnumerateObject()
            .Select(p=>p.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count()==row.EnumerateObject().Count();
        var a=c.Before;var b=c.After;
        if(a.Money!=b.Money || a.Price<=0 || a.Influence-b.Influence!=a.Price ||
            w.Before.P("Economy").I("FixedPointScale")!=1000 || w.After.P("Economy").I("FixedPointScale")!=1000 ||
            Fixed(w.Before.At("Economy.ResearchNetExact")) is not decimal from ||
            Fixed(w.After.At("Economy.ResearchNetExact")) is not decimal to || from==to ||
            Fixed(w.Before.At("Economy.MoneyNetExact")) is not decimal cash || Fixed(w.After.At("Economy.MoneyNetExact"))!=cash)return null;
        string updated="\n- **Updated this turn** Influence="+Number(b.Influence);
        string macro=$"\n  - *Empire Macro Shift vs previous observation `[L2.3]`*: SciNet `{PatronSigned(from)}->{PatronSigned(to)}/t`";
        if(original!=updated+macro)return null;

        var m=w.Before.P("Meta");
        var old=w.Before.List("Settlements").ToArray();var next=w.After.List("Settlements").ToArray();
        if(old.Length==0 || old.Length!=next.Length)return null;
        var ids=new HashSet<ulong>();var tiles=new HashSet<int>();var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var changes=new List<string>();
        foreach(var y in next){
            string name=y.S("Name");int tile=y.I("TileIndex");var key=y.P("SettlementGuid");
            if(key.ValueKind!=JsonValueKind.Number || !key.TryGetUInt64(out var id) || id==0 || !ids.Add(id) ||
                old.Where(x=>x.P("SettlementGuid").ValueKind==JsonValueKind.Number &&
                    x.P("SettlementGuid").TryGetUInt64(out var prior) && prior==id).Take(2).ToArray() is not [var x] ||
                x.S("Status")!="City" || y.S("Status")!="City" || x.S("Name")!=name || !names.Add(name) ||
                name.Length>64 || ShiftCityName(name) is not {} label || x.I("TileIndex")!=tile || !tiles.Add(tile) ||
                !ExactSite(x,y,m.I("WorldWidth"),m.I("WorldHeight")) ||
                new[]{x,y}.Any(z=>!Keys(z) || !Keys(z.P("LiveMeasures")) || !Keys(z.At("LiveMeasures.Growth")) ||
                    !Keys(z.At("LiveMeasures.ExactYields")) || z.EnumerateObject().Any(p=>
                        p.Name.Trim().Same("OwnerEmpireIndex") && z.I("OwnerEmpireIndex")!=w.Seat)))return null;
            var left=x.P("LiveMeasures");var right=y.P("LiveMeasures");
            foreach(var field in new[]{"Population","StabilityTarget"}){
                if(Fixed(left.P("ExactYields").P(field)) is not decimal v || Fixed(right.P("ExactYields").P(field))!=v ||
                    v<0 || field=="Population" && decimal.Truncate(v)!=v ||
                    field=="StabilityTarget" && v>100)return null;
            }
            if(Fixed(left.At("Growth.Net")) is not decimal prev || Fixed(right.At("Growth.Net")) is not decimal now ||
                Fixed(left.At("ExactYields.Industry")) is not decimal oldInd || oldInd<0 ||
                Fixed(right.At("ExactYields.Industry")) is not decimal newInd || newInd<0)return null;
            if(prev==now){
                if(oldInd!=newInd)return null;
                continue;
            }
            // Same line, same named city. Render only the displayed net growth and optional industry.
            string line=$"{label}: FoodNet `{PatronSigned(prev)}->{PatronSigned(now)}/t`";
            if(oldInd!=newInd)line+=FormattableString.Invariant($", Ind `{oldInd:0.0##}->{newInd:0.0##}/t`");
            changes.Add(line);
        }
        return changes.Count==0?null:updated+"\n  - *Affected City Shifts vs previous observation `[L2.4]`*: "+
            string.Join("; ",changes)+macro;
    }

    static string InvestorFeedback(ActionWitness w,InvestorChange c,J tool)=>InvestorFeedbackText(w,c,tool,"");
    static string InvestorFeedbackText(ActionWitness w,InvestorChange c,J tool,string notice){
        if(w.Delivery!=null)return w.Delivery;
        var a=c.Before;var b=c.After;
        if(VerifiedBody(tool.P("Delivery"),w.Body)!=w.Body || w.Body.IndexOfAny(['\r','\u2028','\u2029'])>=0)
            return "UnboundBody";
        bool addition=CampFirstListing(c);
        if(addition && (w.ExactReceiver<=tool.I("ProviderCallSequence") || tool.I("ProviderCallSequence")<=0 ||
           tool.At("Delivery.OrderText").Known() || tool.At("Delivery.MovementAlert").Known()))return "UnboundCampReceiver";
        var stars=DirectDistrictStars(w) ?? (addition?ScopedProgress(w,false,maxedBuilder:true):null);
        var tail=addition?CampListingNotice(w,c):InvestorNotices(w,c);
        if(stars==null || tail==null)return "UnboundInvestorNotices";
        string message=InvestorBuildLine(c);
        // Only the exact old receipt or the fully reconstructed new suffix is allowed.
        if(w.Primary.S("VerificationMessage")!=message+stars && InvestorReadingsText(w,c) is {} extra)message+=extra+notice;
        message+=stars;
        if(w.Primary.S("VerificationMessage")!=message || w.Body.Split('\n',2)[0]!="SUCCESS: "+message.Split('\n',2)[0])
            return "Mismatch";
        if(a.Home.S("Status")=="City")tail=InvestorGrowthTail(w,c,tail)??tail;
        return w.Body=="SUCCESS: "+message+tail?"Match":"UnboundInvestorNotices";
    }

    void CheckInvestor(ActionWitness w,J row,J tool,int slot,int count){
        bool bound=InvestorBound(w,row,tool,slot,count);
        var c=bound?ReadInvestor(w):null;
        if(c==null && bound && CampListingPosted(w,row,tool) && KnownOwnInvestor(w) is {} fogged){
            CheckKnownInvestor(w,fogged,row,tool);
            return;
        }
        if(c!=null && CampFirstListing(c) && !CampListingPosted(w,row,tool))c=null;
        CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,"PowerInvestor.OwnBuild",
            "bound",c!=null?"bound":"",c!=null?null:"NoBoundInvestorSite");
        if(c==null)return;
        string notice=ReportedInvestorNotice(w,c,row,tool);
        string state=InvestorFeedbackText(w,c,tool,notice);
        if(state=="UnboundInvestorNotices" && InvestorCityShifts(w,c,row,tool,notice)){
            state="Match";
            CheckValue("InvestorDetail",w.T,w.Seat,w.Round,w.Frame,"CityExtractorAccessAndVisibleShifts","bound","bound");
        }
        if(state=="Match" && notice.Length>0)
            CheckValue("InvestorPostUse",w.T,w.Seat,w.Round,w.Frame,"ActionNotReadyAtReturn","bound","bound");
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,"PowerInvestor.SiteUsesQuoteMoneyAndInfluence",
            "bound",state=="Match"?"bound":"",state);
        if(state=="Match" && c.Before.Home.S("Status")=="Camp"){
            bool detailed=InvestorReadingsText(w,c) is {Length:>0} extra &&
                w.Primary.S("VerificationMessage").Split('\n')[0].EndsWith(extra,StringComparison.Ordinal);
            CheckValue("InvestorDetail",w.T,w.Seat,w.Round,w.Frame,"CampExtractorAndAccess",
                "bound",detailed?"bound":"",detailed?"Match":"CampAccessNotReported");
        }
    }
}
