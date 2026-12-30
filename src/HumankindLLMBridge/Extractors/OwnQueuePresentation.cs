using System;
using System.Reflection;
using Amplitude.Mercury.Interop;
using HarmonyLib;
using HumankindArena.Contracts;

namespace HumankindLLMBridge
{
    internal static partial class SandboxOrderDiagnostics
    {
        private static class QueueBindings
        {
            internal static readonly FieldInfo QueueCityOwner=SettlementType==null?null:AccessTools.Field(SettlementType,"Empire");
            internal static readonly FieldInfo CityFlagsField=SettlementType==null?null:AccessTools.Field(SettlementType,"CityFlags");
            internal static readonly FieldInfo LastConstructionField=ConstructionQueueType==null?null:AccessTools.Field(ConstructionQueueType,"LastConstructionInfo");
            internal static readonly FieldInfo RowIdentity=ConstructionType==null?null:AccessTools.Field(ConstructionType,"ConstructionGUID");
            internal static readonly FieldInfo QueueFrame=ConstructionQueueType==null?null:AccessTools.Field(ConstructionQueueType,
                "<Amplitude.Mercury.Simulation.ISimulationEntityWithFrame.Frame>k__BackingField");
            internal static readonly MethodInfo FillOwnQueue=FindQueueMethod();
            private static MethodInfo FindQueueMethod()
            {
                var queue=AccessTools.TypeByName("Amplitude.Mercury.Simulation.ConstructionQueue");
                return queue==null?null:AccessTools.Method(typeof(PresentationConstructionInfo),"FillConstructionInfoFor",
                    new[]{queue,typeof(PresentationConstructionInfo[]).MakeByRefType()});
            }
        }

        private static class BuyoutButtons
        {
            private static readonly Type Button=AccessTools.TypeByName("Amplitude.Mercury.UI.BuyoutConstructibleButton");
            internal static readonly MethodInfo Failures=Button==null?null:AccessTools.Method(Button,
                "ComputeBuyoutFailureFlags",new[]{typeof(PresentationConstructionInfo).MakeByRefType(),
                    typeof(Amplitude.Mercury.Data.Simulation.ActionType)});
        }

        private static bool? PopulationButtonVisible(PresentationConstructionInfo row)
        {
            if (!row.CanBeBoughtOutWithPopulation)return false;
            return ScenarioL1Access.AreAffinitiesEnabled();
        }

        // Under CityRead. Recheck the current row against the actual city screen's failure function.
        // FillConstructionInfoFor invokes native RPN buyout cost calculators; execute on Sandbox sync thread.
        internal static bool OwnBuyoutButtonReady(int viewer,ulong id,int index,ulong selected,string currency)
        {
            if (index!=0 || selected==0 || QueueBindings.FillOwnQueue==null || BuyoutButtons.Failures?.IsStatic!=true)return false;
            try
            {
                return SnapshotSyncHook.TryExecuteOnSandboxSyncThread(() =>
                {
                    var city=OwnedCity(viewer,id);
                    if(city==null)return false;
                    var queue=ReadReferenceEntity(FiSettlementConstructionQueue?.GetValue(city));
                    var list=queue==null?null:FiConstructionQueueConstructions?.GetValue(queue);
                    if(list==null || !(FiListOfStructLength?.GetValue(list) is int count) || count<=index ||
                        !(FiListOfStructData?.GetValue(list) is Array data) || data.Length<count ||
                        !(QueueBindings.RowIdentity?.GetValue(data.GetValue(index)) is Amplitude.Mercury.Simulation.ConstructionGUID key) ||
                        (ulong)key!=selected)return false;
                    var args=new object[]{queue,null};
                    QueueBindings.FillOwnQueue.Invoke(null,args);
                    if (!(args[1] is PresentationConstructionInfo[] rows) || rows.Length!=count)return false;
                    var row=rows[index];
                    if (row.QueueIndex!=index || row.SettlementSimulationEntityGUID!=id || row.EmpireIndex!=viewer ||
                        !row.IsInQueue || !ReferenceEquals(city,OwnedCity(viewer,id)))return false;
                    Amplitude.Mercury.Data.Simulation.ActionType action;
                    if(string.Equals(currency,"Money",StringComparison.OrdinalIgnoreCase) && row.CanBeBoughtOutWithMoney)
                        action=Amplitude.Mercury.Data.Simulation.ActionType.BuyoutWithMoney;
                    else if(string.Equals(currency,"Influence",StringComparison.OrdinalIgnoreCase) && row.CanBeBoughtOutWithInfluence)
                        action=Amplitude.Mercury.Data.Simulation.ActionType.BuyoutWithInfluence;
                    else if(string.Equals(currency,"Population",StringComparison.OrdinalIgnoreCase) && PopulationButtonVisible(row)==true)
                        action=Amplitude.Mercury.Data.Simulation.ActionType.BuyoutWithPopulation;
                    else return false;
                    return BuyoutButtons.Failures.Invoke(null,new object[]{row,action}) is
                        Amplitude.Mercury.Simulation.ConstructionFailureFlags flags && flags==Amplitude.Mercury.Simulation.ConstructionFailureFlags.None;
                }, out bool ready) && ready;
            }
            catch(Exception) { CaptureDiagnostics.Unavailable(); return false; }
        }

        // SettlementInfo has no queue frame. Its head is an independent snapshot,
        // never a credential for the private queue. Compare progress on the already
        // matched owner, city, queue index, definition and tile. Neither presentation's
        // default ConstructionFrame can establish freshness.
        internal static bool SameQueueHeadProgress(QueuePresentationDto row, PresentationConstructionInfo ui)
        {
            return row != null && row.ConstructionQueueFrame >= 0 &&
                row.ProductionCostExact.HasValue && row.ProductionCostExact == NativeValue.ExactPrice(ui.ProductionCost) &&
                row.ProductionInvestedExact.HasValue && row.ProductionInvestedExact == NativeValue.ExactPrice(ui.ProductionInvested) &&
                row.ProductionGainExact.HasValue && row.ProductionGainExact == NativeValue.Exact(ui.ProductionGain) &&
                row.Started == ui.IsStarted && row.Frozen == ui.IsFrozen;
        }

        // The same read used by the city screen. Use a private output array inside
        // the snapshot boundary. Never point the desktop cursor at a model's city.
        internal static void ReadQueuePresentation(int viewer,SettlementCompleteState city)
        {
            if (viewer<0 || city==null || city.ConstructionQueue==null)return;
            try
            {
                object settlement=TryGetLiveSettlement(city.SettlementGuid);
                var owner=SandboxAccess.TryGetSimMajorEmpire(viewer);
                if (owner==null || settlement==null ||
                    !ReferenceEquals(ReadReferenceEntity(QueueBindings.QueueCityOwner?.GetValue(settlement)),owner))return;
                var queue=ReadReferenceEntity(FiSettlementConstructionQueue?.GetValue(settlement));
                if (queue==null)return;
                if (QueueBindings.LastConstructionField?.GetValue(queue) is LastConstructionInfo lastInfo)
                {
                    string lastDef=lastInfo.ConstructionDefinitionName.ToString();
                    if (!string.IsNullOrEmpty(lastDef) && lastInfo.TileIndex>=0)
                    {
                        city.LastConstructionDefinitionName=lastDef;
                        city.LastConstructionTileIndex=lastInfo.TileIndex;
                    }
                }
                if (QueueBindings.CityFlagsField?.GetValue(settlement) is Amplitude.Mercury.Simulation.CityFlags cityFlags)
                    city.MainBoroughRazedFlag=(cityFlags & (Amplitude.Mercury.Simulation.CityFlags)128)!=0;
                // The native settlement synchronizer reads this queue stamp independently
                // of the presentation array. Zero is valid only when actually read.
                if (!(QueueBindings.QueueFrame?.GetValue(queue) is int frame) || frame < 0)return;
                var list=FiConstructionQueueConstructions?.GetValue(queue);
                int n=city.ConstructionQueue.Count;
                if (list==null || !(FiListOfStructLength?.GetValue(list) is int count) || count!=n)return;
                var data=FiListOfStructData?.GetValue(list) as Array;
                bool SameQueue()
                {
                    if (!ReferenceEquals(SandboxAccess.TryGetSimMajorEmpire(viewer),owner) ||
                        !ReferenceEquals(TryGetLiveSettlement(city.SettlementGuid),settlement) ||
                        !ReferenceEquals(ReadReferenceEntity(QueueBindings.QueueCityOwner.GetValue(settlement)),owner) ||
                        !ReferenceEquals(ReadReferenceEntity(FiSettlementConstructionQueue.GetValue(settlement)),queue))return false;
                    var current=FiConstructionQueueConstructions.GetValue(queue);
                    return current!=null && FiListOfStructLength.GetValue(current) as int? == count &&
                        ReferenceEquals(FiListOfStructData?.GetValue(current),data) &&
                        QueueBindings.QueueFrame?.GetValue(queue) is int currentFrame && currentFrame==frame;
                }
                if (n>0 && (data==null || data.Length<n || QueueBindings.RowIdentity==null))return;
                bool SameEntry(int i) =>
                    QueueBindings.RowIdentity.GetValue(data.GetValue(i)) is Amplitude.Mercury.Simulation.ConstructionGUID key &&
                    (ulong)key!=0 && city.ConstructionQueue[i].QueueIndex==i &&
                    city.ConstructionQueue[i].ConstructionId==(ulong)key;
                var ids=new System.Collections.Generic.HashSet<ulong>();
                for (int i=0;i<n;i++)
                    if (!SameEntry(i) || !ids.Add(city.ConstructionQueue[i].ConstructionId))return;
                if (!SameQueue())return;
                if (n==0 || QueueBindings.FillOwnQueue==null)
                {
                    city.ObservedConstructionQueueLength=count;
                    return;
                }
                if (!SnapshotSyncHook.IsOnSandboxSyncThread)return;
                var args=new object[]{queue,null};
                QueueBindings.FillOwnQueue.Invoke(null,args);
                if (!(args[1] is PresentationConstructionInfo[] rows) || rows.Length!=n || !SameQueue())return;
                for (int i=0;i<n;i++)
                {
                    var q=city.ConstructionQueue[i];
                    var r=rows[i];
                    if (!SameEntry(i) || r.SettlementSimulationEntityGUID!=city.SettlementGuid || r.EmpireIndex!=viewer ||
                        r.QueueIndex!=i || !r.IsInQueue ||
                        r.ConstructibleDefinitionName.ToString()!=q.DefinitionName || r.TileIndex!=q.TargetTileIndex)return;
                }
                if (!SameQueue())return;
                city.ObservedConstructionQueueLength=count;
                for (int i=0;i<n;i++)
                {
                    var q=city.ConstructionQueue[i];
                    var r=rows[i];
                    q.Presentation=new QueuePresentationDto
                    {
                        MoneyAllowed=r.CanBeBoughtOutWithMoney,MoneyAffordable=r.CanAffordMoneyBuyout,
                        PopulationAllowed=r.CanBeBoughtOutWithPopulation,PopulationAffordable=r.CanAffordPopulationBuyout,
                        PopulationButtonVisible=i==0 ? PopulationButtonVisible(r) : (bool?)null,
                        InfluenceAllowed=r.CanBeBoughtOutWithInfluence,InfluenceAffordable=r.CanAffordInfluenceBuyout,
                        InfluenceCost=r.CanBeBoughtOutWithInfluence?NativeValue.Price(r.InfluenceBuyoutCost):null,
                        InfluenceCostExact=r.CanBeBoughtOutWithInfluence?NativeValue.ExactPrice(r.InfluenceBuyoutCost):null,
                        InitialPopulationCost=r.PopulationCost,
                        ConstructionQueueFrame=frame,FailureFlags=NativeFlags.Describe(r.FailureFlags),
                        ProductionCostExact=NativeValue.ExactPrice(r.ProductionCost),
                        ProductionInvestedExact=NativeValue.ExactPrice(r.ProductionInvested),
                        ProductionGainExact=NativeValue.Exact(r.ProductionGain),
                        InitialPopulationAffordable=r.CanAffordPopulationCost,Started=r.IsStarted,Frozen=r.IsFrozen,
                        PopulationBuyoutIndustry=NativeValue.Number(r.PopulationBuyoutIndustryProduced),
                        ProductionGain=NativeValue.Number(r.ProductionGain),
                        RemainingProductionTurns=NativeValue.FiniteTurns(r.NumberOfRemainingProductionTurn),
                        ProductionTurns=NativeValue.FiniteTurns(r.NumberOfProductionTurns)
                    };
                    if (r.NumberOfRemainingProductionTurn >= 0 && r.NumberOfRemainingProductionTurn != int.MaxValue)
                        q.TurnsRemainingEstimate = r.NumberOfRemainingProductionTurn;
                    q.BuyoutMoneyCost=r.CanBeBoughtOutWithMoney?NativeValue.Price(r.BuyoutCost):null;
                    q.BuyoutMoneyExact=r.CanBeBoughtOutWithMoney?NativeValue.ExactPrice(r.BuyoutCost):null;
                    q.BuyoutPopulationCost=q.Presentation.PopulationButtonVisible==true?NativeValue.Price(r.PopulationBuyoutCost):null;
                    q.BuyoutPopulationExact=q.Presentation.PopulationButtonVisible==true?NativeValue.ExactPrice(r.PopulationBuyoutCost):null;
                }
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); /* Retain own synchronized costs when the UI read is unavailable. */ }
        }
    }
}
