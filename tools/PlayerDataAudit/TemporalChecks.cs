using System.Text.Json;

// Local archive inspection. Keys never leave the process. Match rows by a stable
// identifier under their own parent. Ignore ambiguous duplicates and missing turns.
sealed class TemporalChecks
{
    private sealed record Frame(int Turn, Dictionary<(FieldTrace Field, string Key), string?> Values);
    private readonly Dictionary<(string Game, string Load, int Empire), Frame> history = new();
    private Frame? previous;
    private Frame current = null!;

    public void Begin(JsonElement meta)
    {
        var seat = (meta.GetProperty("GameId").GetString() ?? "",
            meta.TryGetProperty("LoadId", out var load) ? load.GetString() ?? "" : "",
            meta.GetProperty("EmpireIndex").GetInt32());
        if (seat.Item1.Length == 0 || seat.Item3 < 0) throw new InvalidDataException("Missing seat identity");
        // Captures from different loads cannot support an adjacent-turn comparison.
        // Drop completed groups so a library of independent late saves uses one group's memory.
        if (history.Count>0 && history.Keys.Any(item=>item.Game!=seat.Item1 || item.Load!=seat.Item2))
            history.Clear();
        int turn = meta.GetProperty("Turn").GetInt32();
        previous = history.TryGetValue(seat, out var last) && last.Turn + 1 == turn ? last : null;
        history[seat] = current = new(turn, new());
    }

    public static string? ItemKey(string? parent, FieldTrace trace, JsonElement row)
    {
        if (parent == null || row.ValueKind != JsonValueKind.Object) return null;
        string? type = trace.Child?.Split('.').Last();
        // Grievance slots can be reused. Never compare two complaints by index alone,
        // and do not guess a creation turn when inspecting an older archive.
        if (type is "GrievanceOpportunityDto" or "GrievanceDto")
        {
            bool offer = type == "GrievanceOpportunityDto";
            var fields = offer ? new[] { "GrievanceIndex", "GrievanceType", "TurnObserved", "Action" }
                               : new[] { "Index", "GrievanceType", "TurnCreated", "AggrievedEmpireIndex", "OffenderEmpireIndex" };
            var parts = new List<string>();
            foreach (var name in fields)
            {
                if (!row.TryGetProperty(name, out var item)) return null;
                if (name is "GrievanceType" or "Action")
                {
                    if (item.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(item.GetString())) return null;
                }
                else if (item.ValueKind != JsonValueKind.Number || !item.TryGetUInt64(out _)) return null;
                parts.Add(item.GetRawText());
            }
            return parent + "/" + trace.Name + ":[" + string.Join(",", parts) + "]";
        }
        string? id = type switch
        {
            "SettlementCompleteState" => "SettlementGuid",
            "EarnedEraStarTierDto" => "Level",
            "LeverageActionDto" => "Name",
            "DiplomaticActionOptionDto" => "Action",
            "TerritoryBeliefDto" => "TerritoryIndex",
            "IdeologicalAxisDto" => "AxisName",
            "ReligionSummaryDto" => "ReligionIndex",
            "TenetTierInfoDto" => "TierIndex",
            "HexTileCompleteState" or "ResourceDepositDto" => "TileIndex",
            "BattleReinforcementDto" => "ArmyGuid",
            "NationalProjectDto" => "Guid",
            "EmpireWideConstructionDto" => "DefinitionName",
            "NarrativeEventDto" => "EventGuid",
            "NarrativeChoiceDto" => "ChoiceIndex",
            "ArmyCompleteState" => "ArmyGuid",
            "SquadronCompleteState" => "SquadronGuid",
            "BattleReportUnitDto" => "BattleUnitGuid",
            "BattleExternalSupportDto" => "EntityGuid",
            "VisibleFortification" => "TileIndex",
            "UnitCompleteState" => "UnitGuid",
            "DistrictCompleteState" => "DistrictGuid",
            "TerritoryCompleteState" or "BuyTerritoryOptionDto" or "AttachableTerritoryDto" => "TerritoryIndex",
            "FameStandingDto" => "EmpireIndex",
            "MajorDiplomaticRelationDto" => "OtherEmpireIndex",
            "EmpireResourceStateDto" => "Name",
            "SettlementActionSummaryDto" => "OperationName",
            "CivicChoiceDto" => "ChoiceIndex",
            "WorkplaceSlotDto" => "WorkplaceType",
            "DistrictPlacementOptionDto" => "TileIndex",
            "TradedResourceOfferDto" => "ResourceName",
            "NextCultureOptionDto" => "FactionName",
            "BattleCompleteState" => "BattleGuid",
            "SiegeSummaryDto" => "SiegeGuid",
            "QueuedConstructionDto" => "ConstructionId",
            "TechnologyNodeDto" or "EraStarDto" or "CivicStateDto" or "TenetDto" or
            "ArtificialWonderDto" or "AvailableConstructionDto" or "QueuedTechnologyDto" => "DefinitionName",
            _ => null
        };
        if (id == null || !row.TryGetProperty(id, out var value)) return null;
        if (value.ValueKind == JsonValueKind.Number && (!value.TryGetUInt64(out var n) || n == 0 && id.EndsWith("Guid"))) return null;
        if (value.ValueKind is not (JsonValueKind.Number or JsonValueKind.String) ||
            value.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(value.GetString())) return null;
        return parent + "/" + trace.Name + ":" + value.GetRawText();
    }

    public void Observe(FieldTrace trace, string key, JsonElement value)
    {
        var id = (trace, key);
        if (!current.Values.TryAdd(id, value.GetRawText())) current.Values[id] = null;
    }

    public void Complete()
    {
        if (previous == null) return;
        foreach (var (id, value) in current.Values)
            if (value != null && previous.Values.TryGetValue(id, out var old) && old != null)
            {
                id.Field.Pairs++;
                if (old != value) id.Field.Changes++;
            }
    }
}
