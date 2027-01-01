using System.Globalization;
using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    private static string OperationNumber(float? value) =>
        value is float n && float.IsFinite(n) ? n.ToString("0.###", CultureInfo.InvariantCulture) : "Unknown";

    private static string SignedOperationNumber(float value) =>
        value.ToString("+0.###;-0.###;0", CultureInfo.InvariantCulture);

    private static readonly string[] FieldOperationActions =
    [
        "artillery_strike", "air_strike", "missile_strike", "nuclear_strike",
        "watch_city", "manipulate_city", "exploit_district", "disrupt_district",
        "track_army", "disorganize_army", "create_army_decoy"
    ];

    private static readonly string[] BombardActionKeys =
    [
        "artillery_strike", "air_strike", "missile_strike", "nuclear_strike"
    ];

    // Non-action specialist tags that qualify a unit for the military/operations summary.
    private static readonly HashSet<string> SpecialOperationalAbilityTags = new(StringComparer.Ordinal)
    {
        "Interceptor", "MultiBombard", "Stealth", "NeverRevealed", "Agent", "Diplomat",
        "CollectIntel", "InfluenceMinor", "RansackerBoost", "AircraftCarrier", "ScreeningShip", "Settler"
    };

    // Broadened combat/movement native ability tags rendered faithfully when present on a unit
    // without qualifying ordinary frontline units as field-operation specialists.
    private static readonly HashSet<string> CombatRelevantAbilityTags = new(StringComparer.Ordinal)
    {
        "CanBreach", "FortificationBypass", "Scout", "Hover", "SiegeSpawnable",
        "CannotRetaliate", "CannotAttack", "CannotRetreat", "ZoneOfControlInescapable",
        "Seafaring", "CoastalVessel", "Immobile", "Fervor", "Light"
    };

    private static IReadOnlyList<string>? ResolveUnitAbilityTags(UnitCompleteState u, IReadOnlyCollection<string>? availableArmyUnitTags = null)
    {
        if (u.OwnAbilityTags != null)
            return u.OwnAbilityTags;
        if (availableArmyUnitTags == null || availableArmyUnitTags.Count == 0)
            return null;
        var everyUnit = new List<string>();
        foreach (string entry in availableArmyUnitTags)
        {
            if (string.IsNullOrWhiteSpace(entry)) continue;
            const string suffix = ":EveryUnit";
            if (entry.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) && entry.Length > suffix.Length)
                everyUnit.Add(entry[..^suffix.Length].Trim());
        }
        return everyUnit.Count > 0 ? everyUnit : null;
    }

    private static bool HasAbilityTag(IReadOnlyList<string>? tags, string tag) =>
        tags != null && tags.Contains(tag, StringComparer.Ordinal);

    // IL-verified (AgentAncillary.GetInfiltrationActionRangeFor + ArmyActionHelper.FillInfiltrationActionFailuresPerUnit):
    // HackingRadius is used ONLY by TrackArmy / DisorganizeArmy (and Agent specialists), never regular Riflemen/Tanks.
    private static bool IsHackingCapable(UnitCompleteState u) =>
        FieldOperationRules.TagMatches(u, "track_army") ||
        FieldOperationRules.TagMatches(u, "disorganize_army") ||
        HasAbilityTag(u.OwnAbilityTags, "Agent");

    // IL-verified (ArmyActionHelper.FillBombardFailuresPerUnit + SquadronActionHelper.FillAirStrike/MissileStrikeFailuresPerUnit):
    // Only Artillery, MultiBombard, AirStrike, Interceptor, MissileStrike, or NuclearStrike (or air squadron flight units) can bombard.
    private static bool IsBombardCapable(UnitCompleteState u) =>
        !string.IsNullOrWhiteSpace(u.Operations?.FlightState) ||
        BombardActionKeys.Any(action => FieldOperationRules.TagMatches(u, action)) ||
        HasAbilityTag(u.OwnAbilityTags, "MultiBombard") ||
        HasAbilityTag(u.OwnAbilityTags, "Interceptor");

    // IL-verified (StealingTradeAncillary.GetStealingTradeFailureFlags):
    // Diplomat and Civilian units cannot steal trade; standard combat units carry baseline StealTradePower=1.
    private static bool IsNoteworthyStealTradePower(UnitCompleteState u, float? value) =>
        value is float stp && float.IsFinite(stp) && stp > 0f && Math.Abs(stp - 1f) > 0.0005f &&
        !HasAbilityTag(u.OwnAbilityTags, "Diplomat") &&
        !HasAbilityTag(u.OwnAbilityTags, "Civilian");

    private static bool HasSpecialOperation(UnitCompleteState u)
    {
        if (FieldOperationActions.Any(action => FieldOperationRules.TagMatches(u, action)))
            return true;
        if (u.OwnAbilityTags != null && u.OwnAbilityTags.Any(SpecialOperationalAbilityTags.Contains))
            return true;
        var op = u.Operations;
        if (op == null) return false;
        return !string.IsNullOrWhiteSpace(op.FlightState) ||
               op.StrikeRadius > 0f ||
               (op.BombardPerTurn > 0f && IsBombardCapable(u)) ||
               (op.HackingRadius > 0f && IsHackingCapable(u));
    }

    public static string FormatCombatAbilityTags(UnitCompleteState u, IReadOnlyCollection<string>? availableArmyUnitTags = null)
    {
        var resolvedTags = ResolveUnitAbilityTags(u, availableArmyUnitTags);
        if (resolvedTags == null || resolvedTags.Count == 0)
            return string.Empty;
        var text = new List<string>();
        foreach (string tag in resolvedTags)
        {
            if ((SpecialOperationalAbilityTags.Contains(tag) || CombatRelevantAbilityTags.Contains(tag)) &&
                !text.Contains(tag, StringComparer.Ordinal))
            {
                text.Add(tag);
            }
        }
        return string.Join(", ", text);
    }

    public static string UnitOperations(UnitCompleteState u, IReadOnlyCollection<string>? availableArmyUnitTags = null)
    {
        var resolvedTags = ResolveUnitAbilityTags(u, availableArmyUnitTags);
        var text = new List<string>();
        if (resolvedTags != null)
        {
            foreach (string key in FieldOperationActions)
            {
                string actionTag = FieldOperationRules.Tag(key);
                if (!string.IsNullOrEmpty(actionTag) && HasAbilityTag(resolvedTags, actionTag))
                    text.Add(key == "create_army_decoy" ? "decoy" : key);
            }
            foreach (string tag in resolvedTags)
            {
                if ((SpecialOperationalAbilityTags.Contains(tag) || CombatRelevantAbilityTags.Contains(tag)) &&
                    !text.Contains(tag, StringComparer.Ordinal))
                {
                    text.Add(tag);
                }
            }
        }
        string tags = resolvedTags == null ? "Unknown" : text.Count == 0 ? "No special operation listed" : string.Join(", ", text);
        var op = u.Operations;
        var result = new StringBuilder($"Abilities=[{tags}]");
        if (!string.IsNullOrWhiteSpace(op?.FlightState)) result.Append($", Flight={op.FlightState}");
        bool canBombard = IsBombardCapable(u);
        bool hasBlastRadius = op?.StrikeRadius > 0f;
        bool hasBombard = canBombard && op?.BombardPerTurn > 0f;
        if (hasBlastRadius)
        {
            result.Append($", Radius={OperationNumber(op!.StrikeRadius)}");
            if (canBombard && op.BombardPerTurn.HasValue)
                result.Append($", CapacityPerTurn={OperationNumber(op.BombardPerTurn)}");
        }
        else if (hasBombard)
        {
            // IL-verified: Artillery bombardment range is Unit.AttackRange (StrikeRadius is 0 on artillery).
            if (u.AttackRange > 0f)
                result.Append($", BombardRange={OperationNumber(u.AttackRange)}");
            result.Append($", CapacityPerTurn={OperationNumber(op!.BombardPerTurn)}");
        }
        if (op?.HackingRadius > 0f && IsHackingCapable(u))
            result.Append($", HackingRadius={OperationNumber(op.HackingRadius)}");
        if (canBombard && u.OwnCondition is { } uCond)
        {
            if (uCond.BombardCenterStrengthBonus is float bc && float.IsFinite(bc) && bc != 0f)
                result.Append($", BombardCenterBonus={SignedOperationNumber(bc)}");
            if (uCond.BombardSplashStrengthBonus is float bs && float.IsFinite(bs) && bs != 0f)
                result.Append($", BombardSplashBonus={SignedOperationNumber(bs)}");
        }
        if (op?.HealthRegen != null) result.Append($", HPRegen={OperationNumber(op.HealthRegen)}");
        return result.ToString();
    }

    internal static int CountPatrollingUnits(SquadronCompleteState? squadron) =>
        squadron?.Units != null ? squadron.Units.Count(u => u != null && u.IsPatrolling == true) : 0;

    internal static bool IsMissileSquadron(SquadronCompleteState? squadron) =>
        squadron != null &&
        (string.Equals(squadron.OwnSquadronType?.Trim(), "Missile", StringComparison.OrdinalIgnoreCase) ||
         (squadron.Units?.Any(u => u != null &&
             ((u.OwnAbilityTags?.Contains("MissileStrike") == true) ||
              (u.DefinitionName?.Contains("Missile", StringComparison.OrdinalIgnoreCase) == true))) == true) ||
         (squadron.LeaderUnitDefinitionName?.Contains("Missile", StringComparison.OrdinalIgnoreCase) == true));

    internal static (int TotalUnits, int Patrolling, int NonPatrolling, int MissileSquadrons) ComputeAirUnitBreakdown(IEnumerable<SquadronCompleteState>? squadrons)
    {
        if (squadrons == null) return (0, 0, 0, 0);
        int total = 0, patrolling = 0, missileSquadrons = 0;
        foreach (var sq in squadrons)
        {
            if (sq == null) continue;
            int observed = sq.Units != null ? sq.Units.Count(u => u != null) : 0;
            int declared = sq.UnitCount > 0 ? sq.UnitCount : 0;
            int sqTotal = Math.Max(declared, observed);
            total += sqTotal;
            patrolling += CountPatrollingUnits(sq);
            if (IsMissileSquadron(sq)) missileSquadrons++;
        }
        return (total, patrolling, Math.Max(0, total - patrolling), missileSquadrons);
    }

    internal static string FormatAirUnitBreakdown(IEnumerable<SquadronCompleteState>? squadrons, bool withBackticks = false)
    {
        var list = squadrons?.Where(sq => sq != null).ToList();
        var (total, patrolling, nonPatrolling, missileSquadrons) = ComputeAirUnitBreakdown(list);
        int observedTotal = 0;
        bool incomplete = false;
        bool hasUnknownCount = false;
        if (list != null)
        {
            foreach (var sq in list)
            {
                bool unitsMissing = sq.Units == null;
                int observed = !unitsMissing ? sq.Units!.Count(u => u != null) : 0;
                observedTotal += observed;
                if (sq.UnitCount < 0)
                {
                    hasUnknownCount = true;
                    incomplete = true;
                }
                else if (unitsMissing || sq.UnitCount > observed)
                {
                    incomplete = true;
                }
            }
        }
        string totalText = hasUnknownCount && total == 0 ? "unknown" : (hasUnknownCount ? $">={total}" : total.ToString(CultureInfo.InvariantCulture));
        string incompleteNote = incomplete
            ? (hasUnknownCount
                ? (observedTotal > 0 ? $", Observed={observedTotal} (incomplete, unknown total)" : ", unknown total")
                : $", Observed={observedTotal}/{total} (incomplete)")
            : string.Empty;
        string missileNote = missileSquadrons > 0 ? $", MissileSquadrons={missileSquadrons}" : string.Empty;
        if (incomplete)
            return withBackticks
                ? $"TotalAirUnits=`{totalText}` (ObservedPatrolling=`{patrolling}`{incompleteNote}{missileNote})"
                : $"TotalAirUnits={totalText} (ObservedPatrolling={patrolling}{incompleteNote}{missileNote})";
        return withBackticks
            ? $"TotalAirUnits=`{total}` (Patrolling=`{patrolling}`, NonPatrolling=`{nonPatrolling}`{missileNote})"
            : $"TotalAirUnits={total} (Patrolling={patrolling}, NonPatrolling={nonPatrolling}{missileNote})";
    }

    internal static string FormatSquadronStateWithPatrol(SquadronCompleteState squadron)
    {
        string state = string.IsNullOrWhiteSpace(squadron.SquadronState) ? "Unknown" : squadron.SquadronState;
        int patrolCount = CountPatrollingUnits(squadron);
        if (patrolCount <= 0) return state;
        int observedCount = squadron.Units != null ? squadron.Units.Count(u => u != null) : 0;
        int declaredTotal = squadron.UnitCount > 0 ? squadron.UnitCount : 0;
        bool isIdle = string.Equals(state, "Idle", StringComparison.OrdinalIgnoreCase);
        if (declaredTotal > observedCount)
        {
            return isIdle
                ? $"Patrolling ({patrolCount} observed patrolling/{declaredTotal} total; {observedCount}/{declaredTotal} observed, incomplete)"
                : $"Patrolling ({patrolCount} observed patrolling/{declaredTotal} total; {observedCount}/{declaredTotal} observed, incomplete; engineState={state})";
        }
        int totalUnits = observedCount > 0
            ? observedCount
            : (declaredTotal > 0 ? declaredTotal : patrolCount);
        int idleCount = Math.Max(0, totalUnits - patrolCount);
        if (idleCount == 0)
            return isIdle
                ? $"Patrolling ({patrolCount}/{totalUnits})"
                : $"Patrolling ({patrolCount}/{totalUnits}; engineState={state})";
        return isIdle
            ? $"Partial CAP ({patrolCount}/{totalUnits} patrolling, {idleCount} idle)"
            : $"Partial CAP ({patrolCount}/{totalUnits} patrolling, {idleCount} idle; engineState={state})";
    }

    private static string RenderAirOperations(EmpireCompleteHumanView view, string? token)
    {
        var mil = view.Military;
        int seat = view.Meta.EmpireIndex;
        var list = mil.OwnSquadrons.Where(s => s.OwnerEmpireIndex == seat && seat >= 0 && s.SquadronGuid != 0).ToList();
        var (_, totalPatrollingAirframes, _, _) = ComputeAirUnitBreakdown(list);
        var sb = new StringBuilder(list.Count > 0
            ? $"## Own air force | E{seat} T{view.Meta.Turn} | OwnSquadrons={list.Count}, {FormatAirUnitBreakdown(list)}, TotalPatrollingAirframes={totalPatrollingAirframes}\n"
            : $"## Own air force | E{seat} T{view.Meta.Turn}\n");
        if (token != null)
        {
            if (!ulong.TryParse(token, out ulong id) || FieldOperationRules.Squadron(view,id) is not { } sq)
                return "No matching own squadron. Use an ID from the military air panel.";
            list = [sq];
        }
        if (list.Count > 0)
            sb.AppendLine("Strikes require LiveVisible at order time. `actions:squadron:<id>` can list units and tiles separately. A menu pass does not confirm a pair.");
        if (token == null) AppendAirSiteSummaryAndProduction(sb, view);
        if (list.Count == 0) sb.AppendLine("No own squadron reported.");
        bool compactMultiSquadron = token == null && list.Count >= 2;
        foreach (var s in list)
        {
            string carrier = s.OwnCarrierArmyGuid is ulong cid && FieldOperationRules.Army(view,cid)?.TileIndex == s.TileIndex
                ? $" | Carrier armyId={cid}" : "";
            string status = s.OwnRosterVerified != true || s.Units == null || s.Units.Count != s.UnitCount ? "Roster incomplete" :
                s.IsLockedByAirStrike==true || s.IsLockedByBattle==true ? "Busy" :
                s.IsLockedByAirStrike==null || s.IsLockedByBattle==null ? "Lock state unknown" : "Roster verified";
            sb.AppendLine($"### squadronId={s.SquadronGuid} @ ({s.Column},{s.Row}) | {FormatSquadronStateWithPatrol(s)} | {status}{carrier}");
            if (compactMultiSquadron)
            {
                var summary = new List<string>(11);
                if (s.OwnRosterVerified == true)
                {
                    string hp = s.HealthRatio is >= 0 and <= 1 ? $"{s.HealthRatio * 100:0.###}%" : "unknown";
                    summary.Add($"HP={hp}");
                    if (!string.IsNullOrWhiteSpace(s.LeaderUnitDefinitionName) &&
                        (s.Units == null || s.Units.Count == 0 ||
                         !string.Equals(s.LeaderUnitDefinitionName, s.Units[0]?.DefinitionName, StringComparison.OrdinalIgnoreCase)))
                    {
                        summary.Add($"Leader={OfficialEnglishLocalization.FormatDefinitionLabel(null, s.LeaderUnitDefinitionName)}");
                    }
                }
                summary.Add($"Units={s.UnitCount}");
                summary.Add($"Move={ViewerUnitFacts.Measure(s.MovementRatioExact * 100m, s.MovementRatio * 100f)}%");
                if (s.IsLockedByBattle != false)
                    summary.Add($"LockedByBattle={s.IsLockedByBattle?.ToString() ?? "Unknown"}");
                if (s.IsLockedByAirStrike != false)
                    summary.Add($"LockedByAirStrike={s.IsLockedByAirStrike?.ToString() ?? "Unknown"}");
                summary.Add($"Str={ViewerUnitFacts.Measure(s.CombatStrengthExact, s.CombatStrength)}");
                summary.Add($"Range={OperationNumber(s.AttackRange)}");
                summary.Add($"Upkeep={ViewerUnitFacts.Measure(s.UpkeepExact, s.Upkeep)}");
                summary.Add($"Regen={OperationNumber(s.OwnHealthRegen)}");
                summary.Add($"Detection={OperationNumber(s.OwnStealthDetection)}");
                string ordersPart = string.Empty;
                if (s.OwnRosterVerified == true && s.Units != null && s.Units.Count == s.UnitCount)
                {
                    var ops = new List<string>(4);
                    if (FormationRoster.AirDisbandSource(view, s.SquadronGuid) != null) ops.Add("disband");
                    foreach (string op in new[] { "air_strike", "missile_strike", "nuclear_strike" })
                        if (s.Units.Any(u => u.UnitGuid != 0 && FieldOperationRules.TagMatches(u, op))) ops.Add(op);
                    if (ops.Count > 0)
                        ordersPart = $" | Orders: {string.Join(", ", ops)}";
                }
                sb.AppendLine(string.Join(", ", summary) + ordersPart);
                if (s.OwnRosterVerified == true && s.IsInvisible == true)
                    sb.AppendLine("Own concealment flag=True. Other factions' sight is unknown.");
            }
            else
            {
                if (s.OwnRosterVerified==true)
                {
                    string leader=string.IsNullOrWhiteSpace(s.LeaderUnitDefinitionName)?"unknown":
                        OfficialEnglishLocalization.FormatDefinitionLabel(null,s.LeaderUnitDefinitionName);
                    string hp=s.HealthRatio is >=0 and <=1?$"{s.HealthRatio*100:0.###}%":"unknown";
                    sb.AppendLine($"Formation HP={hp} | Leader type={leader}");
                    if(s.IsInvisible is bool cloaked)
                        sb.AppendLine($"Own concealment flag={cloaked}. Other factions' sight is unknown.");
                }
                sb.AppendLine($"Units={s.UnitCount}, SquadronMovement={ViewerUnitFacts.Measure(s.MovementRatioExact*100m,s.MovementRatio*100f)}%, LockedByBattle={s.IsLockedByBattle}, LockedByAirStrike={s.IsLockedByAirStrike}, " +
                    $"Strength={ViewerUnitFacts.Measure(s.CombatStrengthExact,s.CombatStrength)}, Range={OperationNumber(s.AttackRange)}, Upkeep={ViewerUnitFacts.Measure(s.UpkeepExact,s.Upkeep)}, " +
                    $"Regen={OperationNumber(s.OwnHealthRegen)}, Detection={OperationNumber(s.OwnStealthDetection)}");
                if (s.OwnRosterVerified==true && s.Units != null && s.Units.Count==s.UnitCount)
                {
                    if (token != null)
                    {
                        if (FormationRoster.AirDisbandSource(view,s.SquadronGuid) is {} source)
                            sb.AppendLine($"air_command op=disband squadronId={source.Formation} · Select one or more unitId values "+
                                $"from [{string.Join(", ",source.Units)}] in units. List every ID to remove all members. Omit coordinates.");
                        foreach (string op in new[]{"air_strike","missile_strike","nuclear_strike"})
                        {
                            var ids=s.Units.Where(u=>u.UnitGuid!=0 && FieldOperationRules.TagMatches(u,op)).Select(u=>u.UnitGuid).ToList();
                            if (ids.Count==0)continue;
                            string format=op=="air_strike"?"one or more comma-separated IDs":"exactly one ID per selection";
                            string selector=$"bombard:{op}:{s.SquadronGuid}:<unitId>:<x>:<y>";
                            sb.AppendLine($"{op} · {format}, never a count. Matching unitId values [{string.Join(", ",ids)}]. "+
                                (op=="nuclear_strike"?$"{selector} estimates effects. nuclear:{s.SquadronGuid}:<x>,<y> checks readiness. Both require LiveVisible.":$"Preview selector {selector}.")+" Wait for the roster to refresh after each mission.");
                        }
                    }
                    else
                    {
                        var ops = new List<string>(4);
                        if (FormationRoster.AirDisbandSource(view, s.SquadronGuid) != null) ops.Add("disband");
                        foreach (string op in new[] { "air_strike", "missile_strike", "nuclear_strike" })
                            if (s.Units.Any(u => u.UnitGuid != 0 && FieldOperationRules.TagMatches(u, op))) ops.Add(op);
                        if (ops.Count > 0)
                            sb.AppendLine($"Orders: {string.Join(", ", ops)} — inspect `squadron:{s.SquadronGuid}` for templates (preview: `bombard:<op>:{s.SquadronGuid}:<unitId>:<x>:<y>`).");
                    }
                }
            }
            AppendGroupedSquadronUnits(sb, s, compact: compactMultiSquadron);
        }
        if (list.Count != 0)
        {
            sb.AppendLine("`air_command(squadronId, units)`: `patrol`(enabled=true|false), `split`, `merge`(targetSquadronId, x, y), `air_strike`, `missile_strike`, `nuclear_strike`, `disband`; `fly_to` moves full squadron (100% Movement for fly_to/split/merge).");
            sb.AppendLine("Patrol rule (native engine): `patrol(enabled=false)` zeroes MovementRatio=0 for this turn (blocking same-turn fly_to/air_strike/split/merge); patrolling units at 100% Movement can execute fly_to/split/merge/air_strike DIRECTLY without calling patrol=false first.");
            sb.AppendLine("Strike tags show capability only. See `squadron:<squadronId>` for templates or `bombard:<op>:<squadronId>:<unitIds>:<x>:<y>` for estimates (`air_strike`|`missile_strike`|`nuclear_strike`).");
        }
        return sb.ToString().TrimEnd();
    }

    private static string FormatSpecialistCondition(UnitCompleteState u, OwnArmyConditionDto? armyCondition = null)
    {
        if (u.OwnCondition is not { } state) return string.Empty;
        bool showStealth = state.StealthMax > 0 || state.HasPlacedDecoyThisTurn;
        bool showSteal = IsNoteworthyStealTradePower(u, state.StealTradePower);
        if (showStealth)
        {
            string replenishPart = armyCondition?.TurnsToReplenishStealth is int tr && tr >= 0 && tr < int.MaxValue
                ? $", TurnsToReplenish={tr}t"
                : string.Empty;
            string stealPart = showSteal ? $", StealTradePower={OperationNumber(state.StealTradePower)}" : "";
            return $"Stealth={OperationNumber(state.StealthValue)}/{OperationNumber(state.StealthMax)}, " +
                   $"Regen={OperationNumber(state.StealthRegen)}{replenishPart}, PlacedDecoy={state.HasPlacedDecoyThisTurn}{stealPart}";
        }
        return showSteal ? $"StealTradePower={OperationNumber(state.StealTradePower)}" : string.Empty;
    }

    private static void AppendRansackResults(StringBuilder sb,EmpireCompleteHumanView view)
    {
        var rows=view.Military.CompletedRansacks;
        if (rows==null)return;
        foreach (var entry in rows.Where(r=>FieldIdentity.OwnRansackResult(view,r))
            .GroupBy(r=>(r.ArmyGuid,r.TileIndex,r.TurnCompleted)).Where(g=>g.Count()==1))
        {
            var r=entry.Single();
            string Value(decimal? n)=>n?.ToString("G29",CultureInfo.InvariantCulture)??"unknown";
            sb.AppendLine($"- Your ransack completed T{r.TurnCompleted} at ({r.Column},{r.Row}) · {r.TargetType} · " +
                $"Received Money={Value(r.MoneyRewardReceivedExact)}, Food={Value(r.FoodRewardReceivedExact)}, " +
                $"Science={Value(r.ScienceRewardReceivedExact)}, Fame={Value(r.FameRewardReceivedExact)}, " +
                $"Influence={Value(r.InfluenceRewardReceivedExact)}, Population={Value(r.PopulationRewardReceivedExact)}.");
        }
    }

    private static string RenderFieldOperations(EmpireCompleteHumanView view, bool replyOnly = false)
    {
        int seat = view.Meta.EmpireIndex;
        var mil = view.Military;
        var sb = new StringBuilder($"## Own field operations | E{seat} T{view.Meta.Turn}\n");
        int found = 0;
        int omittedStandardArmies = 0;
        foreach (var a in mil.OwnArmies.Where(a => a.OwnerEmpireIndex == seat && seat >= 0))
        {
            var special = a.Units.Where(HasSpecialOperation).ToList();
            bool hasStealthPool = a.StealthMax is float sm && float.IsFinite(sm) && sm > 0f && !V065RenderFacts.IsEngineSentinel(sm);
            if (special.Count == 0 && !FieldOperationRules.HasAgent(a) && !hasStealthPool)
            {
                omittedStandardArmies++;
                continue;
            }
            ++found;
            string lockTag = a.IsLocked == true && a.OwnCondition?.IsLockedByBattle == true
                ? (IsPinnedInThirdPartyBattleArena(view, a) ? PinnedThirdPartyBattleArenaLabel : "Locked (InBattle)")
                : $"Locked={a.IsLocked}, InBattle={a.ViewerBattleSlot >= 0}";
            sb.AppendLine($"### armyId={a.ArmyGuid} @ ({a.Column},{a.Row}) | {lockTag}");
            string armyReplenishPart = a.OwnCondition?.TurnsToReplenishStealth is int armyTr && armyTr >= 0 && armyTr < int.MaxValue
                ? $", TurnsToReplenish={armyTr}t"
                : string.Empty;
            if (special.Count == 0)
            {
                sb.AppendLine($"- Army specialist state: IntelGatherer={a.IsIntelGatherer}, HasDiplomat={a.HasDiplomat}, Stealth={OperationNumber(a.StealthValue)}/{OperationNumber(a.StealthMax)}{armyReplenishPart} (inspect `army_actions:{a.ArmyGuid}`)");
            }
            var grouped = new List<(string DefName, string Movement, string Range, string Ops, string Cond, List<UnitCompleteState> Units)>();
            var groupLookup = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var u in special)
            {
                string defName = u.DefinitionName ?? string.Empty;
                string movement = FormatUnitMovement(a, u);
                string range = OperationNumber(u.AttackRange);
                string ops = UnitOperations(u, a.AvailableUnitTags);
                string cond = FormatSpecialistCondition(u, a.OwnCondition);
                string profileKey = $"{defName}\x1F{movement}\x1F{range}\x1F{ops}\x1F{cond}";
                if (groupLookup.TryGetValue(profileKey, out int idx))
                {
                    grouped[idx].Units.Add(u);
                }
                else
                {
                    groupLookup[profileKey] = grouped.Count;
                    grouped.Add((defName, movement, range, ops, cond, new List<UnitCompleteState> { u }));
                }
            }
            foreach (var g in grouped)
            {
                if (g.Units.Count == 1)
                {
                    var u = g.Units[0];
                    sb.AppendLine($"- unitId={u.UnitGuid} {g.DefName} | Movement={g.Movement}, Range={g.Range}, {g.Ops}");
                }
                else
                {
                    string ids = string.Join(", ", g.Units.Select(x => x.UnitGuid?.ToString(CultureInfo.InvariantCulture) ?? "?"));
                    sb.AppendLine($"- {g.Units.Count}x {g.DefName} (unitIds: {ids}) | Movement={g.Movement}, Range={g.Range}, {g.Ops}");
                }
                if (g.Cond.Length > 0)
                    sb.AppendLine("  " + g.Cond);
            }
            if (special.Count > 0 && hasStealthPool && armyReplenishPart.Length > 0 &&
                !grouped.Any(g => g.Cond.Contains("TurnsToReplenish=", StringComparison.Ordinal)))
            {
                sb.AppendLine($"- Army stealth state: Stealth={OperationNumber(a.StealthValue)}/{OperationNumber(a.StealthMax)}{armyReplenishPart}");
            }
        }
        if (found == 0) sb.AppendLine("No own field specialist reported.");
        if (omittedStandardArmies > 0)
            sb.AppendLine($"- Omitted {omittedStandardArmies} standard combat {(omittedStandardArmies == 1 ? "army" : "armies")} with no special field operations; inspect via `military/<armyId>` or `army_actions:<armyId>`.");
        static string FormatFieldTimer(int? remaining, int? total = null)
        {
            if (!remaining.HasValue || remaining.Value < 0)
                return "unknown";
            string remText = remaining.Value == int.MaxValue ? "permanent" : remaining.Value.ToString(CultureInfo.InvariantCulture);
            if (!total.HasValue || total.Value < 0)
                return remText;
            string totText = total.Value == int.MaxValue ? "permanent" : total.Value.ToString(CultureInfo.InvariantCulture);
            return $"{remText}/{totText}";
        }
        foreach (var i in mil.ActiveInfiltrations.Where(i => i.ArmyEmpireIndex == seat && ActionAvailabilityEvaluator.IsAllocatedInfiltration(i)))
        {
            string setupProgress = FormatFieldTimer(i.InfiltrationTurnsRemaining, i.InfiltrationTurnsTotal);
            string effectProgress = FormatFieldTimer(i.EffectTurnsRemaining, i.EffectTurnsTotal);
            string gainsInline = FormatInfiltrationGainsInline(i);
            sb.AppendLine($"- armyId={i.ArmyGuid} {i.InfiltrationType} @ ({i.Column},{i.Row}) | SetupLeft={setupProgress}, EffectLeft={effectProgress}, Finished={i.IsFinished}{gainsInline}");
        }
        foreach (var t in mil.ActiveTradeThefts)
        {
            if (t == null || seat < 0 || t.StealerEmpireIndex != seat || t.TileIndex < 0) continue;
            bool active = ActionAvailabilityEvaluator.IsAllocatedTradeTheft(t);
            var cell = FieldIdentity.Visible(view, t.TileIndex);
            var actor = t.ArmyGuid is ulong id && id != 0UL ? FieldIdentity.Army(view, id) : null;
            // AllocationVerified records a Bridge check. It is not proof that an operation is
            // running or that an old army ID can still address it at this position.
            bool bound = t.AllocationVerified && actor is { State: "StealingTrade" } &&
                actor.TileIndex == t.TileIndex && actor.Column == t.Column && actor.Row == t.Row &&
                cell != null && cell.Column == t.Column && cell.Row == t.Row &&
                (cell.VisibleArmyGuid == 0UL || cell.VisibleArmyGuid == actor.ArmyGuid) &&
                FieldIdentity.OwnTradeActor(mil, seat, t.TileIndex) &&
                mil.ActiveTradeThefts.Count(x => x != null && x.StealerEmpireIndex == seat && x.TileIndex == t.TileIndex) == 1;
            if (!active && !bound) continue;
            string armyTag = bound ? $"armyId={actor!.ArmyGuid} " : string.Empty;
            string phase = !active ? "unconfirmed" : !t.IsStealing ? "SettingUp" :
                t.SetupRemainingTurns == 0 ? "Stealing (setup complete)" : "Stealing";
            string timer = t.IsStealing && t.SetupRemainingTurns == 0
                ? string.Empty : $", SetupLeft={FormatFieldTimer(t.SetupRemainingTurns)}";
            string stopHint = active && bound
                ? (replyOnly ? $" | Inspect stealing_trade:army:{actor!.ArmyGuid}. Stop orders are unavailable in this reply."
                    : $" | Stop: agent_action(op=steal_trade, armyId={actor!.ArmyGuid}, x={t.Column}, y={t.Row}, stop=true) / preview: stealing_trade:army:{actor.ArmyGuid}")
                : string.Empty;
            sb.AppendLine($"- {armyTag}Trade theft @ ({t.Column},{t.Row}) [tile {t.TileIndex}] | Stealing={t.IsStealing}{timer}, Phase={phase} | Stealer=E{seat}, AllocationVerified={t.AllocationVerified} (Bridge){stopHint}");
        }
        AppendRansackResults(sb,view);
        foreach (var r in mil.ActiveRansacks.Where(r => r.ArmyEmpireIndex == seat && ActionAvailabilityEvaluator.IsAllocatedRansack(r)))
        {
            string ransackExtra = FormatRansackInlineDetails(r);
            sb.AppendLine($"- armyId={r.ArmyGuid} Ransack @ ({r.Column},{r.Row}) | TurnsLeft={FormatFieldTimer(r.RemainingTurns, r.InitialDuration)}{ransackExtra}");
        }
        if (found > 0)
        {
            if (!replyOnly && view.Diplomacy?.ExpansionActive != false)
                sb.AppendLine("Use agent_action with armyId, x and y. Use unitId for track_army, disorganize_army and decoy. Tracking and disorganizing also require targetArmyId for the visible foreign army at x,y. Start an ongoing operation with stop=false. Stop a listed ongoing city, district or trade operation with the same selection and stop=true.");
            sb.AppendLine("Inspect a visible target via military targetId=\"bombard:artillery_strike:<armyId>:<unitId>:<x>:<y>\". Choose exactly one unit ID per artillery preview. " +
                (replyOnly ? "Strategic orders are unavailable in this reply."
                           : "Use army_upkeep with op=artillery_strike and units=<unitId> for a separate order."));
        }
        sb.AppendLine("Use `view_panel(tab=\"military\", targetId=\"army_actions:<armyId>\")` for mixed-army per-unit action legality, or `targetId=\"ransack\"` for full active ransack rewards & infiltration gains.");
        if (view.Diplomacy?.ExpansionActive != true)
        {
            var cap = seat >= 0 && view.LateWarTelemetry != null &&
                      (!view.LateWarTelemetry.ViewerEmpireIndex.HasValue || view.LateWarTelemetry.ViewerEmpireIndex.Value == seat)
                ? view.LateWarTelemetry.OwnAgentCap
                : null;
            string agentCapClause = cap?.AgentCountingTowardHardCap is decimal used && cap.AgentHardCap is decimal hard
                ? (used == 0m && hard == 0m
                    ? "Agents=0/0 (0 cap slots)"
                    : $"AgentCap={used.ToString("0.###", CultureInfo.InvariantCulture)}/{hard.ToString("0.###", CultureInfo.InvariantCulture)} is unused")
                : "AgentCap is unused";
            string dlcState = view.Diplomacy?.ExpansionActive == false
                ? "DLC6 is inactive"
                : "DLC6 is inactive/unconfirmed (ExpansionActive=unknown)";
            sb.AppendLine($"Note: {dlcState} — {agentCapClause}; 7 DLC6 agent ops blocked; base-game Stealth stays active.");
        }
        return sb.ToString().TrimEnd();
    }
}
