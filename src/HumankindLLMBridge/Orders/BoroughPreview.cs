using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Amplitude.Mercury.Data.Simulation;
using HarmonyLib;
using HumankindArena.Contracts;
using AISnapshots=Amplitude.Mercury.Interop.AI.Snapshots;
using AISettlement=Amplitude.Mercury.Interop.AI.Entities.Settlement;

namespace HumankindLLMBridge
{
    internal static partial class OrderExecutor
    {
        private static AISettlement PlacementOwner(int seat,DistrictPlacementPreviewRequestDto query) =>
            PlacementOwner(seat,query,out _);

        private static AISettlement PlacementOwner(int seat,DistrictPlacementPreviewRequestDto query,out string issue)
        {
            issue="ScopeChanged";
            var scope=query?.Scope;
            if(scope==null || !scope.Valid(seat) || query.SettlementGuid==0 ||
                query.BreakdownColumn.HasValue!=query.BreakdownRow.HasValue ||
                string.IsNullOrWhiteSpace(query.DistrictDefinitionName) || !SnapshotSyncHook.MatchesLoad(scope.Load) ||
                scope.Game!=SandboxAccess.GameId || AISnapshots.Game?.Turn!=scope.Turn)return null;
            issue="FrameBehind";
            if (AISnapshots.Game.SandboxFrame<scope.Frame)return null;
            issue="CityUnavailable";
            var owned=FindMajorEmpire(seat)?.Settlements;
            if(owned==null)return null;
            foreach (var city in owned)
            {
                if (city==null || (ulong)city.SimulationEntityGUID!=query.SettlementGuid ||
                    city.Empire?.EmpireIndex!=seat || city.AvailableConstructions==null)continue;
                issue="QueueChanged";
                var queue=city.ConstructionQueue?.Constructions;
                int queueLen = queue != null ? queue.Length : 0;
                if (queueLen != scope.Queue.Length) return null;
                for (int j=0;j<scope.Queue.Length;j++)
                    if(queue[j].Id!=scope.Queue[j] || queue[j].TileIndex!=scope.QueueSites[j])return null;
                issue="DefinitionChanged";
                bool found=false;
                foreach(var c in city.AvailableConstructions)
                {
                    if(!(c.ConstructibleDefinition is DistrictDefinition def) || !def.IsPositionable ||
                        def.Name.ToString()!=query.DistrictDefinitionName)continue;
                    // An empire project must use its own cursor and its claim/radius checks.
                    if (found || def is EmpireWideConstructionDefinition)return null;
                    found=true;
                }
                if (!found)return null;
                issue=null;
                return city;
            }
            return null;
        }

        // Read complete own borough membership, on the Unity thread. An omitted group
        // means unknown. Never fill it from another empire, an unexplored district or a
        // settlement that has since been captured. Does not change the simulation.
        private static class BoroughPreview
        {
            private static readonly Type District=AccessTools.TypeByName("Amplitude.Mercury.Simulation.District");
            private static readonly Type Borough=AccessTools.TypeByName("Amplitude.Mercury.Simulation.Borough");
            private static readonly Type Settlement=AccessTools.TypeByName("Amplitude.Mercury.Simulation.Settlement");
            private static readonly FieldInfo Group=District==null?null:AccessTools.Field(District,"Borough");
            private static readonly FieldInfo Definition=District==null?null:AccessTools.Field(District,"DistrictDefinition");
            private static readonly FieldInfo Members=Borough==null?null:AccessTools.Field(Borough,"Districts");
            private static readonly FieldInfo Extend=Borough==null?null:AccessTools.Field(Borough,"CanBeExtended");
            private static readonly MethodInfo At=Settlement==null?null:AccessTools.Method(Settlement,"GetDistrictAt",new[]{typeof(int)});

            internal static BoroughLayout Query(AISettlement city,int seat,ulong id)
            {
                try
                {
                    if (city?.Districts==null || city.AvailableConstructions==null ||
                        Group==null || Definition==null || Members==null || Extend==null || At==null)return null;
                    var sim=SandboxAccess.TryGetRawSimulationEntityObject(id);
                    if (sim==null || !Settlement.IsInstanceOfType(sim))return null;
                    var map=new BoroughLayout();
                    void Rule(DistrictDefinition def)
                    {
                        if (def==null)return;
                        var key=def.Name.ToString();
                        switch(def.BoroughPrerequisite.ExtensionRules.ToString())
                        {
                            case "BuildInExtendableBorough":
                                if(!map.NeedsExtension.Contains(key))map.NeedsExtension.Add(key);
                                break;
                            case "NoConstraint":
                                if(!map.Unrestricted.Contains(key))map.Unrestricted.Add(key);
                                break;
                        }
                    }
                    foreach (var c in city.AvailableConstructions)
                        Rule(c.ConstructibleDefinition as DistrictDefinition);
                    if (city.ConstructionQueue?.Constructions!=null)
                        foreach (var q in city.ConstructionQueue.Constructions)
                            Rule(q.ConstructibleDefinition as DistrictDefinition);

                    var groups=new Dictionary<object,BoroughGroup>();
                    var seen=new Dictionary<object,int>();
                    foreach(var row in city.Districts)
                    {
                        int site=row.TileIndex;
                        if (!(row.ConstructibleDefinition is DistrictDefinition listed) ||
                            !CompleteHumanStateExtractor.IsVisibleCityPlacement(AISnapshots.Game,AISnapshots.World,
                                seat,id,site,out _))continue;
                        object entity=SandboxAccess.TryGetRawSimulationEntityObject(row.SimulationEntityGUID);
                        if(entity==null || !District.IsInstanceOfType(entity) ||
                            !ReferenceEquals(At.Invoke(sim,new object[]{site}),entity))continue;
                        object group=Group.GetValue(entity);
                        if(group==null || !(Definition.GetValue(entity) is DistrictDefinition current) ||
                            current.Name.ToString()!=listed.Name.ToString() ||
                            current.AllowBoroughExtension!=listed.AllowBoroughExtension)continue;
                        if(seen.ContainsKey(entity))return null;
                        seen[entity]=site;
                        if(!groups.TryGetValue(group,out var part))
                        {
                            part=new BoroughGroup{CanExtend=(bool)Extend.GetValue(group)};
                            groups.Add(group,part);
                        }
                        part.Sites.Add(site);
                        if(current.AllowBoroughExtension)part.Contributors.Add(site);
                    }
                    foreach(var pair in groups)
                    {
                        var block=pair.Value;
                        if(!(Members.GetValue(pair.Key) is IList all) || all.Count!=block.Sites.Count ||
                            (block.Contributors.Count>0)!=block.CanExtend)continue;
                        var left=new HashSet<int>(block.Sites);
                        foreach(var obj in all)
                            if(obj==null || !seen.TryGetValue(obj,out int tile) || !left.Remove(tile))return null;
                        if(left.Count!=0)continue;
                        block.Sites.Sort();
                        block.Contributors.Sort();
                        map.Groups.Add(block);
                    }
                    return map;
                }
                catch (Exception)
                {
                    CaptureDiagnostics.Unavailable();
                    return null;
                }
            }
        }
    }
}
