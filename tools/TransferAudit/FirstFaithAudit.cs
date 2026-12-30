using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    sealed record FaithRecord(int From,int Id,string Tenet,int Towns,int Units,decimal Population,int FoundingThreshold,
        decimal Faith,decimal After,int Local,int Global,int Next);

    static FaithRecord? StateCreed(ActionWitness w)
    {
        var p=w.Parameters;var arg=w.Args;var t=w.Primary;
        J a=w.Before.P("Meta"),b=w.After.P("Meta");
        string selected=p.S("tenetName");
        if(w.Kind!="choose_religious_tenet" || w.Order!="OrderCreateFirstReligion" || !SuccessfulOrder(t) ||
            t.S("ActionId")=="" || t.S("ActionType")!=w.Kind || t.S("OrderType")!=w.Order || !UniqueKeys(p) || !UniqueKeys(arg) ||
            p.ValueKind!=JsonValueKind.Object || arg.ValueKind!=JsonValueKind.Object || p.EnumerateObject().Count()!=4 ||
            arg.EnumerateObject().Count()!=1 || p.S("orderKind")!=w.Order || p.S("expectedReligion")!="-1" ||
            p.S("expectedTier")!="0" || string.IsNullOrWhiteSpace(selected) || selected!=arg.S("tenet") ||
            w.Seat<0 || w.T<=0 || a.I("SandboxFrame")<0 || a.I("SandboxFrame")>=w.Frame || b.I("SandboxFrame")!=w.Frame ||
            a.P("SeatObservationSequence").D() is not decimal sequence || sequence<1 ||
            !(b.P("SeatObservationSequence").D()>sequence) ||
            new[]{"GameId","LoadId","BridgeVersion"}.Any(k=>string.IsNullOrWhiteSpace(a.S(k)) || a.S(k)!=b.S(k)) ||
            new[]{a,b}.Any(m=>!m.B("IsAlive") || m.I("Turn")!=w.T || m.I("EmpireIndex")!=w.Seat) ||
            new[]{w.Before,w.After}.Any(v=>!HasRows(v,"UnavailableSections") || v.List("UnavailableSections").Any()))return null;
        J past=w.Before.P("Religion"),now=w.After.P("Religion"),e=w.Before.P("Economy"),after=w.After.P("Economy");
        int id=now.I("StateReligionIndex"),threshold=past.I("FirstReligionPopulationThreshold");
        if(past.P("StateReligionIndex").D()!=-1 || !past.B("CanCreateFirstReligion") || threshold<=0 || id<0 ||
            !HasRows(past,"KnownReligions") || past.List("KnownReligions").Any(r=>r.I("ReligionIndex")==id && r.S("ReligionStatus")=="Active") ||
            past.List("Tenets").Where(x=>string.Equals(x.S("DefinitionName"),selected,StringComparison.OrdinalIgnoreCase)).ToArray() is not [var wanted] ||
            wanted.S("DefinitionName")!=selected || wanted.I("TierIndex")!=0 || !wanted.B("IsAvailable") ||
            wanted.P("OwnerReligionIndex").ValueKind!=JsonValueKind.Null || now.I("CurrentTierIndex")!=0 ||
            now.List("KnownReligions").Where(x=>x.I("ReligionIndex")==id).ToArray() is not [var religion] ||
            religion.S("ReligionStatus")!="Active" || religion.I("Tier")!=0 || religion.I("LeaderEmpireIndex")!=w.Seat ||
            !HasRows(religion,"AdoptedTenetNames"))return null;
        var choices=religion.List("AdoptedTenetNames").Select(j=>j.Value()).ToArray();
        if(!choices.Contains(selected) || choices.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=choices.Length ||
            choices.Any(string.IsNullOrWhiteSpace))return null;
        int local=now.I("FollowersCount"),world=now.I("StateReligionTotalFollowersCount");
        int city=e.I("TotalCitiesPopulation"),units=e.I("TotalArmiesPopulation");
        if(local<0 || world<local || religion.I("ViewerFollowers")!=local || religion.I("FollowersCount")!=world ||
            now.List("TenetTiers").Where(x=>x.I("TierIndex")==1).ToArray() is not [var step] ||
            step.P("CanChoose").ValueKind!=JsonValueKind.False || step.I("FollowersThreshold")<=world ||
            step.S("FailureFlags")!="NotEnoughFollowers" || now.S("NextTierFailureFlags")!=step.S("FailureFlags") ||
            city<0 || units<0 || e.P("TotalPopulationAndUnitsExact").D() is not decimal total || total<threshold ||
            total!=(long)city+units || e.P("FaithTotalExact").D() is not decimal lo || lo<0 ||
            after.P("FaithTotalExact").D() is not decimal hi || hi<0)return null;
        return new(a.I("SandboxFrame"),id,selected,city,units,total,threshold,lo,hi,local,world,step.I("FollowersThreshold"));
    }

    static bool FaithDelivery(string body,FaithRecord r,int frame)
    {
        string basic=$"SUCCESS: Adopted Religious Tenet `{r.Tenet}` (StateReligionIndex=`{r.Id}`, Tier=`0`)!";
        string detail=$" Founding check F{r.From}. Cities {r.Towns} + units {r.Units} = {Number(r.Population)}, population threshold {r.FoundingThreshold}."+
            $" Observed empire Faith {Number(r.Faith)} -> {Number(r.After)}/t."+
            $" Next tier check. F{frame} religionId={r.Id}, Tier 1. Religion-wide followers={r.Global}, threshold={r.Next}, "+
            $"followers in your empire={r.Local}, CanChoose=False. NotEnoughFollowers. Short by {r.Next-r.Global} religion-wide. The catalogue may still list tenets.";
        // A prior concise acknowledgement can be complete for the adopted
        // choice even though it gives no next-tier guidance.
        return body==basic || body==basic+detail;
    }
    void CheckFirstFaith(ActionWitness w)
    {
        var r=StateCreed(w);
        CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,"FirstFaithAndTenet","observed",r!=null?"observed":"no",
            r==null?"UnboundFaith":null);
        if(r==null)return;
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,"AdoptedFaithAndTier","exact",
            FaithDelivery(w.Body,r,w.Frame)?"exact":"no",w.Delivery);
    }
    static TargetAssessment FaithTarget(ActionWitness w,SimulationWitness a,SimulationWitness b)
    {
        if(StateCreed(w) is not {} r || !WitnessPair(a,b,w.T,w.Seat,r.From,w.Frame))return Unread("UnboundFaith");
        if(new[]{a,b}.Any(x=>x.Actual.I("FaithReadback")!=1))return Unread("MissingCurrentFaith");
        bool? State(SimulationWitness s,bool final){
            var creed=s.Actual.P("OwnCreed");
            if(creed.I("Owner")!=w.Seat || !HasRows(creed,"Selected") || creed.P("Index").D()==null)return null;
            if(!final)return creed.P("Index").D()==-1 && creed.P("Tier").ValueKind==JsonValueKind.Null &&
                !creed.List("Selected").Any();
            return creed.I("Index")==r.Id && creed.I("Tier")==0 && creed.List("Selected").Count(x=>x.Value()==r.Tenet)==1;
        }
        var old=State(a,false);var now=State(b,true);
        if(old==false || now==false)return Observed(false,"ReligiousChoice");
        if(old==null || now==null)return Unread("MissingCurrentFaith");
        if(new[]{a,b}.Any(x=>x.Actual.I("FaithMeasureReadback")!=1))return Observed(true,"FoundedFaithAndSpecificTenet");
        bool? Rate(SimulationWitness s,bool final){
            var data=s.Actual.P("FaithMeasures");
            if(data.I("Owner")!=w.Seat || data.P("Index").D()==null || NativeDecimal(data.P("Faith"),s.Scale) is not decimal faith ||
                NativeDecimal(data.P("People"),s.Scale) is not decimal people)return null;
            return data.P("Index").D()==(final?r.Id:-1) && faith==(final?r.After:r.Faith) &&
                (final?data.B("Leads") && NativeDecimal(data.P("Worldwide"),s.Scale)==r.Global : people==r.Population);
        }
        var initial=Rate(a,false);var later=Rate(b,true);
        if(initial==false || later==false)return Observed(false,"FaithMeterOrPopulation");
        if(initial==null || later==null)return Unread("MissingFaithMeter");
        return Observed(true,"FaithChoicePopulationAndFollowers");
    }
}
