using System.Globalization;
using System.Text;
using System.Text.Json;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class TurnPromptAssembler
{
    private const int WakeUpMaxBattleDossierChars = 16_000;
    private const int WakeUpMaxPeerDossierChars = 6_000;
    private const int WakeUpMaxPeerMessagesChars = 1_200;

    // During a response-only phase the same player has already decided its
    // strategy. Include the common charter and the actual current participant
    // panel. Mixed responsibilities or missing reports require the full HUD.
    public static (string PromptMarkdown, PromptTokenBreakdownDto Breakdown, PromptSectionReport Report)?
        TacticalReply(EmpireCompleteHumanView view, ManualRepository manuals, PromptBudgetPolicy? policy = null)
    {
        bool highCapacity = policy?.IsHighCapacity == true;
        int softBudgetChars = highCapacity ? policy!.SoftBudgetChars : PromptBudget.SoftBudgetChars;
        if (view?.Meta is not { IsAlive:true,EmpireIndex:>=0,Turn:>=0,SandboxFrame:>=0 } meta ||
            string.IsNullOrEmpty(meta.GameId) || string.IsNullOrEmpty(meta.LoadId) ||
            view.UnavailableSections?.Count!=0 || view.Map?.HexTilesIncluded!=true)return null;
        var waiting=MandatoryDecisionService.EvaluateSameTurnWakeUpItems(view);
        if (waiting.Count==0 || waiting.Any(x=>x.Category!="ActiveBattle"))return null;
        var ids=new SortedSet<ulong>();
        foreach (var item in waiting)
        {
            if (!ulong.TryParse(item.ReferenceId,out ulong id) || id==0 ||
                TacticalRules.Find(view,id) is not {} battle ||
                battle.ViewerTurn?.EmpireIndex!=meta.EmpireIndex || !battle.ViewerTurn.RequireManualBattles ||
                !TacticalRules.IsOurPhase(battle,meta.EmpireIndex) || battle.Report?.Available!=true ||
                !BattlePhase.ReportRoundMatches(battle.BattleState,battle.Report.SimulationBattleState,
                    battle.Report.RoundCount,battle.CurrentRound))return null;
            ids.Add(id);
        }
        var charter=BuildLayer1Charter(manuals,false);
        var state=new StringBuilder();
        state.AppendLine($"## [L2] E{meta.EmpireIndex} · T{meta.Turn} · frame {meta.SandboxFrame} · manual combat reply");
        state.AppendLine("Your strategy phase is closed. Respond to your current battle only. Your other player panels and notebook remain readable.");
        state.AppendLine("Use the current acting unit and a visible target. After a command, check its receipt and any change of phase. An absent contact does not establish the outcome.");
        foreach (ulong id in ids)
        {
            string selected = EnginePanelInspector.InspectReplyBattle(view, id, highCapacity);
            if (!selected.Contains($"## Battle {id}",StringComparison.Ordinal))return null;
            state.AppendLine(selected);
            state.AppendLine($"To refresh, call view_panel(tab=\"military\",targetId=\"battle:{id}\").");
            if (charter.Length+state.Length>softBudgetChars)return null;
        }
        string body=state.ToString();
        string text=charter+Environment.NewLine+Environment.NewLine+body;
        var report=PromptBudget.Measure(text);
        if (highCapacity) report.SoftBudgetCharsOverride = softBudgetChars;
        if (!report.WithinSoftBudget)return null;
        return (text,new PromptTokenBreakdownDto
        {
            EmpireIndex=meta.EmpireIndex,Turn=meta.Turn,Layer1CharterTokens=ManualRepository.EstimateTokens(charter),
            Layer2StateAndFeedTokens=ManualRepository.EstimateTokens(body),
            TotalChars=text.Length, TotalEstimatedTokens=ManualRepository.EstimateTokens(text)
        },report);
    }

    /// <summary>
    /// Round 13 (OPT 3.3): Generalized compact focused wake-up prompt covering ALL same-turn wake-up
    /// blocker types (ActiveBattle across all phases, DiplomaticProposal, ConsulateProposal, DiplomaticGift,
    /// EnforcedDemand, ForcedSurrender, SurrenderProposal, SurrenderDraft, NarrativeEvent, CulturalOsmosis,
    /// CultureConfirmation, BattleReportAck pins, and final-confirmation closing waves). Uses the identical
    /// compact [L1] digest for all empires plus a focused core strip and exact blocker dossiers, keeping
    /// wake-up waves compact (~6K-15K chars) while preserving every actionable ID, term, and view_panel pointer.
    /// Fails closed (returns null) when the snapshot is incomplete or a live tactical report is invalid.
    /// </summary>
    public static (string PromptMarkdown, PromptTokenBreakdownDto Breakdown, PromptSectionReport Report)?
        WakeUpReply(
            EmpireCompleteHumanView view,
            ManualRepository manuals,
            bool requireFinalConfirmation = false,
            IReadOnlyDictionary<string, string>? excludedTools = null,
            PromptBudgetPolicy? policy = null)
    {
        bool highCapacity = policy?.IsHighCapacity == true;
        int softBudgetChars = highCapacity ? policy!.SoftBudgetChars : PromptBudget.SoftBudgetChars;
        if (view?.Meta is not { IsAlive: true, EmpireIndex: >= 0, Turn: >= 0, SandboxFrame: >= 0 } meta ||
            string.IsNullOrEmpty(meta.GameId) || string.IsNullOrEmpty(meta.LoadId) ||
            view.UnavailableSections?.Count != 0 || view.Map?.HexTilesIncluded != true)
            return null;

        int seat = meta.EmpireIndex;
        var waiting = MandatoryDecisionService.EvaluateSameTurnWakeUpItems(view);
        var battlePins = PlayerMissionReports.Pending(view)
            .Where(a => a.Action == BattlePin.Action)
            .ToList();
        var extraBlockers = CollectUnmatchedHardBlockers(view, waiting);

        if (waiting.Count == 0 && battlePins.Count == 0 && extraBlockers.Count == 0 && !requireFinalConfirmation)
            return null;

        // Validate every ActiveBattle blocker fail-closed before rendering.
        var battleIds = new SortedSet<ulong>();
        var activeBattlesById = new Dictionary<ulong, BattleCompleteState>();
        foreach (var item in waiting)
        {
            if (!string.Equals(item.Category, "ActiveBattle", StringComparison.OrdinalIgnoreCase))
                continue;
            if (!ulong.TryParse(item.ReferenceId, NumberStyles.None, CultureInfo.InvariantCulture, out ulong id) ||
                id == 0 || TacticalRules.Find(view, id) is not { } battle)
                return null;
            if (battle.ViewerTurn != null && battle.ViewerTurn.EmpireIndex != seat)
                return null;
            if (!MandatoryDecisionService.IsViewerBattleParticipant(view, battle) && !TacticalRules.IsOurPhase(battle, seat))
                return null;
            if (TacticalRules.IsOurPhase(battle, seat) &&
                (battle.Report?.Available != true ||
                 !BattlePhase.ReportRoundMatches(battle.BattleState, battle.Report.SimulationBattleState,
                     battle.Report.RoundCount, battle.CurrentRound)))
                return null;
            battleIds.Add(id);
            activeBattlesById[id] = battle;
        }

        // Collect all diplomatic peer IDs involved in wake-up blockers.
        var peerIds = new SortedSet<int>();
        foreach (var item in waiting)
        {
            if (item.DiplomaticPeer is int peer && CanShowPeerRelation(view, peer))
                peerIds.Add(peer);
        }
        foreach (var blocker in extraBlockers)
        {
            if (TryExtractDiplomaticPeer(view, blocker, out int extraPeer))
                peerIds.Add(extraPeer);
        }

        string charter = BuildLayer1Charter(manuals, useDigest: true);
        var state = new StringBuilder(8192);

        var categories = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in waiting)
            if (!string.IsNullOrWhiteSpace(item.Category)) categories.Add(item.Category);
        if (battlePins.Count > 0) categories.Add("BattleReportAck");
        foreach (var b in extraBlockers)
            if (!string.IsNullOrWhiteSpace(b.Category)) categories.Add(b.Category);
        if (requireFinalConfirmation && categories.Count == 0) categories.Add("FinalConfirmation");

        var ec = view.EraAndCulture;
        string selfName = OfficialEnglishLocalization.ToPureEnglishName(meta.EmpireName, ec?.CurrentFactionName ?? string.Empty);
        string curCulture = ec != null
            ? OfficialEnglishLocalization.FormatDefinitionLabel(ec.CurrentFactionLocalizedName, ec.CurrentFactionName)
            : "Unknown";
        string eraText = ec != null ? ec.CurrentEraIndex.ToString(CultureInfo.InvariantCulture) : "unknown";

        state.AppendLine($"## [L2] E{seat} `{selfName}` ({curCulture}, Era {eraText}) · T{meta.Turn} · frame {meta.SandboxFrame} · focused wake-up reply [{string.Join(", ", categories)}]");
        state.AppendLine("Your strategy phase is closed. Respond ONLY to the pending same-turn item(s) below (plus any pending battle result pins), then call `end_turn`. Your panels, maps, and strategic notebook remain readable via `view_panel` / `read_manual`.");
        AppendWakeUpCoreHeader(state, view);
        state.AppendLine();

        // [L2.1] Actionable wake-up checklist (single source of truth, preserving every actionable ID & option).
        state.AppendLine("## [L2.1] Pending Wake-Up Decisions (`end_turn` Gatekeeper)");
        bool hasEventsOrOsmosis = false;
        var cultureConfirmRefs = new List<string>();
        foreach (var item in waiting)
        {
            bool isEventKind = item.Category is "NarrativeEvent" or "CulturalOsmosis" or "NarrativeRead" or "OsmosisRead";
            if (isEventKind)
            {
                hasEventsOrOsmosis = true;
                state.AppendLine($"- {item.DetailedGatePrompt}");
            }
            else
            {
                state.AppendLine($"- {item.ShortPromptLine}");
                if (string.Equals(item.Category, MandatoryDecisionService.CultureConfirmationCategory, StringComparison.OrdinalIgnoreCase) &&
                    !string.IsNullOrWhiteSpace(item.ReferenceId))
                    cultureConfirmRefs.Add(item.ReferenceId);
            }
        }
        foreach (var pin in battlePins)
        {
            string coord = pin.TileIndex is int tile && tile >= 0 && meta.WorldWidth > 0
                ? $" @ ({tile % meta.WorldWidth},{tile / meta.WorldWidth})"
                : string.Empty;
            string battleTag = pin.ResultBattleGuid is ulong bGuid ? $"Battle `{bGuid}`" : "Battle result";
            state.AppendLine($"- **[PENDING | Battle Result Pin]** {battleTag} (notification `{pin.Phase}`){coord} => Call `acknowledge_report(reportId=\"{pin.ReportId}\")` | Details: `view_panel(tab=\"military\", targetId=\"reports\")`");
        }
        foreach (var blocker in extraBlockers)
        {
            string desc = string.IsNullOrWhiteSpace(blocker.Description) ? string.Empty : $" — {blocker.Description.Trim()}";
            state.AppendLine($"- **[HARD LOCK | {blocker.Category}]** ReferenceId=`{blocker.ReferenceId}`{desc}. Inspect the corresponding panel via `view_panel` before calling `end_turn`.");
        }
        if (waiting.Count == 0 && battlePins.Count == 0 && extraBlockers.Count == 0)
            state.AppendLine($"- No hard-lock decisions currently remain at frame {meta.SandboxFrame}. Review any notices above and call `end_turn` with a concise summary to confirm.");

        string? toolSummary = FormatWakeUpExcludedToolsSummary(excludedTools, view);
        if (!string.IsNullOrEmpty(toolSummary))
            state.AppendLine(toolSummary);
        state.AppendLine();

        // Dossier 1: Active battles (exact participant battle panel; OPT 3.2 groups identical fortified districts).
        foreach (ulong id in battleIds)
        {
            string selected = EnginePanelInspector.InspectReplyBattle(view, id, highCapacity);
            if (!selected.Contains($"## Battle {id}", StringComparison.Ordinal))
                return null;
            if (!highCapacity)
                selected = CapTextAtLineBoundary(
                    selected,
                    WakeUpMaxBattleDossierChars,
                    $"`view_panel(tab=\"military\", targetId=\"battle:{id}:roster\")` / `:targets` / `:terrain`");
            state.AppendLine(selected);
            if (activeBattlesById.TryGetValue(id, out var battle) && TacticalRules.IsOurPhase(battle, seat))
                state.AppendLine("Use the current acting unit and a visible target. After a command, check its receipt and any change of phase. An absent contact does not establish the outcome.");
            state.AppendLine($"To refresh or inspect full terrain/targets/support, call `view_panel(tab=\"military\", targetId=\"battle:{id}\")` (or `:roster` / `:targets` / `:terrain` / `:support`).");
            state.AppendLine();
            if (charter.Length + state.Length > softBudgetChars)
                return null;
        }

        // Dossier 2: Battle aftermath summaries for pending BattlePin report acks.
        if (battlePins.Count > 0)
        {
            var pinBattleIds = battlePins
                .Where(p => p.ResultBattleGuid is ulong)
                .Select(p => p.ResultBattleGuid!.Value)
                .ToHashSet();
            var aftermathRows = ParticipantAftermath.Recent(view)
                .Where(a => pinBattleIds.Contains(a.Id))
                .ToList();
            if (aftermathRows.Count > 0)
            {
                state.AppendLine("### Battle Result Summaries (`acknowledge_report`)");
                foreach (var row in aftermathRows)
                    state.AppendLine($"- {row.Summary}");
                state.AppendLine();
            }
        }

        // Dossier 3: Focused per-peer diplomacy dossiers (offers, treaties, demands, gifts, surrenders, consulates, recent messages).
        foreach (int peer in peerIds)
        {
            string peerDossier = BuildWakeUpPeerDiplomacyDossierCore(view, peer, highCapacity);
            if (!string.IsNullOrWhiteSpace(peerDossier))
            {
                state.AppendLine(highCapacity
                    ? peerDossier
                    : CapTextAtLineBoundary(
                        peerDossier,
                        WakeUpMaxPeerDossierChars,
                        $"`view_panel(tab=\"diplomacy\", targetId=\"{peer}\")`"));
                state.AppendLine();
            }
            if (charter.Length + state.Length > softBudgetChars)
                return null;
        }

        // Dossier 4: Focused pointers for events / osmosis / culture confirmation.
        if (hasEventsOrOsmosis)
            state.AppendLine("- Refresh active narrative or osmosis choices: `view_panel(tab=\"events\")`.");
        foreach (string cRef in cultureConfirmRefs.Distinct(StringComparer.OrdinalIgnoreCase))
            state.AppendLine($"- Inspect reserved culture card or era stars: `view_panel(tab=\"cultures\", targetId=\"effects:{cRef}\")` or `view_panel(tab=\"cultures\")`.");

        state.AppendLine("- On-demand context: `view_panel(tab=\"economy\" | \"cities\" | \"military\" | \"diplomacy\" | \"events\" | \"cultures\" | \"notes\")`, `map_atlas`, or `read_manual(topic=\"00_core_rules_charter\")`.");

        string body = V065RenderFacts.SanitizeWithWarning(state.ToString().TrimEnd());
        string text = charter + Environment.NewLine + Environment.NewLine + body;
        var report = PromptBudget.Measure(text);
        if (highCapacity) report.SoftBudgetCharsOverride = softBudgetChars;
        if (!report.WithinSoftBudget)
            return null;

        return (text, new PromptTokenBreakdownDto
        {
            EmpireIndex = seat,
            Turn = meta.Turn,
            Layer1CharterTokens = ManualRepository.EstimateTokens(charter),
            Layer2StateAndFeedTokens = ManualRepository.EstimateTokens(body),
            TotalChars = text.Length,
            TotalEstimatedTokens = ManualRepository.EstimateTokens(text)
        }, report);
    }

    private static void AppendWakeUpCoreHeader(StringBuilder sb, EmpireCompleteHumanView view)
    {
        var meta = view.Meta;
        var e = view.Economy;
        var dip = view.Diplomacy;
        var (endGameStatus, isLastTurn, isGameOver, causeTag) = ResolveEffectiveEndGameState(view);
        string clockTag = isLastTurn
            ? $"FINAL TURN{causeTag}"
            : isGameOver
                ? "MATCH ENDED"
                : endGameStatus;
        string rankText = meta.OwnFameRank.HasValue
            ? $"#{(meta.OwnFameRank.Value + 1).ToString(CultureInfo.InvariantCulture)}"
            : "unknown";
        string fameText = CityReadings.Text(TreasuryReading.Amount(meta.OwnFame, meta.OwnFameExact));

        string moneyStock = TreasuryReading.Stock(BalanceReading.Money(e));
        string moneyNet = TreasuryReading.Rate(TreasuryReading.MoneyNet(e));
        string bankruptFlag = e != null ? TreasuryReading.BalanceBadge(view) : string.Empty;
        string infStock = TreasuryReading.Stock(BalanceReading.Influence(e));
        string infNet = e != null ? TreasuryReading.Rate(TreasuryReading.InfluenceNet(e)) : "unknown";
        string sciNet = e != null ? TreasuryReading.Rate(TreasuryReading.Science(e)) : "unknown";
        string stability = EnginePanelInspector.Reading(e?.Stability);
        string wars = dip != null ? dip.NumberOfWars.ToString(CultureInfo.InvariantCulture) : "unknown";
        string alliances = dip != null ? dip.NumberOfAlliances.ToString(CultureInfo.InvariantCulture) : "unknown";

        sb.AppendLine($"- **Core Snapshot**: Clock=`{clockTag}` | Fame=`{fameText}` (Rank `{rankText}`) | Money=`{moneyStock}`{bankruptFlag} (`{moneyNet}/t`) | Influence=`{infStock}` (`{infNet}/t`) | Science=`{sciNet}/t` | Stability=`{stability}%` | Wars=`{wars}`, Alliances=`{alliances}`");

        string elimination = OccupationReading.Alert(view);
        if (elimination.Length != 0)
            sb.AppendLine("- " + elimination);
    }

    private static List<MandatoryBlockerDto> CollectUnmatchedHardBlockers(
        EmpireCompleteHumanView view,
        IReadOnlyList<MandatoryDecisionItem> waiting)
    {
        var extra = new List<MandatoryBlockerDto>();
        if (view.Meta is not { } meta || meta.MandatoryTurnBlockers is not { Count: > 0 } raw)
            return extra;

        int seat = meta.EmpireIndex;
        foreach (var blocker in raw)
        {
            if (blocker == null || string.IsNullOrWhiteSpace(blocker.Category))
                continue;
            if (blocker.Category == "SurrenderTerms" &&
                int.TryParse(blocker.ReferenceId, NumberStyles.Integer, CultureInfo.InvariantCulture, out int partner) &&
                view.Diplomacy?.MajorRelations?.Any(r =>
                    r != null && r.OtherEmpireIndex == partner && r.Conflict?.SurrenderSlotsRead == true &&
                    DiplomaticViewerRules.ConflictVisible(meta, r)) == true &&
                view.Diplomacy.SurrenderPropositions?.Any(s =>
                    s != null && s.EditorSlot == "CurrentSurrenderToOtherProposition" &&
                    s.Status == "None" && s.EmpireToFill == seat &&
                    s.LoserEmpireIndex == seat && s.WinnerEmpireIndex == partner) == true)
                continue;
            if (MandatoryDecisionService.IsNonBlockingNarrativeBlocker(view, blocker))
                continue;
            if (MandatoryDecisionService.IsNonBlockingBattleBlocker(view, blocker))
                continue;

            bool covered = waiting.Any(w =>
                (string.Equals(w.Category, blocker.Category, StringComparison.OrdinalIgnoreCase) &&
                 string.Equals(w.ReferenceId, blocker.ReferenceId, StringComparison.OrdinalIgnoreCase)) ||
                (string.Equals(blocker.Category, "NarrativeEvent", StringComparison.OrdinalIgnoreCase) &&
                 string.Equals(blocker.ReferenceId, "pending_narrative", StringComparison.OrdinalIgnoreCase) &&
                 w.Category is "NarrativeEvent" or "NarrativeRead") ||
                (string.Equals(blocker.Category, "SurrenderTerms", StringComparison.OrdinalIgnoreCase) &&
                 w.Category is "ForcedSurrender" or "SurrenderProposal" or "SurrenderDraft" &&
                 w.DiplomaticPeer is int peer &&
                 string.Equals(peer.ToString(CultureInfo.InvariantCulture), blocker.ReferenceId, StringComparison.OrdinalIgnoreCase)));
            if (!covered)
                extra.Add(blocker);
        }
        return extra;
    }

    private static bool TryExtractDiplomaticPeer(EmpireCompleteHumanView view, MandatoryBlockerDto blocker, out int peer)
    {
        peer = -1;
        if (blocker == null || string.IsNullOrWhiteSpace(blocker.ReferenceId))
            return false;
        string cat = blocker.Category ?? string.Empty;
        bool isDip =
            cat.Contains("Diplom", StringComparison.OrdinalIgnoreCase) ||
            cat.Contains("Demand", StringComparison.OrdinalIgnoreCase) ||
            cat.Contains("Surrender", StringComparison.OrdinalIgnoreCase) ||
            cat.Contains("Consulate", StringComparison.OrdinalIgnoreCase) ||
            cat.Contains("Gift", StringComparison.OrdinalIgnoreCase) ||
            cat.Contains("Treaty", StringComparison.OrdinalIgnoreCase);
        if (!isDip)
            return false;
        string head = blocker.ReferenceId.Split(':')[0].Trim();
        if (head.StartsWith("E", StringComparison.OrdinalIgnoreCase))
            head = head[1..];
        int arrow = head.IndexOf("->", StringComparison.Ordinal);
        if (arrow > 0)
            head = head[..arrow];
        return int.TryParse(head, NumberStyles.Integer, CultureInfo.InvariantCulture, out peer) &&
               CanShowPeerRelation(view, peer);
    }

    private static bool CanShowPeerRelation(EmpireCompleteHumanView view, int peer)
    {
        if (peer < 0 || peer == view.Meta.EmpireIndex) return false;
        var dip = view.Diplomacy;
        if (dip == null) return false;
        if (dip.GrievanceViewerEmpireIndex >= 0 &&
            (dip.GrievanceViewerEmpireIndex != view.Meta.EmpireIndex || !DiplomaticViewerRules.KnowsMajor(view.Meta, peer)))
            return false;
        return view.Meta.KnownFameStandings == null || view.Meta.KnownFameStandings.Count == 0 ||
               DiplomaticViewerRules.KnowsMajor(view.Meta, peer);
    }

    private static string? FormatWakeUpExcludedToolsSummary(
        IReadOnlyDictionary<string, string>? excludedTools,
        EmpireCompleteHumanView view)
    {
        if (excludedTools == null || excludedTools.Count == 0)
            return null;
        var filtered = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in excludedTools)
        {
            if (string.Equals(kv.Value, "StrategicInputClosed", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(kv.Value, "ReviewOnly", StringComparison.OrdinalIgnoreCase))
                continue;
            filtered[kv.Key] = kv.Value;
        }
        if (filtered.Count == 0)
            return null;
        string summary = FormatToolAvailabilitySummary(filtered, view);
        return string.IsNullOrWhiteSpace(summary) ? null : summary;
    }

    private static string BuildWakeUpPeerDiplomacyDossier(EmpireCompleteHumanView view, int peer) =>
        BuildWakeUpPeerDiplomacyDossierCore(view, peer, highCapacity: false);

    private static string BuildWakeUpPeerDiplomacyDossierCore(EmpireCompleteHumanView view, int peer, bool highCapacity)
    {
        var dip = view.Diplomacy;
        if (dip?.MajorRelations == null || !CanShowPeerRelation(view, peer))
            return string.Empty;
        var r = dip.MajorRelations.FirstOrDefault(x => x != null && x.OtherEmpireIndex == peer);
        if (r == null)
            return string.Empty;

        int seat = view.Meta.EmpireIndex;
        var sb = new StringBuilder(2048);
        string eName = OfficialEnglishLocalization.ToPureEnglishName(r.OtherEmpireName, $"Empire_{peer}");
        string faction = OfficialEnglishLocalization.FormatDefinitionLabel(null, r.OtherFactionName);
        string era = r.OtherEraIndex?.ToString(CultureInfo.InvariantCulture) ?? "Unknown";
        string leverageTag = dip.ExpansionActive == false
            ? string.Empty
            : $", Leverage=`{ConsulateChoice.LeverageStock(r)?.ToString("G29", CultureInfo.InvariantCulture) ?? "unknown"}`";

        sb.AppendLine($"### Diplomacy Dossier: Empire #{peer} {eName} ({faction}, Era {era})");
        sb.AppendLine($"- **State & War Support**: `State={r.DiplomaticState ?? "Unknown"}`, `IsAtWar={r.IsAtWar?.ToString() ?? "Unknown"}` | WarSupport: Mine `{DiplomacyNumbers.Support(r.MyWarSupport)}` vs Theirs `{EnginePanelInspector.OtherSupport(r)}` | WarScore=`{EnginePanelInspector.CurrentWarScore(r)}`{leverageTag}");
        if (!string.IsNullOrWhiteSpace(r.ActiveAgreements))
            sb.AppendLine($"- **Active Agreements**: `{r.ActiveAgreements}`");

        // Pending Agreement Proposition
        if (r.PendingAgreementProposition is { } prop && EnginePanelInspector.IsActivePendingAgreementStatus(prop.Status))
        {
            bool isCountered = string.Equals(prop.Status, "Countered", StringComparison.OrdinalIgnoreCase);
            bool viewerIsSigner = prop.SignerEmpireIndex == seat;
            string bribePart = EnginePanelInspector.FormatPropositionMoneyClause(prop.Status, prop.Bribe, viewerIsSigner, canCounter: !isCountered, exact: prop.BribeExact);
            string replyHint = viewerIsSigner ? " => " + EnginePanelInspector.AgreementReplyHint(view, r) : string.Empty;
            sb.AppendLine($"- **Pending Agreement**: `{prop.Category}` (`{prop.Status}`, Initiator=E{prop.InitiatorEmpireIndex}, Signer=E{prop.SignerEmpireIndex}, {bribePart}){replyHint}{PendingAgreementLevel.Hint(view,r)}");
        }

        // Pending Treaty Propositions
        if (r.PendingTreatyPropositions is { Count: > 0 })
        {
            foreach (var tp in r.PendingTreatyPropositions)
            {
                if (tp == null) continue;
                bool incoming = tp.SignerEmpireIndex == seat;
                string terms = EnginePanelInspector.FormatTreatyTermsSummary(tp.TreatyType, tp.Bribe, tp.PropositionStatus, incoming, tp.BribeExact);
                string replyHint = incoming ? " => " + EnginePanelInspector.TreatyReplyHint(view, r) : string.Empty;
                sb.AppendLine($"- **Pending Treaty**: `{tp.TreatyType}` (`{tp.PropositionStatus}`, Initiator=E{tp.InitiatorEmpireIndex}, Signer=E{tp.SignerEmpireIndex}, T{tp.TurnProposed} | {terms}){replyHint}");
            }
        }

        // Pending Consulate Proposal & Agreements
        string consulateLine = EnginePanelInspector.ConsulateProposalLine(view, r);
        if (consulateLine.Length > 0)
            sb.AppendLine("- " + consulateLine);
        if (r.ConsulateAgreements is { Count: > 0 } &&
            (!LiveSocietyReadout.Current(view) || ConsulateChoice.ScopedAgreements(view.Meta, r, dip.ExpansionActive)))
        {
            sb.AppendLine("- **Consulate Agreements**: " + string.Join("; ", r.ConsulateAgreements.Select(ca => $"`{ca.AgreementType}`[{ca.State}, Init=E{ca.InitiatorEmpireIndex}]")));
        }

        // Active / Incoming Demands with this peer (exact terms, grievance types, bundle payment, replies)
        bool repliesOnly = ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 20);
        foreach (string demandLine in EnginePanelInspector.DemandLines(view, r, "- ", false, repliesOnly))
            sb.AppendLine(demandLine);

        // Pending Gifts with this peer
        var peerGifts = (dip.PendingGifts ?? new List<GiftPropositionDto>())
            .Where(gf => gf != null && ActionAvailabilityEvaluator.IsActionablePendingGift(view, gf) &&
                DiplomaticViewerRules.CanReadGift(seat, gf.InitiatorEmpireIndex, gf.OtherEmpireIndex, gf.Status) &&
                (gf.IsInitiator ? gf.OtherEmpireIndex : gf.InitiatorEmpireIndex) == peer)
            .ToList();
        foreach (var gf in peerGifts)
        {
            string replyHint = !gf.IsInitiator && gf.OtherEmpireIndex == seat && gf.Status is "Proposed" or "Countered"
                ? (LiveSocietyReadout.Current(view)
                    ? " => " + EnginePanelInspector.GiftReplies(view, gf.InitiatorEmpireIndex)
                    : $" => `diplomacy(empireId={gf.InitiatorEmpireIndex}, action=\"AcceptGift\" | \"RefuseGift\")`")
                : string.Empty;
            sb.AppendLine($"- **Pending Gift** (T{gf.ProposedAtTurn}, E{gf.InitiatorEmpireIndex}->E{gf.OtherEmpireIndex}, Status=`{gf.Status}`, Money=`{DiplomacyNumbers.Amount(gf.MoneyExact, gf.MoneyCurrent)}`, Influence=`{DiplomacyNumbers.Amount(gf.InfluenceExact, gf.InfluenceCurrent)}`, Entities=`{(gf.AvailableEntities != null ? gf.AvailableEntities.Count.ToString(CultureInfo.InvariantCulture) : "unknown")}`){replyHint}");
            if (gf.AvailableEntities != null)
            {
                foreach (var asset in gf.AvailableEntities.Where(x => x != null && x.IsIncluded))
                    sb.AppendLine($"  - Included {asset.GiftType} `giftEntityId={asset.EntityGuid}` {MapIdentity.Name(asset.EntityName, "Entity")} ({asset.FailureFlags})");
            }
        }

        // Active Surrender Propositions / Drafts with this peer
        AppendWakeUpPeerSurrenderTerms(sb, view, peer);

        // Relevant available diplomatic reply actions with exact costs / payment preview
        if (r.AvailableActions is { Count: > 0 })
        {
            var replyActions = r.AvailableActions
                .Where(a => a != null && ActionAvailabilityEvaluator.IsHumanActionableDiplomaticOption(view, r, a) && IsWakeUpDiplomaticAction(a.Action, repliesOnly, view, r))
                .ToList();
            if (replyActions.Count > 0)
            {
                sb.AppendLine("- **Available Reply Actions**: " + string.Join("; ", replyActions.Select(a =>
                {
                    if (a.Action=="AcceptDemands" && EnginePanelInspector.IncludesIncomingConversion(view,peer))
                        return $"`{a.Action}`({EnginePanelInspector.AcceptanceWarning(view,peer)})";
                    if (string.Equals(a.Action, "AcceptDemands", StringComparison.OrdinalIgnoreCase) &&
                        DemandBundle.Payment(view, peer) is { } pay)
                        return FormattableString.Invariant($"`{a.Action}`(payment={pay.MoneyDueOnAcceptance:0.###}, projectedStock={pay.AfterMoneyTerms:0.###}, debt={pay.WouldEnterOrIncreaseDebt})");
                    return $"`{a.Action}`({EnginePanelInspector.FormatDiplomaticMoneyClause(a, r, separator: ", ", view: view)}Inf={DiplomacyNumbers.Amount(a.InfluenceCostExact, a.InfluenceCost)}, CanAfford={a.CanAfford})";
                })));
            }
        }

        // Recent visible messages involving this peer (JSON-escaped, tightly capped).
        AppendWakeUpPeerMessages(sb, view, peer, highCapacity);

        sb.AppendLine($"- Full diplomacy & trade: `view_panel(tab=\"diplomacy\", targetId=\"{peer}\")` | Messages: `view_panel(tab=\"messages\", targetId=\"private:{peer}\")`.");
        return sb.ToString().TrimEnd();
    }

    private static bool IsWakeUpDiplomaticAction(string? action, bool repliesOnly,
        EmpireCompleteHumanView view, MajorDiplomaticRelationDto relation)
    {
        if (string.IsNullOrWhiteSpace(action)) return false;
        if (repliesOnly)
            return EnginePanelInspector.IsProposalReply(action) || action is "AcceptGift" or "RefuseGift" ||
                EnginePanelInspector.WakeDemandResponse(view,relation,action);
        if (action.EndsWith("Agreement", StringComparison.OrdinalIgnoreCase) ||
            action.EndsWith("Treaty", StringComparison.OrdinalIgnoreCase))
            return true;
        return action.EndsWith("Demands", StringComparison.OrdinalIgnoreCase) ||
               action.EndsWith("Gift", StringComparison.OrdinalIgnoreCase) ||
               action.Contains("Surrender", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(action, "StallForTime", StringComparison.OrdinalIgnoreCase);
    }

    private static void AppendWakeUpPeerSurrenderTerms(StringBuilder sb, EmpireCompleteHumanView view, int peer)
    {
        var list = view.Diplomacy?.SurrenderPropositions;
        if (list == null || list.Count == 0) return;

        int seat = view.Meta.EmpireIndex;
        var active = list.Where(sp => sp != null &&
            DiplomaticViewerRules.CanReadSurrender(seat, sp.WinnerEmpireIndex, sp.LoserEmpireIndex, sp.EmpireToFill, sp.Status) &&
            (sp.WinnerEmpireIndex == seat ? sp.LoserEmpireIndex : sp.WinnerEmpireIndex) == peer).ToList();
        if (active.Count == 0) return;

        if (active.Count > 1)
            sb.AppendLine($"- **Multiple Surrender Slots for E{peer} (`{active.Count}` separate slots — distinct bilateral drafts/offers; do not merge totals)**");
        for (int si = 0; si < active.Count; si++)
        {
            var sp = active[si];
            string slotTag = active.Count > 1
                ? $"[Slot {si + 1}/{active.Count} vs E{peer}{(sp.EditorSlot != null ? $", EditorSlot={sp.EditorSlot}, ReceivesEdits={sp.ReceivesEdits?.ToString() ?? "unknown"}" : ", submitted")}] "
                : string.Empty;
            sb.AppendLine($"- **Surrender Terms** {slotTag}({EnginePanelInspector.SurrenderIdentity(sp)}, WinnerWarScore=`{DiplomacyNumbers.Amount(sp.WinnerWarScoreExact, sp.WinnerWarScore, true)}`, DemandCost=`{DiplomacyNumbers.Amount(sp.OverallDemandCostExact, sp.OverallDemandCost)}`, TerritoriesCost=`{DiplomacyNumbers.Amount(sp.IncludedTerritoriesCostExact, sp.IncludedTerritoriesCost)}`{SurrenderBalance.FormatHeaderBalance(sp)})");
            bool editing = SurrenderSelection.IsDraft(sp) && sp.EmpireToFill == seat;
            if (editing)
            {
                string op = SurrenderSelection.ForceSlot(sp) ? "force" : "propose";
                sb.AppendLine(sp.ReceivesEdits == false
                    ? "  - Private draft (read-only while another slot is active)."
                    : $"  - Edit via `surrender_terms(empireId={peer}, op=\"{op}\", submit=false)`. {SurrenderBalance.DraftStatus(view, sp)}");
            }
            else if (SurrenderSelection.ReplyEmpire(sp) is int actor && actor == seat)
            {
                int sender = actor == sp.LoserEmpireIndex ? sp.WinnerEmpireIndex : sp.LoserEmpireIndex;
                sb.AppendLine($"  - Received from E{sender}. {SurrenderBalance.Reply(view, sp, sender)}");
            }

            if (sp.TerritoryTerms != null)
            {
                string FormatTerr(SurrenderTerritoryTermDto t) =>
                    $"{EnginePanelInspector.FormatSurrenderTerritoryLabel(view, t.TerritoryIndex)} ({t.Connectivity}, cost {DiplomacyNumbers.Amount(t.WarCostExact, t.WarCost)})";
                var visible = sp.TerritoryTerms.Where(t => t != null &&
                    (!ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 17) || SocietyVisibility.Explored(view, t.TerritoryIndex))).ToList();
                var included = visible.Where(t => t.Included).Select(FormatTerr).ToList();
                sb.AppendLine("  - Included territories: " + (included.Count == 0 ? "none" : string.Join(", ", included)));
                if (editing)
                {
                    var eligible = visible.Where(t => !t.Included && t.FailureFlags == "None").Select(FormatTerr).ToList();
                    if (eligible.Count > 0)
                        sb.AppendLine("  - Eligible territory additions: " + string.Join(", ", eligible));
                }
            }

            if (sp.DemandTerms != null)
            {
                foreach (var term in sp.DemandTerms.Where(t => t != null && (editing || t.Included)))
                {
                    string stateText = term.Included ? "included" : "excluded";
                    string terrPart = SocietyVisibility.Explored(view, term.TargetTerritoryIndex)
                        ? $", {EnginePanelInspector.FormatSurrenderTerritoryLabel(view, term.TargetTerritoryIndex)}"
                        : string.Empty;
                    string moneyPart = SurrenderLedger.Amount(term) is decimal total ? FormattableString.Invariant($", Money total {total:0.###}") : string.Empty;
                    sb.AppendLine($"  - Demand#{DemandIdentity.Label(term)} ({stateText}): `{term.GrievanceType}` `{term.DemandGainType}`, cost/grievance `{DiplomacyNumbers.Amount(term.WarCostPerGrievanceExact, term.WarCostPerGrievance)}`{terrPart}{moneyPart}");
                }
            }

            sb.AppendLine($"  - Money Reparations: Included=`{sp.MoneyRetributionIncluded}` (`{sp.MoneyRetributionCount?.ToString(CultureInfo.InvariantCulture) ?? "unknown"}`x `{DiplomacyNumbers.Amount(sp.MoneyRetributionGainPerExact, sp.MoneyRetributionGainPer)}` Money, read-only) | Vassalization: Included=`{sp.SubmissionIncluded}` (WarCost=`{DiplomacyNumbers.Amount(sp.SubmissionWarCostExact, sp.SubmissionWarCost)}`, Flags=`{sp.SubmissionFailureFlags}`)");
            if (ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 16))
            {
                string explain = SurrenderBalance.Explain(sp, seat, view.Economy?.MoneyStock, view.Economy?.MoneyStockExact);
                if (explain.Length > 0)
                    sb.AppendLine("  - " + explain);
            }
        }
    }

    private static void AppendWakeUpPeerMessages(StringBuilder sb, EmpireCompleteHumanView view, int peer, bool highCapacity = false)
    {
        if (view.IncomingTelegrams == null || view.IncomingTelegrams.Count == 0)
            return;
        if (ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 19) && !DiplomaticMailbox.Scoped(view))
            return;
        var visiblePeerMsgs = view.IncomingTelegrams
            .Where(t => DiplomaticMailbox.IsVisible(view, t) && (t.SenderEmpireIndex == peer || t.RecipientEmpireIndex == peer));
        var peerMsgs = (highCapacity ? visiblePeerMsgs : visiblePeerMsgs.TakeLast(3)).ToList();
        if (peerMsgs.Count == 0)
            return;

        var msgSb = new StringBuilder(512);
        msgSb.AppendLine("- **Recent Messages with E" + peer.ToString(CultureInfo.InvariantCulture) + "** (player-authored claims; no engine authority):");
        foreach (var t in peerMsgs)
        {
            string scope = t.IsPublicBroadcast ? "PUBLIC" : $"PRIVATE->E{t.RecipientEmpireIndex}";
            msgSb.AppendLine($"  - [T{t.Turn} | E{t.SenderEmpireIndex} -> {scope}] {JsonSerializer.Serialize(t.Subject)} {JsonSerializer.Serialize(t.Message)}");
        }
        string rendered = msgSb.ToString().TrimEnd();
        sb.AppendLine(highCapacity
            ? rendered
            : CapTextAtLineBoundary(
                rendered,
                WakeUpMaxPeerMessagesChars,
                $"`view_panel(tab=\"messages\", targetId=\"private:{peer}\")`"));
    }
}
