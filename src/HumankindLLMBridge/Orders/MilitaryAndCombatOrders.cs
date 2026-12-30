using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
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
using Stopwatch = System.Diagnostics.Stopwatch;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;
using UISnapshots = Amplitude.Mercury.Interop.Snapshots;
using AIEmpire = Amplitude.Mercury.Interop.AI.Entities.MajorEmpire;
using AIArmy = Amplitude.Mercury.Interop.AI.Entities.Army;

namespace HumankindLLMBridge
{
    internal static partial class OrderExecutor
    {

        // Called only by an already-dispatched game-thread check. Rebind the
        // exact formation to its live owner and source without waiting for a snapshot.
        private static bool CurrentMilitaryActor(int viewer,ulong id,int origin) =>
            CompleteHumanStateExtractor.TryOwnCollection(viewer,id,origin,false,out _);

        // A delayed cancel on a toggle must never start an action on another tile.
        private static bool AnnexStillCurrent(int empire,ulong id,int turn,Dictionary<string,string> p,bool stopOnly)
        {
            if(AISnapshots.Game?.Turn!=turn || !p.TryGetValue("expectedState",out var state) ||
                !p.TryGetValue("expectedOrigin",out var raw) || !int.TryParse(raw,out int at) || at<0 ||
                p.TryGetValue("tileIndex",out var selected) && (!int.TryParse(selected,out int target) || target!=at))
                return false;
            var own=FindOwnArmy(empire,id);
            return own!=null && own.EmpireIndex==empire && own.TileIndex==at && own.State.ToString()==state &&
                (!stopOnly || own.State==ArmyState.StealingTerritory) && SandboxAccess.SameAnnexArmy(empire,id,at,state);
        }

        private static GameActionResultDto TryDispatchMilitaryAndCombat(
            int empireIndex, int currentTurn, string actionId, string actionType, string key,
            Dictionary<string, string> p, ref bool isSimOrder)
        {
            switch (key)
            {
                // =========================================================================
                // Family 4: World-Map Military Movement & Army Management
                // =========================================================================
                case "change_army_awake_state":
                    return SetArmyAwakeState(empireIndex,currentTurn,actionId,actionType,p);
                case "further_actions":
                    return ContinueArmyRoutes(empireIndex,currentTurn,actionId,actionType,p);
                case "army_cursor_order":
                    return SubmitArmyCursor(empireIndex,currentTurn,actionId,actionType,p);
                case "move_army":
                {
                    ulong armyGuid = RequireUlong(p, "armyGuid");
                    int targetTile = ResolveRequiredTileIndex(p);
                    var army = FindOwnArmy(empireIndex, armyGuid);
                    if (army==null)return Fail(actionId,actionType,"Select your current army.");
                    int origin=army.TileIndex;
                    var options=OrderRouteOptions(p);
                    if (!TryOrderPath(empireIndex,army,targetTile,p,out var path,out var error,options))
                        return PathUnavailable(actionId,actionType,error);
                    var order = new OrderGoTo(new SimulationEntityGUID(armyGuid),ref path);
                    var moveRes = PostAndWaitOrder(empireIndex,actionId,actionType,order,
                        stillCurrent:()=>MoveSelectionCurrent(empireIndex,armyGuid,origin,targetTile,options));
                    if (options != null && options.AcceptFriendlyAtDestination == true &&
                        moveRes != null && !moveRes.Succeeded &&
                        string.Equals(moveRes.OrderResponse, "Invalid", StringComparison.OrdinalIgnoreCase))
                    {
                        const string note = " [OrderGoTo Note: acceptFriendlyAtDestination=true only affects A* pathfinding; native OrderGoTo.ValidateDestination rejects any army occupying the destination tile (checked before District/Settlement). Use army_transfer(op=\"merge\") to merge or target an adjacent open hex.]";
                        moveRes.Message = string.IsNullOrEmpty(moveRes.Message) ? note.TrimStart() : moveRes.Message + note;
                    }
                    return moveRes;
                }

                case "toggle_auto_explore":
                {
                    ulong armyGuid = RequireUlong(p, "armyGuid");
                    bool enabled=RequireBool(p,"enabled");
                    var source=FindOwnArmy(empireIndex,armyGuid);
                    if (source==null)return Fail(actionId,actionType,"Select an owned army.");
                    int origin=source.TileIndex;
                    var order = new OrderToggleAutoExplore
                    {
                        EntityGUID = new SimulationEntityGUID(armyGuid),
                        AutoExplore = enabled
                    };
                    return PostAndWaitOrder(empireIndex,actionId,actionType,order,
                        stillCurrent:()=>CurrentMilitaryActor(empireIndex,armyGuid,origin));
                }

                case "cancel_army_movement":
                {
                    ulong armyGuid = RequireUlong(p, "armyGuid");
                    var check=ReviewArmyRoutes(empireIndex,currentTurn,new[]{armyGuid},null,out bool busy);
                    if(check==null)return NoPost(actionId,actionType,
                        busy ? "SnapshotBusy" : "SelectionUnconfirmed");
                    return PostAndWaitOrder(empireIndex,actionId,actionType,
                        new OrderCancelArmyMovement(new SimulationEntityGUID(armyGuid)),
                        stillCurrent:check);
                }

                case "cancel_army_action":
                {
                    ulong armyGuid=RequireUlong(p,"armyGuid");
                    if (p.ContainsKey("actionDefinitionName") || p.ContainsKey("stop") ||
                        !AnnexStillCurrent(empireIndex,armyGuid,currentTurn,p,true))
                        return Fail(actionId,actionType,"No matching active annexation.");
                    int origin=RequireInt(p,"expectedOrigin");
                    return PostAndWaitOrder(empireIndex,actionId,actionType,
                        new OrderToggleArmyStealTerritoryAction(new SimulationEntityGUID(armyGuid)),
                        stillCurrent:()=>CurrentMilitaryActor(empireIndex,armyGuid,origin) &&
                            AnnexStillCurrent(empireIndex,armyGuid,currentTurn,p,true));
                }

                case "ransack_tile":
                {
                    ulong armyGuid = RequireUlong(p, "armyGuid");
                    int tileIdx=ResolveRequiredTileIndex(p);
                    bool stop = RequireBool(p,"stop");
                    var source=FindOwnArmy(empireIndex,armyGuid);
                    if (source==null)return Fail(actionId,actionType,"Select an owned army.");
                    int origin=source.TileIndex;
                    if (!CityRead.Locked(() =>
                    {
                        var gameSnap = AISnapshots.Game;
                        return tileIdx >= 0 && gameSnap != null &&
                            gameSnap.ExplorationMap != null && tileIdx < gameSnap.ExplorationMap.Length &&
                            gameSnap.VisibilityMap != null && tileIdx < gameSnap.VisibilityMap.Length &&
                            gameSnap.IsPositionExploredFor(tileIdx, empireIndex) &&
                            gameSnap.IsPositionVisibleFor(tileIdx, empireIndex);
                    }))
                        return Fail(actionId, actionType, "Select a currently visible tile to ransack.");
                    return PostAndWaitOrder(empireIndex,actionId,actionType,
                        new OrderRansack(new SimulationEntityGUID(armyGuid),tileIdx,stop),
                        stillCurrent:()=>CurrentMilitaryActor(empireIndex,armyGuid,origin) &&
                            CityRead.Locked(() =>
                            {
                                var gameSnap = AISnapshots.Game;
                                return tileIdx >= 0 && gameSnap != null &&
                                    gameSnap.ExplorationMap != null && tileIdx < gameSnap.ExplorationMap.Length &&
                                    gameSnap.VisibilityMap != null && tileIdx < gameSnap.VisibilityMap.Length &&
                                    gameSnap.IsPositionExploredFor(tileIdx, empireIndex) &&
                                    gameSnap.IsPositionVisibleFor(tileIdx, empireIndex);
                            }));
                }

                case "split_army":
                {
                    ulong armyGuid = RequireUlong(p, "armyGuid");
                    int tileIdx = ResolveRequiredTileIndex(p);
                    var unitGuids = ParseGuidList(RequireString(p, "unitGuids"));
                    var source=FindOwnArmy(empireIndex,armyGuid);
                    if (source==null)return Fail(actionId,actionType,"Select an owned army.");
                    int origin=source.TileIndex;
                    return PostAndWaitOrder(empireIndex,actionId,actionType,
                        new OrderSplitArmy(new SimulationEntityGUID(armyGuid),new WorldPosition(tileIdx),unitGuids),
                        stillCurrent:()=>CompleteHumanStateExtractor.SameArmySelection(empireIndex,armyGuid,origin,unitGuids));
                }

                case "transfer_units":
                {
                    ulong srcGuid = RequireUlong(p, "sourceArmyGuid");
                    ulong dstGuid = RequireUlong(p, "targetArmyGuid");
                    var unitGuids = ParseGuidList(RequireString(p, "unitGuids"));
                    var source=FindOwnArmy(empireIndex,srcGuid);
                    var destination=FindOwnArmy(empireIndex,dstGuid);
                    if (source==null || destination==null || srcGuid==dstGuid)
                        return Fail(actionId,actionType,"Select distinct owned armies.");
                    int origin=source.TileIndex,other=destination.TileIndex;
                    return PostAndWaitOrder(empireIndex,actionId,actionType,
                        new OrderTransferUnits(new SimulationEntityGUID(srcGuid),new SimulationEntityGUID(dstGuid),unitGuids),
                        stillCurrent:()=>CompleteHumanStateExtractor.SameArmySelection(empireIndex,srcGuid,origin,unitGuids) &&
                            CurrentMilitaryActor(empireIndex,dstGuid,other));
                }

                case "upgrade_units":
                {
                    ulong entityGuid=RequireUlong(p,"entityGuid");
                    var source=FindOwnArmy(empireIndex,entityGuid);
                    bool isSquadron=false;
                    int originalTile=-1;
                    if (source!=null)
                    {
                        originalTile=source.TileIndex;
                    }
                    else
                    {
                        int sqTile=-1;
                        bool foundSq=false;
                        if (MainThreadWork.TryRun(()=>foundSq=CityRead.Locked(()=>CompleteHumanStateExtractor.TryResolveOwnSquadronTile(empireIndex,entityGuid,out sqTile)),DefaultOrderTimeoutMs,out _) && foundSq)
                        {
                            isSquadron=true;
                            originalTile=sqTile;
                        }
                        else
                        {
                            return Fail(actionId,actionType,"Select an own army or squadron.");
                        }
                    }
                    var unitGuids=ParseGuidList(RequireString(p,"unitGuids"));
                    var upgradeNames=ParseStaticStringList(RequireString(p,"upgradeNames"));
                    if (unitGuids.Length!=upgradeNames.Length)
                        throw new PlayerInputError("Supply one upgrade definition per selected unit in the same order.");
                    var order = new OrderUpgradeUnits
                    {
                        EntityGUID = new SimulationEntityGUID(entityGuid),
                        UnitGUIDs = unitGuids,
                        UpgradeNames = upgradeNames
                    };
                    return PostAndWaitOrder(empireIndex, actionId, actionType, order,
                        stillCurrent:()=>CompleteHumanStateExtractor.SameArmySelection(empireIndex,entityGuid,originalTile,unitGuids,upgradeNames,isSquadron));
                }

                case "heal_units":
                {
                    ulong entityGuid=RequireUlong(p,"entityGuid");
                    var source=FindOwnArmy(empireIndex,entityGuid);
                    bool isSquadron=false;
                    int originalTile=-1;
                    if (source!=null)
                    {
                        originalTile=source.TileIndex;
                    }
                    else
                    {
                        int sqTile=-1;
                        bool foundSq=false;
                        if (MainThreadWork.TryRun(()=>foundSq=CityRead.Locked(()=>CompleteHumanStateExtractor.TryResolveOwnSquadronTile(empireIndex,entityGuid,out sqTile)),DefaultOrderTimeoutMs,out _) && foundSq)
                        {
                            isSquadron=true;
                            originalTile=sqTile;
                        }
                        else
                        {
                            return Fail(actionId,actionType,"Select an own army or squadron.");
                        }
                    }
                    var unitGuids=ParseGuidList(RequireString(p,"unitGuids"));
                    var order = new OrderHealUnits
                    {
                        EntityGUID = new SimulationEntityGUID(entityGuid),
                        UnitGUIDs = unitGuids
                    };
                    return PostAndWaitOrder(empireIndex,actionId,actionType,order,
                        stillCurrent:()=>CompleteHumanStateExtractor.SameArmySelection(empireIndex,entityGuid,originalTile,unitGuids,null,isSquadron));
                }

                case "disband_army":
                    return Fail(actionId,actionType,"Select explicit unit IDs for disband_units.");

                case "disband_units":
                {
                    ulong entityGuid=RequireUlong(p,"entityGuid");
                    var source=FindOwnArmy(empireIndex,entityGuid);
                    if (source==null)return Fail(actionId,actionType,"Select an own army.");
                    int originalTile=source.TileIndex;
                    var unitGuids = ParseGuidList(RequireString(p, "unitGuids"));
                    return PostDisband(empireIndex,currentTurn,actionId,actionType,originalTile,
                        new OrderDisbandUnits(new SimulationEntityGUID(entityGuid), unitGuids),
                        stillCurrent:()=>CompleteHumanStateExtractor.SameArmySelection(empireIndex,entityGuid,originalTile,unitGuids));
                }

                case "cut_forest":
                case "goto_and_cut_forest":
                {
                    ulong armyGuid=RequireUlong(p,"armyGuid");
                    int targetTile=ResolveRequiredTileIndex(p);
                    var army=FindOwnArmy(empireIndex,armyGuid);
                    if (army==null)return Fail(actionId,actionType,"Select an owned army.");
                    int origin=army.TileIndex;
                    Order order;
                    if (key=="goto_and_cut_forest")
                    {
                        StrictInput.Forbid(p,"stop");
                        if (!TryOrderPath(empireIndex,army,targetTile,p,out var path,out var err))return PathUnavailable(actionId,actionType,err);
                        order=new OrderGoToAndCutForest(new SimulationEntityGUID(armyGuid),ref path);
                    }
                    else
                    {
                        StrictInput.ForbidRoute(p);
                        if (targetTile!=origin)throw new PlayerInputError("Select the current tile, or an explicit move order.");
                        order=new OrderCutForest { ArmyGUID=new SimulationEntityGUID(armyGuid), StopAction=RequireBool(p,"stop") };
                    }
                    return PostAndWaitOrder(empireIndex,actionId,actionType,order,
                        stillCurrent:()=>CurrentMilitaryActor(empireIndex,armyGuid,origin));
                }

                case "use_settler_ability":
                case "goto_and_use_settler_ability":
                {
                    ulong armyGuid=RequireUlong(p,"armyGuid");
                    ulong unitGuid=RequireUlong(p,"unitGuid");
                    int targetTile=ResolveRequiredTileIndex(p);
                    var army=FindOwnArmy(empireIndex,armyGuid);
                    if (army?.Units==null)return Fail(actionId,actionType,"Select an owned army.");
                    int origin=army.TileIndex;
                    bool Current()
                    {
                        return CompleteHumanStateExtractor.TryOwnCollection(empireIndex,armyGuid,origin,false,out var members) &&
                            members.ContainsKey(unitGuid);
                    }
                    Order order;
                    if (key=="goto_and_use_settler_ability")
                    {
                        if (!TryOrderPath(empireIndex,army,targetTile,p,out var path,out var err))return PathUnavailable(actionId,actionType,err);
                        order=new OrderGoToAndUseSettlerAbility(new SimulationEntityGUID(armyGuid),ref path,new SimulationEntityGUID(unitGuid));
                    }
                    else
                    {
                        StrictInput.ForbidRoute(p);
                        if (origin!=targetTile)throw new PlayerInputError("Select the current tile, or an explicit move order.");
                        order=new OrderUseSettlerAbility
                        {
                            ArmyGUID=new SimulationEntityGUID(armyGuid),UnitGUID=new SimulationEntityGUID(unitGuid)
                        };
                    }
                    return PostAndWaitOrder(empireIndex,actionId,actionType,order,stillCurrent:Current);
                }

                case "use_airport":
                {
                    ulong armyGuid = RequireUlong(p, "armyGuid");
                    int destTile = ResolveRequiredTileIndex(p);
                    return SendFieldOrder(empireIndex, currentTurn, actionId, key, p,
                        new OrderUseAirport(new SimulationEntityGUID(armyGuid), destTile));
                }

                case "artillery_strike":
                {
                    ulong armyGuid = RequireUlong(p, "armyGuid");
                    ulong unitGuid = RequireUlong(p, "unitGuid");
                    int targetTile = ResolveRequiredTileIndex(p);
                    var dmgType = DamageActionType.ArtilleryStrike;
                    var res = SendFieldOrder(empireIndex, currentTurn, actionId, key, p,
                        new OrderArtilleryStrike(new SimulationEntityGUID(armyGuid), new SimulationEntityGUID(unitGuid), targetTile, dmgType));
                    return res;
                }

                // =========================================================================
                // Family 4B: Era 5-6 Air Force Squadrons, Missiles & Nuclear Strikes
                // =========================================================================
                case "fly_squadron":
                {
                    ulong sqGuid = RequireUlong(p, "squadronGuid");
                    int destTile = ResolveRequiredTileIndex(p);
                    return SendFieldOrder(empireIndex, currentTurn, actionId, key, p,
                        new OrderFlyTo(new SimulationEntityGUID(sqGuid), new WorldPosition(destTile)));
                }

                case "merge_squadron":
                {
                    ulong sqGuid = RequireUlong(p, "squadronGuid");
                    ulong targetGuid = RequireUlong(p, "targetSquadronGuid");
                    int destTile = ResolveRequiredTileIndex(p);
                    var unitGuids = ParseGuidList(RequireString(p, "unitGuids"));
                    return SendFieldOrder(empireIndex, currentTurn, actionId, key, p,
                        new OrderFlyToAndMerge(new SimulationEntityGUID(sqGuid), new WorldPosition(destTile), new SimulationEntityGUID(targetGuid), unitGuids));
                }

                case "split_squadron":
                {
                    ulong sqGuid = RequireUlong(p, "squadronGuid");
                    int destTile = ResolveRequiredTileIndex(p);
                    var unitGuids = ParseGuidList(RequireString(p, "unitGuids"));
                    return SendFieldOrder(empireIndex, currentTurn, actionId, key, p,
                        new OrderSplitAndFlyTo(new SimulationEntityGUID(sqGuid), new WorldPosition(destTile), unitGuids));
                }

                case "air_strike":
                {
                    ulong sqGuid = RequireUlong(p, "squadronGuid");
                    int targetTile = ResolveRequiredTileIndex(p);
                    var unitGuids = ParseGuidList(RequireString(p, "unitGuids"));
                    var res = SendFieldOrder(empireIndex, currentTurn, actionId, key, p,
                        new OrderCreateAirStrike(new SimulationEntityGUID(sqGuid), targetTile, unitGuids));
                    return res;
                }

                case "toggle_squadron_patrol":
                {
                    ulong sqGuid = RequireUlong(p, "squadronGuid");
                    var unitGuids = ParseGuidList(RequireString(p, "unitGuids"));
                    bool toggle = RequireBool(p,"enabled");
                    return SendFieldOrder(empireIndex, currentTurn, actionId, key, p, new OrderToggleUnitsPatrol
                    {
                        SquadronGUID = new SimulationEntityGUID(sqGuid),
                        UnitGUIDs = unitGuids,
                        ToggleState = toggle
                    });
                }

                case "disband_air_units":
                    return DisbandAirSelection(empireIndex,currentTurn,actionId,actionType,p);

                case "disband_squadron":
                    return Fail(actionId,actionType,"Whole-squadron removal is unavailable.");

                case "missile_strike":
                {
                    ulong sqGuid = RequireUlong(p, "squadronGuid");
                    ulong unitGuid = RequireUlong(p, "unitGuid");
                    int targetTile = ResolveRequiredTileIndex(p);
                    var res = SendFieldOrder(empireIndex, currentTurn, actionId, key, p,
                        new OrderMissileStrike(sqGuid, unitGuid, targetTile));
                    return res;
                }

                case "nuclear_strike":
                {
                    ulong sqGuid = RequireUlong(p, "squadronGuid");
                    ulong unitGuid = RequireUlong(p, "unitGuid");
                    int targetTile = ResolveRequiredTileIndex(p);
                    var res = SendFieldOrder(empireIndex, currentTurn, actionId, key, p,
                        new OrderNuclearStrike(sqGuid, unitGuid, targetTile));
                    return res;
                }

                // =========================================================================
                // Family 4C: Stealth / Spy / Envoy Agent Operations
                // =========================================================================
                case "watch_city":
                {
                    if (ConsulateFacts.Expansion() != true)
                        return Fail(actionId, actionType, "DiplomacyExpansionInactive: watch_city requires DiplomacyExpansionPack (DLC6).");
                    ulong armyGuid = RequireUlong(p, "armyGuid");
                    int targetTile = ResolveRequiredTileIndex(p);
                    bool stop = RequireBool(p,"stop");
                    return SendFieldOrder(empireIndex, currentTurn, actionId, key, p, new OrderWatchCity(new SimulationEntityGUID(armyGuid), targetTile, stop));
                }

                case "manipulate_city":
                {
                    if (ConsulateFacts.Expansion() != true)
                        return Fail(actionId, actionType, "DiplomacyExpansionInactive: manipulate_city requires DiplomacyExpansionPack (DLC6).");
                    ulong armyGuid = RequireUlong(p, "armyGuid");
                    int targetTile = ResolveRequiredTileIndex(p);
                    bool stop = RequireBool(p,"stop");
                    return SendFieldOrder(empireIndex, currentTurn, actionId, key, p, new OrderManipulateCity(new SimulationEntityGUID(armyGuid), targetTile, stop));
                }

                case "disrupt_district":
                {
                    if (ConsulateFacts.Expansion() != true)
                        return Fail(actionId, actionType, "DiplomacyExpansionInactive: disrupt_district requires DiplomacyExpansionPack (DLC6).");
                    ulong armyGuid = RequireUlong(p, "armyGuid");
                    int targetTile = ResolveRequiredTileIndex(p);
                    bool stop = RequireBool(p,"stop");
                    return SendFieldOrder(empireIndex, currentTurn, actionId, key, p, new OrderDisruptDistrict(new SimulationEntityGUID(armyGuid), targetTile, stop));
                }

                case "exploit_district":
                {
                    if (ConsulateFacts.Expansion() != true)
                        return Fail(actionId, actionType, "DiplomacyExpansionInactive: exploit_district requires DiplomacyExpansionPack (DLC6).");
                    ulong armyGuid = RequireUlong(p, "armyGuid");
                    int targetTile = ResolveRequiredTileIndex(p);
                    bool stop = RequireBool(p,"stop");
                    return SendFieldOrder(empireIndex, currentTurn, actionId, key, p, new OrderExploitDistrict(new SimulationEntityGUID(armyGuid), targetTile, stop));
                }

                case "steal_trade":
                {
                    ulong armyGuid = RequireUlong(p, "armyGuid");
                    int targetTile = ResolveRequiredTileIndex(p);
                    bool stop = RequireBool(p,"stop");
                    return SendFieldOrder(empireIndex, currentTurn, actionId, key, p, new OrderStealTrade(new SimulationEntityGUID(armyGuid), targetTile, stop));
                }

                case "track_army":
                {
                    if (ConsulateFacts.Expansion() != true)
                        return Fail(actionId, actionType, "DiplomacyExpansionInactive: track_army requires DiplomacyExpansionPack (DLC6).");
                    ulong armyGuid = RequireUlong(p, "armyGuid");
                    ulong unitGuid = RequireUlong(p, "unitGuid");
                    int targetTile = ResolveRequiredTileIndex(p);
                    return SendFieldOrder(empireIndex, currentTurn, actionId, key, p, new OrderTrackArmy(new SimulationEntityGUID(armyGuid), new SimulationEntityGUID(unitGuid), targetTile));
                }

                case "disorganize_army":
                {
                    if (ConsulateFacts.Expansion() != true)
                        return Fail(actionId, actionType, "DiplomacyExpansionInactive: disorganize_army requires DiplomacyExpansionPack (DLC6).");
                    ulong armyGuid = RequireUlong(p, "armyGuid");
                    ulong unitGuid = RequireUlong(p, "unitGuid");
                    int targetTile = ResolveRequiredTileIndex(p);
                    return SendFieldOrder(empireIndex, currentTurn, actionId, key, p, new OrderDisorganizeArmy(new SimulationEntityGUID(armyGuid), new SimulationEntityGUID(unitGuid), targetTile));
                }

                case "create_army_decoy":
                {
                    if (ConsulateFacts.Expansion() != true)
                        return Fail(actionId, actionType, "DiplomacyExpansionInactive: create_army_decoy requires DiplomacyExpansionPack (DLC6).");
                    ulong armyGuid = RequireUlong(p, "armyGuid");
                    ulong unitGuid = RequireUlong(p, "unitGuid");
                    int targetTile = ResolveRequiredTileIndex(p);
                    return SendFieldOrder(empireIndex, currentTurn, actionId, key, p, new OrderCreateArmyDecoy(new SimulationEntityGUID(armyGuid), new SimulationEntityGUID(unitGuid), targetTile));
                }

                // =========================================================================
                // Family 5: Option A — Commander Combat Delegation
                // =========================================================================
                case "attack_target":
                case "create_battle":
                case "goto_and_create_battle":
                {
                    ulong attacker=RequireUlong(p,"attackerArmyGuid");
                    ulong target=RequireUlong(p,"targetGuid");
                    int? requested=StrictInput.AttackTile(p,target,ResolveOptionalTileIndex(p));
                    var army=FindOwnArmy(empireIndex,attacker);
                    if (army==null)return Fail(actionId,actionType,"NotVisible");
                    int origin=army.TileIndex;
                    string load=SnapshotSyncHook.CacheKey;
                    // FindOwnArmy has released the AI snapshot mutex before this wait.
                    // The request-specific visibility check reads live simulation objects.
                    int tile=-1;
                    string kind=null;
                    ulong? city=null;
                    bool resolved=false;
                    if (!MainThreadWork.TryRun(()=>resolved=CurrentMilitaryActor(empireIndex,attacker,origin) &&
                            BattlePreviewOrders.TryResolveVisibleAttackTarget(empireIndex,target,out tile,out kind,out city),
                            DefaultOrderTimeoutMs,out _) ||
                        !resolved || (requested.HasValue && requested.Value!=tile))
                        return Fail(actionId,actionType,"NotVisible");
                    // PostAndWaitOrder runs this callback on the game thread. Never enqueue another wait here.
                    bool CurrentAttack()=>CurrentMilitaryActor(empireIndex,attacker,origin) &&
                        BattlePreviewOrders.TryResolveVisibleAttackTarget(empireIndex,target,out int live,out var liveKind,out var liveCity) &&
                        live==tile && liveKind==kind && liveCity==city;
                    Order order;
                    if (key=="goto_and_create_battle")
                    {
                        // Native GoToAndCreateBattle has no instant choice.
                        StrictInput.Forbid(p,"instantResolve","useInstantResolve");
                        if (!TryOrderPath(empireIndex,army,tile,p,out var path,out var err))return PathUnavailable(actionId,actionType,err);
                        order=new OrderGoToAndCreateBattle(new SimulationEntityGUID(attacker),ref path,new SimulationEntityGUID(target));
                    }
                    else
                    {
                        StrictInput.Forbid(p,"instantResolve");
                        StrictInput.ForbidRoute(p);
                        bool instant=RequireBool(p,"useInstantResolve");
                        if (instant && LlmTurnBarrierController.IsManualBattleSeat(empireIndex))
                            return Fail(actionId,actionType,"This session requires manual battles.");
                        order=new OrderCreateBattle(new SimulationEntityGUID(attacker),new SimulationEntityGUID(target))
                        {
                            UseInstantResolve=instant
                        };
                    }
                    using (var districtBinding=OwnDistrictEngagement.Observe(order,empireIndex,currentTurn,load,
                        actionId,actionType,attacker,target,tile,kind))
                    {
                        var result=PostAndWaitOrder(empireIndex,actionId,actionType,order,stillCurrent:CurrentAttack);
                        if (result.Succeeded && !result.IsTimeout && result.OrderResponse=="Valid")
                        {
                            result.SubmittedTargetTile=tile;
                            result.SubmittedTargetKind=kind;
                            result.SubmittedVisibleSettlement=city;
                            if (kind=="Army")EngagementReceipts.Record(result,empireIndex,currentTurn,load,attacker,target);
                            else if (kind=="District" || kind=="MainBorough")EngagementReceipts.RecordDistrict(result,empireIndex,currentTurn,load,attacker,target,kind,city,districtBinding);
                        }
                        return result;
                    }
                }

                case "reinforce_battle":
                case "join_battle":
                case "goto_and_join_battle":
                {
                    ulong armyId=RequireUlong(p,"armyGuid");
                    ulong battle=RequireUlong(p,"battleGuid");
                    int? optTile=key=="goto_and_join_battle" ? (int?)ResolveRequiredTileIndex(p) : ResolveOptionalTileIndex(p);
                    int tile=optTile.HasValue ? optTile.Value : -1;
                    var army=FindOwnArmy(empireIndex,armyId);
                    if (army!=null && army.IsRetreating)
                        return Fail(actionId,actionType,"CannotIncludeRetreatingArmy: Army is currently retreating and cannot reinforce this battle.");
                    if (army==null || !IsLiveReinforcementCandidate(empireIndex,battle,armyId,tile))
                        return Fail(actionId,actionType,"Refresh your reinforcement selection.");
                    int origin=army.TileIndex;
                    Order order;
                    if (key=="goto_and_join_battle")
                    {
                        if (!TryOrderPath(empireIndex,army,tile,p,out var path,out var err))return PathUnavailable(actionId,actionType,err);
                        order=new OrderGoToAndJoinBattle(new SimulationEntityGUID(armyId),ref path,new SimulationEntityGUID(battle));
                    }
                    else
                    {
                        StrictInput.ForbidRoute(p);
                        order=new OrderJoinBattle(new SimulationEntityGUID(armyId),new SimulationEntityGUID(battle));
                    }
                    return PostAndWaitOrder(empireIndex,actionId,actionType,order,
                        stillCurrent:()=>{ var cur=FindOwnArmy(empireIndex,armyId); return cur!=null && !cur.IsRetreating && cur.TileIndex==origin &&
                            CompleteHumanStateExtractor.IsCurrentOwnReinforcement(empireIndex,battle,armyId,tile); });
                }

                case BattlePin.Action:
                    return DismissBattlePin(empireIndex,currentTurn,actionId,actionType,p);
                case "ack_bombardment":
                case "ack_air_strike_start":
                case "ack_air_strike_result":
                case "ack_artillery_strike_start":
                case "ack_artillery_strike_result":
                    return AcknowledgePlayerReport(empireIndex,currentTurn,actionId,actionType,key,p);
                case "battle_tactical":
                    return ExecuteTacticalOrder(empireIndex, currentTurn, actionId, actionType, p);

                case "confirm_battle":
                case "instant_resolve_battle":
                case "set_battle_ai_control":
                case "set_battle_auto_deploy":
                case "retreat_battle":
                case "battle_surrender":
                case "manage_siege":
                case "acknowledge_battle_result":
                    return ExecutePlayerBattleOrder(empireIndex, currentTurn, actionId, actionType, key, p);
                default:
                    return null;
            }
        }

        private static bool IsLiveReinforcementCandidate(int viewer,ulong battleGuid,ulong armyGuid,int tile)
        {
            bool confirmed=false;
            return MainThreadWork.TryRun(()=>confirmed=CompleteHumanStateExtractor.IsCurrentOwnReinforcement(
                viewer,battleGuid,armyGuid,tile),DefaultOrderTimeoutMs,out _) && confirmed;
        }
    }
}
