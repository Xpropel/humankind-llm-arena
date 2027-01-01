using System;
using System.Collections.Generic;
using System.Reflection;
using Amplitude;
using Amplitude.Framework.Simulation;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Interop.AI.Data;
using HarmonyLib;
using HumankindArena.Contracts;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;
using UISnapshots = Amplitude.Mercury.Interop.Snapshots;
using AIWorldSnapshot = Amplitude.Mercury.Interop.AI.WorldSnapshot;
using AIEmpire = Amplitude.Mercury.Interop.AI.Entities.MajorEmpire;
using AIArmy = Amplitude.Mercury.Interop.AI.Entities.Army;
using GameUiData = Amplitude.Mercury.Interop.GameSnapshot.Data;
using BiomeDefinition = Amplitude.Mercury.Data.World.BiomeDefinition;
using NaturalWonderDefinition = Amplitude.Mercury.Data.World.NaturalWonderDefinition;

namespace HumankindLLMBridge
{
    /// <summary>
    /// Batch 1 (P0-A) T5 helpers: resolves the previously-silent map / settlement fields from
    /// authoritative sources (L1 Simulation + world definition tables) and normalises engine
    /// sentinel values before they reach the DTOs:
    ///   - biome / natural wonder / true landmark names (no more POI-internal names in LandmarkName),
    ///   - per-edge river crossing (TileInfo.RiverDownstream chain semantics),
    ///   - continent names, territory IsOwnedByCity, culture-belief -> empire resolution,
    ///   - district live InactiveFlags / HealthRatio / FortificationLevel (L1 Simulation.District),
    ///   - MovementCost / BorderDistance sentinels (impassable / no-border => -1).
    /// All helpers are read-only and never mutate the simulation.
    /// </summary>
    internal static partial class CompleteHumanStateExtractor
    {
        // ---------------------------------------------------------------- reflection caches
        private static readonly Type SandboxTypeRef = AccessTools.TypeByName("Amplitude.Mercury.Sandbox.Sandbox");
        private static readonly FieldInfo FiSandboxWorldRef = SandboxTypeRef != null ? AccessTools.Field(SandboxTypeRef, "World") : null;
        private static readonly Type SimWorldRefType = FiSandboxWorldRef != null ? FiSandboxWorldRef.FieldType : null;
        private static readonly FieldInfo FiWorldLandmarkInfos = SimWorldRefType != null ? AccessTools.Field(SimWorldRefType, "LandmarkInfo") : null;
        private static readonly FieldInfo FiWorldNaturalWonderInfos = SimWorldRefType != null ? AccessTools.Field(SimWorldRefType, "NaturalWonderInfo") : null;
        private static readonly FieldInfo FiWorldDistrictInfoMap = SimWorldRefType != null ? AccessTools.Field(SimWorldRefType, "DistrictInfoMap") : null;
        private static readonly FieldInfo FiWorldDistrictInfo = SimWorldRefType != null ? AccessTools.Field(SimWorldRefType, "DistrictInfo") : null;
        private static readonly Type SimWorldTablesType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.World+Tables");
        private static readonly FieldInfo FiTablesBiomeDefinitions = SimWorldTablesType != null ? AccessTools.Field(SimWorldTablesType, "BiomeDefinitions") : null;
        private static readonly FieldInfo FiTablesNaturalWonderDefinitions = SimWorldTablesType != null ? AccessTools.Field(SimWorldTablesType, "NaturalWonderDefinitions") : null;
        private static readonly Type SimDistrictRefType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.District");
        private static readonly FieldInfo FiSimDistrictInactiveFlags = SimDistrictRefType != null ? AccessTools.Field(SimDistrictRefType, "InactiveFlags") : null;
        private static readonly FieldInfo FiSimDistrictIsFortified = SimDistrictRefType != null ? AccessTools.Field(SimDistrictRefType, "IsFortified") : null;



        private static float? NormalizeMovementCost(FixedPoint cost) => NativeValue.Price(cost);

        /// <summary>AI Tile.BorderDistance uses int.MaxValue when the tile has no owned border; map to -1.</summary>
        private static int NormalizeBorderDistance(int borderDistance)
        {
            return borderDistance == int.MaxValue || borderDistance < 0 ? -1 : borderDistance;
        }

        // ------------------------------------------------------------ definition tables (L1)
        private static BiomeDefinition[] TryGetBiomeDefinitionTable()
        {
            try
            {
                if (FiTablesBiomeDefinitions != null)
                {
                    var arr = FiTablesBiomeDefinitions.GetValue(null) as BiomeDefinition[];
                    if (arr != null && arr.Length > 0) return arr;
                }
            }
            catch
            {
                CaptureDiagnostics.Unavailable(); // Fall through to presentation world snapshot definition table.
            }

            try
            {
                var data = UISnapshots.WorldSnapshot?.PresentationData;
                if (data?.BiomeDefinitions != null && data.BiomeDefinitions.Length > 0)
                    return data.BiomeDefinitions;
            }
            catch { CaptureDiagnostics.Unavailable(); /* Non-fatal. */ }

            return null;
        }

        private static NaturalWonderDefinition[] TryGetNaturalWonderDefinitionTable()
        {
            try
            {
                if (FiTablesNaturalWonderDefinitions != null)
                {
                    var arr = FiTablesNaturalWonderDefinitions.GetValue(null) as NaturalWonderDefinition[];
                    if (arr != null && arr.Length > 0) return arr;
                }
            }
            catch { CaptureDiagnostics.Unavailable(); /* Non-fatal. */ }

            try
            {
                var data = UISnapshots.WorldSnapshot?.PresentationData;
                if (data?.NaturalWonderDefinitions != null && data.NaturalWonderDefinitions.Length > 0)
                    return data.NaturalWonderDefinitions;
            }
            catch { CaptureDiagnostics.Unavailable(); /* Non-fatal. */ }

            return null;
        }

        /// <summary>
        /// L1 Simulation.World.LandmarkInfo is indexed by TileInfo.LandmarkIndex (same index space:
        /// World.LoadLandmarks fills it from the generated landmark list, entity index == array index).
        /// </summary>
        private static ArrayWithFrame<LandmarkInfo>? TryGetWorldLandmarkInfo()
        {
            try
            {
                if (FiSandboxWorldRef == null || FiWorldLandmarkInfos == null) return null;
                object world = FiSandboxWorldRef.GetValue(null);
                if (world == null) return null;
                object raw = FiWorldLandmarkInfos.GetValue(world);
                if (raw == null) return null;
                var frame = (ArrayWithFrame<LandmarkInfo>)raw;
                if (frame.Data == null || frame.Data.Length == 0) return null;
                return frame;
            }
            catch
            {
                CaptureDiagnostics.Unavailable();
                return null;
            }
        }

        /// <summary>L1 Simulation.World.NaturalWonderInfo (one entry per natural wonder instance).</summary>
        private static ArrayWithFrame<NaturalWonderInfo>? TryGetWorldNaturalWonderInfo()
        {
            try
            {
                if (FiSandboxWorldRef == null || FiWorldNaturalWonderInfos == null) return null;
                object world = FiSandboxWorldRef.GetValue(null);
                if (world == null) return null;
                object raw = FiWorldNaturalWonderInfos.GetValue(world);
                if (raw == null) return null;
                var frame = (ArrayWithFrame<NaturalWonderInfo>)raw;
                if (frame.Data == null || frame.Data.Length == 0) return null;
                return frame;
            }
            catch
            {
                CaptureDiagnostics.Unavailable();
                return null;
            }
        }

        private static Dictionary<int, int> BuildNaturalWonderIndexByTile(ArrayWithFrame<NaturalWonderInfo>? frame)
        {
            var byTile = new Dictionary<int, int>(64);
            if (!frame.HasValue) return byTile;
            var data = frame.Value.Data;
            if (data == null) return byTile;
            int count = frame.Value.Length >= 0 ? Math.Min(frame.Value.Length, data.Length) : 0;
            for (int i = 0; i < count; i++)
            {
                try
                {
                    var info = data[i];
                    if (info.WorldPositions != null && info.WorldPositions.Length > 0)
                    {
                        for (int p = 0; p < info.WorldPositions.Length; p++)
                        {
                            int tileIndex = info.WorldPositions[p].ToTileIndex();
                            if (tileIndex >= 0 && !byTile.ContainsKey(tileIndex)) byTile[tileIndex] = i;
                        }
                    }
                    else if (info.CenterTileIndex >= 0 && !byTile.ContainsKey(info.CenterTileIndex))
                    {
                        byTile[info.CenterTileIndex] = i;
                    }
                }
                catch { CaptureDiagnostics.Unavailable(); /* Non-fatal: skip malformed natural wonder entry. */ }
            }
            return byTile;
        }

        // ------------------------------------------------------------------ name resolution
        private static string ResolveBiomeName(BiomeDefinition[] biomeDefinitions, TileInfo tileInfo)
        {
            if (biomeDefinitions == null || biomeDefinitions.Length == 0) return string.Empty;
            int idx = tileInfo.Biome;
            if (idx < 0 || idx >= biomeDefinitions.Length) return string.Empty;
            var def = biomeDefinitions[idx];
            return def != null ? def.Name.ToString() : string.Empty;
        }

        /// <summary>
        /// True landmark name from TileInfo.LandmarkIndex. World.LoadLandmarks fills Simulation.World.LandmarkInfo
        /// (indexed by the same landmark index) with the generated landmark definition name. Never returns a
        /// POI definition name: TileInfo.PointOfInterest is a different feature and is not masqueraded as a
        /// landmark any more. FoW is enforced by the caller (only explored hexes are emitted at all).
        /// </summary>
        private static string ResolveLandmarkName(ArrayWithFrame<LandmarkInfo>? landmarkInfos, TileInfo tileInfo)
        {
            if (!landmarkInfos.HasValue || tileInfo.LandmarkIndex == byte.MaxValue) return string.Empty;
            var data = landmarkInfos.Value.Data;
            int idx = tileInfo.LandmarkIndex;
            if (data == null || idx < 0 || idx >= data.Length) return string.Empty;

            var info = data[idx];
            if (info.IsDestroyed) return string.Empty;
            return info.LandmarkDefinitionName.ToString();
        }

        /// <summary>
        /// Natural wonder name (real definition name, not a POI name). Primary source is the L1
        /// World/Tables.NaturalWonderDefinitions table addressed by TileInfo.GetNaturalWonderDefinitionIndex()
        /// (the same table the presentation WorldSnapshot/Data exposes); the L1 natural-wonder instance table is
        /// only a fallback when the definition table is unavailable. FoW: the caller only emits explored hexes.
        /// </summary>
        private static string ResolveNaturalWonderName(
            ArrayWithFrame<NaturalWonderInfo>? naturalWonderInfos,
            Dictionary<int, int> wonderIndexByTile,
            NaturalWonderDefinition[] naturalWonderDefinitions,
            TileInfo tileInfo,
            int tileIndex)
        {
            if (!tileInfo.HasNaturalWonder()) return string.Empty;

            if (naturalWonderDefinitions != null)
            {
                int defIdx = tileInfo.GetNaturalWonderDefinitionIndex();
                if (defIdx >= 0 && defIdx < naturalWonderDefinitions.Length && naturalWonderDefinitions[defIdx] != null)
                    return naturalWonderDefinitions[defIdx].Name.ToString();
            }

            if (naturalWonderInfos.HasValue && wonderIndexByTile != null &&
                wonderIndexByTile.TryGetValue(tileIndex, out int wonderIdx))
            {
                var data = naturalWonderInfos.Value.Data;
                if (data != null && wonderIdx >= 0 && wonderIdx < data.Length)
                {
                    var info = data[wonderIdx];
                    if (!StaticString.IsNullOrEmpty(info.NaturalWonderDefinitionName))
                        return info.NaturalWonderDefinitionName.ToString();
                }
            }

            return string.Empty;
        }

        private static string ResolveContinentName(AIWorldSnapshot worldSnap, int continentIndex)
        {
            if (worldSnap?.ContinentInfo == null || continentIndex < 0 || continentIndex >= worldSnap.ContinentInfo.Length)
                return string.Empty;
            var info = worldSnap.ContinentInfo[continentIndex];
            if (string.IsNullOrEmpty(info.ContinentName)) return string.Empty;
            // LIVE-06: ContinentInfo.ContinentName stores the localization key ("%Ocean4Title"), not the
            // display name the human map shows ("Hydra"). Resolve it at the extractor layer so the render
            // layer never has to special-case continent keys.
            return ResolveContinentDisplayName(info.ContinentName, continentIndex);
        }

        /// <summary>
        /// Resolves the engine continent display name. <c>ContinentInfo.ContinentName</c> stores the
        /// localization key itself (live: "%Ocean4Title"); the human map shows the localized value
        /// ("Hydra"). Falls back to the raw value only when the localization database cannot resolve it.
        /// </summary>
        private static string ResolveContinentDisplayName(string rawName, int continentIndex)
        {
            if (string.IsNullOrEmpty(rawName)) return string.Empty;
            string localized = ResolveLocalizationDisplayText(rawName);
            if (!string.IsNullOrEmpty(localized)) return localized;

            var uiData = UISnapshots.GameSnapshot?.PresentationData;
            if (uiData != null)
            {
                var continents = uiData.ContinentInfo;
                if (continents.Data != null && continentIndex >= 0 && continentIndex < continents.Length)
                {
                    string uiName = continents[continentIndex].ContinentName;
                    if (!string.IsNullOrEmpty(uiName) && !string.Equals(uiName, rawName, StringComparison.Ordinal))
                    {
                        localized = ResolveLocalizationDisplayText(uiName);
                        if (!string.IsNullOrEmpty(localized)) return localized;
                    }
                }
            }

            // Unresolved: keep the raw value (render layer masks obvious raw keys) instead of losing info.
            return rawName;
        }

        // =====================================================================================
        // C2 / LIVE-06/09: display-name + sentinel normalization helpers (called from
        // EmpireInfoFacts.NormalizeViewL10nAndSentinels)
        // =====================================================================================
        private static void NormalizeTerritoryDisplayNames(EmpireCompleteHumanView view)
        {
            var territories = view.Map?.ExploredTerritories;
            if (territories == null) return;
            for (int i = 0; i < territories.Count; i++)
            {
                var territory = territories[i];
                if (territory == null || !territory.ContinentIndex.HasValue || string.IsNullOrEmpty(territory.ContinentName)) continue;
                territory.ContinentName = ResolveContinentDisplayName(territory.ContinentName, territory.ContinentIndex.Value);
            }
        }

        private static void NormalizeDepositDisplayNames(EmpireCompleteHumanView view)
        {
            var territories = view.Map?.ExploredTerritories;
            if (territories != null)
            {
                for (int t = 0; t < territories.Count; t++)
                {
                    var deposits = territories[t]?.ExploredResourceDeposits;
                    if (deposits == null) continue;
                    for (int d = 0; d < deposits.Count; d++)
                    {
                        var deposit = deposits[d];
                        if (deposit == null) continue;
                        string display = ResolveResourceDisplayName(view, deposit.ResourceName);
                        if (!string.IsNullOrEmpty(display)) deposit.LocalizedResourceName = display;
                    }
                }
            }

            var settlements = view.Settlements;
            if (settlements == null) return;
            for (int s = 0; s < settlements.Count; s++)
            {
                var options = settlements[s]?.DepositDevelopmentOptions;
                if (options == null) continue;
                for (int d = 0; d < options.Count; d++)
                {
                    var option = options[d];
                    if (option == null) continue;
                    string rawName = !string.IsNullOrEmpty(option.NormalizedResourceId)
                        ? option.NormalizedResourceId
                        : option.ResourceName;
                    string display = ResolveResourceDisplayName(view, rawName);
                    if (string.IsNullOrEmpty(display) && !string.IsNullOrEmpty(option.ResourceName))
                        display = ResolveResourceDisplayName(view, option.ResourceName);
                    if (!string.IsNullOrEmpty(display)) option.LocalizedResourceName = display;
                }
            }
        }

        /// <summary>
        /// Resolves a resource display name for the viewer: first the viewer's own economy ledger
        /// (already localized: "Horses"), then the localization database, then the normalized public id
        /// ("Strategic03"/"Luxury21") instead of the internal "ResourceNN".
        /// </summary>
        private static string ResolveResourceDisplayName(EmpireCompleteHumanView view, string rawName)
        {
            if (string.IsNullOrEmpty(rawName)) return string.Empty;
            string normalized = NormalizeInternalResourceId(rawName);

            var resources = view.Economy?.Resources;
            if (resources != null)
            {
                for (int i = 0; i < resources.Count; i++)
                {
                    var resource = resources[i];
                    if (resource == null || string.IsNullOrEmpty(resource.Name)) continue;
                    if (!string.Equals(resource.Name, normalized, StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(resource.Name, rawName, StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (!string.IsNullOrEmpty(resource.LocalizedName)) return resource.LocalizedName;
                }
            }

            string localized = ResolveLocalizationDisplayText(rawName);
            if (!string.IsNullOrEmpty(localized)) return localized;

            // "ResourceNN" is an internal id, never a display name; the normalized id is public.
            if (rawName.StartsWith("Resource", StringComparison.OrdinalIgnoreCase) &&
                rawName.Length == 10 && int.TryParse(rawName.Substring(8), out _))
                return normalized;
            return rawName;
        }

        // =====================================================================================
        // L1 UI snapshot lookups (allowed global GameSnapshot.Data)
        // =====================================================================================
        /// <summary>
        /// Viewer-safe lookup of the allowed global <c>GameSnapshot.Data.TerritoryInfo</c> row (public
        /// territorial state: claimed / patrolled / admin center / demilitarized / round house).
        /// </summary>
        private static Amplitude.Mercury.Interop.TerritoryInfo? TryGetUiTerritoryInfo(GameUiData uiData, int territoryIndex)
        {
            if (uiData == null || territoryIndex < 0) return null;
            try
            {
                var territories = uiData.TerritoryInfo;
                if (territories.Data == null || territoryIndex >= territories.Length) return null;
                return territories[territoryIndex];
            }
            catch
            {
                CaptureDiagnostics.Unavailable();
                return null;
            }
        }

        // =====================================================================================
        // P1-6 / SRC-060: visible/collectable curiosities (GameSnapshot.Data.CollectibleInfo)
        // =====================================================================================
        /// <summary>
        /// Emits the viewer's visible/collectable curiosities from the allowed global
        /// <c>GameSnapshot.Data.CollectibleInfo</c> snapshot. FoW: only explored tiles; a row is emitted only
        /// when the viewer sees or fog-detected it. Pool slots without a live GUID, collected rows and
        /// consumed rows (availability bits 0) are excluded.
        /// </summary>
        private static void ExtractVisibleCollectiblesFromUiSnapshot(
            EmpireCompleteHumanView view,
            AIEmpire me,
            Amplitude.Mercury.Interop.AI.GameSnapshot gameSnap,
            AIWorldSnapshot worldSnap)
        {
            var map = view.Map;
            int viewerIndex = me != null ? me.EmpireIndex : -1;
            if (gameSnap == null || viewerIndex < 0 || viewerIndex >= 32) return;
            int totalTiles = worldSnap?.Tiles != null ? worldSnap.Tiles.Length : 0;
            var tileInfos = worldSnap?.TileInfo;

            bool hasL1Pool = WorldL1Pools.TryGetCollectibleInfoPool(out var l1Pool, out int l1Cap);
            var uiData = hasL1Pool ? null : UISnapshots.GameSnapshot?.PresentationData;
            var uiCollectibles = uiData != null ? uiData.CollectibleInfo : default(ArrayWithFrame<CollectibleInfo>);
            bool hasUiCollectibles = !hasL1Pool && uiCollectibles.Data != null && uiCollectibles.Length > 0;

            if (!hasL1Pool && !hasUiCollectibles)
            {
                // Fallback: previous L1 AI world snapshot pool (may be empty in live; kept for safety).
                if (worldSnap == null) return;
                var worldCollectibles = worldSnap.CollectibleInfos;
                if (worldCollectibles.Data == null || worldCollectibles.Length == 0) return;
                int worldColCount = Math.Min(worldCollectibles.Length, worldCollectibles.Data.Length);
                for (int i = 0; i < worldColCount; i++)
                {
                    var col = worldCollectibles[i];
                    // B-C2: freed/default pool slots keep PoolAllocationIndex < 0 and the default TileIndex = 0.
                    if (col.PoolAllocationIndex < 0 || col.SimulationEntityGUID == 0UL) continue;
                    if (col.PoolAllocationIndex != i) continue;
                    if (col.EmpireAvailabilityBits == 0) continue; // consumed/removed at turn end
                    if (col.TileIndex < 0 || col.TileIndex >= totalTiles) continue;
                    if (!gameSnap.IsPositionExploredFor(col.TileIndex, viewerIndex)) continue;
                    if ((col.EmpireCollectedBits & me.EmpireBits) != 0) continue;
                    bool liveVisible = gameSnap.IsPositionVisibleFor(col.TileIndex, viewerIndex);
                    bool fogDetected = !liveVisible && ((col.EmpireDetectedBits & me.EmpireBits) != 0);
                    if (!liveVisible && !fogDetected) continue;
                    var worldPos = worldSnap.Tiles[col.TileIndex].WorldPosition;
                    int? terrIdx = GetTileTerritoryIndex(tileInfos, col.TileIndex);
                    if (!terrIdx.HasValue) continue;
                    AddVisibleCollectible(map, col.CollectibleDefinitionName.ToString(), i, col.TileIndex,
                        worldPos.Column, worldPos.Row, terrIdx.Value,
                        fogDetected, (col.EmpireAvailabilityBits & me.EmpireBits) != 0,
                        (col.EmpireCollectedBits & me.EmpireBits) != 0, liveVisible);
                }
                return;
            }

            int colCount = hasL1Pool ? l1Cap : Math.Min(uiCollectibles.Length, uiCollectibles.Data.Length);
            for (int i = 0; i < colCount; i++)
            {
                var col = hasL1Pool ? l1Pool[i] : uiCollectibles[i];
                // B-C2: same pool-identity gate as the L1 fallback branch above (availability 0 = consumed).
                if (col.PoolAllocationIndex < 0 || col.SimulationEntityGUID == 0UL) continue;
                if (col.PoolAllocationIndex != i) continue;
                if (col.EmpireAvailabilityBits == 0) continue;
                if (col.TileIndex < 0 || col.TileIndex >= totalTiles) continue;
                if (!gameSnap.IsPositionExploredFor(col.TileIndex, viewerIndex)) continue;

                bool liveVisible = gameSnap.IsPositionVisibleFor(col.TileIndex, viewerIndex);
                bool detected = false;
                try { detected = col.IsDetectedBy(viewerIndex); }
                catch (Exception ex) { CaptureDiagnostics.Unavailable(); WarnCollectibleDetectedUnavailable(ex); detected = false; }
                if (!liveVisible && !detected) continue;

                bool collected = false;
                try { collected = col.IsCollectedThisTurnBy(viewerIndex); } catch { CaptureDiagnostics.Unavailable(); continue; }
                bool collectedPersistent = (col.EmpireCollectedBits & me.EmpireBits) != 0;
                if (collected || collectedPersistent) continue;

                bool? available = null;
                try { available = col.IsAvailableFor(viewerIndex); } catch { CaptureDiagnostics.Unavailable(); /* availability unknown */ }

                var worldPos = worldSnap.Tiles[col.TileIndex].WorldPosition;
                int? terrIdx = GetTileTerritoryIndex(tileInfos, col.TileIndex);
                if (!terrIdx.HasValue) continue;
                AddVisibleCollectible(map, col.CollectibleDefinitionName.ToString(), i, col.TileIndex,
                    worldPos.Column, worldPos.Row, terrIdx.Value,
                    !liveVisible && detected, available, false, liveVisible);
            }
        }

        private static long _lastCollectibleDetectWarnTicks;

        private static void WarnCollectibleDetectedUnavailable(Exception ex)
        {
            long nowTicks = System.Diagnostics.Stopwatch.GetTimestamp();
            long prevTicks = System.Threading.Interlocked.Read(ref _lastCollectibleDetectWarnTicks);
            if (prevTicks != 0 && nowTicks - prevTicks < System.Diagnostics.Stopwatch.Frequency * 5) return;
            if (System.Threading.Interlocked.CompareExchange(ref _lastCollectibleDetectWarnTicks, nowTicks, prevTicks) == prevTicks)
                Plugin.Log?.LogWarning("[MapAndSettlementLiveDataHelpers] IsDetectedBy unavailable: " + ex.GetType().Name);
        }

        private static void AddVisibleCollectible(
            MapVisionState map,
            string definitionName,
            int collectibleIndex,
            int tileIndex,
            int column,
            int row,
            int territoryIndex,
            bool detectedThroughFog,
            bool? availableToCollect,
            bool collected,
            bool liveVisible)
        {
            map.VisibleCollectibles.Add(new CuriosityDto
            {
                CollectibleIndex = collectibleIndex,
                CollectibleType = definitionName,
                DefinitionName = definitionName,
                TileIndex = tileIndex,
                Column = column,
                Row = row,
                TerritoryIndex = territoryIndex,
                DetectedThroughFog = detectedThroughFog,
                IsAvailableToCollect = availableToCollect,
                IsVisible = liveVisible,
                IsCollected = collected
            });
        }

        private static int? GetTileTerritoryIndex(TileInfo[] tileInfos, int tileIndex)
        {
            if (tileInfos == null || tileIndex < 0 || tileIndex >= tileInfos.Length) return null;
            return tileInfos[tileIndex].TerritoryIndex;
        }

        /// <summary>
        /// Tile -> UI CollectibleInfo index map used for <see cref="HexTileCompleteState.CollectibleIndex"/>.
        /// The AI tile's own CollectibleIndex is not synchronized in live (always 0), so the UI global
        /// snapshot is the authoritative source. When <paramref name="foWFilter"/> is true only rows the
        /// viewer can see/detect are returned (viewer view); false returns every row (god view).
        /// </summary>
        private static Dictionary<int, int> BuildCollectibleIndexByTile(
            GameUiData uiData,
            Amplitude.Mercury.Interop.AI.GameSnapshot gameSnap,
            int viewerIndex,
            bool foWFilter)
        {
            var byTile = new Dictionary<int, int>(64);
            if (foWFilter && (gameSnap == null || viewerIndex < 0 || viewerIndex >= 32)) return byTile;
            bool hasL1Pool = WorldL1Pools.TryGetCollectibleInfoPool(out var l1Pool, out int l1Cap);
            if (!hasL1Pool && uiData == null)
                uiData = UISnapshots.GameSnapshot?.PresentationData;
            var collectibles = !hasL1Pool && uiData != null ? uiData.CollectibleInfo : default(ArrayWithFrame<CollectibleInfo>);
            if (!hasL1Pool && collectibles.Data == null) return byTile;

            if (AISnapshots.World?.Tiles == null) return byTile;
            int totalTiles = AISnapshots.World.Tiles.Length;
            int colCount = hasL1Pool ? l1Cap : Math.Min(collectibles.Length, collectibles.Data.Length);
            for (int i = 0; i < colCount; i++)
            {
                var col = hasL1Pool ? l1Pool[i] : collectibles[i];
                // B-C2/V67-M1: freed pool slots and consumed collectibles (availability 0) must never map a tile, even in GodView.
                if (col.PoolAllocationIndex < 0 || col.SimulationEntityGUID == 0UL) continue;
                if (col.PoolAllocationIndex != i) continue;
                if (col.EmpireAvailabilityBits == 0) continue;
                if (col.TileIndex < 0 || col.TileIndex >= totalTiles) continue;
                if (foWFilter)
                {
                    if (!gameSnap.IsPositionExploredFor(col.TileIndex, viewerIndex)) continue;
                    if ((col.EmpireCollectedBits & (1 << viewerIndex)) != 0) continue;
                    try { if (col.IsCollectedThisTurnBy(viewerIndex)) continue; } catch { CaptureDiagnostics.Unavailable(); continue; }
                    bool liveVisible = gameSnap.IsPositionVisibleFor(col.TileIndex, viewerIndex);
                    bool detected = false;
                    if (!liveVisible)
                    {
                        try { detected = col.IsDetectedBy(viewerIndex); }
                        catch (Exception ex) { CaptureDiagnostics.Unavailable(); WarnCollectibleDetectedUnavailable(ex); detected = false; }
                    }
                    if (!liveVisible && !detected) continue;
                }
                if (!byTile.ContainsKey(col.TileIndex)) byTile[col.TileIndex] = i;
            }
            return byTile;
        }

        // =====================================================================================
        // P1-6 / SRC-011: mercenary contracts (GameSnapshot.Data.MercenaryInfo / ArmyInfo)
        // =====================================================================================
        private static void ExtractViewerMercenaryFacts(EmpireCompleteHumanView view, AIEmpire me)
        {
            int viewerIndex = me != null ? me.EmpireIndex : -1;
            if (viewerIndex < 0) return;
            bool hasL1ArmyPool = WorldL1Pools.TryGetArmyInfoPool(out var l1ArmyPool, out int l1ArmyCap);
            bool hasL1MercPool = WorldL1Pools.TryGetMercenaryInfoPool(out var l1MercPool, out int l1MercCap);
            var uiData = (!hasL1ArmyPool || !hasL1MercPool) ? UISnapshots.GameSnapshot?.PresentationData : null;
            if (!hasL1ArmyPool && !hasL1MercPool && uiData == null) return;

            // Contract slots are native lookup keys only. A repeated GUID does not
            // authorize a join, even if one copy appears in the player's roster.
            var armyInfoByGuid = new Dictionary<ulong, Amplitude.Mercury.Interop.ArmyInfo>(64);
            var armyContracts = new Dictionary<ulong,(int Slot,bool Locked)>();
            var ambiguous = new HashSet<ulong>();
            var uiArmyInfos = !hasL1ArmyPool && uiData != null ? uiData.ArmyInfo : default(ArrayWithFrame<Amplitude.Mercury.Interop.ArmyInfo>);
            if (hasL1ArmyPool || uiArmyInfos.Data != null)
            {
                int armyCount = hasL1ArmyPool ? l1ArmyCap : Math.Min(uiArmyInfos.Length, uiArmyInfos.Data.Length);
                for (int i = 0; i < armyCount; i++)
                {
                    var armyInfo = hasL1ArmyPool ? l1ArmyPool[i] : uiArmyInfos[i];
                    if (armyInfo.PoolAllocationIndex != i || armyInfo.SimulationEntityGUID == 0UL) continue;
                    if (armyContracts.ContainsKey(armyInfo.SimulationEntityGUID))
                    {
                        ambiguous.Add(armyInfo.SimulationEntityGUID);
                        armyInfoByGuid.Remove(armyInfo.SimulationEntityGUID);
                        continue;
                    }
                    armyContracts[armyInfo.SimulationEntityGUID]=(armyInfo.MercenaryIndex,armyInfo.IsLocked || armyInfo.IsLockedByBattle);
                    if (armyInfo.EmpireIndex != viewerIndex) continue;
                    if (!armyInfoByGuid.ContainsKey(armyInfo.SimulationEntityGUID))
                        armyInfoByGuid[armyInfo.SimulationEntityGUID] = armyInfo;
                }
            }

            // Mercenary contracts where the viewer is a party.
            var uiMercs = !hasL1MercPool && uiData != null ? uiData.MercenaryInfo : default(ArrayWithFrame<MercenaryInfo>);
            bool frameTorn = false;
            int armyFrameBefore = hasL1ArmyPool ? l1ArmyPool.Frame : -1;
            int mercFrameBefore = hasL1MercPool ? l1MercPool.Frame : -1;
            var pendingContracts = new List<MercenaryInfoDto>();
            var pendingDurationByArmy = new Dictionary<ulong, int>();
            if (hasL1MercPool || uiMercs.Data != null)
            {
                int mercCount = hasL1MercPool ? l1MercCap : Math.Min(uiMercs.Length, uiMercs.Data.Length);
                var contracts=new HashSet<ulong>();
                for(int i=0;i<mercCount;i++)
                {
                    var row = hasL1MercPool ? l1MercPool[i] : uiMercs[i];
                    if(row.PoolAllocationIndex==i && (ulong)row.ArmyGUID!=0UL && !contracts.Add(row.ArmyGUID))ambiguous.Add(row.ArmyGUID);
                }
                for (int i = 0; i < mercCount; i++)
                {
                    var merc = hasL1MercPool ? l1MercPool[i] : uiMercs[i];
                    bool hasArmy=armyContracts.TryGetValue(merc.ArmyGUID,out var binding);
                    bool liveBattleLocked=hasArmy && binding.Slot==i && binding.Locked;
                    if (merc.PoolAllocationIndex < 0 || (ulong)merc.ArmyGUID == 0UL ||
                        !liveBattleLocked && merc.NumberOfTurnRemaining <= 0) continue;
                    if (merc.PoolAllocationIndex != i || ambiguous.Contains(merc.ArmyGUID) ||
                        !MercenaryScope.InForce(merc.NumberOfTurnRemaining,i,hasArmy?(int?)binding.Slot:null,liveBattleLocked) ||
                        merc.TurnWhenRentingStarted>view.Meta.Turn || merc.RenterEmpireIndex==merc.LenderEmpireIndex)continue;
                    bool viewerParty = merc.RenterEmpireIndex == viewerIndex ||
                                       merc.LenderEmpireIndex == viewerIndex ||
                                       merc.OriginalLenderEmpireIndex == viewerIndex;
                    if (!viewerParty) continue;

                    ulong armyGuid = merc.ArmyGUID;
                    var dto = new MercenaryInfoDto
                    {
                        ArmyGuid = armyGuid,
                        RenterEmpireIndex = MercenaryScope.KnownParty(view,merc.RenterEmpireIndex),
                        LenderEmpireIndex = MercenaryScope.KnownParty(view,merc.LenderEmpireIndex),
                        OriginalLenderEmpireIndex = MercenaryScope.KnownParty(view,merc.OriginalLenderEmpireIndex),
                        NumberOfTurnRemaining = PublicTimer(merc.NumberOfTurnRemaining),
                        TurnWhenRentingStarted = PublicTimer(merc.TurnWhenRentingStarted),
                        BattleThirdPartyReinforcement = merc.BattleThirdPartyReinforcement
                    };
                    if (MercenaryScope.Party(dto,viewerIndex)) pendingContracts.Add(dto);
                }
            }

            if (view.Military?.OwnArmies != null && view.Military.OwnArmies.Count > 0)
            {
                for (int a = 0; a < view.Military.OwnArmies.Count; a++)
                {
                    var armyDto = view.Military.OwnArmies[a];
                    if (armyDto == null || armyDto.ArmyGuid == 0UL) continue;
                    if (!armyInfoByGuid.TryGetValue(armyDto.ArmyGuid, out var ownInfo)) continue;
                    int? durationTurns = PublicTimer(ownInfo.MercenaryDurationInTurns);
                    if (durationTurns.HasValue)
                        pendingDurationByArmy[armyDto.ArmyGuid] = durationTurns.Value;
                }
            }

            frameTorn = (hasL1ArmyPool && l1ArmyPool.Frame != armyFrameBefore) ||
                        (hasL1MercPool && l1MercPool.Frame != mercFrameBefore);
            if (frameTorn)
            {
                CaptureDiagnostics.Unavailable();
                return;
            }
            for (int c = 0; c < pendingContracts.Count; c++)
            {
                var dto = pendingContracts[c];
                view.Economy.MercenaryInfos.Add(dto);
            }
            // Only the owner sees the synchronized duration on its army.
            if (view.Military?.OwnArmies == null || view.Military.OwnArmies.Count == 0) return;
            for (int a = 0; a < view.Military.OwnArmies.Count; a++)
            {
                var armyDto = view.Military.OwnArmies[a];
                if (armyDto == null || armyDto.ArmyGuid == 0UL) continue;
                if (pendingDurationByArmy.TryGetValue(armyDto.ArmyGuid, out int durationTurns))
                    armyDto.MercenaryDurationInTurns = durationTurns;
            }
        }

        // Terrain describes river flow. A crossing belongs to a specific
        // unit's path request (TransitionFlags.EnteringRiver), not a fixed edge.
        // -------------------------------------------- culture belief index -> empire index (L1)
        // Query the game's major-empire mapping. A participant can have no land,
        // and a minor territory is never evidence for a major empire's identity.
        private static readonly Type CultureSandbox=AccessTools.TypeByName("Amplitude.Mercury.Sandbox.Sandbox");
        private static readonly FieldInfo NativeCulture=CultureSandbox==null?null:AccessTools.Field(CultureSandbox,"CultureManager");
        private static readonly MethodInfo NativeEmpireBelief=NativeCulture==null?null:
            AccessTools.Method(NativeCulture.FieldType,"GetEmpireBeliefIndex",new[]{typeof(int)});

        private static int? ResolveCultureEmpireFromBelief(AIWorldSnapshot worldSnap, int beliefIndex)
        {
            if (beliefIndex < 0 || worldSnap == null || NativeEmpireBelief == null) return null;
            try
            {
                var empires = AISnapshots.Game?.MajorEmpires;
                var manager = NativeCulture.GetValue(null);
                if (empires == null || manager == null) return null;
                int? found = null;
                foreach (var empire in empires)
                {
                    if (empire == null || empire.EmpireIndex < 0 ||
                        !(NativeEmpireBelief.Invoke(manager, new object[] { empire.EmpireIndex }) is short index) ||
                        index != beliefIndex) continue;
                    if (found.HasValue) return null;
                    found = empire.EmpireIndex;
                }
                return found;
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); return null; }
        }

        // ------------------------------------------------------------ district live state (L1)
        private struct DistrictLiveState
        {
            public bool? IsFortified;
            public string InactiveFlags;
            public float? HealthRatio;
            public float? Stability,Pollution,Healing;
        }

        // Synchronous L1 Sandbox.World.DistrictInfoMap + PoolAllocator<DistrictInfo> access.
        // Live in ZeroRender and immediately updated on mid-turn district buyouts; checks frame tear.
        private static bool TryGetWorldDistrictInfoSources(out object world, out int[] districtInfoMap,
            out Amplitude.Mercury.PoolAllocator<DistrictInfo> districtInfoPool, out int frameBefore)
        {
            world = null; districtInfoMap = null; districtInfoPool = null; frameBefore = -1;
            try
            {
                if (FiSandboxWorldRef == null || FiWorldDistrictInfoMap == null || FiWorldDistrictInfo == null)
                    return false;
                world = FiSandboxWorldRef.GetValue(null);
                if (world == null) return false;
                var map = FiWorldDistrictInfoMap.GetValue(world) as int[];
                var pool = FiWorldDistrictInfo.GetValue(world) as Amplitude.Mercury.PoolAllocator<DistrictInfo>;
                if (map == null || pool == null) return false;
                int frame = pool.Frame;
                int capacity = pool.Capacity;
                if (frame < 0 || capacity < 0) return false;
                districtInfoMap = map;
                districtInfoPool = pool;
                frameBefore = frame;
                return true;
            }
            catch (Exception)
            {
                world = null;
                return false;
            }
        }

        private static bool IsWorldDistrictInfoUnchanged(object world, int[] districtInfoMap,
            Amplitude.Mercury.PoolAllocator<DistrictInfo> districtInfoPool, int frameBefore) =>
            world != null && districtInfoMap != null && districtInfoPool != null &&
            ReferenceEquals(FiSandboxWorldRef.GetValue(null), world) &&
            ReferenceEquals(FiWorldDistrictInfoMap.GetValue(world), districtInfoMap) &&
            ReferenceEquals(FiWorldDistrictInfo.GetValue(world), districtInfoPool) &&
            districtInfoPool.Frame == frameBefore;

        // DistrictInfo already contains the final displayed fortification level.
        // Never infer a zero from the absence of a fortified settlement row.
        internal static bool OwnDestinationMatches(int seat,ulong city,ulong district,int tile) =>
            OwnDistrictInfo(seat,city,district,tile).HasValue;

        private static DistrictInfo? OwnDistrictInfo(int seat, ulong city, ulong district, int tile)
        {
            if (seat<0 || city==0 || district==0 || tile<0) return null;
            try
            {
                if (TryGetWorldDistrictInfoSources(out var world, out var map, out var pool, out int frameBefore))
                {
                    DistrictInfo? found = null;
                    int slot = tile < map.Length ? map[tile] : -1;
                    if (slot >= 0 && slot < pool.Capacity)
                    {
                        var row = pool[slot];
                        if (row.PoolAllocationIndex == slot && row.EmpireIndex == seat && row.TileIndex == tile &&
                            row.SimulationEntityGUID == district && row.SettlementSimulationEntityGUID == city)
                            found = row;
                    }
                    if (IsWorldDistrictInfoUnchanged(world, map, pool, frameBefore) &&
                        (tile >= map.Length || map[tile] == slot))
                        return found;
                    CaptureDiagnostics.Unavailable();
                    return null;
                }
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); /* Fall back to PresentationData if L1 unavailable. */ }

            try
            {
                var frame=UISnapshots.GameSnapshot?.PresentationData;
                if (frame?.DistrictInfoIndexMap==null || tile>=frame.DistrictInfoIndexMap.Length ||
                    frame.DistrictInfo.Data==null || frame.DistrictInfo.Length>frame.DistrictInfo.Data.Length) return null;
                int slot=frame.DistrictInfoIndexMap[tile];
                if (slot<0 || slot>=frame.DistrictInfo.Length || frame.GetDistrictIndexAt(tile)!=slot) return null;
                var row=frame.DistrictInfo[slot];
                if (row.PoolAllocationIndex!=slot || row.EmpireIndex!=seat || row.TileIndex!=tile ||
                    row.SimulationEntityGUID!=district || row.SettlementSimulationEntityGUID!=city) return null;
                return row;
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); return null; }
        }

        private static DistrictLiveState TryReadDistrictLiveState(ulong districtGuid, BaseSimulationEntity city, object viewer)
        {
            var state = new DistrictLiveState();
            if (districtGuid == 0UL) return state;

            try
            {
                object simDistrict = SandboxAccess.TryGetRawSimulationEntityObject(districtGuid);
                if (simDistrict == null || SimDistrictRefType == null || !SimDistrictRefType.IsInstanceOfType(simDistrict))
                    return state;

                var reference = AccessTools.Field(SimDistrictRefType, "Settlement")?.GetValue(simDistrict);
                if (reference == null || !OwnsLiveSettlement(city, viewer) ||
                    !ReferenceEquals(city, AccessTools.Property(reference.GetType(), "Entity")?.GetValue(reference, null)))
                    return state;
                if (FiSimDistrictInactiveFlags != null)
                    state.InactiveFlags = FormatEngineEnumFlags(FiSimDistrictInactiveFlags.GetValue(simDistrict));

                if (FiSimDistrictIsFortified?.GetValue(simDistrict) is bool fortified)
                    state.IsFortified=fortified;

                var baseEntity = simDistrict as BaseSimulationEntity;
                if (baseEntity != null)
                {
                    if (baseEntity.TryGetPropertyValue("HealthRatio", out FixedPoint healthRatio))
                        state.HealthRatio = NativeValue.Price(healthRatio);
                    if (baseEntity.TryGetPropertyValue("PublicOrderNet", out FixedPoint publicOrderNet))
                        state.Stability = NativeValue.Number(publicOrderNet);
                    if (baseEntity.TryGetPropertyValue("PollutionNet",out FixedPoint pollution))
                        state.Pollution=NativeValue.Number(pollution);
                    if (baseEntity.TryGetPropertyValue("PollutionHealingNet",out FixedPoint healing))
                        state.Healing=NativeValue.Number(healing);
                }
            }
            catch
            {
                CaptureDiagnostics.Unavailable();
            }
            return state;
        }

        /// <summary>Renders a game flags enum without relying on a [Flags] attribute on the engine enum.</summary>
        private static string FormatEngineEnumFlags(object flagsValue) => NativeFlags.Describe(flagsValue);

        // -------------------------------------------------------------- resource visibility
        /// <summary>
        /// Resolves whether a resource type is strategic. Batch 2 fix: the old implementation compared
        /// <c>DataSnapshot.Resources[i].Name</c> against <c>"ResourceNN"</c> which never matched, so
        /// <c>ResourceDepositDto.IsStrategic</c> was always false. The authoritative pairing is the
        /// resource definition's own <c>ResourceType</c>.
        /// </summary>
        internal static bool TryResolveResourceIsStrategic(Amplitude.Mercury.Data.Simulation.ResourceType resourceType)
        {
            bool isStrategic;
            bool isLuxury;
            TryGetResourceDataFlags(resourceType, out isStrategic, out isLuxury);
            return isStrategic;
        }

        /// <summary>Resolves strategic/luxury flags for a resource type from the AI data snapshot definitions.</summary>
        private static bool TryGetResourceDataFlags(Amplitude.Mercury.Data.Simulation.ResourceType resourceType,
            out bool isStrategic, out bool isLuxury)
        {
            isStrategic = false; isLuxury = false;
            try
            {
                var dataSnap = AISnapshots.Data;
                if (dataSnap?.Resources == null) return false;
                for (int i = 0; i < dataSnap.Resources.Length; i++)
                {
                    var resourceData = dataSnap.Resources[i];
                    if (resourceData.Definition == null) continue;
                    if (resourceData.Definition.ResourceType != resourceType) continue;
                    isStrategic = resourceData.IsStrategic;
                    isLuxury = resourceData.IsLuxury;
                    return true;
                }
            }
            catch { CaptureDiagnostics.Unavailable(); /* Non-fatal. */ }
            return false;
        }

        /// <summary>Fills each observed edge with the native directional ridge flag.
        /// v0.6.9 (#3 / FB#3): TileInfo.HasRidge bit 0 is whole-hex impassable mountain (bits 1..6 are
        /// RidgeAdjacencies &lt;&lt; 1). Unknown edges carry only their coordinates and direction.
        /// </summary>
        private static void PopulateHexNeighbors(HexTileCompleteState dto, Tile tile, int selfTileIndex, byte ridgeMask,
            Tile[] allTiles, TileInfo[] tileInfos, Amplitude.Mercury.Interop.AI.GameSnapshot gameSnap,
            int viewerEmpireIndex, bool godView)
        {
            if (tile.AdjacentTiles == null || allTiles == null) return;
            bool hasSelfInfo = tileInfos != null && selfTileIndex >= 0 && selfTileIndex < tileInfos.Length;
            for (int d = 0; d < tile.AdjacentTiles.Length; d++)
            {
                var adj = tile.AdjacentTiles[d];
                if (adj.TileIndex < 0 || adj.TileIndex >= allTiles.Length) continue;
                if (d == 0 && tile.AdjacentTiles.Length == 6 && dto.Neighbors.Capacity == 0) dto.Neighbors.Capacity = 6;
                var adjTile = allTiles[adj.TileIndex];
                var wp = adjTile.WorldPosition;
                bool neighbourExplored = godView || (gameSnap != null && gameSnap.IsPositionExploredFor(adj.TileIndex, viewerEmpireIndex));
                bool edgeKnown = neighbourExplored && hasSelfInfo && adj.TileIndex < tileInfos.Length;
                // The engine binds this neighbour slot to a native Hexagon.Direction.
                // Only expose a direction if it round-trips to the same map tile.
                var direction=(Hexagon.Direction)d;
                bool linked=Amplitude.Mercury.WorldPosition.GetTileIndexNeighbour(selfTileIndex,direction)==adj.TileIndex;
                dto.Neighbors.Add(new HexNeighborEdgeDto
                {
                    Direction = linked ? direction.ToString() : null,
                    TileIndex = adj.TileIndex,
                    Column = wp.Column,
                    Row = wp.Row,
                    HasRidge = edgeKnown && linked && d+1<sizeof(byte)*8 ? (bool?)((ridgeMask & (1 << (d + 1))) != 0) : null,
                    // AdjacentTile.IsExploitable is AI debug data. Its value depends on
                    // hidden spawn positions and on foreign settlement identity across a border.
                    FlowsToNeighbour = edgeKnown && linked && tileInfos[selfTileIndex].HasRiver()
                        ? (bool?)(tileInfos[selfTileIndex].RiverDownstream==d) : null
                });
            }
        }

        private static string NormalizeInternalResourceId(Amplitude.Mercury.Data.Simulation.ResourceType type)
            => ResourceAliases.LedgerName(type.ToString());
        private static string NormalizeInternalResourceId(string rawId) => ResourceAliases.LedgerName(rawId);
    }
}
