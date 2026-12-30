using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    // Diagnostics only. A simultaneous battle alert and a host-added response
    // counter are never purchase evidence. Keep no request, text or game IDs.
    sealed record ReplacementWire(TransitEcho Echo,string Battle,int Extra,string SignedDigest);
    sealed record ReplacementRead(int Turn,int Seat,int Round,int SourceCall,int Receiver,int From,int At,
        int InputObservation,int ReturnedObservation,int SignedChars,int ExtraChars,
        decimal Paid,decimal Balance,decimal SuccessorQuote,string NoticeStatus);
    readonly Dictionary<J,ReplacementWire> replacementWires=[];
    readonly List<ReplacementRead> replacementReads=[];
    object ReplacementReport()=>new{
        DiagnosticOnly=true,ScoreCredit=0,FeedbackCredit=0,TargetCredit=0,
        OriginalOrderText="Unbound",OriginalFeedback="Mismatch",PrintedConstructionIds=false,
        LocationEvidence="SameVisibleDistrictAndRetainedQueue",NativeEvidence="SettlementQueueAndTreasuryOnly",
        Scope="Only an already matched payment and queue. Location uses the player's map and roster. "+
            "Payment is for the removed head. The new same-name head is a quote. "+
            "The main receipt printed neither construction ID. Battle telemetry is excluded.",
        Rows=replacementReads.Where(r=>transitProviders.Contains(r.SourceCall) && transitProviders.Contains(r.Receiver)).ToArray()
    };

    static ReplacementWire? ReplacementEnvelope(J first,J next,J[] stream,J sent,J received,
        J[] batch,J tool,J[] messages,string body,int limit)
    {
        int t=first.I("Turn"),e=first.I("EmpireIndex"),r=first.I("Round");
        bool Clock(J x,int n)=>Valid(x) && UniqueKeys(x) && x.S("PhaseKind")=="Interactive" &&
            x.I("SubPhase")==1 && x.I("SubPhaseIndex")==1 && x.I("CallIndexWithinTurn")==n && x.I("Round")==n;
        var d=tool.P("Delivery");
        string id=tool.S("ToolCallId");
        if(batch.Length!=1 || !batch[0].Equals(tool) || tool.S("ToolName")!="city_buyout" ||
           !UniqueKeys(tool) || !FieldFalse(tool,"IsEndTurnGate") || tool.S("ErrorCode")!="" ||
           tool.I("OrderRows")!=1 || tool.I("VerifiedActions")!=1 || !tool.B("Succeeded") ||
           !FieldFalse(tool,"PendingVerification") || !QueueReceiptKey(tool.S("ReceiptId")) ||
           string.IsNullOrWhiteSpace(id) || !UpperDigest(d.S("BodySha256")) ||
           d.At("OrderText.Action").Value()!="buyout_construction" || d.I("ReturnedFrame")<=d.I("InputFrame") ||
           t<=0 || e is <0 or >3 || r<2 || limit is <6 or >100 || r>limit-4 ||
           !Clock(first,r) || !Clock(next,r+1) || first.S("ServedModel")!=next.S("ServedModel") ||
           first.S("RequestSha256")==next.S("RequestSha256") ||
           !OneToOne(batch,first.List("ReturnedToolDigests").Select(k=>k.Value()).ToArray()) ||
           !CivicPanelMenu(first,sent,out var old) || !CivicPanelMenu(next,received,out var menu) ||
           !old.Contains("city_buyout") || !old.Add("battle_command") || !old.SetEquals(menu) ||
           TransitRecipient(first,next,tool,stream,1,body) is not {Immediate:true} echo ||
           !ContiguousToolResults(received,batch,1) || messages is not [var reply])return null;
        var all=received.List("messages").ToArray();
        if(!CivicBatchEcho(first,batch,all) || !UniqueKeys(reply) || !SameData(all[^1],reply) ||
           all.Count(q=>q.S("role")=="tool" && q.S("tool_call_id")==id)!=1 ||
           reply.S("role")!="tool" || reply.S("tool_call_id")!=id ||
           reply.P("name").Known() && reply.S("name")!="city_buyout" ||
           VerifiedBody(d,reply.S("content"))!=body || body.Length!=d.I("BodyChars") ||
           body.Contains("turn response ",StringComparison.OrdinalIgnoreCase))return null;
        var prior=sent.List("messages").LastOrDefault();
        string extra=reply.S("content")[body.Length..];
        if(extra.Length is <1 or >2048)return null;
        string battle=Match(extra,@" ActiveBattle ([1-9][0-9]{0,19})\.\z");
        if(!PositiveId(battle) || !UniqueKeys(prior) ||
           !prior.S("content").Contains($"\n\n[T{t} E{e} turn response {r}/{limit}] {limit-r+1} response(s) left including this one.",StringComparison.Ordinal) ||
           !TextRetirementClock(prior,extra,t,e,r,d.I("ReturnedFrame"),battle,MajorBattleMenu,false))return null;
        return new(echo,battle,extra.Length,d.S("BodySha256"));
    }

    static bool ReplacementBattle(ActionWitness w,string leader,string battle)
    {
        if(leader.Split('\n') is not [var label,var data,MajorNotice,"",""] ||
           !EnvelopeNotice(leader,true) || !PositiveId(battle) ||
           leader.Split(Notice).Length!=2 || leader.Split(Detail).Length!=2 ||
           new[]{"SUCCESS:","Native completion","Native payment","Own cityId=","Later cityId=",
               "constructionId=","districtId=","Treasury","Money=","MoneyPrice=","MoneyAffordable=",
               "District (","Queue empty","Head [","Updated this turn","Buyout estimates","Affected City Shifts",
               "Empire Macro Shift","ERA STAR PROGRESS","Independent People "}
           .Any(k=>leader.Contains(k,StringComparison.OrdinalIgnoreCase)))return false;
        string? previous=null;
        foreach(var v in new[]{w.Before,w.After}){
            var m=v.P("Meta");
            if(v.P("Military").List("ActiveBattles").ToArray() is not [var b] ||
               b.P("BattleGuid").Value()!=battle || b.S("BattleState")!="Confirmation" ||
               !FieldFalse(b,"IsFinished") || b.I("DefenderEmpireIndex")!=w.Seat ||
               !b.P("ViewerTurn").B("OwnContenderVerified") ||
               b.P("ViewerTurn").I("EmpireIndex")!=w.Seat || !FieldFalse(b.P("ViewerTurn"),"OwnConfirmationReady") ||
               b.At("ViewerTurn.BattleState").Value()!="Confirmation")return false;
            int width=m.I("WorldWidth"),site=b.I("BattleTileIndex"),left=b.I("AttackerEmpireIndex");
            if(width<=0 || site<0 || site>=(long)width*m.I("WorldHeight") ||
               left<0 || left>=m.I("NumberOfMajorEmpires") || left==w.Seat)return false;
            string point=$"\u0060battleId=\"{battle}\"\u0060 @ ({site%width},{site/width})";
            string state=$"State=\u0060Confirmation\u0060, Attacker=E{left} ";
            if(!label.StartsWith(Notice+point+" ("+state,StringComparison.Ordinal) ||
               !data.StartsWith(Detail+point+" | "+state,StringComparison.Ordinal) ||
               new[]{label,data}.Any(s=>s.Split($" vs Defender=E{w.Seat} (You)").Length!=2 ||
                   s.Split("battleId=").Length!=s.Split($"battleId=\"{battle}\"").Length) ||
               previous!=null && previous!=point+state)return false;
            previous=point+state;
        }
        return true;
    }

    // This is a visible same-ID extension replacement, not a formerly empty
    // site or an Exploitation hidden by the map overlay. Do not infer a second
    // payment when the next head has the very same definition.
    static decimal? ReplacementHead(ActionWitness w,CashPurchase c)
    {
        var am=w.Before.P("Meta");var bm=w.After.P("Meta");
        int width=am.I("WorldWidth"),height=am.I("WorldHeight");
        if(c is not {Queued:true,Tile:int tile,Item:"Extension_Base_PublicOrder",Influence:null} ||
           c.Paid<=0 || c.After<0 || c.Before-c.After!=c.Paid || c.Before>int.MaxValue ||
           width<=0 || height<=0 || tile<0 || tile>=(long)width*height ||
           !VisiblePurchase(c,w.After,w.Before) || Vacant(c) || ConvertedPurchase(c,w.Before,w.After) ||
           am.P("EmpireGuid").ValueKind!=JsonValueKind.Number || !PositiveId(am.P("EmpireGuid").Value()) ||
           !SameData(am.P("EmpireGuid"),bm.P("EmpireGuid")) || am.I("NumberOfMajorEmpires")<=w.Seat ||
           am.I("NumberOfMajorEmpires")!=bm.I("NumberOfMajorEmpires") ||
           am.P("WorldWrap").ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
           !SameData(am.P("WorldWrap"),bm.P("WorldWrap")) ||
           OrderedState(w.Before,w.T,w.Seat,c.City) is not {} a || OrderedState(w.After,w.T,w.Seat,c.City) is not {} b ||
           b.Rows.Length<1 || a.Rows.Length!=b.Rows.Length+1)return null;
        var removed=a.Rows[0];var next=b.Rows[0];
        int other=next.I("TargetTileIndex");
        if(removed.P("ConstructionId").Value()!=c.Construction || removed.I("TargetTileIndex")!=tile ||
           next.P("ConstructionId").Value()==c.Construction || other<0 || tile==other ||
           new[]{removed,next}.Any(q=>q.S("Category")!="ExtensionDistrict" || q.S("DefinitionName")!=c.Item) ||
           DirectHeadPrice(removed,c.Before)!=c.Paid || DirectHeadPrice(next,c.After) is not decimal quote ||
           quote<=c.After || quote==c.Paid || !a.Rows.Skip(1).Zip(b.Rows).All(p=>
               SameQueueItem(p.First,p.Second,false) && p.First.S("Category")==p.Second.S("Category") &&
               p.First.I("TargetColumn")==p.Second.I("TargetColumn") && p.First.I("TargetRow")==p.Second.I("TargetRow")))return null;
        string? district=null;int region=-1;
        foreach(bool last in new[]{false,true}){
            var view=last?w.After:w.Before;
            var city=last?c.Last:c.First;var map=view.P("Map");var m=view.P("Meta");
            string name=last?c.Item:"Extension_Base_Industry";
            if(!UniqueKeys(view) || m.S("BridgeVersion")!="0.6.20" || m.P("WorldSeed").ValueKind!=JsonValueKind.Null ||
               !HasRows(view,"UnavailableSections") || view.List("UnavailableSections").Any() ||
               view.At("Economy.FixedPointScale").D()!=1000 || !map.B("HexTilesIncluded") ||
               view.List("Settlements").Any(t=>!HasRows(t,"Districts") || !HasRows(t,"ConstructionQueue")) ||
               city.List("Districts").Where(x=>x.I("TileIndex")==tile).ToArray() is not [var d] ||
               d.S("DefinitionName")!=name || d.S("DistrictType")!="Extension" || d.S("InactiveFlags")!="None" ||
               !FieldFalse(d,"ExtractResource") || d.I("Column")!=tile%width || d.I("Row")!=tile/width ||
               d.P("DistrictGuid").ValueKind!=JsonValueKind.Number || !PositiveId(d.P("DistrictGuid").Value()))return null;
            district??=d.P("DistrictGuid").Value();
            bool Related(J x)=>x.I("TileIndex")==tile || x.P("DistrictGuid").Value()==district;
            if(d.P("DistrictGuid").Value()!=district ||
               view.List("Settlements").SelectMany(t=>t.List("Districts")).Count(Related)!=1 ||
               map.List("ExploredHexTiles").Where(x=>x.I("TileIndex")==tile ||
                  x.P("VisibleDistrictGuid").Value()==district).ToArray() is not [var h] ||
               h.S("VisibilityState")!="LiveVisible" || h.P("VisibleDistrictGuid").Value()!=district ||
               h.S("DistrictName")!=name || h.I("TileIndex")!=tile || h.I("Column")!=tile%width || h.I("Row")!=tile/width ||
               h.I("TerritoryIndex")<0 || last && region!=h.I("TerritoryIndex"))return null;
            region=h.I("TerritoryIndex");
            if(map.List("ExploredTerritories").Where(x=>x.I("TerritoryIndex")==region).ToArray() is not [var land] ||
               land.I("OwnerEmpireIndex")!=w.Seat || land.P("SettlementGuid").Value()!=c.City ||
               land.I("SettlementCenterTileIndex")!=city.I("TileIndex"))return null;
            var queues=view.List("Settlements").SelectMany(t=>t.List("ConstructionQueue")).ToArray();
            if(queues.Count(q=>q.I("TargetTileIndex")==tile || q.P("ConstructionId").Value()==c.Construction)!=(last?0:1) ||
               queues.Count(q=>q.I("TargetTileIndex")==other || q.P("ConstructionId").Value()==next.P("ConstructionId").Value())!=1)return null;
        }
        return quote;
    }

    // Enter only after the original assessment. Nothing here alters ExactReceiver,
    // PurchaseEnvelope, FeedbackFacts or the previously selected native clocks.
    void NoteReplacement(ActionWitness w,J tool,J row,J pre,J post,TargetAssessment target,Check[] facts)
    {
        if(!replacementWires.TryGetValue(tool,out var wire) ||
           target is not {State:"Match",Evidence:"NativePaymentAndQueueWithCompletionReceipt"} ||
           target.Pre!=pre.S("Sha256") || target.Post!=post.S("Sha256") ||
           !FaithIndex(pre,w,w.Before,"pre_action") || !FaithIndex(post,w,w.After,"post_settle") ||
           pre.I("Seq")>=post.I("Seq") || pre.S("Sha256").Same(post.S("Sha256")) ||
           !directByView.TryGetValue(pre.S("Sha256"),out var a) || !directByView.TryGetValue(post.S("Sha256"),out var b) ||
           a.NativeSha256!=target.NativeBefore || b.NativeSha256!=target.NativeAfter ||
           a.Snapshot.I("Turn")!=w.T || b.Snapshot.I("Turn")!=w.T ||
           a.Snapshot.I("Frame")!=pre.I("SandboxFrame") || b.Snapshot.I("Frame")!=w.Frame ||
           !WitnessPair(a,b,w.T,w.Seat,pre.I("SandboxFrame"),w.Frame) || a.Scale!=1000 ||
           a.Snapshot.S("Game")!=game || a.Snapshot.S("Load")!=load || b.Snapshot.S("Game")!=game || b.Snapshot.S("Load")!=load ||
           w.Before.At("Meta.GameId").Value()!=game || w.Before.At("Meta.LoadId").Value()!=load ||
           !(Stamp(w.Before.P("Meta"),"CapturedAtUtc")<Stamp(b.Snapshot,"BeganUtc")) ||
           facts.Count(k=>k.Stage=="PurchaseEnvelope" && k.Key=="OrderText" && k.Status=="Unbound")!=1 ||
           facts.Count(k=>k.Stage=="FeedbackFacts" && k.Key==w.Kind+".CityItemPaymentHeadAndBalance" &&
               k.Status=="Mismatch" && k.Expected=="yes" && k.Seen=="no")!=1 ||
           facts.Count(k=>k.Stage=="ExecutionPair" && k.Status=="Match")!=1 ||
           tools.Count(x=>x.S("ReceiptId").Same(tool.S("ReceiptId")))!=1 ||
           orders.Count(x=>x.S("ReceiptId").Same(tool.S("ReceiptId")) || x.S("ActionId")==row.S("ActionId"))!=1 ||
           ReadReplacement(w,tool,row,wire) is not {} report)return;
        replacementReads.Add(report);
    }

    static ReplacementRead? ReadReplacement(ActionWitness w,J tool,J row,ReplacementWire wire)
    {
        var d=tool.P("Delivery");var echo=wire.Echo;
        if(w.Delivery!=null || w.ExactReceiver!=0 || w.Phase!=1 || w.Kind!="buyout_construction" ||
           w.Order!="OrderBuyoutConstructionAt" || !echo.Immediate || echo.Tools!=1 || echo.Received<=echo.Issued ||
           echo.Issued!=tool.I("ProviderCallSequence") || echo.Round!=w.Round+1 ||
           echo.ActionSha!=Digest(tool.S("ToolCallId")) || echo.ReceiptSha!=Digest(tool.S("ReceiptId")) ||
           wire.SignedDigest!=Digest(w.Body) || wire.Extra<=0 || w.Args.I("index")!=0 ||
           !UniqueKeys(tool) || !UpperDigest(d.S("BodySha256")) || d.S("BodySha256")!=wire.SignedDigest ||
           !OwnSingleActionBound(w,row,tool,0,1,"city_buyout") || !DraftCancellationClock(tool,w.Before,w.After) ||
           !UniqueKeys(w.Primary) || !SuccessfulOrder(row) || w.Primary.I("OutcomeKind")!=1 ||
           !SameData(row.P("ObservedBuyout"),w.Primary.P("ObservedBuyout")) ||
           row.S("VerificationMessage")!=w.Primary.S("VerificationMessage") ||
           new[]{"MovementAlert","ReadAlert","PanelAlert","March"}.Any(k=>d.P(k).Known()) ||
           CashEvidence(w,w.Primary) is not {} c || tool.S("TargetKey")!=c.City+":queue" ||
           ReplacementHead(w,c) is not decimal next || BoundOrderBody(w,tool) is not {} core ||
           core!="SUCCESS: "+w.Primary.S("VerificationMessage") || w.Body.Split("SUCCESS:").Length!=2 ||
           w.Body.Any(x=>x!='\n' && (char.IsControl(x) || x is '\u2028' or '\u2029')))return null;
        int left=d.At("OrderText.Leading").I("Chars");
        int right=d.At("OrderText.Trailing").I("Chars");
        if(left<=0 || right<=0 || left+core.Length+right!=w.Body.Length ||
           !ReplacementBattle(w,w.Body[..left],wire.Battle))return null;
        string tail=w.Body[^right..];
        if(core.Split('\n') is not [_,_,var progress] ||
           DirectDistrictStars(w)!="\n"+progress || progress.Length==0 ||
           BuyoutDetail(core,c,d.I("InputFrame"),w.Frame)!=true ||
           !PurchaseText(core+tail,c,w.Frame) || BuyoutJobs(c.Last) is not {Length:>0} ||
           tail.Split('\n') is not ["",var wallet,var forecast,var changes] ||
           wallet!="- **Updated this turn** Money="+Number(c.After) ||
           !forecast.StartsWith($"- Buyout estimates F{w.Frame}, each from {Number(c.After)} Money | ",StringComparison.Ordinal) ||
           !changes.StartsWith("  - *Affected City Shifts vs previous observation \u0060[L2.4]\u0060*: ",StringComparison.Ordinal) ||
           CashNotices(w,c,tail)!="EndpointsReproduced")return null;
        return new(w.T,w.Seat,w.Round,echo.Issued,echo.Received,d.I("InputFrame"),w.Frame,
            d.I("InputObservation"),d.I("ReturnedObservation"),w.Body.Length,wire.Extra,
            c.Paid,c.After,next,"ReproducedFromOwnEndpoints");
    }
}
