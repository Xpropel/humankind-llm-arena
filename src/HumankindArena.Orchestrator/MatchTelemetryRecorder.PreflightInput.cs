using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.Recording;

namespace HumankindArena.Orchestrator;

public sealed partial class ToolCallAuditLine
{
    // The offline reader owns this optional schema. Older sessions need no new recovery input.
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public JsonElement? PreflightInput {get;set;}
}

public sealed partial class MatchTelemetryRecorder
{
    // Run before the session appends notices or sets its next-mutation refresh flag.
    // The reminder is a player-facing explanation. The local ticket contains only the rejection.
    internal CheckedPreflight? CheckPreflightRefusal(ToolSessionContext ctx,LlmToolCall call,
        EmpireCompleteHumanView input,ToolProcessOutcome result) =>
        PackedActionViews && ReferenceEquals(ctx.Recorder,this) ? CheckedPreflight.Bind(ctx,call,input,result) : null;

    internal sealed class CheckedPreflight
    {
        private readonly EmpireCompleteHumanView page;
        private readonly GameActionCommandDto command;
        private readonly GameActionResultDto ticket;
        private readonly string reason;
        private readonly (int,long?,DateTimeOffset) clock;
        private readonly byte[] frozen;
        internal string Body {get;}

        // Bind the full serialized observation before any session finalizer runs.
        // Identical object identity and clock values do not exclude in-place edits.
        internal bool MatchesContent(byte[] digest)=>frozen.AsSpan().SequenceEqual(digest);

        private CheckedPreflight(EmpireCompleteHumanView page,GameActionCommandDto command,GameActionResultDto ticket,string body)
        {
            using var hash=SHA256.Create();
            using var sink=new CryptoStream(Stream.Null,hash,CryptoStreamMode.Write);
            JsonSerializer.Serialize(sink,page,PlayerArchiveJson.Write);
            sink.FlushFinalBlock();
            frozen=hash.Hash ?? throw new InvalidDataException("Missing preflight digest.");
            this.page=page;this.command=command;this.ticket=ticket;reason=ticket.Message;Body=body;
            clock=(page.Meta.SandboxFrame,page.Meta.SeatObservationSequence,page.Meta.CapturedAtUtc);
        }

        internal bool Matches(EmpireCompleteHumanView input,GameActionCommandDto cmd,GameActionResultDto refusal) =>
            ReferenceEquals(page,input) && ReferenceEquals(command,cmd) && ReferenceEquals(ticket,refusal) &&
            reason==refusal.Message && clock==(input.Meta.SandboxFrame,input.Meta.SeatObservationSequence,input.Meta.CapturedAtUtc);

        internal static CheckedPreflight? Bind(ToolSessionContext ctx,LlmToolCall call,
            EmpireCompleteHumanView input,ToolProcessOutcome result)
        {
            try
            {
                if(!ReferenceEquals(result.UpdatedView,input) || call.Name!="air_command" ||
                   result.Succeeded || result.ErrorCode!="OperationUnavailable" ||
                   result.AuditedActions is not [(var cmd,var ticket)] || ticket.OrderType!="PreFlightValidation" ||
                   cmd.ActionType is not ("air_strike" or "missile_strike" or "nuclear_strike") ||
                   !TurnToolCatalog.TryParseArguments(call.Name,call.ArgumentsJson,out var args) ||
                   SimulationOrderToolHandler.ValidateAgainstLiveState(cmd,input) is not {} reason ||
                   reason!=ticket.Message || !reason.StartsWith("ERROR [OperationUnavailable]: ",StringComparison.Ordinal))return null;
                string expected=reason+SimulationOrderToolHandler.StrikeSightNote(ctx,call,args,cmd,input,reason);
                return result.Feedback==expected?new(input,cmd,ticket,expected):null;
            }
            catch(Exception ex) when (ex is ArgumentException or InvalidOperationException or
                JsonException or FormatException or OverflowException or InvalidDataException or KeyNotFoundException or
                CryptographicException or IOException or NotSupportedException)
            {
                System.Diagnostics.Trace.TraceWarning("Preflight input could not be bound. Kept the local refusal without attaching a page.");
                return null;
            }
        }
    }

    // Never add these pages to the action index or the same-turn witness cache.
    // A failed local check can already have requested a fresh view for the NEXT mutation.
    internal void CapturePreflightInput(ToolSessionContext ctx,LlmCallAuditRecord provider,
        ToolDeliveryProof.FirstPanelFailure.Batch batch,LlmToolCall call,EmpireCompleteHumanView? input,
        ToolProcessOutcome result,ToolCallAuditLine row,Dictionary<string,string> feedback,CheckedPreflight? checkedRefusal)
    {
        row.PreflightInput=null;
        try
        {
            int slot=feedback.Count-1;
            if(checkedRefusal==null || !PackedActionViews || !ReferenceEquals(ctx.Recorder,this) || ctx.InputClosed || ctx.AfterReady ||
               ctx.LastRefreshFailed || ctx.ReplyOnlyGuidance || ctx.InFlight!=null || ctx.CurrentRoundIndex!=row.Round ||
               ctx.Turn!=row.Turn || ctx.EmpireIndex!=row.EmpireIndex || !batch.MatchesOriginalSlot(slot,call) ||
               !feedback.TryGetValue(call.Id,out var text) || input==null || !ReferenceEquals(input,result.UpdatedView) ||
               !PreflightSource(provider,call,row,slot,input) || !PreflightRefusal(call,row,input,result,text,checkedRefusal))return;

            var m=input.Meta;
            PlayerViewBoundary.Check(input,row.EmpireIndex,_manifest.GameId,row.Turn);
            var raw=JsonSerializer.SerializeToUtf8Bytes(input,PlayerArchiveJson.Write);
            var digest=SHA256.HashData(raw);
            if(!checkedRefusal.MatchesContent(digest))return;
            var encoded=ActionPageCodec.Encode(raw);
            string relative=FormattableString.Invariant(
                $"preflight/action_views/T{row.Turn:D4}_E{row.EmpireIndex}_C{provider.CallSequence:D4}_S{slot:D2}.json.gz");
            var receipt=JsonSerializer.SerializeToElement(new
            {
                Schema=1,Slot=slot,result.AuditedActions[0].Cmd.ActionType,ToolDigest=provider.ReturnedToolDigests![slot],
                RelativePath=relative,Bytes=raw.Length,Sha256=Convert.ToHexString(digest).ToLowerInvariant(),
                encoded.Storage.StoredBytes,encoded.Storage.StoredSha256
            });
            if(!PreflightRun(m) || !RoomForPreflight(RecordingSpace.Measure(RunDirectory),encoded.Data.Length))return;
            PublishPreflightInput(relative,encoded.Data,encoded.Storage);
            if(PreflightRun(m))row.PreflightInput=receipt;
        }
        catch(Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException or UnauthorizedAccessException or JsonException or InvalidDataException or NotSupportedException or OverflowException or KeyNotFoundException or FormatException or CryptographicException)
        {
            System.Diagnostics.Trace.TraceWarning("Could not record an optional preflight page. The original refusal is unchanged.");
            // CommitTool still owns the rejection, the receipt ID and every ledger failure.
            row.PreflightInput=null;
        }
    }

    // Optional observations must leave the normal recording reserve intact.
    internal static bool RoomForPreflight(RecordingSpace.Capacity? capacity,int bytes)=>
        bytes>0 && capacity is {Valid:true} volume && volume.Available-bytes>=volume.Reserve+65536;

    private bool PreflightRun(TurnMetaAndVictoryState m)
    {
        lock(_fileLock)
            return PackedActionViews && _manifest.RedactedConfig?.CompactActionViews==true &&
                _manifest.Status=="Running" && _manifest.PluginVersion==m.BridgeVersion &&
                _manifest.GameId==m.GameId && _manifest.LastLoadId==m.LoadId &&
                _manifest.WorldWidth==m.WorldWidth && _manifest.WorldHeight==m.WorldHeight &&
                _manifest.WorldWrap==m.WorldWrap && _manifest.NumberOfMajorEmpires==m.NumberOfMajorEmpires &&
                (_manifest.LastRecordedTurn is not int last || last<=m.Turn) &&
                !_actionViewWriteBlocked && !_toolLedgerUncertain && !_incompleteToolCommit;
    }

    private bool PreflightSource(LlmCallAuditRecord c,LlmToolCall call,ToolCallAuditLine row,int slot,
        EmpireCompleteHumanView page)
    {
        if(c is not {Succeeded:true,ParseSucceeded:true,HttpStatusCode:200,WireMatches:true,StreamRequested:false,
               SseChunkCount:0,CallSequence:>0,Round:>0,PhaseKind:"Interactive",SubPhase:1,SubPhaseIndex:1,
               FinishReason:"tool_calls" or "function_call" or "stop",RequestSha256:{Length:64} request,
               ReturnedToolDigests:{Length:>0 and <=64} hashes} ||
           !request.All(char.IsAsciiHexDigitUpper) || c.OutputCapExceeded==true || !string.IsNullOrEmpty(c.ErrorMessage) ||
           !string.IsNullOrEmpty(c.ParseError) || string.IsNullOrWhiteSpace(c.RequestedModel) ||
           string.IsNullOrWhiteSpace(c.ServedModel) || c.CallSequence>Interlocked.Read(ref _callSequence) ||
           c.CallSequence!=row.ProviderCallSequence || c.Turn!=row.Turn || c.EmpireIndex!=row.EmpireIndex ||
           c.Round!=row.Round || c.CallIndexWithinTurn!=row.Round || c.ActiveToolCount!=c.ActiveTools.Count ||
           c.ActiveTools.Count(x=>x=="air_command")!=1 || c.ExcludedTools.ContainsKey("air_command") ||
           slot<0 || slot>=hashes.Length || hashes.Distinct(StringComparer.Ordinal).Count()!=hashes.Length ||
           hashes.Any(x=>x is not {Length:64} || !x.All(char.IsAsciiHexDigitUpper)) ||
           hashes[slot]!=ProviderToolReceipt.Digests(new LlmStreamCallResult{ToolCalls=[call]})[0] ||
           c.TimestampUtc==default || c.TimestampUtc.Offset!=TimeSpan.Zero || c.TimestampUtc>DateTimeOffset.UtcNow ||
            !double.IsFinite(c.TotalElapsedMs) || c.TotalElapsedMs<=0 ||
           page.Meta is not {BridgeVersion:"0.6.20",IsAlive:true,IsReady:false,WorldSeed:null,
               EmpireIndex:>=0,EmpireGuid:>0 and <ulong.MaxValue,Turn:>0,SandboxFrame:>=0,
               WorldWidth:>0,WorldHeight:>0,SeatObservationSequence:>0} m ||
           m.EmpireIndex!=row.EmpireIndex || m.EmpireIndex>=m.NumberOfMajorEmpires || m.Turn!=row.Turn ||
           string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
           m.CapturedAtUtc==default || m.CapturedAtUtc.Offset!=TimeSpan.Zero || m.CapturedAtUtc>DateTimeOffset.UtcNow ||
           !PreflightRun(m) || !EmpireTurnToolSession.HasDecisionFrame(page) ||
           page.UnavailableSections is not {Count:0} || page.DiagnosticsWarnings is not {Count:0} ||
           page.Map is not {HexTilesIncluded:true,ExploredHexTiles:{} hexes,ExploredTerritories:not null} map ||
           map.TotalWorldTiles!=(long)m.WorldWidth*m.WorldHeight || map.ExploredTileCount!=hexes.Count ||
           hexes.Count>map.TotalWorldTiles)return false;
        // Only a subsequent player read can document this execution-time check.
        return c.DecisionView is {} prior && prior.Schema==1 && prior.Turn==m.Turn &&
            prior.Seat==m.EmpireIndex && prior.Frame>=0 && prior.Frame<=m.SandboxFrame &&
            prior.SeatObservation>0 && prior.SeatObservation<m.SeatObservationSequence &&
            prior.CapturedAtUtc!=default && prior.CapturedAtUtc.Offset==TimeSpan.Zero &&
            prior.CapturedAtUtc<c.TimestampUtc && c.TimestampUtc<=m.CapturedAtUtc &&
            (c.TimestampUtc-prior.CapturedAtUtc).TotalMilliseconds-0.005>=c.TotalElapsedMs;
    }

    private static bool PreflightRefusal(LlmToolCall call,ToolCallAuditLine row,EmpireCompleteHumanView input,
        ToolProcessOutcome result,string text,CheckedPreflight checkedRefusal)
    {
        const string code="OperationUnavailable";
        var m=input.Meta;
        if(call.Name!="air_command" || row.ToolName!=call.Name || row.ToolCallId!=call.Id ||
           row.ArgumentsJson!=call.ArgumentsJson || call.ArgumentsJson is not {Length:>0 and <=8192} ||
           row.Succeeded || row.ErrorCode!=code || row.VerifiedActions!=0 || row.PendingVerification ||
           row.IsEndTurnGate || row.ReceiptId!=null || row.OrderRows!=null || row.TimestampUtc!=default ||
           result.Succeeded || result.ErrorCode!=code || result.TargetKey!=row.TargetKey || result.TurnAlert!=null ||
           result.AuditedActions is not [(var cmd,var r)] || cmd.ActionId!=call.Id || !checkedRefusal.Matches(input,cmd,r) ||
           cmd.ActionType is not ("air_strike" or "missile_strike" or "nuclear_strike") ||
           row.Observation is not {ActionIds:[var id],Returned:null,ReturnedFrame:null} o || id!=call.Id ||
           o.GameId!=m.GameId || o.LoadId!=m.LoadId || o.EmpireIndex!=m.EmpireIndex || o.Turn!=m.Turn ||
           o.InputFrame!=m.SandboxFrame || row.Delivery is not {Schema:1} d ||
           d.InputFrame!=m.SandboxFrame || d.ReturnedFrame!=d.InputFrame ||
           d.InputObservation!=m.SeatObservationSequence || d.ReturnedObservation!=d.InputObservation ||
           d.InputCapturedAtUtc?.Offset!=TimeSpan.Zero || d.ReturnedCapturedAtUtc?.Offset!=TimeSpan.Zero ||
           d.InputCapturedAtUtc!=m.CapturedAtUtc || d.ReturnedCapturedAtUtc!=d.InputCapturedAtUtc ||
           !d.HasFullBody(text) || d.BodyChars!=text.TrimEnd().Length || text!=result.Feedback ||
           !TurnToolCatalog.TryParseArguments(call.Name,call.ArgumentsJson,out var args) ||
           ToolSessionContext.BuildTargetScopeKey(TurnToolCatalog.AllSpecs[call.Name],args)!=row.TargetKey)return false;
        var (error,mapped)=SimulationOrderToolHandler.TranslateToBridgeCommand(call.Id,call.Name,args,input);
        if(error!=null || mapped==null ||
           CommandPreFlightSanitizer.SanitizeBatch(input,[mapped]).SanitizedCommands is not [var actual] ||
           actual.ActionType!=cmd.ActionType || actual.ActionId!=cmd.ActionId ||
           !actual.Parameters.SequenceEqual(cmd.Parameters) ||
           SimulationOrderToolHandler.ValidateAgainstLiveState(actual,input) is not {} reason ||
           !reason.StartsWith("ERROR [OperationUnavailable]: ",StringComparison.Ordinal))return false;
        var expected=new GameActionResultDto{ActionId=call.Id,ActionType=cmd.ActionType,
            OrderType="PreFlightValidation",OrderResponse=code,Message=reason};
        if(JsonSerializer.Serialize(expected)!=JsonSerializer.Serialize(r))return false;
        if(result.ReadAlert is not {} prefix)return text==checkedRefusal.Body;
        return prefix.Chars>2 && prefix.Chars==text.Length-checkedRefusal.Body.Length &&
            text.EndsWith(checkedRefusal.Body,StringComparison.Ordinal) &&
            text[..prefix.Chars].EndsWith("\n\n",StringComparison.Ordinal) && ReadAlertBoundary.From(text[..prefix.Chars])==prefix;
    }

    private void PublishPreflightInput(string relative,byte[] data,ActionPageStorage storage)
    {
        string root=Path.GetFullPath(RunDirectory);
        for(DirectoryInfo? node=new(root);node!=null;node=node.Parent)RequirePageFolder(node.FullName);
        string parent=Path.Combine(root,"preflight");
        string folder=Path.Combine(parent,"action_views");
        Directory.CreateDirectory(parent);
        RequirePageFolder(parent);
        Directory.CreateDirectory(folder);
        RequirePageFolder(folder);
        string path=Path.Combine(root,relative);
        if(ViewFileBytes(path)!=null)throw new IOException("Preflight observation already present.");
        RejectSiblingPage(path,true);
        RequirePageFolder(parent);
        RequirePageFolder(folder);
        WriteUtf8BytesAtomic(path,data,overwrite:false);
        RequirePageFolder(parent);
        CheckStoredBytes(path,storage);
    }
}
