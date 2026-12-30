using System.Collections.Concurrent;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace HumankindArena.WebDashboard;

/// <summary>
/// High-precision streaming analytics & causal attribution engine.
/// Produces:
///  1. Per-turn multi-empire metrics + exact Chinese causal receipts (exact gold paid, exact built/bought items, trades, techs, civics, wonders)
///  2. Complete T1..Now Religion history (including #0 Animism & preserved historical founders even after State Atheism dissolution)
///  3. Cross-empire Chinese Civics Comparison Matrix + 4-axis Ideology summary + Era Lineage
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

    private static readonly Dictionary<string, string> TenetZh = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ReligionTenet_Animist"] = "万物有灵(初始)",
        ["ReligionTenet_Atheist"] = "国家无神论",
        ["ReligionTenet_MinorFaction"] = "城邦信仰",
        ["ReligionTenet_Tier0_Tenet01"] = "多神崇拜(T0)",
        ["ReligionTenet_Tier0_Tenet02"] = "萨满祭祀(T0)",
        ["ReligionTenet_Tier1_Tenet01"] = "丰饶之礼(T1)",
        ["ReligionTenet_Tier1_Tenet02"] = "敬畏先祖(T1)",
        ["ReligionTenet_Tier1_Tenet03"] = "苦行冥想(T1)",
        ["ReligionTenet_Tier1_Tenet04"] = "圣地朝觐(T1)",
        ["ReligionTenet_Tier1_Tenet05"] = "崇尚武勇(T1)",
        ["ReligionTenet_Tier1_Tenet06"] = "崇文重教(T1)",
        ["ReligionTenet_Tier1_Tenet07"] = "尊崇自然(T1)",
        ["ReligionTenet_Tier1_Tenet08"] = "勤勉匠作(T1)",
        ["ReligionTenet_Tier2_Tenet01"] = "布施济贫(T2)",
        ["ReligionTenet_Tier2_Tenet02"] = "教阶严明(T2)",
        ["ReligionTenet_Tier2_Tenet03"] = "神权统御(T2)",
        ["ReligionTenet_Tier2_Tenet04"] = "律法明典(T2)",
        ["ReligionTenet_Tier2_Tenet05"] = "格物致知(T2)",
        ["ReligionTenet_Tier2_Tenet06"] = "海纳百川(T2)",
        ["ReligionTenet_Tier2_Tenet07"] = "传教远行(T2)",
        ["ReligionTenet_Tier2_Tenet08"] = "庄严礼乐(T2)",
        ["ReligionTenet_Tier3_Tenet01"] = "普世济众(T3)",
        ["ReligionTenet_Tier3_Tenet02"] = "启蒙思潮(T3)",
        ["ReligionTenet_Tier3_Tenet03"] = "圣战热忱(T3)",
        ["ReligionTenet_Tier3_Tenet04"] = "天命所归(T3)",
        ["ReligionTenet_Tier3_Tenet05"] = "科学理性(T3)",
        ["ReligionTenet_Tier3_Tenet06"] = "大兴土木(T3)",
        ["ReligionTenet_Tier4_Tenet01"] = "至高启迪(T4)",
        ["ReligionTenet_Tier4_Tenet02"] = "神圣荣光(T4)",
        ["ReligionTenet_Tier4_Tenet03"] = "世界大同(T4)",
        ["ReligionTenet_Tier4_Tenet04"] = "不朽圣典(T4)"
    };

    private static readonly Dictionary<string, string> CivicTitleZh = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Civics_Army01"] = "军队建制",
        ["Civics_Army02"] = "独立城邦政策",
        ["Civics_Culture01"] = "文化遗产",
        ["Civics_Culture02"] = "语言文字",
        ["Civics_Culture03"] = "艺术表达",
        ["Civics_Culture04"] = "新闻出版",
        ["Civics_Economy01"] = "核心价值观",
        ["Civics_Economy02"] = "土地产权",
        ["Civics_Economy03"] = "知识权威",
        ["Civics_Economy04"] = "贸易政策",
        ["Civics_Economy05"] = "劳工制度",
        ["Civics_Government01"] = "立国神话",
        ["Civics_Government02"] = "领导体制",
        ["Civics_Government03"] = "中央集权",
        ["Civics_Government04"] = "政治权柄",
        ["Civics_Government05"] = "宪法政体",
        ["Civics_Justice01"] = "法制基础",
        ["Civics_Justice02"] = "刑罚制度",
        ["Civics_Justice03"] = "司法独立",
        ["Civics_Religion01"] = "宗教仪轨",
        ["Civics_Religion02"] = "宗教宽容",
        ["Civics_Religion03"] = "宗教传播",
        ["Civics_Religion04"] = "少数教派",
        ["Civics_Religion05"] = "科学观",
        ["Civics_Religion06"] = "世俗与无神论",
        ["Civics_Society01"] = "奴隶制度",
        ["Civics_Society02"] = "殖民体制",
        ["Civics_Society03"] = "公民身份",
        ["Civics_Society04"] = "社会阶层"
    };

    private static readonly Dictionary<string, string> CivicChoiceZh = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Conscripts"] = "义务征兵",
        ["Professional Soldiers"] = "职业常备军",
        ["Mercenary Armies"] = "雇佣兵制",
        ["Fellow Peoples"] = "城邦友邦化",
        ["Censored Arts"] = "艺术审查",
        ["Free Arts"] = "艺术自由",
        ["Freedom of Speech"] = "言论自由",
        ["Propaganda"] = "国家宣传",
        ["Public Security"] = "公共安全",
        ["Public Happiness"] = "民众福祉",
        ["Communal Land"] = "土地公有",
        ["Inherited Land"] = "世袭地产",
        ["Elders' Wisdom"] = "先贤传统",
        ["Foreign Innovations"] = "广纳新学",
        ["Natural Right"] = "天赋人权",
        ["Divine Mandate"] = "君权神授",
        ["Small Council"] = "贵族议会",
        ["Autarch"] = "独裁君主",
        ["Aristocracy"] = "贵族寡头",
        ["Monarchy"] = "君主专制",
        ["Customary Laws"] = "习惯法",
        ["Codified Laws"] = "成文法典",
        ["Physical Punishment"] = "肉刑威慑",
        ["Forfeiture"] = "罚没充公",
        ["Secularism"] = "政教分离",
        ["State Atheism"] = "国家无神论",
        ["Criminal Slaves"] = "罪犯奴役",
        ["War Slaves"] = "战俘奴役",
        ["Vassal Colonies"] = "附庸殖民",
        ["Naturalized Colonies"] = "归化行省",
        ["Communal Rites"] = "集体祭祀",
        ["Personal Rites"] = "个人修持",
        ["Open-Minded"] = "开放包容",
        ["Religious Hostility"] = "排斥异端",
        ["Taxed Minorities"] = "异教征税",
        ["Untaxed Minorities"] = "异教免税",
        ["Compatibilism"] = "神科调和",
        ["Literalism"] = "经典原教旨"
    };

    private static readonly Dictionary<string, string> WonderZh = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Hanging Gardens of Babylon"] = "巴比伦空中花园",
        ["Pyramid of Giza"] = "吉萨大金字塔",
        ["Stonehenge"] = "巨石阵",
        ["Temple of Artemis"] = "阿耳忒弥斯神庙",
        ["Colossus of Rhodes"] = "罗德岛太阳神巨像",
        ["Church of Our Lady Mary of Zion"] = "锡安圣母教堂",
        ["Lighthouse of Alexandria"] = "亚历山大灯塔",
        ["Mausoleum at Halicarnassus"] = "摩索拉斯陵墓",
        ["Statue of Zeus"] = "宙斯神像",
        ["Angkor Wat"] = "吴哥窟",
        ["Forbidden City"] = "紫禁城",
        ["Great Zimbabwe"] = "大津巴布韦",
        ["Notre Dame"] = "巴黎圣母院",
        ["Tōdai-Ji"] = "东大寺",
        ["Todai-Ji"] = "东大寺",
        ["Brussels Town Hall"] = "布鲁塞尔市政厅",
        ["Machu Picchu"] = "马丘比丘",
        ["Saint Basil's Cathedral"] = "圣瓦西里大教堂",
        ["Santa Maria del Fiore"] = "圣母百花大教堂",
        ["Taj Mahal"] = "泰姬陵",
        ["Topkapi Palace"] = "托普卡帕宫",
        ["Big Ben"] = "大本钟",
        ["Eiffel Tower"] = "埃菲尔铁塔",
        ["Statue of Liberty"] = "自由女神像",
        ["Christ the Redeemer"] = "救世基督像",
        ["Empire State Building"] = "帝国大厦",
        ["Sydney Opera House"] = "悉尼歌剧院"
    };

    private static readonly Dictionary<string, string> ResourceZh = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Strategic01"] = "马匹", ["Strategic02"] = "铜", ["Strategic03"] = "铁", ["Strategic04"] = "煤",
        ["Strategic05"] = "硝石", ["Strategic06"] = "石油", ["Strategic07"] = "铝", ["Strategic08"] = "铀",
        ["Resource01"] = "马匹", ["Resource02"] = "铜", ["Resource03"] = "铁", ["Resource04"] = "煤",
        ["Resource05"] = "硝石", ["Resource06"] = "石油", ["Resource07"] = "铝", ["Resource08"] = "铀",
        ["Horses"] = "马匹", ["Copper"] = "铜", ["Iron"] = "铁", ["Coal"] = "煤", ["Saltpetre"] = "硝石", ["Oil"] = "石油", ["Aluminum"] = "铝", ["Uranium"] = "铀",
        ["Luxury01"] = "珍珠", ["Luxury02"] = "龙涎香", ["Luxury11"] = "盐", ["Luxury12"] = "鼠尾草",
        ["Luxury13"] = "咖啡", ["Luxury14"] = "茶", ["Luxury15"] = "藏红花", ["Luxury16"] = "染料",
        ["Luxury17"] = "黑檀木", ["Luxury18"] = "大理石", ["Luxury19"] = "黑曜石", ["Luxury20"] = "丝绸",
        ["Luxury21"] = "熏香", ["Luxury22"] = "瓷器", ["Luxury23"] = "珍珠", ["Luxury24"] = "黄金",
        ["Luxury25"] = "宝石", ["Luxury26"] = "龙涎香", ["Luxury27"] = "莎草纸", ["Luxury28"] = "铅",
        ["Luxury29"] = "水银", ["Luxury30"] = "白银",
        ["Salt"] = "盐", ["Sage"] = "鼠尾草", ["Coffee"] = "咖啡", ["Tea"] = "茶", ["Saffron"] = "藏红花",
        ["Dye"] = "染料", ["Ebony"] = "黑檀木", ["Marble"] = "大理石", ["Obsidian"] = "黑曜石",
        ["Silk"] = "丝绸", ["Incense"] = "熏香", ["Porcelain"] = "瓷器", ["Pearls"] = "珍珠",
        ["Gold"] = "黄金", ["Gemstones"] = "宝石", ["Ambergris"] = "龙涎香", ["Papyrus"] = "莎草纸",
        ["Lead"] = "铅", ["Mercury"] = "水银", ["Silver"] = "白银"
    };

    private static readonly Dictionary<string, string> DiploStateZh = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Unknown"] = "未建交",
        ["PartialyKnown"] = "初触",
        ["PartiallyKnown"] = "初触",
        ["Peace"] = "和平",
        ["Peaceful"] = "和平",
        ["NonAggression"] = "互不侵犯",
        ["Alliance"] = "同盟",
        ["War"] = "战争",
        ["Vassal"] = "附庸",
        ["Liege"] = "宗主"
    };

    private static readonly Dictionary<string, string> AgreementZh = new(StringComparer.OrdinalIgnoreCase)
    {
        ["OpenBorder"] = "开放边境",
        ["OpenBorders"] = "开放边境",
        ["NonAggression"] = "互不侵犯",
        ["NonAggressionPact"] = "互不侵犯",
        ["AllResourceTrade"] = "全面通商",
        ["TradeAllResources"] = "全面通商",
        ["LuxuryTrade"] = "奢侈贸易",
        ["TradeLuxuries"] = "奢侈贸易",
        ["StrategicTrade"] = "战略贸易",
        ["TradeStrategics"] = "战略贸易",
        ["ShareMaps"] = "共享地图",
        ["FreeTrade"] = "自由贸易",
        ["CulturalAgreement"] = "文化协议",
        ["ScientificAgreement"] = "科研协议",
        ["ShareStealthOperation"] = "情报共享"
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
