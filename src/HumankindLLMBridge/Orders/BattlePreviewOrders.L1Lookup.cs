using Amplitude.Mercury;
using Amplitude.Mercury.Interop;

namespace HumankindLLMBridge
{
    internal static partial class BattlePreviewOrders
    {
        private static bool TryCopyL1PoolSnapshot<T>(PoolAllocator<T> pool, int capacity, out T[] copy, out int count)
            where T : struct, IPoolAllocatable, Amplitude.Serialization.ISerializable
        {
            copy = null;
            count = 0;
            if (pool == null || capacity < 0) return false;
            int frame0 = pool.Frame;
            if (frame0 < 0) return false;
            var arr = new T[capacity];
            for (int i = 0; i < capacity; i++)
                arr[i] = pool[i];
            if (pool.Frame != frame0) return false;
            copy = arr;
            count = capacity;
            return true;
        }

        private static bool TryPopulateL1Lookup(PresentationLookup lookup, out bool hasDistricts, out bool hasArmies)
        {
            hasDistricts = false;
            hasArmies = false;
            if (lookup == null) return false;
            if (MilitaryL1Pools.TryGetDistrictInfoMapAndPool(out _, out var l1DistPool, out int l1DistCap) &&
                TryCopyL1PoolSnapshot(l1DistPool, l1DistCap, out var distCopy, out int distCount))
            {
                lookup.Districts = distCopy;
                lookup.DistrictCount = distCount;
                hasDistricts = true;
            }
            if (MilitaryL1Pools.TryGetArmyInfoPool(out var l1ArmyPool, out int l1ArmyCap) &&
                TryCopyL1PoolSnapshot(l1ArmyPool, l1ArmyCap, out var armyCopy, out int armyCount))
            {
                lookup.ArmyInfos = armyCopy;
                lookup.ArmyInfoCount = armyCount;
                hasArmies = true;
            }
            return hasDistricts && hasArmies;
        }
    }
}
