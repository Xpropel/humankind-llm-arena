using System;
using HarmonyLib;
using System.Reflection;
using Amplitude;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Interop.AI;
using HumankindArena.Contracts;
using AIEmpire = Amplitude.Mercury.Interop.AI.Entities.MajorEmpire;
using AIReligionSnapshot = Amplitude.Mercury.Interop.AI.ReligionSnapshot;

namespace HumankindLLMBridge
{
    /// <summary>
    /// v0.6.5 (P1-3 / SRC-030/031, DTO-006): religion tenet-tier + religion-scale enrichment.
    ///
    /// Sources are the public AI religion snapshot (<see cref="ReligionSnapshot"/>) which the engine copies verbatim
    /// from the live L1 ReligionManager (ReligionInfo / TenetTierInfo / TenetInfo /
    /// ReligionEmpireInfoPerEmpirePerReligion) in ReligionSnapshot.Synchronize / ProcessReligionLocalInfo:
    ///  - tier thresholds / remaining picks are public static+dynamic game data, identical for
    ///    the four empires (no FoW concern);
    ///  - per-empire follower/influenced-territory aggregates are only read for the VIEWER's own empire index; other
    ///    empires' per-empire rows are never emitted (viewer-safe by construction).
    ///
    /// The failure methods are instance methods on the requesting empire’s department.
    /// </summary>
    internal static class ReligionTenetFacts
    {
        // BeliefManager.InitializeOnLoad uses ReligionManager's BeliefType_Religion reference.
        // This is a public parameter, never a query of a territory or local player's simulation.
        public static int? ReadFirstReligionPopulationThreshold()
        {
            try
            {
                var db = Amplitude.Framework.Databases.GetDatabase<Amplitude.Mercury.Data.Simulation.BeliefTypeDefinition>(false);
                if (db != null && db.TryGetValue(new StaticString("BeliefType_Religion"), out var belief) &&
                    belief is Amplitude.Mercury.Data.Simulation.ReligiousBeliefDefinition rule &&
                    rule.FirstReligionPopulationThreshold >= 0)
                    return rule.FirstReligionPopulationThreshold;
            }
            catch (Exception)
            {
                SocietyRead.Unavailable();
                // A game database reload can leave the rule temporarily unavailable.
            }
            return null;
        }

        private static readonly FieldInfo ReligionManagerField = HarmonyLib.AccessTools.Field(
            HarmonyLib.AccessTools.TypeByName("Amplitude.Mercury.Sandbox.Sandbox"), "ReligionManager");
        private static readonly FieldInfo ExclusivityField = ReligionManagerField?.FieldType.GetField(
            "TenetAreExclusive", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

        internal static bool? ReadTenetExclusivity()
        {
            try
            {
                var current = ReligionManagerField?.GetValue(null);
                return current == null ? null : ExclusivityField?.GetValue(current) as bool?;
            }
            catch (Exception) { SocietyRead.Unavailable(); return null; }
        }

        private static int? NextTier(AIEmpire me, AIReligionSnapshot snapshot)
        {
            if (me == null || me.ReligionIndex < 0) return null;
            int id = me.ReligionIndex;
            var entries = snapshot.ReligionInfo;
            return entries.Data != null && id < Math.Min(entries.Length, entries.Data.Length)
                ? (int?)(entries[id].CurrentTierIndex + 1) : null;
        }

        private static ReligionFailureFlags? ReadFlags(AIEmpire me, int? tenet = null, int? nextTier = null)
        {
            if (me == null || me.EmpireIndex < 0) return null;
            if (tenet.HasValue && !nextTier.HasValue) return null;
            try
            {
                var actor = SandboxAccess.TryGetSimMajorEmpire(me.EmpireIndex);
                if (actor == null) return null;
                var dept = AccessTools.Field(actor.GetType(), "DepartmentOfReligion")?.GetValue(actor);
                if (dept == null || !ReferenceEquals(actor, AccessTools.Field(dept.GetType(), "majorEmpire")?.GetValue(dept)))
                    return null;
                var result = tenet.HasValue
                    ? AccessTools.Method(dept.GetType(), "FillLocalReligionCanChooseNextTenetFailureFlags",
                        new[] { typeof(int), typeof(int) })?.Invoke(dept, new object[] { tenet.Value, nextTier.Value })
                    : AccessTools.Method(dept.GetType(), "FillLocalReligionCanChooseNextTenetTierFailureFlags",
                        Type.EmptyTypes)?.Invoke(dept, null);
                return result as ReligionFailureFlags?;
            }
            catch (Exception) { SocietyRead.Unavailable(); return null; }
        }

        /// <summary>
        /// Fills ReligionCompleteState.TenetTiers from AI.ReligionSnapshot.TenetTierInfo (global tier definitions,
        /// array index == tier index) plus the viewer-relative CanChoose/FailureFlags derivation.
        /// </summary>
        public static void FillTenetTiers(ReligionCompleteState rel, AIEmpire me, AIReligionSnapshot relSnap)
        {
            if (rel == null || relSnap == null) return;
            var tiers = relSnap.TenetTierInfo;
            if (tiers.Data == null || tiers.Length <= 0) return;
            var nextTier = NextTier(me, relSnap);
            var flags = ReadFlags(me);
            rel.NextTierFailureFlags = flags?.ToString();
            int tierCount = Math.Min(tiers.Length, tiers.Data.Length);
            if (tierCount == tiers.Length) rel.MaxTenetTierIndex = tierCount - 1;
            for (int tierIndex = 0; tierIndex < tierCount; tierIndex++)
            {
                var tier = tiers[tierIndex];
                var dto = new TenetTierInfoDto
                {
                    TierIndex = tierIndex,
                    TierDefinitionName = StaticString.IsNullOrEmpty(tier.TenetTierDefinitionName)
                        ? string.Empty
                        : tier.TenetTierDefinitionName.ToString(),
                    FollowersThreshold = SocietyRead.Count(tier.FollowersThreshold),
                    NumberOfTenets = SocietyRead.Count(tier.NumberOfTenets),
                    NumberOfRemainingTenets = SocietyRead.Count(tier.NumberOfRemainingTenets)
                };
                if (tierIndex == nextTier && flags.HasValue)
                {
                    dto.CanChoose = flags.Value == ReligionFailureFlags.None;
                    dto.FailureFlags = flags.Value.ToString();
                }
                rel.TenetTiers.Add(dto);
            }
        }

        /// <summary>
        /// Fills the viewer-empire aggregates of the state religion: followers / influenced territories from
        /// ReligionEmpireInfoPerEmpirePerReligion[viewer][stateReligion] and NumberOfEmpires from
        /// ReligionInfo.NumberOfEmpires. Unobserved measurements remain null.
        /// </summary>
        public static void FillStateReligionAggregates(ReligionCompleteState rel, AIEmpire me, AIReligionSnapshot relSnap)
        {
            if (rel == null || relSnap == null || me == null) return;
            int religionIndex = me.ReligionIndex;
            if (religionIndex < 0) return;

            if (relSnap.ReligionInfo.Data != null && religionIndex < Math.Min(relSnap.ReligionInfo.Length, relSnap.ReligionInfo.Data.Length))
            {
                rel.NumberOfEmpires = SocietyRead.Count(relSnap.ReligionInfo[religionIndex].NumberOfEmpires);
                rel.StateReligionTotalFollowersCount = SocietyRead.Count(relSnap.ReligionInfo[religionIndex].FollowerCount);
            }

            var perEmpire = relSnap.ReligionEmpireInfoPerEmpirePerReligion;
            if (perEmpire == null || me.EmpireIndex < 0 || me.EmpireIndex >= perEmpire.Length) return;
            var perReligion = perEmpire[me.EmpireIndex];
            if (perReligion == null || religionIndex >= perReligion.Length) return;
            var info = perReligion[religionIndex];
            rel.FollowersCount = SocietyRead.Count(info.FollowersCount);
            rel.InfluencedTerritoryCount = SocietyRead.Count(info.InfluencedTerritoriesCount);
        }

        /// <summary>
        /// Read the matching tier thresholds and the viewer's own failure flags.
        /// ChooseFailureFlags from the same tier/tier-state rules the engine's local tenet validation uses.
        /// </summary>
        public static void FillTenetFacts(TenetDto dto, AIEmpire me, AIReligionSnapshot relSnap, int tenetIndex)
        {
            if (dto == null || relSnap == null) return;
            var tenetInfo = relSnap.TenetInfo;
            if (tenetInfo.Data == null || tenetIndex < 0 || tenetIndex >= tenetInfo.Length || tenetIndex >= tenetInfo.Data.Length)
                return;
            var tenet = tenetInfo[tenetIndex];
            // Current choices are in ReligionInfo.ChosenTenetIndexes. The old save
            // field PreviousTenetIndex is not a prerequisite for choosing a tenet.
            var tiers = relSnap.TenetTierInfo;
            int tierIndex = tenet.TierIndex;
            bool hasTier = tiers.Data != null && tierIndex >= 0 && tierIndex < tiers.Length && tierIndex < tiers.Data.Length;
            // Native FillLocalReligionCanChooseNextTenetFailureFlags returns InvalidTier for Tier-0
            // Pantheon tenets even when CanCreateFirstReligion == true; skip it for Tier 0.
            if (tierIndex == 0)
            {
                dto.ChooseFailureFlags = null;
                dto.NextTenetCheckKnown = false;
            }
            else
            {
                dto.ChooseFailureFlags = ReadFlags(me, tenetIndex, NextTier(me, relSnap))?.ToString();
                dto.NextTenetCheckKnown = dto.ChooseFailureFlags!=null;
            }
            NativeDescriptorEffectFormatter.PopulateTenetEffects(dto);
            if (!hasTier) return;
            var tier = tiers[tierIndex];
            dto.FollowersThreshold = SocietyRead.Count(tier.FollowersThreshold);
            dto.RemainingTenets = SocietyRead.Count(tier.NumberOfRemainingTenets);
        }
    }
}
