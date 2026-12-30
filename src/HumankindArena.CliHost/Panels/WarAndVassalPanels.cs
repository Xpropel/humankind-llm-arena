using System.Globalization;
using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    // =========================================================================
    // Batch 1 (P0-A) T7: render contracts added by T1-T6 without fabricating values.
    // Every helper below emits engine-real data only; unknown values are either omitted
    // or reported as `unknown`, never printed as a misleading 0.
    // =========================================================================

    private static bool IsKnownFullContactLivingPeer(DiplomacyCompleteState dip, MajorDiplomaticRelationDto? r)
    {
        if (r == null || r.OtherEmpireIndex < 0) return false;
        if (dip.GrievanceViewerEmpireIndex >= 0 && r.OtherEmpireIndex == dip.GrievanceViewerEmpireIndex) return false;
        if (r.IsFullyKnown != true || r.OtherIsAlive != true || DiplomaticViewerRules.PartialContact(r)) return false;
        if (string.Equals(r.DiplomaticState, "Unmet", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(r.Conflict?.EffectiveState, "Unmet", StringComparison.OrdinalIgnoreCase))
            return false;
        if (r.Conflict != null)
        {
            if (r.Conflict.PartnerEmpireIndex >= 0 && r.Conflict.PartnerEmpireIndex != r.OtherEmpireIndex)
                return false;
            if (dip.GrievanceViewerEmpireIndex >= 0 && r.Conflict.ViewerEmpireIndex >= 0 &&
                r.Conflict.ViewerEmpireIndex != dip.GrievanceViewerEmpireIndex)
                return false;
        }
        return true;
    }

    private static string FormatKnownEmpireShortLabel(
        Dictionary<int, MajorDiplomaticRelationDto> relByIndex,
        int empireIndex)
    {
        if (relByIndex.TryGetValue(empireIndex, out var r) && r != null)
        {
            if (!string.IsNullOrWhiteSpace(r.OtherFactionName))
            {
                string? cult = OfficialEnglishLocalization.ResolveOfficialTitle(r.OtherFactionName);
                if (!string.IsNullOrWhiteSpace(cult) && !string.Equals(cult, "Unknown", StringComparison.OrdinalIgnoreCase))
                    return $"E{empireIndex} ({cult})";
            }
            if (!string.IsNullOrWhiteSpace(r.OtherEmpireName))
            {
                string name = OfficialEnglishLocalization.ToPureEnglishName(r.OtherEmpireName, string.Empty);
                if (!string.IsNullOrWhiteSpace(name) && !string.Equals(name, "Unknown", StringComparison.OrdinalIgnoreCase))
                    return $"E{empireIndex} ({name})";
            }
        }
        return $"E{empireIndex}";
    }

    private static List<(int VassalIndex, int LiegeIndex)> CollectKnownThirdPartyVassalagePairs(
        DiplomacyCompleteState? dip,
        out Dictionary<int, MajorDiplomaticRelationDto> relByIndex)
    {
        var map = new Dictionary<int, MajorDiplomaticRelationDto>();
        relByIndex = map;
        if (dip?.MajorRelations == null || dip.MajorRelations.Count == 0)
            return new List<(int, int)>();

        int viewer = dip.GrievanceViewerEmpireIndex;
        foreach (var r in dip.MajorRelations)
        {
            if (r == null || r.OtherEmpireIndex < 0 || (viewer >= 0 && r.OtherEmpireIndex == viewer))
                continue;
            if (!map.ContainsKey(r.OtherEmpireIndex))
                map[r.OtherEmpireIndex] = r;
        }

        bool IsKnownLivingPeer(int empireIndex) =>
            empireIndex >= 0 &&
            (viewer < 0 || empireIndex != viewer) &&
            map.TryGetValue(empireIndex, out var target) &&
            target != null &&
            target.OtherIsAlive != false;

        var pairs = new HashSet<(int VassalIndex, int LiegeIndex)>();
        foreach (var r in dip.MajorRelations)
        {
            if (!IsKnownFullContactLivingPeer(dip, r) || r.Conflict == null) continue;
            int peer = r.OtherEmpireIndex;

            if (r.Conflict.KnownPartnerLiege is int liege && liege != peer && IsKnownLivingPeer(liege))
                pairs.Add((peer, liege));

            if (r.Conflict.KnownPartnerVassals != null)
            {
                foreach (int vId in r.Conflict.KnownPartnerVassals)
                {
                    if (vId != peer && IsKnownLivingPeer(vId))
                        pairs.Add((vId, peer));
                }
            }
        }

        return pairs.OrderBy(p => p.LiegeIndex).ThenBy(p => p.VassalIndex).ToList();
    }

    /// <summary>Own-empire liege/vassal graph line plus known third-party vassalage pairs, [] when none known.</summary>
    public static string FormatLiegeVassalStatusLine(DiplomacyCompleteState dip)
    {
        if (dip == null) return string.Empty;
        var vassals = dip.VassalEmpireIndices ?? new List<int>();
        bool hasLiege = dip.LiegeEmpireIndex >= 0;
        bool hasVassals = vassals.Count > 0;
        var thirdPartyPairs = CollectKnownThirdPartyVassalagePairs(dip, out var relByIndex);
        if (!hasLiege && !hasVassals && thirdPartyPairs.Count == 0)
        {
            bool hasLivingKnownMajor = dip.MajorRelations != null &&
                dip.MajorRelations.Any(r => r != null && r.OtherEmpireIndex >= 0 &&
                    (dip.GrievanceViewerEmpireIndex < 0 || r.OtherEmpireIndex != dip.GrievanceViewerEmpireIndex) &&
                    r.OtherIsAlive != false &&
                    !string.Equals(r.DiplomaticState, "Unmet", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(r.Conflict?.EffectiveState, "Unmet", StringComparison.OrdinalIgnoreCase));
            return hasLivingKnownMajor
                ? "- **Vassalage**: No active Liege/Vassal relationships among known living empires."
                : string.Empty;
        }

        string knownVassalageText = thirdPartyPairs.Count > 0
            ? string.Join("; ", thirdPartyPairs.Select(p =>
                $"{FormatKnownEmpireShortLabel(relByIndex, p.VassalIndex)} is Vassal of {FormatKnownEmpireShortLabel(relByIndex, p.LiegeIndex)}"))
            : string.Empty;

        if (!hasLiege && !hasVassals)
            return $"- **Known Vassalage**: {knownVassalageText}.";

        string liegePart = hasLiege
            ? $"You are a **vassal of Empire #{dip.LiegeEmpireIndex}**" +
              (dip.VassalTributePaidToLiegeExact.HasValue
                  ? $" (TributePaid=`{dip.VassalTributePaidToLiegeExact.Value.ToString("0.###", CultureInfo.InvariantCulture)} Money/t`)"
                  : string.Empty)
            : "You are sovereign (no liege)";
        string vassalPart = hasVassals
            ? $"; **Your vassals**: [{string.Join(", ", vassals.Select(v => $"#{v}"))}]" +
              (dip.LiegeTributeReceivedFromVassalsExact.HasValue
                  ? $" (TributeReceived=`+{dip.LiegeTributeReceivedFromVassalsExact.Value.ToString("0.###", CultureInfo.InvariantCulture)} Money/t`)"
                  : string.Empty)
            : string.Empty;
        string thirdPartyPart = knownVassalageText.Length > 0
            ? $" | **Known Vassalage**: {knownVassalageText}"
            : string.Empty;
        return $"- **Liege / Vassal Status**: {liegePart}{vassalPart}{thirdPartyPart}.";
    }

    /// <summary>Tags a major-relation header when the rival is the viewer's liege/vassal or part of a known third-party vassalage pair.</summary>
    public static string FormatLiegeVassalRelationTag(DiplomacyCompleteState? dip, int otherEmpireIndex)
    {
        if (dip == null || otherEmpireIndex < 0) return string.Empty;
        if (dip.LiegeEmpireIndex == otherEmpireIndex)
        {
            var liegeRel = dip.MajorRelations?.FirstOrDefault(r => r != null && r.OtherEmpireIndex == otherEmpireIndex);
            decimal? paid = liegeRel?.VassalTributeMoneyPerTurnExact ?? dip.VassalTributePaidToLiegeExact;
            string tributeTag = paid.HasValue
                ? $" (TributePaid=`{paid.Value.ToString("0.###", CultureInfo.InvariantCulture)} Money/t`)"
                : string.Empty;
            return $" **[YOUR LIEGE — you are their vassal{tributeTag}]**";
        }
        if (dip.VassalEmpireIndices != null && dip.VassalEmpireIndices.Contains(otherEmpireIndex))
        {
            var vassalRel = dip.MajorRelations?.FirstOrDefault(r => r != null && r.OtherEmpireIndex == otherEmpireIndex);
            decimal? received = vassalRel?.VassalTributeMoneyPerTurnExact
                ?? (dip.VassalEmpireIndices.Count == 1 ? dip.LiegeTributeReceivedFromVassalsExact : null);
            string tributeTag = received is decimal recv
                ? $" (TributeReceived=`+{recv.ToString("0.###", CultureInfo.InvariantCulture)} Money/t`)"
                : string.Empty;
            return $" **[YOUR VASSAL{tributeTag}]**";
        }

        var pairs = CollectKnownThirdPartyVassalagePairs(dip, out _);
        if (pairs.Count == 0) return string.Empty;

        var tags = new List<string>(2);
        var liegeIds = pairs.Where(p => p.VassalIndex == otherEmpireIndex)
            .Select(p => p.LiegeIndex).Distinct().OrderBy(x => x).ToList();
        if (liegeIds.Count > 0)
            tags.Add($"[Vassal of {string.Join(", ", liegeIds.Select(l => $"E{l}"))}]");

        var vassalIds = pairs.Where(p => p.LiegeIndex == otherEmpireIndex)
            .Select(p => p.VassalIndex).Distinct().OrderBy(x => x).ToList();
        if (vassalIds.Count > 0)
            tags.Add($"[Liege of {string.Join(", ", vassalIds.Select(v => $"E{v}"))}]");

        return tags.Count == 0 ? string.Empty : $" **{string.Join(" ", tags)}**";
    }

    // NumberOfWars is a separate player counter. One direct conflict can
    // involve another known empire through the native VassalToExternal state.
    public static string WarParticipation(EmpireCompleteHumanView view)
    {
        var dip=view.Diplomacy;
        if(!ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,17) ||
            dip?.MajorRelations==null || view.Meta==null ||
            dip.GrievanceViewerEmpireIndex>=0 && dip.GrievanceViewerEmpireIndex!=view.Meta.EmpireIndex)return "";
        var opponents=dip.MajorRelations.Where(r=>r!=null && r.OtherEmpireIndex!=view.Meta.EmpireIndex &&
            DiplomaticViewerRules.KnowsMajor(view.Meta,r.OtherEmpireIndex))
            .GroupBy(r=>r.OtherEmpireIndex).Where(x=>x.Count()==1).Select(x=>x.First())
            .Where(r=>r.IsAtWar==true && (r.Conflict==null || DiplomaticViewerRules.ConflictVisible(view.Meta,r)))
            .OrderBy(r=>r.OtherEmpireIndex).ToList();
        if(opponents.Count==0)return "";
        string Label(MajorDiplomaticRelationDto r)
        {
            string scope=IsLinkedConflict(r)?"linked by vassalage":r.WarScoreStatus=="Direct"?"direct":"scope unconfirmed";
            return $"E{r.OtherEmpireIndex} ({scope}, support yours {DiplomacyNumbers.Support(r.MyWarSupport)} / theirs {OtherSupport(r)})";
        }
        return $"- Game counter NumberOfWars={dip.NumberOfWars}. Known opponents with IsAtWar=True: "+
            string.Join(" | ",opponents.Select(Label))+". The participant list includes linked opponents.";
    }

    public static string ConflictLine(EmpireCompleteHumanView view, MajorDiplomaticRelationDto relation, bool detail, bool omitSurrenderGloss = false)
    {
        var data = relation.Conflict;
        if (data == null || !DiplomaticViewerRules.ConflictVisible(view.Meta,relation)) return "";
        var parts = new List<string>();
        if (!string.IsNullOrEmpty(data.EffectiveState) && data.EffectiveState!=relation.DiplomaticState)
            parts.Add("Effective state "+data.EffectiveState);
        if (data.OwnerIsLiege is bool isLiege &&
            (string.Equals(relation.DiplomaticState, "VassalToLiege", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(data.RelationState, "VassalToLiege", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(data.EffectiveState, "VassalToLiege", StringComparison.OrdinalIgnoreCase)))
            parts.Add(isLiege ? "VassalRole=`You=Liege`" : "VassalRole=`You=Vassal`");
        if (data.ExternalSubState is {Length:>0} via) parts.Add($"Linked state {via}");
        if (data.KnownPartnerLiege is int liege) parts.Add($"Their liege E{liege}");
        if (data.KnownPartnerVassals is {Count:>0} vassals)
            parts.Add("Their known vassals " + string.Join(", ",vassals.Select(i=>$"E{i}")));
        if (relation.IsAtWar==true && relation.WarFlags is {Length:>0} flags && flags!="None")
            parts.Add($"War flags {flags}");
        if (data.CrisisStatus is {Length:>0} status && status!="None")
        {
            parts.Add($"Crisis {status}");
            if (data.LastRefuserEmpireIndex is int refused) parts.Add($"Last refuser E{refused}");
            if (data.InternationalCrisisWinnerEmpireIndex is int winner) parts.Add($"Crisis winner E{winner}");
            if (data.HasStalled==true) parts.Add("You have stalled");
            if (string.Equals(status, "OnGoing", StringComparison.OrdinalIgnoreCase))
            {
                var ids = view.Diplomacy?.Demands == null
                    ? new List<string>()
                    : EnginePanelInspector.ViewerDemandRows(view, relation.OtherEmpireIndex)
                        .Select(d => "Demand#" + DemandIdentity.Label(d)).ToList();
                string link = ids.Count > 0 ? $" [rows: {string.Join(", ", ids)}]" : string.Empty;
                parts.Add($"Clearing{link}: AcceptDemands clears to None when no claims remain; WithdrawDemands clears to None only if no peer claim remains; RefuseDemands->DemandRefused (may keep lock); clears on native state change, not a fixed timer");
            }
        }
        if (data.MustAnswerEnforcedDemand==true) parts.Add("Your reply to an enforced demand is required");
        if (data.DemandSourcesRead==false) parts.Add("Demand list not verified");
        if (data.SurrenderSlotsRead==false) parts.Add("Negotiation data unavailable");
        if (LiveSocietyReadout.Current(view) && relation.IsAtWar==true)
            parts.AddRange(NegotiationLocks(view,relation,detail,omitSurrenderGloss: omitSurrenderGloss));
        if (detail)
        {
            foreach (var offer in new[] { data.Treaty, data.Agreement })
                if (offer?.Status is {Length:>0} outcome && outcome is not ("Proposed" or "Countered" or "None"))
                    parts.Add($"{offer.Category} proposed by E{offer.InitiatorEmpireIndex} on T{offer.TurnProposed} · {outcome}"+
                        (offer.TurnRefused is int turn ? $" on T{turn}" : ""));
            if (data.TurnWhenLastTreatyProposed is int last) parts.Add($"Last treaty proposed T{last}");
        }
        return parts.Count==0 ? "" : "  - "+string.Join(" | ",parts);
    }

    /// <summary>
    /// IL-proven gloss for <c>DiplomaticRelation.Synchronizer.ComputeTurnsBeforeOutOfMorale</c>:
    /// when <c>DeltaOverTime &gt;= 0</c>, the engine returns an unclamped AI-Brain heuristic
    /// (<c>Max(DeltaOverTime*5, 5) + Current + Instant</c>), NOT a turns-to-zero countdown.
    /// </summary>
    public static string FormatTurnsBeforeOutOfWarSupportGloss(
        float turnsValue,
        decimal? deltaOverTime,
        decimal? deltaInstant,
        decimal? maxWarSupport,
        string fallbackGloss)
    {
        if (!float.IsFinite(turnsValue)) return fallbackGloss;
        if (deltaOverTime.HasValue && deltaOverTime.Value >= 0m)
            return " (engine AI heuristic — not a countdown; over-time trend is >=0/t)";
        if (deltaInstant.HasValue && deltaInstant.Value > 0m &&
            maxWarSupport.HasValue && maxWarSupport.Value > 0m &&
            (double)turnsValue > (double)maxWarSupport.Value)
            return " (engine AI heuristic; unclamped)";
        return fallbackGloss;
    }

    /// <summary>Compact War Support tag for the [L2.9] relation line (max / trend / formal-war threshold / war-state).</summary>
    public static string FormatWarSupportCompactTag(MajorDiplomaticRelationDto r)
    {
        var parts = new List<string>();
        decimal? myOverTime = DiplomacyNumbers.Read(null, r.WarSupportDeltaOverTime, signed: true);
        decimal? myInstant = r.CurrentInstantMoraleDelta ?? DiplomacyNumbers.Read(null, r.WarSupportDeltaInstant, signed: true);
        decimal? myMax = r.WarSupportMaximum > 0f ? DiplomacyNumbers.Read(null, r.WarSupportMaximum, signed: false) : null;
        if (r.WarSupportMaximum > 0f)
            parts.Add($"YourMax=`{r.WarSupportMaximum.Value.ToString("R", CultureInfo.InvariantCulture)}`");
        if (r.WarSupportDeltaOverTime.HasValue && r.WarSupportDeltaOverTime != 0f)
            parts.Add($"YourWSTrend=`{r.WarSupportDeltaOverTime.Value.ToString("+0.0##;-0.0##;0.0", CultureInfo.InvariantCulture)}/t`");
        if (r.WarSupportThresholdToDeclareFormalWar.HasValue)
            parts.Add($"DeclareWarWS>=`{r.WarSupportThresholdToDeclareFormalWar.Value.ToString("R", CultureInfo.InvariantCulture)}`");
        if (r.IsAtWar == true)
        {
            if (r.WarStartingTurn >= 0) parts.Add($"AtWarSince=T{r.WarStartingTurn}");
            if (r.TurnsBeforeOutOfWarSupport is float myTurns && float.IsFinite(myTurns))
            {
                string gloss = FormatTurnsBeforeOutOfWarSupportGloss(
                    myTurns, myOverTime, myInstant, myMax, " (engine indicator)");
                parts.Add($"YourTurnsBeforeOutOfWarSupport=`{myTurns.ToString("R", CultureInfo.InvariantCulture)}`{gloss}");
            }
            if (r.TheirWarSupportKnown == true && !DiplomaticViewerRules.PartialContact(r))
            {
                if (r.TheirWarSupportDeltaOverTimeExact.HasValue && r.TheirWarSupportDeltaOverTimeExact.Value != 0m)
                    parts.Add($"TheirWSTrend=`{r.TheirWarSupportDeltaOverTimeExact.Value.ToString("+0.###;-0.###;0", CultureInfo.InvariantCulture)}/t`");
                if (r.TheirTurnsBeforeOutOfWarSupport is float theirTurns && float.IsFinite(theirTurns))
                {
                    string theirGloss = FormatTurnsBeforeOutOfWarSupportGloss(
                        theirTurns,
                        r.TheirWarSupportDeltaOverTimeExact,
                        r.TheirWarSupportDeltaInstantExact,
                        r.TheirWarSupportMaximumExact,
                        " (engine indicator)");
                    parts.Add($"TheirTurnsBeforeOutOfWarSupport=`{theirTurns.ToString("R", CultureInfo.InvariantCulture)}`{theirGloss}");
                }
            }
        }
        return parts.Count == 0 ? string.Empty : $", {string.Join(", ", parts)}";
    }

    /// <summary>
    /// Two-way War Support surface (max / trend / thresholds / war-state / current war score).
    /// `WarSupportThresholdToDeclareFormalWar` and `DeclareFormalWarMoralThreshold` are the same engine
    /// value, so only the former is rendered; `TurnsBeforeOutOfWarSupport` is only meaningful at war.
    /// </summary>
    public static string FormatWarSupportPanelDetail(MajorDiplomaticRelationDto r)
    {
        var parts = new List<string>();
        decimal? myOverTime = DiplomacyNumbers.Read(null, r.WarSupportDeltaOverTime, signed: true);
        decimal? myInstant = r.CurrentInstantMoraleDelta ?? DiplomacyNumbers.Read(null, r.WarSupportDeltaInstant, signed: true);
        decimal? myMax = r.WarSupportMaximum > 0f ? DiplomacyNumbers.Read(null, r.WarSupportMaximum, signed: false) : null;
        if (r.WarSupportMaximum > 0f)
        {
            parts.Add($"Max=`{r.WarSupportMaximum.Value.ToString("R", CultureInfo.InvariantCulture)}`");
            if (r.WarSupportDeltaOverTime.HasValue)
                parts.Add($"YourDeltaOverTime=`{r.WarSupportDeltaOverTime.Value.ToString("+0.0##;-0.0##;0.0", CultureInfo.InvariantCulture)}/t`");
            if (r.WarSupportDeltaInstant.HasValue)
                parts.Add($"YourDeltaInstant=`{r.WarSupportDeltaInstant.Value.ToString("+0.0##;-0.0##;0.0", CultureInfo.InvariantCulture)}`");
            if (r.WarSupportMultiplier.HasValue)
                parts.Add($"YourDeltaMultiplier=`x{r.WarSupportMultiplier.Value.ToString("R", CultureInfo.InvariantCulture)}`");
            if (r.CurrentInstantMoraleDelta is decimal instant && DiplomacyNumbers.Read(null, r.WarSupportDeltaInstant, true) != instant)
                parts.Add($"YourLiveDeltaInstant=`{instant.ToString("G29", CultureInfo.InvariantCulture)}`");
        }
        if (r.WarSupportThresholdToDeclareFormalWar.HasValue)
            parts.Add($"ThresholdToDeclareFormalWar=`{r.WarSupportThresholdToDeclareFormalWar.Value.ToString("R", CultureInfo.InvariantCulture)}`");
        if (r.DeclareSurpriseWarMoralThreshold.HasValue)
            parts.Add($"ThresholdToDeclareSurpriseWar=`{r.DeclareSurpriseWarMoralThreshold.Value.ToString("G29", CultureInfo.InvariantCulture)}`");
        if (!r.IsAtWar.HasValue) parts.Add("IsAtWar=`Unknown`");
        if (r.IsAtWar == true)
        {
            parts.Add("IsAtWar=`True`");
            if (r.WarStartingTurn >= 0) parts.Add($"WarStarted=T{r.WarStartingTurn}");
            if (r.WarInitiatorEmpireIndex >= 0) parts.Add($"Initiator=E{r.WarInitiatorEmpireIndex}");
            parts.Add($"CurrentWarScore=`{CurrentWarScore(r, true)}`");
            if (r.TurnsBeforeOutOfWarSupport is float myTurns && float.IsFinite(myTurns))
            {
                string gloss = FormatTurnsBeforeOutOfWarSupportGloss(
                    myTurns, myOverTime, myInstant, myMax, " (engine indicator, no projected exhaustion date)");
                parts.Add($"YourTurnsBeforeOutOfWarSupport=`{myTurns.ToString("R", CultureInfo.InvariantCulture)}`{gloss}");
            }
        }
        else if ((r.MySavedWarScoreFromPreviousConflictExact is decimal mySaved && mySaved > 0m) ||
                 (r.TheirSavedWarScoreFromPreviousConflictExact is decimal theirSaved && theirSaved > 0m))
        {
            static string SavedVal(decimal? v) => v.HasValue
                ? v.Value.ToString("G29", CultureInfo.InvariantCulture)
                : "unknown";
            parts.Add($"SavedWarScoreFromPreviousConflict=`yours={SavedVal(r.MySavedWarScoreFromPreviousConflictExact)}, theirs={SavedVal(r.TheirSavedWarScoreFromPreviousConflictExact)}`");
        }

        if (r.TheirWarSupportKnown == true && !DiplomaticViewerRules.PartialContact(r))
        {
            var oppParts = new List<string>(4);
            if (r.TheirWarSupportMaximumExact.HasValue && r.TheirWarSupportMaximumExact.Value > 0m)
                oppParts.Add($"Max=`{r.TheirWarSupportMaximumExact.Value.ToString("G29", CultureInfo.InvariantCulture)}`");
            if (r.TheirWarSupportDeltaOverTimeExact.HasValue)
                oppParts.Add($"DeltaOverTime=`{r.TheirWarSupportDeltaOverTimeExact.Value.ToString("+0.###;-0.###;0", CultureInfo.InvariantCulture)}/t`");
            if (r.TheirWarSupportDeltaInstantExact.HasValue)
                oppParts.Add($"DeltaInstant=`{r.TheirWarSupportDeltaInstantExact.Value.ToString("+0.###;-0.###;0", CultureInfo.InvariantCulture)}`");
            if (r.IsAtWar == true && r.TheirTurnsBeforeOutOfWarSupport is float theirTurns && float.IsFinite(theirTurns))
            {
                string theirGloss = FormatTurnsBeforeOutOfWarSupportGloss(
                    theirTurns,
                    r.TheirWarSupportDeltaOverTimeExact,
                    r.TheirWarSupportDeltaInstantExact,
                    r.TheirWarSupportMaximumExact,
                    " (engine indicator)");
                oppParts.Add($"TurnsBeforeOutOfWarSupport=`{theirTurns.ToString("R", CultureInfo.InvariantCulture)}`{theirGloss}");
            }
            if (oppParts.Count > 0)
                parts.Add($"Opponent: {string.Join(", ", oppParts)}");
        }

        return parts.Count == 0 ? string.Empty : $"- **Your War Support Detail**: {string.Join(", ", parts)}";
    }

    /// <summary>Compact inline late-game diplomatic exhaustion, cultural proximity &amp; log summary for one rival.</summary>
    public static string FormatDiplomacyLateTelemetryLine(EmpireCompleteHumanView view, MajorDiplomaticRelationDto r) =>
        r == null ? string.Empty : LateTelemetryInlineSummaries.FormatDiplomacyLateSummary(view, r.OtherEmpireIndex);

    /// <summary>Formats non-zero reputation badge deltas for a diplomatic action (MyBadgeDeltas / PartnerBadgeDeltas).</summary>
    public static string FormatDiplomaticActionBadgeDeltasTag(DiplomaticActionOptionDto? a)
    {
        if (a == null) return string.Empty;
        static string FormatList(List<DiplomaticBadgeDeltaDto>? deltas)
        {
            if (deltas == null || deltas.Count == 0) return string.Empty;
            var items = new List<string>(deltas.Count);
            foreach (var d in deltas)
            {
                if (d == null || d.Delta == 0 || string.IsNullOrWhiteSpace(d.BadgeName)) continue;
                string sign = d.Delta > 0
                    ? $"+{d.Delta.ToString(CultureInfo.InvariantCulture)}"
                    : d.Delta.ToString(CultureInfo.InvariantCulture);
                string after = d.AfterLevel.HasValue
                    ? $"->Lv{d.AfterLevel.Value.ToString(CultureInfo.InvariantCulture)}"
                    : string.Empty;
                items.Add($"{sign} {d.BadgeName}{after}");
            }
            return string.Join(", ", items);
        }

        var parts = new List<string>(2);
        string mine = FormatList(a.MyBadgeDeltas);
        if (mine.Length > 0) parts.Add($"MyBadges=`{mine}`");
        string partner = FormatList(a.PartnerBadgeDeltas);
        if (partner.Length > 0) parts.Add($"PartnerBadges=`{partner}`");
        return parts.Count == 0 ? string.Empty : string.Join(", ", parts);
    }

    /// <summary>Compact Pre-War Impact summary: known third-party relations, trade roads, abilities, Consulate agreements, nuclear permission, and surrender territory/submission terms.</summary>
    public static string FormatPreWarImpactLine(EmpireCompleteHumanView? view, MajorDiplomaticRelationDto? r)
    {
        if (view?.Meta == null || r == null || r.OtherEmpireIndex < 0 ||
            r.OtherEmpireIndex == view.Meta.EmpireIndex ||
            !DiplomaticViewerRules.KnowsMajor(view.Meta, r.OtherEmpireIndex))
            return string.Empty;

        int viewer = view.Meta.EmpireIndex;
        int peer = r.OtherEmpireIndex;
        var parts = new List<string>(6);

        // 1. Third-party diplomatic graph + Liege / Vassals (strictly FoW-gated on full contact + KnowsMajor)
        var conflict = r.Conflict;
        if (conflict != null &&
            DiplomaticViewerRules.ConflictVisible(view.Meta, r) &&
            r.IsFullyKnown != false &&
            !DiplomaticViewerRules.PartialContact(r) &&
            ReputationVisibility.FullContact(conflict.EffectiveState))
        {
            var allies = new List<string>();
            var wars = new List<string>();
            var otherLinks = new List<string>();
            int? knownLiege = conflict.KnownPartnerLiege is int lg && lg >= 0 && lg != peer &&
                DiplomaticViewerRules.KnowsMajor(view.Meta, lg) ? lg : null;
            var knownVassals = conflict.KnownPartnerVassals?
                .Where(v => v >= 0 && v != peer && DiplomaticViewerRules.KnowsMajor(view.Meta, v))
                .Distinct()
                .OrderBy(v => v)
                .ToList() ?? new List<int>();
            var vassalSet = new HashSet<int>(knownVassals);

            if (conflict.KnownThirdPartyRelations != null)
            {
                foreach (var tp in conflict.KnownThirdPartyRelations
                    .Where(x => x != null && x.ThirdPartyEmpireIndex >= 0 &&
                                x.ThirdPartyEmpireIndex != viewer &&
                                x.ThirdPartyEmpireIndex != peer &&
                                DiplomaticViewerRules.KnowsMajor(view.Meta, x.ThirdPartyEmpireIndex))
                    .OrderBy(x => x.ThirdPartyEmpireIndex))
                {
                    string eff = !string.IsNullOrWhiteSpace(tp.EffectiveState) ? tp.EffectiveState : tp.DiplomaticState;
                    if (string.Equals(eff, "Alliance", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(tp.DiplomaticState, "Alliance", StringComparison.OrdinalIgnoreCase))
                    {
                        allies.Add($"E{tp.ThirdPartyEmpireIndex}");
                    }
                    else if (string.Equals(eff, "War", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(tp.DiplomaticState, "War", StringComparison.OrdinalIgnoreCase))
                    {
                        wars.Add($"E{tp.ThirdPartyEmpireIndex}");
                    }
                    else if (knownLiege != tp.ThirdPartyEmpireIndex && !vassalSet.Contains(tp.ThirdPartyEmpireIndex))
                    {
                        string stateTag = !string.IsNullOrWhiteSpace(eff) ? eff : "Unknown";
                        otherLinks.Add($"E{tp.ThirdPartyEmpireIndex}:{stateTag}");
                    }
                }
            }

            var graphParts = new List<string>(5);
            if (allies.Count > 0) graphParts.Add($"Allies=[{string.Join(", ", allies)}]");
            if (wars.Count > 0) graphParts.Add($"Wars=[{string.Join(", ", wars)}]");
            if (knownLiege.HasValue) graphParts.Add($"Liege=E{knownLiege.Value}");
            if (knownVassals.Count > 0) graphParts.Add($"Vassals=[{string.Join(", ", knownVassals.Select(v => $"E{v}"))}]");
            if (otherLinks.Count > 0) graphParts.Add($"Other=[{string.Join(", ", otherLinks)}]");
            if (conflict.KnownThirdPartyRelations != null && graphParts.Count == 0)
                graphParts.Add("none known");
            if (graphParts.Count > 0)
                parts.Add($"Graph({string.Join(", ", graphParts)})");
        }

        // 2. Trade roads & current abilities from viewer's embassy
        var access = DiplomaticViewerRules.ReadViewerAccess(view.Meta, r);
        if (access != null)
        {
            if (access.OwnedTradeRoadsCount.HasValue)
                parts.Add($"TradeRoads=`{access.OwnedTradeRoadsCount.Value.ToString(CultureInfo.InvariantCulture)}`");
            if (!string.IsNullOrWhiteSpace(access.CurrentAbilities))
                parts.Add($"Abilities=`{access.CurrentAbilities}`");
        }

        // 3. Active Consulate agreements
        if (r.ConsulateAgreements is { Count: > 0 } &&
            (!LiveSocietyReadout.Current(view) ||
             ConsulateChoice.ScopedAgreements(view.Meta, r, view.Diplomacy?.ExpansionActive)))
        {
            var activeCons = r.ConsulateAgreements
                .Where(ca => ca != null && !string.IsNullOrWhiteSpace(ca.AgreementType) &&
                             (string.Equals(ca.State, "Accepted", StringComparison.OrdinalIgnoreCase) ||
                              string.Equals(ca.State, "Active", StringComparison.OrdinalIgnoreCase)))
                .Select(ca => ca.AgreementType)
                .ToList();
            if (activeCons.Count > 0)
                parts.Add($"ActiveConsulate=[{string.Join(", ", activeCons)}]");
        }

        // 4. Nuclear strike permission (directional: viewer -> peer) — only when nuclear capability or era is relevant
        if (r.CanLaunchNuclearStrike.HasValue && HasNuclearStrikeRelevance(view, r))
            parts.Add(r.CanLaunchNuclearStrike.Value
                ? "CanLaunchNuclearStrike=`True` (YOU diplomatically permitted to strike them)"
                : "CanLaunchNuclearStrike=`False` (YOU not diplomatically permitted to strike them)");

        // 5. FoW-safe surrender/vassalization territory counts, occupied city identity & viewer-safe SubmissionCostExact
        var surrenderParts = new List<string>(6);
        if (r.KnownPartnerCityTerritoryCount.HasValue)
            surrenderParts.Add($"KnownCityTerrs=`{r.KnownPartnerCityTerritoryCount.Value.ToString(CultureInfo.InvariantCulture)}`");
        if (r.KnownPartnerOccupiedCityTerritoryCount.HasValue)
            surrenderParts.Add($"KnownOccupiedCityTerrs=`{r.KnownPartnerOccupiedCityTerritoryCount.Value.ToString(CultureInfo.InvariantCulture)}`");
        var occupiedCityLabels = CollectKnownPartnerOccupiedCityLabels(view, r, viewer, peer);
        if (occupiedCityLabels.Count > 0)
            surrenderParts.Add($"OccupiedByOthers=[{string.Join(", ", occupiedCityLabels)}] (wartime holder/CityFlags.Captured only; permanent ownership transfer requires peace/surrender treaty or liberation)");
        if (r.KnownPartnerVassalCityTerritoryCount.HasValue)
            surrenderParts.Add($"KnownVassalCityTerrs=`{r.KnownPartnerVassalCityTerritoryCount.Value.ToString(CultureInfo.InvariantCulture)}`");
        if (r.SubmissionCostExact.HasValue)
        {
            surrenderParts.Add($"SubmissionCost=`{r.SubmissionCostExact.Value.ToString("G29", CultureInfo.InvariantCulture)}`");
        }
        else if (r.IsAtWar == true && !IsLinkedConflict(r))
        {
            bool hasForceSurrenderReady = r.AvailableActions != null && r.AvailableActions.Any(a =>
                a != null && a.IsAvailable &&
                a.Action.Equals("AllowToForceOtherToSurrender", StringComparison.OrdinalIgnoreCase));
            bool hasKnownTargetTerms =
                r.KnownPartnerCityTerritoryCount > 0 ||
                r.KnownPartnerOccupiedCityTerritoryCount > 0 ||
                r.KnownPartnerVassalCityTerritoryCount > 0 ||
                occupiedCityLabels.Count > 0 ||
                hasForceSurrenderReady;
            if (hasKnownTargetTerms)
            {
                string forceNote = hasForceSurrenderReady ? string.Empty : " [op=\"force\" not currently mounted until force-surrender unlocks]";
                surrenderParts.Add($"SubmissionCost=unavailable until draft opens (call surrender_terms(empireId={peer}, op=\"force\", submit=false) for exact engine quote; formula in rules/diplomacy){forceNote}");
            }
        }
        if (surrenderParts.Count > 0)
            parts.Add($"SurrenderTerms({string.Join(", ", surrenderParts)})");

        return parts.Count == 0 ? string.Empty : $"- **Pre-War Impact**: {string.Join(" | ", parts)}";
    }

    private static bool HasNuclearStrikeRelevance(EmpireCompleteHumanView view, MajorDiplomaticRelationDto r)
    {
        if (view.Military?.OwnSquadrons is { Count: > 0 }) return true;
        if (view.Military?.MissileSiloTileIndices is { Count: > 0 }) return true;
        if (view.Military?.ActiveNuclearStrikes is { Count: > 0 }) return true;
        if (r.ViewerAccess?.CurrentAbilities?.Contains("Nuclear", StringComparison.OrdinalIgnoreCase) == true) return true;
        if (view.WondersAndProjects?.NationalProjects?.Any(p =>
                p != null && p.Family?.Contains("Nuclear", StringComparison.OrdinalIgnoreCase) == true) == true)
            return true;
        if (view.WondersAndProjects?.NationalProjectDefinitions?.Any(d =>
                d != null && d.IsUnlocked == true &&
                d.Family?.Contains("Nuclear", StringComparison.OrdinalIgnoreCase) == true) == true)
            return true;
        if (view.Technology?.AllTechnologies?.Any(t =>
                t != null &&
                !string.Equals(t.State, "Locked", StringComparison.OrdinalIgnoreCase) &&
                ((t.DefinitionName?.Contains("Nuclear", StringComparison.OrdinalIgnoreCase) == true) ||
                 (t.LocalizedName?.Contains("Nuclear", StringComparison.OrdinalIgnoreCase) == true))) == true)
            return true;
        return false;
    }

    private static List<string> CollectKnownPartnerOccupiedCityLabels(
        EmpireCompleteHumanView view,
        MajorDiplomaticRelationDto r,
        int viewer,
        int peer)
    {
        var seenGuids = new HashSet<ulong>();
        var seenTerrs = new HashSet<int>();
        var items = new List<(int TerrIdx, ulong Guid, string Label)>();

        string ResolveDisplayName(string? rawName, int terrIdx)
        {
            if (!string.IsNullOrWhiteSpace(rawName))
                return MapIdentity.Name(rawName, "City");
            if (terrIdx >= 0 && view.Map?.ExploredTerritories != null)
            {
                var t = view.Map.ExploredTerritories.Find(x => x != null && x.TerritoryIndex == terrIdx);
                if (t != null)
                {
                    if (!string.IsNullOrWhiteSpace(t.SettlementName))
                        return MapIdentity.Name(t.SettlementName, "City");
                    if (!string.IsNullOrWhiteSpace(t.Name))
                        return MapIdentity.Name(t.Name, "City");
                }
            }
            return "City";
        }

        // Viewer-captured cities (CityFlags.Captured) originally belonging to peer (always in viewer's own roster;
        // Settlement.Empire is the wartime holder, NOT permanent peace/surrender treaty ownership).
        if (view.Settlements != null)
        {
            foreach (var s in view.Settlements)
            {
                if (s == null || !OccupationReading.Captured(s) || s.OriginalEmpireIndex != peer)
                    continue;
                if (s.SettlementGuid > 0UL && !seenGuids.Add(s.SettlementGuid)) continue;
                if (s.MainTerritoryIndex >= 0) seenTerrs.Add(s.MainTerritoryIndex);
                string name = ResolveDisplayName(s.Name, s.MainTerritoryIndex);
                string terrPart = s.MainTerritoryIndex >= 0
                    ? $"Terr#{s.MainTerritoryIndex.ToString(CultureInfo.InvariantCulture)}"
                    : "Terr#unknown";
                items.Add((s.MainTerritoryIndex, s.SettlementGuid, $"{name} ({terrPart}, held by YOU)"));
            }
        }

        // FoW-safe bridge-populated KnownPartnerOccupiedCities (defense-in-depth FoW gate at render layer).
        if (r.KnownPartnerOccupiedCities != null)
        {
            foreach (var oc in r.KnownPartnerOccupiedCities)
            {
                if (oc == null) continue;
                bool heldByViewer = oc.OccupierEmpireIndex == viewer;
                if (!heldByViewer)
                {
                    if (oc.TerritoryIndex < 0 || !SocietyVisibility.Explored(view, oc.TerritoryIndex))
                        continue;
                    if (!(oc.OccupierEmpireIndex is int occIdx) || occIdx < 0 ||
                        !DiplomaticViewerRules.KnowsMajor(view.Meta, occIdx))
                        continue;
                }
                ulong guid = oc.SettlementGuid is ulong sg ? sg : 0UL;
                if (guid > 0UL && seenGuids.Contains(guid)) continue;
                if (oc.TerritoryIndex >= 0 && seenTerrs.Contains(oc.TerritoryIndex)) continue;
                if (guid > 0UL) seenGuids.Add(guid);
                if (oc.TerritoryIndex >= 0) seenTerrs.Add(oc.TerritoryIndex);

                string occupierLabel = heldByViewer
                    ? "held by YOU"
                    : $"held by E{oc.OccupierEmpireIndex!.Value.ToString(CultureInfo.InvariantCulture)}";
                string name = ResolveDisplayName(oc.Name, oc.TerritoryIndex);
                string terrPart = oc.TerritoryIndex >= 0
                    ? $"Terr#{oc.TerritoryIndex.ToString(CultureInfo.InvariantCulture)}"
                    : "Terr#unknown";
                items.Add((oc.TerritoryIndex, guid, $"{name} ({terrPart}, {occupierLabel})"));
            }
        }

        return items
            .OrderBy(x => x.TerrIdx < 0 ? int.MaxValue : x.TerrIdx)
            .ThenBy(x => x.Guid)
            .ThenBy(x => x.Label, StringComparer.Ordinal)
            .Select(x => x.Label)
            .ToList();
    }

    /// <summary>Compound diplomatic action destination (T2 now fills these from L1; legacy empty/"Unknown" is hidden).</summary>
    public static string FormatDiplomaticActionDestinationTag(DiplomaticActionOptionDto a, bool compact = false)
    {
        var parts = new List<string>();
        static string Exact(decimal value)=>value.ToString("G29",CultureInfo.InvariantCulture);
        if (a.Action=="DeclareSurpriseWar" && a.OtherEmpiresLeverageGain is decimal gain && gain!=0)
            parts.Add($"Leverage change for each non-allied empire={Exact(gain)}");
        if (a.Action=="ProposeEndWarTreaty" && a.LocalWarScoreThatWillBeSaved is decimal local &&
            a.OtherWarScoreThatWillBeSaved is decimal peer)
            parts.Add($"White peace preview, retained war score (local={Exact(local)}, other={Exact(peer)})");
        if (string.Equals(a.Action, "ProposeEndWarTreaty", StringComparison.OrdinalIgnoreCase) &&
            DiplomacyNumbers.Read(a.InfluenceCostExact, a.InfluenceCost) is decimal ewInf && ewInf > 0m)
            parts.Add("InfCostBreakdown=unavailable (native scalar only; Bridge does not expose a modifier breakdown; may escalate across repeated proposals/cooldown — recheck after ProposalCooldownEnds)");
        bool conditional = a.Action is "ProposeAllianceTreaty" or "ProposeEndWarTreaty" or "ProposeEndCrisisTreaty"
            or "CounterTreaty" or "ProposeEconomicalAgreement" or "ProposeCulturalAgreement"
            or "ProposeInformationAgreement" or "ProposeMilitaryAgreement" or "CounterAgreement";
        string state = a.DestinationState?.Trim() ?? string.Empty;
        if (state.Length > 0 && !state.Equals("Unknown", StringComparison.OrdinalIgnoreCase))
            parts.Add(conditional ? $"StateIfSigned=`{state}`" : $"NextState=`{state}`");
        if (!compact)
        {
            string agreements = a.DestinationAgreements?.Trim() ?? string.Empty;
            if (!IsAgreementBreak(a.Action) && agreements.Length > 0 &&
                !agreements.Equals("Unknown", StringComparison.OrdinalIgnoreCase) &&
                !agreements.Split(',').All(seg => seg.Trim().Equals("Unknown", StringComparison.OrdinalIgnoreCase)))
                parts.Add(conditional ? $"AgreementsIfSigned=`{agreements}`" : $"NextAgreements=`{agreements}`");
        }
        if ((string.Equals(a.Action, "AcceptDemands", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(a.Action, "WithdrawDemands", StringComparison.OrdinalIgnoreCase)) &&
            DiplomacyNumbers.Read(a.MyWarSupportGainExact, a.MyWarSupportGain, signed: true) is decimal wsGain && wsGain != 0m)
            parts.Add("WS delta may be deferred or cleared on CrisisStatus reset (not guaranteed immediate in-frame or 1:1 net on next turn)");
        string badges = FormatDiplomaticActionBadgeDeltasTag(a);
        if (badges.Length > 0)
            parts.Add(badges);
        return parts.Count == 0 ? string.Empty : $", {string.Join(", ", parts)}";
    }
}
