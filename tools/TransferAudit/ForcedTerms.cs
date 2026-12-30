using System.Globalization;
using System.Text;
using System.Security.Cryptography;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    enum WinStep { Open, Add, Send, Accept }
    sealed record WinLand(int Id,bool Included,decimal Cost,string Link,string Flags);
    sealed record WinList(J Raw,decimal Score,decimal Land,int Coins,decimal Per,decimal Gain,WinLand[] Options)
    {
        public WinLand[] Chosen=>Options.Where(x=>x.Included).ToArray();
        public decimal Quote=>Coins*Gain;
        public decimal Estimate=>Land+Coins*Per;
    }
    sealed record WinProof(WinStep Step,int Peer,int First,int War,int Starter,int Scale,int Target,
        WinList Terms,decimal Start,decimal End);
    static bool ForceCase(ActionWitness w)=>w.Kind=="configure_surrender_terms" &&
        (w.Parameters.S("op")=="force" || w.Parameters.S("op")=="accept" &&
         w.Before.P("Diplomacy").List("SurrenderPropositions").Any(p=>p.S("Status")=="Proposed" && p.B("IsForced")));

    // Only a complete, already submitted, viewer-bound offer with no demands.
    // Editing uses the established draft review. Do not compare references across seats.
    static string WinSealedReview(J p)
    {
        if(!UniqueKeys(p) || p.S("Status")!="Proposed" || !p.B("IsForced") ||
            p.I("ProposedAtTurn")<1 || p.P("EditorSlot").ValueKind!=JsonValueKind.Null ||
            p.P("ReceivesEdits").ValueKind!=JsonValueKind.Null || p.P("MustIncludeDemands").ValueKind!=JsonValueKind.Null ||
            !p.B("IncludedTermsComplete") || !HasRows(p,"DemandTerms") || p.List("DemandTerms").Any() ||
            !UpperDigest(p.S("OfferReference")) || p.P("PoolAllocationIndex").Known())return "";
        string V(string k)=>p.P(k).Value();
        static string Q(J x,string k)=>FloatTag(x.P(k))+"/"+PriceTag(x.P(k+"Exact"));
        var parts=new List<string>{V("WinnerEmpireIndex"),V("LoserEmpireIndex"),V("EmpireToFill"),
            V("OfferReference"),V("ProposedAtTurn"),V("Status"),V("IsForced"),"","","True",
            Q(p,"WinnerWarScore"),V("MoneyRetributionIncluded"),V("MoneyRetributionCount"),
            Q(p,"MoneyRetributionGainPer"),Q(p,"MoneyRetributionWarCostPer"),V("SubmissionIncluded"),
            Q(p,"SubmissionWarCost"),Q(p,"OverallDemandCost"),V("SubmissionFailureFlags"),"",
            Q(p,"IncludedDemandCost"),Q(p,"IncludedTerritoriesCost")};
        foreach(var t in p.List("TerritoryTerms").OrderBy(x=>x.I("TerritoryIndex")))
            parts.Add("T"+string.Join("/",t.P("TerritoryIndex").Value(),t.P("Included").Value(),t.S("FailureFlags"),
                t.S("Connectivity"),t.P("TargetedByDemandCount").Value(),Q(t,"WarCost")));
        return Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("|",parts))));
    }

    static decimal? WinPrice(J record,string name,bool signed=false)=>
        record.P(name+"Exact").D() is decimal n && n>int.MinValue && n<int.MaxValue && (signed||n>=0) &&
        record.P(name).D() is decimal shown && (float)n==(float)shown ? n:null;

    static WinList? WinTerms(J view,int winner,int loser,bool sent)
    {
        if(view.P("Diplomacy").List("SurrenderPropositions").Take(2).ToArray() is not [var p] ||
           !UniqueKeys(p) || p.I("WinnerEmpireIndex")!=winner || p.I("LoserEmpireIndex")!=loser ||
           p.I("EmpireToFill")!=winner || p.P("PoolAllocationIndex").Known() || !UpperDigest(p.S("OfferReference")) ||
           !p.B("IncludedTermsComplete") || !p.B("MoneyRetributionIncluded") ||
           p.P("SubmissionIncluded").ValueKind!=JsonValueKind.False ||
           !HasRows(p,"DemandTerms") || p.List("DemandTerms").Any() ||
           WinPrice(p,"OverallDemandCost")!=0 || WinPrice(p,"IncludedDemandCost")!=0 ||
           WinPrice(p,"WinnerWarScore") is not decimal score || score<=0 ||
           WinPrice(p,"IncludedTerritoriesCost") is not decimal lands ||
           WinPrice(p,"MoneyRetributionGainPer") is not decimal gain || gain<=0 ||
           WinPrice(p,"MoneyRetributionWarCostPer") is not decimal per || per<=0 ||
           p.I("MoneyRetributionCount")<1 || p.P("TotalIncludedWarCostExact").Known() ||
           p.P("RemainingWarScoreExact").Known() || !HasRows(p,"IncludedTerritoryIndices") ||
           !HasRows(p,"TerritoryTerms") || !HasRows(view.P("Map"),"ExploredTerritories"))return null;
        if(sent ? WinSealedReview(p)=="" || p.I("ProposedAtTurn")!=view.P("Meta").I("Turn") :
            p.S("EditorSlot")!="ForcedOtherToSurrenderProposition" || !p.B("MustIncludeDemands") ||
            CanceledDraftReview(p)=="" || view.P("Meta").I("EmpireIndex")!=winner)return null;
        var opts=new List<WinLand>();
        var seen=new HashSet<int>();
        foreach(var t in p.List("TerritoryTerms")){
            int id=t.I("TerritoryIndex");
            if(id<0 || !seen.Add(id) || seen.Count>4096 || t.I("TargetedByDemandCount")!=0 ||
               t.P("Included").ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
               sent && !t.B("Included") || WinPrice(t,"WarCost") is not decimal charge || charge<=0 ||
               t.S("FailureFlags")!="None" || t.S("Connectivity") is not ("NearBorder" or "OccupiedCity") ||
               view.P("Map").List("ExploredTerritories").Count(y=>y.I("TerritoryIndex")==id)!=1)return null;
            opts.Add(new(id,t.B("Included"),charge,t.S("Connectivity"),t.S("FailureFlags")));
        }
        var selected=p.List("IncludedTerritoryIndices").ToArray();
        if(opts.Count==0 || selected.Any(x=>!x.TryNumber53(out int n) || n<0))return null;
        var bill=new WinList(p,score,lands,p.I("MoneyRetributionCount"),per,gain,opts.OrderBy(x=>x.Id).ToArray());
        if(!selected.Select(x=>x.GetInt32()).Order().SequenceEqual(bill.Chosen.Select(x=>x.Id)) ||
           bill.Chosen.Sum(x=>x.Cost)!=lands || bill.Estimate>score || score-bill.Estimate>=per ||
           bill.Quote>int.MaxValue)return null;
        return bill;
    }

    static bool WinCommand(J relation,string op)
    {
        return relation.List("AvailableActions").Where(x=>x.S("Action")==op).Take(2).ToArray() is [var row] &&
            row.B("IsAvailable") && row.B("CanAfford") && row.S("FailureFlags")=="None" &&
            row.P("InfluenceCostExact").D()==0;
    }
    static WinProof? ReadWinTerms(ActionWitness w)
    {
        var p=w.Parameters;var x=w.Args;var a=w.Before.P("Meta");var b=w.After.P("Meta");
        int me=w.Seat,peer=x.I("empireId"),first=a.I("SandboxFrame"),scale=w.Before.P("Economy").I("FixedPointScale");
        if(!ForceCase(w)|| !SuccessfulOrder(w.Primary) || w.Primary.I("OutcomeKind")!=1 || !UniqueKeys(w.Primary) ||
           string.IsNullOrWhiteSpace(w.Primary.S("ActionId")) || w.Primary.S("ActionType")!=w.Kind ||
           w.Primary.S("OrderType")!=w.Order || p.ValueKind!=JsonValueKind.Object || x.ValueKind!=JsonValueKind.Object ||
           !UniqueKeys(p) || !UniqueKeys(x) || p.S("otherEmpireIndex")!=peer.ToString(CultureInfo.InvariantCulture) ||
           p.S("op")!=x.S("op") || me<0 || peer<0 || peer==me || w.T<1 || w.Phase<1 || w.Round<1 || first<0 ||
           b.I("SandboxFrame")!=w.Frame || w.Frame<=first || a.I("SeatObservationSequence")<=0 ||
           !(Stamp(a,"CapturedAtUtc")<Stamp(b,"CapturedAtUtc")) ||
           b.I("SeatObservationSequence")<=a.I("SeatObservationSequence") || scale<1 ||
           new[]{"GameId","LoadId"}.Any(k=>string.IsNullOrWhiteSpace(a.S(k)) || a.S(k)!=b.S(k)))return null;
        bool accept=p.S("op")=="accept";int id=-1;
        var step=accept?WinStep.Accept:p.P("territoryIndices").Known()?WinStep.Add:
            p.S("submit")=="true"?WinStep.Send:WinStep.Open;
        int fields=step==WinStep.Add?4:accept?2:3;
        if(x.EnumerateObject().Count()!=fields || p.EnumerateObject().Count()!=fields+(step==WinStep.Open?0:1) ||
           w.Order!=(step==WinStep.Add?"OrderChangeSurrenderTerritoryState":"OrderDiplomaticAction") ||
           !accept && (p.S("submit")!=(step==WinStep.Send?"true":"false") ||
               x.P("submit").ValueKind!=(step==WinStep.Send?JsonValueKind.True:JsonValueKind.False)))return null;
        if(step==WinStep.Add && (!int.TryParse(x.S("territories"),NumberStyles.None,CultureInfo.InvariantCulture,out id) ||
           id<0 || id.ToString(CultureInfo.InvariantCulture)!=x.S("territories") || p.S("territoryIndices")!=x.S("territories")))return null;

        var l=Peer(w.Before,me,peer);var r=Peer(w.After,me,peer);
        int war=l.I("WarStartingTurn"),starter=l.I("WarInitiatorEmpireIndex");
        if(war<0 || war>w.T || starter!=me && starter!=peer ||
           a.I("WorldWidth")<=0 || a.I("WorldHeight")<=0 || a.I("WorldWidth")!=b.I("WorldWidth") ||
           a.I("WorldHeight")!=b.I("WorldHeight"))return null;
        foreach(var view in new[]{w.Before,w.After}){
            var m=view.P("Meta");var link=Peer(view,me,peer);var eco=view.P("Economy");var book=view.P("Diplomacy");
            bool peace=accept && m.I("SandboxFrame")==w.Frame;
            if(!UniqueKeys(m) || !UniqueKeys(book) || !UniqueKeys(eco) || m.S("BridgeVersion")!="0.6.20" ||
               m.I("EmpireIndex")!=me || m.I("Turn")!=w.T || !m.B("IsAlive") || m.P("WorldSeed").Known() ||
               m.I("NumberOfMajorEmpires")!=a.I("NumberOfMajorEmpires") || m.I("NumberOfMajorEmpires")<=Math.Max(me,peer) ||
               m.List("KnownFameStandings").Count(z=>z.I("EmpireIndex")==peer)!=1 ||
               !HasRows(view,"UnavailableSections") || view.List("UnavailableSections").Any() ||
               !HasRows(book,"SurrenderPropositions") || !link.B("OtherIsAlive") || !link.B("IsFullyKnown") ||
               // After observed peace the Bridge may explicitly stop reading the editor.
               // The empty player list then proves no visible entry, never editor deletion.
               !(link.P("Conflict").B("SurrenderSlotsRead") ||
                 peace && link.At("Conflict.SurrenderSlotsRead").ValueKind==JsonValueKind.Null) ||
               link.At("Conflict.EffectiveState").Value()!=link.S("DiplomaticState") ||
               link.S("DiplomaticState")!=(peace?"Peace":"War") ||
               link.P("IsAtWar").ValueKind!=(peace?JsonValueKind.False:JsonValueKind.True) ||
               link.I("TurnWhenStateBegun")!=(peace?w.T:war) ||
               !link.P("WarStartingTurn").TryNumber53(out int born) || born!=(peace?-1:war) ||
               !link.P("WarInitiatorEmpireIndex").TryNumber53(out int who) || who!=(peace?-1:starter) ||
               eco.I("FixedPointScale")!=scale || WinPrice(eco,"MoneyStock",true) is not decimal current ||
               NativeDecimal(eco.P("MoneyStockRaw"),scale)!=current)return null;
        }
        decimal start=w.Before.At("Economy.MoneyStockExact").GetDecimal(),end=w.After.At("Economy.MoneyStockExact").GetDecimal();
        int winner=accept?peer:me,loser=accept?me:peer;
        var pre=WinTerms(w.Before,winner,loser,accept);var post=WinTerms(w.After,winner,loser,step==WinStep.Send);
        if(step==WinStep.Open){
            if(w.Before.P("Diplomacy").List("SurrenderPropositions").Any() || post==null || post.Chosen.Length!=0 ||
               !WinCommand(l,"AllowToForceOtherToSurrender"))return null;
        }else{
            if(pre==null || p.S("review")=="" || p.S("review")!=(accept?WinSealedReview(pre.Raw):CanceledDraftReview(pre.Raw)))return null;
            if(accept){
                if(w.After.P("Diplomacy").List("SurrenderPropositions").Any() || pre.Chosen.Length==0 ||
                   !WinCommand(l,"AcceptSurrender") || start-end!=pre.Quote)return null;
                return new(step,peer,first,war,starter,scale,id,pre,start,end);
            }
            if(post==null || post.Raw.S("OfferReference")!=pre.Raw.S("OfferReference") ||
               pre.Score!=post.Score || pre.Per!=post.Per || pre.Gain!=post.Gain ||
               !WinCommand(l,"DeclareSurrender") || !WinCommand(l,"CancelSurrenderProposition"))return null;
            if(step==WinStep.Add){
                if(pre.Options.SingleOrDefault(z=>z.Id==id) is not {Included:false} update ||
                   !pre.Options.Select(t=>t.Id==id?t with{Included=true}:t).SequenceEqual(post.Options) ||
                   post.Land-pre.Land!=update.Cost || pre.Coins<=post.Coins)return null;
            }else if(pre.Chosen.Length==0 || !pre.Chosen.SequenceEqual(post.Chosen) || pre.Coins!=post.Coins ||
                pre.Land!=post.Land)return null;
        }
        if(post==null || start!=end || step!=WinStep.Send &&
           (!WinCommand(r,"DeclareSurrender") || !WinCommand(r,"CancelSurrenderProposition")))return null;
        return new(step,peer,first,war,starter,scale,id,post,start,end);
    }
}
