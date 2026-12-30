using Amplitude.Mercury.Interop;
using HumankindArena.Contracts;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;
using AIArmy = Amplitude.Mercury.Interop.AI.Entities.Army;
using AIGameSnapshot = Amplitude.Mercury.Interop.AI.GameSnapshot;
using AIWorldSnapshot = Amplitude.Mercury.Interop.AI.WorldSnapshot;

namespace HumankindLLMBridge
{
    internal static partial class BattlePreviewOrders
    {
        private static bool IsSamePreviewTurn(BattlePreviewDto response, AIGameSnapshot game) =>
            game != null && response.GameId == SandboxAccess.GameId && response.Turn == game.Turn &&
            SnapshotSyncHook.MatchesLoad(response.LoadId);

        // Apply the same visibility test for an ID-based read and for a real order. The public
        // response for every unresolved GUID is identical, independent of the reason it was hidden.
        private static bool TryResolveVisibleGuid(int viewer, BattlePreviewRequestDto request,
            AIGameSnapshot game, AIWorldSnapshot world, PresentationLookup presentation, out ResolvedTarget target)
        {
            target = null;
            if (game == null || world?.Tiles == null || viewer < 0) return false;
            if (request.TargetDistrictGuid == 0UL && request.TargetSettlementGuid==0UL)
            {
                ulong id = request.TargetArmyGuid != 0UL ? request.TargetArmyGuid : request.TargetGuid;
                var army = FindArmyByGuidAnyEmpire(game, id);
                if (army != null)
                    return TryBuildArmyTarget(viewer, army, game, world, out target, out _, out _);
                if (request.TargetArmyGuid != 0UL) return false;
            }
            if (presentation == null || presentation.DistrictCount <= 0) return false;
            ulong districtId = request.TargetDistrictGuid != 0UL ? request.TargetDistrictGuid : request.TargetGuid;
            DistrictInfo district;
            if (request.TargetSettlementGuid!=0)
            {
                if (!IsSettlementCenterVisible(request.TargetSettlementGuid,viewer,game,world) ||
                    !TryFindMainBoroughDistrict(presentation,request.TargetSettlementGuid,out district))return false;
            }
            else if (!TryFindDistrictByGuid(presentation,districtId,out district))return false;
            return TryBuildDistrictTarget(viewer, district, game, world, out target, out _, out _);
        }

        private static bool IsSettlementCenterVisible(ulong settlementId, int viewer, AIGameSnapshot game, AIWorldSnapshot world)
        {
            if (settlementId == 0UL || world?.Territories == null || game == null) return false;
            foreach (var territory in world.Territories)
            {
                var city = territory?.Settlement;
                if (city == null || (ulong)city.SimulationEntityGUID != settlementId) continue;
                return IsTileInWorld(world, city.TileIndex) && IsExploredForViewer(game, city.TileIndex, viewer) &&
                       IsVisibleForViewer(game, city.TileIndex, viewer);
            }
            return false;
        }

        internal static bool TryResolveVisibleAttackTarget(int viewer, ulong guid, out int tile, out string kind,out ulong? visibleCenter)
        {
            tile = -1;
            kind=null;visibleCenter=null;
            if (guid == 0UL || !TryResolveVisibleGuid(viewer, new BattlePreviewRequestDto { TargetGuid = guid },
                    AISnapshots.Game, AISnapshots.World, BuildPresentationLookup(), out var target) ||
                target.Guid != guid) return false; // settlement IDs must first resolve to a specific visible district
            tile = target.TileIndex;
            kind=target.Kind;
            if (target.SettlementGuid!=0 && IsSettlementCenterVisible(target.SettlementGuid,viewer,AISnapshots.Game,AISnapshots.World))
                visibleCenter=target.SettlementGuid;
            return true;
        }

        private static bool TryRefreshParticipants(int viewer, ulong attackerGuid, int attackerTile,
            ResolvedTarget expected, AIGameSnapshot game, AIWorldSnapshot world, PresentationLookup presentation, out AIArmy attacker)
        {
            attacker = null;
            if (game == null || world?.Tiles == null) return false;
            attacker = FindArmyByGuid(FindMajorEmpire(game, viewer)?.Armies, attackerGuid);
            if (attacker == null || attacker.EmpireIndex != viewer || attacker.TileIndex != attackerTile) return false;
            return TryResolveVisibleGuid(viewer, new BattlePreviewRequestDto { TargetGuid = expected.Guid },
                       game, world, presentation, out var live) &&
                   live.Guid == expected.Guid && live.Kind == expected.Kind &&
                   live.EmpireIndex == expected.EmpireIndex && live.TileIndex == expected.TileIndex &&
                   live.SettlementGuid == expected.SettlementGuid;
        }

        internal static bool HasVisibleForeignArmyAtTile(int viewer, int tile)
        {
            var game = AISnapshots.Game;
            return game != null && IsExploredForViewer(game, tile, viewer) && IsVisibleForViewer(game, tile, viewer) &&
                   FindVisibleForeignArmyAtTile(game, viewer, tile) != null;
        }
    }
}
