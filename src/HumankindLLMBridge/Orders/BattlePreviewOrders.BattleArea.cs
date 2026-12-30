using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Amplitude;
using Amplitude.Mercury;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Simulation;
using HumankindArena.Contracts;
using AIGameSnapshot = Amplitude.Mercury.Interop.AI.GameSnapshot;
using AIWorldSnapshot = Amplitude.Mercury.Interop.AI.WorldSnapshot;

namespace HumankindLLMBridge
{
    internal static partial class BattlePreviewOrders
    {
        private const string NativeTerrainTypePrefix = "TerrainType_";

        /// <summary>
        /// Seat-safe native <see cref="RequestBattleArea"/> read. IL-verified
        /// <c>BattleRequestController.ProcessRequestBattleArea</c> is strictly seat-independent,
        /// requires the attacker army to stand at <c>AttackerPosition</c>, and computes neighbour
        /// direction from adjacent tiles. Fails open (returns null) without breaking battle preview.
        /// </summary>
        private static RequestBattleArea TryReadNativeBattleArea(
            bool previewCompleted,
            RequestBattlePreview nativePreview,
            ulong attackerGuid,
            ulong targetGuid,
            int attackerTileIndex,
            int originTileIndex,
            int targetTileIndex,
            bool? attackerIsAdjacent,
            int turn,
            string loadId,
            Func<bool> stillCurrent)
        {
            if (!previewCompleted || nativePreview == null || !nativePreview.IsValid || nativePreview.IsFinished)
                return null;
            if (attackerGuid == 0UL || targetGuid == 0UL || attackerTileIndex < 0 || targetTileIndex < 0)
                return null;
            if (originTileIndex != attackerTileIndex || attackerIsAdjacent != true)
                return null;

            try
            {
                var areaReq = new RequestBattleArea();
                areaReq.Reset();
                areaReq.AttackerArmyGUID = new SimulationEntityGUID(attackerGuid);
                areaReq.TargetGUID = new SimulationEntityGUID(targetGuid);
                areaReq.AttackerPosition = new WorldPosition(originTileIndex);
                areaReq.TargetPosition = new WorldPosition(targetTileIndex);
                areaReq.Positions = new List<WorldPosition>();
                if (areaReq.DeploymentPerGroup == null || areaReq.DeploymentPerGroup.Length < 2)
                {
                    areaReq.DeploymentPerGroup = new[]
                    {
                        new List<WorldPosition>(),
                        new List<WorldPosition>()
                    };
                }
                else
                {
                    if (areaReq.DeploymentPerGroup[0] == null) areaReq.DeploymentPerGroup[0] = new List<WorldPosition>();
                    if (areaReq.DeploymentPerGroup[1] == null) areaReq.DeploymentPerGroup[1] = new List<WorldPosition>();
                }

                return PlayerRequest.Read(areaReq, turn, loadId, stillCurrent, out _)
                    ? areaReq
                    : null;
            }
            catch
            {
                CaptureDiagnostics.Unavailable();
                return null;
            }
        }

        private static void PopulateNativeBattleAreaSummary(
            BattlePreviewDto response,
            RequestBattleArea areaReq,
            ulong expectedAttackerGuid,
            ulong expectedTargetGuid,
            int expectedOriginTile,
            int expectedTargetTile,
            int viewerEmpireIndex,
            AIGameSnapshot gameSnap,
            AIWorldSnapshot worldSnap)
        {
            if (response == null || areaReq == null || gameSnap == null || worldSnap == null || worldSnap.Tiles == null)
                return;
            if ((ulong)areaReq.AttackerArmyGUID != expectedAttackerGuid ||
                (ulong)areaReq.TargetGUID != expectedTargetGuid ||
                !TryPreviewCell(worldSnap, areaReq.AttackerPosition, out int actualOrigin) || actualOrigin != expectedOriginTile ||
                !TryPreviewCell(worldSnap, areaReq.TargetPosition, out int actualTarget) || actualTarget != expectedTargetTile)
            {
                return;
            }

            var positions = areaReq.Positions;
            if (positions == null || positions.Count == 0)
                return;

            var uniqueArenaTiles = new HashSet<int>();
            for (int i = 0; i < positions.Count; i++)
            {
                if (TryPreviewCell(worldSnap, positions[i], out int tileIdx))
                    uniqueArenaTiles.Add(tileIdx);
            }
            if (uniqueArenaTiles.Count == 0)
                return;

            var tileInfos = worldSnap.TileInfo;
            var terrainDefs = worldSnap.TerrainTypeDefinitions;
            var terrainCounts = new Dictionary<string, int>(StringComparer.Ordinal);
            int exploredCount = 0;
            int minElev = int.MaxValue;
            int maxElev = int.MinValue;
            int riverCount = 0;

            foreach (int tileIdx in uniqueArenaTiles)
            {
                if (!IsExploredForViewer(gameSnap, tileIdx, viewerEmpireIndex))
                    continue;

                exploredCount++;
                if (tileInfos == null || tileIdx < 0 || tileIdx >= tileInfos.Length)
                    continue;

                TileInfo ti = tileInfos[tileIdx];
                int elev = ti.Elevation;
                if (elev < minElev) minElev = elev;
                if (elev > maxElev) maxElev = elev;
                if (ti.HasRiver()) riverCount++;

                string terrainLabel = ResolveExploredTerrainLabel(terrainDefs, ti.TerrainType);
                if (!string.IsNullOrEmpty(terrainLabel))
                {
                    terrainCounts[terrainLabel] = terrainCounts.TryGetValue(terrainLabel, out int prev) ? prev + 1 : 1;
                }
            }

            // A-P2-1: Never expose total uniqueArenaTiles.Count when unexplored tiles exist,
            // preventing unexplored impassable terrain, cities, or fogged battles from leaking via (total - explored).
            response.BattleAreaTileCount = exploredCount == uniqueArenaTiles.Count ? exploredCount : (int?)null;
            response.BattleAreaExploredTileCount = exploredCount;

            if (areaReq.DeploymentPerGroup != null && areaReq.DeploymentPerGroup.Length >= 2)
            {
                // ProcessRequestBattleArea IL: DeploymentPerGroup[0] = attacker, DeploymentPerGroup[1] = defender.
                response.AttackerDeploymentTileCount = CountExploredUniquePositions(
                    areaReq.DeploymentPerGroup[0], viewerEmpireIndex, gameSnap, worldSnap);
                response.DefenderDeploymentTileCount = CountExploredUniquePositions(
                    areaReq.DeploymentPerGroup[1], viewerEmpireIndex, gameSnap, worldSnap);
            }

            response.BattleAreaTerrainSummary = FormatExploredTerrainSummary(
                exploredCount, terrainCounts, minElev, maxElev, riverCount);
        }

        private static int? CountExploredUniquePositions(
            List<WorldPosition> positions,
            int viewerEmpireIndex,
            AIGameSnapshot gameSnap,
            AIWorldSnapshot worldSnap)
        {
            if (positions == null) return null;
            var unique = new HashSet<int>();
            for (int i = 0; i < positions.Count; i++)
            {
                if (!TryPreviewCell(worldSnap, positions[i], out int tileIdx)) continue;
                if (!IsExploredForViewer(gameSnap, tileIdx, viewerEmpireIndex)) continue;
                unique.Add(tileIdx);
            }
            return unique.Count;
        }

        private static string ResolveExploredTerrainLabel(
            Amplitude.Mercury.Data.World.TerrainTypeDefinition[] terrainDefs,
            byte terrainTypeIndex)
        {
            if (terrainDefs == null || terrainTypeIndex >= terrainDefs.Length)
                return null;
            var def = terrainDefs[terrainTypeIndex];
            if (def == null || StaticString.IsNullOrEmpty(def.Name))
                return null;
            string raw = def.Name.ToString();
            if (string.IsNullOrWhiteSpace(raw))
                return null;
            if (raw.StartsWith(NativeTerrainTypePrefix, StringComparison.Ordinal) &&
                raw.Length > NativeTerrainTypePrefix.Length)
            {
                return raw.Substring(NativeTerrainTypePrefix.Length);
            }
            return raw;
        }

        private static string FormatExploredTerrainSummary(
            int exploredCount,
            Dictionary<string, int> terrainCounts,
            int minElev,
            int maxElev,
            int riverCount)
        {
            if (exploredCount <= 0) return null;
            var parts = new List<string>(3);

            if (terrainCounts.Count > 0)
            {
                var ordered = new List<KeyValuePair<string, int>>(terrainCounts);
                ordered.Sort((a, b) =>
                {
                    int cmp = b.Value.CompareTo(a.Value);
                    return cmp != 0 ? cmp : StringComparer.Ordinal.Compare(a.Key, b.Key);
                });
                var terrainSb = new StringBuilder(96);
                for (int i = 0; i < ordered.Count; i++)
                {
                    if (i > 0) terrainSb.Append(", ");
                    terrainSb.Append(ordered[i].Key);
                    terrainSb.Append(" x");
                    terrainSb.Append(ordered[i].Value.ToString(CultureInfo.InvariantCulture));
                }
                parts.Add(terrainSb.ToString());
            }

            if (minElev <= maxElev)
            {
                parts.Add(minElev == maxElev
                    ? "Elev " + minElev.ToString(CultureInfo.InvariantCulture)
                    : "Elev " + minElev.ToString(CultureInfo.InvariantCulture) + ".." + maxElev.ToString(CultureInfo.InvariantCulture));
            }

            if (riverCount > 0)
                parts.Add("River x" + riverCount.ToString(CultureInfo.InvariantCulture));

            return parts.Count > 0 ? string.Join(" | ", parts) : null;
        }
    }
}
