using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    sealed record CreedState(int Id,string Name,int Tier,bool Leads,int Local,int Total,decimal Faith,string[] Tenets);
    sealed record Adoption(int First,int Last,CreedState Previous,CreedState Current,bool KnownCounts);
    static CreedState? StateCreed(J view,int seat)
    {
        J r=view.P("Religion");int id=r.I("StateReligionIndex"),tier=r.I("CurrentTierIndex");
        string name=r.S("StateReligionName");
        if(!UniqueKeys(r) || id<0 || tier<0 || string.IsNullOrWhiteSpace(name) || name.Any(char.IsControl) || name.Contains('`') ||
           !HasRows(r,"KnownReligions") || r.List("KnownReligions").Where(k=>k.I("ReligionIndex")==id).ToArray() is not [var row] ||
           row.S("Name")!=name || row.I("Tier")!=tier || row.S("ReligionStatus")!="Active" ||
           row.I("LeaderEmpireIndex")<0 || !row.B("ConversionKnown") || row.P("CanConvertTo").ValueKind!=JsonValueKind.False ||
           row.S("ConvertFailureFlags")!="AlreadyStateReligion" ||
           r.I("FollowersCount")<0 || r.I("StateReligionTotalFollowersCount")<r.I("FollowersCount") ||
           row.I("ViewerFollowers")!=r.I("FollowersCount") || row.I("FollowersCount")!=r.I("StateReligionTotalFollowersCount") ||
           !HasRows(row,"AdoptedTenetNames") || view.P("Economy").P("FaithTotalExact").ValueKind!=JsonValueKind.Number ||
           view.P("Economy").P("FaithTotalExact").D() is not decimal faith || faith<0)return null;
        var list=row.List("AdoptedTenetNames").Select(x=>x.ValueKind==JsonValueKind.String?x.Value():"").ToArray();
        if(list.Length!=tier+1L || list.Any(string.IsNullOrWhiteSpace) ||
           list.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=list.Length)return null;
        return new(id,name,tier,row.I("LeaderEmpireIndex")==seat,row.I("ViewerFollowers"),row.I("FollowersCount"),faith,list);
    }

    static Adoption? AdoptedState(ActionWitness w)
    {
        var ticket=w.Primary;var p=w.Parameters;var arg=w.Args;int id=arg.I("religionId");
        var a=w.Before.P("Meta");var b=w.After.P("Meta");
        if(w.Kind!="change_state_religion" || w.Order!="OrderChangeReligion" || !SuccessfulOrder(ticket) ||
           string.IsNullOrWhiteSpace(ticket.S("ActionId")) || ticket.S("ActionType")!=w.Kind || ticket.S("OrderType")!=w.Order ||
           id<0 || p.ValueKind!=JsonValueKind.Object || arg.ValueKind!=JsonValueKind.Object || !UniqueKeys(p) || !UniqueKeys(arg) ||
           p.EnumerateObject().Count()!=1 || arg.EnumerateObject().Count()!=1 || p.S("religionIndex")!=Number(id) ||
           w.T<1 || w.Seat<0 || a.I("SandboxFrame")<0 || a.I("SandboxFrame")>=w.Frame || b.I("SandboxFrame")!=w.Frame ||
           Stamp(a,"CapturedAtUtc") is not {} start || !(Stamp(b,"CapturedAtUtc")>start) ||
           a.P("SeatObservationSequence").ValueKind!=JsonValueKind.Number || !a.P("SeatObservationSequence").TryGetInt64(out long low) ||
           b.P("SeatObservationSequence").ValueKind!=JsonValueKind.Number || !b.P("SeatObservationSequence").TryGetInt64(out long high) ||
           low<1 || high<=low || new[]{"LoadId","GameId"}.Any(k=>string.IsNullOrWhiteSpace(a.S(k)) || a.S(k)!=b.S(k)) ||
           new[]{a,b}.Any(m=>m.I("Turn")!=w.T || m.I("EmpireIndex")!=w.Seat || !m.B("IsAlive") || m.S("BridgeVersion")!="0.6.20" ||
              m.P("WorldSeed").ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined)) ||
           new[]{w.Before,w.After}.Any(j=>!HasRows(j,"UnavailableSections") || j.List("UnavailableSections").Any()) ||
           StateCreed(w.Before,w.Seat) is not {} previous || StateCreed(w.After,w.Seat) is not {} current ||
           previous.Id==id || current.Id!=id ||
           w.Before.P("Religion").List("KnownReligions").Where(x=>x.I("ReligionIndex")==id).ToArray() is not [var offered] ||
           offered.S("ReligionStatus")!="Active" || offered.S("Name")!=current.Name || !offered.B("ConversionKnown") ||
           !offered.B("CanConvertTo") || !offered.B("CanBeStateReligion") || offered.S("ConvertFailureFlags")!="None")return null;
        return new(a.I("SandboxFrame"),w.Frame,previous,current,
            current.Local==offered.I("ViewerFollowers") && current.Total==offered.I("FollowersCount"));
    }

    static bool? AdoptionReceipt(string text,Adoption r)
    {
        var z=r.Current;
        string original=$"SUCCESS: Converted State Religion to `religionId={z.Id}` (`{z.Name}`)!";
        if(text==original)return null;
        string complete=original+$" State religion {r.Previous.Id} -> {z.Id}. F{r.Last} religion {z.Id}, tier {z.Tier}, followers {z.Local} local and {z.Total} worldwide.";
        if(r.KnownCounts)complete+=" Both counts for this religion were the same before adoption.";
        return text==complete;
    }
    void CheckAdoption(ActionWitness w)
    {
        var r=AdoptedState(w);
        CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,"SelectedStateReligion","observed",
            r!=null?"observed":"no",r==null?"NoBoundConversion":null);
        if(r==null)return;
        var full=AdoptionReceipt(w.Body,r);
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,"ExactReligionIndexAndName","exact",full!=false?"exact":"no",w.Delivery);
        CheckValue("AdoptionDetail",w.T,w.Seat,w.Round,w.Frame,"BeforeAfterAndFollowerCounts","exact",
            full==true?"exact":"no",w.Delivery??(full==null?"SelectionOnly":null));
    }

    // The native worldwide count is independent. Local followers belong
    // to the player panel. People is the empire population, not that count.
    static TargetAssessment AdoptedTarget(ActionWitness w,SimulationWitness a,SimulationWitness b)
    {
        if(AdoptedState(w) is not {} r || !WitnessPair(a,b,w.T,w.Seat,r.First,r.Last))return Unread("NoBoundConversion");
        bool? Verify(SimulationWitness s,CreedState state){
            var x=s.Actual;var c=x.P("OwnCreed");var m=x.P("FaithMeasures");
            if(x.I("FaithReadback")!=1 || x.I("FaithMeasureReadback")!=1 || c.I("Owner")!=w.Seat || m.I("Owner")!=w.Seat ||
               !UniqueKeys(c) || !UniqueKeys(m) || c.I("Index")<0 || c.I("Tier")<0 || m.I("Index")<0 ||
               m.P("Leads").ValueKind is not (JsonValueKind.False or JsonValueKind.True) || !HasRows(c,"Selected") ||
               c.List("Selected").Any(j=>j.ValueKind!=JsonValueKind.String || string.IsNullOrWhiteSpace(j.Value())) ||
               NativeDecimal(m.P("Faith"),s.Scale) is not decimal output ||
               NativeDecimal(m.P("Worldwide"),s.Scale) is not decimal world)return null;
            return c.I("Index")==state.Id && m.I("Index")==state.Id && c.I("Tier")==state.Tier && m.B("Leads")==state.Leads &&
                output==state.Faith && world==state.Total && c.List("Selected").Select(j=>j.Value()).Order(StringComparer.Ordinal)
                .SequenceEqual(state.Tenets.Order(StringComparer.Ordinal));
        }
        bool? old=Verify(a,r.Previous),now=Verify(b,r.Current);
        if(old==false || now==false)return Observed(false,"StateCreedOrMeasuresDisagree");
        if(old==null || now==null)return Unread("IncompleteConversionReadback");
        return Observed(true,"StateCreedTierTenetsLeadershipWorldwideAndFaith");
    }
}
