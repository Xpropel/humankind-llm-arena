namespace HumankindArena.CliHost;

internal static class NotebookStorageNotice
{
    // Same-batch end_turn has no following tool acknowledgement. Preserve the notice
    // as metadata on the private notebook, without storing a second copy of the note.
    public static string For(EmpireStrategicNotebookDto nb)
    {
        var affected=new List<string>();
        int t=nb.LastUpdatedTurn;
        if(t<=0)return "";
        if(nb.ShortenedPinTurn==t)affected.Add($"pinMilestone ({EmpireStrategicMemoryStore.MaxPinEntryChars} UTF-16 units)");
        if(nb.ShortenedChronicleTurn==t)affected.Add($"chronicle ({EmpireStrategicMemoryStore.HardChronicleEntryCharCeiling} UTF-16 units)");
        return affected.Count==0?"":$"- [Storage notice T{t}] Shortened on write: {string.Join(", ",affected)}. " +
            "Only the stored portion is available in the notebook. Keep essential information first.";
    }
}
