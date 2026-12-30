using System.Collections.Concurrent;
using System.IO.Compression;
using System.Text;
using System.Text.Json;

namespace HumankindArena.WebDashboard;

/// <summary>
/// High-speed, zero-DOM streaming timeline indexer that incrementally scans
/// runs/&lt;runId&gt;/turns/turn_XXXX/god_view_summary.json.gz using Utf8JsonReader
/// and caches an ultra-compact string-interned JSON payload for 60FPS scrubbing
/// and fast civilization time-lapse playback.
/// </summary>
internal sealed class RunTimelineIndexer
{
    private readonly string _runId;
    private readonly string _runDir;
    private readonly object _sync = new();

    private readonly SortedDictionary<int, CompactTurnFrame> _frames = new();
    private readonly HashSet<string> _indexedTurnKeys = new(StringComparer.OrdinalIgnoreCase);

    private int _totalTurnDirsFound;
    private int _isIndexingFlag;
    private string? _cachedPayloadJson;
    private int _cachedFrameCount = -1;
    private int _cachedTotalDirs = -1;
    private DateTimeOffset _lastDirScanUtc = DateTimeOffset.MinValue;
    private int _indexErrorCount;
    private int _transientIoErrorCount;
    private string? _lastIndexError;

    public int IndexErrorCount => Volatile.Read(ref _indexErrorCount);
    public int TransientIoErrorCount => Volatile.Read(ref _transientIoErrorCount);
    public string? LastIndexError => Volatile.Read(ref _lastIndexError);

    private void RecordIndexError(string site, Exception ex, bool transientIo = false)
    {
        int count = transientIo
            ? Interlocked.Increment(ref _transientIoErrorCount)
            : Interlocked.Increment(ref _indexErrorCount);
        Volatile.Write(ref _lastIndexError, $"{site}:{ex.GetType().Name}");
        if (!transientIo && (count <= 5 || count % 50 == 0))
            Console.Error.WriteLine($"[TimelineIndexer:{_runId}] {site} error #{count}: {ex.GetType().Name}");
    }

    public RunTimelineIndexer(string runId, string runDir)
    {
        _runId = runId;
        _runDir = runDir;
    }

    public string GetTimelineJson(int afterTurn = 0)
    {
        TriggerIncrementalIndexIfNeeded(backgroundOnly: false);

        lock (_sync)
        {
            bool indexing = Volatile.Read(ref _isIndexingFlag) == 1;
            if (afterTurn > 0)
            {
                return SerializeCompactPayloadLocked(indexing, afterTurn);
            }

            if (_cachedPayloadJson != null &&
                _cachedFrameCount == _frames.Count &&
                _cachedTotalDirs == _totalTurnDirsFound &&
                !indexing)
            {
                return _cachedPayloadJson;
            }

            string json = SerializeCompactPayloadLocked(indexing, 0);
            if (!indexing)
            {
                _cachedPayloadJson = json;
                _cachedFrameCount = _frames.Count;
                _cachedTotalDirs = _totalTurnDirsFound;
            }
            return json;
        }
    }

    public void TriggerIncrementalIndexIfNeeded(bool backgroundOnly = false)
    {
        if (Volatile.Read(ref _isIndexingFlag) == 1)
            return;

        double minScanSec = backgroundOnly ? 5.0 : 2.5;
        if ((DateTimeOffset.UtcNow - _lastDirScanUtc).TotalSeconds < minScanSec)
            return;

        string turnsRoot = Path.Combine(_runDir, "turns");
        if (!Directory.Exists(turnsRoot) || (File.GetAttributes(turnsRoot) & FileAttributes.ReparsePoint) != 0)
            return;

        _lastDirScanUtc = DateTimeOffset.UtcNow;

        if (backgroundOnly)
        {
            if (Interlocked.CompareExchange(ref _isIndexingFlag, 1, 0) != 0)
                return;

            _ = Task.Run(() =>
            {
                try
                {
                    var pendingBg = ScanPendingTurnsLocked(turnsRoot);
                    if (pendingBg.Count > 0) IndexBatch(pendingBg);
                }
                catch (Exception ex)
                {
                    RecordIndexError("background", ex);
                }
                finally
                {
                    Volatile.Write(ref _isIndexingFlag, 0);
                }
            });
            return;
        }

        var pending = ScanPendingTurnsLocked(turnsRoot);
        if (pending.Count == 0)
            return;

        if (Interlocked.CompareExchange(ref _isIndexingFlag, 1, 0) != 0)
            return;

        // If only a few brand-new turns arrived (incremental live update), parse synchronously in <20ms!
        if (pending.Count <= 3)
        {
            try
            {
                IndexBatch(pending);
            }
            finally
            {
                Volatile.Write(ref _isIndexingFlag, 0);
            }
            return;
        }

        // Large initial backfill (e.g. 350 turns): run parallel non-blocking warm-up across CPU cores!
        _ = Task.Run(() =>
        {
            try
            {
                IndexBatch(pending);
            }
            finally
            {
                Volatile.Write(ref _isIndexingFlag, 0);
            }
        });
    }

    private List<(int TurnNum, string Key, string GzPath)> ScanPendingTurnsLocked(string turnsRoot)
    {
        var pending = new List<(int, string, string)>();
        lock (_sync)
        {
            var dirs = new DirectoryInfo(turnsRoot)
                .GetDirectories("turn_*")
                .Where(d => (d.Attributes & FileAttributes.ReparsePoint) == 0)
                .OrderBy(d => LiveTelemetryService.ParseTurnDirNumber(d.Name))
                .ThenBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            int totalCount = 0;
            foreach (var d in dirs)
            {
                string gzPath = Path.Combine(d.FullName, "god_view_summary.json.gz");
                if (!File.Exists(gzPath) || (File.GetAttributes(gzPath) & FileAttributes.ReparsePoint) != 0) continue;
                totalCount++;
                if (!_indexedTurnKeys.Contains(d.Name))
                {
                    int tNum = 0;
                    if (d.Name.Length > 5)
                        int.TryParse(d.Name.AsSpan(5), out tNum);
                    pending.Add((tNum, d.Name, gzPath));
                }
            }
            _totalTurnDirsFound = totalCount;
        }
        return pending;
    }

    private void IndexBatch(List<(int TurnNum, string Key, string GzPath)> pending)
    {
        var parsed = new ConcurrentBag<(string Key, CompactTurnFrame Frame)>();
        var opts = new ParallelOptions
        {
            MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount, 2, 8)
        };

        Parallel.ForEach(pending, opts, item =>
        {
            try
            {
                var frame = ParseCompactFrameFromGz(item.GzPath, item.TurnNum);
                if (frame != null)
                    parsed.Add((item.Key, frame));
            }
            catch (IOException ex)
            {
                // Transient write-in-progress files will retry on next scan; still count for health visibility.
                RecordIndexError(item.Key, ex, transientIo: true);
            }
            catch (Exception ex)
            {
                RecordIndexError(item.Key, ex);
            }
        });

        lock (_sync)
        {
            foreach (var (key, frame) in parsed)
            {
                _indexedTurnKeys.Add(key);
                _frames[frame.Turn] = frame;
            }
            _cachedPayloadJson = null;
        }
    }

    private string SerializeCompactPayloadLocked(bool indexing, int afterTurn = 0)
    {
        var defDict = new Dictionary<string, int>(StringComparer.Ordinal);
        var defs = new List<string>();
        var nameDict = new Dictionary<string, int>(StringComparer.Ordinal);
        var names = new List<string>();

        int InternDef(string s)
        {
            s ??= "";
            if (!defDict.TryGetValue(s, out int id))
            {
                id = defs.Count;
                defDict[s] = id;
                defs.Add(s);
            }
            return id;
        }

        int InternName(string s)
        {
            s ??= "";
            if (!nameDict.TryGetValue(s, out int id))
            {
                id = names.Count;
                nameDict[s] = id;
                names.Add(s);
            }
            return id;
        }

        var compactFrames = new List<object>(afterTurn > 0 ? 8 : _frames.Count);
        foreach (var f in _frames.Values)
        {
            if (afterTurn > 0 && f.Turn <= afterTurn)
                continue;
            var emps = new List<object>(f.Empires.Count);
            foreach (var e in f.Empires.Values.OrderByDescending(x => x.Fame).ThenBy(x => x.EmpireIndex))
            {
                emps.Add(new object?[]
                {
                    e.EmpireIndex,
                    InternName(e.FactionName),
                    InternName(e.PersonaName),
                    InternName(e.PrimaryColor),
                    InternName(e.Affinity),
                    e.EraIndex,
                    ObservedValue.Rounded(e.Fame, 1),
                    e.CityCount,
                    e.CityCap,
                    e.TerritoryCount,
                    e.ArmyCount,
                    ObservedValue.Rounded(e.CombatStrength, 0),
                    ObservedValue.Rounded(e.MoneyStock, 0),
                    ObservedValue.Rounded(e.MoneyNet, 1),
                    ObservedValue.Rounded(e.InfluenceStock, 0),
                    ObservedValue.Rounded(e.InfluenceNet, 1),
                    ObservedValue.Rounded(e.ResearchNet, 1),
                    ObservedValue.Rounded(e.Stability, 0),
                    e.EraStarsCount,
                    e.EraStarsRequired,
                    e.FameRank
                });
            }

            var terrs = new List<int[]>(f.Territories.Count);
            foreach (var t in f.Territories)
            {
                terrs.Add(new[] { t.TerritoryIndex, t.OwnerEmpireIndex, t.IsCity ? 1 : 0 });
            }

            var setts = new List<object[]>(f.Settlements.Count);
            foreach (var s in f.Settlements)
            {
                setts.Add(new object[]
                {
                    s.EmpireIndex, s.Col, s.Row, s.IsCity ? 1 : 0, s.IsCapital ? 1 : 0,
                    Math.Round(s.Population, 0), InternName(s.Name)
                });
            }

            var dists = new List<int[]>(f.Districts.Count);
            foreach (var d in f.Districts)
            {
                dists.Add(new[]
                {
                    d.Col, d.Row, d.EmpireIndex, InternDef(d.DefinitionName), InternName(d.LocalizedName), d.IsAdmin ? 1 : 0
                });
            }

            var armies = new List<int?[]>(f.Armies.Count);
            foreach (var a in f.Armies)
            {
                armies.Add(new int?[] { a.EmpireIndex, a.Col, a.Row, (int)Math.Round(a.Strength), a.UnitCount });
            }

            compactFrames.Add(new
            {
                t = f.Turn,
                e = emps,
                r = terrs,
                s = setts,
                d = dists,
                a = armies
            });
        }

        return JsonSerializer.Serialize(new
        {
            runId = _runId,
            incremental = afterTurn > 0,
            afterTurn,
            indexing,
            indexErrorCount = Volatile.Read(ref _indexErrorCount),
            transientIoErrorCount = Volatile.Read(ref _transientIoErrorCount),
            lastIndexError = Volatile.Read(ref _lastIndexError),
            readyCount = _frames.Count,
            totalCount = Math.Max(_totalTurnDirsFound, _frames.Count),
            minTurn = _frames.Count > 0 ? _frames.Keys.First() : 0,
            maxTurn = _frames.Count > 0 ? _frames.Keys.Last() : 0,
            defs,
            names,
            frames = compactFrames
        });
    }

    private static CompactTurnFrame? ParseCompactFrameFromGz(string gzPath, int fallbackTurn)
    {
        byte[] utf8Bytes = LiveTelemetryService.ReadGzipFileBytesBounded(gzPath, LiveTelemetryService.MaxGzipSummaryBytes);

        var reader = new Utf8JsonReader(utf8Bytes, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip });
        var frame = new CompactTurnFrame { Turn = fallbackTurn };
        var cityOwnedTerrs = new HashSet<int>();

        if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
            return null;

        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndObject)
                break;
            if (reader.TokenType != JsonTokenType.PropertyName)
                continue;

            if (reader.ValueTextEquals("Overview") || reader.ValueTextEquals("overview"))
            {
                reader.Read();
                ReadOverview(ref reader, frame);
            }
            else if (reader.ValueTextEquals("AllTerritories") || reader.ValueTextEquals("allTerritories"))
            {
                reader.Read();
                ReadAllTerritories(ref reader, frame);
            }
            else if (reader.ValueTextEquals("MajorEmpireViews") || reader.ValueTextEquals("majorEmpireViews"))
            {
                reader.Read();
                ReadMajorEmpireViews(ref reader, frame, cityOwnedTerrs);
            }
            else
            {
                reader.Read();
                reader.Skip();
            }
        }

        // Cross-check: any territory hosting a City main center is definitively City-owned
        if (cityOwnedTerrs.Count > 0)
        {
            for (int i = 0; i < frame.Territories.Count; i++)
            {
                var t = frame.Territories[i];
                if (!t.IsCity && cityOwnedTerrs.Contains(t.TerritoryIndex))
                    frame.Territories[i] = t with { IsCity = true };
            }
        }

        return frame.Turn > 0 ? frame : null;
    }

    private static void ReadOverview(ref Utf8JsonReader reader, CompactTurnFrame frame)
    {
        if (reader.TokenType != JsonTokenType.StartObject) { reader.Skip(); return; }
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            if (reader.TokenType != JsonTokenType.PropertyName) continue;
            if (reader.ValueTextEquals("Turn") || reader.ValueTextEquals("turn"))
            {
                reader.Read();
                int t = ReadIntSafe(ref reader, frame.Turn);
                if (t > 0) frame.Turn = t;
            }
            else if (reader.ValueTextEquals("MajorEmpires") || reader.ValueTextEquals("majorEmpires"))
            {
                reader.Read();
                if (reader.TokenType != JsonTokenType.StartArray) { reader.Skip(); continue; }
                while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                {
                    if (reader.TokenType != JsonTokenType.StartObject) { reader.Skip(); continue; }
                    var emp = new CompactEmpireState { EmpireIndex = -1 };
                    while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                    {
                        if (reader.TokenType != JsonTokenType.PropertyName) continue;
                        if (reader.ValueTextEquals("EmpireIndex") || reader.ValueTextEquals("empireIndex")) { reader.Read(); if (ObservedValue.Count(ref reader) is int parsedEmpIdx) emp.EmpireIndex = parsedEmpIdx; }
                        else if (reader.ValueTextEquals("EmpireName") || reader.ValueTextEquals("empireName")) { reader.Read(); string s = ReadStrSafe(ref reader); if (string.IsNullOrEmpty(emp.FactionName)) emp.FactionName = s; }
                        else if (reader.ValueTextEquals("CurrentFactionLocalizedName") || reader.ValueTextEquals("currentFactionLocalizedName")) { reader.Read(); string s = ReadStrSafe(ref reader); if (!string.IsNullOrWhiteSpace(s)) emp.FactionName = s; }
                        else if (reader.ValueTextEquals("PersonaName") || reader.ValueTextEquals("personaName")) { reader.Read(); emp.PersonaName = ReadStrSafe(ref reader); }
                        else if (reader.ValueTextEquals("AffinityOrientation") || reader.ValueTextEquals("affinityOrientation")) { reader.Read(); emp.Affinity = ReadStrSafe(ref reader); }
                        else if (reader.ValueTextEquals("EraIndex") || reader.ValueTextEquals("eraIndex")) { reader.Read(); emp.EraIndex = ObservedValue.Count(ref reader); }
                        else if (reader.ValueTextEquals("FameRank") || reader.ValueTextEquals("fameRank")) { reader.Read(); emp.FameRank = ObservedValue.Count(ref reader); }
                        else if (reader.ValueTextEquals("Fame") || reader.ValueTextEquals("fame")) { reader.Read(); emp.Fame = ObservedValue.Number(ref reader); }
                        else if (reader.ValueTextEquals("CityCount") || reader.ValueTextEquals("cityCount")) { reader.Read(); emp.CityCount = ObservedValue.Count(ref reader); }
                        else if (reader.ValueTextEquals("CityCap") || reader.ValueTextEquals("cityCap")) { reader.Read(); emp.CityCap = ObservedValue.Count(ref reader); }
                        else if (reader.ValueTextEquals("TerritoryCount") || reader.ValueTextEquals("territoryCount")) { reader.Read(); emp.TerritoryCount = ReadIntSafe(ref reader, 0); }
                        else if (reader.ValueTextEquals("ArmyCount") || reader.ValueTextEquals("armyCount")) { reader.Read(); emp.ArmyCount = ReadIntSafe(ref reader, 0); }
                        else if (reader.ValueTextEquals("CombatStrength") || reader.ValueTextEquals("combatStrength")) { reader.Read(); emp.CombatStrength = ObservedValue.Number(ref reader); }
                        else if (reader.ValueTextEquals("MoneyStock") || reader.ValueTextEquals("moneyStock")) { reader.Read(); emp.MoneyStock = ObservedValue.Number(ref reader); }
                        else if (reader.ValueTextEquals("MoneyNet") || reader.ValueTextEquals("moneyNet")) { reader.Read(); emp.MoneyNet = ObservedValue.Number(ref reader); }
                        else if (reader.ValueTextEquals("InfluenceStock") || reader.ValueTextEquals("influenceStock")) { reader.Read(); emp.InfluenceStock = ObservedValue.Number(ref reader); }
                        else if (reader.ValueTextEquals("InfluenceNet") || reader.ValueTextEquals("influenceNet")) { reader.Read(); emp.InfluenceNet = ObservedValue.Number(ref reader); }
                        else if (reader.ValueTextEquals("ResearchNet") || reader.ValueTextEquals("researchNet")) { reader.Read(); emp.ResearchNet = ObservedValue.Number(ref reader); }
                        else if (reader.ValueTextEquals("Stability") || reader.ValueTextEquals("stability")) { reader.Read(); emp.Stability = ObservedValue.Number(ref reader); }
                        else if (reader.ValueTextEquals("EraStarsCount") || reader.ValueTextEquals("eraStarsCount")) { reader.Read(); emp.EraStarsCount = ObservedValue.Count(ref reader); }
                        else if (reader.ValueTextEquals("EraStarsRequired") || reader.ValueTextEquals("eraStarsRequired")) { reader.Read(); emp.EraStarsRequired = ObservedValue.Count(ref reader); }
                        else { reader.Read(); reader.Skip(); }
                    }
                    if (emp.EmpireIndex >= 0) frame.Empires[emp.EmpireIndex] = emp;
                }
            }
            else
            {
                reader.Read();
                reader.Skip();
            }
        }
    }

    private static void ReadAllTerritories(ref Utf8JsonReader reader, CompactTurnFrame frame)
    {
        if (reader.TokenType != JsonTokenType.StartArray) { reader.Skip(); return; }
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            if (reader.TokenType != JsonTokenType.StartObject) { reader.Skip(); continue; }
            int tIdx = -1, owner = -1;
            string status = "";
            bool isOwnedByCity = false;

            while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
            {
                if (reader.TokenType != JsonTokenType.PropertyName) continue;
                if (reader.ValueTextEquals("TerritoryIndex") || reader.ValueTextEquals("territoryIndex")) { reader.Read(); tIdx = ReadIntSafe(ref reader, -1); }
                else if (reader.ValueTextEquals("OwnerEmpireIndex") || reader.ValueTextEquals("ownerEmpireIndex")) { reader.Read(); owner = ReadIntSafe(ref reader, -1); }
                else if (reader.ValueTextEquals("SettlementStatus") || reader.ValueTextEquals("settlementStatus")) { reader.Read(); status = ReadStrSafe(ref reader); }
                else if (reader.ValueTextEquals("IsOwnedByCity") || reader.ValueTextEquals("isOwnedByCity")) { reader.Read(); isOwnedByCity = ReadBoolSafe(ref reader, false); }
                else { reader.Read(); reader.Skip(); }
            }

            if (tIdx >= 0 && owner >= 0)
            {
                bool isCity = string.Equals(status, "City", StringComparison.OrdinalIgnoreCase) || isOwnedByCity;
                frame.Territories.Add(new CompactTerritoryState(tIdx, owner, isCity));
            }
        }
    }

    private static void ReadMajorEmpireViews(ref Utf8JsonReader reader, CompactTurnFrame frame, HashSet<int> cityOwnedTerrs)
    {
        if (reader.TokenType != JsonTokenType.StartArray) { reader.Skip(); return; }
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            if (reader.TokenType != JsonTokenType.StartObject) { reader.Skip(); continue; }
            int empIdx = -1;
            string primaryColor = "";
            string metaName = "";
            string metaPersona = "";
            int? metaEra = null;
            double? metaFame = null;
            var localSettlements = new List<CompactSettlementState>();
            var localDistricts = new List<CompactDistrictState>();
            var localArmies = new List<CompactArmyState>();

            while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
            {
                if (reader.TokenType != JsonTokenType.PropertyName) continue;
                if (reader.ValueTextEquals("Meta") || reader.ValueTextEquals("meta"))
                {
                    reader.Read();
                    if (reader.TokenType != JsonTokenType.StartObject) { reader.Skip(); continue; }
                    while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                    {
                        if (reader.TokenType != JsonTokenType.PropertyName) continue;
                        if (reader.ValueTextEquals("EmpireIndex") || reader.ValueTextEquals("empireIndex")) { reader.Read(); empIdx = ReadIntSafe(ref reader, -1); }
                        else if (reader.ValueTextEquals("PrimaryColor") || reader.ValueTextEquals("primaryColor")) { reader.Read(); primaryColor = ReadStrSafe(ref reader).Trim().TrimStart('#').ToUpperInvariant(); }
                        else if (reader.ValueTextEquals("EmpireName") || reader.ValueTextEquals("empireName")) { reader.Read(); metaName = ReadStrSafe(ref reader); }
                        else if (reader.ValueTextEquals("PersonaName") || reader.ValueTextEquals("personaName")) { reader.Read(); metaPersona = ReadStrSafe(ref reader); }
                        else if (reader.ValueTextEquals("EraIndex") || reader.ValueTextEquals("eraIndex")) { reader.Read(); metaEra = ObservedValue.Count(ref reader); }
                        else if (reader.ValueTextEquals("OwnFame") || reader.ValueTextEquals("ownFame")) { reader.Read(); metaFame = ObservedValue.Number(ref reader); }
                        else if (reader.ValueTextEquals("Turn") || reader.ValueTextEquals("turn")) { reader.Read(); int t = ReadIntSafe(ref reader, 0); if (t > 0 && frame.Turn <= 0) frame.Turn = t; }
                        else { reader.Read(); reader.Skip(); }
                    }
                }
                else if (reader.ValueTextEquals("Settlements") || reader.ValueTextEquals("settlements"))
                {
                    reader.Read();
                    ReadSettlements(ref reader, localSettlements, localDistricts, cityOwnedTerrs);
                }
                else if (reader.ValueTextEquals("Military") || reader.ValueTextEquals("military"))
                {
                    reader.Read();
                    ReadMilitary(ref reader, localArmies);
                }
                else
                {
                    reader.Read();
                    reader.Skip();
                }
            }

            if (empIdx < 0) continue;

            if (!frame.Empires.TryGetValue(empIdx, out var empState))
            {
                empState = new CompactEmpireState
                {
                    EmpireIndex = empIdx,
                    FactionName = metaName,
                    PersonaName = metaPersona,
                    EraIndex = metaEra,
                    Fame = metaFame
                };
                frame.Empires[empIdx] = empState;
            }
            if (primaryColor.Length == 6)
                empState.PrimaryColor = "#" + primaryColor;
            if (string.IsNullOrWhiteSpace(empState.FactionName) && !string.IsNullOrWhiteSpace(metaName))
                empState.FactionName = metaName;

            foreach (var s in localSettlements)
                frame.Settlements.Add(s with { EmpireIndex = empIdx });
            foreach (var d in localDistricts)
                frame.Districts.Add(d with { EmpireIndex = empIdx });
            foreach (var a in localArmies)
                frame.Armies.Add(a with { EmpireIndex = empIdx });
        }
    }

    private static void ReadSettlements(
        ref Utf8JsonReader reader,
        List<CompactSettlementState> settlements,
        List<CompactDistrictState> districts,
        HashSet<int> cityOwnedTerrs)
    {
        if (reader.TokenType != JsonTokenType.StartArray) { reader.Skip(); return; }
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            if (reader.TokenType != JsonTokenType.StartObject) { reader.Skip(); continue; }
            int col = -1, row = -1, mainTerr = -1;
            string name = "", status = "";
            bool isCap = false;
            double pop = 0;

            while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
            {
                if (reader.TokenType != JsonTokenType.PropertyName) continue;
                if (reader.ValueTextEquals("Column") || reader.ValueTextEquals("column")) { reader.Read(); col = ReadIntSafe(ref reader, -1); }
                else if (reader.ValueTextEquals("Row") || reader.ValueTextEquals("row")) { reader.Read(); row = ReadIntSafe(ref reader, -1); }
                else if (reader.ValueTextEquals("Name") || reader.ValueTextEquals("name")) { reader.Read(); name = ReadStrSafe(ref reader); }
                else if (reader.ValueTextEquals("Status") || reader.ValueTextEquals("status")) { reader.Read(); status = ReadStrSafe(ref reader); }
                else if (reader.ValueTextEquals("IsCapital") || reader.ValueTextEquals("isCapital")) { reader.Read(); isCap = ReadBoolSafe(ref reader, false); }
                else if (reader.ValueTextEquals("Population") || reader.ValueTextEquals("population")) { reader.Read(); pop = ReadDoubleSafe(ref reader, 0); }
                else if (reader.ValueTextEquals("MainTerritoryIndex") || reader.ValueTextEquals("mainTerritoryIndex")) { reader.Read(); mainTerr = ReadIntSafe(ref reader, -1); }
                else if (reader.ValueTextEquals("Districts") || reader.ValueTextEquals("districts"))
                {
                    reader.Read();
                    ReadDistricts(ref reader, districts);
                }
                else
                {
                    reader.Read();
                    reader.Skip();
                }
            }

            bool isCity = string.Equals(status, "City", StringComparison.OrdinalIgnoreCase);
            if (isCity && mainTerr >= 0) cityOwnedTerrs.Add(mainTerr);
            if (col >= 0 && row >= 0)
                settlements.Add(new CompactSettlementState(0, col, row, isCity, isCap, pop, name));
        }
    }

    private static void ReadDistricts(ref Utf8JsonReader reader, List<CompactDistrictState> districts)
    {
        if (reader.TokenType != JsonTokenType.StartArray) { reader.Skip(); return; }
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            if (reader.TokenType != JsonTokenType.StartObject) { reader.Skip(); continue; }
            int col = -1, row = -1;
            string dType = "", dDef = "", dLoc = "";
            bool isAdmin = false;

            while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
            {
                if (reader.TokenType != JsonTokenType.PropertyName) continue;
                if (reader.ValueTextEquals("Column") || reader.ValueTextEquals("column")) { reader.Read(); col = ReadIntSafe(ref reader, -1); }
                else if (reader.ValueTextEquals("Row") || reader.ValueTextEquals("row")) { reader.Read(); row = ReadIntSafe(ref reader, -1); }
                else if (reader.ValueTextEquals("DistrictType") || reader.ValueTextEquals("districtType")) { reader.Read(); dType = ReadStrSafe(ref reader); }
                else if (reader.ValueTextEquals("DefinitionName") || reader.ValueTextEquals("definitionName")) { reader.Read(); dDef = ReadStrSafe(ref reader); }
                else if (reader.ValueTextEquals("LocalizedName") || reader.ValueTextEquals("localizedName")) { reader.Read(); dLoc = ReadStrSafe(ref reader); }
                else if (reader.ValueTextEquals("IsAdministrative") || reader.ValueTextEquals("isAdministrative")) { reader.Read(); isAdmin = ReadBoolSafe(ref reader, false); }
                else { reader.Read(); reader.Skip(); }
            }

            bool isExp = string.Equals(dType, "Exploitation", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(dDef, "Exploitation", StringComparison.OrdinalIgnoreCase);
            if (!isExp && col >= 0 && row >= 0)
            {
                districts.Add(new CompactDistrictState(col, row, 0, dDef, string.IsNullOrEmpty(dLoc) ? dDef : dLoc, isAdmin));
            }
        }
    }

    private static void ReadMilitary(ref Utf8JsonReader reader, List<CompactArmyState> armies)
    {
        if (reader.TokenType != JsonTokenType.StartObject) { reader.Skip(); return; }
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            if (reader.TokenType != JsonTokenType.PropertyName) continue;
            if (reader.ValueTextEquals("OwnArmies") || reader.ValueTextEquals("ownArmies"))
            {
                reader.Read();
                if (reader.TokenType != JsonTokenType.StartArray) { reader.Skip(); continue; }
                while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                {
                    if (reader.TokenType != JsonTokenType.StartObject) { reader.Skip(); continue; }
                    int col = -1, row = -1;
                    int? units = null;
                    double str = 0;
                    while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                    {
                        if (reader.TokenType != JsonTokenType.PropertyName) continue;
                        if (reader.ValueTextEquals("Column") || reader.ValueTextEquals("column")) { reader.Read(); col = ReadIntSafe(ref reader, -1); }
                        else if (reader.ValueTextEquals("Row") || reader.ValueTextEquals("row")) { reader.Read(); row = ReadIntSafe(ref reader, -1); }
                        else if (reader.ValueTextEquals("CombatStrength") || reader.ValueTextEquals("combatStrength")) { reader.Read(); str = ReadDoubleSafe(ref reader, 0); }
                        else if (reader.ValueTextEquals("Units") || reader.ValueTextEquals("units"))
                        {
                            reader.Read();
                            if (reader.TokenType == JsonTokenType.StartArray)
                            {
                                int cnt = 0;
                                while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                                {
                                    cnt++;
                                    reader.Skip();
                                }
                                units = cnt;
                            }
                            else reader.Skip();
                        }
                        else { reader.Read(); reader.Skip(); }
                    }
                    if (col >= 0 && row >= 0)
                        armies.Add(new CompactArmyState(0, col, row, str, units));
                }
            }
            else
            {
                reader.Read();
                reader.Skip();
            }
        }
    }

    private static string ReadStrSafe(ref Utf8JsonReader r)
    {
        if (r.TokenType == JsonTokenType.String) return r.GetString() ?? "";
        if (r.TokenType == JsonTokenType.Null) return "";
        if (r.TokenType == JsonTokenType.Number) return r.GetDouble().ToString();
        if (r.TokenType == JsonTokenType.True) return "true";
        if (r.TokenType == JsonTokenType.False) return "false";
        r.Skip();
        return "";
    }

    private static int ReadIntSafe(ref Utf8JsonReader r, int fallback)
    {
        if (r.TokenType == JsonTokenType.Number)
        {
            if (r.TryGetInt32(out int i)) return i;
            if (r.TryGetDouble(out double d)) return (int)Math.Round(d);
        }
        if (r.TokenType != JsonTokenType.Null && r.TokenType != JsonTokenType.String &&
            r.TokenType != JsonTokenType.True && r.TokenType != JsonTokenType.False)
            r.Skip();
        return fallback;
    }

    private static double ReadDoubleSafe(ref Utf8JsonReader r, double fallback)
    {
        if (r.TokenType == JsonTokenType.Number && r.TryGetDouble(out double d)) return d;
        if (r.TokenType != JsonTokenType.Null && r.TokenType != JsonTokenType.String &&
            r.TokenType != JsonTokenType.True && r.TokenType != JsonTokenType.False)
            r.Skip();
        return fallback;
    }

    private static bool ReadBoolSafe(ref Utf8JsonReader r, bool fallback)
    {
        if (r.TokenType == JsonTokenType.True) return true;
        if (r.TokenType == JsonTokenType.False) return false;
        if (r.TokenType != JsonTokenType.Null && r.TokenType != JsonTokenType.String &&
            r.TokenType != JsonTokenType.Number)
            r.Skip();
        return fallback;
    }

    private sealed class CompactTurnFrame
    {
        public int Turn { get; set; }
        public Dictionary<int, CompactEmpireState> Empires { get; } = new();
        public List<CompactTerritoryState> Territories { get; } = new();
        public List<CompactSettlementState> Settlements { get; } = new();
        public List<CompactDistrictState> Districts { get; } = new();
        public List<CompactArmyState> Armies { get; } = new();
    }

    private sealed class CompactEmpireState
    {
        public int EmpireIndex { get; set; }
        public string FactionName { get; set; } = "";
        public string PersonaName { get; set; } = "";
        public string PrimaryColor { get; set; } = "";
        public string Affinity { get; set; } = "";
        public int? EraIndex { get; set; }
        public double? Fame { get; set; }
        public int? CityCount { get; set; }
        public int? CityCap { get; set; }
        public int TerritoryCount { get; set; }
        public int ArmyCount { get; set; }
        public double? CombatStrength { get; set; }
        public double? MoneyStock { get; set; }
        public double? MoneyNet { get; set; }
        public double? InfluenceStock { get; set; }
        public double? InfluenceNet { get; set; }
        public double? ResearchNet { get; set; }
        public double? Stability { get; set; }
        public int? EraStarsCount { get; set; }
        public int? EraStarsRequired { get; set; }
        public int? FameRank { get; set; }
    }

    private readonly record struct CompactTerritoryState(int TerritoryIndex, int OwnerEmpireIndex, bool IsCity);
    private readonly record struct CompactSettlementState(int EmpireIndex, int Col, int Row, bool IsCity, bool IsCapital, double Population, string Name);
    private readonly record struct CompactDistrictState(int Col, int Row, int EmpireIndex, string DefinitionName, string LocalizedName, bool IsAdmin);
    private readonly record struct CompactArmyState(int EmpireIndex, int Col, int Row, double Strength, int? UnitCount);
}
