using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    /// <summary>@native-sentinel Returns -1 when no observation or event turn is recorded.</summary>
    internal static int NotificationTurn(TurnNotificationDto n) => n.FirstSeenTurn >= 0 ? n.FirstSeenTurn : (n.ObservedAtTurn ?? (n.Turn is int nt ? nt : -1));

    // Sort by first observation. Report a native trigger date independently, even after reload.
    internal static IEnumerable<TurnNotificationDto> PlayerNotifications(EmpireCompleteHumanView view)
        => view.EventsAndNotifications.RecentNotifications.AsEnumerable().Reverse()
            .Where(n => ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,17)
                ? SocietyVisibility.BoundNotice(view.Meta,n) && NoticeNameScope.Valid(view,n)
                : n!=null && (!n.ViewerEmpireIndex.HasValue || n.ViewerEmpireIndex==view.Meta.EmpireIndex) &&
                (!n.Turn.HasValue || n.Turn<=view.Meta.Turn) && (!n.ObservedAtTurn.HasValue ||
                n.ObservedAtTurn==view.Meta.Turn && n.ViewerEmpireIndex==view.Meta.EmpireIndex) &&
                NotificationTurn(n) >= 0 && NotificationTurn(n) <= view.Meta.Turn)
            .OrderByDescending(NotificationTurn);

    private sealed class NotificationRowGroup
    {
        public int FirstSeen { get; init; }
        public int? EventTurn { get; init; }
        public int? ObservedAtTurn { get; init; }
        public string Channel { get; init; } = string.Empty;
        public string Category { get; init; } = string.Empty;
        public string Priority { get; init; } = string.Empty;
        public string Status { get; set; } = string.Empty;
        public string Summary { get; init; } = string.Empty;
        public string TimingTag { get; init; } = string.Empty;
        public List<string> Details { get; init; } = new();
        public bool ShowUnavailable { get; init; }
        public int Count { get; set; } = 1;
        public int NativeCount { get; set; } = 1;
    }

    private static List<string> SplitSummaryBracketFields(string inside)
    {
        var parts = new List<string>();
        if (string.IsNullOrWhiteSpace(inside)) return parts;
        int start = 0;
        for (int i = 0; i < inside.Length - 2; i++)
        {
            if (inside[i] != ',' || inside[i + 1] != ' ') continue;
            int k = i + 2;
            while (k < inside.Length && (char.IsLetterOrDigit(inside[k]) || inside[k] == '_')) k++;
            if (k > i + 2 && k < inside.Length && inside[k] == '=')
            {
                parts.Add(inside[start..i].Trim());
                start = i + 2;
                i = start - 1;
            }
        }
        string tail = inside[start..].Trim();
        if (tail.Length > 0) parts.Add(tail);
        return parts;
    }

    private static bool TryParseStatusCategoryCanceledGroup(
        NotificationRowGroup g,
        out string statusName,
        out string otherFields,
        out string suffix,
        out string settlementKey)
    {
        statusName = string.Empty;
        otherFields = string.Empty;
        suffix = string.Empty;
        settlementKey = string.Empty;
        if (!string.Equals(g.Category, "StatusCategoryCanceled", StringComparison.OrdinalIgnoreCase))
            return false;
        if (g.Details == null || !g.Details.Any(d => d.StartsWith("Entities=", StringComparison.Ordinal)))
            return false;
        const string prefix = "StatusCategoryCanceled [";
        if (string.IsNullOrEmpty(g.Summary) || !g.Summary.StartsWith(prefix, StringComparison.Ordinal))
            return false;
        int closeIdx = g.Summary.IndexOf(']', prefix.Length);
        if (closeIdx <= prefix.Length)
            return false;

        string inside = g.Summary[prefix.Length..closeIdx];
        var fields = SplitSummaryBracketFields(inside);
        var others = new List<string>(fields.Count);
        foreach (string field in fields)
        {
            if (statusName.Length == 0 &&
                field.StartsWith("CancelledStatus=", StringComparison.OrdinalIgnoreCase))
            {
                string val = field["CancelledStatus=".Length..].Trim();
                if (val.Length > 0) statusName = val;
            }
            else if (field.Length > 0)
            {
                others.Add(field);
            }
        }
        if (statusName.Length == 0)
            return false;

        otherFields = string.Join(", ", others);
        suffix = g.Summary[(closeIdx + 1)..];
        settlementKey = string.Join("\n", g.Details);
        return true;
    }

    private static List<NotificationRowGroup> GroupDistinctStatusCategoryCanceled(List<NotificationRowGroup> grouped)
    {
        if (grouped.Count < 2) return grouped;

        var buckets = new Dictionary<string, List<(NotificationRowGroup Row, string StatusName, string OtherFields, string Suffix)>>(StringComparer.Ordinal);
        var rowBucketKey = new Dictionary<NotificationRowGroup, string>(grouped.Count);

        foreach (var g in grouped)
        {
            if (!TryParseStatusCategoryCanceledGroup(g, out string statusName, out string otherFields, out string suffix, out string settlementKey))
                continue;
            string key = string.Join("\u001F",
                g.FirstSeen.ToString(System.Globalization.CultureInfo.InvariantCulture),
                g.EventTurn?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "?",
                g.Channel,
                g.Priority,
                g.TimingTag,
                g.ShowUnavailable ? "1" : "0",
                settlementKey,
                otherFields);
            if (!buckets.TryGetValue(key, out var list))
            {
                list = new List<(NotificationRowGroup, string, string, string)>();
                buckets[key] = list;
            }
            list.Add((g, statusName, otherFields, suffix));
            rowBucketKey[g] = key;
        }

        if (buckets.Count == 0) return grouped;

        var result = new List<NotificationRowGroup>(grouped.Count);
        var emittedBuckets = new HashSet<string>(StringComparer.Ordinal);

        foreach (var g in grouped)
        {
            if (!rowBucketKey.TryGetValue(g, out string? key) || !buckets.TryGetValue(key, out var list))
            {
                result.Add(g);
                continue;
            }

            var statusCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in list)
            {
                statusCounts.TryGetValue(item.StatusName, out int cur);
                statusCounts[item.StatusName] = cur + item.Row.Count;
            }
            if (statusCounts.Count < 2)
            {
                result.Add(g);
                continue;
            }
            if (!emittedBuckets.Add(key))
                continue;

            var first = list[0];
            var sortedStatuses = statusCounts
                .OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
                .Select(kv => kv.Value > 1 ? $"{kv.Key} (×{kv.Value})" : kv.Key);
            string fieldsPart = $"CancelledStatuses=[{string.Join(", ", sortedStatuses)}]" +
                (first.OtherFields.Length > 0 ? $", {first.OtherFields}" : string.Empty);

            string mergedSuffix = first.Suffix;
            if (list.Any(x => !string.Equals(x.Suffix, first.Suffix, StringComparison.Ordinal)))
            {
                string? activeSuffix = list.Select(x => x.Suffix)
                    .FirstOrDefault(s => s.Contains("active on ", StringComparison.OrdinalIgnoreCase));
                mergedSuffix = activeSuffix
                    ?? list.Select(x => x.Suffix).FirstOrDefault(s => !string.IsNullOrEmpty(s))
                    ?? string.Empty;
            }

            string mergedStatus = list.Any(x => string.Equals(x.Row.Status, "Unread", StringComparison.OrdinalIgnoreCase))
                ? "Unread"
                : first.Row.Status;

            result.Add(new NotificationRowGroup
            {
                FirstSeen = first.Row.FirstSeen,
                EventTurn = first.Row.EventTurn,
                ObservedAtTurn = first.Row.ObservedAtTurn,
                Channel = first.Row.Channel,
                Category = first.Row.Category,
                Priority = first.Row.Priority,
                Status = mergedStatus,
                Summary = $"StatusCategoryCanceled [{fieldsPart}]{mergedSuffix}",
                TimingTag = first.Row.TimingTag,
                Details = first.Row.Details,
                ShowUnavailable = first.Row.ShowUnavailable,
                Count = 1,
                NativeCount = list.Sum(x => x.Row.NativeCount)
            });
        }

        return result;
    }

    /// <summary>
    /// Builds compact grouped prompt notification lines for [L2.2], mirroring <c>view_panel(tab="notifications")</c>
    /// deduplication and per-city <c>StatusCategoryCanceled</c> grouping so repeated ceremony cancellations
    /// never crowd out urgent turn alerts in late-game prompts.
    /// </summary>
    internal static (List<string> Lines, int TotalGroupedCount, int TotalNativeCount) FormatPromptRecentNotificationLines(
        EmpireCompleteHumanView view,
        int maxNotifications)
    {
        var window = PlayerNotifications(view)
            .Where(n => NotificationTurn(n) >= Math.Max(0, view.Meta.Turn - 2))
            .ToList();
        if (window.Count == 0)
            return (new List<string>(), 0, 0);

        var grouped = new List<NotificationRowGroup>(window.Count);
        var groupIndex = new Dictionary<string, NotificationRowGroup>(StringComparer.Ordinal);
        foreach (var n in window)
        {
            int firstSeen = NotificationTurn(n);
            string category = n.Category ?? string.Empty;
            string rawSummary = TurnPromptAssembler.FormatCleanNotificationSummary(n, view.Meta.WorldWidth, view);
            string summary = string.Equals(category, "StatusCategoryCanceled", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(category, "CanBuildFirstSettlement", StringComparison.OrdinalIgnoreCase)
                ? NotificationReadout.EnrichSummary(rawSummary, n, view)
                : rawSummary;
            string timingTag = n.ObservedAtTurn.HasValue
                ? $" [first seen T{firstSeen}, event turn {n.Turn?.ToString() ?? "unknown"}]"
                : n.IsNewThisTurn ? " **[NEW THIS TURN]**" : string.Empty;
            var details = string.Equals(category, "StatusCategoryCanceled", StringComparison.OrdinalIgnoreCase)
                ? NotificationReadout.Details(n, view).Where(d => d.StartsWith("Entities=", StringComparison.Ordinal)).ToList()
                : new List<string>();
            string entityKey = string.Join("\n", details);
            string dedupKey = string.Join("\u001F",
                firstSeen.ToString(System.Globalization.CultureInfo.InvariantCulture),
                n.Turn?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "?",
                category,
                summary,
                timingTag,
                entityKey);
            if (groupIndex.TryGetValue(dedupKey, out var existing))
            {
                existing.Count++;
                existing.NativeCount++;
                continue;
            }
            var row = new NotificationRowGroup
            {
                FirstSeen = firstSeen,
                EventTurn = n.Turn,
                ObservedAtTurn = n.ObservedAtTurn,
                Category = category,
                Summary = summary,
                TimingTag = timingTag,
                Details = details,
                Count = 1,
                NativeCount = 1
            };
            groupIndex[dedupKey] = row;
            grouped.Add(row);
        }

        grouped = GroupDistinctStatusCategoryCanceled(grouped);

        var lines = new List<string>(Math.Min(maxNotifications, grouped.Count));
        foreach (var g in grouped.Take(maxNotifications))
        {
            string repeatTag = g.Count > 1
                ? $" (×{g.Count})"
                : (g.NativeCount > 1 ? $" ({g.NativeCount} notices merged)" : string.Empty);
            string cityHint = string.Empty;
            if (string.Equals(g.Category, "StatusCategoryCanceled", StringComparison.OrdinalIgnoreCase) &&
                g.Details.Count > 0 &&
                g.Details[0].StartsWith("Entities=", StringComparison.Ordinal))
            {
                string entVal = g.Details[0]["Entities=".Length..].Trim();
                if (entVal.Length > 0 && !g.Summary.Contains(entVal, StringComparison.OrdinalIgnoreCase))
                    cityHint = $" [{entVal}]";
            }
            lines.Add($"- `[T{g.FirstSeen} | {g.Category}]` {g.Summary}{cityHint}{repeatTag}{g.TimingTag}");
        }
        return (lines, grouped.Count, window.Count);
    }

    private static string FormatRowTimingTag(TurnNotificationDto n, int firstSeen)
    {
        if (!n.ObservedAtTurn.HasValue) return string.Empty;
        int obs = n.ObservedAtTurn.Value;
        if (n.Turn is int evTurn)
        {
            string src = !string.IsNullOrWhiteSpace(n.TurnSource) ? $" via {n.TurnSource}" : string.Empty;
            return firstSeen != obs
                ? $" [event turn {evTurn}{src}, first seen T{firstSeen}, observed T{obs}]"
                : $" [event turn {evTurn}{src}]";
        }
        return firstSeen != obs ? $" [first seen T{firstSeen}, observed T{obs}]" : string.Empty;
    }

    private static string RenderNotificationsPanel(EmpireCompleteHumanView view, string? target)
    {
        var visible = PlayerNotifications(view).ToList();
        bool native=ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,19);
        string Channel(TurnNotificationDto n) => native ? n.Channel??string.Empty : NotificationReadout.Channel(n);
        string Priority(TurnNotificationDto n) => native ? n.Priority??string.Empty : NotificationReadout.EffectivePriority(n);
        IEnumerable<TurnNotificationDto> notices = visible;
        string filter = target?.Trim() ?? "";
        if (filter.Length > 0)
        {
            if ((filter[0] == 'T' || filter[0] == 't') && int.TryParse(filter.AsSpan(1), out int turn))
                notices = notices.Where(n => NotificationTurn(n) == turn);
            else notices = notices.Where(n => string.Equals(n.Category, filter, StringComparison.OrdinalIgnoreCase) ||
                                               string.Equals(Channel(n), filter, StringComparison.OrdinalIgnoreCase));
        }
        var ordered = notices
            .OrderByDescending(NotificationTurn)
            .ThenByDescending(n => NotificationReadout.PriorityRank(Priority(n)))
            .ToList();

        var grouped = new List<NotificationRowGroup>(ordered.Count);
        var groupIndex = new Dictionary<string, NotificationRowGroup>(StringComparer.Ordinal);
        foreach (var n in ordered)
        {
            int firstSeen = NotificationTurn(n);
            string channel = Channel(n);
            string category = n.Category ?? string.Empty;
            string priority = Priority(n);
            string status = n.Status ?? string.Empty;
            string summary = NotificationReadout.EnrichSummary(
                TurnPromptAssembler.FormatCleanNotificationSummary(n, view.Meta.WorldWidth, view),
                n,
                view);
            var details = NotificationReadout.Details(n, view).ToList();
            if (native && !string.IsNullOrWhiteSpace(channel) && !string.IsNullOrWhiteSpace(n.Summary) &&
                !string.IsNullOrEmpty(n.DataType) && !n.Summary.Any(char.IsControl))
                details.Insert(0,"Game title · "+n.Summary);
            bool showUnavailable = NotificationReadout.HasUnavailableDetails(n);
            string timingTag = FormatRowTimingTag(n, firstSeen);
            string dedupKey = string.Join("\u001F",
                firstSeen.ToString(System.Globalization.CultureInfo.InvariantCulture),
                n.Turn?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "?",
                channel,
                category,
                priority,
                summary,
                timingTag,
                showUnavailable ? "1" : "0",
                string.Join("\n", details));

            if (groupIndex.TryGetValue(dedupKey, out var existing))
            {
                existing.Count++;
                existing.NativeCount++;
                if (string.Equals(status, "Unread", StringComparison.OrdinalIgnoreCase))
                    existing.Status = status;
                continue;
            }

            var row = new NotificationRowGroup
            {
                FirstSeen = firstSeen,
                EventTurn = n.Turn,
                ObservedAtTurn = n.ObservedAtTurn,
                Channel = channel,
                Category = category,
                Priority = priority,
                Status = status,
                Summary = summary,
                TimingTag = timingTag,
                Details = details,
                ShowUnavailable = showUnavailable,
                Count = 1,
                NativeCount = 1
            };
            groupIndex[dedupKey] = row;
            grouped.Add(row);
        }
        grouped = GroupDistinctStatusCategoryCanceled(grouped);

        var sb = new StringBuilder("## Retained player notifications (first seen, newest first)\n");
        var source = view.EventsAndNotifications;
        string groupedClause = grouped.Count < ordered.Count
            ? (filter.Length == 0
                ? $" (displayed as {grouped.Count} grouped rows below — all {ordered.Count} accounted for)"
                : $" (filter '{filter}': {ordered.Count} matching notices displayed as {grouped.Count} grouped rows below — all {ordered.Count} accounted for)")
            : string.Empty;
        if (source.RecentNotifications.Count != visible.Count)
            sb.AppendLine($"Received {visible.Count} scoped notices{groupedClause}. Incomplete list=True.");
        else if (source.NotificationCount.HasValue)
            sb.AppendLine($"Received {(filter.Length == 0 ? ordered.Count : source.RecentNotifications.Count)}/{source.NotificationCount} native notices{groupedClause}. Incomplete list={source.NotificationsTruncated}.");
        else if (source.RecentNotifications.Count == 0 && ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 17))
            sb.AppendLine("No notification list available for this seat.");
        else if (grouped.Count < ordered.Count)
            sb.AppendLine($"Received {ordered.Count} native notices{groupedClause}.");

        var observedTurns = grouped
            .Where(g => g.ObservedAtTurn.HasValue)
            .Select(g => g.ObservedAtTurn!.Value)
            .Distinct()
            .OrderBy(t => t)
            .ToList();
        if (observedTurns.Count > 0)
        {
            string obsText = string.Join(", ", observedTurns.Select(t => $"T{t}"));
            sb.AppendLine($"Timing note: Observed {obsText}; unless annotated per row, event turn unknown and first seen matches the row's T<turn>.");
        }

        foreach (var g in grouped)
        {
            string repeatTag = g.Count > 1
                ? $" (×{g.Count})"
                : (g.NativeCount > 1 ? $" ({g.NativeCount} notices merged)" : string.Empty);
            sb.AppendLine($"- T{g.FirstSeen} | {(string.IsNullOrEmpty(g.Channel)?string.Empty:g.Channel+" / ")}{g.Category} | {g.Priority} | {g.Status} | {g.Summary}{repeatTag}{g.TimingTag}");
            foreach (string detail in g.Details) sb.AppendLine($"  - {detail}");
            if (g.ShowUnavailable) sb.AppendLine("  - Some details are unavailable.");
        }
        if (grouped.Count == 0) sb.AppendLine("No matching retained notices. Filter by category, channel or T<number>.");
        sb.AppendLine("For outstanding decisions use view_panel(tab=\"events\").");
        return sb.ToString();
    }

    private static int? ResolveObservedArmiesPopulationForEmpirePanel(EmpireCompleteHumanView view)
    {
        if (ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 20))
            return ResolveNativeUnitsCount(view) is decimal units && units <= int.MaxValue ? (int)decimal.Truncate(units) : null;
        var m = view.Meta;
        bool militaryReadable = view.UnavailableSections?.Contains("Domain9.Military") != true && view.Military != null;
        bool economyReadable = view.UnavailableSections?.Contains("Domain3.Economy") != true && view.Economy != null;
        if (!string.IsNullOrWhiteSpace(m.BridgeVersion))
        {
            if (militaryReadable &&
                (view.Military!.OwnArmiesTotalCount < 0 || (view.Military.OwnArmies != null && view.Military.OwnArmiesTotalCount == view.Military.OwnArmies.Count)))
            {
                int seat = m.EmpireIndex;
                bool complete = true;
                int totalUnits = 0;
                if (view.Military.OwnArmies != null)
                {
                    foreach (var a in view.Military.OwnArmies)
                    {
                        if (a == null || a.OwnerEmpireIndex != seat) continue;
                        if (a.Units == null || (a.UnitsTotalCount >= 0 && a.Units.Count != a.UnitsTotalCount))
                        {
                            complete = false;
                            break;
                        }
                        totalUnits += a.Units.Count;
                    }
                }
                if (complete && view.Military.OwnSquadrons != null)
                {
                    foreach (var sq in view.Military.OwnSquadrons)
                    {
                        if (sq == null || sq.OwnerEmpireIndex != seat) continue;
                        if (sq.Units == null || (sq.UnitCount > 0 && sq.Units.Count != sq.UnitCount))
                        {
                            complete = false;
                            break;
                        }
                        totalUnits += sq.Units.Count;
                    }
                }
                if (complete && totalUnits > 0)
                    return totalUnits;
                if (complete && economyReadable && view.Economy!.TotalArmiesPopulation > 0)
                    return view.Economy.TotalArmiesPopulation;
            }
            return null;
        }
        return economyReadable && view.Economy!.TotalArmiesPopulation > 0
            ? view.Economy.TotalArmiesPopulation
            : null;
    }

    // Explain the simulation counter only when both of this player's rosters are
    // complete and disjoint. Never infer a squadron count from a difference.
    private static bool SeparateArmyAndSquadronCounts(EmpireCompleteHumanView view)
    {
        var m=view.Meta;
        if(m.BridgeVersion!="0.6.20" || !m.IsAlive || m.EmpireGuid is 0 or ulong.MaxValue || m.EmpireIndex<0 ||
           m.EmpireIndex>=m.NumberOfMajorEmpires || m.WorldSeed.HasValue || m.WorldWidth<=0 || m.WorldHeight<=0 ||
           string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
           m.SeatObservationSequence is not >0 || m.CapturedAtUtc==default || view.UnavailableSections is not {Count:0} ||
           !CityControlVisibility.Bound(view) || view.Economy?.CityCounts?.ArmyCount is not int count ||
           view.Military is not {OwnArmies:{} armies,OwnSquadrons:{Count:>0} squadrons} mil ||
           count!=armies.Count || count!=mil.OwnArmyCount || count!=mil.OwnArmiesTotalCount)return false;
        var ids=new HashSet<ulong>();
        bool Formation(ulong id,int seat,int tile,int x,int y,int total,List<UnitCompleteState>? units) =>
            id is >0 and <ulong.MaxValue && ids.Add(id) && seat==m.EmpireIndex && tile>=0 && tile<(long)m.WorldWidth*m.WorldHeight &&
            x==tile%m.WorldWidth && y==tile/m.WorldWidth && total>0 && units!=null && units.Count==total &&
            units.All(u=>u?.UnitGuid is ulong key && key is >0 and <ulong.MaxValue && ids.Add(key));
        return armies.All(a=>a?.OwnCondition?.OwnRosterVerified==true &&
                   Formation(a.ArmyGuid,a.OwnerEmpireIndex,a.TileIndex,a.Column,a.Row,a.UnitsTotalCount,a.Units)) &&
               squadrons.All(a=>a?.OwnRosterVerified==true &&
                   Formation(a.SquadronGuid,a.OwnerEmpireIndex,a.TileIndex,a.Column,a.Row,a.UnitCount,a.Units));
    }

    private static string RenderEmpirePanel(EmpireCompleteHumanView view)
    {
        var m = view.Meta;
        var e = view.EraAndCulture;
        var info = m.EmpireInfo;
        var s = new StringBuilder($"## E{m.EmpireIndex} | Turn {m.Turn} | {m.EmpireName}\n");
        OccupationReading.AppendPanel(s,view);
        if(SeparateArmyAndSquadronCounts(view))
            s.AppendLine("- Army counts exclude air squadrons. See view_panel(tab=\"military\",targetId=\"air\").");
        s.AppendLine($"- Fame {CityReadings.Text(TreasuryReading.Amount(m.OwnFame,m.OwnFameExact))} | rank #{(m.OwnFameRank+1)?.ToString() ?? "unknown"} | bonus {m.FameGainBonus?.ToString("+0.###%;-0.###%;0%") ?? "unknown"}");
        if(m.FameLeaderboardEnabled==false)s.AppendLine("- Live leaderboard disabled by the current game settings.");
        if (info.RankSinceTurn is int since && since >= 0 && since <= m.Turn)
            s.AppendLine($"- Current rank since T{since}");
        if (info.BaselineRank is int rank && rank >= 0 && rank < m.NumberOfMajorEmpires &&
            info.BaselineTurn is int turn && turn >= 0 && turn <= m.Turn && !string.IsNullOrWhiteSpace(info.FameTrend))
            s.AppendLine($"- Rank trend {info.FameTrend} | baseline #{rank+1} at T{turn}");
        foreach (var row in m.KnownFameStandings.Where(a => !a.IsSelf).OrderBy(a => a.Rank))
        {
            string factionLabel = string.IsNullOrWhiteSpace(row.CurrentFactionName)
                ? "unknown"
                : OfficialEnglishLocalization.FormatDefinitionLabel(null, row.CurrentFactionName);
            s.AppendLine($"- Known E{row.EmpireIndex} {row.EmpireName} | rank #{(row.Rank+1)?.ToString() ?? "unknown"} | fame {CityReadings.Text(TreasuryReading.Amount(row.Fame,row.FameExact))} | {factionLabel} | era {row.EraIndex} | alive {row.IsAlive}");
        }
        string starProgress = CurrentRulesPanel.IsFinalEraReached(view, null) && e.EraStarsEarned >= 0
            ? $"{e.EraStarsEarned} earned (final era)"
            : HumankindArena.CliHost.EraDisplay.StarProgress(e.EraStarsEarned, e.EraStarsRequired);
        s.AppendLine($"- {OfficialEnglishLocalization.FormatEraLabel(e.CurrentEraIndex, e.CurrentEraName)} | stars {starProgress} | locked {e.LockedEraStarsCount}");
        if (e.HistoricalFactionNames.Count > 0)
        {
            var localizedHistory = e.HistoricalFactionNames
                .Select(f => OfficialEnglishLocalization.ResolveOfficialTitle(f) ?? f)
                .ToList();
            bool anyHumanized = localizedHistory.Where((h, i) =>
                !string.Equals(h, e.HistoricalFactionNames[i], StringComparison.OrdinalIgnoreCase)).Any();
            string rawChain = string.Join(" → ", e.HistoricalFactionNames);
            s.AppendLine(anyHumanized
                ? $"- Culture history | {string.Join(" → ", localizedHistory)} ({rawChain})"
                : $"- Culture history | {rawChain}");
        }
        foreach (var c in info.EraStarCatchupInfos)
        {
            if (c.Level is not int catchupLevel || catchupLevel <= 0) continue;
            var turns = c.UnlockTurns.Take(catchupLevel).Where(t => t >= 0 && t <= m.Turn);
            if (turns.Any()) s.AppendLine("- Catch-up stars awarded on " + string.Join(", ",turns.Select(t => $"T{t}")));
        }
        bool modernPop = ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 20) ||
                         view.Economy?.TotalPopulationAndUnitsExact.HasValue == true;
        if (ConstructionDuration.ObservedAmount(info.PopulationTotalExact, info.PopulationTotal) is decimal populationTotal)
        {
            if (modernPop)
            {
                decimal? nativeTotal = ResolveNativeTotalPopulation(view);
                decimal? nativeUnits = ResolveNativeUnitsCount(view);
                string unitsPrefix = nativeUnits.HasValue ? $"Units={FormatPopulationReading(nativeUnits)}, " : string.Empty;
                s.AppendLine($"- Settlement Population {populationTotal:0.###} ({unitsPrefix}Total Empire Pop={FormatPopulationReading(nativeTotal)})");
                if (EraProgress.AgrarianNote(view) is { Length: > 0 } note) s.AppendLine("  " + note);
            }
            else
            {
                int? armiesPop = ResolveObservedArmiesPopulationForEmpirePanel(view);
                string armyPopSuffix = armiesPop is int ap
                    ? $" (Armies={ap}, Total Empire Pop={populationTotal + ap:0.###})"
                    : string.Empty;
                s.AppendLine($"- Settlement Population {populationTotal:0.###}{armyPopSuffix}");
            }
        }
        else if (modernPop)
        {
            decimal? nativeTotal = ResolveNativeTotalPopulation(view);
            decimal? nativeUnits = ResolveNativeUnitsCount(view);
            string unitsSuffix = nativeUnits.HasValue ? $" (Units={FormatPopulationReading(nativeUnits)})" : string.Empty;
            s.AppendLine($"- Total Empire Pop {FormatPopulationReading(nativeTotal)}{unitsSuffix}");
        }
        if (ConstructionDuration.ObservedAmount(info.KnowledgeStockExact, info.KnowledgeStock) is decimal knowledgeStock && e.CurrentEraIndex == 0) s.AppendLine($"- Knowledge stock {knowledgeStock:0.###}");
        if (ConstructionDuration.ObservedAmount(info.ArmyReinforcementCapExact, info.ArmyReinforcementCap) is decimal armyReinforcementCap) s.AppendLine($"- Army reinforcement cap {armyReinforcementCap:0.###}");
        if (!string.IsNullOrWhiteSpace(info.MilitiaUnitName)) s.AppendLine($"- Militia {OfficialEnglishLocalization.FormatDefinitionLabel(null, info.MilitiaUnitName)}");
        if (!string.IsNullOrWhiteSpace(info.NavalTransportName)) s.AppendLine($"- Naval transport {OfficialEnglishLocalization.FormatDefinitionLabel(null, info.NavalTransportName)}");
        string agentCapText = ConstructionDuration.ObservedAmount(view.Economy?.AgentHardCapExact, view.Economy?.AgentHardCap) is decimal hardCap
            ? $"{hardCap:0.##}"
            : "unknown";
        string agentCapNote = view.Diplomacy?.ExpansionActive == false
            ? " (Diplomacy expansion disabled)"
            : string.Empty;
        s.AppendLine($"- Agent cap {agentCapText}{agentCapNote} | Revolution {(!string.IsNullOrEmpty(m.RevolutionState) ? m.RevolutionState : m.IsInRevolution?.ToString() ?? "unknown")} | In battle {m.IsInBattle?.ToString() ?? "unknown"}");
        foreach (string line in V065FollowupRenderFacts.BuildEmpireInfoExtraLines(info, compact: false, view)) s.AppendLine(line);
        s.AppendLine(FormatEndGameStatusLine(view));
        s.AppendLine("### Current empire restrictions (game action names, not tool names)");
        foreach (var block in m.BlockedEmpireActions.Where(b => !string.IsNullOrWhiteSpace(b.ActionTypeName) && !b.ActionTypeName.StartsWith("NotUsed", StringComparison.Ordinal)))
            s.AppendLine($"- {block.ActionTypeName} | {block.FailureFlags}");
        if (m.BlockedEmpireActions.Count == 0) s.AppendLine("No restrictions reported. Check each action separately.");
        s.AppendLine(EmpireNativeBreakdownPanels.FormatEmpireNativePreviewPointer(view));
        return s.ToString();
    }
}
