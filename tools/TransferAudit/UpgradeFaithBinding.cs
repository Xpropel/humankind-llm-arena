using System.Globalization;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Supplemental evidence only. Never promote a historical whole-body match or
    // replace either the signed text or the observation with a later reading.
    sealed record UpgradeFaithNote(int Turn,int Seat,int Round,int Call,int InputFrame,int Frame,
        string Legacy,string Verification,bool OrderBound,FaithSide? NativeAfter,PopulationFirstSpan? Position);
    readonly List<(J Tool,UpgradeFaithNote Note)> upgradeFaithNotes=[];
    readonly Dictionary<J,RouteRelease?> upgradeFaithReleases=[];

    // Invoked only after the common ordered batch, receipt and optional clock checks.
    // A body may contain other signed notices, but they cannot provide the VM.
    static bool UpgradeFaithEnvelope(string body,string vm)
    {
        if(string.IsNullOrWhiteSpace(vm) || vm!=vm.Trim() || body.IndexOfAny(['\r','\u2028','\u2029','\0'])>=0)return false;
        string signed="SUCCESS: "+vm;
        return (body==signed || body.StartsWith(signed+"\n",StringComparison.Ordinal)) &&
            body.IndexOf("SUCCESS: ",1,StringComparison.Ordinal)<0 &&
            body.Split(" is now cityId=",StringSplitOptions.None).Length==2;
    }

    static string? UpgradeFaithHead(ActionWitness w,J city)
    {
        string id=w.Parameters.S("settlementGuid");
        int land=city.I("MainTerritoryIndex");
        static string Stock(decimal v)=>v.ToString("0.0###########################",CultureInfo.InvariantCulture);
        static decimal? Influence(J v){
            var e=v.P("Economy");
            return NativeDecimal(e.P("InfluenceStockRaw"),e.I("FixedPointScale")) is decimal stock &&
                stock==e.P("InfluenceStockExact").D()?stock:null;
        }
        if(land<0 || !PositiveId(id) || JoinedNumber(city.P("SettlementGuid"))!=id ||
           Influence(w.Before) is not decimal left || Influence(w.After) is not decimal right ||
           PlayerCash(w.Before) is not decimal old || PlayerCash(w.After) is not decimal now)return null;
        return FormattableString.Invariant($"Outpost {id} is now cityId={id} in territory {land}. ")+
            $"Influence {Stock(left)} -> {Stock(right)}, Money {Stock(old)} -> {Stock(now)} (all balance changes).";
    }

    // Recognize the optional population guard only at this exact insertion point.
    // No inference about population is made from the faith readings.
    static string? UpgradePopulationGap(ActionWitness w)
    {
        int prior=w.Before.P("Economy").I("TotalCitiesPopulation");
        if(prior<=0 || w.After.P("Economy").I("TotalCitiesPopulation")!=prior ||
           UpgradePopulationLedger(w) is not {} values || values.Now<=0)return null;
        return FormattableString.Invariant($" At F{w.Frame} the new city shows population {values.Now}. Your listed city populations sum to {values.Total}, but the empire field shows {prior}. Refresh before using the total.");
    }

    // A zero population is valid in the balanced branch only. The original
    // gap rule above still requires positive residents and an unchanged counter.
    static (int Was,int Now,int Prior,int Total)? UpgradePopulationLedger(ActionWitness w)
    {
        string selected=w.Parameters.S("settlementGuid");
        var x=w.Before.P("Meta");var y=w.After.P("Meta");
        int width=x.I("WorldWidth"),height=x.I("WorldHeight"),prior=w.Before.P("Economy").I("TotalCitiesPopulation");
        if(prior<=0 ||
           x.P("ObservationSequence").D() is not >0 || !(y.P("ObservationSequence").D()>x.P("ObservationSequence").D()) ||
           x.I("NumberOfMajorEmpires")<=w.Seat || y.I("NumberOfMajorEmpires")!=x.I("NumberOfMajorEmpires"))return null;
        Dictionary<string,(int Tile,int Region,int Residents)>? Read(J view,out long sum,out int persons){
            sum=0;persons=-1;
            var counts=view.At("Economy.CityCounts");var map=view.P("Map");var rows=view.List("Settlements").ToArray();
            if(!map.B("HexTilesIncluded") || !HasRows(map,"ExploredTerritories") ||
               counts.I("ViewerEmpireIndex")!=w.Seat || counts.I("Turn")!=w.T ||
               counts.I("SandboxFrame")!=view.P("Meta").I("SandboxFrame") ||
               // A whole decimal count is valid. Text, absent fields and fractional counts are not.
               counts.P("SettlementCount").ValueKind!=JsonValueKind.Number || counts.P("SettlementCount").D()!=rows.Length ||
               counts.P("CityCount").ValueKind!=JsonValueKind.Number ||
               counts.P("CityCount").D()!=rows.Count(s=>s.S("Status")=="City"))return null;
            var sites=new HashSet<int>();var regions=new HashSet<int>();
            var entries=new Dictionary<string,(int,int,int)>();
            foreach(var s in rows){
                string id=JoinedNumber(s.P("SettlementGuid")),state=s.S("Status");
                int tile=s.I("TileIndex"),land=s.I("MainTerritoryIndex"),residents=-1;
                if(id=="" || state is not ("City" or "Camp") || !sites.Add(tile) || land<0 ||
                   map.List("ExploredHexTiles").Where(c=>c.I("TileIndex")==tile).Take(2).ToArray() is not [var cell] ||
                   cell.S("VisibilityState")!="LiveVisible" || cell.I("TerritoryIndex")!=land || !ExactSite(cell,s,width,height) ||
                   !s.List("AttachedTerritoryIndices").Any(k=>k.D()==land) ||
                   map.List("ExploredTerritories").Count(u=>JoinedNumber(u.P("SettlementGuid"))==id)!=s.List("AttachedTerritoryIndices").Count())return null;
                foreach(var key in s.List("AttachedTerritoryIndices")){
                    if(key.ValueKind!=JsonValueKind.Number || !key.TryGetInt32(out int region) || region<0 ||
                       region>=(long)width*height || !regions.Add(region) ||
                       map.List("ExploredTerritories").Where(c=>c.I("TerritoryIndex")==region).Take(2).ToArray() is not [var area] ||
                       area.I("OwnerEmpireIndex")!=w.Seat || area.I("SettlementCenterTileIndex")!=tile ||
                       area.S("SettlementStatus")!=state || JoinedNumber(area.P("SettlementGuid"))!=id)return null;
                }
                if(state=="City" || id==selected){
                    if(s.At("LiveMeasures.ExactYields.Population").D() is not decimal n || n<0 || n>=int.MaxValue ||
                       n!=decimal.Truncate(n) || n*1000>=int.MaxValue || s.P("Population").D()!=n)return null;
                    residents=(int)n;
                    if(state=="City")sum+=residents;
                }
                if(id==selected)persons=residents;
                else if(!entries.TryAdd(id,(tile,land,residents)))return null;
            }
            return entries;
        }
        if(Read(w.Before,out long old,out int was) is not {} first || was<0 || old!=prior ||
           Read(w.After,out long current,out int now) is not {} last || now<0 || current>=int.MaxValue ||
           current!=old+now || first.Count!=last.Count || first.Any(p=>!last.TryGetValue(p.Key,out var other) || other!=p.Value))return null;
        return (was,now,prior,(int)current);
    }

    // For this narrow form the faith clause immediately follows the balance sentence.
    // A generic summary, the later city reading or a sibling VM is outside this slot.
    static string UpgradeFaithPosition(ActionWitness w,J city,string legacy,string label)
    {
        string vm=w.Primary.S("VerificationMessage");
        if(!UpgradeFaithEnvelope(w.Body,vm))return "UnboundEnvelope";
        if(UpgradeFaithHead(w,city) is not {} head || !vm.StartsWith(head,StringComparison.Ordinal))return "UnboundHeader";
        if(legacy!="Match")return legacy;
        if(label.Length==0 || !vm.StartsWith(head+label,StringComparison.Ordinal))return "OutsideOrderClause";
        string tail=vm[(head.Length+label.Length)..];
        string later=FormattableString.Invariant($" Later cityId={w.Parameters.S("settlementGuid")} F{w.Frame} | ");
        if(tail.StartsWith(" At F",StringComparison.Ordinal)){
            if(UpgradePopulationGap(w) is not {} gap || !tail.StartsWith(gap+later,StringComparison.Ordinal))return "OtherEnvelope";
            tail=tail[gap.Length..];
        }
        if(tail.Contains(" the new city shows population ",StringComparison.Ordinal) ||
           tail.Length!=0 && !tail.StartsWith(later,StringComparison.Ordinal) &&
           !tail.StartsWith("\n- **[ERA STAR PROGRESS]**: ",StringComparison.Ordinal))return "OtherEnvelope";
        return label.Contains(" The separate city total is ",StringComparison.Ordinal)?"ExactThreeMeters":"WithoutTotal";
    }

    // A Camp has no comparable city-only faith field. Bind the Camp's identity,
    // location and clock. Only the new City supplies the three distinct meters.
    FaithSide? UpgradeFaithNative(ActionWitness w,J camp,J city,TargetAssessment proof)
    {
        var m=w.Before.P("Meta");var n=w.After.P("Meta");string id=w.Parameters.S("settlementGuid");
        if(proof is not {State:"Match",Evidence:"CampEvolvingOrCity",Pre:{} pre,Post:{} post} ||
           !EraEntrySha(pre) || !EraEntrySha(post) || pre.Same(post) ||
           !directByView.TryGetValue(pre,out var a) || !directByView.TryGetValue(post,out var b) ||
           !WitnessPair(a,b,w.T,w.Seat,m.I("SandboxFrame"),w.Frame) || b.Frame!=n.I("SandboxFrame") ||
           proof.NativeBefore!=a.NativeSha256 || proof.NativeAfter!=b.NativeSha256 ||
           a.Snapshot.I("Process")<=0 || a.Snapshot.I("Process")!=b.Snapshot.I("Process") ||
           string.IsNullOrWhiteSpace(a.Snapshot.S("Token")) || a.Snapshot.S("Token")!=b.Snapshot.S("Token") ||
           !(Stamp(m,"CapturedAtUtc")<Stamp(b.Snapshot,"BeganUtc")) ||
           !revisions.TryGetValue((w.T,a.Frame),out var prior))return null;
        int revision=RevisionFor(prior,Stamp(m,"CapturedAtUtc"));
        var sample=a.Snapshot;
        if(revision<0 || sample.I("Revision")!=revision || !sample.Equals(prior[revision]) ||
           Stamp(sample,"BeganUtc") is not {} started || !(started<=Stamp(sample,"Utc")) ||
           sample.I("Frame")!=a.Frame || sample.I("Turn")!=w.T || sample.I("One")!=a.Scale ||
           sample.I("Tiles")!=(long)a.Width*a.Height || sample.S("Game")!=game || sample.S("Load")!=load ||
           sample.List("Seats").Where(x=>x.I("Seat")==w.Seat).Take(2).ToArray() is not [var seat] ||
           !seat.B("IsAlive") || seat.P("Simulation").ValueKind!=JsonValueKind.Object ||
           Digest(seat.P("Simulation").GetRawText())!=a.NativeSha256 || Digest(a.Actual.GetRawText())!=a.NativeSha256 ||
           Identified(seat,"OwnSites",id).S("Status")!="Camp")return null;
        var own=Identified(seat,"OwnSites",id);var old=Identified(a.Actual,"Settlements",id);
        if(own.I("TileIndex")!=camp.I("TileIndex") || !ExactSite(own,camp,a.Width,a.Height) ||
           old.S("Status")!="Camp" ||
           !ExactSite(old,camp,a.Width,a.Height))return null;
        if(FaithEndpoint(w.After,b,id,w.T,w.Seat,out _) is not {} side ||
           side.Meters is not {Field:>=0,Districts:>=0,Total:>=0,Rows:>0} meters || meters.Field==meters.Districts ||
           OwnFaithTiles(w.After,city,b,id) is not {} tiles || tiles.Count!=meters.Rows ||
           tiles.Values.Any(cell=>cell.Amount<0) || tiles.Values.Sum(cell=>cell.Amount)!=meters.Districts)return null;
        return side;
    }

    bool UpgradeFaithOrder(ActionWitness w,J tool,J order,J camp,J city,Check[] facts)
    {
        var a=w.Before.P("Meta");var b=w.After.P("Meta");
        string action=tool.S("ToolCallId"),receipt=tool.S("ReceiptId"),id=w.Args.S("outpostId");
        return w.T>0 && w.Phase==1 && w.Kind=="evolve_outpost_to_city" && w.Order=="OrderSettlementEvolveToCity" &&
            OwnSingleActionBound(w,order,tool,0,1,"upgrade_outpost") && DraftCancellationClock(tool,w.Before,w.After) &&
            SuccessfulOrder(order) && SuccessfulOrder(w.Primary) && w.Primary.I("OutcomeKind")==1 &&
            w.Primary.S("ActionType")==w.Kind && w.Primary.S("OrderType")==w.Order &&
            action==order.S("ActionId") && QueueReceiptKey(receipt) &&
            tools.Count(t=>t.S("ReceiptId").Same(receipt))==1 &&
            orders.Count(o=>o.S("ReceiptId").Same(receipt))==1 &&
            orders.Count(o=>o.I("Turn")==w.T && o.I("EmpireIndex")==w.Seat && o.S("ActionId")==action)==1 &&
            UniqueKeys(w.Args) && PositiveId(id) && w.Args.EnumerateObject().Count()==1 &&
            w.Parameters.S("settlementGuid")==id && w.Parameters.EnumerateObject().Count()==1 &&
            JoinedNumber(camp.P("SettlementGuid"))==id && JoinedNumber(city.P("SettlementGuid"))==id &&
            camp.S("Status")=="Camp" && city.S("Status")=="City" &&
            a.S("GameId")==game && a.S("LoadId")==load && b.S("GameId")==game && b.S("LoadId")==load &&
            a.S("BridgeVersion")=="0.6.20" && a.S("BridgeVersion")==b.S("BridgeVersion") &&
            JoinedNumber(a.P("EmpireGuid"))!="" && JoinedNumber(a.P("EmpireGuid"))==JoinedNumber(b.P("EmpireGuid")) &&
            w.Frame==b.I("SandboxFrame") && a.I("WorldWidth")>0 && a.I("WorldHeight")>0 && a.I("WorldWidth")==b.I("WorldWidth") && a.I("WorldHeight")==b.I("WorldHeight") &&
            (a.P("WorldWrap").ValueKind is JsonValueKind.True or JsonValueKind.False) && SameData(a.P("WorldWrap"),b.P("WorldWrap")) &&
            new[]{w.Before,w.After}.All(v=>v.P("Meta").B("IsAlive") && !v.At("Meta.WorldSeed").Known() &&
                v.At("Meta.EmpireIndex").D()==w.Seat && v.At("Meta.Turn").D()==w.T && v.At("Economy.FixedPointScale").D()==1000 &&
                HasRows(v,"UnavailableSections") && !v.List("UnavailableSections").Any()) &&
            facts.Count(z=>z.Stage=="ExecutionPair" && z.Key==w.Kind && z.Status=="Match")==1 &&
            facts.Count(z=>z.Stage=="OrderReceipt" && z.Status=="Match")==2 &&
            facts.Count(z=>z.Stage=="ActionFrames" && z.Status=="Match")==1 &&
            new[]{"Intent","Identity","Site","CityProgress"}.All(key=>
                facts.Count(z=>z.Stage=="GameEffect" && z.Key==w.Kind+"."+key && z.Status=="Match")==1);
    }

    void NoteUpgradeFaith(ActionWitness w,J tool,J order,TargetAssessment proof,Check[] facts)
    {
        string id=w.Parameters.S("settlementGuid");
        if(!PositiveId(id) || w.Before.List("Settlements").Where(s=>s.P("SettlementGuid").Value()==id).Take(2).ToArray() is not [var camp] ||
           w.After.List("Settlements").Where(s=>s.P("SettlementGuid").Value()==id).Take(2).ToArray() is not [var city] ||
           city.S("Status")!="City")return;
        string legacy=ReadUpgradeFaith(w,city,out string label);
        bool bound=UpgradeFaithOrder(w,tool,order,camp,city,facts);
        bool delivered=bound && w.Delivery==null && attemptLinks.TryGetValue(order,out var list) &&
            list is [{Slot:0,Count:1,State:"ExactToolBody"} link] &&
            link.Call==tool.I("ProviderCallSequence") && link.Digest==Digest(tool.S("ReceiptId"));
        string status=!bound?"UnboundOrder":!delivered?"NoSignedBody":UpgradeFaithPosition(w,city,legacy,label);
        var position=status=="OutsideOrderClause"?PopulationFirstClause(w,tool,order,city,label):null;
        upgradeFaithNotes.Add((tool,new(w.T,w.Seat,w.Round,tool.I("ProviderCallSequence"),
            w.Before.P("Meta").I("SandboxFrame"),w.Frame,w.Delivery??legacy,status,bound,
            bound?UpgradeFaithNative(w,camp,city,proof):null,position)));
    }

    object UpgradeFaithReport()
    {
        bool Signed(int sequence)=>transitProviders.Contains(sequence) &&
            calls.Where(c=>c.I("CallSequence")==sequence).Take(2).ToArray() is [var call] && SignPassage(call);
        return new{DiagnosticOnly=true,ScoreCredit=0,HistoricalChanges=0,
            Scope="One post-upgrade faith clause only. No verification of unrelated notices or causal attribution.",
            Rows=upgradeFaithNotes.Select(pair=>{
                var (tool,n)=pair;
                RouteRelease? receipt=n.OrderBound && n.Verification is not ("NoSignedBody" or "UnboundEnvelope") &&
                    upgradeFaithReleases.TryGetValue(tool,out var e) && e!=null &&
                    e.Call==n.Call && e.ActionSha==Digest(tool.S("ToolCallId")) && e.ReceiptSha==Digest(tool.S("ReceiptId")) &&
                    Signed(e.Call) && Signed(e.Receiver)?e:null;
                bool shown=receipt!=null && n.Verification=="ExactThreeMeters";
                return new{n.Turn,n.Seat,n.Round,n.Call,n.InputFrame,n.Frame,n.Legacy,n.OrderBound,n.Verification,
                    Receiver=receipt?.Receiver,Slot=receipt?.Slot,Tools=receipt?.Count,SignedChars=receipt?.SignedChars,
                    ClockChars=receipt?.ClockChars,FaithInBoundVM=shown,n.NativeAfter,
                    JointEvidence=shown && n.NativeAfter!=null,PopulationFirst=PopulationFirstNote(n,receipt)};
            }).ToArray()};
    }
}
