namespace HumankindArena.Contracts
{
    /// <summary>
    /// v0.6.5 (P1-3 / SRC-030): one religion tenet tier attached to
    /// <see cref="ReligionCompleteState.TenetTiers"/> (engine <c>AI.ReligionSnapshot.TenetTierInfo</c> /
    /// <c>Interop.TenetTierInfo</c>). Answers "which tier is choosable, how many followers are needed,
    /// how many tenets are still pickable" - the human religion screen shows the same thresholds.
    /// Public/static data, symmetric for the four empires.
    /// Fail-closed: -1 / empty / null = unknown.
    /// </summary>
    public sealed class TenetTierInfoDto
    {
        /// <summary>Engine <c>TierIndex</c> (resolved from the tier array position when the engine omits it); -1 = unknown.</summary>
        [NativeSentinel("Native invalid religion tenet tier index sentinel (-1 = unknown).")]
        public int TierIndex { get; set; } = -1;

        /// <summary>Engine <c>TenetTierDefinitionName</c>; empty = unknown.</summary>
        public string TierDefinitionName { get; set; } = string.Empty;

        /// <summary>Engine <c>FollowersThreshold</c> required to unlock this tier. Missing data stays null.</summary>
        public int? FollowersThreshold { get; set; }

        /// <summary>Engine <c>NumberOfTenets</c> the tier offers. Missing data stays null.</summary>
        public int? NumberOfTenets { get; set; }

        /// <summary>Engine <c>NumberOfRemainingTenets</c> still choosable in this tier. Missing data stays null.</summary>
        public int? NumberOfRemainingTenets { get; set; }

        /// <summary>True only when the tier is unlocked and at least one tenet can still be chosen.</summary>
        public bool? CanChoose { get; set; }

        /// <summary>Machine-readable reason why choosing is blocked (e.g. NotEnoughFollowers | TierFull); None = success, null = unknown or not the next tier.</summary>
        public string FailureFlags { get; set; }
    }
}
