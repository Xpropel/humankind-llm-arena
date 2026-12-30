using System;
using System.Collections.Generic;
using System.Linq;
using Amplitude.Mercury;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Simulation;
using HumankindArena.Contracts;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;

namespace HumankindLLMBridge
{
    internal static partial class OrderExecutor
    {
        // Validate at both the bridge and the model-facing tool. Some UI orders contain only a
        // battle identifier, so accepting a guessed identifier without a viewer check is unsafe.
        private static GameActionResultDto ExecutePlayerBattleOrder(int viewer, int turn, string id, string type,
            string key, Dictionary<string,string> p)
        {
            GameActionResultDto Reject() => Fail(id, type, RefreshBattle);
            ulong guid = RequireUlong(p,"battleGuid");
            if (viewer < 0 || guid == 0) return Reject();
            bool toggle=key=="set_battle_ai_control" || key=="set_battle_auto_deploy";
            bool? enabled=toggle ? RequireBool(p,"enabled") : (bool?)null;
            if (!toggle && p.ContainsKey("enabled"))return Reject();
            bool automated=key=="instant_resolve_battle" || enabled==true;
            if (automated && LlmTurnBarrierController.IsManualBattleSeat(viewer))return Reject();
            var v = SnapshotSyncHook.GetEmpireHumanView(viewer, true, true);
            var b = TacticalGuard.Find(v, guid);
            if (b?.ViewerTurn == null || v.Meta.EmpireIndex != viewer || v.Meta.Turn != turn ||
                b.ViewerTurn.EmpireIndex != viewer || b.ViewerTurn.BattleState != b.BattleState ||
                !TacticalGuard.Participant(b,viewer)) return Reject();
            bool instant=key=="instant_resolve_battle";
            bool confirm=key=="confirm_battle";
            if (instant && (!BattleViewerProjection.InstantPreferenceVisible(b,viewer) ||
                !b.ViewerTurn.PlayerControlEnabled && !v.Meta.IsControlledByHuman))return Reject();
            if (confirm && !b.ViewerTurn.PlayerControlEnabled && !v.Meta.IsControlledByHuman)return Reject();
            bool withdrawal=key=="retreat_battle";
            if (withdrawal && (b.ViewerTurn.CanRetreatNow!=true || !BattleViewerProjection.RetreatVisible(b,viewer)))
                return Reject();
            bool acknowledgement=key=="acknowledge_battle_result";
            if (key=="set_battle_ai_control" && BattlePhase.NativeResultTransition(b.BattleState,b.ViewerTurn))
                return Reject();
            if (acknowledgement && (b.ViewerTurn.OwnContenderVerified!=true ||
                !BattlePhase.OutstandingResult(b.BattleState,b.ViewerTurn)))return Reject();
            if (b.IsFinished && !acknowledgement)return Reject();
            bool reinforcement=TacticalGuard.VerifiedReinforcement(b,viewer);
            // A contender controls only their own inputs. Orders changing siege
            // state or withdrawing an entire group belong to the leaders.
            if (reinforcement && (key=="manage_siege" || key=="battle_surrender" || key=="retreat_battle"))
                return Reject();
            SiegeSummaryDto continuation=null;
            SiegeSummaryDto cityAssault=null;
            bool cityAssaultSortie=false;
            var entity = new SimulationEntityGUID(guid);
            bool Current()
            {
                if (AISnapshots.Game?.Turn != turn || v.Meta.GameId!=SandboxAccess.GameId ||
                    !SnapshotSyncHook.MatchesLoad(v.Meta.LoadId) ||
                    !BattleReportL1Reader.TryRead(guid, viewer, out var facts, false) || facts.ViewerTurn == null ||
                    facts.ViewerTurn.EmpireIndex != viewer || facts.ViewerTurn.BattleState != b.BattleState ||
                    !BattlePhase.MatchesRound(b.BattleState, facts.CurrentRound, b.CurrentRound) ||
                    withdrawal && (facts.ViewerTurn.OwnContenderVerified!=true ||
                        !BattleReportL1Reader.CurrentRetreatWindow(b,facts.LiveBattle,viewer)) ||
                    key=="set_battle_ai_control" && BattlePhase.NativeResultTransition(b.BattleState,facts.ViewerTurn) ||
                    key == "manage_siege" && facts.ViewerTurn.WantsToContinueSiege != b.ViewerTurn.WantsToContinueSiege ||
                    facts.ViewerTurn.CurrentTurn != b.ViewerTurn.CurrentTurn) return false;
                if (automated && LlmTurnBarrierController.IsManualBattleSeat(viewer))return false;
                OwnBattleEligibility.PopulateSingleDispatchButton(viewer, guid, key, continuation != null, facts.ViewerTurn);
                if (acknowledgement && (facts.ViewerTurn.OwnContenderVerified!=true ||
                        !BattlePhase.OutstandingResult(b.BattleState,facts.ViewerTurn) ||
                        facts.ViewerTurn.NativeResultPresentationActive!=b.ViewerTurn.NativeResultPresentationActive)) return false;
                if (instant && (!BattleRoundReader.InstantPreferenceAllowed(facts.LiveBattle,guid) ||
                    !BattleViewerProjection.CurrentInstantPreference(b,viewer,facts.ViewerTurn,
                        facts.ReportAvailable,facts.CanHumanInstantResolve,
                        v.Meta.IsControlledByHuman && SandboxAccess.RequiresAnimationReceipt(viewer))))return false;
                if (confirm && !facts.ViewerTurn.PlayerControlEnabled && !v.Meta.IsControlledByHuman)return false;
                if (continuation!=null && !TacticalGuard.CurrentContinuation(continuation,b,viewer,facts.ViewerTurn,
                    CompleteHumanStateExtractor.LiveSiegeWaiting(continuation,facts.LiveBattle,viewer)))return false;
                if (cityAssault!=null &&
                    (!facts.ReportAvailable ||
                     facts.SimulationBattleState!=BattlePhase.StateSiege ||
                     facts.AttackerEmpireIndex!=b.AttackerEmpireIndex ||
                     facts.DefenderEmpireIndex!=b.DefenderEmpireIndex ||
                     (cityAssaultSortie ? facts.DefenderEmpireIndex!=viewer : facts.AttackerEmpireIndex!=viewer) ||
                     (cityAssaultSortie ? b.DefenderEmpireIndex!=viewer : b.AttackerEmpireIndex!=viewer) ||
                     CompleteHumanStateExtractor.LiveSiegeLaunchAllowed(cityAssault,facts.LiveBattle,viewer,cityAssaultSortie)!=true))
                    return false;
                var snap = AISnapshots.Battle;
                if (snap?.Battles == null || snap.BattleCount > snap.Battles.Length) return false;
                for (int i = 0; i < snap.BattleCount; ++i)
                {
                    var row = snap.Battles[i];
                    if (row.SimulationEntityGUID!=guid)continue;
                    if (row.State.ToString()!=b.BattleState || row.IsFinished && !acknowledgement ||
                        b.AttackerEmpireIndex>=0 && row.AttackerEmpireIndex!=b.AttackerEmpireIndex ||
                        b.DefenderEmpireIndex>=0 && row.DefenderEmpireIndex!=b.DefenderEmpireIndex)return false;
                    if (!reinforcement)return row.Participates(viewer);
                    // Battle.Participates only recognises the two leaders. Both
                    // the live contender and original group must still match.
                    return !row.Participates(viewer) && facts.ViewerTurn.EmpireIndex==viewer &&
                        facts.ViewerTurn.OwnContenderVerified==true &&
                        facts.ViewerTurn.OwnGroupRole==b.ViewerTurn.OwnGroupRole;
                }
                return false;
            }
            GameActionResultDto Send(Order order) => PostAndWaitOrder(viewer, id, type, order, stillCurrent: () => CityRead.Locked(Current));

            if (key == "manage_siege" || key == "battle_surrender")
            {
                string choice = key == "manage_siege" ? RequireString(p,"decision").ToLowerInvariant() : "surrender";
                // Never accept caller-supplied coordinates, direction, or role for a siege assault/sortie.
                var forbiddenKeys = p.Keys
                    .Where(k =>
                        string.Equals(k, "assaultPosition", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(k, "assaultDirection", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(k, "assaultRole", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(k, "tileIndex", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(k, "x", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(k, "y", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(k => k, StringComparer.OrdinalIgnoreCase)
                    .ToArray();
                if (forbiddenKeys.Length > 0)
                    return Fail(id, type,
                        "Forbidden parameter(s) for " + key + ": " + string.Join(", ", forbiddenKeys) +
                        ". Siege assault/sortie coordinates, direction, and role are resolved server-side.");
                var candidates = v.Military.ActiveSieges?.Where(s => s?.BattleGuid == guid).Take(2).ToArray();
                if (candidates?.Length != 1 || TacticalGuard.SiegeRole(candidates[0], b, viewer) == null) return Reject();
                // Closing the panel emits an order only during the first
                // besieger-action window. Waiting later is passive.
                bool defending=b.DefenderEmpireIndex==viewer;
                bool attacking=b.AttackerEmpireIndex==viewer;
                var siege = candidates[0];
                if (choice=="continue")
                {
                    if (!TacticalGuard.CanSubmitContinuation(siege,b,viewer))return Reject();
                    continuation=siege;
                }
                if (choice == "sortie" && (!defending || siege.CanLaunchSortie != true) ||
                    choice == "surrender" && (!defending || b.ViewerTurn.CanSurrenderNow != true) ||
                    choice == "abandon" && (defending || !attacking || b.ViewerTurn.CanAbandonSiegeNow != true) ||
                    choice == "assault" && (defending || !attacking || siege.CanLaunchAssault != true)) return Reject();
                if (choice == "assault" || choice == "sortie")
                {
                    cityAssault = siege;
                    cityAssaultSortie = choice == "sortie";
                }
                switch (choice)
                {
                    case "continue": return Send(new OrderBattleContinueSiege { BattleGUID = entity, EmpireIndex = viewer });
                    case "abandon": return Send(new OrderBattleAbandonSiege { BattleGUID = entity, EmpireIndex = viewer });
                    case "surrender": return Send(new OrderBattleSurrender { BattleGUID = entity, EmpireIndex = viewer });
                    case "assault":
                    case "sortie":
                        // A siege button chooses a side, not an arbitrary cell. The engine can
                        // require the original engagement anchors even when one is now in fog.
                        // Resolve them internally. No position from this lookup is sent to a player.
                        // Real IL: DepartmentOfBattles.ValidateOrderBattleLaunchCityAssault checks
                        // CanEmpireLaunchSortie only for AssaultRole==Defender; Attacker assault skips
                        // both AttackerEmpireIndex and CanEmpireLaunchAssault checks, so Current() enforces both.
                        OrderBattleLaunchCityAssault launch = null;
                        if (!MainThreadWork.TryRun(() => CityRead.Locked(() =>
                        {
                            if (!Current() || !BattleReportL1Reader.TryRead(guid, viewer, out var live) ||
                                !live.ReportAvailable || live.SimulationBattleState != BattlePhase.StateSiege ||
                                live.AttackerEmpireIndex != b.AttackerEmpireIndex ||
                                live.DefenderEmpireIndex != b.DefenderEmpireIndex ||
                                (cityAssaultSortie ? live.DefenderEmpireIndex != viewer : live.AttackerEmpireIndex != viewer) ||
                                live.AttackerTileIndex < 0 || live.DefenderTileIndex < 0 ||
                                live.AttackerTileIndex == live.DefenderTileIndex) return false;
                            var world = AISnapshots.World;
                            if (world?.Tiles == null || live.AttackerTileIndex >= world.Tiles.Length ||
                                live.DefenderTileIndex >= world.Tiles.Length) return false;
                            var attacker = world.Tiles[live.AttackerTileIndex].WorldPosition;
                            var defender = world.Tiles[live.DefenderTileIndex].WorldPosition;
                            if (!attacker.IsWorldPositionValid() || !defender.IsWorldPositionValid() ||
                                attacker.ToTileIndex() != live.AttackerTileIndex ||
                                defender.ToTileIndex() != live.DefenderTileIndex) return false;
                            bool sortie = choice == "sortie";
                            var origin = sortie ? defender : attacker;
                            var position = sortie ? attacker : defender;
                            launch = new OrderBattleLaunchCityAssault
                            {
                                BattleGUID = entity, AssaultPosition = position,
                                AssaultDirection = origin.GetDirectionToNeighbour(position),
                                AssaultRole = sortie ? BattleGroupRoleType.Defender : BattleGroupRoleType.Attacker
                            };
                            return true;
                        }), DefaultOrderTimeoutMs, out _) || launch == null) return Reject();
                        return Send(launch);
                    default: return Reject();
                }
            }

            switch (key)
            {
                case "confirm_battle":
                    return Send(new OrderBattleConfirmation(entity, viewer));
                case "instant_resolve_battle":
                    return Send(new OrderBattleSetInstantResolve(entity, viewer));
                case "retreat_battle":
                    return Send(new OrderBattleRetreat { BattleGUID=entity,EmpireIndex=viewer });
                case "acknowledge_battle_result":
                {
                    var ackRes = Send(new OrderBattleResultAcknowledge(entity, viewer));
                    if (ackRes != null && ackRes.Succeeded && !ackRes.IsTimeout && ackRes.PostOrderResponse == "Valid")
                        ZeroRenderBattleAckShim.RecordOrder137Initiator(guid, viewer, "PlayerTool", id);
                    return ackRes;
                }
                case "set_battle_ai_control":
                    return Send(new OrderBattleSetForcedAIControl(entity,viewer,enabled.Value));
                case "set_battle_auto_deploy":
                    return Send(new OrderBattleSetAutoDeploy(entity,viewer,enabled.Value));
                default: return Reject();
            }
        }
    }
}
