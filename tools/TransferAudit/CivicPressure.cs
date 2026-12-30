using J=System.Text.Json.JsonElement;
using System.Text.Json;
using static Source;

internal sealed partial class Trial
{
    static int CivicOfferSchema(J sample){
        bool known=sample.P("CivicOfferReadback").ValueKind!=JsonValueKind.Undefined;
        if(known && (sample.I("CivicOfferReadback")!=1 || OfferSchema(sample)!=1))return -1;
        foreach(var s in sample.List("Seats")){
            var k=s.P("Simulation");if(!k.Known())continue;
            if(known ? k.I("CivicOfferReadback")!=1 || k.I("LawReadback")!=1 :
                k.P("CivicOfferReadback").ValueKind!=JsonValueKind.Undefined || k.P("CivicOffers").ValueKind!=JsonValueKind.Undefined)return -1;
        }
        return known?1:0;
    }
    sealed record PressureSide(int Frame,int Tile,string Retained,decimal Current,decimal Target,decimal Cash,decimal Influence,int Completed);
    sealed record PressureData(J Offer,int Scale,int Width,int Height,decimal Modifier,decimal Charge,PressureSide From,PressureSide To);

    static bool CivicOffer(ActionWitness w)=>w.Before.P("CultureAndCivics").List("ActiveOsmosisEvents")
        .Any(q=>q.S("PlayerEventId")==w.Parameters.S("playerEventId") && q.S("OsmosisType")=="CivicsShakedown");
    static PressureData? ReadPressure(ActionWitness w){
        string id=w.Parameters.S("playerEventId");
        if(w.T<=0 || w.Seat<0 || w.Kind!="resolve_osmosis_event" || w.Order!="OrderDiscardCulturalOsmosisEvent" ||
            !SuccessfulOrder(w.Primary) || w.Primary.S("ActionType")!=w.Kind || w.Primary.S("OrderType")!=w.Order ||
            !OfferKey(id) || w.Args.S("eventId")!=id || w.Args.S("choice")!="discard" || w.Parameters.S("decision")!="discard" ||
            !UniqueKeys(w.Args) || !UniqueKeys(w.Parameters) || w.Args.EnumerateObject().Count()!=2 || w.Parameters.EnumerateObject().Count()!=2)return null;
        var a=w.Before.P("Meta");var b=w.After.P("Meta");
        if(new[]{"GameId","LoadId","BridgeVersion"}.Any(k=>a.S(k)=="" || b.S(k)!=a.S(k)) ||
            a.I("SandboxFrame")<0 || a.I("SandboxFrame")>=w.Frame || b.I("SandboxFrame")!=w.Frame ||
            a.I("SeatObservationSequence")<=0 || b.I("SeatObservationSequence")<=a.I("SeatObservationSequence"))return null;
        J[]? Offers(J frame){
            var section=frame.P("CultureAndCivics");
            if(!section.B("OsmosisListComplete") || !HasRows(section,"ActiveOsmosisEvents"))return null;
            var cards=section.List("ActiveOsmosisEvents").ToArray();
            if(cards.Select(x=>x.S("PlayerEventId")).Distinct().Count()!=cards.Length ||
                cards.Any(x=>!OfferKey(x.S("PlayerEventId")) || x.I("Receiver")!=w.Seat || x.P("PoolAllocationIndex").Known()))return null;
            return cards;
        }
        var inputs=Offers(w.Before);var outputs=Offers(w.After);
        if(inputs==null || outputs==null || inputs.Length!=outputs.Length+1 ||
            !inputs.Select(x=>x.S("PlayerEventId")).Where(x=>x!=id).Order().SequenceEqual(outputs.Select(x=>x.S("PlayerEventId")).Order()))return null;
        var q=inputs.SingleOrDefault(x=>x.S("PlayerEventId")==id);
        if(!q.B("IsChoice") || q.S("OsmosisType")!="CivicsShakedown" || !q.B("DiscardOrderValid") ||
            q.S("DiscardFailureFlags")!="None" || q.S("EffectsDefinition")!="OsmosisEffectsCivicsShakedown" ||
            !MemoryName(q.S("ItemName")) || !MemoryName(q.S("CivicChoiceName")) || !Price39(q,"DiscardScienceBoost",out var boost) || boost!=0 ||
            !Price39(q,"DiscardInfluenceCost",out var charge) || q.P("CivicsPublicOrderPenaltyExact").D() is not decimal modifier ||
            modifier is < -100 or >=0 || q.P("CivicsPublicOrderPenalty").D()!=modifier ||
            !PositiveId(q.P("SettlementGuid").Value()) || q.I("TerritoryIndex")<0)return null;
        int scale=w.Before.P("Economy").I("FixedPointScale"),width=a.I("WorldWidth"),height=a.I("WorldHeight");
        if(scale<=0 || width<=0 || height<=0 || (long)width*height>int.MaxValue ||
            a.P("CapturedAtUtc").ValueKind!=JsonValueKind.String || !a.P("CapturedAtUtc").TryGetDateTimeOffset(out var early) ||
            b.P("CapturedAtUtc").ValueKind!=JsonValueKind.String || !b.P("CapturedAtUtc").TryGetDateTimeOffset(out var late) ||
            early==default || early>=late || a.S("BridgeVersion")!="0.6.20")return null;
        PressureSide? Read(J v,bool post){
            var m=v.P("Meta");var e=v.P("Economy");var tech=v.P("Technology");var law=v.P("CultureAndCivics");
            if(m.I("WorldWidth")!=width || m.I("WorldHeight")!=height || m.I("Turn")!=w.T || m.I("EmpireIndex")!=w.Seat ||
                !m.B("IsAlive") || m.P("WorldSeed").Known() || !HasRows(v,"UnavailableSections") || v.List("UnavailableSections").Any() ||
                e.I("FixedPointScale")!=scale || !Price39(e,"MoneyStock",out var cash) || !Price39(e,"InfluenceStock",out var money) ||
                NativeDecimal(e.P("MoneyStockRaw"),scale)!=cash || NativeDecimal(e.P("InfluenceStockRaw"),scale)!=money ||
                !HasRows(tech,"AllTechnologies") || tech.I("CompletedCount")<0 ||
                tech.List("AllTechnologies").Count(x=>x.S("State")=="Completed")!=tech.I("CompletedCount") ||
                tech.List("AllTechnologies").Select(x=>x.S("DefinitionName")).Distinct().Count()!=tech.List("AllTechnologies").Count() ||
                law.List("Civics").Where(x=>x.S("DefinitionName")==q.S("ItemName")).Take(2).ToArray() is not [var active] ||
                active.S("Status")!="Enacted" || !HasRows(active,"Choices") || !MemoryName(active.S("ActiveChoiceName")))return null;
            var options=active.List("Choices").ToArray();
            string retained=active.S("ActiveChoiceName");
            if(retained==q.S("CivicChoiceName") || options.Any(x=>x.I("ChoiceIndex")<0 || !MemoryName(x.S("Name"))) ||
                options.Select(x=>x.I("ChoiceIndex")).Distinct().Count()!=options.Length ||
                options.Select(x=>x.S("Name")).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=options.Length ||
                options.Count(x=>x.S("Name")==retained)!=1 || options.Count(x=>x.S("Name")==q.S("CivicChoiceName"))!=1)return null;
            if(v.List("Settlements").Where(x=>x.P("SettlementGuid").Value()==q.P("SettlementGuid").Value()).Take(2).ToArray() is not [var site] ||
                site.S("Status")!="City" || site.I("MainTerritoryIndex")!=q.I("TerritoryIndex") || site.I("TileIndex")<0 ||
                site.I("TileIndex")>=width*height || site.I("TileIndex")%width!=site.I("Column") || site.I("TileIndex")/width!=site.I("Row") ||
                !HasRows(site,"StabilityBreakdown") || site.List("StabilityBreakdown").Any(x=>x.ValueKind!=JsonValueKind.Object))return null;
            var exact=site.At("LiveMeasures.ExactYields");
            if(exact.P("StabilityCurrent").D() is not decimal current || current is <0 or >100 || site.P("StabilityCurrent").D()!=current ||
                exact.P("StabilityTarget").D() is not decimal target || target is <0 or >100 || site.P("StabilityTarget").D()!=target)return null;
            var effects=site.List("StabilityBreakdown").Where(x=>x.S("DescriptorName")=="Effect_Status_City_Defiant").ToArray();
            if(post ? effects is not [var d] || d.S("SourceType")!="Settlement" || d.S("Operation")!="Sub" ||
                d.P("GainExact").D()!=modifier || d.P("Gain").D()!=modifier || NativeDecimal(d.P("GainRaw"),scale)!=modifier : effects.Length!=0)return null;
            return new(m.I("SandboxFrame"),site.I("TileIndex"),retained,current,target,cash,money,tech.I("CompletedCount"));
        }
        if(Read(w.Before,false) is not {} from || Read(w.After,true) is not {} to || from.Retained!=to.Retained ||
            from.Tile!=to.Tile || from.Influence-to.Influence!=charge)return null;
        return new(q,scale,width,height,modifier,charge,from,to);
    }
    static string PressureMessage(PressureData x,bool complete){
        var a=x.From;var b=x.To;var q=x.Offer;
        string fmt(decimal z)=>Amount39(z);
        string core=$"SUCCESS: Cultural osmosis `CivicsShakedown`, `{q.S("ItemName")}` `{q.S("CivicChoiceName")}` resolved via `discard`. "+
            $"Observed changes including concurrent actions. Money {fmt(a.Cash)} → {fmt(b.Cash)}, Influence {fmt(a.Influence)} → {fmt(b.Influence)}, "+
            $"completed technologies {a.Completed} → {b.Completed}.";
        return !complete?core:core+$" Kept {a.Retained}. City {q.P("SettlementGuid").Value()} F{a.Frame} -> F{b.Frame} | "+
            $"New Defiant stability modifier {fmt(x.Modifier)} | Current {fmt(a.Current)} -> {fmt(b.Current)} | Target {fmt(a.Target)} -> {fmt(b.Target)}.";
    }
    static string PressureReport(PressureData x,string body){
        string line=body.TrimEnd('\r','\n');
        return line==PressureMessage(x,true)?"Match":line==PressureMessage(x,false)?"NoCivicDetail":"Mismatch";
    }
    void CheckPressure(ActionWitness w){
        var r=ReadPressure(w);
        CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,"Osmosis.CivicAndStability","verified",r!=null?"verified":"",
            r==null?"UnboundCivicEffect":null);
        if(r==null)return;
        var state=PressureReport(r,ActionBody(w.Body,w.Before,w.After,w.Seat));
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,"Osmosis.CivicAndStability","specific",state=="Match"?"specific":"absent",
            w.Delivery??(state=="NoCivicDetail"?state:null));
        CheckValue("OsmosisSummary",w.T,w.Seat,w.Round,w.Frame,"Osmosis.CashAndCounts","exact",state=="Mismatch"?"wrong":"exact",w.Delivery);
    }
    static TargetAssessment CivicTransition(ActionWitness w,SimulationWitness a,SimulationWitness b){
        if(ReadPressure(w) is not {} x || !WitnessPair(a,b,w.T,w.Seat,x.From.Frame,w.Frame) || a.Scale!=x.Scale ||
            a.Width!=x.Width || a.Height!=x.Height)return Unread("NoBoundCivicChange");
        var q=x.Offer;string site=q.P("SettlementGuid").Value();
        string Scope(SimulationWitness s,PressureSide side){
            var sim=s.Actual;var laws=sim.P("OwnLaws");var cash=sim.P("Balances");
            if(sim.I("LawReadback")!=1 || sim.I("EconomicReadback")!=1 || laws.I("Owner")!=s.Viewer ||
                laws.List("Laws").Where(k=>k.S("Id")==q.S("ItemName")).Take(2).ToArray() is not [var law] ||
                sim.List("Settlements").Where(k=>k.P("Id").Value()==site).Take(2).ToArray() is not [var city] ||
                city.I("Updated")<0 || city.I("Updated")>sim.I("Frame") || !city.P("Output").Known() ||
                NativeDecimal(city.At("Output.StabilityCurrent"),s.Scale) is not decimal current ||
                NativeDecimal(city.At("Output.StabilityTarget"),s.Scale) is not decimal target ||
                NativeDecimal(cash.P("Money"),s.Scale) is not decimal balance ||
                NativeDecimal(cash.P("Influence"),s.Scale) is not decimal influence)return "Unavailable";
            return law.S("Choice")==side.Retained && law.S("Status")=="Enacted" && city.S("Status")=="City" &&
                city.I("Column")==side.Tile%x.Width && city.I("Row")==side.Tile/x.Width && current==side.Current &&
                target==side.Target && balance==side.Cash && influence==side.Influence?"Match":"Mismatch";
        }
        var prior=Scope(a,x.From);var final=Scope(b,x.To);
        if(prior=="Mismatch" || final=="Mismatch")return Observed(false,"CivicLawStabilityOrWallet");
        if(prior!="Match" || final!="Match")return Unread("MissingCivicLawOrCity");
        if(a.Actual.I("CivicOfferReadback")!=1 || b.Actual.I("CivicOfferReadback")!=1)
            return new("ContextOnly","CivicLawStabilityBalancesWithoutOffer");
        J[]? Active(SimulationWitness s){
            var state=s.Actual.P("CivicOffers");
            if(state.I("Viewer")!=w.Seat || state.I("Updated")<0 || state.I("Updated")>s.Actual.I("Frame") ||
                !HasRows(state,"VisibleChoices") || state.List("VisibleChoices").Any(k=>k.I("Viewer")!=w.Seat))return null;
            return state.List("VisibleChoices").Where(k=>k.P("Settlement").Value()==site &&
                k.S("Civic")==q.S("ItemName")).Take(2).ToArray();
        }
        if(Active(a) is not [var proposal] || Active(b) is not {} after)return Unread("NoUniqueCivicOffer");
        return Observed(proposal.S("Choice")==q.S("CivicChoiceName") && proposal.S("Discard")=="None" &&
            NativeDecimal(proposal.P("InfluenceCost"),a.Scale)==x.Charge &&
            NativeDecimal(proposal.P("Boost"),a.Scale)==0 &&
            NativeDecimal(a.Actual.At("CivicOffers.DisplayModifier"),a.Scale)==x.Modifier &&
            after.Length==0,"VisibleCivicChoiceLawWalletAndStability");
    }
}