#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    public static class InfrastructureSelection
    {
        public const string Field = "expectedImprovements";

        // Retain the game's actual per-family order. Native CurrentDefinition is the
        // final member of BuiltImprovements. Never infer it from a level or the name.
        public static bool Complete(List<BuiltInfrastructureDto> rows)
        {
            if (rows == null || rows.Any(b => b == null || string.IsNullOrWhiteSpace(b.DefinitionName) ||
                string.IsNullOrWhiteSpace(b.FamilyName) || !b.IsLastOfFamily.HasValue) ||
                rows.Select(b=>b.DefinitionName).Distinct(StringComparer.Ordinal).Count() != rows.Count) return false;
            return rows.GroupBy(b=>b.FamilyName,StringComparer.Ordinal).All(family =>
                family.Count(b=>b.IsLastOfFamily==true) == 1 && family.Last().IsLastOfFamily == true);
        }

        public static string Bind(ulong city, List<BuiltInfrastructureDto> rows, string name)
        {
            if (city == 0 || !Complete(rows) || rows.Count(b=>b.DefinitionName == name && b.IsLastOfFamily == true) != 1)
                return null;
            var key = new StringBuilder(city.ToString(CultureInfo.InvariantCulture));
            void Part(string s) => key.Append('|').Append(s.Length.ToString(CultureInfo.InvariantCulture)).Append('/').Append(s);
            Part(name);
            foreach (var row in rows) { Part(row.FamilyName); Part(row.DefinitionName); }
            return key.ToString();
        }

        public static SettlementCompleteState Find(EmpireCompleteHumanView view, ulong city)
        {
            if (view?.Settlements == null || city == 0 || view.UnavailableSections == null ||
                view.UnavailableSections.Count != 0) return null;
            var matches = view.Settlements.Where(s=>s != null && s.SettlementGuid == city).Take(2).ToArray();
            return matches.Length == 1 && matches[0].Status == "City" && matches[0].BuiltInfrastructuresObserved == true &&
                Complete(matches[0].BuiltInfrastructures) ? matches[0] : null;
        }

        public static string Bind(EmpireCompleteHumanView view, ulong city, string name) =>
            Bind(city,Find(view,city)?.BuiltInfrastructures,name);
    }
}
