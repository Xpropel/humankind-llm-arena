namespace HumankindArena.Orchestrator;

public sealed partial class MatchTelemetryRecorder
{
    private const string ToolLedgerWarning =
        "A tool ledger write or close failed. The last row may be partial or already present. " +
        "Reconcile the tool and action ledgers before running again. Never replay game orders.";
    private bool _toolLedgerUncertain;

    /// <summary>Caller must hold <see cref="_fileLock"/>.</summary>
    private void RecordToolCallLocked(ToolCallAuditLine line)
    {
        if (_toolLedgerUncertain) throw new InvalidOperationException(ToolLedgerWarning);
        if (line.TimestampUtc == default)
            line.TimestampUtc = DateTimeOffset.UtcNow;

        try
        {
            AppendJsonLineLocked(_toolCallsPath, line, () => _toolLedgerUncertain = true);
        }
        catch (Exception error) when (_toolLedgerUncertain)
        {
            throw new IOException(ToolLedgerWarning, error);
        }
        _toolLedgerUncertain = false;
        _manifest.TotalToolCalls++;
        if (line.IsEndTurnGate && !line.Succeeded)
            _manifest.TotalGateRejections++;
    }
}
