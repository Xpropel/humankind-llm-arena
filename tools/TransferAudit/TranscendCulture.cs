using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // This operation selects the CURRENT culture for a later resolution.
    // A same-name faction or a gallery era alone cannot witness an era advance.
    static bool ConfirmedTranscend(ActionWitness w)=>
        w.Kind=="transcend_culture" && w.Parameters.S("confirm")=="true";

    static bool TranscendSelection(ActionWitness w)
    {
        var a=w.Before.P("Meta");var b=w.After.P("Meta");var id=w.Parameters.S("factionName");
        if(!ConfirmedTranscend(w) || w.Order!="OrderChangeFaction" || !WholeObject(w.Parameters,2) ||
            !WholeObject(w.Args,2) || !w.Args.B("transcend") || w.Args.P("defer").ValueKind!=JsonValueKind.False ||
            id.Length is <1 or >128 || !id.All(c=>char.IsAsciiLetterOrDigit(c) || c=='_') ||
            !SuccessfulOrder(w.Primary) || w.Primary.S("ActionId")=="" || w.Primary.S("ActionType")!=w.Kind ||
            w.Primary.S("OrderType")!=w.Order || w.Primary.I("OutcomeKind")!=1 ||
            !Version.TryParse(a.S("BridgeVersion"),out var version) || version<new Version(0,6,20) ||
            a.S("BridgeVersion")!=b.S("BridgeVersion") || a.S("GameId")=="" || a.S("GameId")!=b.S("GameId") ||
            a.S("LoadId")=="" || a.S("LoadId")!=b.S("LoadId") || !PositiveId(a.P("EmpireGuid").Value()) ||
            b.P("EmpireGuid").Value()!=a.P("EmpireGuid").Value() || a.I("SandboxFrame")<0 ||
            b.I("SandboxFrame")!=w.Frame || b.I("SandboxFrame")<=a.I("SandboxFrame") ||
            a.I("SeatObservationSequence")<1 || b.I("SeatObservationSequence")<=a.I("SeatObservationSequence") ||
            !(Stamp(a,"CapturedAtUtc")<Stamp(b,"CapturedAtUtc")) ||
            a.I("WorldWidth")<=0 || a.I("WorldWidth")!=b.I("WorldWidth") ||
            a.I("WorldHeight")<=0 || a.I("WorldHeight")!=b.I("WorldHeight") ||
            a.I("NumberOfMajorEmpires")!=b.I("NumberOfMajorEmpires"))return false;
        bool At(J v,bool selected){
            var m=v.P("Meta");var e=v.P("EraAndCulture");var c=e.P("NextFactionChoice");
            bool Flag(J row,string k)=>IsReadyFlag(row,k) && row.B(k)==selected;
            bool Name(J row)=>row.P("NextFactionName").ValueKind==JsonValueKind.String &&
                row.S("NextFactionName")== (selected?id:"");
            return m.I("Turn")==w.T && m.I("EmpireIndex")==w.Seat && m.I("NumberOfMajorEmpires")>w.Seat &&
                m.B("IsAlive") && !m.P("WorldSeed").Known() && HasRows(v,"UnavailableSections") &&
                !v.List("UnavailableSections").Any() && e.S("CurrentFactionName")==id && e.I("CurrentEraIndex")>=0 &&
                Name(e) && Name(c) && Flag(e,"HasChosenNextFaction") && Flag(e,"IsNextFactionConfirmed") &&
                Flag(c,"IsChosen") && Flag(c,"IsConfirmed");
        }
        var old=w.Before.P("EraAndCulture");
        return At(w.Before,false) && At(w.After,true) &&
            old.I("CurrentEraIndex")==w.After.P("EraAndCulture").I("CurrentEraIndex") &&
            old.B("IsNextEraUnlocked") && old.B("HasNextFactionCatalog") &&
            old.List("NextEraCultureOptions").Where(x=>x.S("FactionName").Same(id)).Take(2).ToArray() is [var choice] &&
            choice.S("FactionName")==id && choice.S("Status")=="Unlocked" && choice.B("IsAvailable");
    }

    static string TranscendFeedback(ActionWitness w,J tool)
    {
        if(w.Delivery!=null)return w.Delivery;
        if(VerifiedBody(tool.P("Delivery"),w.Body)!=w.Body)return "UnboundBody";
        var e=w.After.P("EraAndCulture");var tech=w.After.P("Technology");
        if(!HasRows(tech,"AllTechnologies") || tech.List("AllTechnologies").Any(x=>x.S("State")=="" ||
            x.S("State")=="LockedByEra" && x.I("EraIndex")<0))return "UnknownEraLocks";
        var groups=tech.List("AllTechnologies").Where(x=>x.S("State")=="LockedByEra")
            .GroupBy(x=>x.I("EraIndex")).OrderBy(g=>g.Key)
            .Select(g=>FormattableString.Invariant($"era:{g.Key} ({g.Count()})")).ToArray();
        string text=FormattableString.Invariant($"CurrentEra={e.I("CurrentEraIndex")} | CurrentCulture={e.S("CurrentFactionName")} | SelectedCulture={e.S("NextFactionName")} | IsConfirmed=True.")+
            " Recheck your culture and research tree after turn resolution.";
        if(groups.Length!=0)text+=" LockedByEra now in "+string.Join(", ",groups)+
            ". These entries cannot be queued while locked. Inspect the current state in the research panel.";
        return w.Primary.S("VerificationMessage")==text && w.Body=="SUCCESS: "+text?"Match":"UnboundTranscendText";
    }

    void CheckTranscend(ActionWitness w,J tool)
    {
        // One order in this tool, even if adjacent tools in the same call posted orders.
        bool bound=TranscendSelection(w) && DraftCancellationClock(tool,w.Before,w.After) &&
            orders.Where(x=>x.I("Turn")==w.T && x.I("EmpireIndex")==w.Seat && x.I("SubPhaseIndex")==w.Phase &&
                x.I("Round")==w.Round && x.S("ToolCallId")==tool.S("ToolCallId") &&
                x.S("ReceiptId")==tool.S("ReceiptId")).Take(2).ToArray() is [var row] &&
            OwnSingleActionBound(w,row,tool,0,1,"advance_era") && SuccessfulOrder(row);
        CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,"transcend_culture.ConfirmedPendingResolution",
            "bound",bound?"bound":"",bound?null:"UnboundTranscendSelection");
        if(!bound)return;
        string state=TranscendFeedback(w,tool);
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,"transcend_culture.ChoiceCurrentEraAndLocks",
            "exact",state=="Match"?"exact":"",state);
    }

    TargetAssessment TranscendTarget(ActionWitness w,SimulationWitness a,SimulationWitness b,Check[] rows)
    {
        if(rows.Where(x=>x.Stage=="GameEffect").ToArray() is not [var effect] || effect.Status!="Match" ||
            effect.Key!="transcend_culture.ConfirmedPendingResolution" || effect.Turn!=w.T ||
            effect.Seat!=w.Seat || effect.Round!=w.Round || effect.Frame!=w.Frame || !TranscendSelection(w))
            return Unread("UnboundTranscendSelection");
        bool? Reading(SimulationWitness s,J v){
            var snap=s.Snapshot;var m=v.P("Meta");var e=v.P("EraAndCulture");int rev=snap.I("Revision");
            if(!revisions.TryGetValue((w.T,s.Frame),out var group) || rev<0 || rev>=group.Count ||
                RevisionFor(group,Stamp(m,"CapturedAtUtc"))!=rev || group[rev].GetRawText()!=snap.GetRawText() ||
                !ImportWitnessAt(w,s,v) || snap.I("Tiles")!=(long)s.Width*s.Height ||
                snap.I("CommandReadback")!=1 || s.Actual.I("CommandReadback")!=1 ||
                snap.List("Seats").Where(x=>x.I("Seat")==w.Seat).Take(2).ToArray() is not [var self] ||
                !self.B("IsAlive") || !IsReadyFlag(self,"HasChosenNextFaction") || self.I("Era")<0 ||
                self.S("Faction")=="")return null;
            var p=s.Actual.P("Progression");
            if(p.I("Era")<0 || p.S("Current")=="" || p.P("Next").ValueKind!=JsonValueKind.String ||
                !IsReadyFlag(p,"Confirmed"))return null;
            return CultureStatus(p,e) && self.I("Era")==p.I("Era") && self.S("Faction")==p.S("Current") &&
                self.B("HasChosenNextFaction")==e.B("HasChosenNextFaction");
        }
        if(!WitnessPair(a,b,w.T,w.Seat,w.Before.P("Meta").I("SandboxFrame"),w.Frame) ||
            !(Stamp(w.Before.P("Meta"),"CapturedAtUtc")<Stamp(b.Snapshot,"BeganUtc")) ||
            Reading(a,w.Before) is not bool first || Reading(b,w.After) is not bool last)
            return Unread("NoAsOfTranscendPair");
        if(!first || !last)return Observed(false,"TranscendChoiceConflict");
        return Observed(PendingFaction(w.Kind,w.Parameters,a.Actual.P("Progression"),b.Actual.P("Progression")).State=="Match",
            "TranscendConfirmedPendingResolution");
    }
}
