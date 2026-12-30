using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using Amplitude;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using HarmonyLib;
using HumankindArena.Contracts;
using AIEmpire = Amplitude.Mercury.Interop.AI.Entities.MajorEmpire;
using AIMinorEmpire = Amplitude.Mercury.Interop.AI.Entities.MinorEmpire;
using AIEmbassy = Amplitude.Mercury.Interop.AI.Data.DiplomaticEmbassy;

namespace HumankindLLMBridge
{
    internal static partial class CompleteHumanStateExtractor
    {
        private static class MinorL1Fields
        {
            private static readonly Type MinorType = DiplomacyL1Access.SimMinorEmpireType;
            private static readonly Type RelType = DiplomacyL1Access.SimMinorRelationType;
            private static readonly Type ManagerType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.MinorFactionManager");

            internal static readonly FieldInfo RankedMajorEmpireIndexes = MinorType == null ? null
                : AccessTools.Field(MinorType, "RankedMajorEmpireIndexes");
            internal static readonly FieldInfo MinorEmpireHomeStatus = MinorType == null ? null
                : AccessTools.Field(MinorType, "MinorEmpireHomeStatus");

            internal static readonly FieldInfo MoneyGainForMajor = RelType == null ? null
                : AccessTools.Field(RelType, "MoneyGainForMajor");
            internal static readonly FieldInfo ResearchGainForMajor = RelType == null ? null
                : AccessTools.Field(RelType, "ResearchGainForMajor");
            internal static readonly FieldInfo InfluenceGainForMajor = RelType == null ? null
                : AccessTools.Field(RelType, "InfluenceGainForMajor");
            internal static readonly FieldInfo TradeCostMultiplier = RelType == null ? null
                : AccessTools.Field(RelType, "TradeCostMultiplier");
            internal static readonly FieldInfo RentCostMultiplier = RelType == null ? null
                : AccessTools.Field(RelType, "RentCostMultiplier");
            internal static readonly FieldInfo IdeologicalAxisModifierNet = RelType == null ? null
                : AccessTools.Field(RelType, "IdeologicalAxisModifierNet");
            internal static readonly FieldInfo AgentPatronageBonus = RelType == null ? null
                : AccessTools.Field(RelType, "AgentPatronageBonus");

            internal static readonly MethodInfo GetPatronageBonusForTrading =
                ManagerType == null || MinorType == null || RelType == null ? null
                : AccessTools.Method(ManagerType, "GetPatronageBonusForTrading", new[] { MinorType, RelType });
            internal static readonly MethodInfo GetPatronageBonusForRentArmy =
                ManagerType == null || MinorType == null || RelType == null ? null
                : AccessTools.Method(ManagerType, "GetPatronageBonusForRentArmy", new[] { MinorType, RelType });
        }

        private static decimal? FloatReadingToExact(float raw)
        {
            float? reading = NativeValue.Reading(raw);
            if (!reading.HasValue) return null;
            if (decimal.TryParse(reading.Value.ToString("R", CultureInfo.InvariantCulture),
                NumberStyles.Float, CultureInfo.InvariantCulture, out decimal parsed) &&
                (parsed != 0m || reading.Value == 0f))
                return parsed;
            return null;
        }

        internal static void PopulateOpponentWarSupportParity(
            TurnMetaAndVictoryState meta,
            MajorDiplomaticRelationDto relDto,
            AIEmbassy otherEmb,
            object simRelation,
            object simAmbassy,
            bool hasOwnWarInfo)
        {
            if (meta == null || relDto == null) return;
            DiplomacyL1Access.ReadViewerMoraleParity(simRelation, simAmbassy, relDto);

            // Mirror human DiplomaticRelationDetailInfo.OtherEmpireMoral strictly on full mutual contact.
            if (relDto.IsFullyKnown != true || relDto.OtherIsAlive != true ||
                !DiplomaticViewerRules.KnowsMajor(meta, relDto.OtherEmpireIndex) ||
                otherEmb == null ||
                otherEmb.OwnerEmpireIndex != relDto.OtherEmpireIndex ||
                otherEmb.OtherEmpireIndex != meta.EmpireIndex)
                return;

            relDto.TheirBaseWarSupportExact = otherEmb.BaseMorale;
            if (otherEmb.MaximumMorale > 0)
                relDto.TheirWarSupportMaximumExact = otherEmb.MaximumMorale;
            relDto.TheirWarSupportDeltaOverTimeExact = FloatReadingToExact(otherEmb.MoraleDeltaOverTime);
            relDto.TheirWarSupportDeltaInstantExact = FloatReadingToExact(otherEmb.MoraleDeltaInstant);
            if (hasOwnWarInfo)
                relDto.TheirTurnsBeforeOutOfWarSupport = NativeValue.Reading(otherEmb.TurnsBeforeOutOfMorale);
        }

        internal static void PopulateMinorExtendedFacts(
            EmpireCompleteHumanView view,
            AIEmpire me,
            AIMinorEmpire minor,
            MinorFactionRelationDto mDto,
            Amplitude.Mercury.Interop.AI.GameSnapshot gameSnap)
        {
            if (view?.Meta == null || me == null || minor == null || mDto == null || !minor.IsAlive)
                return;
            if ((minor.MajorEmpireMet & me.EmpireBits) == 0)
                return;

            if (!string.IsNullOrEmpty(mDto.Name))
                mDto.Name = mDto.Name.Trim();

            if (me.EmpireIndex >= 0 && me.EmpireIndex < 32)
            {
                mDto.CanAttackViewer = (minor.AttackMajorEmpireAuthorizationBits & (1u << me.EmpireIndex)) != 0u;
                mDto.HasActiveViewerPatronage = (minor.ActivePatronageEmpireBits & (1 << me.EmpireIndex)) != 0;
            }

            if (minor.IdeologicalAxisInfo != null)
            {
                mDto.IdeologicalAxes = new List<IdeologicalAxisDto>(minor.IdeologicalAxisInfo.Length);
                for (int k = 0; k < minor.IdeologicalAxisInfo.Length; k++)
                {
                    var ax = minor.IdeologicalAxisInfo[k];
                    string axisName = StaticString.IsNullOrEmpty(ax.AxisName) ? string.Empty : ax.AxisName.ToString();
                    if (string.IsNullOrEmpty(axisName)) continue;
                    string orientName = StaticString.IsNullOrEmpty(ax.OrientationName) ? string.Empty : ax.OrientationName.ToString();
                    mDto.IdeologicalAxes.Add(new IdeologicalAxisDto
                    {
                        AxisName = axisName,
                        LocalizedAxisName = LocalizationResolver.LocalizeKey(axisName, axisName),
                        OrientationName = orientName,
                        SectionIndex = ax.SectionIndex,
                        IsActive = ax.IsActive,
                        Value = ax.Value
                    });
                }
            }

            if (minor.RelationPerMajorEmpire != null)
            {
                mDto.KnownCompetitorTreaties = new List<MinorCompetitorTreatyDto>();
                // Native IL (Pin_PustulePuppetItem) only exposes the Puppet overlord publicly;
                // non-Puppet competitor treaties are private and must never be emitted.
                List<int> knownPuppetHolders = null;
                for (int e = 0; e < minor.RelationPerMajorEmpire.Length; e++)
                {
                    if (e == me.EmpireIndex || !DiplomaticViewerRules.KnowsMajor(view.Meta, e)) continue;
                    var otherMajor = FindMajorEmpire(gameSnap, e);
                    if (otherMajor == null || !otherMajor.IsAlive) continue;
                    if (!minor.RelationPerMajorEmpire[e].IsEnacted(MinorTreaty.Puppet)) continue;
                    if (knownPuppetHolders == null) knownPuppetHolders = new List<int>();
                    knownPuppetHolders.Add(e);
                }
                if (knownPuppetHolders != null && knownPuppetHolders.Count > 0)
                {
                    mDto.KnownCompetitorTreaties.Add(new MinorCompetitorTreatyDto
                    {
                        Treaty = MinorTreaty.Puppet.ToString(),
                        KnownMajorEmpireIndices = knownPuppetHolders
                    });
                }
            }

            if (!DiplomacyL1Access.TryGetSimMinorAndViewerRelation(minor.EmpireIndex, me.EmpireIndex, out var simMinor, out var simRel) ||
                simMinor == null)
                return;

            try
            {
                if (MinorL1Fields.MinorEmpireHomeStatus != null)
                {
                    object homeRaw = MinorL1Fields.MinorEmpireHomeStatus.GetValue(simMinor);
                    if (homeRaw != null)
                        mDto.HomeStatus = NativeFlags.Describe(homeRaw);
                }

                if (MinorL1Fields.RankedMajorEmpireIndexes != null && minor.RelationPerMajorEmpire != null &&
                    MinorL1Fields.RankedMajorEmpireIndexes.GetValue(simMinor) is int[] ranked)
                {
                    bool noCity = !string.IsNullOrWhiteSpace(mDto.PatronizeFailures) &&
                        mDto.PatronizeFailures.IndexOf("NoCity", StringComparison.OrdinalIgnoreCase) >= 0;
                    var entries = new List<MinorPatronRankDto>(ranked.Length);
                    var seen = new HashSet<int>();
                    for (int idx = 0; idx < ranked.Length; idx++)
                    {
                        int empIdx = ranked[idx];
                        if (empIdx < 0 || empIdx >= minor.RelationPerMajorEmpire.Length || !seen.Add(empIdx)) continue;
                        bool isViewer = empIdx == me.EmpireIndex;
                        if (!isViewer && !DiplomaticViewerRules.KnowsMajor(view.Meta, empIdx)) continue;
                        if (!isViewer)
                        {
                            var otherMajor = FindMajorEmpire(gameSnap, empIdx);
                            if (otherMajor == null || !otherMajor.IsAlive) continue;
                        }
                        var relRow = minor.RelationPerMajorEmpire[empIdx];
                        decimal? stock = NativeValue.Exact(relRow.PatronageStock);
                        decimal? share = NativeValue.Exact(relRow.PatronageShare);
                        if (isViewer)
                        {
                            decimal? viewerNet = NativeValue.Exact(relRow.PatronageNet);
                            bool viewerHasActive = empIdx < 32 && (minor.ActivePatronageEmpireBits & (1 << empIdx)) != 0;
                            decimal? viewerTotalPool = mDto.TotalPatronageExact ?? NativeValue.Exact(relRow.PatronageTotal);
                            bool zeroPool = viewerTotalPool.HasValue && viewerTotalPool.Value <= 0m;
                            bool activeInvest = viewerHasActive ||
                                (mDto.MoneyInvestmentLevel.HasValue && mDto.MoneyInvestmentLevel.Value > 0) ||
                                (mDto.InfluenceInvestmentLevel.HasValue && mDto.InfluenceInvestmentLevel.Value > 0);
                            bool viewerInactiveZero = (!stock.HasValue || stock.Value <= 0m) &&
                                (!viewerNet.HasValue || viewerNet.Value <= 0m) && !activeInvest;
                            if (viewerInactiveZero && (noCity || zeroPool))
                                continue;
                        }
                        else if (!stock.HasValue || stock.Value <= 0m)
                        {
                            continue;
                        }
                        // Native MinorPatronageTooltipBrick only displays Stock and Share on the leaderboard;
                        // active patronage flag, per-turn net rate and applied level belong solely to viewer fields on MinorFactionRelationDto.
                        entries.Add(new MinorPatronRankDto
                        {
                            Rank = 0,
                            EmpireIndex = empIdx,
                            IsViewer = isViewer,
                            HasActivePatronage = null,
                            PatronageStockExact = stock,
                            PatronageShareExact = share,
                            PatronageNetExact = null,
                            PatronageLevelApplied = null
                        });
                    }
                    // MinorFactionManager.ComputePatronRanking sorts RankedMajorEmpireIndexes ascending (lowest stock at 0).
                    // Present highest PatronageStock as #1 (tie-break by EmpireIndex asc) with contiguous 1..N ranks.
                    entries.Sort((a, b) =>
                    {
                        int stockHas = (b.PatronageStockExact.HasValue ? 1 : 0).CompareTo(a.PatronageStockExact.HasValue ? 1 : 0);
                        if (stockHas != 0) return stockHas;
                        if (a.PatronageStockExact.HasValue && b.PatronageStockExact.HasValue)
                        {
                            int stockCmp = b.PatronageStockExact.Value.CompareTo(a.PatronageStockExact.Value);
                            if (stockCmp != 0) return stockCmp;
                        }
                        return a.EmpireIndex.CompareTo(b.EmpireIndex);
                    });
                    for (int i = 0; i < entries.Count; i++)
                        entries[i].Rank = i + 1;
                    mDto.KnownPatronLeaderboard = entries;
                }

                bool hasViewerRel = minor.RelationPerMajorEmpire != null &&
                    me.EmpireIndex >= 0 && me.EmpireIndex < minor.RelationPerMajorEmpire.Length;
                var viewerPerm = hasViewerRel ? minor.RelationPerMajorEmpire[me.EmpireIndex].CurrentPermission : MinorPermission.None;
                bool hasEnactedTreaties =
                    (mDto.EnactedTreatiesCount.HasValue && mDto.EnactedTreatiesCount.Value > 0) ||
                    (mDto.EnactedTreaties != null && mDto.EnactedTreaties.Count > 0) ||
                    (hasViewerRel && minor.RelationPerMajorEmpire[me.EmpireIndex].TreatyEnacted != 0);

                if (simRel != null && hasEnactedTreaties)
                {
                    // IL-verified (SR03:3130-3135, 3204-3209 & SR07:7424-7493, 7729-7741):
                    // AddPatronageEffectForTrading / AddPatronageBonusForRentArmy check only AllowInvestment (bit 32),
                    // while executing trade or renting an army requires TradeResources (bit 1) / RentArmy (bit 2).
                    // Gate each bonus on the combined condition under which that action is permitted and grants patronage.
                    bool allowInvest = (viewerPerm & MinorPermission.AllowInvestment) != 0;
                    bool canTrade = allowInvest && (viewerPerm & MinorPermission.TradeResources) != 0;
                    bool canRent = allowInvest && (viewerPerm & MinorPermission.RentArmy) != 0;
                    var yields = new MinorActiveTreatyYieldsDto
                    {
                        MoneyGainForMajorExact = DiplomacyL1Access.ReadFixedPointField(simRel, MinorL1Fields.MoneyGainForMajor),
                        ResearchGainForMajorExact = DiplomacyL1Access.ReadFixedPointField(simRel, MinorL1Fields.ResearchGainForMajor),
                        InfluenceGainForMajorExact = DiplomacyL1Access.ReadFixedPointField(simRel, MinorL1Fields.InfluenceGainForMajor),
                        TradeCostMultiplierExact = DiplomacyL1Access.ReadFixedPointField(simRel, MinorL1Fields.TradeCostMultiplier),
                        RentCostMultiplierExact = DiplomacyL1Access.ReadFixedPointField(simRel, MinorL1Fields.RentCostMultiplier),
                        IdeologicalAxisModifierNetExact = DiplomacyL1Access.ReadFixedPointField(simRel, MinorL1Fields.IdeologicalAxisModifierNet),
                        AgentPatronageBonusExact = DiplomacyL1Access.ReadFixedPointField(simRel, MinorL1Fields.AgentPatronageBonus),
                        TradingPatronageBonusExact = canTrade ? ReadMinorBonus(MinorL1Fields.GetPatronageBonusForTrading, minor.EmpireIndex, me.EmpireIndex, simMinor, simRel) : null,
                        RentArmyPatronageBonusExact = canRent ? ReadMinorBonus(MinorL1Fields.GetPatronageBonusForRentArmy, minor.EmpireIndex, me.EmpireIndex, simMinor, simRel) : null
                    };
                    mDto.ActiveTreatyYields = yields;
                }
            }
            catch { SocietyRead.Unavailable(); }
        }

        private static bool TryFillRentArmyFailuresSafe(
            int viewerEmpireIndex,
            ulong minorArmyGuid,
            out ArmyActionFailureFlags freshFlags,
            out decimal? freshCost)
        {
            freshFlags = ArmyActionFailureFlags.None;
            freshCost = null;
            if (viewerEmpireIndex < 0 || minorArmyGuid == 0UL) return false;
            if (SnapshotSyncHook.IsOnSandboxSyncThread || MetaEraL1Facts.IsOnSandboxSyncThreadSafe())
                return DiplomacyL1Access.TryFillRentArmyFailures(viewerEmpireIndex, minorArmyGuid, out freshFlags, out freshCost);
            try
            {
                if (SnapshotSyncHook.TryExecuteOnSandboxSyncThread(() =>
                {
                    ArmyActionFailureFlags ff;
                    decimal? fc;
                    bool ok = DiplomacyL1Access.TryFillRentArmyFailures(viewerEmpireIndex, minorArmyGuid, out ff, out fc);
                    return (ok, ff, fc);
                }, out var res) && res.ok)
                {
                    freshFlags = res.ff;
                    freshCost = res.fc;
                    return true;
                }
            }
            catch { SocietyRead.Unavailable(); }
            return false;
        }

        private static decimal? ReadMinorBonus(MethodInfo method, int minorEmpireIndex, int viewerEmpireIndex, object simMinor, object simRel)
        {
            if (method == null) return null;
            if (SnapshotSyncHook.IsOnSandboxSyncThread || MetaEraL1Facts.IsOnSandboxSyncThreadSafe())
            {
                if (simMinor == null || simRel == null) return null;
                try
                {
                    return method.Invoke(null, new[] { simMinor, simRel }) is FixedPoint fp
                        ? NativeValue.Exact(fp) : null;
                }
                catch { SocietyRead.Unavailable(); return null; }
            }
            if (minorEmpireIndex < 0 || viewerEmpireIndex < 0) return null;
            try
            {
                decimal? result;
                if (SnapshotSyncHook.TryExecuteOnSandboxSyncThread(() =>
                {
                    object sm;
                    object sr;
                    if (!DiplomacyL1Access.TryGetSimMinorAndViewerRelation(minorEmpireIndex, viewerEmpireIndex, out sm, out sr) ||
                        sm == null || sr == null)
                        return (decimal?)null;
                    return method.Invoke(null, new[] { sm, sr }) is FixedPoint fp
                        ? NativeValue.Exact(fp) : null;
                }, out result))
                    return result;
            }
            catch { SocietyRead.Unavailable(); }
            return null;
        }

        internal static void PopulateRentableMercenaryDetails(
            AIMinorEmpire minor,
            ArmyCompleteState visibleArmy,
            RentableMercenaryArmyDto mercDto)
        {
            if (visibleArmy == null || mercDto == null) return;
            if (visibleArmy.Units != null)
            {
                mercDto.Units = new List<MercenaryUnitSummaryDto>(visibleArmy.Units.Count);
                for (int i = 0; i < visibleArmy.Units.Count; i++)
                {
                    var u = visibleArmy.Units[i];
                    if (u == null) continue;
                    float? hpPct = u.HealthRatio.HasValue && u.HealthRatio.Value >= 0f &&
                        !float.IsNaN(u.HealthRatio.Value) && !float.IsInfinity(u.HealthRatio.Value)
                        ? (float?)(u.HealthRatio.Value * 100f) : null;
                    mercDto.Units.Add(new MercenaryUnitSummaryDto
                    {
                        DefinitionName = u.DefinitionName ?? string.Empty,
                        LocalizedName = u.LocalizedName ?? string.Empty,
                        HealthPercent = hpPct,
                        CombatStrengthExact = u.CombatStrengthExact
                    });
                }
            }
            if (minor?.DefenderArmyGuids != null)
            {
                bool isDefender = false;
                for (int d = 0; d < minor.DefenderArmyGuids.Length; d++)
                {
                    if (minor.DefenderArmyGuids[d] == mercDto.ArmyGuid)
                    { isDefender = true; break; }
                }
                mercDto.IsDefenderArmy = isDefender;
            }
            mercDto.RentDurationTurns = DiplomacyL1Access.TryGetArmyMercenaryDurationInTurns(mercDto.ArmyGuid);
        }
    }
}
