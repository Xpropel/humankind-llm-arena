using System;
using System.Collections.Generic;
using System.Globalization;
using Amplitude.Mercury;
using Amplitude.Mercury.Data.Simulation;
using HumankindArena.Contracts;

namespace HumankindLLMBridge
{
    internal static partial class OrderExecutor
    {
        // Native DepartmentOfIndustry.ValidateOrderEnqueueConstructible returns a bare bool with zero
        // FailureFlags (SR09_bankrupt_terraformation_placement_highsea.il.txt L1003-L1120).
        // Evaluate read-only snapshot predicates under CityRead.Locked, then dispatch sync-thread
        // ConstructibleHelper.IsValid / CanAffordPopulationCost via SnapshotSyncHook when Invalid has no clues.
        private static GameActionResultDto EnrichEnqueueInvalidDiagnostics(
            int seat,
            string name,
            int? tile,
            ulong settlementGuid,
            GameActionResultDto result)
        {
            if (result == null || result.Succeeded || !string.Equals(result.OrderResponse, "Invalid", StringComparison.OrdinalIgnoreCase))
                return result;
            if (string.IsNullOrWhiteSpace(name))
                return result;

            var details = new List<string>();
            var engineFlags = new List<string>();
            ConstructibleDefinition syncDef = null;
            try
            {
                CityRead.Locked(() =>
                {
                    var me = FindMajorEmpire(seat);
                    if (me == null) { details.Add("EmpireMissing"); return false; }
                    var city = FindOwnSettlementForSpawn(seat, settlementGuid);
                    if (city?.Empire?.EmpireIndex != seat) { details.Add("SettlementNotOwned"); return false; }
                    if (!city.IsAbleToProduce) details.Add("ProductionLocked");
                    if ((city.CityFlags & Amplitude.Mercury.Simulation.CityFlags.Captured) != 0) details.Add("SettlementCaptured");
                    if ((city.CityFlags & Amplitude.Mercury.Simulation.CityFlags.Besieged) != 0) details.Add("SettlementBesieged");
                    if (city.AvailableConstructions == null) { details.Add("AvailableConstructionsUnavailable"); return false; }

                    int matchCount = 0;
                    int matchIdx = 0;
                    for (int i = 0; i < city.AvailableConstructions.Length; i++)
                    {
                        var def = city.AvailableConstructions[i].ConstructibleDefinition;
                        if (def != null && def.Name.ToString() == name) { matchCount++; matchIdx = i; }
                    }
                    if (matchCount != 1)
                    {
                        details.Add(matchCount == 0 ? "CatalogEntryMissing" : "AmbiguousCatalogEntry");
                        return false;
                    }

                    var entry = city.AvailableConstructions[matchIdx];
                    var matchedDef = entry.ConstructibleDefinition;
                    syncDef = matchedDef;
                    if (matchedDef != null && matchedDef.IsPositionable != tile.HasValue)
                        details.Add($"PositionableMismatch(Def={matchedDef.IsPositionable}, HasTile={tile.HasValue})");

                    var maskedFlags = CompleteHumanStateExtractor.MaskHiddenSpawnArmyFailureFlags(entry.FailureFlags, matchedDef, city, seat);
                    var maskedFull = CompleteHumanStateExtractor.MaskHiddenSpawnArmyFailureFlags(entry.FullFailureFlags, matchedDef, city, seat);
                    string flagText = NativeFlags.Describe(maskedFull);
                    if (string.IsNullOrEmpty(flagText) || flagText == "None") flagText = NativeFlags.Describe(maskedFlags);
                    if (!string.IsNullOrEmpty(flagText) && flagText != "None")
                    {
                        details.Add("ConstructionFailureFlags=" + flagText);
                        engineFlags.Add(flagText);
                    }

                    decimal? moneyStock = NativeValue.Exact(me.MoneyStock);
                    decimal? infStock = NativeValue.Exact(me.InfluenceStock);
                    decimal? moneyInstant = NativeValue.ExactPrice(entry.MoneyInstantCost);
                    decimal? infInstant = NativeValue.ExactPrice(entry.InfluenceInstantCost);
                    if (moneyInstant is decimal reqMoney && reqMoney > 0m && moneyStock.HasValue && moneyStock.Value < reqMoney)
                        details.Add($"InsufficientMoneyInstant(Available={moneyStock.Value.ToString("0.######", CultureInfo.InvariantCulture)}, Required={reqMoney.ToString("0.######", CultureInfo.InvariantCulture)})");
                    if (infInstant is decimal reqInf && reqInf > 0m && infStock.HasValue && infStock.Value < reqInf)
                        details.Add($"InsufficientInfluenceInstant(Available={infStock.Value.ToString("0.######", CultureInfo.InvariantCulture)}, Required={reqInf.ToString("0.######", CultureInfo.InvariantCulture)})");
                    return true;
                });

                if ((details.Count == 0 || (details.Count == 1 && details[0] == "ProductionLocked")) && syncDef != null)
                {
                    int resolvedTile = tile.HasValue ? tile.Value : WorldPosition.Invalid.ToTileIndex();
                    bool dispatched = SnapshotSyncHook.TryExecuteOnSandboxSyncThread(() =>
                    {
                        var simEmp = SandboxAccess.TryGetSimMajorEmpire(seat);
                        var simCity = SandboxAccess.TryGetSimulationEntity(settlementGuid);
                        if (simEmp == null || simCity == null || !CompleteHumanStateExtractor.OwnsLiveSettlement(simCity, simEmp))
                            return "SyncOwnershipMismatch";
                        var cityFlagsField = HarmonyLib.AccessTools.Field(simCity.GetType(), "CityFlags");
                        if (cityFlagsField?.GetValue(simCity) is Amplitude.Mercury.Simulation.CityFlags scFlags &&
                            (scFlags & Amplitude.Mercury.Simulation.CityFlags.Captured) != 0)
                            return "SettlementCaptured";
                        if (MiBuyoutIsValid == null)
                            return "EnqueueSyncReflectionMissing";
                        if (MiBuyoutIsValid.Invoke(null, new object[] { syncDef, simCity, resolvedTile }) is bool isValid && !isValid)
                        {
                            string tileFact = string.Empty;
                            var worldTiles = Amplitude.Mercury.Interop.AI.Snapshots.World?.Tiles;
                            var gameSnap = Amplitude.Mercury.Interop.AI.Snapshots.Game;
                            if (worldTiles != null && gameSnap != null && resolvedTile >= 0 && resolvedTile < worldTiles.Length &&
                                gameSnap.IsPositionExploredFor(resolvedTile, seat))
                            {
                                var wt = worldTiles[resolvedTile];
                                bool tileVis = gameSnap.IsPositionVisibleFor(resolvedTile, seat);
                                bool visibleArmy = tileVis && wt.Army != null && (wt.Army.EmpireIndex == seat || !CompleteHumanStateExtractor.IsArmyInvisibleToViewer(wt.Army, seat));
                                string distName = tileVis ? (string.IsNullOrEmpty(wt.DistrictName) ? "none" : wt.DistrictName) : "fogged";
                                tileFact = ", tileArmy=" + (tileVis ? (visibleArmy ? "present" : "none") : "fogged") +
                                    ", tileDistrict=" + distName;
                            }
                            return "ConstructibleIsValid=false(tile=" + resolvedTile + ", def=" + syncDef.Name.ToString() + tileFact + ")";
                        }
                        if (FiBuyoutMajorTreasury != null && MiBuyoutAffordPop != null)
                        {
                            var treasury = FiBuyoutMajorTreasury.GetValue(simEmp);
                            if (treasury != null && MiBuyoutAffordPop.Invoke(treasury, new object[] { simCity, syncDef }) is bool affordPop && !affordPop)
                                return "CanAffordPopulationCost=false";
                        }
                        return null;
                    }, out string syncDiag);
                    if (!dispatched) details.Add("EnqueueSyncDispatchUnavailable");
                    else if (!string.IsNullOrEmpty(syncDiag)) details.Add(syncDiag);
                }
            }
            catch (Exception ex)
            {
                CaptureDiagnostics.Unavailable();
                details.Add("EnqueueDiagUnavailable:" + ex.GetType().Name);
            }

            if (details.Count == 0)
                details.Add("NativeValidatorRejectedWithoutFlags(check queue cap, BuyoutOnly, tile IsValid, or instant costs)");
            if (engineFlags.Count > 0 && (result.EngineFailureFlags == null || result.EngineFailureFlags.Count == 0))
                result.EngineFailureFlags = engineFlags;
            string suffix = " [" + string.Join("; ", details) + "]";
            result.Message = string.IsNullOrEmpty(result.Message) ? suffix.TrimStart() : (result.Message + suffix);
            return result;
        }
    }
}
