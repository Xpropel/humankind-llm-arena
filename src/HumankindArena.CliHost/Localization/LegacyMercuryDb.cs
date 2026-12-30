using System.Text;
using System.Text.RegularExpressions;

namespace HumankindArena.CliHost;

public static partial class OfficialEnglishLocalization
{
    private static readonly object LegacyMercuryDbGate = new();
    private static LegacyMercuryDbTables? _legacyMercuryDb;
    private static long _legacyMercuryDbAccessCount;

    private static readonly Regex LegacyCivicDefHeaderRx = new(
        @"(?<![A-Za-z0-9_%])Civics_[A-Za-z0-9]+(?![A-Za-z0-9_])",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex LegacyCivicChoiceTokenRx = new(
        @"^(Civics_[A-Za-z0-9]+)_Choice\d\d$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex LegacyCivicU16TokenRx = new(
        @"[A-Za-z0-9_%]{4,}",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private sealed class LegacyMercuryDbTables
    {
        public Dictionary<string, string> SimEffectsByKey { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> CompetitiveDeedTechByDef { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> NarrativeStatusScopeByEventAndStatus { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, (int DefaultDuration, bool IgnoreGameSpeed)> StatusDurationByName { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, int> NarrativeStatusForcedDurationByEventAndStatus { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, List<string>> CivicChoiceSupplementaryEffects { get; } = new(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// True only after a legacy archive fallback has actually loaded <c>mercurydatabases.assetbundle</c>.
    /// Live Bridge >= 0.6.20 prompt/panel renders use native Bridge DTO fields and pure text localization
    /// (<see cref="TextTables"/>) and MUST leave this <see langword="false"/>.
    /// </summary>
    public static bool IsLegacyMercuryDbLoaded => Volatile.Read(ref _legacyMercuryDb) != null;

    /// <summary>Monotonic count of accesses to <c>LegacyMercuryDbTables</c> (diagnostic/test hook).</summary>
    public static long LegacyMercuryDbAccessCount => Interlocked.Read(ref _legacyMercuryDbAccessCount);

    /// <summary>Resets the lazy legacy <c>mercurydatabases.assetbundle</c> cache for deterministic offline unit tests.</summary>
    public static void ResetLegacyMercuryDbForTest()
    {
        lock (LegacyMercuryDbGate)
            Volatile.Write(ref _legacyMercuryDb, null);
    }

    public static string? ResolveMercuryDatabasesBundlePath()
    {
        string? installDir = ResolveHumankindInstallDir();
        if (!string.IsNullOrWhiteSpace(installDir))
        {
            string direct = Path.Combine(installDir, "AssetBundles", "MercuryDatabases", "mercurydatabases.assetbundle");
            if (File.Exists(direct))
                return direct;
        }
        return new[]
            {
                Environment.GetEnvironmentVariable("HUMANKIND_INSTALL_DIR")?.Trim(),
                Environment.GetEnvironmentVariable("HUMANKIND_GAME_DIR")?.Trim(),
                @".local\HUMANKIND",
                @"C:\Program Files\Epic Games\Humankind",
                @"C:\Program Files (x86)\Steam\steamapps\common\Humankind"
            }
            .Where(d => !string.IsNullOrWhiteSpace(d))
            .Select(d => Path.Combine(d!, "AssetBundles", "MercuryDatabases", "mercurydatabases.assetbundle"))
            .FirstOrDefault(File.Exists);
    }

    internal static IReadOnlyDictionary<string, List<string>> GetLegacyCivicChoiceSupplementaryEffects() =>
        GetLegacyMercuryDb().CivicChoiceSupplementaryEffects;

    private static LegacyMercuryDbTables GetLegacyMercuryDb()
    {
        Interlocked.Increment(ref _legacyMercuryDbAccessCount);
        var existing = Volatile.Read(ref _legacyMercuryDb);
        if (existing != null)
            return existing;
        lock (LegacyMercuryDbGate)
        {
            existing = _legacyMercuryDb;
            if (existing != null)
                return existing;
            var loaded = LoadLegacyMercuryDbTables();
            Volatile.Write(ref _legacyMercuryDb, loaded);
            return loaded;
        }
    }

    private static LegacyMercuryDbTables LoadLegacyMercuryDbTables()
    {
        var dbTables = new LegacyMercuryDbTables();
        try
        {
            string? dbPath = ResolveMercuryDatabasesBundlePath();
            if (string.IsNullOrEmpty(dbPath) || !File.Exists(dbPath))
                return dbTables;

            var text = TextTables.Value;
            byte[] dbBytes = File.ReadAllBytes(dbPath);
            ParseUncompressedSimulationDescriptors(dbBytes, text.EnByKey, dbTables.SimEffectsByKey);
            ParseLegacyTraitCostModifiers(dbBytes, text.EnByKey, dbTables.SimEffectsByKey);
            ParseCivicBinaryEffects(dbBytes, text.EnByKey, dbTables.SimEffectsByKey);
            ParseCompetitiveDeedTechnologies(dbBytes, dbTables.CompetitiveDeedTechByDef);
            ParseNarrativeEventStatusScopes(dbBytes, text.EnByKey, dbTables.NarrativeStatusScopeByEventAndStatus);
            ParseStatusDefaultDurations(dbBytes, dbTables.StatusDurationByName);
            ParseNarrativeEventForcedStatusDurations(dbBytes, dbTables.NarrativeStatusForcedDurationByEventAndStatus);
            ParseCivicChoiceSupplementaryEffects(dbBytes, text.EnByKey, dbTables.CivicChoiceSupplementaryEffects);
        }
        catch (Exception ex)
        {
            System.Threading.Interlocked.Increment(ref _localizationLoadErrorCount);
            System.Threading.Volatile.Write(ref _lastLocalizationLoadError, $"legacyDb:{ex.GetType().Name}");
        }
        return dbTables;
    }

    /// <summary>
    /// Resolves a pure English localization description strictly from <see cref="TextTables"/>
    /// (<c>en-us-localization.assetbundle</c>) without ever loading <c>mercurydatabases.assetbundle</c>.
    /// Safe for live Bridge >= 0.6.20 views.
    /// </summary>
    public static string? ResolveOfficialLocalizationText(
        string? definitionName,
        int maxChars = 150,
        bool includeWonderExotics = false)
    {
        string def = definitionName?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(def)) return null;

        var t = TextTables.Value;
        string? ownTitle = ResolveOfficialTitle(def);
        string? locText = ResolveEnLocalizationDescription(t, def, ownTitle);
        string? wonderExotics = includeWonderExotics ? ResolveWonderExoticTooltips(t, def) : null;
        string? combined = !string.IsNullOrWhiteSpace(wonderExotics) ? wonderExotics : locText;
        if (string.IsNullOrWhiteSpace(combined))
            return null;
        return TruncateAtWordBoundary(combined, maxChars);
    }

    private static string? ResolveEnLocalizationDescription(TextBundleTables t, string def, string? ownTitle)
    {
        foreach (string candidateKey in EnumerateDescriptionKeys(def))
        {
            if (t.EnByKey.TryGetValue(candidateKey, out string? val) &&
                !string.IsNullOrWhiteSpace(val) &&
                !val.StartsWith("%", StringComparison.Ordinal))
            {
                if (IsUnresolvedTbdPlaceholder(val))
                    continue;
                string cleaned = CleanMarkup(val);
                if (string.IsNullOrWhiteSpace(cleaned)) continue;
                if (!string.IsNullOrEmpty(ownTitle) && cleaned.Equals(ownTitle, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (cleaned.Contains("{0}", StringComparison.Ordinal) || cleaned.Contains("{1}", StringComparison.Ordinal))
                    continue;
                return cleaned;
            }
        }
        return null;
    }

    private static void ParseCivicChoiceSupplementaryEffects(
        byte[] db,
        IReadOnlyDictionary<string, string> enByKey,
        Dictionary<string, List<string>> map)
    {
        if (db == null || db.Length < 64) return;
        string ascii = Encoding.ASCII.GetString(db);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match m in LegacyCivicDefHeaderRx.Matches(ascii))
        {
            string civic = m.Value;
            if (civic.EndsWith("Title", StringComparison.OrdinalIgnoreCase) ||
                civic.EndsWith("Description", StringComparison.OrdinalIgnoreCase) ||
                civic.EndsWith("Override", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            if (!TryResolveCivicBlobSpan(db, m.Index, civic.Length, out int blobStart, out int blobLen))
                continue;
            if (!Encoding.Unicode.GetString(db, blobStart, Math.Min(160, blobLen)).Contains("Choices", StringComparison.Ordinal) ||
                !seen.Add(civic))
            {
                continue;
            }

            var tokens = new List<(int Off, string Val)>(48);
            for (int par = 0; par <= 1 && blobLen - par >= 16; par++)
            {
                int byteLen = (blobLen - par) & ~1;
                if (byteLen < 16) continue;
                foreach (Match tm in LegacyCivicU16TokenRx.Matches(Encoding.Unicode.GetString(db, blobStart + par, byteLen)))
                {
                    string tv = tm.Value;
                    if (tv.StartsWith("Civics_", StringComparison.Ordinal) ||
                        tv.StartsWith("SimulationEventEffect_", StringComparison.Ordinal) ||
                        tv.StartsWith("%", StringComparison.Ordinal) ||
                        tv == "ActionType" ||
                        tv == "serializableValidNecessaryChoiceNames" ||
                        tv == "serializableValidForbiddenChoiceNames")
                    {
                        tokens.Add((blobStart + par + tm.Index * 2, tv));
                    }
                }
            }
            tokens.Sort((a, b) => a.Off.CompareTo(b.Off));

            string? curChoice = null, curEffKind = null;
            bool curEffHasOverride = false, seenUnlock = false, seenProhibit = false;
            foreach (var (off, v) in tokens)
            {
                if (v == "serializableValidNecessaryChoiceNames" || v == "serializableValidForbiddenChoiceNames")
                    break;
                var cm = LegacyCivicChoiceTokenRx.Match(v);
                if (cm.Success)
                {
                    if (!cm.Groups[1].Value.Equals(civic, StringComparison.OrdinalIgnoreCase)) break;
                    curChoice = v;
                    curEffKind = null;
                    curEffHasOverride = false;
                    continue;
                }
                if (curChoice == null) continue;
                if (v.StartsWith("SimulationEventEffect_", StringComparison.Ordinal))
                {
                    curEffKind = v;
                    curEffHasOverride = false;
                    if (v == "SimulationEventEffect_UnlockAction") seenUnlock = true;
                    else if (v == "SimulationEventEffect_ProhibitAction") seenProhibit = true;
                    continue;
                }
                if (v.StartsWith("%", StringComparison.Ordinal))
                {
                    bool skip = v.StartsWith("%EmpireNaming_", StringComparison.OrdinalIgnoreCase) ||
                                v.StartsWith("%Narrator_", StringComparison.OrdinalIgnoreCase) ||
                                v.StartsWith("%NarrativeEvent_", StringComparison.OrdinalIgnoreCase) ||
                                ((v.EndsWith("Title", StringComparison.OrdinalIgnoreCase) ||
                                  v.EndsWith("Description", StringComparison.OrdinalIgnoreCase)) &&
                                 !v.StartsWith("%ExoticDiplomaticAbility", StringComparison.OrdinalIgnoreCase) &&
                                 !v.StartsWith("%ActionType", StringComparison.OrdinalIgnoreCase));
                    string? res = skip ? null : ResolveCleanKeyFromEnDict(enByKey, v);
                    if (!string.IsNullOrWhiteSpace(res) && !res.Contains("{0}", StringComparison.Ordinal))
                    {
                        curEffHasOverride = true;
                        AddUniqueLegacyCivicEffect(map, curChoice, res);
                    }
                }
                else if (v == "ActionType" && off + 24 <= db.Length)
                {
                    bool isProhibit = curEffKind == "SimulationEventEffect_ProhibitAction";
                    bool isUnlock = !curEffHasOverride &&
                                    (curEffKind == "SimulationEventEffect_UnlockAction" ||
                                     (curEffKind == null && seenUnlock && !seenProhibit));
                    if ((isProhibit || isUnlock) &&
                        FormatLegacyCivicActionEffect(enByKey, isProhibit, BitConverter.ToInt32(db, off + 20)) is string formatted)
                    {
                        AddUniqueLegacyCivicEffect(map, curChoice, formatted);
                    }
                }
            }
        }
    }

    private static bool TryResolveCivicBlobSpan(byte[] db, int nameStart, int nameLen, out int blobStart, out int blobLen)
    {
        blobStart = nameStart;
        blobLen = 0;
        int lenPos = nameStart - 4;
        if (lenPos >= 0 && lenPos + 4 <= db.Length && BitConverter.ToInt32(db, lenPos) == nameLen)
        {
            int afterName = nameStart + ((nameLen + 3) & ~3);
            if (afterName + 8 <= db.Length)
            {
                int fmt = BitConverter.ToInt32(db, afterName);
                int len = BitConverter.ToInt32(db, afterName + 4);
                if (fmt == 0 && len >= 64 && len <= 40000 && afterName + 8 + len <= db.Length)
                {
                    blobStart = afterName + 8;
                    blobLen = len;
                    return true;
                }
            }
        }
        int fallbackSpan = Math.Min(9500, db.Length - nameStart);
        if (fallbackSpan >= 64)
        {
            blobStart = nameStart;
            blobLen = fallbackSpan;
            return true;
        }
        return false;
    }

    private static void AddUniqueLegacyCivicEffect(Dictionary<string, List<string>> map, string choiceName, string text)
    {
        if (!map.TryGetValue(choiceName, out var list)) map[choiceName] = list = new List<string>(3);
        if (!list.Any(x => x.Equals(text, StringComparison.OrdinalIgnoreCase))) list.Add(text);
    }

    private static string? ResolveCleanKeyFromEnDict(IReadOnlyDictionary<string, string> enByKey, string key)
    {
        if (string.IsNullOrWhiteSpace(key)) return null;
        if (enByKey.TryGetValue(key, out string? val) &&
            !string.IsNullOrWhiteSpace(val) &&
            !val.StartsWith("%", StringComparison.Ordinal))
        {
            string cleaned = CleanMarkup(val);
            if (!string.IsNullOrWhiteSpace(cleaned))
                return cleaned;
        }
        return null;
    }

    private static string? FormatLegacyCivicActionEffect(
        IReadOnlyDictionary<string, string> enByKey, bool isProhibit, int actionId)
    {
        string? actionKey = actionId switch
        {
            24 => "%ActionTypeForceOtherIntoSubmissionTitle",
            25 => "%ActionTypeBanishPopulationFromSettlementTitle",
            26 => "%ActionTypeSettlementProcessionTitle",
            31 => "%ActionTypeInquisitionOnSettlementTitle",
            34 => "%ActionTypeHolyWarTitle",
            _ => null
        };
        string? title = actionKey != null ? ResolveCleanKeyFromEnDict(enByKey, actionKey) : null;
        string? fmt = !string.IsNullOrWhiteSpace(title)
            ? ResolveCleanKeyFromEnDict(enByKey,
                isProhibit ? "%SimulationEventEffect_ProhibitActionFormat" : "%SimulationEventEffect_UnlockActionFormatNoTarget")
            : null;
        return string.IsNullOrWhiteSpace(fmt)
            ? null
            : (fmt.Contains("{0}", StringComparison.Ordinal)
                ? fmt.Replace("{0}", title!, StringComparison.Ordinal).Trim()
                : $"{fmt.Trim()} {title}");
    }
}
