using HumankindArena.Contracts;
using System;
using System.Collections.Generic;

namespace HumankindArena.CliHost
{
    /// <summary>Viewer-local city action conditions and one concrete target per empire-wide action.</summary>
    public static class SettlementAdminProjection
    {
        public static void AddLocalRows(List<SettlementActionSummaryDto> rows, SettlementCompleteState city, bool own)
        {
            // A valid expert workplace permutation is available to every owned City. This does
            // not assert that any arbitrary policy name supplied by a caller exists in the database.
            bool known = own && city.SettlementGuid != 0 && !string.IsNullOrEmpty(city.Status) && city.Status != "None";
            var policy = new SettlementActionSummaryDto
            {
                OperationName = "policy", ActionName = "SetAssignmentPolicyDefinition",
                ItemName = own ? city.PopulationAssignmentPolicyName ?? string.Empty : string.Empty
            };
            SetVerdict(policy, known ? city.Status == "City" : (bool?)null);
            rows.Add(policy);
        }

        private static void SetVerdict(SettlementActionSummaryDto row, bool? available)
        {
            row.AvailabilityKnown = available.HasValue;
            row.IsAvailable = row.CanDoNow = available == true;
        }

        // One positive proof is sufficient. A blocked candidate cannot rule out a different,
        // unresolved target. Empty or partial source lists do not prove that no targets exist.
        private sealed class TargetSummary
        {
            private string? _name, _failure;
            private bool _ready, _unknown;

            internal void Include(string? name, bool? available, string failure = "")
            {
                if (_ready) return;
                if (string.IsNullOrWhiteSpace(name) || !available.HasValue) { _unknown = true; return; }
                if (_name != null && !available.Value) return;
                _name = name;
                _ready = available.Value;
                _failure = failure;
            }

            internal void Apply(SettlementActionSummaryDto row)
            {
                bool known = _ready || (!_unknown && _name != null);
                SetVerdict(row, known ? _ready : (bool?)null);
                row.ItemName = known ? _name ?? string.Empty : string.Empty;
                row.FailureFlags = known && !_ready ? _failure ?? string.Empty : string.Empty;
            }
        }

        // Build a display-only list. Do not write a projected verdict back to the wire snapshot.
        public static List<SettlementActionSummaryDto> Read(EmpireCompleteHumanView? view, SettlementCompleteState? city)
        {
            var rows = new List<SettlementActionSummaryDto>();
            if (city?.SettlementActionSummaries == null) return rows;
            foreach (var row in city.SettlementActionSummaries)
            {
                if (row == null || row.OperationName is "cancel_camp" or "cancel_project") continue;
                if (row.OperationName is "revolution" or "unclaim_wonder" &&
                    view?.Meta != null && view.Settlements.Contains(city))
                    rows.Add(new SettlementActionSummaryDto { OperationName = row.OperationName, ActionName = row.ActionName });
                else rows.Add(row);
            }
            if (view?.Meta != null && view.Settlements.Contains(city))
                Refresh(view, view.Meta.EmpireIndex, rows);
            return rows;
        }

        public static void RefreshEmpireRows(EmpireCompleteHumanView view, int viewer) =>
            Refresh(view, viewer, view.Settlements.SelectMany(s => s.SettlementActionSummaries));

        private static void Refresh(EmpireCompleteHumanView view, int viewer, IEnumerable<SettlementActionSummaryDto> rows)
        {
            if (viewer < 0 || view?.Meta == null || view.Meta.EmpireIndex != viewer || view.Settlements == null) return;
            var wonders = new TargetSummary();
            var wp = view.WondersAndProjects;
            if (wp?.ArtificialWonders != null)
                foreach (var wonder in wp.ArtificialWonders)
                {
                    if (wonder == null || !wonder.IsClaimedByViewer || wonder.ClaimerEmpireIndex != viewer ||
                        wonder.IsBuilt || wonder.Status == "Built" || wonder.Status == "Destroyed") continue;
                    wonders.Include(wonder.DefinitionName, wonder.UnclaimAvailabilityKnown ? wonder.CanUnclaimNow : (bool?)null,
                        wonder.UnclaimFailureFlags);
                }
            foreach (var row in rows)
            {
                switch (row?.OperationName)
                {
                    case "unclaim_wonder": wonders.Apply(row); break;
                    case "revolution":
                        row.ItemName = view.Meta.RevolutionState ?? string.Empty;
                        row.IsToggledOn = row.ItemName == "InRevolution";
                        break;
                }
            }
        }
    }
}
