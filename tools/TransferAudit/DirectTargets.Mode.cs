using System.Globalization;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // These values come exclusively from the two indexed player views. A
    // simulation proof is computed separately and requires both raw samples.
    sealed record ModePoint(int Frame,int Tile,int Territory,bool On,decimal RawIndustry,decimal RawScience,
        decimal RawMoney,decimal BaseIndustry,decimal BaseScience,decimal AdjustedIndustry,decimal AdjustedScience,
        decimal Research,decimal Money,int? Remaining,int? Lock,int? Cooldown,int? CooldownLeft);

    static ModePoint? ModePointAt(ActionWitness w,J view,string id,string ability)
    {
        var m=view.P("Meta");int frame=m.I("SandboxFrame"),width=m.I("WorldWidth"),height=m.I("WorldHeight");
        bool science=ability==ScientistMode;
        var era=view.P("EraAndCulture");var menu=era.P("AffinityTargets");
        if(!PositiveId(id) || w.Seat!=m.I("EmpireIndex") || w.T!=m.I("Turn") ||
            !LinkedCityMenu(menu,ability,w.Seat,w.T,frame) || era.S("AffinityOrientation")!=(science?"Scientist":"Builder") ||
            !HasRows(view,"UnavailableSections") || view.List("UnavailableSections").Any() || width<=0 || height<=0 ||
            !HasRows(view,"Settlements") || !UniquePositive(view.List("Settlements").Select(x=>x.P("SettlementGuid").Value())))return null;
        var city=view.List("Settlements").SingleOrDefault(x=>x.P("SettlementGuid").Value()==id);
        var q=menu.List("Targets").SingleOrDefault(x=>x.P("TargetId").Value()==id);
        string state=ModeBool(q.P("ToggledOn"));
        if(city.S("Status")!="City" || city.P("SettlementGuid").ValueKind!=JsonValueKind.Number || !ExactSite(city,city,width,height) ||
            city.I("MainTerritoryIndex")<0 || state=="" || ModeBool(city.P(science?"ScienceModeActive":"IndustryModeActive"))!=state ||
            ModeBool(city.P(science?"IndustryModeActive":"ScienceModeActive"))!="off" ||
            menu.List("Targets").Any(x=>x.P("TargetId").Value()!=id && x.B("ToggledOn")))return null;
        var live=city.P("LiveMeasures");var raw=live.P("ExactYields");var treasury=view.P("Economy");
        static decimal? N(J row,string key)=>row.P(key).D() is decimal n && n>int.MinValue && n<int.MaxValue?n:null;
        int? Clock(string key)=>q.I(key) is >=0 and <int.MaxValue?q.I(key):null;
        return N(raw,"Industry") is decimal ind && N(raw,"Science") is decimal sci && N(raw,"Money") is decimal money &&
            N(raw,"ProductionNetBeforeAffinityBonus") is decimal i0 && N(raw,"ScienceNetBeforeAffinityBonus") is decimal s0 &&
            N(live,"ProductionNetAfterAffinityBonusesExact") is decimal i1 && N(live,"ScienceNetAfterAffinityBonusesExact") is decimal s1 &&
            N(treasury,"ResearchNetExact") is decimal rate && N(treasury,"MoneyNetExact") is decimal net?
            new(frame,city.I("TileIndex"),city.I("MainTerritoryIndex"),state=="on",ind,sci,money,i0,s0,i1,s1,rate,net,
                Clock("ActiveTurnsRemaining"),Clock("MinActiveLockTurns"),Clock("CooldownDuration"),Clock("CooldownTurns")):null;
    }

    static bool ModeTransition(ActionWitness w,out ModePoint a,out ModePoint b)
    {
        string id=w.Parameters.S("settlementGuid"),ability=w.Parameters.S("ability");
        a=b=null!;
        if(w.Kind!="use_affinity_ability" || ability is not (BuilderMode or ScientistMode) ||
            w.Order!=(ability==BuilderMode?"OrderToggleIndustryModeAt":"OrderToggleScienceModeAt") ||
            w.Args.S("cityId")!=id || w.Args.S("ability")!=ability || w.Args.ValueKind!=JsonValueKind.Object ||
            w.Args.EnumerateObject().Count()!=2 || w.Parameters.EnumerateObject().Count()!=2 ||
            !UniqueKeys(w.Args) || !UniqueKeys(w.Parameters))return false;
        static bool Time(J item,out DateTimeOffset value){
            value=default;
            return item.ValueKind==JsonValueKind.String && item.TryGetDateTimeOffset(out value);
        }
        var x=w.Before.P("Meta");var y=w.After.P("Meta");
        if(x.S("GameId")=="" || x.S("LoadId")=="" || x.S("BridgeVersion")=="" ||
            new[]{"GameId","LoadId","BridgeVersion"}.Any(key=>x.S(key)!=y.S(key)) ||
            x.I("WorldWidth")!=y.I("WorldWidth") || x.I("WorldHeight")!=y.I("WorldHeight") ||
            x.I("SandboxFrame")>=w.Frame || y.I("SandboxFrame")!=w.Frame ||
            !Time(x.P("CapturedAtUtc"),out var first) || !Time(y.P("CapturedAtUtc"),out var last) ||
            first==default || first>=last || x.P("SeatObservationSequence").Known()!=y.P("SeatObservationSequence").Known() ||
            x.P("SeatObservationSequence").Known() && (x.P("SeatObservationSequence").D() is not >0 ||
                y.P("SeatObservationSequence").D() is not decimal seq || seq<=x.P("SeatObservationSequence").D()))return false;
        var before=ModePointAt(w,w.Before,id,ability);var after=ModePointAt(w,w.After,id,ability);
        if(before==null || after==null || before.Tile!=after.Tile || before.Territory!=after.Territory || before.On==after.On)return false;
        a=before;b=after;return true;
    }

    static bool ModeFeedback(ActionWitness w,ModePoint a,ModePoint b)
    {
        string Display(decimal value)=>value.ToString("0.###",CultureInfo.InvariantCulture);
        string Signed(decimal value)=>value.ToString("+0.############################;-0.############################;0",CultureInfo.InvariantCulture);
        string Clock(int? n)=>n?.ToString(CultureInfo.InvariantCulture)??"?";
        string Pair(decimal x,decimal y)=>Display(x)+" -> "+Display(y);
        string Ind(ModePoint c)=>Display(c.BaseIndustry)+"->"+Display(c.AdjustedIndustry);
        string Sci(ModePoint c)=>Display(c.BaseScience)+"->"+Display(c.AdjustedScience);
        string ability=w.Parameters.S("ability"),id=w.Parameters.S("settlementGuid");
        string state=b.On?$"ON | remaining {Clock(b.Remaining)}t | minimum lock left {Clock(b.Lock)}t":"OFF";
        if(b.Cooldown!=null)state+=$" | post-off cooldown {Clock(b.Cooldown)}t";
        string introduction=$"{ability} (cityId={id}) | ModeState={state} | ";
        if(a.RawIndustry!=(scienceOn(a)?0:a.AdjustedIndustry) || b.RawIndustry!=(scienceOn(b)?0:b.AdjustedIndustry) ||
            a.RawScience!=a.AdjustedScience || b.RawScience!=b.AdjustedScience)return false;
        bool scienceOn(ModePoint current)=>ability==ScientistMode && current.On;
        string readings=$"City raw/turn: Ind {Pair(a.RawIndustry,b.RawIndustry)}, Sci {Pair(a.RawScience,b.RawScience)}, Money {Pair(a.RawMoney,b.RawMoney)} | "+
            $"City affinity-adjusted: Ind {Ind(a)} then {Ind(b)}, Sci {Sci(a)} then {Sci(b)} | "+
            $"Empire net/turn: Research {Pair(a.Research,b.Research)}, Money {Pair(a.Money,b.Money)}. ";
        string revised=$"City per turn: Queue input {Pair(a.RawIndustry,b.RawIndustry)}, City Science {Pair(a.RawScience,b.RawScience)}, City Money {Pair(a.RawMoney,b.RawMoney)} | "+
            $"City modifiers by frame: Ind {Ind(a)} then {Ind(b)}, Sci {Sci(a)} then {Sci(b)} | "+
            $"Empire net/turn: Research {Pair(a.Research,b.Research)}, Money {Pair(a.Money,b.Money)}. ";
        string interval=$"Observed rates F{a.Frame} -> F{b.Frame} | city queue Industry {Signed(b.RawIndustry-a.RawIndustry)} | "+
            $"empire Research {Signed(b.Research-a.Research)}, Money {Signed(b.Money-a.Money)} per turn. These are net changes across the whole interval.";
        string suffix=!b.On && b.CooldownLeft!=null?$" | CooldownRemaining={Clock(b.CooldownLeft)}t":"";
        const string prefix=" City production for ";
        const string endNote=" Check the current queue menu for new entries.";
        if(w.Body.Contains(prefix,StringComparison.Ordinal) || w.Body.Contains(endNote,StringComparison.Ordinal)){
            if(ability!=ScientistMode || !w.Body.Contains("City per turn: Queue input ",StringComparison.Ordinal) ||
                w.Body.Split(prefix).Length!=2 || w.Body.Split(endNote).Length!=2 || w.Body.Split("City production").Length!=2)return false;
            bool MatchesFlag(J view,ModePoint point){
                var meta=view.P("Meta");var site=view.List("Settlements").SingleOrDefault(c=>c.P("SettlementGuid").Value()==id);
                return meta.B("IsAlive") && !meta.P("WorldSeed").Known() && meta.S("BridgeVersion")=="0.6.20" &&
                    meta.P("SeatObservationSequence").D()>0 && IsReadyFlag(site,"IsAbleToProduce") &&
                    site.B("IsAbleToProduce")!=point.On && site.P("MoneyModeActive").ValueKind==JsonValueKind.False &&
                    HasRows(site,"ConstructionQueue") && site.I("ObservedConstructionQueueLength")==site.List("ConstructionQueue").Count();
            }
            if(!MatchesFlag(w.Before,a) || !MatchesFlag(w.After,b))return false;
            string Flag(ModePoint point)=>point.On?"disabled":"enabled";
            suffix=$"{prefix}{id}: {Flag(a)} at F{a.Frame} -> {Flag(b)} at F{b.Frame}."+endNote+suffix;
        }
        string expected=w.Body.Contains("City per turn: Queue input ",StringComparison.Ordinal)?
            introduction+revised+interval+" Use queue input for construction and empire net for the budget."+suffix:
            introduction+readings+interval+suffix;
        foreach(string key in new[]{"ModeState=","City raw/turn:","City affinity-adjusted:","City per turn: Queue input ",
            "City modifiers by frame:","Empire net/turn:","Observed rates F",
            "city queue Industry ","empire Research ","CooldownRemaining="}){
            if(Count(w.Body,key)!=Count(expected,key))return false;
        }
        int i=w.Body.IndexOf(expected,StringComparison.Ordinal);
        if(i<0)return false;
        int end=i+expected.Length;
        return (i==0 || char.IsWhiteSpace(w.Body[i-1])) && (end==w.Body.Length || char.IsWhiteSpace(w.Body[end]));

        static int Count(string text,string token)=>text.Split(token,StringSplitOptions.None).Length-1;
    }

    void CheckMode(ActionWitness w)
    {
        bool bound=ModeTransition(w,out var a,out var b);
        CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,w.Kind+".CityMode","changed",bound?"changed":"invalid");
        bool verified=bound && w.Delivery==null && ModeFeedback(w,a,b);
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,w.Kind+".ObservedRates","exact",verified?"exact":"different",w.Delivery);
    }

    static TargetAssessment ModeTarget(ActionWitness w,SimulationWitness a,SimulationWitness b)
    {
        const string proof="OwnedCityModeAndObservedRates";
        if(!ModeTransition(w,out var first,out var last) || !WitnessPair(a,b,w.T,w.Seat,first.Frame,last.Frame))
            return Observed(false,proof);
        bool science=w.Parameters.S("ability")==ScientistMode;
        string id=w.Parameters.S("settlementGuid");
        bool? Test(SimulationWitness source,ModePoint expected)
        {
            var frame=source.Actual;
            if(frame.I("ModeReadback")!=1 || frame.I("EconomicReadback")!=1 || !HasRows(frame,"Settlements") ||
                !UniquePositive(frame.List("Settlements").Select(x=>x.P("Id").Value())))return null;
            var found=Identified(frame,"Settlements",id);
            if(found.S("Status")!="City" || found.P("Id").ValueKind!=JsonValueKind.Number || TileOf(found,source)!=expected.Tile ||
                source.Width!=w.Before.P("Meta").I("WorldWidth") || source.Height!=w.Before.P("Meta").I("WorldHeight"))return false;
            var modes=found.P("Modes");var flags=modes.P("Flags");var treasury=frame.P("Balances");
            if(!modes.Known() || ModeBool(flags.P("Industry"))=="" || ModeBool(flags.P("Science"))=="")return null;
            if(flags.B("Industry")!=(!science && expected.On) || flags.B("Science")!=(science && expected.On))return false;
            foreach(var (actual,value) in new[]{(modes.P("Industry"),expected.AdjustedIndustry),
                (modes.P("Science"),expected.AdjustedScience),(treasury.P("ResearchRate"),expected.Research),
                (treasury.P("EconomyRate"),expected.Money)}){
                if(NativeDecimal(actual,source.Scale) is not decimal n)return null;
                if(n!=value)return false;
            }
            // Independently compute queue income from this seat's flags
            // and modifier. The base field is not queue production.
            return expected.RawIndustry==(flags.B("Science")?0:expected.AdjustedIndustry) &&
                expected.RawScience==expected.AdjustedScience;
        }
        var early=Test(a,first);var late=Test(b,last);
        if(early==false || late==false)return Observed(false,proof);
        return early==true && late==true?Observed(true,proof):Unread("NoModeOrRates");
    }
}
