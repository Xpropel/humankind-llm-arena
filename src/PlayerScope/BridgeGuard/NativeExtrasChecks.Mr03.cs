#nullable disable
using System;
using System.Collections.Generic;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    public static partial class NativeExtrasChecks
    {
        public const string ConstructibleEffectsKind = "constructible_effects";
        public const string StatusPreviewKind = "status_preview";
        public const string UnlockEmpireBonusKind = "unlock_empire_bonus";
        public const string SimEventEffectsKind = "sim_event_effects";
        public const string AllTechnologiesKind = "all_technologies";
        public const string DiplomaticAbilityGateKind = "diplomatic_ability_gate";
        public const string NarrativeEventParamsKind = "narrative_event_params";

        public const int DiplomaticAbilityUnset = 0;
        public const int DiplomaticAbilityAttack = 1;
        public const int DiplomaticAbilityDamage = 2;
        public const int DiplomaticAbilityDestroyTrade = 3;
        public const int DiplomaticAbilityRansack = 4;
        public const int DiplomaticAbilitySiege = 5;
        public const int DiplomaticAbilityTrade = 6;

        public const int MaxStatusPreviewDuration = 1000;

        public static readonly string[] AllowedSimEventSourceKinds =
        {
            "narrative_event",
            "civic",
            "technology",
            "faction_trait",
            "era",
            "wonder_overall",
            "wonder_owner",
            "wonder_first_owner"
        };

        public static bool IsMr03Kind(string kind) =>
            kind == ConstructibleEffectsKind ||
            kind == StatusPreviewKind ||
            kind == UnlockEmpireBonusKind ||
            kind == SimEventEffectsKind ||
            kind == AllTechnologiesKind ||
            kind == DiplomaticAbilityGateKind ||
            kind == NarrativeEventParamsKind;

        public static bool IsAllowedSimEventSourceKind(string sourceKind)
        {
            if (string.IsNullOrWhiteSpace(sourceKind)) return false;
            for (int i = 0; i < AllowedSimEventSourceKinds.Length; i++)
                if (string.Equals(AllowedSimEventSourceKinds[i], sourceKind, StringComparison.Ordinal))
                    return true;
            return false;
        }

        public static string DiplomaticAbilityName(int abilityCode)
        {
            switch (abilityCode)
            {
                case DiplomaticAbilityAttack: return "Attack";
                case DiplomaticAbilityDamage: return "Damage";
                case DiplomaticAbilityDestroyTrade: return "DestroyTrade";
                case DiplomaticAbilityRansack: return "Ransack";
                case DiplomaticAbilitySiege: return "Siege";
                case DiplomaticAbilityTrade: return "Trade";
                default: return null;
            }
        }

        public static bool RequiresWithEmpire(int abilityCode) =>
            abilityCode == DiplomaticAbilityDestroyTrade ||
            abilityCode == DiplomaticAbilitySiege ||
            abilityCode == DiplomaticAbilityTrade;

        public static bool RequiresTargetGuid(int abilityCode) =>
            abilityCode == DiplomaticAbilityAttack ||
            abilityCode == DiplomaticAbilityDamage ||
            abilityCode == DiplomaticAbilityRansack;

        private static bool HasMr03Fields(NativeExtraQueryRequest q) =>
            q.FactionDefinitionName != null ||
            q.StatusDefinitionName != null ||
            q.StatusDuration.HasValue ||
            q.DescriptorName != null ||
            q.SourceKind != null ||
            q.SourceKey != null ||
            q.ChoiceIndex.HasValue ||
            q.AbilityType.HasValue ||
            q.WithEmpireIndex.HasValue ||
            q.TargetGuid.HasValue ||
            q.NarrativeEventGuid.HasValue;

        private static bool HasLegacyFields(NativeExtraQueryRequest q) =>
            q.AgreementCategory != null ||
            q.AgreementLevel.HasValue ||
            q.DiplomaticAbilityName != null ||
            q.TileIndex.HasValue ||
            q.BattleGuid.HasValue;

        private static bool SameMr03Request(NativeExtraQueryRequest a, NativeExtraQueryRequest b) =>
            a.FactionDefinitionName == b.FactionDefinitionName &&
            a.StatusDefinitionName == b.StatusDefinitionName &&
            a.StatusDuration == b.StatusDuration &&
            a.DescriptorName == b.DescriptorName &&
            a.SourceKind == b.SourceKind &&
            a.SourceKey == b.SourceKey &&
            a.ChoiceIndex == b.ChoiceIndex &&
            a.AbilityType == b.AbilityType &&
            a.WithEmpireIndex == b.WithEmpireIndex &&
            a.TargetGuid == b.TargetGuid &&
            a.NarrativeEventGuid == b.NarrativeEventGuid;

        private static bool OnlyMr03PayloadForKind(NativeExtraQueryResponse resp, string kind) =>
            (resp.ConstructibleEffects != null) == (kind == ConstructibleEffectsKind) &&
            (resp.StatusPreview != null) == (kind == StatusPreviewKind) &&
            (resp.UnlockEmpireBonus != null) == (kind == UnlockEmpireBonusKind) &&
            (resp.SimEventEffects != null) == (kind == SimEventEffectsKind) &&
            (resp.AllTechnologies != null) == (kind == AllTechnologiesKind) &&
            (resp.DiplomaticAbilityGate != null) == (kind == DiplomaticAbilityGateKind) &&
            (resp.NarrativeEventParams != null) == (kind == NarrativeEventParamsKind);

        private static bool ValidMajorSeat(EmpireCompleteHumanView view) =>
            view?.Meta != null &&
            view.Meta.NumberOfMajorEmpires > 0 &&
            view.Meta.EmpireIndex >= 0 &&
            view.Meta.EmpireIndex < view.Meta.NumberOfMajorEmpires;

        private static bool ValidKnownMajorPeer(EmpireCompleteHumanView view, int otherIndex) =>
            ValidMajorSeat(view) &&
            otherIndex >= 0 &&
            otherIndex < view.Meta.NumberOfMajorEmpires &&
            otherIndex != view.Meta.EmpireIndex &&
            DiplomaticViewerRules.KnowsMajor(view.Meta, otherIndex);

        // Checks whether targetGuid is an own entity or a live-visible foreign entity
        // whose major owner (if any) is diplomatically known to the viewer. Never permits
        // probing fogged or unmet major empires' armies or settlements.
        public static bool IsVisibleDiplomaticAbilityTarget(EmpireCompleteHumanView view, ulong targetGuid)
        {
            if (view?.Meta == null || targetGuid == 0UL || !ValidMajorSeat(view))
                return false;
            int seat = view.Meta.EmpireIndex;
            int majorCount = view.Meta.NumberOfMajorEmpires;

            if (view.Settlements != null)
            {
                for (int i = 0; i < view.Settlements.Count; i++)
                {
                    var s = view.Settlements[i];
                    if (s == null) continue;
                    if (s.SettlementGuid == targetGuid) return true;
                    if (s.Districts != null)
                    {
                        for (int d = 0; d < s.Districts.Count; d++)
                        {
                            if (s.Districts[d] != null && s.Districts[d].DistrictGuid == targetGuid)
                                return true;
                        }
                    }
                }
            }

            if (view.Military?.OwnArmies != null)
            {
                for (int i = 0; i < view.Military.OwnArmies.Count; i++)
                {
                    var a = view.Military.OwnArmies[i];
                    if (a != null && a.OwnerEmpireIndex == seat && a.ArmyGuid == targetGuid)
                        return true;
                }
            }

            if (view.Military?.OwnSquadrons != null)
            {
                for (int i = 0; i < view.Military.OwnSquadrons.Count; i++)
                {
                    var sq = view.Military.OwnSquadrons[i];
                    if (sq != null && sq.OwnerEmpireIndex == seat && sq.SquadronGuid == targetGuid)
                        return true;
                }
            }

            if (view.Military?.VisibleForeignArmies != null)
            {
                for (int i = 0; i < view.Military.VisibleForeignArmies.Count; i++)
                {
                    var a = view.Military.VisibleForeignArmies[i];
                    if (a == null || a.ArmyGuid != targetGuid) continue;
                    int owner = a.OwnerEmpireIndex;
                    if (owner < 0 || owner == seat) continue;
                    if (owner < majorCount && !DiplomaticViewerRules.KnowsMajor(view.Meta, owner))
                        return false;
                    return true;
                }
            }

            if (view.Map?.ExploredTerritories != null)
            {
                for (int i = 0; i < view.Map.ExploredTerritories.Count; i++)
                {
                    var t = view.Map.ExploredTerritories[i];
                    if (t == null || t.SettlementGuid != targetGuid) continue;
                    if (!t.OwnerEmpireIndex.HasValue || t.OwnerEmpireIndex.Value < 0)
                        return false;
                    int owner = t.OwnerEmpireIndex.Value;
                    if (owner != seat && owner < majorCount && !DiplomaticViewerRules.KnowsMajor(view.Meta, owner))
                        return false;
                    return true;
                }
            }

            return false;
        }

        private static bool CanQueryMr03(EmpireCompleteHumanView view, NativeExtraQueryRequest q)
        {
            if (HasLegacyFields(q))
                return false;

            switch (q.Kind)
            {
                case ConstructibleEffectsKind:
                    if (q.StatusDefinitionName != null || q.StatusDuration.HasValue || q.DescriptorName != null ||
                        q.SourceKind != null || q.SourceKey != null || q.ChoiceIndex.HasValue ||
                        q.AbilityType.HasValue || q.WithEmpireIndex.HasValue || q.TargetGuid.HasValue ||
                        q.NarrativeEventGuid.HasValue || string.IsNullOrWhiteSpace(q.ConstructibleName))
                        return false;
                    if (q.SettlementGuid.HasValue && !EmpirePreviewChecks.OwnsSettlement(view, q.SettlementGuid.Value))
                        return false;
                    return true;

                case StatusPreviewKind:
                    return !q.SettlementGuid.HasValue && q.ConstructibleName == null && q.FactionDefinitionName == null &&
                           q.DescriptorName == null && q.SourceKind == null && q.SourceKey == null &&
                           !q.ChoiceIndex.HasValue && !q.AbilityType.HasValue && !q.WithEmpireIndex.HasValue &&
                           !q.TargetGuid.HasValue && !q.NarrativeEventGuid.HasValue &&
                           !string.IsNullOrWhiteSpace(q.StatusDefinitionName) &&
                           q.StatusDuration.HasValue &&
                           q.StatusDuration.Value >= 0 &&
                           q.StatusDuration.Value <= MaxStatusPreviewDuration;

                case UnlockEmpireBonusKind:
                    return !q.SettlementGuid.HasValue && q.ConstructibleName == null && q.FactionDefinitionName == null &&
                           q.StatusDefinitionName == null && !q.StatusDuration.HasValue &&
                           q.SourceKind == null && q.SourceKey == null && !q.ChoiceIndex.HasValue &&
                           !q.AbilityType.HasValue && !q.WithEmpireIndex.HasValue && !q.TargetGuid.HasValue &&
                           !q.NarrativeEventGuid.HasValue &&
                           !string.IsNullOrWhiteSpace(q.DescriptorName);

                case SimEventEffectsKind:
                    if (q.SettlementGuid.HasValue || q.ConstructibleName != null || q.FactionDefinitionName != null ||
                        q.StatusDefinitionName != null || q.StatusDuration.HasValue || q.DescriptorName != null ||
                        q.AbilityType.HasValue || q.WithEmpireIndex.HasValue || q.TargetGuid.HasValue ||
                        q.NarrativeEventGuid.HasValue)
                        return false;
                    if (!IsAllowedSimEventSourceKind(q.SourceKind) || string.IsNullOrWhiteSpace(q.SourceKey))
                        return false;
                    if (q.ChoiceIndex.HasValue &&
                        (q.ChoiceIndex.Value < 0 || (q.SourceKind != "civic" && q.SourceKind != "narrative_event")))
                        return false;
                    if (q.SourceKind == "narrative_event")
                    {
                        if (!ulong.TryParse(q.SourceKey.Trim(), out ulong evGuid) || evGuid == 0UL ||
                            !EmpirePreviewChecks.OwnsNarrativeEvent(view, evGuid))
                            return false;
                    }
                    return true;

                case AllTechnologiesKind:
                    return !q.SettlementGuid.HasValue && q.ConstructibleName == null && !HasMr03Fields(q) &&
                           ValidMajorSeat(view);

                case DiplomaticAbilityGateKind:
                {
                    if (q.SettlementGuid.HasValue || q.ConstructibleName != null || q.FactionDefinitionName != null ||
                        q.StatusDefinitionName != null || q.StatusDuration.HasValue || q.DescriptorName != null ||
                        q.SourceKind != null || q.SourceKey != null || q.ChoiceIndex.HasValue ||
                        q.NarrativeEventGuid.HasValue)
                        return false;
                    if (!ValidMajorSeat(view) || !q.AbilityType.HasValue)
                        return false;
                    int ability = q.AbilityType.Value;
                    if (DiplomaticAbilityName(ability) == null)
                        return false;

                    // Engine bug guards (01_unconstructed_requests_32.txt:L2050-2179):
                    // 1) Non-MajorEmpire EmpireIndex or WithEmpireIndex silently returns HasAbility=true.
                    // 2) DestroyTrade(3)/Siege(5)/Trade(6) dereference WithEmpireIndex with no null check (NRE if < 0).
                    if (RequiresWithEmpire(ability))
                    {
                        return !q.TargetGuid.HasValue &&
                               q.WithEmpireIndex.HasValue &&
                               ValidKnownMajorPeer(view, q.WithEmpireIndex.Value);
                    }
                    if (RequiresTargetGuid(ability))
                    {
                        if (!q.TargetGuid.HasValue || q.TargetGuid.Value == 0UL ||
                            !IsVisibleDiplomaticAbilityTarget(view, q.TargetGuid.Value))
                            return false;
                        if (q.WithEmpireIndex.HasValue && !ValidKnownMajorPeer(view, q.WithEmpireIndex.Value))
                            return false;
                        return true;
                    }
                    return false;
                }

                case NarrativeEventParamsKind:
                    return !q.SettlementGuid.HasValue && q.ConstructibleName == null && q.FactionDefinitionName == null &&
                           q.StatusDefinitionName == null && !q.StatusDuration.HasValue && q.DescriptorName == null &&
                           q.SourceKind == null && q.SourceKey == null && !q.ChoiceIndex.HasValue &&
                           !q.AbilityType.HasValue && !q.WithEmpireIndex.HasValue && !q.TargetGuid.HasValue &&
                           q.NarrativeEventGuid.HasValue && q.NarrativeEventGuid.Value != 0UL &&
                           EmpirePreviewChecks.OwnsNarrativeEvent(view, q.NarrativeEventGuid.Value);

                default:
                    return false;
            }
        }

        private static bool SafeMr03Response(
            EmpireCompleteHumanView before,
            EmpireCompleteHumanView after,
            NativeExtraQueryRequest q,
            NativeExtraQueryResponse resp)
        {
            switch (q.Kind)
            {
                case ConstructibleEffectsKind:
                {
                    var p = resp.ConstructibleEffects;
                    if (p == null || string.IsNullOrWhiteSpace(p.DefinitionName) ||
                        p.SimpleEffectLines == null || p.EffectLines == null ||
                        p.Conditions == null || p.ConditionIndexPerEffect == null ||
                        p.BreakdownLines == null || p.CostModifierLines == null)
                        return false;
                    if (q.SettlementGuid.HasValue)
                    {
                        return p.ContextSettlementGuid == q.SettlementGuid.Value &&
                               EmpirePreviewChecks.OwnsSettlement(before, q.SettlementGuid.Value) &&
                               EmpirePreviewChecks.OwnsSettlement(after, q.SettlementGuid.Value);
                    }
                    return !p.ContextSettlementGuid.HasValue;
                }

                case StatusPreviewKind:
                {
                    var p = resp.StatusPreview;
                    return p != null &&
                           !string.IsNullOrWhiteSpace(p.StatusDefinitionName) &&
                           p.StatusDuration == q.StatusDuration.Value &&
                           p.LocalizedEffects != null &&
                           p.CostModifierLines != null;
                }

                case UnlockEmpireBonusKind:
                {
                    var p = resp.UnlockEmpireBonus;
                    return p != null &&
                           !string.IsNullOrWhiteSpace(p.DescriptorName) &&
                           p.SimpleEffectLines != null &&
                           p.EffectLines != null &&
                           p.Conditions != null;
                }

                case SimEventEffectsKind:
                {
                    var p = resp.SimEventEffects;
                    if (p == null || p.SourceKind != q.SourceKind ||
                        string.IsNullOrWhiteSpace(p.SourceKey) ||
                        p.ChoiceIndex != q.ChoiceIndex ||
                        p.SimpleEffectLines == null || p.EffectLines == null || p.CostModifierLines == null)
                        return false;
                    if (q.SourceKind == "narrative_event")
                    {
                        return ulong.TryParse(q.SourceKey.Trim(), out ulong evGuid) &&
                               EmpirePreviewChecks.OwnsNarrativeEvent(before, evGuid) &&
                               EmpirePreviewChecks.OwnsNarrativeEvent(after, evGuid);
                    }
                    return true;
                }

                case AllTechnologiesKind:
                {
                    var p = resp.AllTechnologies;
                    return p != null &&
                           p.EmpireIndex == q.Viewer.Value &&
                           p.GameId == q.GameId &&
                           p.LoadId == q.LoadId &&
                           p.Turn == q.Turn.Value &&
                           p.Eras != null &&
                           p.Technologies != null &&
                           SafeTechnologyNodes(after.Meta, q.Viewer.Value, p.Technologies);
                }

                case DiplomaticAbilityGateKind:
                {
                    var p = resp.DiplomaticAbilityGate;
                    string expectedName = DiplomaticAbilityName(q.AbilityType.Value);
                    return p != null &&
                           expectedName != null &&
                           p.AbilityCode == q.AbilityType.Value &&
                           p.Ability == expectedName &&
                           p.WithEmpireIndex == q.WithEmpireIndex &&
                           p.TargetGuid == q.TargetGuid;
                }

                case NarrativeEventParamsKind:
                {
                    var p = resp.NarrativeEventParams;
                    return p != null &&
                           p.NarrativeEventGuid == q.NarrativeEventGuid.Value &&
                           p.Parameters != null &&
                           EmpirePreviewChecks.OwnsNarrativeEvent(before, q.NarrativeEventGuid.Value) &&
                           EmpirePreviewChecks.OwnsNarrativeEvent(after, q.NarrativeEventGuid.Value);
                }

                default:
                    return false;
            }
        }

        private static bool SafeTechnologyNodes(TurnMetaAndVictoryState meta, int seat, List<TechnologyTreeNodeDto> nodes)
        {
            for (int i = 0; i < nodes.Count; i++)
            {
                var n = nodes[i];
                if (n == null || string.IsNullOrEmpty(n.DefinitionName)) return false;
                if (n.HasUnidentifiedContributor == true)
                {
                    if (n.OtherEmpireContributingFlag.HasValue) return false;
                }
                else if (n.OtherEmpireContributingFlag.HasValue)
                {
                    ResearchVisibility.Project(meta, seat, n.DefinitionName, n.OtherEmpireContributingFlag.Value, out int? publicMask);
                    if (publicMask != n.OtherEmpireContributingFlag.Value) return false;
                }
            }
            return true;
        }
    }
}
