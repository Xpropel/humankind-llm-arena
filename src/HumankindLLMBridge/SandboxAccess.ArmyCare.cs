using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Amplitude;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Simulation;
using HarmonyLib;
using HumankindArena.Contracts;

namespace HumankindLLMBridge
{
    internal static partial class CompleteHumanStateExtractor
    {
        private static class CareBindings
        {
            private static readonly Type Helper=AccessTools.TypeByName("Amplitude.Mercury.Simulation.ArmyActionHelper");
            private static readonly Type SquadronHelper=AccessTools.TypeByName("Amplitude.Mercury.Simulation.SquadronActionHelper");
            private static readonly Type UnitCollectionType=AccessTools.TypeByName("Amplitude.Mercury.Simulation.UnitCollection");
            private static readonly Type Defense=AccessTools.TypeByName("Amplitude.Mercury.Simulation.DepartmentOfDefense");
            internal static readonly FieldInfo Department=MajorEmpireSimType==null ? null :
                AccessTools.Field(MajorEmpireSimType,"DepartmentOfDefense");
            internal static readonly PropertyInfo CollectionLockedByBattle=UnitCollectionType==null ? null :
                AccessTools.Property(UnitCollectionType,"IsLockedByBattle");
            internal static readonly MethodInfo ValidateHeal=Defense==null ? null :
                AccessTools.Method(Defense,"ValidateOrderHealUnits",new[]{typeof(OrderHealUnits)});
            internal static readonly MethodInfo ValidateUpgrade=Defense==null ? null :
                AccessTools.Method(Defense,"ValidateOrderUpgradeUnits",new[]{typeof(OrderUpgradeUnits)});
            internal static readonly MethodInfo Price=DeptTreasuryType==null || UnitSimType==null ? null :
                AccessTools.Method(DeptTreasuryType,"GetHealCost",new[]{UnitSimType});
            internal static readonly MethodInfo CanAfford=DeptTreasuryType==null ? null :
                AccessTools.Method(DeptTreasuryType,"CanAfford",new[]{typeof(FixedPoint)});
            internal static readonly MethodInfo HealFormation=Read("FillHealUnitsFailures",true);
            internal static readonly MethodInfo HealUnit=Read("FillHealUnitsFailuresPerUnit",false);
            internal static readonly MethodInfo UpgradeFormation=Read("FillUpgradeUnitsFailures",true);
            internal static readonly MethodInfo UpgradeUnit=Read("FillUpgradeUnitsFailuresPerUnit",false);
            internal static readonly MethodInfo SquadronHealFormation=SquadronHelper==null || AirCollectionType==null ? null :
                AccessTools.Method(SquadronHelper,"FillHealUnitsFailures",
                    new[]{AirCollectionType,typeof(SquadronActionFailureFlags).MakeByRefType(),typeof(FixedPoint).MakeByRefType()});
            internal static readonly MethodInfo SquadronUpgradeFormation=SquadronHelper==null || AirCollectionType==null ? null :
                AccessTools.Method(SquadronHelper,"FillUpgradeUnitsFailures",
                    new[]{AirCollectionType,typeof(SquadronActionFailureFlags).MakeByRefType()});
            internal static readonly MethodInfo SquadronHealUnit=ReadSquadron("FillHealUnitsFailuresPerUnit");
            internal static readonly MethodInfo SquadronUpgradeUnit=ReadSquadron("FillUpgradeUnitsFailuresPerUnit");
            private static MethodInfo Read(string name,bool formation)
            {
                if (Helper==null || ArmySimType==null || UnitSimType==null)return null;
                var flags=typeof(ArmyActionFailureFlags).MakeByRefType();
                return AccessTools.Method(Helper,name,formation
                    ? new[]{ArmySimType,flags,typeof(FixedPoint).MakeByRefType()} : new[]{UnitSimType,flags});
            }
            private static MethodInfo ReadSquadron(string name)
            {
                if (SquadronHelper==null || UnitSimType==null)return null;
                return AccessTools.Method(SquadronHelper,name,
                    new[]{UnitSimType,typeof(SquadronActionFailureFlags).MakeByRefType()});
            }
        }

        internal static List<EngineFlags> CareFlags(bool upgrade,object actor,bool whole)
        {
            var method=whole ? upgrade?CareBindings.UpgradeFormation:CareBindings.HealFormation :
                upgrade?CareBindings.UpgradeUnit:CareBindings.HealUnit;
            if (method==null || actor==null)return null;
            // The helper accumulates into its ref arguments. Its cost argument is not a price quote.
            object[] parameters=whole ? new object[]{actor,ArmyActionFailureFlags.None,default(FixedPoint)} :
                new object[]{actor,ArmyActionFailureFlags.None};
            method.Invoke(null,parameters);
            return parameters[1] is ArmyActionFailureFlags mask ? OrderExecutor.PlayerFlags(mask) : null;
        }

        internal static SquadronActionFailureFlags? SquadronFormationCareMask(bool upgrade,object collection)
        {
            var method=upgrade ? CareBindings.SquadronUpgradeFormation : CareBindings.SquadronHealFormation;
            if (method==null || collection==null || CareBindings.CollectionLockedByBattle==null)return null;
            if (!(CareBindings.CollectionLockedByBattle.GetValue(collection,null) is bool lockedByBattle))return null;
            object[] parameters=upgrade
                ? new object[]{collection,SquadronActionFailureFlags.None}
                : new object[]{collection,SquadronActionFailureFlags.None,default(FixedPoint)};
            method.Invoke(null,parameters);
            if (!(parameters[1] is SquadronActionFailureFlags mask))return null;
            if (lockedByBattle)mask|=SquadronActionFailureFlags.SquadronLockedByBattle;
            return mask;
        }

        internal static SquadronActionFailureFlags? SquadronUnitCareMask(bool upgrade,object actor)
        {
            var method=upgrade ? CareBindings.SquadronUpgradeUnit : CareBindings.SquadronHealUnit;
            if (method==null || actor==null)return null;
            object[] parameters=new object[]{actor,SquadronActionFailureFlags.None};
            method.Invoke(null,parameters);
            return parameters[1] is SquadronActionFailureFlags mask ? (SquadronActionFailureFlags?)mask : null;
        }

        // Matches SquadronScreen_UnitActions.RefreshHealAction / RefreshUpgradeAction ->
        // GameUtils.MilitaryForceUtils.ComputeSquadronHealActionInfos / ComputeSquadronUpgradeActionInfos IL:
        // combines formation failures (FillHeal/UpgradeUnitsFailures + SquadronLockedByBattle),
        // per-unit failures (FillHeal/UpgradeUnitsFailuresPerUnit), and Money/StrategicResource gates.
        internal static List<EngineFlags> SquadronCareFlags(
            bool upgrade,
            SquadronActionFailureFlags? formationMask,
            object actor,
            bool? resourcesMet,
            object treasury,
            FixedPoint? costFp,
            bool hasTarget)
        {
            var unitMask=SquadronUnitCareMask(upgrade,actor);
            if (!formationMask.HasValue || !unitMask.HasValue)return null;
            SquadronActionFailureFlags merged=formationMask.Value | unitMask.Value;
            bool blockedByUnitEligibility=upgrade
                ? (!hasTarget || (unitMask.Value & SquadronActionFailureFlags.NoUpgradeAvailable)!=0)
                : ((unitMask.Value & SquadronActionFailureFlags.FullLifeUnitCantBeHealed)!=0);
            if (!blockedByUnitEligibility)
            {
                if (resourcesMet==false)
                    merged|=SquadronActionFailureFlags.NotEnoughStrategicResources;
                if (costFp.HasValue)
                {
                    if (treasury==null || CareBindings.CanAfford==null ||
                        !(CareBindings.CanAfford.Invoke(treasury,new object[]{costFp.Value}) is bool affordable))
                        return null;
                    if (!affordable)
                        merged|=SquadronActionFailureFlags.NotEnoughMoney;
                }
            }
            return OrderExecutor.PlayerFlags(merged);
        }

        internal static string MaskText(List<EngineFlags> parts)
        {
            if (parts==null || parts.Count==0)return null;
            string[] names=parts.SelectMany(p=>p.Names).Distinct().ToArray();
            return names.Length==0 ? "None" : string.Join("|",names);
        }

        internal static bool? ValidateCareOrder(int seat,Order order)
        {
            // ValidateOrderHealUnits/ValidateOrderUpgradeUnits invoke DepartmentOfTheTreasury.GetHealCost/
            // GetUpgradeCost which mutate static FixedPoint[] scratch arrays; Sandbox sync thread only.
            if (!MetaEraL1Facts.IsOnSandboxSyncThreadSafe()) return null;
            object empire=SandboxAccess.TryGetSimMajorEmpire(seat);
            object department=empire==null ? null : CareBindings.Department?.GetValue(empire);
            if (department==null)return null;
            var method=order is OrderHealUnits ? CareBindings.ValidateHeal :
                order is OrderUpgradeUnits ? CareBindings.ValidateUpgrade : null;
            return method?.Invoke(department,new object[]{order}) as bool?;
        }

        internal static bool TryResolveOwnSquadronTile(int seat,ulong squadronGuid,out int tileIndex)
        {
            tileIndex=-1;
            if (seat<0 || squadronGuid==0UL)return false;
            try
            {
                object entity=SandboxAccess.TryGetSimulationEntity(squadronGuid);
                if (entity==null || AirCollectionType?.IsInstanceOfType(entity)!=true ||
                    !(AirOwner?.GetValue(entity,null) is int owner) || owner!=seat)
                    return false;
                if (!(FiUnitCollectionWorldPos?.GetValue(entity) is Amplitude.Mercury.WorldPosition pos) ||
                    !pos.IsWorldPositionValid())return false;
                int tile=pos.ToTileIndex();
                if (tile<0)return false;
                tileIndex=tile;
                return true;
            }
            catch { CaptureDiagnostics.Unavailable(); return false; }
        }

        internal static bool VerifyOwnSquadronUnitSelection(int seat,ulong squadronGuid,ulong[] unitGuids)
        {
            if (seat<0 || squadronGuid==0UL || unitGuids==null || unitGuids.Length==0)return false;
            if (!TryResolveOwnSquadronTile(seat,squadronGuid,out int tile) ||
                !TryOwnCollection(seat,squadronGuid,tile,true,out var live) || live==null)return false;
            var used=new HashSet<ulong>();
            for (int i=0;i<unitGuids.Length;i++)
            {
                ulong id=unitGuids[i];
                if (id==0UL || !used.Add(id) || !live.ContainsKey(id))return false;
            }
            return true;
        }

        // Repeat the player-visible upgrade lookup at dispatch. A unit can merge, move or
        // change its upgrade when another order resolves after the player opened the panel.
        internal static bool SameArmySelection(int seat,ulong owner,int tile,SimulationEntityGUID[] ids,
            StaticString[] upgrades=null,bool isSquadron=false)
        {
            if (ids==null || ids.Length==0 || upgrades!=null && upgrades.Length!=ids.Length ||
                !TryOwnCollection(seat,owner,tile,isSquadron,out var live))return false;
            var empire=SandboxAccess.TryGetSimMajorEmpire(seat);
            if (empire==null)return false;
            var used=new HashSet<ulong>();
            for (int i=0;i<ids.Length;i++)
            {
                ulong id=ids[i];
                if (id==0 || !used.Add(id) || !live.TryGetValue(id,out var unit))return false;
                if (upgrades==null)continue;
                if (!(MiGetUnitUpgradeDefinition?.Invoke(null,new[]{empire,unit}) is UnitDefinition current) ||
                    StaticString.IsNullOrEmpty(current.Name) || !string.Equals(current.Name.ToString(),
                        upgrades[i].ToString(),StringComparison.Ordinal))return false;
            }
            return true;
        }

        private static string ReadArmyCare(int viewer,ArmyCompleteState row,SquadronCompleteState squadron=null)
        {
            bool isSquadron=row==null && squadron!=null;
            if (row==null && squadron==null)return "formation is unavailable";
            ulong collectionGuid=isSquadron ? squadron.SquadronGuid : row.ArmyGuid;
            int tileIndex=isSquadron ? squadron.TileIndex : row.TileIndex;
            List<UnitCompleteState> units=isSquadron ? squadron.Units : row.Units;
            Dictionary<ulong,object> live;
            if (isSquadron)
            {
                if (squadron.OwnRosterVerified!=true || units==null ||
                    !TryOwnCollection(viewer,collectionGuid,tileIndex,true,out live) ||
                    units.Count!=live.Count ||
                    units.Any(u=>u==null || !u.UnitGuid.HasValue || !live.ContainsKey(u.UnitGuid.Value)))
                    return "no comparable own squadron roster at the published position";
            }
            else
            {
                if (row.OwnCondition?.OwnRosterVerified==false)return "published and current own unit rosters differ";
                if (row.OwnCondition?.OwnRosterVerified!=true ||
                    !TryOwnCollection(viewer,row.ArmyGuid,row.TileIndex,false,out live))
                    return "no comparable own roster at the published position";
                if (FormationRoster.CompareOwnRoster(viewer,row,live.Keys)!=true)return "own roster changed during capture";
                if (row.Units.Any(u=>!OwnFormationQuote.SameUnitState(u,live[u.UnitGuid.Value])))
                    return "unit type or health is unavailable or differs from the published roster";
            }
            var collection=SandboxAccess.TryGetSimulationEntity(collectionGuid);
            var empire=SandboxAccess.TryGetSimMajorEmpire(viewer);
            if (collection==null || empire==null)return "formation or owner is unavailable";
            var treasury=FiMajorDeptTreasury?.GetValue(empire);
            var foreign=FiMajorDeptForeignAffairs?.GetValue(empire);
            bool? hasUpgradeRightHere=foreign==null ? null :
                MiHasUpgradeUnitAbilityAt?.Invoke(foreign,new object[]{tileIndex}) as bool?;
            var collectionId=new SimulationEntityGUID(collectionGuid);
            bool onSandboxSync=MetaEraL1Facts.IsOnSandboxSyncThreadSafe();
            SquadronActionFailureFlags? sqHealFormation=isSquadron ? SquadronFormationCareMask(false,collection) : null;
            SquadronActionFailureFlags? sqUpgradeFormation=isSquadron ? SquadronFormationCareMask(true,collection) : null;
            if (!isSquadron)
            {
                row.HasUpgradeRightHere=hasUpgradeRightHere;
                row.HealMasks=CareFlags(false,collection,true);
                row.UpgradeMasks=CareFlags(true,collection,true);
                row.HealFailureFlags=MaskText(row.HealMasks);
                row.UpgradeFailureFlags=MaskText(row.UpgradeMasks);
            }
            var healCostsFp=new Dictionary<ulong,FixedPoint>();
            var upgradeCostsFp=new Dictionary<ulong,FixedPoint>();
            foreach (var u in units)
            {
                ulong id=u.UnitGuid.Value;
                var actor=live[id];
                var unit=new[]{new SimulationEntityGUID(id)};
                bool hasHpFp=OwnFormationQuote.TryReadHealthFixedPoint(actor,out FixedPoint hpFp);
                if (FiUnitUnitDefinition?.GetValue(actor) is UnitDefinition original)
                    u.HealResourcesMet=MiCheckResourcePrerequisite?.Invoke(null,new object[]{original.ResourceAccessPrerequisites,empire}) as bool?;
                FixedPoint? healCostFp=null;
                if (onSandboxSync && treasury!=null && CareBindings.Price?.Invoke(treasury,new[]{actor}) is FixedPoint cost)
                {
                    healCostFp=cost;
                    if (hasHpFp) SandboxCostCache.StoreUnitHealCost(viewer,id,hpFp.Raw,cost);
                }
                else if (!onSandboxSync && hasHpFp && SandboxCostCache.TryGetUnitHealCost(viewer,id,hpFp.Raw,out FixedPoint cachedHeal))
                {
                    healCostFp=cachedHeal;
                }
                if (healCostFp.HasValue)
                {
                    u.HealCostExact=NativeValue.ExactPrice(healCostFp.Value);
                    u.HealCost=NativeValue.Price(healCostFp.Value);
                    u.HealCostKnown=u.HealCost.HasValue;
                    healCostsFp[id]=healCostFp.Value;
                }
                u.HealMasks=isSquadron
                    ? SquadronCareFlags(false,sqHealFormation,actor,u.HealResourcesMet,treasury,healCostFp,true)
                    : CareFlags(false,actor,false);
                u.HealFailureFlags=MaskText(u.HealMasks);
                bool unitDamaged=u.HealthRatio.HasValue && u.HealthRatio.Value<1f;
                bool unitHealFlagsNone=string.Equals(u.HealFailureFlags,"None",StringComparison.Ordinal);
                bool unitHealFlagsBlock=!string.IsNullOrEmpty(u.HealFailureFlags) && !unitHealFlagsNone;
                if (onSandboxSync)
                {
                    u.CanHealNow=ValidateCareOrder(viewer,new OrderHealUnits{EntityGUID=collectionId,UnitGUIDs=unit});
                    if (!u.HealthRatio.HasValue)
                        u.CanHealNow=null;
                    else if (!unitDamaged || unitHealFlagsBlock)
                        u.CanHealNow=false;
                }
                else
                {
                    u.CanHealNow=!u.HealthRatio.HasValue ? (bool?)null : ((!unitDamaged || unitHealFlagsBlock) ? (bool?)false : null);
                }
                u.HasUpgradeRightHere=hasUpgradeRightHere;
                if (!isSquadron)
                {
                    u.UpgradeMasks=CareFlags(true,actor,false);
                    u.UpgradeFailureFlags=MaskText(u.UpgradeMasks);
                }
                if (MiGetUnitUpgradeDefinition==null)
                {
                    if (isSquadron)
                    {
                        u.UpgradeMasks=SquadronCareFlags(true,sqUpgradeFormation,actor,null,treasury,null,false);
                        u.UpgradeFailureFlags=MaskText(u.UpgradeMasks);
                    }
                    continue;
                }
                var upgrade=MiGetUnitUpgradeDefinition.Invoke(null,new[]{empire,actor}) as UnitDefinition;
                u.HasUpgrade=upgrade!=null;
                var name=upgrade?.Name.ToString();
                if (u.UpgradeDefinitionName!=name)
                {
                    u.UpgradeRequirements?.Clear();
                    u.UpgradeRequirementsFor=null;
                    u.UpgradeCost=null;
                    u.UpgradeCostExact=null;
                }
                u.UpgradeDefinitionName=name;
                FixedPoint? upgradeCostFp=null;
                bool hasValidUpgrade=upgrade!=null && !string.IsNullOrWhiteSpace(name);
                if (hasValidUpgrade)
                {
                    u.UpgradeResourcesMet=MiCheckResourcePrerequisite?.Invoke(null,new object[]{upgrade.ResourceAccessPrerequisites,empire}) as bool?;
                    u.CanUpgradeNow=onSandboxSync
                        ? ValidateCareOrder(viewer,new OrderUpgradeUnits
                        {
                            EntityGUID=collectionId,UnitGUIDs=unit,UpgradeNames=new[]{upgrade.Name}
                        })
                        : (bool?)null;
                    if (onSandboxSync && treasury!=null && MiGetUpgradeCost?.Invoke(treasury,new object[]{upgrade}) is FixedPoint price)
                    {
                        upgradeCostFp=price;
                        SandboxCostCache.StoreUnitUpgradeCost(viewer,name,price);
                    }
                    else if (!onSandboxSync && SandboxCostCache.TryGetUnitUpgradeCost(viewer,name,out FixedPoint cachedUpgrade))
                    {
                        upgradeCostFp=cachedUpgrade;
                    }
                    if (upgradeCostFp.HasValue)
                    {
                        u.UpgradeCost=NativeValue.Price(upgradeCostFp.Value);
                        u.UpgradeCostExact=NativeValue.ExactPrice(upgradeCostFp.Value);
                        upgradeCostsFp[id]=upgradeCostFp.Value;
                    }
                }
                if (isSquadron)
                {
                    u.UpgradeMasks=SquadronCareFlags(true,sqUpgradeFormation,actor,u.UpgradeResourcesMet,treasury,upgradeCostFp,hasValidUpgrade);
                    u.UpgradeFailureFlags=MaskText(u.UpgradeMasks);
                }
            }
            if (isSquadron)return null;
            bool armyFlagsNone=string.Equals(row.HealFailureFlags,"None",StringComparison.Ordinal);
            bool anyUnitCanHeal=row.Units.Any(x=>x!=null && x.CanHealNow==true);
            bool anyUnitHealUnknown=row.Units.Any(x=>x!=null && !x.CanHealNow.HasValue);
            if (!string.IsNullOrEmpty(row.HealFailureFlags) && !armyFlagsNone)
                row.CanHealNow=false;
            else if (!anyUnitCanHeal && !anyUnitHealUnknown)
                row.CanHealNow=false;
            else if (anyUnitCanHeal && armyFlagsNone && onSandboxSync)
            {
                bool? armyValid=ValidateCareOrder(viewer,new OrderHealUnits
                {
                    EntityGUID=collectionId,UnitGUIDs=row.Units.Select(x=>new SimulationEntityGUID(x.UnitGuid.Value)).ToArray()
                });
                row.CanHealNow=armyValid.HasValue ? (bool?)(armyValid.Value && anyUnitCanHeal && armyFlagsNone) : (bool?)null;
            }
            else
                row.CanHealNow=null;
            OwnFormationQuote.Read(viewer,row,empire,live,healCostsFp,upgradeCostsFp);
            if (row.HealMasks==null || row.UpgradeMasks==null)return "native care flags are unavailable";
            return row.CanHealNow.HasValue ? null : "native healing validation is unavailable";
        }
    }
}
