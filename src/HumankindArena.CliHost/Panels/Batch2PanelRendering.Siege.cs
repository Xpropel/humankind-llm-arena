using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

/// <summary>
/// v0.6.5 split of the Batch 2 siege panel formatter out of <c>Batch2PanelRendering.cs</c> (which exceeded
/// the 1,000-line source cap). Same partial class / same public surface; see the main file for the overall
/// FoW and engine-truth contract.
/// </summary>
public static partial class EnginePanelInspector
{
    /// <summary>
    /// Full <c>view_panel(military)</c> siege line: participant rows show every engine field + the
    /// <c>siege_command</c> routing hint; a visible third party keeps only the public summary.
    /// v0.6.5 (P0-1/RND-004): Militia=count/MilitiaMaximumSize (size) is rendered separately from
    /// Fatigue=stock(/cap) (siege-works fatigue), the fortification improvement name is localized, and
    /// the UI/L1/Merged data provenance is appended so stale ZeroRender rows are visible as such.
    /// </summary>
    public static string FormatSiegeLine(SiegeSummaryDto? siege, EmpireCompleteHumanView? view)
    {
        if (siege == null) return string.Empty;
        bool full = OwnSiegeRole(siege,view);
        if (!full && !siege.IsVisibleToViewer) return string.Empty;
        var sb = new StringBuilder(360);

        string battleId = full && siege.BattleGuid != 0UL ? siege.BattleGuid.ToString() : "unknown";
        if (full && siege.BattleGuid != 0)
            sb.Append($"- **Siege** `battleId=\"{battleId}\"`");
        else
        {
            var observed = !full && view?.Military?.ActiveBattles is { } battles &&
                siege.ViewerBattleSlot>=0 && siege.ViewerBattleSlot<battles.Count ? battles[siege.ViewerBattleSlot.Value] : null;
            sb.Append(view!=null && observed!=null && ObservedThirdPartyBattle(view,observed) &&
                observed.BattleType=="Siege" && observed.BattleTileIndex==siege.TileIndex
                ? $"- **Siege details for visible battle slot {observed.ViewerBattleSlot}** (observation only)"
                : "- **Siege details** (no command ID here. Count engagements in Active Battles only.)");
        }
        if (siege.SettlementGuid != 0)
            sb.Append($" | Settlement=`{MapIdentity.Name(siege.SettlementName)}` (cityId={siege.SettlementGuid})");
        else sb.Append(" | City identity unavailable in this view. No selectable city ID.");
        if (siege.Column >= 0 && siege.Row >= 0)
            sb.Append($" @ ({siege.Column},{siege.Row})");
        string roleLabel = !full ? "ThirdPartyVisible (public summary)" : siege.ViewerRole switch
        {
            BattleActionPolicy.ViewerRoleBesieger => "You=BESIEGER",
            BattleActionPolicy.ViewerRoleDefender => "You=DEFENDER",
            BattleActionPolicy.ViewerRoleThirdPartyVisible => "ThirdPartyVisible (public summary)",
            _ => "role=Unknown"
        };
        sb.Append($" | `{roleLabel}`");
        sb.Append($", State=`{(string.IsNullOrWhiteSpace(siege.SiegeState) ? "Unknown" : siege.SiegeState)}`");
        sb.Append($", Besieger={FormatActor(view, siege.BesiegerEmpireIndex)} vs Defender={FormatActor(view, siege.DefenderEmpireIndex)}");
        if (siege.OriginalOwnerEmpireIndex >= 0 && siege.OriginalOwnerEmpireIndex != siege.DefenderEmpireIndex)
            sb.Append($", OriginalOwner={FormatActor(view, siege.OriginalOwnerEmpireIndex)}");

        // Public summary fields (engine -1 = unknown; never printed as a fabricated 0).
        if (siege.SiegeWorksMax >= 0f || siege.SiegeWorksStock >= 0f)
        {
            if (siege.SiegeWorksStock == 0f && siege.SiegeWorksMax == 0f)
            {
                sb.Append($", {V065RenderFacts.FormatZeroSiegeWorksTag(siege, full)}");
            }
            else
            {
                string worksStock = siege.SiegeWorksStock >= 0f ? V065RenderFacts.FormatEngineNumber(siege.SiegeWorksStock, "0.#") : "Unknown";
                string worksMax = siege.SiegeWorksMax >= 0f ? V065RenderFacts.FormatEngineNumber(siege.SiegeWorksMax, "0.#") : "Unknown";
                string worksNet = V065RenderFacts.IsEngineSentinel(siege.SiegeWorksNet)
                    ? string.Empty
                    : V065RenderFacts.FormatEngineNumber(siege.SiegeWorksNet, "+0.#;-0.#;0");
                sb.Append($", Works=`{worksStock}` ({(worksNet.Length > 0 ? $"net `{worksNet}/t`, " : "")}max `{worksMax}`)");
            }
        }
        // v0.6.5 (P0-1/RND-004): Militia = count / engine MilitiaMaximumSize; Fatigue = stock net is a
        // DIFFERENT quantity (legacy snapshots stored the size in MilitiaFatigueMax; helper handles both).
        string militiaTag = V065RenderFacts.FormatSiegeMilitiaTag(siege);
        if (militiaTag.Length > 0)
            sb.Append($", {militiaTag}");
        if (full)
        {
            // v0.6.7 (C-M4) + v0.6.8: engine siege-engines count is participant-only (no noisy SiegeEngines=Unknown for third parties).
            string enginesTag = V065RenderFacts.FormatSiegeEnginesTag(siege);
            if (enginesTag.Length > 0)
                sb.Append($", {enginesTag}");
            string fatigueTag = V065RenderFacts.FormatSiegeFatigueTag(siege);
            if (fatigueTag.Length > 0)
            {
                if (siege.MilitiaFatigueMax == null || V065RenderFacts.IsEngineSentinel(siege.MilitiaFatigueMax))
                {
                    string stock = V065RenderFacts.FormatEngineNumber(siege.MilitiaFatigueStock, "0.#", "unknown");
                    string netPart = FormatMilitiaFatigueNetPart(siege.MilitiaFatigueNet);
                    sb.Append($", DefenderFatigue=`{stock}/unknown`{netPart}");
                }
                else if (siege.MilitiaFatigueMaxSpeedScaled == true &&
                         siege.MilitiaFatigueMax is float scaledMax && float.IsFinite(scaledMax) && scaledMax >= 0f)
                {
                    string stock = V065RenderFacts.FormatEngineNumber(siege.MilitiaFatigueStock, "0.#", "unknown");
                    string cap = V065RenderFacts.FormatEngineNumber(scaledMax, "0.#", "unknown");
                    string netPart = FormatMilitiaFatigueNetPart(siege.MilitiaFatigueNet);
                    sb.Append($", DefenderFatigue=`{stock}/{cap}`{netPart} [speed-scaled]");
                }
                else
                {
                    string scaledTag = siege.MilitiaFatigueMaxSpeedScaled == true
                        ? " [speed-scaled]"
                        : siege.MilitiaFatigueMaxSpeedScaled == false
                            ? " [unscaled]"
                            : string.Empty;
                    sb.Append($", {fatigueTag}{scaledTag}");
                }
            }
            else if (siege.MilitiaFatigueMaxSpeedScaled.HasValue || siege.TurnsUntilMilitiaLoss.HasValue)
            {
                string maxText = siege.MilitiaFatigueMax is float fm && float.IsFinite(fm) && fm >= 0f
                    ? V065RenderFacts.FormatEngineNumber(fm, "0.#")
                    : "unknown";
                sb.Append($", DefenderFatigue=`unknown/{maxText}`");
            }
            if (siege.TurnsUntilMilitiaLoss is int turnsToLoss && turnsToLoss >= 0 &&
                siege.MilitiaFatigueNet is float fatigueNet && float.IsFinite(fatigueNet) && fatigueNet > 0f)
                sb.Append($", TurnsUntilMilitiaLoss=`{turnsToLoss}`");
        }
        if (siege.SettlementFortification >= 0f)
            sb.Append($", Fortification=`{ViewerUnitFacts.Measure(full?siege.SettlementFortificationExact:null,siege.SettlementFortification)}`");
        if (siege.BesiegersCombatStrength >= 0f || siege.DefendersCombatStrength >= 0f)
        {
            string bStr = siege.BesiegersCombatStrength >= 0f ? ViewerUnitFacts.Measure(full?siege.BesiegersCombatStrengthExact:null,siege.BesiegersCombatStrength) : "?";
            string dStr = siege.DefendersCombatStrength >= 0f ? ViewerUnitFacts.Measure(full?siege.DefendersCombatStrengthExact:null,siege.DefendersCombatStrength) : "?";
            sb.Append($", SiegeForceStrength (local siege armies + militia): Besiegers=`{bStr}` vs Defenders=`{dStr}`");
        }
        string improvementNameTag = V065RenderFacts.FormatSiegeFortificationNameTag(siege);
        if (improvementNameTag.Length > 0)
            sb.Append($", {improvementNameTag}");
        string provenanceTag = V065RenderFacts.FormatSiegeProvenanceTag(siege);
        if (provenanceTag.Length > 0)
            sb.Append($", {provenanceTag}");

        if (full)
        {
            sb.Append($", WaitingForBesiegerFirstAction=`{siege.WaitingForBesiegerFirstAction?.ToString() ?? "Unknown"}`");
            sb.Append($", CanLaunchAssault=`{siege.CanLaunchAssault?.ToString() ?? "Unknown"}`, CanLaunchSortie=`{siege.CanLaunchSortie?.ToString() ?? "Unknown"}`");
            sb.Append($", Breached=`{siege.IsCityBreached?.ToString() ?? "Unknown"}`");
            if (!string.IsNullOrWhiteSpace(siege.SiegeAssaultReason))
                sb.Append($", SiegeAssaultReason=`{CleanBattleHintToken(siege.SiegeAssaultReason)}`");
            if (HasEngineFlagText(siege.SiegeEngineFailureFlags))
            {
                sb.Append($", SiegeEngineFailureFlags=`{siege.SiegeEngineFailureFlags}`");
                if (siege.SiegeEngineFailureFlags?.Contains("CoastalSiege", StringComparison.OrdinalIgnoreCase) == true)
                    sb.Append(" (coastal siege: water tiles skip siege engines; sortie needs BestNavalTransportDefinition != null + militia/embarked/seafaring (UnitTagAsAbility[11]/[12]))");
            }
            if (siege.BesiegingArmyGuids != null && siege.BesiegingArmyGuids.Count > 0)
                sb.Append($", BesiegingArmies=[{string.Join(",", siege.BesiegingArmyGuids)}]");
            if (siege.DefendingArmyGuids != null && siege.DefendingArmyGuids.Count > 0)
                sb.Append($", DefendingArmies=[{string.Join(",", siege.DefendingArmyGuids)}]");
            if (siege.BattleGuid != 0UL)
            {
                bool archivedClosed = view != null && !ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,16) &&
                    siege.CanLaunchAssault == false && siege.CanLaunchSortie == false &&
                    siege.SiegeState == "Assault" && !view.Military.ActiveBattles.Any(b => b?.BattleGuid == siege.BattleGuid && !b.IsFinished);
                sb.Append(archivedClosed ? " [Assault already resolved in this archive. No live command.]" :
                    " " + FormatCurrentSiegeOptions(siege,view));
            }
        }
        else
        {
            sb.Append(" (third-party public summary only; action availability / failure flags / army refs are participant-only)");
        }
        return sb.ToString();
    }

    // IL (09c_battle_siege.il.txt:863-878): DecreaseMilitiaCountIfNeeded computes
    // stock = MilitiaFatigueStock - BesiegedCity.MilitiaFatigueNet. Positive net drains stock.
    private static string FormatMilitiaFatigueNetPart(float? militiaFatigueNet)
    {
        if (militiaFatigueNet is not float net || !float.IsFinite(net) || V065RenderFacts.IsEngineSentinel(net))
            return string.Empty;
        if (net > 0f)
            return $" (MilitiaFatigueNet Drain=`{V065RenderFacts.FormatEngineNumber(net, "0.#")}/t`, subtracted from stock)";
        if (net < 0f)
            return $" (MilitiaFatigueNet Recovery=`{V065RenderFacts.FormatEngineNumber(-net, "0.#")}/t`, added to stock)";
        return " (MilitiaFatigueNet=`0/t`)";
    }
}
