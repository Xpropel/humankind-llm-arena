using System;
using System.Reflection;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Simulation;
using HarmonyLib;
using HumankindArena.Contracts;
using AISnapshots=Amplitude.Mercury.Interop.AI.Snapshots;

namespace HumankindLLMBridge
{
    internal static partial class CompleteHumanStateExtractor
    {
        // These four validators inspect the selected settlement, availability
        // and native failure mask. They do not post, prepare or process orders.
        private sealed class CityAbilityValidator
        {
            private readonly FieldInfo department,owner,major;
            private readonly MethodInfo validate;
            private CityAbilityValidator(string field,string name,Type order,bool usesMajor)
            {
                var actor=AccessTools.TypeByName("Amplitude.Mercury.Simulation.MajorEmpire");
                department=actor==null?null:AccessTools.Field(actor,field);
                if(department==null)return;
                var type=department.FieldType;
                owner=AccessTools.Field(type,"Empire");
                major=usesMajor?AccessTools.Field(type,"majorEmpire"):owner;
                validate=AccessTools.Method(type,name,new[]{order});
            }

            internal static readonly CityAbilityValidator Migration=new CityAbilityValidator(
                "DepartmentOfTheInterior","ValidateOrderStealPopulationWithFarmerAffinity",typeof(OrderStealPopulationWithFarmerAffinity),true);
            internal static readonly CityAbilityValidator Levy=new CityAbilityValidator(
                "DepartmentOfDefense","ValidateOrderRaiseSettlementReservistArmy",typeof(OrderRaiseSettlementReservistArmy),false);
            internal static readonly CityAbilityValidator Industry=new CityAbilityValidator(
                "DepartmentOfIndustry","ValidateOrderToggleIndustryModeAt",typeof(OrderToggleIndustryModeAt),true);
            internal static readonly CityAbilityValidator Science=new CityAbilityValidator(
                "DepartmentOfScience","ValidateOrderToggleScienceModeAt",typeof(OrderToggleScienceModeAt),true);

            internal bool? Read(EmpireCompleteHumanView view,SettlementCompleteState city,object order)
            {
                try
                {
                    int seat=view.Meta.EmpireIndex;
                    var snapshot=AISnapshots.Game;
                    var actor=SandboxAccess.TryGetSimMajorEmpire(seat);
                    var target=SandboxAccess.TryGetSimulationEntity(city.SettlementGuid);
                    var source=actor==null?null:department?.GetValue(actor);
                    if (snapshot==null || target==null || source==null || validate==null)return null;
                    bool Bound()=>ReferenceEquals(snapshot,AISnapshots.Game) && snapshot.Turn==view.Meta.Turn &&
                        snapshot.SandboxFrame==view.Meta.SandboxFrame && ReferenceEquals(actor,SandboxAccess.TryGetSimMajorEmpire(seat)) &&
                        ReferenceEquals(source,department.GetValue(actor)) && ReferenceEquals(actor,owner?.GetValue(source)) &&
                        ReferenceEquals(actor,major?.GetValue(source)) && OwnsLiveSettlement(target,actor) &&
                        TryGetUnitGuid(target)==city.SettlementGuid &&
                        ReferenceEquals(target,SandboxAccess.TryGetSimulationEntity(city.SettlementGuid)) &&
                        ReadControlledCityIdentity(target,city.TileIndex,out var flags,out int original) &&
                        flags==city.CityFlags && DiplomaticViewerRules.KnownMajorOrUnknown(view.Meta,original)==city.OriginalEmpireIndex;
                    if (!Bound())return null;
                    var valid=validate.Invoke(source,new[]{order}) as bool?;
                    return Bound()?valid:null;
                }
                catch (Exception) { SocietyRead.Unavailable(); return null; }
            }
        }

        private static bool? ReadCityAbilityOrder(EmpireCompleteHumanView view,SettlementCompleteState city,string key)
        {
            if (city==null || city.Status!="City" || city.SettlementGuid==0)return null;
            var id=new SimulationEntityGUID(city.SettlementGuid);
            switch (key)
            {
                case AffinityGuard.Farmer:return CityAbilityValidator.Migration.Read(view,city,
                    new OrderStealPopulationWithFarmerAffinity{SettlementGUID=id});
                case AffinityGuard.Militarist:return CityAbilityValidator.Levy.Read(view,city,
                    new OrderRaiseSettlementReservistArmy{SettlementGUID=id});
                case AffinityGuard.Builder:return CityAbilityValidator.Industry.Read(view,city,
                    new OrderToggleIndustryModeAt{SettlementGUID=id});
                case AffinityGuard.Scientist:return CityAbilityValidator.Science.Read(view,city,
                    new OrderToggleScienceModeAt{SettlementGUID=id});
                default:return null;
            }
        }
    }
}
