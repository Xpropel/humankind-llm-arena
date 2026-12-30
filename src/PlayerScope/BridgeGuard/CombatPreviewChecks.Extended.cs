#nullable disable
using System.Collections.Generic;
using System.Linq;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    public static partial class CombatPreviewChecks
    {
        public static bool SupportsBridgeVersion(EmpireCompleteHumanView view, int major, int minor, int build) =>
            System.Version.TryParse(view?.Meta?.BridgeVersion, out var version) &&
            version >= new System.Version(major, minor, build);

        public static bool TerritoryFullyLiveVisible(EmpireCompleteHumanView view, int territoryIndex)
        {
            if (territoryIndex < 0 ||
                view?.Meta == null ||
                view.Map?.HexTilesIncluded != true ||
                view.Meta.WorldWidth <= 0 ||
                view.Meta.WorldHeight <= 0 ||
                view.Map.ExploredTerritories == null ||
                view.Map.ExploredHexTiles == null)
                return false;

            var matches = view.Map.ExploredTerritories
                .Where(t => t != null && t.TerritoryIndex == territoryIndex)
                .Take(2)
                .ToArray();
            if (matches.Length != 1 || !matches[0].TotalTileCount.HasValue || matches[0].TotalTileCount.Value <= 0)
                return false;

            int width = view.Meta.WorldWidth;
            long worldSize = (long)width * view.Meta.WorldHeight;
            var seen = new HashSet<int>();
            for (int i = 0; i < view.Map.ExploredHexTiles.Count; i++)
            {
                var h = view.Map.ExploredHexTiles[i];
                if (h == null || h.TerritoryIndex != territoryIndex || h.VisibilityState != "LiveVisible")
                    continue;
                if (h.TileIndex < 0 || h.TileIndex >= worldSize)
                    continue;
                if (h.Column != h.TileIndex % width || h.Row != h.TileIndex / width)
                    continue;
                seen.Add(h.TileIndex);
            }

            return seen.Count == matches[0].TotalTileCount.Value;
        }

        public static bool CanInspectAntiAir(EmpireCompleteHumanView view, int empireIndex, int territoryIndex)
        {
            if (view?.Meta == null || view.Meta.EmpireIndex < 0 || empireIndex < 0 || territoryIndex < 0)
                return false;
            if(CurrentAntiAir(view))return AntiAirCenter(view,empireIndex,territoryIndex,out _)!=null;
            if (empireIndex == view.Meta.EmpireIndex)
                return ExploredTerritory(view, territoryIndex);
            return KnowsEmpire(view, empireIndex) && TerritoryFullyLiveVisible(view, territoryIndex);
        }

        public static bool VisibleSettlement(EmpireCompleteHumanView view, ulong settlementGuid)
        {
            if (settlementGuid == 0UL || view == null)
                return false;
            if (OwnsSettlement(view, settlementGuid))
                return true;
            if (view.Map?.ExploredTerritories == null)
                return false;
            return view.Map.ExploredTerritories.Exists(t =>
                t != null &&
                t.SettlementGuid == settlementGuid &&
                t.SettlementCenterTileIndex >= 0 &&
                VisibleTile(view, t.SettlementCenterTileIndex));
        }

        public static bool HasActiveOwnManipulateCityOnSettlement(EmpireCompleteHumanView view, ulong settlementGuid)
        {
            if (settlementGuid == 0UL || view?.Meta == null || view.Meta.EmpireIndex < 0 ||
                view.Military?.ActiveInfiltrations == null || view.Map?.ExploredTerritories == null)
                return false;
            int me = view.Meta.EmpireIndex;
            var settlementTerritories = new HashSet<int>();
            var settlementCenters = new HashSet<int>();
            for (int i = 0; i < view.Map.ExploredTerritories.Count; i++)
            {
                var t = view.Map.ExploredTerritories[i];
                if (t == null || t.SettlementGuid != settlementGuid) continue;
                if (t.TerritoryIndex >= 0) settlementTerritories.Add(t.TerritoryIndex);
                if (t.SettlementCenterTileIndex >= 0) settlementCenters.Add(t.SettlementCenterTileIndex);
            }
            if (settlementTerritories.Count == 0 && settlementCenters.Count == 0)
                return false;
            for (int i = 0; i < view.Military.ActiveInfiltrations.Count; i++)
            {
                var inf = view.Military.ActiveInfiltrations[i];
                if (inf == null || inf.ArmyEmpireIndex != me || inf.ArmyGuid == 0UL ||
                    inf.TileIndex < 0 ||
                    !string.Equals(inf.InfiltrationType, "ManipulateCity", System.StringComparison.Ordinal) ||
                    !inf.IsFinished || inf.EffectTurnsRemaining <= 0)
                    continue;
                if (settlementCenters.Contains(inf.TileIndex))
                    return true;
                var hexes = view.Map.ExploredHexTiles;
                if (hexes == null) continue;
                for (int h = 0; h < hexes.Count; h++)
                {
                    var hex = hexes[h];
                    if (hex != null && hex.TileIndex == inf.TileIndex &&
                        settlementTerritories.Contains(hex.TerritoryIndex))
                        return true;
                }
            }
            return false;
        }

        public static bool HasActiveTradeTheft(EmpireCompleteHumanView view, int tileIndex)
        {
            if (view?.Meta == null || view.Meta.EmpireIndex < 0 || tileIndex < 0 || view.Military?.ActiveTradeThefts == null)
                return false;
            int me = view.Meta.EmpireIndex;
            return view.Military.ActiveTradeThefts.Exists(t =>
                t != null &&
                t.AllocationVerified &&
                t.StealerEmpireIndex == me &&
                t.TileIndex == tileIndex &&
                (t.IsStealing || t.SetupRemainingTurns > 0));
        }

        public static bool HasAnyOwnActiveTradeTheft(EmpireCompleteHumanView view)
        {
            if (view?.Meta == null || view.Meta.EmpireIndex < 0 || view.Military?.ActiveTradeThefts == null)
                return false;
            int me = view.Meta.EmpireIndex;
            return view.Military.ActiveTradeThefts.Exists(t =>
                t != null &&
                t.AllocationVerified &&
                t.StealerEmpireIndex == me &&
                t.TileIndex >= 0 &&
                (t.IsStealing || t.SetupRemainingTurns > 0));
        }

        public static bool HasActiveTradeTheftForArmy(EmpireCompleteHumanView view, ulong armyGuid)
        {
            if (armyGuid == 0UL || view?.Meta == null || view.Meta.EmpireIndex < 0)
                return false;
            var army = FieldIdentity.Army(view, armyGuid);
            return army != null && HasActiveTradeTheft(view, army.TileIndex);
        }

        private static bool SafeBreakdownLines(List<CombatBreakdownLineDto> lines)
        {
            if (lines == null) return false;
            for (int i = 0; i < lines.Count; i++)
            {
                if (lines[i] == null) return false;
            }
            return true;
        }

        public static bool IsWithinNuclearRange(int distance, int maxAttackRange) =>
            distance >= 0 && maxAttackRange >= 0 && distance <= maxAttackRange;

        public static bool HasKnownNuclearStrikeOnTile(EmpireCompleteHumanView view, int targetTileIndex)
        {
            if (targetTileIndex < 0 || view?.Meta == null || view.Meta.EmpireIndex < 0 ||
                view.Military?.ActiveNuclearStrikes == null)
                return false;
            int viewer = view.Meta.EmpireIndex;
            for (int i = 0; i < view.Military.ActiveNuclearStrikes.Count; i++)
            {
                var ns = view.Military.ActiveNuclearStrikes[i];
                if (ns != null && ns.TargetTileIndex == targetTileIndex &&
                    (ns.InstigatorEmpireIndex == viewer || VisibleTile(view, targetTileIndex)))
                    return true;
            }
            return false;
        }

        public static bool? EvaluateNuclearAutoWar(
            EmpireCompleteHumanView view, int targetTileIndex, string targetFailureFlags)
        {
            if (view?.Meta == null || view.Map?.ExploredHexTiles == null || view.Map.ExploredTerritories == null)
                return null;
            int viewer = view.Meta.EmpireIndex;
            if (viewer < 0 || (view.Meta.NumberOfMajorEmpires > 0 && viewer >= view.Meta.NumberOfMajorEmpires))
                return null;
            var hex = FieldIdentity.Visible(view, targetTileIndex);
            if (hex == null || hex.TerritoryIndex < 0) return null;
            var terr = view.Map.ExploredTerritories.FirstOrDefault(t => t != null && t.TerritoryIndex == hex.TerritoryIndex);
            if (terr == null || !terr.OwnerEmpireIndex.HasValue || terr.OwnerEmpireIndex.Value < 0)
                return null;
            int targetOwner = terr.OwnerEmpireIndex.Value;
            if (targetOwner == viewer) return false;
            if (view.Meta.NumberOfMajorEmpires > 0 && targetOwner >= view.Meta.NumberOfMajorEmpires)
                return false;
            if (!DiplomaticViewerRules.KnowsMajor(view.Meta, targetOwner))
                return null;
            if (string.IsNullOrWhiteSpace(targetFailureFlags))
                return null;
            return string.Equals(
                targetFailureFlags.Trim(),
                "DiplomaticAbilityCannotNuclearStrike",
                System.StringComparison.Ordinal);
        }

        private static bool SafeExtendedResponse(
            EmpireCompleteHumanView before,
            EmpireCompleteHumanView after,
            NativeCombatQueryRequest q,
            NativeCombatQueryResponse resp)
        {
            switch (q.Kind)
            {
                case AntiAirKind:
                {
                    var p = resp.AntiAir;
                    int expectedEmpire = q.EmpireIndex ?? q.Viewer;
                    return p != null &&
                        q.TerritoryIndex.HasValue && p.TerritoryIndex == q.TerritoryIndex.Value &&
                        expectedEmpire >= 0 && p.EmpireIndex == expectedEmpire &&
                        CanInspectAntiAir(before, p.EmpireIndex, p.TerritoryIndex) &&
                        CanInspectAntiAir(after, p.EmpireIndex, p.TerritoryIndex) &&
                        SafeBreakdownLines(p.Lines) && SameAntiAirCenter(before,after,resp,p);
                }

                case RansackTradeNodeKind:
                {
                    var p = resp.RansackTradeNode;
                    if (p == null || !q.TileIndex.HasValue || p.TargetTileIndex != q.TileIndex.Value ||
                        !VisibleTile(before, p.TargetTileIndex) || !VisibleTile(after, p.TargetTileIndex))
                        return false;
                    if (p.HasTarget != true)
                    {
                        return !p.InitiatorEmpireIndex.HasValue &&
                            !p.TargetEmpireIndex.HasValue &&
                            !p.ScienceRewardEstimatedExact.HasValue &&
                            !p.FoodRewardEstimatedExact.HasValue &&
                            !p.MoneyRewardEstimatedExact.HasValue &&
                            !p.FameRewardEstimatedExact.HasValue &&
                            !p.InfluenceRewardEstimatedExact.HasValue &&
                            !p.PopulationRewardEstimatedExact.HasValue &&
                            !p.DiplomaticMoralGainForInitiatorExact.HasValue &&
                            !p.DiplomaticMoralGainForTargetExact.HasValue;
                    }
                    if (p.InitiatorEmpireIndex != q.Viewer)
                        return false;
                    if (p.TargetEmpireIndex.HasValue &&
                        (!KnowsAnyEmpire(before, p.TargetEmpireIndex.Value) ||
                         !KnowsAnyEmpire(after, p.TargetEmpireIndex.Value)))
                        return false;
                    return true;
                }

                case StealTargetKind:
                {
                    var p = resp.StealTarget;
                    if (p == null || !q.ArmyGuid.HasValue || p.ArmyGuid != q.ArmyGuid.Value ||
                        !q.TerritoryIndex.HasValue || p.TerritoryIndex != q.TerritoryIndex.Value ||
                        !OwnsArmy(before, p.ArmyGuid) || !OwnsArmy(after, p.ArmyGuid) ||
                        !ExploredTerritory(before, p.TerritoryIndex) || !ExploredTerritory(after, p.TerritoryIndex))
                        return false;
                    if (p.StealableTileIndex.HasValue)
                    {
                        return p.HasStealableTarget == true &&
                            BoundVisibleTileCoords(before, p.StealableTileIndex.Value, p.Column, p.Row, p.TerritoryIndex) &&
                            BoundVisibleTileCoords(after, p.StealableTileIndex.Value, p.Column, p.Row, p.TerritoryIndex);
                    }
                    return p.HasStealableTarget != true && !p.Column.HasValue && !p.Row.HasValue;
                }

                case LeechTargetsKind:
                {
                    var p = resp.LeechTargets;
                    if (p == null || !q.ArmyGuid.HasValue || p.ArmyGuid != q.ArmyGuid.Value ||
                        !q.TerritoryIndex.HasValue || p.TerritoryIndex != q.TerritoryIndex.Value ||
                        p.Targets == null ||
                        !OwnsArmy(before, p.ArmyGuid) || !OwnsArmy(after, p.ArmyGuid) ||
                        !ExploredTerritory(before, p.TerritoryIndex) || !ExploredTerritory(after, p.TerritoryIndex))
                        return false;
                    var seen = new HashSet<int>();
                    for (int i = 0; i < p.Targets.Count; i++)
                    {
                        var t = p.Targets[i];
                        if (t == null || !seen.Add(t.TileIndex) ||
                            !BoundVisibleTileCoords(before, t.TileIndex, t.Column, t.Row, p.TerritoryIndex) ||
                            !BoundVisibleTileCoords(after, t.TileIndex, t.Column, t.Row, p.TerritoryIndex))
                            return false;
                        if (t.FailureFlags == null && t.CanLeech.HasValue)
                            return false;
                    }
                    return true;
                }

                case StealingTradeKind:
                {
                    var p = resp.StealingTrade;
                    if (p == null || p.KnownEmpires == null)
                        return false;
                    if (q.StealingTradeInfoIndex.HasValue)
                    {
                        if (q.ArmyGuid.HasValue || q.StealingTradeInfoIndex.Value < 0 ||
                            p.StealingTradeInfoIndex != q.StealingTradeInfoIndex.Value)
                            return false;
                    }
                    else if (q.ArmyGuid.HasValue)
                    {
                        if (q.ArmyGuid.Value == 0UL || p.StealingTradeInfoIndex >= 0 ||
                            p.ArmyGuid != q.ArmyGuid.Value ||
                            !OwnsArmy(before, q.ArmyGuid.Value) || !OwnsArmy(after, q.ArmyGuid.Value))
                            return false;
                    }
                    else
                    {
                        return false;
                    }
                    if (!HasActiveTradeTheft(before, p.TileIndex) || !HasActiveTradeTheft(after, p.TileIndex))
                        return false;
                    if (p.ArmyGuid.HasValue &&
                        (!OwnsArmy(before, p.ArmyGuid.Value) || !OwnsArmy(after, p.ArmyGuid.Value)))
                        return false;
                    var seenEmpires = new HashSet<int>();
                    for (int i = 0; i < p.KnownEmpires.Count; i++)
                    {
                        var emp = p.KnownEmpires[i];
                        if (emp == null || !seenEmpires.Add(emp.EmpireIndex) ||
                            !KnowsEmpire(before, emp.EmpireIndex) || !KnowsEmpire(after, emp.EmpireIndex) ||
                            emp.Resources == null || emp.Resources.Count == 0)
                            return false;
                        var seenResources = new HashSet<int>();
                        int sumTransit = 0;
                        for (int r = 0; r < emp.Resources.Count; r++)
                        {
                            var res = emp.Resources[r];
                            if (res == null || res.ResourceIndex < 0 || res.MaxTransit <= 0 ||
                                !seenResources.Add(res.ResourceIndex))
                                return false;
                            sumTransit += res.MaxTransit;
                        }
                        if (!emp.OverallResources.HasValue || emp.OverallResources.Value != sumTransit ||
                            !emp.NumberOfDifferentResources.HasValue || emp.NumberOfDifferentResources.Value != emp.Resources.Count)
                            return false;
                    }
                    return true;
                }

                case ManipulatedStatusKind:
                {
                    var p = resp.ManipulatedStatus;
                    if (p == null || !q.SettlementGuid.HasValue || q.SettlementGuid.Value == 0UL ||
                        p.SettlementGuid != q.SettlementGuid.Value || p.Categories == null)
                        return false;
                    bool strictManipulatedScope = SupportsBridgeVersion(before, 0, 6, 20) ||
                        SupportsBridgeVersion(after, 0, 6, 20);
                    bool allowedBefore = OwnsSettlement(before, p.SettlementGuid) ||
                        HasActiveOwnManipulateCityOnSettlement(before, p.SettlementGuid) ||
                        (!strictManipulatedScope && VisibleSettlement(before, p.SettlementGuid));
                    bool allowedAfter = OwnsSettlement(after, p.SettlementGuid) ||
                        HasActiveOwnManipulateCityOnSettlement(after, p.SettlementGuid) ||
                        (!strictManipulatedScope && VisibleSettlement(after, p.SettlementGuid));
                    if (!allowedBefore || !allowedAfter)
                        return false;
                    for (int i = 0; i < p.Categories.Count; i++)
                    {
                        var cat = p.Categories[i];
                        if (cat == null || cat.EffectLines == null || cat.CostModifierLines == null)
                            return false;
                    }
                    return true;
                }

                case TerritoryStealthBreakdownKind:
                {
                    if(CurrentStealthLayer(before) || CurrentStealthLayer(after))return false;
                    var p = resp.TerritoryStealthBreakdown;
                    return p != null &&
                        q.TerritoryIndex.HasValue &&
                        q.TerritoryIndex.Value >= 0 &&
                        q.TerritoryIndex.Value <= short.MaxValue &&
                        p.TerritoryIndex == q.TerritoryIndex.Value &&
                        ExploredTerritory(before, p.TerritoryIndex) &&
                        ExploredTerritory(after, p.TerritoryIndex) &&
                        SafeBreakdownLines(p.Lines);
                }

                case NuclearReadinessKind:
                {
                    var p = resp.NuclearReadiness;
                    if (p == null || !q.SquadronGuid.HasValue || q.SquadronGuid.Value == 0UL ||
                        p.SquadronGuid != q.SquadronGuid.Value || p.Units == null ||
                        !OwnsSquadron(before, p.SquadronGuid) || !OwnsSquadron(after, p.SquadronGuid))
                        return false;
                    var sqBefore = FieldIdentity.Squadron(before, p.SquadronGuid);
                    var sqAfter = FieldIdentity.Squadron(after, p.SquadronGuid);
                    if (sqBefore?.Units == null || sqAfter?.Units == null)
                        return false;
                    var seen = new HashSet<ulong>();
                    for (int i = 0; i < p.Units.Count; i++)
                    {
                        var u = p.Units[i];
                        if (u == null || u.UnitGuid == 0UL || !seen.Add(u.UnitGuid))
                            return false;
                        if (!sqBefore.Units.Exists(x => x != null && x.UnitGuid == u.UnitGuid) ||
                            !sqAfter.Units.Exists(x => x != null && x.UnitGuid == u.UnitGuid))
                            return false;
                        if (u.FailureFlags == null && u.CanLaunch.HasValue)
                            return false;
                        if (u.CanLaunch == true && !string.Equals(u.FailureFlags, "None", System.StringComparison.Ordinal))
                            return false;
                    }
                    if (q.TileIndex.HasValue)
                    {
                        if (!p.TargetTileIndex.HasValue || p.TargetTileIndex.Value != q.TileIndex.Value ||
                            !ExploredTile(before, p.TargetTileIndex.Value) || !ExploredTile(after, p.TargetTileIndex.Value) ||
                            !VisibleTile(before, p.TargetTileIndex.Value) || !VisibleTile(after, p.TargetTileIndex.Value))
                            return false;
                        if (p.TargetExists == false &&
                            (!string.Equals(p.TargetFailureFlags, "NoTargetOnTile", System.StringComparison.Ordinal) ||
                             p.CanStrikeTarget != false || p.WillDeclareWar.HasValue))
                            return false;
                        if (p.TargetExists != true && (p.CanStrikeTarget == true || p.WillDeclareWar.HasValue))
                            return false;
                        if (p.TargetFailureFlags == null && p.CanStrikeTarget.HasValue)
                            return false;
                        if (p.CanStrikeTarget == true && !string.Equals(p.TargetFailureFlags, "None", System.StringComparison.Ordinal))
                            return false;
                        if (HasFlagToken(p.TargetFailureFlags, "CannotNuclearStrikeSameTarget") &&
                            (!HasKnownNuclearStrikeOnTile(before, p.TargetTileIndex.Value) ||
                             !HasKnownNuclearStrikeOnTile(after, p.TargetTileIndex.Value)))
                            return false;
                        if (p.WillDeclareWar.HasValue)
                        {
                            bool? expectedBefore = EvaluateNuclearAutoWar(before, p.TargetTileIndex.Value, p.TargetFailureFlags);
                            bool? expectedAfter = EvaluateNuclearAutoWar(after, p.TargetTileIndex.Value, p.TargetFailureFlags);
                            if (!expectedBefore.HasValue || !expectedAfter.HasValue ||
                                expectedBefore.Value != p.WillDeclareWar.Value ||
                                expectedAfter.Value != p.WillDeclareWar.Value)
                                return false;
                        }
                    }
                    else
                    {
                        if (p.TargetTileIndex.HasValue || p.TargetColumn.HasValue || p.TargetRow.HasValue ||
                            p.TargetExists.HasValue || p.TargetFailureFlags != null || p.CanStrikeTarget.HasValue ||
                            p.WillDeclareWar.HasValue)
                            return false;
                    }
                    return true;
                }

                default:
                    return false;
            }
        }

        private static bool BoundVisibleTileCoords(
            EmpireCompleteHumanView view, int tile, int? column, int? row, int expectedTerritory)
        {
            if (!VisibleTile(view, tile) || view?.Meta == null || view.Map?.ExploredHexTiles == null)
                return false;
            int w = view.Meta.WorldWidth;
            int h = view.Meta.WorldHeight;
            if (w <= 0 || h <= 0 || tile < 0 || (long)tile >= (long)w * h)
                return false;
            int expectedCol = tile % w;
            int expectedRow = tile / w;
            if (column.HasValue || row.HasValue)
            {
                if (!column.HasValue || !row.HasValue ||
                    column.Value != expectedCol || row.Value != expectedRow)
                    return false;
            }
            var matches = view.Map.ExploredHexTiles.Where(x => x != null && x.TileIndex == tile).Take(2).ToArray();
            if (matches.Length != 1) return false;
            var hex = matches[0];
            if (hex.Column != expectedCol || hex.Row != expectedRow) return false;
            if (expectedTerritory >= 0 && hex.TerritoryIndex != expectedTerritory) return false;
            return true;
        }
    }
}
