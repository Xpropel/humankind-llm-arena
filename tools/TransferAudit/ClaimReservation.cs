using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    const string WonderPrefix="Extension_ArtificialWonder_";
    sealed record Reservation(string Id,string Title,int Era,decimal Earlier,decimal Later,decimal InitialCost,decimal NextCost,
        decimal Fame,decimal Reward,decimal Cash,string[] Effects);
    static bool OwnReservations(J data,int viewer)
    {
        if(viewer<0 || !WholeObject(data,2) || data.I("Viewer")!=viewer || !HasRows(data,"Claims"))return false;
        var set=new HashSet<string>(StringComparer.Ordinal);
        foreach(var q in data.List("Claims")){
            string id=q.S("Definition");
            if(!WholeObject(q,5) || q.I("Viewer")!=viewer || q.I("Owner")!=viewer || q.I("Era")<0 ||
                q.S("Status")!="Claimed" || !id.StartsWith(WonderPrefix,StringComparison.Ordinal) ||
                !MemoryName(id) || !set.Add(id))return false;
        }
        return true;
    }
    static int WonderVersion(J row)
    {
        bool current=row.P("WonderReadback").ValueKind!=JsonValueKind.Undefined;
        if(current && (row.I("WonderReadback")!=1 || row.I("PopulationReadback")!=1 || row.I("DetailSchema")!=3))return -1;
        foreach(var seat in row.List("Seats")){
            var sim=seat.P("Simulation");
            if(!sim.Known())continue;
            var entries=sim.P("PendingWonders");int viewer=seat.I("Seat");
            if(!current){
                if(sim.P("WonderReadback").ValueKind!=JsonValueKind.Undefined || entries.ValueKind!=JsonValueKind.Undefined)return -1;
                continue;
            }
            if(viewer<0 || sim.I("Seat")!=viewer || sim.I("WonderReadback")!=1 ||
                entries.ValueKind!=JsonValueKind.Null && !OwnReservations(entries,viewer))return -1;
        }
        return current?1:0;
    }

    static Reservation? ReadReservation(ActionWitness w)
    {
        var a=w.Before;var b=w.After;var m=a.P("Meta");var n=b.P("Meta");var r=w.Primary;
        string name=w.Parameters.S("wonderName");
        if(w.Kind!="claim_wonder" || w.Order!="OrderClaimArtificialWonder" || !SuccessfulOrder(r) ||
            r.S("ActionType")!=w.Kind || r.S("OrderType")!=w.Order || r.I("OutcomeKind")!=1 || r.S("ActionId")=="" ||
            !WholeObject(w.Parameters,1) || !WholeObject(w.Args,1) || w.Args.S("wonder")!=name ||
            !name.StartsWith(WonderPrefix,StringComparison.Ordinal) || !MemoryName(name) ||
            w.T<=0 || w.Seat<0 || w.Round<1 || m.S("GameId")=="" || m.S("LoadId")=="" ||
            m.S("GameId")!=n.S("GameId") || m.S("LoadId")!=n.S("LoadId") ||
            m.I("SandboxFrame")<0 || n.I("SandboxFrame")!=w.Frame || w.Frame<=m.I("SandboxFrame") ||
            m.I("SeatObservationSequence")<=0 || m.I("SeatObservationSequence")>=n.I("SeatObservationSequence") ||
            Stamp(m,"CapturedAtUtc") is not {} begin || Stamp(n,"CapturedAtUtc") is not {} end || end<=begin)return null;
        int era=a.P("EraAndCulture").I("CurrentEraIndex");
        J ReadCard(J v,bool prior)
        {
            var meta=v.P("Meta");var all=v.P("WondersAndProjects");var cards=all.List("ArtificialWonders").ToArray();
            if(!meta.B("IsAlive") || meta.P("WorldSeed").Known() || meta.I("Turn")!=w.T || meta.I("EmpireIndex")!=w.Seat ||
                !HasRows(v,"UnavailableSections") || v.List("UnavailableSections").Any() ||
                era<0 || v.P("EraAndCulture").I("CurrentEraIndex")!=era ||
                !HasRows(all,"EmpireWideConstructions") || all.List("EmpireWideConstructions").Any(z=>
                    z.I("EmpireIndex")==w.Seat && z.B("IsAllocated") && z.S("DefinitionName")==name) ||
                cards.Any(c=>!MemoryName(c.S("DefinitionName"))) || cards.Select(c=>c.S("DefinitionName")).Distinct().Count()!=cards.Length ||
                cards.Where(c=>c.S("DefinitionName")==name).ToArray() is not [var q] ||
                !q.B("ClaimCheckKnown") || !IsReadyFlag(q,"CanClaimNow") || q.B("CanClaimNow")!=prior ||
                !IsReadyFlag(q,"IsClaimedByViewer") || q.B("IsClaimedByViewer")==prior ||
                q.S("Status")!=(prior?"Unclaimed":"Claimed") || q.P("EraAtWhichItWasClaimed").D()!=(prior?-1:era) ||
                new[]{"IsBuilt","IsInConstruction"}.Any(k=>q.P(k).ValueKind is not (JsonValueKind.False or JsonValueKind.Undefined)) ||
                new[]{"BuiltTileIndex","Column","Row"}.Any(k=>q.P(k).D()!=-1) ||
                new[]{"ClaimedByEmpireIndex","ClaimerEmpireIndex","CurrentEmpireIndex"}.Any(k=>
                    prior?q.P(k).ValueKind!=JsonValueKind.Null:q.I(k)!=w.Seat) ||
                (prior?q.S("ClaimFailureFlags")!="None":!q.S("ClaimFailureFlags").Split('|').Contains("ArtificialWonderAlreadyClaimed")) ||
                cards.Count(c=>c.B("CanClaimNow"))!=all.I("ClaimableWondersTotalCount"))return default;
            return q;
        }
        var before=ReadCard(a,true);var after=ReadCard(b,false);string title=after.S("LocalizedName");
        decimal? Amount(J v){
            var e=v.P("Economy");
            var n=NativeDecimal(e.P("InfluenceStockRaw"),e.I("FixedPointScale"));
            return n==e.P("InfluenceStockExact").D()?n:null;
        }
        decimal? Price(J v){
            var panel=v.P("WondersAndProjects");var rate=panel.P("ClaimInfluenceExact").D();
            return rate==panel.P("WonderClaimInfluenceThreshold").D()?rate:null;
        }
        if(!before.Known() || !after.Known() || title=="" || title.IndexOfAny(['\n','\r',(char)96])>=0 ||
            before.S("LocalizedName")!=title || !MemoryName(after.S("ParticipationDefinitionName")) ||
            after.S("ParticipationDefinitionName")!=before.S("ParticipationDefinitionName") ||
            after.P("FameReward").D() is not decimal reward || reward<=0 || before.P("FameReward").D()!=reward ||
            m.P("OwnFameExact").D() is not decimal fame || n.P("OwnFameExact").D()!=fame ||
            PlayerCash(a) is not decimal cash || PlayerCash(b)!=cash ||
            Amount(a) is not decimal initial || Amount(b) is not decimal remaining || remaining<0 ||
            Price(a) is not decimal cost || cost<=0 || Price(b) is not decimal next || next<=0 ||
            initial-remaining!=cost || !HasRows(after,"EffectLines"))return null;
        var effects=after.List("EffectLines").Select(x=>x.ValueKind==JsonValueKind.String?x.GetString()!:"").ToArray();
        if(effects.Length is 0 or >256 || effects.Any(t=>string.IsNullOrWhiteSpace(t) || t.IndexOfAny(['\n','\r',(char)96])>=0))return null;
        return new(name,title,era,initial,remaining,cost,next,fame,reward,cash,effects);
    }
    // Card-side equivalent of OfficialEnglishLocalization.CleanRedundantStatEchoes.
    // Keep the exact stat, beneficiary and every number as rendered by the host.
    static readonly System.Text.RegularExpressions.Regex ReservationStatEcho=new(
        @"\bFortification\s+(District\s+Fortification)\b" +
        @"|\bMovement\s+Speed\s+(Naval\s+Movement\s+Speed)\b" +
        @"|\bWorkplace\s+slot\s+((?:Farmers|Workers|Traders|Researchers)\s+Slots?)\b" +
        @"|\bCombat\s+Strength\s+((?:Naval|Land|Anti-Air)\s+Combat\s+Strength)\b",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    // Match only documented redundant district labels in the raw card.
    // Do not normalize the delivered reply. Numbers, yield, scope and order
    // must agree character for character.
    static string ReservationEffect(string effect)
    {
        foreach(var (prefix,label) in new[]{("Food","Farmers"),("Industry","Makers"),("Science","Research"),
            ("Money","Market"),("Stability","Commons")})
            effect=System.Text.RegularExpressions.Regex.Replace(effect,
                @"\b"+prefix+" ("+label+@" Quarters?)\b","$1",System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        return ReservationStatEcho.Replace(effect,m=>m.Groups.Cast<System.Text.RegularExpressions.Group>().Skip(1).First(g=>g.Success).Value);
    }

    // The static first-owner amount can stay fixed while the viewer's
    // native quote changes. Only the returned card supplies the quote.
    static string? ReservationFame(ActionWitness w,Reservation r)
    {
        J Card(J v)=>v.P("WondersAndProjects").List("ArtificialWonders").Where(x=>x.S("DefinitionName")==r.Id)
            .Take(2).ToArray() is [var item]?item:default;
        var before=Card(w.Before);var after=Card(w.After);
        if(!before.Known() || !after.Known() || new[]{before,after}.Any(q=>
            q.S("FameSource")!="FirstOwnerAddFame" || q.I("FirstOwnerFameBaseAmount") is <=0 or int.MaxValue ||
            q.I("FirstOwnerFameBaseAmount")!=r.Reward || q.P("FameOnFirstCompletion").D()!=r.Reward ||
            q.P("FameReward").D()!=r.Reward || q.P("IsBuilt").ValueKind!=JsonValueKind.False ||
            q.P("IsInConstruction").ValueKind!=JsonValueKind.False) ||
            !after.B("IsClaimedByViewer") || after.S("Status")!="Claimed" || after.I("CurrentEmpireIndex")!=w.Seat ||
            after.I("ClaimerEmpireIndex")!=w.Seat || after.I("ClaimedByEmpireIndex")!=w.Seat)return null;
        string label=$"Claim only. Base first-owner Fame=`{Number(r.Reward)}`";
        var price=after.P("ViewerFameAtCurrentBonusExact");
        if(price.ValueKind==JsonValueKind.Null)return label;
        return price.D() is decimal amount && amount>=0
            ?label+$", your current-bonus estimate=`{Number(amount)}` (may change before completion)":null;
    }

    static bool ClaimDetails(ActionWitness w,Reservation r)
    {
        var rows=w.Body.Replace("\r\n","\n").Split('\n');
        string before=r.Earlier.ToString("0.0##",System.Globalization.CultureInfo.InvariantCulture);
        string after=r.Later.ToString("0.0##",System.Globalization.CultureInfo.InvariantCulture);
        const string current="Claim only. Base first-owner Fame=";
        bool preview=w.Body.Contains(current,StringComparison.Ordinal) ||
            w.Primary.S("VerificationMessage").Contains(current,StringComparison.Ordinal);
        string? fame=preview?ReservationFame(w,r):$"**`+{Number(r.Reward)}` Fame** on completion";
        if(fame==null)return false;
        string actual=$"SUCCESS: Claimed Cultural Wonder **{r.Title} (`{r.Id}`)** ({fame} "+
            $"| Net Influence change=`-{Number(r.InitialCost)}` (`{before} -> {after}`), NextWonderClaimThreshold=`{Number(r.NextCost)}` Inf "+
            $"| Effects: {string.Join(", ",r.Effects.Select(ReservationEffect))})!";
        string guide=$" Inspect valid hexes via `map_city(cityId, previewItem=\"{r.Id}\")` "+
            $"and place it via `city_queue(cityId, op=\"start_shared\", item=\"{r.Id}\", x, y)`. "+
            "Refresh the project and city queue before joining via `shared` with the exact ParticipationDefinitionName.";
        bool revised=preview && w.Primary.S("VerificationMessage").StartsWith(actual[9..]+" No site confirmed. ",StringComparison.Ordinal);
        if(revised){
            var m=w.After.P("Meta");
            if(!Version.TryParse(m.S("BridgeVersion"),out var version) || version<new Version(0,6,20) ||
               m.S("BridgeVersion")!=w.Before.P("Meta").S("BridgeVersion") ||
               w.After.P("WondersAndProjects").List("ArtificialWonders").Where(c=>c.S("DefinitionName")==r.Id)
                   .Take(2).ToArray() is not [var card])return false;
            guide=$" No site confirmed. Check `map_city(cityId, previewItem=\"{r.Id}\")`.";
            if(card.B("PlacementCheckKnown") && card.B("CanPlaceNow") &&
               (!card.B("ValidPlacementSitesKnown") || card.I("ValidPlacementSiteCount")>0))
                guide+=$" Only for a confirmed site use `city_queue(cityId, op=\"start_shared\", item=\"{r.Id}\", x, y)`. "+
                    "Recheck the project and city queue before joining via `shared` with the exact ParticipationDefinitionName.";
            else guide+=" Recheck placement eligibility before any construction order.";
        }
        actual+=guide;
        if(preview && (w.Delivery!=null || w.Primary.S("VerificationMessage")!=actual[9..] ||
           w.Body.Contains("Fame** on completion",StringComparison.Ordinal)) ||
           w.Body.Split("Base first-owner Fame=").Length!=(preview?2:1) ||
           w.Body.Split("your current-bonus estimate=").Length!=fame.Split("your current-bonus estimate=").Length)return false;
        int at=Array.IndexOf(rows,actual);
        if(at<0 || new[]{"Claimed Cultural Wonder ","NextWonderClaimThreshold=","Net Influence change=",
            preview?current:"Fame** on completion",revised?"No site confirmed. Check ":"Inspect valid hexes via "}
            .Any(key=>w.Body.Split(key).Length!=2))return false;
        if(w.Body.Split("op=\"start_shared\"").Length!=actual.Split("op=\"start_shared\"").Length)return false;
        var updates=rows.Where(x=>x.StartsWith("- **Updated this turn** ",StringComparison.Ordinal)).ToArray();
        if(updates is not [var refresh] || Array.IndexOf(rows,refresh)<=at)return false;
        var items=refresh.Split([' ', ','],StringSplitOptions.RemoveEmptyEntries).Where(x=>x.StartsWith("Influence=",StringComparison.Ordinal)).ToArray();
        return items.Length==1 && items[0]=="Influence="+Number(r.Later);
    }
    // Separate the exact primary claim from attached observations. An unsupported
    // notice cannot verify the stage, payment or a second action. A valid claim
    // remains independently verifiable even when its full envelope is unknown.
    static string ClaimEnvelope(ActionWitness w,Reservation claim)
    {
        if(!ClaimDetails(w,claim))return "Mismatch";
        string message=w.Primary.S("VerificationMessage");
        // Both generations issue a single-line claim. The older message
        // also needs its own primary and a separate, exact wallet update.
        if(string.IsNullOrWhiteSpace(message) || message.IndexOfAny(['\r','\n'])>=0)
            return "UnboundClaimNotices";
        string body=ActionBody(w.Body,w.Before,w.After,w.Seat);
        if(w.Body.Split("SUCCESS: ",StringSplitOptions.None).Length!=2)return "Mismatch";
        string required="SUCCESS: "+message+"\n- **Updated this turn** Influence="+Number(claim.Later);
        return body==required?"Match":"UnboundClaimNotices";
    }

    void CheckReservation(ActionWitness w)
    {
        var claim=ReadReservation(w);
        CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,w.Kind+".OwnUnplacedWonder","bound",claim!=null?"bound":"different");
        if(claim==null)return;
        string status=w.Delivery??ClaimEnvelope(w,claim);
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,w.Kind+".DefinitionNetNextThresholdAndFutureFame",
            "bound",status=="Match"?"bound":"different",status);
    }
    static TargetAssessment ReservationTarget(ActionWitness w,SimulationWitness a,SimulationWitness b,Check[] checks)
    {
        if(checks.Count(x=>x.Stage=="GameEffect" && x.Status=="Match" && x.Turn==w.T && x.Seat==w.Seat &&
            x.Round==w.Round && x.Frame==w.Frame && x.Key==w.Kind+".OwnUnplacedWonder")!=1 ||
            ReadReservation(w) is not {} claim ||
            !WitnessPair(a,b,w.T,w.Seat,w.Before.P("Meta").I("SandboxFrame"),w.Frame))return Unread("UnboundWonder");
        bool Account(SimulationWitness s,J v,decimal balance){
            var source=s.Snapshot;var sim=s.Actual;var m=v.P("Meta");
            return s.Scale==v.P("Economy").I("FixedPointScale") && source.I("Turn")==w.T && source.I("Frame")==s.Frame &&
                source.S("Game")==m.S("GameId") && source.S("Load")==m.S("LoadId") && source.I("One")==s.Scale &&
                Stamp(source,"Utc") is {} recorded && Stamp(m,"CapturedAtUtc") is {} seen && recorded<=seen &&
                source.List("Seats").Where(e=>e.I("Seat")==w.Seat).Take(2).ToArray() is [var slot] &&
                slot.P("Simulation").Known() && slot.P("Simulation").GetRawText()==sim.GetRawText() &&
                NativeDecimal(slot.P("Fame"),s.Scale)==claim.Fame && NativeDecimal(slot.P("InfluenceStock"),s.Scale)==balance &&
                NativeDecimal(sim.At("Balances.Influence"),s.Scale)==balance &&
                NativeDecimal(sim.At("Balances.Money"),s.Scale)==claim.Cash;
        }
        if(!Account(a,w.Before,claim.Earlier) || !Account(b,w.After,claim.Later))return Observed(false,"ClaimAccountDifference");
        if(WonderVersion(a.Snapshot)!=1 || WonderVersion(b.Snapshot)!=1)
            return new("ContextOnly","BalancesAndFameOnlyNoWonderChannel");
        var first=a.Actual.P("PendingWonders");var last=b.Actual.P("PendingWonders");
        if(!OwnReservations(first,w.Seat) || !OwnReservations(last,w.Seat))return Unread("NoPendingWonderList");
        string[] All(J rows)=>rows.List("Claims").Where(c=>c.S("Definition")!=claim.Id)
            .Select(c=>c.S("Definition")+"/"+c.I("Era")).Order(StringComparer.Ordinal).ToArray();
        return Observed(!first.List("Claims").Any(c=>c.S("Definition")==claim.Id) &&
            last.List("Claims").Count(c=>c.S("Definition")==claim.Id && c.I("Era")==claim.Era)==1 &&
            All(first).SequenceEqual(All(last)),"OwnNewUnplacedWonderWithLedger");
    }
}