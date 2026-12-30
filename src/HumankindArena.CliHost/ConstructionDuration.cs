using System;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost
{
    /// <summary>Whole production ticks at the current rate, before reserves or overflow. -1 means unknown.</summary>
    public static class ConstructionDuration
    {
        // The bridge removes invalid FixedPoint values before formatting. A large finite
        // cost is not a sentinel. WholeTurns is a legacy offline estimate only.
        internal const float PriceLimit = float.MaxValue;

        public static decimal? ObservedAmount(decimal? exact, float? old)
        {
            if (exact.HasValue) return exact >= 0m ? exact : null;
            return old is >= 0f && decimal.TryParse(old.Value.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
                System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var parsed)
                ? parsed : null;
        }

        public static decimal? ProjectInvestment(EmpireWideConstructionDto project) =>
            ObservedAmount(project.InvestedExact, project.Invested >= 0f ? project.Invested : project.InvestedResource);
        public static decimal? ProjectCost(EmpireWideConstructionDto project) =>
            ObservedAmount(project.CostExact, project.Cost);

        public static string ProjectProgress(EmpireWideConstructionDto project)
        {
            decimal? invested = ProjectInvestment(project), cost = ProjectCost(project);
            return invested.HasValue && cost.HasValue ? $"{invested:0.###}/{cost:0.###}" : "Progress=Unknown";
        }

        public static int? Estimate(decimal? cost, decimal? invested, float? rate) =>
            EstimateExact(cost, invested, CityReadings.Value(null, rate));

        public static int? EstimateExact(decimal? cost, decimal? invested, decimal? rate)
        {
            if (!cost.HasValue || cost <= 0 || !invested.HasValue || invested < 0) return null;
            if (invested >= cost) return 0;
            if (!rate.HasValue || rate.Value <= 0) return null;
            decimal remaining = cost.Value - invested.Value;
            decimal income = rate.Value;
            if (income < 1m && remaining > int.MaxValue * income) return null;
            decimal turns = Math.Ceiling(remaining / income);
            return turns is > 0m and <= int.MaxValue ? (int)turns : null;
        }

        /// <summary>@native-sentinel Legacy offline turn estimate; returns -1 when cost, invested, or rate cannot produce a finite turn count.</summary>
        public static int WholeTurnsExact(decimal cost, decimal invested, float rate)
        {
            if (cost <= 0m || invested < 0m) return -1;
            if (invested >= cost) return 0;
            if (!float.IsFinite(rate) || rate <= 0f) return -1;
            if (rate >= (float)decimal.MaxValue) return 1;
            decimal income = (decimal)rate;
            if (income <= 0m) return -1;
            decimal remaining = cost - invested;
            if (income >= remaining) return 1;
            if (income < 1m && remaining > int.MaxValue * income) return -1;
            decimal turns = Math.Ceiling(remaining / income);
            return turns <= int.MaxValue ? (int)turns : -1;
        }

        /// <summary>@native-sentinel Legacy offline turn estimate; returns -1 when cost, invested, or industryPerTurn cannot produce a finite turn count.</summary>
        public static int WholeTurns(float cost, float invested, float industryPerTurn)
        {
            // Missing/sentinel costs and a zero rate (e.g. Science Mode) cannot provide a duration.
            if (!(cost > 0f && cost < PriceLimit) || !(invested >= 0f && invested < PriceLimit)) return -1;
            if (invested >= cost) return 0;
            if (!(industryPerTurn > 0f) || float.IsInfinity(industryPerTurn)) return -1;
            // Snapshots use floats converted from engine fixed point. Subtract as decimal to avoid
            // charging two ticks when e.g. 500.1 - 500 is microscopically larger than 0.1 in binary.
            if (industryPerTurn > cost) return 1;
            if ((double)(cost - invested) / industryPerTurn > int.MaxValue) return -1;
            if (cost >= (float)decimal.MaxValue)
            {
                // Legacy Single observations can exceed Decimal's range. The quotient
                // remains meaningful even then, without inventing a game price limit.
                double count=Math.Ceiling(((double)cost - invested) / industryPerTurn);
                return count is >0 and <=int.MaxValue ? (int)count : -1;
            }
            decimal rate = (decimal)industryPerTurn;
            if (rate <= 0m) return -1;
            decimal ticks = Math.Ceiling(((decimal)cost - (decimal)invested) / rate);
            return ticks > 0 && ticks <= int.MaxValue ? (int)ticks : -1;
        }
    }
}
