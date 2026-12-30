using System.Globalization;
using System.Text;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

internal static partial class LiveEmpirePreviewPanel
{
    private static bool TryParseStatusFxSelector(string[] parts, out NativeEmpireQueryRequest? template)
    {
        template = null;
        if (parts.Length == 2 &&
            parts[0].Equals("status_fx", StringComparison.OrdinalIgnoreCase) &&
            TryParsePositiveGuid(parts[1], out ulong entityGuid))
        {
            template = new NativeEmpireQueryRequest
            {
                Kind = EmpirePreviewChecks.StatusEffectsKind,
                EntityGuid = entityGuid
            };
            return true;
        }
        return false;
    }

    private static bool TryParseEmpirePropSelector(string[] parts, out NativeEmpireQueryRequest? template)
    {
        template = null;
        if (parts.Length == 2 &&
            parts[0].Equals("prop", StringComparison.OrdinalIgnoreCase) &&
            IsCleanIdentifier(parts[1]))
        {
            template = new NativeEmpireQueryRequest
            {
                Kind = EmpirePreviewChecks.PropertyBreakdownKind,
                PropertyName = parts[1]
            };
            return true;
        }
        return false;
    }

    private static bool TryParseFortificationSelector(string[] parts, out NativeEmpireQueryRequest? template)
    {
        template = null;
        if (parts.Length == 3 &&
            parts[1].Equals("fortification", StringComparison.OrdinalIgnoreCase) &&
            TryParsePositiveGuid(parts[0], out ulong fortCity) &&
            TryParsePositiveGuid(parts[2], out ulong districtGuid))
        {
            template = new NativeEmpireQueryRequest
            {
                Kind = EmpirePreviewChecks.FortificationBreakdownKind,
                SettlementGuid = fortCity,
                DistrictGuid = districtGuid
            };
            return true;
        }
        return false;
    }

    private static bool TryParseExtendedCitiesSelector(string raw, out NativeEmpireQueryRequest? template)
    {
        template = null;
        string[] parts = raw.Split(':', StringSplitOptions.TrimEntries);

        if (TryParseStatusFxSelector(parts, out template))
            return true;

        if ((template = EmpireNativeBreakdownPanels.BuildPropertyBreakdownRequest("cities", raw)) != null)
            return true;

        if ((parts.Length is 3 or 4) &&
            parts[1].Equals("prop", StringComparison.OrdinalIgnoreCase) &&
            TryParsePositiveGuid(parts[0], out ulong propCity) &&
            IsCleanIdentifier(parts[2]))
        {
            string? subProp = null;
            if (parts.Length == 4)
            {
                if (!IsCleanIdentifier(parts[3])) return false;
                subProp = parts[3];
            }
            template = new NativeEmpireQueryRequest
            {
                Kind = EmpirePreviewChecks.PropertyBreakdownKind,
                EntityGuid = propCity,
                PropertyName = parts[2],
                SubPropertyName = subProp
            };
            return true;
        }

        if (parts.Length == 4 &&
            parts[1].Equals("district_fail", StringComparison.OrdinalIgnoreCase) &&
            TryParsePositiveGuid(parts[0], out ulong failCity) &&
            IsCleanIdentifier(parts[2]) &&
            !string.IsNullOrWhiteSpace(parts[3]))
        {
            string[] tileTokens = parts[3].Split(',', StringSplitOptions.TrimEntries);
            if (tileTokens.Length == 0) return false;
            var tiles = new List<int>(tileTokens.Length);
            var seen = new HashSet<int>();
            for (int i = 0; i < tileTokens.Length; i++)
            {
                if (!TryParseNonNegativeInt(tileTokens[i], out int tile) || !seen.Add(tile))
                    return false;
                tiles.Add(tile);
            }
            template = new NativeEmpireQueryRequest
            {
                Kind = EmpirePreviewChecks.DistrictFailuresKind,
                SettlementGuid = failCity,
                DefinitionName = parts[2],
                TileIndices = tiles
            };
            return true;
        }

        if (TryParseFortificationSelector(parts, out template))
            return true;

        return false;
    }

    private static bool TryParseExtendedDiplomacyOrMinorsSelector(string raw, out NativeEmpireQueryRequest? template)
    {
        template = null;
        string[] parts = raw.Split(':', StringSplitOptions.TrimEntries);
        if (parts.Length != 4 ||
            !parts[0].Equals("minor", StringComparison.OrdinalIgnoreCase) ||
            !TryParseNonNegativeInt(parts[1], out int minorId))
        {
            return false;
        }

        if (parts[2].Equals("tendency", StringComparison.OrdinalIgnoreCase) &&
            IsCleanIdentifier(parts[3]))
        {
            template = new NativeEmpireQueryRequest
            {
                Kind = EmpirePreviewChecks.MinorTendencyKind,
                MinorEmpireIndex = minorId,
                AxisName = parts[3]
            };
            return true;
        }

        if (parts[2].Equals("treaty", StringComparison.OrdinalIgnoreCase) &&
            IsCleanIdentifier(parts[3]))
        {
            template = new NativeEmpireQueryRequest
            {
                Kind = EmpirePreviewChecks.MinorTreatyEffectsKind,
                MinorEmpireIndex = minorId,
                MinorTreatyName = parts[3]
            };
            return true;
        }

        return false;
    }

    private static bool TryParseExtendedTabSelector(string normTab, string raw, out NativeEmpireQueryRequest? template)
    {
        template = null;
        string[] parts = raw.Split(':', StringSplitOptions.TrimEntries);

        switch (normTab)
        {
            case "economy":
            case "resources":
            {
                if (TryParseEmpirePropSelector(parts, out template) ||
                    (template = EmpireNativeBreakdownPanels.BuildPropertyBreakdownRequest(normTab, raw)) != null)
                    return true;

                if (parts.Length == 2 &&
                    parts[0].Equals("deposit", StringComparison.OrdinalIgnoreCase) &&
                    TryParseNonNegativeInt(parts[1], out int depositTile))
                {
                    template = new NativeEmpireQueryRequest
                    {
                        Kind = EmpirePreviewChecks.DepositExtractionKind,
                        TileIndex = depositTile
                    };
                    return true;
                }

                if (parts.Length == 2 &&
                    parts[0].Equals("trade_node", StringComparison.OrdinalIgnoreCase) &&
                    TryParseNonNegativeInt(parts[1], out int territoryIdx))
                {
                    template = new NativeEmpireQueryRequest
                    {
                        Kind = EmpirePreviewChecks.TradeRoadsKind,
                        TerritoryIndex = territoryIdx
                    };
                    return true;
                }
                return false;
            }

            case "trade":
            {
                if (parts.Length == 2 &&
                    parts[0].Equals("trade_node", StringComparison.OrdinalIgnoreCase) &&
                    TryParseNonNegativeInt(parts[1], out int tradeTerritoryIdx))
                {
                    template = new NativeEmpireQueryRequest
                    {
                        Kind = EmpirePreviewChecks.TradeRoadsKind,
                        TerritoryIndex = tradeTerritoryIdx
                    };
                    return true;
                }
                return false;
            }

            case "military":
            {
                if (TryParseStatusFxSelector(parts, out template))
                    return true;

                if (TryParseFortificationSelector(parts, out template))
                    return true;

                if (parts.Length == 2 &&
                    parts[0].Equals("unit_props", StringComparison.OrdinalIgnoreCase) &&
                    TryParsePositiveGuid(parts[1], out ulong unitPropsGuid))
                {
                    template = new NativeEmpireQueryRequest
                    {
                        Kind = EmpirePreviewChecks.UnitPropertiesKind,
                        UnitGuid = unitPropsGuid
                    };
                    return true;
                }

                if ((parts.Length is 2 or 3) &&
                    parts[0].Equals("unit_def", StringComparison.OrdinalIgnoreCase) &&
                    IsCleanIdentifier(parts[1]))
                {
                    ulong? cityGuid = null;
                    if (parts.Length == 3)
                    {
                        if (!TryParsePositiveGuid(parts[2], out ulong parsedCity))
                            return false;
                        cityGuid = parsedCity;
                    }
                    template = new NativeEmpireQueryRequest
                    {
                        Kind = EmpirePreviewChecks.UnitPropertiesKind,
                        DefinitionName = parts[1],
                        SettlementGuid = cityGuid,
                        ContextGuid = cityGuid
                    };
                    return true;
                }

                if (parts.Length == 2 &&
                    parts[0].Equals("veterancy", StringComparison.OrdinalIgnoreCase) &&
                    TryParsePositiveGuid(parts[1], out ulong vetUnitGuid))
                {
                    template = new NativeEmpireQueryRequest
                    {
                        Kind = EmpirePreviewChecks.UnitVeterancyKind,
                        UnitGuid = vetUnitGuid
                    };
                    return true;
                }
                return false;
            }

            case "empire":
                return TryParseStatusFxSelector(parts, out template) ||
                       TryParseEmpirePropSelector(parts, out template) ||
                       (template = EmpireNativeBreakdownPanels.BuildPropertyBreakdownRequest(normTab, raw)) != null;

            default:
                return false;
        }
    }

    private static void BindExtendedContextFromView(EmpireCompleteHumanView view, NativeEmpireQueryRequest req)
    {
        if (req.Kind==EmpirePreviewChecks.MinorTreatyEffectsKind &&
            EmpirePreviewChecks.ValidMinorTreatyName(view.Diplomacy?.MinorTreatyNames,req.MinorTreatyName))
        {
            req.MinorTreatyName=view.Diplomacy!.MinorTreatyNames!.Single(t=>
                string.Equals(t,req.MinorTreatyName,StringComparison.OrdinalIgnoreCase));
        }
        if (req.Kind == EmpirePreviewChecks.PropertyBreakdownKind &&
            !req.EntityGuid.HasValue &&
            view.Meta.EmpireGuid != 0UL)
        {
            req.EntityGuid = view.Meta.EmpireGuid;
        }
    }

    private static string ExplainExtendedOutOfScope(string kind) => kind switch
    {
        EmpirePreviewChecks.PropertyBreakdownKind =>
            "Selected entity is not owned by your seat or property name is missing.",
        EmpirePreviewChecks.DistrictFailuresKind =>
            "Selected settlement is not owned by your seat, or one or more requested tiles are unexplored or outside that settlement's territories.",
        EmpirePreviewChecks.FortificationBreakdownKind =>
            "Select a district listed for this city in your own built_districts panel. Battle forecasts are separate. For a visible foreign district, read the tile with map_hex. No private fortification breakdown is available.",
        EmpirePreviewChecks.DepositExtractionKind =>
            "Selected tile does not hold an explored, revealed resource deposit that is owned by your seat or currently live-visible.",
        EmpirePreviewChecks.TradeRoadsKind =>
            "Selected territory or trade node has not been explored by your seat.",
        EmpirePreviewChecks.MinorTendencyKind =>
            "Selected minor faction is not currently known to your seat or ideology axis name is missing.",
        EmpirePreviewChecks.MinorTreatyEffectsKind =>
            "Selected minor faction is not currently known to your seat or treaty name is invalid.",
        EmpirePreviewChecks.UnitPropertiesKind =>
            "Selected unit or context settlement/empire is not owned by your seat.",
        EmpirePreviewChecks.UnitVeterancyKind =>
            "Selected unit is not owned by your seat.",
        EmpirePreviewChecks.StatusEffectsKind =>
            "Selected entity is not owned by your seat.",
        _ => "Preview selection is out of scope for your current seat."
    };

    /// <summary>
    /// R30 (P0-3): When <c>veterancy:&lt;id&gt;</c> or <c>unit_props:&lt;id&gt;</c> fails <c>CanQuery</c>,
    /// check strictly whether <paramref name="unitGuid"/> belongs to an OWN tactical <c>BattleUnitGuid</c>
    /// (<c>EmpireIndex == viewer</c>) in a viewer-participating <c>ActiveBattle</c> (fail-closed for foreign
    /// or non-participating battles so foreign IDs are never leaked).
    /// </summary>
    private static string? TryBuildOwnBattleUnitOutOfScopeHint(
        EmpireCompleteHumanView view, int viewer, string kind, ulong? unitGuid)
    {
        if (kind is not (EmpirePreviewChecks.UnitVeterancyKind or EmpirePreviewChecks.UnitPropertiesKind) ||
            !unitGuid.HasValue || unitGuid.Value == 0UL ||
            viewer < 0 || viewer != view.Meta.EmpireIndex ||
            view.Military?.ActiveBattles == null || view.Military.ActiveBattles.Count == 0)
            return null;

        ulong battleUnitId = unitGuid.Value;
        BattleCompleteState? matchedBattle = null;
        BattleReportUnitDto? matchedReport = null;

        foreach (var battle in view.Military.ActiveBattles)
        {
            if (battle == null || battle.BattleGuid == 0UL) continue;
            bool viewerParticipates = battle.ViewerTurn?.EmpireIndex == viewer ||
                                      battle.AttackerEmpireIndex == viewer ||
                                      battle.DefenderEmpireIndex == viewer;
            if (!viewerParticipates) continue;

            var bu = battle.BattleUnits?.FirstOrDefault(u =>
                u != null && u.OwnBattleUnitGuid == battleUnitId && u.EmpireIndex == viewer);
            var ru = battle.Report?.Units?.FirstOrDefault(u =>
                u != null && u.BattleUnitGuid == battleUnitId && u.EmpireIndex == viewer);
            if (bu == null && ru == null) continue;

            if (matchedBattle != null && matchedBattle.BattleGuid != battle.BattleGuid)
                return null;
            matchedBattle = battle;
            matchedReport = ru;
        }

        if (matchedBattle == null) return null;

        string selectorPrefix = kind == EmpirePreviewChecks.UnitVeterancyKind ? "veterancy" : "unit_props";
        string buStr = battleUnitId.ToString(CultureInfo.InvariantCulture);
        string battleStr = matchedBattle.BattleGuid.ToString(CultureInfo.InvariantCulture);

        if (matchedReport != null && matchedReport.UnitGuid > 0UL &&
            ViewerUnitFacts.TryLocate(view, matchedReport.UnitGuid, out _, out _))
        {
            string stratStr = matchedReport.UnitGuid.ToString(CultureInfo.InvariantCulture);
            string altSelector = kind == EmpirePreviewChecks.UnitVeterancyKind
                ? $"`unit:{stratStr}` or `veterancy:{stratStr}`"
                : $"`unit:{stratStr}`, `unit_props:{stratStr}`, or `veterancy:{stratStr}`";
            return $"`{buStr}` is a tactical BattleUnit `[bu={buStr}]` in `battle:{battleStr}`, not a strategic `OwnArmies` unitId. " +
                   $"Inspect this tactical unit via `view_panel(tab=\"military\", targetId=\"unit:{buStr}\")`, " +
                   $"or query its linked strategic unit via {altSelector}.";
        }

        return $"`{buStr}` is a tactical BattleUnit `[bu={buStr}]` in `battle:{battleStr}` with no linked strategic `OwnArmies` unit " +
               $"(e.g. virtual city militia/garrison), so strategic `{selectorPrefix}:<strategicUnitId>` preview does not apply. " +
               $"Inspect this tactical unit via `view_panel(tab=\"military\", targetId=\"unit:{buStr}\")` or `battle:{battleStr}`.";
    }

    /// <summary>
    /// R30 (P0-3): Read-only offline snapshot fallback for <c>veterancy:&lt;strategicUnitId&gt;</c>
    /// when <c>CanQuery</c> passed and no live bridge query callback is attached.
    /// </summary>
    private static ToolProcessOutcome? TryReadOfflineUnitVeterancy(
        EmpireCompleteHumanView view,
        NativeEmpireQueryRequest req,
        string key,
        string? page)
    {
        if (!req.UnitGuid.HasValue || req.UnitGuid.Value == 0UL ||
            !ViewerUnitFacts.TryLocate(view, req.UnitGuid.Value, out var army, out var unit))
            return null;

        ulong unitId = req.UnitGuid.Value;
        string unitName = !string.IsNullOrWhiteSpace(unit.LocalizedName) && !string.IsNullOrWhiteSpace(unit.DefinitionName) &&
                          !string.Equals(unit.LocalizedName, unit.DefinitionName, StringComparison.OrdinalIgnoreCase)
            ? $"{unit.LocalizedName} (`{unit.DefinitionName}`)"
            : (!string.IsNullOrWhiteSpace(unit.LocalizedName) ? unit.LocalizedName
                : (!string.IsNullOrWhiteSpace(unit.DefinitionName) ? unit.DefinitionName : "Unknown"));

        string vetText = ViewerUnitFacts.Number(unit.VeterancyLevel);
        string xpText = ViewerUnitFacts.Number(unit.Experience);
        string maxLevelText = unit.OwnCondition?.IsMaxVeterancyLevel is bool isMax
            ? (isMax ? "true" : "false")
            : "Unknown";
        string xpToNextText = unit.OwnCondition?.IsMaxVeterancyLevel == true
            ? "MaxLevel (0)"
            : (unit.OwnCondition?.ExperienceToNextLevelExact is decimal xpRem
                ? xpRem.ToString("0.###", CultureInfo.InvariantCulture)
                : "Unknown");
        string thresholdText = unit.OwnCondition?.ExperienceThresholdExact is decimal xpThr
            ? xpThr.ToString("0.###", CultureInfo.InvariantCulture)
            : "Unknown";

        var sb = new StringBuilder(384);
        sb.AppendLine($"## Unit Veterancy Snapshot (Offline Read-Only): {unitName} (`unitId={unitId}`, `armyId={army.ArmyGuid}`) (Turn {view.Meta.Turn}, Frame {view.Meta.SandboxFrame})");
        sb.AppendLine($"- **VeterancyLevel**: `{vetText}` | **IsMaxLevel**: `{maxLevelText}`");
        sb.AppendLine($"- **XP**: `{xpText}` | **ExperienceToNextLevel**: `{xpToNextText}` | **ExperienceThreshold**: `{thresholdText}`");
        sb.AppendLine("- **AlreadyAppliedEffects** / **NextEffectsToUnlock**: Unavailable in offline snapshot — a live bridge connection is required to evaluate native veterancy effect lists.");
        sb.AppendLine("Read-only offline snapshot preview. No order sent.");

        string text = sb.ToString().TrimEnd();
        if (!PanelPages.ReadSelection(text, page, out var paged, city: false))
            return new(false, paged, new(), view, "InvalidPage", key);
        return new(true, paged, new(), view, TargetKey: key);
    }
}
