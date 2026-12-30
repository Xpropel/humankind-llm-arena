using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Amplitude;
using Amplitude.Mercury;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Simulation;
using HarmonyLib;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;

namespace HumankindLLMBridge
{
    internal static partial class SandboxOrderDiagnostics
    {
        // All reflection handles are strictly local (*MilBat suffix) in strict topological order
        // so static initialization never depends on another partial file.
        private static readonly Type SandboxTypeMilBat = AccessTools.TypeByName("Amplitude.Mercury.Sandbox.Sandbox");
        private static readonly Type MajorEmpireTypeMilBat = AccessTools.TypeByName("Amplitude.Mercury.Simulation.MajorEmpire");
        private static readonly Type UnitCollectionTypeMilBat = AccessTools.TypeByName("Amplitude.Mercury.Simulation.UnitCollection");
        private static readonly Type ArmyTypeMilBat = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Army");
        private static readonly Type SquadronTypeMilBat = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Squadron");
        private static readonly Type UnitTypeMilBat = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Unit");
        private static readonly Type TargetToBattleTypeMilBat = AccessTools.TypeByName("Amplitude.Mercury.Simulation.ISimulationTargetToBattle");
        private static readonly Type BattleTypeMilBat = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Battle");
        private static readonly Type BattleGroupTypeMilBat = AccessTools.TypeByName("Amplitude.Mercury.Simulation.BattleGroup");
        private static readonly Type BattleContenderTypeMilBat = AccessTools.TypeByName("Amplitude.Mercury.Simulation.BattleContender");
        private static readonly Type BattleUnitTypeMilBat = AccessTools.TypeByName("Amplitude.Mercury.Simulation.BattleUnit");
        private static readonly Type BattleRepoTypeMilBat = AccessTools.TypeByName("Amplitude.Mercury.Simulation.BattleRepository");
        private static readonly Type AirStrikeTypeMilBat = AccessTools.TypeByName("Amplitude.Mercury.Simulation.AirStrike");
        private static readonly Type AirStrikeGroupTypeMilBat = AccessTools.TypeByName("Amplitude.Mercury.Simulation.AirStrikeGroup");
        private static readonly Type AirStrikeRepoTypeMilBat = AccessTools.TypeByName("Amplitude.Mercury.Simulation.AirStrikeRepository");
        private static readonly Type ArtilleryStrikeTypeMilBat = AccessTools.TypeByName("Amplitude.Mercury.Simulation.ArtilleryStrike");
        private static readonly Type ArtilleryStrikeRepoTypeMilBat = AccessTools.TypeByName("Amplitude.Mercury.Simulation.ArtilleryStrikeRepository");
        private static readonly Type DeptBattlesTypeMilBat = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DepartmentOfBattles");
        private static readonly Type DeptDefenseTypeMilBat = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DepartmentOfDefense");
        private static readonly Type DeptTransTypeMilBat = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DepartmentOfTransportation");
        private static readonly Type DeptForeignTypeMilBat = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DepartmentOfForeignAffairs");
        private static readonly Type ArmyHelperTypeMilBat = AccessTools.TypeByName("Amplitude.Mercury.Simulation.ArmyActionHelper");
        private static readonly Type SquadronHelperTypeMilBat = AccessTools.TypeByName("Amplitude.Mercury.Simulation.SquadronActionHelper");
        private static readonly Type AffinityHelperTypeMilBat = AccessTools.TypeByName("Amplitude.Mercury.Simulation.AffinityActionHelper");
        private static readonly Type AgentHelperTypeMilBat = AccessTools.TypeByName("Amplitude.Mercury.Simulation.AgentAncillary");
        private static readonly Type StealTradeHelperTypeMilBat = AccessTools.TypeByName("Amplitude.Mercury.Simulation.StealingTradeAncillary");

        private static readonly Type ArmyMaskRefTypeMilBat = typeof(ArmyActionFailureFlags).MakeByRefType();
        private static readonly Type SquadronMaskRefTypeMilBat = typeof(SquadronActionFailureFlags).MakeByRefType();
        private static readonly Type PathCondRefTypeMilBat = typeof(PathArmyActionConditionFlags).MakeByRefType();
        private static readonly Type AStarRefTypeMilBat = typeof(AStarResults).MakeByRefType();
        private static readonly Type GuidArrayRefTypeMilBat = typeof(SimulationEntityGUID[]).MakeByRefType();

        private static readonly FieldInfo FiSandboxBattleRepoMilBat = FieldMilBat(SandboxTypeMilBat, "BattleRepository");
        private static readonly FieldInfo FiSandboxAirStrikeRepoMilBat = FieldMilBat(SandboxTypeMilBat, "AirStrikeRepository");
        private static readonly FieldInfo FiSandboxArtilleryStrikeRepoMilBat = FieldMilBat(SandboxTypeMilBat, "ArtilleryStrikeRepository");
        private static readonly FieldInfo FiUnitCollectionWorldPosMilBat = FieldMilBat(UnitCollectionTypeMilBat, "WorldPosition");
        private static readonly FieldInfo FiBattleStateMilBat = FieldMilBat(BattleTypeMilBat, "BattleState");
        private static readonly FieldInfo FiBattleAttackerGroupMilBat = FieldMilBat(BattleTypeMilBat, "AttackerGroup");
        private static readonly FieldInfo FiBattleDefenderGroupMilBat = FieldMilBat(BattleTypeMilBat, "DefenderGroup");
        private static readonly FieldInfo FiBattleConfirmReadyMilBat = FieldMilBat(BattleTypeMilBat, "ConfirmationReadyByEmpire");
        private static readonly FieldInfo FiBattleGroupLeaderMilBat = FieldMilBat(BattleGroupTypeMilBat, "LeaderEmpireIndex");
        private static readonly FieldInfo FiBattleContenderEmpireMilBat = FieldMilBat(BattleContenderTypeMilBat, "EmpireIndex");
        private static readonly FieldInfo FiAirStrikeAttackerGroupMilBat = FieldMilBat(AirStrikeTypeMilBat, "AttackerGroup");
        private static readonly FieldInfo FiAirStrikeDefenderGroupMilBat = FieldMilBat(AirStrikeTypeMilBat, "DefenderGroup");
        private static readonly FieldInfo FiAirStrikeInvisibleMilBat = FieldMilBat(AirStrikeTypeMilBat, "IsInvisible");
        private static readonly FieldInfo FiAirStrikeVictimBitsMilBat = FieldMilBat(AirStrikeTypeMilBat, "BattleCollateralVictimEmpireBits");
        private static readonly FieldInfo FiAirStrikeGroupEmpireMilBat = FieldMilBat(AirStrikeGroupTypeMilBat, "EmpireIndex");
        private static readonly FieldInfo FiArtilleryAttackerEmpireMilBat = FieldMilBat(ArtilleryStrikeTypeMilBat, "AttackerEmpireIndex");
        private static readonly FieldInfo FiArtilleryVictimBitsMilBat = FieldMilBat(ArtilleryStrikeTypeMilBat, "BattleCollateralVictimEmpireBits");
        private static readonly FieldInfo FiArtilleryTargetTileMilBat = FieldMilBat(ArtilleryStrikeTypeMilBat, "TargetTileIndex");

        private static readonly PropertyInfo PiBattleUnitEmpireMilBat = PropMilBat(BattleUnitTypeMilBat, "EmpireIndex");
        private static readonly PropertyInfo PiBattleUnitWorldPosMilBat = PropMilBat(BattleUnitTypeMilBat, "WorldPosition");

        private static readonly MethodInfo MiGetBattleMilBat = MethodMilBat(BattleRepoTypeMilBat, "GetBattle", typeof(ulong));
        private static readonly MethodInfo MiGetAirStrikeMilBat = MethodMilBat(AirStrikeRepoTypeMilBat, "GetAirStrike", typeof(SimulationEntityGUID));
        private static readonly MethodInfo MiGetArtilleryStrikeMilBat = MethodMilBat(ArtilleryStrikeRepoTypeMilBat, "GetArtilleryStrike", typeof(SimulationEntityGUID));
        private static readonly MethodInfo MiBattleTryGetContenderMilBat = BattleContenderTypeMilBat == null ? null : MethodMilBat(BattleTypeMilBat, "TryGetContender", typeof(int), BattleContenderTypeMilBat.MakeByRefType());
        private static readonly MethodInfo MiBattleGetUnitMilBat = BindBattleGetEntityMilBat();
        private static readonly MethodInfo MiBattleCanLaunchAssaultMilBat = MethodMilBat(BattleTypeMilBat, "CanEmpireLaunchAssault", BattleTypeMilBat, typeof(int));
        private static readonly MethodInfo MiBattleCanLaunchSortieMilBat = MethodMilBat(BattleTypeMilBat, "CanEmpireLaunchSortie", BattleTypeMilBat, typeof(int));
        private static readonly MethodInfo MiBattleUnitCanMoveMilBat = MethodMilBat(BattleUnitTypeMilBat, "CanMove", typeof(int), typeof(bool));
        private static readonly MethodInfo MiBattleUnitCanAttackMilBat = MethodMilBat(BattleUnitTypeMilBat, "CanAttack", typeof(int));
        private static readonly MethodInfo MiBattleUnitCanMoveAndAttackMilBat = MethodMilBat(BattleUnitTypeMilBat, "CanMoveAndAttack", typeof(int));

        private static readonly MethodInfo MiGetCommonAttackFlagsMilBat = MethodMilBat(DeptBattlesTypeMilBat, "GetCommonAttackFailureFlags", BattleTypeMilBat, BattleUnitTypeMilBat, typeof(int), typeof(int), typeof(bool));
        private static readonly MethodInfo MiGetLockedMoveFlagsMilBat = MethodMilBat(DeptBattlesTypeMilBat, "GetLockedByBattleOrderMoveFailureFlags", BattleTypeMilBat, BattleUnitTypeMilBat, typeof(bool));
        private static readonly MethodInfo MiCheckBattleMoveMilBat = MethodMilBat(DeptBattlesTypeMilBat, "CheckBattleMove", BattleTypeMilBat, BattleUnitTypeMilBat, AStarRefTypeMilBat, typeof(bool), typeof(bool), typeof(bool), typeof(bool));
        private static readonly MethodInfo MiGetCommonReinforceFlagsMilBat = MethodMilBat(DeptBattlesTypeMilBat, "GetCommonBattleReinforcementFailureFlag", BattleTypeMilBat, typeof(int), typeof(WorldPosition));
        private static readonly MethodInfo MiGetReinforceFlagsMilBat = MethodMilBat(DeptBattlesTypeMilBat, "GetBattleReinforcementFailureFlag", BattleTypeMilBat, ArmyTypeMilBat, typeof(WorldPosition));

        private static readonly MethodInfo MiGoToValidateArmyMilBat = ArmyTypeMilBat == null ? null : MethodMilBat(DeptTransTypeMilBat, "ValidateOrderGoTo_ValidateArmy", typeof(OrderGoTo), ArmyTypeMilBat.MakeByRefType());
        private static readonly MethodInfo MiGoToValidatePathMilBat = MethodMilBat(DeptTransTypeMilBat, "ValidateOrderGoTo_ValidatePath", typeof(OrderGoTo), ArmyTypeMilBat);
        private static readonly MethodInfo MiGoToValidateDestMilBat = MethodMilBat(DeptTransTypeMilBat, "ValidateOrderGoTo_ValidateDestination", typeof(OrderGoTo), ArmyTypeMilBat);
        private static readonly MethodInfo MiGoToValidateReachableMilBat = MethodMilBat(DeptTransTypeMilBat, "ValidateOrderGoTo_ValidateReachableThisTurn", typeof(OrderGoTo), ArmyTypeMilBat);
        private static readonly MethodInfo MiGoToValidateBattleCreationMilBat = (ArmyTypeMilBat == null || TargetToBattleTypeMilBat == null) ? null : MethodMilBat(DeptTransTypeMilBat, "ValidateBattleCreation", typeof(OrderGoToAndCreateBattle), ArmyTypeMilBat.MakeByRefType(), TargetToBattleTypeMilBat.MakeByRefType());
        private static readonly MethodInfo MiHasAttackDiploMilBat = MethodMilBat(DeptForeignTypeMilBat, "HasAttackDiplomaticAbility", TargetToBattleTypeMilBat);

        private static readonly MethodInfo MiFillCutForestMilBat = MethodMilBat(DeptDefenseTypeMilBat, "FillCutForestFailureFlags", ArmyTypeMilBat, ArmyMaskRefTypeMilBat);
        private static readonly MethodInfo MiFillCutForestAtMilBat = MethodMilBat(DeptDefenseTypeMilBat, "FillCutForestAtFailureFlags", ArmyTypeMilBat, typeof(int), ArmyMaskRefTypeMilBat, typeof(bool));
        private static readonly MethodInfo MiFillCommonArmyMilBat = MethodMilBat(ArmyHelperTypeMilBat, "FillCommonArmyFailures", ArmyTypeMilBat, ArmyMaskRefTypeMilBat);
        private static readonly MethodInfo MiFillDisbandArmyMilBat = MethodMilBat(ArmyHelperTypeMilBat, "FillDisbandUnitsFailures", ArmyTypeMilBat, ArmyMaskRefTypeMilBat);
        private static readonly MethodInfo MiFillRansackMilBat = MethodMilBat(ArmyHelperTypeMilBat, "FillRansackFailures", ArmyTypeMilBat, typeof(int), ArmyMaskRefTypeMilBat);
        private static readonly MethodInfo MiFillSleepHealedMilBat = MethodMilBat(ArmyHelperTypeMilBat, "FillSleepUntilHealedFailures", ArmyTypeMilBat, ArmyMaskRefTypeMilBat);
        private static readonly MethodInfo MiFillTransferSourceMilBat = MethodMilBat(ArmyHelperTypeMilBat, "FillTransferUnitFailures_SourcePart", ArmyTypeMilBat, ArmyMaskRefTypeMilBat);
        private static readonly MethodInfo MiFillTransferTargetMilBat = MethodMilBat(ArmyHelperTypeMilBat, "FillTransferUnitFailures_TargetPart", ArmyTypeMilBat, typeof(int), typeof(int), GuidArrayRefTypeMilBat, ArmyMaskRefTypeMilBat, PathCondRefTypeMilBat);
        private static readonly MethodInfo MiFillTransferPerUnitMilBat = MethodMilBat(ArmyHelperTypeMilBat, "FillTransferUnitFailuresPerUnit", UnitTypeMilBat, ArmyMaskRefTypeMilBat);
        private static readonly MethodInfo MiFillDisbandSquadronMilBat = MethodMilBat(SquadronHelperTypeMilBat, "FillDisbandUnitsFailures", SquadronTypeMilBat, SquadronMaskRefTypeMilBat);
        private static readonly MethodInfo MiStealTerrArmyFlagsMilBat = MethodMilBat(AffinityHelperTypeMilBat, "GetStealTerritoryFailureFlags", MajorEmpireTypeMilBat, ArmyTypeMilBat);
        private static readonly MethodInfo MiStealTerrTileFlagsMilBat = MethodMilBat(AffinityHelperTypeMilBat, "GetStealTerritoryFailureFlags", MajorEmpireTypeMilBat, ArmyTypeMilBat, typeof(int));
        private static readonly MethodInfo MiCommonInfiltrationFlagsMilBat = MethodMilBat(AgentHelperTypeMilBat, "GetCommonArmyInfiltrationFailureFlags", ArmyTypeMilBat, ArmyMaskRefTypeMilBat);
        private static readonly MethodInfo MiStealTradeArmyFlagsMilBat = MethodMilBat(StealTradeHelperTypeMilBat, "GetStealingTradeFailureFlags", ArmyTypeMilBat);

        private static FieldInfo FieldMilBat(Type type, string name) => type == null ? null : AccessTools.Field(type, name);
        private static PropertyInfo PropMilBat(Type type, string name) => type == null ? null : AccessTools.Property(type, name);
        private static MethodInfo MethodMilBat(Type type, string name, params Type[] signature) =>
            type == null || signature.Any(t => t == null) ? null : AccessTools.Method(type, name, signature);

        private static MethodInfo BindBattleGetEntityMilBat()
        {
            if (BattleTypeMilBat == null || BattleUnitTypeMilBat == null) return null;
            var methods = BattleTypeMilBat.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            for (int i = 0; i < methods.Length; i++)
            {
                var m = methods[i];
                if (m.Name != "GetBattleEntity" || !m.IsGenericMethodDefinition) continue;
                var gen = m.GetGenericArguments();
                var parms = m.GetParameters();
                if (gen.Length == 1 && parms.Length == 1 && parms[0].ParameterType == typeof(SimulationEntityGUID))
                    return m.MakeGenericMethod(BattleUnitTypeMilBat);
            }
            return null;
        }

        // IL-verified, strictly read-only native validators and *FailureFlags for Military,
        // Movement, Tactical Battle, Siege, Air Disband, Readiness, Strike Report Ack & Turn-End Orders.
        // Mutating validators that touch static scratch buffers are NEVER invoked; pure read-only
        // native helpers run only after strict seat ownership and FoW verification.
        internal static void ReadMilitaryAndBattle(List<OrderValidationReading> rows, int seat, Order order)
        {
            if (rows == null || order == null || seat < 0) return;
            var owner = SandboxAccess.TryGetSimMajorEmpire(seat);
            if (owner == null) return;

            switch (order)
            {
                // 1. Tactical Battle Orders (11)
                case OrderBattleAttack battleAttack: ReadBattleAttackMilBat(rows, seat, battleAttack); return;
                case OrderBattleMoveAndAttack battleMoveAttack: ReadBattleMoveAndAttackMilBat(rows, seat, battleMoveAttack); return;
                case OrderBattleMove battleMove: ReadBattleMoveMilBat(rows, seat, battleMove); return;
                case OrderBattleMoveSwap battleSwap: ReadBattleMoveSwapMilBat(rows, seat, battleSwap); return;
                case OrderBattleChangeReserveUnitOrder reserveOrder: ReadOwnBattleUnitOrderMilBat(rows, seat, (ulong)reserveOrder.BattleGUID, reserveOrder.BattleUnitGUID, reserveOrder); return;
                case OrderBattleEndDeployment endDeploy: ReadOwnBattleParticipantOrderMilBat(rows, seat, endDeploy.EmpireIndex, (ulong)endDeploy.BattleGUID, endDeploy); return;
                case OrderBattleEndRound endRound: ReadOwnBattleParticipantOrderMilBat(rows, seat, endRound.EmpireIndex, (ulong)endRound.BattleGUID, endRound); return;
                case OrderBattleEndUnitRound endUnit: ReadOwnBattleUnitOrderMilBat(rows, seat, (ulong)endUnit.BattleGUID, endUnit.BattleUnitGUID, endUnit); return;
                case OrderBattleEndUnstack endUnstack: ReadOwnBattleParticipantOrderMilBat(rows, seat, endUnstack.EmpireIndex, (ulong)endUnstack.BattleGUID, endUnstack); return;
                case OrderBattleSwapDeployingUnit swapDeploy: ReadSwapDeployingUnitMilBat(rows, seat, swapDeploy); return;
                case OrderBattleUnitConfirmDeployment confirmUnit: ReadOwnBattleUnitOrderMilBat(rows, seat, (ulong)confirmUnit.BattleGUID, confirmUnit.BattleUnitGUID, confirmUnit); return;

                // 2. Player Battle & Siege Orders (7 uncovered)
                case OrderBattleAbandonSiege abandonSiege: ReadOwnBattleParticipantOrderMilBat(rows, seat, abandonSiege.EmpireIndex, (ulong)abandonSiege.BattleGUID, abandonSiege); return;
                case OrderBattleConfirmation confirmBattle: ReadOwnBattleConfirmOrderMilBat(rows, seat, confirmBattle.EmpireIndex, (ulong)confirmBattle.BattleGUID, confirmBattle); return;
                case OrderBattleContinueSiege continueSiege: ReadOwnBattleParticipantOrderMilBat(rows, seat, continueSiege.EmpireIndex, (ulong)continueSiege.BattleGUID, continueSiege); return;
                case OrderBattleLaunchCityAssault launchAssault: ReadLaunchCityAssaultMilBat(rows, seat, launchAssault); return;
                case OrderBattleResultAcknowledge ackResult: ReadOwnBattleParticipantOrderMilBat(rows, seat, ackResult.EmpireIndex, (ulong)ackResult.BattleGUID, ackResult); return;
                case OrderBattleSetInstantResolve instantResolve: ReadOwnBattleConfirmOrderMilBat(rows, seat, instantResolve.EmpireIndex, (ulong)instantResolve.BattleGUID, instantResolve); return;
                case OrderBattleStopWaitingForThirdPartyReinforcement stopWait:
                    if (TryGetOwnBattleMilBat(seat, (ulong)stopWait.BattleGUID, out _, out bool isWaitLeader) && isWaitLeader)
                        NativeVerdict(rows, seat, "DepartmentOfBattles", stopWait);
                    return;

                // 3. Army Movement, Field Actions & Disband (Army + Air Squadron)
                case OrderCancelArmyMovement cancelMove:
                    if (OwnArmy(seat, cancelMove.ArmyGUID, out _, out _, out _))
                        NativeVerdict(rows, seat, "DepartmentOfTransportation", cancelMove);
                    return;
                case OrderToggleAutoExplore autoExplore:
                    if (OwnArmy(seat, autoExplore.EntityGUID, out _, out _, out _))
                        NativeVerdict(rows, seat, "DepartmentOfTransportation", autoExplore);
                    return;
                case OrderCutForest cutForest: ReadCutForestMilBat(rows, seat, cutForest); return;
                case OrderDisbandUnits disbandUnits: ReadDisbandUnitsMilBat(rows, seat, disbandUnits); return;
                case OrderRansack ransack: ReadRansackMilBat(rows, seat, ransack); return;
                case OrderSplitArmy splitArmy: ReadSplitArmyMilBat(rows, seat, splitArmy); return;
                case OrderJoinBattle joinBattle: ReadJoinBattleMilBat(rows, seat, joinBattle); return;

                // 4. Multi-Step GoTo Subclasses (MUST precede exact OrderGoTo)
                case OrderGoToAndCreateBattle gotoCreate: ReadGoToAndCreateBattleMilBat(rows, seat, gotoCreate); return;
                case OrderGoToAndJoinBattle gotoJoin: ReadGoToAndJoinBattleMilBat(rows, seat, gotoJoin); return;
                case OrderGoToAndCutForest gotoCut: ReadGoToAndCutForestMilBat(rows, seat, gotoCut); return;
                case OrderSplitAndGoTo splitGoTo: ReadSplitAndGoToMilBat(rows, seat, splitGoTo); return;
                case OrderGoToAndMerge gotoMerge: ReadGoToAndMergeMilBat(rows, seat, gotoMerge); return;
                case OrderGoToAndRansack gotoRansack: ReadGoToAndRansackMilBat(rows, seat, gotoRansack); return;
                case OrderGoToAndStealTerritory gotoStealTerr: ReadGoToAndStealTerritoryMilBat(rows, seat, owner, gotoStealTerr); return;
                case OrderGoToAndStealTrade gotoStealTrade: ReadGoToAndStealTradeMilBat(rows, seat, gotoStealTrade); return;
                case OrderGoToAndWatchCity gotoWatch: ReadGoToInfiltrationMilBat(rows, seat, gotoWatch); return;
                case OrderGoToAndManipulateCity gotoManip: ReadGoToInfiltrationMilBat(rows, seat, gotoManip); return;
                case OrderGoToAndDisruptDistrict gotoDisrupt: ReadGoToInfiltrationMilBat(rows, seat, gotoDisrupt); return;
                case OrderGoToAndExploitDistrict gotoExploit: ReadGoToInfiltrationMilBat(rows, seat, gotoExploit); return;
                case OrderGoTo goTo when goTo.GetType() == typeof(OrderGoTo): ReadOrderGoToMilBat(rows, seat, goTo); return;

                // 5. Army Readiness & Stop-Action Agent/Trade Cancellations
                case OrderChangeEntityAwakeState awakeState: ReadAwakeStateMilBat(rows, seat, awakeState); return;
                case OrderFurtherActions further: NativeVerdict(rows, seat, "DepartmentOfTransportation", further); return;
                case OrderWatchCity stopWatch when stopWatch.StopAction: ReadStopArmyActionMilBat(rows, seat, stopWatch.ArmyGUID, stopWatch); return;
                case OrderManipulateCity stopManip when stopManip.StopAction: ReadStopArmyActionMilBat(rows, seat, stopManip.ArmyGUID, stopManip); return;
                case OrderExploitDistrict stopExploit when stopExploit.StopAction: ReadStopArmyActionMilBat(rows, seat, stopExploit.ArmyGUID, stopExploit); return;
                case OrderDisruptDistrict stopDisrupt when stopDisrupt.StopAction: ReadStopArmyActionMilBat(rows, seat, stopDisrupt.ArmyGUID, stopDisrupt); return;
                case OrderStealTrade stopSteal when stopSteal.StopAction: ReadStopArmyActionMilBat(rows, seat, stopSteal.ArmyGUID, stopSteal); return;

                // 6. Strike & Bombardment Report Acknowledgements (5)
                case OrderAcknowledgeBombardmentAftermath ackBomb:
                    if (ackBomb.EmpireIndex == seat) NativeVerdict(rows, seat, "DepartmentOfCommunication", ackBomb);
                    return;
                case OrderAirStrikeStartAcknowledge ackAirStart:
                    if (ackAirStart.EmpireIndex == seat && IsOwnAirStrikeParticipantMilBat(seat, ackAirStart.AirStrikeGUID))
                        NativeVerdict(rows, seat, "DepartmentOfBattles", ackAirStart);
                    return;
                case OrderAirStrikeResultAcknowledge ackAirResult:
                    if (ackAirResult.EmpireIndex == seat && IsOwnAirStrikeParticipantMilBat(seat, ackAirResult.AirStrikeGUID))
                        NativeVerdict(rows, seat, "DepartmentOfBattles", ackAirResult);
                    return;
                case OrderArtilleryStrikeStartAcknowledge ackArtStart:
                    if (ackArtStart.EmpireIndex == seat && IsOwnArtilleryStrikeParticipantMilBat(seat, ackArtStart.ArtilleryStrikeGUID))
                        NativeVerdict(rows, seat, "DepartmentOfBattles", ackArtStart);
                    return;
                case OrderArtilleryStrikeResultAcknowledge ackArtResult:
                    if (ackArtResult.EmpireIndex == seat && IsOwnArtilleryStrikeParticipantMilBat(seat, ackArtResult.ArtilleryStrikeGUID))
                        NativeVerdict(rows, seat, "DepartmentOfBattles", ackArtResult);
                    return;

                // 7. Turn Completion (1)
                case OrderEmpireReady ready: NativeVerdict(rows, seat, "DepartmentOfCommunication", ready); return;
            }
        }

        // ---- Tactical Battle & Siege Readers ----

        private static void ReadBattleAttackMilBat(List<OrderValidationReading> rows, int seat, OrderBattleAttack order)
        {
            ulong battleGuid = (ulong)order.BattleGUID;
            if (!TryGetOwnBattleMilBat(seat, battleGuid, out var battle, out _) ||
                !TryGetOwnBattleUnitMilBat(seat, battle, order.AttackerGUID, out var attacker))
                return;

            ulong uid = (ulong)order.AttackerGUID;
            if (MiBattleUnitCanAttackMilBat?.Invoke(attacker, new object[] { 0 }) is bool canAttack)
                Record(rows, "BattleUnit.CanAttack", null, canAttack, uid);

            MaskMilBat(rows, "DepartmentOfBattles.GetLockedByBattleOrderMoveFailureFlags",
                MiGetLockedMoveFlagsMilBat?.Invoke(null, new object[] { battle, attacker, false }), unit: uid);

            if (IsVisibleBattleTileMilBat(seat, battleGuid, battle, order.TargetPosition) &&
                PiBattleUnitWorldPosMilBat?.GetValue(attacker, null) is WorldPosition pos &&
                pos.IsWorldPositionValid())
            {
                MaskMilBat(rows, "DepartmentOfBattles.GetCommonAttackFailureFlags",
                    MiGetCommonAttackFlagsMilBat?.Invoke(null,
                        new object[] { battle, attacker, pos.ToTileIndex(), order.TargetPosition, false }),
                    unit: uid);
            }
        }

        private static void ReadBattleMoveAndAttackMilBat(List<OrderValidationReading> rows, int seat, OrderBattleMoveAndAttack order)
        {
            ulong battleGuid = order.BattleGUID;
            if (!TryGetOwnBattleMilBat(seat, battleGuid, out var battle, out _) ||
                !TryGetOwnBattleUnitMilBat(seat, battle, order.AttackerGUID, out var attacker))
                return;

            ulong uid = (ulong)order.AttackerGUID;
            if (MiBattleUnitCanMoveAndAttackMilBat?.Invoke(attacker, new object[] { 0 }) is bool canMoveAttack)
                Record(rows, "BattleUnit.CanMoveAndAttack", null, canMoveAttack, uid);

            MaskMilBat(rows, "DepartmentOfBattles.GetLockedByBattleOrderMoveFailureFlags",
                MiGetLockedMoveFlagsMilBat?.Invoke(null, new object[] { battle, attacker, false }), unit: uid);

            if (!AreBattlePathStepsVisibleMilBat(seat, battleGuid, battle, order.AStarResults))
                return;

            object[] moveArgs = { battle, attacker, order.AStarResults, true, true, false, false };
            if (MiCheckBattleMoveMilBat?.Invoke(null, moveArgs) is bool moveOk)
                Record(rows, "DepartmentOfBattles.CheckBattleMove", null, moveOk, uid);

            if (IsVisibleBattleTileMilBat(seat, battleGuid, battle, order.TargetTileIndex))
            {
                int fromTile = order.AStarResults.Steps[order.AStarResults.StepCount - 1].TileIndex;
                MaskMilBat(rows, "DepartmentOfBattles.GetCommonAttackFailureFlags",
                    MiGetCommonAttackFlagsMilBat?.Invoke(null,
                        new object[] { battle, attacker, fromTile, order.TargetTileIndex, false }),
                    unit: uid);
            }
        }

        private static void ReadBattleMoveMilBat(List<OrderValidationReading> rows, int seat, OrderBattleMove order)
        {
            ulong battleGuid = (ulong)order.BattleGUID;
            if (!TryGetOwnBattleMilBat(seat, battleGuid, out var battle, out _) ||
                !TryGetOwnBattleUnitMilBat(seat, battle, order.BattleUnitGUID, out var unit))
                return;

            ulong uid = (ulong)order.BattleUnitGUID;
            if (MiBattleUnitCanMoveMilBat?.Invoke(unit, new object[] { 0, false }) is bool canMove)
                Record(rows, "BattleUnit.CanMove", null, canMove, uid);

            MaskMilBat(rows, "DepartmentOfBattles.GetLockedByBattleOrderMoveFailureFlags",
                MiGetLockedMoveFlagsMilBat?.Invoke(null, new object[] { battle, unit, false }), unit: uid);

            if (!AreBattlePathStepsVisibleMilBat(seat, battleGuid, battle, order.AStarResults))
                return;

            NativeVerdict(rows, seat, "DepartmentOfBattles", order);
            object[] moveArgs = { battle, unit, order.AStarResults, true, false, false, false };
            if (MiCheckBattleMoveMilBat?.Invoke(null, moveArgs) is bool moveOk)
                Record(rows, "DepartmentOfBattles.CheckBattleMove", null, moveOk, uid);
        }

        private static void ReadBattleMoveSwapMilBat(List<OrderValidationReading> rows, int seat, OrderBattleMoveSwap order)
        {
            ulong battleGuid = (ulong)order.BattleGUID;
            if (!TryGetOwnBattleMilBat(seat, battleGuid, out var battle, out _) ||
                !TryGetOwnBattleUnitMilBat(seat, battle, order.LeftBattleUnitGUID, out _) ||
                !TryGetOwnBattleUnitMilBat(seat, battle, order.RightBattleUnitGUID, out _) ||
                !AreBattlePathStepsVisibleMilBat(seat, battleGuid, battle, order.LeftAStarResults) ||
                !AreBattlePathStepsVisibleMilBat(seat, battleGuid, battle, order.RightAStarResults))
                return;

            NativeVerdict(rows, seat, "DepartmentOfBattles", order);
        }

        private static void ReadSwapDeployingUnitMilBat(List<OrderValidationReading> rows, int seat, OrderBattleSwapDeployingUnit order)
        {
            if (TryGetOwnBattleMilBat(seat, (ulong)order.BattleGUID, out var battle, out _) &&
                TryGetOwnBattleUnitMilBat(seat, battle, order.BattleUnitGUID, out _) &&
                (order.ReserveUnitGUID == SimulationEntityGUID.Zero ||
                 TryGetOwnBattleUnitMilBat(seat, battle, order.ReserveUnitGUID, out _)))
            {
                NativeVerdict(rows, seat, "DepartmentOfBattles", order);
            }
        }

        private static void ReadOwnBattleParticipantOrderMilBat(
            List<OrderValidationReading> rows, int seat, int orderEmpire, ulong battleGuid, Order order)
        {
            if (orderEmpire == seat && TryGetOwnBattleMilBat(seat, battleGuid, out _, out _))
                NativeVerdict(rows, seat, "DepartmentOfBattles", order);
        }

        private static void ReadOwnBattleConfirmOrderMilBat(
            List<OrderValidationReading> rows, int seat, int orderEmpire, ulong battleGuid, Order order)
        {
            if (orderEmpire == seat &&
                TryGetOwnBattleMilBat(seat, battleGuid, out var battle, out _) &&
                SafeForConfirmationLookupMilBat(battle, seat))
            {
                NativeVerdict(rows, seat, "DepartmentOfBattles", order);
            }
        }

        private static void ReadOwnBattleUnitOrderMilBat(
            List<OrderValidationReading> rows, int seat, ulong battleGuid, SimulationEntityGUID unitGuid, Order order)
        {
            if (TryGetOwnBattleMilBat(seat, battleGuid, out var battle, out _) &&
                TryGetOwnBattleUnitMilBat(seat, battle, unitGuid, out _))
            {
                NativeVerdict(rows, seat, "DepartmentOfBattles", order);
            }
        }

        private static void ReadLaunchCityAssaultMilBat(List<OrderValidationReading> rows, int seat, OrderBattleLaunchCityAssault order)
        {
            if (!TryGetOwnBattleMilBat(seat, (ulong)order.BattleGUID, out var battle, out bool isLeader) || !isLeader)
                return;

            int attackerLeader = ReadGroupLeaderMilBat(battle, FiBattleAttackerGroupMilBat);
            int defenderLeader = ReadGroupLeaderMilBat(battle, FiBattleDefenderGroupMilBat);
            if (order.AssaultRole == BattleGroupRoleType.Attacker && attackerLeader != seat) return;
            if (order.AssaultRole == BattleGroupRoleType.Defender && defenderLeader != seat) return;

            NativeVerdict(rows, seat, "DepartmentOfBattles", order);
            if (order.AssaultRole == BattleGroupRoleType.Attacker &&
                MiBattleCanLaunchAssaultMilBat?.Invoke(null, new object[] { battle, seat }) is bool canAssault)
            {
                Record(rows, "Battle.CanEmpireLaunchAssault", null, canAssault);
            }
            else if (order.AssaultRole == BattleGroupRoleType.Defender &&
                     MiBattleCanLaunchSortieMilBat?.Invoke(null, new object[] { battle, seat }) is bool canSortie)
            {
                Record(rows, "Battle.CanEmpireLaunchSortie", null, canSortie);
            }
        }

        // ---- Army, Movement, Field Action & Air Disband Readers ----

        private static void ReadCutForestMilBat(List<OrderValidationReading> rows, int seat, OrderCutForest order)
        {
            if (!OwnArmy(seat, order.ArmyGUID, out var army, out int originTile, out _)) return;
            NativeVerdict(rows, seat, "DepartmentOfDefense", order);
            if (order.StopAction) return;

            FillArmyFlagsMilBat(rows, MiFillCutForestMilBat, "DepartmentOfDefense.FillCutForestFailureFlags", army);
            if (Visible(seat, originTile)) ReadFillCutForestAtMilBat(rows, army, originTile);
        }

        private static void ReadDisbandUnitsMilBat(List<OrderValidationReading> rows, int seat, OrderDisbandUnits order)
        {
            ulong collectionId = (ulong)order.UnitCollectionSimulationEntityGUID;
            if (OwnArmy(seat, collectionId, out var army, out _, out var armyUnits))
            {
                if (!AreOwnSelectedUnitsMilBat(order.UnitGUIDsToDisband, armyUnits)) return;
                NativeVerdict(rows, seat, "DepartmentOfDefense", order);
                FillArmyFlagsMilBat(rows, MiFillDisbandArmyMilBat, "ArmyActionHelper.FillDisbandUnitsFailures", army);
                return;
            }

            if (TryOwnSquadronMilBat(seat, collectionId, out var squadron, out var sqUnits) &&
                AreOwnSelectedUnitsMilBat(order.UnitGUIDsToDisband, sqUnits))
            {
                NativeVerdict(rows, seat, "DepartmentOfDefense", order);
                if (MiFillDisbandSquadronMilBat != null)
                {
                    object[] args = { squadron, SquadronActionFailureFlags.None };
                    MiFillDisbandSquadronMilBat.Invoke(null, args);
                    if (args[1] is SquadronActionFailureFlags flags)
                        Record(rows, "SquadronActionHelper.FillDisbandUnitsFailures", OrderExecutor.PlayerFlags(flags));
                }
            }
        }

        private static void ReadRansackMilBat(List<OrderValidationReading> rows, int seat, OrderRansack order)
        {
            if (!OwnArmy(seat, order.ArmyGUID, out var army, out _, out _)) return;
            if (order.StopAction) { NativeVerdict(rows, seat, "DepartmentOfDefense", order); return; }
            if (!Visible(seat, order.TargetTileIndex)) return;
            NativeVerdict(rows, seat, "DepartmentOfDefense", order);
            ReadFillRansackMilBat(rows, army, order.TargetTileIndex);
        }

        private static void ReadSplitArmyMilBat(List<OrderValidationReading> rows, int seat, OrderSplitArmy order)
        {
            if (!OwnArmy(seat, order.ArmySimulationEntityGUID, out var army, out _, out var units) ||
                !AreOwnSelectedUnitsMilBat(order.UnitGUIDsToSplit, units))
                return;

            FillArmyFlagsMilBat(rows, MiFillTransferSourceMilBat, "ArmyActionHelper.FillTransferUnitFailures_SourcePart", army);
            FillArmyFlagsMilBat(rows, MiFillCommonArmyMilBat, "ArmyActionHelper.FillCommonArmyFailures", army);
            ReadTransferUnitsPerUnitMilBat(rows, order.UnitGUIDsToSplit, units);
        }

        private static void ReadJoinBattleMilBat(List<OrderValidationReading> rows, int seat, OrderJoinBattle order)
        {
            if (!OwnArmy(seat, order.ArmyGUID, out var army, out int originTile, out _) ||
                !TryGetOwnBattleMilBat(seat, (ulong)order.BattleGUID, out var battle, out _))
                return;

            NativeVerdict(rows, seat, "DepartmentOfBattles", order);
            if (!Visible(seat, originTile)) return;

            var pos = new WorldPosition(originTile);
            MaskMilBat(rows, "DepartmentOfBattles.GetCommonBattleReinforcementFailureFlag",
                MiGetCommonReinforceFlagsMilBat?.Invoke(null, new object[] { battle, seat, pos }));

            var joinMask = NativeFlags.Read(MiGetReinforceFlagsMilBat?.Invoke(null, new object[] { battle, army, pos }));
            if (BattleReinforcementDtoExtensions.PublicJoinRefusal(joinMask))
                Record(rows, "DepartmentOfBattles.GetBattleReinforcementFailureFlag", new List<EngineFlags> { joinMask });
        }

        private static void ReadGoToAndCreateBattleMilBat(List<OrderValidationReading> rows, int seat, OrderGoToAndCreateBattle order)
        {
            if (!OwnArmy(seat, order.SimulationEntityGUID, out var army, out _, out _)) return;
            var transport = ReadGoToArmyAndPathMilBat(rows, seat, order, army);
            if (transport != null &&
                MiGoToValidateReachableMilBat?.Invoke(transport, new object[] { order, army }) is bool reachable)
            {
                Record(rows, "DepartmentOfTransportation.ValidateOrderGoTo_ValidateReachableThisTurn", null, reachable);
            }

            if (transport == null || MiGoToValidateBattleCreationMilBat == null) return;
            if (!BattlePreviewOrders.TryResolveVisibleAttackTarget(seat, order.TargetGUID, out int attackTile,
                    out string targetKind, out ulong? center) ||
                !Visible(seat, attackTile) ||
                (targetKind != "Army" && !center.HasValue))
                return;

            object[] args = { order, null, null };
            if (TryInvokeSync(MiGoToValidateBattleCreationMilBat, transport, args, out object createdObj) &&
                createdObj is bool created)
            {
                Record(rows, "DepartmentOfTransportation.ValidateBattleCreation", null, created);
                if (created && ReferenceEquals(args[1], army) && args[2] != null &&
                    ReferenceEquals(args[2], SandboxAccess.TryGetRawSimulationEntityObject(order.TargetGUID)))
                {
                    var foreign = OwnAgency(seat, "DepartmentOfForeignAffairs");
                    if (foreign != null && MiHasAttackDiploMilBat?.Invoke(foreign, new[] { args[2] }) is bool canAttack)
                        Record(rows, "DepartmentOfForeignAffairs.HasAttackDiplomaticAbility", null, canAttack);
                }
            }
        }

        private static void ReadGoToAndJoinBattleMilBat(List<OrderValidationReading> rows, int seat, OrderGoToAndJoinBattle order)
        {
            if (!OwnArmy(seat, order.SimulationEntityGUID, out var army, out _, out _) ||
                !TryGetOwnBattleMilBat(seat, (ulong)order.BattleGUID, out var battle, out _))
                return;

            ReadGoToArmyAndPathMilBat(rows, seat, order, army);
            if (LastStep(order) is int dest && Visible(seat, dest))
            {
                MaskMilBat(rows, "DepartmentOfBattles.GetCommonBattleReinforcementFailureFlag",
                    MiGetCommonReinforceFlagsMilBat?.Invoke(null, new object[] { battle, seat, new WorldPosition(dest) }));
            }
        }

        private static void ReadGoToAndCutForestMilBat(List<OrderValidationReading> rows, int seat, OrderGoToAndCutForest order)
        {
            if (!OwnArmy(seat, order.SimulationEntityGUID, out var army, out _, out _)) return;
            ReadGoToArmyAndPathMilBat(rows, seat, order, army);
            FillArmyFlagsMilBat(rows, MiFillCutForestMilBat, "DepartmentOfDefense.FillCutForestFailureFlags", army);

            if (LastStep(order) is int dest && Visible(seat, dest))
            {
                NativeVerdict(rows, seat, "DepartmentOfTransportation", order);
                ReadFillCutForestAtMilBat(rows, army, dest);
            }
        }

        private static void ReadSplitAndGoToMilBat(List<OrderValidationReading> rows, int seat, OrderSplitAndGoTo order)
        {
            if (!OwnArmy(seat, order.SimulationEntityGUID, out var army, out _, out var units)) return;
            if (order.UnitGUIDsToSplit != null && order.UnitGUIDsToSplit.Length > 0 &&
                !AreOwnSelectedUnitsMilBat(order.UnitGUIDsToSplit, units))
                return;

            ReadGoToArmyAndPathMilBat(rows, seat, order, army);
            FillArmyFlagsMilBat(rows, MiFillTransferSourceMilBat, "ArmyActionHelper.FillTransferUnitFailures_SourcePart", army);
            if (order.UnitGUIDsToSplit != null && order.UnitGUIDsToSplit.Length > 0)
                ReadTransferUnitsPerUnitMilBat(rows, order.UnitGUIDsToSplit, units);
        }

        private static void ReadGoToAndMergeMilBat(List<OrderValidationReading> rows, int seat, OrderGoToAndMerge order)
        {
            if (!OwnArmy(seat, order.SimulationEntityGUID, out var source, out _, out var members) ||
                !OwnArmy(seat, order.TargetGUID, out _, out int targetTile, out _) ||
                !Visible(seat, targetTile))
                return;

            SimulationEntityGUID[] selected;
            if (order.UnitGUIDsToSplitAndMerge != null && order.UnitGUIDsToSplitAndMerge.Length > 0)
            {
                if (!AreOwnSelectedUnitsMilBat(order.UnitGUIDsToSplitAndMerge, members)) return;
                selected = order.UnitGUIDsToSplitAndMerge.ToArray();
            }
            else
            {
                selected = members.Keys.Select(k => new SimulationEntityGUID(k)).ToArray();
            }

            ReadGoToArmyAndPathMilBat(rows, seat, order, source);
            FillArmyFlagsMilBat(rows, MiFillTransferSourceMilBat, "ArmyActionHelper.FillTransferUnitFailures_SourcePart", source);

            if (MiFillTransferTargetMilBat != null && selected.Length > 0)
            {
                object[] targetArgs = { source, targetTile, selected.Length, selected, ArmyActionFailureFlags.None, default(PathArmyActionConditionFlags) };
                bool? accepted = MiFillTransferTargetMilBat.Invoke(null, targetArgs) as bool?;
                if (targetArgs[4] is ArmyActionFailureFlags flags)
                {
                    var masks = OrderExecutor.PlayerFlags(flags);
                    if (masks != null)
                    {
                        var reading = new OrderValidationReading
                        {
                            Source = "ArmyActionHelper.FillTransferUnitFailures_TargetPart",
                            Accepted = accepted,
                            Masks = masks
                        };
                        if (targetArgs[5] is PathArmyActionConditionFlags cond)
                            reading.Conditions = NativeFlags.Read(cond);
                        rows.Add(reading);
                    }
                }
            }
            ReadTransferUnitsPerUnitMilBat(rows, selected, members);
        }

        private static void ReadGoToAndRansackMilBat(List<OrderValidationReading> rows, int seat, OrderGoToAndRansack order)
        {
            if (!OwnArmy(seat, order.SimulationEntityGUID, out var army, out _, out _)) return;
            ReadGoToArmyAndPathMilBat(rows, seat, order, army);
            if (LastStep(order) is int dest && Visible(seat, dest))
            {
                NativeVerdict(rows, seat, "DepartmentOfTransportation", order);
                ReadFillRansackMilBat(rows, army, dest);
            }
        }

        private static void ReadGoToAndStealTerritoryMilBat(
            List<OrderValidationReading> rows, int seat, object owner, OrderGoToAndStealTerritory order)
        {
            if (!OwnArmy(seat, order.SimulationEntityGUID, out var army, out _, out _)) return;
            ReadGoToArmyAndPathMilBat(rows, seat, order, army);
            MaskMilBat(rows, "AffinityActionHelper.GetStealTerritoryFailureFlags",
                MiStealTerrArmyFlagsMilBat?.Invoke(null, new[] { owner, army }));

            if (LastStep(order) is int dest && Visible(seat, dest))
            {
                NativeVerdict(rows, seat, "DepartmentOfTransportation", order);
                MaskMilBat(rows, "AffinityActionHelper.GetStealTerritoryFailureFlagsAtTile",
                    MiStealTerrTileFlagsMilBat?.Invoke(null, new object[] { owner, army, dest }));
            }
        }

        private static void ReadGoToAndStealTradeMilBat(List<OrderValidationReading> rows, int seat, OrderGoToAndStealTrade order)
        {
            if (!OwnArmy(seat, order.SimulationEntityGUID, out var army, out _, out _)) return;
            ReadGoToArmyAndPathMilBat(rows, seat, order, army);
            // Only the 1-argument overload is independent of other empires' trade roads.
            if (MiStealTradeArmyFlagsMilBat?.Invoke(null, new[] { army }) is ArmyActionFailureFlags flags)
                Record(rows, "StealingTradeAncillary.GetStealingTradeFailureFlags", OrderExecutor.PlayerFlags(flags));
        }

        private static void ReadGoToInfiltrationMilBat(List<OrderValidationReading> rows, int seat, OrderGoTo order)
        {
            if (!OwnArmy(seat, order.SimulationEntityGUID, out var army, out _, out _)) return;
            ReadGoToArmyAndPathMilBat(rows, seat, order, army);
            if (MiCommonInfiltrationFlagsMilBat != null)
            {
                object[] args = { army, ArmyActionFailureFlags.None };
                if (MiCommonInfiltrationFlagsMilBat.Invoke(null, args) is bool eligible &&
                    args[1] is ArmyActionFailureFlags flags)
                {
                    Record(rows, "AgentAncillary.GetCommonArmyInfiltrationFailureFlags",
                        OrderExecutor.PlayerFlags(flags), eligible);
                }
            }
        }

        private static void ReadOrderGoToMilBat(List<OrderValidationReading> rows, int seat, OrderGoTo order)
        {
            if (!OwnArmy(seat, order.SimulationEntityGUID, out var army, out _, out _)) return;
            var transport = ReadGoToArmyAndPathMilBat(rows, seat, order, army);
            if (transport != null && LastStep(order) is int dest && Visible(seat, dest) &&
                MiGoToValidateDestMilBat?.Invoke(transport, new object[] { order, army }) is bool destOk)
            {
                Record(rows, "DepartmentOfTransportation.ValidateOrderGoTo_ValidateDestination", null, destOk);
            }
            NativeVerdict(rows, seat, "DepartmentOfTransportation", order);
            FillArmyFlagsMilBat(rows, MiFillCommonArmyMilBat, "ArmyActionHelper.FillCommonArmyFailures", army);
        }

        private static void ReadAwakeStateMilBat(List<OrderValidationReading> rows, int seat, OrderChangeEntityAwakeState order)
        {
            if (!OwnArmy(seat, order.EntityGuid, out var army, out _, out _)) return;
            NativeVerdict(rows, seat, "DepartmentOfLabour", order);
            if (order.AwakeState == AwakeState.SleepUntilHealed)
                FillArmyFlagsMilBat(rows, MiFillSleepHealedMilBat, "ArmyActionHelper.FillSleepUntilHealedFailures", army);
            FillArmyFlagsMilBat(rows, MiFillCommonArmyMilBat, "ArmyActionHelper.FillCommonArmyFailures", army);
        }

        private static void ReadStopArmyActionMilBat(List<OrderValidationReading> rows, int seat, SimulationEntityGUID armyGuid, Order order)
        {
            if (OwnArmy(seat, armyGuid, out _, out _, out _))
                NativeVerdict(rows, seat, "DepartmentOfDefense", order);
        }

        // ---- Shared Pure Read-Only & Ownership/FoW Gate Helpers ----

        private static object ReadGoToArmyAndPathMilBat(List<OrderValidationReading> rows, int seat, OrderGoTo order, object army)
        {
            var transport = OwnAgency(seat, "DepartmentOfTransportation");
            if (transport == null) return null;

            if (MiGoToValidateArmyMilBat != null)
            {
                object[] armyArgs = { order, null };
                if (MiGoToValidateArmyMilBat.Invoke(transport, armyArgs) is bool armyOk)
                    Record(rows, "DepartmentOfTransportation.ValidateOrderGoTo_ValidateArmy", null, armyOk);
            }
            if (MiGoToValidatePathMilBat?.Invoke(transport, new object[] { order, army }) is bool pathOk)
                Record(rows, "DepartmentOfTransportation.ValidateOrderGoTo_ValidatePath", null, pathOk);
            return transport;
        }

        private static void ReadFillCutForestAtMilBat(List<OrderValidationReading> rows, object army, int tile)
        {
            if (MiFillCutForestAtMilBat == null) return;
            object[] atArgs = { army, tile, ArmyActionFailureFlags.None, false };
            MiFillCutForestAtMilBat.Invoke(null, atArgs);
            if (atArgs[2] is ArmyActionFailureFlags flags)
                Record(rows, "DepartmentOfDefense.FillCutForestAtFailureFlags", OrderExecutor.PlayerFlags(flags));
        }

        private static void ReadFillRansackMilBat(List<OrderValidationReading> rows, object army, int tile)
        {
            if (MiFillRansackMilBat == null) return;
            object[] args = { army, tile, ArmyActionFailureFlags.None };
            bool? ok = MiFillRansackMilBat.Invoke(null, args) as bool?;
            if (args[2] is ArmyActionFailureFlags flags)
                Record(rows, "ArmyActionHelper.FillRansackFailures", OrderExecutor.PlayerFlags(flags), ok);
        }

        private static void FillArmyFlagsMilBat(List<OrderValidationReading> rows, MethodInfo helper, string source, object army)
        {
            if (helper == null || army == null) return;
            object[] args = { army, ArmyActionFailureFlags.None };
            helper.Invoke(null, args);
            if (args[1] is ArmyActionFailureFlags flags)
                Record(rows, source, OrderExecutor.PlayerFlags(flags));
        }

        private static void ReadTransferUnitsPerUnitMilBat(
            List<OrderValidationReading> rows, SimulationEntityGUID[] unitGuids, Dictionary<ulong, object> roster)
        {
            if (MiFillTransferPerUnitMilBat == null || unitGuids == null || roster == null) return;
            for (int i = 0; i < unitGuids.Length; i++)
            {
                ulong uid = (ulong)unitGuids[i];
                if (!roster.TryGetValue(uid, out var unit)) continue;
                object[] args = { unit, ArmyActionFailureFlags.None };
                MiFillTransferPerUnitMilBat.Invoke(null, args);
                if (args[1] is ArmyActionFailureFlags flags)
                    Record(rows, "ArmyActionHelper.FillTransferUnitFailuresPerUnit", OrderExecutor.PlayerFlags(flags), unit: uid);
            }
        }

        private static void MaskMilBat(List<OrderValidationReading> rows, string source, object raw, bool? accepted = null, ulong? unit = null)
        {
            var mask = NativeFlags.Read(raw);
            if (mask != null)
                Record(rows, source, new List<EngineFlags> { mask }, accepted, unit);
        }

        private static bool AreOwnSelectedUnitsMilBat(SimulationEntityGUID[] selected, Dictionary<ulong, object> roster)
        {
            if (selected == null || selected.Length == 0 || roster == null) return false;
            var seen = new HashSet<ulong>();
            for (int i = 0; i < selected.Length; i++)
            {
                ulong id = (ulong)selected[i];
                if (id == 0UL || !seen.Add(id) || !roster.ContainsKey(id)) return false;
            }
            return true;
        }

        private static bool TryOwnSquadronMilBat(int seat, ulong id, out object squadron, out Dictionary<ulong, object> units)
        {
            squadron = SandboxAccess.TryGetSimulationEntity(id);
            units = null;
            if (SquadronTypeMilBat == null || !SquadronTypeMilBat.IsInstanceOfType(squadron) ||
                !(FiUnitCollectionWorldPosMilBat?.GetValue(squadron) is WorldPosition pos) ||
                !pos.IsWorldPositionValid())
                return false;
            return CompleteHumanStateExtractor.TryOwnCollection(seat, id, pos.ToTileIndex(), true, out units);
        }

        private static int ReadGroupLeaderMilBat(object battle, FieldInfo groupField)
        {
            object group = groupField?.GetValue(battle);
            return group != null && FiBattleGroupLeaderMilBat?.GetValue(group) is int leader ? leader : -1;
        }

        private static bool TryGetOwnBattleMilBat(int seat, ulong battleGuid, out object battle, out bool isLeader)
        {
            battle = null;
            isLeader = false;
            if (seat < 0 || battleGuid == 0UL || MiGetBattleMilBat == null || BattleTypeMilBat == null) return false;
            object repo = FiSandboxBattleRepoMilBat?.GetValue(null);
            if (repo == null) return false;

            object live = MiGetBattleMilBat.Invoke(repo, new object[] { battleGuid });
            if (live == null || !BattleTypeMilBat.IsInstanceOfType(live)) return false;

            isLeader = ReadGroupLeaderMilBat(live, FiBattleAttackerGroupMilBat) == seat ||
                       ReadGroupLeaderMilBat(live, FiBattleDefenderGroupMilBat) == seat;
            if (isLeader) { battle = live; return true; }

            if (MiBattleTryGetContenderMilBat != null)
            {
                object[] args = { seat, null };
                if (MiBattleTryGetContenderMilBat.Invoke(live, args) is bool found && found &&
                    args[1] != null && FiBattleContenderEmpireMilBat?.GetValue(args[1]) is int contenderEmpire &&
                    contenderEmpire == seat)
                {
                    battle = live;
                    return true;
                }
            }
            return false;
        }

        private static bool SafeForConfirmationLookupMilBat(object battle, int seat)
        {
            if (battle == null) return false;
            if (!(FiBattleStateMilBat?.GetValue(battle) is BattleState state) || state != BattleState.Confirmation)
                return true;
            return FiBattleConfirmReadyMilBat?.GetValue(battle) is IDictionary dict && dict.Contains(seat);
        }

        private static bool TryGetOwnBattleUnitMilBat(int seat, object battle, SimulationEntityGUID unitGuid, out object battleUnit)
        {
            battleUnit = null;
            if (battle == null || !unitGuid.IsValid || MiBattleGetUnitMilBat == null || BattleUnitTypeMilBat == null)
                return false;
            object found = MiBattleGetUnitMilBat.Invoke(battle, new object[] { unitGuid });
            if (found == null || !BattleUnitTypeMilBat.IsInstanceOfType(found) ||
                !(PiBattleUnitEmpireMilBat?.GetValue(found, null) is int unitEmpire) || unitEmpire != seat)
                return false;
            battleUnit = found;
            return true;
        }

        private static bool IsVisibleBattleTileMilBat(int seat, ulong battleGuid, object battle, int tile)
        {
            if (seat < 0 || tile < 0 || battle == null) return false;
            if (!BattleRoundReader.TryRead(battleGuid, seat, out var facts) ||
                facts.ArenaTileIndices == null || !ReferenceEquals(facts.LiveBattle, battle) ||
                !facts.ArenaTileIndices.Contains(tile))
                return false;
            if (Visible(seat, tile)) return true;
            if (!BattleReportL1Reader.TryRead(battleGuid, seat, out var live, false) ||
                !ReferenceEquals(live.LiveBattle, battle))
                return false;
            return SeatBattleSight.Read(live, seat).Visible.Contains(tile);
        }

        private static bool AreBattlePathStepsVisibleMilBat(int seat, ulong battleGuid, object battle, AStarResults path)
        {
            if (path.StepCount <= 0 || path.Steps == null || path.StepCount > path.Steps.Length) return false;
            if (!BattleRoundReader.TryRead(battleGuid, seat, out var facts) ||
                facts.ArenaTileIndices == null || !ReferenceEquals(facts.LiveBattle, battle))
                return false;
            SeatBattleSight sight = null;
            if (BattleReportL1Reader.TryRead(battleGuid, seat, out var live, false) && ReferenceEquals(live.LiveBattle, battle))
                sight = SeatBattleSight.Read(live, seat);

            for (int i = 0; i < path.StepCount; i++)
            {
                int tile = path.Steps[i].TileIndex;
                if (tile < 0 || !facts.ArenaTileIndices.Contains(tile)) return false;
                if (!Visible(seat, tile) && (sight == null || !sight.Visible.Contains(tile)))
                    return false;
            }
            return true;
        }

        private static bool IsOwnAirStrikeParticipantMilBat(int seat, SimulationEntityGUID strikeGuid)
        {
            if (seat < 0 || !strikeGuid.IsValid || MiGetAirStrikeMilBat == null) return false;
            object repo = FiSandboxAirStrikeRepoMilBat?.GetValue(null);
            object strike = repo == null ? null : MiGetAirStrikeMilBat.Invoke(repo, new object[] { strikeGuid });
            if (strike == null) return false;

            object atkGroup = FiAirStrikeAttackerGroupMilBat?.GetValue(strike);
            if (atkGroup != null && FiAirStrikeGroupEmpireMilBat?.GetValue(atkGroup) is int atkEmp && atkEmp == seat)
                return true;

            bool invisible = FiAirStrikeInvisibleMilBat?.GetValue(strike) is bool inv && inv;
            if (!invisible)
            {
                object defGroup = FiAirStrikeDefenderGroupMilBat?.GetValue(strike);
                if (defGroup != null && FiAirStrikeGroupEmpireMilBat?.GetValue(defGroup) is int defEmp && defEmp == seat)
                    return true;
            }

            return seat < sizeof(int) * 8 &&
                FiAirStrikeVictimBitsMilBat?.GetValue(strike) is int bits &&
                (unchecked((uint)bits) & (1u << seat)) != 0;
        }

        private static bool IsOwnArtilleryStrikeParticipantMilBat(int seat, SimulationEntityGUID strikeGuid)
        {
            if (seat < 0 || !strikeGuid.IsValid || MiGetArtilleryStrikeMilBat == null) return false;
            object repo = FiSandboxArtilleryStrikeRepoMilBat?.GetValue(null);
            object strike = repo == null ? null : MiGetArtilleryStrikeMilBat.Invoke(repo, new object[] { strikeGuid });
            if (strike == null) return false;

            if (FiArtilleryAttackerEmpireMilBat?.GetValue(strike) is int atkEmp && atkEmp == seat) return true;
            if (seat < sizeof(int) * 8 && FiArtilleryVictimBitsMilBat?.GetValue(strike) is int bits &&
                (unchecked((uint)bits) & (1u << seat)) != 0)
                return true;
            if (!(FiArtilleryTargetTileMilBat?.GetValue(strike) is int targetTile) || targetTile < 0)
                return false;

            return CityRead.Locked(() =>
            {
                var game = AISnapshots.Game;
                var me = game?.MajorEmpires?.FirstOrDefault(e => e != null && e.EmpireIndex == seat);
                if (me?.Armies != null && me.Armies.Any(a => a != null && a.EmpireIndex == seat && a.TileIndex == targetTile))
                    return true;
                if (me?.Settlements != null && me.Settlements.Any(s =>
                        s != null && s.Empire?.EmpireIndex == seat &&
                        (s.TileIndex == targetTile || (s.Districts != null && s.Districts.Any(d => d.TileIndex == targetTile)))))
                    return true;
                var battleSnap = AISnapshots.Battle;
                if (battleSnap?.Battles != null)
                {
                    int bCount = System.Math.Min(battleSnap.BattleCount, battleSnap.Battles.Length);
                    for (int bi = 0; bi < bCount; bi++)
                    {
                        var b = battleSnap.Battles[bi];
                        if (b.IsFinished) continue;
                        if (!b.Participates(seat) && !CompleteHumanStateExtractor.IsBattleContender(b.SimulationEntityGUID, seat))
                            continue;
                        if (BattleRoundReader.TryRead(b.SimulationEntityGUID, seat, out var bFacts) &&
                            bFacts.ArenaTileIndices != null && bFacts.ArenaTileIndices.Contains(targetTile))
                            return true;
                    }
                }
                return false;
            });
        }
    }
}
