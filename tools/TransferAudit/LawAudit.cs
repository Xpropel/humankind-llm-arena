using System.Globalization;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    sealed record LawRecord(string Id,string Choice,int Index,string Title,decimal Quote,decimal Next,decimal Start,decimal End,
        bool Affordable,string Axis,int Prior,int Later,string ShortName,string Orientation,string LimitNotice="");
    static LawRecord? ChosenLaw(ActionWitness w)=>
        ReadCivicExecution(w,out var pole) is {} law && !pole?law:null;

    static LawRecord? ReadCivicExecution(ActionWitness w,out bool pole)
    {
        pole=false;
        var p=w.Parameters;var args=w.Args;var t=w.Primary;
        var a=w.Before.P("Meta");var b=w.After.P("Meta");
        string id=p.S("civicName");int pick=args.I("choice");
        if(w.Kind!="activate_civic" || w.Order!="OrderActivateCivic" || !SuccessfulOrder(t) ||
            t.S("ActionType")!=w.Kind || t.S("OrderType")!=w.Order || t.S("ActionId")=="" ||
            !UniqueKeys(p) || !UniqueKeys(args) || args.ValueKind!=JsonValueKind.Object || p.ValueKind!=JsonValueKind.Object ||
            args.EnumerateObject().Count()!=2 || p.EnumerateObject().Count()!=2 || string.IsNullOrWhiteSpace(id) ||
            args.S("civic")!=id || pick<0 || p.S("choiceIndex")!=pick.ToString(CultureInfo.InvariantCulture) ||
            w.T<1 || w.Seat<0 || a.I("SandboxFrame")<0 || a.I("SandboxFrame")>=w.Frame || b.I("SandboxFrame")!=w.Frame ||
            a.P("SeatObservationSequence").D() is not decimal seq || seq<=0 || !(b.P("SeatObservationSequence").D()>seq) ||
            new[]{"GameId","LoadId","BridgeVersion"}.Any(k=>string.IsNullOrWhiteSpace(a.S(k)) || a.S(k)!=b.S(k)) ||
            new[]{a,b}.Any(m=>!m.B("IsAlive") || m.I("Turn")!=w.T || m.I("EmpireIndex")!=w.Seat) ||
            new[]{w.Before,w.After}.Any(v=>!HasRows(v,"UnavailableSections") || v.List("UnavailableSections").Any()))return null;
        J u=w.Before.P("CultureAndCivics"),v=w.After.P("CultureAndCivics");
        J[] Law(J book)=>book.List("Civics").Where(x=>string.Equals(x.S("DefinitionName"),id,StringComparison.OrdinalIgnoreCase)).ToArray();
        if(Law(u) is not [var original] || Law(v) is not [var active] ||
            original.S("DefinitionName")!=id || active.S("DefinitionName")!=id || original.S("Status")!="Available" ||
            active.S("Status")!="Enacted" || original.S("ActiveChoiceName")!="" ||
            !original.B("CanEnactNow") || original.S("ActivateFailureFlags")!="None" ||
            !u.B("CanAffordEnactCivic") || v.P("CanAffordEnactCivic").ValueKind is not (JsonValueKind.True or JsonValueKind.False))return null;
        string choice=active.S("ActiveChoiceName");
        J Item(J law){
            var list=law.List("Choices").ToArray();
            if(list.Any(x=>x.I("ChoiceIndex")<0 || string.IsNullOrWhiteSpace(x.S("Name"))) ||
                list.Select(x=>x.I("ChoiceIndex")).Distinct().Count()!=list.Length ||
                list.Select(x=>x.S("Name")).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=list.Length)return default;
            return list.SingleOrDefault(x=>x.I("ChoiceIndex")==pick && x.S("Name")==choice);
        }
        var selected=Item(original);
        if(!selected.Known() || active.List("Choices").Any() && !Item(active).Known() ||
            string.IsNullOrWhiteSpace(active.S("LocalizedActiveChoiceName")) ||
            u.P("EnactCivicInfluenceCostExact").D() is not decimal quote || quote<0 ||
            v.P("EnactCivicInfluenceCostExact").D() is not decimal next || next<0 ||
            w.Before.P("Economy").P("InfluenceStockExact").D() is not decimal start || start<quote ||
            w.After.P("Economy").P("InfluenceStockExact").D() is not decimal end || end<0 || start-end!=quote)return null;
        string axis=selected.S("ShiftAxis");
        if(axis=="" || !selected.P("ShiftDelta").TryNumber53(out int delta) || delta==0 ||
            u.List("IdeologicalAxes").Where(x=>x.S("AxisName")==axis).ToArray() is not [var left] ||
            v.List("IdeologicalAxes").Where(x=>x.S("AxisName")==axis).ToArray() is not [var right] ||
            !left.B("IsActive") || !right.B("IsActive") || !left.P("Value").TryNumber53(out int from) ||
            !right.P("Value").TryNumber53(out int to) || right.S("LocalizedAxisName")=="" ||
            right.S("OrientationName")=="")return null;
        string notice="";
        if((long)to-from!=delta){
            if(!CivicPole(w,original,active,left,right,pick,from,to,delta,stationary:from==to))return null;
            pole=true;
            if(from==to)
                notice=FormattableString.Invariant($" | Ideology {axis} stayed at the {(delta<0?"lower":"upper")} limit {from}. Selected shift {delta:+0;-0;0}, observed change 0 ({from} -> {to}).");
        }
        return new(id,choice,pick,active.S("LocalizedActiveChoiceName"),quote,next,start,end,v.B("CanAffordEnactCivic"),
            axis,from,to,right.S("LocalizedAxisName"),right.S("OrientationName"),notice);
    }
    static bool LawDelivery(string body,LawRecord law)
    {
        string head=$"SUCCESS: Enacted `{law.Id}` => **{law.Title} (`{law.Choice}`)**! | Net Influence change=`{Number(law.End-law.Start)}`, "+
            $"Remaining Influence=`{Number(law.End)}`, NextCivicEnactCost=`{Number(law.Next)}` Inf (CanAffordAnother=`{law.Affordable}`)";
        string axis=$"Previous value={law.Prior} -> {law.ShortName} value={law.Later}, orientation={law.Orientation}";
        string terms=$" | Selected choiceIndex={law.Index}, pre-order quote {Number(law.Quote)} Influence, balance {Number(law.Start)} -> {Number(law.End)}. Quote agrees with the net decrease.";
        if(law.LimitNotice.Length!=0)
            return law.Prior==law.Later && body.StartsWith(head,StringComparison.Ordinal) &&
                body.EndsWith(law.LimitNotice+terms,StringComparison.Ordinal) &&
                !body.Contains("IdeologyShift=") && !body.Contains("Previous value=") &&
                new[]{"SUCCESS: Enacted","NextCivicEnactCost=","Net Influence change=","Remaining Influence=",
                   " | Ideology ","Selected shift ","observed change ","Selected choiceIndex=","pre-order quote ",
                   "Quote agrees with the net decrease."}.All(s=>body.Split(s,StringSplitOptions.None).Length==2);
        return body.StartsWith(head,StringComparison.Ordinal) && body.Split(axis).Length==2 &&
            (body.Contains(axis+" [") || body.Contains(axis+" |")) &&
            new[]{"SUCCESS: Enacted","NextCivicEnactCost=","Net Influence change=","Remaining Influence="}.All(s=>body.Split(s).Length==2) &&
            (!body.Contains("Selected choiceIndex=") && !body.Contains("pre-order quote") ||
                body.Contains(terms) && body.Split("Selected choiceIndex=").Length==2 && body.Split("pre-order quote").Length==2);
    }
    void CheckLaw(ActionWitness w,J tool=default)
    {
        var law=ReadCivicExecution(w,out bool pole);
        if(law is {LimitNotice.Length:>0}){
            CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,"CivicEnactedAtUnchangedLimit","enacted","enacted");
            bool disclosed=w.Primary.S("VerificationMessage").Contains(" | Ideology ",StringComparison.Ordinal);
            bool bound=w.Delivery==null && w.ExactReceiver>tool.I("ProviderCallSequence") &&
                tool.At("Delivery.OrderText").Known() && CheckedCivicReply(w,tool,law);
            CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,"CivicPriceAndStationaryAxis","exact",
                bound?"exact":"no",w.Delivery??(!disclosed?"AxisLimitNotDisclosed":
                    w.ExactReceiver<=0?"MissingExactReceiver":null));
            return;
        }
        if(law!=null && pole){
            CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,"CivicChoiceStatusPriceAtPole","observed","observed");
            CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,"LawPriceAndAxisLimit","exact",
                ReceivedCivicPole(w,tool,law)?"exact":"no",w.Delivery??(w.ExactReceiver<=0?"MissingExactReceiver":null));
            return;
        }
        CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,"CivicChoiceStatusPriceAndAxis","observed",law==null?"no":"observed",
            law==null?"UnboundCivic":null);
        if(law==null)return;
        bool correct=CheckedCivicReply(w,tool,law);
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,"LawIdentityInfluenceAndAxis","exact",correct?"exact":"no",w.Delivery);
    }
    static TargetAssessment LawTarget(ActionWitness w,SimulationWitness a,SimulationWitness b)
    {
        if(ReadCivicExecution(w,out bool pole) is not {} law || !WitnessPair(a,b,w.T,w.Seat,w.Before.P("Meta").I("SandboxFrame"),w.Frame))
            return Unread("UnboundCivic");
        if(pole && (!CivicPoleBook(a,w.Before,law) || !CivicPoleBook(b,w.After,law)))
            return Unread("MissingPoleBook");
        bool? Funds(SimulationWitness s,J view,decimal balance){
            J physical=s.Actual.P("Balances"),e=view.P("Economy");
            foreach(var (key,expected) in new (string,decimal?)[]{("Influence",balance),("InfluenceRate",e.P("InfluenceNetExact").D()),
                ("EconomyRate",e.P("MoneyNetExact").D()),("ResearchRate",e.P("ResearchNetExact").D())}){
                if(expected==null || NativeDecimal(physical.P(key),s.Scale) is not decimal actual)return null;
                if(expected!=actual)return false;
            }
            return true;
        }
        var first=Funds(a,w.Before,law.Start);var last=Funds(b,w.After,law.End);
        if(first==false || last==false)return Observed(false,"CivicBalanceOrNet");
        if(first==null || last==null)return Unread("MissingCivicBalances");
        if(new[]{a,b}.Any(s=>s.Actual.I("LawReadback")!=1))return new("ContextOnly","BalancesWithoutLawBook");
        bool? Match(SimulationWitness s,bool enacted){
            var book=s.Actual.P("OwnLaws");
            if(book.I("Owner")!=w.Seat || book.List("Laws").Where(x=>x.S("Id")==law.Id).ToArray() is not [var row] ||
                book.List("Axes").Where(x=>x.S("Axis")==law.Axis).ToArray() is not [var ax] ||
                !ax.P("Value").TryNumber53(out int value) || row.P("Choice").ValueKind!=JsonValueKind.String)return null;
            if(pole){
                if(string.IsNullOrWhiteSpace(ax.S("Orientation")))return null;
                var axis=(enacted?w.After:w.Before).P("CultureAndCivics").List("IdeologicalAxes").Single(x=>x.S("AxisName")==law.Axis);
                if(ax.S("Orientation")!=axis.S("OrientationName"))return false;
            }
            return row.S("Status")==(enacted?"Enacted":"Available") && row.S("Choice")==(enacted?law.Choice:"") &&
                value==(enacted?law.Later:law.Prior) && (!enacted || ax.S("Orientation")==law.Orientation);
        }
        var old=Match(a,false);var now=Match(b,true);
        if(old==false || now==false)return Observed(false,"LawChoiceOrIdeology");
        if(old==null || now==null)return Unread("MissingLawOrAxis");
        return Observed(true,law.LimitNotice.Length>0?"CivicAndBalancesAtUnchangedLimit":
            pole?"CivicChoiceAxisPoleAndBalances":"CivicChoiceAxisAndBalances");
    }
}
static class CivicReading53
{
    internal static bool TryNumber53(this J item,out int n)
    {
        n=0;
        return item.ValueKind==JsonValueKind.Number && item.TryGetInt32(out n);
    }
}
