using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static readonly JsonSerializerOptions ShiftNameJson=new(){Encoder=JavaScriptEncoder.Create(UnicodeRanges.All)};
    // Only verifiable raw names. Never infer a translated alias, generated label or a city from its position.
    static string? ShiftCityName(string name)
    {
        if(string.IsNullOrWhiteSpace(name) || name!=name.Trim() ||
            name.Any(c=>char.IsControl(c) || char.GetUnicodeCategory(c)==UnicodeCategory.Format ||
                c is ':' or ';' or ',' or '：' or '；' or '，' or '`' or '*' or '[' or ']' or '#' or '%' or '|' or '<' or '>' or '\u2028' or '\u2029'))return null;
        if(name.Length<=64 && char.IsLetter(name[0]) && name.All(c=>c is '\'' or '-' or '’' ||
            char.IsLetter(c) && (c<='\u024f' || c is >= '\u1e00' and <= '\u1eff')))return name;
        return JsonSerializer.Serialize(name,ShiftNameJson);
    }
    static bool BuyoutCityShifts(ActionWitness w,string target,int before,int after,bool foodOnly=false)
    {
        const string header="  - *Affected City Shifts vs previous observation `[L2.4]`*: ";
        var m=w.Before.P("Meta");var n=w.After.P("Meta");
        if(!PositiveId(target) || (foodOnly?before!=after:before<=after) || after<0 || w.Seat<0 || w.T<=0 ||
            m.I("Turn")!=w.T || n.I("Turn")!=w.T || m.I("EmpireIndex")!=w.Seat || n.I("EmpireIndex")!=w.Seat ||
            m.S("GameId")=="" || m.S("LoadId")=="" || m.S("GameId")!=n.S("GameId") || m.S("LoadId")!=n.S("LoadId") ||
            m.I("SandboxFrame")<0 || m.I("SandboxFrame")>=w.Frame || n.I("SandboxFrame")!=w.Frame)return false;
        var text=w.Body.Replace("\r\n","\n");
        if(text.Contains('\r') || text.Contains('\u2028') || text.Contains('\u2029'))return false;
        string[] markers=["Affected City Shifts","[L2.4]","Pop `","FoodNet `","Ind `","StabTarget `"];
        if(text.Split('\n').Where(line=>markers.Any(key=>line.Contains(key,StringComparison.Ordinal))).Take(2).ToArray()
            is not [var actual] || !actual.StartsWith(header,StringComparison.Ordinal))return false;

        bool Cities(J view,out Dictionary<string,J> cities){
            cities=new(StringComparer.Ordinal);
            var ids=new HashSet<string>(StringComparer.Ordinal);
            var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if(!HasRows(view,"Settlements"))return false;
            foreach(var row in view.List("Settlements")){
                var id=row.P("SettlementGuid");string name=row.S("Name");
                if(id.ValueKind!=JsonValueKind.Number || !id.TryGetUInt64(out var guid) || guid==0 ||
                    !ids.Add(id.GetRawText()) || !UniqueKeys(row) || row.S("Status")=="")return false;
                if(name!="" && !names.Add(name))return false;
                if(!row.S("Status").Equals("City",StringComparison.OrdinalIgnoreCase))continue;
                if(ShiftCityName(name)==null || row.P("OwnerEmpireIndex").Known() && row.I("OwnerEmpireIndex")!=w.Seat)return false;
                cities.Add(id.GetRawText(),row);
            }
            return cities.ContainsKey(target);
        }
        if(!Cities(w.Before,out var old) || !Cities(w.After,out var now) || old.Count!=now.Count)return false;
        var shifted=new List<string>();
        foreach(var b in w.After.List("Settlements").Where(x=>x.S("Status").Equals("City",StringComparison.OrdinalIgnoreCase))){
            string id=b.P("SettlementGuid").GetRawText();
            if(!old.TryGetValue(id,out var a) || a.S("Name")!=b.S("Name"))return false;
            if(foodOnly && id==target &&
                (a.At("LiveMeasures.Growth.Net").D() is not decimal oldNet ||
                 b.At("LiveMeasures.Growth.Net").D() is not decimal newNet || oldNet>=newNet))return false;
            var fields=new List<string>();
            bool Add(string label,string key,string format,string unit){
                J left=a.P("LiveMeasures").At(key),right=b.P("LiveMeasures").At(key);
                if(!left.Known() && !right.Known())return label!="Pop" || id!=target;
                if(left.D() is not decimal x || right.D() is not decimal y || decimal.Round(x,3)!=x || decimal.Round(y,3)!=y)return false;
                if(label=="Pop" && (x<0 || y<0 || x!=decimal.Truncate(x) || y!=decimal.Truncate(y) ||
                    id==target && (x!=before || y!=after)))return false;
                if(x!=y)fields.Add(label+" `"+x.ToString(format,CultureInfo.InvariantCulture)+(unit=="%"?"%":"")+
                    "->"+y.ToString(format,CultureInfo.InvariantCulture)+unit+"`");
                return true;
            }
            if(!Add("Pop","ExactYields.Population","0.###","") || !Add("FoodNet","Growth.Net","+0.0##;-0.0##;0.0","/t") ||
                !Add("Ind","ExactYields.Industry","0.0##","/t") || !Add("StabTarget","ExactYields.StabilityTarget","0.###","%"))return false;
            if(fields.Count!=0)shifted.Add(ShiftCityName(a.S("Name"))+": "+string.Join(", ",fields));
        }
        return shifted.Count>0 && actual==header+string.Join("; ",shifted);
    }
}
