using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    private static string RenderBoundNotes(EmpireCompleteHumanView view, string? runDirectory)
    {
        var m=view.Meta;
        var key=(m.GameId,m.LoadId,m.EmpireIndex,m.Turn,m.SandboxFrame,m.SeatObservationSequence,m.CapturedAtUtc,m.IsAlive,m.WorldSeed);
        var notebook = EmpireStrategicMemoryStore.ReadForPanel(runDirectory, view);
        string panel=StrategicNotebookPromptRenderer.RenderFullForPanel(notebook);
        if(!ReferenceEquals(m,view.Meta) || key!=(m.GameId,m.LoadId,m.EmpireIndex,m.Turn,m.SandboxFrame,
               m.SeatObservationSequence,m.CapturedAtUtc,m.IsAlive,m.WorldSeed) || notebook.EmpireIndex!=key.EmpireIndex ||
           notebook.GameId!=(key.GameId??"") || notebook.LoadId!=(key.LoadId??""))
            throw new InvalidDataException("The notebook reader changed during this inspection.");
        if(string.IsNullOrWhiteSpace(runDirectory) || !key.IsAlive || key.WorldSeed.HasValue ||
           key.SeatObservationSequence is not >0 || key.CapturedAtUtc==default || key.CapturedAtUtc.Offset!=TimeSpan.Zero ||
           view.UnavailableSections is not {Count:0} || notebook.FinalBatch is not {Count:>0} ||
           notebook.FinalBatch.Any(row=>row.Frame>=key.SandboxFrame) ||
           panel.Contains("[Final batch ",StringComparison.OrdinalIgnoreCase))return panel;
        // Freshly loaded, same-run T+1 history only. This is not a current order result.
        FinalBatchScope.Check(notebook,runDirectory,m,forDisplay:true);
        string history=FinalToolObservation.Format(notebook);
        int split=panel.IndexOf('\n');
        return history.Length>0 && split>0 && (long)split+1+history.Length+Environment.NewLine.Length<=32000
            ?panel.Insert(split+1,history+Environment.NewLine):panel;
    }
}
