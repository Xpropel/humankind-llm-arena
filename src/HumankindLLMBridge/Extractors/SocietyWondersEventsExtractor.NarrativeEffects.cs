using System;
using System.Collections.Generic;
using Amplitude;
using Amplitude.Mercury.Data.Simulation;
using HumankindArena.Contracts;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;
using AIEmpire = Amplitude.Mercury.Interop.AI.Entities.MajorEmpire;

namespace HumankindLLMBridge
{
    internal static partial class CompleteHumanStateExtractor
    {
        private static bool LiveSafeNarrativeLocalizationTarget(
            EmpireCompleteHumanView view, AIEmpire me, ulong target)
        {
            if (target == 0UL || me == null) return false;
            var world = AISnapshots.World;
            if (world?.TerritoryInfo != null)
            {
                for (int i = 0; i < world.TerritoryInfo.Length; i++)
                {
                    var ti = world.TerritoryInfo[i];
                    if ((ulong)ti.GUID == target && ti.EmpireIndex == me.EmpireIndex)
                        return true;
                }
            }
            var game = AISnapshots.Game;
            if (game?.MajorEmpires != null && view?.Meta != null)
            {
                for (int e = 0; e < game.MajorEmpires.Length; e++)
                {
                    var emp = game.MajorEmpires[e];
                    if (emp == null || !emp.IsAlive) continue;
                    if ((ulong)emp.SimulationEntityGUID == target &&
                        (emp.EmpireIndex == me.EmpireIndex || DiplomaticViewerRules.KnowsMajor(view.Meta, emp.EmpireIndex)))
                        return true;
                }
            }
            return false;
        }

        private static void AppendScopeTag(NarrativeEffectDto row, string tag)
        {
            if (row == null || string.IsNullOrWhiteSpace(tag)) return;
            string clean = tag.Trim();
            row.TargetScope = string.IsNullOrWhiteSpace(row.TargetScope)
                ? clean
                : row.TargetScope + " / " + clean;
        }

        private static void PopulateExtendedPublicEffect(
            SimulationEventEffect eff,
            NarrativeEffectDto row,
            Action<StaticString> addName)
        {
            switch (eff)
            {
                case SimulationEventEffect_ForceCivicChoice forceCivic:
                    addName(forceCivic.CivicDefinition.ElementName);
                    row.Amount = forceCivic.ChoiceIndex;
                    AppendScopeTag(row, forceCivic.TargetID);
                    break;
                case SimulationEventEffect_ApplyDiplomaticDescriptor dipDesc:
                    addName(dipDesc.Descriptor.ElementName);
                    AppendScopeTag(row, dipDesc.TargetID);
                    break;
                case SimulationEventEffect_AddAutoBuilder autoBuild:
                    addName(autoBuild.ConstructibleReference.ElementName);
                    AppendScopeTag(row, autoBuild.TargetID);
                    AppendScopeTag(row, "Camp=" + autoBuild.SettlementStatusPrerequisite.CampConstraint +
                        ",City=" + autoBuild.SettlementStatusPrerequisite.CityConstraint +
                        ",Occupied=" + autoBuild.SettlementStatusPrerequisite.OccupiedCityConstraint);
                    break;
                case SimulationEventEffect_AddEmpireWidePathfindingFlags pathFlags:
                    row.DefinitionNames.Add(pathFlags.PathfindingFlags.ToString());
                    AppendScopeTag(row, pathFlags.TargetID);
                    break;
                case SimulationEventEffect_UnlockResource unlockRes:
                    if (unlockRes.ResourceReferences != null)
                        foreach (var r in unlockRes.ResourceReferences) addName(r.ElementName);
                    AppendScopeTag(row, unlockRes.TargetID);
                    break;
                case SimulationEventEffect_ProhibitResource prohibitRes:
                    addName(prohibitRes.ResourceReference.ElementName);
                    AppendScopeTag(row, prohibitRes.TargetID);
                    break;
                case SimulationEventEffect_ProhibitConstructibles prohibitConst:
                    if (prohibitConst.ConstructibleReferences != null)
                        foreach (var c in prohibitConst.ConstructibleReferences) addName(c.ElementName);
                    AppendScopeTag(row, prohibitConst.TargetID);
                    break;
                case SimulationEventEffect_UnlockEmpireExoticAbilityFlags exoticFlags:
                    row.DefinitionNames.Add(exoticFlags.AbilityType.ToString());
                    AppendScopeTag(row, exoticFlags.TargetID);
                    break;
                case SimulationEventEffect_UnlockSettlementStartingPackage startPkg:
                    addName(startPkg.StartingPackageReference.ElementName);
                    AppendScopeTag(row, startPkg.TargetID);
                    break;
                case SimulationEventEffect_SpawnArmyFromFamillyAt spawnFam:
                    if (spawnFam.UnitFamillies != null)
                        foreach (var u in spawnFam.UnitFamillies) addName(u.ElementName);
                    AppendScopeTag(row, spawnFam.ArmyName);
                    break;
                case SimulationEventEffect_SpawnNavalArmyOnSettlement spawnNaval:
                    if (spawnNaval.UnitDefinitions != null)
                        foreach (var u in spawnNaval.UnitDefinitions) addName(u.ElementName);
                    AppendScopeTag(row, spawnNaval.ArmyName);
                    break;
                case SimulationEventEffect_SpawnSettlement spawnSett:
                    row.DefinitionNames.Add(spawnSett.SettlementStatus.ToString());
                    AppendScopeTag(row, spawnSett.SettlementName);
                    break;
                case SimulationEventEffect_RemoveSettlementImprovement removeImp:
                    addName(removeImp.ImprovementDefinition.ElementName);
                    AppendScopeTag(row, removeImp.TargetID);
                    break;
                case SimulationEventEffect_ResetAllCivics resetCivics:
                    row.DefinitionNames.Add(resetCivics.ResetAlsoIdeologicalAxis
                        ? "ResetAlsoIdeologicalAxis=true"
                        : "ResetAlsoIdeologicalAxis=false");
                    AppendScopeTag(row, resetCivics.TargetID);
                    break;
                case SimulationEventEffect_GiveVision giveVision:
                    row.Duration = giveVision.Duration;
                    row.DefinitionNames.Add("VisionRange=" + giveVision.VisionRange);
                    row.DefinitionNames.Add("DetectionRange=" + giveVision.DetectionRange);
                    row.DefinitionNames.Add("VisionHeight=" + giveVision.VisionHeight);
                    AppendScopeTag(row, giveVision.TargetID);
                    break;
                case SimulationEventEffect_RevealNewWorld revealNewWorld:
                    row.Amount = revealNewWorld.NumberOfTileToReveal;
                    AppendScopeTag(row, revealNewWorld.TargetID);
                    break;
                case SimulationEventEffect_RevealRandomOceanicTiles revealOcean:
                    row.Amount = revealOcean.VisionRadius;
                    AppendScopeTag(row, revealOcean.TargetID);
                    break;
                case SimulationEventEffect_KillUnitFromArmy killUnit:
                    if (!string.IsNullOrWhiteSpace(killUnit.UnitsToKill))
                        row.DefinitionNames.Add("Units=" + killUnit.UnitsToKill.Trim());
                    AppendScopeTag(row, killUnit.ArmyID);
                    break;
                case SimulationEventEffect_AddOrRemoveWarScore warScore:
                    row.Amount = warScore.Amount;
                    row.DefinitionNames.Add(warScore.MoralInfluenceType.ToString());
                    AppendScopeTag(row, warScore.TargetID);
                    break;
                case SimulationEventEffect_AddPollution pollution:
                    row.Amount = pollution.Amount;
                    row.DefinitionNames.Add(pollution.PollutionType.ToString());
                    AppendScopeTag(row, pollution.TargetID);
                    break;
                case SimulationEventEffect_AddEmpireNaming naming:
                    addName(naming.EmpireNamingDefinition.ElementName);
                    AppendScopeTag(row, naming.TargetID);
                    break;
                case SimulationEventEffect_LaunchSatellite sat:
                    addName(sat.HeightCoverageRpnReference.ElementName);
                    row.Amount = NativeValue.Exact(sat.HeightCoverageLevel);
                    AppendScopeTag(row, sat.TargetID);
                    break;
                case SimulationEventEffect_TriggerCustomEndGame customEnd:
                    addName(customEnd.CustomEndGameUIMapper.ElementName);
                    break;
                case SimulationEventEffect_ArtificialWonderParticipationReward wonderReward:
                    row.DefinitionNames.Add(wonderReward.RewardType.ToString());
                    addName(wonderReward.RewardAmount.ElementName);
                    break;
            }
        }
    }
}
