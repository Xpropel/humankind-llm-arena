using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using K=System.Text.Json.JsonValueKind;
using static Source;

internal sealed partial class Trial
{
    // This optional statistic is disjoint from the legacy reconstruction table.
    // Keep no page, selector, order identifier, or archive path after the batch.
    sealed record InterposedPair(int Turn,int Seat,int Sent,int Received);
    readonly List<InterposedPair> interposedPairs=[];

    // The input here is the verified pre-action view of the final movement.
    // Hash two fragments. Do not construct a player page from expired advice.
    static string? InterposedCard(J tool,string wire,J input,RetiredStamp read,int current)
    {
        int t=tool.I("Turn"),e=tool.I("EmpireIndex");
        var d=tool.P("Delivery");var m=input.P("Meta");var proof=d.P("ArmyPanel");
        if(!DecisionKeys(tool) || !UniqueKeys(tool) || !DecisionKeys(d) || t<1 || e is <0 or >3 || read.Frame<0 || read.Frame>=current ||
           tool.S("ToolName")!="view_panel" || tool.S("TargetKey")!="military" || !ResearchToolBound(tool,read,read,0) ||
           d.P("PanelAlert").Known() || d.P("Range").Known() || d.P("Route").Known() || d.P("MapPage").Known() ||
           !WakeMoveArgs(tool,2,out var args) || args.S("tab")!="military" || !DecimalId(args.S("targetId")) ||
           !DecisionKeys(proof) || proof.I("Viewer")!=e || proof.I("Turn")!=t || proof.I("Frame")!=read.Frame ||
           proof.I("Requested")!=1 || proof.I("Ambiguous")!=0 || proof.List("Rows").ToArray() is not [var card] ||
           !DecisionKeys(card) || RosterNumber(card.P("Id")).ToString()!=args.S("targetId") ||
           m.I("Turn")!=t || m.I("EmpireIndex")!=e || CivicPanelClock(m,"")!=read || !m.B("IsAlive") ||
           !HasRows(input,"UnavailableSections") || input.List("UnavailableSections").Any() ||
           !input.P("Military").List("ActiveBattles").Any() || wire.Length is <1 or >1000000 ||
           char.IsWhiteSpace(wire[^1]) || VerifiedBody(d,wire)!=null)return null;
        string id=args.S("targetId");
        if(input.P("Military").List("OwnArmies").Where(a=>a.P("ArmyGuid").Value()==id).Take(2).ToArray() is not [var own] ||
           !DecisionKeys(own) || !KnownPosition(ArmyMark(own),m.I("WorldWidth"),m.I("WorldHeight"),e) ||
           RosterNumber(own.P("ArmyGuid")).ToString()!=id || card.I("Column")!=own.I("Column") || card.I("Row")!=own.I("Row") ||
           card.P("Territory").Known() && card.I("Territory")!=own.I("TerritoryIndex"))return null;

        string label=$"[Player view T{t} E{e} F{read.Frame}]\n";
        string shown=$"[Superseded T{t} E{e} F{read.Frame}. Historical observation only. Use the current controls at F{current}, or refresh before acting.]\n";
        const string page="[Panel page 1/1]";
        if(!wire.StartsWith(shown+page+"\n",StringComparison.Ordinal) || tool.S("StateDiffSummary")!=page ||
           wire.Length-shown.Length+label.Length!=d.I("BodyChars"))return null;
        string rest=wire[shown.Length..];
        if(MixedWordingHeader(rest) || rest.LastIndexOf("[Panel page",StringComparison.OrdinalIgnoreCase)!=0 ||
           rest.Replace("\r\n","\n").Any(c=>c!='\n' && char.IsControl(c) || c is '\u2028' or '\u2029') ||
           new[]{"[Previous phase]","Previous battle command status (","Previous round control was",
             "No current unit input for this seat.","No \u0060battle_command\u0060 available (","You can end this side's round directly with",
             "[RoundCapNotice"," response(s) left including this one.","[Dynamic Palette Update"}
             .Any(marker=>rest.Contains(marker,StringComparison.Ordinal)) ||
           rest.Split('\n').Where(ArmyHeader).Take(2).ToArray() is not [var army] ||
           !army.StartsWith($"- **Own Army \u0060armyId={id}\u0060** @ ({card.I("Column")},{card.I("Row")}) ",StringComparison.Ordinal))return null;
        using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(Encoding.UTF8.GetBytes(label));
        hash.AppendData(Encoding.UTF8.GetBytes(rest));
        return Convert.ToHexString(hash.GetHashAndReset())==d.S("BodySha256")?id:null;
    }

    // The two panels share the exact input observation of the move. The preceding
    // disband read is older, even though the simulation frame did not advance.
    static bool InterposedClocks(J[] batch,RetiredStamp first,RetiredStamp final,out RetiredStamp read)
    {
        read=default;
        if(batch.Length!=4 || CivicPanelClock(batch[0].P("Delivery"),"Returned") is not {} released ||
           CivicPanelClock(batch[3].P("Delivery"),"Input") is not {} page ||
           CivicPanelClock(batch[3].P("Delivery"),"Returned")!=final ||
           CivicPanelClock(batch[0].P("Delivery"),"Input")!=first || first.Frame>=released.Frame ||
           released.Frame!=page.Frame || page.Frame>=final.Frame || released.Observation>=page.Observation ||
           !DecisionOrdered(first,released) || !DecisionOrdered(released,page) || !DecisionOrdered(page,final) ||
           batch.Skip(1).Take(2).Any(x=>CivicPanelClock(x.P("Delivery"),"Input")!=page ||
               CivicPanelClock(x.P("Delivery"),"Returned")!=page))return false;
        read=page;return true;
    }

    // The legacy batch reader has already verified menu names, both request
    // clocks, one-to-one tool digests, historical labels and the three gate
    // checks for all four slots. Require the typed replies in provider order.
    static bool InterposedWire(J source,J next,J sent,J received,J[] batch,J[] echoes,J[] wires,
        HashSet<string> repeated,Check[] receipts,RetiredStamp read,RetiredStamp final,int limit)
    {
        int t=source.I("Turn"),e=source.I("EmpireIndex"),r=source.I("Round"),seq=source.I("CallSequence");
        if(batch.Length!=4 || echoes.Length!=4 || wires.Length<5 || limit-r<=2 ||
           !ProjectionKey(source,t,e,r) || !ProjectionKey(next,t,e,r+1) ||
           !UniqueKeys(sent) || !UniqueKeys(received) || Digest(sent.GetRawText())!=source.S("RequestSha256") ||
           Digest(received.GetRawText())!=next.S("RequestSha256") ||
           !source.B("ParallelToolCallsWireSent") || !sent.B("parallel_tool_calls") ||
           !next.B("ParallelToolCallsWireSent") || !received.B("parallel_tool_calls") ||
           receipts is not [{Key:"army_upkeep",Status:"Match"},{Key:"view_panel",Status:"Mismatch"},
               {Key:"view_panel",Status:"Mismatch"},{Key:"move_army",Status:"Match"}] ||
           DecisionUtc(source,"TimestampUtc") is not {} latest)return false;
        var hashes=source.List("ReturnedToolDigests").Select(z=>z.Value()).ToArray();
        var menu=source.List("ActiveTools").Select(z=>z.Value()).ToHashSet(StringComparer.Ordinal);
        if(!OneToOne(batch,hashes) || !menu.Contains("end_turn"))return false;
        for(int i=0;i<4;i++){
            var x=batch[i];var d=x.P("Delivery");var echo=echoes[i];var answer=wires[wires.Length-4+i];
            string id=x.S("ToolCallId"),name=x.S("ToolName"),text=answer.S("content");
            var c=receipts[i];bool panel=i is 1 or 2;
            if(!DecisionKeys(x) || !UniqueKeys(x) || !DecisionKeys(d) || !Binds(x,t,e,r,hashes,menu) ||
               repeated.Contains(id) || x.I("ProviderCallSequence")!=seq || !x.B("Succeeded") || x.S("ErrorCode")!="" ||
               !FieldFalse(x,"IsEndTurnGate") || !FieldFalse(x,"PendingVerification") ||
               x.P("SubPhaseIndex").ValueKind!=K.Undefined && x.I("SubPhaseIndex")!=1 ||
               x.P("PhaseKind").ValueKind!=K.Undefined && x.S("PhaseKind")!="Interactive" ||
               hashes[i]!=ToolDigest(id,name,x.S("ArgumentsJson")) || !TypedEcho(echo,x) || echo.I("index")!=i ||
               echo.S("type")!="function" || answer.S("role")!="tool" || answer.S("tool_call_id")!=id ||
               answer.P("name").Known() && answer.S("name")!=name || wires.Count(k=>k.S("tool_call_id")==id)!=1 ||
               sent.List("messages").Any(k=>k.S("tool_call_id")==id || k.List("tool_calls").Any(z=>z.S("id")==id)) ||
               d.I("Schema")!=1 || d.I("BodyChars")<1 || !UpperDigest(d.S("BodySha256")) ||
               DecisionUtc(d,"InputCapturedAtUtc")==null || DecisionUtc(d,"ReturnedCapturedAtUtc")==null ||
               DecisionUtc(x,"TimestampUtc") is not {} at || at<latest || at<Stamp(d,"ReturnedCapturedAtUtc") ||
               c.Turn!=t || c.Seat!=e || c.Round!=r || c.Frame!=d.I("ReturnedFrame") ||
               c.Frame!=(i==3?final:read).Frame || c.Key!=name || c.Expected!="complete" || c.Seen!=(panel?"altered":"complete"))return false;
            latest=at;
            if(!panel && (VerifiedBody(d,text) is not {} signed || char.IsWhiteSpace(signed[^1]) ||
               text[signed.Length..]!=(i==0?"":MoneyNoticeClock(t,e,r+1,limit,final.Frame))))return false;
        }
        return SupersededBeforeRequest(latest,next);
    }

    sealed record InterposedOrder(J Start,J End,string Army,ulong Owner);
    InterposedOrder? InterposedAnchor(J tool,J order,Outcome outcome,bool move)
    {
        int t=tool.I("Turn"),e=tool.I("EmpireIndex"),r=tool.I("Round");
        string id=tool.S("ToolCallId"),key=tool.S("ReceiptId"),kind=move?"move_army":"disband_units";
        var o=tool.P("Observation");var d=tool.P("Delivery");var p=order.P("Parameters");
        if(!QueueReceiptKey(key) || tools.Count(x=>x.S("ReceiptId").Same(key))!=1 ||
           orders.Count(x=>x.S("ReceiptId").Same(key) || x.S("ToolCallId")==id || x.S("ActionId")==id)!=1 ||
           tool.I("VerifiedActions")!=1 || !DecisionKeys(o) || o.S("GameId")!=game || o.S("LoadId")!=load ||
           o.I("Turn")!=t || o.I("EmpireIndex")!=e || o.List("ActionIds").ToArray() is not [var item] || item.Value()!=id ||
           !AttemptIds(order,tool,1,0,1) || order.S("ActionId")!=id || order.S("ActionType")!=kind ||
           order.S("OrderType")!=(move?"OrderGoTo":"OrderDisbandUnits") || order.I("SubPhase")!=r ||
           order.S("PhaseKind")!="Interactive" || order.S("Outcome")!="Applied" || !SuccessfulOrder(order) ||
           !evidenceBySeat.TryGetValue((t,e),out var cache) || cache[key].ToArray() is not [var execution] ||
           !AlignExecution(order,execution.row,0,1,out var raw) || !DecisionKeys(raw) ||
           outcome.Turn!=t || outcome.Seat!=e || outcome.Round!=r || outcome.Sequence!=tool.I("ProviderCallSequence") ||
           outcome.Action!=kind || outcome.Tool!=tool.S("ToolName") || outcome.Ordinal!=0 || !FullyReturned(outcome) ||
           outcome.State!="Match" || outcome.Acknowledged!="Match" || outcome.Issues!=0 ||
           CivicPanelClock(d,"Input") is not {} a || CivicPanelClock(d,"Returned") is not {} b ||
           outcome.InputFrame!=a.Frame || outcome.Frame!=b.Frame || o.I("InputFrame")!=a.Frame || o.I("ReturnedFrame")!=b.Frame ||
           views.Where(x=>x.S("ActionId")==id).ToArray() is not [var pre,var post] ||
           pre.I("Seq")<1 || pre.I("Seq")>=post.I("Seq") ||
           DecisionUtc(pre,"TimestampUtc") is not {} first || DecisionUtc(post,"TimestampUtc") is not {} last ||
           DecisionUtc(order,"TimestampUtc") is not {} logged || DecisionUtc(tool,"TimestampUtc") is not {} completed ||
           a.Time>=first || first>=b.Time || b.Time>=last || last>logged || logged>completed)return null;
        // Global sequence numbers can be interleaved. An intervening player
        // observation can never replace this player's action or observation.
        ulong Owner(J index,string stage,RetiredStamp at){
            string hash=index.S("Sha256");
            return index.I("Turn")==t && index.I("Seat")==e && index.S("Stage")==stage &&
                index.S("ActionType")==kind && index.S("ToolName")==tool.S("ToolName") &&
                index.I("SandboxFrame")==at.Frame && FieldFalse(index,"Deduplicated") && EraEntrySha(hash) &&
                EchoedProjectClock(index,at.Observation,at.Time) &&
                decisionImages.Where(x=>!x.Opening && x.Turn==t && x.Seat==e && x.Frame==at.Frame &&
                    x.Clock==at).ToArray() is [var image] && image.Digest.Same(hash)?image.Owner:0;
        }
        ulong owner=Owner(pre,"pre_action",a);
        if(owner==0 || Owner(post,"post_settle",b)!=owner)return null;
        var args=Parse(tool.S("ArgumentsJson"));string army=args.S("armyId");
        if(!DecisionKeys(args) || !DecimalId(army))return null;
        if(move){
            if(!MoveSelection(args,p,m.I("WorldWidth"),m.I("WorldHeight")))return null;
        }else{
            var claim=raw.P("ObservedDisband");
            if(!WholeObject(args,3) || args.S("op")!="disband" || args.S("armyId")!=p.S("entityGuid") ||
               !DecimalId(args.S("units")) || args.S("units")!=p.S("unitGuids") || !WholeObject(p,2) ||
               claim.S("ReleaseType")!="Disbanded" || claim.I("UnitsBefore")!=1 || claim.P("ArmyGuid").Value()!=army ||
               claim.List("RemovedUnitGuids").ToArray() is not [var unit] || unit.Value()!=args.S("units"))return null;
        }
        return new(pre,post,army,owner);
    }

    void NoteInterposedCards(J source,J next,J sent,J received,J[] batch,J[] echoes,J[] messages,
        HashSet<string> repeated,Check[] receipt,int offset,RetiredStamp first,RetiredStamp final,int limit)
    {
        if(receipt is not [{Key:"army_upkeep"},{Key:"view_panel"},{Key:"view_panel"},{Key:"move_army"}])return;
        int t=source.I("Turn"),e=source.I("EmpireIndex"),r=source.I("Round"),seq=source.I("CallSequence");
        try{
            if(!InterposedClocks(batch,first,final,out var read) ||
               !InterposedWire(source,next,sent,received,batch,echoes,messages,repeated,receipt,read,final,limit) ||
               checks.Skip(offset).Where(x=>x.Stage=="HistoricalPanel").ToArray() is not [var historicalA,var historicalB] ||
               new[]{historicalA,historicalB}.Any(k=>k.Turn!=t || k.Seat!=e || k.Round!=r || k.Frame!=read.Frame ||
                   k.Key!="RetiredAt" || k.Status!="UnverifiedRetirement") ||
               orders.Where(a=>a.I("Turn")==t && a.I("EmpireIndex")==e && a.I("SubPhaseIndex")==1 && a.I("Round")==r)
                   .ToArray() is not [var drop,var move] ||
               outcomes.Where(z=>z.Sequence==seq).ToArray() is not [var removed,var moved] ||
               InterposedAnchor(batch[0],drop,removed,false) is not {} left ||
               InterposedAnchor(batch[3],move,moved,true) is not {} right || left.Owner!=right.Owner ||
               left.End.I("Seq")>=right.Start.I("Seq") ||
               views.Where(k=>k.I("Seat")==e && k.I("Seq")>=left.Start.I("Seq") && k.I("Seq")<=right.End.I("Seq"))
                   .Count()!=4)return;
            var index=right.Start;
            var page=DecodeVerifiedView(index.S("RelativePath"),t,e,read.Frame,index.S("Sha256"),false);
            var meta=page.P("Meta");
            if(!DecisionKeys(meta) || meta.S("BridgeVersion")!="0.6.20" || meta.P("WorldSeed").Known() ||
               RosterNumber(meta.P("EmpireGuid"))!=right.Owner || meta.I("WorldWidth")!=m.I("WorldWidth") ||
               meta.I("WorldHeight")!=m.I("WorldHeight") ||
               InterposedCard(batch[1],messages[^3].S("content"),page,read,final.Frame) is not {} firstId ||
               InterposedCard(batch[2],messages[^2].S("content"),page,read,final.Frame) is not {} secondId ||
               !UniquePositive([left.Army,firstId,secondId,right.Army]))return;
            interposedPairs.Add(new(t,e,seq,next.I("CallSequence")));
        }catch(Exception err) when(err is JsonException or InvalidDataException or IOException or ArgumentException
            or InvalidOperationException or OverflowException or UnauthorizedAccessException){
            // Optional evidence cannot change a primary error or fill an absent observation.
        }
    }

    object WithInterposedCards(object original,SupersededBatch[] prior)
    {
        bool Bound(InterposedPair pair,int seq)=>calls.Where(x=>x.I("CallSequence")==seq).ToArray() is [var call] &&
            DecisionRequest(call,seq,pair.Turn,pair.Seat) && DecisionPoint(call.P("DecisionView")) is {} stamp &&
            DecisionUtc(call,"TimestampUtc") is {} done && DecisionOrder(call,seq,pair.Turn,pair.Seat,stamp,done);
        int n=interposedPairs.Count(p=>interposedPairs.Count(q=>q.Sent==p.Sent || q.Received==p.Received)==1 &&
            !prior.Any(x=>x.Sent==p.Sent || x.Received==p.Received) && Bound(p,p.Sent) && Bound(p,p.Received));
        if(n==0)return original;
        var node=JsonSerializer.SerializeToNode(original)!.AsObject();
        node["InterposedArmyPanels"]=JsonSerializer.SerializeToNode(new{Batches=n,Panels=2*n,
            ScoreCredit=0,DeliveryCredit=0,CurrentPanelCredit=0,ExecutionCredit=0,
            Scope="Two expired army cards between verified orders. Only the historical heading differs from each signed digest. "+
                "This does not verify present visibility, host advice, order effects or receipt of the original body. The original mismatches remain."});
        return node;
    }
}
