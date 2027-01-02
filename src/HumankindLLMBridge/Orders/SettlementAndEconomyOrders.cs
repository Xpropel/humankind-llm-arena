using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Threading;
using Amplitude;
using Amplitude.Mercury;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Data.World;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Interop.AI;
using Amplitude.Mercury.Sandbox;
using Amplitude.Mercury.Simulation;
using HarmonyLib;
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
        private static GameActionResultDto TryDispatchSettlementAndEconomy(
            int empireIndex, int currentTurn, string actionId, string actionType, string key,
            Dictionary<string, string> p, ref bool isSimOrder)
        {
            switch (key)
            {
                // =========================================================================
                // Family 3: Territories, Outposts, Cities, Construction, Buyout & Workplaces
                // =========================================================================
                case "found_outpost":
                case "goto_and_settle":
                {
                    bool convertToCity=RequireBool(p,"convertIntoCity");
                    int targetTile=ResolveRequiredTileIndex(p);
                    ulong armyGuid=RequireUlong(p,"armyGuid");
                    if (p.ContainsKey(SettlementCursorBinding.Evidence))
                    {
                        if (key!="goto_and_settle")return NoPost(actionId,actionType,"SettlementCursorUnconfirmed");
                        return PostRememberedSettlement(empireIndex,currentTurn,actionId,actionType,p,armyGuid,targetTile,convertToCity);
                    }
                    AIArmy army=null;
                    int? origin=null;
                    bool Explored()=>AISnapshots.Game?.Turn==currentTurn && targetTile>=0 &&
                        AISnapshots.Game.ExplorationMap!=null && targetTile<AISnapshots.Game.ExplorationMap.Length &&
                        AISnapshots.Game.IsPositionExploredFor(targetTile,empireIndex) &&
                        AISnapshots.Game.IsPositionVisibleFor(targetTile,empireIndex);
                    if (!CityRead.Locked(() =>
                    {
                        army=FindOwnArmy(empireIndex,armyGuid);
                        if(army==null || !Explored())return false;
                        origin=army.TileIndex;
                        return true;
                    }))
                        return Fail(actionId,actionType,"Choose an owned army and a currently visible settlement site.");
                    if (key=="found_outpost")
                    {
                        StrictInput.ForbidRoute(p);
                        Order direct=convertToCity
                            ? (Order)new OrderArmyConvertToCity { ArmyGUID=new SimulationEntityGUID(armyGuid) }
                            : new OrderArmySettle { ArmyGUID=new SimulationEntityGUID(armyGuid) };
                        return PostAndWaitOrder(empireIndex,actionId,actionType,direct,
                            stillCurrent:()=>CityRead.Locked(()=>Explored() && FindOwnArmy(empireIndex,armyGuid)?.TileIndex==targetTile));
                    }
                    if (!TryOrderPath(empireIndex,army,targetTile,p,out var path,out var err))
                        return PathUnavailable(actionId,actionType,err);
                    return PostAndWaitOrder(empireIndex,actionId,actionType,
                        new OrderGoToAndSettle(new SimulationEntityGUID(armyGuid),ref path,convertToCity),
                        stillCurrent:()=>CityRead.Locked(()=>Explored() && origin.HasValue && FindOwnArmy(empireIndex,armyGuid)?.TileIndex==origin.Value));
                }

                case "evolve_outpost_to_city":
                {
                    ulong settlementGuid = RequireUlong(p,"settlementGuid");
                    var order = new OrderSettlementEvolveToCity { SettlementGUID = new SimulationEntityGUID(settlementGuid) };
                    return PostAndWaitOrder(empireIndex, actionId, actionType, order,
                        stillCurrent: () => OwnSettlementOnTurn(empireIndex, currentTurn, settlementGuid));
                }

                case "attach_territory_to_city":
                {
                    ulong campGuid=RequireUlong(p,"campSettlementGuid");
                    ulong cityGuid=RequireUlong(p,"citySettlementGuid");
                    int territory=RequireInt(p,"territoryIndex");
                    string expectedCurrency=RequireString(p,"currency");
                    string scope=SnapshotSyncHook.CacheKey;
                    if (!decimal.TryParse(RequireString(p,"cost"),NumberStyles.Float,CultureInfo.InvariantCulture,out var quoted) ||
                        !(quoted>=0) || territory<0 || cityGuid==campGuid)
                        return Fail(actionId,actionType,"Select a quoted city and camp.");
                    bool Current()
                    {
                        if (string.IsNullOrEmpty(scope) || scope!=SnapshotSyncHook.CacheKey)return false;
                        return SnapshotSyncHook.TryExecuteOnSandboxSyncThread(()=>
                        {
                            var me=FindMajorEmpire(empireIndex);
                            if (AISnapshots.Game?.Turn!=currentTurn || me?.Settlements==null || me.Camps==null)return false;
                            string currency=(me.MiscFlags & EmpireMiscFlags.BuyOutpostWithMoney)!=0?"Money":"Influence";
                            var city=Array.Find(me.Settlements,x=>x?.Empire?.EmpireIndex==empireIndex &&
                                (ulong)x.SimulationEntityGUID==cityGuid && x.SettlementStatus==SettlementStatuses.City);
                            var camp=Array.Find(me.Camps,x=>x?.Empire?.EmpireIndex==empireIndex &&
                                (ulong)x.SimulationEntityGUID==campGuid && x.SettlementStatus==SettlementStatuses.Camp);
                            return currency==expectedCurrency && city!=null && camp?.Territories!=null && camp.Territories.Length>0 &&
                                camp.Territories[0].TerritoryIndex==territory &&
                                SandboxAccess.TryAttachment(empireIndex,cityGuid,campGuid,out var cost,out var flags) &&
                                flags==Amplitude.Mercury.Simulation.FailureFlags.None && cost==quoted;
                        }, out bool ok) && ok;
                    }
                    var order = new OrderAttachTerritoryToCity
                    {
                        CampSettlementGUID = new SimulationEntityGUID(campGuid),
                        CitySettlementGUID = new SimulationEntityGUID(cityGuid)
                    };
                    return PostAndWaitOrder(empireIndex, actionId, actionType, order,stillCurrent:Current);
                }

                case "detach_territory_from_city":
                {
                    ulong cityGuid=RequireUlong(p,"citySettlementGuid");
                    int terrIdx = RequireInt(p, "territoryIndex");
                    string scope=SnapshotSyncHook.CacheKey;
                    bool Current()
                    {
                        if (string.IsNullOrEmpty(scope) || scope!=SnapshotSyncHook.CacheKey)return false;
                        return SnapshotSyncHook.TryExecuteOnSandboxSyncThread(()=>
                        {
                            var me=FindMajorEmpire(empireIndex);
                            if (AISnapshots.Game?.Turn!=currentTurn || me?.Settlements==null || terrIdx<0)return false;
                            var city=Array.Find(me.Settlements,x=>x?.Empire?.EmpireIndex==empireIndex &&
                                (ulong)x.SimulationEntityGUID==cityGuid && x.SettlementStatus==SettlementStatuses.City);
                            if (city?.Territories==null || city.Territories.Length<=1 || city.Territories[0].TerritoryIndex==terrIdx)return false;
                            return Array.Exists(city.Territories,t=>t!=null && t.TerritoryIndex==terrIdx) &&
                                SandboxAccess.TryDetachment(empireIndex,cityGuid,terrIdx,out var flags) &&
                                flags==Amplitude.Mercury.Simulation.FailureFlags.None;
                        }, out bool ok) && ok;
                    }
                    var order = new OrderDetachTerritoryFromCity
                    {
                        CityGUID = new SimulationEntityGUID(cityGuid),
                        TerritoryToDetach = terrIdx
                    };
                    return PostAndWaitOrder(empireIndex, actionId, actionType, order,stillCurrent:Current);
                }

                case "start_empire_wide_construction":
                {
                    ulong settlementGuid=ResolveSettlementGuid(p);
                    int tile=ResolveRequiredTileIndex(p);
                    StrictInput.Forbid(p,"atTop");
                    return PostAndWaitOrder(empireIndex,actionId,actionType,new OrderStartEmpireWideConstruction
                    {
                        EmpireWideConstructionName=new StaticString(RequireString(p,"constructibleName")),
                        WorldPosition=new WorldPosition(tile)
                    },stillCurrent:()=>CityRead.Locked(()=>AISnapshots.Game?.Turn==currentTurn && OwnSite(empireIndex,settlementGuid,tile)));
                }

                case "enqueue_construction":
                {
                    string constructible=RequireString(p,"constructibleName");
                    bool atTop=RequireBool(p,"atTop");
                    int? tile=ResolveOptionalTileIndex(p);
                    ulong settlementGuid=ResolveSettlementGuid(p);
                    var lifeAtDispatch=activeCommand?.ExtendedCityLife;
                    var order=new OrderEnqueueConstructible(new SimulationEntityGUID(settlementGuid),
                        new StaticString(constructible),tile.HasValue ? new WorldPosition(tile.Value) : WorldPosition.Invalid)
                        { EnqueuePosition=atTop ? EnqueuePosition.AtBegin : EnqueuePosition.AtEnd };
                    return EnrichEnqueueInvalidDiagnostics(empireIndex,constructible,tile,settlementGuid,
                        PostAndWaitOrder(empireIndex,actionId,actionType,order,stillCurrent:()=>CityRead.Locked(()=>
                            AISnapshots.Game?.Turn==currentTurn &&
                            (tile.HasValue ? OwnSite(empireIndex,settlementGuid,tile.Value) : IsOwnSettlementGuid(empireIndex,settlementGuid)) &&
                            (lifeAtDispatch==null || lifeAtDispatch()))));
                }

                case "change_unit_spawn_position":
                    // Batch 3 (P1): own-City persistent spawn point switch (human city-panel spawn-pin parity).
                    return TryDispatchChangeUnitSpawnPosition(empireIndex, actionId, actionType, p);

                case "leave_shared_project":
                {
                    ulong settlementGuid = RequireUlong(p,"settlementGuid");
                    string name = RequireString(p,"constructibleName");
                    string project = RequireString(p,SharedProjectExit.Field);
                    if (p.Count != 4 || name != p["constructibleName"] || project != p[SharedProjectExit.Field])
                        throw new PlayerInputError("Select a single queued project contribution.");
                    var order = new OrderRemoveConstructionsByName
                    {
                        SettlementGUID = new SimulationEntityGUID(settlementGuid),
                        ConstructibleName = new StaticString(name)
                    };
                    return PostQueueEdit(empireIndex,currentTurn,actionId,actionType,order,p,settlementGuid,named:name);
                }

                case "participate_shared_project":
                {
                    ulong settlementGuid = ResolveSettlementGuid(p);
                    string partName = RequireString(p, "constructibleName");
                    var order = new OrderParticipateToEmpireWideConstruction
                    {
                        SettlementGUID = new SimulationEntityGUID(settlementGuid),
                        ConstructibleName = new StaticString(partName)
                    };
                    return PostAndWaitOrder(empireIndex, actionId, actionType, order,
                        stillCurrent: () => OwnSettlementOnTurn(empireIndex, currentTurn, settlementGuid));
                }

                // MR-18: Blocked per docs/NativeOrders17.md:12 — OrderCancelEmpireWideConstruction is
                // debug-overlay only (DrawEmpireWideConstructionList / DestroyEmpireWideConstruction).
                // OrderCompleteEmpireWideConstruction is GodMode.Enabled()-gated (NativeOrders17.md:60)
                // and must remain absent from non-test src/.
                case "cancel_empire_wide_construction":
                    return Fail(actionId,actionType,"No matching player operation is available.");

                case EntityRename.Action:
                {
                    string kind = RequireString(p,"kind");
                    ulong id = RequireUlong(p,"entityGuid");
                    string name = EntityRename.Input(RequireString(p,"name"));
                    string expected = RequireString(p,EntityRename.Field);
                    if (p.Count != 5 || kind != p["kind"] || name == null || name != p["name"] ||
                        EntityRename.Id(id) != p["entityGuid"] || expected != p[EntityRename.Field] ||
                        !StrictInput.Flag(p,"confirm"))
                        throw new PlayerInputError("Confirm the selected entity's new display name.");
                    var order = new OrderRenameSimulationEntity
                    {
                        SimulationEntityGUID = new SimulationEntityGUID(id),
                        Name = name
                    };
                    return PostAndWaitOrder(empireIndex,actionId,actionType,order,stillCurrent:()=>CityRead.Locked(()=>
                        NativeEntityNames.Check(FindMajorEmpire(empireIndex),empireIndex,kind,id,expected,order)));
                }

                case "remove_settlement_improvement":
                {
                    ulong city = RequireUlong(p,"settlementGuid");
                    string name = RequireString(p,"improvementName");
                    string expected = RequireString(p,InfrastructureSelection.Field);
                    if (p.Count != 4 || name != p["improvementName"] || expected != p[InfrastructureSelection.Field] ||
                        !StrictInput.Flag(p,"confirm"))
                        throw new PlayerInputError("Confirm removal of one current built improvement.");
                    var order = new OrderRemoveSettlementImprovement
                    {
                        SettlementGUID = new SimulationEntityGUID(city),
                        SettlementImprovementName = new StaticString(name)
                    };
                    return PostAndWaitOrder(empireIndex,actionId,actionType,order,stillCurrent:()=>CityRead.Locked(()=>
                        IsOwnSettlementGuid(empireIndex,city) && SandboxAccess.CanRemoveImprovement(empireIndex,city,name,expected,order)));
                }

                case "merge_city":
                {
                    ulong cityToMerge = RequireUlong(p, "cityToMergeGuid");
                    ulong targetCity = RequireUlong(p, "targetCityGuid");
                    bool hasCurrency = p.ContainsKey("currency");
                    bool hasCost = p.ContainsKey("cost");
                    if (hasCurrency != hasCost)
                        return Fail(actionId, actionType, "Supply both quoted currency and cost, or omit both.");
                    string expectedCurrency = null;
                    decimal? quoted = null;
                    if (hasCurrency)
                    {
                        expectedCurrency = RequireString(p, "currency");
                        if (!string.Equals(expectedCurrency, "Money", StringComparison.Ordinal) &&
                            !string.Equals(expectedCurrency, "Influence", StringComparison.Ordinal))
                            return Fail(actionId, actionType, "Select a valid merge currency (Money or Influence).");
                        if (!decimal.TryParse(RequireString(p, "cost"), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedCost) ||
                            !(parsedCost >= 0m))
                            return Fail(actionId, actionType, "Select a quoted city merge cost.");
                        quoted = parsedCost;
                    }
                    string scope = SnapshotSyncHook.CacheKey;
                    bool Current()
                    {
                        if (string.IsNullOrEmpty(scope) || scope != SnapshotSyncHook.CacheKey) return false;
                        string issue = null;
                        bool currentOk = SnapshotSyncHook.TryExecuteOnSandboxSyncThread(() =>
                        {
                            var me = FindMajorEmpire(empireIndex);
                            if (AISnapshots.Game?.Turn != currentTurn || me?.Settlements == null || cityToMerge == targetCity) return false;
                            var source = Array.Find(me.Settlements, x => x?.Empire?.EmpireIndex == empireIndex &&
                                (ulong)x.SimulationEntityGUID == cityToMerge && x.SettlementStatus == SettlementStatuses.City);
                            var target = Array.Find(me.Settlements, x => x?.Empire?.EmpireIndex == empireIndex &&
                                (ulong)x.SimulationEntityGUID == targetCity && x.SettlementStatus == SettlementStatuses.City);
                            if (source == null || target == null) return false;
                            if (quoted.HasValue)
                            {
                                string currency = (me.MiscFlags & EmpireMiscFlags.BuyOutpostWithMoney) != 0 ? "Money" : "Influence";
                                if (currency != expectedCurrency) return false;
                            }
                            // Compare verbatim against native DepartmentOfTheInterior.CanCityBeMergedIntoCity(..., out FixedPoint cost)
                            // via SandboxAccess.TryCheckMergeCity; never recompute with InfluenceInstantCostMultiplier (Bug B9).
                            if (!SandboxAccess.TryCheckMergeCity(empireIndex, cityToMerge, targetCity, out decimal? nativeCost, out string nativeFlags) ||
                                !string.Equals(nativeFlags, "None", StringComparison.OrdinalIgnoreCase))
                                return false;
                            if (!quoted.HasValue || (nativeCost.HasValue && nativeCost.Value == quoted.Value))
                                return true;
                            if (nativeCost.HasValue) issue = "QuotedCostMismatch";
                            return false;
                        }, out bool ok) && ok;
                        if (!currentOk && issue != null && insideOrderCheck) checkIssue = issue;
                        return currentOk;
                    }
                    return PostAndWaitOrder(empireIndex, actionId, actionType, new OrderMergeCityIntoCity
                    {
                        CityToMergeGUID = new SimulationEntityGUID(cityToMerge),
                        CityGUID = new SimulationEntityGUID(targetCity)
                    }, stillCurrent: Current);
                }

                case "buy_neighbour_territory":
                {
                    int terrIdx = RequireInt(p, "territoryIndex");
                    ulong recvGuid = ResolveSettlementGuid(p);
                    if (terrIdx < 0)
                        return Fail(actionId, actionType, "Select a valid territory to buy.");
                    bool hasCurrency = p.ContainsKey("currency");
                    bool hasCost = p.ContainsKey("cost");
                    if (hasCurrency != hasCost)
                        return Fail(actionId, actionType, "Supply both quoted currency and cost, or omit both.");
                    string expectedCurrency = null;
                    decimal? quoted = null;
                    if (hasCurrency)
                    {
                        expectedCurrency = RequireString(p, "currency");
                        if (!string.Equals(expectedCurrency, "Money", StringComparison.Ordinal))
                            return Fail(actionId, actionType, "Territory buyout requires Money currency.");
                        if (!decimal.TryParse(RequireString(p, "cost"), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedCost) ||
                            !(parsedCost >= 0m))
                            return Fail(actionId, actionType, "Select a quoted territory buyout cost.");
                        quoted = parsedCost;
                    }
                    string scope = SnapshotSyncHook.CacheKey;
                    bool Current()
                    {
                        if (string.IsNullOrEmpty(scope) || scope != SnapshotSyncHook.CacheKey) return false;
                        string issue = null;
                        bool currentOk = SnapshotSyncHook.TryExecuteOnSandboxSyncThread(() =>
                        {
                            var me = FindMajorEmpire(empireIndex);
                            if (AISnapshots.Game?.Turn != currentTurn || me?.Settlements == null) return false;
                            var recv = Array.Find(me.Settlements, x => x?.Empire?.EmpireIndex == empireIndex &&
                                (ulong)x.SimulationEntityGUID == recvGuid && x.SettlementStatus == SettlementStatuses.City);
                            if (recv == null) return false;
                            if (quoted.HasValue && !string.Equals(expectedCurrency, "Money", StringComparison.Ordinal)) return false;
                            // Reuses AffinityActionHelper.GetForeignTerritoryBuyoutFailureFlags(owner, terr, city, out FixedPoint cost)
                            // via SandboxAccess.TryCheckBuyNeighbourTerritory; returns bool only (never leaks seller treasury delta).
                            if (!SandboxAccess.TryCheckBuyNeighbourTerritory(empireIndex, terrIdx, recvGuid, out decimal? nativeCost, out string nativeFlags) ||
                                !string.Equals(nativeFlags, "None", StringComparison.OrdinalIgnoreCase))
                                return false;
                            if (!quoted.HasValue || (nativeCost.HasValue && nativeCost.Value == quoted.Value))
                                return true;
                            if (nativeCost.HasValue) issue = "QuotedCostMismatch";
                            return false;
                        }, out bool ok) && ok;
                        if (!currentOk && issue != null && insideOrderCheck) checkIssue = issue;
                        return currentOk;
                    }
                    var res = PostAndWaitOrder(empireIndex, actionId, actionType, new OrderBuyNeighbourTerritoryWithMoney
                    {
                        TerritoryIndex = terrIdx,
                        ReceivingSettlementGUID = new SimulationEntityGUID(recvGuid)
                    }, stillCurrent: Current);
                    return res;
                }

                case "liberate_settlement":
                {
                    ulong settlementGuid = ResolveSettlementGuid(p);
                    bool detachAll = RequireBool(p, "detachAllTerritories");
                    return PostAndWaitOrder(empireIndex, actionId, actionType, new OrderLiberateSettlement
                    {
                        SettlementGUID = new SimulationEntityGUID(settlementGuid),
                        DetachAllTerritories = detachAll
                    }, stillCurrent: () => CanLiberateSettlementCurrent(empireIndex, currentTurn, settlementGuid, detachAll));
                }

                case "change_capital":
                {
                    ulong newCapGuid = ResolveSettlementGuid(p);
                    return PostAndWaitOrder(empireIndex, actionId, actionType, new OrderChangeCapital
                    {
                        NewCapitalGUID = new SimulationEntityGUID(newCapGuid)
                    }, stillCurrent: () => OwnSettlementOnTurn(empireIndex, currentTurn, newCapGuid));
                }

                case "cancel_camp":
                    return Fail(actionId,actionType,"No matching player operation is available.");

                case "settlement_procession":
                {
                    ulong settlementGuid = ResolveSettlementGuid(p);
                    return PostAndWaitOrder(empireIndex, actionId, actionType, new OrderSettlementStartProcession { SettlementGUID = new SimulationEntityGUID(settlementGuid) },
                        stillCurrent: () => OwnSettlementOnTurn(empireIndex, currentTurn, settlementGuid));
                }

                case "settlement_inquisition":
                {
                    ulong settlementGuid = ResolveSettlementGuid(p);
                    return PostAndWaitOrder(empireIndex, actionId, actionType, new OrderSettlementLaunchInquisition { SettlementGUID = new SimulationEntityGUID(settlementGuid) },
                        stillCurrent: () => OwnSettlementOnTurn(empireIndex, currentTurn, settlementGuid));
                }

                case "settlement_banish":
                {
                    ulong settlementGuid = ResolveSettlementGuid(p);
                    return PostAndWaitOrder(empireIndex, actionId, actionType, new OrderSettlementBanishPopulation { SettlementGUID = new SimulationEntityGUID(settlementGuid) },
                        stillCurrent: () => OwnSettlementOnTurn(empireIndex, currentTurn, settlementGuid));
                }

                case "settlement_sacrifice":
                {
                    ulong settlementGuid = ResolveSettlementGuid(p);
                    return PostAndWaitOrder(empireIndex, actionId, actionType, new OrderSacrificePopulation { SettlementGUID = new SimulationEntityGUID(settlementGuid) },
                        stillCurrent: () => OwnSettlementOnTurn(empireIndex, currentTurn, settlementGuid));
                }

                case "set_assignment_policy":
                {
                    ulong settlementGuid = ResolveSettlementGuid(p);
                    string priorityCsv = GetString(p, "priorityOrder", string.Empty);
                    if (!string.IsNullOrEmpty(priorityCsv))
                    {
                        var list = new List<WorkplaceTypes>();
                        StrictInput.Forbid(p,"policyName");
                        foreach (var tok in priorityCsv.Split(','))
                        {
                            var item=ParseWorkplaceEnum(tok);
                            if (list.Contains(item))throw new PlayerInputError("Duplicate workplace in priority list.");
                            list.Add(item);
                        }
                        return PostAndWaitOrder(empireIndex, actionId, actionType,
                            new OrderSetAssignmentPolicyExpert(new SimulationEntityGUID(settlementGuid), list.ToArray()),
                            stillCurrent: () => OwnSettlementOnTurn(empireIndex, currentTurn, settlementGuid));
                    }
                    string policyDef = RequireString(p, "policyName");
                    return PostAndWaitOrder(empireIndex, actionId, actionType, new OrderSetAssignmentPolicyDefinition
                    {
                        SettlementGUID = new SimulationEntityGUID(settlementGuid),
                        PopulationAssignmentPolicyDefinitionName = new StaticString(policyDef)
                    }, stillCurrent: () => OwnSettlementOnTurn(empireIndex, currentTurn, settlementGuid));
                }

                case "remove_construction":
                {
                    ulong settlementGuid = ResolveSettlementGuid(p);
                    int idx = StrictInput.NonNegative(p, "constructionIndex");
                    var order = new OrderRemoveConstructionAt
                    {
                        SettlementGUID = new SimulationEntityGUID(settlementGuid),
                        ConstructionIndex = idx
                    };
                    return PostQueueEdit(empireIndex,currentTurn,actionId,actionType,order,p,settlementGuid,idx);
                }

                case "reorder_construction":
                {
                    ulong settlementGuid = ResolveSettlementGuid(p);
                    int fromIdx = StrictInput.NonNegative(p, "fromIndex");
                    int toIdx = StrictInput.NonNegative(p, "toIndex");
                    var order = new OrderMoveConstructionInConstructionQueue
                    {
                        SettlementGUID = new SimulationEntityGUID(settlementGuid),
                        FromConstructionIndex = fromIdx,
                        ToConstructionIndex = toIdx
                    };
                    return PostQueueEdit(empireIndex,currentTurn,actionId,actionType,order,p,settlementGuid,fromIdx,toIdx);
                }

                case "clear_constructions":
                case "clear_technologies":
                    return Fail(actionId,actionType,"Select one queue entry to remove.");

                case "remove_technology_at":
                {
                    int qIdx = StrictInput.NonNegative(p, "queueIndex");
                    var order = new OrderRemoveTechnologyAt
                    {
                        TechnologyIndexInQueue = qIdx
                    };
                    return PostQueueEdit(empireIndex,currentTurn,actionId,actionType,order,p,null,qIdx);
                }

                case "buyout_construction":
                {
                    ulong settlementGuid = ResolveSettlementGuid(p);
                    int idx = StrictInput.NonNegative(p,"constructionIndex");
                    string currencyStr = RequireString(p,"currency");
                    bool population=string.Equals(currencyStr,"Population",StringComparison.OrdinalIgnoreCase);

                    if (idx!=0 || !p.TryGetValue("constructionId",out string rawId) ||
                        !ulong.TryParse(rawId,NumberStyles.None,CultureInfo.InvariantCulture,out ulong selected) ||
                        selected==0 || !OwnQueueIndexMatches(empireIndex,settlementGuid,idx,selected,currencyStr))
                        return Fail(actionId,actionType,"Refresh the current construction and verify its identity.");
                    if (!population && !string.Equals(currencyStr,"Money",StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(currencyStr,"Influence",StringComparison.OrdinalIgnoreCase))
                        return Fail(actionId,actionType,"Select one available buyout currency.");
                    Order byIndex=population
                        ? (Order)new OrderBuyoutConstructionWithPopulationAt
                        {
                            SettlementGUID=new SimulationEntityGUID(settlementGuid),ConstructionIndex=idx
                        }
                        : new OrderBuyoutConstructionAt
                        {
                            SettlementGUID=new SimulationEntityGUID(settlementGuid),ConstructionIndex=idx,
                            CurrencyType=ParseEnumRequired<OrderBuyoutAvailableConstruction.CurrencyTypes>(currencyStr)
                        };
                    return PostBuyout(empireIndex,currentTurn,actionId,actionType,byIndex,
                        stillCurrent:()=>OwnQueueIndexMatches(empireIndex,settlementGuid,idx,selected,currencyStr), expectedId:selected);
                }

                case "buyout_available_construction":
                    return EnrichBuyoutInvalidDiagnostics(empireIndex, p, BuyAvailableConstruction(empireIndex,currentTurn,actionId,actionType,p));

                case "adjust_workplace_population":
                {
                    ulong settlementGuid = ResolveSettlementGuid(p);
                    var wp = ParseWorkplaceEnum(RequireString(p, "workplace"));
                    int delta = RequireInt(p, "delta");
                    var toWp = ParseWorkplaceEnum(RequireString(p, "toWorkplace"));
                    if (delta<=0 || wp==toWp) return Fail(actionId,actionType,"Choose two different jobs and a positive worker count.");
                    // Capture the extended read's life check before switching threads.
                    var lifeAtDispatch=activeCommand?.ExtendedCityLife;
                    return PostAndWaitOrder(empireIndex,actionId,actionType,new OrderMoveWorkplacePopulation
                    {
                        SettlementGUID = new SimulationEntityGUID(settlementGuid),
                        OriginWorkplaceType = wp,
                        DestinationWorkplaceType = toWp,
                        PopulationDiff = checked((uint)delta)
                    }, stillCurrent:()=>CityRead.Locked(()=>
                        AISnapshots.Game?.Turn==currentTurn &&
                        (lifeAtDispatch==null ? IsOwnSettlementGuid(empireIndex,settlementGuid) :
                            CityOwnershipWait.UniqueWorkerCity(FindMajorEmpire(empireIndex)?.Settlements,
                                empireIndex,settlementGuid,c=>(ulong)c.SimulationEntityGUID,
                                c=>c.Empire?.EmpireIndex,c=>c.SettlementStatus==SettlementStatuses.City) &&
                            lifeAtDispatch())));
                }

                case "invest_resource_deposit":
                    return InvestInDeposit(empireIndex,currentTurn,actionId,actionType,p);

                default:
                    return null;
            }
        }

        private static bool OwnSite(int seat,ulong settlement,int tile) =>
            CityRead.Locked(()=>IsOwnSettlementGuid(seat,settlement) && CompleteHumanStateExtractor.IsVisibleCityPlacement(
                AISnapshots.Game,AISnapshots.World,seat,settlement,tile,out _));

        /// <summary>
        /// The sandbox evaluates placement independently of the catalog snapshot. Only evaluated sites
        /// can receive a tooltip. Both lists are bound to the viewer's city and explored map.
        /// </summary>
        public static DistrictPlacementPreviewResponseDto PreviewDistrictPlacement(int empireIndex, DistrictPlacementPreviewRequestDto request)
        {
            // An expired main-thread task may still fill its local result. A failure
            // must never publish those tiles, a partial borough list or an exception.
            DistrictPlacementPreviewResponseDto Reply(string state, string message, string detail=null) => new DistrictPlacementPreviewResponseDto
            {
                ViewerEmpireIndex = empireIndex,
                SettlementGuid = request != null ? request.SettlementGuid : 0UL,
                DistrictDefinitionName = request?.DistrictDefinitionName,
                Scope = request?.Scope?.Valid(empireIndex)==true ? request.Scope : null,
                BreakdownColumn = request?.BreakdownColumn,
                BreakdownRow = request?.BreakdownRow,
                RequestStatus = state,
                ObservationIssue = detail,
                Message = message
            };
            if (request?.Scope==null || !request.Scope.Valid(empireIndex) || request.SettlementGuid==0 ||
                string.IsNullOrWhiteSpace(request.DistrictDefinitionName) ||
                request.DistrictDefinitionName!=request.DistrictDefinitionName.Trim() ||
                request.BreakdownColumn.HasValue!=request.BreakdownRow.HasValue)
                return Reply("Unavailable","Supply a current settlement, district definition and player scope.");
            var scope=request.Scope;
            string issue=null;
            DistrictPlacementPreviewResponseDto Stale(string category)
            {
                var answer=Reply("Stale","Could not verify the current player selection.");
                answer.ObservationIssue=category;
                return answer;
            }
            // Only attempt a nonblocking read on the game thread. Contention means we
            // did not inspect the selection at all. It is not evidence of a queue change.
            bool WithCity(Func<Amplitude.Mercury.Interop.AI.Entities.Settlement,bool> read)
            {
                issue="SnapshotBusy";
                return CityRead.Locked(()=>
                {
                    var city=PlacementOwner(empireIndex,request,out issue);
                    return city!=null && read(city);
                });
            }
            var eval = new DistrictPlacementEvaluation();
            var evalReq = new RequestDistrictPlacementEvaluation
            {
                SettlementGUID = new SimulationEntityGUID(request.SettlementGuid),
                DistrictName = new StaticString(request.DistrictDefinitionName.Trim()),
                PlacementEvaluation = eval
            };

            const int timeoutMs=MainThreadWork.DefaultTimeoutMs;
            if (TryPreviewTerraformationPlacement(empireIndex, request, scope, timeoutMs, out var terraResp))
                return terraResp;
            if (!PreviewLockRetry.TryReadPlayerRequestWithRetry(evalReq,scope.Turn,scope.Load,()=>WithCity(_=>true),
                    out string status,out bool reqBusy,timeoutMs,waitForDispatchMutex:true))
            {
                // SnapshotBusy permits one checked client refresh. Only report
                // contention when the city lock rejected the pre-dispatch read.
                // Preserve the actual failure for unknown dispatch errors.
                if (status=="DispatchUnavailable" && !reqBusy && issue!=null && issue!="SnapshotBusy")return Stale(issue);
                return Reply(status,"District placement evaluation did not complete. Refresh the selected city.",
                    (status=="DispatchUnavailable" || status=="Timeout") && reqBusy && issue=="SnapshotBusy" ? issue : null);
            }
            if ((ulong)evalReq.SettlementGUID!=request.SettlementGuid ||
                evalReq.DistrictName.ToString()!=request.DistrictDefinitionName)return Stale("SelectionMismatch");
            var pe = evalReq.PlacementEvaluation;
            if (pe == null || pe.ValidTileCount < 0 || (pe.ValidTileCount > 0 && pe.ValidTiles == null) ||
                (pe.ValidTiles != null && pe.ValidTileCount > pe.ValidTiles.Length))
                return Reply("Incomplete","Missing or incomplete placement evaluation.");
            var resp=Reply(status,string.Empty);
            bool Finish(Amplitude.Mercury.Interop.AI.Entities.Settlement city)
            {
                // Preserve the two native observations separately. The catalog tests per-territory
                // placement bits. FillValidPositionInSettlement can exclude some of those locations.
                // Compare only after rechecking ownership, under the same lock as the response frame.
                var evaluated=new HashSet<int>();
                foreach(var point in resp.ValidTiles)evaluated.Add(point.TileIndex);
                var extra=new List<SnapshotPlacementSiteDto>();
                var world=AISnapshots.World;
                if (CompleteHumanStateExtractor.VisitPlacementSnapshot(city,evalReq.DistrictName,
                    AISnapshots.DistrictPlacement,world,new List<int>(),(index,territory)=>
                    {
                        if (evaluated.Contains(index))return;
                        var position=world.Tiles[index].WorldPosition;
                        extra.Add(new SnapshotPlacementSiteDto{TileIndex=index,Column=position.Column,
                            Row=position.Row,TerritoryIndex=territory});
                    },out _))resp.SnapshotOnlyTiles=extra;
                resp.Boroughs=BoroughPreview.Query(city,empireIndex,request.SettlementGuid);
                resp.ResultFrame=AISnapshots.Game.SandboxFrame;
                return true;
            }

            // Most map_city reads have no selected tooltip. Project the primary list,
            // optional snapshot comparison and result frame in one observation on Sandbox.ThreadStart
            // under apiMutex so PopulateDistrictBreakdownFromValidTile and BoroughPreview.Query run
            // inline with zero cross-thread hops and zero apiMutex -> TryExecuteOnSandboxSyncThread nesting.
            DistrictPlacementOptionDto target=null;
            bool projectedDispatched=SnapshotSyncHook.TryExecuteOnSandboxSyncThread(()=>
            {
                resp.ValidTiles.Clear();
                resp.SnapshotOnlyTiles=null;
                resp.Boroughs=null;
                target=null;
                var city=PlacementOwner(empireIndex,request,out issue);
                if (city==null)return false;
                var gameSnap=AISnapshots.Game;
                var worldSnap=AISnapshots.World;
                var me=FindMajorEmpire(empireIndex);
                if (worldSnap?.Tiles==null || me==null){ issue="SnapshotUnavailable";return false; }
                var visible = new HashSet<int>();
                int count = pe.ValidTileCount;
                for (int i = 0; i < count; i++)
                {
                    var vt = pe.ValidTiles[i];
                    int tileIdx = vt.TileIndex;
                    if (!CompleteHumanStateExtractor.IsVisibleCityPlacement(gameSnap, worldSnap, empireIndex,
                        request.SettlementGuid, tileIdx, out int terrIdx) || !visible.Add(tileIdx)) continue;
                    var tileInfo = worldSnap.Tiles[tileIdx];
                    var optDto = new DistrictPlacementOptionDto
                    {
                        TileIndex = tileIdx,
                        Column = tileInfo.WorldPosition.Column,
                        Row = tileInfo.WorldPosition.Row,
                        TerritoryIndex = terrIdx,
                        RawTileFims = CompleteHumanStateExtractor.MapSafeTileFimsPublic(worldSnap, tileIdx, me)
                    };
                    CompleteHumanStateExtractor.PopulateDistrictBreakdownFromValidTile(vt,optDto,me,
                        request.SettlementGuid,request.DistrictDefinitionName);
                    resp.ValidTiles.Add(optDto);
                }

                // Scores from the shared desktop renderer cannot rank another seat's options.
                resp.EngineFimsSortedTileIndices = null;
                if (request.BreakdownColumn.HasValue)
                    target=resp.ValidTiles.Find(o=>o.Column==request.BreakdownColumn && o.Row==request.BreakdownRow);
                return target!=null || Finish(city);
            },out bool projectedOk,timeoutMs);
            if (!projectedDispatched)
            {
                if (!SnapshotSyncHook.MatchesLoad(scope.Load))return Stale("ScopeChanged");
                return Reply("DispatchUnavailable","Placement projection unavailable.");
            }
            if (!projectedOk)return Stale(issue);
            if (target!=null)
            {
                TryReadPlacementBreakdown(empireIndex, request, target, timeoutMs);
                bool verifyDispatched=SnapshotSyncHook.TryExecuteOnSandboxSyncThread(()=>
                {
                    var city=PlacementOwner(empireIndex,request,out issue);
                    if (city==null)return false;
                    foreach(var point in resp.ValidTiles)
                        if(!CompleteHumanStateExtractor.IsVisibleCityPlacement(AISnapshots.Game,AISnapshots.World,empireIndex,
                            request.SettlementGuid,point.TileIndex,out int zone) || zone!=point.TerritoryIndex ||
                            point.Synergies!=null && point.Synergies.Exists(link=>!AISnapshots.Game.IsPositionVisibleFor(link.TileIndex,empireIndex)))
                        { issue="SightChanged";return false; }
                    return Finish(city);
                },out bool readyOk,timeoutMs);
                if (!verifyDispatched)
                {
                    if (!SnapshotSyncHook.MatchesLoad(scope.Load))return Stale("ScopeChanged");
                    return Reply("DispatchUnavailable","Could not verify the city placement result on the current frame.");
                }
                if (!readyOk)return Stale(issue);
            }
            if (!SnapshotSyncHook.MatchesLoad(scope.Load))return Stale("ScopeChanged");
            if (resp.ResultFrame<scope.Frame)return Stale("FrameBehind");
            resp.Succeeded = true;
            resp.Message = $"Evaluated {resp.ValidTiles.Count} explored site(s)." +
                (resp.SnapshotOnlyTiles?.Count>0 ? $" {resp.SnapshotOnlyTiles.Count} snapshot-only site(s) have no confirmed placement." : "");
            return resp;
        }

        private static bool OwnQueueIndexMatches(int viewer,ulong id,int index,ulong expected,string currency) =>
            SnapshotSyncHook.TryExecuteOnSandboxSyncThread(() =>
        {
            var cities=FindMajorEmpire(viewer)?.Settlements;
            if (index<0 || cities==null)return false;
            foreach (var s in cities)
            {
                if (s==null || (ulong)s.SimulationEntityGUID!=id || s.Empire?.EmpireIndex!=viewer ||
                    s.ConstructionQueue==null)continue;
                var rows=s.ConstructionQueue.Constructions;
                if (rows==null || index>=rows.Length || rows[index].Id!=expected)return false;
                for (int i=0;i<rows.Length;i++)if (i!=index && rows[i].Id==expected)return false;
                return SandboxOrderDiagnostics.OwnBuyoutButtonReady(viewer,id,index,expected,currency);
            }
            return false;
        }, out bool ok) && ok;

        private static readonly Type LiberateSettlementSimType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Settlement");
        private static readonly FieldInfo FiLiberateOriginalEmpire = LiberateSettlementSimType == null ? null : AccessTools.Field(LiberateSettlementSimType, "OriginalEmpire");
        private static readonly PropertyInfo PiLiberateOriginalEmpireEntity = FiLiberateOriginalEmpire?.FieldType == null ? null : AccessTools.Property(FiLiberateOriginalEmpire.FieldType, "Entity");
        private static readonly FieldInfo FiLiberateIsCapital = LiberateSettlementSimType == null ? null : AccessTools.Field(LiberateSettlementSimType, "IsCapital");
        private static readonly FieldInfo FiLiberateSiege = LiberateSettlementSimType == null ? null : AccessTools.Field(LiberateSettlementSimType, "Siege");
        private static readonly PropertyInfo PiLiberateSiegeEntity = FiLiberateSiege?.FieldType == null ? null : AccessTools.Property(FiLiberateSiege.FieldType, "Entity");
        private static readonly Type LiberateDeptInteriorType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DepartmentOfTheInterior");
        private static readonly Type LiberateEmpireSimType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Empire");
        private static readonly MethodInfo MiLiberateCanDetachAllTerritories =
            (LiberateDeptInteriorType != null && LiberateEmpireSimType != null && LiberateSettlementSimType != null)
                ? AccessTools.Method(LiberateDeptInteriorType, "CanDetachAllTerritories", new[] { LiberateEmpireSimType, LiberateSettlementSimType })
                : null;

        // Defense-in-depth mirror of CanLiberateSettlement + ValidateOrderLiberateSettlement IL:
        // block stale mid-turn transitions onto captured (OriginalEmpire != null), capital, or
        // besieged settlements, and preserve CanDetachAllTerritories when detachAll == true.
        private static bool CanLiberateSettlementCurrent(int empireIndex, int currentTurn, ulong settlementGuid, bool detachAll) =>
            CityRead.Locked(() =>
            {
                bool R(string m) { if (insideOrderCheck) checkIssue = m; return false; }
                if (AISnapshots.Game?.Turn != currentTurn || !IsOwnSettlementGuid(empireIndex, settlementGuid)) return R("Liberate unavailable: turn/owner mismatch");
                try
                {
                    if (FiLiberateOriginalEmpire == null || PiLiberateOriginalEmpireEntity == null ||
                        FiLiberateIsCapital == null || FiLiberateSiege == null || PiLiberateSiegeEntity == null) return R("Liberate unavailable: reflection missing");
                    var simSettlement = SandboxAccess.TryGetSimulationEntity(settlementGuid);
                    var simEmpire = SandboxAccess.TryGetSimMajorEmpire(empireIndex);
                    if (simSettlement == null || simEmpire == null || !CompleteHumanStateExtractor.OwnsLiveSettlement(simSettlement, simEmpire)) return R("Liberate unavailable: ownership mismatch");
                    var orig = FiLiberateOriginalEmpire.GetValue(simSettlement);
                    if (orig != null && PiLiberateOriginalEmpireEntity.GetValue(orig, null) != null)
                        return R("Cannot liberate captured city: OriginalEmpire is set (SettlementCaptured)");
                    if (!(FiLiberateIsCapital.GetValue(simSettlement) is bool isCap)) return R("Liberate unavailable: IsCapital unreadable");
                    if (isCap) return R("Cannot liberate capital city (SettlementIsCapital)");
                    var siege = FiLiberateSiege.GetValue(simSettlement);
                    if (siege != null && PiLiberateSiegeEntity.GetValue(siege, null) != null)
                        return R("Cannot liberate besieged settlement: Siege is active (SettlementBesieged)");
                    if (detachAll)
                    {
                        if (MiLiberateCanDetachAllTerritories == null || !MiLiberateCanDetachAllTerritories.IsStatic) return R("Liberate unavailable: CanDetachAllTerritories missing");
                        var d = MiLiberateCanDetachAllTerritories.Invoke(null, new object[] { simEmpire, simSettlement });
                        if (!(d is Amplitude.Mercury.Simulation.FailureFlags df) || df != Amplitude.Mercury.Simulation.FailureFlags.None)
                            return R("Cannot liberate: CanDetachAllTerritories failed (" + (d ?? "null") + ")");
                    }
                    if (!SandboxLegalityAccess.TryGetSettlementAdminLegality(empireIndex, settlementGuid, "liberate", out var leg) || leg == null) return R("Liberate unavailable: legality missing");
                    return leg.Available || R("Cannot liberate settlement: " + (string.IsNullOrEmpty(leg.FailureFlags) ? "rejected" : leg.FailureFlags));
                }
                catch (Exception) { CaptureDiagnostics.Unavailable(); return R("Liberate unavailable: check failed"); }
            });

        internal static bool InsideOrderCheck => insideOrderCheck;

        private static readonly Type BuyoutConstructibleHelperType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.ConstructibleHelper");
        private static readonly Type BuyoutMajorEmpireType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.MajorEmpire");
        private static readonly Type BuyoutDeptTreasuryType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DepartmentOfTheTreasury");
        private static readonly FieldInfo FiBuyoutMajorTreasury = BuyoutMajorEmpireType == null ? null : AccessTools.Field(BuyoutMajorEmpireType, "DepartmentOfTheTreasury");
        private static readonly MethodInfo MiBuyoutIsValid = (BuyoutConstructibleHelperType == null || LiberateSettlementSimType == null) ? null : AccessTools.Method(BuyoutConstructibleHelperType, "IsValid", new[] { typeof(ConstructibleDefinition), LiberateSettlementSimType, typeof(int) });
        private static readonly MethodInfo MiBuyoutNoOverlap = BuyoutConstructibleHelperType == null ? null : AccessTools.Method(BuyoutConstructibleHelperType, "CheckTileNationalProjectNoOverlap", new[] { typeof(int) });
        private static readonly MethodInfo MiBuyoutAffordPop = (BuyoutDeptTreasuryType == null || LiberateSettlementSimType == null) ? null : AccessTools.Method(BuyoutDeptTreasuryType, "CanAffordPopulationCost", new[] { LiberateSettlementSimType, typeof(ConstructibleDefinition) });

        // Native ValidateOrderBuyoutAvailableConstruction returns a bare bool with zero FailureFlags
        // (SR04_era4_6_tactical_air_nuke_endgame.il.txt Section 6). Evaluate snapshot checks 1-3,7-8
        // under CityRead.Locked and sync-thread checks 4-6 via SnapshotSyncHook when Invalid has no clues.
        private static GameActionResultDto EnrichBuyoutInvalidDiagnostics(int seat, Dictionary<string, string> p, GameActionResultDto result)
        {
            if (result == null || result.Succeeded || !string.Equals(result.OrderResponse, "Invalid", StringComparison.OrdinalIgnoreCase))
                return result;
            if (p == null || !p.TryGetValue("settlementGuid", out string rawSett) || !ulong.TryParse(rawSett, NumberStyles.None, CultureInfo.InvariantCulture, out ulong settlementGuid) ||
                !p.TryGetValue("constructibleName", out string name) || string.IsNullOrWhiteSpace(name) ||
                !p.TryGetValue("currency", out string currency) || string.IsNullOrWhiteSpace(currency))
                return result;
            var details = new List<string>();
            var engineFlags = new List<string>();
            ConstructibleDefinition syncDef = null;
            try
            {
                CityRead.Locked(() =>
                {
                    var me = FindMajorEmpire(seat);
                    if (me == null) { details.Add("EmpireMissing"); return false; }
                    var city = FindOwnSettlementForSpawn(seat, settlementGuid);
                    if (city?.Empire?.EmpireIndex != seat) { details.Add("SettlementNotOwned"); return false; }
                    if (city.AvailableConstructions == null) { details.Add("AvailableConstructionsUnavailable"); return false; }
                    int matchCount = 0;
                    int matchIdx = 0;
                    for (int i = 0; i < city.AvailableConstructions.Length; i++)
                    {
                        var def = city.AvailableConstructions[i].ConstructibleDefinition;
                        if (def != null && def.Name.ToString() == name) { matchCount++; matchIdx = i; }
                    }
                    if (matchCount != 1) { details.Add(matchCount == 0 ? "CatalogEntryMissing" : "AmbiguousCatalogEntry"); return false; }
                    var entry = city.AvailableConstructions[matchIdx];
                    var matchedDef = entry.ConstructibleDefinition;
                    syncDef = matchedDef;
                    if (currency == "Population" && !matchedDef.CanBeBoughtOutWithPopulation) details.Add("CanBeBoughtOutWithPopulation=false");
                    else if (currency != "Population" && !matchedDef.CanBeBoughtOut) details.Add("CanBeBoughtOut=false");
                    var maskedFlags = CompleteHumanStateExtractor.MaskHiddenSpawnArmyFailureFlags(entry.FailureFlags, matchedDef, city, seat);
                    var maskedFull = CompleteHumanStateExtractor.MaskHiddenSpawnArmyFailureFlags(entry.FullFailureFlags, matchedDef, city, seat);
                    string flagText = NativeFlags.Describe(maskedFull);
                    if (string.IsNullOrEmpty(flagText) || flagText == "None") flagText = NativeFlags.Describe(maskedFlags);
                    if (!string.IsNullOrEmpty(flagText) && flagText != "None")
                    {
                        details.Add("ConstructionFailureFlags=" + flagText);
                        engineFlags.Add(flagText);
                    }
                    decimal? moneyStock = NativeValue.Exact(me.MoneyStock);
                    decimal? infStock = NativeValue.Exact(me.InfluenceStock);
                    decimal? moneyInstant = NativeValue.ExactPrice(entry.MoneyInstantCost);
                    decimal? infInstant = NativeValue.ExactPrice(entry.InfluenceInstantCost);
                    if (currency == "Money")
                    {
                        if (NativeValue.TryTotal(entry.MoneyInstantCost, entry.BuyoutWithMoneyCost, out var mTot) &&
                            NativeValue.ExactPrice(mTot) is decimal reqMoney && moneyStock.HasValue && moneyStock.Value < reqMoney)
                            details.Add($"InsufficientMoney(Available={moneyStock.Value.ToString("0.######", CultureInfo.InvariantCulture)}, Required={reqMoney.ToString("0.######", CultureInfo.InvariantCulture)})");
                        if (infInstant is decimal reqInf && reqInf > 0m && infStock.HasValue && infStock.Value < reqInf)
                            details.Add($"InsufficientInfluenceInstant(Available={infStock.Value.ToString("0.######", CultureInfo.InvariantCulture)}, Required={reqInf.ToString("0.######", CultureInfo.InvariantCulture)})");
                    }
                    else if (currency == "Influence")
                    {
                        if (NativeValue.TryTotal(entry.InfluenceInstantCost, entry.BuyoutWithInfluenceCost, out var iTot) &&
                            NativeValue.ExactPrice(iTot) is decimal reqInf && infStock.HasValue && infStock.Value < reqInf)
                            details.Add($"InsufficientInfluence(Available={infStock.Value.ToString("0.######", CultureInfo.InvariantCulture)}, Required={reqInf.ToString("0.######", CultureInfo.InvariantCulture)})");
                        if (moneyInstant is decimal reqMoney && reqMoney > 0m && moneyStock.HasValue && moneyStock.Value < reqMoney)
                            details.Add($"InsufficientMoneyInstant(Available={moneyStock.Value.ToString("0.######", CultureInfo.InvariantCulture)}, Required={reqMoney.ToString("0.######", CultureInfo.InvariantCulture)})");
                    }
                    return true;
                });
                if (details.Count == 0 && syncDef != null)
                {
                    int? optTile = ResolveOptionalTileIndex(p);
                    int resolvedTile = optTile.HasValue ? optTile.Value : WorldPosition.Invalid.ToTileIndex();
                    bool dispatched = SnapshotSyncHook.TryExecuteOnSandboxSyncThread(() =>
                    {
                        var simEmp = SandboxAccess.TryGetSimMajorEmpire(seat);
                        var simCity = SandboxAccess.TryGetSimulationEntity(settlementGuid);
                        if (simEmp == null || simCity == null || !CompleteHumanStateExtractor.OwnsLiveSettlement(simCity, simEmp)) return "SyncOwnershipMismatch";
                        if (MiBuyoutIsValid == null || MiBuyoutNoOverlap == null) return "BuyoutSyncReflectionMissing";
                        if (MiBuyoutIsValid.Invoke(null, new object[] { syncDef, simCity, resolvedTile }) is bool isValid && !isValid)
                            return "ConstructibleIsValid=false(tile=" + resolvedTile + ")";
                        if (resolvedTile >= 0 && MiBuyoutNoOverlap.Invoke(null, new object[] { resolvedTile }) is bool noOverlap && !noOverlap)
                            return "CheckTileNationalProjectNoOverlap=false(tile=" + resolvedTile + ")";
                        if (currency != "Population" && FiBuyoutMajorTreasury != null && MiBuyoutAffordPop != null)
                        {
                            var treasury = FiBuyoutMajorTreasury.GetValue(simEmp);
                            if (treasury != null && MiBuyoutAffordPop.Invoke(treasury, new object[] { simCity, syncDef }) is bool affordPop && !affordPop)
                                return "CanAffordPopulationCost=false";
                        }
                        return null;
                    }, out string syncDiag);
                    if (!dispatched) details.Add("BuyoutSyncDispatchUnavailable");
                    else if (!string.IsNullOrEmpty(syncDiag)) details.Add(syncDiag);
                }
            }
            catch (Exception ex)
            {
                CaptureDiagnostics.Unavailable();
                details.Add("BuyoutDiagUnavailable:" + ex.GetType().Name);
            }
            if (details.Count == 0)
                details.Add("NativeValidatorRejectedWithoutFlags(check tile IsValid, NationalProject overlap, or PopulationCost)");
            if (engineFlags.Count > 0 && (result.EngineFailureFlags == null || result.EngineFailureFlags.Count == 0))
                result.EngineFailureFlags = engineFlags;
            string suffix = " [" + string.Join("; ", details) + "]";
            result.Message = string.IsNullOrEmpty(result.Message) ? suffix.TrimStart() : (result.Message + suffix);
            return result;
        }

    }

    // No request submission, dispatch wait or ticket pump can occur while this
    // snapshot lock is held. Unity callbacks never wait on a worker with the lock.
    internal static class CityRead
    {
        internal static bool Locked(Func<bool> read) => Locked(read, out _);

        internal static bool Locked(Func<bool> read, out bool mutexBusy)
        {
            mutexBusy = false;
            var mutex = SandboxAccess.GetAiApiMutex();
            if (mutex == null) return OrderExecutor.CheckUnavailable();
            int timeout = (OrderExecutor.InsideOrderCheck || MainThreadWork.IsInsideDispatchedWork) ? 0 : 500;
            bool taken = false;
            try
            {
                Monitor.TryEnter(mutex, timeout, ref taken);
                if (!taken)
                {
                    mutexBusy = true;
                    PlayerRequest.NotifyDispatchBusy();
                    return OrderExecutor.CheckUnavailable(busy: true);
                }
                return ReferenceEquals(mutex, SandboxAccess.GetAiApiMutex()) ? read() : OrderExecutor.CheckUnavailable();
            }
            finally
            {
                if (taken) Monitor.Exit(mutex);
            }
        }
    }
}

