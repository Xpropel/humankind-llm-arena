using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    private static string DisplayDiplomaticCost(float cost) => cost >= 0f && float.IsFinite(cost) ? $"{cost:0.###}" : "unknown";

    /// <summary>
    /// Patrol #104 (FB#52/#56): Concise human-UI-parity explanation of Independent Peoples
    /// <c>Status</c> &amp; <c>RemainingLife</c> lifecycle rules (verified against
    /// <c>%MinorFactionScreenLifetimeZenithDescription</c>, <c>%MinorFactionScreenLifetimeDeclineDescription</c>,
    /// <c>TurnEndPass_UpdatePatronage</c>, and <c>SetMinorInDecline</c>).
    /// </summary>
    public static string FormatMinorLifecycleRuleLine() =>
        "- *Independent Peoples Lifecycle (`Status` & `RemainingLife`)*: `Young` -> `Zenith` -> `InDecline` -> `Dying`. Qualifying patronage or trade extends `RemainingLife` (new patronage adds `Ceiling(AddedLifeTimeInTurnsForNewPatronnage * DefaultGameSpeedMultiplier)` turns; trade uses `TradeResourceLifeGainRPN`). The decline threshold depends on the rules and game speed. Crossing it does not guarantee a status change.";

    public static string DiplomaticMoney(DiplomaticActionOptionDto action) => DiplomacyNumbers.Amount(action.MoneyCostExact,action.MoneyCost);

    public static string DiplomaticSupport(DiplomaticActionOptionDto action, bool partner = false)
    {
        var amount=DiplomacyNumbers.Read(partner?action.OtherWarSupportGainExact:action.MyWarSupportGainExact,
            partner?action.OtherWarSupportGain:action.MyWarSupportGain,true);
        return amount.HasValue && (action.HasWarSupportPreview || amount.Value!=0)
            ? amount.Value.ToString("+0.############################;-0.############################;0",System.Globalization.CultureInfo.InvariantCulture)
            : "unknown";
    }

    public static string FormatEmbassyAccess(EmpireCompleteHumanView view, MajorDiplomaticRelationDto relation, bool compact)
    {
        var access = DiplomaticViewerRules.ReadViewerAccess(view.Meta, relation);
        if (access == null) return "";
        string text = $"CrossTerritory={access.CanCrossTerritory}, CrossCity={access.CanCrossCity}";
        if (!compact)
            text += $", CrossBattle={access.CanCrossBattle}, JoinBattle={access.CanJoinBattle}, BaseWarSupport={access.BaseWarSupport}";
        if (access.ProposalTimeoutEndTurn > view.Meta.Turn)
        {
            int peer = relation.OtherEmpireIndex;
            int viewer = view.Meta.EmpireIndex;
            bool hasPendingOffer =
                (relation.PendingAgreementProposition != null &&
                 IsActivePendingAgreementStatus(relation.PendingAgreementProposition.Status)) ||
                (relation.PendingTreatyPropositions != null && relation.PendingTreatyPropositions.Count > 0) ||
                (relation.PendingConsulateProposition != null &&
                 IsActivePendingAgreementStatus(relation.PendingConsulateProposition.Status)) ||
                (view.Diplomacy?.PendingGifts?.Any(g => g != null &&
                    ActionAvailabilityEvaluator.IsActionablePendingGift(view, g) &&
                    (g.IsInitiator ? g.OtherEmpireIndex : g.InitiatorEmpireIndex) == peer) == true) ||
                (view.Diplomacy?.SurrenderPropositions?.Any(s => s != null &&
                    !SurrenderSelection.IsDraft(s) &&
                    DiplomaticViewerRules.CanReadSurrender(viewer, s.WinnerEmpireIndex, s.LoserEmpireIndex, s.EmpireToFill, s.Status) &&
                    (s.WinnerEmpireIndex == viewer ? s.LoserEmpireIndex : s.WinnerEmpireIndex) == peer) == true);
            string pendingNote = hasPendingOffer
                ? "; PendingOfferLink=unlinked (separate from Pending Propositions listed below)"
                : "; not an incoming/pending offer awaiting reply";
            text += $", ProposalTimeoutEnds=T{access.ProposalTimeoutEndTurn} (Target=E{peer}, TimerType=EmbassyProposalCooldown, ProposalType=unknown/unlinked, Respondable=false; Embassy Proposal Cooldown / ProposalCooldownEnds=T{access.ProposalTimeoutEndTurn}: can propose again after this turn; not an expiring treaty; native timer does not identify which proposal type triggered it{pendingNote}) — advisory native embassy timer (does not block every proposal verb; check Available diplomacy Actions / CanAfford per verb)";
        }
        if (IsRelationAtWar(relation) && (!compact || access.AllOutWarStabilityPenalty is >0 or <0))
            text += $", AllOutWarStabilityPenalty={DiplomacyNumbers.Support(access.AllOutWarStabilityPenalty)}";
        return text;
    }

    public static string FormatMinorContactStepHint(MinorFactionRelationDto mf)
    {
        if (mf.CampRequests?.Count>0)
            return " => Camp request visible. Check the diplomacy panel for selectable outposts and blockers.";
        string pf = mf.PatronizeFailures ?? string.Empty;
        bool hasNoCity = pf.Contains("NoCity", StringComparison.OrdinalIgnoreCase);
        bool hasNoTerrs = mf.TerritoryIndices == null || mf.TerritoryIndices.Count == 0;
        if (hasNoCity && (mf.IsPeaceful == false || hasNoTerrs))
        {
            if (IsNoCityLegacyBlockedMinor(mf))
                return " => *NoCity: new patronage/treaty orders unavailable; surviving native stock/treaties are listed separately and not revoked here*";
            if (mf.IsPeaceful == true)
                return " => *City-less minor (`NoCity`, peaceful): new patronage/treaty orders unavailable while no city is held*";
            return " => *City-less hostile Rebels/Raiders (`NoCity`): no diplomacy or patronage actions exist in HUMANKIND — combat-only*";
        }
        if (pf.Contains("NotVisible", StringComparison.OrdinalIgnoreCase))
            return " => *Step 1: Explore their City hex first (`NotVisible`)*";
        if (pf.Contains("NotInContactWithMinor", StringComparison.OrdinalIgnoreCase) &&
            (string.IsNullOrWhiteSpace(mf.CurrentPermission) || mf.CurrentPermission.Equals("None", StringComparison.OrdinalIgnoreCase)))
        {
            return $" => *Step 1: Enact Open Contact via `minor_action(op=\"treaty\", minorId={mf.MinorEmpireIndex}, treaty=\"OpenContact\")` to unlock Patronage*";
        }
        if (pf.Contains("MinorFactionInDecline", StringComparison.OrdinalIgnoreCase))
            return " => *Minor faction is in decline (`MinorFactionInDecline`): patronage and treaties are rejected*";
        if (pf.Contains("MinorCrisisFromSourceEmpire", StringComparison.OrdinalIgnoreCase))
            return " => *Rebel/crisis minor originated from your empire (`MinorCrisisFromSourceEmpire`): cannot patronize or sign treaties*";
        if (pf.Contains("InvolvedInBattleWithEmpire", StringComparison.OrdinalIgnoreCase))
            return " => *Active battle between your forces and this minor (`InvolvedInBattleWithEmpire`): resolve combat first*";
        if (pf.Contains("LockedByEra", StringComparison.OrdinalIgnoreCase))
            return " => *Era 0 Neolithic empires cannot enact minor treaties (`LockedByEra`)*";
        if (pf.Contains("MinorEmpireNotValidState", StringComparison.OrdinalIgnoreCase))
            return " => *Minor faction is not in a valid diplomatic state (`MinorEmpireNotValidState`)*";
        return string.Empty;
    }

    /// <summary>Full minor-faction patronage surface (pool / investment tiers / applied level / tier costs / all 9 treaties with Influence cost &amp; flags).</summary>
    public static string FormatMinorPatronagePanelDetail(
        MinorFactionRelationDto mf,
        float? viewerInfluenceStock = null,
        decimal? influenceExact = null,
        bool omitPool = false,
        bool omitPatronageGroups = false)
    {
        if (TryFormatCitylessRebelPatronageDetail(mf, out string rebelDetail))
            return rebelDetail;
        var parts = new List<string>();
        if (!omitPool)
            parts.Add($"TotalPatronagePool=`{DiplomacyNumbers.Amount(mf.TotalPatronageExact,mf.TotalPatronage,true)}` (all empires combined, NOT a cap)");
        parts.Add($"MoneyInvestLevel=`{FormatPatronageLevelLabel(mf.MoneyInvestmentLevel)}`{(mf.MoneyInvestmentTurnBegin >= 0 ? $" (since T{mf.MoneyInvestmentTurnBegin})" : string.Empty)}");
        parts.Add($"InfluenceInvestLevel=`{FormatPatronageLevelLabel(mf.InfluenceInvestmentLevel)}`{(mf.InfluenceInvestmentTurnBegin >= 0 ? $" (since T{mf.InfluenceInvestmentTurnBegin})" : string.Empty)}");
        if (mf.PatronageLevelApplied >= 0)
        {
            parts.Add($"PatronageLevelApplied=`{mf.PatronageLevelApplied}`");
            string next = NextPatronageLevel(mf);
            if (next.Length > 0) parts.Add(next);
        }
        if (mf.DeclineThresholdTurns >= 0)
            parts.Add($"Decline lifetime condition: RemainingLife < {mf.DeclineThresholdTurns}t at Zenith (other conditions may apply)");
        if (mf.PatronageLevelForScore >= 0)
            parts.Add($"Current score qualifies for L{mf.PatronageLevelForScore} before treaty prerequisites");
        if (mf.EnactedTreatiesKnown)
            parts.Add("Active treaties=[" + string.Join(", ", mf.EnactedTreaties) + "]");
        if (!omitPatronageGroups)
        {
            foreach (var group in mf.PatronageGroups)
            {
                string criteria = group.Level == 0 ? "base" : GroupThreshold(group);
                if (criteria.Length > 0)
                    parts.Add($"L{group.Level} ({criteria})" + (group.Treaties.Count > 0 ? $" [{string.Join(", ", group.Treaties)}]" : ""));
            }
        }
        // An unread relation leaves this engine flag unassigned. Do not silently present
        // default false/zero as known treaty or affinity information in such a frame.
        if (mf.SameReligion.HasValue)parts.Add($"SameReligion={mf.SameReligion}");
        if (mf.InInfluenceZone.HasValue)parts.Add($"InInfluenceZone={mf.InInfluenceZone}");
        if (mf.EnactedTreatiesCount>=0)parts.Add($"EnactedTreaties={mf.EnactedTreatiesCount}");
        if (mf.InvestmentTiers?.Count > 0)
            parts.Add("Tier cost and patronage gain per turn [" + string.Join(", ", mf.InvestmentTiers.Select(t =>
                $"{t.Currency}/{t.Tier} {DiplomacyNumbers.Amount(t.CostExact,t.Cost)} => {DiplomacyNumbers.Amount(t.PatronageGainExact,t.PatronageGain,true)}")) + "]");
        string currentQuotes=ActiveInvestmentQuotes(mf);
        if (currentQuotes.Length>0)parts.Add(currentQuotes);
        string costList = FormatPatronageCostList(mf);
        if (!string.IsNullOrEmpty(costList))
            parts.Add($"{costList} (ongoing per-turn stream upkeep via `op=\"patronize\"`; adds to `Net/t` & extends `RemainingLife` each turn end until set to `level=\"None\"`)");
        if (DiplomacyNumbers.Read(influenceExact,viewerInfluenceStock,true) is decimal influence)
            parts.Add($"YourInfluenceStock=`{influence:0.0###########################}` Inf");
        string enactList = FormatEnactTreatyStatusList(mf);
        if (!string.IsNullOrEmpty(enactList)) parts.Add(enactList);
        AppendExtendedMinorFacts(parts, mf);
        return $"- **Patronage Detail (`minor_action`)**: {string.Join(", ", parts)}";
    }

    private static void AppendExtendedMinorFacts(List<string> parts, MinorFactionRelationDto mf)
    {
        if (!string.IsNullOrWhiteSpace(mf.HomeStatus))
            parts.Add($"HomeStatus=`{mf.HomeStatus}`");
        if (mf.CanAttackViewer.HasValue)
            parts.Add($"CanAttackViewer=`{mf.CanAttackViewer.Value}`");
        if (mf.IdeologicalAxes is { Count: > 0 })
        {
            var axes = mf.IdeologicalAxes
                .Where(a => a != null && !string.IsNullOrWhiteSpace(a.AxisName))
                .Select(a => $"{a.AxisName}={a.Value}" + (!string.IsNullOrWhiteSpace(a.OrientationName) ? $"({a.OrientationName})" : ""))
                .ToList();
            if (axes.Count > 0) parts.Add($"IdeologyAxes=[{string.Join(", ", axes)}]");
        }
        string? knownPatronsPart = FormatKnownPatronsPart(mf);
        if (!string.IsNullOrEmpty(knownPatronsPart)) parts.Add(knownPatronsPart);
        if (mf.KnownCompetitorTreaties is { Count: > 0 })
        {
            var comps = mf.KnownCompetitorTreaties
                .Where(c => c != null && string.Equals(c.Treaty?.Trim(), "Puppet", StringComparison.OrdinalIgnoreCase) &&
                    c.KnownMajorEmpireIndices is { Count: > 0 })
                .Select(c => $"{c.Treaty}:[{string.Join(",", c.KnownMajorEmpireIndices.Select(e => $"E{e}"))}]")
                .ToList();
            if (comps.Count > 0) parts.Add($"CompetitorTreaties=[{string.Join("; ", comps)}]");
        }
        AppendActiveTreatyYieldsPart(parts, mf, ignoreNoCity: false);
    }

    internal static void AppendActiveTreatyYieldsPart(List<string> parts, MinorFactionRelationDto mf, bool ignoreNoCity = false)
    {
        static string Exact(decimal n) => n.ToString("G29", System.Globalization.CultureInfo.InvariantCulture);
        static string Signed(decimal n) => n.ToString("+0.############################;-0.############################;0", System.Globalization.CultureInfo.InvariantCulture);

        bool zeroEnacted = mf.EnactedTreatiesCount == 0 ||
            (mf.EnactedTreatiesKnown && (mf.EnactedTreaties == null || mf.EnactedTreaties.Count == 0));
        bool noCity = !string.IsNullOrWhiteSpace(mf.PatronizeFailures) &&
            mf.PatronizeFailures.Contains("NoCity", StringComparison.OrdinalIgnoreCase);
        bool permNoneUnenacted = string.Equals(mf.CurrentPermission?.Trim(), "None", StringComparison.OrdinalIgnoreCase) &&
            mf.EnactedTreatiesCount is null or <= 0;
        if (mf.ActiveTreatyYields is { } y && !zeroEnacted && !permNoneUnenacted && (ignoreNoCity || !noCity || mf.EnactedTreaties is { Count: > 0 } || mf.EnactedTreatiesCount > 0))
        {
            string perm = mf.CurrentPermission ?? string.Empty;
            bool allowTrade = !mf.EnactedTreatiesKnown || perm.Contains("Trade", StringComparison.OrdinalIgnoreCase) ||
                (mf.EnactedTreaties?.Any(t => t.Contains("Trading", StringComparison.OrdinalIgnoreCase)) ?? false);
            bool allowRent = !mf.EnactedTreatiesKnown || perm.Contains("RentArmy", StringComparison.OrdinalIgnoreCase) ||
                (mf.EnactedTreaties?.Any(t => t.Contains("Mercenary", StringComparison.OrdinalIgnoreCase)) ?? false);
            var yp = new List<string>(9);
            if (y.MoneyGainForMajorExact is decimal mg && mg != 0m) yp.Add($"Money={Signed(mg)}");
            if (y.ResearchGainForMajorExact is decimal rg && rg != 0m) yp.Add($"Science={Signed(rg)}");
            if (y.InfluenceGainForMajorExact is decimal ig && ig != 0m) yp.Add($"Influence={Signed(ig)}");
            if (y.TradeCostMultiplierExact is decimal tm && tm != 1m) yp.Add($"TradeCostMult=x{Exact(tm)}");
            if (y.RentCostMultiplierExact is decimal rm && rm != 1m) yp.Add($"RentCostMult=x{Exact(rm)}");
            if (y.IdeologicalAxisModifierNetExact is decimal idm && idm != 0m) yp.Add($"IdeologyNet={Signed(idm)}");
            if (y.AgentPatronageBonusExact is decimal ab && ab != 0m) yp.Add($"AgentBonus={Signed(ab)}");
            if (allowTrade && y.TradingPatronageBonusExact is decimal tb && tb != 0m) yp.Add($"TradePatronageBonus={Signed(tb)}");
            if (allowRent && y.RentArmyPatronageBonusExact is decimal rb && rb != 0m) yp.Add($"RentPatronageBonus={Signed(rb)}");
            string yLabel = noCity ? "SurvivingNativeTreatyYields" : "ActiveTreatyYields";
            if (yp.Count > 0) parts.Add($"{yLabel}=[{string.Join(", ", yp)}]");
        }
    }

    public static string FormatMinorsOnlyPanel(EmpireCompleteHumanView view)
    {
        var dip = view.Diplomacy;
        var sb = new StringBuilder(2048);
        sb.AppendLine($"## Independent Peoples (`minor_action`) — Turn {view.Meta.Turn} (Known=`{dip.KnownMinorFactions.Count}`)");
        if (dip.KnownMinorFactions.Count == 0)
        {
            sb.AppendLine("- No Independent Peoples (Minor Factions) currently met.");
        }
        else
        {
            string? sharedGroups = AppendHoistedMinorPatronageHeader(sb, view);
            foreach (var mf in dip.KnownMinorFactions)
            {
                sb.AppendLine(FormatMinorPanelHeaderLine(mf));
                bool matchesSharedGroups = !string.IsNullOrEmpty(sharedGroups) && string.Equals(FormatPatronageGroupsInline(mf), sharedGroups, StringComparison.Ordinal);
                string patronageDetail = FormatMinorPatronagePanelDetail(mf, null, null, omitPool: true, omitPatronageGroups: matchesSharedGroups);
                if (!string.IsNullOrEmpty(patronageDetail)) sb.AppendLine(patronageDetail);
                foreach (var ask in mf.CampRequests)
                {
                    if (!MinorArmyRules.Bound(view, mf.MinorEmpireIndex, ask)) continue;
                    var receiver = MinorArmyRules.Visible(view, mf.MinorEmpireIndex, ask.ArmyGuid)!;
                    var options = MinorArmyRules.Choices(view, ask).Count == 0 ? $"Unavailable ({ask.FailureFlags})" :
                        $"Give one unbesieged camp. Player-side choices checked against your settlements. Select outpostId from [{string.Join(", ", MinorArmyRules.Choices(view, ask))}]. This transfers ownership.";
                    sb.AppendLine($"  - Camp request `minor_action(op='give_camp', minorId={mf.MinorEmpireIndex}, armyId={ask.ArmyGuid}, outpostId=...)` at ({receiver.Column},{receiver.Row}). {options}");
                }
                if (mf.RentableArmies.Count > 0)
                {
                    sb.AppendLine("  - Mercenary offers (`minor_action(op='rent_army')`; `MercenaryCharter` and a ready army required): " + string.Join("; ", mf.RentableArmies.Select(ra =>
                        $"armyId=`{ra.ArmyGuid}`@({ra.Column},{ra.Row}) [Str={DiplomacyNumbers.Amount(ra.CombatStrengthExact, ra.CombatStrength)}, Units={(ra.UnitCount >= 0 ? ra.UnitCount.ToString(System.Globalization.CultureInfo.InvariantCulture) : "unknown")}, Cost={ra.RentCostExact?.ToString() ?? ra.RentCost?.ToString("R") ?? "unknown"} Money, {FormatRentableMercenaryArmyStatus(view, mf, ra)}]")));
                }
                string minorTradeLine = FormatMinorExternalTradeSummaryLine(view, mf);
                if (!string.IsNullOrEmpty(minorTradeLine))
                    sb.AppendLine(minorTradeLine);
            }
        }
        var hostileMinorBattleIds = (view.Military?.ActiveBattles ?? new List<BattleCompleteState>())
            .SelectMany(b => new[] { b.AttackerEmpireIndex, b.DefenderEmpireIndex })
            .Where(idx => idx != view.Meta.EmpireIndex && OfficialEnglishLocalization.IsIndependentMinorEmpireIndex(view, idx))
            .Distinct().ToList();
        if (hostileMinorBattleIds.Count > 0)
        {
            sb.AppendLine("### Independent Peoples Engaged in Active Combat (Not Major Empires)");
            foreach (int mId in hostileMinorBattleIds)
                sb.AppendLine($"- **{OfficialEnglishLocalization.FormatEmpireActorLabel(view, mId)}**: See the current battle report and the independent people panel for available actions.");
        }
        sb.AppendLine("- *Native Previews*: `view_panel(tab=\"diplomacy\", targetId=\"minor:<minorId>:relation\" | \"minor:<minorId>:tendency:<axis>\" | \"minor:<minorId>:treaty:<name>\")`.");
        return sb.ToString().TrimEnd();
    }

    /// <summary>Compact patronage tag appended to the [L2.9] minor line (prompt-size aware).</summary>
    public static string FormatMinorPatronageCompactTag(MinorFactionRelationDto mf) =>
        FormatMinorPatronageCompactTag(mf, highCapacity: false);

    public static string FormatMinorPatronageCompactTag(MinorFactionRelationDto mf, bool highCapacity)
    {
        if (IsCitylessRebelMinor(mf)) return string.Empty;
        if (IsNoCityLegacyBlockedMinor(mf))
            return ", Actionability=`NONE(NoCity)`" + (mf.EnactedTreaties is { Count: > 0 } ? $", ActiveTreaties=[{string.Join(", ", mf.EnactedTreaties)}]" : string.Empty);
        var parts = new List<string>();
        if (mf.MoneyInvestmentLevel > 0 || mf.InfluenceInvestmentLevel > 0 ||
            mf.MoneyInvestmentTurnBegin >= 0 || mf.InfluenceInvestmentTurnBegin >= 0)
            parts.Add($"Invest(M/I)=`L{mf.MoneyInvestmentLevel?.ToString() ?? "?"}/L{mf.InfluenceInvestmentLevel?.ToString() ?? "?"}`");
        if (mf.PatronageLevelApplied >= 0)
        {
            string next = NextPatronageLevel(mf);
            parts.Add($"Applied=`{mf.PatronageLevelApplied}`" + (next.Length > 0 ? $" ({next})" : ""));
        }
        string failing = FormatFailingEnactTreaties(mf, maxItems: 4, includeAll: highCapacity);
        if (!string.IsNullOrEmpty(failing)) parts.Add(failing);
        return parts.Count == 0 ? string.Empty : $", {string.Join(", ", parts)}";
    }

    private static string GroupThreshold(MinorPatronageGroupDto group) =>
        group.RequiredStock >= 0 && DiplomacyNumbers.Read(group.RequiredShareExact,group.RequiredShare) is decimal share &&
            share<=decimal.MaxValue/100m
            ? $"MyPatronageStock>={group.RequiredStock} & Share>={100m * share:G29}%"
            : string.Empty;

    private static string NextPatronageLevel(MinorFactionRelationDto mf)
    {
        int? level = mf.PatronageLevelForScore >= 0 ? mf.PatronageLevelForScore : mf.PatronageLevelApplied;
        var next = mf.PatronageGroups.FirstOrDefault(g => g.Level == level + 1);
        if (level < 0 || next == null) return string.Empty;
        string threshold = GroupThreshold(next);
        return threshold.Length == 0 ? string.Empty : $"NextLevel={next.Level} requires {threshold}";
    }

    /// <summary>
    /// Computes decisive live rent blockers for a minor mercenary army so latched stale bits from
    /// HUMANKIND's <c>ArmySynchronizer</c> (<c>AISnapshots</c> never resets <c>RentArmyFailure</c>)
    /// never contradict live permission, treasury, and visibility state.
    /// </summary>
    public static string FormatRentableMercenaryArmyStatus(EmpireCompleteHumanView view, MinorFactionRelationDto mf, RentableMercenaryArmyDto ra)
    {
        string offer=AppendRentableMercenaryDetails(FormatRentableMercenaryBaseStatus(view, mf, ra), ra);
        string details=CharterDefense(view,mf,ra);
        return details.Length==0 ? offer : offer+", "+details;
    }

    // A treaty can grant a permission while the displayed unit still has a separate restriction.
    // Bind the explanation to the current viewer and quote. No forecast of a future roster.
    internal static string CharterDefense(EmpireCompleteHumanView v, MinorFactionRelationDto m, RentableMercenaryArmyDto row)
    {
        if (v?.Meta is not { IsAlive:true, SandboxFrame:>0, Turn:>0, SeatObservationSequence:>0, WorldSeed:null } scope ||
            scope.CapturedAtUtc==default || string.IsNullOrWhiteSpace(scope.GameId) || string.IsNullOrWhiteSpace(scope.LoadId) ||
            v.UnavailableSections is not {Count:0} || v.Diplomacy?.KnownMinorFactions==null ||
            v.Military?.VisibleForeignArmies==null || v.Military.OwnArmies==null ||
            m is not {EnactedTreatiesKnown:true, LiveTreatyQuotes:true, RentableArmies:{Count:>0}, EnactedTreaties:not null} ||
            row is not {LiveRentQuote:true, CanRentNow:false, IsDefenderArmy:true, ArmyGuid:>0} ||
            !v.Diplomacy.KnownMinorFactions.Contains(m) || !m.RentableArmies.Contains(row) ||
            m.RentableArmies.Count(a=>a?.ArmyGuid==row.ArmyGuid)!=1 ||
            MinorArmyRules.Visible(v,m.MinorEmpireIndex,row.ArmyGuid) is not {} army ||
            army.Column!=row.Column || army.Row!=row.Row ||
            FieldIdentity.Visible(v,army.TileIndex)?.VisibleArmyGuid!=row.ArmyGuid ||
            string.IsNullOrWhiteSpace(m.CurrentPermission) ||
            string.IsNullOrWhiteSpace(row.RentFailureFlags)) return "";
        var flags=row.RentFailureFlags.Split(',', '|').Select(x=>x.Trim()).ToArray();
        if (flags.Count(x=>x=="IsDefenderArmy")!=1) return "";
        bool active=m.EnactedTreaties.Contains("MercenaryCharter");
        bool permit=m.CurrentPermission.Split(',','|').Any(x=>x.Trim()=="RentArmy");
        if (permit!=active) return "";
        if (active)
            return "RentArmy granted. This defender is still blocked in the current quote.";
        if (m.EnactTreatyFailures?.Count(x=>x=="MercenaryCharter=None")!=1 ||
            m.EnactTreatyFailures.Count(x=>x?.StartsWith("MercenaryCharter=",StringComparison.Ordinal)==true)!=1 ||
            !flags.Contains("ActionLocked")) return "";
        return "RentArmy absent. MercenaryCharter alone does not clear the separate defender restriction in this quote.";
    }

    private static string AppendRentableMercenaryDetails(string status, RentableMercenaryArmyDto ra)
    {
        var extra = new List<string>(3);
        if (ra.RentDurationTurns is int dur && dur >= 0)
            extra.Add($"Duration={dur}t");
        if (ra.IsDefenderArmy == true)
            extra.Add("Defender=True");
        if (ra.Units is { Count: > 0 })
        {
            var units = ra.Units.Where(u => u != null && (!string.IsNullOrWhiteSpace(u.DefinitionName) || !string.IsNullOrWhiteSpace(u.LocalizedName)))
                .Select(u =>
                {
                    string lbl = OfficialEnglishLocalization.FormatDefinitionLabel(u.LocalizedName, u.DefinitionName);
                    string? hpText = u.HealthPercent is float hp && float.IsFinite(hp) ? $"{hp:0}%HP" : null;
                    string? strText = u.CombatStrengthExact is decimal str && str > 0m ? $"Str={str.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)}" : null;
                    return hpText != null && strText != null ? $"{lbl}({hpText}, {strText})"
                        : hpText != null ? $"{lbl}({hpText})"
                        : strText != null ? $"{lbl}({strText})" : lbl;
                }).ToList();
            if (units.Count > 0) extra.Add($"Roster=[{string.Join(", ", units)}]");
        }
        return extra.Count == 0 ? status : $"{status}, {string.Join(", ", extra)}";
    }

    private static string FormatRentableMercenaryBaseStatus(EmpireCompleteHumanView view, MinorFactionRelationDto mf, RentableMercenaryArmyDto ra)
    {
        if (ra.CanRentNow==null) return "Current rental eligibility unknown";
        if (ra.LiveRentQuote.HasValue)
        {
            if (MinorArmyRules.HireOffer(view,mf.MinorEmpireIndex,ra.ArmyGuid)!=null)return "READY (CanRent=True)";
            return $"Unavailable (flags={ra.RentFailureFlags}, live quote={ra.LiveRentQuote})";
        }
        if (ra.CanRentNow==true) return "READY (CanRent=True)";
        var blockers = new List<string>();
        string perm = mf.CurrentPermission ?? string.Empty;
        string flags = ra.RentFailureFlags ?? string.Empty;
        bool hasRentPerm = perm.Contains("RentArmy", StringComparison.OrdinalIgnoreCase) ||
                           perm.Contains("AllowHire", StringComparison.OrdinalIgnoreCase) ||
                           perm.Contains("Mercenary", StringComparison.OrdinalIgnoreCase);
        if (!hasRentPerm)
            blockers.Add("Requires `MercenaryCharter` treaty");
        if (DiplomacyNumbers.Read(ra.RentCostExact,ra.RentCost) is decimal cost && cost>0 &&
            BalanceReading.Money(view.Economy) is decimal balance && balance<cost)
            blockers.Add($"NotEnoughMoney (need {cost:G29}, treasury {balance:G29})");
        var visArmy = view.Military?.VisibleForeignArmies?.FirstOrDefault(a => a.ArmyGuid == ra.ArmyGuid);
        if (visArmy == null)
            blockers.Add("TargetNotVisible (requires live sight of army)");
        else if (visArmy.IsLocked == true || visArmy.ViewerBattleSlot >= 0)
            blockers.Add("ArmyLocked (currently in battle/locked)");
        if (flags.Contains("IsDefenderArmy", StringComparison.OrdinalIgnoreCase))
            blockers.Add("IsDefenderArmy (minor garrison defender cannot be rented)");
        if (flags.Contains("IsRented", StringComparison.OrdinalIgnoreCase))
            blockers.Add("IsRented (army is already rented as a mercenary)");
        if (flags.Contains("SameEmpire", StringComparison.OrdinalIgnoreCase))
            blockers.Add("SameEmpire (army belongs to or is already lent by your empire)");
        if (flags.Contains("TargetOwnerNotMinorEmpire", StringComparison.OrdinalIgnoreCase))
            blockers.Add("TargetOwnerNotMinorEmpire (owner is not an independent minor empire)");
        if (flags.Contains("TrespassingStatus", StringComparison.OrdinalIgnoreCase))
            blockers.Add("TrespassingStatus (army is currently trespassing)");
        if (flags.Contains("MinorEmpireInDecline", StringComparison.OrdinalIgnoreCase))
            blockers.Add("MinorEmpireInDecline");
        if (flags.Contains("MinorCrisisFromSourceEmpire", StringComparison.OrdinalIgnoreCase))
            blockers.Add("MinorCrisisFromSourceEmpire");
        if (blockers.Count > 0)
            return $"LOCKED (CanRent=False, DecisiveBlockers={string.Join("; ", blockers)})";
        return "READY_LIVE_CHECK (RentArmy active, Money sufficient, army LiveVisible & unlocked — call `minor_action(op='rent_army')` directly)";
    }
    private static string ActiveInvestmentQuotes(MinorFactionRelationDto mf)
    {
        if (mf.HasActiveViewerPatronage!=true || mf.MyPatronageNetExact is not decimal net ||
            !BalanceReading.Consistent(mf.MyPatronageNet,net) ||
            mf.InvestmentTiers==null || mf.InvestmentTiers.Any(t=>t==null))return "";
        string Quote(string currency,int? active)
        {
            string level=active switch{1=>"Low",2=>"Medium",3=>"High",_=>""};
            if (level=="" || mf.InvestmentTiers.Where(t=>t.Currency==currency && t.Tier==level)
                .Take(2).ToArray() is not [var row] || row.CostExact is not decimal cost || cost<0 ||
                row.PatronageGainExact is not decimal gain || !BalanceReading.Consistent(row.Cost,cost) ||
                !BalanceReading.Consistent(row.PatronageGain,gain))return "";
            return FormattableString.Invariant($"{currency} L{active} ({level}) {DiplomacyNumbers.Signed(gain)}/t");
        }
        string money=Quote("Money",mf.MoneyInvestmentLevel),influence=Quote("Influence",mf.InfluenceInvestmentLevel);
        if (money=="" || influence=="")return "";
        return $"Active tier quotes [{money}, {influence}]. Current patronage net {DiplomacyNumbers.Signed(net)}/t. "+
            "The net has no source breakdown here. Tier quotes alone cannot predict the net after a change.";
    }

    private static string FormatPatronageLevelLabel(int? level)
    {
        if (level is null or <0) return "unknown";
        if (level == 0) return "None";
        return level.Value.ToString();
    }

    private static string FormatPatronageCostList(MinorFactionRelationDto mf)
    {
        // Modern tier rows already include both cost and gain. Sparse legacy arrays cannot
        // distinguish an absent tier from a zero quote.
        if (mf.InvestmentTiers?.Count > 0) return string.Empty;
        bool hasMoney = mf.LowMoneyPatronageCost >= 0f || mf.MediumMoneyPatronageCost >= 0f || mf.HighMoneyPatronageCost >= 0f;
        bool hasInfluence = mf.LowInfluencePatronageCost >= 0f || mf.MediumInfluencePatronageCost >= 0f || mf.HighInfluencePatronageCost >= 0f;
        if (!hasMoney && !hasInfluence) return string.Empty;
        var parts = new List<string>();
        static string Legacy(float? n) => DiplomacyNumbers.Amount(null,n);
        if (hasMoney)
            parts.Add($"Money(L/M/H)=`{Legacy(mf.LowMoneyPatronageCost)}/{Legacy(mf.MediumMoneyPatronageCost)}/{Legacy(mf.HighMoneyPatronageCost)}`");
        if (hasInfluence)
            parts.Add($"Influence(L/M/H)=`{Legacy(mf.LowInfluencePatronageCost)}/{Legacy(mf.MediumInfluencePatronageCost)}/{Legacy(mf.HighInfluencePatronageCost)}`");
        return $"PatronageTierCosts=[{string.Join(", ", parts)}]";
    }

    /// <summary>
    /// Patrol #104 (FB#53/#57/#58): Pairs ALL <c>EnactTreatyFailures[i]</c> with <c>EnactTreatyCosts[i]</c>
    /// (verified via <c>FillEnactMinorEmpireTreatyFailures</c>: all 9 Minor Faction treaties cost
    /// <b>Influence</b>, never Money; no 6-item cap so L3 <c>Puppet</c> &amp; <c>Assimilate</c> are always visible).
    /// </summary>
    private static string FormatEnactTreatyStatusList(MinorFactionRelationDto mf)
    {
        if (mf.EnactTreatyFailures == null || mf.EnactTreatyFailures.Count == 0) return string.Empty;
        string? uniformBlocked = TryFormatUniformBlockedMinorTreaties(mf);
        if (!string.IsNullOrEmpty(uniformBlocked)) return uniformBlocked;
        var items = new List<string>(mf.EnactTreatyFailures.Count);
        for (int i = 0; i < mf.EnactTreatyFailures.Count; i++)
        {
            string raw = mf.EnactTreatyFailures[i] ?? string.Empty;
            int eq = raw.IndexOf('=');
            string name = eq > 0 ? raw[..eq] : raw;
            string flags = eq >= 0 ? raw[(eq + 1)..] : string.Empty;
            var cost = mf.TreatyInfluenceCostExact(i);
            string costPart = cost.HasValue ? $"cost=`{cost:G29}` Inf" : "cost=unknown";
            if (mf.EnactTreatyBaseCostsWithoutProximity != null &&
                mf.EnactTreatyBaseCostsWithoutProximity.TryGetValue(name, out decimal baseNoProx) &&
                (!cost.HasValue || baseNoProx != cost.Value))
            {
                costPart += $" (baseNoProx=`{baseNoProx.ToString("G29", System.Globalization.CultureInfo.InvariantCulture)}`)";
            }
            string flagPart = flags.Equals("None", StringComparison.OrdinalIgnoreCase)
                ? string.Empty : $", flags=`{(flags.Length == 0 ? "Unknown" : flags)}`";
            string replaced=mf.ReplacedBy(name);
            string effect=mf.EnactedTreatiesKnown && mf.EnactedTreaties.Contains(name) ? ", ACTIVE" :
                replaced.Length>0 ? $", replaces {replaced}" : "";
            if (mf.LiveTreatyQuotes==false && (flags.Length==0 || flags=="Unknown"))effect+=", recheck quote";
            items.Add($"{name}({costPart}{flagPart}{effect})");
        }
        return items.Count == 0 ? string.Empty : $"EnactTreaties=[{string.Join("; ", items)}]";
    }

    private static string FormatFailingEnactTreaties(MinorFactionRelationDto mf, int maxItems, bool includeAll = false)
    {
        if (mf.EnactTreatyFailures == null || mf.EnactTreatyFailures.Count == 0) return string.Empty;
        var failing = new List<string>();
        int totalFailing = 0;
        for (int i = 0; i < mf.EnactTreatyFailures.Count; i++)
        {
            string raw = mf.EnactTreatyFailures[i] ?? string.Empty;
            int eq = raw.IndexOf('=');
            if (eq <= 0) continue;
            string flags = raw[(eq + 1)..];
            if (flags.Length == 0 || flags.Equals("None", StringComparison.OrdinalIgnoreCase) ||
                flags.Equals("Unknown", StringComparison.OrdinalIgnoreCase)) continue;
            totalFailing++;
            if (includeAll || failing.Count < maxItems)
                failing.Add($"{raw[..eq]}=`{flags}`");
        }
        if (failing.Count == 0) return string.Empty;
        int omitted = totalFailing - failing.Count;
        string more = omitted > 0 ? $"; (+{omitted} more)" : string.Empty;
        return $"TreatyBlocked=[{string.Join("; ", failing)}{more}]";
    }

    /// <summary>Patrol #105 (FB#60) + Patrol #107 (FB#66/#67) + Patrol #116 (FB#112/#114): Human-readable gain summary for a Grievance or Demand DTO (FoW-safe explored territory title &amp; diplomatic-action enrichment).</summary>
    public static string GrievanceTiming(GrievanceDto row) =>
        row.MaxDuration is int duration && duration >= 0
            ? $"Observed={(row.TurnCreated >= 0 ? $"T{row.TurnCreated}" : "unknown")}, MaxDuration={(duration == int.MaxValue ? "permanent" : duration.ToString(System.Globalization.CultureInfo.InvariantCulture))}"
            : row.RemainingTurns is int legacy && legacy >= 0
                ? (legacy == int.MaxValue ? "TurnsLeft=`permanent`" : $"TurnsLeft=`{legacy}`")
                : "Expiration unknown";

    public static string FormatGrievanceOrDemandGainSummary(string? gainType, string? gainParamName, int targetTerritoryIndex, float? moneyValue, EmpireCompleteHumanView? view = null, string? grievanceType = null, decimal? moneyValueExact = null)
    {
        var parts = new List<string>(3);
        string gt = gainType?.Trim() ?? string.Empty;
        if (!string.IsNullOrEmpty(gt) && !gt.Equals("None", StringComparison.OrdinalIgnoreCase))
            parts.Add($"Gain=`{gt}`");
        if (targetTerritoryIndex >= 0 && (view==null || !ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,17) ||
            SocietyVisibility.Explored(view,targetTerritoryIndex)))
        {
            string? terrName = view?.Map?.ExploredTerritories?
                .FirstOrDefault(t => t.TerritoryIndex == targetTerritoryIndex)?.Name;
            string engTerr = !string.IsNullOrWhiteSpace(terrName)
                ? $" \"{MapIdentity.Name(terrName)}\""
                : string.Empty;
            parts.Add($"Terr=#{targetTerritoryIndex}{engTerr}");
        }
        if (gt=="Territory" && view!=null && ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,17) &&
            !SocietyVisibility.Explored(view,targetTerritoryIndex))
        {
            parts.Add("Territory unverified");
            gainParamName=null;
        }
        if (!string.IsNullOrWhiteSpace(gainParamName))
        {
            string forcedDesc = FormatDiplomaticActionDemandDescription(gainParamName);
            if (!string.IsNullOrEmpty(forcedDesc))
            {
                parts.Add($"Terms=`{gainParamName}` ({forcedDesc})");
            }
            else
            {
                string title = OfficialEnglishLocalization.ResolveOfficialTitle(gainParamName, null) ?? gainParamName;
                parts.Add($"Param=`{title}` (`{gainParamName}`)");
            }
        }
        else if (string.Equals(gt, "DiplomaticAction", StringComparison.OrdinalIgnoreCase))
        {
            string gType = grievanceType?.Trim() ?? string.Empty;
            if (gType.Equals("RefusedMyTreaty", StringComparison.OrdinalIgnoreCase))
                parts.Add("Terms=`Refused State Treaty` (accepting forces signing the refused State Treaty — Alliance, EndWar, or EndCrisis; Bridge v0.6.3 omits `DemandGain.GainParam`, so verify which treaty was recently proposed before accepting)");
            else if (gType.Equals("RefusedMyAgreement", StringComparison.OrdinalIgnoreCase))
                parts.Add("Terms=`Refused Bilateral Agreement` (accepting forces upgrading the refused Bilateral Agreement track — Economical, Cultural, Information, or Military; Bridge v0.6.3 omits `DemandGain.GainParam`, so verify which agreement track was recently proposed before accepting)");
            else if (gType.Equals("NotJoiningWar", StringComparison.OrdinalIgnoreCase))
                parts.Add("Terms=`DeclareForcedWar` (accepting forces declaring war to join the ally's conflict)");
        }
        if (gt=="Money" || (string.IsNullOrEmpty(gt) && moneyValue>0))
            parts.Add($"Money=`{DemandBundle.Unit(moneyValue,moneyValueExact)?.ToString("G29",System.Globalization.CultureInfo.InvariantCulture) ?? "unknown"}`");
        return parts.Count > 0 ? string.Join(", ", parts) : "Terms=Unspecified";
    }

    private static string FormatDiplomaticActionDemandDescription(string rawParam)
    {
        return rawParam.Trim() switch
        {
            "ForceSignAlliance" or "ProposeAllianceTreaty" => "forces signing an Alliance Treaty [Peace -> Alliance; mutual defense & military access; does NOT auto-join ongoing wars]",
            "ForceSignEndWar" or "ProposeEndWarTreaty" => "forces signing an End-War White Peace Treaty [War -> Peace]",
            "ForceSignEndCrisis" or "ProposeEndCrisisTreaty" => "forces signing an End-Crisis Treaty",
            "ForceSignEconomicalAgreement" or "ProposeEconomicalAgreement" => "forces upgrading the Economical Agreement track [0 ongoing upkeep]",
            "ForceSignCulturalAgreement" or "ProposeCulturalAgreement" => "forces upgrading the Cultural Agreement track [0 ongoing upkeep]",
            "ForceSignInformationAgreement" or "ProposeInformationAgreement" => "forces upgrading the Information Agreement track [0 ongoing upkeep]",
            "ForceSignMilitaryAgreement" or "ProposeMilitaryAgreement" => "forces upgrading the Military Agreement track [0 ongoing upkeep]",
            "DeclareForcedWar" => "forces declaring war on the ally's enemy",
            _ => string.Empty
        };
    }

    /// <summary>Patrol #107 (FB#65): Concise deterministic rule explanation when <c>OnGoingCrisis</c> locks external trade changes.</summary>
    public static string FormatTradeCrisisRuleLine(int otherEmpireIndex, TradePartnerStateDto? et)
    {
        if (et == null) return string.Empty;
        // The link check can stop at a crisis before the engine checks road status.
        static bool Crisis(string? flags) => flags?.Split(',', '|').Any(f =>
            f.Trim().Equals("OnGoingCrisis", StringComparison.OrdinalIgnoreCase)) == true;
        bool link = Crisis(et.TradeFailureFlags);
        if (!link && et.Offers?.Any(o => o != null &&
            (Crisis(o.IncreaseTradeFailures) || Crisis(o.DecreaseTradeFailures))) != true) return string.Empty;
        string scope = link ? "The link reports a crisis lock" : "An offer reports a crisis lock";
        return $"  - *Trade Crisis Lock (`OnGoingCrisis`)* • E{otherEmpireIndex}. {scope}. Check BuyFlags and CancelFlags per offer. Read delivery and link upkeep separately. Check CrisisStatus and bilateral demands (clears when the native crisis returns to None, not on a fixed timer).";
    }

    /// <summary>
    /// Patrol #114 (FB#104): Exact IL-verified Money semantics of <c>DiplomaticPropositionInfo.Bribe</c>
    /// (<c>DiplomaticRelationHelper.ProposeTreaty/ProposeAgreement</c> pre-populates <c>Bribe = GetCounter*Cost</c>
    /// while <c>Status == Proposed</c>; <c>ExecuteAction</c> @ <c>IL_09F3</c>/<c>IL_0D3B</c> transfers
    /// <c>signer.Pay(Bribe)</c> -> <c>other.GainMoney(Bribe)</c> IMMEDIATELY and ONLY when <c>Status == Countered</c>!).
    /// Never mislabel a <c>Status=Proposed</c> offer as paying Money on Sign!
    /// </summary>
    public static string FormatPropositionMoneyClause(
        string? propositionStatus,
        float? bribe,
        bool viewerIsSigner,
        bool canCounter = true,
        decimal? exact=null)
    {
        if (DiplomacyNumbers.Read(exact,bribe) is not decimal amount)
            return propositionStatus=="Proposed"?"0 Money on signing. Counter price unknown.":"Money transfer unknown";
        bool isCountered = string.Equals(propositionStatus, "Countered", StringComparison.OrdinalIgnoreCase);
        if (isCountered)
        {
            if (amount > 0)
            {
                return viewerIsSigner
                    ? $"ActiveCounterFee=`{amount:G29}` Money (YOU pay `{amount:G29}` Money immediately upon signing)"
                    : $"ActiveCounterFee=`{amount:G29}` Money (rival pays YOU `{amount:G29}` Money immediately if they sign)";
            }
            return "0 Money transfer";
        }

        if (canCounter && amount > 0)
        {
            return viewerIsSigner
                ? $"0 Money transfer on Sign (optional Counter fee=`{amount:G29}` Money ONLY if you Counter — rival would then pay `{amount:G29}` Money upon signing)"
                : $"0 Money transfer on Sign (if rival Counters, you would pay `{amount:G29}` Money to sign)";
        }
        return "0 Money/Influence transfer";
    }

    /// <summary>
    /// Patrol #110 (FB#76) + Patrol #114 (FB#104): Exact IL-verified clauses/terms for HUMANKIND <c>TreatyType</c>
    /// propositions (<c>TreatyInfo</c> + <c>DiplomaticRelationHelper.SignTreaty</c> + <c>DiplomaticState_War.OnEnd</c>):
    /// <c>EndWar</c> is strictly a White Peace (0 territories ceded, 0 vassalization, 0 reparations;
    /// cancels battles/sieges, liberates occupied cities back to original owners, resets War Support to 0).
    /// Territorial/money/vassalization concessions exist ONLY in <c>SurrenderProposition</c> (<c>surrender_terms</c>).
    /// </summary>
    public static string FormatTreatyTermsSummary(
        string? treatyType,
        float? bribe,
        string? propositionStatus = null,
        bool viewerIsSigner = true,
        decimal? exact=null)
    {
        bool isEndWar = string.Equals(treatyType, "EndWar", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(treatyType, "End-War Peace Treaty", StringComparison.OrdinalIgnoreCase);
        string effectiveStatus = !string.IsNullOrWhiteSpace(propositionStatus)
            ? propositionStatus!
            : (bribe > 0f && !isEndWar ? "Countered" : "Proposed");
        // Proposed has no immediate counter transfer. A missing offer price says nothing about action costs.
        string bribeClause = isEndWar && propositionStatus == "Proposed" && bribe == null && exact == null
            ? "No bribe quoted. Check action costs."
            : FormatPropositionMoneyClause(effectiveStatus, bribe, viewerIsSigner, canCounter: !isEndWar,exact:exact);
        if (isEndWar)
        {
            return $"Terms=`WHITE PEACE ONLY` (0 territories ceded, 0 vassalization, {bribeClause}; signing ends War -> Peace, cancels active battles/sieges between you, liberates occupied cities back to their original owners, and resets both War Supports to 0 — territorial/reparation/vassal concessions exist ONLY in `surrender_terms`, NEVER in `EndWar` regardless of free-text telegram claims)";
        }
        if (string.Equals(treatyType, "Alliance", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(treatyType, "Alliance Treaty", StringComparison.OrdinalIgnoreCase))
        {
            return $"Terms=`Mutual Defense & Military Access Alliance` ({bribeClause}; transitions Peace -> Alliance; does NOT auto-join ongoing or future wars — instead spawns `NotJoiningWar` / `AlliedWithMyEnemy` Grievances if either partner is at war with a 3rd empire)";
        }
        if (string.Equals(treatyType, "EndCrisis", StringComparison.OrdinalIgnoreCase))
        {
            return $"Terms=`Ends Diplomatic Crisis` ({bribeClause})";
        }
        return $"Terms=`{treatyType ?? "Treaty"}` ({bribeClause})";
    }

    private static readonly string[] TreatyReplies = { "SignTreaty", "IgnoreTreaty", "CounterTreaty", "InsultTreaty" };
    private static readonly string[] AgreementReplies = { "SignAgreement", "IgnoreAgreement", "CounterAgreement", "InsultAgreement" };

    public static bool IsProposalReply(string action) =>
        TreatyReplies.Contains(action, StringComparer.OrdinalIgnoreCase) ||
        AgreementReplies.Contains(action, StringComparer.OrdinalIgnoreCase);

    // A counteroffer can reverse who signs. The signer and the viewer's live action rows
    // take priority over the initiator and the generic proposal description.
    public static bool CanAnswerProposal(int me, MajorDiplomaticRelationDto rel, string action)
    {
        bool treaty = TreatyReplies.Contains(action, StringComparer.OrdinalIgnoreCase);
        if (!treaty && !AgreementReplies.Contains(action, StringComparer.OrdinalIgnoreCase)) return false;
        var row = rel.AvailableActions?.FirstOrDefault(a => string.Equals(a?.Action, action, StringComparison.OrdinalIgnoreCase));
        if (row is not { IsAvailable: true, CanAfford: true } ||
            (!string.IsNullOrWhiteSpace(row.FailureFlags) && !string.Equals(row.FailureFlags, "None", StringComparison.OrdinalIgnoreCase)))
            return false;
        bool Matches(int initiator, int signer, string status) =>
            signer == me && DiplomaticViewerRules.IsBilateralProposal(me, rel.OtherEmpireIndex, initiator, signer) &&
            IsActivePendingAgreementStatus(status) && !(status.Equals("Countered", StringComparison.OrdinalIgnoreCase) &&
                action.StartsWith("Counter", StringComparison.OrdinalIgnoreCase));
        if (treaty)
            return rel.PendingTreatyPropositions is not { Count: > 0 } || rel.PendingTreatyPropositions.Any(t =>
                Matches(t.InitiatorEmpireIndex, t.SignerEmpireIndex, t.PropositionStatus));
        var p = rel.PendingAgreementProposition;
        return p == null || Matches(p.InitiatorEmpireIndex, p.SignerEmpireIndex, p.Status);
    }

    public static string ProposalReplyHint(int me, MajorDiplomaticRelationDto rel, bool treaty) =>
        FormatProposalReplies(rel, (treaty ? TreatyReplies : AgreementReplies).Where(a => CanAnswerProposal(me, rel, a)));

    public static string TreatyReplyHint(EmpireCompleteHumanView view, MajorDiplomaticRelationDto rel, bool panel = false) =>
        ReviewedReplyHint(view, rel, true, panel);

    public static string AgreementReplyHint(EmpireCompleteHumanView view, MajorDiplomaticRelationDto rel, bool panel = false) =>
        ReviewedReplyHint(view, rel, false, panel);

    private static string ReviewedReplyHint(EmpireCompleteHumanView view, MajorDiplomaticRelationDto rel, bool treaty, bool panel)
    {
        const string both = "[Actionable: accept/refuse] ";
        const string mandatory = "(Same-Turn Mandatory) ";
        if (!ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 20))
            return (panel ? both + mandatory : "") + ProposalReplyHint(view.Meta.EmpireIndex, rel, treaty);

        // Mirror the visible action list. The reply review binds one offer, including a price for a counter-signature.
        bool Available(string action) =>
            rel.AvailableActions?.FirstOrDefault(a => a?.Action == action) is { } row &&
            ActionAvailabilityEvaluator.IsHumanActionableDiplomaticOption(view, rel, row);
        var choices = (treaty ? TreatyReplies : AgreementReplies).Where(Available).ToArray();
        string badge = choices.Contains(treaty ? "SignTreaty" : "SignAgreement") &&
            choices.Contains(treaty ? "IgnoreTreaty" : "IgnoreAgreement") ? both : "";
        return (panel ? badge + mandatory : "") + FormatProposalReplies(rel, choices);
    }

    private static string FormatProposalReplies(MajorDiplomaticRelationDto rel, IEnumerable<string> choices)
    {
        var options = choices.Select(a => $"\"{a}\"").ToList();
        return options.Count > 0
            ? $"Call `diplomacy(empireId={rel.OtherEmpireIndex}, action={string.Join(" | ", options)})`"
            : $"No reply confirmed available. Refresh `view_panel(tab=\"diplomacy\", targetId=\"{rel.OtherEmpireIndex}\")`.";
    }

    /// <summary>
    /// Patrol #112 (FB#89/#91/#92) + Patrol #118 (FB#122/#123): Bridge v0.6.3 <c>SiegeStateFacts.cs:79</c> loops
    /// <c>sieges.Length</c> instead of <c>siegeFrame.Length</c>, emitting stale unzeroed <c>SiegeInfo</c> pool
    /// slots after a siege ends (via White Peace, Assault resolution, Abandon, or besieger destruction).
    /// Those zombie slots occur in BOTH <c>SiegeState=="Assault"</c> AND <c>SiegeState=="WaitTurn"</c> (the
    /// latter preserving stale <c>CanLaunchAssault=true, CanLaunchSortie=true</c>!), while
    /// <c>FindBattleIndexForGuid</c> returns <c>BattleIndex == -1</c>, no unfinished <c>ActiveBattle</c> exists,
    /// participants are at Peace, or all listed <c>BesiegingArmyGuids</c> are gone.
    /// </summary>
    public static bool IsBridgeV063ZombieSiege(SiegeSummaryDto? s, EmpireCompleteHumanView? view)
    {
        if (s == null) return true;
        bool hasUnfinishedBattle = s.BattleGuid != 0UL &&
            view?.Military?.ActiveBattles?.Any(b => b.BattleGuid == s.BattleGuid && !b.IsFinished) == true;
        if (hasUnfinishedBattle) return false;

        // v0.6.7 (C-H1): the legacy v0.6.3 pool-tail signature must be judged with BridgeVersion / SiegeDataSource /
        // real participation, otherwise a v0.6.5+ genuine passive siege is deleted:
        //  - v0.6.5+ rows carry SiegeDataSource; "L1"/"Merged" rows are backed by a live L1
        //    Simulation.World.SiegeInfo row, so BattleIndex<0 alone proves nothing (the AI battle snapshot may
        //    not list a passive siege yet). Such rows are REAL and are never pruned by the legacy signature.
        //  - Only a pre-v0.6.5 Bridge (or an empty/UI-only legacy row) can emit the stale unzeroed pool-tail
        //    slot this pruner targets.
        //  - Only an actual participant row may be judged here; a visible THIRD-PARTY row has BattleGuid == 0
        //    and must never be commandable nor silently reclassified through another empire's army list.
        bool l1Backed = string.Equals(s.SiegeDataSource, "L1", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(s.SiegeDataSource, "Merged", StringComparison.OrdinalIgnoreCase);
        int? viewerIndex = view?.Meta != null && view.Meta.EmpireIndex >= 0 ? (int?)view.Meta.EmpireIndex : null;
        bool viewerParticipant = viewerIndex is int vIdx &&
            (s.BesiegerEmpireIndex == vIdx || s.DefenderEmpireIndex == vIdx ||
             string.Equals(s.ViewerRole, BattleActionPolicy.ViewerRoleBesieger, StringComparison.OrdinalIgnoreCase) ||
             string.Equals(s.ViewerRole, BattleActionPolicy.ViewerRoleDefender, StringComparison.OrdinalIgnoreCase));
        bool legacyBridgeData = !ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 5);
        if (!l1Backed && viewerParticipant && legacyBridgeData && s.BattleGuid != 0UL && s.ViewerBattleSlot is < 0)
            return true;

        if (view != null)
        {
            int viewer = view.Meta.EmpireIndex;
            int otherParty = s.BesiegerEmpireIndex == viewer ? s.DefenderEmpireIndex
                           : (s.DefenderEmpireIndex == viewer ? s.BesiegerEmpireIndex : -1);

            // Signature 2 (post-peace zombie — ANY SiegeState, regardless of stale CanLaunchAssault/CanLaunchSortie):
            // Per HUMANKIND DiplomaticState_War.OnEnd, Peace/Alliance immediately dissolves all sieges between the
            // two Major Empires; a siege row surviving with non-War MajorRelations and no unfinished battle is stale.
            if (otherParty >= 0 && view.Diplomacy?.MajorRelations != null)
            {
                var rel = view.Diplomacy.MajorRelations.FirstOrDefault(r => r.OtherEmpireIndex == otherParty);
                if (rel != null && rel.IsAtWar==false && !string.Equals(rel.DiplomaticState, "War", StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            // Signature 3 (dead-besieger residue without an unfinished battle). v0.6.7 (C-H1): skipped for
            // L1-backed rows — a live L1 siege is engine-authoritative even when the DTO's army GUID list is
            // stale/incomplete or the own-army snapshot lags.
            bool isWaitTurn = string.Equals(s.SiegeState, "WaitTurn", StringComparison.OrdinalIgnoreCase);
            bool isClosedAssault = s.CanLaunchAssault == false && s.CanLaunchSortie == false &&
                                   string.Equals(s.SiegeState, "Assault", StringComparison.OrdinalIgnoreCase);
            if (!l1Backed && (isWaitTurn || isClosedAssault) &&
                s.BesiegerEmpireIndex == viewer &&
                s.BesiegingArmyGuids != null &&
                s.BesiegingArmyGuids.Count > 0)
            {
                bool anyBesiegerAlive = s.BesiegingArmyGuids.Any(id => view.Military.OwnArmies.Any(a => a.ArmyGuid == id));
                if (!anyBesiegerAlive)
                    return true;
            }
        }
        return false;
    }

    /// <summary>
    /// Patrol #112 (FB#89/#91/#92): Removes Bridge v0.6.3 zombie siege rows in-place from both
    /// <c>Military.ActiveSieges</c> and <c>Settlements[*].ActiveSiege</c> so every downstream prompt, panel,
    /// map lens, and pre-flight check operates on live sieges only.
    /// </summary>
    public static int PruneBridgeV063ZombieSieges(EmpireCompleteHumanView? view)
    {
        if (view == null) return 0;
        int removed = 0;
        if (view.Military?.ActiveSieges != null && view.Military.ActiveSieges.Count > 0)
        {
            removed += view.Military.ActiveSieges.RemoveAll(s => IsBridgeV063ZombieSiege(s, view));
        }
        if (view.Settlements != null)
        {
            foreach (var sett in view.Settlements)
            {
                if (sett?.ActiveSiege != null && IsBridgeV063ZombieSiege(sett.ActiveSiege, view))
                {
                    sett.ActiveSiege = null;
                    removed++;
                }
            }
        }
        return removed;
    }

    /// <summary>
    /// Patrol #112 (FB#90): Bridge v0.6.3 <c>SandboxAccess.TryGetArmyHealDiagnostics</c> casts
    /// <c>UnitCollection.Units</c> (<c>ReferenceCollection&lt;Unit&gt;</c>) via <c>as IList</c> (always null),
    /// emitting <c>CanHealNow=false, HealFailureReason="NoUnits", HealFailureFlags="NoUnits"</c> on every damaged
    /// army even inside own Cities with full Treasury &amp; Strategic resources.
    /// </summary>
    public static bool IsBridgeV063BrokenNoUnitsHealDiag(ArmyCompleteState? army)
    {
        if (army == null || army.Units == null || army.Units.Count == 0 || army.CanHealNow == true)
            return false;
        bool isDamaged = army.HealthRatio < 1f || army.Units.Any(u => u != null && u.HealthRatio < 1f);
        if (!isDamaged) return false;
        return string.Equals(army.HealFailureReason?.Trim(), "NoUnits", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(army.HealFailureFlags?.Trim(), "NoUnits", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Patrol #132 (FB#34): Bridge v0.6.4 <c>SandboxAccess.TryGetArmyHealDiagnostics</c> calls
    /// <c>AccessTools.Field(typeof(EditableProperty), "Value")</c> on <c>Unit.HealthRatio</c> — but <c>Value</c> is a
    /// Property (not a Field!) on <c>Amplitude.Framework.Simulation.EditableProperty</c>, so every unit stays at
    /// default <c>hp = 1f</c> and emits bogus <c>FullLifeUnitCantBeHealed (all units already at 100% HP)</c> even when
    /// live <c>Units[*].HealthRatio &lt; 0.999f</c> proves the army has damaged units!
    /// </summary>
    public static bool IsBridgeV064BrokenFullLifeHealDiag(ArmyCompleteState? army)
    {
        if (army == null || army.Units == null || army.Units.Count == 0 || army.CanHealNow == true)
            return false;
        bool isDamaged = army.HealthRatio < 1f || army.Units.Any(u => u != null && u.HealthRatio < 1f);
        if (!isDamaged) return false;
        bool reasonIsFullLife = !string.IsNullOrWhiteSpace(army.HealFailureReason) &&
            army.HealFailureReason.IndexOf("FullLifeUnitCantBeHealed", StringComparison.OrdinalIgnoreCase) >= 0;
        bool flagsIsFullLife = !string.IsNullOrWhiteSpace(army.HealFailureFlags) &&
            army.HealFailureFlags.IndexOf("FullLifeUnitCantBeHealed", StringComparison.OrdinalIgnoreCase) >= 0;
        return reasonIsFullLife || flagsIsFullLife;
    }

    public static bool IsBridgeBrokenHealDiag(ArmyCompleteState? army) =>
        IsBridgeV063BrokenNoUnitsHealDiag(army) || IsBridgeV064BrokenFullLifeHealDiag(army);

    public static string FormatArmyDamagedUnitsSummary(ArmyCompleteState? army, int maxUnits = 6) =>
        FormatArmyDamagedUnitsSummaryCore(army, maxUnits, includeAll: false);

    public static string FormatArmyDamagedUnitsSummary(ArmyCompleteState? army, bool highCapacity) =>
        FormatArmyDamagedUnitsSummaryCore(army, maxUnits: 6, includeAll: highCapacity);

    private static string FormatArmyDamagedUnitsSummaryCore(ArmyCompleteState? army, int maxUnits, bool includeAll)
    {
        if (army?.Units == null || army.Units.Count == 0) return string.Empty;
        var allDamaged = army.Units
            .Where(u => u != null && u.HealthRatio < 1f)
            .Select(u =>
            {
                string label = !string.IsNullOrWhiteSpace(u.LocalizedName) ? u.LocalizedName : u.DefinitionName;
                return string.IsNullOrWhiteSpace(label)
                    ? $"{u.UnitGuid}:{u.HealthRatio * 100f:F0}%"
                    : $"{u.UnitGuid}:{label}({u.HealthRatio * 100f:F0}%)";
            })
            .ToList();
        if (allDamaged.Count == 0) return string.Empty;
        if (includeAll || allDamaged.Count <= maxUnits)
            return string.Join(", ", allDamaged);
        if (maxUnits <= 0) return $"+{allDamaged.Count} more";
        return $"{string.Join(", ", allDamaged.Take(maxUnits))}, +{allDamaged.Count - maxUnits} more";
    }

    /// <summary>
    /// Patrol #112 (FB#90): True when <paramref name="army"/> stands inside the viewer's own territory
    /// (BeingSettled Outpost, Camp, or City) or an Allied Major Empire's territory with <c>HealUnit</c> access.
    /// </summary>
    public static bool IsArmyInOwnOrAlliedHealTerritory(ArmyCompleteState? army, EmpireCompleteHumanView? view)
    {
        if (army == null || view == null || army.TerritoryIndex < 0) return false;
        int selfIdx = view.Meta.EmpireIndex;
        if (view.Settlements != null && view.Settlements.Any(s =>
            s.MainTerritoryIndex == army.TerritoryIndex ||
            (s.AttachedTerritoryIndices != null && s.AttachedTerritoryIndices.Contains(army.TerritoryIndex))))
            return true;
        var standingTerr = view.Map?.ExploredTerritories?.FirstOrDefault(t => t.TerritoryIndex == army.TerritoryIndex);
        if (standingTerr == null) return false;
        if (standingTerr.OwnerEmpireIndex == selfIdx) return true;
        if (standingTerr.OwnerEmpireIndex >= 0 && view.Diplomacy?.MajorRelations != null)
        {
            var rel = view.Diplomacy.MajorRelations.FirstOrDefault(r => r.OtherEmpireIndex == standingTerr.OwnerEmpireIndex);
            if (rel != null &&
                (string.Equals(rel.DiplomaticState, "Alliance", StringComparison.OrdinalIgnoreCase) ||
                 (rel.ActiveAgreements?.Contains("HealUnit", StringComparison.OrdinalIgnoreCase) ?? false)))
                return true;
        }
        return false;
    }

    // SiegeState is the presentation label. An order is possible only on an
    // unambiguous battle in its actual Siege phase, with the viewer in that role.
    public static BattleActionDecision EvaluateLiveSiegeDecision(SiegeSummaryDto? siege, EmpireCompleteHumanView? view)
    {
        static BattleActionDecision Missing() => BattleActionPolicy.EvaluateSiege("", "", false, false);
        if (siege == null || view?.Military?.ActiveBattles == null || siege.BattleGuid == 0 ||
            IsBridgeV063ZombieSiege(siege, view) || !OwnSiegeRole(siege,view)) return Missing();
        int viewer = view.Meta.EmpireIndex;
        if (view.Military.ActiveSieges?.Count(s=>s?.BattleGuid==siege.BattleGuid)>1) return Missing();
        var battles = view.Military.ActiveBattles.Where(b=>b?.BattleGuid==siege.BattleGuid).Take(2).ToArray();
        if (battles.Length!=1 || battles[0].IsFinished || battles[0].BattleState != BattleActionPolicy.StateSiege)
            return Missing();
        var battle=battles[0];
        if (battle.ViewerTurn != null || ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 16))
            return ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20)
                ? BattleActionPolicy.ForActiveSiege(siege,battle,viewer)
                : BattleActionPolicy.ForArchivedSiege(siege,battle,viewer);

        // An archive can lack a seat projection. Keep reading historical Siege
        // flags only on a matching battle, never infer a phase from WaitTurn.
        if (battle.AttackerEmpireIndex != siege.BesiegerEmpireIndex || battle.DefenderEmpireIndex != siege.DefenderEmpireIndex)
            return Missing();
        var archived = BattleActionPolicy.EvaluateSiege(battle.BattleState, siege.ViewerRole,
            siege.CanLaunchAssault, siege.CanLaunchSortie, siege.WaitingForBesiegerFirstAction);
        archived.RecommendedAction=string.Empty;
        return archived;
    }
}
