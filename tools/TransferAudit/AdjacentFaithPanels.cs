using System.Globalization;
using System.Text.Json;
using J=System.Text.Json.JsonElement;
using K=System.Text.Json.JsonValueKind;
using static Source;

internal sealed partial class Trial
{
    sealed record AdjacentFaith(int Turn,int Seat,int Sender,int Receiver,int Slot,string City,
        FaithSide EarlierView,int PanelFrame,int PanelObservation,int RevisionAtPanel,FaithReading Displayed,
        FaithSide LaterView,int BodyChars,bool PanelViewIdentityProven=false,bool CausalAttribution=false);

    // A project page is a read. Two full views can corroborate it without
    // becoming a copy of the intermediate view or a receipt for the purchase.
    object AdjacentFaithPanels(Func<J,J> request,Func<string,int,int,int,string,bool,J> read)
    {
        var result=new List<AdjacentFaith>();
        foreach(var panel in tools.Where(x=>x.S("ToolName")=="view_panel" && x.B("Succeeded") &&
            x.S("ArgumentsJson").Contains(":projects",StringComparison.Ordinal))){
            try{
                if(AdjacentFaithProof(panel,request,read) is {} proof)result.Add(proof);
            }catch(Exception ex) when(ex is JsonException or InvalidDataException or IOException or UnauthorizedAccessException){
                // Suppress this optional row on missing or invalid evidence.
            }
        }
        return new{DiagnosticOnly=true,ScoreCredit=0,OrderCredit=0,PurchaseCredit=0,
            Scope="Exact faith clause in an unchanged delivered city projects page. Separate earlier and later player views. No inference about causation or the unsaved page view.",
            Rows=result};
    }

    AdjacentFaith? AdjacentFaithProof(J panel,Func<J,J> request,Func<string,int,int,int,string,bool,J> read)
    {
        int t=panel.I("Turn"),e=panel.I("EmpireIndex"),r=panel.I("Round"),seq=panel.I("ProviderCallSequence");
        var args=Parse(panel.S("ArgumentsJson"));var selector=args.S("targetId");
        if(!WholeObject(args,2) || !UniqueKeys(args) || args.S("tab")!="cities" ||
           !selector.EndsWith(":projects",StringComparison.Ordinal) || !PositiveId(selector[..^9]))return null;
        string city=selector[..^9];
        var d=panel.P("Delivery");int f=d.I("InputFrame"),o=d.I("InputObservation");
        if(t<1 || e is <0 or >3 || seq<1 || r<1 || f<0 || o<=1 || !panel.B("Succeeded") ||
           panel.S("ToolName")!="view_panel" || !UniqueKeys(panel) || panel.S("ErrorCode")!="" ||
           panel.I("OrderRows")!=0 || panel.I("VerifiedActions")!=0 || panel.P("Observation").Known() ||
           panel.P("ReceiptId").Known() || panel.P("PendingVerification").ValueKind!=K.False ||
           panel.P("IsEndTurnGate").ValueKind!=K.False || d.I("Schema")!=1 || d.I("ReturnedFrame")!=f ||
           d.I("ReturnedObservation")!=o || Stamp(d,"InputCapturedAtUtc") is not {} at ||
           Stamp(d,"ReturnedCapturedAtUtc")!=at || Stamp(panel,"TimestampUtc") is not {} done || done<at ||
           d.EnumerateObject().Any(x=>x.Value.Known() && x.Name is not ("Schema" or "BodyChars" or "BodySha256" or
               "InputFrame" or "ReturnedFrame" or "InputObservation" or "ReturnedObservation" or "InputCapturedAtUtc" or "ReturnedCapturedAtUtc")))return null;

        bool Bound(J call,int round){
            int n=call.I("CallSequence");
            return call.I("EmpireIndex")==e && call.I("Turn")==t && call.I("Round")==round &&
                call.I("SubPhaseIndex")==1 && call.S("PhaseKind")=="Interactive" && call.I("CallIndexWithinTurn")==round &&
                call.I("Attempts")==1 && SignPassage(call) && transitProviders.Contains(n) &&
                wireMeasures.TryGetValue(n,out var wire) && wire.Binding=="Bound" &&
                call.P("CompactionApplied").ValueKind==K.False && (call.At("BudgetCheck.WireCompaction.Applied").ValueKind is K.Undefined or K.Null or K.False);
        }
        if(calls.Where(x=>x.I("CallSequence")==seq).ToArray() is not [var sender] || !Bound(sender,r))return null;
        var receiver=calls.Where(x=>x.I("EmpireIndex")==e && x.I("CallSequence")>seq).OrderBy(x=>x.I("CallSequence")).FirstOrDefault();
        int receive=receiver.I("CallSequence");
        if(!receiver.Known() || !Bound(receiver,r+1) || Stamp(sender,"TimestampUtc") is not {} sent || sent>=at ||
           Stamp(receiver,"TimestampUtc") is not {} got || got<=done)return null;

        var batch=tools.Where(y=>y.I("ProviderCallSequence")==seq).ToArray();
        var next=tools.Where(y=>y.I("ProviderCallSequence")==receive).ToArray();
        var from=request(sender);var to=request(receiver);
        bool Ordered(J call,J envelope,J[] list){
            var hashes=call.List("ReturnedToolDigests").Select(y=>y.Value()).ToArray();
            var menu=envelope.List("tools").Select(y=>y.At("function.name").Value()).ToHashSet(StringComparer.Ordinal);
            return list.Length is >0 and <=64 && UniqueKeys(envelope) && Digest(envelope.GetRawText())==call.S("RequestSha256") &&
                OneToOne(list,hashes) && list.All(y=>Binds(y,t,e,call.I("Round"),hashes,menu)) &&
                list.Select(y=>ToolDigest(y.S("ToolCallId"),y.S("ToolName"),y.S("ArgumentsJson"))).SequenceEqual(hashes);
        }
        int slot=Array.FindIndex(batch,x=>x.Equals(panel));
        if(slot<1 || !Ordered(sender,from,batch) || !Ordered(receiver,to,next) ||
           !ContiguousToolResults(to,batch,1) || !NewReadIds(sender,[panel]) ||
           next.Any(v=>v.S("ToolCallId")==panel.S("ToolCallId")))return null;
        var messages=to.List("messages").ToArray();int parent=messages.Length-batch.Length-1;
        if(parent<2 || messages[parent].S("role")!="assistant")return null;
        var echo=messages[parent].List("tool_calls").ToArray();
        if(echo.Length!=batch.Length)return null;
        for(int i=0;i<batch.Length;i++){
            var result=messages[parent+i+1];var item=batch[i];
            if(!TypedEcho(echo[i],item) || result.S("role")!="tool" || result.S("tool_call_id")!=item.S("ToolCallId") ||
               result.P("name").Known() && result.S("name")!=item.S("ToolName"))return null;
        }
        string body=messages[parent+1+slot].S("content");
        if(VerifiedBody(d,body)!=body || d.I("BodyChars")!=body.Length || !UpperDigest(d.S("BodySha256")) ||
           messages.Count(x=>x.S("tool_call_id")==panel.S("ToolCallId"))!=1)return null;

        (J Index,SimulationWitness Sample)? Endpoint(J tool,bool earlier){
            string side=earlier?"Returned":"Input",stage=earlier?"post_settle":"pre_action";
            string kind=earlier?"buyout_construction":"move_technology",name=earlier?"city_buyout":"research_queue";
            int n=earlier?seq:receive,round=earlier?r:r+1;
            var receipt=tool.P("Delivery");
            if(tool.S("ToolName")!=name || tool.I("OrderRows")!=1 || !tool.B("Succeeded") || tool.I("VerifiedActions")!=1 ||
               tool.P("PendingVerification").ValueKind!=K.False || !QueueReceiptKey(tool.S("ReceiptId")) ||
               orders.Where(x=>x.S("ReceiptId")==tool.S("ReceiptId")).ToArray() is not [var cmd] ||
               !AttemptIds(cmd,tool,1,0,1) || !SuccessfulOrder(cmd) || cmd.S("Outcome")!="Applied" || cmd.S("ActionType")!=kind ||
               !byAction.TryGetValue((t,e,cmd.S("ActionId")),out var links) || links is not [var link] ||
               link.Tool!=name || link.Action!=kind || link.Round!=round || link.Sequence!=n || link.Ordinal!=0 ||
               (earlier?link.Frame:link.InputFrame)!=f || receipt.I("Schema")!=1 || receipt.I(side+"Frame")!=f ||
               receipt.I(side+"Observation")!=(long)o+(earlier?-1:1) ||
               directTargets.Where(x=>ReferenceEquals(x.Order,link)).ToArray() is not [var item] || !ConfirmedTarget(item) ||
               views.Where(x=>x.I("Turn")==t && x.I("Seat")==e && x.S("ActionId")==cmd.S("ActionId") &&
                   x.S("Stage")==stage).ToArray() is not [var v] || v.I("SandboxFrame")!=f ||
               v.S("ActionType")!=kind || v.S("ToolName")!=name || v.I("Seq")<=0 ||
               v.S("Sha256")!=(earlier?item.Evidence.Post:item.Evidence.Pre) ||
               !directByView.TryGetValue(v.S("Sha256"),out var s) || s.NativeSha256!=(earlier?item.Evidence.NativeAfter:item.Evidence.NativeBefore) ||
               s.Viewer!=e || s.Turn!=t || s.Frame!=f || !PublishedAt(s.Actual.I("Frame"),f))return null;
            return (v,s);
        }
        if(Endpoint(batch[slot-1],true) is not {} old || Endpoint(next[0],false) is not {} now ||
           now.Index.I("Seq")!=(long)old.Index.I("Seq")+1 || now.Index.S("Sha256").Same(old.Index.S("Sha256")) ||
           batch.Skip(slot).Any(y=>!y.B("Succeeded") || y.I("OrderRows")!=0 || y.I("VerifiedActions")!=0 ||
               y.P("PendingVerification").ValueKind!=K.False || y.P("Delivery").I("InputObservation")!=o ||
               y.P("Delivery").I("ReturnedObservation")!=o || y.P("Delivery").I("InputFrame")!=f ||
               y.P("Delivery").I("ReturnedFrame")!=f || Stamp(y.P("Delivery"),"InputCapturedAtUtc")!=at ||
               Stamp(y.P("Delivery"),"ReturnedCapturedAtUtc")!=at))return null;
        J View(J row)=>read(row.S("RelativePath"),t,e,f,row.S("Sha256"),false);
        var left=View(old.Index);var right=View(now.Index);
        var u=left.P("Meta");var nmeta=right.P("Meta");
        if(u.S("GameId")!=game || nmeta.S("GameId")!=game || u.S("LoadId")!=load || nmeta.S("LoadId")!=load ||
           JoinedNumber(u.P("EmpireGuid"))=="" || JoinedNumber(u.P("EmpireGuid"))!=JoinedNumber(nmeta.P("EmpireGuid")) ||
           u.I("WorldWidth")!=nmeta.I("WorldWidth") || u.I("WorldHeight")!=nmeta.I("WorldHeight") ||
           Stamp(u,"CapturedAtUtc") is not {} before || before<=sent || before>=at ||
           Stamp(nmeta,"CapturedAtUtc") is not {} after || after<=got ||
           Stamp(batch[slot-1].P("Delivery"),"ReturnedCapturedAtUtc")!=before ||
           Stamp(next[0].P("Delivery"),"InputCapturedAtUtc")!=after ||
           u.I("SeatObservationSequence")!=o-1 || nmeta.I("SeatObservationSequence")!=(long)o+1)return null;
        return BindAdjacentFaith(t,e,seq,receive,slot,city,body,at,old.Sample,now.Sample,left,right);
    }

    AdjacentFaith? BindAdjacentFaith(int t,int e,int seq,int receive,int slot,string city,string body,DateTimeOffset at,
        SimulationWitness early,SimulationWitness late,J left,J right)
    {
        int f=early.Frame;
        if(f<0 || f!=late.Frame || early.Turn!=t || late.Turn!=t || early.Viewer!=e || late.Viewer!=e ||
           left.At("Meta.SandboxFrame").D()!=f || right.At("Meta.SandboxFrame").D()!=f ||
           early.Width!=late.Width || early.Height!=late.Height ||
           JoinedNumber(left.At("Meta.EmpireGuid"))=="" || JoinedNumber(left.At("Meta.EmpireGuid"))!=JoinedNumber(right.At("Meta.EmpireGuid")) ||
           Stamp(left.P("Meta"),"CapturedAtUtc") is not {} earlier || earlier>=at ||
           Stamp(right.P("Meta"),"CapturedAtUtc") is not {} later || later<=at ||
           FaithEndpoint(left,early,city,t,e,out var following) is not {} before ||
           FaithEndpoint(right,late,city,t,e,out _) is not {} after ||
           before.Observation<=0 || after.Observation!=(long)before.Observation+2 ||
           before.Meters.Field==before.Meters.Districts || before.Meters.Districts!=before.Meters.Total ||
           !following.Known() || !SameData(following,late.Snapshot) || !revisions.TryGetValue((t,f),out var series) ||
           RevisionFor(series,at)!=before.AsOfRevision || !(Stamp(following,"BeganUtc")>at) ||
           after.AsOfRevision!=(long)before.AsOfRevision+1 ||
           LaterFaithMeter(early.Snapshot,following,left,t,e,f,early.Scale,city)!=after.Meters ||
           after.Meters.Field!=before.Meters.Total || after.Meters.Total!=before.Meters.Total ||
           after.Meters.Districts!=before.Meters.Districts || after.Meters.Rows!=before.Meters.Rows)return null;
        J Town(J v)=>v.List("Settlements").Single(x=>x.P("SettlementGuid").Value()==city);
        var first=Town(left);var last=Town(right);
        if(!ExactSite(first,last,early.Width,early.Height) || first.I("TileIndex")!=last.I("TileIndex") ||
           first.S("Name")!=last.S("Name") || first.I("MainTerritoryIndex")<0 || first.I("MainTerritoryIndex")!=last.I("MainTerritoryIndex") ||
           first.P("IsCapital").ValueKind is not (K.True or K.False) || first.P("IsCapital").ValueKind!=last.P("IsCapital").ValueKind ||
           !Areas(first,"AttachedTerritoryIndices",out var land) || !land.Contains(first.I("MainTerritoryIndex")) ||
           !SameData(first.P("AttachedTerritoryIndices"),last.P("AttachedTerritoryIndices")) ||
           OwnFaithTiles(left,first,early,city) is not {} cells || OwnFaithTiles(right,last,late,city) is not {} again ||
           cells.Count!=again.Count || cells.Any(x=>!again.TryGetValue(x.Key,out var stored) || stored!=x.Value) ||
           !ExactProjectFaithClause(body,t,e,f,city,first,before.Meters))return null;
        return new(t,e,seq,receive,slot,city,before,f,before.Observation+1,before.AsOfRevision,before.Meters,after,body.Length);
    }

    static bool ExactProjectFaithClause(string body,int t,int e,int frame,string city,J town,FaithReading meter)
    {
        if(body.Length is <1 or >14000 || body.IndexOfAny(['\u0085','\u2028','\u2029','\0'])>=0 ||
           !body.StartsWith($"[Panel input T{t} E{e} F{frame}]\n[Panel page 1/1]\n",StringComparison.Ordinal) ||
           ShiftCityName(town.S("Name")) is not {} label || !PositiveId(city) || JoinedNumber(town.P("SettlementGuid"))!=city ||
           meter.Field==meter.Districts || meter.Total!=meter.Districts || meter.Rows<=0 ||
           new[]{meter.Field,meter.Districts,meter.Total}.Any(n=>n<0 || decimal.Round(n,3)!=n))return false;
        string page=body.Replace("\r\n","\n");
        string[] lines=page.Split('\n');
        if(page.Contains('\r') || lines.Length<5 || lines[2]!="## Settlements & Full Build Catalogs (1) [Filter=projects]")return false;
        string capital=town.B("IsCapital")?", CAPITAL":"";
        string land=string.Join(",",town.List("AttachedTerritoryIndices").Select(z=>z.Value()));
        string title=$"### {label} (`cityId={city}`, Status=`City`{capital}, MainTerr=#{town.I("MainTerritoryIndex")}, Attached=[{land}])";
        int h=Array.IndexOf(lines,title);
        if(h<3 || lines.Count(x=>x.StartsWith("### ",StringComparison.Ordinal))!=1 ||
           lines.Where(x=>x.StartsWith("- **Yields**: ",StringComparison.Ordinal)).ToArray() is not [var row] ||
           Array.IndexOf(lines,row)<=h || !row.StartsWith("- **Yields**: EngineNetFoodGrowth=`",StringComparison.Ordinal) ||
           row.Length>2048)return false;
        // A full projects page may repeat the same identity in the catalog below the yields.
        // Only this one anchored, same-city heading can introduce a second cityId.
        const string marker="Selectable Build Catalog for ";
        int catalogs=page.Split(marker,StringSplitOptions.None).Length-1;
        if(catalogs>1 || page.Split("(`cityId=",StringSplitOptions.None).Length!=2+catalogs)return false;
        if(catalogs==1){
            string prefix=$"#### {marker}{label} (`cityId={city}`, Industry=`";
            int c=Array.FindIndex(lines,x=>x.StartsWith(prefix,StringComparison.Ordinal));
            if(c<=Array.IndexOf(lines,row) || !System.Text.RegularExpressions.Regex.IsMatch(lines[c][prefix.Length..],
                @"\A[+-][0-9]+\.[0-9]{1,3}/t`, Stability=`-?[0-9]+(?:\.[0-9]{1,3})?%->-?[0-9]+(?:\.[0-9]{1,3})?%` \[[A-Za-z][A-Za-z0-9_]*\]\)\z",
                System.Text.RegularExpressions.RegexOptions.CultureInvariant|System.Text.RegularExpressions.RegexOptions.NonBacktracking))return false;
        }
        foreach(string literal in new[]{"[Panel input ","[Panel page ","## Settlements & Full Build Catalogs",
            "Faith=`","FaithNetFromDistricts=","shown district rows (","(city total)","(city field)","[City field differs"})
            if(page.Split(literal,StringSplitOptions.None).Length!=2)return false;
        string Rate(decimal n)=>n.ToString("+0.###;-0.###;0",CultureInfo.InvariantCulture)+"/t";
        string clause=$" | Faith=`{Rate(meter.Total)}` (city total), FaithNetFromDistricts=`{Rate(meter.Field)}` (city field), "+
            $"shown district rows ({meter.Rows}) sum=`{Rate(meter.Districts)}` [City field differs from the shown rows. Keep the city total separate.]";
        int pos=row.IndexOf(clause,StringComparison.Ordinal);
        if(pos<=0)return false;
        // The rest is structural only. Never count followers, influence or food as confirmed.
        return System.Text.RegularExpressions.Regex.IsMatch(row[(pos+clause.Length)..],
            @"\A, StateReligionFollowers=`[0-9]+(?:\.[0-9]{1,3})?` \| Inf=`[+-]?[0-9]+(?:\.[0-9]{1,3})?(?: \(source sum\))?/t`\z",
            System.Text.RegularExpressions.RegexOptions.CultureInvariant|System.Text.RegularExpressions.RegexOptions.NonBacktracking);
    }
}
