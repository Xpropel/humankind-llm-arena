using System.Globalization;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    const string AcceptedCivic="OrderPurchaseCulturalOsmosisEvent";
    const string AcceptedCivicEffect="Osmosis.EnactedChoiceAndCity";
    sealed record AcceptedLaw(J Offer,int Scale,int Width,int Height,decimal Quote,PressureSide From,PressureSide To);

    static AcceptedLaw? ReadAcceptedLaw(ActionWitness w){
        var p=w.Parameters;var arg=w.Args;var result=w.Primary;string key=p.S("playerEventId");
        if(w.T<1 || w.Seat<0 || w.Kind!="resolve_osmosis_event" || w.Order!=AcceptedCivic ||
            !SuccessfulOrder(result) || result.S("ActionId")=="" || result.S("ActionType")!=w.Kind ||
            result.S("OrderType")!=w.Order || result.I("OutcomeKind")!=1 || !OfferKey(key) ||
            p.ValueKind!=JsonValueKind.Object || arg.ValueKind!=JsonValueKind.Object || !UniqueKeys(p) || !UniqueKeys(arg) ||
            p.EnumerateObject().Count()!=2 || arg.EnumerateObject().Count()!=2 || arg.S("eventId")!=key ||
            p.S("decision")!="purchase" || arg.S("choice")!="purchase")return null;
        var a=w.Before.P("Meta");var b=w.After.P("Meta");
        int width=a.I("WorldWidth"),height=a.I("WorldHeight"),scale=w.Before.P("Economy").I("FixedPointScale");
        static bool Id(J k)=>k.ValueKind==JsonValueKind.Number && k.TryGetUInt64(out var n) && n>0;
        if(!Id(a.P("EmpireGuid")) || !Id(b.P("EmpireGuid")) || !IsReadyFlag(a,"WorldWrap") || !IsReadyFlag(b,"WorldWrap") ||
            a.I("SandboxFrame")<0 || b.I("SandboxFrame")!=w.Frame || a.I("SandboxFrame")>=w.Frame ||
            width<=0 || height<=0 || (long)width*height>int.MaxValue || scale<=0 || w.Seat>=a.I("NumberOfMajorEmpires") ||
            a.I("SeatObservationSequence")<=0 || a.I("SeatObservationSequence")>=b.I("SeatObservationSequence") ||
            !(Stamp(a,"CapturedAtUtc")<Stamp(b,"CapturedAtUtc")) || !Version.TryParse(a.S("BridgeVersion"),out var version) ||
            version<new Version(0,6,20) || new[]{"GameId","LoadId","BridgeVersion"}.Any(k=>string.IsNullOrWhiteSpace(a.S(k)) || a.S(k)!=b.S(k)) ||
            new[]{"WorldWidth","WorldHeight","WorldWrap","EmpireGuid","NumberOfMajorEmpires"}.Any(k=>!SameData(a.P(k),b.P(k))))return null;
        J[]? Popup(J v){
            var m=v.P("Meta");var book=v.P("CultureAndCivics");
            if(!UniqueKeys(v) || m.I("Turn")!=w.T || m.I("EmpireIndex")!=w.Seat || !m.B("IsAlive") || m.P("WorldSeed").Known() ||
                !HasRows(v,"UnavailableSections") || v.List("UnavailableSections").Any() || !book.B("OsmosisListComplete") ||
                !HasRows(book,"ActiveOsmosisEvents") || !HasRows(v,"Settlements"))return null;
            var all=book.List("ActiveOsmosisEvents").ToArray();
            var names=new HashSet<string>(StringComparer.Ordinal);
            foreach(var item in all){
                string id=item.S("PlayerEventId");int peer=item.I("InfluencerEmpireIndex");
                if(!OfferKey(id) || !names.Add(id) || item.I("Receiver")!=w.Seat || item.P("PoolAllocationIndex").Known() ||
                    !item.P("InfluencerEmpireIndex").TryNumber53(out _) || peer< -1 || peer==w.Seat ||
                    peer>=m.I("NumberOfMajorEmpires") || peer>=0 && !m.List("KnownFameStandings").Any(x=>x.I("EmpireIndex")==peer) ||
                    (item.P("PurchaseOrderValid").Known() || item.P("DiscardOrderValid").Known()) && (!item.B("IsChoice") ||
                        !Id(item.P("SettlementGuid")) || v.List("Settlements").Count(x=>
                            x.P("SettlementGuid").Value()==item.P("SettlementGuid").Value())!=1))return null;
            }
            return all;
        }
        if(Popup(w.Before) is not {} old || Popup(w.After) is not {} now || old.Length!=now.Length+1 ||
            !old.Where(x=>x.S("PlayerEventId")!=key).Select(x=>x.S("PlayerEventId")).Order(StringComparer.Ordinal)
                .SequenceEqual(now.Select(x=>x.S("PlayerEventId")).Order(StringComparer.Ordinal)) ||
            old.Where(x=>x.S("PlayerEventId")==key).ToArray() is not [var q])return null;
        string law=q.S("ItemName"),choice=q.S("CivicChoiceName"),site=q.P("SettlementGuid").Value();
        bool Related(J x)=>x.P("SettlementGuid").Value()==site && x.S("ItemName").Same(law);
        bool Child(string s)=>MemoryName(s) && s.StartsWith(law+"_Choice",StringComparison.Ordinal) &&
            s.Length>law.Length+7 && s[(law.Length+7)..].All(char.IsAsciiDigit);
        if(q.S("OsmosisType")!="CivicsShakedown" || !q.B("IsChoice") || !q.B("PurchaseOrderValid") ||
            q.S("AcceptFailureFlags") is not ("Undefined" or "None") || !Id(q.P("SettlementGuid")) || q.I("TerritoryIndex")<0 ||
            q.S("EffectsDefinition")!="OsmosisEffectsCivicsShakedown" || !Price39(q,"AcceptMoneyCost",out var quote) || quote!=0 ||
            !MemoryName(law) || !law.StartsWith("Civics_",StringComparison.Ordinal) || !Child(choice) ||
            old.Count(Related)!=1 || now.Any(Related))return null;
        var choices=new Dictionary<string,int>(StringComparer.Ordinal);
        PressureSide? Read(J v,bool after){
            var cash=v.P("Economy");var panel=v.P("Technology");var civic=v.P("CultureAndCivics");
            if(cash.I("FixedPointScale")!=scale || !Price39(cash,"MoneyStock",out var money) ||
                !Price39(cash,"InfluenceStock",out var influence) || NativeDecimal(cash.P("MoneyStockRaw"),scale)!=money ||
                NativeDecimal(cash.P("InfluenceStockRaw"),scale)!=influence || !HasRows(panel,"AllTechnologies") ||
                panel.I("CompletedCount")<0 || panel.List("AllTechnologies").Count(x=>x.S("State")=="Completed")!=panel.I("CompletedCount") ||
                civic.List("Civics").Where(x=>x.S("DefinitionName").Same(law)).Take(2).ToArray() is not [var active] ||
                active.S("DefinitionName")!=law || active.S("Status")!="Enacted" || !HasRows(active,"Choices"))return null;
            string selected=active.S("ActiveChoiceName");var options=active.List("Choices").ToArray();
            if(!Child(selected) || (selected==choice)!=after || options.Length<2 ||
                options.Any(x=>!Child(x.S("Name")) || x.I("ChoiceIndex")<0) ||
                options.Select(x=>x.I("ChoiceIndex")).Distinct().Count()!=options.Length ||
                options.Select(x=>x.S("Name")).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=options.Length ||
                options.Count(x=>x.S("Name")==selected)!=1 || options.Count(x=>x.S("Name")==choice)!=1)return null;
            if(!after)foreach(var pick in options)choices.Add(pick.S("Name"),pick.I("ChoiceIndex"));
            else if(choices.Count!=options.Length || options.Any(x=>!choices.TryGetValue(x.S("Name"),out int i) || i!=x.I("ChoiceIndex")))return null;
            if(v.List("Settlements").Where(x=>x.P("SettlementGuid").Value()==site).Take(2).ToArray() is not [var city] ||
                !Id(city.P("SettlementGuid")) || city.S("Status")!="City" || city.I("MainTerritoryIndex")!=q.I("TerritoryIndex") ||
                city.P("OwnerEmpireIndex").Known() && city.I("OwnerEmpireIndex")!=w.Seat ||
                !ExactSite(city,city,width,height))return null;
            var y=city.At("LiveMeasures.ExactYields");
            bool Stable(string k,out decimal x){
                x=y.P(k).D()??-1;
                return x is >=0 and <=100 && city.P(k).ValueKind==JsonValueKind.Number && city.P(k).TryGetSingle(out var mirror) &&
                    float.IsFinite(mirror) && (float)x==mirror;
            }
            if(!Stable("StabilityCurrent",out var current) || !Stable("StabilityTarget",out var target))return null;
            return new(v.P("Meta").I("SandboxFrame"),city.I("TileIndex"),selected,current,target,money,influence,panel.I("CompletedCount"));
        }
        if(Read(w.Before,false) is not {} first || Read(w.After,true) is not {} last ||
            first.Tile!=last.Tile || first.Cash!=last.Cash || first.Influence!=last.Influence)return null;
        return new(q,scale,width,height,quote,first,last);
    }

    static string LawAcceptanceText(AcceptedLaw x,bool extended){
        var f=x.From;var t=x.To;var q=x.Offer;
        string concise=$"Cultural osmosis `CivicsShakedown`, `{q.S("ItemName")}` `{q.S("CivicChoiceName")}` resolved via `purchase`. "+
            $"Observed changes including concurrent actions. Money {Amount39(f.Cash)} → {Amount39(t.Cash)}, "+
            $"Influence {Amount39(f.Influence)} → {Amount39(t.Influence)}, completed technologies {f.Completed} → {t.Completed}.";
        return !extended?concise:concise+
            $" Active civic choice F{f.Frame} -> F{t.Frame} | {f.Retained} -> {t.Retained}. Purchase quote {Amount39(x.Quote)} Money."+
            $" City {q.P("SettlementGuid").Value()} stability | Current {Amount39(f.Current)} -> {Amount39(t.Current)}"+
            $" | Target {Amount39(f.Target)} -> {Amount39(t.Target)}.";
    }
    static string LawAcceptanceDelivery(AcceptedLaw x,ActionWitness w,J tool){
        if(w.Delivery!=null)return w.Delivery;
        var proof=tool.P("Delivery");string issued=w.Primary.S("VerificationMessage").TrimEnd();
        if(VerifiedBody(proof,w.Body)!=w.Body || issued.Length==0 || w.Body.IndexOfAny(['\r','\u0000','\u2028','\u2029'])>=0)return "UnboundBody";
        bool legacy=issued==LawAcceptanceText(x,false);
        if(!legacy && issued!=LawAcceptanceText(x,true))return "Mismatch";
        if(proof.P("OrderText").ValueKind==JsonValueKind.Undefined){
            if(w.Body!="SUCCESS: "+issued)return "UnboundCivicEnvelope";
        }else{
            if(legacy || FramedBody(proof,w.Body,w.Kind,issued) is not {} actual || actual!="SUCCESS: "+issued)return "UnboundCivicEnvelope";
            int i=proof.At("OrderText.Leading").Known()?proof.At("OrderText.Leading").I("Chars"):0;
            string lead=w.Body[..i],end=w.Body[(i+actual.Length)..];
            if(new[]{"Cultural osmosis","Active civic choice","Purchase quote","stability | Current","resolved via",
                "completed technologies"}.Any(k=>lead.Contains(k,StringComparison.OrdinalIgnoreCase) ||
                    end.Contains(k,StringComparison.OrdinalIgnoreCase)))return "UnboundCivicEnvelope";
        }
        return legacy?"NoActiveCivicDetail":"Match";
    }

    void CheckLawAcceptance(ActionWitness w,J row,J tool,int slot,int count){
        var read=OwnSingleActionBound(w,row,tool,slot,count,"resolve_event") && DraftCancellationClock(tool,w.Before,w.After) &&
            tool.S("ToolCallId")==row.S("ActionId") ? ReadAcceptedLaw(w):null;
        CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,AcceptedCivicEffect,"verified",read==null?"":"verified",
            read==null?"UnboundCivicPurchase":null);
        if(read==null)return;
        string state=LawAcceptanceDelivery(read,w,tool);
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,AcceptedCivicEffect,"specified",state=="Match"?"specified":"",state);
    }

    // The observer publishes a visible proposal and the active law, not the purchase
    // button, quoted cash price or an isolated payment. Never infer those from a net balance.
    static TargetAssessment AcceptedLawTarget(ActionWitness w,SimulationWitness a,SimulationWitness b,Check[] rows){
        if(rows.Where(x=>x.Stage=="GameEffect").Take(2).ToArray() is not [var player] || player.Key!=AcceptedCivicEffect ||
            player.Status!="Match" || player.Turn!=w.T || player.Seat!=w.Seat || player.Round!=w.Round || player.Frame!=w.Frame ||
            ReadAcceptedLaw(w) is not {} x || !WitnessPair(a,b,w.T,w.Seat,x.From.Frame,x.To.Frame) ||
            a.Scale!=x.Scale || a.Width!=x.Width || a.Height!=x.Height ||
            !(Stamp(w.Before.P("Meta"),"CapturedAtUtc")<Stamp(b.Snapshot,"BeganUtc")))return Unread("UnboundCivicPurchase");
        string law=x.Offer.S("ItemName"),site=x.Offer.P("SettlementGuid").Value();
        bool? Endpoint(J view,SimulationWitness s,PressureSide side,bool old){
            var z=s.Actual;var q=s.Snapshot;var m=view.P("Meta");var book=z.P("OwnLaws");var cards=z.P("CivicOffers");
            if(!UniqueKeys(q) || q.I("DetailSchema")!=3 || q.S("Game")!=m.S("GameId") || q.S("Load")!=m.S("LoadId") ||
                q.I("Turn")!=w.T || q.I("Frame")!=side.Frame || q.I("One")!=s.Scale || q.I("Tiles")!=(long)s.Width*s.Height ||
                Stamp(q,"BeganUtc") is not {} start || Stamp(q,"Utc") is not {} end || start>end ||
                !(end<=Stamp(m,"CapturedAtUtc")) || !z.Known() || !UniqueKeys(z) ||
                !Digest(z.GetRawText()).Same(s.NativeSha256) || q.List("Seats").Where(r=>r.I("Seat")==w.Seat).Take(2).ToArray() is not [var seat] ||
                !seat.B("IsAlive") || !seat.P("Simulation").Known() || !Digest(seat.P("Simulation").GetRawText()).Same(s.NativeSha256) ||
                q.I("CivicOfferReadback")!=1 || z.I("CivicOfferReadback")!=1 || z.I("EconomicReadback")!=1 || z.I("LawReadback")!=1 ||
                book.I("Owner")!=w.Seat || book.List("Laws").Where(r=>r.S("Id").Same(law)).Take(2).ToArray() is not [var active] ||
                active.S("Id")!=law || !active.P("Choice").Known() || active.S("Status")=="" ||
                z.List("Settlements").Where(r=>r.P("Id").Value()==site).Take(2).ToArray() is not [var city] ||
                city.P("Id").ValueKind!=JsonValueKind.Number || !city.P("Id").TryGetUInt64(out var id) || id==0 ||
                city.P("Owner").Known() && city.I("Owner")!=w.Seat ||
                city.I("Updated")<0 || city.I("Updated")>z.I("Frame") ||
                NativeDecimal(city.At("Output.StabilityCurrent"),s.Scale) is not decimal current ||
                NativeDecimal(city.At("Output.StabilityTarget"),s.Scale) is not decimal target ||
                NativeDecimal(z.At("Balances.Money"),s.Scale) is not decimal money ||
                NativeDecimal(z.At("Balances.Influence"),s.Scale) is not decimal influence ||
                cards.I("Viewer")!=w.Seat || cards.I("Updated")<0 || cards.I("Updated")>z.I("Frame") ||
                !HasRows(cards,"VisibleChoices") || cards.List("VisibleChoices").Any(r=>r.I("Viewer")!=w.Seat ||
                    r.P("Settlement").ValueKind!=JsonValueKind.Number || !r.P("Settlement").TryGetUInt64(out var code) || code==0 ||
                    !MemoryName(r.S("Civic")) || !MemoryName(r.S("Choice")) ||
                    !r.S("Choice").StartsWith(r.S("Civic")+"_Choice",StringComparison.Ordinal)))return null;
            if(active.S("Status")!="Enacted" || active.S("Choice")!=side.Retained || city.S("Status")!="City" ||
               TileOf(city,s)!=side.Tile || current!=side.Current || target!=side.Target || money!=side.Cash || influence!=side.Influence)return false;
            var match=cards.List("VisibleChoices").Where(r=>r.P("Settlement").Value()==site && r.S("Civic").Same(law)).Take(2).ToArray();
            if(!old)return match.Length==0;
            if(match is not [var offer] || offer.S("Civic")!=law || offer.P("Settlement").ValueKind!=JsonValueKind.Number ||
                !offer.P("Settlement").TryGetUInt64(out var place) || place!=id ||
                offer.EnumerateObject().Any(k=>k.Name is not ("Viewer" or "Settlement" or "Civic" or "Choice" or "InfluenceCost" or "Boost" or "Discard")) ||
                NativeDecimal(offer.P("InfluenceCost"),s.Scale) is not decimal cost ||
                NativeDecimal(offer.P("Boost"),s.Scale) is not decimal boost ||
                !Price39(x.Offer,"DiscardInfluenceCost",out var shown) || !Price39(x.Offer,"DiscardScienceBoost",out var grant) ||
                x.Offer.S("DiscardFailureFlags")=="" || offer.S("Discard")=="")return null;
            return offer.S("Choice")==x.To.Retained && offer.S("Discard")==x.Offer.S("DiscardFailureFlags") && cost==shown && boost==grant;
        }
        var first=Endpoint(w.Before,a,x.From,true);var last=Endpoint(w.After,b,x.To,false);
        if(first==false || last==false)return Observed(false,"CivicChoiceCityOfferOrBalances");
        if(first!=true || last!=true)return Unread("IncompleteCivicChoiceEndpoints");
        return Observed(true,"VisibleCivicOfferEnactedChoiceStabilityAndBalances");
    }
}
