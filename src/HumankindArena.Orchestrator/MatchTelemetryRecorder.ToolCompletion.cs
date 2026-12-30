using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public sealed partial class MatchTelemetryRecorder
{
    private const string ToolCommitWarning =
        "An action row was written before tool recording failed. Reconcile the action, tool and manifest files. " +
        "Do not resubmit game orders or repeat this tool commit.";
    private bool _incompleteToolCommit;

    // A completed mutation must not depend on another tool, panel refresh,
    // end-turn check or LLM call completing. A provider can reuse a call id
    // across rounds. Use a distinct join key per completed tool.
    internal void CommitTool(ToolCallAuditLine line,
        IReadOnlyList<(GameActionCommandDto Cmd, GameActionResultDto Res)> actions,
        int phase, string kind)
    {
        lock (_fileLock)
        {
            RequireActionLedgerLocked();
            if (_incompleteToolCommit) throw new InvalidOperationException(ToolCommitWarning);
            long priorActions = _manifest.TotalCommandsExecuted;
            try
            {
                line.OrderRows = actions.Count;
                if (actions.Count > 0)
                {
                    line.ReceiptId = Guid.NewGuid().ToString("N");
                    var request = new GameActionBatchRequest { ExpectedTurn = line.Turn };
                    var response = new GameActionBatchResponse
                    {
                        EmpireIndex = line.EmpireIndex, Turn = line.Turn,
                        TotalCommands = actions.Count, SucceededCount = actions.Count(a=>a.Res.Succeeded),
                        FailedCount = actions.Count(a=>!a.Res.Succeeded),
                        Results = actions.Select(a=>a.Res).ToList()
                    };
                    foreach (var action in actions) request.Commands.Add(action.Cmd);
                    RecordActionExecutionLocked(line.Turn, (phase - 1) * 20 + line.Round, line.EmpireIndex, request,
                        response, line.Round, phase, kind, line.ToolCallId, line.ReceiptId);
                }
                RecordToolCallLocked(line);
                FlushManifestLocked();
            }
            catch (Exception error) when (!_actionLedgerUncertain && _manifest.TotalCommandsExecuted != priorActions)
            {
                _incompleteToolCommit = true;
                throw new IOException(ToolCommitWarning, error);
            }
        }
    }

    // Rename from the same directory. A reader should see the previous
    // complete checkpoint or the next one, never truncated JSON.
    private static void WriteUtf8Atomic(string path, string content)
    {
        string temp = Path.Combine(Path.GetDirectoryName(path)!, "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            File.WriteAllText(temp, content, Utf8NoBom);
            ManifestFile.Publish(temp,path,OperatingSystem.IsWindows(),
                () => File.Move(temp, path, true),Thread.Sleep);
        }
        catch
        {
            // Cleanup must not obscure the original failure or touch a
            // newly created file at the old name after a successful rename.
            try { File.Delete(temp); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"[MatchTelemetryRecorder] Temp cleanup failed for '{temp}': {e.GetType().Name}: {e.Message}");
            }
            throw;
        }
    }
}
