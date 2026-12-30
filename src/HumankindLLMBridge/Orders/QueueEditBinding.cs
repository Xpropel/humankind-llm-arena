using System;
using System.Collections.Generic;
using Amplitude;
using Amplitude.Mercury;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Sandbox;
using Amplitude.Mercury.Simulation;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using AISettlement=Amplitude.Mercury.Interop.AI.Entities.Settlement;

namespace HumankindLLMBridge
{
    internal static partial class OrderExecutor
    {
        // Capture the wire selection on the request thread. Only take the read lock
        // inside the final Unity dispatch check, and release it before posting.
        private static GameActionResultDto PostQueueEdit(int seat,int turn,string id,string type,Order order,
            Dictionary<string,string> args,ulong? settlement,int? source=null,int? destination=null,string named=null)
        {
            string expected=RequireString(args,QueueIdentity.Field);
            if (expected!=args[QueueIdentity.Field])throw new PlayerInputError("Invalid expectedQueue.");
            string load=activeCommand?.Load;
            bool Current()=>CityRead.Locked(()=>
            {
                try
                {
                    var actor=FindMajorEmpire(seat);
                    if (actor==null || actor.EmpireIndex!=seat)return false;
                    bool InRange(int size)=>(!source.HasValue || source>=0 && source<size) &&
                        (!destination.HasValue || destination>=0 && destination<size);
                    if(!settlement.HasValue)
                    {
                        var rows=actor.TechnologyQueue?.Technologies;
                        if(rows==null || !InRange(rows.Length))return false;
                        var names=new string[rows.Length];
                        for(int i=0;i<rows.Length;i++)names[i]=rows[i].TechnologyDefinition?.Name.ToString();
                        return (named==null || Array.IndexOf(names,named)>=0) &&
                            CompleteHumanStateExtractor.MatchesResearchQueue(seat,names,out var links) &&
                            expected==QueueIdentity.Encode(SandboxAccess.GameId,load,seat,turn,null,names,null,null,links);
                    }
                    AISettlement selected=null;
                    if (actor.Settlements==null)return false;
                    foreach(var city in actor.Settlements)
                    {
                        if(city==null || (ulong)city.SimulationEntityGUID!=settlement.Value)continue;
                        if(selected!=null || city.Empire?.EmpireIndex!=seat)return false;
                        selected=city;
                    }
                    var queue=selected?.ConstructionQueue?.Constructions;
                    if(queue==null || !InRange(queue.Length))return false;
                    var definitions=new string[queue.Length];
                    var ids=new ulong[queue.Length];
                    var sites=new int[queue.Length];
                    for(int i=0;i<queue.Length;i++)
                    {
                        definitions[i]=queue[i].ConstructibleDefinition?.Name.ToString();
                        ids[i]=queue[i].Id;
                        sites[i]=queue[i].TileIndex;
                    }
                    if (named != null)
                    {
                        int index = Array.IndexOf(definitions,named);
                        if (selected.SettlementStatus != SettlementStatuses.City || index < 0 || index != Array.LastIndexOf(definitions,named) ||
                            !(queue[index].ConstructibleDefinition is EmpireWideConstructionParticipationDefinition) ||
                            !(order is OrderRemoveConstructionsByName leave) ||
                            !SandboxLegalityAccess.CanLeaveProject(seat,settlement.Value,named,args[SharedProjectExit.Field],leave))
                            return false;
                    }
                    return expected==QueueIdentity.Encode(SandboxAccess.GameId,load,seat,turn,settlement,definitions,ids,sites) &&
                        SandboxOrderDiagnostics.MatchesCityQueue(seat,settlement.Value,definitions,ids,sites);
                }
                catch(Exception){CaptureDiagnostics.Unavailable();return false;}
            });
            return PostAndWaitOrder(seat,id,type,order,stillCurrent:Current);
        }
    }

    internal static partial class CompleteHumanStateExtractor
    {
        // The AI node's IsInQueue can lag the department. Use the department's
        // actual ordered indices, matching each to its current definition.
        internal static bool MatchesResearchQueue(int seat,string[] expected,out List<ResearchQueueLink> links)
        {
            links=null;
            var owner=SandboxAccess.TryGetSimMajorEmpire(seat);
            var science=owner==null?null:FiSimMajorDeptScience?.GetValue(owner);
            var queue=science==null?null:ScienceAccess.Queue?.GetValue(science);
            if(queue==null || !ReferenceEquals(owner,ResearchFields.Owner?.GetValue(science)) ||
                !ReferenceEquals(owner,ResearchFields.Entity?.GetValue(ResearchFields.Reference?.GetValue(queue),null)) ||
                !(ResearchFields.Frame?.GetValue(queue) is int frame) ||
                !(ScienceAccess.Links?.GetValue(queue) is System.Collections.IList dependencies) ||
                !(ScienceAccess.Indices?.GetValue(queue) is List<int> indices) ||
                indices.Count!=expected.Length || ScienceAccess.Technologies==null ||
                !(ScienceAccess.Data?.GetValue(ScienceAccess.Technologies.GetValue(science)) is Array data))return false;
            for(int i=0;i<indices.Count;i++)
            {
                int index=indices[i];
                if(index<0 || index>=data.Length)return false;
                object row=data.GetValue(index);
                if(row==null || !(ScienceAccess.Definition?.GetValue(row) is TechnologyDefinition definition) ||
                    definition.Name.ToString()!=expected[i] || !true.Equals(ScienceAccess.Enqueued?.GetValue(row)))return false;
            }
            links=new List<ResearchQueueLink>(dependencies.Count);
            foreach (var pair in dependencies)
            {
                if (!(ScienceAccess.Parent?.GetValue(pair) is int parent) ||
                    !(ScienceAccess.Child?.GetValue(pair) is int child))return false;
                int p=indices.IndexOf(parent),c=indices.IndexOf(child);
                if (p<0 || c<0)return false;
                links.Add(new ResearchQueueLink {Parent=expected[p],Child=expected[c]});
            }
            return ReferenceEquals(queue,ScienceAccess.Queue.GetValue(science)) &&
                frame.Equals(ResearchFields.Frame.GetValue(queue));
        }
    }

    internal static partial class SandboxOrderDiagnostics
    {
        // Simulation.Construction is internal even though these fields are public.
        // Bind on first use, after the enclosing type has initialized its native types.
        private static class EditFields
        {
            internal static readonly System.Reflection.FieldInfo Definition=Field(ConstructionType,"ConstructibleDefinition");
            internal static readonly System.Reflection.FieldInfo Position=Field(ConstructionType,"WorldPosition");
        }
        internal static bool MatchesCityQueue(int seat,ulong id,string[] names,ulong[] ids,int[] sites)
        {
            if(ConstructionType==null || QueueBindings.RowIdentity==null || EditFields.Definition==null ||
                EditFields.Position==null || names==null || ids==null || sites==null ||
                ids.Length!=names.Length || sites.Length!=names.Length)return false;
            object city=OwnedCity(seat,id);
            object queue=city==null?null:ReadReferenceEntity(FiSettlementConstructionQueue?.GetValue(city));
            var list=queue==null?null:FiConstructionQueueConstructions?.GetValue(queue);
            if(list==null || !(FiListOfStructLength?.GetValue(list) is int n) || n!=names.Length ||
                !(FiListOfStructData?.GetValue(list) is Array data) || data.Length<n)return false;
            for(int i=0;i<n;i++)
            {
                object row=data.GetValue(i);
                if(row==null || !ConstructionType.IsInstanceOfType(row) ||
                    !(QueueBindings.RowIdentity.GetValue(row) is ConstructionGUID key) || (ulong)key!=ids[i] ||
                    !(EditFields.Definition.GetValue(row) is ConstructibleDefinition definition) ||
                    definition.Name.ToString()!=names[i] ||
                    !(EditFields.Position.GetValue(row) is WorldPosition position))return false;
                // Same invalid-position marker as PresentationConstructionInfo.
                int tile=position.IsWorldPositionValid()?position.ToTileIndex():-1;
                if(tile!=sites[i])return false;
            }
            return true;
        }
    }
}
