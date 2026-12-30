#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost
{
    public static class ViewerUnitFacts
    {
        // A stale merge can briefly contain duplicate GUIDs. Do not choose one arbitrarily.
        public static bool TryLocate(EmpireCompleteHumanView view, ulong id, out ArmyCompleteState army, out UnitCompleteState unit)
        {
            army = null;
            unit = null;
            if (id == 0 || view?.Meta == null || view.Meta.EmpireIndex < 0 || view.Military?.OwnArmies == null)
                return false;
            foreach (var stack in view.Military.OwnArmies)
            {
                if (stack == null || stack.ArmyGuid == 0 || stack.OwnerEmpireIndex != view.Meta.EmpireIndex ||
                    stack.Units == null) continue;
                foreach (var row in stack.Units)
                {
                    if (row == null || row.UnitGuid != id) continue;
                    if (unit != null)
                    {
                        army = null;
                        unit = null;
                        return false;
                    }
                    army = stack;
                    unit = row;
                }
            }
            return unit != null;
        }

        // Raw FixedPoint endpoints are already mapped to null by the bridge.
        private static bool Known(float value) => value >= 0 && float.IsFinite(value);
        public static string Number(float? value)=>value.HasValue?Number(value.Value):"Unknown";

        // Prefer the original FixedPoint ratio when supplied. Legacy player
        // snapshots carry only Single values. Do not manufacture decimal precision.
        public static string Measure(decimal? exact,float? legacy) =>
            exact.HasValue ? exact.Value.ToString("G29",CultureInfo.InvariantCulture) : Number(legacy);
        public static string Number(float value) =>
            Known(value) ? value.ToString("0.###", CultureInfo.InvariantCulture) : "Unknown";

        // A displayed sum is complete only if every observed member has a strength.
        public static string TotalStrength(IEnumerable<ArmyCompleteState> armies)
        {
            if (armies==null)return "Unknown";
            decimal total=0;
            foreach(var army in armies)
            {
                var value=CityReadings.Value(army?.CombatStrengthExact,army?.CombatStrength);
                if (!value.HasValue || value.Value<0)return "Unknown";
                total+=value.Value;
            }
            return total.ToString("G29",CultureInfo.InvariantCulture);
        }

        public static string LandStrength(ArmyCompleteState army)
        {
            if(army?.Units==null || army.Units.Count==0)return "Unknown";
            decimal total=0;
            foreach(var unit in army.Units)
            {
                var value=CityReadings.Value(unit?.LandCombatStrengthExact,unit?.LandCombatStrength);
                if(!value.HasValue || value.Value<0)return "Unknown";
                total+=value.Value;
            }
            return total.ToString("G29",CultureInfo.InvariantCulture);
        }

        // A host display calculation over an explicit native interval. Never manufacture
        // a threshold from a unit class, a level or a rounded FixedPoint sentinel.
        public static string ExperienceRemaining(DefinitionEffectGroupDto card)
        {
            if (card?.Context != "Veterancy" || card.BooleanValues == null ||
                !card.BooleanValues.TryGetValue("IsMaxLevel", out bool max)) return "Unknown";
            if (max) return "MaxLevel";
            var numbers = card.NumericValues;
            if (numbers == null || !numbers.TryGetValue("CurrentExperience", out var current) ||
                !numbers.TryGetValue("UpperExperienceThreshold", out var high) ||
                !numbers.TryGetValue("LowerExperienceThreshold", out var low) ||
                !current.HasValue || !low.HasValue || !high.HasValue ||
                low < 0 || high <= low || current < low || current > high) return "Unknown";
            return (high.Value - current.Value).ToString("G29", CultureInfo.InvariantCulture);
        }
    }
}
