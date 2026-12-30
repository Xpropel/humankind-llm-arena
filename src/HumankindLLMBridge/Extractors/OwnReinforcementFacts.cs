using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Amplitude.Mercury;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Simulation;
using HarmonyLib;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;
using GameSnapshot = Amplitude.Mercury.Interop.AI.GameSnapshot;

namespace HumankindLLMBridge
{
    internal static partial class CompleteHumanStateExtractor
    {
        // AI.Data.Battle.Participates checks just the two leaders. The live contender
        // list also contains an empire reinforcing either side.
        internal static bool IsBattleContender(ulong battleGuid, int viewer) =>
            viewer >= 0 && BattleRoundReader.TryRead(battleGuid, viewer, out var facts) &&
            (facts.IsFinished == false || facts.BattleState == "ResultAcknowledge") &&
            HasContender(facts.LiveBattle, viewer);

        private static bool HasContender(object battle, int viewer)
        {
            if (battle == null || viewer < 0) return false;
            try
            {
                var contender = AccessTools.TypeByName("Amplitude.Mercury.Simulation.BattleContender");
                if (contender == null) return false;
                var lookup = AccessTools.Method(battle.GetType(), "TryGetContender",
                    new[] { typeof(int), contender.MakeByRefType() });
                object[] args = {viewer, null};
                return lookup?.Invoke(battle, args) is bool found && found && args[1] != null &&
                    AccessTools.Field(contender, "EmpireIndex")?.GetValue(args[1]) is int owner && owner == viewer;
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); return false; }
        }

        private static bool OnOwnTile(int viewer, ulong id, int tile)
        {
            if (viewer < 0 || id == 0 || tile < 0 || !SandboxAccess.IsArmyLiveInSandbox(id)) return false;
            try
            {
                var army = SandboxAccess.TryGetSimulationEntity(id);
                return IsArmyInstance(army) && PiArmyEmpireIndex?.GetValue(army, null) is int owner && owner == viewer &&
                    FiUnitCollectionWorldPos?.GetValue(army) is WorldPosition pos && pos.IsWorldPositionValid() &&
                    pos.ToTileIndex() == tile;
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); return false; }
        }

        // GetBattleReinforcementFailureFlag on a remote position queries TryGetArmyAt.
        // Never run it across hypothetical destinations. The visible edge list has
        // no occupancy, pathfinding, movement or admission information.
        private static List<int> VisibleEdges(object battle, GameSnapshot game, int viewer, IList<int> arenaTiles)
        {
            if (battle == null || arenaTiles == null || viewer < 0 ||
                game?.ExplorationMap == null || game.VisibilityMap == null) return null;
            try
            {
                var arena = AccessTools.Field(battle.GetType(), "Arena")?.GetValue(battle);
                if (arena == null || !(AccessTools.Field(arena.GetType(), "Edges")?.GetValue(arena)
                    is CustomWorldArea edges) || edges.Positions == null) return null;
                var result = new List<int>();
                var seen = new HashSet<int>();
                foreach (var p in edges.Positions)
                {
                    if (!p.IsWorldPositionValid()) continue;
                    int tile = p.ToTileIndex();
                    if (tile < 0 || tile >= game.ExplorationMap.Length || tile >= game.VisibilityMap.Length ||
                        !arenaTiles.Contains(tile) || !seen.Add(tile) ||
                        !game.IsPositionExploredFor(tile, viewer) || !game.IsPositionVisibleFor(tile, viewer)) continue;
                    result.Add(tile);
                }
                result.Sort();
                return result;
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); return null; }
        }

        // ValidateOrderJoinBattle bypasses the failure helper for an army
        // already in the arena (or via IsPositionValid early return). Never substitute
        // the helper for OrderCheck, and never backfill PositionCheck across frames.
        private static void ReadCurrentPositionJoinCheck(
            object battle, int me, ulong id, int tile, GameSnapshot game,
            out bool? allowed, out EngineFlags publicFailure)
        {
            allowed = null;
            publicFailure = null;
            if (battle==null || game?.ExplorationMap==null || game.VisibilityMap==null || tile<0 ||
                tile>=game.ExplorationMap.Length || tile>=game.VisibilityMap.Length ||
                !game.IsPositionExploredFor(tile,me) || !game.IsPositionVisibleFor(tile,me))return;
            try
            {
                var army=SandboxAccess.TryGetSimulationEntity(id);
                if (!IsArmyInstance(army) || !(PiArmyEmpireIndex?.GetValue(army,null) is int owner) || owner!=me ||
                    !(FiUnitCollectionWorldPos?.GetValue(army) is WorldPosition position) ||
                    !position.IsWorldPositionValid() || position.ToTileIndex()!=tile)return;
                var type=AccessTools.TypeByName("Amplitude.Mercury.Simulation.DepartmentOfBattles");
                var method=type==null?null:AccessTools.Method(type,"GetBattleReinforcementFailureFlag",
                    new[]{battle.GetType(),ArmySimType,typeof(WorldPosition)});
                if (method==null || !method.IsStatic)return;
                object raw=method.Invoke(null,new object[]{battle,army,position});
                if (raw==null)return;
                int bits=Convert.ToInt32(raw);
                if ((bits & BattleReinforcementDtoExtensions.FailureFlagOccupiedPosition)!=0)return;
                if (bits==BattleReinforcementDtoExtensions.FailureFlagNone)
                {
                    allowed=true;
                    return;
                }
                var flags=NativeFlags.Read(raw);
                if (BattleReinforcementDtoExtensions.PublicJoinRefusal(flags))
                {
                    allowed=false;
                    publicFailure=flags;
                }
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); }
        }

        // 0-bit-leak stealth-safe CanJoinAtDestination check for a live-visible edge destination:
        // OccupiedPosition (16) is exposed as false ONLY when a viewer-visible other army
        // or a visible uncrossable fortified district explains occupancy; otherwise (undetected
        // stealthed enemy army) fall back to GetCommonBattleReinforcementFailureFlag so empty
        // and stealthed-enemy tiles produce mathematically identical true/false outputs.
        private static bool? CanJoinAtVisibleDestination(
            object liveBattle,
            int viewer,
            ulong ownArmyGuid,
            int destination,
            GameSnapshot game,
            MilitaryCompleteState military)
        {
            if (liveBattle == null || viewer < 0 || ownArmyGuid == 0 || destination < 0 ||
                game?.ExplorationMap == null || game.VisibilityMap == null ||
                destination >= game.ExplorationMap.Length || destination >= game.VisibilityMap.Length ||
                !game.IsPositionExploredFor(destination, viewer) || !game.IsPositionVisibleFor(destination, viewer))
                return null;
            try
            {
                var ownSimArmy = SandboxAccess.TryGetSimulationEntity(ownArmyGuid);
                if (!IsArmyInstance(ownSimArmy) || !(PiArmyEmpireIndex?.GetValue(ownSimArmy, null) is int owner) || owner != viewer)
                    return null;
                var deptType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DepartmentOfBattles");
                var method = deptType == null ? null : AccessTools.Method(deptType, "GetBattleReinforcementFailureFlag",
                    new[] { liveBattle.GetType(), ArmySimType, typeof(WorldPosition) });
                if (method == null || !method.IsStatic) return null;
                var destinationPos = new WorldPosition(destination);
                if (!destinationPos.IsWorldPositionValid()) return null;
                object rawFlag = method.Invoke(null, new object[] { liveBattle, ownSimArmy, destinationPos });
                if (rawFlag == null) return null;
                int flagBits = Convert.ToInt32(rawFlag);
                if (flagBits != BattleReinforcementDtoExtensions.FailureFlagOccupiedPosition)
                    return BattleReinforcementDtoExtensions.ResolveCanJoinAtDestination(flagBits, false, false);

                bool hasVisibleOtherArmy = HasVisibleOtherArmyAtTile(military, ownArmyGuid, destination);
                bool hasVisibleUncrossableFort = !hasVisibleOtherArmy &&
                    HasVisibleUncrossableFortifiedDistrictAtTile(liveBattle, viewer, destinationPos);
                int? commonFlagBits = null;
                if (!hasVisibleOtherArmy && !hasVisibleUncrossableFort)
                {
                    var commonMethod = AccessTools.Method(deptType, "GetCommonBattleReinforcementFailureFlag",
                        new[] { liveBattle.GetType(), typeof(int), typeof(WorldPosition) });
                    if (commonMethod != null && commonMethod.IsStatic)
                    {
                        object commonRaw = commonMethod.Invoke(null, new object[] { liveBattle, viewer, destinationPos });
                        if (commonRaw != null) commonFlagBits = Convert.ToInt32(commonRaw);
                    }
                }
                return BattleReinforcementDtoExtensions.ResolveCanJoinAtDestination(
                    flagBits, hasVisibleOtherArmy, hasVisibleUncrossableFort, commonFlagBits);
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); return null; }
        }

        private static bool HasVisibleOtherArmyAtTile(MilitaryCompleteState military, ulong ownArmyGuid, int tileIndex)
        {
            if (military == null || tileIndex < 0) return false;
            if (military.OwnArmies != null)
            {
                for (int i = 0; i < military.OwnArmies.Count; i++)
                {
                    var a = military.OwnArmies[i];
                    if (a != null && a.ArmyGuid != ownArmyGuid && a.TileIndex == tileIndex)
                        return true;
                }
            }
            if (military.VisibleForeignArmies != null)
            {
                for (int i = 0; i < military.VisibleForeignArmies.Count; i++)
                {
                    var a = military.VisibleForeignArmies[i];
                    if (a != null && a.TileIndex == tileIndex)
                        return true;
                }
            }
            return false;
        }

        private static bool HasVisibleUncrossableFortifiedDistrictAtTile(object liveBattle, int viewer, WorldPosition destinationPos)
        {
            try
            {
                var arena = AccessTools.Field(liveBattle.GetType(), "Arena")?.GetValue(liveBattle);
                if (arena == null) return false;
                var getTile = AccessTools.Method(arena.GetType(), "GetTileAtPosition", new[] { typeof(WorldPosition) });
                var tile = getTile?.Invoke(arena, new object[] { destinationPos });
                if (tile == null) return false;
                var battleDistrict = AccessTools.Field(tile.GetType(), "DistrictOnTop")?.GetValue(tile);
                if (battleDistrict == null) return false;
                var simDistrict = AccessTools.Field(battleDistrict.GetType(), "SimulationEntity")?.GetValue(battleDistrict);
                if (simDistrict == null) return false;
                if (!(AccessTools.Field(simDistrict.GetType(), "IsFortified")?.GetValue(simDistrict) is bool isFortified) || !isFortified)
                    return false;
                var districtEmpire = AccessTools.Property(simDistrict.GetType(), "Empire")?.GetValue(simDistrict, null);
                var majorType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.MajorEmpire");
                if (districtEmpire == null || majorType == null || !majorType.IsInstanceOfType(districtEmpire))
                    return true;
                var foreignAffairs = AccessTools.Field(majorType, "DepartmentOfForeignAffairs")?.GetValue(districtEmpire);
                var crossMethod = foreignAffairs == null
                    ? null
                    : AccessTools.Method(foreignAffairs.GetType(), "HasCrossCityAbilityWithMe", new[] { typeof(int) });
                if (crossMethod == null || crossMethod.IsStatic) return false;
                return crossMethod.Invoke(foreignAffairs, new object[] { viewer }) is bool canCross && !canCross;
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); return false; }
        }

        private static class AllyReinforceL1
        {
            internal static readonly Type BattleType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Battle");
            internal static readonly Type BattleGroupType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.BattleGroup");
            internal static readonly Type EmpireType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Empire");
            internal static readonly Type MajorEmpireType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.MajorEmpire");
            internal static readonly Type ForeignAffairsType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DepartmentOfForeignAffairs");
            internal static readonly FieldInfo FiBattleGuid = BattleType != null ? AccessTools.Field(BattleType, "GUID") : null;
            internal static readonly FieldInfo FiBattleIsAmbush = BattleType != null ? AccessTools.Field(BattleType, "IsAmbush") : null;
            internal static readonly FieldInfo FiBattleAttackerGroup = BattleType != null ? AccessTools.Field(BattleType, "AttackerGroup") : null;
            internal static readonly FieldInfo FiBattleDefenderGroup = BattleType != null ? AccessTools.Field(BattleType, "DefenderGroup") : null;
            internal static readonly FieldInfo FiBattlePotentialThirdParty = BattleType != null ? AccessTools.Field(BattleType, "potentialThirdPartyReinforcement") : null;
            internal static readonly FieldInfo FiGroupLeaderEmpireIndex = BattleGroupType != null ? AccessTools.Field(BattleGroupType, "LeaderEmpireIndex") : null;
            internal static readonly FieldInfo FiGroupOriginPosition = BattleGroupType != null ? AccessTools.Field(BattleGroupType, "OriginPosition") : null;
            internal static readonly FieldInfo FiMajorForeignAffairs = MajorEmpireType != null ? AccessTools.Field(MajorEmpireType, "DepartmentOfForeignAffairs") : null;
            internal static readonly MethodInfo MiHasJoinBattleAbility = ForeignAffairsType != null && EmpireType != null
                ? AccessTools.Method(ForeignAffairsType, "HasJoinBattleAbility", new[] { EmpireType }) : null;
            internal static bool Ready =>
                FiBattleGuid != null && FiBattleIsAmbush != null && FiBattleAttackerGroup != null &&
                FiBattleDefenderGroup != null && FiBattlePotentialThirdParty != null &&
                FiGroupLeaderEmpireIndex != null && FiGroupOriginPosition != null &&
                FiMajorForeignAffairs != null && MiHasJoinBattleAbility != null;
        }

        private static bool HasNativeThirdPartyReinforcementAuthorization(object liveBattle, int viewer, int alliedLeader)
        {
            if (liveBattle == null || viewer < 0 || alliedLeader < 0) return false;
            try
            {
                if (AllyReinforceL1.FiBattleGuid.GetValue(liveBattle) is SimulationEntityGUID rawGuid)
                {
                    ulong battleGuid = (ulong)rawGuid;
                    if (battleGuid != 0UL)
                    {
                        IList notifications = SandboxAccess.GetEmpireNotificationsList(viewer);
                        if (notifications != null)
                        {
                            for (int i = 0; i < notifications.Count; i++)
                            {
                                if (notifications[i] is Notification<ThirdPartyReinforcementOpportunityNotificationData> opp &&
                                    (opp.NotificationFlags & NotificationFlags.Obsolete) == 0 &&
                                    (ulong)opp.Data.BattleGUID == battleGuid &&
                                    opp.Data.AlliedEmpireIndex == alliedLeader)
                                    return true;
                            }
                        }
                    }
                }

                if (AllyReinforceL1.FiBattlePotentialThirdParty.GetValue(liveBattle) is IList potentialArmies)
                {
                    for (int i = 0; i < potentialArmies.Count; i++)
                    {
                        object army = potentialArmies[i];
                        if (army != null && IsArmyInstance(army) &&
                            PiArmyEmpireIndex?.GetValue(army, null) is int armyOwner &&
                            armyOwner == viewer)
                            return true;
                    }
                }
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); return false; }
            return false;
        }

        private static bool IsBattleOriginVisibleToViewer(object group, GameSnapshot game, int viewer)
        {
            if (group == null || game?.ExplorationMap == null || game.VisibilityMap == null) return false;
            if (!(AllyReinforceL1.FiGroupOriginPosition.GetValue(group) is WorldPosition pos) || !pos.IsWorldPositionValid())
                return false;
            int tile = pos.ToTileIndex();
            return tile >= 0 && tile < game.ExplorationMap.Length && tile < game.VisibilityMap.Length &&
                game.IsPositionExploredFor(tile, viewer) && game.IsPositionVisibleFor(tile, viewer);
        }

        // Matches native Battle.CanArmyJoinGroup + GetBattleReinforcementFailureFlag + FoW fairness:
        // non-ambush, already-visible battle where this non-contender major empire has
        // HasJoinBattleAbility with strictly one group leader (XOR; native returns 256 if both),
        // AND either (a) the allied leader's own group origin tile is live-visible to the viewer,
        // or (b) the viewer already received a native ThirdPartyReinforcementOpportunity notification
        // for that battle or has an own qualifying army in Battle.potentialThirdPartyReinforcement.
        internal static bool CanAllyReinforceVisibleBattle(
            object liveBattle, GameSnapshot game, int viewer, out string alliedGroupRole)
        {
            alliedGroupRole = null;
            if (liveBattle == null || game?.ExplorationMap == null || game.VisibilityMap == null ||
                viewer < 0 || !AllyReinforceL1.Ready || HasContender(liveBattle, viewer))
                return false;
            try
            {
                if (!(AllyReinforceL1.FiBattleIsAmbush.GetValue(liveBattle) is bool isAmbush) || isAmbush)
                    return false;
                object attGroup = AllyReinforceL1.FiBattleAttackerGroup.GetValue(liveBattle);
                object defGroup = AllyReinforceL1.FiBattleDefenderGroup.GetValue(liveBattle);
                if (attGroup == null || defGroup == null) return false;
                if (!(AllyReinforceL1.FiGroupLeaderEmpireIndex.GetValue(attGroup) is int attLeader) ||
                    !(AllyReinforceL1.FiGroupLeaderEmpireIndex.GetValue(defGroup) is int defLeader))
                    return false;
                if (attLeader == viewer || defLeader == viewer) return false;
                bool attOriginVisible = IsBattleOriginVisibleToViewer(attGroup, game, viewer);
                bool defOriginVisible = IsBattleOriginVisibleToViewer(defGroup, game, viewer);
                if (!attOriginVisible && !defOriginVisible)
                    return false;
                object viewerMajor = SandboxAccess.TryGetSimMajorEmpire(viewer);
                if (viewerMajor == null) return false;
                object foreignAffairs = AllyReinforceL1.FiMajorForeignAffairs.GetValue(viewerMajor);
                if (foreignAffairs == null) return false;
                bool CanJoinLeader(int leaderIdx)
                {
                    if (leaderIdx < 0) return false;
                    object leaderMajor = SandboxAccess.TryGetSimMajorEmpire(leaderIdx);
                    if (leaderMajor == null) return false;
                    return AllyReinforceL1.MiHasJoinBattleAbility.Invoke(foreignAffairs, new[] { leaderMajor }) is bool ok && ok;
                }
                bool canJoinAtt = CanJoinLeader(attLeader);
                bool canJoinDef = CanJoinLeader(defLeader);
                if (canJoinAtt == canJoinDef) return false;

                bool alliedOriginVisible = canJoinAtt ? attOriginVisible : defOriginVisible;
                int alliedLeader = canJoinAtt ? attLeader : defLeader;
                if (!alliedOriginVisible &&
                    !HasNativeThirdPartyReinforcementAuthorization(liveBattle, viewer, alliedLeader))
                    return false;

                alliedGroupRole = canJoinAtt ? "Attacker" : "Defender";
                return true;
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); return false; }
        }

        internal static List<int> VisibleArenaTilesForAlly(int[] arenaTiles, GameSnapshot game, int viewer)
        {
            var result = new List<int>();
            if (arenaTiles == null || game?.ExplorationMap == null || game.VisibilityMap == null || viewer < 0)
                return result;
            var seen = new HashSet<int>();
            for (int i = 0; i < arenaTiles.Length; i++)
            {
                int tile = arenaTiles[i];
                if (tile < 0 || tile >= game.ExplorationMap.Length || tile >= game.VisibilityMap.Length || !seen.Add(tile))
                    continue;
                if (game.IsPositionExploredFor(tile, viewer) && game.IsPositionVisibleFor(tile, viewer))
                    result.Add(tile);
            }
            result.Sort();
            return result;
        }

        private static void FillBattleReinforcements(BattleCompleteState battle, GameSnapshot game,
            Amplitude.Mercury.Interop.AI.Entities.MajorEmpire me, MilitaryCompleteState military,
            BattleReportL1Snapshot live)
        {
            var turn = battle.ViewerTurn;
            int viewer = me.EmpireIndex;
            if (turn?.EmpireIndex != viewer || turn.BattleState != battle.BattleState ||
                live?.LiveBattle == null || battle.IsFinished) return;
            bool contenderEligible = turn.OwnContenderVerified == true &&
                HasContender(live.LiveBattle, viewer) && TacticalGuard.Participant(battle, viewer);
            bool allyEligible = !contenderEligible &&
                TacticalGuard.AllyReinforcementCandidate(battle, viewer) &&
                CanAllyReinforceVisibleBattle(live.LiveBattle, game, viewer, out string alliedRole) &&
                alliedRole == turn.OwnGroupRole;
            if (!contenderEligible && !allyEligible) return;
            turn.VisibleReinforcementEdges = VisibleEdges(live.LiveBattle, game, viewer, turn.VisibleArenaTiles);
            var seen = new HashSet<ulong>();
            foreach (var own in military.OwnArmies)
            {
                if (own == null || own.OwnerEmpireIndex != viewer || own.NativeBattleIndex >= 0 || own.ViewerBattleSlot >= 0 ||
                    !seen.Add(own.ArmyGuid) || !OnOwnTile(viewer, own.ArmyGuid, own.TileIndex)) continue;
                bool? direct = OwnBattleEligibility.Join(viewer, battle.BattleGuid, own.ArmyGuid);
                ReadCurrentPositionJoinCheck(live.LiveBattle, viewer, own.ArmyGuid, own.TileIndex, game,
                    out bool? posAllowed, out EngineFlags posFailure);
                int? frameStamp = game.SandboxFrame >= 0 ? (int?)game.SandboxFrame : null;
                int destTile = own.GoToDestinationTileIndex is int destination &&
                    turn.VisibleReinforcementEdges?.Contains(destination) == true ? destination : -1;
                battle.Reinforcements.Add(new BattleReinforcementDto
                {
                    ArmyGuid = own.ArmyGuid, EmpireIndex = viewer, TileIndex = own.TileIndex,
                    Role = turn.OwnGroupRole,
                    IsThirdParty = turn.ViewerRole == "Reinforcement" || turn.ViewerRole == TacticalGuard.ViewerRoleAllyReinforcementCandidate,
                    OwnCandidate = true, IsVisibleToViewer = true, CanJoinHere = direct, CanJoin = direct,
                    // F07 / E24: ValidateOrderJoinBattle returns boolean only; never copy PositionJoinFailure onto DirectJoinFailure.
                    DirectJoinFailure = null,
                    OrderCheckFrame = direct.HasValue ? frameStamp : null,
                    PositionJoinAllowed = posAllowed,
                    PositionJoinFailure = posFailure,
                    PositionJoinCheckFrame = posAllowed.HasValue || posFailure != null ? frameStamp : null,
                    DestinationTileIndex = destTile,
                    CanJoinAtDestination = destTile >= 0
                        ? CanJoinAtVisibleDestination(live.LiveBattle, viewer, own.ArmyGuid, destTile, game, military)
                        : null
                });
            }
        }

        // Recheck identity and visibility immediately before dispatch. An optional
        // approach must still be a visible edge. Only the game adjudicates admission.
        internal static bool IsCurrentOwnReinforcement(int viewer, ulong battleGuid, ulong armyGuid, int tile)
        {
            if (viewer < 0 || battleGuid == 0 || armyGuid == 0 || tile < -1) return false;
            try
            {
                var game = AISnapshots.Game;
                var battles = AISnapshots.Battle;
                if (game?.MajorEmpires == null || battles?.Battles == null || battles.BattleCount > battles.Battles.Length ||
                    !BattleRoundReader.TryRead(battleGuid, viewer, out var live) || live.IsFinished != false ||
                    (!HasContender(live.LiveBattle, viewer) && !CanAllyReinforceVisibleBattle(live.LiveBattle, game, viewer, out _)))
                    return false;
                bool current = false;
                for (int i = 0; i < battles.BattleCount; ++i)
                {
                    var row = battles.Battles[i];
                    if ((ulong)row.SimulationEntityGUID != battleGuid) continue;
                    if (current || row.IsFinished || row.State.ToString() != live.BattleState) return false;
                    current = true;
                }
                if (!current) return false;
                foreach (var empire in game.MajorEmpires)
                {
                    if (empire?.EmpireIndex != viewer || empire.Armies == null) continue;
                    foreach (var a in empire.Armies)
                    {
                        if (a == null || a.EmpireIndex != viewer || (ulong)a.SimulationEntityGUID != armyGuid) continue;
                        if (a.BattleIndex >= 0 || !OnOwnTile(viewer, armyGuid, a.TileIndex)) return false;
                        return tile < 0 || VisibleEdges(live.LiveBattle, game, viewer, live.ArenaTileIndices)?.Contains(tile) == true;
                    }
                }
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); return false; }
            return false;
        }
    }
}
