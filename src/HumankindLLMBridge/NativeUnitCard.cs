using System.Collections.Generic;
using Amplitude;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using HumankindArena.Contracts;

namespace HumankindLLMBridge
{
    internal abstract class NativeCard
    {
        private readonly Dictionary<string, decimal?> numbers = new Dictionary<string, decimal?>();
        private readonly Dictionary<string, bool> flags = new Dictionary<string, bool>();
        private readonly List<string> lines = new List<string>();

        protected void AddNumber(string name, FixedPoint value)
        {
            var number = NativeValue.Exact(value);
            numbers[name] = number;
            if (number.HasValue)
                lines.Add(name + ": " + number.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        protected void AddInt(string name, int value)
        {
            numbers[name] = value;
            lines.Add(name + ": " + value.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        protected void AddFlag(string name, bool value)
        {
            flags[name] = value;
            lines.Add(name + ": " + (value ? "true" : "false"));
        }

        internal void CopyTo(DefinitionEffectGroupDto group, List<string> text)
        {
            foreach (var pair in numbers) group.NumericValues[pair.Key] = pair.Value;
            foreach (var pair in flags) group.BooleanValues[pair.Key] = pair.Value;
            text.AddRange(lines);
        }
    }

    internal sealed class UnitPropertiesSnapshot : NativeCard
    {
        internal static int? ReadUnitPopCost(UnitDefinition definition)
        {
            if (definition == null) return null;
            int popCost = definition.PopulationInstantCostDefinition.Constant;
            return popCost >= 0 && popCost != int.MaxValue ? (int?)popCost : null;
        }

        internal void AddUnitPopCost(int? popCost)
        {
            if (!popCost.HasValue || popCost.Value < 0 || popCost.Value == int.MaxValue) return;
            AddInt("PopCost", popCost.Value);
        }

        /// <summary>Main-thread capture. Definition mode (context=Zero) is viewer-independent; the instance
        /// overload (<c>includeInstanceFields</c>) additionally copies the per-unit live fields.</summary>
        internal void Capture(UnitPropertiesEvaluation properties, bool includeInstanceFields = false)
        {
            AddFlag("IsAir", properties.IsAir);
            AddFlag("IsNaval", properties.IsNaval);
            AddNumber("HitPoints", properties.HitPoints);
            AddNumber("HealthRatio", properties.HealthRatio);
            AddNumber("HealthRegen", properties.HealthRegen);
            AddNumber("HealthRegenAfterBattle", properties.HealthRegenAfterBattle);
            AddNumber("BaseStrength", properties.BaseStrength);
            AddNumber("CombatStrength", properties.CombatStrength);
            AddNumber("AntiAirCombatStrength", properties.AntiAirCombatStrength);
            AddNumber("MovementRatio", properties.MovementRatio);
            AddNumber("LandSpeed", properties.LandSpeed);
            AddNumber("NavalSpeed", properties.NavalSpeed);
            AddNumber("AttackRange", properties.AttackRange);
            AddNumber("UnitUpkeep", properties.UnitUpkeep);
            AddNumber("VisionRange", properties.VisionRange);
            AddNumber("StealthValue", properties.StealthValue);
            AddNumber("StealthMax", properties.StealthMax);
            AddNumber("StealthRegen", properties.StealthRegen);
            AddNumber("StealthDetection", properties.StealthDetection);
            AddNumber("LostAtSeaDamageRatio", properties.LostAtSeaDamageRatio);
            AddNumber("TrespassingDamageRatio", properties.TrespassingDamageRatio);
            AddNumber("SpyHuntDamageRatio", properties.SpyHuntDamageRatio);
            AddNumber("AttritionDamageRatio", properties.AttritionDamageRatio);
            if (includeInstanceFields)
            {
                AddFlag("IsVehicle", properties.IsVehicle);
                AddNumber("Veterancy", properties.Veterancy);
                AddNumber("HitPointsNet", properties.HitPointsNet);
                AddNumber("RemainingHitPoints", properties.RemainingHitPoints);
                AddNumber("MissingHitPoints", properties.MissingHitPoints);
                AddNumber("UnitsKilled", properties.UnitsKilled);
            }
        }

    }

    internal sealed class VeterancySnapshot : NativeCard
    {
        internal void Capture(RequestVeterancyEvaluation evaluation)
        {
            AddNumber("CurrentVeterancyLevel", evaluation.CurrentVeterancyLevel);
            AddFlag("IsMaxLevel", evaluation.IsMaxLevel);
            AddNumber("CurrentExperience", evaluation.CurrentExperience);
            AddNumber("LowerExperienceThreshold", evaluation.LowerExperienceThreshold);
            AddNumber("UpperExperienceThreshold", evaluation.UpperExperienceThreshold);
        }
    }

}
