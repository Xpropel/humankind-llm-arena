using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    // The two group slots keep their original labels during a sortie.
    // Only map them when the same participant report binds both leaders.
    private static string? CurrentTacticalSide(BattleCompleteState battle,string? group)
    {
        var report=battle.Report;
        if(group is not ("Attacker" or "Defender") || report?.Available!=true ||
            report.Attacker?.LeaderEmpireIndex is not >=0 || report.Defender?.LeaderEmpireIndex is not >=0 ||
            report.Attacker.LeaderEmpireIndex==report.Defender.LeaderEmpireIndex ||
            !BattlePhase.ReportRoundMatches(battle.BattleState,report.SimulationBattleState,report.RoundCount,battle.CurrentRound) ||
            report.AttackerEmpireIndex!=battle.AttackerEmpireIndex || report.DefenderEmpireIndex!=battle.DefenderEmpireIndex)
            return null;
        var a=report.Attacker.LeaderEmpireIndex;
        var d=report.Defender.LeaderEmpireIndex;
        if(a==battle.AttackerEmpireIndex && d==battle.DefenderEmpireIndex)return group;
        if(d==battle.AttackerEmpireIndex && a==battle.DefenderEmpireIndex)return group=="Attacker" ? "Defender" : "Attacker";
        return null;
    }

    private static string DescribeBattleGroup(BattleCompleteState battle,string? group)
    {
        if(group is not ("Attacker" or "Defender"))return string.Empty;
        string? side=CurrentTacticalSide(battle,group);
        return $"Original group={group}"+(side!=null?$", current side={side}":"");
    }

    private static string CleanBattleTerrainName(string? terrainType)
    {
        if (string.IsNullOrWhiteSpace(terrainType)) return "Unknown";
        const string prefix = "TerrainType_";
        return terrainType.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && terrainType.Length > prefix.Length
            ? terrainType[prefix.Length..]
            : terrainType;
    }

    private static void AppendBattlefield(
        StringBuilder sb,
        EmpireCompleteHumanView view,
        BattleCompleteState battle,
        bool alreadyPrintedDeployment = false,
        bool alreadyPrintedEdges = false,
        bool includeTerrainGrid = true,
        bool replyOnly = false)
    {
        int viewer = view.Meta.EmpireIndex;
        var t = battle.ViewerTurn;
        if (t != null && t.EmpireIndex != viewer) return;
        int width = view.Meta.WorldWidth;
        if (width <= 0) return;
        long worldSize = view.Meta.WorldHeight > 0 ? (long)width * view.Meta.WorldHeight : 0L;
        string XY(int index) => $"({index % width},{index / width})";
        string phase = BattleActionPolicy.NormalizeStateName(battle.BattleState);
        var matchedSiege = view.Military?.ActiveSieges?.FirstOrDefault(s =>
            s != null && s.BattleGuid == battle.BattleGuid &&
            BridgeViewerSafetyRules.CanExposeSiegeFullFields(s.ViewerRole) &&
            ((s.ViewerRole == "Defender" && s.DefenderEmpireIndex == viewer) ||
             (s.ViewerRole == "Besieger" && s.BesiegerEmpireIndex == viewer)));
        bool isSiegePrep =
            phase is BattleActionPolicy.StateSiege or BattleActionPolicy.StateSiegeContinued ||
            string.Equals(phase, "WaitTurn", StringComparison.OrdinalIgnoreCase) ||
            (matchedSiege != null &&
             string.Equals(matchedSiege.SiegeState, "WaitTurn", StringComparison.OrdinalIgnoreCase) &&
             phase != BattleActionPolicy.StateContenderRound &&
             phase != BattleActionPolicy.StateDeployment);

        var liveHexes = (view.Map?.ExploredHexTiles ?? new List<HexTileCompleteState>())
            .Where(h => h != null && h.VisibilityState == "LiveVisible")
            .ToList();
        var map = liveHexes.ToLookup(h => h.TileIndex);

        int visibleEdgeCount = 0;
        if (t != null)
        {
            if (t.WantsToContinueSiege.HasValue && battle.BattleState == "Siege")
                sb.AppendLine($"Own siege continuation submitted={t.WantsToContinueSiege.Value}.");
            if (TacticalRules.IsOurPhase(battle, viewer))
            {
                var options = TacticalRules.Options(battle, viewer);
                DeploymentMenu.Restrict(view,battle,options);
                bool placement = phase == BattleActionPolicy.StateDeployment;
                sb.AppendLine("Your tactical input is active. Available phase actions " + string.Join(", ", options));
                if (placement)
                    sb.AppendLine(DeploymentMenu.Missing(view,battle) is {} reason ? "Deployment phase: "+reason :
                        options.Contains(TacticalRules.Move)
                        ? $"Deployment phase: inspect battle:{battle.BattleGuid}:unit:<battleUnitId> for your area. Move or swap where offered."
                        : "Deployment phase: check your roster for unit options.");
                else if (options.Any(TacticalRules.IsCellAction))
                    sb.AppendLine($"Use one battle:{battle.BattleGuid}:unit:<battleUnitId> prefix. Omit the suffix for range. Add :around for highlights or :<x>:<y> for a visible cell. For melee append :approaches or :via:<x>:<y> and copy penultimateTileIndex.");
                string end = placement ? TacticalRules.EndPlacement : TacticalRules.EndRound;
                sb.AppendLine($"Send one battle_command per battle per response. Refresh after each order. To finish, send only battleId and action={end}." +
                    (t.RequireManualBattles ? " Manual battle settings apply." :
                        t.CanSetAiControlNow == true && t.OwnContenderVerified == true ? " If offered, ai with enabled=true delegates this battle." : ""));
            }
            else if (t.PlayerControlEnabled)
                sb.AppendLine(t.ForceAIControl == true ? "Own tactical decisions delegated." : "No unit input requested in this phase.");
            else if (string.Equals(phase, BattleActionPolicy.StateConfirmation, StringComparison.OrdinalIgnoreCase))
                sb.AppendLine("Unit control is not reserved for this seat (pre-tactical Confirmation lock; deployment/control unlocks after start).");
            else sb.AppendLine("Unit control is not reserved for this seat.");

            if (!alreadyPrintedDeployment && phase == BattleActionPolicy.StateDeployment &&
                t.ViewerDeploymentTiles is { Count: > 0 } deployTiles)
            {
                var visibleDeploy = deployTiles
                    .Where(tile => tile >= 0 && (worldSize == 0L || tile < worldSize) &&
                        (t.VisibleArenaTiles == null || t.VisibleArenaTiles.Contains(tile) || t.BattleSightOnly.Contains(tile)))
                    .Distinct()
                    .ToList();
                if (visibleDeploy.Count > 0)
                    sb.AppendLine("Own visible deployment area: " + string.Join(" ", visibleDeploy.Select(XY)));
            }
            if (t.VisibleReinforcementEdges is { Count: > 0 } rawEdges)
            {
                var visibleEdges = rawEdges
                    .Where(tile => tile >= 0 && (worldSize == 0L || tile < worldSize) &&
                        (t.VisibleArenaTiles == null || t.VisibleArenaTiles.Contains(tile)) && map[tile].Any())
                    .Distinct()
                    .OrderBy(tile => tile)
                    .ToList();
                visibleEdgeCount = visibleEdges.Count;
                if (includeTerrainGrid && !alreadyPrintedEdges && visibleEdges.Count > 0)
                {
                    sb.AppendLine("Visible reinforcement edges: " + string.Join(" ", visibleEdges.Select(XY)));
                    sb.AppendLine(replyOnly
                        ? "These perimeter edges may be blocked in map_route. Reinforcement orders are unavailable in this reply."
                        : "Note: reinforcement edges lie on the active battle arena perimeter (ordinary map_route may block them); check range:<armyId>:<turns> before move_reinforce, and use army_upkeep(op=reinforce) only if DirectJoin=true.");
                }
                else if (!includeTerrainGrid && !alreadyPrintedEdges && visibleEdges.Count > 0 &&
                         (t.VisibleArenaTiles == null || t.VisibleArenaTiles.Count == 0))
                    sb.AppendLine($"Visible reinforcement edges: {visibleEdges.Count} tiles — inspect `view_panel(tab=\"military\", targetId=\"battle:{battle.BattleGuid}:terrain\")` for full edge coordinates.");
            }
        }
        else
        {
            sb.AppendLine("Battle turn telemetry unavailable for this seat.");
        }

        if (t?.VisibleArenaTiles != null)
        {
            bool Live(int tile) => tile >= 0 && t.VisibleArenaTiles.Contains(tile) && map[tile].Any();
            if (t.VisibleFortifications is { Count: > 0 })
            {
                var wallGroupOrder = new List<(int EmpireIndex, string Actor, string Health, string WallGroup, string StatusNote)>();
                var wallTilesByKey = new Dictionary<(int EmpireIndex, string Actor, string Health, string WallGroup, string StatusNote), List<int>>();
                foreach (var wall in t.VisibleFortifications.Where(w => w != null && w.Visible(view, battle)))
                {
                    string actor = V065FollowupRenderFacts.FormatBattleReportActorLabel(view, wall.EmpireIndex);
                    string health = $"{wall.HealthRatio:P1}";
                    string wallGroup = DescribeBattleGroup(battle, wall.VisibleGroupRole);
                    string statusNote = wall.EmpireIndex == viewer
                        ? "Own district."
                        : wall.VisibleGroupRole != null && wall.VisibleGroupRole == t.OwnGroupRole
                            ? "Friendly district."
                            : "Inspect with a Breach=True unit. Only the cursor confirms an action.";
                    var key = (wall.EmpireIndex, actor, health, wallGroup, statusNote);
                    if (!wallTilesByKey.TryGetValue(key, out var tiles))
                    {
                        tiles = new List<int>();
                        wallTilesByKey[key] = tiles;
                        wallGroupOrder.Add(key);
                    }
                    tiles.Add(wall.TileIndex);
                }
                foreach (var key in wallGroupOrder)
                {
                    var sortedTiles = wallTilesByKey[key].Distinct().OrderBy(tile => tile).ToList();
                    string groupPart = key.WallGroup.Length > 0 ? key.WallGroup + ". " : string.Empty;
                    if (sortedTiles.Count == 1)
                    {
                        sb.AppendLine($"Fortified district {XY(sortedTiles[0])} | {key.Actor} | fortification {key.Health}. {groupPart}{key.StatusNote}");
                    }
                    else
                    {
                        sb.AppendLine($"Fortified districts (x{sortedTiles.Count}) | {key.Actor} | fortification {key.Health}. {groupPart}{key.StatusNote} Coords: {string.Join(" ", sortedTiles.Select(XY))}");
                    }
                }
            }
            void ShowPoint(BattleCapturePointDto p,bool tactical)
            {
                var group=string.IsNullOrWhiteSpace(p.OwnerGroup) ? "unknown" : p.OwnerGroup;
                sb.AppendLine($"Capture point {XY(p.TileIndex)} | Owner group {group}"+
                    (p.OwnerEmpireIndex>=0 ? $" {V065FollowupRenderFacts.FormatBattleReportActorLabel(view, p.OwnerEmpireIndex)}" : "")+
                    (tactical ? " | battlefield sight only" : ""));
            }
            foreach (var p in t.VisibleCapturePoints)
                if (BattleCellVisibility.SafePoint(view,p) && Live(p.TileIndex))ShowPoint(p,false);
            if (t.BattleSightCapturePoints!=null)
                foreach (var p in t.BattleSightCapturePoints)
                    if (BattleCellVisibility.BattlePoint(view,battle,p))ShowPoint(p,true);
            if (battle.Report?.Units != null)
            {
                foreach (var u in battle.Report.Units.Where(u => u.EmpireIndex >= 0 && u.EmpireIndex != viewer &&
                             u.IsVisibleToViewer && !u.IsDead && !u.IsUndeployed && (Live(u.TileIndex) ||
                                (BattleCellVisibility.Current(battle,viewer) && t.BattleSightOnly.Contains(u.TileIndex) && battle.BattleUnits.Exists(a=>a.BattleSightOnly &&
                                    a.EmpireIndex==u.EmpireIndex && a.TileIndex==u.TileIndex)))))
                {
                    var name = OfficialEnglishLocalization.ResolveOfficialTitle(u.DefinitionName, u.LocalizedName);
                    string health = u.HealthRatio is >= 0 and <= 1 ? FormattableString.Invariant($"{u.HealthRatio * 100:0.#}%") : "unknown";
                    string side = DescribeBattleGroup(battle,u.VisibleGroupRole) is {Length:>0} unitGroup ? " | "+unitGroup : "";
                    sb.AppendLine($"Visible {V065FollowupRenderFacts.FormatBattleReportActorLabel(view, u.EmpireIndex)} {name} at {XY(u.TileIndex)}{side} | HP={health} Strength={ViewerUnitFacts.Measure(u.CombatStrengthExact,u.CombatStrength)}");
                }
            }
            if (BattleCellVisibility.Current(battle,viewer))
            {
                if (t.BattleSightOnly is {Count:>0})
                    sb.AppendLine("Visible on this battlefield only, world details unavailable "+string.Join(" ",t.BattleSightOnly.Select(XY)));
                if (t.BattleSightCapturePoints==null)sb.AppendLine("Capture point data unavailable for battlefield-only cells.");
            }
            if (t.VisibleArenaTiles.Count > 0)
            {
                var arenaCells = t.VisibleArenaTiles.Where(Live).Distinct().Select(i => map[i].First())
                    .OrderBy(h => h.Row).ThenBy(h => h.Column).ToList();
                var arenaRows = arenaCells.GroupBy(h => h.Row).ToList();
                if (arenaCells.Count > 0)
                    sb.AppendLine("World map terrain only. Unit detection and legal moves require separate checks.");
                if (!includeTerrainGrid)
                {
                    sb.AppendLine(
                        $"Visible arena: {arenaCells.Count} cells across {arenaRows.Count} rows; {visibleEdgeCount} reinforcement edges — inspect `view_panel(tab=\"military\", targetId=\"battle:{battle.BattleGuid}:terrain\")` for full terrain grid & edge coordinates.");
                    return;
                }
                sb.AppendLine("Visible arena by y. Each cell gives x, terrain and height. Missing cells are unknown.");
                foreach (var row in arenaRows)
                {
                    sb.Append($"y={row.Key} ");
                    foreach (var h in row)
                    {
                        sb.Append($" {h.Column}/{CleanBattleTerrainName(h.TerrainType)}/{h.Elevation}");
                        if (h.HasRiver) sb.Append("/river");
                        if (h.IsWater) sb.Append("/water");
                        if (!string.IsNullOrWhiteSpace(h.DistrictName)) sb.Append("/" + h.DistrictName);
                    }
                    sb.AppendLine();
                }
                return;
            }
        }

        if (isSiegePrep)
            sb.AppendLine("Pre-assault Siege phase: tactical arena & deployment edges form upon Assault/Sortie.");
        else
            sb.AppendLine("Tactical arena tiles are not yet populated/visible for this phase.");
        AppendBattleVicinityTerrainSummary(sb, view, battle, matchedSiege, liveHexes, viewer);
    }

    private static void AppendBattleVicinityTerrainSummary(
        StringBuilder sb,
        EmpireCompleteHumanView view,
        BattleCompleteState battle,
        SiegeSummaryDto? matchedSiege,
        List<HexTileCompleteState> liveHexes,
        int viewer)
    {
        int centerCol = -1, centerRow = -1;
        if (battle.BattleTileIndex >= 0 && battle.BattleColumn >= 0 && battle.BattleRow >= 0)
        {
            centerCol = battle.BattleColumn;
            centerRow = battle.BattleRow;
        }
        else if (matchedSiege != null && matchedSiege.TileIndex >= 0 && matchedSiege.Column >= 0 && matchedSiege.Row >= 0)
        {
            centerCol = matchedSiege.Column;
            centerRow = matchedSiege.Row;
        }
        else
        {
            var visibleUnit = battle.BattleUnits?.FirstOrDefault(u =>
                u != null && u.IsVisibleToViewer && !u.BattleSightOnly && u.TileIndex >= 0 && u.Column >= 0 && u.Row >= 0);
            if (visibleUnit != null)
            {
                centerCol = visibleUnit.Column;
                centerRow = visibleUnit.Row;
            }
            else
            {
                var ownMain = view.Military?.OwnArmies?.FirstOrDefault(a =>
                    a != null && a.OwnerEmpireIndex == viewer && a.TileIndex >= 0 && a.Column >= 0 && a.Row >= 0 &&
                    (a.ArmyGuid == battle.AttackerMainArmyGuid || a.ArmyGuid == battle.DefenderMainArmyGuid));
                if (ownMain != null)
                {
                    centerCol = ownMain.Column;
                    centerRow = ownMain.Row;
                }
            }
        }
        if (centerCol < 0 || centerRow < 0) return;

        if (matchedSiege != null &&
            (matchedSiege.SettlementFortificationExact.HasValue ||
             (matchedSiege.SettlementFortification is float sf && float.IsFinite(sf) && sf >= 0f)))
        {
            string fortImp = V065RenderFacts.FormatSiegeFortificationNameTag(matchedSiege);
            string wallHp = ViewerUnitFacts.Measure(matchedSiege.SettlementFortificationExact, matchedSiege.SettlementFortification);
            string siegeCoord = matchedSiege.Column >= 0 && matchedSiege.Row >= 0
                ? $" @ ({matchedSiege.Column},{matchedSiege.Row})"
                : string.Empty;
            sb.AppendLine($"Besieged settlement fortification{siegeCoord}: WallHP=`{wallHp}`{(fortImp.Length > 0 ? " | " + fortImp : string.Empty)}");
        }

        int width = view.Meta.WorldWidth;
        var nearby = liveHexes
            .Where(h => LiveMapDatabase.EstimateWrappedHexDistance(centerCol, centerRow, h.Column, h.Row, width, view.Meta.WorldWrap) <= 2)
            .OrderBy(h => h.Row)
            .ThenBy(h => h.Column)
            .ToList();
        if (nearby.Count == 0)
        {
            sb.AppendLine($"No live-visible map hexes recorded within hex distance <= 2 of ({centerCol},{centerRow}) in this snapshot.");
            return;
        }

        var ownFortByTile = new Dictionary<int, float>();
        if (view.Settlements != null)
        {
            foreach (var s in view.Settlements)
            {
                if (s?.Districts == null) continue;
                foreach (var d in s.Districts)
                {
                    if (d != null && d.TileIndex >= 0 && d.FortificationLevel is int fl && fl > 0 && !ownFortByTile.ContainsKey(d.TileIndex))
                        ownFortByTile[d.TileIndex] = fl;
                }
            }
        }

        sb.AppendLine($"Live-visible vicinity terrain around ({centerCol},{centerRow}) (hex distance <= 2, FoW-safe; missing cells are not live-visible):");
        foreach (var row in nearby.GroupBy(h => h.Row))
        {
            sb.Append($"y={row.Key} ");
            foreach (var h in row)
            {
                sb.Append($" {h.Column}/{CleanBattleTerrainName(h.TerrainType)}/{h.Elevation}");
                if (h.HasRiver) sb.Append("/river");
                if (h.IsWater) sb.Append("/water");
                if (h.HigherThanNeighbours == true) sb.Append("/highground");
                if (h.IsChokePoint == true) sb.Append("/choke");
                if (!string.IsNullOrWhiteSpace(h.DistrictName))
                    sb.Append("/" + OfficialEnglishLocalization.FormatDefinitionLabel(null, h.DistrictName));
                if (ownFortByTile.TryGetValue(h.TileIndex, out float fortLvl))
                    sb.Append($"/fort={fortLvl:0.#}");
            }
            sb.AppendLine();
        }
    }
}
