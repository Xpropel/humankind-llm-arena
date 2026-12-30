using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

/// <summary>
/// Assembles the zero-estimation, human-parity 4-Layer Turn Prompt with unified [L1]..[L4] numbering:
///   - [L1]: Deterministic mechanics reference (manuals/00_core_rules_charter.md).
///   - [L2]: Complete non-map every-turn situational awareness across [L2.1]..[L2.9] (using
///     MandatoryDecisionService as single source of truth, arithmetic-consistent GrowthNet, and
///     adaptive City/Research build summaries that inline full menus only when queues are empty/short).
///   - [L3]: Incoming &amp; Recent Diplomatic Messages ([L3.1]).
///   - [L4]: Soft-capped (~2,000 chars/section) Multi-Section Cross-Turn Strategic Notebook ([L4.1]..[L4.6]).
/// </summary>
public static partial class TurnPromptAssembler
{
    public static (string PromptMarkdown, PromptTokenBreakdownDto Breakdown) Assemble(
        EmpireCompleteHumanView view,
        ManualRepository manualRepo,
        IReadOnlyList<string>? previousTurnRejections = null,
        string? runDirectory = null,
        int matchMaxTurns = 0,
        IReadOnlyDictionary<int, (int EraStarsCount, int EraStarsRequired)>? publicFameEraStars = null,
        string? endGameConditions = null,
        IReadOnlyDictionary<string, string>? excludedTools = null)
    {
        var (prompt, breakdown, _) = AssembleWithReport(
            view, manualRepo, previousTurnRejections, runDirectory, matchMaxTurns,
            publicFameEraStars, endGameConditions, excludedTools);
        return (prompt, breakdown);
    }

    /// <summary>
    /// Batch 3 (P12): assembles the turn prompt together with its per-section budget report. The prompt is built
    /// at natural verbosity first; if it exceeds <see cref="PromptBudget.SoftBudgetChars"/> the affected layers
    /// are deterministically rebuilt at guard level 1/2/3 until the prompt fits (see <see cref="PromptBudget"/>).
    /// The result is a pure function of the inputs (no timestamps/random/state), so the same turn+view+notebook
    /// always yields the same bytes, and the same-turn "assemble once, tool calls share the snapshot" semantics
    /// are unchanged (callers still invoke this exactly once per empire turn, in Round #1).
    /// </summary>
    public static (string PromptMarkdown, PromptTokenBreakdownDto Breakdown, PromptSectionReport Report) AssembleWithReport(
        EmpireCompleteHumanView view,
        ManualRepository manualRepo,
        IReadOnlyList<string>? previousTurnRejections = null,
        string? runDirectory = null,
        int matchMaxTurns = 0,
        IReadOnlyDictionary<int, (int EraStarsCount, int EraStarsRequired)>? publicFameEraStars = null,
        string? endGameConditions = null,
        IReadOnlyDictionary<string, string>? excludedTools = null)
    {
        var notebook = EmpireStrategicMemoryStore.LoadOrSeed(runDirectory, view);

        string prompt = string.Empty;
        string l1 = string.Empty, l2 = string.Empty, l3 = string.Empty, l4 = string.Empty;
        PromptSectionReport? report = null;
        bool charterDigestUsed = false;
        for (int guardLevel = 0; guardLevel <= PromptBudget.MaxGuardLevel; guardLevel++)
        {
            var verbosity = PromptVerbosity.ForLevel(guardLevel);
            l2 = BuildLayer2ComprehensiveHudState(
                view, previousTurnRejections, matchMaxTurns, publicFameEraStars, endGameConditions, excludedTools, verbosity);
            l4 = StrategicNotebookPromptRenderer.RenderForPrompt(notebook, verbosity);
            l4 = CapTextAtLineBoundary(l4, verbosity.MaxL4TotalChars,
                "view_panel(tab=\"notes\") for the full notebook");

            // Round 14 (OPT 3.4) + Batch 3 fairness: [L1] must be IDENTICAL for all four empires on the
            // same turn (never dependent on per-empire [L2]/[L4] size). Live Bridge v0.6.20+ matches
            // uniformly use the compact ~4.4K [L1] digest across all four seats (full charter remains
            // one call away via `read_manual("00_core_rules_charter")`, saving ~11K chars/turn), while
            // legacy pre-0.6.20 archival fixtures keep the full charter for backward test compatibility.
            bool useL1Digest = ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 20);
            charterDigestUsed = useL1Digest;
            l1 = BuildLayer1Charter(manualRepo, useL1Digest);
            // Three separators plus the final line break below. Protect the receiving
            // player's own HUD and notebook before fitting any player-authored letters.
            int framing=3*3+13*Environment.NewLine.Length;
            l3=BuildLayer3DiplomacyMessages(view,PromptBudget.SoftBudgetChars-
                l1.Length-l2.Length-l4.Length-framing);

            var full = new StringBuilder(l1.Length + l2.Length + l3.Length + l4.Length + 128);
            full.AppendLine(l1);
            full.AppendLine();
            full.AppendLine("---");
            full.AppendLine();
            full.AppendLine(l2);
            full.AppendLine();
            full.AppendLine("---");
            full.AppendLine();
            full.AppendLine(l3);
            full.AppendLine();
            full.AppendLine("---");
            full.AppendLine();
            full.AppendLine(l4);
            prompt = full.ToString();

            report = PromptBudget.Measure(prompt);
            report.GuardLevel = guardLevel;
            if (guardLevel > 0)
                report.GuardDemotions.AddRange(PromptBudget.DescribeGuardDemotions(guardLevel));
            if (report.TotalChars <= PromptBudget.SoftBudgetChars)
                break;
        }

        report ??= PromptBudget.Measure(prompt);
        if (report.TotalChars > PromptBudget.TargetUserPromptChars)
            prompt = PromptBudget.ApplyHardCeilingTrim(prompt, report);

        var breakdown = new PromptTokenBreakdownDto
        {
            EmpireIndex = view.Meta.EmpireIndex,
            Turn = view.Meta.Turn,
            Layer1CharterTokens = ManualRepository.EstimateTokens(l1),
            Layer2StateAndFeedTokens = ManualRepository.EstimateTokens(l2),
            Layer3DiplomacyAndNotesTokens = ManualRepository.EstimateTokens(l3),
            Layer4MemoryAndActionsTokens = ManualRepository.EstimateTokens(l4),
            TotalChars = prompt.Length,
            TotalEstimatedTokens = ManualRepository.EstimateTokens(prompt),
            RecommendedTier2Topics = DetermineContextualManualTopics(view, charterDigestUsed)
        };
        return (prompt, breakdown, report);
    }

    /// <summary>
    /// Deterministically caps a rendered section at a hard character limit, trimming whole lines from the tail
    /// and appending an on-demand retrieval pointer (never cutting mid-line/mid-token).
    /// </summary>
    internal static string CapTextAtLineBoundary(string? text, int maxChars, string retrievalHint)
    {
        if (string.IsNullOrEmpty(text) || text.Length <= maxChars) return text ?? string.Empty;
        int cut = maxChars;
        while (cut > 0 && text[cut - 1] != '\n') cut--;
        if (cut <= 0)
        {
            cut = maxChars;
            int minWs = Math.Max(1, maxChars / 2);
            while (cut > minWs && !char.IsWhiteSpace(text[cut - 1])) cut--;
            if (cut <= minWs) cut = maxChars;
        }
        string head = text[..cut].TrimEnd();
        string notice = $"\n- *[compacted to the prompt budget — full detail: {retrievalHint}]*";
        if (head.Length + notice.Length > maxChars + 120)
            head = head[..Math.Max(0, maxChars - notice.Length - 1)];
        return head + notice;
    }

    /// <summary>
    /// Applies the deterministic per-[L2.x] character caps (recon P5–P10 + P12 guard levels) to the text
    /// emitted by one section builder. Each cap trims whole tail lines and keeps a retrieval pointer, so the
    /// layer header and the leading decision-critical lines are always preserved.
    /// </summary>
    private static string CapLayer2SectionGroup(string text, PromptVerbosity verbosity, PromptBudgetPolicy? policy = null)
    {
        if (string.IsNullOrEmpty(text)) return text;
        int level = verbosity.Level;
        bool hi = policy?.IsHighCapacity == true;

        var (l22Hi, l23Hi, l25Hi, l26Hi, l27Hi, l28Hi) = hi ? policy!.ResolveL2SubSectionCaps(level) : (0, 0, 0, 0, 0, 0);
        int l21Cap = hi ? int.MaxValue : (level >= 3 ? 2_400 : int.MaxValue);
        int l22Cap = hi ? l22Hi : (level >= 2 ? 600 : PromptBudget.MaxL22Chars);
        int l23Cap = hi ? l23Hi : (level >= 3 ? 3_000 : (level >= 2 ? 4_200 : PromptBudget.MaxL23Chars));
        int l24Cap = hi ? policy!.ResolveL24Budget(level)
                   : (level >= 3 ? PromptBudget.MaxL24CharsGuardLevel3
                   : (level >= 2 ? PromptBudget.MaxL24CharsGuardLevel2
                   : 26_750));
        int l25Cap = hi ? l25Hi : (level >= 2 ? 1_200 : PromptBudget.MaxL25Chars);
        int l26Cap = hi ? l26Hi : (level >= 3 ? 2_200 : (level >= 2 ? 3_600 : PromptBudget.MaxL26Chars));
        int l27Cap = hi ? l27Hi : (level >= 2 ? 1_000 : PromptBudget.MaxL27Chars);
        int l28Cap = hi ? l28Hi : (level >= 3 ? 1_000 : (level >= 2 ? 1_800 : PromptBudget.MaxL28Chars));
        int l29Cap = hi ? policy!.ResolveL29CombinedCap(level) : PromptBudget.ResolveL29CombinedCap(level);

        return CapOrderedSubsections(text, new (string Key, int Cap, string Hint)[]
        {
            ("L2.1", l21Cap, "`view_panel(tab=\"diplomacy\")` / `view_panel(tab=\"military\")` for the full decision row"),
            ("L2.2", l22Cap, "`[L2.1]` hard locks + the matching `[L2.x]` domain section"),
            ("L2.3", l23Cap, "`view_panel(tab=\"cultures\")` / `view_panel(tab=\"economy\")`"),
            ("L2.4", l24Cap, "`view_panel(tab=\"cities\")` / `map_city`"),
            ("L2.5", l25Cap, "`view_panel(tab=\"research\")` / `read_manual(\"05\")`"),
            ("L2.6", l26Cap, "`view_panel(tab=\"civics\")` / `read_manual(\"05\")`"),
            ("L2.7", l27Cap, "`view_panel(tab=\"religion\")`"),
            ("L2.8", l28Cap, "`view_panel(tab=\"wonders\")`"),
            ("L2.9", l29Cap, "`view_panel(tab=\"military\")` / `view_panel(tab=\"diplomacy\")` / `map_atlas`")
        });
    }

    /// <summary>
    /// Splits a multi-[L2.x] section group on its markdown headers and caps each subsection independently.
    /// Deterministic and structure-preserving (only whole tail lines are removed).
    /// </summary>
    private static string CapOrderedSubsections(string text, (string Key, int Cap, string Hint)[] caps)
    {
        if (string.IsNullOrEmpty(text)) return text;

        var starts = new List<(string Key, int Index, int Cap, string Hint)>();
        foreach (var (key, cap, hint) in caps)
        {
            int idx = text.IndexOf("## [" + key + "]", StringComparison.Ordinal);
            if (idx >= 0)
                starts.Add((key, idx, cap, hint));
        }
        if (starts.Count == 0) return text;
        starts.Sort((a, b) => a.Index.CompareTo(b.Index));
        if (starts[0].Index > 0)
            starts.Insert(0, ("PREAMBLE", 0, int.MaxValue, string.Empty));

        var sb = new StringBuilder(text.Length);
        for (int i = 0; i < starts.Count; i++)
        {
            int begin = starts[i].Index;
            int end = i + 1 < starts.Count ? starts[i + 1].Index : text.Length;
            string chunk = text[begin..end];
            if (starts[i].Cap != int.MaxValue && chunk.Length > starts[i].Cap)
                chunk = CapTextAtLineBoundary(chunk, starts[i].Cap, starts[i].Hint) + "\n";
            sb.Append(chunk);
        }
        return sb.ToString().TrimEnd();
    }

    private static List<string> DetermineContextualManualTopics(EmpireCompleteHumanView view, bool charterDigestUsed = false)
    {
        var topics = new List<string>();
        if (charterDigestUsed)
            topics.Add("00_core_rules_charter");
        if (view.EraAndCulture.CurrentEraIndex == 0 || view.EraAndCulture.IsNextEraUnlocked==true)
            topics.Add("01_neolithic_and_era_evolution");
        if (view.Settlements.Any(s => s.IsInCrisis == true || s.AttachedTerritoryIndices.Count > 1))
            topics.Add("02_settlements_districts_and_economy");
        if (view.Military.ActiveBattles.Count > 0 ||
            LiveMapDatabase.GetSafeActiveSieges(view).Count > 0 ||
            view.Settlements.Any(s => s.ActiveSiege != null && !EnginePanelInspector.IsBridgeV063ZombieSiege(s.ActiveSiege, view)))
            topics.Add("03_military_movement_and_combat_commander");
        if (view.Diplomacy.Grievances.Count > 0 || view.Diplomacy.Demands.Count > 0 || view.Diplomacy.NumberOfWars > 0)
            topics.Add("04_diplomacy_grievances_and_war_support");
        return topics;
    }

    private static string BuildLayer1Charter(ManualRepository repo, bool useDigest)
    {
        if (useDigest)
        {
            const string eraAnchor = "- **Era-Advance Threshold Rule** (Ch.01). Use the observed score, threshold and reward for each current category.";
            string digest = BuildLayer1Digest();
            if (!digest.Contains("Era-Advance Threshold Rule", StringComparison.Ordinal) &&
                digest.Length + eraAnchor.Length + Environment.NewLine.Length <= PromptBudget.L1DigestMaxChars)
            {
                const string fullManualMarker = "- **Full rulebook (on demand)**";
                int insertAt = digest.IndexOf(fullManualMarker, StringComparison.Ordinal);
                digest = insertAt >= 0
                    ? digest.Insert(insertAt, eraAnchor + Environment.NewLine)
                    : digest + Environment.NewLine + eraAnchor;
            }
            return digest;
        }

        var sb = new StringBuilder(4096);
        sb.AppendLine("<!-- LAYER 1: DETERMINISTIC MECHANICS REFERENCE -->");
        var charter = repo.ReadChapter("00_core_rules_charter");
        if (charter != null && !string.IsNullOrWhiteSpace(charter.MarkdownContent))
            sb.AppendLine(charter.MarkdownContent.Trim());
        else
            sb.AppendLine("# [L1] HUMANKIND Deterministic Mechanics Reference");
        return sb.ToString().TrimEnd();
    }

    internal sealed record HudPromptContext(
        EmpireCompleteHumanView View,
        HashSet<string> AppearedResources,
        IReadOnlyList<string>? PreviousTurnRejections,
        string SelfName,
        string CurCulture,
        IReadOnlyList<MandatoryDecisionItem> MandatoryItems,
        int MatchMaxTurns,
        IReadOnlyDictionary<int, (int EraStarsCount, int EraStarsRequired)>? PublicFameEraStars,
        string? EndGameConditions = null,
        IReadOnlyDictionary<string, string>? ExcludedTools = null,
        PromptVerbosity? Verbosity = null,
        PromptBudgetPolicy? Policy = null)
    {
        internal HudDetailPlan? DetailPlan {get;init;}
        internal List<(string Before,string After)>? QueuePlan => DetailPlan?.Queue;
        public PromptVerbosity Level => Verbosity ?? PromptVerbosity.Full;
        public PromptBudgetPolicy BudgetPolicy => Policy ?? PromptBudgetPolicy.Legacy80K;
    }

    /// <summary>
    /// Composable ordered pipeline of [L2] HUD sections. Each builder is a pure function of the prompt context
    /// (view + per-turn inputs + deterministic <see cref="PromptVerbosity"/>) and returns its already-capped
    /// [L2.x] text. To add a new prompt domain section, create a dedicated builder under Prompts/Sections/ and
    /// register it here.
    /// </summary>
    private static readonly IReadOnlyList<Func<HudPromptContext, string>> Layer2SectionPipeline =
        new Func<HudPromptContext, string>[]
        {
            BuildCoreAndEconomySections,
            BuildSettlementsSection,
            BuildSocietyAndWondersSections,
            BuildMilitaryAndDiplomacySection
        };

    private static string BuildLayer2ComprehensiveHudState(
        EmpireCompleteHumanView view,
        IReadOnlyList<string>? previousTurnRejections,
        int matchMaxTurns = 0,
        IReadOnlyDictionary<int, (int EraStarsCount, int EraStarsRequired)>? publicFameEraStars = null,
        string? endGameConditions = null,
        IReadOnlyDictionary<string, string>? excludedTools = null,
        PromptVerbosity? verbosity = null,
        PromptBudgetPolicy? policy = null,
        HudDetailPlan? detailPlan = null)
    {
        var sb = new StringBuilder(32768);
        var m = view.Meta;
        var ec = view.EraAndCulture;
        var appearedResources = LiveMapDatabase.BuildAppearedResourceSet(view);
        string selfName = OfficialEnglishLocalization.ToPureEnglishName(m.EmpireName, ec.CurrentFactionName);
        string curCulture = OfficialEnglishLocalization.FormatDefinitionLabel(ec.CurrentFactionLocalizedName, ec.CurrentFactionName);
        var mandatoryItems = MandatoryDecisionService.EvaluateAll(view);

        // Operator stop policy and the game's public end condition are independent.
        int experimentStop=matchMaxTurns;
        matchMaxTurns=m.EndGame is {TurnLimit: int observedLimit} clock && EndGameVisibility.HasPublicTurnLimit(clock)
            ? observedLimit : 0;
        var (_, isLastTurnBanner, isGameOverBanner, causeTagBanner) = ResolveEffectiveEndGameState(view);
        string turnBanner = isLastTurnBanner
            ? $"Turn {m.Turn}{(matchMaxTurns > 0 ? $" / {matchMaxTurns}" : string.Empty)} (**FINAL TURN**{causeTagBanner} — TurnsRemaining=`0`)"
            : (isGameOverBanner
                ? $"Turn {m.Turn}{(matchMaxTurns > 0 ? $" / {matchMaxTurns}" : string.Empty)} (**MATCH ENDED**)"
                : (matchMaxTurns > 0
                    ? $"Turn {m.Turn} / {matchMaxTurns} (TurnsRemaining=`{Math.Max(0, matchMaxTurns - m.Turn)}`)"
                    : $"Turn {m.Turn}"));
        sb.AppendLine($"<!-- LAYER 2: TURN {m.Turn} COMPLETE PLAYER SITUATIONAL OVERVIEW (EMPIRE #{m.EmpireIndex} — {selfName}) -->");
        sb.AppendLine($"# [L2] {turnBanner} Empire Situational Overview — Empire #{m.EmpireIndex} `{selfName}` ({curCulture}, Era {ec.CurrentEraIndex})");
        sb.AppendLine();

        if (experimentStop>0)
            sb.AppendLine($"- Experiment cutoff `T{experimentStop}` (operator schedule). Game limits are shown separately.");
        if (view.UnavailableSections is { Count: > 0 })
            sb.AppendLine($"**Snapshot incomplete** {string.Join(", ", view.UnavailableSections)}. Treat affected values and empty lists as unknown.");
        var ctx = new HudPromptContext(view, appearedResources, previousTurnRejections, selfName, curCulture, mandatoryItems, matchMaxTurns, publicFameEraStars, endGameConditions, excludedTools, verbosity, policy){DetailPlan=detailPlan};
        foreach (var buildSection in Layer2SectionPipeline)
        {
            string sectionText = CapLayer2SectionGroup(buildSection(ctx), verbosity ?? PromptVerbosity.Full, policy);
            if (!string.IsNullOrWhiteSpace(sectionText))
                sb.AppendLine(sectionText);
        }

        // Only unresolved labels are normalized at this stage. Amounts are already typed.
        return V065RenderFacts.SanitizeWithWarning(sb.ToString().TrimEnd());
    }

    private static string BuildLayer3DiplomacyMessages(EmpireCompleteHumanView view, int available, bool highCapacity = false)
    {
        const string heading="<!-- LAYER 3: DIPLOMATIC MESSAGES -->\n";
        return heading+DiplomaticMailbox.Render(view,null,prompt:true,reportPages:null,promptChars:available-heading.Length,pageSize:null,highCapacity:highCapacity);
    }

    // Render an unordered engine breakdown without mutating the DTO. Equal
    // magnitudes must have a stable tie-breaker *before* selecting the top
    // rows. Never add percentages, caps and additive amounts together.
    private static void AppendBreakdownLineIfPresent(
        StringBuilder sb,
        string title,
        List<PropertyBreakdownLineDto>? lines,
        int? topN = null,
        string? retrievalHint = null)
    {
        if (lines==null || lines.Count==0)return;
        var rows=EnginePanelInspector.CollapseAdditiveBreakdownRows(lines)
            .Select(r=>new { r.Text, r.Gain, Kind=r.Operation })
            .OrderBy(x=>x.Text,StringComparer.Ordinal).ToList();
        string more="";
        if (topN is >0 && rows.Count>topN.Value)
        {
            var ordered=rows.OrderByDescending(x=>x.Gain.HasValue ? Math.Abs(x.Gain.Value) : (decimal?)null)
                .ThenBy(x=>x.Text,StringComparer.Ordinal).ToList();
            rows=ordered.Take(topN.Value).ToList();
            var rest=ordered.Skip(topN.Value).ToList();
            more=$", Other({rest.Count})";
            if(rest.All(x=>x.Kind=="Add" && x.Gain.HasValue))
            {
                try { more+=" additive subtotal `"+CityReadings.Text(rest.Sum(x=>x.Gain!.Value),"+0.###;-0.###;0")+"`"; }
                catch(OverflowException){more+=" subtotal unavailable";}
            }
            if(!string.IsNullOrWhiteSpace(retrievalHint))more+=$" | _full: {retrievalHint}_";
            title+=$" (Top{topN.Value})";
        }
        string formatted=string.Join(", ",rows.Select(x=>x.Text));
        sb.AppendLine($"  - *{title}*: {formatted}{more}");
    }

    internal static string FormatCleanNotificationSummary(TurnNotificationDto n, int worldWidth, EmpireCompleteHumanView? view = null)
    {
        if (n.DataType=="BattleAftermathNotificationData" && view!=null)
        {
            var known=ParticipantAftermath.Recent(view).FirstOrDefault(r=>r.Notification==n.NotificationId);
            if (known!=null)return known.Summary;
            return "BattleAftermath. Check your military panel for the latest participant result.";
        }
        string formatted = FormatCleanNotificationSummaryBody(n, worldWidth, view);
        return NotificationReadout.AppendUnreportedEventTurnNote(formatted, n, view);
    }

    private static string FormatCleanNotificationSummaryBody(TurnNotificationDto n, int worldWidth, EmpireCompleteHumanView? view)
    {
        if (n.ObservedAtTurn.HasValue && (view==null || n.ViewerEmpireIndex!=view.Meta.EmpireIndex ||
            n.ObservedAtTurn!=view.Meta.Turn))return "Notification unavailable.";
        if (n.StaticDescription!=null && view!=null && SocietyVisibility.BoundNotice(view.Meta,n))
            return n.StaticDescription.Replace("\r\n"," ").Replace('\r',' ').Replace('\n',' ').Replace('\t',' ');
        string raw = n.ObservedAtTurn.HasValue ? NotificationReadout.Summary(n) :
            CleanEnglishText(n.Summary, n.DataType ?? n.Category ?? "Notification");
        // A retained notification has its own name and position. The current occupant
        // of that tile cannot identify the settlement at the time of the event.
        if (n.ObservedAtTurn.HasValue && NoticeNameScope.Member(n.Category) != null)
            return view != null && NoticeNameScope.Valid(view,n) ? raw : "Notification unavailable.";
        if (raw.Contains("Amplitude.Mercury.Interop.BattleAftermathInfo", StringComparison.OrdinalIgnoreCase))
            return "BattleAftermath (Inter-turn combat concluded — inspect `[L2.9] Military Forces` for surviving armies' HP, MP, and hex coordinates)";
        if (raw.Contains("Amplitude.Mercury.", StringComparison.OrdinalIgnoreCase))
            return $"{n.Category} (inspect corresponding HUD section for updated state)";
        if (worldWidth > 0 && n.Fields != null && n.Fields.TryGetValue("TileIndex", out string? tiStr) &&
            int.TryParse(tiStr, out int ti) && ti >= 0)
        {
            raw += $" -> Hex `({ti % worldWidth},{ti / worldWidth})`";
        }
        if (string.Equals(n.Category, "EndGameApproaching", StringComparison.OrdinalIgnoreCase) ||
            raw.StartsWith("EndGameApproaching", StringComparison.OrdinalIgnoreCase))
        {
            return FormatEndGameApproachingNotification(n, raw, view);
        }
        if (string.Equals(n.Category, "EndGame", StringComparison.OrdinalIgnoreCase) ||
            raw.StartsWith("EndGame [", StringComparison.OrdinalIgnoreCase))
        {
            string cause = ExtractNotificationField(n, raw, "EndGameCause") ?? ExtractNotificationField(n, raw, "EndGameConditionType") ?? "Unknown";
            return $"**EndGame Triggered (`EndGameCause={cause}`)** — A match-wide End-Game condition has been satisfied for ALL empires; check `GlobalEndGameStatus` in `[L2.3]` (`LastTurn` = final turn before match ends; highest cumulative Fame wins).";
        }
        bool typedSea=ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20);
        if (string.Equals(n.Category, "CityCrisis", StringComparison.OrdinalIgnoreCase) ||
            raw.Contains("CityCrisis", StringComparison.OrdinalIgnoreCase))
        {
            string cityLabel = string.Empty;
            SettlementCompleteState? c = null;
            if (view != null && n.Fields != null)
            {
                if (n.Fields.TryGetValue("CityGUID", out string? cgStr) && ulong.TryParse(cgStr, out ulong cg))
                    c = view.Settlements.FirstOrDefault(s => s.SettlementGuid == cg);
                if (c == null && n.Fields.TryGetValue("TileIndex", out string? ctiStr) && int.TryParse(ctiStr, out int cti) && cti >= 0)
                    c = view.Settlements.FirstOrDefault(s => s.TileIndex == cti);
            }
            if (c != null && view != null)
            {
                string curBand = EnginePanelInspector.ResolveCurrentPublicOrderState(c, view);
                string tgtBand = EnginePanelInspector.ResolveTargetPublicOrderState(c, view);
                var runningStatuses = (c.ActiveStatuses ?? new List<ActiveStatusDto>())
                    .Where(st => EnginePanelInspector.IsStatusCurrentlyActive(st) && st.RemainingTurns > 0)
                    .Select(st => $"{OfficialEnglishLocalization.ResolveOfficialTitle(st.DefinitionName, st.LocalizedName) ?? st.DefinitionName}({st.RemainingTurns}t)")
                    .ToList();
                string stPart = runningStatuses.Count > 0 ? $", ActiveStatuses=[{string.Join(", ", runningStatuses)}]" : string.Empty;
                cityLabel = $" on **{MapIdentity.Name(c.Name, $"City_{c.SettlementGuid}")}** (Stability=`{CityReadings.Text(CityReadings.Stability(c), "0")}%->{CityReadings.Text(CityReadings.Target(c), "0")}%` [`{curBand}->{tgtBand}`]{stPart})";
            }
            raw += $" (Informational low-Stability Unrest alert{cityLabel}: no popup decision required" +
                (EnginePanelInspector.CrisisThreshold(view) is float crisis
                    ? $" — raise Stability `> {crisis:0.###}%` to clear Unrest crisis risk)" : " — threshold unknown)");
        }
        else if (view!=null && typedSea && n.Category is ("ArmyLostAtSea" or "ArmyNewlyLostAtSea"))
            raw+=OwnSeaReadout.Warning(view,n);
        else if (typedSea ? n.Category=="ArmyLostAtSeaDestroyed"
            : raw.Contains("ArmyLostAtSeaDestroyed", StringComparison.OrdinalIgnoreCase))
        {
            raw += " (DESTROYED at Sea: fleet/embarked army succumbed to `LostAtSea` DeepWater attrition)";
        }
        else if (!typedSea && raw.Contains("ArmyLostAtSea", StringComparison.OrdinalIgnoreCase))
        {
            ArmyCompleteState? seaArmy = null;
            if (view != null)
            {
                ulong aGuid = 0;
                if (n.Fields != null && n.Fields.TryGetValue("ArmyGUID", out string? agStr))
                    ulong.TryParse(agStr, out aGuid);
                if (aGuid == 0)
                {
                    var mGuid = System.Text.RegularExpressions.Regex.Match(raw, @"ArmyGUID=(\d+)");
                    if (mGuid.Success) ulong.TryParse(mGuid.Groups[1].Value, out aGuid);
                }
                if (aGuid > 0)
                    seaArmy = view.Military.OwnArmies.FirstOrDefault(a => a.ArmyGuid == aGuid && a.OwnerEmpireIndex == view.Meta.EmpireIndex);
            }
            if (seaArmy != null && seaArmy.IsLostAtSea == false && !EnginePanelInspector.IsArmyOnDeepWater(seaArmy, view))
            {
                string safeLoc = seaArmy.IsOnWater ? "ShallowWater/CoastalWater" : "Land";
                raw += $" (SAFE NOW @ ({seaArmy.Column},{seaArmy.Row}) on `{safeLoc}` — `IsLostAtSea=False`, `CanLostAtSea={seaArmy.CanLostAtSea}`. Historical warning, check current hull and route before re-entering DeepWater)";
            }
            else if (seaArmy != null)
            {
                raw += $" (DEEP WATER `LostAtSea` WARNING — army/ship is STILL ALIVE @ ({seaArmy.Column},{seaArmy.Row}) [`IsLostAtSea={seaArmy.IsLostAtSea}`, `TurnsBeforeDyingInDeepWater={seaArmy.TurnsBeforeDyingInDeepWater}`, `FatalNextTurn={seaArmy.IsLostAtSeaFatal}`]; move back onto `CoastalWater` or Land immediately before `end_turn` to prevent destruction)";
            }
            else
            {
                raw += " (DEEP WATER `LostAtSea` WARNING — STILL ALIVE when the warning was issued. No current match in your army roster, so current status is unknown)";
            }
        }
        else if ((n.Category?.Contains("CompetitiveDeed", StringComparison.OrdinalIgnoreCase) ?? false) ||
                 raw.Contains("CompetitiveDeedIndex=", StringComparison.OrdinalIgnoreCase))
        {
            raw=EnginePanelInspector.DeedNotice(view,n);
        }
        else if ((n.Category?.Contains("CultureConversion", StringComparison.OrdinalIgnoreCase) ?? false) ||
                 raw.Contains("CultureConversionStarted", StringComparison.OrdinalIgnoreCase))
        {
            if (n.ObservedAtTurn.HasValue)
                return raw+" (Reported cultural influence. Consult your territories for current conversion progress.)";
            string tIdStr = n.Fields != null && n.Fields.TryGetValue("TerritoryIndex", out string? tf) ? tf : "?";
            string cIdxStr = n.Fields != null && n.Fields.TryGetValue("ContestantIndex", out string? cf) ? cf : "?";
            string turnsStr = n.Fields != null && n.Fields.TryGetValue("NumberOfTurnBeforeConversion", out string? nf) ? nf : "?";
            raw += $" => **Cultural Sphere Conversion**: Terr#{tIdStr} will enter Empire #{cIdxStr}'s **Cultural Sphere of Influence (`CultureDom=E{cIdxStr}`)** in `{turnsStr}` turn(s). **Rule**: Expiry flips Cultural Dominance ONLY — Territory ownership, Cities, built Districts, and Cultural Wonders remain **100% owned by you** (never auto-transferred), but enables `Cultural Osmosis` events and grants E{cIdxStr} an `UnderMyInfluence` Grievance. Counter/slow by raising your own Influence output in and around Terr#{tIdStr}.";
        }
        else if ((n.Category?.Equals("PopulationLossStarvation", StringComparison.OrdinalIgnoreCase) ?? false) ||
                 raw.Contains("PopulationLossStarvation", StringComparison.OrdinalIgnoreCase))
        {
            raw += " => **Turn-Start Starvation Rule**: If the previous turn’s `GrowthStock + StockDelta < 0`, each lost citizen adds one box (`new GrowthStock = (GrowthStock + StockDelta) + GrowthLimit`, repeat while negative). StockDelta is GrowthGain + GrowthLoss. Current upkeep and `GameEffect_City_Overpopulated` in the Food breakdown may already reflect the loss.";
        }
        else if ((n.Category?.Equals("PopulationGain", StringComparison.OrdinalIgnoreCase) ?? false) ||
                 raw.StartsWith("PopulationGain", StringComparison.OrdinalIgnoreCase))
        {
            var gainMatch = TryResolveNotificationSettlement(n, raw, view);
            decimal? liveGrowth = gainMatch != null ? CityReadings.Growth(gainMatch) : null;
            if (gainMatch != null && liveGrowth is < 0m)
            {
                string gName = MapIdentity.Name(gainMatch.Name, $"City_{gainMatch.SettlementGuid}");
                raw += $" => **Turn-Start Spawn + Live Deficit**: `{gName}` gained population. Current `EngineNetFoodGrowth` is `{CityReadings.Text(liveGrowth, "+0.0;-0.0;0.0")}/t`. Check the updated stock change and upkeep for the next turn.";
            }
        }
        else if ((n.Category?.Contains("CulturalOsmosis", StringComparison.OrdinalIgnoreCase) ?? false) ||
                 raw.Contains("CulturalOsmosisEventTriggered", StringComparison.OrdinalIgnoreCase))
        {
            // A retained notification is a historical observation. It has no
            // player event key. Similar item names or positions in the current
            // menu cannot identify its popup, particularly after a reload.
            if (n.ObservedAtTurn.HasValue || view!=null && LiveSocietyReadout.Current(view))
                return raw+" Check `view_panel(tab=\"events\")` for any current choices and their eventId.";
            string? propStr = ExtractNotificationField(n, raw, "ProposingEmpireIndex")?.TrimEnd('}');
            string? recvStr = ExtractNotificationField(n, raw, "ReceivingEmpireIndex")?.TrimEnd('}');
            string? evTypeStr = ExtractNotificationField(n, raw, "EventType")?.TrimEnd('}');
            string? itemNameStr = ExtractNotificationField(n, raw, "ItemName")?.TrimEnd('}');
            bool hasProp = int.TryParse(propStr, out int propIdx);
            bool hasRecv = int.TryParse(recvStr, out int recvIdx);

            // Legacy recordings lack a current event ID. Command eligibility comes
            // from the action itself. Undefined is not the zero-valued None flag.
            // Derive pending-choice state strictly from live ActiveOsmosisEvents using the same
            // ActionAvailabilityEvaluator.IsActionableOsmosis gate as [L2.1].
            bool isPassiveEmpireless = (hasProp && propIdx < 0) ||
                                       raw.Contains("ProposingEmpireIndex=-1", StringComparison.OrdinalIgnoreCase);
            bool isOtherRecipient = view != null && hasRecv && recvIdx >= 0 && recvIdx != view.Meta.EmpireIndex;

            int matchedOi = -1;
            if (!isPassiveEmpireless && !isOtherRecipient && view != null)
            {
                int firstActionableOi = -1;
                for (int oi = 0; oi < view.CultureAndCivics.ActiveOsmosisEvents.Count; oi++)
                {
                    var os = view.CultureAndCivics.ActiveOsmosisEvents[oi];
                    if (!ActionAvailabilityEvaluator.IsActionableOsmosis(os, view.Meta.EmpireIndex))
                        continue;
                    if (firstActionableOi < 0)
                        firstActionableOi = oi;

                    if (hasProp && propIdx >= 0 && os.InfluencerEmpireIndex >= 0 && os.InfluencerEmpireIndex != propIdx)
                        continue;
                    if (!string.IsNullOrWhiteSpace(evTypeStr) &&
                        !string.IsNullOrWhiteSpace(os.OsmosisType) &&
                        !os.OsmosisType.Equals(evTypeStr, StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (!string.IsNullOrWhiteSpace(itemNameStr) &&
                        !itemNameStr.Equals("None", StringComparison.OrdinalIgnoreCase) &&
                        !string.IsNullOrWhiteSpace(os.ItemName) && !os.ItemName.Equals(itemNameStr,StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (!string.IsNullOrWhiteSpace(itemNameStr) && !itemNameStr.Equals("None",StringComparison.OrdinalIgnoreCase) &&
                        !string.IsNullOrWhiteSpace(os.Details))
                    {
                        var im = System.Text.RegularExpressions.Regex.Match(
                            os.Details, @"\bItem=([^,\]]+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                        if (im.Success && !im.Groups[1].Value.Trim().Equals(itemNameStr, StringComparison.OrdinalIgnoreCase))
                            continue;
                    }

                    matchedOi = oi;
                    break;
                }

                // Fallback only when the notification carries no structured identifying fields
                if (matchedOi < 0 && !hasProp && string.IsNullOrWhiteSpace(evTypeStr) && string.IsNullOrWhiteSpace(itemNameStr))
                    matchedOi = firstActionableOi;
            }

            if (matchedOi >= 0)
            {
                string popup=PlayerEventIdentity.Label(view!.CultureAndCivics.ActiveOsmosisEvents[matchedOi],matchedOi);
                raw += $" => **PENDING CULTURAL OSMOSIS (`eventId=\"{popup}\"`)** — mandatory same-turn choice; resolve via `resolve_event(eventId=\"{popup}\", choice=\"purchase\" | \"discard\")` (matches `[L2.1]` HARD LOCK; blocks `end_turn`)";
            }
            else if (isOtherRecipient)
            {
                raw += $" (Informational Cultural Osmosis notice targeting Empire #{recvIdx} — no pending `resolve_event` popup choice is required for you)";
            }
            else if (isPassiveEmpireless)
            {
                raw += " (Informational Scientific/Cultural Osmosis notice — no pending `resolve_event` popup choice is required)";
            }
            else if (view != null)
            {
                raw += " (Informational Scientific/Cultural Osmosis notice — already resolved or no matching pending `resolve_event` popup choice currently remains in `ActiveOsmosisEvents`)";
            }
        }
        else if ((n.Category?.Contains("DemandsReceived", StringComparison.OrdinalIgnoreCase) ?? false) ||
                 raw.Contains("DemandsReceived", StringComparison.OrdinalIgnoreCase))
        {
            int fromEmpire = n.Fields != null && n.Fields.TryGetValue("OtherEmpireIndex", out string? otherStr) &&
                int.TryParse(otherStr, out int parsedEmpire) ? parsedEmpire : -1;
            if (view != null)
            {
                var relation = fromEmpire < 0 ? null :
                    view.Diplomacy.MajorRelations.FirstOrDefault(r => r.OtherEmpireIndex == fromEmpire);
                string replies = EnginePanelInspector.FormatDemandResponseActions(relation,view:view);
                bool liveTerms = EnginePanelInspector.ViewerDemandRows(view, fromEmpire >= 0 ? fromEmpire : null)
                    .Any(d => d.TargetEmpireIndex == view.Meta.EmpireIndex && EnginePanelInspector.IsLiveDemandTerm(d));
                if (replies.Length > 0)
                    raw += $" (PENDING INCOMING DEMAND — respond via `diplomacy(empireId={fromEmpire}, action={replies})`)";
                else if (liveTerms && EnginePanelInspector.IsIncomingDemandLockedByWar(relation))
                    raw += " (FROZEN AT WAR (`WrongDiplomaticAction`) — peacetime demand replies are unavailable)";
                else if (EnginePanelInspector.InspectIncomingDemandResponseState(relation).IsAlreadyRefused)
                    raw += " (ALREADY REFUSED (`DemandRefused`) — no further response currently available)";
                else if (liveTerms || fromEmpire < 0)
                    raw += " (No response confirmed for this notification. See `view_panel(tab=\"diplomacy\")` for current terms.)";
                else
                    raw += " (Already resolved/withdrawn — `0` active incoming demands currently listed for this sender)";
            }
        }
        else if ((n.Category?.Equals("UnlockedFactionEvolutionReminder", StringComparison.OrdinalIgnoreCase) ?? false) ||
                 raw.StartsWith("UnlockedFactionEvolutionReminder", StringComparison.OrdinalIgnoreCase))
        {
            if(n.ObservedAtTurn.HasValue)return raw+" (Check the current culture panel for availability.)";
            int? reqStars = view?.EraAndCulture?.EraStarsRequired;
            string reqClause = reqStars is int rs && rs > 0 ? $"`>= {rs}` Era Stars" : "required Era Stars";
            raw += $" (Informational reminder that {reqClause} are earned and `advance_era` is available — NO separate faction evolution action exists; stay in current Era as long as you choose, does NOT block `end_turn`)";
        }
        else if ((n.Category?.Equals("TradeRelationShortSuppliedStillOnGoing", StringComparison.OrdinalIgnoreCase) ?? false) ||
                 raw.StartsWith("TradeRelationShortSuppliedStillOnGoing", StringComparison.OrdinalIgnoreCase))
        {
            // The retained notice does not identify which current market rows caused it.
            if (n.ObservedAtTurn.HasValue || ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,19))
                return raw+" Check current supplier receipts in `view_panel(tab=\"trade\")`.";
            var shortItems = new List<string>();
            if (view?.Diplomacy?.MajorRelations != null)
            {
                foreach (var mr in view.Diplomacy.MajorRelations)
                {
                    if (mr.ExternalTrade?.Offers == null) continue;
                    string pName = OfficialEnglishLocalization.ToPureEnglishName(mr.OtherEmpireName, $"E{mr.OtherEmpireIndex}");
                    foreach (var o in mr.ExternalTrade.Offers)
                    {
                        if (o.PurchasedCount > 0 && (o.PurchasedCount > o.AvailableCount || o.Received() < o.PurchasedCount))
                        {
                            string rTitle = OfficialEnglishLocalization.ResolveOfficialTitle(o.ResourceName, o.LocalizedName) ?? o.ResourceType;
                            shortItems.Add($"E{mr.OtherEmpireIndex} ({pName}): {rTitle}(`{o.ResourceType}`) {EnginePanelInspector.DeliveryText(view,o)} [`Avail={o.AvailableCount}`, `Bought={o.PurchasedCount}`]");
                        }
                    }
                }
            }
            if (shortItems.Count > 0)
            {
                if (!ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,16))
                    raw += " Legacy estimate · a supply-exhausted resource incurs **`0.0/t`** link upkeep while `Avail=0`.";
                raw += $" => **Short-Supplied Imports**: {string.Join("; ",shortItems)}. `Min(Bought, Avail)` is only a supply limit. Check your resource tooltip in `view_panel(tab=\"economy\")` and the road in `view_panel(tab=\"diplomacy\")`.";
            }
            else
            {
                raw += " => An import disruption was reported. Check current receipts and road conditions in `view_panel(tab=\"diplomacy\")` before changing licenses.";
            }
        }
        else if ((n.Category?.Equals("NarrativeEvent", StringComparison.OrdinalIgnoreCase) ?? false) ||
                 raw.StartsWith("NarrativeEvent", StringComparison.OrdinalIgnoreCase))
        {
            string evDef = n.Fields != null && n.Fields.TryGetValue("NarrativeEventDefinitionName", out string? df) ? df : string.Empty;
            string evGuidStr = n.Fields != null && n.Fields.TryGetValue("SimulationEntityGUID", out string? gf) ? gf : string.Empty;
            // Repeating a story in a different city does not link the two choices. Only
            // an exact, unique event identity can turn a notification into a pending action.
            ulong.TryParse(evGuidStr,System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture,out ulong story);
            var matches=view?.EventsAndNotifications?.PendingNarrativeEvents?
                .Where(p=>p.EventGuid==story && story!=0).Take(2).ToArray();
            var matchingPending=matches is {Length:1}?matches[0]:null;
            if (matchingPending != null && NarrativeScope.Scoped(view) &&
                (string.IsNullOrEmpty(evDef) || matchingPending.DefinitionName==evDef) &&
                (!n.ObservedAtTurn.HasValue || n.Turn==null || matchingPending.TriggerTurn==n.Turn) &&
                matchingPending.Choices?.Any(c=>c.IsAvailable)==true)
            {
                raw += $" => **PENDING NARRATIVE EVENT (`eventId=\"{matchingPending.EventGuid}\"`)** — resolve via `resolve_event` (also listed in `[L2.1]`; blocks `end_turn`)";
            }
            else if (view!=null && (n.ObservedAtTurn.HasValue || LiveSocietyReadout.Current(view)))
            {
                raw+=PlayerEventReadings.Narrative(view)==false
                    ? " Narrative event list incomplete. Refresh `view_panel(tab=\"events\")`."
                    : " No unique matching choice in this observation. Check `view_panel(tab=\"events\")`.";
            }
            else if (view != null)
            {
                string flagsPart = !string.IsNullOrWhiteSpace(n.Flags) && !n.Flags.Equals("None", StringComparison.OrdinalIgnoreCase)
                    ? $"Flags=`{n.Flags}`, "
                    : string.Empty;
                if (evDef.StartsWith("NarrativeEvent_Civics_", StringComparison.OrdinalIgnoreCase))
                {
                    string civicDef = evDef["NarrativeEvent_".Length..];
                    var matchedCivic = view.CultureAndCivics?.Civics?.FirstOrDefault(c =>
                        !string.IsNullOrWhiteSpace(c.DefinitionName) &&
                        c.DefinitionName.Equals(civicDef, StringComparison.OrdinalIgnoreCase));
                    bool alreadyEnacted = matchedCivic != null &&
                                          (!string.IsNullOrWhiteSpace(matchedCivic.ActiveChoiceName) ||
                                           string.Equals(matchedCivic.Status, "Enacted", StringComparison.OrdinalIgnoreCase) ||
                                           string.Equals(matchedCivic.Status, "Active", StringComparison.OrdinalIgnoreCase));
                    if (alreadyEnacted)
                    {
                        string enactedLabel = !string.IsNullOrWhiteSpace(matchedCivic!.ActiveChoiceName)
                            ? OfficialEnglishLocalization.FormatDefinitionLabel(matchedCivic.LocalizedActiveChoiceName, matchedCivic.ActiveChoiceName)
                            : matchedCivic.Status;
                        raw += $" ({flagsPart}Civic `{civicDef}` ALREADY ENACTED => {enactedLabel} — historical unlock notification; no pending civic action and does NOT block `end_turn`)";
                    }
                    else if (n.Fields?.TryGetValue("Choice",out var archivedChoice)==true && archivedChoice=="0")
                    {
                        raw += $" ({flagsPart}Archived Civic Unlock announcement. The notice itself NEVER auto-enacts any Civic choice. Check `view_panel(tab=\"civics\")`.)";
                    }
                    else raw += $" ({flagsPart}Civic notice. Check `view_panel(tab=\"civics\")` for the current selection.)";
                }
                else
                {
                    raw += $" ({flagsPart}NOT pending in `PendingNarrativeEvents` — already auto-dismissed/resolved or superseded; no `resolve_event` choice required and does NOT block `end_turn`)";
                }
            }
        }
        if (view?.Settlements != null && view.Settlements.Count > 0)
        {
            var matchSet = TryResolveNotificationSettlement(n, raw, view);
            if (matchSet != null)
            {
                string sName = MapIdentity.Name(matchSet.Name, $"City_{matchSet.SettlementGuid}");
                string token = $"SettlementGUID={matchSet.SettlementGuid}";
                string uniqToken = $"UniqueName=Settlement {matchSet.SettlementGuid}";
                if (raw.Contains(token, StringComparison.OrdinalIgnoreCase) &&
                    !raw.Contains($"({sName} @", StringComparison.OrdinalIgnoreCase))
                {
                    raw = raw.Replace(token, $"{token} ({sName} @ ({matchSet.Column},{matchSet.Row}))", StringComparison.OrdinalIgnoreCase);
                }
                else if (raw.Contains(uniqToken, StringComparison.OrdinalIgnoreCase) &&
                         !raw.Contains($"({sName} @", StringComparison.OrdinalIgnoreCase))
                {
                    raw = raw.Replace(uniqToken, $"{uniqToken} ({sName} @ ({matchSet.Column},{matchSet.Row}))", StringComparison.OrdinalIgnoreCase);
                }
                else if (!raw.Contains(sName, StringComparison.OrdinalIgnoreCase))
                {
                    raw = $"{sName} (`cityId={matchSet.SettlementGuid}` @ ({matchSet.Column},{matchSet.Row})) — {raw}";
                }
            }
        }
        return raw;
    }

    private static SettlementCompleteState? TryResolveNotificationSettlement(TurnNotificationDto n, string raw, EmpireCompleteHumanView? view)
    {
        if (view?.Settlements == null || view.Settlements.Count == 0)
            return null;
        if (n.ObservedAtTurn.HasValue && n.Fields!=null && n.Fields.TryGetValue("SettlementPosition",out var pos))
        {
            var own=view.Settlements.Where(s=>s.TileIndex>=0 &&
                pos==$"({s.Column},{s.Row}#{s.TileIndex})").Take(2).ToArray();
            if(own.Length==1)return own[0];
        }
        ulong sGuidVal = 0;
        if (n.Fields != null &&
            n.Fields.TryGetValue("SettlementGUID", out string? sGuidField) &&
            ulong.TryParse(sGuidField, out ulong parsedFieldGuid))
        {
            sGuidVal = parsedFieldGuid;
        }
        else
        {
            var gm = System.Text.RegularExpressions.Regex.Match(raw, @"(?:SettlementGUID=|UniqueName=Settlement\s+)(\d+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (gm.Success && ulong.TryParse(gm.Groups[1].Value, out ulong parsedRawGuid))
                sGuidVal = parsedRawGuid;
        }
        return sGuidVal > 0 ? view.Settlements.FirstOrDefault(s => s.SettlementGuid == sGuidVal) : null;
    }

    private static string FormatAffinityOrientationGuide(
        string? orientation,
        IReadOnlyDictionary<string, string>? affinityStatus = null)
    {
        int? Value(string key)=>affinityStatus!=null && affinityStatus.TryGetValue(key,out var value) &&
            int.TryParse(value,out int n) && n>=0 ? n : null;
        string cdLabel=Value("CooldownDuration") is int cd ? $"`{cd}`-turn" : "unreported";
        string max=(Value("ActiveDurationMax")??Value("ActiveDurationMaximum")) is int last
            ? $"`{last}` turns" : "unreported";
        string minimum=Value("MinActiveLockDuration") is int first ? $"`{first}` turns" : "unreported";
        string modeCycleClause=$"`MinActiveLockDuration` {minimum}, `ActiveDurationMaximum` {max}. A city starts its full {cdLabel} cooldown AFTER deactivation/auto-expiry. Check the current city for timers.";

        return (orientation ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "farmer" or "agrarian" => "Agrarian — active tool: `use_affinity(ability=\"agrarian_steal_pop\", cityId=<OWN_CITY_ID>)` (inspect the target city and Influence cost. The actual population change depends on eligible neighbours)",
            "builder" => $"Builder — active tool: `use_affinity(ability=\"builder_industry_mode\", cityId=<OWN_CITY_ID>)` (Land Raiser; own completed **City** only [not Camps]; max **1 City active at a time empire-wide**; converts **100% [1:1]** of that City's live post-City-modifier Science + Money output into Industry while zeroing that City's Science & Money to `0/t` [Empire `%` multipliers also scale down on the removed contribution]; {modeCycleClause})",
            "scientist" => $"Scientist — active tool: `use_affinity(ability=\"scientist_science_mode\", cityId=<OWN_CITY_ID>)` (Collective Minds; own completed **City** only [not Camps]; max **1 City active at a time empire-wide**; converts **100% [1:1]** of that City's live post-City-modifier Industry + Money output into Science while zeroing that City's Industry & Money to `0/t` [Empire `%` multipliers also scale down on the removed contribution]; {modeCycleClause})",
            "militarist" or "warmonger" => "Militarist — active tool: `use_affinity(ability=\"militarist_raise_militia\", cityId=<OWN_CITY_ID>)` (converts City peasant Pop into an instant Reservist army; 1 use per cooldown)",
            "aesthete" or "cultural" => $"Aesthete / Cultural — active tool: `use_affinity(ability=\"aesthete_culture_bomb\", territoryId=<TERR_ID>)` (executes Cultural Blitz. First read `view_panel(tab=\"cultures\")` for Money cost and eligibility. Choose one owned `territoryId`)",
            "expansionist" => "Expansionist — active tool: `use_affinity(ability=\"expansionist_annex\", armyId=<ARMY_ID>)` (use only a current eligible formation on a visible foreign outpost or administrative center. Repeating on the active formation requests cancellation)",
            "merchant" => "Merchant — Power Investor (`use_affinity(ability=\"merchant_power_investor\", x=..., y=...)` or `develop_deposit(op=\"invest\", x=..., y=...)`). The tool dynamically mounts in Zone B whenever at least 1 unextracted or developed deposit has a currently available quote. Inspect the tile cost before spending Influence.",
            "diplomat" => "Diplomat — collects Leverage intel to unlock Embassy Leverage actions (`consulate_action`) and `DemilitarizeTerritory`",
            _ => string.Empty
        };
    }

    internal static (string EffectiveStatus, bool IsLastTurn, bool IsGameOver, string CauseTag) ResolveEffectiveEndGameState(EmpireCompleteHumanView view)
    {
        var m = view.Meta;
        string raw = string.IsNullOrWhiteSpace(m.GlobalEndGameStatus) ? "NotEnded" : m.GlobalEndGameStatus;
        // Batch 1 (P0-A): an EndGame notification only upgrades the status when it was FIRST observed this turn
        // (FirstSeenTurn); a stale EndGame notification carried over from an earlier turn must not re-trigger
        // the FINAL TURN banner. Legacy bridges without FirstSeenTurn (-1) fall back to Turn.
        var currentTurnEndGameNotif = EnginePanelInspector.PlayerNotifications(view).FirstOrDefault(n =>
            (n.ObservedAtTurn.HasValue ? n.Turn : n.FirstSeenTurn >= 0 ? n.FirstSeenTurn : n.Turn) == m.Turn &&
            (string.Equals(n.Category, "EndGame", StringComparison.OrdinalIgnoreCase) ||
             (!n.ObservedAtTurn.HasValue && n.Summary != null && n.Summary.StartsWith("EndGame [", StringComparison.OrdinalIgnoreCase))));
        string causeTag = string.Empty;
        if (currentTurnEndGameNotif != null)
        {
            string? cVal = ExtractNotificationField(currentTurnEndGameNotif,
                currentTurnEndGameNotif.ObservedAtTurn.HasValue ? string.Empty : currentTurnEndGameNotif.Summary ?? string.Empty, "EndGameCause");
            if (!string.IsNullOrWhiteSpace(cVal))
                causeTag = $" (Cause=`{cVal}`)";
        }
        bool isGameOver = string.Equals(raw, "EndGame", StringComparison.OrdinalIgnoreCase);
        bool isLastTurn = !isGameOver && (string.Equals(raw, "LastTurn", StringComparison.OrdinalIgnoreCase) ||
                                          (string.Equals(raw, "NotEnded", StringComparison.OrdinalIgnoreCase) && currentTurnEndGameNotif != null));
        string effective = isGameOver ? "EndGame" : (isLastTurn ? "LastTurn" : raw);
        return (effective, isLastTurn, isGameOver, causeTag);
    }

    private static string? ExtractNotificationField(TurnNotificationDto n, string raw, string fieldName)
    {
        if (n.Fields != null && n.Fields.TryGetValue(fieldName, out string? fv) && !string.IsNullOrWhiteSpace(fv))
            return fv.Trim();
        var m = System.Text.RegularExpressions.Regex.Match(
            raw ?? string.Empty,
            $@"\b{System.Text.RegularExpressions.Regex.Escape(fieldName)}=([^,\]]+)",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Value.Trim() : null;
    }

    /// <summary>
    /// Formats EndGameApproachingNotificationData to match vanilla HUMANKIND's human UI banner 1-to-1:
    /// In Amplitude.Mercury.Simulation.EndGameCondition_*, NotificationType (default 0 = LastNotification)
    /// and TurnUntilEnd (default 0) are ONLY populated for EndGameCondition_TurnLimit; all other causes
    /// leave those C# struct fields at default 0, so displaying them raw misleads players into thinking
    /// TurnUntilEnd=0 means the match ends immediately.
    /// </summary>
    private static string FormatEndGameApproachingNotification(TurnNotificationDto n, string raw, EmpireCompleteHumanView? view)
    {
        string cause = ExtractNotificationField(n, raw, "EndGameCause") ?? "Unknown";
        string? rawEmpList = NotificationReadout.Empires(n) ?? ExtractNotificationField(n, raw, "EmpireIndexes");
        string actorLabel = string.Empty;
        if (!string.IsNullOrWhiteSpace(rawEmpList))
        {
            var labels = new List<string>();
            foreach (var tok in rawEmpList.Split(new[] { ';', '|', ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (int.TryParse(tok.Trim(), out int eIdx) && eIdx >= 0)
                {
                    labels.Add(view != null
                        ? OfficialEnglishLocalization.FormatEmpireActorLabel(view, eIdx)
                        : $"Empire #{eIdx}");
                }
            }
            if (labels.Count > 0)
                actorLabel = string.Join(", ", labels);
        }

        const string matchWideSuffix = "Match-wide End-Game trigger (applies when ANY Major Empire completes the condition; highest cumulative Fame wins). While `GlobalEndGameStatus=NotEnded`, the match has NOT ended yet — once completed, `GlobalEndGameStatus` flips to `LastTurn`/`EndGame` for ALL empires.";

        if (cause.Equals("TurnLimit", StringComparison.OrdinalIgnoreCase))
        {
            string turnUntil = ExtractNotificationField(n, raw, "TurnUntilEnd") ?? "?";
            string notifType = ExtractNotificationField(n, raw, "NotificationType") ?? string.Empty;
            string ntPart = !string.IsNullOrWhiteSpace(notifType) ? $", {notifType}" : string.Empty;
            return $"**EndGameApproaching (`TurnLimit`{ntPart})** — `{turnUntil}` turn(s) remaining until `MatchTurnLimit` ({matchWideSuffix})";
        }
        if (n.ObservedAtTurn.HasValue)
            return $"End-game warning ({cause})"+(actorLabel.Length>0?$" · {actorLabel}":"")+
                ". Consult current game status for the active turn limit.";
        if (cause.Equals("AllResearchesDone", StringComparison.OrdinalIgnoreCase))
        {
            string who = !string.IsNullOrEmpty(actorLabel) ? actorLabel : "A Major Empire";
            return $"**EndGameApproaching (`AllResearchesDone` — Advance Warning, NOT ended yet)** — {who} has **`1` final-era End-Game Technology remaining** before researching all End-Game Technologies. {matchWideSuffix}";
        }
        if (cause.Equals("SpaceRace", StringComparison.OrdinalIgnoreCase))
        {
            string who = !string.IsNullOrEmpty(actorLabel) ? actorLabel : "Another Major Empire";
            return $"**EndGameApproaching (`SpaceRace` — Advance Warning, NOT ended yet)** — {who} has started the final Space Race project (Mars Colony). {matchWideSuffix}";
        }
        if (cause.Equals("EraLimit", StringComparison.OrdinalIgnoreCase))
        {
            string who = !string.IsNullOrEmpty(actorLabel) ? actorLabel : "A Major Empire";
            var eraCond = view?.Meta?.EndGame?.Conditions?.FirstOrDefault(c => c != null && !c.IsHidden &&
                string.Equals(c.TypeName, "EraLimit", StringComparison.OrdinalIgnoreCase));
            int? eraNum = (eraCond != null && eraCond.EraLimit > 0) ? eraCond.EraLimit
                : (view?.Meta?.EndGameEraLimit is int el && el > 0 ? el : null);
            string limitDesc = eraNum.HasValue ? $"Era {eraNum.Value}" : "the match";
            string starPart = eraCond?.EraStarLevelThresholdByCategory is int catLvl && catLvl > 0
                ? $" (all Era Star categories at L{catLvl})"
                : string.Empty;
            return $"**EndGameApproaching (`EraLimit` — Advance Warning, NOT ended yet)** — {who} is approaching {limitDesc}{starPart} End-Game limit. {matchWideSuffix}";
        }
        if (cause.Equals("Pollution", StringComparison.OrdinalIgnoreCase))
        {
            return $"**EndGameApproaching (`Pollution` — Advance Warning, NOT ended yet)** — Global atmospheric pollution is approaching `GlobalEndGamePollutionThreshold`. {matchWideSuffix}";
        }
        if (cause.Equals("AllEmpireVassalized", StringComparison.OrdinalIgnoreCase))
        {
            string who = !string.IsNullOrEmpty(actorLabel) ? actorLabel : "A Major Empire";
            return $"**EndGameApproaching (`AllEmpireVassalized` — Advance Warning, NOT ended yet)** — {who} is `1` vassal away from vassalizing all other alive Major Empires. {matchWideSuffix}";
        }

        string whoGeneric = !string.IsNullOrEmpty(actorLabel) ? $" ({actorLabel})" : string.Empty;
        return $"**EndGameApproaching (`{cause}` — Advance Warning, NOT ended yet)**{whoGeneric}. {matchWideSuffix}";
    }

    private static string CleanEnglishText(string? raw, string fallback)
    {
        if (string.IsNullOrWhiteSpace(raw)) return fallback;
        string trimmed = raw.Trim();
        if (!OfficialEnglishLocalization.ContainsCjk(trimmed))
            return trimmed;
        return OfficialEnglishLocalization.ToPureEnglishName(trimmed, fallback);
    }
}
