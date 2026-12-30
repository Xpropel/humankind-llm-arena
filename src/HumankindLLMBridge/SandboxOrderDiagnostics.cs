using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Amplitude;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Simulation;
using HarmonyLib;
using HumankindArena.Contracts;
using AISnapshots=Amplitude.Mercury.Interop.AI.Snapshots;

namespace HumankindLLMBridge
{
    internal static partial class OrderExecutor
    {
        // PostOrderTicket exposes only Result. A separate read may observe a later frame.
        // Never change the ticket's result, failure code, timing or message in this pass.
        private static void EnrichFailureOnMainThread(GameActionResultDto result,int seat,Order order,PlayerCommand command,
            Func<bool> stillCurrent)
        {
            try
            {
                List<OrderValidationReading> observed=null;
                int? frame=null;
                bool checkedState=MainThreadWork.TryRun(()=>
                {
                    if (!command.Current())return;
                    // Keep the raw ticket. Suppress optional path and destination
                    // validator probes when any step was or is outside this seat's sight.
                    bool RouteVisible()=>!(order is OrderGoTo route) ||
                        command.PathResult==PathResultStatus.Success.ToString() && route.AStarResults.StepCount>0 &&
                        CityRead.Locked(()=>CursorPathVisible(seat,route.AStarResults));
                    if (!RouteVisible() || order is OrderGoTo && (stillCurrent==null || !stillCurrent()))return;
                    if ((order is OrderArmySettle || order is OrderArmyConvertToCity || order is OrderGoToAndSettle) &&
                        (stillCurrent==null || !stillCurrent()))return;
                    int start=AISnapshots.Game.SandboxFrame;
                    var readings=SandboxOrderDiagnostics.Collect(seat,order);
                    // Additional probes require the exact formation, bilateral offer
                    // or selected terms bound by the original dispatch callback.
                    if (readings.Count==0)
                        SandboxOrderDiagnostics.ReadReviewed(readings,seat,order,stillCurrent);
                    if (command.Current() && AISnapshots.Game.SandboxFrame==start && RouteVisible())
                    {
                        frame=start;
                        observed=readings;
                    }
                },MainThreadWork.DefaultTimeoutMs,out _);
                if (!checkedState || observed==null || observed.Count==0)
                {
                    result.ValidationStatus="Unavailable";
                    return;
                }
                result.ValidationStatus="Rechecked";
                result.ValidationFrame=frame;
                result.ValidationReadings=observed;
                var flags=observed.Where(x=>x.Masks!=null).SelectMany(x=>x.Masks).ToList();
                if (flags.Count!=0)
                    result.EngineFailureFlags=flags.SelectMany(x=>x.Names).Distinct().ToList();
            }
            catch (Exception)
            {
                result.ValidationStatus="Unavailable";
            }
        }
    }

    internal static partial class SandboxOrderDiagnostics
    {
        internal static bool TryInvokeSync(MethodInfo method, object instance, object[] args, out object result)
        {
            result = null;
            if (method == null) return false;
            return SnapshotSyncHook.TryExecuteOnSandboxSyncThread(
                () => method.Invoke(instance, args),
                out result);
        }

        internal static object InvokeSync(MethodInfo method, object instance, object[] args)
        {
            return TryInvokeSync(method, instance, args, out object res) ? res : null;
        }

        internal static List<OrderValidationReading> Collect(int seat,Order order)
        {
            var rows=new List<OrderValidationReading>();
            void Read(string source,bool? accepted,List<EngineFlags> flags=null,ulong? unit=null)
            {
                if (!accepted.HasValue && flags==null)return;
                rows.Add(new OrderValidationReading{Source=source,Accepted=accepted,Masks=flags,OwnUnitId=unit});
            }
            void Flag(string source,object value,bool? accepted=null)
            {
                var flag=value as EngineFlags??NativeFlags.Read(value);
                Read(source,accepted,flag==null ? null : new List<EngineFlags>{flag});
            }
            void Validate(string agency)
            {
                var owner=SandboxAccess.TryGetSimMajorEmpire(seat);
                if (owner==null)return;
                var department=Field(owner.GetType(),agency)?.GetValue(owner);
                if (department==null)return;
                string name="Validate"+order.GetType().Name;
                var method=AccessTools.Method(department.GetType(),name,new[]{order.GetType()});
                if (method?.ReturnType==typeof(bool))
                    Read(agency+"."+name,InvokeSync(method,department,new object[]{order}) as bool?);
            }
            void Construction(ulong settlement,int? at=null,ulong? id=null,string name=null)
            {
                if (OwnedCity(seat,settlement)==null)return;
                Validate("DepartmentOfIndustry");
                var mask=NativeFlags.Read(ResolveCityFlag(seat,settlement,at,id,name,out int? provider));
                if (mask!=null)rows.Add(new OrderValidationReading
                {
                    Source=name==null ? "Construction.FailureFlags" : "AvailableConstruction.FailureFlags",
                    ProviderEmpireIndex=provider, Masks=new List<EngineFlags>{mask}
                });
            }
            void Claim(string name,bool remove)
            {
                if (SandboxWondersL1Access.ReadClaimCheck(seat,name,remove,out var valid,out var mask))
                    Flag(remove ? "CanUnclaimArtificialWonder" : "CanClaimArtificialWonder",mask,valid);
            }
            void Care(ulong army,SimulationEntityGUID[] ids,bool upgrade)
            {
                if (!OwnArmy(seat,army,out var actor,out _,out var units) || ids==null ||
                    ids.Any(id=>!units.ContainsKey(id)))return;
                Read("DepartmentOfDefense.Validate"+order.GetType().Name,CompleteHumanStateExtractor.ValidateCareOrder(seat,order));
                string method=upgrade?"ArmyActionHelper.FillUpgradeUnitsFailures":"ArmyActionHelper.FillHealUnitsFailures";
                Read(method,null,CompleteHumanStateExtractor.CareFlags(upgrade,actor,true));
                foreach (var id in ids)Read(method+"PerUnit",null,CompleteHumanStateExtractor.CareFlags(upgrade,units[id],false),id);
            }
            void Affinity(string source,string text)
            {
                if (!string.IsNullOrEmpty(text) && Enum.TryParse(text,out AffinityActionFailureFlags value))Flag(source,value);
            }

            // Only audited, read-only predicates. All data passed to a validator is seat-bound.
            switch(order)
            {
                case OrderTransferUnits x:ReadTransfer(rows,seat,x);break;
                case OrderHealUnits x:Care(x.EntityGUID,x.UnitGUIDs,false);break;
                case OrderUpgradeUnits x:Care(x.EntityGUID,x.UnitGUIDs,true);break;
                case OrderArmySettle x:ReadSettle(rows,seat,x.ArmyGUID,null,false,null);break;
                case OrderArmyConvertToCity x:ReadSettle(rows,seat,x.ArmyGUID,null,true,null);break;
                case OrderUseSettlerAbility x:ReadSettle(rows,seat,x.ArmyGUID,null,false,x.UnitGUID);break;
                case OrderGoToAndSettle x when LastStep(x) is int tile:
                    ReadSettle(rows,seat,x.SimulationEntityGUID,tile,x.ConvertIntoCity,null);break;
                case OrderGoToAndUseSettlerAbility x when LastStep(x) is int destination:
                    ReadSettle(rows,seat,x.SimulationEntityGUID,destination,false,x.UnitGUID);break;
                case OrderBuyoutAvailableConstructionWithPopulation pop:Construction(pop.SettlementGUID,name:pop.ConstructibleName.ToString());break;
                case OrderBuyoutAvailableConstruction x:Construction(x.SettlementGUID,name:x.ConstructibleName.ToString());break;
                case OrderBuyoutConstructionAt x:Construction(x.SettlementGUID,x.ConstructionIndex);break;
                case OrderBuyoutConstructionWithPopulationAt x:Construction(x.SettlementGUID,x.ConstructionIndex);break;
                case OrderBuyoutConstructionByGuid x:Construction(x.SettlementGUID,id:(ulong)x.ConstructionGUID);break;
                case OrderBuyoutConstructionWithPopulationByGuid x:Construction(x.SettlementGUID,id:(ulong)x.ConstructionGUID);break;
                case OrderEnqueueConstructible x:Construction(x.SettlementGUID,name:x.ConstructibleName.ToString());break;
                case OrderParticipateToEmpireWideConstruction x:Construction(x.SettlementGUID,name:x.ConstructibleName.ToString());break;
                case OrderClaimArtificialWonder x:Claim(x.ArtificialWonderName.ToString(),false);break;
                case OrderUnclaimArtificialWonder x:Claim(x.ArtificialWonderName.ToString(),true);break;
                case OrderStartEmpireWideConstruction x when x.WorldPosition.IsWorldPositionValid() &&
                    CityRead.Locked(()=>CompleteHumanStateExtractor.IsOwnConstructionSite(seat,x.WorldPosition.ToTileIndex())):
                    Validate("DepartmentOfIndustry");break;
                case OrderStealPopulationWithFarmerAffinity x when OwnedCity(seat,x.SettlementGUID)!=null:
                    if (SandboxAccess.TryGetFarmerStealPopDiagnostics(seat,x.SettlementGUID,out var farmer,out _,out _))
                        Affinity("AffinityActionHelper.StealPopulation",farmer);
                    break;
                case OrderRaiseSettlementReservistArmy x when OwnedCity(seat,x.SettlementGUID)!=null:
                    if (SandboxAccess.TryGetMilitaristRaiseMilitiaDiagnostics(seat,x.SettlementGUID,out var conscript,out _))
                        Affinity("AffinityActionHelper.RaiseReservists",conscript);
                    break;
                case OrderUseCulturalAffinity x when SandboxAccess.OwnExploredTerritory(seat,x.TerritoryIndex):
                    if (SandboxAccess.TryGetCulturalAffinityDiagnostics(seat,x.TerritoryIndex,out var culture,out _,out _))
                        Affinity("AffinityActionHelper.CulturalAffinity",culture);
                    break;
                case OrderToggleArmyStealTerritoryAction x when OwnArmy(seat,x.ArmyGUID,out _,out _,out _):
                    if (SandboxAccess.TryGetExpansionistAnnexDiagnostics(seat,x.ArmyGUID,out var annex,out _))
                        Affinity("AffinityActionHelper.StealTerritory",annex);
                    break;
                case OrderBattleSurrender x when x.EmpireIndex==seat:Validate("DepartmentOfBattles");break;
                case OrderBattleRetreat x when x.EmpireIndex==seat:Validate("DepartmentOfBattles");break;
                case OrderBattleSetAutoDeploy x when x.EmpireIndex==seat:Validate("DepartmentOfBattles");break;
                case OrderBattleSetForcedAIControl x when x.EmpireIndex==seat:Validate("DepartmentOfBattles");break;
            }
            if (rows.Count == 0) ReadCityAndEconomy(rows, seat, order);
            if (rows.Count == 0) ReadSocietyAndProgression(rows, seat, order);
            if (rows.Count == 0) ReadDiplomacyExpanded(rows, seat, order);
            if (rows.Count == 0) ReadMilitaryAndBattle(rows, seat, order);
            return rows;
        }
    }
}
