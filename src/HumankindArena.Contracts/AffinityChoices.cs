using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace HumankindArena.Contracts
{
    // A city, territory or army must be selected before the engine can quote the
    // action. Without a selection some generic tooltips show zero or false.
    public sealed class AffinityChoiceSet
    {
        [NativeSentinel("Native invalid empire index sentinel (-1 = unknown viewer).")]
        public int ViewerEmpireIndex { get; set; }=-1;
        [NativeSentinel("Native invalid turn sentinel (-1 = unknown).")]
        public int Turn { get; set; }=-1;
        [NativeSentinel("Native invalid sandbox frame sentinel (-1 = unknown).")]
        public int SandboxFrame { get; set; }=-1;
        public string Ability { get; set; }
        public List<AffinityChoice> Targets { get; set; }=new List<AffinityChoice>();
    }

    // Individual territory quote, returned only for an available Cultural
    // Blitz target. This is a prediction, never a delta or a cost.
    public sealed class CulturalInfluencePreview
    {
        public string GameId { get; set; }
        public string LoadId { get; set; }
        public int? Viewer { get; set; }
        public int? Turn { get; set; }
        public int? Frame { get; set; }
        public int? Territory { get; set; }
        public ulong Settlement { get; set; }
        public decimal? QuotedMoney { get; set; }
        public int? RawGain { get; set; }
        public int? Scale { get; set; }
        public decimal? InfluenceGain { get; set; }
    }

    public sealed class AffinityChoice
    {
        public ulong TargetId { get; set; }
        public string FailureFlags { get; set; }
        // Selected city only. Validity is independent of whether the cooldown
        // clock has a finite display value. No implicit order is submitted.
        public bool? CityOrderValid { get; set; }
        public int? CooldownTurns { get; set; }
        public int? CooldownDuration { get; set; }
        public int? ActiveDurationMaximum { get; set; }
        public int? ActiveDurationMinimum { get; set; }
        public int? ActiveTurnsRemaining { get; set; }
        public int? MinActiveLockTurns { get; set; }
        public bool? ToggledOn { get; set; }
        public int? TerritoryActionTurns { get; set; }
        public bool? Annexing { get; set; }
        public decimal? InfluenceCost { get; set; }
        public decimal? PopulationCost { get; set; }
        // The selected own city's migration tooltip total. No source-city
        // identities, locations, affected player counts or per-city losses.
        public int? PopulationGain { get; set; }
        public decimal? MoneyCost { get; set; }
        public CulturalInfluencePreview CulturalPreview { get; set; }
    }
}
