using System.Globalization;
using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public sealed partial class BridgeApiClient
{
    public const string ReceiptLedgerEnvVar = "HK_ARENA_RECEIPT_LEDGER_DIR";

    private AtomicOrderReceiptLedger? _receiptLedger;

    /// <summary>
    /// Optional atomic receipt ledger capturing every live order result, end_turn receipt,
    /// and route/placement/strike preview outcome (including rejected previews) without
    /// touching MatchTelemetryRecorder's run-root action_audit.jsonl.
    /// </summary>
    public AtomicOrderReceiptLedger? ReceiptLedger
    {
        get
        {
            if (_receiptLedger != null)
                return _receiptLedger;
            string? envDir = Environment.GetEnvironmentVariable(ReceiptLedgerEnvVar);
            if (string.IsNullOrWhiteSpace(envDir))
                return null;
            lock (this)
            {
                if (_receiptLedger == null && !string.IsNullOrWhiteSpace(envDir))
                    _receiptLedger = new AtomicOrderReceiptLedger(envDir.Trim());
            }
            return _receiptLedger;
        }
        set
        {
            lock (this)
            {
                _receiptLedger = value;
            }
        }
    }

    public AtomicOrderReceiptLedger AttachReceiptLedger(string directory)
    {
        if (string.IsNullOrWhiteSpace(directory))
            throw new ArgumentException("Receipt ledger directory must be non-empty.", nameof(directory));
        var ledger = new AtomicOrderReceiptLedger(directory.Trim());
        ReceiptLedger = ledger;
        return ledger;
    }

    private void RecordActionBatchReceipts(int empireIndex, GameActionBatchRequest req, GameActionBatchResponse response)
    {
        var ledger = ReceiptLedger;
        if (ledger == null || response?.Results == null)
            return;

        string gameId = _gameId ?? string.Empty;
        string loadId = _loadId ?? string.Empty;
        int turn = response.Turn > 0 ? response.Turn : (req.ExpectedTurn ?? _playerTurn);

        for (int i = 0; i < response.Results.Count; i++)
        {
            var res = response.Results[i];
            if (res == null)
                continue;
            var cmd = req.Commands != null && i < req.Commands.Count ? req.Commands[i] : null;
            string toolOrCommand = !string.IsNullOrWhiteSpace(res.ActionType)
                ? res.ActionType
                : (cmd?.ActionType ?? "unknown_action");
            string summary = cmd == null
                ? $"actionId={res.ActionId}"
                : $"actionId={res.ActionId};params={SummarizeParams(cmd.Parameters)}";

            try
            {
                ledger.AppendOrderReceipt(
                    gameId: gameId,
                    loadId: loadId,
                    turn: turn,
                    beforeSandboxFrame: null,
                    afterSandboxFrame: null,
                    seat: response.EmpireIndex >= 0 ? response.EmpireIndex : empireIndex,
                    toolOrCommand: toolOrCommand,
                    inputSummary: summary,
                    result: res);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[ReceiptLedger] Failed to persist action receipt: {ex.GetType().Name}: {ex.Message}");
            }
        }
    }

    private void RecordRoutePreviewReceipt(int empireIndex, RoutePreviewRequestDto req, RoutePreviewResponseDto? reply, string? failureNote = null)
    {
        var ledger = ReceiptLedger;
        if (ledger == null || req == null)
            return;

        string summary = $"army={req.ArmyGuid};origin={req.ExpectedOriginTileIndex};target={req.TargetTileIndex};maxTurns={req.Options?.MaxTurns}";
        string gameId = _gameId ?? string.Empty;
        string loadId = !string.IsNullOrWhiteSpace(req.LoadId) ? req.LoadId : (_loadId ?? string.Empty);
        int turn = reply?.Turn ?? req.ExpectedTurn ?? _playerTurn;

        try
        {
            if (reply != null && reply.Succeeded)
            {
                ledger.AppendOrderReceipt(new OrderReceiptRecord
                {
                    GameId = gameId,
                    LoadId = loadId,
                    Turn = turn,
                    Seat = empireIndex,
                    ToolOrCommand = "route_preview",
                    InputSummary = summary,
                    NativeOrderType = "RequestPathfind",
                    OrderResponse = !string.IsNullOrWhiteSpace(reply.PathResultStatus) ? reply.PathResultStatus : "Success",
                    PostOrderResponse = reply.AStarResultStatus ?? string.Empty,
                    OutcomeKind = ReceiptOutcomeKinds.NotGameOrder,
                    VerificationMessage = $"steps={reply.TotalSteps};turns={reply.TurnsRequired};status={reply.RequestStatus};msg={reply.Message}"
                });
            }
            else
            {
                string msg = failureNote ?? reply?.Message ?? "Route preview returned null or failed.";
                string status = reply?.RequestStatus ?? reply?.PathResultStatus ?? ReceiptOutcomeKinds.PreviewRejected;
                ledger.AppendPreviewReceipt(
                    gameId: gameId,
                    loadId: loadId,
                    turn: turn,
                    beforeSandboxFrame: null,
                    afterSandboxFrame: null,
                    seat: empireIndex,
                    toolOrCommand: "route_preview",
                    inputSummary: summary,
                    verificationMessage: msg,
                    orderResponse: string.IsNullOrWhiteSpace(status) ? ReceiptOutcomeKinds.PreviewRejected : status);
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[ReceiptLedger] Failed to persist route preview receipt: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private void RecordPlacementPreviewReceipt(int empireIndex, DistrictPlacementPreviewRequestDto req, DistrictPlacementPreviewResponseDto? reply, string? failureNote = null)
    {
        var ledger = ReceiptLedger;
        if (ledger == null || req == null)
            return;

        string summary = $"city={req.SettlementGuid};def={req.DistrictDefinitionName};cell=({req.BreakdownColumn},{req.BreakdownRow})";
        string gameId = !string.IsNullOrWhiteSpace(req.Scope?.Game) ? req.Scope.Game : (_gameId ?? string.Empty);
        string loadId = !string.IsNullOrWhiteSpace(req.Scope?.Load) ? req.Scope.Load : (_loadId ?? string.Empty);
        int turn = req.Scope?.Turn ?? _playerTurn;

        try
        {
            if (reply != null && reply.Succeeded)
            {
                ledger.AppendOrderReceipt(new OrderReceiptRecord
                {
                    GameId = gameId,
                    LoadId = loadId,
                    Turn = turn,
                    AfterSandboxFrame = reply.ResultFrame >= 0 ? reply.ResultFrame : null,
                    Seat = empireIndex,
                    ToolOrCommand = "placement_preview",
                    InputSummary = summary,
                    NativeOrderType = "RequestDistrictPlacementEvaluation",
                    OrderResponse = reply.RequestStatus ?? "Success",
                    OutcomeKind = ReceiptOutcomeKinds.NotGameOrder,
                    VerificationMessage = $"validTiles={(reply.ValidTiles != null ? $"{reply.ValidTiles.Count}" : "unknown")};msg={reply.Message}"
                });
            }
            else
            {
                ledger.AppendPreviewReceipt(
                    gameId: gameId,
                    loadId: loadId,
                    turn: turn,
                    beforeSandboxFrame: null,
                    afterSandboxFrame: reply != null && reply.ResultFrame >= 0 ? reply.ResultFrame : null,
                    seat: empireIndex,
                    toolOrCommand: "placement_preview",
                    inputSummary: summary,
                    verificationMessage: failureNote ?? reply?.Message ?? reply?.ObservationIssue ?? "Placement preview rejected.",
                    orderResponse: reply?.RequestStatus ?? ReceiptOutcomeKinds.PreviewRejected);
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[ReceiptLedger] Failed to persist placement preview receipt: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private void RecordStrikePreviewReceipt(StrikeSelection req, StrikeAnswer? reply, string? failureNote = null)
    {
        var ledger = ReceiptLedger;
        if (ledger == null || req == null)
            return;

        string summary = $"op={req.Operation};parent={req.Parent};from={req.From};tile={req.Tile}";
        try
        {
            if (reply?.Preview != null && reply.Preview.Available && reply.Preview.IsValid)
            {
                ledger.AppendOrderReceipt(new OrderReceiptRecord
                {
                    GameId = req.GameId ?? (_gameId ?? string.Empty),
                    LoadId = req.LoadId ?? (_loadId ?? string.Empty),
                    Turn = req.Turn >= 0 ? req.Turn : _playerTurn,
                    AfterSandboxFrame = reply.SandboxFrame >= 0 ? reply.SandboxFrame : null,
                    Seat = req.Viewer,
                    ToolOrCommand = "strike_preview",
                    InputSummary = summary,
                    NativeOrderType = "StrikePreview",
                    OrderResponse = "Available",
                    OutcomeKind = ReceiptOutcomeKinds.NotGameOrder,
                    VerificationMessage = $"available=true;op={req.Operation}"
                });
            }
            else
            {
                ledger.AppendPreviewReceipt(
                    gameId: req.GameId ?? (_gameId ?? string.Empty),
                    loadId: req.LoadId ?? (_loadId ?? string.Empty),
                    turn: req.Turn >= 0 ? req.Turn : _playerTurn,
                    beforeSandboxFrame: null,
                    afterSandboxFrame: reply != null && reply.SandboxFrame >= 0 ? reply.SandboxFrame : null,
                    seat: req.Viewer,
                    toolOrCommand: "strike_preview",
                    inputSummary: summary,
                    verificationMessage: failureNote ?? (!string.IsNullOrWhiteSpace(reply?.Preview?.FailureFlags) ? reply.Preview.FailureFlags : "Strike preview unavailable."),
                    orderResponse: ReceiptOutcomeKinds.PreviewRejected);
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[ReceiptLedger] Failed to persist strike preview receipt: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static string SummarizeParams(Dictionary<string, string>? parameters)
    {
        if (parameters == null || parameters.Count == 0)
            return string.Empty;
        return AtomicOrderReceiptLedger.SanitizeAuditText(
            JsonSerializer.Serialize(parameters),
            maxChars: 360);
    }
}
