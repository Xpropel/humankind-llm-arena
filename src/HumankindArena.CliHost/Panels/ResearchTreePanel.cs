using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    private const string ResearchHint =
        "Use view_panel(tab=\"research\", targetId=\"tree\") for the full era-by-era tree (live /tech-tree or offline summary), \"era:3\" (or \"Era3\") for any era in this tree, \"completed\" for all completed technologies, a Technology_* ID for its prerequisites and successors, \"unlock:<name or ID>\" to find sources, or \"unlock_fail:<Def>[:<cityId>]\" (live bridge) for unlock failure flags. Append :p2 to page an era or search.";

    private const string OfflineResearchTreeFooter =
        "Source: [offline view.Research summary] (cached snapshot only; full per-node prereqs/unlocks require live /tech-tree or a matching-scope [offline sidecar: tech-tree.json]). Other filters: \"era:3\" (or \"Era3\"), \"completed\", a Technology_* ID, \"unlock:<name or ID>\", or \"unlock_fail:<Def>[:<cityId>]\" (live bridge). Append :p2 to page an era or search.";

    public const string TechTreeSidecarFileName = "tech-tree.json";
    public const string LiveRulesSidecarFileName = "live-rules.json";

    public static bool IsResearchTreeSelector(string? targetId) =>
        string.Equals(targetId?.Trim(), "tree", StringComparison.OrdinalIgnoreCase);

    private static int _offlineSidecarLoadErrorCount;
    private static string? _lastOfflineSidecarLoadError;

    public static int OfflineSidecarLoadErrorCount => Volatile.Read(ref _offlineSidecarLoadErrorCount);
    public static string? LastOfflineSidecarLoadError => Volatile.Read(ref _lastOfflineSidecarLoadError);

    /// <summary>
    /// Safely loads an optional JSON sidecar file strictly confined to <paramref name="directory"/>.
    /// Rejects path traversal, directory separators, and reparse points; fails closed on I/O or JSON errors.
    /// </summary>
    public static bool TryLoadOfflineSidecar<T>(
        string? directory,
        string fileName,
        out T? value,
        out string? sourceFileName) where T : class
    {
        value = null;
        sourceFileName = null;
        if (string.IsNullOrWhiteSpace(directory) || string.IsNullOrWhiteSpace(fileName))
            return false;
        if (fileName.IndexOfAny(new[] { '/', '\\' }) >= 0 ||
            fileName.Contains("..", StringComparison.Ordinal) ||
            !string.Equals(fileName, Path.GetFileName(fileName), StringComparison.Ordinal))
        {
            return false;
        }
        try
        {
            string fullDir = Path.GetFullPath(directory);
            var dirInfo = new DirectoryInfo(fullDir);
            if (HasReparsePointInPath(dirInfo))
                return false;
            string normalizedDir = fullDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string candidate = Path.GetFullPath(Path.Combine(normalizedDir, fileName));
            string? candidateDir = Path.GetDirectoryName(candidate);
            var comp = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            if (!string.Equals(candidateDir, normalizedDir, comp))
                return false;
            var fileInfo = new FileInfo(candidate);
            if (!fileInfo.Exists || (fileInfo.Attributes & FileAttributes.ReparsePoint) != 0)
                return false;
            if (fileInfo.Directory == null || HasReparsePointInPath(fileInfo.Directory))
                return false;
            string json = File.ReadAllText(candidate, Encoding.UTF8);
            var parsed = JsonSerializer.Deserialize<T>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            if (parsed == null)
                return false;
            value = parsed;
            sourceFileName = fileInfo.Name;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            Interlocked.Increment(ref _offlineSidecarLoadErrorCount);
            Volatile.Write(ref _lastOfflineSidecarLoadError, $"{fileName}:{ex.GetType().Name}");
            return false;
        }
    }

    private static bool HasReparsePointInPath(DirectoryInfo startDir)
    {
        DirectoryInfo? cursor = startDir;
        while (cursor != null)
        {
            if (!cursor.Exists)
                return true;
            if ((cursor.Attributes & FileAttributes.ReparsePoint) != 0)
                return true;
            cursor = cursor.Parent;
        }
        return false;
    }

    public static bool IsAllTechnologiesInScope(EmpireCompleteHumanView view, AllTechnologiesSnapshotDto? tree)
    {
        if (tree == null || view?.Meta == null) return false;
        if (tree.EmpireIndex != view.Meta.EmpireIndex || tree.Turn != view.Meta.Turn) return false;
        if (tree.SandboxFrame < 0 || tree.SandboxFrame < view.Meta.SandboxFrame) return false;
        string viewGameId = view.Meta.GameId ?? string.Empty;
        string treeGameId = tree.GameId ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(viewGameId) && !string.Equals(viewGameId, treeGameId, StringComparison.Ordinal))
            return false;
        if (string.IsNullOrWhiteSpace(viewGameId) && !string.IsNullOrWhiteSpace(treeGameId))
            return false;
        string viewLoadId = view.Meta.LoadId ?? string.Empty;
        string treeLoadId = tree.LoadId ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(viewLoadId) && !string.Equals(viewLoadId, treeLoadId, StringComparison.Ordinal))
            return false;
        if (string.IsNullOrWhiteSpace(viewLoadId) && !string.IsNullOrWhiteSpace(treeLoadId))
            return false;
        return true;
    }

    public static string RenderResearchTreeOffline(EmpireCompleteHumanView view, string? sidecarDirectory)
    {
        bool loaded = TryLoadOfflineSidecar<AllTechnologiesSnapshotDto>(
            sidecarDirectory, TechTreeSidecarFileName, out var sidecar, out var sourceName);
        if (loaded && sidecar != null && IsAllTechnologiesInScope(view, sidecar) &&
            !string.IsNullOrWhiteSpace(sidecar.GameId) && !string.IsNullOrWhiteSpace(sidecar.LoadId))
            return FormatTechTreePanel(view, sidecar, sourceName);
        string fallback = FormatOfflineTechTreeFallback(view);
        return loaded
            ? fallback + "\n- Note: ignored out-of-scope or stale `" + TechTreeSidecarFileName + "` sidecar."
            : fallback;
    }

    public static string FormatTechTreePanel(
        EmpireCompleteHumanView view,
        AllTechnologiesSnapshotDto? tree,
        string? sidecarSourceName = null)
    {
        if (tree != null && !string.IsNullOrWhiteSpace(sidecarSourceName) &&
            (string.IsNullOrWhiteSpace(tree.GameId) || string.IsNullOrWhiteSpace(tree.LoadId)))
            return FormatOfflineTechTreeFallback(view) + "\n- Note: ignored unpinned `" + sidecarSourceName + "` sidecar.";
        if (tree == null || !IsAllTechnologiesInScope(view, tree))
            return FormatOfflineTechTreeFallback(view);

        var nodes = (tree.Technologies ?? new List<TechnologyTreeNodeDto>())
            .Where(n => n != null && !string.IsNullOrWhiteSpace(n.DefinitionName))
            .OrderBy(n => n.EraIndex)
            .ThenBy(n => n.DefinitionName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        int completed = nodes.Count(n => IsTechStateCompleted(n.State));
        int available = nodes.Count(n => string.Equals(n.State, "Available", StringComparison.OrdinalIgnoreCase));
        int queued = nodes.Count(n => n.IndexInQueue >= 0);
        int locked = nodes.Count(n => !IsTechStateCompleted(n.State) && !string.Equals(n.State, "Available", StringComparison.OrdinalIgnoreCase));

        string sourceTag = !string.IsNullOrWhiteSpace(sidecarSourceName)
            ? $"[offline sidecar: {sidecarSourceName}]"
            : "[live /tech-tree]";

        var sb = new StringBuilder(4096);
        sb.AppendLine($"## Research tree (full snapshot) | T{view.Meta.Turn} | E{view.Meta.EmpireIndex} {sourceTag}");
        if (!string.IsNullOrWhiteSpace(sidecarSourceName))
            sb.AppendLine($"PinnedSidecar: GameId={tree.GameId} | LoadId={tree.LoadId} | Turn={tree.Turn.ToString(CultureInfo.InvariantCulture)} | Frame={tree.SandboxFrame.ToString(CultureInfo.InvariantCulture)}");
        sb.AppendLine(string.IsNullOrWhiteSpace(sidecarSourceName)
            ? $"Frame={tree.SandboxFrame.ToString(CultureInfo.InvariantCulture)} | Total={nodes.Count} | Completed={completed} | Available={available} | Queued={queued} | Locked={locked}"
            : $"Total={nodes.Count} | Completed={completed} | Available={available} | Queued={queued} | Locked={locked}");
        if (queued > 0 || available > 0)
        {
            int queuedAndAvail = nodes.Count(n => n.IndexInQueue >= 0 && string.Equals(n.State, "Available", StringComparison.OrdinalIgnoreCase));
            int availNotQueued = available - queuedAndAvail;
            int queuedNotAvail = queued - queuedAndAvail;
            string extraQueued = queuedNotAvail > 0
                ? $", {queuedNotAvail.ToString(CultureInfo.InvariantCulture)} non-Available/chained"
                : string.Empty;
            sb.AppendLine($"- Counts note: Available={available} ({availNotQueued} unqueued + {queuedAndAvail} also queued) vs Queued={queued} (entries carrying [Q#i]{extraQueued}; Queued overlaps Available/Locked and is not added to Total={nodes.Count}).");
        }
        if (completed > 0)
            sb.AppendLine("- Completed techs retain raw native terminal counters. Ratios are displayed as percentages. Treat State=Completed as done.");

        if (tree.Eras is { Count: > 0 })
        {
            var eraLabels = tree.Eras
                .Where(e => e != null && (!string.IsNullOrWhiteSpace(e.EraDefinitionName) || !string.IsNullOrWhiteSpace(e.State)))
                .Select(e => $"{(string.IsNullOrWhiteSpace(e.EraDefinitionName) ? "unknown" : e.EraDefinitionName)}: {(string.IsNullOrWhiteSpace(e.State) ? "unknown" : e.State)}");
            sb.AppendLine("- Eras: " + string.Join(" | ", eraLabels));
        }

        if (nodes.Count == 0)
        {
            sb.AppendLine("- No technology nodes returned in this snapshot.");
            return sb.ToString().TrimEnd();
        }

        foreach (var group in nodes.GroupBy(n => n.EraIndex).OrderBy(g => g.Key))
        {
            int gComp = group.Count(n => IsTechStateCompleted(n.State));
            int gAvail = group.Count(n => string.Equals(n.State, "Available", StringComparison.OrdinalIgnoreCase));
            int gQueue = group.Count(n => n.IndexInQueue >= 0);
            int gLock = group.Count() - gComp - gAvail;
            sb.AppendLine($"### Era {group.Key} (Completed={gComp}, Available={gAvail}, Queued={gQueue}, Locked={gLock})");
            foreach (var n in group)
            {
                string state = string.IsNullOrWhiteSpace(n.State) ? "unknown" : n.State;
                string queueTag = n.IndexInQueue >= 0 ? $" [Q#{n.IndexInQueue}]" : string.Empty;
                string cost = n.ResearchCostExact.HasValue ? n.ResearchCostExact.Value.ToString("0.####", CultureInfo.InvariantCulture) : "unknown";
                string pct = FormatResearchRatio(n.ResearchInvestedInPercentExact);
                string gain = FormatResearchRatio(n.ResearchGainInPercentExact);
                string rem = n.RemainingTurns.HasValue && n.RemainingTurns.Value >= 0 && n.RemainingTurns.Value < int.MaxValue
                    ? n.RemainingTurns.Value.ToString(CultureInfo.InvariantCulture) + "t"
                    : "unknown";
                string prereq = n.PrerequisiteTechnologyNames is { Count: > 0 }
                    ? $" | Prereq: {string.Join(" OR ", n.PrerequisiteTechnologyNames.Where(p => !string.IsNullOrWhiteSpace(p)))}"
                    : string.Empty;
                string unlocks = n.UnlockNames is { Count: > 0 }
                    ? $" | Unlocks: {string.Join(", ", n.UnlockNames.Where(u => !string.IsNullOrWhiteSpace(u)))}"
                    : string.Empty;
                string contrib = FormatSafeTreeContributors(view.Meta, n);
                string doneNote = IsTechStateCompleted(n.State) ? " (raw terminal)" : string.Empty;
                sb.AppendLine($"- {OfficialEnglishLocalization.FormatDefinitionLabel(null, n.DefinitionName)} | {state}{queueTag} | Cost={cost} | Invested={pct} | Gain={gain} | Rem={rem}{doneNote}{prereq}{unlocks}{contrib}");
            }
        }
        return sb.ToString().TrimEnd();
    }

    // TechnologyInfo supplies fixed-point ratios in both the current-research banner
    // and RequestAllTechnologies. Preserve the signed, unclipped gain, including > 1.
    private static string FormatResearchRatio(decimal? ratio) =>
        ratio?.ToString("0.############################%", CultureInfo.InvariantCulture) ?? "unknown";

    public static string FormatOfflineTechTreeFallback(EmpireCompleteHumanView view)
    {
        var tech = view.Technology ?? new TechnologyCompleteState();
        var all = (tech.AllTechnologies ?? new List<TechnologyNodeDto>())
            .Where(n => n != null && !string.IsNullOrWhiteSpace(n.DefinitionName))
            .ToList();
        var queue = tech.Queue ?? new List<QueuedTechnologyDto>();
        string currentEra = view.EraAndCulture != null
            ? view.EraAndCulture.CurrentEraIndex.ToString(CultureInfo.InvariantCulture)
            : "unknown";
        int completedTotal = all.Count > 0 ? all.Count(IsTechNodeCompleted) : tech.CompletedCount;
        int? availTotal = all.Count > 0 ? all.Count(n => string.Equals(n.State, "Available", StringComparison.OrdinalIgnoreCase)) : tech.AvailableCount;
        int? lockedTotal = all.Count > 0 ? all.Count(n => !IsTechNodeCompleted(n) && !string.Equals(n.State, "Available", StringComparison.OrdinalIgnoreCase)) : null;
        string availStr = availTotal is int at && at >= 0 ? at.ToString(CultureInfo.InvariantCulture) : "unknown";
        string lockStr = lockedTotal is int lt && lt >= 0 ? lt.ToString(CultureInfo.InvariantCulture) : "unknown";
        string stockStr = tech.ResearchStockExact.HasValue
            ? tech.ResearchStockExact.Value.ToString("0.####", CultureInfo.InvariantCulture)
            : (tech.CurrentResearchStock.HasValue ? tech.CurrentResearchStock.Value.ToString("0.####", CultureInfo.InvariantCulture) : "unknown");
        string rateStr = tech.ResearchNetExact.HasValue
            ? tech.ResearchNetExact.Value.ToString("0.####", CultureInfo.InvariantCulture)
            : (tech.ResearchNet.HasValue ? tech.ResearchNet.Value.ToString("0.####", CultureInfo.InvariantCulture) : "unknown");

        string queuedStr = tech.QueueObserved == false
            ? "unavailable"
            : tech.QueueObserved == true || queue.Count > 0
                ? queue.Count.ToString(CultureInfo.InvariantCulture)
                : "unknown";
        int? queuedTotal = tech.QueueObserved == false
            ? null
            : tech.QueueObserved == true || queue.Count > 0
                ? queue.Count
                : (int?)null;
        var queueIndexByDef = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var q in queue)
        {
            if (q != null && !string.IsNullOrWhiteSpace(q.DefinitionName) && q.QueueIndex >= 0 && !queueIndexByDef.ContainsKey(q.DefinitionName))
                queueIndexByDef[q.DefinitionName] = q.QueueIndex;
        }
        var sb = new StringBuilder(1024);
        sb.AppendLine($"## Research tree | T{view.Meta.Turn} | E{view.Meta.EmpireIndex} [offline view.Research summary; live /tech-tree unavailable]");
        sb.AppendLine($"- Era={currentEra} | Completed={completedTotal} | Available={availStr} | Locked={lockStr} | Stock={stockStr} | Sci/turn={rateStr} | Queued={queuedStr}");
        if (all.Count > 0 && availTotal is int availCount && queuedTotal is int qCount && (availCount > 0 || qCount > 0))
        {
            int queuedAndAvail = all.Count(n =>
                string.Equals(n.State, "Available", StringComparison.OrdinalIgnoreCase) &&
                (ResearchQueueTiming.Listed(view, n) ?? queueIndexByDef.ContainsKey(n.DefinitionName)));
            int availNotQueued = Math.Max(0, availCount - queuedAndAvail);
            int queuedNotAvail = Math.Max(0, qCount - queuedAndAvail);
            string extraQueued = queuedNotAvail > 0
                ? $", {queuedNotAvail.ToString(CultureInfo.InvariantCulture)} non-Available/chained"
                : string.Empty;
            sb.AppendLine($"- Counts note: Available={availCount} ({availNotQueued} unqueued + {queuedAndAvail} also queued) vs Queued={qCount} (entries carrying [Q#i]{extraQueued}; Queued overlaps Available/Locked and is not added to Total={all.Count}).");
        }
        else if ((availTotal is int aOnly && aOnly > 0) || (queuedTotal is int qOnly && qOnly > 0))
        {
            sb.AppendLine("- Counts note: Queued lists entries carrying [Q#i] and overlaps Available/Locked (not additive with Available or Locked).");
        }
        if (FormatTechnologyEraUnlockStatesLine(tech) is { Length: > 0 } eraStatesLine)
            sb.AppendLine(eraStatesLine);

        var uiTech = view.Meta?.EmpireInfo?.CurrentTechnologyInfo;
        if (tech.QueueObserved == false)
            sb.AppendLine("- Current research / Queue: unavailable");
        else if (queue.Count > 0)
        {
            var head = queue[0];
            sb.AppendLine($"- Current research: {OfficialEnglishLocalization.FormatDefinitionLabel(head.LocalizedName, head.DefinitionName)}");
            sb.AppendLine("- Queue: " + string.Join(" -> ", queue.Select(q =>
                $"[#{q.QueueIndex}] {OfficialEnglishLocalization.FormatDefinitionLabel(q.LocalizedName, q.DefinitionName)} ({ResearchQueueTiming.Label(view, q)})")));
        }
        else if (uiTech != null && !string.IsNullOrWhiteSpace(uiTech.TechnologyDefinitionName))
        {
            sb.AppendLine($"- Current research (UI): {OfficialEnglishLocalization.FormatDefinitionLabel(null, uiTech.TechnologyDefinitionName)}");
        }
        else if (tech.QueueObserved == true)
        {
            sb.AppendLine("- Current research / Queue: empty");
        }
        else
        {
            sb.AppendLine("- Current research / Queue: unknown");
        }

        if (all.Count == 0)
        {
            sb.AppendLine("- No per-technology nodes are recorded in this offline snapshot.");
            sb.AppendLine("- " + OfflineResearchTreeFooter);
            return sb.ToString().TrimEnd();
        }

        foreach (var group in all.GroupBy(n => n.EraIndex).OrderBy(g => g.Key))
        {
            int gComp = group.Count(IsTechNodeCompleted);
            int gAvail = group.Count(n => string.Equals(n.State, "Available", StringComparison.OrdinalIgnoreCase));
            // A visible catalog can outlive a failed queue read. Carry the header's
            // missing state into every era instead of counting unknown flags as zero.
            string gQueue = queuedTotal.HasValue
                ? group.Count(n => ResearchQueueTiming.Listed(view, n) == true).ToString(CultureInfo.InvariantCulture)
                : queuedStr;
            int gLock = group.Count() - gComp - gAvail;
            sb.AppendLine($"- Era {group.Key}: Completed={gComp}, Available={gAvail}, Queued={gQueue}, Locked={gLock}");
        }

        var availableNodes = all
            .Where(n => string.Equals(n.State, "Available", StringComparison.OrdinalIgnoreCase))
            .OrderBy(n => n.EraIndex)
            .ThenBy(n => n.DefinitionName, StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (availableNodes.Count > 0)
        {
            var availableNames = availableNodes.Select(n =>
            {
                string label = OfficialEnglishLocalization.FormatDefinitionLabel(n.LocalizedName, n.DefinitionName);
                return queuedTotal.HasValue && queueIndexByDef.TryGetValue(n.DefinitionName, out int qIdx)
                    ? $"{label} [Q#{qIdx.ToString(CultureInfo.InvariantCulture)}]" : label;
            });
            sb.AppendLine("- Available now: " + string.Join(", ", availableNames));
        }
        sb.AppendLine("- " + OfflineResearchTreeFooter);
        return sb.ToString().TrimEnd();
    }

    private static bool IsTechStateCompleted(string? state) =>
        !string.IsNullOrEmpty(state) &&
        (state.Contains("Completed", StringComparison.OrdinalIgnoreCase) ||
         state.Contains("Researched", StringComparison.OrdinalIgnoreCase));

    private static string FormatSafeTreeContributors(TurnMetaAndVictoryState meta, TechnologyTreeNodeDto node)
    {
        if (node.HasUnidentifiedContributor == true)
        {
            var known = (node.KnownContributorEmpireIndices ?? new List<int>())
                .Where(id => id != meta.EmpireIndex && id >= 0 && id < meta.NumberOfMajorEmpires && DiplomaticViewerRules.KnowsMajor(meta, id))
                .Distinct()
                .OrderBy(id => id)
                .Select(id => "E" + id)
                .ToList();
            return known.Count > 0
                ? $" | Contributors: {string.Join(", ", known)} + unidentified"
                : " | Contributors: unidentified";
        }
        if (node.OtherEmpireContributingFlag is int rawMask && rawMask != 0)
        {
            var proj = ResearchVisibility.Project(meta, meta.EmpireIndex, node.DefinitionName, rawMask, out int? publicMask);
            if (publicMask.HasValue)
            {
                var known = Enumerable.Range(0, meta.NumberOfMajorEmpires)
                    .Where(id => id < 32 && (publicMask.Value & (1 << id)) != 0)
                    .Select(id => "E" + id)
                    .ToList();
                return known.Count > 0 ? $" | Contributors: {string.Join(", ", known)}" : string.Empty;
            }
            if (proj != null)
            {
                var known = (proj.KnownEmpireIndices ?? new List<int>()).Select(id => "E" + id).ToList();
                return known.Count > 0
                    ? $" | Contributors: {string.Join(", ", known)} + unidentified"
                    : " | Contributors: unidentified";
            }
        }
        return string.Empty;
    }

    // The index is built only from the acting empire's technology rows, never another
    // empire's progress, never a global encyclopedia of unobserved map resources.
    // A filtered tool request uses the same page argument as every other panel.
    // The legacy ":p2" selector remains available for old transcripts.
    private const int DefaultResearchPageSize = 6;
    private const int DefaultLockedPreviewLimit = 8;

    public static IEnumerable<string> ResearchGroups(EmpireCompleteHumanView view, string query) =>
        ResearchGroups(view, query, pageSize: null, highCapacity: false);

    public static IEnumerable<string> ResearchGroups(
        EmpireCompleteHumanView view,
        string query,
        int? pageSize,
        bool highCapacity = false)
    {
        int total=1;
        for (int i=1;i<=total;i++)
            yield return ResearchSelection(view,query+":p"+i,n=>total=n,pageSize,highCapacity);
    }

    private static bool BoundScienceAdvice(EmpireCompleteHumanView view) =>
        LiveEraReadout.Current(view) && view.UnavailableSections is { Count: 0 } &&
        view.Technology.QueueSource == ResearchVisibility.Department &&
        ResearchQueueTiming.Observed(view) && ResearchVisibility.Scoped(view);

    private static string ResearchSelection(
        EmpireCompleteHumanView view,
        string query,
        Action<int>? reportPages=null,
        int? explicitPageSize=null,
        bool highCapacity=false)
    {
        if (explicitPageSize.HasValue && explicitPageSize.Value <= 0)
            throw new ArgumentOutOfRangeException(nameof(explicitPageSize), "pageSize must be positive.");
        var comparison = StringComparison.OrdinalIgnoreCase;
        var rows = view.Technology.AllTechnologies.Where(n => !string.IsNullOrWhiteSpace(n.DefinitionName))
            .OrderBy(n => n.EraIndex).ThenBy(n => n.DefinitionName, StringComparer.OrdinalIgnoreCase).ToList();
        var lookup = rows.GroupBy(n => n.DefinitionName, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var ui = view.Meta.EmpireInfo?.CurrentTechnologyInfo;
        bool HasCurrentUnlocks(TechnologyNodeDto tech) => ui!=null && PlayerUnlockFacts.Current(ui).Any() &&
            string.Equals(tech.DefinitionName, ui.TechnologyDefinitionName, comparison);
        int page = 1;
        int suffix = query.LastIndexOf(":p", comparison);
        if (suffix > 0 && int.TryParse(query.AsSpan(suffix + 2), out int requested))
        {
            page = requested;
            query = query[..suffix].Trim();
        }

        if (query.Equals("completed", comparison))
            return RenderCompletedTechnologiesPanel(view);
        if (query.Equals("tree", comparison))
            return RenderResearchTreeOffline(view, null);

        bool eraPrefixColon = query.StartsWith("era:", comparison);
        int? parsedEra = TryParseEraSelector(query);
        bool eraFilter = parsedEra.HasValue;
        bool unlockFilter = !eraFilter && query.StartsWith("unlock:", comparison);
        if (eraPrefixColon && !eraFilter) return ResearchHint;
        if (parsedEra is int era)
        {
            rows.RemoveAll(n => n.EraIndex != era);
        }
        else if (unlockFilter)
        {
            string term = query[7..].Trim();
            if (term.Length == 0) return ResearchHint;
            rows.RemoveAll(n => !ResearchOutcomes(n).Any(s => s.Contains(term, comparison)) &&
                !(HasCurrentUnlocks(n) && PlayerUnlockFacts.Current(ui!).Any(s => s.Contains(term, comparison))));
        }
        else
        {
            if (lookup.TryGetValue(query, out var exact))
                rows = new() { exact };
            else
                rows.RemoveAll(n => !string.Equals(n.LocalizedName, query, comparison) &&
                    !string.Equals(OfficialEnglishLocalization.ResolveOfficialTitle(n.DefinitionName, n.LocalizedName), query, comparison));
        }

        if (rows.Count == 0) return "No matching entry in this empire's technology tree. " + ResearchHint;
        int pageSize = explicitPageSize.HasValue
            ? explicitPageSize.Value
            : (highCapacity ? Math.Max(1, rows.Count) : DefaultResearchPageSize);
        int pages = (int)(((long)rows.Count + pageSize - 1L) / pageSize);
        if (page < 1 || page > pages) return $"Choose a page from p1 to p{pages}. " + ResearchHint;
        int startIdx = (int)((long)(page - 1) * pageSize);
        int endEntry = (int)Math.Min((long)rows.Count, (long)startIdx + pageSize);
        var sb = new StringBuilder();
        reportPages?.Invoke(pages);
        string countTag = view.Technology.AvailableCount.HasValue
            ? $" | Completed={view.Technology.CompletedCount}, Available={view.Technology.AvailableCount.Value}"
            : $" | Completed={view.Technology.CompletedCount}";
        sb.AppendLine(reportPages==null ? $"## Research tree | {rows.Count} matches | page {page}/{pages}{countTag}"
            : $"## Research tree | {rows.Count} matches | entries {startIdx+1}–{endEntry}{countTag}");
        if(LiveEraReadout.Transition(view) is {Length:>0} transition) sb.AppendLine("- "+transition);
        if (page == 1 && FormatTechnologyEraUnlockStatesLine(view.Technology) is { Length: > 0 } eraStatesLine)
            sb.AppendLine(eraStatesLine);
        if(view.Technology.QueueObserved==true && ResearchQueueTiming.Observed(view))
            sb.AppendLine("Queue source"+ResearchQueueTiming.Source(view.Technology));
        if (eraFilter && page == 1)
        {
            int completedInEra = rows.Count(IsTechNodeCompleted);
            int availInEra = rows.Count(n => string.Equals(n.State, "Available", comparison));
            var lockedInEra = rows.Where(n => !IsTechNodeCompleted(n) && !string.Equals(n.State, "Available", comparison)).ToList();
            if (availInEra == 0)
            {
                if (lockedInEra.Count == 0)
                    sb.AppendLine(ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20)
                        ? $"Era status: {completedInEra}/{rows.Count} listed technologies completed in this era."
                        : $"Era status: All technologies researched ({completedInEra}/{rows.Count} completed).");
                else
                {
                    int lockedPreviewLimit = highCapacity ? lockedInEra.Count : DefaultLockedPreviewLimit;
                    sb.AppendLine($"Era status: 0 available; Locked technologies remaining ({lockedInEra.Count}): " +
                        string.Join("; ", lockedInEra.Take(lockedPreviewLimit).Select(n => FormatLockedTechDiagnostic(n, lookup))) +
                        (lockedInEra.Count > lockedPreviewLimit ? $"; +{lockedInEra.Count - lockedPreviewLimit} more" : string.Empty));
                }
            }
        }
        sb.AppendLine("Unlocks are technology requirements. Other restrictions such as culture, resources and placement can still apply. " + EmpireNativeBreakdownPanels.FormatResearchUnlockFailHint());
        if (reportPages==null && page < pages) sb.AppendLine($"Next page: append :p{page + 1} to the original filter.");
        if (unlockFilter) sb.AppendLine("Search covers recorded requirements and effects, including prohibitions. Check the effect direction.");
        string Label(string name) => lookup.TryGetValue(name, out var n)
            ? $"{name} ({n.State}{(ResearchQueueTiming.Listed(view,n)==true ? ", queued" : ResearchQueueTiming.Listed(view,n)==null ? ", queue status unavailable" : "")})" : "unresolved prerequisite";
        bool queueAdvice = BoundScienceAdvice(view);
        bool repeatableGuide = false;
        foreach (var item in rows.Skip(startIdx).Take(pageSize))
        {
            var cost = ResearchQueueTiming.Cost(item);
            string sci = $"{ResearchQueueTiming.Value(ResearchQueueTiming.Invested(item))}/{ResearchQueueTiming.Value(cost)}";
            string? nodeEta = !IsTechNodeCompleted(item) ? ResearchQueueTiming.NodeEta(view,item) : null;
            string etaTag = !string.IsNullOrEmpty(nodeEta) ? $" | ETA {nodeEta}" : string.Empty;
            sb.AppendLine($"- {OfficialEnglishLocalization.FormatDefinitionLabel(item.LocalizedName, item.DefinitionName)} | Era {item.EraIndex} | {item.State}{(ResearchQueueTiming.Listed(view,item)==true ? " (queued)" : ResearchQueueTiming.Listed(view,item)==null ? " (queue status unavailable)" : "")} | Sci {sci}{etaTag}{ResearchQueueTiming.Gauge(view,item)}");
            if (ResearchQueueTiming.Listed(view,item)==true)
            {
                var slots=view.Technology.Queue.Where(q=>string.Equals(q.DefinitionName,item.DefinitionName,comparison)).ToArray();
                if(slots.Length==1)
                {
                    var row=slots[0];
                    string eta=ResearchQueueTiming.Label(view,row);
                    sb.AppendLine($"  Queue [{row.QueueIndex}] | {ResearchQueueTiming.Progress(view,row)} Science | {eta}");
                }
            }
            else if (item.State=="Available" && ResearchQueueTiming.Listed(view,item)==false)
                sb.AppendLine("  Research now: "+(nodeEta ?? ResearchQueueTiming.Preview(view,cost,ResearchQueueTiming.Invested(item))));
            sb.AppendLine("  Requires: " + (item.Prerequisites.Count > 0 ? string.Join(" OR ", item.Prerequisites.Select(Label)) : "none listed"));
            var missing=TurnPromptAssembler.ResolveUnsatisfiedPrerequisites(item,lookup);
            if (missing.Count > 0)
                sb.AppendLine("  Unsatisfied prerequisites (any 1 needed): " + string.Join(" OR ", missing.Select(Label)));
            if(item.PrerequisiteSatisfied is bool pass)sb.AppendLine($"  Game prerequisite check={pass} (separate from era access).");
            if(view.Technology.QueueConstraints!=null)
                foreach(var link in view.Technology.QueueConstraints.Where(x=>x.Child==item.DefinitionName))
                    sb.AppendLine("  Game queue link from "+Label(link.Parent));
            if(item.State=="LockedByTechnology")
                sb.AppendLine(!LiveEraReadout.Current(view) || (queueAdvice && item.IsInQueue == false && !item.IsEraLocked)
                    ? "  The game may add prerequisite entries on enqueue. An available alternative can be queued first."
                    : queueAdvice && item.IsInQueue == true
                        ? "  Already queued. Skip add/top. A move can shift linked rows together or leave the order unchanged. Check the returned slot."
                        : "  Verify queue membership and era access before editing.");
            int? raw=item.OtherEmpireContributingFlag;
            var anonymous=item.AnonymousResearchContributors;
            if (!raw.HasValue && anonymous==null && ui?.IndexInQueue==0 &&
                view.Technology.Queue.FirstOrDefault()?.DefinitionName==item.DefinitionName &&
                ui.TechnologyDefinitionName==item.DefinitionName)
            {
                raw=ui.OtherEmpireContributingFlag;
                anonymous=ui.AnonymousResearchContributors;
            }
            if((raw.HasValue || anonymous!=null) && ResearchVisibility.Safe(view.Meta,item.DefinitionName,raw,anonymous))
            {
                var known=anonymous?.KnownEmpireIndices ?? (raw is int rawMask
                    ? Enumerable.Range(0,view.Meta.NumberOfMajorEmpires).Where(i=>(rawMask & (1<<i))!=0).ToList()
                    : new List<int>());
                if(known.Count>0)sb.AppendLine("  Known research contributors "+string.Join(", ",known.Select(i=>"E"+i)));
                if(anonymous!=null)sb.AppendLine("  Research collaboration includes unidentified contributions.");
            }
            string unlocksText = FormatTechUnlocksWithSpecialActions(item);
            sb.AppendLine($"  Unlocks & effects: {unlocksText}");
            // The price on a technology row belongs to the technology. Guide the
            // player to a city reading only for a displayed, typed unlock.
            if (!repeatableGuide && item.NativeUnlocks?.Any(u =>
                u?.UnlockType == "Constructible" && u.UnlockElementName is { Length: > 11 and <= 107 } id &&
                id.StartsWith("Repeatable_", StringComparison.Ordinal) &&
                id.All(c => char.IsAsciiLetterOrDigit(c) || c == '_') &&
                unlocksText.Contains(id, StringComparison.Ordinal)) == true)
            {
                repeatableGuide = true;
                sb.AppendLine("  For Repeatable_* Industry costs, read view_panel(tab=\"cities\",targetId=\"<cityId>:catalog\"). An unlock alone does not establish a city's price or availability.");
            }
            if (HasCurrentUnlocks(item))
            {
                var extraCurrent = PlayerUnlockFacts.Current(ui!)
                    .Where(u => !string.IsNullOrWhiteSpace(u) && !unlocksText.Contains(u, StringComparison.OrdinalIgnoreCase))
                    .ToList();
                if (extraCurrent.Count > 0)
                    sb.AppendLine("  Current research UI: " + string.Join(", ", extraCurrent));
            }
            if (eraFilter || unlockFilter) continue;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { item.DefinitionName };
            var pending = new List<string>();
            void Walk(TechnologyNodeDto n)
            {
                if(n.PrerequisiteSatisfied==true || n.State is "Available" or "Completed" ||
                    n.Prerequisites.Any(p=>lookup.TryGetValue(p,out var pred) && pred.State=="Completed"))return;
                foreach (string parent in n.Prerequisites)
                {
                    if (!seen.Add(parent) || !lookup.TryGetValue(parent, out var p) ||
                        string.Equals(p.State, "Completed", comparison) || string.Equals(p.State, "Researched", comparison)) continue;
                    Walk(p);
                    pending.Add(Label(parent));
                }
            }
            Walk(item);
            if (pending.Count > 0) sb.AppendLine("  Incomplete prerequisite chain: alternative branches, not a required order. " + string.Join(", ", pending));
            var children = lookup.Values.Where(t => t.Prerequisites.Contains(item.DefinitionName, StringComparer.OrdinalIgnoreCase))
                .Select(t => Label(t.DefinitionName)).ToList();
            if (children.Count > 0) sb.AppendLine("  Direct successors: " + string.Join(", ", children));
            sb.AppendLine($"  Effect details: inspect_definition(definitionType=\"technology\", definitionName=\"{item.DefinitionName}\")");
        }
        return sb.ToString().TrimEnd();
    }

    public static string FormatTechnologyEraUnlockStatesLine(TechnologyCompleteState? tech)
    {
        if (tech?.EraUnlockStates is not { Count: > 0 })
            return string.Empty;

        var entries = tech.EraUnlockStates
            .Where(e => e != null && (!string.IsNullOrWhiteSpace(e.State) || !string.IsNullOrWhiteSpace(e.EraDefinitionName) || !string.IsNullOrWhiteSpace(e.LocalizedName)))
            .OrderBy(e => e.EraIndex)
            .Select(e =>
            {
                string eraName = !string.IsNullOrWhiteSpace(e.LocalizedName) && !e.LocalizedName.StartsWith('%')
                    ? $"Era {e.EraIndex} ({e.LocalizedName.Trim()})"
                    : $"Era {e.EraIndex}";
                string state = string.IsNullOrWhiteSpace(e.State) ? "Unknown" : e.State.Trim();
                return $"{eraName}: {state}";
            })
            .ToList();

        return entries.Count > 0
            ? "- **Era Unlock States**: " + string.Join(" | ", entries)
            : string.Empty;
    }

    internal static bool IsTechNodeCompleted(TechnologyNodeDto? n) =>
        n != null && !string.IsNullOrEmpty(n.State) &&
        (n.State.Contains("Completed", StringComparison.OrdinalIgnoreCase) ||
         n.State.Contains("Researched", StringComparison.OrdinalIgnoreCase));

    private static bool? NativeTreeCompletion(EmpireCompleteHumanView view) =>
        view.Technology.AllTechnologiesResearched is bool complete &&
        view.UnavailableSections?.Contains("Domain5.Technology")==false &&
        ResearchVisibility.CompletionMatches(view,complete) ? complete : null;

    internal static bool IsAllTechnologiesResearched(EmpireCompleteHumanView? view, out int completedCount, out int totalCount)
    {
        completedCount = 0;
        totalCount = 0;
        var all = view?.Technology?.AllTechnologies;
        if (all == null) return false;
        int valid = 0;
        int completed = 0;
        int available = 0;
        int lockedOrOther = 0;
        foreach (var t in all)
        {
            if (t == null || string.IsNullOrWhiteSpace(t.DefinitionName)) continue;
            valid++;
            if (IsTechNodeCompleted(t)) completed++;
            else if (string.Equals(t.State, "Available", StringComparison.OrdinalIgnoreCase)) available++;
            else lockedOrOther++;
        }
        completedCount = completed;
        totalCount = valid;
        if (valid == 0 || completed == 0 || available > 0 || lockedOrOther > 0) return false;
        if (view!.Technology.AvailableCount is int engineAvail && engineAvail > 0) return false;
        if (view.Technology.Queue is { Count: > 0 }) return false;
        return !ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20) || NativeTreeCompletion(view)==true;
    }

    private static int? TryParseEraSelector(string query)
    {
        if (query.Length < 4 || !query.StartsWith("era", StringComparison.OrdinalIgnoreCase))
            return null;
        ReadOnlySpan<char> rest = query.AsSpan(3);
        if (rest.Length > 0 && rest[0] == ':')
            rest = rest.Slice(1);
        rest = rest.Trim();
        return rest.Length > 0 &&
               int.TryParse(rest, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int parsed) &&
               parsed >= 0
            ? parsed
            : (int?)null;
    }

    private static string RenderCompletedTechnologiesPanel(EmpireCompleteHumanView view)
    {
        var all = (view.Technology?.AllTechnologies ?? new List<TechnologyNodeDto>())
            .Where(t => t != null && !string.IsNullOrWhiteSpace(t.DefinitionName))
            .ToList();
        var completed = all
            .Where(IsTechNodeCompleted)
            .OrderBy(t => t.EraIndex)
            .ThenBy(t => t.DefinitionName, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var sb = new StringBuilder(2048);
        sb.AppendLine($"## Completed Technologies ({completed.Count}/{all.Count})");
        if (completed.Count == 0)
        {
            sb.AppendLine("- No completed technologies are recorded in this empire's technology tree.");
            return sb.ToString().TrimEnd();
        }
        var totalByEra = all.GroupBy(t => t.EraIndex).ToDictionary(g => g.Key, g => g.Count());
        foreach (var group in completed.GroupBy(t => t.EraIndex).OrderBy(g => g.Key))
        {
            int eraTotal = totalByEra.TryGetValue(group.Key, out int total) ? total : group.Count();
            string names = string.Join(", ", group.Select(t =>
                OfficialEnglishLocalization.FormatDefinitionLabel(t.LocalizedName, t.DefinitionName)));
            sb.AppendLine($"- **Era {group.Key} ({group.Count()}/{eraTotal})**: {names}");
        }
        return sb.ToString().TrimEnd();
    }

    internal static string FormatLockedTechDiagnostic(
        TechnologyNodeDto n,
        IReadOnlyDictionary<string, TechnologyNodeDto>? lookup = null)
    {
        string label = OfficialEnglishLocalization.FormatDefinitionLabel(n.LocalizedName, n.DefinitionName);
        var missing = TurnPromptAssembler.ResolveUnsatisfiedPrerequisites(n,lookup);
        string reason = missing.Count > 0
            ? $"missing prereqs: {string.Join(" OR ", missing)}"
            : (string.Equals(n.State, "LockedByEra", StringComparison.OrdinalIgnoreCase) || n.IsEraLocked
                ? "era-locked"
                : n.State);
        return $"{label} (Era {n.EraIndex}, {n.State} [{reason}])";
    }

    private static IEnumerable<string> ResearchOutcomes(TechnologyNodeDto n) =>
        (n.NativeUnlocks==null?n.ExactUnlocks.Concat(n.UnlockedConstructibles):n.NativeUnlocks.Select(PlayerUnlockFacts.Describe))
            .Concat(n.UnlockedActions).Concat(n.UnlockedBy)
            .Concat(PlayerUnlockFacts.Slots(n).Select(s => "Army slot " + s)).Concat(NarrativeEffects.Technology(n))
            .Where(x => !string.IsNullOrWhiteSpace(x));
}
