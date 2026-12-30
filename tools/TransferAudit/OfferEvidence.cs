using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // The text is reconstructed from the actor's observations. A counter line
    // never stands in for a debit, and a proposal is not a signed agreement.
    static bool OfferEvidence(ActionWitness w,J tool,J earlier,ReviewedOfferFacts f,out bool expanded)
    {
        expanded=false;
        var a=w.Before.P("Meta");var b=earlier.P("Meta");
        if(!UniqueKeys(b) || !HasRows(earlier,"UnavailableSections") || earlier.List("UnavailableSections").Any() ||
           !b.B("IsAlive") || b.P("WorldSeed").Known() || b.I("SandboxFrame")<0 || b.I("SandboxFrame")>=a.I("SandboxFrame") ||
           b.I("SeatObservationSequence")<=0 || b.I("SeatObservationSequence")>=a.I("SeatObservationSequence") ||
           !(Stamp(a,"CapturedAtUtc")>Stamp(b,"CapturedAtUtc")) ||
           new[]{"EmpireGuid","EmpireIndex","Turn","GameId","LoadId","NumberOfMajorEmpires","WorldWidth",
            "WorldHeight","WorldWrap","BridgeVersion"}.Any(k=>!SameData(a.P(k),b.P(k))) ||
           !OfferFunds(earlier,out decimal firstCash,out decimal firstInfluence) || firstInfluence!=f.Influence)return false;
        string lead,tail="";
        if(f.Treaty || f.Sent){
            if(firstCash==f.Funds)return false;
            lead="- **Updated this turn** Money="+Number(f.Funds);
            if(f.Treaty){
                if(OwnQueueForecast(w.Before,w.T,w.Seat,a.I("SandboxFrame"),f.Funds) is not {Length:>0} price ||
                   !OfferForecastRows(w))return false;
                lead+="\n"+price;
            }else tail="\n- **Updated this turn** Influence="+Number(f.FinalInfluence);
        }else if(firstCash!=f.Funds || !MoveInboxStep(earlier,w.Before,w.After,w.Seat,w.T,out lead))return false;
        if(tool.S("StateDiffSummary")!=lead.Split('\n',2)[0])return false;
        lead+="\n\n";
        var d=tool.P("Delivery");string main=w.Primary.S("VerificationMessage");
        if(w.Delivery!=null || !UniqueKeys(d) || !UpperDigest(d.S("BodySha256")) || VerifiedBody(d,w.Body)!=w.Body ||
           d.I("BodyChars")!=w.Body.Length || d.P("ReadAlert").Known() || d.P("PanelAlert").Known() ||
           d.P("MovementAlert").Known() || w.Body.Contains('\r') || w.Body!=lead+"SUCCESS: "+main+tail ||
           !EnvelopeNotice(lead,true) || tail!="" && !EnvelopeNotice(tail,false))return false;
        var tag=d.P("OrderText");
        if(main==f.Original)return tag.ValueKind==JsonValueKind.Undefined;
        if(main!=f.Detailed || !UniqueKeys(tag) || tag.I("Schema")!=1 || tag.S("Action")!="diplomatic_action" ||
           tag.EnumerateObject().Any(x=>x.Name is not ("Schema" or "Action" or "Leading" or "Reply" or "Trailing")))return false;
        static bool Exact(J slot,string value)=>WholeObject(slot,2) && slot.I("Chars")==value.Length &&
            slot.S("Sha256")==Digest(value);
        if(!Exact(tag.P("Leading"),lead) || !Exact(tag.P("Reply"),"SUCCESS: "+main) ||
           (tail==""?tag.P("Trailing").Known():!Exact(tag.P("Trailing"),tail)))return false;
        expanded=true;
        return true;
    }

    // The preceding queue item and this action use one archived player
    // observation. Do not count it as a second, earlier or native reading.
    static bool SameQueueObservation(J prior,J pre)
    {
        return prior.I("Seq")>0 && (long)prior.I("Seq")+1==pre.I("Seq") && prior.S("Stage")=="post_accept" &&
            prior.S("ToolName")=="city_queue" && prior.S("ActionType")=="reorder_construction" &&
            !string.IsNullOrWhiteSpace(prior.S("ActionId")) && prior.S("ActionId")!=pre.S("ActionId") &&
            prior.I("SandboxFrame")==pre.I("SandboxFrame") && !string.IsNullOrWhiteSpace(prior.S("RelativePath")) &&
            prior.S("RelativePath")==pre.S("RelativePath") && prior.S("Sha256").Same(pre.S("Sha256"));
    }

    // This renderer had no pre-action notice. Compare the entire signed
    // proposal plus its one influence notice. A previous tool's frame or
    // another tool's round footer cannot supply any part of this receipt.
    static bool PlainMilitaryOffer(ActionWitness w,J tool,ReviewedOfferFacts f,SimulationWitness last)
    {
        var d=tool.P("Delivery");
        if(!f.Sent || f.Treaty || f.Action!="ProposeMilitaryAgreement" || f.Proposed!=w.T ||
           w.Delivery!=null || w.ExactReceiver<=tool.I("ProviderCallSequence") ||
           !(Stamp(last.Snapshot,"BeganUtc")>Stamp(w.Before.P("Meta"),"CapturedAtUtc")) ||
           new[]{w.Before,w.After}.Any(v=>Peer(v,w.Seat,f.Peer).At("Conflict.Treaty").ValueKind!=JsonValueKind.Null) ||
           w.Primary.S("VerificationMessage")!=f.Detailed || f.Original==f.Detailed ||
           !UniqueKeys(d) || d.P("OrderText").ValueKind!=JsonValueKind.Undefined ||
           d.P("ReadAlert").Known() || d.P("PanelAlert").Known() || d.P("MovementAlert").Known() ||
           !UpperDigest(d.S("BodySha256")) || d.I("BodyChars")!=w.Body.Length || VerifiedBody(d,w.Body)!=w.Body ||
           tool.S("StateDiffSummary")!=FirstAlertLine(w.Body))return false;
        string tail="\n- **Updated this turn** Influence="+Number(f.FinalInfluence);
        return EnvelopeNotice(tail,false) && w.Body=="SUCCESS: "+f.Detailed+tail;
    }

    static bool OfferForecastRows(ActionWitness w)
    {
        var ids=new HashSet<ulong>();
        if(!HasRows(w.Before,"Settlements"))return false;
        foreach(var city in w.Before.List("Settlements")){
            if(!UniqueKeys(city) || city.P("SettlementGuid").ValueKind!=JsonValueKind.Number ||
               !city.P("SettlementGuid").TryGetUInt64(out var id) || id==0 || !ids.Add(id) ||
               city.P("OwnerEmpireIndex").Known() && city.I("OwnerEmpireIndex")!=w.Seat ||
               string.IsNullOrEmpty(city.S("Status")))return false;
            if(city.S("Status")!="City")continue;
            if(!city.B("IsAbleToProduce") || OrderedState(w.Before,w.T,w.Seat,id.ToString()) is not {Rows.Length:>0} q ||
               q.Rows[0].P("ConstructionId").ValueKind!=JsonValueKind.Number ||
               q.Rows[0].S("Category") is "" or "EmpireWideConstructionParticipation" ||
               q.Rows[0].S("FailureFlags")!="None" || q.Rows[0].At("Presentation.Frozen").ValueKind!=JsonValueKind.False ||
               q.Rows[0].At("Presentation.FailureFlags").Value()!="None" || !q.Rows[0].P("Presentation").B("MoneyAllowed"))return false;
        }
        return true;
    }

    static bool OfferNative(ActionWitness w,ReviewedOfferFacts f,SimulationWitness first,SimulationWitness last)
    {
        if(!WitnessPair(first,last,w.T,w.Seat,w.Before.P("Meta").I("SandboxFrame"),w.Frame) || first.Scale!=1000 ||
           first.Snapshot.I("Process")<=0 || first.Snapshot.I("Process")!=last.Snapshot.I("Process") ||
           string.IsNullOrWhiteSpace(first.Snapshot.S("Token")) || first.Snapshot.S("Token")!=last.Snapshot.S("Token"))return false;
        int updated=-1;
        foreach(var (s,post) in new[]{(first,false),(last,true)}){
            var v=post?w.After:w.Before;var m=v.P("Meta");var root=s.Snapshot;var sim=s.Actual;
            if(s.Width!=m.I("WorldWidth") || s.Height!=m.I("WorldHeight") ||
               root.S("Game")!=m.S("GameId") || root.S("Load")!=m.S("LoadId") || root.I("Turn")!=w.T ||
               root.I("Version")!=1 || root.I("DetailSchema")!=3 || root.I("One")!=s.Scale ||
               root.I("Tiles")!=(long)s.Width*s.Height || root.I("Frame")!=s.Frame || root.I("Revision")<0 ||
               !(Stamp(root,"BeganUtc")<=Stamp(root,"Utc")) || !(Stamp(root,"Utc")<=Stamp(m,"CapturedAtUtc")) ||
               post && !(Stamp(first.Snapshot,"Utc")<Stamp(root,"BeganUtc")) ||
               root.List("Seats").Where(z=>z.I("Seat")==w.Seat).Take(2).ToArray() is not [var self] ||
               !self.B("IsAlive") || !self.P("Simulation").Known() || !sim.Known() ||
               Digest(self.P("Simulation").GetRawText())!=s.NativeSha256 || Digest(sim.GetRawText())!=s.NativeSha256 ||
               new[]{"EconomicReadback","BilateralReadback"}.Any(k=>sim.I(k)!=1 || root.I(k)!=1) ||
               !UniqueKeys(sim.P("Balances")) || NativeDecimal(sim.At("Balances.Money"),s.Scale)!=f.Funds ||
               NativeDecimal(sim.At("Balances.Influence"),s.Scale)!=(post?f.FinalInfluence:f.Influence) ||
               !UniqueKeys(sim.P("Partners")) || sim.List("Partners").Where(x=>x.I("Peer")==f.Peer).Take(2).ToArray() is not [var rel] ||
               rel.I("Viewer")!=w.Seat || rel.S("State")!="Peace" || rel.I("Since")!=f.Since ||
               rel.I("Updated")<=updated || rel.I("Updated")>sim.I("Frame") || post && rel.I("Updated")<=first.Frame)return false;
            updated=rel.I("Updated");
            string key=f.Treaty?"Treaty":"Agreement";
            var shown=Peer(v,w.Seat,f.Peer);var offer=rel.P(key);
            if(!SameContact(rel,shown,w.Seat,f.Peer) || !ActiveTerms(offer,shown.P("Conflict").P(key),w.Seat,f.Peer,w.T,!f.Treaty) ||
               !f.Treaty && rel.At("Levels.Military").Value()!="Skirmish")return false;
            if(!f.Sent || post){
                if(offer.P("Bribe").ValueKind!=JsonValueKind.Number || !offer.P("Bribe").TryGetInt32(out int raw) ||
                   raw!=f.Amount*s.Scale)return false;
            }else if(offer.ValueKind!=JsonValueKind.Null)return false;
        }
        return true;
    }
}
