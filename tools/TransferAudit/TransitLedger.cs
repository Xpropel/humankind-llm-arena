using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // This index is separate from receipt scoring. Never retain the tool text or a request.
    sealed record RouteRelease(int Call,int Receiver,int Slot,int Count,int SignedChars,int Leading,int Trailing,
        int ClockChars,string ActionSha,string ReceiptSha);
    readonly Dictionary<J,RouteRelease?> routeReleases=[];

    // The caller verified the request digests and provider tool inventory. Pin the full ordered
    // assistant echo and result block, not only membership in the same set of tool IDs.
    void NoteTransitRelease(J from,J to,J sent,J received,J[] stream,J[] issued,HashSet<string> menu,HashSet<string> duplicates)
    {
        int t=from.I("Turn"),e=from.I("EmpireIndex"),r=from.I("Round"),left=from.I("CallSequence"),right=to.I("CallSequence");
        var digests=from.List("ReturnedToolDigests").Select(z=>z.Value()).ToArray();
        if(left<1 || right<=left || t<1 || e is <0 or >3 || r<1 || !Valid(from) || !Valid(to) ||
            from.S("PhaseKind")!="Interactive" || to.S("PhaseKind")!="Interactive" ||
            from.I("SubPhaseIndex")!=1 || to.I("SubPhaseIndex")!=1 || to.I("Turn")!=t || to.I("EmpireIndex")!=e ||
            to.I("Round")!=r+1 || from.I("CallIndexWithinTurn")<1 || from.I("CallIndexWithinTurn")+1!=to.I("CallIndexWithinTurn") ||
            from.S("ServedModel")!=to.S("ServedModel") || stream.FirstOrDefault(x=>x.I("CallSequence")>left).I("CallSequence")!=right ||
            !OneToOne(issued,digests) || !ContiguousToolResults(received,issued,1))return;
        var messages=received.List("messages").ToArray();
        var ids=issued.Select(z=>z.S("ToolCallId")).ToHashSet(StringComparer.Ordinal);
        int at=Array.FindIndex(messages,z=>z.S("role")=="assistant" && z.List("tool_calls").Any(x=>ids.Contains(x.S("id"))));
        if(at<0 || at+issued.Length>=messages.Length ||
            messages.Count(x=>x.S("role")=="tool" && ids.Contains(x.S("tool_call_id")))!=issued.Length)return;
        var echoed=messages[at].List("tool_calls").ToArray();
        for(int j=0;j<issued.Length;j++){
            var tool=issued[j];var msg=messages[at+j+1];
            string id=tool.S("ToolCallId"),name=tool.S("ToolName");
            if(duplicates.Contains(id) || tool.I("ProviderCallSequence")!=left || !Binds(tool,t,e,r,digests,menu) ||
                !digests[j].Same(ToolDigest(id,name,tool.S("ArgumentsJson"))) || !TypedEcho(echoed[j],tool) ||
                msg.S("role")!="tool" || msg.S("tool_call_id")!=id ||
                msg.P("name").Known() && msg.S("name")!=name)return;
        }
        for(int j=0;j<issued.Length;j++){
            var tool=issued[j];var d=tool.P("Delivery");string name=tool.S("ToolName");
            if(name=="move_army" && deniedMapPairs.ContainsKey(tool)){
                DeniedMapWindow(tool,from,to,sent,messages[at+j+1].S("content"),j,issued.Length,
                    at+issued.Length==messages.Length-1);
                continue;
            }
            if(name is not ("army_upkeep" or "move_army" or "upgrade_outpost") || tool.I("OrderRows")!=1 ||
               tool.I("VerifiedActions")!=1 || !tool.B("Succeeded") || tool.S("ErrorCode")!="" ||
               tool.P("IsEndTurnGate").ValueKind!=JsonValueKind.False ||
               tool.P("PendingVerification").ValueKind!=JsonValueKind.False || !QueueReceiptKey(tool.S("ReceiptId")))continue;
            string action=tool.S("ToolCallId"),key=tool.S("ReceiptId"),wire=messages[at+j+1].S("content");
            if(VerifiedBody(d,wire) is not {} body || TransitRecipient(from,to,tool,stream,issued.Length,body) is not {Immediate:true} echo ||
                orders.Where(x=>x.S("ReceiptId").Same(key)).Take(2).ToArray() is not [var row] ||
                row.S("ActionId")!=action || !AttemptIds(row,tool,1,0,1) || !SuccessfulOrder(row) ||
                row.S("ActionType")!=(name=="move_army"?"move_army":name=="upgrade_outpost"?"evolve_outpost_to_city":"further_actions") ||
                row.S("OrderType")!=(name=="move_army"?"OrderGoTo":name=="upgrade_outpost"?"OrderSettlementEvolveToCity":"OrderFurtherActions") ||
                row.S("VerificationMessage") is not {Length:>0} verified || verified.TrimEnd()!=verified)continue;
            if(!live && !preparation && j+1==issued.Length && name is ("move_army" or "army_upkeep") && to.P("PreviousMoveSegments").Known())
                NoteMoveSegments(from,to,sent,received,issued,messages,at,row,body);
            int tail=wire.Length-body.Length;
            if(name=="move_army" && at+issued.Length==messages.Length-1 && !d.P("MovementAlert").Known() &&
               !d.P("OrderText").Known() && body=="SUCCESS: "+verified)
                NoteNextMoveOffer(tool,received,echo,j+1,issued.Length,body.Length,tail);
            if(tail!=0 && (j+1!=issued.Length ||
                m.At("RedactedConfig.PlayerRoundsPerTurn").ValueKind!=JsonValueKind.Number ||
                !wire[body.Length..].StartsWith("\n\n[T"+t+" E"+e+" turn response "+(r+1)+"/"+m.P("RedactedConfig").I("PlayerRoundsPerTurn")+"] ",StringComparison.Ordinal) ||
                !TextRetirementClock(sent.List("messages").LastOrDefault(),wire[body.Length..],t,e,r,d.I("ReturnedFrame"),"","",false)))continue;
            string expected="SUCCESS: "+verified;
            if(name=="upgrade_outpost"){
                if(row.S("ActionType")=="evolve_outpost_to_city" && row.S("OrderType")=="OrderSettlementEvolveToCity" &&
                   !d.P("OrderText").Known() && !d.P("MovementAlert").Known() && UpgradeFaithEnvelope(body,verified) &&
                   !upgradeFaithReleases.TryAdd(tool,new(left,right,j+1,issued.Length,body.Length,0,
                       body.Length-expected.Length,tail,echo.ActionSha,echo.ReceiptSha)))upgradeFaithReleases[tool]=null;
                continue;
            }
            int lead=0,extra=0;
            if(d.P("OrderText").Known()){
                if(name!="move_army" || FramedBody(d,body,"move_army",verified)!=expected)continue;
                lead=Math.Max(0,d.At("OrderText.Leading").I("Chars"));
                extra=body.Length-lead-expected.Length;
            }else if(d.P("MovementAlert").Known() || body!=expected)continue;
            if(!routeReleases.TryAdd(tool,new(left,right,j+1,issued.Length,body.Length,lead,extra,tail,
                echo.ActionSha,echo.ReceiptSha)))routeReleases[tool]=null;
        }
    }

    RouteRelease? LinkedRouteReceipt(TransitOrder leg)
    {
        var x=leg.Result;
        var cmd=orders[leg.Index];string id=cmd.S("ActionId"),key=cmd.S("ReceiptId");
        if(!leg.Delivered || !FullyReturned(x) || !transitProviders.Contains(x.Sequence) ||
            tools.Where(v=>v.S("ReceiptId").Same(key)).Take(2).ToArray() is not [var tool] ||
            !routeReleases.TryGetValue(tool,out var y) || y==null || y.Call!=x.Sequence ||
            y.ActionSha!=Digest(id) || y.ReceiptSha!=Digest(key) || !transitProviders.Contains(y.Receiver) ||
            calls.Where(c=>c.I("CallSequence")==x.Sequence).Take(2).ToArray() is not [var from] ||
            calls.Where(c=>c.I("CallSequence")==y.Receiver).Take(2).ToArray() is not [var to] ||
            !SignPassage(from) || !SignPassage(to) || from.I("Turn")!=x.Turn || from.I("EmpireIndex")!=x.Seat ||
            from.I("Round")!=x.Round || to.I("Round")!=x.Round+1)return null;
        if(x.Action=="move_army"){
            if(!transitProofs.TryGetValue(leg.Target,out var evidence) || !evidence.ExplicitWarning ||
               evidence.Echo is not {Immediate:true} proof || proof.Issued!=x.Sequence || proof.Received!=y.Receiver ||
               proof.Tools!=y.Count || proof.ActionSha!=y.ActionSha || proof.ReceiptSha!=y.ReceiptSha)return null;
        }else if(x.Action!="further_actions" || !siteReceiptCalls.TryGetValue(tool,out int exact) ||
            exact!=y.Receiver || !deploymentReaders.TryGetValue(tool,out int ordered) || ordered!=y.Receiver ||
            leg.Target.ExistingMarch is not {Length:>0 and <=6} group ||
            group.Any(z=>z.Selection!="Continue" || z.MatchedReceipt!="OwnRouteDetails"))return null;
        return y;
    }

    // A position at the later destination is distinct from attribution to this selection.
    // Only check the published same-seat boundaries. Never infer what happened in a gap.
    string? RouteEdgeConflict(TransitOrder left,TransitOrder right,string army)
    {
        var a=left.Result;var b=right.Result;
        var members=left.End.Roster.ToHashSet(StringComparer.Ordinal);
        for(int turn=a.Turn+1;turn<=b.Turn;turn++){
            if(!armyOpenings.TryGetValue((turn,a.Seat),out var opening) ||
                !UniquePositive(opening.Published.Select(v=>v.P("ArmyGuid").Value())))return "OpeningRosterUnknown";
            foreach(var actor in opening.Published){
                if(actor.P("ArmyGuid").Value()==army)continue;
                var other=actor.List("Units").Select(u=>u.P("UnitGuid").Value()).ToArray();
                if(actor.I("OwnerEmpireIndex")!=a.Seat || !HasRows(actor,"Units") ||
                    actor.I("UnitsTotalCount")!=other.Length || !UniquePositive(other))return "OpeningRosterUnknown";
                if(other.Any(members.Contains))return "OpeningMemberConflict";
            }
        }
        // The host can parse an army number with leading zeroes. Here numeric equivalence
        // can stop an attribution, never qualify an order, an actor or a receipt.
        bool Touches(J args){
            if(args.ValueKind!=JsonValueKind.Object)return false;
            foreach(var p in args.EnumerateObject()){
                bool entity=p.Name=="entityGuid";
                bool formation=entity || p.Name.Contains("army",StringComparison.OrdinalIgnoreCase);
                bool unit=entity || p.Name is "unitGuid" or "unitGuids" or "units" or "observedRoster" or "targetRoster";
                if(!formation && !unit)continue;
                foreach(string part in p.Value.Value().Split(',')){
                    if(!ulong.TryParse(part,System.Globalization.NumberStyles.Integer,
                        System.Globalization.CultureInfo.InvariantCulture,out ulong id))continue;
                    string value=id.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    if(formation && army==value || unit && members.Contains(value))return true;
                }
            }
            return false;
        }
        for(int i=0;i<orders.Length;i++){
            var cmd=orders[i];int turn=cmd.I("Turn");
            bool between=i>left.Index && i<right.Index;
            if(i==left.Index || i==right.Index || cmd.I("EmpireIndex")!=a.Seat ||
               !between && (turn<a.Turn || turn>b.Turn) || !Touches(cmd.P("Parameters")))continue;
            if(between)return "InterveningSelection";
            if(!attemptLinks.TryGetValue(cmd,out var links) || links is not [var prior])return "UnboundActorOrder";
            if(i<left.Index && turn<=a.Turn && prior.Call<a.Sequence ||
               i>right.Index && turn>=b.Turn && prior.Call>b.Sequence)continue;
            return "AmbiguousOrderSequence";
        }
        return null;
    }

    sealed record RouteTraceOrder(int Turn,int Call,int InputFrame,int Frame,long InputObservation,long ReturnedObservation,
        int PreRevision,int PostRevision,int From,int To,int? BeforeGoal,int? AfterGoal,int Members,string Fact,
        int Issues,bool CleanPair,bool ExclusionFree,string OriginalReceipt,bool LegacyNextDetailFlag,RouteRelease? Exact,string? AssociationConflict);
    sealed record RouteTraceRow(int Turn,int Seat,int Sequence,string? Army,int? Target,string Boundary,string LastObservation,
        bool LaterArrival,bool LaterReceipt,bool EveryOrderReceipt,RouteTraceOrder[] Orders)
    {
        public bool AtGoalEndpoint=>Orders is [..,{Fact:"LaterAtGoalRouteEnded"}];
        public bool? UnambiguousLinks=>Orders.Length<2?null:Orders.All(z=>z.AssociationConflict==null);
    }

    // TransitHistoryOf is the only source of edges. It matches each exact AsOf sample, all members,
    // the previous destination, both orders and any intervening turn opening before accepting an edge.
    RouteTraceRow TransitLedgerRow(Outcome entry,TargetAssessment proof)
    {
        List<TransitOrder> chain=[];
        var history=TransitHistoryOf(entry,proof,chain);
        var facts=new List<RouteTraceOrder>();
        var later=history.Later.Where(z=>z.LaterSequence!=null).ToArray();
        string? conflict=null;
        RouteTraceRow End(bool arrived=false,bool received=false)=>new(entry.Turn,entry.Seat,entry.Sequence,
            history.Army,history.Target,history.Boundary,history.LastObservation,arrived && conflict==null,received,
            facts.Count==chain.Count && facts.Count==later.Length+1 && facts.Count>1 && conflict==null && facts.All(x=>x.Exact!=null),facts.ToArray());
        if(chain.Count==0 || chain.Count!=later.Length+1 || history.Target is not int goal || history.Army is not {} id)return End();
        for(int j=0;j<chain.Count;j++){
            var order=chain[j];var a=order.Start;var b=order.End;var x=order.Result;
            var status=orders[order.Index].P("PathResultStatus");
            if(status.Known() && (status.ValueKind!=JsonValueKind.String || status.GetString() is not ("" or "Success")))break;
            string fact;
            if(j==0)fact="PostedStillActive";
            else{
                var step=later[j-1];
                if(step.LaterSequence!=x.Sequence || step.Frame!=x.Frame || step.Tile!=b.At || step.ListedGoal!=b.Destination ||
                   a.Destination!=goal || x.Sequence<=chain[j-1].Result.Sequence ||
                   !a.Roster.SequenceEqual(chain[0].Start.Roster) || !b.Roster.SequenceEqual(a.Roster) ||
                   order.Target.ExistingMarch?.Where(z=>z.Army==id).Take(2).ToArray() is not [var row] ||
                   row.Previous!=goal || row.Origin!=a.At || row.Current!=b.At || a.At==b.At)break;
                fact=step.Observation switch {
                    "AtTargetEnded" when x.Action=="further_actions" && b.Destination==null && b.At==goal=>"LaterAtGoalRouteEnded",
                    "Active" when x.Action=="further_actions" && b.Destination==goal && b.At!=goal=>"MovedStillActive",
                    "StoppedShort" when x.Action=="further_actions" && b.Destination==null && b.At!=goal=>"StoppedOffGoal",
                    "Redirect" when x.Action=="move_army" && b.Destination is int current && current!=goal=>"DistinctGoalNewOrder",
                    "Reissue" when x.Action=="move_army" && b.Destination==goal=>"SameGoalNewOrder",
                    _=>""
                };
                if(fact=="")break;
                conflict??=RouteEdgeConflict(chain[j-1],order,id);
            }
            facts.Add(new(x.Turn,x.Sequence,x.InputFrame,x.Frame,a.Clock.Sequence,b.Clock.Sequence,a.Source.Snapshot.I("Revision"),
                b.Source.Snapshot.I("Revision"),a.At,b.At,a.Destination,b.Destination,a.Roster.Length,fact,
                x.Issues,x.Issues==0 && VerifiedPair(x.Before,x.After),ZeroExclusions(x.Before,x.After),
                x.Receipt,DetailedNext(x),LinkedRouteReceipt(order),conflict));
        }
        return End(facts.Count==chain.Count && facts[^1].Fact=="LaterAtGoalRouteEnded",
            facts.Count==chain.Count && facts.Count>1 && facts[^1].Exact!=null);
    }

    object TransitReceiptLinks()
    {
        var rows=directTargets.Where(q=>q.Order.Action=="move_army" &&
            (q.Order.State=="InTransit" || q.Evidence.State=="InTransit"))
            .Select(q=>TransitLedgerRow(q.Order,q.Evidence)).ToArray();
        return new{DiagnosticOnly=true,OriginalArrivalCredit=false,NewScoreCredit=0,
            Scope="Observed endpoints only. Later receipts require the exact issued reply in the immediately following same-seat batch. A new selection ends the old chain. A missing route has no inferred cause.",
            Eligible=rows.Length,AtGoalEndpoints=rows.Count(z=>z.AtGoalEndpoint),LaterAtGoal=rows.Count(z=>z.LaterArrival),
            LaterAtGoalWithLaterReceipt=rows.Count(z=>z.LaterArrival && z.LaterReceipt),
            LaterAtGoalWithEveryReceipt=rows.Count(z=>z.LaterArrival && z.EveryOrderReceipt),
            ActiveContinuationSteps=rows.Sum(z=>z.Orders.Count(q=>q.AssociationConflict==null && q.Fact=="MovedStillActive")),
            ActiveStepsWithReceipt=rows.Sum(z=>z.Orders.Count(q=>q.AssociationConflict==null && q.Fact=="MovedStillActive" && q.Exact!=null)),
            RedirectsWithBothReceipts=rows.Count(z=>z.EveryOrderReceipt && z.Orders.Any(q=>q.Fact=="DistinctGoalNewOrder")),
            Redirects=rows.Count(z=>z.UnambiguousLinks==true && z.Orders.Any(q=>q.Fact=="DistinctGoalNewOrder")),Rows=rows};
    }
}
