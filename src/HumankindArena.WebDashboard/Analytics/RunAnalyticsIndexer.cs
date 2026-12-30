using System.Collections.Concurrent;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace HumankindArena.WebDashboard;

/// <summary>
/// High-precision streaming analytics & causal attribution engine.
/// Produces:
///  1. Per-turn multi-empire metrics + observed changes in purchases, construction, trade, technology, civics and wonders
///  2. Complete T1..Now Religion history (including #0 Animism & preserved historical founders even after State Atheism dissolution)
///  3. Cross-empire civics comparison + 4-axis Ideology summary + Era Lineage
///  4. Clean Bilateral Diplomacy State-Span Gantt ribbons + Cross-Border Trade Flow & Grievance Matrix
/// </summary>
internal sealed partial class RunAnalyticsIndexer
{
    private readonly string _runId;
    private readonly string _runDir;
    private readonly object _sync = new();

    private readonly SortedDictionary<int, TurnAnalyticsSnapshot> _turnSnapshots = new();
    private readonly HashSet<string> _indexedTurnKeys = new(StringComparer.OrdinalIgnoreCase);

    private int _totalTurnDirsFound;
    private int _isIndexingFlag;
    private long _lastToolCallsOffset;
    private int _toolActionVersion;
    private List<CausalToolAction> _cachedToolActions = new();
    private Dictionary<(int Turn, int EmpireIndex), (int ToolErrorCount, int TimeoutCount)> _toolErrorsByTurnEmp = new();
    private string? _cachedPayloadJson;
    private int _cachedSnapCount = -1;
    private int _cachedTotalDirs = -1;
    private int _cachedToolVersion = -1;
    private DateTimeOffset _lastDirScanUtc = DateTimeOffset.MinValue;
    private int _indexErrorCount;
    private string? _lastIndexError;

    public int IndexErrorCount => Volatile.Read(ref _indexErrorCount);
    public string? LastIndexError => Volatile.Read(ref _lastIndexError);

    private void RecordAnalyticsError(string site, Exception ex)
    {
        int count = Interlocked.Increment(ref _indexErrorCount);
        Volatile.Write(ref _lastIndexError, $"{site}:{ex.GetType().Name}");
        if (count <= 5 || count % 50 == 0)
            Console.Error.WriteLine($"[AnalyticsIndexer:{_runId}] {site} error #{count}: {ex.GetType().Name}");
    }

    private static readonly HashSet<string> HighSignalTools = new(StringComparer.OrdinalIgnoreCase)
    {
        "city_buyout", "trade_buy", "enact_civic", "repeal_civic",
        "pick_tenet", "adopt_religion", "advance_era", "claim_wonder",
        "diplomacy", "grievance", "use_affinity", "found_outpost",
        "upgrade_outpost", "attach_outpost", "detach_territory",
        "city_admin", "resolve_event", "develop_deposit", "attack", "siege_command"
    };

    private static readonly Dictionary<string, string> TenetNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ReligionTenet_Animist"] = "Animism (initial)",
        ["ReligionTenet_Atheist"] = "State Atheism",
        ["ReligionTenet_MinorFaction"] = "City-state faith",
        ["ReligionTenet_Tier0_Tenet01"] = "Polytheism (T0)",
        ["ReligionTenet_Tier0_Tenet02"] = "Shamanism (T0)",
        ["ReligionTenet_Tier1_Tenet01"] = "Rites of Plenty (T1)",
        ["ReligionTenet_Tier1_Tenet02"] = "Honor the Ancestors (T1)",
        ["ReligionTenet_Tier1_Tenet03"] = "Ascetic Meditation (T1)",
        ["ReligionTenet_Tier1_Tenet04"] = "Pilgrimage (T1)",
        ["ReligionTenet_Tier1_Tenet05"] = "Valor (T1)",
        ["ReligionTenet_Tier1_Tenet06"] = "Learning (T1)",
        ["ReligionTenet_Tier1_Tenet07"] = "Revere Nature (T1)",
        ["ReligionTenet_Tier1_Tenet08"] = "Diligent Craft (T1)",
        ["ReligionTenet_Tier2_Tenet01"] = "Charity (T2)",
        ["ReligionTenet_Tier2_Tenet02"] = "Religious Hierarchy (T2)",
        ["ReligionTenet_Tier2_Tenet03"] = "Divine Rule (T2)",
        ["ReligionTenet_Tier2_Tenet04"] = "Codified Law (T2)",
        ["ReligionTenet_Tier2_Tenet05"] = "Pursuit of Knowledge (T2)",
        ["ReligionTenet_Tier2_Tenet06"] = "Inclusiveness (T2)",
        ["ReligionTenet_Tier2_Tenet07"] = "Missions Abroad (T2)",
        ["ReligionTenet_Tier2_Tenet08"] = "Sacred Rites (T2)",
        ["ReligionTenet_Tier3_Tenet01"] = "Universal Charity (T3)",
        ["ReligionTenet_Tier3_Tenet02"] = "Enlightenment (T3)",
        ["ReligionTenet_Tier3_Tenet03"] = "Religious Zeal (T3)",
        ["ReligionTenet_Tier3_Tenet04"] = "Divine Mandate (T3)",
        ["ReligionTenet_Tier3_Tenet05"] = "Scientific Reason (T3)",
        ["ReligionTenet_Tier3_Tenet06"] = "Great Works (T3)",
        ["ReligionTenet_Tier4_Tenet01"] = "Supreme Enlightenment (T4)",
        ["ReligionTenet_Tier4_Tenet02"] = "Divine Glory (T4)",
        ["ReligionTenet_Tier4_Tenet03"] = "World Unity (T4)",
        ["ReligionTenet_Tier4_Tenet04"] = "Eternal Scripture (T4)"
    };

    private static readonly Dictionary<string, string> CivicTitleNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Civics_Army01"] = "Army organization",
        ["Civics_Army02"] = "Independent peoples",
        ["Civics_Culture01"] = "Cultural heritage",
        ["Civics_Culture02"] = "Language and writing",
        ["Civics_Culture03"] = "Artistic expression",
        ["Civics_Culture04"] = "The press",
        ["Civics_Economy01"] = "Core values",
        ["Civics_Economy02"] = "Land ownership",
        ["Civics_Economy03"] = "Authority of knowledge",
        ["Civics_Economy04"] = "Trade policy",
        ["Civics_Economy05"] = "Labor",
        ["Civics_Government01"] = "Founding myths",
        ["Civics_Government02"] = "Leadership",
        ["Civics_Government03"] = "Centralization",
        ["Civics_Government04"] = "Political authority",
        ["Civics_Government05"] = "Constitution",
        ["Civics_Justice01"] = "Foundations of law",
        ["Civics_Justice02"] = "Punishment",
        ["Civics_Justice03"] = "Judicial independence",
        ["Civics_Religion01"] = "Religious rites",
        ["Civics_Religion02"] = "Religious tolerance",
        ["Civics_Religion03"] = "Religious influence",
        ["Civics_Religion04"] = "Religious minorities",
        ["Civics_Religion05"] = "Views on science",
        ["Civics_Religion06"] = "Secularism and atheism",
        ["Civics_Society01"] = "Slavery",
        ["Civics_Society02"] = "Colonial administration",
        ["Civics_Society03"] = "Citizenship",
        ["Civics_Society04"] = "Social classes"
    };

    private static readonly Dictionary<string, string> CivicChoiceNames = new[]
    {
        "Conscripts", "Professional Soldiers", "Mercenary Armies", "Fellow Peoples",
        "Censored Arts", "Free Arts", "Freedom of Speech", "Propaganda",
        "Public Security", "Public Happiness", "Communal Land", "Inherited Land",
        "Elders' Wisdom", "Foreign Innovations", "Natural Right", "Divine Mandate",
        "Small Council", "Autarch", "Aristocracy", "Monarchy",
        "Customary Laws", "Codified Laws", "Physical Punishment", "Forfeiture",
        "Secularism", "State Atheism", "Criminal Slaves", "War Slaves",
        "Vassal Colonies", "Naturalized Colonies", "Communal Rites", "Personal Rites",
        "Open-Minded", "Religious Hostility", "Taxed Minorities", "Untaxed Minorities",
        "Compatibilism", "Literalism",
    }.ToDictionary(name => name, StringComparer.OrdinalIgnoreCase);

    private static readonly Dictionary<string, string> WonderNames = new[]
    {
        "Hanging Gardens of Babylon", "Pyramid of Giza", "Stonehenge", "Temple of Artemis",
        "Colossus of Rhodes", "Church of Our Lady Mary of Zion", "Lighthouse of Alexandria", "Mausoleum at Halicarnassus",
        "Statue of Zeus", "Angkor Wat", "Forbidden City", "Great Zimbabwe",
        "Notre Dame", "Tōdai-Ji", "Todai-Ji", "Brussels Town Hall",
        "Machu Picchu", "Saint Basil's Cathedral", "Santa Maria del Fiore", "Taj Mahal",
        "Topkapi Palace", "Big Ben", "Eiffel Tower", "Statue of Liberty",
        "Christ the Redeemer", "Empire State Building", "Sydney Opera House",
    }.ToDictionary(name => name, StringComparer.OrdinalIgnoreCase);

    private static readonly Dictionary<string, string> ResourceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Strategic01"] = "Horses", ["Strategic02"] = "Copper", ["Strategic03"] = "Iron", ["Strategic04"] = "Coal",
        ["Strategic05"] = "Saltpeter", ["Strategic06"] = "Oil", ["Strategic07"] = "Aluminum", ["Strategic08"] = "Uranium",
        ["Resource01"] = "Horses", ["Resource02"] = "Copper", ["Resource03"] = "Iron", ["Resource04"] = "Coal",
        ["Resource05"] = "Saltpeter", ["Resource06"] = "Oil", ["Resource07"] = "Aluminum", ["Resource08"] = "Uranium",
        ["Horses"] = "Horses", ["Copper"] = "Copper", ["Iron"] = "Iron", ["Coal"] = "Coal", ["Saltpetre"] = "Saltpeter", ["Oil"] = "Oil", ["Aluminum"] = "Aluminum", ["Uranium"] = "Uranium",
        ["Luxury01"] = "Pearls", ["Luxury02"] = "Ambergris", ["Luxury11"] = "Salt", ["Luxury12"] = "Sage",
        ["Luxury13"] = "Coffee", ["Luxury14"] = "Tea", ["Luxury15"] = "Saffron", ["Luxury16"] = "Dye",
        ["Luxury17"] = "Ebony", ["Luxury18"] = "Marble", ["Luxury19"] = "Obsidian", ["Luxury20"] = "Silk",
        ["Luxury21"] = "Incense", ["Luxury22"] = "Porcelain", ["Luxury23"] = "Pearls", ["Luxury24"] = "Gold",
        ["Luxury25"] = "Gemstones", ["Luxury26"] = "Ambergris", ["Luxury27"] = "Papyrus", ["Luxury28"] = "Lead",
        ["Luxury29"] = "Mercury", ["Luxury30"] = "Silver",
        ["Salt"] = "Salt", ["Sage"] = "Sage", ["Coffee"] = "Coffee", ["Tea"] = "Tea", ["Saffron"] = "Saffron",
        ["Dye"] = "Dye", ["Ebony"] = "Ebony", ["Marble"] = "Marble", ["Obsidian"] = "Obsidian",
        ["Silk"] = "Silk", ["Incense"] = "Incense", ["Porcelain"] = "Porcelain", ["Pearls"] = "Pearls",
        ["Gold"] = "Gold", ["Gemstones"] = "Gemstones", ["Ambergris"] = "Ambergris", ["Papyrus"] = "Papyrus",
        ["Lead"] = "Lead", ["Mercury"] = "Mercury", ["Silver"] = "Silver"
    };

    private static readonly Dictionary<string, string> DiploStateNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Unknown"] = "No contact",
        ["PartialyKnown"] = "Partial contact",
        ["PartiallyKnown"] = "Partial contact",
        ["Peace"] = "Peace",
        ["Peaceful"] = "Peace",
        ["NonAggression"] = "Non-aggression",
        ["Alliance"] = "Alliance",
        ["War"] = "War",
        ["Vassal"] = "Vassal",
        ["Liege"] = "Liege"
    };

    private static readonly Dictionary<string, string> AgreementNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["OpenBorder"] = "Open borders",
        ["OpenBorders"] = "Open borders",
        ["NonAggression"] = "Non-aggression",
        ["NonAggressionPact"] = "Non-aggression",
        ["AllResourceTrade"] = "All-resource trade",
        ["TradeAllResources"] = "All-resource trade",
        ["LuxuryTrade"] = "Luxury trade",
        ["TradeLuxuries"] = "Luxury trade",
        ["StrategicTrade"] = "Strategic trade",
        ["TradeStrategics"] = "Strategic trade",
        ["ShareMaps"] = "Share maps",
        ["FreeTrade"] = "Free trade",
        ["CulturalAgreement"] = "Cultural agreement",
        ["ScientificAgreement"] = "Scientific agreement",
        ["ShareStealthOperation"] = "Intelligence sharing"
    };

    // High-level diplomatic treaties worth showing as milestone badges (skip low-level engine flags!)
    private static readonly HashSet<string> MajorAgreements = new(StringComparer.OrdinalIgnoreCase)
    {
        "OpenBorder", "OpenBorders", "NonAggression", "NonAggressionPact",
        "AllResourceTrade", "TradeAllResources", "FreeTrade",
        "CulturalAgreement", "ScientificAgreement"
    };

    public RunAnalyticsIndexer(string runId, string runDir)
    {
        _runId = runId;
        _runDir = runDir;
    }

    public string GetAnalyticsJson()
    {
        TriggerIncrementalIndexIfNeeded(backgroundOnly: false);
        RefreshToolActionsIfChanged();

        lock (_sync)
        {
            bool indexing = Volatile.Read(ref _isIndexingFlag) == 1;
            if (_cachedPayloadJson != null &&
                _cachedSnapCount == _turnSnapshots.Count &&
                _cachedTotalDirs == _totalTurnDirsFound &&
                _cachedToolVersion == _toolActionVersion &&
                !indexing)
            {
                return _cachedPayloadJson;
            }

            string json = BuildAndSerializeAnalyticsLocked(indexing);
            if (!indexing)
            {
                _cachedPayloadJson = json;
                _cachedSnapCount = _turnSnapshots.Count;
                _cachedTotalDirs = _totalTurnDirsFound;
                _cachedToolVersion = _toolActionVersion;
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
                    RecordAnalyticsError("background", ex);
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

        if (pending.Count <= 3)
        {
            try { IndexBatch(pending); }
            finally { Volatile.Write(ref _isIndexingFlag, 0); }
            return;
        }

        _ = Task.Run(() =>
        {
            try { IndexBatch(pending); }
            finally { Volatile.Write(ref _isIndexingFlag, 0); }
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
        var parsed = new ConcurrentBag<(string Key, TurnAnalyticsSnapshot Snap)>();
        var opts = new ParallelOptions
        {
            MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount, 2, 8)
        };

        Parallel.ForEach(pending, opts, item =>
        {
            try
            {
                var snap = ParseTurnSnapshotFromGz(item.GzPath, item.TurnNum);
                if (snap != null)
                    parsed.Add((item.Key, snap));
            }
            catch (Exception ex)
            {
                RecordAnalyticsError(item.Key, ex);
            }
        });

        lock (_sync)
        {
            foreach (var (key, snap) in parsed)
            {
                _indexedTurnKeys.Add(key);
                _turnSnapshots[snap.Turn] = snap;
            }
            _cachedPayloadJson = null;
        }
    }

    private const int AnalyticsTailChunkBytes = 65536;
    private const int MaxAnalyticsLineBytes = 4 * 1024 * 1024;

    private void RefreshToolActionsIfChanged()
    {
        string path = Path.Combine(_runDir, "tool_calls.jsonl");
        if (!File.Exists(path) || (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) return;

        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            long len = fs.Length;
            long startOffset;
            bool reset;
            lock (_sync)
            {
                if (len == _lastToolCallsOffset) return;
                reset = len < _lastToolCallsOffset;
                startOffset = reset ? 0 : _lastToolCallsOffset;
            }

            if (len <= startOffset) return;

            fs.Seek(startOffset, SeekOrigin.Begin);
            byte[] block = new byte[AnalyticsTailChunkBytes];
            using var lineBuf = new MemoryStream(4096);
            var delta = new List<CausalToolAction>(reset ? 2048 : 32);
            var errorDelta = new Dictionary<(int Turn, int EmpireIndex), (int ToolErrorCount, int TimeoutCount)>();
            long pos = startOffset;
            long newOffset = startOffset;
            bool skipLine = false;

            while (pos < len)
            {
                int toRead = (int)Math.Min(block.Length, len - pos);
                int read = fs.Read(block, 0, toRead);
                if (read <= 0) break;

                int begin = 0;
                while (begin < read)
                {
                    int stop = Array.IndexOf(block, (byte)'\n', begin, read - begin);
                    int amount = (stop < 0 ? read : stop) - begin;
                    if (!skipLine)
                    {
                        if (lineBuf.Length + amount > MaxAnalyticsLineBytes)
                            skipLine = true;
                        else if (amount > 0)
                            lineBuf.Write(block, begin, amount);
                    }
                    if (stop < 0) break;

                    if (!skipLine && lineBuf.Length >= 10)
                    {
                        byte[] raw = lineBuf.GetBuffer();
                        int lineLen = (int)lineBuf.Length;
                        if (lineLen > 0 && raw[lineLen - 1] == (byte)'\r')
                            lineLen--;
                        int bom = (lineLen >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF) ? 3 : 0;
                        if (lineLen - bom >= 10)
                        {
                            try
                            {
                                using var doc = JsonDocument.Parse(raw.AsMemory(bom, lineLen - bom));
                                var root = doc.RootElement;
                                int turn = TryGetInt(root, "Turn", "turn", 0);
                                int emp = TryGetInt(root, "EmpireIndex", "empireIndex", -1);
                                if (TryGetBool(root, "Succeeded", "succeeded", false))
                                {
                                    string tool = TryGetStr(root, "ToolName", "toolName");
                                    if (HighSignalTools.Contains(tool) && turn > 0 && emp >= 0)
                                    {
                                        string args = TryGetStr(root, "ArgumentsJson", "argumentsJson");
                                        string diff = TryGetStr(root, "StateDiffSummary", "stateDiffSummary");
                                        delta.Add(new CausalToolAction(turn, emp, tool, args, diff));
                                    }
                                }
                                else if (turn > 0 && emp >= 0)
                                {
                                    string errCode = TryGetStr(root, "ErrorCode", "errorCode");
                                    bool isTimeout = TryGetBool(root, "IsTimeout", "isTimeout", false) ||
                                        errCode.Contains("Timeout", StringComparison.OrdinalIgnoreCase);
                                    var ek = (turn, emp);
                                    var prevErr = errorDelta.GetValueOrDefault(ek);
                                    errorDelta[ek] = (prevErr.ToolErrorCount + 1, prevErr.TimeoutCount + (isTimeout ? 1 : 0));
                                }
                            }
                            catch (Exception ex) when (ex is JsonException or InvalidOperationException)
                            {
                                RecordAnalyticsError("toolLine", ex);
                            }
                        }
                    }

                    newOffset = pos + stop + 1;
                    lineBuf.SetLength(0);
                    skipLine = false;
                    begin = stop + 1;
                }
                pos += read;
            }

            if (newOffset == startOffset && !reset) return;

            lock (_sync)
            {
                if (reset)
                {
                    _cachedToolActions = delta;
                    _toolErrorsByTurnEmp = errorDelta;
                    _toolActionVersion++;
                    _cachedPayloadJson = null;
                }
                else if (delta.Count > 0 || errorDelta.Count > 0)
                {
                    if (delta.Count > 0)
                        _cachedToolActions.AddRange(delta);
                    foreach (var kv in errorDelta)
                    {
                        var cur = _toolErrorsByTurnEmp.GetValueOrDefault(kv.Key);
                        _toolErrorsByTurnEmp[kv.Key] = (cur.ToolErrorCount + kv.Value.ToolErrorCount, cur.TimeoutCount + kv.Value.TimeoutCount);
                    }
                    _toolActionVersion++;
                    _cachedPayloadJson = null;
                }
                _lastToolCallsOffset = newOffset;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            RecordAnalyticsError("toolCallsFile", ex);
        }
    }


    // ==================== INTERNAL SNAPSHOT RECORDS ====================
    private sealed class TurnAnalyticsSnapshot
    {
        public int Turn { get; set; }
        public Dictionary<int, EmpireAnalyticsSnap> Empires { get; } = new();
        public Dictionary<int, ReligionSnap> Religions { get; } = new();
        public List<WonderSnap> Wonders { get; } = new();
    }

    private sealed class EmpireAnalyticsSnap
    {
        public int EmpireIndex { get; set; }
        public string FactionName { get; set; } = "";
        public string Affinity { get; set; } = "";
        public int? EraIndex { get; set; }
        public double? Fame { get; set; }
        public int? CityCount { get; set; }
        public int? CityCap { get; set; }
        public int TerritoryCount { get; set; }
        public double? CombatStrength { get; set; }
        public double? MoneyStock { get; set; }
        public double? MoneyNet { get; set; }
        public double? InfluenceStock { get; set; }
        public double? InfluenceNet { get; set; }
        public double? ResearchNet { get; set; }
        public double? Stability { get; set; }
        public double? FaithTotal { get; set; }
        public int ExtractedLuxuries { get; set; }
        public int CompletedTechs { get; set; }
        public string ActiveTechName { get; set; } = "";
        public int UrbanDistrictCount { get; set; }
        public int StateReligionIndex { get; set; } = -1;
        public Dictionary<string, int> DistrictTypeCounts { get; } = new(StringComparer.Ordinal);
        public List<IdeologyAxisSnap> IdeologyAxes { get; } = new();
        public Dictionary<string, CivicSnap> EnactedCivics { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<RelationSnap> Relations { get; } = new();
    }

    private readonly record struct IdeologyAxisSnap(string AxisName, string LocalizedAxisName, string OrientationName, double Value);
    private readonly record struct CivicSnap(string CivicDef, string CivicName, string ChoiceName, string IdeologicalShift);
    private sealed record ReligionSnap(int ReligionIndex, string Name, int FounderEmpireIndex, int LeaderEmpireIndex, int FollowersCount, int HolySitesCount, int Tier, List<string> AdoptedTenets);
    private sealed record RelationSnap(int OtherEmpireIndex, string DiplomaticState, int? TurnWhenStateBegun, string ActiveAgreements, double? MyWarSupport, double? TheirWarSupport);
    private readonly record struct WonderSnap(string DefinitionName, string LocalizedName, int EraIndex, string Status, int ClaimedByEmpireIndex, double FameReward);
    private readonly record struct CausalToolAction(int Turn, int EmpireIndex, string ToolName, string ArgsJson, string DiffSummary);
    private readonly record struct CausalBadge(string Kind, string Label, string Detail, string[] Metrics);
    private readonly record struct EraStepRecord(int Turn, int Era, string FactionName, string Affinity);
    private readonly record struct DiploSpanRecord(string State, string Label, int StartTurn, int EndTurn);
    private readonly record struct BilateralEventRecord(int Turn, string Kind, string Label);
}
