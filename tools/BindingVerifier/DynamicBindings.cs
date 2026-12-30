using Mono.Cecil;
using Mono.Cecil.Cil;

namespace BindingVerifier;

internal static partial class Program
{
    // Read the shipped selector literals from IL. Never execute the plugin in the audit process.
    private static bool VerifyDynamic(TypeDefinition patch, ReaderParameters parameters)
    {
        var strings=EnumerateNested(patch).Prepend(patch)
            .SelectMany(t=>t.Methods).Where(m=>m.HasBody).SelectMany(m=>m.Body.Instructions)
            .Where(i=>i.OpCode==OpCodes.Ldstr).Select(i=>(string)i.Operand).ToHashSet(StringComparer.Ordinal);
        TypeDefinition? Target(string name) =>
            strings.Contains(name) ? FindTypeInManagedAssemblies(name,parameters) : null;
        if (patch.FullName=="HumankindLLMBridge.LlmTurnBarrierController/TacticalInput")
        {
            var control=Target("Amplitude.Mercury.AI.Battle.BattleController");
            var prefix=patch.Methods.SingleOrDefault(m=>m.Name=="Prefix");
            return control!=null && strings.Contains("Run") &&
                control.Methods.Count(m=>m.Name=="Run" && !m.IsStatic && m.Parameters.Count==0)==1 &&
                FindFieldInHierarchy(control,"IsEmpireControlledByHuman")?.FieldType.FullName=="System.Boolean[]" &&
                prefix?.Parameters.Any(p=>p.Name=="___IsEmpireControlledByHuman" &&
                    p.ParameterType.FullName=="System.Boolean[]&")==true;
        }
        if (patch.FullName=="HumankindLLMBridge.LlmTurnBarrierController/ResolvedReadyOrder")
            return strings.Contains("PostOrder") &&
                VerifyResolvedReadyBinding(patch,Target("Amplitude.Mercury.Sandbox.PostOrderController"));
        if (patch.FullName=="HumankindLLMBridge.PresentationBattleResultAckGatePatch")
        {
            var presentationBattle=Target("Amplitude.Mercury.Presentation.PresentationBattle");
            var prefix=patch.Methods.SingleOrDefault(m=>m.Name=="Prefix");
            return presentationBattle!=null && strings.Contains("OnBattleResultAcknowledge") &&
                presentationBattle.Methods.Count(m=>m.Name=="OnBattleResultAcknowledge" && !m.IsStatic &&
                    m.ReturnType.FullName=="System.Void" && m.Parameters.Count==1 &&
                    m.Parameters[0].ParameterType.FullName=="Amplitude.Mercury.Interop.BattleReportAction&")==1 &&
                FindFieldInHierarchy(presentationBattle,"BattleGuid")?.FieldType.FullName=="Amplitude.Mercury.Simulation.SimulationEntityGUID" &&
                prefix?.ReturnType.FullName=="System.Boolean";
        }
        var battle=Target("Amplitude.Mercury.Simulation.Battle");
        if (battle==null) return false;
        if (patch.FullName=="HumankindLLMBridge.OwnEndRoundObserver")
        {
            const string suffix="IBattleOrderProcessor.ProcessOrderBattleEndRound";
            return strings.Contains(suffix) && battle.Methods.Count(m=>m.Name.EndsWith(suffix,StringComparison.Ordinal) &&
                !m.IsStatic && m.ReturnType.FullName=="System.Void" && m.Parameters.Count==1 &&
                m.Parameters[0].ParameterType.FullName=="Amplitude.Mercury.Interop.OrderBattleEndRound")==1;
        }
        if (patch.FullName!="HumankindLLMBridge.PlayerBattleInput") return false;
        const string owner="Amplitude.Mercury.Simulation.Empire";
        var empire=Target(owner);
        if (empire==null || FindFieldInHierarchy(empire,"Index")?.FieldType.FullName!="System.Int32")return false;
        var init=patch.Methods.Single(m=>m.Name==".cctor").Body.Instructions;
        var names=new List<string>();
        bool reading=false;
        foreach(var ins in init)
        {
            if(ins.OpCode==OpCodes.Newarr && ins.Operand is TypeReference type && type.FullName=="System.String")
                reading=true;
            if(reading && ins.OpCode==OpCodes.Ldstr) names.Add((string)ins.Operand);
            if(ins.OpCode==OpCodes.Stsfld && ins.Operand is FieldReference field && field.Name=="Names")break;
        }
        if (names.Count==0 || names.Distinct().Count()!=names.Count) return false;
        foreach (string name in names)
        {
            var hits=battle.Methods.Where(m=>!m.IsStatic && m.Name==name && m.HasBody).ToArray();
            if (hits.Length!=1)return false;
            int calls=hits[0].Body.Instructions.Count(i=>i.OpCode==OpCodes.Callvirt &&
                i.Operand is MethodReference m && m.Name=="get_IsControlledByHuman" &&
                m.DeclaringType.FullName==owner && m.ReturnType.FullName=="System.Boolean" && m.Parameters.Count==0);
            // The transpiler refuses any other call-site shape.
            if(calls!=(name=="IsAIOnlyBattle"?2:1))return false;
            Console.WriteLine($"  [DYNAMIC TARGET] {name}, {calls} control reads");
        }
        return true;
    }

    private static bool VerifyReflectedBindings(ReaderParameters parameters)
    {
        var doc = FindTypeInManagedAssemblies("Amplitude.Mercury.Simulation.DepartmentOfCommunication", parameters);
        if (doc == null || FindFieldInHierarchy(doc, "nextNotificationId")?.FieldType.FullName != "System.Int32" ||
            doc.Methods.Count(m => m.Name == "ProcessOrderEmpireReady" && !m.IsStatic &&
                m.Parameters.Count == 1 && m.Parameters[0].ParameterType.FullName == "Amplitude.Mercury.Interop.OrderEmpireReady") != 1)
        {
            Console.Error.WriteLine("[REFLECT FAIL] DepartmentOfCommunication.nextNotificationId or ProcessOrderEmpireReady(OrderEmpireReady) not found.");
            return false;
        }
        var dob = FindTypeInManagedAssemblies("Amplitude.Mercury.Simulation.DepartmentOfBattles", parameters);
        if (dob == null || dob.Methods.Count(m =>
                m.Name == "GetBattleReinforcementFailureFlag" && m.IsStatic &&
                m.ReturnType.FullName == "Amplitude.Mercury.Interop.BattleReinforcementFailureFlags" &&
                m.Parameters.Count == 3 &&
                m.Parameters[0].ParameterType.FullName == "Amplitude.Mercury.Simulation.Battle" &&
                m.Parameters[1].ParameterType.FullName == "Amplitude.Mercury.Simulation.Army" &&
                m.Parameters[2].ParameterType.FullName == "Amplitude.Mercury.WorldPosition") != 1)
        {
            Console.Error.WriteLine("[REFLECT FAIL] DepartmentOfBattles.GetBattleReinforcementFailureFlag(Battle, Army, WorldPosition) not found.");
            return false;
        }
        if (dob.Methods.Count(m =>
                m.Name == "GetCommonBattleReinforcementFailureFlag" && m.IsStatic &&
                m.ReturnType.FullName == "Amplitude.Mercury.Interop.BattleReinforcementFailureFlags" &&
                m.Parameters.Count == 3 &&
                m.Parameters[0].ParameterType.FullName == "Amplitude.Mercury.Simulation.Battle" &&
                m.Parameters[1].ParameterType.FullName == "System.Int32" &&
                m.Parameters[2].ParameterType.FullName == "Amplitude.Mercury.WorldPosition") != 1)
        {
            Console.Error.WriteLine("[REFLECT FAIL] DepartmentOfBattles.GetCommonBattleReinforcementFailureFlag(Battle, Int32, WorldPosition) not found.");
            return false;
        }
        var dfa = FindTypeInManagedAssemblies("Amplitude.Mercury.Simulation.DepartmentOfForeignAffairs", parameters);
        if (dfa == null || dfa.Methods.Count(m =>
                m.Name == "HasCrossCityAbilityWithMe" && !m.IsStatic &&
                m.ReturnType.FullName == "System.Boolean" &&
                m.Parameters.Count == 1 &&
                m.Parameters[0].ParameterType.FullName == "System.Int32") != 1)
        {
            Console.Error.WriteLine("[REFLECT FAIL] DepartmentOfForeignAffairs.HasCrossCityAbilityWithMe(Int32) not found.");
            return false;
        }
        var arena = FindTypeInManagedAssemblies("Amplitude.Mercury.Simulation.BattleArena", parameters);
        if (arena == null || arena.Methods.Count(m =>
                m.Name == "GetTileAtPosition" && !m.IsStatic &&
                m.ReturnType.FullName == "Amplitude.Mercury.Simulation.BattleTile" &&
                m.Parameters.Count == 1 &&
                m.Parameters[0].ParameterType.FullName == "Amplitude.Mercury.WorldPosition") != 1)
        {
            Console.Error.WriteLine("[REFLECT FAIL] BattleArena.GetTileAtPosition(WorldPosition) not found.");
            return false;
        }
        var tile = FindTypeInManagedAssemblies("Amplitude.Mercury.Simulation.BattleTile", parameters);
        if (tile == null || FindFieldInHierarchy(tile, "DistrictOnTop")?.FieldType.FullName != "Amplitude.Mercury.Simulation.BattleDistrict")
        {
            Console.Error.WriteLine("[REFLECT FAIL] BattleTile.DistrictOnTop not found.");
            return false;
        }
        var district = FindTypeInManagedAssemblies("Amplitude.Mercury.Simulation.District", parameters);
        if (district == null ||
            FindFieldInHierarchy(district, "IsFortified")?.FieldType.FullName != "System.Boolean" ||
            FindFieldInHierarchy(district, "MoneyProducedForLiege")?.FieldType.FullName != "Amplitude.Framework.Simulation.Property")
        {
            Console.Error.WriteLine("[REFLECT FAIL] District.IsFortified or District.MoneyProducedForLiege not found.");
            return false;
        }
        var simUnit = FindTypeInManagedAssemblies("Amplitude.Mercury.Simulation.Unit", parameters);
        var battleUnit = FindTypeInManagedAssemblies("Amplitude.Mercury.Simulation.BattleUnit", parameters);
        var simBattle = FindTypeInManagedAssemblies("Amplitude.Mercury.Simulation.Battle", parameters);
        var battleGroup = FindTypeInManagedAssemblies("Amplitude.Mercury.Simulation.BattleGroup", parameters);
        var sqHelper = FindTypeInManagedAssemblies("Amplitude.Mercury.Simulation.SquadronActionHelper", parameters);
        var unitCol = FindTypeInManagedAssemblies("Amplitude.Mercury.Simulation.UnitCollection", parameters);
        var simSiege = FindTypeInManagedAssemblies("Amplitude.Mercury.Simulation.Siege", parameters);
        var simEmpire = FindTypeInManagedAssemblies("Amplitude.Mercury.Simulation.Empire", parameters);
        var simDod = FindTypeInManagedAssemblies("Amplitude.Mercury.Simulation.DepartmentOfDefense", parameters);
        var siegeHelper = FindTypeInManagedAssemblies("Amplitude.Mercury.Simulation.SiegeUnitHelper", parameters);
        var simParticipant = FindTypeInManagedAssemblies("Amplitude.Mercury.Simulation.Participant", parameters);
        if (simUnit == null || FindFieldInHierarchy(simUnit, "TagAsAbilities")?.FieldType.FullName != "System.Boolean[]" ||
            battleUnit == null || battleUnit.Methods.Count(m => m.Name == "HasUnitTag" && !m.IsStatic && m.ReturnType.FullName == "System.Boolean" && m.Parameters.Count == 1 && m.Parameters[0].ParameterType.FullName == "Amplitude.Mercury.Data.Simulation.UnitTagAsAbility") != 1 ||
            simBattle == null || FindFieldInHierarchy(simBattle, "IsAmbush")?.FieldType.FullName != "System.Boolean" ||
            FindFieldInHierarchy(simBattle, "siegeEnginesParticipant")?.FieldType.FullName != "Amplitude.Mercury.Simulation.Participant_SiegeEngines" ||
            simBattle.Methods.Count(m => m.Name == "IsNavalBattle" && m.IsStatic && m.ReturnType.FullName == "System.Boolean" && m.Parameters.Count == 1 && m.Parameters[0].ParameterType.FullName == "Amplitude.Mercury.Simulation.Battle") != 1 ||
            battleGroup == null || FindFieldInHierarchy(battleGroup, "LeaderEmpireIndex")?.FieldType.FullName != "System.Int32" ||
            FindFieldInHierarchy(battleGroup, "OriginPosition")?.FieldType.FullName != "Amplitude.Mercury.WorldPosition" ||
            dfa.Methods.Count(m => m.Name == "HasJoinBattleAbility" && !m.IsStatic && m.ReturnType.FullName == "System.Boolean" && m.Parameters.Count == 1 && m.Parameters[0].ParameterType.FullName == "Amplitude.Mercury.Simulation.Empire") != 1 ||
            sqHelper == null ||
            sqHelper.Methods.Count(m => m.Name == "FillHealUnitsFailuresPerUnit" && m.IsStatic && m.ReturnType.FullName == "System.Void" && m.Parameters.Count == 2 && m.Parameters[0].ParameterType.FullName == "Amplitude.Mercury.Simulation.Unit" && m.Parameters[1].ParameterType.FullName == "Amplitude.Mercury.Interop.SquadronActionFailureFlags&") != 1 ||
            sqHelper.Methods.Count(m => m.Name == "FillUpgradeUnitsFailuresPerUnit" && m.IsStatic && m.ReturnType.FullName == "System.Void" && m.Parameters.Count == 2 && m.Parameters[0].ParameterType.FullName == "Amplitude.Mercury.Simulation.Unit" && m.Parameters[1].ParameterType.FullName == "Amplitude.Mercury.Interop.SquadronActionFailureFlags&") != 1 ||
            unitCol == null || FindFieldInHierarchy(unitCol, "AttackRange")?.FieldType.FullName != "Amplitude.Framework.Simulation.Property" ||
            simSiege == null || FindFieldInHierarchy(simSiege, "MainBesieger")?.FieldType.FullName != "Amplitude.Framework.Simulation.Reference`1<Amplitude.Mercury.Simulation.Empire>" ||
            simEmpire == null || FindFieldInHierarchy(simEmpire, "DepartmentOfDefense")?.FieldType.FullName != "Amplitude.Mercury.Simulation.DepartmentOfDefense" ||
            simDod == null || FindFieldInHierarchy(simDod, "BestSiegeUnitDefinition")?.FieldType.FullName != "Amplitude.Mercury.Data.Simulation.UnitDefinition" ||
            siegeHelper == null || siegeHelper.Methods.Count(m => m.Name == "GetSiegeUnitPointCost" && m.IsStatic && m.ReturnType.FullName == "Amplitude.FixedPoint" && m.Parameters.Count == 2 && m.Parameters[0].ParameterType.FullName == "Amplitude.Mercury.Data.Simulation.UnitDefinition" && m.Parameters[1].ParameterType.FullName == "Amplitude.Mercury.Simulation.Empire") != 1 ||
            simParticipant == null || FindFieldInHierarchy(simParticipant, "UnitsCount")?.FieldType.FullName != "System.Int32")
        {
            Console.Error.WriteLine("[REFLECT FAIL] R20 military/stealth/squadron/siege reflected bindings missing.");
            return false;
        }
        var pm = FindTypeInManagedAssemblies("Amplitude.Mercury.Simulation.PollutionManager", parameters);
        if (pm == null || pm.Methods.Count(m =>
                m.Name == "GetSettlementPollutionInformation" && !m.IsStatic &&
                m.ReturnType.FullName == "System.Void" &&
                m.Parameters.Count == 2 &&
                m.Parameters[0].ParameterType.FullName == "Amplitude.Mercury.Simulation.Settlement" &&
                m.Parameters[1].ParameterType.FullName == "Amplitude.Mercury.Interop.SettlementPollutionInfo&") != 1)
        {
            Console.Error.WriteLine("[REFLECT FAIL] PollutionManager.GetSettlementPollutionInformation(Settlement, ref SettlementPollutionInfo) not found.");
            return false;
        }
        var major = FindTypeInManagedAssemblies("Amplitude.Mercury.Simulation.MajorEmpire", parameters);
        if (major == null ||
            FindFieldInHierarchy(major, "DepartmentOfScience")?.FieldType.FullName != "Amplitude.Mercury.Simulation.DepartmentOfScience" ||
            FindFieldInHierarchy(major, "TurnWhenLastCapitalChanged")?.FieldType.FullName != "System.Int32" ||
            FindFieldInHierarchy(major, "ChangeCapitalCooldown")?.FieldType.FullName != "Amplitude.Framework.Simulation.Property" ||
            FindFieldInHierarchy(major, "Stability")?.FieldType.FullName != "Amplitude.Framework.Simulation.EditableProperty" ||
            FindFieldInHierarchy(major, "EmpireStabilityDefinition")?.FieldType.FullName != "Amplitude.Mercury.Data.Simulation.EmpireStabilityDefinition" ||
            FindFieldInHierarchy(major, "SumOfPopulation")?.FieldType.FullName != "Amplitude.Framework.Simulation.Property" ||
            FindFieldInHierarchy(major, "WonderBoostFromCultureAffinity")?.FieldType.FullName != "Amplitude.Framework.Simulation.Property" ||
            FindFieldInHierarchy(major, "FameGainBonus")?.FieldType.FullName != "Amplitude.Framework.Simulation.Property" ||
            FindFieldInHierarchy(major, "RevolutionTimer")?.FieldType.FullName != "Amplitude.Framework.Simulation.EditableProperty" ||
            FindFieldInHierarchy(major, "PonctualPollution")?.FieldType.FullName != "Amplitude.FixedPoint[]")
        {
            Console.Error.WriteLine("[REFLECT FAIL] MajorEmpire L1 fields missing.");
            return false;
        }
        var dos = FindTypeInManagedAssemblies("Amplitude.Mercury.Simulation.DepartmentOfScience", parameters);
        var tq = FindTypeInManagedAssemblies("Amplitude.Mercury.Simulation.TechnologyQueue", parameters);
        if (dos == null || tq == null ||
            FindFieldInHierarchy(dos, "TechnologyQueue")?.FieldType.FullName != "Amplitude.Mercury.Simulation.TechnologyQueue" ||
            FindFieldInHierarchy(tq, "CurrentResourceStock")?.FieldType.FullName != "Amplitude.FixedPoint")
        {
            Console.Error.WriteLine("[REFLECT FAIL] DepartmentOfScience.TechnologyQueue.CurrentResourceStock not found.");
            return false;
        }
        var dor = FindTypeInManagedAssemblies("Amplitude.Mercury.Simulation.DepartmentOfResources", parameters);
        if (dor == null ||
            dor.Methods.Count(m => m.Name == "GetStrategicResourceAccess" && !m.IsStatic && m.Parameters.Count == 0 && m.ReturnType.FullName == "Amplitude.FixedPoint") != 1 ||
            dor.Methods.Count(m => m.Name == "GetLuxuryResourceAccess" && !m.IsStatic && m.Parameters.Count == 0 && m.ReturnType.FullName == "Amplitude.FixedPoint") != 1)
        {
            Console.Error.WriteLine("[REFLECT FAIL] DepartmentOfResources.GetStrategicResourceAccess/GetLuxuryResourceAccess not found.");
            return false;
        }
        var see = FindTypeInManagedAssemblies("Amplitude.Mercury.Simulation.SimulationEventEffect", parameters);
        if (see == null || see.Methods.Count(m =>
                m.Name == "Localize" && m.IsStatic &&
                m.ReturnType.FullName == "System.String" &&
                m.Parameters.Count == 1 &&
                m.Parameters[0].ParameterType.FullName == "Amplitude.Mercury.Data.Simulation.SimulationEventEffect") != 1)
        {
            Console.Error.WriteLine("[REFLECT FAIL] SimulationEventEffect.Localize(Data.Simulation.SimulationEventEffect) not found.");
            return false;
        }
        var dot = FindTypeInManagedAssemblies("Amplitude.Mercury.Simulation.DepartmentOfTheTreasury", parameters);
        var natProj = FindTypeInManagedAssemblies("Amplitude.Mercury.Simulation.NationalProject", parameters);
        var simEval = FindTypeInManagedAssemblies("Amplitude.Mercury.Simulation.SimulationEvaluator", parameters);
        if (unitCol.Methods.Count(m => m.Name == "get_IsLockedByBattle" && !m.IsStatic && m.ReturnType.FullName == "System.Boolean" && m.Parameters.Count == 0) != 1 ||
            sqHelper.Methods.Count(m => m.Name == "FillHealUnitsFailures" && m.IsStatic && m.ReturnType.FullName == "System.Void" && m.Parameters.Count == 3 && m.Parameters[0].ParameterType.FullName == "Amplitude.Mercury.Simulation.Squadron" && m.Parameters[1].ParameterType.FullName == "Amplitude.Mercury.Interop.SquadronActionFailureFlags&" && m.Parameters[2].ParameterType.FullName == "Amplitude.FixedPoint&") != 1 ||
            sqHelper.Methods.Count(m => m.Name == "FillUpgradeUnitsFailures" && m.IsStatic && m.ReturnType.FullName == "System.Void" && m.Parameters.Count == 2 && m.Parameters[0].ParameterType.FullName == "Amplitude.Mercury.Simulation.Squadron" && m.Parameters[1].ParameterType.FullName == "Amplitude.Mercury.Interop.SquadronActionFailureFlags&") != 1 ||
            dot == null || dot.Methods.Count(m => m.Name == "CanAfford" && !m.IsStatic && m.ReturnType.FullName == "System.Boolean" && m.Parameters.Count == 1 && m.Parameters[0].ParameterType.FullName == "Amplitude.FixedPoint") != 1 ||
            FindFieldInHierarchy(simBattle, "potentialThirdPartyReinforcement")?.FieldType.FullName != "System.Collections.Generic.List`1<Amplitude.Mercury.Simulation.Army>" ||
            FindFieldInHierarchy(simBattle, "GUID")?.FieldType.FullName != "Amplitude.Mercury.Simulation.SimulationEntityGUID" ||
            major.Methods.Count(m => m.Name == "GetNationalProject" && !m.IsStatic && m.ReturnType.FullName == "Amplitude.Mercury.Simulation.NationalProject" && m.Parameters.Count == 1 && m.Parameters[0].ParameterType.FullName == "Amplitude.StaticString") != 1 ||
            natProj == null ||
            FindFieldInHierarchy(natProj, "ExclusionRadius")?.FieldType.FullName != "System.Int32" ||
            FindFieldInHierarchy(natProj, "NationalProjectFamily")?.FieldType.FullName != "Amplitude.StaticString" ||
            FindFieldInHierarchy(natProj, "MajorEmpire")?.FieldType.FullName != "Amplitude.Framework.Simulation.Reference`1<Amplitude.Mercury.Simulation.MajorEmpire>" ||
            FindFieldInHierarchy(natProj, "GUID")?.FieldType.FullName != "Amplitude.Mercury.Simulation.SimulationEntityGUID" ||
            simEval == null || FindFieldInHierarchy(simEval, "IterationCountZero")?.FieldType.FullName != "Amplitude.FixedPoint[]")
        {
            Console.Error.WriteLine("[REFLECT FAIL] R21 squadron/treasury/battle/national-project reflected bindings missing.");
            return false;
        }
        var simWorld = FindTypeInManagedAssemblies("Amplitude.Mercury.Simulation.World", parameters);
        var deptTrans = FindTypeInManagedAssemblies("Amplitude.Mercury.Simulation.DepartmentOfTransportation", parameters);
        if (simWorld == null ||
            FindFieldInHierarchy(simWorld, "CollectibleInfo")?.FieldType.FullName != "Amplitude.Mercury.PoolAllocator`1<Amplitude.Mercury.Interop.CollectibleInfo>" ||
            FindFieldInHierarchy(simWorld, "ConstructionInfoMap")?.FieldType.FullName != "System.Int32[]" ||
            FindFieldInHierarchy(simWorld, "ConstructionInfo")?.FieldType.FullName != "Amplitude.Mercury.PoolAllocator`1<Amplitude.Mercury.Interop.ConstructionInfo>" ||
            FindFieldInHierarchy(major, "NationalProjects")?.FieldType.FullName != "Amplitude.Framework.Simulation.ReferenceCollection`1<Amplitude.Mercury.Simulation.NationalProject>" ||
            FindFieldInHierarchy(natProj, "District")?.FieldType.FullName != "Amplitude.Framework.Simulation.Reference`1<Amplitude.Mercury.Simulation.District>" ||
            FindFieldInHierarchy(district, "DistrictDefinition")?.FieldType.FullName != "Amplitude.Mercury.Data.Simulation.DistrictDefinition" ||
            FindFieldInHierarchy(district, "WorldPosition")?.FieldType.FullName != "Amplitude.Mercury.WorldPosition" ||
            FindFieldInHierarchy(simEmpire, "DepartmentOfTransportation")?.FieldType.FullName != "Amplitude.Mercury.Simulation.DepartmentOfTransportation" ||
            simEval.Methods.Count(m => m.Name == "ComputeEmpireWideConstructionRadius" && m.IsStatic && m.ReturnType.FullName == "System.Int32" && m.Parameters.Count == 2 && m.Parameters[0].ParameterType.FullName == "Amplitude.Mercury.Data.Simulation.NationalProjectDefinition" && m.Parameters[1].ParameterType.FullName == "System.Int32") != 1 ||
            deptTrans == null || deptTrans.Methods.Count(m => m.Name == "GetDestinationAirportFailureFlags" && !m.IsStatic && m.ReturnType.FullName == "Amplitude.Mercury.Interop.AvailableAirportFailureFlags" && m.Parameters.Count == 3 && m.Parameters[0].ParameterType.FullName == "Amplitude.Mercury.Simulation.District" && m.Parameters[1].ParameterType.FullName == "Amplitude.Mercury.Simulation.Army" && m.Parameters[2].ParameterType.FullName == "System.Int32") != 1)
        {
            Console.Error.WriteLine("[REFLECT FAIL] R22 World/NationalProject/District/DepartmentOfTransportation/SimulationEvaluator reflected bindings missing.");
            return false;
        }
        var simSettlement = FindTypeInManagedAssemblies("Amplitude.Mercury.Simulation.Settlement", parameters);
        var simTech = FindTypeInManagedAssemblies("Amplitude.Mercury.Simulation.Technology", parameters);
        if (FindFieldInHierarchy(simDod, "BestMilitiaDefinition") == null ||
            FindFieldInHierarchy(simDod, "BestNavalTransportDefinition") == null ||
            FindFieldInHierarchy(simEmpire, "ArmyReinforcementCap")?.FieldType.FullName != "Amplitude.Framework.Simulation.Property" ||
            FindFieldInHierarchy(major, "AgentCountingTowardHardCap")?.FieldType.FullName != "Amplitude.Framework.Simulation.Property" ||
            FindFieldInHierarchy(major, "OverallQueuedAgent")?.FieldType.FullName != "Amplitude.Framework.Simulation.Property" ||
            FindFieldInHierarchy(major, "KnowledgeStock")?.FieldType.FullName != "Amplitude.Framework.Simulation.EditableProperty" ||
            FindFieldInHierarchy(major, "Capital") == null ||
            FindFieldInHierarchy(major, "TechnologyQueue") == null ||
            FindFieldInHierarchy(major, "ResearchNet")?.FieldType.FullName != "Amplitude.Framework.Simulation.Property" ||
            simSettlement == null || FindFieldInHierarchy(simSettlement, "PoolAllocationIndex")?.FieldType.FullName != "System.Int32" ||
            FindFieldInHierarchy(tq, "TechnologyIndices") == null ||
            FindFieldInHierarchy(dos, "Technologies") == null ||
            FindFieldInHierarchy(dos, "ArmyUnitSlotUnlockInfo") == null ||
            dos.Methods.Count(m => m.Name == "GetNumberOfRemainingResearchTurn" && !m.IsStatic && m.Parameters.Count == 1) != 1 ||
            simTech == null ||
            FindFieldInHierarchy(simTech, "TechnologyDefinition") == null ||
            FindFieldInHierarchy(simTech, "TechnologyState") == null ||
            FindFieldInHierarchy(simTech, "Cost") == null ||
            FindFieldInHierarchy(simTech, "InvestedResource") == null ||
            FindFieldInHierarchy(simTech, "EraIndex") == null ||
            FindFieldInHierarchy(simTech, "OtherEmpireContributingFlag") == null ||
            FindFieldInHierarchy(simTech, "UnlockInfo") == null)
        {
            Console.Error.WriteLine("[REFLECT FAIL] R23 EmpireInfo/Technology L1 reflected bindings missing.");
            return false;
        }
        if (FindFieldInHierarchy(simWorld, "NationalProjectInfo") == null ||
            FindFieldInHierarchy(natProj, "PoolAllocationIndex")?.FieldType.FullName != "System.Int32" ||
            FindFieldInHierarchy(natProj, "WorldPosition")?.FieldType.FullName != "Amplitude.Mercury.WorldPosition" ||
            FindFieldInHierarchy(natProj, "EmpireWideConstructionPoolAllocationIndex")?.FieldType.FullName != "System.Int32" ||
            FindFieldInHierarchy(natProj, "LastCompletionTileIndex")?.FieldType.FullName != "System.Int32" ||
            FindFieldInHierarchy(natProj, "IterationCount")?.FieldType.FullName != "Amplitude.Framework.Simulation.EditableProperty" ||
            FindFieldInHierarchy(district, "GUID")?.FieldType.FullName != "Amplitude.Mercury.Simulation.SimulationEntityGUID")
        {
            Console.Error.WriteLine("[REFLECT FAIL] R24 NationalProject/District L1 reflected bindings missing.");
            return false;
        }
        var aiCtrl = FindTypeInManagedAssemblies("Amplitude.Mercury.AI.AIController", parameters);
        var simCtrl = FindTypeInManagedAssemblies("Amplitude.Framework.Simulation.SimulationController", parameters);
        var worldMaps = simWorld.NestedTypes.FirstOrDefault(n => n.Name == "Maps");
        var bombHelper = FindTypeInManagedAssemblies("Amplitude.Mercury.Simulation.BombardmentHelper", parameters);
        if (aiCtrl == null ||
            FindFieldInHierarchy(aiCtrl, "state")?.FieldType.GetElementType().FullName != "Amplitude.Mercury.AI.AIControllerState" ||
            simCtrl == null ||
            simCtrl.Properties.Count(p => p.Name == "initialized" && p.PropertyType.FullName == "System.Boolean") != 1 ||
            worldMaps == null ||
            FindFieldInHierarchy(worldMaps, "DistrictMap")?.FieldType.FullName != "Amplitude.Mercury.Simulation.SimulationEntityGUID[]" ||
            bombHelper == null ||
            bombHelper.Methods.Count(m => m.Name == "GetNuclearFailureFlags" && m.IsStatic && m.ReturnType.FullName == "Amplitude.Mercury.Interop.SquadronActionFailureFlags" && m.Parameters.Count == 2 && m.Parameters[0].ParameterType.FullName == "Amplitude.Mercury.Simulation.Squadron" && m.Parameters[1].ParameterType.FullName == "Amplitude.Mercury.Simulation.District") != 1)
        {
            Console.Error.WriteLine("[REFLECT FAIL] R25 AIController/SimulationController/World.Maps/BombardmentHelper reflected bindings missing.");
            return false;
        }
        var aiSyncCtrl = FindTypeInManagedAssemblies("Amplitude.Mercury.AI.AISynchronizationController", parameters);
        if (aiSyncCtrl == null ||
            FindFieldInHierarchy(aiCtrl, "aiSynchronizationController")?.FieldType.FullName != "Amplitude.Mercury.AI.AISynchronizationController" ||
            FindFieldInHierarchy(aiSyncCtrl, "SandboxFrameOfLastSynchronization") is not { IsStatic: true } syncFrameField ||
            syncFrameField.FieldType.GetElementType().FullName != "System.Int32" ||
            aiSyncCtrl.Methods.Count(m => m.Name == "Synchronize" && !m.IsStatic && m.ReturnType.FullName == "System.Boolean" && m.Parameters.Count == 1 && m.Parameters[0].ParameterType.FullName == "System.Int64") != 1)
        {
            Console.Error.WriteLine("[REFLECT FAIL] R26 AISynchronizationController.SandboxFrameOfLastSynchronization or Synchronize(Int64) not found.");
            return false;
        }
        var simUnitVet = FindTypeInManagedAssemblies("Amplitude.Mercury.Simulation.Unit", parameters);
        var deptLabour = FindTypeInManagedAssemblies("Amplitude.Mercury.Simulation.DepartmentOfLabour", parameters);
        if (FindFieldInHierarchy(simDod, "UnitVeterancyThresholdRpnName") is not { IsStatic: true } vetRpnField ||
            vetRpnField.FieldType.FullName != "Amplitude.StaticString" ||
            FindFieldInHierarchy(simDod, "VeterancyLevelDefinitions") is not { IsStatic: true } vetDefsField ||
            vetDefsField.FieldType.FullName != "Amplitude.Mercury.Data.Simulation.VeterancyLevelDefinition[]" ||
            simUnitVet == null ||
            FindFieldInHierarchy(simUnitVet, "Experience")?.FieldType.FullName != "Amplitude.FixedPoint" ||
            FindFieldInHierarchy(simUnitVet, "VeterancyLevel")?.FieldType.FullName != "Amplitude.Framework.Simulation.EditableProperty" ||
            FindFieldInHierarchy(simEmpire, "DepartmentOfLabour")?.FieldType.FullName != "Amplitude.Mercury.Simulation.DepartmentOfLabour" ||
            deptLabour == null ||
            deptLabour.Methods.Count(m => m.Name == "ValidateOrderChangeEntityAwakeState" && !m.IsStatic && m.ReturnType.FullName == "System.Boolean" && m.Parameters.Count == 1 && m.Parameters[0].ParameterType.FullName == "Amplitude.Mercury.Interop.OrderChangeEntityAwakeState") != 1)
        {
            Console.Error.WriteLine("[REFLECT FAIL] R27 DepartmentOfDefense veterancy / Unit XP / DepartmentOfLabour awake bindings not found.");
            return false;
        }
        var simSettlementR29 = FindTypeInManagedAssemblies("Amplitude.Mercury.Simulation.Settlement", parameters);
        var battleReportUnitInfo = FindTypeInManagedAssemblies("Amplitude.Mercury.Interop.BattleReportUnitInfo", parameters);
        if (simSettlementR29 == null ||
            FindFieldInHierarchy(simSettlementR29, "UnitSpawnPositions")?.FieldType.FullName != "Amplitude.Mercury.WorldPosition[]" ||
            battleReportUnitInfo == null ||
            FindFieldInHierarchy(battleReportUnitInfo, "LandSpeed")?.FieldType.FullName != "System.Int32" ||
            FindFieldInHierarchy(battleReportUnitInfo, "NavalSpeed")?.FieldType.FullName != "System.Int32")
        {
            Console.Error.WriteLine("[REFLECT FAIL] R29 Settlement.UnitSpawnPositions or BattleReportUnitInfo.LandSpeed/NavalSpeed bindings not found.");
            return false;
        }
        var constrHelper = FindTypeInManagedAssemblies("Amplitude.Mercury.Simulation.ConstructibleHelper", parameters);
        var simTerritory = FindTypeInManagedAssemblies("Amplitude.Mercury.Simulation.Territory", parameters);
        var simSquadron = FindTypeInManagedAssemblies("Amplitude.Mercury.Simulation.Squadron", parameters);
        var stealthAnc = FindTypeInManagedAssemblies("Amplitude.Mercury.Simulation.StealthAncillary", parameters);
        var aaWorker = FindTypeInManagedAssemblies("Amplitude.Mercury.Simulation.AntiAirBreakdownWorker", parameters);
        if (constrHelper == null ||
            constrHelper.Methods.Count(m => m.Name == "FillValidPositionFor" && m.IsStatic && m.Parameters.Count == 3 && m.Parameters[0].ParameterType.FullName == "Amplitude.Mercury.Data.Simulation.ExtensionDistrictDefinition" && m.Parameters[1].ParameterType.FullName == "Amplitude.Mercury.Simulation.Settlement") != 1 ||
            constrHelper.Methods.Count(m => m.Name == "CheckRadius" && m.IsStatic && m.ReturnType.FullName == "System.Boolean" && m.Parameters.Count == 4 && m.Parameters[3].ParameterType.FullName == "Amplitude.Mercury.Interop.DistrictPlacementFailureFlags&") != 1 ||
            constrHelper.Methods.Count(m => m.Name == "CheckPrerequisite" && m.IsStatic && m.Parameters.Count == 4 && m.Parameters[0].ParameterType.FullName == "Amplitude.Mercury.Data.Simulation.ConstructibleActionDefinition" && m.Parameters[1].ParameterType.FullName == "Amplitude.Mercury.Simulation.Settlement") != 1 ||
            simDod.Methods.Count(m => m.Name == "GetSquadronType" && m.IsStatic && m.Parameters.Count == 1 && m.Parameters[0].ParameterType.FullName == "Amplitude.Mercury.Simulation.Squadron") != 1 ||
            simSquadron == null || FindFieldInHierarchy(simSquadron, "TerritoryIndex")?.FieldType.FullName != "System.Int32" ||
            simTerritory == null ||
            FindFieldInHierarchy(simTerritory, "AdjacentTerritories")?.FieldType.FullName != "System.Int32[]" ||
            FindFieldInHierarchy(simTerritory, "Districts") == null ||
            FindFieldInHierarchy(simTerritory, "PatrollingUnits") == null ||
            FindFieldInHierarchy(simTerritory, "Armies") == null ||
            stealthAnc == null ||
            stealthAnc.Methods.Count(m => m.Name == "IsCollectionInvisible" && m.IsStatic && m.ReturnType.FullName == "System.Boolean" && m.Parameters.Count == 2) != 1 ||
            aaWorker == null ||
            FindFieldInHierarchy(simEval, "antiAirBreakdownWorker")?.FieldType.FullName != "Amplitude.Mercury.Simulation.AntiAirBreakdownWorker" ||
            aaWorker.Methods.Count(m => m.Name == "Clear" && !m.IsStatic && m.Parameters.Count == 0) != 1 ||
            aaWorker.Methods.Count(m => m.Name == "AddPart" && !m.IsStatic && m.Parameters.Count == 3) != 1 ||
            aaWorker.Methods.Count(m => m.Name == "Translate" && !m.IsStatic && m.Parameters.Count == 1) != 1)
        {
            Console.Error.WriteLine("[REFLECT FAIL] R30 ConstructibleHelper / DepartmentOfDefense.GetSquadronType / Territory / StealthAncillary / AntiAirBreakdownWorker bindings not found.");
            return false;
        }
        var simArmy = FindTypeInManagedAssemblies("Amplitude.Mercury.Simulation.Army", parameters);
        if (simArmy == null ||
            FindFieldInHierarchy(simArmy, "GrowthStock") == null ||
            FindFieldInHierarchy(simArmy, "GrowthLimit") == null)
        {
            Console.Error.WriteLine("[REFLECT FAIL] SR19 Simulation.Army nomadic GrowthStock/GrowthLimit bindings not found.");
            return false;
        }
        Console.WriteLine("[REFLECT OK] DepartmentOfCommunication, DepartmentOfBattles, DepartmentOfForeignAffairs, BattleArena/BattleTile/District, PollutionManager, MajorEmpire L1, DepartmentOfScience/TechnologyQueue, DepartmentOfResources, SimulationEventEffect.Localize, R21 Squadron/Treasury/NationalProject, R22 World/Airport/Construction, R23 EmpireInfo/Technology L1, R24 NationalProject/District L1, R25 LateUpdate/Nuclear District, R26 AISynchronizationController.SandboxFrameOfLastSynchronization, R27 Unit Veterancy XP & DepartmentOfLabour Awake, R29 Settlement.UnitSpawnPositions & BattleReportUnitInfo Speed, R30 NativePlacement/SquadronType/ForeignAntiAir, SR19 Army.GrowthStock/GrowthLimit.");
        return true;
    }
}
