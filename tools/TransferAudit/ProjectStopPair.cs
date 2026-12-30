using System.Text.Json;
using J=System.Text.Json.JsonElement;
using static Source;

internal sealed partial class Trial
{
    const string ProjectSelectionStop="ProjectSelectionUnavailable";
    const string ProjectGateOld="Select a current project in this city's construction menu.";
    sealed record RejectedSelection(string City,string Item,int Tile,int X,int Y,string Availability);
    sealed record SelectionRows(J Before,J After);
    sealed record SelectionProof(int Turn,int Seat,int Round,int Call,int Receiver,int Frame,int Observation,
        int StartSeq,int EndSeq,string City,string Item,int Tile,string Availability,string Heading,
        bool BattleNotice,int UnsignedTail,string ToolIdentitySha256,string BodySha256,string ViewSha256);
    readonly List<SelectionProof> projectStops=[];
    readonly List<SelectionProof> projectStopCandidates=[];

    // These views are emitted before dispatch. For this one-item plan the
    // writer always uses the exact id + "_0" for both ActionId and BatchId.
    static SelectionRows? ProjectStopPair(J tool,J[] tools,J[] orders,J[] views)
    {
        string id=tool.S("ToolCallId"),key=id+"_0";
        int t=tool.I("Turn"),seat=tool.I("EmpireIndex"),r=tool.I("Round");
        var d=tool.P("Delivery");
        if(string.IsNullOrWhiteSpace(id) || !UniqueKeys(tool) || t<=0 || seat is <0 or >3 || r<1 ||
           tool.I("ProviderCallSequence")<=0 || tool.S("ToolName")!="city_queue" ||
           tool.S("ErrorCode")!=ProjectSelectionStop || !FieldFalse(tool,"Succeeded") ||
           !FieldFalse(tool,"PendingVerification") || !FieldFalse(tool,"IsEndTurnGate") ||
           tool.I("OrderRows")!=0 || tool.I("VerifiedActions")!=0 || tool.P("ReceiptId").ValueKind!=JsonValueKind.Null ||
           tool.P("Observation").ValueKind!=JsonValueKind.Null || d.I("Schema")!=1 ||
           d.I("InputFrame")<0 || d.I("InputObservation")<=0 ||
           d.I("InputFrame")!=d.I("ReturnedFrame") || d.I("InputObservation")!=d.I("ReturnedObservation") ||
           Stamp(d,"InputCapturedAtUtc") is not {} time || Stamp(d,"ReturnedCapturedAtUtc")!=time ||
           new[]{"OrderText","MovementAlert","ReadAlert","PanelAlert"}.Any(k=>d.P(k).Known()) ||
           tools.Count(x=>x.S("ToolCallId").Same(id))!=1)return null;
        bool Related(string candidate)=>candidate.Same(id) || candidate.StartsWith(id+"_",StringComparison.OrdinalIgnoreCase);
        if(orders.Any(x=>x.S("ToolCallId").Same(id) || Related(x.S("ActionId"))))return null;
        var rows=views.Where(x=>Related(x.S("ActionId")) || Related(x.S("BatchId"))).Take(3).ToArray();
        if(rows is not [var p,var q])return null;
        int n=p.I("Seq");string path=$"action_views/T{t:D4}_E{seat}_seq{n:D4}_pre_action.json";
        if(n<=0 || n>=views.Length || q.I("Seq")!=(long)n+1 ||
           views.Count(v=>v.I("Seq")==n)!=1 || views.Count(v=>v.I("Seq")==n+1)!=1 ||
           !views[n-1].Equals(p) || !views[n].Equals(q) || p.S("Stage")!="pre_action" || p.S("Disposition")!="pre_action" ||
           q.S("Stage")!="post_unsubmitted" || q.S("Disposition")!="not_submitted" ||
           !FieldFalse(p,"Deduplicated") || !q.B("Deduplicated") || p.S("Sha256").Length!=64 ||
           !p.S("Sha256").All(char.IsAsciiHexDigit) || p.S("Sha256")!=q.S("Sha256") ||
           p.I("Bytes")<=0 || q.I("Bytes")!=p.I("Bytes") || Stamp(p,"TimestampUtc") is not {} start ||
           start<time || !(Stamp(q,"TimestampUtc")>start))return null;
        if(rows.Any(x=>!UniqueKeys(x) || x.I("Turn")!=t || x.I("Seat")!=seat ||
            x.S("ActionId")!=key || x.S("BatchId")!=key || x.S("RelativePath")!=path ||
            x.S("ToolName")!="city_queue" || x.S("ActionType")!=PlaceShared || x.S("NativeOrder")!=PlaceNative ||
            x.I("ItemIndex")!=1 || x.I("BatchTotal")!=1 || x.I("SandboxFrame")!=d.I("InputFrame") ||
            x.P("AutoQueuedPrerequisites").Known()))return null;
        return new(p,q);
    }

    // Mirror the preflight selection gate, not the later placement preview.
    // Only an explicit unavailable city entry and an independently recorded
    // claim by this player are distinguished. No site validity is inferred.
    static RejectedSelection? BlockedProjectAt(J tool,J view)
    {
        var arg=Parse(tool.S("ArgumentsJson"));var meta=view.P("Meta");var d=tool.P("Delivery");
        int seat=tool.I("EmpireIndex"),width=meta.I("WorldWidth"),height=meta.I("WorldHeight"),x=arg.I("x"),y=arg.I("y");
        string id=arg.S("cityId"),name=arg.S("item");
        if(!WholeObject(arg,5) || arg.S("op")!="start_shared" || !PositiveId(id) || id!=tool.S("TargetKey") ||
           !MemoryName(name) || !name.StartsWith("Extension_ArtificialWonder_",StringComparison.Ordinal) ||
           width<=0 || height<=0 || (long)width*height>int.MaxValue || x<0 || y<0 || x>=width || y>=height ||
           !UniqueKeys(view) || meta.S("BridgeVersion")!="0.6.20" || !meta.B("IsAlive") || !FieldFalse(meta,"IsReady") ||
           meta.S("GameId")=="" || meta.S("LoadId")=="" || meta.I("Turn")!=tool.I("Turn") || meta.I("EmpireIndex")!=seat ||
           meta.P("WorldSeed").Known() || meta.I("SandboxFrame")!=d.I("InputFrame") ||
           meta.I("SeatObservationSequence")!=d.I("InputObservation") || Stamp(meta,"CapturedAtUtc") is not {} capture ||
           Stamp(d,"InputCapturedAtUtc")!=capture || !HasRows(view,"UnavailableSections") || view.List("UnavailableSections").Any() ||
           view.List("Settlements").Where(c=>c.P("SettlementGuid").Value()==id).Take(2).ToArray() is not [var city] ||
           city.S("Status")!="City" || !HasRows(city,"AvailableConstructions") || !HasRows(city,"ConstructionQueue") ||
           city.List("AvailableConstructions").Where(c=>c.S("DefinitionName")==name).Take(2).ToArray() is not [var item] ||
           !item.B("IsEmpireWideConstruction") || !item.B("IsArtificialWonder") || !item.B("IsPositionable") ||
           item.P("ProviderEmpireIndex").D() is not decimal provider || provider!=-1 && provider!=seat ||
           !FieldFalse(item,"IsAvailable") || item.B("IsSharedParticipation"))return null;
        var world=view.P("WondersAndProjects");var map=view.P("Map");int index=y*width+x;
        if(world.List("ArtificialWonders").Where(c=>c.S("DefinitionName")==name).Take(2).ToArray() is not [var w] ||
           w.S("Status")!="Claimed" || !w.B("IsClaimedByViewer") || !w.B("PlacementCheckKnown") || !w.B("CanPlaceNow") ||
           !FieldFalse(w,"IsBuilt") || !FieldFalse(w,"IsInConstruction") || w.I("ClaimerEmpireIndex")!=seat ||
           w.I("ClaimedByEmpireIndex")!=seat || w.P("BuiltTileIndex").D()!=-1 || !map.B("HexTilesIncluded") ||
           map.List("ExploredHexTiles").Where(c=>c.I("TileIndex")==index).Take(2).ToArray() is not [var cell] ||
           cell.I("Column")!=x || cell.I("Row")!=y || cell.S("VisibilityState") is not ("LiveVisible" or "ExploredFogged") ||
           cell.S("VisibilityState")=="ExploredFogged" && item.S("VisibilityConstraint")=="True" && item.S("VisibilityStatus")=="Visible" ||
           cell.I("TerritoryIndex")<0 || map.List("ExploredTerritories").Where(c=>c.I("TerritoryIndex")==cell.I("TerritoryIndex"))
               .Take(2).ToArray() is not [var area] || area.I("OwnerEmpireIndex")!=seat ||
           area.P("SettlementGuid").Value()!=id || city.I("MainTerritoryIndex")!=cell.I("TerritoryIndex") &&
             !city.List("AttachedTerritoryIndices").Any(a=>a.D()==cell.I("TerritoryIndex")) ||
           city.List("ConstructionQueue").Any(q=>q.I("TargetTileIndex")==index || q.S("DefinitionName")==name) ||
           city.List("Districts").Any(q=>q.I("TileIndex")==index && q.S("DefinitionName")==name))return null;
        var flags=item.S("FailureFlags").Split(new[]{'|',','},StringSplitOptions.TrimEntries);
        if(flags.Length!=2 || !flags.Contains("NoValidTileInRegion") || !flags.Contains("ConstructionInsideBattle"))return null;
        return new(id,name,index,x,y,"NoValidTileInRegion, ConstructionInsideBattle");
    }
}
