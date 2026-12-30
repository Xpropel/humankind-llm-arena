using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    // Recipient action rows govern responses, including partial or refused demands.
    public static bool IsDemandAction(string? action) =>
        string.Equals(action, "AcceptDemands", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(action, "RefuseDemands", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(action, "StallForTime", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(action, "WithdrawDemands", StringComparison.OrdinalIgnoreCase);

    private static bool UnverifiedTerritory(EmpireCompleteHumanView? view,MajorDiplomaticRelationDto? rel) =>
        rel!=null && view!=null && ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,17) &&
        ViewerDemandRows(view,rel.OtherEmpireIndex).Any(d=>d.TargetEmpireIndex==view.Meta.EmpireIndex &&
            IsLiveDemandTerm(d) && d.TargetGainType=="Territory" && !SocietyVisibility.Explored(view,d.TargetTerritoryIndex));

    public static bool IsDemandActionReady(MajorDiplomaticRelationDto? rel, DiplomaticActionOptionDto? action,
        EmpireCompleteHumanView? view=null) =>
        rel != null && (rel.Conflict==null || rel.Conflict.DemandSourcesRead==true) &&
        !IsRelationAtWar(rel) && action is { IsAvailable: true, CanAfford: true } &&
        IsDemandAction(action.Action) && (action.Action!="AcceptDemands" || !UnverifiedTerritory(view,rel)) &&
        !IsDemandBundleUnavailable(view, rel.OtherEmpireIndex, action.Action) &&
        (string.IsNullOrWhiteSpace(action.FailureFlags) ||
        string.Equals(action.FailureFlags, "None", StringComparison.OrdinalIgnoreCase));

    internal static bool IsDemandBundleUnavailable(EmpireCompleteHumanView? view, int other, string? action) =>
        view?.Meta != null && LiveSocietyReadout.Current(view) && DemandBundle.IsResponse(action) &&
        view.Diplomacy?.Demands?.Any(d => d != null && (action == "WithdrawDemands"
            ? d.InitiatorEmpireIndex == view.Meta.EmpireIndex && d.TargetEmpireIndex == other
            : d.InitiatorEmpireIndex == other && d.TargetEmpireIndex == view.Meta.EmpireIndex)) == true &&
        DemandBundle.Review(view.Meta, view.Diplomacy.Demands, other, action).Length == 0;

    private static bool IsBlockedDemandOpt(MajorDiplomaticRelationDto rel, string name, EmpireCompleteHumanView? view) =>
        DemandOption(rel, name) is { IsAvailable: true, CanAfford: true } a &&
        (string.IsNullOrWhiteSpace(a.FailureFlags) || string.Equals(a.FailureFlags, "None", StringComparison.OrdinalIgnoreCase)) &&
        IsDemandBundleUnavailable(view, rel.OtherEmpireIndex, name);

    private static DiplomaticActionOptionDto? DemandOption(MajorDiplomaticRelationDto? rel, string name) =>
        rel?.AvailableActions?.FirstOrDefault(a => string.Equals(a?.Action, name, StringComparison.OrdinalIgnoreCase));

    public static (bool IsAlreadyRefused, bool CanAccept, bool CanRefuse, bool CanStall) InspectIncomingDemandResponseState(
        MajorDiplomaticRelationDto? rel,EmpireCompleteHumanView? view=null)
    {
        var accept = DemandOption(rel, "AcceptDemands");
        var refuse = DemandOption(rel, "RefuseDemands");
        var stall = DemandOption(rel, "StallForTime");
        var current=rel?.Conflict;
        bool refused = current!=null ? current.CrisisStatus=="DemandRefused" &&
                       current.LastRefuserEmpireIndex==current.ViewerEmpireIndex :
                       accept?.FailureFlags?.Contains("DemandRefused", StringComparison.OrdinalIgnoreCase) == true ||
                       refuse?.FailureFlags?.Contains("DemandRefused", StringComparison.OrdinalIgnoreCase) == true;
        return (refused, IsDemandActionReady(rel, accept, view), IsDemandActionReady(rel, refuse, view), IsDemandActionReady(rel, stall, view));
    }

    public static string FormatDemandResponseActions(MajorDiplomaticRelationDto? rel, bool includeStall = true,EmpireCompleteHumanView? view=null)
    {
        var state = InspectIncomingDemandResponseState(rel,view);
        var actions = new List<string>(3);
        if (state.CanAccept) actions.Add("\"AcceptDemands\"");
        if (state.CanRefuse) actions.Add("\"RefuseDemands\"");
        if (includeStall && state.CanStall) actions.Add("\"StallForTime\"");
        return string.Join(" | ", actions);
    }

    private static string DemandOptionState(MajorDiplomaticRelationDto rel, string name, EmpireCompleteHumanView? view = null)
    {
        var action = DemandOption(rel, name);
        if (action == null) return "unreported";
        if (IsDemandActionReady(rel, action, view)) return "available";
        if (IsBlockedDemandOpt(rel, name, view)) return "blocked (DemandUnavailable)";
        if (!string.IsNullOrWhiteSpace(action.FailureFlags) && action.FailureFlags != "None")
            return action.FailureFlags;
        return !action.CanAfford ? "CanAfford=False" : "unavailable";
    }

    public static bool HasIncomingProposalLock(MajorDiplomaticRelationDto? rel)
    {
        if (rel?.AvailableActions == null) return false;
        if (rel.AvailableActions.Any(a => a != null && !a.IsAvailable &&
            a.Action?.StartsWith("Propose", StringComparison.OrdinalIgnoreCase) == true &&
            a.FailureFlags?.Contains("OtherHasDemand", StringComparison.OrdinalIgnoreCase) == true))
            return true;
        bool hasPendingDemand = rel.AvailableActions.Any(a => a != null && !a.IsAvailable &&
            a.Action?.StartsWith("Propose", StringComparison.OrdinalIgnoreCase) == true &&
            a.FailureFlags?.Contains("PendingDemand", StringComparison.OrdinalIgnoreCase) == true);
        if (!hasPendingDemand) return false;
        // PendingDemand includes outgoing terms. OtherHasNoDemand rules out an incoming demand.
        bool otherHasNoDemand =
            DemandOption(rel, "AcceptDemands")?.FailureFlags?.Contains("OtherHasNoDemand", StringComparison.OrdinalIgnoreCase) == true ||
            DemandOption(rel, "RefuseDemands")?.FailureFlags?.Contains("OtherHasNoDemand", StringComparison.OrdinalIgnoreCase) == true ||
            DemandOption(rel, "StallForTime")?.FailureFlags?.Contains("OtherHasNoDemand", StringComparison.OrdinalIgnoreCase) == true;
        return !otherHasNoDemand;
    }

    public static bool IsLiveDemandTerm(DemandDto? d) => d?.Status?.Trim().ToUpperInvariant() is
        "VALID" or "ACTIVE" or "ENFORCED" or "PENDING";

    public static IEnumerable<DemandDto> ViewerDemandRows(EmpireCompleteHumanView view, int? otherEmpire = null)
    {
        int me = view.Meta.EmpireIndex;
        return view.Diplomacy.Demands.Where(d =>
        {
            if (d == null || me < 0) return false;
            int other = d.InitiatorEmpireIndex == me ? d.TargetEmpireIndex :
                d.TargetEmpireIndex == me ? d.InitiatorEmpireIndex : -1;
            return other >= 0 && other != me && (!otherEmpire.HasValue || other == otherEmpire) &&
                view.Diplomacy.MajorRelations.Any(r => r.OtherEmpireIndex == other);
        });
    }

    /// <summary>Reports AlreadyStalling once this recipient used StallForTime on the current bundle.</summary>
    public static bool IsIncomingDemandAlreadyStalled(MajorDiplomaticRelationDto? rel)
    {
        if (rel?.Conflict?.HasStalled is bool stalled) return stalled;
        var stallAct = DemandOption(rel, "StallForTime");
        return stallAct != null && !stallAct.IsAvailable &&
               (stallAct.FailureFlags?.Contains("AlreadyStalling", StringComparison.OrdinalIgnoreCase) ?? false);
    }

    // WrongDiplomaticAction alone does not identify a war.
    public static bool IsIncomingDemandLockedByWar(MajorDiplomaticRelationDto? rel) => IsRelationAtWar(rel);

    /// <summary>Shows wartime freezes and refusals in both the diplomacy panel and the turn briefing.</summary>
    public static string FormatActiveDemandSummaryLine(EmpireCompleteHumanView view, DemandDto d, bool panelFormat)
    {
        int me = view.Meta.EmpireIndex;
        int otherIdx = d.TargetEmpireIndex == me ? d.InitiatorEmpireIndex : d.TargetEmpireIndex;
        var rel = view.Diplomacy?.MajorRelations?.FirstOrDefault(r => r.OtherEmpireIndex == otherIdx);
        bool live = IsLiveDemandTerm(d);
        bool lockedAtWar = live && IsIncomingDemandLockedByWar(rel);
        var resp = InspectIncomingDemandResponseState(live && d.TargetEmpireIndex == me ? rel : null,view);
        bool isRefused = !lockedAtWar && resp.IsAlreadyRefused && !resp.CanAccept && !resp.CanRefuse && !resp.CanStall;
        bool hasTreatyLock = HasIncomingProposalLock(rel);
        string remaining = d.TargetEmpireIndex == me && !lockedAtWar && live
            ? FormatDemandResponseActions(rel,view:view)
            : string.Empty;
        string replyTag = d.TargetEmpireIndex == me && !lockedAtWar && !isRefused && live
            ? (remaining.Length > 0 ? $", Responses=[{remaining}]" : ", no response confirmed available")
            : string.Empty;
        string dTerms = FormatGrievanceOrDemandGainSummary(d.TargetGainType, d.TargetGainParamName, d.TargetTerritoryIndex, d.MoneyValue, view, moneyValueExact: d.MoneyValueExact) +
            FormatTerritoryDemandImpactNote(view, d);

        if (live && DemandBundle.Amount(d) is decimal amount && d.GrievanceCount>1)
            dTerms+=$" per grievance × {d.GrievanceCount} = {amount:0.###} Money";
        if (live && !panelFormat && d.TargetEmpireIndex==me && resp.CanAccept &&
            !IncludesIncomingConversion(view,otherIdx) &&
            DemandBundle.Payment(view,otherIdx) is {} charge && d.TargetGainType=="Money" &&
            ViewerDemandRows(view,otherIdx).FirstOrDefault(x=>x.TargetEmpireIndex==me &&
                x.TargetGainType=="Money" && IsLiveDemandTerm(x))?.Index==d.Index)
            dTerms+=". "+PaymentReading(charge);
        if (resp.CanAccept && view.Diplomacy?.Demands?.Any(x=>x.InitiatorEmpireIndex==me &&
            x.TargetEmpireIndex==otherIdx && IsLiveDemandTerm(x))==true)
            dTerms+=". Accepting this bundle also dismisses your outstanding demands against this partner.";
        string convTag = FormatDemandConversionGainTag(d);
        if (d.Status=="Invalid" && d.TargetEmpireIndex==me && rel!=null &&
            InspectIncomingDemandResponseState(rel,view).CanAccept &&
            ViewerDemandRows(view,otherIdx).FirstOrDefault(x=>x.TargetEmpireIndex==me && x.Status=="Invalid")?.Index==d.Index)
            convTag+=". "+AcceptanceWarning(view,otherIdx);
        if (panelFormat)
        {
            string dStatusStr = lockedAtWar
                ? $"Status=`FrozenAtWar` (engine raw=`{d.Status}`; `AcceptDemands`/`RefuseDemands`/`WithdrawDemands` unavailable during War [`WrongDiplomaticAction`])"
                : (isRefused
                    ? $"Status=`Refused` (engine raw=`{d.Status}`; historical casus belli, non-actionable)"
                    : $"`{d.Status}`");
            string tag = lockedAtWar
                ? " **[FROZEN AT WAR — `WrongDiplomaticAction`; resolve via War Score & `surrender_terms`/`ProposeEndWarTreaty`]**"
                : (isRefused ? " **[ALREADY REFUSED — `DemandRefused`; no response action callable]**" +
                    (hasTreatyLock ? " [keeps `OtherHasDemand` lock]" : string.Empty) : replyTag);
            return $"- Demand#{DemandIdentity.Label(d)} | From E{d.InitiatorEmpireIndex} -> E{d.TargetEmpireIndex} | `{d.GrievanceType}` ({dStatusStr}, {dTerms}{convTag}, Created=T{d.TurnCreated}, WarScoreCost=`{DemandQuote(view,d)}`){tag}";
        }

        string statusPart = lockedAtWar
            ? $"Status=`FrozenAtWar` (engine raw=`{d.Status}`; peacetime demand responses unavailable during War [`WrongDiplomaticAction`])"
            : (isRefused
                ? $"Status=`Refused` (engine raw=`{d.Status}`; historical casus belli, non-actionable), **ALREADY REFUSED (`DemandRefused`)**" +
                    (hasTreatyLock ? " [keeps `OtherHasDemand` lock]" : string.Empty)
                : $"Status=`{d.Status}`{replyTag}");
        return $"Demand#{DemandIdentity.Label(d)} (E{d.InitiatorEmpireIndex}->E{d.TargetEmpireIndex}, `{d.GrievanceType}`, {statusPart}, {dTerms}{convTag}, WarScoreCost=`{DemandQuote(view,d)}`)";
    }

    internal static string DemandQuote(EmpireCompleteHumanView view,DemandDto d)
    {
        var observed=DiplomaticViewerRules.DemandWarScoreCostExact(view.Meta,d,view.Diplomacy?.SurrenderPropositions);
        if (observed.HasValue) return observed.Value.ToString("G29",System.Globalization.CultureInfo.InvariantCulture);
        if (!ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,18))
            return DiplomacyNumbers.Amount(d.WarScoreCostExact,d.WarScoreCost);
        if (view.Meta?.EmpireIndex is not int me) return "unknown";
        int peer = d.InitiatorEmpireIndex == me ? d.TargetEmpireIndex : d.InitiatorEmpireIndex;
        var rel = view.Diplomacy?.MajorRelations?.FirstOrDefault(r => r != null && r.OtherEmpireIndex == peer);
        return rel != null && !IsRelationAtWar(rel) ? "N/A (Peace)" : "unknown";
    }

    private static string FormatDemandConversionGainTag(DemandDto d)
    {
        decimal? gain = d.ConversionGainExact ?? (d.ConversionGain is float f && float.IsFinite(f) ? (decimal?)((decimal)f) : null);
        return gain.HasValue ? $", ConversionGain=`{gain.Value.ToString("G29", System.Globalization.CultureInfo.InvariantCulture)}` Money" : string.Empty;
    }

    public static string FormatTerritoryDemandImpactNote(EmpireCompleteHumanView view, DemandDto d)
    {
        if (!string.Equals(d.TargetGainType?.Trim(), "Territory", StringComparison.OrdinalIgnoreCase) ||
            d.TargetTerritoryIndex < 0 || d.TargetEmpireIndex != view.Meta.EmpireIndex || view.Settlements == null)
            return string.Empty;
        if (ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 17) && !SocietyVisibility.Explored(view, d.TargetTerritoryIndex))
            return string.Empty;
        var owner = view.Settlements.FirstOrDefault(s => s != null &&
            (s.MainTerritoryIndex == d.TargetTerritoryIndex || (s.AttachedTerritoryIndices != null && s.AttachedTerritoryIndices.Contains(d.TargetTerritoryIndex))));
        if (owner == null) return string.Empty;
        string kind = owner.IsCapital ? "CAPITAL" : (string.IsNullOrWhiteSpace(owner.Status) ? "Settlement" : owner.Status);
        string name = MapIdentity.Name(owner.Name, $"City_{owner.SettlementGuid}");
        return owner.MainTerritoryIndex == d.TargetTerritoryIndex
            ? $" [OWN {kind} MainTerritory: {name} (cityId={owner.SettlementGuid}); AcceptDemands affects your settlement's main territory — exact city-transfer/raze vs territory-only outcome is not pre-simulated pre-order]"
            : $" [OWN {kind} AttachedTerritory: {name} (cityId={owner.SettlementGuid}); AcceptDemands affects an attached territory of this settlement — exact cession outcome is not pre-simulated pre-order]";
    }

    internal static string PaymentReading(DemandPaymentDto pay)
    {
        string debt=pay.WouldEnterOrIncreaseDebt?" Debt allowed. The engine can deduct the full amount even when stock is insufficient.":"";
        string extra=pay.IncludesOtherTerms?" Review the other terms too.":"";
        return FormattableString.Invariant($"Accepting this bundle charges {pay.MoneyDueOnAcceptance:G29} Money · {pay.Grievances} grievance(s) · stock {pay.CurrentStock:G29} → {pay.AfterMoneyTerms:G29} before other changes.")+debt+extra;
    }

    public static List<string> FormatPerEmpireDemandsLines(EmpireCompleteHumanView view, MajorDiplomaticRelationDto rel, string indent = "- ", bool compact = false)
    {
        var lines = new List<string>();
        int me = view.Meta.EmpireIndex;
        int other = rel.OtherEmpireIndex;
        var allDemands = ViewerDemandRows(view, other).ToList();

        var incoming = allDemands.Where(d => d.InitiatorEmpireIndex == other && d.TargetEmpireIndex == me).ToList();
        var outbound = allDemands.Where(d => d.InitiatorEmpireIndex == me && d.TargetEmpireIndex == other).ToList();
        bool lockedAtWar = IsIncomingDemandLockedByWar(rel);
        var (isAlreadyRefused, canAccept, canRefuse, canStall) = InspectIncomingDemandResponseState(rel,view);
        bool isAlreadyStalled = !lockedAtWar && !isAlreadyRefused && IsIncomingDemandAlreadyStalled(rel);

        foreach (var d in incoming)
        {
            string terms = FormatGrievanceOrDemandGainSummary(d.TargetGainType, d.TargetGainParamName, d.TargetTerritoryIndex, d.MoneyValue, view, d.GrievanceType, moneyValueExact: d.MoneyValueExact) +
                FormatTerritoryDemandImpactNote(view, d);
            string convTag = FormatDemandConversionGainTag(d);
            if (!IsLiveDemandTerm(d))
            {
                lines.Add($"{indent}Demand#{DemandIdentity.Label(d)} from Empire #{other}, `{d.GrievanceType}` ({terms}{convTag}, Status=`{d.Status}`, Created=T{d.TurnCreated}). No active terms confirmed for this row.");
            }
            else if (lockedAtWar)
            {
                lines.Add(compact
                    ? $"{indent}**[INCOMING DEMAND from E{other} — FROZEN AT WAR (`WrongDiplomaticAction`)]** Demand#{DemandIdentity.Label(d)}: `{d.GrievanceType}` ({terms}{convTag}, WarScoreCost=`{DemandQuote(view,d)}`, T{d.TurnCreated})."
                    : $"{indent}**[INCOMING DEMAND from Empire #{other} — FROZEN AT WAR (`WrongDiplomaticAction`)]** Demand#{DemandIdentity.Label(d)}: `{d.GrievanceType}` ({terms}{convTag}, Status=`FrozenAtWar` [engine raw=`{d.Status}`], WarScoreCost=`{DemandQuote(view,d)}`, Created=T{d.TurnCreated}) — peacetime `AcceptDemands`/`RefuseDemands`/`StallForTime` are **UNAVAILABLE while AT WAR** (`WrongDiplomaticAction`); resolve via War Score & `surrender_terms` or White Peace (`ProposeEndWarTreaty`).");
            }
            else if (isAlreadyRefused && !canRefuse)
            {
                string note = canAccept && !canStall ? "only `AcceptDemands` (yield) remains callable" :
                    canAccept || canStall ? $"Remaining responses [{FormatDemandResponseActions(rel,view:view)}]" :
                    "neither `RefuseDemands` nor `AcceptDemands` is callable again";
                string historical = canAccept || canStall ? "" : "; historical casus belli, non-actionable";
                if (!compact && HasIncomingProposalLock(rel))
                    note += $". It STILL locks normal treaty proposals (`OtherHasDemand`) while Empire #{other} retains the demand. Only the claimant can use `WithdrawDemands`";
                lines.Add($"{indent}**[INCOMING DEMAND from Empire #{other} — ALREADY REFUSED (`DemandRefused`)]** Demand#{DemandIdentity.Label(d)}: `{d.GrievanceType}` ({terms}{convTag}, Status=`Refused` [engine raw=`{d.Status}`{historical}], Created=T{d.TurnCreated}) — {note}.");
            }
            else
            {
                string stalled = isAlreadyStalled ? " [Stalled: `AlreadyStalling`]" : "";
                lines.Add($"{indent}**[INCOMING DEMAND from Empire #{other}]** Demand#{DemandIdentity.Label(d)}: `{d.GrievanceType}` ({terms}{convTag}, Status=`{d.Status}`{stalled}, Created=T{d.TurnCreated}).");
            }
        }
        int activeCount = incoming.Count(IsLiveDemandTerm);
        if (activeCount > 1 && !lockedAtWar && !(isAlreadyRefused && !canRefuse) && !compact)
            lines.Add($"{indent}*(Bilateral Crisis Bundle: HUMANKIND groups all `{activeCount}` active demands from Empire #{other} into ONE crisis. A response applies to the entire bundle.)*");

        bool blockedIncoming = incoming.Count > 0 && (IsBlockedDemandOpt(rel, "AcceptDemands", view) ||
            IsBlockedDemandOpt(rel, "RefuseDemands", view) || IsBlockedDemandOpt(rel, "StallForTime", view));
        if (!lockedAtWar && (activeCount > 0 || canAccept || canRefuse || canStall || blockedIncoming))
        {
            if (activeCount == 0)
                lines.Add(incoming.Count == 0
                    ? $"{indent}**[INCOMING DEMAND ACTIVE from Empire #{other}]** Exact terms unavailable in your snapshot. A grievance held by you is a separate claim."
                    : $"{indent}**[INCOMING DEMAND from Empire #{other} — non-live/Invalid row(s) only; {(blockedIncoming ? "no unambiguous active terms; DemandUnavailable — refresh diplomacy" : "no active terms confirmed (native embassy still offers crisis response)")}]**");
            string acceptStatus=IsBlockedDemandOpt(rel,"AcceptDemands",view)?"blocked (DemandUnavailable)":UnverifiedTerritory(view,rel)?"unverified territory":DemandOptionState(rel,"AcceptDemands",view);
            string state = $"Accept={acceptStatus}, Refuse={DemandOptionState(rel, "RefuseDemands", view)}, Stall={DemandOptionState(rel, "StallForTime", view)}";
            if (compact)
            {
                string bundleNote = activeCount > 1 ? $" ({activeCount}-demand bundle)" : string.Empty;
                string stallNote = canStall ? " | `StallForTime` is currently available." : string.Empty;
                string payNote = canAccept && IncludesIncomingConversion(view,other)
                    ? " | "+AcceptanceWarning(view,other)
                    : canAccept && DemandBundle.Payment(view, other) is {} pay
                    ? " | " + PaymentReading(pay)
                    : (canAccept && incoming.Any(t => IsLiveDemandTerm(t) && t.TargetGainType == "Money")
                        ? " | Exact payment unknown (money terms may incur debt)."
                        : string.Empty);
                lines.Add($"{indent}**Response status**{bundleNote} [{state}]{stallNote}{payNote}");
            }
            else
            {
                lines.Add($"{indent}**Response status** [{state}]");
                if (canAccept)
                {
                    lines.Add($"{indent}`AcceptDemands` immediately surrenders ALL of Empire #{other}'s demanded terms.");
                    if (IncludesIncomingConversion(view,other))
                        lines.Add(indent+AcceptanceWarning(view,other)+" CanAfford describes the embassy button.");
                    else if (DemandBundle.Payment(view,other) is {} pay)
                        lines.Add(indent+PaymentReading(pay)+" CanAfford describes the embassy button.");
                    else if (incoming.Any(t=>IsLiveDemandTerm(t) && t.TargetGainType=="Money"))
                        lines.Add(indent+"Exact payment unknown. Money demands may put your treasury into debt.");
                }
                if (canRefuse)
                    lines.Add($"{indent}`RefuseDemands` declines the bundle without concessions. The claim can remain on record and block proposals or trade.");
                if (canAccept || canRefuse || isAlreadyRefused)
                    lines.Add($"{indent}Acceptance or withdrawal by E{other} can remove the claim. Other trade and treaty restrictions may remain.");
                if (canStall)
                    lines.Add($"{indent}`StallForTime` is currently available. Check the updated embassy after use.");
                if (isAlreadyStalled && canAccept && canRefuse)
                    lines.Add($"{indent}`AcceptDemands`/`RefuseDemands` remain callable.");
            }
        }
        foreach (var d in outbound)
        {
            string terms = FormatGrievanceOrDemandGainSummary(d.TargetGainType, d.TargetGainParamName, d.TargetTerritoryIndex, d.MoneyValue, view, d.GrievanceType, moneyValueExact: d.MoneyValueExact) +
                FormatTerritoryDemandImpactNote(view, d);
            string convTag = FormatDemandConversionGainTag(d);
            if (!IsLiveDemandTerm(d))
                lines.Add($"{indent}Demand#{DemandIdentity.Label(d)} to Empire #{other}, `{d.GrievanceType}` ({terms}{convTag}, Status=`{d.Status}`, Created=T{d.TurnCreated}). No active terms confirmed for this row.");
            else if (lockedAtWar)
            {
                lines.Add(compact
                    ? $"{indent}**[OUTBOUND DEMAND YOU -> E{other} — FROZEN AT WAR]** Demand#{DemandIdentity.Label(d)}: `{d.GrievanceType}` ({terms}{convTag}, WarScoreCost=`{DemandQuote(view,d)}`, T{d.TurnCreated})."
                    : $"{indent}**[OUTBOUND DEMAND by YOU -> Empire #{other} — FROZEN AT WAR]** Demand#{DemandIdentity.Label(d)}: `{d.GrievanceType}` ({terms}{convTag}, Status=`FrozenAtWar` [engine raw=`{d.Status}`], WarScoreCost=`{DemandQuote(view,d)}`, Created=T{d.TurnCreated}) — `WithdrawDemands` is locked during War (`WrongDiplomaticAction`); claim via War Score & `surrender_terms`.");
            }
            else
            {
                var withdrawOpt = DemandOption(rel, "WithdrawDemands");
                string withdrawWsNote = IsDemandActionReady(rel, withdrawOpt, view) &&
                    DiplomacyNumbers.Read(withdrawOpt!.MyWarSupportGainExact, withdrawOpt.MyWarSupportGain, signed: true) is decimal wWs && wWs != 0m
                    ? $", preview MyWS={wWs.ToString("+0.###;-0.###;0", System.Globalization.CultureInfo.InvariantCulture)} may be deferred or cleared on CrisisStatus reset (not guaranteed immediate in-frame or 1:1 net on next turn)"
                    : string.Empty;
                lines.Add($"{indent}**[OUTBOUND DEMAND by YOU -> Empire #{other}]** Demand#{DemandIdentity.Label(d)}: `{d.GrievanceType}` ({terms}{convTag}, Status=`{d.Status}`, Created=T{d.TurnCreated}, WithdrawDemands={DemandOptionState(rel, "WithdrawDemands", view)}{withdrawWsNote}).");
            }
        }
        return lines;
    }
}

public static class DemandResponses
{
    private static decimal? ReadMoneyAmount(string? gainType, float? moneyValue, decimal? moneyValueExact)
    {
        decimal? amount = DemandBundle.Unit(moneyValue, moneyValueExact) ?? DiplomacyNumbers.Read(moneyValueExact, moneyValue);
        if (!amount.HasValue) return null;
        string gt = gainType?.Trim() ?? string.Empty;
        if (gt.Length > 0 && !string.Equals(gt, "Money", StringComparison.OrdinalIgnoreCase))
            return null;
        if (gt.Length == 0 && amount.Value <= 0m)
            return null;
        return amount;
    }

    public static string FormatUnlinkedGrievanceOverlapNote(DiplomacyCompleteState? dip, GrievanceDto? g)
    {
        if (dip?.Demands == null || dip.Demands.Count == 0 || g == null ||
            g.LinkedDemandIndex >= 0 || string.IsNullOrWhiteSpace(g.GrievanceType))
            return string.Empty;

        decimal? gMoney = ReadMoneyAmount(g.TargetGainType, g.MoneyValue, g.MoneyValueExact);
        if (!gMoney.HasValue) return string.Empty;

        string gType = g.GrievanceType.Trim();
        var matches = new List<string>();
        foreach (var d in dip.Demands.Where(x => x != null && x.Index >= 0).OrderBy(x => x.Index))
        {
            if (!EnginePanelInspector.IsLiveDemandTerm(d)) continue;
            if (d.InitiatorEmpireIndex != g.AggrievedEmpireIndex || d.TargetEmpireIndex != g.OffenderEmpireIndex) continue;
            if (!string.Equals(d.GrievanceType?.Trim(), gType, StringComparison.OrdinalIgnoreCase)) continue;
            decimal? dMoney = ReadMoneyAmount(d.TargetGainType, d.MoneyValue, d.MoneyValueExact);
            if (!dMoney.HasValue || dMoney.Value == gMoney.Value) continue;

            string createdPart = d.TurnCreated >= 0 ? $" created T{d.TurnCreated}" : string.Empty;
            string moneyText = dMoney.Value.ToString("G29", System.Globalization.CultureInfo.InvariantCulture);
            matches.Add($"Demand#{DemandIdentity.Label(d)}{createdPart} with era-locked Money={moneyText}");
        }

        return matches.Count > 0
            ? $" (separate unlinked claim — distinct from {string.Join("; ", matches)})"
            : string.Empty;
    }

    public static bool IsCitylessRebelMinor(MinorFactionRelationDto? mf) =>
        EnginePanelInspector.IsCitylessRebelMinor(mf);

    public static string FormatMinorLifecycleHeaderPart(MinorFactionRelationDto mf) =>
        IsCitylessRebelMinor(mf)
            ? $"[Cityless Rebel — Patronage/Treaties unavailable], Era=`{mf.EraIndex}`"
            : $"Status=`{mf.Status}`, Era=`{mf.EraIndex}`, RemainingLife=`{DiplomacyNumbers.Amount(mf.RemainingLifeTurnsExact, mf.RemainingLifeTurns, mf.RemainingLifeTurnsExact.HasValue)}` turns";
}
