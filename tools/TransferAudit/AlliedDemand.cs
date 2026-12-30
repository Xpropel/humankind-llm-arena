using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // An allocated demand can be marked Invalid and still have a conversion quote.
    // The quote is published in the player's embassy, not in the native term ledger.
    const string ConversionKind="AtWarWithAlly";
    sealed record ConversionFact(int Peer,int Start,int Since,int Scale,decimal Funds,decimal Quote,
        decimal Mine,decimal Theirs,int Source,int Born,int Slot);

    static bool ConversionFiling(ActionWitness w)=>w.Kind=="grievance_action" &&
        w.Parameters.S("action")=="CreateDemand" &&
        w.Before.P("Diplomacy").List("Grievances").Any(g=>g.I("Index")==w.Args.I("grievanceId") &&
            g.S("GrievanceType")==ConversionKind && g.S("TargetGainType")=="DiplomaticAction");

    static bool ConversionPurpose(J x)=>x.S("GrievanceType")==ConversionKind &&
        x.S("TargetGainType")=="DiplomaticAction" && x.P("TargetTerritoryIndex").ValueKind==JsonValueKind.Number &&
        x.P("TargetTerritoryIndex").TryGetInt32(out int territory) && territory==-1 && NoPayment(x);

    static bool ConversionSource(ActionWitness w,int peer,int slot,out int born)
    {
        born=-1;
        int id=w.Args.I("grievanceId");
        var first=w.Before.P("Diplomacy");var last=w.After.P("Diplomacy");
        var a=Peer(w.Before,w.Seat,peer);var b=Peer(w.After,w.Seat,peer);
        // Only the explicit contradiction observed here: an active but invalid
        // grievance, two offered commands, an accepted ticket, and an Invalid
        // demand with a positive quote. Missing validity is never equivalent.
        if(first.List("Grievances").ToArray() is not [var prior] || last.List("Grievances").ToArray() is not [var now] ||
           !SameWarCard(prior,now) || !ConversionPurpose(prior) || prior.I("AggrievedEmpireIndex")!=w.Seat ||
           prior.I("OffenderEmpireIndex")!=peer || prior.I("Index")!=id || now.I("LinkedDemandIndex")!=slot ||
           prior.S("Status")!="Active" || prior.P("IsCurrentlyValid").ValueKind!=JsonValueKind.False || prior.P("Renounced").ValueKind!=JsonValueKind.False ||
           prior.P("OverridedByDemand").ValueKind!=JsonValueKind.False || prior.P("TargetEntityGuid").ValueKind!=JsonValueKind.Null ||
           prior.I("TurnCreated")<0 || prior.I("TurnCreated")>w.T || (long)w.T-prior.I("TurnCreated")>=prior.I("MaxDuration") ||
           !HasRows(b,"GrievanceOpportunities") || b.List("GrievanceOpportunities").Any())return false;
        var options=a.List("GrievanceOpportunities").ToArray();
        if(options.Length!=2 || new[]{"CreateDemand","RenounceGrievance"}.Any(op=>options.Count(x=>x.S("Action")==op &&
            x.I("GrievanceIndex")==id && x.S("GrievanceType")==ConversionKind && x.I("TurnObserved")==prior.I("TurnCreated") &&
            x.B("IsAvailable") && x.S("FailureFlags")=="None")!=1))return false;
        static bool Locked(J x)=>x.S("FailureFlags").Split(['|',',',' '],StringSplitOptions.RemoveEmptyEntries)
            .Contains("OwnerHasDemand",StringComparer.Ordinal);
        if(!HasRows(a,"AvailableActions") || a.List("AvailableActions").Any(Locked) ||
           !b.List("AvailableActions").Any(x=>x.S("Action").StartsWith("Propose",StringComparison.Ordinal) &&
            x.P("IsAvailable").ValueKind==JsonValueKind.False && Locked(x)) ||
           b.List("AvailableActions").Any(x=>Locked(x) && x.P("IsAvailable").ValueKind!=JsonValueKind.False))return false;
        born=prior.I("TurnCreated");
        return true;
    }

    static ConversionFact? ReadConversion(ActionWitness w,bool stall)
    {
        var m=w.Before.P("Meta");var end=w.After.P("Meta");var p=w.Parameters;
        int peer=w.Args.I("empireId"),seat=w.Seat,first=m.I("SandboxFrame"),scale=w.Before.P("Economy").I("FixedPointScale");
        if(w.T<1 || w.Phase!=1 || w.Round<1 || seat is <0 or >=4 || peer is <0 or >=4 || peer==seat ||
           !UniqueKeys(w.Primary) || !SuccessfulOrder(w.Primary) || w.Primary.S("ActionId")=="" ||
           w.Primary.S("ActionType")!=w.Kind || w.Primary.S("OrderType")!=w.Order ||
           p.S("otherEmpireIndex")!=peer.ToString(CultureInfo.InvariantCulture) ||
           first<0 || first>=w.Frame || w.Frame!=end.I("SandboxFrame") || scale<1 ||
           m.I("SeatObservationSequence")<=0 || end.I("SeatObservationSequence")<=m.I("SeatObservationSequence") ||
           Stamp(m,"CapturedAtUtc") is not {} dt || !(Stamp(end,"CapturedAtUtc")>dt))return null;
        if(stall){
            if(w.Kind!="diplomatic_action" || w.Order!="OrderDiplomaticAction" || !WholeObject(w.Args,2) || !WholeObject(p,3) ||
               w.Args.S("action")!="StallForTime" || p.S("action")!="StallForTime" || !UpperDigest(p.S("review")))return null;
        }else if(!ClaimCommand(w,true) || !ConversionFiling(w))return null;

        var start=Peer(w.Before,seat,peer);
        int since=start.I("TurnWhenStateBegun");
        if(since<0 || since>w.T || start.P("MyWarSupport").D() is not decimal mine || mine is <0 or >100 ||
           start.P("TheirWarSupport").D() is not decimal other || other is <0 or >100 ||
           !Price39(w.Before.P("Economy"),"MoneyStock",out decimal funds))return null;
        J previous=default;int slot=-1;decimal quote=0;
        foreach(var (v,post) in new[]{(w.Before,false),(w.After,true)}){
            var meta=v.P("Meta");var economy=v.P("Economy");var diplomacy=v.P("Diplomacy");
            var r=Peer(v,seat,peer);var c=r.P("Conflict");var terms=diplomacy.List("Demands").ToArray();
            if(!UniqueKeys(meta) || !UniqueKeys(diplomacy) || !UniqueKeys(economy) ||
               new[]{"GameId","LoadId"}.Any(k=>string.IsNullOrWhiteSpace(m.S(k)) || m.S(k)!=meta.S(k)) ||
               meta.I("EmpireIndex")!=seat || meta.I("Turn")!=w.T || !meta.B("IsAlive") ||
               meta.P("IsReady").ValueKind!=JsonValueKind.False || meta.S("BridgeVersion")!="0.6.20" ||
               meta.P("WorldSeed").Known() || meta.I("NumberOfMajorEmpires")!=4 ||
               meta.P("EmpireGuid").ValueKind!=JsonValueKind.Number || !PositiveId(meta.P("EmpireGuid").Value()) ||
               !SameData(m.P("EmpireGuid"),meta.P("EmpireGuid")) || meta.I("WorldWidth")<1 || meta.I("WorldHeight")<1 ||
               meta.I("WorldWidth")!=m.I("WorldWidth") || meta.I("WorldHeight")!=m.I("WorldHeight") ||
               meta.P("WorldWrap").ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
               meta.P("WorldWrap").ValueKind!=m.P("WorldWrap").ValueKind ||
               !HasRows(v,"UnavailableSections") || v.List("UnavailableSections").Any() || !HasRows(diplomacy,"Demands") ||
               diplomacy.I("GrievanceViewerEmpireIndex")!=seat || !r.B("IsFullyKnown") || !r.B("OtherIsAlive") ||
               r.P("IsAtWar").ValueKind!=JsonValueKind.False || r.S("DiplomaticState")!="Peace" ||
               r.I("TurnWhenStateBegun")!=since || r.P("MyWarSupport").D()!=mine || r.P("TheirWarSupport").D()!=other ||
               r.P("ExternalTrade").S("TradeFailureFlags")!=(stall?"OnGoingCrisis":"NoPath") ||
               c.S("CrisisStatus")!=(stall || post?"OnGoing":"None") || !c.B("DemandSourcesRead") ||
               c.P("HasStalled").ValueKind!=(stall && post?JsonValueKind.True:JsonValueKind.False) ||
               c.P("MustAnswerEnforcedDemand").ValueKind!=JsonValueKind.False || c.P("LastRefuserEmpireIndex").ValueKind!=JsonValueKind.Null ||
               economy.I("FixedPointScale")!=scale || !Price39(economy,"MoneyStock",out var current) ||
               current!=funds || NativeDecimal(economy.P("MoneyStockRaw"),scale)!=funds)return null;
            if(!stall && !post){if(terms.Length!=0)return null;continue;}
            if(terms is not [var term] || term.I("Index")<0 || term.I("TurnCreated")!=w.T ||
               term.I("InitiatorEmpireIndex")!=(stall?peer:seat) || term.I("TargetEmpireIndex")!=(stall?seat:peer) ||
               term.S("Status")!="Invalid" || term.I("GrievanceCount")!=1 || !ConversionPurpose(term) ||
               !Price39(term,"ConversionGain",out quote) || quote<=0 || term.P("ConversionGain").D()!=quote)return null;
            if(stall){
                string reference=term.S("IncomingReference");
                if(reference.Length!=64 || !reference.All(char.IsAsciiHexDigit) ||
                   ResponseReview(terms,seat,peer,w.T,"StallForTime")!=p.S("review") || post && !SameData(previous,term))return null;
                previous=term;
            }else if(term.P("IncomingReference").ValueKind!=JsonValueKind.Null)return null;
            slot=term.I("Index");
        }
        int born=-1;
        if(!stall && !ConversionSource(w,peer,slot,out born))return null;
        return new(peer,first,since,scale,funds,quote,mine,other,stall?-1:w.Args.I("grievanceId"),born,slot);
    }

    // Bilateral cross-check for operators only. The receiver's alias is not
    // the initiator's slot. Compare slots only within the initiating ledger.
    static TargetAssessment? ConversionTransition(ActionWitness w,SimulationWitness a,SimulationWitness b,bool stall)
    {
        if(ReadConversion(w,stall) is not {} f || !WitnessPair(a,b,w.T,w.Seat,f.Start,w.Frame) ||
           a.Scale!=f.Scale || a.Width!=w.Before.P("Meta").I("WorldWidth") ||
           a.Height!=w.Before.P("Meta").I("WorldHeight"))return null;
        int revision=-1,sender=stall?f.Peer:w.Seat,target=stall?w.Seat:f.Peer;
        string? firstHash=null,lastHash=null;
        J retained=default;
        foreach(var (s,post) in new[]{(a,false),(b,true)}){
            var root=s.Snapshot;var me=s.Actual;
            if(root.I("Version")!=1 || root.I("DetailSchema")!=3 || root.I("One")!=s.Scale ||
               root.S("Game")!=w.Before.At("Meta.GameId").Value() || root.S("Load")!=w.Before.At("Meta.LoadId").Value() ||
               root.I("Turn")!=w.T || root.I("Frame")!=s.Frame || root.I("Tiles")!=(long)s.Width*s.Height ||
               root.List("Seats").Where(x=>x.I("Seat")==w.Seat).ToArray() is not [var self] ||
               !self.P("Simulation").Equals(me) && !SameData(self.P("Simulation"),me) ||
               root.List("Seats").Where(x=>x.I("Seat")==f.Peer).ToArray() is not [var partner] ||
               NativeDecimal(me.At("Balances.Money"),s.Scale)!=f.Funds)return null;
            int update=-1;
            foreach(var (sim,owner,peer) in new[]{(me,w.Seat,f.Peer),(partner.P("Simulation"),f.Peer,w.Seat)}){
                if(sim.I("Seat")!=owner || !PublishedAt(sim.I("Frame"),s.Frame) ||
                   new[]{"TermReadback","PersonalReadback","BilateralReadback","EconomicReadback"}.Any(k=>root.I(k)!=1 || sim.I(k)!=1) ||
                   !UniqueKeys(sim.P("Partners")) || !UniqueKeys(sim.P("OutgoingDemands")) ||
                   sim.List("Partners").Where(x=>x.I("Peer")==peer).ToArray() is not [var link] ||
                   link.I("Viewer")!=owner || link.S("State")!="Peace" || link.I("Since")!=f.Since ||
                   link.I("Updated")<=revision || link.I("Updated")>sim.I("Frame") || post && link.I("Updated")<=a.Frame ||
                   update>=0 && update!=link.I("Updated") ||
                   link.P("Stalled").ValueKind!=(stall && post && owner==w.Seat?JsonValueKind.True:JsonValueKind.False) ||
                   !HasRows(sim,"OutgoingDemands"))return null;
                update=link.I("Updated");
                var sent=sim.List("OutgoingDemands").ToArray();
                if(owner!=sender || !stall && !post){if(sent.Length!=0)return null;continue;}
                if(sent is not [var term] || term.I("Viewer")!=sender || term.I("Target")!=target ||
                   term.I("Slot")<0 || !stall && term.I("Slot")!=f.Slot || term.I("Created")!=w.T ||
                   term.S("Kind")!=ConversionKind || term.S("Gain")!="DiplomaticAction" || term.I("Count")!=1 ||
                   !term.B("Active") || term.P("Valid").ValueKind!=JsonValueKind.False ||
                   term.P("StoredValidity").ValueKind!=JsonValueKind.False || term.P("Money").ValueKind!=JsonValueKind.Null ||
                   term.P("EffectiveMoneyValidity").ValueKind!=JsonValueKind.Null)return null;
                if(stall){
                    if(post && !SameData(retained,term))return null;
                    retained=term;
                    string hash=Digest(JsonSerializer.Serialize(sent));
                    if(post)lastHash=hash;else firstHash=hash;
                }
            }
            revision=update;
        }
        return stall?new("Match","OwnStallAndSameSenderSlotNotConversion",PeerBefore:firstHash,PeerAfter:lastHash)
            :Observed(true,"OwnOutgoingDemandFiledNotValidityOrAcceptance");
    }

    static TargetAssessment ConversionTarget(ActionWitness w,SimulationWitness a,SimulationWitness b,Check[] rows)=>
        rows.Where(c=>c.Stage=="GameEffect").ToArray() is [{Status:"Match",Key:FiledRefusalKey} check] &&
        check.Turn==w.T && check.Seat==w.Seat && check.Round==w.Round && check.Frame==w.Frame &&
        ConversionTransition(w,a,b,false) is {} fact?fact:Unread("UnboundNoncashFiling");

    static string ConversionReply(ConversionFact f,bool expanded)
    {
        string funds=Number(f.Funds),mine=Number(f.Mine),other=Number(f.Theirs);
        string count=expanded?"`0 -> 1`. Live terms=`0 -> 0`. "+
            "An Invalid term can convert to Money at acceptance. No payment confirmed.":"`0 -> 0`.";
        return $"SUCCESS: Grievance `{f.Source}` (`CreateDemand`, Type=`{ConversionKind}`, "+
            $"Created=T{f.Born}, Gain=`DiplomaticAction`) against Empire #{f.Peer}. "+
            $"current status `Active`, linked demand `-1 -> {f.Slot}`. "+
            "ActiveOwnGrievances=`0` (1 linked, 0 renounced/inactive or non-own records). "+
            "The `grievance` tool unmounts dynamically until a new active grievance arises."+
            $" Linked outgoing Demand#{f.Slot} created, validity=Invalid, conversion quote={Number(f.Quote)}."+
            $" Native crisis None → OnGoing. Trade flags NoPath → NoPath. Observed treasury {funds} → {funds}."+
            $" Outbound demand rows vs E{f.Peer}={count} The viewer's embassy reports an `OwnerHasDemand` proposal lock."+
            $" | WarSupport(E{f.Peer}): Mine=`{mine} -> {mine}`, Theirs=`{other} -> {other}`";
    }

    // No global result trimming. Bind only a signed single grievance followed
    // by this one deterministic menu removal and the next numbered tick.
    const string ConversionReason="AllOwnGrievancesLocked(GrievanceAlreadyDemanded)";
    const string ConversionPalette="\n[Dynamic Palette Update — Unmounted Action Tool(s) After Mid-Turn State Change: "+
        "`grievance` (`"+ConversionReason+"`) (live palette tracks current Influence/Money/MP/targets rather than turn-start HUD labels)]";
    static int ConversionWindow(J source,J receiver,J[] stream,J doc,J next,J[] issued,J tool,J[] messages,string body)
    {
        if(issued.Length!=1 || tool.S("ToolName")!="grievance" || tool.I("OrderRows")!=1 || body.Length==0 ||
           messages is not [var result] || result.S("role")!="tool" || result.S("tool_call_id")!=tool.S("ToolCallId") ||
           result.P("name").Known() && result.S("name")!="grievance" || !ContiguousToolResults(next,issued,1) ||
           !result.Equals(next.List("messages").LastOrDefault()) || source.S("PhaseKind")!="Interactive" ||
           receiver.S("PhaseKind")!="Interactive" || !CivicPanelMenu(source,doc,out var old) ||
           !CivicPanelMenu(receiver,next,out var now) || !old.Remove("grievance") || !old.SetEquals(now) ||
           !UniqueKeys(receiver.P("ExcludedTools")) || receiver.P("ExcludedTools").S("grievance")!=ConversionReason ||
           TransitRecipient(source,receiver,tool,stream,issued.Length,body) is not {Immediate:true} echo)return 0;
        int t=source.I("Turn"),seat=source.I("EmpireIndex"),r=source.I("Round");
        string label=$"[T{t} E{seat} turn response ";
        var last=doc.List("messages").LastOrDefault();
        string previous=last.S("content");
        if(r<=1 || last.S("role")!="tool" || !int.TryParse(Match(previous,Regex.Escape(label+r+"/")+@"([1-9][0-9]{0,2})\]"),out int n) ||
           n<=r || previous.Split(label,StringSplitOptions.None).Length!=2 ||
           !previous.Contains($"\n\n{label}{r}/{n}] {n-r+1} response(s) left including this one.",StringComparison.Ordinal))return 0;
        string expected=body+ConversionPalette+$"\n\n{label}{r+1}/{n}] {n-r} response(s) left including this one.";
        return result.S("content")==expected?echo.Received:0;
    }

    // Recorder Seq is global. Permit only complete slices with other seats'
    // pre_action records. Prove their distinct ownership from existing metadata,
    // never open their views or ascribe a result to an intervening action.
    bool ConversionInterval(ActionWitness w,J own,J pre,J post)
    {
        int lo=pre.I("Seq"),hi=post.I("Seq");
        if(lo<1 || hi<=lo || (long)hi-lo>=views.Length)return false;
        var slice=views.Where(x=>x.I("Seq")>=lo && x.I("Seq")<=hi).ToArray();
        if(slice.Length!=(long)hi-lo+1 || !slice[0].Equals(pre) || !slice[^1].Equals(post))return false;
        var actions=new HashSet<string>(StringComparer.Ordinal);var callsSeen=new HashSet<string>(StringComparer.Ordinal);
        var receipts=new HashSet<Guid>();var hashes=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int first=Array.FindIndex(views,x=>x.I("Seq")==lo);
        for(int i=0;i<slice.Length;i++){
            J index=slice[i];int seat=index.I("Seat");string key=index.S("ActionId"),sha=index.S("Sha256");
            if(index.I("Seq")!=lo+i || !views[first+i].Equals(index) || index.I("Turn")!=w.T ||
               seat is <0 or >=4 || !UniqueKeys(index) || sha.Length!=64 || !sha.All(char.IsAsciiHexDigit) ||
               !hashes.Add(sha) || string.IsNullOrWhiteSpace(key))return false;
            if(i==slice.Length-1)continue;
            if(index.S("Stage")!="pre_action" || (seat==w.Seat)!=(i==0) ||
               index.I("SandboxFrame")<pre.I("SandboxFrame") || index.I("SandboxFrame")>post.I("SandboxFrame") ||
               !actions.Add(key) || orders.Where(x=>x.S("ActionId")==key).Take(2).ToArray() is not [var row] ||
               row.I("Turn")!=w.T || row.I("EmpireIndex")!=seat || row.S("ActionType")!=index.S("ActionType") ||
               row.S("Outcome")!="Applied" || !SuccessfulOrder(row) ||
               !Guid.TryParseExact(row.S("ReceiptId"),"N",out var receipt) || receipt==Guid.Empty || !receipts.Add(receipt))return false;
            string call=row.S("ToolCallId");
            if(!callsSeen.Add(call) || (i==0 && !row.Equals(own)) ||
               index.P("ReceiptId").Known() && index.S("ReceiptId")!=row.S("ReceiptId") ||
               index.P("ToolCallId").Known() && index.S("ToolCallId")!=call ||
               index.P("SubPhaseIndex").Known() && index.I("SubPhaseIndex")!=row.I("SubPhaseIndex") ||
               orders.Count(x=>x.S("ReceiptId").Same(row.S("ReceiptId")) || x.S("ToolCallId")==call ||
                  x.S("ToolCallId")==key || x.S("ActionId")==call)!=1 ||
               tools.Where(x=>x.S("ReceiptId").Same(row.S("ReceiptId")) || x.S("ToolCallId")==call ||
                  x.S("ToolCallId")==key).Take(2).ToArray() is not [var tool] ||
               !AttemptIds(row,tool,row.I("SubPhaseIndex"),0,1) || tool.S("ToolName")!=index.S("ToolName") ||
               !tool.B("Succeeded") || tool.I("VerifiedActions")!=1 || tool.P("PendingVerification").ValueKind!=JsonValueKind.False ||
               tool.P("IsEndTurnGate").ValueKind!=JsonValueKind.False || tool.S("ErrorCode")!="" ||
               views.Count(x=>x.S("ActionId")==key && x.S("Stage")=="pre_action")!=1 ||
               views.Any(x=>x.S("ActionId")==key && (x.I("Turn")!=w.T || x.I("Seat")!=seat ||
                   x.S("ToolName")!=index.S("ToolName") || x.S("ActionType")!=index.S("ActionType"))))return false;
            var obs=tool.P("Observation");
            if(obs.S("GameId")!=w.Before.At("Meta.GameId").Value() || obs.S("LoadId")!=w.Before.At("Meta.LoadId").Value() ||
               obs.I("Turn")!=w.T || obs.I("EmpireIndex")!=seat || obs.I("InputFrame")!=index.I("SandboxFrame") ||
               tool.P("Delivery").I("InputFrame")!=index.I("SandboxFrame") ||
               obs.List("ActionIds").ToArray() is not [var id] || id.ValueKind!=JsonValueKind.String || id.Value()!=key)return false;
        }
        return views.Count(x=>x.S("ActionId")==own.S("ActionId"))==2;
    }

    bool ConversionBinding(ActionWitness w,J action,J tool,J pre,J post,int n,int total)
    {
        if((long)post.I("Seq")-pre.I("Seq")==1)return TrespassBinding(w,action,tool,pre,post,n,total);
        return n==0 && total==1 && w.Phase==1 && w.Round>0 && OwnSingleActionBound(w,action,tool,n,total,"grievance") &&
            tool.P("IsEndTurnGate").ValueKind==JsonValueKind.False && tool.S("ErrorCode")=="" &&
            action.S("ActionId")==tool.S("ToolCallId") && action.S("PhaseKind")=="Interactive" &&
            action.I("SubPhase")==w.Round && SuccessfulOrder(action) &&
            w.Primary.S("VerificationMessage")==action.S("VerificationMessage") && DraftCancellationClock(tool,w.Before,w.After) &&
            pre.S("Stage")=="pre_action" && post.S("Stage")=="post_settle" && pre.I("SandboxFrame")==tool.P("Delivery").I("InputFrame") &&
            post.I("SandboxFrame")==w.Frame && new[]{pre,post}.All(v=>v.S("ActionId")==action.S("ActionId") &&
                v.S("ActionType")==w.Kind && v.S("ToolName")=="grievance" && v.I("Turn")==w.T && v.I("Seat")==w.Seat) &&
            ConversionInterval(w,action,pre,post);
    }

    void CheckConversionFiling(ActionWitness w,J row,J tool,J pre,J post,int position,int count,int receiving)
    {
        bool bound=ConversionBinding(w,row,tool,pre,post,position,count) && tool.S("ArgumentsJson").Trim()==w.Args.GetRawText() &&
            views.Count(x=>x.I("Seq")==pre.I("Seq"))==1 && views.Count(x=>x.I("Seq")==post.I("Seq"))==1;
        var f=bound?ReadConversion(w,false):null;
        CheckValue("GameEffect",w.T,w.Seat,w.Round,w.Frame,FiledRefusalKey,"created",f!=null?"created":"",
            f==null?"UnboundNoncashFiling":null);
        if(f==null)return;
        bool expanded=w.Body==ConversionReply(f,true);
        bool exact=(expanded || w.Body==ConversionReply(f,false)) && ExactRefusedBody(w,tool,pre,w.Body);
        bool sender=TrespassReceiver(w,tool,receiving) && calls.Single(x=>x.I("CallSequence")==tool.I("ProviderCallSequence"))
            .List("ReturnedToolDigests").Select(x=>x.Value()).ToArray() is [var digest] &&
            digest.Same(ToolDigest(tool.S("ToolCallId"),"grievance",tool.S("ArgumentsJson")));
        bool next=sender && SignPassage(calls.Single(x=>x.I("CallSequence")==receiving));
        // Reuse the deferred, fully guarded grievance join. Only booleans and positions survive this call.
        if(sender && !next && !mixedChecks.Any(x=>x.Sequence==receiving))
            waitingFilings.Add(new(tool.I("ProviderCallSequence"),receiving,outcomes.Count,checks.Count,exact,expanded));
        string? missing=w.Delivery??(!next?"UnboundFilingReceiver":null);
        CheckValue("FeedbackFacts",w.T,w.Seat,w.Round,w.Frame,"ClaimantSlotPeerCrisis","exact",
            next && exact?"exact":"different",missing);
        CheckValue("FilingDetail",w.T,w.Seat,w.Round,w.Frame,"DiplomaticAction","explicit",
            next && exact && expanded?"explicit":"",missing??(!exact?"Unverified":!expanded?"NoAcceptanceCaveat":null));
    }
}
