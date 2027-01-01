using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator.Tools;

/// <summary>
/// R21 (P1-C1): Viewer-safe live failure-echo formatters for Diplomacy/Grievance/Consulate/Leverage/
/// Demilitarization/Congress, Narrative/Osmosis events, Air/Artillery/Nuclear/Missile strikes,
/// Tactical battle orders, Ransack, Covert agent operations, and Battle reinforcement/join orders.
/// Reads strictly from the viewer's own <see cref="EmpireCompleteHumanView"/> snapshot.
/// </summary>
public sealed partial class SimulationOrderToolHandler
{
    internal static string FormatGrievanceFailureEcho(string act, Dictionary<string, string> p, EmpireCompleteHumanView view)
    {
        if (view?.Diplomacy == null) return string.Empty;
        if (!int.TryParse(p.GetValueOrDefault("otherEmpireIndex"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int otherIdx) ||
            !DiplomaticViewerRules.KnowsMajor(view.Meta, otherIdx))
            return string.Empty;

        var rel = view.Diplomacy.MajorRelations?.FirstOrDefault(r => r != null && r.OtherEmpireIndex == otherIdx);
        if (rel == null) return string.Empty;

        string requestedAction = (p.GetValueOrDefault("action") ?? string.Empty).Trim();
        var parts = new List<string>(6)
        {
            $"Partner=E{otherIdx}",
            $"State={rel.DiplomaticState}"
        };
        if (act.Equals("grievance_action", StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(p.GetValueOrDefault("grievanceIndex"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int gIdx))
        {
            var opp = rel.GrievanceOpportunities?.FirstOrDefault(o =>
                o != null && o.GrievanceIndex == gIdx &&
                (string.IsNullOrEmpty(requestedAction) || string.Equals(o.Action, requestedAction, StringComparison.OrdinalIgnoreCase)));
            if (opp != null)
            {
                parts.Add($"Grievance#{gIdx}({opp.GrievanceType}, Action={opp.Action}, Available={opp.IsAvailable}, Flags={NormalizeFlagsEcho(opp.FailureFlags)})");
            }
            else
            {
                var row = view.Diplomacy.Grievances?.FirstOrDefault(g =>
                    g != null && g.Index == gIdx &&
                    g.AggrievedEmpireIndex == view.Meta.EmpireIndex && g.OffenderEmpireIndex == otherIdx);
                parts.Add(row == null
                    ? $"Grievance#{gIdx}=not found in viewer embassy (refresh diplomacy)"
                    : $"Grievance#{gIdx}({row.GrievanceType}, Status={row.Status}, Renounced={row.Renounced}, Overrided={row.OverridedByDemand})");
            }
        }
        else
        {
            var opps = (rel.GrievanceOpportunities ?? new List<GrievanceOpportunityDto>())
                .Where(o => o != null && (string.IsNullOrEmpty(requestedAction) ||
                    string.Equals(o.Action, requestedAction, StringComparison.OrdinalIgnoreCase)))
                .ToList();
            int availCount = opps.Count(o => o.IsAvailable);
            parts.Add($"BatchAction={(string.IsNullOrEmpty(requestedAction) ? "unspecified" : requestedAction)}");
            parts.Add($"MatchingOpportunities={opps.Count}(Available={availCount})");
            var flags = opps.Select(o => NormalizeFlagsEcho(o.FailureFlags))
                .Where(f => !string.IsNullOrEmpty(f))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(4)
                .ToList();
            if (flags.Count > 0) parts.Add($"Flags=[{string.Join("; ", flags)}]");
        }
        return " [Grievance: " + string.Join(", ", parts) + "]";
    }

    internal static string FormatConsulateAgreementFailureEcho(Dictionary<string, string> p, EmpireCompleteHumanView view)
    {
        if (view?.Diplomacy == null) return string.Empty;
        if (!int.TryParse(p.GetValueOrDefault("otherEmpireIndex"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int otherIdx) ||
            !DiplomaticViewerRules.KnowsMajor(view.Meta, otherIdx))
            return string.Empty;

        var rel = view.Diplomacy.MajorRelations?.FirstOrDefault(r => r != null && r.OtherEmpireIndex == otherIdx);
        if (rel == null) return string.Empty;

        string agreement = (p.GetValueOrDefault("agreement") ?? string.Empty).Trim();
        string action = (p.GetValueOrDefault("action") ?? string.Empty).Trim();
        var parts = new List<string>(6)
        {
            $"Partner=E{otherIdx}",
            $"State={rel.DiplomaticState}",
            $"ViewerHasConsulate={view.Diplomacy.HasConsulate}"
        };
        var opt = rel.ConsulateOptions?.FirstOrDefault(o =>
            o != null &&
            string.Equals(o.Agreement, agreement, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(o.Action, action, StringComparison.OrdinalIgnoreCase));
        if (opt != null)
            parts.Add($"Option={opt.Agreement}:{opt.Action}(Flags={NormalizeFlagsEcho(opt.Flags)})");
        else if (agreement.Length > 0 || action.Length > 0)
            parts.Add($"Requested={agreement}:{action}(not listed in live ConsulateOptions)");
        if (rel.PendingConsulateProposition != null &&
            !string.Equals(rel.PendingConsulateProposition.Status, "None", StringComparison.OrdinalIgnoreCase))
            parts.Add($"Pending={rel.PendingConsulateProposition.AgreementType}:{rel.PendingConsulateProposition.Status}");
        if (rel.ConsulateOrderProposeInfluence.HasValue)
            parts.Add($"ProposeInfluence={rel.ConsulateOrderProposeInfluence.Value:G29}");
        parts.Add($"InfluenceStock={BalanceReading.Influence(view.Economy)?.ToString("G29", CultureInfo.InvariantCulture) ?? "unknown"}");
        return " [Consulate: " + string.Join(", ", parts) + "]";
    }

    internal static string FormatLeverageFailureEcho(Dictionary<string, string> p, EmpireCompleteHumanView view)
    {
        if (view?.Diplomacy == null) return string.Empty;
        if (!int.TryParse(p.GetValueOrDefault("otherEmpireIndex"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int otherIdx) ||
            !DiplomaticViewerRules.KnowsMajor(view.Meta, otherIdx))
            return string.Empty;

        var rel = view.Diplomacy.MajorRelations?.FirstOrDefault(r => r != null && r.OtherEmpireIndex == otherIdx);
        if (rel == null) return string.Empty;

        string action = (p.GetValueOrDefault("action") ?? string.Empty).Trim();
        var parts = new List<string>(6)
        {
            $"Partner=E{otherIdx}",
            $"MyLeverageStock={DiplomacyNumbers.Amount(rel.MyLeverageStockExact, rel.MyLeverageStock)}",
            $"UsedThisTurn={rel.LeverageUsedThisTurn?.ToString() ?? "unknown"}"
        };
        var row = rel.LeverageActions?.FirstOrDefault(a =>
            a != null && string.Equals(a.Name, action, StringComparison.OrdinalIgnoreCase));
        if (row != null)
        {
            parts.Add($"Action={row.Name}(Available={row.IsAvailable}, Cost={DiplomacyNumbers.Amount(row.LeveragePointCostExact, row.LeveragePointCost)}, Flags={NormalizeFlagsEcho(row.FailureFlags)})");
            if (row.LastUsedTurn >= 0) parts.Add($"LastUsedTurn=T{row.LastUsedTurn}");
        }
        else if (action.Length > 0)
        {
            parts.Add($"Action={action}(not found in live LeverageActions)");
        }
        return " [Leverage: " + string.Join(", ", parts) + "]";
    }

    internal static string FormatDemilitarizeFailureEcho(Dictionary<string, string> p, EmpireCompleteHumanView view)
    {
        if (view?.Diplomacy == null) return string.Empty;
        var demil = view.Diplomacy.Demilitarization;
        var parts = new List<string>(6);
        if (int.TryParse(p.GetValueOrDefault("territoryIndex"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int terrIdx) && terrIdx >= 0)
        {
            parts.Add($"Territory=#{terrIdx}");
            if (demil?.TerritoryFlags != null && demil.TerritoryFlags.TryGetValue(terrIdx, out string? tFlags) && !string.IsNullOrWhiteSpace(tFlags))
                parts.Add($"TerritoryFlags={NormalizeFlagsEcho(tFlags)}");
        }
        if (demil == null)
        {
            parts.Add("DemilitarizationState=unavailable (Diplomacy expansion or Consulate ability inactive)");
        }
        else
        {
            string gFlags = NormalizeFlagsEcho(demil.Flags);
            if (!string.IsNullOrEmpty(gFlags)) parts.Add($"GlobalFlags={gFlags}");
            if (demil.Cooldown.HasValue) parts.Add($"Cooldown={demil.Cooldown.Value}");
            if (demil.ActiveTerritory.HasValue && demil.ActiveTerritory.Value >= 0) parts.Add($"ActiveTerritory=#{demil.ActiveTerritory.Value}");
            parts.Add($"EligibleCount={(demil.Eligible != null ? demil.Eligible.Count.ToString(CultureInfo.InvariantCulture) : "unknown")}");
        }
        return " [Demilitarize: " + string.Join(", ", parts) + "]";
    }

    internal static string FormatCongressFailureEcho(string act, Dictionary<string, string> p, EmpireCompleteHumanView view)
    {
        var congress = view?.Diplomacy?.InternationalCongress;
        if (congress == null) return " [Congress: InternationalCongress state unavailable in viewer snapshot]";
        var parts = new List<string>(6)
        {
            $"CivicUnlocked={congress.IsCivicVoteUnlocked}",
            $"AnyActiveCivic={congress.AnyActiveCivicVote}",
            $"CrisisUnlocked={congress.IsCrisisVoteUnlocked}",
            $"ActiveCrises={congress.ActiveCrisisVotesCount}"
        };
        if (act.Equals("start_civic_vote", StringComparison.OrdinalIgnoreCase))
        {
            string civic = (p.GetValueOrDefault("civicName") ?? string.Empty).Trim();
            var opt = congress.Options?.FirstOrDefault(o =>
                o != null && string.Equals(o.Action, "start_civic_vote", StringComparison.OrdinalIgnoreCase) &&
                string.Equals(o.Definition, civic, StringComparison.OrdinalIgnoreCase));
            parts.Add(opt != null
                ? $"Civic={opt.Definition}(Flags={NormalizeFlagsEcho(opt.Flags)})"
                : $"Civic={civic}(not listed in live Congress options; Proposable={congress.NumberOfProposableCivics})");
        }
        else
        {
            string reqAct = (p.GetValueOrDefault("action") ?? string.Empty).Trim();
            var matching = (congress.Options ?? new List<CongressOptionDto>())
                .Where(o => o != null && string.Equals(o.Action, reqAct, StringComparison.OrdinalIgnoreCase))
                .Take(3)
                .ToList();
            if (matching.Count > 0)
            {
                parts.Add("MatchingOptions=[" + string.Join("; ", matching.Select(o =>
                    $"{o.Action}(Choice={o.Choice}, Flags={NormalizeFlagsEcho(o.Flags)}, CanBuy={o.CanBuy?.ToString() ?? "n/a"})")) + "]");
            }
            else if (reqAct.Length > 0)
            {
                parts.Add($"Action={reqAct}(not present in live Congress options)");
            }
        }
        return " [Congress: " + string.Join(", ", parts) + "]";
    }

    internal static string FormatNarrativeEventFailureEcho(Dictionary<string, string> p, EmpireCompleteHumanView view)
    {
        if (view?.EventsAndNotifications == null) return string.Empty;
        if (!ulong.TryParse(p.GetValueOrDefault("eventGuid"), NumberStyles.None, CultureInfo.InvariantCulture, out ulong evGuid) || evGuid == 0UL)
            return string.Empty;
        var ev = view.EventsAndNotifications.PendingNarrativeEvents?.FirstOrDefault(e => e != null && e.EventGuid == evGuid);
        if (ev == null)
            return $" [NarrativeEvent: `{evGuid}` is no longer pending in the fresh viewer snapshot (already resolved or expired)]";
        var parts = new List<string>(5)
        {
            $"Event={ev.DefinitionName}({evGuid})",
            $"Choices={(ev.Choices != null ? ev.Choices.Count.ToString(CultureInfo.InvariantCulture) : "unknown")}"
        };
        if (int.TryParse(p.GetValueOrDefault("choiceIndex"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int chIdx))
        {
            var ch = ev.Choices?.FirstOrDefault(c => c != null && c.ChoiceIndex == chIdx);
            if (ch != null)
                parts.Add($"Choice[{chIdx}](Available={ch.IsAvailable}, Flags={NormalizeFlagsEcho(ch.FailureFlags)})");
            else
                parts.Add($"Choice[{chIdx}]=not found");
        }
        return " [NarrativeEvent: " + string.Join(", ", parts) + "]";
    }

    private static string FirstNonBlankParam(Dictionary<string, string> p, params string[] keys)
    {
        foreach (string key in keys)
            if (p.TryGetValue(key, out string? raw) && !string.IsNullOrWhiteSpace(raw))
                return raw.Trim();
        return string.Empty;
    }

    internal static string FormatOsmosisEventFailureEcho(Dictionary<string, string> p, EmpireCompleteHumanView view)
    {
        if (view == null) return string.Empty;
        var events = view.CultureAndCivics?.ActiveOsmosisEvents;
        if (events == null) return string.Empty;
        string playerEventId = FirstNonBlankParam(p, "playerEventId", "osmosisEventId", "eventId");
        CulturalOsmosisDto? ev = null;
        if (playerEventId.Length > 0)
            ev = events.FirstOrDefault(e => e != null && string.Equals(e.PlayerEventId, playerEventId, StringComparison.Ordinal));
        if (ev == null && int.TryParse(p.GetValueOrDefault("eventIndex"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int idx))
            ev = events.FirstOrDefault(e => e != null && e.PoolAllocationIndex == idx) ?? (idx >= 0 && idx < events.Count ? events[idx] : null);
        if (ev == null)
            return " [OsmosisEvent: event is no longer active in the fresh viewer snapshot — refresh view_panel(tab=\"events\")]";

        string decision = (p.GetValueOrDefault("decision") ?? string.Empty).Trim();
        bool discard = decision.Equals("discard", StringComparison.OrdinalIgnoreCase);
        var parts = new List<string>(6)
        {
            $"Type={ev.OsmosisType}",
            $"Item={ev.ItemName}",
            $"Decision={(discard ? "discard" : "purchase")}",
            $"OrderValid={(discard ? ev.DiscardOrderValid : ev.PurchaseOrderValid)?.ToString() ?? "unknown"}"
        };
        string flags = NormalizeFlagsEcho(discard ? ev.DiscardFailureFlags : ev.AcceptFailureFlags);
        if (!string.IsNullOrEmpty(flags)) parts.Add($"FailureFlags={flags}");
        parts.Add($"Treasury={BalanceReading.Money(view.Economy)?.ToString("G29", CultureInfo.InvariantCulture) ?? "unknown"}");
        parts.Add($"Influence={BalanceReading.Influence(view.Economy)?.ToString("G29", CultureInfo.InvariantCulture) ?? "unknown"}");
        return " [OsmosisEvent: " + string.Join(", ", parts) + "]";
    }

    internal static string FormatSquadronStrikeFailureEcho(string act, Dictionary<string, string> p, EmpireCompleteHumanView view)
    {
        if (view == null || view.Military?.OwnSquadrons == null) return string.Empty;
        if (!ulong.TryParse(p.GetValueOrDefault("squadronGuid"), NumberStyles.None, CultureInfo.InvariantCulture, out ulong sqGuid) || sqGuid == 0UL)
            return string.Empty;
        var sq = view.Military.OwnSquadrons.FirstOrDefault(s => s != null && s.SquadronGuid == sqGuid);
        if (sq == null)
            return $" [Squadron: `{sqGuid}` is not in your live OwnSquadrons roster (destroyed/merged — refresh military panel)]";

        int worldW = Math.Max(1, view.Meta.WorldWidth);
        var parts = new List<string>(8)
        {
            $"Squadron={sq.SquadronGuid}",
            $"Pos=({sq.Column},{sq.Row})",
            $"State={sq.SquadronState}",
            $"Units={sq.UnitCount}",
            $"LockedByBattle={sq.IsLockedByBattle}",
            $"LockedByAirStrike={sq.IsLockedByAirStrike}"
        };
        bool isNuclear = string.Equals(act, "nuclear_strike", StringComparison.OrdinalIgnoreCase);
        bool hasTile = false;
        int targetX = 0, targetY = 0;
        if (sq.AttackRange.HasValue) parts.Add($"Range={sq.AttackRange.Value:0.#}");
        if (int.TryParse(p.GetValueOrDefault("tileIndex"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int tile) && tile >= 0)
        {
            hasTile = true;
            targetX = tile % worldW;
            targetY = tile / worldW;
            int dist = LiveMapDatabase.EstimateWrappedHexDistance(sq.Column, sq.Row, targetX, targetY, worldW, view.Meta.WorldWrap);
            parts.Add($"Target=({targetX},{targetY}) Dist={dist}");
            if (isNuclear)
            {
                var liveHex = view.Map?.ExploredHexTiles?.FirstOrDefault(h => h != null && h.TileIndex == tile && h.VisibilityState == "LiveVisible");
                parts.Add(liveHex == null
                    ? "TargetHex=not LiveVisible"
                    : string.IsNullOrWhiteSpace(liveHex.DistrictName)
                        ? "TargetHex=LiveVisible(no district observed)"
                        : $"TargetHex=LiveVisible(District={liveHex.DistrictName})");
            }
        }
        if (ulong.TryParse(p.GetValueOrDefault("unitGuid"), NumberStyles.None, CultureInfo.InvariantCulture, out ulong uGuid) && uGuid != 0UL)
        {
            var unit = sq.Units?.FirstOrDefault(u => u != null && u.UnitGuid == uGuid);
            parts.Add(unit == null
                ? $"Unit={uGuid}(not in squadron)"
                : $"Unit={uGuid}({unit.DefinitionName}, Patrol={unit.IsPatrolling}, Flight={unit.Operations?.FlightState ?? "n/a"})");
        }
        else if (p.TryGetValue("unitGuids", out string? uGuids) && !string.IsNullOrWhiteSpace(uGuids))
        {
            parts.Add($"Units=[{uGuids.Trim()}]");
        }
        if (ulong.TryParse(p.GetValueOrDefault("targetSquadronGuid"), NumberStyles.None, CultureInfo.InvariantCulture, out ulong targetSq) && targetSq != 0UL)
            parts.Add($"TargetSquadron={targetSq}");
        if (p.TryGetValue("enabled", out string? enabledRaw) && !string.IsNullOrWhiteSpace(enabledRaw))
            parts.Add($"Enabled={enabledRaw.Trim()}");
        string nuclearHint = isNuclear
            ? $" Inspect view_panel(tab=\"military\", targetId=\"nuclear:{sq.SquadronGuid}:{(hasTile ? $"{targetX},{targetY}" : "<x>,<y>")}\") for CanStrikeTarget/TargetFailureFlags before retrying air_command(op=\"nuclear_strike\") (bombard:nuclear_strike previews splash damage only)."
            : string.Empty;
        return $" [{act}: " + string.Join(", ", parts) + "]" + nuclearHint;
    }

    internal static string FormatArtilleryStrikeFailureEcho(Dictionary<string, string> p, EmpireCompleteHumanView view)
    {
        var army = FindOwnArmyByParams(view, p);
        if (army == null) return string.Empty;
        int worldW = Math.Max(1, view.Meta.WorldWidth);
        var parts = new List<string>(7)
        {
            $"Army={army.ArmyGuid}",
            $"LivePos=({army.Column},{army.Row})",
            $"Locked={army.IsLocked}",
            $"State={army.State}"
        };
        if (ulong.TryParse(p.GetValueOrDefault("unitGuid"), NumberStyles.None, CultureInfo.InvariantCulture, out ulong uGuid) && uGuid != 0UL)
        {
            var unit = army.Units?.FirstOrDefault(u => u != null && u.UnitGuid == uGuid);
            parts.Add(unit == null
                ? $"Unit={uGuid}(not in army)"
                : $"Unit={uGuid}({unit.DefinitionName}, MP={EnginePanelInspector.FormatUnitMovement(army, unit)}, Range={unit.AttackRange?.ToString("0.#", CultureInfo.InvariantCulture) ?? "n/a"})");
        }
        if (int.TryParse(p.GetValueOrDefault("tileIndex"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int tile) && tile >= 0)
        {
            int tx = tile % worldW, ty = tile / worldW;
            int dist = LiveMapDatabase.EstimateWrappedHexDistance(army.Column, army.Row, tx, ty, worldW, view.Meta.WorldWrap);
            parts.Add($"Target=({tx},{ty}) Dist={dist}");
        }
        return " [ArtilleryStrike: " + string.Join(", ", parts) + "]";
    }

    internal static string FormatBattleTacticalFailureEcho(Dictionary<string, string> p, EmpireCompleteHumanView view)
    {
        if (view?.Military?.ActiveBattles == null) return string.Empty;
        if (!ulong.TryParse(p.GetValueOrDefault("battleGuid"), NumberStyles.None, CultureInfo.InvariantCulture, out ulong bGuid) || bGuid == 0UL)
            return string.Empty;
        var battle = view.Military.ActiveBattles.FirstOrDefault(b => b != null && b.BattleGuid == bGuid);
        if (battle == null)
            return " [BattleTactical: battle is no longer active in the fresh viewer snapshot — refresh military panel]";
        var parts = new List<string>(8)
        {
            $"Battle={bGuid}",
            $"State={battle.BattleState}",
            $"Playing=E{battle.EmpirePlayingIndex}",
            $"Frame=F{view.Meta.SandboxFrame}"
        };
        if (view.Meta.SeatObservationSequence is long seatObs)
            parts.Add($"SeatObsSeq={seatObs}");
        string tacAct = FirstNonBlankParam(p, "operation", "action", "tacticalAction");
        if (tacAct.Length > 0) parts.Add($"Action={tacAct}");
        if (ulong.TryParse(p.GetValueOrDefault("battleUnitGuid") ?? p.GetValueOrDefault("battleUnitId"), NumberStyles.None, CultureInfo.InvariantCulture, out ulong buGuid) && buGuid != 0UL)
        {
            var unit = battle.BattleUnits?.FirstOrDefault(u => u != null && u.OwnBattleUnitGuid == buGuid && u.EmpireIndex == view.Meta.EmpireIndex);
            parts.Add(unit == null
                ? $"BattleUnit={buGuid}(not found among viewer units)"
                : $"BattleUnit={buGuid}({unit.DefinitionName}, Pos=({unit.Column},{unit.Row}), State={unit.State}, Dead={unit.IsDead})");
        }
        var eval = EnginePanelInspector.EvaluateLiveBattleDecision(battle, view.Meta.EmpireIndex, siegeCommandAvailable: true);
        parts.Add(BattleActionPolicy.FormatEcho(eval, battle));
        return " [BattleTactical: " + string.Join(", ", parts) + "]";
    }

    internal static string FormatRansackFailureEcho(Dictionary<string, string> p, EmpireCompleteHumanView view)
    {
        var army = FindOwnArmyByParams(view, p);
        if (army == null) return string.Empty;
        int worldW = Math.Max(1, view.Meta.WorldWidth);
        var parts = new List<string>(7)
        {
            $"Army={army.ArmyGuid}",
            $"LivePos=({army.Column},{army.Row})",
            $"Locked={army.IsLocked}",
            $"State={army.State}"
        };
        if (!string.IsNullOrWhiteSpace(army.ActiveOvertimeAction))
            parts.Add($"Overtime={army.ActiveOvertimeAction}");
        if (int.TryParse(p.GetValueOrDefault("tileIndex"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int tile) && tile >= 0)
        {
            int tx = tile % worldW, ty = tile / worldW;
            int dist = LiveMapDatabase.EstimateWrappedHexDistance(army.Column, army.Row, tx, ty, worldW, view.Meta.WorldWrap);
            parts.Add($"Target=({tx},{ty}) Dist={dist}");
        }
        if (p.TryGetValue("stop", out string? stopVal) && !string.IsNullOrWhiteSpace(stopVal))
            parts.Add($"Stop={stopVal}");
        return " [Ransack: " + string.Join(", ", parts) + "]";
    }

    internal static string FormatAgentOperationFailureEcho(string act, Dictionary<string, string> p, EmpireCompleteHumanView view)
    {
        var army = FindOwnArmyByParams(view, p);
        if (army == null) return string.Empty;
        int worldW = Math.Max(1, view.Meta.WorldWidth);
        var parts = new List<string>(8)
        {
            $"Op={act}",
            $"Army={army.ArmyGuid}",
            $"LivePos=({army.Column},{army.Row})",
            $"Locked={army.IsLocked}",
            $"State={army.State}"
        };
        if (int.TryParse(p.GetValueOrDefault("tileIndex"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int tile) && tile >= 0)
        {
            int tx = tile % worldW, ty = tile / worldW;
            int dist = LiveMapDatabase.EstimateWrappedHexDistance(army.Column, army.Row, tx, ty, worldW, view.Meta.WorldWrap);
            parts.Add($"Target=({tx},{ty}) Dist={dist}");
        }
        if (ulong.TryParse(p.GetValueOrDefault("unitGuid"), NumberStyles.None, CultureInfo.InvariantCulture, out ulong agentUnit) && agentUnit != 0UL)
            parts.Add($"Unit={agentUnit}");
        if (ulong.TryParse(p.GetValueOrDefault("targetGuid"), NumberStyles.None, CultureInfo.InvariantCulture, out ulong targetArmy) && targetArmy != 0UL)
            parts.Add($"TargetArmy={targetArmy}");
        var activeInf = view.Military?.ActiveInfiltrations?.FirstOrDefault(inf =>
            inf != null && inf.ArmyEmpireIndex == view.Meta.EmpireIndex && inf.ArmyGuid == army.ArmyGuid);
        if (activeInf != null)
            parts.Add($"ActiveInfiltration={activeInf.InfiltrationType}@({activeInf.Column},{activeInf.Row})(Rem={activeInf.InfiltrationTurnsRemaining}t)");
        return " [AgentOp: " + string.Join(", ", parts) + "]";
    }

    internal static string FormatBattleJoinFailureEcho(string act, Dictionary<string, string> p, EmpireCompleteHumanView view)
    {
        var parts = new List<string>(7) { $"Op={act}" };
        var army = FindOwnArmyByParams(view, p);
        if (army != null)
        {
            parts.Add($"Army={army.ArmyGuid}@({army.Column},{army.Row})");
            parts.Add($"Locked={army.IsLocked}");
            parts.Add($"State={army.State}");
        }
        if (ulong.TryParse(p.GetValueOrDefault("battleGuid"), NumberStyles.None, CultureInfo.InvariantCulture, out ulong bGuid) && bGuid != 0UL)
        {
            var battle = view.Military?.ActiveBattles?.FirstOrDefault(b => b != null && b.BattleGuid == bGuid);
            if (battle == null)
            {
                parts.Add($"Battle={bGuid}(no longer active)");
            }
            else
            {
                parts.Add($"Battle={bGuid}(State={battle.BattleState})");
                if (army != null && battle.Reinforcements != null)
                {
                    var rf = battle.Reinforcements.FirstOrDefault(r =>
                        r != null && r.EmpireIndex == view.Meta.EmpireIndex && r.ArmyGuid == army.ArmyGuid);
                    if (rf != null)
                    {
                        parts.Add($"Reinforcement(CanJoin={rf.CanJoin}, CanJoinHere={rf.CanJoinHere}, Role={rf.Role})");
                        if (rf.DirectJoinFailure?.Names is { Length: > 0 } joinNames)
                            parts.Add($"JoinFlags={string.Join("|", joinNames)}");
                    }
                }
            }
        }
        return parts.Count <= 1 ? string.Empty : " [BattleJoin: " + string.Join(", ", parts) + "]";
    }
}
