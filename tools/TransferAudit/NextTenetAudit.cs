using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    sealed record Belief(int Level,decimal Output,int Local,int Worldwide,string[] Names,int Count,int Cap);
    sealed record Promotion(int Start,int Finish,int Id,string Choice,int Required,int? Following,Belief Past,Belief Now);
    static Belief? ReadBelief(J view,int seat,int religion,int tier)
    {
        var r=view.P("Religion");
        if(religion<0 || tier<0 || r.I("StateReligionIndex")!=religion || r.I("CurrentTierIndex")!=tier ||
           !r.B("TenetsExclusive") || r.List("KnownReligions").Where(j=>j.I("ReligionIndex")==religion).ToArray() is not [var n] ||
           n.I("Tier")!=tier || n.I("LeaderEmpireIndex")!=seat || n.S("ReligionStatus")!="Active" ||
           r.I("FollowersCount")<0 || r.I("StateReligionTotalFollowersCount")<r.I("FollowersCount") ||
           n.I("ViewerFollowers")!=r.I("FollowersCount") || n.I("FollowersCount")!=r.I("StateReligionTotalFollowersCount") ||
           view.P("Economy").P("FaithTotalExact").ValueKind!=JsonValueKind.Number ||
           view.P("Economy").P("FaithTotalExact").D() is not decimal rate || rate<0)return null;
        var tenets=n.List("AdoptedTenetNames").Select(s=>s.ValueKind==JsonValueKind.String?s.Value():"").ToArray();
        if(tenets.Length!=1L+tier || tenets.Any(string.IsNullOrWhiteSpace) ||
           tenets.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=tenets.Length)return null;
        return new(tier,rate,n.I("ViewerFollowers"),n.I("FollowersCount"),tenets,r.I("StateReligionHolySiteCount"),r.I("StateReligionHolySiteCap"));
    }

    static Promotion? ChosenTier(ActionWitness w)
    {
        var p=w.Parameters;var input=w.Args;var ticket=w.Primary;string name=p.S("tenetName");
        J a=w.Before.P("Meta"),b=w.After.P("Meta"),x=w.Before.P("Religion"),y=w.After.P("Religion");
        int id=x.I("StateReligionIndex"),start=x.I("CurrentTierIndex"),level=y.I("CurrentTierIndex"),limit=x.I("MaxTenetTierIndex");
        if(w.Kind!="choose_religious_tenet" || w.Order!="OrderChooseNextTenet" || !SuccessfulOrder(ticket) ||
           string.IsNullOrWhiteSpace(ticket.S("ActionId")) || ticket.S("ActionType")!=w.Kind || ticket.S("OrderType")!=w.Order ||
           p.ValueKind!=JsonValueKind.Object || input.ValueKind!=JsonValueKind.Object || !UniqueKeys(input) || !UniqueKeys(p) ||
           p.EnumerateObject().Count()!=4 || input.EnumerateObject().Count()!=1 || name!=input.S("tenet") ||
           string.IsNullOrWhiteSpace(name) || p.S("orderKind")!=w.Order || p.S("expectedReligion")!=Number(id) ||
           p.S("expectedTier")!=Number(level) || id<0 || start<0 || start>=limit || level!=start+1 || limit!=y.I("MaxTenetTierIndex") ||
           w.T<=0 || w.Seat<0 || a.I("SandboxFrame")<0 || a.I("SandboxFrame")>=w.Frame || w.Frame!=b.I("SandboxFrame") ||
           Stamp(a,"CapturedAtUtc") is not {} time || !(Stamp(b,"CapturedAtUtc")>time) ||
           a.P("SeatObservationSequence").ValueKind!=JsonValueKind.Number || !a.P("SeatObservationSequence").TryGetInt64(out long lo) ||
           b.P("SeatObservationSequence").ValueKind!=JsonValueKind.Number || !b.P("SeatObservationSequence").TryGetInt64(out long hi) ||
           lo<1 || hi<=lo || new[]{"GameId","LoadId"}.Any(k=>string.IsNullOrWhiteSpace(a.S(k)) || a.S(k)!=b.S(k)) ||
           new[]{a,b}.Any(j=>j.I("Turn")!=w.T || j.I("EmpireIndex")!=w.Seat || !j.B("IsAlive") || j.S("BridgeVersion")!="0.6.20" ||
              j.P("WorldSeed").ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined)) ||
           new[]{w.Before,w.After}.Any(j=>!HasRows(j,"UnavailableSections") || j.List("UnavailableSections").Any()) ||
           ReadBelief(w.Before,w.Seat,id,start) is not {} past || ReadBelief(w.After,w.Seat,id,level) is not {} now ||
           !past.Names.Append(name).Order(StringComparer.Ordinal).SequenceEqual(now.Names.Order(StringComparer.Ordinal)))return null;
        J[] Options(J r)=>r.List("Tenets").Where(t=>string.Equals(t.S("DefinitionName"),name,StringComparison.OrdinalIgnoreCase)).ToArray();
        J[] Rules(J r,int n)=>r.List("TenetTiers").Where(t=>t.I("TierIndex")==n).ToArray();
        if(Options(x) is not [var old] || Options(y) is not [var choice] || Rules(x,level) is not [var prior] ||
           Rules(y,level) is not [var final] || x.S("NextTierFailureFlags")!="None" ||
           !prior.B("CanChoose") || prior.S("FailureFlags")!="None" || !old.B("IsAvailable") ||
           choice.P("IsAvailable").ValueKind!=JsonValueKind.False || old.P("OwnerReligionIndex").ValueKind!=JsonValueKind.Null ||
           choice.I("OwnerReligionIndex")!=id || old.I("RemainingTenets")<=0 || choice.I("RemainingTenets")!=old.I("RemainingTenets")-1 ||
           old.I("RemainingTenets")!=prior.I("NumberOfRemainingTenets") || choice.I("RemainingTenets")!=final.I("NumberOfRemainingTenets") ||
           new[]{old,choice}.Any(c=>c.S("DefinitionName")!=name || c.I("TierIndex")!=level))return null;
        int threshold=prior.I("FollowersThreshold");int? next=null;
        if(threshold<=0 || threshold>past.Worldwide || new[]{old,choice,final}.Any(j=>j.I("FollowersThreshold")!=threshold))return null;
        if(limit>level && y.S("NextTierFailureFlags")=="NotEnoughFollowers" && Rules(y,level+1) is [var follow] &&
           follow.P("CanChoose").ValueKind==JsonValueKind.False && follow.S("FailureFlags")=="NotEnoughFollowers" &&
           follow.I("FollowersThreshold")>Math.Max(threshold,now.Worldwide))next=follow.I("FollowersThreshold");
        return new(a.I("SandboxFrame"),w.Frame,id,name,threshold,next,past,now);
    }
    // Null means that the whole acknowledgement was the original short form.
    static bool? PromotionText(string body,Promotion r)
    {
        var x=r.Past;var y=r.Now;
        string basic=$"SUCCESS: Adopted Religious Tenet `{r.Choice}` (StateReligionIndex=`{r.Id}`, Tier=`{y.Level}`)!";
        if(body==basic)return null;
        string line=basic+$" Tier {x.Level} -> {y.Level}. Worldwide followers {x.Worldwide} at choice, threshold {r.Required}."+
            $" F{r.Finish} followers {y.Local} local, {y.Worldwide} worldwide.";
        if(x.Count>=0 && y.Count>=0 && x.Cap>=x.Count && y.Cap>=y.Count)
            line+=$" Holy sites {x.Count}/{x.Cap} -> {y.Count}/{y.Cap}.";
        if(r.Following is int n)line+=$" Tier {y.Level+1} requires {n} worldwide followers. Short by {n-y.Worldwide}.";
        return body==line;
    }
    void CheckNextFaith(ActionWitness w,J tool=default)
    {
        var reading=ChosenTier(w);
        CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,"NextTierAndSelectedTenet","observed",
            reading!=null?"observed":"no",reading==null?"UnboundTenet":null);
        if(reading==null)return;
        var full=PromotionText(w.Body,reading);
        bool framed=full==false && TenetCashNotice(w,tool,reading);
        if(framed)full=true;
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,"AdoptedFaithAndTier","exact",
            full!=false?"exact":"no",w.Delivery);
        bool noSites=framed && !TenetSites(reading);
        CheckValue("TenetDetail",w.T,w.Seat,w.Round,w.Frame,"FollowersThresholdAndSites","exact",
            full==true && !noSites?"exact":"no",w.Delivery??(noSites?"HolySitesNotReported":full==null?"ChoiceOnly":null));
    }

    static TargetAssessment NextFaithTarget(ActionWitness w,SimulationWitness a,SimulationWitness b)
    {
        if(ChosenTier(w) is not {} r || !WitnessPair(a,b,w.T,w.Seat,r.Start,r.Finish))return Unread("UnboundTenet");
        bool? Verify(SimulationWitness s,Belief expected){
            var v=s.Actual;var c=v.P("OwnCreed");var scale=s.Scale;var m=v.P("FaithMeasures");
            if(v.I("FaithReadback")!=1 || v.I("FaithMeasureReadback")!=1 || c.I("Owner")!=w.Seat || m.I("Owner")!=w.Seat ||
               !HasRows(c,"Selected") || c.List("Selected").Any(j=>j.ValueKind!=JsonValueKind.String || string.IsNullOrWhiteSpace(j.Value())) ||
               c.P("Index").ValueKind!=JsonValueKind.Number || c.P("Tier").ValueKind!=JsonValueKind.Number ||
               m.P("Index").ValueKind!=JsonValueKind.Number || m.P("Leads").ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
               NativeDecimal(m.P("Faith"),scale) is not decimal faith ||
               NativeDecimal(m.P("Worldwide"),scale) is not decimal world)return null;
            return c.I("Index")==r.Id && m.I("Index")==r.Id && c.I("Tier")==expected.Level && m.B("Leads") &&
                faith==expected.Output && world==expected.Worldwide &&
                c.List("Selected").Select(j=>j.Value()).Order(StringComparer.Ordinal).SequenceEqual(expected.Names.Order(StringComparer.Ordinal));
        }
        var first=Verify(a,r.Past);var last=Verify(b,r.Now);
        if(first==false || last==false)return Observed(false,"ChangedFaithChoiceOrMeasures");
        if(first==null || last==null)return Unread("IncompleteTenetReadback");
        return Observed(true,"OwnedCreedChoicesTierWorldwideAndFaith");
    }
}
