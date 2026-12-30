using System;
using System.Reflection;
using Amplitude.Mercury.Interop;
using HarmonyLib;
using UISnapshots = Amplitude.Mercury.Interop.Snapshots;

namespace HumankindLLMBridge
{
    internal sealed partial class NotificationPayload
    {
        private static readonly Type BombSandboxType =
            AccessTools.TypeByName("Amplitude.Mercury.Sandbox.Sandbox");
        private static readonly Type BombAftermathMgrType =
            AccessTools.TypeByName("Amplitude.Mercury.Simulation.BombardmentAftermathManager");
        private static readonly FieldInfo FiBombAftermathMgr =
            BombSandboxType != null ? AccessTools.Field(BombSandboxType, "BombardmentAftermathManager") : null;
        private static readonly FieldInfo FiBombAftermathInfo =
            BombAftermathMgrType != null ? AccessTools.Field(BombAftermathMgrType, "BombardmentAftermathInfo") : null;
        private static readonly FieldInfo FiBombAftermathStack =
            BombAftermathMgrType != null ? AccessTools.Field(BombAftermathMgrType, "BombardmentAftermathStack") : null;

        // Matches native BombardmentAftermathSnapshot.Data.IsFromTheSameStriker with viewer IsEmpireConcerned
        // and frame tear-check so BombardmentSuffered only emits StrikerEmpireIndex when unambiguous & non-stealthy.
        private static bool TryVerifyBombardmentSameStrikerL1(int stackIndex, int expectedStriker, int seat)
        {
            if (stackIndex < 0 || expectedStriker < 0 || seat < 0 || seat >= sizeof(ushort) * 8)
                return false;
            try
            {
                object mgr = FiBombAftermathMgr != null ? FiBombAftermathMgr.GetValue(null) : null;
                if (mgr != null && FiBombAftermathInfo != null && FiBombAftermathStack != null)
                {
                    var infoPool = FiBombAftermathInfo.GetValue(mgr) as Amplitude.Mercury.PoolAllocator<BombardmentAftermathInfo>;
                    var stackPool = FiBombAftermathStack.GetValue(mgr) as Amplitude.Mercury.PoolAllocator<BombardmentAftermathStack>;
                    if (infoPool != null && stackPool != null)
                    {
                        int sFrame = stackPool.Frame;
                        int iFrame = infoPool.Frame;
                        if (sFrame >= 0 && iFrame >= 0 && stackIndex < stackPool.Capacity)
                        {
                            var stack = stackPool[stackIndex];
                            if (stack.PoolAllocationIndex != stackIndex || stack.AftermathAllocationIndexes == null ||
                                stack.AftermathAllocationIndexCount <= 0 || stack.AftermathAllocationIndexCount > stack.AftermathAllocationIndexes.Length)
                                return false;
                            int matched = 0;
                            for (int k = 0; k < stack.AftermathAllocationIndexCount; k++)
                            {
                                int infoIdx = stack.AftermathAllocationIndexes[k];
                                if (infoIdx < 0 || infoIdx >= infoPool.Capacity) return false;
                                var info = infoPool[infoIdx];
                                if (info.PoolAllocationIndex != infoIdx || !info.IsEmpireConcerned(seat) || info.IsStealthy)
                                    return false;
                                if (info.StrikerEmpireIndex != expectedStriker)
                                    return false;
                                matched++;
                            }
                            return matched > 0 && stackPool.Frame == sFrame && infoPool.Frame == iFrame;
                        }
                    }
                }
                var data = UISnapshots.BombardmentAftermathSnapshot?.PresentationData;
                if (data?.BombardmentAftermathStack.Data == null || data.BombardmentAftermathInfo.Data == null)
                    return false;
                var stacks = data.BombardmentAftermathStack;
                var infos = data.BombardmentAftermathInfo;
                if (stackIndex >= stacks.Length || stackIndex >= stacks.Data.Length)
                    return false;
                var uiStack = stacks.Data[stackIndex];
                if (uiStack.PoolAllocationIndex != stackIndex || uiStack.AftermathAllocationIndexes == null ||
                    uiStack.AftermathAllocationIndexCount <= 0 || uiStack.AftermathAllocationIndexCount > uiStack.AftermathAllocationIndexes.Length)
                    return false;
                int uiMatched = 0;
                for (int k = 0; k < uiStack.AftermathAllocationIndexCount; k++)
                {
                    int infoIdx = uiStack.AftermathAllocationIndexes[k];
                    if (infoIdx < 0 || infoIdx >= infos.Length || infoIdx >= infos.Data.Length) return false;
                    var info = infos.Data[infoIdx];
                    if (info.PoolAllocationIndex != infoIdx || !info.IsEmpireConcerned(seat) || info.IsStealthy || info.StrikerEmpireIndex != expectedStriker)
                        return false;
                    uiMatched++;
                }
                return uiMatched > 0;
            }
            catch (Exception)
            {
                CaptureDiagnostics.Unavailable();
                return false;
            }
        }

        // Matches BombardmentAftermathManager.AcknowledgeAftermathInfo & BombardmentAftermathInfo.IsEmpireConcerned IL:
        // AcknowledgeEmpireBits sets bit (ushort)(1 << (viewerIndex & 31)) when ack_bombardment resolves.
        // Suppresses lingering BombardmentSuffered notices only when at least one row in the stack carries the
        // viewer's ack bit and zero unacknowledged concerned rows remain for that viewer. Fail-open when unavailable.
        internal static bool IsBombardmentStackAcknowledgedByViewer(int stackIndex, int viewerIndex)
        {
            if (stackIndex < 0 || viewerIndex < 0 || viewerIndex >= sizeof(ushort) * 8)
                return false;
            ushort viewerBit = (ushort)(1 << (viewerIndex & 31));
            try
            {
                object mgr = FiBombAftermathMgr != null ? FiBombAftermathMgr.GetValue(null) : null;
                if (mgr != null && FiBombAftermathInfo != null && FiBombAftermathStack != null)
                {
                    var infoPool = FiBombAftermathInfo.GetValue(mgr) as Amplitude.Mercury.PoolAllocator<BombardmentAftermathInfo>;
                    var stackPool = FiBombAftermathStack.GetValue(mgr) as Amplitude.Mercury.PoolAllocator<BombardmentAftermathStack>;
                    if (infoPool != null && stackPool != null)
                    {
                        int sFrame = stackPool.Frame;
                        int iFrame = infoPool.Frame;
                        if (sFrame >= 0 && iFrame >= 0 && stackIndex < stackPool.Capacity)
                        {
                            var stack = stackPool[stackIndex];
                            if (stack.PoolAllocationIndex != stackIndex || stack.AftermathAllocationIndexes == null ||
                                stack.AftermathAllocationIndexCount <= 0 ||
                                stack.AftermathAllocationIndexCount > stack.AftermathAllocationIndexes.Length)
                                return false;
                            bool sawAcked = false;
                            for (int k = 0; k < stack.AftermathAllocationIndexCount; k++)
                            {
                                int infoIdx = stack.AftermathAllocationIndexes[k];
                                if (infoIdx < 0 || infoIdx >= infoPool.Capacity) return false;
                                var info = infoPool[infoIdx];
                                if (info.PoolAllocationIndex != infoIdx) continue;
                                if (info.IsEmpireConcerned(viewerIndex))
                                    return false;
                                if ((info.AcknowledgeEmpireBits & viewerBit) != 0)
                                    sawAcked = true;
                            }
                            return sawAcked && stackPool.Frame == sFrame && infoPool.Frame == iFrame;
                        }
                    }
                }
                var data = UISnapshots.BombardmentAftermathSnapshot?.PresentationData;
                if (data?.BombardmentAftermathStack.Data == null || data.BombardmentAftermathInfo.Data == null)
                    return false;
                var stacks = data.BombardmentAftermathStack;
                var infos = data.BombardmentAftermathInfo;
                if (stackIndex >= stacks.Length || stackIndex >= stacks.Data.Length)
                    return false;
                var uiStack = stacks.Data[stackIndex];
                if (uiStack.PoolAllocationIndex != stackIndex || uiStack.AftermathAllocationIndexes == null ||
                    uiStack.AftermathAllocationIndexCount <= 0 ||
                    uiStack.AftermathAllocationIndexCount > uiStack.AftermathAllocationIndexes.Length)
                    return false;
                bool uiSawAcked = false;
                for (int k = 0; k < uiStack.AftermathAllocationIndexCount; k++)
                {
                    int infoIdx = uiStack.AftermathAllocationIndexes[k];
                    if (infoIdx < 0 || infoIdx >= infos.Length || infoIdx >= infos.Data.Length) return false;
                    var info = infos.Data[infoIdx];
                    if (info.PoolAllocationIndex != infoIdx) continue;
                    if (info.IsEmpireConcerned(viewerIndex))
                        return false;
                    if ((info.AcknowledgeEmpireBits & viewerBit) != 0)
                        uiSawAcked = true;
                }
                return uiSawAcked;
            }
            catch (Exception)
            {
                CaptureDiagnostics.Unavailable();
                return false;
            }
        }
    }
}
