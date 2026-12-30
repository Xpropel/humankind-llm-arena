using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;

internal static partial class ResearchArchiveAudit
{
    private const long MaxCompressedBytes = 128L * 1024 * 1024;
    private const long MaxDecompressedBytes = 256L * 1024 * 1024;

    private static readonly HashSet<string> ForbiddenNotificationKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "demandindex",
        "giftpropositionindex",
        "crisisvoteindex",
        "crisisid",
        "activecivicvoteindex",
        "poolallocationindex",
        "offerreference",
        "incomingreference"
    };

    private static readonly HashSet<string> DraftStatuses = new(StringComparer.Ordinal)
    {
        "None", "Draft", "Filling", "WaitingToBeFilled"
    };

    private static readonly HashSet<string> PublishedSurrenderStatuses = new(StringComparer.Ordinal)
    {
        "Proposed", "Countered", "WaitingForValidation"
    };

    private static readonly HashSet<string> CrisisOptionActions = new(StringComparer.Ordinal)
    {
        "SideWithCrisisDeclarator", "SideWithCrisisTargeted", "BribeForCrisisVote"
    };

    private static readonly HashSet<string> CityMenuAbilities = new(StringComparer.Ordinal)
    {
        "agrarian_steal_pop", "militarist_raise_militia", "builder_industry_mode", "scientist_science_mode"
    };

    private static readonly HashSet<string> DisallowedMigrationFlags = new(StringComparer.Ordinal)
    {
        "", "Undefined", "ActionProhibited", "NoCitySelected",
        "SettlementCaptured", "SettlementStatusPrerequisite", "SettlementIsNotYours"
    };

    private static readonly (string TermKey, string ClaimKey)[] LinkedSurrenderFields =
    {
        ("ClaimCreated", "TurnCreated"),
        ("GrievanceType", "GrievanceType"),
        ("NumberOfGrievances", "GrievanceCount"),
        ("DemandGainType", "TargetGainType"),
        ("CurrentStatus", "Status"),
        ("TargetTerritoryIndex", "TargetTerritoryIndex"),
        ("TargetGainParamName", "TargetGainParamName"),
        ("MoneyPerGrievanceExact", "MoneyValueExact"),
        ("MoneyPerGrievance", "MoneyValue"),
        ("ConversionGain", "ConversionGain"),
        ("ConversionGainExact", "ConversionGainExact")
    };

    private sealed class SampleResult
    {
        public string Version { get; init; } = string.Empty;
        public BigInteger Seat { get; init; }
        public BigInteger Turn { get; init; }
        public BigInteger Frame { get; init; }
        public string FileSha256 { get; init; } = string.Empty;
        public Dictionary<string, long> Counts { get; init; } = new(StringComparer.Ordinal);
        public Dictionary<string, long> Findings { get; init; } = new(StringComparer.Ordinal);
    }

    public static int RunCli(string[] args)
    {
        string? archiveArg = null;
        bool strict = false;
        for (int i = 2; i < args.Length; i++)
        {
            if (args[i] == "--strict")
            {
                strict = true;
            }
            else if (args[i] == "--archive" && i + 1 < args.Length)
            {
                archiveArg = args[++i];
            }
            else if (!args[i].StartsWith("--", StringComparison.Ordinal) && archiveArg == null)
            {
                archiveArg = args[i];
            }
            else
            {
                Console.Error.WriteLine("Usage: PlayerDataAudit <projectRoot> --audit-archive <archivePath> [--strict]");
                return 2;
            }
        }
        if (string.IsNullOrWhiteSpace(archiveArg))
        {
            Console.Error.WriteLine("Usage: PlayerDataAudit <projectRoot> --audit-archive <archivePath> [--strict]");
            return 2;
        }

        string archivePath = Path.GetFullPath(archiveArg);
        if (!Directory.Exists(archivePath))
        {
            Console.Error.WriteLine("No player archives found.");
            return 1;
        }

        var rows = new List<SampleResult>();
        IEnumerable<string> paths;
        try
        {
            paths = Directory.EnumerateFiles(archivePath, "human_view.json.gz", SearchOption.AllDirectories)
                .OrderBy(p => p, StringComparer.Ordinal)
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine("Unreadable player snapshot: " + ex.GetType().Name);
            return 1;
        }

        foreach (string path in paths)
        {
            try
            {
                rows.Add(Observe(path));
            }
            catch (Exception ex) when (ex is ReceiptAuditError or IOException or UnauthorizedAccessException or
                                       InvalidDataException or KeyNotFoundException or InvalidOperationException or
                                       FormatException or OverflowException or DecoderFallbackException)
            {
                Console.Error.WriteLine("Unreadable player snapshot: " + ex.GetType().Name);
                return 1;
            }
        }

        if (rows.Count == 0)
        {
            Console.Error.WriteLine("No player archives found.");
            return 1;
        }

        var totalCounts = new Dictionary<string, long>(StringComparer.Ordinal);
        var totalIssues = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (SampleResult row in rows)
        {
            MergeCounts(totalCounts, row.Counts);
            MergeCounts(totalIssues, row.Findings);
        }

        var sb = new StringBuilder();
        sb.Append("{\"Frames\":").Append(rows.Count.ToString(CultureInfo.InvariantCulture));
        sb.Append(",\"Counts\":");
        WriteCounts(sb, totalCounts);
        sb.Append(",\"Findings\":");
        WriteCounts(sb, totalIssues);
        sb.Append(",\"Samples\":[");
        for (int i = 0; i < rows.Count; i++)
        {
            if (i > 0) sb.Append(',');
            SampleResult s = rows[i];
            sb.Append("{\"Version\":");
            ReceiptJson.AppendQuoted(sb, s.Version);
            sb.Append(",\"Seat\":").Append(s.Seat.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"Turn\":").Append(s.Turn.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"Frame\":").Append(s.Frame.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"FileSha256\":");
            ReceiptJson.AppendQuoted(sb, s.FileSha256);
            sb.Append(",\"Counts\":");
            WriteCounts(sb, s.Counts);
            sb.Append(",\"Findings\":");
            WriteCounts(sb, s.Findings);
            sb.Append('}');
        }
        sb.Append("]}");
        Console.WriteLine(sb.ToString());

        bool hasNoNative = totalCounts.TryGetValue("NoNativeCard", out long noNative) && noNative != 0;
        bool hasTech = totalCounts.TryGetValue("Technologies", out long techCount) && techCount != 0;
        if (strict && (totalIssues.Count > 0 || hasNoNative || !hasTech))
        {
            return 1;
        }
        return 0;
    }

    private static SampleResult Observe(string filename)
    {
        byte[] raw = ReceiptJson.ReadRegularFile(filename, MaxCompressedBytes, rejectEmpty: true);
        byte[] decompressed = DecompressGzip(raw);
        RVal view = ReceiptJson.Parse(decompressed, allowBom: true, caseInsensitiveKeys: false,
            dupErr: "duplicate_field", nonFiniteErr: "non_finite");
        if (!view.IsObj) throw new InvalidDataException("Snapshot root must be an object.");

        RVal meta = RequireObj(view, "Meta");
        BigInteger turn = RequireNonNegInt(meta, "Turn");
        BigInteger seat = RequireNonNegInt(meta, "EmpireIndex");
        BigInteger frame = RequireNonNegInt(meta, "SandboxFrame");
        string bridgeVersion = RequireStr(meta, "BridgeVersion");

        string? empFolder = Path.GetFileName(Path.GetDirectoryName(filename));
        string? turnDir = Path.GetDirectoryName(Path.GetDirectoryName(filename));
        string? turnFolder = turnDir != null ? Path.GetFileName(turnDir) : null;
        string expectedEmp = "empire_" + seat.ToString(CultureInfo.InvariantCulture);
        string expectedTurn = "turn_" + FormatTurn4(turn);
        if (!string.Equals(empFolder, expectedEmp, StringComparison.Ordinal) ||
            !string.Equals(turnFolder, expectedTurn, StringComparison.Ordinal))
        {
            throw new InvalidDataException("Mismatched archive scope");
        }

        RVal tech = RequireObj(view, "Technology");
        var findings = new Dictionary<string, long>(StringComparer.Ordinal);
        var counts = new Dictionary<string, long>(StringComparer.Ordinal);

        InspectBilateralRecords(view, meta, seat, turn, bridgeVersion, findings, counts);
        if (IsTruthy(view.Get("UnavailableSections")))
        {
            Inc(findings, "IncompleteView");
        }

        List<RVal> nodes = RequireArr(tech, "AllTechnologies");
        if (nodes.Count > 0) counts["Technologies"] = nodes.Count;
        foreach (RVal node in nodes)
        {
            if (!node.IsObj) throw new InvalidDataException("Technology node must be an object.");
            RVal? nativeVal = node.Get("NativeUnlocks");
            if (IsNullOrMissing(nativeVal))
            {
                Inc(counts, "NoNativeCard");
                continue;
            }
            if (!nativeVal!.IsArr) throw new InvalidDataException("NativeUnlocks must be an array.");

            var allowed = new HashSet<string>(StringComparer.Ordinal);
            var nativeActionNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (RVal x in nativeVal.ArrVal)
            {
                string unlockType = RequireStr(x, "UnlockType");
                string elemName = RequireStr(x, "UnlockElementName");
                if (unlockType == "Constructible") allowed.Add(elemName);
                else if (unlockType == "Action") nativeActionNames.Add(elemName);
            }
            Inc(counts, "NativeConstructibleIDs", allowed.Count);

            var unlockedConstructibles = ToStringSet(RequireArr(node, "UnlockedConstructibles"));
            if (!unlockedConstructibles.SetEquals(allowed))
            {
                Inc(findings, "ConstructibleListMismatch");
            }

            var positive = ToStringSet(RequireArr(node, "UnlockedActions"));
            var known = ToStringSet(RequireArr(node, "UnlockedBy"));
            var prohibited = new HashSet<string>(StringComparer.Ordinal);
            foreach (RVal effect in RequireArr(node, "PublicEffects"))
            {
                string kind = RequireStr(effect, "Kind");
                var names = ToStringSet(RequireArr(effect, "DefinitionNames"));
                if (kind == "SimulationEventEffect_UnlockConstructible")
                {
                    Inc(counts, "FamilyReferences", names.Count);
                    int nonViewer = names.Count(n => !allowed.Contains(n));
                    Inc(findings, "NonViewerFamilyReferences", nonViewer);
                }
                else if (kind == "SimulationEventEffect_UnlockAction")
                {
                    known.UnionWith(names);
                }
                else if (kind == "SimulationEventEffect_ProhibitAction")
                {
                    prohibited.UnionWith(names);
                }
                if (!IsNullOrMissing(effect.Get("Duration")))
                {
                    Inc(counts, "RawDuration");
                }
                if (IsTruthy(effect.Get("AmountRpnDefinition")))
                {
                    Inc(counts, "DynamicAmount");
                    if (!IsNullOrMissing(effect.Get("Amount")))
                    {
                        Inc(findings, "FormulaAlsoHasLiteral");
                    }
                }
            }

            var aliases = new HashSet<string>(nativeActionNames, StringComparer.Ordinal);
            aliases.ExceptWith(known);
            int mapperHits = positive.Count(p => aliases.Contains(p));
            Inc(findings, "MapperAsAction", mapperHits);
            if (prohibited.Count > 0 && positive.Any(p => aliases.Contains(p) || prohibited.Contains(p)))
            {
                Inc(findings, "ProhibitionAsGrant");
            }
            if (!IsNullOrMissing(node.Get("AnonymousResearchContributors")))
            {
                Inc(counts, "AnonymousContributionRows");
            }
        }

        List<RVal> queue = RequireArr(tech, "Queue");
        RVal? linksVal = tech.Get("QueueConstraints");
        if (IsNullOrMissing(linksVal))
        {
            Inc(counts, "UnobservedQueueLinks");
        }
        else
        {
            if (!linksVal!.IsArr) throw new InvalidDataException("QueueConstraints must be an array.");
            List<RVal> links = linksVal.ArrVal;
            if (links.Count == 0) Inc(counts, "ObservedEmptyLinks");
            Inc(counts, "QueuedLinks", links.Count);

            var order = new Dictionary<string, BigInteger>(StringComparer.Ordinal);
            var orderValues = new List<BigInteger>(queue.Count);
            foreach (RVal qItem in queue)
            {
                string defName = RequireStr(qItem, "DefinitionName");
                BigInteger qIdx = RequireStrictInt(qItem, "QueueIndex");
                order[defName] = qIdx;
                orderValues.Add(qIdx);
            }
            bool sequential = orderValues.Count == queue.Count;
            for (int i = 0; sequential && i < orderValues.Count; i++)
            {
                if (orderValues[i] != i) sequential = false;
            }
            RVal? qObserved = tech.Get("QueueObserved");
            RVal? qViewer = tech.Get("QueueViewerEmpireIndex");
            if (!(qObserved is { IsBool: true, BoolVal: true }) ||
                !ValueEqualsInt(qViewer, seat) ||
                order.Count != queue.Count ||
                !sequential)
            {
                Inc(findings, "UnboundQueue");
            }

            var seenChildren = new HashSet<string>(StringComparer.Ordinal);
            foreach (RVal link in links)
            {
                string parent = RequireStr(link, "Parent");
                string child = RequireStr(link, "Child");
                if (!order.TryGetValue(parent, out BigInteger pIdx) ||
                    !order.TryGetValue(child, out BigInteger cIdx) ||
                    pIdx >= cIdx ||
                    seenChildren.Contains(child))
                {
                    Inc(findings, "UnboundLink");
                }
                seenChildren.Add(child);
            }
        }

        InspectStarRecords(view, meta, turn, bridgeVersion, findings, counts);
        InspectCityAbilities(view, meta, seat, turn, frame, bridgeVersion, findings, counts);
        InspectOsmosisRecords(view, meta, seat, bridgeVersion, findings, counts);

        RVal era = RequireObj(view, "EraAndCulture");
        RVal choice = RequireObj(era, "NextFactionChoice");
        RVal? observed = choice.Get("FirstObservedPendingTurn");
        bool isChosen = IsTruthy(choice.Get("IsChosen"));
        RVal? isConfirmed = choice.Get("IsConfirmed");
        if (isChosen && isConfirmed is { IsBool: true, BoolVal: false })
        {
            Inc(counts, "UnconfirmedReservations");
            string? nextInChoice = choice.GetStr("NextFactionName");
            string? nextInEra = era.GetStr("NextFactionName");
            bool obsValid = observed is { IsInt: true } && observed.IntVal >= BigInteger.Zero && observed.IntVal <= turn;
            if (string.IsNullOrEmpty(nextInChoice) || !string.Equals(nextInChoice, nextInEra, StringComparison.Ordinal) || !obsValid)
            {
                Inc(findings, "UnboundObservation");
            }
        }
        else if (!IsNullOrMissing(observed))
        {
            Inc(findings, "StaleObservation");
        }
        foreach (string key in new[] { "FailureFlags", "PendingSinceTurn", "UnlockRequirement" })
        {
            if (!IsNullOrMissing(choice.Get(key)))
            {
                Inc(findings, "LegacyChoice" + key);
            }
        }

        return new SampleResult
        {
            Version = bridgeVersion,
            Seat = seat,
            Turn = turn,
            Frame = frame,
            FileSha256 = ReceiptJson.Sha256Lower(raw),
            Counts = counts,
            Findings = findings
        };
    }

    private static byte[] DecompressGzip(byte[] gz)
    {
        using var input = new MemoryStream(gz);
        using var gzip = new GZipStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        byte[] buf = new byte[65536];
        long total = 0;
        int got;
        while ((got = gzip.Read(buf, 0, buf.Length)) > 0)
        {
            total += got;
            if (total > MaxDecompressedBytes) throw new InvalidDataException("Oversized snapshot.");
            output.Write(buf, 0, got);
        }
        return output.ToArray();
    }

    private static bool IsAtLeast0619(string version)
    {
        string[] parts = version.Split('.');
        int[] nums = new int[3];
        for (int i = 0; i < 3; i++)
        {
            if (i >= parts.Length || !int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out nums[i]))
                return false;
        }
        if (nums[0] != 0) return nums[0] > 0;
        if (nums[1] != 6) return nums[1] > 6;
        return nums[2] >= 19;
    }

    private static bool HasForbiddenInternalKey(RVal? node)
    {
        if (node == null) return false;
        if (node.IsArr) return node.ArrVal.Any(HasForbiddenInternalKey);
        if (node.IsObj)
        {
            foreach (var kv in node.ObjVal)
            {
                if (ForbiddenNotificationKeys.Contains(kv.Key) || HasForbiddenInternalKey(kv.Value))
                    return true;
            }
        }
        return false;
    }

    private static bool IsClaimCreatedNegativeOrMissing(RVal term)
    {
        RVal? v = term.Get("ClaimCreated");
        if (v == null) return true;
        if (v.IsInt) return v.IntVal < BigInteger.Zero;
        if (v.IsDec) return v.DecVal < 0m;
        if (v.IsBool) return false;
        throw new InvalidDataException("Invalid ClaimCreated type.");
    }

    private static bool PyFieldEqual(RVal? a, RVal? b)
    {
        if (a == null || a.IsNull || b == null || b.IsNull)
            return (a == null || a.IsNull) && (b == null || b.IsNull);
        if (a.IsBool || b.IsBool) return a.IsBool && b.IsBool && a.BoolVal == b.BoolVal;
        if ((a.IsInt || a.IsDec) && (b.IsInt || b.IsDec)) return ReceiptJson.NumericEqual(a, b);
        if (a.IsStr && b.IsStr) return string.Equals(a.StrVal, b.StrVal, StringComparison.Ordinal);
        if (a.IsArr && b.IsArr)
        {
            if (a.ArrVal.Count != b.ArrVal.Count) return false;
            for (int i = 0; i < a.ArrVal.Count; i++)
            {
                if (!PyFieldEqual(a.ArrVal[i], b.ArrVal[i])) return false;
            }
            return true;
        }
        if (a.IsObj && b.IsObj)
        {
            if (a.ObjVal.Count != b.ObjVal.Count) return false;
            foreach (var kv in a.ObjVal)
            {
                if (!b.ObjVal.TryGetValue(kv.Key, out RVal? bv) || !PyFieldEqual(kv.Value, bv)) return false;
            }
            return true;
        }
        return false;
    }

    private static bool IsHex64(RVal? v)
    {
        if (!(v is { IsStr: true }) || v.StrVal.Length != 64) return false;
        foreach (char c in v.StrVal)
        {
            bool ok = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
            if (!ok) return false;
        }
        return true;
    }

    private static bool IsLowerHexRange(string s, int start)
    {
        for (int i = start; i < s.Length; i++)
        {
            char c = s[i];
            if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'))) return false;
        }
        return true;
    }

    private static bool IsNullOrMissing(RVal? v) => v == null || v.IsNull;
    private static bool ValueEqualsInt(RVal? v, BigInteger expected) => v is { IsInt: true } && v.IntVal == expected;
    private static bool IsNegativeNumber(RVal v) => v.IsInt ? v.IntVal < BigInteger.Zero : v.IsDec && v.DecVal < 0m;
    private static bool IsPositiveNumber(RVal v) => v.IsInt ? v.IntVal > BigInteger.Zero : v.IsDec && v.DecVal > 0m;

    private static bool IsTruthy(RVal? v)
    {
        if (v == null || v.IsNull) return false;
        if (v.IsBool) return v.BoolVal;
        if (v.IsInt) return v.IntVal != BigInteger.Zero;
        if (v.IsDec) return v.DecVal != 0m;
        if (v.IsStr) return v.StrVal.Length > 0;
        if (v.IsArr) return v.ArrVal.Count > 0;
        if (v.IsObj) return v.ObjVal.Count > 0;
        return false;
    }

    private static RVal RequireObj(RVal parent, string key)
    {
        RVal? v = parent.Get(key);
        if (v == null || !v.IsObj) throw new InvalidDataException("Missing or invalid object: " + key);
        return v;
    }

    private static RVal? OptionalObj(RVal? parent, string key)
    {
        if (parent == null) return null;
        RVal? v = parent.Get(key);
        if (IsNullOrMissing(v)) return null;
        if (!v!.IsObj) throw new InvalidDataException("Invalid object: " + key);
        return v;
    }

    private static List<RVal> RequireArr(RVal parent, string key)
    {
        RVal? v = parent.Get(key);
        if (v == null || !v.IsArr) throw new InvalidDataException("Missing or invalid array: " + key);
        return v.ArrVal;
    }

    private static List<RVal> OptionalArr(RVal? parent, string key)
    {
        if (parent == null) return new List<RVal>();
        RVal? v = parent.Get(key);
        if (IsNullOrMissing(v)) return new List<RVal>();
        if (!v!.IsArr) throw new InvalidDataException("Invalid array: " + key);
        return v.ArrVal;
    }

    private static string RequireStr(RVal parent, string key)
    {
        RVal? v = parent.Get(key);
        if (v == null || !v.IsStr) throw new InvalidDataException("Missing or invalid string: " + key);
        return v.StrVal;
    }

    private static BigInteger RequireStrictInt(RVal parent, string key)
    {
        RVal? v = parent.Get(key);
        if (v == null || !v.IsInt) throw new InvalidDataException("Missing or invalid integer: " + key);
        return v.IntVal;
    }

    private static BigInteger RequireNonNegInt(RVal parent, string key)
    {
        BigInteger n = RequireStrictInt(parent, key);
        if (n < BigInteger.Zero) throw new InvalidDataException("Negative integer: " + key);
        return n;
    }

    private static HashSet<string> ToStringSet(List<RVal> items)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (RVal item in items)
        {
            if (!item.IsStr) throw new InvalidDataException("Expected string element.");
            set.Add(item.StrVal);
        }
        return set;
    }

    private static string CanonicalKey(RVal? v) => v == null ? "null" : ReceiptJson.Canonical(v);

    private static string FormatTurn4(BigInteger turn)
    {
        string s = turn.ToString(CultureInfo.InvariantCulture);
        return s.Length < 4 ? s.PadLeft(4, '0') : s;
    }

    private static void Inc(Dictionary<string, long> map, string key, long delta = 1)
    {
        if (delta <= 0) return;
        map[key] = map.TryGetValue(key, out long cur) ? cur + delta : delta;
    }

    private static void MergeCounts(Dictionary<string, long> dst, Dictionary<string, long> src)
    {
        foreach (var kv in src)
        {
            Inc(dst, kv.Key, kv.Value);
        }
    }

    private static void WriteCounts(StringBuilder sb, Dictionary<string, long> map)
    {
        sb.Append('{');
        bool first = true;
        foreach (string key in map.Keys.OrderBy(k => k, StringComparer.Ordinal))
        {
            if (!first) sb.Append(',');
            first = false;
            ReceiptJson.AppendQuoted(sb, key);
            sb.Append(':').Append(map[key].ToString(CultureInfo.InvariantCulture));
        }
        sb.Append('}');
    }
}
