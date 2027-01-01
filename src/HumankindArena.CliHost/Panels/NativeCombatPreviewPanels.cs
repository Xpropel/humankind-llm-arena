using System.Globalization;
using System.Text;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.CliHost;

public static partial class NativeCombatPreviewPanels
{
    private const string ReadOnlyFooter = "Read only. Native engine preview, no order sent.";

    private static string Num(decimal? value) =>
        value.HasValue ? value.Value.ToString("0.######", CultureInfo.InvariantCulture) : "unknown";

    private static string Signed(decimal? value) =>
        value.HasValue ? value.Value.ToString("+0.######;-0.######;0", CultureInfo.InvariantCulture) : "unknown";

    private static string IntVal(int? value) =>
        value.HasValue ? value.Value.ToString(CultureInfo.InvariantCulture) : "unknown";

    private static string UlongVal(ulong? value) =>
        value.HasValue ? value.Value.ToString(CultureInfo.InvariantCulture) : "unknown";

    private static string BoolVal(bool? value) =>
        value.HasValue ? (value.Value ? "true" : "false") : "unknown";

    private static string TextVal(string? value) =>
        string.IsNullOrWhiteSpace(value) ? "unknown" : CleanSingleLine(value);

    private static string FlagsVal(string? value) =>
        string.IsNullOrWhiteSpace(value) ? "unknown" : CleanSingleLine(value);

    private static string CleanSingleLine(string raw)
    {
        var sb = new StringBuilder(raw.Length);
        bool prevSpace = false;
        foreach (char c in raw)
        {
            if (c is '\r' or '\n' or '\t')
            {
                if (!prevSpace && sb.Length > 0)
                {
                    sb.Append(' ');
                    prevSpace = true;
                }
                continue;
            }
            if (char.IsControl(c)) continue;
            sb.Append(c);
            prevSpace = c == ' ';
        }
        return sb.ToString().Trim();
    }

    private static string CleanMarkupOrEmpty(string raw)
    {
        string cleaned = LateTelemetryInlineSummaries.CleanNativeMarkup(raw);
        return cleaned.Length == 0 ? "(empty)" : cleaned;
    }

    private static string CleanMultiLine(string raw)
    {
        string normalized = raw.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        var sb = new StringBuilder(normalized.Length);
        foreach (char c in normalized)
        {
            if (char.IsControl(c) && c != '\n' && c != '\t') continue;
            sb.Append(c);
        }
        return sb.ToString().TrimEnd();
    }

    private static string Header(string title, EmpireCompleteHumanView? view, NativeCombatQueryResponse? resp)
    {
        string seat = view?.Meta != null && view.Meta.EmpireIndex >= 0
            ? $"E{view.Meta.EmpireIndex}"
            : "E?";
        string turn = view?.Meta != null && view.Meta.Turn >= 0
            ? $"T{view.Meta.Turn}"
            : "T?";
        string frame = resp?.SandboxFrame.HasValue == true
            ? $"F{resp.SandboxFrame.Value.ToString(CultureInfo.InvariantCulture)}"
            : "F?";
        string timing=view?.Meta is {SandboxFrame:>=0} meta && resp?.SandboxFrame is int sample &&
            sample>=0 && sample!=meta.SandboxFrame
            ? $" | ViewFrame=F{meta.SandboxFrame} | PreviewFrame=F{sample}\nPlayer view and native preview are from different frames. Recheck current eligibility."
            : "";
        return $"## {title} | {seat} {turn} {frame}{timing}";
    }

    private static string FormatTile(EmpireCompleteHumanView? view, int tileIndex, int? column = null, int? row = null)
    {
        var meta = view?.Meta;
        if (meta != null && meta.WorldWidth > 0 && meta.WorldHeight > 0 &&
            tileIndex >= 0 && tileIndex < (long)meta.WorldWidth * meta.WorldHeight)
        {
            int c = tileIndex % meta.WorldWidth;
            int r = tileIndex / meta.WorldWidth;
            if ((column.HasValue || row.HasValue) &&
                (!column.HasValue || !row.HasValue || column.Value != c || row.Value != r))
                return $"tile={tileIndex} (unverified coordinates)";
            return $"({c},{r}) [tile={tileIndex}]";
        }
        return column.HasValue && row.HasValue
            ? $"({column.Value},{row.Value}) [tile={tileIndex}]"
            : $"tile={tileIndex}";
    }

    private static string FormatVerifiedTile(
        EmpireCompleteHumanView? view, int tileIndex, int? column, int? row, int expectedTerritory)
    {
        var meta = view?.Meta;
        if (meta == null || meta.WorldWidth <= 0 || meta.WorldHeight <= 0 ||
            tileIndex < 0 || tileIndex >= (long)meta.WorldWidth * meta.WorldHeight ||
            view?.Map?.HexTilesIncluded != true || view.Map.ExploredHexTiles == null)
            return $"tile={tileIndex} (unverified)";
        int c = tileIndex % meta.WorldWidth;
        int r = tileIndex / meta.WorldWidth;
        if ((column.HasValue || row.HasValue) &&
            (!column.HasValue || !row.HasValue || column.Value != c || row.Value != r))
            return $"tile={tileIndex} (unverified: coordinate mismatch)";
        var matches = view.Map.ExploredHexTiles.Where(h => h != null && h.TileIndex == tileIndex).Take(2).ToArray();
        if (matches.Length != 1)
            return $"tile={tileIndex} (unverified: sight mismatch)";
        var hex = matches[0];
        if (hex.VisibilityState != "LiveVisible" || hex.Column != c || hex.Row != r)
            return $"tile={tileIndex} (unverified: sight/coordinate mismatch)";
        if (expectedTerritory >= 0 && hex.TerritoryIndex != expectedTerritory)
            return $"tile={tileIndex} (unverified: territory mismatch)";
        return $"({c},{r}) [tile={tileIndex}]";
    }

    private static string FormatRange(RewardsRangePreviewDto? range) =>
        range == null ? "unknown" : $"{Num(range.MinExact)}–{Num(range.MaxExact)}";

    private static string FormatPopulationReward(PopulationRewardPreviewDto? pop)
    {
        if (pop == null) return "unknown";
        string dest = pop.DestinationSettlementGuid.HasValue
            ? $"destSettlementId={pop.DestinationSettlementGuid.Value}"
            : "destSettlementId=unknown";
        return $"{Num(pop.MinExact)}–{Num(pop.MaxExact)} ({dest})";
    }

    public static string Format(EmpireCompleteHumanView view, NativeCombatQueryResponse resp) =>
        FormatRead(view, resp, false);

    public static string FormatRead(EmpireCompleteHumanView view, NativeCombatQueryResponse resp, bool replyOnly)
    {
        if (resp == null || !resp.Succeeded)
            return EnginePanelInspector.SanitizePlayerText(FormatUnavailable(view, resp));

        string kind = resp.Selection?.Kind ?? string.Empty;
        if(!ConsistentLeechFlags(resp))return "Trade target preview unavailable. Refresh the current military panel.";
        if(CombatPreviewChecks.CurrentStealthLayer(view) &&
            (kind==CombatPreviewChecks.TerritoryStealthBreakdownKind ||
             kind==CombatPreviewChecks.TerritoryStealthKind &&
             !CombatPreviewChecks.SafeResponse(view,view,resp.Selection!,resp)))
            return "Territory detection tooltip unavailable.";
        string raw = kind switch
        {
            CombatPreviewChecks.RetreatKind when resp.Retreat != null =>
                FormatRetreat(view, resp, resp.Retreat),
            CombatPreviewChecks.InstantBattleKind when resp.InstantBattle != null =>
                FormatInstantBattle(view, resp, resp.InstantBattle),
            CombatPreviewChecks.JoinBattleKind when resp.JoinBattle != null =>
                FormatJoinBattle(view, resp, resp.JoinBattle, replyOnly),
            CombatPreviewChecks.SquadronPatrolKind when resp.SquadronPatrol != null =>
                FormatSquadronPatrol(view, resp, resp.SquadronPatrol),
            CombatPreviewChecks.UseAirportKind when resp.UseAirport != null =>
                FormatUseAirport(view, resp, resp.UseAirport),
            CombatPreviewChecks.RansackTargetsKind when resp.RansackTargets != null =>
                FormatRansackTargets(view, resp, resp.RansackTargets),
            CombatPreviewChecks.InfiltrationCandidatesKind when resp.InfiltrationCandidates != null =>
                FormatInfiltrationCandidates(view, resp, resp.InfiltrationCandidates),
            CombatPreviewChecks.InfiltrationEffectsKind when resp.InfiltrationEffects != null =>
                FormatInfiltrationEffects(view, resp, resp.InfiltrationEffects),
            CombatPreviewChecks.StealthRegenKind when resp.StealthRegen != null =>
                FormatStealthRegen(view, resp, resp.StealthRegen),
            CombatPreviewChecks.TerritoryStealthKind when resp.TerritoryStealth != null =>
                FormatTerritoryStealth(view, resp, resp.TerritoryStealth),
            CombatPreviewChecks.CutForestKind when resp.CutForest != null =>
                FormatCutForest(view, resp, resp.CutForest),
            CombatPreviewChecks.AntiAirKind when resp.AntiAir != null =>
                FormatAntiAir(view, resp, resp.AntiAir),
            CombatPreviewChecks.RansackTradeNodeKind when resp.RansackTradeNode != null =>
                FormatRansackTradeNode(view, resp, resp.RansackTradeNode),
            CombatPreviewChecks.StealTargetKind when resp.StealTarget != null =>
                FormatStealTarget(view, resp, resp.StealTarget, replyOnly),
            CombatPreviewChecks.LeechTargetsKind when resp.LeechTargets != null =>
                FormatLeechTargets(view, resp, resp.LeechTargets, replyOnly),
            CombatPreviewChecks.StealingTradeKind when resp.StealingTrade != null =>
                resp.StealingTrade.StealingTradeInfoIndex < 0
                    ? FormatStealingTrade(view, resp, resp.StealingTrade).Replace("- StealingTradeInfoIndex: `-1` | ", "- ", StringComparison.Ordinal)
                    : FormatStealingTrade(view, resp, resp.StealingTrade),
            CombatPreviewChecks.ManipulatedStatusKind when resp.ManipulatedStatus != null =>
                FormatManipulatedStatus(view, resp, resp.ManipulatedStatus),
            CombatPreviewChecks.TerritoryStealthBreakdownKind when resp.TerritoryStealthBreakdown != null =>
                FormatTerritoryStealthBreakdown(view, resp, resp.TerritoryStealthBreakdown),
            CombatPreviewChecks.NuclearReadinessKind when resp.NuclearReadiness != null =>
                FormatNuclearReadiness(view, resp, resp.NuclearReadiness, replyOnly),
            _ => FormatUnavailable(view, resp)
        };

        return EnginePanelInspector.SanitizePlayerText(raw);
    }

    private static string FormatUnavailable(EmpireCompleteHumanView? view, NativeCombatQueryResponse? resp)
    {
        var sb = new StringBuilder(256);
        sb.AppendLine(Header("Combat Preview Unavailable", view, resp));
        sb.AppendLine($"- Kind: `{TextVal(resp?.Selection?.Kind)}`");
        sb.AppendLine($"- RequestStatus: `{TextVal(resp?.RequestStatus)}`");
        string? antiAirDetail = FormatAntiAirUnavailableHint(view, resp);
        if (!string.IsNullOrEmpty(antiAirDetail))
            sb.AppendLine($"- Detail: {antiAirDetail}");
        sb.AppendLine(ReadOnlyFooter);
        return sb.ToString().TrimEnd();
    }

    private static string FormatRetreat(
        EmpireCompleteHumanView view, NativeCombatQueryResponse resp, BattleRetreatPreviewDto p)
    {
        var sb = new StringBuilder(256);
        sb.AppendLine(Header("Battle Retreat Preview", view, resp));
        sb.AppendLine($"- BattleGuid: `{p.BattleGuid}`");
        sb.AppendLine($"- CanRetreat: `{BoolVal(p.CanRetreat)}`");
        sb.AppendLine($"- FailureFlags: `{FlagsVal(p.FailureFlags)}`");
        sb.AppendLine(ReadOnlyFooter);
        return sb.ToString().TrimEnd();
    }

    private static string FormatInstantBattle(
        EmpireCompleteHumanView view, NativeCombatQueryResponse resp, InstantBattlePreviewDto p)
    {
        var sb = new StringBuilder(1024);
        sb.AppendLine(Header("Instant Battle Preview", view, resp));
        sb.AppendLine($"- BattleGuid: `{p.BattleGuid}` | BattleType: `{TextVal(p.BattleType)}`");
        sb.AppendLine($"- RequestSuccess: `{BoolVal(p.RequestSuccess)}` | Winner: `{TextVal(p.Winner)}` | TotalFortificationDamage: `{Num(p.TotalFortificationDamageExact)}`");
        AppendSimplifiedUnitGroup(sb, "Attacker Units", p.AttackerUnits);
        AppendSimplifiedUnitGroup(sb, "Defender Units", p.DefenderUnits);
        BattleCompleteState? matchedBattle = null;
        if (p.BattleGuid != 0UL && view?.Meta != null && view.Meta.EmpireIndex >= 0 && view.Military?.ActiveBattles != null)
        {
            var candidate = view.Military.ActiveBattles.FirstOrDefault(b => b != null && b.BattleGuid == p.BattleGuid);
            if (candidate != null && TacticalGuard.Participant(candidate, view.Meta.EmpireIndex))
                matchedBattle = candidate;
        }
        string explain = FormatInstantBattleExplainability(p, matchedBattle);
        if (explain.Length > 0)
            sb.AppendLine(explain);
        sb.AppendLine(ReadOnlyFooter);
        return sb.ToString().TrimEnd();
    }

    public static string FormatInstantBattleExplainability(
        InstantBattlePreviewDto p,
        BattleCompleteState? matchedBattle = null)
    {
        var sb = new StringBuilder(512);
        if (matchedBattle != null)
        {
            sb.AppendLine("- " + EnginePanelInspector.FormatBattleRoundCapNote(matchedBattle));
            string terrainHints = EnginePanelInspector.FormatOptionalBattleTileTerrainHints(matchedBattle);
            if (terrainHints.Length > 0)
                sb.AppendLine("- " + terrainHints);
        }
        else if (string.Equals(p.BattleType, "Ambush", StringComparison.OrdinalIgnoreCase))
        {
            sb.AppendLine("- " + EnginePanelInspector.FormatBattleRoundCapNote(null, isAmbushOverride: true));
        }

        sb.AppendLine("- Combat rules: simultaneous damage-before-death (SetIsInvincible; both sides resolve before death removes units); backstab = axial opposite-side step 2 + elevation check; Stealth (27) enemies check battle DetectionMap (not VisibilityMap).");

        bool anyRanged = HasUnitPredicate(p.AttackerUnits, u => u.IsRanged == true) ||
                         HasUnitPredicate(p.DefenderUnits, u => u.IsRanged == true);
        if (anyRanged)
        {
            bool anyBlocked = HasUnitPredicate(p.AttackerUnits, u => u.IsRanged == true && u.CanRetaliate == false) ||
                              HasUnitPredicate(p.DefenderUnits, u => u.IsRanged == true && u.CanRetaliate == false);
            string blockedTag = anyBlocked ? " (CanRetaliate=false reported on a ranged unit)" : string.Empty;
            sb.AppendLine($"- Ranged retaliation eligibility{blockedTag}: requires (1) ranged unit, (2) SpawnType==Maritime(1) or IsEmbarked on both sides (Ship x Ship/Embarked = true, Land x Land = false, Ship x Land = false), (3) detected & alive, (4) zero attack/ranged failure flags.");
        }

        decimal? worstGap = ComputeWorstStrengthGap(p.AttackerUnits, p.DefenderUnits);
        string tailNote = EnginePanelInspector.FormatSevereDisadvantageTailNote(worstGap);
        if (tailNote.Length > 0)
            sb.AppendLine($"- Preview strength gap (from reported unit strengths): {tailNote}");

        return sb.ToString().TrimEnd();
    }

    private static bool HasUnitPredicate(
        List<UnitSimplifiedPreviewDto>? units,
        Func<UnitSimplifiedPreviewDto, bool> predicate)
    {
        if (units == null) return false;
        for (int i = 0; i < units.Count; i++)
        {
            var u = units[i];
            if (u != null && predicate(u)) return true;
        }
        return false;
    }

    private static decimal? ComputeWorstStrengthGap(
        List<UnitSimplifiedPreviewDto>? attackers,
        List<UnitSimplifiedPreviewDto>? defenders)
    {
        decimal? minAtk = MinReportedStrength(attackers);
        decimal? maxAtk = MaxReportedStrength(attackers);
        decimal? minDef = MinReportedStrength(defenders);
        decimal? maxDef = MaxReportedStrength(defenders);
        if (!minAtk.HasValue || !maxAtk.HasValue || !minDef.HasValue || !maxDef.HasValue)
            return null;
        return Math.Min(minAtk.Value - maxDef.Value, minDef.Value - maxAtk.Value);
    }

    private static decimal? MinReportedStrength(List<UnitSimplifiedPreviewDto>? units)
    {
        if (units == null) return null;
        decimal? min = null;
        for (int i = 0; i < units.Count; i++)
        {
            if (units[i]?.CombatStrengthExact is decimal s)
                min = min.HasValue ? Math.Min(min.Value, s) : s;
        }
        return min;
    }

    private static decimal? MaxReportedStrength(List<UnitSimplifiedPreviewDto>? units)
    {
        if (units == null) return null;
        decimal? max = null;
        for (int i = 0; i < units.Count; i++)
        {
            if (units[i]?.CombatStrengthExact is decimal s)
                max = max.HasValue ? Math.Max(max.Value, s) : s;
        }
        return max;
    }

    private static void AppendSimplifiedUnitGroup(
        StringBuilder sb, string heading, List<UnitSimplifiedPreviewDto>? units)
    {
        if (units == null)
        {
            sb.AppendLine($"### {heading}: unknown");
            return;
        }
        sb.AppendLine($"### {heading} ({units.Count})");
        if (units.Count == 0)
        {
            sb.AppendLine("- None");
            return;
        }
        for (int i = 0; i < units.Count; i++)
        {
            var u = units[i];
            if (u == null)
            {
                sb.AppendLine($"- #{i + 1}: unknown");
                continue;
            }
            string idPart = u.UnitGuid.HasValue ? $" unitId=`{u.UnitGuid.Value}`" : string.Empty;
            sb.AppendLine(
                $"- #{i + 1}{idPart} | Str=`{Num(u.CombatStrengthExact)}`, Res=`{Num(u.DamageResistanceExact)}`, " +
                $"HealthRatio=`{Num(u.HealthRatioExact)}`, Range=`{Num(u.AttackRangeExact)}`, XP=`{Num(u.ExperienceToReceiveExact)}` | " +
                $"Ranged=`{BoolVal(u.IsRanged)}`, Fortification=`{BoolVal(u.IsFortification)}`, Water=`{BoolVal(u.IsOnWater)}`, " +
                $"CanRetaliate=`{BoolVal(u.CanRetaliate)}`, CanAttackUnits=`{BoolVal(u.CanAttackUnits)}`, CanAttackFortifications=`{BoolVal(u.CanAttackFortifications)}`");
        }
    }

    private static string FormatJoinBattle(
        EmpireCompleteHumanView view, NativeCombatQueryResponse resp, JoinBattlePreviewDto p, bool replyOnly)
    {
        var sb = new StringBuilder(384).AppendLine(Header("Join Battle Preview", view, resp));
        sb.AppendLine($"- BattleGuid: `{p.BattleGuid}` | ArmyGuid: `{p.ArmyGuid}`");
        sb.AppendLine($"- TargetTile: {FormatTile(view, p.TargetTileIndex)}");
        sb.AppendLine($"- CanJoin: `{BoolVal(p.CanJoin)}`");
        sb.AppendLine($"- FailureFlags: `{FlagsVal(p.FailureFlags)}`");
        sb.AppendLine("- CanJoin refers to the selected tile. DirectJoin (CanJoinHere) refers to the army's current tile. Neither confirms a route or participation.");
        var active = view?.Military?.ActiveBattles?.Where(b => b != null && !b.IsFinished && b.BattleGuid == p.BattleGuid).Take(2).ToArray();
        var rows = p.CanJoin.HasValue && view?.Meta != null && active is [var battle] ? battle.Reinforcements?
            .Where(r => r != null && r.OwnCandidate && r.EmpireIndex == view.Meta.EmpireIndex && r.ArmyGuid == p.ArmyGuid)
            .Take(2).ToArray() : null;
        if (rows is [var row])
        {
            bool same = row.IsVisibleToViewer && row.TileIndex >= 0 && row.TileIndex == p.TargetTileIndex;
            bool refusalShown = BattleReinforcementDtoExtensions.PublicJoinRefusal(row.DirectJoinFailure);
            if (p.CanJoin == true && (same || row.TileIndex < 0 && refusalShown) &&
                (row.CanJoin == false || row.CanJoinHere == false || refusalShown))
            {
                string refusal = refusalShown ? row.DirectJoinFailure!.Names[0] : "unknown";
                sb.AppendLine($"- Warning: Live battle snapshot disagrees for armyId=`{p.ArmyGuid}` (CanJoin=`{BoolVal(row.CanJoin)}`, CanJoinHere=`{BoolVal(row.CanJoinHere)}`, DirectJoinFailure=`{refusal}`) — " +
                    (same ? "" : "The original tile is unknown. The checks may refer to different positions. ") +
                    (replyOnly ? "refresh the panel. Reinforcement orders are unavailable in this reply."
                               : "refresh military/battle state before ordering reinforce/move_reinforce."));
            }
            else if (p.CanJoin == false && same && row.CanJoinHere == true)
            {
                string snapFrame = row.OrderCheckFrame.HasValue ? $"F{row.OrderCheckFrame.Value}" : "F?";
                string prevFrame = resp.SandboxFrame.HasValue ? $"F{resp.SandboxFrame.Value}" : "F?";
                sb.AppendLine($"- Reconciliation: Snapshot OrderCheck(ValidateOrderJoinBattle)=`True`@{snapFrame} vs Preview PositionCheck(RequestJoinBattleAvailability)=`False` (`{FlagsVal(p.FailureFlags)}`)@{prevFrame}. ValidateOrderJoinBattle can bypass position failure flags; this refusal applies at {prevFrame} only and does not backfill earlier frames. Joined remains unconfirmed until receipt verifies participation/loan.");
            }
        }
        return sb.AppendLine(ReadOnlyFooter).ToString().TrimEnd();
    }

    private static string FormatSquadronPatrol(
        EmpireCompleteHumanView view, NativeCombatQueryResponse resp, SquadronPatrolPreviewDto p)
    {
        var sb = new StringBuilder(512);
        sb.AppendLine(Header("Squadron Patrol Preview", view, resp));
        sb.AppendLine($"- SquadronGuid: `{p.SquadronGuid}`");
        if (p.Units == null)
        {
            sb.AppendLine("- Units: unknown");
        }
        else if (p.Units.Count == 0)
        {
            sb.AppendLine("- Units (0): none");
        }
        else
        {
            sb.AppendLine($"### Units ({p.Units.Count})");
            for (int i = 0; i < p.Units.Count; i++)
            {
                var u = p.Units[i];
                if (u == null)
                {
                    sb.AppendLine($"- #{i + 1}: unknown");
                    continue;
                }
                sb.AppendLine($"- unitId=`{u.UnitGuid}` | CanPatrol=`{BoolVal(u.CanPatrol)}` | FailureFlags=`{FlagsVal(u.FailureFlags)}`");
            }
        }
        sb.AppendLine(ReadOnlyFooter);
        return sb.ToString().TrimEnd();
    }

    private static string FormatUseAirport(
        EmpireCompleteHumanView view, NativeCombatQueryResponse resp, UseAirportPreviewDto p)
    {
        var sb = new StringBuilder(384);
        sb.AppendLine(Header("Use Airport Preview", view, resp));
        sb.AppendLine($"- ArmyGuid: `{p.ArmyGuid}`");
        sb.AppendLine($"- Departure: {FormatTile(view, p.DepartureTileIndex)}");
        sb.AppendLine($"- Arrival: {FormatTile(view, p.ArrivalTileIndex)}");
        sb.AppendLine($"- IsArrivalAirport: `{BoolVal(p.IsArrivalAirport)}` | CanUse: `{BoolVal(p.CanUse)}`");
        sb.AppendLine($"- DepartureFailureFlags: `{FlagsVal(p.DepartureFailureFlags)}`");
        string arrFlags = p.IsArrivalAirport == false && p.ArrivalFailureFlags == null
            ? "not evaluated (IsArrivalAirport=false)"
            : FlagsVal(p.ArrivalFailureFlags);
        sb.AppendLine($"- ArrivalFailureFlags: `{arrFlags}`");
        sb.AppendLine(ReadOnlyFooter);
        return sb.ToString().TrimEnd();
    }

    private static string FormatRansackTargets(
        EmpireCompleteHumanView view, NativeCombatQueryResponse resp, RansackTargetsPreviewDto p)
    {
        var sb = new StringBuilder(1024);
        sb.AppendLine(Header("Ransack Targets Preview", view, resp));
        sb.AppendLine($"- ArmyGuid: `{p.ArmyGuid}` | TerritoryIndex: `{p.TerritoryIndex}`");
        if (p.Targets == null)
        {
            sb.AppendLine("- Visible Targets: unknown");
        }
        else if (p.Targets.Count == 0)
        {
            sb.AppendLine("- Visible Targets (0): none");
        }
        else
        {
            sb.AppendLine($"### Visible Targets ({p.Targets.Count})");
            for (int i = 0; i < p.Targets.Count; i++)
            {
                var t = p.Targets[i];
                if (t == null)
                {
                    sb.AppendLine($"- #{i + 1}: unknown");
                    continue;
                }
                string owner = t.TargetEmpireIndex.HasValue
                    ? $"E{t.TargetEmpireIndex.Value}"
                    : "unknown";
                sb.AppendLine(
                    $"- {FormatTile(view, t.TileIndex, t.Column, t.Row)} | TargetEmpire=`{owner}` | " +
                    $"TargetType=`{TextVal(t.TargetType)}` | District=`{TextVal(t.DistrictDefinitionName)}` | " +
                    $"AdminCenter=`{BoolVal(t.IsAdministrativeCenter)}` | InitialDuration=`{IntVal(t.InitialDuration)}` | " +
                    $"HealthRatio=`{Num(t.HealthRatioExact)}` | ExtraHealthRatio=`{(t.ExtraHealthRatioExact is decimal eh && eh >= 0m ? Num(eh) : "n/a")}` | " +
                    $"AffectedTradeRoutes=`{IntVal(t.AffectedTradeRouteCount)}` | FailureFlags=`{FlagsVal(t.FailureFlags)}`");
                sb.AppendLine(
                    $"  Rewards: Food=`{FormatRange(t.FoodRewards)}`, Science=`{FormatRange(t.ScienceRewards)}`, " +
                    $"Money=`{FormatRange(t.MoneyRewards)}`, Fame=`{FormatRange(t.FameRewards)}`, " +
                    $"Influence=`{FormatRange(t.InfluenceRewards)}`, Population=`{FormatPopulationReward(t.PopulationReward)}` | " +
                    $"WarSupportDelta: Initiator=`{Signed(t.DiplomaticMoralGainForInitiatorExact)}`, " +
                    $"Target=`{Signed(t.DiplomaticMoralGainForTargetExact)}`");
            }
        }
        sb.AppendLine(ReadOnlyFooter);
        return sb.ToString().TrimEnd();
    }

    private static string FormatInfiltrationCandidates(
        EmpireCompleteHumanView view, NativeCombatQueryResponse resp, InfiltrationCandidatesPreviewDto p)
    {
        var sb = new StringBuilder(768);
        sb.AppendLine(Header("Infiltration Candidates Preview", view, resp));
        sb.AppendLine($"- ArmyGuid: `{p.ArmyGuid}` | TargetTerritoryIndex: `{p.TargetTerritoryIndex}`");
        if (p.Actions == null)
        {
            sb.AppendLine("- Actions: unknown");
        }
        else if (p.Actions.Count == 0)
        {
            sb.AppendLine("- Actions (0): none");
        }
        else
        {
            sb.AppendLine($"### Actions ({p.Actions.Count})");
            for (int i = 0; i < p.Actions.Count; i++)
            {
                var a = p.Actions[i];
                if (a == null)
                {
                    sb.AppendLine($"- #{i + 1}: unknown");
                    continue;
                }
                if (a.CandidateTiles == null)
                {
                    sb.AppendLine($"- `{TextVal(a.ActionType)}`: unknown");
                }
                else if (a.CandidateTiles.Count == 0)
                {
                    sb.AppendLine($"- `{TextVal(a.ActionType)}` (0): none");
                }
                else
                {
                    string tiles = string.Join(", ",
                        a.CandidateTiles.Select(t => t == null ? "unknown" : FormatTile(view, t.TileIndex, t.Column, t.Row)));
                    sb.AppendLine($"- `{TextVal(a.ActionType)}` ({a.CandidateTiles.Count}): {tiles}");
                }
            }
        }
        sb.AppendLine(ReadOnlyFooter);
        return sb.ToString().TrimEnd();
    }

    private static string FormatInfiltrationEffects(
        EmpireCompleteHumanView view, NativeCombatQueryResponse resp, InfiltrationEffectsPreviewDto p)
    {
        var sb = new StringBuilder(512);
        sb.AppendLine(Header("Infiltration Effects Preview", view, resp));
        bool isActive = p.InfiltrationInfoIndex.HasValue ||
            (resp.Selection != null && !resp.Selection.TileIndex.HasValue && string.IsNullOrEmpty(resp.Selection.InfiltrationType));
        string mode = isActive ? "active" : "preview";
        string indexPart = p.InfiltrationInfoIndex.HasValue ? $" | InfiltrationInfoIndex: `{p.InfiltrationInfoIndex.Value}`" : string.Empty;
        sb.AppendLine($"- Mode: `{mode}`{indexPart}");
        sb.AppendLine($"- InfiltrationType: `{TextVal(p.InfiltrationType)}`");
        string unitDisplay = p.UnitGuid.HasValue
            ? p.UnitGuid.Value.ToString(CultureInfo.InvariantCulture)
            : (isActive ? "unknown" : "unspecified");
        sb.AppendLine($"- ArmyGuid: `{UlongVal(p.ArmyGuid)}` | UnitGuid: `{unitDisplay}`");
        string tileDisplay = p.TileIndex.HasValue ? FormatTile(view, p.TileIndex.Value) : "unknown";
        sb.AppendLine($"- Tile: {tileDisplay}");
        sb.AppendLine("### Effects");
        if (p.Effects == null)
        {
            sb.AppendLine("- unknown");
        }
        else if (string.IsNullOrWhiteSpace(p.Effects))
        {
            sb.AppendLine("- (empty)");
        }
        else
        {
            string cleaned = CleanMultiLine(p.Effects);
            foreach (string line in cleaned.Split('\n'))
            {
                if (line.Length == 0)
                {
                    sb.AppendLine(string.Empty);
                    continue;
                }
                string cleanLine = LateTelemetryInlineSummaries.CleanNativeMarkup(line);
                if (cleanLine.Length > 0)
                    sb.AppendLine($"  {cleanLine}");
            }
        }
        sb.AppendLine(ReadOnlyFooter);
        return sb.ToString().TrimEnd();
    }

    private static string FormatStealthRegen(
        EmpireCompleteHumanView view, NativeCombatQueryResponse resp, StealthRegenPreviewDto p)
    {
        var sb = new StringBuilder(512);
        sb.AppendLine(Header("Stealth Regen Breakdown", view, resp));
        sb.AppendLine($"- ArmyGuid: `{p.ArmyGuid}`");
        if (p.Lines == null)
        {
            sb.AppendLine("- Breakdown Lines: unknown");
        }
        else if (p.Lines.Count == 0)
        {
            sb.AppendLine("- Breakdown Lines (0): none");
        }
        else
        {
            sb.AppendLine($"### Breakdown Lines ({p.Lines.Count})");
            for (int i = 0; i < p.Lines.Count; i++)
            {
                var row = p.Lines[i];
                if (row == null)
                {
                    sb.AppendLine($"- #{i + 1}: unknown");
                    continue;
                }
                string label = row.Line == null
                    ? "unknown"
                    : (string.IsNullOrWhiteSpace(row.Line) ? "(empty)" : CleanMarkupOrEmpty(row.Line));
                sb.AppendLine($"- `{Signed(row.GainExact)}` | BaseValue=`{TextVal(row.BaseValue)}` | {label}");
            }
        }
        sb.AppendLine(ReadOnlyFooter);
        return sb.ToString().TrimEnd();
    }

    private static string FormatTerritoryStealth(
        EmpireCompleteHumanView view, NativeCombatQueryResponse resp, TerritoryStealthPreviewDto p)
    {
        var sb = new StringBuilder(512);
        sb.AppendLine(Header("Territory Stealth Detection", view, resp));
        sb.AppendLine($"- TerritoryIndex: `{p.TerritoryIndex}`");
        if(CombatPreviewChecks.CurrentStealthLayer(view))
        {
            sb.AppendLine($"- Your detection (UI): {CleanMarkupOrEmpty(p.EmpireDetectionDisplay)}");
            sb.AppendLine($"- Hostile detection (UI): {CleanMarkupOrEmpty(p.HostileDetectionDisplay)}");
            if(p.HostileDetectionKnownEmpireIndex is int provider)
                sb.AppendLine($"- Hostile detection provided by E{provider}");
            foreach(var entry in p.KnownEmpireDetections)
                sb.AppendLine($"- E{entry.EmpireIndex} detection (UI): {CleanMarkupOrEmpty(entry.DetectionDisplay)}");
            sb.AppendLine(ReadOnlyFooter);
            return sb.ToString().TrimEnd();
        }
        sb.AppendLine($"- EmpireDetection: `{Num(p.EmpireDetectionExact)}`");
        string hostileEmp = p.HostileDetectionKnownEmpireIndex.HasValue
            ? $"E{p.HostileDetectionKnownEmpireIndex.Value}"
            : "unknown";
        sb.AppendLine($"- HostileDetection: `{Num(p.HostileDetectionExact)}` | HostileDetectionKnownEmpire: `{hostileEmp}`");
        if (p.KnownEmpireDetections == null)
        {
            sb.AppendLine("- Known Empire Detections: unknown");
        }
        else if (p.KnownEmpireDetections.Count == 0)
        {
            sb.AppendLine("- Known Empire Detections (0): none");
        }
        else
        {
            sb.AppendLine($"### Known Empire Detections ({p.KnownEmpireDetections.Count})");
            for (int i = 0; i < p.KnownEmpireDetections.Count; i++)
            {
                var row = p.KnownEmpireDetections[i];
                if (row == null)
                {
                    sb.AppendLine($"- #{i + 1}: unknown");
                    continue;
                }
                sb.AppendLine($"- E{row.EmpireIndex}: Detection=`{Num(row.DetectionExact)}`");
            }
        }
        sb.AppendLine(ReadOnlyFooter);
        return sb.ToString().TrimEnd();
    }

    private static string FormatCutForest(
        EmpireCompleteHumanView view, NativeCombatQueryResponse resp, CutForestPreviewDto p)
    {
        var sb = new StringBuilder(768);
        sb.AppendLine(Header("Cut Forest Preview", view, resp));
        sb.AppendLine($"- ArmyGuid: `{p.ArmyGuid}` | ArmyFailureFlags: `{FlagsVal(p.ArmyFailureFlags)}`");
        if (p.Targets == null)
        {
            sb.AppendLine("- Visible Targets: unknown");
        }
        else if (p.Targets.Count == 0)
        {
            sb.AppendLine("- Visible Targets (0): none");
        }
        else
        {
            sb.AppendLine($"### Visible Targets ({p.Targets.Count})");
            for (int i = 0; i < p.Targets.Count; i++)
            {
                var t = p.Targets[i];
                if (t == null)
                {
                    sb.AppendLine($"- #{i + 1}: unknown");
                    continue;
                }
                string head = $"- {FormatTile(view, t.TileIndex, t.Column, t.Row)} | CanCut=`{BoolVal(t.CanCut)}` | FailureFlags=`{FlagsVal(t.FailureFlags)}`";
                bool hasEvaluatedDetails = t.CanCut == true ||
                    t.Duration.HasValue || t.ProductionGainExact.HasValue || t.RecipientSettlementGuid.HasValue ||
                    t.SiegePointNetExact.HasValue || t.RecipientSiegeGuid.HasValue || t.PollutionGainExact.HasValue ||
                    t.DestinationTerrainType != null;
                if (hasEvaluatedDetails)
                {
                    sb.AppendLine(head);
                    sb.AppendLine(
                        $"  Duration=`{IntVal(t.Duration)}`, ProductionGain=`{Num(t.ProductionGainExact)}`, " +
                        $"RecipientSettlementGuid=`{UlongVal(t.RecipientSettlementGuid)}`, " +
                        $"SiegePointNet=`{Num(t.SiegePointNetExact)}`, RecipientSiegeGuid=`{UlongVal(t.RecipientSiegeGuid)}`, " +
                        $"PollutionGain=`{Num(t.PollutionGainExact)}`, DestinationTerrain=`{TextVal(t.DestinationTerrainType)}`");
                }
                else
                {
                    sb.AppendLine(head);
                }
            }
        }
        sb.AppendLine(ReadOnlyFooter);
        return sb.ToString().TrimEnd();
    }
}
