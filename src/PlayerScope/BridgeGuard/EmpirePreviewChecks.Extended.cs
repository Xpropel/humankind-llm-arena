#nullable disable
using System;
using System.Collections.Generic;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    public static partial class EmpirePreviewChecks
    {
        public const string PropertyBreakdownKind = "property_breakdown";
        public const string DistrictFailuresKind = "district_failures";
        public const string FortificationBreakdownKind = "fortification_breakdown";
        public const string DepositExtractionKind = "deposit_extraction";
        public const string TradeRoadsKind = "trade_roads";
        public const string MinorTendencyKind = "minor_tendency";
        public const string MinorTreatyEffectsKind = "minor_treaty_effects";
        public const string UnitPropertiesKind = "unit_properties";
        public const string UnitVeterancyKind = "unit_veterancy";
        public const string StatusEffectsKind = "status_effects";
        public const string DistrictPropertiesKind = "district_properties";
        public const string UnknownPropertyNameStatus = "UnknownPropertyName";

        private static bool IsValidExtendedKind(string kind) =>
            kind == PropertyBreakdownKind ||
            kind == DistrictFailuresKind ||
            kind == FortificationBreakdownKind ||
            kind == DepositExtractionKind ||
            kind == TradeRoadsKind ||
            kind == MinorTendencyKind ||
            kind == MinorTreatyEffectsKind ||
            kind == UnitPropertiesKind ||
            kind == UnitVeterancyKind ||
            kind == StatusEffectsKind ||
            kind == DistrictPropertiesKind;

        private static bool SameIntList(List<int> a, List<int> b)
        {
            if (ReferenceEquals(a, b)) return true;
            if (a == null || b == null || a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++) if (a[i] != b[i]) return false;
            return true;
        }

        private static bool SameExtendedRequest(NativeEmpireQueryRequest a, NativeEmpireQueryRequest b) =>
            a.EntityGuid == b.EntityGuid &&
            a.PropertyName == b.PropertyName &&
            a.SubPropertyName == b.SubPropertyName &&
            a.DistrictGuid == b.DistrictGuid &&
            a.TileIndex == b.TileIndex &&
            SameIntList(a.TileIndices, b.TileIndices) &&
            a.TradeNodeIndex == b.TradeNodeIndex &&
            a.AxisName == b.AxisName &&
            a.MinorTreatyName == b.MinorTreatyName &&
            a.UnitGuid == b.UnitGuid &&
            a.ContextGuid == b.ContextGuid;

        public static bool ValidMinorTreatyName(List<string> names,string name) =>
            !string.IsNullOrWhiteSpace(name) && names!=null &&
            names.FindAll(candidate=>string.Equals(candidate,name.Trim(),StringComparison.OrdinalIgnoreCase)).Count==1;

        public static bool OwnsArmy(EmpireCompleteHumanView view, ulong armyGuid)
        {
            if (armyGuid == 0UL || view?.Meta == null || view.Meta.EmpireIndex < 0 || view.Military?.OwnArmies == null)
                return false;
            int viewer = view.Meta.EmpireIndex;
            for (int i = 0; i < view.Military.OwnArmies.Count; i++)
            {
                var a = view.Military.OwnArmies[i];
                if (a != null && a.ArmyGuid == armyGuid && a.OwnerEmpireIndex == viewer)
                    return true;
            }
            return false;
        }

        public static bool OwnsSquadron(EmpireCompleteHumanView view, ulong squadronGuid)
        {
            if (squadronGuid == 0UL || view?.Meta == null || view.Meta.EmpireIndex < 0 || view.Military?.OwnSquadrons == null)
                return false;
            int viewer = view.Meta.EmpireIndex;
            for (int i = 0; i < view.Military.OwnSquadrons.Count; i++)
            {
                var sq = view.Military.OwnSquadrons[i];
                if (sq != null && sq.SquadronGuid == squadronGuid && sq.OwnerEmpireIndex == viewer)
                    return true;
            }
            return false;
        }

        public static bool OwnsUnit(EmpireCompleteHumanView view, ulong unitGuid)
        {
            if (unitGuid == 0UL || view?.Meta == null || view.Meta.EmpireIndex < 0 || view.Military == null)
                return false;
            int viewer = view.Meta.EmpireIndex;
            if (view.Military.OwnArmies != null)
            {
                for (int i = 0; i < view.Military.OwnArmies.Count; i++)
                {
                    var a = view.Military.OwnArmies[i];
                    if (a == null || a.OwnerEmpireIndex != viewer || a.Units == null) continue;
                    for (int u = 0; u < a.Units.Count; u++)
                    {
                        var unit = a.Units[u];
                        if (unit != null && unit.UnitGuid.HasValue && unit.UnitGuid.Value == unitGuid)
                            return true;
                    }
                }
            }
            if (view.Military.OwnSquadrons != null)
            {
                for (int i = 0; i < view.Military.OwnSquadrons.Count; i++)
                {
                    var sq = view.Military.OwnSquadrons[i];
                    if (sq == null || sq.OwnerEmpireIndex != viewer || sq.Units == null) continue;
                    for (int u = 0; u < sq.Units.Count; u++)
                    {
                        var unit = sq.Units[u];
                        if (unit != null && unit.UnitGuid.HasValue && unit.UnitGuid.Value == unitGuid)
                            return true;
                    }
                }
            }
            return false;
        }

        public static bool OwnsAnyEntity(EmpireCompleteHumanView view, ulong entityGuid)
        {
            if (entityGuid == 0UL || view?.Meta == null) return false;
            if (view.Meta.EmpireGuid != 0UL && view.Meta.EmpireGuid == entityGuid)
                return true;
            return OwnsSettlement(view, entityGuid) ||
                   OwnsArmy(view, entityGuid) ||
                   OwnsSquadron(view, entityGuid) ||
                   OwnsUnit(view, entityGuid);
        }

        private static HashSet<int> CollectSettlementTerritories(SettlementCompleteState settlement)
        {
            var set = new HashSet<int>();
            if (settlement == null) return set;
            if (settlement.MainTerritoryIndex >= 0)
                set.Add(settlement.MainTerritoryIndex);
            if (settlement.AttachedTerritoryIndices != null)
            {
                for (int i = 0; i < settlement.AttachedTerritoryIndices.Count; i++)
                {
                    int t = settlement.AttachedTerritoryIndices[i];
                    if (t >= 0) set.Add(t);
                }
            }
            return set;
        }

        public static bool ValidDistrictFailureTiles(EmpireCompleteHumanView view, ulong settlementGuid, List<int> tileIndices)
        {
            if (tileIndices == null || tileIndices.Count == 0) return false;
            var settlement = view?.Settlements?.Find(s => s != null && s.SettlementGuid == settlementGuid);
            if (settlement == null) return false;

            var seen = new HashSet<int>();
            for (int i = 0; i < tileIndices.Count; i++)
            {
                int t = tileIndices[i];
                if (t < 0 || !seen.Add(t)) return false;
            }
            if (CurrentCityInput(view) && !ObservedCityTiles(view,settlementGuid,tileIndices))return false;
            if (view.Map?.HexTilesIncluded == true && view.Map.ExploredHexTiles != null)
            {
                var territories = CollectSettlementTerritories(settlement);
                if (territories.Count == 0) return false;
                var hexByTile = new Dictionary<int, int>(view.Map.ExploredHexTiles.Count);
                for (int i = 0; i < view.Map.ExploredHexTiles.Count; i++)
                {
                    var h = view.Map.ExploredHexTiles[i];
                    if (h != null && h.TileIndex >= 0) hexByTile[h.TileIndex] = h.TerritoryIndex;
                }
                for (int i = 0; i < tileIndices.Count; i++)
                    if (!hexByTile.TryGetValue(tileIndices[i], out int terrIdx) || !territories.Contains(terrIdx))
                        return false;
            }
            return true;
        }

        public static bool OwnsDistrict(EmpireCompleteHumanView view, ulong settlementGuid, ulong districtGuid) =>
            SelectedOwnDistrict(view,settlementGuid,districtGuid,out _)!=null;

        // A visible foreign marker does not carry a battle attack preview. This generic
        // city selector has no attacking unit, battle participant or current target proof.
        public static bool CanInspectFortification(EmpireCompleteHumanView view, ulong settlementGuid, ulong districtGuid) =>
            OwnsDistrict(view,settlementGuid,districtGuid);

        public static bool CanInspectDeposit(EmpireCompleteHumanView view, int tileIndex)
        {
            if (view?.Meta == null || view.Meta.EmpireIndex < 0 || tileIndex < 0 ||
                view.Map?.ExploredTerritories == null)
                return false;

            int viewer = view.Meta.EmpireIndex;
            TerritoryCompleteState matchedTerr = null;
            ResourceDepositDto matchedDeposit = null;
            for (int t = 0; t < view.Map.ExploredTerritories.Count; t++)
            {
                var terr = view.Map.ExploredTerritories[t];
                if (terr?.ExploredResourceDeposits == null) continue;
                for (int d = 0; d < terr.ExploredResourceDeposits.Count; d++)
                {
                    var dep = terr.ExploredResourceDeposits[d];
                    if (dep != null && dep.TileIndex == tileIndex && !string.IsNullOrEmpty(dep.ResourceName))
                    {
                        matchedTerr = terr;
                        matchedDeposit = dep;
                        break;
                    }
                }
                if (matchedDeposit != null) break;
            }
            if (matchedDeposit == null || matchedTerr == null) return false;

            bool owned = (matchedDeposit.OwnerEmpireIndex.HasValue && matchedDeposit.OwnerEmpireIndex.Value == viewer) ||
                         (matchedTerr.OwnerEmpireIndex.HasValue && matchedTerr.OwnerEmpireIndex.Value == viewer);

            if (view.Map.HexTilesIncluded)
            {
                if (view.Map.ExploredHexTiles == null) return false;
                HexTileCompleteState hex = null;
                for (int i = 0; i < view.Map.ExploredHexTiles.Count; i++)
                {
                    var h = view.Map.ExploredHexTiles[i];
                    if (h != null && h.TileIndex == tileIndex)
                    {
                        hex = h;
                        break;
                    }
                }
                if (hex == null) return false;
                return owned || string.Equals(hex.VisibilityState, "LiveVisible", StringComparison.Ordinal);
            }

            return owned || matchedDeposit.ExtractorStateKnown;
        }

        public static bool CanInspectTradeTerritory(EmpireCompleteHumanView view, int territoryIndex)
        {
            if (territoryIndex < 0 || !ExploredTerritory(view, territoryIndex)) return false;
            if (OwnsTerritory(view, territoryIndex)) return true;
            if (view?.Map?.HexTilesIncluded != true || view.Map.ExploredHexTiles == null) return false;
            for (int i = 0; i < view.Map.ExploredHexTiles.Count; i++)
            {
                var h = view.Map.ExploredHexTiles[i];
                if (h != null && h.TerritoryIndex == territoryIndex &&
                    string.Equals(h.VisibilityState, "LiveVisible", StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        private static bool IsFoggedTileInView(EmpireCompleteHumanView view, int tileIndex)
        {
            if (view?.Map?.HexTilesIncluded != true || view.Map.ExploredHexTiles == null)
                return true;
            var h = FindHexTileInView(view, tileIndex);
            return h == null || !string.Equals(h.VisibilityState, "LiveVisible", StringComparison.Ordinal);
        }

        private static bool HasTradeResources(List<TradeNodeRoadCountEntryDto> list)
        {
            if (list == null) return false;
            for (int i = 0; i < list.Count; i++)
            {
                var r = list[i];
                if (r != null && r.OverallResources.HasValue && r.OverallResources.Value > 0)
                    return true;
            }
            return false;
        }

        private static bool SafeTradeRoadCountFlags(TradeRoadsPreviewDto p)
        {
            if (p == null) return false;
            if (string.IsNullOrEmpty(p.TradeRoadCountFlags)) return true;
            bool hasExtRoad = (p.SellingRoads != null && p.SellingRoads.Count > 0) ||
                              (p.BuyingRoads != null && p.BuyingRoads.Count > 0);
            bool hasIntRoad = p.InternalRoads != null && p.InternalRoads.Count > 0;
            bool hasExtRes = HasTradeResources(p.SellingRoads) || HasTradeResources(p.BuyingRoads);
            bool hasIntRes = HasTradeResources(p.InternalRoads);
            string[] tokens = p.TradeRoadCountFlags.Split(new[] { ',', '|' });
            for (int i = 0; i < tokens.Length; i++)
            {
                string tok = tokens[i].Trim();
                if (tok == "HasExternalTradeRoad" && !hasExtRoad) return false;
                if (tok == "HasInternalTradeRoad" && !hasIntRoad) return false;
                if (tok == "HasExternalResources" && !hasExtRes) return false;
                if (tok == "HasInternalResources" && !hasIntRes) return false;
                if (tok == "AnyResources" && !(hasExtRes || hasIntRes)) return false;
            }
            return true;
        }

        public static bool KnowsAnyEmpire(EmpireCompleteHumanView view, int empireIndex) =>
            PreviewVisibility.KnownCaptureOwner(view, empireIndex);

        public static bool CanSeeTradeNode(EmpireCompleteHumanView view, int territoryIndex, int? nodeTileIndex)
        {
            if (view?.Meta == null || view.Meta.EmpireIndex < 0 || territoryIndex < 0 ||
                view.Map?.ExploredTerritories == null)
                return false;

            int viewer = view.Meta.EmpireIndex;
            var terr = view.Map.ExploredTerritories.Find(t => t != null && t.TerritoryIndex == territoryIndex);
            if (terr == null) return false;
            if (terr.OwnerEmpireIndex.HasValue && terr.OwnerEmpireIndex.Value == viewer)
                return true;

            if (!nodeTileIndex.HasValue || nodeTileIndex.Value < 0 ||
                view.Map.HexTilesIncluded != true || view.Map.ExploredHexTiles == null)
                return false;

            for (int i = 0; i < view.Map.ExploredHexTiles.Count; i++)
            {
                var h = view.Map.ExploredHexTiles[i];
                if (h != null && h.TileIndex == nodeTileIndex.Value)
                    return string.Equals(h.VisibilityState, "LiveVisible", StringComparison.Ordinal);
            }
            return false;
        }

        // Native TradeController::IsBeingStolen ignores StealthAncillary.IsCollectionInvisible
        // and TradeNodeRoadCount.IsStolen has zero UI readers; withhold IsStolen unconditionally
        // so trade_roads can never act as an invisible stealth-agent radar oracle.
        public static bool CanSeeTradeNodeStolen(EmpireCompleteHumanView view, int territoryIndex, int? nodeTileIndex) =>
            false;

        private static bool CanQueryExtended(EmpireCompleteHumanView view, NativeEmpireQueryRequest q)
        {
            switch (q.Kind)
            {
                case PropertyBreakdownKind:
                    if (PlayerPropertyCatalog.Current(view))
                    {
                        if (!q.EntityGuid.HasValue || !PlayerPropertyCatalog.Identifier(q.PropertyName)) return false;
                        var catalog = PlayerPropertyCatalog.Read(view, q.EntityGuid.Value);
                        return catalog.Owned && (q.SubPropertyName == null || catalog.Contains(q.PropertyName, q.SubPropertyName));
                    }
                    return q.EntityGuid.HasValue &&
                           OwnsAnyEntity(view, q.EntityGuid.Value) &&
                           !string.IsNullOrWhiteSpace(q.PropertyName) &&
                           (q.SubPropertyName == null || !string.IsNullOrWhiteSpace(q.SubPropertyName));

                case DistrictFailuresKind:
                    return DistrictInput(view,q);

                case FortificationBreakdownKind:
                    return q.SettlementGuid.HasValue &&
                           q.DistrictGuid.HasValue &&
                           CanInspectFortification(view, q.SettlementGuid.Value, q.DistrictGuid.Value);

                case DepositExtractionKind:
                    return q.TileIndex.HasValue &&
                           CanInspectDeposit(view, q.TileIndex.Value);

                case TradeRoadsKind:
                    return q.TerritoryIndex.HasValue &&
                           !q.TradeNodeIndex.HasValue &&
                           CanInspectTradeTerritory(view, q.TerritoryIndex.Value);

                case MinorTendencyKind:
                    return q.MinorEmpireIndex.HasValue &&
                           KnowsMinor(view, q.MinorEmpireIndex.Value) &&
                           !string.IsNullOrWhiteSpace(q.AxisName);

                case MinorTreatyEffectsKind:
                    return q.MinorEmpireIndex.HasValue &&
                           KnowsMinor(view, q.MinorEmpireIndex.Value) &&
                           ValidMinorTreatyName(view.Diplomacy?.MinorTreatyNames,q.MinorTreatyName);

                case UnitPropertiesKind:
                    if (q.UnitGuid.HasValue)
                    {
                        return OwnsUnit(view, q.UnitGuid.Value) &&
                               string.IsNullOrEmpty(q.DefinitionName) &&
                               !q.SettlementGuid.HasValue &&
                               !q.ContextGuid.HasValue;
                    }
                    if (string.IsNullOrWhiteSpace(q.DefinitionName)) return false;
                    if (q.SettlementGuid.HasValue)
                    {
                        return OwnsSettlement(view, q.SettlementGuid.Value) &&
                               (!q.ContextGuid.HasValue || q.ContextGuid.Value == q.SettlementGuid.Value);
                    }
                    if (q.ContextGuid.HasValue)
                    {
                        return (view.Meta.EmpireGuid != 0UL && q.ContextGuid.Value == view.Meta.EmpireGuid) ||
                               OwnsSettlement(view, q.ContextGuid.Value);
                    }
                    return true;

                case UnitVeterancyKind:
                    return q.UnitGuid.HasValue && OwnsUnit(view, q.UnitGuid.Value);

                case StatusEffectsKind:
                    return q.EntityGuid.HasValue && OwnsAnyEntity(view, q.EntityGuid.Value);

                case DistrictPropertiesKind:
                    return q.SettlementGuid.HasValue &&
                           q.DistrictGuid.HasValue &&
                           OwnsDistrict(view, q.SettlementGuid.Value, q.DistrictGuid.Value);

                default:
                    return false;
            }
        }

        private static bool OnlyExtendedPayloadForKind(NativeEmpireQueryResponse resp, string kind) =>
            (resp.PropertyBreakdown != null) == (kind == PropertyBreakdownKind) &&
            (resp.DistrictFailures != null) == (kind == DistrictFailuresKind) &&
            (resp.FortificationBreakdown != null) == (kind == FortificationBreakdownKind) &&
            (resp.DepositExtraction != null) == (kind == DepositExtractionKind) &&
            (resp.TradeRoads != null) == (kind == TradeRoadsKind) &&
            (resp.MinorTendency != null) == (kind == MinorTendencyKind) &&
            (resp.MinorTreatyEffects != null) == (kind == MinorTreatyEffectsKind) &&
            (resp.UnitProperties != null) == (kind == UnitPropertiesKind) &&
            (resp.UnitVeterancy != null) == (kind == UnitVeterancyKind) &&
            (resp.StatusEffects != null) == (kind == StatusEffectsKind) &&
            (resp.DistrictProperties != null) == (kind == DistrictPropertiesKind);

        private static bool KnownAnyEmpireInBoth(
            EmpireCompleteHumanView before,
            EmpireCompleteHumanView after,
            int viewer,
            int empireIndex)
        {
            if (empireIndex < 0) return false;
            if (empireIndex == viewer) return before.Meta.EmpireIndex == viewer && after.Meta.EmpireIndex == viewer;
            return KnowsAnyEmpire(before, empireIndex) && KnowsAnyEmpire(after, empireIndex);
        }

        private static bool SafeTradeRoadList(
            EmpireCompleteHumanView before,
            EmpireCompleteHumanView after,
            int viewer,
            bool canSeeStolen,
            List<TradeNodeRoadCountEntryDto> list)
        {
            if (list == null) return false;
            var seen = new HashSet<int>();
            for (int i = 0; i < list.Count; i++)
            {
                var row = list[i];
                if (row == null || !seen.Add(row.EmpireIndex) ||
                    !KnownAnyEmpireInBoth(before, after, viewer, row.EmpireIndex))
                    return false;
                if (!canSeeStolen && row.IsStolen.HasValue)
                    return false;
            }
            return true;
        }

        private static bool SafeUnitContextGuid(EmpireCompleteHumanView view, ulong contextGuid) =>
            contextGuid != 0UL &&
            ((view.Meta.EmpireGuid != 0UL && view.Meta.EmpireGuid == contextGuid) ||
             OwnsSettlement(view, contextGuid));

        private static bool IsAllowedFailedExtendedResponse(NativeEmpireQueryRequest q, NativeEmpireQueryResponse resp) =>
            q != null && resp != null &&
            !resp.Succeeded &&
            q.Kind == PropertyBreakdownKind &&
            string.Equals(resp.RequestStatus, UnknownPropertyNameStatus, StringComparison.Ordinal);

        private static bool ValidAvailablePropertyNames(List<string> names)
        {
            if (names == null) return false;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < names.Count; i++)
            {
                string item = names[i];
                if (string.IsNullOrWhiteSpace(item) || !seen.Add(item.Trim()))
                    return false;
            }
            return true;
        }

        private static bool ValidPropertyLineHierarchy(
            List<NativeBreakdownLineDto> lines,
            List<PropertyBreakdownLineHierarchyDto> hierarchy)
        {
            if (hierarchy == null) return true;
            if (lines == null || hierarchy.Count != lines.Count) return false;
            for (int i = 0; i < hierarchy.Count; i++)
            {
                var h = hierarchy[i];
                if (h == null) return false;
                if (h.IndentationLevel.HasValue && h.IndentationLevel.Value < 0) return false;
            }
            return true;
        }

        private static bool SafeExtendedResponse(
            EmpireCompleteHumanView before,
            EmpireCompleteHumanView after,
            NativeEmpireQueryRequest q,
            NativeEmpireQueryResponse resp)
        {
            switch (q.Kind)
            {
                case PropertyBreakdownKind:
                {
                    var p = resp.PropertyBreakdown;
                    if ((PlayerPropertyCatalog.Current(before) || PlayerPropertyCatalog.Current(after)) &&
                        (!PlayerPropertyCatalog.Read(before, q.EntityGuid.Value).Safe(p, resp.Succeeded) ||
                         !PlayerPropertyCatalog.Read(after, q.EntityGuid.Value).Safe(p, resp.Succeeded))) return false;
                    string reqProp = q.PropertyName.Trim();
                    string expectedSub = q.SubPropertyName != null ? q.SubPropertyName.Trim() : null;
                    bool propMatches = p.PropertyName == reqProp ||
                        (resp.Succeeded &&
                         !string.IsNullOrWhiteSpace(p.PropertyName) &&
                         !string.IsNullOrWhiteSpace(p.LocalizedPropertyName) &&
                         string.Equals(p.LocalizedPropertyName.Trim(), reqProp, StringComparison.OrdinalIgnoreCase));
                    if (p.EntityGuid != q.EntityGuid.Value ||
                        !OwnsAnyEntity(before, p.EntityGuid) ||
                        !OwnsAnyEntity(after, p.EntityGuid) ||
                        !propMatches ||
                        p.SubPropertyName != expectedSub ||
                        p.Lines == null ||
                        p.Lines.Contains(null))
                        return false;
                    if (!resp.Succeeded)
                    {
                        bool validTopTitle = p.TopMatchedDisplayTitle == null ||
                            (!string.IsNullOrWhiteSpace(p.TopMatchedDisplayTitle) &&
                             p.AvailablePropertyNames != null && p.AvailablePropertyNames.Count > 0);
                        return string.Equals(resp.RequestStatus, UnknownPropertyNameStatus, StringComparison.Ordinal) &&
                               p.Lines.Count == 0 &&
                               p.LineHierarchy == null &&
                               !p.CurrentValueExact.HasValue &&
                               !p.IsEditableStockProperty.HasValue &&
                               ValidAvailablePropertyNames(p.AvailablePropertyNames) &&
                               validTopTitle;
                    }
                    if (p.TopMatchedDisplayTitle != null || !ValidPropertyLineHierarchy(p.Lines, p.LineHierarchy))
                        return false;
                    return p.AvailablePropertyNames == null || ValidAvailablePropertyNames(p.AvailablePropertyNames);
                }

                case DistrictFailuresKind:
                {
                    var p = resp.DistrictFailures;
                    if (p.SettlementGuid != q.SettlementGuid.Value ||
                        !OwnsSettlement(before, p.SettlementGuid) ||
                        !OwnsSettlement(after, p.SettlementGuid) ||
                        string.IsNullOrEmpty(p.DistrictName) || p.DistrictName!=q.DefinitionName ||
                        p.Tiles == null ||
                        q.TileIndices == null ||
                        p.Tiles.Count != q.TileIndices.Count)
                        return false;
                    var returnedTiles = new List<int>(p.Tiles.Count);
                    for (int i = 0; i < p.Tiles.Count; i++)
                    {
                        var row = p.Tiles[i];
                        if (row == null || row.TileIndex != q.TileIndices[i])
                            return false;
                        bool isNatProject = IsNationalProjectDistrictName(before, p.DistrictName) ||
                                            IsNationalProjectDistrictName(after, p.DistrictName);
                        bool natRadiusUnseen = isNatProject &&
                            (!AllTilesInNationalProjectRadiusLiveVisible(before, p.DistrictName, row.TileIndex) ||
                             !AllTilesInNationalProjectRadiusLiveVisible(after, p.DistrictName, row.TileIndex));
                        if (!EchoedPosition(before, row, natRadiusUnseen) || !EchoedPosition(after, row, natRadiusUnseen))
                            return false;
                        if (!string.IsNullOrEmpty(row.FailureFlags) &&
                            row.FailureFlags.IndexOf("EnemyOnPosition", StringComparison.Ordinal) >= 0 &&
                            (IsFoggedTileInView(before, row.TileIndex) || IsFoggedTileInView(after, row.TileIndex)))
                            return false;
                        if (HasFailureFlagToken(row.FailureFlags, "InvalidExtractor") &&
                            (!HasVisibleDepositAtTile(before, row.TileIndex) ||
                             !HasVisibleDepositAtTile(after, row.TileIndex)))
                            return false;
                        if ((HasFailureFlagToken(row.FailureFlags, "POIPrerequisiteNoStrategicDeposit") ||
                             HasFailureFlagToken(row.FailureFlags, "POIPrerequisiteNoLuxuryDeposit")) &&
                            (!HasVisibleDepositAtTile(before, row.TileIndex) ||
                             !HasVisibleDepositAtTile(after, row.TileIndex)))
                            return false;
                        if (HasFailureFlagToken(row.FailureFlags, "POIPrerequisiteNoResourceDeposit") &&
                            (!HasVisibleDepositOrPoiAtTile(before, row.TileIndex) ||
                             !HasVisibleDepositOrPoiAtTile(after, row.TileIndex)))
                            return false;
                        if (HasFailureFlagToken(row.FailureFlags, "ConstructionInProgressOnPosition") &&
                            (!HasVisibleConstructionCoveringTile(before, q.Viewer, row.TileIndex) ||
                             !HasVisibleConstructionCoveringTile(after, q.Viewer, row.TileIndex)))
                            return false;
                        if ((HasFailureFlagToken(row.FailureFlags, "NationalProjectRadiusOnOtherEmpire") ||
                             HasFailureFlagToken(row.FailureFlags, "NationalProjectRadiusDistrictInside") ||
                             HasFailureFlagToken(row.FailureFlags, "NationalProjectRadiusConstructionInside")) &&
                            (!AllTilesInNationalProjectRadiusLiveVisible(before, p.DistrictName, row.TileIndex) ||
                             !AllTilesInNationalProjectRadiusLiveVisible(after, p.DistrictName, row.TileIndex)))
                            return false;
                        if (natRadiusUnseen)
                        {
                            if (row.CanPlace == true)
                                return false;
                            if (HasFailureFlagToken(row.FailureFlags, "TileNotExplored") &&
                                (!HasUnexploredTileInNationalProjectRadius(before, p.DistrictName, row.TileIndex) ||
                                 !HasUnexploredTileInNationalProjectRadius(after, p.DistrictName, row.TileIndex)))
                                return false;
                        }
                        returnedTiles.Add(row.TileIndex);
                    }
                    return ValidDistrictFailureTiles(before, p.SettlementGuid, returnedTiles) &&
                           ValidDistrictFailureTiles(after, p.SettlementGuid, returnedTiles);
                }

                case FortificationBreakdownKind:
                {
                    var p = resp.FortificationBreakdown;
                    if (resp.RequestStatus!="Completed" || p.SettlementGuid != q.SettlementGuid.Value ||
                        p.DistrictGuid != q.DistrictGuid.Value ||
                        !MatchingDistrict(before,after,p.SettlementGuid,p.DistrictGuid,null) ||
                        p.Parts == null)
                        return false;
                    for (int i = 0; i < p.Parts.Count; i++) if (p.Parts[i] == null) return false;
                    return true;
                }

                case DepositExtractionKind:
                {
                    var p = resp.DepositExtraction;
                    if (p.TileIndex != q.TileIndex.Value ||
                        !CanInspectDeposit(before, p.TileIndex) ||
                        !CanInspectDeposit(after, p.TileIndex) ||
                        p.Lines == null)
                        return false;
                    for (int i = 0; i < p.Lines.Count; i++) if (p.Lines[i] == null) return false;
                    return true;
                }

                case TradeRoadsKind:
                {
                    var p = resp.TradeRoads;
                    if (p.TerritoryIndex < 0 || p.TradeNodeIndex < 0) return false;
                    if (!q.TerritoryIndex.HasValue || q.TradeNodeIndex.HasValue || p.TerritoryIndex != q.TerritoryIndex.Value)
                        return false;
                    if (!p.NodeTileIndex.HasValue || p.NodeTileIndex.Value < 0)
                        return false;
                    if (!CanSeeTradeNode(before, p.TerritoryIndex, p.NodeTileIndex) ||
                        !CanSeeTradeNode(after, p.TerritoryIndex, p.NodeTileIndex))
                        return false;
                    if (!SafeTradeRoadCountFlags(p))
                        return false;
                    bool canSeeStolen =
                        CanSeeTradeNodeStolen(before, p.TerritoryIndex, p.NodeTileIndex) &&
                        CanSeeTradeNodeStolen(after, p.TerritoryIndex, p.NodeTileIndex);
                    return SafeTradeRoadList(before, after, q.Viewer, canSeeStolen, p.SellingRoads) &&
                           SafeTradeRoadList(before, after, q.Viewer, canSeeStolen, p.BuyingRoads) &&
                           SafeTradeRoadList(before, after, q.Viewer, canSeeStolen, p.InternalRoads);
                }

                case MinorTendencyKind:
                {
                    var p = resp.MinorTendency;
                    if (p.MinorEmpireIndex != q.MinorEmpireIndex.Value ||
                        !KnowsMinor(before, p.MinorEmpireIndex) ||
                        !KnowsMinor(after, p.MinorEmpireIndex) ||
                        string.IsNullOrEmpty(p.AxisName)) return false;
                    if (p.IsAxisActive != true)
                        return !p.CurrentAxisValue.HasValue && !p.TargetAxisValue.HasValue &&
                            !p.LocalEmpireAxisValue.HasValue && p.KnownInfluencingEmpires == null;
                    if (p.KnownInfluencingEmpires==null) return true;
                    var seen = new HashSet<int>();
                    for (int i = 0; i < p.KnownInfluencingEmpires.Count; i++)
                    {
                        int emp = p.KnownInfluencingEmpires[i];
                        if (!seen.Add(emp) || !KnownMajorInBoth(before, after, q.Viewer, emp))
                            return false;
                    }
                    return true;
                }

                case MinorTreatyEffectsKind:
                {
                    var p = resp.MinorTreatyEffects;
                    return p.MinorEmpireIndex == q.MinorEmpireIndex.Value &&
                           KnowsMinor(before, p.MinorEmpireIndex) &&
                           KnowsMinor(after, p.MinorEmpireIndex) &&
                           ValidMinorTreatyName(before.Diplomacy?.MinorTreatyNames,p.TreatyName) &&
                           ValidMinorTreatyName(after.Diplomacy?.MinorTreatyNames,p.TreatyName) &&
                           string.Equals(p.TreatyName, q.MinorTreatyName.Trim(), StringComparison.OrdinalIgnoreCase) &&
                           p.EffectLines != null;
                }

                case UnitPropertiesKind:
                {
                    var p = resp.UnitProperties;
                    if (p.HealthRegenBreakdown == null || p.HealthRegenBreakdown.Contains(null)) return false;
                    if (q.UnitGuid.HasValue)
                    {
                        return p.UnitGuid.HasValue &&
                               p.UnitGuid.Value == q.UnitGuid.Value &&
                               OwnsUnit(before, p.UnitGuid.Value) &&
                               OwnsUnit(after, p.UnitGuid.Value);
                    }
                    if (p.UnitGuid.HasValue || string.IsNullOrEmpty(p.DefinitionName))
                        return false;
                    if (q.SettlementGuid.HasValue && p.ContextGuid != q.SettlementGuid)
                        return false;
                    if (q.ContextGuid.HasValue && p.ContextGuid != q.ContextGuid)
                        return false;
                    if (p.ContextGuid.HasValue &&
                        (!SafeUnitContextGuid(before, p.ContextGuid.Value) || !SafeUnitContextGuid(after, p.ContextGuid.Value)))
                        return false;
                    return true;
                }

                case UnitVeterancyKind:
                {
                    var p = resp.UnitVeterancy;
                    return p.UnitGuid == q.UnitGuid.Value &&
                           OwnsUnit(before, p.UnitGuid) &&
                           OwnsUnit(after, p.UnitGuid) &&
                           p.AlreadyAppliedEffects != null &&
                           p.NextEffectsToUnlock != null;
                }

                case StatusEffectsKind:
                {
                    var p = resp.StatusEffects;
                    if (p.EntityGuid != q.EntityGuid.Value ||
                        !OwnsAnyEntity(before, p.EntityGuid) ||
                        !OwnsAnyEntity(after, p.EntityGuid) ||
                        p.Categories == null)
                        return false;
                    for (int i = 0; i < p.Categories.Count; i++)
                    {
                        var cat = p.Categories[i];
                        if (cat == null || string.IsNullOrEmpty(cat.CategoryName) ||
                            cat.LocalizedEffects == null || cat.CostModifierLines == null)
                            return false;
                    }
                    return true;
                }

                case DistrictPropertiesKind:
                {
                    var p = resp.DistrictProperties;
                    return resp.RequestStatus=="Completed" && p.SettlementGuid==q.SettlementGuid.Value &&
                        p.DistrictGuid==q.DistrictGuid.Value &&
                        MatchingDistrict(before,after,p.SettlementGuid,p.DistrictGuid,p);
                }

                default:
                    return false;
            }
        }
    }
}
