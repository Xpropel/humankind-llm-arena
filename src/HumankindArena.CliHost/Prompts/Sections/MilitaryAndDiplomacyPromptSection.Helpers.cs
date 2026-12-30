using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class TurnPromptAssembler
{
    // A counteroffer returns to the initiator, who may now be the signer.
    private static string TreatySourceLabel(string? status, int initiator, int signer, int peer) =>
        status == "Proposed" && initiator == peer && peer >= 0 && signer != peer
            ? $"From E{peer}"
            : $"Original initiator={SurrenderBalance.FormatEmpireSeat(initiator)}, Current signer={SurrenderBalance.FormatEmpireSeat(signer)}";

    private static string TreatyBriefing(EmpireCompleteHumanView view, MajorDiplomaticRelationDto r, PendingTreatyPropositionDto tp)
    {
        var m = view.Meta;
        bool incomingTreaty = tp.SignerEmpireIndex == m.EmpireIndex;
        string tTerms = EnginePanelInspector.FormatTreatyTermsSummary(tp.TreatyType, tp.Bribe, tp.PropositionStatus, incomingTreaty, tp.BribeExact);
        if (incomingTreaty)
        {
            string legalActs = EnginePanelInspector.TreatyReplyHint(view, r);
            return $"- **[INCOMING TREATY PROPOSITION — Same-Turn Mandatory]** `{tp.TreatyType}` (`Status={tp.PropositionStatus}`, {TreatySourceLabel(tp.PropositionStatus, tp.InitiatorEmpireIndex, tp.SignerEmpireIndex, r.OtherEmpireIndex)}, Proposed T{tp.TurnProposed} | {tTerms}) => {legalActs}";
        }
        if (EnginePanelInspector.CounterAwaitingPeer(view, r, treaty: true))
            return $"- **[OUTBOUND TREATY COUNTER]** `{tp.TreatyType}` awaiting original proposer E{r.OtherEmpireIndex} (`Status={tp.PropositionStatus}`, Proposed T{tp.TurnProposed} | {tTerms}).";
        if (tp.InitiatorEmpireIndex == m.EmpireIndex && tp.SignerEmpireIndex >= 0)
            return $"- **[OUTBOUND TREATY PROPOSITION]** You proposed `{tp.TreatyType}` (`Status=`{tp.PropositionStatus}``, awaiting Empire #{tp.SignerEmpireIndex}'s same-turn response; does NOT block your `end_turn` | {tTerms}).";
        return $"- **[TREATY PROPOSITION — Respondability=unknown/unlinked]** `{tp.TreatyType}` (`Status=`{tp.PropositionStatus}``, Initiator={SurrenderBalance.FormatEmpireSeat(tp.InitiatorEmpireIndex)}, Signer={SurrenderBalance.FormatEmpireSeat(tp.SignerEmpireIndex)} | {tTerms} — refresh diplomacy panel).";
    }

    private static void CollectRouteChecks(HudPromptContext ctx, ArmyCompleteState army, float? movement,
        string row, List<(string Row,string Cue)> checks, List<(string Row,string Cue)> atGoal)
    {
        var view = ctx.View;
        if (army.OwnCondition?.HasGoToAction == true) ctx.DetailPlan?.RouteRows?.Add((army,"- " + row));
        if (EnginePanelInspector.PositiveRouteCheck(view, army, movement) is {Length:>0} pending)
            checks.Add(("- " + row, pending));
        else if (EnginePanelInspector.AtActiveGoal(view, army) is {Length:>0} unconfirmed)
            atGoal.Add(("- " + row, unconfirmed));
    }

    private static string FitMilitaryRoutes(HudPromptContext ctx, string chunk, int budget,
        List<(string Row,string Cue)> checks, List<(string Row,string Cue)> atGoal)
    {
        chunk = EnginePanelInspector.AddRouteChecks(chunk, budget, checks);
        chunk = EnginePanelInspector.AddCurrentRouteGuide(ctx.View, chunk, budget);
        if (atGoal.Count != 0) chunk = EnginePanelInspector.AddRouteChecks(chunk, budget, atGoal);
        ctx.DetailPlan?.Consider(ctx.View, chunk, budget, checks);
        return chunk;
    }

    /// <summary>Counts how many complete <c>Own Army</c> rows the shown prefix of a full 2-3-line-per-army list contains.</summary>
    private static int CountOwnArmiesRendered(IReadOnlyList<string> ownLines, int shownLineCount)
    {
        int armies = 0;
        for (int i = 0; i < shownLineCount && i < ownLines.Count; i++)
        {
            if (ownLines[i].StartsWith("- **Own Army", StringComparison.Ordinal))
                armies++;
        }
        return armies;
    }

    /// <summary>
    /// Compact one-line form of the [L2.9] upgrade/heal diagnostics line for roster rows that must fold
    /// their unit detail (keeps the engine reason/cost tokens, drops the repeated legend prefix).
    /// </summary>
    private static string ShortenCompactDiagnostics(string diagnostics)
    {
        string raw = diagnostics?.Trim() ?? string.Empty;
        const string legendPrefix = "**Upgrade / Heal Diagnostics (`army_upkeep`)**: ";
        if (raw.StartsWith(legendPrefix, StringComparison.Ordinal))
            raw = raw[legendPrefix.Length..];
        return raw.Length <= 300 ? raw : OfficialEnglishLocalization.TruncateAtWordBoundary(raw, 300);
    }

    private static string FilterEmbassyOptionsWithoutExpansion(string embassyOptions)
    {
        if (string.IsNullOrWhiteSpace(embassyOptions)) return string.Empty;
        var kept = new List<string>();
        foreach (string rawPart in embassyOptions.Split(" | ", StringSplitOptions.RemoveEmptyEntries))
        {
            string part = rawPart.Trim();
            if (part.Length == 0) continue;
            if (part.StartsWith("Leverage=", StringComparison.Ordinal) ||
                part.StartsWith("LeverageActions=", StringComparison.Ordinal) ||
                part.StartsWith("ReduceWarMorale=", StringComparison.Ordinal) ||
                part.StartsWith("RenounceGrievanceLP=", StringComparison.Ordinal))
                continue;
            kept.Add(part);
        }
        return string.Join(" | ", kept);
    }

    private static List<ArmyCompleteState> OrderVisibleForeignArmiesForPrompt(EmpireCompleteHumanView view)
    {
        var list = view.Military?.VisibleForeignArmies;
        if (list == null || list.Count <= 1) return list ?? new List<ArmyCompleteState>();

        int anchorCap = (view.Military?.OwnArmies != null ? view.Military.OwnArmies.Count : 0)
            + (view.Settlements != null ? view.Settlements.Count : 0);
        var anchors = new List<(int Col, int Row)>(anchorCap);
        if (view.Military?.OwnArmies != null)
            foreach (var oa in view.Military.OwnArmies)
                if (oa != null && oa.Column >= 0 && oa.Row >= 0) anchors.Add((oa.Column, oa.Row));
        if (view.Settlements != null)
            foreach (var st in view.Settlements)
                if (st != null && st.Column >= 0 && st.Row >= 0) anchors.Add((st.Column, st.Row));

        int w = Math.Max(0, view.Meta.WorldWidth);
        bool wrap = view.Meta.WorldWrap && w > 0;
        int DistToOwn(ArmyCompleteState fa)
        {
            if (fa.MinDistanceToOwnArmy is int minDist && minDist >= 0) return minDist;
            if (anchors.Count == 0 || fa.Column < 0 || fa.Row < 0) return int.MaxValue;
            int best = int.MaxValue;
            foreach (var (ac, ar) in anchors)
            {
                int dx = Math.Abs(fa.Column - ac);
                if (wrap) dx = Math.Min(dx, w - dx);
                int dy = Math.Abs(fa.Row - ar);
                int d = dx + dy;
                if (d < best) best = d;
            }
            return best;
        }

        int HostileRank(ArmyCompleteState fa)
        {
            if (fa.IsAtWarWithViewer == true || fa.CanBeAttackPreviewTarget == true || fa.CanBeAttackedByViewer == true)
                return 0;
            var rel = view.Diplomacy?.MajorRelations?.FirstOrDefault(r => r != null && r.OtherEmpireIndex == fa.OwnerEmpireIndex);
            if (rel != null && EnginePanelInspector.IsRelationAtWar(rel)) return 0;
            return 1;
        }

        return list.Where(fa => fa != null)
            .OrderBy(HostileRank)
            .ThenBy(DistToOwn)
            .ThenByDescending(fa => fa.CombatStrengthExact ?? (fa.CombatStrength is float cs && float.IsFinite(cs) ? (decimal)cs : 0m))
            .ThenBy(fa => fa.ArmyGuid)
            .ToList();
    }

    private static List<MajorDiplomaticRelationDto> OrderMajorRelationsForPrompt(
        EmpireCompleteHumanView view,
        DiplomacyCompleteState dip,
        List<MajorDiplomaticRelationDto> visibleRelations,
        List<SurrenderPropositionDto> liveSurrenders)
    {
        if (visibleRelations.Count <= 1) return visibleRelations;
        int Rank(MajorDiplomaticRelationDto r)
        {
            if (EnginePanelInspector.IsRelationAtWar(r) || r.IsAtWar == true ||
                liveSurrenders.Any(sp => sp.WinnerEmpireIndex == r.OtherEmpireIndex || sp.LoserEmpireIndex == r.OtherEmpireIndex))
                return 0;
            bool isCrisisOrPending = string.Equals(r.DiplomaticState, "Crisis", StringComparison.OrdinalIgnoreCase) ||
                (r.PendingAgreementProposition != null && EnginePanelInspector.IsActivePendingAgreementStatus(r.PendingAgreementProposition.Status)) ||
                (r.PendingTreatyPropositions is { Count: > 0 }) ||
                EnginePanelInspector.ViewerDemandRows(view, r.OtherEmpireIndex).Any();
            if (isCrisisOrPending) return 1;
            if (dip.LiegeEmpireIndex == r.OtherEmpireIndex ||
                (dip.VassalEmpireIndices != null && dip.VassalEmpireIndices.Contains(r.OtherEmpireIndex)))
                return 2;
            return 3;
        }
        return visibleRelations.OrderBy(Rank).ThenBy(r => r.OtherEmpireIndex).ToList();
    }

    private static string FormatMinorPromptLine(MinorFactionRelationDto mf, string mName, bool isHighCapacity)
    {
        string nextHint = EnginePanelInspector.FormatMinorContactStepHint(mf);
        if (EnginePanelInspector.IsCitylessRebelMinor(mf))
        {
            string statusPart = EnginePanelInspector.FormatMinorStatusDisplay(mf, includeEra: false);
            string pf = string.IsNullOrWhiteSpace(mf.PatronizeFailures) ? "NoCity" : mf.PatronizeFailures.Trim();
            return $"  - `minorId={mf.MinorEmpireIndex}` **{mName}** | Peaceful=`{mf.IsPeaceful?.ToString() ?? "unknown"}`, {statusPart}, Terrs=[], PatronizeFlags=`{pf}`{nextHint}";
        }
        if (EnginePanelInspector.IsNoCityLegacyBlockedMinor(mf))
        {
            string pf = string.IsNullOrWhiteSpace(mf.PatronizeFailures) ? "NoCity" : mf.PatronizeFailures.Trim();
            string treatiesPart = mf.EnactedTreaties is { Count: > 0 }
                ? $", ActiveTreaties=[{string.Join(", ", mf.EnactedTreaties)}]"
                : (mf.EnactedTreatiesCount > 0 ? $", ActiveTreatiesCount=`{mf.EnactedTreatiesCount}`" : string.Empty);
            return $"  - `minorId={mf.MinorEmpireIndex}` **{mName}** | Actionability=`NONE (NoCity — new patronage/treaty orders blocked; PatronizeFlags={pf})` | SurvivingNative: MyPatronageStock=`{DiplomacyNumbers.Amount(mf.MyPatronageStockExact, mf.MyPatronageStock, true)}`{(mf.PatronageLevelApplied >= 0 ? $", Applied=`L{mf.PatronageLevelApplied}`" : string.Empty)}{treatiesPart}{nextHint}";
        }
        string poolNote = mf.TotalPatronageExact.HasValue || mf.TotalPatronage.HasValue
            ? $", AllEmpiresPool=`{DiplomacyNumbers.Amount(mf.TotalPatronageExact, mf.TotalPatronage, true)}`"
            : string.Empty;
        return $"  - `minorId={mf.MinorEmpireIndex}` **{mName}** | Peaceful=`{mf.IsPeaceful?.ToString() ?? "unknown"}`, Status=`{mf.Status}`, RemainingLife=`{DiplomacyNumbers.Amount(mf.RemainingLifeTurnsExact, mf.RemainingLifeTurns, mf.RemainingLifeTurnsExact.HasValue)}`t, Terrs=[{string.Join(",", mf.TerritoryIndices)}] | MyPatronageStock=`{DiplomacyNumbers.Amount(mf.MyPatronageStockExact, mf.MyPatronageStock, true)}` (Net=`{DiplomacyNumbers.Signed(DiplomacyNumbers.Read(mf.MyPatronageNetExact, mf.MyPatronageNet, true))}/t`, MyShare=`{DiplomacyNumbers.Share(mf)}`{poolNote}){EnginePanelInspector.FormatMinorPatronageCompactTag(mf, isHighCapacity)}, Permission=`{mf.CurrentPermission}`{(string.IsNullOrWhiteSpace(mf.PatronizeFailures) || mf.PatronizeFailures == "None" ? "" : $", PatronizeFlags=`{mf.PatronizeFailures}`")}{nextHint}";
    }
}
