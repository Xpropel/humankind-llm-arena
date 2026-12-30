using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

public static partial class CoverageGatePort
{
    public const string BaseSha = "a488b1347099b5f408d63494bd6dc76f1208d31c80005f326002c5b2ceb543cf";
    public const string CampaignMode = "--player-campaign";

    public static readonly string[] Systems =
    {
        "Religion", "LateWarTelemetry", "Economy", "LateSocietyEconomy", "Technology",
        "WondersAndProjects", "Settlements", "Map", "CultureAndCivics", "Military", "Diplomacy",
        "EraAndCulture", "EventsAndNotifications"
    };

    public static readonly IReadOnlyDictionary<string, string> Modes = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [CampaignMode] = "实机玩家逐回合（存活受控席）",
        ["--player-trial"] = "实机玩家试验（起止帧）",
        ["--battle-phases"] = "实机战斗阶段（仅覆盖）",
        ["--scenarios"] = "实机受控场景（仅覆盖）",
        ["--openings"] = "实机独立重载（仅覆盖）",
        ["--live"] = "实机",
        ["--journey"] = "实机连续观察（同一实例）"
    };

    public static readonly HashSet<string> IdKeys = new HashSet<string>(StringComparer.Ordinal)
    {
        "Host", "Bridge", "Contracts", "Simulation", "Client", "ManualsSha256"
    };

    public static readonly HashSet<string> DlcExpansionModels = new HashSet<string>(StringComparer.Ordinal)
    {
        "ActiveInfiltrationDto", "CongressBallotTallyDto", "CongressKnownBallotDto", "CongressOptionDto",
        "ConsulateAgreementDto", "ConsulateOption", "ConsulatePropositionDto", "DemilitarizationState",
        "IdeologicalConsensusDto", "InfiltrationGainsDto", "InternationalCivicVoteDto",
        "InternationalCrisisVoteDto", "LeverageActionDto", "StealthIntelSightingDto"
    };

    public static readonly HashSet<string> DlcDetectionModels = new HashSet<string>(StringComparer.Ordinal)
    {
        "ConsulateAgreementDto", "LeverageActionDto", "InternationalCivicVoteDto", "InternationalCrisisVoteDto"
    };

    public static readonly HashSet<(string Model, string Field)> DlcExpansionFields = new HashSet<(string, string)>
    {
        ("DiplomacyCompleteState", "Demilitarization"),
        ("DiplomaticActionOptionDto", "OtherEmpiresLeverageGain"),
        ("EmbassyConflictDto", "InternationalCrisisWinnerEmpireIndex"),
        ("GrievanceOpportunityDto", "LeveragePointGain"),
        ("GrievanceOpportunityDto", "LeveragePointGainExact"),
        ("InternationalVoteStateDto", "ActiveCivicVote"),
        ("InternationalVoteStateDto", "CivicVoteDataComplete"),
        ("InternationalVoteStateDto", "ConsensusDataComplete"),
        ("InternationalVoteStateDto", "CrisisDataComplete"),
        ("MajorDiplomaticRelationDto", "ConsulateOrderProposeInfluence"),
        ("MajorDiplomaticRelationDto", "ConsulatePanelProposeInfluence"),
        ("MajorDiplomaticRelationDto", "DestroyConsulateMoneyPenaltyExact"),
        ("MajorDiplomaticRelationDto", "InstantMoraleGainByLeverageActionReduceWar"),
        ("MajorDiplomaticRelationDto", "LastTurnInExpelArmyLeverageAction"),
        ("MajorDiplomaticRelationDto", "LeverageActionPointNetExact"),
        ("MajorDiplomaticRelationDto", "LeverageBonusFromExploitedConsulateExact"),
        ("MajorDiplomaticRelationDto", "LeverageUsedThisTurn"),
        ("MajorDiplomaticRelationDto", "MarkArmiesUnwelcomedDurationExact"),
        ("MajorDiplomaticRelationDto", "MyLeverageStock"),
        ("MajorDiplomaticRelationDto", "MyLeverageStockExact"),
        ("MajorDiplomaticRelationDto", "PendingConsulateProposition"),
        ("MajorDiplomaticRelationDto", "RenounceGrievanceLeveragePoint"),
        ("MajorDiplomaticRelationDto", "RenounceGrievanceLeveragePointExact"),
        ("MajorDiplomaticRelationDto", "SharedDiplomatLeverageFactorExact"),
        ("MajorDiplomaticRelationDto", "SharedTechnologyCostReductionFactorExact"),
        ("MajorDiplomaticRelationDto", "SphereAgreementFoodBonusExact"),
        ("MajorDiplomaticRelationDto", "SphereAgreementProductionBonusExact"),
        ("UnitOperationsDto", "HackingRadius")
    };

    public static bool IsDlcExpansionField(string model, string field) =>
        DlcExpansionModels.Contains(model) || DlcExpansionFields.Contains((model, field));

    public static string ReadReleaseVersion(string repoRoot)
    {
        string propsPath = Path.Combine(repoRoot, "Directory.Build.props");
        var doc = XDocument.Load(propsPath);
        string? ver = doc.Root?.Element("PropertyGroup")?.Element("ArenaReleaseVersion")?.Value;
        Require(!string.IsNullOrEmpty(ver) && Regex.IsMatch(ver, @"\A[0-9]+\.[0-9]+\.[0-9]+\z"),
            "Missing or invalid ArenaReleaseVersion");
        return ver!;
    }

    public static Dictionary<(string Model, string Field), BaselineEntry> LoadBaseline(string repoRoot)
    {
        string basePath = Path.Combine(repoRoot, "tools", "PlayerDataAudit", "baseline-0618.csv");
        byte[] raw = File.ReadAllBytes(basePath);
        string baseText;
        try { baseText = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(raw); }
        catch (DecoderFallbackException ex) { throw new InvalidDataException("invalid UTF-8 in baseline-0618.csv: " + ex.Message); }
        string baseLfText = baseText.Replace("\r\n", "\n");
        byte[] lf = Encoding.UTF8.GetBytes(baseLfText);
        Require(Sha256Lower(lf) == BaseSha, "frozen 0.6.18 denominator modified");
        var parsed = ParseCsvWithHeader(baseLfText);
        var map = new Dictionary<(string Model, string Field), BaselineEntry>(parsed.Count);
        int sum = 0;
        foreach (var r in parsed)
        {
            string model = r["Model"];
            string field = r["Field"];
            string domain = r["Domain"];
            if (!ParseIntCell(r, "Baseline", out int b))
                throw new InvalidDataException("invalid baseline integer");
            map[(model, field)] = new BaselineEntry(domain, b);
            sum += b;
        }
        Require(map.Count == 3011 && sum == 2259, "unknown baseline");
        return map;
    }

    private static Dictionary<string, object?>? ValidateCampaignScope(JsonElement receipt, string mode, int n, out int adjacentSeatTurns)
    {
        adjacentSeatTurns = 0;
        bool hasCampaign = receipt.TryGetProperty("Campaign", out var r);
        if (mode != CampaignMode)
        {
            Require(!hasCampaign, "unexpected campaign evidence");
            return null;
        }
        Require(hasCampaign && r.ValueKind == JsonValueKind.Object, "missing campaign scope or original archive hash");
        int schema = ReadStrictInt(r, "Schema");
        string boundary = ReadStrictString(r, "Boundary");
        string archiveSha = ReadStrictString(r, "ArchiveSha256");
        Require(schema == 1 && (boundary == "HeldAtStop" || boundary == "NativeScoreboard") && IsHexText(archiveSha, 64),
            "missing campaign scope or original archive hash");

        long fpVer = ReadStrictLong(r, "FingerprintVersion");
        long firstTurn = ReadStrictLong(r, "FirstTurn");
        long lastTurn = ReadStrictLong(r, "LastTurn");
        long turns = ReadStrictLong(r, "TurnsPlayed");
        long obsUntil = ReadStrictLong(r, "ObservedUntilTurn");
        long endFrame = ReadStrictLong(r, "EndFrame");
        int seats = ReadStrictInt(r, "NumberOfMajorEmpires");
        int players = ReadStrictInt(r, "AssignedPlayers");
        int adj = ReadStrictInt(r, "AdjacentSeatTurns");
        long cont = ReadStrictLong(r, "Continuations");
        bool allSelected = ReadStrictBool(r, "AllMajorSeatsSelected");
        string witness = ReadStrictString(r, "ManualControlWitness");

        if (!(r.TryGetProperty("LivingPerTurn", out var sizesEl) && sizesEl.ValueKind == JsonValueKind.Array))
            throw new InvalidDataException("incomplete or contradictory campaign");
        var sizes = new List<int>();
        int sumSizes = 0;
        foreach (var item in sizesEl.EnumerateArray())
        {
            if (!(item.ValueKind == JsonValueKind.Number && item.TryGetInt32(out int sz) && sz >= 1 && sz <= players))
                throw new InvalidDataException("incomplete or contradictory campaign");
            sizes.Add(sz);
            sumSizes += sz;
        }
        long turnDiff = obsUntil - lastTurn;
        bool obsOk = boundary == "HeldAtStop" ? turnDiff == 1 : (turnDiff == 0 || turnDiff == 1);
        string expectedWitness = fpVer >= 13 ? "HookBound" : "LegacyNoHookEvidence";
        Require(seats >= 2 && seats <= 10 && players >= 1 && players <= seats && allSelected == (players == seats)
            && firstTurn >= 0 && turns >= 1 && lastTurn == checked(firstTurn + turns - 1) && obsOk
            && endFrame >= 0 && fpVer >= 12 && cont >= 0
            && (witness == "NotRequested" || witness == expectedWitness)
            && sizes.Count == turns && sizes[0] == players && sumSizes == n,
            "incomplete or contradictory campaign");

        int lower = 0, upper = 0;
        for (int i = 0; i + 1 < sizes.Count; i++)
        {
            lower += Math.Max(0, sizes[i] + sizes[i + 1] - players);
            upper += Math.Min(sizes[i], sizes[i + 1]);
        }
        Require(adj >= lower && adj <= upper, "invalid adjacent seat count");
        adjacentSeatTurns = adj;

        var copy = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var p in r.EnumerateObject())
            copy[p.Name] = p.Value.Clone();
        return copy;
    }

    internal static CheckedAuditFile ReadCheckedFile(string csvPath, string expectedRelease)
    {
        string receiptPath = csvPath + ".evidence.json";
        byte[] receiptBytes = File.ReadAllBytes(receiptPath);
        var receiptSpan = receiptBytes.AsSpan().StartsWith(new byte[] { 0xEF, 0xBB, 0xBF }) ? receiptBytes.AsSpan(3) : receiptBytes.AsSpan();
        string receiptText;
        try { receiptText = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(receiptSpan); }
        catch (DecoderFallbackException ex) { throw new InvalidDataException("invalid UTF-8 in evidence receipt: " + ex.Message); }
        var receipt = ParseStrictJsonElement(receiptText);
        Require(receipt.ValueKind == JsonValueKind.Object, "receipt must be a JSON object");
        Require(ReadStrictInt(receipt, "Schema") == 1, "uncertified sample mode");
        string mode = ReadStrictString(receipt, "Mode");
        Require(Modes.ContainsKey(mode), "uncertified sample mode");
        string version = ReadStrictString(receipt, "Version");
        Require(version == expectedRelease, "unsupported release");
        if (!(receipt.TryGetProperty("Build", out var buildEl) && buildEl.ValueKind == JsonValueKind.Object))
            throw new InvalidDataException("invalid module identity");
        var build = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var p in buildEl.EnumerateObject())
        {
            Require(p.Value.ValueKind == JsonValueKind.String, "invalid module identity");
            build[p.Name] = p.Value.GetString() ?? string.Empty;
        }
        Require(build.Count == IdKeys.Count && IdKeys.All(k => build.ContainsKey(k) && IsHexText(build[k], k == "ManualsSha256" ? 64 : 32)),
            "invalid module identity");

        byte[] raw = File.ReadAllBytes(csvPath);
        string sha = ReadStrictString(receipt, "Sha256");
        Require(Sha256Lower(raw) == sha.ToLowerInvariant(), "CSV has changed since collection");

        int n = ReadStrictInt(receipt, "Frames");
        if (!(n >= 2 && receipt.TryGetProperty("FrameKeys", out var fkEl) && fkEl.ValueKind == JsonValueKind.Array))
            throw new InvalidDataException("inconsistent frame identities");
        var frameKeys = new List<string>();
        var fkLower = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in fkEl.EnumerateArray())
        {
            Require(item.ValueKind == JsonValueKind.String, "inconsistent frame identities");
            string fk = item.GetString() ?? string.Empty;
            Require(IsHexText(fk, 64) && fkLower.Add(fk.ToLowerInvariant()), "inconsistent frame identities");
            frameKeys.Add(fk);
        }
        Require(frameKeys.Count == n, "inconsistent frame identities");

        var campaign = ValidateCampaignScope(receipt, mode, n, out int adjTurns);
        var csvSpan = raw.AsSpan().StartsWith(new byte[] { 0xEF, 0xBB, 0xBF }) ? raw.AsSpan(3) : raw.AsSpan();
        string csvText;
        try { csvText = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(csvSpan); }
        catch (DecoderFallbackException ex) { throw new InvalidDataException("invalid UTF-8 in CSV: " + ex.Message); }
        var csvRows = ParseCsvWithHeader(csvText);
        var rows = new Dictionary<(string Model, string Field), CsvCounter>(csvRows.Count);
        string expectedModeLabel = Modes[mode];
        bool allowsPairs = mode == "--live" || mode == "--journey" || mode == "--player-trial" || mode == CampaignMode;
        foreach (var r in csvRows)
        {
            string model = r.TryGetValue("类型", out var mv) ? mv : string.Empty;
            string field = r.TryGetValue("属性", out var fv) ? fv : string.Empty;
            var key = (model, field);
            Require(!string.IsNullOrEmpty(model) && !string.IsNullOrEmpty(field) && !rows.ContainsKey(key),
                "empty or repeated field identity");
            if (!(ParseIntCell(r, "非空帧数含真零和假", out int nn) &&
                  ParseIntCell(r, "出现帧数", out int seen) &&
                  ParseIntCell(r, "值变化次数", out int changed) &&
                  ParseIntCell(r, "同席同对象相邻回合可比对数", out int pairs) &&
                  ParseIntCell(r, "样本总帧数", out int totalFrames) &&
                  ParseIntCell(r, "非空且非零样例帧数", out int nonZero)))
                throw new InvalidDataException("inconsistent evidence counters");
            if (!(r.TryGetValue("样本来源", out var srcLabel) && srcLabel == expectedModeLabel && totalFrames == n &&
                  nonZero >= 0 && nonZero <= nn && nn <= seen && seen <= n &&
                  changed >= 0 && changed <= pairs && (nn > 0 || pairs == 0) &&
                  (allowsPairs || pairs == 0) &&
                  (campaign == null || pairs == 0 || (adjTurns > 0 && nn >= 2))))
                throw new InvalidDataException("inconsistent evidence counters");
            rows[key] = new CsvCounter(nn, pairs, changed, seen, nonZero, ReadOptionalTierDiag(r, n, nn));
        }

        if (campaign != null)
        {
            if (!(rows.TryGetValue(("TurnMetaAndVictoryState", "Turn"), out var turnRow) && turnRow.NonNull == n && turnRow.Pairs == adjTurns && turnRow.Changes == adjTurns &&
                  rows.TryGetValue(("TurnMetaAndVictoryState", "EmpireIndex"), out var empRow) && empRow.NonNull == n && empRow.Pairs == adjTurns && empRow.Changes == 0 &&
                  rows.TryGetValue(("TurnMetaAndVictoryState", "IsAlive"), out var aliveRow) && aliveRow.NonNull == n && aliveRow.Pairs == adjTurns && aliveRow.Changes == 0))
                throw new InvalidDataException("opening counts do not match player or adjacent turn evidence");
        }
        int expectedFieldCount = ReadStrictInt(receipt, "Fields");
        Require(expectedFieldCount == rows.Count && rows.Count > 0, "incomplete audit");
        return new CheckedAuditFile { Mode = mode, Version = version, Frames = n, Sha256 = sha, Build = build, FrameKeys = frameKeys, Campaign = campaign, Rows = rows };
    }

    private static Dictionary<string, string> NormBuild(Dictionary<string, string> build) =>
        IdKeys.ToDictionary(k => k, k => build[k].ToLowerInvariant(), StringComparer.Ordinal);

    public static (CoverageReport Report, List<CoverageFieldRow> Fields) Assess(
        string repoRoot, IReadOnlyList<string> paths, bool canonicalOrder = false, bool mergedMode = false, string? actionReceiptsPath = null)
    {
        var baseMap = LoadBaseline(repoRoot);
        string release = ReadReleaseVersion(repoRoot);
        var rows = new Dictionary<(string Model, string Field), CoverageFieldRow>(baseMap.Count);
        foreach (var kv in baseMap)
            rows[kv.Key] = new CoverageFieldRow { Domain = kv.Value.Domain, Model = kv.Key.Model, Field = kv.Key.Field, Baseline = kv.Value.Baseline };

        var loaded = paths.Select(p => (File: ReadCheckedFile(p, release), Path: p)).ToList();
        if (canonicalOrder)
            loaded.Sort((a, b) =>
            {
                int cmp = string.Compare(a.File.Sha256.ToLowerInvariant(), b.File.Sha256.ToLowerInvariant(), StringComparison.Ordinal);
                return cmp != 0 ? cmp : string.Compare(Path.GetFileName(a.Path), Path.GetFileName(b.Path), StringComparison.Ordinal);
            });

        var seenFrames = new HashSet<string>(StringComparer.Ordinal);
        Dictionary<string, string>? build = null;
        Dictionary<string, string>? normBuild = null;
        string? version = null;
        HashSet<(string, string)>? schemaKeys = null;
        var sources = new List<CoverageSourceEntry>();
        var extraRows = new Dictionary<(string Model, string Field), CoverageFieldRow>();
        var tierAcc = new Dictionary<(string Model, string Field), TierMergeState>(baseMap.Count);

        foreach (var item in loaded)
        {
            var meta = item.File;
            var metaNorm = NormBuild(meta.Build);
            if (build == null)
            {
                build = meta.Build;
                normBuild = metaNorm;
                version = meta.Version;
                schemaKeys = new HashSet<(string, string)>(meta.Rows.Keys);
            }
            else
            {
                Require(meta.Version == version, "cross-build merge rejected: release version differs");
                Require(metaNorm["Bridge"] == normBuild!["Bridge"], "cross-build merge rejected: Bridge MVID differs");
                Require(IdKeys.All(k => metaNorm[k] == normBuild[k]), "cross-build merge rejected: Build identity differs");
                Require(schemaKeys!.SetEquals(meta.Rows.Keys), "mixed builds or schema drift");
            }
            foreach (string fk in meta.FrameKeys)
                Require(seenFrames.Add(fk.ToLowerInvariant()), "duplicate observations under one or more names");
            var src = new CoverageSourceEntry { Mode = meta.Mode, Frames = meta.Frames, Sha256 = meta.Sha256, Name = Path.GetFileName(item.Path), Campaign = meta.Campaign };
            sources.Add(src);
            int srcIdx = sources.Count;
            foreach (var kv in meta.Rows)
            {
                if (rows.TryGetValue(kv.Key, out var row))
                {
                    row.Present = true; row.Frames += kv.Value.NonNull; row.Pairs += kv.Value.Pairs; row.Changes += kv.Value.Changes;
                    if (kv.Value.NonNull > 0) row.Sources.Add(srcIdx);
                    RecordTierObservation(tierAcc, kv.Key, kv.Value);
                }
                else
                {
                    if (!extraRows.TryGetValue(kv.Key, out var er))
                        extraRows[kv.Key] = er = new CoverageFieldRow { Model = kv.Key.Model, Field = kv.Key.Field };
                    er.Frames += kv.Value.NonNull; er.Pairs += kv.Value.Pairs; er.Changes += kv.Value.Changes;
                }
            }
        }
        Require(sources.Count > 0, "supply at least one verified audit");

        var fields = rows.Values.ToList();
        ApplyTierClassifications(fields, tierAcc, actionReceiptsPath);
        var restrictions = ExposureLimitsPort.BuildReasons(baseMap);
        bool dlcObserved = fields.Any(r => r.Frames > 0 && DlcDetectionModels.Contains(r.Model));
        var inactiveDlc = new HashSet<(string, string)>(
            fields.Where(r => !dlcObserved && !restrictions.ContainsKey((r.Model, r.Field)) && IsDlcExpansionField(r.Model, r.Field))
                  .Select(r => (r.Model, r.Field)));

        CoverageGroupSummary Summarize(List<CoverageFieldRow> group, bool includeThresholds)
        {
            int n = group.Count;
            int obs = group.Count(x => x.Frames > 0);
            int rest = group.Count(x => restrictions.ContainsKey((x.Model, x.Field)));
            int inac = group.Count(x => inactiveDlc.Contains((x.Model, x.Field)));
            int eligTotal = n - rest - inac;
            int eligObs = group.Count(x => x.Frames > 0 && !restrictions.ContainsKey((x.Model, x.Field)) && !inactiveDlc.Contains((x.Model, x.Field)));
            int unexp = group.Count(x => x.Frames > 0 && restrictions.ContainsKey((x.Model, x.Field)));
            int needed = Math.Max(0, (99 * n + 99) / 100 - obs);
            int eligNeeded = Math.Max(0, (99 * eligTotal + 99) / 100 - eligObs);
            return new CoverageGroupSummary
            {
                Baseline = group.Sum(x => x.Baseline), Observed = obs, Total = n, RawPct = RoundPct(obs, n),
                Absent = group.Count(x => !x.Present), Changed = group.Count(x => x.Changes > 0), Comparable = group.Count(x => x.Pairs > 0),
                Missing = n - obs, Needed = includeThresholds ? needed : (int?)null, Meets99 = includeThresholds ? (n > 0 && 100 * obs >= 99 * n) : (bool?)null,
                RestrictedByPolicy = rest, InactiveDlc = inac, EligibleObserved = eligObs, EligibleTotal = eligTotal,
                EligiblePct = eligTotal > 0 ? RoundPct(eligObs, eligTotal) : 100.0,
                EligibleNeeded = includeThresholds ? eligNeeded : (int?)null,
                EligibleMeets99 = includeThresholds ? (eligTotal > 0 && 100 * eligObs >= 99 * eligTotal && unexp == 0) : (bool?)null,
                UnexpectedRestricted = unexp,
                Tiers = BuildTierSummary(group, tierAcc, actionReceiptsPath != null)
            };
        }

        var systemSet = new HashSet<string>(Systems, StringComparer.Ordinal);
        var systems = Systems.ToDictionary(d => d, d => Summarize(fields.Where(r => r.Domain == d).ToList(), true), StringComparer.Ordinal);
        var extraList = extraRows.Values.ToList();
        int extraObs = extraList.Count(x => x.Frames > 0);
        var extraByModel = extraList.Select(x => x.Model).Distinct(StringComparer.Ordinal).OrderBy(m => m, StringComparer.Ordinal)
            .ToDictionary(m => m, m => { var grp = extraList.Where(x => x.Model == m).ToList(); return new AdditionalModelSummary { Total = grp.Count, Observed = grp.Count(x => x.Frames > 0), Changed = grp.Count(x => x.Changes > 0) }; }, StringComparer.Ordinal);

        var report = new CoverageReport
        {
            Schema = 1, Version = version!, Build = build!, Frames = seenFrames.Count,
            ResearchTable = Summarize(fields.Where(r => systemSet.Contains(r.Domain)).ToList(), false),
            OtherOriginal = Summarize(fields.Where(r => !systemSet.Contains(r.Domain)).ToList(), false),
            FrozenSha256 = BaseSha, Sources = sources, AllOriginal = Summarize(fields, true),
            DlcExpansionObserved = dlcObserved, AdditionalFields = schemaKeys!.Count(k => !baseMap.ContainsKey(k)),
            AdditionalFieldsSummary = new AdditionalFieldsSummaryDto { Total = extraList.Count, Observed = extraObs, Unobserved = extraList.Count - extraObs, Changed = extraList.Count(x => x.Changes > 0), Comparable = extraList.Count(x => x.Pairs > 0), ObservedPct = extraList.Count > 0 ? RoundPct(extraObs, extraList.Count) : 100.0, ByModel = extraByModel },
            Systems = systems,
            SampleThreshold = systems.Values.All(s => s.Meets99 == true),
            EligibleSampleThreshold = systems.Values.All(s => s.EligibleMeets99 == true)
        };
        if (mergedMode)
        {
            report.Merged = true; report.MergedSourceCount = sources.Count; report.MergedBridgeMvid = normBuild!["Bridge"];
            report.MergedSha256 = ComputeCanonicalMergeSha256(version!, normBuild, sources.Select(s => s.Sha256));
        }
        return (report, fields);
    }

    public static (CoverageReport Report, List<CoverageFieldRow> Fields) MergeSameBuild(string repoRoot, IReadOnlyList<string> paths, string? actionReceiptsPath = null)
    {
        Require(paths.Count >= 2, "supply at least two verified audits for --merge");
        return Assess(repoRoot, paths, canonicalOrder: true, mergedMode: true, actionReceiptsPath: actionReceiptsPath);
    }

    public static int RunCli(string repoRoot, string[] args, TextWriter? stdout = null, TextWriter? stderr = null)
    {
        var output = stdout ?? Console.Out; var err = stderr ?? Console.Error;
        var positional = new List<string>(); List<string>? mergeArgs = null;
        string? outPath = null; string? comparePath = null; string? receiptsPath = null; bool eligible = false; bool jsonMode = false;
        try
        {
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (a == "--eligible") eligible = true;
                else if (a == "--json") jsonMode = true;
                else if (a == "--out") { Require(i + 1 < args.Length, "--out requires path"); outPath = args[++i]; }
                else if (a == "--compare") { Require(i + 1 < args.Length, "--compare requires path"); comparePath = args[++i]; }
                else if (a == "--action-receipts") { Require(i + 1 < args.Length, "--action-receipts requires path"); receiptsPath = args[++i]; }
                else if (a == "--merge") { mergeArgs = new List<string>(); while (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal)) mergeArgs.Add(args[++i]); }
                else positional.Add(a);
            }
            (CoverageReport report, List<CoverageFieldRow> fields) res;
            if (mergeArgs != null) { var all = new List<string>(positional); all.AddRange(mergeArgs); res = MergeSameBuild(repoRoot, all, receiptsPath); }
            else { Require(positional.Count > 0, "supply at least one verified audit"); res = Assess(repoRoot, positional, actionReceiptsPath: receiptsPath); }
            if (comparePath != null) res.report.Comparison = CompareReports(res.report, ParseStrictJsonElement(File.ReadAllText(comparePath, Encoding.UTF8)));
            if (outPath != null) { Save(outPath, res.report, res.fields); WriteTiersCsv(outPath, res.fields); }
            bool passed = eligible ? res.report.EligibleSampleThreshold : res.report.SampleThreshold;
            if (jsonMode) { output.WriteLine(JsonSerializer.Serialize(res.report, PrettyJson)); return passed ? 0 : 1; }
            var ao = res.report.AllOriginal; var rt = res.report.ResearchTable; var oo = res.report.OtherOriginal;
            if (res.report.Merged == true) output.WriteLine($"Merged {res.report.MergedSourceCount} same-build audits | Bridge={res.report.MergedBridgeMvid} | MergedSha256={res.report.MergedSha256}");
            output.WriteLine($"Player frames {res.report.Frames} Original fields {ao.Observed} / {ao.Total} ({ao.RawPct:F2}%) | Eligible {ao.EligibleObserved} / {ao.EligibleTotal} ({ao.EligiblePct:F2}%) [RestrictedByPolicy={ao.RestrictedByPolicy}, InactiveDlc={ao.InactiveDlc}]");
            output.WriteLine($"Research table {rt.Observed} / {rt.Total} ({rt.RawPct:F2}%) | Eligible {rt.EligibleObserved} / {rt.EligibleTotal} ({rt.EligiblePct:F2}%) | outside table {oo.Observed} / {oo.Total} ({oo.RawPct:F2}%)");
            foreach (string name in Systems)
            {
                var r = res.report.Systems[name];
                string extra = eligible ? $" eligible_more_to_99%={r.EligibleNeeded}" : string.Empty;
                output.WriteLine($"{name} raw={r.Observed}/{r.Total} ({r.RawPct:F2}%) eligible={r.EligibleObserved}/{r.EligibleTotal} ({r.EligiblePct:F2}%) eligible99={r.EligibleMeets99} restricted={r.RestrictedByPolicy} inactive_dlc={r.InactiveDlc} changed={r.Changed} more_to_99%={r.Needed}{extra}");
            }
            var afs = res.report.AdditionalFieldsSummary;
            output.WriteLine($"Post-0.6.18 additional fields {afs.Observed} / {afs.Total} ({afs.ObservedPct:F2}%) across {afs.ByModel.Count} models");
            if (ao.Tiers != null) output.WriteLine(FormatTiersLine(ao.Tiers));
            if (res.report.Comparison is CoverageComparison cmp)
            {
                output.WriteLine($"Stage comparison raw_delta={cmp.RawDelta:+0;-0;+0} ({cmp.RawPctDelta:+0.00;-0.00;+0.00}%) eligible_delta={cmp.EligibleDelta:+0;-0;+0} ({cmp.EligiblePctDelta:+0.00;-0.00;+0.00}%) additional_delta={cmp.AdditionalDelta:+0;-0;+0}");
                foreach (string name in Systems)
                {
                    var sc = cmp.Systems[name];
                    if (sc.RawDelta != 0 || sc.EligibleDelta != 0) output.WriteLine($"  delta {name} raw_delta={sc.RawDelta:+0;-0;+0} eligible_delta={sc.EligibleDelta:+0;-0;+0}");
                }
            }
            output.WriteLine($"99% sample threshold {res.report.SampleThreshold} eligible99 threshold {res.report.EligibleSampleThreshold}");
            return passed ? 0 : 1;
        }
        catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is JsonException || ex is FormatException || ex is KeyNotFoundException || ex is ArgumentException || ex is InvalidOperationException || ex is OverflowException)
        {
            err.WriteLine(ex.Message);
            return 2;
        }
    }
}
