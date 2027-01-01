using System.Text.Json;
using System.Text.RegularExpressions;
using J=System.Text.Json.JsonElement;
using static Source;
internal sealed partial class Trial
{
    // Exact money purchases observed in both the processor and city view.
    // Population, project and completion-time charges need other rules.
    sealed record CashPurchase(string City,string Construction,string Item,bool Queued,int? Tile,
        decimal Paid,decimal? Influence,decimal Before,decimal After,J First,J Last);
    static decimal? PlayerCash(J view)
    {
        var e=view.P("Economy");
        var exact=NativeDecimal(e.P("MoneyStockRaw"),e.I("FixedPointScale"));
        return exact.HasValue && exact==e.P("MoneyStockExact").D() ? exact:null;
    }

    // The translator can use name, index or both. When the same district
    // occurs twice, only an explicit matching index or unique site binds it.
    static bool CashSelection(J arg,J command,J[] rows,string name,string id,int? tile)
    {
        if(rows.Length==0 || !UniqueKeys(arg) || !UniqueKeys(command) || arg.ValueKind!=JsonValueKind.Object ||
            command.ValueKind!=JsonValueKind.Object || command.EnumerateObject().Count()!=4 ||
            arg.EnumerateObject().Any(x=>x.Name is not ("cityId" or "mode" or "available" or "index" or "item" or "x" or "y")) ||
            arg.P("available").ValueKind is not (JsonValueKind.Undefined or JsonValueKind.False) ||
            command.S("constructionIndex")!="0" || command.S("constructionId")!=id || !PositiveId(id))return false;
        var head=rows[0];
        if(head.S("DefinitionName")!=name || head.P("ConstructionId").Value()!=id || head.I("QueueIndex")!=0 ||
            head.I("TargetTileIndex")!=(tile??-1))return false;
        bool Explicit(string key)=>arg.P(key).ValueKind!=JsonValueKind.Undefined;
        bool numbered=Explicit("index"),described=Explicit("item"),positioned=Explicit("x")||Explicit("y");
        if(numbered && arg.I("index")!=0)return false;
        if(!described)return numbered && !positioned;
        string text=arg.S("item").Trim();
        if(string.IsNullOrEmpty(text) || positioned && (tile==null || arg.I("x")<0 || arg.I("y")<0))return false;
        bool Matches(J q)=> (q.S("DefinitionName").Equals(text,StringComparison.OrdinalIgnoreCase) ||
                q.S("LocalizedName").Equals(text,StringComparison.OrdinalIgnoreCase)) &&
            (!positioned || q.I("TargetColumn")==arg.I("x") && q.I("TargetRow")==arg.I("y"));
        return Matches(head) && (numbered || rows.Count(Matches)==1);
    }

    static CashPurchase? CashEvidence(ActionWitness w,J ticket,bool recruited=false) =>
        ReadCashOrder(w,ticket,recruited,false);

    static CashPurchase? ReadCashOrder(ActionWitness w,J ticket,bool recruited,bool directDistrict)=>
        ReadCashSelection(w,ticket,recruited,directDistrict,false);

    static CashPurchase? ReadCashSelection(ActionWitness w,J ticket,bool recruited,bool directDistrict,bool directFood)
    {
        if(directFood && (recruited || directDistrict || w.Kind!="buyout_available_construction" ||
            ticket.At("ObservedBuyout.DefinitionName").Value()!="Repeatable_Food"))return null;
        var p=w.Parameters;var arg=w.Args;var tag=ticket.P("ObservedBuyout");
        var first=w.Before.P("Meta");var last=w.After.P("Meta");
        string place=p.S("settlementGuid"),id=tag.P("ConstructionId").Value(),name=tag.S("DefinitionName");
        bool queued=w.Kind=="buyout_construction";
        if(recruited && (queued || tag.P("CompletionPopulationInvestedExact").D() is not >0) ||
            !queued && w.Kind!="buyout_available_construction" ||
            w.Order!=(queued?"OrderBuyoutConstructionAt":"OrderBuyoutAvailableConstruction") ||
            !SuccessfulOrder(ticket) || ticket.S("OrderType")!=w.Order || ticket.S("ActionType")!=w.Kind ||
            ticket.S("ActionId")=="" || tag.S("ActionId")!=ticket.S("ActionId") || tag.S("OrderType")!=w.Order ||
            !PositiveId(place) || !PositiveId(id) || !MemoryName(name) || tag.P("SettlementGuid").Value()!=place ||
            arg.P("cityId").Value()!=place || arg.S("mode")!="money" || p.S("currency")!="Money" ||
            tag.S("HasBeenBuyWith")!="Money" || tag.S("OrderCurrencyType")!="Money" || !tag.B("Completed") ||
            !tag.B("HasBeenBoughtOut") || tag.S("FailureFlags")!="None" || tag.P("Project").Known() ||
            tag.P("MoneyPaidExact").D() is not decimal paid || paid<0 || paid>int.MaxValue ||
            tag.P("InfluencePaidExact").Known() && tag.P("InfluencePaidExact").D()!=0 ||
            tag.P("PopulationInvested").Known() || !recruited && tag.P("CompletionPopulationInvestedExact").Known() ||
            tag.P("CompletionMoneyPaidExact").Known())return null;
        if(tag.S("GameId")=="" || tag.S("LoadId")=="" || w.T<=0 || w.Seat<0 ||
            tag.I("ViewerEmpireIndex")!=w.Seat || tag.I("Turn")!=w.T ||
            first.I("SandboxFrame")<0 || last.I("SandboxFrame")!=w.Frame || first.I("SandboxFrame")>=w.Frame ||
            new[]{first,last}.Any(x=>x.I("EmpireIndex")!=w.Seat || x.I("Turn")!=w.T ||
                x.S("GameId")!=tag.S("GameId") || x.S("LoadId")!=tag.S("LoadId")) ||
            first.I("WorldWidth")!=last.I("WorldWidth") || first.I("WorldHeight")!=last.I("WorldHeight") ||
            PlayerCash(w.Before) is not decimal before || PlayerCash(w.After) is not decimal after)return null;
        J[] City(J v)=>v.List("Settlements").Where(c=>c.P("SettlementGuid").Value()==place).ToArray();
        if(City(w.Before) is not [var old] || City(w.After) is not [var now] ||
            old.S("Status")!="City" || now.S("Status")!="City" || old.I("TileIndex")<0 || old.I("TileIndex")!=now.I("TileIndex"))return null;
        var a=OrderedState(w.Before,w.T,w.Seat,place);var b=OrderedState(w.After,w.T,w.Seat,place);
        if(a==null || b==null || b.Rows.Any(x=>x.P("ConstructionId").Value()==id))return null;
        var kept=a.Rows.Skip(queued?1:0).ToArray();
        if(kept.Length!=b.Rows.Length || !kept.Zip(b.Rows).All(pair=>SameQueueItem(pair.First,pair.Second,false)))return null;
        int? tile=tag.P("TileIndex").Known()?tag.I("TileIndex"):null;
        if(directDistrict){
            if(queued || recruited || tile is not >=0 || a.Binding!=b.Binding ||
               a.Rows.Any(x=>x.P("ConstructionId").Value()==id || x.I("TargetTileIndex")==tile) ||
               a.Rows.Zip(b.Rows).Any(z=>z.First.S("Category")!=z.Second.S("Category")))return null;
            return new(place,id,name,false,tile,paid,tag.P("InfluencePaidExact").D(),before,after,old,now);
        }
        if(tile<0 || p.P("tileIndex").Known())return null;
        if(queued){
            if(!CashSelection(arg,p,a.Rows,name,id,tile))return null;
        }else if(tile.HasValue || !UniqueKeys(p) || !UniqueKeys(arg) || p.ValueKind!=JsonValueKind.Object ||
            arg.ValueKind!=JsonValueKind.Object || p.EnumerateObject().Count()!=3 || arg.EnumerateObject().Count()!=4 ||
            !arg.B("available") || p.S("constructibleName")!=name ||
            arg.S("item")!=name || a.Rows.Any(x=>x.P("ConstructionId").Value()==id) ||
            old.List("AvailableConstructions").Where(x=>x.S("DefinitionName")==name).ToArray() is not [var choice] ||
            choice.P("IsPositionable").ValueKind!=JsonValueKind.False ||
            choice.S("Category")!=(recruited?"Unit":directFood?"Repeatable":"SettlementImprovement"))return null;
        return new(place,id,name,queued,tile,paid,tag.P("InfluencePaidExact").D(),before,after,old,now);
    }

    // The original one-tool route proves payment without needing a later request.
    // In a mixed batch require every preceding read in the same verified input and
    // the exact, ordered tool block in the next request. Never grant receipt credit.
    bool DirectFoodBatch(ActionWitness w,J tool,J row,J source,Func<J,J> request)
    {
        int seq=source.I("CallSequence"),t=w.T,e=w.Seat,r=w.Round;
        var batch=tools.Where(x=>x.I("ProviderCallSequence")==seq).ToArray();
        var returned=source.List("ReturnedToolDigests").ToArray();
        if(batch.Length is <1 or >64 ||
            returned.Any(x=>x.ValueKind!=JsonValueKind.String))return false;
        var hashes=returned.Select(x=>x.Value()).ToArray();
        if(!OneToOne(batch,hashes) || !batch.Select(x=>ToolDigest(x.S("ToolCallId"),x.S("ToolName"),x.S("ArgumentsJson")))
            .SequenceEqual(hashes,StringComparer.OrdinalIgnoreCase))return false;
        if(batch.Length==1)return SameData(batch[0],tool);
        if(orders.Count(x=>x.I("Turn")==t && x.I("EmpireIndex")==e && x.I("Round")==r && x.I("SubPhaseIndex")==1)>1)
            return DirectFoodMultiOrderBatch(w,tool,row,source,batch,request);
        if(!SameData(batch[^1],tool))return false;
        if(w.Delivery!=null || w.Body=="" || !SignPassage(source) || source.I("CallIndexWithinTurn")<1 ||
            NoticePeriod(source) is not {} from ||
            CivicPanelClock(tool.P("Delivery"),"Input") is not {} before ||
            CivicPanelClock(tool.P("Delivery"),"Returned") is not {} after ||
            orders.Where(x=>x.I("Turn")==t && x.I("EmpireIndex")==e && x.I("Round")==r &&
                x.I("SubPhaseIndex")==1).Take(2).ToArray() is not [var only] || !SameData(only,row))return false;
        var receiver=calls.Where(c=>c.I("EmpireIndex")==e && c.I("CallSequence")>seq)
            .OrderBy(c=>c.I("CallSequence")).FirstOrDefault();
        int next=receiver.I("CallSequence");
        if(next<=seq || !Valid(receiver) || receiver.I("Turn")!=t || receiver.I("Round")!=r+1 ||
            receiver.I("SubPhaseIndex")!=1 || receiver.S("PhaseKind")!="Interactive" ||
            receiver.I("CallIndexWithinTurn")!=source.I("CallIndexWithinTurn")+1 ||
            receiver.S("ServedModel")!=source.S("ServedModel") || NoticePeriod(receiver) is not {} to ||
            w.ExactReceiver!=0 && w.ExactReceiver!=next)return false;

        // CompareMessages has checked the menu and the peer digests before the
        // final order is processed. The next response has not yet been audited.
        var trace=checks.Where(x=>x.Turn==t && x.Seat==e && x.Round==r).ToArray();
        foreach(string stage in new[]{"ChosenTool","ArgumentSchema","FeedbackInRequest","WholeFeedbackBody"}){
            var rows=trace.Where(x=>x.Stage==stage).ToArray();
            if(rows.Length!=batch.Length || rows.Where((x,i)=>x.Status!="Match" || x.Key!=batch[i].S("ToolName") ||
                stage=="WholeFeedbackBody" && x.Frame!=batch[i].P("Delivery").I("ReturnedFrame") ||
                stage=="ArgumentSchema" && x.Frame!=before.Frame).Any())return false;
        }
        J doc;
        try{doc=request(receiver);}
        catch(Exception ex) when(ex is JsonException or InvalidDataException or IOException or UnauthorizedAccessException){return false;}
        if(doc.ValueKind!=JsonValueKind.Object || !UniqueKeys(doc) || !Digest(doc.GetRawText()).Same(receiver.S("RequestSha256")) ||
            !ContiguousToolResults(doc,batch,1))return false;
        var ms=doc.List("messages").ToArray();
        int at=ms.Length-batch.Length-1;
        if(at<2 || ms[at].S("role")!="assistant")return false;
        var echo=ms[at].List("tool_calls").ToArray();
        var ids=batch.Select(x=>x.S("ToolCallId")).ToHashSet(StringComparer.Ordinal);
        if(echo.Length!=batch.Length || ms.Count(x=>x.S("role")=="tool" && ids.Contains(x.S("tool_call_id")))!=batch.Length ||
            tools.Any(x=>x.I("Turn")==t && x.I("EmpireIndex")==e && x.I("ProviderCallSequence")!=seq &&
                ids.Contains(x.S("ToolCallId"))))return false;
        var prior=from.Done;
        for(int i=0;i<batch.Length;i++){
            var x=batch[i];var proof=x.P("Delivery");var reply=ms[at+1+i];
            string key=x.S("ToolCallId"),name=x.S("ToolName"),text=reply.S("content");
            bool last=i==batch.Length-1;
            if(!UniqueKeys(x) || x.I("Turn")!=t || x.I("EmpireIndex")!=e || x.I("Round")!=r ||
                x.P("SubPhaseIndex").Known() && x.I("SubPhaseIndex")!=1 || !x.B("Succeeded") ||
                !FieldFalse(x,"IsEndTurnGate") || !FieldFalse(x,"PendingVerification") || x.S("ErrorCode")!="" ||
                DecisionUtc(x,"TimestampUtc") is not {} stamp || stamp<prior || stamp<(last?after:before).Time ||
                CivicPanelClock(proof,"Input")!=before || CivicPanelClock(proof,"Returned")!=(last?after:before) ||
                DecisionUtc(proof,"InputCapturedAtUtc")!=before.Time || DecisionUtc(proof,"ReturnedCapturedAtUtc")!=(last?after:before).Time ||
                !TypedEcho(echo[i],x) || reply.S("role")!="tool" || reply.S("tool_call_id")!=key ||
                reply.P("name").Known() && reply.S("name")!=name || VerifiedBody(proof,text) is not {Length:>0} signed ||
                string.IsNullOrWhiteSpace(signed) || signed.StartsWith("[Superseded T",StringComparison.Ordinal))return false;
            prior=stamp;
            if(!last){
                if(name is not ("view_panel" or "inspect_definition") || x.I("OrderRows")!=0 || x.I("VerifiedActions")!=0 ||
                    x.P("Observation").Known() || x.P("ReceiptId").Known() && (x.P("ReceiptId").ValueKind!=JsonValueKind.String || x.S("ReceiptId")!="") ||
                    proof.P("OrderText").Known() || proof.P("MovementAlert").Known() || signed!=text)return false;
            }else{
                if(signed!=w.Body || name!="city_buyout")return false;
                if(text.Length==signed.Length)continue;
                int limit=m.P("RedactedConfig").I("PlayerRoundsPerTurn");
                if(limit is <4 or >100 || r>=limit || text!=signed+FormattableString.Invariant(
                    $"\n\n[T{t} E{e} turn response {r+1}/{limit}] {limit-r} response(s) left including this one."))return false;
            }
        }
        return (to.Done-prior).Ticks/10000m-0.005m>=to.Ms;
    }

    // Payment and queue only. Do not pass this item to the generic cash,
    // building, production or queued-food evidence paths.
    CashPurchase? DirectFoodPayment(ActionWitness w,J tool,J row,int slot,int count,Func<J,J> request)
    {
        const string item="Repeatable_Food";
        string id=tool.S("ReceiptId");
        int seq=tool.I("ProviderCallSequence");
        var ticket=w.Primary;var tag=ticket.P("ObservedBuyout");
        if(w.Phase!=1 || w.Kind!="buyout_available_construction" || tag.S("DefinitionName")!=item ||
            !QueueReceiptKey(id) || !transitProviders.Contains(seq) ||
            calls.Where(x=>x.I("CallSequence")==seq).Take(2).ToArray() is not [var call] ||
            call.I("Turn")!=w.T || call.I("Round")!=w.Round || call.I("EmpireIndex")!=w.Seat ||
            call.S("PhaseKind")!="Interactive" || call.I("SubPhaseIndex")!=w.Phase ||
            tools.Count(x=>x.S("ReceiptId").Same(id))!=1 ||
            orders.Count(x=>x.S("ReceiptId").Same(id))!=1 ||
            !OwnSingleActionBound(w,row,tool,slot,count,"city_buyout") || !DraftCancellationClock(tool,w.Before,w.After) ||
            !DirectFoodBatch(w,tool,row,call,request) || !SuccessfulOrder(row) || !UniqueKeys(ticket) || !SameData(row.P("ObservedBuyout"),tag) ||
            ticket.I("OutcomeKind")!=1 || tool.S("ToolCallId")!=ticket.S("ActionId") ||
            tool.S("ErrorCode")!="" || !FieldFalse(tool,"IsEndTurnGate") ||
            JoinedNumber(tag.P("ConstructionId"))=="" || JoinedNumber(tag.P("SettlementGuid"))=="" ||
            new[]{"Project","TileIndex","CompletionMoneyPaidExact","CompletionPopulationInvestedExact","PopulationInvested"}
                .Any(k=>tag.P(k).ValueKind!=JsonValueKind.Null) ||
            ReadCashSelection(w,ticket,false,false,true) is not {Queued:false,Tile:null,Influence:0,After:>=0,Paid:>0} c ||
            c.Before-c.After!=c.Paid || (w.Args.S("cityId")!=c.City && JoinedNumber(w.Args.P("cityId"))!=c.City))return null;

        var m=w.Before.P("Meta");var n=w.After.P("Meta");
        int scale=w.Before.P("Economy").I("FixedPointScale");
        if(scale<=0 || JoinedNumber(m.P("EmpireGuid")) is not {Length:>0} owner || JoinedNumber(n.P("EmpireGuid"))!=owner ||
            m.I("NumberOfMajorEmpires")<=w.Seat || m.I("NumberOfMajorEmpires")!=n.I("NumberOfMajorEmpires") ||
            !ExactSite(c.First,c.Last,m.I("WorldWidth"),m.I("WorldHeight")))return null;

        bool Side(J view,J city,decimal money,bool after,out decimal influence,out decimal population)
        {
            influence=population=0;
            var meta=view.P("Meta");var econ=view.P("Economy");
            bool Mirror(string key,decimal value)=>econ.P(key).ValueKind==JsonValueKind.Number &&
                econ.P(key).TryGetSingle(out float shown) && float.IsFinite(shown) && shown==(float)value;
            if(meta.S("BridgeVersion")!="0.6.20" || !meta.B("IsAlive") || meta.P("WorldSeed").Known() ||
                !HasRows(view,"UnavailableSections") || view.List("UnavailableSections").Any() ||
                JoinedNumber(city.P("SettlementGuid"))!=c.City || !city.B("IsAbleToProduce") ||
                city.P("OwnerEmpireIndex").Known() && city.I("OwnerEmpireIndex")!=w.Seat ||
                econ.I("FixedPointScale")!=scale || !Mirror("MoneyStock",money) ||
                NativeDecimal(econ.P("InfluenceStockRaw"),scale) is not decimal stock ||
                econ.P("InfluenceStockExact").D()!=stock || !Mirror("InfluenceStock",stock) ||
                city.P("Population").D() is not decimal pop || pop<=0 || pop>=int.MaxValue || pop!=decimal.Truncate(pop) ||
                city.At("LiveMeasures.ExactYields.Population").D()!=pop)return false;
            influence=stock;population=pop;
            // The later quote is a separate observation. It need not be affordable.
            if(city.List("AvailableConstructions").Where(x=>x.S("DefinitionName").Same(item)).Take(2).ToArray() is not [var offer] ||
                offer.S("DefinitionName")!=item || offer.S("Category")!="Repeatable" || !offer.B("IsAvailable") ||
                !FieldFalse(offer,"IsPositionable") || !FieldFalse(offer,"IsSharedParticipation") ||
                !FieldFalse(offer,"IsEmpireWideConstruction") || !FieldFalse(offer,"IsArtificialWonder") ||
                offer.P("ProviderEmpireIndex").D()!=-1 || offer.S("FailureFlags")!="None" ||
                offer.S("FullFailureFlags") is not ("" or "None") || offer.P("CanBeBoughtOutWithMoney").ValueKind==JsonValueKind.False ||
                new[]{"MoneyInstantExact","InfluenceInstantExact","PopulationInstantExact"}.Any(k=>offer.P(k).D()!=0) ||
                offer.P("OrderMoneyBuyoutExact").D() is not decimal quote || quote<=0 || quote>=int.MaxValue/(decimal)scale ||
                quote!=offer.P("BuyoutMoneyExact").D() || !after && quote!=c.Paid ||
                offer.P("CanAffordMoneyBuyout").ValueKind!=(money>=quote?JsonValueKind.True:JsonValueKind.False))return false;
            // An empty status list alone is not proof of absence. Only inspect
            // a new, complete positive reading on this city. Ignore unrelated timers.
            const string status="Status_City_RepeatableFood",category="StatusCategory_City_RepeatableFood";
            var states=city.List("ActiveStatuses").ToArray();
            if(!HasRows(city,"ActiveStatuses") || states.Any(x=>x.S("DefinitionName")=="" ||
                x.P("CategoryName").ValueKind!=JsonValueKind.String))return false;
            var relevant=states.Where(x=>x.S("DefinitionName").Same(status) || x.S("CategoryName").Same(category)).ToArray();
            if(!after)return relevant.Length==0 ||
                relevant is [var old] && old.S("DefinitionName")==status && old.S("CategoryName")==category &&
                old.I("InitialDuration") is >0 and <int.MaxValue && old.I("TurnWhenApplied")>0 &&
                (old.S("State")=="TimedOut" && old.I("RemainingTurns")==0 &&
                    (long)old.I("TurnWhenApplied")+old.I("InitialDuration")<=w.T ||
                 old.S("State")=="Running" && old.I("RemainingTurns")>0 &&
                    old.I("RemainingTurns")<=old.I("InitialDuration") && old.I("TurnWhenApplied")<=w.T &&
                    ((long)old.I("TurnWhenApplied")+old.I("InitialDuration")-old.I("RemainingTurns")==w.T ||
                     old.I("TurnWhenApplied")<w.T &&
                     (long)old.I("TurnWhenApplied")+old.I("InitialDuration")-old.I("RemainingTurns")==w.T-1));
            return relevant is [var current] && current.S("DefinitionName")==status &&
                current.S("CategoryName")==category && current.S("State")=="Running" && current.I("TurnWhenApplied")==w.T &&
                current.I("InitialDuration") is >0 and <int.MaxValue && current.I("InitialDuration")==current.I("RemainingTurns");
        }
        if(!Side(w.Before,c.First,c.Before,false,out var initial,out var population) ||
            !Side(w.After,c.Last,c.After,true,out var final,out var remaining) || initial!=final || population!=remaining)return null;
        // ReadCashSelection has already checked both complete lists, all IDs,
        // indices, definitions and tile coordinates. Also bind their categories.
        var priorRows=c.First.List("ConstructionQueue");var laterRows=c.Last.List("ConstructionQueue");
        return priorRows.Zip(laterRows).All(p=>JoinedNumber(p.First.P("ConstructionId")) is {Length:>0} key &&
            key==JoinedNumber(p.Second.P("ConstructionId")) && !p.First.S("DefinitionName").Same(item) &&
            p.First.S("Category")!="" && p.First.S("Category")==p.Second.S("Category"))?c:null;
    }

    static bool VisiblePurchase(CashPurchase c,J view,J prior=default)
    {
        if(c.Tile is int tile){
            var meta=view.P("Meta");int width=meta.I("WorldWidth");
            if(width<=0 || tile<0 || tile>=(long)width*meta.I("WorldHeight") || !view.P("Map").B("HexTilesIncluded"))return false;
            bool At(J x)=>x.I("TileIndex")==tile && x.I("Column")==tile%width && x.I("Row")==tile/width;
            var old=c.First.List("Districts").Where(x=>x.I("TileIndex")==tile).ToArray();
            var district=c.Last.List("Districts").Where(x=>x.I("TileIndex")==tile).ToArray();
            var hex=view.P("Map").List("ExploredHexTiles").Where(x=>x.I("TileIndex")==tile).ToArray();
            return district is [var dest] && At(dest) && dest.S("DefinitionName")==c.Item &&
               PositiveId(dest.P("DistrictGuid").Value()) && hex is [var cell] && At(cell) &&
               cell.S("VisibilityState")=="LiveVisible" && cell.S("DistrictName")==c.Item &&
               cell.P("VisibleDistrictGuid").Value()==dest.P("DistrictGuid").Value() &&
               (old is [var from] && At(from) && from.S("DefinitionName")!="" && from.S("DefinitionName")!=c.Item ||
                old.Length==0 && VacantPurchase(c,prior,view,cell,dest));
        }
        bool Has(J site)=>site.B("BuiltInfrastructuresObserved") && HasRows(site,"BuiltInfrastructures");
        if(!Has(c.First) || !Has(c.Last))return false;
        string[] Buildings(J s)=>s.List("BuiltInfrastructures").Select(x=>x.S("DefinitionName")).Order(StringComparer.Ordinal).ToArray();
        var a=Buildings(c.First);var b=Buildings(c.Last);
        return !a.Contains(c.Item) && b.Count(v=>v==c.Item)==1 && b.Where(v=>v!=c.Item).SequenceEqual(a);
    }
}
