#nullable disable
using System;
using System.Collections.Generic;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    // Controls from the player's own empire banner / settlement output panel.
    // Admission depends on a matching observation, never property values, modifier counts,
    // a global UI title, or the set of fields on a simulation entity.
    public sealed class PlayerPropertyCatalog
    {
        private readonly SortedSet<string> labels = new SortedSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> roots = new HashSet<string>(StringComparer.Ordinal);
        public List<string> Options() => new List<string>(labels);
        public bool Owned { get; private set; }
        public bool Empire { get; private set; }

        public static bool Current(EmpireCompleteHumanView view) =>
            Version.TryParse(view?.Meta?.BridgeVersion, out var ver) && ver >= new Version(0, 6, 19);

        public static bool Identifier(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return false;
            foreach (var ch in text) if (!(char.IsLetterOrDigit(ch) || ch == '_')) return false;
            return true;
        }

        private void Add(string name, bool observed)
        {
            if (!observed || !Identifier(name)) return;
            roots.Add(name);
            labels.Add(name);
        }

        private void Pair(string name, string child, bool observed)
        {
            if (observed && Identifier(name) && Identifier(child)) labels.Add(name + ":" + child);
        }

        public static PlayerPropertyCatalog Read(EmpireCompleteHumanView v, ulong id)
        {
            var result = new PlayerPropertyCatalog();
            if (id == 0 || v?.Meta == null || v.Meta.EmpireIndex < 0) return result;
            SettlementCompleteState city = null;
            if (v.Settlements != null)
                foreach (var c in v.Settlements)
                    if (c?.SettlementGuid == id)
                    {
                        if (city != null || v.Meta.EmpireGuid == id) return result;
                        city = c;
                    }

            if (v.Meta.EmpireGuid == id)
            {
                var e = v.Economy;
                if (e == null) return result;
                result.Owned = true;
                result.Empire = true;
                // ManagementBanner_Money, TechnologyScreen and ManagementBanner_CityCap.
                // The influence and faith keys are the actual display breakdowns already
                // supplied by MetaEraEconomyExtractor for this same observed empire.
                result.Add(nameof(e.MoneyNet), e.MoneyNetExact.HasValue || e.MoneyNet.HasValue);
                result.Add(nameof(e.ResearchNet), e.ResearchNetExact.HasValue || e.ResearchNet.HasValue);
                result.Add(nameof(e.CityCap), e.CityCounts?.ViewerEmpireIndex == v.Meta.EmpireIndex &&
                    e.CityCounts.Turn == v.Meta.Turn && e.CityCounts.SandboxFrame == v.Meta.SandboxFrame);
                result.Add(nameof(e.InfluenceNet), e.InfluenceNetExact.HasValue || e.InfluenceNet.HasValue);
                result.Add("SumOfFaithInEmpire", e.FaithTotalExact.HasValue || e.FaithTotal.HasValue);
                return result;
            }
            if (city == null) return result;
            result.Owned = true;
            var live = city.LiveMeasures;
            var exact = live?.ExactYields;
            // SettlementScreen_HeaderPanel and PopulationManagementPanel_AdvancedOutputsGroup.
            result.Add(nameof(city.Fortification), exact?.Fortification != null || city.Fortification.HasValue);
            result.Add("PublicOrderTarget", exact?.StabilityTarget != null || city.StabilityTarget.HasValue);
            // PopulationManagementPanel_OutputItem::.cctor binds the three specific
            // parent / sub-property pairs. The second name is never an independent input.
            bool food = live?.Growth?.Net != null || city.GrowthNet.HasValue;
            bool industry = exact?.Industry != null || city.Yields?.Industry != null;
            bool science = exact?.Science != null || city.Yields?.Science != null;
            result.Add(nameof(city.GrowthNet), food);
            result.Pair(nameof(city.GrowthNet), nameof(city.FoodProduced),
                food && (exact?.FoodProduced != null || city.FoodProduced.HasValue));
            result.Add("MoneyNet", exact?.Money != null || city.Yields?.Money != null);
            result.Add("ProductionNet", industry);
            result.Add("ScienceNet", science);
            result.Pair(nameof(SettlementLiveMeasuresDto.ProductionNetAfterAffinityBonuses), "ProductionNet",
                industry && (live?.ProductionNetAfterAffinityBonusesExact != null || live?.ProductionNetAfterAffinityBonuses != null));
            result.Pair(nameof(SettlementLiveMeasuresDto.ScienceNetAfterAffinityBonuses), "ScienceNet",
                science && (live?.ScienceNetAfterAffinityBonusesExact != null || live?.ScienceNetAfterAffinityBonuses != null));
            // RefreshAllDataPerWorkplaceTypes writes ValuePerPopProperty for each native
            // production role. A role alone without its current per-person gain is insufficient.
            if (city.Workplaces != null)
                foreach (var item in city.Workplaces)
                    if (item?.GainPerPopulation != null && EmpirePreviewChecks.ValidWorkplaceName(item.WorkplaceType))
                    {
                        var key = item.WorkplaceType;
                        if (key == nameof(FimsDto.Food) || key == nameof(FimsDto.Industry) ||
                            key == nameof(FimsDto.Money) || key == nameof(FimsDto.Science))
                            result.Add(key + "WorkplaceGainPerPopulation", true);
                    }
            return result;
        }

        public bool Contains(string name, string sub) => Identifier(name) &&
            (sub == null ? roots.Contains(name) : Identifier(sub) && labels.Contains(name + ":" + sub));

        // Titles can be localized or duplicated. A title disambiguates only one
        // already visible root. No fuzzy selection and no alias for a child input.
        public string Resolve(string request, string sub, Func<string,string> title)
        {
            if (Contains(request, sub)) return request;
            if (sub != null || !Identifier(request) || title == null) return null;
            string unique = null;
            foreach (string key in roots)
            {
                var label = title(key);
                if (string.IsNullOrWhiteSpace(label) ||
                    !string.Equals(label.Trim(), request, StringComparison.OrdinalIgnoreCase)) continue;
                if (unique != null) return null;
                unique = key;
            }
            return unique;
        }

        public bool Safe(PropertyBreakdownPreviewDto payload, bool success)
        {
            if (!Owned || payload == null || payload.IsEditableStockProperty.HasValue ||
                payload.TopMatchedDisplayTitle != null) return false;
            if (success)
                return Contains(payload.PropertyName, payload.SubPropertyName) && payload.AvailablePropertyNames == null;
            if (payload.LocalizedPropertyName != null || payload.AvailablePropertyNames == null ||
                payload.AvailablePropertyNames.Count != labels.Count) return false;
            int index = 0;
            foreach (string name in labels)
                if (payload.AvailablePropertyNames[index++] != name) return false;
            return true;
        }
    }
}
