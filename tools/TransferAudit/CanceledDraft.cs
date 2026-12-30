using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    // Match the recorder's stage, not the disposition. A post_cancel can exist even after a failed action.
    static bool IsDraftCancel(J order)=>order.S("ActionType")=="configure_surrender_terms" &&
        order.P("Parameters").S("op")=="cancel";
    static bool IsPlainDraftStart(J order){
        var p=order.P("Parameters");
        return order.S("ActionType")=="configure_surrender_terms" && p.S("op")=="propose" &&
            p.S("submit")=="false" && p.S("otherEmpireIndex")!="" && p.EnumerateObject().Count()==3;
    }
    static bool BoundDraftClock(J order,J tool,J before,J after)=>
        !(IsDraftCancel(order) || IsPlainDraftStart(order)) || DraftCancellationClock(tool,before,after);
    static string CompletionStage(J order,string name)=>IsDraftCancel(order)?"post_cancel":
        name is "city_queue" or "research_queue"?"post_accept":"post_settle";
    static J[] BoundCompletionRows(J[] entries,J order,J tool){
        string name=tool.S("ToolName"),stage=CompletionStage(order,name);
        var candidates=entries.Where(x=>x.S("Stage")==stage).ToArray();
        if(stage!="post_cancel" && !IsPlainDraftStart(order))return entries.Any(x=>x.S("Stage")=="post_cancel")?[]:candidates;
        if(entries.Length!=2 || candidates.Length!=1 || entries.Count(x=>x.S("Stage")=="pre_action")!=1 ||
           order.S("Outcome")!="Applied" || !SuccessfulOrder(order) || order.S("OrderType")!="OrderDiplomaticAction" ||
           order.S("ActionId")=="" || name!="surrender_terms" || !tool.B("Succeeded") || tool.I("OrderRows")!=1 ||
           tool.I("VerifiedActions")!=1 || tool.P("PendingVerification").ValueKind!=JsonValueKind.False ||
           tool.S("ToolCallId")=="" || tool.S("ToolCallId")!=order.S("ToolCallId") ||
           tool.S("ReceiptId")=="" || tool.S("ReceiptId")!=order.S("ReceiptId") ||
           tool.I("Turn")!=order.I("Turn") || tool.I("EmpireIndex")!=order.I("EmpireIndex") ||
           tool.I("Round")!=order.I("Round") || tool.I("ProviderCallSequence")<1 ||
           entries.Any(x=>x.S("ToolName")!=name || x.S("ActionId")!=order.S("ActionId") ||
               x.I("Turn")!=order.I("Turn") || x.I("Seat")!=order.I("EmpireIndex") ||
               x.S("ActionType")!=order.S("ActionType") || x.S("Sha256").Length!=64 || !x.S("Sha256").All(char.IsAsciiHexDigit)))
            return [];
        var pre=entries.Single(x=>x.S("Stage")=="pre_action");var post=candidates[0];
        var proof=tool.P("Delivery");
        return pre.I("Seq")>=0 && pre.I("Seq")<post.I("Seq") && pre.I("SandboxFrame")>=0 &&
            pre.I("SandboxFrame")<post.I("SandboxFrame") && !pre.S("Sha256").Same(post.S("Sha256")) &&
            proof.I("Schema")==1 && proof.I("InputFrame")==pre.I("SandboxFrame") &&
            proof.I("ReturnedFrame")==post.I("SandboxFrame")?candidates:[];
    }
    static bool DraftCancellationClock(J tool,J before,J after){
        var d=tool.P("Delivery");
        bool Bound(J view,string side){
            var m=view.P("Meta");
            return d.I(side+"Observation")>0 && d.I(side+"Observation")==m.I("SeatObservationSequence") &&
                d.I(side+"Frame")==m.I("SandboxFrame") && DateTimeOffset.TryParse(d.S(side+"CapturedAtUtc"),
                    CultureInfo.InvariantCulture,DateTimeStyles.RoundtripKind,out var delivery) &&
                DateTimeOffset.TryParse(m.S("CapturedAtUtc"),CultureInfo.InvariantCulture,DateTimeStyles.RoundtripKind,out var capture) &&
                delivery==capture;
        }
        return d.I("Schema")==1 && d.I("InputObservation")<d.I("ReturnedObservation") &&
            d.I("InputFrame")<d.I("ReturnedFrame") && Bound(before,"Input") && Bound(after,"Returned") &&
            Stamp(d,"InputCapturedAtUtc") is {} issued && Stamp(d,"ReturnedCapturedAtUtc")>issued;
    }

    // Recompute the reviewed, player-visible draft with SurrenderBinding.Review's v2 field order.
    // Reject legacy allocator indexes. No offer or incoming-reference values leave this method.
    static string CanceledDraftReview(J p){
        var land=p.List("TerritoryTerms").ToArray();var demands=p.List("DemandTerms").ToArray();
        if(!UniqueKeys(p) || !HasRows(p,"TerritoryTerms") || !HasRows(p,"DemandTerms") ||
            p.S("OfferReference").Length!=64 || !p.S("OfferReference").All(char.IsAsciiHexDigit) ||
            p.P("PoolAllocationIndex").Known() || p.S("Status")!="None" ||
            p.P("ProposedAtTurn").ValueKind!=JsonValueKind.Null || p.P("IsForced").ValueKind!=JsonValueKind.Null ||
            !p.B("ReceivesEdits") || !p.B("IncludedTermsComplete") ||
            land.Any(x=>x.I("TerritoryIndex")<0) || land.Select(x=>x.I("TerritoryIndex")).Distinct().Count()!=land.Length ||
            demands.Any(x=>x.I("DemandIndex")<0 || x.P("IsObsolete").ValueKind!=JsonValueKind.Null) ||
            demands.Select(x=>x.I("DemandIndex")).Distinct().Count()!=demands.Length)return "";
        static string V(J x,string k)=>x.P(k).Value();
        static string Q(J x,string k)=>FloatTag(x.P(k))+"/"+PriceTag(x.P(k+"Exact"));
        var parts=new List<string>{V(p,"WinnerEmpireIndex"),V(p,"LoserEmpireIndex"),V(p,"EmpireToFill"),
            p.S("OfferReference"),"",p.S("Status"),"",p.S("EditorSlot"),V(p,"ReceivesEdits"),V(p,"IncludedTermsComplete"),
            Q(p,"WinnerWarScore"),V(p,"MoneyRetributionIncluded"),
            p.P("MoneyRetributionCount").Known()?V(p,"MoneyRetributionCount"):"?",Q(p,"MoneyRetributionGainPer"),
            Q(p,"MoneyRetributionWarCostPer"),V(p,"SubmissionIncluded"),Q(p,"SubmissionWarCost"),
            Q(p,"OverallDemandCost"),p.S("SubmissionFailureFlags"),V(p,"MustIncludeDemands"),Q(p,"IncludedDemandCost"),
            Q(p,"IncludedTerritoriesCost")};
        foreach(var t in land.OrderBy(x=>x.I("TerritoryIndex")))
            parts.Add("T"+string.Join("/",V(t,"TerritoryIndex"),V(t,"Included"),V(t,"FailureFlags"),V(t,"Connectivity"),
                V(t,"TargetedByDemandCount"),Q(t,"WarCost")));
        if(demands.Length>0)parts.Add("surrender/current-claims/v2");
        foreach(var x in demands.OrderBy(x=>x.I("DemandIndex")))
            parts.Add("D"+string.Join("/",V(x,"DemandIndex"),V(x,"IncomingReference"),V(x,"Included"),"",
                V(x,"NumberOfGrievances"),V(x,"DemandGainType"),V(x,"CurrentStatus"),V(x,"CurrentValidity"),
                PriceTag(x.P("MoneyPerGrievanceExact")),FloatTag(x.P("MoneyPerGrievance")),V(x,"ClaimCreated"),
                V(x,"GrievanceType"),V(x,"TargetTerritoryIndex"),V(x,"TargetGainParamName"),
                PriceTag(x.P("MoneyGainedForObsolescence")),PriceTag(x.P("MoneyAmount")),
                FloatTag(x.P("ConversionGain")),PriceTag(x.P("ConversionGainExact")),Q(x,"WarCostPerGrievance")));
        return Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("|",parts))));
    }

    static bool UnsentDraftRemoved(ActionWitness w){
        int peer=w.Args.I("empireId");var args=w.Args;var p=w.Parameters;
        if(!TermsInputs(w,peer,out var first,out var last) || w.Kind!="configure_surrender_terms" ||
           args.S("op")!="cancel" || args.EnumerateObject().Count()!=2 || p.S("op")!="cancel" ||
           p.EnumerateObject().Count()!=3 || p.S("review").Length!=44 ||
           w.Before.P("Diplomacy").List("SurrenderPropositions").ToArray() is not [var draft] ||
           !HasRows(w.After.P("Diplomacy"),"SurrenderPropositions") ||
           w.After.P("Diplomacy").List("SurrenderPropositions").Any() ||
           draft.S("EditorSlot")!="CurrentSurrenderToOtherProposition" ||
           draft.I("WinnerEmpireIndex")!=peer || draft.I("LoserEmpireIndex")!=w.Seat ||
           draft.I("EmpireToFill")!=w.Seat || p.S("review")!=CanceledDraftReview(draft))return false;
        int war=first.I("WarStartingTurn"),declarer=first.I("WarInitiatorEmpireIndex");
        if(war<0 || war>w.T || declarer!=peer && declarer!=w.Seat)return false;
        foreach(var row in new[]{first,last})
            if(row.S("DiplomaticState")!="War" || !row.B("IsAtWar") || !row.P("Conflict").B("SurrenderSlotsRead") ||
                row.I("WarStartingTurn")!=war || row.I("WarInitiatorEmpireIndex")!=declarer ||
                row.I("TurnWhenStateBegun")!=war)return false;
        bool Control(J relation,string command,bool expected){
            var visible=relation.List("AvailableActions").Where(x=>x.S("Action")==command).Take(2).ToArray();
            return visible is [var option] && (expected?option.B("IsAvailable") && option.B("CanAfford") &&
                option.S("FailureFlags")=="None":option.P("IsAvailable").ValueKind==JsonValueKind.False);
        }
        return Control(first,"CancelSurrenderProposition",true) && Control(last,"CancelSurrenderProposition",false) &&
            Control(first,"StartToFillSurrenderProposition",false) && Control(last,"StartToFillSurrenderProposition",true);
    }
    static (bool Cancel,bool ExplicitDraft) CanceledDraftFeedback(ActionWitness w){
        string body=ActionBody(w.Body,w.Before,w.After,w.Seat);
        if(body.Split("SUCCESS: ",StringSplitOptions.None).Length!=2 ||
            new[]{"proposal was sent","Surrender submitted","War with E","War ended"}.Any(k=>body.Contains(k,StringComparison.OrdinalIgnoreCase)))
            return (false,false);
        string line=body.Split('\n',2)[0].TrimEnd('\r');
        int peer=w.Args.I("empireId");
        string old=$"Negotiation with E{peer} closed after cancel. War continues.";
        string detail=$"Your unsent surrender draft with E{peer} was canceled. No terms were sent by this action. War continues.";
        string recorded=w.Primary.S("VerificationMessage");
        if(line!="SUCCESS: "+recorded)return (false,false);
        return (recorded==old || recorded==detail,recorded==detail);
    }
    void CheckDraftCancellation(ActionWitness w){
        bool removed=UnsentDraftRemoved(w);
        CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,"surrender.OwnDraftCanceled","verified",
            removed?"verified":"",removed?null:"Unverified");
        if(!removed)return;
        var shown=CanceledDraftFeedback(w);
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,"surrender.CancelAndWar","shown",
            shown.Cancel?"shown":"",w.Delivery);
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,"surrender.UnsentDraft","shown",
            shown.ExplicitDraft?"shown":"",w.Delivery??(shown.Cancel && !shown.ExplicitDraft?"ReceiptOnly":null));
    }
    static TargetAssessment CanceledDraftContext(ActionWitness w,SimulationWitness a,SimulationWitness b,Check[] rows){
        if(rows.Count(c=>c.Stage=="GameEffect" && c.Key=="surrender.OwnDraftCanceled" && c.Status=="Match" &&
              c.Turn==w.T && c.Seat==w.Seat && c.Round==w.Round && c.Frame==w.Frame)!=1 ||
            !UnsentDraftRemoved(w) || !WitnessPair(a,b,w.T,w.Seat,w.Before.P("Meta").I("SandboxFrame"),w.Frame))
            return Unread("NoBoundDraftCancellation");
        int peer=w.Args.I("empireId");
        bool VerifiedWar(SimulationWitness sample,J view){
            var expected=Peer(view,w.Seat,peer);
            return sample.Snapshot.I("BilateralReadback")==1 && sample.Actual.I("BilateralReadback")==1 &&
                sample.Actual.List("Partners").Where(p=>p.I("Peer")==peer).Take(2).ToArray() is [var row] &&
                SameContact(row,expected,w.Seat,peer) && row.S("State")=="War" &&
                row.I("Updated")>=0 && row.I("Updated")<=sample.Actual.I("Frame") &&
                row.I("Since")==expected.I("TurnWhenStateBegun") &&
                row.P("War").I("Turn")==expected.I("WarStartingTurn") &&
                row.P("War").I("Initiator")==expected.I("WarInitiatorEmpireIndex");
        }
        // Neither an embassy update nor an outgoing-demand list is evidence of an editor closing.
        return VerifiedWar(a,w.Before) && VerifiedWar(b,w.After)?new("ContextOnly","WarPairWithoutCancellationReadback"):
            Unread("NoSameClockWarPair");
    }
}
