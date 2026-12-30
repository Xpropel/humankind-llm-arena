using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

/// <summary>
/// MR-22 split from <see cref="SimulationOrderToolHandler"/> diagnostics: minor/surrender/deposit/trade/battle/
/// affinity failure echoes plus strictly separated enum bitmask decoders for
/// <c>DiplomaticActionFailureFlags</c> (<c>CannotAffordMoralCost = 131072</c>) and
/// <c>Simulation.FailureFlags</c> (<c>MinorEmpireNotValidState = 131072</c>, <c>minor_*</c> actions only).
/// </summary>
public sealed partial class SimulationOrderToolHandler
{
    internal static string FormatMinorFailureEcho(string act, Dictionary<string, string> p, EmpireCompleteHumanView view)
    {
        if (!int.TryParse(p.GetValueOrDefault("minorEmpireIndex"), out int minorIdx)) return string.Empty;
        var minor = view.Diplomacy.KnownMinorFactions.FirstOrDefault(m => m.MinorEmpireIndex == minorIdx);
        if (minor == null) return string.Empty;
        var parts = new List<string>(7) { $"Minor=E{minorIdx}({minor.Name})" };
        if (!string.IsNullOrWhiteSpace(minor.PatronizeFailures) && !minor.PatronizeFailures.Equals("None", StringComparison.OrdinalIgnoreCase))
            parts.Add($"PatronizeFailureFlags={minor.PatronizeFailures}");
        if (!string.IsNullOrWhiteSpace(minor.CurrentPermission)) parts.Add($"Permission={minor.CurrentPermission}");
        if (minor.PatronageLevelApplied >= 0) parts.Add($"PatronageLevelApplied={minor.PatronageLevelApplied}");
        if (act.Equals("minor_treaty", StringComparison.OrdinalIgnoreCase) && minor.EnactTreatyFailures != null && minor.EnactTreatyFailures.Count > 0)
        {
            string reqTreaty = (p.GetValueOrDefault("treaty") ?? string.Empty).Trim();
            int matchIdx = -1;
            for (int i = 0; i < minor.EnactTreatyFailures.Count; i++)
            {
                string raw = minor.EnactTreatyFailures[i] ?? string.Empty;
                int eq = raw.IndexOf('=');
                string tName = eq > 0 ? raw[..eq] : raw;
                if (tName.Equals(reqTreaty, StringComparison.OrdinalIgnoreCase))
                {
                    matchIdx = i;
                    string tFlags = eq >= 0 ? raw[(eq + 1)..] : string.Empty;
                    var tCost = minor.TreatyInfluenceCostExact(i);
                    parts.Add($"RequestedTreaty={tName}(cost={(!tCost.HasValue ? "unknown" : $"{tCost:G29} Inf")}, flags={tFlags})");
                    break;
                }
            }
            parts.Add($"YourInfluenceStock={BalanceReading.Influence(view.Economy)?.ToString("0.0###########################",CultureInfo.InvariantCulture) ?? "unknown"} Inf");
            var failing = new List<string>();
            for (int i = 0; i < minor.EnactTreatyFailures.Count; i++)
            {
                if (i == matchIdx) continue;
                string raw = minor.EnactTreatyFailures[i] ?? string.Empty;
                int eq = raw.IndexOf('=');
                string tFlags = eq >= 0 ? raw[(eq + 1)..] : string.Empty;
                if (tFlags.Length == 0 || tFlags.Equals("None", StringComparison.OrdinalIgnoreCase) ||
                    tFlags.Equals("Unknown", StringComparison.OrdinalIgnoreCase)) continue;
                var tCost = minor.TreatyInfluenceCostExact(i);
                string tName = eq > 0 ? raw[..eq] : raw;
                failing.Add(tCost.HasValue ? $"{tName}({tCost:G29} Inf)={tFlags}" : $"{tName}={tFlags}");
            }
            if (failing.Count > 0)
                parts.Add($"OtherBlockedTreaties=[{string.Join("; ", failing)}]");
        }
        if (minor.MyPatronageStock.HasValue || minor.TotalPatronage.HasValue)
            parts.Add($"MyPatronageStock={DiplomacyNumbers.Amount(minor.MyPatronageStockExact,minor.MyPatronageStock,true)} (AllEmpiresPool={DiplomacyNumbers.Amount(minor.TotalPatronageExact,minor.TotalPatronage,true)}, Share={DiplomacyNumbers.Share(minor)})");
        if (act.Equals("rent_mercenary_army", StringComparison.OrdinalIgnoreCase) && minor.RentableArmies != null)
        {
            string rents = string.Join(", ", minor.RentableArmies.Take(4).Select(a =>
                $"{a.ArmyGuid}(CanRent={a.CanRentNow}, Flags={a.RentFailureFlags})"));
            if (rents.Length > 0) parts.Add($"Rentable=[{rents}]");
        }
        return " [Minor: " + string.Join(", ", parts) + "]";
    }

    internal static string FormatSurrenderTermsFailureEcho(Dictionary<string, string> p, EmpireCompleteHumanView view)
    {
        if (!int.TryParse(p.GetValueOrDefault("otherEmpireIndex"), out int otherIdx)) return string.Empty;
        var props = view.Diplomacy.SurrenderPropositions;
        int me = view.Meta.EmpireIndex;
        var matched = (props ?? new List<SurrenderPropositionDto>()).Where(s => s != null &&
            DiplomaticViewerRules.CanReadSurrender(me, s.WinnerEmpireIndex, s.LoserEmpireIndex, s.EmpireToFill, s.Status) &&
            (s.WinnerEmpireIndex == me ? s.LoserEmpireIndex : s.WinnerEmpireIndex) == otherIdx).ToList();
        if (LiveSocietyReadout.Current(view))
        {
            var choice=SurrenderSelection.Parse(p);
            var current=choice?.Current(view);
            if (current==null)
            {
                if (matched.Count > 1)
                {
                    string summary = string.Join("; ", matched.Select((s, i) =>
                        $"Slot {i + 1}/{matched.Count}: {EnginePanelInspector.SurrenderIdentity(s)}"));
                    return $" [SurrenderTerms: {matched.Count} simultaneous slots for E{otherIdx} ({summary}). Refresh diplomacy panel.]";
                }
                return " [Surrender terms unavailable. Refresh the current diplomacy panel.]";
            }
            string draft=SurrenderBalance.DraftStatus(view,current);
            string state=SurrenderSelection.Confirmed(view,current)?"complete":"unverified";
            string balance=SurrenderBalance.FormatBalanceEcho(current);
            string balPart=balance.Length>0?", "+balance:string.Empty;
            return $" [SurrenderTerms Status={current.Status}, E{current.WinnerEmpireIndex} vs E{current.LoserEmpireIndex}, " +
                $"included terms={state}, cost={current.OverallDemandCostExact?.ToString("G29") ?? "unknown"}{balPart}. {draft}]";
        }
        if (props == null || props.Count == 0) return $" [SurrenderTerms: no active surrender proposition with E{otherIdx} in the viewer snapshot]";
        if (matched.Count == 0) return string.Empty;
        if (matched.Count > 1)
        {
            string multiSummary = string.Join("; ", matched.Select((s, i) =>
            {
                string bal = SurrenderBalance.FormatBalanceEcho(s);
                return $"Slot {i + 1}/{matched.Count}: {EnginePanelInspector.SurrenderIdentity(s)}, OverallCost={s.OverallDemandCost:F0}, Included={s.IncludedDemandCost:F0}{(bal.Length > 0 ? ", " + bal : string.Empty)}";
            }));
            return $" [SurrenderTerms ({matched.Count} simultaneous slots): {multiSummary}]";
        }
        var prop = matched[0];
        string legacyBalance=SurrenderBalance.FormatBalanceEcho(prop);
        string legacyBalPart=legacyBalance.Length>0?", "+legacyBalance:string.Empty;
        return $" [SurrenderTerms: {EnginePanelInspector.SurrenderIdentity(prop)}, OverallCost={prop.OverallDemandCost:F0}, Included={prop.IncludedDemandCost:F0}{legacyBalPart}]";
    }

    internal static string FormatDepositFailureEcho(string act, Dictionary<string, string> p, EmpireCompleteHumanView view, ToolSessionContext? ctx)
    {
        if (act=="buyout_available_construction" && ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,19))
        {
            var reviewed=OutpostPurchase.Match(view,p,out var city);
            return reviewed!=null && PurchaseSite(view,city,reviewed.TileIndex)
                ? " "+DepositCurrencyReadout(view,reviewed,city,p.GetValueOrDefault("currency")) : "";
        }
        var parts = new List<string>(6);
        int depositIndex = int.TryParse(p.GetValueOrDefault("depositIndex"), out int di) ? di : -1;
        int tileIndex = int.TryParse(p.GetValueOrDefault("tileIndex"), out int ti) ? ti : -1;
        DepositDevelopmentOptionDto? option = null;
        SettlementCompleteState? owning = null;
        if (tileIndex >= 0)
        {
            option = FindDepositDevelopmentOption(view, tileIndex, out owning);
        }
        if (option == null && depositIndex >= 0)
        {
            foreach (var settlement in view.Settlements)
            {
                option = settlement.DepositDevelopmentOptions?.FirstOrDefault(o => o.DepositIndex == depositIndex);
                if (option != null) { owning = settlement; break; }
            }
        }
        if (option != null)
        {
            string diag = FormatDepositOptionDiagnostics(option);
            if (!string.IsNullOrEmpty(diag)) parts.Add(diag);
            if (owning != null) parts.Add($"Settlement={owning.SettlementGuid}({owning.Status})");
        }
        else if (tileIndex >= 0)
        {
            parts.Add("No Batch 2 deposit diagnostics for this tile (foreign/unclaimed deposit or Bridge without Batch 2 data)");
        }
        if (act.Equals("invest_resource_deposit", StringComparison.OrdinalIgnoreCase))
        {
            var affinity = view.EraAndCulture.AffinityStatus;
            string flags = affinity != null && affinity.TryGetValue("FailureFlags", out string? af) ? NormalizeFlagsEcho(af) : string.Empty;
            if (!string.IsNullOrEmpty(flags)) parts.Add($"MerchantAffinityFailureFlags={flags}");
            if (affinity != null && affinity.TryGetValue("CooldownTurns", out string? cd)) parts.Add($"CooldownTurns={cd}");
        }
        if (parts.Count == 0) return string.Empty;
        return " [Deposit: " + string.Join(", ", parts) + "]";
    }

    internal static string FormatTradeFailureEcho(string act, Dictionary<string, string> p, EmpireCompleteHumanView view)
    {
        if (!int.TryParse(p.GetValueOrDefault("otherEmpireIndex"), out int otherIdx)) return string.Empty;
        var relation = view.Diplomacy.MajorRelations.FirstOrDefault(r => r.OtherEmpireIndex == otherIdx);
        var minor = relation == null && DiplomaticViewerRules.KnowsMinor(view, otherIdx)
            ? view.Diplomacy.KnownMinorFactions?.FirstOrDefault(m => m.MinorEmpireIndex == otherIdx)
            : null;
        if (relation == null && minor == null) return string.Empty;
        var extTrade = relation != null ? relation.ExternalTrade : minor!.ExternalTrade;
        var parts = relation != null
            ? new List<string>(4) { $"Relation={relation.DiplomaticState}", $"Agreements=[{relation.ActiveAgreements}]" }
            : new List<string>(4) { $"MinorStatus={minor!.Status}", $"Permission=[{minor.CurrentPermission}]" };
        if (!string.IsNullOrWhiteSpace(extTrade?.TradeFailureFlags) &&
            !extTrade!.TradeFailureFlags.Equals("None", StringComparison.OrdinalIgnoreCase))
            parts.Add($"TradeFailureFlags={extTrade.TradeFailureFlags}");
        string resource = p.GetValueOrDefault("resourceType") ?? string.Empty;
        if (!string.IsNullOrEmpty(resource) && extTrade?.Offers != null)
        {
            var offer = extTrade.Offers.FirstOrDefault(o =>
                string.Equals(o.ResourceType, resource, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(OfficialEnglishLocalization.NormalizeInternalResourceId(o.ResourceName),
                    OfficialEnglishLocalization.NormalizeInternalResourceId(resource), StringComparison.OrdinalIgnoreCase));
            if (offer != null)
                parts.Add($"Offer(Avail={offer.AvailableCount}, Bought={offer.PurchasedCount}, IncreaseFlags={offer.IncreaseTradeFailures}, UnitCost={DiplomacyNumbers.UnitPrice(offer)})");
        }
        return " [Trade: " + string.Join(", ", parts) + "]";
    }

    internal static string FormatBattleFailureFallbackEcho(string act, Dictionary<string, string> p, EmpireCompleteHumanView view)
    {
        if (!ulong.TryParse(p.GetValueOrDefault("battleGuid"), out ulong battleGuid)) return string.Empty;
        if (act.Equals("manage_siege", StringComparison.OrdinalIgnoreCase))
        {
            var siege = view.Military.ActiveSieges?.FirstOrDefault(s =>
                (s.BattleGuid == battleGuid || s.SiegeGuid == battleGuid) &&
                !EnginePanelInspector.IsBridgeV063ZombieSiege(s, view));
            if (siege == null)
                return " [Siege: no longer active in the fresh viewer snapshot — it was resolved/lifted; no further command needed]";
            var decision = EnginePanelInspector.EvaluateLiveSiegeDecision(siege, view);
            return $" [Siege: State={siege.SiegeState}, Role={siege.ViewerRole}, CanAssault={siege.CanLaunchAssault}, CanSortie={siege.CanLaunchSortie}, Works={siege.SiegeWorksStock:F0}/{siege.SiegeWorksMax:F0}, EngineFailureFlags={siege.SiegeEngineFailureFlags}, AllowedSiege=[{string.Join("|", decision.AllowedSiegeCommands)}]]";
        }
        var battle = view.Military.ActiveBattles.FirstOrDefault(b => b.BattleGuid == battleGuid);
        if (battle == null)
            return " [Battle: no longer active in the fresh viewer snapshot — it may have resolved/closed mid-turn; no further command needed]";
        var eval = EnginePanelInspector.EvaluateLiveBattleDecision(battle, view.Meta.EmpireIndex, siegeCommandAvailable: true);
        return " [" + BattleActionPolicy.FormatEcho(eval, battle) + "]";
    }

    // =========================================================================================
    // Affinity echo (mode/budget/cooldown) used by the use_affinity failure branch
    // =========================================================================================

    internal static string FormatAffinityStateEcho(GameActionCommandDto cmd, EmpireCompleteHumanView view, ToolSessionContext? ctx)
    {
        if (LiveSocietyReadout.Current(view))
        {
            var target=AffinityChoices.Selected(view,cmd.Parameters.GetValueOrDefault("ability")??"",cmd.Parameters);
            return target!=null?" [AffinityState "+AffinityChoicePanel.Describe(view,target)+"]":
                " [Refresh view_panel(tab=\"cultures\") to check your current targets.]";
        }
        var affinity = view.EraAndCulture.AffinityStatus;
        if (affinity == null || affinity.Count == 0) return string.Empty;
        string[] usefulKeys =
        {
            "Orientation", "Ability", "IsToggledOn", "ModeState", "ActiveTurnsRemaining",
            "MinActiveLockTurns", "MinActiveLockDuration", "CooldownTurns", "CooldownDuration",
            "FailureFlags", "InfluenceCost", "MoneyCost", "CityEligibility", "PostDeactivationCooldown"
        };
        var parts = new List<string>(8);
        foreach (string key in usefulKeys)
        {
            if (!affinity.TryGetValue(key, out string? value) || string.IsNullOrWhiteSpace(value)) continue;
            if (value.StartsWith("Amplitude.", StringComparison.Ordinal)) continue;
            string display = key == "CityEligibility" && value.Length > 120 ? value[..117] + "..." : value;
            parts.Add($"{key}={display}");
        }
        if (!affinity.ContainsKey("ModeState") &&
            affinity.TryGetValue("IsToggledOn", out string? toggled))
        {
            parts.Add($"ModeState={(string.Equals(toggled, "True", StringComparison.OrdinalIgnoreCase) ? "ON" : "OFF")}");
        }
        if (parts.Count == 0) return string.Empty;
        return " [AffinityState: " + string.Join(", ", parts) + "]";
    }

    // =========================================================================================
    // Separated enum flag decoders (MR-22: fixes MR21 P1-1 cross-enum collision on bit 131072)
    // =========================================================================================

    /// <summary>
    /// Raw-verified <c>DiplomaticActionFailureFlags</c> (<c>10e_mr20_21_enums.txt</c>,
    /// <c>10k_enums_flags.txt</c>). Bit <c>131072</c> is strictly <c>CannotAffordMoralCost</c>
    /// in this enum — NEVER <c>Simulation.FailureFlags.MinorEmpireNotValidState</c>.
    /// </summary>
    private static readonly (ulong Bit, string Name, string Meaning)[] HighBitDiplomaticActionFlags =
    {
        (4096UL, "BetterPropositionPossible", "native validator indicates a better proposition is possible — add demands, territories, or vassalization"),
        (8192UL, "WrongOnGoingSurrenderState", "another surrender proposition is already ongoing; resolve or refresh it first"),
        (16384UL, "WrongForceOtherToSurrenderState", "forced-surrender state blocks this action; inspect active surrender propositions"),
        (32768UL, "WrongSurrenderToOtherState", "voluntary surrender editor state blocks this action; open, submit, or cancel the draft"),
        (131072UL, "CannotAffordMoralCost", "cannot afford the War Support (Moral) cost for this diplomatic action"),
        (33554432UL, "BelowFormalWarMoralThreshold", "War Support below formal war threshold"),
        (1073741824UL, "BelowSurpriseWarMoralThreshold", "War Support below surprise war threshold"),
        (34359738368UL, "UseFormalWarInstead", "formal war is already legal; use DeclareFormalWar"),
        (68719476736UL, "PendingInternationalCrisis", "pending International Congress crisis blocks this action"),
        (1099511627776UL, "WrongMoralForceOtherToSurrender", "force surrender requires other Moral == 0 and viewer Moral > 0"),
        (562949953421312UL, "InvalidGiftProposition", "gift proposition is invalid or stale; refresh diplomacy draft")
    };

    /// <summary>
    /// Separate raw-verified <c>Simulation.FailureFlags</c> decoder scoped strictly to <c>minor_*</c>
    /// actions (<c>10k_enums_flags.txt</c>, <c>10e_mr20_21_dfa_minors.il.txt</c>). Never decoded on
    /// diplomatic/gift/surrender actions. Bit <c>4096 = SettlementIsCapital</c> is emitted only by
    /// <c>CanLiberateSettlement</c> (not patronize/treaty), and non-minor bits <c>16384</c>
    /// (<c>SameEmpire</c>), <c>33554432</c> (<c>ResourceNotDiscovered</c>), and <c>1073741824</c>
    /// (<c>ReligionCannotBeRenamed</c>) are intentionally excluded from <c>minor_*</c> hints.
    /// </summary>
    private static readonly (ulong Bit, string Name, string Meaning)[] MinorActionFailureFlags =
    {
        (8192UL, "NotInContactWithMinor", "viewer is not currently in contact with this minor faction (FillPatronizeMinorEmpireFailures)"),
        (32768UL, "TargetNotMinorEmpire", "target empire is not a minor faction (FillEnactMinorEmpireTreatyFailures / FillPatronizeMinorEmpireFailures)"),
        (131072UL, "MinorEmpireNotValidState", "minor faction is not in a valid state for this action (e.g., declined, eliminated, or unmet)")
    };

    /// <summary>
    /// Extended <c>Simulation.FailureFlags</c> echo table for <c>minor_*</c> actions verified verbatim against
    /// <c>SR15</c> IL §2 (<c>FillEnactMinorEmpireTreatyFailures</c> / <c>FillPatronizeMinorEmpireFailures</c>) and
    /// <c>SR01_era0_1_curiosity_outpost.il.txt:11-72</c>. Excludes numeric bit <c>68719476736</c> so
    /// <see cref="DecodeSimulationFailureFlags"/> stays disjoint from <c>DiplomaticActionFailureFlags</c>.
    /// </summary>
    private static readonly (ulong Bit, string Name, string Meaning)[] MinorActionEchoFailureFlags =
    {
        (2UL, "ActionProhibited", "patron empire is dead or prohibited from acting on this minor faction"),
        (8UL, "NotAMajorEmpire", "patron empire is missing or not a major empire"),
        (8192UL, "NotInContactWithMinor", "viewer is not currently in contact with this minor faction (FillPatronizeMinorEmpireFailures)"),
        (32768UL, "TargetNotMinorEmpire", "target empire is not a minor faction (FillEnactMinorEmpireTreatyFailures / FillPatronizeMinorEmpireFailures)"),
        (65536UL, "MinorFactionInDecline", "minor faction is in decline and rejects patronage/treaties"),
        (131072UL, "MinorEmpireNotValidState", "minor faction is not in a valid state for this action (e.g., declined, eliminated, or unmet)"),
        (524288UL, "MinorCrisisFromSourceEmpire", "crisis/rebel minor faction originated from this empire and cannot be patronized or treated with"),
        (1048576UL, "MinorPatronizationNotHighEnough", "patronage tier is too low for this minor treaty"),
        (2097152UL, "NoCity", "minor faction has no city settlement (city-less or not yet settled; combat-only)"),
        (2147483648UL, "NotVisible", "none of the minor faction's settlements are explored by the viewer"),
        (281474976710656UL, "LockedByEra", "Era 0 Neolithic empires cannot enact minor faction treaties"),
        (1125899906842624UL, "InvolvedInBattleWithEmpire", "viewer is currently in an active battle against this minor faction"),
        (288230376151711744UL, "CannotAssimilateMinorUnderSiege", "minor faction city is currently under siege and cannot be assimilated")
    };

    private static bool ContainsNamedToken(string? text, string targetName)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        foreach (string rawToken in text.Split(DiplomaticFlagTokenSeparators, StringSplitOptions.RemoveEmptyEntries))
        {
            int sep = rawToken.LastIndexOfAny(new[] { ':', '=' });
            string token = sep >= 0 ? rawToken[(sep + 1)..] : rawToken;
            if (string.Equals(token, targetName, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    private static readonly char[] DiplomaticFlagTokenSeparators = { ',', '|', ';', ' ', '\t', '\r', '\n', '[', ']', '(', ')' };

    private static bool IsMinorFailureAction(string? actionType)
    {
        if (string.IsNullOrWhiteSpace(actionType)) return false;
        return actionType.Trim().ToLowerInvariant() is
            "patronize_minor" or
            "set_patronage_levels" or
            "minor_treaty" or
            "rent_mercenary_army" or
            "give_camp_to_minor";
    }

    private static bool IsDiplomaticFailureAction(string? actionType)
    {
        if (string.IsNullOrWhiteSpace(actionType)) return false;
        return actionType.Trim().ToLowerInvariant() is
            "diplomatic_action" or
            "configure_gift" or
            "configure_surrender_terms";
    }

    internal static IReadOnlyList<string> DecodeHighBitDiplomaticActionFlags(ulong mask) =>
        DecodeFlagsFromTable(mask, HighBitDiplomaticActionFlags);

    internal static IReadOnlyList<string> DecodeSimulationFailureFlags(ulong mask) =>
        DecodeFlagsFromTable(mask, MinorActionFailureFlags);

    internal static IReadOnlyList<string> DecodeMinorActionEchoFlags(ulong mask) =>
        DecodeFlagsFromTable(mask, MinorActionEchoFailureFlags);

    private static IReadOnlyList<string> DecodeFlagsFromTable(
        ulong mask,
        (ulong Bit, string Name, string Meaning)[] table)
    {
        var names = new List<string>(table.Length);
        foreach (var entry in table)
        {
            if ((mask & entry.Bit) != 0UL)
                names.Add(entry.Name);
        }
        return names;
    }

    internal static string FormatHighBitDiplomaticActionFlagsEcho(
        GameActionCommandDto? cmd,
        EmpireCompleteHumanView? view,
        string? rawMsg = null,
        GameActionResultDto? bridgeResult = null)
    {
        if (!IsDiplomaticFailureAction(cmd?.ActionType)) return string.Empty;
        ulong matched = 0UL;
        if (bridgeResult?.EngineFailureFlags != null)
        {
            foreach (string flag in bridgeResult.EngineFailureFlags)
                matched |= ParseBitmaskFlags(flag, allowBareNumeric: true, HighBitDiplomaticActionFlags, isMinorEnum: false);
        }
        if (cmd!.ActionType!.Equals("diplomatic_action", StringComparison.OrdinalIgnoreCase) &&
            view?.Diplomacy?.MajorRelations != null &&
            cmd.Parameters != null &&
            int.TryParse(cmd.Parameters.GetValueOrDefault("otherEmpireIndex"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int otherIdx) &&
            otherIdx >= 0 && (view.Meta == null || otherIdx != view.Meta.EmpireIndex))
        {
            var rel = view.Diplomacy.MajorRelations.FirstOrDefault(r => r != null && r.OtherEmpireIndex == otherIdx);
            string action = cmd.Parameters.GetValueOrDefault("action") ?? string.Empty;
            var opt = rel?.AvailableActions?.FirstOrDefault(a =>
                a != null && string.Equals(a.Action, action, StringComparison.OrdinalIgnoreCase));
            if (opt != null)
                matched |= ParseBitmaskFlags(opt.FailureFlags, allowBareNumeric: true, HighBitDiplomaticActionFlags, isMinorEnum: false);
        }
        if (!string.IsNullOrWhiteSpace(rawMsg))
            matched |= ParseBitmaskFlags(rawMsg, allowBareNumeric: false, HighBitDiplomaticActionFlags, isMinorEnum: false);
        return FormatDecodedFlagsEcho("DiplomaticFlags", matched, HighBitDiplomaticActionFlags);
    }

    internal static string FormatMinorActionFailureFlagsEcho(
        GameActionCommandDto? cmd,
        EmpireCompleteHumanView? view,
        string? rawMsg = null,
        GameActionResultDto? bridgeResult = null)
    {
        if (!IsMinorFailureAction(cmd?.ActionType)) return string.Empty;
        ulong matched = 0UL;
        bool namedInfluenceShortage = false;
        if (bridgeResult?.EngineFailureFlags != null)
        {
            foreach (string flag in bridgeResult.EngineFailureFlags)
            {
                matched |= ParseBitmaskFlags(flag, allowBareNumeric: true, MinorActionEchoFailureFlags, isMinorEnum: true);
                if (ContainsNamedToken(flag, "NotEnoughInfluence")) namedInfluenceShortage = true;
            }
        }
        if (view?.Diplomacy?.KnownMinorFactions != null &&
            cmd?.Parameters != null &&
            int.TryParse(cmd.Parameters.GetValueOrDefault("minorEmpireIndex"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int minorIdx))
        {
            var minor = view.Diplomacy.KnownMinorFactions.FirstOrDefault(m => m != null && m.MinorEmpireIndex == minorIdx);
            if (minor != null)
            {
                string act = cmd.ActionType!.Trim().ToLowerInvariant();
                if (act is "patronize_minor" or "set_patronage_levels")
                    matched |= ParseBitmaskFlags(minor.PatronizeFailures, allowBareNumeric: true, MinorActionEchoFailureFlags, isMinorEnum: true);
                else if (act == "minor_treaty" && minor.EnactTreatyFailures != null)
                {
                    string reqTreaty = (cmd.Parameters.GetValueOrDefault("treaty") ?? string.Empty).Trim();
                    foreach (string raw in minor.EnactTreatyFailures)
                    {
                        if (string.IsNullOrWhiteSpace(raw)) continue;
                        int eq = raw.IndexOf('=');
                        if (eq > 0 && raw[..eq].Equals(reqTreaty, StringComparison.OrdinalIgnoreCase))
                        {
                            string flagsText = raw[(eq + 1)..];
                            matched |= ParseBitmaskFlags(flagsText, allowBareNumeric: true, MinorActionEchoFailureFlags, isMinorEnum: true);
                            if (ContainsNamedToken(flagsText, "NotEnoughInfluence")) namedInfluenceShortage = true;
                            break;
                        }
                    }
                }
            }
        }
        if (!string.IsNullOrWhiteSpace(rawMsg))
        {
            matched |= ParseBitmaskFlags(rawMsg, allowBareNumeric: false, MinorActionEchoFailureFlags, isMinorEnum: true);
            if (ContainsNamedToken(rawMsg, "NotEnoughInfluence")) namedInfluenceShortage = true;
        }
        if (matched == 0UL && !namedInfluenceShortage) return string.Empty;
        var decoded = new List<string>(MinorActionEchoFailureFlags.Length + 1);
        foreach (var entry in MinorActionEchoFailureFlags)
        {
            if ((matched & entry.Bit) != 0UL)
                decoded.Add($"{entry.Name}({entry.Bit}): {entry.Meaning}");
        }
        if (namedInfluenceShortage)
            decoded.Add("NotEnoughInfluence(68719476736): viewer lacks sufficient Influence for this minor treaty");
        return $" [SimulationFailureFlags: {string.Join("; ", decoded)}]";
    }

    private static string FormatDecodedFlagsEcho(
        string label,
        ulong matched,
        (ulong Bit, string Name, string Meaning)[] table)
    {
        if (matched == 0UL) return string.Empty;
        var decoded = new List<string>(table.Length);
        foreach (var entry in table)
        {
            if ((matched & entry.Bit) != 0UL)
                decoded.Add($"{entry.Name}({entry.Bit}): {entry.Meaning}");
        }
        return $" [{label}: {string.Join("; ", decoded)}]";
    }

    private static ulong ParseBitmaskFlags(
        string? text,
        bool allowBareNumeric,
        (ulong Bit, string Name, string Meaning)[] table,
        bool isMinorEnum)
    {
        if (string.IsNullOrWhiteSpace(text)) return 0UL;
        ulong matched = 0UL;
        string trimmed = text.Trim();
        if (allowBareNumeric &&
            ulong.TryParse(trimmed, NumberStyles.None, CultureInfo.InvariantCulture, out ulong wholeMask))
            return MatchKnownFlags(wholeMask, table);
        foreach (string rawToken in trimmed.Split(DiplomaticFlagTokenSeparators, StringSplitOptions.RemoveEmptyEntries))
        {
            string token = rawToken;
            bool hasFlagKeyPrefix = false;
            int sep = token.LastIndexOfAny(new[] { ':', '=' });
            if (sep >= 0)
            {
                string key = token[..sep];
                bool keyMatchesOtherEnum = isMinorEnum
                    ? key.Contains("diplomatic", StringComparison.OrdinalIgnoreCase)
                    : key.Contains("simulation", StringComparison.OrdinalIgnoreCase) ||
                      key.Contains("minor", StringComparison.OrdinalIgnoreCase);
                hasFlagKeyPrefix = !keyMatchesOtherEnum && (
                    key.Contains("flag", StringComparison.OrdinalIgnoreCase) ||
                    key.Contains("failure", StringComparison.OrdinalIgnoreCase) ||
                    (isMinorEnum
                        ? key.Contains("simulation", StringComparison.OrdinalIgnoreCase) || key.Contains("minor", StringComparison.OrdinalIgnoreCase)
                        : key.Contains("diplomatic", StringComparison.OrdinalIgnoreCase)));
                token = token[(sep + 1)..];
                if (keyMatchesOtherEnum) continue;
            }
            if ((allowBareNumeric || hasFlagKeyPrefix) &&
                ulong.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out ulong num))
            {
                matched |= MatchKnownFlags(num, table);
                continue;
            }
            foreach (var entry in table)
            {
                if (string.Equals(token, entry.Name, StringComparison.OrdinalIgnoreCase))
                    matched |= entry.Bit;
            }
        }
        return matched;
    }

    private static ulong MatchKnownFlags(
        ulong mask,
        (ulong Bit, string Name, string Meaning)[] table)
    {
        ulong matched = 0UL;
        foreach (var entry in table)
        {
            if ((mask & entry.Bit) != 0UL)
                matched |= entry.Bit;
        }
        return matched;
    }
}
