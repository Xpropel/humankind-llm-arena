using System;
using System.Collections.Generic;
using System.Reflection;
using Amplitude.Mercury;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Simulation;
using HarmonyLib;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using AISnapshots=Amplitude.Mercury.Interop.AI.Snapshots;
using AISettlement=Amplitude.Mercury.Interop.AI.Entities.Settlement;

namespace HumankindLLMBridge
{
    internal static partial class OrderExecutor
    {
        // Never Start a cursor, replace a shared snapshot or evaluate into the
        // live controller's mutable validTileIndexes. These two UI evaluators use
        // only a private work area and read the selected settlement from Sandbox.
        private static class ActionSiteReader
        {
            private static readonly Type Evaluator=AccessTools.TypeByName("Amplitude.Mercury.Simulation.SimulationEvaluator");
            private static readonly Type Settlement=AccessTools.TypeByName("Amplitude.Mercury.Simulation.Settlement");
            private static readonly MethodInfo Raze=Evaluator==null ? null : AccessTools.Method(Evaluator,
                "EvaluateRazeDistrictPlacement",new[]{typeof(SimulationEntityGUID),typeof(int),typeof(RazeDistrictPlacementEvaluation)});
            private static readonly MethodInfo Renovate=Evaluator==null ? null : AccessTools.Method(Evaluator,
                "EvaluateUpgradeAdminCenterVisualAffinityPlacement",new[]{typeof(ConstructibleActionDefinition),
                    typeof(SimulationEntityGUID),typeof(PlacementEvaluation)});
            private static readonly FieldInfo Status=Settlement==null ? null : AccessTools.Field(Settlement,"SettlementStatus");
            private static readonly MethodInfo At=Settlement==null ? null : AccessTools.Method(Settlement,"GetDistrictAt",new[]{typeof(int)});

            private static bool Bind(int viewer,CityActionSitesQuery q,out AISettlement city,out object live,
                out ConstructibleActionDefinition definition)
            {
                city=null;live=null;definition=null;
                var source=q?.Source;
                if (source?.Valid(viewer)!=true || q.SettlementGuid==0 || !FormationButtonChecks.Identifier(q.DefinitionName) ||
                    !SnapshotSyncHook.MatchesLoad(source.Load) || source.Game!=SandboxAccess.GameId ||
                    AISnapshots.Game?.Turn!=source.Turn || AISnapshots.Game.SandboxFrame<source.Frame)return false;
                var candidates=FindMajorEmpire(viewer)?.Settlements;
                if (candidates==null)return false;
                foreach (var entry in candidates)
                {
                    if (entry==null || (ulong)entry.SimulationEntityGUID!=q.SettlementGuid)continue;
                    if (city!=null || entry.Empire?.EmpireIndex!=viewer || !entry.IsAbleToProduce ||
                        entry.SettlementStatus!=SettlementStatuses.City || entry.AvailableConstructions==null ||
                        entry.Districts==null)return false;
                    city=entry;
                }
                if(city==null)return false;
                var rows=city.ConstructionQueue?.Constructions;
                if(rows==null || rows.Length!=source.Queue.Length)return false;
                for(int i=0;i<rows.Length;i++)
                    if(rows[i].Id!=source.Queue[i] || rows[i].TileIndex!=source.QueueSites[i])return false;
                foreach(var entry in city.AvailableConstructions)
                {
                    var item=entry.ConstructibleDefinition;
                    if(item==null || !string.Equals(item.Name.ToString(),q.DefinitionName,StringComparison.OrdinalIgnoreCase))continue;
                    if(definition!=null || item.Name.ToString()!=q.DefinitionName || !entry.IsAvailable ||
                        entry.ProviderEmpireIndex!=-1 && entry.ProviderEmpireIndex!=viewer || !item.IsPositionable ||
                        !(item is ConstructibleActionDefinition action))return false;
                    definition=action;
                }
                if(definition==null || At==null)return false;
                var entity=SandboxAccess.TryGetSimulationEntity(q.SettlementGuid);
                if (!CompleteHumanStateExtractor.OwnsLiveSettlement(entity,SandboxAccess.TryGetSimMajorEmpire(viewer)) ||
                    !(Status?.GetValue(entity) is SettlementStatuses current) || current!=SettlementStatuses.City)return false;
                live=entity;
                return true;
            }

            internal static CityActionSitesAnswer Read(int viewer,CityActionSitesQuery q)
            {
                if (!Bind(viewer,q,out var owner,out var live,out var action))return null;
                var game=AISnapshots.Game;
                var world=AISnapshots.World;
                if(world?.Tiles==null || game?.ExplorationMap==null)return null;
                int frame=game.SandboxFrame;
                var kind=action.ConstructibleActionType;
                var cityId=new SimulationEntityGUID(q.SettlementGuid);
                RazeDistrictPlacementEvaluation raze=null;
                PlacementEvaluation result;
                if (kind==ConstructibleActionTypes.RazeDistrict && Raze!=null && game.VisibilityMap!=null)
                {
                    result=raze=new RazeDistrictPlacementEvaluation();
                    Raze.Invoke(Activator.CreateInstance(Evaluator),new object[]{cityId,viewer,raze});
                }
                else if (kind==ConstructibleActionTypes.UpgradeAdminCenterVisualAffinity && Renovate!=null)
                {
                    var eval=new PlacementEvaluation();
                    if (!SnapshotSyncHook.TryExecuteOnSandboxSyncThread(() =>
                    {
                        Renovate.Invoke(Activator.CreateInstance(Evaluator),new object[]{action,cityId,eval});
                        return true;
                    }, out bool ok) || !ok) return null;
                    result=eval;
                }
                else return null;
                int count=result.ValidTileCount;
                if(count<0 || result.ValidTiles==null || count>result.ValidTiles.Length ||
                    raze!=null && raze.ConditionFlagsPerValidTile?.Count!=count)return null;
                var sites=new List<CityActionSite>();
                var unique=new HashSet<int>();
                for (int i=0;i<count;i++)
                {
                    int tile=result.ValidTiles[i];
                    if (tile<0 || tile>=world.Tiles.Length || !unique.Add(tile))return null;
                    if (!CompleteHumanStateExtractor.IsVisibleCityPlacement(game,world,viewer,q.SettlementGuid,tile,out _) ||
                        raze!=null && (tile>=game.VisibilityMap.Length || !game.IsPositionVisibleFor(tile,viewer)))continue;
                    ulong key=0;
                    foreach(var district in owner.Districts)
                    {
                        if(district.TileIndex!=tile)continue;
                        if(key!=0 || raze==null && !district.IsAdministrativeDistrict)return null;
                        key=(ulong)district.SimulationEntityGUID;
                        if(key==0)return null;
                    }
                    if(key==0)return null;
                    var entity=SandboxAccess.TryGetRawSimulationEntityObject(key);
                    if(entity==null || !ReferenceEquals(At.Invoke(live,new object[]{tile}),entity))return null;
                    // The condition is positionally aligned to the native list before filtering.
                    string flags=raze==null ? null : NativeFlags.Describe(raze.ConditionFlagsPerValidTile[i]);
                    if(raze!=null && !FormationButtonChecks.Identifier(flags))return null;
                    sites.Add(new CityActionSite{TileIndex=tile,DistrictGuid=key,ConditionFlags=flags});
                }
                if(!Bind(viewer,q,out var latest,out var current,out var selected) || frame!=AISnapshots.Game.SandboxFrame ||
                    !ReferenceEquals(owner,latest) || !ReferenceEquals(live,current) || !ReferenceEquals(action,selected) ||
                    selected.ConstructibleActionType!=kind ||
                    !ReferenceEquals(game,AISnapshots.Game) || !ReferenceEquals(world,AISnapshots.World))return null;
                return new CityActionSitesAnswer{Selection=q,ResultFrame=frame,ActionType=kind.ToString(),Sites=sites};
            }
        }

        internal static CityActionSitesAnswer PreviewCityActionSites(int viewer,CityActionSitesQuery q)
        {
            if (q?.Source?.Valid(viewer)!=true)return null;
            CityActionSitesAnswer answer=null;
            try
            {
                return SnapshotSyncHook.TryExecuteOnSandboxSyncThread(
                    () => ActionSiteReader.Read(viewer, q), out answer) ? answer : null;
            }
            catch(Exception) { CaptureDiagnostics.Unavailable(); return null; }
        }
    }
}
