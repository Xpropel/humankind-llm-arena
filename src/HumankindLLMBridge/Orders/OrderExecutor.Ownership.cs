using System;
using System.Collections.Generic;
using System.Threading;
using Amplitude;
using Amplitude.Mercury;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Data.World;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Interop.AI;
using Amplitude.Mercury.Sandbox;
using Amplitude.Mercury.Simulation;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using Math = System.Math;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;
using UISnapshots = Amplitude.Mercury.Interop.Snapshots;

namespace HumankindLLMBridge
{
    internal static partial class OrderExecutor
    {
        // Batch 1 (P0-A): central own-only entity GUID ownership guard (fairness).
        // Foreign targets (attack/leverage/diplomacy/battle GUIDs, territory indices, event GUIDs) are not checked.
        private static readonly HashSet<string> ArmyOwnActions = CsvSet("change_army_awake_state,army_cursor_order,move_army,toggle_auto_explore,cancel_army_movement,cancel_army_action,ransack_tile,split_army,transfer_units,upgrade_units,heal_units,disband_army,disband_units,cut_forest,goto_and_cut_forest,use_settler_ability,goto_and_use_settler_ability,use_airport,artillery_strike,attack_target,create_battle,goto_and_create_battle,reinforce_battle,join_battle,goto_and_join_battle,watch_city,manipulate_city,disrupt_district,exploit_district,steal_trade,track_army,disorganize_army,create_army_decoy,found_outpost,goto_and_settle,expansionist_annex,use_affinity_ability");
        private static readonly HashSet<string> SettlementOwnActions = CsvSet("evolve_outpost_to_city,attach_territory_to_city,detach_territory_from_city,enqueue_construction,start_empire_wide_construction,participate_shared_project,leave_shared_project,merge_city,buy_neighbour_territory,liberate_settlement,change_capital,cancel_camp,settlement_procession,settlement_inquisition,settlement_banish,settlement_sacrifice,set_assignment_policy,remove_construction,reorder_construction,clear_constructions,buyout_construction,buyout_available_construction,adjust_workplace_population,change_unit_spawn_position,agrarian_steal_pop,builder_industry_mode,scientist_science_mode,militarist_raise_militia,use_affinity_ability,give_camp_to_minor");
        private static readonly HashSet<string> SquadronOwnActions = CsvSet("fly_squadron,merge_squadron,split_squadron,air_strike,toggle_squadron_patrol,disband_air_units,missile_strike,nuclear_strike");
        private static readonly HashSet<string> UnitOwnActions = CsvSet("army_cursor_order,split_army,transfer_units,upgrade_units,heal_units,disband_units,use_settler_ability,goto_and_use_settler_ability,artillery_strike,track_army,disorganize_army,create_army_decoy");
        private static readonly string[] ArmyOwnKeys = { "armyGuid", "entityGuid", "attackerArmyGuid", "sourceArmyGuid", "targetArmyGuid" };
        private static readonly string[] SettlementOwnKeys = { "settlementGuid", "citySettlementGuid", "campSettlementGuid", "campGuid", "outpostGuid", "cityGuid", "cityToMergeGuid", "targetCityGuid" };
        private static readonly string[] SquadronOwnKeys = { "squadronGuid", "targetSquadronGuid" }, UnitOwnKeys = { "unitGuids", "unitGuid" };
        private static HashSet<string> CsvSet(string csv) => new HashSet<string>(csv.Split(','), StringComparer.OrdinalIgnoreCase);
        private static GameActionResultDto ValidateOwnOnlyEntities(int empireIndex, string actionId, string actionType, string key, Dictionary<string, string> p)
        {
            bool army = ArmyOwnActions.Contains(key), sett = SettlementOwnActions.Contains(key) || key == "remove_settlement_improvement";
            bool squadron = SquadronOwnActions.Contains(key), unit = UnitOwnActions.Contains(key);
            if (!army && !sett && !squadron && !unit) return null;
            // Ownership may be changing while another player or a battle resolves.
            // An unavailable snapshot never authorizes dispatch.
            List<KeyValuePair<string, ulong>> pendingL1 = null;
            bool careAction = key == "heal_units" || key == "upgrade_units";
            bool squadronCareMatched = false;
            bool squadronCareDeferred = false;
            ulong deferredSquadronGuid = 0UL;
            ulong[] deferredSquadronUnits = null;
            object mutex = SandboxAccess.GetAiApiMutex();
            bool taken = false;
            try
            {
                if (mutex == null) return RosterUnavailable(actionId, actionType);
                bool city = key=="enqueue_construction" || key=="buyout_available_construction" ||
                    (key=="adjust_workplace_population" && activeCommand?.SingleOrderClock!=null &&
                        CityOwnershipWait.Candidate(actionType,p));
                var scope = city ? SnapshotSyncHook.ObservedScope : null;
                if (city && ProtectedCityThread()) Monitor.TryEnter(mutex,0,ref taken);
                else Monitor.TryEnter(mutex, 1200, ref taken);
                // City reads can start with a zero-time probe or extend the wait.
                if (!taken && !city)
                {
                    var refusal = RosterUnavailable(actionId, actionType);
                    refusal.Message = "No order sent. The time limit expired before your roster could be read. Refresh your player view before deciding.";
                    return refusal;
                }
                Func<bool> finish=null;
                if (!taken && city && !TryExtendCityRead(mutex,scope,empireIndex,actionId,actionType,p,
                    ref taken,out finish)) return RosterUnavailable(actionId,actionType);
                // B-H4/V67-H3: resolve via synchronized snapshots under apiMutex; defer snapshot-miss L1 reads to MainThreadWork AFTER unlock.
                if (!taken || !ReferenceEquals(mutex,SandboxAccess.GetAiApiMutex()) || FindMajorEmpire(empireIndex)==null)
                    return RosterUnavailable(actionId, actionType);
                if ((careAction || key == "disband_units" || key == "split_army" || key == "army_cursor_order" || key == "transfer_units") && p.TryGetValue("unitGuids",out var ids))
                {
                    ulong armyId=RequireUlong(p,key=="transfer_units" ? "sourceArmyGuid" : (key == "split_army" || key == "army_cursor_order") ? "armyGuid" : "entityGuid");
                    var own=FindOwnArmy(empireIndex,armyId);
                    var selected=StrictInput.Identifiers(ids,"unitGuids");
                    if (own?.Units!=null)
                    {
                        foreach (var id in selected)
                        {
                            int matches=0;
                            foreach (var member in own.Units)
                                if ((ulong)member.SimulationEntityGUID==id)matches++;
                            if (matches!=1)return FailOwned(actionId,actionType,"The selected army roster changed.");
                        }
                    }
                    else if (careAction)
                    {
                        if (TryMatchOwnSquadronSelectionFromSnapshots(empireIndex, armyId, selected, out bool foundSquadron))
                        {
                            squadronCareMatched = true;
                        }
                        else if (foundSquadron)
                        {
                            return FailOwned(actionId,actionType,"The selected squadron roster changed.");
                        }
                        else
                        {
                            squadronCareDeferred = true;
                            deferredSquadronGuid = armyId;
                            deferredSquadronUnits = selected;
                        }
                    }
                    else
                    {
                        return FailOwned(actionId,actionType,"Choose distinct members of the selected army.");
                    }
                }
                if (army) { var f = ValidateOwnedGuids(empireIndex, actionId, actionType, key, p, ArmyOwnKeys, 0, ref pendingL1); if (f != null) return f; }
                if (sett)
                {
                    var f = ValidateOwnedGuids(empireIndex, actionId, actionType, key, p, SettlementOwnKeys, 1, ref pendingL1);
                    if (finish!=null && !finish()) return RosterUnavailable(actionId,actionType);
                    if (f != null) return f;
                }
                if (squadron) { var f = ValidateOwnedGuids(empireIndex, actionId, actionType, key, p, SquadronOwnKeys, 2, ref pendingL1); if (f != null) return f; }
                if (unit && !(careAction && (squadronCareMatched || squadronCareDeferred)))
                {
                    var f = ValidateOwnedGuids(empireIndex, actionId, actionType, key, p, UnitOwnKeys, 3, ref pendingL1);
                    if (f != null) return f;
                }
            }
            finally { if (taken) Monitor.Exit(mutex); }
            return VerifyPendingOwnGuidsOnMainThread(empireIndex, actionId, actionType, pendingL1,
                squadronCareDeferred, deferredSquadronGuid, deferredSquadronUnits);
        }
        private static GameActionResultDto ValidateOwnedGuids(int empireIndex, string actionId, string actionType, string actionKey, Dictionary<string, string> p, string[] keys, int kind, ref List<KeyValuePair<string, ulong>> pendingL1)
        {
            for (int i = 0; i < keys.Length; i++)
            {
                // attack_target's targetArmyGuid is an alias of the FOREIGN defender target (not an own unit).
                if (kind == 0 && (actionKey == "attack_target" || actionKey == "create_battle" || actionKey == "goto_and_create_battle") && keys[i].Equals("targetArmyGuid", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!p.TryGetValue(keys[i], out string raw)) continue;
                ulong[] ids = keys[i].EndsWith("Guids", StringComparison.Ordinal)
                    ? StrictInput.Identifiers(raw,keys[i]) : new[] { StrictInput.Guid(raw,keys[i]) };
                foreach (ulong guid in ids)
                {
                    if (IsOwnedByEmpire(empireIndex, guid, kind, keys[i], ref pendingL1)) continue;
                    return FailOwned(actionId, actionType, $"{keys[i]}={guid} does not belong to your empire {empireIndex} (foreign / destroyed / invalid GUID); own-only order rejected before dispatch.");
                }
            }
            return null;
        }
        private static bool IsOwnedByEmpire(int empireIndex, ulong guid, int kind, string keyName, ref List<KeyValuePair<string, ulong>> pendingL1)
        {
            switch (kind)
            {
                case 0: return FindOwnArmy(empireIndex, guid) != null || CheckOrDeferSimEntityOwner(empireIndex, guid, keyName, ref pendingL1);
                case 1: return IsOwnSettlementGuid(empireIndex, guid);
                case 2: return CheckOrDeferSimEntityOwner(empireIndex, guid, keyName, ref pendingL1);
                default: return IsOwnUnitGuid(empireIndex, guid);
            }
        }

        private static bool IsOwnSettlementGuid(int empireIndex, ulong guid) =>
            CityRead.Locked(() =>
            {
                var settlements = FindMajorEmpire(empireIndex)?.Settlements;
                if (settlements == null) return false;
                for (int i = 0; i < settlements.Length; i++)
                    if (settlements[i] != null && (ulong)settlements[i].SimulationEntityGUID == guid) return true;
                return false;
            });

        private static bool OwnSettlementOnTurn(int empireIndex, int expectedTurn, ulong guid) =>
            CityRead.Locked(() =>
                AISnapshots.Game?.Turn == expectedTurn &&
                IsOwnSettlementGuid(empireIndex, guid));

        private static bool OwnSettlementsOnTurn(int empireIndex, int expectedTurn, ulong firstGuid, ulong secondGuid) =>
            CityRead.Locked(() =>
                AISnapshots.Game?.Turn == expectedTurn &&
                IsOwnSettlementGuid(empireIndex, firstGuid) &&
                IsOwnSettlementGuid(empireIndex, secondGuid));

        private static bool IsOwnUnitGuid(int empireIndex, ulong guid) =>
            CityRead.Locked(() =>
            {
                var armies = FindMajorEmpire(empireIndex)?.Armies;
                if (armies == null) return false;
                for (int i = 0; i < armies.Length; i++)
                {
                    var units = armies[i]?.Units;
                    if (units == null) continue;
                    for (int u = 0; u < units.Length; u++)
                        if ((ulong)units[u].SimulationEntityGUID == guid) return true;
                }
                return false;
            });

        private static bool TryMatchOwnSquadronSelectionFromSnapshots(
            int empireIndex, ulong squadronGuid, ulong[] selectedUnits, out bool foundSquadron)
        {
            foundSquadron = false;
            if (squadronGuid == 0UL || selectedUnits == null || selectedUnits.Length == 0) return false;
            try
            {
                if (MilitaryL1Pools.TryGetSquadronInfoPool(out var l1SqPool, out int l1SqCap) &&
                    MilitaryL1Pools.TryGetSquadronUnitInfoPool(out var l1SuPool, out int l1SuCap))
                {
                    int sqFrame0 = l1SqPool.Frame;
                    int suFrame0 = l1SuPool.Frame;
                    if (sqFrame0 >= 0 && suFrame0 >= 0)
                    {
                        for (int i = 0; i < l1SqCap; i++)
                        {
                            var sq = l1SqPool[i];
                            if (sq.PoolAllocationIndex != i || sq.SimulationEntityGUID != squadronGuid || sq.NumberOfUnits <= 0)
                                continue;
                            if (sq.EmpireIndex != empireIndex) return false;
                            if (l1SqPool.Frame != sqFrame0 || l1SuPool.Frame != suFrame0) return false;
                            foundSquadron = true;
                            if (sq.AirUnitIndexes == null) return false;
                            var members = new HashSet<ulong>();
                            for (int u = 0; u < sq.AirUnitIndexes.Length && members.Count < sq.NumberOfUnits; u++)
                            {
                                int uIdx = sq.AirUnitIndexes[u];
                                if (uIdx < 0 || uIdx >= l1SuCap) continue;
                                var su = l1SuPool[uIdx];
                                if (su.PoolAllocationIndex != uIdx || su.DuplicateInfo || su.UnitGUID == 0UL ||
                                    su.UnitInfo.EmpireIndex != empireIndex || (ulong)su.UnitInfo.SimulationEntityGUID != su.UnitGUID)
                                    continue;
                                members.Add(su.UnitGUID);
                            }
                            if (l1SqPool.Frame != sqFrame0 || l1SuPool.Frame != suFrame0)
                            {
                                foundSquadron = false;
                                return false;
                            }
                            if (members.Count != sq.NumberOfUnits) return false;
                            for (int s = 0; s < selectedUnits.Length; s++)
                                if (!members.Contains(selectedUnits[s])) return false;
                            return true;
                        }
                        return false;
                    }
                }

                var uiData = UISnapshots.GameSnapshot?.PresentationData;
                if (uiData == null || uiData.SquadronInfo.Data == null || uiData.SquadronUnitInfo.Data == null)
                    return false;
                var sqs = uiData.SquadronInfo;
                var sqUnits = uiData.SquadronUnitInfo;
                int sqCount = Math.Min(sqs.Length, sqs.Data.Length);
                int sqUnitCount = Math.Min(sqUnits.Length, sqUnits.Data.Length);
                for (int i = 0; i < sqCount; i++)
                {
                    var sq = sqs[i];
                    if (sq.PoolAllocationIndex != i || sq.SimulationEntityGUID != squadronGuid || sq.NumberOfUnits <= 0)
                        continue;
                    if (sq.EmpireIndex != empireIndex) return false;
                    foundSquadron = true;
                    if (sq.AirUnitIndexes == null) return false;
                    var members = new HashSet<ulong>();
                    for (int u = 0; u < sq.AirUnitIndexes.Length && members.Count < sq.NumberOfUnits; u++)
                    {
                        int uIdx = sq.AirUnitIndexes[u];
                        if (uIdx < 0 || uIdx >= sqUnitCount) continue;
                        var su = sqUnits[uIdx];
                        if (su.PoolAllocationIndex != uIdx || su.DuplicateInfo || su.UnitGUID == 0UL ||
                            su.UnitInfo.EmpireIndex != empireIndex || (ulong)su.UnitInfo.SimulationEntityGUID != su.UnitGUID)
                            continue;
                        members.Add(su.UnitGUID);
                    }
                    if (members.Count != sq.NumberOfUnits) return false;
                    for (int s = 0; s < selectedUnits.Length; s++)
                        if (!members.Contains(selectedUnits[s])) return false;
                    return true;
                }
            }
            catch { CaptureDiagnostics.Unavailable(); }
            return false;
        }

        /// <summary>V67-H3: resolves Army/Squadron owner from synchronized snapshots first (zero L1 lock contention),
        /// falling back to L1 SimulationEntityRepository via MainThreadWork.TryRun only when missing from snapshots.</summary>
        internal static bool TryResolveSimEntityOwner(ulong guid, out int owner)
        {
            if (TryResolveSimEntityOwnerFromSnapshots(guid, out owner)) return true;
            return TryResolveSimEntityOwnerViaMainThread(guid, out owner);
        }

        private static bool CheckOrDeferSimEntityOwner(int empireIndex, ulong guid, string keyName, ref List<KeyValuePair<string, ulong>> pendingL1)
        {
            if (TryResolveSimEntityOwnerFromSnapshots(guid, out int snapOwner)) return snapOwner == empireIndex;
            if (pendingL1 == null) pendingL1 = new List<KeyValuePair<string, ulong>>(2);
            pendingL1.Add(new KeyValuePair<string, ulong>(keyName, guid));
            return true;
        }

        private static GameActionResultDto FailOwned(string actionId, string actionType, string message) =>
            new GameActionResultDto { ActionId = actionId, ActionType = actionType, Succeeded = false, OrderType = "OwnershipGuard", OrderResponse = "NotOwned", OutcomeKind = OrderOutcomeKind.Failed, Message = message };

        // Only the read was attempted. There is no game ticket to reconcile.
        private static GameActionResultDto RosterUnavailable(string actionId, string actionType) =>
            new GameActionResultDto
            {
                ActionId = actionId, ActionType = actionType, Succeeded = false,
                OrderType = "OwnershipGuard", OrderResponse = "RosterUnavailable",
                OutcomeKind = OrderOutcomeKind.Failed, IsTimeout = false,
                Message = "No order sent. Your roster could not be verified. Refresh your player view before deciding."
            };

        // A process-wide last exception may belong to another empire. A player may
        // only receive the result of this ticket and scoped diagnostics for this order.
        private static string BuildOrderFailureMessage(string orderTypeName, PostOrderResponse result) =>
            $"Order {orderTypeName} returned {result}. Check current player restrictions and refresh the target.";

        // The path request is a read. None of these callers have constructed
        // or posted the requested order. No ticket or validation flag exists.
        private static GameActionResultDto PathUnavailable(string id,string action,string message) =>
            new GameActionResultDto {ActionId=id,ActionType=action,Succeeded=false,OrderResponse="PlayerPathUnavailable",
                OutcomeKind=OrderOutcomeKind.Failed,Message=message};

        // X-1 invariant: leave OrderType null/empty when no native order was constructed;
        // PathFailureDetail, SettlementSiteValidator, and OverlayHud depend on empty OrderType.
        private static GameActionResultDto Fail(string actionId, string actionType, string message) => new GameActionResultDto
        {
            ActionId = actionId, ActionType = actionType, Succeeded = false, OrderResponse = "BridgeRejected", Message = message
        };
    }
}
