#nullable disable
using System;
using System.Collections.Generic;
using HumankindArena.Contracts;

namespace HumankindArena.PlayerScope
{
    public static partial class EmpirePreviewChecks
    {
        public const string SettlementOutputsKind = "settlement_outputs";
        public const string CityMergeLiberateKind = "city_merge_liberate";
        public const string ConstructiblePrereqsKind = "constructible_prereqs";
        public const string NationalProjectCostKind = "national_project_cost";
        public const string NarrativeEventKind = "narrative_event";
        public const string CulturalOsmosisKind = "cultural_osmosis";
        public const string TerraformationKind = "terraformation";
        public const string FaithReligionKind = "faith_religion";
        public const string SphereMinorKind = "sphere_minor";

        public static bool IsValidKind(string kind) =>
            kind == SettlementOutputsKind ||
            kind == CityMergeLiberateKind ||
            kind == ConstructiblePrereqsKind ||
            kind == NationalProjectCostKind ||
            kind == NarrativeEventKind ||
            kind == CulturalOsmosisKind ||
            kind == TerraformationKind ||
            kind == FaithReligionKind ||
            kind == CurrentLegacyKind || kind == SphereMinorKind ||
            IsValidExtendedKind(kind);

        public static bool ValidRequestEnvelope(NativeEmpireQueryRequest q) =>
            q != null &&
            q.Viewer >= 0 &&
            !string.IsNullOrEmpty(q.GameId) &&
            !string.IsNullOrEmpty(q.LoadId) &&
            q.Turn >= 0 &&
            IsValidKind(q.Kind);

        public static bool SameRequest(NativeEmpireQueryRequest a, NativeEmpireQueryRequest b) =>
            a != null && b != null &&
            a.Viewer == b.Viewer &&
            a.GameId == b.GameId &&
            a.LoadId == b.LoadId &&
            a.Turn == b.Turn &&
            a.Kind == b.Kind &&
            a.SettlementGuid == b.SettlementGuid &&
            a.OriginWorkplace == b.OriginWorkplace &&
            a.DestinationWorkplace == b.DestinationWorkplace &&
            a.MovedPopulationsCount == b.MovedPopulationsCount &&
            a.DefinitionName == b.DefinitionName &&
            a.NarrativeEventGuid == b.NarrativeEventGuid &&
            a.ChoiceIndex == b.ChoiceIndex &&
            a.OsmosisEventId == b.OsmosisEventId &&
            a.ReligionIndex == b.ReligionIndex &&
            a.TerritoryIndex == b.TerritoryIndex &&
            a.PartnerEmpireIndex == b.PartnerEmpireIndex &&
            a.MinorEmpireIndex == b.MinorEmpireIndex &&
            SameExtendedRequest(a, b);

        public static bool MatchesView(EmpireCompleteHumanView view, NativeEmpireQueryRequest q) =>
            ValidRequestEnvelope(q) &&
            view?.Meta != null &&
            view.Meta.EmpireIndex == q.Viewer &&
            view.Meta.Turn == q.Turn &&
            view.Meta.GameId == q.GameId &&
            view.Meta.LoadId == q.LoadId;

        public static bool OwnsSettlement(EmpireCompleteHumanView view, ulong settlementGuid) =>
            settlementGuid != 0UL &&
            view?.Settlements?.FindAll(s => s != null && s.SettlementGuid == settlementGuid).Count == 1;

        private static NarrativeEventDto PendingStory(EmpireCompleteHumanView view, ulong id)
        {
            var rows=view?.EventsAndNotifications?.PendingNarrativeEvents;
            if (id==0 || rows==null || !NarrativeScope.Scoped(view))return null;
            NarrativeEventDto single=null;
            foreach (var e in rows)
            {
                if (e==null || e.EventGuid!=id)continue;
                if (single!=null)return null;
                single=e;
            }
            return single;
        }

        public static bool OwnsNarrativeEvent(EmpireCompleteHumanView view, ulong eventGuid) =>
            PendingStory(view,eventGuid)!=null;

        // Match the event extractor's ownership rule. A hidden foreign target
        // is projected with no parameters. Never infer ownership from its position.
        private static bool StoryTarget(EmpireCompleteHumanView v,NarrativeEventDto e)
        {
            if (v?.Meta==null || v.Meta.EmpireIndex<0 || e==null)return false;
            return !e.TargetEntityGuid.HasValue || !NarrativeScope.Current(v.Meta) && e.TargetEntityGuid==0 ||
                NarrativeScope.OwnTarget(v,e.TargetEntityGuid.Value);
        }

        // TryLocalize writes only StringValue. The player snapshot already excluded
        // unowned event targets. A second request cannot add parameters to that scope.
        public static List<NarrativeLocalizedParamDto> NarrativeParameters(EmpireCompleteHumanView view,
            NativeEmpireQueryRequest request,string definition,int length,Func<int,string> native)
        {
            var result=new List<NarrativeLocalizedParamDto>();
            if (!MatchesView(view,request) || request.Kind!=NarrativeEventKind || length<=0 || native==null ||
                string.IsNullOrWhiteSpace(definition) || !request.NarrativeEventGuid.HasValue)return result;
            var e=PendingStory(view,request.NarrativeEventGuid.Value);
            if (!StoryTarget(view,e) || e.DefinitionName!=definition || e.LocalizationArgs?.Count!=length)return result;
            for (int i=0;i<length;i++)
            {
                string known=e.LocalizationArgs[i];
                if (string.IsNullOrWhiteSpace(known) || known!=native(i))
                {
                    // Do not compact a positional argument list or reveal an unbound suffix.
                    result.Clear();
                    break;
                }
                result.Add(new NarrativeLocalizedParamDto { StringValue=known });
            }
            return result;
        }

        public static bool NarrativeParametersScoped(EmpireCompleteHumanView view,NarrativeEventDetailsPreviewDto p)
        {
            if (p?.LocalizedParams==null)return false;
            var e=PendingStory(view,p.NarrativeEventGuid);
            if (e==null)return false;
            if (p.LocalizedParams.Count==0)return true;
            if (!StoryTarget(view,e) || string.IsNullOrWhiteSpace(e.DefinitionName) || e.LocalizationArgs?.Count!=p.LocalizedParams.Count)return false;
            for (int i=0;i<p.LocalizedParams.Count;i++)
            {
                var arg=p.LocalizedParams[i];
                if (arg==null || arg.FloatValue.HasValue || arg.Prefix!=null || arg.Suffix!=null ||
                    string.IsNullOrWhiteSpace(arg.StringValue) || arg.StringValue!=e.LocalizationArgs[i])return false;
            }
            return true;
        }

        public static bool OwnsOsmosisEvent(EmpireCompleteHumanView view, string osmosisEventId)
        {
            if (view?.Meta == null || string.IsNullOrEmpty(osmosisEventId) ||
                view.CultureAndCivics?.ActiveOsmosisEvents == null)
                return false;
            int viewer = view.Meta.EmpireIndex;
            int matches = 0;
            for (int i = 0; i < view.CultureAndCivics.ActiveOsmosisEvents.Count; i++)
            {
                var row = view.CultureAndCivics.ActiveOsmosisEvents[i];
                if (row == null || row.PlayerEventId != osmosisEventId) continue;
                if (row.Receiver.HasValue && row.Receiver.Value != viewer) return false;
                matches++;
            }
            return matches == 1;
        }

        public static bool OwnsSaleOsmosisEvent(EmpireCompleteHumanView view, string osmosisEventId)
        {
            if (!OwnsOsmosisEvent(view, osmosisEventId)) return false;
            var row = view.CultureAndCivics.ActiveOsmosisEvents.Find(e => e != null && e.PlayerEventId == osmosisEventId);
            return row != null && (row.OsmosisType == "TechnologyForSale" || row.OsmosisType == "CivicsShakedown");
        }

        public static bool KnowsReligion(EmpireCompleteHumanView view, int religionIndex) =>
            SocietyVisibility.KnownReligion(view, religionIndex);

        public static bool KnowsMajor(EmpireCompleteHumanView view, int empireIndex) =>
            view?.Meta != null && DiplomaticViewerRules.KnowsMajor(view.Meta, empireIndex);

        public static bool FullyKnowsMajor(EmpireCompleteHumanView view, int empireIndex)
        {
            if (view?.Meta == null || !KnowsMajor(view, empireIndex) || view.Diplomacy?.MajorRelations == null)
                return false;
            MajorDiplomaticRelationDto match = null;
            for (int i = 0; i < view.Diplomacy.MajorRelations.Count; i++)
            {
                var row = view.Diplomacy.MajorRelations[i];
                if (row == null || row.OtherEmpireIndex != empireIndex) continue;
                if (match != null) return false;
                match = row;
            }
            return match != null &&
                   match.OtherIsAlive == true &&
                   match.IsFullyKnown == true &&
                   !DiplomaticViewerRules.PartialContact(match) &&
                   match.DiplomaticState != "Unknown" &&
                   match.DiplomaticState != "PartialyKnown" &&
                   match.DiplomaticState != "PartialyEliminated" &&
                   match.DiplomaticState != "BothEliminated";
        }

        public static bool KnowsMinor(EmpireCompleteHumanView view, int minorIndex) =>
            minorIndex >= 0 &&
            view?.Diplomacy?.KnownMinorFactions?.Exists(m => m != null && m.MinorEmpireIndex == minorIndex) == true;

        public static bool ExploredTerritory(EmpireCompleteHumanView view, int territoryIndex) =>
            SocietyVisibility.Explored(view, territoryIndex);

        public static bool OwnsTerritory(EmpireCompleteHumanView view, int territoryIndex)
        {
            if (view?.Meta == null || view.Meta.EmpireIndex < 0 || territoryIndex < 0 ||
                view.Map?.ExploredTerritories == null)
                return false;
            int viewer = view.Meta.EmpireIndex;
            for (int i = 0; i < view.Map.ExploredTerritories.Count; i++)
            {
                var t = view.Map.ExploredTerritories[i];
                if (t != null && t.TerritoryIndex == territoryIndex)
                    return t.OwnerEmpireIndex.HasValue && t.OwnerEmpireIndex.Value == viewer;
            }
            return false;
        }

        public static bool ValidWorkplaceName(string name) =>
            !string.IsNullOrEmpty(name) &&
            (string.Equals(name, "Food", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(name, "Industry", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(name, "Money", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(name, "Science", StringComparison.OrdinalIgnoreCase));

        public static bool CanQuery(EmpireCompleteHumanView view, NativeEmpireQueryRequest q)
        {
            if (!MatchesView(view, q)) return false;
            switch (q.Kind)
            {
                case CurrentLegacyKind:
                    return CurrentLegacyQuery(view,q);

                case SettlementOutputsKind:
                    return MatchesWorkplaces(view,q);

                case CityMergeLiberateKind:
                    return !q.SettlementGuid.HasValue || OwnsSettlement(view, q.SettlementGuid.Value);

                case ConstructiblePrereqsKind:
                    return HasPrerequisiteCard(view,q);

                case NationalProjectCostKind:
                    return HasNationalProjectCard(view, q);

                case NarrativeEventKind:
                    return q.NarrativeEventGuid.HasValue &&
                           PendingStory(view,q.NarrativeEventGuid.Value) is NarrativeEventDto story &&
                           (!q.ChoiceIndex.HasValue || q.ChoiceIndex.Value>=0 &&
                            (!NarrativeScope.Current(view.Meta) || NarrativeScope.Listed(story,q.ChoiceIndex.Value)));

                case CulturalOsmosisKind:
                    return OwnsSaleOsmosisEvent(view, q.OsmosisEventId);

                case TerraformationKind:
                    return q.SettlementGuid.HasValue &&
                           OwnsSettlement(view, q.SettlementGuid.Value) &&
                           !string.IsNullOrWhiteSpace(q.DefinitionName);

                case FaithReligionKind:
                    return q.ReligionIndex.HasValue &&
                           KnowsReligion(view, q.ReligionIndex.Value) &&
                           (!q.SettlementGuid.HasValue || OwnsSettlement(view, q.SettlementGuid.Value)) &&
                           (!q.TerritoryIndex.HasValue || OwnsTerritory(view, q.TerritoryIndex.Value));

                case SphereMinorKind:
                {
                    if (!q.PartnerEmpireIndex.HasValue && !q.MinorEmpireIndex.HasValue)
                        return false;
                    if (q.PartnerEmpireIndex.HasValue &&
                        (q.PartnerEmpireIndex.Value == q.Viewer || !FullyKnowsMajor(view, q.PartnerEmpireIndex.Value)))
                        return false;
                    if (q.MinorEmpireIndex.HasValue && !KnowsMinor(view, q.MinorEmpireIndex.Value))
                        return false;
                    return true;
                }

                default:
                    return CanQueryExtended(view, q);
            }
        }

        private static bool OnlyPayloadForKind(NativeEmpireQueryResponse resp, string kind) =>
            (resp.SettlementOutputs != null) == (kind == SettlementOutputsKind) &&
            (resp.CityMergeAndLiberate != null) == (kind == CityMergeLiberateKind) &&
            (resp.ConstructiblePrereqs != null) == (kind == ConstructiblePrereqsKind) &&
            (resp.NationalProjectCost != null) == (kind == NationalProjectCostKind) &&
            (resp.NarrativeEvent != null) == (kind == NarrativeEventKind) &&
            (resp.CulturalOsmosis != null) == (kind == CulturalOsmosisKind) &&
            (resp.Terraformation != null) == (kind == TerraformationKind) &&
            (resp.FaithAndReligion != null) == (kind == FaithReligionKind) &&
            (resp.SphereAndMinor != null) == (kind == SphereMinorKind) &&
            (resp.CurrentLegacyTooltip != null) == (kind == CurrentLegacyKind) &&
            OnlyExtendedPayloadForKind(resp, kind);

        private static bool KnownMajorInBoth(EmpireCompleteHumanView before, EmpireCompleteHumanView after, int viewer, int empireIndex)
        {
            if (empireIndex < 0) return false;
            if (empireIndex == viewer) return before.Meta.EmpireIndex == viewer && after.Meta.EmpireIndex == viewer;
            return KnowsMajor(before, empireIndex) && KnowsMajor(after, empireIndex);
        }

        public static bool SafeResponse(
            EmpireCompleteHumanView before,
            EmpireCompleteHumanView after,
            NativeEmpireQueryRequest q,
            NativeEmpireQueryResponse resp)
        {
            if (before?.Meta == null || after?.Meta == null || q == null || resp == null)
                return false;
            if (!SameRequest(q, resp.Selection))
                return false;
            if (!resp.Succeeded && !IsAllowedFailedExtendedResponse(q, resp))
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
                case CurrentLegacyKind:
                    return CurrentLegacyResult(before,after,resp);

                case SettlementOutputsKind:
                {
                    var p = resp.SettlementOutputs;
                    return p.SettlementGuid == q.SettlementGuid.Value &&
                           OwnsSettlement(before, p.SettlementGuid) &&
                           OwnsSettlement(after, p.SettlementGuid) &&
                           p.MovedPopulationsCount == q.MovedPopulationsCount &&
                           p.OriginWorkplace==q.OriginWorkplace && p.DestinationWorkplace==q.DestinationWorkplace;
                }

                case CityMergeLiberateKind:
                {
                    var p = resp.CityMergeAndLiberate;
                    if (p.MergeOptions == null || p.LiberateOptions == null) return false;
                    for (int i = 0; i < p.MergeOptions.Count; i++)
                    {
                        var row = p.MergeOptions[i];
                        if (row == null || row.IntoCityGuid == 0UL || row.ToMergeCityGuid == 0UL ||
                            row.IntoCityGuid == row.ToMergeCityGuid ||
                            !OwnsSettlement(before, row.IntoCityGuid) || !OwnsSettlement(after, row.IntoCityGuid) ||
                            !OwnsSettlement(before, row.ToMergeCityGuid) || !OwnsSettlement(after, row.ToMergeCityGuid))
                            return false;
                    }
                    for (int i = 0; i < p.LiberateOptions.Count; i++)
                    {
                        var row = p.LiberateOptions[i];
                        if (row == null || row.CityGuid == 0UL ||
                            !OwnsSettlement(before, row.CityGuid) || !OwnsSettlement(after, row.CityGuid))
                            return false;
                    }
                    return true;
                }

                case ConstructiblePrereqsKind:
                {
                    var p = resp.ConstructiblePrereqs;
                    return p.SettlementGuid == q.SettlementGuid.Value &&
                           OwnsSettlement(before, p.SettlementGuid) &&
                           OwnsSettlement(after, p.SettlementGuid) &&
                           !string.IsNullOrEmpty(p.DefinitionName) && p.DefinitionName == q.DefinitionName &&
                           VisiblePrerequisites(before,q,p) && VisiblePrerequisites(after,q,p) &&
                           p.DistrictPrereqs != null;
                }

                case NationalProjectCostKind:
                {
                    var p = resp.NationalProjectCost;
                    if (string.IsNullOrEmpty(p.DefinitionName) || p.DefinitionName != q.DefinitionName) return false;
                    if (p.SettlementGuid != q.SettlementGuid) return false;
                    if (p.SettlementGuid.HasValue &&
                        (!OwnsSettlement(before, p.SettlementGuid.Value) || !OwnsSettlement(after, p.SettlementGuid.Value)))
                        return false;
                    return true;
                }

                case NarrativeEventKind:
                {
                    var p = resp.NarrativeEvent;
                    if (p.NarrativeEventGuid != q.NarrativeEventGuid.Value ||
                        !NarrativeParametersScoped(before,p) || !NarrativeParametersScoped(after,p) ||
                        p.Choices == null)
                        return false;
                    var first=PendingStory(before,p.NarrativeEventGuid);
                    var last=PendingStory(after,p.NarrativeEventGuid);
                    if (first.DefinitionName!=last.DefinitionName || first.TriggerTurn!=last.TriggerTurn ||
                        first.TargetEntityGuid!=last.TargetEntityGuid ||
                        !NarrativeScope.DetailChoices(before,p,q.ChoiceIndex) ||
                        !NarrativeScope.DetailChoices(after,p,q.ChoiceIndex))return false;
                    for (int i = 0; i < p.Choices.Count; i++)
                    {
                        var ch = p.Choices[i];
                        if (ch == null || ch.ChoiceIndex < 0 ||
                            ch.Effects == null || ch.IdeologyShifts == null ||
                            ch.LostEffectLines == null || ch.NewEffectLines == null ||
                            ch.LostCostModifierLines == null || ch.NewCostModifierLines == null)
                            return false;
                        if (q.ChoiceIndex.HasValue && ch.ChoiceIndex != q.ChoiceIndex.Value)
                            return false;
                    }
                    return true;
                }

                case CulturalOsmosisKind:
                {
                    var p = resp.CulturalOsmosis;
                    return p.OsmosisEventId == q.OsmosisEventId &&
                           OwnsSaleOsmosisEvent(before, p.OsmosisEventId) &&
                           OwnsSaleOsmosisEvent(after, p.OsmosisEventId) &&
                           (p.EventType == "TechnologyForSale" || p.EventType == "CivicsShakedown") &&
                           p.TechUnlocks != null && p.TechPrerequisites != null &&
                           p.ChoiceEffectLines != null && p.ChoiceCostModifierLines != null &&
                           p.DiscardEffectLines != null && p.DiscardCostModifierLines != null;
                }

                case TerraformationKind:
                {
                    var p = resp.Terraformation;
                    if (p.SettlementGuid != q.SettlementGuid.Value ||
                        !OwnsSettlement(before, p.SettlementGuid) ||
                        !OwnsSettlement(after, p.SettlementGuid) ||
                        string.IsNullOrEmpty(p.TerraformationName) ||
                        p.ValidTiles == null)
                        return false;
                    HashSet<int> exploredHexes = null;
                    if (after.Map?.HexTilesIncluded == true && after.Map.ExploredHexTiles != null)
                    {
                        exploredHexes = new HashSet<int>();
                        for (int i = 0; i < after.Map.ExploredHexTiles.Count; i++)
                        {
                            var h = after.Map.ExploredHexTiles[i];
                            if (h != null && h.TileIndex >= 0) exploredHexes.Add(h.TileIndex);
                        }
                    }
                    var seenTiles = new HashSet<int>();
                    for (int i = 0; i < p.ValidTiles.Count; i++)
                    {
                        var tile = p.ValidTiles[i];
                        if (tile == null || tile.TileIndex < 0 || !seenTiles.Add(tile.TileIndex))
                            return false;
                        if (exploredHexes != null && !exploredHexes.Contains(tile.TileIndex))
                            return false;
                    }
                    return true;
                }

                case FaithReligionKind:
                {
                    var p = resp.FaithAndReligion;
                    if (p.ReligionIndex != q.ReligionIndex.Value ||
                        !KnowsReligion(before, p.ReligionIndex) || !KnowsReligion(after, p.ReligionIndex) ||
                        p.TerritoryIndex != q.TerritoryIndex || p.SettlementGuid != q.SettlementGuid ||
                        p.FaithLines == null || p.KnownEmpireFollowers == null)
                        return false;
                    if (p.SettlementGuid.HasValue &&
                        (!OwnsSettlement(before, p.SettlementGuid.Value) || !OwnsSettlement(after, p.SettlementGuid.Value)))
                        return false;
                    if (p.TerritoryIndex.HasValue &&
                        (!OwnsTerritory(before, p.TerritoryIndex.Value) || !OwnsTerritory(after, p.TerritoryIndex.Value)))
                        return false;
                    var seenEmpires = new HashSet<int>();
                    for (int i = 0; i < p.KnownEmpireFollowers.Count; i++)
                    {
                        var row = p.KnownEmpireFollowers[i];
                        if (row == null || !seenEmpires.Add(row.EmpireIndex) ||
                            !KnownMajorInBoth(before, after, q.Viewer, row.EmpireIndex))
                            return false;
                    }
                    return true;
                }

                case SphereMinorKind:
                {
                    var p = resp.SphereAndMinor;
                    if (p.PartnerEmpireIndex != q.PartnerEmpireIndex || p.MinorEmpireIndex != q.MinorEmpireIndex ||
                        p.PatronageNetLines == null || p.KnownEmpirePatronageStocks == null)
                        return false;
                    if (p.PartnerEmpireIndex.HasValue &&
                        (p.PartnerEmpireIndex.Value == q.Viewer ||
                         !FullyKnowsMajor(before, p.PartnerEmpireIndex.Value) ||
                         !FullyKnowsMajor(after, p.PartnerEmpireIndex.Value)))
                        return false;
                    if (p.MinorEmpireIndex.HasValue &&
                        (!KnowsMinor(before, p.MinorEmpireIndex.Value) || !KnowsMinor(after, p.MinorEmpireIndex.Value)))
                        return false;
                    var seenEmpires = new HashSet<int>();
                    for (int i = 0; i < p.KnownEmpirePatronageStocks.Count; i++)
                    {
                        var row = p.KnownEmpirePatronageStocks[i];
                        if (row == null || !seenEmpires.Add(row.EmpireIndex) ||
                            !KnownMajorInBoth(before, after, q.Viewer, row.EmpireIndex))
                            return false;
                        if (row.EmpireIndex != q.Viewer &&
                            (!row.PatronageStockExact.HasValue || row.PatronageStockExact.Value <= 0m))
                            return false;
                    }
                    return true;
                }

                default:
                    return SafeExtendedResponse(before, after, q, resp);
            }
        }
    }
}
