using System.Globalization;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // A released reservation has no completed tile or project. Keep the
    // player's two observations, the native record and delivery independent.
    const string ReleaseWonder="unclaim_wonder",ReleaseOrder="OrderUnclaimArtificialWonder";
    const string ReleaseObservation="unclaim_wonder.OwnReservationCleared";
    sealed record ReleasedClaim(string Name,int Era,decimal Influence,decimal Money,decimal Fame,decimal Prior,decimal Current);

    static ReleasedClaim? ReadReleasedClaim(ActionWitness w)
    {
        var a=w.Before;var b=w.After;var m=a.P("Meta");var n=b.P("Meta");var ticket=w.Primary;
        string name=w.Parameters.S("wonderName");
        if(w.Kind!=ReleaseWonder || w.Order!=ReleaseOrder || w.T<1 || w.Seat<0 || w.Phase!=1 || w.Round<1 ||
            !WholeObject(w.Parameters,1) || !WholeObject(w.Args,2) || w.Args.S("op")!=ReleaseWonder || w.Args.S("item")!=name ||
            !name.StartsWith(WonderPrefix,StringComparison.Ordinal) || name.Length>160 || !MemoryName(name) ||
            !UniqueKeys(ticket) || ticket.S("ActionId")=="" || ticket.S("ActionType")!=w.Kind ||
            ticket.S("OrderType")!=w.Order || ticket.I("OutcomeKind")!=1 || !SuccessfulOrder(ticket) ||
            m.S("GameId")=="" || m.S("LoadId")=="" || m.S("GameId")!=n.S("GameId") || m.S("LoadId")!=n.S("LoadId") ||
            JoinedNumber(m.P("EmpireGuid")) is not {Length:>0} empire ||
            JoinedNumber(n.P("EmpireGuid"))!=empire ||
            m.I("SandboxFrame")<0 || n.I("SandboxFrame")!=w.Frame || m.I("SandboxFrame")>=w.Frame ||
            m.I("SeatObservationSequence")<=0 || m.I("SeatObservationSequence")>=n.I("SeatObservationSequence") ||
            Stamp(m,"CapturedAtUtc") is not {} first || Stamp(n,"CapturedAtUtc") is not {} last || first>=last ||
            m.P("OwnFameExact").D() is not decimal fame || n.P("OwnFameExact").D()!=fame ||
            PlayerCash(a) is not decimal cash || PlayerCash(b)!=cash || cash<0)return null;
        int era=a.P("EraAndCulture").I("CurrentEraIndex");
        J Card(J v,bool claimed)
        {
            var meta=v.P("Meta");var menu=v.P("WondersAndProjects");
            if(!UniqueKeys(v) || !UniqueKeys(meta) || !UniqueKeys(menu) || !UniqueKeys(v.P("Economy")) ||
               meta.S("BridgeVersion")!="0.6.20" || !meta.B("IsAlive") || meta.P("WorldSeed").Known() ||
               meta.I("EmpireIndex")!=w.Seat || meta.I("Turn")!=w.T || meta.I("NumberOfMajorEmpires")!=m.I("NumberOfMajorEmpires") ||
               meta.I("NumberOfMajorEmpires")<=w.Seat || v.P("EraAndCulture").I("CurrentEraIndex")!=era || era<0 ||
               !HasRows(v,"UnavailableSections") || v.List("UnavailableSections").Any() ||
               !HasRows(menu,"ArtificialWonders") || !HasRows(menu,"EmpireWideConstructions") ||
               menu.List("EmpireWideConstructions").Any(z=>!UniqueKeys(z) ||
                 string.Equals(z.S("DefinitionName"),name,StringComparison.OrdinalIgnoreCase)))return default;
            var cards=menu.List("ArtificialWonders").ToArray();
            if(cards.Any(q=>!UniqueKeys(q) || !MemoryName(q.S("DefinitionName"))) ||
               cards.Select(q=>q.S("DefinitionName")).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=cards.Length ||
               cards.Where(q=>q.S("DefinitionName")==name).ToArray() is not [var row] ||
               !row.B("ClaimCheckKnown") || !IsReadyFlag(row,"CanClaimNow") || !IsReadyFlag(row,"CanUnclaimNow") ||
               !IsReadyFlag(row,"UnclaimAvailabilityKnown") || !IsReadyFlag(row,"IsClaimedByViewer") ||
               row.B("IsClaimedByViewer")!=claimed || row.B("CanUnclaimNow")!=claimed ||
               row.B("UnclaimAvailabilityKnown")!=claimed || row.S("Status")!=(claimed?"Claimed":"Unclaimed") ||
               row.P("IsInConstruction").ValueKind!=JsonValueKind.False || row.P("IsBuilt").ValueKind!=JsonValueKind.False ||
               row.P("PlacementSettlementGuid").D()!=0 || row.I("EraIndex")<0 || row.I("EraIndex")>era ||
               new[]{"BuiltTileIndex","Column","Row"}.Any(k=>row.P(k).D()!=-1) ||
               new[]{"ClaimedByEmpireIndex","ClaimerEmpireIndex","CurrentEmpireIndex"}.Any(k=>
                   claimed?row.P(k).D()!=w.Seat:row.P(k).ValueKind!=JsonValueKind.Null) ||
               (claimed?row.P("EraAtWhichItWasClaimed").D() is not >=0 || row.I("EraAtWhichItWasClaimed")>era :
                    row.P("EraAtWhichItWasClaimed").D()!=-1) ||
               cards.Count(q=>q.B("CanClaimNow"))!=menu.I("ClaimableWondersTotalCount") ||
               menu.P("ClaimInfluenceExact").D() is not decimal quote || quote<=0 ||
               quote!=menu.P("WonderClaimInfluenceThreshold").D() || quote!=row.P("WonderInfluenceThreshold").D() ||
               !MemoryName(row.S("ParticipationDefinitionName")))return default;
            var flags=row.S("ClaimFailureFlags").Split('|');
            if(flags.Contains("ArtificialWonderAlreadyClaimed")!=claimed ||
               claimed && (row.B("CanClaimNow") || row.S("UnclaimFailureFlags")!="None"))return default;
            return row;
        }
        decimal? Held(J v){
            var e=v.P("Economy");var stock=NativeDecimal(e.P("InfluenceStockRaw"),e.I("FixedPointScale"));
            return e.I("FixedPointScale")==1000 && stock==e.P("InfluenceStockExact").D()?stock:null;
        }
        var old=Card(a,true);var now=Card(b,false);
        if(!old.Known() || !now.Known() || old.I("EraIndex")!=now.I("EraIndex") ||
           old.S("ParticipationDefinitionName")!=now.S("ParticipationDefinitionName") ||
           Held(a) is not decimal influence || influence<0 || Held(b)!=influence ||
           old.P("WonderInfluenceThreshold").D() is not decimal prior ||
           now.P("WonderInfluenceThreshold").D() is not decimal current)return null;
        return new(name,old.I("EraAtWhichItWasClaimed"),influence,cash,fame,prior,current);
    }

    static bool ReleasedClaimPacket(ActionWitness w,ReleasedClaim c)
    {
        if(w.Delivery!=null || w.ExactReceiver<=0)return false;
        string amount=c.Influence.ToString("G29",CultureInfo.InvariantCulture);
        string expected=$"Released the claim on {c.Name}. The wonder is unclaimed. Net Influence change 0 ({amount} to {amount}).";
        string text=w.Primary.S("VerificationMessage");
        if(w.Body!="SUCCESS: "+text)return false;
        if(text==expected)return true;
        var old=w.Before.P("WondersAndProjects");var now=w.After.P("WondersAndProjects");
        if(old.I("ClaimableWondersTotalCount")!=0 || now.I("ClaimableWondersTotalCount")!=0 ||
           c.Prior<=c.Current || c.Influence>=c.Current)return false;
        var prior=old.List("ArtificialWonders").Single(x=>x.S("DefinitionName")==c.Name);
        var after=now.List("ArtificialWonders").Single(x=>x.S("DefinitionName")==c.Name);
        if(!prior.S("ClaimFailureFlags").Split('|').Contains("NotEnoughWonderCulturalStock") ||
            after.S("ClaimFailureFlags")!="NotEnoughWonderCulturalStock")return false;
        return text==expected+FormattableString.Invariant($"\nObserved T{w.T} E{w.Seat} F{w.Before.At("Meta.SandboxFrame").GetInt32()} -> F{w.Frame} | Claim threshold {c.Prior:G29} -> {c.Current:G29} Influence. Influence stock unchanged. ClaimableNow=0 at F{w.Frame}.");
    }

    void CheckReleasedClaim(ActionWitness w,J row,J tool,int index,int count)
    {
        var c=ReadReleasedClaim(w);
        bool bound=c!=null && OwnSingleActionBound(w,row,tool,index,count,"city_admin") &&
            DraftCancellationClock(tool,w.Before,w.After) && row.S("ActionId")==tool.S("ToolCallId") &&
            row.S("VerificationMessage")==w.Primary.S("VerificationMessage");
        CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,ReleaseObservation,"bound",bound?"bound":"",
            bound?null:"Unverified");
        if(c==null || !bound)return;
        var proof=tool.P("Delivery");
        bool sent=w.ExactReceiver>tool.I("ProviderCallSequence") && tool.I("ProviderCallSequence")>0 &&
            UniqueKeys(proof) && proof.I("BodyChars")==w.Body.Length &&
            proof.S("BodySha256")==Digest(w.Body) && ReleasedClaimPacket(w,c);
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,w.Kind+".DefinitionAndStock",
            "bound",sent?"bound":"",w.Delivery??(sent?null:"Unverified"));
    }

    static TargetAssessment ReleasedClaimTarget(ActionWitness w,SimulationWitness a,SimulationWitness b,Check[] evidence)
    {
        if(evidence.Where(k=>k.Stage=="GameEffect" && k.Key==ReleaseObservation).ToArray() is not [var row] ||
           row.Status!="Match" || row.Turn!=w.T || row.Seat!=w.Seat || row.Round!=w.Round || row.Frame!=w.Frame ||
           ReadReleasedClaim(w) is not {} claim ||
           !WitnessPair(a,b,w.T,w.Seat,w.Before.P("Meta").I("SandboxFrame"),w.Frame))
            return Unread("NoBoundReleasedClaim");
        bool Verified(SimulationWitness s,J v)
        {
            var f=s.Snapshot;var sim=s.Actual;var m=v.P("Meta");
            return UniqueKeys(f) && UniqueKeys(sim) && s.NativeSha256==Digest(sim.GetRawText()) &&
                f.S("Game")==m.S("GameId") && f.S("Load")==m.S("LoadId") &&
                f.I("Turn")==w.T && f.I("Frame")==s.Frame && f.I("One")==s.Scale && s.Scale==1000 &&
                s.Width==m.I("WorldWidth") && s.Height==m.I("WorldHeight") && (long)s.Width*s.Height==f.I("Tiles") &&
                Stamp(f,"BeganUtc") is {} began && Stamp(f,"Utc") is {} sampled && began<=sampled &&
                Stamp(m,"CapturedAtUtc") is {} viewed && sampled<=viewed &&
                WonderVersion(f)==1 && f.List("Seats").Where(e=>e.I("Seat")==w.Seat).ToArray() is [var slot] &&
                UniqueKeys(slot) && slot.P("Simulation").Known() && slot.P("Simulation").GetRawText()==sim.GetRawText() &&
                sim.I("EconomicReadback")==1 && UniqueKeys(sim.P("Balances")) &&
                NativeDecimal(slot.P("Fame"),s.Scale)==claim.Fame &&
                NativeDecimal(slot.P("InfluenceStock"),s.Scale)==claim.Influence &&
                NativeDecimal(sim.At("Balances.Influence"),s.Scale)==claim.Influence &&
                NativeDecimal(sim.At("Balances.Money"),s.Scale)==claim.Money &&
                OwnReservations(sim.P("PendingWonders"),w.Seat);
        }
        if(!Verified(a,w.Before) || !Verified(b,w.After) ||
           !(Stamp(b.Snapshot,"BeganUtc")>Stamp(w.Before.P("Meta"),"CapturedAtUtc")))
            return Unread("UnboundReleaseLedger");
        var prior=a.Actual.P("PendingWonders").List("Claims").ToArray();
        var after=b.Actual.P("PendingWonders").List("Claims").ToArray();
        bool Selected(J c)=>c.S("Definition")==claim.Name;
        string[] Others(J[] rows)=>rows.Where(c=>!Selected(c)).Select(c=>c.S("Definition")+"/"+c.I("Era"))
            .Order(StringComparer.Ordinal).ToArray();
        // No pending entry by itself cannot distinguish release from placement.
        // Require both the source registration and the absence of an active project.
        string participation=w.Before.P("WondersAndProjects").List("ArtificialWonders")
            .Single(x=>x.S("DefinitionName")==claim.Name).S("ParticipationDefinitionName");
        bool Gone(SimulationWitness source)
        {
            var sim=source.Actual;
            return sim.I("ProjectReadback")==1 && HasRows(sim,"Projects") &&
                sim.List("Projects").All(p=>UniqueKeys(p) && p.P("Observed") is var spot && UniqueKeys(spot) &&
                    spot.B("VerifiedSlot") && spot.P("Seat").D()==w.Seat && spot.P("Tile").D()>=0 &&
                    MemoryName(spot.S("Project")) && MemoryName(spot.S("Participation")) &&
                    !string.Equals(spot.S("Project"),claim.Name,StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(spot.S("Participation"),participation,StringComparison.OrdinalIgnoreCase));
        }
        if(!Gone(a) || !Gone(b))return Unread("ReleaseProjectNotExcluded");
        return Observed(prior.Where(Selected).ToArray() is [var own] && own.I("Era")==claim.Era &&
            !after.Any(Selected) && Others(prior).SequenceEqual(Others(after)),"OwnUnplacedClaimRemovedWithStableTreasury");
    }
}
