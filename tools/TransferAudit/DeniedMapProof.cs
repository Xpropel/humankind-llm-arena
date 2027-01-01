using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    static bool NoDenialVerification(J x)=>x.P("VerificationMessage").ValueKind is JsonValueKind.Null or JsonValueKind.Undefined ||
        x.P("VerificationMessage").ValueKind==JsonValueKind.String && x.S("VerificationMessage")=="";

    // PlayerOrderObservation records the original member order on each side. A reordering
    // between snapshots is harmless only if each journal entry matches its own snapshot.
    static bool DeniedSelection(J observation,string side,string key,J army,J actor)
    {
        if(observation.P(side).List("Selections").Take(2).ToArray() is not [var choice] || choice.S("ActionId")!=key ||
           choice.List("Armies").Take(2).ToArray() is not [var read] ||
           new[]{"ArmyGuid","TileIndex","State","IsLocked","GoToDestinationTileIndex","GoToDestinationTurn"}
               .Any(k=>read.P(k).ValueKind!=army.P(k).ValueKind || !SameData(read.P(k),army.P(k))))return false;
        var ids=army.List("Units").Select(u=>u.P("UnitGuid").GetRawText()).ToArray();
        return ids.SequenceEqual(read.List("Members").Select(x=>x.GetRawText())) &&
            ids.Order().SequenceEqual(actor.List("Units").Select(u=>u.P("UnitGuid").GetRawText()).Order());
    }

    static bool PlainDenialEvidence(J tool,J order,J ticket,J before,J after,J actor,J origin,J dest)
    {
        var d=tool.P("Delivery");var obs=tool.P("Observation");
        string key=order.S("ActionId"),id=actor.P("ArmyGuid").Value();
        if(d.I("MovePairVersion")!=1 || d.P("March").Known() || d.P("SeaForecast").Known() ||
           !NoDenialVerification(order) || !NoDenialVerification(ticket) ||
           actor.I("TerritoryIndex")!=origin.I("TerritoryIndex") ||
           actor.At("OwnCondition.HasGoToAction").ValueKind!=JsonValueKind.False ||
           actor.P("GoToDestinationTileIndex").ValueKind!=JsonValueKind.Null ||
           after.P("Military").List("OwnArmies").Where(a=>a.P("ArmyGuid").Value()==id).Take(2).ToArray() is not [var returned] ||
           ArmyMark(actor)!=ArmyMark(returned) || returned.At("OwnCondition.OwnRosterVerified").ValueKind!=JsonValueKind.True ||
           returned.I("UnitsTotalCount")!=returned.List("Units").Count() ||
           returned.List("Units").Any(u=>u.P("UnitGuid").ValueKind!=JsonValueKind.Number ||
               !PositiveId(u.P("UnitGuid").GetRawText())) ||
           new[]{actor,returned}.Any(a=>a.P("ArmyGuid").ValueKind!=JsonValueKind.Number ||
               a.P("State").ValueKind!=JsonValueKind.String || !IsReadyFlag(a,"IsLocked") ||
               new[]{"GoToDestinationTileIndex","GoToDestinationTurn"}.Any(k=>a.P(k).ValueKind==JsonValueKind.Undefined)) ||
           !DeniedSelection(obs,"Input",key,actor,actor) || !DeniedSelection(obs,"Returned",key,returned,actor))return false;

        // Only the input can justify the absence of host observations. The host emits details
        // even for a visible foreign occupant whose tile has no army marker.
        var military=before.P("Military");int tile=dest.I("TileIndex");
        var foreign=military.List("VisibleForeignArmies").ToArray();
        if(!HasRows(before.P("Map"),"ExploredTerritories") || !HasRows(before.P("Diplomacy"),"MajorRelations") ||
           dest.P("VisibleArmyGuid").ValueKind!=JsonValueKind.Number || dest.P("VisibleArmyGuid").GetRawText()!="0" ||
           dest.P("DistrictName").ValueKind is not (JsonValueKind.String or JsonValueKind.Null) || dest.S("DistrictName")!="" ||
           !HasRows(before,"Settlements") || before.List("Settlements").Any(s=>!HasRows(s,"Districts") ||
               s.List("Districts").Any(row=>row.I("TileIndex")==tile)) ||
           dest.P("NodeFlags").ValueKind is not (JsonValueKind.String or JsonValueKind.Null) ||
           new[]{"ClimbWall","CannotClimbFortification","CannotCrossHostileFortifications"}
               .Any(flag=>dest.S("NodeFlags").Contains(flag,StringComparison.OrdinalIgnoreCase)) ||
           !IsReadyFlag(dest,"IsWater") || !IsReadyFlag(actor,"CanMoveOnWater") ||
           (dest.B("IsWater") ? !actor.B("CanMoveOnWater") : actor.S("SpawnType")=="Maritime") ||
           !actor.List("Units").Any(u=>u.P("MovementRatio").D()>0) || foreign.Any(a=>a.I("TileIndex")==tile) ||
           !HasRows(military,"ActiveBattles") || military.List("ActiveBattles").Any(b=>
               b.P("ViewerTurn").List("VisibleFortifications").Any(f=>f.I("TileIndex")==tile) ||
               !b.B("IsFinished") && b.P("ViewerTurn").List("VisibleArenaTiles").Any(t=>t.D()==tile)))return false;

        if(!HasRows(origin,"Neighbors"))return false;
        foreach(var edge in origin.List("Neighbors")){
            if(edge.I("TileIndex")==tile){
                if(edge.P("HasRidge").Known() && edge.P("HasRidge").ValueKind!=JsonValueKind.False ||
                    origin.P("Elevation").D()==null || origin.P("Elevation").D()!=dest.P("Elevation").D())return false;
            }
            else if(edge.I("TileIndex")>=0 && foreign.Any(a=>a.I("TileIndex")==edge.I("TileIndex")))return false;
        }
        return true;
    }

    // The selectors are recomputed from the verified input. The returned observation
    // only bounds the denial. It cannot supply a missing fact for the earlier text.
    static bool DeniedMapText(J tool,J row,J ticket,J before,J after,J actor,J origin,J dest,
        string lead,string end,string body)
    {
        string key=row.S("ActionId");
        int seat=tool.I("EmpireIndex"),width=before.P("Meta").I("WorldWidth"),height=before.P("Meta").I("WorldHeight");
        var proof=tool.P("Delivery");var obs=tool.P("Observation");
        if(proof.I("MovePairVersion")!=1 || !QueueReceiptKey(tool.S("ReceiptId")) || row.S("PhaseKind")!="Interactive" ||
           row.I("SubPhase")!=row.I("Round") || seat is <0 or >3 || !UniqueKeys(ticket) ||
           row.P("SubmittedTargetTile").Known() || ticket.P("SubmittedTargetTile").Known() ||
           !NoDenialVerification(row) || !NoDenialVerification(ticket) ||
           new[]{"March","OrderText","MovementAlert","ReadAlert","PanelAlert"}.Any(x=>proof.P(x).Known()) ||
           new[]{before,after}.Any(v=>v.At("Meta.BridgeVersion").Value()!="0.6.20" ||
               v.P("Meta").I("NumberOfMajorEmpires")!=4 || !IsReadyFlag(v.P("Meta"),"WorldWrap") ||
               v.At("Meta.EmpireGuid").ValueKind!=JsonValueKind.Number) ||
           before.P("Meta").B("WorldWrap")!=after.P("Meta").B("WorldWrap") ||
           actor.P("ArmyGuid").ValueKind!=JsonValueKind.Number || actor.I("TerritoryIndex")!=origin.I("TerritoryIndex") ||
           actor.I("TileIndex")!=origin.I("TileIndex") || !KnownPosition(ArmyMark(actor),width,height,seat))return false;

        bool Endpoint(J v,string side){
            if(v.P("Military").List("OwnArmies").Where(x=>x.P("ArmyGuid").Value()==actor.P("ArmyGuid").Value())
                  .Take(2).ToArray() is not [var a] || ArmyMark(a)!=ArmyMark(actor) || a.S("State")!="Idle" ||
               a.I("TerritoryIndex")!=origin.I("TerritoryIndex") || a.P("ArmyGuid").ValueKind!=JsonValueKind.Number ||
               a.At("OwnCondition.OwnRosterVerified").ValueKind!=JsonValueKind.True ||
               a.P("ViewerBattleSlot").Known() && a.P("ViewerBattleSlot").D() is not <0 ||
               new[]{"IsLocked","IsRetreating","IsAutoExplore","OwnCondition.IsLockedByBattle",
                     "OwnCondition.HasGoToAction","OwnCondition.CanFurtherGoToAction"}.Any(k=>a.At(k).ValueKind!=JsonValueKind.False) ||
               new[]{"GoToDestinationTileIndex","GoToDestinationTurn"}.Any(k=>a.P(k).ValueKind!=JsonValueKind.Null) ||
               a.I("UnitsTotalCount")<=0 || a.I("UnitsTotalCount")!=a.List("Units").Count() ||
               a.List("Units").Any(u=>u.P("MovementRatio").D() is not (>=0 and <=1) ||
                   u.P("UnitGuid").ValueKind!=JsonValueKind.Number || !PositiveId(u.P("UnitGuid").GetRawText())) ||
               !a.List("Units").OrderBy(u=>u.P("UnitGuid").GetRawText(),StringComparer.Ordinal).Select(u=>u.P("MovementRatio").D())
                   .SequenceEqual(actor.List("Units").OrderBy(u=>u.P("UnitGuid").GetRawText(),StringComparer.Ordinal).Select(u=>u.P("MovementRatio").D())))return false;
            return DeniedSelection(obs,side,key,a,actor);
        }
        static bool ForeignBorderShown(J v,int territory,int viewer,bool destination){
            if(territory<0 || v.P("Map").List("ExploredTerritories").Where(t=>t.I("TerritoryIndex")==territory)
                 .Take(2).ToArray() is not [var land] ||
               land.P("OwnerEmpireIndex").ValueKind!=JsonValueKind.Number ||
               !land.P("OwnerEmpireIndex").TryGetInt32(out int owner) ||
               owner<0 || owner>=v.P("Meta").I("NumberOfMajorEmpires") || owner==viewer ||
               v.P("Diplomacy").List("MajorRelations").Where(x=>x.I("OtherEmpireIndex")==owner)
                 .Take(2).ToArray() is not [var peer])return false;
            var access=peer.P("ViewerAccess");
            return access.I("ViewerEmpireIndex")==viewer && access.I("PartnerEmpireIndex")==owner &&
                IsReadyFlag(access,"CanCrossTerritory") && (!destination || !access.B("CanCrossTerritory"));
        }
        if(!Endpoint(before,"Input") || !Endpoint(after,"Returned") ||
           !RefusedMapFacts(before,actor,origin,dest,false,out var first))return false;
        if(body==lead+first+end)return true;
        if(before.At("Meta.IsReady").ValueKind!=JsonValueKind.False ||
           !RefusedMapFacts(before,actor,origin,dest,true,out var second))return false;
        bool borderShown=ForeignBorderShown(before,dest.I("TerritoryIndex"),seat,true) ||
            origin.I("TerritoryIndex")!=dest.I("TerritoryIndex") &&
            ForeignBorderShown(before,origin.I("TerritoryIndex"),seat,false);
        string expected=lead+second+end+(borderShown?DeniedRange(actor.P("ArmyGuid").Value()):"");
        if(body==expected)return true;
        return body.StartsWith(expected+"\n- **[LIVE SIMULTANEOUS-TURN OWN ARMY LOST ALERT]**: Army `",StringComparison.Ordinal) &&
            AuthenticatedDeniedLossAlert(after,actor.P("ArmyGuid").Value(),body[(expected.Length+1)..]);
    }

    static bool AuthenticatedDeniedLossAlert(J after,string actorId,string alertBlock)
    {
        var lines=alertBlock.Replace("\r\n","\n").Split('\n');
        if(lines.Length is <1 or >4 || lines.Any(l=>l.Contains("SUCCESS:",StringComparison.Ordinal) || l.Contains("ERROR [",StringComparison.Ordinal)))return false;
        var m=System.Text.RegularExpressions.Regex.Match(lines[0],
            @"\A- \*\*\[LIVE SIMULTANEOUS-TURN OWN ARMY LOST ALERT\]\*\*: Army `([1-9]\d*)` @ \((\d+),(\d+)\) \[Str=`([0-9]+(?:\.[0-9]+)?)`, Units=`([1-9]\d*)`\] no longer listed in your current army roster\. Cause and unit survival are unconfirmed\. Live `OwnArmies=(\d+)` \(`TotalStrength=([0-9]+(?:\.[0-9]+)?)`, `UnitUpkeep=([+\-]?[0-9]+(?:\.[0-9]+)?)/t`\)\. All HUD panels and map tools now reflect your live surviving roster\.\z",
            System.Text.RegularExpressions.RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1));
        if(!m.Success)return false;
        string lostId=m.Groups[1].Value;
        if(lostId==actorId || !int.TryParse(m.Groups[6].Value,System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out int count) ||
           DecimalOf(m.Groups[7].Value) is not decimal shownStr || DecimalOf(m.Groups[8].Value) is not decimal shownUpkeep)return false;
        var own=after.P("Military").List("OwnArmies").ToArray();
        if(own.Length!=count || own.Any(a=>a.P("ArmyGuid").Value()==lostId))return false;
        decimal totalStr=0;
        foreach(var a in own){
            if(a.P("CombatStrengthExact").D() is not decimal s || s<0)return false;
            totalStr+=s;
        }
        if(totalStr!=shownStr || after.At("Economy.UnitCollectionUpkeepExact").D() is not decimal upkeep || upkeep!=shownUpkeep)return false;
        for(int i=1;i<lines.Length;i++){
            if(!lines[i].StartsWith("  - *Affected City Shifts vs previous observation `[L2.4]`*: ",StringComparison.Ordinal) &&
               !lines[i].StartsWith("  - *Empire Macro Shift vs previous observation `[L2.3]`*: ",StringComparison.Ordinal))return false;
        }
        return true;
    }

    // A global Seq may have intervening seats. The index is not an
    // observation clock. Both capture stamps come from the digested views.
    static bool DeniedMapIndex(J[] index,J first,J last,J order)
    {
        int lo=first.I("Seq"),hi=last.I("Seq"),t=order.I("Turn"),e=order.I("EmpireIndex");
        bool Own(J x)=>x.I("Turn")==t && x.I("Seat")==e;
        if(lo<0 || hi<=lo || first.I("SandboxFrame")>=last.I("SandboxFrame") ||
           first.S("Stage")!="pre_action" || last.S("Stage")!="post_reject" ||
           first.S("Sha256").Same(last.S("Sha256")) ||
           index.Count(x=>Own(x) && x.S("ActionId")==order.S("ActionId"))!=2 ||
           index.Any(x=>Own(x) && x.I("Seq")>lo && x.I("Seq")<hi))return false;
        foreach(var x in new[]{first,last}){
            string sha=x.S("Sha256");
            if(!Own(x) || x.S("ToolName")!="move_army" || x.S("ActionType")!="move_army" ||
               x.S("ActionId")!=order.S("ActionId") || sha.Length!=64 || !sha.All(char.IsAsciiHexDigit) ||
               index.Count(k=>k.I("Seq")==x.I("Seq"))!=1 || !index.Contains(x))return false;
        }
        return true;
    }

    // No successful tool, native post or positive transit receipt enters this table.
    sealed record DeniedMapPair(TransitEcho Echo,bool Standalone,bool ClockedPlain,J? BusyOrder=null,bool Detected=false);
    readonly Dictionary<J,DeniedMapPair> deniedMapPairs=[];
    readonly Dictionary<J,bool> deniedMapWindows=[];

    bool StageDeniedMap(J tool,J order,J ticket,J before,J after,string body,bool clockedPlain=false)
    {
        string key=tool.S("ReceiptId");
        bool detailed=body.Contains(DeniedMapIntro,StringComparison.Ordinal);
        if(clockedPlain && (exactDeniedGuides.Contains(tool) || body.Contains(DeniedMapStop,StringComparison.Ordinal) ||
            !QueueReceiptKey(key) || tool.P("Delivery").I("MovePairVersion")!=1 ||
            order.S("PhaseKind")!="Interactive" || order.I("SubPhase")!=order.I("Round") ||
            !UniqueKeys(order) || !UniqueKeys(ticket) || !UniqueKeys(tool) ||
            new[]{before,after}.Any(x=>x.At("Meta.BridgeVersion").Value()!="0.6.20")))return false;
        if(!HasPlainMoveGuide(body) || detailed==clockedPlain ||
           !transitEchoes.TryGetValue(tool,out var q) || !q.Immediate || q.Issued!=tool.I("ProviderCallSequence") ||
           q.Received<=q.Issued || q.Round!=tool.I("Round")+1 || q.ActionSha!=Digest(tool.S("ToolCallId")) ||
           q.ReceiptSha!=Digest(key) || !PlainMoveGuideText(tool,order,ticket,before,after,body) ||
           tools.Count(x=>x.S("ReceiptId").Same(key))!=1 || orders.Count(x=>x.S("ReceiptId").Same(key))!=1 ||
           orders.Count(x=>x.I("Turn")==tool.I("Turn") && x.I("EmpireIndex")==tool.I("EmpireIndex") &&
             (x.S("ToolCallId")==tool.S("ToolCallId") || x.S("ActionId")==order.S("ActionId")))!=1)return false;
        return deniedMapPairs.TryAdd(tool,new(q,exactDeniedGuides.Remove(tool),clockedPlain));
    }

    // Reached through NoteTransitRelease only after the sender digest order, tool
    // menu and complete, adjacent typed assistant/result block have all matched.
    void DeniedMapWindow(J tool,J from,J to,J sent,string wire,int index,int count,bool finalBlock)
    {
        if(!deniedMapPairs.TryGetValue(tool,out var pending))return;
        bool Check(){
            var q=pending.Echo;var d=tool.P("Delivery");
            if(pending.ClockedPlain && from.S("RequestedModel")==RelayModel && !from.P("BudgetCheck").B("Enforced"))return false;
            if(!finalBlock || q.Tools!=count || index<0 || index>=count || q.Issued!=from.I("CallSequence") ||
               q.Received!=to.I("CallSequence") || q.Round!=to.I("Round") ||
               VerifiedBody(d,wire) is not {} signed)return false;
            // Only the last tool can carry the host clock. For an enforced XS
            // sender a bare last slot must also survive the budget check: an
            // absent clock and advisory cannot bypass the missing-notice test.
            if(wire==signed && (pending.BusyOrder.HasValue || pending.Detected))return index+1<count;
            if(wire==signed)return pending.Standalone && (index+1<count ||
                from.S("RequestedModel")!=RelayModel || !from.P("BudgetCheck").B("Enforced") ||
                DeniedClockBody(from,sent,"")=="");
            int t=from.I("Turn"),e=from.I("EmpireIndex"),r=from.I("Round");
            int limit=m.P("RedactedConfig").I("PlayerRoundsPerTurn");
            if(DeniedClockBody(from,sent,wire[signed.Length..]) is not {} tick)return false;
            return !pending.Standalone && index+1==count && limit>r &&
                tick.StartsWith($"\n\n[T{t} E{e} turn response {r+1}/{limit}] ",StringComparison.Ordinal) &&
                (TextRetirementClock(sent.List("messages").LastOrDefault(),tick,t,e,r,d.I("ReturnedFrame"),"","",false) ||
                 d.I("ReturnedFrame")>d.I("InputFrame") &&
                 TextRetirementClock(sent.List("messages").LastOrDefault(),tick,t,e,r,d.I("ReturnedFrame"),"","",true));
        }
        if(!deniedMapWindows.TryAdd(tool,Check()))deniedMapWindows[tool]=false;
    }

    // The advisory is issued by LocalInputLimit from the *previous* request.
    // Recompute from the authenticated sender bytes. Never accept free-form text
    // after the turn clock or use actual billed input as the estimate.
    const string DeniedLimitNotice=" The previous request used at least 70% of the local input estimate limit. Earlier reasoning and tool history count toward this limit. Prioritize outstanding decisions, keep follow-ups focused, and use end_turn when ready. A long session can pause before you use every response.";

    static string? DeniedClockBody(J call,J sent,string tail)
    {
        var b=call.P("BudgetCheck");
        bool notice=tail.EndsWith(DeniedLimitNotice,StringComparison.Ordinal);
        if(!b.Known())return notice ? null : tail;
        if(b.ValueKind!=JsonValueKind.Object || !UniqueKeys(b) || !UniqueKeys(call) ||
           sent.ValueKind!=JsonValueKind.Object || !UniqueKeys(sent) ||
           !b.B("Enforced") || b.P("PreflightViolation").ValueKind!=JsonValueKind.Null ||
           b.P("PostflightViolation").ValueKind!=JsonValueKind.Null ||
           b.P("WireCompaction").ValueKind!=JsonValueKind.Null ||
           b.P("AgyPromptAndSchemaBytes").Known() || b.P("CodexInputBytes").Known() ||
           call.S("RequestedModel")!="deepseek-v4.1-flash-1214" || call.S("ServedModel")!=call.S("RequestedModel") ||
           !Digest(sent.GetRawText()).Same(call.S("RequestSha256")))return null;
        foreach(string k in new[]{"ContextWindow","OutputReserve","InputLimit","CandidateUtf8Bytes","EstimatedInputTokens","ActualInput"})
            if(b.P(k).ValueKind!=JsonValueKind.Number || !b.P(k).TryGetInt32(out int i) || i<=0)return null;
        long size=System.Text.Encoding.UTF8.GetByteCount(sent.GetRawText());
        long estimate=(size*2+4)/5;
        long cap=Math.Min(b.I("InputLimit"),b.I("ContextWindow")-(long)b.I("OutputReserve"));
        if(b.I("CandidateUtf8Bytes")!=size || b.I("EstimatedInputTokens")!=estimate ||
           call.I("PromptTokens")!=b.I("ActualInput") || call.I("MaxOutputTokens")!=b.I("OutputReserve") ||
           cap<=0 || b.I("ActualInput")>cap || estimate>cap || notice!=(estimate*10>=cap*7))return null;
        return notice ? tail[..^DeniedLimitNotice.Length] : tail;
    }

    void CompleteDeniedMaps()
    {
        bool Signed(int seq)=>transitProviders.Contains(seq) &&
            calls.Where(c=>c.I("CallSequence")==seq).Take(2).ToArray() is [var call] && SignPassage(call);
        foreach(var (tool,entry) in deniedMapPairs){
            bool ok=deniedMapWindows.TryGetValue(tool,out bool exact) && exact &&
                Signed(entry.Echo.Issued) && Signed(entry.Echo.Received);
            if(entry.BusyOrder is {} busy){
                FinishBusyPath(tool,busy,ok);
                continue;
            }
            void Note(string key)=>CheckValue("MoveDeniedFeedback",tool.I("Turn"),tool.I("EmpireIndex"),tool.I("Round"),
                tool.P("Delivery").I("InputFrame"),key,"1",ok?"1":"0",ok || entry.ClockedPlain?null:"Unbound");
            if(entry.Detected){Note("Detected");continue;}
            Note("NoPost");if(ok){Note("Input");Note("Live");}
        }
        deniedMapPairs.Clear();deniedMapWindows.Clear();
    }
}
