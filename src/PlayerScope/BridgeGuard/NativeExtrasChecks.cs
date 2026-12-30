#nullable disable
using System;
using System.Collections.Generic;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    public static partial class NativeExtrasChecks
    {
        public const string DiplomaticAbilityKind = "diplomatic_ability";
        public const string ConstructibleUnlockKind = "constructible_unlock";
        public const string WorldPositionKind = "world_position";
        public const string BattlePositionKind = "battle_position";

        public const string StatusSeatUnsafeHandlerUnsupported = "SeatUnsafeHandlerUnsupported";

        public static bool IsKnownKind(string kind) =>
            kind == DiplomaticAbilityKind ||
            kind == ConstructibleUnlockKind ||
            kind == WorldPositionKind ||
            kind == BattlePositionKind ||
            IsMr03Kind(kind);

        // Verified via Mono.Cecil IL audit:
        // - RequestDiplomaticAbilityEffectEvaluation: seat-independent static descriptor lookup.
        // - RequestConstructibleUnlockFailureFlags: explicitly indexed by request.EmpireIndex.
        // - MR03 7 Request* types (01_unconstructed_requests_32.txt & 07_mr03_05_gaps.il.txt):
        //   0 LocalEmpireIndex hits across all evaluator paths; explicit seat/FoW/engine-bug guards enforced.
        // - RequestWorldPositionEvaluation / RequestBattleWorldPositionEvaluation: bind to
        //   SandboxManager.Sandbox.LocalEmpireIndex in SimulationEvaluator.Evaluate and are rejected.
        public static bool IsSeatSafeKind(string kind) =>
            kind == DiplomaticAbilityKind ||
            kind == ConstructibleUnlockKind ||
            IsMr03Kind(kind);

        public static bool ValidRequestEnvelope(NativeExtraQueryRequest q) =>
            q != null &&
            q.Viewer.HasValue && q.Viewer.Value >= 0 &&
            !string.IsNullOrEmpty(q.GameId) &&
            !string.IsNullOrEmpty(q.LoadId) &&
            q.Turn.HasValue && q.Turn.Value >= 0 &&
            IsKnownKind(q.Kind);

        public static bool MatchesView(EmpireCompleteHumanView view, NativeExtraQueryRequest q) =>
            ValidRequestEnvelope(q) &&
            view?.Meta != null &&
            view.Meta.EmpireIndex == q.Viewer.Value &&
            view.Meta.Turn == q.Turn.Value &&
            view.Meta.GameId == q.GameId &&
            view.Meta.LoadId == q.LoadId;

        public static bool SameRequest(NativeExtraQueryRequest a, NativeExtraQueryRequest b) =>
            a != null && b != null &&
            a.Viewer == b.Viewer &&
            a.GameId == b.GameId &&
            a.LoadId == b.LoadId &&
            a.Turn == b.Turn &&
            a.Kind == b.Kind &&
            a.AgreementCategory == b.AgreementCategory &&
            a.AgreementLevel == b.AgreementLevel &&
            a.DiplomaticAbilityName == b.DiplomaticAbilityName &&
            a.SettlementGuid == b.SettlementGuid &&
            a.ConstructibleName == b.ConstructibleName &&
            a.TileIndex == b.TileIndex &&
            a.BattleGuid == b.BattleGuid &&
            SameMr03Request(a, b);

        public static bool TryResolveAgreementPair(
            IList<AgreementCatalogEntry> catalog, string rawCategory, int? rawLevel, string rawAbilityName,
            out string canonicalCategory, out int resolvedLevel, out string levelName)
        {
            canonicalCategory=null;
            resolvedLevel=-1;
            levelName=null;
            string category=rawCategory?.Trim(), ability=rawAbilityName?.Trim();
            if (catalog==null || category=="" || ability=="" || (rawLevel.HasValue && category==null) ||
                (!rawLevel.HasValue && ability==null)) return false;
            const string prefix="DiplomaticAbility_";
            if (ability!=null && ability.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))
                ability=ability.Substring(prefix.Length);
            AgreementCatalogEntry found=null;
            foreach (var row in catalog)
            {
                if (row==null || string.IsNullOrWhiteSpace(row.Category) || string.IsNullOrWhiteSpace(row.Ability) ||
                    (category!=null && !string.Equals(row.Category,category,StringComparison.OrdinalIgnoreCase)) ||
                    (rawLevel.HasValue && rawLevel.Value!=row.Level) ||
                    (ability!=null && !string.Equals(row.Ability,ability,StringComparison.OrdinalIgnoreCase))) continue;
                if (found!=null) return false;
                found=row;
            }
            if (found==null) return false;
            canonicalCategory=found.Category;
            resolvedLevel=found.Level;
            levelName=found.Ability;
            return true;
        }

        public static bool CanInspectWorldPositionTile(EmpireCompleteHumanView view, int tileIndex) =>
            FieldIdentity.Visible(view, tileIndex) != null;

        public static bool CanInspectBattlePositionTile(EmpireCompleteHumanView view, ulong battleGuid, int tileIndex)
        {
            if (battleGuid == 0UL || tileIndex < 0 || !CombatPreviewChecks.VisibleBattle(view, battleGuid))
                return false;
            var battle = TacticalGuard.Find(view, battleGuid);
            return battle != null && !battle.IsFinished && TacticalGuard.LiveCell(view, battle, tileIndex);
        }

        public static bool CanQuery(EmpireCompleteHumanView view, NativeExtraQueryRequest q)
        {
            if (!MatchesView(view, q) || !IsSeatSafeKind(q.Kind))
                return false;

            switch (q.Kind)
            {
                case DiplomaticAbilityKind:
                    return !q.SettlementGuid.HasValue && q.ConstructibleName==null && !q.TileIndex.HasValue &&
                        !q.BattleGuid.HasValue && !HasMr03Fields(q) &&
                        TryResolveAgreementPair(view.Diplomacy?.AgreementCatalog,
                        q.AgreementCategory, q.AgreementLevel, q.DiplomaticAbilityName,
                        out _, out _, out _);

                case ConstructibleUnlockKind:
                {
                    if (q.AgreementCategory!=null || q.AgreementLevel.HasValue || q.DiplomaticAbilityName!=null ||
                        q.TileIndex.HasValue || q.BattleGuid.HasValue || HasMr03Fields(q) ||
                        string.IsNullOrWhiteSpace(q.ConstructibleName))
                        return false;
                    if (q.SettlementGuid.HasValue &&
                        !EmpirePreviewChecks.OwnsSettlement(view, q.SettlementGuid.Value))
                        return false;
                    return true;
                }

                default:
                    return CanQueryMr03(view, q);
            }
        }

        public static bool SafeResponse(
            EmpireCompleteHumanView before,
            EmpireCompleteHumanView after,
            NativeExtraQueryRequest q,
            NativeExtraQueryResponse resp)
        {
            if (before?.Meta == null || after?.Meta == null || q == null || resp == null)
                return false;
            if (resp.Succeeded != true || !SameRequest(q, resp.Selection))
                return false;
            if (after.Meta.SandboxFrame < before.Meta.SandboxFrame)
                return false;
            if (!resp.SandboxFrame.HasValue || resp.SandboxFrame.Value < 0 ||
                resp.SandboxFrame.Value < before.Meta.SandboxFrame ||
                resp.SandboxFrame.Value < after.Meta.SandboxFrame)
                return false;
            if (!CanQuery(before, q) || !CanQuery(after, q))
                return false;
            if (!OnlyPayloadForKind(resp, q.Kind))
                return false;

            switch (q.Kind)
            {
                case DiplomaticAbilityKind:
                {
                    var p = resp.DiplomaticAbility;
                    if (p == null ||
                        !TryResolveAgreementPair(before.Diplomacy?.AgreementCatalog,
                            q.AgreementCategory, q.AgreementLevel, q.DiplomaticAbilityName,
                            out string expectedCat, out int expectedLevel, out string expectedName))
                        return false;
                    if (!TryResolveAgreementPair(after.Diplomacy?.AgreementCatalog,
                        q.AgreementCategory,q.AgreementLevel,q.DiplomaticAbilityName,out var cat,out var level,out var name) ||
                        cat!=expectedCat || level!=expectedLevel || name!=expectedName) return false;
                    return p.AgreementCategory == expectedCat &&
                           p.AgreementLevel == expectedLevel &&
                           p.AgreementLevelName == expectedName &&
                           p.EffectLines != null &&
                           p.SimpleEffectLines != null &&
                           p.BreakdownLines != null;
                }

                case ConstructibleUnlockKind:
                {
                    var p = resp.ConstructibleUnlock;
                    if (p == null || string.IsNullOrWhiteSpace(p.ConstructibleName))
                        return false;
                    if (q.SettlementGuid.HasValue)
                    {
                        if (p.SettlementGuid != q.SettlementGuid.Value ||
                            !EmpirePreviewChecks.OwnsSettlement(before, q.SettlementGuid.Value) ||
                            !EmpirePreviewChecks.OwnsSettlement(after, q.SettlementGuid.Value))
                            return false;
                    }
                    else if (p.SettlementGuid.HasValue)
                    {
                        return false;
                    }
                    return string.Equals(p.ConstructibleName, q.ConstructibleName.Trim(), StringComparison.OrdinalIgnoreCase);
                }

                default:
                    return SafeMr03Response(before, after, q, resp);
            }
        }

        private static bool OnlyPayloadForKind(NativeExtraQueryResponse resp, string kind) =>
            (resp.DiplomaticAbility != null) == (kind == DiplomaticAbilityKind) &&
            (resp.ConstructibleUnlock != null) == (kind == ConstructibleUnlockKind) &&
            resp.WorldPosition == null &&
            resp.BattlePosition == null &&
            OnlyMr03PayloadForKind(resp, kind);
    }
}
