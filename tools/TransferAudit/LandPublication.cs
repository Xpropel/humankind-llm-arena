using System.Globalization;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using K=System.Text.Json.JsonValueKind;
using static Source;

internal sealed partial class Trial
{
    // The sender and respondent receive different private references. Recompute each
    // review on its own page, then discard it. Only compare the public selection.
    sealed record PublicLandBill(int Count,decimal Land,decimal Score,decimal Price,decimal Gain,
        decimal SubmissionCost,string SubmissionFlags,string Selection);
    sealed record LandLeg(int Turn,int Seat,int Peer,bool Accept,int Round,int Issued,int Received,
        int FirstIndex,int LastIndex,RetiredStamp Before,RetiredStamp After,DateTimeOffset Finished,
        int Width,int Height,bool Wrap,int War,int Starter,PublicLandBill Bill);
    sealed record LandWindow(int Turn,int Sender,int Respondent,int DraftFrame,int PublishedFrame,
        int ProposedFrame,int PeaceFrame,int SelectedTerritories,decimal ListedWarScoreCost);
    readonly List<LandLeg> landLegs=[];

    static bool LandContext(J t)=>t.P("Included").ValueKind==K.False &&
        (t.S("FailureFlags"),t.S("Connectivity")) is
            ("CityCenterNotOccupied","None" or "NearIncludedTerritory") or
            ("None","None" or "NearBorder" or "NearIncludedTerritory");

    // Release the maps with the action page. These markers establish only the
    // displayed controller. They cannot establish prior ownership or transfer.
    static bool LandMarkers(J view,Dictionary<int,int> expected)
    {
        var map=view.P("Map");
        if(!DecisionKeys(map) || !map.B("HexTilesIncluded") || !HasRows(map,"ExploredTerritories"))return false;
        var seen=new HashSet<int>();
        foreach(var z in map.List("ExploredTerritories")){
            int id=z.I("TerritoryIndex");
            if(!DecisionKeys(z) || id<0 || !seen.Add(id))return false;
            if(expected.TryGetValue(id,out int actor) && (!z.B("Claimed") || z.I("OwnerEmpireIndex")!=actor))
                return false;
        }
        return seen.IsSupersetOf(expected.Keys);
    }

    static PublicLandBill? LandBill(J p,bool editor,int winner,int loser,int turn,out Dictionary<int,int> controllers)
    {
        controllers=[];
        if(!DecisionKeys(p) || !UniqueKeys(p) || p.I("WinnerEmpireIndex")!=winner || p.I("LoserEmpireIndex")!=loser ||
           p.I("EmpireToFill")!=winner || !UpperDigest(p.S("OfferReference")) || p.P("PoolAllocationIndex").Known() ||
           !p.B("IncludedTermsComplete") || !p.B("MoneyRetributionIncluded") ||
           p.P("MoneyRetributionCount").ValueKind!=K.Number || p.P("MoneyRetributionCount").GetRawText()!="0" ||
           p.P("SubmissionIncluded").ValueKind!=K.False || !HasRows(p,"DemandTerms") || p.List("DemandTerms").Any() ||
           !HasRows(p,"IncludedTerritoryIndices") || !HasRows(p,"TerritoryTerms") ||
           WinPrice(p,"IncludedDemandCost")!=0 || WinPrice(p,"OverallDemandCost")!=0 ||
           WinPrice(p,"WinnerWarScore") is not decimal score || score<=0 ||
           WinPrice(p,"IncludedTerritoriesCost") is not decimal total || total!=score ||
           WinPrice(p,"MoneyRetributionGainPer") is not decimal gain || gain<=0 ||
           WinPrice(p,"MoneyRetributionWarCostPer") is not decimal per || per<=0 ||
           WinPrice(p,"SubmissionWarCost") is not decimal cost || string.IsNullOrWhiteSpace(p.S("SubmissionFailureFlags")) ||
           p.P("TotalIncludedWarCostExact").Known() || p.P("RemainingWarScoreExact").Known())return null;
        if(editor){
            if(p.S("EditorSlot")!="ForcedOtherToSurrenderProposition" ||
               !p.B("MustIncludeDemands") || CanceledDraftReview(p)=="")return null;
        }else if(p.I("ProposedAtTurn")!=turn || WinSealedReview(p)=="")return null;

        var selected=new SortedDictionary<int,(decimal Exact,decimal Shown,string Link)>();
        foreach(var t in p.List("TerritoryTerms")){
            int id=t.I("TerritoryIndex");
            if(!WholeObject(t,7) || !DecisionKeys(t) || id<0 || controllers.Count>=4096 ||
               t.I("TargetedByDemandCount")!=0 || WinPrice(t,"WarCost") is not decimal fee || fee<=0 ||
               t.P("WarCost").D() is not decimal shown ||
               !controllers.TryAdd(id,t.B("Included")?winner:loser))return null;
            if(!t.B("Included")){
                if(!editor || !LandContext(t))return null;
                continue;
            }
            if(t.S("FailureFlags")!="None" ||
               t.S("Connectivity") is not ("NearBorder" or "NearIncludedTerritory" or "OccupiedCity"))return null;
            selected.Add(id,(fee,shown,t.S("Connectivity")));
        }
        var ids=p.List("IncludedTerritoryIndices").ToArray();
        if(selected.Count<2 || ids.Length!=selected.Count || ids.Any(x=>!x.TryNumber53(out int id) || id<0) ||
           !selected.Keys.SequenceEqual(ids.Select(x=>x.GetInt32()).Order()) ||
           selected.Values.Sum(x=>x.Exact)!=total)return null;
        // All other selected fields above are constants. Do not include viewer-specific fields here.
        string ordered=string.Join("|",selected.Select(x=>FormattableString.Invariant(
            $"{x.Key}/{x.Value.Exact:G29}/{x.Value.Shown:G29}/{x.Value.Link}")));
        return new(selected.Count,total,score,per,gain,cost,Digest(p.S("SubmissionFailureFlags")),Digest(ordered));
    }

    static bool LandRelation(J view,J relation,int viewer,int peer,int turn,int war,int starter,bool peace)
    {
        var conflict=relation.P("Conflict");
        string expected=peace?"Peace":"War";
        if(!DecisionKeys(relation) || !DecisionKeys(conflict) || !relation.B("OtherIsAlive") || !relation.B("IsFullyKnown") ||
           relation.I("OtherEmpireIndex")!=peer || conflict.I("ViewerEmpireIndex")!=viewer ||
           conflict.I("PartnerEmpireIndex")!=peer || relation.S("DiplomaticState")!=expected ||
           conflict.S("EffectiveState")!=expected || conflict.S("RelationState")!=expected ||
           relation.P("IsAtWar").ValueKind!=(peace?K.False:K.True) ||
           relation.I("TurnWhenStateBegun")!=(peace?turn:war) ||
           !relation.P("WarStartingTurn").TryNumber53(out int since) || since!=(peace?-1:war) ||
           !relation.P("WarInitiatorEmpireIndex").TryNumber53(out int who) || who!=(peace?-1:starter) ||
           !conflict.B("SurrenderSlotsRead") && !(peace && conflict.P("SurrenderSlotsRead").ValueKind==K.Null))return false;
        var book=view.P("Diplomacy");
        return DecisionKeys(book) && HasRows(book,"SurrenderPropositions") && HasRows(book,"MajorRelations") &&
            book.List("MajorRelations").All(DecisionKeys) &&
            (peace || HasRows(relation,"AvailableActions") && relation.List("AvailableActions").All(DecisionKeys));
    }

    static PublicLandBill? LandSelection(ActionWitness w,bool accept,int peer,out int war,out int starter)
    {
        int seat=w.Seat,winner=accept?peer:seat,loser=accept?seat:peer;
        var before=Peer(w.Before,seat,peer);var after=Peer(w.After,seat,peer);
        war=before.I("WarStartingTurn");starter=before.I("WarInitiatorEmpireIndex");
        if(war<0 || war>w.T || starter!=seat && starter!=peer ||
           !LandRelation(w.Before,before,seat,peer,w.T,war,starter,false) ||
           !LandRelation(w.After,after,seat,peer,w.T,war,starter,accept) ||
           !WinCommand(before,accept?"AcceptSurrender":"DeclareSurrender") ||
           w.Before.P("Diplomacy").List("SurrenderPropositions").Take(2).ToArray() is not [var p] ||
           LandBill(p,!accept,winner,loser,w.T,out var holders) is not {} bill ||
           w.Parameters.S("review")!=(accept?WinSealedReview(p):CanceledDraftReview(p)) ||
           !LandMarkers(w.Before,holders) || !LandMarkers(w.After,holders))return null;
        var remaining=w.After.P("Diplomacy").List("SurrenderPropositions").Take(2).ToArray();
        if(accept)return remaining.Length==0?bill:null;
        if(remaining is not [var sent] || sent.S("OfferReference")!=p.S("OfferReference") ||
            LandBill(sent,false,winner,loser,w.T,out _)!=bill)return null;
        return bill;
    }

    static bool LandOperation(ActionWitness w,bool accept,int peer)
    {
        var p=w.Parameters;var x=w.Args;
        string verb=accept?"accept":"force";
        return w.Kind=="configure_surrender_terms" && w.Order=="OrderDiplomaticAction" &&
            w.T>0 && w.Seat is >=0 and <4 && peer is >=0 and <4 && w.Seat!=peer &&
            w.Phase==1 && w.Round>0 && DecisionKeys(x) && DecisionKeys(p) &&
            WholeObject(x,accept?2:3) && WholeObject(p,accept?3:4) && x.S("op")==verb && p.S("op")==verb &&
            p.S("otherEmpireIndex")==peer.ToString(CultureInfo.InvariantCulture) && p.S("review").Length>0 &&
            (accept || x.P("submit").ValueKind==K.True && p.S("submit")=="true");
    }

    // The existing decoder validates page bytes and identity before this method.
    // A repeated reference to the same read cannot replace either endpoint.
    bool LandRead(ActionWitness w,J index,J page,J proof,string side,int peer,out RetiredStamp stamp)
    {
        stamp=default;
        var meta=page.P("Meta");
        if(!DecisionKeys(page) || !DecisionKeys(meta) || !DecisionKeys(index) ||
           meta.S("BridgeVersion")!="0.6.20" || !meta.B("IsAlive") || meta.P("WorldSeed").Known() ||
           meta.S("GameId")!=game || meta.S("LoadId")!=load || meta.I("EmpireIndex")!=w.Seat ||
           meta.I("Turn")!=w.T || meta.I("NumberOfMajorEmpires")!=4 || m.I("NumberOfMajorEmpires")!=4 ||
           meta.I("WorldWidth")!=m.I("WorldWidth") || meta.I("WorldHeight")!=m.I("WorldHeight") ||
           meta.P("WorldWrap").ValueKind!=m.P("WorldWrap").ValueKind ||
           meta.I("WorldWidth")<=0 || meta.I("WorldHeight")<=0 || meta.P("WorldWrap").ValueKind is not (K.True or K.False) ||
           meta.P("EmpireGuid").ValueKind!=K.Number || !meta.P("EmpireGuid").TryGetUInt64(out var empire) || empire==0 ||
           meta.List("KnownFameStandings").Count(z=>z.I("EmpireIndex")==peer)!=1 ||
           !HasRows(page,"UnavailableSections") || page.List("UnavailableSections").Any() ||
           CivicPanelClock(meta,"") is not {} at || DecisionUtc(meta,"CapturedAtUtc")!=at.Time ||
           CivicPanelClock(proof,side)!=at || DecisionUtc(proof,side+"CapturedAtUtc")!=at.Time ||
           !EchoedProjectClock(index,at.Observation,at.Time) ||
           index.P("CapturedAtUtc").Known() && DecisionUtc(index,"CapturedAtUtc")!=at.Time ||
           index.P("Round").ValueKind!=K.Undefined && index.I("Round")!=w.Round ||
           index.P("SubPhaseIndex").ValueKind!=K.Undefined && index.I("SubPhaseIndex")!=1 ||
           index.P("PhaseKind").ValueKind!=K.Undefined && index.S("PhaseKind")!="Interactive" ||
           new[]{"BatchId","BatchTotal","ItemIndex","NativeOrder","Disposition"}.Any(k=>index.P(k).Known()))return false;
        stamp=at;
        return true;
    }

    static bool LandSignedAction(ActionWitness w,J proof,bool accept,int peer)
    {
        // Only the signed body can carry the order's verified summary. Never
        // attest to warnings, a host suffix or the recipient's interpretation.
        string message=w.Primary.S("VerificationMessage");
        int lf=message.IndexOf('\n');
        string heading=lf<0?message:message[..lf];
        if(!UpperDigest(proof.S("BodySha256")) || VerifiedBody(proof,w.Body)!=w.Body || heading.Contains('\r') ||
           (accept ? !heading.StartsWith($"War with E{peer} ended. Current state Peace. ",StringComparison.Ordinal) :
            heading!=$"Your winner-side surrender proposal was sent to E{peer}. Await their decision. War continues until settlement."))
            return false;
        string line="SUCCESS: "+message;
        int at=w.Body.IndexOf(line,StringComparison.Ordinal);
        return at>=0 && (at==0 || at>=2 && w.Body[at-2]=='\n' && w.Body[at-1]=='\n') &&
            (at+line.Length==w.Body.Length || w.Body[at+line.Length]=='\n') &&
            at==w.Body.LastIndexOf(line,StringComparison.Ordinal);
    }

    // Called synchronously while both verified action documents are open. Do not
    // retain an ActionWitness, JsonElement, review, offer reference or message.
    void NoteLandPair(ActionWitness w,J row,J tool,J pre,J post,int position,int count,int receiver)
    {
        if(live || preparation || !DecisionKeys(m) || m.S("PluginVersion")!="0.6.20" ||
           m.S("Status") is not ("Completed" or "Paused") ||
           w.Delivery!=null || string.IsNullOrWhiteSpace(game) || string.IsNullOrWhiteSpace(load))return;
        int peer=w.Args.I("empireId"),seq=tool.I("ProviderCallSequence");
        bool accept=w.Parameters.S("op")=="accept";
        var d=tool.P("Delivery");var a=w.Before.P("Meta");var b=w.After.P("Meta");
        if(seq<1 || receiver<=seq || !LandOperation(w,accept,peer) ||
           !DecisionKeys(row) || !DecisionKeys(tool) || !DecisionKeys(d) || !DecisionKeys(w.Primary) ||
           !DecisionKeys(tool.P("Observation")) || !WinActionBound(w,row,tool,pre,post,position,count) ||
           !SuccessfulOrder(w.Primary) || w.Primary.I("OutcomeKind")!=1 ||
           w.Primary.S("ActionType")!=w.Kind || w.Primary.S("OrderType")!=w.Order ||
           !LandSignedAction(w,d,accept,peer) ||
           !FaithSeatWindow(views,pre,post,w.T,w.Seat,4) ||
           a.P("EmpireGuid").Value()!=b.P("EmpireGuid").Value() ||
           a.I("WorldWidth")!=b.I("WorldWidth") || a.I("WorldHeight")!=b.I("WorldHeight") ||
           a.B("WorldWrap")!=b.B("WorldWrap") ||
           !LandRead(w,pre,w.Before,d,"Input",peer,out var start) ||
           !LandRead(w,post,w.After,d,"Returned",peer,out var finish) ||
           DecisionUtc(pre,"TimestampUtc") is not {} opened || opened<=start.Time || opened>=finish.Time ||
           DecisionUtc(post,"TimestampUtc") is not {} closed || closed<=finish.Time ||
           DecisionUtc(row,"TimestampUtc") is not {} logged || logged<closed ||
           DecisionUtc(tool,"TimestampUtc") is not {} complete || complete<logged ||
           LandSelection(w,accept,peer,out int war,out int starter) is not {} terms)return;
        string id=row.S("ActionId"),receipt=row.S("ReceiptId");
        if(views.Count(x=>x.S("ActionId")==id)!=2 ||
           orders.Where(x=>x.S("ActionId")==id || x.S("ReceiptId").Same(receipt) || x.S("ToolCallId")==id)
               .Take(2).ToArray() is not [var recorded] || !recorded.Equals(row) ||
           tools.Where(x=>x.S("ReceiptId").Same(receipt) || x.S("ToolCallId")==id)
               .Take(2).ToArray() is not [var result] || !result.Equals(tool))return;
        landLegs.Add(new(w.T,w.Seat,peer,accept,w.Round,seq,receiver,pre.I("Seq"),post.I("Seq"),
            start,finish,complete,a.I("WorldWidth"),a.I("WorldHeight"),a.B("WorldWrap"),war,starter,terms));
    }

    // The recipient is not verified yet when the source tool is visited.
    bool LandPassage(LandLeg leg)
    {
        int seq=leg.Issued,to=leg.Received,t=leg.Turn,e=leg.Seat,r=leg.Round;
        if(!transitProviders.Contains(seq) || !transitProviders.Contains(to) ||
           calls.Where(c=>c.I("CallSequence")==seq).Take(2).ToArray() is not [var source] ||
           calls.Where(c=>c.I("CallSequence")==to).Take(2).ToArray() is not [var next] ||
           calls.Any(c=>c.I("EmpireIndex")==e && c.I("CallSequence")>seq && c.I("CallSequence")<to) ||
           !SignPassage(source) || !SignPassage(next) || source.S("ServedModel")!=next.S("ServedModel") ||
           !UpperDigest(source.S("RequestSha256")) || !UpperDigest(next.S("RequestSha256")) ||
           source.S("RequestSha256")==next.S("RequestSha256") ||
           !SupersededDecision(source,t,e,r,out var initial) || !SupersededDecision(next,t,e,r+1,out var current) ||
           !DecisionOrdered(initial,leg.Before) || current!=leg.After ||
           DecisionUtc(source,"TimestampUtc") is not {} done || done>=leg.Before.Time ||
           !SupersededBeforeRequest(leg.Finished,next) ||
           tools.Where(x=>x.I("ProviderCallSequence")==seq).Take(2).ToArray() is not [var one] ||
           source.List("ActiveTools").Count(x=>x.Value()=="surrender_terms")!=1 ||
           one.S("ToolName")!="surrender_terms" || one.I("Turn")!=t || one.I("EmpireIndex")!=e || one.I("Round")!=r ||
           !OneToOne([one],source.List("ReturnedToolDigests").Select(x=>x.Value()).ToArray()))return false;
        return true;
    }

    // Earlier edits are expected. A competing submit, cancellation, refusal or
    // opaque change to the same negotiation makes a two-step reading ambiguous.
    bool LandInterval(LandLeg sent,LandLeg read)
    {
        int pair=0;
        foreach(var row in orders){
            int seat=row.I("EmpireIndex");
            if(row.I("Turn")!=sent.Turn || seat!=sent.Seat && seat!=read.Seat ||
               row.S("ActionType")!="configure_surrender_terms")continue;
            var p=row.P("Parameters");
            if(!DecisionKeys(p) || !int.TryParse(p.S("otherEmpireIndex"),NumberStyles.None,
                CultureInfo.InvariantCulture,out int peer) || peer is <0 or >=4 || peer==seat)return false;
            if(peer!=(seat==sent.Seat?read.Seat:sent.Seat))continue;
            if(seat==sent.Seat && p.S("op")=="force" && p.S("submit")=="false" &&
               DecisionUtc(row,"TimestampUtc") is {} prior && prior<sent.Before.Time)continue;
            pair++;
        }
        return pair==2;
    }

    LandWindow[] PublishedLandWindows()
    {
        var result=new List<LandWindow>();
        foreach(var group in landLegs.GroupBy(x=>(x.Turn,Winner:x.Accept?x.Peer:x.Seat,Loser:x.Accept?x.Seat:x.Peer))){
            if(group.Count()!=2 || group.Where(x=>!x.Accept).ToArray() is not [var sent] ||
               group.Where(x=>x.Accept).ToArray() is not [var read] ||
               sent.War!=read.War || sent.Starter!=read.Starter || sent.Bill!=read.Bill ||
               sent.Width!=read.Width || sent.Height!=read.Height || sent.Wrap!=read.Wrap ||
               sent.Issued>=read.Issued || sent.LastIndex>=read.FirstIndex ||
               sent.After.Frame>=read.Before.Frame || sent.Finished>=read.Before.Time ||
               !LandPassage(sent) || !LandPassage(read) || !LandInterval(sent,read))continue;
            result.Add(new(sent.Turn,sent.Seat,read.Seat,sent.Before.Frame,sent.After.Frame,read.Before.Frame,
                read.After.Frame,sent.Bill.Count,sent.Bill.Land));
        }
        return result.OrderBy(x=>x.Turn).ThenBy(x=>x.Sender).ThenBy(x=>x.Respondent).ToArray();
    }

    object LandPairReport()
    {
        var rows=PublishedLandWindows();
        return new{DiagnosticOnly=true,ScoreCredit=0,DeliveryCredit=0,ExecutionCredit=0,Windows=rows.Length,Rows=rows,
            Scope="Matching public selections in a forced draft, submission and the proposal visible to the respondent. "+
                "Zero listed reparations. The responding seat then observed War changing to Peace. "+
                "No cross-view offer identity, ownership, payment, damage, causation or outcome is established."};
    }
}
