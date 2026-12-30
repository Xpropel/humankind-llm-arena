using J=System.Text.Json.JsonElement;
using System.Text.Json;
using static Source;
internal sealed partial class Trial
{
    // The city field, listed district sum and city total are distinct. A
    // later matching aggregate can never replace the observed order frame.
    static string UpgradeFaithFacts(ActionWitness w,J city)=>ReadUpgradeFaith(w,city,out _);
    static string ReadUpgradeFaith(ActionWitness w,J city,out string verifiedClause)
    {
        verifiedClause="";
        const string start=" the city's district faith field is ";
        const string listed=" shown district rows sum to ";
        const string separate=" The separate city total is ";
        const string alert=" The field and rows differ. Refresh the city before using this rate.";
        const string legacy=" This city's net faith from districts at F";
        var body=w.Body;var m=w.After.P("Meta");var y=city.P("LiveMeasures");
        int width=m.I("WorldWidth"),height=m.I("WorldHeight"),scale=w.After.P("Economy").I("FixedPointScale");
        bool present=body.Contains(start) || body.Contains(listed) || body.Contains(separate) || body.Contains(alert);
        string unknown=present?"Mismatch":"Unavailable";
        if(city.S("Status")!="City" || !PositiveId(city.P("SettlementGuid").Value()) ||
            width<1 || height<1 || scale<1 || m.I("SandboxFrame")!=w.Frame || m.I("Turn")!=w.T || m.I("EmpireIndex")!=w.Seat ||
            !HasRows(city,"Districts") || !city.List("Districts").Any())return unknown;
        bool Value(J raw,J shown,out decimal amount){
            amount=0;
            if(raw.D() is not decimal n || n<0 || n>=int.MaxValue || n*scale>=int.MaxValue || n*scale!=decimal.Truncate(n*scale) ||
                shown.ValueKind!=JsonValueKind.Number || !shown.TryGetSingle(out float f) || !float.IsFinite(f) || f!=(float)n)return false;
            amount=n;return true;
        }
        if(!Value(y.At("ExactYields.Faith"),city.At("Yields.Faith"),out decimal field))return unknown;
        var sites=new HashSet<int>();var keys=new HashSet<string>(StringComparer.Ordinal);
        decimal sum=0;
        foreach(var row in city.List("Districts")){
            string id=row.P("DistrictGuid").Value();var val=row.At("Yields.Faith");
            if(row.P("DistrictGuid").D()==null || !PositiveId(id) || !keys.Add(id) ||
                !sites.Add(row.I("TileIndex")) || !ExactSite(row,row,width,height) ||
                !Value(val,val,out decimal rate))return unknown;
            sum+=rate;
        }
        if(sum==field)return present?"Mismatch":"NoSplit";
        string old=legacy+w.Frame+" is "+Number(field)+".";
        if(!present){
            if(!body.Contains(legacy))return "Missing";
            return body.Split(legacy).Length==2 && body.Contains(old)?"FieldOnly":"Mismatch";
        }
        string label=$" At F{w.Frame}"+start+Number(field)+$". The {sites.Count}"+listed+Number(sum)+".";
        if(Value(y.P("SumOfFaithInSettlementExact"),y.P("SumOfFaithInSettlement"),out decimal total))
            label+=separate+Number(total)+".";
        label+=alert;
        if(body.Contains(legacy) || !body.Contains(label,StringComparison.Ordinal) ||
            new[]{start,listed,separate,alert}.Any(x=>body.Split(x).Length!=label.Split(x).Length))return "Mismatch";
        verifiedClause=label;
        return "Match";
    }
    void CheckUpgradeFaith(ActionWitness w,J city)
    {
        string state=UpgradeFaithFacts(w,city);
        if(state=="NoSplit" || state=="Unavailable")return;
        string? status=w.Delivery??(state=="Match"?null:state);
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,w.Kind+".CityAndDistrictFaith",
            "distinct",state=="Match"?"distinct":state,status);
    }
}
