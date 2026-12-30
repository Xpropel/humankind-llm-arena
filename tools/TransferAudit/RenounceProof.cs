using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    // A single unlinked, visible noncash NotJoiningWar grievance, with an explicit
    // Renounce opportunity. The informational validity flag is not the authority to submit.
    sealed record RenouncedClaim(int Start,int Scale,int Peer,int Slot,int Born,int Duration,
        int Remaining,int OtherRows,decimal Money,decimal Expiry,decimal Mine,decimal Theirs)
    {
        public bool RefusedTreaty {get;init;}
        public bool EnemyAlliance {get;init;}
        public FiledTerm? Kept {get;init;}
        public SeparateDemand? RetainedMoney {get;init;}
    }
    static bool NoncashWarRenunciation(ActionWitness w)=>
        w.Kind=="grievance_action" && w.Order=="OrderExecuteGrievanceAction" &&
        w.Parameters.S("action")=="RenounceGrievance" && w.Args.S("action")=="renounce" &&
        w.Args.I("grievanceId")>=0 &&
        w.Before.P("Diplomacy").List("Grievances").Where(g=>g.I("Index")==w.Args.I("grievanceId"))
            .Take(2).ToArray() is [var selected] &&
        selected.S("GrievanceType")=="NotJoiningWar" && selected.S("TargetGainType")=="DiplomaticAction";
    static RenouncedClaim? ReadRenouncedClaim(ActionWitness w){
        int me=w.Seat,peer=w.Args.I("empireId"),slot=w.Args.I("grievanceId");
        bool religion=ReligionRenunciation(w);
        var kept=religion?KeptWarDemand(w):null;
        var separate=religion && kept==null?DistinctMoneyClaim(w):null;
        if(religion && kept==null && separate==null)return null;
        bool refusal=RefusedTreatyRenunciation(w);
        bool ally=RenouncedEnemyAlliance(w);
        if((refusal || ally) && !StableRefusal(w,slot,peer) || ally && !SingleEnemyAlliance(w,slot,peer))return null;
        string relation=separate==null && !refusal && !ally?"Alliance":"Peace";
        string kind=ally?"AlliedWithMyEnemy":refusal?"RefusedMyTreaty":religion?"FollowingADifferentReligion":"NotJoiningWar";
        string gain=religion?"ForceReligion":"DiplomaticAction";
        var cmd=w.Parameters;var ticket=w.Primary;
        if(w.Kind!="grievance_action" || w.Order!="OrderExecuteGrievanceAction" ||
            !SuccessfulOrder(ticket) || ticket.S("ActionId")=="" || ticket.S("ActionType")!=w.Kind ||
            ticket.S("OrderType")!=w.Order || ticket.S("OrderResponse")!="Valid" || ticket.S("PostOrderResponse")!="Valid" ||
            !WholeObject(w.Args,3) || !WholeObject(cmd,3) || me<0 || peer<0 || me==peer || slot<0 ||
            cmd.S("otherEmpireIndex")!=peer.ToString() || cmd.S("grievanceIndex")!=slot.ToString() ||
            w.Args.S("action")!="renounce" || cmd.S("action")!="RenounceGrievance")return null;
        var a=w.Before.P("Meta");var b=w.After.P("Meta");
        int first=a.I("SandboxFrame"),scale=w.Before.P("Economy").I("FixedPointScale");
        if(w.T<1 || scale<=0 || first<0 || first>=w.Frame || b.I("SandboxFrame")!=w.Frame ||
            new[]{"GameId","LoadId","BridgeVersion"}.Any(k=>a.S(k)=="" || a.S(k)!=b.S(k)) ||
            a.I("SeatObservationSequence")<=0 || b.I("SeatObservationSequence")<=a.I("SeatObservationSequence") ||
            Stamp(a,"CapturedAtUtc") is not {} low || !(Stamp(b,"CapturedAtUtc")>low) ||
            a.I("NumberOfMajorEmpires")!=b.I("NumberOfMajorEmpires") ||
            Math.Max(me,peer)>=a.I("NumberOfMajorEmpires"))return null;
        var contact=Peer(w.Before,me,peer);var prior=w.Before.P("Diplomacy");
        if(!HasRows(prior,"Grievances") || prior.List("Grievances").Where(g=>g.I("Index")==slot).ToArray() is not [var old] ||
            old.P("ObsoleteGainExact").D() is not decimal expiry || expiry<0 ||
            !Price39(w.Before.P("Economy"),"MoneyStock",out var money) ||
            contact.P("MyWarSupport").D() is not decimal mine || contact.P("TheirWarSupport").D() is not decimal theirs ||
            mine is <0 or >100 || theirs is <0 or >100 || decimal.Truncate(mine)!=mine || decimal.Truncate(theirs)!=theirs ||
            contact.I("TurnWhenStateBegun")<0 || contact.I("TurnWhenStateBegun")>w.T)return null;
        int born=old.I("TurnCreated"),duration=old.I("MaxDuration");
        if(born<0 || born>w.T || duration<=0)return null;
        int remaining=0,otherRows=0;
        foreach(bool final in new[]{false,true}){
            var view=final?w.After:w.Before;var m=view.P("Meta");var dip=view.P("Diplomacy");
            var rel=Peer(view,me,peer);var econ=view.P("Economy");
            if(m.I("EmpireIndex")!=me || m.I("Turn")!=w.T || m.P("WorldSeed").Known() || !m.B("IsAlive") ||
                !HasRows(view,"UnavailableSections") || view.List("UnavailableSections").Any() ||
                m.List("KnownFameStandings").Count(x=>x.I("EmpireIndex")==peer)!=1 ||
                dip.I("GrievanceViewerEmpireIndex")!=me || !HasRows(dip,"Grievances") || !HasRows(dip,"Demands") ||
                (!religion && dip.List("Demands").Any()) || !rel.B("OtherIsAlive") || !rel.B("IsFullyKnown") ||
                rel.S("DiplomaticState")!=relation || rel.At("Conflict.EffectiveState").Value()!=relation ||
                rel.I("TurnWhenStateBegun")!=contact.I("TurnWhenStateBegun") || !rel.At("Conflict.DemandSourcesRead").Known() ||
                !rel.P("Conflict").B("DemandSourcesRead") || rel.P("MyWarSupport").D()!=mine || rel.P("TheirWarSupport").D()!=theirs ||
                econ.I("FixedPointScale")!=scale || !Price39(econ,"MoneyStock",out var amount) ||
                money!=amount || NativeDecimal(econ.P("MoneyStockRaw"),scale)!=money)return null;
            var list=dip.List("Grievances").ToArray();
            if(list.Any(g=>g.I("Index")<0) || list.Select(x=>x.I("Index")).Distinct().Count()!=list.Length ||
                list.Where(g=>g.I("Index")==slot).ToArray() is not [var g] ||
                g.I("AggrievedEmpireIndex")!=me || g.I("OffenderEmpireIndex")!=peer || g.I("TurnCreated")!=born ||
                g.S("GrievanceType")!=kind || g.S("TargetGainType")!=gain ||
                g.I("MaxDuration")!=duration || g.P("LinkedDemandIndex").D()!=-1 || g.P("TargetTerritoryIndex").D()!=-1 ||
                g.P("TargetEntityGuid").ValueKind!=JsonValueKind.Null || !NoPayment(g) ||
                g.P("OverridedByDemand").ValueKind!=JsonValueKind.False ||
                g.P("Renounced").ValueKind!=(final?JsonValueKind.True:JsonValueKind.False) ||
                g.S("Status")!=(final?"Renounced":"Active") || !HasRows(rel,"GrievanceOpportunities"))return null;
            var choices=rel.List("GrievanceOpportunities").Where(x=>x.I("GrievanceIndex")==slot).ToArray();
            if(!final){
                if(choices.Where(x=>x.S("Action")=="RenounceGrievance").ToArray() is not [var option] ||
                    !option.B("IsAvailable") || option.S("FailureFlags")!="None" ||
                    option.S("GrievanceType")!=kind || option.I("TurnObserved")!=born)return null;
            }else{
                if(choices.Length!=0 || list.Count(x=>x.I("AggrievedEmpireIndex")==me && x.I("LinkedDemandIndex")>=0)!=(kept!=null?1:0))return null;
                remaining=list.Count(x=>x.I("AggrievedEmpireIndex")==me && x.S("Status")=="Active" && x.I("LinkedDemandIndex")<0);
                otherRows=list.Length-remaining-(kept!=null?1:0);
            }
        }
        return new(first,scale,peer,slot,born,duration,remaining,otherRows,money,expiry,mine,theirs){Kept=kept,RetainedMoney=separate,RefusedTreaty=refusal,EnemyAlliance=ally};
    }

    static string RenunciationReceipt(RenouncedClaim f){
        string funds=Number(f.Money),mine=Number(f.Mine),other=Number(f.Theirs);
        string empty=f.Remaining==0?" The `grievance` tool unmounts dynamically until a new active grievance arises.":"";
        string kind=f.EnemyAlliance?"AlliedWithMyEnemy":f.RefusedTreaty?"RefusedMyTreaty":f.Kept==null && f.RetainedMoney==null?"NotJoiningWar":"FollowingADifferentReligion";
        string gain=f.Kept==null && f.RetainedMoney==null?"DiplomaticAction":"ForceReligion";
        int linked=f.Kept==null?0:1;
        return $"SUCCESS: Grievance `{f.Slot}` (`RenounceGrievance`, Type=`{kind}`, Created=T{f.Born}, Gain=`{gain}`) against Empire #{f.Peer}."+
            $" Active -> Renounced. ActiveOwnGrievances=`{f.Remaining}` ({linked} linked, {f.OtherRows} renounced/inactive or non-own records)."+empty+
            $" Treasury Money `{funds}` -> `{funds}` (observed delta `0`)."+
            $" Prior `ObsoleteGain={Number(f.Expiry)}` Money is the expiry/obsolescence figure (distinct from active renounce payout)."+
            $" | WarSupport(E{f.Peer}): Mine=`{mine} -> {mine}`, Theirs=`{other} -> {other}`";
    }

    void CheckRenouncedClaim(ActionWitness w){
        var f=ReadRenouncedClaim(w);
        CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,"Grievance.Renounced","confirmed",f==null?"":"confirmed",
            f==null?"UnboundRenunciation":null);
        if(f==null)return;
        string body=ActionBody(w.Body,w.Before,w.After,w.Seat);
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,"Grievance.RenunciationReceipt","shown",
            body==RenunciationReceipt(f)?"shown":"",w.Delivery);
    }

    static TargetAssessment RenouncedClaimTarget(ActionWitness w,SimulationWitness a,SimulationWitness b){
        if(ReadRenouncedClaim(w) is not {} f || !WitnessPair(a,b,w.T,w.Seat,f.Start,w.Frame) || a.Scale!=f.Scale)
            return Unread("RenunciationNotBound");
        if(f.Kept!=null)return KeptDemandContext(w,a,b,f);
        if(f.RetainedMoney!=null)return SeparateDemandTarget(w,a,b,f,f.RetainedMoney);
        foreach(var sample in new[]{a,b}){
            var sim=sample.Actual;
            if(sample.Snapshot.I("TermReadback")!=1 || sim.I("TermReadback")!=1 ||
                sample.Snapshot.I("EconomicReadback")!=1 || sim.I("EconomicReadback")!=1 ||
                !HasRows(sim,"OutgoingDemands") || NativeDecimal(sim.At("Balances.Money"),sample.Scale) is not decimal amount)
                return Unread("NoRenunciationContext");
            if(sim.List("OutgoingDemands").Any() || amount!=f.Money)return Observed(false,"MoneyOrOutboundConflict");
        }
        if(f.EnemyAlliance)return new("ContextOnly","StableOwnMoneyAndNoDemandsOnly");
        if(f.RefusedTreaty)return RefusalReadback(w,a,b,f);
        if(new[]{a,b}.All(sample=>sample.Snapshot.P("OwnGrievanceReadback").ValueKind==JsonValueKind.Undefined &&
                                     sample.Actual.P("OwnGrievanceReadback").ValueKind==JsonValueKind.Undefined &&
                                     sample.Actual.P("OwnGrievances").ValueKind==JsonValueKind.Undefined))
            return new("ContextOnly","SameMoneyAndEmptyDemandsNoGrievanceRows");
        foreach(var sample in new[]{a,b}){
            var sim=sample.Actual;
            if(sample.Snapshot.I("OwnGrievanceReadback")!=1 || sim.I("OwnGrievanceReadback")!=1 ||
                !HasRows(sim,"OwnGrievances") || sim.List("OwnGrievances").Where(g=>g.I("Slot")==f.Slot).ToArray() is not [var g])
                return Unread("NoScopedOwnGrievance");
            if(g.I("Viewer")!=w.Seat || g.I("Peer")!=f.Peer || g.I("Observed")!=f.Born || g.I("Duration")!=f.Duration ||
                g.S("Kind")!="NotJoiningWar" || g.S("Gain")!="DiplomaticAction" || g.P("Demand").D()!=-1 ||
                g.P("Superseded").ValueKind!=JsonValueKind.False ||
                g.P("Renounced").ValueKind!=(sample.Frame==f.Start?JsonValueKind.False:JsonValueKind.True))
                return Observed(false,"OwnGrievanceChangedOrNotRenounced");
        }
        return Observed(true,"OwnGrievanceRenouncedWithNoLinkedDemand");
    }
}
