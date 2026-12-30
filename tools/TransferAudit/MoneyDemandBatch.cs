using System.Globalization;
using System.Text;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    const string MoneyBatchType="UnprovokedAttack",MoneyBatchEffect="Grievance.OwnBatchMoneyDemandLinks";
    sealed record MoneyLink(int Grievance,int Born,int Slot,int Amount);
    sealed record MoneyBatch(int Frame,int Peer,int Since,decimal Funds,MoneyLink[] Links,string Receipt)
    {
        public ContinuingClaim[] Previous {get;init;}=[];
    }

    static bool BatchMoneyCase(ActionWitness w)=>w.Kind=="grievance_action_batch" &&
        w.Order=="OrderExecuteGrievanceActionBatch" && w.Args.S("action")=="demand_all" &&
        w.Parameters.S("action")=="CreateDemand" &&
        w.Before.P("Diplomacy").List("Grievances").Any(g=>g.S("GrievanceType")==MoneyBatchType && g.S("TargetGainType")=="Money");

    // Mirror GrievanceBatch.Fingerprint from the original ordered, eligible
    // player rows. Never emit the token or the source entity identifiers.
    static string? ReviewedMoneyLinks(J v,int peer,J[] options)
    {
        var m=v.P("Meta");var dip=v.P("Diplomacy");var fmt=CultureInfo.InvariantCulture;
        using var bytes=new MemoryStream();using var output=new BinaryWriter(bytes,Encoding.UTF8,true);
        output.Write(m.S("GameId"));output.Write(m.S("LoadId"));output.Write(m.I("Turn"));output.Write(m.I("EmpireIndex"));
        output.Write(peer);output.Write("Peace");output.Write("CreateDemand");output.Write(options.Length);
        foreach(var opt in options){
            int id=opt.I("GrievanceIndex");
            if(dip.List("Grievances").Where(r=>r.I("Index")==id).Take(2).ToArray() is not [var g] ||
               !Price39(g,"MoneyValue",out var price) || !g.P("MoneyValue").TryGetSingle(out var mirror) ||
               g.P("TargetEntityGuid").ValueKind!=JsonValueKind.Null && JoinedNumber(g.P("TargetEntityGuid"))=="")return null;
            output.Write(id);output.Write(g.I("TurnCreated"));output.Write(g.S("GrievanceType"));
            output.Write(g.I("MaxDuration").ToString(fmt));output.Write(JoinedNumber(g.P("TargetEntityGuid")));
            output.Write(g.I("TargetTerritoryIndex"));output.Write(g.S("TargetGainType"));output.Write(g.S("TargetGainParamName"));
            output.Write(price.ToString("G29",fmt));output.Write(mirror.ToString("R",fmt));
            foreach(string name in new[]{"MoralGainExact","OtherMoralGainExact","LeveragePointGainExact"}){
                var n=opt.P(name);
                if(n.ValueKind==JsonValueKind.Null)output.Write("");
                else if(n.D() is decimal amount)output.Write(amount.ToString("G29",fmt));
                else return null;
            }
        }
        output.Flush();return Digest(bytes.ToArray());
    }

    static bool SameMoneyCard(J was,J now)
    {
        if(!UniqueKeys(was) || !UniqueKeys(now) || was.P("LinkedDemandIndex").D()!=-1 ||
           now.I("LinkedDemandIndex")<0 || was.EnumerateObject().Count()!=now.EnumerateObject().Count())return false;
        return was.EnumerateObject().All(x=>x.Name=="LinkedDemandIndex" ||
            now.TryGetProperty(x.Name,out var y) && SameData(x.Value,y));
    }

    static MoneyBatch? ReadMoneyBatch(ActionWitness w)
    {
        int t=w.T,seat=w.Seat,peer=w.Args.I("empireId");
        var a=w.Before.P("Meta");var b=w.After.P("Meta");var p=w.Parameters;
        int first=a.I("SandboxFrame"),since=Peer(w.Before,seat,peer).I("TurnWhenStateBegun");
        if(!BatchMoneyCase(w) || !UniqueKeys(w.Primary) || !WholeObject(w.Args,3) || !WholeObject(p,4) || seat is <0 or >3 ||
           peer is <0 or >3 || peer==seat || p.S("otherEmpireIndex")!=peer.ToString(CultureInfo.InvariantCulture) ||
           !UpperDigest(p.S("review")) || !SuccessfulOrder(w.Primary) || w.Primary.I("OutcomeKind")!=1 ||
           w.Primary.S("ActionType")!=w.Kind || w.Primary.S("OrderType")!=w.Order || w.Primary.S("ActionId")=="" ||
           w.Phase!=1 || t<1 || w.Round<1 || first<0 || first>=w.Frame || b.I("SandboxFrame")!=w.Frame ||
           a.I("SeatObservationSequence")<1 || a.I("SeatObservationSequence")>=b.I("SeatObservationSequence") ||
           !(Stamp(a,"CapturedAtUtc")<Stamp(b,"CapturedAtUtc")) || since<0 || since>t ||
           string.IsNullOrWhiteSpace(a.S("GameId")) || string.IsNullOrWhiteSpace(a.S("LoadId")) ||
           JoinedNumber(a.P("EmpireGuid"))=="" || a.I("NumberOfMajorEmpires")<=Math.Max(seat,peer) ||
           new[]{"NumberOfMajorEmpires","GameId","LoadId","EmpireGuid"}.Any(k=>!SameData(a.P(k),b.P(k))) ||
           PlayerCash(w.Before) is not decimal funds || PlayerCash(w.After)!=funds)return null;
        var before=w.Before.P("Diplomacy");var after=w.After.P("Diplomacy");
        int total=before.List("Grievances").Count(),prior=before.List("Demands").Count();
        int count=total-prior;
        if(count<2 || total>8 || !UniqueKeys(before) || !UniqueKeys(after))return null;
        var oldRelation=Peer(w.Before,seat,peer);
        foreach(var v in new[]{w.Before,w.After}){
            bool post=v.Equals(w.After);var m=v.P("Meta");var dip=v.P("Diplomacy");
            var relation=Peer(v,seat,peer);var conflict=relation.P("Conflict");
            if(!m.B("IsAlive") || !FieldFalse(m,"IsReady") || m.P("WorldSeed").Known() || m.S("BridgeVersion")!="0.6.20" ||
               m.I("Turn")!=t || m.I("EmpireIndex")!=seat || !HasRows(v,"UnavailableSections") || v.List("UnavailableSections").Any() ||
               v.P("Economy").I("FixedPointScale")!=1000 || m.List("KnownFameStandings").Count(x=>x.I("EmpireIndex")==peer)!=1 ||
               !relation.B("IsFullyKnown") || !relation.B("OtherIsAlive") || !FieldFalse(relation,"IsAtWar") ||
               relation.S("DiplomaticState")!="Peace" || relation.I("TurnWhenStateBegun")!=since ||
               new[]{"MyWarSupport","TheirWarSupport"}.Any(k=>relation.P(k).D() is not decimal value ||
                   value is <0 or >100 || value!=oldRelation.P(k).D()) ||
               !conflict.B("DemandSourcesRead") || !FieldFalse(conflict,"HasStalled") || !FieldFalse(conflict,"MustAnswerEnforcedDemand") ||
               conflict.S("CrisisStatus")!=(post?"OnGoing":prior>0?"DemandRefused":"None") ||
               dip.I("GrievanceViewerEmpireIndex")!=seat ||
               !HasRows(dip,"Grievances") || dip.List("Grievances").Count()!=total || !HasRows(dip,"Demands") ||
               dip.List("Demands").Count()!=(post?total:prior) || !HasRows(relation,"GrievanceOpportunities") ||
               relation.List("GrievanceOpportunities").Count()!=(post?0:count*2))return null;
        }
        var choices=Peer(w.Before,seat,peer).List("GrievanceOpportunities").ToArray();
        var selected=choices.Where(k=>k.S("Action")=="CreateDemand").ToArray();
        var ids=selected.Select(k=>k.I("GrievanceIndex")).ToArray();
        string csv=string.Join(",",ids.Select(x=>x.ToString(CultureInfo.InvariantCulture)));
        if(ids.Length!=count || ids.Distinct().Count()!=count || ids.Any(i=>i<0) ||
           !ids.SequenceEqual(choices.Where(k=>k.S("Action")=="RenounceGrievance").Select(k=>k.I("GrievanceIndex"))) ||
           w.Args.S("grievanceIds")!=csv || p.S("grievanceIndices")!=csv ||
           ReviewedMoneyLinks(w.Before,peer,selected)!=p.S("review"))return null;
        ContinuingClaim[]? kept=prior==0?[]:ExistingMoneyClaims(w,peer,prior,total,ids);
        if(kept==null || kept.Any(x=>x.Created<since))return null;
        var links=new List<MoneyLink>();var slots=kept.Select(x=>x.Slot).ToHashSet();
        foreach(int id in ids){
            if(before.List("Grievances").Where(x=>x.I("Index")==id).ToArray() is not [var g] ||
               after.List("Grievances").Where(x=>x.I("Index")==id).ToArray() is not [var h] ||
               !SameMoneyCard(g,h) || g.I("AggrievedEmpireIndex")!=seat || g.I("OffenderEmpireIndex")!=peer ||
               g.S("Status")!="Active" || !FieldFalse(g,"Renounced") || !FieldFalse(g,"OverridedByDemand") ||
               !g.B("IsCurrentlyValid") || g.S("GrievanceType")!=MoneyBatchType || g.S("TargetGainType")!="Money" ||
               g.P("TargetTerritoryIndex").D()!=-1 || g.P("TargetGainParamName").ValueKind!=JsonValueKind.String ||
               g.S("TargetGainParamName")!="" || !Price39(g,"MoneyValue",out decimal value) ||
               value<=0 || value>int.MaxValue || decimal.Truncate(value)!=value || g.P("MoneyValue").D()!=value)return null;
            int born=g.I("TurnCreated"),span=g.I("MaxDuration"),slot=h.I("LinkedDemandIndex");
            if(born<0 || born>t || span<=0 || (long)t-born>=span || !slots.Add(slot) ||
               choices.Where(x=>x.I("GrievanceIndex")==id).Any(x=>x.S("Category")!="Aggression" ||
                  x.S("GrievanceType")!=MoneyBatchType || x.I("TurnObserved")!=born || x.I("MaxDuration")!=span ||
                  x.I("NumberOfUsableGrievances")!=count || x.S("FailureFlags")!="None" || !x.B("IsAvailable") || !x.B("BatchAvailable")) ||
               after.List("Demands").Where(x=>x.I("Index")==slot).ToArray() is not [var d] ||
               PricedTerm(d,seat,peer,t,false) is not {Count:1,Kind:MoneyBatchType} price ||
               price.Money!=value || price.Date!=t || d.P("TargetTerritoryIndex").D()!=-1 ||
               d.P("TargetGainParamName").ValueKind!=JsonValueKind.String || d.S("TargetGainParamName")!="" ||
               new[]{"IncomingReference","ConversionGain","ConversionGainExact","WarScoreCost","WarScoreCostExact"}
                   .Any(k=>d.P(k).ValueKind!=JsonValueKind.Null))return null;
            links.Add(new(id,born,slot,(int)value));
        }
        string receipt=$"E{peer} CreateDemand confirmed for grievance IDs [{csv}]. "+
            string.Join(" ",links.Select(x=>$"Grievance#{x.Grievance} → Demand#{x.Slot} created, validity=Valid."));
        // A swap between equal-priced slots cannot be detected by price alone.
        // Require the observed links to reproduce the action ticket, regardless of later delivery.
        return w.Primary.S("VerificationMessage")==receipt ?
            new(first,peer,since,funds,links.ToArray(),receipt){Previous=kept}:null;
    }
}
