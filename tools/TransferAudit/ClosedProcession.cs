using System.Globalization;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // The signed packet is reconstructed locally. It is never passed to a delivery validator as received text.
    sealed record ClosedProcessionStamp(decimal Quote,int LocalFollowers,int SignedChars,int Quotes,
        string IssueEvidence="ReproducedFromTwoOwnViews",bool Delivered=false,bool NativePaymentObserved=false,
        bool EffectCauseProved=false,int FeedbackCredit=0,int TargetCredit=0);

    ProcessionObservation? ClosedProcession(ActionWitness w,J row,J tool,J pre,TargetAssessment target)
    {
        int t=w.T,e=w.Seat,r=w.Round,s=tool.I("ProviderCallSequence");
        if(live || w.Delivery!="LastBatch" || w.Body!="" || w.ExactReceiver!=0 || w.Phase!=1 || s<=0 ||
           target is not {State:"OutsideScope",Evidence:"NoDirectRule",Pre:{} p,Post:{} q,ProcessionReadback:null} ||
           !transitProviders.Contains(s) || !openings.TryGetValue((t,e),out int start) ||
           calls.Where(c=>c.I("CallSequence")==s).ToArray() is not [var src] || !SignPassage(src) ||
           src.S("PhaseKind")!="Interactive" || src.I("CallIndexWithinTurn")!=r || src.I("SubPhaseIndex")!=1 ||
           src.I("Turn")!=t || src.I("EmpireIndex")!=e || src.I("Round")!=r || !UpperDigest(src.S("RequestSha256")) ||
           calls.Any(c=>c.I("EmpireIndex")==e && c.I("Turn")==t && c.I("CallSequence")>s) ||
           !directByView.TryGetValue(p,out var a) || !directByView.TryGetValue(q,out var b) ||
           !revisions.TryGetValue((t,a.Frame),out var left) || !revisions.TryGetValue((t,b.Frame),out var right))return null;

        var own=tools.Where(x=>x.I("Turn")==t && x.I("EmpireIndex")==e).ToArray();
        var group=tools.Where(x=>x.I("ProviderCallSequence")==s).ToArray();
        var hashes=src.List("ReturnedToolDigests").Select(x=>x.Value()).ToArray();
        if(group is not [var first,var note,var gate] || !first.Equals(tool) || !OneToOne(group,hashes) ||
           !group.Select(x=>ToolDigest(x.S("ToolCallId"),x.S("ToolName"),x.S("ArgumentsJson"))).SequenceEqual(hashes) ||
           group.Any(x=>x.I("Turn")!=t || x.I("EmpireIndex")!=e || x.I("Round")!=r || !x.B("Succeeded") ||
               x.P("PendingVerification").ValueKind!=JsonValueKind.False || x.S("ErrorCode")!="" ||
               own.Count(z=>z.S("ToolCallId")==x.S("ToolCallId"))!=1) ||
           note.S("ToolName")!="save_notes" || !EditMetaOnly(note,t,e,r) || note.B("IsEndTurnGate") ||
           gate.S("ToolName")!="end_turn" || gate.P("OrderRows").Known() || gate.I("VerifiedActions")!=0 ||
           !QueueReceiptKey(first.S("ReceiptId")) || own.Count(z=>z.S("ReceiptId")==first.S("ReceiptId"))!=1 ||
           CivicPanelClock(first.P("Delivery"),"Returned") is not {} end ||
           CivicPanelClock(note.P("Delivery"),"Input")!=end || CivicPanelClock(note.P("Delivery"),"Returned")!=end ||
           CivicPanelClock(gate.P("Delivery"),"Input") is not {} release ||
           release.Frame<end.Frame || release.Observation<=end.Observation || release.Time<=end.Time ||
           Stamp(src,"TimestampUtc") is not {} prompted || Stamp(first.P("Delivery"),"InputCapturedAtUtc") is not {} input ||
           prompted>=input || Stamp(first,"TimestampUtc") is not {} acted || acted<end.Time ||
           Stamp(note,"TimestampUtc") is not {} saved || saved<acted || saved>=release.Time ||
           Stamp(gate,"TimestampUtc") is not {} closed || closed<release.Time)return null;
        var posts=orders.Where(x=>x.I("Turn")==t && x.I("EmpireIndex")==e &&
            (x.S("ActionType")=="end_turn" || x.S("OrderType")=="OrderEmpireReady")).ToArray();
        if(EndOfTurnPhases(t,e,start,calls.Where(x=>x.I("Turn")==t && x.I("EmpireIndex")==e).ToArray(),
             own,posts,false,true) is not [{Phase:1,Kind:"Interactive",ProviderCall:var seq,Round:var round}] ||
           seq!=s || round!=r)return null;
        string id=tool.S("ToolCallId");
        var index=views.Where(z=>z.I("Turn")==t && z.I("Seat")==e && z.S("ActionId")==id).ToArray();
        if(index.Length!=2 || index.Any(z=>z.S("ToolName")!="city_admin" || z.S("ActionType")!=w.Kind) ||
           !index.Contains(pre) || pre.S("Stage")!="pre_action" || pre.I("Seq")<1 || pre.I("SandboxFrame")!=a.Frame ||
           !pre.S("Sha256").Same(p) || index.Where(x=>x.S("Stage")=="post_settle").ToArray() is not [var post] ||
           post.I("Seq")!=pre.I("Seq")+1L || post.I("SandboxFrame")!=b.Frame || !post.S("Sha256").Same(q) ||
           views.Count(x=>x.I("Seq")==pre.I("Seq") || x.I("Seq")==post.I("Seq"))!=2)return null;
        var assessed=ClosedProcessionReading(w,row,tool,target,a,b,left,right);
        if(!calls.Any(c=>c.I("EmpireIndex")==e && c.I("CallSequence")>s))return assessed;
        if(assessed!=null)RememberProcessionOrigin(w,s,assessed,release,closed);
        return null; // Any later attempt still blocks the terminal effect branch.
    }

    static ProcessionObservation? ClosedProcessionReading(ActionWitness w,J row,J tool,TargetAssessment t,
        SimulationWitness a,SimulationWitness b,IReadOnlyList<J> left,IReadOnlyList<J> right)
    {
        var d=tool.P("Delivery");
        if(w.Delivery!="LastBatch" || w.ExactReceiver!=0 || w.Body!="" || w.Phase!=1 ||
           !UpperDigest(t.Pre?.ToUpperInvariant()??"") || !UpperDigest(t.Post?.ToUpperInvariant()??"") ||
           JoinedNumber(w.Before.At("Meta.EmpireGuid")) is not {Length:>0} empire ||
           JoinedNumber(w.After.At("Meta.EmpireGuid"))!=empire || a.Scale!=1000 || !UniqueKeys(w.Primary) ||
           w.Primary.I("OutcomeKind")!=1 || !UniqueKeys(w.Parameters) || !UniqueKeys(w.Before) || !UniqueKeys(w.After) ||
           tool.B("IsEndTurnGate") || !UpperDigest(d.S("BodySha256")) ||
           new[]{"OrderText","MovementAlert","PanelAlert","ReadAlert","March","Range","Route"}.Any(k=>d.P(k).Known()) ||
           w.Primary.EnumerateObject().Any(x=>x.Value.Known() && (x.Name.StartsWith("Observed",StringComparison.Ordinal) ||
               x.Name.StartsWith("Submitted",StringComparison.Ordinal) || x.Name is "PathResultStatus" or "EngagementReceipt")) ||
           ProcessionEndpoints(w,row,tool,t,a,b,left,right) is not {} pair)return null;
        var (id,name,x,y,duration,old,now)=pair;
        if(old.List("ActiveStatuses").Any() || now.List("ActiveStatuses").Count()!=1 ||
           duration is <2 or int.MaxValue || x.StabilityTarget!=y.StabilityTarget || x.Faith!=y.Faith ||
           x.Faith.Total!=x.Faith.Field || x.Faith.Districts!=x.Faith.Field || !StableTradeCities(w) ||
           ShiftCityName(name)!=name || w.Before.At("Religion.StateReligionIndex").D()!=w.After.At("Religion.StateReligionIndex").D() ||
           w.Before.At("Religion.StateReligionName").Value()!=w.After.At("Religion.StateReligionName").Value())return null;
        bool Scope(J v,J town,SimulationWitness s,ProcessionSide side)
        {
            var econ=v.P("Economy");var offer=town.P("ProcessionAction");var religion=v.P("Religion");
            int n=religion.I("StateReligionIndex"),land=town.I("MainTerritoryIndex");
            var area=v.P("Map").List("ExploredTerritories").Single(z=>z.I("TerritoryIndex")==land);
            return n>=0 && religion.List("KnownReligions").Where(z=>z.I("ReligionIndex")==n).ToArray() is [var creed] &&
               creed.S("Name")==religion.S("StateReligionName") && town.At("LiveMeasures.FollowerCount").D()==0 &&
               JoinedNumber(town.P("SettlementGuid"))==id && town.P("StabilityTarget").D()==side.StabilityTarget &&
               town.P("Population").D()==side.Population && s.Actual.I("EconomicReadback")==1 &&
               s.Snapshot.I("EconomicReadback")==1 && s.Snapshot.List("Seats").Single(z=>z.I("Seat")==w.Seat).B("IsAlive") &&
               area.B("IsOwnedByCity") && area.B("Claimed") && v.P("Map").List("ExploredHexTiles").Count(h=>
                    h.I("Column")==town.I("Column") && h.I("Row")==town.I("Row"))==1 &&
               !v.List("Settlements").Any(z=>z.P("SettlementGuid").Value()!=id &&
                    z.List("AttachedTerritoryIndices").Any(k=>k.D()==land)) &&
               PlayerCash(v)==side.Treasury && NativeDecimal(econ.P("InfluenceStockRaw"),s.Scale)==side.Influence &&
               Price39(econ,"MoneyStock",out var stock) && stock==side.Treasury &&
               Price39(econ,"InfluenceStock",out var inf) && inf==side.Influence &&
               Price39(offer,"MoneyCost",out _) && Price39(offer,"PopulationCost",out _) && Price39(offer,"InfluenceCost",out _);
        }
        if(!Scope(w.Before,old,a,x) || !Scope(w.After,now,b,y) ||
           OwnFaithTiles(w.Before,old,a,id) is not {} earlier || OwnFaithTiles(w.After,now,b,id) is not {} later ||
           earlier.Count!=later.Count || earlier.Any(p=>!later.TryGetValue(p.Key,out var value)||value!=p.Value))return null;
        string raw=w.After.P("Religion").S("StateReligionName");
        if(raw.Length is <1 or >64 || raw.Any(c=>!char.IsAsciiLetter(c) && c!=' ') ||
           ShiftCityName(raw) is not {} label)return null;
        string Cash(J v)=>v.At("Economy.MoneyStock").GetSingle().ToString("0.0##",CultureInfo.InvariantCulture);
        string key=Number(x.StabilityTarget);
        string message=$"procession executed in **{name}** (\u0060cityId={id}\u0060) at T{w.T}. GainedStatus=[\u0060Status_Settlement_Procession\u0060 ({duration}/{duration}t)], "+
            $"Money=\u0060{Cash(w.Before)} -> {Cash(w.After)}\u0060, Stability target=\u0060{key}% -> {key}%\u0060. "+
            $"[Procession: 0 State Religion Followers here (\u0060{label}\u0060) -> \u0060+0\u0060 Stability / \u0060+0\u0060 Faith]";
        if(message!=row.S("VerificationMessage") || message!=w.Primary.S("VerificationMessage") ||
           w.Before.At("Economy.MoneyNetExact").D() is not decimal m1 || w.After.At("Economy.MoneyNetExact").D() is not decimal m2 ||
           EnumeratedQueueForecast(w,y.Treasury,true,out _) is not {Length:>0} prices ||
           EconomicUpdateLines(w,["SUCCESS: "+message,"- **Updated this turn** Money="+Number(y.Treasury),prices],m1,m2,true) is not {} body ||
           body.Length!=d.I("BodyChars") || Digest(body)!=d.S("BodySha256"))return null;
        return new ProcessionObservation(id,x,y,duration,"ZeroLocalFollowersIssuedOnly",0){
            Closing=new(old.At("ProcessionAction.MoneyCostExact").GetDecimal(),0,body.Length,w.After.List("Settlements").Count())};
    }
}
