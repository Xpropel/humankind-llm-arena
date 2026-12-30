using System;
using System.Collections.Generic;
using Amplitude.Mercury;
using Amplitude.Mercury.Interop;
using Math = System.Math;
using UISnapshots = Amplitude.Mercury.Interop.Snapshots;

namespace HumankindLLMBridge
{
    internal static partial class CompleteHumanStateExtractor
    {
        // Single-pass per-capture index of World.ArmyInfo (L1 primary with frame tear check,
        // guarded UI fallback) keyed by SimulationEntityGUID for O(1) lookups in ReadFormationUiFacts.
        private sealed class ArmyInfoCaptureIndex
        {
            internal readonly bool HasL1;
            internal readonly PoolAllocator<ArmyInfo> L1Pool;
            internal readonly Amplitude.Mercury.Interop.GameSnapshot.Data UiData;
            private readonly Dictionary<ulong, int> slotByGuid;

            internal ArmyInfoCaptureIndex(bool hasL1, PoolAllocator<ArmyInfo> l1Pool,
                Amplitude.Mercury.Interop.GameSnapshot.Data uiData, Dictionary<ulong, int> slotByGuid)
            {
                HasL1 = hasL1;
                L1Pool = l1Pool;
                UiData = uiData;
                this.slotByGuid = slotByGuid;
            }

            internal bool TryGetSlot(ulong armyGuid, out int slot)
            {
                slot = -1;
                return armyGuid != 0UL && slotByGuid != null &&
                    slotByGuid.TryGetValue(armyGuid, out slot) && slot >= 0;
            }
        }

        [ThreadStatic]
        private static ArmyInfoCaptureIndex activeArmyInfoIndex;

        private struct ArmyInfoCaptureScope : IDisposable
        {
            private readonly ArmyInfoCaptureIndex previous;
            internal ArmyInfoCaptureScope(ArmyInfoCaptureIndex previous) { this.previous = previous; }
            public void Dispose() { activeArmyInfoIndex = previous; }
        }

        private static ArmyInfoCaptureScope BeginArmyInfoCaptureScope()
        {
            var previous = activeArmyInfoIndex;
            activeArmyInfoIndex = BuildArmyInfoCaptureIndex();
            return new ArmyInfoCaptureScope(previous);
        }

        private static ArmyInfoCaptureIndex BuildArmyInfoCaptureIndex()
        {
            bool hasL1 = MilitaryL1Pools.TryGetArmyInfoPool(out var l1Pool, out int l1Cap);
            var uiData = hasL1 ? null : UISnapshots.GameSnapshot?.PresentationData;
            int count = hasL1 ? l1Cap : (uiData != null && uiData.ArmyInfo.Data != null ? Math.Min(uiData.ArmyInfo.Length, uiData.ArmyInfo.Data.Length) : 0);
            if (count <= 0)
                return new ArmyInfoCaptureIndex(hasL1, l1Pool, uiData, null);

            if (hasL1)
            {
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    int frame0 = l1Pool.Frame;
                    var map = new Dictionary<ulong, int>(count);
                    for (int i = 0; i < count; i++)
                    {
                        var ai = l1Pool[i];
                        if (ai.PoolAllocationIndex != i || ai.SimulationEntityGUID == 0UL) continue;
                        if (map.ContainsKey(ai.SimulationEntityGUID)) map[ai.SimulationEntityGUID] = -1;
                        else map[ai.SimulationEntityGUID] = i;
                    }
                    if (l1Pool.Frame == frame0)
                        return new ArmyInfoCaptureIndex(true, l1Pool, null, map);
                }
                return null;
            }

            var uiMap = new Dictionary<ulong, int>(count);
            for (int i = 0; i < count; i++)
            {
                var ai = uiData.ArmyInfo[i];
                if (ai.PoolAllocationIndex != i || ai.SimulationEntityGUID == 0UL) continue;
                if (uiMap.ContainsKey(ai.SimulationEntityGUID)) uiMap[ai.SimulationEntityGUID] = -1;
                else uiMap[ai.SimulationEntityGUID] = i;
            }
            return new ArmyInfoCaptureIndex(false, null, uiData, uiMap);
        }
    }
}
