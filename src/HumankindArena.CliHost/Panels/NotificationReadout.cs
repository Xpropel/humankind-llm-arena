using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

internal static class NotificationReadout
{
    private static readonly Regex RawStatusCategoryTokenRx = new(
        @"\bStatusCategory_[A-Za-z0-9_]+\b",
        RegexOptions.Compiled);

    private static readonly Regex KeyIntFieldRx = new(
        @"\b([A-Za-z][A-Za-z0-9]*)=(\-?\d+)\b",
        RegexOptions.Compiled);

    private static readonly Regex PascalBoundaryRx = new(
        @"(?<=[a-z])(?=[A-Z])|(?<=[A-Za-z])(?=\d)",
        RegexOptions.Compiled);

    private static readonly Regex CivPrefixRx = new(
        @"^(?:Civilization|Faction)_(?:Era\d+_)?",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly HashSet<string> EmpireIndexFieldNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "OtherEmpireIndex", "InitiatorEmpireIndex", "NewEmpireIndex", "EmpireIndex",
        "DestroyerEmpireIndex", "MinorEmpireIndex", "LiberatingEmpireIndex", "OccupyingEmpireIndex",
        "AgressorEmpireIndex", "DestructorEmpireIndex", "CreatorEmpireIndex", "EliminatedEmpireIndex",
        "EliminationInitiator", "EmpireWhoAccepted", "EmpireWhoRefused", "UnlockerEmpireIndex",
        "FirstDiscovererEmpireIndex", "VictorEmpireIndex", "ResignedEmpireIndex", "TopPolluterIndex",
        "AttackerEmpireIndex", "DefenderEmpireIndex", "LeaderIndex", "BuyerEmpireIndex",
        "AlliedEmpireIndex", "ArmyOwnerIndex", "SourceForwardedEmpireIndex", "ResourceOwnerIndex",
        "TradeRoadDestinationEmpireIndex", "SellerEmpireIndex", "OriginEmpireIndex",
        "DestinationEmpireIndex", "VassalEmpireIndex", "LiegeEmpireIndex", "ExLiegeIndex",
        "ExVassalIndex", "ProposingEmpireIndex", "ReceivingEmpireIndex", "SessionLeaderEmpireIndex",
        "DeclaratorEmpireIndex", "TargetedEmpireIndex", "TargetEmpireIndex",
        "StrikerEmpireIndex", "ContestantEmpireIndex"
    };

    private static readonly HashSet<string> DetailPayloadKeys = new(StringComparer.Ordinal)
    {
        "UnlockInfo", "IncludedDemands", "SurrenderTerritories", "Entities", "DemandGain", "EmpireIndexes"
    };

    // Optional presentation groups only. An unrecognised category remains searchable by its native name.
    public static string Channel(TurnNotificationDto n)
    {
        if (!n.ObservedAtTurn.HasValue && !string.IsNullOrWhiteSpace(n.Channel)) return n.Channel;
        return n.Category switch
        {
            "BattleAftermath" or "BattleWon" or "BattleLost" or "BombardmentSuffered" or "ArmyRetreatDestroyed" or
            "ArmyNewlyLostAtSea" or "ArmyLostAtSea" or "ArmyLostAtSeaDestroyed" or "ArmyGarrisonDestroyed" or
            "StealthActivity" or "StealthCollectionRevealed" or "StealthSoonOutOfStealth" or "ThirdPartyReinforcementOpportunity" or
            "PreparingNuclearStrike" or "FiredNuclearStrike" or "CanceledNuclearStrike" or "FirstNuclearStrike"
                => "MilitaryAndStealth",
            "DiplomaticStateChanged" or "DiplomaticFirstMeet" or "AllianceStarted" or "AllianceBroken" or
            "DemandsReceived" or "DemandCreated" or "DemandsAccepted" or "DemandsWithdrawn" or "GrievanceAvailable" or
            "GiftAccepted" or "GiftRefused" or "WarDeclared" or "WarEndedByWhitePeace" or "WarEndedBySurrender" or
            "WarDeclaredBetweenThirdParties" or "WarEndedBetweenThirdParties" or "WarEndedByLiberation" or
            "WarEndedBySubmission" or "UnsanctionedWarDeclared" or "UnsanctionedWarDeclaredBetweenThirdParties" or
            "VassalageBrokenBetweenThirdParties" or "WarAllOutWarStarted" or "WarAllOutWarReminder" or
            "ForcedToSurrender" or "YouCanForceASurrender" or "InternationalCivicVoteStarted" or "InternationalCrisisVoteStarted"
                => "DiplomacyAndWorldNews",
            "Trade" or "ResourceTraded" or "TradeRelationShortSupplied" or "TradeRelationSuspended" or
            "TradeRelationDestroyed" or "OtherEmpireInvestedInYourResource" or "TradeRoadDestroyedDestination" or
            "TradeRoadDestroyedOrigin" or "TradeLeechStartedByUs" or "TradeLeechInitiatedAgainstUs" => "EconomyAndTrade",
            "EndGame" or "EndGameApproaching" or "PollutionAtmosphereIncreased" or "PollutionTerritoryIncreased" or
            "PollutionAtmosphereIncreasedFirstTime" or "YourEmpireHasBeenEliminated" or "EmpireHasBeenEliminated" => "EcologyAndEndGame",
            "PopulationGain" or "PopulationLossMigration" or "PopulationLossStarvation" or "CityCrisis" or
            "CityStagnation" or "NewSettlementCreated" or "CulturalOsmosisEventTriggered" or "NarrativeEvent" or
            "TechnologyCompleted" or "EraStarUnlocked" or "TenetChosen" or "CivicsForced" or "ArtificialWonderCompletedByYou"
                => "DomesticMilestone",
            _ => "Other"
        };
    }

    public static string EffectivePriority(TurnNotificationDto n)
    {
        string raw = n.Priority?.Trim() ?? string.Empty;
        if (raw.Equals("Critical", StringComparison.OrdinalIgnoreCase) ||
            raw.Equals("Urgent", StringComparison.OrdinalIgnoreCase) ||
            raw.Equals("High", StringComparison.OrdinalIgnoreCase))
        {
            return raw;
        }

        string cat = n.Category?.Trim() ?? string.Empty;
        if (cat.Equals("DiplomaticStateChanged", StringComparison.OrdinalIgnoreCase) ||
            cat.Equals("WarDeclared", StringComparison.OrdinalIgnoreCase) ||
            cat.Equals("UnsanctionedWarDeclared", StringComparison.OrdinalIgnoreCase) ||
            cat.Equals("WarAllOutWarStarted", StringComparison.OrdinalIgnoreCase) ||
            cat.Equals("ForcedToSurrender", StringComparison.OrdinalIgnoreCase) ||
            cat.Equals("AllianceStarted", StringComparison.OrdinalIgnoreCase) ||
            cat.Equals("AllianceBroken", StringComparison.OrdinalIgnoreCase) ||
            cat.Equals("WarEndedBySurrender", StringComparison.OrdinalIgnoreCase) ||
            cat.Equals("WarEndedByWhitePeace", StringComparison.OrdinalIgnoreCase) ||
            cat.Equals("WarEndedByLiberation", StringComparison.OrdinalIgnoreCase) ||
            cat.Equals("WarEndedBySubmission", StringComparison.OrdinalIgnoreCase) ||
            cat.Equals("YourEmpireHasBeenEliminated", StringComparison.OrdinalIgnoreCase) ||
            cat.Equals("EmpireHasBeenEliminated", StringComparison.OrdinalIgnoreCase) ||
            cat.Equals("FiredNuclearStrike", StringComparison.OrdinalIgnoreCase) ||
            cat.Equals("FirstNuclearStrike", StringComparison.OrdinalIgnoreCase) ||
            cat.Equals("PreparingNuclearStrike", StringComparison.OrdinalIgnoreCase) ||
            cat.Equals("CanceledNuclearStrike", StringComparison.OrdinalIgnoreCase))
        {
            return "High";
        }

        return raw;
    }

    public static int PriorityRank(string? priority)
    {
        if (string.IsNullOrWhiteSpace(priority)) return 0;
        return priority.Trim().ToLowerInvariant() switch
        {
            "critical" or "urgent" => 4,
            "high" => 3,
            "medium" or "normal" => 2,
            "low" => 1,
            _ => 0
        };
    }

    internal static string HumanizeStatusKey(string raw)
    {
        string trimmed = raw?.Trim() ?? string.Empty;
        if (trimmed.Length == 0) return string.Empty;

        if (trimmed.StartsWith('%'))
        {
            string? resolvedPct = OfficialEnglishLocalization.TryResolveExactEnKey(trimmed);
            if (!string.IsNullOrWhiteSpace(resolvedPct))
                return resolvedPct;
            string stripped = trimmed.TrimStart('%');
            if (stripped.EndsWith("Title", StringComparison.OrdinalIgnoreCase) && stripped.Length > 5)
                stripped = stripped[..^5];
            return SplitWords(stripped);
        }

        static bool IsCleanTitle(string? title, string rawInput) =>
            !string.IsNullOrWhiteSpace(title) &&
            !string.Equals(title, rawInput, StringComparison.OrdinalIgnoreCase) &&
            !title.StartsWith("StatusCategory_", StringComparison.OrdinalIgnoreCase) &&
            !title.StartsWith("Status_", StringComparison.OrdinalIgnoreCase) &&
            !title.StartsWith("Repeatable_", StringComparison.OrdinalIgnoreCase);

        string? direct = OfficialEnglishLocalization.ResolveOfficialTitle(trimmed);
        if (IsCleanTitle(direct, trimmed))
            return direct!;

        if (trimmed.StartsWith("StatusCategory_City_Repeatable", StringComparison.OrdinalIgnoreCase) &&
            trimmed.Length > "StatusCategory_City_Repeatable".Length)
        {
            string tail = trimmed["StatusCategory_City_Repeatable".Length..];
            string? repTitle = OfficialEnglishLocalization.ResolveOfficialTitle("Repeatable_" + tail)
                ?? OfficialEnglishLocalization.ResolveOfficialTitle("Status_City_Repeatable" + tail);
            if (IsCleanTitle(repTitle, trimmed))
                return repTitle!;
            return "City Repeatable " + SplitWords(tail);
        }

        if (trimmed.StartsWith("StatusCategory_City_", StringComparison.OrdinalIgnoreCase) &&
            trimmed.Length > "StatusCategory_City_".Length)
        {
            string tail = trimmed["StatusCategory_City_".Length..];
            string? stTitle = OfficialEnglishLocalization.ResolveOfficialTitle("Status_City_" + tail)
                ?? OfficialEnglishLocalization.ResolveOfficialTitle(tail);
            if (IsCleanTitle(stTitle, trimmed))
                return stTitle!;
            return "City " + SplitWords(tail);
        }

        if (trimmed.StartsWith("StatusCategory_", StringComparison.OrdinalIgnoreCase) &&
            trimmed.Length > "StatusCategory_".Length)
        {
            string tail = trimmed["StatusCategory_".Length..];
            string? stTitle = OfficialEnglishLocalization.ResolveOfficialTitle("Status_" + tail)
                ?? OfficialEnglishLocalization.ResolveOfficialTitle(tail);
            if (IsCleanTitle(stTitle, trimmed))
                return stTitle!;
            return SplitWords(tail);
        }

        if (trimmed.StartsWith("Status_City_Repeatable", StringComparison.OrdinalIgnoreCase) &&
            trimmed.Length > "Status_City_Repeatable".Length)
        {
            string tail = trimmed["Status_City_Repeatable".Length..];
            string? repTitle = OfficialEnglishLocalization.ResolveOfficialTitle("Repeatable_" + tail);
            if (IsCleanTitle(repTitle, trimmed))
                return repTitle!;
            return "City Repeatable " + SplitWords(tail);
        }

        if (trimmed.StartsWith("Status_City_", StringComparison.OrdinalIgnoreCase) &&
            trimmed.Length > "Status_City_".Length)
        {
            string tail = trimmed["Status_City_".Length..];
            return "City " + SplitWords(tail);
        }

        if (trimmed.StartsWith("Status_", StringComparison.OrdinalIgnoreCase) &&
            trimmed.Length > "Status_".Length)
        {
            return SplitWords(trimmed["Status_".Length..]);
        }

        return trimmed;
    }

    internal static string Summary(TurnNotificationDto n)
    {
        var fields = n.Fields?
            .Where(x => !string.IsNullOrWhiteSpace(x.Value))
            .Select(FormatSummaryField)
            .ToArray();
        return fields is { Length: > 0 } ? $"{n.Category} [{string.Join(", ", fields)}]" : n.Category ?? "Notification";
    }

    private static string FormatSummaryField(KeyValuePair<string, string> pair)
    {
        string key = pair.Key;
        string val = pair.Value.Trim();
        if (key.Equals("CancelledStatusCategoryDefinitionName", StringComparison.OrdinalIgnoreCase))
            return "CancelledStatus=" + HumanizeStatusKey(val);
        if (key.Equals("AllEntitiesLocalizedType", StringComparison.OrdinalIgnoreCase))
        {
            string? entityTitle = OfficialEnglishLocalization.TryResolveExactEnKey("%SimulationEntity" + val + "Title");
            return "EntityType=" + (!string.IsNullOrWhiteSpace(entityTitle) ? entityTitle : HumanizeStatusKey(val));
        }
        if (val.StartsWith("StatusCategory_", StringComparison.OrdinalIgnoreCase) || val.StartsWith('%'))
            return key + "=" + HumanizeStatusKey(val);
        return key + "=" + val;
    }

    internal static string EnrichSummary(string summary, TurnNotificationDto n, EmpireCompleteHumanView? view)
    {
        if (string.IsNullOrEmpty(summary)) return summary;

        string result = LateTelemetryInlineSummaries.SanitizeSpriteAndSymbolTags(
            RawStatusCategoryTokenRx.Replace(summary, m => HumanizeStatusKey(m.Value)));
        if (view == null) return result;

        result = KeyIntFieldRx.Replace(result, match =>
        {
            string key = match.Groups[1].Value;
            if (!int.TryParse(match.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int num))
                return match.Value;

            if (key.Equals("TerritoryIndex", StringComparison.OrdinalIgnoreCase))
            {
                if (num < 0) return match.Value;
                string? terrLabel = FormatTerritoryLabel(view, num);
                return terrLabel != null ? $"Territory={terrLabel}" : match.Value;
            }

            if (EmpireIndexFieldNames.Contains(key))
            {
                if (num < 0) return match.Value;
                string empLabel = FormatEmpireLabel(view, num);
                string cleanKey = key.EndsWith("Index", StringComparison.OrdinalIgnoreCase) && key.Length > 5
                    ? key[..^5]
                    : key;
                return $"{cleanKey}={empLabel}";
            }

            return match.Value;
        });

        result = EnrichCategoryContext(result, n, view);
        return result;
    }

    internal static string AppendUnreportedEventTurnNote(string result, TurnNotificationDto n, EmpireCompleteHumanView? view)
    {
        if (n == null || view?.Meta == null || n.Turn.HasValue || !n.ObservedAtTurn.HasValue ||
            n.ObservedAtTurn.Value != view.Meta.Turn)
            return result;
        if (string.IsNullOrWhiteSpace(result) ||
            string.Equals(result, "Notification unavailable.", StringComparison.Ordinal) ||
            result.Contains("native event turn unreported", StringComparison.OrdinalIgnoreCase))
            return result;
        return $"{result} (observed T{view.Meta.Turn}; native event turn unreported — may reflect prior/loaded state)";
    }

    private static string EnrichCategoryContext(string result, TurnNotificationDto n, EmpireCompleteHumanView view)
    {
        string cat = n.Category?.Trim() ?? string.Empty;
        if (cat.Equals("StatusCategoryCanceled", StringComparison.OrdinalIgnoreCase))
            return AppendStatusCategoryCanceledContext(result, n, view);
        if (cat.Equals("OpponentMoraleLow", StringComparison.OrdinalIgnoreCase) ||
            cat.Equals("YourMoraleLow", StringComparison.OrdinalIgnoreCase))
            return AppendMoraleLowContext(result, n, view, isOpponent: cat.Equals("OpponentMoraleLow", StringComparison.OrdinalIgnoreCase));
        if (cat.Equals("WarAllOutWarStarted", StringComparison.OrdinalIgnoreCase))
            return AppendAllOutWarActiveContext(result, n, view);
        if (cat.Equals("GrievanceAvailable", StringComparison.OrdinalIgnoreCase) ||
            cat.Equals("GrievanceForgiven", StringComparison.OrdinalIgnoreCase))
            return AppendGrievanceTileContext(result, n, view);
        if (cat.Equals("CanBuildFirstSettlement", StringComparison.OrdinalIgnoreCase))
            return AppendCanBuildFirstSettlementContext(result, n, view);
        return result;
    }

    private static string? TryReadStringField(TurnNotificationDto n, string key)
    {
        if (n.Fields != null && n.Fields.TryGetValue(key, out string? fv) && !string.IsNullOrWhiteSpace(fv))
            return fv.Trim();
        if (n.Payload != null && n.Payload.TryGetValue(key, out object? pv) && pv != null)
        {
            var el = Json(pv);
            if (el.ValueKind == JsonValueKind.String)
                return el.GetString()?.Trim();
        }
        return null;
    }

    private static bool TryReadIntField(TurnNotificationDto n, string key, out int value)
    {
        value = -1;
        if (n.Fields != null && n.Fields.TryGetValue(key, out string? fv) &&
            int.TryParse(fv?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
            return true;
        if (n.Payload != null && n.Payload.TryGetValue(key, out object? pv) && pv != null)
        {
            var el = Json(pv);
            if (el.ValueKind == JsonValueKind.Number && el.TryGetInt32(out value))
                return true;
            if (el.ValueKind == JsonValueKind.String &&
                int.TryParse(el.GetString()?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
                return true;
        }
        return false;
    }

    private static string AppendStatusCategoryCanceledContext(string result, TurnNotificationDto n, EmpireCompleteHumanView view)
    {
        string? initStr = TryReadStringField(n, "NewlyAppliedInitiatorGUID");
        if (!string.IsNullOrEmpty(initStr) && ulong.TryParse(initStr, NumberStyles.None, CultureInfo.InvariantCulture, out ulong initGuid) && initGuid != 0)
        {
            var initCity = view.Settlements?.FirstOrDefault(s => s != null && s.SettlementGuid == initGuid);
            string? initLabel = initCity != null
                ? $"{MapIdentity.Name(initCity.Name, $"City_{initCity.SettlementGuid}")} (cityId={initCity.SettlementGuid})"
                : (view.Meta != null && view.Meta.EmpireGuid != 0 && view.Meta.EmpireGuid == initGuid
                    ? FormatEmpireLabel(view, view.Meta.EmpireIndex)
                    : null);
            if (initLabel != null)
                result = result.Replace($"NewlyAppliedInitiatorGUID={initStr}", $"Initiator={initLabel}", StringComparison.Ordinal);
        }

        string? rawCat = TryReadStringField(n, "CancelledStatusCategoryDefinitionName");
        if (string.IsNullOrEmpty(rawCat) || !rawCat.Contains("Repeatable", StringComparison.OrdinalIgnoreCase))
            return result;

        string? repeatableTail = null;
        int repIdx = rawCat.IndexOf("Repeatable", StringComparison.OrdinalIgnoreCase);
        if (repIdx >= 0)
            repeatableTail = rawCat[repIdx..];

        var affectedCities = new List<SettlementCompleteState>();
        if (n.Payload != null && n.Payload.TryGetValue("Entities", out object? entObj) && entObj != null && view.Settlements != null)
        {
            var el = Json(entObj);
            if (el.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in el.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.Object &&
                        item.TryGetProperty("EntityGuid", out var gp) &&
                        gp.ValueKind == JsonValueKind.Number && gp.TryGetUInt64(out ulong eGuid) && eGuid != 0)
                    {
                        var match = view.Settlements.FirstOrDefault(s => s != null && s.SettlementGuid == eGuid);
                        if (match != null && !affectedCities.Contains(match))
                            affectedCities.Add(match);
                    }
                }
            }
        }

        foreach (var city in affectedCities)
        {
            var activeMatch = city.ActiveStatuses?.FirstOrDefault(st =>
                EnginePanelInspector.IsStatusCurrentlyActive(st) &&
                (string.Equals(st.CategoryName, rawCat, StringComparison.OrdinalIgnoreCase) ||
                 (!string.IsNullOrEmpty(repeatableTail) &&
                  ((st.CategoryName?.Contains(repeatableTail, StringComparison.OrdinalIgnoreCase) ?? false) ||
                   (st.DefinitionName?.Contains(repeatableTail, StringComparison.OrdinalIgnoreCase) ?? false)))));
            if (activeMatch != null)
            {
                string cityName = MapIdentity.Name(city.Name, $"City_{city.SettlementGuid}");
                string stLabel = OfficialEnglishLocalization.ResolveOfficialTitle(activeMatch.DefinitionName, activeMatch.LocalizedName)
                    ?? HumanizeStatusKey(activeMatch.DefinitionName);
                string remText = activeMatch.RemainingTurns == int.MaxValue ? "permanent" : (activeMatch.RemainingTurns > 0 ? $"{activeMatch.RemainingTurns}t left" : "active");
                return result + $" — Public Ceremony replaced/restarted (active on {cityName}: {stLabel}, {remText}; natural timer expiry does not fire StatusCategoryCanceled)";
            }
        }

        if (affectedCities.Count > 0)
        {
            string cityNames = string.Join(", ", affectedCities.Select(c => MapIdentity.Name(c.Name, $"City_{c.SettlementGuid}")));
            return result + $" — Public Ceremony canceled/replaced (currently inactive on {cityNames}; natural timer expiry does not fire StatusCategoryCanceled)";
        }

        return result + " — Public Ceremony canceled/replaced by another status (natural timer expiry does not fire StatusCategoryCanceled)";
    }

    private static string AppendMoraleLowContext(string result, TurnNotificationDto n, EmpireCompleteHumanView view, bool isOpponent)
    {
        if (!TryReadIntField(n, "OtherEmpireIndex", out int otherIdx) || otherIdx < 0 || !IsKnownMajorEmpire(view, otherIdx))
            return result;

        var peers = view.Diplomacy?.MajorRelations?.Where(r => r != null && r.OtherEmpireIndex == otherIdx).Take(2).ToArray();
        if (peers is not [var rel] || rel.OtherIsAlive == false) return result;

        var parts = new List<string>(2);
        if (isOpponent)
        {
            // A received MoralAmount is historical. Only the partner's live gauge can
            // supply its current denominator; the viewer's own cap and alert are separate.
            if (rel.IsFullyKnown == true && !DiplomaticViewerRules.PartialContact(rel) &&
                rel.TheirWarSupportKnown == true && rel.TheirWarSupport is float tws && float.IsFinite(tws))
            {
                decimal? maxWs = rel.TheirWarSupportMaximumExact;
                string twsStr = tws.ToString("0.###", CultureInfo.InvariantCulture);
                parts.Add(maxWs.HasValue
                    ? $"live TheirWarSupport={twsStr}/{maxWs.Value.ToString("0.###", CultureInfo.InvariantCulture)}"
                    : $"live TheirWarSupport={twsStr}");
            }
        }
        else if (rel.MyWarSupport is float mws && float.IsFinite(mws))
        {
            decimal? maxWs = rel.WarSupportMaximum is float wm && float.IsFinite(wm) && wm > 0f
                ? (decimal?)Convert.ToDecimal(wm)
                : null;
            string mwsStr = mws.ToString("0.###", CultureInfo.InvariantCulture);
            parts.Add(maxWs.HasValue
                ? $"live MyWarSupport={mwsStr}/{maxWs.Value.ToString("0.###", CultureInfo.InvariantCulture)}"
                : $"live MyWarSupport={mwsStr}");
        }

        if (!isOpponent && rel.LowMoralNotificationThresholdExact is decimal thr)
            parts.Add($"alert threshold={thr.ToString("0.###", CultureInfo.InvariantCulture)}");

        string enriched = parts.Count > 0 ? $"{result} ({string.Join(", ", parts)})" : result;
        if (isOpponent && EnginePanelInspector.IsRelationAtWar(rel))
            enriched += " (war still active — requires surrender/treaty action to end)";
        return enriched;
    }

    private static string AppendAllOutWarActiveContext(string result, TurnNotificationDto n, EmpireCompleteHumanView view)
    {
        if (TryReadIntField(n, "OtherEmpireIndex", out int otherIdx) && otherIdx >= 0)
        {
            if (!IsKnownMajorEmpire(view, otherIdx))
                return result;
            var peers = view.Diplomacy?.MajorRelations?.Where(r => r != null && r.OtherEmpireIndex == otherIdx).Take(2).ToArray();
            if (peers is [var rel] && rel.OtherIsAlive != false && EnginePanelInspector.IsRelationAtWar(rel))
                return result + " (war still active — requires surrender/treaty action to end)";
            return result;
        }
        if (view.Meta?.IsAtAllOutWar == true)
            return result + " (war still active — requires surrender/treaty action to end)";
        return result;
    }

    private static string AppendGrievanceTileContext(string result, TurnNotificationDto n, EmpireCompleteHumanView view)
    {
        if (!TryReadIntField(n, "TileIndex", out int tileIdx) || tileIdx < 0)
            return result;

        string? locLabel = FormatTileLocationLabel(view, tileIdx);
        if (string.IsNullOrEmpty(locLabel))
            return result;

        if (view.Meta?.WorldWidth is int w && w > 0)
        {
            string coords = $"({tileIdx % w},{tileIdx / w})";
            string hexToken = $"Hex `{coords}`";
            if (result.Contains(hexToken, StringComparison.Ordinal))
                return result.Replace(hexToken, $"{hexToken} [{locLabel}]", StringComparison.Ordinal);
            return result.Contains(coords, StringComparison.Ordinal)
                ? $"{result} [{locLabel}]"
                : $"{result} -> Hex `{coords}` [{locLabel}]";
        }
        return $"{result} [{locLabel}]";
    }

    internal static string? FormatTileLocationLabel(EmpireCompleteHumanView view, int tileIndex)
    {
        if (view == null || tileIndex < 0) return null;

        var hex = view.Map?.ExploredHexTiles?.FirstOrDefault(h => h != null && h.TileIndex == tileIndex);
        var ownSet = view.Settlements?.FirstOrDefault(s => s != null &&
            (s.TileIndex == tileIndex ||
             (s.Districts != null && s.Districts.Any(d => d != null && d.TileIndex == tileIndex))));

        int terrIdx = hex != null && hex.TerritoryIndex >= 0
            ? hex.TerritoryIndex
            : (ownSet != null && ownSet.MainTerritoryIndex >= 0 ? ownSet.MainTerritoryIndex : -1);

        if (terrIdx >= 0)
        {
            string? terrLabel = FormatTerritoryLabel(view, terrIdx);
            if (!string.IsNullOrEmpty(terrLabel))
                return terrLabel;
            if (ownSet != null && view.Meta != null)
            {
                string ownName = MapIdentity.Name(ownSet.Name, $"City_{ownSet.SettlementGuid}");
                return $"Terr#{terrIdx} (city {ownName}, {FormatEmpireLabel(view, view.Meta.EmpireIndex)})";
            }
            return null;
        }

        if (ownSet != null && view.Meta != null)
        {
            string ownName = MapIdentity.Name(ownSet.Name, $"City_{ownSet.SettlementGuid}");
            return $"city {ownName}, {FormatEmpireLabel(view, view.Meta.EmpireIndex)}";
        }

        return null;
    }

    public static bool HasUnavailableDetails(TurnNotificationDto n)
    {
        if (n.PayloadComplete != false) return false;
        if (NoticeNameScope.Member(n.Category) is string received && n.Fields?.ContainsKey(received) != true)
            return true;

        bool hasPopulatedField = n.Fields != null && n.Fields.Any(kv => !string.IsNullOrWhiteSpace(kv.Value));
        if (n.Payload == null || n.Payload.Count == 0)
            return !hasPopulatedField;

        bool hasRenderedDetail = false;
        foreach (var kv in n.Payload)
        {
            if (n.Fields != null && n.Fields.ContainsKey(kv.Key))
                continue;
            if (kv.Key.EndsWith("Mask", StringComparison.Ordinal) &&
                kv.Key.Length > 4 &&
                n.Fields != null &&
                n.Fields.ContainsKey(kv.Key[..^4]))
                continue;
            if (DetailPayloadKeys.Contains(kv.Key))
            {
                if (kv.Value == null) return true;
                var el = Json(kv.Value);
                if (el.ValueKind == JsonValueKind.Array && el.GetArrayLength() == 0) return true;
                if (el.ValueKind == JsonValueKind.Object && !el.EnumerateObject().Any()) return true;
                hasRenderedDetail = true;
                continue;
            }

            // Any Payload key not projected into Fields or rendered by Details is genuinely opaque/unrendered.
            return true;
        }

        return !(hasPopulatedField || hasRenderedDetail);
    }

    private static bool IsKnownMajorEmpire(EmpireCompleteHumanView view, int empireIndex)
    {
        if (view.Meta == null || empireIndex < 0) return false;
        if (empireIndex == view.Meta.EmpireIndex) return true;
        if (view.Meta.KnownFameStandings is { Count: > 0 })
            return DiplomaticViewerRules.KnowsMajor(view.Meta, empireIndex);
        return view.Diplomacy?.MajorRelations?.Any(r => r != null && r.OtherEmpireIndex == empireIndex) == true;
    }

    private static bool IsKnownEmpire(EmpireCompleteHumanView view, int empireIndex) =>
        IsKnownMajorEmpire(view, empireIndex) ||
        view.Diplomacy?.KnownMinorFactions?.Any(m => m != null && m.MinorEmpireIndex == empireIndex) == true;

    internal static string FormatEmpireLabel(EmpireCompleteHumanView view, int empireIndex)
    {
        if (view.Meta != null && empireIndex == view.Meta.EmpireIndex)
        {
            string? selfName = CleanDisplayName(view.Meta.EmpireName);
            return string.IsNullOrEmpty(selfName) ? $"E{empireIndex} (You)" : $"E{empireIndex} {selfName} (You)";
        }

        var minor = view.Diplomacy?.KnownMinorFactions?.FirstOrDefault(m => m != null && m.MinorEmpireIndex == empireIndex);
        if (minor != null)
        {
            string mName = OfficialEnglishLocalization.ToPureEnglishName(minor.Name, $"Minor_{empireIndex}");
            return $"Minor#{empireIndex} {mName}";
        }

        if (!IsKnownMajorEmpire(view, empireIndex))
            return "Unknown Empire";

        var rel = view.Diplomacy?.MajorRelations?.FirstOrDefault(r => r != null && r.OtherEmpireIndex == empireIndex);
        var standing = view.Meta?.KnownFameStandings?.FirstOrDefault(s => s != null && !s.IsSelf && s.EmpireIndex == empireIndex);

        string? rawFaction = !string.IsNullOrWhiteSpace(rel?.OtherFactionName)
            ? rel!.OtherFactionName
            : standing?.CurrentFactionName;
        string? factionName = ResolveFactionDisplayName(rawFaction);

        string? rawEmp = !string.IsNullOrWhiteSpace(rel?.OtherEmpireName)
            ? rel!.OtherEmpireName
            : standing?.EmpireName;
        string? empName = CleanDisplayName(rawEmp);

        if (!string.IsNullOrEmpty(factionName) && !string.IsNullOrEmpty(empName) &&
            !string.Equals(factionName, empName, StringComparison.OrdinalIgnoreCase))
        {
            return $"E{empireIndex} {factionName} ({empName})";
        }
        if (!string.IsNullOrEmpty(factionName))
            return $"E{empireIndex} {factionName}";
        if (!string.IsNullOrEmpty(empName))
            return $"E{empireIndex} {empName}";
        return $"E{empireIndex}";
    }

    internal static string? FormatTerritoryLabel(EmpireCompleteHumanView view, int terrIndex)
    {
        var terr = view.Map?.ExploredTerritories?.FirstOrDefault(t => t != null && t.TerritoryIndex == terrIndex);
        if (terr == null) return null;

        string? terrName = !string.IsNullOrWhiteSpace(terr.Name) ? MapIdentity.Name(terr.Name, string.Empty) : null;
        if (!string.IsNullOrEmpty(terrName) &&
            terrName.Equals($"Territory {terrIndex}", StringComparison.OrdinalIgnoreCase))
        {
            terrName = null;
        }

        string? cityName = null;
        var ownSet = (!terr.OwnerEmpireIndex.HasValue || terr.OwnerEmpireIndex == view.Meta?.EmpireIndex)
            ? view.Settlements?.FirstOrDefault(s => s != null &&
                (s.MainTerritoryIndex == terrIndex ||
                 (s.AttachedTerritoryIndices != null && s.AttachedTerritoryIndices.Contains(terrIndex)) ||
                 (terr.SettlementGuid != 0 && s.SettlementGuid == terr.SettlementGuid)))
            : null;
        if (ownSet != null)
        {
            cityName = MapIdentity.Name(ownSet.Name, string.Empty);
        }
        else if (!string.IsNullOrWhiteSpace(terr.SettlementName) &&
                 terr.OwnerEmpireIndex is int setOwner && setOwner >= 0 &&
                 IsKnownEmpire(view, setOwner))
        {
            cityName = MapIdentity.Name(terr.SettlementName, string.Empty);
        }

        string? ownerLabel = null;
        if (terr.OwnerEmpireIndex is int owner)
            ownerLabel = owner < 0 ? "unclaimed" : FormatEmpireLabel(view, owner);

        var parts = new List<string>(3);
        if (!string.IsNullOrEmpty(terrName))
            parts.Add(terrName);
        if (!string.IsNullOrEmpty(cityName) && !string.Equals(cityName, terrName, StringComparison.OrdinalIgnoreCase))
            parts.Add($"city {cityName}");
        if (!string.IsNullOrEmpty(ownerLabel))
            parts.Add(ownerLabel);

        return parts.Count > 0 ? $"Terr#{terrIndex} ({string.Join(", ", parts)})" : $"Terr#{terrIndex}";
    }

    private static string? CleanDisplayName(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        string clean = OfficialEnglishLocalization.ToPureEnglishName(raw);
        if (string.IsNullOrWhiteSpace(clean) ||
            clean.Equals("Unknown", StringComparison.OrdinalIgnoreCase) ||
            clean.Equals("Settlement", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }
        return clean;
    }

    private static string? ResolveFactionDisplayName(string? rawFaction)
    {
        if (string.IsNullOrWhiteSpace(rawFaction)) return null;
        string trimmed = rawFaction.Trim();
        string? title = OfficialEnglishLocalization.ResolveOfficialTitle(trimmed);
        if (!string.IsNullOrWhiteSpace(title) &&
            !string.Equals(title, trimmed, StringComparison.OrdinalIgnoreCase) &&
            !title.StartsWith("Civilization_", StringComparison.OrdinalIgnoreCase) &&
            !title.StartsWith("Faction_", StringComparison.OrdinalIgnoreCase))
        {
            return title;
        }
        if (CivPrefixRx.IsMatch(trimmed))
            return SplitWords(CivPrefixRx.Replace(trimmed, string.Empty));
        return CleanDisplayName(trimmed);
    }

    private static string SplitWords(string raw)
    {
        string spaced = raw.Replace('_', ' ');
        spaced = PascalBoundaryRx.Replace(spaced, " ");
        return Regex.Replace(spaced, @"\s+", " ").Trim();
    }

    private static JsonElement Json(object value) => value is JsonElement element ? element : JsonSerializer.SerializeToElement(value);

    public static string? Empires(TurnNotificationDto n)
    {
        if (n.Payload == null || !n.Payload.TryGetValue("EmpireIndexes", out var value)) return null;
        var list = Json(value);
        return list.ValueKind == JsonValueKind.Array ? string.Join(" ", list.EnumerateArray()
            .Where(x => x.ValueKind == JsonValueKind.Number && x.TryGetInt32(out _)).Select(x => x.GetInt32())) : null;
    }

    public static IEnumerable<string> Details(TurnNotificationDto n, EmpireCompleteHumanView? view = null)
    {
        if (!n.ObservedAtTurn.HasValue || n.Payload == null) yield break;
        foreach (string name in new[] { "UnlockInfo", "IncludedDemands", "SurrenderTerritories", "Entities", "DemandGain", "EmpireIndexes" })
        {
            if (!n.Payload.TryGetValue(name, out var value)) continue;
            var entry = Json(value);
            if (entry.ValueKind == JsonValueKind.Array)
            {
                if (entry.GetArrayLength() == 0) yield return name + "=[]";
                foreach (var item in entry.EnumerateArray()) yield return name + "=" + Display(item, view, name);
            }
            else if (entry.ValueKind == JsonValueKind.Object) yield return name + "=" + Display(entry, view, name);
        }
    }

    private static string Display(JsonElement item, EmpireCompleteHumanView? view, string parentKey)
    {
        if (item.ValueKind == JsonValueKind.Object)
        {
            return string.Join(", ", item.EnumerateObject().Where(p => p.Name is "UnlockType" or "UnlockCategory" or
                "UnlockElementName" or "Amount" or "DemandGainType" or "NumberOfGrievances" or
                "WarCostPerGrievance" or "Included" or "DemandGain" or
                "GainParam" or "GainParamName" or "TerritoryIndex" or "WarCost" or "EntityGuid" or "EntityName" or "TileIndex")
                .Select(p => FormatDetailProperty(p, view)));
        }

        if (parentKey == "EmpireIndexes" && view != null && item.ValueKind == JsonValueKind.Number &&
            item.TryGetInt32(out int eIdx) && eIdx >= 0)
        {
            return FormatEmpireLabel(view, eIdx);
        }

        return item.ValueKind switch
        {
            JsonValueKind.String => item.GetString()?.Replace('\n', ' ').Replace('\r', ' ') ?? "",
            JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => item.GetRawText(),
            _ => "unknown"
        };
    }

    private static string FormatDetailProperty(JsonProperty p, EmpireCompleteHumanView? view)
    {
        if (p.Name == "TerritoryIndex" && view != null && p.Value.ValueKind == JsonValueKind.Number &&
            p.Value.TryGetInt32(out int tIdx) && tIdx >= 0)
        {
            string? terrLabel = FormatTerritoryLabel(view, tIdx);
            if (terrLabel != null) return "Territory=" + terrLabel;
        }
        if (p.Name == "EntityName" && p.Value.ValueKind == JsonValueKind.String)
        {
            string rawName = p.Value.GetString()?.Replace('\n', ' ').Replace('\r', ' ') ?? string.Empty;
            return "EntityName=" + MapIdentity.Name(rawName, rawName);
        }
        if (p.Name == "TileIndex" && view?.Meta?.WorldWidth > 0 && p.Value.ValueKind == JsonValueKind.Number &&
            p.Value.TryGetInt32(out int ti) && ti >= 0)
        {
            int w = view.Meta.WorldWidth;
            return $"TileIndex={ti} ({ti % w},{ti / w})";
        }
        return p.Name + "=" + Display(p.Value, view, p.Name);
    }

    private static string AppendCanBuildFirstSettlementContext(string result, TurnNotificationDto n, EmpireCompleteHumanView view)
    {
        if (result.Contains("does not verify dry-land site availability", StringComparison.OrdinalIgnoreCase))
            return result;
        ulong armyGuid = 0UL;
        string? rawGuid = TryReadStringField(n, "ArmyGUID") ?? TryReadStringField(n, "ArmyGuid");
        if (!string.IsNullOrWhiteSpace(rawGuid))
            ulong.TryParse(rawGuid, NumberStyles.None, CultureInfo.InvariantCulture, out armyGuid);
        if (armyGuid == 0UL && n.Payload != null)
        {
            if ((n.Payload.TryGetValue("ArmyGUID", out object? pv) || n.Payload.TryGetValue("ArmyGuid", out pv)) && pv != null)
            {
                var el = Json(pv);
                if (el.ValueKind == JsonValueKind.Number) el.TryGetUInt64(out armyGuid);
            }
        }
        string armyText = armyGuid > 0UL &&
                          view.Military?.OwnArmies?.Where(a => a != null && a.ArmyGuid == armyGuid).Take(2).ToArray() is [var ownArmy] &&
                          ownArmy.IsOnWater
            ? $"Army {armyGuid} is currently embarked on water (cannot found on sea — requires dry land); "
            : string.Empty;
        return result + $" ({armyText}native alert fires for any unestablished empire and does not verify dry-land site availability or reachability)";
    }
}
