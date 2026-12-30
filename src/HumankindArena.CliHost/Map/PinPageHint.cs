namespace HumankindArena.CliHost;

public static partial class LiveMapDatabase
{
    private static string PinPageHint(string cat, ulong? refArmyId)
    {
        // A mixed list has several independent groups. Never ignore a
        // requested row window or return broader results on this call.
        string hint=refArmyId.HasValue
            ? $"For type={cat}, keep the same type and a valid armyId, omit limit and offset, and start at page=1."
            : $"For type={cat}, omit limit and offset. Retry map_pins(type=\"{cat}\", page=1).";
        return "ERROR: limit and offset require type=frontiers or type=curiosities. "+hint+
            " For more text follow the page header. No pins returned.";
    }
}
