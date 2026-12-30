using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Amplitude.Mercury;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Simulation;
using HarmonyLib;
using HumankindArena.Contracts;

namespace HumankindLLMBridge
{
    internal static partial class SandboxOrderDiagnostics
    {
        // Only these dispatch callbacks have been audited for a second, read-only
        // invocation. Never re-enter arbitrary order preparation on a failed ticket.
        internal static void ReadReviewed(List<OrderValidationReading> rows,int seat,Order order,Func<bool> stillCurrent)
        {
            if (stillCurrent==null || seat<0)return;
            switch (order)
            {
                case OrderCreateBattle x:
                    ReadCreateBattleFailures(rows, seat, x, stillCurrent);
                    break;
                case OrderUseAirport x:
                    if (stillCurrent() && OwnArmy(seat,x.ArmyGUID,out var own,out _,out _))
                    {
                        FormationCheck(rows,"FillUseAirportArmyFailures",new object[]{own,ArmyActionFailureFlags.None},
                            1,null,ArmyType,FlagRef);
                        ReadDestinationAirportFailures(rows,seat,x,own,stillCurrent);
                    }
                    break;
                case OrderArtilleryStrike x:
                    if (stillCurrent() && OwnArmy(seat,x.ArmyGUID,out var parent,out _,out var ownUnits) &&
                        ownUnits.TryGetValue(x.UnitGUID,out var unit))
                    {
                        FormationCheck(rows,"FillBombardFailures_ArmyPart",
                            new object[]{parent,ArmyActionFailureFlags.None,new SimulationEntityGUID[ownUnits.Count],0},
                            1,null,ArmyType,FlagRef,typeof(SimulationEntityGUID[]).MakeByRefType(),typeof(int).MakeByRefType());
                        FormationCheck(rows,"FillBombardFailuresPerUnit",new object[]{unit,ArmyActionFailureFlags.None},
                            1,(ulong)x.UnitGUID,UnitType,FlagRef);
                    }
                    break;
                case OrderWatchCity x when !x.StopAction: Agent(x.ArmyGUID, InfiltrationType.WatchCity);break;
                case OrderManipulateCity x when !x.StopAction: Agent(x.ArmyGUID, InfiltrationType.ManipulateCity);break;
                case OrderExploitDistrict x when !x.StopAction: Agent(x.ArmyGUID, InfiltrationType.ExploitDistrict);break;
                case OrderDisruptDistrict x when !x.StopAction: Agent(x.ArmyGUID, InfiltrationType.DisruptDistrict);break;
                case OrderTrackArmy x: Agent(x.ArmyGUID, InfiltrationType.TrackArmy);break;
                case OrderDisorganizeArmy x: Agent(x.ArmyGUID, InfiltrationType.DisorganizeArmy);break;
                case OrderCreateArmyDecoy x: Agent(x.ArmyGUID, InfiltrationType.ArmyDecoy);break;
                case OrderStealTrade x when !x.StopAction:
                    if (stillCurrent() && OwnArmy(seat,x.ArmyGUID,out var trader,out _,out _))
                    {
                        // Only the one-argument overload is independent of other players' roads.
                        var method=Lookup(TheftHelper,"GetStealingTradeFailureFlags",ArmyType);
                        if (method?.Invoke(null,new[]{trader}) is ArmyActionFailureFlags flags)
                            Record(rows,"StealingTradeAncillary.GetStealingTradeFailureFlags",OrderExecutor.PlayerFlags(flags));
                    }
                    break;
                case OrderCreateAirStrike x:
                    if (stillCurrent())ReadSquadron(rows,seat,order,x.AttackerGUID,x.UnitGUIDs);break;
                case OrderMissileStrike x:
                    if (stillCurrent())ReadSquadron(rows,seat,order,x.SquadronGUID,new[]{new SimulationEntityGUID(x.UnitGUID)});break;
                case OrderNuclearStrike x:
                    if (stillCurrent())ReadSquadron(rows,seat,order,x.SquadronGUID,new[]{new SimulationEntityGUID(x.UnitGUID)});break;
                case OrderToggleUnitsPatrol x:
                    if (stillCurrent())ReadSquadron(rows,seat,order,x.SquadronGUID,x.UnitGUIDs);break;
                case OrderFlyTo x:
                    if (!stillCurrent())return;
                    ReadSquadron(rows,seat,order,x.SquadronGUID,x is OrderFlyToAndMerge merge ? merge.UnitGUIDsToMerge :
                        x is OrderSplitAndFlyTo split ? split.UnitGUIDsToSplit : null);
                    break;
                case OrderMakeConsulatAgreementAction _:
                case OrderUseLeverageAction _:
                case OrderDemilitarizeTerritory _:
                case OrderDiplomaticAction _:
                case OrderChangeSurrenderTerritoryState _:
                case OrderChangeSurrenderMoneyState _:
                case OrderChangeSurrenderSubmissionState _:
                case OrderChangeSurrenderDemandState _:
                    if (stillCurrent())ReadReviewedDiplomacy(rows,seat,order);
                    break;
            }

            void Agent(ulong id, InfiltrationType kind)
            {
                if (!stillCurrent() || !OwnArmy(seat,id,out var army,out _,out var ownUnits))return;
                var check=Lookup(AgentHelper,"GetCommonArmyInfiltrationFailureFlags",ArmyType,FlagRef);
                var args=new object[]{army,ArmyActionFailureFlags.None};
                if (check?.Invoke(null,args) is bool eligible && args[1] is ArmyActionFailureFlags flags)
                    Record(rows,"AgentAncillary.GetCommonArmyInfiltrationFailureFlags",OrderExecutor.PlayerFlags(flags),eligible);
                // Actor-only per-InfiltrationType checks (never touches target tile or hidden enemies).
                FormationCheck(rows,"FillInfiltrationActionFailures",
                    new object[]{army,kind,ArmyActionFailureFlags.None},
                    2,null,ArmyType,typeof(InfiltrationType),FlagRef);
                foreach (var kv in ownUnits)
                {
                    FormationCheck(rows,"FillInfiltrationActionFailuresPerUnit",
                        new object[]{kv.Value,kind,ArmyActionFailureFlags.None},
                        2,(ulong)kv.Key,UnitType,typeof(InfiltrationType),FlagRef);
                }
            }
        }

        private static readonly Type AgentHelper=AccessTools.TypeByName("Amplitude.Mercury.Simulation.AgentAncillary");
        private static readonly Type MajorEmpireFieldType=AccessTools.TypeByName("Amplitude.Mercury.Simulation.MajorEmpire");

        // SR-08 (SR06 IL section 3): enrich bare OrderCreateBattle Invalid tickets with read-only
        // FillAttackArmyFailures / FillAttackSettlementFailures flags and adjacency status, keeping
        // strict FoW gating (actor-only checks run on visible targets; tile checks discard foreign entities).
        private static void ReadCreateBattleFailures(
            List<OrderValidationReading> rows, int seat, OrderCreateBattle order, Func<bool> stillCurrent)
        {
            if (order == null || !stillCurrent() || !OwnArmy(seat, order.AttackerArmyGUID, out var ownArmy, out int ownTile, out _))
                return;
            if (!BattlePreviewOrders.TryResolveVisibleAttackTarget(seat, order.TargetGUID, out int attackTile,
                    out var targetKind, out var center) || !Visible(seat, attackTile))
                return;

            bool isArmyTarget = string.Equals(targetKind, "Army", StringComparison.Ordinal);
            bool isDistrictTarget = string.Equals(targetKind, "District", StringComparison.Ordinal) ||
                string.Equals(targetKind, "MainBorough", StringComparison.Ordinal);
            if (!isArmyTarget && !isDistrictTarget)
                return;

            if (isArmyTarget || center.HasValue)
            {
                var checks = OwnBattleEligibility.ReadDirectChecks(seat, order);
                if (!stillCurrent())
                    return;
                if (checks.creation.HasValue)
                    rows.Add(new OrderValidationReading { Source = "DepartmentOfBattles.ValidateBattleCreation", Accepted = checks.creation });
                if (checks.diplomacy.HasValue)
                    rows.Add(new OrderValidationReading { Source = "DepartmentOfForeignAffairs.HasAttackDiplomaticAbility", Accepted = checks.diplomacy });
                if (checks.creation == false)
                    RecordCreateBattleAdjacencyIfFar(rows, ownTile, attackTile);
            }

            if (isArmyTarget)
            {
                InvokeAttackFlagHelper(rows, "ArmyActionHelper.FillAttackArmyFailures",
                    new object[] { ownArmy, ArmyActionFailureFlags.None }, 1, null,
                    stillCurrent, seat, attackTile, false, order.TargetGUID,
                    ArmyType, FlagRef);
                if (!stillCurrent() || !Visible(seat, attackTile))
                    return;
                InvokeAttackFlagHelper(rows, "ArmyActionHelper.FillAttackArmyFailures(tile)",
                    new object[] { ownArmy, attackTile, ArmyActionFailureFlags.None, null }, 2, 3,
                    stillCurrent, seat, attackTile, true, order.TargetGUID,
                    ArmyType, typeof(int), FlagRef, ArmyType.MakeByRefType());
                return;
            }

            var majorEmpire = SandboxAccess.TryGetSimMajorEmpire(seat);
            if (majorEmpire != null && MajorEmpireFieldType != null && MajorEmpireFieldType.IsInstanceOfType(majorEmpire))
            {
                InvokeAttackFlagHelper(rows, "ArmyActionHelper.FillAttackSettlementFailures",
                    new object[] { ownArmy, majorEmpire, ArmyActionFailureFlags.None }, 2, null,
                    stillCurrent, seat, attackTile, false, order.TargetGUID,
                    ArmyType, MajorEmpireFieldType, FlagRef);
            }
            if (center.HasValue && stillCurrent() && Visible(seat, attackTile))
            {
                InvokeAttackFlagHelper(rows, "ArmyActionHelper.FillAttackSettlementFailures(tile)",
                    new object[] { ownArmy, attackTile, ArmyActionFailureFlags.None, 0 }, 2, null,
                    stillCurrent, seat, attackTile, true, order.TargetGUID,
                    ArmyType, typeof(int), FlagRef, typeof(int).MakeByRefType());
            }
        }

        private static void RecordCreateBattleAdjacencyIfFar(List<OrderValidationReading> rows, int ownTile, int attackTile)
        {
            if (ownTile < 0 || attackTile < 0)
                return;
            if (!SnapshotSyncHook.TryExecuteOnSandboxSyncThread(() =>
                {
                    var world = Amplitude.Mercury.Interop.AI.Snapshots.World;
                    int tileCount = world?.Tiles != null ? world.Tiles.Length : 0;
                    if (ownTile >= tileCount || attackTile >= tileCount)
                        return false;
                    return WorldPosition.GetTileIndexDistance(ownTile, attackTile) > 1;
                }, out bool far))
                return;
            if (far)
                rows.Add(new OrderValidationReading { Source = "DepartmentOfBattles.ValidateBattleCreation.Adjacency", Accepted = false });
        }

        private static void InvokeAttackFlagHelper(
            List<OrderValidationReading> rows, string source, object[] args,
            int flagArgIndex, int? returnedArmyArgIndex,
            Func<bool> stillCurrent, int seat, int attackTile, bool requireVisibleTile, ulong expectedTargetGuid,
            params Type[] signature)
        {
            if (!stillCurrent() || (requireVisibleTile && !Visible(seat, attackTile)))
                return;
            string methodName = source.StartsWith("ArmyActionHelper.", StringComparison.Ordinal)
                ? source.Substring("ArmyActionHelper.".Length) : source;
            int paren = methodName.IndexOf('(');
            if (paren >= 0) methodName = methodName.Substring(0, paren);
            var helper = ArmyHelper(methodName, signature);
            if (helper == null || !helper.IsStatic)
                return;
            if (!TryInvokeSync(helper, null, args, out object acceptedObj))
                return;
            if (!stillCurrent() || (requireVisibleTile && !Visible(seat, attackTile)))
                return;
            if (returnedArmyArgIndex.HasValue && args[returnedArmyArgIndex.Value] != null)
            {
                var expectedRaw = SandboxAccess.TryGetRawSimulationEntityObject(new SimulationEntityGUID(expectedTargetGuid));
                if (expectedRaw == null || !ReferenceEquals(args[returnedArmyArgIndex.Value], expectedRaw))
                    return;
            }
            if (!(args[flagArgIndex] is ArmyActionFailureFlags flags))
                return;
            var masks = OrderExecutor.PlayerFlags(flags);
            if (masks == null)
                return;
            Record(rows, source, masks, acceptedObj as bool?);
        }

        private static readonly Type TheftHelper=AccessTools.TypeByName("Amplitude.Mercury.Simulation.StealingTradeAncillary");
        private static readonly Type DistrictFieldType=AccessTools.TypeByName("Amplitude.Mercury.Simulation.District");
        private static readonly FieldInfo FiDistrictFieldDef=DistrictFieldType!=null?AccessTools.Field(DistrictFieldType,"DistrictDefinition"):null;
        private static readonly FieldInfo FiDistrictFieldWorldPos=DistrictFieldType!=null?AccessTools.Field(DistrictFieldType,"WorldPosition"):null;
        private static readonly Type SquadronType=AccessTools.TypeByName("Amplitude.Mercury.Simulation.Squadron");
        private static readonly Type SquadronHelper=AccessTools.TypeByName("Amplitude.Mercury.Simulation.SquadronActionHelper");
        private static readonly Type SquadronMaskRef=typeof(SquadronActionFailureFlags).MakeByRefType();

        private static void ReadDestinationAirportFailures(
            List<OrderValidationReading> rows, int seat, OrderUseAirport order, object ownArmy, Func<bool> stillCurrent)
        {
            if (order == null || order.DestinationTileIndex < 0 || !stillCurrent() || !Visible(seat, order.DestinationTileIndex))
                return;
            if (DistrictFieldType == null || FiDistrictFieldDef == null || FiDistrictFieldWorldPos == null)
                return;
            if (!WorldL1Pools.TryGetDistrictInfoAtTile(order.DestinationTileIndex, out var distInfo, out _))
                return;
            var destDistrict = SandboxAccess.TryGetSimulationEntity(distInfo.SimulationEntityGUID);
            if (destDistrict == null || !DistrictFieldType.IsInstanceOfType(destDistrict))
                return;
            if (!(FiDistrictFieldWorldPos.GetValue(destDistrict) is WorldPosition wp) ||
                !wp.IsWorldPositionValid() || wp.ToTileIndex() != order.DestinationTileIndex)
                return;
            if (!(FiDistrictFieldDef.GetValue(destDistrict) is AirportDefinition))
                return;
            var transport = OwnAgency(seat, "DepartmentOfTransportation");
            var destCheck = Lookup(transport?.GetType(), "GetDestinationAirportFailureFlags",
                DistrictFieldType, ArmyType, typeof(int));
            if (destCheck == null || destCheck.IsStatic || destCheck.ReturnType != typeof(AvailableAirportFailureFlags))
                return;
            if (destCheck.Invoke(transport, new object[] { destDistrict, ownArmy, -1 }) is AvailableAirportFailureFlags flags &&
                stillCurrent())
            {
                var mask = NativeFlags.Read(flags);
                if (mask != null)
                {
                    var reading = new OrderValidationReading
                    {
                        Source = "DepartmentOfTransportation.GetDestinationAirportFailureFlags",
                        Masks = new List<EngineFlags> { mask },
                        Accepted = flags == AvailableAirportFailureFlags.None
                    };
                    // Bug B11 (uniform FoW-safe caveat): native AvailableAirportFailureFlags
                    // (ForeignArmyOnTop=4, ArmyOnTopIsFull=64, IncompatibleArmyOnTop=128) does
                    // not inspect hidden stealth occupancy. Attach an identical static note
                    // whenever the native flag returns None (zero stealth oracle).
                    if (flags == AvailableAirportFailureFlags.None)
                    {
                        reading.Conditions = new EngineFlags
                        {
                            EnumType = "AirportDiagnosticsCaveat",
                            MaskHex = "0x0",
                            Names = new[] { "StealthOccupancyNotCheckedByNativeFlag" }
                        };
                    }
                    rows.Add(reading);
                }
            }
        }

        private static MethodInfo Lookup(Type type,string name,params Type[] signature) =>
            type==null || signature.Any(t=>t==null)?null:AccessTools.Method(type,name,signature);

        private static void Record(List<OrderValidationReading> rows,string source,List<EngineFlags> masks,
            bool? accepted=null,ulong? unit=null)
        {
            if (masks==null && !accepted.HasValue)return;
            rows.Add(new OrderValidationReading{Source=source,Masks=masks,Accepted=accepted,OwnUnitId=unit});
        }

        private static object OwnAgency(int seat,string name)
        {
            var actor=SandboxAccess.TryGetSimMajorEmpire(seat);
            if (actor==null)return null;
            var agency=Field(actor.GetType(),name)?.GetValue(actor);
            return agency!=null && ReferenceEquals(Field(agency.GetType(),"Empire")?.GetValue(agency),actor) ? agency:null;
        }

        private static void NativeVerdict(List<OrderValidationReading> rows,int seat,string agency,Order order)
        {
            var owner=OwnAgency(seat,agency);
            var name="Validate"+order.GetType().Name;
            var predicate=Lookup(owner?.GetType(),name,order.GetType());
            if (predicate?.ReturnType==typeof(bool) && InvokeSync(predicate,owner,new object[]{order}) is bool ok)
                Record(rows,agency+"."+name,null,ok);
        }

        // All masks in this section describe the actor, not the outcome at a
        // location. Destination checks can inspect hidden combatants and battles.
        private static void ReadSquadron(List<OrderValidationReading> rows,int seat,Order order,ulong id,
            SimulationEntityGUID[] selection)
        {
            var actor=SandboxAccess.TryGetSimulationEntity(id);
            if (SquadronType?.IsInstanceOfType(actor)!=true ||
                !(Field(SquadronType,"WorldPosition")?.GetValue(actor) is WorldPosition origin) ||
                !origin.IsWorldPositionValid() ||
                !CompleteHumanStateExtractor.TryOwnCollection(seat,id,origin.ToTileIndex(),true,out var units))return;
            if (selection!=null && (selection.Length==0 || selection.Distinct().Count()!=selection.Length ||
                selection.Any(uid=>!units.ContainsKey(uid))))return;

            void Check(string name,object target,ulong? uid,bool withRoster=false)
            {
                // Ref parameters are empty output buffers required by the
                // native button helper. None are forwarded without a successful read.
                var signature=withRoster
                    ? new[]{SquadronType,SquadronMaskRef,typeof(SimulationEntityGUID[]).MakeByRefType(),typeof(int).MakeByRefType()}
                    : new[]{uid.HasValue?UnitType:SquadronType,SquadronMaskRef};
                var args=withRoster
                    ? new object[]{target,SquadronActionFailureFlags.None,new SimulationEntityGUID[units.Count],0}
                    : new object[]{target,SquadronActionFailureFlags.None};
                var helper=Lookup(SquadronHelper,name,signature);
                if (helper==null || !helper.IsStatic || helper.ReturnType!=typeof(void))return;
                helper.Invoke(null,args);
                if (args[1] is SquadronActionFailureFlags flags)
                    Record(rows,"SquadronActionHelper."+name,OrderExecutor.PlayerFlags(flags),unit:uid);
            }

            string unitCheck;
            switch (order)
            {
                case OrderToggleUnitsPatrol patrol:
                    NativeVerdict(rows,seat,"DepartmentOfDefense",order);
                    if (!patrol.ToggleState)return;
                    Check("FillAirPatrolFailures",actor,null);
                    unitCheck="FillAirPatrolFailuresPerUnit";
                    break;
                case OrderCreateAirStrike _:
                    Check("FillAirStrikeFailures_SquadronPart",actor,null,true);
                    unitCheck="FillAirStrikeFailuresPerUnit";
                    break;
                case OrderMissileStrike _:
                    Check("FillMissileStrikeFailures_SquadronPart",actor,null,true);
                    unitCheck="FillMissileStrikeFailuresPerUnit";
                    break;
                case OrderNuclearStrike _:
                    // Only looks for a strike by this exact own unit.
                    unitCheck="FillNuclearFailuresPerUnit";
                    break;
                case OrderFlyTo flight:
                    var transport=OwnAgency(seat,"DepartmentOfTransportation");
                    var verdict=Lookup(transport?.GetType(),"ValidateOrderFlyTo_ValidateSquadron",typeof(OrderFlyTo),
                        SquadronType.MakeByRefType(),typeof(string).MakeByRefType());
                    object[] basis={flight,null,null};
                    if (verdict?.Invoke(transport,basis) is bool ok)
                    {
                        if (ok && !ReferenceEquals(actor,basis[1]))return;
                        Record(rows,"DepartmentOfTransportation.ValidateOrderFlyTo_ValidateSquadron",null,ok);
                        if (!ok)return;
                    }
                    if (flight is OrderFlyToAndMerge merge)
                    {
                        var receiver=SandboxAccess.TryGetSimulationEntity(merge.TargetGUID);
                        if (selection==null || !merge.DestinationPosition.IsWorldPositionValid() ||
                            !CompleteHumanStateExtractor.TryOwnCollection(seat,merge.TargetGUID,
                                merge.DestinationPosition.ToTileIndex(),true,out _))return;
                        var defense=OwnAgency(seat,"DepartmentOfDefense");
                        var transfer=Lookup(defense?.GetType(),"OrderFlyTo_ValidateUnitTransfer",SquadronType,
                            SquadronType,typeof(SimulationEntityGUID[]),typeof(string).MakeByRefType());
                        if (transfer?.Invoke(defense,new object[]{actor,receiver,selection.ToArray(),null}) is bool accepted)
                            Record(rows,"DepartmentOfDefense.OrderFlyTo_ValidateUnitTransfer",null,accepted);
                    }
                    else if (!(flight is OrderSplitAndFlyTo))
                    {
                        var movement=Lookup(transport?.GetType(),"ValidateOrderFlyTo_ValidateSquadronMovement",
                            SquadronType,typeof(string).MakeByRefType());
                        if (movement?.Invoke(transport,new object[]{actor,null}) is bool allowed)
                            Record(rows,"DepartmentOfTransportation.ValidateOrderFlyTo_ValidateSquadronMovement",null,allowed);
                        return;
                    }
                    unitCheck="FillFlyFailuresPerUnit";
                    break;
                default:return;
            }
            if (selection==null)return;
            foreach (var uid in selection)Check(unitCheck,units[uid],(ulong)uid);
        }
    }
}
