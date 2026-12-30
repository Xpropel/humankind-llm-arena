using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Amplitude;
using Amplitude.Mercury;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Simulation;
using HarmonyLib;
using HumankindArena.Contracts;
using AISnapshots=Amplitude.Mercury.Interop.AI.Snapshots;

namespace HumankindLLMBridge
{
    internal static partial class SandboxOrderDiagnostics
    {
        private static readonly Type SettlementType=AccessTools.TypeByName("Amplitude.Mercury.Simulation.Settlement");
        private static readonly Type ConstructionType=AccessTools.TypeByName("Amplitude.Mercury.Simulation.Construction");
        private static readonly Type ConstructionQueueType=AccessTools.TypeByName("Amplitude.Mercury.Simulation.ConstructionQueue");
        private static readonly Type ArmyType=AccessTools.TypeByName("Amplitude.Mercury.Simulation.Army");
        private static readonly Type UnitType=AccessTools.TypeByName("Amplitude.Mercury.Simulation.Unit");
        private static readonly Type ActionHelper=AccessTools.TypeByName("Amplitude.Mercury.Simulation.ArmyActionHelper");
        private static readonly FieldInfo FiSettlementConstructionQueue=Field(SettlementType,"ConstructionQueue");
        private static readonly FieldInfo FiConstructionQueueConstructions=Field(ConstructionQueueType,"Constructions");
        private static readonly FieldInfo FiListOfStructLength=Field(FiConstructionQueueConstructions?.FieldType,"Length");
        private static readonly FieldInfo FiListOfStructData=Field(FiConstructionQueueConstructions?.FieldType,"Data");
        private static FieldInfo Field(Type type,string name)=>type==null?null:AccessTools.Field(type,name);
        private static object ReadReferenceEntity(object reference) =>
            reference?.GetType().GetProperty("Entity",BindingFlags.Instance|BindingFlags.Public)?.GetValue(reference,null);

        private static object TryGetLiveSettlement(ulong id)
        {
            var obj=SandboxAccess.TryGetSimulationEntity(id);
            return SettlementType?.IsInstanceOfType(obj)==true ? obj : null;
        }

        private static object OwnedCity(int viewer,ulong guid)
        {
            var city=TryGetLiveSettlement(guid);
            var owner=SandboxAccess.TryGetSimMajorEmpire(viewer);
            return owner!=null && city!=null && ReferenceEquals(owner,
                ReadReferenceEntity(QueueBindings.QueueCityOwner?.GetValue(city))) ? city : null;
        }

        private static bool OwnArmy(int seat,ulong id,out object army,out int tile,out Dictionary<ulong,object> units)
        {
            army=SandboxAccess.TryGetSimulationEntity(id);
            units=null;
            tile=-1;
            if (ArmyType?.IsInstanceOfType(army)!=true ||
                !(AccessTools.Field(ArmyType,"WorldPosition")?.GetValue(army) is WorldPosition position) ||
                !position.IsWorldPositionValid())return false;
            tile=position.ToTileIndex();
            return CompleteHumanStateExtractor.TryOwnCollection(seat,id,tile,false,out units);
        }

        private static bool Visible(int seat,int tile)
        {
            var game=AISnapshots.Game;
            return game?.ExplorationMap!=null && tile>=0 && tile<game.ExplorationMap.Length &&
                game.IsPositionExploredFor(tile,seat) && game.IsPositionVisibleFor(tile,seat);
        }

        private static int? LastStep(OrderGoTo order)
        {
            var path=order.AStarResults;
            return path.StepCount>0 && path.StepCount<=(path.Steps?.Length??0)
                ? (int?)path.Steps[path.StepCount-1].TileIndex : null;
        }

        private static bool KnownConstructionProvider(int viewer,int provider)
        {
            var empires=AISnapshots.Game?.MajorEmpires;
            if (empires==null || provider<0)return false;
            foreach(var me in empires)
            {
                if(me?.EmpireIndex!=viewer || me.EmbassiesByEmpireIndex==null ||
                    provider>=me.EmbassiesByEmpireIndex.Length)continue;
                var link=me.EmbassiesByEmpireIndex[provider];
                return link!=null && link.OwnerEmpireIndex==viewer && link.OtherEmpireIndex==provider && link.IsKnown;
            }
            return false;
        }

        private static object ResolveCityFlag(int viewer,ulong settlement,int? position,ulong? id,string name,out int? providerEmpireIndex)
        {
            providerEmpireIndex=null;
            object city=OwnedCity(viewer,settlement);
            if (city==null)return null;
            if (position.HasValue || id.HasValue)
            {
                var queue=ReadReferenceEntity(FiSettlementConstructionQueue?.GetValue(city));
                var list=queue==null ? null : FiConstructionQueueConstructions?.GetValue(queue);
                if (list==null || !(FiListOfStructLength?.GetValue(list) is int n) ||
                    !(FiListOfStructData?.GetValue(list) is Array data) || n<0 || n>data.Length)return null;
                object result=null;
                for (int i=0;i<n;i++)
                {
                    if (position.HasValue && position!=i)continue;
                    var row=data.GetValue(i);
                    if (row==null || !(QueueBindings.RowIdentity?.GetValue(row) is ConstructionGUID guid) ||
                        id.HasValue && (ulong)guid!=id.Value) continue;
                    if (result!=null)return null;
                    result=Field(ConstructionType,"FailureFlags")?.GetValue(row);
                }
                return result;
            }
            if (string.IsNullOrEmpty(name) ||
                !(Field(SettlementType,"AvailableConstructions")?.GetValue(city) is Array catalog) ||
                !(Field(SettlementType,"AvailableConstructionsCount")?.GetValue(city) is int count) ||
                count<0 || count>catalog.Length)return null;
            object mask=null;
            for (int i=0;i<count;i++)
            {
                var item=catalog.GetValue(i);
                if (item==null)continue;
                var t=item.GetType();
                var definition=Field(t,"ConstructibleDefinition")?.GetValue(item) as Amplitude.Mercury.Data.Simulation.ConstructibleDefinition;
                string observed=definition?.Name.ToString()??Field(t,"ConstructibleDefinitionName")?.GetValue(item)?.ToString();
                if (observed!=name)continue;
                // Orders carry a name, not a provider. Multiple rows with the
                // same name cannot be attributed even if only one has a mask.
                if (providerEmpireIndex.HasValue || !(Field(t,"ProviderEmpireIndex")?.GetValue(item) is int provider) ||
                    provider < -1 || provider >= 0 && provider != viewer &&
                    !CityRead.Locked(()=>KnownConstructionProvider(viewer,provider)))return null;
                providerEmpireIndex=provider;
                mask=Field(t,"FailureFlags")?.GetValue(item);
            }
            return mask;
        }

        private static MethodInfo ArmyHelper(string name,params Type[] signature) =>
            ActionHelper==null || signature.Any(t=>t==null)?null:AccessTools.Method(ActionHelper,name,signature);

        private static void FormationCheck(List<OrderValidationReading> dest,string method,object[] args,
            int index,ulong? unit,params Type[] signature)
        {
            var check=ArmyHelper(method,signature);
            if (check==null)return;
            object accepted=check.Invoke(null,args);
            if (!(args[index] is ArmyActionFailureFlags flags))return;
            var readings=OrderExecutor.PlayerFlags(flags);
            if (readings==null)return;
            var row=new OrderValidationReading{Source="ArmyActionHelper."+method,Accepted=accepted as bool?,
                OwnUnitId=unit,Masks=readings};
            if (args.Length>index+1 && args[index+1] is PathArmyActionConditionFlags conditions)
                row.Conditions=NativeFlags.Read(conditions);
            dest.Add(row);
        }

        private static readonly Type FlagRef=typeof(ArmyActionFailureFlags).MakeByRefType();
        private static readonly Type CostRef=typeof(FixedPoint).MakeByRefType();

        private static void ReadSettle(List<OrderValidationReading> dest,int viewer,ulong id,int? at,bool convert,ulong? settler)
        {
            if (!OwnArmy(viewer,id,out var army,out int origin,out var live))return;
            int tile=at??origin;
            if (!Visible(viewer,tile))return;
            int start=dest.Count;
            object[] camp=null;
            if (settler.HasValue)
            {
                if (!live.TryGetValue(settler.Value,out var unit))return;
                FormationCheck(dest,"FillSettlerAbilityFailures",new object[]{army,tile,ArmyActionFailureFlags.None},
                    2,null,ArmyType,typeof(int),FlagRef);
                FormationCheck(dest,"FillSettlerAbilityFailuresPerUnit",new object[]{army,unit,ArmyActionFailureFlags.None},
                    2,settler,ArmyType,UnitType,FlagRef);
            }
            else if (convert)
                FormationCheck(dest,"FillFoundCityFailures",new object[]{army,new WorldPosition(tile),ArmyActionFailureFlags.None},
                    2,null,ArmyType,typeof(WorldPosition),FlagRef);
            else
            {
                // CampPlacementEvaluation.UpdateCurrentPosition and both settlement
                // validators use these exact three by-ref outputs in this order.
                camp=new object[]{army,tile,ArmyActionFailureFlags.None,null,null,null};
                FormationCheck(dest,"FillCreateCampFailures",camp,2,null,ArmyType,typeof(int),
                    FlagRef,CostRef,CostRef,CostRef);
            }
            if (!settler.HasValue && dest.Count>start)
            {
                var masks=dest[start].Masks;
                bool known=masks!=null && masks.Any(p=>p.Names.Contains("NoPOIAllowed")) &&
                    CompleteHumanStateExtractor.VisibleSiteDeposit(viewer,tile);
                if (!HumankindArena.PlayerScope.SettlementSiteScope.Disclosable(masks,known))
                    dest.RemoveRange(start,dest.Count-start);
                else if (camp!=null && dest.Count==start+1)
                    dest[start].CampPrice=ObserveCampPrice(camp,viewer,id,tile,masks);
            }
        }

        private static void ReadTransfer(List<OrderValidationReading> rows,int viewer,OrderTransferUnits order)
        {
            if (!OwnArmy(viewer,order.SourceArmyGUID,out var source,out _,out var members) ||
                !OwnArmy(viewer,order.TargetArmyGUID,out _,out var tile,out _) || !Visible(viewer,tile) ||
                order.UnitGUIDsToSplit==null || order.UnitGUIDsToSplit.Any(id=>!members.ContainsKey(id)))return;
            var ids=order.UnitGUIDsToSplit.ToArray();
            FormationCheck(rows,"FillTransferUnitFailures_SourcePart",new object[]{source,ArmyActionFailureFlags.None},
                1,null,ArmyType,FlagRef);
            FormationCheck(rows,"FillTransferUnitFailures_TargetPart",
                new object[]{source,tile,ids.Length,ids,ArmyActionFailureFlags.None,default(PathArmyActionConditionFlags)},
                4,null,ArmyType,typeof(int),typeof(int),typeof(SimulationEntityGUID[]).MakeByRefType(),FlagRef,
                typeof(PathArmyActionConditionFlags).MakeByRefType());
            foreach (var unit in order.UnitGUIDsToSplit)
                FormationCheck(rows,"FillTransferUnitFailuresPerUnit",new object[]{members[unit],ArmyActionFailureFlags.None},
                    1,(ulong)unit,UnitType,FlagRef);
        }
    }
}
