using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Collections.Concurrent;
using Amplitude.Mercury.Interop;
using HarmonyLib;
using HumankindArena.Contracts;

namespace HumankindLLMBridge
{
    // EvaluateBattleUnitActionAt normally reads Sandbox.LocalEmpireIndex. The server hosts
    // multiple independent player sessions. Supply the bound seat for an individual registered
    // cursor request only. Keep the original turn, unit, movement, combat and visibility checks.
    // Never change the global LocalEmpireIndex or infer a viewer from arbitrary request data.
    [HarmonyPatch("Amplitude.Mercury.Simulation.Battle, Amplitude.Mercury.Firstpass", "EvaluateBattleUnitActionAt")]
    internal static class BattleQueryViewer
    {
        private sealed class Binding
        {
            internal BattleCellRequest Cell;
            internal volatile bool Evaluated;
        }
        private static readonly ConcurrentDictionary<RequestBattleUnitActionAt, Binding> Active =
            new ConcurrentDictionary<RequestBattleUnitActionAt, Binding>();

        internal static bool Evaluate(RequestBattleUnitActionAt engine, BattleCellRequest cell, Func<bool> current)
        {
            var binding = new Binding { Cell = cell };
            if (!Active.TryAdd(engine, binding)) return false;
            try
            {
                if (!PreviewLockRetry.TryReadPlayerRequestWithRetry(engine, cell.Turn, cell.LoadId,
                    () => CityRead.Locked(current), out string status, out _,
                    MainThreadWork.DefaultTimeoutMs, waitForDispatchMutex: true))
                    return BattleObservation.Rejected("request." + status);
                return binding.Evaluated || BattleObservation.Rejected("request.unbound");
            }
            finally { Active.TryRemove(engine, out _); }
        }

        private static int ForRequest(int local, RequestBattleUnitActionAt request)
        {
            if (request == null || !Active.TryGetValue(request, out var binding)) return local;
            var cell = binding.Cell;
            if (cell.Viewer < 0 || cell.Unit != (ulong)request.EntityGUID ||
                cell.BattleGuid != (ulong)request.BattleGUID || !LlmTurnBarrierController.HasBattleInput(cell.Viewer) ||
                cell.GameId != SandboxAccess.GameId || !SnapshotSyncHook.MatchesLoad(cell.LoadId) ||
                Amplitude.Mercury.Interop.AI.Snapshots.Game?.Turn != cell.Turn ||
                request.TargetTileIndex != (cell.To < 0 ? cell.From : cell.To) ||
                request.PenultimateTileIndex != (cell.PenultimateTileIndex ?? -1))
                return local;
            binding.Evaluated = true;
            return cell.Viewer;
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            var code = instructions.ToList();
            var args = original.GetParameters();
            bool IsSeatRead(CodeInstruction i) => i.operand is MethodInfo getter &&
                getter.Name == "get_LocalEmpireIndex" && getter.DeclaringType?.FullName == "Amplitude.Mercury.Sandbox.Sandbox" &&
                getter.ReturnType == typeof(int) && (i.opcode == OpCodes.Callvirt || i.opcode == OpCodes.Call);
            if (original.IsStatic || args.Length != 1 || args[0].ParameterType != typeof(RequestBattleUnitActionAt) ||
                code.Count(IsSeatRead) != 1)
            {
                Plugin.Log?.LogWarning("No unique player binding for battle cursor. Tactical previews unavailable.");
                return code;
            }
            int slot = code.FindIndex(IsSeatRead) + 1;
            code.Insert(slot++, new CodeInstruction(OpCodes.Ldarg_1));
            code.Insert(slot, new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(BattleQueryViewer), nameof(ForRequest))));
            return code;
        }
    }
}
