using System.Globalization;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Extra lines are issued in this order. In particular a plausible-looking
    // quote before the balance must not bypass all the checks that follow it.
    // A mismatch in a *prior* reading alone does not prove a false statement.
    // The formatter may have advanced its baseline before the order was posted.
    static string CashNotices(ActionWitness w,CashPurchase c,string tail)
    {
        const string update="- **Updated this turn** ",price="- Buyout estimates ",
            cities="  - *Affected City Shifts vs previous observation `[L2.4]`*: ",
            macro="  - *Empire Macro Shift vs previous observation `[L2.3]`*: ";
        var baseline=CashNoticeEndpoints(w,c,tail);
        if(baseline=="Conflict")return baseline;
        if(w.Primary.S("VerificationMessage").Split('\n').Any(line=>
            line.StartsWith(cities,StringComparison.Ordinal)||line.StartsWith(macro,StringComparison.Ordinal)))return "Conflict";
        if(tail.Length==0)return baseline;
        string? towns=null,totals=null;
        int previous=0;
        string? updateLine=null,quoteLine=null;
        var wallet=w.After.P("Economy");
        foreach(string line in tail.Split('\n')){
            string left=line.TrimStart();
            bool Starts(string s)=>left.StartsWith(s.TrimStart(),StringComparison.OrdinalIgnoreCase);
            int section=Starts(update)?1:Starts(price)?2:Starts(cities)?3:Starts(macro)?4:0;
            if(section==0){
                // A second labelled cash value is not a second account.
                if(Starts("Money=") || Starts("- Money="))return "Conflict";
                continue;
            }
            if(section<=previous)return "Conflict";
            previous=section;
            if(section==1){
                updateLine=left;
                var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach(string pair in left[update.Length..].Split(", ",StringSplitOptions.None)){
                    int split=pair.IndexOf('=');
                    if(split<=0)continue;
                    string key=pair[..split];
                    if(key is not ("Money" or "Influence" or "Fame" or "Era" or "Stars"))continue;
                    if(!seen.Add(key))return "Conflict";
                    if(key=="Money" && pair!="Money="+Number(c.After))return "Conflict";
                    if(key=="Influence" && wallet.P("InfluenceStockExact").D() is decimal funds &&
                       NativeDecimal(wallet.P("InfluenceStockRaw"),wallet.I("FixedPointScale"))==funds &&
                       pair!="Influence="+Number(funds))return "Conflict";
                }
            }
            if(section==2){
                quoteLine=left;
                if(!left.StartsWith($"- Buyout estimates F{w.Frame}, each from {Number(c.After)} Money | ",StringComparison.Ordinal))
                    return "Conflict";
            }
            if(section==3)towns=left[cities.TrimStart().Length..];
            if(section==4)totals=left[macro.TrimStart().Length..];
        }

        // A result cannot be complete just because the estimate was dropped
        // when building the expected string. Absence is not a fictitious price.
        // Other simultaneous notices can precede this block. Isolate it only to
        // detect a contradiction, never to certify an unrecognized surrounding text.
        if(baseline=="Unverified" && updateLine!=null &&
           CashNoticeEndpoints(w,c,"\n"+updateLine+(quoteLine==null?"":"\n"+quoteLine))=="Conflict")return "Conflict";
        bool verified=baseline=="EndpointsReproduced";
        if(quoteLine==null && OwnQueueForecast(w.After,w.T,w.Seat,w.Frame,c.After)!="")verified=false;
        var table=CashShiftCities(w,out var complete);
        if(table==null || !complete)verified=false;
        if(towns!=null && table!=null){
            var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var piece in towns.Split("; ",StringSplitOptions.None)){
                int marker=piece.IndexOf(": ",StringComparison.Ordinal);
                if(marker<=0){verified=false;continue;}
                string name=piece[..marker];
                if(!seen.Add(name))return "Conflict";
                if(!table.TryGetValue(name,out var city)){
                    // An official localized label may be appended to a quoted name.
                    if(table.Keys.All(n=>!n.StartsWith('"')) && ShiftCityName(name)==name)return "Conflict";
                    verified=false;
                    continue;
                }
                if(CashEndConflict(piece[(marker+2)..],city.P("LiveMeasures"),false))return "Conflict";
            }
        }
        if(totals!=null && UniqueKeys(wallet) && CashEndConflict(totals,wallet,true))return "Conflict";
        return verified?baseline:"Unverified";
    }

    // Only compare a visible, uniquely named city at the same position.
    static Dictionary<string,J>? CashShiftCities(ActionWitness w,out bool complete)
    {
        complete=false;
        bool numeric=true;
        Dictionary<string,J>? Read(J view){
            int width=view.P("Meta").I("WorldWidth");
            int height=view.P("Meta").I("WorldHeight");
            if(!HasRows(view,"Settlements") || width<=0 || height<=0)return null;
            var names=new Dictionary<string,J>(StringComparer.OrdinalIgnoreCase);
            var ids=new HashSet<ulong>();var tiles=new HashSet<int>();
            foreach(var s in view.List("Settlements")){
                if(s.ValueKind!=JsonValueKind.Object || !UniqueKeys(s) || s.S("Status")=="" ||
                   s.P("SettlementGuid").ValueKind!=JsonValueKind.Number ||
                   !s.P("SettlementGuid").TryGetUInt64(out var guid) || guid==0 || !ids.Add(guid))return null;
                if(!s.S("Status").Equals("City",StringComparison.OrdinalIgnoreCase))continue;
                var m=s.P("LiveMeasures");
                int tile=s.I("TileIndex");
                if(s.S("Status")!="City" || tile<0 || tile>=(long)width*height || !tiles.Add(tile) ||
                   s.P("OwnerEmpireIndex").Known() && s.I("OwnerEmpireIndex")!=w.Seat ||
                   s.P("Column").Known() && s.I("Column")!=tile%width || s.P("Row").Known() && s.I("Row")!=tile/width ||
                   ShiftCityName(s.S("Name")) is not {} label || !names.TryAdd(label,s))return null;
                if(new[]{"ExactYields.Population","Growth.Net","ExactYields.Industry","ExactYields.StabilityTarget"}
                     .Any(k=>m.At(k).D() is not decimal v || decimal.Round(v,3)!=v))numeric=false;
            }
            return names;
        }
        if(Read(w.Before) is not {Count:>0} before || Read(w.After) is not {} after ||
           before.Count!=after.Count || after.Any(z=>!before.TryGetValue(z.Key,out var a) ||
               a.P("SettlementGuid").Value()!=z.Value.P("SettlementGuid").Value() ||
               a.S("Name")!=z.Value.S("Name") || a.I("TileIndex")!=z.Value.I("TileIndex")))return null;
        complete=numeric;
        return after;
    }

    // No value is extracted from a user-defined label. Rebuild the signed
    // terminal value from its numeric field. A missing source remains unknown.
    static bool CashEndConflict(string text,J source,bool macro)
    {
        const string net="+0.0###########################;-0.0###########################;0.0";
        var seen=new HashSet<string>(StringComparer.Ordinal);
        foreach(string part in text.Split(", ",StringSplitOptions.None)){
            int split=part.IndexOf(" `",StringComparison.Ordinal),at=part.IndexOf("->",StringComparison.Ordinal);
            if(split<1 || at<=split+2 || !part.EndsWith('`'))continue;
            string key=part[..split];
            (string path,string format,string unit)=(macro,key) switch{
                (true,"MoneyNet")=>("MoneyNetExact",net,"/t"),
                (true,"SciNet")=>("ResearchNetExact",net,"/t"),
                (false,"Pop")=>("ExactYields.Population","0.###",""),
                (false,"FoodNet")=>("Growth.Net","+0.0##;-0.0##;0.0","/t"),
                (false,"Ind")=>("ExactYields.Industry","0.0##","/t"),
                (false,"StabTarget")=>("ExactYields.StabilityTarget","0.###","%"),
                _=>("","","")
            };
            if(path=="")continue;
            if(!seen.Add(key))return true;
            if(source.At(path).D() is not decimal v || !part.EndsWith(unit+"`",StringComparison.Ordinal))continue;
            string expected=v.ToString(format,CultureInfo.InvariantCulture);
            int end=part.Length-unit.Length-1;
            const NumberStyles numeric=NumberStyles.AllowLeadingSign|NumberStyles.AllowDecimalPoint;
            if(end>at+2 && decimal.TryParse(part.AsSpan(at+2,end-at-2),numeric,CultureInfo.InvariantCulture,out var shown) &&
               decimal.TryParse(expected,numeric,CultureInfo.InvariantCulture,out var actual) && shown!=actual)return true;
        }
        return false;
    }
}
