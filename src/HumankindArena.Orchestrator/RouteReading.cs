using System.Globalization;
using System.Text.Json;
using HumankindArena.Orchestrator.Tools;
using System.Security.Cryptography;
using System.Text;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

// Scope this operator evidence to the exact route requested by this seat.
// The original diagnostics, labels, destination flags and unrevealed cells
// never enter the receipt. A blocked or withheld path has no recorded steps.
public sealed record PublishedLeg(int Tile,int Index,decimal? Cost,bool NativeScale,string FlagsDigest);
public sealed record RouteReading(int Viewer,int Turn,int Frame,int Width,int Height,ulong Army,
    int Origin,int Destination,int Horizon,string Scope,string ArgumentsSha256,string State,bool AStar,bool Direct,int? Via,
    PublishedLeg[] Steps)
{
    private static string Hash(string text)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    static string Identity(TurnMetaAndVictoryState m)=>Hash(Hash(m.GameId)+Hash(m.LoadId));
    static bool Selected(string args,RoutePreviewRequestDto q,int width,int height,bool plain=false)
    {
        if(args.Length>8192)return false;
        try{
            using var d=JsonDocument.Parse(args);
            if(d.RootElement.ValueKind!=JsonValueKind.Object)return false;
            var entries=new Dictionary<string,string>(StringComparer.Ordinal);
            foreach(var field in d.RootElement.EnumerateObject()){
                if(field.Value.ValueKind is not (JsonValueKind.String or JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False) ||
                    !entries.TryAdd(field.Name,field.Value.ToString()))return false;
            }
            if(plain && entries.Count!=4)return false;
            bool Number(string key,out int result)=>int.TryParse(entries.GetValueOrDefault(key),NumberStyles.None,CultureInfo.InvariantCulture,out result);
            return entries.GetValueOrDefault("armyId")==q.ArmyGuid.ToString(CultureInfo.InvariantCulture) &&
                Number("x",out var x) && Number("y",out var y) && x<width && y<height &&
                (long)y*width+x==q.TargetTileIndex && PlayerRouteInput.Parse(entries,out var options,out _) &&
                RouteDisclosure.SameOptions(options,q.Options) && RouteDisclosure.SameOptions(q.Options,options);
        }catch(JsonException){
            Console.Error.WriteLine("[RouteReading] Invalid selector JSON. No movement evidence was recorded.");
            return false;
        }
    }

    // Only a fully bound request or projection can report snapshot contention.
    // Neither a missing formation nor a busy read supplies a path or applied options.
    internal static bool BoundReadFailure(EmpireCompleteHumanView v,RoutePreviewRequestDto q,
        RoutePreviewResponseDto reply,LlmToolCall call)
    {
        if(call?.Name!="map_route" || string.IsNullOrWhiteSpace(call.Id) || string.IsNullOrWhiteSpace(call.ArgumentsJson) ||
           v?.Meta is not {BridgeVersion:"0.6.20",IsAlive:true,WorldSeed:null,Turn:>0,EmpireGuid:>0,
               EmpireIndex:>=0,SandboxFrame:>=0,SeatObservationSequence:>0,WorldWidth:>0,WorldHeight:>0} m ||
           m.EmpireIndex>=m.NumberOfMajorEmpires || m.CapturedAtUtc==default || m.CapturedAtUtc.Offset!=TimeSpan.Zero ||
           string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
           (long)m.WorldWidth*m.WorldHeight>1000000 || v.UnavailableSections is not {Count:0} ||
           q?.ExpectedTurn!=m.Turn || q.LoadId!=m.LoadId || q.ArmyGuid==0 || q.Options?.MaxTurns is not >0 ||
           q.ExpectedOriginTileIndex==q.TargetTileIndex || reply is not {Succeeded:false,TerrainOnly:false,
               TotalSteps:0,Steps:{Count:0},StepTileIndices:{Count:0},TruncatedByUnexplored:false,UnexploredBoundaryTileIndex:-1,
               EffectiveOptions:null,PathResultStatus:null,AStarResultStatus:null,TurnsRequired:null} ||
           !PlayerViewBoundary.Matches(m.EmpireIndex,q,reply) || !RouteDisclosure.Bound(q,reply) ||
           !Selected(call.ArgumentsJson,q,m.WorldWidth,m.WorldHeight) ||
           !TurnToolCatalog.TryParseArguments(call.Name,call.ArgumentsJson,out var args) ||
           args.Keys.Any(k=>k is not ("armyId" or "x" or "y") && !PlayerRouteInput.Keys.Contains(k)) ||
           !RouteDisclosure.CurrentCell(v,q.ExpectedOriginTileIndex) || FieldIdentity.Army(v,q.ArmyGuid) is not {} army ||
           army.TileIndex!=q.ExpectedOriginTileIndex || army.Column!=army.TileIndex%m.WorldWidth ||
           army.Row!=army.TileIndex/m.WorldWidth || FieldIdentity.Visible(v,army.TileIndex)?.VisibleArmyGuid!=q.ArmyGuid ||
           MovementSearch.TrySelect(v,q.ArmyGuid,q.Options.MaxTurns,out _) is not {} selection ||
           selection.Origin!=army.TileIndex)return false;
        if(reply.OriginTileIndex==-1)
            return reply.RequestStatus==null && reply.Message==$"Army {q.ArmyGuid} not found for Empire {m.EmpireIndex}.";
        return reply.OriginTileIndex==selection.Origin && reply.RequestStatus=="AiSnapshotBusy" &&
            (reply.Message=="Player path request AiSnapshotBusy (transient AI snapshot lock contention). Retry shortly. No order sent." ||
             reply.Message=="AI snapshot mutex busy. Retry shortly.") &&
            RouteDisclosure.CurrentCell(v,q.TargetTileIndex) &&
            (q.Options.ForcedPenultimateTile is not int via || RouteDisclosure.CurrentCell(v,via));
    }

    internal static bool AbsentFromRoster(EmpireCompleteHumanView before,EmpireCompleteHumanView after,ulong id)
    {
        if(!PlayerViewBoundary.SameFrameScope(before,after) || FieldIdentity.Army(before,id)==null ||
           after.Meta is not {IsAlive:true,WorldSeed:null} b || before.Meta.EmpireGuid==0 || before.Meta.CapturedAtUtc==default ||
           b.BridgeVersion!=before.Meta.BridgeVersion || b.EmpireGuid!=before.Meta.EmpireGuid ||
           b.NumberOfMajorEmpires!=before.Meta.NumberOfMajorEmpires || b.SandboxFrame<before.Meta.SandboxFrame ||
           !(b.SeatObservationSequence>before.Meta.SeatObservationSequence) || b.CapturedAtUtc<=before.Meta.CapturedAtUtc ||
           b.CapturedAtUtc.Offset!=TimeSpan.Zero || after.UnavailableSections is not {Count:0} ||
           after.Map is not {HexTilesIncluded:true,ExploredHexTiles:{} cells} ||
           cells.Any(h=>h==null || h.VisibleArmyGuid==id) || after.Military?.OwnArmies is not {} own ||
           own.Count!=after.Military.OwnArmyCount || own.Count!=after.Military.OwnArmiesTotalCount)return false;
        var seen=new HashSet<ulong>();
        return own.All(a=>a!=null && a.OwnerEmpireIndex==b.EmpireIndex && a.ArmyGuid!=id &&
            a.ArmyGuid!=0 && seen.Add(a.ArmyGuid));
    }

    // A terrain-only reply has no applied options. Echo the choice only if
    // the typed request and the original five fields agree for a visible army.
    private static string EndpointRequest(EmpireCompleteHumanView v,RoutePreviewRequestDto query,
        RoutePreviewResponseDto reply,string args,string shown)
    {
        int tile=query.TargetTileIndex;
        if(query.Options?.AcceptHostileAtDestination is not bool choice ||
            query.Options.MaxTurns is not int horizon || !RouteDisclosure.CurrentCell(v,tile) ||
            FieldIdentity.Army(v,query.ArmyGuid) is not {} actor ||
            FieldIdentity.VisibleForeignArmy(v,tile) is not {} other || other.IsInvisible==true ||
            FieldIdentity.Visible(v,tile)?.VisibleArmyGuid!=other.ArmyGuid ||
            v.Military.VisibleForeignArmies.Count(f=>f?.TileIndex==tile)!=1 ||
            v.Military.VisibleForeignArmies.Count(f=>f?.ArmyGuid==other.ArmyGuid)!=1 ||
            v.Military.OwnArmies.Any(a=>a==null || a.TileIndex==tile || a.ArmyGuid==other.ArmyGuid) ||
            shown!=LiveMapDatabase.FormatRoutePreview(v,actor,other.Column,other.Row,reply))return shown;
        // Selected has already rejected duplicate keys and mismatched selectors.
        using var doc=JsonDocument.Parse(args);
        var raw=doc.RootElement;
        if(raw.EnumerateObject().Count()!=5 ||
            !raw.TryGetProperty("armyId",out var id) || id.ValueKind!=JsonValueKind.String ||
            !raw.TryGetProperty("x",out var x) || x.ValueKind!=JsonValueKind.Number ||
            !raw.TryGetProperty("y",out var y) || y.ValueKind!=JsonValueKind.Number ||
            !raw.TryGetProperty("maxTurns",out var n) || n.ValueKind!=JsonValueKind.Number ||
            n.GetRawText()!=horizon.ToString(CultureInfo.InvariantCulture) ||
            !raw.TryGetProperty("acceptHostileAtDestination",out var flag) ||
            flag.ValueKind!=(choice?JsonValueKind.True:JsonValueKind.False))return shown;
        string selected=choice?"true":"false";
        return shown+FormattableString.Invariant($"\nRequest only. Own armyId={actor.ArmyGuid}, maxTurns={horizon}, acceptHostileAtDestination={selected}.")+
            FormattableString.Invariant($" No applied options reported. Military range:{actor.ArmyGuid}:{horizon} checks visible stops only. It cannot establish passage or attack permission.");
    }

    // A terrain-only reply does not disclose a path or a failure cause.
    // Offer the matching read-only range query for this exact viewer only.
    // The suggestion does not create a RouteReading or submit any command.
    internal static string RangeHint(EmpireCompleteHumanView v,RoutePreviewRequestDto query,
        RoutePreviewResponseDto reply,string? args,string shown)
    {
        if(v?.Meta is not {IsAlive:true,WorldSeed:null,SandboxFrame:>=0,SeatObservationSequence:>0,
            BridgeVersion:"0.6.20",Turn:>0,EmpireIndex:>=0,WorldWidth:>0,WorldHeight:>0} m ||
            (long)m.WorldWidth*m.WorldHeight>1000000 || m.CapturedAtUtc==default ||
            string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
            v.UnavailableSections is not {Count:0} || string.IsNullOrWhiteSpace(args) ||
            query?.ExpectedTurn!=m.Turn || query.LoadId!=m.LoadId || query.Options?.MaxTurns is not int horizon ||
            horizon<=0 || query.ArmyGuid==0 ||
            query.ExpectedOriginTileIndex==query.TargetTileIndex || reply is not {TerrainOnly:true,Succeeded:false} ||
            !PlayerViewBoundary.Matches(m.EmpireIndex,query,reply) || !RouteDisclosure.Bound(query,reply) ||
            !Selected(args,query,m.WorldWidth,m.WorldHeight) || !RouteDisclosure.CurrentCell(v,query.ExpectedOriginTileIndex) ||
            MovementSearch.TrySelect(v,query.ArmyGuid,horizon,out _) is not {} own ||
            own.Origin!=query.ExpectedOriginTileIndex || own.MaxTurns!=horizon ||
            v.Map.ExploredHexTiles.Single(h=>h.TileIndex==own.Origin).VisibleArmyGuid!=query.ArmyGuid ||
            v.Map.ExploredHexTiles.Where(h=>h.TileIndex==query.TargetTileIndex).Take(2).ToArray() is not [var spot] ||
            spot.Column!=query.TargetTileIndex%m.WorldWidth || spot.Row!=query.TargetTileIndex/m.WorldWidth ||
            string.IsNullOrEmpty(shown) || !shown.Contains("No order sent.",StringComparison.Ordinal))return shown;
        if(RouteDisclosure.EndpointOptions(query.Options))return EndpointRequest(v,query,reply,args,shown);
        if(shown.Contains("range:",StringComparison.Ordinal))return shown;
        string target=$"({spot.Column},{spot.Row})";
        bool history=(spot.VisibilityState is "ExploredFogged" or "Detected") && FormationButtonChecks.Identifier(spot.TerrainType) &&
            shown.StartsWith($"Route withheld outside live sight. Your explored map shows {spot.TerrainType} at {target}. ",
                StringComparison.Ordinal) && shown.Contains($"armyId={own.Army}, x={spot.Column}, y={spot.Row} and an explicit maxTurns.",StringComparison.Ordinal);
        bool here=RouteDisclosure.CurrentCell(v,query.TargetTileIndex) && shown.StartsWith(
            $"No confirmable LiveVisible route for Army {own.Army} ({own.Origin%m.WorldWidth},{own.Origin/m.WorldWidth}) → {target} ",
            StringComparison.Ordinal);
        if(!history && !here)return shown;
        return shown+$"\nRead-only check for visible stops at your chosen horizon: view_panel(tab=\"military\", targetId=\"range:{own.Army}:{horizon}\")."+
            " Range does not confirm a route to the target or permission to establish an outpost.";
    }

    internal static RouteReading? Capture(EmpireCompleteHumanView v,RoutePreviewRequestDto query,
        RoutePreviewResponseDto reply,string? args)
    {
        if(v?.Meta is not {} m || m.Turn<1 || m.EmpireIndex<0 || m.SandboxFrame<0 || m.WorldWidth<=0 ||
            m.WorldHeight<=0 || string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
            v.UnavailableSections is not {Count:0} || query?.ExpectedTurn!=m.Turn || query.LoadId!=m.LoadId ||
            query.ArmyGuid==0 || query.Options?.MaxTurns is not >0 || string.IsNullOrWhiteSpace(args) ||
            reply?.Steps==null || reply.StepTileIndices==null || reply.TotalSteps is <0 or >8192 ||
            !RouteDisclosure.Bound(query,reply) || !PlayerViewBoundary.Matches(m.EmpireIndex,query,reply))return null;
        int start=query.ExpectedOriginTileIndex,target=query.TargetTileIndex;
        bool Current(int tile)=>tile>=0 && tile<(long)m.WorldWidth*m.WorldHeight && RouteDisclosure.CurrentCell(v,tile);
        if(start==target || !Current(start) || !Current(target) || !Selected(args,query,m.WorldWidth,m.WorldHeight))return null;
        var found=v.Military?.OwnArmies?.Where(a=>a!=null && a.ArmyGuid==query.ArmyGuid).Take(2).ToArray();
        if(found is not [var own] || own.OwnerEmpireIndex!=m.EmpireIndex || own.TileIndex!=start ||
            own.Column!=start%m.WorldWidth || own.Row!=start/m.WorldWidth || reply.OriginTileIndex!=start)return null;
        string state=reply.TerrainOnly?"NoDisclosedPath":reply is {Succeeded:true,RequestStatus:"Completed",PathResultStatus:"Success"}?
            "Confirmed":reply is {Succeeded:false,RequestStatus:"Completed",PathResultStatus:"Fail"}?"Fail":"";
        if(state=="" || state!="Confirmed" && reply.TotalSteps!=0)return null;
        var legs=new PublishedLeg[reply.TotalSteps];
        int prior=1;
        for(int i=0;i<legs.Length;i++){
            var leg=reply.Steps[i];
            if(!Current(leg.TileIndex) || leg.Column!=leg.TileIndex%m.WorldWidth || leg.Row!=leg.TileIndex/m.WorldWidth ||
                leg.TurnIndex<prior || !RouteDisclosure.PublicStep(leg))return null;
            bool scaled=leg.TransitionCostRaw.HasValue;
            if(scaled && leg.TransitionCost==null)return null;
            legs[i]=new(leg.TileIndex,leg.TurnIndex,leg.TransitionCost,scaled,Hash(leg.TransitionFlags));
            prior=leg.TurnIndex;
        }
        var opt=reply.EffectiveOptions;
        // A single published leg leaves the selected origin. It has no A* prefix,
        // and the Bridge reserves its direct Unset marker for an unforced search.
        if(opt?.ForcedPenultimateTile is int via && (!Current(via) || legs.Length==0 ||
            (legs.Length==1 ? via!=start || reply.AStarResultStatus is not (null or "Success") :
                legs[^2].Tile!=via)))return null;
        return new(m.EmpireIndex,m.Turn,m.SandboxFrame,m.WorldWidth,m.WorldHeight,own.ArmyGuid,start,target,
            query.Options.MaxTurns.Value,Identity(m),Hash(args),state,reply.AStarResultStatus=="Success",
            reply.AStarResultStatus=="Unset" && opt?.AcceptDirectTransition==true,opt?.ForcedPenultimateTile,legs);
    }

    // The player's input and the new search have different clocks. Link only
    // the selected destination. Neither the path nor its predicted time is a receipt.
    internal string ActiveDestination(EmpireCompleteHumanView view,RoutePreviewRequestDto query,string? args,string shown)
    {
        if(State!="Confirmed" || Via!=null || Steps is not {Length:>0} || Steps[^1]?.Tile!=Destination ||
           view?.Meta is not {IsAlive:true,WorldSeed:null,WorldWidth:>0,WorldHeight:>0,EmpireIndex:>=0,
               Turn:>0,SandboxFrame:>=0,SeatObservationSequence:>0} m || m.CapturedAtUtc==default ||
           (long)m.WorldWidth*m.WorldHeight>1_000_000 || view.UnavailableSections is not {Count:0} ||
           !PlayerViewBoundary.SupportsLiveOrders(m.BridgeVersion) || string.IsNullOrWhiteSpace(args) ||
           !SameInput("map_route",args,m.EmpireIndex,m.Turn,m.SandboxFrame,view) ||
           query?.ExpectedTurn!=Turn || query.LoadId!=m.LoadId || query.ArmyGuid!=Army || query.Options?.MaxTurns!=Horizon ||
           query.TargetTileIndex!=Destination || query.ExpectedOriginTileIndex!=Origin || Origin==Destination ||
           RouteDisclosure.EndpointOptions(query.Options) || !Selected(args,query,Width,Height,true) ||
           !RouteDisclosure.CurrentCell(view,Origin) || !RouteDisclosure.CurrentCell(view,Destination) ||
           Steps.Any(p=>p==null || p.Index<1 || p.Index>Horizon || !RouteDisclosure.CurrentCell(view,p.Tile)) ||
           FieldIdentity.Visible(view,Origin)?.VisibleArmyGuid!=Army || FieldIdentity.Visible(view,Destination)?.VisibleArmyGuid!=0 ||
           view.Military?.VisibleForeignArmies==null || view.Military.VisibleForeignArmies.Any(a=>
               a==null || a.TileIndex==Origin || a.TileIndex==Destination || a.ArmyGuid==Army) ||
           view.Military.OwnArmies==null || view.Military.OwnArmies.Any(a=>
               a==null || a.TileIndex==Destination || a.TileIndex==Origin && a.ArmyGuid!=Army) ||
           MovementSearch.TrySelect(view,Army,Horizon,out _)?.Origin!=Origin ||
           FieldIdentity.Army(view,Army) is not {IsLocked:false,IsAutoExplore:false,IsRetreating:false,
               OwnCondition:{OwnRosterVerified:true,HasGoToAction:true,IsLockedByBattle:false}} army ||
           army.Column!=Origin%Width || army.Row!=Origin/Width || army.GoToDestinationTileIndex!=Destination ||
           !shown.StartsWith($"## Army {Army} · ({army.Column},{army.Row}) → ({Destination%Width},{Destination/Width})"+
               Environment.NewLine+$"Player path status Success. Search horizon {Horizon} turn(s)."+Environment.NewLine,
               StringComparison.Ordinal))return shown;
        string cue=FormattableString.Invariant($"At input F{Frame} army {Army} had GoTo active for ({Destination%Width},{Destination/Width}). Arrival is unconfirmed. This preview changes no orders or permissions. Check position in view_panel(tab=\"military\"). Do not repeat move_army just to check progress.");
        return shown.Contains(cue,StringComparison.Ordinal)?shown:shown+(shown.EndsWith('\n')?"":"\n")+cue;
    }

    internal bool SameInput(string? name,string? args,int viewer,int turn,int? frame,EmpireCompleteHumanView? v)=>
        name=="map_route" && !string.IsNullOrEmpty(args) && Hash(args)==ArgumentsSha256 &&
        v?.Meta is {} m && m.WorldWidth==Width && m.WorldHeight==Height && m.EmpireIndex==viewer && m.Turn==turn &&
        !string.IsNullOrEmpty(m.GameId) && !string.IsNullOrEmpty(m.LoadId) && Identity(m)==Scope &&
        m.SandboxFrame==frame && Viewer==viewer && Turn==turn && Frame==frame;
}
