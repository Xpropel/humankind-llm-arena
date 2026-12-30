using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static bool IncomingRefusal(ActionWitness w)=>w.Parameters.S("action")=="AcceptDemands" &&
        w.Before.P("Diplomacy").List("Demands").Any(d=>d.S("GrievanceType")=="RefusedMyAgreement" &&
           d.I("TargetEmpireIndex")==w.Seat && d.I("InitiatorEmpireIndex")==w.Args.I("empireId"));

    // First bind the reviewed request and both visible panels. Do not use the
    // remote slot as this viewer's identifier or infer a secret treaty argument.
    static ClosureFacts? ReadAgreementClosure(ActionWitness w,J old,J now,J option,J spent)
    {
        int peer=w.Args.I("empireId"),seat=w.Seat;
        var a=w.Before.P("Meta");var b=w.After.P("Meta");
        if(w.Phase!=1 || w.Round<1 || a.S("BridgeVersion")!="0.6.20" || a.I("NumberOfMajorEmpires")!=4 ||
           b.I("NumberOfMajorEmpires")!=4 || !PositiveId(a.P("EmpireGuid").Value()) ||
           a.P("EmpireGuid").Value()!=b.P("EmpireGuid").Value() || peer>=4 || seat>=4 ||
           !UniqueKeys(w.Primary) || w.Primary.I("PostOrderResponseValue")!=1 ||
           !UniqueKeys(option) || !UniqueKeys(spent) || !UniqueKeys(old) || !UniqueKeys(now) ||
           w.Before.At("Diplomacy.GrievanceViewerEmpireIndex").D()!=seat ||
           w.After.At("Diplomacy.GrievanceViewerEmpireIndex").D()!=seat ||
           w.Before.P("Diplomacy").List("Demands").ToArray() is not [var term] ||
           !HasRows(w.After.P("Diplomacy"),"Demands") || w.After.P("Diplomacy").List("Demands").Any() ||
           !UniqueKeys(term) || term.I("InitiatorEmpireIndex")!=peer || term.I("TargetEmpireIndex")!=seat ||
           term.I("Index")<0 || term.I("TurnCreated")<old.I("TurnWhenStateBegun") || term.I("TurnCreated")>w.T ||
           term.S("Status")!="Valid" || term.S("GrievanceType")!="RefusedMyAgreement" ||
           term.I("GrievanceCount")!=1 || term.S("TargetGainType")!="DiplomaticAction" ||
           term.P("TargetTerritoryIndex").D()!=-1 || term.P("TargetGainParamName").ValueKind!=JsonValueKind.String ||
           term.S("TargetGainParamName")!="" || term.S("IncomingReference") is not {Length:64} reference ||
           !reference.All(char.IsAsciiHexDigit) || w.Parameters.S("review")!=ResponseReview([term],seat,peer,w.T,"AcceptDemands") ||
           new[]{"MoneyValue","MoneyValueExact","ConversionGain","ConversionGainExact","WarScoreCost","WarScoreCostExact"}
              .Any(k=>term.P(k).ValueKind!=JsonValueKind.Null))return null;
        foreach(var row in new[]{old,now}){
            var conflict=row.P("Conflict");
            if(!UniqueKeys(conflict) || !PeaceStart(row) || !row.B("TheirWarSupportKnown") ||
               !UniqueKeys(row.P("CurrentLevels")) || row.P("PendingAgreementProposition").ValueKind!=JsonValueKind.Null ||
               row.List("PendingTreatyPropositions").Any() || conflict.P("Treaty").ValueKind!=JsonValueKind.Null ||
               !conflict.B("DemandSourcesRead") || conflict.P("HasStalled").ValueKind!=JsonValueKind.False ||
               conflict.P("MustAnswerEnforcedDemand").ValueKind!=JsonValueKind.False ||
               conflict.P("LastRefuserEmpireIndex").ValueKind!=JsonValueKind.Null)return null;
        }
        if(old.I("TurnWhenStateBegun")!=now.I("TurnWhenStateBegun") ||
           old.At("Conflict.CrisisStatus").Value()!="OnGoing" || now.At("Conflict.CrisisStatus").Value()!="None" ||
           old.At("ExternalTrade.TradeFailureFlags").Value()!="OnGoingCrisis" ||
           now.At("ExternalTrade.TradeFailureFlags").Value()!="None" ||
           spent.S("FailureFlags")!="OtherHasNoDemand" ||
           option.P("MyWarSupportGainExact").D() is not decimal preview || preview is <=0 or >100 ||
           option.P("MyWarSupportGain").D()!=preview ||
           new[]{"MyWarSupport","TheirWarSupport"}.Any(k=>old.P(k).D() is not (>=0 and <=100) || old.P(k).D()!=now.P(k).D()) ||
           AllianceTopics.Count(k=>old.P("CurrentLevels").S(k)!=now.P("CurrentLevels").S(k))!=1)return null;
        return new(peer,a.I("SandboxFrame"),false,-1,old,now,term,preview);
    }

    static bool AgreementClosure(ClosureFacts r)=>!r.Treaty && r.Term.S("GrievanceType")=="RefusedMyAgreement";

    static string AgreementAcceptanceText(ActionWitness w,ClosureFacts r,bool reportChange)
    {
        if(!AgreementClosure(r))return "";
        string key=AllianceTopics.Single(x=>r.Old.P("CurrentLevels").S(x)!=r.Now.P("CurrentLevels").S(x));
        string change=$"{key} {r.Old.P("CurrentLevels").S(key)} -> {r.Now.P("CurrentLevels").S(key)}";
        string mine=Number(r.Old.P("MyWarSupport").D()!.Value),other=Number(r.Old.P("TheirWarSupport").D()!.Value);
        string first=$"SUCCESS: Diplomatic action `AcceptDemands` with Empire #{r.Peer}. "+
            $"AcceptDemands confirmed for [Demand#D{r.Term.I("Index")}(RefusedMyAgreement, Created=T{r.Term.I("TurnCreated")}, RawStatus=Valid)]."+
            " Native crisis OnGoing → None. Current trade flags None.";
        string levels=$" Observed F{r.First} -> F{w.Frame} | {change}. Peace continues. The other three agreement levels did not change. "+
            $"Your war support preview was +{Number(r.Preview)}. No increase was visible in this interval.";
        string support=$" | WarSupport(E{r.Peer}): Mine=`{mine} -> {mine}`, Theirs=`{other} -> {other}`";
        string oldPreview=$" [Note: preview MyWS=+{Number(r.Preview)} is registered via DiplomaticMoralHelper.Register (may apply as instant/next-turn delta or be cleared when CrisisStatus resets moral; not guaranteed immediate in-frame)]";
        return first+(reportChange?levels+support:support+oldPreview);
    }
    static string AgreementAcceptanceReceipt(ActionWitness w,ClosureFacts r)
    {
        if(w.Delivery!=null)return w.Delivery;
        if(w.Body!="SUCCESS: "+w.Primary.S("VerificationMessage"))return "Unverified";
        if(w.Body==AgreementAcceptanceText(w,r,true))return "Match";
        return w.Body==AgreementAcceptanceText(w,r,false)?"DemandAndCrisisOnly":"Mismatch";
    }
}
