using System.Collections;
using System.Text.Json.Serialization;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

// Input observation only. The parent proof owns both clocks and the unmodified body hash.
// No location, unit, map mask, terrain, other player or order result is copied here.
public sealed record PreviewVisibilityReceipt(int Schema,int Total,int Explored,int Visible,string TargetSight);

public sealed partial class MatchTelemetryRecorder
{
    internal void CapturePreviewVisibility(ToolSessionContext ctx,string? inputError,ToolCallAuditLine row,
        LlmToolCall call,ToolProcessOutcome outcome,EmpireCompleteHumanView? input,
        Dictionary<string,string> feedback,ToolDeliveryProof.FirstPanelFailure.Batch batch)
    {
        if((row.ErrorCode=="CombatPreviewOutOfScope" ||
            row.ErrorCode==LiveStrikePanel.PositionCode && ctx.CurrentRoundIndex==row.Round) &&
           call.Name=="view_panel" && !outcome.Succeeded &&
           inputError==null && !ctx.InputClosed && !ctx.LastRefreshFailed && !ctx.NeedsFreshViewBeforeNextMutation &&
           ReferenceEquals(ctx.Recorder,this) && ctx.Turn==row.Turn && ctx.EmpireIndex==row.EmpireIndex &&
           row.Delivery is {} proof && feedback.TryGetValue(call.Id,out var text))
            row.Delivery=proof.WithPreviewVisibility(_manifest,row,call,outcome,input,text,batch,feedback.Count-1);
    }
}

public sealed partial record ToolDeliveryProof
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public PreviewVisibilityReceipt? PreviewVisibility {get;init;}

    // Only the original read slot before CommitTool. A later read at the same frame is insufficient.
    internal ToolDeliveryProof WithPreviewVisibility(MatchManifestRecord run,ToolCallAuditLine row,LlmToolCall call,
        ToolProcessOutcome result,EmpireCompleteHumanView? input,string text,FirstPanelFailure.Batch batch,int slot)
    {
        ToolDeliveryProof None()=>PreviewVisibility==null?this:this with {PreviewVisibility=null};
        var code=row.ErrorCode;
        if(code is not ("CombatPreviewOutOfScope" or LiveStrikePanel.PositionCode))return None();
        if(Schema!=1 || !ReferenceEquals(row.Delivery,this) || PanelAlert!=null || OrderText!=null ||
           call.Name!="view_panel" || call.ArgumentsJson is not {Length:>0 and <=512} ||
           !batch.MatchesOriginalSlot(slot,call) || row.ToolCallId!=call.Id || row.ToolName!=call.Name ||
           row.ArgumentsJson!=call.ArgumentsJson || row.Round<=0 || row.ProviderCallSequence is not >0 ||
           row.Succeeded || row.PendingVerification || row.VerifiedActions!=0 || row.Observation!=null ||
           row.IsEndTurnGate || row.OrderRows!=null || row.ReceiptId!=null ||
           row.TargetKey!="military" || result.TargetKey!=row.TargetKey || result.Succeeded ||
           result.ErrorCode!=code || result.AuditedActions is not {Count:0} ||
           result.ReadAlert!=null || result.TurnAlert!=null || !ReferenceEquals(input,result.UpdatedView) ||
           input?.Meta is not {BridgeVersion:"0.6.20",IsAlive:true,EmpireIndex:>=0,EmpireGuid:>0,
               WorldSeed:null,WorldWidth:>0,WorldHeight:>0,Turn:>0,SandboxFrame:>=0,SeatObservationSequence:>0} m ||
           m.EmpireIndex!=row.EmpireIndex || m.EmpireIndex>=m.NumberOfMajorEmpires || m.Turn!=row.Turn ||
           string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
           run.Status!="Running" || run.PluginVersion!=m.BridgeVersion || run.GameId!=m.GameId ||
           run.LastLoadId!=m.LoadId || run.WorldWidth!=m.WorldWidth || run.WorldHeight!=m.WorldHeight ||
           run.WorldWrap!=m.WorldWrap || run.NumberOfMajorEmpires!=m.NumberOfMajorEmpires ||
           m.CapturedAtUtc==default || m.CapturedAtUtc.Offset!=TimeSpan.Zero ||
           InputFrame!=m.SandboxFrame || ReturnedFrame!=InputFrame ||
           InputObservation!=m.SeatObservationSequence || ReturnedObservation!=InputObservation ||
           InputCapturedAtUtc!=m.CapturedAtUtc || ReturnedCapturedAtUtc!=InputCapturedAtUtc ||
           InputCapturedAtUtc?.Offset!=TimeSpan.Zero || ReturnedCapturedAtUtc?.Offset!=TimeSpan.Zero ||
           input.UnavailableSections is not {Count:0} || input.DiagnosticsWarnings is not {Count:0} ||
           !EmpireTurnToolSession.HasDecisionFrame(input) ||
           input.Map is not {HexTilesIncluded:true,ExploredHexTiles:{Count:>0} cells,ExploredTerritories:not null,
               DetectedTileCount:int coverage} map || map.TotalWorldTiles!=(long)m.WorldWidth*m.WorldHeight ||
           map.ExploredTileCount!=cells.Count || cells.Count>map.TotalWorldTiles)return None();

        if(!TurnToolCatalog.TryParseArguments(call.Name,call.ArgumentsJson,out var args) ||
           args.Count!=2 || args.Keys.Any(k=>k is not ("tab" or "targetId")) || args["tab"]!="military")return None();
        int target;
        string refusal;
        if(code==LiveStrikePanel.PositionCode)
        {
            if(result.RefusedMissileTile(input,call,args["targetId"]) is not int tile ||
               tile<0 || tile>=map.TotalWorldTiles || PreviewVisibility!=null ||
               this!=Capture(text,row.EmpireIndex,row.Turn,input,input,call.Name,call.ArgumentsJson,action:call.Id))
                return None();
            target=tile;
            refusal=LiveStrikePanel.PositionRefusal;
        }
        else
        {
            if(!LiveCombatPreviewPanel.TryParseSelector("military",args["targetId"],input,out var query) ||
               query is not {Kind:CombatPreviewChecks.NuclearReadinessKind,SquadronGuid:ulong squad,TileIndex:int tile} ||
               tile<0 || tile>=map.TotalWorldTiles || !CombatPreviewChecks.OwnsSquadron(input,squad) ||
               args["targetId"]!=FormattableString.Invariant($"nuclear:{squad}:{tile%m.WorldWidth},{tile/m.WorldWidth}"))
                return None();
            target=tile;
            refusal=$"ERROR [{code}]: Tile `{target}` is not confirmed LiveVisible on your map. "+
                "No range or target check ran. Omit the tile for unit readiness only.";
        }
        if(result.Feedback!=refusal || text!=EmpireTurnToolSession.FramePlayerPanel(call,input,refusal) ||
           text.Length!=BodyChars || !HasFullBody(text))return None();

        // PlayerViewBoundary checked this page on ingress. Recount only its public sight labels.
        // A missing row means Unknown only after the complete explored set has been verified.
        var dense=map.TotalWorldTiles<=64L*cells.Count?new BitArray(map.TotalWorldTiles):null;
        var sparse=dense==null?new HashSet<int>(cells.Count):null;
        int visible=0,detected=0;
        string sight="Unknown";
        foreach(var cell in cells)
        {
            if(cell==null || cell.TileIndex<0 || cell.TileIndex>=map.TotalWorldTiles ||
               cell.Column!=cell.TileIndex%m.WorldWidth || cell.Row!=cell.TileIndex/m.WorldWidth ||
               (dense==null?!sparse!.Add(cell.TileIndex):dense[cell.TileIndex]))return None();
            if(dense!=null)dense[cell.TileIndex]=true;
            string state=cell.VisibilityState;
            switch(state)
            {
                case "LiveVisible": visible++;break;
                case "Detected": detected++;break;
                case "ExploredFogged": break;
                default:return None();
            }
            if(cell.TileIndex==target)sight=state;
        }
        // Detector coverage may overlap live sight. It is not the number of Detected rows.
        if(sight=="LiveVisible" || visible!=map.VisibleTileCount || coverage<detected || coverage>visible+detected)
            return None();
        return this with {PreviewVisibility=new(1,map.TotalWorldTiles,cells.Count,visible,sight)};
    }
}
