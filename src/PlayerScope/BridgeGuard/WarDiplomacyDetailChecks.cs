#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    public static class WarDiplomacyDetailChecks
    {
        public const string WarScoreKind = "warscore";
        public const string MoraleKind = "morale";
        public const string SharedUnitsKind = "shared_units";

        public static bool Same(DiplomaticDetailRequest a, DiplomaticDetailRequest b) =>
            a != null && b != null && a.Viewer == b.Viewer && a.Partner == b.Partner &&
            a.Turn == b.Turn && a.GameId == b.GameId && a.LoadId == b.LoadId && a.Kind == b.Kind;

        public static MajorDiplomaticRelationDto FindConfirmedFullContactRelation(
            EmpireCompleteHumanView view, DiplomaticDetailRequest q)
        {
            var meta = view?.Meta;
            var dip = view?.Diplomacy;
            if (meta == null || dip?.MajorRelations == null || q == null) return null;
            if (q.Viewer < 0 || q.Partner < 0 || q.Viewer == q.Partner ||
                meta.EmpireIndex != q.Viewer || meta.Turn != q.Turn ||
                string.IsNullOrEmpty(q.GameId) || meta.GameId != q.GameId ||
                string.IsNullOrEmpty(q.LoadId) || meta.LoadId != q.LoadId)
                return null;
            if (dip.GrievanceViewerEmpireIndex >= 0 && dip.GrievanceViewerEmpireIndex != q.Viewer)
                return null;
            if (!DiplomaticViewerRules.KnowsMajor(meta, q.Partner))
                return null;
            MajorDiplomaticRelationDto match = null;
            for (int i = 0; i < dip.MajorRelations.Count; i++)
            {
                var row = dip.MajorRelations[i];
                if (row == null || row.OtherEmpireIndex != q.Partner) continue;
                if (match != null) return null;
                match = row;
            }
            if (match == null || match.OtherIsAlive != true || match.IsFullyKnown != true ||
                DiplomaticViewerRules.PartialContact(match))
                return null;
            if (match.DiplomaticState == "Unknown" || match.DiplomaticState == "PartialyKnown" ||
                match.DiplomaticState == "PartialyEliminated" || match.DiplomaticState == "BothEliminated")
                return null;
            return match;
        }

        public static bool CanQueryWarScore(
            EmpireCompleteHumanView view, DiplomaticDetailRequest q, out MajorDiplomaticRelationDto rel)
        {
            rel = null;
            if (q == null || q.Kind != WarScoreKind) return false;
            var found = FindConfirmedFullContactRelation(view, q);
            if (found == null) return false;
            if (found.IsAtWar != true || found.DiplomaticState != "War" || found.WarScoreStatus != "Direct")
                return false;
            if (!found.MyCurrentWarScoreExact.HasValue || !found.TheirCurrentWarScoreExact.HasValue)
                return false;
            rel = found;
            return true;
        }

        public static bool CanQueryMorale(
            EmpireCompleteHumanView view, DiplomaticDetailRequest q, out MajorDiplomaticRelationDto rel)
        {
            rel = null;
            if (q == null || q.Kind != MoraleKind) return false;
            var found = FindConfirmedFullContactRelation(view, q);
            if (found == null) return false;
            rel = found;
            return true;
        }

        private static readonly HashSet<string> SharedUnitsBlockingFlags = new HashSet<string>(StringComparer.Ordinal)
        {
            "InitiatorHasNoFunctionalConsulat",
            "OtherHasNoFunctionalConsulat",
            "AtWar",
            "EmpiresDontKnowEachOthers",
            "ActionLocked",
            "WrongEmpire",
            "FeatureNotImplemented",
            "InitiatorConsulatIsInactive",
            "OtherConsulatIsInactive",
            "AtWarBetweenOurLiege",
            "AtWarWithMyLiege",
            "AtWarWithYourLiege"
        };

        private static bool IsSharedUnitsAgreementName(string agreement) =>
            string.Equals(agreement, "BuildOtherEmblematicUnit", StringComparison.Ordinal) ||
            string.Equals(agreement, "SharedUnits", StringComparison.Ordinal);

        private static bool HasSharedUnitsAgreementEligibility(MajorDiplomaticRelationDto rel)
        {
            if (rel == null) return false;
            if (rel.ConsulateAgreements != null)
            {
                for (int i = 0; i < rel.ConsulateAgreements.Count; i++)
                {
                    var ag = rel.ConsulateAgreements[i];
                    if (ag != null && IsSharedUnitsAgreementName(ag.AgreementType) &&
                        (string.Equals(ag.State, "Accepted", StringComparison.Ordinal) ||
                         string.Equals(ag.State, "Active", StringComparison.Ordinal) ||
                         string.Equals(ag.State, "Proposed", StringComparison.Ordinal)))
                        return true;
                }
            }
            var prop = rel.PendingConsulateProposition;
            if (prop != null && IsSharedUnitsAgreementName(prop.AgreementType) &&
                (string.Equals(prop.Status, "Proposed", StringComparison.Ordinal) ||
                 string.Equals(prop.Status, "Countered", StringComparison.Ordinal)))
                return true;
            if (rel.ConsulateOptions != null)
            {
                for (int i = 0; i < rel.ConsulateOptions.Count; i++)
                {
                    var opt = rel.ConsulateOptions[i];
                    if (opt == null || !IsSharedUnitsAgreementName(opt.Agreement) ||
                        !string.Equals(opt.Action, "Propose", StringComparison.Ordinal))
                        continue;
                    if (string.IsNullOrEmpty(opt.Flags) || string.Equals(opt.Flags, "None", StringComparison.Ordinal))
                        return true;
                    string[] tokens = opt.Flags.Split(',');
                    bool blocked = false;
                    for (int t = 0; t < tokens.Length; t++)
                    {
                        if (SharedUnitsBlockingFlags.Contains(tokens[t].Trim()))
                        {
                            blocked = true;
                            break;
                        }
                    }
                    if (!blocked) return true;
                }
            }
            return false;
        }

        public static bool CanQuerySharedUnits(
            EmpireCompleteHumanView view, DiplomaticDetailRequest q, out MajorDiplomaticRelationDto rel)
        {
            rel = null;
            if (q == null || q.Kind != SharedUnitsKind ||
                view?.Diplomacy?.ExpansionActive != true ||
                !view.Diplomacy.HasConsulate)
                return false;
            var found = FindConfirmedFullContactRelation(view, q);
            if (found == null) return false;
            if (found.IsAtWar == true ||
                string.Equals(found.DiplomaticState, "War", StringComparison.Ordinal) ||
                string.Equals(found.Conflict?.EffectiveState, "War", StringComparison.Ordinal))
                return false;
            if (!HasSharedUnitsAgreementEligibility(found))
                return false;
            rel = found;
            return true;
        }

        private static bool ValidWarScoreSide(WarScoreSideBreakdownDto side, int empire, int opponent, decimal? expectedTotal) =>
            side != null && side.EmpireIndex == empire && side.OpponentEmpireIndex == opponent &&
            side.TotalWarScoreExact.HasValue && side.TotalWarScoreExact == expectedTotal &&
            side.DemandsCount >= 0 && side.CapturedCityTerritoriesCount >= 0 &&
            side.MoralExact >= 0m && side.MoralAtWarStartExact >= 0m &&
            side.FromDemandsExact >= 0m && side.FromCapturedCitiesExact >= 0m &&
            side.FromPreviousWhitePeaceExact >= 0m;

        private static bool ValidMoraleLines(List<MoraleDeltaLineDto> lines, decimal expectedSum)
        {
            if (lines == null) return false;
            decimal sum = 0m;
            for (int i = 0; i < lines.Count; i++)
            {
                var line = lines[i];
                if (line == null || string.IsNullOrEmpty(line.InfluenceCode) || line.ValueExact == 0m)
                    return false;
                if (line.Occurrences.HasValue && line.Occurrences.Value <= 0)
                    return false;
                sum += line.ValueExact;
            }
            return sum == expectedSum;
        }

        private static bool ValidMoraleSide(MoraleSideBreakdownDto side, int empire, int opponent) =>
            side != null && side.EmpireIndex == empire && side.OpponentEmpireIndex == opponent &&
            side.MaxMoraleExact > 0m &&
            ValidMoraleLines(side.OverTimeLines, side.DeltaOverTimeTotalExact) &&
            ValidMoraleLines(side.InstantLines, side.DeltaInstantTotalExact);

        public static bool Safe(EmpireCompleteHumanView view, DiplomaticDetailRequest q, DiplomaticDetailResponse reply)
        {
            if (view?.Meta == null || q == null || reply == null || !Same(q, reply.Selection))
                return false;
            if (reply.SandboxFrame < 0 || reply.SandboxFrame < view.Meta.SandboxFrame)
                return false;
            if (q.Kind == WarScoreKind)
            {
                if (!CanQueryWarScore(view, q, out var rel)) return false;
                return reply.MyMorale == null && reply.TheirMorale == null && reply.SharedUnits == null &&
                    ValidWarScoreSide(reply.MyWarScore, q.Viewer, q.Partner, rel.MyCurrentWarScoreExact) &&
                    ValidWarScoreSide(reply.TheirWarScore, q.Partner, q.Viewer, rel.TheirCurrentWarScoreExact);
            }
            if (q.Kind == MoraleKind)
            {
                if (!CanQueryMorale(view, q, out _)) return false;
                return reply.MyWarScore == null && reply.TheirWarScore == null && reply.SharedUnits == null &&
                    ValidMoraleSide(reply.MyMorale, q.Viewer, q.Partner) &&
                    ValidMoraleSide(reply.TheirMorale, q.Partner, q.Viewer);
            }
            if (q.Kind == SharedUnitsKind)
            {
                if (!CanQuerySharedUnits(view, q, out _)) return false;
                return reply.MyWarScore == null && reply.TheirWarScore == null &&
                    reply.MyMorale == null && reply.TheirMorale == null &&
                    reply.SharedUnits != null &&
                    reply.SharedUnits.ViewerEmpireIndex == q.Viewer &&
                    reply.SharedUnits.OtherEmpireIndex == q.Partner &&
                    reply.SharedUnits.Units != null;
            }
            return false;
        }
    }
}
