using System.Globalization;
using System.Text;
using J=System.Text.Json.JsonElement;
using System.Text.Json;
using static Source;

internal sealed partial class Trial
{
    sealed record LaggingSite(J Order,J Execution,J Tool,bool Warning);
    readonly List<LaggingSite> laggingSites=[];
    readonly List<object> delayedSites=[];

    void RetainDelayedSite(J a,J receipt,J tool,string body,string? delivery)
    {
        const string tag="[SettleTurnPending]";
        if(a.S("Outcome")!="PendingOrUnverified" || a.S("ActionType")!="found_outpost" ||
            a.S("OrderType") is not ("OrderArmySettle" or "OrderArmyConvertToCity") ||
            !(a.S("VerificationMessage").Contains(tag,StringComparison.Ordinal) ||
              a.S("Message").Contains(tag,StringComparison.Ordinal)))return;
        bool warning=delivery==null && body.StartsWith("WARNING [PendingOrUnverified] "+tag,StringComparison.Ordinal) &&
            body.Contains($"Army {a.At("Parameters.armyGuid").Value()} ") &&
            body.Contains($"tile {a.At("Parameters.tileIndex").Value()},") && Digest(body).Same(tool.At("Delivery.BodySha256").Value());
        laggingSites.Add(new(a,receipt,tool,warning));
    }

    static bool OriginMatches(J row,J a,J pre,J post,int tile,string army,bool city,string game,string load)
    {
        return row.I("Schema")==1 && row.S("ActionId")!="" && row.S("ActionId")==a.S("ActionId") &&
            row.S("OrderType")==a.S("OrderType") && row.S("ActionAuditHash").Length==64 && row.S("ActionAuditHash").Same(a.S("Hash")) &&
            row.S("GameId")==game && row.S("LoadId")==load && row.I("Seat")==a.I("EmpireIndex") &&
            row.I("OriginTurn")==a.I("Turn") && row.I("OriginPreFrame")==pre.I("SandboxFrame") &&
            row.I("OriginPostFrame")==post.I("SandboxFrame") && row.S("OriginPreSha256").Same(pre.S("Sha256")) &&
            row.S("OriginPostSha256").Same(post.S("Sha256")) && row.P("ArmyGuid").Value()==army &&
            row.I("TileIndex")==tile && row.P("ConvertIntoCity").ValueKind==(city?JsonValueKind.True:JsonValueKind.False);
    }

    static bool NativeSiteOnArrival(SimulationWitness a,SimulationWitness b,string army,int tile,string id,string status)
    {
        if(!WitnessPair(a,b,a.Turn,a.Viewer,a.Frame,b.Frame) || !PositiveId(id) || !PositiveId(army) ||
           tile<0 || tile>=(long)a.Width*a.Height || status is not ("Camp" or "City" or "BeingSettled") ||
           new[]{a,b}.Any(p=>p.Actual.I("EconomicReadback")!=1 || !HasRows(p.Actual,"Settlements") ||
            !HasRows(p.Actual,"Armies") || p.Actual.List("Settlements").Any(x=>TileOf(x,p)<0)))return false;
        var founder=Identified(a.Actual,"Armies",army);
        var remaining=b.Actual.List("Armies").Where(x=>x.P("Id").Value()==army).ToArray();
        if(TileOf(founder,a)!=tile || remaining.Length>1 || remaining.Any(x=>TileOf(x,b)!=tile))return false;
        if(a.Actual.List("Settlements").Any(x=>TileOf(x,a)==tile || x.P("Id").Value()==id))return false;
        var entries=b.Actual.List("Settlements").Where(x=>TileOf(x,b)==tile || x.P("Id").Value()==id).Take(2).ToArray();
        return entries is [var site] && site.P("Id").Value()==id && TileOf(site,b)==tile && site.S("Status")==status;
    }

    static bool LaterDisclosure(SitePanel row,int seat,int t,int origin,int seq,int obs,DateTimeOffset? at,string id,string status,int x,int y)=>
        row.AsOf && row.Matched && row.Body.Length==64 && row.Turn==t && row.Seat==seat &&
        row.Frame>=origin && row.Sequence>seq && row.Observation>obs && obs>=0 && at!=null && row.Captured>at &&
        row.Id==id && row.Status==status && row.X==x && row.Y==y;

    void ReviewDelayedSites()
    {
        var ledger=ReadRows("deferred_settlement_receipts.jsonl");
        foreach(var group in ledger.GroupBy(q=>q.S("ActionId"))){
            if(laggingSites.Count(x=>x.Order.S("ActionId")==group.Key)!=1)
                CheckValue("DeferredSettlement",group.First().I("OriginTurn"),group.First().I("Seat"),0,-1,
                    "UniqueOrigin","bound","",live?"Pending":"Mismatch");
        }
        foreach(var entry in laggingSites){
            var a=entry.Order;var tool=entry.Tool;var p=a.P("Parameters");
            int t=a.I("Turn"),e=a.I("EmpireIndex"),r=a.I("Round"),seq=tool.I("ProviderCallSequence");
            string key=a.S("ActionId"),army=p.S("armyGuid");
            var records=ledger.Where(j=>j.S("ActionId")==key).ToArray();
            var pair=views.Where(j=>j.S("ActionId")==key && j.S("ActionType")=="found_outpost" &&
                j.I("Seat")==e && j.I("Turn")==t && j.S("ToolName")=="found_outpost").OrderBy(x=>x.I("Seq")).ToArray();
            void Report(string name,string disposition,int frame=-1)=>CheckValue("DeferredSettlement",t,e,r,frame,name,
                "bound",disposition=="Match"?"bound":"",disposition);
            if(pair.Length!=2 || pair[0].S("Stage")!="pre_action" || pair[1].S("Stage")!="post_verify" ||
                pair[0].I("Seq")>=pair[1].I("Seq") || !SuccessfulOrder(a) || !SuccessfulOrder(entry.Execution) ||
                !PositiveId(army) || !int.TryParse(p.S("tileIndex"),NumberStyles.None,CultureInfo.InvariantCulture,out int tile) || tile<0 ||
                !bool.TryParse(p.S("convertIntoCity"),out bool city) || (a.S("OrderType")=="OrderArmyConvertToCity")!=city ||
                orders.Count(x=>x.S("ActionId")==key || x.S("Hash").Same(a.S("Hash")))!=1){
                Report("Command","Mismatch");continue;
            }
            var first=pair[0];var early=pair[1];int frame=early.I("SandboxFrame");
            var before=DecodeVerifiedView(first.S("RelativePath"),t,e,first.I("SandboxFrame"),first.S("Sha256"),false);
            var post=DecodeVerifiedView(early.S("RelativePath"),t,e,frame,early.S("Sha256"),false);
            int width=before.At("Meta.WorldWidth").GetInt32(),height=before.At("Meta.WorldHeight").GetInt32();
            static int Counter(J v)=>v.At("Meta.ObservationSequence").Known()?v.P("Meta").I("ObservationSequence"):v.P("Meta").I("SeatObservationSequence");
            var args=Parse(tool.S("ArgumentsJson"));
            bool input=width>0 && height>0 && tile<(long)width*height && frame>first.I("SandboxFrame") &&
                post.At("Meta.WorldWidth").D()==width && post.At("Meta.WorldHeight").D()==height &&
                args.P("armyId").Value()==army && args.S("mode") is "" or "direct" && args.B("convertIntoCity")==city &&
                args.I("x")==tile%width && args.I("y")==tile/width && tool.At("Delivery.InputFrame").D()==first.I("SandboxFrame") &&
                tool.At("Delivery.ReturnedFrame").D()==frame && tool.At("Delivery.ReturnedObservation").D()==post.At("Meta.SeatObservationSequence").D() &&
                new[]{before,post}.All(v=>HasRows(v,"Settlements") && !v.List("Settlements").Any(x=>x.I("TileIndex")==tile));
            if(!input || records.Length>2 || records.Length>0 && (records[0].S("EventKind")!="Opened" ||
                records[0].S("Status")!="PendingNextTurn") || records.Any(item=>!OriginMatches(item,a,first,early,tile,army,city,game,load) ||
                item.I("OriginPreObsSeq")!=Counter(before) || item.I("OriginPostObsSeq")!=Counter(post))){
                Report("Origin","Mismatch",frame);continue;
            }
            if(records.Length<2){
                string why=live?"Pending":records.Length==1?"WaitingForLaterView":"Missing";
                Report("Resolution",why,frame);delayedSites.Add(new{Turn=t,Seat=e,Sequence=seq,Early=frame,entry.Warning,Resolution=why});continue;
            }

            var closed=records[1];int seen=closed.I("ObservedTurn"),final=closed.I("ObservedFrame");
            string status=closed.S("Status");
            if(closed.S("EventKind")!="Resolved" || seen<t || final<=frame ||
                status is not ("SettledObserved" or "UnsettledAtNextTurn") ||
                closed.S("ObservedSha256").Length!=64 || closed.S("ObservedSha256").Same(first.S("Sha256")) ||
                closed.S("ObservedSha256").Same(early.S("Sha256")) || closed.I("ObservedObsSeq")<=Counter(post) ||
                closed.P("TerritoryIndex").D()!=records[0].P("TerritoryIndex").D()){
                Report("Observation","Mismatch",frame);continue;
            }
            string obs=closed.S("ObservedSha256");
            var attached=views.Where(x=>x.I("Seat")==e && x.I("Turn")==seen && x.I("SandboxFrame")==final &&
                x.S("Sha256").Same(obs) && x.I("Seq")>early.I("Seq")).ToArray();
            string file=closed.S("ObservedRelativePath");
            bool start=file.Length==0 && openings.TryGetValue((seen,e),out int f) && f==final;
            if(start)file=$"turns/turn_{seen:D4}/empire_{e}/human_view.json.gz";
            else if(file.Length==0 || !attached.Any(x=>x.S("RelativePath")==file)){
                Report("RetainedView","NoUniqueSource",final);continue;
            }
            var v=DecodeVerifiedView(file,seen,e,final,obs,start);
            if(!HasRows(v,"Settlements") || !HasRows(v,"UnavailableSections") || v.List("UnavailableSections").Any() ||
                Counter(v)!=closed.I("ObservedObsSeq") || Encoding.UTF8.GetByteCount(v.GetRawText())!=closed.I("ObservedBytes") ||
                v.At("Meta.WorldWidth").D()!=width || v.At("Meta.WorldHeight").D()!=height) {
                Report("RetainedView","Mismatch",final);continue;
            }
            int x=tile%width,y=tile/width;
            var towns=v.List("Settlements").Where(c=>c.I("TileIndex")==tile).ToArray();
            var cells=v.P("Map").List("ExploredHexTiles").Where(c=>c.I("TileIndex")==tile).ToArray();
            if(status=="UnsettledAtNextTurn"){
                bool absent=seen>t && towns.Length==0 && cells is [var current] && current.S("VisibilityState")=="LiveVisible" &&
                    current.I("Column")==x && current.I("Row")==y;
                Report("VisibleAbsence",absent?"Match":"Mismatch",final);
                delayedSites.Add(new{Turn=t,Seat=e,Sequence=seq,Early=frame,entry.Warning,Resolution=status,ConfirmedAbsent=absent});
                continue;
            }
            string id=closed.P("SettlementGuid").Value(),kind=closed.S("SettlementStatus");
            int territory=closed.I("ObservedTerritoryIndex");
            bool target=PositiveId(id) && territory>=0 && (!closed.P("TerritoryIndex").Known()||closed.I("TerritoryIndex")==territory) &&
                towns is [var town] && town.P("SettlementGuid").Value()==id && town.S("Status")==kind &&
                (city?kind=="City":kind is "Camp" or "BeingSettled" or "City") &&
                town.I("Column")==x && town.I("Row")==y && town.I("MainTerritoryIndex")==territory &&
                v.List("Settlements").Count(s=>s.P("SettlementGuid").Value()==id)==1 &&
                cells is [var hex] && hex.I("TerritoryIndex")==territory && hex.I("Column")==x && hex.I("Row")==y &&
                !before.List("Settlements").Any(s=>s.P("SettlementGuid").Value()==id);
            Report("RetainedView",target?"Match":"Mismatch",final);
            if(!target)continue;
            bool pairFound=directByView.TryGetValue(first.S("Sha256"),out var source);
            pairFound&=directByView.TryGetValue(early.S("Sha256"),out var landing);
            bool independent=pairFound && NativeSiteOnArrival(source!,landing!,army,tile,id,kind);
            var later=sitePanels.Where(v=>LaterDisclosure(v,e,t,frame,seq,post.P("Meta").I("SeatObservationSequence"),
                Stamp(post.P("Meta"),"CapturedAtUtc"),id,kind,x,y)).OrderBy(p=>p.Sequence).FirstOrDefault();
            var intervening=views.Where(v=>v.I("Seat")==e && v.I("Seq")>early.I("Seq") && v.I("SandboxFrame")<=final &&
                v.S("Stage")=="pre_action" && v.S("ActionType") is "found_outpost" or "goto_and_settle").Any(v=>
                    orders.Any(o=>o.S("ActionId")==v.S("ActionId") && Dispatched(o) && o.At("Parameters.tileIndex").Value()==tile.ToString()));
            var support=independent && !intervening && later!=null && entry.Warning;
            delayedSites.Add(new{Turn=t,Seat=e,Sequence=seq,Early=frame,Tile=tile,Army=army,Site=id,entry.Warning,
                Resolution=status,VerifiedLaterSite=target,ObservedTurn=seen,ObservedFrame=final,Opening=start,ObservationSha256=obs,
                NativeAtReceipt=independent,InterveningSameSite=intervening,LaterPlayerRead=later,SupportedDelayedResult=support});
        }
    }
}
