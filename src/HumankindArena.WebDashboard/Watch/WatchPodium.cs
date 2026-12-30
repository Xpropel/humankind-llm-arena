using System.Text.Json;
using System.Text.Json.Serialization;

namespace HumankindArena.WebDashboard;

internal sealed record WatchRank(int Seat,decimal Fame);

// Operator view only. The order on the original scoreboard is authoritative,
// including ties. A host stop, partial archive or running fame is insufficient.
internal sealed record WatchPodium(int Turn,WatchRank[] Standings)
{
    internal const string TruncatedTieDivergesBadge = "truncated-tie-order-differs-from-decimal";
    internal const string NativeOrderMismatchBadge = "native-order-differs-from-truncated-tie-rule";

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TieBreakAuditBadge { get; init; } = ComputeTieBreakAuditBadge(Standings);

    // Local mirror of ScoreboardScope.CompareFinalFame / FameScoreEmpireSorter (RVA=0x500AC)
    // because WebDashboard carries no PlayerScope project reference. Audit-only: never re-sorts.
    private static int CompareNativeTruncated(WatchRank left, WatchRank right)
    {
        int diff = decimal.Truncate(right.Fame).CompareTo(decimal.Truncate(left.Fame));
        return diff == 0 ? right.Seat.CompareTo(left.Seat) : diff;
    }

    internal static bool MatchesNativeTieBreakRule(IReadOnlyList<WatchRank>? standings)
    {
        if (standings == null || standings.Count < 2) return true;
        for (int i = 1; i < standings.Count; i++)
            if (CompareNativeTruncated(standings[i - 1], standings[i]) > 0) return false;
        return true;
    }

    internal static bool DiffersFromDecimalOrder(IReadOnlyList<WatchRank>? standings)
    {
        if (standings == null || standings.Count < 2) return false;
        for (int i = 1; i < standings.Count; i++)
            if (standings[i - 1].Fame < standings[i].Fame) return true;
        return false;
    }

    internal static string? ComputeTieBreakAuditBadge(IReadOnlyList<WatchRank>? standings)
    {
        if (standings == null || standings.Count < 2) return null;
        if (!MatchesNativeTieBreakRule(standings)) return NativeOrderMismatchBadge;
        if (DiffersFromDecimalOrder(standings)) return TruncatedTieDivergesBadge;
        return null;
    }

    internal static WatchPodium? FromOverview(JsonElement source,int count)
    {
        var board=source.Get("FinalScoreboard");
        if (count<2 || source.Int("Turn") is not >=0 || source.Int("NumberOfMajorEmpires")!=count ||
            source.Text("EndGameStatus")!="EndGame" || board.Text("EndGameStatus")!="EndGame" ||
            board.Count("RankedEmpireIndexes")!=count || board.Count("FinalFamePerEmpireIndex")!=count)return null;
        var fame=board.Get("FinalFamePerEmpireIndex");
        var rows=new List<WatchRank>();
        var seen=new HashSet<int>();
        foreach (var index in board.Rows("RankedEmpireIndexes"))
        {
            if (index.ValueKind!=JsonValueKind.Number || !index.TryGetInt32(out int id) ||
                id<0 || id>=count || !seen.Add(id) || fame[id].ValueKind!=JsonValueKind.Number ||
                !fame[id].TryGetDecimal(out var n))return null;
            rows.Add(new(id,n));
        }
        return new(source.Int("Turn")!.Value,rows.ToArray());
    }

    internal bool Matches(JsonElement result,int frame)
    {
        if (result.Int("Turn")!=Turn || result.Int("SandboxFrame")!=frame ||
            result.Int("FirstPlaceEmpireIndex")!=Standings[0].Seat ||
            result.Count("Standings")!=Standings.Length)return false;
        int i=0;
        foreach (var row in result.Rows("Standings"))
        {
            if (row.Int("Rank")!=i+1 || row.Int("EmpireIndex")!=Standings[i].Seat ||
                row.Get("FinalFame") is not {ValueKind:JsonValueKind.Number} x ||
                !x.TryGetDecimal(out var score) || score!=Standings[i].Fame)return false;
            i++;
        }
        return true;
    }
}

internal sealed partial class WatchLibrary
{
    private static WatchPodium? EndOfRun(WatchArchive a,WatchLocation entry,WatchFrame frame)
    {
        if (frame.Scope!="god" || a.Match.State!="Completed" || frame.Turn!=a.Match.Last ||
            entry.Point.Frame.HasValue || a.LastLoad=="" || entry.Load!=a.LastLoad)return null;
        try
        {
            using var manifest=Small(Path.Combine(a.Root,"match_manifest.json"));
            var m=manifest.RootElement;
            if (m.Flag("ConfirmedGameEnd")!=true || m.Text("Status")!="Completed" ||
                m.Text("GameId")!=a.Game || m.Text("LastLoadId")!=a.LastLoad ||
                m.Int("NumberOfMajorEmpires")!=a.Match.Count || m.Int("LastRecordedTurn")!=frame.Turn ||
                m.Text("RunId")!=Path.GetFileName(a.Root))return null;
            using var original=Small(Path.Combine(a.Root,"native_scoreboard.json"));
            using var result=Small(Path.Combine(a.Root,"game_result.json"));
            var source=original.RootElement;
            var podium=WatchPodium.FromOverview(source,a.Match.Count);
            if (podium==null || source.Int("Schema")!=1 || source.Text("Mode")!="NativeScoreboard" ||
                source.Text("RunId")!=m.Text("RunId") || source.Int("SandboxFrame")is not int at ||
                at<frame.Frame || podium.Turn<frame.Turn || podium.Turn>frame.Turn+1)return null;
            foreach (var r in new[]{result.RootElement,m.Get("GameResult")})
                if (r.Text("GameId")!=a.Game || r.Text("LoadId")!=a.LastLoad || !podium.Matches(r,at) ||
                    r.Text("TriggeredConditionType")!=source.Get("FinalScoreboard").Text("TriggeredConditionType") ||
                    r.Text("DefinitionName")!=source.Get("FinalScoreboard").Text("DefinitionName"))return null;
            return source.Text("GameId")==a.Game && source.Text("LoadId")==a.LastLoad ? podium:null;
        }
        catch(Exception e)when(e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        {
            Interlocked.Increment(ref listScanErrorCount);
            Volatile.Write(ref lastListScanError, $"podium:{e.GetType().Name}");
            return null;
        }
    }
}
