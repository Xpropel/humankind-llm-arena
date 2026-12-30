using System.Globalization;
using System.Text;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    const string BatchRenounceKey="Grievance.BatchTrespassRenounced";
    sealed record TrespassRow(int Slot,int Born,int Duration,decimal Value,float Mirror,string[] Gains);
    sealed record TrespassBatch(int First,int Peer,TrespassRow[] Chosen,string Summary,string Expanded);

    static bool BatchRenunciation(ActionWitness w)=>w.Kind=="grievance_action_batch" &&
        w.Order=="OrderExecuteGrievanceActionBatch" && w.Args.S("action")=="renounce_all" &&
        w.Parameters.S("action")=="RenounceGrievance";

    // Reconstruct the exact BinaryWriter contract from player facts. Never
    // emit the review or use the order itself as a list of eligible slots.
    static string ReviewedTrespasses(J m,int peer,TrespassRow[] rows)
    {
        var fmt=CultureInfo.InvariantCulture;
        using var buffer=new MemoryStream();using var write=new BinaryWriter(buffer,Encoding.UTF8,true);
        write.Write(m.S("GameId"));write.Write(m.S("LoadId"));write.Write(m.I("Turn"));write.Write(m.I("EmpireIndex"));
        write.Write(peer);write.Write("Peace");write.Write("RenounceGrievance");write.Write(rows.Length);
        foreach(var item in rows){
            write.Write(item.Slot);write.Write(item.Born);write.Write("Trespassing");
            write.Write(item.Duration.ToString(fmt));write.Write("");write.Write(-1);write.Write("Money");write.Write("");
            write.Write(item.Value.ToString("G29",fmt));write.Write(item.Mirror.ToString("R",fmt));
            foreach(string amount in item.Gains)write.Write(amount);
        }
        write.Flush();return Digest(buffer.ToArray());
    }

    static TrespassBatch? ReadTrespasses(ActionWitness w)
    {
        int owner=w.Seat,t=w.T,peer=w.Args.I("empireId");
        var p=w.Parameters;var cmd=w.Primary;var a=w.Before.P("Meta");var b=w.After.P("Meta");
        int start=a.I("SandboxFrame");
        if(!BatchRenunciation(w) || !WholeObject(w.Args,3) || !WholeObject(p,4) ||
           t<=0 || owner<0 || peer<0 || owner==peer || start<0 || w.Frame<=start || w.Frame!=b.I("SandboxFrame") ||
           p.S("otherEmpireIndex")!=peer.ToString(CultureInfo.InvariantCulture) || !UpperDigest(p.S("review")) ||
           !SuccessfulOrder(cmd) || cmd.I("OutcomeKind")!=1 || cmd.S("ActionId")=="" || cmd.S("ActionType")!=w.Kind ||
           cmd.S("OrderType")!=w.Order || a.I("SeatObservationSequence")<1 ||
           a.I("SeatObservationSequence")>=b.I("SeatObservationSequence") || Stamp(a,"CapturedAtUtc") is not {} time ||
           !(Stamp(b,"CapturedAtUtc")>time) || a.I("NumberOfMajorEmpires")!=b.I("NumberOfMajorEmpires") ||
           new[]{"GameId","LoadId"}.Any(k=>string.IsNullOrWhiteSpace(a.S(k)) || a.S(k)!=b.S(k)))return null;
        J[]? Read(J v,bool final)
        {
            var m=v.P("Meta");var d=v.P("Diplomacy");
            if(m.I("Turn")!=t || m.I("EmpireIndex")!=owner || m.I("NumberOfMajorEmpires")<=Math.Max(owner,peer) ||
               m.S("BridgeVersion")!="0.6.20" || !m.B("IsAlive") || m.P("IsReady").ValueKind!=JsonValueKind.False ||
               m.P("WorldSeed").Known() || !HasRows(v,"UnavailableSections") || v.List("UnavailableSections").Any() ||
               m.List("KnownFameStandings").Count(x=>x.I("EmpireIndex")==peer)!=1 || d.I("GrievanceViewerEmpireIndex")!=owner ||
               !HasRows(d,"Grievances") || !HasRows(d,"Demands") || d.List("Demands").Any() ||
               d.List("MajorRelations").Where(y=>y.I("OtherEmpireIndex")==peer).ToArray() is not [var r] ||
               !r.B("OtherIsAlive") || !r.B("IsFullyKnown") || r.P("IsAtWar").ValueKind!=JsonValueKind.False ||
               r.S("DiplomaticState")!="Peace" || !HasRows(r,"GrievanceOpportunities") ||
               final && r.List("GrievanceOpportunities").Any())return null;
            var items=d.List("Grievances").ToArray();
            if(items.Length is <2 or >8 || items.Select(g=>g.I("Index")).Distinct().Count()!=items.Length)return null;
            foreach(var g in items){
                if(g.I("Index")<0 || g.I("AggrievedEmpireIndex")!=owner || g.I("OffenderEmpireIndex")!=peer ||
                   g.I("TurnCreated")<0 || g.I("TurnCreated")>t || g.I("MaxDuration")<=0 ||
                   g.S("GrievanceType")!="Trespassing" || !g.B("IsCurrentlyValid") ||
                   g.P("LinkedDemandIndex").D()!=-1 || g.P("OverridedByDemand").ValueKind!=JsonValueKind.False ||
                   g.P("Renounced").ValueKind!=(final?JsonValueKind.True:JsonValueKind.False) ||
                   g.S("Status")!=(final?"Renounced":"Active") || g.S("TargetGainType")!="Money" ||
                   g.P("TargetTerritoryIndex").D()!=-1 || g.P("TargetEntityGuid").ValueKind!=JsonValueKind.Null ||
                   g.P("TargetGainParamName").ValueKind!=JsonValueKind.String || g.S("TargetGainParamName")!="" ||
                   !Price39(g,"MoneyValue",out decimal value) || value<=0)return null;
            }
            return items;
        }
        if(Read(w.Before,false) is not {} old || Read(w.After,true) is not {} now || old.Length!=now.Length)return null;
        var offers=w.Before.P("Diplomacy").List("MajorRelations").Single(x=>x.I("OtherEmpireIndex")==peer)
            .List("GrievanceOpportunities").ToArray();
        if(offers.Length!=2*old.Length)return null;
        var batch=new List<TrespassRow>();
        foreach(var opt in offers.Where(k=>k.S("Action")=="RenounceGrievance")){
            int slot=opt.I("GrievanceIndex");
            if(batch.Any(x=>x.Slot==slot) || old.Where(x=>x.I("Index")==slot).ToArray() is not [var first] ||
               now.Where(x=>x.I("Index")==slot).ToArray() is not [var last] ||
               first.I("TurnCreated")!=last.I("TurnCreated") || first.I("MaxDuration")!=last.I("MaxDuration") ||
               first.P("MoneyValueExact").D()!=last.P("MoneyValueExact").D())return null;
            foreach(string name in new[]{"RenounceGrievance","CreateDemand"}){
                if(offers.Where(x=>x.S("Action")==name && x.I("GrievanceIndex")==slot).ToArray() is not [var x] ||
                   x.S("Category")!="Aggression" || x.S("GrievanceType")!="Trespassing" || !x.B("IsAvailable") ||
                   !x.B("BatchAvailable") || x.S("FailureFlags")!="None" || x.I("NumberOfUsableGrievances")!=old.Length ||
                   x.I("TurnObserved")!=first.I("TurnCreated") || x.I("MaxDuration")!=first.I("MaxDuration"))return null;
            }
            var gains=new List<string>();
            foreach(string k in new[]{"MoralGainExact","OtherMoralGainExact","LeveragePointGainExact"}){
                var field=opt.P(k);
                if(field.ValueKind==JsonValueKind.Null)gains.Add("");
                else if(field.D() is decimal value)gains.Add(value.ToString("G29",CultureInfo.InvariantCulture));
                else return null;
            }
            batch.Add(new(slot,first.I("TurnCreated"),first.I("MaxDuration"),first.P("MoneyValueExact").GetDecimal(),
                first.P("MoneyValue").GetSingle(),gains.ToArray()));
        }
        string csv=string.Join(",",batch.Select(x=>x.Slot.ToString(CultureInfo.InvariantCulture)));
        if(batch.Count!=old.Length || csv!=w.Args.S("grievanceIds") || csv!=p.S("grievanceIndices") ||
           p.S("review")!=ReviewedTrespasses(a,peer,batch.ToArray()))return null;
        string summary=$"E{peer} RenounceGrievance confirmed for grievance IDs [{csv}].";
        string detail=summary+$" F{start} -> F{w.Frame}: Trespassing "+string.Join(", ",batch.Select(x=>$"#{x.Slot} (T{x.Born})"))+
            ". Each changed from Active to Renounced. No linked demand or remaining action for these IDs.";
        static decimal? Cash(J v){
            var econ=v.P("Economy");
            return econ.I("FixedPointScale")==1000 && econ.I("MoneyStockRaw") is >=0 and <int.MaxValue &&
               Price39(econ,"MoneyStock",out decimal exact) && exact==econ.I("MoneyStockRaw")/1000m ? exact:null;
        }
        if(Cash(w.Before) is {} previous && Cash(w.After) is {} current)
            detail+=$" Treasury Money {Amount39(previous)} -> {Amount39(current)} (observed balances including concurrent changes).";
        return new(start,peer,batch.ToArray(),summary,detail);
    }
}
