using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using HumankindArena.Contracts;
using UISnapshots = Amplitude.Mercury.Interop.Snapshots;

namespace HumankindLLMBridge
{
    internal static partial class CompleteHumanStateExtractor
    {
        // ResourceDeposits is a pool backing array. Empty tail slots can point
        // at tile zero, even via Tile.ResourceDepositIndex. Verify a live map
        // association, including the territory's own deposit collection.
        [NativeSentinel("Native Tile.ResourceDepositIndex: -1 indicates no bound or valid deposit slot.")]
        private static int BoundDeposit(Amplitude.Mercury.Interop.AI.WorldSnapshot world,int tile)
        {
            if (tile<0 || world?.Tiles==null || tile>=world.Tiles.Length ||
                world.TileInfo==null || tile>=world.TileInfo.Length || world.ResourceDeposits==null ||
                world.Territories==null)return -1;
            int index=world.Tiles[tile].ResourceDepositIndex;
            if (index<0 || index>=world.ResourceDeposits.Length)return -1;
            int territory=world.TileInfo[tile].TerritoryIndex;
            if (territory<0 || territory>=world.Territories.Length)return -1;
            var here=world.Territories[territory];
            if (here?.ResourceDeposits==null || here.TerritoryIndex!=territory)return -1;
            var deposit=world.ResourceDeposits[index];
            if (deposit.TileIndex!=tile)return -1;
            bool found=false;
            foreach(var row in here.ResourceDeposits)
            {
                if (row.TileIndex!=tile)continue;
                if (found || row.Resource!=deposit.Resource)return -1;
                found=true;
            }
            return found ? index : -1;
        }

        // A district-created resource is an improvement. Knowledge of the
        // resource type cannot reveal a later foreign build under the fog.
        [NativeSentinel("Native Tile.ResourceDepositIndex: -1 indicates no bound or visible deposit slot for the viewer.")]
        private static int SeatDeposit(Amplitude.Mercury.Interop.AI.WorldSnapshot world,
            Amplitude.Mercury.Interop.AI.Entities.MajorEmpire me,int tile,bool live)
        {
            if (me==null)return -1;
            int id=BoundDeposit(world,tile);
            if (id<0 || !HasResourceAppearedForEmpire(me,world.ResourceDeposits[id].Resource.ToString()))return -1;
            var info=world.TileInfo[tile];
            if (info.HasPOI() && world.PointOfInterestDefinitions!=null &&
                info.PointOfInterest<world.PointOfInterestDefinitions.Length &&
                (object)world.PointOfInterestDefinitions[info.PointOfInterest] is Amplitude.Mercury.Data.World.ResourceDepositDefinition)
                return IsTileUnrevealedResourceDeposit(me,world,tile,out _)?-1:id;
            bool own=world.TerritoryInfo!=null && info.TerritoryIndex<world.TerritoryInfo.Length &&
                world.TerritoryInfo[info.TerritoryIndex].EmpireIndex==me.EmpireIndex;
            return live || own ? id : -1;
        }

        // A private, read-only join. The caller must first prove this resource is revealed
        // and improvements are currently observable by the seat. A territory can be
        // visible without disclosing the private identity of its settlement.
        internal static bool? ReadVisibleExtractor(int tile, int? owner = null, ulong? settlement = null)
        {
            if (tile < 0) return null;
            try
            {
                if (WorldL1Pools.TryGetDistrictInfoMapAndPool(out var l1Map, out var l1Pool, out int l1Cap))
                {
                    if (tile >= l1Map.Length) return null;
                    int frameBefore = l1Pool.Frame;
                    int l1Mapped = l1Map[tile];
                    if (l1Mapped == -1) return l1Pool.Frame == frameBefore ? (bool?)false : null;
                    if (l1Mapped < 0 || l1Mapped >= l1Cap) return null;
                    var l1Row = l1Pool[l1Mapped];
                    if (l1Pool.Frame != frameBefore || l1Map[tile] != l1Mapped ||
                        l1Row.PoolAllocationIndex < 0 || l1Row.PoolAllocationIndex != l1Mapped ||
                        l1Row.SimulationEntityGUID == 0UL || l1Row.TileIndex != tile ||
                        owner >= 0 && l1Row.EmpireIndex != owner ||
                        settlement > 0 && l1Row.SettlementSimulationEntityGUID != settlement)
                        return null;
                    return l1Row.ExtractResource;
                }
                var frame = UISnapshots.GameSnapshot?.PresentationData;
                if (frame?.DistrictInfoIndexMap == null || tile >= frame.DistrictInfoIndexMap.Length ||
                    frame.DistrictInfo.Data == null || frame.DistrictInfo.Length < 0 ||
                    frame.DistrictInfo.Length > frame.DistrictInfo.Data.Length) return null;
                int mapped = frame.DistrictInfoIndexMap[tile];
                // GetDistrictIndexAt also returns -1 for an already freed pool row.
                // Such a stale reference cannot establish that a tile is empty.
                if (mapped == -1) return false;
                if (mapped < 0 || mapped >= frame.DistrictInfo.Length) return null;
                int slot = frame.GetDistrictIndexAt(tile);
                if (slot != mapped) return null;
                var row = frame.DistrictInfo[slot];
                if (row.PoolAllocationIndex < 0 || row.PoolAllocationIndex != slot ||
                    row.SimulationEntityGUID == 0UL || row.TileIndex != tile ||
                    owner >= 0 && row.EmpireIndex != owner ||
                    settlement > 0 && row.SettlementSimulationEntityGUID != settlement)
                    return null;
                return row.ExtractResource;
            }
            catch (System.Exception) { CaptureDiagnostics.Unavailable(); return null; }
        }

        // Called only after the viewer has revealed the resource AND can currently observe improvements.
        // UI snapshot slots can differ from AI order ids. Match both tile and resource on each read.
        private static void ReadObservedDepositState(ResourceDepositDto row, ResourceType resource, bool owned)
        {
            if (WorldL1Pools.TryGetResourceDepositInfoPool(out var l1Pool, out int l1Cap))
            {
                try
                {
                    int frameBefore = l1Pool.Frame;
                    bool MatchesL1(int slot) => slot >= 0 && slot < l1Cap && l1Pool[slot].PoolAllocationIndex == slot &&
                        l1Pool[slot].TileIndex == row.TileIndex && l1Pool[slot].Resource == resource;
                    int l1Index = row.DepositIndex;
                    if (!MatchesL1(l1Index))
                    {
                        l1Index = -1;
                        for (int i = 0; i < l1Cap; i++)
                        {
                            if (!MatchesL1(i)) continue;
                            if (l1Index >= 0) return;
                            l1Index = i;
                        }
                        if (l1Index < 0) return;
                    }
                    var l1Deposit = l1Pool[l1Index];
                    if (l1Pool.Frame != frameBefore || l1Deposit.PoolAllocationIndex != l1Index ||
                        l1Deposit.TileIndex != row.TileIndex || l1Deposit.Resource != resource) return;
                    ApplyObservedDepositState(row, l1Deposit, owned);
                }
                catch (System.Exception) { CaptureDiagnostics.Unavailable(); }
                return;
            }
            var world = UISnapshots.WorldSnapshot?.PresentationData;
            if (world == null) return;
            var deposits = world.ResourceDepositInfo;
            var entries = deposits.Data;
            if (entries == null) return;
            int count = System.Math.Min(entries.Length, deposits.Length);
            bool Matches(int slot) => slot >= 0 && slot < count && entries[slot].PoolAllocationIndex == slot &&
                entries[slot].TileIndex == row.TileIndex && entries[slot].Resource == resource;
            int index = row.DepositIndex;
            if (!Matches(index))
            {
                index = -1;
                for (int i = 0; i < count; i++)
                {
                    if (!Matches(i)) continue;
                    if (index >= 0) return;
                    index = i;
                }
                if (index < 0) return;
            }
            ApplyObservedDepositState(row, entries[index], owned);
        }

        private static void ApplyObservedDepositState(ResourceDepositDto row, ResourceDepositInfo deposit, bool owned)
        {
            // Disrupted is enum value 3, not Destroyed | BeingRansacked.
            if (deposit.State != ResourceDepositStates.None && deposit.State != ResourceDepositStates.Destroyed &&
                deposit.State != ResourceDepositStates.BeingRansacked && deposit.State != ResourceDepositStates.Disrupted)
                return;
            row.DepositState = deposit.State.ToString();
            row.IsRansacked = deposit.State == ResourceDepositStates.BeingRansacked;
            if (owned && deposit.NumberOfProvidedAccess >= 0)
                row.ProvidedAccessCount = deposit.NumberOfProvidedAccess;
        }
    }
}
