using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static int ContactSchema(J r)
    {
        bool tagged=r.P("ContactReadback").ValueKind!=JsonValueKind.Undefined;
        if(tagged && (r.I("ContactReadback")!=1 || BilateralVersion(r)!=1))return -1;
        foreach(var seat in r.List("Seats")){
            J sim=seat.P("Simulation");
            if(!sim.Known())continue;
            if(tagged ? sim.I("ContactReadback")!=1 || sim.I("BilateralReadback")!=1 :
                sim.P("ContactReadback").ValueKind!=JsonValueKind.Undefined ||
                sim.P("Contacts").ValueKind!=JsonValueKind.Undefined)return -1;
        }
        return tagged?1:0;
    }

    static readonly string[] MeetingTracks=["Military","Economical","Cultural","Information"];
    static bool MeetingOptions(J r,bool full,int turn)
    {
        string state=full?"Peace":"PartialyKnown";
        if(r.P("IsFullyKnown").ValueKind!=(full?JsonValueKind.True:JsonValueKind.False) ||
            !r.B("OtherIsAlive") || r.P("IsAtWar").ValueKind!=JsonValueKind.False ||
            r.S("DiplomaticState")!=state || r.At("Conflict.EffectiveState").Value()!=state ||
            r.I("TurnWhenStateBegun")<0 || r.I("TurnWhenStateBegun")>turn || full && r.I("TurnWhenStateBegun")!=turn ||
            r.List("AvailableActions").Where(x=>x.S("Action")=="IntroduceYourself").Take(2).ToArray() is not [var action] ||
            action.S("DestinationState")!="Peace")return false;
        if(!full)return action.B("IsAvailable") && action.B("CanAfford") && action.S("FailureFlags")=="None" &&
            !r.P("CurrentLevels").Known() && string.IsNullOrEmpty(r.S("ActiveAgreements"));
        if(action.P("IsAvailable").ValueKind!=JsonValueKind.False || action.S("FailureFlags")!="WrongDiplomaticAction")return false;
        var text=r.S("ActiveAgreements");
        if(text.Length>640 || text.Any(char.IsControl))return false;
        if(text.Length>1 && text[0]==39 && text[^1]==39)text=text[1..^1];
        var names=MeetingTracks.Select(k=>r.P("CurrentLevels").S(k)).ToArray();
        return names.All(MemoryName) && names.Distinct().Count()==names.Length &&
            names.Order(StringComparer.Ordinal).SequenceEqual(text.Split(',',StringSplitOptions.TrimEntries).Order(StringComparer.Ordinal));
    }

    static bool MeetingTransition(ActionWitness w,int peer)
    {
        if(w.Kind!="diplomatic_action" || w.Order!="OrderDiplomaticAction" || w.T<=0 || w.Seat<0 || peer<0 || peer==w.Seat ||
            !SuccessfulOrder(w.Primary) || w.Primary.S("OrderType")!=w.Order || w.Primary.S("ActionType")!=w.Kind ||
            w.Parameters.S("action")!="IntroduceYourself" || w.Args.S("action")!="IntroduceYourself" ||
            w.Args.I("empireId")!=peer || w.Parameters.S("otherEmpireIndex")!=peer.ToString() ||
            !UniqueKeys(w.Parameters) || !UniqueKeys(w.Args) || w.Parameters.EnumerateObject().Count()!=2 ||
            w.Args.EnumerateObject().Count()!=2)return false;
        var a=w.Before.P("Meta");var b=w.After.P("Meta");
        if(a.I("SandboxFrame")<0 || w.Frame<=a.I("SandboxFrame") || w.Frame!=b.I("SandboxFrame") ||
            a.I("SeatObservationSequence")<=0 || b.I("SeatObservationSequence")<=a.I("SeatObservationSequence") ||
            new[]{"GameId","LoadId","BridgeVersion"}.Any(k=>a.S(k)=="" || a.S(k)!=b.S(k)) ||
            a.I("NumberOfMajorEmpires")!=b.I("NumberOfMajorEmpires"))return false;
        foreach(var v in new[]{w.Before,w.After}){
            J m=v.P("Meta");
            if(m.I("Turn")!=w.T || m.I("EmpireIndex")!=w.Seat || !m.B("IsAlive") || peer>=m.I("NumberOfMajorEmpires") ||
                w.Seat>=m.I("NumberOfMajorEmpires") || m.List("KnownFameStandings").Count(x=>x.I("EmpireIndex")==peer)!=1 ||
                !HasRows(v,"UnavailableSections") || v.List("UnavailableSections").Any())return false;
        }
        return MeetingOptions(Peer(w.Before,w.Seat,peer),false,w.T) && MeetingOptions(Peer(w.After,w.Seat,peer),true,w.T);
    }

    static string MeetingSuffix(J relation,int peer)
    {
        var active=string.Join(", ",MeetingTracks.Select(k=>relation.P("CurrentLevels").S(k)));
        return $" Full contact with E{peer} confirmed. Active agreements [{active}]. Read view_panel(tab=\"diplomacy\",targetId=\"{peer}\") for their lookup names.";
    }

    static string ContactResult(SimulationWitness w,int peer,string state)
    {
        var raw=w.Actual;
        if(raw.I("ContactReadback")!=1 || !HasRows(raw,"Contacts"))return "Unavailable";
        var rows=raw.List("Contacts").ToArray();
        if(rows.Any(x=>x.I("Viewer")!=w.Viewer || x.I("Peer")<0 || x.I("Peer")==w.Viewer || x.I("Peer")>=4 ||
            x.I("Updated")<0 || x.I("Updated")>raw.I("Frame") || x.S("Visible") is not ("PartialyKnown" or "Peace") ||
            x.P("Agrees").ValueKind is not (JsonValueKind.True or JsonValueKind.False)) ||
            rows.Select(x=>x.I("Peer")).Distinct().Count()!=rows.Length)return "Unavailable";
        var found=rows.SingleOrDefault(t=>t.I("Peer")==peer);
        if(!found.Known())return "Unavailable";
        return found.B("Agrees") && found.S("Visible")==state?"Match":"Mismatch";
    }

    static TargetAssessment ContactTransition(ActionWitness w,SimulationWitness a,SimulationWitness b,int peer)
    {
        if(!MeetingTransition(w,peer) || !WitnessPair(a,b,w.T,w.Seat,w.Before.P("Meta").I("SandboxFrame"),w.Frame))
            return Unread("NoBoundContactChange");
        if(!HasRows(a.Actual,"Partners") || !HasRows(b.Actual,"Partners") ||
            b.Actual.List("Partners").Where(x=>x.I("Peer")==peer).Take(2).ToArray() is not [var active])return Unread("NoContactReadout");
        var after=Peer(w.After,w.Seat,peer);
        if(a.Actual.List("Partners").Any(x=>x.I("Peer")==peer) || !SameContact(active,after,w.Seat,peer) ||
            active.S("State")!="Peace" || active.I("Since")!=w.T ||
            MeetingTracks.Any(k=>active.P("Levels").S(k)!=after.P("CurrentLevels").S(k)))return Observed(false,"ContactOrTermsDiffer");
        if(a.Actual.I("ContactReadback")!=1 || b.Actual.I("ContactReadback")!=1)
            return new("ContextOnly","NativePeaceWithoutPartialBaseline");
        string early=ContactResult(a,peer,"PartialyKnown"),late=ContactResult(b,peer,"Peace");
        if(early=="Mismatch" || late=="Mismatch")return Observed(false,"InconsistentContact");
        return early=="Match" && late=="Match"?Observed(true,"ContactToPeaceAndInitialTerms"):Unread("NoMatchingContactPair");
    }
}
