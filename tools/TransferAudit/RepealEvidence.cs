using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    sealed record RepealReading(string Id,string Choice,string Axis,int Prior,int Later,string OrientationBefore,
        string OrientationAfter,decimal Price,decimal Next,decimal Start,decimal End,bool Affordable){public bool AtLimit{get;init;} public int Removed{get;init;}}
    static RepealReading? RepealEvidence(ActionWitness w)
    {
        var p=w.Parameters;var args=w.Args;var t=w.Primary;
        var a=w.Before.P("Meta");var b=w.After.P("Meta");
        string id=p.S("civicName");
        if(w.Kind!="cancel_civic" || w.Order!="OrderCancelCivic" || !SuccessfulOrder(t) ||
           t.S("ActionType")!=w.Kind || t.S("OrderType")!=w.Order || t.S("ActionId")=="" ||
           !UniqueKeys(p) || !UniqueKeys(args) || args.ValueKind!=JsonValueKind.Object || p.ValueKind!=JsonValueKind.Object ||
           args.EnumerateObject().Count()!=1 || p.EnumerateObject().Count()!=1 || string.IsNullOrWhiteSpace(id) ||
           id.Any(c=>!(char.IsAsciiLetterOrDigit(c) || c=='_')) || args.S("civic")!=id ||
           w.T<1 || w.Seat<0 || a.I("SandboxFrame")<0 || a.I("SandboxFrame")>=w.Frame || b.I("SandboxFrame")!=w.Frame ||
           a.P("SeatObservationSequence").D() is not decimal seq || seq<=0 || !(b.P("SeatObservationSequence").D()>seq) ||
           new[]{"GameId","LoadId","BridgeVersion"}.Any(k=>string.IsNullOrWhiteSpace(a.S(k)) || a.S(k)!=b.S(k)) ||
           new[]{a,b}.Any(m=>!m.B("IsAlive") || m.I("Turn")!=w.T || m.I("EmpireIndex")!=w.Seat) ||
           new[]{w.Before,w.After}.Any(v=>!HasRows(v,"UnavailableSections") || v.List("UnavailableSections").Any()))return null;
        var u=w.Before.P("CultureAndCivics");var v=w.After.P("CultureAndCivics");
        J[] Entry(J x)=>x.List("Civics").Where(row=>string.Equals(row.S("DefinitionName"),id,StringComparison.OrdinalIgnoreCase)).ToArray();
        if(Entry(u) is not [var old] || Entry(v) is not [var now] || old.S("DefinitionName")!=id || now.S("DefinitionName")!=id ||
           old.S("Status")!="Enacted" || now.S("Status")!="Available" || !old.B("IsReversible") ||
           old.S("CancelFailureFlags")!="None" || !u.B("CanAffordCancelCivic") || !now.B("CanEnactNow") ||
           now.S("ActivateFailureFlags")!="None" || now.P("ActiveChoiceName").ValueKind is not (JsonValueKind.String or JsonValueKind.Null) ||
           now.S("ActiveChoiceName")!="" || v.P("CanAffordEnactCivic").ValueKind is not (JsonValueKind.True or JsonValueKind.False))return null;
        string selected=old.S("ActiveChoiceName");
        J Get(J law){
            var choices=law.List("Choices").ToArray();
            if(choices.Length==0 || choices.Any(c=>c.I("ChoiceIndex")<0 || string.IsNullOrWhiteSpace(c.S("Name"))) ||
                choices.Select(c=>c.I("ChoiceIndex")).Distinct().Count()!=choices.Length ||
                choices.Select(c=>c.S("Name")).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=choices.Length)return default;
            return choices.SingleOrDefault(c=>c.S("Name")==selected);
        }
        var item=Get(old);var left=Get(now);
        var axis=item.S("ShiftAxis");
        if(!item.Known() || !left.Known() || selected.Length==0 || axis.Length==0 ||
           left.I("ChoiceIndex")!=item.I("ChoiceIndex") || left.S("ShiftAxis")!=axis ||
           !item.P("ShiftDelta").TryNumber53(out int delta) || delta==0 ||
           !left.P("ShiftDelta").TryNumber53(out int current) || delta!=current ||
           u.List("IdeologicalAxes").Where(x=>x.S("AxisName")==axis).ToArray() is not [var ax] ||
           v.List("IdeologicalAxes").Where(x=>x.S("AxisName")==axis).ToArray() is not [var bx] ||
           !ax.B("IsActive") || !bx.B("IsActive") || !ax.P("Value").TryNumber53(out int from) || !bx.P("Value").TryNumber53(out int to) ||
           ax.S("OrientationName")=="" || bx.S("OrientationName")=="" ||
           u.P("CancelCivicInfluenceCostExact").D() is not decimal cost || cost<0 ||
           v.P("EnactCivicInfluenceCostExact").D() is not decimal next || next<0 ||
           w.Before.P("Economy").P("InfluenceStockExact").D() is not decimal start || start<cost ||
           w.After.P("Economy").P("InfluenceStockExact").D() is not decimal end || end<0 || start-end!=cost ||
           v.B("CanAffordEnactCivic")!=(end>=next))return null;
        bool bounded=(long)from-to!=delta;
        if(bounded && (!BoundedRepeal(ax,bx,from,to,delta) || a.P("WorldSeed").Known() || b.P("WorldSeed").Known() ||
            Stamp(a,"CapturedAtUtc") is not {} earlier || Stamp(b,"CapturedAtUtc") is not {} later || later<=earlier ||
            a.P("EmpireGuid").Value()!=b.P("EmpireGuid").Value() || !PositiveId(a.P("EmpireGuid").Value()) ||
            !UniqueKeys(old) || !UniqueKeys(now) || !UniqueKeys(ax) || !UniqueKeys(bx)))return null;
        return new(id,selected,axis,from,to,ax.S("OrientationName"),bx.S("OrientationName"),cost,next,start,end,v.B("CanAffordEnactCivic"))
            {AtLimit=bounded,Removed=delta};
    }
    static string RepealDisclosure(string body,RepealReading p)
    {
        string shared=$"SUCCESS: Repealed civic `{p.Id}`. Status=`Available`, CanEnact=True, flags=None, affordable={p.Affordable}. ";
        string price=$"{Number(p.Next)} Influence, stock {Number(p.End)}. ";
        string details=$"Repeal quote {Number(p.Price)} Influence, balance {Number(p.Start)} -> {Number(p.End)}, net decrease {Number(p.Price)}. "+
            $"Removed choice `{p.Choice}`. {p.Axis} value {p.Prior} -> {p.Later}. ";
        const string tail="Inspect `view_panel(tab=\"civics\")` for this law's current choices.";
        var first=body.Split('\n')[0].TrimEnd('\r');
        bool Once(string key)=>body.Split(key).Length==2;
        if(!Once("SUCCESS: Repealed civic") || !Once("Influence, stock") || !Once("Status=`Available`"))return "Mismatch";
        if(first==shared+"Current price "+price+tail && !body.Contains("Repeal quote ") && !body.Contains("Removed choice ") &&
           !body.Contains("Re-enact price "))return "StatusAndNextQuoteOnly";
        if(p.AtLimit){
            string funds=$"Repeal quote {Number(p.Price)} Influence, balance {Number(p.Start)} -> {Number(p.End)}, net decrease {Number(p.Price)}. ";
            if(first==shared+funds+"Re-enact price "+price+tail && Once("Repeal quote ") && Once("Re-enact price ") &&
                Once("net decrease ") && !body.Contains("Removed choice ") && !body.Contains("observed value") &&
                !body.Contains("Current price "))return "BalanceOnlyWithoutAxis";
            details+=$"The observed value reached the displayed {(p.Removed>0?"lower":"upper")} limit of {p.Later}. ";
            if(!Once("observed value reached"))return "Mismatch";
        }
        return first==shared+details+"Re-enact price "+price+tail && Once("Repeal quote ") && Once("Removed choice ") &&
           Once("Re-enact price ") && Once("net decrease ") && !body.Contains("Current price ")?"Match":"Mismatch";
    }
    void CheckRepeal(ActionWitness w,J tool,J pre)
    {
        var term=RepealEvidence(w);
        CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,"CivicRepealAndAxis","observed",term==null?"no":"observed",term==null?"UnboundRepeal":null);
        if(term==null)return;
        var core=BoundLawBody(w,tool,pre);
        var text=core==null?"Mismatch":RepealDisclosure(core,term);
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,"RepealStatusCostBalanceAndAxis","exact",text=="Match"?"exact":"partial",
            w.Delivery ?? (text is "StatusAndNextQuoteOnly" or "BalanceOnlyWithoutAxis"?text:null));
    }
    static TargetAssessment RepealTarget(ActionWitness w,SimulationWitness a,SimulationWitness b)
    {
        if(RepealEvidence(w) is not {} p || !WitnessPair(a,b,w.T,w.Seat,w.Before.P("Meta").I("SandboxFrame"),w.Frame))return Unread("UnboundRepeal");
        bool? Bound(SimulationWitness s,J view,bool old){
            if(s.Actual.I("LawReadback")!=1)return null;
            var book=s.Actual.P("OwnLaws");
            if(book.I("Owner")!=w.Seat || book.List("Laws").Where(x=>x.S("Id")==p.Id).ToArray() is not [var row] ||
              book.List("Axes").Where(x=>x.S("Axis")==p.Axis).ToArray() is not [var axis] ||
              row.P("Choice").ValueKind!=JsonValueKind.String || !axis.P("Value").TryNumber53(out int value))return null;
            if(row.S("Status")!=(old?"Enacted":"Available") || row.S("Choice")!=(old?p.Choice:"") ||
               value!=(old?p.Prior:p.Later) || axis.S("Orientation")!=(old?p.OrientationBefore:p.OrientationAfter))return false;
            var cash=s.Actual.P("Balances");var economy=view.P("Economy");
            foreach(var (name,amount) in new (string,decimal?)[]{("Influence",old?p.Start:p.End),("Money",economy.P("MoneyStockExact").D()),
               ("InfluenceRate",economy.P("InfluenceNetExact").D()),("ResearchRate",economy.P("ResearchNetExact").D()),("EconomyRate",economy.P("MoneyNetExact").D())}){
               if(amount==null || NativeDecimal(cash.P(name),s.Scale) is not decimal level)return null;
               if(level!=amount)return false;
            }
            return true;
        }
        bool? first=Bound(a,w.Before,true),last=Bound(b,w.After,false);
        if(first==false || last==false)return Observed(false,"RepealStatusChoiceAxisOrBalance");
        if(first==null || last==null)return Unread("MissingRepealReadback");
        return Observed(true,"RepealedChoiceAxisAndBalances");
    }
}
