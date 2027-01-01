using System.Globalization;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator.Tools;

internal static class LiveCombatPreviewPanel
{
    internal static bool IsInstantBattlePreviewCall(string? toolName, Dictionary<string, string>? args) =>
        string.Equals(toolName, "view_panel", StringComparison.OrdinalIgnoreCase) &&
        args != null &&
        TryParseSelector(args.GetValueOrDefault("tab"), args.GetValueOrDefault("targetId"), out var req) &&
        req?.Kind == CombatPreviewChecks.InstantBattleKind;

    internal static void StripInstantPreviewFromPalette(DynamicToolPaletteSnapshot palette)
    {
        int panelIdx = palette.ActiveToolNames.IndexOf("view_panel");
        if (panelIdx < 0) return;
        var panelTool = System.Text.Json.JsonSerializer.SerializeToNode(palette.OpenAiTools[panelIdx])!;
        var descNode = panelTool["function"]?["parameters"]?["properties"]?["targetId"]?["description"];
        if (descNode != null)
            panelTool["function"]!["parameters"]!["properties"]!["targetId"]!["description"] =
                descNode.GetValue<string>().Replace("|:instant[:assault|:sortie]", "", StringComparison.Ordinal);
        palette.OpenAiTools[panelIdx] = panelTool;
    }

    private static bool TryGuid(string raw, out ulong guid) =>
        ulong.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out guid) && guid > 0UL;

    private static bool TryNonNegInt(string raw, out int value) =>
        int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out value) && value >= 0;

    private static bool TryTileOrCoords(string raw, EmpireCompleteHumanView? view, out int? tileIndex)
    {
        tileIndex = null;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        if (TryNonNegInt(raw, out int flat))
        {
            tileIndex = flat;
            return true;
        }
        int comma = raw.IndexOf(',');
        if (comma <= 0 || comma != raw.LastIndexOf(',')) return false;
        string left = raw[..comma].Trim();
        string right = raw[(comma + 1)..].Trim();
        if (!TryNonNegInt(left, out int col) || !TryNonNegInt(right, out int row))
            return false;
        if (view == null)
            return true;
        if (view.Meta == null || view.Meta.WorldWidth <= 0 || view.Meta.WorldHeight <= 0 ||
            col >= view.Meta.WorldWidth || row >= view.Meta.WorldHeight)
            return false;
        tileIndex = row * view.Meta.WorldWidth + col;
        return true;
    }

    private static bool TryNormalizeInfiltrationType(string raw, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        string trimmed = raw.Trim();
        if (trimmed.Equals("None", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("Count", StringComparison.OrdinalIgnoreCase))
            return false;

        string candidate = trimmed.ToLowerInvariant() switch
        {
            "watchcity" or "watch_city" => "WatchCity",
            "manipulatecity" or "manipulate_city" => "ManipulateCity",
            "exploitdistrict" or "exploit_district" => "ExploitDistrict",
            "disruptdistrict" or "disrupt_district" => "DisruptDistrict",
            "trackarmy" or "track_army" => "TrackArmy",
            "disorganizearmy" or "disorganize_army" => "DisorganizeArmy",
            "stealtrade" or "steal_trade" => "StealTrade",
            "armydecoy" or "create_army_decoy" => "ArmyDecoy",
            _ => trimmed
        };

        if (!FormationButtonChecks.Identifier(candidate) || char.IsDigit(candidate[0]))
            return false;

        normalized = candidate;
        return true;
    }

    internal static bool TryParseSelector(string? tab, string? targetId, out NativeCombatQueryRequest? template) =>
        TryParseSelector(tab, targetId, null, out template);

    internal static bool TryParseSelector(string? tab, string? targetId, EmpireCompleteHumanView? view, out NativeCombatQueryRequest? template)
    {
        template = null;
        if (string.IsNullOrWhiteSpace(tab) || string.IsNullOrWhiteSpace(targetId))
            return false;

        string tabLower = tab.Trim().ToLowerInvariant();
        string[] parts = targetId.Trim().Split(':', StringSplitOptions.TrimEntries);
        if (parts.Length < 2)
            return false;

        if (tabLower == "territories")
        {
            if (parts.Length == 2 && TryNonNegInt(parts[1], out int terrIndex))
            {
                if (parts[0].Equals("stealth", StringComparison.OrdinalIgnoreCase))
                {
                    template = new NativeCombatQueryRequest
                    {
                        Kind = CombatPreviewChecks.TerritoryStealthKind,
                        TerritoryIndex = terrIndex
                    };
                    return true;
                }
                if (parts[0].Equals("stealth_breakdown", StringComparison.OrdinalIgnoreCase))
                {
                    template = new NativeCombatQueryRequest
                    {
                        Kind = CombatPreviewChecks.TerritoryStealthBreakdownKind,
                        TerritoryIndex = terrIndex
                    };
                    return true;
                }
            }
            return false;
        }

        if (tabLower != "military")
            return false;

        string head = parts[0].ToLowerInvariant();
        switch (head)
        {
            case "battle":
            {
                if (parts.Length < 3 || !TryGuid(parts[1], out ulong battleId))
                    return false;
                string sub = parts[2].ToLowerInvariant();
                if (sub == "retreat" && parts.Length == 3)
                {
                    template = new NativeCombatQueryRequest
                    {
                        Kind = CombatPreviewChecks.RetreatKind,
                        BattleGuid = battleId
                    };
                    return true;
                }
                if (sub == "instant" && parts.Length is 3 or 4)
                {
                    string? battleType = parts.Length == 3
                        ? null
                        : parts[3].ToLowerInvariant() switch
                        {
                            "normal" => "Normal",
                            "assault" or "plannedassault" => "PlannedAssault",
                            "sortie" or "plannedsortie" => "PlannedSortie",
                            _ => null
                        };
                    if (parts.Length==4 && battleType == null) return false;
                    template = new NativeCombatQueryRequest
                    {
                        Kind = CombatPreviewChecks.InstantBattleKind,
                        BattleGuid = battleId,
                        BattleType = battleType
                    };
                    return true;
                }
                if (sub == "join" && parts.Length == 5 &&
                    TryGuid(parts[3], out ulong joinArmyId) &&
                    TryTileOrCoords(parts[4], view, out int? joinTileIndex))
                {
                    template = new NativeCombatQueryRequest
                    {
                        Kind = CombatPreviewChecks.JoinBattleKind,
                        BattleGuid = battleId,
                        ArmyGuid = joinArmyId,
                        TileIndex = joinTileIndex
                    };
                    return true;
                }
                return false;
            }

            case "patrol":
            {
                if (parts.Length != 2 || !TryGuid(parts[1], out ulong squadronId))
                    return false;
                template = new NativeCombatQueryRequest
                {
                    Kind = CombatPreviewChecks.SquadronPatrolKind,
                    SquadronGuid = squadronId
                };
                return true;
            }

            case "airport":
            {
                if (parts.Length != 4 ||
                    !TryGuid(parts[1], out ulong armyId) ||
                    !TryTileOrCoords(parts[2], view, out int? depTile) ||
                    !TryTileOrCoords(parts[3], view, out int? arrTile))
                    return false;
                template = new NativeCombatQueryRequest
                {
                    Kind = CombatPreviewChecks.UseAirportKind,
                    ArmyGuid = armyId,
                    DepartureTileIndex = depTile,
                    ArrivalTileIndex = arrTile
                };
                return true;
            }

            case "ransack":
            {
                if (parts.Length != 3 ||
                    !TryGuid(parts[1], out ulong armyId) ||
                    !TryNonNegInt(parts[2], out int terrIndex))
                    return false;
                template = new NativeCombatQueryRequest
                {
                    Kind = CombatPreviewChecks.RansackTargetsKind,
                    ArmyGuid = armyId,
                    TerritoryIndex = terrIndex
                };
                return true;
            }

            case "infiltrate":
            {
                if (parts.Length != 3 ||
                    !TryGuid(parts[1], out ulong armyId) ||
                    !TryNonNegInt(parts[2], out int terrIndex))
                    return false;
                template = new NativeCombatQueryRequest
                {
                    Kind = CombatPreviewChecks.InfiltrationCandidatesKind,
                    ArmyGuid = armyId,
                    TerritoryIndex = terrIndex
                };
                return true;
            }

            case "infiltrate_fx":
            {
                if (parts.Length == 3 &&
                    parts[1].Equals("active", StringComparison.OrdinalIgnoreCase))
                {
                    if (TryGuid(parts[2], out ulong activeArmyId))
                    {
                        template = new NativeCombatQueryRequest
                        {
                            Kind = CombatPreviewChecks.InfiltrationEffectsKind,
                            ArmyGuid = activeArmyId
                        };
                        return true;
                    }
                    if (TryNonNegInt(parts[2], out int infoIndex))
                    {
                        template = new NativeCombatQueryRequest
                        {
                            Kind = CombatPreviewChecks.InfiltrationEffectsKind,
                            InfiltrationInfoIndex = infoIndex
                        };
                        return true;
                    }
                    return false;
                }
                if (parts.Length == 4 &&
                    parts[1].Equals("active", StringComparison.OrdinalIgnoreCase) &&
                    parts[2].Equals("army", StringComparison.OrdinalIgnoreCase) &&
                    TryGuid(parts[3], out ulong activeArmyId4))
                {
                    template = new NativeCombatQueryRequest
                    {
                        Kind = CombatPreviewChecks.InfiltrationEffectsKind,
                        ArmyGuid = activeArmyId4
                    };
                    return true;
                }
                if (parts.Length == 4 &&
                    TryGuid(parts[1], out ulong armyId4) &&
                    TryNormalizeInfiltrationType(parts[2], out string infType4) &&
                    TryTileOrCoords(parts[3], view, out int? tile4))
                {
                    template = new NativeCombatQueryRequest
                    {
                        Kind = CombatPreviewChecks.InfiltrationEffectsKind,
                        ArmyGuid = armyId4,
                        InfiltrationType = infType4,
                        TileIndex = tile4
                    };
                    return true;
                }
                if (parts.Length == 5 &&
                    TryGuid(parts[1], out ulong armyId5) &&
                    TryGuid(parts[2], out ulong unitId5) &&
                    TryNormalizeInfiltrationType(parts[3], out string infType5) &&
                    TryTileOrCoords(parts[4], view, out int? tile5))
                {
                    template = new NativeCombatQueryRequest
                    {
                        Kind = CombatPreviewChecks.InfiltrationEffectsKind,
                        ArmyGuid = armyId5,
                        UnitGuid = unitId5,
                        InfiltrationType = infType5,
                        TileIndex = tile5
                    };
                    return true;
                }
                return false;
            }

            case "stealth":
            {
                if (parts.Length == 3 &&
                    parts[1].Equals("squadron", StringComparison.OrdinalIgnoreCase) &&
                    TryGuid(parts[2], out ulong sqId))
                {
                    template = new NativeCombatQueryRequest
                    {
                        Kind = CombatPreviewChecks.StealthRegenKind,
                        SquadronGuid = sqId
                    };
                    return true;
                }
                if (parts.Length != 2 || !TryGuid(parts[1], out ulong colId))
                    return false;
                bool isSquadron = view != null &&
                    !CombatPreviewChecks.OwnsArmy(view, colId) &&
                    CombatPreviewChecks.OwnsSquadron(view, colId);
                template = new NativeCombatQueryRequest
                {
                    Kind = CombatPreviewChecks.StealthRegenKind,
                    ArmyGuid = isSquadron ? (ulong?)null : colId,
                    SquadronGuid = isSquadron ? (ulong?)colId : null
                };
                return true;
            }

            case "stealth_detection":
            {
                if (parts.Length != 2 || !TryNonNegInt(parts[1], out int detTerrIndex))
                    return false;
                template = new NativeCombatQueryRequest
                {
                    Kind = CombatPreviewChecks.TerritoryStealthKind,
                    TerritoryIndex = detTerrIndex
                };
                return true;
            }

            case "cut_forest":
            {
                if (parts.Length != 2 || !TryGuid(parts[1], out ulong armyId))
                    return false;
                template = new NativeCombatQueryRequest
                {
                    Kind = CombatPreviewChecks.CutForestKind,
                    ArmyGuid = armyId
                };
                return true;
            }

            case "anti_air":
            {
                if (parts.Length == 2 && TryNonNegInt(parts[1], out int aaTerr2))
                {
                    template = new NativeCombatQueryRequest
                    {
                        Kind = CombatPreviewChecks.AntiAirKind,
                        TerritoryIndex = aaTerr2
                    };
                    return true;
                }
                if (parts.Length == 3 &&
                    TryNonNegInt(parts[1], out int aaTerr3) &&
                    TryNonNegInt(parts[2], out int aaEmp3))
                {
                    template = new NativeCombatQueryRequest
                    {
                        Kind = CombatPreviewChecks.AntiAirKind,
                        TerritoryIndex = aaTerr3,
                        EmpireIndex = aaEmp3
                    };
                    return true;
                }
                return false;
            }

            case "ransack_trade":
            {
                if (parts.Length != 2 || !TryTileOrCoords(parts[1], view, out int? rtTile))
                    return false;
                template = new NativeCombatQueryRequest
                {
                    Kind = CombatPreviewChecks.RansackTradeNodeKind,
                    TileIndex = rtTile
                };
                return true;
            }

            case "steal_target":
            {
                if (parts.Length != 3 ||
                    !TryGuid(parts[1], out ulong stArmy) ||
                    !TryNonNegInt(parts[2], out int stTerr))
                    return false;
                template = new NativeCombatQueryRequest
                {
                    Kind = CombatPreviewChecks.StealTargetKind,
                    ArmyGuid = stArmy,
                    TerritoryIndex = stTerr
                };
                return true;
            }

            case "leech":
            {
                if (parts.Length != 3 ||
                    !TryGuid(parts[1], out ulong leechArmy) ||
                    !TryNonNegInt(parts[2], out int leechTerr))
                    return false;
                template = new NativeCombatQueryRequest
                {
                    Kind = CombatPreviewChecks.LeechTargetsKind,
                    ArmyGuid = leechArmy,
                    TerritoryIndex = leechTerr
                };
                return true;
            }

            case "stealing_trade":
            {
                if (parts.Length == 3 &&
                    parts[1].Equals("army", StringComparison.OrdinalIgnoreCase) &&
                    TryGuid(parts[2], out ulong tradeArmyId))
                {
                    template = new NativeCombatQueryRequest
                    {
                        Kind = CombatPreviewChecks.StealingTradeKind,
                        ArmyGuid = tradeArmyId
                    };
                    return true;
                }
                if (parts.Length == 2 && TryNonNegInt(parts[1], out int infoIdx))
                {
                    template = new NativeCombatQueryRequest
                    {
                        Kind = CombatPreviewChecks.StealingTradeKind,
                        StealingTradeInfoIndex = infoIdx
                    };
                    return true;
                }
                return false;
            }

            case "manipulated":
            {
                if (parts.Length != 2 || !TryGuid(parts[1], out ulong cityId))
                    return false;
                template = new NativeCombatQueryRequest
                {
                    Kind = CombatPreviewChecks.ManipulatedStatusKind,
                    SettlementGuid = cityId
                };
                return true;
            }

            case "nuclear":
            {
                if (parts.Length == 2 && TryGuid(parts[1], out ulong nukeSq2))
                {
                    template = new NativeCombatQueryRequest
                    {
                        Kind = CombatPreviewChecks.NuclearReadinessKind,
                        SquadronGuid = nukeSq2
                    };
                    return true;
                }
                if (parts.Length == 3 &&
                    TryGuid(parts[1], out ulong nukeSq3) &&
                    TryTileOrCoords(parts[2], view, out int? nukeTile))
                {
                    template = new NativeCombatQueryRequest
                    {
                        Kind = CombatPreviewChecks.NuclearReadinessKind,
                        SquadronGuid = nukeSq3,
                        TileIndex = nukeTile
                    };
                    return true;
                }
                return false;
            }

            default:
                return false;
        }
    }

    private static string? CheckScope(EmpireCompleteHumanView view, NativeCombatQueryRequest req)
    {
        switch (req.Kind)
        {
            case CombatPreviewChecks.RetreatKind:
                if (req.BattleGuid is not ulong retreatBattle || !CombatPreviewChecks.ParticipatesInBattle(view, retreatBattle))
                    return $"Battle `{req.BattleGuid}` is not an active battle for your seat.";
                var retreat=TacticalGuard.Find(view,retreatBattle);
                if (BattleViewerProjection.RetreatVisible(retreat,view.Meta.EmpireIndex))return null;
                return retreat?.BattleState==BattlePhase.StateConfirmation && TacticalGuard.Confirmation(retreat,view.Meta.EmpireIndex)==true
                    ? "Your confirmation is recorded. The retreat button is hidden. Wait for a new phase."
                    : "No retreat selection is currently visible for this participant. Refresh the battle panel.";

            case CombatPreviewChecks.InstantBattleKind:
            {
                if (req.BattleGuid is not ulong instantBattle || !CombatPreviewChecks.ParticipatesInBattle(view, instantBattle))
                    return $"Battle `{req.BattleGuid}` is not an active battle for your seat.";
                var battle = TacticalGuard.Find(view, instantBattle);
                if (battle?.ViewerTurn?.RequireManualBattles == true)
                    return "Instant battle preview is disabled in manual-battle mode. Do not retry.";
                if (battle?.CanHumanInstantResolve != true || battle.Report?.CanHumanInstantResolve == false)
                    return $"Instant battle preview is unavailable for battle `{instantBattle}` (CanHumanInstantResolve={battle?.CanHumanInstantResolve?.ToString() ?? "unknown"}). Do not retry.";
                var mode=CombatPreviewChecks.InstantMode(view,instantBattle);
                if(mode==null || (req.BattleType!=null && req.BattleType!=mode))
                    return "This preview is unavailable for the current battle phase.";
                req.BattleType=mode;
                return null;
            }

            case CombatPreviewChecks.JoinBattleKind:
                if (req.ArmyGuid is not ulong joinArmy || !CombatPreviewChecks.OwnsArmy(view, joinArmy))
                    return $"Own army `{req.ArmyGuid}` was not found in your current roster.";
                if (req.BattleGuid is not ulong joinBattle || !CombatPreviewChecks.VisibleBattle(view, joinBattle))
                    return $"Battle `{req.BattleGuid}` is not an active visible battle.";
                if (req.TileIndex is not int joinTile || !CombatPreviewChecks.ExploredTile(view, joinTile))
                    return $"Tile `{req.TileIndex}` is not an explored tile in your current map view.";
                return null;

            case CombatPreviewChecks.SquadronPatrolKind:
                return req.SquadronGuid is ulong sqGuid && CombatPreviewChecks.OwnsSquadron(view, sqGuid)
                    ? null
                    : $"Own squadron `{req.SquadronGuid}` was not found in your current air roster.";

            case CombatPreviewChecks.UseAirportKind:
                if (req.ArmyGuid is not ulong airArmy || !CombatPreviewChecks.OwnsArmy(view, airArmy))
                    return $"Own army `{req.ArmyGuid}` was not found in your current roster.";
                if (req.DepartureTileIndex is not int depTile || !CombatPreviewChecks.CanInspectAirportTile(view, depTile))
                    return $"Departure tile `{req.DepartureTileIndex}` is neither live-visible nor an explored own airport tile.";
                if (req.ArrivalTileIndex is not int arrTile || !CombatPreviewChecks.CanInspectAirportTile(view, arrTile))
                    return $"Arrival tile `{req.ArrivalTileIndex}` is neither live-visible nor an explored own airport tile.";
                return null;

            case CombatPreviewChecks.RansackTargetsKind:
                if (req.ArmyGuid is not ulong ransackArmy || !CombatPreviewChecks.OwnsArmy(view, ransackArmy))
                    return $"Own army `{req.ArmyGuid}` was not found in your current roster.";
                if (req.TerritoryIndex is not int ransackTerr || !CombatPreviewChecks.ExploredTerritory(view, ransackTerr))
                    return $"Territory `{req.TerritoryIndex}` is not explored in your current map view.";
                return null;

            case CombatPreviewChecks.InfiltrationCandidatesKind:
                if (req.ArmyGuid is not ulong candArmy || !CombatPreviewChecks.OwnsArmy(view, candArmy))
                    return $"Own army `{req.ArmyGuid}` was not found in your current roster.";
                if (req.TerritoryIndex is not int candTerr || !CombatPreviewChecks.ExploredTerritory(view, candTerr))
                    return $"Territory `{req.TerritoryIndex}` is not explored in your current map view.";
                return null;

            case CombatPreviewChecks.InfiltrationEffectsKind:
                if (req.InfiltrationInfoIndex.HasValue)
                {
                    if (req.InfiltrationInfoIndex.Value < 0)
                        return "Active infiltration index must be non-negative.";
                    int me = view.Meta.EmpireIndex;
                    bool hasOwnActive = view.Military?.ActiveInfiltrations != null &&
                        view.Military.ActiveInfiltrations.Exists(inf =>
                            inf != null &&
                            inf.ArmyEmpireIndex == me &&
                            inf.ArmyGuid != 0UL &&
                            inf.TileIndex >= 0 &&
                            !string.IsNullOrEmpty(inf.InfiltrationType) &&
                            !inf.InfiltrationType.Equals("None", StringComparison.OrdinalIgnoreCase));
                    return hasOwnActive
                        ? null
                        : "No active own infiltration is present in your current military view.";
                }
                if (req.ArmyGuid is ulong activeArmy && !req.TileIndex.HasValue && string.IsNullOrEmpty(req.InfiltrationType))
                {
                    return CombatPreviewChecks.HasActiveInfiltrationForArmy(view, activeArmy)
                        ? null
                        : $"No unique active own infiltration was found for army `{activeArmy}` in your current military view.";
                }
                if (req.ArmyGuid is not ulong fxArmy || !CombatPreviewChecks.OwnsArmy(view, fxArmy))
                    return $"Own army `{req.ArmyGuid}` was not found in your current roster.";
                if (req.UnitGuid is ulong fxUnit && !CombatPreviewChecks.OwnsUnitInArmy(view, fxArmy, fxUnit))
                    return $"Own unit `{fxUnit}` was not found uniquely in army `{fxArmy}`.";
                if (req.TileIndex is not int fxTile || !CombatPreviewChecks.VisibleTile(view, fxTile))
                    return $"Tile `{req.TileIndex}` is not live-visible in your current map view.";
                if (string.IsNullOrEmpty(req.InfiltrationType))
                    return "Infiltration type is required.";
                return null;

            case CombatPreviewChecks.StealthRegenKind:
                if (req.ArmyGuid.HasValue && req.SquadronGuid.HasValue)
                    return "Stealth regen selector must specify either an army or a squadron, not both.";
                if (req.SquadronGuid is ulong stealthSq)
                    return CombatPreviewChecks.OwnsSquadron(view, stealthSq)
                        ? null
                        : $"Own squadron `{stealthSq}` was not found in your current air roster.";
                return req.ArmyGuid is ulong stealthArmy && CombatPreviewChecks.OwnsArmy(view, stealthArmy)
                    ? null
                    : $"Own army `{req.ArmyGuid}` was not found in your current roster.";

            case CombatPreviewChecks.TerritoryStealthKind:
                if(CombatPreviewChecks.CurrentStealthLayer(view))
                    return req.TerritoryIndex is int pin && CombatPreviewChecks.StealthPin(view,pin)!=null
                        ? null : "No explored territory pin or observed administrative center for this selection.";
                return req.TerritoryIndex is int stealthTerr && CombatPreviewChecks.ExploredTerritory(view, stealthTerr)
                    ? null
                    : $"Territory `{req.TerritoryIndex}` is not explored in your current map view.";

            case CombatPreviewChecks.CutForestKind:
                return req.ArmyGuid is ulong cutArmy && CombatPreviewChecks.OwnsArmy(view, cutArmy)
                    ? null
                    : $"Own army `{req.ArmyGuid}` was not found in your current roster.";

            case CombatPreviewChecks.AntiAirKind:
            {
                if (req.TerritoryIndex is not int aaTerr || aaTerr < 0)
                    return $"Territory `{req.TerritoryIndex}` is invalid.";
                int targetEmpire = req.EmpireIndex ?? view.Meta.EmpireIndex;
                if (CombatPreviewChecks.CurrentAntiAir(view))
                    return CombatPreviewChecks.CanInspectAntiAir(view,targetEmpire,aaTerr) ? null :
                        "Select an attached administrative territory. Only its known owner has a pin. "+
                        "Omit the owner for your own territory. Foreign pins require complete current sight.";
                if (targetEmpire < 0)
                    return $"Empire `{targetEmpire}` is invalid.";
                if (targetEmpire == view.Meta.EmpireIndex)
                {
                    return CombatPreviewChecks.ExploredTerritory(view, aaTerr)
                        ? null
                        : $"Territory `{aaTerr}` is not explored in your current map view.";
                }
                if (!CombatPreviewChecks.KnowsEmpire(view, targetEmpire))
                    return $"Empire `E{targetEmpire}` is not a known major empire for your seat.";
                if (!CombatPreviewChecks.TerritoryFullyLiveVisible(view, aaTerr))
                    return $"Territory `{aaTerr}` is not fully live-visible for inspecting foreign anti-air strength.";
                return null;
            }

            case CombatPreviewChecks.RansackTradeNodeKind:
                return req.TileIndex is int rtTile && CombatPreviewChecks.VisibleTile(view, rtTile)
                    ? null
                    : $"Tile `{req.TileIndex}` is not live-visible in your current map view.";

            case CombatPreviewChecks.StealTargetKind:
                if (req.ArmyGuid is not ulong stArmy || !CombatPreviewChecks.OwnsArmy(view, stArmy))
                    return $"Own army `{req.ArmyGuid}` was not found in your current roster.";
                if (req.TerritoryIndex is not int stTerr || !CombatPreviewChecks.ExploredTerritory(view, stTerr))
                    return $"Territory `{req.TerritoryIndex}` is not explored in your current map view.";
                return null;

            case CombatPreviewChecks.LeechTargetsKind:
                if (req.ArmyGuid is not ulong leechArmy || !CombatPreviewChecks.OwnsArmy(view, leechArmy))
                    return $"Own army `{req.ArmyGuid}` was not found in your current roster.";
                if (req.TerritoryIndex is not int leechTerr || !CombatPreviewChecks.ExploredTerritory(view, leechTerr))
                    return $"Territory `{req.TerritoryIndex}` is not explored in your current map view.";
                return null;

            case CombatPreviewChecks.StealingTradeKind:
                if (req.ArmyGuid is ulong tradeArmy && !req.StealingTradeInfoIndex.HasValue)
                {
                    if (!CombatPreviewChecks.OwnsArmy(view, tradeArmy))
                        return $"Own army `{tradeArmy}` was not found in your current roster.";
                    return CombatPreviewChecks.HasActiveTradeTheftForArmy(view, tradeArmy)
                        ? null
                        : $"Own army `{tradeArmy}` has no active trade theft in your current military view.";
                }
                if (req.StealingTradeInfoIndex is not int stInfoIdx || stInfoIdx < 0)
                    return "Active stealing-trade selector must specify a valid own army or non-negative index.";
                return CombatPreviewChecks.HasAnyOwnActiveTradeTheft(view)
                    ? null
                    : "No active own trade theft is present in your current military view.";

            case CombatPreviewChecks.ManipulatedStatusKind:
            {
                bool supportsV0620 = ActionAvailabilityEvaluator.SupportsBridgeVersion(view, 0, 6, 20);
                if (req.SettlementGuid is not ulong cityGuid)
                    return supportsV0620
                        ? $"Settlement `{req.SettlementGuid}` is neither owned nor actively targeted by your own ManipulateCity operation."
                        : $"Settlement `{req.SettlementGuid}` is neither owned nor live-visible in your current map view.";
                if (supportsV0620)
                {
                    return CombatPreviewChecks.OwnsSettlement(view, cityGuid) ||
                           CombatPreviewChecks.HasActiveOwnManipulateCityOnSettlement(view, cityGuid)
                        ? null
                        : $"Settlement `{req.SettlementGuid}` is neither owned nor actively targeted by your own ManipulateCity operation.";
                }
                return CombatPreviewChecks.OwnsSettlement(view, cityGuid) ||
                       CombatPreviewChecks.VisibleSettlement(view, cityGuid)
                    ? null
                    : $"Settlement `{req.SettlementGuid}` is neither owned nor live-visible in your current map view.";
            }

            case CombatPreviewChecks.TerritoryStealthBreakdownKind:
                if(CombatPreviewChecks.CurrentStealthLayer(view))
                    return "The territory pin has no public breakdown. Its visible tooltip uses stealth:<terrIdx>.";
                return req.TerritoryIndex is int stealthBdTerr &&
                    stealthBdTerr >= 0 &&
                    stealthBdTerr <= short.MaxValue &&
                    CombatPreviewChecks.ExploredTerritory(view, stealthBdTerr)
                    ? null
                    : $"Territory `{req.TerritoryIndex}` is not explored in your current map view.";

            case CombatPreviewChecks.NuclearReadinessKind:
                if (req.SquadronGuid is not ulong nukeSq || !CombatPreviewChecks.OwnsSquadron(view, nukeSq))
                    return $"Own squadron `{req.SquadronGuid}` was not found in your current air roster.";
                if (req.TileIndex.HasValue &&
                    (!CombatPreviewChecks.ExploredTile(view, req.TileIndex.Value) ||
                     !CombatPreviewChecks.VisibleTile(view, req.TileIndex.Value)))
                    return $"Tile `{req.TileIndex.Value}` is not confirmed LiveVisible on your map. No range or target check ran. Omit the tile for unit readiness only.";
                return null;

            default:
                return "Unsupported combat preview kind.";
        }
    }

    internal static async Task<ToolProcessOutcome> ReadAsync(
        EmpireCompleteHumanView view,
        int seat,
        int turn,
        string tab,
        string selector,
        string? page,
        Func<NativeCombatQueryRequest, EmpireCompleteHumanView, CancellationToken, Task<NativeCombatQueryResponse?>>? query,
        CancellationToken ct,
        bool requireManualBattles = false, bool replyOnly = false)
    {
        string key = string.Equals(tab?.Trim(), "territories", StringComparison.OrdinalIgnoreCase)
            ? "territories"
            : "military";
        ToolProcessOutcome Reject(string code, string message) =>
            new(false, $"ERROR [{code}]: {message}", new(), view!, code, key);

        if (view?.Meta == null || seat < 0 || view.Meta.EmpireIndex != seat || view.Meta.Turn != turn)
        {
            if (!TryParseSelector(tab, selector, out _))
                return Reject("InvalidCombatPreviewSelector",
                    "Use a valid military or territories combat-preview selector.");
            return Reject("CombatPreviewUnavailable", $"Refresh your current {key} panel.");
        }
        if (!TryParseSelector(tab, selector, view, out var req) || req == null)
            return Reject("InvalidCombatPreviewSelector",
                "Use a valid military or territories combat-preview selector.");

        req.Viewer = seat;
        req.Turn = turn;
        req.GameId = view.Meta.GameId ?? string.Empty;
        req.LoadId = view.Meta.LoadId ?? string.Empty;

        if (!CombatPreviewChecks.ValidRequest(req) || !CombatPreviewChecks.MatchesView(view, req))
            return Reject("CombatPreviewUnavailable",
                "Request does not match the current game state. Refresh and try again.");

        if (req.Kind == CombatPreviewChecks.InstantBattleKind &&
            (requireManualBattles || (req.BattleGuid is ulong bid && TacticalGuard.Find(view, bid)?.ViewerTurn?.RequireManualBattles == true)))
            return Reject("ManualBattles",
                "Instant battle preview is disabled in manual-battle mode. Do not retry.");

        string? scopeError = CheckScope(view, req);
        if (scopeError != null)
            return Reject("CombatPreviewOutOfScope", scopeError);

        if (query == null)
            return Reject("CombatPreviewUnavailable",
                "Live bridge connection is required to inspect this preview.");

        ct.ThrowIfCancellationRequested();
        var resp = await query(req, view, ct);
        ct.ThrowIfCancellationRequested();

        if (resp == null || !CombatPreviewChecks.SafeResponse(view, view, req, resp) ||
            !NativeCombatPreviewPanels.ConsistentLeechFlags(resp) ||
            (req.Kind==CombatPreviewChecks.InstantBattleKind && !resp.Succeeded))
            return Reject("CombatPreviewUnavailable",
                "Could not confirm live preview from the current game state. Refresh and try again.");
        if (!resp.Succeeded)
        {
            if(req.Kind==CombatPreviewChecks.TerritoryStealthKind && resp.RequestStatus=="OutOfScope")
                return Reject("CombatPreviewOutOfScope","No current stealth-layer pin was confirmed for your seat.");
            string? antiAirDetail = NativeCombatPreviewPanels.FormatAntiAirUnavailableHint(view, resp);
            if (!string.IsNullOrEmpty(antiAirDetail))
                return Reject("CombatPreviewUnavailable",
                    $"Live preview did not succeed (RequestStatus=`{resp.RequestStatus ?? "unknown"}`). {antiAirDetail}");
            return Reject("CombatPreviewUnavailable",
                $"Live preview did not succeed (RequestStatus=`{resp.RequestStatus ?? "unknown"}`). Refresh and try again.");
        }

        if (req.Kind is CombatPreviewChecks.StealTargetKind or CombatPreviewChecks.LeechTargetsKind &&
            (view.Map?.HexTilesIncluded != true || view.Meta.WorldWidth <= 0 || view.Meta.WorldHeight <= 0))
            return Reject("CombatPreviewUnavailable",
                "Verified live map coordinates are required to validate this preview. Refresh and try again.");

        string formatted = NativeCombatPreviewPanels.FormatRead(view, resp, replyOnly);
        if (!PanelPages.ReadSelection(formatted, page, out var paged, false))
            return new(false, paged, new(), view, "InvalidPage", key);
        return new(true, paged, new(), view, TargetKey: key);
    }
}
