using System.Globalization;
using System.Text;
using HumankindArena.Contracts;

namespace HumankindArena.CliHost;

public static partial class EnginePanelInspector
{
    /// <summary>
    /// Real battlefield coordinate: L1-resolved battle tile first, then a viewer-visible deployed BattleUnit,
    /// then a main participant army already present in the viewer's own/visible army lists. Empty when unknown.
    /// </summary>
    public static string FormatBattleCoordTag(BattleCompleteState b, EmpireCompleteHumanView view)
    {
        if (b.BattleTileIndex >= 0 && b.BattleColumn >= 0 && b.BattleRow >= 0)
            return $" @ ({b.BattleColumn},{b.BattleRow})";
        if (b.BattleUnits != null)
        {
            var deployedUnit = b.BattleUnits.FirstOrDefault(u => u.IsVisibleToViewer && u.TileIndex >= 0 && u.Column >= 0 && u.Row >= 0);
            if (deployedUnit != null)
                return $" @ ({deployedUnit.Column},{deployedUnit.Row})";
        }
        var defArmy = view.Military.OwnArmies.FirstOrDefault(a => a.ArmyGuid == b.DefenderMainArmyGuid)
                      ?? view.Military.VisibleForeignArmies.FirstOrDefault(a => a.ArmyGuid == b.DefenderMainArmyGuid);
        if (defArmy != null)
            return $" @ ({defArmy.Column},{defArmy.Row}) Terr#{defArmy.TerritoryIndex}";
        var atkArmy = view.Military.OwnArmies.FirstOrDefault(a => a.ArmyGuid == b.AttackerMainArmyGuid)
                      ?? view.Military.VisibleForeignArmies.FirstOrDefault(a => a.ArmyGuid == b.AttackerMainArmyGuid);
        if (atkArmy != null)
            return $" @ ({atkArmy.Column},{atkArmy.Row}) Terr#{atkArmy.TerritoryIndex}";
        return string.Empty;
    }

    /// <summary>
    /// Show each available battle reading separately, including a real round zero.
    /// In Siege / SiegeContinued pre-tactical prep (IL-verified: Battle..ctor and
    /// Battle.CleanBeforeContinuingSiege initialize CurrentRound = -1, normalized to null by
    /// BattleRoundReader while tactical rounds start at 0 only in Battle.ContenderRound_Begin),
    /// render an explicit Siege prep / WaitTurn label instead of `Round=unknown/N`.
    /// </summary>
    public static string FormatBattleRoundTag(BattleCompleteState b)
    {
        bool isSiegePrep = b.CurrentRound is null or < 0 &&
            (string.Equals(b.BattleState, BattleActionPolicy.StateSiege, StringComparison.OrdinalIgnoreCase) ||
             string.Equals(b.BattleState, BattleActionPolicy.StateSiegeContinued, StringComparison.OrdinalIgnoreCase) ||
             string.Equals(b.BattleState, "WaitTurn", StringComparison.OrdinalIgnoreCase));
        bool manualPolicy = b.ViewerTurn?.RequireManualBattles == true;
        string instantNote = b.CanHumanInstantResolve == true
            ? (isSiegePrep && manualPolicy
                ? " (engine flag; Siege WaitTurn requires Assault/Sortie first, and manual-battles policy disables instant resolve)"
                : isSiegePrep
                    ? " (engine flag; Siege WaitTurn requires Assault/Sortie before tactical/instant resolution)"
                    : manualPolicy
                        ? " (engine flag; disabled by manual-battles policy)"
                        : string.Empty)
            : string.Empty;
        string instant = b.CanHumanInstantResolve.HasValue
            ? $", CanHumanInstantResolve=`{b.CanHumanInstantResolve.Value}`{instantNote}" : "";
        if (isSiegePrep)
        {
            string maxNote = b.MaximumRoundCount is >= 0
                ? $"; max tactical rounds={b.MaximumRoundCount.Value}"
                : "";
            return $"Round=not started (Siege prep / WaitTurn{maxNote}){instant}";
        }

        string round = b.CurrentRound is >= 0 ? b.CurrentRound.Value.ToString() : "unknown";
        string max = b.MaximumRoundCount is >= 0 ? b.MaximumRoundCount.Value.ToString() : "unknown";
        string rounds = b.CurrentRound is null && b.MaximumRoundCount is null ? "unknown" : $"{round}/{max}";
        return $"Round=`{rounds}`{instant}";
    }

    private static string FormatOwnConfirmation(BattleCompleteState b, EmpireCompleteHumanView view)
    {
        int seat = view.Meta.EmpireIndex;
        if (seat < 0 || b.BattleState != "Confirmation" ||
            !TacticalGuard.Participant(b,seat)) return "";
        return $", YourConfirmReady=`{BattleFlag(TacticalGuard.Confirmation(b,seat))}`";
    }

    /// <summary>Viewer-visible deployed battle units only (extractor sets IsVisibleToViewer after FoW filtering).</summary>
    public static string FormatVisibleBattleUnitsTag(BattleCompleteState b) =>
        FormatVisibleBattleUnitsTag(b, full: false, view: null);

    public static string FormatVisibleBattleUnitsTag(BattleCompleteState b, EmpireCompleteHumanView? view) =>
        FormatVisibleBattleUnitsTag(b, full: false, view: view);

    public static string FormatVisibleBattleUnitsTag(BattleCompleteState b, EmpireCompleteHumanView? view, bool highCapacity) =>
        FormatVisibleBattleUnitsTag(b, full: highCapacity, view: view);

    private static string FormatVisibleBattleUnitsTag(BattleCompleteState b, bool full, EmpireCompleteHumanView? view = null)
    {
        if (b.BattleUnits == null || b.BattleUnits.Count == 0) return string.Empty;
        // The extractor verifies the tile-zero occupant before setting IsVisibleToViewer.
        var visible = b.BattleUnits.Where(u => u.IsVisibleToViewer && u.TileIndex >= 0).ToList();
        if (visible.Count == 0) return string.Empty;
        int shown = full ? visible.Count : Math.Min(8, visible.Count);
        string more = shown == visible.Count ? "" : $" (+{visible.Count - shown} visible units in `view_panel(tab=\"military\")`)";
        int? majorCount = view?.Meta != null && view.Meta.NumberOfMajorEmpires > 0 ? (int?)view.Meta.NumberOfMajorEmpires : null;
        string FormatOwner(int empireIndex)
        {
            if (empireIndex < 0) return "unknown";
            if (view!=null && ActionAvailabilityEvaluator.SupportsBridgeVersion(view,0,6,20))
                return V065FollowupRenderFacts.FormatBattleReportActorLabel(view,empireIndex);
            bool isMinor = (majorCount is int mc && empireIndex >= mc) ||
                           (view?.Diplomacy?.KnownMinorFactions?.Any(m => m != null && m.MinorEmpireIndex == empireIndex) == true);
            return isMinor ? $"Minor#{empireIndex}" : $"E{empireIndex}";
        }
        int? viewerEmpireIndex = view?.Meta != null && view.Meta.EmpireIndex >= 0 ? (int?)view.Meta.EmpireIndex : null;
        return $", VisibleUnits=[{string.Join("; ", visible.Take(shown).Select(u => FormatVisibleBattleUnitToken(u, FormatOwner, viewerEmpireIndex)))}]{more}";
    }

    private static string FormatVisibleBattleUnitToken(BattleUnitDto u, Func<int, string> formatOwner, int? viewerEmpireIndex)
    {
        string owner = formatOwner(u.EmpireIndex);
        string unitName = string.Empty;
        if (!string.IsNullOrWhiteSpace(u.LocalizedName) || !string.IsNullOrWhiteSpace(u.DefinitionName))
        {
            unitName = OfficialEnglishLocalization.ResolveOfficialTitle(u.DefinitionName, u.LocalizedName)
                       ?? u.DefinitionName?.Trim()
                       ?? string.Empty;
        }
        string idSuffix = u.OwnBattleUnitGuid is ulong bg && bg > 0 && (!viewerEmpireIndex.HasValue || u.EmpireIndex == viewerEmpireIndex.Value)
            ? $"[bu={bg.ToString(System.Globalization.CultureInfo.InvariantCulture)}]"
            : string.Empty;
        string identity = unitName.Length > 0 || idSuffix.Length > 0 ? $"{unitName}{idSuffix}:" : string.Empty;
        return $"{owner}:{identity}{u.State}@({u.Column},{u.Row}){V065FollowupRenderFacts.FormatBattleUnitDetailTag(u)}";
    }

    // Deployment pins are a separate projection. Never synthesize a marker,
    // expose a missing cell or derive an attack target from the own report.
    private static string DeploymentMarkerHint(BattleCompleteState b,EmpireCompleteHumanView view)
    {
        if (b.BattleState!="Deployment" || b.NativeBattleIndex.HasValue ||
            view?.Meta is not {BridgeVersion:"0.6.20",IsAlive:true,WorldSeed:null,Turn:>0,SandboxFrame:>=0,
                SeatObservationSequence:>0,WorldWidth:>0,WorldHeight:>0} m || m.CapturedAtUtc==default ||
            m.EmpireIndex<0 || m.EmpireIndex>=m.NumberOfMajorEmpires ||
            string.IsNullOrWhiteSpace(m.GameId) || string.IsNullOrWhiteSpace(m.LoadId) ||
            view.UnavailableSections is not {Count:0} || view.Map?.HexTilesIncluded!=true ||
            view.Military?.ActiveBattles is not {} list || b.ViewerBattleSlot is not int slot ||
            slot<0 || slot>=list.Count || !ReferenceEquals(list[slot],b) ||
            !ReferenceEquals(TacticalRules.Find(view,b.BattleGuid),b) ||
            !DeploymentEndChecks.OwnParticipant(b,m.EmpireIndex) || !BattleCellVisibility.Current(b,m.EmpireIndex) ||
            !TacticalRules.IsOurPhase(b,m.EmpireIndex) || b.ViewerTurn.AutoDeploy!=false ||
            b.Report.Warnings is not {Count:0} || b.Report.ExternalSupports?.Any(x=>x==null)==true ||
            b.Report.Units is not {Count:>0} rows ||
            b.BattleUnits is not {} pins || rows.Any(r=>r==null || !r.IsVisibleToViewer || r.EmpireIndex!=m.EmpireIndex))
            return "";
        var own=rows.Where(r=>!r.IsDead && !r.IsUndeployed && r.BattleUnitState=="Deployed").ToArray();
        if (own.Length<=pins.Count)return "";
        foreach(var u in own)
            if (u.UnitGuid==0 || !TacticalRules.CanSelect(b,u,m.EmpireIndex,"inspect") ||
                u.TileIndex>=(long)m.WorldWidth*m.WorldHeight || u.Column!=u.TileIndex%m.WorldWidth ||
                u.Row!=u.TileIndex/m.WorldWidth || !ReferenceEquals(TacticalRules.UnitAt(b,u.TileIndex),u) ||
                rows.Count(r=>r.UnitGuid==u.UnitGuid || r.BattleUnitGuid==u.BattleUnitGuid)!=1)return "";
        var seen=new HashSet<ulong>();
        foreach(var p in pins)
            if (p==null || p.IsDead || !p.IsVisibleToViewer || p.EmpireIndex!=m.EmpireIndex ||
                p.OwnBattleUnitGuid is not ulong id || !seen.Add(id) ||
                !own.Any(u=>u.BattleUnitGuid==id && p.State==u.BattleUnitState && p.TileIndex==u.TileIndex &&
                    p.Column==u.Column && p.Row==u.Row))return "";
        string note=$" | Map markers may omit your units. See battle:{b.BattleGuid}:roster.";
        // Keep the original report first in the budget, including its separator.
        return FormatBattleReportPromptSuffix(b,m.EmpireIndex).Length+note.Length<=342 ? note : "";
    }

    /// <summary>One compact battle telemetry line for the [L2.1] prompt supplement (Round/coords/visible units).</summary>
    public static string FormatBattleTelemetryLine(BattleCompleteState b, EmpireCompleteHumanView view) =>
        FormatBattleTelemetryLine(b, view, highCapacity: false);

    public static string FormatBattleTelemetryLine(BattleCompleteState b, EmpireCompleteHumanView view, bool highCapacity)
    {
        if (b.BattleGuid==0)
            return ObservedThirdPartyBattle(view,b)
                ? $"Visible battle slot {b.ViewerBattleSlot}, {b.BattleState}, visible endpoint ({b.BattleColumn},{b.BattleRow}). Observation only."
                : string.Empty;
        string unitsTag = FormatVisibleBattleUnitsTag(b, full: highCapacity, view: view);
        if (string.IsNullOrEmpty(unitsTag))
            unitsTag = FormatConfirmationMainArmiesTag(b, view, highCapacity);
        string confirmTag = FormatOwnConfirmation(b,view);
        return $"`battleId=\"{b.BattleGuid}\"`{FormatBattleCoordTag(b, view)} | State=`{b.BattleState}`, Attacker={OfficialEnglishLocalization.FormatEmpireActorLabel(view, b.AttackerEmpireIndex)} vs Defender={OfficialEnglishLocalization.FormatEmpireActorLabel(view, b.DefenderEmpireIndex)}, {FormatBattleRoundTag(b)}{confirmTag}{unitsTag}{DeploymentMarkerHint(b,view)}";
    }

    public static string FormatBattleReportPromptSuffix(BattleCompleteState b, int viewerEmpireIndex) =>
        V065FollowupRenderFacts.FormatBattleReportPromptSuffix(b, viewerEmpireIndex);

    private static string FormatConfirmationMainArmiesTag(BattleCompleteState b, EmpireCompleteHumanView view, bool highCapacity = false)
    {
        if (b == null || view?.Military == null) return string.Empty;
        ArmyCompleteState? FindKnownArmy(ulong guid)
        {
            if (guid == 0UL) return null;
            return view.Military.OwnArmies?.FirstOrDefault(a => a.ArmyGuid == guid)
                   ?? view.Military.VisibleForeignArmies?.FirstOrDefault(a => a.ArmyGuid == guid);
        }
        string SummarizeArmy(ArmyCompleteState? a)
        {
            if (a == null) return "Unknown";
            IEnumerable<UnitCompleteState> shownUnits = a.Units == null ? Enumerable.Empty<UnitCompleteState>() : (highCapacity ? a.Units : a.Units.Take(4));
            string unitList = a.Units != null && a.Units.Count > 0
                ? string.Join(", ", shownUnits.Select(u =>
                    $"{OfficialEnglishLocalization.ResolveOfficialTitle(u.DefinitionName) ?? u.DefinitionName}(Str={ViewerUnitFacts.Measure(u.CombatStrengthExact,u.CombatStrength)},HP={ViewerUnitFacts.Number(u.HealthRatio * 100f)}%)"))
                : "none";
            if (!highCapacity && a.Units != null && a.Units.Count > 4) unitList += $", +{a.Units.Count - 4}";
            return $"Army {a.ArmyGuid}(Str={ViewerUnitFacts.Measure(a.CombatStrengthExact,a.CombatStrength)}, {(a.Units != null ? a.Units.Count.ToString(CultureInfo.InvariantCulture) : "?")}u: {unitList})";
        }

        var atkArmy = FindKnownArmy(b.AttackerMainArmyGuid);
        var defArmy = FindKnownArmy(b.DefenderMainArmyGuid);
        if (atkArmy == null && defArmy == null) return string.Empty;
        return $", EngagedArmies=[Atk: {SummarizeArmy(atkArmy)} vs Def: {SummarizeArmy(defArmy)}]";
    }

}
