using System.Globalization;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Values are the game's MinorTreaty ordinals and MinorPermission flag bits.
    // The two masks have different meanings even where numbers coincide.
    static readonly string[] MinorNames = ["OpenContact","TradingCharter","MercenaryCharter","ScienceCollaboration","ProfitSharing",
        "PrivilegedContract","CulturalExchange","Puppet","Assimilate"];
    static readonly string[] MinorPowers = ["TradeResources","RentArmy","Assimilate","NonAggression","ShareVisibility",
        "AllowInvestment","CulturalExchange","FreezeLifeCycle","TakeMajorEmpireColor"];

    static int MinorSchema(J row){
        bool present=row.P("MinorTreatyReadback").ValueKind!=JsonValueKind.Undefined;
        if(present && (row.I("MinorTreatyReadback")!=1 || CivicOfferSchema(row)!=1))return -1;
        foreach(var seat in row.List("Seats")){
            J s=seat.P("Simulation");if(!s.Known())continue;
            if(present ? s.I("MinorTreatyReadback")!=1 || s.P("MinorTreaties").ValueKind==JsonValueKind.Undefined :
                s.P("MinorTreatyReadback").ValueKind!=JsonValueKind.Undefined || s.P("MinorTreaties").ValueKind!=JsonValueKind.Undefined)return -1;
        }
        return present?1:0;
    }
    static int MinorMask(IEnumerable<string> values,string[] ids){
        int mask=0;
        foreach(string v in values){
            int i=Array.IndexOf(ids,v);
            if(i<0 || (mask & (1<<i))!=0)return -1;
            mask|=1<<i;
        }
        return mask;
    }
    static int MinorPermissionOf(string value)=>value=="None"?0:MinorMask(value.Split(", "),MinorPowers);
    sealed record MinorSide(int Frame,int Active,int Permission,decimal Money,decimal Influence,decimal Research);
    sealed record MinorChange(int Peer,int Width,int Height,int Scale,string Treaty,string Prior,decimal Cost,MinorSide Start,MinorSide End);

    static MinorChange? ReadMinorChange(ActionWitness w){
        var p=w.Parameters;var args=w.Args;var t=w.Primary;
        if(w.T<=0 || w.Seat<0 || w.Kind!="minor_treaty" || w.Order!="OrderEnactTreatyMinorEmpire" ||
            !SuccessfulOrder(t) || t.S("ActionType")!=w.Kind || t.S("OrderType")!=w.Order || string.IsNullOrWhiteSpace(t.S("ActionId")) ||
            args.ValueKind!=JsonValueKind.Object || p.ValueKind!=JsonValueKind.Object || !UniqueKeys(p) || !UniqueKeys(args) ||
            args.EnumerateObject().Count()!=3 || p.EnumerateObject().Count()!=4 || args.S("op")!="treaty")return null;
        string requested=p.S("treaty"),old=p.S("replaces");int peer=args.I("minorId");
        int pick=Array.IndexOf(MinorNames,requested),remove=Array.IndexOf(MinorNames,old);
        if(pick is <1 or >=8 || remove is <1 or >=8 || pick==remove || args.S("treaty")!=requested ||
            peer<0 || peer==w.Seat || peer.ToString(CultureInfo.InvariantCulture)!=p.S("minorEmpireIndex"))return null;
        J a=w.Before.P("Meta"),b=w.After.P("Meta");
        int width=a.I("WorldWidth"),height=a.I("WorldHeight"),scale=w.Before.P("Economy").I("FixedPointScale");
        if(width<=0 || height<=0 || (long)width*height>int.MaxValue || scale<=0 || a.I("NumberOfMajorEmpires")<=w.Seat ||
            peer<a.I("NumberOfMajorEmpires") || b.I("NumberOfMajorEmpires")!=a.I("NumberOfMajorEmpires") ||
            a.I("SandboxFrame")<0 || a.I("SandboxFrame")>=w.Frame || b.I("SandboxFrame")!=w.Frame ||
            a.I("SeatObservationSequence")<=0 || b.I("SeatObservationSequence")<=a.I("SeatObservationSequence") ||
            a.S("BridgeVersion")!="0.6.20" || new[]{"GameId","LoadId","BridgeVersion"}.Any(k=>string.IsNullOrWhiteSpace(a.S(k)) || a.S(k)!=b.S(k)) ||
            a.P("CapturedAtUtc").ValueKind!=JsonValueKind.String || !a.P("CapturedAtUtc").TryGetDateTimeOffset(out var start) ||
            b.P("CapturedAtUtc").ValueKind!=JsonValueKind.String || !b.P("CapturedAtUtc").TryGetDateTimeOffset(out var end) ||
            start==default || start>=end)return null;
        J Minor(J view){
            var d=view.P("Diplomacy");
            if(!d.List("MinorTreatyNames").Select(x=>x.Value()).SequenceEqual(MinorNames) ||
                d.List("KnownMinorFactions").Where(k=>k.I("MinorEmpireIndex")==peer).Take(2).ToArray() is not [var r] ||
                !r.B("EnactedTreatiesKnown") || !HasRows(r,"EnactedTreaties") || r.I("EnactedTreatiesCount")!=r.List("EnactedTreaties").Count() ||
                !HasRows(r,"PatronageGroups"))return default;
            var groups=r.List("PatronageGroups").ToArray();
            if(groups.Length==0 || groups.Any(x=>!HasRows(x,"Treaties") || x.I("Level")<0) ||
                groups.Select(x=>x.I("Level")).Distinct().Count()!=groups.Length ||
                MinorMask(groups.SelectMany(x=>x.List("Treaties")).Select(k=>k.Value()),MinorNames)!=511 ||
                groups.Where(g=>g.List("Treaties").Any(k=>k.Value()==requested)).ToArray() is not [var shared] ||
                !shared.List("Treaties").Any(k=>k.Value()==old) ||
                shared.List("Treaties").Count(k=>r.List("EnactedTreaties").Any(t=>t.Value()==k.Value()))!=1)return default;
            return r;
        }
        var left=Minor(w.Before);var right=Minor(w.After);
        if(!left.Known() || !right.Known() || !left.B("LiveTreatyQuotes") ||
            left.List("EnactTreatyFailures").ToArray() is not {Length:9} flags ||
            !flags.Select(k=>k.Value().Split('=')[0]).SequenceEqual(MinorNames) || flags[pick].Value()!=requested+"=None" ||
            left.List("EnactTreatyCostsExact").ToArray() is not {Length:9} exact || exact[pick].D() is not decimal quote || quote<=0 ||
            left.List("EnactTreatyCosts").ToArray() is not {Length:9} approx || approx[pick].ValueKind!=JsonValueKind.Number ||
            !approx[pick].TryGetSingle(out var price) || (float)quote!=price || p.S("treatyInfluence")!=Amount39(quote))return null;
        MinorSide? Read(J view,J row){
            var m=view.P("Meta");var e=view.P("Economy");
            if(m.I("WorldWidth")!=width || m.I("WorldHeight")!=height || m.I("Turn")!=w.T || m.I("EmpireIndex")!=w.Seat ||
                !m.B("IsAlive") || m.P("WorldSeed").Known() || !HasRows(view,"UnavailableSections") || view.List("UnavailableSections").Any() ||
                e.I("FixedPointScale")!=scale || !Price39(e,"MoneyStock",out var cash) || !Price39(e,"InfluenceStock",out var money) ||
                NativeDecimal(e.P("MoneyStockRaw"),scale)!=cash || NativeDecimal(e.P("InfluenceStockRaw"),scale)!=money ||
                !Price39(e,"ResearchNet",out var research) || !Price39(view.P("Technology"),"ResearchNet",out var same) ||
                same!=research)return null;
            int now=MinorMask(row.List("EnactedTreaties").Select(k=>k.Value()),MinorNames);
            int perm=MinorPermissionOf(row.S("CurrentPermission"));
            if(now<0 || perm<0 || (now&1)==0 || ((now&4)!=0)!=((perm&2)!=0))return null;
            return new(m.I("SandboxFrame"),now,perm,cash,money,research);
        }
        if(Read(w.Before,left) is not {} from || Read(w.After,right) is not {} to ||
            (from.Active&(1<<pick))!=0 || (from.Active&(1<<remove))==0 ||
            ((from.Active^(1<<remove))|(1<<pick))!=to.Active ||
            from.Influence-to.Influence!=quote)return null;
        return new(peer,width,height,scale,requested,old,quote,from,to);
    }

    static string MinorMessage(MinorChange x){
        return $"SUCCESS: Enacted `{x.Treaty}` with `minorId={x.Peer}`. Quoted=`{Amount39(x.Cost)}` Inf, "+
            $"Influence={Amount39(x.Start.Influence)} -> {Amount39(x.End.Influence)}. Replaced `{x.Prior}` in the same treaty group.";
    }
    static string MinorSummary(MinorChange x){
        string rate(decimal n)=>(n>0?"+":"")+Amount39(n);
        return $"\n- **Updated this turn** Influence={Amount39(x.End.Influence)}"+
            (x.Start.Research==x.End.Research?"":$"\n  - *Empire Macro Shift vs previous observation `[L2.3]`*: SciNet `{rate(x.Start.Research)}->{rate(x.End.Research)}/t`");
    }
    static string MinorReport(MinorChange x,string body){
        string message=body.Replace("\r\n","\n").TrimEnd('\n');
        var core=MinorMessage(x);
        if(message==core)return "TreatyOnly";
        return message==core+MinorSummary(x)?"Match":"Mismatch";
    }
    void CheckMinorExchange(ActionWitness w){
        var x=ReadMinorChange(w);
        CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,"Minor.TreatySwapAndCharge","confirmed",x==null?"unbound":"confirmed",
            x==null?"UnboundMinorTreaty":null);
        if(x==null)return;
        string report=MinorReport(x,ActionBody(w.Body,w.Before,w.After,w.Seat));
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,"Minor.SwapQuoteAndBalances","exact",
            report is "TreatyOnly" or "Match"?"exact":"different",w.Delivery);
        CheckValue("MinorMacro",w.T,w.Seat,w.Round,w.Frame,"ResearchNetAndInfluence","exact",report=="Match"?"exact":"missing",
            w.Delivery??(report=="TreatyOnly"?report:null));
    }

    static TargetAssessment DirectMinorExchange(ActionWitness w,SimulationWitness a,SimulationWitness b){
        if(ReadMinorChange(w) is not {} x || !WitnessPair(a,b,w.T,w.Seat,x.Start.Frame,w.Frame) || x.Scale!=a.Scale ||
            a.Width!=x.Width || a.Height!=x.Height)return Unread("NoBoundMinorSwap");
        string At(SimulationWitness s,MinorSide side){
            var sim=s.Actual;var balances=sim.P("Balances");
            if(sim.I("EconomicReadback")!=1 || NativeDecimal(balances.P("Money"),s.Scale) is not decimal cash ||
                NativeDecimal(balances.P("Influence"),s.Scale) is not decimal money ||
                NativeDecimal(balances.P("ResearchRate"),s.Scale) is not decimal science ||
                NativeDecimal(sim.At("Science.Rate"),s.Scale) is not decimal rate)return "Missing";
            if(cash!=side.Money || money!=side.Influence || side.Research!=science || rate!=science)return "Conflict";
            if(sim.P("MinorTreatyReadback").ValueKind==JsonValueKind.Undefined &&
                sim.P("MinorTreaties").ValueKind==JsonValueKind.Undefined)return "Balances";
            if(sim.I("MinorTreatyReadback")!=1 || sim.P("MinorTreaties").I("Viewer")!=w.Seat ||
                !HasRows(sim.P("MinorTreaties"),"Relations"))return "Missing";
            var peers=sim.P("MinorTreaties").List("Relations").ToArray();
            if(peers.Any(k=>k.I("Viewer")!=w.Seat || k.I("Minor")<w.Before.P("Meta").I("NumberOfMajorEmpires") ||
                k.I("ActiveMask") is <0 or >511 || k.I("PermissionMask") is <0 or >511) ||
                peers.Select(k=>k.I("Minor")).Distinct().Count()!=peers.Length ||
                peers.Where(k=>k.I("Minor")==x.Peer).ToArray() is not [var r])return "Missing";
            return r.I("ActiveMask")==side.Active && r.I("PermissionMask")==side.Permission?"Match":"Conflict";
        }
        string first=At(a,x.Start),last=At(b,x.End);
        if(first=="Conflict" || last=="Conflict")return Observed(false,"MinorTreatyWalletOrScience");
        if(first=="Balances" && last=="Balances")return new("ContextOnly","WalletAndResearchWithoutMinorTreaty");
        if(first!="Match" || last!="Match")return Unread("NoIndependentMinorPair");
        return Observed(true,"MinorTreatyPermissionWalletAndScience");
    }
}