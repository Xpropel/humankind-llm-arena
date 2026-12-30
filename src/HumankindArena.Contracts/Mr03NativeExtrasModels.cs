using System.Collections.Generic;

namespace HumankindArena.Contracts
{
    /// <summary>
    /// MR03 DTOs for the 7 safe unconstructed native Request* query types.
    /// Mirrors exact field shapes verified in 01_unconstructed_requests_32.txt and 07_mr03_05_gaps.il.txt.
    /// All nullable scalars remain null when unavailable or withheld by seat/FoW guards.
    /// </summary>
    public sealed class ConstructibleEffectsPreviewDto
    {
        public string DefinitionName { get; set; }
        public ulong? ContextSettlementGuid { get; set; }
        public string FactionDefinitionName { get; set; }
        public List<string> SimpleEffectLines { get; set; } = new List<string>();
        public List<string> EffectLines { get; set; } = new List<string>();
        public List<string> Conditions { get; set; } = new List<string>();
        public List<int> ConditionIndexPerEffect { get; set; } = new List<int>();
        public List<string> BreakdownLines { get; set; } = new List<string>();
        public List<string> CostModifierLines { get; set; } = new List<string>();
    }

    public sealed class StatusInfosEffectsPreviewDto
    {
        public string StatusDefinitionName { get; set; }
        public int StatusDuration { get; set; }
        public bool Found { get; set; }
        public List<string> LocalizedEffects { get; set; } = new List<string>();
        public List<string> CostModifierLines { get; set; } = new List<string>();
    }

    public sealed class UnlockEmpireBonusPreviewDto
    {
        public string DescriptorName { get; set; }
        public List<string> SimpleEffectLines { get; set; } = new List<string>();
        public List<string> EffectLines { get; set; } = new List<string>();
        public List<string> Conditions { get; set; } = new List<string>();
    }

    public sealed class SimulationEventEffectsPreviewDto
    {
        public string SourceKind { get; set; }
        public string SourceKey { get; set; }
        public int? ChoiceIndex { get; set; }
        public List<string> SimpleEffectLines { get; set; } = new List<string>();
        public List<string> EffectLines { get; set; } = new List<string>();
        public List<string> CostModifierLines { get; set; } = new List<string>();
    }

    public sealed class AllTechnologiesSnapshotDto
    {
        public string GameId { get; set; }
        public string LoadId { get; set; }
        public int Turn { get; set; }
        public int EmpireIndex { get; set; }
        public int SandboxFrame { get; set; }
        public List<TechnologyTreeEraDto> Eras { get; set; } = new List<TechnologyTreeEraDto>();
        public List<TechnologyTreeNodeDto> Technologies { get; set; } = new List<TechnologyTreeNodeDto>();
    }

    public sealed class TechnologyTreeEraDto
    {
        public string EraDefinitionName { get; set; }
        public string State { get; set; }
    }

    public sealed class TechnologyTreeNodeDto
    {
        public string DefinitionName { get; set; }
        public string State { get; set; }
        public decimal? ResearchCostExact { get; set; }
        public decimal? ResearchInvestedInPercentExact { get; set; }
        public decimal? ResearchGainInPercentExact { get; set; }
        public int? RemainingTurns { get; set; }
        public int? OtherEmpireContributingFlag { get; set; }
        public bool? HasUnidentifiedContributor { get; set; }
        public List<int> KnownContributorEmpireIndices { get; set; } = new List<int>();
        public int EraIndex { get; set; }
        public int IndexInQueue { get; set; }
        public List<string> PrerequisiteTechnologyNames { get; set; } = new List<string>();
        public List<string> UnlockNames { get; set; } = new List<string>();
    }

    public sealed class DiplomaticAbilityGateDto
    {
        public int AbilityCode { get; set; }
        public string Ability { get; set; }
        public int? WithEmpireIndex { get; set; }
        public ulong? TargetGuid { get; set; }
        public bool HasAbility { get; set; }
    }

    public sealed class NarrativeEventLocalizedParamsDto
    {
        public ulong NarrativeEventGuid { get; set; }
        public List<LocalizedStringParamDto> Parameters { get; set; } = new List<LocalizedStringParamDto>();
    }

    public sealed class LocalizedStringParamDto
    {
        public string StringValue { get; set; }
        public float FloatValue { get; set; }
        public int OptionalTags { get; set; }
        public string Prefix { get; set; }
        public string Suffix { get; set; }
    }
}
