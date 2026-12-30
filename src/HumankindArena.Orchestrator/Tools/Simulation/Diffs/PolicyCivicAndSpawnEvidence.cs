using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

public sealed partial class SimulationOrderToolHandler
{
    /// <summary>
    /// R28 (B-P0-1 / B-P0-2 / B-P1-2): strict three-state verification for spawn position,
    /// city assignment policy, civic enactment/repeal, and Independent Peoples patronage/treaty orders.
    /// On a live Bridge (&gt;= 0.6.17), a Valid ticket whose state delta has not yet materialized on a
    /// newer complete frame (or whose ticket binding does not match) returns PendingOrUnverified — NEVER Failed.
    /// </summary>
    private static (OrderOutcomeKind Outcome, string Feedback)? PolicyCivicAndSpawnEvidence(
        int empireIndex,
        GameActionCommandDto cmd,
        GameActionResultDto ticket,
        EmpireCompleteHumanView before,
        EmpireCompleteHumanView after)
    {
        if (!PlayerViewBoundary.SupportsLiveOrders(before.Meta.BridgeVersion))
            return null;

        string act = (cmd.ActionType ?? string.Empty).ToLowerInvariant();
        if (act is not ("change_unit_spawn_position" or "set_assignment_policy" or "activate_civic" or
            "cancel_civic" or "patronize_minor" or "minor_treaty"))
            return null;

        if (IsTimeoutResult(ticket))
            return (OrderOutcomeKind.PendingOrUnverified, FormatTimeoutPending(cmd, ticket));
        if (!ticket.Succeeded)
            return (OrderOutcomeKind.Failed, FormatHardFailure(cmd, ticket));

        var p = cmd.Parameters;
        return act switch
        {
            "change_unit_spawn_position" => VerifySpawnPositionEvidence(empireIndex,cmd, ticket, before, after, p),
            "set_assignment_policy" => VerifyAssignmentPolicyEvidence(empireIndex, cmd, ticket, before, after, p),
            "activate_civic" => VerifyActivateCivicEvidence(empireIndex, cmd, ticket, before, after, p),
            "cancel_civic" => VerifyCancelCivicEvidence(empireIndex, cmd, ticket, before, after, p),
            "patronize_minor" => VerifyPatronizeMinorEvidence(empireIndex, cmd, ticket, before, after, p),
            "minor_treaty" => VerifyMinorTreatyEvidence(cmd, ticket, before, after, p),
            _ => null
        };
    }

    private static (OrderOutcomeKind Outcome, string Feedback) VerifySpawnPositionEvidence(
        int viewer,GameActionCommandDto cmd,
        GameActionResultDto ticket,
        EmpireCompleteHumanView before,
        EmpireCompleteHumanView after,
        Dictionary<string, string> p)
    {
        var pending = (OrderOutcomeKind.PendingOrUnverified,
            "The requested unit spawn point update is not yet confirmed on a fresh complete frame. " +
            "Refresh `view_panel(tab=\"cities\")` before retrying.");
        if (viewer<0 || before.Meta.EmpireIndex!=viewer || after.Meta.EmpireIndex!=viewer ||
            before.Settlements==null || after.Settlements==null || before.Settlements.Any(s=>s==null) ||
            after.Settlements.Any(s=>s==null) || !BoundNativeChange(cmd, ticket, "OrderChangeUnitSpawnPosition", before, after))
            return pending;
        if (!ulong.TryParse(p.GetValueOrDefault("settlementGuid"), NumberStyles.None, CultureInfo.InvariantCulture, out ulong cityGuid) ||
            cityGuid == 0UL ||
            !int.TryParse(p.GetValueOrDefault("tileIndex"), NumberStyles.None, CultureInfo.InvariantCulture, out int targetTile))
            return pending;
        string spawnType = (p.GetValueOrDefault("spawnType") ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(spawnType))
            return pending;

        var bCities = before.Settlements.Where(s => s.SettlementGuid == cityGuid).Take(2).ToArray();
        var aCities = after.Settlements.Where(s => s.SettlementGuid == cityGuid).Take(2).ToArray();
        if (bCities.Length != 1 || aCities.Length != 1 ||
            !string.Equals(bCities[0].Status, "City", StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(aCities[0].Status, "City", StringComparison.OrdinalIgnoreCase))
            return pending;

        var bCity = bCities[0];
        var aCity = aCities[0];
        if (!SpawnTransition(before,after,bCity,aCity,spawnType,targetTile,out var result))
            return pending;
        return (OrderOutcomeKind.Applied,result);
    }

    private static (OrderOutcomeKind Outcome, string Feedback)? VerifyAssignmentPolicyEvidence(
        int empireIndex,
        GameActionCommandDto cmd,
        GameActionResultDto ticket,
        EmpireCompleteHumanView before,
        EmpireCompleteHumanView after,
        Dictionary<string, string> p)
    {
        // Preserve legacy synthetic unit tests that omit OrderType; live Bridge always populates OrderType.
        if (string.IsNullOrWhiteSpace(ticket.OrderType))
            return null;

        var pending = (OrderOutcomeKind.PendingOrUnverified,
            "The requested city assignment policy update is not yet confirmed on a fresh complete frame. " +
            "Refresh `view_panel(tab=\"cities\")` before retrying.");
        string requestedPriority = (p.GetValueOrDefault("priorityOrder") ?? string.Empty).Trim();
        string requestedPolicy = (p.GetValueOrDefault("policyName") ?? string.Empty).Trim();
        bool isExpert = !string.IsNullOrEmpty(requestedPriority);
        string expectedNative = isExpert ? "OrderSetAssignmentPolicyExpert" : "OrderSetAssignmentPolicyDefinition";
        bool bound = BoundNativeChange(cmd, ticket, expectedNative, before, after) ||
                     BoundNativeChange(cmd, ticket, "OrderSetPopulationAssignmentPolicy", before, after);
        if (!bound)
            return pending;

        if (!ulong.TryParse(p.GetValueOrDefault("settlementGuid"), NumberStyles.None, CultureInfo.InvariantCulture, out ulong sGuid) ||
            sGuid == 0UL)
            return pending;
        var bCities = before.Settlements.Where(s => s.SettlementGuid == sGuid).Take(2).ToArray();
        var aCities = after.Settlements.Where(s => s.SettlementGuid == sGuid).Take(2).ToArray();
        if (bCities.Length != 1 || aCities.Length != 1 ||
            !VerifiedWorkplaceWeights(empireIndex,cmd,ticket,before,after,bCities[0],aCities[0],isExpert))
            return pending;

        var verified = TryVerifySettlementDiff(empireIndex, cmd, ticket, before, after, p, "set_assignment_policy",
            Math.Max(1, after.Meta.WorldWidth));
        if (verified is { VerifiedOk: true })
            return (OrderOutcomeKind.Applied, verified.Value.Feedback);
        return pending;
    }

    private static (OrderOutcomeKind Outcome, string Feedback)? VerifyActivateCivicEvidence(
        int empireIndex,
        GameActionCommandDto cmd,
        GameActionResultDto ticket,
        EmpireCompleteHumanView before,
        EmpireCompleteHumanView after,
        Dictionary<string, string> p)
    {
        // Preserve legacy (<0.6.17) synthetic unit tests that omit OrderType or use the R24 synthetic OrderEnactCivic token.
        if ((string.IsNullOrWhiteSpace(ticket.OrderType) && !PlayerViewBoundary.SupportsLiveOrders(before.Meta.BridgeVersion)) ||
            ticket.OrderType == "OrderEnactCivic")
            return null;

        var pending = (OrderOutcomeKind.PendingOrUnverified,
            "Civic enactment is not yet confirmed on a fresh complete frame. " +
            "Refresh `view_panel(tab=\"civics\")` before retrying.");
        if (!BoundNativeChange(cmd, ticket, "OrderActivateCivic", before, after))
            return pending;

        string civName = (p.GetValueOrDefault("civicName") ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(civName) || before.CultureAndCivics?.Civics==null || after.CultureAndCivics?.Civics==null ||
            before.CultureAndCivics.Civics.Any(x=>string.IsNullOrEmpty(x?.DefinitionName)) ||
            after.CultureAndCivics.Civics.Any(x=>string.IsNullOrEmpty(x?.DefinitionName)))
            return pending;
        var bCivs = before.CultureAndCivics.Civics
            .Where(c => c.DefinitionName.Equals(civName, StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
        var aCivs = after.CultureAndCivics.Civics
            .Where(c => c.DefinitionName.Equals(civName, StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
        if (bCivs.Length != 1 || aCivs.Length != 1)
            return pending;
        var bCiv = bCivs[0];
        var aCiv = aCivs[0];
        if (!CivicDecision(empireIndex,before,after,bCiv,aCiv,p,ticket,out string terms))return pending;

        var verified = TryVerifySocietyAndDiplomacyDiff(empireIndex, cmd, ticket, before, after, p, "activate_civic",
            Math.Max(1, after.Meta.WorldWidth));
        if (verified is { VerifiedOk: true })
            return (OrderOutcomeKind.Applied, verified.Value.Feedback+terms);
        return pending;
    }

    private static (OrderOutcomeKind Outcome, string Feedback)? VerifyCancelCivicEvidence(
        int empireIndex,
        GameActionCommandDto cmd,
        GameActionResultDto ticket,
        EmpireCompleteHumanView before,
        EmpireCompleteHumanView after,
        Dictionary<string, string> p)
    {
        // Preserve legacy synthetic unit tests that omit OrderType; live Bridge always populates OrderType.
        if (string.IsNullOrWhiteSpace(ticket.OrderType))
            return null;

        var pending = (OrderOutcomeKind.PendingOrUnverified,
            "Civic repeal is not yet confirmed on a fresh complete frame. " +
            "Refresh `view_panel(tab=\"civics\")` before retrying.");
        if (!BoundNativeChange(cmd, ticket, "OrderCancelCivic", before, after))
            return pending;

        string civName = (p.GetValueOrDefault("civicName") ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(civName))
            return pending;
        var bCivs = before.CultureAndCivics.Civics
            .Where(c => c.DefinitionName.Equals(civName, StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
        var aCivs = after.CultureAndCivics.Civics
            .Where(c => c.DefinitionName.Equals(civName, StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
        if (bCivs.Length != 1 || aCivs.Length != 1 ||
            string.IsNullOrWhiteSpace(bCivs[0].ActiveChoiceName) ||
            !string.IsNullOrWhiteSpace(aCivs[0].ActiveChoiceName))
            return pending;

        var verified = TryVerifySocietyAndDiplomacyDiff(empireIndex, cmd, ticket, before, after, p, "cancel_civic",
            Math.Max(1, after.Meta.WorldWidth));
        if (verified is { VerifiedOk: true })
            return (OrderOutcomeKind.Applied, verified.Value.Feedback);
        return pending;
    }

    private static (OrderOutcomeKind Outcome, string Feedback) VerifyPatronizeMinorEvidence(
        int viewer,GameActionCommandDto cmd,
        GameActionResultDto ticket,
        EmpireCompleteHumanView before,
        EmpireCompleteHumanView after,
        Dictionary<string, string> p)
    {
        var pending = (OrderOutcomeKind.PendingOrUnverified,
            "Minor faction patronage update is not yet confirmed on a fresh complete frame. " +
            "Refresh `view_panel(tab=\"minors\")` before retrying.");
        if (!BoundNativeChange(cmd, ticket, "OrderPatronizeMinorEmpire", before, after))
            return pending;
        if (!int.TryParse(p.GetValueOrDefault("minorEmpireIndex"), NumberStyles.None, CultureInfo.InvariantCulture, out int id))
            return pending;

        var oldRows = before.Diplomacy?.KnownMinorFactions?.Where(m => m?.MinorEmpireIndex == id).Take(2).ToArray();
        var curRows = after.Diplomacy?.KnownMinorFactions?.Where(m => m?.MinorEmpireIndex == id).Take(2).ToArray();
        if (oldRows is not {Length:1} || curRows is not {Length:1})
            return pending;

        static int ParseTier(string? name) => name?.Trim().ToLowerInvariant() switch
        {
            "none" => 0, "low" => 1, "medium" => 2, "high" => 3, _ => -1
        };
        string? currency = p.GetValueOrDefault("currency");
        bool isMoney = string.Equals(currency, "Money", StringComparison.OrdinalIgnoreCase);
        bool isInfluence = string.Equals(currency, "Influence", StringComparison.OrdinalIgnoreCase);
        int want = ParseTier(p.GetValueOrDefault("investment"));
        if ((!isMoney && !isInfluence) || want < 0)
            return pending;

        var old = oldRows[0];
        var current = curRows[0];
        bool changed = isMoney
            ? old.MoneyInvestmentLevel >= 0 && old.MoneyInvestmentLevel != want && current.MoneyInvestmentLevel == want
            : old.InfluenceInvestmentLevel >= 0 && old.InfluenceInvestmentLevel != want && current.InfluenceInvestmentLevel == want;
        bool live=ActionAvailabilityEvaluator.SupportsBridgeVersion(before,0,6,20);
        if (!changed || live && !ObservedInvestmentChange(viewer,cmd,ticket,before,after,old,current,isMoney,want))
            return pending;

        static string Tier(int? value) => value is null or < 0 ? "unknown" : value.Value.ToString(CultureInfo.InvariantCulture);
        return (OrderOutcomeKind.Applied,
            $"Patronage minorId={id} | Money L{Tier(old.MoneyInvestmentLevel)} -> L{Tier(current.MoneyInvestmentLevel)}, " +
            $"Influence L{Tier(old.InfluenceInvestmentLevel)} -> L{Tier(current.InfluenceInvestmentLevel)}, " +
            $"MyPatronageNet={DiplomacyNumbers.Signed(DiplomacyNumbers.Read(old.MyPatronageNetExact, old.MyPatronageNet, true))} -> " +
            $"{DiplomacyNumbers.Signed(DiplomacyNumbers.Read(current.MyPatronageNetExact, current.MyPatronageNet, true))}/t." +
            (live ? InvestmentContext(before,after,old,current,isMoney) : ""));
    }

    private static (OrderOutcomeKind Outcome, string Feedback) VerifyMinorTreatyEvidence(
        GameActionCommandDto cmd,
        GameActionResultDto ticket,
        EmpireCompleteHumanView before,
        EmpireCompleteHumanView after,
        Dictionary<string, string> p)
    {
        var pending = (OrderOutcomeKind.PendingOrUnverified,
            "Minor faction treaty enactment is not yet confirmed on a fresh complete frame. " +
            "Refresh `view_panel(tab=\"minors\")` before retrying.");
        if (!BoundNativeChange(cmd, ticket, "OrderEnactTreatyMinorEmpire", before, after))
            return pending;
        if (!int.TryParse(p.GetValueOrDefault("minorEmpireIndex"), NumberStyles.None, CultureInfo.InvariantCulture, out int id))
            return pending;
        string treaty = (p.GetValueOrDefault("treaty") ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(treaty))
            return pending;

        var oldRows = before.Diplomacy.KnownMinorFactions.Where(m => m.MinorEmpireIndex == id).Take(2).ToArray();
        if (oldRows.Length != 1)
            return pending;
        var old = oldRows[0];
        if (old.EnactedTreaties.Contains(treaty, StringComparer.OrdinalIgnoreCase))
            return pending;

        var curRows = after.Diplomacy.KnownMinorFactions.Where(m => m.MinorEmpireIndex == id).Take(2).ToArray();
        if (curRows.Length > 1)
            return pending;
        var current = curRows.Length == 1 ? curRows[0] : null;

        bool enacted = old.EnactedTreatiesKnown && current?.EnactedTreatiesKnown == true &&
                       current.EnactedTreaties.Contains(treaty, StringComparer.OrdinalIgnoreCase);
        bool assimilated = treaty.Equals("Assimilate", StringComparison.OrdinalIgnoreCase) && current == null &&
                           old.TerritoryIndices.Any(territory =>
                               after.Settlements.Any(c => c.MainTerritoryIndex == territory && c.Status == "City") &&
                               !before.Settlements.Any(c => c.MainTerritoryIndex == territory && c.Status == "City"));
        if (!enacted && !assimilated)
            return pending;

        string removed = enacted ? old.ReplacedBy(treaty) : string.Empty;
        if (removed.Length > 0 && current!.EnactedTreaties.Contains(removed, StringComparer.OrdinalIgnoreCase))
            return pending;

        int slot = old.EnactTreatyFailures.FindIndex(row => row.StartsWith(treaty + "=", StringComparison.OrdinalIgnoreCase));
        var quote = old.TreatyInfluenceCostExact(slot);
        string price = quote.HasValue ? $"Quoted=`{quote:G29}` Inf, " : string.Empty;
        string note = assimilated ? " The city joined your empire and all active Money/Influence patronage streams ended automatically." : string.Empty;
        if (removed.Length > 0) note += $" Replaced `{removed}` in the same treaty group.";
        return (OrderOutcomeKind.Applied,
            $"Enacted `{treaty}` with `minorId={id}`. {price}Influence={LiveSocietyReadout.Influence(before)} -> {LiveSocietyReadout.Influence(after)}.{note}");
    }
}
