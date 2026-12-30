// Report text is independent of proof. Validate the original bytes first.
// Legacy names are exact read aliases, never replacements in the stored CSV.
internal static class AuditReportLabels
{
    internal const string Fields =
        "Domain,Model,Field,FieldType,BridgeWriteSignal,DirectDisplayReferences,OtherConsumerReferences," +
        "SampleFrames,SeenFrames,NonNullNonzeroFrames,BridgeWriteSites,BridgeReadSites," +
        "OtherWriteSites,DirectDisplaySites,OtherReadSites,NearbyLiteralWritesForReview," +
        "ComparableAdjacentSeatObjectPairs,Changes,ChangeEvidence,NonNullFramesIncludingZeroAndFalse,SampleSource," +
        "ReviewNote,FramesWithZero,FramesWithMinusOne,FramesWithTrue,FramesWithFalse," +
        "FramesWithNull,FramesWithEmptyArray,FramesWithFraction,DistinctNonNullScalarsCappedAt2";
    private static readonly string[] Columns = Fields.Split(',');
    internal static readonly string[] LegacyFields = (
        "入口域,类型,属性,属性类型,桥接写入信号,直接展示引用,其余消费者引用," +
        "样本总帧数,出现帧数,非空且非零样例帧数,桥接赋值位置,桥接读取位置," +
        "其他赋值位置,直接展示位置,其他读取位置,常量紧邻写入点（待核）," +
        "同席同对象相邻回合可比对数,值变化次数,变化证据,非空帧数含真零和假,样本来源," +
        "核查提示,含数值零的帧数,含数值负一的帧数,含真的帧数,含假的帧数," +
        "含空值的帧数,含空数组的帧数,含小数的帧数,非空标量取值种数下限（最多计二）").Split(',');

    internal static readonly string[] LegacyNative = (
        "类型,原生类,静态证据,桥构造,同方法存在发单调用（非回执）,桥引用," +
        "玩家界面构造,光标或表现层构造,调试或编辑器构造,内置AI构造,其他构造,界面或光标引用," +
        "原生校验,原生处理,原生评估,编辑器订单,仅上帝模式可达的界面构造点," +
        "带调试标记的方法构造点,其他界面构造点（待核非权限）,效果提示异步构造点").Split(',');

    // The fixed v0.6.17 comparison uses a different header from --native.
    // These English values are diagnostics only. They never become accepted keys.
    internal const string CatalogClass = "原生类";
    internal const string CatalogScope = "复查范围";
    internal static readonly IReadOnlyDictionary<string, string> CatalogColumns =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["类型"] = "Kind",
            [CatalogClass] = "NativeClass",
            [CatalogScope] = "NativeReviewScope",
            ["桥构造"] = "BridgeConstructors",
            ["调试或编辑器构造"] = "DebugOrEditorConstructors",
            ["其他构造"] = "OtherConstructors"
        };

    internal const string Live = "Live";
    internal const string Archive = "Archived replay";
    internal const string TimedOut = "Live (timed out, verified rounds only)";
    internal static readonly IReadOnlyDictionary<string, string> Modes =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["--player-campaign"] = "Live campaign (living controlled seats by turn)",
            ["--player-trial"] = "Live player trial (first and last frames)",
            ["--battle-phases"] = "Live battle phases (coverage only)",
            ["--scenarios"] = "Live controlled scenarios (coverage only)",
            ["--openings"] = "Live independent reloads (coverage only)",
            ["--live"] = Live,
            ["--journey"] = "Live observations (same instance)"
        };

    internal static string LegacyMode(string mode) => mode switch
    {
        "--player-campaign" => "实机玩家逐回合（存活受控席）",
        "--player-trial" => "实机玩家试验（起止帧）",
        "--battle-phases" => "实机战斗阶段（仅覆盖）",
        "--scenarios" => "实机受控场景（仅覆盖）",
        "--openings" => "实机独立重载（仅覆盖）",
        "--live" => "实机",
        "--journey" => "实机连续观察（同一实例）",
        _ => throw new InvalidDataException("Unknown evidence mode.")
    };

    // Coverage and campaign use the exact mode for the whole file. Only
    // --review-fields groups archived windows by the historical prefix.
    internal static bool MatchesSource(bool legacy, string expected, string actual)
    {
        if (expected == Archive || expected == "历史回放")
            return legacy ? actual.StartsWith("历史回放", StringComparison.Ordinal) : actual == Archive;
        if (expected == Live || expected == "实机")
            return legacy ? actual.StartsWith("实机", StringComparison.Ordinal)
                : actual == TimedOut || Modes.Values.Contains(actual, StringComparer.Ordinal);
        return actual.StartsWith(expected, StringComparison.Ordinal);
    }

    internal static bool NormalizeColumns(IList<string> header)
    {
        bool legacy = false, current = false;
        var names = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < header.Count; i++)
        {
            int old = Array.IndexOf(LegacyFields, header[i]);
            if (old >= 0)
            {
                legacy = true;
                header[i] = Columns[old];
            }
            else if (Array.IndexOf(Columns, header[i]) >= 0) current = true;
            if (!names.Add(header[i])) throw new InvalidDataException("Duplicate CSV header.");
        }
        if (legacy && current) throw new InvalidDataException("Mixed audit header languages.");
        return legacy;
    }

    internal const string Direct = "Direct assignment";
    internal const string NoDirect = "No direct assignment found";
    internal const string Collection = "Collection access (review required)";
    internal const string Nested = "Nested object access";
    internal const string Other = "Assignment in another layer";
    internal static string WriteSignal(string raw) => raw switch
    {
        "有直接赋值" or "直接" => Direct,
        "未见直接赋值" => NoDirect,
        "集合访问（待核）" => Collection,
        "嵌套对象访问" => Nested,
        "其他层赋值" => Other,
        _ => raw
    };
}
